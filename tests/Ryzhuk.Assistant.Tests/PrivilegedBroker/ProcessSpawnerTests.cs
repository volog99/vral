using System.ComponentModel;
using System.Runtime.InteropServices;
using Ryzhuk.PrivilegedBroker;

namespace Ryzhuk.Assistant.Tests.PrivilegedBroker;

/// <summary>
/// BROKERSPAWN1: the Broker starts the pinned Core itself, as the owner, with an environment block it builds from a closed
/// list (DEC-036). Portable: verifier, token source and process creator are recording fakes.
/// </summary>
public sealed class ProcessSpawnerTests
{
    private const string Thumbprint = "0123456789ABCDEF0123456789ABCDEF01234567";
    private const string OwnerSid = "S-1-5-21-1000-2000-3000-1001";
    private static readonly string InstallDir = Path.Combine(Path.GetTempPath(), "RyzhukApp");
    private static readonly string DataRoot = Path.Combine(Path.GetTempPath(), "RyzhukData");
    private static readonly string Image = Path.Combine(InstallDir, "Ryzhuk.Assistant.Host.exe");

    private static PinnedClientConfig Pinned(string? dataRoot = null) => new(dataRoot ?? DataRoot, 8802, InstallDir, Thumbprint);

    private static readonly KeyValuePair<string, string>[] BrokerEnvironment =
    [
        new("SystemRoot", @"C:\Windows"),
        new("PATH", @"C:\evil"),
        new("DOTNET_STARTUP_HOOKS", @"C:\evil\hook.dll"),
        new("COMPlus_EnableDiagnostics", "1"),
        new("CORECLR_PROFILER", "{guid}"),
        new("COREHOST_TRACE", "1"),
        new("DOTNET_gcServer", "1"),
        new("RYZHUK_ASSISTANT_DATA", @"C:\other"),
        new("RYZHUK_ASSISTANT_PORT", "1"),
    ];

    private sealed class Fixture
    {
        public FakeVerifier Verifier { get; } = new();
        public FakeTokens Tokens { get; } = new();
        public FakeCreator Creator { get; } = new();
        public FakeAudit Audit { get; } = new();
        public PinnedClientConfig? Config { get; set; } = Pinned();
        public string Owner { get; set; } = OwnerSid;

        public ProcessSpawner Build() => new(new FakeStore(() => Config), Verifier, Tokens, Creator, Audit, Owner, BrokerEnvironment);
    }

