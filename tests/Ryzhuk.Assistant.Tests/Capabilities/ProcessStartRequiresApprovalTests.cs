using System.Diagnostics;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Storage;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Tests.Capabilities;

/// <summary>
/// SEC-AUDIT-1016 F8 follow-up: once <c>RequireProcess</c> matches, <c>process.start</c> can run an allowlisted executable, so it needs owner
/// approval and must run through the bounded runner (argument array, environment allowlist, timeout). Spawns a real shell, hence Slow.
/// </summary>
[Trait("Category", "Slow")]
public sealed class ProcessStartRequiresApprovalTests : IDisposable
{
    private const string EnvName = "RZ_PROCSTART_SECRET_7d1";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-pstart-" + Guid.NewGuid().ToString("N"));
    private readonly string _marker;
    private readonly string _shell;
    private readonly string _binDir;
    private readonly string _grandchildName = "rzg" + Guid.NewGuid().ToString("N")[..8];

    public ProcessStartRequiresApprovalTests()
    {
        // A private copy of the shell: the process runs in its own directory, so a relative marker file needs no quoting in the arguments.
        var binDir = Path.Combine(_root, "bin");
        Directory.CreateDirectory(binDir);
        _shell = Path.Combine(binDir, OperatingSystem.IsWindows() ? "rzshell.exe" : "rzshell");
        File.Copy(OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/sh", _shell);
        // A uniquely named long-running binary (30 s) so a test can tell its own grandchild apart from every other process. On Linux it is a copy of
        // the shell (a standalone binary everywhere) that waits on /bin/sleep: a copy of sleep itself exits at once where sleep is a multi-call
        // binary dispatching on argv[0] (uutils coreutils, ubuntu-26.04).
        File.Copy(OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "ping.exe") : "/bin/sh", Path.Combine(binDir, GrandchildFile));
        _marker = Path.Combine(binDir, "marker.txt");
        _binDir = binDir;
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(EnvName, null);
        foreach (var p in Process.GetProcessesByName(_grandchildName))
        {
            try { p.Kill(); } catch { }
            p.Dispose();
        }

        try { Directory.Delete(_root, true); } catch { }
    }

    private CapabilityScope Scope() =>
        new(new AssistantDataPaths(Path.Combine(_root, "data")), allowedPathsConfig: null, allowedProcessesConfig: _shell);

    // One argument per line (ArgumentList elements); writes "<value of EnvName>|ran" into the marker file.
    private string WriteMarkerArguments() => OperatingSystem.IsWindows()
        ? $"/c\necho %{EnvName}%^|ran> marker.txt"
        : $"-c\necho \"${EnvName}|ran\" > marker.txt";

    private CapabilityRequest Request() => Request(WriteMarkerArguments());

    private CapabilityRequest Request(string arguments) =>
        new(CapabilityIds.ProcessStart, "test", "start test", new Dictionary<string, string> { ["fileName"] = _shell, ["arguments"] = arguments });

    private const string UnixGrandchildArguments = "-c '/bin/sleep 30; exit 0'";

    private string GrandchildFile => _grandchildName + (OperatingSystem.IsWindows() ? ".exe" : "");

    // Writes a script into the shell's directory (the process working directory) and returns the arguments that run it.
    private string Script(string windows, string unix)
    {
        var name = OperatingSystem.IsWindows() ? "s.cmd" : "s.sh";
        File.WriteAllText(Path.Combine(_binDir, name), OperatingSystem.IsWindows() ? windows : unix);
        return OperatingSystem.IsWindows() ? "/c\n" + name : name;
    }

    // The shell starts an intermediate shell, which starts the 30 s grandchild (it inherits stdout/stderr) and exits, and the root exits at once:
    // the grandchild is orphaned and a snapshot-based Kill(entireProcessTree) from the root pid no longer reaches it.
    private string DetachedGrandchildScript() => Script(
        $"@start \"\" /b cmd /c start \"\" /b {GrandchildFile} -n 30 127.0.0.1\r\n",
        $"( ./{GrandchildFile} {UnixGrandchildArguments} & ) &\n");

    // The shell waits for the 30 s grandchild.
    private string LongRunningScript() => Script(
        $"@{GrandchildFile} -n 30 127.0.0.1\r\n",
        $"./{GrandchildFile} {UnixGrandchildArguments}\n");

