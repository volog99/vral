using System.Globalization;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.Retention;

/// <summary>Stable ids of the retention categories the owner can configure and purge.</summary>
public static class RetentionCategories
{
    public const string Events = "events";
    public const string AgentActivity = "agent_activity";
    public const string FailureMemory = "failure_memory";
    public const string CodingTasks = "coding_tasks";
    public const string Memory = "memory";
    public const string AgentMessages = "agent_messages";
    public const string Research = "research";
    public const string CommercialProspects = "commercial_prospects";

    public static IReadOnlyList<string> Managed { get; } = [Events, AgentActivity, FailureMemory, CodingTasks, Memory, AgentMessages, Research, CommercialProspects];

    /// <summary>What the retention centre never touches, and why (D2). Listed by GET as "non gestiti".</summary>
    public static IReadOnlyList<RetentionUnmanaged> Unmanaged { get; } =
    [
        new("audit", "Registro di audit", "Catena di controllo append-only con firma: cancellarlo o accorciarlo ne annullerebbe il valore di prova. Non si configura e non si elimina."),
        new("policy_versions", "Versioni delle policy", "Hanno un limite proprio e servono al confronto e al ripristino. Non fanno parte del centro di conservazione."),
        new("approvals", "Approvazioni", "Sono la prova di chi ha autorizzato cosa. Non si configurano e non si eliminano."),
        new("decisions", "Decisioni", "Le decisioni dei motori di autorizzazione restano a disposizione dell'audit. Non si configurano e non si eliminano."),
    ];

    public static bool IsManaged(string category) => Managed.Contains(category, StringComparer.Ordinal);

    public static bool IsProtected(string category) => Unmanaged.Any(u => string.Equals(u.Id, category, StringComparison.Ordinal));
}

/// <summary>Stable error codes of the retention centre (the API returns them as <c>error</c>).</summary>
public static class RetentionErrors
{
    public const string Invalid = "retention_invalid";
    public const string CategoryUnknown = "retention_category_unknown";
    public const string CategoryProtected = "retention_category_protected";
    public const string Emergency = "retention_emergency";
}

/// <summary>Something the retention centre never deletes or configures.</summary>
public sealed record RetentionUnmanaged(string Id, string Title, string Reason);

/// <summary>One configurable number: current value, default and accepted range. A null <paramref name="Value"/> means "keep forever" (only where <paramref name="Nullable"/>).</summary>
public sealed record RetentionFieldView(string Id, int? Value, int? Default, int Min, int Max, bool Nullable);

/// <summary>One managed category with its Italian explanation.</summary>
public sealed record RetentionCategoryView(string Id, string Title, string Spiegazione, IReadOnlyList<RetentionFieldView> Fields);

/// <summary>The GET answer: managed categories and the never-managed ones.</summary>
public sealed record RetentionOverview(IReadOnlyList<RetentionCategoryView> Categories, IReadOnlyList<RetentionUnmanaged> NonGestiti, string? LoadError);

/// <summary>A validated update: the resulting configuration and whether it deletes more than the current one. <c>BasedOn</c> is the fingerprint of the configuration the plan was computed against.</summary>
public sealed record RetentionUpdatePlan(RetentionSettings? Next, string? InvalidField, bool MoreAggressive, IReadOnlyList<string> ChangedIds, string BasedOn);

/// <summary>Result of an update. <see cref="ErrorCode"/> is null on success; <see cref="ChangedIds"/> may be empty (nothing changed).</summary>
public sealed record RetentionUpdateResult(string? ErrorCode, string? Field, IReadOnlyList<string> ChangedIds);

/// <summary>
/// Result of a purge. A dry run only fills <see cref="MatchedCount"/>. A real purge fills <see cref="DeletedCount"/> and
/// <see cref="SkippedCount"/> (a day file that could not be removed, a task folder that is a link or outside its root).
/// </summary>
public sealed record RetentionPurgeResult(
    string? ErrorCode,
    string? Field,
    string Category,
    DateTimeOffset OlderThan,
    bool DryRun,
    int MatchedCount,
    int DeletedCount,
    int SkippedCount);

