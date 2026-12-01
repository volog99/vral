using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.OwnerRequests;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.OwnerRequests;

/// <summary>FIX-047a2: blocker tickets against the REAL <see cref="MissionServicePauser"/> and <see cref="MissionService"/> (store, queue and stop registry are real).</summary>
public sealed class MissionServicePauserTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 19, 9, 0, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-pauser-" + Guid.NewGuid().ToString("n"));
    private readonly MissionStore _missionStore;
    private readonly MissionService _missions;
    private readonly MissionCancellationRegistry _registry = new();
    private readonly OwnerRequestService _service;
    private readonly TestClock _clock = new(T0);
    private int _seq;

    public MissionServicePauserTests()
    {
        Directory.CreateDirectory(_root);
        var paths = new AssistantDataPaths(_root);
        var audit = new AuditLedger(paths);
        _missionStore = new MissionStore(paths);
        _missions = new MissionService(_missionStore, audit, new SqliteMissionQueue(paths), _registry, new CommandAllowlistProvider(paths), null!, new MissionLimitsStore(paths), _clock, new CapabilityEmergencyStop());
        _service = new OwnerRequestService(new OwnerRequestStore(paths), audit, _clock, new MissionServicePauser(_missions), new NullMemory());
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private string Seed(MissionStatus status, string? pauseReason = null)
    {
        var id = "m-" + (++_seq).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _missionStore.Save(new MissionRecord
        {
            Id = id,
            Goal = "pauser tests",
            WorkingFolder = Path.Combine(_root, "wf"),
            Branch = "rz/test",
            BudgetCapEur = 1m,
            AcceptanceCriteria = [],
            Status = status,
            PauseReason = pauseReason,
            TranscriptJson = "[]",
            CreatedAt = T0.ToString("O"),
            UpdatedAt = T0.ToString("O"),
        });
        return id;
    }

    private OwnerRequest Ticket(string missionId, string what = "Captcha", int hours = 1) => _service.Open(
        new OwnerRequestInput("human_action", what, "Serve", ["Apri il sito"], 0, "Vantaggio", T0.AddHours(hours), "Si prosegue gratis", "captcha", missionId, null, null), OwnerRequestActors.Assistant);

    private async Task Resolve(OwnerRequest request, string outcome)
    {
        switch (outcome)
        {
            case "done":
                await _service.MarkDoneAsync(request.Id, null, OwnerRequestActors.Owner);
                break;
            case "expired":
                _clock.Advance(TimeSpan.FromHours(2));
                await _service.ExpireOverdueAsync();
                break;
            default:
                await _service.AnswerAsync(request.Id, outcome, null, OwnerRequestActors.Owner);
                break;
        }
    }

    public static TheoryData<string> Outcomes => ["done", "yes", "no", "partial", "expired"];

    [Fact]
    public void A_ticket_does_not_overwrite_a_pending_owner_pause_and_claims_no_pause()
    {
        var id = Seed(MissionStatus.Running);
        _missions.Pause(id, "pausa del proprietario");

        var ticket = Ticket(id);

        Assert.False(ticket.PausedMission);
        Assert.Equal((MissionStatus.Paused, "pausa del proprietario"), _missions.PendingStop(id));
    }

    [Fact]
    public async Task A_ticket_never_overwrites_a_pending_owner_cancel()
    {
        var id = Seed(MissionStatus.Running);
        await _missions.CancelAsync(id);

        var ticket = Ticket(id);

        Assert.False(ticket.PausedMission);
        Assert.Equal(MissionStatus.Cancelled, _missions.PendingStop(id)!.Value.Target);
    }

    [Fact]
    public async Task An_owner_pause_never_replaces_a_pending_owner_cancel()
    {
        var id = Seed(MissionStatus.Running);
        await _missions.CancelAsync(id);
        _missions.Pause(id, "pausa del proprietario");
        Assert.Equal(MissionStatus.Cancelled, _missions.PendingStop(id)!.Value.Target);
    }

    [Fact]
    public async Task An_owner_pause_on_a_ticket_paused_mission_takes_the_reason_so_the_ticket_cannot_resume_it()
    {
        var id = Seed(MissionStatus.Draft);
        var ticket = Ticket(id);
        Assert.True(ticket.PausedMission);
        Assert.StartsWith(OwnerRequestService.PauseReasonPrefix, _missionStore.Get(id)!.PauseReason, StringComparison.Ordinal);

        _missions.Pause(id, "pausa del proprietario");
        Assert.Equal("pausa del proprietario", _missionStore.Get(id)!.PauseReason);

        await _service.MarkDoneAsync(ticket.Id, null, OwnerRequestActors.Owner);
        Assert.Equal(MissionStatus.Paused, _missionStore.Get(id)!.Status);
    }

    [Theory]
    [MemberData(nameof(Outcomes))]
    public async Task An_owner_pause_without_a_reason_takes_over_a_ticket_pause_for_every_outcome(string outcome)
    {
        // The real endpoint calls Pause(id) with no reason.
        var id = Seed(MissionStatus.Draft);
        var ticket = Ticket(id);
        Assert.StartsWith(OwnerRequestService.PauseReasonPrefix, _missionStore.Get(id)!.PauseReason, StringComparison.Ordinal);

        _missions.Pause(id);
        Assert.Equal("messa in pausa dal proprietario", _missionStore.Get(id)!.PauseReason);

        await Resolve(ticket, outcome);

        Assert.Equal(MissionStatus.Paused, _missionStore.Get(id)!.Status);
        Assert.Equal("messa in pausa dal proprietario", _missionStore.Get(id)!.PauseReason);
    }

    [Theory]
    [MemberData(nameof(Outcomes))]
    public async Task Every_outcome_resumes_a_mission_the_ticket_paused(string outcome)
    {
        var id = Seed(MissionStatus.Draft);
        var ticket = Ticket(id);
        Assert.Equal(MissionStatus.Paused, _missionStore.Get(id)!.Status);

        await Resolve(ticket, outcome);

        Assert.Equal(MissionStatus.Running, _missionStore.Get(id)!.Status);
    }

    [Theory]
    [MemberData(nameof(Outcomes))]
    public async Task A_pending_ticket_pause_the_runner_has_not_applied_is_withdrawn_for_every_outcome(string outcome)
    {
        var id = Seed(MissionStatus.Running);
        var ticket = Ticket(id);
        Assert.True(ticket.PausedMission);

        await Resolve(ticket, outcome);

        Assert.Null(_missions.PendingStop(id));
        Assert.Equal(MissionStatus.Running, _missionStore.Get(id)!.Status);
    }

    [Theory]
    [MemberData(nameof(Outcomes))]
    public async Task A_mission_the_owner_paused_before_the_ticket_stays_paused(string outcome)
    {
        var id = Seed(MissionStatus.Paused, "pausa del proprietario");
        var ticket = Ticket(id);
        Assert.False(ticket.PausedMission);

        await Resolve(ticket, outcome);

        Assert.Equal(MissionStatus.Paused, _missionStore.Get(id)!.Status);
        Assert.Equal("pausa del proprietario", _missionStore.Get(id)!.PauseReason);
    }

    [Theory]
    [MemberData(nameof(Outcomes))]
    public async Task A_mission_the_owner_paused_after_the_ticket_stays_paused(string outcome)
    {
        var id = Seed(MissionStatus.Draft);
        var ticket = Ticket(id);
        _missions.Pause(id, "pausa del proprietario");

        await Resolve(ticket, outcome);

        Assert.Equal(MissionStatus.Paused, _missionStore.Get(id)!.Status);
    }

    [Theory]
    [MemberData(nameof(Outcomes))]
    public async Task A_mission_the_owner_cancelled_stays_cancelled(string outcome)
    {
        var id = Seed(MissionStatus.Draft);
        var ticket = Ticket(id);
        await _missions.CancelAsync(id);

        await Resolve(ticket, outcome);

        Assert.Equal(MissionStatus.Cancelled, _missionStore.Get(id)!.Status);
    }

    [Theory]
    [MemberData(nameof(Outcomes))]
    public async Task A_pending_owner_stop_replacing_the_ticket_pause_is_kept(string outcome)
    {
        var id = Seed(MissionStatus.Running);
        var ticket = Ticket(id);
        _missions.Pause(id, "pausa del proprietario");

        await Resolve(ticket, outcome);

        Assert.Equal((MissionStatus.Paused, "pausa del proprietario"), _missions.PendingStop(id));
    }

    [Theory]
    [MemberData(nameof(Outcomes))]
    public async Task A_second_open_blocker_keeps_the_mission_paused(string outcome)
    {
        var id = Seed(MissionStatus.Draft);
        var first = Ticket(id, "Primo");
        Ticket(id, "Secondo", hours: 10);

        await Resolve(first, outcome);

        Assert.Equal(MissionStatus.Paused, _missionStore.Get(id)!.Status);
    }

    [Fact]
    public async Task Resuming_reports_false_and_changes_nothing_when_the_owner_replaced_the_ticket_pause()
    {
        var pauser = new MissionServicePauser(_missions);
        var running = Seed(MissionStatus.Running);
        _missions.Pause(running, "pausa del proprietario");
        var paused = Seed(MissionStatus.Paused, "pausa del proprietario");

        Assert.False(await pauser.ResumeAsync(running, CancellationToken.None));
        Assert.False(await pauser.ResumeAsync(paused, CancellationToken.None));

        Assert.Equal((MissionStatus.Paused, "pausa del proprietario"), _missions.PendingStop(running));
        Assert.Equal(MissionStatus.Paused, _missionStore.Get(paused)!.Status);
    }

    [Fact]
    public async Task Resuming_reports_true_when_the_ticket_pause_was_withdrawn_or_the_mission_resumed()
    {
        var pauser = new MissionServicePauser(_missions);
        var running = Seed(MissionStatus.Running);
        Assert.True(pauser.Pause(running, OwnerRequestService.PauseReasonPrefix + "r1"));
        var paused = Seed(MissionStatus.Paused, OwnerRequestService.PauseReasonPrefix + "r2");

        Assert.True(await pauser.ResumeAsync(running, CancellationToken.None));
        Assert.True(await pauser.ResumeAsync(paused, CancellationToken.None));

        Assert.Null(_missions.PendingStop(running));
        Assert.Equal(MissionStatus.Running, _missionStore.Get(paused)!.Status);
    }

    [Fact]
    public async Task An_owner_takeover_queued_behind_a_busy_stop_gate_is_never_lost_to_a_stale_ticket_resume()
    {
        // The stop gate is held by an unrelated resume whose queue call blocks; the ticket resume of X has already read X and waits on the gate,
        // and the owner pause of X arrives meanwhile. Whatever order they then run in, the owner's pause must survive.
        var queue = new BlockingQueue();
        var missions = new MissionService(_missionStore, new AuditLedger(new AssistantDataPaths(_root)), queue, _registry, new CommandAllowlistProvider(new AssistantDataPaths(_root)), null!, new MissionLimitsStore(new AssistantDataPaths(_root)), _clock, new CapabilityEmergencyStop());
        var pauser = new MissionServicePauser(missions);
        var blocker = Seed(MissionStatus.Paused, OwnerRequestService.PauseReasonPrefix + "r0");
        var x = Seed(MissionStatus.Paused, OwnerRequestService.PauseReasonPrefix + "r1");

        var holdingGate = Task.Run(() => pauser.ResumeAsync(blocker, CancellationToken.None));
        Assert.True(await Task.WhenAny(queue.Entered.Task, Task.Delay(TimeSpan.FromSeconds(10))) == queue.Entered.Task);
        var staleResume = Task.Run(() => pauser.ResumeAsync(x, CancellationToken.None));
        WaitForGateWaiters(missions, 1, "the stale ticket resume queued behind the busy gate");
        var ownerPause = Task.Run(() => missions.Pause(x));
        WaitForGateWaiters(missions, 2, "the owner pause queued behind the stale resume");
        queue.Release.SetResult();
        await Task.WhenAll(holdingGate, staleResume, ownerPause).WaitAsync(TimeSpan.FromSeconds(20));

        var final = _missionStore.Get(x)!;
        var ownerReason = "messa in pausa dal proprietario";
        if (final.Status == MissionStatus.Paused)
        {
            Assert.Equal(ownerReason, final.PauseReason);
            Assert.False(await staleResume);
        }
        else
        {
            // The ticket resume won the gate first: the owner's pause then reaches a running mission as a pending stop.
            Assert.Equal((MissionStatus.Paused, ownerReason), missions.PendingStop(x));
        }
    }

    [Fact]
    public async Task A_conditional_resume_refuses_a_mission_whose_pause_is_no_longer_the_expected_one()
    {
        var owner = Seed(MissionStatus.Paused, "pausa del proprietario");
        var ticketPaused = Seed(MissionStatus.Paused, OwnerRequestService.PauseReasonPrefix + "r1");

        Assert.False(await _missions.TryResumeAsync(owner, OwnerRequestService.PauseReasonPrefix, CancellationToken.None));
        Assert.True(await _missions.TryResumeAsync(ticketPaused, OwnerRequestService.PauseReasonPrefix, CancellationToken.None));
        Assert.False(await _missions.TryResumeAsync(ticketPaused, OwnerRequestService.PauseReasonPrefix, CancellationToken.None));

        Assert.Equal(MissionStatus.Paused, _missionStore.Get(owner)!.Status);
        Assert.Equal(MissionStatus.Running, _missionStore.Get(ticketPaused)!.Status);
    }

    /// <summary>Waits until <paramref name="count"/> callers are queued behind the busy stop gate (a deadline is only the ceiling; the failure message carries the observed count).</summary>
    private static void WaitForGateWaiters(MissionService missions, int count, string what)
    {
        Assert.True(
            SpinWait.SpinUntil(() => missions.StopGateWaiters >= count, TimeSpan.FromSeconds(10)),
            $"Timed out waiting for {what}: gate held={missions.StopGateHeld}, waiters={missions.StopGateWaiters}, expected at least {count}.");
    }

    private sealed class BlockingQueue : IMissionQueue
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task EnqueueAsync(string missionId, CancellationToken ct)
        {
            Entered.TrySetResult();
            await Release.Task.ConfigureAwait(false);
        }

        public Task<MissionQueueItem?> DequeueAsync(CancellationToken ct) => Task.FromResult<MissionQueueItem?>(null);

        public Task CompleteAsync(string missionId, CancellationToken ct) => Task.CompletedTask;

        public Task<int> ReclaimLeasedAsync(CancellationToken ct) => Task.FromResult(0);
    }

    private sealed class NullMemory : IRequestMemorySink
    {
        public void RecordDecision(string text, string reason, string source)
        {
        }
    }
}
