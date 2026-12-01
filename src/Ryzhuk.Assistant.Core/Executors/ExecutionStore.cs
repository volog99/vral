using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Executors;

/// <summary>
/// The ledger of executor runs (table <c>executor_runs</c> in the shared <c>assistant.db</c>, same one-connection-per-call pattern as
/// the budget) and the artifacts that hold what the executors answered (<c>executors/artifacts/&lt;id&gt;.txt</c> under the data root).
/// A run row has ids, status and cost only; the output text is an artifact so it never reaches the audit or a list.
/// </summary>
public sealed partial class ExecutionStore
{
    private const decimal MicroPerEuro = 1_000_000m;
    private const decimal MaxStoredEur = 1_000_000m;
    private const long MaxArtifactBytes = 4 * 1024 * 1024;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _connectionString;
    private readonly string _artifactDirectory;

    public ExecutionStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        _artifactDirectory = Path.Combine(paths.RootDirectory, "executors", "artifacts");
        EnsureSchema();
    }

    [GeneratedRegex(@"^art-[0-9a-f]{12}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex ArtifactIdPattern();

    public static string NewRunId() => "run-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

    public static bool IsArtifactId(string? id) => id is not null && id.Length == 16 && ArtifactIdPattern().IsMatch(id);

    public void Insert(ExecutionResult result)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO executor_runs (id, executor_id, status, reason, cost_micro, artifact_id, external_ref, approval_id, verdict, created_at)
            VALUES ($id, $executor, $status, $reason, $cost, $artifact, $external, $approval, $verdict, $created)
            """;
        command.Parameters.AddWithValue("$id", result.RunId);
        command.Parameters.AddWithValue("$executor", result.ExecutorId);
        command.Parameters.AddWithValue("$status", result.Status.ToString());
        command.Parameters.AddWithValue("$reason", result.ReasonCode);
        command.Parameters.AddWithValue("$cost", ToMicro(result.CostEur));
        command.Parameters.AddWithValue("$artifact", (object?)result.ArtifactId ?? DBNull.Value);
        command.Parameters.AddWithValue("$external", (object?)result.ExternalRef ?? DBNull.Value);
        command.Parameters.AddWithValue("$approval", (object?)result.ApprovalId ?? DBNull.Value);
        command.Parameters.AddWithValue("$verdict", result.Verdict.ToString());
        command.Parameters.AddWithValue("$created", result.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    public ExecutionResult? Get(string runId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, executor_id, status, reason, cost_micro, artifact_id, external_ref, approval_id, verdict, created_at FROM executor_runs WHERE id = $id";
        command.Parameters.AddWithValue("$id", runId);
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? new ExecutionResult(
                reader.GetString(0),
                reader.GetString(1),
                Enum.TryParse<ExecutionStatus>(reader.GetString(2), out var status) ? status : ExecutionStatus.Failed,
                reader.GetString(3),
                reader.GetInt64(4) / MicroPerEuro,
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                Enum.TryParse<ExecutionVerdict>(reader.GetString(8), out var verdict) ? verdict : ExecutionVerdict.Unverified,
                DateTimeOffset.Parse(reader.GetString(9), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind))
            : null;
    }

    /// <summary>Sets the brain's verdict on a stored run; false when there is no such run.</summary>
    public bool SetVerdict(string runId, ExecutionVerdict verdict)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        string executorId, statusText, oldVerdictText;
        long costMicro;
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT executor_id, status, verdict, cost_micro FROM executor_runs WHERE id = $id";
            read.Parameters.AddWithValue("$id", runId);
            using var reader = read.ExecuteReader();
            if (!reader.Read())
            {
                return false;
            }

            (executorId, statusText, oldVerdictText, costMicro) = (reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3));
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "UPDATE executor_runs SET verdict = $verdict WHERE id = $id";
            command.Parameters.AddWithValue("$verdict", verdict.ToString());
            command.Parameters.AddWithValue("$id", runId);
            if (command.ExecuteNonQuery() != 1)
            {
                return false;
            }
        }

        // EXEC2a: the stats move by the difference between what this run contributed before and after the verdict, so a repeated verdict counts once.
        if (Enum.TryParse<ExecutionStatus>(statusText, out var status) && Enum.TryParse<ExecutionVerdict>(oldVerdictText, out var oldVerdict))
        {
            var before = Contribution(status, oldVerdict);
            var after = Contribution(status, verdict);
            using var meta = connection.CreateCommand();
            meta.Transaction = transaction;
            meta.CommandText = "SELECT capability, latency_ms FROM executor_run_meta WHERE run_id = $id";
            meta.Parameters.AddWithValue("$id", runId);
            using var metaReader = meta.ExecuteReader();
            if (metaReader.Read() && (before != after))
            {
                var capability = metaReader.GetString(0);
                var latency = metaReader.GetInt64(1);
                metaReader.Close();
                var sign = (after.Counted ? 1 : 0) - (before.Counted ? 1 : 0);
                ApplyStats(connection, transaction, capability, executorId, sign, (after.Success ? 1 : 0) - (before.Success ? 1 : 0), sign * costMicro, sign * latency);
            }
        }

        transaction.Commit();
        return true;
    }

    /// <summary>Per executor: the runs that started (completed, submitted or failed) and the cost booked for all of them.</summary>
    public IReadOnlyDictionary<string, (int Runs, decimal CostEur)> Totals()
    {
        var totals = new Dictionary<string, (int, decimal)>(StringComparer.Ordinal);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT executor_id,
                   SUM(CASE WHEN status IN ('Completed', 'Submitted', 'Failed') THEN 1 ELSE 0 END),
                   SUM(cost_micro)
            FROM executor_runs GROUP BY executor_id
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            totals[reader.GetString(0)] = ((int)reader.GetInt64(1), reader.GetInt64(2) / MicroPerEuro);
        }

        return totals;
    }

    /// <summary>Stores <paramref name="text"/> as a new artifact (UTF-8, no BOM, written to a temp file and moved) and returns its id.</summary>
    public string WriteArtifact(string text)
    {
        Directory.CreateDirectory(_artifactDirectory);
        var id = "art-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));
        var path = Path.Combine(_artifactDirectory, id + ".txt");
        var temp = path + "." + Guid.NewGuid().ToString("n") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, Utf8.GetBytes(text));
            File.Move(temp, path, overwrite: false);
        }
        finally
        {
            File.Delete(temp);
        }

        return id;
    }

    /// <summary>The text of an artifact, or null for an id that is not ours (the id is matched against a strict pattern, never used as a path), a missing file or an oversized one.</summary>
    public string? ReadArtifact(string? id)
    {
        if (!IsArtifactId(id))
        {
            return null;
        }

        var path = Path.Combine(_artifactDirectory, id + ".txt");
        try
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length <= MaxArtifactBytes ? Utf8.GetString(File.ReadAllBytes(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static long ToMicro(decimal eur) =>
        decimal.ToInt64(Math.Round(Math.Clamp(eur, 0m, MaxStoredEur) * MicroPerEuro, MidpointRounding.AwayFromZero));

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS executor_runs (
                id TEXT PRIMARY KEY,
                executor_id TEXT NOT NULL,
                status TEXT NOT NULL,
                reason TEXT NOT NULL,
                cost_micro INTEGER NOT NULL,
                artifact_id TEXT,
                external_ref TEXT,
                approval_id TEXT,
                verdict TEXT NOT NULL,
                created_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_executor_runs_executor ON executor_runs (executor_id);
            """ + ChainSchema + DeferredSchema;
        command.ExecuteNonQuery();
    }
}
