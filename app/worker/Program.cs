using Microsoft.EntityFrameworkCore;
using PulseCheck.Shared;

var builder = Host.CreateApplicationBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Pulse")
    ?? throw new InvalidOperationException("Missing connection string 'Pulse'.");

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

builder.Services.AddHostedService<Worker>();

var host = builder.Build();
await host.RunAsync();