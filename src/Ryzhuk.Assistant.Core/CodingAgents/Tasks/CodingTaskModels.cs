using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// Lifecycle of an approved coding task (TASK-003c spec §2). Serialized as snake_case strings;
/// the allowed edges live in <see cref="CodingTaskTransitions"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<CodingTaskStatus>))]
public enum CodingTaskStatus
{
    [JsonStringEnumMemberName("pending_approval")]
    PendingApproval,

    [JsonStringEnumMemberName("queued")]
    Queued,

    [JsonStringEnumMemberName("preparing")]
    Preparing,

    [JsonStringEnumMemberName("running")]
    Running,

    [JsonStringEnumMemberName("collecting")]
    Collecting,

    [JsonStringEnumMemberName("quarantined")]
    Quarantined,

    [JsonStringEnumMemberName("promotion_pending")]
    PromotionPending,

    [JsonStringEnumMemberName("adopted")]
    Adopted,

    [JsonStringEnumMemberName("discarded")]
    Discarded,

    [JsonStringEnumMemberName("denied")]
    Denied,

    [JsonStringEnumMemberName("expired")]
    Expired,

    [JsonStringEnumMemberName("failed")]
    Failed,

    [JsonStringEnumMemberName("timed_out")]
    TimedOut,

    [JsonStringEnumMemberName("cancelled")]
    Cancelled,
}

/// <summary>
/// Per-task limits. Every member, <see cref="AllowBuildTest"/> included, is part of the hashed
/// run payload (<see cref="CodingTaskHashing.RunHash"/>): changing a limit after approval invalidates the approval.
/// </summary>
public sealed record CodingTaskLimits(
    TimeSpan Timeout,
    int MaxTurns,
    decimal? MaxBudgetUsd,
    long MaxPatchBytes,
    int MaxFilesChanged,
    bool AllowBuildTest = false)
{
    public static CodingTaskLimits Default { get; } = new(TimeSpan.FromMinutes(10), 40, 2m, 2_000_000, 200, false);
}

