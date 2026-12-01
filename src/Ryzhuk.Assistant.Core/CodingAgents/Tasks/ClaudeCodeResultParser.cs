using System.Text.Json;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Broker;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// What the Claude Code run reported about itself (parsed from <c>--output-format json</c> stdout). Everything here is
/// UNTRUSTED text or numbers produced by the agent: <see cref="ResultExcerpt"/> and <see cref="StderrRedacted"/> are
/// redacted and bounded, and must be rendered as plain text only (the panel uses <c>textContent</c>).
/// <see cref="Parsed"/> false means no usable result object was found; the other members are then empty/zero-like.
/// </summary>
internal sealed record ClaudeRunSummary(
    bool Parsed,
    bool IsError,
    string ResultExcerpt,
    decimal? CostUsd,
    long? InputTokens,
    long? OutputTokens,
    int? NumTurns,
    TimeSpan? Duration,
    string StderrRedacted,
    IReadOnlyList<ClaudeDeniedTool>? DeniedTools = null);

/// <summary>
/// A tool the agent tried to use and the permission layer refused (<c>permission_denials[].tool_name</c> of the final result).
/// <see cref="Name"/> is either a validated tool identifier or <see cref="ClaudeCodeResultParser.OtherToolName"/>: free text
/// from the agent never gets through. <see cref="Count"/> is how many denials carried that name.
/// </summary>
internal sealed record ClaudeDeniedTool(string Name, int Count);

/// <summary>The published secret patterns (<c>Broker/secret-patterns.json</c> next to the assembly), loaded once.</summary>
internal static class CodingTaskRedactor
{
    private static readonly Lazy<SecretRedactor> Shared = new(
        () => SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json")),
        LazyThreadSafetyMode.ExecutionAndPublication);

    /// <exception cref="IOException">The patterns file is missing: redaction is never skipped, so callers fail instead.</exception>
    public static SecretRedactor Default => Shared.Value;
}

/// <summary>
/// Parses the stdout/stderr tails of a Claude Code run (TASK-003c spec §3.6 step 7, §8 #11). The result is the LAST
/// complete top-level JSON object of stdout that looks like a Claude result (<c>type</c> = <c>result</c> or an
/// <c>is_error</c> flag): anything printed before it, and a stdout cut mid-object, can neither replace nor forge it.
/// </summary>
internal static partial class ClaudeCodeResultParser
{
    /// <summary>Stands for every denied tool name that is not a plain identifier.</summary>
    public const string OtherToolName = "other";

    /// <summary>Maximum distinct denied tool names kept.</summary>
    public const int MaxDeniedToolNames = 20;

    /// <summary>Maximum characters of the agent's <c>result</c> text kept (after redaction).</summary>
    public const int MaxExcerptChars = 4_000;

    /// <summary>Maximum characters of stderr kept (after redaction); the END of the stream is kept.</summary>
    public const int MaxStderrChars = 4_000;

    /// <summary>
    /// Text is truncated to this many characters BEFORE redaction, which is below the redactor's 65 536-character chunk
    /// size: the whole text is redacted in one block, so no secret is split across a block boundary.
    /// </summary>
    private const int RedactionWindowChars = 60_000;

    /// <summary>Upper bound of stdout examined (the caller already bounds the tail; this is defence in depth).</summary>
    private const int MaxStdoutChars = 4_000_000;

    private const long MaxDurationMs = long.MaxValue / TimeSpan.TicksPerMillisecond;

    public static ClaudeRunSummary Parse(string stdoutTail, string stderrTail) =>
        Parse(stdoutTail, stderrTail, CodingTaskRedactor.Default);

