using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace Ryzhuk.Assistant.Core.Research;

/// <summary>
/// Address policy of the web fetcher (TASK-045a): which URLs may be requested and which resolved addresses may be
/// connected to. Everything that is not a plain public unicast address is forbidden; there is no switch to relax it.
/// </summary>
public sealed class SsrfGuard
{
    private static readonly string[] ForbiddenHostSuffixes = [".localhost", ".local", ".internal"];

    private readonly HashSet<int> _allowedPorts;

    public SsrfGuard(WebFetchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _allowedPorts = [.. options.AllowedPorts];
    }

    /// <summary>True for every address a fetch must never connect to, including IPv6 forms that embed a forbidden IPv4 address.</summary>
    public static bool IsForbidden(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        Span<byte> bytes = stackalloc byte[16];
        if (!address.TryWriteBytes(bytes, out var written))
            return true;

        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => IsForbiddenV4(bytes[..written]),
            AddressFamily.InterNetworkV6 => IsForbiddenV6(bytes[..written]),
            _ => true
        };
    }

    /// <summary>
    /// The IPv4 address a NAT64 (64:ff9b::/96) or 6to4 (2002::/16) IPv6 address would be translated to by a gateway;
    /// false for every other address.
    /// </summary>
    internal static bool TryGetEmbeddedIPv4(IPAddress address, [NotNullWhen(true)] out IPAddress? embedded)
    {
        embedded = null;
        if (address.AddressFamily != AddressFamily.InterNetworkV6 || address.IsIPv4MappedToIPv6)
            return false;

        Span<byte> b = stackalloc byte[16];
        if (!address.TryWriteBytes(b, out var written) || written != 16)
            return false;

        if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b && b[4..12].IndexOfAnyExcept((byte)0) < 0)
        {
            embedded = new IPAddress(b[12..16]);
            return true;
        }

        if (b[0] == 0x20 && b[1] == 0x02)
        {
            embedded = new IPAddress(b[2..6]);
            return true;
        }

        return false;
    }

    private static bool IsForbiddenV4(ReadOnlySpan<byte> b)
    {
        int a = b[0], second = b[1], third = b[2];
        return a == 0                                                 // 0.0.0.0/8 "this network" (incl. unspecified)
            || a == 10                                                // RFC 1918
            || (a == 100 && second is >= 64 and <= 127)               // CGNAT 100.64.0.0/10
            || a == 127                                               // loopback
            || (a == 169 && second == 254)                            // link-local, cloud metadata
            || (a == 172 && second is >= 16 and <= 31)                // RFC 1918
            || (a == 192 && second == 0 && third is 0 or 2)           // 192.0.0.0/24 protocol assignments, 192.0.2.0/24 documentation
            || (a == 192 && second == 88 && third == 99)              // 6to4 relay anycast
            || (a == 192 && second == 168)                            // RFC 1918
            || (a == 198 && second is 18 or 19)                       // benchmarking 198.18.0.0/15
            || (a == 198 && second == 51 && third == 100)             // documentation
            || (a == 203 && second == 0 && third == 113)              // documentation
            || a >= 224;                                              // multicast, reserved 240/4, broadcast
    }

    private static bool IsForbiddenV6(ReadOnlySpan<byte> b)
    {
        // ::/96 covers the unspecified address, loopback and the deprecated IPv4-compatible form.
        if (b[..12].IndexOfAnyExcept((byte)0) < 0)
            return true;

        // NAT64 64:ff9b::/96 is forbidden only when the embedded IPv4 address is; 64:ff9b:1::/48 is local-use space.
        if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b)
        {
            if (b[4..12].IndexOfAnyExcept((byte)0) < 0)
                return IsForbiddenV4(b[12..16]);
            return b[4] == 0x00 && b[5] == 0x01;
        }

        // 6to4 2002::/16 carries the IPv4 address in bits 16..47.
        if (b[0] == 0x20 && b[1] == 0x02)
            return IsForbiddenV4(b[2..6]);

        return (b[0] & 0xFE) == 0xFC                                  // unique local fc00::/7
            || (b[0] == 0xFE && (b[1] & 0xC0) is 0x80 or 0xC0)        // link-local fe80::/10, site-local fec0::/10
            || b[0] == 0xFF                                           // multicast
            || (b[0] == 0x20 && b[1] == 0x01 && b[2] is 0x00 or 0x01) // 2001::/23 IETF assignments, includes Teredo 2001::/32
            || (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8) // documentation 2001:db8::/32
            || (b[0] == 0x3F && b[1] == 0xFF && (b[2] & 0xF0) == 0x00) // documentation 3fff::/20
            || (b[0] == 0x5F && b[1] == 0x00)                         // SRv6 SIDs 5f00::/16
            || (b[0] == 0x01 && b[1] == 0x00 && b[2..8].IndexOfAnyExcept((byte)0) < 0); // discard-only 100::/64
    }

    /// <summary>
    /// Accepts only absolute http(s) URLs without user information, on an allowed port, whose host is not a local
    /// name and, when it is an IP literal (the URI parser has already normalised decimal, octal and hex IPv4 forms),
    /// not a forbidden address. Names are checked again after DNS resolution by the fetcher.
    /// </summary>
    /// <exception cref="WebFetchRefusedException">With reason scheme, port, host or forbidden_address; the message never carries the query.</exception>
    public void ValidateUri(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        if (!uri.IsAbsoluteUri || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new WebFetchRefusedException(WebFetchReasons.Scheme, "Only absolute http and https URLs may be fetched.");

        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new WebFetchRefusedException(WebFetchReasons.Host, "URLs with user information are refused.");

        var host = uri.DnsSafeHost.TrimEnd('.');
        if (host.Length == 0)
            throw new WebFetchRefusedException(WebFetchReasons.Host, "The URL has no host.");

        if (!_allowedPorts.Contains(uri.Port))
            throw new WebFetchRefusedException(WebFetchReasons.Port, $"Port {uri.Port} is not allowed.");

        if (IPAddress.TryParse(host, out var literal))
        {
            if (IsForbidden(literal))
                throw new WebFetchRefusedException(WebFetchReasons.ForbiddenAddress, "The URL points to a forbidden address.");
            return;
        }

        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || ForbiddenHostSuffixes.Any(suffix => host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
            throw new WebFetchRefusedException(WebFetchReasons.Host, $"The host '{host}' is a local name.");

        // A name whose last label is numeric or 0x-prefixed is an IPv4 spelling the parser did not normalise
        // (for example 0177.0.0.1); resolvers such as inet_aton would still read it as an address.
        var lastLabel = host[(host.LastIndexOf('.') + 1)..];
        if (lastLabel.All(char.IsAsciiDigit) || lastLabel.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            throw new WebFetchRefusedException(WebFetchReasons.Host, "Numeric host spellings are refused.");
    }
}
