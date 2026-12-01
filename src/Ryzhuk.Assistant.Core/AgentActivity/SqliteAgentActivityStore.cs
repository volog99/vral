using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Retention;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.AgentActivity;

/// <summary>
/// SQLite implementation of <see cref="IAgentActivityStore"/> (TASK-006). One connection per call, schema created lazily.
/// All SQL is parameterized; session and run ids come from transcript file names and are treated as opaque values.
/// Nothing but counts, ids and the sanitized labels carried by <see cref="TranscriptBatch"/> is ever stored.
/// </summary>
public sealed class SqliteAgentActivityStore : IAgentActivityStore
{
    private const int SchemaVersion = 2;
    private const int IssueWindowDays = 7;
    private const int RecalculateBatchSize = 500;
    private const decimal MicroPerUsd = 1_000_000m;
    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";
    private const string DayFormat = "yyyy-MM-dd";
    private const string AllSources = "all";
    private const string UnknownModel = "unknown";
    private const string LatencyNotRecorded = "not_recorded";

    // The parser's fallback when a subagent's type is unknown; it must not erase a real type stored earlier.
    private const string UnknownAgentType = "unknown";

    private static readonly string SessionStartedAt = MinOf("sessions", "started_at");
    private static readonly string SessionEndedAt = MaxOf("sessions", "ended_at");
    private static readonly string RunStartedAt = MinOf("agent_runs", "started_at");
    private static readonly string RunEndedAt = MaxOf("agent_runs", "ended_at");

    // Evaluated against the stored row, so an older transcript re-read later cannot move the session back to an earlier branch.
    private const string SessionBranchIsNewer =
        "excluded.git_branch IS NOT NULL AND (sessions.git_branch IS NULL OR sessions.ended_at IS NULL OR excluded.ended_at IS NULL OR excluded.ended_at >= sessions.ended_at)";

    private readonly string _connectionString;
    private readonly string _databasePath;
    private readonly TimeProvider _time;
    private readonly object _schemaLock = new();
    private volatile bool _schemaReady;

    private readonly IRetentionSettingsProvider? _retention;

    public SqliteAgentActivityStore(string databasePath, TimeProvider? timeProvider = null, IRetentionSettingsProvider? retention = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        _databasePath = databasePath;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();
        _time = timeProvider ?? TimeProvider.System;
        _retention = retention;
    }

    /// <summary>How many task groups the report shows (a display cap, not a deletion limit); the configured value, else the built-in default.</summary>
    private int MaxGroups => _retention?.Current.AgentActivity.MaxGroups ?? RetentionSettings.DefaultAgentActivityMaxGroups;

    /// <summary>How many runs per group the report shows (a display cap, not a deletion limit).</summary>
    private int MaxRunsPerGroup => _retention?.Current.AgentActivity.MaxRunsPerGroup ?? RetentionSettings.DefaultAgentActivityMaxRunsPerGroup;

