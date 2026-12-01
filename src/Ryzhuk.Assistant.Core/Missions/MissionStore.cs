using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Missions;

/// <summary>Riga persistita di una missione (T-019b requisito 2): checkpoint SQLite dopo ogni passo, ripresa dopo riavvio (nessuno stato in memoria fra un passo e l'altro — ogni metodo di <see cref="MissionRunner"/> riapre da qui).</summary>
public sealed record MissionRecord
{
    public required string Id { get; init; }

    public required string Goal { get; init; }

    public string? TaskContract { get; init; }

    public required string WorkingFolder { get; init; }

    public required string Branch { get; init; }

    /// <summary>T-061 (RFC-020 §4): id del repository governato dal Command Broker/Worktree Manager quando la missione lavora in un worktree isolato; null = comportamento precedente (cartella di lavoro diretta, MissionCommandAllowList).</summary>
    public string? RepositoryId { get; init; }

    /// <summary>T-061 IMPORTANTE I1: SHA del commit da cui il worktree isolato e' stato creato (registrato una volta alla creazione, MAI aggiornato dopo — vedi <see cref="Worktree.WorktreeHandle.BaseSha"/>): base del diff per il revisore/GET /missions/{id}. Null per una missione senza RepositoryId o creata prima di I1.</summary>
    public string? BaseSha { get; init; }

    /// <summary>T-061 REVIEW2 N1 (BLOCCANTE, "il gitdir va persistito nel record della missione"): gitdir REALE catturato e verificato da <see cref="Worktree.GitWorktreeManager.CreateAsync"/> — la registrazione in memoria di <see cref="Broker.CommandAllowlistProvider"/> non sopravvive a un riavvio del processo, questo valore si', cosi' <c>AssistantApiHost.Build</c> puo' ri-registrarlo (<see cref="Worktree.IWorktreeManager.Reattach"/>) prima che il worker della coda riprenda la missione. Null per una missione senza RepositoryId o creata prima di N1.</summary>
    public string? GitDir { get; init; }

    /// <summary>T-061f requisito 5 (REVIEW3 R3, IMPORTANTE, migrazione E-09 — colonna nullable, nessuna riga esistente toccata): impronta SHA-256 dei manifest/file di build (<see cref="Broker.ManifestFingerprint"/>), JSON di <c>percorso relativo -&gt; hash</c>, calcolata UNA VOLTA alla creazione del worktree isolato (baseline immutabile, mai aggiornata dopo) e confrontata dal Command Broker prima di ogni comando <c>network: "install"</c>. Null = nessuna baseline registrata (missione precedente al requisito 5, o worktree non ancora creato): il Broker nega qualunque install finche' resta null, mai lo salta.</summary>
    public string? ManifestFingerprintJson { get; init; }

    public required decimal BudgetCapEur { get; init; }

    public decimal SpentEur { get; init; }

    public required IReadOnlyList<string> AcceptanceCriteria { get; init; }

    public required MissionStatus Status { get; init; }

    public string? PauseReason { get; init; }

    /// <summary>Trascrizione dei messaggi chat accumulata finora (JSON, <see cref="RyzhukOsChatMessage"/>[]): il checkpoint vero e proprio - la ripresa riparte da qui, non rifa' i passi gia' eseguiti.</summary>
    public required string TranscriptJson { get; init; }

    public int StepCount { get; init; }

    public int ReviewCycles { get; init; }

    /// <summary>TASK-044b1: the mission's own deadline (ISO 8601, UTC); null = the default of the global caps (created_at + MaxDurationHours). Written once at creation, never by a checkpoint save; never above the global cap (the engine clamps it).</summary>
    public string? DeadlineUtc { get; init; }

    /// <summary>TASK-044b1: the mission's own step ceiling compared with <see cref="StepCount"/>; null = the global cap. Written once at creation.</summary>
    public int? MaxSteps { get; init; }

    /// <summary>TASK-044b1: the mission's own ceiling compared with <see cref="ReviewCycles"/>; null = the global cap. Written once at creation.</summary>
    public int? MaxReviewCycles { get; init; }

