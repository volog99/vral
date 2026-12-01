using Ryzhuk.Assistant.Core.CodingAgents.Tasks;

namespace Ryzhuk.Assistant.Core.SelfImprovement;

/// <summary>
/// The paths a candidate must not change if its own verdict is to mean anything (TASK-017): the benchmarks and everything else
/// under <c>SelfImprovement</c>, the tests, the build configuration that decides which analyzers and packages are used, the
/// verification script, the check definitions / allowlist and the CI workflows. The benchmarks and the gate are produced by
/// running the CANDIDATE'S code, so a candidate that edits these can grade itself. This is a tripwire for the obvious forms, not a
/// proof: the verdict stays advisory (<see cref="ExperimentVerdict.OwnerReviewRequired"/>).
/// New src code (startup hooks, source generators) is NOT caught: tripwire only, owner approval is mandatory in TASK-018.
/// </summary>
public static class ExperimentHarnessPaths
{
    private const string Sources = "src";
    private static readonly string[] HarnessDirectories = ["Benchmarks", "SelfImprovement"];

    /// <summary>The check definitions and the command allowlist: what a "passed" check is allowed to mean.</summary>
    private static readonly string[] HarnessFiles =
    [
        "scripts/verify.ps1",
        "src/Ryzhuk.Assistant.Core/Broker/CommandAllowlistConfig.cs",
        "src/Ryzhuk.Assistant.Core/Broker/CommandAllowlistProvider.cs",
        "src/Ryzhuk.Assistant.Core/CodingAgents/Tasks/CodingTaskChecks.cs",
    ];

    private static readonly string[] HarnessFileNames =
        ["global.json", "NuGet.config", ".editorconfig", ".gitattributes"];

    /// <summary>Project, solution and analyzer-configuration files: they decide what is built, with which analyzers and generators.</summary>
    private static readonly string[] HarnessExtensions =
        [".props", ".targets", ".csproj", ".fsproj", ".vbproj", ".proj", ".sln", ".slnx", ".globalconfig"];

    /// <summary>
    /// True when <paramref name="path"/> (a repository-relative path as git prints it) is part of the harness. Comparison ignores the
    /// case (a Windows or macOS checkout folds it, so a case variant is the same file there) and the separator style. An empty or
    /// rooted path, or one with a <c>..</c> segment, is not something git prints: it counts as harness (fail closed).
    /// </summary>
    public static bool IsHarnessPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        var normalized = path.Replace('\\', '/');
        if (normalized.StartsWith('/') || normalized.Contains(':', StringComparison.Ordinal))
        {
            return true;
        }

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Contains("..", StringComparer.Ordinal))
        {
            return true;
        }

        var name = segments[^1];
        var directories = segments[..^1];
        var first = segments[0];

        if (string.Equals(first, ".github", StringComparison.OrdinalIgnoreCase)
            || (string.Equals(first, "tests", StringComparison.OrdinalIgnoreCase) && segments.Length > 1))
        {
            return true;
        }

        if (string.Equals(first, Sources, StringComparison.OrdinalIgnoreCase)
            && directories.Skip(1).Any(d => HarnessDirectories.Contains(d, StringComparer.OrdinalIgnoreCase)))
        {
            return true;
        }

        // Build configuration is honoured from any directory above the project, so it counts at any depth.
        if (name.StartsWith("Directory.Build.", StringComparison.OrdinalIgnoreCase)
            || HarnessExtensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase))
            || HarnessFileNames.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(name, "dotnet-tools.json", StringComparison.OrdinalIgnoreCase)
            && directories.Length > 0
            && string.Equals(directories[^1], ".config", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var joined = string.Join('/', segments);
        return HarnessFiles.Contains(joined, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary><see cref="ExperimentHarnessStates"/> for a list of changed paths (null: they could not be computed).</summary>
    public static string Classify(IReadOnlyList<string>? changedPaths) =>
        changedPaths is null
            ? ExperimentHarnessStates.Unavailable
            : changedPaths.Any(IsHarnessPath) ? ExperimentHarnessStates.Modified : ExperimentHarnessStates.Unchanged;
}

/// <summary>Lists the paths a candidate commit changes against its base.</summary>
public interface IExperimentHarnessDiff
{
    /// <summary>
    /// The repository-relative paths that differ between <paramref name="baseCommit"/> and <paramref name="candidateCommit"/>, read from
    /// the clone at <paramref name="treePath"/>; null when they cannot be computed (never a partial list).
    /// </summary>
    Task<IReadOnlyList<string>?> ChangedPathsAsync(string treePath, string baseCommit, string candidateCommit, CancellationToken ct);
}

/// <summary>
/// <see cref="IExperimentHarnessDiff"/> through the hardened host git of the coding tasks (<see cref="CodingTaskGit"/>: explicit
/// git dir and work tree, no hooks, no config from the clone's tree, no replace refs, no lazy fetch): one raw
/// <c>diff-tree --name-only</c> between the two commits, with a bounded output. It reads objects only; nothing of the candidate is
/// executed. It must run BEFORE any check touches the clone.
/// </summary>
public sealed class GitExperimentHarnessDiff : IExperimentHarnessDiff
{
    /// <summary>A longer output could have been cut by the output cap of the process runner: not trusted as a complete list.</summary>
    internal const int MaxOutputChars = 600_000;

    internal const int MaxPaths = 20_000;

    private readonly CodingTaskGit _git;

    public GitExperimentHarnessDiff(string dataRoot)
        : this(dataRoot, null)
    {
    }

    internal GitExperimentHarnessDiff(string dataRoot, GitProcessRunner? runner) => _git = new CodingTaskGit(dataRoot, runner);

    public async Task<IReadOnlyList<string>?> ChangedPathsAsync(string treePath, string baseCommit, string candidateCommit, CancellationToken ct)
    {
        if (!CodingTaskGit.IsCleanAbsolutePath(treePath)
            || !CodingTaskGit.IsFullHexSha(baseCommit)
            || !CodingTaskGit.IsFullHexSha(candidateCommit))
        {
            return null;
        }

        string workTree;
        string gitDir;
        try
        {
            workTree = Path.GetFullPath(treePath);
            gitDir = Path.Combine(workTree, ".git");
            if (!Directory.Exists(gitDir) || new DirectoryInfo(gitDir).LinkTarget is not null)
            {
                return null;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var result = await _git.RunAsync(
            gitDir, workTree, workTree, null,
            ["diff-tree", "-r", "--name-only", "--no-renames", "-z", baseCommit, candidateCommit, "--"],
            ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (!CodingTaskGit.Succeeded(result) || result.Stdout.Length >= MaxOutputChars)
        {
            return null;
        }

        var paths = result.Stdout.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        return paths.Length > MaxPaths ? null : paths;
    }
}
