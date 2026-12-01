using System.Globalization;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.AgentActivity;

/// <summary>Raw fields of an <c>agent-*.meta.json</c> sidecar. Strings are unsanitized; <see cref="TranscriptLineParser.ParseLines"/> sanitizes them before use.</summary>
public sealed record SubagentMeta(string? AgentType, string? Description, string? ToolUseId, bool StoppedByUser);

/// <summary>
/// Identity of the transcript file being parsed. <see cref="RunId"/> is <c>main:&lt;sessionId&gt;</c> for the main file and
/// <c>&lt;sessionId&gt;/&lt;agentId&gt;</c> for a subagent file (agent ids are only unique within a session). The parser only checks the <c>main:</c> prefix.
/// </summary>
public sealed record TranscriptFileContext(string SessionId, string RunId, string ProjectLabel, SubagentMeta? Meta);

/// <summary>
/// Reduced, pure parser for Claude Code transcript lines. It keeps only token usage, a few classified file/spawn actions and session facts.
/// Transcript content is untrusted: prompt and response text, command text and tool output are never read into any record, and the
/// <c>input</c> of a tool is read only for the tools that are classified (see <c>TryClassify</c>).
/// </summary>
public static class TranscriptLineParser
{
    private const string TranscriptSource = "transcript";
    private const string MainRunPrefix = "main:";
    private const int MaxIdChars = 100;
    private const int MaxLabelChars = 120;
    private const int MaxBranchChars = 200;

    // Per-call token counts above this (ten billion) are rejected as malformed.
    private const long MaxTokenCount = 10_000_000_000;
    private const int MaxDescriptionChars = 200;
    private const int MaxAgentTypeChars = 60;
    private const int MaxTargetChars = 300;
    private const int MaxVersionChars = 40;
    private const int MaxLineChars = 1_048_576;
    private const int MaxUnparsedVersions = 50;
    private const string NullVersionKey = "\0null";
    private const string OverflowVersionKey = "\0other";
    private const string OverflowVersionLabel = "(other)";

