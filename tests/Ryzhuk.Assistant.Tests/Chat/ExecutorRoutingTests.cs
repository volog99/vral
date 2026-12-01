using System.Text.Json;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Executors;
using Ryzhuk.Assistant.Tests.Policy;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>EXEC1b: code, research, planning and review owner requests reach an executor through <see cref="ExecutionService"/>, never the local model.</summary>
public sealed partial class ExecutorRoutingTests
{
    private const string CodeRequest = "scrivi una funzione che ordina una lista";

    [Fact]
    public async Task Code_request_never_reaches_ollama_for_execution()
    {
        using var rig = new RoutingRig();
        rig.Fake.Output = _ => ExecutorOutput.Done("Ecco la funzione ordinata.", 0m);

        var result = await rig.Chat.SendAsync(CodeRequest);

        Assert.Equal("Ecco la funzione ordinata.", result.Response!.Reply);
        Assert.Equal(1, rig.Fake.Runs);
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
        Assert.Empty(rig.Exec.StrongClient.Calls);
        // Production defaults: the package carries the real default budget and the owner's own words as goal.
        Assert.Equal(ExecutorCapabilities.Code, rig.Fake.LastPackage!.Capability);
        Assert.Equal(TaskBudget.Default, rig.Fake.LastPackage.Budget);
        Assert.Equal(CodeRequest, rig.Fake.LastPackage.Goal);
        Assert.NotEmpty(rig.Fake.LastPackage.SuccessCriteria);
    }

    [Theory]
    [InlineData("fammi una ricerca approfondita sui database vettoriali", ExecutorCapabilities.Research)]
    [InlineData("pianifica la settimana di lavoro", ExecutorCapabilities.Planning)]
    [InlineData("rivedi questo testo con attenzione", ExecutorCapabilities.Review)]
    public async Task Other_heavy_capabilities_also_go_to_the_executor(string text, ExecutorCapabilities expected)
    {
        using var rig = new RoutingRig();

        var result = await rig.Chat.SendAsync(text);

        Assert.Equal("Risposta dell'esecutore.", result.Response!.Reply);
        Assert.Equal(expected, rig.Fake.LastPackage!.Capability);
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
    }

