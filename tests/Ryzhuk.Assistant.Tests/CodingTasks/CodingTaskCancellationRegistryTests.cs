using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Runtime;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

[Trait("Category", "Slow")]
public sealed class CodingTaskCancellationRegistryTests
{
    private static ActionOrigin OwnerOrigin => ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli);

    [Fact]
    public void Engage_RaisesChangedOnce_ResetRaisesFalse()
    {
        var stop = new CapabilityEmergencyStop();
        var raised = new List<bool>();
        stop.Changed += raised.Add;

        stop.Engage();
        Assert.Equal([true], raised);
        Assert.True(stop.IsActive);

        stop.Reset();
        Assert.Equal([true, false], raised);
        Assert.False(stop.IsActive);
    }

    [Fact]
    public void Engage_Twice_RaisesOnce()
    {
        var stop = new CapabilityEmergencyStop();
        var count = 0;
        stop.Changed += _ => count++;

        stop.Engage();
        stop.Engage();
        Assert.Equal(1, count);

        stop.Reset();
        stop.Reset();
        Assert.Equal(2, count);
    }

    [Fact]
    public void Reset_WhenNotEngaged_RaisesNothing()
    {
        var stop = new CapabilityEmergencyStop();
        var count = 0;
        stop.Changed += _ => count++;

        stop.Reset();

        Assert.Equal(0, count);
    }

    [Fact]
    public void Engage_ThrowingSubscriber_StillEngagesAndRunsOtherSubscribers()
    {
        var stop = new CapabilityEmergencyStop();
        var secondRan = false;
        stop.Changed += _ => throw new InvalidOperationException("boom");
        stop.Changed += _ => secondRan = true;

        stop.Engage();

        Assert.True(stop.IsActive);
        Assert.True(secondRan);
    }

    [Fact]
    public void Engage_SubscriberMayReadStateAndResetWithoutDeadlock()
    {
        var stop = new CapabilityEmergencyStop();
        var observed = new List<bool>();
        stop.Changed += engaged =>
        {
            observed.Add(stop.IsActive);
            if (engaged)
                stop.Reset();
        };

        stop.Engage();

        Assert.Equal([true, false], observed);
        Assert.False(stop.IsActive);
    }

    [Fact]
    public void CancelAll_CancelsEveryRegisteredToken_AndRecordsReason()
    {
        var registry = new CodingTaskCancellationRegistry(new CapabilityEmergencyStop());
        var first = registry.Register("t1");
        var second = registry.Register("t2");

        var cancelled = registry.CancelAll("assistant_stop");

        Assert.Equal(2, cancelled);
        Assert.True(first.IsCancellationRequested);
        Assert.True(second.IsCancellationRequested);
        Assert.Equal("assistant_stop", registry.GetReason("t1"));
        Assert.Equal("assistant_stop", registry.GetReason("t2"));
    }

    [Fact]
    public void Cancel_UnknownTask_ReturnsFalse()
    {
        var registry = new CodingTaskCancellationRegistry(new CapabilityEmergencyStop());

        Assert.False(registry.Cancel("missing", "owner_cancel"));
        Assert.Null(registry.GetReason("missing"));
    }

    [Fact]
    public void Cancel_RegisteredTask_CancelsOnlyThatTask()
    {
        var registry = new CodingTaskCancellationRegistry(new CapabilityEmergencyStop());
        var target = registry.Register("t1");
        var other = registry.Register("t2");

        Assert.True(registry.Cancel("t1", "owner_cancel"));

        Assert.True(target.IsCancellationRequested);
        Assert.False(other.IsCancellationRequested);
        Assert.Equal("owner_cancel", registry.GetReason("t1"));
        Assert.Null(registry.GetReason("t2"));
    }

    [Fact]
    public void Cancel_Twice_KeepsFirstReason_AndReportsNoNewCancellation()
    {
        var registry = new CodingTaskCancellationRegistry(new CapabilityEmergencyStop());
        var token = registry.Register("t1");

        Assert.True(registry.Cancel("t1", "emergency_stop"));
        Assert.False(registry.Cancel("t1", "owner_cancel"));
        Assert.Equal(0, registry.CancelAll("assistant_stop"));

        Assert.True(token.IsCancellationRequested);
        Assert.Equal("emergency_stop", registry.GetReason("t1"));
    }

    [Fact]
    public void Unregister_ForgetsTask_AndLaterCancelReturnsFalse()
    {
        var registry = new CodingTaskCancellationRegistry(new CapabilityEmergencyStop());
        var token = registry.Register("t1");

        registry.Unregister("t1");
        registry.Unregister("t1");

        Assert.False(registry.Cancel("t1", "owner_cancel"));
        Assert.Equal(0, registry.CancelAll("assistant_stop"));
        Assert.False(token.IsCancellationRequested);
        Assert.Null(registry.GetReason("t1"));
    }

    [Fact]
    public void Register_DuplicateTaskId_Throws()
    {
        var registry = new CodingTaskCancellationRegistry(new CapabilityEmergencyStop());
        registry.Register("t1");

        Assert.Throws<InvalidOperationException>(() => registry.Register("t1"));
    }

    [Fact]
    public void EmergencyStop_Engage_CancelsRegisteredTasks_WithEmergencyStopReason()
    {
        var stop = new CapabilityEmergencyStop();
        var registry = new CodingTaskCancellationRegistry(stop);
        var token = registry.Register("t1");

        stop.Engage();

        Assert.True(token.IsCancellationRequested);
        Assert.Equal("emergency_stop", registry.GetReason("t1"));
    }

    [Fact]
    public void EmergencyStop_Reset_DoesNotCancelTasks()
    {
        var stop = new CapabilityEmergencyStop();
        var registry = new CodingTaskCancellationRegistry(stop);
        stop.Engage();
        stop.Reset();

        var token = registry.Register("t1");

        Assert.False(token.IsCancellationRequested);
    }

    [Fact]
    public void Register_WhileEmergencyStopActive_ReturnsAlreadyCancelledToken()
    {
        var stop = new CapabilityEmergencyStop();
        var registry = new CodingTaskCancellationRegistry(stop);
        stop.Engage();

        var token = registry.Register("late");

        Assert.True(token.IsCancellationRequested);
        Assert.Equal("emergency_stop", registry.GetReason("late"));
    }

    [Fact]
    public async Task EngageWhileTasksRegister_NeverLeavesARegisteredTaskUncancelled()
    {
        for (var round = 0; round < 50; round++)
        {
            var stop = new CapabilityEmergencyStop();
            var registry = new CodingTaskCancellationRegistry(stop);
            using var gate = new ManualResetEventSlim(false);
            var tokens = new CancellationToken[64];

            var registrars = Enumerable.Range(0, tokens.Length).Select(i => Task.Run(() =>
            {
                gate.Wait();
                tokens[i] = registry.Register($"t{i}");
            })).ToArray();
            var engager = Task.Run(() =>
            {
                gate.Wait();
                stop.Engage();
            });

            gate.Set();
            await Task.WhenAll(registrars.Append(engager));

            Assert.All(tokens, t => Assert.True(t.IsCancellationRequested));
        }
    }

    [Fact]
    public void CancelAll_ThrowingCallback_StillCancelsEveryTaskAndDoesNotThrow()
    {
        var registry = new CodingTaskCancellationRegistry(new CapabilityEmergencyStop());
        var first = registry.Register("t1");
        var second = registry.Register("t2");
        first.Register(() => throw new InvalidOperationException("boom"));

        var cancelled = registry.CancelAll("assistant_stop");

        Assert.Equal(2, cancelled);
        Assert.True(first.IsCancellationRequested);
        Assert.True(second.IsCancellationRequested);
    }

    [Fact]
    public void EmergencyStop_EngagedThenResetBeforeRegistryHandlerRuns_DoesNotOverCancel()
    {
        var stop = new CapabilityEmergencyStop();
        // Subscribed before the registry, so it runs first and undoes the Engage: the registry's
        // handler then sees a stale "engaged" notification and must re-check the live flag.
        stop.Changed += engaged =>
        {
            if (engaged)
                stop.Reset();
        };
        var registry = new CodingTaskCancellationRegistry(stop);
        var token = registry.Register("t1");

        stop.Engage();

        Assert.False(stop.IsActive);
        Assert.False(token.IsCancellationRequested);
        Assert.Null(registry.GetReason("t1"));
    }

    [Fact]
    public async Task AssistantStop_KillsTrackedProcesses_EvenWhenACancellationCallbackBlocks()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-codingtask-killfirst-" + Guid.NewGuid().ToString("N"));
        using var release = new ManualResetEventSlim(false);
        Process? child = null;
        try
        {
            using (var provider = new ServiceCollection()
                .AddRyzhukAssistantCore(root, missionsRootOverride: Path.Combine(root, "missions"))
                .BuildServiceProvider())
            {
                var assistant = provider.GetRequiredService<AssistantService>();
                var registry = provider.GetRequiredService<CodingTaskCancellationRegistry>();
                var processes = provider.GetRequiredService<RunningProcessRegistry>();

                child = StartSleepingChild();
                processes.Register(child, "test");
                registry.Register("task-1").Register(() => release.Wait(TimeSpan.FromSeconds(30)));

                Assert.False(assistant.Start(OwnerOrigin, "c").Conflict);
                var stopTask = Task.Run(() => assistant.Stop(OwnerOrigin, "c"));

                // The callback blocks CancelAll; the process must already be gone anyway.
                Assert.True(child.WaitForExit(TimeSpan.FromSeconds(20)), "tracked process was not killed while a cancellation callback blocked");
                Assert.False(stopTask.IsCompleted);

                release.Set();
                var result = await stopTask;
                Assert.False(result.Conflict);
            }
        }
        finally
        {
            release.Set();
            if (child is { HasExited: false })
                child.Kill(entireProcessTree: true);
            child?.Dispose();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
            {
                try
                {
                    TestDirectories.DeleteRecursive(root);
                }
                catch (IOException)
                {
                    // Best-effort temp cleanup.
                }
            }
        }
    }

    private static Process StartSleepingChild()
    {
        var startInfo = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("powershell.exe")
            : new ProcessStartInfo("sleep");
        if (OperatingSystem.IsWindows())
        {
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-NonInteractive");
            startInfo.ArgumentList.Add("-Command");
            startInfo.ArgumentList.Add("Start-Sleep -Seconds 120");
        }
        else
        {
            startInfo.ArgumentList.Add("120");
        }

        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        return Process.Start(startInfo) ?? throw new InvalidOperationException("child process did not start");
    }

    [Fact]
    public void AssistantStop_CancelsRegisteredCodingTask()
    {
        WithAssistant((assistant, registry) =>
        {
            var token = registry.Register("task-1");

            Assert.False(assistant.Start(OwnerOrigin, "c").Conflict);
            Assert.False(token.IsCancellationRequested);

            var result = assistant.Stop(OwnerOrigin, "c");

            Assert.False(result.Conflict);
            Assert.True(token.IsCancellationRequested);
            Assert.Equal("assistant_stop", registry.GetReason("task-1"));
        });
    }

    [Fact]
    public void AssistantPause_CancelsRegisteredCodingTask_WithItsOwnReason()
    {
        // Pause used to leave a running coding task untouched: the agent kept working while the owner believed it was paused.
        WithAssistant((assistant, registry) =>
        {
            var token = registry.Register("task-1");
            Assert.False(assistant.Start(OwnerOrigin, "c").Conflict);
            Assert.False(token.IsCancellationRequested);

            var result = assistant.Pause(OwnerOrigin, "c");

            Assert.False(result.Conflict);
            Assert.True(token.IsCancellationRequested);
            Assert.Equal("assistant_paused", registry.GetReason("task-1"));
        });
    }

    [Fact]
    public void AutonomyEmergencyStop_CancelsRegisteredCodingTask_WithTheEmergencyStopReason()
    {
        // Entering the emergency-stop autonomy mode cancels with the emergency-stop reason, not the plain "assistant_stop".
        WithAssistant((assistant, registry) =>
        {
            var token = registry.Register("task-1");
            Assert.False(assistant.Start(OwnerOrigin, "c").Conflict);

            var result = assistant.PatchConfig(new ConfigPatch { AutonomyMode = AutonomyMode.EmergencyStop }, OwnerOrigin, "c");

            Assert.Equal(PolicyOutcome.Allow, result.Decision?.Decision);
            Assert.True(token.IsCancellationRequested);
            Assert.Equal(CodingTaskCancellationRegistry.EmergencyStopReason, registry.GetReason("task-1"));
        });
    }

    private static void WithAssistant(Action<AssistantService, CodingTaskCancellationRegistry> body)
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-codingtask-stop-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var provider = new ServiceCollection()
                .AddRyzhukAssistantCore(root, missionsRootOverride: Path.Combine(root, "missions"))
                .BuildServiceProvider();
            body(provider.GetRequiredService<AssistantService>(), provider.GetRequiredService<CodingTaskCancellationRegistry>());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
            {
                try
                {
                    TestDirectories.DeleteRecursive(root);
                }
                catch (IOException)
                {
                    // Best-effort temp cleanup: a lingering handle must not fail the test.
                }
            }
        }
    }
}
