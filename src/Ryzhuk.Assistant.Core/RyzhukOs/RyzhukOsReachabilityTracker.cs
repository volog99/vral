using System.Diagnostics;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.RyzhukOs;

/// <summary>
/// Ultimo esito noto di un contatto reale con Ryzhuk OS (T-015): aggiornato da chi
/// tocca davvero la rete (<see cref="Graph.GraphService"/> costruendo il grafo,
/// <see cref="Audit.AuditReplicationService"/> inviando la replica). Letto da
/// <c>AssistantService.GetStatus()</c> per <c>AssistantStatus.ryzhuk_os_reachable</c>
/// (D7): nessuna chiamata di rete extra solo per rispondere a GET /status, e nessun
/// valore inventato prima del primo controllo reale (default: non raggiungibile,
/// stesso comportamento di prima di questo incarico). Quando il valore CAMBIA
/// davvero (non ad ogni chiamata: solo alla transizione), pubblica lo stesso evento
/// "un nodo del grafo e' potenzialmente cambiato" di <see cref="ControlPlaneGate"/>
/// per il nodo <c>os:ryzhuk_os</c> (T-015 requisito B.5, "raggiungibilita' di Ryzhuk
/// OS" fra le cause di GET /graph/events).
/// </summary>
public sealed class RyzhukOsReachabilityTracker
{
    private readonly AssistantEventBus _events;
    private readonly object _gate = new();
    private volatile bool _reachable;
    private bool _hasValue;
    private long _stateStartedAt;

    public RyzhukOsReachabilityTracker(AssistantEventBus events)
    {
        _events = events;
    }

    public bool IsReachable => _reachable;

    private sealed record NegotiationSnapshot(string BaseUrl, RyzhukOsProtocolNegotiation Result);

    private volatile NegotiationSnapshot? _negotiation;

    /// <summary>TASK-019c: remembers the last protocol negotiation for <paramref name="baseUrl"/> so GET /status can show it without a network call.</summary>
    public void RecordNegotiation(string baseUrl, RyzhukOsProtocolNegotiation result) =>
        _negotiation = new NegotiationSnapshot(baseUrl, result);

    /// <summary>Drops the remembered negotiation (the peer failed: the next successful probe decides again).</summary>
    public void ClearNegotiation() => _negotiation = null;

    /// <summary>
    /// Protocol state for GET /status, derived from the currently configured endpoint and the last
    /// negotiation recorded for that same URL. No network call; no token or URL in the result.
    /// </summary>
    public RyzhukOsProtocolStatusDto GetProtocolStatus() => GetProtocolStatus(RyzhukOsAdapterClient.ResolveBaseUrl());

    /// <inheritdoc cref="GetProtocolStatus()"/>
    /// <param name="baseUrl">The adapter base URL the client is configured with.</param>
    public RyzhukOsProtocolStatusDto GetProtocolStatus(string baseUrl)
    {
        var endpoint = RyzhukOsEndpointClassifier.Classify(baseUrl);
        var snapshot = _negotiation;
        RyzhukOsProtocolNegotiation? negotiated = snapshot is not null && string.Equals(snapshot.BaseUrl, baseUrl, StringComparison.Ordinal)
            ? snapshot.Result
            : null;
        return new RyzhukOsProtocolStatusDto
        {
            Mode = RyzhukOsProtocolNegotiator.ModeFor(endpoint, negotiated),
            Loopback = endpoint is { IsValid: true, IsLoopback: true },
        };
    }

    /// <summary>Records an outcome observed now (a call that did no network I/O, or a caller that has no earlier start).</summary>
    public void Update(bool reachable) => Update(reachable, Stopwatch.GetTimestamp());

    /// <summary>
    /// Records the outcome of a call that STARTED at <paramref name="startedAt"/> (<see cref="Stopwatch.GetTimestamp"/>).
    /// Adapter calls run concurrently (graph, permission sync, profile cache, audit replication): a slow call that started
    /// before the one that produced the current state must not overwrite it when it finishes later, or the panel would show
    /// Ryzhuk OS unreachable right after a successful contact. Such a stale outcome is ignored.
    /// </summary>
    public void Update(bool reachable, long startedAt)
    {
        bool changed;
        lock (_gate)
        {
            if (_hasValue && startedAt < _stateStartedAt)
            {
                return;
            }

            changed = !_hasValue || _reachable != reachable;
            _reachable = reachable;
            _hasValue = true;
            _stateStartedAt = startedAt;
        }

        if (!changed)
        {
            return;
        }

        var envelope = _events.BuildEnvelope(
            type: "rz.assistant.graph.node_changed",
            subject: "ryzhuk-assistant/graph/os:ryzhuk_os",
            data: new { node_id = "os:ryzhuk_os", action = reachable ? "ryzhuk_os.reachable" : "ryzhuk_os.unreachable" },
            actorType: ActorType.Ai,
            actorId: "ryzhuk-assistant",
            visibility: EventVisibility.Owner,
            risk: EventRisk.Low,
            correlationId: Guid.NewGuid().ToString("n"));
        _events.Publish(envelope);
    }
}