    /// <summary>Sessions that <see cref="ApplyRetention"/> would delete for the same cutoff (dry run of the purge).</summary>
    public int CountEndedBefore(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var command = Command(connection, null, "SELECT COUNT(*) FROM sessions WHERE ended_at < $cutoff;", ("$cutoff", FormatTime(cutoff)));
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public ScannedFileState? GetFileState(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        using var connection = Open();
        using var command = Command(connection, null, """SELECT length, last_write_utc, "offset" FROM scanned_files WHERE relative_path = $path;""", ("$path", relativePath));
        using var reader = command.ExecuteReader();
        if (!reader.Read() || ReadTime(reader, 1) is not { } lastWrite)
        {
            return null;
        }

        return new ScannedFileState(relativePath, reader.GetInt64(0), lastWrite, reader.GetInt64(2));
    }

    public void ApplyBatch(TranscriptBatch batch, ScannedFileState newState, AgentPriceList prices)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(newState);
        ArgumentNullException.ThrowIfNull(prices);

        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        if (batch.Session is { } session)
        {
            UpsertSession(connection, transaction, session);
        }

        if (batch.Run is { } run)
        {
            UpsertRun(connection, transaction, run);
        }

        foreach (var call in batch.ApiCalls)
        {
            UpsertApiCall(connection, transaction, call, prices);
        }

        foreach (var action in batch.Actions)
        {
            ApplyAction(connection, transaction, action);
        }

        using (var command = Command(
            connection,
            transaction,
            """
            INSERT INTO scanned_files (relative_path, length, last_write_utc, "offset")
            VALUES ($path, $length, $lastWrite, $offset)
            ON CONFLICT(relative_path) DO UPDATE SET
                length = excluded.length,
                last_write_utc = excluded.last_write_utc,
                "offset" = excluded."offset";
            """,
            ("$path", newState.RelativePath),
            ("$length", newState.Length),
            ("$lastWrite", FormatTime(newState.LastWriteUtc)),
            ("$offset", newState.Offset)))
        {
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void RecordIssues(IReadOnlyList<IngestIssue> issues, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(issues);
        if (issues.Count == 0)
        {
            return;
        }

        var day = at.UtcDateTime.ToString(DayFormat, CultureInfo.InvariantCulture);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach (var issue in issues)
        {
            if (issue.Count <= 0)
            {
                continue;
            }

            using var command = Command(
                connection,
                transaction,
                """
                INSERT INTO ingest_issues (day, source, client_version, kind, "count")
                VALUES ($day, $source, $version, $kind, $count)
                ON CONFLICT(day, source, client_version, kind) DO UPDATE SET
                    "count" = ingest_issues."count" + excluded."count";
                """,
                ("$day", day),
                ("$source", issue.Source),
                ("$version", issue.ClientVersion ?? string.Empty),
                ("$kind", IssueKindToText(issue.Kind)),
                ("$count", issue.Count));
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void LinkParentRuns()
    {
        using var connection = Open();
        using var command = Command(
            connection,
            null,
            """
            UPDATE agent_runs SET parent_run_id = (
                SELECT l.run_id FROM spawn_links l
                WHERE l.tool_use_id = agent_runs.parent_tool_use_id AND l.run_id <> agent_runs.id);
            """);
        command.ExecuteNonQuery();
    }

    public int ApplyRetention(DateTimeOffset cutoff)
    {
        var cutoffText = FormatTime(cutoff);
        var cutoffDay = cutoff.UtcDateTime.ToString(DayFormat, CultureInfo.InvariantCulture);

        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var command = Command(connection, transaction, "DELETE FROM agent_runs WHERE session_id IN (SELECT s.id FROM sessions s WHERE s.ended_at < $cutoff);", ("$cutoff", cutoffText)))
        {
            command.ExecuteNonQuery();
        }

        int deleted;
        using (var command = Command(connection, transaction, "DELETE FROM sessions WHERE ended_at < $cutoff;", ("$cutoff", cutoffText)))
        {
            deleted = command.ExecuteNonQuery();
        }

        // Child rows of the deleted runs, plus any row that was already orphaned (its run is not in agent_runs).
        foreach (var table in new[] { "api_calls", "run_files", "spawn_links" })
        {
            // Table names come from this fixed list, never from input.
            using var command = Command(connection, transaction, $"DELETE FROM {table} WHERE run_id NOT IN (SELECT id FROM agent_runs);");
            command.ExecuteNonQuery();
        }

        // A surviving run may have pointed at a parent that was just deleted.
        using (var command = Command(
            connection,
            transaction,
            "UPDATE agent_runs SET parent_run_id = NULL WHERE parent_run_id IS NOT NULL AND parent_run_id NOT IN (SELECT id FROM agent_runs);"))
        {
            command.ExecuteNonQuery();
        }

        using (var command = Command(connection, transaction, "DELETE FROM ingest_issues WHERE day < $day;", ("$day", cutoffDay)))
        {
            command.ExecuteNonQuery();
        }

        transaction.Commit();
        return deleted;
    }

    public int RecalculateCosts(AgentPriceList prices)
    {
        ArgumentNullException.ThrowIfNull(prices);

        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var updated = 0;
        while (true)
        {
            // Rows already priced under this version are final. Official (otel) costs are never re-estimated.
            var stale = new List<(string MessageId, string? Model, TokenUsage Usage)>();
            using (var query = Command(
                connection,
                transaction,
                """
                SELECT message_id, model, input_tokens, output_tokens, cache_write_5m_tokens, cache_write_1h_tokens, cache_read_tokens, thinking_tokens
                FROM api_calls
                WHERE price_list_version IS NOT $version AND cost_source <> $official
                ORDER BY message_id
                LIMIT $limit;
                """,
                ("$version", prices.Version),
                ("$official", CostSourceToText(CostSource.OtelOfficial)),
                ("$limit", RecalculateBatchSize)))
            using (var reader = query.ExecuteReader())
            {
                while (reader.Read())
                {
                    stale.Add((reader.GetString(0), ReadString(reader, 1), ReadUsage(reader, 2)));
                }
            }

            if (stale.Count == 0)
            {
                break;
            }

            foreach (var (messageId, model, usage) in stale)
            {
                var cost = prices.EstimateCostMicroUsd(model, usage);
                using var update = Command(
                    connection,
                    transaction,
                    "UPDATE api_calls SET cost_micro_usd = $cost, cost_source = $source, price_list_version = $version WHERE message_id = $id;",
                    ("$cost", cost),
                    ("$source", CostSourceToText(cost is null ? CostSource.Unknown : CostSource.EstimatedPriceList)),
                    ("$version", prices.Version),
                    ("$id", messageId));
                update.ExecuteNonQuery();
            }

            updated += stale.Count;
        }

        transaction.Commit();
        return updated;
    }

    public int CompleteStaleRuns(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var command = Command(
            connection,
            null,
            "UPDATE agent_runs SET outcome = $completed WHERE outcome = $running AND (ended_at IS NULL OR ended_at < $cutoff);",
            ("$completed", OutcomeToText(RunOutcome.Completed)),
            ("$running", OutcomeToText(RunOutcome.Running)),
            ("$cutoff", FormatTime(cutoff)));
        return command.ExecuteNonQuery();
    }

    public void SaveScanStatus(ScanStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        using var connection = Open();
        using var command = Command(
            connection,
            null,
            "INSERT INTO scan_status (id, json) VALUES (1, $json) ON CONFLICT(id) DO UPDATE SET json = excluded.json;",
            ("$json", JsonSerializer.Serialize(status, RyzhukJson.Options)));
        command.ExecuteNonQuery();
    }

    public ScanStatus? GetLastScanStatus()
    {
        using var connection = Open();
        return ReadScanStatus(connection, null);
    }

    public TaskActivityReport GetTaskActivity(AgentPriceList prices, string? priceListError)
    {
        ArgumentNullException.ThrowIfNull(prices);

        using var connection = Open();
        // One read transaction so the groups, totals and runs describe the same snapshot.
        using var transaction = connection.BeginTransaction();

        var groupTotals = new Dictionary<string, Aggregate>(StringComparer.Ordinal);
        using (var command = Command(
            connection,
            transaction,
            $"""
            SELECT {EffectiveTask("r", "s")}, {AggregateColumns("a")}
            FROM api_calls a
            JOIN agent_runs r ON r.id = a.run_id
            LEFT JOIN sessions s ON s.id = r.session_id
            GROUP BY {EffectiveTask("r", "s")};
            """))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                groupTotals[GroupKey(ReadString(reader, 0))] = ReadAggregate(reader, 1);
            }
        }

        var groups = new List<(string? TaskId, int RunCount, DateTimeOffset? FirstAt, DateTimeOffset? LastAt)>();
        using (var command = Command(
            connection,
            transaction,
            $"""
            SELECT {EffectiveTask("r", "s")}, COUNT(*), MIN(r.started_at), MAX(r.started_at), MAX(r.ended_at)
            FROM agent_runs r
            LEFT JOIN sessions s ON s.id = r.session_id
            GROUP BY {EffectiveTask("r", "s")}
            ORDER BY MAX(COALESCE(r.ended_at, r.started_at)) DESC, {EffectiveTask("r", "s")}
            LIMIT $limit;
            """,
            ("$limit", MaxGroups)))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var lastStarted = ReadTime(reader, 3);
                var lastEnded = ReadTime(reader, 4);
                var lastAt = lastStarted is { } ls && lastEnded is { } le ? (ls > le ? ls : le) : lastStarted ?? lastEnded;
                groups.Add((ReadString(reader, 0), reader.GetInt32(1), ReadTime(reader, 2), lastAt));
            }
        }

