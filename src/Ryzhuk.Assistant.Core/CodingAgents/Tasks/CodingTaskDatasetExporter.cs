using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// TASK-029: streams the owner-decided coding tasks as JSONL (one <see cref="CodingTaskDatasetExample"/> per line) for later
/// training on APPROVED data only (ADR-072). Read-only; nothing is written to disk, the lines go to the caller's stream.
/// <list type="bullet">
/// <item>Scope: <c>Adopted</c> = label <c>approved</c>; <c>Denied</c> and <c>Discarded</c> = label <c>rejected</c>. Every other
/// status (failed, timed out, cancelled, expired, in flight) is excluded.</item>
/// <item>Prompt rule: the prompt, the result excerpt and the patch are included only when the owner approved the RUN of exactly
/// this task (the run approval is Approved and its resource hash is the task's, which still hashes to its payload). Otherwise
/// the prompt is null with <c>prompt_omitted = not_approved</c>.</item>
/// <item>Fail closed: every included text goes through the secret redactor; a failing or timed-out redaction omits that field
/// (<c>redaction_failed</c>), unredacted text is never emitted.</item>
/// </list>
/// The audit record <c>dataset.exported</c> carries counts, filters and the SHA-256 of the body, never content.
/// </summary>
public sealed class CodingTaskDatasetExporter
{
    public const string AuditAction = "dataset.exported";

    /// <summary>Largest patch (UTF-8 bytes of the redacted text) put in one example; a longer one is cut and flagged.</summary>
    public const int MaxPatchBytes = 256 * 1024;

    private const int PageSize = 100;
    private const string Actor = "owner";

    private static readonly JsonSerializerOptions LineOptions = new() { WriteIndented = false };

    private static readonly CodingTaskStatus[] ApprovedStatuses = [CodingTaskStatus.Adopted];
    private static readonly CodingTaskStatus[] RejectedStatuses = [CodingTaskStatus.Denied, CodingTaskStatus.Discarded];
    private static readonly CodingTaskStatus[] AllStatuses = [CodingTaskStatus.Adopted, CodingTaskStatus.Denied, CodingTaskStatus.Discarded];

    private readonly ICodingTaskStore _store;
    private readonly ApprovalsService _approvals;
    private readonly CodingTaskPaths _paths;
    private readonly AuditLedger _audit;
    private readonly Func<string, RedactionResult> _redact;
    private readonly CodingTaskPathScrubber _scrubber;