/// <summary>What one automatic application did.</summary>
public sealed record RetentionRunSummary(bool Skipped, int EventFilesDeleted, int FailureRowsDeleted, int CodingTasksDeleted, int CodingTasksSkipped, IReadOnlyList<string> FailedCategories, int MemorySummariesDormant = 0, int AgentMessagesDeleted = 0, int ResearchDeleted = 0, int CommercialDeleted = 0);

/// <summary>
/// The retention centre (TASK-031): the one place that changes the retention configuration, counts and deletes old data on the
/// owner's explicit request, and applies the configuration automatically. The audit ledger, policy versions, approvals and
/// decisions are not managed here at all (<see cref="RetentionCategories.Unmanaged"/>).
/// <para>
/// The gate decision (owner, approval) is taken by the caller before <see cref="Update"/> / <see cref="Purge"/> run; both re-check
/// the emergency stop themselves, so the approval handlers registered here are fail-closed as well. Deleting coding tasks removes
/// the row and the two folders of the task (work clone and quarantine), each only when it is a plain folder strictly below its
/// root and no link lies on the way; a link is never followed, the task is counted as skipped and its row is kept.
/// </para>
/// </summary>
public sealed class RetentionCenter
{
    public const string UpdateActionKind = "retention.update";
    public const string PurgeActionKind = "retention.purge";

    /// <summary>Resource type of an update approval: strict, bound to the fingerprint of the configuration the update was planned against.</summary>
    public const string UpdateResourceType = "retention_config";

    public const string UpdateResourceRef = UpdateResourceType + ":current";

    private const string Actor = "retention";

    private readonly RetentionSettingsStore _settings;
    private readonly EventLogStore _events;
    private readonly SqliteAgentActivityStore _activity;
    private readonly FailureMemoryStore _failures;
    private readonly SqliteCodingTaskStore _tasks;
    private readonly MemoryStore _memory;
    private readonly Orchestration.AgentMessageStore? _agentMessages;
    private readonly Research.ResearchStore? _research;
    private readonly Commercial.CommercialStore? _commercial;
    private readonly Observability.SpanStore? _spans;
    private readonly Cache.CallCache? _cache;
    private readonly CodingTaskPaths _taskPaths;
    private readonly AuditLedger _audit;
    private readonly AssistantEventBus _bus;
    private readonly Func<bool> _isEmergency;
    private readonly int _activityRetentionDays;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private int _loadErrorReported;

