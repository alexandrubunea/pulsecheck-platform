using PulseCheck.Shared;
using PulseCheck.Shared.Models;

public static class MonitorHelper
{
    public static async Task ColdStart(PulseDbContext dbContext, CancellationToken cancellationToken = default)
    {
    }

    public static async Task LogAddressCheck(PulseDbContext dbContext, Target target, Result checkResult, CancellationToken cancellationToken = default)
    {
    }

    public static async Task<Result> LookupAddressAsync(HttpClient httpClient, string address, uint maxRedirects = 5, CancellationToken cancellationToken = default)
    {
        return new Result();
    }
}