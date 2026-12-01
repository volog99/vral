using System.Globalization;
using System.Text;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Security.Quarantine;

namespace Ryzhuk.Assistant.Core.Opportunities;

/// <summary>Stable outcomes of <see cref="OpportunityScoutAnalyzer.AnalyzeAsync"/>.</summary>
public static class ScoutOutcomes
{
    public const string Created = "created";
    public const string NoCandidate = "no_candidate";
    public const string RejectedEvidence = "rejected_evidence";
    public const string RejectedRule = "rejected_rule";
    public const string RunNotReady = "run_not_ready";
    public const string ModelUnavailable = "model_unavailable";

    /// <summary>Another call has held the claim for the whole bounded wait; retry on the next tick.</summary>
    public const string Busy = "busy";

    /// <summary>The emergency stop is engaged; nothing was claimed and no model was called.</summary>
    public const string Stopped = "stopped";

    /// <summary>Outcomes that settle nothing (no claim, no audit per attempt): the caller keeps the job and tries again later.</summary>
    public static bool IsRetryLater(string outcome) => outcome is RunNotReady or ModelUnavailable or Busy or Stopped;
}

/// <param name="Outcome">One of <see cref="ScoutOutcomes"/>.</param>
/// <param name="OpportunityId">Set only when the outcome is <see cref="ScoutOutcomes.Created"/>.</param>
/// <param name="Code">The stable refusal code for a rejection (never text); not stored, so absent on a replay.</param>
public sealed record ScoutResult(string Outcome, string? OpportunityId = null, string? Code = null);

