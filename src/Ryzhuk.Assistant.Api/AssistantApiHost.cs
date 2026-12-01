using System.Linq;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api.Endpoints;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Health;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Perception;
using Ryzhuk.Assistant.Core.Voice;

namespace Ryzhuk.Assistant.Api;

/// <summary>
/// Costruisce (senza avviarlo) il WebApplication del Ryzhuk Assistant Service:
/// base path /v1/assistant, Kestrel solo su 127.0.0.1 (D3), porta da
/// RYZHUK_ASSISTANT_PORT (default 8802; 0 = porta effimera, usato dai test).
/// </summary>
public static class AssistantApiHost
{
    /// <param name="portOverride">
    /// Porta esplicita (i test passano 0 = effimera, assegnata dal SO, senza toccare
    /// RYZHUK_ASSISTANT_PORT: una variabile d'ambiente di processo non e' sicura fra
    /// test paralleli). null = risolvi da RYZHUK_ASSISTANT_PORT (default 8802, comando `serve`).
    /// </param>
    /// <param name="configureServices">Hook applied after the core registrations (tests: replace a service with a hermetic fake or options; the Host: the Velopack update applier).</param>
    /// <param name="codingWorkRootOverride">Explicit coding-task work root (tests). null = <c>&lt;dataRootOverride&gt;-work</c> for a test data root, RYZHUK_ASSISTANT_CODING_WORK_DIR or its default in production.</param>
    public static WebApplication Build(string[] args, string? dataRootOverride = null, int? portOverride = null, Action<IServiceCollection>? configureServices = null, string? codingWorkRootOverride = null) =>
        BuildCore(args, dataRootOverride, portOverride, configureServices, codingWorkRootOverride, extraGroupEndpoints: null);

