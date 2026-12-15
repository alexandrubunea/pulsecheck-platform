using System.Net;
using Microsoft.EntityFrameworkCore;
using PulseCheck.Shared;
using PulseCheck.Shared.Models;
using PulseCheck.Shared.Utils;
using PulseCheck.Worker;

namespace PulseCheck.Tests;

// =====================================================================
// Shared helpers
// =====================================================================

internal static class TestDb
{
    public static DbContextOptions<PulseDbContext> NewOptions() =>
        new DbContextOptionsBuilder<PulseDbContext>()
            .UseInMemoryDatabase($"pulsecheck-{Guid.NewGuid()}")
            .Options;

    public static PulseDbContext NewContext(DbContextOptions<PulseDbContext> options) => new(options);

    public static Target NewTarget(string name = "Example", DateTime? lastCheckedAt = null) => new()
    {
        Name = name,
        Url = "https://8.8.8.8/",
        IntervalSeconds = 60,
        CreatedAt = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        LastCheckedAt = lastCheckedAt
    };

    public static Result NewResult(Guid targetId, DateTime checkedAt) => new()
    {
        TargetId = targetId,
        CheckedAt = checkedAt,
        StatusCode = 200,
        LatencyMilliseconds = 10,
        Success = true
    };

    public static async Task<Dictionary<Guid, Target>> LoadTargetsAsync(DbContextOptions<PulseDbContext> options)
    {
        await using var ctx = NewContext(options);
        return await ctx.Targets.AsNoTracking().ToDictionaryAsync(t => t.Id);
    }
}

/// <summary>Custom HttpMessageHandler: no real network access, records every request it receives.</summary>
internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;
    private readonly List<(HttpMethod Method, Uri Uri)> _requests = [];

    public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        => _responder = responder;

    public IReadOnlyList<(HttpMethod Method, Uri Uri)> Requests => _requests;
    public int CallCount => _requests.Count;

    /// <summary>Every request gets a fresh response from <paramref name="factory"/>.</summary>
    public static StubHandler Always(Func<HttpResponseMessage> factory) =>
        new((_, _) => Task.FromResult(factory()));

    /// <summary>Returns the given responses in order; an extra request fails the test with a clear message.</summary>
    public static StubHandler Sequence(params HttpResponseMessage[] responses)
    {
        var queue = new Queue<HttpResponseMessage>(responses);
        return new StubHandler((req, _) => queue.Count > 0
            ? Task.FromResult(queue.Dequeue())
            : throw new InvalidOperationException($"Unexpected extra request to {req.RequestUri}"));
    }

    public static StubHandler Throwing(Exception ex) =>
        new((_, _) => Task.FromException<HttpResponseMessage>(ex));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _requests.Add((request.Method, request.RequestUri!));
        return await _responder(request, cancellationToken);
    }
}

internal static class Http
{
    public static HttpResponseMessage Ok() => new(HttpStatusCode.OK);

    public static HttpResponseMessage Status(HttpStatusCode code) => new(code);

    public static HttpResponseMessage Redirect(string location, HttpStatusCode code = HttpStatusCode.Found)
    {
        var response = new HttpResponseMessage(code);
        response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
        return response;
    }

    public static HttpClient Client(HttpMessageHandler handler, TimeSpan? timeout = null)
    {
        var client = new HttpClient(handler, disposeHandler: false);
        if (timeout is { } t) client.Timeout = t;
        return client;
    }
}

// =====================================================================
// LookupResult
// =====================================================================

