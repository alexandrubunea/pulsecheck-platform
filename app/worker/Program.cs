using Microsoft.EntityFrameworkCore;
using System.Diagnostics.Metrics;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using PulseCheck.Shared;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Pulse")
    ?? throw new InvalidOperationException("Connection string 'Pulse' not found.");

builder.Services.AddSingleton<WorkerHealthState>();

builder.Services.AddDbContextFactory<PulseDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.AddHttpClient("MonitorClient", client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
})
.ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    AllowAutoRedirect = false,
    AutomaticDecompression = System.Net.DecompressionMethods.All
});

builder.Services.AddHealthChecks()
    .AddCheck("self", () => Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy(), tags: ["live"])
    .AddCheck<WorkerReadyHealthCheck>("worker_ready", tags: ["ready"]);

builder.Services.AddHostedService<Worker>();

// OpenTelemetry
var meter = new Meter("PulseCheck.Worker");
builder.Services.AddSingleton(meter);

builder.Services.AddOpenTelemetry()
    .WithMetrics(metrics => metrics.AddMeter("PulseCheck.Worker"));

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

var app = builder.Build();

app.MapHealthChecks("/healthz/live", new()
{
    Predicate = check => check.Tags.Contains("live")
});

app.MapHealthChecks("/healthz/ready", new()
{
    Predicate = check => check.Tags.Contains("ready")
});

await app.RunAsync();

namespace PulseCheck.Worker
{
    public partial class Program { }
}