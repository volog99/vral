using System.Text;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Broker;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>Stable ids of <see cref="SensitivePathClassifier"/> flags.</summary>
internal static class SensitiveFlagIds
{
    public const string ClaudeConfig = "claude_config";
    public const string AgentInstructions = "agent_instructions";
    public const string Gitattributes = "gitattributes";

    /// <summary>The patch touches a <c>.gitignore</c>: it can hide new files from the patch itself.</summary>
    public const string Gitignore = "gitignore";

    /// <summary>New files exist in the clone that git ignores, so they are NOT in the patch (the owner must know).</summary>
    public const string IgnoredFiles = "ignored_files";
    public const string BuildProps = "build_props";
    public const string MsbuildTarget = "msbuild_target";
    public const string Scripts = "scripts";
    public const string SecurityCore = "security_core";
    public const string Binary = "binary";
    public const string SecretPattern = "secret_pattern";

    /// <summary>Fixed output order, so a flag list is deterministic.</summary>
    public static readonly IReadOnlyList<string> All =
    [
        ClaudeConfig, AgentInstructions, Gitattributes, Gitignore, IgnoredFiles, BuildProps, MsbuildTarget, Scripts, SecurityCore, Binary, SecretPattern,
    ];
}

/// <summary>
/// Marks (never blocks) the parts of a patch the owner should read with extra care before promoting it
/// (TASK-003c spec §3.6 step 6, I7, §8 #18): agent/Claude configuration, build and script files, the assistant's own
/// security-critical directories, binary hunks and anything the <see cref="SecretRedactor"/> would redact.
/// Every path segment is normalised the way NTFS/HFS+ resolve names before it is compared (stream suffix cut, trailing dots
/// and spaces trimmed, ignorable Unicode dropped, lower case), and an 8.3 alias (<c>CLAUDE~1.MD</c>) is flagged when its
/// prefix could belong to a sensitive name: a patch applied on a case-folding Windows file system must not sidestep a rule.
/// </summary>
internal static partial class SensitivePathClassifier
{
    private static readonly string[] SecurityCoreDirectories = ["approvals", "broker", "codingagents", "safety"];

    private static readonly string[] MsbuildFileExtensions =
        [".csproj", ".vbproj", ".fsproj", ".vcxproj", ".proj", ".targets", ".props", ".sln", ".slnx"];

    /// <summary>Config files that steer MSBuild/NuGet/dotnet tool restore; they are also searched for executable MSBuild elements.</summary>
    private static readonly string[] MsbuildFileNames = ["nuget.config", "global.json", "dotnet-tools.json"];

    /// <summary>Build inputs read by MSBuild/NuGet before any project code: a change redirects what a build executes or downloads.</summary>
    private static readonly string[] BuildPropsFileNames = ["directory.packages.props", "nuget.config", "global.json", "dotnet-tools.json"];

    private static readonly string[] ScriptFileExtensions = [".ps1", ".sh", ".cmd", ".bat", ".mk"];

    private static readonly string[] ScriptFileNames = ["package.json", "makefile", "gnumakefile"];

