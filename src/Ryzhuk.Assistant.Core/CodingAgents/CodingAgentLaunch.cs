using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.CodingAgents;

/// <summary>Executable plus argument list ready for <see cref="ICodingAgentProcessExecutor"/>.</summary>
public sealed record CodingAgentLaunch(string Executable, IReadOnlyList<string> Arguments);

/// <summary>
/// Pure PATH/PATHEXT resolution for coding-agent CLIs. Public (with injectable inputs) so it can
/// be tested deterministically on any OS; production use goes through the internal locator.
/// </summary>
public static class CodingAgentExecutableResolver
{
    /// <summary>
    /// The only Windows extensions ever launched. Extensionless files are POSIX shell shims
    /// (npm installs one next to <c>claude.cmd</c>) that <c>CreateProcess</c> cannot run, and
    /// anything else (.ps1, .vbs, .js, .com ...) is deliberately not supported.
    /// </summary>
    public static readonly IReadOnlyList<string> WindowsExtensionAllowlist = [".exe", ".cmd", ".bat"];

    public static string? Resolve(
        string executableName,
        string? pathVariable,
        string? pathExtVariable,
        bool isWindows,
        Func<string, bool> fileExists)
    {
        if (!IsSimpleName(executableName) || string.IsNullOrWhiteSpace(pathVariable))
            return null;

        var candidates = isWindows
            ? BuildWindowsCandidates(executableName, pathExtVariable)
            : [executableName];

        foreach (var rawDirectory in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // Relative, quoted, UNC/device or ".."-bearing PATH entries depend on the current
            // directory, a remote share or can be steered elsewhere; fail closed by skipping them.
            if (rawDirectory.Contains('"') || HasParentSegment(rawDirectory) ||
                !(isWindows ? IsWindowsDriveRooted(rawDirectory) : Path.IsPathFullyQualified(rawDirectory)))
                continue;

            string fullDirectory;
            try
            {
                fullDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rawDirectory));
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                continue;
            }

            foreach (var candidate in candidates)
            {
                var fullPath = Path.GetFullPath(Path.Combine(fullDirectory, candidate));
                var parent = Path.GetDirectoryName(fullPath);
                if (parent is null || !string.Equals(parent, fullDirectory, isWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                    continue; // path escape: result is not directly inside the PATH directory

                if (fileExists(fullPath))
                    return fullPath;
            }
        }

        return null;
    }

    /// <summary>
    /// Accepts only "X:\..." or "X:/...". <see cref="Path.IsPathFullyQualified(string)"/> would also
    /// accept UNC shares and the \\?\ and \\.\ device prefixes, which can point at remote or
    /// non-file namespaces.
    /// </summary>
    internal static bool IsWindowsDriveRooted(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/');

    private static List<string> BuildWindowsCandidates(string name, string? pathExt)
    {
        var allowlist = WindowsExtensionAllowlist;
        var ordered = (pathExt ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ext => ext.ToLowerInvariant())
            .Where(ext => allowlist.Contains(ext))
            .Distinct()
            .ToList();
        if (ordered.Count == 0)
            ordered = [.. allowlist];
        return ordered.Select(ext => name + ext).ToList();
    }

    private static bool IsSimpleName(string name) =>
        name.Length is > 0 and <= 64 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    internal static bool HasParentSegment(string path) =>
        path.Split('\\', '/').Any(segment => segment == "..");
}

/// <summary>
/// Turns a resolved CLI path plus FIXED probe arguments into a launchable command.
/// <para>
/// Windows <c>.cmd</c>/<c>.bat</c> files (the npm shims) cannot be started by
/// <c>CreateProcess</c> directly, so they are run through
/// <c>%SystemRoot%\System32\cmd.exe /d /s /c &lt;script&gt; &lt;args&gt;</c>. This is the one place a
/// shell is involved, so it is locked down: the script path comes from the allowlisted resolver
/// and must match a positive ASCII allowlist (drive-letter root, no UNC, no spaces), the arguments
/// come only from code constants (never user/request input) and are checked against a cmd
/// metacharacter denylist (including the token separators , ; =), and anything that fails is
/// rejected fail-closed (null). Spaces are rejected because
/// <see cref="System.Diagnostics.ProcessStartInfo.ArgumentList"/> would wrap a spaced path in
/// quotes that <c>cmd /s</c> then mangles; the arguments stay separate list elements and are never
/// joined into a command string by this code.
/// </para>
/// </summary>
public static class CodingAgentLaunchPlanner
{
    /// <summary>cmd metacharacters plus the token separators cmd also honours in a command token.</summary>
    private static readonly char[] CmdMetacharacters = ['&', '|', '<', '>', '^', '%', '"', '\r', '\n', '!', '(', ')', ',', ';', '='];

    /// <summary>Positive ASCII allowlist for a batch script path.</summary>
    private static readonly Regex SafeBatchPath = new(@"^[A-Za-z]:\\[A-Za-z0-9._\-\\~]+\z", RegexOptions.CultureInvariant);

    public static CodingAgentLaunch? Plan(
        string resolvedExecutable,
        IReadOnlyList<string> fixedArguments,
        bool isWindows,
        string systemDirectory)
    {
        if (!isWindows)
            return new CodingAgentLaunch(resolvedExecutable, fixedArguments);

        // Drive-letter roots only: rejects UNC (\\server\share, //host) and \\?\ / \\.\ prefixes.
        if (!CodingAgentExecutableResolver.IsWindowsDriveRooted(resolvedExecutable) ||
            CodingAgentExecutableResolver.HasParentSegment(resolvedExecutable))
            return null;

        var extension = Path.GetExtension(resolvedExecutable).ToLowerInvariant();
        if (extension == ".exe")
            return new CodingAgentLaunch(resolvedExecutable, fixedArguments);

        if (extension is not (".cmd" or ".bat") || !CodingAgentExecutableResolver.IsWindowsDriveRooted(systemDirectory))
            return null; // extensionless shims, .ps1 and everything else are never launched

        if (!SafeBatchPath.IsMatch(resolvedExecutable) || fixedArguments.Any(IsUnsafeForCmd))
            return null;

        var cmd = systemDirectory.TrimEnd('\\', '/') + @"\cmd.exe";
        return new CodingAgentLaunch(cmd, ["/d", "/s", "/c", resolvedExecutable, .. fixedArguments]);
    }

    private static bool IsUnsafeForCmd(string value) =>
        value.Length == 0 ||
        value.IndexOfAny(CmdMetacharacters) >= 0 ||
        value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c));
}
