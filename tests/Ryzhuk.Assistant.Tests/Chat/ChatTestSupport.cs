using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Egress;
using Ryzhuk.Assistant.Core.Security.Quarantine;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Policy;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>One model call seen by <see cref="FakeChatClient"/>.</summary>
internal sealed record FakeChatCall(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options, string Kind);

/// <summary>
/// Scripted <see cref="IChatClient"/> (TASK-040a): no network, no Ollama. The call kind is told apart by its system prompt:
/// classification (JSON queue, then a harmless default), plan (<see cref="Plan"/>) or answer (<see cref="Answer"/>).
/// </summary>
internal sealed class FakeChatClient : IChatClient
{
    public const string ClassifierKind = "classify";
    public const string PlanKind = "plan";
    public const string AnswerKind = "answer";
    public const string SummaryKind = "summary";
    public const string SelfCheckKind = "selfcheck";

    private readonly Queue<string> _selfCheckReplies = new();

    /// <summary>Self-check calls fail (the local brain cannot judge) while every other call answers.</summary>
    public bool FailSelfCheck { get; set; }

    /// <summary>Scripted self-check verdicts, in order; an empty queue passes.</summary>
    public void EnqueueSelfCheck(string json)
    {
        lock (_lock)
        {
            _selfCheckReplies.Enqueue(json);
        }
    }

    private readonly Queue<string> _classifierReplies = new();
    private readonly Queue<string> _summaryReplies = new();
    private readonly Lock _lock = new();

    public string Answer { get; set; } = "Risposta di prova.";

    /// <summary>Token counts every answer reports (a real model reports them); null = none.</summary>
    public UsageDetails? Usage { get; set; }

    public string Plan { get; set; } = """{"steps":["Primo passo","Secondo passo"]}""";

    /// <summary>Every call fails with this exception (Ollama down).</summary>
    public Exception? FailAll { get; set; }

    /// <summary>Calls asking for one of these model ids fail (model not installed), the others answer.</summary>
    public HashSet<string> FailingModels { get; } = [];

    public List<FakeChatCall> Calls { get; } = [];

    public void EnqueueClassifier(string json)
    {
        lock (_lock)
        {
            _classifierReplies.Enqueue(json);
        }
    }

    public void ClassifyAs(string intent, string summary = "riassunto di prova") =>
        EnqueueClassifier($$"""{"intent":"{{intent}}","summary":"{{summary}}"}""");

    /// <summary>Scripted answers to memory summary requests, in order; an empty queue gives a valid default summary.</summary>
    public void EnqueueSummary(string reply)
    {
        lock (_lock)
        {
            _summaryReplies.Enqueue(reply);
        }
    }

    public IReadOnlyList<FakeChatCall> CallsOf(string kind)
    {
        lock (_lock)
        {
            return Calls.Where(c => c.Kind == kind).ToList();
        }
    }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        var system = list.FirstOrDefault(m => m.Role == ChatRole.System)?.Text;
        var kind = system == IntentClassifier.SystemPrompt ? ClassifierKind : system == ChatService.PlanSystemPrompt ? PlanKind : system == MemoryService.SummarySystemPrompt ? SummaryKind : system == LocalBrainSelfCheckReviewer.SystemPrompt ? SelfCheckKind : AnswerKind;
        string reply;
        lock (_lock)
        {
            Calls.Add(new FakeChatCall(list, options, kind));
            if (FailAll is not null)
            {
                throw FailAll;
            }

            if (kind == SelfCheckKind && FailSelfCheck)
            {
                throw new HttpRequestException("checker down");
            }

            if (options?.ModelId is { } modelId && FailingModels.Contains(modelId))
            {
                throw new HttpRequestException($"model '{modelId}' not found", null, System.Net.HttpStatusCode.NotFound);
            }

            reply = kind switch
            {
                ClassifierKind => _classifierReplies.Count > 0 ? _classifierReplies.Dequeue() : """{"intent":"domanda","summary":"riassunto di prova"}""",
                PlanKind => Plan,
                SummaryKind => _summaryReplies.Count > 0 ? _summaryReplies.Dequeue() : """{"summary":"Riassunto di prova.","resume_point":"Riparti dal punto di prova."}""",
                SelfCheckKind => _selfCheckReplies.Count > 0 ? _selfCheckReplies.Dequeue() : """{"pass":true,"failed":[]}""",
                _ => Answer,
            };
        }

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)) { Usage = Usage });
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