public sealed class LookupResultTests
{
    [Fact]
    public void NewInstance_HasExpectedDefaults()
    {
        var result = new LookupResult();

        Assert.Equal("", result.Address);
        Assert.Equal(0, result.StatusCode);
        Assert.Equal(0u, result.LatencyMilliseconds);
        Assert.False(result.Success);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void Properties_RoundTripAssignedValues()
    {
        var result = new LookupResult
        {
            Address = "https://8.8.8.8/",
            StatusCode = 503,
            LatencyMilliseconds = 250,
            Success = true,
            ErrorMessage = "boom"
        };

        Assert.Equal("https://8.8.8.8/", result.Address);
        Assert.Equal(503, result.StatusCode);
        Assert.Equal(250u, result.LatencyMilliseconds);
        Assert.True(result.Success);
        Assert.Equal("boom", result.ErrorMessage);
    }
}

// =====================================================================
// MonitorHelper.ColdStart
// =====================================================================

public sealed class MonitorHelperColdStartTests
{
    private static readonly DateTime T0 = new(2025, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task ColdStart_NullLastCheckedAt_WithResults_UsesLatestCheckedAtPerTarget()
    {
        var options = TestDb.NewOptions();
        var a = TestDb.NewTarget("A");
        var b = TestDb.NewTarget("B");

        await using (var seed = TestDb.NewContext(options))
        {
            seed.Targets.AddRange(a, b);
            seed.CheckResults.AddRange(
                TestDb.NewResult(a.Id, T0.AddMinutes(1)),
                TestDb.NewResult(a.Id, T0.AddMinutes(30)), // latest for A
                TestDb.NewResult(a.Id, T0.AddMinutes(10)),
                TestDb.NewResult(b.Id, T0.AddMinutes(5)),  // latest for B
                TestDb.NewResult(b.Id, T0.AddMinutes(2)));
            await seed.SaveChangesAsync();
        }

        await using (var ctx = TestDb.NewContext(options))
        {
            await MonitorHelper.ColdStart(ctx);
        }

        var targets = await TestDb.LoadTargetsAsync(options);
        Assert.Equal(T0.AddMinutes(30), targets[a.Id].LastCheckedAt);
        Assert.Equal(T0.AddMinutes(5), targets[b.Id].LastCheckedAt);
    }

    [Fact]
    public async Task ColdStart_NullLastCheckedAt_NoResults_DefaultsToCurrentUtc()
    {
        var options = TestDb.NewOptions();
        var target = TestDb.NewTarget();
        await using (var seed = TestDb.NewContext(options))
        {
            seed.Targets.Add(target);
            await seed.SaveChangesAsync();
        }

        var before = DateTime.UtcNow;
        await using (var ctx = TestDb.NewContext(options))
        {
            await MonitorHelper.ColdStart(ctx);
        }
        var after = DateTime.UtcNow;

        var loaded = (await TestDb.LoadTargetsAsync(options))[target.Id];
        Assert.NotNull(loaded.LastCheckedAt);
        Assert.InRange(loaded.LastCheckedAt!.Value, before, after);
    }

    [Fact]
    public async Task ColdStart_ExistingLastCheckedAt_IsPreserved_EvenIfNewerResultsExist()
    {
        var options = TestDb.NewOptions();
        var existing = T0.AddDays(-3);
        var target = TestDb.NewTarget(lastCheckedAt: existing);

        await using (var seed = TestDb.NewContext(options))
        {
            seed.Targets.Add(target);
            seed.CheckResults.Add(TestDb.NewResult(target.Id, T0)); // newer than existing
            await seed.SaveChangesAsync();
        }

        await using (var ctx = TestDb.NewContext(options))
        {
            await MonitorHelper.ColdStart(ctx);
        }

        var loaded = (await TestDb.LoadTargetsAsync(options))[target.Id];
        Assert.Equal(existing, loaded.LastCheckedAt);
    }

    [Fact]
    public async Task ColdStart_MixedTargets_EachHandledIndependently()
    {
        var options = TestDb.NewOptions();
        var withResults = TestDb.NewTarget("with-results");
        var noResults = TestDb.NewTarget("no-results");
        var alreadySet = TestDb.NewTarget("already-set", lastCheckedAt: T0.AddDays(-10));

        await using (var seed = TestDb.NewContext(options))
        {
            seed.Targets.AddRange(withResults, noResults, alreadySet);
            seed.CheckResults.AddRange(
                TestDb.NewResult(withResults.Id, T0.AddHours(1)),
                TestDb.NewResult(alreadySet.Id, T0.AddHours(2)));
            await seed.SaveChangesAsync();
        }

        var before = DateTime.UtcNow;
        await using (var ctx = TestDb.NewContext(options))
        {
            await MonitorHelper.ColdStart(ctx);
        }
        var after = DateTime.UtcNow;

        var targets = await TestDb.LoadTargetsAsync(options);
        Assert.Equal(T0.AddHours(1), targets[withResults.Id].LastCheckedAt);
        Assert.Equal(T0.AddDays(-10), targets[alreadySet.Id].LastCheckedAt);

        // A target without its own results must NOT borrow another target's timestamp.
        Assert.NotNull(targets[noResults.Id].LastCheckedAt);
        Assert.InRange(targets[noResults.Id].LastCheckedAt!.Value, before, after);
    }

    [Fact]
    public async Task ColdStart_NoTargets_DoesNothing()
    {
        var options = TestDb.NewOptions();
        await using var ctx = TestDb.NewContext(options);

        await MonitorHelper.ColdStart(ctx);

        Assert.Empty(await ctx.Targets.ToListAsync());
    }

    [Fact]
    public async Task ColdStart_CalledTwice_DoesNotChangeValuesSetByFirstRun()
    {
        var options = TestDb.NewOptions();
        var target = TestDb.NewTarget();
        await using (var seed = TestDb.NewContext(options))
        {
            seed.Targets.Add(target);
            seed.CheckResults.Add(TestDb.NewResult(target.Id, T0));
            await seed.SaveChangesAsync();
        }

        await using (var ctx = TestDb.NewContext(options))
            await MonitorHelper.ColdStart(ctx);
        await using (var ctx = TestDb.NewContext(options))
            await MonitorHelper.ColdStart(ctx);

        var loaded = (await TestDb.LoadTargetsAsync(options))[target.Id];
        Assert.Equal(T0, loaded.LastCheckedAt);
    }

    [Fact]
    public async Task ColdStart_PreCancelledToken_ThrowsAndPersistsNothing()
    {
        var options = TestDb.NewOptions();
        var target = TestDb.NewTarget();
        await using (var seed = TestDb.NewContext(options))
        {
            seed.Targets.Add(target);
            seed.CheckResults.Add(TestDb.NewResult(target.Id, T0));
            await seed.SaveChangesAsync();
        }

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await using (var ctx = TestDb.NewContext(options))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => MonitorHelper.ColdStart(ctx, cts.Token));
        }

