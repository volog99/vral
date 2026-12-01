using System.Runtime.InteropServices;
using System.Text;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Storage;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Tests.Capabilities;

/// <summary>SEC-AUDIT-1016 F8: <c>filesystem.read</c> must not read the secret-bearing files under the data root.</summary>
public sealed class CapabilityScopeFilesReadTests : IDisposable
{
    private const string SecretText = "TOPSECRET-VALUE-8f3a91c2";
    private const string OrdinaryText = "ordinary-content-71b";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-fread-" + Guid.NewGuid().ToString("N"));

    public CapabilityScopeFilesReadTests()
    {
        // The AssistantDataPaths ctor creates the root, audit/ and events/; the scope tests use the production ctor and defaults.
        _ = new AssistantDataPaths(_root);
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        foreach (var name in new[]
                 {
                     "owner.token", "assistant.db", "assistant.db-wal", "assistant.db-shm", "Other.DB", "data.sqlite", "audit.key",
                     "peer_identity.json", "infrastructure-credentials.json", "my-secret-notes.txt", "client.pfx", "ordinary.txt",
                 })
        {
            File.WriteAllText(Path.Combine(_root, name), name == "ordinary.txt" ? OrdinaryText : SecretText);
        }

        File.WriteAllText(Path.Combine(_root, "sub", "ordinary.md"), "plain text");
        File.WriteAllText(Path.Combine(_root, "audit", "audit.jsonl"), SecretText);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private CapabilityScope Scope() => new(new AssistantDataPaths(_root));

    private string At(string relative) => _root + Path.DirectorySeparatorChar + relative;

    public static TheoryData<string, bool> SecretVariants() => new()
    {
        { "owner.token", false },
        { "OWNER.Token", false },
        { "sub/../owner.token", false },
        { "./owner.token", false },
        { "owner.token.", true },
        { "owner.token ", true },
        { "owner.token...  ", true },
        { "owner.token::$DATA", true },
        { "owner.token:hidden", true },
        { "credentials-missing.txt", false },
        { "infrastructure-credentials.json", false },
        { "INFRASTRUCTURE-CREDENTIALS.JSON", false },
        { "peer_identity.json", false },
        { "audit.key", false },
        { "assistant.db", false },
        { "ASSISTANT.DB", false },
        { "assistant.db-wal", false },
        { "assistant.db-shm", false },
        { "Other.DB", false },
        { "data.sqlite", false },
        { "missing.sqlite3", false },
        { "my-secret-notes.txt", false },
        { "client.pfx", false },
        { "audit/audit.jsonl", false },
        { "AUDIT/audit.jsonl", false },
        { "audit", false },
    };

    [Theory]
    [MemberData(nameof(SecretVariants))]
    public void SecretFilesUnderDataRootDenied(string relative, bool windowsOnly)
    {
        if (windowsOnly && !OperatingSystem.IsWindows())
            return; // trailing dot/space and ADS spellings are Windows path semantics

        var scope = Scope();
        var ex = Assert.Throws<UnauthorizedAccessException>(() => scope.RequireReadPath(At(relative)));
        Assert.DoesNotContain(SecretText, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SecretFilesUnderDataRootDenied_Via8Dot3ShortName()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var shortName = ShortPath(Path.Combine(_root, "owner.token"));
        if (shortName is null || shortName.EndsWith("owner.token", StringComparison.OrdinalIgnoreCase))
            return; // 8.3 name generation is disabled on this volume

        Assert.Throws<UnauthorizedAccessException>(() => Scope().RequireReadPath(shortName));

        // The same canonicalisation maps the short spelling of an ordinary file to its long name (not just "denied because outside").
        var longOrdinary = Path.Combine(_root, "ordinary-long-file-name.txt");
        File.WriteAllText(longOrdinary, OrdinaryText);
        var shortOrdinary = ShortPath(longOrdinary);
        Assert.NotNull(shortOrdinary);
        Assert.Equal(Path.GetFullPath(longOrdinary), Scope().RequireReadPath(shortOrdinary!));
    }

    [Fact]
    public void AllowedRootGivenInShortNameFormStillAllows()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var shortRoot = ShortPath(_root);
        if (shortRoot is null || string.Equals(shortRoot, _root, StringComparison.OrdinalIgnoreCase))
            return; // 8.3 name generation is disabled on this volume

        // The configured root is the 8.3 spelling (e.g. a %TEMP% under C:\Users\RUNNER~1); requests are canonicalised to the long name.
        var scope = new CapabilityScope(new AssistantDataPaths(_root), allowedPathsConfig: shortRoot, allowedProcessesConfig: null);
        var ordinary = Path.Combine(_root, "ordinary.txt");

        Assert.Equal(Path.GetFullPath(ordinary), scope.RequireReadPath(ordinary));
        Assert.Equal(Path.GetFullPath(ordinary), scope.RequireReadPath(Path.Combine(shortRoot, "ordinary.txt")));
        Assert.Throws<UnauthorizedAccessException>(() => scope.RequireReadPath(Path.Combine(shortRoot, "owner.token")));
    }

    [Fact]
    public void TempSiblingsOfSecretFilesDenied()
    {
        // Atomic writers leave <name>.<guid>.tmp next to the real file (PeerIdentityStore writes the plaintext seed there on Linux).
        var guid = Guid.NewGuid().ToString("N");
        var siblings = new[] { $"owner.token.{guid}.tmp", $"peer_identity.json.{guid}.tmp", $"audit.key.{guid}.tmp", $"infrastructure-credentials.json.{guid}.tmp" };
        foreach (var name in siblings)
            File.WriteAllText(Path.Combine(_root, name), SecretText);

        var scope = Scope();
        foreach (var name in siblings)
        {
            var ex = Assert.Throws<UnauthorizedAccessException>(() => scope.RequireReadPath(At(name)));
            Assert.DoesNotContain(SecretText, ex.Message, StringComparison.Ordinal);
        }

        Assert.Throws<UnauthorizedAccessException>(() => scope.RequireReadPath(At($"OWNER.TOKEN.{guid}.TMP")));
        Assert.Equal(Path.GetFullPath(Path.Combine(_root, "ordinary.txt")), scope.RequireReadPath(At("ordinary.txt")));
    }

    [Fact]
    public void OrdinaryFileStillAllowed()
    {
        var scope = Scope();
        var ordinary = Path.Combine(_root, "ordinary.txt");

        Assert.Equal(Path.GetFullPath(ordinary), scope.RequireReadPath(ordinary));
        Assert.Equal(Path.GetFullPath(Path.Combine(_root, "sub", "ordinary.md")), scope.RequireReadPath(At("sub/ordinary.md")));
    }

    [Fact]
    public void OutsideAllowlistStillDenied()
    {
        Assert.Throws<UnauthorizedAccessException>(() => Scope().RequireReadPath(Path.Combine(_root, "..", "outside.txt")));
    }

    [Fact]
    public void MissingOrdinaryFileStillReportsNotFound()
    {
        Assert.Throws<FileNotFoundException>(() => Scope().RequireReadPath(At("nothing-here.txt")));
    }

    [Fact]
    public void ProductionDefaultsDenySecrets()
    {
        // The real shipped scope (public ctor, env-driven defaults) and every real secret path the data layout exposes.
        var paths = new AssistantDataPaths(_root);
        var scope = new CapabilityScope(paths);
        foreach (var secret in new[] { paths.OwnerTokenPath, paths.AuditKeyPath, paths.DatabasePath, paths.AuditLogPath, paths.PeerIdentityPath })
        {
            File.WriteAllText(secret, SecretText);
            Assert.Throws<UnauthorizedAccessException>(() => scope.RequireReadPath(secret));
        }
    }

    [Theory]
    [InlineData("a\0b.txt")]
    [InlineData("a\u0001b.txt")]
    [InlineData("‮owner.token")]
    public void OddInputNeverReturnsAPath(string relative)
    {
        var scope = Scope();
        Assert.ThrowsAny<Exception>(() => scope.RequireReadPath(At(relative)));
    }

    [Fact]
    public void VeryLongPathNeverReturnsAPath()
    {
        var scope = Scope();
        Assert.ThrowsAny<Exception>(() => scope.RequireReadPath(At(new string('x', 70_000))));
    }

    [Fact]
    public async Task ReadCapability_DeniesSecret_AndReadsOrdinary()
    {
        var read = new WindowsFileReadCapability(Scope());

        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => read.ExecuteAsync(Request(Path.Combine(_root, "owner.token"))));
        Assert.DoesNotContain(SecretText, denied.Message, StringComparison.Ordinal);

        var ok = await read.ExecuteAsync(Request(Path.Combine(_root, "ordinary.txt")));
        Assert.Contains(OrdinaryText, ok!.ToString()!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadCapability_ConcurrentDeniedCallersAllDenied()
    {
        var read = new WindowsFileReadCapability(Scope());
        var tasks = Enumerable.Range(0, 16)
            .Select(i => Assert.ThrowsAsync<UnauthorizedAccessException>(() => read.ExecuteAsync(Request(At(i % 2 == 0 ? "owner.token" : "assistant.db")))));
        await Task.WhenAll(tasks);
    }

    [Fact]
    public async Task ReadCapability_CancelledBeforeReadingThrowsCancelled()
    {
        var read = new WindowsFileReadCapability(Scope());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.ExecuteAsync(Request(Path.Combine(_root, "ordinary.txt")), cts.Token));
    }

    [Fact]
    public async Task DenialDoesNotLeakContent()
    {
        var paths = new AssistantDataPaths(_root);
        ResetAuditFiles();
        var ledger = new AuditLedger(paths);
        var registry = new CapabilityRegistry();
        registry.Register(new WindowsFileReadCapability(new CapabilityScope(paths)));
        var gateway = new CapabilityGateway(registry, new DefaultCapabilityPolicy(), ledger, new CapabilityEmergencyStop());

        var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => gateway.ExecuteAsync(Request(Path.Combine(_root, "owner.token"))));

        Assert.DoesNotContain(SecretText, ex.Message, StringComparison.Ordinal);
        var records = ledger.ReadAll().Where(r => r.Action.StartsWith("capability.", StringComparison.Ordinal)).ToList();
        var denial = Assert.Single(records);
        Assert.Equal("failed", denial.Outcome);
        Assert.Equal(CapabilityIds.FilesRead, denial.Capability);
        Assert.DoesNotContain(SecretText, System.Text.Json.JsonSerializer.Serialize(records), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DenialWithFailingAuditWriteStillRefuses()
    {
        var paths = new AssistantDataPaths(_root);
        ResetAuditFiles();
        var registry = new CapabilityRegistry();
        registry.Register(new WindowsFileReadCapability(new CapabilityScope(paths)));
        var gateway = new CapabilityGateway(registry, new DefaultCapabilityPolicy(), new ThrowingLedger(paths), new CapabilityEmergencyStop());

        // The audit write fails on the denial path: the call still ends in an exception (no content is returned).
        await Assert.ThrowsAnyAsync<Exception>(() => gateway.ExecuteAsync(Request(Path.Combine(_root, "owner.token"))));
    }

    // The fixture fills audit.key / audit.jsonl with marker text; a real AuditLedger needs its own key and chain.
    private void ResetAuditFiles()
    {
        File.Delete(Path.Combine(_root, "audit.key"));
        File.Delete(Path.Combine(_root, "audit", "audit.jsonl"));
    }

    private static CapabilityRequest Request(string path) =>
        new(CapabilityIds.FilesRead, "test", "read test", new Dictionary<string, string> { ["path"] = path });

    private sealed class ThrowingLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw new IOException("audit unavailable");
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetShortPathNameW")]
    private static extern uint GetShortPathName(string longPath, StringBuilder shortPath, uint bufferLength);

    private static string? ShortPath(string path)
    {
        var buffer = new StringBuilder(1024);
        var length = GetShortPathName(path, buffer, (uint)buffer.Capacity);
        return length == 0 || length > buffer.Capacity ? null : buffer.ToString();
    }
}

/// <summary>Junction spelling of the denied secrets; spawns <c>cmd /c mklink /J</c> (test fixture only), hence Slow.</summary>
[Trait("Category", "Slow")]
public sealed class CapabilityScopeFilesReadJunctionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-fjunc-" + Guid.NewGuid().ToString("N"));

    public CapabilityScopeFilesReadJunctionTests()
    {
        _ = new AssistantDataPaths(_root);
        File.WriteAllText(Path.Combine(_root, "owner.token"), "TOPSECRET-VALUE-8f3a91c2");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    [SkippableFact]
    public void SecretFilesUnderDataRootDenied_ViaJunction()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "junctions are a Windows feature");
        var link = Path.Combine(_root, "linkdir");
        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "/c", "mklink", "/J", link, _root })
            psi.ArgumentList.Add(arg);
        using (var process = System.Diagnostics.Process.Start(psi)!)
        {
            process.WaitForExit();
            Skip.If(process.ExitCode != 0, "could not create a junction on this machine");
        }

        var scope = new CapabilityScope(new AssistantDataPaths(_root));
        Assert.Throws<UnauthorizedAccessException>(() => scope.RequireReadPath(Path.Combine(link, "owner.token")));
    }
}
