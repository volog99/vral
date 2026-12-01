using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.CodingAgents;

/// <summary>Outcome of <see cref="RepositoryRootLocator.Resolve"/>: <see cref="Root"/> is non-null only when <see cref="Status"/> is <see cref="SelfInspectionStatus.Ok"/>.</summary>
public sealed record RepositoryRootResult(SelfInspectionStatus Status, string? Root);

/// <summary>
/// Locates the Assistant's own source root: the configured root (<see cref="RepositorySelfInspectionOptions.SourceRootEnvVar"/>),
/// else the first ancestor of the start directory (within <see cref="RepositorySelfInspectionOptions.MaxDiscoveryLevels"/>)
/// that holds <c>AGENTS.md</c> and a solution file. Shared by the self-inspection service and the roadmap reader.
/// </summary>
public static class RepositoryRootLocator
{
    public static RepositoryRootResult Resolve(RepositorySelfInspectionOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.ConfiguredSourceRoot))
        {
            return TryNormalizeAbsoluteLocalDirectory(options.ConfiguredSourceRoot.Trim(), out var configured)
                ? new RepositoryRootResult(SelfInspectionStatus.Ok, configured)
                : new RepositoryRootResult(SelfInspectionStatus.SourceRootInvalid, null);
        }

        if (!TryNormalizeAbsoluteLocalDirectory(options.StartDirectory, out var current))
        {
            return new RepositoryRootResult(SelfInspectionStatus.SourceRootNotFound, null);
        }

        for (var level = 0; level <= options.MaxDiscoveryLevels && current is not null; level++)
        {
            if (IsRepositoryRoot(current))
            {
                return new RepositoryRootResult(SelfInspectionStatus.Ok, current);
            }

            current = Directory.GetParent(current)?.FullName;
        }

        return new RepositoryRootResult(SelfInspectionStatus.SourceRootNotFound, null);
    }

    /// <summary>Absolute, existing, local directory: no relative path, no ".." segment, no UNC or device path (<c>\\server</c>, <c>\\?\</c>, <c>\\.\</c>).</summary>
    private static bool TryNormalizeAbsoluteLocalDirectory(string? value, out string normalized)
    {
        normalized = "";
        try
        {
            if (string.IsNullOrWhiteSpace(value) || value.Contains('\0') || !Path.IsPathFullyQualified(value))
            {
                return false;
            }

            if (value.Split('/', '\\').Contains(".."))
            {
                return false;
            }

            // Validated BEFORE any Exists/attribute call: probing a UNC path would start an outbound SMB connection.
            var full = LocalPathGuard.TryGetLocalFullPath(value);
            if (full is null || !Directory.Exists(full))
            {
                return false;
            }

            // Drop a trailing separator unless the path is a filesystem root ("C:\", "/").
            var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            normalized = trimmed.Length > (Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length ?? 0) ? trimmed : full;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsRepositoryRoot(string directory)
    {
        try
        {
            return File.Exists(Path.Combine(directory, "AGENTS.md"))
                && Directory.EnumerateFiles(directory).Any(f =>
                    f.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