    [Fact]
    public async Task Simple_owner_question_still_gets_the_local_answer()
    {
        using var rig = new RoutingRig();

        var result = await rig.Chat.SendAsync("che ore sono");

        Assert.Equal(rig.Chat.Client.Answer, result.Response!.Reply);
        Assert.Single(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
        Assert.Equal(0, rig.Fake.Runs);
        Assert.Empty(rig.ChatAuditOf("chat.route"));
    }

    [Fact]
    public async Task Non_owner_code_request_runs_nothing()
    {
        using var rig = new RoutingRig();

        var result = await rig.Chat.SendAsync(CodeRequest, origin: ChatRig.Untrusted);

        Assert.Equal(ChatService.NotOwnerExecutorNotice, result.Response!.Reply);
        Assert.Equal(0, rig.Fake.Runs);
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
        Assert.Empty(rig.Exec.StrongClient.Calls);
        Assert.Contains(rig.ChatAuditOf("chat.route"), r => r.Outcome == "deny" && r.Detail.Contains("route=executor", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Non_owner_simple_message_is_still_answered_locally()
    {
        using var rig = new RoutingRig();

        var result = await rig.Chat.SendAsync("grazie", origin: ChatRig.Untrusted);

        Assert.Equal(rig.Chat.Client.Answer, result.Response!.Reply);
        Assert.Equal(0, rig.Fake.Runs);
    }

    [Fact]
    public async Task No_executors_configured_gives_notice_not_local_attempt()
    {
        using var rig = new RoutingRig(withExecutions: false);

        var result = await rig.Chat.SendAsync(CodeRequest);

        Assert.Equal(ChatService.NoExecutorNotice, result.Response!.Reply);
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
        Assert.Contains(rig.ChatAuditOf("chat.route"), r => r.Outcome == "deny");
    }

    [Fact]
    public async Task Approval_and_refusal_do_not_fall_back_to_local()
    {
        // The owner has to approve first: the reply carries the approval id, nothing ran.
        using (var asking = new RoutingRig())
        {
            asking.Exec.Policy.Outcome = PolicyOutcome.RequireApproval;
            var result = await asking.Chat.SendAsync(CodeRequest);

            var approval = Assert.Single(asking.Exec.Approvals.ListPending());
            Assert.Contains(approval.Id, result.Response!.Reply, StringComparison.Ordinal);
            Assert.Contains("serve la tua approvazione", result.Response.Reply, StringComparison.Ordinal);
            Assert.Equal(0, asking.Fake.Runs);
            Assert.Empty(asking.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
        }

        // Policy says no: an Italian notice, no run, no local attempt.
        using (var denied = new RoutingRig())
        {
            denied.Exec.Policy.Outcome = PolicyOutcome.Deny;
            var result = await denied.Chat.SendAsync(CodeRequest);

            Assert.Contains("politica", result.Response!.Reply, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, denied.Fake.Runs);
            Assert.Empty(denied.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
            Assert.Contains(denied.ChatAuditOf("chat.route"), r => r.Outcome == "deny" && r.Detail.Contains("code=policy_denied", StringComparison.Ordinal));
        }

        // The estimate is over the package budget (0.25): no executor can take it, nothing is spent. EXEC2 review: that is a refusal naming the budget, not an owner request.
        using var expensive = new RoutingRig(estimateEur: 0.30m, perUse: true);
        expensive.Exec.AllowSpend();
        var overBudget = await expensive.Chat.SendAsync(CodeRequest);

        Assert.Equal(0, expensive.Fake.Runs);
        Assert.Empty(expensive.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
        Assert.Contains("budget", overBudget.Response!.Reply, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(expensive.Exec.Approvals.ListPending());
        Assert.Empty(expensive.Exec.Budget.GetSummary(RoutingRig.Owner, "corr-dump").Entries);
    }

    [Fact]
    public async Task Failed_run_does_not_fall_back_to_local()
    {
        using var rig = new RoutingRig();
        rig.Fake.Output = _ => ExecutorOutput.Fail("provider_error");

        var result = await rig.Chat.SendAsync(CodeRequest);

        // EXEC2a: the last executor failing ends the chain in a request to the owner, never in a local attempt.
        Assert.Contains("serve una tua decisione", result.Response!.Reply, StringComparison.Ordinal);
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
        Assert.Contains(rig.ChatAuditOf("chat.route"), r => r.Outcome == "require_approval");
    }

    [Fact]
    public async Task Submitted_work_is_answered_with_ids_only()
    {
        using var rig = new RoutingRig();
        rig.Fake.Output = _ => new ExecutorOutput(ExecutionStatus.Submitted, "submitted", "", 0m, ExternalRef: "ct-0123456789ab", ApprovalId: "appr-test");

        var result = await rig.Chat.SendAsync(CodeRequest);

        Assert.Contains("ct-0123456789ab", result.Response!.Reply, StringComparison.Ordinal);
        Assert.Contains("appr-test", result.Response.Reply, StringComparison.Ordinal);
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
    }

    [Fact]
    public async Task Deterministic_verification_sets_verdict()
    {
        using var accepted = new RoutingRig();
        await accepted.Chat.SendAsync(CodeRequest);
        var acceptedRun = Assert.Single(accepted.Exec.AuditOf("executor.verdict"));
        Assert.Contains("verdict=Accepted", acceptedRun.Detail, StringComparison.Ordinal);
        Assert.Equal(ExecutionVerdict.Accepted, accepted.Exec.Service.GetResult(RunIdOf(acceptedRun))!.Verdict);

        foreach (var empty in new[] { "", "   \n\t " })
        {
            using var rejected = new RoutingRig();
            rejected.Fake.Output = _ => ExecutorOutput.Done(empty, 0m);

            var result = await rejected.Chat.SendAsync(CodeRequest);

            var verdict = Assert.Single(rejected.Exec.AuditOf("executor.verdict"));
            Assert.Contains("verdict=Rejected", verdict.Detail, StringComparison.Ordinal);
            Assert.Equal(ExecutionVerdict.Rejected, rejected.Exec.Service.GetResult(RunIdOf(verdict))!.Verdict);
            Assert.Equal(ChatService.EmptyExecutorNotice, result.Response!.Reply);
            Assert.Empty(rejected.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
            Assert.Contains(rejected.ChatAuditOf("chat.route"), r => r.Outcome == "rejected");
        }
    }

    [Fact]
    public async Task Route_audit_has_no_text()
    {
        const string questionSentinel = "SENTINEL-QUESTION-TEXT-7a2e";
        const string artifactSentinel = "SENTINEL-ARTIFACT-OUT-91cf";
        using var rig = new RoutingRig();
        rig.Fake.Output = _ => ExecutorOutput.Done(artifactSentinel, 0m);

        var result = await rig.Chat.SendAsync(CodeRequest + " " + questionSentinel);

        Assert.Equal(artifactSentinel, result.Response!.Reply);
        var route = Assert.Single(rig.ChatAuditOf("chat.route"));
        Assert.Equal("allow", route.Outcome);
        Assert.Contains("route=executor", route.Detail, StringComparison.Ordinal);
        Assert.Contains("capability=Code", route.Detail, StringComparison.Ordinal);
        Assert.Contains("executor=" + rig.Fake.Id, route.Detail, StringComparison.Ordinal);
        foreach (var everything in new[] { rig.ChatAuditDump(), rig.Exec.EverythingStored() })
        {
            Assert.DoesNotContain(questionSentinel, everything, StringComparison.Ordinal);
            Assert.DoesNotContain(artifactSentinel, everything, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Secret_in_question_is_refused()
    {
        using var rig = new RoutingRig();
        rig.Exec.Credentials.Set("anthropic.token", ExecutorRig.Key);

        var result = await rig.Chat.SendAsync(CodeRequest + " " + ExecutorRig.Key);

        Assert.Equal(0, rig.Fake.Runs);
        Assert.Null(rig.Fake.LastPackage);
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
        Assert.Contains("segreto", result.Response!.Reply, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ExecutorRig.Key, result.Response.Reply, StringComparison.Ordinal);
        Assert.Contains(rig.ChatAuditOf("chat.route"), r => r.Detail.Contains("code=secret_in_package", StringComparison.Ordinal));
        foreach (var everything in new[] { rig.ChatAuditDump(), rig.Exec.EverythingStored() })
        {
            Assert.DoesNotContain(ExecutorRig.Key, everything, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_failing_route_audit_does_not_lose_the_finished_work()
    {
        using var rig = new RoutingRig(failRouteAudit: true);

        var result = await rig.Chat.SendAsync(CodeRequest);

        // The executor already ran and booked its own audit (executor.run); the chat.route gap is explicit in the missing record only.
        Assert.Equal("Risposta dell'esecutore.", result.Response!.Reply);
        Assert.Equal(1, rig.Fake.Runs);
        Assert.Single(rig.Exec.AuditOf("executor.run"), r => r.Outcome == "ok");
        Assert.Empty(rig.ChatAuditOf("chat.route"));
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
    }

    [Fact]
    public async Task Cancellation_propagates()
    {
        using var rig = new RoutingRig();
        rig.Fake.Hang = true;
        using var cts = new CancellationTokenSource();
        var run = rig.Chat.SendAsync(CodeRequest, ct: cts.Token);
        Assert.True(await rig.Fake.Started.WaitAsync(TimeSpan.FromSeconds(10)), "the executor must have started");

        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
    }

    [Fact]
    public async Task Concurrent_requests_each_run_once()
    {
        using var rig = new RoutingRig();

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => rig.Chat.SendAsync($"implementa la funzione numero {i}")));

        Assert.All(results, r => Assert.Equal("Risposta dell'esecutore.", r.Response!.Reply));
        Assert.Equal(4, rig.Fake.Runs);
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
    }

    [Fact]
    public async Task Odd_input_is_refused_not_thrown()
    {
        using var rig = new RoutingRig();

        var result = await rig.Chat.SendAsync("scrivi una funzione\0 con un NUL");

        Assert.Equal(0, rig.Fake.Runs);
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
        Assert.NotEmpty(result.Response!.Reply);
    }

    [Fact]
    public async Task Goal_classified_obiettivo_with_planning_keyword_goes_to_executor_not_ollama()
    {
        using var rig = new RoutingRig();
        rig.Chat.Client.ClassifyAs("obiettivo");

        var result = await rig.Chat.SendAsync("pianifica la migrazione del database");

        Assert.Equal("Risposta dell'esecutore.", result.Response!.Reply);
        Assert.Equal(1, rig.Fake.Runs);
        Assert.Equal(ExecutorCapabilities.Planning, rig.Fake.LastPackage!.Capability);
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.PlanKind));
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
        Assert.Null(result.Response.ProposalId);
        Assert.Contains(rig.ChatAuditOf("chat.route"), r => r.Detail.Contains("route=executor", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Non_owner_goal_with_planning_keyword_runs_nothing_and_drafts_no_plan()
    {
        using var rig = new RoutingRig();
        rig.Chat.Client.ClassifyAs("obiettivo");

        var result = await rig.Chat.SendAsync("pianifica la migrazione del database", origin: ChatRig.Untrusted);

        Assert.Equal(ChatService.NotOwnerExecutorNotice, result.Response!.Reply);
        Assert.Equal(0, rig.Fake.Runs);
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.PlanKind));
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
    }

    [Fact]
    public async Task Goal_without_router_keyword_keeps_local_plan()
    {
        using var rig = new RoutingRig();
        rig.Chat.Client.ClassifyAs("obiettivo");

        var result = await rig.Chat.SendAsync("voglio correre una maratona");

        Assert.NotNull(result.Response!.ProposalId);
        Assert.Single(rig.Chat.Client.CallsOf(FakeChatClient.PlanKind));
        Assert.Equal(0, rig.Fake.Runs);
        Assert.Empty(rig.ChatAuditOf("chat.route"));
    }

    [Fact]
    public async Task Over_long_goal_is_refused_not_truncated()
    {
        using var rig = new RoutingRig();
        rig.Exec.Chat.MaxMessageChars = 20000;
        rig.Exec.Credentials.Set("anthropic.token", ExecutorRig.Key);
        // The credential starts a few characters before the 8000 cut: a truncated copy would carry only its first half past the whole-value scan.
        var prefix = CodeRequest + " " + new string('x', TaskPackageValidator.MaxGoalChars - CodeRequest.Length - 1 - 10);
        var text = prefix + ExecutorRig.Key + " " + new string('y', 200);
        Assert.True(text.Length > TaskPackageValidator.MaxGoalChars && prefix.Length + 10 == TaskPackageValidator.MaxGoalChars);

        var result = await rig.Chat.SendAsync(text);

        Assert.Equal(ChatService.GoalTooLongNotice, result.Response!.Reply);
        Assert.Equal(0, rig.Fake.Runs);
        Assert.Null(rig.Fake.LastPackage);
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
        Assert.Empty(rig.Exec.StrongClient.Calls);
        Assert.DoesNotContain(ExecutorRig.Key, rig.ChatAuditDump() + rig.Exec.EverythingStored(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Over_long_memory_is_omitted_not_cut()
    {
        using var rig = new RoutingRig(memoryPromptMaxChars: 20000);
        for (var i = 0; i < 4; i++)
        {
            var created = rig.Memory.Create(new MemoryCreateRequest("preference", $"regola {i} " + new string('r', 1900), null, null, PreferenceClasses.Regola), RoutingRig.Owner, "corr-mem");
            Assert.Equal(MemoryOutcome.Ok, created.Outcome);
        }

        var block = await rig.Memory.BuildPromptBlockAsync(CodeRequest, CancellationToken.None);
        Assert.True(block.Length > TaskPackageValidator.MaxMemoryChars, "the memory block must exceed the executor limit for this test to mean anything");

        var result = await rig.Chat.SendAsync(CodeRequest);

        Assert.Equal("Risposta dell'esecutore.", result.Response!.Reply);
        Assert.Equal(1, rig.Fake.Runs);
        Assert.Equal("", rig.Fake.LastPackage!.MemoryContext);
        Assert.Equal(CodeRequest, rig.Fake.LastPackage.Goal);
    }

    [Fact]
    public async Task Spend_gate_refusal_gives_the_budget_notice_not_a_local_answer()
    {
        // An executor IS selected (estimate 0.10 is within the 0.25 package budget) and the owner's spend mode then forbids the spend.
        using var rig = new RoutingRig(estimateEur: 0.10m, perUse: true);
        rig.Exec.SetBudget("forbidden");

        var result = await rig.Chat.SendAsync(CodeRequest);

        Assert.Contains("Il budget", result.Response!.Reply, StringComparison.Ordinal);
        Assert.Equal(0, rig.Fake.Runs);
        Assert.Empty(rig.Chat.Client.CallsOf(FakeChatClient.AnswerKind));
        Assert.Contains(rig.ChatAuditOf("chat.route"), r => r.Outcome == "deny" && r.Detail.Contains("code=budget_denied", StringComparison.Ordinal));
        Assert.Empty(rig.Exec.Budget.GetSummary(RoutingRig.Owner, "corr-dump").Entries);
    }

    [GeneratedRegex("run=(run-[0-9a-f]+)", RegexOptions.CultureInvariant)]
    private static partial Regex RunIdPattern();

    private static string RunIdOf(AuditRecord record) => RunIdPattern().Match(record.Detail).Groups[1].Value;

    /// <summary>Scripted executor: counts runs, records the package, answers what the test says. No process, no network.</summary>
    private sealed class FakeExecutor(decimal estimateEur, bool perUse) : IExecutor
    {
        private int _runs;

        public Func<TaskPackage, ExecutorOutput> Output { get; set; } = _ => ExecutorOutput.Done("Risposta dell'esecutore.", 0m);

        /// <summary>The run waits until the caller cancels it.</summary>
        public bool Hang { get; set; }

        public SemaphoreSlim Started { get; } = new(0);

        public TaskPackage? LastPackage { get; private set; }

        public int Runs => Volatile.Read(ref _runs);

        public string Id => "fake-exec";

        public string DisplayName => "Esecutore finto";

        public ExecutorKind Kind => ExecutorKind.Api;

        public ExecutorCapabilities Capabilities => ExecutorCapabilities.Code | ExecutorCapabilities.Research | ExecutorCapabilities.Planning | ExecutorCapabilities.Review | ExecutorCapabilities.Writing;

        public ExecutorCostModel CostModel => perUse ? ExecutorCostModel.PerUse : ExecutorCostModel.Subscription;

        public string PolicyCapability => "network_access";

        public RiskClass Risk => RiskClass.G1SafeOptimization;

        public bool ApprovesItself => false;

        public Task<ExecutorAvailability> GetAvailabilityAsync(CancellationToken ct) => Task.FromResult(ExecutorAvailability.Yes);

        public decimal EstimateCostEur(TaskPackage package) => estimateEur;

        public string? RejectPackage(TaskPackage package) => null;

        public async Task<ExecutorOutput> ExecuteAsync(TaskPackage package, ExecutorRunContext context, CancellationToken ct)
        {
            Interlocked.Increment(ref _runs);
            LastPackage = package;
            Started.Release();
            if (Hang)
            {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            }

            return Output(package);
        }
    }

    /// <summary>An audit ledger whose <c>chat.route</c> write fails (disk full, locked file): everything else is written normally.</summary>
    private sealed class RouteFailingLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            action == "chat.route" ? throw new IOException("audit write failed") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }

    /// <summary>The real <see cref="ExecutionService"/> (real gates, store, ledger) over one fake executor, behind a real <see cref="ChatService"/> with a fake Ollama.</summary>
    private sealed class RoutingRig : IDisposable
    {
        private readonly string _chatRoot = Path.Combine(Path.GetTempPath(), "rz-route-" + Guid.NewGuid().ToString("n"));

        public RoutingRig(bool withExecutions = true, decimal estimateEur = 0m, bool perUse = false, bool failRouteAudit = false, int memoryPromptMaxChars = 0, bool selfCheck = false, bool withUsage = false, Ryzhuk.Assistant.Core.Cache.CallCache? cache = null, Ryzhuk.Assistant.Core.Identity.IdentityPromptSource? identity = null)
        {
            Exec = new ExecutorRig(cache: cache, withUsage: withUsage);
            Fake = new FakeExecutor(estimateEur, perUse);
            var service = Service = new ExecutionService(
                new ExecutorRegistry([Fake], Exec.Store), Exec.Store, Exec.Gateway, Exec.Budget, Exec.Approvals, Exec.Audit, Exec.Policy, Exec.Credentials, Exec.OwnerToken, cache: cache);
            Directory.CreateDirectory(_chatRoot);
            var paths = new AssistantDataPaths(_chatRoot);
            ChatAudit = failRouteAudit ? new RouteFailingLedger(paths) : new AuditLedger(paths);
            var client = new FakeChatClient();
            var invoker = new ChatModelInvoker(client, Exec.Chat, usage: Exec.Usage);
            var store = new ConversationStore(paths);
            var memorySettings = memoryPromptMaxChars > 0 ? new MemorySettings { PromptMaxChars = memoryPromptMaxChars } : new MemorySettings();
            Memory = new MemoryService(new MemoryStore(paths), store, invoker, ChatAudit, memorySettings, HashingMemoryEmbedder.Instance, TestPermissionChecks.Allow, identity);
            Store = store;
            var chatService = new ChatService(new IntentClassifier(invoker), invoker, store, new FakeChatActions(), ChatAudit, Exec.Chat, Memory, Exec.Gateway, withExecutions ? service : null, selfCheck: selfCheck ? new LocalBrainSelfCheckReviewer(invoker) : null);
            Chat = new ChatHarness(chatService, client);
        }

        public static ActionOrigin Owner => ChatRig.Owner;

        public ExecutorRig Exec { get; }

        public FakeExecutor Fake { get; }

        public ExecutionService Service { get; }

        public MemoryService Memory { get; }

        public ConversationStore Store { get; }

        public AuditLedger ChatAudit { get; }

        public ChatHarness Chat { get; }

        public IReadOnlyList<AuditRecord> ChatAuditOf(string action) => ChatAudit.ReadAll().Where(r => r.Action == action).ToList();

        public string ChatAuditDump() => JsonSerializer.Serialize(ChatAudit.ReadAll());

        public void Dispose()
        {
            Exec.Dispose();
            TestDirectories.DeleteRecursive(_chatRoot);
        }
    }

    private sealed class ChatHarness(ChatService service, FakeChatClient client)
    {
        public FakeChatClient Client { get; } = client;

        public Task<ChatResult> SendAsync(string text, ActionOrigin? origin = null, CancellationToken ct = default) =>
            service.HandleMessageAsync(null, text, origin ?? ChatRig.Owner, "corr-test", ct);
    }
}
