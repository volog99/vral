using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// Projects a stored <see cref="CodingTaskRecord"/> onto the <c>ryzhuk.development.result</c> 1.1 document (TASK-010, RFC-020 §4).
/// Pure: no I/O, no clock, nothing but what the record already stores, so the same record always gives the same document.
/// <para>
/// Status mapping: <c>pending_approval</c>, <c>queued</c>, <c>preparing</c>, <c>running</c>, <c>collecting</c> have no result yet
/// (null); <c>quarantined</c> and <c>promotion_pending</c> are <c>awaiting_approval</c> (also when promotion is blocked: the owner
/// still decides, and the summary says why it is blocked); <c>adopted</c> is <c>completed</c>; <c>discarded</c>, <c>denied</c>,
/// <c>expired</c>, <c>cancelled</c> are <c>cancelled</c>; <c>failed</c> and <c>timed_out</c> are <c>failed</c> with a
/// <see cref="StructuredFailure"/>.
/// </para>
/// <para>
/// Every evidence <c>sha256</c> is recomputable by a client from data the API returns:
/// <c>diff</c> (ref <c>coding-task:&lt;id&gt;/patch</c>) is the SHA-256 of the exact bytes served by <c>GET /coding-tasks/{id}/patch</c>;
/// each <c>test</c> entry (ref <c>coding-task:&lt;id&gt;/checks/&lt;check_id&gt;</c>) is the SHA-256 of the UTF-8 bytes of that check's
/// <c>output_tail</c> in <c>task.checks</c>; the <c>log</c> entry (ref <c>coding-task:&lt;id&gt;/findings</c>) is the SHA-256 of the
/// UTF-8 bytes of <see cref="CanonicalFindings"/> applied to <c>task.tripwire_findings</c>.
/// </para>
/// Nothing is copied from agent text: the failure code is validated against the contract grammar (otherwise <c>task_failed</c>)
/// and every message is a constant of this class, so no exception text, path or secret can reach the document.
/// </summary>
public static class CodingTaskResultBuilder
{
    public const string EvidenceProducer = "ryzhuk-assistant";

    public const string TaskFailedCode = "task_failed";
    public const string TaskTimeoutCode = "task_timeout";

    // Evidence budget: the diff and the findings log take one entry each, the rest is for the checks.
    private const int MaxCheckEvidence = DevelopmentContractLimits.MaxEvidenceEntries - 2;

    /// <summary>The ref of the diff evidence; also the path (under the task) that serves the patch bytes.</summary>
    public static string PatchRef(string taskId) => $"coding-task:{taskId}/patch";

    public static string CheckRef(string taskId, string checkId) => $"coding-task:{taskId}/checks/{checkId}";

    public static string FindingsRef(string taskId) => $"coding-task:{taskId}/findings";

    /// <summary>The contract status of a task status, or null while the task has no result yet.</summary>
    public static DevelopmentResultStatus? ContractStatus(CodingTaskStatus status) => status switch
    {
        CodingTaskStatus.Quarantined or CodingTaskStatus.PromotionPending => DevelopmentResultStatus.AwaitingApproval,
        CodingTaskStatus.Adopted => DevelopmentResultStatus.Completed,
        CodingTaskStatus.Discarded or CodingTaskStatus.Denied or CodingTaskStatus.Expired or CodingTaskStatus.Cancelled => DevelopmentResultStatus.Cancelled,
        CodingTaskStatus.Failed or CodingTaskStatus.TimedOut => DevelopmentResultStatus.Failed,
        _ => null,
    };

