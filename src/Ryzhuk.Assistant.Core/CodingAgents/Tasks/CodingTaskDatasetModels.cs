using System.Globalization;
using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>Labels of the TASK-029 dataset. <c>approved</c> = Adopted; <c>rejected</c> = Denied or Discarded (the owner said no).</summary>
public static class CodingTaskDatasetLabels
{
    public const string Approved = "approved";
    public const string Rejected = "rejected";
}

/// <summary>
/// Validated query of <see cref="CodingTaskDatasetExporter"/>. <see cref="Label"/> is null for "both labels"; <see cref="Since"/>
/// (inclusive) and <see cref="Until"/> (exclusive) bound the creation time of the task.
/// </summary>
public sealed record CodingTaskDatasetQuery(string? Label, DateTimeOffset? Since, DateTimeOffset? Until, int Limit)
{
    public const int DefaultLimit = 1000;
    public const int MaxLimit = 10_000;

    /// <summary>
    /// Parses the raw query-string values. A missing value takes its default; an unknown label, an unparsable instant or limit,
    /// a limit below 1 or <c>since &gt;= until</c> is refused (false). A limit above <see cref="MaxLimit"/> is capped.
    /// </summary>
    public static bool TryParse(string? label, string? since, string? until, string? limit, out CodingTaskDatasetQuery query)
    {
        query = new CodingTaskDatasetQuery(null, null, null, DefaultLimit);
        string? parsedLabel = null;
        if (!string.IsNullOrEmpty(label))
        {
            if (label is not (CodingTaskDatasetLabels.Approved or CodingTaskDatasetLabels.Rejected))
            {
                return false;
            }

            parsedLabel = label;
        }

        if (!TryParseInstant(since, out var from) || !TryParseInstant(until, out var to))
        {
            return false;
        }

        if (from is { } start && to is { } end && start >= end)
        {
            return false;
        }

        var parsedLimit = DefaultLimit;
        if (!string.IsNullOrEmpty(limit))
        {
            if (!int.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out parsedLimit) || parsedLimit < 1)
            {
                return false;
            }

            parsedLimit = Math.Min(parsedLimit, MaxLimit);
        }

        query = new CodingTaskDatasetQuery(parsedLabel, from, to, parsedLimit);
        return true;
    }

    /// <summary>The only accepted shapes: ISO-8601 date, or date-time with seconds, optional fraction and <c>Z</c>, an offset or nothing (UTC).</summary>
    private static readonly string[] InstantFormats =
    [
        "yyyy-MM-dd",
        "yyyy-MM-dd'T'HH:mm:ss",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF",
        "yyyy-MM-dd'T'HH:mm:ss'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
        "yyyy-MM-dd'T'HH:mm:sszzz",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz",
    ];

    /// <summary>ISO-8601 only (<see cref="InstantFormats"/>); a value without an offset is read as UTC. Absent = no bound.</summary>
    private static bool TryParseInstant(string? text, out DateTimeOffset? value)
    {
        value = null;
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        if (!DateTimeOffset.TryParseExact(
                text, InstantFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
        {
            return false;
        }

        value = parsed;
        return true;
    }
}

/// <summary>What one export wrote. Counts and the SHA-256 of the whole body only: never any content.</summary>
public sealed record CodingTaskDatasetSummary(
    int Count,
    int ApprovedCount,
    int RejectedCount,
    int OmittedPromptCount,
    int RedactionFailedCount,
    string Sha256);

/// <summary>
/// One line of the dataset (<c>rz.data.coding_task_example</c> 1.0). An explicit allow-list: <see cref="CodingTaskRecord"/> is never
/// serialized directly, so a field added to the task later cannot leak into the export. No host path, token, approval id or
/// worktree path exists in this shape. Every <c>*_omitted</c> and <c>patch_truncated</c> member is written only when it applies.
/// </summary>
public sealed record CodingTaskDatasetExample
{
    public const string SchemaName = "rz.data.coding_task_example";
    public const string SchemaVersion = "1.0";

    /// <summary>Reasons of the <c>*_omitted</c> members.</summary>
    public static class OmittedReasons
    {
        public const string NotApproved = "not_approved";
        public const string RedactionFailed = "redaction_failed";
        public const string Unavailable = "unavailable";
    }

    [JsonPropertyName("schema")]
    public string Schema { get; init; } = SchemaName;

    [JsonPropertyName("schema_version")]
    public string SchemaVersionValue { get; init; } = SchemaVersion;

    [JsonPropertyName("task_id")]
    public required string TaskId { get; init; }

    [JsonPropertyName("label")]
    public required string Label { get; init; }

    [JsonPropertyName("status")]
    public required string Status { get; init; }

    [JsonPropertyName("created_at")]
    public required string CreatedAt { get; init; }

    [JsonPropertyName("updated_at")]
    public required string UpdatedAt { get; init; }

    [JsonPropertyName("agent")]
    public required string Agent { get; init; }

    /// <summary>Redacted prompt; null (with <see cref="PromptOmitted"/>) unless the owner approved the run of this exact task.</summary>
    [JsonPropertyName("prompt")]
    public string? Prompt { get; init; }

    [JsonPropertyName("prompt_omitted")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PromptOmitted { get; init; }

    [JsonPropertyName("result_excerpt")]
    public string? ResultExcerpt { get; init; }

    [JsonPropertyName("result_excerpt_omitted")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ResultExcerptOmitted { get; init; }

    /// <summary>Redacted patch, at most <see cref="CodingTaskDatasetExporter.MaxPatchBytes"/> UTF-8 bytes.</summary>
    [JsonPropertyName("patch")]
    public string? Patch { get; init; }

    [JsonPropertyName("patch_omitted")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PatchOmitted { get; init; }

    [JsonPropertyName("patch_truncated")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? PatchTruncated { get; init; }

    /// <summary>SHA-256 of the ORIGINAL patch as stored (before redaction and truncation).</summary>
    [JsonPropertyName("patch_sha256")]
    public string? PatchSha256 { get; init; }

    [JsonPropertyName("files_changed")]
    public int? FilesChanged { get; init; }

    [JsonPropertyName("duration_ms")]
    public long? DurationMs { get; init; }

    [JsonPropertyName("estimated_cost_usd")]
    public decimal? EstimatedCostUsd { get; init; }

    [JsonPropertyName("error_code")]
    public string? ErrorCode { get; init; }

    [JsonPropertyName("prior_failures")]
    public required IReadOnlyList<CodingTaskDatasetPriorFailure> PriorFailures { get; init; }
}

/// <summary>A remembered failure of the same repository: its code and the redacted message (null when redaction failed).</summary>
public sealed record CodingTaskDatasetPriorFailure(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string? Message);
