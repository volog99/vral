using System.Globalization;
using System.Text;

namespace Ryzhuk.Assistant.Core.Executors;

/// <summary>What an executor can be asked to do. A package asks for exactly one flag; an executor may offer several.</summary>
[Flags]
public enum ExecutorCapabilities
{
    None = 0,
    Code = 1,
    Research = 2,
    Writing = 4,
    Planning = 8,
    Review = 16,
}

/// <summary>How the work reaches the executor.</summary>
public enum ExecutorKind
{
    /// <summary>The paid model behind Ryzhuk OS (<c>StrongModelGateway</c>).</summary>
    Gateway,

    /// <summary>A coding CLI run by the existing sandboxed coding-task runner.</summary>
    CodingCli,

    /// <summary>A provider HTTP API reached with a key from the credential store.</summary>
    Api,
}

public enum ExecutorCostModel
{
    /// <summary>Covered by a subscription: no per-run charge to book.</summary>
    Subscription,

    /// <summary>Every run costs money: it is checked against the owner's limits and booked in the budget.</summary>
    PerUse,
}

/// <summary>Whether an executor can take work now and, if not, why (Italian, safe to show: never a key, path or provider message).</summary>
public sealed record ExecutorAvailability(bool IsAvailable, string? Reason)
{
    public static ExecutorAvailability Yes { get; } = new(true, null);

    public static ExecutorAvailability No(string reason) => new(false, reason);
}

/// <summary>What one run may use: money, turns and wall-clock time. Checked against the executor's estimate before anything starts.</summary>
public sealed record TaskBudget(decimal MaxEur, int MaxTurns, TimeSpan MaxDuration)
{
    /// <summary>25 cents, 20 turns, 10 minutes: enough for one default API run, small enough that a mistake stays cheap.</summary>
    public static TaskBudget Default { get; } = new(0.25m, 20, TimeSpan.FromMinutes(10));
}

/// <summary>
/// The brief the local brain hands to an executor (EXEC1a): the goal, the minimal memory the executor needs, how success is judged,
/// the budget and the shape of the answer. Plain text only; <see cref="TaskPackageValidator"/> bounds every part.
/// </summary>
public sealed record TaskPackage(
    ExecutorCapabilities Capability,
    string Goal,
    string MemoryContext,
    string SuccessCriteria,
    TaskBudget Budget,
    string ResultSchema)
{
    /// <summary>
    /// OBS1c: the caller declares that running this package again gives an equivalent answer and changes nothing outside (research,
    /// a summary). Only then may <see cref="ExecutionService"/> reuse an earlier answer. Defaults to false; a step with an external
    /// effect is never reused whatever this says.
    /// </summary>
    public bool Idempotent { get; init; }

    /// <summary>
    /// TASK-046a: the goal this work belongs to, for the agent-message registry only. Never part of <see cref="RenderPrompt"/> or
    /// <see cref="TextParts"/> (the executor must not see it); omitted from the JSON when null so an approval binding hash computed
    /// before these fields existed still matches.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ProjectId { get; init; }

    /// <summary>TASK-046a: the goal activity this work belongs to; same rules as <see cref="ProjectId"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ActivityId { get; init; }

    /// <summary>
    /// EXEC2c: the caller declares the job non-urgent. An executor with a batch API (<see cref="IBatchExecutor"/>) then takes it as a batch at a
    /// lower price and the answer arrives later (the run is <c>Submitted</c> until the background job completes it); any other executor runs it now.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Deferrable { get; init; }

    /// <summary>EXEC2c: the mission to resume with the answer of a deferred run (queued as a labelled, untrusted sub-task). Null = nobody is resumed. Both EXEC2c fields are left out of the JSON at their default so an approval bound before them keeps its hash.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ResumeMissionId { get; init; }

    /// <summary>
    /// EXEC2c: the prompt split for providers with prompt caching: the context (owner rules and memory: the part that stays the same from call to call)
    /// first, then the task. The context is empty when the package has none.
    /// </summary>
    public (string Context, string Task) RenderParts()
    {
        var task = new StringBuilder();
        task.Append("Obiettivo:\n").Append(Goal).Append("\n\n");
        task.Append("Criteri di successo:\n").Append(SuccessCriteria).Append("\n\n");
        task.Append("Formato del risultato:\n").Append(ResultSchema).Append('\n');
        task.Append(string.Create(CultureInfo.InvariantCulture, $"\nLimiti: al massimo {Budget.MaxTurns} passaggi."));
        return (MemoryContext.Length > 0 ? "Contesto:\n" + MemoryContext : "", task.ToString());
    }

    /// <summary>The one prompt every executor sends (an API) or submits (a coding CLI). Headings are Italian like the rest of the product.</summary>
    public string RenderPrompt()
    {
        var text = new StringBuilder();
        text.Append("Obiettivo:\n").Append(Goal).Append("\n\n");
        if (MemoryContext.Length > 0)
        {
            text.Append("Contesto:\n").Append(MemoryContext).Append("\n\n");
        }

        text.Append("Criteri di successo:\n").Append(SuccessCriteria).Append("\n\n");
        text.Append("Formato del risultato:\n").Append(ResultSchema).Append('\n');
        text.Append(string.Create(CultureInfo.InvariantCulture, $"\nLimiti: al massimo {Budget.MaxTurns} passaggi."));
        return text.ToString();
    }

    /// <summary>Every text part, for checks that must look at all of them (a secret must be in none).</summary>
    public IEnumerable<string> TextParts()
    {
        yield return Goal;
        yield return MemoryContext;
        yield return SuccessCriteria;
        yield return ResultSchema;
    }
}

