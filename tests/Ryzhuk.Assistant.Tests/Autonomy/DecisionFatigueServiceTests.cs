using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Ryzhuk.Assistant.Tests.Chat;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>FEATS2-B: the read-only fatigue signal. Rows are written raw so every <c>at</c> is chosen; the clock is injected.</summary>
public sealed class DecisionFatigueServiceTests : IDisposable
{
    private const string MissionActor = "assistant:mission:mission-0123456789ab";
    private const string ValidId = "id=appr-0123456789abcdef0123456789abcdef";
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-fatigue-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly DecisionFatigueService _service;
    private long _seq;

    public DecisionFatigueServiceTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _service = new DecisionFatigueService(new AuditLedger(_paths), new FixedTimeProvider(Now));
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public void Thresholds_are_the_documented_constants()
    {
        Assert.Equal(TimeSpan.FromSeconds(3), DecisionFatigueThresholds.QuickDecision);
        Assert.Equal(5, DecisionFatigueThresholds.StreakLength);
        Assert.Equal(TimeSpan.FromDays(7), DecisionFatigueThresholds.Window);
        Assert.Equal(RiskClass.G3ControlledChange, DecisionFatigueThresholds.HighRiskMinimum);
    }

    [Fact]
    public void Counts_quick_decisions_in_window_with_injected_clock()
    {
        Approve(Now.AddMinutes(-5), 1000);
        Approve(Now.AddMinutes(-4), 5000);
        Row(Now.AddMinutes(-3), "owner", "approval_deny", "denied", "", $"{ValidId} decide_ms=2999 resource=r");
        Row(Now.AddMinutes(-2), MissionActor, "mission.approve", "allow", "", "decide_ms=500");
        Row(Now.AddMinutes(-1), MissionActor, "mission.reject", "allow", "", "decide_ms=3000");

        var fatigue = _service.Compute();

        Assert.True(fatigue.Available);
        Assert.Equal(5, fatigue.Decisions);
        Assert.Equal(3, fatigue.QuickDecisions);
        Assert.Equal(0, fatigue.QuickApprovalStreaks);
    }

    [Fact]
    public void Ignores_rows_outside_window_and_unknown_timing()
    {
        Approve(Now.AddDays(-7), 100);
        Approve(Now.AddDays(-8), 100);
        Approve(Now.AddMinutes(1), 100);
        Row("not-a-date", "owner", "approval_approve", "approved", "", $"{ValidId} decide_ms=100 resource=r");
        Row(Now.AddMinutes(-3), "owner", "approval_approve", "approved", "", $"{ValidId} decide_ms=unknown resource=r");
        Row(Now.AddMinutes(-2), "owner", "approval_approve", "approved", "", "");
        Approve(Now.AddDays(-6), 100);

        var fatigue = _service.Compute();

        Assert.Equal(1, fatigue.Decisions);
        Assert.Equal(1, fatigue.QuickDecisions);
    }

    [Theory]
    [InlineData("qqqq", 0)]
    [InlineData("qqqqq", 1)]
    [InlineData("qqqqqqqqqq", 1)]
    [InlineData("qqqqsqqqqq", 1)]
    [InlineData("qqqqrqqqq", 0)]
    [InlineData("qqqqqrqqqqq", 2)]
    [InlineData("qqmqq", 1)]
    public void Streak_needs_five_consecutive_quick_approvals(string pattern, int streaks)
    {
        for (var i = 0; i < pattern.Length; i++)
        {
            var at = Now.AddHours(-1).AddSeconds(i * 10);
            _ = pattern[i] switch
            {
                'q' => Approve(at, 1000),
                's' => Approve(at, 4000),
                'm' => Row(at, MissionActor, "mission.approve", "allow", "", "decide_ms=1000"),
                _ => Row(at, "owner", "approval_deny", "denied", "", $"{ValidId} decide_ms=1000 resource=r"),
            };
        }

        Assert.Equal(streaks, _service.Compute().QuickApprovalStreaks);
    }

    [Fact]
    public void High_risk_share_counts_g3_and_above_only()
    {
        Approve(Now.AddMinutes(-9), 100, "g2");
        Approve(Now.AddMinutes(-8), 100, "g3");
        Approve(Now.AddMinutes(-7), 9000, "g4");
        Approve(Now.AddMinutes(-6), 100);
        Approve(Now.AddMinutes(-5), 100, "G3");
        Approve(Now.AddMinutes(-4), 100, "g9");
        Row(Now.AddMinutes(-3), "owner", "approval_deny", "denied", "g4", $"{ValidId} decide_ms=100 resource=r");

        var fatigue = _service.Compute();

        Assert.Equal(2, fatigue.HighRiskApprovals);
        Assert.Equal(1, fatigue.HighRiskQuickApprovals);
        Assert.Equal(50, fatigue.HighRiskQuickSharePercent);
    }

