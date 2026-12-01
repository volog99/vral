using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.SelfImprovement;

/// <summary>
/// Bounded reader of the self-assessment report a configured check prints (TASK-017). The text is the output of code in the clone
/// being measured, so it is UNTRUSTED: it is size-capped, depth-capped, limited to <see cref="MaxResults"/> results, every id is
/// validated, and anything that does not fit (a bad id or status, a repeated id or key, too many results) makes the WHOLE report
/// unreadable. An unreadable report means "no benchmarks", which can never make an experiment eligible; it is never a pass.
/// Only the allow-listed fields are read: <c>results[].{benchmark_id|id, status, category, metric_name, metric_value, unit}</c>, in
/// any key casing (<c>benchmarkId</c>, <c>BenchmarkId</c>, <c>benchmark_id</c>). Summaries and evidence texts are never read or kept.
/// </summary>
public static partial class ExperimentBenchmarkReport
{
    public const int MaxChars = 64 * 1024;
    public const int MaxDepth = 8;
    public const int MaxResults = 200;
    public const int MaxIdLength = 64;

    private const int MaxUnitLength = 16;

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        MaxDepth = MaxDepth,
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    /// <summary><c>^[A-Za-z0-9_.:-]{1,64}$</c>, the shape of every id that reaches a stored measurement or a reason code.</summary>
    public static bool IsValidId(string? value) => value is not null && IdPattern().IsMatch(value);

    /// <summary>
    /// The benchmarks of the report in <paramref name="text"/> (the whole text, or else its last non-empty line, because a check's
    /// output tail may start in the middle of a longer output); null when no valid report is found.
    /// </summary>
    public static IReadOnlyList<ExperimentBenchmark>? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxChars)
        {
            return null;
        }

        var trimmed = text.Trim();
        if (TryParseDocument(trimmed) is { } whole)
        {
            return whole;
        }

        var lastLine = trimmed.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        return lastLine is not null && lastLine.Length != trimmed.Length ? TryParseDocument(lastLine) : null;
    }

    private static IReadOnlyList<ExperimentBenchmark>? TryParseDocument(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, ParseOptions);
            return document.RootElement.ValueKind == JsonValueKind.Object ? ReadReport(document.RootElement) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<ExperimentBenchmark>? ReadReport(JsonElement root)
    {
        if (!TryCollect(root, ["results"], out var fields) || !fields.TryGetValue("results", out var results) || results.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        if (results.GetArrayLength() > MaxResults)
        {
            return null;
        }

        var benchmarks = new List<ExperimentBenchmark>(results.GetArrayLength());
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in results.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object || ReadBenchmark(element) is not { } benchmark || !ids.Add(benchmark.Id))
            {
                return null;
            }

            benchmarks.Add(benchmark);
        }

        return benchmarks;
    }

    private static ExperimentBenchmark? ReadBenchmark(JsonElement element)
    {
        if (!TryCollect(element, ["benchmarkid", "id", "status", "category", "metricname", "metricvalue", "unit"], out var fields)
            || fields.ContainsKey("benchmarkid") == fields.ContainsKey("id"))
        {
            return null;
        }

        var id = Text(fields, fields.ContainsKey("benchmarkid") ? "benchmarkid" : "id");
        var status = ExperimentBenchmarkStatuses.Normalize(Text(fields, "status"));
        if (!IsValidId(id) || status is null)
        {
            return null;
        }

        // The optional fields are descriptive: one that does not fit is dropped, it does not discard the benchmark.
        var category = Text(fields, "category");
        var metricName = Text(fields, "metricname");
        var unit = Text(fields, "unit");
        double? value = fields.TryGetValue("metricvalue", out var number)
            && number.ValueKind == JsonValueKind.Number
            && number.TryGetDouble(out var parsed)
            && double.IsFinite(parsed)
                ? parsed
                : null;

        return new ExperimentBenchmark(
            id!,
            IsValidId(category) ? category!.ToLowerInvariant() : null,
            status,
            IsValidId(metricName) ? metricName : null,
            value,
            unit is { Length: > 0 and <= MaxUnitLength } && !unit.Any(char.IsControl) ? unit : null);
    }

    /// <summary>
    /// Gathers the wanted keys (names compared without underscores, lowercase). False when a wanted key appears twice: which of the
    /// two the producer meant is not decidable, so the object is refused.
    /// </summary>
    private static bool TryCollect(JsonElement element, string[] wanted, out Dictionary<string, JsonElement> fields)
    {
        fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            var name = property.Name.Replace("_", "", StringComparison.Ordinal).ToLowerInvariant();
            if (Array.IndexOf(wanted, name) >= 0 && !fields.TryAdd(name, property.Value))
            {
                return false;
            }
        }

        return true;
    }

    private static string? Text(Dictionary<string, JsonElement> fields, string key) =>
        fields.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex(@"^[A-Za-z0-9_.:-]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();
}
