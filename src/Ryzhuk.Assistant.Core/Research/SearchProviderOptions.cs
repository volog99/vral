using System.Net;
using System.Net.Sockets;

namespace Ryzhuk.Assistant.Core.Research;

/// <summary>Which search provider turns a question into pages (TASK-045d), bound from the <c>Research:Search</c> configuration section.</summary>
public sealed class SearchProviderOptions
{
    public const string SectionName = "Research:Search";

    public const string ProviderNone = "none";
    public const string ProviderSearxNg = "searxng";

    /// <summary><c>none</c> (default: the owner lists the pages) or <c>searxng</c>.</summary>
    public string Provider { get; init; } = ProviderNone;

    /// <summary>The SearxNG instance: loopback, or a host the owner lists in <see cref="AllowedHosts"/>. Owner configuration only; nothing a run or a result can change.</summary>
    public string BaseUrl { get; init; } = "http://127.0.0.1:8888";

    /// <summary>Exact hosts (names or IP literals, case-insensitive) the owner accepts for <see cref="BaseUrl"/> besides loopback. Empty by default. Link-local, metadata, unspecified and multicast addresses are refused even when listed.</summary>
    public string[] AllowedHosts { get; init; } = [];

    public int TimeoutSeconds { get; init; } = 10;

    /// <summary>Addresses kept from one answer, whatever the run asks for.</summary>
    public int MaxResults { get; init; } = 10;

    /// <summary>Bytes read from one answer; a larger one is a failure, never a truncated parse.</summary>
    public int MaxResponseBytes { get; init; } = 1_048_576;

    public bool IsSearxNg => string.Equals(Provider, ProviderSearxNg, StringComparison.OrdinalIgnoreCase);

    /// <summary>Throws when the configuration is unusable, so a wrong value stops the host at startup instead of failing runs later.</summary>
    public void Validate()
    {
        if (!IsSearxNg && !string.Equals(Provider, ProviderNone, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Research:Search:Provider must be '{ProviderNone}' or '{ProviderSearxNg}'.", nameof(Provider));

        ArgumentOutOfRangeException.ThrowIfLessThan(TimeoutSeconds, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(TimeoutSeconds, 60);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxResults, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxResults, 20);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxResponseBytes, 1024);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxResponseBytes, 8 * 1024 * 1024);

        ValidateBaseUrl(BaseUrl, AllowedHosts ?? []);
    }

    private static void ValidateBaseUrl(string baseUrl, string[] allowedHosts)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.UserInfo.Length > 0
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0
            || !(IsLoopbackHost(uri) || IsAllowlisted(uri, allowedHosts)))
        {
            throw new ArgumentException("Research:Search:BaseUrl must be an http(s) loopback address (127.0.0.0/8, [::1] or localhost) or a host listed in Research:Search:AllowedHosts, without credentials, query or fragment.", nameof(BaseUrl));
        }
    }

    private static bool IsAllowlisted(Uri uri, string[] allowedHosts)
    {
        var host = uri.Host.Trim('[', ']').TrimEnd('.');
        if (IsNeverAllowed(host))
            return false;

        return allowedHosts.Any(a => a is { Length: > 0 } && string.Equals(a.Trim().Trim('[', ']').TrimEnd('.'), host, StringComparison.OrdinalIgnoreCase));
    }

    // Metadata services and link-local/unspecified/multicast ranges are a fixed refusal: no owner list can open them.
    private static bool IsNeverAllowed(string host)
    {
        host = host.TrimEnd('.');
        if (host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "metadata", StringComparison.OrdinalIgnoreCase)
            || host.Contains('%', StringComparison.Ordinal))
        {
            return true;
        }

        return IPAddress.TryParse(host, out var address) && IsNeverAllowedAddress(address);
    }

    /// <summary>Also applied by the connection itself to every address a listed name resolves to (a name can resolve anywhere).</summary>
    internal static bool IsNeverAllowedAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal || address.IsIPv6Multicast || address.IsIPv6SiteLocal || (address.AddressFamily == AddressFamily.InterNetworkV6 && (address.GetAddressBytes()[0] & 0xFE) == 0xFC))
            return true;

        if (address.AddressFamily != AddressFamily.InterNetwork)
            return false;

        var b = address.GetAddressBytes();
        return b[0] == 0 || b[0] >= 224 || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] == 100 && b[2] == 100 && b[3] == 200);
    }

    // Uri already canonicalises shorthand such as "127.1"; "localhost." and IPv4-mapped IPv6 are deliberately not accepted.
    private static bool IsLoopbackHost(Uri uri)
    {
        if (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
            return true;

        if (!IPAddress.TryParse(uri.Host.Trim('[', ']'), out var address))
            return false;

        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => address.GetAddressBytes()[0] == 127,
            AddressFamily.InterNetworkV6 => address.Equals(IPAddress.IPv6Loopback),
            _ => false,
        };
    }
}
