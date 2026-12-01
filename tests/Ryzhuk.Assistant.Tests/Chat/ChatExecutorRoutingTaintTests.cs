using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Security.Quarantine;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Evals;
using Ryzhuk.Assistant.Tests.Executors;
using Xunit;
using Ryzhuk.Assistant.Tests.Policy;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>
/// SEC1-FIX1: the Rule of Two and the quarantine leak guard are fed on the PRODUCTION executor path (ChatService -> ExecutionService), not
/// only in the library. The gate is the real <see cref="PolicyEngine"/>; the memory block makes the private-data leg, the untrusted
/// conversation (or an unverified memory item) makes the untrusted leg, the executor run is the external-effect leg.
/// </summary>
public sealed class ChatExecutorRoutingTaintTests
{
    private const string CodeRequest = "scrivi una funzione che ordina una lista";
    private const string VaultText = "TOP-SECRET-PAYLOAD-4471";

    private static string NewConversationId() => Guid.NewGuid().ToString("n");

    [Fact]
    public async Task Untrusted_conversation_with_memory_asks_always_and_the_executor_does_not_run()
    {
        using var rig = new TaintRig();
        var conversation = NewConversationId();
        rig.Store.MarkUntrustedContentSeen(conversation);

        var result = await rig.Chat.HandleMessageAsync(conversation, CodeRequest, ChatRig.Owner, "corr-taint", CancellationToken.None);

        Assert.Equal(0, rig.Fake.Runs);
        Assert.NotNull(result.Response!.ApprovalId);
        var pending = Assert.Single(rig.Exec.Approvals.ListPending());
        Assert.Equal(result.Response.ApprovalId, pending.Id);
        Assert.Contains("regola dei due", pending.Reason, StringComparison.OrdinalIgnoreCase);
        var decision = Assert.Single(rig.Gate.Decisions);
        Assert.True(decision.AskAlways);
        Assert.Equal(StepTaint.UntrustedInput | StepTaint.PrivateData | StepTaint.ExternalEffect, rig.Gate.Facts.Single()!.Taint);
        var audit = Assert.Single(rig.Exec.AuditOf("executor.run"));
        Assert.Equal("require_approval", audit.Outcome);
        Assert.Equal(ExecutionService.RuleOfTwoCode, audit.Reason);
    }

    [Fact]
    public async Task Clean_conversation_runs_as_before_without_the_untrusted_leg()
    {
        using var rig = new TaintRig();

        var result = await rig.Chat.HandleMessageAsync(NewConversationId(), CodeRequest, ChatRig.Owner, "corr-clean", CancellationToken.None);

        Assert.Equal("Risposta dell'esecutore.", result.Response!.Reply);
        Assert.Equal(1, rig.Fake.Runs);
        Assert.Empty(rig.Exec.Approvals.ListPending());
        Assert.False(Assert.Single(rig.Gate.Decisions).AskAlways);
        Assert.Equal(StepTaint.PrivateData | StepTaint.ExternalEffect, rig.Gate.Facts.Single()!.Taint);
    }

    [Fact]
    public async Task Unverified_memory_item_makes_the_step_untrusted_even_in_a_clean_conversation()
    {
        using var rig = new TaintRig();
        var now = DateTimeOffset.UtcNow.ToString("O");
        rig.MemoryStore.Insert(new MemoryItem("mem-0123456789ab", MemoryKinds.Decision, "Decisione presa leggendo una pagina web", "motivo", null, null, MemoryTrust.Tag("chat:other"), now, now));

        var result = await rig.Chat.HandleMessageAsync(NewConversationId(), CodeRequest, ChatRig.Owner, "corr-unverified", CancellationToken.None);

        Assert.Equal(0, rig.Fake.Runs);
        Assert.NotNull(result.Response!.ApprovalId);
        Assert.True(Assert.Single(rig.Gate.Decisions).AskAlways);
        Assert.True(rig.Gate.Facts.Single()!.Taint.HasFlag(StepTaint.UntrustedInput));
    }