    [Theory]
    [InlineData(1, 0, 100)]
    [InlineData(1, 2, 33)]
    [InlineData(0, 3, 0)]
    [InlineData(0, 0, null)]
    public void High_risk_share_rounds_down(int quick, int slow, int? share)
    {
        for (var i = 0; i < quick + slow; i++)
        {
            Approve(Now.AddMinutes(-10 + i), i < quick ? 100 : 9000, "g3");
        }

        var fatigue = _service.Compute();

        Assert.Equal(share, fatigue.HighRiskQuickSharePercent);
        Assert.Equal(quick + slow, fatigue.HighRiskApprovals);
    }

    [Theory]
    [InlineData("id=a resource=r decide_ms=1 resource=y")]
    [InlineData("decide_ms=1 trailing")]
    [InlineData("decide_ms=+5")]
    [InlineData("decide_ms=-5")]
    [InlineData("decide_ms= 5")]
    [InlineData("decide_ms=5 ")]
    [InlineData("decide_ms=5\0")]
    [InlineData("decide_ms=\0")]
    [InlineData("decide_ms=123456789012")]
    [InlineData("decide_ms=99999999999")]
    [InlineData("decide_ms=٣")]
    [InlineData("decide_ms=1e3")]
    [InlineData("decide_ms=")]
    [InlineData("DECIDE_MS=5")]
    [InlineData("xdecide_ms=5")]
    public void Hostile_rows_are_skipped(string detail)
    {
        Approve(Now.AddMinutes(-9), 1000);
        Row(Now.AddMinutes(-8), "owner", "approval_approve", "approved", "g3", detail);

        var fatigue = _service.Compute();

        Assert.Equal(1, fatigue.Decisions);
        Assert.Equal(0, fatigue.HighRiskApprovals);
    }

    [Theory]
    [InlineData("assistant", "approval_approve", "approved")]
    [InlineData("owner", "approval_approve2", "approved")]
    [InlineData("owner", "approval_approve", "denied")]
    [InlineData("owner", "approval_deny", "approved")]
    [InlineData("owner", "mission.approve", "allow")]
    [InlineData(MissionActor, "mission.approve", "deny")]
    [InlineData(MissionActor, "mission.approve2", "allow")]
    [InlineData("assistant:mission:evil", "mission.approve", "allow")]
    [InlineData("assistant:mission:mission-0123456789AB", "mission.reject", "allow")]
    [InlineData("assistant:mission:mission-0123456789ab ", "mission.reject", "allow")]
    [InlineData("owner ", "approval_approve", "approved")]
    public void Hostile_actor_or_action_is_skipped(string actor, string action, string outcome)
    {
        Approve(Now.AddMinutes(-9), 1000);
        Row(Now.AddMinutes(-8), actor, action, outcome, "g3", action.StartsWith("mission.", StringComparison.Ordinal) ? "decide_ms=1" : $"{ValidId} decide_ms=1 resource=r");

        var fatigue = _service.Compute();

        Assert.Equal(1, fatigue.Decisions);
        Assert.Equal(0, fatigue.HighRiskApprovals);
    }

    [Theory]
    [InlineData("decide_ms=+5 resource=r")]
    [InlineData("decide_ms=-5 resource=r")]
    [InlineData("decide_ms= 5 resource=r")]
    [InlineData("decide_ms=5\0 resource=r")]
    [InlineData("decide_ms=123456789012 resource=r")]
    [InlineData("decide_ms=99999999999 resource=r")]
    [InlineData("decide_ms=\u0663 resource=r")]
    [InlineData("decide_ms=1e3 resource=r")]
    [InlineData("decide_ms= resource=r")]
    [InlineData("DECIDE_MS=5 resource=r")]
    [InlineData("xdecide_ms=5 resource=r")]
    [InlineData("resource=r decide_ms=1")]
    [InlineData("resource=r decide_ms=1 resource=y")]
    [InlineData("")]
    public void Timing_token_is_read_only_as_second_token_after_a_server_id(string afterId)
    {
        Row(Now.AddMinutes(-8), "owner", "approval_approve", "approved", "g3", $"{ValidId} {afterId}");

        Assert.Equal(0, _service.Compute().Decisions);
    }

    [Theory]
    [InlineData("id=appr-0123456789abcdef0123456789abcde decide_ms=1")]
    [InlineData("id=appr-0123456789abcdef0123456789abcdef0 decide_ms=1")]
    [InlineData("id=appr-0123456789ABCDEF0123456789abcdef decide_ms=1")]
    [InlineData("id=appr-0123456789abcdef0123456789abcdeg decide_ms=1")]
    [InlineData("id=a decide_ms=1")]
    [InlineData("id=mission-0123456789abcdef0123456789abcdef decide_ms=1")]
    [InlineData(" id=appr-0123456789abcdef0123456789abcdef decide_ms=1")]
    [InlineData("decide_ms=1 id=appr-0123456789abcdef0123456789abcdef")]
    public void Approval_row_needs_a_server_shaped_id_first(string detail)
    {
        Row(Now.AddMinutes(-8), "owner", "approval_approve", "approved", "", detail);

        Assert.Equal(0, _service.Compute().Decisions);
    }