/// <summary>
/// One coding task (spec §3.2). <see cref="ResourceHash"/> is the SHA-256 the owner approved
/// (<see cref="CodingTaskHashing.RunHash"/>) and is non-empty by construction: use
/// <see cref="CreatePending"/>. <c>SensitiveFlags</c> is never null (use an empty list).
/// <c>AllowedPaths</c>/<c>ForbiddenPaths</c> (TASK-008) are the owner-approved path scope of the patch; null means "not set"
/// (no check, and the shape of every task created before TASK-008), an empty allowed list means "nothing may change". They are
/// part of <see cref="ResourceHash"/> and immutable like the other approved inputs.
/// <c>RequiredChecks</c> (TASK-009) are the ids of the owner-approved container checks run against the patch; null means "not set"
/// (no checks, the shape of every task created before TASK-009), and they are hashed and immutable like the path scope.
/// <c>Checks</c> are the results the runner stored for them; null until the check phase ran.
/// <c>PatchFiles</c> (TASK-010) are the repository-relative files of the collected patch, written once with <see cref="PatchSha256"/>;
/// null when not recorded (tasks collected before TASK-010, or no patch).
/// <c>CommitBranch</c>/<c>CommitSha</c> (TASK-011a) are the branch <c>rz/&lt;id&gt;</c> and its one commit that the promotion created in
/// the source repository; set together with the move to <c>Adopted</c>, null for every other task (and for tasks adopted before TASK-011a).
/// <c>WorkOrderId</c> (TASK-012) is the optional id of the WorkOrder the task carries out; it is hashed and immutable like the path scope,
/// and null means "not linked" (every task created before TASK-012).
/// <c>PriorFailures</c> (TASK-016) is a snapshot, taken once when the task is created, of the failures remembered for the same repository
/// (newest first, at most <see cref="PriorFailure.MaxPerTask"/>); it is informational, never part of the approved payload or its hash, and
/// null for every task created before TASK-016.
/// </summary>
public sealed record CodingTaskRecord(
    string Id,
    string Prompt,
    string RepositoryId,
    string BaseSha,
    CodingAgentProvider Provider,
    CodingTaskLimits Limits,
    CodingTaskStatus Status,
    string? ErrorCode,
    string RunApprovalId,
    string? PromotionApprovalId,
    string? PatchSha256,
    long? PatchBytes,
    int? FilesChanged,
    int? ExitCode,
    TimeSpan? Duration,
    long? InputTokens,
    long? OutputTokens,
    decimal? EstimatedCostUsd,
    int? NumTurns,
    string? ResultExcerpt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string ResourceHash,
    IReadOnlyList<string> SensitiveFlags,
    string? WriteTreeId = null,
    string? TripwireFindings = null,
    bool PromotionBlocked = false,
    IReadOnlyList<string>? AllowedPaths = null,
    IReadOnlyList<string>? ForbiddenPaths = null,
    IReadOnlyList<string>? RequiredChecks = null,
    IReadOnlyList<CodingTaskCheckResult>? Checks = null,
    IReadOnlyList<string>? PatchFiles = null,
    string? CommitBranch = null,
    string? CommitSha = null,
    string? WorkOrderId = null,
    CodingTaskMerge? Merge = null,
    IReadOnlyList<PriorFailure>? PriorFailures = null)
{
    /// <summary>A new task awaiting the owner's run approval, with its resource hash computed from the payload.</summary>
    /// <exception cref="ArgumentException">Invalid id, empty approval id or an unhashable payload.</exception>
    public static CodingTaskRecord CreatePending(
        string id,
        string prompt,
        string repositoryId,
        string baseSha,
        CodingAgentProvider provider,
        CodingTaskLimits limits,
        string runApprovalId,
        DateTimeOffset now,
        IReadOnlyList<string>? allowedPaths = null,
        IReadOnlyList<string>? forbiddenPaths = null,
        IReadOnlyList<string>? requiredChecks = null,
        string? workOrderId = null)
    {
        if (!CodingTaskIds.IsValid(id))
        {
            throw new ArgumentException("Invalid coding task id.", nameof(id));
        }

        if (string.IsNullOrWhiteSpace(runApprovalId))
        {
            throw new ArgumentException("A run approval id is required.", nameof(runApprovalId));
        }

        return new CodingTaskRecord(
            id, prompt, repositoryId, baseSha, provider, limits, CodingTaskStatus.PendingApproval,
            ErrorCode: null, runApprovalId, PromotionApprovalId: null, PatchSha256: null, PatchBytes: null,
            FilesChanged: null, ExitCode: null, Duration: null, InputTokens: null, OutputTokens: null,
            EstimatedCostUsd: null, NumTurns: null, ResultExcerpt: null, now, now,
            CodingTaskHashing.RunHash(prompt, repositoryId, baseSha, provider, limits, allowedPaths, forbiddenPaths, requiredChecks, workOrderId),
            SensitiveFlags: [],
            AllowedPaths: allowedPaths,
            ForbiddenPaths: forbiddenPaths,
            RequiredChecks: requiredChecks,
            WorkOrderId: workOrderId);
    }

    /// <summary>
    /// True when the stored payload still hashes to <see cref="ResourceHash"/> (constant-time compare).
    /// The worker re-checks this at <c>Queued -&gt; Preparing</c>; an unhashable payload counts as inconsistent.
    /// </summary>
    public bool HasConsistentResourceHash()
    {
        if (string.IsNullOrEmpty(ResourceHash))
        {
            return false;
        }

        string expected;
        try
        {
            expected = CodingTaskHashing.RunHash(Prompt, RepositoryId, BaseSha, Provider, Limits, AllowedPaths, ForbiddenPaths, RequiredChecks, WorkOrderId);
        }
        catch (ArgumentException)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(expected),
            System.Text.Encoding.UTF8.GetBytes(ResourceHash));
    }
}

/// <summary>The values of <see cref="CodingTaskMerge.State"/> (TASK-011b); a task without a <see cref="CodingTaskRecord.Merge"/> is "none".</summary>
public static class CodingTaskMergeStates
{
    public const string None = "none";
    public const string PendingApproval = "pending_approval";
    public const string Merged = "merged";
    public const string MergeConflict = "merge_conflict";
    public const string Failed = "failed";
}

/// <summary>
/// TASK-011b: the local merge of an adopted task's branch <c>rz/&lt;id&gt;</c> into an owner-chosen branch. The task stays
/// <c>Adopted</c>; this only tracks the merge. <c>Target</c> is the branch NAME, <c>TargetSha</c> the commit it pointed to and
/// <c>TreeId</c> the merged tree the owner's merge approval is bound to (<c>ApprovalId</c> is that approval). <c>CommitSha</c> is
/// the merge commit and is recorded once, on success. <c>ConflictPaths</c> are relative file names only (at most
/// <see cref="CodingTaskMerge.MaxConflictPaths"/>, never contents); <c>Error</c> is the error code of a failed merge.
/// </summary>
public sealed record CodingTaskMerge(
    string State,
    string? Target = null,
    string? TargetSha = null,
    string? TreeId = null,
    string? ApprovalId = null,
    string? CommitSha = null,
    IReadOnlyList<string>? ConflictPaths = null,
    string? Error = null)
{
    public const int MaxConflictPaths = 50;
}

