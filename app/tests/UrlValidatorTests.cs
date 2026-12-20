using PulseCheck.Shared.Utils;

namespace PulseCheck.Tests;

public sealed class UrlValidatorTests
{
    [Theory]
    [InlineData("https://example.com")]
    [InlineData("https://example.com/health?x=1")]
    [InlineData("https://sub.example.co.uk:8443/path")]
    [InlineData("https://93.184.216.34")]
    [InlineData("https://[2606:4700:4700::1111]")]
    [InlineData("https://172.15.0.1")]   // just below 172.16/12
    [InlineData("https://172.32.0.1")]   // just above 172.16/12
    public void Valid_PublicHttpsUrls_AreAccepted(string url)
    {
        Assert.True(UrlValidator.TryValidate(url, out var error), error);
        Assert.Null(error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url")]
    [InlineData("example.com")]
    [InlineData("https://")]
    [InlineData("http://example.com")]
    [InlineData("ftp://example.com")]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://localhost")]
    [InlineData("https://foo.localhost")]
    [InlineData("https://127.0.0.1")]
    [InlineData("https://[::1]")]
    [InlineData("https://0.0.0.0")]
    [InlineData("https://10.0.0.1")]
    [InlineData("https://172.16.0.1")]
    [InlineData("https://172.31.255.255")]
    [InlineData("https://192.168.1.1")]
    [InlineData("https://100.64.0.1")]
    [InlineData("https://169.254.169.254")]
    [InlineData("https://[fe80::1]")]
    [InlineData("https://[fd00::1]")]
    [InlineData("https://[::ffff:10.0.0.1]")]
    [InlineData("https://2130706433")]
    [InlineData("https://intranet")]
    [InlineData("https://printer.local")]
    [InlineData("https://db.internal")]
    [InlineData("https://user:pass@example.com")]
    public void Invalid_UnsafeOrMalformedUrls_AreRejectedWithMessage(string? url)
    {
        Assert.False(UrlValidator.TryValidate(url, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}