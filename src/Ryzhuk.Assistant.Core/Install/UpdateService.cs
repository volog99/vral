using System.Security.Cryptography;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Install;

public sealed record UpdateStageResult(bool Staged, string Reason, string? Version = null, string? StagedPath = null);

/// <summary>
/// Owner-only: copies the newest package newer than the running version from the update source into a per-user staging folder,
/// verifying it against the owner's hash list (when configured) on the COPY that will be applied. Applying the staged package
/// (Velopack) is the Windows adapter's job and is not done here. Audit carries ids only (action, version, package name), never paths or content.
/// </summary>
public sealed class UpdateService
{
    public const long MaxPackageBytes = 2L * 1024 * 1024 * 1024;

    private readonly IUpdateSource _source;
    private readonly UpdateHashList _hashes;
    private readonly AuditLedger _audit;
    private readonly string _stagingFolder;
    private readonly string _perUserRoot;
    private readonly bool _auto;
    private readonly string _actor;

    /// <param name="perUserRoot">Required (production: the per-user data root); staging outside it is refused.</param>
    /// <param name="auto">The owner's <c>update.auto</c> setting; false refuses every stage.</param>
    public UpdateService(IUpdateSource source, UpdateHashList hashes, AuditLedger audit, string stagingFolder, string perUserRoot, bool auto, string actor = "owner")
    {
        _perUserRoot = perUserRoot;
        _auto = auto;
        _actor = actor;
        _source = source;
        _hashes = hashes;
        _audit = audit;
        _stagingFolder = stagingFolder;
    }

    public UpdateStageResult Stage(string currentVersion)
    {
        if (!_auto)
        {
            return Done(false, "update-auto-disabled", null);
        }

        if (!InstallLocation.IsPerUser(_stagingFolder, _perUserRoot))
        {
            return Done(false, "staging-not-per-user", null);
        }

        if (!_hashes.IsConfigured)
        {
            return Done(false, "hash-list-not-configured", null);
        }

        if (!AppVersion.TryParse(currentVersion, out var current))
        {
            return Done(false, "bad-current-version", null);
        }

        UpdatePackage? best;
        try
        {
            best = _source.List().Where(p => p.Version > current).OrderByDescending(p => p.Version).FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Done(false, "source-error", null);
        }

        if (best is null)
        {
            return Done(false, "up-to-date", null);
        }

        // The name comes from an IUpdateSource (any implementation): same strict shape as the local source, and it must agree with the version.
        if (!PackageName.TryParse(best.FileName, out var nameVersion) || nameVersion != best.Version)
        {
            return Done(false, "bad-package-name", null);
        }

        if (!_hashes.TryGetExpected(best.FileName, out _))
        {
            return Done(false, "unknown-hash", best);
        }

        string tmp = Path.Combine(_stagingFolder, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            Directory.CreateDirectory(_stagingFolder);
            string actual = CopyAndHash(best.FullPath, tmp);
            if (!_hashes.TryGetExpected(best.FileName, out var expected) || !HashEquals(expected, actual))
            {
                return Done(false, "hash-mismatch", best);
            }

            string final = Path.GetFullPath(Path.Combine(_stagingFolder, best.FileName));
            if (!string.Equals(Path.GetDirectoryName(final), Path.TrimEndingDirectorySeparator(Path.GetFullPath(_stagingFolder)), PathComparison))
            {
                return Done(false, "bad-package-name", null);
            }

            // Audit BEFORE the side effect: if the ledger cannot record it, the exception propagates and nothing is staged (tmp is removed below).
            _audit.Write(_actor, "install.update.stage", "allowed", "staged", detail: $"version={best.Version} package={best.FileName}");
            File.Move(tmp, final, overwrite: true);
            return new UpdateStageResult(true, "staged", best.Version.ToString(), final);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return Done(false, "copy-error", best);
        }
        finally
        {
            try
            {
                if (File.Exists(tmp))
                {
                    File.Delete(tmp);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Leftover temp file is harmless (dot-prefixed, never applied); the result and its audit record must survive.
            }
        }
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static bool HashEquals(string expected, string actual) =>
        CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(expected), System.Text.Encoding.ASCII.GetBytes(actual));

    /// <summary>
    /// Re-hashes a staged package right before it is applied (closes the same-user swap window after <see cref="Stage"/>).
    /// False (and an audit record) for anything not directly inside the staging folder, a link, a bad name or a hash that differs.
    /// </summary>
    public bool VerifyStaged(string stagedPath)
    {
        string reason = "ok";
        try
        {
            var full = Path.GetFullPath(stagedPath);
            var name = Path.GetFileName(full);
            if (!_hashes.IsConfigured)
            {
                reason = "hash-list-not-configured";
            }
            else if (!InstallLocation.IsPerUser(_stagingFolder, _perUserRoot)
                || !string.Equals(Path.GetDirectoryName(full), Path.TrimEndingDirectorySeparator(Path.GetFullPath(_stagingFolder)), PathComparison)
                || !PackageName.TryParse(name, out _)
                || !_hashes.TryGetExpected(name, out var expected))
            {
                reason = "bad-staged-package";
            }
            else if (new FileInfo(full).LinkTarget is not null)
            {
                reason = "staged-package-is-link";
            }
            else
            {
                using var input = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > MaxPackageBytes)
                    {
                        throw new InvalidDataException("Package too large.");
                    }

                    hash.AppendData(buffer, 0, read);
                }

                if (!HashEquals(expected, Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant()))
                {
                    reason = "hash-mismatch";
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            reason = "verify-error";
        }

        if (reason != "ok")
        {
            _audit.Write(_actor, "install.update.verify", "denied", reason);
        }

        return reason == "ok";
    }

    private static string CopyAndHash(string source, string destination)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > MaxPackageBytes)
            {
                throw new InvalidDataException("Package too large.");
            }

            hash.AppendData(buffer, 0, read);
            output.Write(buffer, 0, read);
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private UpdateStageResult Done(bool staged, string reason, UpdatePackage? package, string? stagedPath = null)
    {
        _audit.Write(
            actor: _actor,
            action: "install.update.stage",
            outcome: staged ? "allowed" : "denied",
            reason: reason,
            detail: package is null ? "" : $"version={package.Version} package={package.FileName}");
        return new UpdateStageResult(staged, reason, package?.Version.ToString(), stagedPath);
    }
}