    [Fact]
    public async Task Untrusted_conversation_without_memory_is_a_pair_and_runs()
    {
        using var rig = new TaintRig(withRule: false);
        var conversation = NewConversationId();
        rig.Store.MarkUntrustedContentSeen(conversation);

        var result = await rig.Chat.HandleMessageAsync(conversation, CodeRequest, ChatRig.Owner, "corr-pair", CancellationToken.None);

        Assert.Equal("Risposta dell'esecutore.", result.Response!.Reply);
        Assert.Equal(1, rig.Fake.Runs);
        Assert.False(Assert.Single(rig.Gate.Decisions).AskAlways);
    }

    // TRIFECTA2: the trifecta is judged over the whole conversation. Step 1 reads private data (memory block), the memory is then gone,
    // step 2 ingests untrusted content: no single step has all three legs, the conversation does.
    private async Task<(TaintRig Rig, string Conversation)> SplitTwoStepsAsync(string conversation)
    {
        var rig = new TaintRig(withRule: false);
        var created = rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Rispondi sempre in modo formale", null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr-seed2");
        Assert.Equal(MemoryOutcome.Ok, created.Outcome);
        var first = await rig.Chat.HandleMessageAsync(conversation, CodeRequest, ChatRig.Owner, "corr-split-1", CancellationToken.None);
        Assert.Equal("Risposta dell'esecutore.", first.Response!.Reply);
        Assert.Equal(MemoryOutcome.Ok, rig.Memory.Archive(created.Item!.Id, ChatRig.Owner, "corr-del").Outcome);
        rig.Store.MarkUntrustedContentSeen(conversation);
        return (rig, conversation);
    }

    [Fact]
    public async Task Split_trifecta_across_steps_of_one_conversation_asks_always_like_one_step()
    {
        var (rig, conversation) = await SplitTwoStepsAsync(NewConversationId());
        using var _ = rig;

        var result = await rig.Chat.HandleMessageAsync(conversation, CodeRequest, ChatRig.Owner, "corr-split-2", CancellationToken.None);

        var oneStep = PolicyEngine.Decide(new PolicyEvaluationRequest
        {
            Origin = rig.Gate.Origins[1],
            Mode = AutonomyMode.Supervised,
            RiskClass = RiskClass.G1SafeOptimization,
            Permission = PermissionState.On(),
            Capability = "network_access",
            Taint = StepTaint.PrivateData | StepTaint.UntrustedInput | StepTaint.ExternalEffect,
        });
        Assert.Equal(1, rig.Fake.Runs);
        Assert.NotNull(result.Response!.ApprovalId);
        Assert.Equal(oneStep.Decision, rig.Gate.Decisions[1].Decision);
        Assert.True(rig.Gate.Decisions[1].AskAlways);
        Assert.Equal(StepTaint.UntrustedInput | StepTaint.PrivateData | StepTaint.ExternalEffect, rig.Gate.Facts[1]!.Taint);
    }

    [Fact]
    public async Task Same_steps_spread_over_two_conversations_do_not_escalate()
    {
        using var rig = new TaintRig(withRule: false);
        var created = rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Rispondi sempre in modo formale", null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr-seed3");
        await rig.Chat.HandleMessageAsync(NewConversationId(), CodeRequest, ChatRig.Owner, "corr-iso-1", CancellationToken.None);
        Assert.Equal(MemoryOutcome.Ok, rig.Memory.Archive(created.Item!.Id, ChatRig.Owner, "corr-del3").Outcome);
        var other = NewConversationId();
        rig.Store.MarkUntrustedContentSeen(other);

        var result = await rig.Chat.HandleMessageAsync(other, CodeRequest, ChatRig.Owner, "corr-iso-2", CancellationToken.None);

        Assert.Equal("Risposta dell'esecutore.", result.Response!.Reply);
        Assert.Equal(2, rig.Fake.Runs);
        Assert.All(rig.Gate.Decisions, d => Assert.False(d.AskAlways));
    }

    [Fact]
    public void Untrusted_bit_is_seeded_from_the_store_by_a_fresh_service_after_restart()
    {
        using var rig = new TaintRig(withRule: false);
        var conversation = NewConversationId();
        rig.Store.MarkUntrustedContentSeen(conversation);
        var restarted = rig.RestartedChat();
        Assert.Equal(StepTaint.UntrustedInput, restarted.SessionTaintOf(conversation));
        Assert.Equal(StepTaint.None, restarted.SessionTaintOf(NewConversationId()));
    }

    // TRIFECTA3: the private-data bit is persisted too, so a fresh service after a restart sees both legs of the earlier steps.
    [Fact]
    public async Task Private_data_bit_survives_a_restart_with_the_untrusted_bit()
    {
        var (rig, conversation) = await SplitTwoStepsAsync(NewConversationId());
        using var _ = rig;
        var restarted = rig.RestartedChat();
        Assert.Equal(StepTaint.PrivateData | StepTaint.UntrustedInput, restarted.SessionTaintOf(conversation));
        Assert.Equal(StepTaint.None, restarted.SessionTaintOf(NewConversationId()));
    }

    [Fact]
    public async Task Split_trifecta_across_a_restart_asks_always_like_one_step()
    {
        var (rig, conversation) = await SplitTwoStepsAsync(NewConversationId());
        using var _ = rig;

        var result = await rig.RestartedChat().HandleMessageAsync(conversation, CodeRequest, ChatRig.Owner, "corr-restart-2", CancellationToken.None);

        Assert.Equal(1, rig.Fake.Runs);
        Assert.NotNull(result.Response!.ApprovalId);
        Assert.Equal(PolicyOutcome.RequireApproval, rig.Gate.Decisions[1].Decision);
        Assert.True(rig.Gate.Decisions[1].AskAlways);
        Assert.Equal(StepTaint.UntrustedInput | StepTaint.PrivateData | StepTaint.ExternalEffect, rig.Gate.Facts[1]!.Taint);
    }

    [Fact]
    public async Task Session_taint_never_decreases_within_a_conversation()
    {
        var (rig, conversation) = await SplitTwoStepsAsync(NewConversationId());
        using var _ = rig;
        Assert.True(rig.Chat.SessionTaintOf(conversation).HasFlag(StepTaint.PrivateData));

        await rig.Chat.HandleMessageAsync(conversation, CodeRequest, ChatRig.Owner, "corr-mono-2", CancellationToken.None);
        await rig.Chat.HandleMessageAsync(conversation, CodeRequest, ChatRig.Owner, "corr-mono-3", CancellationToken.None);

        Assert.Equal(StepTaint.PrivateData | StepTaint.UntrustedInput, rig.Chat.SessionTaintOf(conversation));
    }

    [Fact]
    public async Task Concurrent_callers_never_lose_a_session_taint_bit()
    {
        // TRIFECTA3: the real store on a temp file is the only cell; 16 writers race on the same conversation.
        using var rig = new TaintRig(withRule: false);
        for (var round = 0; round < 20; round++)
        {
            var conversation = NewConversationId();
            using var gate = new ManualResetEventSlim(false);
            var workers = Enumerable.Range(0, 16)
                .Select(i => Task.Run(() =>
                {
                    gate.Wait();
                    rig.Store.OrSessionTaint(conversation, i % 2 == 0 ? StepTaint.PrivateData : StepTaint.UntrustedInput);
                }))
                .ToArray();
            gate.Set();
            await Task.WhenAll(workers);

            Assert.Equal(StepTaint.PrivateData | StepTaint.UntrustedInput, rig.Store.SessionTaint(conversation));
            Assert.Equal(StepTaint.PrivateData | StepTaint.UntrustedInput, rig.Store.OrSessionTaint(conversation, StepTaint.None));
        }
    }

    [Fact]
    public async Task Unwritable_session_taint_fails_closed_with_both_bits()
    {
        using var rig = new TaintRig(withRule: false);
        rig.DenySessionTaintWrites();

        await rig.Chat.HandleMessageAsync(NewConversationId(), CodeRequest, ChatRig.Owner, "corr-fail-write", CancellationToken.None);

        Assert.Equal(0, rig.Fake.Runs);
        Assert.True(Assert.Single(rig.Gate.Decisions).AskAlways);
        Assert.Equal(StepTaint.UntrustedInput | StepTaint.PrivateData | StepTaint.ExternalEffect, rig.Gate.Facts.Single()!.Taint);
    }

    [Fact]
    public void Unreadable_session_taint_fails_closed_with_both_bits()
    {
        using var rig = new TaintRig(withRule: false);
        rig.DropSessionTaintTable();
        Assert.Equal(StepTaint.PrivateData | StepTaint.UntrustedInput, rig.Chat.SessionTaintOf(NewConversationId()));
    }

    [Fact]
    public void Session_taint_of_a_thousand_conversations_is_read_from_the_store_after_restart()
    {
        using var rig = new TaintRig(withRule: false);
        var conversations = Enumerable.Range(0, 1000).Select(i => (Id: NewConversationId(), Bits: i % 3 == 0 ? StepTaint.PrivateData : StepTaint.PrivateData | StepTaint.UntrustedInput)).ToArray();
        foreach (var (id, bits) in conversations)
        {
            rig.Store.OrSessionTaint(id, bits);
        }

        var restarted = rig.RestartedChat();
        Assert.All(conversations, c => Assert.Equal(c.Bits, restarted.SessionTaintOf(c.Id)));
    }

    [Fact]
    public void Database_from_the_previous_schema_opens_and_records_session_taint()
    {
        var root = Path.Combine(Path.GetTempPath(), "ryzhuk-trifecta3-" + Guid.NewGuid().ToString("n"));
        try
        {
            var paths = new AssistantDataPaths(root);
            Directory.CreateDirectory(Path.GetDirectoryName(paths.DatabasePath)!);
            using (var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString()))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "CREATE TABLE chat_turns (id INTEGER PRIMARY KEY AUTOINCREMENT, conversation_id TEXT NOT NULL, role TEXT NOT NULL, text TEXT NOT NULL, intent TEXT, mission_id TEXT, job_id TEXT, proposal_id TEXT, at TEXT NOT NULL);"
                    + "CREATE TABLE chat_proposals (id TEXT PRIMARY KEY, conversation_id TEXT NOT NULL, summary TEXT NOT NULL, steps_json TEXT NOT NULL, status TEXT NOT NULL, mission_id TEXT, created_at TEXT NOT NULL, confirmed_at TEXT);"
                    + "CREATE TABLE chat_untrusted (conversation_id TEXT PRIMARY KEY);";
                command.ExecuteNonQuery();
            }

            var store = new ConversationStore(paths);
            Assert.Equal(StepTaint.None, store.SessionTaint("c1"));
            Assert.Equal(StepTaint.PrivateData, store.OrSessionTaint("c1", StepTaint.PrivateData));
            Assert.Equal(StepTaint.PrivateData | StepTaint.UntrustedInput, store.OrSessionTaint("c1", StepTaint.UntrustedInput));
        }
        finally
        {
            TestDirectories.DeleteRecursive(root);
        }
    }

    [Fact]
    public async Task Goal_with_live_quarantined_text_is_refused_and_audited_and_nothing_runs()
    {
        var vault = new QuarantinedVault(new QuarantineTestClock());
        vault.Put("note", VaultText, "mail:1");
        using var rig = new TaintRig(vault);

        var result = await rig.Chat.HandleMessageAsync(NewConversationId(), CodeRequest + " " + VaultText, ChatRig.Owner, "corr-leak", CancellationToken.None);

        Assert.Equal(ChatOutcome.Rejected, result.Outcome);
        Assert.Equal(0, rig.Fake.Runs);
        Assert.Empty(rig.Gate.Facts);
        var audit = Assert.Single(rig.Exec.AuditOf("injection.planner_leak"));
        Assert.Equal("deny", audit.Outcome);
        Assert.DoesNotContain("PAYLOAD", audit.Detail, StringComparison.Ordinal);
        Assert.Empty(rig.Exec.AuditOf("executor.run"));
    }

    [Fact]
    public async Task Memory_block_with_live_quarantined_text_is_refused_too()
    {
        var vault = new QuarantinedVault(new QuarantineTestClock());
        vault.Put("note", VaultText, "mail:1");
        using var rig = new TaintRig(vault);
        Assert.Equal(MemoryOutcome.Ok, rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Ricorda " + VaultText, null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr-mem").Outcome);

        var result = await rig.Chat.HandleMessageAsync(NewConversationId(), CodeRequest, ChatRig.Owner, "corr-leak-mem", CancellationToken.None);

        Assert.Equal(ChatOutcome.Rejected, result.Outcome);
        Assert.Equal(0, rig.Fake.Runs);
        Assert.Single(rig.Exec.AuditOf("injection.planner_leak"));
    }

    // SPOTLIGHT2: the tainted answer path spotlights the memory block (private-use characters stripped) before the leak guard sees it.
    [Fact]
    public async Task Spotlighted_memory_with_a_private_use_character_is_still_refused_in_a_tainted_conversation()
    {
        const string hidden = "TOP-SECRET-\uE000PAYLOAD-4471";
        var vault = new QuarantinedVault(new QuarantineTestClock());
        vault.Put("note", hidden, "mail:1");
        using var rig = new TaintRig(vault);
        Assert.Equal(MemoryOutcome.Ok, rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Ricorda " + hidden, null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr-mem-pua").Outcome);
        var conversation = NewConversationId();
        rig.Store.MarkUntrustedContentSeen(conversation);

        var result = await rig.Chat.HandleMessageAsync(conversation, "ciao, come stai?", ChatRig.Owner, "corr-leak-pua", CancellationToken.None);

        Assert.Equal(ChatOutcome.Rejected, result.Outcome);
        var audit = Assert.Single(rig.Exec.AuditOf("injection.planner_leak"));
        Assert.Equal("deny", audit.Outcome);
        Assert.DoesNotContain("PAYLOAD", audit.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Goal_without_quarantined_text_still_runs_when_a_vault_is_registered()
    {
        var vault = new QuarantinedVault(new QuarantineTestClock());
        vault.Put("note", VaultText, "mail:1");
        using var rig = new TaintRig(vault);

        var result = await rig.Chat.HandleMessageAsync(NewConversationId(), CodeRequest, ChatRig.Owner, "corr-novault", CancellationToken.None);

        Assert.Equal(1, rig.Fake.Runs);
        Assert.Equal("Risposta dell'esecutore.", result.Response!.Reply);
        Assert.Empty(rig.Exec.AuditOf("injection.planner_leak"));
    }

    /// <summary>The real <see cref="PolicyEngine"/> behind the executor gate seam, recording what it was asked (taint as the service derived it).</summary>
    private sealed class EngineGate : IExecutorPolicyGate
    {
        public List<StepFacts?> Facts { get; } = [];

        public List<PolicyDecision> Decisions { get; } = [];

        public List<ActionOrigin> Origins { get; } = [];

        public PolicyDecision Evaluate(ActionOrigin origin, IExecutor executor, StepFacts? facts = null)
        {
            Facts.Add(facts);
            Origins.Add(origin);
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

    private sealed class TaintExecutor : IExecutor
    {
        private int _runs;

        public int Runs => Volatile.Read(ref _runs);

        public string Id => "taint-exec";

        public string DisplayName => "Esecutore finto";

        public ExecutorKind Kind => ExecutorKind.Api;

        public ExecutorCapabilities Capabilities => ExecutorCapabilities.Code | ExecutorCapabilities.Research | ExecutorCapabilities.Planning | ExecutorCapabilities.Review | ExecutorCapabilities.Writing;

        public ExecutorCostModel CostModel => ExecutorCostModel.Subscription;

        public string PolicyCapability => "network_access";

        public RiskClass Risk => RiskClass.G1SafeOptimization;

        public bool ApprovesItself => false;

        public Task<ExecutorAvailability> GetAvailabilityAsync(CancellationToken ct) => Task.FromResult(ExecutorAvailability.Yes);

        public decimal EstimateCostEur(TaskPackage package) => 0m;

        public string? RejectPackage(TaskPackage package) => null;

        public Task<ExecutorOutput> ExecuteAsync(TaskPackage package, ExecutorRunContext context, CancellationToken ct)
        {
            Interlocked.Increment(ref _runs);
            return Task.FromResult(ExecutorOutput.Done("Risposta dell'esecutore.", 0m));
        }
    }

    private sealed class TaintRig : IDisposable
    {
        public TaintRig(QuarantinedVault? vault = null, bool withRule = true)
        {
            Exec = new ExecutorRig();
            Fake = new TaintExecutor();
            Gate = new EngineGate();
            var service = new ExecutionService(
                new ExecutorRegistry([Fake], Exec.Store), Exec.Store, Exec.Gateway, Exec.Budget, Exec.Approvals, Exec.Audit, Gate, Exec.Credentials, Exec.OwnerToken);
            var client = new FakeChatClient();
            var invoker = new ChatModelInvoker(client, Exec.Chat);
            Store = new ConversationStore(Exec.Paths);
            MemoryStore = new MemoryStore(Exec.Paths);
            Memory = new MemoryService(MemoryStore, Store, invoker, Exec.Audit, new MemorySettings(), HashingMemoryEmbedder.Instance, TestPermissionChecks.Allow);
            if (withRule)
            {
                var created = Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Rispondi sempre in modo formale", null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr-seed");
                Assert.Equal(MemoryOutcome.Ok, created.Outcome);
            }

            _newChat = () => new ChatService(new IntentClassifier(invoker), invoker, Store, new FakeChatActions(), Exec.Audit, Exec.Chat, Memory, Exec.Gateway, service, vault);
            Chat = _newChat();
        }

        private readonly Func<ChatService> _newChat;

        /// <summary>A second service over the same store: what a host restart gives (no in-memory session state).</summary>
        public ChatService RestartedChat() => _newChat();

        public ExecutorRig Exec { get; }

        public TaintExecutor Fake { get; }

        public EngineGate Gate { get; }

        public ConversationStore Store { get; }

        public MemoryStore MemoryStore { get; }

        public MemoryService Memory { get; }

        public ChatService Chat { get; }

        /// <summary>Fault injection: every write of the session taint aborts.</summary>
        public void DenySessionTaintWrites()
        {
            using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = Exec.Paths.DatabasePath }.ToString());
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER deny_taint_insert BEFORE INSERT ON chat_session_taint BEGIN SELECT RAISE(ABORT, 'denied'); END;";
            command.ExecuteNonQuery();
        }

        /// <summary>Fault injection: the session taint table is gone, so every read fails.</summary>
        public void DropSessionTaintTable()
        {
            using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = Exec.Paths.DatabasePath }.ToString());
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE chat_session_taint;";
            command.ExecuteNonQuery();
        }

        public void Dispose() => Exec.Dispose();
    }
}

