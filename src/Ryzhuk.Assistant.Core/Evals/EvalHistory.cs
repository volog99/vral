using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.Evals;

public sealed record QualityTotals(int Total, int Passed, double PassRate);

public sealed record QualityCategory(string Name, int Total, int Passed, double PassRate);

/// <summary>A failed case: id and category ONLY. The report's <c>detail</c> and any other free text never leave the reader.</summary>
public sealed record QualityFailedCase(string Id, string Category);

public sealed record QualityLast(string StartedAt, int K, QualityTotals Overall, IReadOnlyList<QualityCategory> Categories, IReadOnlyList<QualityFailedCase> FailedCases);

public sealed record QualityTrendPoint(string StartedAt, int Passed, int Total, double PassRate);

public sealed record QualityBaseline(int Passed, int Total);

/// <summary>One proposed case of the separate group: id and category (sanitised) plus its green streak. Never free text.</summary>
public sealed record QualityProposedCase(string Id, string Category, bool Passed, int ConsecutivePasses, bool Stable);

/// <summary>FEATE1: the proposed-case group, apart from the baseline. <see cref="Cases"/> is capped at <see cref="EvalHistory.MaxFailedCases"/>; the counts cover every case of the status file.</summary>
public sealed record QualityProposed(int Total, int Passed, int Stable, int Skipped, IReadOnlyList<QualityProposedCase> Cases);

public sealed record QualitySnapshot(QualityLast? Last, IReadOnlyList<QualityTrendPoint> Trend, QualityBaseline? Baseline, QualityProposed? Proposed = null);

/// <summary>
/// QA1d: reads what <c>scripts/eval.ps1 -Publish</c> copied into <c>&lt;data&gt;/evals</c> (<c>last.json</c> = an <see cref="EvalReport"/>,
/// <c>history.jsonl</c> = one compact line per run, <c>baseline.json</c>) for the read-only "Qualità" panel. Files are untrusted input: each
/// part fails closed to null/empty on a missing, oversize (over <see cref="MaxFileBytes"/>), unreadable, malformed, wrong-version or
/// inconsistent file and never throws; a half-written history line is skipped. Only counts, rates, a normalised date and sanitised
/// ids/names are returned (control characters stripped, secrets redacted, capped at <see cref="MaxNameLength"/>).
/// </summary>
public static class EvalHistory
{
    public const int MaxFileBytes = 1024 * 1024;
    public const int MaxTrend = 20;
    public const int MaxFailedCases = 50;
    public const int MaxNameLength = 64;

    private const int MaxCategories = 50;
    private const int MaxCaseEntries = 10_000;
    private const int MaxK = 20;
    private const int TailBytes = 64 * 1024;

    private static readonly JsonDocumentOptions ParseOptions = new() { MaxDepth = 8 };

    public static QualitySnapshot Read(string dataRoot, Func<string, string>? redact, CancellationToken ct)
    {
        var folder = Path.Combine(dataRoot, "evals");
        var last = ParseLast(ReadWhole(Path.Combine(folder, "last.json"), ct), redact);
        ct.ThrowIfCancellationRequested();
        var trend = ParseTrend(ReadTail(Path.Combine(folder, "history.jsonl"), ct));
        ct.ThrowIfCancellationRequested();
        var baseline = ParseBaseline(ReadWhole(Path.Combine(folder, "baseline.json"), ct));
        ct.ThrowIfCancellationRequested();
        var proposed = ParseProposed(ReadWhole(Path.Combine(folder, "proposed-status.json"), ct), redact);
        return new QualitySnapshot(last, trend, baseline, proposed);
    }

