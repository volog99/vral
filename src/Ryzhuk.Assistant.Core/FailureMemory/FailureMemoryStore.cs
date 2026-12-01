using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Retention;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.FailureMemory;

/// <summary>
/// Declared retention of the failure memory (TASK-016). Both limits are applied inline on every write: rows whose
/// <c>last_seen</c> is older than <see cref="RetentionDays"/> are deleted first, then the oldest rows beyond <see cref="MaxRows"/>.
/// The defaults are the declared values: 180 days and 10 000 rows (one row per repository and failure code, so the table stays small).
/// </summary>
public sealed record FailureMemoryOptions
{
    /// <summary>Rows not seen again for this many days are deleted.</summary>
    public int RetentionDays { get; init; } = RetentionSettings.DefaultFailureMemoryDays;

    /// <summary>Maximum number of rows; the ones seen least recently are deleted first when it is exceeded.</summary>
    public int MaxRows { get; init; } = RetentionSettings.DefaultFailureMemoryMaxRows;
}

/// <summary>Where a failure came from.</summary>
public static class FailureMemorySources
{
    public const string CodingTask = "coding_task";
    public const string Mission = "mission";
    public const string Experiment = "experiment";

    public static bool IsKnown(string? value) => value is CodingTask or Mission or Experiment;
}

/// <summary>Lifecycle of a remembered failure. Only <c>open</c> and <c>recurring</c> are written today.</summary>
public static class FailureMemoryStatuses
{
    public const string Open = "open";
    public const string Recurring = "recurring";

    public static bool IsKnown(string? value) => value is Open or Recurring;
}

/// <summary>What a recorder hands to the store. The message is redacted and bounded by the store, not by the caller.</summary>
public sealed record FailureMemoryInput(
    string SourceType,
    string SourceId,
    string RepositoryId,
    string Provider,
    string Code,
    string Message,
    bool Retryable);

/// <summary>One remembered failure: one row per (repository, code).</summary>
public sealed record FailureMemoryEntry(
    string Id,
    string SourceType,
    string SourceId,
    string RepositoryId,
    string Provider,
    string Code,
    string Message,
    bool Retryable,
    string Status,
    int Attempts,
    DateTimeOffset FirstSeen,
    DateTimeOffset LastSeen);

/// <summary>
/// What a new coding task remembers of an earlier failure in its repository (TASK-016): the code, the redacted message, how often
/// it happened, its status and when it was last seen. Snapshotted once at creation; never the prompt or any output.
/// </summary>
public sealed record PriorFailure(string Code, string Message, int Attempts, string Status, DateTimeOffset LastSeen)
{
    /// <summary>At most this many failures are snapshotted into a new task.</summary>
    public const int MaxPerTask = 5;

    public static PriorFailure From(FailureMemoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new PriorFailure(entry.Code, entry.Message, entry.Attempts, entry.Status, entry.LastSeen);
    }
}

/// <summary>
/// Filters of <see cref="IFailureMemoryStore.Search"/>. <see cref="Text"/> is a case-insensitive substring of the code or the
/// message (LIKE wildcards in it are literal characters); the other filters are exact matches.
/// </summary>
public sealed record FailureMemoryQuery(string? Text, string? RepositoryId, string? Code, string? Status, int Limit);

/// <summary>Searchable archive of structured failures (TASK-016).</summary>
public interface IFailureMemoryStore
{
    /// <summary>
    /// Remembers a failure. A first failure of a (repository, code) creates a row with status <c>open</c>; a repeat increments
    /// <c>attempts</c>, refreshes <c>last_seen</c>, the source and the message, and sets status <c>recurring</c>.
    /// Never stores anything but the redacted, bounded message and the ids.
    /// </summary>
    /// <exception cref="ArgumentException">An input field is missing, malformed or out of range; nothing is written.</exception>
    void Record(FailureMemoryInput failure);

    /// <summary>The matching failures, most recently seen first, at most <see cref="FailureMemoryQuery.Limit"/>.</summary>
    IReadOnlyList<FailureMemoryEntry> Search(FailureMemoryQuery query);

    /// <summary>Up to <paramref name="limit"/> failures of one repository, most recently seen first.</summary>
    IReadOnlyList<FailureMemoryEntry> Recent(string repositoryId, int limit);
}

/// <summary>
/// SQLite implementation: table <c>failure_memory</c> in <c>assistant.db</c>, same connection pattern as the coding task store.
/// Never stored: prompts, patches, stdout/stderr, file contents, absolute paths. The message passes through
/// <see cref="SecretRedactor"/> first and is replaced by <see cref="RedactedMessage"/> when redaction cannot be completed.
/// </summary>
public sealed partial class FailureMemoryStore : IFailureMemoryStore
{
    public const int MaxMessageLength = 500;
    public const int MaxLimit = 200;
    public const string RedactedMessage = "[redacted]";

    private const int MaxIdLength = 128;

    private readonly string _connectionString;
    private readonly SecretRedactor _redactor;
    private readonly FailureMemoryOptions _options;
    private readonly TimeProvider _time;
    private readonly IRetentionSettingsProvider? _retention;

