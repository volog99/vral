using System.Globalization;
using System.Security.Cryptography;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Research;

namespace Ryzhuk.Assistant.Core.Opportunities;

/// <summary>Stable refusal codes of <see cref="OpportunityScoutService.StartBatch"/> (the same strings the research runner uses where it refuses first).</summary>
public static class ScoutCodes
{
    public const string CapabilityDisabled = ResearchRequestErrors.CapabilityDisabled;
    public const string SearchProviderNotConfigured = ResearchRequestErrors.SearchProviderNotConfigured;
    public const string QueueFull = ResearchRequestErrors.QueueFull;
    public const string ScoutBusy = "scout_busy";
}

public static class ScoutJobStates
{
    public const string Pending = "pending";
    public const string Analysed = "analysed";
    public const string Abandoned = "abandoned";
}

/// <summary>A batch was refused before any run was kept. The message is fixed text: it never repeats a question.</summary>
public sealed class ScoutStartException(string code) : Exception("The scout batch was not started.")
{
    public string Code { get; } = code;
}

public sealed record ScoutStartedRun(string Category, string RunId);

public sealed record ScoutSkipped(string Category, string Code);

public sealed record ScoutBatch(string BatchId, IReadOnlyList<ScoutStartedRun> Started, IReadOnlyList<ScoutSkipped> Skipped);

/// <summary>One research run waiting to be analysed (ids and the category only).</summary>
public sealed record ScoutJob(string RunId, string BatchId, string Category, string State, string? Outcome, string CreatedAt);

public sealed record ScoutStatus(DateTimeOffset? LastBatchAt, DateTimeOffset? NextDueAt, IReadOnlyList<ScoutJob> Pending, bool WebEnabled);

/// <summary>
/// TASK-045e-b2: starts one web research run per category. The questions are TRUSTED constants in this file: nothing read from the web, a
/// model or a request ever becomes a question. A batch runs as the owner actor, the only one the owner's <c>research.web</c> switch
/// approves (<see cref="ResearchWebSwitch.RequestFor"/> builds the request by (capability, actor, reason), so any other actor never matches),
/// and is refused as a whole when that switch is off, the emergency stop is on or an earlier batch still has unanalysed runs. A job row is
/// stored right after each <c>Start</c> (it cannot exist before the run does); the worker ignores a run without a job. The audit records
/// ("opportunity.scout_batch") carry the trigger, the batch id, counts and refusal codes, never a question or an address; if the audit write
/// fails the runs this batch started are cancelled and its jobs abandoned, so a failed audit never leaves unrecorded work running.
/// </summary>
public sealed class OpportunityScoutService(
    ResearchRunner research,
    IWebFetcher fetcher,
    CapabilityEmergencyStop emergencyStop,
    OpportunityStore store,
    AuditLedger audit,
    TimeProvider time)
{
    public const string LastBatchKey = "last_batch_at";

    /// <summary>The weekly slot: the next scheduled batch is due this long after the last one.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromDays(7);

    /// <summary>Category to question. Keys are the categories the analyzer files candidates under.</summary>
    public static readonly IReadOnlyDictionary<string, string> Questions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["service"] = "Quali servizi su commissione (automazioni, siti per piccole attivita, bot Telegram, integrazioni AI) hanno oggi richiesta concreta e prezzi pubblici verificabili per un freelance singolo?",
        ["digital_product"] = "Quali prodotti digitali (template, strumenti, kit, corsi brevi) vendono oggi con prezzi pubblici e recensioni verificabili e potrebbero essere creati e venduti da una sola persona?",
        ["content"] = "Quali formati di contenuti (newsletter, guide, canali tematici) mostrano oggi un guadagno pubblico verificabile per piccoli creatori indipendenti, e con quali ricavi tipici?",
        ["bounty"] = "Quali programmi di bug bounty, concorsi o incarichi a premio con regole e compensi pubblici sono oggi aperti a una persona singola senza team?",
    };

    private const string Actor = "scout";
    private const string AuditAction = "opportunity.scout_batch";

    private readonly Lock _gate = new();

    /// <summary>True when a research run as the owner would pass the <c>research.web</c> check right now (switch on, no emergency stop).</summary>
    public bool IsWebAllowed() => !emergencyStop.IsActive && fetcher.IsResearchAllowed(ResearchWebSwitch.OwnerActor);

    public bool EmergencyStopActive => emergencyStop.IsActive;

    public ScoutStatus GetStatus()
    {
        var now = time.GetUtcNow();
        var last = ParseStamp(store.GetScoutMeta(LastBatchKey));
        var web = IsWebAllowed();
        return new ScoutStatus(last, web ? (last is null ? now : last + Interval) : null, store.ListPendingScoutJobs(), web);
    }

    /// <summary>
    /// Starts one run per category. Throws <see cref="ScoutStartException"/> when refused or when no category could start (the first
    /// skipped code); a category the runner refuses is skipped. An exception that is not a refusal (e.g. a failing audit) has already
    /// undone this batch's runs.
    /// </summary>
    public ScoutBatch StartBatch(string trigger, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trigger);
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            // Everything that can still be refused is decided here, once the lock serialises concurrent callers; after the first run exists the batch is committed.
            if (!IsWebAllowed())
            {
                throw Refuse(trigger, ScoutCodes.CapabilityDisabled);
            }

            if (store.ListPendingScoutJobs().Count > 0)
            {
                throw Refuse(trigger, ScoutCodes.ScoutBusy);
            }

            var batchId = "batch-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));
            var started = new List<ScoutStartedRun>();
            var skipped = new List<ScoutSkipped>();
            try
            {
                foreach (var (category, question) in Questions)
                {
                    ResearchRun run;
                    try
                    {
                        run = research.Start(new ResearchRequest(question, []), ResearchWebSwitch.OwnerActor);
                    }
                    catch (ResearchRequestException ex)
                    {
                        skipped.Add(new ScoutSkipped(category, ex.Code));
                        continue;
                    }

                    started.Add(new ScoutStartedRun(category, run.Id));
                    store.InsertScoutJob(run.Id, batchId, category, Stamp(time.GetUtcNow()));
                }

                if (started.Count == 0)
                {
                    throw Refuse(trigger, skipped[0].Code);
                }

                audit.Write(
                    actor: Actor,
                    action: AuditAction,
                    outcome: "ok",
                    detail: $"trigger={trigger} batch={batchId} started={started.Count} skipped={(skipped.Count == 0 ? "-" : string.Join(',', skipped.Select(s => s.Code)))}");
                store.SetScoutMeta(LastBatchKey, Stamp(time.GetUtcNow()));
            }
            catch (Exception ex) when (ex is not ScoutStartException)
            {
                Undo(started);
                throw;
            }

            return new ScoutBatch(batchId, started, skipped);
        }
    }

    /// <summary>Best effort per run: the original failure must reach the caller.</summary>
    private void Undo(List<ScoutStartedRun> started)
    {
        foreach (var run in started)
        {
            try
            {
                research.RequestCancel(run.RunId);
                store.SetScoutJobState(run.RunId, ScoutJobStates.Abandoned, "batch_undone");
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
            {
                // The worker abandons a job whose run never finishes (3 hours); nothing more to do here.
            }
        }
    }

    private ScoutStartException Refuse(string trigger, string code)
    {
        audit.Write(actor: Actor, action: AuditAction, outcome: "deny", reason: code, detail: $"trigger={trigger}");
        return new ScoutStartException(code);
    }

    internal static string Stamp(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    internal static DateTimeOffset? ParseStamp(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) ? parsed : null;
}
