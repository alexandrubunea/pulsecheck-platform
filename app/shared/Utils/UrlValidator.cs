using System.Net;
using System.Net.Sockets;

namespace PulseCheck.Shared.Utils;

public static class UrlValidator
{
    private static readonly string[] BlockedSuffixes =
        { ".localhost", ".local", ".internal", ".localdomain", ".lan", ".home.arpa", ".corp", ".intranet" };

    public static bool TryValidate(string? url, out string? error)
    {
        error = null;

        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return Fail("URL is missing or malformed.", out error);

        if (uri.Scheme != Uri.UriSchemeHttps)
            return Fail("Only https:// URLs are allowed.", out error);

        if (!string.IsNullOrEmpty(uri.UserInfo))
            return Fail("URLs with credentials are not allowed.", out error);

        var host = uri.IdnHost.Trim('[', ']').TrimEnd('.').ToLowerInvariant();
        if (host.Length == 0)
            return Fail("URL has no host.", out error);

        if (IPAddress.TryParse(host, out var ip))
            return IsPublic(ip) ? true : Fail("Target address is not publicly routable.", out error);

        if (host == "localhost" || !host.Contains('.') || BlockedSuffixes.Any(host.EndsWith))
            return Fail("Internal or local hostnames are not allowed.", out error);

        return true;
    }
    
    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return false;

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return !(b[0] == 0 || b[0] == 10 || b[0] >= 224
                  || (b[0] == 100 && b[1] is >= 64 and <= 127)
                  || (b[0] == 169 && b[1] == 254)
                  || (b[0] == 172 && b[1] is >= 16 and <= 31)
                  || (b[0] == 192 && b[1] == 168));
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = ip.GetAddressBytes();
            return !(ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || (b[0] & 0xFE) == 0xFC);
        }

        return false;
    }

    private static bool Fail(string message, out string? error)
    {
        error = message;
        return false;
    }

}