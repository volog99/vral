using System.Net;
using System.Net.Sockets;
using System.Text;
using Ryzhuk.Assistant.Core.Research;

namespace Ryzhuk.Assistant.Tests.Research;

/// <summary>One parsed request of <see cref="FakeWebServer"/>.</summary>
internal sealed record FakeRequest(string Method, string Target, string Host, string Raw);

/// <summary>
/// Minimal HTTP/1.1 server on a loopback socket (one request per connection, <c>Connection: close</c>).
/// Raw sockets give the tests full control of the bytes on the wire (chunked bodies, missing headers, stalls)
/// and an exact count of accepted connections.
/// </summary>
internal sealed class FakeWebServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<FakeRequest, Stream, CancellationToken, Task> _handler;
    private int _accepted;
    private int _disposed;

    public FakeWebServer(Func<FakeRequest, Stream, CancellationToken, Task> handler)
    {
        _handler = handler;
        _listener.Start();
        _ = AcceptLoopAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public int AcceptedConnections => Volatile.Read(ref _accepted);

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception)
            {
                return;
            }

            Interlocked.Increment(ref _accepted);
            _ = ServeAsync(client);
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var head = await ReadHeadAsync(stream, _stop.Token);
                var lines = head.Split("\r\n");
                var requestLine = lines[0].Split(' ');
                var host = lines.Skip(1).Select(l => l.Split(':', 2)).Where(p => p.Length == 2 && p[0].Equals("Host", StringComparison.OrdinalIgnoreCase))
                    .Select(p => p[1].Trim()).FirstOrDefault() ?? string.Empty;
                await _handler(new FakeRequest(requestLine[0], requestLine[1], host, head), stream, _stop.Token);
            }
            catch (Exception)
            {
                // The client aborting (size limit, timeout) is an expected way for a test connection to end.
            }
        }
    }

    private static async Task<string> ReadHeadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new List<byte>();
        var one = new byte[1];
        while (true)
        {
            if (await stream.ReadAsync(one, cancellationToken) == 0)
                break;
            buffer.Add(one[0]);
            var n = buffer.Count;
            if (n >= 4 && buffer[n - 4] == '\r' && buffer[n - 3] == '\n' && buffer[n - 2] == '\r' && buffer[n - 1] == '\n')
                break;
        }

        return Encoding.ASCII.GetString(buffer.ToArray());
    }

    /// <summary>Writes a complete response with a Content-Length framing (the header is overridable to lie about the size).</summary>
    public static async Task RespondAsync(Stream stream, int status, IEnumerable<string> headers, byte[] body, CancellationToken cancellationToken, long? contentLength = null)
    {
        var sb = new StringBuilder();
        sb.Append("HTTP/1.1 ").Append(status).Append(" X\r\n");
        foreach (var header in headers)
            sb.Append(header).Append("\r\n");
        sb.Append("Content-Length: ").Append(contentLength ?? body.Length).Append("\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), cancellationToken);
        await stream.WriteAsync(body, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    /// <summary>Writes a 200 response with chunked framing until the client goes away or <paramref name="totalBytes"/> were sent.</summary>
    public static async Task RespondChunkedAsync(Stream stream, string contentType, int chunkSize, int totalBytes, CancellationToken cancellationToken)
    {
        var head = $"HTTP/1.1 200 OK\r\nContent-Type: {contentType}\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), cancellationToken);
        var chunk = new byte[chunkSize];
        Array.Fill(chunk, (byte)'a');
        for (var sent = 0; sent < totalBytes; sent += chunkSize)
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes(chunkSize.ToString("x") + "\r\n"), cancellationToken);
            await stream.WriteAsync(chunk, cancellationToken);
            await stream.WriteAsync("\r\n"u8.ToArray(), cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }

        await stream.WriteAsync("0\r\n\r\n"u8.ToArray(), cancellationToken);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }
}

/// <summary>Counts resolutions and answers from a script; the call count is how the tests prove "one resolution per hop".</summary>
internal sealed class ScriptedResolver(Func<string, int, IReadOnlyList<IPAddress>> answer) : IWebHostResolver
{
    private readonly List<string> _hosts = [];

    public IReadOnlyList<string> Hosts
    {
        get { lock (_hosts) return _hosts.ToArray(); }
    }

    public int Calls => Hosts.Count;

    public ValueTask<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        int call;
        lock (_hosts)
        {
            _hosts.Add(host);
            call = _hosts.Count;
        }

        return ValueTask.FromResult(answer(host, call));
    }
}

/// <summary>Records every endpoint the fetcher dials and forwards the connection to the loopback test server.</summary>
internal sealed class ForwardingConnector(Func<int> serverPort) : IWebConnector
{
    private readonly List<IPEndPoint> _endpoints = [];

    public IReadOnlyList<IPEndPoint> Endpoints
    {
        get { lock (_endpoints) return _endpoints.ToArray(); }
    }

    public async ValueTask<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken cancellationToken)
    {
        lock (_endpoints) _endpoints.Add(endpoint);
        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, serverPort(), cancellationToken);
            return client.GetStream();
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}

/// <summary>Fixed "addresses of this machine" for the tests; the call count proves the list is read again per hop.</summary>
internal sealed class FakeLocalAddresses(Func<int, IReadOnlyCollection<LocalAddress>> answer) : ILocalAddressProvider
{
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public IReadOnlyCollection<LocalAddress> GetLocalAddresses() => answer(Interlocked.Increment(ref _calls));
}
