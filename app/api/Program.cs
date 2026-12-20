using app.api.Endpoints;
using PulseCheck.Shared;
using Microsoft.EntityFrameworkCore;
using Azure.Monitor.OpenTelemetry.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Secrets
builder.Configuration.AddKeyPerFile("/mnt/secrets", optional: true);

// Database connection
var connectionString = builder.Configuration.GetConnectionString("Pulse")
    ?? throw new InvalidOperationException("Connection string 'Pulse' not found.");

builder.Services.AddDbContext<PulseDbContext>(options => options.UseNpgsql(connectionString));

// OpenTelemetry
if (!string.IsNullOrEmpty(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    builder.Services.AddOpenTelemetry().UseAzureMonitor();
}

// Logging
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.IncludeScopes = true;
    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    options.UseUtcTimestamp = true;
});

// Build the application
var app = builder.Build();

// ---- Minimal API ---- \\

app.MapGroup("/api/targets").MapTargetsEndpoints();
app.MapGroup("/healthz").MapHealthzEndpoints();

// Returns the summary for the latest 24h period about latency and availability
app.MapGet("/api/status", async (PulseDbContext db, CancellationToken ct) =>
{
    var since = DateTime.UtcNow.AddHours(-24);

    var targets = await db.Targets
        .AsNoTracking()
        .Select(t => new { t.Id, t.Name, t.Url })
        .ToListAsync(ct);

    var groupedChecks = await db.CheckResults
        .AsNoTracking()
        .Where(r => r.CheckedAt >= since)
        .GroupBy(r => r.TargetId)
        .Select(g => new
        {
            TargetId = g.Key,
            TotalChecks = g.Count(),
            SuccessfulChecks = g.Count(r => r.Success),
            AvgLatencyMs = g.Average(r => (double)r.LatencyMilliseconds)
        })
        .ToDictionaryAsync(x => x.TargetId, ct);

    var summary = targets.Select(t =>
    {
        if (!groupedChecks.TryGetValue(t.Id, out var stats) || stats.TotalChecks == 0)
        {
            return new
            {
                targetId = t.Id,
                name = t.Name,
                url = t.Url,
                windowHours = 24,
                totalChecks = 0,
                successfulChecks = 0,
                uptimePercent = 0.0,
                avgLatencyMs = (double?)null
            };
        }

        return new
        {
            targetId = t.Id,
            name = t.Name,
            url = t.Url,
            windowHours = 24,
            totalChecks = stats.TotalChecks,
            successfulChecks = stats.SuccessfulChecks,
            uptimePercent = Math.Round(stats.SuccessfulChecks * 100.0 / stats.TotalChecks, 2),
            avgLatencyMs = (double?)Math.Round(stats.AvgLatencyMs, 2)
        };
    });

    return Results.Ok(new
    {
        generatedAtUtc = DateTime.UtcNow,
        targets = summary
    });
});

await app.RunAsync();

namespace PulseCheck.Api
{
    public partial class Program { }
}