using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Executors;

/// <summary>
/// SEC1-S3a: the Rule of Two on the executor path. The gate used here asks the REAL <see cref="PolicyEngine"/> (supervised, permission on),
/// so "private data + untrusted input + external effect" becomes ask_always by the production rule, not by a test double.
/// </summary>
public sealed class ExecutionRuleOfTwoTests
{
    private const string MemorySentinel = "MEMORY-SENTINEL-5d1e8a";
    private const string TailSentinel = "TAIL-SENTINEL-77b2c4";

    private static readonly StepFacts Untrusted = new(StepTaint.None, [new LabeledArgument("source_url", TrustLabel.Untrusted)]);
    private static readonly StepFacts Trusted = new(StepTaint.None, [new LabeledArgument("source_url", TrustLabel.Trusted)]);

    private static ExecutorRig ReadyRig()
    {
        var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        return rig;
    }

    private static (ExecutionService Service, EnginePolicyGate Gate) ServiceWithEngine(ExecutorRig rig)
    {
        var gate = new EnginePolicyGate();
        // Built last on purpose: the approval handler of the newest service is the one that runs.
        return (new ExecutionService(rig.Registry, rig.Store, rig.Gateway, rig.Budget, rig.Approvals, rig.Audit, gate, rig.Credentials, rig.OwnerToken), gate);
    }

    private static TaskPackage ApiPackage(string memory = MemorySentinel, string goal = "Riassumi le novita del progetto") =>
        ExecutorRig.Package(goal: goal) with { MemoryContext = memory };

    private static TaskPackage CodePackage(string memory = MemorySentinel) =>
        ExecutorRig.Package(ExecutorCapabilities.Code) with { MemoryContext = memory };

    [Fact]
    public async Task Pending_approval_with_a_marker_is_denied_by_the_sweep_and_others_stay_pending()
    {
        using var rig = ReadyRig();
        var (service, _) = ServiceWithEngine(rig);
        var marked = await service.RunAsync("anthropic-api", ApiPackage(goal: "Titolo: x. " + Ryzhuk.Assistant.Core.Opportunities.OpportunityAnalysisService.GoalMarker), ExecutorRig.Owner, "opp-analysis:o1", CancellationToken.None, Untrusted);
        var other = await service.RunAsync("anthropic-api", ApiPackage(goal: "Altro lavoro"), ExecutorRig.Owner, "corr-other", CancellationToken.None, Untrusted);

        var denied = service.DenyPendingMatching(p => p.Goal.Contains(Ryzhuk.Assistant.Core.Opportunities.OpportunityAnalysisService.GoalMarker, StringComparison.Ordinal), []);

        Assert.Equal([marked.ApprovalId!], denied);
        Assert.Equal(ApprovalState.Denied, rig.Approvals.Get(marked.ApprovalId!)!.State);
        Assert.Equal(other.ApprovalId, Assert.Single(rig.Approvals.ListPending()).Id);
        Assert.Empty(service.DenyPendingMatching(p => p.Goal.Contains(Ryzhuk.Assistant.Core.Opportunities.OpportunityAnalysisService.GoalMarker, StringComparison.Ordinal), []));
    }

