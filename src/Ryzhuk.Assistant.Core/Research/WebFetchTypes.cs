using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Ryzhuk.Assistant.Core.Research;

/// <summary>Stable refusal codes of <see cref="WebFetchRefusedException"/>; they are also the audit reason.</summary>
public static class WebFetchReasons
{
    public const string CapabilityDisabled = "capability_disabled";
    public const string Scheme = "scheme";
    public const string Port = "port";
    public const string Host = "host";
    public const string ForbiddenAddress = "forbidden_address";
    public const string DnsFailed = "dns_failed";
    public const string RedirectLimit = "redirect_limit";
    public const string RedirectForbidden = "redirect_forbidden";
    public const string ContentType = "content_type";
    public const string TooLarge = "too_large";
    public const string Timeout = "timeout";
    public const string HttpStatus = "http_status";
    /// <summary>Connection, TLS or protocol failure after the target passed every check.</summary>
    public const string NetworkError = "network_error";
    /// <summary>Audit-only reason for an unexpected local failure (storage, I/O); no exception text is recorded.</summary>
    public const string InternalError = "internal_error";
}

/// <summary>A fetch was refused; <see cref="Reason"/> is one of <see cref="WebFetchReasons"/>. The message never carries a URL query string.</summary>
public sealed class WebFetchRefusedException(string reason, string message) : Exception(message)
{
    public string Reason { get; } = reason;
}

/// <param name="FinalUri">Address of the last hop with query and fragment removed.</param>
/// <param name="Bytes">Size of the quarantined body.</param>
/// <param name="QuarantinePath">The <c>&lt;sha256&gt;.bin</c> file; it is never executed.</param>
public sealed record WebFetchResult(Uri FinalUri, int StatusCode, string ContentType, long Bytes, string Sha256, string QuarantinePath);

/// <summary>The one place a host name is resolved; the fetcher resolves once per hop and pins the validated answer.</summary>
public interface IWebHostResolver
{
    ValueTask<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken);
}

public sealed class SystemWebHostResolver : IWebHostResolver
{
    public async ValueTask<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) =>
        await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
}

/// <summary>An address assigned to one of this machine's interfaces and the length of the on-link prefix it belongs to.</summary>
public readonly record struct LocalAddress(IPAddress Address, int PrefixLength)
{
    /// <summary>A bare address counts as an exact host match (a full-length prefix).</summary>
    public static implicit operator LocalAddress(IPAddress address) =>
        new(address, address.AddressFamily == AddressFamily.InterNetworkV6 && !address.IsIPv4MappedToIPv6 ? 128 : 32);
}

/// <summary>The addresses (with their on-link prefixes) of this machine's own network interfaces; the fetcher never connects into them.</summary>
public interface ILocalAddressProvider
{
    /// <summary>Called once per hop, so an address that appears or changes while the assistant runs is still covered.</summary>
    IReadOnlyCollection<LocalAddress> GetLocalAddresses();
}

/// <summary>Reads the unicast addresses and prefix lengths of every network interface of this machine; nothing is cached.</summary>
public sealed class NetworkInterfaceLocalAddressProvider : ILocalAddressProvider
{
    public IReadOnlyCollection<LocalAddress> GetLocalAddresses()
    {
        var addresses = new List<LocalAddress>();
        foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            foreach (var unicast in networkInterface.GetIPProperties().UnicastAddresses)
                addresses.Add(new LocalAddress(unicast.Address, unicast.PrefixLength));
        }

        return addresses;
    }
}

/// <summary>Opens the TCP stream to an already validated address; a seam so tests never need a public address.</summary>
internal interface IWebConnector
{
    ValueTask<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken cancellationToken);
}

internal sealed class TcpWebConnector : IWebConnector
{
    public async ValueTask<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken cancellationToken)
    {
        var socket = new Socket(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
