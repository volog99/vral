namespace Ryzhuk.Assistant.Core.Install;

/// <summary>The thin seam over Velopack (implemented in the Host); tests use a fake so no real install or update process is touched.</summary>
public interface IVelopackUpdater
{
    /// <summary>Applies <paramref name="packageFileName"/> with <paramref name="stagingFolder"/> as Velopack's only source; false when this copy is not installed by Velopack.</summary>
    bool ApplyFromFolder(string stagingFolder, string packageFileName);
}

/// <summary>
/// TASK033FIXB: applies the package <see cref="UpdateService.VerifyStaged"/> has just accepted. Only a regular file directly inside the
/// staging folder, named for the version being applied, ever reaches Velopack, and Velopack is given the staging folder alone
/// (never the raw feed, never a network source). The worker audits <c>install.update.apply</c> before calling this, so a restart
/// never happens without that record.
/// </summary>
public sealed class VelopackUpdateApplier : IUpdateApplier
{
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly string _stagingFolder;
    private readonly IVelopackUpdater _velopack;

    public VelopackUpdateApplier(string stagingFolder, IVelopackUpdater velopack)
    {
        _stagingFolder = stagingFolder;
        _velopack = velopack;
    }

    public UpdateApplyResult Apply(string verifiedStagedPath, string version)
    {
        try
        {
            var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_stagingFolder));
            var full = Path.GetFullPath(verifiedStagedPath);
            if (!string.Equals(Path.GetDirectoryName(full), folder, PathComparison))
            {
                return new(false, "outside-staging");
            }

            var name = Path.GetFileName(full);
            if (!PackageName.TryParse(name, out var named) || !string.Equals(named.ToString(), version, StringComparison.Ordinal))
            {
                return new(false, "bad-staged-package");
            }

            var file = new FileInfo(full);
            if (file.LinkTarget is not null)
            {
                return new(false, "staged-package-is-link");
            }

            if (!file.Exists)
            {
                return new(false, "staged-package-missing");
            }

            return _velopack.ApplyFromFolder(folder, name) ? new(true, "applied") : new(false, "not-installed");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Velopack or file-system failure: nothing is reported as applied and no exception text leaves the applier.
            return new(false, "velopack-error");
        }
    }
}
