using System.Net;
using System.Net.Sockets;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Ryzhuk.Assistant.Core.Research;

/// <summary>
/// Asks a local SearxNG instance (JSON API) for candidate pages (TASK-045d). Only addresses come back: titles and snippets are dropped,
/// and every address is untrusted input that the runner and <see cref="IWebFetcher"/> check again. The question is never logged.
/// </summary>
public sealed class SearxNgSearchProvider : ISearchProvider, IDisposable
{
    private const int MaxUrlChars = 2048;

    private readonly SearchProviderOptions _options;
    private readonly ILogger<SearxNgSearchProvider> _logger;
    private readonly HttpClient _client;
    private readonly string _baseUrl;

    public SearxNgSearchProvider(SearchProviderOptions options, ILogger<SearxNgSearchProvider> logger)
        : this(options, logger, CreateHandler(options))
    {
    }

    // Tests supply a fake handler; the production constructor always builds the locked-down one below.
    internal SearxNgSearchProvider(SearchProviderOptions options, ILogger<SearxNgSearchProvider> logger, HttpMessageHandler handler)
    {
        options.Validate();
        _options = options;
        _logger = logger;
        _baseUrl = options.BaseUrl.TrimEnd('/');
        _client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds) };
    }

    public string Name => SearchProviderOptions.ProviderSearxNg;

    public bool IsConfigured => true;

    public async Task<IReadOnlyList<Uri>> SearchAsync(string question, int max, CancellationToken cancellationToken)
    {
        var take = Math.Min(max, _options.MaxResults);
        var requestUri = new Uri($"{_baseUrl}/search?q={Uri.EscapeDataString(question)}&format=json");
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        // HttpClient.Timeout stops at the response headers; this one also bounds the body read.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        try
        {
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (status >= 500 || status == (int)HttpStatusCode.TooManyRequests)
            {
                _logger.LogWarning("SearxNG answered {StatusCode}", status);
                throw new SearchProviderUnavailableException("The search provider is overloaded or failing.");
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("SearxNG answered {StatusCode}", status);
                throw new InvalidOperationException("The search provider refused the request.");
            }

            if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The search provider did not answer with JSON.");

            var body = await ReadCappedAsync(response.Content, deadline.Token).ConfigureAwait(false);
            return ParseUrls(body, take);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogWarning("SearxNG timed out ({ExceptionType})", ex.GetType().Name);
            throw new SearchProviderUnavailableException("The search provider did not answer in time.", ex);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("SearxNG unreachable ({ExceptionType})", ex.GetType().Name);
            throw new SearchProviderUnavailableException("The search provider is unreachable.", ex);
        }
    }

    public void Dispose() => _client.Dispose();

    private static SocketsHttpHandler CreateHandler(SearchProviderOptions options) => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(options.TimeoutSeconds),
        ConnectCallback = ConnectCheckedAsync,
    };

    // The base URL is checked as text at startup; the name is resolved only here, so every resolved address is checked again and the connection goes to the checked one.
    private static async ValueTask<Stream> ConnectCheckedAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken).ConfigureAwait(false);
        if (addresses.Length == 0 || addresses.Any(SearchProviderOptions.IsNeverAllowedAddress))
            throw new HttpRequestException("The search provider resolves to a refused address.");

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private async Task<byte[]> ReadCappedAsync(HttpContent content, CancellationToken ct)
    {
        var cap = _options.MaxResponseBytes;
        if (content.Headers.ContentLength > cap)
            throw new InvalidOperationException("The search answer is too large.");

        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > cap)
                throw new InvalidOperationException("The search answer is too large.");
            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static List<Uri> ParseUrls(byte[] body, int take)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("The search answer is not valid JSON.");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("results", out var results)
                || results.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidOperationException("The search answer has no results list.");
            }

            var urls = new List<Uri>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in results.EnumerateArray())
            {
                if (urls.Count >= take)
                    break;
                if (item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty("url", out var url)
                    && url.ValueKind == JsonValueKind.String
                    && TryAccept(url.GetString(), out var uri)
                    && seen.Add(uri.AbsoluteUri))
                {
                    urls.Add(uri);
                }
            }

            return urls;
        }
    }

    private static bool TryAccept(string? text, out Uri uri)
    {
        // Untrusted data: a control character (log forging, terminal escapes, header splitting) disqualifies the whole address.
        if (text is { Length: > 0 and <= MaxUrlChars }
            && !text.Any(char.IsControl)
            && Uri.TryCreate(text, UriKind.Absolute, out var parsed)
            && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps)
            && parsed.UserInfo.Length == 0)
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }
}
