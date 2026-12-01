using System.Net;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Server HTTP finto per l'Adapter di Ryzhuk OS (T-015, requisito B.6: "un server HTTP
/// finto che risponde come l'OpenAPI dell'Adapter"), su una porta effimera reale
/// (HttpListener, come <see cref="FakeOllamaServer"/>): <see cref="RyzhukOsAdapterClient"/>
/// parla davvero via rete con GET /graph e POST /audit, bearer token incluso.
/// </summary>
public sealed class FakeRyzhukOsAdapterServer : IDisposable
{
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private readonly string _expectedBearerToken;
    private readonly NeuralCoreGraphDto _graph;
    private int _auditPostCount;

    public int AuditPostCount => Volatile.Read(ref _auditPostCount);

    /// <summary>T-018a2: risposta finta di POST /models/route, o null per rispondere 423 (emergenza) su questa rotta.</summary>
    public RyzhukOsModelRouteResult? ModelRouteResponse { get; set; }

    /// <summary>T-018a2: true forza 423 su /models/route e /context/build (emergenza attiva su Ryzhuk OS), come le altre rotte dell'Adapter.</summary>
    public bool EmergencyBlocked { get; set; }

    /// <summary>T-018a2: risposta finta di POST /context/build, o null per rispondere 423 (emergenza) su questa rotta.</summary>
    public RyzhukOsContextBuildResult? ContextBuildResponse { get; set; }

    /// <summary>T-018b3a: risposta finta di GET /memory/search, o null per rispondere 423 (emergenza) su questa rotta.</summary>
    public RyzhukOsMemorySearchResult? MemorySearchResponse { get; set; }

    /// <summary>T-018b3a: risposta finta di POST /memory/propose, o null per rispondere 423 (emergenza) su questa rotta.</summary>
    public RyzhukOsMemoryProposeResult? MemoryProposeResponse { get; set; }

    /// <summary>T-018b3a: l'ultima intestazione X-Ryzhuk-Origin-Type ricevuta su /memory/propose - per verificare che il client inoltri l'origine VERA (ADR-078), non una fissa.</summary>
    public string? LastProposeOriginType { get; private set; }

    // RFC-008 §5, requisito 3: sincronizzazione permessi.
    private int _permissionsPutCount;

    /// <summary>Quante volte PUT /permissions e' arrivata - per verificare "all'avvio e a ogni modifica" senza contare i tentativi falliti a parte.</summary>
    public int PermissionsPutCount => Volatile.Read(ref _permissionsPutCount);

    /// <summary>L'ultimo corpo JSON ricevuto da PUT /permissions, cosi' un test verifica esattamente cosa e' stato inviato.</summary>
    public string? LastPermissionsBody { get; private set; }

    /// <summary>Risposta finta di PUT /permissions, o null per rispondere 423 (emergenza, come le altre rotte) quando EmergencyBlocked e' true.</summary>
    public RyzhukOsPermissionSyncResult? PermissionsSyncResponse { get; set; }

    /// <summary>Risposta finta di GET /permissions.</summary>
    public RyzhukOsPermissionLevelsDto? PermissionsGetResponse { get; set; }

    // T-041b: profili dei modelli locali.

    /// <summary>Risposta finta di GET /local-models/profiles.</summary>
    public RyzhukOsLocalModelProfileListResult? LocalModelProfilesResponse { get; set; }

    /// <summary>Risposta finta di PUT /local-models/profiles/{id}, o null per rispondere 409 con <see cref="LocalModelProfilePutConflictError"/>.</summary>
    public RyzhukOsLocalModelProfilePutResult? LocalModelProfilePutResponse { get; set; }

    /// <summary>Non null: PUT /local-models/profiles/{id} risponde 409 con questo messaggio invece della risposta OK.</summary>
    public string? LocalModelProfilePutConflictError { get; set; }

    /// <summary>L'ultimo corpo JSON ricevuto da PUT /local-models/profiles/{id} - per verificare cosa il client ha davvero inoltrato.</summary>
    public string? LastLocalModelProfilePutBody { get; private set; }

    // T-019b: POST /models/chat - una coda di risposte scriptate, una per chiamata
    // (l'esecutore/il revisore del motore missioni chiamano piu' volte in sequenza).
    private readonly Queue<RyzhukOsChatResponse> _chatResponses = new();
    private readonly Lock _chatLock = new();

    /// <summary>Accoda la prossima risposta di POST /models/chat (FIFO, una per chiamata).</summary>
    public void EnqueueChatResponse(RyzhukOsChatResponse response)
    {
        lock (_chatLock)
        {
            _chatResponses.Enqueue(response);
        }
    }

    /// <summary>Se true, OGNI chiamata successiva a POST /models/chat risponde 402 (tetto di spesa superato) invece di consumare la coda.</summary>
    public bool ChatBudgetExceeded { get; set; }