    /// <summary>
    /// The canonical form of the stored findings (the comma-joined <c>tripwire_findings</c>): the non-empty trimmed entries,
    /// distinct, sorted ordinally, joined with a single LF and no trailing newline. Empty when there are no findings.
    /// </summary>
    public static string CanonicalFindings(string? storedFindings) =>
        string.Join('\n', SplitFindings(storedFindings).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

    public static string Sha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>The result document, or null while the task is still pending, queued or in progress.</summary>
    public static DevelopmentResult? Build(CodingTaskRecord task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (ContractStatus(task.Status) is not { } status)
        {
            return null;
        }

        var evidence = new List<EvidenceReference>();
        var checkEvidence = new List<EvidenceReference>();

        // The diff is evidence only while a client can fetch /patch and re-hash it (the statuses the patch reader serves).
        if (CodingTaskPatchReader.IsReadableStatus(task.Status)
            && task.PatchSha256 is { } patchSha && task.PatchBytes is { } patchBytes && DevelopmentContractValidator.IsSha256Hex(patchSha))
        {
            evidence.Add(new EvidenceReference
            {
                Id = "diff",
                Kind = EvidenceKinds.Diff,
                Ref = PatchRef(task.Id),
                Summary = $"Patch of the coding task ({patchBytes.ToString(CultureInfo.InvariantCulture)} bytes).",
                SchemaVersion = ContractVersion.EvidenceReferenceVersion,
                Sha256 = patchSha,
                SizeBytes = patchBytes,
                Producer = EvidenceProducer,
            });
        }

        var checks = task.Checks ?? [];
        for (var i = 0; i < checks.Count && i < MaxCheckEvidence; i++)
        {
            var check = checks[i];
            var output = Encoding.UTF8.GetBytes(check.OutputTail ?? "");
            var reference = new EvidenceReference
            {
                Id = $"check-{(i + 1).ToString(CultureInfo.InvariantCulture)}-{check.CheckId}",
                Kind = EvidenceKinds.Test,
                Ref = CheckRef(task.Id, check.CheckId),
                Summary = $"{check.CheckId}: {check.Status}",
                SchemaVersion = ContractVersion.EvidenceReferenceVersion,
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(output)),
                SizeBytes = output.Length,
                Producer = EvidenceProducer,
            };
            evidence.Add(reference);
            checkEvidence.Add(reference);
        }

        var canonicalFindings = CanonicalFindings(task.TripwireFindings);
        if (canonicalFindings.Length > 0)
        {
            evidence.Add(new EvidenceReference
            {
                Id = "findings",
                Kind = EvidenceKinds.Log,
                Ref = FindingsRef(task.Id),
                Summary = "Owner-review findings recorded by the host (canonical form: distinct, ordinally sorted, LF-joined).",
                SchemaVersion = ContractVersion.EvidenceReferenceVersion,
                Sha256 = Sha256Hex(canonicalFindings),
                SizeBytes = Encoding.UTF8.GetByteCount(canonicalFindings),
                Producer = EvidenceProducer,
            });
        }

        var (filesTouched, omittedFiles) = FilesTouched(task);

        return new DevelopmentResult
        {
            // The WorkOrder the task was submitted for (TASK-012); a task submitted without a link stands in for its own work order.
            WorkOrderId = task.WorkOrderId ?? task.Id,
            Status = status,
            Summary = Summary(task, status, filesTouched.Count, omittedFiles, Math.Max(0, checks.Count - MaxCheckEvidence)),
            Evidence = evidence,
            Failure = status == DevelopmentResultStatus.Failed ? BuildFailure(task, checkEvidence) : null,
            FilesTouched = filesTouched,
        };
    }

    private static IEnumerable<string> SplitFindings(string? stored) =>
        (stored ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static (IReadOnlyList<string> Files, int Omitted) FilesTouched(CodingTaskRecord task)
    {
        var all = task.PatchFiles ?? [];
        var safe = all.Where(DevelopmentContractValidator.IsSafeRelativePath).Take(DevelopmentContractLimits.MaxListEntries).ToList();
        return (safe, all.Count - safe.Count);
    }

    private static string Summary(CodingTaskRecord task, DevelopmentResultStatus status, int files, int omittedFiles, int omittedChecks)
    {
        var text = new StringBuilder();
        switch (status)
        {
            case DevelopmentResultStatus.AwaitingApproval:
                text.Append(task.Status == CodingTaskStatus.PromotionPending
                    ? "The patch awaits the owner's decision on its adoption."
                    : "The patch is in quarantine and awaits the owner's decision.");
                if (task.PromotionBlocked)
                {
                    text.Append(" Promotion is blocked: ").Append(BlockReasons(task)).Append('.');
                }

                break;
            case DevelopmentResultStatus.Completed:
                // TASK-011a: the commit is named in the summary only; the contract has no evidence kind for a git commit.
                text.Append(task.CommitBranch is { } branch && task.CommitSha is { Length: >= 12 } commit
                    ? $"The patch was approved and committed on branch {branch} (commit {commit[..12]}); the owner reviews and merges it."
                    : "The patch was approved for adoption; the owner applies it.");
                break;
            case DevelopmentResultStatus.Cancelled:
                text.Append(CultureInfo.InvariantCulture, $"The coding task ended without a patch to adopt ({SnakeStatus(task.Status)}).");
                break;
            default:
                text.Append(CultureInfo.InvariantCulture, $"The coding task ended as {SnakeStatus(task.Status)}.");
                break;
        }

        if (task.PatchFiles is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $" {files} file(s) in the patch");
            if (omittedFiles > 0)
            {
                text.Append(CultureInfo.InvariantCulture, $", {omittedFiles} omitted (unsafe path or list limit)");
            }

            text.Append('.');
        }

        if (omittedChecks > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $" {omittedChecks} check evidence entries omitted (evidence limit).");
        }