    [Theory]
    [InlineData("decide_ms=1 trailing")]
    [InlineData("decide_ms=5 ")]
    [InlineData(" decide_ms=5")]
    [InlineData("id=appr-0123456789abcdef0123456789abcdef decide_ms=1")]
    public void Mission_row_is_exactly_one_timing_token(string detail)
    {
        Row(Now.AddMinutes(-8), MissionActor, "mission.approve", "allow", "", detail);

        Assert.Equal(0, _service.Compute().Decisions);
    }

    [Fact]
    public async Task Forged_long_resource_cannot_inject_or_hide_timing()
    {
        // Production writer -> real ledger (600-char detail cap) -> reader. The clock starts at real now so the ledger's own "at" stays inside the window.
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var approvals = new ApprovalsService(new ApprovalStore(_paths), new AuditLedger(_paths), new AssistantEventBus(), clock);
        approvals.RegisterHandler("legacy_kind", (_, _) => Task.FromResult<object?>("ok"));
        var fast = approvals.Enqueue(ApprovalKind.Approval, new string('x', 700), "", "test", "reason", "legacy_kind", "{}", false);
        var slow = approvals.Enqueue(ApprovalKind.Approval, new string('y', 538) + " decide_ms=1", "", "test", "reason", "legacy_kind", "{}", false);
        clock.Advance(TimeSpan.FromSeconds(1));
        approvals.Deny(fast.Id);
        clock.Advance(TimeSpan.FromSeconds(9));
        await approvals.ApproveAsync(slow.Id, null, null, CancellationToken.None);

        var fatigue = new DecisionFatigueService(new AuditLedger(_paths), new FixedTimeProvider(DateTimeOffset.UtcNow.AddHours(1))).Compute();

        Assert.Equal(2, fatigue.Decisions);
        Assert.Equal(1, fatigue.QuickDecisions);
    }

    [Theory]
    [InlineData(DecisionFatigueService.MaxRecords, 1, true)]
    [InlineData(DecisionFatigueService.MaxRecords, 6, true)]
    [InlineData(DecisionFatigueService.MaxRecords, 8, false)]
    [InlineData(DecisionFatigueService.MaxRecords - 1, 1, false)]
    public void Partial_when_window_cap_reached_inside_seven_days(int rows, int oldestDaysAgo, bool partial)
    {
        for (var i = 0; i < rows; i++)
        {
            Approve(Now.AddDays(-oldestDaysAgo).AddSeconds(i), 100);
        }

        var fatigue = _service.Compute();

        Assert.True(fatigue.Available);
        Assert.Equal(partial, fatigue.Partial);
    }

    [Fact]
    public void Torn_ledger_fails_closed()
    {
        Approve(Now.AddMinutes(-9), 1000);
        File.AppendAllText(_paths.AuditLogPath, "{\"seq\":99,\"action\":\"approval_app");

        var fatigue = _service.Compute();

        Assert.False(fatigue.Available);
        Assert.Equal(new DecisionFatigue(0, 0, 0, 0, 0, null, false), fatigue);
    }

    [Fact]
    public void Reads_at_most_the_recent_window_of_records()
    {
        for (var i = 0; i < 10; i++)
        {
            Approve(Now.AddHours(-3).AddSeconds(i), 100);
        }

        for (var i = 0; i < DecisionFatigueService.MaxRecords; i++)
        {
            Row(Now.AddHours(-1).AddSeconds(i), "assistant", "chat.message", "ok", "", "");
        }

        Assert.Equal(0, _service.Compute().Decisions);
    }

    private object? Approve(DateTimeOffset at, int ms, string risk = "") =>
        Row(at, "owner", "approval_approve", "approved", risk, $"{ValidId} decide_ms={ms} resource=r");

    private object? Row(DateTimeOffset at, string actor, string action, string outcome, string risk, string detail) =>
        Row(at.ToString("O"), actor, action, outcome, risk, detail);

    private object? Row(string at, string actor, string action, string outcome, string risk, string detail)
    {
        var record = new AuditRecord { Seq = ++_seq, At = at, Actor = actor, Action = action, Outcome = outcome, RiskClass = risk, Detail = detail, Prev = "p" };
        File.AppendAllText(_paths.AuditLogPath, JsonSerializer.Serialize(record) + "\n");
        return null;
    }
}