        var tasks = new List<TaskActivity>(groups.Count);
        foreach (var (taskId, runCount, firstAt, lastAt) in groups)
        {
            var totals = groupTotals.GetValueOrDefault(GroupKey(taskId), Aggregate.Empty);
            tasks.Add(new TaskActivity(
                taskId,
                runCount,
                firstAt,
                lastAt,
                totals.ToTokens(),
                totals.ToCost(prices),
                ReadGroupRuns(connection, transaction, taskId, prices)));
        }

        Aggregate overall;
        using (var command = Command(connection, transaction, $"SELECT {AggregateColumns("a")} FROM api_calls a;"))
        using (var reader = command.ExecuteReader())
        {
            overall = reader.Read() ? ReadAggregate(reader, 0) : Aggregate.Empty;
        }

        var sources = new SourceStatus(
            ReadScanStatus(connection, transaction),
            prices.Version,
            prices.ValidFrom,
            priceListError,
            ReadRecentIssues(connection, transaction));

        return new TaskActivityReport(tasks, ReadByAgentType(connection, transaction, prices), overall.ToTokens(), overall.ToCost(prices), sources);
    }

    public ModelActivityReport GetModelActivity(DateTimeOffset? from, DateTimeOffset? to)
    {
        using var connection = Open();
        // One read transaction so counts, sources and durations describe the same snapshot.
        using var transaction = connection.BeginTransaction();

        var range = " WHERE (a.at >= $from OR $from IS NULL) AND (a.at <= $to OR $to IS NULL) ";
        var rangeParameters = new (string Name, object? Value)[] { ("$from", FormatTimeOrNull(from)), ("$to", FormatTimeOrNull(to)) };
        var modelKey = $"CASE WHEN a.model IS NULL OR TRIM(a.model) = '' THEN '{UnknownModel}' ELSE a.model END";

        // Per-model counters. COUNT(column) counts the rows where the counter is known; SUM is NULL when none is.
        var counters = new[] { "input_tokens", "output_tokens", "cache_write_5m_tokens", "cache_write_1h_tokens", "cache_read_tokens", "thinking_tokens", "cost_micro_usd" };
        var counterColumns = string.Join(", ", counters.Select(c => $"SUM(a.{c}), COUNT(a.{c})"));
        var accumulators = new Dictionary<string, ModelAccumulator>(StringComparer.Ordinal);
        var order = new List<string>();
        ModelAccumulator totals;
        using (var command = Command(
            connection,
            transaction,
            $"""
            SELECT {modelKey}, COUNT(*), COUNT(DISTINCT a.run_id), MAX(a.at), {counterColumns}
            FROM api_calls a {range}
            GROUP BY {modelKey}
            ORDER BY MAX(a.at) DESC, {modelKey};
            """,
            rangeParameters))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var model = reader.GetString(0);
                accumulators[model] = ReadModelAccumulator(reader, 1);
                order.Add(model);
            }
        }

        using (var command = Command(
            connection,
            transaction,
            $"SELECT COUNT(*), COUNT(DISTINCT a.run_id), MAX(a.at), {counterColumns} FROM api_calls a {range};",
            rangeParameters))
        using (var reader = command.ExecuteReader())
        {
            totals = reader.Read() ? ReadModelAccumulator(reader, 0) : new ModelAccumulator();
        }

        // Distinct sources and versions; a price-list version only means something for a call that was actually priced.
        var perModelSources = new Dictionary<string, (SortedSet<string> Sources, SortedSet<string> Versions)>(StringComparer.Ordinal);
        var allSources = new SortedSet<string>(StringComparer.Ordinal);
        var allVersions = new SortedSet<string>(StringComparer.Ordinal);
        using (var command = Command(
            connection,
            transaction,
            $"SELECT DISTINCT {modelKey}, a.cost_source, CASE WHEN a.cost_micro_usd IS NULL THEN NULL ELSE a.price_list_version END FROM api_calls a {range};",
            rangeParameters))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var model = reader.GetString(0);
                if (!perModelSources.TryGetValue(model, out var sets))
                {
                    sets = (new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));
                    perModelSources[model] = sets;
                }

                var source = reader.GetString(1);
                sets.Sources.Add(source);
                allSources.Add(source);
                if (ReadString(reader, 2) is { } version)
                {
                    sets.Versions.Add(version);
                    allVersions.Add(version);
                }
            }
        }

        // Run durations: each (model, run) pair once, so a run with several calls is not weighted by its call count.
        var perModelDurations = new Dictionary<string, List<long>>(StringComparer.Ordinal);
        var allDurations = new Dictionary<string, long>(StringComparer.Ordinal);
        using (var command = Command(
            connection,
            transaction,
            $"""
            SELECT DISTINCT {modelKey}, a.run_id, r.started_at, r.ended_at
            FROM api_calls a JOIN agent_runs r ON r.id = a.run_id {range};
            """,
            rangeParameters))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (DurationMs(ReadTime(reader, 2), ReadTime(reader, 3)) is not { } duration)
                {
                    continue;
                }

                var model = reader.GetString(0);
                if (!perModelDurations.TryGetValue(model, out var list))
                {
                    list = [];
                    perModelDurations[model] = list;
                }

                list.Add(duration);
                allDurations[reader.GetString(1)] = duration;
            }
        }

        var models = order
            .Select(model => accumulators[model].ToActivity(
                model,
                perModelSources.GetValueOrDefault(model).Sources,
                perModelSources.GetValueOrDefault(model).Versions,
                perModelDurations.GetValueOrDefault(model)))
            .ToList();
        return new ModelActivityReport(models, totals.ToActivity(null, allSources, allVersions, allDurations.Values.ToList()));
    }

    private static ModelAccumulator ReadModelAccumulator(SqliteDataReader reader, int firstOrdinal)
    {
        // Columns from firstOrdinal: calls, runs, last call, then (sum, known) for the six token counters and the cost.
        var counter = firstOrdinal + 3;
        return new ModelAccumulator
        {
            Calls = reader.GetInt32(firstOrdinal),
            Runs = reader.GetInt32(firstOrdinal + 1),
            LastCallAt = ReadTime(reader, firstOrdinal + 2),
            Input = ReadTokenSum(reader, counter),
            Output = ReadTokenSum(reader, counter + 2),
            CacheWrite5m = ReadTokenSum(reader, counter + 4),
            CacheWrite1h = ReadTokenSum(reader, counter + 6),
            CacheRead = ReadTokenSum(reader, counter + 8),
            Thinking = ReadTokenSum(reader, counter + 10),
            CostMicroUsd = ReadLong(reader, counter + 12),
            CostKnownCalls = reader.GetInt32(counter + 13),
        };
    }

    private static TokenSum ReadTokenSum(SqliteDataReader reader, int ordinal)
    {
        var known = reader.GetInt32(ordinal + 1);
        return new TokenSum(known == 0 ? null : ReadLong(reader, ordinal), known);
    }

    /// <summary>Nearest-rank percentile (0 &lt; p &lt;= 1) of an ascending list.</summary>
    private static long Percentile(IReadOnlyList<long> ascending, double p) =>
        ascending[Math.Max(0, (int)Math.Ceiling(p * ascending.Count) - 1)];

    private static string MinOf(string table, string column) =>
        $"CASE WHEN {table}.{column} IS NULL THEN excluded.{column} WHEN excluded.{column} IS NULL THEN {table}.{column} ELSE MIN({table}.{column}, excluded.{column}) END";

    private static string MaxOf(string table, string column) =>
        $"CASE WHEN {table}.{column} IS NULL THEN excluded.{column} WHEN excluded.{column} IS NULL THEN {table}.{column} ELSE MAX({table}.{column}, excluded.{column}) END";

    /// <summary>
    /// The task a run belongs to: its own last observed branch decides; a run that never showed a branch inherits the session's.
    /// (A branch that maps to no task gives a null task, which is not the same as having no branch.)
    /// </summary>
    private static string EffectiveTask(string run, string session) =>
        $"CASE WHEN {run}.git_branch IS NULL THEN {session}.task_id ELSE {run}.task_id END";

    private static string AggregateColumns(string alias) =>
        $"SUM({alias}.input_tokens), SUM({alias}.output_tokens), SUM({alias}.cache_write_5m_tokens), SUM({alias}.cache_write_1h_tokens), SUM({alias}.cache_read_tokens), SUM({alias}.cost_micro_usd), SUM(CASE WHEN {alias}.cost_micro_usd IS NULL THEN 1 ELSE 0 END)";

    private static void UpsertSession(SqliteConnection connection, SqliteTransaction transaction, SessionObservation session)
    {
        // A null branch keeps the stored branch and task. A known branch replaces both when it was observed no earlier than the stored one
        // (the session's branch is the latest one seen by any of its transcripts; it only serves runs that showed no branch of their own).
        using var command = Command(
            connection,
            transaction,
            $"""
            INSERT INTO sessions (id, project_label, git_branch, task_id, client_version, started_at, ended_at)
            VALUES ($id, $label, $branch, $task, $version, $started, $ended)
            ON CONFLICT(id) DO UPDATE SET
                project_label = excluded.project_label,
                git_branch = CASE WHEN {SessionBranchIsNewer} THEN excluded.git_branch ELSE sessions.git_branch END,
                task_id = CASE WHEN {SessionBranchIsNewer} THEN excluded.task_id ELSE sessions.task_id END,
                client_version = COALESCE(excluded.client_version, sessions.client_version),
                started_at = {SessionStartedAt},
                ended_at = {SessionEndedAt};
            """,
            ("$id", session.SessionId),
            ("$label", session.ProjectLabel),
            ("$branch", session.GitBranch),
            ("$task", TaskBranch.ToTaskId(session.GitBranch)),
            ("$version", session.ClientVersion),
            ("$started", FormatTimeOrNull(session.FirstAt)),
            ("$ended", FormatTimeOrNull(session.LastAt)));
        command.ExecuteNonQuery();
    }

    private static void UpsertRun(SqliteConnection connection, SqliteTransaction transaction, RunObservation run)
    {
        // parent_run_id is derived by LinkParentRuns and is deliberately not touched here.
        using var command = Command(
            connection,
            transaction,
            $"""
            INSERT INTO agent_runs (id, session_id, parent_run_id, parent_tool_use_id, agent_type, description, model, started_at, ended_at, outcome, git_branch, task_id)
            VALUES ($id, $session, NULL, $parentTool, $type, $description, $model, $started, $ended, $outcome, $branch, $task)
            ON CONFLICT(id) DO UPDATE SET
                session_id = excluded.session_id,
                git_branch = COALESCE(excluded.git_branch, agent_runs.git_branch),
                task_id = CASE WHEN excluded.git_branch IS NULL THEN agent_runs.task_id ELSE excluded.task_id END,
                parent_tool_use_id = COALESCE(excluded.parent_tool_use_id, agent_runs.parent_tool_use_id),
                agent_type = CASE WHEN excluded.agent_type = $unknownType AND agent_runs.agent_type <> $unknownType THEN agent_runs.agent_type ELSE excluded.agent_type END,
                description = COALESCE(excluded.description, agent_runs.description),
                model = COALESCE(excluded.model, agent_runs.model),
                started_at = {RunStartedAt},
                ended_at = {RunEndedAt},
                outcome = CASE
                    WHEN agent_runs.outcome = $stopped THEN agent_runs.outcome
                    WHEN agent_runs.outcome = $error AND excluded.outcome IN ($running, $unknown) THEN agent_runs.outcome
                    WHEN agent_runs.outcome = $completed AND excluded.outcome = $unknown THEN agent_runs.outcome
                    WHEN agent_runs.outcome = $running AND excluded.outcome = $unknown THEN agent_runs.outcome
                    ELSE excluded.outcome
                END;
            """,
            ("$id", run.RunId),
            ("$session", run.SessionId),
            ("$parentTool", run.ParentToolUseId),
            ("$type", run.AgentType),
            ("$description", run.Description),
            ("$model", run.Model),
            ("$started", FormatTimeOrNull(run.FirstAt)),
            ("$ended", FormatTimeOrNull(run.LastAt)),
            ("$outcome", OutcomeToText(run.Outcome)),
            // The newest observation wins (R17); the outcome merge below does not apply to the task.
            ("$branch", run.GitBranch),
            ("$task", TaskBranch.ToTaskId(run.GitBranch)),
            ("$unknownType", UnknownAgentType),
            // Outcome merge (R11): stopped_by_user and error are sticky; unknown never replaces a known outcome.
            // R18: completed is only ever inferred from staleness (the parser never emits it), so a newer running observation replaces it.
            ("$stopped", OutcomeToText(RunOutcome.StoppedByUser)),
            ("$completed", OutcomeToText(RunOutcome.Completed)),
            ("$error", OutcomeToText(RunOutcome.Error)),
            ("$running", OutcomeToText(RunOutcome.Running)),
            ("$unknown", OutcomeToText(RunOutcome.Unknown)));
        command.ExecuteNonQuery();
    }

    private static void UpsertApiCall(SqliteConnection connection, SqliteTransaction transaction, ApiCallRecord call, AgentPriceList prices)
    {
        // The same message id is re-reported with growing output counts (and across incremental scans):
        // keep the largest of each counter, then price the merged usage once.
        TokenUsage merged = call.Usage;
        var model = call.Model;
        var at = call.At;
        using (var existing = Command(
            connection,
            transaction,
            """
            SELECT model, at, input_tokens, output_tokens, cache_write_5m_tokens, cache_write_1h_tokens, cache_read_tokens, thinking_tokens
            FROM api_calls WHERE message_id = $id;
            """,
            ("$id", call.MessageId)))
        using (var reader = existing.ExecuteReader())
        {
            if (reader.Read())
            {
                var old = ReadUsage(reader, 2);
                merged = new TokenUsage(
                    Max(old.Input, call.Usage.Input),
                    Max(old.Output, call.Usage.Output),
                    Max(old.CacheWrite5m, call.Usage.CacheWrite5m),
                    Max(old.CacheWrite1h, call.Usage.CacheWrite1h),
                    Max(old.CacheRead, call.Usage.CacheRead),
                    Max(old.Thinking, call.Usage.Thinking));
                model ??= ReadString(reader, 0);
                if (ReadTime(reader, 1) is { } oldAt && oldAt < at)
                {
                    at = oldAt;
                }
            }
        }

        var cost = prices.EstimateCostMicroUsd(model, merged);
        using var command = Command(
            connection,
            transaction,
            """
            INSERT INTO api_calls (message_id, run_id, model, at, input_tokens, output_tokens, cache_write_5m_tokens, cache_write_1h_tokens,
                                   cache_read_tokens, thinking_tokens, cost_micro_usd, cost_source, price_list_version)
            VALUES ($id, $run, $model, $at, $input, $output, $cw5, $cw1, $cr, $thinking, $cost, $source, $version)
            ON CONFLICT(message_id) DO UPDATE SET
                run_id = COALESCE(api_calls.run_id, excluded.run_id),
                model = excluded.model,
                at = excluded.at,
                input_tokens = excluded.input_tokens,
                output_tokens = excluded.output_tokens,
                cache_write_5m_tokens = excluded.cache_write_5m_tokens,
                cache_write_1h_tokens = excluded.cache_write_1h_tokens,
                cache_read_tokens = excluded.cache_read_tokens,
                thinking_tokens = excluded.thinking_tokens,
                cost_micro_usd = excluded.cost_micro_usd,
                cost_source = excluded.cost_source,
                price_list_version = excluded.price_list_version;
            """,
            ("$id", call.MessageId),
            ("$run", call.RunId),
            ("$model", model),
            ("$at", FormatTime(at)),
            ("$input", merged.Input),
            ("$output", merged.Output),
            ("$cw5", merged.CacheWrite5m),
            ("$cw1", merged.CacheWrite1h),
            ("$cr", merged.CacheRead),
            ("$thinking", merged.Thinking),
            ("$cost", cost),
            ("$source", CostSourceToText(cost is null ? CostSource.Unknown : CostSource.EstimatedPriceList)),
            ("$version", prices.Version));
        command.ExecuteNonQuery();
    }

    private static void ApplyAction(SqliteConnection connection, SqliteTransaction transaction, ActionRecord action)
    {
        if (action.Kind is ActionKind.FileEdit or ActionKind.FileCreate
            && !string.IsNullOrEmpty(action.Target)
            && action.Target != ActivityPaths.OutsideRepo)
        {
            using var command = Command(
                connection,
                transaction,
                "INSERT OR IGNORE INTO run_files (run_id, target) VALUES ($run, $target);",
                ("$run", action.RunId),
                ("$target", action.Target));
            command.ExecuteNonQuery();
        }
        else if (action.Kind == ActionKind.AgentSpawn && !string.IsNullOrEmpty(action.Id))
        {
            using var command = Command(
                connection,
                transaction,
                "INSERT INTO spawn_links (tool_use_id, run_id) VALUES ($tool, $run) ON CONFLICT(tool_use_id) DO UPDATE SET run_id = excluded.run_id;",
                ("$tool", action.Id),
                ("$run", action.RunId));
            command.ExecuteNonQuery();
        }
    }

    private IReadOnlyList<RunItem> ReadGroupRuns(SqliteConnection connection, SqliteTransaction transaction, string? taskId, AgentPriceList prices)
    {
        using var command = Command(
            connection,
            transaction,
            $"""
            WITH picked AS (
                SELECT x.id, x.parent_run_id, x.agent_type, x.description, x.model, x.started_at, x.ended_at, x.outcome
                FROM agent_runs x
                LEFT JOIN sessions s ON s.id = x.session_id
                WHERE {EffectiveTask("x", "s")} IS $task
                ORDER BY x.started_at DESC, x.id
                LIMIT $limit)
            SELECT p.id, p.parent_run_id, p.agent_type, p.description, p.model, p.started_at, p.ended_at, p.outcome,
                   COALESCE(f.files, 0), t.input, t.output, t.cw5, t.cw1, t.cr, t.cost, t.unpriced
            FROM picked p
            LEFT JOIN (SELECT run_id, COUNT(*) AS files FROM run_files WHERE run_id IN (SELECT id FROM picked) GROUP BY run_id) f ON f.run_id = p.id
            LEFT JOIN (
                SELECT a.run_id AS run_id,
                       SUM(a.input_tokens) AS input, SUM(a.output_tokens) AS output,
                       SUM(a.cache_write_5m_tokens) AS cw5, SUM(a.cache_write_1h_tokens) AS cw1, SUM(a.cache_read_tokens) AS cr,
                       SUM(a.cost_micro_usd) AS cost, SUM(CASE WHEN a.cost_micro_usd IS NULL THEN 1 ELSE 0 END) AS unpriced
                FROM api_calls a WHERE a.run_id IN (SELECT id FROM picked) GROUP BY a.run_id) t ON t.run_id = p.id
            ORDER BY p.started_at DESC, p.id;
            """,
            ("$task", taskId),
            ("$limit", MaxRunsPerGroup));
        using var reader = command.ExecuteReader();
        var runs = new List<RunItem>();
        while (reader.Read())
        {
            var startedAt = ReadTime(reader, 5);
            var endedAt = ReadTime(reader, 6);
            var totals = ReadAggregate(reader, 9);
            runs.Add(new RunItem(
                reader.GetString(0),
                ReadString(reader, 1),
                reader.GetString(2),
                ReadString(reader, 3),
                ReadString(reader, 4),
                startedAt,
                endedAt,
                DurationMs(startedAt, endedAt),
                OutcomeFromText(ReadString(reader, 7)),
                reader.GetInt32(8),
                totals.ToTokens(),
                totals.ToCost(prices)));
        }

        return runs;
    }

    private static IReadOnlyList<AgentTypeTotal> ReadByAgentType(SqliteConnection connection, SqliteTransaction transaction, AgentPriceList prices)
    {
        var runs = new Dictionary<string, RunStats>(StringComparer.Ordinal);
        using (var command = Command(connection, transaction, "SELECT agent_type, started_at, ended_at, outcome FROM agent_runs;"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var type = reader.GetString(0);
                if (!runs.TryGetValue(type, out var stats))
                {
                    stats = new RunStats();
                    runs[type] = stats;
                }

                stats.Runs++;
                if (OutcomeFromText(ReadString(reader, 3)) == RunOutcome.StoppedByUser)
                {
                    stats.StoppedByUser++;
                }

                if (DurationMs(ReadTime(reader, 1), ReadTime(reader, 2)) is { } duration)
                {
                    stats.DurationSumMs += duration;
                    stats.DurationCount++;
                }
            }
        }

        var totals = new Dictionary<string, Aggregate>(StringComparer.Ordinal);
        using (var command = Command(
            connection,
            transaction,
            $"""
            SELECT r.agent_type, {AggregateColumns("a")}
            FROM api_calls a JOIN agent_runs r ON r.id = a.run_id
            GROUP BY r.agent_type;
            """))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                totals[reader.GetString(0)] = ReadAggregate(reader, 1);
            }
        }

        return runs
            .OrderByDescending(pair => pair.Value.Runs)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair =>
            {
                var aggregate = totals.GetValueOrDefault(pair.Key, Aggregate.Empty);
                var stats = pair.Value;
                long? average = stats.DurationCount == 0
                    ? null
                    : (long)Math.Round((decimal)stats.DurationSumMs / stats.DurationCount, MidpointRounding.AwayFromZero);
                return new AgentTypeTotal(pair.Key, stats.Runs, aggregate.ToTokens(), aggregate.ToCost(prices), average, stats.StoppedByUser);
            })
            .ToList();
    }

    private IReadOnlyList<IngestIssue> ReadRecentIssues(SqliteConnection connection, SqliteTransaction transaction)
    {
        var fromDay = _time.GetUtcNow().AddDays(-IssueWindowDays).UtcDateTime.ToString(DayFormat, CultureInfo.InvariantCulture);
        using var command = Command(
            connection,
            transaction,
            """SELECT client_version, kind, SUM("count") FROM ingest_issues WHERE day >= $from GROUP BY client_version, kind;""",
            ("$from", fromDay));
        using var reader = command.ExecuteReader();
        var issues = new List<IngestIssue>();
        while (reader.Read())
        {
            // Rows with a kind this build does not know are skipped: there is nothing honest to show for them.
            if (!TryIssueKindFromText(reader.GetString(1), out var kind))
            {
                continue;
            }

            var version = reader.GetString(0);
            var count = (int)Math.Min(reader.GetInt64(2), int.MaxValue);
            issues.Add(new IngestIssue(AllSources, version.Length == 0 ? null : version, kind, count));
        }

        return issues
            .OrderByDescending(i => i.Count)
            .ThenBy(i => i.Kind)
            .ThenBy(i => i.ClientVersion, StringComparer.Ordinal)
            .ToList();
    }

    private static ScanStatus? ReadScanStatus(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = Command(connection, transaction, "SELECT json FROM scan_status WHERE id = 1;");
        if (command.ExecuteScalar() is not string json)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ScanStatus>(json, RyzhukJson.Options);
        }
        catch (JsonException)
        {
            // Unreadable or unknown-state status (written by another build): treat as "no scan recorded".
            return null;
        }
    }

    private SqliteConnection Open()
    {
        EnsureSchema();
        return SqliteConnectionFactory.Open(_connectionString);
    }

    private void EnsureSchema()
    {
        if (_schemaReady)
        {
            return;
        }

        lock (_schemaLock)
        {
            if (_schemaReady)
            {
                return;
            }

            if (Path.GetDirectoryName(Path.GetFullPath(_databasePath)) is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
            }

            using var connection = SqliteConnectionFactory.Open(_connectionString);
            long version;
            using (var read = Command(connection, null, "PRAGMA user_version;"))
            {
                version = Convert.ToInt64(read.ExecuteScalar(), CultureInfo.InvariantCulture);
            }

            if (version > SchemaVersion)
            {
                throw new InvalidOperationException("agent-activity.db schema newer than this build");
            }

            if (version < SchemaVersion)
            {
                // Immediate (write-locked) transaction, then re-read the version: another process opening the same file may have
                // migrated it between the first read and now, and ALTER TABLE ADD COLUMN must not run twice.
                using var transaction = connection.BeginTransaction(deferred: false);
                using (var recheck = Command(connection, transaction, "PRAGMA user_version;"))
                {
                    version = Convert.ToInt64(recheck.ExecuteScalar(), CultureInfo.InvariantCulture);
                }

                if (version > SchemaVersion)
                {
                    throw new InvalidOperationException("agent-activity.db schema newer than this build");
                }

                if (version < SchemaVersion)
                {
                    using (var create = Command(connection, transaction, SchemaV1))
                    {
                        create.ExecuteNonQuery();
                    }

                    if (version == 1)
                    {
                        MigrateV1ToV2(connection, transaction);
                    }

                    using (var stamp = Command(connection, transaction, $"PRAGMA user_version = {SchemaVersion};"))
                    {
                        stamp.ExecuteNonQuery();
                    }
                }

                transaction.Commit();
            }

            _schemaReady = true;
        }
    }

    /// <summary>
    /// v2: runs carry their own branch and task. Transcripts that were already read know nothing about it, so their scan state is dropped
    /// and the next scan reads them again (ingestion is idempotent).
    /// </summary>
    private static void MigrateV1ToV2(SqliteConnection connection, SqliteTransaction transaction)
    {
        foreach (var sql in new[]
        {
            "ALTER TABLE agent_runs ADD COLUMN git_branch TEXT;",
            "ALTER TABLE agent_runs ADD COLUMN task_id TEXT;",
            "DELETE FROM scanned_files;",
        })
        {
            using var command = Command(connection, transaction, sql);
            command.ExecuteNonQuery();
        }
    }

    private const string SchemaV1 = """
        CREATE TABLE IF NOT EXISTS sessions (
            id TEXT PRIMARY KEY,
            project_label TEXT NOT NULL,
            git_branch TEXT,
            task_id TEXT,
            client_version TEXT,
            started_at TEXT,
            ended_at TEXT
        );
        CREATE TABLE IF NOT EXISTS agent_runs (
            id TEXT PRIMARY KEY,
            session_id TEXT NOT NULL,
            parent_run_id TEXT,
            parent_tool_use_id TEXT,
            agent_type TEXT NOT NULL,
            description TEXT,
            model TEXT,
            started_at TEXT,
            ended_at TEXT,
            outcome TEXT NOT NULL,
            git_branch TEXT,
            task_id TEXT
        );
        CREATE TABLE IF NOT EXISTS api_calls (
            message_id TEXT PRIMARY KEY,
            run_id TEXT NOT NULL,
            model TEXT,
            at TEXT NOT NULL,
            input_tokens INTEGER,
            output_tokens INTEGER,
            cache_write_5m_tokens INTEGER,
            cache_write_1h_tokens INTEGER,
            cache_read_tokens INTEGER,
            thinking_tokens INTEGER,
            cost_micro_usd INTEGER,
            cost_source TEXT NOT NULL,
            price_list_version TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS run_files (
            run_id TEXT NOT NULL,
            target TEXT NOT NULL,
            PRIMARY KEY (run_id, target)
        );
        CREATE TABLE IF NOT EXISTS spawn_links (
            tool_use_id TEXT PRIMARY KEY,
            run_id TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ingest_issues (
            day TEXT NOT NULL,
            source TEXT NOT NULL,
            client_version TEXT NOT NULL,
            kind TEXT NOT NULL,
            "count" INTEGER NOT NULL,
            PRIMARY KEY (day, source, client_version, kind)
        );
        CREATE TABLE IF NOT EXISTS scanned_files (
            relative_path TEXT PRIMARY KEY,
            length INTEGER NOT NULL,
            last_write_utc TEXT NOT NULL,
            "offset" INTEGER NOT NULL
        );
        CREATE TABLE IF NOT EXISTS scan_status (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            json TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_api_calls_run_id ON api_calls (run_id);
        CREATE INDEX IF NOT EXISTS ix_agent_runs_session_id ON agent_runs (session_id);
        CREATE INDEX IF NOT EXISTS ix_sessions_task_id ON sessions (task_id);
        """;

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Callers pass literals or text assembled from code constants (table and column lists); every value goes through the bound parameters.")]
    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    // Timestamps are fixed-width UTC text, so lexicographic MIN/MAX/ORDER BY equals chronological order.
    private static object? FormatTimeOrNull(DateTimeOffset? value) =>
        value is { } v ? v.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture) : null;

    private static string FormatTime(DateTimeOffset value) => value.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture);

    private static DateTimeOffset? ReadTime(SqliteDataReader reader, int ordinal) =>
        !reader.IsDBNull(ordinal)
        && DateTimeOffset.TryParse(reader.GetString(ordinal), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : null;

    private static string? ReadString(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static long? ReadLong(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);

    private static TokenUsage ReadUsage(SqliteDataReader reader, int firstOrdinal) => new(
        ReadLong(reader, firstOrdinal),
        ReadLong(reader, firstOrdinal + 1),
        ReadLong(reader, firstOrdinal + 2),
        ReadLong(reader, firstOrdinal + 3),
        ReadLong(reader, firstOrdinal + 4),
        ReadLong(reader, firstOrdinal + 5));

    private static Aggregate ReadAggregate(SqliteDataReader reader, int firstOrdinal) => new(
        ReadLong(reader, firstOrdinal),
        ReadLong(reader, firstOrdinal + 1),
        ReadLong(reader, firstOrdinal + 2),
        ReadLong(reader, firstOrdinal + 3),
        ReadLong(reader, firstOrdinal + 4),
        ReadLong(reader, firstOrdinal + 5),
        (int)(ReadLong(reader, firstOrdinal + 6) ?? 0));

    private static long? Max(long? a, long? b) => a is null ? b : b is null ? a : Math.Max(a.Value, b.Value);

    private static long? DurationMs(DateTimeOffset? start, DateTimeOffset? end) =>
        start is { } s && end is { } e && e >= s ? (e - s).Ticks / TimeSpan.TicksPerMillisecond : null;

    // The null task id (runs not linked to a task) shares one slot; real task ids are never empty.
    private static string GroupKey(string? taskId) => taskId ?? string.Empty;

    private static string OutcomeToText(RunOutcome outcome) => outcome switch
    {
        RunOutcome.Completed => "completed",
        RunOutcome.StoppedByUser => "stopped_by_user",
        RunOutcome.Error => "error",
        RunOutcome.Running => "running",
        _ => "unknown",
    };

    private static RunOutcome OutcomeFromText(string? text) => text switch
    {
        "completed" => RunOutcome.Completed,
        "stopped_by_user" => RunOutcome.StoppedByUser,
        "error" => RunOutcome.Error,
        "running" => RunOutcome.Running,
        _ => RunOutcome.Unknown,
    };

    private static string CostSourceToText(CostSource source) => source switch
    {
        CostSource.EstimatedPriceList => "estimated-price-list",
        CostSource.OtelOfficial => "otel-official",
        _ => "unknown",
    };

    private static string IssueKindToText(IngestIssueKind kind) => kind switch
    {
        IngestIssueKind.UnparsedLine => "unparsed_line",
        IngestIssueKind.UnknownVersion => "unknown_version",
        IngestIssueKind.FileTooLarge => "file_too_large",
        IngestIssueKind.LineTooLong => "line_too_long",
        IngestIssueKind.LinkSkipped => "link_skipped",
        IngestIssueKind.SkippedFile => "skipped_file",
        IngestIssueKind.RejectedPayload => "rejected_payload",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown ingest issue kind"),
    };

    private static bool TryIssueKindFromText(string text, out IngestIssueKind kind)
    {
        switch (text)
        {
            case "unparsed_line": kind = IngestIssueKind.UnparsedLine; return true;
            case "unknown_version": kind = IngestIssueKind.UnknownVersion; return true;
            case "file_too_large": kind = IngestIssueKind.FileTooLarge; return true;
            case "line_too_long": kind = IngestIssueKind.LineTooLong; return true;
            case "link_skipped": kind = IngestIssueKind.LinkSkipped; return true;
            case "skipped_file": kind = IngestIssueKind.SkippedFile; return true;
            case "rejected_payload": kind = IngestIssueKind.RejectedPayload; return true;
            default: kind = default; return false;
        }
    }

    /// <summary>Summed counters of a set of API calls; a null sum means no call reported that counter.</summary>
    private readonly record struct Aggregate(long? Input, long? Output, long? CacheWrite5m, long? CacheWrite1h, long? CacheRead, long? CostMicroUsd, int Unpriced)
    {
        public static Aggregate Empty { get; } = new(null, null, null, null, null, null, 0);

        public TokenTotals ToTokens() => new(
            Input,
            Output,
            CacheWrite5m is null && CacheWrite1h is null ? null : (CacheWrite5m ?? 0) + (CacheWrite1h ?? 0),
            CacheRead);

        public CostTotal ToCost(AgentPriceList prices) => new(CostMicroUsd is { } micro ? micro / MicroPerUsd : null, Unpriced, prices.Version);
    }

    /// <summary>Raw per-model counters read from SQL, turned into the public <see cref="ModelActivity"/> shape.</summary>
    private sealed class ModelAccumulator
    {
        private static readonly TokenSum NoTokens = new(null, 0);

        public int Calls { get; init; }

        public int Runs { get; init; }

        public DateTimeOffset? LastCallAt { get; init; }

        public TokenSum Input { get; init; } = NoTokens;

        public TokenSum Output { get; init; } = NoTokens;

        public TokenSum CacheWrite5m { get; init; } = NoTokens;

        public TokenSum CacheWrite1h { get; init; } = NoTokens;

        public TokenSum CacheRead { get; init; } = NoTokens;

        public TokenSum Thinking { get; init; } = NoTokens;

        public long? CostMicroUsd { get; init; }

        public int CostKnownCalls { get; init; }

        public ModelActivity ToActivity(string? model, IEnumerable<string>? sources, IEnumerable<string>? versions, List<long>? runDurations) => new(
            model,
            Calls,
            Runs,
            LastCallAt,
            new ModelTokens(Input, Output, CacheWrite5m, CacheWrite1h, CacheRead, Thinking),
            new ModelCost(CostMicroUsd is { } micro ? micro / MicroPerUsd : null, CostKnownCalls, (sources ?? []).ToList(), (versions ?? []).ToList()),
            DurationStats(runDurations),
            null,
            LatencyNotRecorded);

        private static RunDurationStats DurationStats(List<long>? durations)
        {
            if (durations is not { Count: > 0 })
            {
                return new RunDurationStats(0, null, null, null, null);
            }

            durations.Sort();
            var average = (long)Math.Round((decimal)durations.Sum() / durations.Count, MidpointRounding.AwayFromZero);
            return new RunDurationStats(durations.Count, average, Percentile(durations, 0.5), Percentile(durations, 0.95), durations[^1]);
        }
    }

    private sealed class RunStats
    {
        public int Runs { get; set; }

        public int StoppedByUser { get; set; }

        public long DurationSumMs { get; set; }

        public int DurationCount { get; set; }
    }
}
