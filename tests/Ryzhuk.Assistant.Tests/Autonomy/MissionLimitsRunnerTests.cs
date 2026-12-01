using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Storage;
using System.Diagnostics;
using Xunit;
using static Ryzhuk.Assistant.Tests.Autonomy.MissionLimitsTestSupport;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>
/// TASK-044b1: the engine enforces the level 4 limits. Missions are seeded straight into the real store and run by the real
/// <see cref="MissionRunner"/> from the real DI container (built, not started); a limit is checked BEFORE a step, so no model
/// call, tool or git is needed and any step that did run would show as a changed step count or a chat_error step.
/// </summary>
[Trait("Category", "Slow")]
public sealed class MissionLimitsRunnerTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 10, 16, 12, 0, 0, TimeSpan.Zero);

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-mission-limits-run-" + Guid.NewGuid().ToString("n"));
    private readonly MutableClock _clock = new(Start);
    private WebApplication _app = null!;
    private FakeRyzhukOsAdapterServer _model = null!;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_dataRoot);
        const string peerToken = "test-peer-token-mission-limits";
        TestPeerToken.Write(Path.Combine(_dataRoot, "ryzhuk_os_peer.token"), peerToken);
        _model = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        // The real DI container with the clock and the model channel replaced: the chat call goes to the in-process fake.
        _app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services =>
            {
                services.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock));
                services.Replace(ServiceDescriptor.Singleton(sp => new RyzhukOsAdapterClient(
                    sp.GetRequiredService<RyzhukOsPeerTokenStore>(),
                    sp.GetRequiredService<RyzhukOsReachabilityTracker>(),
                    new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan },
                    baseUrl: _model.BaseUrl)));
            });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _app.DisposeAsync();
        _model.Dispose();
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private T Service<T>() where T : notnull => _app.Services.GetRequiredService<T>();

    private MissionRecord Seed(MissionRecord record)
    {
        Service<MissionStore>().Save(record);
        return record;
    }

    private IReadOnlyList<AuditRecord> LimitAudit(string missionId) =>
        Service<AuditLedger>().ReadAll().Where(r => r.Action.StartsWith("mission.limit_hit", StringComparison.Ordinal) && r.Detail.Contains(missionId, StringComparison.Ordinal)).ToList();

    private async Task<MissionRecord> RunAsync(string id) => await Service<MissionRunner>().RunToCompletionAsync(id, CancellationToken.None);

    private void AssertNothingExecuted(MissionRecord before, MissionRecord after)
    {
        Assert.Equal(MissionStatus.Paused, after.Status);
        Assert.Equal(before.StepCount, after.StepCount);
        Assert.Equal(before.TranscriptJson, after.TranscriptJson);
        Assert.Equal(before.SpentEur, after.SpentEur);
        var steps = Service<MissionStore>().ListSteps(before.Id);
        Assert.DoesNotContain(steps, s => s.Kind is "tool_call" or "chat_error" or "review_requested");
    }

    // ---- 3. caps unavailable => level 4 denied ----

    [Fact]
    public async Task UnavailableCapsDenyLevel4()
    {
        // No caps were ever saved: the fresh data root has none.
        var missions = Service<MissionService>();
        var validation = missions.Validate(new MissionCreateRequest { Goal = "g", Branch = "b", BudgetCapEur = 1m, RepositoryId = "test-repo" });
        Assert.False(validation.Ok);
        Assert.Equal("level4_limits_unavailable", validation.Error);

        var seeded = Seed(NewRecord(Iso(Start)));
        var after = await RunAsync(seeded.Id);

        AssertNothingExecuted(seeded, after);
        Assert.Equal("level4_limits_unavailable", after.PauseReason);
        Assert.Contains(Service<MissionStore>().ListSteps(seeded.Id), s => s.Kind == "limit_hit");
        var audit = LimitAudit(seeded.Id);
        Assert.Equal(1, AuditAssert.CountByAction(audit, "mission.limit_hit"));
        Assert.Equal($"kind=level4_limits_unavailable mission={seeded.Id}", audit.Single().Detail);
        Assert.Equal("deny", audit.Single().Outcome);
    }

    [Fact]
    public async Task CorruptCapsPauseARunningMissionAndResumeStaysPaused()
    {
        File.WriteAllText(Service<AssistantDataPaths>().MissionLimitsPath, "{ corrupt");
        var seeded = Seed(NewRecord(Iso(Start)));

        var first = await RunAsync(seeded.Id);
        Assert.Equal("level4_limits_unavailable", first.PauseReason);

        // The owner resumes without fixing the caps: re-paused, still zero steps.
        Service<MissionStore>().Save(first with { Status = MissionStatus.Running, PauseReason = null });
        var second = await RunAsync(seeded.Id);
        AssertNothingExecuted(seeded, second);
        Assert.Equal("level4_limits_unavailable", second.PauseReason);
    }

    // ---- 4. each limit kind ----

    [Fact]
    public Task BudgetLimitPausesAndAsksTheOwner() => AssertLimitHit(
        record: NewRecord(Iso(Start)) with { BudgetCapEur = 10m, SpentEur = 10m },
        expectedReason: "limit_budget",
        expectedKind: "budget",
        expectedApprovalKind: ApprovalKind.Cost);

    [Fact]
    public Task DeadlineLimitPausesAndAsksTheOwner() => AssertLimitHit(
        record: NewRecord(Iso(Start.AddHours(-1))) with { DeadlineUtc = Iso(Start.AddMinutes(-1)) },
        expectedReason: "limit_deadline",
        expectedKind: "deadline",
        expectedApprovalKind: ApprovalKind.Approval);

    [Fact]
    public Task StepsLimitPausesAndAsksTheOwner() => AssertLimitHit(
        record: NewRecord(Iso(Start)) with { StepCount = 7, MaxSteps = 7 },
        expectedReason: "limit_steps",
        expectedKind: "steps",
        expectedApprovalKind: ApprovalKind.Approval);

    [Fact]
    public Task ReviewCyclesLimitPausesAndAsksTheOwner() => AssertLimitHit(
        record: NewRecord(Iso(Start)) with { ReviewCycles = 2, MaxReviewCycles = 2 },
        expectedReason: "limit_review_cycles",
        expectedKind: "review_cycles",
        expectedApprovalKind: ApprovalKind.Approval);

    private async Task AssertLimitHit(MissionRecord record, string expectedReason, string expectedKind, ApprovalKind expectedApprovalKind)
    {
        Service<MissionLimitsStore>().Save(ShippedExampleCaps);
        var seeded = Seed(record);

        var after = await RunAsync(seeded.Id);

        AssertNothingExecuted(seeded, after);
        Assert.Equal(expectedReason, after.PauseReason);
        Assert.Equal(1, Service<MissionStore>().ListSteps(seeded.Id).Count(s => s.Kind == "limit_hit"));

        var audit = LimitAudit(seeded.Id);
        Assert.Equal(1, AuditAssert.CountByAction(audit, "mission.limit_hit"));
        Assert.Equal($"kind={expectedKind} mission={seeded.Id}", audit.Single().Detail);

        var pending = Service<ApprovalsService>().ListPending().Where(a => a.ResourceRef == "mission:" + seeded.Id).ToList();
        var approval = Assert.Single(pending);
        Assert.Equal("mission.limit", approval.ActionKind);
        Assert.Equal(expectedApprovalKind, approval.Kind);
        Assert.Equal(ApprovalState.Pending, approval.State);

        // Persisted: a fresh read of the store agrees (this is the checkpoint a restart would see).
        Assert.Equal(MissionStatus.Paused, Service<MissionStore>().Get(seeded.Id)!.Status);
    }

    [Fact]
    public async Task LegacyRowAboveTheGlobalCapIsClampedToTheCap()
    {
        Service<MissionLimitsStore>().Save(ShippedExampleCaps);
        // A row written before the caps existed asks for 500 EUR; it has spent 100 => the global cap (100) is hit.
        var seeded = Seed(NewRecord(Iso(Start)) with { BudgetCapEur = 500m, SpentEur = 100m });

        var after = await RunAsync(seeded.Id);

        Assert.Equal("limit_budget", after.PauseReason);
        AssertNothingExecuted(seeded, after);
    }

    [Fact]
    public async Task DefaultDeadlineIsCreatedAtPlusMaxDurationHoursOnAFixedClock()
    {
        Service<MissionLimitsStore>().Save(ShippedExampleCaps); // 24 h
        var seeded = Seed(NewRecord(Iso(Start)));

        _clock.Advance(TimeSpan.FromHours(24).Add(TimeSpan.FromSeconds(1)));
        var afterDeadline = await RunAsync(seeded.Id);

        Assert.Equal("limit_deadline", afterDeadline.PauseReason);
        AssertNothingExecuted(seeded, afterDeadline);
        Assert.Equal(1, AuditAssert.CountByAction(LimitAudit(seeded.Id), "mission.limit_hit"));
    }

    // ---- 5. an approval never raises a limit ----

    [Fact]
    public async Task ApprovalDoesNotRaiseLimit()
    {
        Service<MissionLimitsStore>().Save(ShippedExampleCaps);
        var seeded = Seed(NewRecord(Iso(Start)) with { StepCount = 5, MaxSteps = 5 });
        var first = await RunAsync(seeded.Id);
        Assert.Equal("limit_steps", first.PauseReason);
        var approval = Assert.Single(Service<ApprovalsService>().ListPending(), a => a.ResourceRef == "mission:" + seeded.Id);

        var approved = await Service<ApprovalsService>().ApproveAsync(approval.Id, null, null, CancellationToken.None);
        Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);

        // The approval changed nothing about the limits: neither the mission row nor the global caps.
        var afterApproval = Service<MissionStore>().Get(seeded.Id)!;
        Assert.Equal(5, afterApproval.MaxSteps);
        Assert.True(Service<MissionLimitsStore>().TryRead(out var caps));
        Assert.Equal(ShippedExampleCaps, caps);

        // The owner resumes: the limit is still hit, so the mission pauses again, still without a single step.
        var resumed = await Service<MissionService>().ResumeAsync(seeded.Id, CancellationToken.None);
        Assert.Equal(MissionStatus.Running, resumed!.Status);
        var second = await RunAsync(seeded.Id);

        AssertNothingExecuted(seeded, second);
        Assert.Equal("limit_steps", second.PauseReason);
        Assert.Equal(2, AuditAssert.CountByAction(LimitAudit(seeded.Id), "mission.limit_hit"));
        // The owner is asked again: a new pending item, because the first one was resolved.
        Assert.Single(Service<ApprovalsService>().ListPending(), a => a.ResourceRef == "mission:" + seeded.Id);
    }

    [Fact]
    public async Task RepeatedResumeWhileStillHitDoesNotPileUpPendingApprovals()
    {
        Service<MissionLimitsStore>().Save(ShippedExampleCaps);
        var seeded = Seed(NewRecord(Iso(Start)) with { ReviewCycles = 1, MaxReviewCycles = 1 });

        for (var i = 0; i < 4; i++)
        {
            Service<MissionStore>().Save(Service<MissionStore>().Get(seeded.Id)! with { Status = MissionStatus.Running, PauseReason = null });
            await RunAsync(seeded.Id);
        }

        Assert.Single(Service<ApprovalsService>().ListPending(), a => a.ResourceRef == "mission:" + seeded.Id);
        Assert.Equal(4, AuditAssert.CountByAction(LimitAudit(seeded.Id), "mission.limit_hit")); // every hit is audited
    }

    // ---- 6. no free text ----

    [Fact]
    public async Task LimitAuditHasNoFreeText()
    {
        const string marker = "SECRET-MARKER-123";
        Service<MissionLimitsStore>().Save(ShippedExampleCaps);
        var hostile = NewRecord(Iso(Start)) with
        {
            Goal = marker + " goal \u0000 \r\n ‮",
            TaskContract = marker,
            Branch = "rz/" + marker,
            AcceptanceCriteria = [marker],
            StepCount = 3,
            MaxSteps = 3,
        };
        var seeded = Seed(hostile);

        var after = await RunAsync(seeded.Id);

        Assert.Equal("limit_steps", after.PauseReason);
        foreach (var record in Service<AuditLedger>().ReadAll().Where(r => r.Action.StartsWith("mission.", StringComparison.Ordinal)))
        {
            Assert.DoesNotContain(marker, System.Text.Json.JsonSerializer.Serialize(record), StringComparison.Ordinal);
        }

        var approval = Assert.Single(Service<ApprovalsService>().ListPending(), a => a.ResourceRef == "mission:" + seeded.Id);
        Assert.DoesNotContain(marker, System.Text.Json.JsonSerializer.Serialize(approval), StringComparison.Ordinal);
        var stored = Service<ApprovalStore>().Get(approval.Id)!;
        Assert.DoesNotContain(marker, stored.PayloadJson, StringComparison.Ordinal);
        foreach (var step in Service<MissionStore>().ListSteps(seeded.Id).Where(s => s.Kind == "limit_hit"))
        {
            Assert.DoesNotContain(marker, step.DetailJson, StringComparison.Ordinal);
        }

        // The detail is a closed-set machine format.
        Assert.Matches("^kind=(budget|deadline|steps|review_cycles|level4_limits_unavailable) mission=[a-z0-9-]+$", LimitAudit(seeded.Id).Single().Detail);
    }

    // ---- cancellation / concurrency / fail-closed ----

    [Fact]
    public async Task ConcurrentRunsOfAHitMissionAuditOnceAndStayPaused()
    {
        Service<MissionLimitsStore>().Save(ShippedExampleCaps);
        var seeded = Seed(NewRecord(Iso(Start)) with { StepCount = 1, MaxSteps = 1 });

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => RunAsync(seeded.Id)));

        var final = Service<MissionStore>().Get(seeded.Id)!;
        Assert.Equal(MissionStatus.Paused, final.Status);
        Assert.Equal("limit_steps", final.PauseReason);
        Assert.Equal(1, AuditAssert.CountByAction(LimitAudit(seeded.Id), "mission.limit_hit")); // the per-mission lease serialises, later runs see Paused
        Assert.Single(Service<ApprovalsService>().ListPending(), a => a.ResourceRef == "mission:" + seeded.Id);
    }

    [Fact]
    public async Task CapsFileTurningCorruptBetweenRunsFailsClosedOnTheNextRun()
    {
        Service<MissionLimitsStore>().Save(ShippedExampleCaps);
        var seeded = Seed(NewRecord(Iso(Start)) with { StepCount = 1, MaxSteps = 1 });
        var hit = await RunAsync(seeded.Id);
        Assert.Equal("limit_steps", hit.PauseReason); // caps readable: a normal limit hit

        File.WriteAllText(Service<AssistantDataPaths>().MissionLimitsPath, "garbage");
        Service<MissionStore>().Save(hit with { Status = MissionStatus.Running, PauseReason = null });
        var denied = await RunAsync(seeded.Id);

        Assert.Equal("level4_limits_unavailable", denied.PauseReason);
    }

    [Fact]
    public async Task AlreadyCancelledTokenIsHonouredBeforeAnyLimitWork()
    {
        Service<MissionLimitsStore>().Save(ShippedExampleCaps);
        var seeded = Seed(NewRecord(Iso(Start)) with { StepCount = 1, MaxSteps = 1 });
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        // Same contract as the rest of the runner: the lease wait observes the token; nothing is persisted as a limit hit.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service<MissionRunner>().RunToCompletionAsync(seeded.Id, cts.Token));
        Assert.Empty(LimitAudit(seeded.Id));
        Assert.Equal(MissionStatus.Running, Service<MissionStore>().Get(seeded.Id)!.Status);
    }

    // ---- inside a turn: the limit is checked before EVERY tool call, the first included ----

    /// <summary>A record whose working folder is a small empty directory: the repository map scan of the shared default (the temp root) would take tens of seconds.</summary>
    private MissionRecord TurnRecord()
    {
        var work = _dataRoot + "-work";
        Directory.CreateDirectory(work);
        return NewRecord(Iso(Start)) with { WorkingFolder = work };
    }

    private static RyzhukOsChatResponse ToolCallTurn(decimal costEur, params string[] callIds) => new()
    {
        Message = new RyzhukOsChatMessage
        {
            Role = "assistant",
            ToolCalls = callIds.Select(id => new RyzhukOsToolCall { Id = id, Function = new RyzhukOsToolCallFunction { Name = "shell.run", Arguments = """{"command":"git","args":["status"]}""" } }).ToList(),
        },
        CostEur = costEur,
    };

    private void AssertNoToolCallRan(string missionId)
    {
        Assert.DoesNotContain(Service<MissionStore>().ListSteps(missionId), s => s.Kind == "tool_call");
        Assert.Equal(0, AuditAssert.CountByAction(Service<AuditLedger>().ReadAll(), "mission.tool_call"));
        Assert.Equal(1, _model.ChatCallCount); // the one chat turn that crossed the limit, nothing after it
    }

    [Fact]
    public async Task BudgetCrossedByTheChatTurnStopsTheFirstToolCall()
    {
        Service<MissionLimitsStore>().Save(ShippedExampleCaps);
        var seeded = Seed(TurnRecord() with { BudgetCapEur = 10m });
        _model.EnqueueChatResponse(ToolCallTurn(11m, "call-a")); // a single-call turn: the old between-calls check never ran for it

        var after = await RunAsync(seeded.Id);

        Assert.Equal(MissionStatus.Paused, after.Status);
        Assert.Equal("limit_budget", after.PauseReason);
        Assert.Equal(11m, after.SpentEur);
        AssertNoToolCallRan(seeded.Id);
        Assert.Equal(1, AuditAssert.CountByAction(LimitAudit(seeded.Id), "mission.limit_hit"));
        Assert.Equal(MissionStatus.Paused, Service<MissionStore>().Get(seeded.Id)!.Status);
    }

    [Fact]
    public async Task DeadlineCrossedDuringTheChatCallStopsTheFirstToolCall()
    {
        Service<MissionLimitsStore>().Save(ShippedExampleCaps);
        var seeded = Seed(TurnRecord() with { DeadlineUtc = Iso(Start.AddMinutes(1)) });
        _model.ChatResponseDelay = TimeSpan.FromSeconds(2);
        _model.EnqueueChatResponse(ToolCallTurn(0.01m, "call-a"));

        var run = RunAsync(seeded.Id);
        var waited = Stopwatch.StartNew();
        while (_model.ChatCallCount == 0 && waited.Elapsed < TimeSpan.FromSeconds(30))
        {
            await Task.Delay(20);
        }

        Assert.Equal(1, _model.ChatCallCount); // the pre-turn check passed (deadline still ahead) and the call is in flight
        _clock.Advance(TimeSpan.FromMinutes(2));
        var after = await run;

        Assert.Equal(MissionStatus.Paused, after.Status);
        Assert.Equal("limit_deadline", after.PauseReason);
        AssertNoToolCallRan(seeded.Id);
        Assert.Equal(1, AuditAssert.CountByAction(LimitAudit(seeded.Id), "mission.limit_hit"));
    }

    [Fact]
    public async Task MidTurnPauseLeavesAToolResultForEveryToolCall()
    {
        Service<MissionLimitsStore>().Save(ShippedExampleCaps);
        var seeded = Seed(TurnRecord() with { BudgetCapEur = 10m });
        _model.EnqueueChatResponse(ToolCallTurn(11m, "call-a", "call-b", "call-c"));

        var after = await RunAsync(seeded.Id);

        Assert.Equal("limit_budget", after.PauseReason);
        foreach (var json in new[] { after.TranscriptJson, Service<MissionStore>().Get(seeded.Id)!.TranscriptJson })
        {
            var transcript = System.Text.Json.JsonSerializer.Deserialize<List<RyzhukOsChatMessage>>(json, RyzhukJson.Options)!;
            var assistant = Assert.Single(transcript, m => m.Role == "assistant" && m.ToolCalls is { Count: > 0 });
            var resultIds = transcript.Where(m => m.Role == "tool").Select(m => m.ToolCallId).ToList();
            Assert.Equal(assistant.ToolCalls!.Select(c => c.Id).Order(StringComparer.Ordinal), resultIds.Order(StringComparer.Ordinal));
            Assert.All(transcript.Where(m => m.Role == "tool"), m => Assert.Equal("not executed: mission limit", m.Content));
        }

        AssertNoToolCallRan(seeded.Id);
    }

    [Fact]
    public async Task LegacyRowAboveTheGlobalCapSendsTheClampedBudgetToTheChatCall()
    {
        Service<MissionLimitsStore>().Save(ShippedExampleCaps); // cap 100
        var seeded = Seed(TurnRecord() with { BudgetCapEur = 1000m, SpentEur = 5m });
        _model.ChatBudgetExceeded = true; // the model channel answers 402: the request is all this test needs

        await RunAsync(seeded.Id);

        var request = Assert.Single(_model.ChatRequestJsons);
        using var doc = System.Text.Json.JsonDocument.Parse(request);
        var budget = doc.RootElement.GetProperty("budget_eur").GetDecimal();
        Assert.True(budget <= 100m - 5m, $"budget_eur sent was {budget}");
    }
}
