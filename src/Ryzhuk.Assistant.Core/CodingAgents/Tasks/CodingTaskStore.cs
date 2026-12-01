using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>Persistence of coding tasks (TASK-003c spec Â§3.2). Every state change is a conditional compare-and-set.</summary>
public interface ICodingTaskStore
{
    /// <summary>Stores a new task.</summary>
    /// <exception cref="ArgumentException">
    /// A status other than <c>PendingApproval</c>, an invalid id, an empty approval id, or a <c>ResourceHash</c> that is not
    /// the hash of the payload (including a payload that cannot be hashed, e.g. text with a lone surrogate).
    /// </exception>
    void Insert(CodingTaskRecord record);

    /// <summary>The task, or null when unknown (an id that is not a valid task id is simply unknown).</summary>
    CodingTaskRecord? Get(string id);

    /// <summary>The most recently created tasks first.</summary>
    IReadOnlyList<CodingTaskRecord> List(int limit);

    /// <summary>
    /// TASK-029: tasks in one of <paramref name="statuses"/>, OLDEST first (creation time, then id), created in
    /// [<paramref name="since"/>, <paramref name="until"/>) and strictly after the <paramref name="after"/> cursor (the creation
    /// time and id of the last row of the previous page), at most <paramref name="limit"/> rows. Read-only.
    /// </summary>
    IReadOnlyList<CodingTaskRecord> ListByStatus(
        IReadOnlyCollection<CodingTaskStatus> statuses,
        DateTimeOffset? since,
        DateTimeOffset? until,
        (DateTimeOffset CreatedAt, string Id)? after,
        int limit);

    /// <summary>
    /// Atomically moves <paramref name="id"/> from <paramref name="from"/> to <paramref name="to"/> when that edge is allowed
    /// by <see cref="CodingTaskTransitions"/> and the stored status is still <paramref name="from"/>; exactly one concurrent
    /// caller wins, the others get false and change nothing. <paramref name="mutate"/> sees the stored record and returns the
    /// fields to persist together with the status change. The store forces <c>Status</c> to <paramref name="to"/> and sets
    /// <c>UpdatedAt</c>.
    /// <para>
    /// <paramref name="mutate"/> runs while the SQLite write lock is held: it must be a pure, fast function of its argument
    /// and must NOT call the store (or anything that does), or it would block on its own lock.
    /// </para>
    /// <para>
    /// Promotion defense in depth: when the record (before or after <paramref name="mutate"/>) has <c>PromotionBlocked</c>
    /// set, a transition to <c>PromotionPending</c> or <c>Adopted</c> returns false.
    /// </para>
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="mutate"/> changed an immutable field (<c>Id</c>, <c>ResourceHash</c> or any approved input: prompt,
    /// repository, base SHA, provider, limits, run approval id, creation time), cleared <c>PromotionBlocked</c> (monotonic),
    /// or changed an already-set <c>WriteTreeId</c> / <c>PatchSha256</c> (write-once); nothing is written.
    /// </exception>
    bool TryTransition(string id, CodingTaskStatus from, CodingTaskStatus to, Func<CodingTaskRecord, CodingTaskRecord>? mutate = null);

    /// <summary>
    /// TASK-011b: atomically replaces the merge fields of an <c>Adopted</c> task, only while its merge state is still
    /// <paramref name="expectedState"/> (a task that never had a merge is "none"), the edge is allowed by
    /// <see cref="CodingTaskMergeTransitions"/> and, when <paramref name="expectedApprovalId"/> is given, the pending merge approval
    /// is that one. The merge commit is write-once: a task that already holds one is never changed. Exactly one concurrent caller
    /// wins; the others get false and change nothing. The task status is not touched.
    /// </summary>
    bool TryUpdateMerge(string id, string expectedState, CodingTaskMerge next, string? expectedApprovalId = null);
}

/// <summary>SQLite implementation: table <c>coding_tasks</c> in <c>assistant.db</c>, same connection pattern as <see cref="ApprovalStore"/>.</summary>
public sealed class SqliteCodingTaskStore : ICodingTaskStore
{
    private readonly string _connectionString;
    private readonly TimeProvider _time;

