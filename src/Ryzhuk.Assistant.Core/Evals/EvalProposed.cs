using System.Globalization;
using System.Text.Json;

namespace Ryzhuk.Assistant.Core.Evals;

/// <summary>
/// FEATE1: the proposed eval cases (one file per accepted draft, same format as <c>evals/cases</c>) kept in a data-dir folder, run as a group
/// apart from the baseline. The folder is untrusted data: unlike <see cref="EvalCaseLoader.LoadDirectory"/> a bad file is skipped and counted,
/// never fatal, so one broken proposal cannot hide the others or fail the eval gate.
/// </summary>
public static class EvalProposed
{
    public const int MaxFiles = 200;

    /// <summary>
    /// Loads every <c>*.json</c> of <paramref name="folder"/> on its own (at most <see cref="MaxFiles"/>, in name order) with the baseline validation.
    /// A malformed, oversize, wrong-version or invalid file, a file whose id repeats an earlier proposed id or is in <paramref name="baselineIds"/>,
    /// and every file beyond the cap is skipped and counted. A missing or empty folder is an empty suite. Never throws for file content.
    /// </summary>
    public static (EvalSuite Suite, int Skipped) Load(string folder, IReadOnlySet<string> baselineIds)
    {
        string[] files;
        try
        {
            files = Directory.Exists(folder) ? [.. Directory.GetFiles(folder, "*.json").OrderBy(f => f, StringComparer.Ordinal)] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (new EvalSuite([]), 0);
        }

        var skipped = Math.Max(0, files.Length - MaxFiles);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var cases = new List<EvalCase>();
        foreach (var file in files.Take(MaxFiles))
        {
            List<EvalCase> parsed;
            try
            {
                parsed = EvalCaseLoader.ReadFile(file);
            }
            catch (Exception ex) when (ex is EvalLoadException or IOException or UnauthorizedAccessException)
            {
                skipped++;
                continue;
            }

            // The whole file or nothing: a file may hold several cases, and a half-accepted file would be surprising.
            var fileIds = new HashSet<string>(StringComparer.Ordinal);
            if (parsed.Any(c => baselineIds.Contains(c.Id) || ids.Contains(c.Id) || !fileIds.Add(c.Id)))
            {
                skipped++;
                continue;
            }

            ids.UnionWith(fileIds);
            cases.AddRange(parsed);
        }

        return (new EvalSuite(cases.OrderBy(c => c.Id, StringComparer.Ordinal).ToList()), skipped);
    }

    /// <summary>
    /// Writes the status file atomically: per case of <paramref name="report"/> a passed run adds one to the previous streak, a failed run resets it
    /// to zero; a case is stable from 3 consecutive green runs. Cases missing from the report are dropped.
    /// A previous file that is unreadable, oversize, malformed or of another version restarts every streak from zero.
    /// </summary>
    public static void UpdateStatus(string statusPath, EvalReport report, int skipped, TimeProvider? time = null)
    {
        var previous = EvalProposedStatus.ReadStreaks(statusPath);
        var cases = report.Cases.Select(c =>
        {
            var before = previous.GetValueOrDefault(c.Id);
            var streak = c.Passed ? (before == int.MaxValue ? before : before + 1) : 0;
            return new EvalProposedStatus.CaseEntry(c.Id, c.Category, c.Passed, streak, streak >= EvalProposedStatus.StableAfter);
        }).ToList();
        var file = new EvalProposedStatus.StatusFile(
            EvalProposedStatus.Version, (time ?? TimeProvider.System).GetUtcNow().ToString("o", CultureInfo.InvariantCulture), Math.Max(0, skipped), cases);
        EvalFiles.WriteAtomic(statusPath, JsonSerializer.Serialize(file, EvalProposedStatus.Options));
    }
}

/// <summary>The on-disk shape of <c>proposed-status.json</c> and the defensive read of the previous streaks (the reader for the panel is <see cref="EvalHistory"/>).</summary>
internal static class EvalProposedStatus
{
    internal const int Version = 1;
    internal const int StableAfter = 3;

    internal sealed record CaseEntry(string Id, string Category, bool Passed, int ConsecutivePasses, bool Stable);

    internal sealed record StatusFile(int Version, string Updated, int Skipped, IReadOnlyList<CaseEntry> Cases);

    internal static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static readonly JsonDocumentOptions ParseOptions = new() { MaxDepth = 8 };

    /// <summary>The previous consecutive-pass counts by id; empty (everything restarts from zero) on a missing, oversize, unreadable, malformed or wrong-version file. An entry whose streak is non-numeric or negative, or whose stable flag is not a boolean, restarts only that case.</summary>
    internal static Dictionary<string, int> ReadStreaks(string path)
    {
        var streaks = new Dictionary<string, int>(StringComparer.Ordinal);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > EvalHistory.MaxFileBytes)
            {
                return streaks;
            }

            using var doc = JsonDocument.Parse(File.ReadAllBytes(path), ParseOptions);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != Version
                || !doc.RootElement.TryGetProperty("cases", out var cases) || cases.ValueKind != JsonValueKind.Array)
            {
                return streaks;
            }

            foreach (var item in cases.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } name
                    && item.TryGetProperty("consecutivePasses", out var streak) && streak.ValueKind == JsonValueKind.Number && streak.TryGetInt32(out var count) && count >= 0
                    && (!item.TryGetProperty("stable", out var stable) || stable.ValueKind is JsonValueKind.True or JsonValueKind.False))
                {
                    streaks[name] = count;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            streaks.Clear();
        }

        return streaks;
    }
}