    /// <param name="isEmergency">True while the emergency stop is engaged or its state cannot be read (fail closed).</param>
    /// <param name="approvals">Where the approval handlers of this centre are registered; null in tests that never queue an approval.</param>
    public RetentionCenter(
        RetentionSettingsStore settings,
        EventLogStore events,
        SqliteAgentActivityStore activity,
        FailureMemoryStore failures,
        SqliteCodingTaskStore tasks,
        MemoryStore memory,
        CodingTaskPaths taskPaths,
        AuditLedger audit,
        AssistantEventBus bus,
        Func<bool> isEmergency,
        AgentActivityOptions activityOptions,
        TimeProvider? time = null,
        ApprovalsService? approvals = null,
        Observability.SpanStore? spans = null,
        Cache.CallCache? cache = null,
        Orchestration.AgentMessageStore? agentMessages = null,
        Research.ResearchStore? research = null,
        Commercial.CommercialStore? commercial = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(failures);
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(taskPaths);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(isEmergency);
        ArgumentNullException.ThrowIfNull(activityOptions);
        _settings = settings;
        _events = events;
        _activity = activity;
        _failures = failures;
        _tasks = tasks;
        _memory = memory;
        _agentMessages = agentMessages;
        _research = research;
        _commercial = commercial;
        _spans = spans;
        _cache = cache;
        _taskPaths = taskPaths;
        _audit = audit;
        _bus = bus;
        _isEmergency = isEmergency;
        _activityRetentionDays = activityOptions.RetentionDays;
        _time = time ?? TimeProvider.System;

        // An update approved after the configuration changed (another update, a re-saved file) would apply a diff computed against
        // values that no longer exist: the strict hash makes the approval fail as stale instead.
        approvals?.RegisterHashProvider(UpdateResourceType, _ => _settings.Current.Fingerprint(), strict: true);
        approvals?.RegisterHandler(UpdateActionKind, (payloadJson, _) =>
        {
            var next = JsonSerializer.Deserialize<RetentionSettings>(payloadJson, RyzhukJson.Options)?.WithMissingSectionDefaults()
                ?? throw new InvalidOperationException("The retention update payload is empty.");
            var result = Update(next);
            return result.ErrorCode is null
                ? Task.FromResult<object?>(new { changed_ids = result.ChangedIds })
                : throw new InvalidOperationException(result.ErrorCode);
        });
        approvals?.RegisterHandler(PurgeActionKind, (payloadJson, _) =>
        {
            var payload = JsonSerializer.Deserialize<PurgePayload>(payloadJson, RyzhukJson.Options)
                ?? throw new InvalidOperationException("The retention purge payload is empty.");
            var result = Purge(payload.Category, payload.OlderThan, dryRun: false);
            return result.ErrorCode is null
                ? Task.FromResult<object?>(new { category = result.Category, deleted_count = result.DeletedCount, skipped_count = result.SkippedCount })
                : throw new InvalidOperationException(result.ErrorCode);
        });
    }

    /// <summary>The payload an approval of a purge is bound to.</summary>
    public sealed record PurgePayload(string Category, DateTimeOffset OlderThan);

    public RetentionSettings Current => _settings.Current;

    public bool IsEmergency => _isEmergency();

    // ---------------------------------------------------------------- GET

    public RetentionOverview Describe()
    {
        var current = _settings.Current;
        var currentById = current.Values().ToDictionary(static v => v.Id, static v => v.Value, StringComparer.Ordinal);
        var defaultById = RetentionSettings.Defaults.Values().ToDictionary(static v => v.Id, static v => v.Value, StringComparer.Ordinal);

        List<RetentionFieldView> FieldsOf(string category) => RetentionBounds.All
            .Where(b => b.Id.StartsWith(category + ".", StringComparison.Ordinal))
            .Select(b => new RetentionFieldView(b.Id, currentById[b.Id], defaultById[b.Id], b.Min, b.Max, b.Nullable))
            .ToList();

        var categories = new List<RetentionCategoryView>
        {
            new(RetentionCategories.Events, "Storico eventi", ExplainEvents(current.Events), FieldsOf(RetentionCategories.Events)),
            new(RetentionCategories.AgentActivity, "Attività degli agenti", ExplainActivity(current.AgentActivity), FieldsOf(RetentionCategories.AgentActivity)),
            new(RetentionCategories.FailureMemory, "Memoria dei fallimenti", ExplainFailures(current.FailureMemory), FieldsOf(RetentionCategories.FailureMemory)),
            new(RetentionCategories.CodingTasks, "Compiti di programmazione", ExplainCodingTasks(current.CodingTasks), FieldsOf(RetentionCategories.CodingTasks)),
            new(RetentionCategories.Memory, "Memoria di lavoro", ExplainMemory(current.Memory), FieldsOf(RetentionCategories.Memory)),
            new(RetentionCategories.AgentMessages, "Messaggi tra agenti", ExplainAgentMessages(current.AgentMessages), FieldsOf(RetentionCategories.AgentMessages)),
            new(RetentionCategories.Research, "Ricerche web", ExplainResearch(current.Research), FieldsOf(RetentionCategories.Research)),
            new(RetentionCategories.CommercialProspects, "Contatti commerciali", ExplainCommercial(current.Commercial), FieldsOf(RetentionCategories.CommercialProspects)),
        };
        return new RetentionOverview(categories, RetentionCategories.Unmanaged, _settings.LoadError);
    }