    public bool BranchCreated { get; init; }

    public string? Diff { get; init; }

    /// <summary>T-061f requisito 8: comando che il proprietario esegue, dal proprio repository, per importare il branch consegnato (<c>git fetch "&lt;quarantena&gt;" rz/&lt;id&gt;:rz/&lt;id&gt;</c>) — impostato SOLO da <see cref="Quarantine.MissionQuarantine"/> quando la consegna in quarantena riesce (requisito 3); null finche' la missione non e' mai arrivata a awaiting_approval/completed, o se la consegna e' fallita (la missione e' allora Failed).</summary>
    public string? ImportCommand { get; init; }

    public string? Summary { get; init; }

    /// <summary>Sotto-compiti accodati da POST /runtime/tasks con mission_id (T-019b requisito 5), non ancora iniettati nella trascrizione: <see cref="MissionRunner"/> li consuma tutti al turno successivo, poi svuota la coda.</summary>
    public IReadOnlyList<string> PendingSubTasks { get; init; } = [];

    public required string CreatedAt { get; init; }

    public required string UpdatedAt { get; init; }
}

/// <summary>Un passo eseguito (T-019b requisito 2, criterio "ripresa da checkpoint"): per audit/debug, non e' lo stato di ripresa (quello e' MissionRecord.TranscriptJson).</summary>
public sealed record MissionStepRecord
{
    public required string MissionId { get; init; }

    public required int StepIndex { get; init; }

    public required string Kind { get; init; }

    public required string DetailJson { get; init; }

    public required string At { get; init; }
}

/// <summary>The outcome of <see cref="MissionStore.UpdateLimits"/>.</summary>
public enum MissionLimitsUpdateResult
{
    Updated,
    NotFound,

    /// <summary>The mission is completed, failed or cancelled: its limits are not changed any more.</summary>
    Terminal,
}

/// <summary>Persistenza SQLite delle missioni (stesso schema di pragma di <see cref="SnapshotStore"/>: WAL, un file condiviso, una connessione per chiamata).</summary>
public sealed class MissionStore
{
    private readonly string _connectionString;
    private readonly StoredSecretRedaction _redaction;

