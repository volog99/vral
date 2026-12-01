using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Policy;

/// <summary>
/// PERMREAL1N1 (review N1 of PERMREAL1E2, spec permessi-reali sec. 7): the background conflict check marks two memories in conflict only
/// when memory_write is still allowed at the moment of the marking, not just when the check started. The fake model stops on a gate
/// between the question and the verdict, so the permission, the mode or the emergency stop changes exactly there (no sleeps).
/// </summary>
public sealed class MemoryConflictRecheckTests : IDisposable
{
    private const string Capability = "memory_write";
    private const string FirstText = "ufficio: lunedì";
    private const string SecondText = "ufficio: martedì";
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);
    private static readonly ActionOrigin Owner = ChatRig.Owner;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-memory-recheck-" + Guid.NewGuid().ToString("n"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        _disposables.ForEach(d => d.Dispose());
        TestDirectories.DeleteRecursive(_root);
    }

    /// <summary>A local model that announces the question, waits for the test to release it, then answers "contraddice".</summary>
    private sealed class GatedModel : IChatClient
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Reached.TrySetResult();
            await Release.Task.WaitAsync(Deadline, cancellationToken);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, """{"verdict":"contraddice"}"""));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    /// <summary>Allows everything until armed; then the memory_write question itself throws (a broken check).</summary>
    private sealed class ArmedThrowingCheck : IPermissionCheck
    {
        public volatile bool Armed;

        public PermissionVerdict Check(ActionOrigin origin, string? capability, RiskClass riskClass, string action, string correlationId, bool inScope = true) =>
            Armed && capability == Capability ? throw new InvalidOperationException("check broke") : new PermissionVerdict(true, "test: allowed");
    }

    private ChatRig NewRig(GatedModel model, Func<AuditLedger, IPermissionCheck> permissions)
    {
        var rig = new ChatRig(memoryClient: model, permissions: permissions);
        _disposables.Add(rig);
        return rig;
    }

    /// <summary>The production default engine (default catalog, default autonomy mode) behind the real PermissionCheck, with the memory asking it.</summary>
    private (ChatRig Rig, AssistantService Assistant, AuditLedger EngineAudit) NewEngineRig(GatedModel model)
    {
        Directory.CreateDirectory(Path.Combine(_root, "engine"));
        var provider = new ServiceCollection().AddRyzhukAssistantCore(Path.Combine(_root, "engine")).AddRyzhukChat(new ConfigurationBuilder().Build()).AddSingleton<IExecutionSandbox>(new DeniedSandbox("memory conflict recheck test: no sandbox probe")).BuildServiceProvider();
        _disposables.Add(provider);
        var rig = new ChatRig(memoryClient: model, permissions: _ => provider.GetRequiredService<IPermissionCheck>());
        _disposables.Add(rig);
        return (rig, provider.GetRequiredService<AssistantService>(), provider.GetRequiredService<AuditLedger>());
    }

    private static MemoryItem Create(ChatRig rig, string text)
    {
        var result = rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, text, null, null, PreferenceClasses.Preferenza), Owner, "corr-recheck");
        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        return result.Item!;
    }

    /// <summary>Saves two same-subject memories and returns once the second one's check sits at the model (verdict not yet given).</summary>
    private static async Task<(MemoryItem First, MemoryItem Second)> ReachModelAsync(ChatRig rig, GatedModel model)
    {
        var first = Create(rig, FirstText);
        await rig.Memory.LastConflictCheck!.WaitAsync(Deadline);
        var second = Create(rig, SecondText);
        await model.Reached.Task.WaitAsync(Deadline);
        return (first, second);
    }

    private static async Task FinishAsync(ChatRig rig, GatedModel model)
    {
        model.Release.TrySetResult();
        await rig.Memory.LastConflictCheck!.WaitAsync(Deadline); // never faults: nothing may reach the background caller
    }

    private static void AssertNothingMarked(ChatRig rig, MemoryItem first, MemoryItem second)
    {
        Assert.All(new[] { first.Id, second.Id }, id => Assert.True(rig.MemoryStore.GetIncludingArchived(id)!.State == MemoryStates.Active, $"{id} is {rig.MemoryStore.GetIncludingArchived(id)!.State}"));
        var applied = rig.Audit.ReadAll().Where(r => r.Action.StartsWith("memory.conflict_detected", StringComparison.Ordinal) || r.Action.StartsWith("memory.conflict_mark", StringComparison.Ordinal)).Select(r => r.Action).ToList();
        Assert.True(applied.Count == 0, "applied-verdict audit rows: " + string.Join(",", applied));
    }

    [Fact]
    public async Task Toggle_off_between_verdict_and_marking_marks_nothing()
    {
        var model = new GatedModel();
        TestPermissionChecks.TogglePolicy? policy = null;
        var rig = NewRig(model, audit => { var (check, toggle) = TestPermissionChecks.Toggle(audit, allowed: true); policy = toggle; return check; });
        var (first, second) = await ReachModelAsync(rig, model);

        policy!.Allowed = false;
        policy.OnlyCapability = Capability; // memory_read stays on: only the write permission changes
        await FinishAsync(rig, model);

        AssertNothingMarked(rig, first, second);
        var denied = rig.Audit.ReadAll().Where(r => r.Action == "permission.denied" && r.Capability == Capability).ToList();
        Assert.Single(denied, r => r.Detail.Contains("action=memory.conflict_mark", StringComparison.Ordinal));
        Assert.All(denied, r => Assert.DoesNotContain("ufficio", r.Detail, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("locked")]
    [InlineData("safe_mode")]
    [InlineData("paused")]
    [InlineData("emergency_stop")]
    public async Task Emergency_stop_between_verdict_and_marking_marks_nothing(string change)
    {
        var model = new GatedModel();
        var (rig, assistant, engineAudit) = NewEngineRig(model);
        var (first, second) = await ReachModelAsync(rig, model);

        switch (change)
        {
            case "locked":
                Assert.NotNull(assistant.PatchConfig(new ConfigPatch { AutonomyMode = AutonomyMode.Locked }, Owner, "c-mode").UpdatedConfig);
                break;
            case "safe_mode":
                Assert.NotNull(assistant.PatchConfig(new ConfigPatch { AutonomyMode = AutonomyMode.SafeMode }, Owner, "c-mode").UpdatedConfig);
                break;
            case "paused":
                Assert.False(assistant.Start(Owner, "c-start").Conflict);
                Assert.False(assistant.Pause(Owner, "c-pause").Conflict);
                break;
            default:
                assistant.EngageEmergencyStop(Owner, "c-stop");
                break;
        }

        await FinishAsync(rig, model);

        AssertNothingMarked(rig, first, second);
        Assert.Contains(engineAudit.ReadAll(), r => r.Action == "permission.denied" && r.Capability == Capability && r.Detail.Contains("action=memory.conflict_mark", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Throwing_recheck_marks_nothing()
    {
        var model = new GatedModel();
        var check = new ArmedThrowingCheck();
        var rig = NewRig(model, _ => check);
        var (first, second) = await ReachModelAsync(rig, model);

        check.Armed = true;
        await FinishAsync(rig, model);

        Assert.False(rig.Memory.LastConflictCheck!.IsFaulted);
        AssertNothingMarked(rig, first, second);
    }

    [Fact]
    public async Task Marking_unchanged_when_allowed()
    {
        var model = new GatedModel();
        var (rig, _, engineAudit) = NewEngineRig(model); // production default catalog and mode
        var (first, second) = await ReachModelAsync(rig, model);

        await FinishAsync(rig, model);

        Assert.Equal(MemoryStates.InConflict, rig.MemoryStore.GetIncludingArchived(first.Id)!.State);
        Assert.Equal(MemoryStates.InConflict, rig.MemoryStore.GetIncludingArchived(second.Id)!.State);
        Assert.Single(rig.Audit.ReadAll(), r => r.Action == "memory.conflict_detected");
        Assert.DoesNotContain(engineAudit.ReadAll(), r => r.Action == "permission.denied" && r.Capability == Capability);
    }
}