    /// <summary>
    /// The proposed group from <c>proposed-status.json</c> (<see cref="EvalProposedStatus"/>). Null on any doubt: a wrong version, a negative
    /// count, an empty or repeated id, a streak that disagrees with <c>passed</c> or <c>stable</c>, or more than <see cref="MaxCaseEntries"/> cases.
    /// The counts cover every case; the list is capped at <see cref="MaxFailedCases"/>.
    /// </summary>
    internal static QualityProposed? ParseProposed(byte[]? bytes, Func<string, string>? redact)
    {
        using var doc = Parse(bytes);
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var root = doc.RootElement;
        if (!Int(root, "version", out var version) || version != EvalProposedStatus.Version
            || !Int(root, "skipped", out var skipped) || skipped < 0
            || !root.TryGetProperty("cases", out var cases) || cases.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var listed = new List<QualityProposedCase>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        int total = 0, passedCount = 0, stableCount = 0;
        foreach (var item in cases.EnumerateArray())
        {
            if (++total > MaxCaseEntries || item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("passed", out var passed) || passed.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || !item.TryGetProperty("stable", out var stable) || stable.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || !Int(item, "consecutivePasses", out var streak) || streak < 0
                || (passed.GetBoolean() ? streak < 1 : streak != 0)
                || stable.GetBoolean() != streak >= EvalProposedStatus.StableAfter
                || Text(item, "id", redact) is not { } id || !ids.Add(id))
            {
                return null;
            }

            passedCount += passed.GetBoolean() ? 1 : 0;
            stableCount += stable.GetBoolean() ? 1 : 0;
            if (listed.Count < MaxFailedCases)
            {
                listed.Add(new QualityProposedCase(id, Text(item, "category", redact) ?? "?", passed.GetBoolean(), streak, stable.GetBoolean()));
            }
        }

        return new QualityProposed(total, passedCount, stableCount, skipped, listed);
    }

    internal static QualityLast? ParseLast(byte[]? bytes, Func<string, string>? redact)
    {
        using var doc = Parse(bytes);
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var root = doc.RootElement;
        if (!Int(root, "version", out var version) || version != EvalRunner.ReportVersion
            || !Int(root, "k", out var k) || k < 1 || k > MaxK
            || !Date(root, "startedAt", out var startedAt)
            || !Counts(root, "overall", "passedK", out var overall)
            || !root.TryGetProperty("categories", out var categoriesElement) || categoriesElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var categories = new List<QualityCategory>();
        foreach (var property in categoriesElement.EnumerateObject())
        {
            if (categories.Count >= MaxCategories || property.Value.ValueKind != JsonValueKind.Object
                || !Counts(categoriesElement, property.Name, "passedK", out var totals) || Safe(property.Name, redact) is not { } name)
            {
                return null;
            }

            categories.Add(new QualityCategory(name, totals.Total, totals.Passed, totals.PassRate));
        }

        var failed = new List<QualityFailedCase>();
        if (root.TryGetProperty("cases", out var cases) && cases.ValueKind == JsonValueKind.Array)
        {
            var seen = 0;
            foreach (var item in cases.EnumerateArray())
            {
                if (++seen > MaxCaseEntries || failed.Count >= MaxFailedCases)
                {
                    break;
                }

                if (item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty("passed", out var passed) && passed.ValueKind == JsonValueKind.False
                    && Text(item, "id", redact) is { } id)
                {
                    failed.Add(new QualityFailedCase(id, Text(item, "category", redact) ?? "?"));
                }
            }
        }

        return new QualityLast(startedAt, k, overall, categories, failed);
    }

    internal static IReadOnlyList<QualityTrendPoint> ParseTrend(string[] lines)
    {
        var points = new List<QualityTrendPoint>();
        foreach (var line in lines)
        {
            using var doc = Parse(Encoding.UTF8.GetBytes(line));
            if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var root = doc.RootElement;
            if (Int(root, "passed", out var passed) && Int(root, "total", out var total) && Consistent(passed, total)
                && Int(root, "k", out var k) && k >= 1 && k <= MaxK && Date(root, "started_at", out var startedAt))
            {
                points.Add(new QualityTrendPoint(startedAt, passed, total, Rate(passed, total)));
            }
        }

        return points.Count <= MaxTrend ? points : points.GetRange(points.Count - MaxTrend, MaxTrend);
    }

    internal static QualityBaseline? ParseBaseline(byte[]? bytes)
    {
        using var doc = Parse(bytes);
        return doc is not null && doc.RootElement.ValueKind == JsonValueKind.Object
            && Int(doc.RootElement, "passed", out var passed) && Int(doc.RootElement, "total", out var total) && Consistent(passed, total)
            ? new QualityBaseline(passed, total)
            : null;
    }

    private static bool Consistent(int passed, int total) => passed >= 0 && total >= 0 && passed <= total;

    private static double Rate(int passed, int total) => total == 0 ? 0 : Math.Round((double)passed / total, 4);

    private static bool Counts(JsonElement parent, string property, string passedName, out QualityTotals totals)
    {
        totals = new QualityTotals(0, 0, 0);
        if (!parent.TryGetProperty(property, out var element) || element.ValueKind != JsonValueKind.Object
            || !Int(element, passedName, out var passed) || !Int(element, "total", out var total) || !Consistent(passed, total))
        {
            return false;
        }

        totals = new QualityTotals(total, passed, Rate(passed, total));
        return true;
    }

    private static bool Int(JsonElement element, string name, out int value)
    {
        value = 0;
        return element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out value);
    }

    private static bool Date(JsonElement element, string name, out string value)
    {
        value = string.Empty;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String
            || !DateTimeOffset.TryParse(property.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        value = parsed.ToString("o", CultureInfo.InvariantCulture);
        return true;
    }

    private static string? Text(JsonElement element, string name, Func<string, string>? redact) =>
        element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String ? Safe(property.GetString(), redact) : null;

    /// <summary>Control/format/separator characters out, secrets redacted BEFORE the cap (a cap could cut a token into an unrecognisable stub), then capped; null when nothing is left.</summary>
    internal static string? Safe(string? raw, Func<string, string>? redact)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        try
        {
            var text = Strip(raw.Length > 4 * MaxNameLength ? raw[..(4 * MaxNameLength)] : raw);
            if (redact is not null)
            {
                text = Strip(redact(text));
            }

            if (text.Length > MaxNameLength)
            {
                text = text[..MaxNameLength];
                if (char.IsHighSurrogate(text[^1]))
                {
                    text = text[..^1];
                }
            }

            return text.Trim() is { Length: > 0 } clean ? clean : null;
        }
        catch (Exception ex) when (ex is RegexMatchTimeoutException or ArgumentException)
        {
            return null;
        }
    }

    private static string Strip(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (!char.IsControl(c) && char.GetUnicodeCategory(c) is not (UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private static JsonDocument? Parse(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        var span = bytes.AsSpan();
        if (span.StartsWith("﻿"u8))
        {
            span = span[3..];
        }

        try
        {
            return JsonDocument.Parse(span.ToArray(), ParseOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static byte[]? ReadWhole(string path, CancellationToken ct)
    {
        try
        {
            using var stream = Open(path);
            if (stream.Length > MaxFileBytes)
            {
                return null;
            }

            return ReadExactly(stream, (int)stream.Length, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The last <see cref="TailBytes"/> of the file as lines, without the first (possibly cut) one: bounded memory whatever the file size.</summary>
    private static string[] ReadTail(string path, CancellationToken ct)
    {
        try
        {
            using var stream = Open(path);
            var start = Math.Max(0, stream.Length - TailBytes);
            stream.Seek(start, SeekOrigin.Begin);
            var text = Encoding.UTF8.GetString(ReadExactly(stream, (int)(stream.Length - start), ct)).TrimStart('﻿');
            var lines = text.Split('\n');
            return [.. lines.Skip(start > 0 ? 1 : 0).Select(l => l.Trim('\r', ' ', '\t', '﻿')).Where(l => l.Length > 0)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // ReadWrite|Delete sharing: eval.ps1 may be replacing the file while it is read (it moves a temp file over it).
    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);

    private static byte[] ReadExactly(FileStream stream, int count, CancellationToken ct)
    {
        var buffer = new byte[count];
        var read = 0;
        while (read < count)
        {
            ct.ThrowIfCancellationRequested();
            var n = stream.Read(buffer, read, count - read);
            if (n == 0)
            {
                return buffer[..read];
            }

            read += n;
        }

        return buffer;
    }
}
