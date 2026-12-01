using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Executors;

namespace Ryzhuk.Assistant.Tests.Executors;

/// <summary>OBS1 review fix 2 (sec MEDIUM): an executor run the owner approves later is still booked against the mission/experiment that asked for it.</summary>
public sealed class ExecutionServiceUsageScopeTests
{
    private const string Subject = "exp-approved-1";

    [Fact]
    public async Task An_approved_executor_run_is_booked_against_the_subject_that_asked_for_it()
    {
        using var rig = new ExecutorRig(withUsage: true);
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.Usage!.SetCaps(new UsageCaps(1, null, null), ExecutorRig.Owner, "c"); // 1 cent per subject: any booking crosses 80%

        ExecutionResult asked;
        using (UsageScope.Enter(Subject))
        {
            asked = await rig.RunAsync("anthropic-api");
        }

        Assert.Equal(ExecutionStatus.ApprovalRequired, asked.Status);
        Assert.Null(UsageScope.Current);
        var pending = Assert.Single(rig.Approvals.ListPending());

        // The owner approves from the HTTP request: no ambient scope there.
        var approved = await rig.Approvals.ApproveAsync(pending.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);
        Assert.Contains(rig.Usage.Alerts(20), a => a.Subject == Subject && a.Metric == "mission_eur");
    }

    [Fact]
    public async Task A_payload_carrying_a_bogus_subject_id_is_refused()
    {
        using var rig = new ExecutorRig(withUsage: true);
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        var package = ExecutorRig.Package();
        var request = new ExecutorApprovalRequest("run-bogus", "anthropic-api", package, 0.05m, null, "bad subject\u0000id");
        var approval = rig.Approvals.Enqueue(
            ApprovalKind.Cost,
            "executor:run-bogus",
            ExecutionService.BindingHash(request),
            "assistant",
            "test",
            ExecutionService.ApprovalActionKind,
            System.Text.Json.JsonSerializer.Serialize(request, RyzhukJson.Options),
            snapshotRequired: false);

        await rig.Approvals.ApproveAsync(approval.Id, null, null, CancellationToken.None);

        Assert.Empty(rig.Http.Requests);
        Assert.Contains(rig.AuditOf("executor.run"), r => r.Reason == "invalid_request");
    }

    [Fact]
    public async Task The_pre_check_of_a_per_use_executor_run_uses_a_prompt_size_estimate_against_the_day_token_cap()
    {
        using var rig = new ExecutorRig(withUsage: true);
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        rig.Usage!.SetCaps(new UsageCaps(null, null, 100), ExecutorRig.Owner, "c");
        rig.Usage.Record("model", 45, 45, 0, DateOnly.FromDateTime(rig.Time.GetLocalNow().DateTime), null, 0, 0); // 90 of 100 tokens used today

        var result = await rig.RunAsync("anthropic-api", ExecutorRig.Package(goal: new string('g', 4000))); // about 1000 prompt tokens

        Assert.Equal(ExecutionStatus.ApprovalRequired, result.Status);
        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public void The_strong_model_gateway_pre_check_takes_a_token_estimate()
    {
        using var rig = new ExecutorRig(withUsage: true);
        rig.AllowSpend();
        rig.Usage!.SetCaps(new UsageCaps(null, null, 100), ExecutorRig.Owner, "c");
        rig.Usage.Record("model", 45, 45, 0, DateOnly.FromDateTime(rig.Time.GetLocalNow().DateTime), null, 0, 0);

        Assert.Equal(Ryzhuk.Assistant.Core.Budget.SpendDecision.Allowed, rig.Gateway.Evaluate(ExecutorRig.Owner, "c")!.Decision);
        Assert.Equal(Ryzhuk.Assistant.Core.Budget.SpendDecision.RequiresApproval, rig.Gateway.Evaluate(ExecutorRig.Owner, "c", estimateTokens: 1000)!.Decision);
    }
}
