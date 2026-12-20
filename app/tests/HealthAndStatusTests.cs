using System.Net;

namespace PulseCheck.Tests;

public sealed class HealthAndStatusTests
{
    [Fact]
    public async Task Live_ReturnsOk()
    {
        await using var factory = PulseApiFactory.InMemory();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/healthz/live")).StatusCode);
    }

    [Fact]
    public async Task Ready_WithReachableDb_ReturnsOk()
    {
        await using var factory = PulseApiFactory.InMemory();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/healthz/ready")).StatusCode);
    }

    [Fact]
    public async Task Live_WhenDbUnreachable_StillReturnsOk()
    {
        await using var factory = PulseApiFactory.UnreachablePostgres();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/healthz/live")).StatusCode);
    }

    [Fact]
    public async Task Ready_WhenDbUnreachable_ReturnsServiceUnavailable()
    {
        await using var factory = PulseApiFactory.UnreachablePostgres();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/healthz/ready")).StatusCode);
    }

    [Fact]
    public async Task Status_ReturnsOk()
    {
        await using var factory = PulseApiFactory.InMemory();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/status")).StatusCode);
    }
}