    [Fact]
    public async Task Trifecta_requires_owner_approval_even_when_policy_allows()
    {
        using var rig = ReadyRig();
        var (service, gate) = ServiceWithEngine(rig);

        var result = await service.RunAsync("anthropic-api", ApiPackage(), ExecutorRig.Owner, "corr-r2", CancellationToken.None, Untrusted);

        Assert.Equal(ExecutionStatus.ApprovalRequired, result.Status);
        Assert.Empty(rig.Http.Requests);
        var pending = Assert.Single(rig.Approvals.ListPending());
        Assert.Equal(result.ApprovalId, pending.Id);
        Assert.Contains("regola dei due", pending.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.True(gate.Decisions.Single().AskAlways);
        var audit = Assert.Single(rig.AuditOf("executor.run"));
        Assert.Equal("require_approval", audit.Outcome);
        Assert.Equal("rule_of_two", audit.Reason);
    }

    [Fact]
    public async Task Derived_taint_reaches_the_gate()
    {
        using var rig = ReadyRig();
        var withMemory = await rig.RunAsync("anthropic-api", ApiPackage());
        var noMemory = await rig.Service.RunAsync("anthropic-api", ApiPackage(memory: ""), ExecutorRig.Owner, "corr-t", CancellationToken.None, new StepFacts(StepTaint.PrivateData));
        var bare = await rig.Service.RunAsync("anthropic-api", ApiPackage(memory: ""), ExecutorRig.Owner, "corr-t", CancellationToken.None);

        Assert.Equal(ExecutionStatus.Completed, withMemory.Status);
        Assert.Equal(ExecutionStatus.Completed, noMemory.Status);
        Assert.Equal(ExecutionStatus.Completed, bare.Status);
        var facts = rig.Policy.Facts;
        Assert.Equal(StepTaint.PrivateData | StepTaint.ExternalEffect, facts[0]!.Taint);
        Assert.Equal(StepTaint.PrivateData | StepTaint.ExternalEffect, facts[1]!.Taint);
        Assert.Equal(StepTaint.ExternalEffect, facts[2]!.Taint);
    }

    [Fact]
    public async Task Pairs_do_not_trigger()
    {
        using var rig = ReadyRig();
        var (service, _) = ServiceWithEngine(rig);

        var privateAndExternal = await service.RunAsync("anthropic-api", ApiPackage(), ExecutorRig.Owner, "corr-p1", CancellationToken.None, Trusted);
        var untrustedAndExternal = await service.RunAsync("anthropic-api", ApiPackage(memory: ""), ExecutorRig.Owner, "corr-p2", CancellationToken.None, Untrusted);
        var plain = await service.RunAsync("anthropic-api", ApiPackage(), ExecutorRig.Owner, "corr-p3", CancellationToken.None);

        Assert.All(new[] { privateAndExternal, untrustedAndExternal, plain }, r => Assert.Equal(ExecutionStatus.Completed, r.Status));
        Assert.Equal(3, rig.Http.Requests.Count);
        Assert.Empty(rig.Approvals.ListPending());
    }

    [Fact]
    public async Task Self_approving_executor_still_asks()
    {
        using var rig = new ExecutorRig();
        var (service, _) = ServiceWithEngine(rig);

        var clean = await service.RunAsync("claude-code", CodePackage(), ExecutorRig.Owner, "corr-s1", CancellationToken.None);
        var tainted = await service.RunAsync("claude-code", CodePackage(), ExecutorRig.Owner, "corr-s2", CancellationToken.None, Untrusted);

        Assert.Equal(ExecutionStatus.Submitted, clean.Status);
        Assert.Equal(ExecutionStatus.ApprovalRequired, tainted.Status);
        Assert.Single(rig.Submitter.Submitted);
        var pending = Assert.Single(rig.Approvals.ListPending());
        Assert.Equal(tainted.ApprovalId, pending.Id);
    }

    [Fact]
    public async Task Approved_trifecta_runs_once()
    {
        using var rig = ReadyRig();
        var (service, gate) = ServiceWithEngine(rig);
        var first = await service.RunAsync("anthropic-api", ApiPackage(), ExecutorRig.Owner, "corr-a", CancellationToken.None, Untrusted);
        Assert.Empty(rig.Http.Requests);

        var approved = await rig.Approvals.ApproveAsync(first.ApprovalId!, null, null, CancellationToken.None);
        var replay = await rig.Approvals.ApproveAsync(first.ApprovalId!, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, replay.Outcome);
        Assert.Single(rig.Http.Requests);
        // The approved re-run asked the gate again with the same facts (it did not drop them) and saw ask_always again.
        Assert.Equal(2, gate.Facts.Count);
        Assert.Equal(gate.Facts[0]!.Taint, gate.Facts[1]!.Taint);
        Assert.Equal(["source_url"], gate.Facts[1]!.Arguments!.Select(a => a.Name));
        Assert.All(gate.Decisions, d => Assert.True(d.AskAlways));
        Assert.Contains(rig.AuditOf("executor.run"), r => r.Outcome == "ok");
    }

    [Fact]
    public void Binding_hash_covers_taint_not_values()
    {
        var package = ApiPackage();
        string Hash(StepFacts? facts) => ExecutionService.BindingHash(new ExecutorApprovalRequest("run-1", "anthropic-api", package, 0.10m, facts));

        var clean = Hash(null);
        var tainted = Hash(Untrusted);

        Assert.NotEqual(clean, tainted);
        Assert.Equal(tainted, Hash(new StepFacts(StepTaint.None, [new LabeledArgument("source_url", TrustLabel.Untrusted)])));
        Assert.NotEqual(Hash(Trusted), tainted);
        Assert.NotEqual(clean, Hash(new StepFacts(StepTaint.PrivateData)));
        Assert.NotEqual(Hash(new StepFacts(StepTaint.PrivateData)), Hash(new StepFacts(StepTaint.UntrustedInput)));
        Assert.NotEqual(tainted, Hash(new StepFacts(StepTaint.None, [new LabeledArgument("other", TrustLabel.Untrusted)])));
        // Empty facts add nothing: a clean step hashes as it did before facts existed.
        Assert.Equal(clean, Hash(new StepFacts()));
        // Length-prefixed names: moving a character between neighbours changes the hash.
        Assert.NotEqual(
            Hash(new StepFacts(StepTaint.None, [new LabeledArgument("ab", TrustLabel.Trusted), new LabeledArgument("c", TrustLabel.Trusted)])),
            Hash(new StepFacts(StepTaint.None, [new LabeledArgument("a", TrustLabel.Trusted), new LabeledArgument("bc", TrustLabel.Trusted)])));
        // Only names and labels are in the canonical text: there is nowhere for a value to be.
        Assert.Equal("\nfacts:0\n10:source_url:1", StepFacts.Canonical(Untrusted));
    }

    [Fact]
    public async Task An_approval_for_other_facts_cannot_run_the_step()
    {
        using var rig = ReadyRig();
        var (service, _) = ServiceWithEngine(rig);
        var clean = await service.RunAsync("anthropic-api", ApiPackage(), ExecutorRig.Owner, "corr-c", CancellationToken.None, Trusted);
        var asked = await service.RunAsync("anthropic-api", ApiPackage(), ExecutorRig.Owner, "corr-d", CancellationToken.None, Untrusted);
        var store = new ApprovalStore(rig.Paths);
        // Force an approval for the tainted step, then strip its facts from the payload (and the reverse for a clean one).
        var record = store.Get(asked.ApprovalId!)!;
        using var doc = JsonDocument.Parse(record.PayloadJson);
        var stripped = record.PayloadJson.Replace(",\"facts\":" + doc.RootElement.GetProperty("facts").GetRawText(), "", StringComparison.Ordinal);
        Assert.NotEqual(record.PayloadJson, stripped);
        store.Update(record with { PayloadJson = stripped });

        await rig.Approvals.ApproveAsync(asked.ApprovalId!, null, null, CancellationToken.None);

        Assert.Equal(ExecutionStatus.Completed, clean.Status);
        Assert.Single(rig.Http.Requests); // only the clean run
        Assert.Contains(rig.AuditOf("executor.run"), r => r.Outcome == "deny" && r.Reason == "approval_mismatch");
    }

    [Fact]
    public async Task Legacy_and_malformed_payloads()
    {
        using var rig = ReadyRig();
        var (service, _) = ServiceWithEngine(rig);
        var package = ApiPackage();
        // A payload as stored before facts existed, bound by the hash formula of that time.
        var legacyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("anthropic-api\n0.1\n" + JsonSerializer.Serialize(package, RyzhukJson.Options))));
        var legacy = rig.Approvals.Enqueue(
            ApprovalKind.Cost, "executor:run-legacy", legacyHash, "owner", "legacy", ExecutionService.ApprovalActionKind,
            JsonSerializer.Serialize(new { RunId = "run-legacy", ExecutorId = "anthropic-api", Package = package, EstimateEur = 0.10m }, RyzhukJson.Options), snapshotRequired: false);

