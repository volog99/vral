using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.RyzhukOs;

/// <summary>
/// Client dell'Assistant Service verso il Ryzhuk OS Adapter (T-015 requisito A.1,
/// <c>docs/contracts/ryzhuk-os-adapter.openapi.yaml</c>, T-017/AS-5 lato server).
/// Direzione: qui e' l'Assistant a chiamare Ryzhuk OS (verso opposto del proxy del
/// pannello). Base URL configurabile (<c>RYZHUK_OS_ADAPTER_URL</c>, default
/// <c>http://127.0.0.1:8801/api/assistant-adapter/v1</c>), token peer letto da
/// <see cref="RyzhukOsPeerTokenStore"/>. Timeout breve per chiamata: se Ryzhuk OS e'
/// spento o risponde 423/5xx, ogni metodo restituisce un
/// <see cref="RyzhukOsAdapterResult{T}"/> con esito esplicito
/// (Unreachable/Blocked/Denied/ClientError) — MAI un'eccezione non gestita (D7).
/// TASK-019c: il protocollo legacy (token peer) e' ammesso SOLO verso un endpoint
/// loopback (IP literal 127.0.0.0/8 o ::1); verso qualunque altro endpoint il token non
/// viene ne' letto ne' inviato (nemmeno a /identity) e le chiamate falliscono con i
/// codici fissi di <see cref="RyzhukOsProtocolCodes"/>. I redirect non vengono mai seguiti.
/// </summary>
public sealed class RyzhukOsAdapterClient : IDisposable
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Timeout di POST /models/chat: un modello locale deve prima caricarsi in VRAM e poi
    /// generare, ben oltre i 5 s delle chiamate di controllo. Leggermente sopra il tetto di
    /// Ryzhuk OS verso il provider (300 s), cosi' e' Ryzhuk OS a rispondere con il suo
    /// errore prima che scada qui. Configurabile con RYZHUK_OS_CHAT_TIMEOUT_SECONDS.
    /// </summary>
    public static readonly TimeSpan DefaultChatTimeout = TimeSpan.FromSeconds(330);

    public static TimeSpan ResolveChatTimeout() =>
        int.TryParse(Environment.GetEnvironmentVariable("RYZHUK_OS_CHAT_TIMEOUT_SECONDS"), out var seconds) && seconds is >= 5 and <= 3600
            ? TimeSpan.FromSeconds(seconds)
            : DefaultChatTimeout;

    private readonly HttpClient _http;
    private readonly RyzhukOsPeerTokenStore _tokenStore;
    private readonly RyzhukOsReachabilityTracker _reachability;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, CachedNegotiation> _negotiations = new(StringComparer.Ordinal);

    /// <summary>How long a negotiation result is trusted before the peer is probed again (TASK-019c, D3).</summary>
    public static readonly TimeSpan NegotiationTtl = TimeSpan.FromMinutes(5);

    /// <summary>Generous ceiling for any adapter answer (far above realistic bodies): the body is read through a length-limited stream.</summary>
    internal const long MaxResponseBytes = 32L * 1024 * 1024;

    /// <summary>Ceiling for the raw profile list read, which the model proposal gateway then validates profile by profile.</summary>
    internal const long MaxProfilesResponseBytes = 16L * 1024 * 1024;

    private const string IdentityPath = "identity";

    /// <summary>How long a failed unauthenticated probe toward a non-loopback endpoint is remembered, so repeated calls do not hammer it.</summary>
    public static readonly TimeSpan FailedProbeTtl = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, CachedFailedProbe> _failedProbes = new(StringComparer.Ordinal);

    private sealed record CachedNegotiation(RyzhukOsProtocolNegotiation Result, DateTimeOffset At);

    private sealed record CachedFailedProbe(RawResponse Failure, DateTimeOffset At);

    private static bool IsLoopbackTarget(Uri? uri) =>
        uri is not null && RyzhukOsEndpointClassifier.Classify(uri.AbsoluteUri) is { IsValid: true, IsLoopback: true };

    // TASK-019c (D4): redirects are never followed. The peer token is attached per request and a
    // 3xx must not carry it to another target; a 3xx is reported as a failure instead.
    public RyzhukOsAdapterClient(RyzhukOsPeerTokenStore tokenStore, RyzhukOsReachabilityTracker reachability)
        : this(tokenStore, reachability, new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan })
    {
    }

    /// <summary>Costruttore per i test (T-015, requisito B.6): un HttpClient con un handler finto o puntato a un server di test.</summary>
    /// <param name="timeProvider">Clock of the negotiation cache TTL.</param>
    /// <param name="baseUrl">Fixed base URL instead of <c>RYZHUK_OS_ADAPTER_URL</c>, so tests never touch process-wide state.</param>
    public RyzhukOsAdapterClient(RyzhukOsPeerTokenStore tokenStore, RyzhukOsReachabilityTracker reachability, HttpClient http, TimeProvider? timeProvider = null, string? baseUrl = null)
    {
        _tokenStore = tokenStore;
        _reachability = reachability;
        _http = http;
        _time = timeProvider ?? TimeProvider.System;
        _baseUrlOverride = baseUrl?.TrimEnd('/');
    }

    private readonly string? _baseUrlOverride;

    public const string DefaultBaseUrl = "http://127.0.0.1:8801/api/assistant-adapter/v1";

    public static string ResolveBaseUrl() =>
        Environment.GetEnvironmentVariable("RYZHUK_OS_ADAPTER_URL") is { Length: > 0 } custom
            ? custom.TrimEnd('/')
            : DefaultBaseUrl;

    // ------------------------------------------------------------- core (read)

    public async Task<RyzhukOsAdapterResult<RyzhukOsIdentityCard>> GetIdentityAsync(CancellationToken ct)
    {
        var raw = await SendAsync(HttpMethod.Get, "identity", body: null, origin: null, ct).ConfigureAwait(false);
        return ToResult<RyzhukOsIdentityCard>(raw);
    }

    public async Task<RyzhukOsAdapterResult<RyzhukOsStateSummary>> GetStateAsync(CancellationToken ct)
    {
        var raw = await SendAsync(HttpMethod.Get, "state", body: null, origin: null, ct).ConfigureAwait(false);
        return ToResult<RyzhukOsStateSummary>(raw);
    }

    // ------------------------------------------------------------------ grafo

    public async Task<RyzhukOsAdapterResult<NeuralCoreGraphDto>> GetGraphAsync(CancellationToken ct)
    {
        var raw = await SendAsync(HttpMethod.Get, "graph", body: null, origin: null, ct).ConfigureAwait(false);
        return ToResult<NeuralCoreGraphDto>(raw);
    }

    // ------------------------------------------------------------------ task

    /// <summary>
    /// POST /tasks. `owner_command` -&gt; eseguito subito (201, <c>Created</c> valorizzato);
    /// `self_initiative` -&gt; in coda nell'Owner Inbox (202, <c>Queued</c> valorizzato);
    /// `untrusted_content` -&gt; sempre 403 (Denied) lato Ryzhuk OS stesso (D2, difesa in profondita').
    /// </summary>
    public async Task<RyzhukOsAdapterResult<RyzhukOsTaskOutcome>> CreateTaskAsync(
        RyzhukOsTaskRequest request, ActionOriginType originType, string channel, string commandId, CancellationToken ct)
    {
        var origin = new OriginHeaders(originType, channel, commandId);
        var raw = await SendAsync(HttpMethod.Post, "tasks", request, origin, ct).ConfigureAwait(false);
        if (raw.Outcome != RyzhukOsAdapterOutcome.Ok)
        {
            return RyzhukOsAdapterResult<RyzhukOsTaskOutcome>.Failure(raw.Outcome, raw.Error ?? "errore sconosciuto", raw.StatusCode);
        }

        if (raw.Body is not { } body)
        {
            return RyzhukOsAdapterResult<RyzhukOsTaskOutcome>.Failure(RyzhukOsAdapterOutcome.ClientError, "risposta di Ryzhuk OS vuota o interrotta", raw.StatusCode);
        }

        try
        {
            var outcome = raw.StatusCode == 202
                ? new RyzhukOsTaskOutcome { Queued = body.Deserialize<RyzhukOsInboxItem>(RyzhukJson.Options) }
                : new RyzhukOsTaskOutcome { Created = body.Deserialize<RyzhukOsTaskResult>(RyzhukJson.Options) };
            return RyzhukOsAdapterResult<RyzhukOsTaskOutcome>.Ok(outcome, raw.StatusCode ?? 200);
        }
        catch (JsonException ex)
        {
            return RyzhukOsAdapterResult<RyzhukOsTaskOutcome>.Failure(RyzhukOsAdapterOutcome.ClientError, "risposta non conforme: " + ex.Message, raw.StatusCode);
        }
    }

    // -------------------------------------------------------------- proposte

    /// <summary>POST /proposals — una proposta di modifica al codice (selfedit), mai applicata da qui (T-015 requisito A.1).</summary>
    public async Task<RyzhukOsAdapterResult<RyzhukOsProposalResult>> CreateProposalAsync(
        RyzhukOsProposalRequest request, ActionOriginType originType, string channel, string commandId, CancellationToken ct)
    {
        var origin = new OriginHeaders(originType, channel, commandId);
        var raw = await SendAsync(HttpMethod.Post, "proposals", request, origin, ct).ConfigureAwait(false);
        return ToResult<RyzhukOsProposalResult>(raw);
    }

    // ------------------------------------------------------------- model router

    /// <summary>
    /// POST /models/route (T-018a2, RFC-009 §3.4) - avvolge `model_routing.route()` di
    /// Ryzhuk OS senza duplicarne la logica. Origine sempre `self_initiative` (e' l'
    /// assistente a chiedere una decisione di routing, mai un ordine diretto del
    /// proprietario su Ryzhuk OS): coerente con `PostAuditAsync`.
    /// </summary>
    public async Task<RyzhukOsAdapterResult<RyzhukOsModelRouteResult>> RouteModelAsync(
        RyzhukOsModelRouteRequest request, string commandId, CancellationToken ct)
    {
        var origin = new OriginHeaders(ActionOriginType.SelfInitiative, "model_router", commandId);
        var raw = await SendAsync(HttpMethod.Post, "models/route", request, origin, ct).ConfigureAwait(false);
        return ToResult<RyzhukOsModelRouteResult>(raw);
    }

    // ----------------------------------------------------------- context builder

    /// <summary>POST /context/build (T-018a2, RFC-009 §3.3) - avvolge il Context Builder di Ryzhuk OS senza duplicarne la logica.</summary>
    public async Task<RyzhukOsAdapterResult<RyzhukOsContextBuildResult>> BuildContextAsync(
        RyzhukOsContextBuildRequest request, string commandId, CancellationToken ct)
    {
        var origin = new OriginHeaders(ActionOriginType.SelfInitiative, "context_builder", commandId);
        var raw = await SendAsync(HttpMethod.Post, "context/build", request, origin, ct).ConfigureAwait(false);
        return ToResult<RyzhukOsContextBuildResult>(raw);
    }

    // ----------------------------------------------------------- memoria condivisa (T-018b3a)

    /// <summary>
    /// GET /memory/search - decisione del Director: l'assistente cerca SOLO in lettura,
    /// con l'ACL dell'attore dedicato lato Ryzhuk OS (`MEMORY_SEARCH_ACTOR`), mai come
    /// proprietario. Origine sempre `self_initiative`/`memory_search`, come
    /// `RouteModelAsync`/`BuildContextAsync`: e' l'assistente a interrogare la memoria
    /// condivisa, non un ordine diretto del proprietario su Ryzhuk OS.
    /// </summary>
    public async Task<RyzhukOsAdapterResult<RyzhukOsMemorySearchResult>> SearchMemoryAsync(
        string query, IReadOnlyList<string>? levels, string? status, int? limit, string commandId, CancellationToken ct)
    {
        var origin = new OriginHeaders(ActionOriginType.SelfInitiative, "memory_search", commandId);
        var q = new List<string> { $"q={Uri.EscapeDataString(query)}" };
        if (levels is { Count: > 0 })
        {
            q.Add($"levels={Uri.EscapeDataString(string.Join(',', levels))}");
        }

        if (!string.IsNullOrEmpty(status))
        {
            q.Add($"status={Uri.EscapeDataString(status)}");
        }

        if (limit is { } l)
        {
            q.Add($"limit={l}");
        }

        var raw = await SendAsync(HttpMethod.Get, "memory/search?" + string.Join('&', q), body: null, origin, ct).ConfigureAwait(false);
        return ToResult<RyzhukOsMemorySearchResult>(raw);
    }

    /// <summary>
    /// POST /memory/propose - SEMPRE tramite il Memory Curator di Ryzhuk OS, mai una
    /// scrittura diretta (decisione del Director). L'origine e' quella VERA della
    /// richiesta ricevuta dall'assistente (owner_command/self_initiative): a differenza
    /// della ricerca, qui conta davvero (ADR-079, `self_initiative` va sempre in coda).
    /// </summary>
    public async Task<RyzhukOsAdapterResult<RyzhukOsMemoryProposeResult>> ProposeMemoryAsync(
        RyzhukOsMemoryProposeRequest request, ActionOriginType originType, string channel, string commandId, CancellationToken ct)
    {
        var origin = new OriginHeaders(originType, channel, commandId);
        var raw = await SendAsync(HttpMethod.Post, "memory/propose", request, origin, ct).ConfigureAwait(false);
        return ToResult<RyzhukOsMemoryProposeResult>(raw);
    }

    // ------------------------------------------------------------- permessi (RFC-008 §5)

    /// <summary>GET /permissions - i livelli EFFETTIVI applicati per l'agente `ryzhuk-assistant`, sola lettura (nessuna origine).</summary>
    public async Task<RyzhukOsAdapterResult<RyzhukOsPermissionLevelsDto>> GetPermissionsAsync(CancellationToken ct)
    {
        var raw = await SendAsync(HttpMethod.Get, "permissions", body: null, origin: null, ct).ConfigureAwait(false);
        return ToResult<RyzhukOsPermissionLevelsDto>(raw);
    }

    /// <summary>
    /// PUT /permissions - sincronizza la matrice D8 corrente verso l'agente `ryzhuk-assistant`
    /// di Ryzhuk OS (RFC-008 §5, requisito 3): chiamato da <see cref="PermissionSyncService"/>
    /// all'avvio del collegamento e a ogni modifica della matrice. Origine sempre
    /// self_initiative/permission_sync: e' l'assistente stesso a tenere Ryzhuk OS allineato
    /// al proprio stato, non un ordine diretto del proprietario su Ryzhuk OS.
    /// </summary>
    public async Task<RyzhukOsAdapterResult<RyzhukOsPermissionSyncResult>> SyncPermissionsAsync(
        IReadOnlyDictionary<string, RyzhukOsPermissionEntryDto> permissions, string commandId, CancellationToken ct)
    {
        var origin = new OriginHeaders(ActionOriginType.SelfInitiative, "permission_sync", commandId);
        var request = new RyzhukOsPermissionSyncRequest { Permissions = permissions };
        var raw = await SendAsync(HttpMethod.Put, "permissions", request, origin, ct).ConfigureAwait(false);
        return ToResult<RyzhukOsPermissionSyncResult>(raw);
    }

    // ------------------------------------------------- profili dei modelli locali (T-041b)

    /// <summary>GET /local-models/profiles (RFC-011 §3.2) - sola lettura, nessuna origine, come /permissions.</summary>
    public async Task<RyzhukOsAdapterResult<RyzhukOsLocalModelProfileListResult>> GetLocalModelProfilesAsync(CancellationToken ct)
    {
        var raw = await SendAsync(HttpMethod.Get, "local-models/profiles", body: null, origin: null, ct).ConfigureAwait(false);
        return ToResult<RyzhukOsLocalModelProfileListResult>(raw);
    }

    /// <summary>
    /// GET /local-models/profiles come JSON grezzo (<c>{"profiles":[...]}</c>), sola lettura. Per chi deve rimandare un profilo a Ryzhuk OS
    /// senza perdere nulla: un PUT sostituisce l'intero profilo, quindi i tipi parziali di <see cref="RyzhukOsLocalModelProfile"/> non bastano.
    /// </summary>
    public async Task<RyzhukOsAdapterResult<JsonElement>> GetLocalModelProfilesRawAsync(CancellationToken ct)
    {
        var raw = await SendAsync(HttpMethod.Get, "local-models/profiles", body: null, origin: null, ct, maxResponseBytes: MaxProfilesResponseBytes).ConfigureAwait(false);
        return ToResult<JsonElement>(raw);
    }

    /// <summary>GET /local-models/profiles/{id} - sola lettura.</summary>
    public async Task<RyzhukOsAdapterResult<RyzhukOsLocalModelProfileGetResult>> GetLocalModelProfileAsync(string id, CancellationToken ct)
    {
        var raw = await SendAsync(HttpMethod.Get, $"local-models/profiles/{Uri.EscapeDataString(id)}", body: null, origin: null, ct).ConfigureAwait(false);
        return ToResult<RyzhukOsLocalModelProfileGetResult>(raw);
    }

    /// <summary>
    /// PUT /local-models/profiles/{id} - salva un profilo (nuovo o modificato) con
    /// controllo di revisione ottimistico (<c>expectedRevision</c> dentro <paramref name="body"/>,
    /// gia' incluso dal chiamante: T-041b requisito 2, "PUT inoltra all'Adapter"). Origine
    /// VERA della richiesta ricevuta dall'Assistant (owner_command/self_initiative), non
    /// fissa come RouteModelAsync/BuildContextAsync: e' sempre un'azione su una risorsa di
    /// Ryzhuk OS, non l'Assistant che interroga qualcosa di suo.
    /// </summary>
    public async Task<RyzhukOsAdapterResult<RyzhukOsLocalModelProfilePutResult>> PutLocalModelProfileAsync(
        string id, JsonElement body, ActionOriginType originType, string channel, string commandId, CancellationToken ct)
    {
        var origin = new OriginHeaders(originType, channel, commandId);
        var raw = await SendAsync(HttpMethod.Put, $"local-models/profiles/{Uri.EscapeDataString(id)}", body, origin, ct).ConfigureAwait(false);
        return ToResult<RyzhukOsLocalModelProfilePutResult>(raw);
    }

    // --------------------------------------------------------- chat modelli (T-019a/b)

    /// <summary>
    /// POST /models/chat (T-019a lato server, T-019b qui): l'unico canale con cui il
    /// runtime missioni chiama i modelli — MAI chiavi API dentro l'Assistant (requisito
    /// 1). Origine self_initiative/mission_chat: e' l'assistente stesso, per conto della
    /// missione approvata, non un ordine diretto del proprietario su Ryzhuk OS. 402 ->
    /// BudgetExceeded (tetto di spesa superato: il chiamante mette la missione in pausa
    /// con motivo), 423 -> Blocked (kill switch, stesso esito delle altre rotte).
    /// </summary>
    public async Task<RyzhukOsAdapterResult<RyzhukOsChatResponse>> ChatAsync(RyzhukOsChatRequest request, string commandId, CancellationToken ct)
    {
        var origin = new OriginHeaders(ActionOriginType.SelfInitiative, "mission_chat", commandId);
        var raw = await SendAsync(HttpMethod.Post, "models/chat", request, origin, ct, ResolveChatTimeout()).ConfigureAwait(false);
        return ToResult<RyzhukOsChatResponse>(raw);
    }

    // ------------------------------------------------------------------ audit

    /// <summary>
    /// POST /audit — replica un evento <c>rz.event.envelope</c> 1.1 dell'assistente nel
    /// registro firmato di Ryzhuk OS (T-015 requisito A.2). L'origine e' sempre
    /// self_initiative/audit_replica: e' l'assistente stesso ad annotare la propria
    /// attivita', non un ordine del proprietario ne' un contenuto non fidato.
    /// </summary>
    public async Task<RyzhukOsAdapterResult<RyzhukOsAuditResult>> PostAuditAsync(EventEnvelope envelope, string commandId, CancellationToken ct)
    {
        var origin = new OriginHeaders(ActionOriginType.SelfInitiative, "audit_replica", commandId);
        var raw = await SendAsync(HttpMethod.Post, "audit", envelope, origin, ct).ConfigureAwait(false);
        return ToResult<RyzhukOsAuditResult>(raw);
    }

    // --------------------------------------------------------------- interno

    private sealed record OriginHeaders(ActionOriginType Type, string Channel, string CommandId);

    private sealed record RawResponse(RyzhukOsAdapterOutcome Outcome, int? StatusCode, JsonElement? Body, string? Error);

    private static RawResponse Refusal(string code) => new(RyzhukOsAdapterOutcome.ClientError, null, null, code);

    /// <summary>
    /// Entry point of every adapter call. Decides, BEFORE any network traffic, whether the peer token
    /// may be used at all (TASK-019c): the legacy token protocol is allowed only toward a loopback IP
    /// literal. Toward anything else the token is never even read from disk, the only traffic is an
    /// unauthenticated GET /identity probe, and the call fails closed.
    /// </summary>
    private async Task<RawResponse> SendAsync(HttpMethod method, string relativePath, object? body, OriginHeaders? origin, CancellationToken ct, TimeSpan? timeout = null, long maxResponseBytes = MaxResponseBytes)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var baseUrl = _baseUrlOverride ?? ResolveBaseUrl();
        var endpoint = RyzhukOsEndpointClassifier.Classify(baseUrl);
        if (!endpoint.IsValid)
        {
            _reachability.Update(false, startedAt);
            return Refusal(RyzhukOsProtocolCodes.EndpointInvalid);
        }

        var isIdentity = relativePath == IdentityPath;
        string? token = null;
        if (endpoint.IsLoopback)
        {
            if (!isIdentity && TryGetFreshNegotiation(baseUrl) == RyzhukOsProtocolNegotiation.Unsupported)
            {
                return Refusal(RyzhukOsProtocolCodes.Unsupported);
            }

            token = _tokenStore.TryRead();
            if (token is null)
            {
                _reachability.Update(false, startedAt);
                return new RawResponse(RyzhukOsAdapterOutcome.Unreachable, null, null,
                    "nessun token peer di Ryzhuk OS: mai installato o mai avviato su questo PC (D7, degrado silenzioso)");
            }
        }
        else if (!isIdentity)
        {
            return await RefuseNonLoopbackAsync(baseUrl, ct).ConfigureAwait(false);
        }

        // Toward a non-loopback endpoint only the unauthenticated identity probe gets here.
        var raw = await TransmitAsync(method, baseUrl, relativePath, body, origin, token, ct, timeout, trackReachability: endpoint.IsLoopback, maxResponseBytes: maxResponseBytes).ConfigureAwait(false);
        if (!endpoint.IsLoopback)
        {
            _reachability.Update(false, startedAt);
        }

        if (isIdentity)
        {
            RecordNegotiation(raw, baseUrl);
        }

        if (raw.Outcome == RyzhukOsAdapterOutcome.Unreachable)
        {
            // The peer failed: whatever was negotiated is stale and decided again at the next probe.
            _negotiations.TryRemove(baseUrl, out _);
            _reachability.ClearNegotiation();
        }

        return raw;
    }

    /// <summary>
    /// Non-loopback endpoint: probe /identity WITHOUT any credential, record what the peer advertises
    /// (so status can show signed_1_2_capable), then refuse. The signed 1.2 transport is not
    /// implemented and the token protocol is never downgraded to, so every outcome is a refusal.
    /// </summary>
    private async Task<RawResponse> RefuseNonLoopbackAsync(string baseUrl, CancellationToken ct)
    {
        // Calls toward a peer we may not use are never "reachable" for the status (it may answer, we do not talk to it).
        _reachability.Update(false);
        var negotiation = TryGetFreshNegotiation(baseUrl);
        if (negotiation is null)
        {
            if (TryGetFreshFailedProbe(baseUrl) is { } known)
            {
                return known.Outcome == RyzhukOsAdapterOutcome.Unreachable ? known : Refusal(RyzhukOsProtocolCodes.Insecure);
            }

            var probe = await TransmitAsync(HttpMethod.Get, baseUrl, IdentityPath, body: null, origin: null, token: null, ct, timeout: null, trackReachability: false).ConfigureAwait(false);
            negotiation = RecordNegotiation(probe, baseUrl);
            if (negotiation is null)
            {
                // Failed probe (unreachable, error status, empty body): remembered briefly.
                _failedProbes[baseUrl] = new CachedFailedProbe(probe, _time.GetUtcNow());
                return probe.Outcome == RyzhukOsAdapterOutcome.Unreachable ? probe : Refusal(RyzhukOsProtocolCodes.Insecure);
            }
        }

        return Refusal(negotiation == RyzhukOsProtocolNegotiation.Unsupported ? RyzhukOsProtocolCodes.Unsupported : RyzhukOsProtocolCodes.Insecure);
    }

    /// <summary>Caches and publishes the negotiation carried by a successful /identity response; null when the response carries none.</summary>
    private RyzhukOsProtocolNegotiation? RecordNegotiation(RawResponse identity, string baseUrl)
    {
        if (identity.Outcome != RyzhukOsAdapterOutcome.Ok || identity.Body is not { } body)
        {
            return null;
        }

        var result = RyzhukOsProtocolNegotiator.Negotiate(body);
        _negotiations[baseUrl] = new CachedNegotiation(result, _time.GetUtcNow());
        _failedProbes.TryRemove(baseUrl, out _);
        _reachability.RecordNegotiation(baseUrl, result);
        return result;
    }

    private RawResponse? TryGetFreshFailedProbe(string baseUrl)
    {
        if (!_failedProbes.TryGetValue(baseUrl, out var cached))
        {
            return null;
        }

        if (_time.GetUtcNow() - cached.At >= FailedProbeTtl)
        {
            _failedProbes.TryRemove(baseUrl, out _);
            return null;
        }

        return cached.Failure;
    }

    private RyzhukOsProtocolNegotiation? TryGetFreshNegotiation(string baseUrl)
    {
        if (!_negotiations.TryGetValue(baseUrl, out var cached))
        {
            return null;
        }

        if (_time.GetUtcNow() - cached.At >= NegotiationTtl)
        {
            _negotiations.TryRemove(baseUrl, out _);
            return null;
        }

        return cached.Result;
    }

    /// <summary>One HTTP exchange. <paramref name="token"/> null means no Authorization header at all.</summary>
    private async Task<RawResponse> TransmitAsync(HttpMethod method, string baseUrl, string relativePath, object? body, OriginHeaders? origin, string? token, CancellationToken ct, TimeSpan? timeout, bool trackReachability = true, long maxResponseBytes = MaxResponseBytes)
    {
        // The start of THIS exchange orders its outcome against concurrent calls (see RyzhukOsReachabilityTracker.Update).
        var startedAt = Stopwatch.GetTimestamp();

        // A peer we are not allowed to use must not look "reachable" just because it answered.
        void Mark(bool reachable)
        {
            if (trackReachability)
            {
                _reachability.Update(reachable, startedAt);
            }
        }

        // Timeout per richiesta (non sull'HttpClient condiviso): le chiamate di controllo
        // restano a 5 s, /models/chat ha il suo (DefaultChatTimeout).
        var effectiveTimeout = timeout ?? DefaultTimeout;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(effectiveTimeout);
        var callerCt = ct;
        ct = timeoutCts.Token;

        using var request = new HttpRequestMessage(method, $"{baseUrl}/{relativePath}");
        if (token is not null)
        {
            // Defence in depth: the credential is bound to the URI actually requested, not only to the
            // classification done by the caller. Anything but a loopback IP literal never gets it.
            if (!IsLoopbackTarget(request.RequestUri))
            {
                Mark(false);
                return Refusal(RyzhukOsProtocolCodes.Insecure);
            }

            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: RyzhukJson.Options);
        }

        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("X-Ryzhuk-Origin-Type", RyzhukJson.EnumLabel(origin.Type));
            request.Headers.TryAddWithoutValidation("X-Ryzhuk-Origin-Channel", origin.Channel);
            request.Headers.TryAddWithoutValidation("X-Ryzhuk-Origin-Command-Id", origin.CommandId);
        }

        HttpResponseMessage response;
        try
        {
            // Headers first: the body is read below through a length-limited stream, never buffered unbounded.
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!callerCt.IsCancellationRequested && timeout is not null)
        {
            // Una chiamata lunga (chat) scaduta non prova che Ryzhuk OS sia spento: era
            // occupato col modello. Esito Unreachable per il chiamante, ma lo stato di
            // raggiungibilita' non viene abbassato.
            return new RawResponse(RyzhukOsAdapterOutcome.Unreachable, null, null,
                $"Ryzhuk OS non ha risposto entro {(int)effectiveTimeout.TotalSeconds} s ({relativePath})");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or SocketException)
        {
            Mark(false);
            return new RawResponse(RyzhukOsAdapterOutcome.Unreachable, null, null, ex.Message);
        }

        using (response)
        {
            var statusCode = (int)response.StatusCode;

            if (statusCode is >= 300 and < 400)
            {
                // Never followed, never re-sent (D4): the Location target could be any host.
                // The peer answered, so it is reachable; the call itself fails closed.
                Mark(true);
                return new RawResponse(RyzhukOsAdapterOutcome.ClientError, statusCode, null, RyzhukOsProtocolCodes.RedirectRefused);
            }

            if (statusCode == 402)
            {
                // Raggiungibile: ha rifiutato per tetto di spesa superato (T-019b), non
                // per irraggiungibilita' o emergenza.
                Mark(true);
                var errorBody402 = await SafeReadJsonAsync(response, maxResponseBytes, ct).ConfigureAwait(false);
                var reason402 = errorBody402 is { } el402 && el402.ValueKind == JsonValueKind.Object
                    && (el402.TryGetProperty("reason", out var reasonProp) || el402.TryGetProperty("error", out reasonProp))
                    ? reasonProp.GetString()
                    : null;
                return new RawResponse(RyzhukOsAdapterOutcome.BudgetExceeded, statusCode, errorBody402, reason402 ?? "tetto di spesa superato (402)");
            }

            if (statusCode == 423)
            {
                // Ryzhuk OS e' raggiungibile: ha bloccato le scritture (emergenza attiva, D7),
                // non e' spento.
                Mark(true);
                return new RawResponse(RyzhukOsAdapterOutcome.Blocked, statusCode, await SafeReadJsonAsync(response, maxResponseBytes, ct).ConfigureAwait(false),
                    "Ryzhuk OS ha bloccato le scritture (emergenza attiva)");
            }

            if (statusCode >= 500)
            {
                Mark(false);
                // Il motivo scritto da Ryzhuk OS (es. "TypeError: ...") entra nel messaggio:
                // senza, un 500 si diagnostica solo a tentativi (collaudo reale del 28/09).
                var errorBody5xx = await SafeReadJsonAsync(response, maxResponseBytes, ct).ConfigureAwait(false);
                var reason5xx = errorBody5xx is { } el5xx && el5xx.ValueKind == JsonValueKind.Object
                    && el5xx.TryGetProperty("error", out var error5xx) && error5xx.ValueKind == JsonValueKind.String
                    ? error5xx.GetString()
                    : null;
                return new RawResponse(RyzhukOsAdapterOutcome.Unreachable, statusCode, errorBody5xx,
                    string.IsNullOrWhiteSpace(reason5xx)
                        ? $"Ryzhuk OS ha risposto {statusCode}"
                        : $"Ryzhuk OS ha risposto {statusCode}: {(reason5xx.Length > 300 ? reason5xx[..300] : reason5xx)}");
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                Mark(true);
                return new RawResponse(RyzhukOsAdapterOutcome.Denied, statusCode, await SafeReadJsonAsync(response, maxResponseBytes, ct).ConfigureAwait(false),
                    "token peer mancante/errato o origine non fidata (untrusted_content su una rotta che scrive)");
            }

            if (!response.IsSuccessStatusCode)
            {
                Mark(true);
                var errorBody = await SafeReadJsonAsync(response, maxResponseBytes, ct).ConfigureAwait(false);
                var message = errorBody is { } el && el.ValueKind == JsonValueKind.Object && el.TryGetProperty("error", out var errorProp)
                    ? errorProp.GetString()
                    : null;
                return new RawResponse(RyzhukOsAdapterOutcome.ClientError, statusCode, errorBody, message ?? $"errore {statusCode}");
            }

            Mark(true);
            return new RawResponse(RyzhukOsAdapterOutcome.Ok, statusCode, await SafeReadJsonAsync(response, maxResponseBytes, ct).ConfigureAwait(false), null);
        }
    }

    private static RyzhukOsAdapterResult<T> ToResult<T>(RawResponse raw)
    {
        if (raw.Outcome != RyzhukOsAdapterOutcome.Ok)
        {
            return RyzhukOsAdapterResult<T>.Failure(raw.Outcome, raw.Error ?? "errore sconosciuto", raw.StatusCode);
        }

        if (raw.Body is null)
        {
            return RyzhukOsAdapterResult<T>.Failure(RyzhukOsAdapterOutcome.ClientError, "risposta di Ryzhuk OS vuota o interrotta", raw.StatusCode);
        }

        try
        {
            var value = raw.Body.Value.Deserialize<T>(RyzhukJson.Options)!;
            return RyzhukOsAdapterResult<T>.Ok(value, raw.StatusCode ?? 200);
        }
        catch (JsonException ex)
        {
            return RyzhukOsAdapterResult<T>.Failure(RyzhukOsAdapterOutcome.ClientError, "risposta di Ryzhuk OS non conforme: " + ex.Message, raw.StatusCode);
        }
    }

    /// <summary>
    /// Reads a JSON body of at most <paramref name="maxBytes"/>. A declared length above the limit is refused without reading, and an
    /// undeclared or understated length is cut off at the limit; both give null, which <see cref="ToResult{T}"/> reports as an empty or
    /// interrupted answer (a peer must not be able to make the assistant buffer an unbounded body).
    /// </summary>
    private static async Task<JsonElement?> SafeReadJsonAsync(HttpResponseMessage response, long maxBytes, CancellationToken ct)
    {
        try
        {
            var declared = response.Content.Headers.ContentLength;
            if (declared == 0 || declared > maxBytes)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var limited = new LimitedReadStream(stream, maxBytes);
            return await JsonSerializer.DeserializeAsync<JsonElement>(limited, cancellationToken: ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or OperationCanceledException or HttpRequestException or IOException)
        {
            // Corpo illeggibile, interrotto, scaduto a meta' o oltre il limite: nessuna eccezione non
            // gestita verso il chiamante (D7); ToResult lo tratta come risposta vuota.
            return null;
        }
    }

    /// <summary>Forward-only read view over a response body that fails with an <see cref="IOException"/> once more than the limit was read.</summary>
    private sealed class LimitedReadStream(Stream inner, long limit) : Stream
    {
        private long _remaining = limit;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var read = inner.Read(buffer[..Window(buffer.Length)]);
            return Account(read);
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer[..Window(buffer.Length)], cancellationToken).ConfigureAwait(false);
            return Account(read);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        // One byte more than what is left is requested, so that data beyond the limit is noticed instead of silently ignored.
        private int Window(int requested) => (int)Math.Min(requested, _remaining + 1);

        private int Account(int read)
        {
            _remaining -= read;
            return _remaining < 0 ? throw new IOException("Ryzhuk OS response exceeds the allowed size.") : read;
        }
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>Esito unione di POST /tasks: solo uno dei due e' valorizzato, secondo lo status code (201/202).</summary>
public sealed record RyzhukOsTaskOutcome
{
    public RyzhukOsTaskResult? Created { get; init; }

    public RyzhukOsInboxItem? Queued { get; init; }
}
