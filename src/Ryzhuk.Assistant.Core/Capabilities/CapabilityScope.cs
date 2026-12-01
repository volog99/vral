using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Capabilities;

public sealed class CapabilityScope
{
    private readonly string[] _allowedPaths;
    private readonly HashSet<string> _allowedProcesses;
    private readonly string _dataRoot;

    public CapabilityScope(AssistantDataPaths paths)
        : this(paths,
            Environment.GetEnvironmentVariable("RYZHUK_ASSISTANT_ALLOWED_PATHS"),
            Environment.GetEnvironmentVariable("RYZHUK_ASSISTANT_ALLOWED_PROCESSES"))
    {
    }

    /// <summary>Environment-independent constructor (the public one passes the environment values in).</summary>
    internal CapabilityScope(AssistantDataPaths paths, string? allowedPathsConfig, string? allowedProcessesConfig)
    {
        _dataRoot = SecretPathPolicy.ToCanonicalFullPath(paths.RootDirectory);
        _allowedPaths = ResolvePaths(paths, allowedPathsConfig);
        _allowedProcesses = ResolveProcesses(allowedProcessesConfig);
    }

    public IReadOnlyList<string> AllowedPaths => _allowedPaths;
    public IReadOnlyCollection<string> AllowedProcesses => _allowedProcesses;

    public string RequirePath(string rawPath, bool mustExist = false)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            throw new ArgumentException("Path is required.", nameof(rawPath));

        var full = Path.GetFullPath(rawPath);
        if (mustExist && !File.Exists(full) && !Directory.Exists(full))
            throw new FileNotFoundException("Path does not exist.", full);

        if (!_allowedPaths.Any(root => IsWithinRoot(full, root)))
            throw new UnauthorizedAccessException("Path is outside the configured assistant allowlist.");

        RejectReparsePoints(full);
        return full;
    }

    /// <summary>
    /// <see cref="RequirePath"/> for <c>filesystem.read</c>, narrowed (SEC-AUDIT-1016 F8): the path is canonicalised first (full path, 8.3 and case
    /// spellings collapsed), then secret-bearing files of the data root (owner token, key material, databases, credential stores, audit ledger,
    /// alternate data streams) are refused. Any path that cannot be canonicalised is refused. Denial messages never echo the path.
    /// </summary>
    public string RequireReadPath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            throw new ArgumentException("Path is required.", nameof(rawPath));

        string canonical;
        try { canonical = SecretPathPolicy.ToCanonicalFullPath(rawPath); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            throw new UnauthorizedAccessException("Path is not valid for reading.");
        }

        var full = RequirePath(canonical);
        if (SecretPathPolicy.IsSecretBearing(full, _dataRoot))
            throw new UnauthorizedAccessException("Path is reserved for assistant secrets and cannot be read.");

        if (!File.Exists(full) && !Directory.Exists(full))
            throw new FileNotFoundException("Path does not exist.");

        return full;
    }

    public string RequireDirectory(string rawPath)
    {
        var full = RequirePath(rawPath, mustExist: true);
        if (!Directory.Exists(full))
            throw new DirectoryNotFoundException(full);
        return full;
    }

    public string RequireProcess(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("Process name is required.", nameof(fileName));

        // The allowlist holds canonical full paths, so a full path is required and compared with a full path. A bare or relative name
        // would be resolved through PATH or the working directory to a binary that is not the one that was listed.
        string candidate;
        try
        {
            if (!Path.IsPathFullyQualified(fileName))
                throw new UnauthorizedAccessException("A full executable path is required.");
            candidate = SecretPathPolicy.ToCanonicalFullPath(fileName);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            throw new UnauthorizedAccessException("Executable path is not valid.");
        }

        if (!_allowedProcesses.Contains(candidate))
            throw new UnauthorizedAccessException("Process is not in the configured process allowlist.");

        return candidate;
    }

    private static bool IsWithinRoot(string path, string root) => SecretPathPolicy.IsWithin(path, root);

    private static string[] ResolvePaths(AssistantDataPaths paths, string? configured)
    {
        // Canonical (long-name, as-stored case) like the requested paths, so a root given in 8.3 form still matches.
        if (string.IsNullOrWhiteSpace(configured))
            return [SecretPathPolicy.ToCanonicalFullPath(paths.RootDirectory)];

        return configured.Split([';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathFullyQualified)
            .Select(CanonicalOrNull)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    // A configured root that cannot be canonicalised is dropped (fail closed: nothing is allowed under it).
    private static string? CanonicalOrNull(string path)
    {
        try { return SecretPathPolicy.ToCanonicalFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static HashSet<string> ResolveProcesses(string? configured)
    {
        return new HashSet<string>(
            (configured ?? string.Empty)
                .Split([';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(Path.IsPathFullyQualified)
                .Select(SecretPathPolicy.ToCanonicalFullPath)
                .Where(File.Exists),
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    private static void RejectReparsePoints(string fullPath)
    {
        var current = new DirectoryInfo(Path.GetDirectoryName(fullPath) ?? fullPath);
        while (current is not null)
        {
            if (current.Exists && current.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new UnauthorizedAccessException($"Reparse-point path is not allowed: {current.FullName}");
            current = current.Parent;
        }

        if (File.Exists(fullPath))
        {
            var file = new FileInfo(fullPath);
            if (file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new UnauthorizedAccessException($"Reparse-point file is not allowed: {fullPath}");
        }
    }
}