    private static string ExplainEvents(EventsRetention events) =>
        $"Lo storico degli eventi è conservato in un file per giorno. I file più vecchi di {events.Days} giorni vengono eliminati automaticamente; "
        + $"se tutti i file superano {events.MaxTotalMb} MB vengono eliminati i più vecchi finché si rientra nel limite. "
        + "Il file di oggi non viene mai eliminato. Il registro di audit non fa parte di questo storico e non viene mai eliminato.";

    private string ExplainActivity(AgentActivityRetention activity) =>
        $"Il rapporto sull'attività degli agenti mostra al massimo {activity.MaxGroups} gruppi di lavoro e {activity.MaxRunsPerGroup} esecuzioni per gruppo: "
        + "sono limiti di visualizzazione, non cancellano nulla. Le sessioni concluse da più di "
        + _activityRetentionDays.ToString(CultureInfo.InvariantCulture)
        + " giorni vengono eliminate a ogni scansione (impostazione dell'ambiente, non di questa pagina); con la pulizia esplicita puoi eliminarle prima.";

    private static string ExplainFailures(FailureMemoryRetention failures) =>
        $"La memoria dei fallimenti ricorda gli errori già visti per non ripeterli. I fallimenti non rivisti da più di {failures.Days} giorni vengono eliminati automaticamente; "
        + $"se le righe superano {failures.MaxRows.ToString(CultureInfo.InvariantCulture)} vengono eliminate quelle viste meno di recente.";

    private static string ExplainCodingTasks(CodingTasksRetention tasks) =>
        (tasks.TerminalDays is { } days
            ? $"I compiti di programmazione conclusi (completati, falliti, annullati, rifiutati o scaduti) da più di {days} giorni vengono eliminati automaticamente, con le loro cartelle di lavoro e di quarantena. "
            : "I compiti di programmazione conclusi vengono conservati per sempre: nulla viene eliminato automaticamente. ")
        + "I compiti in attesa, in coda o in esecuzione non vengono mai toccati, e nemmeno un compito adottato con una fusione non conclusa (in attesa di approvazione, in conflitto o fallita). "
        + "Le diramazioni git già create nel repository non vengono toccate.";

    private static string ExplainMemory(MemoryRetention memory) =>
        (memory.SummaryDays is { } days
            ? $"I riassunti delle sessioni non aggiornati da più di {days} giorni diventano dormienti: restano nella memoria e si ritrovano con la ricerca, ma non entrano più nel contesto della chat. Nulla viene mai cancellato. "
            : "I riassunti delle sessioni restano attivi per sempre: nulla viene mai cancellato. ")
        + "Le decisioni e le preferenze (regole e ipotesi comprese) non vengono toccate da qui: le correggi o le archivi tu dalla pagina Memoria.";

    private static string ExplainAgentMessages(AgentMessagesRetention messages) =>
        "Il registro dei messaggi tra l'assistente e gli esecutori (chi ha chiesto cosa a chi, per quale progetto, con quale certezza) conserva solo identificativi, esiti e lunghezze, mai il testo delle risposte. "
        + (messages.Days is { } days
            ? $"I messaggi più vecchi di {days} giorni vengono eliminati automaticamente. "
            : "I messaggi vengono conservati per sempre: nulla viene eliminato automaticamente. ")
        + "Il registro è in sola aggiunta: nessun messaggio si modifica, si eliminano solo i più vecchi.";

