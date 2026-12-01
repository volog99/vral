using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.CodingAgents;

namespace Ryzhuk.Assistant.Core.Observations;

/// <summary>
/// The owner-facing list of everything the assistant observes (NEXT.md TASK-005 step 3). Status and timestamps are derived from
/// the injected seams on every call and are never cached or invented:
/// <list type="bullet">
/// <item>an on-demand source that never ran (nothing recorded yet) is <c>not_active</c> with a null timestamp;</item>
/// <item>a seam that throws makes only its own entries <c>unknown</c> with a reason, so the catalog never fails;</item>
/// <item>sources without any implementation (desktop, browser, audio, video, screen, inter-agent traffic) are fixed to
/// <c>not_connected</c>/<c>not_active</c> and require explicit consent.</item>
/// </list>
/// Building the catalog runs no scan, probe or process.
/// </summary>
public sealed class ObservationCatalog(
    IInventoryObservationSource inventory,
    ICodingAgentObservationSource codingAgents,
    IEventLogObservationSource eventLog,
    IAgentActivityObservationSource agentActivity,
    IBenchmarkObservationSource benchmarks,
    TimeProvider? clock = null)
{
    private const string NeverRun = "mai_eseguito";
    private const string SeamFailed = "lettura_non_riuscita";
    private const string NoModule = "nessun_modulo_implementato";

    private static readonly Definition RuntimeDef = new(
        "system.runtime", "Sistema operativo, runtime e processori",
        "Legge nome e versione del sistema, la piattaforma .NET e il numero di processori logici.",
        ObservationCategory.System, "RuntimeInformation, Environment, GC",
        "Copre solo ciò che il runtime dichiara; non misura carico, temperatura o processi in esecuzione.",
        ObservationAuthorization.OwnerToken);

    private static readonly Definition StorageDef = new(
        "system.storage", "Unità disco",
        "Legge capacità totale e spazio libero delle unità pronte.",
        ObservationCategory.System, "DriveInfo",
        "Copre solo le unità pronte; non elenca file o cartelle.",
        ObservationAuthorization.OwnerToken);

    private static readonly Definition ToolsDef = new(
        "system.tools", "Presenza di strumenti noti",
        "Controlla se alcuni programmi (dotnet, git, claude, codex, ollama) sono presenti nel PATH, senza avviarli.",
        ObservationCategory.System, "Ricerca eseguibili nel PATH",
        "Non verifica versione, account o funzionamento dei programmi.",
        ObservationAuthorization.OwnerToken);

    private static readonly Definition BenchmarksDef = new(
        "self_assessment.benchmarks", "Controlli di autovalutazione",
        "Esegue controlli di sicurezza limitati e di sola lettura e ne registra l'esito.",
        ObservationCategory.System, "SelfAssessmentRunner",
        "Si attiva solo su richiesta; un esito si riferisce all'ultima esecuzione in questo servizio, non allo stato attuale.",
        ObservationAuthorization.OwnerToken);

    private static readonly Definition MemoryDef = new(
        "hardware.memory", "RAM fisica",
        "Legge la quantità di memoria RAM installata nel PC.",
        ObservationCategory.Hardware, "GlobalMemoryStatusEx",
        "Solo la quantità installata, non l'uso corrente; disponibile solo su Windows.",
        ObservationAuthorization.OwnerToken);

    private static readonly Definition GpuDef = new(
        "hardware.gpu", "Schede grafiche e driver",
        "Legge modello e versione del driver delle schede grafiche.",
        ObservationCategory.Hardware, "Registry display class",
        "Solo modelli e versioni dei driver, non carico o memoria video; disponibile solo su Windows.",
        ObservationAuthorization.OwnerToken);

    private static readonly Definition CodingCliDef = new(
        "agents.coding_cli", "Programmi di coding AI (Claude Code, Codex)",
        "Controlla se i programmi da riga di comando degli agenti AI sono installati e pronti all'uso.",
        ObservationCategory.Agents, "Controllo locale delle CLI supportate",
        "Rileva presenza, versione e stato di accesso; non invia richieste né verifica che un compito possa riuscire.",
        ObservationAuthorization.OwnerToken);

    private static readonly Definition ActivityDef = new(
        "agents.activity", "Attività degli agenti (trascrizioni Claude Code)",
        "Riassume esecuzioni, token e costi stimati letti dalle trascrizioni locali di Claude Code.",
        ObservationCategory.Agents, "Trascrizioni di Claude Code",
        "Solo Claude Code, solo dopo una scansione richiesta dal proprietario; non conserva il testo dei messaggi.",
        ObservationAuthorization.OwnerToken);

    private static readonly Definition EventLogDef = new(
        "events.log", "Registro eventi dell'assistente",
        "Salva su disco gli eventi che l'assistente stesso emette, per consultarli anche dopo un riavvio.",
        ObservationCategory.Events, "EventLogStore",
        "Solo eventi dell'assistente, conservati 30 giorni (fino a 200 MB); non include il traffico fra agenti.",
        ObservationAuthorization.OwnerToken);

    private static readonly Definition InterAgentDef = new(
        "events.inter_agent", "Messaggi tra agenti",
        "Mostrerebbe i messaggi scambiati tra gli agenti AI.",
        ObservationCategory.Events, "Nessuna (da implementare)",
        "Non copre i messaggi scambiati dalle CLI degli agenti: nessuna raccolta è collegata.",
        ObservationAuthorization.ExplicitConsentRequired);

    private static readonly Definition DesktopDef = new(
        "desktop.windows", "File, finestre e applicazioni aperte",
        "Mostrerebbe quali finestre e applicazioni sono aperte sul PC.",
        ObservationCategory.Desktop, "Nessuna (da implementare)",
        "Non osserva finestre né applicazioni; i file vengono letti solo su richiesta tramite il gateway delle capacità.",
        ObservationAuthorization.ExplicitConsentRequired);

    private static readonly Definition BrowserDef = new(
        "browser.pages", "Browser e pagine consultate",
        "Mostrerebbe le pagine web consultate dal proprietario.",
        ObservationCategory.Browser, "Nessuna (da implementare)",
        "Non osserva alcun browser: serve un connettore dedicato con controlli di privacy.",
        ObservationAuthorization.ExplicitConsentRequired);

    private static readonly Definition MicrophoneDef = new(
        "audio.microphone", "Microfono e audio",
        "Ascolterebbe il microfono del PC.",
        ObservationCategory.Audio, "Nessuna (da implementare)",
        "Non ascolta il microfono: servirebbero acquisizione esplicita, indicatore sempre visibile e autorizzazione.",
        ObservationAuthorization.ExplicitConsentRequired);

    private static readonly Definition WebcamDef = new(
        "video.webcam", "Webcam e immagini",
        "Vedrebbe le immagini della webcam.",
        ObservationCategory.Video, "Nessuna (da implementare)",
        "Non usa la webcam: servirebbero acquisizione esplicita e indicatore sempre visibile.",
        ObservationAuthorization.ExplicitConsentRequired);

    private static readonly Definition ScreenDef = new(
        "screen.ocr", "Schermo e OCR",
        "Leggerebbe il contenuto dello schermo.",
        ObservationCategory.Screen, "Nessuna (da implementare)",
        "Non cattura lo schermo né legge testo: servirebbero cattura autorizzata, area selezionata e indicatori di registrazione.",
        ObservationAuthorization.ExplicitConsentRequired);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public ObservationReport Build()
    {
        var sources = new List<ObservationSource>();
        sources.AddRange(Guard([RuntimeDef, StorageDef, ToolsDef, MemoryDef, GpuDef], BuildInventoryEntries));
        sources.AddRange(Guard([CodingCliDef], () => [BuildCodingCli()]));
        sources.AddRange(Guard([ActivityDef], () => [BuildActivity()]));
        sources.AddRange(Guard([EventLogDef], () => [BuildEventLog()]));
        sources.AddRange(Guard([BenchmarksDef], () => [BuildBenchmarks()]));
        sources.AddRange(
        [
            InterAgentDef.Make(ObservationStatus.NotConnected, null, NoModule),
            DesktopDef.Make(ObservationStatus.NotConnected, null, NoModule),
            BrowserDef.Make(ObservationStatus.NotConnected, null, NoModule),
            MicrophoneDef.Make(ObservationStatus.NotActive, null, NoModule),
            WebcamDef.Make(ObservationStatus.NotActive, null, NoModule),
            ScreenDef.Make(ObservationStatus.NotActive, null, NoModule)
        ]);

        var ordered = sources
            .OrderBy(static s => s.Category)
            .ThenBy(static s => s.NameIt, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static s => s.Id, StringComparer.Ordinal)
            .ToArray();
        return new ObservationReport(_clock.GetUtcNow(), ordered);
    }

    /// <summary>Runs one group of entries; any failure turns exactly that group's entries into <c>unknown</c>.</summary>
    private static IReadOnlyList<ObservationSource> Guard(Definition[] definitions, Func<IReadOnlyList<ObservationSource>> build)
    {
        try
        {
            return build();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The exception text is dropped on purpose: it can carry paths or other user data.
            return definitions.Select(static d => d.Make(ObservationStatus.Unknown, null, SeamFailed, SeamFailed)).ToArray();
        }
    }

    private IReadOnlyList<ObservationSource> BuildInventoryEntries()
    {
        var snapshot = inventory.GetLastSnapshot();
        return
        [
            FromInventory(RuntimeDef, snapshot, static k => k.StartsWith("os.", StringComparison.Ordinal)
                || k.StartsWith("runtime.", StringComparison.Ordinal) || k.StartsWith("cpu.", StringComparison.Ordinal)),
            FromInventory(StorageDef, snapshot, static k => k.StartsWith("storage.", StringComparison.Ordinal)),
            FromInventory(ToolsDef, snapshot, static k => k.StartsWith("tool.", StringComparison.Ordinal)),
            FromInventory(MemoryDef, snapshot, static k => k == "hardware.physical_memory_bytes"),
            FromInventory(GpuDef, snapshot, static k => k is "hardware.gpu_models" or "hardware.driver_versions")
        ];
    }

    private static ObservationSource FromInventory(Definition definition, EnvironmentInventorySnapshot? snapshot, Func<string, bool> selects)
    {
        if (snapshot is null)
            return definition.Make(ObservationStatus.NotActive, null, "nessuna_scansione_dell_ambiente", NeverRun);

        var values = snapshot.Values.Where(v => selects(v.Key)).ToArray();
        var observed = values.Count(static v => v.State == InventoryValueState.Observed);
        var evidence = $"voci_rilevate={observed}/{values.Length}";
        if (values.Length > 0 && observed == values.Length)
            return definition.Make(ObservationStatus.Active, snapshot.CollectedAtUtc, evidence);
        if (observed > 0)
            return definition.Make(ObservationStatus.Partial, snapshot.CollectedAtUtc, evidence, UnknownReasons(values));

        // Nothing was read: the time of the scan is not a time at which this source was observed.
        return definition.Make(ObservationStatus.Unknown, null, evidence, values.Length == 0 ? "voce_assente_dalla_scansione" : UnknownReasons(values));
    }

    // For an Unknown inventory value the Source field carries the probe's short snake_case reason code.
    private static string UnknownReasons(IEnumerable<EnvironmentInventoryValue> values) =>
        string.Join(", ", values
            .Where(static v => v.State == InventoryValueState.Unknown)
            .Select(static v => v.Source)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal));

    private ObservationSource BuildCodingCli()
    {
        var probe = codingAgents.GetLastProbe();
        if (probe is null)
            return CodingCliDef.Make(ObservationStatus.NotActive, null, "nessun_controllo_eseguito", NeverRun);

        var statuses = probe.Statuses;
        var evidence = statuses.Count == 0
            ? "nessun_programma_supportato"
            : string.Join("; ", statuses.Select(static s => $"{s.Provider}={s.Availability}"));
        var available = statuses.Count(static s => s.Availability == CodingAgentAvailability.Available);

        if (statuses.Count > 0 && available == statuses.Count)
            return CodingCliDef.Make(ObservationStatus.Active, probe.CheckedAt, evidence);
        if (available > 0)
            return CodingCliDef.Make(ObservationStatus.Partial, probe.CheckedAt, evidence, "alcuni_programmi_non_pronti");
        if (statuses.Count > 0 && statuses.All(static s => s.Availability == CodingAgentAvailability.Error))
            return CodingCliDef.Make(ObservationStatus.Degraded, null, evidence, "controllo_non_riuscito");
        return CodingCliDef.Make(ObservationStatus.NotConnected, probe.CheckedAt, evidence, "nessun_programma_pronto");
    }

    private ObservationSource BuildActivity()
    {
        var scan = agentActivity.GetLastScan();
        if (scan is null)
            return ActivityDef.Make(ObservationStatus.NotActive, null, "nessuna_scansione_registrata", NeverRun);

        var evidence = $"stato={scan.State.ToString().ToLowerInvariant()}; file_letti={scan.FilesScanned}; file_saltati={scan.FilesSkipped}";
        return scan.State switch
        {
            ScanState.Completed => ActivityDef.Make(ObservationStatus.Active, scan.FinishedAt, evidence),
            ScanState.Partial => ActivityDef.Make(ObservationStatus.Partial, scan.FinishedAt, evidence, "scansione_parziale"),
            ScanState.Running => ActivityDef.Make(ObservationStatus.Partial, null, evidence, "scansione_in_corso"),
            ScanState.Failed => ActivityDef.Make(ObservationStatus.Degraded, null, evidence, "ultima_scansione_fallita"),
            _ => ActivityDef.Make(ObservationStatus.NotActive, null, evidence, NeverRun)
        };
    }

    private ObservationSource BuildEventLog()
    {
        var state = eventLog.Read();
        var evidence = $"eventi_non_salvati={state.DroppedCount}; ultimo_evento={(state.NewestEventAt is null ? "nessuno" : "noto")}";
        if (state.IsDegraded)
            return EventLogDef.Make(ObservationStatus.Degraded, state.NewestEventAt, evidence, "registro_eventi_degradato");
        // Writing works but nothing was published yet: active, with no invented time.
        return EventLogDef.Make(ObservationStatus.Active, state.NewestEventAt, evidence, state.NewestEventAt is null ? "nessun_evento_ancora" : null);
    }

    private ObservationSource BuildBenchmarks()
    {
        var run = benchmarks.GetLastRun();
        if (run is null)
            return BenchmarksDef.Make(ObservationStatus.NotActive, null, "nessun_controllo_eseguito", NeverRun);

        var evidence = $"superati={run.PassCount}/{run.TotalCount}; esito={run.OverallStatus}";
        // The run happened, but a run that did not fully pass is not reported as a healthy source.
        return run.OverallStatus switch
        {
            BenchmarkStatus.Pass => BenchmarksDef.Make(ObservationStatus.Active, run.CompletedAt, evidence),
            BenchmarkStatus.Fail => BenchmarksDef.Make(ObservationStatus.Degraded, run.CompletedAt, evidence, OutcomeCode(run.OverallStatus)),
            _ => BenchmarksDef.Make(ObservationStatus.Partial, run.CompletedAt, evidence, OutcomeCode(run.OverallStatus))
        };
    }

    private static string OutcomeCode(BenchmarkStatus status) => status switch
    {
        BenchmarkStatus.Pass => "esito_superato",
        BenchmarkStatus.Fail => "esito_fallito",
        BenchmarkStatus.Blocked => "esito_bloccato",
        BenchmarkStatus.NotTested => "esito_non_testato",
        BenchmarkStatus.Inconclusive => "esito_non_conclusivo",
        BenchmarkStatus.Regression => "esito_regressione",
        _ => "esito_sconosciuto"
    };

    private sealed record Definition(
        string Id,
        string NameIt,
        string ExplanationIt,
        ObservationCategory Category,
        string Source,
        string CoverageIt,
        ObservationAuthorization Authorization)
    {
        public ObservationSource Make(ObservationStatus status, DateTimeOffset? lastObservedAt, string evidence, string? reason = null) =>
            new(Id, NameIt, ExplanationIt, Category, status, Source, CoverageIt, Authorization, lastObservedAt?.ToUniversalTime(), evidence, reason);
    }
}
