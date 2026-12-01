using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Retention;

namespace Ryzhuk.Assistant.Core.Runtime;

/// <summary>Limits of the persistent event log (TASK-005 step 4).</summary>
public sealed record EventLogOptions
{
    /// <summary>Day files older than this many days (UTC) are deleted.</summary>
    public int RetentionDays { get; init; } = RetentionSettings.DefaultEventsDays;

    /// <summary>Total size of all day files; the oldest files are deleted first when it is exceeded.</summary>
    public long MaxTotalBytes { get; init; } = RetentionSettings.DefaultEventsMaxTotalMb * 1024L * 1024;

    /// <summary>Maximum UTF-8 size of one JSONL line; a larger event keeps its envelope and gets a truncated <c>data</c>.</summary>
    public int MaxLineBytes { get; init; } = 16 * 1024;
}

/// <summary>
/// Append-only JSONL log of the events published on <see cref="AssistantEventBus"/>, one file per UTC day
/// (<c>events-YYYYMMDD.jsonl</c>) under <c>&lt;data&gt;/events</c>, so the panel history survives a restart.
/// <para>
/// What is stored: every envelope except <see cref="EventVisibility.Restricted"/>, which is the only visibility level
/// reserved for material that must not leave the process; owner, ai and client events are already visible to the owner
/// over the SSE stream. Each line is the envelope serialized with <see cref="RyzhukJson.Options"/>, parsed back into a
/// tree and redacted structurally: the whole value of any property named like a credential (api key, secret, password,
/// token, authorization, ...; case-insensitive substring, so <c>access_token</c> too) is replaced, and every other string
/// leaf goes through the shared <see cref="SecretRedactor"/> patterns. A secret therefore never reaches the disk; if
/// redaction cannot be completed the event is dropped (fail closed). Oversized lines are truncated after redaction. No request
/// headers or other raw fields are added.
/// </para>
/// <para>
/// <see cref="Append"/> never throws: an I/O failure is recorded in <see cref="IsDegraded"/>/<see cref="LastError"/>
/// and the event is skipped (it is still delivered in memory and over SSE). The flag clears on the next successful write.
/// </para>
/// </summary>
public sealed class EventLogStore
{
    private const string FilePrefix = "events-";
    private const string FileExtension = ".jsonl";
    private const string DayFormat = "yyyyMMdd";

    /// <summary>A day file with a longer line than the writer ever produces is corrupt or foreign: skipped when reading.</summary>
    private const int MaxReadLineChars = 64 * 1024;

    private const string CapReachedMessage = "The event log size cap is reached for the current day.";
    private const string RedactedValue = "[REDACTED]";
    private const int MaxRedactionDepth = 48;

    /// <summary>Retention keeps today plus <see cref="EventLogOptions.RetentionDays"/> older days; a query never opens more than this.</summary>
    public const int MaxQueryDays = 31;

    private readonly string _directory;
    private readonly SecretRedactor _redactor;
    private readonly EventLogOptions _options;
    private readonly TimeProvider _clock;
    private readonly IRetentionSettingsProvider? _retention;
    private readonly object _gate = new();
    private DateOnly? _retentionDay;
    private long _totalBytes;
    private volatile bool _degraded;
    private string? _lastError;
    private long _dropped;
    private DateOnly? _capReachedDay;

    /// <param name="retention">
    /// The effective retention configuration (TASK-031). When given, its days and size cap replace
    /// <see cref="EventLogOptions.RetentionDays"/> and <see cref="EventLogOptions.MaxTotalBytes"/> and are read on every use.
    /// </param>
    public EventLogStore(string directory, SecretRedactor redactor, EventLogOptions? options = null, TimeProvider? clock = null, IRetentionSettingsProvider? retention = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(redactor);
        _directory = directory;
        _redactor = redactor;
        _options = options ?? new EventLogOptions();
        _clock = clock ?? TimeProvider.System;
        _retention = retention;

        lock (_gate)
        {
            RunRetention(Today());
        }
    }

    private int RetentionDays => _retention?.Current.Events.Days ?? _options.RetentionDays;

    private long MaxTotalBytes => _retention is { } provider ? provider.Current.Events.MaxTotalMb * 1024L * 1024 : _options.MaxTotalBytes;

    /// <summary>Applies the current retention window and size cap now (a changed configuration, the periodic run). Returns the number of day files deleted; never throws.</summary>
    public int ApplyRetention()
    {
        lock (_gate)
        {
            var before = ListFilesSafe().Count;
            RunRetention(Today());
            return Math.Max(0, before - ListFilesSafe().Count);
        }
    }

