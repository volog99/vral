using System.Globalization;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Executors;

/// <summary>STAB8: the executor approval expiry follows the injected clock, never the wall clock.</summary>
public sealed class ExecutionServiceClockTests
{
    private static readonly DateTimeOffset Start = new(2026, 10, 16, 12, 0, 0, TimeSpan.Zero);

    // The rig's approvals expire on the wall clock (now + 24h) while the service clock starts in the past; moving it past expires_at is what the tests do.
    private static void AdvancePast(AdvanceableTimeProvider clock, string expiresAt)
    {
        var at = DateTimeOffset.Parse(expiresAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        clock.Advance(at - clock.GetUtcNow() + TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Poll_expiry_follows_injected_clock()
    {
        var clock = new AdvanceableTimeProvider(Start);
        using var rig = new ExecutorRig(serviceClock: clock);
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        var result = await rig.RunAsync("anthropic-api");
        Assert.Equal(ExecutionStatus.ApprovalRequired, result.Status);
        var approval = rig.Approvals.Get(result.ApprovalId!)!;
        Assert.Equal(ApprovalState.Pending, approval.State);

        Assert.Equal(ApprovalPollState.Pending, rig.Service.PollApproval(result.ApprovalId!).State);

        AdvancePast(clock, approval.ExpiresAt);
        var after = rig.Service.PollApproval(result.ApprovalId!);
        Assert.True(after.State == ApprovalPollState.NotGranted, $"state after the injected clock passed expires_at {approval.ExpiresAt}: {after.State}");
    }

    [Fact]
    public async Task Owner_request_reuse_follows_injected_clock()
    {
        var clock = new AdvanceableTimeProvider(Start);
        using var rig = new ExecutorRig(strongEnabled: false, serviceClock: clock);
        rig.AllowSpend();
        var first = await rig.Service.RunBestAsync(ExecutorRig.Package(), ExecutorRig.Owner, "corr-1", CancellationToken.None);
        Assert.Equal("owner_request", first.ReasonCode);

        var reused = await rig.Service.RunBestAsync(ExecutorRig.Package(), ExecutorRig.Owner, "corr-2", CancellationToken.None);
        Assert.Equal(first.ApprovalId, reused.ApprovalId);

        AdvancePast(clock, rig.Approvals.Get(first.ApprovalId!)!.ExpiresAt);
        var fresh = await rig.Service.RunBestAsync(ExecutorRig.Package(), ExecutorRig.Owner, "corr-3", CancellationToken.None);
        Assert.NotNull(fresh.ApprovalId);
        Assert.NotEqual(first.ApprovalId, fresh.ApprovalId);
    }

    [Fact]
    public async Task Waiting_run_approval_reuse_follows_injected_clock()
    {
        var clock = new AdvanceableTimeProvider(Start);
        using var rig = new ExecutorRig(serviceClock: clock);
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        var first = await rig.RunAsync("anthropic-api");
        Assert.Equal(ExecutionStatus.ApprovalRequired, first.Status);
        var again = await rig.RunAsync("anthropic-api");
        Assert.Equal(first.ApprovalId, again.ApprovalId);

        AdvancePast(clock, rig.Approvals.Get(first.ApprovalId!)!.ExpiresAt);
        var fresh = await rig.RunAsync("anthropic-api");
        Assert.NotEqual(first.ApprovalId, fresh.ApprovalId);
    }
}
