using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Infrastructure;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Executors;

/// <summary>Records every request the API executors would send; answers with <see cref="Responder"/>. No network.</summary>
internal sealed class FakeExecutorHttp : IExecutorHttp
{
    private readonly Lock _lock = new();
    private readonly List<ExecutorHttpRequest> _requests = [];

    public Func<ExecutorHttpRequest, ExecutorHttpResponse> Responder { get; set; } = request => request.Url.Host.Contains("openai", StringComparison.Ordinal) ? OpenAiOk("risposta openai") : AnthropicOk("risposta anthropic");

    /// <summary>When set, a request waits for it after being recorded (a test releases the "provider" when it decides).</summary>
    public Task? Gate { get; set; }

    public IReadOnlyList<ExecutorHttpRequest> Requests
    {
        get
        {
            lock (_lock)
            {
                return _requests.ToList();
            }
        }
    }

    public static ExecutorHttpResponse AnthropicOk(string text, long? inputTokens = null, long? outputTokens = null)
    {
        var usage = inputTokens is null ? "" : $",\"usage\":{{\"input_tokens\":{inputTokens},\"output_tokens\":{outputTokens ?? 0}}}";
        return new ExecutorHttpResponse(200, $"{{\"content\":[{{\"type\":\"text\",\"text\":{JsonSerializer.Serialize(text)}}}]{usage}}}");
    }

    public static ExecutorHttpResponse OpenAiOk(string text) =>
        new(200, $"{{\"choices\":[{{\"message\":{{\"role\":\"assistant\",\"content\":{JsonSerializer.Serialize(text)}}}}}],\"usage\":{{\"prompt_tokens\":10,\"completion_tokens\":5}}}}");

    public async Task<ExecutorHttpResponse> PostJsonAsync(ExecutorHttpRequest request, CancellationToken ct)
    {
        lock (_lock)
        {
            _requests.Add(request);
        }

        ct.ThrowIfCancellationRequested();
        if (Gate is { } gate)
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
        }

        return Responder(request);
    }

    /// <summary>EXEC2c: every GET (batch status / results), in order. Recorded fakes only: nothing here reaches a network.</summary>
    public List<ExecutorHttpRequest> Gets { get; } = [];

    public Func<ExecutorHttpRequest, ExecutorHttpResponse> GetResponder { get; set; } = _ => new ExecutorHttpResponse(404, "");

    public Task<ExecutorHttpResponse> GetAsync(ExecutorHttpRequest request, CancellationToken ct)
    {
        lock (_lock)
        {
            Gets.Add(request);
        }

        return Task.FromResult(GetResponder(request));
    }
}

/// <summary>Records what a deferred run resumes (EXEC2c).</summary>
internal sealed class RecordingDeferredSink : IDeferredResultSink
{
    public List<(string MissionId, string RunId, string Reason, string? Answer)> Delivered { get; } = [];

    /// <summary>Whether the sink knows the mission (a test sets false for the existence negative test).</summary>
    public bool MissionKnown { get; set; } = true;

    public bool MissionExists(string missionId) => MissionKnown;

    public Task DeliverAsync(string missionId, string runId, string reasonCode, string? answer, CancellationToken ct)
    {
        Delivered.Add((missionId, runId, reasonCode, answer));
        return Task.CompletedTask;
    }
}

/// <summary>A policy gate that answers what the test says; records how often it was asked.</summary>
internal sealed class FakePolicyGate : IExecutorPolicyGate
{
    public PolicyOutcome Outcome { get; set; } = PolicyOutcome.Allow;

    public Exception? Throw { get; set; }

    /// <summary>Executors this gate denies whatever <see cref="Outcome"/> says.</summary>
    public HashSet<string> DenyExecutorIds { get; } = [];

    public int Calls { get; private set; }

    /// <summary>The facts of every question, in order (null when the caller declared none).</summary>
    public List<StepFacts?> Facts { get; } = [];

    /// <summary>The origin of every question, in order.</summary>
    public List<ActionOrigin> Origins { get; } = [];