    /// <summary>
    /// Number of day files that lie wholly before <paramref name="cutoff"/> (the day ends at or before it). The current day is
    /// never counted, whatever the cutoff, because the writer owns it.
    /// </summary>
    public int CountOlderThan(DateTimeOffset cutoff)
    {
        lock (_gate)
        {
            return OlderThan(cutoff).Count;
        }
    }

    /// <summary>Deletes the day files counted by <see cref="CountOlderThan"/>. Returns how many were deleted and how many could not be (locked, read-only).</summary>
    public (int Deleted, int Skipped) DeleteOlderThan(DateTimeOffset cutoff)
    {
        lock (_gate)
        {
            var deleted = 0;
            var skipped = 0;
            foreach (var file in OlderThan(cutoff))
            {
                if (TryDelete(file.Path))
                {
                    deleted++;
                }
                else
                {
                    skipped++;
                }
            }

            _totalBytes = ListFilesSafe().Sum(static f => f.Length);
            return (deleted, skipped);
        }
    }

    /// <summary>Caller holds the lock. A day file is "older" when the whole UTC day is at or before the cutoff; today's file is excluded.</summary>
    private List<(DateOnly Day, string Path, long Length)> OlderThan(DateTimeOffset cutoff)
    {
        var today = Today();
        return ListFilesSafe()
            .Where(f => f.Day < today && new DateTimeOffset(f.Day.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) <= cutoff)
            .ToList();
    }