        var loaded = (await TestDb.LoadTargetsAsync(options))[target.Id];
        Assert.Null(loaded.LastCheckedAt);
    }
}

// =====================================================================
// MonitorHelper.LogAddressCheck
// =====================================================================

public sealed class MonitorHelperLogAddressCheckTests
{
    private static readonly DateTime T0 = new(2025, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    private static async Task<(DbContextOptions<PulseDbContext> Options, Target Target)> SeedAsync(DateTime? lastCheckedAt = null)
    {
        var options = TestDb.NewOptions();
        var target = TestDb.NewTarget(lastCheckedAt: lastCheckedAt);
        await using var ctx = TestDb.NewContext(options);
        ctx.Targets.Add(target);
        await ctx.SaveChangesAsync();
        return (options, target);
    }

    [Theory]
    [InlineData(200, 15u, true, null)]
    [InlineData(404, 87u, false, "HTTP 404 (Not Found)")]
    [InlineData(0, 3000u, false, "Request timed out.")]
    public async Task LogAddressCheck_AddsResultRowWithAllFields(int statusCode, uint latency, bool success, string? error)
    {
        var (options, seeded) = await SeedAsync();
        var lookup = new LookupResult
        {
            Address = seeded.Url,
            StatusCode = statusCode,
            LatencyMilliseconds = latency,
            Success = success,
            ErrorMessage = error
        };

        var before = DateTime.UtcNow;
        await using (var ctx = TestDb.NewContext(options))
        {
            var target = await ctx.Targets.SingleAsync();
            await MonitorHelper.LogAddressCheck(ctx, target, lookup);
        }
        var after = DateTime.UtcNow;

        await using var verify = TestDb.NewContext(options);
        var row = await verify.CheckResults.AsNoTracking().SingleAsync();
        Assert.Equal(seeded.Id, row.TargetId);
        Assert.InRange(row.CheckedAt, before, after);
        Assert.Equal(statusCode, row.StatusCode);
        Assert.Equal(latency, row.LatencyMilliseconds);
        Assert.Equal(success, row.Success);
        Assert.Equal(error, row.ErrorMessage);
    }

    [Fact]
    public async Task LogAddressCheck_SetsTargetLastCheckedAtToResultCheckedAt_InMemoryAndPersisted()
    {
        var (options, seeded) = await SeedAsync();
        Target tracked;

        await using (var ctx = TestDb.NewContext(options))
        {
            tracked = await ctx.Targets.SingleAsync();
            Assert.Null(tracked.LastCheckedAt);

            await MonitorHelper.LogAddressCheck(ctx, tracked, new LookupResult { StatusCode = 200, Success = true });
        }

        await using var verify = TestDb.NewContext(options);
        var row = await verify.CheckResults.AsNoTracking().SingleAsync();
        var persistedTarget = await verify.Targets.AsNoTracking().SingleAsync(t => t.Id == seeded.Id);

        Assert.NotNull(tracked.LastCheckedAt);
        Assert.Equal(row.CheckedAt, tracked.LastCheckedAt);          // in-memory object
        Assert.Equal(row.CheckedAt, persistedTarget.LastCheckedAt);  // persisted via SaveChangesAsync
    }

    [Fact]
    public async Task LogAddressCheck_AdvancesExistingLastCheckedAt()
    {
        var old = T0.AddDays(-7);
        var (options, _) = await SeedAsync(lastCheckedAt: old);

        await using (var ctx = TestDb.NewContext(options))
        {
            var target = await ctx.Targets.SingleAsync();
            await MonitorHelper.LogAddressCheck(ctx, target, new LookupResult { StatusCode = 200, Success = true });
        }

        await using var verify = TestDb.NewContext(options);
        var row = await verify.CheckResults.AsNoTracking().SingleAsync();
        var persisted = await verify.Targets.AsNoTracking().SingleAsync();
        Assert.True(persisted.LastCheckedAt > old);
        Assert.Equal(row.CheckedAt, persisted.LastCheckedAt);
    }

    [Fact]
    public async Task LogAddressCheck_DetachedTarget_IsUpdatedViaUpdate()
    {
        var (options, seeded) = await SeedAsync();

        // 'seeded' is detached here (its seeding context is disposed); LogAddressCheck attaches it via Update().
        await using (var ctx = TestDb.NewContext(options))
        {
            await MonitorHelper.LogAddressCheck(ctx, seeded, new LookupResult { StatusCode = 200, Success = true });
        }

        await using var verify = TestDb.NewContext(options);
        var row = await verify.CheckResults.AsNoTracking().SingleAsync();
        var persisted = await verify.Targets.AsNoTracking().SingleAsync();
        Assert.Equal(row.CheckedAt, persisted.LastCheckedAt);
    }

    [Fact]
    public async Task LogAddressCheck_CalledRepeatedly_AppendsRowsAndTracksLatestCheck()
    {
        var (options, _) = await SeedAsync();

        await using (var ctx = TestDb.NewContext(options))
        {
            var target = await ctx.Targets.SingleAsync();
            await MonitorHelper.LogAddressCheck(ctx, target, new LookupResult { StatusCode = 200, Success = true });
            await MonitorHelper.LogAddressCheck(ctx, target, new LookupResult { StatusCode = 500, Success = false, ErrorMessage = "HTTP 500 (Internal Server Error)" });
        }

        await using var verify = TestDb.NewContext(options);
        var rows = await verify.CheckResults.AsNoTracking().ToListAsync();
        var persisted = await verify.Targets.AsNoTracking().SingleAsync();

        Assert.Equal(2, rows.Count);
        Assert.Equal(rows.Max(r => r.CheckedAt), persisted.LastCheckedAt);
    }

    [Fact]
    public async Task LogAddressCheck_DoesNotTouchOtherTargets()
    {
        var options = TestDb.NewOptions();
        var a = TestDb.NewTarget("A");
        var b = TestDb.NewTarget("B");
        await using (var seed = TestDb.NewContext(options))
        {
            seed.Targets.AddRange(a, b);
            await seed.SaveChangesAsync();
        }

        await using (var ctx = TestDb.NewContext(options))
        {
            var target = await ctx.Targets.SingleAsync(t => t.Id == a.Id);
            await MonitorHelper.LogAddressCheck(ctx, target, new LookupResult { StatusCode = 200, Success = true });
        }

        var targets = await TestDb.LoadTargetsAsync(options);
        Assert.NotNull(targets[a.Id].LastCheckedAt);
        Assert.Null(targets[b.Id].LastCheckedAt);

        await using var verify = TestDb.NewContext(options);
        Assert.All(await verify.CheckResults.AsNoTracking().ToListAsync(), r => Assert.Equal(a.Id, r.TargetId));
    }
}

// =====================================================================
// MonitorHelper.LookupAddressAsync
//
// DNS note: IsAddressSafeAsync only calls Dns.GetHostAddressesAsync for host *names*.
// Every test below that isn't marked [Trait("Category", "Dns")] uses IP-literal URLs
// (8.8.8.8 / 1.1.1.1 / 127.0.0.1 / ...), which short-circuit before any DNS lookup.
// Exclude the DNS-dependent tests with:  dotnet test --filter "Category!=Dns"
// =====================================================================

public sealed class MonitorHelperLookupAddressTests
{
    private const string PublicUrl = "https://8.8.8.8/";
    private const string UnresolvableHost = "https://pulsecheck-nonexistent.invalid/"; // RFC 2606: .invalid never resolves

