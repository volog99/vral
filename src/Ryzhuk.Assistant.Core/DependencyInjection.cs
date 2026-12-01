using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Graph;
using Ryzhuk.Assistant.Core.Infrastructure;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.ModelProposals;
using Ryzhuk.Assistant.Core.Nodes;
using Ryzhuk.Assistant.Core.Observations;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Retention;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Roadmap;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.SelfImprovement;
using Ryzhuk.Assistant.Core.Snapshots;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;

namespace Ryzhuk.Assistant.Core;

public static class DependencyInjection
{
    /// <summary>
    /// Registra il nucleo del servizio: cartella dati (RYZHUK_ASSISTANT_DATA o
    /// LocalApplicationData/RyzhukAssistant se overrideDataRoot e' null), token del
    /// proprietario, audit a catena hash, persistenza SQLite, event bus SSE,
    /// l'orchestratore AssistantService, le code di approvazione, i registri di
    /// modelli/tool/server MCP, gli snapshot e il Control Plane Gate (T-016). Tutto
    /// singleton: un solo processo, un solo scrittore per l'audit e per SQLite.
    /// </summary>
    /// <param name="codingWorkRootOverride">
    /// Explicit coding-task work root. When null and <paramref name="overrideDataRoot"/> is set (tests), the work root is the
    /// sibling <c>&lt;data&gt;-work</c>, never the process-wide RYZHUK_ASSISTANT_CODING_WORK_DIR: the startup reconcile
    /// deletes entries below it, so a host on a temp data root must not be able to reach the owner's real work directory.
    /// </param>
    public static IServiceCollection AddRyzhukAssistantCore(this IServiceCollection services, string? overrideDataRoot = null, string? missionsRootOverride = null, string? codingWorkRootOverride = null)
    {
        services.AddSingleton(_ => new AssistantDataPaths(
            overrideDataRoot,
            missionsRootOverride,
            codingWorkRootOverride ?? (overrideDataRoot is null ? null : AssistantDataPaths.ResolveCodingWorkDirectory(overrideDataRoot, null))));
        services.AddSingleton<OwnerTokenStore>();
        // USE1b: in-memory panel login codes and browser sessions (cookie), exchanged from the owner bearer.
        // SECFIX-USE1: sessions are bound to the owner token (rotation revokes them), every bulk revoke is audited, and engaging the
        // emergency stop ends them all. The stop subscription is made here, so it exists before any session can.
        services.AddSingleton(sp =>
        {
            var audit = sp.GetRequiredService<Ryzhuk.Assistant.Core.Audit.AuditLedger>();
            var store = new PanelSessionStore(
                TimeProvider.System,
                sp.GetRequiredService<OwnerTokenStore>().Fingerprint,
                (reason, count) => audit.Write(actor: "api", action: "panel.session_revoked", outcome: "allow", reason: reason, detail: $"sessions={count}"));
            sp.GetRequiredService<OwnerTokenStore>().Rotated += () => store.RevokeAll("token_rotated");
            sp.GetRequiredService<CapabilityEmergencyStop>().Changed += engaged =>
            {
                if (engaged)
                {
                    store.RevokeAll("emergency_stop");
                }
            };
            return store;
        });
        services.AddSingleton<Ryzhuk.Assistant.Core.Fabric.PeerIdentityStore>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Fabric.IPeerKeyResolver, Ryzhuk.Assistant.Core.Fabric.EmptyPeerKeyResolver>();
        services.AddSingleton<Ryzhuk.Assistant.Core.Fabric.IPeerNonceStore, Ryzhuk.Assistant.Core.Fabric.SqlitePeerNonceStore>();
        services.AddSingleton<Ryzhuk.Assistant.Core.Fabric.PeerEnvelopeSigner>();
        services.AddSingleton<Ryzhuk.Assistant.Core.Fabric.PeerEnvelopeVerifier>();
        services.AddSingleton<AuditLedger>();
        Ryzhuk.Assistant.Core.Backup.BackupServiceCollectionExtensions.AddRyzhukAssistantBackup(services);
        Ryzhuk.Assistant.Core.Recovery.RecoveryServiceCollectionExtensions.AddRyzhukAssistantRecovery(services);
        services.AddSingleton<SqliteAssistantStore>();
        // Persistent event history (TASK-005 step 4). Secret patterns are mandatory: a missing patterns file fails the
        // resolution instead of persisting unredacted events.
        // TASK-031: one retention configuration (retention.json); the stores read the effective values from it on every use.
        services.AddSingleton<RetentionSettingsStore>();
        services.AddSingleton<IRetentionSettingsProvider>(sp => sp.GetRequiredService<RetentionSettingsStore>());
        services.AddSingleton(sp => new EventLogStore(
            sp.GetRequiredService<AssistantDataPaths>().EventsDirectory,
            CodingTaskRedactor.Default,
            retention: sp.GetRequiredService<IRetentionSettingsProvider>()));
        services.AddSingleton<AssistantEventBus>();

        services.AddSingleton<ApprovalStore>();
        services.AddSingleton(sp => new ApprovalsService(
            sp.GetRequiredService<ApprovalStore>(),
            sp.GetRequiredService<AuditLedger>(),
            sp.GetRequiredService<AssistantEventBus>(),
            sp.GetRequiredService<TimeProvider>()));

        services.AddSingleton<ModelStore>();
        services.AddSingleton<ModelProviderClient>();
        services.AddSingleton<ModelRegistry>();

        services.AddSingleton<RunningProcessRegistry>();
        services.AddSingleton<ToolStore>();
        services.AddSingleton<LocalTools>();
        services.AddSingleton<McpServerStore>();
        services.AddSingleton<McpServerRegistry>();
        services.AddSingleton<ToolRegistry>();
        services.AddSingleton<ToolCallPreviewStore>();

        services.AddSingleton<AssistantService>();
        // PERMREAL1C: deferred, so MissionRunner and IsolatedCloneManager (built while AssistantService is) can take IPermissionCheck without a cycle.
        services.AddSingleton<Policy.IPermissionPolicy>(sp => new Policy.DeferredPermissionPolicy(() => sp.GetRequiredService<AssistantService>()));
        services.AddSingleton<Policy.IPermissionCheck, Policy.PermissionCheck>();

        // Coding-agent CLI discovery is read-only. Task execution remains fail-closed
        // until the approval-backed isolated worktree runner is implemented.
        services.AddSingleton<CodingAgentCliAdapter.ClaudeCodeAdapter>();
        services.AddSingleton<CodingAgentCliAdapter.OpenAiCodexAdapter>();
        services.AddSingleton<ICodingAgentProviderAdapter>(sp => sp.GetRequiredService<CodingAgentCliAdapter.ClaudeCodeAdapter>());
        services.AddSingleton<ICodingAgentProviderAdapter>(sp => sp.GetRequiredService<CodingAgentCliAdapter.OpenAiCodexAdapter>());
        services.AddSingleton<CodingAgentStatusService>();
        // Read-only self-inspection of the Assistant's own source tree (TASK-003b): no startup
        // work, no process; runs only when the owner-authenticated endpoint is called.
        services.TryAddSingleton(_ => RepositorySelfInspectionOptions.FromEnvironment());
        services.AddSingleton(sp => new RepositorySelfInspectionService(
            sp.GetRequiredService<SecretRedactor>(),
            sp.GetRequiredService<RepositorySelfInspectionOptions>()));
        // docs/ROADMAP.json reader for the owner roadmap view; reads the file only when the endpoint is called.
        services.TryAddSingleton<RoadmapReader>();
        // Agent activity from Claude Code transcripts (TASK-006): nothing runs at startup; the store opens its
        // database lazily and a scan starts only when the owner-authenticated endpoint asks for one.
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(sp => AgentActivityOptions.FromEnvironment(sp.GetRequiredService<AssistantDataPaths>()));
        services.AddSingleton(sp => new SqliteAgentActivityStore(
            sp.GetRequiredService<AgentActivityOptions>().DatabasePath,
            retention: sp.GetRequiredService<IRetentionSettingsProvider>()));
        services.AddSingleton<IAgentActivityStore>(sp => sp.GetRequiredService<SqliteAgentActivityStore>());
        services.AddSingleton<TranscriptActivityCollector>();
        services.AddSingleton<AgentActivityScanCoordinator>();

        // Independent local assistant capability plane. Concrete Windows adapters are
        // registered here, while every invocation remains subject to CapabilityGateway.
        services.AddSingleton<CapabilityScope>();
        services.AddSingleton<CapabilityEmergencyStop>();
        // Cancels running coding tasks on emergency stop (Changed event) and on assistant /stop.
        services.AddSingleton<CodingTaskCancellationRegistry>();
        services.AddSingleton<CapabilityRegistry>(sp =>
        {
            var registry = new CapabilityRegistry();
            var scope = sp.GetRequiredService<CapabilityScope>();
            foreach (var capability in WindowsCapabilityFactory.CreateDefaults(scope))
                registry.Register(capability);
            registry.Register(sp.GetRequiredService<InfrastructureReadCapability>());
            return registry;
        });
        services.AddSingleton<ICapabilityApprovalStore, FileCapabilityApprovalStore>();
        services.AddSingleton<ICapabilityPolicy, PersistentCapabilityPolicy>();
        services.AddSingleton<CapabilityGateway>();

        // Web research fetcher (TASK-045a): SSRF-safe download into quarantine. The research.web capability is born off
        // (needs an owner approval) and the fetcher checks it before any I/O; nothing here starts a request.
        services.TryAddSingleton(sp =>
            sp.GetService<IConfiguration>()?.GetSection(WebFetchOptions.SectionName).Get<WebFetchOptions>()
            ?? new WebFetchOptions());
        services.TryAddSingleton<IWebHostResolver, SystemWebHostResolver>();
        services.TryAddSingleton<ILocalAddressProvider, NetworkInterfaceLocalAddressProvider>();
        services.AddSingleton<SafeWebFetcher>();
        // The research runner (TASK-045b) sees the fetcher only through IWebFetcher, which is the same singleton.
        services.AddSingleton<IWebFetcher>(sp => sp.GetRequiredService<SafeWebFetcher>());
        services.TryAddSingleton(sp =>
        {
            var options = sp.GetService<IConfiguration>()?.GetSection(ResearchOptions.SectionName).Get<ResearchOptions>() ?? new ResearchOptions();
            options.Validate();
            return options;
        });
        // Search provider (TASK-045d): "none" by default (a run needs the owner's URLs); "searxng" selects the local SearxNG client.
        // An invalid Research:Search section throws here, so the host fails at startup.
        services.TryAddSingleton(sp =>
        {
            var options = sp.GetService<IConfiguration>()?.GetSection(SearchProviderOptions.SectionName).Get<SearchProviderOptions>() ?? new SearchProviderOptions();
            options.Validate();
            return options;
        });
        services.TryAddSingleton<ISearchProvider>(sp =>
        {
            var options = sp.GetRequiredService<SearchProviderOptions>();
            return options.IsSearxNg
                ? new SearxNgSearchProvider(options, sp.GetService<ILogger<SearxNgSearchProvider>>() ?? NullLogger<SearxNgSearchProvider>.Instance)
                : new NoSearchProvider();
        });
        services.TryAddSingleton<IContentExtractor, HtmlTextExtractor>();
        // The owner's research.web switch (TASK-045c): the only place that creates or revokes that approval.
        services.AddSingleton<ResearchWebSwitch>();
        // The owner's voice.microphone switch (TASK-024): push-to-talk capture is refused while it is off.
        services.AddSingleton<Voice.VoiceMicrophoneSwitch>();
        services.AddSingleton<ResearchStore>();
        services.AddSingleton<ResearchRunner>();
        services.AddHostedService<ResearchWorker>();

        // Self-assessment starts with bounded, read-only probes; it never invokes arbitrary tools.
        services.AddSingleton<ICapabilityBenchmark, CapabilityRegistryIntegrityBenchmark>();
        // Safety probes run on private in-memory/temp instances (fixed fake inputs); they never touch live state.
        services.AddSingleton<ICapabilityBenchmark, PolicyDenyDangerousBenchmark>();
        services.AddSingleton<ICapabilityBenchmark, SecretRedactionBenchmark>();
        services.AddSingleton<ICapabilityBenchmark, EventLogRoundtripBenchmark>();
        services.AddSingleton<ICapabilityBenchmark, EmergencyStopStateBenchmark>();
        services.AddSingleton<SelfAssessmentRunner>();

        // One read-only hardware probe shared by the inventory and the hardware profile (TASK-020).
        services.TryAddSingleton<IHardwareProbe>(_ => HardwareProbes.CreateDefault());
        // Read-only inventory; snapshots and diffs contain only bounded, non-secret observations.
        services.AddSingleton<IEnvironmentInventorySource, RuntimeEnvironmentInventorySource>();
        services.AddSingleton<EnvironmentInventoryService>();
        services.TryAddSingleton<IHardwareProfileHost, SystemHardwareProfileHost>();
        services.AddSingleton<HardwareProfileService>();

        // Owner-facing catalog of what the assistant observes (TASK-005 step 3). The seams only read state the services already
        // hold, so building the catalog never starts a scan, a probe or a process.
        services.AddSingleton<IInventoryObservationSource, InventoryObservationSource>();
        services.AddSingleton<ICodingAgentObservationSource, CodingAgentObservationSource>();
        services.AddSingleton<IEventLogObservationSource, EventLogObservationSource>();
        services.AddSingleton<IAgentActivityObservationSource, AgentActivityObservationSource>();
        services.AddSingleton<IBenchmarkObservationSource, BenchmarkObservationSource>();
        services.AddSingleton<ObservationCatalog>();

        // Infrastructure control plane adapters. Credentials remain external to source control.
        services.AddSingleton<InfrastructureCredentialStore>();
        services.AddSingleton<InfrastructurePreflight>();
        services.AddSingleton(_ => new HttpClient { Timeout = TimeSpan.FromSeconds(15) });
        services.AddSingleton<GitHubAdapter>();
        services.AddSingleton<CloudflareAdapter>();
        services.AddSingleton<HetznerSshAdapter>();
        services.AddSingleton<InfrastructureReadCapability>(sp => new InfrastructureReadCapability(
        [
            sp.GetRequiredService<GitHubAdapter>(),
            sp.GetRequiredService<CloudflareAdapter>(),
            sp.GetRequiredService<HetznerSshAdapter>()
        ]));

        services.AddSingleton<SnapshotStore>();
        services.AddSingleton<SnapshotService>();
        // The trust subsystem (TRUST9): the zone authorizer the gate takes as its optional parameter.
        services.AddTrust();
        services.AddSingleton<ControlPlaneGate>();
        services.AddSingleton<NodeService>();

        // T-015 (AS-3): client verso l'Adapter di Ryzhuk OS, replica dell'audit e grafo
        // Neural Core unificato — tutti singleton, stesso ciclo di vita del processo.
        services.AddSingleton<RyzhukOsPeerTokenStore>();
        services.AddSingleton<RyzhukOsReachabilityTracker>();
        // Explicit factory: the two-argument constructor builds its own HttpClient with
        // redirects disabled (TASK-019c, the peer token must never follow a 3xx) and no
        // client-wide timeout. Plain AddSingleton<T>() would pick the HttpClient overload
        // and inject the shared 15 s client above.
        services.AddSingleton(sp => new RyzhukOsAdapterClient(
            sp.GetRequiredService<RyzhukOsPeerTokenStore>(),
            sp.GetRequiredService<RyzhukOsReachabilityTracker>()));
        // T-041b (RFC-011 §3.2): copia locale di sola lettura dei profili dei modelli
        // locali di Ryzhuk OS - ModelRegistry la usa per risolvere Temperature/MaxTokens
        // dei modelli Ollama (vedi ModelRegistry.ResolveGenerationParametersAsync).
        services.AddSingleton<LocalModelProfileCache>();
        services.AddSingleton<AuditReplicaStore>();
        services.AddSingleton<AuditReplicationService>();
        // RFC-008 §5, requisito 3: la matrice permessi D8 verso l'agente
        // `ryzhuk-assistant` di Ryzhuk OS - all'avvio del collegamento e a ogni
        // modifica della matrice.
        services.AddSingleton<PermissionSyncService>();
        services.AddSingleton<GraphService>();

        // T-061 (RFC-020 §4): Command Broker e Worktree Manager - unico punto di
        // composizione (E-04) delle implementazioni concrete usate da MissionRunner.
        // CommandAllowlistProvider carica command-allowlist.json (E-14, "regole come
        // dati"); SecretRedactor.FromFile legge la copia locale dichiarata di
        // secret-patterns.json del sito (Broker/secret-patterns.json, copiata
        // nell'output di build).
        services.AddSingleton<CommandAllowlistProvider>();
        services.AddSingleton(_ => SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json")));
        // T-061d (ADR-113, chiude REVIEW-T061 B3): UNICO punto di composizione (E-04)
        // per la scelta dell'adapter IExecutionSandbox — sondato UNA VOLTA all'avvio
        // (DockerAvailability.IsAvailable, 'docker info'): DockerSandbox se il demone
        // e' raggiungibile, altrimenti DeniedSandbox (fail-closed, MAI un tentativo di
        // eseguire sull'host un comando che richiede il sandbox). Punto di estensione
        // E-16: un sandbox diverso (Windows Sandbox, AppContainer, VM) si aggiunge con
        // un nuovo adapter, cambiando SOLO questa riga.
        // T-061h requisito 1: utente del contenitore (mai root) calcolato UNA VOLTA
        // qui — uid:gid REALE dell'Assistant su Linux/macOS quando diverso da 0,
        // altrimenti (Assistant root, o Windows) l'uid/gid fisso non privilegiato
        // 1000:1000; in quest'ultimo caso RequiresHostChown segnala che la cartella
        // di ogni missione va preparata con 'chown -R' PRIMA di montarla (vedi
        // HostMissionFolderOwner, usato da IsolatedCloneManager e MissionQuarantine).
        services.AddSingleton(_ => ContainerUserResolver.Resolve());

        // T-061g requisito 1: DockerSandbox riceve SEMPRE l'etichetta dell'archivio
        // dati di QUESTO processo (DockerArchiveLabel.Compute su AssistantDataPaths,
        // gia' registrato sopra) — mai il ripiego DockerArchiveLabel.Unlabeled, che
        // resta solo per i test che non passano da questo punto di composizione.
        services.AddSingleton<IExecutionSandbox>(sp =>
            DockerAvailability.IsAvailable(out var reason)
                ? new DockerSandbox(
                    archiveLabel: DockerArchiveLabel.Compute(sp.GetRequiredService<AssistantDataPaths>().RootDirectory),
                    userPolicy: sp.GetRequiredService<ContainerUserPolicy>())
                : new DeniedSandbox(reason));
        services.AddSingleton<ICommandBroker, CommandBroker>();
        // T-061f (ADR-114): IsolatedCloneManager (clone isolato, mai piu' un
        // 'git worktree' del repository del proprietario) sostituisce
        // GitWorktreeManager nel punto di composizione DI — GitWorktreeManager resta
        // nel codice (E-25, sostituzione graduale) finche' T-061f non e' verificato.
        services.AddSingleton<IsolatedCloneManager>();
        services.AddSingleton<IWorktreeManager>(sp => sp.GetRequiredService<IsolatedCloneManager>());
        AddCodingTasks(services);
        // T-061f requisito 3 (ADR-114): unica uscita dal clone isolato di una missione
        // verso il repository del proprietario — bundle verificato importato in un
        // repository di quarantena bare (MAI il repository del proprietario). Invocata
        // da MissionRunner quando una missione arriva a awaiting_approval/completed.
        services.AddSingleton<Quarantine.IMissionQuarantine, Quarantine.MissionQuarantine>();

        // T-019b (RFC-008 §7 Missions, AS-7): checkpoint SQLite, motore di esecuzione
        // (executor/reviewer su Microsoft Agent Framework/models.chat) e livello applicativo.
        services.AddSingleton<MissionStore>();
        // T-019b3 requisito 1 (E-16 punto di estensione): IMissionQueue e' l'interfaccia,
        // SqliteMissionQueue l'unica implementazione oggi - un motore diverso (per esempio
        // la coda di Ryzhuk OS) si collega cambiando SOLO questa riga.
        services.AddSingleton<IMissionQueue, SqliteMissionQueue>();
        services.AddSingleton(_ => MissionQueueOptions.Resolve());
        services.AddSingleton<MissionCancellationRegistry>();
        // INCARICO MIS requisito 3 (E-16): contesto del repository nel prompt della
        // missione. Oggi la mappa deterministica; il Context Engine (RFC-024) la
        // sostituira' registrando qui un'altra IMissionContextProvider.
        services.AddSingleton<IMissionContextProvider>(sp => new RepositoryMapContextProvider(
            sp.GetRequiredService<SecretRedactor>(),
            sp.GetRequiredService<Policy.IPermissionCheck>(),
            RepositoryMapContextProvider.ResolveBudget(Environment.GetEnvironmentVariable(RepositoryMapContextProvider.BudgetEnvVar))));
        // TASK-044b1: level 4 limits. The caps live in the owner-controlled mission-limits.json (no default: absent = level 4
        // denied); the enforcer pauses a mission fail closed when a limit is hit, before the next step.
        services.AddSingleton<Autonomy.MissionLimitsStore>();
        services.AddSingleton<Autonomy.MissionLimitsAdmin>();
        services.AddSingleton<MissionLimitEnforcer>();
        // EXEC2b: the maximum of tool declarations per step (shipped default, owner-configurable).
        services.AddSingleton(sp => new ToolSelector(sp.GetService<IConfiguration>()?.GetSection(ToolSelectionSettings.SectionName).Get<ToolSelectionSettings>() ?? new ToolSelectionSettings()));
        services.AddSingleton<MissionRunner>();
        services.AddSingleton<MissionService>();
        // BackgroundService: consuma IMissionQueue fuori dalla richiesta HTTP (requisito 2,
        // POST /missions risponde subito). Avviato da WebApplication.RunAsync insieme agli
        // altri IHostedService.
        services.AddHostedService<MissionQueueWorker>();
        // Requisito 1: IChatClient (Microsoft.Extensions.AI) proprio, verso
        // POST /models/chat - disponibile per la composizione su Microsoft Agent
        // Framework (Microsoft.Agents.AI.ChatClientAgent); il motore missioni
        // (MissionRunner) chiama oggi RyzhukOsAdapterClient.ChatAsync direttamente
        // con i DTO del contratto (vedi resoconto T-019b per il seguito).
        services.AddSingleton<RyzhukOsChatClient>();
        return services;
    }

    /// <summary>
    /// TASK-003c: owner-approved Claude Code tasks in an isolated clone. The service registers its approval handlers in its
    /// constructor, so it is built eagerly through the hosted worker that depends on it. The gate reads the live assistant
    /// status lazily (the status needs services registered elsewhere). The runner gets the dedicated coding-task redactor,
    /// not the general one, and the process executor is the Job-Object-capable safe one.
    /// </summary>
    private static void AddCodingTasks(IServiceCollection services)
    {
        // TASK-016: structured failures of coding tasks, searchable before a retry. Declared retention: FailureMemoryOptions
        // (180 days, 10 000 rows), applied on every write. Secret patterns are mandatory, like the event log.
        services.AddSingleton(sp => new FailureMemoryStore(
            sp.GetRequiredService<AssistantDataPaths>(),
            CodingTaskRedactor.Default,
            retention: sp.GetRequiredService<IRetentionSettingsProvider>()));
        services.AddSingleton<IFailureMemoryStore>(sp => sp.GetRequiredService<FailureMemoryStore>());
        services.AddSingleton<SqliteCodingTaskStore>();
        services.AddSingleton<ICodingTaskStore>(sp => sp.GetRequiredService<SqliteCodingTaskStore>());
        services.AddSingleton<CodingTaskPaths>();
        services.AddSingleton(_ => new CodingTaskRuntimeOptions { Executable = ClaudeCodeExecutableOptions.FromEnvironment() });
        services.AddSingleton(sp => new CodingTaskQueue(sp.GetRequiredService<CodingTaskRuntimeOptions>().MaxOpenTasks));
        services.AddSingleton<ICodingTaskGate>(sp => new CodingTaskGate(
            sp.GetRequiredService<CapabilityEmergencyStop>(),
            () => sp.GetRequiredService<AssistantService>().GetStatus()));
        services.AddSingleton<ICodingTaskSourceRepositoryResolver>(sp => new SelfRepositoryResolver(
            sp.GetRequiredService<RepositorySelfInspectionOptions>(),
            sp.GetRequiredService<CommandAllowlistProvider>()));
        services.AddSingleton<CodingTaskNotifier>();
        services.TryAddSingleton<ICodingAgentProcessExecutor, SafeCodingAgentProcessExecutor>();
        services.AddSingleton<CodingTaskService>();
        // TASK-029: dataset export (owner-decided tasks only), redacted with the published secret patterns.
        services.AddSingleton(sp => new CodingTaskDatasetExporter(
            sp.GetRequiredService<ICodingTaskStore>(),
            sp.GetRequiredService<ApprovalsService>(),
            sp.GetRequiredService<CodingTaskPaths>(),
            sp.GetRequiredService<AuditLedger>(),
            sp.GetRequiredService<SecretRedactor>().RedactChunked));
        // TASK-009: required checks run through the Command Broker (container sandbox only), with the coding-task redactor.
        services.AddSingleton(sp => new CodingTaskCheckRunner(
            sp.GetRequiredService<ICommandBroker>(),
            sp.GetRequiredService<CommandAllowlistProvider>(),
            sp.GetRequiredService<CodingTaskPaths>(),
            CodingTaskRedactor.Default));
        services.AddSingleton(sp => new CodingTaskRunner(
            sp.GetRequiredService<ICodingTaskStore>(),
            sp.GetRequiredService<CodingTaskPaths>(),
            sp.GetRequiredService<AssistantDataPaths>(),
            sp.GetRequiredService<ApprovalStore>(),
            sp.GetRequiredService<CodingTaskCancellationRegistry>(),
            sp.GetRequiredService<ICodingTaskGate>(),
            sp.GetRequiredService<ICodingTaskSourceRepositoryResolver>(),
            sp.GetRequiredService<IsolatedCloneManager>(),
            sp.GetRequiredService<ICodingAgentProcessExecutor>(),
            CodingTaskRedactor.Default,
            sp.GetRequiredService<CodingTaskNotifier>(),
            sp.GetRequiredService<CodingTaskRuntimeOptions>(),
            sp.GetRequiredService<CodingTaskCheckRunner>()));
        services.AddSingleton<ICodingTaskRunner>(sp => sp.GetRequiredService<CodingTaskRunner>());
        services.AddHostedService<CodingTaskWorker>();
        AddSelfImprovement(services);
    }

    /// <summary>
    /// TASK-017: experiments on the assistant's own repository, measured before and after in sandboxed clones through the same
    /// required-check runner as coding tasks. Nothing is promoted by them. The service is also a hosted service: at start it marks
    /// the measurements a restart cut off.
    /// </summary>
    private static void AddSelfImprovement(IServiceCollection services)
    {
        services.AddSingleton<IExperimentStore>(sp => new SqliteExperimentStore(sp.GetRequiredService<AssistantDataPaths>()));
        services.AddSingleton(_ => SelfImprovementOptions.FromEnvironment());
        services.AddSingleton<IExperimentCloneFactory>(sp => new IsolatedExperimentCloneFactory(
            sp.GetRequiredService<IsolatedCloneManager>(),
            sp.GetRequiredService<CodingTaskPaths>()));
        services.AddSingleton<IExperimentMeasurer>(sp => new CodingTaskExperimentMeasurer(
            sp.GetRequiredService<ICodingTaskStore>(),
            sp.GetRequiredService<IExperimentCloneFactory>(),
            sp.GetRequiredService<CodingTaskCheckRunner>(),
            sp.GetRequiredService<ICodingTaskGate>(),
            sp.GetRequiredService<SelfImprovementOptions>(),
            sp.GetRequiredService<IExperimentHarnessDiff>()));
        services.AddSingleton<IExperimentHarnessDiff>(sp => new GitExperimentHarnessDiff(sp.GetRequiredService<AssistantDataPaths>().RootDirectory));
        services.AddSingleton<ExperimentNotifier>();
        services.AddSingleton<ExperimentService>();
        services.AddHostedService(sp => sp.GetRequiredService<ExperimentService>());
        AddModelProposals(services);
        AddObservability(services);
        AddCallCache(services);
        AddRetention(services);
        AddBudget(services);
        AddGoals(services);
        AddOpportunities(services);
        AddOwnerRules(services);
        AddOwnerRequests(services);
        AddOpportunityExperiments(services);
        AddCommercial(services);
        // TASK-044a: the read-only autonomy history (reads the audit ledger; changes nothing).
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Autonomy.AutonomyHistoryService>();
        // FEATS2-B: the read-only decision-fatigue signal over the same ledger (counts only, never a block).
        services.TryAddSingleton(sp => new Ryzhuk.Assistant.Core.Autonomy.DecisionFatigueService(sp.GetRequiredService<AuditLedger>(), sp.GetRequiredService<TimeProvider>()));
        // Broker/UIA plan S1: the in-memory summary of finished plans and the undo of one step.
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Autonomy.PlanSummary>();
    }

    /// <summary>The production lookup for a mission-linked activity: a mission counts as concluded only when it is stored with status Completed.</summary>
    public static Func<string, Evals.CompletionEvidence?> MissionEvidenceFrom(MissionStore missions) =>
        missionId => missions.Get(missionId) is { } mission
            ? new Evals.CompletionEvidence(Evals.CompletionVerifier.MissionCompleted, mission.Status == MissionStatus.Completed, mission.Id)
            : null;

    /// <summary>TASK-041a: goals, sub-goals and activities. Records and computes only; no dependency that could start a mission.</summary>
    private static void AddGoals(IServiceCollection services)
    {
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Goals.GoalStore>();
        // QA1c: an activity linked to a mission closes only when that mission is stored as Completed (read-only lookup, starts nothing).
        services.TryAddSingleton(sp => new Ryzhuk.Assistant.Core.Goals.GoalService(
            sp.GetRequiredService<Ryzhuk.Assistant.Core.Goals.GoalStore>(),
            sp.GetRequiredService<AuditLedger>(),
            sp.GetRequiredService<TimeProvider>())
        {
            MissionEvidence = MissionEvidenceFrom(sp.GetRequiredService<MissionStore>()),
        });
    }

    /// <summary>
    /// TASK-045e: the opportunity register. The legality floor is registered as a rule check, so every service built from the container
    /// refuses illegal or deceptive business types; the service records and scores only and has no dependency that could start a mission.
    /// </summary>
    private static void AddOpportunities(IServiceCollection services)
    {
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Opportunities.OpportunityStore>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<Ryzhuk.Assistant.Core.Opportunities.IOpportunityRuleCheck, Ryzhuk.Assistant.Core.Opportunities.OpportunityLegalityFloor>());
        services.TryAddSingleton(sp => new Ryzhuk.Assistant.Core.Opportunities.CandidateCardConfigSource(sp.GetRequiredService<AssistantDataPaths>()));
        services.TryAddSingleton(sp => new Ryzhuk.Assistant.Core.Opportunities.CandidateProfileSource(sp.GetRequiredService<AssistantDataPaths>()));
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Opportunities.OpportunityService>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Opportunities.OpportunityScoutService>();
        // OPPLLM1: on-request LLM analysis (born off). Registered but never resolved by a worker or scheduler.
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Opportunities.IOpportunityAnalysisModel>(sp => new Ryzhuk.Assistant.Core.Opportunities.ExecutionServiceAnalysisModel(sp.GetRequiredService<Executors.ExecutionService>()));
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Opportunities.OpportunityAnalysisService>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Opportunities.OpportunityAnalysisSwitch>();
        // The morning summary reads the register: the top open opportunities and how many are new (TASK-045e).
        services.AddSingleton<Summary.IOpportunitySource, Summary.RegisterOpportunitySource>();
        // FEATP1A: the action cards of the morning summary (fixed rules over goals, approvals, missions and budget; read-only).
        // FEATP1B: the owner feedback per card type (type, value, time only) that orders and filters those cards.
        services.TryAddSingleton<Summary.CardFeedbackStore>();
        services.AddSingleton<Summary.IActionCardSource, Summary.StoreActionCardSource>();
    }

