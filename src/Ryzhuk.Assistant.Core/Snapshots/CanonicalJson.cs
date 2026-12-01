using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Snapshots;

/// <summary>
/// JSON canonico per lo SHA-256 dello snapshot (T-016, requisito 7): stessa struttura,
/// stesso hash, indipendentemente dall'ordine di inserimento di un dizionario (es.
/// ConfigDto.Permissions). Ordina ricorsivamente le chiavi di ogni oggetto; gli array
/// mantengono il proprio ordine (e' significativo, es. liste di scope).
/// </summary>
public static class CanonicalJson
{
    public static string Serialize(object value)
    {
        var node = JsonSerializer.SerializeToNode(value, RyzhukJson.Options);
        var sorted = Sort(node);
        return sorted?.ToJsonString(new JsonSerializerOptions { WriteIndented = false }) ?? "null";
    }

    public static string Sha256Hex(object value)
    {
        var canonical = Serialize(value);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(hash);
    }

    private static JsonNode? Sort(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                var sortedObj = new JsonObject();
                foreach (var key in obj.Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal))
                {
                    var child = obj[key];
                    sortedObj[key] = child is null ? null : Sort(child.DeepClone());
                }

                return sortedObj;
            case JsonArray arr:
                var sortedArr = new JsonArray();
                foreach (var item in arr)
                {
                    sortedArr.Add(item is null ? null : Sort(item.DeepClone()));
                }

                return sortedArr;
            default:
                return node;
        }
    }
}