    private static string ExplainResearch(ResearchRetention research) =>
        "Le ricerche web conservano le domande, le fonti lette, gli estratti non fidati, il report e i file scaricati in quarantena. "
        + (research.Days is { } days
            ? $"Le ricerche concluse da più di {days} giorni vengono eliminate automaticamente con le loro fonti e i file in quarantena che nessuna fonte rimasta usa più. "
            : "Le ricerche vengono conservate per sempre: nulla viene eliminato automaticamente. ")
        + "Una ricerca ancora in corso non viene mai toccata.";

    private static string ExplainCommercial(CommercialRetention commercial) =>
        "I contatti commerciali di un esperimento sono le aziende che hai deciso di contattare (nome, indirizzo pubblico, fonte) e le bozze dei messaggi. "
        + (commercial.Days is { } days
            ? $"Quelli di un esperimento chiuso da più di {days} giorni vengono eliminati automaticamente. "
            : "Vengono conservati per sempre: nulla viene eliminato automaticamente. ")
        + "Le offerte, la cronologia (solo identificativi) e le voci di budget degli incassi non vengono mai toccate; un esperimento ancora in corso non viene mai toccato.";

    // ---------------------------------------------------------------- PUT

    /// <summary>Applies <paramref name="patch"/> to the current configuration and validates the result; nothing is written.</summary>
    public RetentionUpdatePlan PlanUpdate(RetentionPatch patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        var current = _settings.Current;
        var next = patch.ApplyTo(current);
        if (RetentionBounds.FirstInvalidField(next) is { } invalid)
        {
            return new RetentionUpdatePlan(null, invalid, false, [], current.Fingerprint());
        }

        return new RetentionUpdatePlan(next, null, next.IsMoreAggressiveThan(current), next.ChangedIds(current), current.Fingerprint());
    }

    /// <summary>
    /// Persists <paramref name="next"/> (already authorised by the gate), audits <c>retention.changed</c>, publishes
    /// <c>rz.assistant.retention_changed</c> and, when the new limits delete more than before, applies them right away.
    /// A more aggressive configuration is refused while the emergency stop is active.
    /// </summary>
    public RetentionUpdateResult Update(RetentionSettings next)
    {
        ArgumentNullException.ThrowIfNull(next);
        lock (_gate)
        {
            var current = _settings.Current;
            if (RetentionBounds.FirstInvalidField(next) is { } invalid)
            {
                return new RetentionUpdateResult(RetentionErrors.Invalid, invalid, []);
            }

            var aggressive = next.IsMoreAggressiveThan(current);
            if (aggressive && IsEmergency)
            {
                TryAudit("retention.refused", "denied", RetentionErrors.Emergency, new { action = UpdateActionKind });
                return new RetentionUpdateResult(RetentionErrors.Emergency, null, []);
            }

            var changed = next.ChangedIds(current);
            if (changed.Count == 0 && _settings.LoadError is null)
            {
                return new RetentionUpdateResult(null, null, changed);
            }

            _settings.Save(next);
            var detail = JsonSerializer.Serialize(new { changed_ids = changed }, RyzhukJson.Options);
            _audit.Write(Actor, "retention.changed", "ok", string.Empty, detail: detail);
            Publish("rz.assistant.retention_changed", new { changed_ids = changed }, EventRisk.Medium);

            if (aggressive)
            {
                RunAutomatic();
            }

            return new RetentionUpdateResult(null, null, changed);
        }
    }

    // ---------------------------------------------------------------- POST purge

    /// <summary>The error code that stops a purge request before anything is counted or deleted, or null.</summary>
    public string? CheckPurge(string category, bool dryRun)
    {
        if (RetentionCategories.IsProtected(category))
        {
            return RetentionErrors.CategoryProtected;
        }

        if (!RetentionCategories.IsManaged(category))
        {
            return RetentionErrors.CategoryUnknown;
        }

        return !dryRun && IsEmergency ? RetentionErrors.Emergency : null;
    }