/// <summary>
/// The allowed moves of <see cref="CodingTaskMerge.State"/>. <c>merged</c> is terminal; a conflict or a failure can be retried
/// (a new request), and at most one merge approval is pending at a time.
/// </summary>
public static class CodingTaskMergeTransitions
{
    public static bool IsAllowed(string from, string to) => (from, to) switch
    {
        (CodingTaskMergeStates.None or CodingTaskMergeStates.MergeConflict or CodingTaskMergeStates.Failed,
            CodingTaskMergeStates.PendingApproval or CodingTaskMergeStates.MergeConflict) => true,
        (CodingTaskMergeStates.PendingApproval, CodingTaskMergeStates.Merged or CodingTaskMergeStates.Failed) => true,
        _ => false,
    };
}

/// <summary>Coding task ids: <c>ct-</c> plus 12 lowercase hex characters (also the on-disk directory name).</summary>
public static class CodingTaskIds
{
    private const string Prefix = "ct-";
    private const int HexLength = 12;

    public static string New() => Prefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(HexLength / 2));

    /// <summary>Strict match of <c>^ct-[0-9a-f]{12}\z</c> (no trailing newline, no uppercase, no separators).</summary>
    public static bool IsValid(string? id)
    {
        if (id is null || id.Length != Prefix.Length + HexLength || !id.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        for (var i = Prefix.Length; i < id.Length; i++)
        {
            var c = id[i];
            if (!(c is >= '0' and <= '9' || c is >= 'a' and <= 'f'))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// The state machine of spec §2. Exactly the edges of the diagram; terminal states have no outgoing edge.
/// </summary>
public static class CodingTaskTransitions
{
    private static readonly Dictionary<CodingTaskStatus, CodingTaskStatus[]> Edges = new()
    {
        // approve (only the approval handler), deny, 24 h expiry, owner cancel.
        [CodingTaskStatus.PendingApproval] = [CodingTaskStatus.Queued, CodingTaskStatus.Denied, CodingTaskStatus.Expired, CodingTaskStatus.Cancelled],
        // worker pick-up, cancel / emergency stop, host_restarted.
        [CodingTaskStatus.Queued] = [CodingTaskStatus.Preparing, CodingTaskStatus.Cancelled, CodingTaskStatus.Failed],
        // clone ready; hash_changed / base_mismatch / host_restarted; stop.
        [CodingTaskStatus.Preparing] = [CodingTaskStatus.Running, CodingTaskStatus.Failed, CodingTaskStatus.Cancelled],
        // process tree gone; failed; timeout; cancelled.
        [CodingTaskStatus.Running] = [CodingTaskStatus.Collecting, CodingTaskStatus.Failed, CodingTaskStatus.TimedOut, CodingTaskStatus.Cancelled],
        // patch staged (a tripwire still ends in Quarantined with promotion blocked); scan/patch errors; host_restarted.
        [CodingTaskStatus.Collecting] = [CodingTaskStatus.Quarantined, CodingTaskStatus.Failed],
        // POST /promote; manual discard.
        [CodingTaskStatus.Quarantined] = [CodingTaskStatus.PromotionPending, CodingTaskStatus.Discarded],
        // approve (hash ok); deny or expiry resolve back to Quarantined.
        [CodingTaskStatus.PromotionPending] = [CodingTaskStatus.Adopted, CodingTaskStatus.Quarantined],
    };

    public static bool IsAllowed(CodingTaskStatus from, CodingTaskStatus to) =>
        Enum.IsDefined(to) && Edges.TryGetValue(from, out var targets) && Array.IndexOf(targets, to) >= 0;

    /// <summary>True when no edge leaves <paramref name="status"/>: the task is finished and will never change status again.</summary>
    public static bool IsTerminal(CodingTaskStatus status) => Enum.IsDefined(status) && !Edges.ContainsKey(status);

    /// <summary>The terminal statuses (retention only ever deletes tasks in one of these).</summary>
    public static IReadOnlyList<CodingTaskStatus> TerminalStatuses { get; } =
        Enum.GetValues<CodingTaskStatus>().Where(IsTerminal).ToArray();
}

/// <summary>
/// On-disk layout of coding tasks. The clones live in <see cref="Root"/> = <c>&lt;work&gt;/coding-tasks</c>, a work root
/// that is deliberately OUTSIDE the assistant data directory: the inline Claude Code policy denies reads of the whole
/// data directory, so a clone below it would be unusable for the agent (real PC test 2026-10-14, <c>patch_empty</c>).
/// The quarantine stays under the data directory, where Claude Code never reads. Root is also disjoint from
/// <see cref="AssistantDataPaths.MissionsDirectory"/>, so the missions' orphan reconciliation never touches
/// these clones (and vice versa). Construction fails closed if the configuration makes any of these overlap.
/// </summary>
public sealed class CodingTaskPaths
{
    private readonly string _quarantineRoot;

    public CodingTaskPaths(AssistantDataPaths paths)
        : this(paths, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
    {
    }

    /// <param name="paths">Data, missions and coding work directories.</param>
    /// <param name="userProfile">The profile whose <c>.claude</c> and <c>.ssh</c> folders the policy denies (tests substitute it).</param>
    internal CodingTaskPaths(AssistantDataPaths paths, string? userProfile)
    {
        ArgumentNullException.ThrowIfNull(paths);

        DataDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths.RootDirectory));
        WorkDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths.CodingWorkDirectory));
        Root = Path.Combine(WorkDirectory, "coding-tasks");
        _quarantineRoot = Path.Combine(DataDirectory, "quarantine", "coding-tasks");

        if (string.Equals(Path.GetPathRoot(WorkDirectory), WorkDirectory, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The coding work directory must not be a filesystem root; configure {AssistantDataPaths.CodingWorkDirectoryVariable}.");
        }

        // Both directions: the data directory is denied to Claude Code, so a clone can be neither inside it nor contain it.
        if (IsSameOrUnder(WorkDirectory, DataDirectory) || IsSameOrUnder(DataDirectory, WorkDirectory))
        {
            throw new InvalidOperationException(
                $"The coding work directory overlaps the assistant data directory; configure {AssistantDataPaths.CodingWorkDirectoryVariable} outside it.");
        }

        // The folders the policy denies for reads (BaseDeny in ClaudeCodeInvocation): a clone there would be unusable.
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            foreach (var denied in new[] { ".claude", ".ssh" })
            {
                if (IsSameOrUnder(WorkDirectory, Path.Combine(userProfile, denied)))
                {
                    throw new InvalidOperationException(
                        $"The coding work directory is inside ~/{denied}, which the Claude Code policy denies; configure {AssistantDataPaths.CodingWorkDirectoryVariable} elsewhere.");
                }
            }
        }

        // Both directions: the coding-task roots under the missions root, or the missions root under a coding-task root.
        var missions = Path.GetFullPath(paths.MissionsDirectory);
        if (IsSameOrUnder(WorkDirectory, missions) || IsSameOrUnder(_quarantineRoot, missions)
            || IsSameOrUnder(missions, WorkDirectory) || IsSameOrUnder(missions, _quarantineRoot))
        {
            throw new InvalidOperationException(
                "The missions directory overlaps the coding-task directories; configure RYZHUK_ASSISTANT_MISSIONS_DIR outside the assistant data directory and the coding work directory.");
        }
    }

    /// <summary>The assistant data directory: the anchor of the link checks for everything in the quarantine.</summary>
    public string DataDirectory { get; }

    /// <summary>The coding work root: the anchor of the link checks for everything in <see cref="Root"/>.</summary>
    public string WorkDirectory { get; }

    /// <summary><c>&lt;work&gt;/coding-tasks</c>.</summary>
    public string Root { get; }

    /// <summary><c>&lt;data&gt;/quarantine/coding-tasks</c>: the parent of every <see cref="QuarantineDir"/>.</summary>
    public string QuarantineRoot => _quarantineRoot;

    /// <summary>
    /// True when <see cref="Root"/> is its own real path, i.e. neither it nor any ancestor (the work directory included) is a
    /// link. The ancestor walk of the readers starts below <see cref="WorkDirectory"/>, so the anchor itself is checked here.
    /// Fail closed: an unresolvable path counts as linked.
    /// </summary>
    public bool IsRootLinkFree() => IsOwnRealPath(Root);

    /// <summary>Same check for <see cref="QuarantineRoot"/> (neither it nor any ancestor, the data directory included, is a link).</summary>
    public bool IsQuarantineRootLinkFree() => IsOwnRealPath(QuarantineRoot);

    private static bool IsOwnRealPath(string path)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return PathScope.TryResolveRealPath(root, out var realRoot)
            && string.Equals(
                Path.TrimEndingDirectorySeparator(realRoot),
                root,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary><c>&lt;work&gt;/coding-tasks/&lt;id&gt;</c>.</summary>
    public string TaskRoot(string id) => Path.Combine(Root, RequireValid(id));

    /// <summary><c>&lt;data&gt;/quarantine/coding-tasks/&lt;id&gt;</c>.</summary>
    public string QuarantineDir(string id) => Path.Combine(_quarantineRoot, RequireValid(id));

    private static string RequireValid(string id) =>
        CodingTaskIds.IsValid(id) ? id : throw new ArgumentException("Invalid coding task id.", nameof(id));

    private static bool IsSameOrUnder(string path, string directory)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var parent = Path.TrimEndingDirectorySeparator(directory);
        return full.Equals(parent, comparison)
            || full.StartsWith(parent + Path.DirectorySeparatorChar, comparison);
    }
}
