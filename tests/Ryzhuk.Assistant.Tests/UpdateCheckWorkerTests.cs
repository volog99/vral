using System.Security.Cryptography;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Install;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK033FIXA: the automatic update round (stage, verify, apply) and its fail-closed paths.</summary>
public sealed class UpdateCheckWorkerTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "ryzhuk-update-check-" + Guid.NewGuid().ToString("N"));
    private readonly AssistantDataPaths _paths;
    private readonly string _feed;
    private readonly string _hashList;
    private readonly CapabilityEmergencyStop _stop = new();
    private readonly AssistantEventBus _events = new();
    private readonly CountingApplier _applier = new();
    private Func<int, AutonomyMode> _modeAtCheck = _ => AutonomyMode.Supervised;
    private Func<int, AssistantState> _stateAtCheck = _ => AssistantState.Online;
    private int _modeReads;

    public UpdateCheckWorkerTests()
    {
        _paths = new AssistantDataPaths(Path.Combine(_base, "data"));
        _feed = Path.Combine(_base, "feed");
        _hashList = Path.Combine(_base, "SHA256SUMS");
        Directory.CreateDirectory(_feed);
        var bytes = "package-1.2.0"u8.ToArray();
        File.WriteAllBytes(Path.Combine(_feed, "RyzhukAssistant-1.2.0-full.nupkg"), bytes);
        File.WriteAllText(_hashList, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() + "  RyzhukAssistant-1.2.0-full.nupkg\n");
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_base);

    private UpdateCheckWorker Worker(AuditLedger? audit = null, TimeProvider? time = null, UpdateSettings? settings = null)
    {
        var store = new UpdateSettingsStore(_paths);
        store.Save(settings ?? new UpdateSettings(FeedFolder: _feed, HashListPath: _hashList));
        return new UpdateCheckWorker(store, _paths, audit ?? new AuditLedger(_paths), _stop, ReadStatus, _events, _applier, time, currentVersion: "1.1.0");
    }

    private AssistantStatusDto ReadStatus()
    {
        var check = Interlocked.Increment(ref _modeReads);
        return new AssistantStatusDto { State = _stateAtCheck(check), AutonomyMode = _modeAtCheck(check) };
    }

    private int UpdateEvents() => _events.GetRecent().Count(e => e.Type == "rz.assistant.update_applied");

    [Fact]
    public async Task A_timer_tick_with_auto_on_applies_the_verified_package_once_and_publishes_the_event()
    {
        var clock = new ManualTimeProvider();
        using var worker = Worker(time: clock);
        await worker.StartAsync(CancellationToken.None);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!clock.Armed && DateTime.UtcNow < deadline) await Task.Yield();
        clock.Fire();
        while (_applier.Calls == 0 && DateTime.UtcNow < deadline) await Task.Yield();
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal(1, _applier.Calls);
        Assert.Equal(1, UpdateEvents());
        Assert.Equal("allowed", new AuditLedger(_paths).ReadAll().Single(r => r.Action == "install.update.check").Outcome);
    }

    [Fact]
    public void A_package_changed_after_stage_fails_verification_and_is_not_applied()
    {
        var result = Worker(audit: new TamperingAudit(_paths, _paths.UpdateStagingDirectory)).RunOnce();

        Assert.Equal("verify-failed", result.Reason);
        Assert.Equal(0, _applier.Calls);
        Assert.Equal(0, UpdateEvents());
        var verify = new AuditLedger(_paths).ReadAll().Single(r => r.Action == "install.update.verify");
        Assert.Equal(("denied", "hash-mismatch"), (verify.Outcome, verify.Reason));
    }

    [Theory]
    [InlineData(false, true, "update-auto-disabled")]
    [InlineData(true, false, "update-not-configured")]
    public void Auto_off_or_missing_feed_applies_nothing(bool auto, bool configured, string reason)
    {
        var result = Worker(settings: new UpdateSettings(auto, configured ? _feed : null, _hashList)).RunOnce();

        Assert.Equal((false, reason), (result.Applied, result.Reason));
        Assert.Equal(0, _applier.Calls);
    }

    [Fact]
    public void An_unreadable_update_json_applies_nothing()
    {
        var worker = Worker();
        File.WriteAllText(_paths.UpdateSettingsPath, "{ not json");

        Assert.Equal(UpdateSettingsStore.FileInvalidCode, worker.RunOnce().Reason);
        Assert.Equal(0, _applier.Calls);
    }

    [Fact]
    public void During_the_emergency_stop_a_round_applies_nothing()
    {
        _stop.Engage();

        Assert.Equal("autonomy-halted", Worker().RunOnce().Reason);
        Assert.Equal(0, _applier.Calls);
        Assert.False(Directory.Exists(_paths.UpdateStagingDirectory));
    }

    // Check 1 = before the round, 2 = after Stage, 3 = after VerifyStaged (right before the apply).
    [Theory]
    [InlineData(1, AutonomyMode.EmergencyStop)]
    [InlineData(2, AutonomyMode.EmergencyStop)]
    [InlineData(3, AutonomyMode.EmergencyStop)]
    [InlineData(1, AutonomyMode.Locked)]
    [InlineData(3, AutonomyMode.SafeMode)]
    public void A_halting_mode_at_any_check_of_the_round_applies_nothing(int check, AutonomyMode mode)
    {
        _modeAtCheck = n => n >= check ? mode : AutonomyMode.Supervised;

        Assert.Equal("autonomy-halted", Worker().RunOnce().Reason);
        Assert.Equal(0, _applier.Calls);
    }

    // TASK033FIXC: a pause means "no actions", so an update is blocked like the emergency stop (owner 2026-10-30).
    [Fact]
    public void While_paused_a_round_downloads_and_applies_nothing_and_is_recorded_as_blocked()
    {
        _stateAtCheck = _ => AssistantState.Paused;

        var result = Worker().RunOnce();

        Assert.Equal((false, CodingTaskErrors.AssistantPaused), (result.Applied, result.Reason));
        Assert.Equal(0, _applier.Calls);
        Assert.False(Directory.Exists(_paths.UpdateStagingDirectory));
        var check = new AuditLedger(_paths).ReadAll().Single(r => r.Action == "install.update.check");
        Assert.Equal(("denied", CodingTaskErrors.AssistantPaused), (check.Outcome, check.Reason));
    }

    // Check 2 = after Stage (download), 3 = after VerifyStaged (right before the apply).
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void A_pause_between_steps_stops_the_round_before_the_apply(int check)
    {
        _stateAtCheck = n => n >= check ? AssistantState.Paused : AssistantState.Online;

        Assert.Equal(CodingTaskErrors.AssistantPaused, Worker().RunOnce().Reason);
        Assert.Equal(0, _applier.Calls);
    }

    // The check right after Stage on its own: the staged package is tampered, so a skipped check surfaces as verify-failed.
    [Fact]
    public void A_pause_right_after_stage_stops_the_round_before_verify()
    {
        _stateAtCheck = n => n >= 2 ? AssistantState.Paused : AssistantState.Online;

        Assert.Equal(CodingTaskErrors.AssistantPaused, Worker(audit: new TamperingAudit(_paths, _paths.UpdateStagingDirectory)).RunOnce().Reason);
        Assert.Equal(0, _applier.Calls);
    }

    [Fact]
    public void An_unreadable_status_fails_closed_and_applies_nothing()
    {
        _modeAtCheck = _ => throw new InvalidOperationException("status unavailable");

        var result = Worker().RunOnce();

        Assert.Equal((false, "autonomy-halted"), (result.Applied, result.Reason));
        Assert.Equal(0, _applier.Calls);
        Assert.False(Directory.Exists(_paths.UpdateStagingDirectory));
    }

    // Regression guard (passes before and after TASK033FIXC): sandbox mode is not a halt, the round applies as today.
    [Fact]
    public void In_sandbox_mode_while_running_the_round_applies_as_today()
    {
        _modeAtCheck = _ => AutonomyMode.Sandbox;

        var result = Worker().RunOnce();

        Assert.Equal((true, "applied"), (result.Applied, result.Reason));
        Assert.Equal(1, _applier.Calls);
    }

    [Fact]
    public void A_failing_apply_audit_write_refuses_the_apply()
    {
        var result = Worker(audit: new FailingApplyAudit(_paths)).RunOnce();

        Assert.StartsWith("check-error", result.Reason);
        Assert.Equal(0, _applier.Calls);
    }

    [Fact]
    public void A_mistyped_auto_key_makes_update_json_invalid()
    {
        var worker = Worker();
        File.WriteAllText(_paths.UpdateSettingsPath, $$"""{"auto_update":false,"feed_folder":{{System.Text.Json.JsonSerializer.Serialize(_feed)}},"hash_list_path":{{System.Text.Json.JsonSerializer.Serialize(_hashList)}}}""");

        Assert.Equal(UpdateSettingsStore.FileInvalidCode, worker.RunOnce().Reason);
        Assert.Equal(0, _applier.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_failing_audit_ledger_is_an_outcome_not_an_exception(bool nonIoFailure)
    {
        var result = Worker(audit: new FailingAudit(_paths, nonIoFailure)).RunOnce();

        Assert.StartsWith("check-error", result.Reason);
        Assert.Equal(0, _applier.Calls);
    }

    internal sealed class CountingApplier : IUpdateApplier
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public UpdateApplyResult Apply(string verifiedStagedPath, string version)
        {
            Interlocked.Increment(ref _calls);
            return new UpdateApplyResult(true, "applied");
        }
    }

    /// <summary>Swaps the staged copy's bytes right after Stage hashed it (the audit write precedes the final move).</summary>
    private sealed class TamperingAudit(AssistantDataPaths paths, string staging) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            if (action == "install.update.stage" && outcome == "allowed")
            {
                foreach (var tmp in Directory.GetFiles(staging,".*.tmp"))
                {
                    File.WriteAllText(tmp, "swapped");
                }
            }

            return base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
        }
    }

    private sealed class FailingAudit(AssistantDataPaths paths, bool nonIoFailure) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw (nonIoFailure ? new InvalidOperationException("ledger corrupt") : new IOException("ledger unavailable"));
    }

    private sealed class FailingApplyAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            action == "install.update.apply" ? throw new IOException("ledger unavailable") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private volatile TimerCallback? _callback;
        private object? _state;

        public bool Armed => _callback is not null;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _state = state;
            _callback = callback;
            return new NoopTimer();
        }

        public void Fire() => _callback!(_state);

        private sealed class NoopTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
