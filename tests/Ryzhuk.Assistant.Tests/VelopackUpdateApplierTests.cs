using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Install;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK033FIXB: the Velopack applier hands Velopack only the verified staging folder; anything else never reaches it.</summary>
public sealed class VelopackUpdateApplierTests : IDisposable
{
    private const string Package = "RyzhukAssistant-1.2.0-full.nupkg";

    private readonly string _base = Path.Combine(Path.GetTempPath(), "ryzhuk-velopack-applier-" + Guid.NewGuid().ToString("N"));
    private readonly string _staging;
    private readonly FakeVelopackUpdater _velopack = new();

    public VelopackUpdateApplierTests()
    {
        _staging = Path.Combine(_base, "update-staging");
        Directory.CreateDirectory(_staging);
        File.WriteAllBytes(Path.Combine(_staging, Package), "package-1.2.0"u8.ToArray());
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_base);

    private VelopackUpdateApplier Applier() => new(_staging, _velopack);

    [Fact]
    public void VerifiedStagedPackage_PassesOnlyTheStagingFolderToVelopack()
    {
        var result = Applier().Apply(Path.Combine(_staging, Package), "1.2.0");

        Assert.True(result.Applied);
        Assert.Equal("applied", result.Reason);
        var call = Assert.Single(_velopack.Calls);
        Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetFullPath(_staging)), call.Folder);
        Assert.Equal(Package, call.FileName);
    }

    [Fact]
    public void PathOutsideTheStagingFolder_IsRefused_AndVelopackIsNotCalled()
    {
        var feed = Path.Combine(_base, "feed");
        Directory.CreateDirectory(feed);
        File.WriteAllBytes(Path.Combine(feed, Package), "raw feed"u8.ToArray());

        var result = Applier().Apply(Path.Combine(feed, Package), "1.2.0");

        Assert.False(result.Applied);
        Assert.Equal("outside-staging", result.Reason);
        Assert.Empty(_velopack.Calls);
    }

    [Theory]
    [InlineData("update-staging/sub/" + Package, "1.2.0")]
    [InlineData("update-staging/../" + Package, "1.2.0")]
    [InlineData("update-staging-evil/" + Package, "1.2.0")]
    public void EscapingPaths_AreRefused_AndVelopackIsNotCalled(string relative, string version)
    {
        var path = Path.Combine(_base, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path, "x"u8.ToArray());

        Assert.False(Applier().Apply(path, version).Applied);
        Assert.Empty(_velopack.Calls);
    }

    [Theory]
    [InlineData("RyzhukAssistant-1.2.0-full.nupkg", "1.3.0", "bad-staged-package")]
    [InlineData("other.nupkg", "1.2.0", "bad-staged-package")]
    [InlineData("RyzhukAssistant-9.9.9-full.nupkg", "9.9.9", "staged-package-missing")]
    public void UnverifiedPackage_IsRefused_AndVelopackIsNotCalled(string fileName, string version, string reason)
    {
        var other = Path.Combine(_staging, "other.nupkg");
        File.WriteAllBytes(other, "x"u8.ToArray());

        var result = Applier().Apply(Path.Combine(_staging, fileName), version);

        Assert.False(result.Applied);
        Assert.Equal(reason, result.Reason);
        Assert.Empty(_velopack.Calls);
    }

    [Fact]
    public void LinkedPackage_IsRefused_AndVelopackIsNotCalled()
    {
        var target = Path.Combine(_base, "elsewhere.nupkg");
        File.WriteAllBytes(target, "x"u8.ToArray());
        var link = Path.Combine(_staging, "RyzhukAssistant-1.3.0-full.nupkg");
        try
        {
            File.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // Windows without the symlink privilege: the lexical checks above still cover the rest.
            return;
        }

        var result = Applier().Apply(link, "1.3.0");

        Assert.False(result.Applied);
        Assert.Equal("staged-package-is-link", result.Reason);
        Assert.Empty(_velopack.Calls);
    }

    [Fact]
    public void NotAnInstalledCopy_OrVelopackFailure_IsReportedNotThrown()
    {
        _velopack.Installed = false;
        Assert.Equal("not-installed", Applier().Apply(Path.Combine(_staging, Package), "1.2.0").Reason);

        _velopack.Throw = new InvalidOperationException("SECRET velopack detail");
        var failed = Applier().Apply(Path.Combine(_staging, Package), "1.2.0");
        Assert.False(failed.Applied);
        Assert.Equal("velopack-error", failed.Reason);
    }

    [SkippableFact]
    public void HostStartup_DisablesVelopackAutoApply_SoNoUpdateSkipsTheStopGateAndAudit()
    {
        var located = RepositoryRootLocator.Resolve(new RepositorySelfInspectionOptions());
        Skip.If(located.Root is null, "repository root not found next to the test binaries");

        var program = File.ReadAllText(Path.Combine(located.Root!, "src", "Ryzhuk.Assistant.Host", "Program.cs"));

        Assert.Contains("Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();", program, StringComparison.Ordinal);
        Assert.DoesNotContain("VelopackApp.Build().Run()", program, StringComparison.Ordinal);
    }

    private sealed class FakeVelopackUpdater : IVelopackUpdater
    {
        public List<(string Folder, string FileName)> Calls { get; } = [];

        public bool Installed { get; set; } = true;

        public Exception? Throw { get; set; }

        public bool ApplyFromFolder(string stagingFolder, string packageFileName)
        {
            Calls.Add((stagingFolder, packageFileName));
            if (Throw is not null)
            {
                throw Throw;
            }

            return Installed;
        }
    }
}