    /// <summary>TASK-047a1: the owner rules register, its service (proposals only for the assistant) and the evaluator the policy and the experiment gate consult.</summary>
    private static void AddOwnerRules(IServiceCollection services)
    {
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OwnerRules.OwnerRuleStore>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OwnerRules.OwnerRuleService>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OwnerRules.OwnerRuleEvaluator>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Policy.IOwnerRuleSource, Ryzhuk.Assistant.Core.OwnerRules.OwnerRulePolicySource>();
    }

    /// <summary>TASK-047a2: owner requests. The service can only pause/resume a mission and write a decision to the working memory; it has no dependency that spends or contacts anyone.</summary>
    private static void AddOwnerRequests(IServiceCollection services)
    {
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Memory.MemoryStore>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OwnerRequests.OwnerRequestStore>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OwnerRequests.IMissionPauser, Ryzhuk.Assistant.Core.OwnerRequests.MissionServicePauser>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OwnerRequests.IRequestMemorySink, Ryzhuk.Assistant.Core.OwnerRequests.MemoryStoreRequestSink>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OwnerRequests.OwnerRequestService>();
        // STAB7 L1: a graceful stop waits for the background mission resumes of resolved tickets.
        services.AddHostedService<Ryzhuk.Assistant.Core.OwnerRequests.OwnerRequestResumeDrain>();
    }

