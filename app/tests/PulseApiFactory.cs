using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PulseCheck.Shared;

namespace PulseCheck.Tests;

public sealed class PulseApiFactory : WebApplicationFactory<Api.Program>
{
    static PulseApiFactory()
    {
        if (Environment.GetEnvironmentVariable("ConnectionStrings__Pulse") is null)
            Environment.SetEnvironmentVariable(
                "ConnectionStrings__Pulse", "Host=localhost;Database=unused;Username=u;Password=p");
    }

    private readonly Action<DbContextOptionsBuilder> _configure;

    private PulseApiFactory(Action<DbContextOptionsBuilder> configure) => _configure = configure;

    public static PulseApiFactory InMemory()
    {
        var dbName = Guid.NewGuid().ToString();
        return new PulseApiFactory(o => o.UseInMemoryDatabase(dbName));
    }

    public static PulseApiFactory UnreachablePostgres() =>
        new(o => o.UseNpgsql(
            "Host=127.0.0.1;Port=1;Database=pulse;Username=x;Password=x;Timeout=1;Command Timeout=1;Pooling=false"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureTestServices(services =>
        {
            var stale = services
                .Where(d => d.ServiceType == typeof(PulseDbContext)
                         || d.ServiceType == typeof(DbContextOptions<PulseDbContext>)
                         || (d.ServiceType.IsGenericType
                             && d.ServiceType.GetGenericArguments().Contains(typeof(PulseDbContext))))
                .ToList();
            foreach (var d in stale) services.Remove(d);

            services.AddDbContext<PulseDbContext>(_configure);
        });
    }
}
