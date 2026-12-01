using System.Net;
using Ryzhuk.Assistant.Core.Research;

namespace Ryzhuk.Assistant.Tests.Research;

public sealed class SsrfGuardTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.255.255.254")]
    [InlineData("::1")]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    [InlineData("0.1.2.3")]
    [InlineData("10.0.0.1")]
    [InlineData("10.255.255.255")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("169.254.0.1")]
    [InlineData("100.64.0.1")]
    [InlineData("100.127.255.254")]
    [InlineData("192.0.0.8")]
    [InlineData("192.0.2.1")]
    [InlineData("192.88.99.1")]
    [InlineData("198.18.0.1")]
    [InlineData("198.19.255.255")]
    [InlineData("198.51.100.7")]
    [InlineData("203.0.113.7")]
    [InlineData("224.0.0.1")]
    [InlineData("239.255.255.250")]
    [InlineData("240.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("fd00::1")]
    [InlineData("fc00::1")]
    [InlineData("fe80::1")]
    [InlineData("febf::1")]
    [InlineData("fec0::1")]
    [InlineData("ff02::1")]
    [InlineData("2001:db8::1")]
    [InlineData("3fff::1")]
    [InlineData("100::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:169.254.169.254")]
    [InlineData("::ffff:10.1.2.3")]
    [InlineData("::127.0.0.1")]
    [InlineData("64:ff9b::a9fe:a9fe")]
    [InlineData("64:ff9b::7f00:1")]
    [InlineData("64:ff9b:1::1")]
    [InlineData("2002:7f00:1::1")]
    [InlineData("2002:a9fe:a9fe::1")]
    [InlineData("2002:0a00:0001::1")]
    [InlineData("2001:0:4136:e378:8000:63bf:3fff:fdd2")]
    public void IsForbidden_ForbiddenAddressClasses(string address) =>
        Assert.True(SsrfGuard.IsForbidden(IPAddress.Parse(address)), address);

    [Theory]
    [InlineData("93.184.216.34")]
    [InlineData("8.8.8.8")]
    [InlineData("172.15.255.255")]
    [InlineData("172.32.0.1")]
    [InlineData("100.63.255.255")]
    [InlineData("100.128.0.1")]
    [InlineData("198.17.255.255")]
    [InlineData("198.20.0.1")]
    [InlineData("223.255.255.255")]
    [InlineData("2606:4700::1")]
    [InlineData("2a00:1450:4001:81b::200e")]
    [InlineData("::ffff:93.184.216.34")]
    [InlineData("64:ff9b::5db8:d822")]
    [InlineData("2002:5db8:d822::1")]
    public void IsForbidden_PublicAddressesAllowed(string address) =>
        Assert.False(SsrfGuard.IsForbidden(IPAddress.Parse(address)), address);

    private static SsrfGuard NewGuard() => new(new WebFetchOptions());

    private static string ReasonOf(string url)
    {
        var ex = Assert.Throws<WebFetchRefusedException>(() => NewGuard().ValidateUri(new Uri(url, UriKind.RelativeOrAbsolute)));
        return ex.Reason;
    }

    [Theory]
    [InlineData("file:///etc/passwd", WebFetchReasons.Scheme)]
    [InlineData("ftp://example.com/x", WebFetchReasons.Scheme)]
    [InlineData("gopher://example.com/", WebFetchReasons.Scheme)]
    [InlineData("/relative/path", WebFetchReasons.Scheme)]
    [InlineData("http://user:pw@example.com/", WebFetchReasons.Host)]
    [InlineData("http://user@example.com/", WebFetchReasons.Host)]
    [InlineData("http://localhost/", WebFetchReasons.Host)]
    [InlineData("http://LOCALHOST:80/", WebFetchReasons.Host)]
    [InlineData("http://localhost./", WebFetchReasons.Host)]
    [InlineData("http://app.localhost/", WebFetchReasons.Host)]
    [InlineData("http://printer.local/", WebFetchReasons.Host)]
    [InlineData("http://vault.internal/", WebFetchReasons.Host)]
    [InlineData("http://127.0.0.1/", WebFetchReasons.ForbiddenAddress)]
    [InlineData("http://127.1/", WebFetchReasons.ForbiddenAddress)]
    [InlineData("http://2130706433/", WebFetchReasons.ForbiddenAddress)]
    [InlineData("http://0x7f000001/", WebFetchReasons.ForbiddenAddress)]
    [InlineData("http://0x7f.0.0.1/", WebFetchReasons.ForbiddenAddress)]
    [InlineData("http://017700000001/", WebFetchReasons.ForbiddenAddress)]
    [InlineData("http://169.254.169.254/latest/meta-data", WebFetchReasons.ForbiddenAddress)]
    [InlineData("http://[::1]/", WebFetchReasons.ForbiddenAddress)]
    [InlineData("http://[::ffff:127.0.0.1]/", WebFetchReasons.ForbiddenAddress)]
    [InlineData("http://[64:ff9b::a9fe:a9fe]/", WebFetchReasons.ForbiddenAddress)]
    [InlineData("http://[fd00::1]:80/", WebFetchReasons.ForbiddenAddress)]
    [InlineData("http://example.com:22/", WebFetchReasons.Port)]
    [InlineData("https://example.com:8443/", WebFetchReasons.Port)]
    [InlineData("http://93.184.216.34:6379/", WebFetchReasons.Port)]
    public void ValidateUri_Refused(string url, string reason) => Assert.Equal(reason, ReasonOf(url));

    [Theory]
    [InlineData("http://example.com/")]
    [InlineData("https://example.com/a/b?q=1#frag")]
    [InlineData("https://example.com:443/")]
    [InlineData("http://example.com:80/x")]
    [InlineData("http://93.184.216.34/")]
    [InlineData("http://[2606:4700::1]/")]
    [InlineData("https://xn--bcher-kva.example/")]
    public void ValidateUri_PublicTargetsAccepted(string url) => NewGuard().ValidateUri(new Uri(url));

    [Theory]
    [InlineData("http://0177.0.0.1/")]
    [InlineData("http://0300.0250.0.1/")]
    [InlineData("http://1.2.3.4.5/")]
    [InlineData("http://example.0x1/")]
    [InlineData("http://123/")]
    public void ValidateUri_AmbiguousNumericHostsRefused(string url)
    {
        var reason = ReasonOf(url);
        Assert.Contains(reason, new[] { WebFetchReasons.ForbiddenAddress, WebFetchReasons.Host });
    }

    [Fact]
    public void ValidateUri_PortAllowListComesFromOptions()
    {
        var guard = new SsrfGuard(new WebFetchOptions { AllowedPorts = [8080] });
        guard.ValidateUri(new Uri("http://example.com:8080/"));
        Assert.Equal(WebFetchReasons.Port, Assert.Throws<WebFetchRefusedException>(() => guard.ValidateUri(new Uri("http://example.com/"))).Reason);
    }
}
