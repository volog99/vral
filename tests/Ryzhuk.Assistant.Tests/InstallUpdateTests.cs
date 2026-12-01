using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Install;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tray;

namespace Ryzhuk.Assistant.Tests;

public sealed class InstallUpdateTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "ryzhuk-install-test-" + Guid.NewGuid().ToString("N"));
    private readonly string _feed;
    private readonly string _staging;
    private readonly AuditLedger _audit;

    public InstallUpdateTests()
    {
        _feed = Path.Combine(_base, "feed");
        _staging = Path.Combine(_base, "staging");
        Directory.CreateDirectory(_feed);
        _audit = new AuditLedger(new AssistantDataPaths(Path.Combine(_base, "data")));
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_base);
    }

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private string Feed(string version, string content)
    {
        var name = $"RyzhukAssistant-{version}-full.nupkg";
        var bytes = Encoding.UTF8.GetBytes(content);
        File.WriteAllBytes(Path.Combine(_feed, name), bytes);
        return Sha(bytes);
    }

    // The service refuses without a hash list: by default the owner's list holds exactly the packages currently in the feed.
    private UpdateHashList FeedHashes() =>
        UpdateHashList.Parse(string.Concat(Directory.GetFiles(_feed).Select(f => Sha(File.ReadAllBytes(f)) + "  " + Path.GetFileName(f) + "\n")));

    private UpdateService Service(UpdateHashList? hashes = null, IUpdateSource? source = null) =>
        new(source ?? new LocalFolderUpdateSource(_feed), hashes ?? FeedHashes(), _audit, _staging, _base, auto: true);

    [Fact]
    public void AppVersion_ParsesAndOrders()
    {
        Assert.True(AppVersion.TryParse("1.10.0", out var a));
        Assert.True(AppVersion.TryParse("1.9.3", out var b));
        Assert.True(a > b);
        Assert.False(AppVersion.TryParse("1.2", out _));
        Assert.False(AppVersion.TryParse("1.2.3\n", out _));
        Assert.False(AppVersion.TryParse("../1.2.3", out _));
    }

    [Fact]
    public void LocalFolderSource_ListsOnlyWellNamedPackages()
    {
        Feed("1.0.0", "a");
        File.WriteAllText(Path.Combine(_feed, "evil.exe"), "x");
        File.WriteAllText(Path.Combine(_feed, "RyzhukAssistant-1.0-full.nupkg"), "x");
        var list = new LocalFolderUpdateSource(_feed).List();
        Assert.Equal(["1.0.0"], list.Select(p => p.Version.ToString()));
    }

    [Fact]
    public void Stage_OwnerConfirmed_CopiesNewestPackageAndAuditsIdsOnly()
    {
        Feed("1.0.0", "old");
        var hash = Feed("1.2.0", "new-secret-content-sentinel");
        var result = Service().Stage(currentVersion: "1.1.0");
        Assert.True(result.Staged);
        Assert.Equal("1.2.0", result.Version);
        Assert.Equal(hash, Sha(File.ReadAllBytes(result.StagedPath!)));
        var rec = _audit.ReadAll().Single(r => r.Action == "install.update.stage");
        Assert.Equal("allowed", rec.Outcome);
        Assert.DoesNotContain("sentinel", rec.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(_base, rec.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Stage_AutoDisabled_RefusesAndStagesNothing()
    {
        Feed("1.2.0", "new");
        var result = new UpdateService(new LocalFolderUpdateSource(_feed), FeedHashes(), _audit, _staging, _base, auto: false).Stage(currentVersion: "1.1.0");
        Assert.False(result.Staged);
        Assert.Equal("update-auto-disabled", result.Reason);
        Assert.False(Directory.Exists(_staging) && Directory.GetFiles(_staging).Length > 0);
        Assert.Equal("denied", _audit.ReadAll().Single(r => r.Action == "install.update.stage").Outcome);
    }

    [Fact]
    public void Stage_NoNewerVersion_DoesNothing()
    {
        Feed("1.1.0", "same");
        var result = Service().Stage("1.1.0");
        Assert.False(result.Staged);
        Assert.Equal("up-to-date", result.Reason);
    }

    [Fact]
    public void Stage_HashListConfigured_UnknownFileIsRefused()
    {
        Feed("1.2.0", "new");
        var hashes = UpdateHashList.Parse(new string('a', 64) + "  RyzhukAssistant-9.9.9-full.nupkg");
        var result = Service(hashes).Stage("1.0.0");
        Assert.False(result.Staged);
        Assert.Equal("unknown-hash", result.Reason);
        Assert.False(Directory.Exists(_staging) && Directory.GetFiles(_staging).Length > 0);
    }

    [Fact]
    public void Stage_HashListConfigured_WrongHashIsRefused()
    {
        Feed("1.2.0", "new");
        var hashes = UpdateHashList.Parse(new string('b', 64) + "  RyzhukAssistant-1.2.0-full.nupkg");
        var result = Service(hashes).Stage("1.0.0");
        Assert.False(result.Staged);
        Assert.Equal("hash-mismatch", result.Reason);
        Assert.False(Directory.Exists(_staging) && Directory.GetFiles(_staging).Length > 0);
    }

    [Fact]
    public void Stage_HashListConfigured_MatchingHashIsAccepted()
    {
        var hash = Feed("1.2.0", "new");
        var hashes = UpdateHashList.Parse($"# comment\n{hash.ToUpperInvariant()}  RyzhukAssistant-1.2.0-full.nupkg\n");
        Assert.True(Service(hashes).Stage("1.0.0").Staged);
    }

    [Fact]
    public void HashList_MalformedLineMakesConfigurationInvalid()
    {
        Assert.Throws<FormatException>(() => UpdateHashList.Parse("not-a-hash  file.nupkg"));
        Assert.Throws<FormatException>(() => UpdateHashList.Parse(new string('a', 64) + "  ../x.nupkg"));
    }

    [Fact]
    public void Stage_StagingOutsidePerUserRoot_IsRefused()
    {
        Feed("1.2.0", "new");
        var svc = new UpdateService(new LocalFolderUpdateSource(_feed), UpdateHashList.NotConfigured, _audit, _staging, Path.Combine(_base, "other-root"), auto: true);
        var result = svc.Stage("1.0.0");
        Assert.False(result.Staged);
        Assert.Equal("staging-not-per-user", result.Reason);
        Assert.False(Directory.Exists(_staging));
    }

    [Fact]
    public void Stage_AuditWriteFails_NothingIsStaged()
    {
        Feed("1.2.0", "new");
        var svc = new UpdateService(new LocalFolderUpdateSource(_feed), FeedHashes(), new FailingAudit(Path.Combine(_base, "data2")), _staging, _base, auto: true);
        Assert.Throws<IOException>(() => svc.Stage("1.0.0"));
        Assert.False(Directory.Exists(_staging) && Directory.GetFileSystemEntries(_staging).Length > 0);
    }

    [Fact]
    public void Autostart_AuditWriteFails_NothingIsRegistered()
    {
        var fake = new FakeAutostart();
        var audited = new AuditedAutostartRegistration(fake, new FailingAudit(Path.Combine(_base, "data3")));
        Assert.Throws<IOException>(audited.Register);
        Assert.False(fake.Registered);
    }

    [Fact]
    public void HashList_DuplicateName_IsMalformed()
    {
        var line = new string('a', 64) + "  x.nupkg\n";
        Assert.Throws<FormatException>(() => UpdateHashList.Parse(line + line));
    }

    [Fact]
    public void HashList_ConfiguredButEmpty_RefusesEverything()
    {
        Feed("1.2.0", "new");
        var result = Service(UpdateHashList.Parse("# empty\n")).Stage("1.0.0");
        Assert.False(result.Staged);
    }

    [Fact]
    public void Stage_SourceThrows_IsRefusedFailClosed()
    {
        var result = Service(source: new ThrowingSource()).Stage("1.0.0");
        Assert.False(result.Staged);
        Assert.Equal("source-error", result.Reason);
    }

    [Fact]
    public void LocalFolderSource_MissingFolder_ListsNothing()
    {
        Assert.Empty(new LocalFolderUpdateSource(Path.Combine(_base, "nope")).List());
    }

    [Fact]
    public void InstallLocation_RejectsMachineWidePathsAndTraversal()
    {
        var root = Path.Combine(_base, "LocalAppData");
        Assert.True(InstallLocation.IsPerUser(Path.Combine(root, "RyzhukAssistant", "current"), root));
        Assert.False(InstallLocation.IsPerUser(Path.Combine(root, "..", "elsewhere"), root));
        Assert.False(InstallLocation.IsPerUser(root + "-other", root));
        Assert.False(InstallLocation.IsPerUser("relative/path", root));
        Assert.False(InstallLocation.IsPerUser(Path.Combine(Path.GetPathRoot(root)!, "Program Files", "Ryzhuk"), root));
    }

    [Fact]
    public void Autostart_Audited_RecordsChangesWithIdsOnly()
    {
        var fake = new FakeAutostart();
        var audited = new AuditedAutostartRegistration(fake, _audit);
        audited.Register();
        Assert.True(audited.IsRegistered());
        audited.Unregister();
        Assert.False(fake.Registered);
        var actions = _audit.ReadAll().Where(r => r.Action.StartsWith("install.autostart", StringComparison.Ordinal)).Select(r => r.Action).ToArray();
        Assert.Equal(["install.autostart.on", "install.autostart.off"], actions);
    }

    [Fact]
    public void Autostart_Toggle_NotConfirmed_ChangesNothing()
    {
        var fake = new FakeAutostart();
        var toggle = new AutostartToggle(new AuditedAutostartRegistration(fake, _audit));
        Assert.False(toggle.Toggle(confirmed: false));
        Assert.False(fake.Registered);
    }

    private sealed class FailingAudit : AuditLedger
    {
        public FailingAudit(string dir)
            : base(new AssistantDataPaths(dir))
        {
        }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw new IOException("ledger unavailable");
    }

    private sealed class FakeAutostart : IAutostartRegistration
    {
        public bool Registered { get; private set; }

        public bool IsRegistered() => Registered;

        public void Register() => Registered = true;

        public void Unregister() => Registered = false;
    }

    private sealed class ThrowingSource : IUpdateSource
    {
        public IReadOnlyList<UpdatePackage> List() => throw new IOException("feed unreachable");
    }
}