/// <summary>Bounds and character rules of a <see cref="TaskPackage"/>; the sum of the caps stays under the 20000-character coding-task prompt limit.</summary>
public static class TaskPackageValidator
{
    public const int MaxGoalChars = 8000;
    public const int MaxMemoryChars = 6000;
    public const int MaxCriteriaChars = 2000;
    public const int MaxSchemaChars = 2000;
    public const decimal MaxEurLimit = 1000m;
    public const int MaxTurnsLimit = 200;
    public static readonly TimeSpan MaxDurationLimit = TimeSpan.FromHours(2);

    public static bool TryValidate(TaskPackage? package, out string error)
    {
        error = "";
        if (package is null)
        {
            error = "pacchetto mancante";
            return false;
        }

        if (!IsSingleKnownFlag(package.Capability))
        {
            error = "capacità non valida: serve esattamente una";
            return false;
        }

        if (package.Budget is null)
        {
            error = "budget mancante";
            return false;
        }

        var budget = package.Budget;
        if (budget.MaxEur <= 0m || budget.MaxEur > MaxEurLimit
            || budget.MaxTurns is < 1 or > MaxTurnsLimit
            || budget.MaxDuration <= TimeSpan.Zero || budget.MaxDuration > MaxDurationLimit)
        {
            error = "budget fuori dai limiti";
            return false;
        }

        // TASK-046b: the registry ids are only ever written by the orchestrator; anything else in them is refused before any executor.
        if ((package.ProjectId is not null && !IsGoalId(package.ProjectId)) || (package.ActivityId is not null && !IsActivityId(package.ActivityId)))
        {
            error = "identificativo di obiettivo o attività non valido";
            return false;
        }

        // EXEC2: the mission a deferred answer resumes is named by the caller; its form is fixed here, its existence is checked by ExecutionService.
        if (package.ResumeMissionId is not null && !IsMissionId(package.ResumeMissionId))
        {
            error = "identificativo di missione non valido";
            return false;
        }

        return CheckText(package.Goal, MaxGoalChars, required: true, "obiettivo", out error)
            && CheckText(package.MemoryContext, MaxMemoryChars, required: false, "contesto", out error)
            && CheckText(package.SuccessCriteria, MaxCriteriaChars, required: false, "criteri di successo", out error)
            && CheckText(package.ResultSchema, MaxSchemaChars, required: false, "formato del risultato", out error);
    }

    /// <summary>"gol-" + 12 lowercase hex digits (what <c>GoalStore.NewGoalId</c> makes); nothing else, not even a trailing newline.</summary>
    public static bool IsGoalId(string? value) => IsPrefixedHexId(value, "gol-");

