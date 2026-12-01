using System.Diagnostics;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// SECFIX1 slice 1 (audit F2): a process started by the Command Broker is cancelled when the emergency stop is engaged (the broker links its
/// token to the stop, so the sandbox runner kills the process tree / the named container exactly as for a cancelled mission), and no command
/// is started while the stop is engaged. Real child process through the local sandbox fake; the production default timeout is untouched.
/// </summary>
[Trait("Category", "Slow")]
public sealed class BrokerEmergencyStopTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rzt-broker-stop-data-" + Guid.NewGuid());
    private readonly string _worktree = Path.Combine(Path.GetTempPath(), "rzt-broker-stop-wt-" + Guid.NewGuid());

    public BrokerEmergencyStopTests() => Directory.CreateDirectory(_worktree);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_worktree);
        TestDirectories.DeleteRecursive(_dataRoot);
    }

    private static string Program => OperatingSystem.IsWindows() ? "cmd" : "/bin/sh";

    private static CommandAllowlistConfig Config() => new()
    {
        SchemaVersion = "1.1",
        Repositories =
        [
            new CommandAllowlistRepository
            {
                RepositoryId = "test-repo",
                ContainerImage = "test@sha256:" + new string('0', 64),
                Commands = [new CommandAllowlistEntry { Program = Program, Args = OperatingSystem.IsWindows() ? ["/c", "<path>"] : ["<path>"], Sandbox = "container" }],
            },
        ],
    };

    private (CommandBroker Broker, AuditLedger Audit) Build(CapabilityEmergencyStop stop)
    {
        var paths = new AssistantDataPaths(_dataRoot);
        var audit = new AuditLedger(paths);
        var provider = new CommandAllowlistProvider(Config());
        provider.RegisterTrustedClone(_worktree);
        var redactor = SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));
        return (new CommandBroker(provider, redactor, audit, paths, new LocalProcessSandbox(), stop), audit);
    }

    /// <summary>A script that announces it has started, sleeps for a long time, then leaves a marker only if it was NOT killed.</summary>
    private string WriteLongScript()
    {
        var started = Path.Combine(_worktree, "started.txt");
        var survived = Path.Combine(_worktree, "survived.txt");
        if (OperatingSystem.IsWindows())
        {
            var path = Path.Combine(_worktree, "long.bat");
            File.WriteAllText(path, $"@echo off\r\necho started> \"{started}\"\r\nping -n 120 127.0.0.1 > nul\r\necho survived> \"{survived}\"\r\n");
            return path;
        }

        var unixPath = Path.Combine(_worktree, "long.sh");
        File.WriteAllText(unixPath, $"#!/bin/sh\necho started > '{started}'\nsleep 120\necho survived > '{survived}'\n");
        File.SetUnixFileMode(unixPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return unixPath;
    }

    private CommandExecutionRequest Request(string scriptPath) => new()
    {
        RepositoryId = "test-repo",
        WorktreePath = _worktree,
        Program = Program,
        Arguments = OperatingSystem.IsWindows() ? ["/c", scriptPath] : [scriptPath],
        // The production default (120 s) would apply; a long explicit timeout proves the stop, not the timeout, ends the process.
        Timeout = TimeSpan.FromSeconds(120),
    };

    /// <summary>Waits (ceiling only) until the script has written its start marker, i.e. the child process is really running.</summary>
    private static async Task WaitForStartedAsync(string startedMarker)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!File.Exists(startedMarker) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25);
        }

        Assert.True(File.Exists(startedMarker), "the child process never started (no start marker within the deadline)");
    }

    [Fact]
    public async Task Broker_process_is_killed_on_emergency_stop()
    {
        var stop = new CapabilityEmergencyStop();
        var (broker, audit) = Build(stop);
        var script = WriteLongScript();
        var started = Path.Combine(_worktree, "started.txt");

        var run = broker.ExecuteAsync(Request(script), CancellationToken.None);
        await WaitForStartedAsync(started);
        var watch = Stopwatch.StartNew();
        stop.Engage();

        var result = await run.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30));
        Assert.True(result.Allowed);
        Assert.False(result.Success);
        Assert.True(result.Cancelled, "the stop must surface as a cancellation, not as a timeout or a success");
        Assert.False(result.TimedOut);
        Assert.False(File.Exists(Path.Combine(_worktree, "survived.txt")), "the process kept running after the stop");
        Assert.Contains(audit.ReadAll(), r => r.Action.StartsWith("broker.exec:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Broker_refuses_to_start_a_command_while_stopped_and_audits_the_denial()
    {
        var stop = new CapabilityEmergencyStop();
        stop.Engage();
        var (broker, audit) = Build(stop);
        var script = WriteLongScript();

        var result = await broker.ExecuteAsync(Request(script), CancellationToken.None);

        Assert.False(result.Allowed);
        Assert.False(result.Started);
        Assert.Contains("emergency", result.DenyReason, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(_worktree, "started.txt")));
        var denials = audit.ReadAll().Where(r => r.Action.StartsWith("broker.exec:", StringComparison.Ordinal)).ToList();
        Assert.Single(denials);
        Assert.Equal("deny", denials[0].Outcome);
    }

    [Fact]
    public async Task Broker_runs_normally_after_the_stop_is_lifted()
    {
        var stop = new CapabilityEmergencyStop();
        stop.Engage();
        stop.Reset();
        var (broker, _) = Build(stop);
        var quick = Path.Combine(_worktree, OperatingSystem.IsWindows() ? "quick.bat" : "quick.sh");
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(quick, "@echo off\r\necho ok\r\n");
        }
        else
        {
            File.WriteAllText(quick, "#!/bin/sh\necho ok\n");
            File.SetUnixFileMode(quick, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var result = await broker.ExecuteAsync(Request(quick), CancellationToken.None);

        Assert.True(result.Allowed, result.DenyReason);
        Assert.True(result.Success);
    }

    [Fact]
    public async Task Stop_engaged_before_the_command_returns_still_cancels_it_when_the_caller_token_is_never_cancelled()
    {
        var stop = new CapabilityEmergencyStop();
        var (broker, _) = Build(stop);
        var script = WriteLongScript();
        using var callerToken = new CancellationTokenSource(); // never cancelled: only the stop may end the command

        var run = broker.ExecuteAsync(Request(script), callerToken.Token);
        await WaitForStartedAsync(Path.Combine(_worktree, "started.txt")); // the command is really running before the stop is engaged
        stop.Engage();

        var result = await run.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.False(callerToken.IsCancellationRequested);
        Assert.True(result.Cancelled || !result.Allowed);
        Assert.False(File.Exists(Path.Combine(_worktree, "survived.txt")));
    }
}
