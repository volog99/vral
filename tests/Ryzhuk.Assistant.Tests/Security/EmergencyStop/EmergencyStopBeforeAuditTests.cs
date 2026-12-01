using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Snapshots;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.EmergencyStop;

/// <summary>
/// TRAYSTOP2 / DEC-054: entering the emergency stop sets the flag and stops running work BEFORE its audit records are written (named
/// exception to "side effect before its audit"); every other action stays audit-first. Production defaults, in-process host, real ledger.
/// </summary>
[Trait("Category", "Slow")]
public sealed class EmergencyStopBeforeAuditTests : IDisposable
{
    private const string StopRoute = "/v1/assistant/emergency-stop";
    // The budget proves the answer did not wait for any slowed audit write: each one sleeps SlowStopAuditLedger.DefaultDelay,
    // so an answer under one write's delay cannot have awaited one, and the 3-write window still overlaps the exit that follows.
    // A fixed 1 s failed on a loaded GitHub runner at 1176 ms (2026-12-01) without any write being awaited.
    private static readonly TimeSpan AnswerBudget = SlowStopAuditLedger.DefaultDelay;
    private static readonly TimeSpan PollDeadline = TimeSpan.FromSeconds(60);
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli);
    private readonly List<string> _roots = [];

    public void Dispose()
    {
        foreach (var root in _roots)
        {
            TestDirectories.DeleteRecursive(root);
        }
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _errors = new();

        public IReadOnlyCollection<string> Errors => _errors;

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, _errors);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(string category, System.Collections.Concurrent.ConcurrentQueue<string> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (logLevel >= LogLevel.Error)
                {
                    sink.Enqueue(category + ": " + formatter(state, exception));
                }
            }
        }
    }

    private async Task<(OwnerApiHost Host, SlowStopAuditLedger Ledger, CapturingLoggerProvider Logs)> StartAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-stopfirst-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        _roots.Add(root);
        _roots.Add(root + "-work");
        SlowStopAuditLedger? ledger = null;
        var logs = new CapturingLoggerProvider();
        var host = await OwnerApiHost.StartAsync(root, services =>
        {
            services.RemoveAll<AuditLedger>();
            services.AddSingleton<AuditLedger>(sp => ledger = SlowStopAuditLedger.Create(sp));
            services.AddSingleton<ILoggerProvider>(logs);
        });
        // The ledger is built lazily by the first service that needs it; the host start has resolved it.
        ledger ??= (SlowStopAuditLedger)host.Services.GetRequiredService<AuditLedger>();
        return (host, ledger, logs);
    }

    private static async Task<bool> ActiveAsync(OwnerApiHost host)
    {
        var (status, body) = await host.CallAsync(HttpMethod.Get, StopRoute);
        Assert.Equal(200, status);
        return body.GetProperty("active").GetBoolean();
    }

    private static List<string> Actions(OwnerApiHost host) =>
        host.Services.GetRequiredService<AuditLedger>().ReadAll().Select(r => r.Action).ToList();

    private static void WaitUntil(Func<bool> condition, Func<string> describe)
    {
        var deadline = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(deadline.Elapsed < PollDeadline, "condition not reached in time: " + describe());
            Thread.Sleep(20);
        }
    }

    private static int IndexOf(List<string> actions, string action, int from = 0) => actions.FindIndex(from, a => a == action);

    [Fact]
    public async Task EmergencyStop_EngagesBeforeSlowAudit()
    {
        var (host, ledger, _) = await StartAsync();
        await using var _ = host;
        Assert.Equal(200, (await host.CallAsync(HttpMethod.Get, "/v1/assistant/status")).Status); // warm host, like a tray that already polled
        ledger.Armed = true;

        var clock = Stopwatch.StartNew();
        var (status, body) = await host.CallAsync(HttpMethod.Post, StopRoute);
        var answered = clock.Elapsed;

        Assert.Equal(200, status);
        Assert.True(body.GetProperty("active").GetBoolean());
        Assert.True(answered < AnswerBudget, $"POST /emergency-stop answered after {answered.TotalMilliseconds:F0} ms; three audit writes of {ledger.Delay.TotalSeconds:F0} s each must not delay it");
        Assert.True(await ActiveAsync(host), "GET /emergency-stop must say active right away");
        Assert.True(host.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
        Assert.DoesNotContain("autonomy.mode_change", Actions(host)); // the last record is still pending behind the slow writes

        WaitUntil(() => Actions(host).Contains("autonomy.mode_change"), () => string.Join(",", Actions(host)));
        var actions = Actions(host);
        var version = IndexOf(actions, "policy.version_created");
        var killed = IndexOf(actions, "processes_killed");
        var modeChange = IndexOf(actions, "autonomy.mode_change");
        Assert.True(version >= 0 && version < killed && killed < modeChange, $"audit order was: {string.Join(",", actions)}");
    }

    [Fact]
    public async Task EmergencyStop_AuditFails_StaysStopped()
    {
        var (host, _, logs) = await StartAsync();
        await using var _ = host;
        var cancellation = host.Services.GetRequiredService<CodingTaskCancellationRegistry>();
        var token = cancellation.Register("traystop2-task");
        var service = host.Services.GetRequiredService<AssistantService>();
        host.BreakAuditLedger();

        var failure = Record.Exception(() => service.EngageEmergencyStop(Owner, "corr-audit-broken"));

        Assert.Null(failure);
        Assert.True(host.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
        Assert.Equal(AutonomyMode.EmergencyStop, service.GetConfig().AutonomyMode);
        Assert.True(token.IsCancellationRequested, "the running coding task must be cancelled by the stop");
        Assert.Equal(CodingTaskCancellationRegistry.EmergencyStopReason, cancellation.GetReason("traystop2-task"));
        var stored = host.Services.GetRequiredService<SqliteAssistantStore>().LoadRuntimeState();
        Assert.Equal(AutonomyMode.EmergencyStop, stored?.Mode);
        WaitUntil(() => logs.Errors.Any(e => e.Contains("Emergency stop", StringComparison.Ordinal)), () => "no error logged; got: " + string.Join(" | ", logs.Errors));
        Assert.True(await ActiveAsync(host));
    }

    [Fact]
    public async Task EmergencyStop_ThenResume_OrderPreserved()
    {
        var (host, ledger, _) = await StartAsync();
        await using var _ = host;
        Assert.Equal(200, (await host.CallAsync(HttpMethod.Get, "/v1/assistant/status")).Status);
        ledger.Armed = true;

        var clock = Stopwatch.StartNew();
        var (stopStatus, _) = await host.CallAsync(HttpMethod.Post, StopRoute);
        var answered = clock.Elapsed;
        Assert.Equal(200, stopStatus);
        Assert.True(answered < AnswerBudget, $"POST /emergency-stop answered after {answered.TotalMilliseconds:F0} ms, so the resume below would not overlap the pending audit writes");
        var store = host.Services.GetRequiredService<SqliteAssistantStore>();
        Assert.Equal(AutonomyMode.EmergencyStop, store.LoadRuntimeState()?.Mode); // persisted before the answer, so a resume can never overtake it

        var (resumeStatus, resumeBody) = await host.CallAsync(HttpMethod.Delete, StopRoute);

        Assert.Equal(200, resumeStatus);
        Assert.False(resumeBody.GetProperty("active").GetBoolean());
        Assert.False(host.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
        Assert.NotEqual(AutonomyMode.EmergencyStop, store.LoadRuntimeState()?.Mode);
        WaitUntil(() => Actions(host).Count(a => a == "autonomy.mode_change") >= 2, () => string.Join(",", Actions(host)));
        var actions = Actions(host);
        var firstVersion = IndexOf(actions, "policy.version_created");
        var killed = IndexOf(actions, "processes_killed");
        var stopModeChange = IndexOf(actions, "autonomy.mode_change");
        var resumeDecision = IndexOf(actions, "resume");
        Assert.True(firstVersion >= 0 && firstVersion < killed && killed < stopModeChange, $"stop records out of order: {string.Join(",", actions)}");
        Assert.True(resumeDecision > stopModeChange, $"the resume was recorded before the stop finished: {string.Join(",", actions)}");
    }

    [Fact]
    public async Task OtherActions_StayAuditFirst()
    {
        var (host, _, _) = await StartAsync();
        await using var _ = host;
        var service = host.Services.GetRequiredService<AssistantService>();
        Assert.False(service.Start(Owner, "corr-start").Conflict);
        var presenceBefore = service.GetConfig().PresenceMode;
        var stateBefore = service.GetStatus().State;
        host.BreakAuditLedger();

        Assert.ThrowsAny<Exception>(() => service.PatchConfig(new ConfigPatch { PresenceMode = "focus" }, Owner, "corr-patch"));
        Assert.ThrowsAny<Exception>(() => service.Pause(Owner, "corr-pause"));

        Assert.Equal(presenceBefore, service.GetConfig().PresenceMode);
        Assert.Equal(stateBefore, service.GetStatus().State);
        Assert.False(host.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
    }

    [Fact]
    public async Task EmergencyStop_ConcurrentCallers_RecordedOnce()
    {
        var (host, _, _) = await StartAsync();
        await using var _ = host;
        var service = host.Services.GetRequiredService<AssistantService>();
        using var start = new ManualResetEventSlim(false);
        var callers = Enumerable.Range(0, 16)
            .Select(i => Task.Run(() =>
            {
                start.Wait();
                service.EngageEmergencyStop(Owner, "corr-concurrent-" + i);
            }))
            .ToList();

        start.Set();
        var failures = (await Task.WhenAll(callers.Select(async c =>
        {
            try
            {
                await c;
                return null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        }))).OfType<Exception>().ToList();

        Assert.Empty(failures);
        Assert.True(service.WaitForDeferredStopWrites(PollDeadline), "deferred stop writes did not finish");
        var actions = Actions(host);
        Assert.Equal(1, actions.Count(a => a == "processes_killed"));
        Assert.Equal(1, actions.Count(a => a == "policy.version_created"));
        Assert.Equal(1, actions.Count(a => a == "autonomy.mode_change"));
        Assert.True(host.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
    }

    private static readonly TimeSpan ShortLeaveWait = TimeSpan.FromMilliseconds(400);
    private const string ConfigRoute = "/v1/assistant/config";
    private const string ResumeRoute = "/v1/assistant/resume";

    /// <summary>The stop batch (version, killed, mode change) is complete and entirely before the records of the exit (second version, second mode change).</summary>
    private static void AssertStopRecordsBeforeExit(List<string> actions)
    {
        var firstVersion = IndexOf(actions, "policy.version_created");
        var killed = IndexOf(actions, "processes_killed");
        var stopModeChange = IndexOf(actions, "autonomy.mode_change");
        var exitVersion = IndexOf(actions, "policy.version_created", firstVersion + 1);
        var exitModeChange = IndexOf(actions, "autonomy.mode_change", stopModeChange + 1);
        var order = "audit order was: " + string.Join(",", actions);
        Assert.True(firstVersion >= 0 && firstVersion < killed && killed < stopModeChange, order);
        Assert.True(exitVersion > stopModeChange, order);
        Assert.True(exitModeChange > exitVersion, order);
    }

    private static async Task StopWithSlowLedgerAsync(OwnerApiHost host, SlowStopAuditLedger ledger)
    {
        Assert.Equal(200, (await host.CallAsync(HttpMethod.Get, "/v1/assistant/status")).Status);
        ledger.Armed = true;
        var clock = Stopwatch.StartNew();
        var (status, _) = await host.CallAsync(HttpMethod.Post, StopRoute);
        Assert.Equal(200, status);
        Assert.True(clock.Elapsed < AnswerBudget, $"POST /emergency-stop answered after {clock.Elapsed.TotalMilliseconds:F0} ms; the exit below would not overlap the pending writes");
    }

    [Fact]
    public async Task EmergencyStop_ThenPatchConfigLeave_OrderPreserved()
    {
        var (host, ledger, _) = await StartAsync();
        await using var _ = host;
        await StopWithSlowLedgerAsync(host, ledger);

        var (status, _) = await host.CallAsync(HttpMethod.Patch, ConfigRoute, new { autonomy_mode = "supervised" });

        Assert.Equal(200, status);
        Assert.False(host.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
        WaitUntil(() => Actions(host).Count(a => a == "autonomy.mode_change") >= 2, () => string.Join(",", Actions(host)));
        AssertStopRecordsBeforeExit(Actions(host));
    }

    [Fact]
    public async Task EmergencyStop_ThenPostResume_OrderPreserved()
    {
        var (host, ledger, _) = await StartAsync();
        await using var _ = host;
        await StopWithSlowLedgerAsync(host, ledger);

        var (status, _) = await host.CallAsync(HttpMethod.Post, ResumeRoute);

        Assert.Equal(200, status);
        Assert.False(host.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
        WaitUntil(() => Actions(host).Count(a => a == "autonomy.mode_change") >= 2, () => string.Join(",", Actions(host)));
        var actions = Actions(host);
        AssertStopRecordsBeforeExit(actions);
        var stopModeChange = IndexOf(actions, "autonomy.mode_change");
        Assert.True(IndexOf(actions, "resume") > stopModeChange, $"the resume was recorded before the stop finished: {string.Join(",", actions)}");
    }

    [Fact]
    public async Task EmergencyStop_ThenSnapshotRestore_OrderPreserved()
    {
        var (host, ledger, _) = await StartAsync();
        await using var _ = host;
        var snapshot = await host.Services.GetRequiredService<SnapshotService>().CreateAsync("full", automatic: false); // taken outside the stop: restoring it leaves the stop
        await StopWithSlowLedgerAsync(host, ledger);

        var (status, body) = await host.CallAsync(HttpMethod.Post, "/v1/assistant/rollback/" + snapshot.Id);

        Assert.True(status == 200, $"rollback answered {status}: {body}");
        Assert.False(host.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
        // A restore records its own policy version but no autonomy.mode_change: the stop's whole batch must still come first.
        WaitUntil(() => Actions(host).Count(a => a == "policy.version_created") >= 2 && Actions(host).Contains("autonomy.mode_change"), () => string.Join(",", Actions(host)));
        var actions = Actions(host);
        var firstVersion = IndexOf(actions, "policy.version_created");
        var killed = IndexOf(actions, "processes_killed");
        var stopModeChange = IndexOf(actions, "autonomy.mode_change");
        var restoreVersion = IndexOf(actions, "policy.version_created", firstVersion + 1);
        var order = "audit order was: " + string.Join(",", actions);
        Assert.True(firstVersion >= 0 && firstVersion < killed && killed < stopModeChange, order);
        Assert.True(restoreVersion > stopModeChange, order);
    }

    [Fact]
    public async Task EmergencyStop_SnapshotRestoreTimeout_FailsClosed()
    {
        var (host, ledger, _) = await StartAsync();
        await using var _ = host;
        var service = host.Services.GetRequiredService<AssistantService>();
        var models = host.Services.GetRequiredService<ModelRegistry>();
        var snapshot = await host.Services.GetRequiredService<SnapshotService>().CreateAsync("full", automatic: false);
        // Created after the snapshot: a restore would delete it (models are restored right after the config), so it proves "nothing restored".
        models.ApplyCreate(new ModelCreateRequest { Id = "m-after-snapshot", Provider = ModelProvider.Ollama, Role = ModelRole.Coder, BaseUrl = "http://127.0.0.1:1" });
        var toolsBefore = JsonSerializer.Serialize(host.Services.GetRequiredService<ToolRegistry>().List(), RyzhukJson.Options);
        var serversBefore = JsonSerializer.Serialize(host.Services.GetRequiredService<McpServerRegistry>().List(), RyzhukJson.Options);
        service.DeferredStopWritesWait = ShortLeaveWait;
        using var hold = new ManualResetEventSlim(false);
        ledger.Hold = hold;
        await StopWithSlowLedgerAsync(host, ledger);

        var (status, body) = await host.CallAsync(HttpMethod.Post, "/v1/assistant/rollback/" + snapshot.Id);

        Assert.True(status == 409, $"rollback answered {status}: {body}");
        Assert.Equal("emergency_stop_audit_pending", body.GetProperty("error").GetString());
        Assert.True(await ActiveAsync(host), "a refused restore must leave the stop in force");
        Assert.True(host.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
        Assert.Equal(AutonomyMode.EmergencyStop, service.GetConfig().AutonomyMode);
        Assert.NotNull(models.Get("m-after-snapshot"));
        Assert.Equal(toolsBefore, JsonSerializer.Serialize(host.Services.GetRequiredService<ToolRegistry>().List(), RyzhukJson.Options));
        Assert.Equal(serversBefore, JsonSerializer.Serialize(host.Services.GetRequiredService<McpServerRegistry>().List(), RyzhukJson.Options));
        hold.Set();
        WaitUntil(() => Actions(host).Any(a => a.StartsWith("emergency_stop.leave_refused", StringComparison.Ordinal)), () => string.Join(",", Actions(host)));
        Assert.Equal(1, Actions(host).Count(a => a == "autonomy.mode_change")); // only the stop's own mode change: the restore was not recorded
    }

    [Fact]
    public async Task EmergencyStop_ThenApprovedConfigPatch_OrderPreserved()
    {
        var (host, ledger, _) = await StartAsync();
        await using var _ = host;
        await StopWithSlowLedgerAsync(host, ledger);
        var service = host.Services.GetRequiredService<AssistantService>();
        var approvals = host.Services.GetRequiredService<ApprovalsService>();
        var item = approvals.Enqueue(
            ApprovalKind.Approval, "config:current", CanonicalJson.Sha256Hex(service.GetConfig()), "assistant", "test", "config.patch",
            JsonSerializer.Serialize(new ConfigPatch { AutonomyMode = AutonomyMode.Supervised }, RyzhukJson.Options), snapshotRequired: false);

        var result = await approvals.ApproveAsync(item.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
        Assert.False(host.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
        WaitUntil(() => Actions(host).Count(a => a == "autonomy.mode_change") >= 2, () => string.Join(",", Actions(host)));
        AssertStopRecordsBeforeExit(Actions(host));
    }

    [Fact]
    public async Task EmergencyStop_LeaveTimeout_FailsClosed()
    {
        var (host, ledger, _) = await StartAsync();
        await using var _ = host;
        var service = host.Services.GetRequiredService<AssistantService>();
        service.DeferredStopWritesWait = ShortLeaveWait;
        using var hold = new ManualResetEventSlim(false);
        ledger.Hold = hold;
        await StopWithSlowLedgerAsync(host, ledger);

        var (resumeStatus, _) = await host.CallAsync(HttpMethod.Delete, StopRoute);
        var (patchStatus, _) = await host.CallAsync(HttpMethod.Patch, ConfigRoute, new { autonomy_mode = "supervised" });
        var (postResumeStatus, _) = await host.CallAsync(HttpMethod.Post, ResumeRoute); // the lifecycle route leaves the stop through RunLifecycle, not RunLifecycleLocked

        Assert.Equal(409, resumeStatus);
        Assert.Equal(409, patchStatus);
        Assert.Equal(409, postResumeStatus);
        Assert.True(await ActiveAsync(host), "a refused exit must leave the stop in force");
        Assert.True(host.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
        Assert.Equal(AutonomyMode.EmergencyStop, service.GetConfig().AutonomyMode);
        hold.Set();
        WaitUntil(() => Actions(host).Any(a => a.StartsWith("emergency_stop.leave_refused", StringComparison.Ordinal)), () => string.Join(",", Actions(host)));
        Assert.Equal(1, Actions(host).Count(a => a == "autonomy.mode_change")); // only the stop's own mode change: no exit was recorded
        service.DeferredStopWritesWait = TimeSpan.FromSeconds(60);
        Assert.Equal(200, (await host.CallAsync(HttpMethod.Delete, StopRoute)).Status); // once the ledger recovers the exit works
    }

    [Fact]
    public async Task EmergencyStop_LeaveWait_DoesNotHoldLock()
    {
        var (host, ledger, _) = await StartAsync();
        await using var _ = host;
        var service = host.Services.GetRequiredService<AssistantService>();
        service.DeferredStopWritesWait = PollDeadline;
        using var hold = new ManualResetEventSlim(false);
        ledger.Hold = hold;
        await StopWithSlowLedgerAsync(host, ledger);

        var leave = Task.Run(() => host.CallAsync(HttpMethod.Delete, StopRoute));
        WaitUntil(() => service.DeferredStopWaiters > 0, () => "the exit never started waiting for the stop records");
        var clock = Stopwatch.StartNew();
        var (statusCode, _) = await host.CallAsync(HttpMethod.Get, "/v1/assistant/status");
        var answered = clock.Elapsed;
        var stillWaiting = !leave.IsCompleted;
        hold.Set();

        Assert.Equal(200, statusCode);
        Assert.True(stillWaiting, "the exit finished before the status call: the test did not overlap the wait");
        Assert.True(answered < AnswerBudget, $"GET /status answered after {answered.TotalMilliseconds:F0} ms while an exit was waiting: the wait holds the service lock");
        Assert.Equal(200, (await leave).Status);
    }

    [Fact]
    public async Task EmergencyStop_Dispose_DrainsPendingAudit()
    {
        var (host, ledger, _) = await StartAsync();
        var auditPath = host.Services.GetRequiredService<AssistantDataPaths>().AuditLogPath;
        await StopWithSlowLedgerAsync(host, ledger);
        Assert.DoesNotContain("autonomy.mode_change", Actions(host)); // still pending behind the slow writes

        await host.DisposeAsync();

        var written = TestDirectories.ReadSharedLines(auditPath);
        foreach (var action in new[] { "policy.version_created", "processes_killed", "autonomy.mode_change" })
        {
            Assert.True(written.Any(l => l.Contains("\"" + action + "\"", StringComparison.Ordinal)), $"{action} was not written when the host finished disposing");
        }
    }
}
