using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PulseCheck.Shared;

namespace PulseCheck.Tests;

[Trait("Category", "SsrfSpec")]
public sealed class TargetUrlSecuritySpecTests : IDisposable
{
    private readonly PulseApiFactory _factory = PulseApiFactory.InMemory();
    private readonly HttpClient _client;

    public TargetUrlSecuritySpecTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Theory]
    [InlineData("http://example.com")]
    [InlineData("https://localhost")]
    [InlineData("https://127.0.0.1")]
    [InlineData("https://[::1]")]
    [InlineData("https://10.0.0.1")]
    [InlineData("https://172.16.0.1")]
    [InlineData("https://192.168.1.1")]
    [InlineData("https://169.254.169.254")]
    [InlineData("https://printer.local")]
    public async Task Post_UnsafeUrl_ReturnsBadRequestAndStoresNothing(string url)
    {
        var response = await _client.PostAsJsonAsync("/api/targets",
            new { name = "x", url, intervalInSeconds = 60 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
        Assert.Equal(0, await db.Targets.CountAsync());
    }
}