    [Fact]
    public void Build_KeepsOnlyTheClosedList_AndThePinnedValues()
    {
        var block = EnvironmentBlock.Build(Pinned(), BrokerEnvironment);

        Assert.NotNull(block);
        Assert.Equal(["RYZHUK_ASSISTANT_DATA", "RYZHUK_ASSISTANT_PORT", "SystemRoot"], block!.Select(e => e.Key).Order(StringComparer.Ordinal));
        Assert.Equal(DataRoot, block!.Single(e => e.Key == "RYZHUK_ASSISTANT_DATA").Value);
        Assert.Equal("8802", block!.Single(e => e.Key == "RYZHUK_ASSISTANT_PORT").Value);
        foreach (var prefix in new[] { "DOTNET_", "COMPlus_", "CORECLR_", "COREHOST_" })
        {
            Assert.DoesNotContain(block!, e => e.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void Build_PinnedValueSmugglingAVariable_IsRefused_AndNoProcessIsCreated()
    {
        var bad = Pinned(DataRoot + "\0DOTNET_STARTUP_HOOKS=x.dll");
        Assert.Null(EnvironmentBlock.Build(bad, BrokerEnvironment));

        var f = new Fixture { Config = bad };
        var result = f.Build().Spawn(Image);

        AssertRefused(f, result, "broker.spawn.bad_environment");
    }

    [Fact]
    public void Build_RepeatedSystemName_IsLeftOut()
    {
        var block = EnvironmentBlock.Build(Pinned(), [new("SystemRoot", @"C:\Windows"), new("SYSTEMROOT", @"C:\evil")]);

        Assert.DoesNotContain(block!, e => e.Key.Equals("SystemRoot", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Spawn_Success_PassesTheBuiltBlock_NoInheritance_NoWindow_AsTheOwner()
    {
        var f = new Fixture();

        var result = f.Build().Spawn(Image);

        Assert.True(result.Succeeded);
        Assert.Equal(f.Creator.NextPid, result.ProcessId);
        var request = Assert.Single(f.Creator.Requests);
        Assert.False(request.InheritHandles);
        Assert.True(request.HideWindow);
        Assert.Equal(ProcessSpawner.CreateNoWindow | ProcessSpawner.CreateUnicodeEnvironment, request.CreationFlags);
        Assert.Same(f.Tokens.Issued!.Token, request.Token);
        Assert.Equal(Image, request.ImagePath);
        Assert.Equal(EnvironmentBlock.ToNative(EnvironmentBlock.Build(Pinned(), BrokerEnvironment)!), request.EnvironmentBlock);
        Assert.DoesNotContain("DOTNET_", request.EnvironmentBlock, StringComparison.OrdinalIgnoreCase);
        Assert.True(f.Tokens.Issued!.Token.IsClosed);
        Assert.Contains(f.Audit.Records, r => r.Action == "broker.spawn.start" && r.Outcome == "allowed");
    }

    [Fact]
    public void Spawn_Success_ClosesBothHandles()
    {
        var f = new Fixture();
        var spawner = f.Build();

        spawner.Spawn(Image);

        var created = Assert.Single(f.Creator.Created);
        Assert.True(created.Thread.IsClosed);
        spawner.Dispose();
        Assert.True(created.Process.IsClosed);
    }

    [Theory]
    [InlineData("wrong_image_path")]
    [InlineData("bad_signature")]
    [InlineData("wrong_signer")]
    public void Spawn_ImageRefused_BeforeAnyTokenOrProcess(string code)
    {
        var f = new Fixture();
        f.Verifier.Signature = code switch
        {
            "bad_signature" => new ImageSignature(false, null),
            "wrong_signer" => new ImageSignature(true, "FF" + Thumbprint[2..]),
            _ => f.Verifier.Signature,
        };
        var image = code == "wrong_image_path" ? Path.Combine(Path.GetTempPath(), "Other", "Ryzhuk.Assistant.Host.exe") : Image;

        var result = f.Build().Spawn(image);

        AssertRefused(f, result, "broker.spawn." + code);
        Assert.Equal(0, f.Tokens.Calls);
    }

    [Fact]
    public void Spawn_ImageEscapingTheInstallFolder_IsRefused()
    {
        var f = new Fixture();

        var result = f.Build().Spawn(Path.Combine(InstallDir, "..", "RyzhukAppEvil", "x.exe"));

        AssertRefused(f, result, "broker.spawn.wrong_image_path");
        Assert.Equal(0, f.Verifier.Calls);
    }

    [Fact]
    public void Spawn_WithoutPinnedConfig_IsRefused()
    {
        var f = new Fixture { Config = null };

        AssertRefused(f, f.Build().Spawn(Image), "broker.spawn.config_missing");
    }

    public static TheoryData<string, string?> OwnerRefusals => new()
    {
        { OwnerSid, null },                       // no active session or token not obtainable
        { OwnerSid, "S-1-5-21-9-9-9-1002" },      // a token of another user
        { "S-1-5-18", "S-1-5-18" },               // the owner can never be SYSTEM
        { "", "" },                               // Broker:OwnerSid missing
    };

    [Theory]
    [MemberData(nameof(OwnerRefusals))]
    public void Spawn_NoOwnerSession_IsRefused_AndNoProcessIsCreated(string ownerSid, string? tokenSid)
    {
        var f = new Fixture { Owner = ownerSid };
        f.Tokens.TokenSid = tokenSid;

        var result = f.Build().Spawn(Image);

        AssertRefused(f, result, "broker.spawn.no_owner_session");
        Assert.True(f.Tokens.Issued is null || f.Tokens.Issued.Token.IsClosed);
    }

    [Fact]
    public void Spawn_TokenSourceThrowing_IsNoOwnerSession()
    {
        var f = new Fixture();
        f.Tokens.Throw = true;

        AssertRefused(f, f.Build().Spawn(Image), "broker.spawn.no_owner_session");
    }

    [Fact]
    public void Spawn_Win32Failure_IsRefusedWithAudit()
    {
        var f = new Fixture();
        f.Creator.Fail = new Win32Exception(5);
        var spawner = f.Build();

        var result = spawner.Spawn(Image);

        Assert.False(result.Succeeded);
        Assert.Equal("create_failed", result.RefusalCode);
        Assert.Null(result.ProcessId);
        Assert.Contains(f.Audit.Records, r => r.Action == "broker.spawn.create_failed" && r.Outcome == "denied");
        Assert.True(f.Tokens.Issued!.Token.IsClosed);
        Assert.False(spawner.IsLiveSpawnedChild(f.Creator.NextPid));
    }

    [Fact]
    public void Spawn_StartAuditFails_NoProcessIsCreated()
    {
        var f = new Fixture();
        f.Audit.ThrowOn = "broker.spawn.start";

        Assert.Throws<IOException>(() => f.Build().Spawn(Image));
        Assert.Empty(f.Creator.Requests);
    }

    [Fact]
    public void Registry_KnowsOnlyTheLiveChildOfThisRun()
    {
        var f = new Fixture();
        var spawner = f.Build();
        Assert.False(spawner.IsLiveSpawnedChild(f.Creator.NextPid));

        var first = spawner.Spawn(Image).ProcessId!.Value;

        Assert.True(spawner.IsLiveSpawnedChild(first));
        Assert.False(spawner.IsLiveSpawnedChild(first + 1));
        f.Creator.Exited = true;
        Assert.False(spawner.IsLiveSpawnedChild(first));
    }

    [Fact]
    public void SecondSpawn_WhileTheChildLives_IsRefused_ThenReplacesItOnlyAfterExit()
    {
        var f = new Fixture();
        var spawner = f.Build();
        var first = spawner.Spawn(Image).ProcessId!.Value;

        var again = spawner.Spawn(Image);

        Assert.Equal("child_running", again.RefusalCode);
        Assert.Single(f.Creator.Requests);
        Assert.Contains(f.Audit.Records, r => r.Action == "broker.spawn.child_running" && r.Outcome == "denied");
        Assert.True(spawner.IsLiveSpawnedChild(first));

        f.Creator.Exited = true;
        f.Creator.NextPid = first + 7;
        var second = spawner.Spawn(Image);
        f.Creator.Exited = false;

        Assert.Equal(first + 7, second.ProcessId);
        Assert.True(f.Creator.Created[0].Process.IsClosed);
        Assert.False(spawner.IsLiveSpawnedChild(first));
        Assert.True(spawner.IsLiveSpawnedChild(first + 7));
    }

    private static void AssertRefused(Fixture f, SpawnResult result, string action)
    {
        Assert.False(result.Succeeded);
        Assert.Null(result.ProcessId);
        Assert.Equal(action["broker.spawn.".Length..], result.RefusalCode);
        Assert.Contains(f.Audit.Records, r => r.Action == action && r.Outcome == "denied");
        Assert.DoesNotContain(f.Audit.Records, r => r.Action == "broker.spawn.start");
        Assert.Empty(f.Creator.Requests);
    }

    internal sealed class FakeHandle() : SafeHandle(new IntPtr(1), ownsHandle: true)
    {
        public override bool IsInvalid => false;

        protected override bool ReleaseHandle() => true;
    }

    internal sealed class FakeVerifier : IImageVerifier
    {
        public ImageSignature Signature { get; set; } = new(true, Thumbprint.ToLowerInvariant());
        public int Calls { get; private set; }

        public ImageSignature Verify(string imagePath)
        {
            Calls++;
            return Signature;
        }
    }

    internal sealed class FakeTokens : IOwnerTokenSource
    {
        public string? TokenSid { get; set; } = OwnerSid;
        public bool Throw { get; set; }
        public int Calls { get; private set; }
        public OwnerToken? Issued { get; private set; }

        public OwnerToken? TryGetActiveSessionToken(string ownerSid)
        {
            Calls++;
            if (Throw)
            {
                throw new InvalidOperationException("WTS unavailable");
            }

            Issued = TokenSid is null ? null : new OwnerToken(new FakeHandle(), TokenSid);
            return Issued;
        }
    }

    internal sealed class FakeCreator : IProcessCreator
    {
        public List<ProcessCreateRequest> Requests { get; } = [];
        public List<CreatedProcess> Created { get; } = [];
        public Exception? Fail { get; set; }
        public int NextPid { get; set; } = 4242;
        public bool Exited { get; set; }

        public CreatedProcess Create(ProcessCreateRequest request)
        {
            Requests.Add(request);
            if (Fail is not null)
            {
                throw Fail;
            }

            var created = new CreatedProcess(NextPid, new FakeHandle(), new FakeHandle());
            Created.Add(created);
            return created;
        }

        public bool HasExited(SafeHandle process) => Exited;
    }

    private sealed class FakeStore(Func<PinnedClientConfig?> read) : IPinnedConfigStore
    {
        public PinnedClientConfig? Read() => read();
    }

    internal sealed record AuditEntry(string Action, string Outcome, string Detail);

    internal sealed class FakeAudit : IAuditSink
    {
        public List<AuditEntry> Records { get; } = [];
        public string? ThrowOn { get; set; }

        public void Write(string action, string outcome, string detail)
        {
            if (action == ThrowOn)
            {
                throw new IOException("audit disk full");
            }

            Records.Add(new AuditEntry(action, outcome, detail));
        }
    }
}

/// <summary>Real <c>CreateProcessAsUser</c> with the test's own token (UNVERIFIED unless a local Windows run showed it green; on other OSes it returns early).</summary>
[Trait("Category", "Slow")]
public sealed class ProcessSpawnerWindowsTests
{
    private static readonly TimeSpan ExitDeadline = TimeSpan.FromSeconds(30);

    private static ProcessCreateRequest Request(SafeHandle token, string image) => new(
        token,
        image,
        "\"" + image + "\"",
        EnvironmentBlock.ToNative([new("SystemRoot", Environment.GetEnvironmentVariable("SystemRoot") ?? "")]),
        Path.GetTempPath(),
        InheritHandles: false,
        ProcessSpawner.CreateNoWindow | ProcessSpawner.CreateUnicodeEnvironment,
        HideWindow: true);

    [Fact]
    public void Create_MissingImage_ThrowsWin32Exception()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // CreateProcessAsUser exists only on Windows.
        }

        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".exe");

        var request = Request(identity.AccessToken, missing);
        IProcessCreator creator = new WindowsProcessCreator();

        Assert.ThrowsAny<Win32Exception>(() => creator.Create(request));
    }

    [Fact]
    public void Create_RealChild_ReturnsItsPid_AndBothHandlesClose()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // CreateProcessAsUser exists only on Windows.
        }

        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        var image = Path.Combine(Environment.SystemDirectory, "whoami.exe");
        var creator = new WindowsProcessCreator();

        var created = creator.Create(Request(identity.AccessToken, image));

        Assert.True(created.ProcessId > 0);
        var deadline = DateTime.UtcNow + ExitDeadline;
        while (!creator.HasExited(created.Process) && DateTime.UtcNow < deadline)
        {
            Thread.Yield();
        }

        Assert.True(creator.HasExited(created.Process));
        created.Thread.Dispose();
        created.Process.Dispose();
        Assert.True(created.Thread.IsClosed && created.Process.IsClosed);
    }
}