    public static ClaudeRunSummary Parse(string stdoutTail, string stderrTail, SecretRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(stdoutTail);
        ArgumentNullException.ThrowIfNull(stderrTail);
        ArgumentNullException.ThrowIfNull(redactor);
        var stderr = RedactTail(stderrTail, MaxStderrChars, redactor);

        var stdout = stdoutTail;
        if (stdout.Length > MaxStdoutChars)
        {
            stdout = stdout[^MaxStdoutChars..];
        }

        var json = LastCompleteTopLevelObject(stdout);
        if (json is null)
        {
            return Unparsed(stderr);
        }

        try
        {
            using var document = JsonDocument.Parse(json.Value.ToString());
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !LooksLikeResult(root))
            {
                return Unparsed(stderr);
            }

            var hasUsage = root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object;
            var turns = GetLong(root, "num_turns");
            var durationMs = GetLong(root, "duration_ms");
            return new ClaudeRunSummary(
                Parsed: true,
                IsError: root.TryGetProperty("is_error", out var isError) && isError.ValueKind == JsonValueKind.True,
                ResultExcerpt: RedactHead(GetString(root, "result"), MaxExcerptChars, redactor),
                CostUsd: GetDecimal(root, "total_cost_usd"),
                InputTokens: hasUsage ? NonNegative(GetLong(usage, "input_tokens")) : null,
                OutputTokens: hasUsage ? NonNegative(GetLong(usage, "output_tokens")) : null,
                NumTurns: turns is >= 0 and <= int.MaxValue ? (int)turns : null,
                Duration: durationMs is >= 0 and <= MaxDurationMs ? TimeSpan.FromMilliseconds(durationMs.Value) : null,
                StderrRedacted: stderr,
                DeniedTools: ReadDeniedTools(root, redactor));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // InvalidOperationException: a string value that cannot be decoded (a lone surrogate escape) throws from GetString.
            return Unparsed(stderr);
        }
    }

    /// <summary>
    /// Tool names of <c>permission_denials</c>, deduplicated with counts in first-seen order. A name that is not a plain tool
    /// identifier, or that the secret redactor would alter, is reported as <see cref="OtherToolName"/> (the arguments of a denied call are never read); at most
    /// <see cref="MaxDeniedToolNames"/> distinct names are kept.
    /// </summary>
    private static IReadOnlyList<ClaudeDeniedTool> ReadDeniedTools(JsonElement root, SecretRedactor redactor)
    {
        if (!root.TryGetProperty("permission_denials", out var denials) || denials.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var order = new List<string>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var denial in denials.EnumerateArray())
        {
            var name = denial.ValueKind == JsonValueKind.Object && denial.TryGetProperty("tool_name", out var raw) && raw.ValueKind == JsonValueKind.String
                ? raw.GetString()
                : null;
            var safe = name is not null && ToolNamePattern().IsMatch(name) && IsUnchangedByRedaction(name, redactor) ? name : OtherToolName;
            if (counts.TryGetValue(safe, out var seen))
            {
                counts[safe] = seen + 1;
            }
            else if (order.Count < MaxDeniedToolNames)
            {
                order.Add(safe);
                counts[safe] = 1;
            }
        }

        return [.. order.Select(n => new ClaudeDeniedTool(n, counts[n]))];
    }

    /// <summary>A name that looks like a secret (the redactor would change it) or that cannot be checked is not reported.</summary>
    private static bool IsUnchangedByRedaction(string name, SecretRedactor redactor)
    {
        var redacted = redactor.RedactChunked(name);
        return redacted.Complete && string.Equals(redacted.Text, name, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_.:-]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ToolNamePattern();

    private static long? NonNegative(long? value) => value is >= 0 ? value : null;

    private static ClaudeRunSummary Unparsed(string stderr) =>
        new(Parsed: false, IsError: false, ResultExcerpt: "", CostUsd: null, InputTokens: null, OutputTokens: null, NumTurns: null, Duration: null, StderrRedacted: stderr);

    private static bool LooksLikeResult(JsonElement root) =>
        (root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "result")
        || (root.TryGetProperty("is_error", out var isError) && isError.ValueKind is JsonValueKind.True or JsonValueKind.False);

    /// <summary>
    /// Single forward pass tracking object depth and JSON strings (so braces inside strings are ignored). String state is only
    /// tracked inside an object, so a tail that starts in the middle of a string cannot invert it. A closing brace at depth 0
    /// is noise (the head of the object was cut away) and is skipped. Anything outside objects is ignored.
    /// </summary>
    private static ReadOnlyMemory<char>? LastCompleteTopLevelObject(string text)
    {
        var depth = 0;
        var inString = false;
        var escaped = false;
        var start = -1;
        ReadOnlyMemory<char>? last = null;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (c == '\\')
                {
                    escaped = true;
                }
                else if (c == '"')
                {
                    inString = false;
                }

                continue;
            }

            switch (c)
            {
                case '"' when depth > 0:
                    inString = true;
                    break;
                case '{':
                    if (depth == 0)
                    {
                        start = i;
                    }

                    depth++;
                    break;
                case '}' when depth > 0:
                    depth--;
                    if (depth == 0)
                    {
                        last = text.AsMemory(start, i - start + 1);
                    }

                    break;
            }
        }

        return last;
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static long? GetLong(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

    private static decimal? GetDecimal(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) && number >= 0m
            ? number
            : null;

    /// <summary>Redacts the first <see cref="RedactionWindowChars"/> characters, then keeps at most <paramref name="max"/> of them.</summary>
    private static string RedactHead(string text, int max, SecretRedactor redactor)
    {
        if (text.Length == 0)
        {
            return "";
        }

        var window = SafeSlice(text, 0, Math.Min(text.Length, RedactionWindowChars));
        var redacted = redactor.RedactChunked(window);
        return redacted.Complete ? SafeSlice(redacted.Text, 0, Math.Min(redacted.Text.Length, max)) : RedactionUnavailable;
    }

    /// <summary>Redacts the last <see cref="RedactionWindowChars"/> characters, then keeps the last <paramref name="max"/> of them.</summary>
    private static string RedactTail(string text, int max, SecretRedactor redactor)
    {
        if (text.Length == 0)
        {
            return "";
        }

        var from = Math.Max(0, text.Length - RedactionWindowChars);
        var redacted = redactor.RedactChunked(SafeSlice(text, from, text.Length - from));
        if (!redacted.Complete)
        {
            return RedactionUnavailable;
        }

        var keep = Math.Min(redacted.Text.Length, max);
        return SafeSlice(redacted.Text, redacted.Text.Length - keep, keep);
    }

    private const string RedactionUnavailable = "[redaction unavailable: text withheld]";

    /// <summary>Substring that never starts or ends inside a surrogate pair (a lone surrogate would break later JSON/hash steps).</summary>
    private static string SafeSlice(string text, int start, int length)
    {
        var end = start + length;
        if (start > 0 && start < text.Length && char.IsLowSurrogate(text[start]) && char.IsHighSurrogate(text[start - 1]))
        {
            start++;
        }

        if (end > start && end < text.Length && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]))
        {
            end--;
        }

        return end > start ? text[start..end] : "";
    }
}
