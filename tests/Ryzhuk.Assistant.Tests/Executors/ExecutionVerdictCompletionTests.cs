using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Executors;

/// <summary>QA1c: an Accepted verdict is stored only for a Completed run with an artifact (the shared CompletionVerifier); Rejected and Unverified stay unconditional.</summary>
public sealed class ExecutionVerdictCompletionTests
{
    private const string OutputSentinel = "RUN-OUTPUT-SENTINEL-5e1d";

    private static string Seed(ExecutorRig rig, ExecutionStatus status, bool withArtifact)
    {
        var runId = ExecutionStore.NewRunId();
        var artifact = withArtifact ? rig.Store.WriteArtifact(OutputSentinel) : null;
        rig.Store.Insert(new ExecutionResult(runId, "anthropic-api", status, "ok", 0m, artifact, null, null, ExecutionVerdict.Unverified, rig.Time.GetUtcNow()));
        return runId;
    }

    [Fact]
    public void Accepted_needs_completed_run_with_artifact()
    {
        using var rig = new ExecutorRig();
        var good = Seed(rig, ExecutionStatus.Completed, withArtifact: true);
        var failed = Seed(rig, ExecutionStatus.Failed, withArtifact: true);
        var noArtifact = Seed(rig, ExecutionStatus.Completed, withArtifact: false);
        var submitted = Seed(rig, ExecutionStatus.Submitted, withArtifact: true);

        Assert.True(rig.Service.RecordVerdict(good, ExecutionVerdict.Accepted, ExecutorRig.Owner));
        Assert.Equal(ExecutionVerdict.Accepted, rig.Service.GetResult(good)!.Verdict);

        foreach (var runId in new[] { failed, noArtifact, submitted })
        {
            Assert.False(rig.Service.RecordVerdict(runId, ExecutionVerdict.Accepted, ExecutorRig.Owner));
            Assert.Equal(ExecutionVerdict.Unverified, rig.Service.GetResult(runId)!.Verdict);
        }

        Assert.False(rig.Service.RecordVerdict("run-does-not-exist", ExecutionVerdict.Accepted, ExecutorRig.Owner));
        Assert.False(rig.Service.RecordVerdict(new string('r', 41), ExecutionVerdict.Accepted, ExecutorRig.Owner));
        Assert.False(rig.Service.RecordVerdict(null, ExecutionVerdict.Accepted, ExecutorRig.Owner));
        Assert.False(rig.Service.RecordVerdict("", ExecutionVerdict.Accepted, ExecutorRig.Owner));
    }

    [Fact]
    public void Accepted_denied_is_audited()
    {
        using var rig = new ExecutorRig();
        var failed = Seed(rig, ExecutionStatus.Failed, withArtifact: true);
        var noArtifact = Seed(rig, ExecutionStatus.Completed, withArtifact: false);
        var untrusted = "run-evil\r\n" + new string('z', 60);

        Assert.False(rig.Service.RecordVerdict(failed, ExecutionVerdict.Accepted, ExecutorRig.Owner));
        Assert.False(rig.Service.RecordVerdict(noArtifact, ExecutionVerdict.Accepted, ExecutorRig.Owner));
        Assert.False(rig.Service.RecordVerdict("run-does-not-exist", ExecutionVerdict.Accepted, ExecutorRig.Owner));
        Assert.False(rig.Service.RecordVerdict(untrusted, ExecutionVerdict.Accepted, ExecutorRig.Owner));

        var denies = rig.AuditOf("executor.verdict");
        Assert.Equal(4, denies.Count);
        Assert.All(denies, r =>
        {
            Assert.Equal("deny", r.Outcome);
            Assert.False(string.IsNullOrEmpty(r.Reason));
        });
        Assert.Contains(denies, r => r.Reason == "check_failed");
        Assert.Contains(denies, r => r.Reason == "no_evidence");
        Assert.Empty(rig.AuditOf("execution.verdict"));
        var everything = rig.EverythingStored();
        Assert.DoesNotContain(OutputSentinel, everything, StringComparison.Ordinal);
        Assert.DoesNotContain("run-evil", everything, StringComparison.Ordinal);
    }

