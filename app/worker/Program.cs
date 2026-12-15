using Microsoft.EntityFrameworkCore;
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