    /// <summary>T-019b3: ritardo applicato prima di rispondere a POST /models/chat (simula un "comando lungo" per i test di pausa/annullamento durante l'esecuzione in background — mai a meta' di un comando, solo fra un turno e l'altro).</summary>
    public TimeSpan ChatResponseDelay { get; set; } = TimeSpan.Zero;

    /// <summary>Se true, OGNI chiamata successiva a POST /models/chat risponde 423 (kill switch), come EmergencyBlocked per le altre rotte.</summary>
    public bool ChatKillSwitch { get; set; }

    public int ChatCallCount => Volatile.Read(ref _chatCallCount);
    private int _chatCallCount;

    /// <summary>Corpo JSON grezzo dell'ULTIMA POST /models/chat ricevuta (T-019b: verificare cosa il motore missioni ha davvero inviato - trascrizione, tools per ruolo).</summary>
    public string? LastChatRequestJson { get; private set; }

    /// <summary>Tutti i corpi JSON di POST /models/chat ricevuti finora, in ordine (stesso scopo di <see cref="LastChatRequestJson"/> ma per verificare l'intera sequenza di chiamate).</summary>
    public IReadOnlyList<string> ChatRequestJsons => _chatRequestJsons.ToArray();
    private readonly List<string> _chatRequestJsons = [];

    private FakeRyzhukOsAdapterServer(HttpListener listener, string expectedBearerToken, NeuralCoreGraphDto graph)
    {
        _listener = listener;
        _expectedBearerToken = expectedBearerToken;
        _graph = graph;
        _loop = Task.Run(AcceptLoopAsync);
    }

    public string BaseUrl { get; private init; } = "";

