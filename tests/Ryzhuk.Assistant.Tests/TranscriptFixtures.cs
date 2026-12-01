using System.Globalization;
using System.Text.Json;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Synthetic Claude Code transcript lines and sidecar metadata for parser, collector and smoke tests.
/// Shapes follow the real format (client 2.1.x) but contain no real content.
/// </summary>
public static class TranscriptFixtures
{
    public const string KnownVersion = "2.1.287";
    public const string DefaultTimestamp = "2026-10-13T10:00:00.000Z";

    /// <summary>One assistant transcript line. <paramref name="usage"/> and each tool use are raw JSON fragments (see <see cref="ToolUse"/>).</summary>
    public static string AssistantLine(string id, string model, string? usage, string cwd, string? gitBranch, params string[] toolUses) =>
        AssistantLineAt(DefaultTimestamp, KnownVersion, id, model, usage, cwd, gitBranch, toolUses);

    /// <summary>Like <see cref="AssistantLine"/> with an explicit timestamp and client version.</summary>
    public static string AssistantLineAt(string timestamp, string version, string id, string model, string? usage, string cwd, string? gitBranch, params string[] toolUses)
    {
        var content = toolUses.Length == 0
            ? "[{\"type\":\"text\",\"text\":\"SYNTHETIC_RESPONSE_TEXT\"}]"
            : "[" + string.Join(",", toolUses) + "]";
        var message = "{\"id\":" + Quote(id) + ",\"model\":" + Quote(model) + ",\"role\":\"assistant\",\"content\":" + content
            + (usage is null ? string.Empty : ",\"usage\":" + usage) + "}";
        return "{\"type\":\"assistant\",\"timestamp\":" + Quote(timestamp) + ",\"version\":" + Quote(version)
            + ",\"cwd\":" + Quote(cwd)
            + (gitBranch is null ? string.Empty : ",\"gitBranch\":" + Quote(gitBranch))
            + ",\"message\":" + message + "}";
    }

    /// <summary>A line of another type (user, system, ...) carrying only the session-level fields.</summary>
    public static string PlainLine(string type, string timestamp, string version, string? gitBranch) =>
        "{\"type\":" + Quote(type) + ",\"timestamp\":" + Quote(timestamp) + ",\"version\":" + Quote(version)
        + (gitBranch is null ? string.Empty : ",\"gitBranch\":" + Quote(gitBranch))
        + ",\"message\":{\"role\":\"user\",\"content\":\"SYNTHETIC_PROMPT_TEXT\"}}";

    /// <summary>A <c>tool_use</c> content block; <paramref name="inputJson"/> is a raw JSON value.</summary>
    public static string ToolUse(string id, string name, string inputJson) =>
        "{\"type\":\"tool_use\",\"id\":" + Quote(id) + ",\"name\":" + Quote(name) + ",\"input\":" + inputJson + "}";

    /// <summary>Contents of an <c>agent-*.meta.json</c> sidecar.</summary>
    public static string MetaJson(string? agentType, string? description, string? toolUseId, bool stoppedByUser)
    {
        var parts = new List<string>();
        if (agentType is not null)
        {
            parts.Add("\"agentType\":" + Quote(agentType));
        }

        if (description is not null)
        {
            parts.Add("\"description\":" + Quote(description));
        }

        if (toolUseId is not null)
        {
            parts.Add("\"toolUseId\":" + Quote(toolUseId));
        }

        parts.Add("\"stoppedByUser\":" + (stoppedByUser ? "true" : "false"));
        return "{" + string.Join(",", parts) + "}";
    }

    public static DateTimeOffset Utc(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    private static string Quote(string value) => JsonSerializer.Serialize(value);
}