/// <summary>
/// Scripted stand-in for the paid model behind Ryzhuk OS (TASK-042b): records every call, answers <see cref="Reply"/> and reports
/// <see cref="CostEur"/> / <see cref="Usage"/> the way <c>RyzhukOsChatClient</c> does. No network.
/// </summary>
internal sealed class FakeStrongClient : IChatClient
{
    public string Reply { get; set; } = "Risposta del modello forte.";

    public decimal? CostEur { get; set; }

    public UsageDetails? Usage { get; set; }

    /// <summary>Every call fails with this exception.</summary>
    public Exception? Fail { get; set; }

    /// <summary>Runs when a call arrives, before anything else (a test can cancel the request or break the store here).</summary>
    public Action? OnCall { get; set; }

    /// <summary>When set, every call waits for it after being recorded (a test releases the "provider" when it decides).</summary>
    public Task? Gate { get; set; }

    /// <summary>Released once per call that arrives.</summary>
    public SemaphoreSlim Arrived { get; } = new(0);

    private readonly Lock _calls = new();
    private readonly List<FakeChatCall> _list = [];

    public IReadOnlyList<FakeChatCall> Calls
    {
        get
        {
            lock (_calls)
            {
                return _list.ToList();
            }
        }
    }

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        lock (_calls)
        {
            _list.Add(new FakeChatCall(messages.ToList(), options, "strong"));
        }

        Arrived.Release();
        OnCall?.Invoke();
        cancellationToken.ThrowIfCancellationRequested();
        if (Gate is { } gate)
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (Fail is not null)
        {
            throw Fail;
        }

        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply)) { Usage = Usage };
        if (CostEur is { } cost)
        {
            response.AdditionalProperties = new AdditionalPropertiesDictionary { ["cost_eur"] = cost };
        }

        return response;
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

/// <summary>A clock that does not move, in UTC, so budget day windows are stable.</summary>
internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;

    public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.Utc;
}

/// <summary>A UTC clock that only moves when the test advances it, so audit windows are driven without sleeping.</summary>
internal sealed class AdvanceableTimeProvider(DateTimeOffset start) : TimeProvider
{
    private long _ticks = start.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

    public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.Utc;

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
}

/// <summary>Records what the chat asked the assistant to do; creates nothing.</summary>
internal sealed class FakeChatActions : IChatActions
{
    public ChatActionResult OrderResult { get; set; } =
        ChatActionResult.Created("ct-0123456789ab", "Ho creato il lavoro di programmazione ct-0123456789ab.", "appr-1");

    public ChatActionResult MissionResult { get; set; } =
        ChatActionResult.Created("mission-0123456789ab", "Piano confermato: ho creato la missione mission-0123456789ab.");

    /// <summary>What <see cref="ResolveMissionRepositoryId"/> answers (null = not determinable).</summary>
    public string? RepositoryId { get; set; } = "repo-test";

    public List<string> Orders { get; } = [];

    public List<ChatProposal> Missions { get; } = [];

    public ChatActionResult SubmitOrder(string ownerText, ActionOrigin origin)
    {
        Orders.Add(ownerText);
        return OrderResult;
    }

    public string? ResolveMissionRepositoryId() => RepositoryId;

    public Task<ChatActionResult> CreateMissionAsync(ChatProposal proposal, ActionOrigin origin, string correlationId, CancellationToken ct)
    {
        Missions.Add(proposal);
        return Task.FromResult(MissionResult);
    }
}

