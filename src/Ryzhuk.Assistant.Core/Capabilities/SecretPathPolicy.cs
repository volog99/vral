using System.Runtime.InteropServices;
using System.Text;

namespace Ryzhuk.Assistant.Core.Capabilities;

/// <summary>
/// SEC-AUDIT-1016 F8: the files under the assistant data root that hold secrets or tamper-evidence keys and must never be
/// readable through <c>filesystem.read</c>. The data root is flat and mixes stores with ordinary text files, so this is a deny-list
/// applied to the canonical path (fail closed on anything it cannot canonicalise). The full-path/long-name canonicalisation
/// (8.3 names, case as stored) lives here too so that <see cref="CapabilityScope"/> compares like with like.
/// </summary>
internal static class SecretPathPolicy
{
    private static readonly HashSet<string> DeniedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "owner.token", "audit.key", "peer_identity.json", "infrastructure-credentials.json",
    };

    private static readonly HashSet<string> DeniedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".db", ".db-wal", ".db-shm", ".db-journal", ".sqlite", ".sqlite3", ".sqlite-wal", ".sqlite-shm",
        ".key", ".token", ".pem", ".pfx", ".p12", ".dpapi",
    };

    private static readonly string[] DeniedNameFragments = ["credential", "secret", "password", "passwd"];

    /// <summary>Directories directly under the data root that are denied as a whole (the audit ledger).</summary>
    private static readonly HashSet<string> DeniedRootDirectories = new(StringComparer.OrdinalIgnoreCase) { "audit" };

    private static readonly char[] Separators = ['\\', '/'];

    /// <summary>Both arguments must already be canonical full paths (<see cref="ToCanonicalFullPath"/>).</summary>
    public static bool IsSecretBearing(string canonicalPath, string canonicalDataRoot)
    {
        var root = Path.GetPathRoot(canonicalPath) ?? string.Empty;
        var rest = canonicalPath[root.Length..];

        // Alternate data streams (file:stream, file::$DATA) and any other colon below the drive root.
        if (rest.Contains(':'))
            return true;

        var segments = rest.Split(Separators, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.TrimEnd('.', ' ')) // Windows ignores trailing dots and spaces
            .ToArray();
        if (segments.Any(s => s.Length == 0))
            return true;
        if (segments.Length == 0)
            return false;

        string[] checkedSegments;
        if (IsWithin(canonicalPath, canonicalDataRoot))
        {
            var rootSegments = canonicalDataRoot[(Path.GetPathRoot(canonicalDataRoot) ?? string.Empty).Length..]
                .Split(Separators, StringSplitOptions.RemoveEmptyEntries).Length;
            checkedSegments = segments.Skip(rootSegments).ToArray();
            if (checkedSegments.Length > 0 && DeniedRootDirectories.Contains(checkedSegments[0]))
                return true;
        }
        else
        {
            // Another configured allowed root: the secret file names are denied wherever they appear, but its folder names are the owner's business.
            checkedSegments = [segments[^1]];
        }

        return checkedSegments.Any(IsSecretName);
    }

    // A name that merely starts with a denied name is denied too: atomic writers leave "<name>.<guid>.tmp" siblings with the same content.
    private static bool IsSecretName(string name) =>
        DeniedNames.Any(denied => name.StartsWith(denied, StringComparison.OrdinalIgnoreCase))
        || DeniedExtensions.Contains(Path.GetExtension(name))
        || DeniedNameFragments.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase));

    /// <summary>Full path with the long name and the case as stored (Windows), so that 8.3 and case spellings collapse to one form.</summary>
    /// <exception cref="UnauthorizedAccessException">An existing path could not be resolved to its long name (fail closed).</exception>
    public static string ToCanonicalFullPath(string path)
    {
        var full = Path.GetFullPath(path);
        if (!OperatingSystem.IsWindows())
            return full;

        // GetLongPathName only knows existing paths: resolve the longest existing prefix and re-append the rest.
        var existing = full;
        var tail = new Stack<string>();
        while (!File.Exists(existing) && !Directory.Exists(existing))
        {
            var parent = Path.GetDirectoryName(existing);
            if (parent is null)
                return full;
            tail.Push(Path.GetFileName(existing));
            existing = parent;
        }

        var resolved = GetLongName(existing);
        while (tail.Count > 0)
            resolved = Path.Combine(resolved, tail.Pop());
        return resolved;
    }

    public static bool IsWithin(string path, string root)
    {
        var p = Path.TrimEndingDirectorySeparator(path);
        var r = Path.TrimEndingDirectorySeparator(root);
        return p.Equals(r, StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(r + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetLongName(string existingPath)
    {
        var needed = GetLongPathName(existingPath, null, 0);
        if (needed == 0)
            throw new UnauthorizedAccessException("The path could not be resolved.");

        var buffer = new StringBuilder((int)needed);
        var written = GetLongPathName(existingPath, buffer, needed);
        if (written == 0 || written >= needed)
            throw new UnauthorizedAccessException("The path could not be resolved.");
        return buffer.ToString();
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetLongPathNameW", SetLastError = true)]
    private static extern uint GetLongPathName(string shortPath, StringBuilder? longPath, uint bufferLength);
}