    /// <summary>The 8.3 alias shape: up to 6 characters, '~', digits, optional extension of up to 3 characters.</summary>
    [GeneratedRegex(@"^(.{1,6})~\d+(\..{0,3})?$", RegexOptions.CultureInvariant | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ShortNameShape();

    /// <summary>True when a path segment has the 8.3 alias shape (<c>PROGRA~1</c>): it names a file under a different spelling.</summary>
    internal static bool HasShortNameShape(string segment) => ShortNameShape().IsMatch(segment);

    /// <summary>MSBuild elements and task factories that run code during a build or pull in other build files.</summary>
    [GeneratedRegex(@"<(Target|Exec|UsingTask|PreBuildEvent|PostBuildEvent)\b|<Import\s|CodeTaskFactory", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex MsbuildExecutable();

    /// <summary>Names of build output folders: entries below them that git ignores are expected and not worth a flag.</summary>
    private static readonly string[] BuildOutputDirectories = ["bin", "obj"];

    /// <summary>Same as <see cref="Classify(IReadOnlyList{string}, string, SecretRedactor)"/> with the published secret patterns.</summary>
    public static IReadOnlyList<string> Classify(IReadOnlyList<string> files, string patchText) =>
        Classify(files, patchText, CodingTaskRedactor.Default);

    /// <summary>With the ignored-but-untracked paths git reported (see <see cref="PatchResult.IgnoredUntracked"/>).</summary>
    public static IReadOnlyList<string> Classify(IReadOnlyList<string> files, string patchText, IReadOnlyList<string> ignoredUntracked) =>
        Classify(files, patchText, ignoredUntracked, CodingTaskRedactor.Default);

    /// <summary>
    /// Also takes what <see cref="PatchResult"/> says about the part of the ignored list that was cut: <c>ignoredNotable</c>
    /// (a non-build-output entry existed before the cap) and <c>ignoredTruncated</c> (entries were lost, so nothing can be
    /// ruled out). Either one raises <c>ignored_files</c> on its own.
    /// </summary>
    public static IReadOnlyList<string> Classify(IReadOnlyList<string> files, string patchText, IReadOnlyList<string> ignoredUntracked, bool ignoredNotable, bool ignoredTruncated) =>
        Classify(files, patchText, ignoredUntracked, ignoredNotable, ignoredTruncated, CodingTaskRedactor.Default);

    public static IReadOnlyList<string> Classify(IReadOnlyList<string> files, string patchText, SecretRedactor redactor) =>
        Classify(files, patchText, [], redactor);

    public static IReadOnlyList<string> Classify(IReadOnlyList<string> files, string patchText, IReadOnlyList<string> ignoredUntracked, SecretRedactor redactor) =>
        Classify(files, patchText, ignoredUntracked, ignoredNotable: false, ignoredTruncated: false, redactor);

    public static IReadOnlyList<string> Classify(
        IReadOnlyList<string> files, string patchText, IReadOnlyList<string> ignoredUntracked, bool ignoredNotable, bool ignoredTruncated, SecretRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(ignoredUntracked);
        ArgumentNullException.ThrowIfNull(patchText);
        ArgumentNullException.ThrowIfNull(redactor);

        var flags = new HashSet<string>(StringComparer.Ordinal);
        var patch = ParsePatch(patchText);

        foreach (var file in files)
        {
            ClassifyPath(file, patch, flags);
        }

        if (ignoredNotable || ignoredTruncated || HasNotableIgnoredFile(ignoredUntracked))
        {
            flags.Add(SensitiveFlagIds.IgnoredFiles);
        }

        if (patch.HasBinary)
        {
            flags.Add(SensitiveFlagIds.Binary);
        }

        if (ContainsSecret(patch.AllAddedText, redactor))
        {
            flags.Add(SensitiveFlagIds.SecretPattern);
        }

        return SensitiveFlagIds.All.Where(flags.Contains).ToArray();
    }

    private static void ClassifyPath(string file, ParsedPatch patch, HashSet<string> flags)
    {
        var path = file.Replace('\\', '/').Trim('/');
        var segments = NormalizedSegments(path);
        if (segments.Length == 0)
        {
            return;
        }

        var name = segments[^1];
        var directories = segments[..^1];

        if (directories.Any(d => IsName(d, ".claude")))
        {
            flags.Add(SensitiveFlagIds.ClaudeConfig);
        }

        if (IsName(name, "claude.md") || IsName(name, "claude.local.md") || IsName(name, "agents.md"))
        {
            flags.Add(SensitiveFlagIds.AgentInstructions);
        }

        if (IsName(name, ".gitattributes"))
        {
            flags.Add(SensitiveFlagIds.Gitattributes);
        }

        if (IsName(name, ".gitignore"))
        {
            flags.Add(SensitiveFlagIds.Gitignore);
        }

        if (name.StartsWith("directory.build.", StringComparison.Ordinal)
            || IsShortNameOf(name, "directory.build.")
            || BuildPropsFileNames.Any(known => IsName(name, known)))
        {
            flags.Add(SensitiveFlagIds.BuildProps);
        }

        // A file that cannot be told apart from an MSBuild input (8.3 alias) is searched too: erring toward flagging.
        var isMsbuildInput = MsbuildFileExtensions.Any(ext => name.EndsWith(ext, StringComparison.Ordinal))
            || MsbuildFileNames.Any(known => IsName(name, known))
            || ShortNameShape().IsMatch(name);
        if (isMsbuildInput && ContainsMsbuildExecutable(patch.AddedTextFor(path)))
        {
            flags.Add(SensitiveFlagIds.MsbuildTarget);
        }

        // scripts/** at the repository root, plus the CI and git-hook folders that run code without anyone invoking it,
        // plus script and make files at any depth (they run when a developer or CI invokes them).
        if ((directories.Length > 0
             && (IsName(directories[0], "scripts")
                 || IsName(directories[0], ".githooks")
                 || IsName(directories[0], ".husky")
                 || (IsName(directories[0], ".github") && directories.Length > 1 && IsName(directories[1], "workflows"))))
            || ScriptFileExtensions.Any(ext => name.EndsWith(ext, StringComparison.Ordinal))
            || ScriptFileNames.Any(known => IsName(name, known)))
        {
            flags.Add(SensitiveFlagIds.Scripts);
        }

        // src/**/Approvals|Broker|CodingAgents|Safety/ : at any depth below src/.
        if (directories.Length > 1
            && directories[0] == "src"
            && directories.Skip(1).Any(d => SecurityCoreDirectories.Any(known => IsName(d, known))))
        {
            flags.Add(SensitiveFlagIds.SecurityCore);
        }
    }

    /// <summary>
    /// True when git left new files out of the patch that are not just build output. Entries come from
    /// <c>git ls-files --others --ignored</c> (<c>/</c> separated, directories end with <c>/</c>); anything below a
    /// <c>bin</c> or <c>obj</c> directory is expected and not counted. Owner-visible evidence beats precision.
    /// </summary>
    internal static bool HasNotableIgnoredFile(IEnumerable<string> ignoredUntracked) =>
        ignoredUntracked.Any(entry => !NormalizedSegments(entry.Replace('\\', '/')).Any(s => BuildOutputDirectories.Contains(s, StringComparer.Ordinal)));

    private static string[] NormalizedSegments(string path) =>
        path.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(CloneTreeScanner.NormalizeName)
            .Where(segment => segment.Length > 0)
            .ToArray();

    /// <summary>The (already normalised) segment is <paramref name="name"/> or an 8.3 alias that could stand for it.</summary>
    private static bool IsName(string segment, string name) =>
        string.Equals(segment, name, StringComparison.Ordinal) || IsShortNameOf(segment, name);

    private static bool IsShortNameOf(string segment, string name)
    {
        Match match;
        try
        {
            match = ShortNameShape().Match(segment);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }

        if (!match.Success)
        {
            return false;
        }

        // The alias of ".claude" is "CLAUDE~1": leading dots are not part of an 8.3 base name.
        var prefix = match.Groups[1].Value.TrimStart('.');
        return prefix.Length > 0 && name.TrimStart('.').StartsWith(prefix, StringComparison.Ordinal);
    }

    private static bool ContainsMsbuildExecutable(string text)
    {
        try
        {
            return MsbuildExecutable().IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    /// <summary>
    /// Only added lines are scanned: a secret that the patch REMOVES is not new exposure. A redaction timeout
    /// (<see cref="RedactionResult.Complete"/> false) is flagged too: an unreadable block is never reported as clean.
    /// </summary>
    private static bool ContainsSecret(string addedText, SecretRedactor redactor)
    {
        if (addedText.Length == 0)
        {
            return false;
        }

        var redacted = redactor.RedactChunked(addedText);
        return !redacted.Complete || !string.Equals(redacted.Text, addedText, StringComparison.Ordinal);
    }

    private static ParsedPatch ParsePatch(string patchText)
    {
        var perFile = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
        var all = new StringBuilder();
        var hasBinary = false;
        StringBuilder? current = null;
        var inHunk = false;

        foreach (var rawLine in patchText.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                current = null;
                inHunk = false;
                var path = HeaderPath(line);
                if (path is not null)
                {
                    current = perFile.TryGetValue(path, out var existing) ? existing : (perFile[path] = new StringBuilder());
                }

                continue;
            }

            if (!inHunk && (line.StartsWith("GIT binary patch", StringComparison.Ordinal) || line.StartsWith("Binary files ", StringComparison.Ordinal)))
            {
                hasBinary = true;
                continue;
            }

            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                inHunk = true;
                continue;
            }

            // Inside a hunk every '+' line is content (even "+++ x"); before the first hunk "+++ b/path" is the file header.
            if (line.Length > 0 && line[0] == '+' && (inHunk || !line.StartsWith("+++ ", StringComparison.Ordinal)))
            {
                var added = line.AsSpan(1);
                current?.Append(added).Append('\n');
                all.Append(added).Append('\n');
            }
        }

        return new ParsedPatch(perFile, all.ToString(), hasBinary);
    }

    /// <summary>
    /// The destination path of a <c>diff --git a/x b/x</c> header (renames are disabled, so both sides agree). A quoted or
    /// otherwise unparseable header yields null; the caller then falls back to the whole patch for that file.
    /// </summary>
    private static string? HeaderPath(string header)
    {
        const string prefix = "diff --git a/";
        if (!header.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var rest = header[prefix.Length..];
        var separator = rest.IndexOf(" b/", StringComparison.Ordinal);
        if (separator < 0)
        {
            return null;
        }

        var left = rest[..separator];
        var right = rest[(separator + 3)..];
        return string.Equals(left, right, StringComparison.Ordinal) ? right : null;
    }

    private sealed class ParsedPatch(Dictionary<string, StringBuilder> perFile, string allAddedText, bool hasBinary)
    {
        public string AllAddedText { get; } = allAddedText;

        public bool HasBinary { get; } = hasBinary;

        /// <summary>Added text of the file's own section, or of the whole patch when the section cannot be attributed (fail closed).</summary>
        public string AddedTextFor(string path) =>
            perFile.TryGetValue(path, out var section) ? section.ToString() : AllAddedText;
    }
}
