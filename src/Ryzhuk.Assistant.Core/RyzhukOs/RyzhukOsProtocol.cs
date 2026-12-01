using System.Net;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.RyzhukOs;

/// <summary>Fixed result codes of the Ryzhuk OS adapter client for protocol and endpoint refusals (TASK-019c). Carried in <see cref="RyzhukOsAdapterResult{T}.Error"/>.</summary>
public static class RyzhukOsProtocolCodes
{
    /// <summary>The legacy peer-token protocol is never used toward a non-loopback endpoint, and the signed 1.2 transport is not available yet.</summary>
    public const string Insecure = "ryzhuk_os_protocol_insecure";

    /// <summary>The peer advertises only protocol versions this assistant does not know.</summary>
    public const string Unsupported = "ryzhuk_os_protocol_unsupported";

    /// <summary>The configured adapter URL is unusable (unparseable, not http/https, or carrying userinfo). No request is sent.</summary>
    public const string EndpointInvalid = "ryzhuk_os_endpoint_invalid";

    /// <summary>The peer answered 3xx. Redirects are never followed: the peer token must not travel to a different target.</summary>
    public const string RedirectRefused = "ryzhuk_os_redirect_refused";
}

/// <summary>Outcome of the protocol negotiation with a Ryzhuk OS adapter (TASK-019c, D3).</summary>
public enum RyzhukOsProtocolNegotiation
{
    /// <summary>Token protocol only (labelled 1.0 by Ryzhuk OS, 1.1 by RFC-022; both accepted, or no version advertised).</summary>
    Legacy,

    /// <summary>The peer advertises signed peer envelope 1.2. The 1.2 wire transport is not implemented yet.</summary>
    Signed12,

    /// <summary>The peer advertises only versions this assistant does not know.</summary>
    Unsupported,
}

/// <summary>Wire values of <see cref="RyzhukOsProtocolStatusDto.Mode"/>.</summary>
public static class RyzhukOsProtocolModes
{
    public const string Legacy = "legacy";
    public const string Signed12Capable = "signed_1_2_capable";
    public const string Insecure = "insecure";
    public const string Unsupported = "unsupported";
}

/// <summary>
/// Classified adapter endpoint. <see cref="IsValid"/> is false for URLs that must never be contacted
/// (unparseable, non-http(s), userinfo). <see cref="IsLoopback"/> is true only for an IP literal
/// in 127.0.0.0/8 or ::1 (an IPv4-mapped IPv6 literal counts after mapping to IPv4); DNS names,
/// including "localhost", are NOT loopback because name resolution is outside our control.
/// </summary>
public sealed record RyzhukOsEndpoint(bool IsValid, bool IsLoopback, string? Host);

public static class RyzhukOsEndpointClassifier
{
    public static RyzhukOsEndpoint Classify(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return new RyzhukOsEndpoint(false, false, null);
        }

        // Host only, never userinfo/path/query: safe to log.
        var host = uri.Host;
        if ((uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || uri.UserInfo.Length > 0)
        {
            return new RyzhukOsEndpoint(false, false, host);
        }

        var loopback = uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6
            && IPAddress.TryParse(uri.DnsSafeHost, out var ip)
            && IsLoopbackAddress(ip);
        return new RyzhukOsEndpoint(true, loopback, host);
    }

    private static bool IsLoopbackAddress(IPAddress ip)
    {
        // A zone id ("[::1%1]") scopes the address to an interface: not a plain loopback literal, fail closed.
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && ip.ScopeId != 0)
        {
            return false;
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        return IPAddress.IsLoopback(ip);
    }
}

public static class RyzhukOsProtocolNegotiator
{
    private static readonly string[] LegacyVersions = ["1.0", "1.1"];
    private const string SignedVersion = "1.2";

    /// <summary>
    /// Negotiates from the GET /identity body. Accepts <c>protocolVersion</c> plus the optional
    /// <c>protocolVersions</c> array (camelCase as emitted by Ryzhuk OS, or snake_case). A signed 1.2
    /// advertisement wins; otherwise any legacy version selects <see cref="RyzhukOsProtocolNegotiation.Legacy"/>;
    /// only unknown versions give <see cref="RyzhukOsProtocolNegotiation.Unsupported"/>. No version at all
    /// is a pre-negotiation peer and stays legacy (it is still bound to loopback by the endpoint rule).
    /// </summary>
    public static RyzhukOsProtocolNegotiation Negotiate(JsonElement identity)
    {
        var versions = new List<string>();
        if (identity.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in identity.EnumerateObject())
            {
                var name = property.Name.Replace("_", string.Empty, StringComparison.Ordinal);
                if (string.Equals(name, "protocolVersion", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String)
                {
                    versions.Add(property.Value.GetString()!);
                }
                else if (string.Equals(name, "protocolVersions", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.Array)
                {
                    versions.AddRange(property.Value.EnumerateArray()
                        .Where(v => v.ValueKind == JsonValueKind.String)
                        .Select(v => v.GetString()!));
                }
            }
        }

        var normalized = versions.Select(v => v.Trim()).Where(v => v.Length > 0).ToArray();
        if (normalized.Length == 0)
        {
            return RyzhukOsProtocolNegotiation.Legacy;
        }

        if (normalized.Contains(SignedVersion, StringComparer.Ordinal))
        {
            return RyzhukOsProtocolNegotiation.Signed12;
        }

        return normalized.Any(v => LegacyVersions.Contains(v, StringComparer.Ordinal))
            ? RyzhukOsProtocolNegotiation.Legacy
            : RyzhukOsProtocolNegotiation.Unsupported;
    }

    /// <summary>The status mode for an endpoint and its last negotiation (null = not negotiated yet). Fail closed: an unusable or non-loopback endpoint never reports legacy.</summary>
    public static string ModeFor(RyzhukOsEndpoint endpoint, RyzhukOsProtocolNegotiation? negotiated)
    {
        if (!endpoint.IsValid)
        {
            return RyzhukOsProtocolModes.Insecure;
        }

        return negotiated switch
        {
            RyzhukOsProtocolNegotiation.Unsupported => RyzhukOsProtocolModes.Unsupported,
            RyzhukOsProtocolNegotiation.Signed12 => RyzhukOsProtocolModes.Signed12Capable,
            _ => endpoint.IsLoopback ? RyzhukOsProtocolModes.Legacy : RyzhukOsProtocolModes.Insecure,
        };
    }
}