    public static FakeRyzhukOsAdapterServer Start(string expectedBearerToken, NeuralCoreGraphDto graph)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var port = System.Security.Cryptography.RandomNumberGenerator.GetInt32(20000, 40000);
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try
            {
                listener.Start();
                return new FakeRyzhukOsAdapterServer(listener, expectedBearerToken, graph) { BaseUrl = $"http://127.0.0.1:{port}" };
            }
            catch (HttpListenerException)
            {
                // porta gia' in uso: riprova.
            }
        }

        throw new InvalidOperationException("nessuna porta libera trovata per FakeRyzhukOsAdapterServer");
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception) when (_cts.IsCancellationRequested || !_listener.IsListening)
            {
                return;
            }

            _ = HandleAsync(ctx);
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx)
    {
        try
        {
            var authorized = ctx.Request.Headers["Authorization"] == $"Bearer {_expectedBearerToken}";
            if (!authorized)
            {
                ctx.Response.StatusCode = 401;
                ctx.Response.Close();
                return;
            }

            object body;
            if (ctx.Request.Url!.AbsolutePath == "/graph" && ctx.Request.HttpMethod == "GET")
            {
                body = _graph;
            }
            else if (ctx.Request.Url.AbsolutePath == "/audit" && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                await reader.ReadToEndAsync().ConfigureAwait(false);
                Interlocked.Increment(ref _auditPostCount);
                body = new RyzhukOsAuditResult { CommandId = ctx.Request.Headers["X-Ryzhuk-Origin-Command-Id"] };
            }
            else if (ctx.Request.Url.AbsolutePath == "/models/route" && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                await reader.ReadToEndAsync().ConfigureAwait(false);
                if (EmergencyBlocked)
                {
                    ctx.Response.StatusCode = 423;
                    ctx.Response.Close();
                    return;
                }

                body = ModelRouteResponse ?? throw new InvalidOperationException("ModelRouteResponse non impostato sul FakeRyzhukOsAdapterServer");
            }
            else if (ctx.Request.Url.AbsolutePath == "/context/build" && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                await reader.ReadToEndAsync().ConfigureAwait(false);
                if (EmergencyBlocked)
                {
                    ctx.Response.StatusCode = 423;
                    ctx.Response.Close();
                    return;
                }

                body = ContextBuildResponse ?? throw new InvalidOperationException("ContextBuildResponse non impostato sul FakeRyzhukOsAdapterServer");
            }
            else if (ctx.Request.Url.AbsolutePath == "/memory/search" && ctx.Request.HttpMethod == "GET")
            {
                if (EmergencyBlocked)
                {
                    ctx.Response.StatusCode = 423;
                    ctx.Response.Close();
                    return;
                }

                body = MemorySearchResponse ?? throw new InvalidOperationException("MemorySearchResponse non impostato sul FakeRyzhukOsAdapterServer");
            }
            else if (ctx.Request.Url.AbsolutePath == "/memory/propose" && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                await reader.ReadToEndAsync().ConfigureAwait(false);
                LastProposeOriginType = ctx.Request.Headers["X-Ryzhuk-Origin-Type"];
                if (EmergencyBlocked)
                {
                    ctx.Response.StatusCode = 423;
                    ctx.Response.Close();
                    return;
                }

                body = MemoryProposeResponse ?? throw new InvalidOperationException("MemoryProposeResponse non impostato sul FakeRyzhukOsAdapterServer");
            }
            else if (ctx.Request.Url.AbsolutePath == "/permissions" && ctx.Request.HttpMethod == "PUT")
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                LastPermissionsBody = await reader.ReadToEndAsync().ConfigureAwait(false);
                Interlocked.Increment(ref _permissionsPutCount);
                if (EmergencyBlocked)
                {
                    ctx.Response.StatusCode = 423;
                    ctx.Response.Close();
                    return;
                }

                body = PermissionsSyncResponse ?? throw new InvalidOperationException("PermissionsSyncResponse non impostato sul FakeRyzhukOsAdapterServer");
            }
            else if (ctx.Request.Url.AbsolutePath == "/permissions" && ctx.Request.HttpMethod == "GET")
            {
                if (EmergencyBlocked)
                {
                    ctx.Response.StatusCode = 423;
                    ctx.Response.Close();
                    return;
                }

                body = PermissionsGetResponse ?? throw new InvalidOperationException("PermissionsGetResponse non impostato sul FakeRyzhukOsAdapterServer");
            }
            else if (ctx.Request.Url.AbsolutePath == "/local-models/profiles" && ctx.Request.HttpMethod == "GET")
            {
                body = LocalModelProfilesResponse ?? throw new InvalidOperationException("LocalModelProfilesResponse non impostato sul FakeRyzhukOsAdapterServer");
            }
            else if (ctx.Request.Url.AbsolutePath.StartsWith("/local-models/profiles/", StringComparison.Ordinal) && ctx.Request.HttpMethod == "PUT")
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                LastLocalModelProfilePutBody = await reader.ReadToEndAsync().ConfigureAwait(false);
                if (EmergencyBlocked)
                {
                    ctx.Response.StatusCode = 423;
                    ctx.Response.Close();
                    return;
                }

                if (LocalModelProfilePutConflictError is { } conflict)
                {
                    ctx.Response.StatusCode = 409;
                    var conflictJson = JsonSerializer.Serialize(new { error = conflict, currentRevision = 1 }, RyzhukJson.Options);
                    var conflictBytes = Encoding.UTF8.GetBytes(conflictJson);
                    ctx.Response.ContentType = "application/json";
                    ctx.Response.ContentLength64 = conflictBytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(conflictBytes).ConfigureAwait(false);
                    ctx.Response.Close();
                    return;
                }

                body = LocalModelProfilePutResponse ?? throw new InvalidOperationException("LocalModelProfilePutResponse non impostato sul FakeRyzhukOsAdapterServer");
            }
            else if (ctx.Request.Url.AbsolutePath == "/models/chat" && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                var requestJson = await reader.ReadToEndAsync().ConfigureAwait(false);
                Interlocked.Increment(ref _chatCallCount);
                lock (_chatLock)
                {
                    LastChatRequestJson = requestJson;
                    _chatRequestJsons.Add(requestJson);
                }

                if (ChatKillSwitch)
                {
                    ctx.Response.StatusCode = 423;
                    ctx.Response.Close();
                    return;
                }

                if (ChatBudgetExceeded)
                {
                    ctx.Response.StatusCode = 402;
                    var errorJson = JsonSerializer.Serialize(new RyzhukOsChatErrorBody { Error = "budget_exceeded", Reason = "tetto di spesa della missione superato" }, RyzhukJson.Options);
                    var errorBytes = Encoding.UTF8.GetBytes(errorJson);
                    ctx.Response.ContentType = "application/json";
                    ctx.Response.ContentLength64 = errorBytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(errorBytes).ConfigureAwait(false);
                    ctx.Response.Close();
                    return;
                }

                if (ChatResponseDelay > TimeSpan.Zero)
                {
                    await Task.Delay(ChatResponseDelay).ConfigureAwait(false);
                }

                RyzhukOsChatResponse? next;
                lock (_chatLock)
                {
                    next = _chatResponses.Count > 0 ? _chatResponses.Dequeue() : null;
                }

                body = next ?? throw new InvalidOperationException("nessuna RyzhukOsChatResponse accodata (EnqueueChatResponse) per questa chiamata a /models/chat");
            }
            else
            {
                ctx.Response.StatusCode = 404;
                ctx.Response.Close();
                return;
            }

            var json = JsonSerializer.Serialize(body, RyzhukJson.Options);
            var bytes = Encoding.UTF8.GetBytes(json);
            ctx.Response.ContentType = "application/json";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
            ctx.Response.Close();
        }
        catch (Exception)
        {
            // client disconnesso o listener chiuso durante la risposta: ignorato, e'
            // solo un server di test.
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Close();
        try
        {
            _loop.Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // best-effort.
        }

        _cts.Dispose();
    }
}
