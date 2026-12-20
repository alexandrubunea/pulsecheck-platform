using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Diagnostics;
using PulseCheck.Shared;
using PulseCheck.Shared.Models;
using PulseCheck.Shared.Utils;

public sealed class LookupResult
{
    public string Address { get; set; } = "";
    public int StatusCode { get; set; } = 0;
    public uint LatencyMilliseconds { get; set; } = 0;
    public bool Success { get; set; } = false;
    public string? ErrorMessage { get; set; } = null;
}

public static class MonitorHelper
{
    public static async Task ColdStart(PulseDbContext dbContext, CancellationToken cancellationToken = default)
    {
        var currentTimestamp = DateTime.UtcNow;

        var latestChecksByTarget = await dbContext.CheckResults
            .AsNoTracking()
            .GroupBy(c => c.TargetId)
            .Select(g => new { TargetId = g.Key, LastCheckedAt = g.Max(c => c.CheckedAt) })
            .ToDictionaryAsync(x => x.TargetId, x => (DateTime?)x.LastCheckedAt, cancellationToken);

        var targets = await dbContext.Targets.ToListAsync(cancellationToken);

        foreach (var target in targets)
        {
            if (target.LastCheckedAt is null)
            {
                target.LastCheckedAt = latestChecksByTarget.GetValueOrDefault(target.Id) ?? currentTimestamp;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public static async Task LogAddressCheck(PulseDbContext dbContext, Target target, LookupResult lookupResult, CancellationToken cancellationToken = default)
    {
        var currentTimestamp = DateTime.UtcNow;

        dbContext.CheckResults.Add(new Result
        {
            TargetId = target.Id,
            CheckedAt = currentTimestamp,
            StatusCode = lookupResult.StatusCode,
            LatencyMilliseconds = lookupResult.LatencyMilliseconds,
            Success = lookupResult.Success,
            ErrorMessage = lookupResult.ErrorMessage
        });

        target.LastCheckedAt = currentTimestamp;
        dbContext.Targets.Update(target);

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public static async Task<LookupResult> LookupAddressAsync(HttpClient httpClient, string address, uint maxRedirects = 5, CancellationToken cancellationToken = default)
    {
        var lookupResult = new LookupResult
        {
            Address = address,
            LatencyMilliseconds = 0,
            Success = false,
            ErrorMessage = null
        };

        if (!UrlValidator.TryValidate(address, out var validationError))
        {
            lookupResult.ErrorMessage = validationError;
            return lookupResult;
        }

        var currentUri = new Uri(address);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            for (uint hop = 0; ; hop++)
            {
                if (!UrlValidator.TryValidate(currentUri.ToString(), out var hopValidationError))
                {
                    lookupResult.ErrorMessage = hopValidationError;
                    return lookupResult;
                }

                if (!await IsAddressSafeAsync(currentUri, cancellationToken))
                {
                    lookupResult.ErrorMessage = "Target resolves to a blocked or unresolvable IP address.";
                    return lookupResult;
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
                using var response = await httpClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken);

                var statusCode = (int)response.StatusCode;
                lookupResult.StatusCode = statusCode;

                if (statusCode is >= 300 and < 400)
                {
                    if (hop >= maxRedirects)
                    {
                        lookupResult.ErrorMessage = $"Maximum redirects ({maxRedirects}) exceeded.";
                        return lookupResult;
                    }

                    if (response.Headers.Location is null)
                    {
                        lookupResult.ErrorMessage = $"HTTP {statusCode} redirect missing Location header.";
                        return lookupResult;
                    }

                    currentUri = response.Headers.Location.IsAbsoluteUri
                        ? response.Headers.Location
                        : new Uri(currentUri, response.Headers.Location);
                    continue;
                }

                lookupResult.Success = response.IsSuccessStatusCode;
                if (!lookupResult.Success)
                {
                    lookupResult.ErrorMessage = $"HTTP {statusCode} ({response.ReasonPhrase})";
                }

                return lookupResult;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            lookupResult.ErrorMessage = "Request timed out.";
            return lookupResult;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            lookupResult.ErrorMessage = ex.Message;
            return lookupResult;
        }
        catch (Exception ex)
        {
            lookupResult.ErrorMessage = ex.Message;
            return lookupResult;
        }
        finally
        {
            stopwatch.Stop();
            lookupResult.LatencyMilliseconds = (uint)stopwatch.ElapsedMilliseconds;
        }
    }

    private static async Task<bool> IsAddressSafeAsync(Uri uri, CancellationToken cancellationToken)
    {
        var host = uri.IdnHost.Trim('[', ']').TrimEnd('.');

        if (IPAddress.TryParse(host, out var literalIp))
        {
            return UrlValidator.IsPublic(literalIp);
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
            return addresses.Length > 0 && addresses.All(UrlValidator.IsPublic);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }
}