    private List<(DateOnly Day, string Path, long Length)> ListFilesSafe()
    {
        try
        {
            return ListFiles();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>True when the last write failed (read-only or full disk, locked file, ...). Cleared by the next successful write.</summary>
    public bool IsDegraded => _degraded;

    /// <summary>Type and message of the last failure; never contains event data.</summary>
    public string? LastError
    {
        get { lock (_gate) return _lastError; }
    }

    /// <summary>Number of events that were not persisted (I/O failure, size cap, redaction failure) since this instance started.</summary>
    public long DroppedCount => Interlocked.Read(ref _dropped);

    public static string FileNameFor(DateOnly day) => FilePrefix + day.ToString(DayFormat, CultureInfo.InvariantCulture) + FileExtension;

    public void Append(EventEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.RzVisibility == EventVisibility.Restricted) return;

        try
        {
            var line = BuildLine(envelope);
            if (line is null)
            {
                RecordDrop("event could not be redacted or does not fit the line limit", degraded: false);
                return;
            }

            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            lock (_gate)
            {
                var today = Today();
                if (_capReachedDay == today) throw new IOException(CapReachedMessage);

                if (_retentionDay != today || _totalBytes + bytes.Length > MaxTotalBytes)
                {
                    RunRetention(today);
                }

                Directory.CreateDirectory(_directory);
                var path = Path.Combine(_directory, FileNameFor(today));
                var current = File.Exists(path) ? new FileInfo(path).Length : 0;
                if (current + bytes.Length > MaxTotalBytes)
                {
                    // Everything older is already gone; the current day alone is over the cap. Stop writing instead of growing.
                    // Latched until the next UTC day so that every further event fails fast instead of re-running retention.
                    _capReachedDay = today;
                    throw new IOException(CapReachedMessage);
                }

                // One Write of the whole line + newline, so a crash can leave at most one partial last line.
                using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read | FileShare.Delete))
                {
                    stream.Write(bytes);
                    stream.Flush();
                }

                _totalBytes += bytes.Length;
                _degraded = false;
            }
        }
        catch (Exception ex)
        {
            RecordDrop($"{ex.GetType().Name}: {ex.Message}", degraded: true);
        }
    }

    /// <summary>
    /// Reads matching events from the day files, newest file first, opening at most <see cref="MaxQueryDays"/> files
    /// and stopping as soon as <see cref="EventQuery.Limit"/> matches are found. Returns oldest-to-newest, deduplicated
    /// by id. An unreadable file or directory yields fewer results, never an exception.
    /// </summary>
    public IReadOnlyList<EventEnvelope> Query(EventQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var found = new List<EventEnvelope>();
        try
        {
            foreach (var file in ListFiles().OrderByDescending(static f => f.Day).Take(MaxQueryDays))
            {
                // A file of day D only holds events written on D, whose own time is on or before D: once D is before
                // the lower bound's day no older file can match either.
                if (query.Since is { } since && file.Day < DateOnly.FromDateTime(since.UtcDateTime)) break;

                found.AddRange(ReadFile(file.Path, query));
                if (found.Count >= query.Limit) break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RecordDrop($"{ex.GetType().Name}: {ex.Message}", degraded: true, countDrop: false);
        }

        return EventQuery.OrderAndLimit(found, query.Limit);
    }

    private IEnumerable<EventEnvelope> ReadFile(string path, EventQuery query)
    {
        // Keep only the newest Limit matches of this file (lines are in append order, i.e. oldest first).
        var window = new Queue<EventEnvelope>();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var buffer = new StringBuilder();
            while (ReadBoundedLine(reader, buffer, out var tooLong))
            {
                if (tooLong || buffer.Length == 0) continue;
                var line = buffer.ToString();

                EventEnvelope? envelope;
                try
                {
                    envelope = JsonSerializer.Deserialize<EventEnvelope>(line, RyzhukJson.Options);
                }
                catch (JsonException)
                {
                    continue; // a partial last line from a crash, or a foreign line
                }

                if (envelope is null || !query.Matches(envelope)) continue;
                window.Enqueue(envelope);
                if (window.Count > query.Limit) window.Dequeue();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The file was deleted by retention or is locked: serve what was read so far.
        }

        return window;
    }

    /// <summary>
    /// Reads one line without ever holding more than <see cref="MaxReadLineChars"/> characters of it: a longer line is
    /// consumed up to its newline and reported as <paramref name="tooLong"/> (the caller skips it). False at end of file.
    /// </summary>
    private static bool ReadBoundedLine(StreamReader reader, StringBuilder buffer, out bool tooLong)
    {
        buffer.Clear();
        tooLong = false;
        var readAny = false;
        int c;
        while ((c = reader.Read()) >= 0)
        {
            readAny = true;
            if (c == '\n') return true;
            if (c == '\r') continue;
            if (buffer.Length >= MaxReadLineChars) tooLong = true;
            else buffer.Append((char)c);
        }

        return readAny;
    }

    /// <summary>The redacted, size-bounded line for an envelope, or null when it must not be stored.</summary>
    private string? BuildLine(EventEnvelope envelope)
    {
        // Redaction works on the parsed tree, never on the serialized text: JSON escaping (a '+' or a quote becomes a
        // \uXXXX escape) and the quote between a property name and its colon defeat the text patterns of the shared redactor.
        var node = JsonSerializer.SerializeToNode(envelope, RyzhukJson.Options) as JsonObject;
        if (node is null || !RedactNode(node)) return null;

        var text = node.ToJsonString();
        if (Encoding.UTF8.GetByteCount(text) <= _options.MaxLineBytes) return text;

        // Oversized: keep the envelope, replace data with a marker plus as long a preview as fits. Lines are never split.
        var dataText = node["data"]?.ToJsonString() ?? "null";
        var originalBytes = Encoding.UTF8.GetByteCount(dataText);
        var previewLength = Math.Min(dataText.Length, _options.MaxLineBytes / 2);
        while (true)
        {
            var preview = dataText[..previewLength];
            if (preview.Length > 0 && char.IsHighSurrogate(preview[^1])) preview = preview[..^1];

            node["data"] = new JsonObject
            {
                ["truncated"] = true,
                ["original_bytes"] = originalBytes,
                ["preview"] = preview,
            };
            var line = node.ToJsonString();
            if (Encoding.UTF8.GetByteCount(line) <= _options.MaxLineBytes) return line;
            if (previewLength == 0) return null; // the envelope fields alone exceed the limit

            previewLength = previewLength < 16 ? 0 : previewLength * 3 / 4;
        }
    }

    /// <summary>
    /// Redacts a JSON tree in place: the whole value of every property whose name looks like a credential is replaced,
    /// a property name that itself matches a secret pattern is renamed to <c>[REDACTED_KEY_n]</c> (n counts per object so
    /// distinct keys stay distinct; its value is replaced too), and every remaining string leaf goes through the shared
    /// secret patterns. Returns false (the event must be dropped) when a pattern timed out and the result cannot be trusted.
    /// </summary>
    private bool RedactNode(JsonNode? node, int depth = 0)
    {
        if (depth > MaxRedactionDepth) return false;

        switch (node)
        {
            case JsonObject obj:
                var keys = obj.Select(static p => p.Key).ToList();
                var renames = new HashSet<string>(StringComparer.Ordinal);
                foreach (var key in keys)
                {
                    var redactedKey = _redactor.RedactChunked(key);
                    if (!redactedKey.Complete) return false;
                    var keyIsSecret = !string.Equals(redactedKey.Text, key, StringComparison.Ordinal);
                    if (keyIsSecret) renames.Add(key);

                    if (keyIsSecret || SensitivePropertyName.IsSensitive(key))
                    {
                        obj[key] = RedactedValue;
                    }
                    else if (!RedactChild(obj[key], redacted => obj[key] = redacted, depth))
                    {
                        return false;
                    }
                }

                if (renames.Count > 0) RenameKeys(obj, keys, renames);
                return true;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    var index = i;
                    if (!RedactChild(array[index], redacted => array[index] = redacted, depth)) return false;
                }

                return true;
            default:
                return true;
        }
    }

    /// <summary>Rebuilds <paramref name="obj"/> with the same property order, giving every key in <paramref name="renames"/> a fresh <c>[REDACTED_KEY_n]</c> name.</summary>
    private static void RenameKeys(JsonObject obj, List<string> keys, HashSet<string> renames)
    {
        var used = new HashSet<string>(keys.Where(k => !renames.Contains(k)), StringComparer.Ordinal);
        var entries = keys.Select(k => (Key: k, Value: obj[k])).ToList();
        obj.Clear();

        var counter = 0;
        foreach (var (key, value) in entries)
        {
            var name = key;
            if (renames.Contains(key))
            {
                do
                {
                    counter++;
                    name = $"[REDACTED_KEY_{counter}]";
                }
                while (used.Contains(name));
                used.Add(name);
            }

            obj[name] = value;
        }
    }

    private bool RedactChild(JsonNode? child, Action<JsonNode?> replace, int depth)
    {
        if (child is JsonValue value && value.TryGetValue<string>(out var text))
        {
            if (!TryRedactString(text, depth, out var redacted)) return false;
            if (!ReferenceEquals(redacted, text)) replace(JsonValue.Create(redacted));
            return true;
        }

        return RedactNode(child, depth + 1);
    }

    private bool TryRedactString(string text, int depth, out string result)
    {
        result = text;

        // A string that itself holds a JSON document (an event carrying a serialized payload) is redacted structurally too.
        var trimmed = text.AsSpan().Trim();
        if (trimmed.Length > 1 && (trimmed[0] == '{' || trimmed[0] == '['))
        {
            try
            {
                var inner = JsonNode.Parse(text);
                if (inner is JsonObject or JsonArray)
                {
                    if (!RedactNode(inner, depth + 1)) return false;
                    text = inner.ToJsonString();
                }
            }
            catch (JsonException)
            {
                // Not JSON after all: the text patterns below still apply.
            }
        }

        var redacted = _redactor.RedactChunked(text);
        if (!redacted.Complete) return false;
        result = redacted.Text;
        return true;
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);

    private void RecordDrop(string error, bool degraded, bool countDrop = true)
    {
        if (countDrop) Interlocked.Increment(ref _dropped);
        lock (_gate)
        {
            _lastError = error;
            if (degraded) _degraded = true;
        }
    }

    /// <summary>Deletes day files past the retention window, then the oldest remaining ones while the total exceeds the cap. Caller holds the lock; never throws.</summary>
    private void RunRetention(DateOnly today)
    {
        _retentionDay = today;
        try
        {
            var files = ListFiles().OrderBy(static f => f.Day).ToList();
            var cutoff = today.AddDays(-RetentionDays);
            foreach (var file in files.Where(f => f.Day < cutoff).ToList())
            {
                if (TryDelete(file.Path)) files.Remove(file);
            }

            var total = files.Sum(static f => f.Length);
            foreach (var file in files)
            {
                if (total <= MaxTotalBytes || file.Day >= today) break;
                if (TryDelete(file.Path)) total -= file.Length;
            }

            _totalBytes = total;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _lastError = $"{ex.GetType().Name}: {ex.Message}";
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private List<(DateOnly Day, string Path, long Length)> ListFiles()
    {
        var result = new List<(DateOnly, string, long)>();
        if (!Directory.Exists(_directory)) return result;

        foreach (var path in Directory.EnumerateFiles(_directory, FilePrefix + "*" + FileExtension))
        {
            var name = Path.GetFileName(path);
            var stamp = name[FilePrefix.Length..^FileExtension.Length];
            if (stamp.Length == DayFormat.Length
                && DateOnly.TryParseExact(stamp, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                result.Add((day, path, new FileInfo(path).Length));
            }
        }

        return result;
    }
}
