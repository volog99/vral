using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TESTSPEED2: seeds many mission/approval rows in ONE SQLite transaction, test setup only. The stores open, commit and close
/// (WAL checkpoint) one connection per call, so 1000 single <c>Save</c>/<c>Insert</c> calls cost seconds. The column values are
/// bound exactly as <see cref="MissionStore.Save"/> / <see cref="ApprovalStore.Insert"/> bind them; the free-text redaction of
/// <c>Save</c> is skipped, so fixtures must carry no secrets (<see cref="BulkSeedTests"/> pins the equivalence with the store).
/// The store must have been constructed on <paramref name="databasePath"/> first (it owns the schema).
/// </summary>
internal static class BulkSeed
{
    public static void Missions(string databasePath, IEnumerable<MissionRecord> records)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO missions (id, goal, task_contract, working_folder, branch, repository_id, base_sha, git_dir, manifest_fingerprint_json, budget_cap_eur, spent_eur, deadline_utc, max_steps, max_review_cycles,
                acceptance_criteria_json, status, pause_reason, transcript_json, step_count, review_cycles,
                branch_created, diff, import_command, summary, pending_subtasks_json, created_at, updated_at)
            VALUES ($id, $goal, $taskContract, $workingFolder, $branch, $repositoryId, $baseSha, $gitDir, $manifestFingerprint, $budgetCap, $spent, $deadlineUtc, $maxSteps, $maxReviewCycles,
                $acceptance, $status, $pauseReason, $transcript, $stepCount, $reviewCycles,
                $branchCreated, $diff, $importCommand, $summary, $pendingSubtasks, $createdAt, $updatedAt);
            """;
        foreach (var record in records)
        {
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$id", record.Id);
            command.Parameters.AddWithValue("$goal", record.Goal);
            command.Parameters.AddWithValue("$taskContract", OrNull(record.TaskContract));
            command.Parameters.AddWithValue("$workingFolder", record.WorkingFolder);
            command.Parameters.AddWithValue("$branch", record.Branch);
            command.Parameters.AddWithValue("$repositoryId", OrNull(record.RepositoryId));
            command.Parameters.AddWithValue("$baseSha", OrNull(record.BaseSha));
            command.Parameters.AddWithValue("$gitDir", OrNull(record.GitDir));
            command.Parameters.AddWithValue("$manifestFingerprint", OrNull(record.ManifestFingerprintJson));
            command.Parameters.AddWithValue("$budgetCap", record.BudgetCapEur.ToString(CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$spent", record.SpentEur.ToString(CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$deadlineUtc", OrNull(record.DeadlineUtc));
            command.Parameters.AddWithValue("$maxSteps", (object?)record.MaxSteps ?? DBNull.Value);
            command.Parameters.AddWithValue("$maxReviewCycles", (object?)record.MaxReviewCycles ?? DBNull.Value);
            command.Parameters.AddWithValue("$acceptance", JsonSerializer.Serialize(record.AcceptanceCriteria, RyzhukJson.Options));
            command.Parameters.AddWithValue("$status", record.Status.ToString());
            command.Parameters.AddWithValue("$pauseReason", OrNull(record.PauseReason));
            command.Parameters.AddWithValue("$transcript", record.TranscriptJson);
            command.Parameters.AddWithValue("$stepCount", record.StepCount);
            command.Parameters.AddWithValue("$reviewCycles", record.ReviewCycles);
            command.Parameters.AddWithValue("$branchCreated", record.BranchCreated ? 1 : 0);
            command.Parameters.AddWithValue("$diff", OrNull(record.Diff));
            command.Parameters.AddWithValue("$importCommand", OrNull(record.ImportCommand));
            command.Parameters.AddWithValue("$summary", OrNull(record.Summary));
            command.Parameters.AddWithValue("$pendingSubtasks", JsonSerializer.Serialize(record.PendingSubTasks, RyzhukJson.Options));
            command.Parameters.AddWithValue("$createdAt", record.CreatedAt);
            command.Parameters.AddWithValue("$updatedAt", record.UpdatedAt);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public static void Approvals(string databasePath, IEnumerable<ApprovalRecord> records)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO approvals (id, kind, resource_ref, resource_hash, state, requested_by, reason, created_at, expires_at, action_kind, payload_json, snapshot_required)
            VALUES ($id, $kind, $ref, $hash, $state, $by, $reason, $createdAt, $expiresAt, $actionKind, $payload, $snapshot);
            """;
        foreach (var record in records)
        {
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$id", record.Id);
            command.Parameters.AddWithValue("$kind", record.Kind.ToString());
            command.Parameters.AddWithValue("$ref", record.ResourceRef);
            command.Parameters.AddWithValue("$hash", record.ResourceHash);
            command.Parameters.AddWithValue("$state", record.State.ToString());
            command.Parameters.AddWithValue("$by", record.RequestedBy);
            command.Parameters.AddWithValue("$reason", record.Reason);
            command.Parameters.AddWithValue("$createdAt", record.CreatedAt);
            command.Parameters.AddWithValue("$expiresAt", record.ExpiresAt);
            command.Parameters.AddWithValue("$actionKind", record.ActionKind);
            command.Parameters.AddWithValue("$payload", record.PayloadJson);
            command.Parameters.AddWithValue("$snapshot", record.SnapshotRequired ? 1 : 0);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static object OrNull(string? value) => (object?)value ?? DBNull.Value;
}
