using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Executors;

namespace Ryzhuk.Assistant.Tests.Executors;

/// <summary>EXEC2a: per task type chain, fallback with a recorded reason, owner pin/exclude, stats only from verified results.</summary>
public sealed class ExecutorFallbackTests
{
    private static ExecutorRig ReadyRig(bool strongEnabled = true)
    {
        var rig = new ExecutorRig(strongEnabled: strongEnabled);
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        return rig;
    }

    private static Task<ExecutionResult> Best(ExecutorRig rig, TaskPackage? package = null, Func<ExecutionResult, CancellationToken, Task<bool>>? verify = null) =>
        rig.Service.RunBestAsync(package ?? ExecutorRig.Package(), ExecutorRig.Owner, "corr-chain", CancellationToken.None, verify: verify);

    [Fact]
    public async Task Primary_failing_falls_back_to_the_next_executor_and_records_the_reason()
    {
        using var rig = ReadyRig();
        rig.StrongClient.Fail = new InvalidOperationException("provider down");

        var result = await Best(rig);

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        Assert.Equal("anthropic-api", result.ExecutorId);
        var hop = Assert.Single(rig.AuditOf("executor.fallback"));
        Assert.Contains("from=ryzhuk-os", hop.Detail, StringComparison.Ordinal);
        Assert.Contains("to=anthropic-api", hop.Detail, StringComparison.Ordinal);
        Assert.Equal("model_unavailable", hop.Reason);
    }

    [Fact]
    public async Task Rate_limited_primary_falls_back_in_the_pinned_order()
    {
        using var rig = ReadyRig();
        rig.Store.SetPinnedOrder(ExecutorCapabilities.Research, ["anthropic-api", "ryzhuk-os"]);
        rig.Http.Responder = _ => new ExecutorHttpResponse(429, "");

        var result = await Best(rig);

        Assert.Equal("ryzhuk-os", result.ExecutorId);
        Assert.Single(rig.Http.Requests);
        Assert.Equal("rate_limited", Assert.Single(rig.AuditOf("executor.fallback")).Reason);
    }

    [Fact]
    public async Task Every_executor_down_becomes_an_owner_request_and_nothing_runs_locally()
    {
        using var rig = ReadyRig(strongEnabled: false);
        rig.Credentials.Remove("anthropic.token");

        var result = await Best(rig);

        Assert.Equal(ExecutionStatus.ApprovalRequired, result.Status);
        Assert.Equal("owner_request", result.ReasonCode);
        var pending = Assert.Single(rig.Approvals.ListPending());
        Assert.Equal(result.ApprovalId, pending.Id);
        Assert.Empty(rig.StrongClient.Calls);
        Assert.Empty(rig.Http.Requests);
        Assert.Single(rig.AuditOf("executor.owner_request"));
    }

    [Fact]
    public async Task Every_executor_failing_also_becomes_an_owner_request()
    {
        using var rig = ReadyRig();
        rig.StrongClient.Fail = new InvalidOperationException("down");
        rig.Http.Responder = _ => new ExecutorHttpResponse(429, "");

        var result = await Best(rig);

        Assert.Equal("owner_request", result.ReasonCode);
        Assert.Single(rig.AuditOf("executor.fallback"));
    }

    [Fact]
    public async Task Stats_change_only_when_a_result_is_verified()
    {
        using var rig = ReadyRig();
        rig.StrongClient.Fail = new InvalidOperationException("down");
        await rig.RunAsync("ryzhuk-os");
        Assert.Equal(1, Assert.Single(rig.Store.Stats()).Attempts);
        Assert.Equal(0, rig.Store.Stats().Single().VerifiedSuccesses);

        rig.StrongClient.Fail = null;
        var done = await rig.RunAsync("anthropic-api");
        Assert.Equal(ExecutionStatus.Completed, done.Status);
        Assert.DoesNotContain(rig.Store.Stats(), s => s.ExecutorId == "anthropic-api");

        Assert.True(rig.Service.RecordVerdict(done.RunId, ExecutionVerdict.Accepted, ExecutorRig.Owner));
        var accepted = rig.Store.Stats().Single(s => s.ExecutorId == "anthropic-api");
        Assert.Equal((ExecutorCapabilities.Research, 1, 1), (accepted.Capability, accepted.Attempts, accepted.VerifiedSuccesses));
        Assert.True(accepted.CostEur > 0m);

        rig.Service.RecordVerdict(done.RunId, ExecutionVerdict.Accepted, ExecutorRig.Owner);
        Assert.Equal(1, rig.Store.Stats().Single(s => s.ExecutorId == "anthropic-api").VerifiedSuccesses);

        rig.Service.RecordVerdict(done.RunId, ExecutionVerdict.Rejected, ExecutorRig.Owner);
        var rejected = rig.Store.Stats().Single(s => s.ExecutorId == "anthropic-api");
        Assert.Equal((1, 0), (rejected.Attempts, rejected.VerifiedSuccesses));
    }

