using System.Text;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// The repository a coding task works on, as the host sees it right now. <see cref="GitDir"/> is the directory that holds
/// <c>HEAD</c>, <c>refs/</c> and <c>hooks/</c> (the common directory for a linked worktree) and is what the tripwire fingerprints.
/// </summary>
public sealed record SourceRepositoryResolution(string? ErrorCode, string RepositoryId, string SourcePath, string GitDir, string MainSha)
{
    public bool Ok => ErrorCode is null;

    public static SourceRepositoryResolution Fail(string errorCode) => new(errorCode, "", "", "", "");
}

/// <summary>Resolves the one repository coding tasks may target. Never starts a process.</summary>
public interface ICodingTaskSourceRepositoryResolver
{
    SourceRepositoryResolution Resolve();
}

/// <summary>
/// v1 scope (TASK-003c): coding tasks only ever target the assistant's OWN repository. The root comes from
/// <see cref="RepositoryRootLocator"/> and must equal the source path of an allowlisted repository; the commit the owner
/// approves is the current tip of <c>main</c>, read straight from the git files (loose ref, else <c>packed-refs</c>) so that
/// no git process is spawned for a hash provider and nothing in the source repository is ever locked or written.
/// </summary>
public sealed class SelfRepositoryResolver : ICodingTaskSourceRepositoryResolver
{
    private const int Sha1HexLength = 40;
    private const int MaxRefFileBytes = 64 * 1024;

    private readonly RepositorySelfInspectionOptions _options;
    private readonly CommandAllowlistProvider _allowlist;

    public SelfRepositoryResolver(RepositorySelfInspectionOptions options, CommandAllowlistProvider allowlist)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(allowlist);
        _options = options;
        _allowlist = allowlist;
    }

    public SourceRepositoryResolution Resolve()
    {
        try
        {
            return ResolveCore();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return SourceRepositoryResolution.Fail(CodingTaskErrors.SourceRepositoryInvalid);
        }
    }

    private SourceRepositoryResolution ResolveCore()
    {
        var located = RepositoryRootLocator.Resolve(_options);
        if (located.Status != SelfInspectionStatus.Ok || located.Root is not { } root)
        {
            return SourceRepositoryResolution.Fail(CodingTaskErrors.SourceRepositoryInvalid);
        }

        var repository = _allowlist.Repositories.FirstOrDefault(r => SamePath(r.SourcePath, root));
        if (repository is null)
        {
            return SourceRepositoryResolution.Fail(CodingTaskErrors.RepositoryNotSelf);
        }

        var gitDir = ResolveGitDir(root);
        if (gitDir is null || !File.Exists(Path.Combine(gitDir, "HEAD")))
        {
            return SourceRepositoryResolution.Fail(CodingTaskErrors.SourceRepositoryInvalid);
        }

        var mainSha = ReadMainSha(gitDir);
        return mainSha is null
            ? SourceRepositoryResolution.Fail(CodingTaskErrors.SourceRepositoryInvalid)
            : new SourceRepositoryResolution(null, repository.RepositoryId, root, gitDir, mainSha);
    }

    /// <summary>
    /// <c>.git</c> as a directory, or a <c>gitdir:</c> file pointing at a linked worktree's directory, in which case the
    /// <c>commondir</c> is followed so the shared refs/hooks/config are what gets fingerprinted. Links are never followed.
    /// </summary>
    private static string? ResolveGitDir(string root)
    {
        var dotGit = Path.Combine(root, ".git");
        if (LocalPathGuard.IsReparsePoint(dotGit))
        {
            return null;
        }

        if (Directory.Exists(dotGit))
        {
            return dotGit;
        }

        if (!File.Exists(dotGit))
        {
            return null;
        }

        var pointer = ReadSmallText(dotGit)?.Split('\n', 2)[0].Trim();
        const string prefix = "gitdir:";
        if (pointer is null || !pointer.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var worktreeDir = ResolveLocalDirectory(pointer[prefix.Length..].Trim(), root);
        if (worktreeDir is null)
        {
            return null;
        }

        var commonPointer = ReadSmallText(Path.Combine(worktreeDir, "commondir"))?.Split('\n', 2)[0].Trim();
        return string.IsNullOrEmpty(commonPointer) ? worktreeDir : ResolveLocalDirectory(commonPointer, worktreeDir);
    }

    private static string? ResolveLocalDirectory(string pointer, string baseDirectory)
    {
        if (pointer.Length == 0 || pointer.Contains('\0'))
        {
            return null;
        }

        var candidate = Path.IsPathRooted(pointer) ? pointer : Path.Combine(baseDirectory, pointer);
        var full = LocalPathGuard.TryGetLocalFullPath(candidate);
        return full is not null && Directory.Exists(full) && !LocalPathGuard.IsReparsePoint(full) ? full : null;
    }

    private static string? ReadMainSha(string gitDir)
    {
        var loose = Path.Combine(gitDir, "refs", "heads", "main");
        if (File.Exists(loose))
        {
            if (LocalPathGuard.IsReparsePoint(loose))
            {
                return null;
            }

            return AsSha(ReadSmallText(loose));
        }

        var packed = ReadSmallText(Path.Combine(gitDir, "packed-refs"));
        if (packed is null)
        {
            return null;
        }

        foreach (var line in packed.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] is '#' or '^')
            {
                continue;
            }

            var space = trimmed.IndexOf(' ');
            if (space > 0 && string.Equals(trimmed[(space + 1)..].Trim(), "refs/heads/main", StringComparison.Ordinal))
            {
                return AsSha(trimmed[..space]);
            }
        }

        return null;
    }

    private static string? AsSha(string? text)
    {
        var sha = text?.Split('\n', 2)[0].Trim();
        return sha is { Length: Sha1HexLength } && sha.All(static c => c is >= '0' and <= '9' or >= 'a' and <= 'f') ? sha : null;
    }

    private static string? ReadSmallText(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > MaxRefFileBytes || LocalPathGuard.IsReparsePoint(path))
        {
            return null;
        }

        return File.ReadAllText(path, Encoding.UTF8);
    }

    private static bool SamePath(string? configured, string root)
    {
        var full = LocalPathGuard.TryGetLocalFullPath(configured);
        if (full is null)
        {
            return false;
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(
            Path.TrimEndingDirectorySeparator(full),
            Path.TrimEndingDirectorySeparator(root),
            comparison);
    }
}