    /// <param name="redact">The chunked redaction of <see cref="SecretRedactor.RedactChunked"/>; an incomplete result or an exception omits the field.</param>
    /// <param name="homeDirectory">The user profile whose path is scrubbed from every text; null = the current user's profile.</param>
    public CodingTaskDatasetExporter(
        ICodingTaskStore store, ApprovalsService approvals, CodingTaskPaths paths, AuditLedger audit, Func<string, RedactionResult> redact, string? homeDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(redact);
        _store = store;
        _approvals = approvals;
        _paths = paths;
        _audit = audit;
        _redact = redact;
        _scrubber = new CodingTaskPathScrubber(
            [paths.DataDirectory, paths.WorkDirectory, paths.Root],
            homeDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    /// <summary>
    /// Writes the matching examples, oldest first, to the stream returned by <paramref name="openOutput"/> (UTF-8, one JSON object
    /// per line, <c>\n</c>). Audit-first: the record <c>dataset.exported</c> / <c>started</c> (filters only) is appended BEFORE
    /// <paramref name="openOutput"/> is called, so nothing is sent when the ledger is unavailable
    /// (<see cref="CodingTaskDatasetAuditUnavailableException"/>); after the last line the record with the counts and the body
    /// SHA-256 is appended. One task is held in memory at a time. If writing fails midway the failure is audited (outcome
    /// <c>error</c>, partial counts, no body hash) and rethrown.
    /// </summary>
    public async Task<CodingTaskDatasetSummary> WriteAsync(Func<Stream> openOutput, CodingTaskDatasetQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(openOutput);
        ArgumentNullException.ThrowIfNull(query);

        try
        {
            _audit.Write(Actor, AuditAction, "started", reason: "coding_task_dataset", detail: SerializeDetail(query, null, null));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new CodingTaskDatasetAuditUnavailableException(ex);
        }

        var output = openOutput();

        var statuses = query.Label switch
        {
            CodingTaskDatasetLabels.Approved => ApprovedStatuses,
            CodingTaskDatasetLabels.Rejected => RejectedStatuses,
            _ => AllStatuses,
        };

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var counters = new Counters();
        (DateTimeOffset CreatedAt, string Id)? cursor = null;
        try
        {
            while (counters.Count < query.Limit)
            {
                var page = _store.ListByStatus(statuses, query.Since, query.Until, cursor, Math.Min(PageSize, query.Limit - counters.Count));
                if (page.Count == 0)
                {
                    break;
                }

                foreach (var task in page)
                {
                    ct.ThrowIfCancellationRequested();
                    var line = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(BuildExample(task, counters), LineOptions) + "\n");
                    hash.AppendData(line);
                    await output.WriteAsync(line, ct).ConfigureAwait(false);
                    counters.Count++;
                    cursor = (task.CreatedAt, task.Id);
                }
            }

            await output.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            AuditExport("error", counters, query, sha256: null);
            throw;
        }

        var summary = counters.ToSummary(Convert.ToHexStringLower(hash.GetHashAndReset()));
        AuditExport("allow", counters, query, summary.Sha256);
        return summary;
    }

    private CodingTaskDatasetExample BuildExample(CodingTaskRecord task, Counters counters)
    {
        var approved = task.Status == CodingTaskStatus.Adopted;
        if (approved)
        {
            counters.Approved++;
        }
        else
        {
            counters.Rejected++;
        }

        var runApproved = IsRunApproved(task);
        string? prompt = null;
        string? promptOmitted = null;
        if (!runApproved)
        {
            promptOmitted = CodingTaskDatasetExample.OmittedReasons.NotApproved;
        }
        else if ((prompt = Redact(task.Prompt)) is null)
        {
            promptOmitted = CodingTaskDatasetExample.OmittedReasons.RedactionFailed;
            counters.RedactionFailed++;
        }

        if (prompt is null)
        {
            counters.OmittedPrompt++;
        }

        string? excerpt = null;
        string? excerptOmitted = null;
        if (task.ResultExcerpt is not null)
        {
            if (!runApproved)
            {
                excerptOmitted = CodingTaskDatasetExample.OmittedReasons.NotApproved;
            }
            else if ((excerpt = Redact(task.ResultExcerpt)) is null)
            {
                excerptOmitted = CodingTaskDatasetExample.OmittedReasons.RedactionFailed;
                counters.RedactionFailed++;
            }
        }

        var patch = BuildPatch(task, runApproved, counters);
        var failures = new List<CodingTaskDatasetPriorFailure>();
        foreach (var failure in task.PriorFailures ?? [])
        {
            var message = Redact(failure.Message);
            failures.Add(new CodingTaskDatasetPriorFailure(failure.Code, message));
            if (message is null)
            {
                counters.RedactionFailed++;
            }
        }

        return new CodingTaskDatasetExample
        {
            TaskId = task.Id,
            Label = approved ? CodingTaskDatasetLabels.Approved : CodingTaskDatasetLabels.Rejected,
            Status = task.Status switch
            {
                CodingTaskStatus.Adopted => "adopted",
                CodingTaskStatus.Discarded => "discarded",
                _ => "denied",
            },
            CreatedAt = task.CreatedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            UpdatedAt = task.UpdatedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            Agent = task.Provider switch
            {
                CodingAgentProvider.ClaudeCode => "claude_code",
                CodingAgentProvider.OpenAiCodex => "openai_codex",
                _ => "unknown",
            },
            Prompt = prompt,
            PromptOmitted = promptOmitted,
            ResultExcerpt = excerpt,
            ResultExcerptOmitted = excerptOmitted,
            Patch = patch.Text,
            PatchOmitted = patch.Omitted,
            PatchTruncated = patch.Truncated ? true : null,
            PatchSha256 = task.PatchSha256,
            FilesChanged = task.FilesChanged,
            DurationMs = task.Duration is { } duration ? (long)duration.TotalMilliseconds : null,
            EstimatedCostUsd = task.EstimatedCostUsd,
            ErrorCode = task.ErrorCode,
            PriorFailures = failures,
        };
    }

    private readonly record struct PatchPart(string? Text, string? Omitted, bool Truncated);

    /// <summary>
    /// The redacted, capped patch of an Adopted or Discarded task whose run was approved. The stored patch is re-hashed by
    /// <see cref="CodingTaskPatchReader"/>, so a file swapped on disk is never exported; one that cannot be read (a discarded
    /// task's copy is deleted) is <c>unavailable</c>.
    /// </summary>
    private PatchPart BuildPatch(CodingTaskRecord task, bool runApproved, Counters counters)
    {
        if (task.Status == CodingTaskStatus.Denied)
        {
            return default;
        }

        if (!runApproved)
        {
            return new PatchPart(null, CodingTaskDatasetExample.OmittedReasons.NotApproved, false);
        }

        var read = CodingTaskPatchReader.Read(task, _paths);
        if (read.Bytes is null)
        {
            return new PatchPart(null, CodingTaskDatasetExample.OmittedReasons.Unavailable, false);
        }

        if (Redact(Encoding.UTF8.GetString(read.Bytes)) is not { } redacted)
        {
            counters.RedactionFailed++;
            return new PatchPart(null, CodingTaskDatasetExample.OmittedReasons.RedactionFailed, false);
        }

        var bytes = Encoding.UTF8.GetBytes(redacted);
        if (bytes.Length <= MaxPatchBytes)
        {
            return new PatchPart(redacted, null, false);
        }

        // Cut on a character boundary: step back over UTF-8 continuation bytes (10xxxxxx).
        var cut = MaxPatchBytes;
        while (cut > 0 && (bytes[cut] & 0xC0) == 0x80)
        {
            cut--;
        }

        return new PatchPart(Encoding.UTF8.GetString(bytes, 0, cut), null, true);
    }

    /// <summary>
    /// True when the owner approved the run of exactly this task: an Adopted or Discarded task whose run approval is Approved,
    /// is the coding-task run approval of this id, carries the task's resource hash, and whose stored payload still hashes to it.
    /// </summary>
    private bool IsRunApproved(CodingTaskRecord task)
    {
        if (task.Status is not (CodingTaskStatus.Adopted or CodingTaskStatus.Discarded) || !task.HasConsistentResourceHash())
        {
            return false;
        }

        return _approvals.Get(task.RunApprovalId) is { State: ApprovalState.Approved } approval
            && string.Equals(approval.ActionKind, CodingTaskService.RunActionKind, StringComparison.Ordinal)
            && string.Equals(approval.ResourceRef, CodingTaskService.RunResourceType + ":" + task.Id, StringComparison.Ordinal)
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(approval.ResourceHash), Encoding.UTF8.GetBytes(task.ResourceHash));
    }