    public PolicyDecision Evaluate(ActionOrigin origin, IExecutor executor, StepFacts? facts = null)
    {
        Calls++;
        Origins.Add(origin);
        Facts.Add(facts);
        if (DenyExecutorIds.Contains(executor.Id))
        {
            return PolicyDecision.Deny(origin.Type, "negato dal test per questo esecutore");
        }

        if (Throw is not null)
        {
            throw Throw;
        }

        return Outcome switch
        {
            PolicyOutcome.Deny => PolicyDecision.Deny(origin.Type, "negato dal test"),
            PolicyOutcome.RequireApproval => PolicyDecision.RequireApproval(origin.Type, "conferma dal test"),
            PolicyOutcome.SandboxOnly => PolicyDecision.SandboxOnly(origin.Type, "sandbox dal test"),
            _ => PolicyDecision.Allow(origin.Type, "consentito dal test"),
        };
    }
}

/// <summary>A coding-agent adapter that only reports a status: running a task through it is a bug in the executor under test.</summary>
internal sealed class FakeProviderAdapter(CodingAgentProvider provider, CodingAgentAvailability availability) : ICodingAgentProviderAdapter
{
    public CodingAgentProvider Provider { get; } = provider;

    public CodingAgentAvailability Availability { get; set; } = availability;

    public int StatusCalls { get; private set; }

    public int RunCalls { get; private set; }

    public Task<CodingAgentProviderStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        StatusCalls++;
        return Task.FromResult(new CodingAgentProviderStatus(Provider, Availability, DetailCode: Availability == CodingAgentAvailability.Missing ? "executable_not_found" : null));
    }

    public Task<CodingAgentTaskResult> RunTaskAsync(CodingAgentTaskRequest request, CancellationToken cancellationToken)
    {
        RunCalls++;
        throw new InvalidOperationException("an executor must never run a coding agent directly");
    }
}

/// <summary>Stands in for <c>CodingTaskService.Submit</c>: records the prompt and answers a scripted submission.</summary>
internal sealed class FakeCodingTaskSubmitter : ICodingTaskSubmitter
{
    public List<(string Prompt, string RequestedBy)> Submitted { get; } = [];

    public CodingTaskSubmission Result { get; set; } = new("task-0001", "appr-test", null);

    public CodingTaskSubmission Submit(string prompt, string requestedBy)
    {
        Submitted.Add((prompt, requestedBy));
        return Result;
    }
}

/// <summary>Every executor and the service around them, over a real store, audit ledger and budget in a temp directory.</summary>
internal sealed class ExecutorRig : IDisposable
{
    public const string Key = "sk-ant-SENTINEL-KEY-7f3a91c2d4";
    public const string OpenAiKey = "sk-proj-SENTINEL-OPENAI-5b8e03aa";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-exec-" + Guid.NewGuid().ToString("n"));

    public ExecutorRig(Action<ExecutorOptions>? configure = null, bool strongEnabled = true, Ryzhuk.Assistant.Core.Cache.CallCache? cache = null, bool withUsage = false, IDeferredResultSink? deferredSink = null, TimeProvider? serviceClock = null)
    {
        Directory.CreateDirectory(_root);
        Paths = new AssistantDataPaths(_root);
        Audit = new AuditLedger(Paths);
        Time = new FixedTimeProvider(new DateTimeOffset(2026, 10, 16, 12, 0, 0, TimeSpan.Zero));
        Usage = withUsage ? new UsageGuard(Paths, Audit, Time) : null;
        Budget = new BudgetService(new BudgetStore(Paths), Audit, Time, Usage);
        Approvals = new ApprovalsService(new ApprovalStore(Paths), Audit, new AssistantEventBus());
        Credentials = new InfrastructureCredentialStore(Paths);
        Options = new ExecutorOptions();
        configure?.Invoke(Options);
        Chat = new ChatSettings();
        if (strongEnabled)
        {
            Chat.Routing.StrongModel = "claude-sonnet-5-5";
        }

        StrongClient = new FakeStrongClient();
        Gateway = new StrongModelGateway(StrongClient, Budget, Approvals, Audit, Chat);
        Http = new FakeExecutorHttp();
        Policy = new FakePolicyGate();
        ClaudeAdapter = new FakeProviderAdapter(CodingAgentProvider.ClaudeCode, CodingAgentAvailability.Available);
        CodexAdapter = new FakeProviderAdapter(CodingAgentProvider.OpenAiCodex, CodingAgentAvailability.Missing);
        Submitter = new FakeCodingTaskSubmitter();
        RyzhukOs = new RyzhukOsExecutor(Gateway);
        ClaudeCode = new ClaudeCodeExecutor(ClaudeAdapter, Submitter, Time, Options);
        Codex = new CodexCliExecutor(CodexAdapter, null, Time, Options);
        Anthropic = new AnthropicApiExecutor(Credentials, Http, Options);
        OpenAi = new OpenAiApiExecutor(Credentials, Http, Options);
        Store = new ExecutionStore(Paths);
        Registry = new ExecutorRegistry([RyzhukOs, ClaudeCode, Codex, Anthropic, OpenAi], Store);
        OwnerToken = new OwnerTokenStore(Paths);
        AgentMessages = new AgentMessageStore(Paths);
        Service = new ExecutionService(
            Registry, Store, Gateway, Budget, Approvals, Audit, Policy, Credentials, OwnerToken, cache: cache,
            agentMessages: AgentMessages, redactor: SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json")),
            deferredSink: deferredSink, time: serviceClock ?? Time);
    }

