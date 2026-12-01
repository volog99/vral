using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Security.Quarantine;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>
/// The text an owner signs for a gate call, an approval or a route (spec 7): <c>"&lt;action&gt; &lt;resource&gt; · &lt;summary&gt; · sha256:&lt;64 hex&gt;"</c>.
/// The hash is SHA-256 of the whole length-prefixed tuple (len32 little-endian of the UTF-8 byte count, then the bytes, for action, resource and payload),
/// so cutting the visible part never makes two different requests equal and a delimiter in one part never moves into the next. The visible part
/// is NFC (before any cut), shows control, format and invisible code points as <c>\uXXXX</c> and is cut only on text-element boundaries with an explicit
/// <c>…[+N]</c> marker, summary first, then resource. The result is always accepted by <see cref="ITrustEngine.IssueChallenge"/>.
/// </summary>
public static class TrustTransactionText
{
    private const string Separator = " · ";
    private const string HashLabel = "sha256:";
    private const int HashChars = 64;

    // action + " " + resource, two separators, the label and the hash: the part that is never cut.
    private const int FixedRunes = 1 + 2 * 3 + 7 + HashChars;

    public static string Build(string action, string resource, string? payloadJson)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(resource);
        var hash = TupleHash(action, resource, payloadJson ?? string.Empty);
        var actionUnits = Units(action);
        var resourceUnits = Units(resource);
        var summaryUnits = Units(Summary(payloadJson));

        var budget = TrustDefaults.MaxTransactionText - FixedRunes;
        int a = RuneLength(actionUnits), r = RuneLength(resourceUnits), s = RuneLength(summaryUnits);
        int sMin = Math.Min(s, MarkerLength(summaryUnits.Count)), rMin = Math.Min(r, MarkerLength(resourceUnits.Count));
        string actionText, resourceText, summaryText;
        if (a + r + s <= budget)
        {
            (actionText, resourceText, summaryText) = (string.Concat(actionUnits), string.Concat(resourceUnits), string.Concat(summaryUnits));
        }
        else if (budget - a - r >= sMin)
        {
            (actionText, resourceText, summaryText) = (string.Concat(actionUnits), string.Concat(resourceUnits), Fit(summaryUnits, budget - a - r));
        }
        else if (budget - a - sMin >= rMin)
        {
            (actionText, resourceText, summaryText) = (string.Concat(actionUnits), Fit(resourceUnits, budget - a - sMin), Fit(summaryUnits, sMin));
        }
        else
        {
            (actionText, resourceText, summaryText) = (Fit(actionUnits, budget - sMin - rMin), Fit(resourceUnits, rMin), Fit(summaryUnits, sMin));
        }

        // The engine normalizes what it is given: doing it here keeps the text a fixed point (an escape followed by a combining mark may compose).
        var visible = $"{actionText} {resourceText}{Separator}{summaryText}{Separator}{HashLabel}{hash}";
        return CanonicalComposition.Compose(visible.Normalize(NormalizationForm.FormC));
    }

    private static string TupleHash(string action, string resource, string payload)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[4];
        foreach (var part in new[] { action, resource, payload })
        {
            var bytes = Encoding.UTF8.GetBytes(part);
            BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
            hash.AppendData(length);
            hash.AppendData(bytes);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static int MarkerLength(int count) => 4 + count.ToString(CultureInfo.InvariantCulture).Length;

    private static int RuneLength(List<string> units) => units.Sum(u => u.EnumerateRunes().Count());

    /// <summary>The units as they are when they fit, else the longest prefix of whole units followed by <c>…[+N]</c>, N = units removed.</summary>
    private static string Fit(List<string> units, int budget)
    {
        if (RuneLength(units) <= budget)
        {
            return string.Concat(units);
        }

        var prefix = 0;
        var lengths = new int[units.Count + 1];
        for (var i = 0; i < units.Count; i++)
        {
            prefix += units[i].EnumerateRunes().Count();
            lengths[i + 1] = prefix;
        }

        for (var keep = units.Count - 1; keep >= 0; keep--)
        {
            var marker = $"…[+{(units.Count - keep).ToString(CultureInfo.InvariantCulture)}]";
            if (lengths[keep] + marker.Length <= budget)
            {
                return string.Concat(units.Take(keep)) + marker;
            }
        }

        return string.Empty;
    }

    /// <summary>NFC, then one unit per text element with its control, format and invisible code points written as <c>\uXXXX</c>; a lone surrogate is a unit of its own.</summary>
    private static List<string> Units(string text)
    {
        var units = new List<string>();
        var run = new StringBuilder();
        for (var i = 0; i < text.Length;)
        {
            if (Rune.DecodeFromUtf16(text.AsSpan(i), out _, out var consumed) == OperationStatus.Done)
            {
                run.Append(text, i, consumed);
                i += consumed;
                continue;
            }

            Flush(run, units);
            units.Add(Escape(text[i]));
            i++;
        }

        Flush(run, units);
        return units;
    }

    private static void Flush(StringBuilder run, List<string> units)
    {
        if (run.Length == 0)
        {
            return;
        }

        var composed = CanonicalComposition.Compose(run.ToString().Normalize(NormalizationForm.FormC));
        var elements = StringInfo.GetTextElementEnumerator(composed);
        Span<char> pair = stackalloc char[2];
        while (elements.MoveNext())
        {
            var element = (string)elements.Current;
            var sb = new StringBuilder(element.Length);
            foreach (var rune in element.EnumerateRunes())
            {
                if (!TrustEngine.IsInvisibleOrControl(rune))
                {
                    sb.Append(rune.ToString());
                    continue;
                }

                foreach (var unit in pair[..rune.EncodeToUtf16(pair)])
                {
                    sb.Append(Escape(unit));
                }
            }

            units.Add(sb.ToString());
        }

        run.Clear();
    }

    private static string Escape(char unit) => "\\u" + ((int)unit).ToString("X4", CultureInfo.InvariantCulture);

    /// <summary>Canonical JSON (keys in ordinal order, no spaces); a payload that is not JSON is shown as text after a fixed marker. Never throws.</summary>
    private static string Summary(string? payloadJson)
    {
        if (string.IsNullOrEmpty(payloadJson))
        {
            return "-";
        }

        try
        {
            using var document = JsonDocument.Parse(payloadJson);
            var sb = new StringBuilder();
            WriteCanonical(document.RootElement, sb);
            return sb.ToString();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return "invalid-json:" + payloadJson;
        }
    }

    private static void WriteCanonical(JsonElement element, StringBuilder sb)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                sb.Append('{');
                var first = true;
                foreach (var property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    sb.Append(first ? string.Empty : ",");
                    first = false;
                    WriteString(property.Name, sb);
                    sb.Append(':');
                    WriteCanonical(property.Value, sb);
                }

                sb.Append('}');
                break;
            case JsonValueKind.Array:
                sb.Append('[');
                var firstItem = true;
                foreach (var item in element.EnumerateArray())
                {
                    sb.Append(firstItem ? string.Empty : ",");
                    firstItem = false;
                    WriteCanonical(item, sb);
                }

                sb.Append(']');
                break;
            case JsonValueKind.String:
                WriteString(element.GetString() ?? string.Empty, sb);
                break;
            default:
                sb.Append(element.GetRawText());
                break;
        }
    }

    // Quote and backslash only; the invisible code points are escaped once, later, by Units.
    private static void WriteString(string value, StringBuilder sb) =>
        sb.Append('"').Append(value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)).Append('"');
}