    [Fact]
    public async Task A_refusal_never_touches_the_stats()
    {
        using var rig = ReadyRig(strongEnabled: false);
        rig.Credentials.Remove("anthropic.token");

        await Best(rig);

        Assert.Empty(rig.Store.Stats());
    }

    [Fact]
    public async Task Failed_verification_moves_on_to_the_next_executor_and_rejects_the_run()
    {
        using var rig = ReadyRig();
        var calls = 0;

        var result = await Best(rig, verify: (_, _) => Task.FromResult(++calls > 1));

        Assert.Equal("anthropic-api", result.ExecutorId);
        var hop = Assert.Single(rig.AuditOf("executor.fallback"));
        Assert.Equal("verification_failed", hop.Reason);
        var firstRun = rig.Store.Stats().Single(s => s.ExecutorId == "ryzhuk-os");
        Assert.Equal((1, 0), (firstRun.Attempts, firstRun.VerifiedSuccesses));
    }

    [Fact]
    public async Task Chain_is_reordered_by_verified_success_per_euro()
    {
        using var rig = ReadyRig();
        rig.StrongClient.CostEur = 0.40m;
        var costly = await rig.RunAsync("ryzhuk-os");
        var cheap = await rig.RunAsync("anthropic-api");
        rig.Service.RecordVerdict(costly.RunId, ExecutionVerdict.Accepted, ExecutorRig.Owner);
        rig.Service.RecordVerdict(cheap.RunId, ExecutionVerdict.Accepted, ExecutorRig.Owner);

        var result = await Best(rig);

        Assert.Equal("anthropic-api", result.ExecutorId);
    }

    [Fact]
    public async Task Owner_pin_beats_the_computed_order()
    {
        using var rig = ReadyRig();
        rig.Store.SetPinnedOrder(ExecutorCapabilities.Research, ["anthropic-api"]);

        var result = await Best(rig);

        Assert.Equal("anthropic-api", result.ExecutorId);
    }

    [Fact]
    public async Task Excluded_executor_is_never_chosen_nor_run_by_id()
    {
        using var rig = ReadyRig();
        rig.Store.SetExcluded("ryzhuk-os", true);

        var best = await Best(rig);
        var direct = await rig.RunAsync("ryzhuk-os");

        Assert.Equal("anthropic-api", best.ExecutorId);
        Assert.Equal(ExecutionStatus.Refused, direct.Status);
        Assert.Equal("excluded_by_owner", direct.ReasonCode);
        Assert.Empty(rig.StrongClient.Calls);
    }

    [Fact]
    public async Task Exclusion_set_after_the_owner_approved_still_blocks_the_approved_run()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        var asked = await rig.RunAsync("anthropic-api");
        Assert.Equal(ExecutionStatus.ApprovalRequired, asked.Status);

        rig.Store.SetExcluded("anthropic-api", true);
        await rig.Approvals.ApproveAsync(asked.ApprovalId!, null, null, CancellationToken.None);

        Assert.Empty(rig.Http.Requests);
        Assert.Equal("excluded_by_owner", rig.Store.Get(asked.RunId)!.ReasonCode);
    }

    [Fact]
    public async Task Package_budget_bounds_the_whole_chain()
    {
        using var rig = ReadyRig();
        rig.Store.SetPinnedOrder(ExecutorCapabilities.Research, ["anthropic-api", "ryzhuk-os"]);
        rig.Http.Responder = _ => FakeExecutorHttp.AnthropicOk("");

        // anthropic burns its 0.10 estimate on an empty answer; 0.12 - 0.10 = 0.02 left, below ryzhuk-os's 0.05.
        var result = await Best(rig, ExecutorRig.Package(maxEur: 0.12m));

        Assert.Equal("owner_request", result.ReasonCode);
        Assert.Empty(rig.StrongClient.Calls);
    }

    [Fact]
    public async Task Rules_survive_a_new_store_over_the_same_data()
    {
        using var rig = ReadyRig();
        rig.Store.SetPinnedOrder(ExecutorCapabilities.Code, ["claude-code", "codex-cli"]);
        rig.Store.SetExcluded("openai-api", true);

        var again = new ExecutionStore(rig.Paths);

        Assert.Equal(["claude-code", "codex-cli"], again.PinnedOrder(ExecutorCapabilities.Code));
        Assert.Contains("openai-api", again.ExcludedExecutors());
        again.SetExcluded("openai-api", false);
        Assert.Empty(again.ExcludedExecutors());
    }
}