    public static ActionOrigin Owner { get; } = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);

    public AssistantDataPaths Paths { get; }

    public AuditLedger Audit { get; }

    public FixedTimeProvider Time { get; }

    public UsageGuard? Usage { get; }

    public BudgetService Budget { get; }

    public ApprovalsService Approvals { get; }

    public InfrastructureCredentialStore Credentials { get; }

    public ExecutorOptions Options { get; }

    public ChatSettings Chat { get; }

    public FakeStrongClient StrongClient { get; }

    public StrongModelGateway Gateway { get; }

    public FakeExecutorHttp Http { get; }

    public FakePolicyGate Policy { get; }

    public FakeProviderAdapter ClaudeAdapter { get; }

    public FakeProviderAdapter CodexAdapter { get; }

    public FakeCodingTaskSubmitter Submitter { get; }

    public RyzhukOsExecutor RyzhukOs { get; }

    public ClaudeCodeExecutor ClaudeCode { get; }

    public CodexCliExecutor Codex { get; }

    public AnthropicApiExecutor Anthropic { get; }

    public OpenAiApiExecutor OpenAi { get; }

    public ExecutionStore Store { get; }

    public ExecutorRegistry Registry { get; }

    public OwnerTokenStore OwnerToken { get; }

    public AgentMessageStore AgentMessages { get; }

    public ExecutionService Service { get; }

    public static TaskPackage Package(ExecutorCapabilities capability = ExecutorCapabilities.Research, decimal maxEur = 0.50m, string goal = "Riassumi le novità del progetto") =>
        new(capability, goal, "contesto minimo", "un paragrafo, in italiano", new TaskBudget(maxEur, 10, TimeSpan.FromMinutes(5)), "testo libero");

    /// <summary>Lets spends through without asking, so a test about something else does not stop at the approval.</summary>
    public void AllowSpend() => SetBudget("no_confirm");

    public void SetBudget(string mode, decimal? perOperation = null, decimal? perDay = null) =>
        Budget.UpdateSettings(new BudgetSettingsUpdate(100m, mode, perOperation, perDay, null, null, "Mac Studio", 0m), Owner, "corr-rig");

    public Task<ExecutionResult> RunAsync(string executorId, TaskPackage? package = null, CancellationToken ct = default) =>
        Service.RunAsync(executorId, package ?? Package(), Owner, "corr-test", ct);

    public IReadOnlyList<AuditRecord> AuditOf(string actionPrefix) => Audit.ReadAll().Where(r => r.Action.StartsWith(actionPrefix, StringComparison.Ordinal)).ToList();

    /// <summary>The whole ledger and every approval as one string: what a leak would have to show up in.</summary>
    public string EverythingStored() =>
        JsonSerializer.Serialize(Audit.ReadAll()) + JsonSerializer.Serialize(Approvals.ListAll()) + JsonSerializer.Serialize(Budget.GetSummary(Owner, "corr-dump").Entries);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);
}