    private bool GrandchildAlive() =>
        Process.GetProcessesByName(_grandchildName).Any(p => { using (p) { return !p.HasExited; } });

    private async Task<bool> GrandchildGoneWithinAsync(TimeSpan limit)
    {
        var deadline = Stopwatch.StartNew();
        while (GrandchildAlive())
        {
            if (deadline.Elapsed > limit) return false;
            await Task.Delay(50);
        }

        return true;
    }

    private async Task WaitForGrandchildAsync()
    {
        var deadline = Stopwatch.StartNew();
        while (!GrandchildAlive())
        {
            Assert.True(deadline.Elapsed < TimeSpan.FromSeconds(10), "the test grandchild never started");
            await Task.Delay(50);
        }
    }

    private CapabilityGateway Gateway(ICapabilityPolicy policy)
    {
        var paths = new AssistantDataPaths(Path.Combine(_root, "data"));
        var registry = new CapabilityRegistry();
        registry.Register(new WindowsProcessStartCapability(Scope()));
        return new CapabilityGateway(registry, policy, new AuditLedger(paths), new CapabilityEmergencyStop());
    }

    [Fact]
    public async Task WithoutApproval_NotExecuted_AndApprovalDemanded()
    {
        // Production default policy: nobody has approved anything.
        var gateway = Gateway(new DefaultCapabilityPolicy());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => gateway.ExecuteAsync(Request()));

