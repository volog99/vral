using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Core.AgentActivity;

/// <summary>Where the scanner stopped reading one transcript. <see cref="Offset"/> is the first byte not yet consumed.</summary>
public sealed record ScannedFileState(string RelativePath, long Length, DateTimeOffset LastWriteUtc, long Offset);

/// <summary>Summed token counts. A null field means no call reported it (unknown, never zero). Cache writes add the 5-minute and 1-hour buckets.</summary>
public sealed record TokenTotals(long? Input, long? Output, long? CacheWrite, long? CacheRead);

/// <summary>Estimated cost. <see cref="EstimatedUsd"/> sums the priced calls only and is null when none was priced.</summary>
public sealed record CostTotal(decimal? EstimatedUsd, int CallsWithoutPrice, string? PriceListVersion);

public sealed record RunItem(
    string Id,
    string? ParentRunId,
    string AgentType,
    string? Description,
    string? Model,
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt,
    long? DurationMs,
    RunOutcome Outcome,
    int FilesChanged,
    TokenTotals Tokens,
    CostTotal Cost);

/// <summary>Activity of one task. A null <see cref="TaskId"/> is the "non collegato" group (runs whose branch is not a task branch).</summary>
public sealed record TaskActivity(
    string? TaskId,
    int RunCount,
    DateTimeOffset? FirstAt,
    DateTimeOffset? LastAt,
    TokenTotals Tokens,
    CostTotal Cost,
    IReadOnlyList<RunItem> Runs);

public sealed record AgentTypeTotal(string AgentType, int Runs, TokenTotals Tokens, CostTotal Cost, long? AvgDurationMs, int StoppedByUser);

public sealed record SourceStatus(
    ScanStatus? LastScan,
    string PriceListVersion,
    DateOnly PriceListValidFrom,
    string? PriceListError,
    IReadOnlyList<IngestIssue> RecentIssues);

public sealed record TaskActivityReport(
    IReadOnlyList<TaskActivity> Tasks,
    IReadOnlyList<AgentTypeTotal> ByAgentType,
    TokenTotals Tokens,
    CostTotal Cost,
    SourceStatus Sources);

/// <summary>A token counter summed over the calls that reported it. <see cref="Total"/> is null (never 0) when <see cref="KnownCalls"/> is 0.</summary>
public sealed record TokenSum([property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? Total, int KnownCalls);

/// <summary>Per-counter token sums of a set of calls. Each counter has its own known-call count because providers report them independently.</summary>
public sealed record ModelTokens(
    TokenSum Input,
    TokenSum Output,
    [property: JsonPropertyName("cache_write_5m")] TokenSum CacheWrite5m,
    [property: JsonPropertyName("cache_write_1h")] TokenSum CacheWrite1h,
    TokenSum CacheRead,
    TokenSum Thinking);

/// <summary>
/// Estimated cost of a set of calls. <see cref="EstimatedUsd"/> sums the priced calls only (null when none was priced), so
/// <see cref="CostKnownCalls"/> against the call count shows how complete it is. <see cref="PriceListVersions"/> are those of the priced calls.
/// </summary>
public sealed record ModelCost([property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] decimal? EstimatedUsd, int CostKnownCalls, IReadOnlyList<string> CostSources, IReadOnlyList<string> PriceListVersions);

/// <summary>
/// Wall-clock duration of whole runs (started to ended), never of single calls. Only runs with both timestamps count.
/// The percentiles are nearest-rank over those runs; every field but <see cref="Count"/> is null when <see cref="Count"/> is 0.
/// </summary>
public sealed record RunDurationStats(
    int Count,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? Avg,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? P50,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? P95,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? Max);

/// <summary>Reserved for per-call latency. Nothing records it today, so <see cref="ModelActivity.LatencyPerCall"/> is always null.</summary>
public sealed record CallLatencyStats(long? Avg, long? P50, long? P95);

/// <summary>
/// Activity of one model (<see cref="Model"/> is null on the totals row). A run that used several models is counted, with its whole
/// duration, under each of them; the totals row counts every run once.
/// Unknown values are serialized as explicit nulls (not omitted, unlike the other reports) so "not known" is visible to the reader.
/// </summary>
public sealed record ModelActivity(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Model,
    int ApiCalls,
    int Runs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? LastCallAt,
    ModelTokens Tokens,
    ModelCost Cost,
    RunDurationStats RunDurationMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] CallLatencyStats? LatencyPerCall,
    string LatencySource);

/// <summary>Models of the requested range, newest activity first, and the row summed across them.</summary>
public sealed record ModelActivityReport(IReadOnlyList<ModelActivity> Models, ModelActivity Totals);

/// <summary>Reduced local store of agent activity. Holds counts, ids and sanitized labels only, never message text, commands or file contents.</summary>
public interface IAgentActivityStore
{
    ScannedFileState? GetFileState(string relativePath);

    /// <summary>Merges one parsed batch and the new file state in a single transaction. Idempotent: re-applying the same batch changes nothing.</summary>
    void ApplyBatch(TranscriptBatch batch, ScannedFileState newState, AgentPriceList prices);

    void RecordIssues(IReadOnlyList<IngestIssue> issues, DateTimeOffset at);

    /// <summary>Resolves every run's parent from the tool-use ids of recorded spawns; a run without a matching spawn gets no parent.</summary>
    void LinkParentRuns();

    /// <summary>Deletes sessions that ended before <paramref name="cutoff"/> with their rows, and older issues. Keeps scan offsets. Returns the number of sessions deleted.</summary>
    int ApplyRetention(DateTimeOffset cutoff);

    /// <summary>Re-estimates every call priced under another price-list version. Returns the number of updated calls.</summary>
    int RecalculateCosts(AgentPriceList prices);

    /// <summary>
    /// Marks as completed every run still "running" whose last activity is older than <paramref name="cutoff"/> (or unknown).
    /// An unchanged transcript is never re-read, so without this a finished run would stay "running" forever. Returns the number of runs updated.
    /// </summary>
    int CompleteStaleRuns(DateTimeOffset cutoff);

    void SaveScanStatus(ScanStatus status);

    ScanStatus? GetLastScanStatus();

    TaskActivityReport GetTaskActivity(AgentPriceList prices, string? priceListError);

    /// <summary>
    /// Per-model counts, tokens, estimated cost and run durations, read from what is already stored (nothing is captured for this view).
    /// A call is in range when its timestamp is within [<paramref name="from"/>, <paramref name="to"/>] (both inclusive, both optional);
    /// runs and durations follow the calls in range. A call without a model is grouped as "unknown".
    /// </summary>
    ModelActivityReport GetModelActivity(DateTimeOffset? from, DateTimeOffset? to);
}