/// <summary>
/// TASK-045e-b1: turns ONE completed research run into at most one candidate opportunity. The page text is untrusted: it goes only through
/// <see cref="QuarantinedExtractor"/> (no tools, no memory, strict schema) and never into a planner or chat prompt, a log or the audit. The
/// scout, not the model, decides the category, the evidence addresses (taken from the report by source number) and the score. The model's
/// title is read from the vault only to be stored for owner display (and, on the owner's request, quoted at the start of the OPPLLM1 analysis goal, so it shows in the first 60 characters of the approval preview). A run is claimed in <c>opportunity_scout_runs</c> before any model call
/// or write, so a repeat or a concurrent call never creates a second opportunity. The audit record ("opportunity.scout") carries the short
/// run id, the outcome and the opportunity id only.
/// </summary>
public sealed class OpportunityScoutAnalyzer(
    ResearchRunner research,
    QuarantinedExtractor extractor,
    QuarantinedVault vault,
    OpportunityService service,
    OpportunityStore store,
    AuditLedger audit,
    CapabilityEmergencyStop emergencyStop,
    TimeProvider time) : IScoutAnalyzer
{
    public const string SchemaName = "opportunity_candidate";
    public const string Actor = "scout";
    public const int MaxSourcesShown = 12;

    private const string AuditAction = "opportunity.scout";
    private const int MaxRunIdLength = 64;
    private const int ShortRunIdLength = 12;
    private static readonly TimeSpan StaleClaim = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(25);

    /// <summary>How long a call waits for another call's fresh claim before answering <see cref="ScoutOutcomes.Busy"/> (a stale claim is taken over instead).</summary>
    private static readonly TimeSpan MaxClaimWait = TimeSpan.FromSeconds(5);

    private const int MaxRememberedUnavailable = 256;

    private readonly Lock _unavailableGate = new();
    private readonly HashSet<string> _unavailableAudited = new(StringComparer.Ordinal);

    /// <summary>The fixed answer shape: every integer is bounded here (these are the real caps); the model never supplies a URL or the score.</summary>
    internal static IReadOnlyList<QuarantineField> CandidateFields(string category) =>
    [
        new("category", QuarantineFieldKind.Enum, [category]),
        new("title", QuarantineFieldKind.Text, MaxLength: 120),
        new("cost_eur", QuarantineFieldKind.Integer, Max: 100_000),
        new("revenue_90d_eur", QuarantineFieldKind.Integer, Max: 1_000_000),
        new("probability_pct", QuarantineFieldKind.Integer, Max: 100),
        new("owner_hours", QuarantineFieldKind.Integer, Max: 2_000),
        new("days_to_first_euro", QuarantineFieldKind.Integer, Max: 720),
        new("risk_pct", QuarantineFieldKind.Integer, Max: 100),
        new("fit_pct", QuarantineFieldKind.Integer, Max: 100),
        new("found", QuarantineFieldKind.Bool),
        new("ev1", QuarantineFieldKind.Integer, Max: MaxSourcesShown),
        new("ev2", QuarantineFieldKind.Integer, Max: MaxSourcesShown),
        new("ev3", QuarantineFieldKind.Integer, Max: MaxSourcesShown),
    ];

    /// <summary>
    /// Analyses a completed run once. <see cref="ScoutOutcomes.IsRetryLater"/> outcomes (not ready, model down, busy, emergency stop) leave no
    /// claim, so a later call retries; every other outcome is stored and replayed without a model call. A model that stays down is audited once
    /// per run, not once per attempt. Cancellation and unexpected failures release the claim and propagate.
    /// </summary>
    /// <exception cref="ArgumentException">The category is not 1..32 characters of [a-z0-9_] (a caller bug, never model or page text).</exception>
    public async Task<ScoutResult> AnalyzeAsync(string runId, string category, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!QuarantineSchema.TryCreate(SchemaName, CandidateFields(category ?? string.Empty), out var schema))
        {
            throw new ArgumentException("The category is not valid for the scout.", nameof(category));
        }

        if (emergencyStop.IsActive)
        {
            return new ScoutResult(ScoutOutcomes.Stopped);
        }

        var run = runId is { Length: > 0 and <= MaxRunIdLength } ? research.Get(runId) : null;
        var report = run is { Status: ResearchStatus.Completed } ? research.GetReport(run.Id) : null;
        if (run is null || report is null)
        {
            return Finish(new ScoutResult(ScoutOutcomes.RunNotReady), run?.Id);
        }

        var waitUntil = time.GetUtcNow().ToUniversalTime() + MaxClaimWait;
        string claimAt;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var now = time.GetUtcNow().ToUniversalTime();
            claimAt = Stamp(now);
            if (store.TryClaimScoutRun(run.Id, claimAt))
            {
                break;
            }

            var stored = store.GetScoutRun(run.Id);
            if (stored is { } row && row.Outcome != OpportunityStore.ScoutPending)
            {
                return new ScoutResult(row.Outcome, row.OpportunityId);
            }

            if (stored is not null && store.TakeOverStaleScoutRun(run.Id, Stamp(now - StaleClaim), claimAt))
            {
                // The dead owner may have committed the opportunity before it could settle the claim: finish with that one, never create a second.
                if (store.GetScoutRun(run.Id) is { OpportunityId: { } existing })
                {
                    store.FinishScoutRun(run.Id, ScoutOutcomes.Created, existing);
                    return Finish(new ScoutResult(ScoutOutcomes.Created, existing), run.Id);
                }

                break;
            }

            if (now >= waitUntil)
            {
                // Do not hold the caller (the scout worker, one job after the other) for the whole stale window.
                return new ScoutResult(ScoutOutcomes.Busy);
            }

            await Task.Delay(PollInterval, ct).ConfigureAwait(false);
        }

        ScoutResult result;
        try
        {
            result = await ProduceAsync(run.Id, category!, claimAt, schema!, report, ct).ConfigureAwait(false);
        }
        catch (ScoutClaimLostException)
        {
            // Another call took the claim over while this one was working; the claim is not ours to release or settle: report what that call stores.
            return await StoredOutcomeAsync(run.Id, waitUntil, ct).ConfigureAwait(false);
        }
        catch (ChatModelUnavailableException ex)
        {
            store.ReleaseScoutRun(run.Id);
            var unavailable = new ScoutResult(ScoutOutcomes.ModelUnavailable);
            return FirstUnavailable(run.Id) ? Finish(unavailable, run.Id, ex.Cause) : unavailable;
        }
        catch (Exception ex)
        {
            store.ReleaseScoutRun(run.Id);
            AuditFailure(run.Id, ex is OperationCanceledException ? "cancelled" : "error");
            throw;
        }

        if (result.Outcome == ScoutOutcomes.Stopped)
        {
            store.ReleaseScoutRun(run.Id);
            return result;
        }

        // The result is stored before the audit write: if the audit fails the exception propagates, the opportunity (and its own
        // transactional audit) exists once, and a retry replays the stored outcome. The only gap is the missing scout record.
        store.FinishScoutRun(run.Id, result.Outcome, result.OpportunityId);
        return Finish(result, run.Id);
    }

    /// <summary>The outcome another call stores for the run (waiting a bounded time for it); busy when it has not settled by <paramref name="waitUntil"/> or the claim is gone.</summary>
    private async Task<ScoutResult> StoredOutcomeAsync(string runId, DateTimeOffset waitUntil, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var stored = store.GetScoutRun(runId);
            if (stored is not { } row)
            {
                return new ScoutResult(ScoutOutcomes.Busy);
            }

            if (row.Outcome != OpportunityStore.ScoutPending)
            {
                return new ScoutResult(row.Outcome, row.OpportunityId);
            }

            if (row.OpportunityId is { } linked)
            {
                return new ScoutResult(ScoutOutcomes.Created, linked);
            }

            if (time.GetUtcNow().ToUniversalTime() >= waitUntil)
            {
                return new ScoutResult(ScoutOutcomes.Busy);
            }

            await Task.Delay(PollInterval, ct).ConfigureAwait(false);
        }
    }

    private async Task<ScoutResult> ProduceAsync(string runId, string category, string claimAt, QuarantineSchema schema, ResearchReport report, CancellationToken ct)
    {
        var shown = new HashSet<int>();
        var text = new StringBuilder();
        for (var i = 0; i < report.Sources.Count && shown.Count < MaxSourcesShown; i++)
        {
            var source = report.Sources[i];
            if (source.Status != ResearchSourceStatus.Extracted)
            {
                continue;
            }

            shown.Add(i + 1);
            text.Append('[').Append(i + 1).Append("] title: ").Append(OneLine(source.Title)).Append(" excerpt: ").Append(OneLine(source.Excerpt)).Append('\n');
        }

        if (shown.Count == 0)
        {
            return new ScoutResult(ScoutOutcomes.NoCandidate);
        }

        if (emergencyStop.IsActive)
        {
            return new ScoutResult(ScoutOutcomes.Stopped);
        }

        var record = await extractor.ExtractAsync(text.ToString(), "research:" + runId, schema, ct).ConfigureAwait(false);
        if (record is null || !(bool)record.Typed["found"])
        {
            return new ScoutResult(ScoutOutcomes.NoCandidate);
        }

        var evidence = new List<string>();
        foreach (var number in new[] { (int)Int(record, "ev1"), (int)Int(record, "ev2"), (int)Int(record, "ev3") }.Where(n => n != 0).Distinct())
        {
            if (!shown.Contains(number))
            {
                return new ScoutResult(ScoutOutcomes.RejectedEvidence, Code: OpportunityCodes.InsufficientEvidence);
            }

            var cited = report.Sources[number - 1];
            var url = string.IsNullOrEmpty(cited.FinalUrl) ? cited.Url : cited.FinalUrl;
            if (!evidence.Contains(url, StringComparer.Ordinal))
            {
                evidence.Add(url);
            }
        }

        // The only reveal: the title goes straight into the owner's register, never into a prompt, log, audit or message.
        if (!record.TextHandles.TryGetValue("title", out var handle) || !vault.TryReveal(handle, out var title, out _))
        {
            return new ScoutResult(ScoutOutcomes.NoCandidate);
        }

        var input = new OpportunityInput(
            category, title, evidence, Int(record, "cost_eur"), Int(record, "revenue_90d_eur"), Int(record, "probability_pct") / 100.0, Int(record, "owner_hours"),
            (int)Int(record, "days_to_first_euro"), Int(record, "risk_pct") / 100.0, Int(record, "fit_pct") / 100.0);
        try
        {
            return new ScoutResult(ScoutOutcomes.Created, service.Create(input, Actor, ct, runId, claimAt).Id);
        }
        catch (OpportunityValidationException ex)
        {
            return new ScoutResult(ex.Code == OpportunityCodes.InsufficientEvidence ? ScoutOutcomes.RejectedEvidence : ScoutOutcomes.RejectedRule, Code: ex.Code);
        }
    }

    private bool FirstUnavailable(string runId)
    {
        lock (_unavailableGate)
        {
            if (_unavailableAudited.Count >= MaxRememberedUnavailable)
            {
                _unavailableAudited.Clear();
            }

            return _unavailableAudited.Add(runId);
        }
    }

    private ScoutResult Finish(ScoutResult result, string? runId, string reason = "")
    {
        var outcome = result.Outcome switch
        {
            ScoutOutcomes.Created or ScoutOutcomes.NoCandidate => "ok",
            ScoutOutcomes.RejectedEvidence or ScoutOutcomes.RejectedRule => "deny",
            _ => "fail",
        };
        audit.Write(actor: Actor, action: AuditAction, outcome: outcome, reason: result.Code ?? reason, detail: Detail(runId, result.Outcome, result.OpportunityId));
        return result;
    }

    /// <summary>Best effort: the original failure must reach the caller even when the ledger is also down.</summary>
    private void AuditFailure(string runId, string outcome)
    {
        try
        {
            audit.Write(actor: Actor, action: AuditAction, outcome: "fail", detail: Detail(runId, outcome, null));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Nothing more to do: the caller still gets the original exception.
        }
    }

    private static string Detail(string? runId, string outcome, string? opportunityId) =>
        $"run={(runId is null ? "unknown" : runId.Length > ShortRunIdLength ? runId[..ShortRunIdLength] : runId)} outcome={outcome} id={opportunityId ?? "-"}";

    private static long Int(QuarantinedRecord record, string name) => Convert.ToInt64(record.Typed[name], CultureInfo.InvariantCulture);

    private static string Stamp(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>One line, so a page cannot fake a "[n]" block header of its own.</summary>
    private static string OneLine(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            builder.Append(char.IsControl(c) || char.IsWhiteSpace(c) ? ' ' : c);
        }

        return builder.ToString().Trim();
    }
}
