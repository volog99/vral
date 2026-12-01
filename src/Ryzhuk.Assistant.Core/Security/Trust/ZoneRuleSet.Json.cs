using System.Text;
using System.Text.Json;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>The canonical JSON of a rule set: fixed key order, cells sorted, no whitespace; <see cref="Parse"/> is strict and fails with <c>invalid_rules</c>.</summary>
public sealed partial record ZoneRuleSet
{
    private const int MaxJsonBytes = 256 * 1024;
    private const int MaxCells = 512;
    private static readonly long MaxDurationSeconds = (long)TimeSpan.FromDays(30).TotalSeconds;

    public string ToCanonicalJson()
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("version", Version);
            w.WriteString("enforcement", Enforcement.ToString());
            w.WriteStartObject("durations");
            w.WriteNumber("l3", (long)Durations.L3.TotalSeconds);
            w.WriteNumber("l2", (long)Durations.L2.TotalSeconds);
            w.WriteNumber("l1", (long)Durations.L1.TotalSeconds);
            w.WriteEndObject();
            w.WriteString("enabledFactors", EnabledFactors.ToString());
            w.WriteStartArray("cells");
            foreach (var cell in Cells.OrderBy(c => c.Zone, StringComparer.Ordinal).ThenBy(c => (int)c.Place).ThenBy(c => (int)c.Op))
            {
                w.WriteStartObject();
                w.WriteString("zone", cell.Zone);
                w.WriteString("place", cell.Place.ToString());
                w.WriteString("op", cell.Op.ToString());
                w.WritePropertyName("requirement");
                WriteRequirement(w, cell.Requirement);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteRequirement(Utf8JsonWriter w, ZoneRequirement r)
    {
        w.WriteStartObject();
        w.WriteString("kind", r.Kind.ToString());
        w.WriteString("minLevel", r.MinLevel.ToString());
        w.WriteStartArray("anyOf");
        foreach (var set in r.AnyOf)
        {
            w.WriteStringValue(set.ToString());
        }

        w.WriteEndArray();
        w.WriteBoolean("operationSignature", r.OperationSignature);
        w.WriteBoolean("notify", r.Notify);
        w.WriteString("delay", r.Delay.ToString());
        w.WriteString("exemption", r.Exemption.ToString());
        if (r.OutsideScope is not null)
        {
            w.WritePropertyName("outsideScope");
            WriteRequirement(w, r.OutsideScope);
        }

        w.WriteEndObject();
    }

    /// <exception cref="TrustException"><c>invalid_rules</c> for anything that is not exactly the canonical shape and valid.</exception>
    public static ZoneRuleSet Parse(string json)
    {
        try
        {
            if (json is null || Encoding.UTF8.GetByteCount(json) > MaxJsonBytes)
            {
                throw Invalid();
            }

            RejectDuplicateKeys(json);
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            var root = Object(doc.RootElement, ["version", "enforcement", "durations", "enabledFactors", "cells"], []);
            var durations = Object(root["durations"], ["l3", "l2", "l1"], []);
            var parsedDurations = new TrustDurations(Seconds(durations["l3"]), Seconds(durations["l2"]), Seconds(durations["l1"]));
            if (!FactorSet.TryParse(Str(root["enabledFactors"]), out var enabled) || root["version"].ValueKind != JsonValueKind.Number || !root["version"].TryGetInt32(out var version) || version < 1)
            {
                throw Invalid();
            }

            var cellsElement = root["cells"];
            if (cellsElement.ValueKind != JsonValueKind.Array || cellsElement.GetArrayLength() > MaxCells)
            {
                throw Invalid();
            }

            var cells = new List<ZoneCell>();
            var seen = new HashSet<(string, Place, ZoneOperation)>();
            foreach (var element in cellsElement.EnumerateArray())
            {
                var c = Object(element, ["zone", "place", "op", "requirement"], []);
                var zone = Str(c["zone"]);
                var place = Name<Place>(c["place"]);
                var op = Name<ZoneOperation>(c["op"]);
                if (!ZoneIds.All.Contains(zone) || !seen.Add((zone, place, op)))
                {
                    throw Invalid();
                }

                var req = ParseRequirement(c["requirement"], place, 0);
                if (zone is ZoneIds.Chat or ZoneIds.Memory or ZoneIds.Jobs && HasDelay(req))
                {
                    throw Invalid();
                }

                cells.Add(new ZoneCell(zone, place, op, req));
            }

            // Strongest has no wait: a missing cell would lose the wait of its default (loosen, binding, mandate), so every default cell must be present.
            if (ZoneDefaults.Cells.Any(d => !seen.Contains((d.Zone, d.Place, d.Op))))
            {
                throw Invalid();
            }

            return new ZoneRuleSet(version, Name<TrustEnforcement>(root["enforcement"]), parsedDurations, enabled, cells);
        }
        catch (TrustException)
        {
            throw;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or KeyNotFoundException or OverflowException or ArgumentException)
        {
            throw Invalid();
        }
    }

    private static bool HasDelay(ZoneRequirement r) => r.Delay != DelayRule.None || r.OutsideScope is { } o && HasDelay(o);

    private static ZoneRequirement ParseRequirement(JsonElement element, Place place, int depth)
    {
        var r = Object(element, ["kind", "minLevel", "anyOf", "operationSignature", "notify", "delay", "exemption"], ["outsideScope"]);
        var kind = Name<RequirementKind>(r["kind"]);
        var min = Name<TrustLevel>(r["minLevel"]);
        var exemption = Name<ScopeExemption>(r["exemption"]);
        var sets = new List<FactorSet>();
        if (r["anyOf"].ValueKind != JsonValueKind.Array)
        {
            throw Invalid();
        }

        foreach (var item in r["anyOf"].EnumerateArray())
        {
            if (!FactorSet.TryParse(Str(item), out var set))
            {
                throw Invalid();
            }

            sets.Add(set);
        }

        ZoneRequirement? outside = null;
        if (r.TryGetValue("outsideScope", out var scope))
        {
            outside = depth < 3 ? ParseRequirement(scope, place, depth + 1) : throw Invalid();
        }

        // A proof with no set (closed) or an empty set (open by mistake) is never valid; a level the sets cannot reach would never open.
        var unreachable = kind == RequirementKind.Proof && (sets.Count == 0 || sets.Any(s => s.Mask == 0) || sets.Max(s => TrustLevelCalculator.LevelFor(s, place)) < min);
        if (unreachable || (exemption == ScopeExemption.None) != (outside is null))
        {
            throw Invalid();
        }

        return new ZoneRequirement(kind, min, sets, Bool(r["operationSignature"]), Bool(r["notify"]), Name<DelayRule>(r["delay"]), exemption, outside);
    }

    private static Dictionary<string, JsonElement> Object(JsonElement element, string[] required, string[] optional)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw Invalid();
        }