    [Fact]
    public void Verdict_audit_uses_one_action_name()
    {
        using var rig = new ExecutorRig();
        var good = Seed(rig, ExecutionStatus.Completed, withArtifact: true);
        var failed = Seed(rig, ExecutionStatus.Failed, withArtifact: true);

        Assert.True(rig.Service.RecordVerdict(good, ExecutionVerdict.Accepted, ExecutorRig.Owner));
        Assert.False(rig.Service.RecordVerdict(failed, ExecutionVerdict.Accepted, ExecutorRig.Owner));

        var records = rig.AuditOf("executor.verdict");
        Assert.Single(records, r => r.Outcome == "ok");
        Assert.Single(records, r => r.Outcome == "deny");
        Assert.Empty(rig.AuditOf("execution.verdict"));
    }

    [Fact]
    public void Accepted_success_is_audited_without_the_output()
    {
        using var rig = new ExecutorRig();
        var good = Seed(rig, ExecutionStatus.Completed, withArtifact: true);

        Assert.True(rig.Service.RecordVerdict(good, ExecutionVerdict.Accepted, ExecutorRig.Owner));

        Assert.Contains(rig.AuditOf("executor.verdict"), r => r.Outcome == "ok" && r.Detail.Contains("run=" + good, StringComparison.Ordinal));
        Assert.DoesNotContain(OutputSentinel, rig.EverythingStored(), StringComparison.Ordinal);
    }

    [Fact]
    public void Rejected_stays_unconditional()
    {
        using var rig = new ExecutorRig();
        var failed = Seed(rig, ExecutionStatus.Failed, withArtifact: false);
        var refused = Seed(rig, ExecutionStatus.Refused, withArtifact: false);

        Assert.True(rig.Service.RecordVerdict(failed, ExecutionVerdict.Rejected, ExecutorRig.Owner));
        Assert.True(rig.Service.RecordVerdict(refused, ExecutionVerdict.Unverified, ExecutorRig.Owner));

        Assert.Equal(ExecutionVerdict.Rejected, rig.Service.GetResult(failed)!.Verdict);
        Assert.DoesNotContain(rig.AuditOf("executor.verdict"), r => r.Outcome == "deny");
        Assert.False(rig.Service.RecordVerdict("run-does-not-exist", ExecutionVerdict.Rejected, ExecutorRig.Owner));
    }

    [Fact]
    public void Accepted_concurrent_is_idempotent()
    {
        using var rig = new ExecutorRig();
        var good = Seed(rig, ExecutionStatus.Completed, withArtifact: true);
        var failed = Seed(rig, ExecutionStatus.Failed, withArtifact: true);

        var good_results = new bool[8];
        var failed_results = new bool[8];
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            good_results[i] = rig.Service.RecordVerdict(good, ExecutionVerdict.Accepted, ExecutorRig.Owner);
            failed_results[i] = rig.Service.RecordVerdict(failed, ExecutionVerdict.Accepted, ExecutorRig.Owner);
        });

        Assert.All(good_results, Assert.True);
        Assert.All(failed_results, Assert.False);
        Assert.Equal(ExecutionVerdict.Accepted, rig.Service.GetResult(good)!.Verdict);
        Assert.Equal(ExecutionVerdict.Unverified, rig.Service.GetResult(failed)!.Verdict);
    }

    [Fact]
    public void A_failing_audit_never_turns_a_deny_into_an_allow()
    {
        using var rig = new ExecutorRig();
        var failed = Seed(rig, ExecutionStatus.Failed, withArtifact: true);
        var service = new ExecutionService(rig.Registry, rig.Store, rig.Gateway, rig.Budget, rig.Approvals, new ThrowingAudit(rig.Paths), rig.Policy, rig.Credentials, rig.OwnerToken);

        Assert.False(service.RecordVerdict(failed, ExecutionVerdict.Accepted, ExecutorRig.Owner));
        Assert.Equal(ExecutionVerdict.Unverified, rig.Service.GetResult(failed)!.Verdict);
    }

    private sealed class ThrowingAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw new IOException("audit sink down");
    }
}
