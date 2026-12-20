using Microsoft.EntityFrameworkCore;
using System.Diagnostics.Metrics;
using PulseCheck.Shared;

public sealed class Worker : BackgroundService
{
    private readonly IDbContextFactory<PulseDbContext> _dbContextFactory;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<Worker> _logger;
    private readonly TimeSpan _tickInterval = TimeSpan.FromSeconds(5);
    private readonly WorkerHealthState _healthState;
    private readonly Counter<long> _checksCounter;
    private readonly Histogram<double> _checkDurationHistogram;

    public Worker(
        IDbContextFactory<PulseDbContext> dbContextFactory,
        IHttpClientFactory httpClientFactory,
        ILogger<Worker> logger,
        WorkerHealthState healthState,
        Meter meter)
    {
        _dbContextFactory = dbContextFactory;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _healthState = healthState;
        _checksCounter = meter.CreateCounter<long>("pulsecheck.checks");
        _checkDurationHistogram = meter.CreateHistogram<double>("pulsecheck.check.duration", unit: "ms");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await RunColdStartAsync(stoppingToken);
            _healthState.ColdStartCompleted = true;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("Worker stopping during cold start.");
            return;
        }
        catch (Exception ex)
        {
            _healthState.ColdStartCompleted = false;
            _healthState.LastTickSucceeded = false;
            _logger.LogError(ex, "Cold start failed; continuing to periodic loop.");
        }

        using var timer = new PeriodicTimer(_tickInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await ProcessDueTargetsAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _healthState.LastTickSucceeded = false;
                    _logger.LogError(ex, "Unhandled error during worker tick; will retry on next tick.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("Worker stopping due to cancellation request.");
        }
    }

    private async Task RunColdStartAsync(CancellationToken stoppingToken)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(stoppingToken);
        await MonitorHelper.ColdStart(dbContext, stoppingToken);
    }

    private async Task ProcessDueTargetsAsync(CancellationToken stoppingToken)
    {
        var tickSucceeded = true;

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(stoppingToken);

        var targets = await dbContext.Targets
            .AsNoTracking()
            .ToListAsync(stoppingToken);

        var now = DateTime.UtcNow;
        var dueTargets = targets
            .Where(t => t.LastCheckedAt is null || now - t.LastCheckedAt.Value >= TimeSpan.FromSeconds(t.IntervalSeconds))
            .ToList();

        if (dueTargets.Count == 0)
        {
            _healthState.LastTickSucceeded = true;
            return;
        }

        using var httpClient = _httpClientFactory.CreateClient("MonitorClient");

        foreach (var target in dueTargets)
        {
            stoppingToken.ThrowIfCancellationRequested();

            try
            {
                var lookupResult = await MonitorHelper.LookupAddressAsync(
                    httpClient,
                    target.Url,
                    maxRedirects: 5,
                    cancellationToken: stoppingToken);

                _checksCounter.Add(1, new KeyValuePair<string, object?>("success", lookupResult.Success));
                _checkDurationHistogram.Record(lookupResult.LatencyMilliseconds);

                await using var writeContext = await _dbContextFactory.CreateDbContextAsync(stoppingToken);
                await MonitorHelper.LogAddressCheck(writeContext, target, lookupResult, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error while checking target {TargetId} ({Url}).", target.Id, target.Url);
                tickSucceeded = false;
            }
        }

        _healthState.LastTickSucceeded = tickSucceeded;
    }
}