    /// <summary>TASK-047a3: opportunity experiments. No dependency here spends or contacts anyone: the service only records, gates (owner rules, per-action approvals) and decides.</summary>
    private static void AddOpportunityExperiments(IServiceCollection services)
    {
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Memory.MemoryStore>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OpportunityExperiments.OpportunityExperimentStore>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OpportunityExperiments.IExperimentModeSource, Ryzhuk.Assistant.Core.OpportunityExperiments.AssistantExperimentModeSource>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OpportunityExperiments.IExperimentGoals, Ryzhuk.Assistant.Core.OpportunityExperiments.GoalStoreExperimentGoals>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OpportunityExperiments.IExperimentOpportunities, Ryzhuk.Assistant.Core.OpportunityExperiments.OpportunityServiceExperimentOpportunities>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OpportunityExperiments.IExperimentLessonSink, Ryzhuk.Assistant.Core.OpportunityExperiments.StoreExperimentLessonSink>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OpportunityExperiments.OpportunityExperimentService>();
        // TASK-047a4: durable run state, the runner (idempotency keys, timeouts, loop detector) and its supervisor. The executor is the existing ExecutionService.
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OpportunityExperiments.ExperimentRunStore>();
        // A core-only composition has no ExecutionService (the host adds the executors): then every step is refused before anything runs.
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OpportunityExperiments.IExperimentStepExecutor>(sp =>
            sp.GetService<Ryzhuk.Assistant.Core.Executors.ExecutionService>() is { } executions
                ? new Ryzhuk.Assistant.Core.OpportunityExperiments.ExecutionServiceStepExecutor(executions)
                : new Ryzhuk.Assistant.Core.OpportunityExperiments.UnavailableStepExecutor());
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OpportunityExperiments.IExperimentNotifier, Ryzhuk.Assistant.Core.OpportunityExperiments.OwnerRequestExperimentNotifier>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OpportunityExperiments.IExperimentCaps, Ryzhuk.Assistant.Core.OpportunityExperiments.MissionCapsExperimentCaps>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.OpportunityExperiments.ExperimentRunner>();
        services.AddHostedService<Ryzhuk.Assistant.Core.OpportunityExperiments.ExperimentSupervisor>();
    }