    /// <param name="retention">The effective retention configuration (TASK-031); when given it replaces the limits of <paramref name="options"/> and is read on every write.</param>
    public FailureMemoryStore(AssistantDataPaths paths, SecretRedactor redactor, FailureMemoryOptions? options = null, TimeProvider? timeProvider = null, IRetentionSettingsProvider? retention = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(redactor);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        _redactor = redactor;
        _options = options ?? new FailureMemoryOptions();
        if (_options.RetentionDays < 1 || _options.MaxRows < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "RetentionDays and MaxRows must be at least 1.");
        }

        _time = timeProvider ?? TimeProvider.System;
        _retention = retention;
        EnsureSchema();
    }

    private int EffectiveDays => _retention?.Current.FailureMemory.Days ?? _options.RetentionDays;

    private int EffectiveMaxRows => _retention?.Current.FailureMemory.MaxRows ?? _options.MaxRows;

    /// <summary>Applies the current age and row limits now (a changed configuration, the periodic run). Returns the number of rows deleted.</summary>
    public int ApplyRetention()
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var deleted = RunRetention(connection, transaction, _time.GetUtcNow());
        transaction.Commit();
        return deleted;
    }

    /// <summary>Number of remembered failures last seen before <paramref name="cutoff"/>.</summary>
    public int CountLastSeenBefore(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM failure_memory WHERE last_seen < $cutoff;";
        command.Parameters.AddWithValue("$cutoff", FormatTime(cutoff));
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Deletes the failures last seen before <paramref name="cutoff"/>; returns how many.</summary>
    public int DeleteLastSeenBefore(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM failure_memory WHERE last_seen < $cutoff;";
        command.Parameters.AddWithValue("$cutoff", FormatTime(cutoff));
        return command.ExecuteNonQuery();
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS failure_memory (
                id TEXT PRIMARY KEY,
                source_type TEXT NOT NULL,
                source_id TEXT NOT NULL,
                repository_id TEXT NOT NULL,
                provider TEXT NOT NULL,
                code TEXT NOT NULL,
                message TEXT NOT NULL,
                retryable INTEGER NOT NULL,
                status TEXT NOT NULL,
                attempts INTEGER NOT NULL,
                first_seen TEXT NOT NULL,
                last_seen TEXT NOT NULL,
                UNIQUE (repository_id, code)
            );
            CREATE INDEX IF NOT EXISTS idx_failure_memory_last_seen ON failure_memory(last_seen);
            """;
        command.ExecuteNonQuery();
    }

    public void Record(FailureMemoryInput failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        if (!FailureMemorySources.IsKnown(failure.SourceType)
            || !IsSafeId(failure.SourceId)
            || !IsSafeId(failure.RepositoryId)
            || !IsSafeId(failure.Provider)
            || !DevelopmentContractValidator.IsFailureCode(failure.Code))
        {
            throw new ArgumentException("The failure has an invalid source, id, provider or code.", nameof(failure));
        }

        var now = _time.GetUtcNow();
        var message = SafeMessage(failure.Message);

        using var connection = Open();
        // BEGIN IMMEDIATE: the upsert and the retention sweep are one atomic unit.
        using var transaction = connection.BeginTransaction(deferred: false);
        using (var upsert = connection.CreateCommand())
        {
            upsert.Transaction = transaction;
            upsert.CommandText = """
                INSERT INTO failure_memory (
                    id, source_type, source_id, repository_id, provider, code, message, retryable, status, attempts, first_seen, last_seen)
                VALUES (
                    $id, $sourceType, $sourceId, $repositoryId, $provider, $code, $message, $retryable, $open, 1, $now, $now)
                ON CONFLICT (repository_id, code) DO UPDATE SET
                    source_type = excluded.source_type,
                    source_id = excluded.source_id,
                    provider = excluded.provider,
                    message = excluded.message,
                    retryable = excluded.retryable,
                    status = $recurring,
                    attempts = failure_memory.attempts + 1,
                    last_seen = excluded.last_seen;
                """;
            upsert.Parameters.AddWithValue("$id", "fm_" + Guid.NewGuid().ToString("N"));
            upsert.Parameters.AddWithValue("$sourceType", failure.SourceType);
            upsert.Parameters.AddWithValue("$sourceId", failure.SourceId);
            upsert.Parameters.AddWithValue("$repositoryId", failure.RepositoryId);
            upsert.Parameters.AddWithValue("$provider", failure.Provider);
            upsert.Parameters.AddWithValue("$code", failure.Code);
            upsert.Parameters.AddWithValue("$message", message);
            upsert.Parameters.AddWithValue("$retryable", failure.Retryable ? 1 : 0);
            upsert.Parameters.AddWithValue("$open", FailureMemoryStatuses.Open);
            upsert.Parameters.AddWithValue("$recurring", FailureMemoryStatuses.Recurring);
            upsert.Parameters.AddWithValue("$now", FormatTime(now));
            upsert.ExecuteNonQuery();
        }

        RunRetention(connection, transaction, now);
        transaction.Commit();
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The WHERE clause joins fixed fragments (column names are code literals passed to AddExact); the search text, ids and limit are bound parameters.")]
    public IReadOnlyList<FailureMemoryEntry> Search(FailureMemoryQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Limit <= 0)
        {
            return [];
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        var where = new List<string>();
        if (!string.IsNullOrEmpty(query.Text))
        {
            // SQLite LIKE ignores case for ASCII (failure codes are ASCII); the escape makes %, _ and \ literal.
            where.Add("(code LIKE $text ESCAPE '\\' OR message LIKE $text ESCAPE '\\')");
            command.Parameters.AddWithValue("$text", "%" + EscapeLike(query.Text) + "%");
        }

        AddExact(where, command, "repository_id", "$repositoryId", query.RepositoryId);
        AddExact(where, command, "code", "$code", query.Code);
        AddExact(where, command, "status", "$status", query.Status);

        command.CommandText =
            "SELECT * FROM failure_memory"
            + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "")
            + " ORDER BY last_seen DESC, rowid DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", Math.Min(query.Limit, MaxLimit));
        return ReadAll(command);
    }

    public IReadOnlyList<FailureMemoryEntry> Recent(string repositoryId, int limit) =>
        Search(new FailureMemoryQuery(null, repositoryId, null, null, limit));

    /// <summary>Column names are code constants, never input; the value is always a parameter.</summary>
    private static void AddExact(List<string> where, SqliteCommand command, string column, string parameter, string? value)
    {
        if (value is null)
        {
            return;
        }

        where.Add($"{column} = {parameter}");
        command.Parameters.AddWithValue(parameter, value);
    }

    /// <summary>Makes the LIKE wildcards of <paramref name="text"/> literal (the query uses <c>ESCAPE '\'</c>).</summary>
    internal static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private int RunRetention(SqliteConnection connection, SqliteTransaction transaction, DateTimeOffset now)
    {
        using var byAge = connection.CreateCommand();
        byAge.Transaction = transaction;
        byAge.CommandText = "DELETE FROM failure_memory WHERE last_seen < $cutoff;";
        byAge.Parameters.AddWithValue("$cutoff", FormatTime(now.AddDays(-EffectiveDays)));
        var deleted = byAge.ExecuteNonQuery();

        using var byCount = connection.CreateCommand();
        byCount.Transaction = transaction;
        byCount.CommandText = """
            DELETE FROM failure_memory WHERE rowid IN (
                SELECT rowid FROM failure_memory ORDER BY last_seen DESC, rowid DESC LIMIT -1 OFFSET $maxRows);
            """;
        byCount.Parameters.AddWithValue("$maxRows", EffectiveMaxRows);
        return deleted + byCount.ExecuteNonQuery();
    }

    /// <summary>
    /// Redacts first and bounds second (a cut before redaction could split a secret in two and defeat its pattern).
    /// Fail closed: an incomplete redaction or any redactor failure stores <see cref="RedactedMessage"/>, never the raw text.
    /// </summary>
    private string SafeMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return RedactedMessage;
        }

        string text;
        try
        {
            var redacted = _redactor.RedactChunked(message);
            if (!redacted.Complete)
            {
                return RedactedMessage;
            }

            text = redacted.Text;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return RedactedMessage;
        }

        // Single line: a message is a label, and a newline would let a long text imitate several entries in a list.
        // Absolute paths are owner data and never stored (the host's own messages carry none; this is defense in depth).
        text = AbsolutePath().Replace(text.ReplaceLineEndings(" "), "[path]").Trim();
        if (text.Length > MaxMessageLength)
        {
            var cut = MaxMessageLength;
            if (char.IsHighSurrogate(text[cut - 1]))
            {
                cut--;
            }

            text = text[..cut];
        }

        return text.Length == 0 ? RedactedMessage : text;
    }

    [GeneratedRegex(@"(?:[A-Za-z]:[\\/]|\\\\)[^\s""'<>|]*|(?<![\w.:/])/(?:home|Users|tmp|var|etc|root|mnt|opt)/[^\s""'<>|]*", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AbsolutePath();

    /// <summary>An identifier is a short label: no control characters and no path separators (it is never a path).</summary>
    private static bool IsSafeId(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= MaxIdLength && value.All(c => !char.IsControl(c) && c is not ('/' or '\\'));

    private static string FormatTime(DateTimeOffset value) => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static List<FailureMemoryEntry> ReadAll(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var results = new List<FailureMemoryEntry>();
        while (reader.Read())
        {
            string Text(string column) => reader.GetString(reader.GetOrdinal(column));
            results.Add(new FailureMemoryEntry(
                Text("id"),
                Text("source_type"),
                Text("source_id"),
                Text("repository_id"),
                Text("provider"),
                Text("code"),
                Text("message"),
                reader.GetInt32(reader.GetOrdinal("retryable")) != 0,
                Text("status"),
                reader.GetInt32(reader.GetOrdinal("attempts")),
                DateTimeOffset.Parse(Text("first_seen"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                DateTimeOffset.Parse(Text("last_seen"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
        }

        return results;
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
