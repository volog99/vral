using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Tray;

/// <summary>
/// All the logic behind the tray icon (TASK-022b): polls <c>GET /status</c> and <c>GET /config</c>, maps them to a
/// <see cref="TrayViewState"/>, and runs the two owner actions. It never starts, stops or kills the host process, never
/// puts the token anywhere but the Authorization header and never surfaces exception text.
/// </summary>
public sealed class TrayController
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    /// <summary>Upper bound for one request including reading its body (<c>HttpClient.Timeout</c> stops at the headers).</summary>
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(5);

    // Same headers the owner panel sends: an owner command on the authenticated owner session.
    private const string OriginTypeHeader = "X-Ryzhuk-Origin-Type";
    private const string OriginChannelHeader = "X-Ryzhuk-Origin-Channel";
    private const string OwnerCommand = "owner_command";
    private const string OwnerSessionChannel = "assistant_owner_session";

    private const int MaxBodyBytes = 256 * 1024;

    private readonly HttpClient _http;
    private readonly Uri _baseUri;
    private readonly ITrayTokenSource _tokens;
    private readonly IHostListenerVerifier _verifier;
    private readonly TimeProvider _time;
    private readonly TimeSpan _requestTimeout;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private TrayViewState _state = TrayViewState.Initial;

    /// <param name="http">Client with a finite <see cref="HttpClient.Timeout"/> (the shell uses 5 s).</param>
    /// <param name="baseUri">API base, see <see cref="TrayEndpoint.BuildBaseUri"/>.</param>
    /// <param name="requestTimeout">Hard limit per request, send and body read together; defaults to <see cref="DefaultRequestTimeout"/>.</param>
    /// <param name="verifier">Required (no default, so it cannot be bypassed): checked before the token is read, on every poll and action.</param>
    public TrayController(HttpClient http, Uri baseUri, ITrayTokenSource tokens, IHostListenerVerifier verifier, TimeProvider? time = null, TimeSpan? requestTimeout = null)
    {
        _http = http;
        _baseUri = baseUri;
        _tokens = tokens;
        _verifier = verifier;
        _time = time ?? TimeProvider.System;
        _requestTimeout = requestTimeout ?? DefaultRequestTimeout;
    }

    /// <summary>Raised after every refresh with the new state (also when unchanged). Handlers must not throw.</summary>
    public event Action<TrayViewState>? StateChanged;

    public TrayViewState State => Volatile.Read(ref _state);

    /// <summary>Resume must be confirmed by the owner in the shell; Stop deliberately is not (speed is the point).</summary>
    public bool ResumeRequiresConfirmation => true;

    /// <summary>
    /// Refreshes immediately, then every <see cref="PollInterval"/> until cancelled. QUALFIX1-S4 (audit R13): an unexpected
    /// exception in one tick (a throwing token source or <see cref="StateChanged"/> handler) is passed to <paramref name="onError"/>
    /// (name and exception, log the type only) and the loop carries on at the next tick instead of dying silently.
    /// </summary>
    public async Task RunAsync(CancellationToken ct, Action<string, Exception>? onError = null)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RefreshAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                TrayBackgroundLoops.Report(onError, "tray.controller", ex);
            }

            try
            {
                await TimeProviderDelay.WaitAsync(_time, PollInterval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public async Task<TrayViewState> RefreshAsync(CancellationToken ct = default)
    {
        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var state = await ComputeStateAsync(ct).ConfigureAwait(false);
            Volatile.Write(ref _state, state);
            StateChanged?.Invoke(state);
            return state;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    /// <summary>
    /// "Stop di emergenza": one click, no confirmation. Puts the host in <c>emergency_stop</c> (<c>POST /emergency-stop</c>, the route the
    /// trust filter never gates, so the stop works in Enforce and with the trust store down), which also
    /// kills the processes it started and can be undone with <see cref="ResumeAsync"/>. <paramref name="resultReady"/> is
    /// invoked with the outcome before the follow-up refresh, so the owner is told at once even if the refresh is slow.
    /// </summary>
    public async Task<TrayActionResult> StopAsync(Action<TrayActionResult>? resultReady = null, CancellationToken ct = default)
    {
        var result = await SendActionAsync(HttpMethod.Post, "emergency-stop", null, "Stop di emergenza attivato.", ct).ConfigureAwait(false);
        resultReady?.Invoke(result);
        await RefreshAfterActionAsync(ct).ConfigureAwait(false);
        return result;
    }

    /// <summary>"Riprendi": refuses to run unless the shell collected the owner's explicit confirmation.</summary>
    public async Task<TrayActionResult> ResumeAsync(bool confirmed, Action<TrayActionResult>? resultReady = null, CancellationToken ct = default)
    {
        if (!confirmed)
        {
            var refused = new TrayActionResult(false, "Ripresa annullata: serve la conferma del proprietario.");
            resultReady?.Invoke(refused);
            return refused;
        }

        var result = await SendActionAsync(HttpMethod.Post, "resume", null, "Assistente ripreso.", ct).ConfigureAwait(false);
        resultReady?.Invoke(result);
        await RefreshAfterActionAsync(ct).ConfigureAwait(false);
        return result;
    }

    private async Task RefreshAfterActionAsync(CancellationToken ct)
    {
        try
        {
            await RefreshAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Shutting down: nothing to refresh.
        }
    }

    private async Task<TrayViewState> ComputeStateAsync(CancellationToken ct)
    {
        // SECFIX1 F3: nothing is sent, and the token is not even read, unless the port belongs to our own host.
        if (!HostListenerVerifiers.IsVerified(_verifier, _baseUri.Port))
        {
            return TrayStateMapper.ListenerNotVerified();
        }

        var token = _tokens.TryGetToken();
        if (string.IsNullOrEmpty(token))
        {
            return TrayStateMapper.TokenUnavailable();
        }

        try
        {
            var statusFetch = await RequestAsync(HttpMethod.Get, "status", token, null, ownerCommand: false, FetchBodyAsync, ct).ConfigureAwait(false);
            if (statusFetch.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return TrayStateMapper.TokenUnavailable();
            }

            if (statusFetch.Body is null)
            {
                return TrayStateMapper.Unreachable();
            }

            var status = JsonSerializer.Deserialize<AssistantStatusDto>(statusFetch.Body, RyzhukJson.Options);
            if (status is null)
            {
                return TrayStateMapper.Unreachable();
            }

            var configFetch = await RequestAsync(HttpMethod.Get, "config", token, null, ownerCommand: false, FetchBodyAsync, ct).ConfigureAwait(false);
            var presence = configFetch.Body is null ? null : ReadPresence(configFetch.Body);

            return TrayStateMapper.FromStatus(status, presence);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ListenerNotVerifiedException)
        {
            return TrayStateMapper.ListenerNotVerified();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException or InvalidDataException)
        {
            // Includes the HttpClient timeout. No exception text is kept: it may carry URLs and is never useful to the owner.
            return TrayStateMapper.Unreachable();
        }
    }

    /// <summary>"Controlla aggiornamenti": runs one update round now (<c>POST /install/update/check</c>) and turns its outcome into a fixed Italian sentence.</summary>
    public async Task<TrayActionResult> CheckUpdatesAsync(Action<TrayActionResult>? resultReady = null, CancellationToken ct = default)
    {
        var result = await SendActionAsync(HttpMethod.Post, "install/update/check", null, InterpretUpdateCheckAsync, ct).ConfigureAwait(false);
        resultReady?.Invoke(result);
        return result;
    }

    private Task<TrayActionResult> SendActionAsync(HttpMethod method, string path, string? jsonBody, string successMessage, CancellationToken ct) =>
        SendActionAsync(method, path, jsonBody, (response, linked) => InterpretActionAsync(response, successMessage, linked), ct);

    private async Task<TrayActionResult> SendActionAsync(
        HttpMethod method, string path, string? jsonBody, Func<HttpResponseMessage, CancellationToken, Task<TrayActionResult>> interpret, CancellationToken ct)
    {
        if (!HostListenerVerifiers.IsVerified(_verifier, _baseUri.Port))
        {
            return new TrayActionResult(false, "Listener non verificato: comando non eseguito.");
        }

        var token = _tokens.TryGetToken();
        if (string.IsNullOrEmpty(token))
        {
            return new TrayActionResult(false, "Token non disponibile: impossibile contattare l'assistente.");
        }

        try
        {
            return await RequestAsync(
                method, path, token, jsonBody, ownerCommand: true,
                interpret, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ListenerNotVerifiedException)
        {
            return new TrayActionResult(false, "Listener non verificato: comando non eseguito.");
        }
        catch (HttpRequestException)
        {
            // The request failed before the host answered (e.g. connection refused): definitely not executed.
            return new TrayActionResult(false, "Assistente non raggiungibile: comando non eseguito.");
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidDataException)
        {
            // Deadline hit or the answer broke off: the request may have reached the host, so the outcome is unknown.
            return new TrayActionResult(false, "Esito sconosciuto: verifica lo stato dell'assistente.");
        }
    }

    private static async Task<TrayActionResult> InterpretActionAsync(HttpResponseMessage response, string successMessage, CancellationToken ct)
    {
        switch (response.StatusCode)
        {
            case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                return new TrayActionResult(false, "Token non accettato dall'assistente.");
            case HttpStatusCode.Conflict:
                return new TrayActionResult(false, "Operazione non applicabile allo stato attuale.");
            case HttpStatusCode.Accepted:
                return new TrayActionResult(false, ApprovalNeeded);
        }

        if (!response.IsSuccessStatusCode)
        {
            return new TrayActionResult(false, $"Comando non eseguito (HTTP {(int)response.StatusCode}).");
        }

        // A 200 carries the policy decision; anything but "allow" means nothing ran.
        try
        {
            using var document = JsonDocument.Parse(await ReadBoundedAsync(response, ct).ConfigureAwait(false));
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("decision", out var decision)
                && decision.ValueKind == JsonValueKind.Object
                && decision.TryGetProperty("decision", out var outcome)
                && outcome.ValueKind == JsonValueKind.String
                && outcome.GetString() != "allow")
            {
                return new TrayActionResult(false, outcome.GetString() == "require_approval" ? ApprovalNeeded : "Comando negato dall'assistente.");
            }
        }
        catch (JsonException)
        {
            // Success status with an unreadable body: the status code is the authority.
        }

        return new TrayActionResult(true, successMessage);
    }

    private static async Task<TrayActionResult> InterpretUpdateCheckAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            return await InterpretActionAsync(response, string.Empty, ct).ConfigureAwait(false);
        }

        // Only the boolean, two known reason codes and a strict version are read; no other server text reaches the owner.
        try
        {
            using var document = JsonDocument.Parse(await ReadBoundedAsync(response, ct).ConfigureAwait(false));
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("applied", out var applied) && applied.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                var reason = root.TryGetProperty("reason", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
                var version = root.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: <= 32 } text && VersionShape.IsMatch(text) ? text : null;
                return new TrayActionResult(true, applied.GetBoolean()
                    ? version is null ? "Aggiornamento applicato." : $"Aggiornamento applicato: versione {version}."
                    : reason switch
                    {
                        "up-to-date" => "Nessun aggiornamento da applicare.",
                        "check-in-progress" => "Controllo aggiornamenti già in corso.",
                        _ => "Aggiornamento non applicato: dettagli nel registro di audit.",
                    });
            }
        }
        catch (JsonException)
        {
            // Unreadable body: reported below without its content.
        }

        return new TrayActionResult(false, "Esito del controllo aggiornamenti non leggibile.");
    }

    private static readonly Regex VersionShape = new(@"^[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private const string ApprovalNeeded = "Serve l'approvazione del proprietario: comando non ancora eseguito.";

    /// <summary>Raised by <see cref="RequestAsync{T}"/> when the listener stopped being verified before a request was built; nothing was sent.</summary>
    private sealed class ListenerNotVerifiedException : Exception;

    /// <summary>Status code plus the bounded body of a successful response (null when the status is not a success).</summary>
    private readonly record struct Fetched(HttpStatusCode Status, byte[]? Body);

    private static async Task<Fetched> FetchBodyAsync(HttpResponseMessage response, CancellationToken ct) =>
        new(response.StatusCode, response.IsSuccessStatusCode ? await ReadBoundedAsync(response, ct).ConfigureAwait(false) : null);

    /// <summary>
    /// Sends one request and lets <paramref name="handle"/> read the response, all under a single deadline
    /// (the request timeout): a host that stalls mid-body cannot hold the caller, and so the refresh gate, forever.
    /// A deadline hit surfaces as <see cref="OperationCanceledException"/> while <paramref name="ct"/> is not cancelled.
    /// </summary>
    private async Task<T> RequestAsync<T>(
        HttpMethod method, string path, string token, string? jsonBody, bool ownerCommand,
        Func<HttpResponseMessage, CancellationToken, Task<T>> handle, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(_requestTimeout);

        // SECFIX1 F3: verified again for EVERY request, not once per refresh: the host can die between two requests of one
        // refresh and a foreign process can take the port, so the bearer is attached only right after a fresh positive check.
        if (!HostListenerVerifiers.IsVerified(_verifier, _baseUri.Port))
        {
            throw new ListenerNotVerifiedException();
        }

        using var request = new HttpRequestMessage(method, new Uri($"{_baseUri.AbsoluteUri.TrimEnd('/')}/{path}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (ownerCommand)
        {
            request.Headers.TryAddWithoutValidation(OriginTypeHeader, OwnerCommand);
            request.Headers.TryAddWithoutValidation(OriginChannelHeader, OwnerSessionChannel);
        }

        if (jsonBody is not null)
        {
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        }

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);
        return await handle(response, linked.Token).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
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

    private static string? ReadPresence(byte[] json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("presence_mode", out var presence)
                && presence.ValueKind == JsonValueKind.String
                ? presence.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