    /// <summary>TASK-047b: the commercial cycle (offers, prospects, outreach drafts). Nothing registered here can send a message: the service only records and gates on the experiment action.</summary>
    private static void AddCommercial(IServiceCollection services)
    {
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Commercial.CommercialStore>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Commercial.CommercialService>();
        // TASK-047b2: drafts are written by an external executor; a core-only composition has no ExecutionService and every proposal is refused before anything runs.
        services.TryAddSingleton(sp => new Ryzhuk.Assistant.Core.Commercial.CommercialDrafter(
            sp.GetService<Ryzhuk.Assistant.Core.Executors.ExecutionService>(), sp.GetRequiredService<Ryzhuk.Assistant.Core.Commercial.CommercialService>(),
            sp.GetRequiredService<Ryzhuk.Assistant.Core.Commercial.CommercialStore>(), sp.GetRequiredService<AuditLedger>(), sp.GetRequiredService<TimeProvider>()));
    }

    /// <summary>OBS1c: the call cache; off unless the owner sets <c>RYZHUK_ASSISTANT_CACHE_TTL_MINUTES</c>.</summary>
    private static void AddCallCache(IServiceCollection services)
    {
        services.TryAddSingleton(_ => Ryzhuk.Assistant.Core.Cache.CacheOptions.FromEnvironment());
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Cache.CallCache>();
    }

