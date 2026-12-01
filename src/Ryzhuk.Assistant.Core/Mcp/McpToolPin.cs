using System.Text.Json;
using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Core.Snapshots;

namespace Ryzhuk.Assistant.Core.Mcp;

/// <summary>
/// MCPPIN1: the pin of one MCP tool is the SHA-256 of the canonical JSON of {name, description, inputSchema}.
/// The schema is parsed first, so key order and whitespace never change the hash; any change of the description
/// text or of a schema property does (anti rug-pull: a server rewriting a tool description after approval).
/// </summary>
public static class McpToolPin
{
    public static string Hash(string name, string? description, string? inputSchemaJson) =>
        CanonicalJson.Sha256Hex(new { name, description, inputSchema = ParseSchema(inputSchemaJson) });

    /// <summary>Hash formula used before MCPPIN1 (schema text hashed verbatim); only to recognise a legacy stored hash as "unchanged" once.</summary>
    internal static string LegacyHash(string name, string? description, string? inputSchemaJson) =>
        CanonicalJson.Sha256Hex(new { name, description, input_schema = inputSchemaJson });

    // An unparsable schema is hashed as its raw text: still deterministic, and any edit still changes the hash.
    private static JsonNode? ParseSchema(string? inputSchemaJson)
    {
        if (inputSchemaJson is null)
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(inputSchemaJson);
        }
        catch (JsonException)
        {
            return JsonValue.Create(inputSchemaJson);
        }
    }
}
