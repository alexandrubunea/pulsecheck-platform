using Microsoft.EntityFrameworkCore;
using PulseCheck.Shared;

public sealed class Worker : BackgroundService
{
    private readonly IDbContextFactory<PulseDbContext> _dbContextFactory;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<Worker> _logger;
    private readonly TimeSpan _tickInterval = TimeSpan.FromSeconds(5);
    private readonly WorkerHealthState _healthState;

    public Worker(
        IDbContextFactory<PulseDbContext> dbContextFactory,
        IHttpClientFactory httpClientFactory,
        ILogger<Worker> logger,
        WorkerHealthState healthState)
    {
        _dbContextFactory = dbContextFactory;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _healthState = healthState;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RunColdStartAsync(stoppingToken);
        _healthState.ColdStartCompleted = true;

        using var timer = new PeriodicTimer(_tickInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await ProcessDueTargetsAsync(stoppingToken);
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
            finally
            {
                _healthState.LastTickSucceeded = tickSucceeded;
            }
        }
    }
}