    /// <summary>OBS1a: the span store and, when tracing is on, the exporter that fills it.</summary>
    private static void AddObservability(IServiceCollection services)
    {
        services.TryAddSingleton(_ => Ryzhuk.Assistant.Core.Observability.TracingOptions.FromEnvironment());
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Observability.SpanStore>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Observability.DriftSentinel>();
        services.AddHostedService<Ryzhuk.Assistant.Core.Observability.TracingHostedService>();
    }

    /// <summary>TASK-042a: the budget store and service. The service has no dependency that could pay anything: it records and decides.</summary>
    private static void AddBudget(IServiceCollection services)
    {
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Budget.BudgetStore>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Budget.UsageGuard>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Budget.BudgetService>();
    }

    /// <summary>
    /// TASK-031: the retention centre and the hosted service that applies the configuration at start and every 6 hours. The
    /// emergency check fails closed: an engaged stop, or a status that cannot be read, counts as emergency.
    /// </summary>
    private static void AddRetention(IServiceCollection services)
    {
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Memory.MemoryStore>(); // session summaries are a retention category (TASK-043a)
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Orchestration.AgentMessageStore>(); // agent messages are a retention category (TASK-046a)
        services.AddSingleton(sp =>
        {
            var stop = sp.GetRequiredService<CapabilityEmergencyStop>();
            var assistant = sp.GetRequiredService<AssistantService>();
            return new RetentionCenter(
                sp.GetRequiredService<RetentionSettingsStore>(),
                sp.GetRequiredService<EventLogStore>(),
                sp.GetRequiredService<SqliteAgentActivityStore>(),
                sp.GetRequiredService<FailureMemoryStore>(),
                sp.GetRequiredService<SqliteCodingTaskStore>(),
                sp.GetRequiredService<Ryzhuk.Assistant.Core.Memory.MemoryStore>(),
                sp.GetRequiredService<CodingTaskPaths>(),
                sp.GetRequiredService<AuditLedger>(),
                sp.GetRequiredService<AssistantEventBus>(),
                () =>
                {
                    try
                    {
                        return stop.IsActive || assistant.GetStatus().AutonomyMode == AutonomyMode.EmergencyStop;
                    }
                    catch (Exception)
                    {
                        return true;
                    }
                },
                sp.GetRequiredService<AgentActivityOptions>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<ApprovalsService>(),
                sp.GetRequiredService<Ryzhuk.Assistant.Core.Observability.SpanStore>(),
                sp.GetRequiredService<Ryzhuk.Assistant.Core.Cache.CallCache>(),
                sp.GetRequiredService<Ryzhuk.Assistant.Core.Orchestration.AgentMessageStore>(),
                sp.GetRequiredService<ResearchStore>(),
                sp.GetRequiredService<Ryzhuk.Assistant.Core.Commercial.CommercialStore>());
        });
        services.AddHostedService(sp => new RetentionService(sp.GetRequiredService<RetentionCenter>(), sp.GetRequiredService<TimeProvider>()));

        // TASK033FIXA: automatic update; UpdateService is built per round from update.json (LocalFolderUpdateSource + UpdateHashList.Load).
        services.AddSingleton<Ryzhuk.Assistant.Core.Install.UpdateSettingsStore>();
        services.TryAddSingleton<Ryzhuk.Assistant.Core.Install.IUpdateApplier, Ryzhuk.Assistant.Core.Install.NotInstalledUpdateApplier>();
        services.AddSingleton(sp => new Ryzhuk.Assistant.Core.Install.UpdateCheckWorker(
            sp.GetRequiredService<Ryzhuk.Assistant.Core.Install.UpdateSettingsStore>(),
            sp.GetRequiredService<AssistantDataPaths>(),
            sp.GetRequiredService<AuditLedger>(),
            sp.GetRequiredService<CapabilityEmergencyStop>(),
            () => sp.GetRequiredService<AssistantService>().GetStatus(),
            sp.GetRequiredService<AssistantEventBus>(),
            sp.GetRequiredService<Ryzhuk.Assistant.Core.Install.IUpdateApplier>(),
            sp.GetRequiredService<TimeProvider>()));
        services.AddHostedService(sp => sp.GetRequiredService<Ryzhuk.Assistant.Core.Install.UpdateCheckWorker>());
    }

    /// <summary>
    /// TASK-021: per-role local model parameter proposals from the hardware profile. Hosted only so the approval handlers exist at
    /// start; nothing is ever applied automatically (see <see cref="ModelProposalService"/>).
    /// </summary>
    private static void AddModelProposals(IServiceCollection services)
    {
        services.AddSingleton<IModelProfileGateway, RyzhukOsModelProfileGateway>();
        services.AddSingleton<ModelProposalService>();
        services.AddHostedService(sp => sp.GetRequiredService<ModelProposalService>());
    }
}