    /// <summary>"act-" + 12 lowercase hex digits (what <c>GoalStore.NewActivityId</c> makes).</summary>
    public static bool IsActivityId(string? value) => IsPrefixedHexId(value, "act-");

    /// <summary>"run-" + 12 lowercase hex digits (what <c>ExecutionStore.NewRunId</c> makes).</summary>
    public static bool IsRunId(string? value) => IsPrefixedHexId(value, "run-");

    /// <summary>"mission-" + 12 lowercase hex digits (what <c>MissionService</c> makes).</summary>
    public static bool IsMissionId(string? value) => IsPrefixedHexId(value, "mission-");

    private static bool IsPrefixedHexId(string? value, string prefix)
    {
        if (value is null || value.Length != prefix.Length + 12 || !value.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        for (var i = prefix.Length; i < value.Length; i++)
        {
            if (value[i] is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSingleKnownFlag(ExecutorCapabilities capability) =>
        capability is ExecutorCapabilities.Code or ExecutorCapabilities.Research or ExecutorCapabilities.Writing or ExecutorCapabilities.Planning or ExecutorCapabilities.Review;

    private static bool CheckText(string? text, int max, bool required, string name, out string error)
    {
        error = "";
        if (text is null)
        {
            error = $"{name} mancante";
            return false;
        }

        if (required && string.IsNullOrWhiteSpace(text))
        {
            error = $"{name} vuoto";
            return false;
        }

        if (text.Length > max)
        {
            error = $"{name} troppo lungo (massimo {max} caratteri)";
            return false;
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
                continue;
            }

            if (char.IsSurrogate(c) || (char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            {
                error = $"{name} contiene caratteri non ammessi";
                return false;
            }
        }

        return true;
    }
}

public enum ExecutionStatus
{
    /// <summary>The executor finished and returned its output.</summary>
    Completed,

    /// <summary>The work was handed to another queue (a coding task) that has its own approval and lifecycle.</summary>
    Submitted,

    /// <summary>The owner must approve first; nothing ran and nothing was spent.</summary>
    ApprovalRequired,

    /// <summary>A gate said no (policy, budget, availability, input). Nothing ran and nothing was spent.</summary>
    Refused,

    /// <summary>The run started and failed.</summary>
    Failed,
}

/// <summary>The brain's judgment of a result, filled in after the fact.</summary>
public enum ExecutionVerdict
{
    Unverified,
    Accepted,
    Rejected,
}

/// <summary>Everything an executor knows about the run it is part of: the audit actor label of whoever started it. The key of an API is never here.</summary>
public sealed record ExecutorRunContext(string RunId, string CorrelationId, decimal ApprovedEur, string Actor = "owner");

/// <summary>
/// What an executor hands back. <see cref="SpendBooked"/> is true only when the executor already booked its cost in the budget (the
/// Ryzhuk OS gateway does); otherwise <see cref="ExecutionService"/> books <see cref="CostEur"/> once, right after the call.
/// <see cref="SpendUnknown"/> means the request may have reached a paid provider without an answer: nothing can be booked, but the
/// owner must be able to see that a charge may exist.
/// </summary>
public sealed record ExecutorOutput(
    ExecutionStatus Status,
    string ReasonCode,
    string Text,
    decimal CostEur,
    bool SpendBooked = false,
    string? ExternalRef = null,
    string? ApprovalId = null,
    bool SpendUnknown = false,
    long? InputTokens = null,
    long? OutputTokens = null,
    long? CacheWriteTokens = null,
    long? CacheReadTokens = null)
{
    public static ExecutorOutput Done(string text, decimal costEur, bool spendBooked = false, long? inputTokens = null, long? outputTokens = null, long? cacheWriteTokens = null, long? cacheReadTokens = null) =>
        new(ExecutionStatus.Completed, "ok", text, costEur, spendBooked, InputTokens: inputTokens, OutputTokens: outputTokens, CacheWriteTokens: cacheWriteTokens, CacheReadTokens: cacheReadTokens);

    public static ExecutorOutput Fail(string reasonCode, decimal costEur = 0m, bool spendBooked = false, bool spendUnknown = false) =>
        new(ExecutionStatus.Failed, reasonCode, "", costEur, spendBooked, SpendUnknown: spendUnknown);
}

/// <summary>
/// The record of one run: ids, status and cost only. The output text lives in an artifact (<see cref="ArtifactId"/>), never here and
/// never in the audit.
/// </summary>
public sealed record ExecutionResult(
    string RunId,
    string ExecutorId,
    ExecutionStatus Status,
    string ReasonCode,
    decimal CostEur,
    string? ArtifactId,
    string? ExternalRef,
    string? ApprovalId,
    ExecutionVerdict Verdict,
    DateTimeOffset CreatedAt)
{
    /// <summary>EXEC2 review: the run failed and its provider may have charged it without telling (nothing booked). In-memory only, never stored or serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool SpendUnknown { get; init; }

    /// <summary>EXEC2 review: what the whole chain behind this result cost or may have cost (<see cref="ExecutionService.RunBestAsync"/>); 0 for any other result. In-memory only.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal ChainCostEur { get; init; }
}

/// <summary>One executor as the panel shows it. Never carries a key or anything derived from one. <c>CostToDateEur</c> is only what runs through the executors cost (for Ryzhuk OS it is not the total: chat calls are booked in the budget on their own).</summary>
public sealed record ExecutorStatus(
    string Id,
    string DisplayName,
    ExecutorKind Kind,
    ExecutorCapabilities Capabilities,
    ExecutorCostModel CostModel,
    bool IsAvailable,
    string? Reason,
    int RunCount,
    decimal CostToDateEur);

/// <summary>Settings of the executors (section <c>Executors</c>). The defaults are the production values.</summary>
public sealed class ExecutorOptions
{
    public const string SectionName = "Executors";

    public string AnthropicModel { get; set; } = "claude-sonnet-5-5";

    public string OpenAiModel { get; set; } = "gpt-5";

    /// <summary>Output cap sent to the provider; also bounds what one run can cost.</summary>
    public int MaxOutputTokens { get; set; } = 4096;

    /// <summary>What one API run is expected to cost: checked against the package budget and the owner's limits before the call.</summary>
    public decimal EstimatedApiRunEur { get; set; } = 0.10m;

    /// <summary>Converts a price-list estimate (USD) to euro when the provider reports token usage.</summary>
    public decimal UsdToEurRate { get; set; } = 1.0m;

    /// <summary>The provider text kept in the artifact is cut to this many characters.</summary>
    public int MaxResponseChars { get; set; } = 200_000;

    /// <summary>How long a coding-CLI availability probe is reused.</summary>
    public TimeSpan CliStatusCacheDuration { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>EXEC2c: how often the background job asks the provider whether a deferred (batch) run has ended. Shipped default; the owner may change it.</summary>
    public TimeSpan DeferredPollInterval { get; set; } = TimeSpan.FromMinutes(2);

    public void Validate()
    {
        if (DeferredPollInterval <= TimeSpan.Zero)
        {
            throw new InvalidOperationException("Executors: DeferredPollInterval must be positive.");
        }

        if (!IsModelId(AnthropicModel) || !IsModelId(OpenAiModel))
        {
            throw new InvalidOperationException("Executors: model ids must be non-empty, without spaces or control characters.");
        }

        if (MaxOutputTokens is < 1 or > 128_000)
        {
            throw new InvalidOperationException("Executors: MaxOutputTokens must be between 1 and 128000.");
        }

        if (EstimatedApiRunEur <= 0m || EstimatedApiRunEur > TaskPackageValidator.MaxEurLimit)
        {
            throw new InvalidOperationException("Executors: EstimatedApiRunEur must be positive.");
        }

        if (UsdToEurRate <= 0m)
        {
            throw new InvalidOperationException("Executors: UsdToEurRate must be positive.");
        }

        if (MaxResponseChars < 1)
        {
            throw new InvalidOperationException("Executors: MaxResponseChars must be positive.");
        }

        if (CliStatusCacheDuration < TimeSpan.Zero)
        {
            throw new InvalidOperationException("Executors: CliStatusCacheDuration cannot be negative.");
        }
    }

    private static bool IsModelId(string? id) => !string.IsNullOrWhiteSpace(id) && id.All(c => !char.IsWhiteSpace(c) && !char.IsControl(c));
}
