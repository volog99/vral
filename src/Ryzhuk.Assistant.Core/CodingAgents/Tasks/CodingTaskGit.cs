using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Broker;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>Runs one <c>git</c> command (arguments already hardened by <see cref="CodingTaskGit"/>); replaceable in tests only.</summary>
internal delegate Task<SafeProcessResult> GitProcessRunner(
    IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment, CancellationToken ct);

/// <summary>
/// The one place where the coding-task plumbing (TASK-011a branch commit, TASK-011b merge) launches <c>git</c> on the host. Every
/// call goes through <see cref="GitHardening"/> plus an explicit <c>--git-dir</c>/<c>--work-tree</c> (an assistant-owned
/// directory, so git never discovers a repository by walking up from the working directory), no credential helper, no GPG
/// signing, a fixed identity, <c>GIT_TERMINAL_PROMPT=0</c>, no system or global config, no replace refs and no lazy fetch from a
/// promisor remote. No network command exists here.
/// </summary>
internal sealed partial class CodingTaskGit
{
    internal const string AuthorName = "Ryzhuk Assistant";
    internal const string AuthorEmail = "assistant@ryzhuk.local";
    internal static readonly string ZeroSha = new('0', 40);

    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(2);

    private readonly string _dataRoot;
    private readonly GitProcessRunner _run;

    public CodingTaskGit(string dataRoot, GitProcessRunner? runner = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        _dataRoot = dataRoot;
        _run = runner ?? DefaultRunner;
    }

    /// <summary>
    /// One hardened git command: explicit <c>--git-dir</c> and <c>--work-tree</c>, then <see cref="GitHardening.HardenArgs"/>. The
    /// identity is fixed in both config and environment (the shared hardening environment carries another address).
    /// <paramref name="extraEnvironment"/> adds variables for this one call (e.g. the attribute source of a merge).
    /// </summary>
    public Task<SafeProcessResult> RunAsync(
        string gitDir, string workTree, string workingDirectory, string? indexFile, IReadOnlyList<string> args, CancellationToken ct,
        IReadOnlyDictionary<string, string>? extraEnvironment = null)
    {
        List<string> full =
        [
            "--git-dir=" + gitDir,
            "--work-tree=" + workTree,
            "-c", "commit.gpgsign=false",
            "-c", "tag.gpgsign=false",
            "-c", "credential.helper=",
            "-c", "core.autocrlf=false",
            "-c", "core.safecrlf=false",
            // A configured renormalization would run the clean filter of the merged side while merging.
            "-c", "merge.renormalize=false",
            // 'merge.default' names a merge driver for files without a 'merge' attribute; pin it to the built-in text merge.
            "-c", "merge.default=text",
            "-c", "user.name=" + AuthorName,
            "-c", "user.email=" + AuthorEmail,
            .. GitHardening.HardenArgs(_dataRoot, args),
        ];

        var environment = new Dictionary<string, string>(GitHardening.ExtraEnvironment(_dataRoot), StringComparer.Ordinal)
        {
            ["GIT_AUTHOR_NAME"] = AuthorName,
            ["GIT_AUTHOR_EMAIL"] = AuthorEmail,
            ["GIT_COMMITTER_NAME"] = AuthorName,
            ["GIT_COMMITTER_EMAIL"] = AuthorEmail,
            // A 'refs/replace/*' ref could substitute the base commit or its tree.
            ["GIT_NO_REPLACE_OBJECTS"] = "1",
            ["GIT_OPTIONAL_LOCKS"] = "0",
            // A partial-clone source must never make a plumbing command fetch a missing object from a promisor remote.
            ["GIT_NO_LAZY_FETCH"] = "1",
        };
        if (indexFile is not null)
        {
            environment["GIT_INDEX_FILE"] = indexFile;
        }

        if (extraEnvironment is not null)
        {
            foreach (var pair in extraEnvironment)
            {
                environment[pair.Key] = pair.Value;
            }
        }

        return _run(full, workingDirectory, environment, ct);
    }

    private static Task<SafeProcessResult> DefaultRunner(
        IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment, CancellationToken ct) =>
        SafeProcessRunner.RunAsync("git", arguments, workingDirectory, GitTimeout, ct, environment);

    public static bool Ran(SafeProcessResult result) => result.Started && result.ExitCode is not null && result.Error is null;

    public static bool Succeeded(SafeProcessResult result) => Ran(result) && result.ExitCode == 0;

    /// <summary>
    /// The git directory comes from the resolver, but is checked again before it reaches a command line: a plain fully-qualified
    /// path (no UNC or device prefix, no alternate data stream, no control character, nothing git could read as an option).
    /// <see cref="PathScope.IsDangerousRawPath"/> is not used because it rejects every <c>.git</c> segment, which is what this is.
    /// </summary>
    public static bool IsCleanAbsolutePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path[0] == '-' || path.Any(static c => char.IsControl(c)))
        {
            return false;
        }

        var normalized = path.Replace('/', '\\');
        return !normalized.StartsWith(@"\\", StringComparison.Ordinal)
            && !normalized.StartsWith(@"\??\", StringComparison.Ordinal)
            && (!OperatingSystem.IsWindows() || path.IndexOf(':', 2) < 0);
    }

    public static bool IsFullHexSha(string? value) => value is not null && FullHexSha().IsMatch(value);

    [GeneratedRegex(@"^[0-9a-f]{40}\z", RegexOptions.CultureInvariant)]
    private static partial Regex FullHexSha();
}
