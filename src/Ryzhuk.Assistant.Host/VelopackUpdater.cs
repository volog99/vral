using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Core.Install;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace Ryzhuk.Assistant.Host;

/// <summary>
/// TASK033FIXB: the real Velopack seam. The update source is the staging folder alone (<see cref="SimpleFileSource"/>), the asset is
/// built from the verified package there, and the updater is told to wait for this process to exit before it applies and restarts;
/// the host is then stopped gracefully so the worker can still record and announce the outcome.
/// </summary>
internal sealed class VelopackUpdater(IHostApplicationLifetime lifetime) : IVelopackUpdater
{
    public bool ApplyFromFolder(string stagingFolder, string packageFileName)
    {
        // VelopackApp.Run (first statement of Program.cs) sets the locator; without it this copy is not managed by Velopack.
        if (!VelopackLocator.IsCurrentSet)
        {
            return false;
        }

        var locator = VelopackLocator.Current;
        var manager = new UpdateManager(new SimpleFileSource(new DirectoryInfo(stagingFolder)), null, locator);
        if (!manager.IsInstalled)
        {
            return false;
        }

        // A same-name copy left by an earlier attempt would be applied instead of the verified bytes (DownloadUpdates skips existing files).
        var stale = Path.Combine(locator.PackagesDir!, packageFileName);
        if (File.Exists(stale))
        {
            File.Delete(stale);
        }

        var asset = VelopackAsset.FromNupkgGenerateChecksumAsync(Path.Combine(stagingFolder, packageFileName)).GetAwaiter().GetResult();
        manager.DownloadUpdates(new UpdateInfo(asset, false, null, []));
        manager.WaitExitThenApplyUpdates(asset, silent: true, restart: true);
        lifetime.StopApplication();
        return true;
    }
}
