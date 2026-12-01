using System.Text.Json;
using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;

namespace Ryzhuk.Assistant.Core.Runtime;

/// <summary>
/// SECFIX1 F7: redaction at the persistence sinks (audit ledger, mission steps, mission transcript) with the same patterns as the
/// command broker (<c>secret-patterns.json</c> through <see cref="SecretRedactor.RedactChunked"/>). Fails closed: an incomplete
/// redaction, an exception or a missing patterns file stores <see cref="IncompletePlaceholder"/>, never the raw text.
/// Lives in Runtime so that Audit can use it without depending on Broker (which depends on Audit).
/// </summary>
public sealed class StoredSecretRedaction
{
    public const string IncompletePlaceholder = "[REDACTION_INCOMPLETE]";

    private readonly Func<string, RedactionResult> _redact;

    public StoredSecretRedaction(Func<string, RedactionResult> redact) => _redact = redact;

    /// <summary>The published secret patterns; a missing patterns file throws inside <see cref="Text"/>, which stores the placeholder.</summary>
    public static StoredSecretRedaction Default { get; } = new(static text => CodingTaskRedactor.Default.RedactChunked(text));

    public string Text(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        try
        {
            var result = _redact(text);
            return result.Complete ? result.Text : IncompletePlaceholder;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return IncompletePlaceholder;
        }
    }

    /// <summary>Redacts every string value of a JSON document (so the result stays valid JSON); non-JSON input is redacted as plain text.</summary>
    public string Json(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return json ?? string.Empty;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return Text(json);
        }

        var incomplete = false;
        var redacted = Walk(root, ref incomplete);
        return incomplete ? JsonSerializer.Serialize(new { redacted = IncompletePlaceholder }) : redacted?.ToJsonString() ?? "null";
    }

    private JsonNode? Walk(JsonNode? node, ref bool incomplete)
    {
        switch (node)
        {
            case JsonValue value when value.TryGetValue<string>(out var s):
                var clean = Text(s);
                incomplete |= clean == IncompletePlaceholder && s != IncompletePlaceholder;
                return JsonValue.Create(clean);
            case JsonObject obj:
                var result = new JsonObject();
                foreach (var (key, child) in obj)
                {
                    result[Text(key)] = Walk(child, ref incomplete);
                }

                return result;
            case JsonArray array:
                var items = new JsonArray();
                foreach (var child in array)
                {
                    items.Add(Walk(child, ref incomplete));
                }

                return items;
            default:
                return node?.DeepClone();
        }
    }
}
