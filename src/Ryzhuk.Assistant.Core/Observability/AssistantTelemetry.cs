using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Chat;

namespace Ryzhuk.Assistant.Core.Observability;

/// <summary>The only span kinds that exist. A span whose operation name is not one of these is stored as <see cref="Unknown"/>.</summary>
public static class SpanKinds
{
    public const string Mission = "mission";
    public const string Experiment = "experiment";
    public const string ChatTurn = "chat_turn";
    public const string ModelCall = "model_call";
    public const string ExecutorCall = "executor_call";
    public const string ToolCall = "tool_call";
    public const string Unknown = "unknown";

    public static IReadOnlyList<string> All { get; } = [Mission, Experiment, ChatTurn, ModelCall, ExecutorCall, ToolCall];

    public static bool IsRoot(string kind) => kind is Mission or Experiment or ChatTurn;
}

/// <summary>
/// OBS1a: the attribute ALLOWLIST. Only these keys are ever stored and each value is cut to a plain identifier or a number; a prompt, an
/// answer, an argument value, a URL or an exception message has no key here and cannot be stored by accident. Fail closed: a value that
/// is not a plain identifier becomes <see cref="Redacted"/>.
/// </summary>
public static class SpanAttributes
{
    public const string GenAiSystem = "gen_ai.system";
    public const string RequestModel = "gen_ai.request.model";
    public const string InputTokens = "gen_ai.usage.input_tokens";
    public const string OutputTokens = "gen_ai.usage.output_tokens";
    public const string CacheReadTokens = "gen_ai.usage.cache_read_input_tokens";
    public const string CacheWriteTokens = "gen_ai.usage.cache_creation_input_tokens";
    public const string CostEur = "ryzhuk.cost_eur";
    public const string Outcome = "ryzhuk.outcome";
    public const string CacheStatus = "ryzhuk.cache";
    public const string ExecutorId = "ryzhuk.executor_id";
    public const string ToolName = "ryzhuk.tool_name";
    public const string SubjectId = "ryzhuk.subject_id";
    public const string MemoryIds = "ryzhuk.memory_ids";
    public const string MemoryCount = "ryzhuk.memory_count";
    public const string RouteReason = "ryzhuk.route_reason";

    public const string Redacted = "redacted";

    private static readonly HashSet<string> Numeric = new(StringComparer.Ordinal) { InputTokens, OutputTokens, CacheReadTokens, CacheWriteTokens, CostEur, MemoryCount };

    private static readonly HashSet<string> Text = new(StringComparer.Ordinal) { GenAiSystem, RequestModel, Outcome, CacheStatus, ExecutorId, ToolName, SubjectId };

    /// <summary>Tool names the mission runner implements; any other name (model-supplied text) is not stored.</summary>
    private static readonly HashSet<string> KnownTools = new(StringComparer.Ordinal) { "fs.write", "fs.edit", "fs.read", "fs.list", "fs.search", "shell.run" };

    private static readonly Regex Identifier = new(@"^[A-Za-z0-9][A-Za-z0-9._:\-]{0,63}$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>FEATS4a: at most this many memory ids are stored on a span (the true total is <see cref="MemoryCount"/>).</summary>
    public const int MaxMemoryIds = 20;

    public static bool IsAllowed(string key) => Numeric.Contains(key) || Text.Contains(key) || key is MemoryIds or RouteReason;

    /// <summary>The storable form of <paramref name="value"/> for <paramref name="key"/>, or null when the key is not allowlisted.</summary>
    public static string? Sanitize(string key, object? value)
    {
        if (Numeric.Contains(key))
        {
            return value switch
            {
                long l when l >= 0 => l.ToString(CultureInfo.InvariantCulture),
                int i when i >= 0 => i.ToString(CultureInfo.InvariantCulture),
                decimal d when d >= 0m => d.ToString(CultureInfo.InvariantCulture),
                string s when decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) && d >= 0m => d.ToString(CultureInfo.InvariantCulture),
                _ => Redacted,
            };
        }

        if (key == RouteReason)
        {
            return value is string reason && RouteReasons.All.Contains(reason, StringComparer.Ordinal) ? reason : Redacted;
        }

        if (key == MemoryIds)
        {
            return SanitizeIds(value);
        }

        if (!Text.Contains(key))
        {
            return null;
        }

        var text = value as string;
        if (text is null || !Identifier.IsMatch(text) || (key == ToolName && !KnownTools.Contains(text)))
        {
            return Redacted;
        }

        return text;
    }

    /// <summary>A comma-separated list (or a sequence) of 1 to <see cref="MaxMemoryIds"/> plain identifiers; anything else fails closed as a whole.</summary>
    private static string SanitizeIds(object? value)
    {
        var ids = value switch
        {
            string list => list.Split(','),
            IEnumerable<string> sequence => sequence.ToArray(),
            _ => null,
        };
        return ids is { Length: >= 1 and <= MaxMemoryIds } && ids.All(id => Identifier.IsMatch(id)) ? string.Join(',', ids) : Redacted;
    }
}

/// <summary>
/// OBS1a: the one <see cref="ActivitySource"/> of the assistant. With no listener attached (tracing off) <see cref="Start"/> returns null
/// and every helper is a no-op, so the off path costs one null check. Spans never carry prompt or answer text, arguments or secrets: see
/// <see cref="SpanAttributes"/>.
/// </summary>
public static class AssistantTelemetry
{
    public const string SourceName = "Ryzhuk.Assistant";

    public static ActivitySource Source { get; } = new(SourceName);

    /// <param name="newTrace">True for the root of a mission, experiment or chat turn: a fresh random trace and no parent span, whatever span is current.
    /// <c>parentContext: default</c> is NOT enough: .NET then parents the span to <see cref="Activity.Current"/> (the ASP.NET request activity,
    /// built from the caller's <c>traceparent</c>), so the trace id would be caller-chosen and two turns could share it; an explicit context with
    /// only a trace id still gets a generated parent span id. So the ambient activity is detached: <see cref="Activity.Current"/> is an AsyncLocal,
    /// and a root is always started inside its own awaited async method, whose context change never flows back to the caller (the request's own
    /// current activity is unchanged). Inside that method <see cref="Activity.Current"/> is null once the root stops.</param>
    public static Activity? Start(string kind, bool newTrace = false)
    {
        if (!Source.HasListeners())
        {
            return null;
        }

        if (newTrace)
        {
            Activity.Current = null;
        }

        return Source.StartActivity(kind, ActivityKind.Internal);
    }

    /// <summary>Sets an allowlisted attribute; a key outside the allowlist is dropped.</summary>
    public static void Set(Activity? activity, string key, object? value)
    {
        if (activity is null || Sanitize(key, value) is not { } clean)
        {
            return;
        }

        activity.SetTag(key, clean);
    }

    private static string? Sanitize(string key, object? value) => SpanAttributes.Sanitize(key, value);
}