    public SqliteCodingTaskStore(AssistantDataPaths paths, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        _time = timeProvider ?? TimeProvider.System;
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS coding_tasks (
                    id TEXT PRIMARY KEY,
                    prompt TEXT NOT NULL,
                    repository_id TEXT NOT NULL,
                    base_sha TEXT NOT NULL,
                    provider TEXT NOT NULL,
                    timeout_ticks INTEGER NOT NULL,
                    max_turns INTEGER NOT NULL,
                    max_budget_usd TEXT,
                    max_patch_bytes INTEGER NOT NULL,
                    max_files_changed INTEGER NOT NULL,
                    allow_build_test INTEGER NOT NULL,
                    status TEXT NOT NULL,
                    error_code TEXT,
                    run_approval_id TEXT NOT NULL,
                    promotion_approval_id TEXT,
                    patch_sha256 TEXT,
                    patch_bytes INTEGER,
                    files_changed INTEGER,
                    exit_code INTEGER,
                    duration_ticks INTEGER,
                    input_tokens INTEGER,
                    output_tokens INTEGER,
                    estimated_cost_usd TEXT,
                    num_turns INTEGER,
                    result_excerpt TEXT,
                    created_at TEXT NOT NULL,
                    updated_at TEXT NOT NULL,
                    resource_hash TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_coding_tasks_status ON coding_tasks(status);
                """;
            command.ExecuteNonQuery();
        }

        // Columns added after the first schema of the table (spec Â§3.2 "ha anche"): expansion-only migrations.
        EnsureColumn(connection, "write_tree_id", "TEXT");
        EnsureColumn(connection, "sensitive_flags_json", "TEXT NOT NULL DEFAULT '[]'");
        EnsureColumn(connection, "tripwire_findings", "TEXT");
        EnsureColumn(connection, "promotion_blocked", "INTEGER NOT NULL DEFAULT 0");
        // TASK-008 path scope: NULL = not set (every task created before it), a JSON array of strings otherwise.
        EnsureColumn(connection, "allowed_paths_json", "TEXT");
        EnsureColumn(connection, "forbidden_paths_json", "TEXT");
        // TASK-009 required checks: the approved ids (immutable, NULL = not set) and the stored per-check results.
        EnsureColumn(connection, "required_checks_json", "TEXT");
        EnsureColumn(connection, "checks_json", "TEXT");
        // TASK-010: the repository-relative files of the collected patch (JSON array; NULL = not recorded, every task before it).
        EnsureColumn(connection, "patch_files_json", "TEXT");
        // TASK-011a: the branch and commit the promotion created in the source repository (NULL = none, every task before it).
        EnsureColumn(connection, "commit_branch", "TEXT");
        EnsureColumn(connection, "commit_sha", "TEXT");
        // TASK-012: the WorkOrder the task was submitted for (immutable, hashed; NULL = not linked, every task before it).
        EnsureColumn(connection, "work_order_id", "TEXT");
        // TASK-011b: the local merge of the adopted branch (NULL merge_state = "none", every task before it).
        EnsureColumn(connection, "merge_state", "TEXT");
        EnsureColumn(connection, "merge_target", "TEXT");
        EnsureColumn(connection, "merge_target_sha", "TEXT");
        EnsureColumn(connection, "merge_tree_id", "TEXT");
        EnsureColumn(connection, "merge_approval_id", "TEXT");
        EnsureColumn(connection, "merge_commit_sha", "TEXT");
        EnsureColumn(connection, "merge_conflict_paths_json", "TEXT");
        EnsureColumn(connection, "merge_error", "TEXT");
        // TASK-016: the failures remembered for the repository when the task was created (JSON array; NULL = none, every task before it).
        EnsureColumn(connection, "prior_failures_json", "TEXT");
    }

    /// <summary>Adds a column only when missing (CREATE TABLE IF NOT EXISTS does not touch an existing table). Table and column names are code constants, never input.</summary>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Column name and definition go through SqlSchemaNames (fixed shapes or ArgumentException); the table is a code constant; no value is built into the SQL.")]
    private static void EnsureColumn(SqliteConnection connection, string column, string columnDefinitionSql)
    {
        SqlSchemaNames.Identifier(column);
        SqlSchemaNames.ColumnDefinition(columnDefinitionSql);
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(*) FROM pragma_table_info('coding_tasks') WHERE name = $column;";
            check.Parameters.AddWithValue("$column", column);
            if (Convert.ToInt64(check.ExecuteScalar(), CultureInfo.InvariantCulture) > 0)
            {
                return;
            }
        }

        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE coding_tasks ADD COLUMN {column} {columnDefinitionSql};";
        alter.ExecuteNonQuery();
    }

    public void Insert(CodingTaskRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!CodingTaskIds.IsValid(record.Id))
        {
            throw new ArgumentException("Invalid coding task id.", nameof(record));
        }

        // A task enters the pipeline only through the run approval: never created already approved, running or promoted.
        if (record.Status != CodingTaskStatus.PendingApproval)
        {
            throw new ArgumentException("A new coding task must be PendingApproval.", nameof(record));
        }

        if (string.IsNullOrWhiteSpace(record.RunApprovalId))
        {
            throw new ArgumentException("A run approval id is required.", nameof(record));
        }

        // Fail closed: an empty ResourceHash would make the approval layer treat the item as non-strict legacy,
        // and a hash that is not the payload's hash could never be matched by the strict comparison.
        if (!record.HasConsistentResourceHash())
        {
            throw new ArgumentException("ResourceHash is missing or does not match the task payload.", nameof(record));
        }

        ArgumentNullException.ThrowIfNull(record.SensitiveFlags);

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO coding_tasks (
                id, prompt, repository_id, base_sha, provider, timeout_ticks, max_turns, max_budget_usd, max_patch_bytes,
                max_files_changed, allow_build_test, status, error_code, run_approval_id, promotion_approval_id, patch_sha256,
                patch_bytes, files_changed, exit_code, duration_ticks, input_tokens, output_tokens, estimated_cost_usd,
                num_turns, result_excerpt, created_at, updated_at, resource_hash, write_tree_id, sensitive_flags_json,
                tripwire_findings, promotion_blocked, allowed_paths_json, forbidden_paths_json, required_checks_json, checks_json, patch_files_json, commit_branch, commit_sha, work_order_id, prior_failures_json)
            VALUES (
                $id, $prompt, $repositoryId, $baseSha, $provider, $timeoutTicks, $maxTurns, $maxBudget, $maxPatchBytes,
                $maxFiles, $allowBuildTest, $status, $errorCode, $runApprovalId, $promotionApprovalId, $patchSha256,
                $patchBytes, $filesChanged, $exitCode, $durationTicks, $inputTokens, $outputTokens, $cost,
                $numTurns, $excerpt, $createdAt, $updatedAt, $resourceHash, $writeTreeId, $flags,
                $tripwire, $promotionBlocked, $allowedPaths, $forbiddenPaths, $requiredChecks, $checks, $patchFiles, $commitBranch, $commitSha, $workOrderId, $priorFailures);
            """;
        Bind(command, record);
        command.ExecuteNonQuery();
    }

    public CodingTaskRecord? Get(string id)
    {
        if (!CodingTaskIds.IsValid(id))
        {
            return null;
        }

        using var connection = Open();
        return ReadById(connection, null, id);
    }

    public IReadOnlyList<CodingTaskRecord> List(int limit)
    {
        if (limit <= 0)
        {
            return [];
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM coding_tasks ORDER BY created_at DESC, id DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var results = new List<CodingTaskRecord>();
        while (reader.Read())
        {
            results.Add(Read(reader));
        }

        return results;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The WHERE clause joins fixed fragments and generated parameter names ($s0, $afterAt, ...); no caller text reaches the SQL, every value is bound.")]
    public IReadOnlyList<CodingTaskRecord> ListByStatus(
        IReadOnlyCollection<CodingTaskStatus> statuses,
        DateTimeOffset? since,
        DateTimeOffset? until,
        (DateTimeOffset CreatedAt, string Id)? after,
        int limit)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        if (limit <= 0 || statuses.Count == 0)
        {
            return [];
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        var names = new List<string>();
        var index = 0;
        foreach (var status in statuses)
        {
            var name = "$status" + index++.ToString(CultureInfo.InvariantCulture);
            names.Add(name);
            command.Parameters.AddWithValue(name, status.ToString());
        }

        var where = new List<string> { $"status IN ({string.Join(", ", names)})" };
        if (since is { } from)
        {
            where.Add("created_at >= $since");
            command.Parameters.AddWithValue("$since", FormatTime(from));
        }

        if (until is { } to)
        {
            where.Add("created_at < $until");
            command.Parameters.AddWithValue("$until", FormatTime(to));
        }

        if (after is { } cursor)
        {
            where.Add("(created_at > $afterAt OR (created_at = $afterAt AND id > $afterId))");
            command.Parameters.AddWithValue("$afterAt", FormatTime(cursor.CreatedAt));
            command.Parameters.AddWithValue("$afterId", cursor.Id);
        }

        // Only fixed fragments and parameter names are concatenated: no caller text reaches the SQL.
        command.CommandText = $"SELECT * FROM coding_tasks WHERE {string.Join(" AND ", where)} ORDER BY created_at ASC, id ASC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var results = new List<CodingTaskRecord>();
        while (reader.Read())
        {
            results.Add(Read(reader));
        }

        return results;
    }

    /// <summary>
    /// TASK-031: the finished tasks last updated before <paramref name="cutoff"/> that retention may delete: a terminal status only
    /// (never queued, running or awaiting an approval) and, for an adopted task, a merge that is settled: none or merged. A merge
    /// that is pending approval, conflicted or failed can still be retried by the owner, so it is kept.
    /// </summary>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "PurgePredicate is a code constant built from the terminal status enum names; the cutoff is a bound parameter.")]
    public IReadOnlyList<CodingTaskRecord> ListPurgeCandidates(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT * FROM coding_tasks WHERE {PurgePredicate} ORDER BY updated_at, id;";
        BindPurge(command, cutoff, id: null);
        using var reader = command.ExecuteReader();
        var results = new List<CodingTaskRecord>();
        while (reader.Read())
        {
            results.Add(Read(reader));
        }

        return results;
    }

    /// <summary>
    /// TASK-031: deletes the row of one purge candidate. The candidate conditions are re-checked in the same statement, so a task
    /// that left the terminal set or opened a merge since it was listed is not deleted (false).
    /// </summary>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "PurgePredicate is a code constant built from the terminal status enum names; the id (validated by CodingTaskIds) and cutoff are bound parameters.")]
    public bool TryDeletePurgeCandidate(string id, DateTimeOffset cutoff)
    {
        if (!CodingTaskIds.IsValid(id))
        {
            return false;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"DELETE FROM coding_tasks WHERE id=$id AND {PurgePredicate};";
        BindPurge(command, cutoff, id);
        return command.ExecuteNonQuery() == 1;
    }

    private static readonly string[] TerminalStatusNames = CodingTaskTransitions.TerminalStatuses.Select(static s => s.ToString()).ToArray();

    private static string PurgePredicate =>
        "status IN (" + string.Join(", ", TerminalStatusNames.Select(static (_, i) => "$t" + i.ToString(CultureInfo.InvariantCulture))) + ")"
        + " AND updated_at < $cutoff AND COALESCE(merge_state, 'none') IN ($mergeNone, $mergeDone)";

    private static void BindPurge(SqliteCommand command, DateTimeOffset cutoff, string? id)
    {
        for (var i = 0; i < TerminalStatusNames.Length; i++)
        {
            command.Parameters.AddWithValue("$t" + i.ToString(CultureInfo.InvariantCulture), TerminalStatusNames[i]);
        }

        command.Parameters.AddWithValue("$cutoff", FormatTime(cutoff));
        command.Parameters.AddWithValue("$mergeNone", CodingTaskMergeStates.None);
        command.Parameters.AddWithValue("$mergeDone", CodingTaskMergeStates.Merged);
        if (id is not null)
        {
            command.Parameters.AddWithValue("$id", id);
        }
    }

    public bool TryTransition(string id, CodingTaskStatus from, CodingTaskStatus to, Func<CodingTaskRecord, CodingTaskRecord>? mutate = null)
    {
        if (!CodingTaskIds.IsValid(id) || !CodingTaskTransitions.IsAllowed(from, to))
        {
            return false;
        }

        using var connection = Open();
        // BEGIN IMMEDIATE: take the write lock before reading, so the read-mutate-write cycle cannot interleave
        // with another writer. The UPDATE below is still conditional on the status (compare-and-set).
        using var transaction = connection.BeginTransaction(deferred: false);
        var current = ReadById(connection, transaction, id);
        if (current is null || current.Status != from)
        {
            return false;
        }

        var next = current;
        if (mutate is not null)
        {
            next = mutate(current) ?? throw new InvalidOperationException("The mutate delegate returned null.");
            EnsureImmutableFieldsUnchanged(current, next);
        }

        // Defense in depth for the promotion gate (checked on the resulting record, so a mutate cannot sneak around it).
        if (next.PromotionBlocked && to is CodingTaskStatus.PromotionPending or CodingTaskStatus.Adopted)
        {
            return false;
        }

        next = next with { Status = to, UpdatedAt = _time.GetUtcNow() };

        using var update = connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = """
            UPDATE coding_tasks SET
                status=$status, error_code=$errorCode, promotion_approval_id=$promotionApprovalId, patch_sha256=$patchSha256,
                patch_bytes=$patchBytes, files_changed=$filesChanged, exit_code=$exitCode, duration_ticks=$durationTicks,
                input_tokens=$inputTokens, output_tokens=$outputTokens, estimated_cost_usd=$cost, num_turns=$numTurns,
                result_excerpt=$excerpt, updated_at=$updatedAt, write_tree_id=$writeTreeId, sensitive_flags_json=$flags,
                tripwire_findings=$tripwire, promotion_blocked=$promotionBlocked, checks_json=$checks, patch_files_json=$patchFiles,
                commit_branch=$commitBranch, commit_sha=$commitSha
            WHERE id=$id AND status=$from;
            """;
        BindMutable(update, next);
        update.Parameters.AddWithValue("$id", id);
        update.Parameters.AddWithValue("$from", from.ToString());
        if (update.ExecuteNonQuery() != 1)
        {
            return false;
        }

        transaction.Commit();
        return true;
    }

    public bool TryUpdateMerge(string id, string expectedState, CodingTaskMerge next, string? expectedApprovalId = null)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (!CodingTaskIds.IsValid(id) || !CodingTaskMergeTransitions.IsAllowed(expectedState, next.State))
        {
            return false;
        }

        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var current = ReadById(connection, transaction, id);
        var currentMerge = current?.Merge;
        if (current is null
            || current.Status != CodingTaskStatus.Adopted
            || !string.Equals(currentMerge?.State ?? CodingTaskMergeStates.None, expectedState, StringComparison.Ordinal)
            || currentMerge?.CommitSha is not null
            || (expectedApprovalId is not null && !string.Equals(currentMerge?.ApprovalId, expectedApprovalId, StringComparison.Ordinal)))
        {
            return false;
        }

        using var update = connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = """
            UPDATE coding_tasks SET
                merge_state=$mergeState, merge_target=$mergeTarget, merge_target_sha=$mergeTargetSha, merge_tree_id=$mergeTreeId,
                merge_approval_id=$mergeApprovalId, merge_commit_sha=$mergeCommitSha, merge_conflict_paths_json=$mergeConflictPaths,
                merge_error=$mergeError, updated_at=$updatedAt
            WHERE id=$id AND status=$adopted;
            """;
        update.Parameters.AddWithValue("$mergeState", next.State);
        update.Parameters.AddWithValue("$mergeTarget", DbValue(next.Target));
        update.Parameters.AddWithValue("$mergeTargetSha", DbValue(next.TargetSha));
        update.Parameters.AddWithValue("$mergeTreeId", DbValue(next.TreeId));
        update.Parameters.AddWithValue("$mergeApprovalId", DbValue(next.ApprovalId));
        update.Parameters.AddWithValue("$mergeCommitSha", DbValue(next.CommitSha));
        update.Parameters.AddWithValue("$mergeConflictPaths", DbValue(next.ConflictPaths is null ? null : JsonSerializer.Serialize(next.ConflictPaths.Take(CodingTaskMerge.MaxConflictPaths))));
        update.Parameters.AddWithValue("$mergeError", DbValue(next.Error));
        update.Parameters.AddWithValue("$updatedAt", FormatTime(_time.GetUtcNow()));
        update.Parameters.AddWithValue("$id", id);
        update.Parameters.AddWithValue("$adopted", CodingTaskStatus.Adopted.ToString());
        if (update.ExecuteNonQuery() != 1)
        {
            return false;
        }

        transaction.Commit();
        return true;
    }

    private static void EnsureImmutableFieldsUnchanged(CodingTaskRecord current, CodingTaskRecord next)
    {
        if (!string.Equals(current.Id, next.Id, StringComparison.Ordinal)
            || !string.Equals(current.ResourceHash, next.ResourceHash, StringComparison.Ordinal)
            || !string.Equals(current.Prompt, next.Prompt, StringComparison.Ordinal)
            || !string.Equals(current.RepositoryId, next.RepositoryId, StringComparison.Ordinal)
            || !string.Equals(current.BaseSha, next.BaseSha, StringComparison.Ordinal)
            || current.Provider != next.Provider
            || current.Limits != next.Limits
            || !PathListsEqual(current.AllowedPaths, next.AllowedPaths)
            || !PathListsEqual(current.ForbiddenPaths, next.ForbiddenPaths)
            || !PathListsEqual(current.RequiredChecks, next.RequiredChecks)
            || !string.Equals(current.WorkOrderId, next.WorkOrderId, StringComparison.Ordinal)
            || !string.Equals(current.RunApprovalId, next.RunApprovalId, StringComparison.Ordinal)
            || current.CreatedAt != next.CreatedAt)
        {
            throw new InvalidOperationException("A coding task transition cannot change the id, the approved inputs or the resource hash.");
        }

        // PromotionBlocked only ever goes false -> true; the patch digest and write-tree id the promotion hash binds are write-once.
        if (current.PromotionBlocked && !next.PromotionBlocked)
        {
            throw new InvalidOperationException("PromotionBlocked cannot be cleared once set.");
        }

        if ((current.WriteTreeId is not null && !string.Equals(current.WriteTreeId, next.WriteTreeId, StringComparison.Ordinal))
            || (current.PatchSha256 is not null && !string.Equals(current.PatchSha256, next.PatchSha256, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("WriteTreeId and PatchSha256 cannot change once set.");
        }

        // The patch file list is recorded together with the patch digest and, like it, never rewritten.
        if (current.PatchFiles is not null && !PathListsEqual(current.PatchFiles, next.PatchFiles))
        {
            throw new InvalidOperationException("PatchFiles cannot change once set.");
        }

        // The commit the promotion created is recorded once, with the move to Adopted, and never rewritten.
        if ((current.CommitBranch is not null && !string.Equals(current.CommitBranch, next.CommitBranch, StringComparison.Ordinal))
            || (current.CommitSha is not null && !string.Equals(current.CommitSha, next.CommitSha, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("CommitBranch and CommitSha cannot change once set.");
        }

        ArgumentNullException.ThrowIfNull(next.SensitiveFlags);
    }

    private static bool PathListsEqual(IReadOnlyList<string>? left, IReadOnlyList<string>? right) =>
        left is null || right is null ? left is null && right is null : left.SequenceEqual(right, StringComparer.Ordinal);

    private static void Bind(SqliteCommand command, CodingTaskRecord record)
    {
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$prompt", record.Prompt);
        command.Parameters.AddWithValue("$repositoryId", record.RepositoryId);
        command.Parameters.AddWithValue("$baseSha", record.BaseSha);
        command.Parameters.AddWithValue("$provider", record.Provider.ToString());
        command.Parameters.AddWithValue("$timeoutTicks", record.Limits.Timeout.Ticks);
        command.Parameters.AddWithValue("$maxTurns", record.Limits.MaxTurns);
        command.Parameters.AddWithValue("$maxBudget", DbValue(record.Limits.MaxBudgetUsd?.ToString(CultureInfo.InvariantCulture)));
        command.Parameters.AddWithValue("$maxPatchBytes", record.Limits.MaxPatchBytes);
        command.Parameters.AddWithValue("$maxFiles", record.Limits.MaxFilesChanged);
        command.Parameters.AddWithValue("$allowBuildTest", record.Limits.AllowBuildTest ? 1 : 0);
        command.Parameters.AddWithValue("$runApprovalId", record.RunApprovalId);
        command.Parameters.AddWithValue("$createdAt", FormatTime(record.CreatedAt));
        command.Parameters.AddWithValue("$resourceHash", record.ResourceHash);
        command.Parameters.AddWithValue("$allowedPaths", DbValue(record.AllowedPaths is null ? null : JsonSerializer.Serialize(record.AllowedPaths)));
        command.Parameters.AddWithValue("$forbiddenPaths", DbValue(record.ForbiddenPaths is null ? null : JsonSerializer.Serialize(record.ForbiddenPaths)));
        command.Parameters.AddWithValue("$requiredChecks", DbValue(record.RequiredChecks is null ? null : JsonSerializer.Serialize(record.RequiredChecks)));
        command.Parameters.AddWithValue("$workOrderId", DbValue(record.WorkOrderId));
        command.Parameters.AddWithValue("$priorFailures", DbValue(record.PriorFailures is null ? null : JsonSerializer.Serialize(record.PriorFailures, RyzhukJson.Options)));
        BindMutable(command, record);
    }

    private static void BindMutable(SqliteCommand command, CodingTaskRecord record)
    {
        command.Parameters.AddWithValue("$status", record.Status.ToString());
        command.Parameters.AddWithValue("$errorCode", DbValue(record.ErrorCode));
        command.Parameters.AddWithValue("$promotionApprovalId", DbValue(record.PromotionApprovalId));
        command.Parameters.AddWithValue("$patchSha256", DbValue(record.PatchSha256));
        command.Parameters.AddWithValue("$patchBytes", DbValue(record.PatchBytes));
        command.Parameters.AddWithValue("$filesChanged", DbValue(record.FilesChanged));
        command.Parameters.AddWithValue("$exitCode", DbValue(record.ExitCode));
        command.Parameters.AddWithValue("$durationTicks", DbValue(record.Duration?.Ticks));
        command.Parameters.AddWithValue("$inputTokens", DbValue(record.InputTokens));
        command.Parameters.AddWithValue("$outputTokens", DbValue(record.OutputTokens));
        command.Parameters.AddWithValue("$cost", DbValue(record.EstimatedCostUsd?.ToString(CultureInfo.InvariantCulture)));
        command.Parameters.AddWithValue("$numTurns", DbValue(record.NumTurns));
        command.Parameters.AddWithValue("$excerpt", DbValue(record.ResultExcerpt));
        command.Parameters.AddWithValue("$updatedAt", FormatTime(record.UpdatedAt));
        command.Parameters.AddWithValue("$writeTreeId", DbValue(record.WriteTreeId));
        command.Parameters.AddWithValue("$flags", JsonSerializer.Serialize(record.SensitiveFlags));
        command.Parameters.AddWithValue("$tripwire", DbValue(record.TripwireFindings));
        command.Parameters.AddWithValue("$promotionBlocked", record.PromotionBlocked ? 1 : 0);
        command.Parameters.AddWithValue("$checks", DbValue(record.Checks is null ? null : JsonSerializer.Serialize(record.Checks, RyzhukJson.Options)));
        command.Parameters.AddWithValue("$patchFiles", DbValue(record.PatchFiles is null ? null : JsonSerializer.Serialize(record.PatchFiles)));
        command.Parameters.AddWithValue("$commitBranch", DbValue(record.CommitBranch));
        command.Parameters.AddWithValue("$commitSha", DbValue(record.CommitSha));
    }

    private static object DbValue(object? value) => value ?? DBNull.Value;

    private static string FormatTime(DateTimeOffset value) => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTime(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static CodingTaskRecord? ReadById(SqliteConnection connection, SqliteTransaction? transaction, string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT * FROM coding_tasks WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    private static CodingTaskRecord Read(SqliteDataReader reader)
    {
        string? Text(string column) => reader.IsDBNull(reader.GetOrdinal(column)) ? null : reader.GetString(reader.GetOrdinal(column));
        long? Long(string column) => reader.IsDBNull(reader.GetOrdinal(column)) ? null : reader.GetInt64(reader.GetOrdinal(column));
        string Required(string column) => reader.GetString(reader.GetOrdinal(column));
        string[]? Paths(string column) => Text(column) is { } json ? JsonSerializer.Deserialize<string[]>(json) : null;

        var limits = new CodingTaskLimits(
            TimeSpan.FromTicks(reader.GetInt64(reader.GetOrdinal("timeout_ticks"))),
            reader.GetInt32(reader.GetOrdinal("max_turns")),
            Text("max_budget_usd") is { } budget ? decimal.Parse(budget, NumberStyles.Number, CultureInfo.InvariantCulture) : null,
            reader.GetInt64(reader.GetOrdinal("max_patch_bytes")),
            reader.GetInt32(reader.GetOrdinal("max_files_changed")),
            reader.GetInt32(reader.GetOrdinal("allow_build_test")) != 0);

        return new CodingTaskRecord(
            Required("id"),
            Required("prompt"),
            Required("repository_id"),
            Required("base_sha"),
            ParseEnum<CodingAgentProvider>(Required("provider")),
            limits,
            ParseEnum<CodingTaskStatus>(Required("status")),
            Text("error_code"),
            Required("run_approval_id"),
            Text("promotion_approval_id"),
            Text("patch_sha256"),
            Long("patch_bytes"),
            (int?)Long("files_changed"),
            (int?)Long("exit_code"),
            Long("duration_ticks") is { } ticks ? TimeSpan.FromTicks(ticks) : null,
            Long("input_tokens"),
            Long("output_tokens"),
            Text("estimated_cost_usd") is { } cost ? decimal.Parse(cost, NumberStyles.Number, CultureInfo.InvariantCulture) : null,
            (int?)Long("num_turns"),
            Text("result_excerpt"),
            ParseTime(Required("created_at")),
            ParseTime(Required("updated_at")),
            Required("resource_hash"),
            JsonSerializer.Deserialize<string[]>(Required("sensitive_flags_json")) ?? [],
            Text("write_tree_id"),
            Text("tripwire_findings"),
            reader.GetInt32(reader.GetOrdinal("promotion_blocked")) != 0,
            Paths("allowed_paths_json"),
            Paths("forbidden_paths_json"),
            Paths("required_checks_json"),
            Text("checks_json") is { } checks ? JsonSerializer.Deserialize<CodingTaskCheckResult[]>(checks, RyzhukJson.Options) : null,
            Paths("patch_files_json"),
            Text("commit_branch"),
            Text("commit_sha"),
            Text("work_order_id"),
            Text("merge_state") is { } mergeState
                ? new CodingTaskMerge(
                    mergeState, Text("merge_target"), Text("merge_target_sha"), Text("merge_tree_id"), Text("merge_approval_id"),
                    Text("merge_commit_sha"), Paths("merge_conflict_paths_json"), Text("merge_error"))
                : null,
            Text("prior_failures_json") is { } prior ? JsonSerializer.Deserialize<PriorFailure[]>(prior, RyzhukJson.Options) : null);
    }

    private static T ParseEnum<T>(string value) where T : struct, Enum =>
        Enum.TryParse<T>(value, ignoreCase: false, out var parsed) && Enum.IsDefined(parsed) && !char.IsDigit(value[0])
            ? parsed
            : throw new InvalidDataException($"Unknown {typeof(T).Name} value in coding_tasks.");

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