    /// <summary>Same as <see cref="Build"/>; <paramref name="extraGroupEndpoints"/> (tests only) maps more endpoints on the <c>/v1/assistant</c> group, behind its filters.</summary>
    internal static WebApplication BuildCore(string[] args, string? dataRootOverride, int? portOverride, Action<IServiceCollection>? configureServices, string? codingWorkRootOverride, Action<RouteGroupBuilder>? extraGroupEndpoints)
    {
        // OBS1 follow-up: no outbound HTTP call of this process carries traceparent/tracestate/baggage (a trace id would tell a provider which calls belong together).
        // The handlers of the provider clients already opt out; this is the process-wide belt for every other HttpClient.
        System.Diagnostics.DistributedContextPropagator.Current = System.Diagnostics.DistributedContextPropagator.CreateNoOutputPropagator();

        // TASK-040a: the content root is the directory of the assembly, NOT the working directory, so appsettings.json is only ever
        // read from next to the binaries: a file in whatever directory the host was started from cannot redirect the chat text
        // to another model server. Chat__* environment variables and the command line still override it.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
        // TASK-032b: `serve --safe-mode` / RYZHUK_ASSISTANT_SAFE_MODE=1 force recovery safe mode. Registered first: the core only adds defaults.
        builder.Services.AddSingleton(Ryzhuk.Assistant.Core.Recovery.RecoveryOptions.FromEnvironment(args));
        builder.Services.AddRyzhukAssistantCore(
            dataRootOverride,
            // Una radice dati esplicita e' solo dei test: le missioni stanno SOTTO di essa, mai in
            // RYZHUK_ASSISTANT_MISSIONS_DIR (la riconciliazione degli orfani cancella cloni!).
            missionsRootOverride: dataRootOverride is null ? null : Path.Combine(dataRootOverride, "missions"),
            // Same for the coding work root: the startup reconcile deletes below it (see AddRyzhukAssistantCore).
            codingWorkRootOverride: codingWorkRootOverride);
        // NAME1: the display name is read once from configuration; the panel page and the chat prompt both take it from this instance.
        builder.Services.TryAddSingleton(Ryzhuk.Assistant.Core.ProductInfo.FromConfiguration(builder.Configuration));
        builder.Services.AddRyzhukChat(builder.Configuration);
        // EXEC1a: the executors (Ryzhuk OS, Claude Code, Codex, Anthropic API, OpenAI API) behind one gated service; they share the chat's strong gateway.
        builder.Services.AddRyzhukExecutors(builder.Configuration);
        // TASK-024: the push-to-talk session over the fake engines; refuses to start on an unknown Voice:Engine.
        builder.Services.AddRyzhukVoice(builder.Configuration);
        builder.Services.AddRyzhukPerception(builder.Configuration);
        // TRUST10: the one production trust context (place and session from server-side evidence only); replaces the Core's no-request default.
        builder.Services.AddHttpContextAccessor();
        builder.Services.Replace(ServiceDescriptor.Singleton<Ryzhuk.Assistant.Core.Security.Trust.ITrustRequestContext, Ryzhuk.Assistant.Api.Trust.HttpTrustRequestContext>());
        builder.Services.TryAddSingleton<Ryzhuk.Assistant.Api.Trust.OperationProofStash>();
        builder.Services.TryAddSingleton<Ryzhuk.Assistant.Api.Trust.TrustAuditThrottle>();
        builder.Services.TryAddSingleton<Ryzhuk.Assistant.Api.Trust.TrustStreamOptions>();
        configureServices?.Invoke(builder.Services);
        // R5: /events keepalive + concurrent-stream cap. TryAdd: a test may register smaller limits.
        builder.Services.TryAddSingleton(new EventStreamOptions());
        builder.Services.TryAddSingleton<EventStreamLimiter>();
        // SERVIZI1A: read-only service catalog (models + locality + owner price list) behind GET /services.
        builder.Services.TryAddSingleton<Ryzhuk.Assistant.Core.Registries.ServiceCatalog>();
        // PANEL-P3a: the owner's read-only «Da decidere» list (pending approvals + open owner requests).
        builder.Services.TryAddSingleton<Ryzhuk.Assistant.Core.Decisions.DecisionQueue>();
        // EXPLAIN1: the owner's read-only «Perché?» (one mission or approval explained from the verified audit records).
        builder.Services.TryAddSingleton<Ryzhuk.Assistant.Core.Explain.ExplanationService>();
        var port = portOverride ?? ResolvePort();
        // TryAdd: a test that already registered its own doctor or cache keeps it.
        builder.Services.AddRyzhukAssistantHealth(port);

        // snake_case ovunque (Results.Ok/Json, model binding): combacia con gli
        // schema dei contratti (snapshot_required, risk_class, autonomy_mode...).
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = RyzhukJson.Options.PropertyNamingPolicy;
            options.SerializerOptions.PropertyNameCaseInsensitive = true;
            options.SerializerOptions.DefaultIgnoreCondition = RyzhukJson.Options.DefaultIgnoreCondition;
        });

        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));

        var app = builder.Build();

        // "creato al primo avvio" (contratto T-013): garantisce che owner.token esista
        // gia' all'avvio del servizio, non solo alla prima richiesta autenticata. Il
        // valore non va mai in log: per leggerlo/rigenerarlo, `Ryzhuk.Assistant.Host token rotate`.
        app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Security.OwnerTokenStore>().EnsureToken();
        app.Logger.LogInformation("Token del proprietario pronto in {Path} (mai in chiaro nei log; usa 'token rotate' per vederlo/rigenerarlo)", app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Storage.AssistantDataPaths>().OwnerTokenPath);

        // TASK-019a: the Fabric peer identity is generated at the first start. A failure must not stop the host: it is logged
        // (no detail, no key material) and GET /v1/assistant/peer/identity answers 503 peer_identity_unavailable.
        try
        {
            var peerIdentity = app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Fabric.PeerIdentityStore>().GetPublicIdentity();
            app.Logger.LogInformation("Peer identity ready (key_fingerprint {Fingerprint})", peerIdentity.KeyFingerprint);
        }
        catch (Exception ex)
        {
            // Only the exception type is logged: never a message, path or key material. The endpoint answers 503.
            app.Logger.LogWarning("Peer identity unavailable (peer_identity_unavailable, {ExceptionType}): the host keeps starting; the identity file is never regenerated automatically", ex.GetType().Name);
        }

        // TASK-019c (D6): the legacy peer-token protocol is loopback-only. A custom RYZHUK_OS_ADAPTER_URL
        // that is not a loopback IP literal runs the adapter client in no-token mode: logged once, host only
        // (never userinfo, path, query or token).
        var adapterEndpoint = Ryzhuk.Assistant.Core.RyzhukOs.RyzhukOsEndpointClassifier.Classify(Ryzhuk.Assistant.Core.RyzhukOs.RyzhukOsAdapterClient.ResolveBaseUrl());
        if (!adapterEndpoint.IsLoopback)
        {
            app.Logger.LogWarning(
                "Ryzhuk OS adapter endpoint (host {Host}) is not a loopback IP literal or is invalid: the peer token is never sent, adapter calls fail with ryzhuk_os_protocol_insecure / ryzhuk_os_endpoint_invalid",
                adapterEndpoint.Host ?? "(unparseable)");
        }

        // T-015 (AS-3): risolto subito per avviare davvero i suoi due cicli in background
        // (consumo del bus eventi, invio verso Ryzhuk OS) — un singleton mai risolto da
        // nessun endpoint resterebbe inerte per l'intera vita del processo.
        app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Audit.AuditReplicationService>();
        // RFC-008 §5, requisito 3: idem per la sincronizzazione permessi - un
        // singleton mai risolto non avvierebbe mai il suo ciclo di invio.
        app.Services.GetRequiredService<Ryzhuk.Assistant.Core.RyzhukOs.PermissionSyncService>();
        // EXEC1a: its constructor registers the executor.run approval handler (and the hash binding). Resolved here, not on the first
        // request, so an approval stored before a restart can still be approved and run by the new process.
        app.Services.GetRequiredService<ExecutionService>();

        // T-019b3 requisito 4: le missioni "running" al momento dello spegnimento non hanno
        // finito il loro turno - si rimettono in coda QUI, nel punto di composizione (E-04),
        // prima che MissionQueueWorker (avviato da app.RunAsync insieme agli altri
        // IHostedService) inizi a consumare la coda, cosi' riprendono dal checkpoint SQLite
        // senza intervento del proprietario. ReclaimLeasedAsync prima: se il processo e'
        // caduto fra "presa in carico" (leased) e "conferma" di un turno precedente, quella
        // voce va recuperata ("riprova", E-13) prima di riaccodare - altrimenti l'Enqueue
        // idempotente la ignorerebbe (riga gia' presente, leased) e la missione resterebbe
        // bloccata per sempre.
        var missionQueue = app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Missions.IMissionQueue>();
        missionQueue.ReclaimLeasedAsync(CancellationToken.None).GetAwaiter().GetResult();
        var missionStore = app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Missions.MissionStore>();
        // SECFIX1 (audit F2): a persisted emergency stop is in force from startup (AssistantService mirrors it in its constructor). Running
        // missions are paused here, BEFORE the re-enqueue below, so a restart under stop leaves nothing running or queued for the worker;
        // the queue worker additionally dequeues nothing while the stop is engaged.
        var startupService = app.Services.GetRequiredService<AssistantService>();
        if (app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Capabilities.CapabilityEmergencyStop>().IsActive)
        {
            startupService.PauseMissionsForEmergencyStop();
        }

        var allMissions = missionStore.ListAll();
        foreach (var running in allMissions.Where(m => m.Status == Ryzhuk.Assistant.Contracts.MissionStatus.Running))
        {
            missionQueue.EnqueueAsync(running.Id, CancellationToken.None).GetAwaiter().GetResult();
        }

        // T-061 REVIEW2 N8 (MINORE): contenitori 'rz-mission-*' orfani (un crash
        // dell'Assistant fra l'avvio del contenitore e la sua uscita normale - '--rm'
        // pulisce solo all'uscita) fermati/rimossi PRIMA della riconciliazione dei
        // worktree sotto — altrimenti un contenitore orfano ancora vivo potrebbe
        // scrivere in un worktree che la riconciliazione sta per cancellare.
        if (Ryzhuk.Assistant.Core.Broker.DockerAvailability.IsAvailable(out _))
        {
            // T-061g requisito 1: SOLO i contenitori del PROPRIO archivio dati (mai
            // 'label=rz-mission' da solo, che colpirebbe anche i contenitori di
            // un'altra istanza/test dell'Assistant in esecuzione in parallelo con un
            // archivio dati diverso — root cause verificata dei fallimenti exit
            // 137/143, log U-t061f1).
            var archiveLabel = Ryzhuk.Assistant.Core.Broker.DockerArchiveLabel.Compute(
                app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Storage.AssistantDataPaths>().RootDirectory);
            var removedContainers = Ryzhuk.Assistant.Core.Broker.DockerOrphanCleanup.CleanupAsync(new Ryzhuk.Assistant.Core.Broker.RealDockerProcessRunner(), archiveLabel, CancellationToken.None).GetAwaiter().GetResult();
            if (removedContainers > 0)
            {
                app.Logger.LogInformation("Rimossi {Count} contenitori 'rz-mission-*' orfani all'avvio (stesso archivio dati)", removedContainers);
            }

            // Schema 1.2: reti interne di missione (servizi) rimaste dalla vita precedente
            // dello stesso archivio — dopo i contenitori, che vi erano collegati.
            var removedNetworks = Ryzhuk.Assistant.Core.Broker.DockerOrphanCleanup.CleanupNetworksAsync(new Ryzhuk.Assistant.Core.Broker.RealDockerProcessRunner(), archiveLabel, CancellationToken.None).GetAwaiter().GetResult();
            if (removedNetworks > 0)
            {
                app.Logger.LogInformation("Rimosse {Count} reti di missione orfane all'avvio (stesso archivio dati)", removedNetworks);
            }

            // Schema 1.3: volumi delle cartelle di dipendenze delle missioni rimasti
            // dalla vita precedente dello stesso archivio — dopo i contenitori che li usavano.
            var removedVolumes = Ryzhuk.Assistant.Core.Broker.DockerOrphanCleanup.CleanupVolumesAsync(new Ryzhuk.Assistant.Core.Broker.RealDockerProcessRunner(), archiveLabel, CancellationToken.None).GetAwaiter().GetResult();
            if (removedVolumes > 0)
            {
                app.Logger.LogInformation("Rimossi {Count} volumi di missione orfani all'avvio (stesso archivio dati)", removedVolumes);
            }
        }

        // T-061 IMPORTANTE I5: worktree orfani (creati ma il cui checkpoint di pulizia
        // non e' mai stato salvato per un crash del processo) rimossi QUI, prima che il
        // worker della coda riprenda a lavorare — confrontando 'git worktree list' di
        // ogni repository configurato con i percorsi attesi delle missioni non ancora
        // terminali (running/paused/draft/awaiting_approval: queste ultime tengono
        // deliberatamente il worktree per la revisione del proprietario).
        var worktreeManager = app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Worktree.IWorktreeManager>();
        var nonTerminalWorktreeMissions = allMissions
            .Where(m => !string.IsNullOrWhiteSpace(m.RepositoryId) && m.BranchCreated
                && m.Status is Ryzhuk.Assistant.Contracts.MissionStatus.Running or Ryzhuk.Assistant.Contracts.MissionStatus.Paused
                    or Ryzhuk.Assistant.Contracts.MissionStatus.Draft or Ryzhuk.Assistant.Contracts.MissionStatus.AwaitingApproval)
            .ToList();
        var expectedActiveWorktreePaths = nonTerminalWorktreeMissions.Select(m => m.WorkingFolder).ToList();

        // T-061 REVIEW2 N1 (BLOCCANTE, "il gitdir va persistito nel record della
        // missione, cosi' resta disponibile dopo un riavvio"): la mappa in memoria di
        // CommandAllowlistProvider e' vuota appena il processo riparte — senza
        // ri-registrare QUI il gitdir persistito di ogni missione ancora attiva,
        // ComputeDiffAsync/il Broker negherebbero ogni git su quel worktree finche' la
        // missione non viene ricreata da zero. PRIMA della riconciliazione sotto (che
        // usa gia' l'elenco consentito/allowlist, indipendente da questa mappa).
        //
        // T-061h (bug scoperto verificando requisito 1): un clone isolato (<see
        // cref="Ryzhuk.Assistant.Core.Worktree.IsolatedCloneManager"/>, T-061f) ha
        // SEMPRE <c>GitDir</c> nullo (nessun file '.git' di redirezione da fissare) —
        // era quindi SEMPRE saltato qui, e restava "non registrato" (gate R4) per il
        // resto della vita della missione dopo un riavvio: NESSUN comando sandbox
        // (git incluso) piu' ammesso. 'GitDir' nullo/vuoto non significa piu' "niente
        // da ri-registrare" (era vero SOLO per una missione precedente a N1, prima di
        // T-061f) — Reattach lo gestisce comunque (IsolatedCloneManager registra il
        // clone come attendibile, GitWorktreeManager si limita a passare '' come
        // prima). Salta SOLO se il repository non e' (piu') configurato: nessuna
        // ri-registrazione possibile in quel caso, fail-closed comunque.
        var allowlistProvider = app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Broker.CommandAllowlistProvider>();
        foreach (var mission in nonTerminalWorktreeMissions)
        {
            if (!allowlistProvider.TryGetRepository(mission.RepositoryId!, out var repo) || string.IsNullOrWhiteSpace(repo.SourcePath))
            {
                continue; // repository non (piu') configurato: nessuna ri-registrazione possibile, il primo comando sandbox/git su questo worktree verra' negato (fail-closed, mai un fallback all'auto-scoperta).
            }

            worktreeManager.Reattach(mission.RepositoryId!, mission.WorkingFolder, repo.SourcePath!, mission.GitDir ?? "");
        }

        worktreeManager.ReconcileOrphansAsync(expectedActiveWorktreePaths, CancellationToken.None).GetAwaiter().GetResult();

        // TASK-013b: first in the pipeline, so 401/404 and every endpoint response get nosniff + no-store.
        app.UseMiddleware<ResponseHardeningMiddleware>();
        app.UseMiddleware<UnhandledExceptionMiddleware>();
        app.UseMiddleware<OwnerBearerAuthMiddleware>();
        MapEndpoints(app, extraGroupEndpoints);
        return app;
    }

    public static int ResolvePort()
    {
        var raw = Environment.GetEnvironmentVariable("RYZHUK_ASSISTANT_PORT");
        return int.TryParse(raw, out var parsed) ? parsed : 8802;
    }

    private static async Task StreamEventsAsync(HttpContext context, AssistantService service, TimeSpan keepaliveInterval)
    {
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.Headers["X-Accel-Buffering"] = "no";
        context.Response.ContentType = "text/event-stream";

        // Manda subito gli header. StartAsync da sola NON basta: verificato che Kestrel
        // non li scrive sul filo finche' non c'e' un primo byte di corpo con Flush, e il
        // pannello (fetch + body.getReader()) o un client ResponseHeadersRead restava
        // in attesa del primo evento. Un commento SSE iniziale + Flush li sblocca.
        // Iscrizione PRIMA degli header: chi riceve gli header e' gia' iscritto, nessun
        // evento perso tra connessione e subscribe.
        var ct = context.RequestAborted;
        using var subscription = service.SubscribeEvents(out var reader);
        try
        {
            await context.Response.StartAsync(ct);
            await context.Response.WriteAsync(": connected\n\n", ct);
            await context.Response.Body.FlushAsync(ct);

            while (true)
            {
                // Idle for the keepalive interval -> SSE comment (no event) so proxies do not close a silent stream.
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
                idle.CancelAfter(keepaliveInterval);
                try
                {
                    if (!await reader.WaitToReadAsync(idle.Token)) break;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    await context.Response.WriteAsync(": keepalive\n\n", ct);
                    await context.Response.Body.FlushAsync(ct);
                    continue;
                }

                while (reader.TryRead(out var envelope))
                {
                    // Restricted material must not leave the process (same rule as the persistent log and the history).
                    if (envelope.RzVisibility == EventVisibility.Restricted) continue;

                    var json = JsonSerializer.Serialize(envelope, RyzhukJson.Options);
                    await context.Response.WriteAsync($"event: {envelope.Type}\n", ct);
                    await context.Response.WriteAsync($"data: {json}\n\n", ct);
                    await context.Response.Body.FlushAsync(ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // client disconnesso: normale, non un errore.
        }
    }

    private static void MapEndpoints(WebApplication app, Action<RouteGroupBuilder>? extraGroupEndpoints)
    {
        var group = app.MapGroup("/v1/assistant");

        // A body whose Content-Type is not JSON makes ReadFromJsonAsync throw InvalidOperationException (a 500): refuse it up front.
        group.AddEndpointFilter(async (filterContext, next) =>
        {
            var request = filterContext.HttpContext.Request;
            var hasBody = request.ContentLength is > 0 || request.Headers.TransferEncoding.Count > 0;
            return hasBody && !request.HasJsonContentType()
                ? Results.Json(new { error = "unsupported_media_type", message = "Content-Type deve essere application/json" }, statusCode: StatusCodes.Status415UnsupportedMediaType)
                : await next(filterContext);
        });

        // TRUST11B2: every route of the group needs its trust rule (zone proof, self-authorized or exempt) before the handler runs.
        // The marker is how a test proves every endpoint of the group got the filter (metadata, not the URL prefix).
        group.AddEndpointFilter<Ryzhuk.Assistant.Api.Trust.OwnerRouteTrustFilter>();
        group.WithMetadata(Ryzhuk.Assistant.Api.Trust.OwnerRouteTrustFilterMarker.Instance);

        group.MapGet("/status", (AssistantService service) => Results.Ok(service.GetStatus()));

        group.MapPost("/start", (HttpRequest request, AssistantService service) =>
            HandleLifecycle(request, service, service.Start));

        group.MapPost("/pause", (HttpRequest request, AssistantService service) =>
            HandleLifecycle(request, service, service.Pause));

        group.MapPost("/stop", (HttpRequest request, AssistantService service) =>
            HandleLifecycle(request, service, service.Stop));

        group.MapPost("/resume", (HttpRequest request, AssistantService service) =>
            HandleLifecycle(request, service, service.Resume));

        group.MapGet("/config", (AssistantService service) => Results.Ok(service.GetConfig()));

        group.MapPatch("/config", async (HttpRequest request, AssistantService service) =>
        {
            if (!ActionOriginHeaderParser.TryParse(request.Headers, service.GetConfig().Authority.AsrMinConfidence, out var origin, out var headerError))
            {
                return Results.Json(new { error = "bad_request", message = headerError }, statusCode: StatusCodes.Status400BadRequest);
            }

            ConfigPatch? patch;
            try
            {
                patch = await request.ReadFromJsonAsync<ConfigPatch>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return Results.Json(new { error = "validation_error", message = ex.Message }, statusCode: StatusCodes.Status422UnprocessableEntity);
            }

            if (patch is null)
            {
                return Results.Json(new { error = "validation_error", message = "corpo JSON mancante" }, statusCode: StatusCodes.Status422UnprocessableEntity);
            }

            var correlationId = CorrelationId(request);
            var result = service.PatchConfig(patch, origin, correlationId);
            if (result.ErrorCode is not null)
            {
                // DEC-054: leaving the emergency stop was refused because its audit records are late; the stop stays in force.
                var failure = result.ErrorCode == AssistantService.StopAuditPendingErrorCode ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
                return Results.Json(new { error = result.ErrorCode, message = result.ValidationError }, statusCode: failure);
            }

            if (result.ValidationError is not null)
            {
                return Results.Json(new { error = "validation_error", message = result.ValidationError }, statusCode: StatusCodes.Status422UnprocessableEntity);
            }

            // T-016 requisito 6: approval_id reale, persistito in coda (Approvals).
            return DecisionToResult(result.Decision!, result.UpdatedConfig, result.ApprovalId);
        });

        group.MapPost("/policy/evaluate", async (HttpRequest request, AssistantService service) =>
        {
            PolicyRequest? policyRequest;
            try
            {
                policyRequest = await request.ReadFromJsonAsync<PolicyRequest>(RyzhukJson.Options);
            }
            catch (JsonException ex)
            {
                return Results.Json(new { error = "validation_error", message = ex.Message }, statusCode: StatusCodes.Status422UnprocessableEntity);
            }

            if (policyRequest is null)
            {
                return Results.Json(new { error = "validation_error", message = "corpo JSON mancante" }, statusCode: StatusCodes.Status422UnprocessableEntity);
            }

            var decision = service.EvaluatePolicy(policyRequest, CorrelationId(request));
            return Results.Ok(decision);
        });

        // Filterable event history for the owner panel: memory first, then the persistent log (30 days). Filters are
        // validated (400 on bad input), the result is bounded (limit 1..1000, at most 31 day files read) and the route
        // stays behind the owner bearer middleware like every API endpoint.
        group.MapGet("/events/history", (HttpRequest request, Ryzhuk.Assistant.Core.Runtime.AssistantEventBus events) =>
        {
            var q = request.Query;
            if (!Ryzhuk.Assistant.Core.Runtime.EventQuery.TryParse(
                    q["limit"], q["type"], q["since"], q["until"], q["correlation_id"], q["actor_id"],
                    out var query, out var error))
            {
                return Results.Json(new { error = "validation_error", message = error }, statusCode: StatusCodes.Status400BadRequest);
            }

            return Results.Ok(events.Query(query));
        });

        group.MapGet("/events", async Task<IResult> (HttpContext context, AssistantService service, EventStreamOptions streamOptions, EventStreamLimiter limiter) =>
        {
            // Claim a slot before any side effect; released in the finally below whatever happens to the stream.
            if (!limiter.TryAcquire())
            {
                return Results.Json(
                    new { error = "too_many_event_streams", message = "troppi stream /events aperti; chiudine uno e riprova" },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            try
            {
                await StreamEventsAsync(context, service, streamOptions.KeepaliveInterval);
            }
            finally
            {
                limiter.Release();
            }

            return Results.Empty;
        });

        // T-016: registri modelli/tool/MCP, permessi/policy, code di approvazione,
        // snapshot/rollback e nodi — ogni endpoint mutante passa dal Control Plane Gate.
        ModelsEndpoints.Map(group);
        ServicesEndpoints.Map(group);
        LocalModelProfilesEndpoints.Map(group);
        ModelRoutingEndpoints.Map(group);
        ContextBuilderEndpoints.Map(group);
        MemoryEndpoints.Map(group);
        ToolsEndpoints.Map(group);
        McpEndpoints.Map(group);
        ToolCallsEndpoints.Map(group);
        PermissionsEndpoints.Map(group);
        PoliciesEndpoints.Map(group);
        ApprovalsEndpoints.Map(group);
        SnapshotsEndpoints.Map(group);
        RetentionEndpoints.Map(group);
        ProfileEndpoints.Map(group);
        TrustEndpoints.Map(group);
        IdentityEndpoints.Map(group);
        NodesEndpoints.Map(group);
        // T-019b (RFC-008 §7): Mission Control e runtime task su Microsoft Agent Framework.
        MissionsEndpoints.Map(group);
        RuntimeTasksEndpoints.Map(group);
        CapabilitiesEndpoints.Map(group);
        SelfAssessmentEndpoints.Map(group);
        HealthEndpoints.Map(group);
        CodingAgentsEndpoints.Map(group);
        RoadmapEndpoints.Map(group);
        AgentActivityEndpoints.Map(group);
        ObservationsEndpoints.Map(group);
        FailuresEndpoints.Map(group);
        FailureReviewEndpoints.Map(group);
        ExperimentsEndpoints.Map(group);
        ModelProposalsEndpoints.Map(group);
        // TASK-040a: the owner's single Italian chat.
        ChatEndpoints.Map(group);
        // TASK-043a: the owner's working memory (decisions, session summaries, classed preferences).
        WorkingMemoryEndpoints.Map(group);
        // MEMLOCAL1B1: the owner's memories (list and status; always local, never a model call).
        MemoriesEndpoints.Map(group);
        // TASK-042a: the owner's budget (capital, entries, spend limits and the evaluator).
        BudgetEndpoints.Map(group);
        // TASK-041b: the owner's goals and plans (owner only; the assistant has no route that changes them).
        GoalsEndpoints.Map(group);
        OpportunitiesEndpoints.Map(group);
        // TASK-047a1: the owner rules register (owner only; the assistant can only propose).
        OwnerRulesEndpoints.Map(group);
        // TASK-047a2: requests to the owner (human action, capital, tools, access); the owner answers with one tap.
        OwnerRequestsEndpoints.Map(group);
        // PANEL-P3a: one ordered, read-only list of what waits for the owner (risk, effect, deadline, safe default).
        DecisionsEndpoints.Map(group);
        // MEMHYGIENE1: GET /memory/hygiene, the read-only «Pulizia dei ricordi» report (owner only, no model call, no write).
        MemoryHygieneEndpoints.Map(group);
        // EXPLAIN1: GET /explain/{kind}/{id}, read only, owner only.
        ExplainEndpoints.Map(group);
        // AUDITVIEW1: GET /audit, the owner's read-only, paged, redacted view of the audit ledger.
        AuditViewEndpoints.Map(group);
        // TASK-047a3: opportunity experiments (not /experiments, which is TASK-017); owner approval per experiment and per action.
        OpportunityExperimentsEndpoints.Map(group);
        // TASK-047b: the commercial cycle of an approved experiment (offers, prospects, drafts; owner only, nothing here sends a message).
        CommercialEndpoints.Map(group);
        // TASK-044a: the autonomy levels 1-4, read only (owner only; the level follows the mode set through PATCH /config).
        AutonomyEndpoints.Map(group);
        // TASK-044b2: the owner-only level 4 limits (global caps, per-mission limits); the engine enforces them (044b1).
        MissionLimitsEndpoints.Map(group);
        // TASK-049a: the deterministic morning summary (owner only; sending it to Telegram is TASK-049b).
        MorningSummaryEndpoints.Map(group);
        // WEEKLY1: the read-only weekly summary with the spend forecast (owner only, no audit write).
        WeeklySummaryEndpoints.Map(group);
        // TASK-045b: owner-only web research (rz.api.research 1.0); research.web stays off until the owner approves it.
        ResearchEndpoints.Map(group);
        // TASK-045c: the owner's research.web on/off switch (owner only, audited).
        ResearchWebSwitchEndpoints.Map(group);
        // EXEC1a: the owner's read-only list of executors (availability, reason, cost to date); never a key.
        ExecutorsEndpoints.Map(group);
        // TASK-046a: the owner's read-only agent-message registry (who sent what to whom, for which project/activity).
        AgentMessageEndpoints.Map(group);
        OrchestratorEndpoints.Map(group);
        // QA1d: the owner's read-only quality view (last eval run, trend, baseline) from the published eval files.
        QualityEndpoints.Map(group);
        TracesEndpoints.Map(group);
        VoiceEndpoints.Map(group);
        PerceptionEndpoints.Map(group);
        PeerIdentityEndpoints.Map(group);

        // T-015 (AS-3): GET /graph, GET /graph/events — endpoint gia' previsti
        // dall'OpenAPI (contracts/assistant-control.openapi.yaml, tag "graph").
        GraphEndpoints.Map(group);
        // TASK033FIXA: run one automatic update round now.
        InstallUpdateEndpoints.Map(group);
        DashboardEndpoints.Map(app);
        // USE1b: panel login code (owner bearer only), one-time login redirect with the session cookie, logout.
        PanelLoginEndpoints.Map(app);
        extraGroupEndpoints?.Invoke(group);
    }

    private static IResult HandleLifecycle(HttpRequest request, AssistantService service, Func<ActionOrigin, string, LifecycleResult> action)
    {
        if (!ActionOriginHeaderParser.TryParse(request.Headers, service.GetConfig().Authority.AsrMinConfidence, out var origin, out var error))
        {
            return Results.Json(new { error = "bad_request", message = error }, statusCode: StatusCodes.Status400BadRequest);
        }

        var result = action(origin, CorrelationId(request));
        if (result.Conflict)
        {
            return Results.Json(new { error = "conflict", message = result.ConflictReason }, statusCode: StatusCodes.Status409Conflict);
        }

        return DecisionToResult(result.Decision!, result: null, result.ApprovalId);
    }

    /// <summary>
    /// TASK-013c: a RequireApproval outcome is only reported (202) together with the id of the persisted approval
    /// that was enqueued for it; an id is never invented here. A RequireApproval without an id is a server bug and
    /// fails closed (500), so the caller can never be told to wait for an approval that does not exist.
    /// </summary>
    private static IResult DecisionToResult(PolicyDecision decision, object? result, string? approvalId)
    {
        if (decision.Decision == PolicyOutcome.RequireApproval)
        {
            return string.IsNullOrWhiteSpace(approvalId)
                ? Results.Json(new { error = "internal_error", message = "approvazione richiesta ma nessuna voce in coda: azione non eseguita" }, statusCode: StatusCodes.Status500InternalServerError)
                : Results.Json(new { decision, approval_id = approvalId }, statusCode: StatusCodes.Status202Accepted);
        }

        return Results.Ok(new { decision, result });
    }

    private static string CorrelationId(HttpRequest request) =>
        request.Headers[ActionOriginHeaderParser.CommandIdHeader].FirstOrDefault() is { Length: > 0 } commandId
            ? commandId
            : Guid.NewGuid().ToString("n");
}