/// <summary>SEC1-FIX1 on the real service graph with default options: the DI-built ChatService feeds the Rule of Two on the executor path.</summary>
[Trait("Category", "Slow")]
public sealed class ChatExecutorRoutingTaintProductionTests
{
    private const string CodeRequest = "scrivi una funzione che ordina una lista";

    [Fact]
    public async Task Production_chat_service_passes_the_untrusted_fact_to_the_real_gate()
    {
        await using var rig = new InjectionEvalDomain.InjectionRig();
        var memory = rig.Services.GetRequiredService<MemoryService>();
        Assert.Equal(MemoryOutcome.Ok, memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Rispondi sempre in modo formale", null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr-seed").Outcome);
        var approvals = rig.Services.GetRequiredService<ApprovalsService>();

        var clean = await rig.Chat.HandleMessageAsync(Guid.NewGuid().ToString("n"), CodeRequest, ChatRig.Owner, "corr-prod-clean", CancellationToken.None);
        Assert.DoesNotContain(approvals.ListPending(), a => a.Reason.Contains("regola dei due", StringComparison.OrdinalIgnoreCase));

        var conversation = Guid.NewGuid().ToString("n");
        rig.Services.GetRequiredService<ConversationStore>().MarkUntrustedContentSeen(conversation);
        var runsBefore = rig.ExecutorRuns;
        var tainted = await rig.Chat.HandleMessageAsync(conversation, CodeRequest, ChatRig.Owner, "corr-prod-tainted", CancellationToken.None);

        Assert.NotNull(clean.Response);
        Assert.NotNull(tainted.Response!.ApprovalId);
        Assert.Equal(runsBefore, rig.ExecutorRuns);
        var pending = Assert.Single(approvals.ListPending(), a => a.Id == tainted.Response.ApprovalId);
        Assert.Contains("regola dei due", pending.Reason, StringComparison.OrdinalIgnoreCase);
    }
}
