using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Storage;

/// <summary>Una voce persistita dell'Owner Inbox proprio dell'assistente (T-016, requisito 6).</summary>
public sealed record ApprovalRecord
{
    public required string Id { get; init; }

    public required ApprovalKind Kind { get; init; }

    public required string ResourceRef { get; init; }

    public string ResourceHash { get; init; } = "";

    public required ApprovalState State { get; init; }

    public required string RequestedBy { get; init; }

    public required string Reason { get; init; }

    public required string CreatedAt { get; init; }

    public required string ExpiresAt { get; init; }

    public required string ActionKind { get; init; }

    public required string PayloadJson { get; init; }

    public bool SnapshotRequired { get; init; }

    public RiskClass? RiskClass { get; init; }

    public ApprovalItemDto ToDto() => new()
    {
        Id = Id,
        Kind = Kind,
        ResourceRef = ResourceRef,
        ResourceHash = ResourceHash,
        State = State,
        RequestedBy = RequestedBy,
        Reason = Reason,
        CreatedAt = CreatedAt,
        ExpiresAt = ExpiresAt,
        ActionKind = ActionKind,
    };
}

/// <summary>
/// Persistenza SQLite della coda di approvazioni (stesso file di SqliteAssistantStore,
/// tabella propria): tipo, richiedente, azione serializzata (payload_json, per rieseguirla
/// dopo l'approvazione), hash della risorsa al momento della richiesta, scadenza (T-016
/// requisito 6, stesso modello di ryzhuk_os/owner_inbox.py).
/// </summary>
public sealed class ApprovalStore
{
    private readonly string _connectionString;