    /// <summary>
    /// The redacted <paramref name="text"/> with the host paths scrubbed AFTER the redaction; null when the redaction timed out,
    /// was incomplete or threw, or the scrubber failed (fail closed).
    /// </summary>
    private string? Redact(string text)
    {
        try
        {
            var result = _redact(text);
            return result.Complete ? _scrubber.Scrub(result.Text) : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Whatever the redactor did, the unredacted text is never emitted.
            return null;
        }
    }

    private void AuditExport(string outcome, Counters counters, CodingTaskDatasetQuery query, string? sha256)
    {
        try
        {
            _audit.Write(Actor, AuditAction, outcome, reason: "coding_task_dataset", detail: SerializeDetail(query, counters, sha256));
        }
        catch (Exception) when (outcome == "error")
        {
            // The original failure is what the caller must see.
        }
    }

    /// <summary>Filters always; counts and body hash when <paramref name="counters"/> is given. Never any content.</summary>
    private static string SerializeDetail(CodingTaskDatasetQuery query, Counters? counters, string? sha256)
    {
        var detail = new Dictionary<string, object?>();
        if (counters is not null)
        {
            detail["count"] = counters.Count;
            detail["approved_count"] = counters.Approved;
            detail["rejected_count"] = counters.Rejected;
            detail["omitted_prompt_count"] = counters.OmittedPrompt;
            detail["redaction_failed_count"] = counters.RedactionFailed;
            detail["sha256"] = sha256;
        }

        detail["label"] = query.Label;
        detail["since"] = query.Since?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        detail["until"] = query.Until?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        detail["limit"] = query.Limit;
        return JsonSerializer.Serialize(detail);
    }

    private sealed class Counters
    {
        public int Count { get; set; }

        public int Approved { get; set; }

        public int Rejected { get; set; }

        public int OmittedPrompt { get; set; }

        public int RedactionFailed { get; set; }

        public CodingTaskDatasetSummary ToSummary(string sha256) => new(Count, Approved, Rejected, OmittedPrompt, RedactionFailed, sha256);
    }
}

/// <summary>The audit ledger could not record the start of an export, so nothing was sent.</summary>
public sealed class CodingTaskDatasetAuditUnavailableException(Exception inner)
    : InvalidOperationException("The audit record of the dataset export could not be written.", inner);
