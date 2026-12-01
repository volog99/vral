using System.Net.Http.Headers;

namespace Ryzhuk.Assistant.Tray;

/// <summary>Reconnect delays 1, 2, 5, 10 and 30 s; the last value repeats until <see cref="Reset"/> (a successful connection).</summary>
public sealed class ReconnectBackoff
{
    private static readonly TimeSpan[] Steps =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(30),
    ];

    private int _next;

    public TimeSpan Next()
    {
        var delay = Steps[Math.Min(_next, Steps.Length - 1)];
        if (_next < Steps.Length)
        {
            _next++;
        }

        return delay;
    }

    public void Reset() => _next = 0;
}

/// <summary>
/// SSE client for <c>GET /events</c> with reconnect backoff. It forwards parsed events only; the token goes into the
/// Authorization header and nowhere else, and no exception text is kept or exposed.
/// </summary>
public sealed class TrayEventStream
{
    private readonly HttpClient _http;
    private readonly Uri _baseUri;
    private readonly ITrayTokenSource _tokens;
    private readonly IHostListenerVerifier _verifier;
    private readonly TimeProvider _time;

    /// <param name="http">Client used with <see cref="HttpCompletionOption.ResponseHeadersRead"/>; the body is read as a stream.</param>
    /// <param name="verifier">Required (no default, so it cannot be bypassed): checked before the token is read, on every (re)connect.</param>
    public TrayEventStream(HttpClient http, Uri baseUri, ITrayTokenSource tokens, IHostListenerVerifier verifier, TimeProvider? time = null)
    {
        _http = http;
        _baseUri = baseUri;
        _tokens = tokens;
        _verifier = verifier;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// Connects, forwards events, reconnects with backoff, until <paramref name="ct"/> is cancelled. QUALFIX1-S4 (audit R13): an
    /// unexpected exception (a throwing event handler or token source) is passed to <paramref name="onError"/> (log the type only)
    /// and the stream reconnects after the backoff instead of the loop dying silently.
    /// </summary>
    public async Task RunAsync(Action<SseEvent> onEvent, CancellationToken ct, Action<string, Exception>? onError = null)
    {
        var backoff = new ReconnectBackoff();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ConnectOnceAsync(onEvent, backoff, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
            {
                // Connection lost or refused (host not running yet, restart, timeout): retry after the backoff.
            }
            catch (Exception ex)
            {
                TrayBackgroundLoops.Report(onError, "tray.events", ex);
            }

            try
            {
                await TimeProviderDelay.WaitAsync(_time, backoff.Next(), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task ConnectOnceAsync(Action<SseEvent> onEvent, ReconnectBackoff backoff, CancellationToken ct)
    {
        // SECFIX1 F3: before the token is read, on every (re)connect. A connection that is already open stays bound to the
        // listener that was verified when it was opened; a new owner of the port is only met after a reconnect, which re-verifies.
        if (!HostListenerVerifiers.IsVerified(_verifier, _baseUri.Port))
        {
            return;
        }

        var token = _tokens.TryGetToken();
        if (string.IsNullOrEmpty(token))
        {
            return;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"{_baseUri.AbsoluteUri.TrimEnd('/')}/events"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return;
        }

        backoff.Reset();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var parser = new SseParser();
        var buffer = new byte[4096];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            foreach (var evt in parser.Feed(buffer.AsSpan(0, read)))
            {
                onEvent(evt);
            }
        }
    }
}
