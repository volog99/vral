using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Research;

/// <summary>
/// SQLite persistence of research runs and their sources (TASK-045b): <c>research.db</c> in the data root, same pragma set as the
/// other stores (WAL, one connection per call). A terminal run state is final: <see cref="UpdateState"/> never leaves it.
/// </summary>
public sealed class ResearchStore
{
    public const string DatabaseFileName = "research.db";

    private static readonly TimeSpan PartFileGrace = TimeSpan.FromHours(1);

    private const string TerminalStates = "('completed','failed','cancelled')";

    private readonly string _connectionString;
    private readonly string _quarantineDirectory;
    private readonly TimeProvider _clock;

    public ResearchStore(AssistantDataPaths paths, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _clock = clock ?? TimeProvider.System;
        _quarantineDirectory = Path.Combine(paths.RootDirectory, "quarantine", "research");
        _connectionString = new SqliteConnectionStringBuilder { DataSource = Path.Combine(paths.RootDirectory, DatabaseFileName) }.ToString();
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS research_runs (
                id TEXT PRIMARY KEY,
                kind TEXT NOT NULL,
                question TEXT NOT NULL,
                status TEXT NOT NULL,
                phase TEXT NOT NULL,
                provider TEXT NOT NULL,
                error TEXT,
                report_json TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                completed_at TEXT
            );
            CREATE TABLE IF NOT EXISTS research_sources (
                id TEXT PRIMARY KEY,
                run_id TEXT NOT NULL REFERENCES research_runs(id) ON DELETE CASCADE,
                ordinal INTEGER NOT NULL,
                url TEXT NOT NULL,
                final_url TEXT,
                domain TEXT NOT NULL,
                content_type TEXT,
                bytes INTEGER NOT NULL,
                sha256 TEXT,
                status TEXT NOT NULL,
                reject_reason TEXT,
                title TEXT,
                excerpt TEXT,
                text_chars INTEGER NOT NULL,
                truncated INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_research_sources_run ON research_sources(run_id, ordinal);
            CREATE TABLE IF NOT EXISTS research_opportunities (
                run_id TEXT PRIMARY KEY REFERENCES research_runs(id) ON DELETE CASCADE,
                completed_at TEXT NOT NULL,
                sources_read INTEGER NOT NULL,
                sources_failed INTEGER NOT NULL,
                domains TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_research_opportunities_completed ON research_opportunities(completed_at);
            """;
        command.ExecuteNonQuery();
        StripStoredQueries(connection);
    }

    /// <summary>
    /// AUDITFIX2 (045b-F1): rows written before the store stripped addresses may carry a query string or fragment (a token can sit
    /// there). They are rewritten once; a second run finds nothing to change. Only the affected rows are read, in one transaction.
    /// </summary>
    private static void StripStoredQueries(SqliteConnection connection)
    {
        var pending = new List<(string Id, string Url, string? FinalUrl)>();
        using (var select = connection.CreateCommand())
        {
            select.CommandText = """
                SELECT id, url, final_url FROM research_sources
                WHERE instr(url, '?') > 0 OR instr(url, '#') > 0 OR instr(COALESCE(final_url, ''), '?') > 0 OR instr(COALESCE(final_url, ''), '#') > 0;
                """;
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                pending.Add((reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
            }
        }

        if (pending.Count == 0)
        {
            return;
        }

        // Free pages and the log keep the old text readable in a copy of the file: overwrite on delete, then fold the log in.
        using (var secure = connection.CreateCommand())
        {
            secure.CommandText = "PRAGMA secure_delete=ON;";
            secure.ExecuteNonQuery();
        }

        using var transaction = connection.BeginTransaction();
        foreach (var (id, url, finalUrl) in pending)
        {
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE research_sources SET url = $url, final_url = $finalUrl WHERE id = $id;";
            update.Parameters.AddWithValue("$id", id);
            update.Parameters.AddWithValue("$url", WithoutQuery(url));
            update.Parameters.AddWithValue("$finalUrl", finalUrl is null ? DBNull.Value : WithoutQuery(finalUrl));
            update.ExecuteNonQuery();
        }

        transaction.Commit();

        using var checkpoint = connection.CreateCommand();
        checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        checkpoint.ExecuteNonQuery();
    }

    /// <summary>Scheme, host and path only: a query or fragment may carry a token and is never persisted. Text that is not an absolute address is cut at its first <c>?</c> or <c>#</c>.</summary>
    internal static string WithoutQuery(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
        {
            return uri.UserInfo.Length == 0 ? uri.GetLeftPart(UriPartial.Path) : uri.Scheme + "://" + uri.Authority + uri.AbsolutePath;
        }

        var cut = url.AsSpan().IndexOfAny('?', '#');
        return cut < 0 ? url : url[..cut];
    }

    public void Create(ResearchRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO research_runs (id, kind, question, status, phase, provider, error, created_at, updated_at, completed_at)
            VALUES ($id, $kind, $question, $status, $phase, $provider, $error, $createdAt, $updatedAt, $completedAt);
            """;
        command.Parameters.AddWithValue("$id", run.Id);
        command.Parameters.AddWithValue("$kind", run.Kind);
        command.Parameters.AddWithValue("$question", run.Question);
        command.Parameters.AddWithValue("$status", run.Status);
        command.Parameters.AddWithValue("$phase", run.Phase);
        command.Parameters.AddWithValue("$provider", run.Provider);
        command.Parameters.AddWithValue("$error", (object?)run.Error ?? DBNull.Value);
        command.Parameters.AddWithValue("$createdAt", run.CreatedAt);
        command.Parameters.AddWithValue("$updatedAt", run.UpdatedAt);
        command.Parameters.AddWithValue("$completedAt", (object?)run.CompletedAt ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    public ResearchRun? Get(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, kind, question, status, phase, provider, error, created_at, updated_at, completed_at
            FROM research_runs WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return null;
        return new ResearchRun
        {
            Id = reader.GetString(0),
            Kind = reader.GetString(1),
            Question = reader.GetString(2),
            Status = reader.GetString(3),
            Phase = reader.GetString(4),
            Provider = reader.GetString(5),
            Error = reader.IsDBNull(6) ? null : reader.GetString(6),
            CreatedAt = reader.GetString(7),
            UpdatedAt = reader.GetString(8),
            CompletedAt = reader.IsDBNull(9) ? null : reader.GetString(9),
        };
    }

    /// <summary>
    /// Moves a run to <paramref name="status"/> and <paramref name="phase"/>; a terminal status also stamps <c>completed_at</c>.
    /// Returns false (and changes nothing) when the run does not exist or is already terminal.
    /// </summary>
    public bool UpdateState(string id, string status, string phase, string? error, string now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            UPDATE research_runs
            SET status = $status, phase = $phase, error = $error, updated_at = $now,
                completed_at = CASE WHEN $terminal = 1 THEN $now ELSE completed_at END
            WHERE id = $id AND status NOT IN {TerminalStates};
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$phase", phase);
        command.Parameters.AddWithValue("$error", (object?)error ?? DBNull.Value);
        command.Parameters.AddWithValue("$now", now);
        command.Parameters.AddWithValue("$terminal", ResearchStatus.IsTerminal(status) ? 1 : 0);
        return command.ExecuteNonQuery() == 1;
    }

    public void SetReport(string id, string reportJson)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE research_runs SET report_json = $report WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$report", reportJson);
        command.ExecuteNonQuery();
    }

    public string? GetReportJson(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT report_json FROM research_runs WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() is string json ? json : null;
    }

    public void AddSource(ResearchSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO research_sources (id, run_id, ordinal, url, final_url, domain, content_type, bytes, sha256, status, reject_reason, title, excerpt, text_chars, truncated)
            VALUES ($id, $runId, $ordinal, $url, $finalUrl, $domain, $contentType, $bytes, $sha256, $status, $rejectReason, $title, $excerpt, $textChars, $truncated);
            """;
        BindSource(command, source);
        command.ExecuteNonQuery();
    }

    public void UpdateSource(ResearchSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE research_sources
            SET final_url = $finalUrl, content_type = $contentType, bytes = $bytes, sha256 = $sha256, status = $status,
                reject_reason = $rejectReason, title = $title, excerpt = $excerpt, text_chars = $textChars, truncated = $truncated
            WHERE id = $id;
            """;
        BindSource(command, source);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<ResearchSource> ListSources(string runId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, run_id, ordinal, url, final_url, domain, content_type, bytes, sha256, status, reject_reason, title, excerpt, text_chars, truncated
            FROM research_sources WHERE run_id = $runId ORDER BY ordinal;
            """;
        command.Parameters.AddWithValue("$runId", runId);
        using var reader = command.ExecuteReader();
        var sources = new List<ResearchSource>();
        while (reader.Read())
        {
            sources.Add(new ResearchSource
            {
                Id = reader.GetString(0),
                RunId = reader.GetString(1),
                Ordinal = reader.GetInt32(2),
                Url = reader.GetString(3),
                FinalUrl = reader.IsDBNull(4) ? null : reader.GetString(4),
                Domain = reader.GetString(5),
                ContentType = reader.IsDBNull(6) ? null : reader.GetString(6),
                Bytes = reader.GetInt64(7),
                Sha256 = reader.IsDBNull(8) ? null : reader.GetString(8),
                Status = reader.GetString(9),
                RejectReason = reader.IsDBNull(10) ? null : reader.GetString(10),
                Title = reader.IsDBNull(11) ? null : reader.GetString(11),
                Excerpt = reader.IsDBNull(12) ? null : reader.GetString(12),
                TextChars = reader.GetInt32(13),
                Truncated = reader.GetInt64(14) != 0,
            });
        }

        return sources;
    }

    /// <summary>Records the opportunity of a completed run; recording the same run again changes nothing.</summary>
    public void RecordOpportunity(ResearchOpportunity opportunity)
    {
        ArgumentNullException.ThrowIfNull(opportunity);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO research_opportunities (run_id, completed_at, sources_read, sources_failed, domains)
            VALUES ($runId, $completedAt, $read, $failed, $domains);
            """;
        command.Parameters.AddWithValue("$runId", opportunity.RunId);
        command.Parameters.AddWithValue("$completedAt", opportunity.CompletedAt);
        command.Parameters.AddWithValue("$read", opportunity.SourcesRead);
        command.Parameters.AddWithValue("$failed", opportunity.SourcesFailed);
        command.Parameters.AddWithValue("$domains", JsonSerializer.Serialize(opportunity.Domains));
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// The opportunities completed in (<paramref name="sinceExclusive"/>, <paramref name="untilInclusive"/>], newest first and capped to
    /// <paramref name="limit"/>, plus how many the window holds in all. A pure read.
    /// </summary>
    public (IReadOnlyList<ResearchOpportunity> Items, int Total) ListOpportunities(DateTimeOffset sinceExclusive, DateTimeOffset untilInclusive, int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        // completed_at is written by the runner in one fixed-width UTC format, so comparing text is comparing time.
        var since = FormatTime(sinceExclusive);
        var until = FormatTime(untilInclusive);
        using var connection = Open();

        using var count = connection.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM research_opportunities WHERE completed_at > $since AND completed_at <= $until;";
        count.Parameters.AddWithValue("$since", since);
        count.Parameters.AddWithValue("$until", until);
        var total = Convert.ToInt32(count.ExecuteScalar(), CultureInfo.InvariantCulture);

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT run_id, completed_at, sources_read, sources_failed, domains
            FROM research_opportunities WHERE completed_at > $since AND completed_at <= $until
            ORDER BY completed_at DESC, run_id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$since", since);
        command.Parameters.AddWithValue("$until", until);
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var items = new List<ResearchOpportunity>();
        while (reader.Read())
        {
            items.Add(new ResearchOpportunity(reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetInt32(3), ParseDomains(reader.GetString(4))));
        }

        return (items, total);
    }

    /// <summary>A run still queued or running when the process starts was cut short: it becomes failed with error <c>interrupted</c>. Returns how many.</summary>
    public int MarkInterruptedOnStartup(string now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            UPDATE research_runs
            SET status = 'failed', error = $error, updated_at = $now, completed_at = $now
            WHERE status NOT IN {TerminalStates};
            """;
        command.Parameters.AddWithValue("$error", ResearchErrors.Interrupted);
        command.Parameters.AddWithValue("$now", now);
        return command.ExecuteNonQuery();
    }

    /// <summary>
    /// AUDITFIX2 (A-C07): how many things <see cref="DeleteBefore"/> would remove: finished runs created or completed before
    /// <paramref name="cutoff"/> plus the quarantine files it would delete. A pure read.
    /// </summary>
    public int CountBefore(DateTimeOffset cutoff)
    {
        var cutoffText = FormatTime(cutoff);
        using var connection = Open();
        using var count = connection.CreateCommand();
        count.CommandText = $"SELECT COUNT(*) FROM research_runs WHERE {PurgeCondition};";
        count.Parameters.AddWithValue("$cutoff", cutoffText);
        var runs = Convert.ToInt32(count.ExecuteScalar(), CultureInfo.InvariantCulture);
        return runs + PurgeableQuarantineFiles(connection, cutoff, excludeRunsBefore: cutoffText).Count;
    }

    /// <summary>
    /// AUDITFIX2 (A-C07): deletes the finished (completed, failed, cancelled) runs created or completed before
    /// <paramref name="cutoff"/> with their opportunities and sources in one transaction, then the quarantine files last written
    /// before the cutoff that no remaining source row references. A queued or running run is never touched. Returns runs plus files.
    /// </summary>
    public int DeleteBefore(DateTimeOffset cutoff)
    {
        var cutoffText = FormatTime(cutoff);
        int runs;
        using (var connection = Open())
        {
            using var transaction = connection.BeginTransaction();
            using (var opportunities = connection.CreateCommand())
            {
                opportunities.Transaction = transaction;
                opportunities.CommandText = DeleteOpportunitiesSql;
                opportunities.Parameters.AddWithValue("$cutoff", cutoffText);
                opportunities.ExecuteNonQuery();
            }

            using (var sources = connection.CreateCommand())
            {
                sources.Transaction = transaction;
                sources.CommandText = DeleteSourcesSql;
                sources.Parameters.AddWithValue("$cutoff", cutoffText);
                sources.ExecuteNonQuery();
            }

            using var parents = connection.CreateCommand();
            parents.Transaction = transaction;
            parents.CommandText = $"DELETE FROM research_runs WHERE {PurgeCondition};";
            parents.Parameters.AddWithValue("$cutoff", cutoffText);
            runs = parents.ExecuteNonQuery();
            transaction.Commit();
        }

        // Rows first, files after: a file whose row is gone is an orphan; a crash in between leaves orphans for the next run.
        var files = 0;
        using (var connection = Open())
        {
            foreach (var file in PurgeableQuarantineFiles(connection, cutoff, excludeRunsBefore: null))
            {
                try
                {
                    File.Delete(file);
                    files++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Left for the next run; a locked file must not stop the rest.
                }
            }
        }

        return runs + files;
    }

    // A terminal run only; the time is when it finished, else when it was created. Terminal states are final, so the set cannot shrink under us.
    private const string PurgeCondition = $"status IN ('completed','failed','cancelled') AND COALESCE(completed_at, created_at) < $cutoff";

    private const string DeleteOpportunitiesSql = $"DELETE FROM research_opportunities WHERE run_id IN (SELECT id FROM research_runs WHERE {PurgeCondition});";
    private const string DeleteSourcesSql = $"DELETE FROM research_sources WHERE run_id IN (SELECT id FROM research_runs WHERE {PurgeCondition});";
    private const string AllReferencedShaSql = "SELECT DISTINCT sha256 FROM research_sources WHERE sha256 IS NOT NULL;";
    private const string SurvivingReferencedShaSql = $"SELECT DISTINCT sha256 FROM research_sources WHERE sha256 IS NOT NULL AND run_id NOT IN (SELECT id FROM research_runs WHERE {PurgeCondition});";

    /// <summary>
    /// Regular files directly inside the research quarantine folder (never links, never subfolders) last written before
    /// <paramref name="cutoff"/> whose SHA-256 name is used by no source row. With <paramref name="excludeRunsBefore"/> set, the
    /// rows of the runs that a purge at that cutoff would delete do not count as references (the dry-run answer).
    /// </summary>
    private List<string> PurgeableQuarantineFiles(SqliteConnection connection, DateTimeOffset cutoff, string? excludeRunsBefore)
    {
        var result = new List<string>();
        var directory = new DirectoryInfo(_quarantineDirectory);

        // A queued or running run writes temp files and places files before their row links the hash; with a cutoff close to
        // "now" the sweep could take them from under it. While any run is in flight no file is swept (a stale run is failed at startup).
        using (var active = connection.CreateCommand())
        {
            active.CommandText = $"SELECT EXISTS (SELECT 1 FROM research_runs WHERE status NOT IN {TerminalStates});";
            if (Convert.ToInt32(active.ExecuteScalar(), CultureInfo.InvariantCulture) == 1)
            {
                return result;
            }
        }

        if (!directory.Exists || directory.LinkTarget is not null || directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return result;
        }

        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var command = connection.CreateCommand())
        {
            if (excludeRunsBefore is null)
            {
                command.CommandText = AllReferencedShaSql;
            }
            else
            {
                command.CommandText = SurvivingReferencedShaSql;
                command.Parameters.AddWithValue("$cutoff", excludeRunsBefore);
            }

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                referenced.Add(reader.GetString(0));
            }
        }

        foreach (var file in directory.EnumerateFiles())
        {
            if (file.LinkTarget is not null || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                continue;
            }

            // A temp file of a fetch is never swept within the hour, whatever the cutoff.
            var isYoungTemp = file.Extension.Equals(".part", StringComparison.OrdinalIgnoreCase) && file.LastWriteTimeUtc > _clock.GetUtcNow().UtcDateTime - PartFileGrace;
            if (!isYoungTemp && file.LastWriteTimeUtc < cutoff.UtcDateTime && !referenced.Contains(Path.GetFileNameWithoutExtension(file.Name)))
            {
                result.Add(file.FullName);
            }
        }

        return result;
    }

    internal int CountRuns()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM research_runs;";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string FormatTime(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    private static string[] ParseDomains(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<string[]>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static void BindSource(SqliteCommand command, ResearchSource source)
    {
        command.Parameters.AddWithValue("$id", source.Id);
        command.Parameters.AddWithValue("$runId", source.RunId);
        command.Parameters.AddWithValue("$ordinal", source.Ordinal);
        command.Parameters.AddWithValue("$url", WithoutQuery(source.Url));
        command.Parameters.AddWithValue("$finalUrl", source.FinalUrl is null ? DBNull.Value : WithoutQuery(source.FinalUrl));
        command.Parameters.AddWithValue("$domain", source.Domain);
        command.Parameters.AddWithValue("$contentType", (object?)source.ContentType ?? DBNull.Value);
        command.Parameters.AddWithValue("$bytes", source.Bytes);
        command.Parameters.AddWithValue("$sha256", (object?)source.Sha256 ?? DBNull.Value);
        command.Parameters.AddWithValue("$status", source.Status);
        command.Parameters.AddWithValue("$rejectReason", (object?)source.RejectReason ?? DBNull.Value);
        command.Parameters.AddWithValue("$title", (object?)source.Title ?? DBNull.Value);
        command.Parameters.AddWithValue("$excerpt", (object?)source.Excerpt ?? DBNull.Value);
        command.Parameters.AddWithValue("$textChars", source.TextChars);
        command.Parameters.AddWithValue("$truncated", source.Truncated ? 1 : 0);
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
