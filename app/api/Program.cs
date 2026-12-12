using app.api.Endpoints;
using PulseCheck.Shared;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Database connection
var connectionString = builder.Configuration.GetConnectionString("Pulse")
    ?? throw new InvalidOperationException("Connection string 'Pulse' not found.");

builder.Services.AddDbContext<PulseDbContext>(options => options.UseNpgsql(connectionString));

// Build the application
var app = builder.Build();

// Create database & apply migrations
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
    await db.Database.MigrateAsync();
}

// ---- Minimal API ---- \\

app.MapGroup("/api/targets").MapTargetsEndpoints();
app.MapGroup("/healthz").MapHealthzEndpoints();

// Returns the summary for the latest 24h period about latency and availability
app.MapGet("/api/status", () => "OK");

await app.RunAsync();