using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.Chat;

/// <summary>Small models wrap JSON in prose, code fences or reasoning blocks: this finds the object and parses it, or says no.</summary>
internal static partial class ModelJson
{
    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ThinkBlock();

    /// <summary>Parses the outermost <c>{...}</c> object of <paramref name="modelText"/>. The caller disposes the document.</summary>
    public static JsonDocument? TryParseObject(string? modelText)
    {
        if (string.IsNullOrWhiteSpace(modelText))
        {
            return null;
        }

        var text = ThinkBlock().Replace(modelText, "");
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return null;
        }

        try
        {
            var document = JsonDocument.Parse(text.AsMemory(start, end - start + 1));
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return document;
            }

            document.Dispose();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The model text without reasoning blocks, trimmed.</summary>
    public static string StripReasoning(string? modelText) =>
        string.IsNullOrWhiteSpace(modelText) ? "" : ThinkBlock().Replace(modelText, "").Trim();
}