    public ApprovalStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS approvals (
                id TEXT PRIMARY KEY,
                kind TEXT NOT NULL,
                resource_ref TEXT NOT NULL,
                resource_hash TEXT NOT NULL,
                state TEXT NOT NULL,
                requested_by TEXT NOT NULL,
                reason TEXT NOT NULL,
                created_at TEXT NOT NULL,
                expires_at TEXT NOT NULL,
                action_kind TEXT NOT NULL,
                payload_json TEXT NOT NULL,
                snapshot_required INTEGER NOT NULL
            );
            """;
        command.ExecuteNonQuery();

        // FEATS2-A: additive column for databases created before it existed (NULL = unknown).
        SqliteColumnMigration.AddColumnIfMissing(connection, "approvals", "risk_class", "TEXT");
    }

    public void Insert(ApprovalRecord record)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO approvals (id, kind, resource_ref, resource_hash, state, requested_by, reason, created_at, expires_at, action_kind, payload_json, snapshot_required, risk_class)
            VALUES ($id, $kind, $ref, $hash, $state, $by, $reason, $createdAt, $expiresAt, $actionKind, $payload, $snapshot, $risk);
            """;
        Bind(command, record);
        command.ExecuteNonQuery();
    }

    public void Update(ApprovalRecord record)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE approvals SET kind=$kind, resource_ref=$ref, resource_hash=$hash, state=$state,
                requested_by=$by, reason=$reason, created_at=$createdAt, expires_at=$expiresAt,
                action_kind=$actionKind, payload_json=$payload, snapshot_required=$snapshot, risk_class=$risk
            WHERE id = $id;
            """;
        Bind(command, record);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// With <paramref name="expectedPayloadJson"/> the same UPDATE also requires the stored payload to be exactly that text (compare-and-swap, TRUST10B2):
    /// a payload changed after the owner was shown it makes the transition fail instead of approving other content.
    /// Transizione atomica di stato: vince un solo chiamante concorrente (UPDATE condizionato
    /// su <paramref name="from"/>), gli altri ottengono false. Serve a rivendicare l'approvazione
    /// PRIMA di eseguire l'azione. Con <paramref name="notExpiredAt"/> la transizione richiede anche
    /// che la voce non sia scaduta in quell'istante, dentro lo stesso UPDATE (fail-closed: un
    /// <c>expires_at</c> non interpretabile da SQLite fa fallire la transizione). Il confronto usa
    /// julianday() su entrambi i lati, quindi non dipende dal formato testuale dell'offset.
    /// </summary>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The SQL text is one of two literals chosen by code; every value is a bound parameter.")]
    public bool TryTransitionState(string id, ApprovalState from, ApprovalState to, DateTimeOffset? notExpiredAt = null, string? expectedPayloadJson = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = notExpiredAt is null
            ? "UPDATE approvals SET state=$to WHERE id=$id AND state=$from;"
            : "UPDATE approvals SET state=$to WHERE id=$id AND state=$from AND julianday(expires_at) > julianday($now);";
        if (expectedPayloadJson is not null)
        {
            command.CommandText = command.CommandText.TrimEnd(';') + " AND payload_json = $payload;";
            command.Parameters.AddWithValue("$payload", expectedPayloadJson);
        }

        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$from", from.ToString());
        command.Parameters.AddWithValue("$to", to.ToString());
        if (notExpiredAt is { } now)
        {
            // 7 fractional digits like the stored expires_at ("O"), so both sides round the same way inside julianday().
            command.Parameters.AddWithValue("$now", now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff", System.Globalization.CultureInfo.InvariantCulture));
        }

        return command.ExecuteNonQuery() == 1;
    }

    private static void Bind(SqliteCommand command, ApprovalRecord record)
    {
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
        command.Parameters.AddWithValue("$risk", record.RiskClass is { } risk ? RyzhukJson.EnumLabel(risk) : DBNull.Value);
    }

    public ApprovalRecord? Get(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM approvals WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    public IReadOnlyList<ApprovalRecord> ListAll()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM approvals ORDER BY created_at DESC;";
        using var reader = command.ExecuteReader();
        var results = new List<ApprovalRecord>();
        while (reader.Read())
        {
            results.Add(Read(reader));
        }

        return results;
    }

    /// <summary>QUALFIX1 S6 (R12): one newest-first page of the rows in <paramref name="state"/> (all states when null); <see cref="ListAll"/> keeps returning everything for internal callers.</summary>
    public Page<ApprovalRecord> ListPage(PageRequest page, ApprovalState? state = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT * FROM approvals
            WHERE ($state IS NULL OR state = $state)
              AND ($hasBefore = 0 OR created_at < $createdAt OR (created_at = $createdAt AND id < $id))
            ORDER BY created_at DESC, id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$state", state is { } st ? st.ToString() : DBNull.Value);
        command.Parameters.AddWithValue("$hasBefore", page.Before is null ? 0 : 1);
        command.Parameters.AddWithValue("$createdAt", page.Before?.CreatedAt ?? "");
        command.Parameters.AddWithValue("$id", page.Before?.Id ?? "");
        command.Parameters.AddWithValue("$limit", page.Limit + 1);
        using var reader = command.ExecuteReader();
        var rows = new List<ApprovalRecord>();
        while (reader.Read())
        {
            rows.Add(Read(reader));
        }

        var more = rows.Count > page.Limit;
        if (more)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        return new Page<ApprovalRecord>(rows, more ? new PageCursor(rows[^1].CreatedAt, rows[^1].Id).Encode() : null);
    }

    private static ApprovalRecord Read(SqliteDataReader reader)
    {
        var riskOrdinal = reader.GetOrdinal("risk_class");
        return Build(reader, reader.IsDBNull(riskOrdinal) ? null : reader.GetString(riskOrdinal));
    }

    private static ApprovalRecord Build(SqliteDataReader reader, string? riskLabel) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        Kind = Enum.Parse<ApprovalKind>(reader.GetString(reader.GetOrdinal("kind"))),
        ResourceRef = reader.GetString(reader.GetOrdinal("resource_ref")),
        ResourceHash = reader.GetString(reader.GetOrdinal("resource_hash")),
        State = Enum.Parse<ApprovalState>(reader.GetString(reader.GetOrdinal("state"))),
        RequestedBy = reader.GetString(reader.GetOrdinal("requested_by")),
        Reason = reader.GetString(reader.GetOrdinal("reason")),
        CreatedAt = reader.GetString(reader.GetOrdinal("created_at")),
        ExpiresAt = reader.GetString(reader.GetOrdinal("expires_at")),
        ActionKind = reader.GetString(reader.GetOrdinal("action_kind")),
        PayloadJson = reader.GetString(reader.GetOrdinal("payload_json")),
        SnapshotRequired = reader.GetInt32(reader.GetOrdinal("snapshot_required")) != 0,
        RiskClass = ParseRisk(riskLabel),
    };

    private static readonly Dictionary<string, RiskClass> RiskByLabel = Enum.GetValues<RiskClass>().ToDictionary(v => RyzhukJson.EnumLabel(v), StringComparer.Ordinal);

    /// <summary>An unrecognised label reads as unknown (null), never an exception.</summary>
    private static RiskClass? ParseRisk(string? label) => label is not null && RiskByLabel.TryGetValue(label, out var value) ? value : null;

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
