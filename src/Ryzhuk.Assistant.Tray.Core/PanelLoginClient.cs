using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Ryzhuk.Assistant.Tray;

/// <summary>
/// Outcome of "Apri pannello". <see cref="Message"/> is safe to show; <see cref="Url"/> embeds the one-time code and must only be
/// handed to the browser, never logged or displayed (so it is left out of <see cref="ToString"/>).
/// </summary>
public sealed record PanelLoginResult(bool Success, Uri? Url, string Message)
{
    public override string ToString() => $"PanelLoginResult {{ Success = {Success}, Message = {Message} }}";
}

/// <summary>
/// The tray side of USE1b: asks the host for a one-time login code (<c>POST /panel/login-code</c> with the owner bearer) and turns it
/// into the loopback login link. Failures never throw (except cancellation) and never carry the token, the code or exception text.
/// </summary>
public sealed class PanelLoginClient
{
    private const int MaxBodyBytes = 4096;

    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(5);

    private readonly HttpClient _http;
    private readonly Uri _baseUri;
    private readonly ITrayTokenSource _tokens;
    private readonly IHostListenerVerifier _verifier;
    private readonly TimeSpan _requestTimeout;

    /// <param name="http">Client from <see cref="TrayHttpClientFactory.CreateControlClient"/>: no proxy, no redirects.</param>
    /// <param name="baseUri">API base, see <see cref="TrayEndpoint.BuildBaseUri"/>.</param>
    /// <param name="verifier">Required (no default, so it cannot be bypassed): checked before the token is read, on every call.</param>
    public PanelLoginClient(HttpClient http, Uri baseUri, ITrayTokenSource tokens, IHostListenerVerifier verifier, TimeSpan? requestTimeout = null)
    {
        _http = http;
        _baseUri = baseUri;
        _tokens = tokens;
        _verifier = verifier;
        _requestTimeout = requestTimeout ?? DefaultRequestTimeout;
    }

    public async Task<PanelLoginResult> RequestLoginLinkAsync(CancellationToken ct = default)
    {
        // Checked before the token is even read: the bearer must never be aimed at anything but plain loopback http.
        if (_baseUri.Scheme != Uri.UriSchemeHttp || !LoginLinkBuilder.IsLoopbackHost(_baseUri.Host))
        {
            return Fail("Indirizzo dell'assistente non valido: il pannello si apre solo in locale.");
        }

        // SECFIX1 F3: before the token is read, and again on every login-link request: only our own host may see the bearer.
        if (!HostListenerVerifiers.IsVerified(_verifier, _baseUri.Port))
        {
            return Fail("Listener non verificato: il pannello non e' stato aperto.");
        }

        var token = _tokens.TryGetToken();
        if (string.IsNullOrEmpty(token))
        {
            return Fail("Token non disponibile: impossibile aprire il pannello.");
        }

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(_requestTimeout);

            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"{_baseUri.AbsoluteUri.TrimEnd('/')}/panel/login-code"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);

            switch (response.StatusCode)
            {
                case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                    return Fail("Token non accettato dall'assistente.");
                case not HttpStatusCode.OK:
                    return Fail($"Impossibile ottenere il codice di accesso (HTTP {(int)response.StatusCode}).");
            }

            var code = ParseCode(await ReadBoundedAsync(response, linked.Token).ConfigureAwait(false));
            var url = LoginLinkBuilder.TryBuild(_baseUri.Host, _baseUri.Port, code);
            return url is null
                ? Fail("Risposta dell'assistente non valida: pannello non aperto.")
                : new PanelLoginResult(true, url, "Apertura del pannello nel browser.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException)
        {
            // No exception text is kept: it may carry URLs. The request failed before an answer: nothing was issued.
            return Fail("Assistente non raggiungibile: avvialo e riprova.");
        }
        catch (OperationCanceledException)
        {
            return Fail("Assistente non raggiungibile: tempo scaduto.");
        }
        catch (InvalidDataException)
        {
            return Fail("Risposta dell'assistente non valida: pannello non aperto.");
        }
        catch (IOException)
        {
            return Fail("Assistente non raggiungibile: risposta interrotta.");
        }
    }

    private static PanelLoginResult Fail(string message) => new(false, null, message);

    private static string? ParseCode(byte[] json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("code", out var code)
                && code.ValueKind == JsonValueKind.String
                ? code.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes)
            {
                throw new InvalidDataException("response too large");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