    // ISO 8601 round-trip shapes only: DateTimeOffset.TryParse would accept "10:00" and complete it with today's date.
    private static readonly string[] TimestampFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
        "yyyy-MM-dd'T'HH:mm:ssK",
    ];

    private static readonly IReadOnlyList<string> VersionPrefixes = Array.AsReadOnly(["2.1."]);

    /// <summary>Client version prefixes whose line format this parser was verified against.</summary>
    public static IReadOnlyList<string> KnownClientVersionPrefixes => VersionPrefixes;

    /// <summary>Reads a subagent sidecar. Null when the text is not a JSON object.</summary>
    public static SubagentMeta? ParseMeta(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return new SubagentMeta(
                StringOrNull(root, "agentType"),
                StringOrNull(root, "description"),
                StringOrNull(root, "toolUseId"),
                root.TryGetProperty("stoppedByUser", out var stopped) && stopped.ValueKind == JsonValueKind.True);
        }
        catch (Exception ex) when (IsMalformedJson(ex))
        {
            return null;
        }
    }

    /// <summary>Invalid JSON, or valid JSON whose strings cannot be decoded (a lone surrogate escape makes <c>GetString</c> throw).</summary>
    private static bool IsMalformedJson(Exception ex) => ex is JsonException or ArgumentException or InvalidOperationException;

    /// <summary>Parses the given lines of one transcript. Never throws on content; problems are counted as <see cref="IngestIssue"/>s.</summary>
    public static TranscriptBatch ParseLines(TranscriptFileContext context, IEnumerable<string> lines, SecretRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(redactor);

        var state = new BatchState(context, redactor);
        foreach (var line in lines)
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                state.Consume(line);
            }
        }

        return state.ToBatch();
    }

    private static string? StringOrNull(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Absent or null is fine (null result); anything other than a string is malformed.</summary>
    private static bool TryString(JsonElement element, string name, out string? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = property.GetString();
        return true;
    }

    /// <summary>
    /// Absent or null is fine (null result); anything other than a non-negative integer up to <see cref="MaxTokenCount"/> is malformed
    /// (a count that large is not a real token count, and summing a few of them would overflow the store's totals).
    /// </summary>
    private static bool TryCount(JsonElement element, string name, out long? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (property.ValueKind != JsonValueKind.Number || !property.TryGetInt64(out var number) || number < 0 || number > MaxTokenCount)
        {
            return false;
        }

        value = number;
        return true;
    }

    /// <summary>Absent or null is fine (null result); anything other than an object is malformed.</summary>
    private static bool TryObject(JsonElement element, string name, out JsonElement? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (property.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        value = property;
        return true;
    }

    private static bool TryTimestamp(JsonElement element, out DateTimeOffset? value)
    {
        value = null;
        if (!TryString(element, "timestamp", out var text))
        {
            return false;
        }

        if (text is null)
        {
            return true;
        }

        if (!DateTimeOffset.TryParseExact(text, TimestampFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            return false;
        }

        value = parsed;
        return true;
    }

    private static bool TryReadUsage(JsonElement usage, out TokenUsage result)
    {
        result = new TokenUsage(null, null, null, null, null, null);
        if (!TryCount(usage, "input_tokens", out var input)
            || !TryCount(usage, "output_tokens", out var output)
            || !TryCount(usage, "cache_read_input_tokens", out var cacheRead)
            || !TryCount(usage, "cache_creation_input_tokens", out var cacheCreationTotal)
            || !TryObject(usage, "cache_creation", out var cacheCreation)
            || !TryObject(usage, "output_tokens_details", out var outputDetails))
        {
            return false;
        }

        long? write5m = null;
        long? write1h = null;
        if (cacheCreation is { } split
            && (!TryCount(split, "ephemeral_5m_input_tokens", out write5m) || !TryCount(split, "ephemeral_1h_input_tokens", out write1h)))
        {
            return false;
        }

        if (write5m is null && write1h is null)
        {
            // No split reported: the whole creation total is billed at the 5-minute rate.
            write5m = cacheCreationTotal;
        }

        long? thinking = null;
        if (outputDetails is { } details && !TryCount(details, "thinking_tokens", out thinking))
        {
            return false;
        }

        result = new TokenUsage(input, output, write5m, write1h, cacheRead, thinking);
        return true;
    }

    private static TokenUsage MaxUsage(TokenUsage a, TokenUsage b) => new(
        Max(a.Input, b.Input),
        Max(a.Output, b.Output),
        Max(a.CacheWrite5m, b.CacheWrite5m),
        Max(a.CacheWrite1h, b.CacheWrite1h),
        Max(a.CacheRead, b.CacheRead),
        Max(a.Thinking, b.Thinking));

    private static long? Max(long? a, long? b) => a is null ? b : b is null ? a : Math.Max(a.Value, b.Value);

    /// <summary>The only tools whose <c>input</c> may be read. Every other tool is ignored without touching its input.</summary>
    private static bool TryClassify(string toolName, out ActionKind kind, out string targetProperty)
    {
        switch (toolName)
        {
            case "Edit":
            case "MultiEdit":
                kind = ActionKind.FileEdit;
                targetProperty = "file_path";
                return true;
            case "NotebookEdit":
                kind = ActionKind.FileEdit;
                targetProperty = "notebook_path";
                return true;
            case "Write":
                kind = ActionKind.FileCreate;
                targetProperty = "file_path";
                return true;
            case "Agent":
            case "Task":
                kind = ActionKind.AgentSpawn;
                targetProperty = "subagent_type";
                return true;
            default:
                kind = default;
                targetProperty = string.Empty;
                return false;
        }
    }

    private sealed record PendingAction(string Id, ActionKind Kind, string ToolName, string? Target);

    private sealed record LineData(
        DateTimeOffset? Timestamp,
        string? GitBranch,
        string? Model,
        string? MessageId,
        TokenUsage? Usage,
        IReadOnlyList<PendingAction> Actions);

    private sealed class BatchState
    {
        private readonly TranscriptFileContext _context;
        private readonly SecretRedactor _redactor;
        private readonly bool _isMain;
        private readonly SubagentMeta? _meta;
        private readonly List<ApiCallRecord> _apiCalls = [];
        private readonly Dictionary<string, int> _apiCallIndex = new(StringComparer.Ordinal);
        private readonly List<ActionRecord> _actions = [];
        private readonly HashSet<string> _actionIds = new(StringComparer.Ordinal);
        private readonly List<IngestIssue> _issues = [];
        private readonly Dictionary<string, int> _unparsed = new(StringComparer.Ordinal);

        private bool _sawLine;
        private bool _unknownVersionReported;
        private DateTimeOffset? _firstAt;
        private DateTimeOffset? _lastAt;
        private string? _gitBranch;
        private string? _version;
        private string? _model;

        public BatchState(TranscriptFileContext context, SecretRedactor redactor)
        {
            _context = context;
            _redactor = redactor;
            _isMain = context.RunId.StartsWith(MainRunPrefix, StringComparison.Ordinal);
            _meta = _isMain ? null : context.Meta;
        }

        public void Consume(string line)
        {
            // The collector enforces the byte limit; this guards the parser when it is used on its own.
            if (line.Length > MaxLineChars)
            {
                CountUnparsed();
                return;
            }

            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    CountUnparsed();
                    return;
                }

                Process(root);
            }
            catch (Exception ex) when (IsMalformedJson(ex))
            {
                CountUnparsed();
            }
        }

        public TranscriptBatch ToBatch()
        {
            foreach (var (key, count) in _unparsed)
            {
                var version = key switch
                {
                    NullVersionKey => null,
                    OverflowVersionKey => OverflowVersionLabel,
                    _ => key,
                };
                _issues.Add(new IngestIssue(TranscriptSource, version, IngestIssueKind.UnparsedLine, count));
            }

            SessionObservation? session = null;
            RunObservation? run = null;
            if (_sawLine)
            {
                session = new SessionObservation(
                    _context.SessionId,
                    Sanitize(_context.ProjectLabel, MaxLabelChars) ?? string.Empty,
                    _gitBranch,
                    _version,
                    _firstAt,
                    _lastAt);
                run = new RunObservation(
                    _context.RunId,
                    _context.SessionId,
                    _isMain ? "main" : Sanitize(_meta?.AgentType, MaxAgentTypeChars) ?? "unknown",
                    _isMain ? null : Sanitize(_meta?.Description, MaxDescriptionChars),
                    Sanitize(_meta?.ToolUseId, MaxIdChars),
                    _model,
                    _firstAt,
                    _lastAt,
                    _meta is { StoppedByUser: true } ? RunOutcome.StoppedByUser : RunOutcome.Unknown,
                    _gitBranch);
            }

            return new TranscriptBatch(_apiCalls, _actions, [], session, run, _issues);
        }

        private void Process(JsonElement root)
        {
            // The version is noted first so that even a dropped line is attributed to the right client version.
            if (!TryString(root, "version", out var rawVersion))
            {
                CountUnparsed();
                return;
            }

            NoteVersion(Sanitize(rawVersion, MaxVersionChars));

            if (!TryRead(root, out var data))
            {
                CountUnparsed();
                return;
            }

            Apply(data);
        }

        private bool TryRead(JsonElement root, out LineData data)
        {
            data = new LineData(null, null, null, null, null, []);
            if (!TryTimestamp(root, out var timestamp)
                || !TryString(root, "gitBranch", out var rawBranch)
                || !TryString(root, "type", out var type)
                || !TryString(root, "cwd", out var cwd))
            {
                return false;
            }

            var branch = Sanitize(rawBranch, MaxBranchChars);
            if (type != "assistant")
            {
                data = data with { Timestamp = timestamp, GitBranch = branch };
                return true;
            }

            // An assistant line cannot be placed on the time axis without a timestamp.
            if (timestamp is null || !TryObject(root, "message", out var message))
            {
                return false;
            }

            if (message is not { } assistant)
            {
                data = data with { Timestamp = timestamp, GitBranch = branch };
                return true;
            }

            if (!TryString(assistant, "id", out var rawId)
                || !TryString(assistant, "model", out var rawModel)
                || !TryObject(assistant, "usage", out var usageElement)
                || !TryReadActions(assistant, cwd, out var actions))
            {
                return false;
            }

            TokenUsage? usage = null;
            if (usageElement is { } usageObject)
            {
                if (!TryReadUsage(usageObject, out var parsed))
                {
                    return false;
                }

                usage = parsed;
            }

            data = new LineData(timestamp, branch, Sanitize(rawModel, MaxIdChars), Sanitize(rawId, MaxIdChars), usage, actions);
            return true;
        }

        private bool TryReadActions(JsonElement message, string? cwd, out IReadOnlyList<PendingAction> actions)
        {
            var result = new List<PendingAction>();
            actions = result;
            if (!message.TryGetProperty("content", out var content) || content.ValueKind is JsonValueKind.Null or JsonValueKind.String)
            {
                return true;
            }

            if (content.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            foreach (var block in content.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                if (!TryString(block, "type", out var blockType))
                {
                    return false;
                }

                if (blockType != "tool_use")
                {
                    continue;
                }

                if (!TryString(block, "name", out var name) || name is null)
                {
                    return false;
                }

                // Unlisted tools (Bash, Read, MCP, ...) are dropped here: their input is never read.
                if (!TryClassify(name, out var kind, out var targetProperty))
                {
                    continue;
                }

                if (!TryString(block, "id", out var rawId) || Sanitize(rawId, MaxIdChars) is not { } id)
                {
                    return false;
                }

                result.Add(new PendingAction(id, kind, name, ReadTarget(block, kind, targetProperty, cwd)));
            }

            return true;
        }

        private string? ReadTarget(JsonElement toolUse, ActionKind kind, string targetProperty, string? cwd)
        {
            if (!toolUse.TryGetProperty("input", out var input)
                || input.ValueKind != JsonValueKind.Object
                || StringOrNull(input, targetProperty) is not { } raw)
            {
                return null;
            }

            return kind == ActionKind.AgentSpawn
                ? Sanitize(raw, MaxAgentTypeChars)
                : Sanitize(ActivityPaths.ToRepoRelative(raw, cwd), MaxTargetChars);
        }

        private void Apply(LineData data)
        {
            _sawLine = true;
            if (data.Timestamp is { } at)
            {
                _firstAt = _firstAt is null || at < _firstAt ? at : _firstAt;
                _lastAt = _lastAt is null || at > _lastAt ? at : _lastAt;
            }

            _gitBranch = data.GitBranch ?? _gitBranch;
            _model = data.Model ?? _model;

            if (data.MessageId is { } messageId && data.Timestamp is { } callAt)
            {
                var incoming = new ApiCallRecord(messageId, _context.RunId, data.Model, callAt, data.Usage ?? new TokenUsage(null, null, null, null, null, null));
                if (_apiCallIndex.TryGetValue(messageId, out var index))
                {
                    var existing = _apiCalls[index];
                    _apiCalls[index] = existing with
                    {
                        Model = incoming.Model ?? existing.Model,
                        At = incoming.At < existing.At ? incoming.At : existing.At,
                        Usage = MaxUsage(existing.Usage, incoming.Usage),
                    };
                }
                else
                {
                    _apiCallIndex[messageId] = _apiCalls.Count;
                    _apiCalls.Add(incoming);
                }
            }

            foreach (var action in data.Actions)
            {
                if (_actionIds.Add(action.Id) && data.Timestamp is { } actionAt)
                {
                    _actions.Add(new ActionRecord(action.Id, _context.RunId, actionAt, action.Kind, action.ToolName, action.Target, null, null, null));
                }
            }
        }

        private void NoteVersion(string? version)
        {
            if (version is null)
            {
                return;
            }

            _version = version;
            if (!_unknownVersionReported && !VersionPrefixes.Any(prefix => version.StartsWith(prefix, StringComparison.Ordinal)))
            {
                _unknownVersionReported = true;
                _issues.Add(new IngestIssue(TranscriptSource, version, IngestIssueKind.UnknownVersion, 1));
            }
        }

        private void CountUnparsed()
        {
            // Versions are sanitized (control characters stripped), so the "\0" sentinel keys cannot collide with a real one.
            var key = _version ?? NullVersionKey;
            if (!_unparsed.ContainsKey(key) && _unparsed.Count >= MaxUnparsedVersions)
            {
                key = OverflowVersionKey;
            }

            _unparsed[key] = _unparsed.GetValueOrDefault(key) + 1;
        }

        /// <summary><see cref="SecretRedactor.Redact"/>, then <see cref="UntrustedText.StripInvisible"/>, then <see cref="UntrustedText.Bound"/>; null when blank.</summary>
        private string? Sanitize(string? text, int maxChars)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            var clean = UntrustedText.Bound(UntrustedText.StripInvisible(_redactor.Redact(text)), maxChars).Trim();
            return clean.Length == 0 ? null : clean;
        }
    }
}
