using System.Text.Json;

namespace Ryzhuk.Assistant.Core.Evals;

/// <summary>One golden case: <see cref="Expect"/> is domain-specific JSON (route, structured fields, state checks); <see cref="Cassette"/> names the recorded model answers a domain replays.</summary>
public sealed record EvalCase(string Id, string Category, string Input, JsonElement Expect, string? Cassette = null, IReadOnlyList<string>? Tags = null);

/// <summary>The cases of every <c>*.json</c> file of a directory, ordered by Id.</summary>
public sealed record EvalSuite(IReadOnlyList<EvalCase> Cases);

/// <summary>Verdict of one grader or one domain run; <see cref="Detail"/> is short and never carries more than 200 chars of actual output.</summary>
public sealed record EvalGrade(bool Passed, string Detail);

/// <summary>A case file or cassette is malformed or has an unknown version: nothing partial is used (fail closed).</summary>
public sealed class EvalLoadException(string message) : Exception(message);

/// <summary>Runs the cases of one <see cref="Category"/> (QA1b adds the real adapters).</summary>
public interface IEvalDomain
{
    string Category { get; }

    Task<EvalGrade> RunAsync(EvalCase c, CancellationToken ct);
}

/// <summary>LLM judge for fuzzy criteria only, through an executor with a rubric. Interface only: no implementation in QA1a.</summary>
public interface IEvalJudge
{
    Task<EvalGrade> JudgeAsync(string rubric, string output, CancellationToken ct);
}

/// <summary>Loads versioned golden case files; any problem rejects the whole directory.</summary>
public static class EvalCaseLoader
{
    public const int SupportedVersion = 1;
    private const long MaxFileBytes = 8 * 1024 * 1024;
    private const int MaxIdLength = 128;

    private sealed record CaseFile(int Version, List<EvalCase>? Cases);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static EvalSuite LoadDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            throw new EvalLoadException("case directory not found");
        }

        var cases = new List<EvalCase>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.GetFiles(path, "*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            foreach (var c in ReadFile(file))
            {
                if (!ids.Add(c.Id))
                {
                    throw new EvalLoadException($"duplicate case id '{c.Id}'");
                }

                cases.Add(c);
            }
        }

        return new EvalSuite(cases.OrderBy(c => c.Id, StringComparer.Ordinal).ToList());
    }

    /// <summary>One case file, fully validated; throws <see cref="EvalLoadException"/>. Internal so the proposed-case loader can skip a bad file instead of rejecting the folder.</summary>
    internal static List<EvalCase> ReadFile(string file)
    {
        var name = Path.GetFileName(file);
        if (new FileInfo(file).Length > MaxFileBytes)
        {
            throw new EvalLoadException($"{name}: file too large");
        }

        CaseFile? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<CaseFile>(File.ReadAllText(file), Options);
        }
        catch (JsonException)
        {
            throw new EvalLoadException($"{name}: malformed JSON");
        }

        if (parsed is null || parsed.Version != SupportedVersion)
        {
            throw new EvalLoadException($"{name}: unsupported version");
        }

        var cases = parsed.Cases ?? throw new EvalLoadException($"{name}: no cases");
        foreach (var c in cases)
        {
            if (c is null || string.IsNullOrWhiteSpace(c.Id) || string.IsNullOrWhiteSpace(c.Category) || string.IsNullOrEmpty(c.Input)
                || c.Id.Length > MaxIdLength || c.Id.Any(char.IsControl) || c.Category.Any(char.IsControl)
                || c.Expect.ValueKind == JsonValueKind.Undefined)
            {
                throw new EvalLoadException($"{name}: invalid case");
            }
        }

        return cases;
    }
}
