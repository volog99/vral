using System.Text;

namespace Ryzhuk.Assistant.Core.Executors;

/// <summary>
/// The production <see cref="IExecutorHttp"/>: one JSON POST over HTTPS to one of the two provider hosts, nothing else. The request carries
/// a key, so the destination is checked here and not only where the URL is built: anything other than https on the default port of
/// <c>api.anthropic.com</c> or <c>api.openai.com</c> (other hosts, lookalikes, IPs, user-info, other schemes) is refused before a socket
/// opens. Redirects are never followed (a hop to another host would take the key with it), cookies are off, the wait is bounded by a
/// timeout and the answer is read only up to a byte cap, so a hostile or broken endpoint cannot hold the run or fill the memory.
/// </summary>
public sealed class HttpExecutorHttp : IExecutorHttp, IDisposable
{
    public const int DefaultMaxResponseBytes = 4 * 1024 * 1024;

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(5);

    private static readonly string[] AllowedHosts = ["api.anthropic.com", "api.openai.com"];

    private readonly HttpClient _client;
    private readonly int _maxResponseBytes;
    private readonly TimeSpan _timeout;

    public HttpExecutorHttp(HttpMessageHandler handler, int maxResponseBytes, TimeSpan timeout)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxResponseBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        _client = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        _maxResponseBytes = maxResponseBytes;
        _timeout = timeout;
    }

    /// <summary>The handler production uses: no redirects, no cookies, bounded connect time, connections recycled.</summary>
    public static SocketsHttpHandler CreateProductionHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        // OBS1 review fix: no traceparent/tracestate to the provider host.
        ActivityHeadersPropagator = null,
    };

    public async Task<ExecutorHttpResponse> PostJsonAsync(ExecutorHttpRequest request, CancellationToken ct)
    {
        if (!IsAllowed(request.Url))
        {
            throw new InvalidOperationException("Destination not allowed for an executor request.");
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, request.Url)
        {
            Content = new StringContent(request.Body, Encoding.UTF8, "application/json"),
        };
        foreach (var (name, value) in request.Headers)
        {
            message.Headers.TryAddWithoutValidation(name, value);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_timeout);
        using var response = await _client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        return new ExecutorHttpResponse((int)response.StatusCode, await ReadCappedAsync(response, timeout.Token).ConfigureAwait(false));
    }

    /// <summary>EXEC2c: a GET to the batch endpoints of the same two hosts (same destination rules; only <c>/v1/messages/batches</c> paths).</summary>
    public async Task<ExecutorHttpResponse> GetAsync(ExecutorHttpRequest request, CancellationToken ct)
    {
        if (!IsAllowed(request.Url) || !request.Url.AbsolutePath.StartsWith(BatchPathPrefix, StringComparison.Ordinal) || !string.IsNullOrEmpty(request.Url.Query))
        {
            throw new InvalidOperationException("Destination not allowed for an executor request.");
        }

        using var message = new HttpRequestMessage(HttpMethod.Get, request.Url);
        foreach (var (name, value) in request.Headers)
        {
            message.Headers.TryAddWithoutValidation(name, value);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_timeout);
        using var response = await _client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        return new ExecutorHttpResponse((int)response.StatusCode, await ReadCappedAsync(response, timeout.Token).ConfigureAwait(false));
    }

    private const string BatchPathPrefix = "/v1/messages/batches/";

    public void Dispose() => _client.Dispose();

    private static bool IsAllowed(Uri url) =>
        url.IsAbsoluteUri
        && url.Scheme == Uri.UriSchemeHttps
        && url.IsDefaultPort
        && string.IsNullOrEmpty(url.UserInfo)
        && AllowedHosts.Contains(url.IdnHost, StringComparer.OrdinalIgnoreCase);

    private async Task<string> ReadCappedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[Math.Min(_maxResponseBytes, 16 * 1024)];
        using var collected = new MemoryStream();
        while (collected.Length < _maxResponseBytes)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, _maxResponseBytes - collected.Length)), ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            collected.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(collected.GetBuffer(), 0, (int)collected.Length);
    }
}