    /// <param name="redaction">SECFIX1 F7: redaction of every step payload before it is stored; null = the published secret patterns (production default).</param>
    public MissionStore(AssistantDataPaths paths, StoredSecretRedaction? redaction = null)
    {
        _redaction = redaction ?? StoredSecretRedaction.Default;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS missions (
                id TEXT PRIMARY KEY,
                goal TEXT NOT NULL,
                task_contract TEXT,
                working_folder TEXT NOT NULL,
                branch TEXT NOT NULL,
                budget_cap_eur TEXT NOT NULL,
                spent_eur TEXT NOT NULL,
                acceptance_criteria_json TEXT NOT NULL,
                status TEXT NOT NULL,
                pause_reason TEXT,
                transcript_json TEXT NOT NULL,
                step_count INTEGER NOT NULL,
                review_cycles INTEGER NOT NULL,
                branch_created INTEGER NOT NULL,
                diff TEXT,
                summary TEXT,
                pending_subtasks_json TEXT NOT NULL DEFAULT '[]',
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS mission_steps (
                mission_id TEXT NOT NULL,
                step_index INTEGER NOT NULL,
                kind TEXT NOT NULL,
                detail_json TEXT NOT NULL,
                at TEXT NOT NULL,
                PRIMARY KEY (mission_id, step_index, kind)
            );
            """;
        command.ExecuteNonQuery();
        EnsureColumn(connection, "missions", "pending_subtasks_json", "TEXT NOT NULL DEFAULT '[]'");
        // T-061 (RFC-020 §4): id del repository governato dal Command Broker/Worktree
        // Manager, nullable (E-09 espansione: colonna nuova nullable, nessuna riga
        // esistente toccata, nessuna rimozione).
        EnsureColumn(connection, "missions", "repository_id", "TEXT");
        // T-061 IMPORTANTE I1 (stessa migrazione E-09: colonna nullable, nessuna riga
        // esistente toccata): SHA base registrato alla creazione del worktree.
        EnsureColumn(connection, "missions", "base_sha", "TEXT");
        // T-061 REVIEW2 N1 (BLOCCANTE, stessa migrazione E-09): gitdir reale registrato
        // alla creazione del worktree, persistito per sopravvivere a un riavvio.
        EnsureColumn(connection, "missions", "git_dir", "TEXT");
        // T-061f requisito 5 (REVIEW3 R3, stessa migrazione E-09: colonna nullable,
        // nessuna riga esistente toccata): impronta SHA-256 dei manifest/file di
        // build, registrata alla creazione del worktree.
        EnsureColumn(connection, "missions", "manifest_fingerprint_json", "TEXT");
        // T-061f requisito 8 (stessa migrazione E-09): comando di import documentato
        // per il proprietario, registrato da MissionQuarantine quando la consegna in
        // quarantena riesce (requisito 3).
        EnsureColumn(connection, "missions", "import_command", "TEXT");
        // TASK-044b1 (same E-09 migration: nullable columns, no existing row touched): the per-mission level 4
        // limits. NULL = "use the owner's global cap", so every row written before this task keeps working.
        EnsureColumn(connection, "missions", "deadline_utc", "TEXT");
        EnsureColumn(connection, "missions", "max_steps", "INTEGER");
        EnsureColumn(connection, "missions", "max_review_cycles", "INTEGER");
    }

    /// <summary>Migrazione leggera per una colonna aggiunta dopo la prima release dello schema (T-019b requisito 5): CREATE TABLE IF NOT EXISTS non tocca una tabella gia' esistente creata da una versione precedente, quindi qui si verifica via PRAGMA table_info e si aggiunge la colonna solo se manca — nessun dato perso, nessuna tabella ricreata.</summary>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Table, column and definition go through SqlSchemaNames (fixed shapes or ArgumentException); callers pass code constants; no value is built into the SQL.")]
    private static void EnsureColumn(SqliteConnection connection, string table, string column, string columnDefinitionSql)
    {
        SqlSchemaNames.Identifier(table);
        SqlSchemaNames.Identifier(column);
        SqlSchemaNames.ColumnDefinition(columnDefinitionSql);
        using (var check = connection.CreateCommand())
        {
            check.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = $column;";
            check.Parameters.AddWithValue("$column", column);
            var exists = Convert.ToInt64(check.ExecuteScalar()) > 0;
            if (exists)
            {
                return;
            }
        }

        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {columnDefinitionSql};";
        alter.ExecuteNonQuery();
    }

    private object RedactedOrNull(string? text) => text is null ? DBNull.Value : _redaction.Text(text);

    /// <summary>
    /// Queues a sub-task with one atomic statement. The queue is deliberately absent from the ON CONFLICT clause of <see cref="Save"/>:
    /// the runner's checkpoint saves a snapshot taken before the model call and must not erase a sub-task queued meanwhile.
    /// False when the mission does not exist.
    /// </summary>
    public bool AppendSubTask(string missionId, string goal, string updatedAt)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE missions SET pending_subtasks_json = json_insert(pending_subtasks_json, '$[#]', $goal), updated_at = $updatedAt WHERE id = $id;";
        command.Parameters.AddWithValue("$goal", goal);
        command.Parameters.AddWithValue("$updatedAt", updatedAt);
        command.Parameters.AddWithValue("$id", missionId);
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>Takes the queued sub-tasks and empties the queue (compare-and-swap: an append racing the drain is retried, never lost).</summary>
    public IReadOnlyList<string> DrainSubTasks(string missionId)
    {
        using var connection = Open();
        while (true)
        {
            using var read = connection.CreateCommand();
            read.CommandText = "SELECT pending_subtasks_json FROM missions WHERE id = $id;";
            read.Parameters.AddWithValue("$id", missionId);
            if (read.ExecuteScalar() is not string json || json == "[]")
            {
                return [];
            }

            using var clear = connection.CreateCommand();
            clear.CommandText = "UPDATE missions SET pending_subtasks_json = '[]' WHERE id = $id AND pending_subtasks_json = $json;";
            clear.Parameters.AddWithValue("$id", missionId);
            clear.Parameters.AddWithValue("$json", json);
            if (clear.ExecuteNonQuery() > 0)
            {
                return System.Text.Json.JsonSerializer.Deserialize<List<string>>(json, RyzhukJson.Options) ?? [];
            }
        }
    }

    public void Save(MissionRecord record)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO missions (id, goal, task_contract, working_folder, branch, repository_id, base_sha, git_dir, manifest_fingerprint_json, budget_cap_eur, spent_eur, deadline_utc, max_steps, max_review_cycles,
                acceptance_criteria_json, status, pause_reason, transcript_json, step_count, review_cycles,
                branch_created, diff, import_command, summary, pending_subtasks_json, created_at, updated_at)
            VALUES ($id, $goal, $taskContract, $workingFolder, $branch, $repositoryId, $baseSha, $gitDir, $manifestFingerprint, $budgetCap, $spent, $deadlineUtc, $maxSteps, $maxReviewCycles,
                $acceptance, $status, $pauseReason, $transcript, $stepCount, $reviewCycles,
                $branchCreated, $diff, $importCommand, $summary, $pendingSubtasks, $createdAt, $updatedAt)
            ON CONFLICT(id) DO UPDATE SET
                status=excluded.status, pause_reason=excluded.pause_reason, spent_eur=excluded.spent_eur,
                transcript_json=excluded.transcript_json, step_count=excluded.step_count,
                review_cycles=excluded.review_cycles, branch_created=excluded.branch_created,
                diff=excluded.diff, import_command=excluded.import_command, summary=excluded.summary,
                updated_at=excluded.updated_at;
            """;
        // TASK-044b1: deadline_utc/max_steps/max_review_cycles are likewise absent from the UPDATE: the engine's
        // checkpoint saves can never move a limit (only the owner-only service of 044b2 does, through UpdateLimits).
        // base_sha/git_dir/manifest_fingerprint_json NON sono nella clausola ON
        // CONFLICT UPDATE (T-061 I1/REVIEW2 N1, T-061f requisito 5): si registrano una
        // volta alla creazione e non cambiano mai piu' per il resto della vita della
        // missione - un UPDATE li lascerebbe cosi' com'e' comunque (stesso valore), ma
        // ometterli dalla SET rende esplicito che sono immutabili dopo l'INSERT (la
        // baseline dell'impronta manifest, in particolare, deve restare quella
        // catturata alla creazione: e' cio' con cui ogni install successivo si
        // confronta).
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$goal", record.Goal);
        command.Parameters.AddWithValue("$taskContract", (object?)record.TaskContract ?? DBNull.Value);
        command.Parameters.AddWithValue("$workingFolder", record.WorkingFolder);
        command.Parameters.AddWithValue("$branch", record.Branch);
        command.Parameters.AddWithValue("$repositoryId", (object?)record.RepositoryId ?? DBNull.Value);
        command.Parameters.AddWithValue("$baseSha", (object?)record.BaseSha ?? DBNull.Value);
        command.Parameters.AddWithValue("$gitDir", (object?)record.GitDir ?? DBNull.Value);
        command.Parameters.AddWithValue("$manifestFingerprint", (object?)record.ManifestFingerprintJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$budgetCap", record.BudgetCapEur.ToString(System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$spent", record.SpentEur.ToString(System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$deadlineUtc", (object?)record.DeadlineUtc ?? DBNull.Value);
        command.Parameters.AddWithValue("$maxSteps", (object?)record.MaxSteps ?? DBNull.Value);
        command.Parameters.AddWithValue("$maxReviewCycles", (object?)record.MaxReviewCycles ?? DBNull.Value);
        command.Parameters.AddWithValue("$acceptance", System.Text.Json.JsonSerializer.Serialize(record.AcceptanceCriteria, RyzhukJson.Options));
        command.Parameters.AddWithValue("$status", record.Status.ToString());
        // SECFIX1 F7 (slice 4 review): the free-text columns are redacted HERE, at the single persistence sink, whoever built the record
        // (the review diff carries context lines of tracked files; the reviewer verdict and pause reasons quote tool output).
        command.Parameters.AddWithValue("$pauseReason", RedactedOrNull(record.PauseReason));
        command.Parameters.AddWithValue("$transcript", _redaction.Json(record.TranscriptJson));
        command.Parameters.AddWithValue("$stepCount", record.StepCount);
        command.Parameters.AddWithValue("$reviewCycles", record.ReviewCycles);
        command.Parameters.AddWithValue("$branchCreated", record.BranchCreated ? 1 : 0);
        command.Parameters.AddWithValue("$diff", RedactedOrNull(record.Diff));
        command.Parameters.AddWithValue("$importCommand", (object?)record.ImportCommand ?? DBNull.Value);
        command.Parameters.AddWithValue("$summary", RedactedOrNull(record.Summary));
        command.Parameters.AddWithValue("$pendingSubtasks", System.Text.Json.JsonSerializer.Serialize(record.PendingSubTasks, RyzhukJson.Options));
        command.Parameters.AddWithValue("$createdAt", record.CreatedAt);
        command.Parameters.AddWithValue("$updatedAt", record.UpdatedAt);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// The approve of an awaiting mission as a compare-and-swap (TRUST10B2): one UPDATE that applies only while the mission is still awaiting approval
    /// and its <c>updated_at</c> is the one that was hashed. False when the mission changed (or was resolved) in between; nothing is written then.
    /// </summary>
    public bool TryApprove(MissionRecord approved, string expectedUpdatedAt)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE missions SET status=$status, pause_reason=$pauseReason, summary=$summary, updated_at=$updatedAt WHERE id=$id AND status=$from AND updated_at=$expected;";
        command.Parameters.AddWithValue("$status", approved.Status.ToString());
        command.Parameters.AddWithValue("$pauseReason", RedactedOrNull(approved.PauseReason));
        command.Parameters.AddWithValue("$summary", RedactedOrNull(approved.Summary));
        command.Parameters.AddWithValue("$updatedAt", approved.UpdatedAt);
        command.Parameters.AddWithValue("$id", approved.Id);
        command.Parameters.AddWithValue("$from", MissionStatus.AwaitingApproval.ToString());
        command.Parameters.AddWithValue("$expected", expectedUpdatedAt);
        return command.ExecuteNonQuery() == 1;
    }

    /// <summary>
    /// TASK-044b2: THE ONLY way to change the four limit columns of an existing mission (budget, deadline, steps, review cycles);
    /// <see cref="Save"/> never does. All four values are written as given (a null clears an optional one back to the global cap).
    /// One statement, so the terminal-state check and the write cannot be separated by a concurrent checkpoint. The status, the
    /// pause reason and the progress are not touched: raising a limit never resumes a mission. The values are NOT validated here;
    /// the caller (<c>MissionLimitsAdmin</c>) validates them against the owner's caps first.
    /// </summary>
    public MissionLimitsUpdateResult UpdateLimits(string id, decimal budgetCapEur, string? deadlineUtc, int? maxSteps, int? maxReviewCycles)
    {
        ArgumentNullException.ThrowIfNull(id);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE missions SET budget_cap_eur = $budgetCap, deadline_utc = $deadlineUtc, max_steps = $maxSteps, max_review_cycles = $maxReviewCycles,
                updated_at = $updatedAt
            WHERE id = $id AND status NOT IN ('Completed', 'Failed', 'Cancelled');
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$budgetCap", budgetCapEur.ToString(System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$deadlineUtc", (object?)deadlineUtc ?? DBNull.Value);
        command.Parameters.AddWithValue("$maxSteps", (object?)maxSteps ?? DBNull.Value);
        command.Parameters.AddWithValue("$maxReviewCycles", (object?)maxReviewCycles ?? DBNull.Value);
        command.Parameters.AddWithValue("$updatedAt", DateTimeOffset.UtcNow.ToString("O"));
        if (command.ExecuteNonQuery() > 0)
        {
            return MissionLimitsUpdateResult.Updated;
        }

        using var exists = connection.CreateCommand();
        exists.CommandText = "SELECT COUNT(*) FROM missions WHERE id = $id;";
        exists.Parameters.AddWithValue("$id", id);
        return Convert.ToInt64(exists.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) > 0
            ? MissionLimitsUpdateResult.Terminal
            : MissionLimitsUpdateResult.NotFound;
    }

    public MissionRecord? Get(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM missions WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    public IReadOnlyList<MissionRecord> ListAll()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM missions ORDER BY created_at DESC;";
        using var reader = command.ExecuteReader();
        var results = new List<MissionRecord>();
        while (reader.Read())
        {
            results.Add(Read(reader));
        }

        return results;
    }

    /// <summary>QUALFIX1 S6 (R12): one newest-first page (keyset on <c>created_at, id</c>); <see cref="ListAll"/> keeps returning everything for internal callers.</summary>
    public Page<MissionRecord> ListPage(PageRequest page)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM missions"
            + (page.Before is null ? "" : " WHERE (created_at < $createdAt OR (created_at = $createdAt AND id < $id))")
            + " ORDER BY created_at DESC, id DESC LIMIT $limit;";
        if (page.Before is { } before)
        {
            command.Parameters.AddWithValue("$createdAt", before.CreatedAt);
            command.Parameters.AddWithValue("$id", before.Id);
        }

        command.Parameters.AddWithValue("$limit", page.Limit + 1);
        using var reader = command.ExecuteReader();
        var rows = new List<MissionRecord>();
        while (reader.Read())
        {
            rows.Add(Read(reader));
        }

        var more = rows.Count > page.Limit;
        if (more)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        return new Page<MissionRecord>(rows, more ? new PageCursor(rows[^1].CreatedAt, rows[^1].Id).Encode() : null);
    }

    public void AppendStep(string missionId, int stepIndex, string kind, string detailJson)
    {
        using var connection = Open();
        if (kind == "tool_call")
        {
            // One turn can run several tool calls under the same StepCount and the key is (mission, index, kind): a taken slot would be
            // overwritten and its call lost from the history, so a call takes the next free index instead.
            using var next = connection.CreateCommand();
            next.CommandText = "SELECT MAX(step_index) FROM mission_steps WHERE mission_id = $missionId AND kind = 'tool_call' AND step_index >= $stepIndex;";
            next.Parameters.AddWithValue("$missionId", missionId);
            next.Parameters.AddWithValue("$stepIndex", stepIndex);
            if (next.ExecuteScalar() is long taken)
            {
                stepIndex = (int)taken + 1;
            }
        }

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR REPLACE INTO mission_steps (mission_id, step_index, kind, detail_json, at)
            VALUES ($missionId, $stepIndex, $kind, $detail, $at);
            """;
        command.Parameters.AddWithValue("$missionId", missionId);
        command.Parameters.AddWithValue("$stepIndex", stepIndex);
        command.Parameters.AddWithValue("$kind", kind);
        // SECFIX1 F7: every step payload (tool arguments, tool output, reasons) is redacted at this sink, valid JSON in, valid JSON out.
        command.Parameters.AddWithValue("$detail", _redaction.Json(detailJson));
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<MissionStepRecord> ListSteps(string missionId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM mission_steps WHERE mission_id = $missionId ORDER BY step_index ASC;";
        command.Parameters.AddWithValue("$missionId", missionId);
        using var reader = command.ExecuteReader();
        var results = new List<MissionStepRecord>();
        while (reader.Read())
        {
            results.Add(new MissionStepRecord
            {
                MissionId = reader.GetString(reader.GetOrdinal("mission_id")),
                StepIndex = reader.GetInt32(reader.GetOrdinal("step_index")),
                Kind = reader.GetString(reader.GetOrdinal("kind")),
                DetailJson = reader.GetString(reader.GetOrdinal("detail_json")),
                At = reader.GetString(reader.GetOrdinal("at")),
            });
        }

        return results;
    }

    private static MissionRecord Read(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        Goal = reader.GetString(reader.GetOrdinal("goal")),
        TaskContract = reader.IsDBNull(reader.GetOrdinal("task_contract")) ? null : reader.GetString(reader.GetOrdinal("task_contract")),
        WorkingFolder = reader.GetString(reader.GetOrdinal("working_folder")),
        Branch = reader.GetString(reader.GetOrdinal("branch")),
        RepositoryId = reader.IsDBNull(reader.GetOrdinal("repository_id")) ? null : reader.GetString(reader.GetOrdinal("repository_id")),
        BaseSha = reader.IsDBNull(reader.GetOrdinal("base_sha")) ? null : reader.GetString(reader.GetOrdinal("base_sha")),
        GitDir = reader.IsDBNull(reader.GetOrdinal("git_dir")) ? null : reader.GetString(reader.GetOrdinal("git_dir")),
        ManifestFingerprintJson = reader.IsDBNull(reader.GetOrdinal("manifest_fingerprint_json")) ? null : reader.GetString(reader.GetOrdinal("manifest_fingerprint_json")),
        BudgetCapEur = decimal.Parse(reader.GetString(reader.GetOrdinal("budget_cap_eur")), System.Globalization.CultureInfo.InvariantCulture),
        SpentEur = decimal.Parse(reader.GetString(reader.GetOrdinal("spent_eur")), System.Globalization.CultureInfo.InvariantCulture),
        AcceptanceCriteria = System.Text.Json.JsonSerializer.Deserialize<List<string>>(reader.GetString(reader.GetOrdinal("acceptance_criteria_json")), RyzhukJson.Options) ?? [],
        Status = Enum.Parse<MissionStatus>(reader.GetString(reader.GetOrdinal("status"))),
        PauseReason = reader.IsDBNull(reader.GetOrdinal("pause_reason")) ? null : reader.GetString(reader.GetOrdinal("pause_reason")),
        TranscriptJson = reader.GetString(reader.GetOrdinal("transcript_json")),
        StepCount = reader.GetInt32(reader.GetOrdinal("step_count")),
        ReviewCycles = reader.GetInt32(reader.GetOrdinal("review_cycles")),
        DeadlineUtc = reader.IsDBNull(reader.GetOrdinal("deadline_utc")) ? null : reader.GetString(reader.GetOrdinal("deadline_utc")),
        MaxSteps = reader.IsDBNull(reader.GetOrdinal("max_steps")) ? null : reader.GetInt32(reader.GetOrdinal("max_steps")),
        MaxReviewCycles = reader.IsDBNull(reader.GetOrdinal("max_review_cycles")) ? null : reader.GetInt32(reader.GetOrdinal("max_review_cycles")),
        BranchCreated = reader.GetInt32(reader.GetOrdinal("branch_created")) != 0,
        Diff = reader.IsDBNull(reader.GetOrdinal("diff")) ? null : reader.GetString(reader.GetOrdinal("diff")),
        ImportCommand = reader.IsDBNull(reader.GetOrdinal("import_command")) ? null : reader.GetString(reader.GetOrdinal("import_command")),
        Summary = reader.IsDBNull(reader.GetOrdinal("summary")) ? null : reader.GetString(reader.GetOrdinal("summary")),
        PendingSubTasks = System.Text.Json.JsonSerializer.Deserialize<List<string>>(reader.GetString(reader.GetOrdinal("pending_subtasks_json")), RyzhukJson.Options) ?? [],
        CreatedAt = reader.GetString(reader.GetOrdinal("created_at")),
        UpdatedAt = reader.GetString(reader.GetOrdinal("updated_at")),
    };

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