        var map = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!required.Contains(property.Name) && !optional.Contains(property.Name) || !map.TryAdd(property.Name, property.Value))
            {
                throw Invalid();
            }
        }

        return required.All(map.ContainsKey) ? map : throw Invalid();
    }

    private static string Str(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString()! : throw Invalid();

    private static bool Bool(JsonElement e) => e.ValueKind is JsonValueKind.True or JsonValueKind.False ? e.GetBoolean() : throw Invalid();

    private static TimeSpan Seconds(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Number || !e.TryGetInt64(out var seconds) || seconds < (long)TrustDefaults.ChallengeLifetime.TotalSeconds || seconds > MaxDurationSeconds)
        {
            throw Invalid();
        }

        return TimeSpan.FromSeconds(seconds);
    }

    /// <summary>An enum member by its exact name: no number, no other case, no undefined value.</summary>
    private static T Name<T>(JsonElement e)
        where T : struct, Enum
    {
        var text = Str(e);
        return Enum.GetNames<T>().Contains(text, StringComparer.Ordinal) ? Enum.Parse<T>(text) : throw Invalid();
    }

    private static void RejectDuplicateKeys(string json)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json), new JsonReaderOptions { MaxDepth = 16 });
        var scopes = new Stack<HashSet<string>?>();
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    scopes.Push([]);
                    break;
                case JsonTokenType.StartArray:
                    scopes.Push(null);
                    break;
                case JsonTokenType.EndObject or JsonTokenType.EndArray:
                    scopes.Pop();
                    break;
                case JsonTokenType.PropertyName when !scopes.Peek()!.Add(reader.GetString()!):
                    throw Invalid();
            }
        }
    }

    private static TrustException Invalid() => new("invalid_rules");
}