    private const string BlockedMessage = "Target resolves to a blocked or unresolvable IP address.";

    // ---- Fixture sanity: if this fails, the happy-path tests below are meaningless ----

    [Fact]
    public void Fixture_PublicIpLiteral_IsAcceptedByUrlValidator()
    {
        Assert.True(UrlValidator.TryValidate(PublicUrl, out var error), $"Test fixture URL was rejected: {error}");
    }

    // ---- Initial URL validation (verifies TryValidate is consulted, not its rules) ----

    [Theory]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("ftp://8.8.8.8/file")]
    public async Task Lookup_InitialUrlRejectedByValidator_ReturnsEarlyWithoutSendingRequest(string address)
    {
        Assert.False(UrlValidator.TryValidate(address, out var expectedError),
            "Precondition: UrlValidator must reject this address for the test to be meaningful.");

        var handler = StubHandler.Always(Http.Ok);
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, address);

        Assert.Equal(0, handler.CallCount);
        Assert.False(result.Success);
        Assert.Equal(address, result.Address);
        Assert.Equal(expectedError, result.ErrorMessage); // message comes straight from the validator
        Assert.Equal(0, result.StatusCode);
        Assert.Equal(0u, result.LatencyMilliseconds);     // stopwatch is never started on this path
    }

    // ---- Success / non-success responses ----

    [Theory]
    [InlineData(200)]
    [InlineData(201)]
    [InlineData(204)]
    public async Task Lookup_2xx_IsSuccess(int statusCode)
    {
        var handler = StubHandler.Sequence(Http.Status((HttpStatusCode)statusCode));
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl);

        Assert.True(result.Success);
        Assert.Equal(statusCode, result.StatusCode);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(PublicUrl, result.Address);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(PublicUrl, request.Uri.ToString());
    }

    [Theory]
    [InlineData(403, "Forbidden")]
    [InlineData(404, "Not Found")]
    [InlineData(500, "Internal Server Error")]
    [InlineData(503, "Service Unavailable")]
    public async Task Lookup_NonSuccessStatus_FailsWithHttpErrorMessage(int statusCode, string reason)
    {
        var handler = StubHandler.Sequence(Http.Status((HttpStatusCode)statusCode));
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl);

        Assert.False(result.Success);
        Assert.Equal(statusCode, result.StatusCode);
        Assert.Equal($"HTTP {statusCode} ({reason})", result.ErrorMessage);
        Assert.Equal(1, handler.CallCount);
    }

    // ---- Redirects ----

    [Theory]
    [InlineData("https://8.8.8.8/", "/next", "https://8.8.8.8/next")]                          // relative, root-based
    [InlineData("https://8.8.8.8/a/b", "c", "https://8.8.8.8/a/c")]                            // relative, path-based
    [InlineData("https://8.8.8.8/", "https://1.1.1.1/landing", "https://1.1.1.1/landing")]     // absolute, different host
    public async Task Lookup_Redirect_FollowsLocationAndSucceeds(string start, string location, string expectedSecondUrl)
    {
        var handler = StubHandler.Sequence(Http.Redirect(location), Http.Ok());
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, start);

        Assert.True(result.Success);
        Assert.Equal(200, result.StatusCode);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(start, result.Address); // Address keeps the originally requested URL
        Assert.Equal(2, handler.CallCount);
        Assert.Equal(start, handler.Requests[0].Uri.ToString());
        Assert.Equal(expectedSecondUrl, handler.Requests[1].Uri.ToString());
    }

    [Theory]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(303)]
    [InlineData(307)]
    [InlineData(308)]
    public async Task Lookup_AllRedirectStatusCodes_AreFollowed(int statusCode)
    {
        var handler = StubHandler.Sequence(Http.Redirect("/next", (HttpStatusCode)statusCode), Http.Ok());
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl);

        Assert.True(result.Success);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task Lookup_RedirectChainWithinMaxRedirects_Succeeds()
    {
        var handler = StubHandler.Sequence(Http.Redirect("/1"), Http.Redirect("/2"), Http.Ok());
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl, maxRedirects: 2);

        Assert.True(result.Success);
        Assert.Equal(3, handler.CallCount);
    }

    [Fact]
    public async Task Lookup_RedirectChainExceedsMaxRedirects_Fails()
    {
        var handler = StubHandler.Sequence(Http.Redirect("/1"), Http.Redirect("/2"), Http.Redirect("/3"));
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl, maxRedirects: 2);

        Assert.False(result.Success);
        Assert.Equal("Maximum redirects (2) exceeded.", result.ErrorMessage);
        Assert.Equal(302, result.StatusCode); // last status seen
        Assert.Equal(3, handler.CallCount);   // initial request + 2 followed redirects; the 3rd 3xx is not followed
    }

    [Fact]
    public async Task Lookup_MaxRedirectsZero_FailsOnFirstRedirect()
    {
        var handler = StubHandler.Sequence(Http.Redirect("/next"));
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl, maxRedirects: 0);

        Assert.False(result.Success);
        Assert.Equal("Maximum redirects (0) exceeded.", result.ErrorMessage);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task Lookup_RedirectLoop_StopsAtDefaultMaxRedirects()
    {
        var handler = StubHandler.Always(() => Http.Redirect("/loop"));
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl); // default maxRedirects = 5

        Assert.False(result.Success);
        Assert.Equal("Maximum redirects (5) exceeded.", result.ErrorMessage);
        Assert.Equal(6, handler.CallCount);
    }

    [Theory]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(304)]
    public async Task Lookup_RedirectWithoutLocation_Fails(int statusCode)
    {
        var handler = StubHandler.Sequence(Http.Status((HttpStatusCode)statusCode));
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl);

        Assert.False(result.Success);
        Assert.Equal(statusCode, result.StatusCode);
        Assert.Equal($"HTTP {statusCode} redirect missing Location header.", result.ErrorMessage);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task Lookup_RedirectToNonSuccess_ReportsFinalStatus()
    {
        var handler = StubHandler.Sequence(Http.Redirect("/gone"), Http.Status(HttpStatusCode.NotFound));
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl);

        Assert.False(result.Success);
        Assert.Equal(404, result.StatusCode);
        Assert.Equal("HTTP 404 (Not Found)", result.ErrorMessage);
        Assert.Equal(2, handler.CallCount);
    }

    // ---- Redirect-target validation ----

    [Fact]
    public async Task Lookup_RedirectTargetRejectedByUrlValidator_FailsWithoutRequestingIt()
    {
        const string badTarget = "ftp://8.8.8.8/file";
        Assert.False(UrlValidator.TryValidate(new Uri(badTarget).ToString(), out var expectedError),
            "Precondition: UrlValidator must reject this redirect target for the test to be meaningful.");

        var handler = StubHandler.Sequence(Http.Redirect(badTarget));
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl);

        Assert.False(result.Success);
        Assert.Equal(expectedError, result.ErrorMessage); // proves TryValidate ran on the redirect target
        Assert.Equal(302, result.StatusCode);
        Assert.Equal(1, handler.CallCount);               // the rejected target was never requested
    }

    [Theory]
    [InlineData("https://127.0.0.1/admin")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    public async Task Lookup_RedirectToPrivateIp_IsBlockedWithoutRequestingIt(string blockedTarget)
    {
        // Whether UrlValidator.TryValidate or IsAddressSafeAsync rejects these is an implementation detail;
        // either way the redirect must not be followed. (IP literals => no real DNS lookup.)
        var handler = StubHandler.Sequence(Http.Redirect(blockedTarget), Http.Ok());
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl);

        Assert.False(result.Success);
        Assert.False(string.IsNullOrEmpty(result.ErrorMessage));
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    [Trait("Category", "Dns")] // performs a real DNS query for a name that is guaranteed not to resolve
    public async Task Lookup_RedirectToUnresolvableHost_FailsIsAddressSafe()
    {
        Assert.True(UrlValidator.TryValidate(UnresolvableHost, out var error),
            $"Precondition: validator must accept the .invalid host so IsAddressSafeAsync is reached. Got: {error}");

        var handler = StubHandler.Sequence(Http.Redirect(UnresolvableHost), Http.Ok());
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl);

        Assert.False(result.Success);
        Assert.Equal(BlockedMessage, result.ErrorMessage);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    [Trait("Category", "Dns")] // real DNS query, see above
    public async Task Lookup_InitialUnresolvableHost_FailsIsAddressSafeWithoutRequest()
    {
        Assert.True(UrlValidator.TryValidate(UnresolvableHost, out var error),
            $"Precondition: validator must accept the .invalid host so IsAddressSafeAsync is reached. Got: {error}");

        var handler = StubHandler.Always(Http.Ok);
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, UnresolvableHost);

        Assert.False(result.Success);
        Assert.Equal(BlockedMessage, result.ErrorMessage);
        Assert.Equal(0, handler.CallCount);
    }

    // ---- Latency ----

    [Fact]
    public async Task Lookup_Success_RecordsElapsedLatency()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(100, ct);
            return Http.Ok();
        });
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl);

        // LatencyMilliseconds is a uint, so "non-negative" is guaranteed by the type;
        // assert it actually measured the (stubbed) delay instead.
        Assert.InRange(result.LatencyMilliseconds, 80u, 10_000u);
    }

    [Fact]
    public async Task Lookup_Failure_StillRecordsLatency()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(60, ct);
            throw new HttpRequestException("connection refused");
        });
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl);

        Assert.False(result.Success);
        Assert.InRange(result.LatencyMilliseconds, 40u, 10_000u);
    }

    // ---- Exception mapping ----

    [Fact]
    public async Task Lookup_HttpRequestException_IsMappedToErrorMessage()
    {
        var handler = StubHandler.Throwing(new HttpRequestException("connection refused"));
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl);

        Assert.False(result.Success);
        Assert.Equal("connection refused", result.ErrorMessage);
        Assert.Equal(0, result.StatusCode);
    }

    [Fact]
    public async Task Lookup_UnexpectedException_IsMappedToErrorMessage()
    {
        var handler = StubHandler.Throwing(new InvalidOperationException("boom"));
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl);

        Assert.False(result.Success);
        Assert.Equal("boom", result.ErrorMessage);
    }

    [Fact]
    public async Task Lookup_HandlerThrowsOperationCanceled_WithoutExternalCancellation_ReportsTimeout()
    {
        var handler = StubHandler.Throwing(new TaskCanceledException("simulated timeout"));
        using var client = Http.Client(handler);

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl, cancellationToken: CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Request timed out.", result.ErrorMessage);
    }

    [Fact]
    public async Task Lookup_RealHttpClientTimeout_ReportsTimeout()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return Http.Ok();
        });
        using var client = Http.Client(handler, timeout: TimeSpan.FromMilliseconds(100));

        var result = await MonitorHelper.LookupAddressAsync(client, PublicUrl);

        Assert.False(result.Success);
        Assert.Equal("Request timed out.", result.ErrorMessage);
    }

    // ---- External cancellation ----

    private static async Task<(Task<LookupResult> Lookup, CancellationTokenSource Cts)> StartInFlightLookupAsync()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return Http.Ok();
        });
        var client = Http.Client(handler);
        var cts = new CancellationTokenSource();

        var lookup = MonitorHelper.LookupAddressAsync(client, PublicUrl, cancellationToken: cts.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5)); // request is now in flight
        cts.Cancel();
        return (lookup, cts);
    }

    [Fact]

    public async Task Lookup_ExternalCancellation_ShouldPropagateOperationCanceledException()
    {
        var (lookup, cts) = await StartInFlightLookupAsync();
        using var _ = cts;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup);
    }
}
