using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Core.AgentActivity;

/// <summary>What an agent did, classified from a transcript tool call.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ActionKind>))]
public enum ActionKind
{
    [JsonStringEnumMemberName("file_edit")]
    FileEdit,

    [JsonStringEnumMemberName("file_create")]
    FileCreate,

    [JsonStringEnumMemberName("command")]
    Command,

    [JsonStringEnumMemberName("agent_spawn")]
    AgentSpawn,

    [JsonStringEnumMemberName("message")]
    Message,

    [JsonStringEnumMemberName("commit")]
    Commit,

    [JsonStringEnumMemberName("other_tool")]
    OtherTool
}

/// <summary>How an agent run ended. Phase 1 never emits <see cref="Error"/> (see the plan's deviation 4).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RunOutcome>))]
public enum RunOutcome
{
    [JsonStringEnumMemberName("completed")]
    Completed,

    [JsonStringEnumMemberName("stopped_by_user")]
    StoppedByUser,

    [JsonStringEnumMemberName("error")]
    Error,

    [JsonStringEnumMemberName("running")]
    Running,

    [JsonStringEnumMemberName("unknown")]
    Unknown
}

/// <summary>Where a cost figure comes from. Serialized with hyphens, as the spec writes them.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CostSource>))]
public enum CostSource
{
    [JsonStringEnumMemberName("estimated-price-list")]
    EstimatedPriceList,

    [JsonStringEnumMemberName("otel-official")]
    OtelOfficial,

    [JsonStringEnumMemberName("unknown")]
    Unknown
}

/// <summary>Why a transcript line or file was not (fully) ingested. Counted, never stored verbatim.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<IngestIssueKind>))]
public enum IngestIssueKind
{
    [JsonStringEnumMemberName("unparsed_line")]
    UnparsedLine,

    [JsonStringEnumMemberName("unknown_version")]
    UnknownVersion,

    [JsonStringEnumMemberName("file_too_large")]
    FileTooLarge,

    [JsonStringEnumMemberName("line_too_long")]
    LineTooLong,

    [JsonStringEnumMemberName("link_skipped")]
    LinkSkipped,

    /// <summary>A whole file or folder was skipped (unusable name, unreadable, or its batch could not be stored).</summary>
    [JsonStringEnumMemberName("skipped_file")]
    SkippedFile,

    [JsonStringEnumMemberName("rejected_payload")]
    RejectedPayload
}

/// <summary>State of the transcript scanner.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ScanState>))]
public enum ScanState
{
    [JsonStringEnumMemberName("idle")]
    Idle,

    [JsonStringEnumMemberName("running")]
    Running,

    [JsonStringEnumMemberName("completed")]
    Completed,

    [JsonStringEnumMemberName("partial")]
    Partial,

    [JsonStringEnumMemberName("failed")]
    Failed
}

/// <summary>Token counts of one API call. A null field is unknown, never zero. <see cref="Thinking"/> is a detail of <see cref="Output"/>, not an extra billed component.</summary>
public sealed record TokenUsage(
    long? Input,
    long? Output,
    [property: JsonPropertyName("cache_write_5m")] long? CacheWrite5m,
    [property: JsonPropertyName("cache_write_1h")] long? CacheWrite1h,
    long? CacheRead,
    long? Thinking);

/// <summary>One deduplicated API call (keyed by <see cref="MessageId"/>) made by a run.</summary>
public sealed record ApiCallRecord(string MessageId, string RunId, string? Model, DateTimeOffset At, TokenUsage Usage);

/// <summary>One classified tool call. <see cref="Target"/> is a repository-relative path or the "(fuori dal repo)" marker, never an absolute path.</summary>
public sealed record ActionRecord(
    string Id,
    string RunId,
    DateTimeOffset At,
    ActionKind Kind,
    string ToolName,
    string? Target,
    int? LinesAdded,
    int? LinesRemoved,
    string? CommitSha);

/// <summary>Information learned from a tool result that refines an earlier <see cref="ActionRecord"/> with the same tool-use id.</summary>
public sealed record ActionResultUpdate(string ToolUseId, ActionKind? Kind, int? LinesAdded, int? LinesRemoved, string? CommitSha);

/// <summary>Session-level facts seen while parsing one transcript.</summary>
public sealed record SessionObservation(
    string SessionId,
    string ProjectLabel,
    string? GitBranch,
    string? ClientVersion,
    DateTimeOffset? FirstAt,
    DateTimeOffset? LastAt);

/// <summary>
/// Agent-run facts seen while parsing one transcript. A run with no matching parent action is shown as a root.
/// <see cref="GitBranch"/> is the last branch seen in this run's own lines; it decides the run's task (null: the run inherits its session's branch).
/// </summary>
public sealed record RunObservation(
    string RunId,
    string SessionId,
    string AgentType,
    string? Description,
    string? ParentToolUseId,
    string? Model,
    DateTimeOffset? FirstAt,
    DateTimeOffset? LastAt,
    RunOutcome Outcome,
    string? GitBranch = null);

/// <summary>Aggregated count of one kind of ingest problem for a source and client version.</summary>
public sealed record IngestIssue(string Source, string? ClientVersion, IngestIssueKind Kind, int Count);

/// <summary>Everything the parser extracted from the new bytes of one transcript.</summary>
public sealed record TranscriptBatch(
    IReadOnlyList<ApiCallRecord> ApiCalls,
    IReadOnlyList<ActionRecord> Actions,
    IReadOnlyList<ActionResultUpdate> ResultUpdates,
    SessionObservation? Session,
    RunObservation? Run,
    IReadOnlyList<IngestIssue> Issues);

/// <summary>Progress and outcome of the latest scan, shown by the panel.</summary>
public sealed record ScanStatus(
    ScanState State,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    int FilesScanned,
    int FilesSkipped,
    int LinesUnparsed,
    string? Message);