/// <summary>A <see cref="ChatService"/> over a real store and audit ledger in a temp directory, with a fake model and fake actions.</summary>
internal sealed class ChatRig : IDisposable
{
    public const string Sentinel = "SENTINEL-MESSAGE-9d41c7";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-chat-" + Guid.NewGuid().ToString("n"));

    public ChatRig(Action<ChatSettings>? configure = null, Action<MemorySettings>? configureMemory = null, Func<MemorySettings, IMemoryEmbedder>? createEmbedder = null, QuarantinedVault? quarantine = null, EgressSanitizer? egress = null, Ryzhuk.Assistant.Core.Profile.ProfileService? profile = null, bool withUsage = false, Ryzhuk.Assistant.Core.Orchestration.Orchestrator? orchestrator = null, Ryzhuk.Assistant.Core.ProductInfo? product = null, Ryzhuk.Assistant.Core.Identity.IdentityPromptSource? identity = null, IChatClient? memoryClient = null, Func<AuditLedger, Ryzhuk.Assistant.Core.Policy.IPermissionCheck>? permissions = null)
    {
        Directory.CreateDirectory(_root);
        Paths = new AssistantDataPaths(_root);
        Settings = new ChatSettings();
        configure?.Invoke(Settings);
        Client = new FakeChatClient();
        Actions = new FakeChatActions();
        Audit = new AuditLedger(Paths);
        Store = new ConversationStore(Paths);
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero));
        Usage = withUsage ? new UsageGuard(Paths, Audit, clock) : null;
        var invoker = new ChatModelInvoker(memoryClient ?? Client, Settings, usage: Usage);
        MemorySettings = new MemorySettings();
        configureMemory?.Invoke(MemorySettings);
        MemoryStore = new MemoryStore(Paths);
        Memory = new MemoryService(MemoryStore, Store, invoker, Audit, MemorySettings, createEmbedder?.Invoke(MemorySettings) ?? HashingMemoryEmbedder.Instance, permissions?.Invoke(Audit) ?? TestPermissionChecks.Allow, identity);
        Budget = new BudgetService(new BudgetStore(Paths), Audit, clock, Usage);
        Approvals = new ApprovalsService(new ApprovalStore(Paths), Audit, new AssistantEventBus());
        StrongClient = new FakeStrongClient();
        Regret = new RoutingRegretStore(Paths, clock);
        Service = new ChatService(new IntentClassifier(invoker), invoker, Store, Actions, Audit, Settings, Memory, new StrongModelGateway(StrongClient, Budget, Approvals, Audit, Settings), quarantine: quarantine, egress: egress, profile: profile, orchestrator: orchestrator, product: product, identity: identity, regret: Regret);
    }

    public static ActionOrigin Owner { get; } = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);

    public static ActionOrigin Untrusted { get; } = new() { Type = ActionOriginType.UntrustedContent, SourceRef = "test-page" };

    public AssistantDataPaths Paths { get; }

    public ChatSettings Settings { get; }

    public FakeChatClient Client { get; }

    public FakeChatActions Actions { get; }

    public AuditLedger Audit { get; }

    public ConversationStore Store { get; }

    public RoutingRegretStore Regret { get; }

    public MemorySettings MemorySettings { get; }

    public MemoryStore MemoryStore { get; }

    public MemoryService Memory { get; }

    public ChatService Service { get; }

    public BudgetService Budget { get; }

    public UsageGuard? Usage { get; }

    public ApprovalsService Approvals { get; }

    public FakeStrongClient StrongClient { get; }

    public Task<ChatResult> SendAsync(string text, string? conversationId = null, ActionOrigin? origin = null, CancellationToken ct = default) =>
        Service.HandleMessageAsync(conversationId, text, origin ?? Owner, "corr-test", ct);

    public IReadOnlyList<AuditRecord> AuditOf(string action) => Audit.ReadAll().Where(r => r.Action == action).ToList();

    public void Dispose() => TestDirectories.DeleteRecursive(_root);
}
