using System.Text.Json;
using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Recovery;

/// <summary>
/// Structural validation of a stored configuration (TASK-032b): valid JSON object that binds to <see cref="ConfigDto"/> with a
/// defined autonomy mode and defined permission states. Permission names and presence_mode are deliberately not judged here:
/// unknown names are denied by the policy engine and a bad presence_mode already fails closed on load.
/// </summary>
public static class RecoveryConfigValidator
{
    public static bool IsValid(string? json) => TryParse(json, out _);

    public static bool TryParse(string? json, out ConfigDto? config)
    {
        config = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            if (JsonNode.Parse(json) is not JsonObject node)
            {
                return false;
            }

            // presence_mode is validated (fail closed) by AssistantService on load, not here.
            foreach (var key in node.Select(pair => pair.Key).Where(k => string.Equals(k, "presence_mode", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                node.Remove(key);
            }

            var parsed = node.Deserialize<ConfigDto>(RyzhukJson.Options);
            if (parsed is null
                || !Enum.IsDefined(parsed.AutonomyMode)
                || parsed.Permissions is null
                || parsed.Permissions.Values.Any(p => p is null || !Enum.IsDefined(p.State)))
            {
                return false;
            }

            config = parsed;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }
}
