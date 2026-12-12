using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PulseCheck.Shared;
using PulseCheck.Shared.Models;

namespace PulseCheck.Tests;

public sealed class TargetsEndpointsTests : IDisposable
{
    private readonly PulseApiFactory _factory = PulseApiFactory.InMemory();
    private readonly HttpClient _client;

    public TargetsEndpointsTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    // ---------- helpers ----------

    private async Task<Target> SeedTargetAsync(string name = "Example", DateTime? createdAt = null)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
        var target = new Target
        {
            Id = Guid.NewGuid(),
            Name = name,
            Url = "https://example.com",
            IntervalSeconds = 60,
            CreatedAt = createdAt ?? DateTime.UtcNow
        };
        db.Targets.Add(target);
        await db.SaveChangesAsync();
        return target;
    }

    private static readonly DateTime BaseTime = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private async Task SeedChecksAsync(Guid targetId, int count)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
        for (var i = 0; i < count; i++)
        {
            db.CheckResults.Add(new Result
            {
                TargetId = targetId,
                CheckedAt = BaseTime.AddMinutes(i),
                StatusCode = 200,
                LatencyMilliseconds = 100,
                Success = true,
                ErrorMessage = null
            });
        }
        await db.SaveChangesAsync();
    }

    // ---------- POST /api/targets ----------

    [Fact]
    public async Task Post_ValidHttpsTarget_ReturnsCreatedAndPersistsTrimmedValues()
    {
        var response = await _client.PostAsJsonAsync("/api/targets",
            new { name = "  My API ", url = "https://example.com/health", intervalInSeconds = 60 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("My API", json.GetProperty("name").GetString());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
        var stored = await db.Targets.SingleAsync();
        Assert.Equal(json.GetProperty("id").GetGuid(), stored.Id);
        Assert.Equal("https://example.com/health", stored.Url);
    }

    [Theory]
    [InlineData("", "https://example.com", 60)]
    [InlineData("   ", "https://example.com", 60)]
    [InlineData("x", "", 60)]
    [InlineData("x", "not a url", 60)]
    [InlineData("x", "ftp://example.com", 60)]
    [InlineData("x", "https://example.com", 0)]
    public async Task Post_InvalidInput_ReturnsBadRequest(string name, string url, int interval)
    {
        var response = await _client.PostAsJsonAsync("/api/targets",
            new { name, url, intervalInSeconds = interval });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_NegativeInterval_ReturnsBadRequest()
    {
        var response = await _client.PostAsJsonAsync("/api/targets",
            new { name = "x", url = "https://example.com", intervalInSeconds = -1 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---------- GET /api/targets ----------

    [Fact]
    public async Task GetAll_WhenEmpty_ReturnsEmptyArray()
    {
        var response = await _client.GetAsync("/api/targets");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, json.GetArrayLength());
    }

    [Fact]
    public async Task GetAll_ReturnsNewestFirst()
    {
        await SeedTargetAsync("older", BaseTime);
        await SeedTargetAsync("newer", BaseTime.AddHours(1));

        var json = await (await _client.GetAsync("/api/targets")).Content.ReadFromJsonAsync<JsonElement>();

        var names = json.EnumerateArray().Select(e => e.GetProperty("name").GetString()).ToArray();
        Assert.Equal(new[] { "newer", "older" }, names);
    }

    // ---------- GET /api/targets/{id} ----------

    [Fact]
    public async Task GetById_Existing_ReturnsTarget()
    {
        var target = await SeedTargetAsync("Found");

        var response = await _client.GetAsync($"/api/targets/{target.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Found", json.GetProperty("name").GetString());
    }

    [Fact]
    public async Task GetById_Missing_ReturnsNotFound()
    {
        var response = await _client.GetAsync($"/api/targets/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("not-a-guid")]
    public async Task GetById_EmptyOrMalformedId_ReturnsBadRequest(string id)
    {
        var response = await _client.GetAsync($"/api/targets/{id}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---------- DELETE /api/targets/{id} ----------

    [Fact]
    public async Task Delete_Existing_ReturnsNoContentAndTargetIsGone()
    {
        var target = await SeedTargetAsync();

        var delete = await _client.DeleteAsync($"/api/targets/{target.Id}");
        var get = await _client.GetAsync($"/api/targets/{target.Id}");

        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
    }

    [Fact]
    public async Task Delete_Missing_ReturnsNotFound()
    {
        var response = await _client.DeleteAsync($"/api/targets/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- GET /api/targets/{id}/checks ----------

    [Fact]
    public async Task GetChecks_MissingTarget_ReturnsNotFound()
    {
        var response = await _client.GetAsync($"/api/targets/{Guid.NewGuid()}/checks");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetChecks_DefaultLimit_Returns50NewestFirst()
    {
        var target = await SeedTargetAsync();
        await SeedChecksAsync(target.Id, 60);

        var json = await (await _client.GetAsync($"/api/targets/{target.Id}/checks"))
            .Content.ReadFromJsonAsync<JsonElement>();

        var times = json.EnumerateArray().Select(e => e.GetProperty("checkedAt").GetDateTimeOffset()).ToArray();
        Assert.Equal(50, times.Length);
        Assert.Equal(new DateTimeOffset(BaseTime.AddMinutes(59)), times[0]);
        Assert.Equal(times.OrderByDescending(t => t).ToArray(), times);
    }

    [Fact]
    public async Task GetChecks_MaxLimit_Returns200()
    {
        var target = await SeedTargetAsync();
        await SeedChecksAsync(target.Id, 250);

        var json = await (await _client.GetAsync($"/api/targets/{target.Id}/checks?limit=200"))
            .Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(200, json.GetArrayLength());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(201)]
    public async Task GetChecks_LimitOutOfRange_ReturnsBadRequest(int limit)
    {
        var target = await SeedTargetAsync();

        var response = await _client.GetAsync($"/api/targets/{target.Id}/checks?limit={limit}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