        await rig.Approvals.ApproveAsync(legacy.Id, null, null, CancellationToken.None);

        Assert.Single(rig.Http.Requests);
        Assert.DoesNotContain(rig.AuditOf("executor.run"), r => r.Reason == "invalid_request");

        foreach (var bad in new[] { "{\"taint\":99}", "{\"arguments\":[{\"name\":\"x\",\"label\":7}]}", "{\"arguments\":[{\"name\":\"\",\"label\":1}]}", "{\"arguments\":[null]}", "\"garbage\"", "{\"taint\":\"x\"}" })
        {
            var payload = "{\"run_id\":\"run-bad\",\"executor_id\":\"anthropic-api\",\"package\":" + JsonSerializer.Serialize(package, RyzhukJson.Options) + ",\"estimate_eur\":0.1,\"facts\":" + bad + "}";
            var forged = rig.Approvals.Enqueue(ApprovalKind.Cost, "executor:run-bad", "AB", "owner", "bad", ExecutionService.ApprovalActionKind, payload, snapshotRequired: false);

            await rig.Approvals.ApproveAsync(forged.Id, null, null, CancellationToken.None);
        }

        Assert.Single(rig.Http.Requests);
        Assert.Equal(6, rig.AuditOf("executor.run").Count(r => r.Reason == "invalid_request"));
    }

    [Fact]
    public async Task Invalid_facts_from_a_caller_are_refused_before_any_gate()
    {
        using var rig = ReadyRig();

        var result = await rig.Service.RunAsync("anthropic-api", ApiPackage(), ExecutorRig.Owner, "corr-i", CancellationToken.None, new StepFacts((StepTaint)64));

        Assert.Equal(ExecutionStatus.Refused, result.Status);
        Assert.Equal("invalid_request", result.ReasonCode);
        Assert.Equal(0, rig.Policy.Calls);
        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task Untrusted_origin_never_runs_without_approval()
    {
        using var rig = ReadyRig();
        var (service, _) = ServiceWithEngine(rig);
        var untrusted = new ActionOrigin { Type = ActionOriginType.UntrustedContent, SourceRef = "web" };

        var api = await service.RunAsync("anthropic-api", ApiPackage(), untrusted, "corr-u1", CancellationToken.None);
        var coding = await service.RunAsync("claude-code", CodePackage(), untrusted, "corr-u2", CancellationToken.None);

        Assert.Equal(ExecutionStatus.ApprovalRequired, api.Status);
        Assert.Equal(ExecutionStatus.ApprovalRequired, coding.Status);
        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.Submitter.Submitted);
        Assert.Equal(2, rig.Approvals.ListPending().Count);

        // Fail closed: a gate that throws is a refusal, never a run.
        rig.Policy.Throw = new InvalidOperationException("boom");
        var failing = new ExecutionService(rig.Registry, rig.Store, rig.Gateway, rig.Budget, rig.Approvals, rig.Audit, rig.Policy, rig.Credentials, rig.OwnerToken);
        var refused = await failing.RunAsync("anthropic-api", ApiPackage(), ExecutorRig.Owner, "corr-u3", CancellationToken.None, Untrusted);
        Assert.Equal("policy_error", refused.ReasonCode);
        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task Run_best_does_not_fall_through_an_ask_always()
    {
        using var rig = ReadyRig();
        var (service, _) = ServiceWithEngine(rig);

        var result = await service.RunBestAsync(ApiPackage(), ExecutorRig.Owner, "corr-b", CancellationToken.None, Untrusted);

        Assert.Equal(ExecutionStatus.ApprovalRequired, result.Status);
        Assert.Empty(rig.Http.Requests);
        Assert.Single(rig.Approvals.ListPending());
    }

    [Fact]
    public async Task Values_and_memory_are_not_in_audit_or_approval_text()
    {
        using var rig = ReadyRig();
        var (service, _) = ServiceWithEngine(rig);
        var goal = new string('g', 80) + TailSentinel; // the approval preview stops at 60 characters

        var result = await service.RunAsync("anthropic-api", ApiPackage(goal: goal), ExecutorRig.Owner, "corr-v", CancellationToken.None, Untrusted);

        Assert.Equal(ExecutionStatus.ApprovalRequired, result.Status);
        var everything = rig.EverythingStored() + JsonSerializer.Serialize(result);
        Assert.DoesNotContain(MemorySentinel, everything, StringComparison.Ordinal);
        Assert.DoesNotContain(TailSentinel, everything, StringComparison.Ordinal);
    }

    /// <summary>The production decision function (<see cref="PolicyEngine.Decide"/>) behind the executor gate seam; records what it was asked.</summary>
    private sealed class EnginePolicyGate : IExecutorPolicyGate
    {
        public List<StepFacts?> Facts { get; } = [];

        public List<PolicyDecision> Decisions { get; } = [];

        public PolicyDecision Evaluate(ActionOrigin origin, IExecutor executor, StepFacts? facts = null)
        {
            Facts.Add(facts);
            var decision = PolicyEngine.Decide(new PolicyEvaluationRequest
            {
                Origin = origin,
                Mode = AutonomyMode.Supervised,
                RiskClass = executor.Risk,
                Permission = PermissionState.On(),
                Capability = executor.PolicyCapability,
                Taint = facts?.Taint ?? StepTaint.None,
                Arguments = facts?.Arguments ?? [],
            });
            Decisions.Add(decision);
            return decision;
        }
    }
}