        Assert.False(File.Exists(_marker), "the executable must not run without approval");
    }

    [Fact]
    public async Task ProductionPolicyDeniesWithoutApproval()
    {
        // The policy the host wires: PersistentCapabilityPolicy over the file approval store. No route creates an approval for process.start.
        var store = new FileCapabilityApprovalStore(new AssistantDataPaths(Path.Combine(_root, "data")));
        var gateway = Gateway(new PersistentCapabilityPolicy(store));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => gateway.ExecuteAsync(Request()));
        Assert.False(File.Exists(_marker), "the executable must not run without a stored approval");

        // A created but not yet approved request is still denied.
        store.Create(Request(), TimeSpan.FromMinutes(5));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => gateway.ExecuteAsync(Request()));
        Assert.False(File.Exists(_marker));
    }

    [Fact]
    public async Task ProductionPolicyRunsOnlyTheApprovedRequest()
    {
        var store = new FileCapabilityApprovalStore(new AssistantDataPaths(Path.Combine(_root, "data")));
        var gateway = Gateway(new PersistentCapabilityPolicy(store));
        var approval = store.Create(Request(), TimeSpan.FromMinutes(5));
        Assert.True(store.Approve(approval.ApprovalId, "owner"));

        // Same capability, different arguments: not the approved request.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => gateway.ExecuteAsync(Request(WriteMarkerArguments() + "\nextra")));
        Assert.False(File.Exists(_marker));

        await gateway.ExecuteAsync(Request());
        Assert.True(File.Exists(_marker));
    }

    [Fact]
    public async Task WithApprovalPolicyThatDenies_NotExecuted()
    {
        var gateway = Gateway(new ApprovedCapabilityPolicy(_ => false));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => gateway.ExecuteAsync(Request()));

        Assert.False(File.Exists(_marker));
    }

    [Fact]
    public async Task WithApproval_Runs_WithoutInheritedSecretEnvironment()
    {
        Environment.SetEnvironmentVariable(EnvName, "inherited-secret-value");
        var gateway = Gateway(new ApprovedCapabilityPolicy(_ => true));

        await gateway.ExecuteAsync(Request());

        Assert.True(File.Exists(_marker), "an approved start of an allowlisted executable runs");
        var written = await File.ReadAllTextAsync(_marker);
        Assert.Contains("ran", written, StringComparison.Ordinal);
        Assert.DoesNotContain("inherited-secret-value", written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithApproval_ExecutableOutsideAllowlistStillRefused()
    {
        var gateway = Gateway(new ApprovedCapabilityPolicy(_ => true));
        var other = Path.Combine(_root, "other.exe");
        File.WriteAllText(other, "x");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            gateway.ExecuteAsync(new CapabilityRequest(CapabilityIds.ProcessStart, "test", "start test", new Dictionary<string, string> { ["fileName"] = other })));
    }

    [Fact]
    public async Task DetachedGrandchildHoldingPipeIsBoundedAndKilled()
    {
        var capability = new WindowsProcessStartCapability(Scope(), TimeSpan.FromSeconds(2));
        var clock = Stopwatch.StartNew();

        // The shell exits at once, the grandchild keeps stdout/stderr open for 30 s: without a bound the drain would wait for it.
        await Assert.ThrowsAsync<TimeoutException>(() => capability.ExecuteAsync(Request(DetachedGrandchildScript())));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"process.start must return within its timeout bound, took {clock.Elapsed}");
        if (OperatingSystem.IsWindows())
            Assert.True(await GrandchildGoneWithinAsync(TimeSpan.FromSeconds(5)), "the detached grandchild must be killed with the job");
    }

    [Fact]
    public async Task TimeoutKillsProcess()
    {
        var capability = new WindowsProcessStartCapability(Scope(), TimeSpan.FromSeconds(2));
        var clock = Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeoutException>(() => capability.ExecuteAsync(Request(LongRunningScript())));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"took {clock.Elapsed}");
        Assert.True(await GrandchildGoneWithinAsync(TimeSpan.FromSeconds(5)), "the whole process tree must be killed on timeout");
    }

    [Fact]
    public async Task CallerCancellation_KillsProcessTree_AndPropagates()
    {
        var capability = new WindowsProcessStartCapability(Scope());
        using var cts = new CancellationTokenSource();
        var run = capability.ExecuteAsync(Request(LongRunningScript()), cts.Token);
        await WaitForGrandchildAsync();

        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.True(await GrandchildGoneWithinAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task OutputCapEnforced()
    {
        var capability = new WindowsProcessStartCapability(Scope());
        var line = new string('x', 78);
        var arguments = Script(
            $"@for /L %%i in (1,1,2000) do @echo {line}\r\n",
            $"i=0; while [ $i -lt 2000 ]; do echo {line}; i=$((i+1)); done\n");

        var result = JsonSerializer.SerializeToElement(await capability.ExecuteAsync(Request(arguments)));

        // ~160 KB were produced; exactly the first 64 KiB are kept and the child was not blocked on a full pipe.
        Assert.Equal(64 * 1024, result.GetProperty("stdout").GetString()!.Length);
        Assert.Equal(0, result.GetProperty("exitCode").GetInt32());
    }

    [Fact]
    public async Task ArgumentCapsEnforced()
    {
        var capability = new WindowsProcessStartCapability(Scope());
        var exitArgs = OperatingSystem.IsWindows() ? new[] { "/c", "exit" } : ["-c", "exit 0"];

        // 64 arguments are the limit: accepted. 65: refused before anything starts.
        var at64 = string.Join('\n', exitArgs.Concat(Enumerable.Repeat("a", 64 - exitArgs.Length)));
        Assert.NotNull(await capability.ExecuteAsync(Request(at64)));
        var at65 = string.Join('\n', exitArgs.Concat(Enumerable.Repeat("a", 65 - exitArgs.Length)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => capability.ExecuteAsync(Request(at65)));

        // 8 KiB of argument text is the limit: accepted. One more character: refused.
        var prefix = string.Join('\n', exitArgs) + "\n";
        var atCap = prefix + new string('a', 8 * 1024 - prefix.Length);
        Assert.Equal(8 * 1024, atCap.Length);
        Assert.NotNull(await capability.ExecuteAsync(Request(atCap)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => capability.ExecuteAsync(Request(atCap + "a")));
    }

    [Fact]
    public void Descriptor_RequiresExplicitApproval()
    {
        var descriptor = new WindowsProcessStartCapability(Scope()).Descriptor;

        Assert.True(descriptor.RequiresExplicitApproval);
        Assert.True(descriptor.Risk >= CapabilityRisk.Sensitive);
        var catalog = Assert.Single(CapabilityCatalog.CreateDefaults(), d => d.Id == CapabilityIds.ProcessStart);
        Assert.True(catalog.RequiresExplicitApproval);
    }
}