    /// <summary>Parses the ISO-8601 cutoff; it must not lie in the future (a mistyped year must not delete everything).</summary>
    public bool TryParseCutoff(string? text, out DateTimeOffset cutoff) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out cutoff)
        && cutoff <= _time.GetUtcNow();

    /// <summary>Counts (dry run) or deletes what <paramref name="category"/> holds older than <paramref name="olderThan"/>.</summary>
    public RetentionPurgeResult Purge(string category, DateTimeOffset olderThan, bool dryRun)
    {
        if (CheckPurge(category, dryRun) is { } error)
        {
            AuditPurgeRefusal(category, error, dryRun);
            return Refused(error, category, olderThan, dryRun);
        }

        if (olderThan > _time.GetUtcNow())
        {
            AuditPurgeRefusal(category, RetentionErrors.Invalid, dryRun);
            return Refused(RetentionErrors.Invalid, category, olderThan, dryRun, "older_than");
        }

        lock (_gate)
        {
            if (dryRun)
            {
                var matched = category switch
                {
                    RetentionCategories.Events => _events.CountOlderThan(olderThan),
                    RetentionCategories.AgentActivity => _activity.CountEndedBefore(olderThan),
                    RetentionCategories.FailureMemory => _failures.CountLastSeenBefore(olderThan),
                    RetentionCategories.Memory => _memory.CountSummariesUpdatedBefore(olderThan),
                    RetentionCategories.AgentMessages => _agentMessages?.CountBefore(olderThan) ?? 0,
                    RetentionCategories.Research => _research?.CountBefore(olderThan) ?? 0,
                    RetentionCategories.CommercialProspects => _commercial?.CountClosedBefore(olderThan) ?? 0,
                    _ => _tasks.ListPurgeCandidates(olderThan).Count,
                };
                return new RetentionPurgeResult(null, null, category, olderThan, true, matched, 0, 0);
            }

            var (deleted, skipped) = category switch
            {
                RetentionCategories.Events => _events.DeleteOlderThan(olderThan),
                RetentionCategories.AgentActivity => (_activity.ApplyRetention(olderThan), 0),
                RetentionCategories.FailureMemory => (_failures.DeleteLastSeenBefore(olderThan), 0),
                RetentionCategories.Memory => (_memory.MarkSummariesDormantBefore(olderThan), 0),
                RetentionCategories.AgentMessages => (_agentMessages?.DeleteBefore(olderThan) ?? 0, 0),
                RetentionCategories.Research => (_research?.DeleteBefore(olderThan) ?? 0, 0),
                RetentionCategories.CommercialProspects => (_commercial?.DeleteClosedBefore(olderThan) ?? 0, 0),
                _ => PurgeCodingTasks(olderThan),
            };
            _audit.Write(
                Actor,
                "retention.purged",
                "ok",
                string.Empty,
                detail: JsonSerializer.Serialize(
                    new
                    {
                        category,
                        older_than = olderThan.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                        deleted_count = deleted,
                        skipped_count = skipped,
                    },
                    RyzhukJson.Options));
            return new RetentionPurgeResult(null, null, category, olderThan, false, deleted + skipped, deleted, skipped);
        }
    }

    /// <summary>A real purge the gate allowed but the centre still refuses (emergency, invalid input) leaves its own ledger line; the category is named only when it is a known one.</summary>
    private void AuditPurgeRefusal(string category, string error, bool dryRun)
    {
        if (!dryRun)
        {
            var known = RetentionCategories.IsManaged(category) || RetentionCategories.IsProtected(category);
            TryAudit("retention.refused", "denied", error, new { action = PurgeActionKind, category = known ? category : null });
        }
    }

    private static RetentionPurgeResult Refused(string error, string category, DateTimeOffset olderThan, bool dryRun, string? field = null) =>
        new(error, field, category, olderThan, dryRun, 0, 0, 0);

    /// <summary>
    /// Deletes the finished tasks last updated before <paramref name="cutoff"/>. Folders first, then the row, so a folder that
    /// cannot be removed leaves the row (and the task) for a later retry. The store re-checks the terminal status in the same
    /// statement that deletes the row.
    /// </summary>
    private (int Deleted, int Skipped) PurgeCodingTasks(DateTimeOffset cutoff)
    {
        var deleted = 0;
        var skipped = 0;
        foreach (var task in _tasks.ListPurgeCandidates(cutoff))
        {
            if (TryRemoveTaskFolders(task.Id) && _tasks.TryDeletePurgeCandidate(task.Id, cutoff))
            {
                deleted++;
            }
            else
            {
                skipped++;
            }
        }

        return (deleted, skipped);
    }

    private bool TryRemoveTaskFolders(string taskId)
    {
        try
        {
            return TryRemoveUnder(_taskPaths.Root, _taskPaths.IsRootLinkFree, _taskPaths.TaskRoot(taskId))
                && TryRemoveUnder(_taskPaths.QuarantineRoot, _taskPaths.IsQuarantineRootLinkFree, _taskPaths.QuarantineDir(taskId));
        }
        catch (ArgumentException)
        {
            // An id that is not a valid task id never maps to a folder.
            return false;
        }
    }

    /// <summary>
    /// True when <paramref name="folder"/> is gone: absent, or removed. False (nothing followed, nothing deleted) when it is not
    /// exactly one segment below <paramref name="root"/> by its canonical full path, when the root or the folder itself is a
    /// link, or when the removal failed. Links inside the folder are removed as links, never followed.
    /// </summary>
    private static bool TryRemoveUnder(string root, Func<bool> rootIsLinkFree, string folder)
    {
        var full = Path.GetFullPath(folder);
        var info = new DirectoryInfo(full);
        if (!info.Exists && info.LinkTarget is null && !File.Exists(full))
        {
            return true;
        }

        if (LocalPathGuard.RelativeUnderRoot(Path.GetFullPath(root), full) is not { } relative
            || relative.Contains('/', StringComparison.Ordinal)
            || !rootIsLinkFree()
            || info.LinkTarget is not null
            || LocalPathGuard.IsReparsePoint(full))
        {
            return false;
        }

        return SafeTreeDeleter.TryDelete(full);
    }

    // ---------------------------------------------------------------- automatic

    /// <summary>
    /// Applies the effective configuration now: event files and failure rows beyond their limits and, only when
    /// <c>terminal_days</c> is set, finished coding tasks older than that, and, only when <c>summary_days</c> is set, old
    /// working-memory session summaries (decisions and preferences are never deleted). Skipped while the emergency stop is active. Each
    /// category fails on its own: the exception type is audited (never its message) and the others still run. Never throws.
    /// </summary>
    public RetentionRunSummary RunAutomatic()
    {
        lock (_gate)
        {
            ReportLoadErrorOnce();

            if (IsEmergency)
            {
                return new RetentionRunSummary(true, 0, 0, 0, 0, []);
            }

            var failed = new List<string>();
            var eventFiles = AttemptCount(RetentionCategories.Events, _events.ApplyRetention, failed);
            var failureRows = AttemptCount(RetentionCategories.FailureMemory, _failures.ApplyRetention, failed);
            var tasksDeleted = 0;
            var tasksSkipped = 0;
            if (_settings.Current.CodingTasks.TerminalDays is { } days)
            {
                var cutoff = _time.GetUtcNow().AddDays(-days);
                var (deleted, skipped) = AttemptPair(RetentionCategories.CodingTasks, () => PurgeCodingTasks(cutoff), failed);
                tasksDeleted = deleted;
                tasksSkipped = skipped;
            }

            var summariesDormant = 0;
            if (_settings.Current.Memory.SummaryDays is { } summaryDays)
            {
                var summaryCutoff = _time.GetUtcNow().AddDays(-summaryDays);
                summariesDormant = AttemptCount(RetentionCategories.Memory, () => _memory.MarkSummariesDormantBefore(summaryCutoff), failed);
            }

            var messagesDeleted = 0;
            if (_agentMessages is not null && _settings.Current.AgentMessages.Days is { } messageDays)
            {
                var messageCutoff = _time.GetUtcNow().AddDays(-messageDays);
                messagesDeleted = AttemptCount(RetentionCategories.AgentMessages, () => _agentMessages.DeleteBefore(messageCutoff), failed);
            }

            var researchDeleted = 0;
            if (_research is not null && _settings.Current.Research.Days is { } researchDays)
            {
                var researchCutoff = _time.GetUtcNow().AddDays(-researchDays);
                researchDeleted = AttemptCount(RetentionCategories.Research, () => _research.DeleteBefore(researchCutoff), failed);
            }

            var commercialDeleted = 0;
            if (_commercial is not null && _settings.Current.Commercial.Days is { } commercialDays)
            {
                var commercialCutoff = _time.GetUtcNow().AddDays(-commercialDays);
                commercialDeleted = AttemptCount(RetentionCategories.CommercialProspects, () => _commercial.DeleteClosedBefore(commercialCutoff), failed);
            }

            // OBS1a: trace spans follow the owner's event-history age (events.days); no extra setting.
            if (_spans is not null)
            {
                AttemptCount("trace_spans", () => _spans.DeleteStartedBefore(_time.GetUtcNow().AddDays(-_settings.Current.Events.Days)), failed);
            }

            // OBS1c: expired cache entries.
            if (_cache is not null)
            {
                AttemptCount("call_cache", _cache.DeleteExpired, failed);
            }

            if (eventFiles + failureRows + tasksDeleted + tasksSkipped + summariesDormant + messagesDeleted + researchDeleted + commercialDeleted > 0)
            {
                TryAudit("retention.applied", "ok", string.Empty, new
                {
                    events_deleted = eventFiles,
                    failure_memory_deleted = failureRows,
                    coding_tasks_deleted = tasksDeleted,
                    coding_tasks_skipped = tasksSkipped,
                    memory_summaries_dormant = summariesDormant,
                    agent_messages_deleted = messagesDeleted,
                    research_deleted = researchDeleted,
                    commercial_deleted = commercialDeleted,
                });
            }

            return new RetentionRunSummary(false, eventFiles, failureRows, tasksDeleted, tasksSkipped, failed, summariesDormant, messagesDeleted, researchDeleted, commercialDeleted);
        }
    }

    /// <summary>An unreadable <c>retention.json</c> is audited once per load (the fixed code only); the conservative values apply meanwhile.</summary>
    private void ReportLoadErrorOnce()
    {
        if (_settings.LoadError is { } code && Interlocked.Exchange(ref _loadErrorReported, 1) == 0)
        {
            TryAudit("retention.file_invalid", "error", code, new { error = code });
        }
    }

    private int AttemptCount(string category, Func<int> action, List<string> failed) =>
        AttemptPair(category, () => (action(), 0), failed).Item1;

    private (int, int) AttemptPair(string category, Func<(int, int)> action, List<string> failed)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failed.Add(category);
            TryAudit("retention.failed", "error", category, new { category, exception_type = ex.GetType().Name });
            return (0, 0);
        }
    }

    private void TryAudit(string action, string outcome, string reason, object detail)
    {
        try
        {
            _audit.Write(Actor, action, outcome, reason, detail: JsonSerializer.Serialize(detail, RyzhukJson.Options));
        }
        catch (Exception)
        {
            // The automatic run must never crash the host; a missing ledger line is the lesser harm.
        }
    }

    private void Publish(string type, object data, EventRisk risk)
    {
        try
        {
            _bus.Publish(_bus.BuildEnvelope(
                type,
                subject: "ryzhuk-assistant/retention",
                data,
                ActorType.System,
                Actor,
                EventVisibility.Owner,
                risk,
                correlationId: Guid.NewGuid().ToString("n")));
        }
        catch (Exception)
        {
            // A broken subscriber must never change the outcome of a configuration change.
        }
    }
}
