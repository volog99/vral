using System.Globalization;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.OwnerRules;

/// <summary>
/// Owner rules register (TASK-047a1) in the shared <c>assistant.db</c>: <c>owner_rules</c> holds the current row, <c>owner_rule_versions</c>
/// is append-only (no UPDATE/DELETE path in code, and SQLite triggers abort both). Same pattern as <c>OpportunityStore</c>: one connection per
/// call, parameterised SQL, every write one <c>BEGIN IMMEDIATE</c> transaction (row + version, plus the caller's <c>beforeCommit</c> hook,
/// where the service writes its audit record so a failing audit rolls everything back). The id is <c>R-NNN</c>, allocated inside that transaction.
/// </summary>
public sealed class OwnerRuleStore
{
    private const string SelectRows = "SELECT id, seq, text, scope, effect, max_amount_eur, status, version, proposed_by, created_at, updated_at, activated_at, revoked_at FROM owner_rules";

    private readonly string _connectionString;

    public OwnerRuleStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    public static string FormatId(int seq) => "R-" + seq.ToString("D3", CultureInfo.InvariantCulture);

    public OwnerRule Insert(OwnerRuleInput input, string actor, DateTimeOffset now, Action<OwnerRule>? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        int seq;
        using (var next = connection.CreateCommand())
        {
            next.Transaction = transaction;
            next.CommandText = "SELECT COALESCE(MAX(seq), 0) + 1 FROM owner_rules";
            seq = Convert.ToInt32(next.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        var row = new OwnerRule(FormatId(seq), seq, input.Text, input.Scope, input.Effect, input.MaxAmountEur, OwnerRuleStatuses.Proposed, 1, actor, now, now, null, null);
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO owner_rules (id, seq, text, scope, effect, max_amount_eur, status, version, proposed_by, created_at, updated_at, activated_at, revoked_at)
                VALUES ($id, $seq, $text, $scope, $effect, $max, $status, $version, $by, $created, $updated, NULL, NULL)
                """;
            Bind(command, row);
            command.Parameters.AddWithValue("$seq", row.Seq);
            command.Parameters.AddWithValue("$by", row.ProposedBy);
            command.Parameters.AddWithValue("$created", Format(row.CreatedAt));
            command.ExecuteNonQuery();
        }

        AppendVersion(connection, transaction, row, "proposed", actor);
        beforeCommit?.Invoke(row);
        transaction.Commit();
        return row;
    }

    /// <summary>
    /// Reads the current row inside a write transaction, applies <paramref name="change"/> (which may throw to refuse), stores the result with
    /// version + 1 and appends one version row of kind <paramref name="eventName"/>. Null when the id does not exist.
    /// </summary>
    public OwnerRule? Mutate(string id, string eventName, string actor, Func<OwnerRule, OwnerRule> change, Action<OwnerRule>? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var current = Read(connection, transaction, id);
        if (current is null)
        {
            return null;
        }

        var next = change(current) with { Id = current.Id, Seq = current.Seq, CreatedAt = current.CreatedAt, ProposedBy = current.ProposedBy, Version = current.Version + 1 };
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE owner_rules SET text = $text, scope = $scope, effect = $effect, max_amount_eur = $max, status = $status, version = $version,
                    updated_at = $updated, activated_at = $activated, revoked_at = $revoked
                WHERE id = $id
                """;
            Bind(command, next);
            command.Parameters.AddWithValue("$activated", next.ActivatedAt is { } a ? Format(a) : DBNull.Value);
            command.Parameters.AddWithValue("$revoked", next.RevokedAt is { } r ? Format(r) : DBNull.Value);
            command.ExecuteNonQuery();
        }

        AppendVersion(connection, transaction, next, eventName, actor);
        beforeCommit?.Invoke(next);
        transaction.Commit();
        return next;
    }

    public OwnerRule? Get(string id)
    {
        using var connection = Open();
        return Read(connection, null, id);
    }

    /// <summary>Oldest first; a null <paramref name="status"/> lists every rule.</summary>
    public IReadOnlyList<OwnerRule> List(string? status, int limit)
    {
        if (limit <= 0)
        {
            return [];
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectRows + " WHERE ($status IS NULL OR status = $status) ORDER BY seq ASC LIMIT $limit";
        command.Parameters.AddWithValue("$status", (object?)status ?? DBNull.Value);
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var rows = new List<OwnerRule>();
        while (reader.Read())
        {
            rows.Add(ReadRow(reader));
        }

        return rows;
    }

    /// <summary>The active rules of one scope, oldest first: what the policy gate needs per call, without reading the whole register.</summary>
    public IReadOnlyList<OwnerRule> ListActiveForScope(string scope)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectRows + " WHERE status = 'active' AND scope = $scope ORDER BY seq ASC";
        command.Parameters.AddWithValue("$scope", scope);
        using var reader = command.ExecuteReader();
        var rows = new List<OwnerRule>();
        while (reader.Read())
        {
            rows.Add(ReadRow(reader));
        }

        return rows;
    }

    public IReadOnlyList<OwnerRuleVersion> History(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, rule_id, version, at, event, text, scope, effect, max_amount_eur, status, actor FROM owner_rule_versions WHERE rule_id = $id ORDER BY id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        var entries = new List<OwnerRuleVersion>();
        while (reader.Read())
        {
            entries.Add(new OwnerRuleVersion(
                reader.GetInt64(0), reader.GetString(1), reader.GetInt32(2), Parse(reader.GetString(3)), reader.GetString(4), reader.GetString(5), reader.GetString(6),
                reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetDouble(8), reader.GetString(9), reader.GetString(10)));
        }

        return entries;
    }

    private static OwnerRule? Read(SqliteConnection connection, SqliteTransaction? transaction, string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = SelectRows + " WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadRow(reader) : null;
    }

    private static void AppendVersion(SqliteConnection connection, SqliteTransaction transaction, OwnerRule row, string eventName, string actor)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO owner_rule_versions (rule_id, version, at, event, text, scope, effect, max_amount_eur, status, actor)
            VALUES ($id, $version, $at, $event, $text, $scope, $effect, $max, $status, $actor)
            """;
        command.Parameters.AddWithValue("$id", row.Id);
        command.Parameters.AddWithValue("$version", row.Version);
        command.Parameters.AddWithValue("$at", Format(row.UpdatedAt));
        command.Parameters.AddWithValue("$event", eventName);
        command.Parameters.AddWithValue("$text", row.Text);
        command.Parameters.AddWithValue("$scope", row.Scope);
        command.Parameters.AddWithValue("$effect", row.Effect);
        command.Parameters.AddWithValue("$max", row.MaxAmountEur is { } m ? m : DBNull.Value);
        command.Parameters.AddWithValue("$status", row.Status);
        command.Parameters.AddWithValue("$actor", actor);
        command.ExecuteNonQuery();
    }

    private static void Bind(SqliteCommand command, OwnerRule row)
    {
        command.Parameters.AddWithValue("$id", row.Id);
        command.Parameters.AddWithValue("$text", row.Text);
        command.Parameters.AddWithValue("$scope", row.Scope);
        command.Parameters.AddWithValue("$effect", row.Effect);
        command.Parameters.AddWithValue("$max", row.MaxAmountEur is { } m ? m : DBNull.Value);
        command.Parameters.AddWithValue("$status", row.Status);
        command.Parameters.AddWithValue("$version", row.Version);
        command.Parameters.AddWithValue("$updated", Format(row.UpdatedAt));
    }

    private static OwnerRule ReadRow(SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetInt32(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
        reader.IsDBNull(5) ? null : reader.GetDouble(5), reader.GetString(6), reader.GetInt32(7), reader.GetString(8),
        Parse(reader.GetString(9)), Parse(reader.GetString(10)),
        reader.IsDBNull(11) ? null : Parse(reader.GetString(11)), reader.IsDBNull(12) ? null : Parse(reader.GetString(12)));

    private static string Format(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset Parse(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS owner_rules (
                id TEXT PRIMARY KEY,
                seq INTEGER NOT NULL UNIQUE,
                text TEXT NOT NULL,
                scope TEXT NOT NULL,
                effect TEXT NOT NULL,
                max_amount_eur REAL,
                status TEXT NOT NULL,
                version INTEGER NOT NULL,
                proposed_by TEXT NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                activated_at TEXT,
                revoked_at TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_owner_rules_status_scope ON owner_rules (status, scope);
            CREATE TABLE IF NOT EXISTS owner_rule_versions (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                rule_id TEXT NOT NULL,
                version INTEGER NOT NULL,
                at TEXT NOT NULL,
                event TEXT NOT NULL,
                text TEXT NOT NULL,
                scope TEXT NOT NULL,
                effect TEXT NOT NULL,
                max_amount_eur REAL,
                status TEXT NOT NULL,
                actor TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_owner_rule_versions_rule ON owner_rule_versions (rule_id, id);
            CREATE TRIGGER IF NOT EXISTS owner_rule_versions_no_update BEFORE UPDATE ON owner_rule_versions
            BEGIN SELECT RAISE(ABORT, 'owner_rule_versions is append-only'); END;
            CREATE TRIGGER IF NOT EXISTS owner_rule_versions_no_delete BEFORE DELETE ON owner_rule_versions
            BEGIN SELECT RAISE(ABORT, 'owner_rule_versions is append-only'); END;
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