        return text.ToString();
    }

    /// <summary>Why promotion is blocked, from the stored findings alone (never their text: only the kinds).</summary>
    private static string BlockReasons(CodingTaskRecord task)
    {
        var findings = SplitFindings(task.TripwireFindings).ToList();
        var reasons = new List<string>();
        if (findings.Any(CodingTaskCheckFindings.IsFinding))
        {
            reasons.Add("a required check did not pass");
        }

        if (findings.Any(CodingTaskPathScope.IsFinding))
        {
            reasons.Add("the patch touches paths outside the approved scope");
        }

        if (findings.Any(f => !CodingTaskCheckFindings.IsFinding(f) && !CodingTaskPathScope.IsFinding(f)))
        {
            reasons.Add("the host recorded a tripwire finding");
        }

        if (reasons.Count == 0)
        {
            reasons.Add(task.ErrorCode == CodingTaskErrors.PatchEmpty ? "the patch is empty" : "the host blocked it");
        }

        return string.Join("; ", reasons);
    }

    private static string SnakeStatus(CodingTaskStatus status) =>
        System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(status.ToString());

    private static StructuredFailure BuildFailure(CodingTaskRecord task, IReadOnlyList<EvidenceReference> checkEvidence)
    {
        if (task.Status == CodingTaskStatus.TimedOut)
        {
            return new StructuredFailure
            {
                Code = TaskTimeoutCode,
                Message = "The coding task exceeded its time limit and was stopped.",
                Retryable = true,
                Attempts = 1,
            };
        }

        // A failure a required check caused keeps the check's own structured failure (check_failed, check_timeout, ...) and
        // points its log at the check's evidence. Only when the task has no other stored reason.
        if (task.ErrorCode is null or CodingTaskErrors.CheckNotPassed)
        {
            var checks = task.Checks ?? [];
            for (var i = 0; i < checks.Count; i++)
            {
                if (checks[i].Failure is { } checkFailure)
                {
                    return checkFailure with { Log = i < checkEvidence.Count ? checkEvidence[i] : null, Attempts = 1 };
                }
            }
        }

        // The stored reason is a code the host wrote; anything that does not fit the contract grammar is not copied.
        var code = DevelopmentContractValidator.IsFailureCode(task.ErrorCode) ? task.ErrorCode! : TaskFailedCode;
        return new StructuredFailure
        {
            Code = code,
            Message = FailureMessage(code),
            Retryable = code is CodingTaskErrors.HostRestarted or CodingTaskErrors.HostShutdown or CodingTaskErrors.QueueFull,
            Attempts = 1,
        };
    }

    private static string FailureMessage(string code) => code switch
    {
        CodingTaskErrors.HostRestarted => "The host restarted while the coding task was in progress.",
        CodingTaskErrors.HostShutdown => "The host shut down while the coding task was in progress.",
        CodingTaskErrors.HostTamperSuspected => "The host detected a possible tampering and discarded the result.",
        CodingTaskErrors.HashChanged => "The task changed after the owner approved it; it was not run.",
        CodingTaskErrors.ProcessStartFailed => "The coding agent process could not be started.",
        CodingTaskErrors.AgentOutputUnparseable => "The coding agent output could not be understood.",
        CodingTaskErrors.AgentReportedError => "The coding agent reported an error.",
        CodingTaskErrors.PatchTampered => "The stored patch no longer matches its recorded digest.",
        CodingTaskErrors.PatchMissing => "The patch could not be collected or is no longer available.",
        CodingTaskErrors.PathsInvalid => "The approved path scope could not be applied.",
        CodingTaskErrors.EmergencyStopActive => "The emergency stop is active.",
        CodingTaskErrors.RunnerFailed => "The coding task runner failed.",
        CodingTaskErrors.CheckNotPassed => "A required check did not pass.",
        _ => "The coding task failed.",
    };
}
