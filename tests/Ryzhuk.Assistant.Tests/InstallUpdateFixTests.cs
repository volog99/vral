using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Install;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tray;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-033FIX: findings M1..M4 and L1..L5 of the TASK-033REV review.</summary>
public sealed class InstallUpdateFixTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "ryzhuk-installfix-test-" + Guid.NewGuid().ToString("N"));
    private readonly string _feed;
    private readonly string _staging;
    private readonly string _listDir;
    private readonly AuditLedger _audit;

    public InstallUpdateFixTests()
    {
        _feed = Path.Combine(_base, "feed");
        _staging = Path.Combine(_base, "staging");
        _listDir = Path.Combine(_base, "owner");
        Directory.CreateDirectory(_feed);
        Directory.CreateDirectory(_listDir);
        _audit = new AuditLedger(new AssistantDataPaths(Path.Combine(_base, "data")));
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_base);

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private string ListFile(byte[] bytes)
    {
        var path = Path.Combine(_listDir, "SHA256SUMS");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private string ListFile(string text) => ListFile(new UTF8Encoding(false).GetBytes(text));

    // ---- M1: Load -------------------------------------------------------------------------------------------------

    [Fact]
    public void Load_ValidFile_IsConfigured()
    {
        var path = ListFile(new string('a', 64) + "  RyzhukAssistant-1.0.0-full.nupkg\n");
        var list = UpdateHashList.Load(path, _feed);
        Assert.True(list.IsConfigured);
        Assert.True(list.TryGetExpected("RyzhukAssistant-1.0.0-full.nupkg", out _));
    }

    [Fact]
    public void Load_Missing_Throws()
    {
        Assert.Throws<FileNotFoundException>(() => UpdateHashList.Load(Path.Combine(_listDir, "none"), _feed));
    }

    [Fact]
    public void Load_Unreadable_Throws()
    {
        // A directory where the file should be: opening it fails; Load must throw, never degrade to NotConfigured.
        var path = Path.Combine(_listDir, "SHA256SUMS");
        Directory.CreateDirectory(path);
        Assert.ThrowsAny<IOException>(() => UpdateHashList.Load(path, _feed));
    }

    [Fact]
    public void Load_Oversize_Throws()
    {
        var path = ListFile(new string('#', (int)UpdateHashList.MaxFileBytes + 1));
        Assert.Throws<FormatException>(() => UpdateHashList.Load(path, _feed));
    }

    [Fact]
    public void Load_AtSizeCap_IsAccepted()
    {
        var path = ListFile(new string('#', (int)UpdateHashList.MaxFileBytes));
        Assert.True(UpdateHashList.Load(path, _feed).IsConfigured);
    }

    [Fact]
    public void Load_Nul_Throws()
    {
        var path = ListFile(new string('a', 64) + "  x.nupkg\n#\0\n");
        Assert.Throws<FormatException>(() => UpdateHashList.Load(path, _feed));
    }

    [Fact]
    public void Load_Bom_Throws()
    {
        var path = ListFile([0xEF, 0xBB, 0xBF, .. Encoding.ASCII.GetBytes("# c\n")]);
        Assert.Throws<FormatException>(() => UpdateHashList.Load(path, _feed));
    }

    [Fact]
    public void Load_InvalidUtf8_Throws()
    {
        var path = ListFile([0x23, 0xC3, 0x28, 0x0A]);
        Assert.Throws<FormatException>(() => UpdateHashList.Load(path, _feed));
    }

    [Fact]
    public void Load_InsideFeed_IsRefused()
    {
        var inside = Path.Combine(_feed, "SHA256SUMS");
        File.WriteAllText(inside, "# x\n");
        Assert.Throws<InvalidOperationException>(() => UpdateHashList.Load(inside, _feed));
        Assert.Throws<InvalidOperationException>(() => UpdateHashList.Load(Path.Combine(_feed, "..", "feed", "SHA256SUMS"), _feed));
    }

    [Fact]
    public void Load_RelativePath_IsRefused()
    {
        Assert.Throws<InvalidOperationException>(() => UpdateHashList.Load("SHA256SUMS", _feed));
    }

    [Fact]
    public void Load_SymlinkIntoFeed_IsRefused()
    {
        var inside = Path.Combine(_feed, "real");
        File.WriteAllText(inside, "# x\n");
        var link = Path.Combine(_listDir, "link");
        try
        {
            File.CreateSymbolicLink(link, inside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return; // cannot create links here (Windows without privilege)
        }

        Assert.Throws<InvalidOperationException>(() => UpdateHashList.Load(link, _feed));
    }

    [Fact]
    public void Stage_NotConfiguredHashList_Refuses()
    {
        File.WriteAllText(Path.Combine(_feed, "RyzhukAssistant-1.2.0-full.nupkg"), "new");
        var svc = new UpdateService(new LocalFolderUpdateSource(_feed), UpdateHashList.NotConfigured, _audit, _staging, _base, auto: true);
        var result = svc.Stage("1.0.0");
        Assert.False(result.Staged);
        Assert.Equal("hash-list-not-configured", result.Reason);
        Assert.False(Directory.Exists(_staging) && Directory.GetFileSystemEntries(_staging).Length > 0);
    }

    // ---- M3: names from the source --------------------------------------------------------------------------------

    [Theory]
    [InlineData("../evil-full.nupkg")]
    [InlineData("..\\evil.nupkg")]
    [InlineData("sub/RyzhukAssistant-9.0.0-full.nupkg")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\Windows\\x.nupkg")]
    [InlineData("RyzhukAssistant-9.0.0-full.nupkg\0.exe")]
    [InlineData("RyzhukAssistant-8.0.0-full.nupkg")] // name version differs from the package version
    public void Stage_SourceWithHostileName_IsRefusedAndNothingEscapes(string name)
    {
        var victim = Path.Combine(_base, "victim.txt");
        File.WriteAllText(victim, "keep");
        var real = Path.Combine(_feed, "payload.bin");
        File.WriteAllText(real, "payload");
        var hashes = UpdateHashList.Parse(Sha(Encoding.UTF8.GetBytes("payload")) + "  RyzhukAssistant-9.0.0-full.nupkg\n");
        var source = new FixedSource(new UpdatePackage(new AppVersion(9, 0, 0), name, real));
        var result = new UpdateService(source, hashes, _audit, _staging, _base, auto: true).Stage("1.0.0");
        Assert.False(result.Staged);
        Assert.Equal("bad-package-name", result.Reason);
        Assert.Equal("keep", File.ReadAllText(victim));
        Assert.False(File.Exists(Path.Combine(_base, "evil-full.nupkg")));
        Assert.False(Directory.Exists(_staging) && Directory.GetFileSystemEntries(_staging).Length > 0);
        Assert.DoesNotContain("evil", _audit.ReadAll().Single(r => r.Action == "install.update.stage").Detail, StringComparison.Ordinal);
    }

    // ---- L1: re-hash at apply, reparse points ---------------------------------------------------------------------

    [Fact]
    public void VerifyStaged_DetectsSwapAfterStage()
    {
        var bytes = Encoding.UTF8.GetBytes("good");
        File.WriteAllBytes(Path.Combine(_feed, "RyzhukAssistant-1.2.0-full.nupkg"), bytes);
        var hashes = UpdateHashList.Parse(Sha(bytes) + "  RyzhukAssistant-1.2.0-full.nupkg\n");
        var svc = new UpdateService(new LocalFolderUpdateSource(_feed), hashes, _audit, _staging, _base, auto: true);
        var staged = svc.Stage("1.0.0");
        Assert.True(staged.Staged);
        Assert.True(svc.VerifyStaged(staged.StagedPath!));
        File.WriteAllText(staged.StagedPath!, "swapped");
        Assert.False(svc.VerifyStaged(staged.StagedPath!));
        Assert.False(svc.VerifyStaged(Path.Combine(_base, "elsewhere.nupkg")));
        Assert.False(svc.VerifyStaged(Path.Combine(_staging, "..", "feed", "RyzhukAssistant-1.2.0-full.nupkg")));
    }

    [Fact]
    public void Stage_StagingBehindSymlink_IsRefused()
    {
        var target = Path.Combine(_base, "target");
        Directory.CreateDirectory(target);
        var link = Path.Combine(_base, "linkdir");
        try
        {
            Directory.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return;
        }

        var bytes = Encoding.UTF8.GetBytes("good");
        File.WriteAllBytes(Path.Combine(_feed, "RyzhukAssistant-1.2.0-full.nupkg"), bytes);
        var hashes = UpdateHashList.Parse(Sha(bytes) + "  RyzhukAssistant-1.2.0-full.nupkg\n");
        var result = new UpdateService(new LocalFolderUpdateSource(_feed), hashes, _audit, Path.Combine(link, "staging"), _base, auto: true).Stage("1.0.0");
        Assert.False(result.Staged);
        Assert.Equal("staging-not-per-user", result.Reason);
        Assert.Empty(Directory.GetFileSystemEntries(target));
    }

    // ---- L3/L5: source and service gaps ---------------------------------------------------------------------------

    [Fact]
    public void LocalFolderSource_SymlinkedPackage_IsSkipped()
    {
        var real = Path.Combine(_base, "real.bin");
        File.WriteAllText(real, "x");
        try
        {
            File.CreateSymbolicLink(Path.Combine(_feed, "RyzhukAssistant-2.0.0-full.nupkg"), real);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return;
        }

        Assert.Empty(new LocalFolderUpdateSource(_feed).List());
    }

    [Fact]
    public void Stage_BadCurrentVersion_IsRefused()
    {
        File.WriteAllText(Path.Combine(_feed, "RyzhukAssistant-2.0.0-full.nupkg"), "x");
        var hashes = UpdateHashList.Parse(new string('a', 64) + "  RyzhukAssistant-2.0.0-full.nupkg\n");
        var result = new UpdateService(new LocalFolderUpdateSource(_feed), hashes, _audit, _staging, _base, auto: true).Stage("not-a-version");
        Assert.Equal("bad-current-version", result.Reason);
    }

    [Fact]
    public void Stage_Hashing_IsOnTheStagedCopy_NotTheFeedFileAfterwards()
    {
        var bytes = Encoding.UTF8.GetBytes("original");
        var feedFile = Path.Combine(_feed, "RyzhukAssistant-1.2.0-full.nupkg");
        File.WriteAllBytes(feedFile, bytes);
        var hashes = UpdateHashList.Parse(Sha(bytes) + "  RyzhukAssistant-1.2.0-full.nupkg\n");
        var svc = new UpdateService(new LocalFolderUpdateSource(_feed), hashes, _audit, _staging, _base, auto: true);
        var staged = svc.Stage("1.0.0");
        File.WriteAllText(feedFile, "tampered-after-copy");
        Assert.Equal(Sha(bytes), Sha(File.ReadAllBytes(staged.StagedPath!)));
    }

    [Fact]
    public void Stage_MoveFails_ReportsDeniedAndNoFalseStaged()
    {
        var bytes = Encoding.UTF8.GetBytes("good");
        File.WriteAllBytes(Path.Combine(_feed, "RyzhukAssistant-1.2.0-full.nupkg"), bytes);
        var hashes = UpdateHashList.Parse(Sha(bytes) + "  RyzhukAssistant-1.2.0-full.nupkg\n");
        Directory.CreateDirectory(Path.Combine(_staging, "RyzhukAssistant-1.2.0-full.nupkg", "child"));
        var result = new UpdateService(new LocalFolderUpdateSource(_feed), hashes, _audit, _staging, _base, auto: true).Stage("1.0.0");
        Assert.False(result.Staged);
        Assert.Contains(_audit.ReadAll().Where(r => r.Action == "install.update.stage"), r => r.Outcome == "denied");
    }

    // ---- L4/M4: autostart -----------------------------------------------------------------------------------------

    [Fact]
    public void Autostart_InnerFails_RecordsFailureNotOnlyAllowed()
    {
        var audited = new AuditedAutostartRegistration(new ThrowingAutostart(), _audit);
        Assert.Throws<IOException>(audited.Register);
        var records = _audit.ReadAll().Where(r => r.Action.StartsWith("install.autostart", StringComparison.Ordinal)).ToArray();
        Assert.Equal("denied", records[^1].Outcome);
    }

    [Fact]
    public void Autostart_NoRealChange_IsNotAudited()
    {
        var fake = new FakeAutostart();
        var audited = new AuditedAutostartRegistration(fake, _audit);
        audited.Unregister();
        audited.Register();
        audited.Register();
        var actions = _audit.ReadAll().Where(r => r.Action.StartsWith("install.autostart", StringComparison.Ordinal)).Select(r => r.Action).ToArray();
        Assert.Equal(["install.autostart.on"], actions);
    }

    [Fact]
    public void TrayComposition_WrapsRawRegistrationWithAudit()
    {
        var fake = new FakeAutostart();
        var wrapped = TrayComposition.CreateAutostart(fake, _audit);
        Assert.IsType<AuditedAutostartRegistration>(wrapped);
        wrapped.Register();
        Assert.Contains(_audit.ReadAll(), r => r.Action == "install.autostart.on");
    }

    [Fact]
    public void TrayProgram_UsesTheCompositionNotTheRawRegistration()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Ryzhuk.Assistant.sln")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!, "src", "Ryzhuk.Assistant.Tray", "Program.cs"));
        Assert.Contains("TrayComposition.CreateAutostart", src, StringComparison.Ordinal);
        Assert.DoesNotContain("new TrayApplicationContext(new WindowsAutostartRegistration", src, StringComparison.Ordinal);
    }

    private sealed class FixedSource(UpdatePackage package) : IUpdateSource
    {
        public IReadOnlyList<UpdatePackage> List() => [package];
    }

    private sealed class FakeAutostart : IAutostartRegistration
    {
        public bool Registered { get; private set; }

        public bool IsRegistered() => Registered;

        public void Register() => Registered = true;

        public void Unregister() => Registered = false;
    }

    private sealed class ThrowingAutostart : IAutostartRegistration
    {
        public bool IsRegistered() => false;

        public void Register() => throw new IOException("registry unavailable");

        public void Unregister() => throw new IOException("registry unavailable");
    }
}