/// <summary>SEC1-S3a on the real host: the production gate, a real <see cref="AssistantService"/> with its default configuration, stop and pause.</summary>
[Trait("Category", "Slow")]
public sealed class ExecutionRuleOfTwoHostTests : IDisposable
{
    private const string MemorySentinel = "HOST-MEMORY-SENTINEL-3e9f";
    private const string TailSentinel = "HOST-TAIL-SENTINEL-61ad";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-r2-" + Guid.NewGuid().ToString("n"));
    private static readonly StepFacts Untrusted = new(StepTaint.None, [new LabeledArgument("source_url", TrustLabel.Untrusted)]);

    public ExecutionRuleOfTwoHostTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private async Task<WebApplication> StartAsync()
    {
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services =>
            {
                services.RemoveAll<ICodingAgentProviderAdapter>();
                services.AddSingleton<ICodingAgentProviderAdapter>(new FakeProviderAdapter(CodingAgentProvider.ClaudeCode, CodingAgentAvailability.Available));
                services.AddSingleton<ICodingAgentProviderAdapter>(new FakeProviderAdapter(CodingAgentProvider.OpenAiCodex, CodingAgentAvailability.Missing));
                services.RemoveAll<IExecutorHttp>();
                services.AddSingleton<IExecutorHttp>(new FakeExecutorHttp());
            });
        await app.StartAsync();
        return app;
    }

    private static TaskPackage CodePackage(string goal = "Correggi il test") =>
        new(ExecutorCapabilities.Code, goal, MemorySentinel, "build verde", TaskBudget.Default, "diff");

    [Fact]
    public async Task Production_gate_marks_ask_always()
    {
        var app = await StartAsync();
        await using var stop = app;
        var gate = app.Services.GetRequiredService<IExecutorPolicyGate>();
        var registry = app.Services.GetRequiredService<ExecutorRegistry>();
        var owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
        var trifecta = new StepFacts(StepTaint.PrivateData | StepTaint.UntrustedInput | StepTaint.ExternalEffect);

        foreach (var executor in registry.All)
        {
            var decision = gate.Evaluate(owner, executor, trifecta);
            Assert.Equal(PolicyOutcome.RequireApproval, decision.Decision);
            Assert.True(decision.AskAlways, executor.Id);
            // A pair, and the same executor without facts, keep today's answer.
            Assert.False(gate.Evaluate(owner, executor, new StepFacts(StepTaint.PrivateData | StepTaint.ExternalEffect)).AskAlways);
            Assert.False(gate.Evaluate(owner, executor).AskAlways);
        }

        // End to end: a self-approving executor still gets an owner approval and nothing is submitted.
        var service = app.Services.GetRequiredService<ExecutionService>();
        var result = await service.RunAsync("claude-code", CodePackage(), owner, "corr-host", CancellationToken.None, Untrusted);
        Assert.Equal(ExecutionStatus.ApprovalRequired, result.Status);
        Assert.Contains("regola dei due", Assert.Single(app.Services.GetRequiredService<ApprovalsService>().ListPending()).Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task No_values_in_audit_or_approval_text()
    {
        var app = await StartAsync();
        await using var stop = app;
        var owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
        var service = app.Services.GetRequiredService<ExecutionService>();

        var result = await service.RunAsync("claude-code", CodePackage(new string('g', 80) + TailSentinel), owner, "corr-host-v", CancellationToken.None, Untrusted);

        Assert.Equal(ExecutionStatus.ApprovalRequired, result.Status);
        var everything = JsonSerializer.Serialize(app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Audit.AuditLedger>().ReadAll())
            + JsonSerializer.Serialize(app.Services.GetRequiredService<ApprovalsService>().ListAll()) + JsonSerializer.Serialize(result);
        Assert.DoesNotContain(MemorySentinel, everything, StringComparison.Ordinal);
        Assert.DoesNotContain(TailSentinel, everything, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("emergency_stop")]
    public async Task Stop_still_denies(string how)
    {
        var app = await StartAsync();
        await using var stop = app;
        var owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
        var assistant = app.Services.GetRequiredService<AssistantService>();
        if (how == "pause")
        {
            assistant.Start(owner, "corr-start");
            Assert.False(assistant.Pause(owner, "corr-pause").Conflict);
        }
        else
        {
            assistant.EngageEmergencyStop(owner, "corr-stop");
        }

        var result = await app.Services.GetRequiredService<ExecutionService>().RunAsync("claude-code", CodePackage(), owner, "corr-host-s", CancellationToken.None, Untrusted);

        Assert.Equal(ExecutionStatus.Refused, result.Status);
        Assert.Equal("policy_denied", result.ReasonCode);
        Assert.Empty(app.Services.GetRequiredService<ApprovalsService>().ListPending());
    }
}
