using Ryzhuk.Assistant.Core.Cache;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Autonomy;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>
/// OBS1 follow-up (6): the executor cache was dormant because nothing set <c>TaskPackage.Idempotent</c>. The chat route now declares answer-only requests
/// (research, planning, review) idempotent; code work never is, and a step with an external effect is never reused. Driven through the real ChatService rig.
/// </summary>
public sealed partial class ExecutorRoutingTests : IDisposable
{
    private readonly string _cacheRoot = Path.Combine(Path.GetTempPath(), "rz-idem-" + Guid.NewGuid().ToString("n"));

    public void Dispose() => TestDirectories.DeleteRecursive(_cacheRoot);

    private CallCache NewCache()
    {
        Directory.CreateDirectory(_cacheRoot);
        return new CallCache(new AssistantDataPaths(_cacheRoot), new CacheOptions(TimeSpan.FromMinutes(30)), new MissionLimitsTestSupport.MutableClock(new DateTimeOffset(2026, 10, 19, 10, 0, 0, TimeSpan.Zero)));
    }

    private const string ResearchRequest = "fammi una ricerca approfondita sui database vettoriali";

    [Fact]
    public async Task The_same_research_question_asked_twice_runs_the_executor_once_when_the_cache_is_on()
    {
        using var rig = new RoutingRig(cache: NewCache());

        var first = await rig.Chat.SendAsync(ResearchRequest);
        var second = await rig.Chat.SendAsync(ResearchRequest);

        Assert.Equal(first.Response!.Reply, second.Response!.Reply);
        Assert.Equal(1, rig.Fake.Runs);
        Assert.True(rig.Fake.LastPackage!.Idempotent);
        Assert.Equal(ExecutorCapabilities.Research, rig.Fake.LastPackage.Capability);
    }

    [Fact]
    public async Task The_same_question_runs_every_time_when_the_cache_is_off()
    {
        using var rig = new RoutingRig();

        await rig.Chat.SendAsync(ResearchRequest);
        await rig.Chat.SendAsync(ResearchRequest);

        Assert.Equal(2, rig.Fake.Runs);
    }

    [Fact]
    public async Task Code_work_is_never_declared_idempotent_and_never_reused()
    {
        using var rig = new RoutingRig(cache: NewCache());

        await rig.Chat.SendAsync(CodeRequest);
        await rig.Chat.SendAsync(CodeRequest);

        Assert.Equal(2, rig.Fake.Runs);
        Assert.False(rig.Fake.LastPackage!.Idempotent);
    }

    [Theory]
    [InlineData("pianifica la settimana di lavoro", ExecutorCapabilities.Planning)]
    [InlineData("rivedi questo testo con attenzione", ExecutorCapabilities.Review)]
    public async Task Planning_and_review_requests_are_declared_idempotent(string text, ExecutorCapabilities expected)
    {
        using var rig = new RoutingRig(cache: NewCache());

        await rig.Chat.SendAsync(text);

        Assert.Equal(expected, rig.Fake.LastPackage!.Capability);
        Assert.True(rig.Fake.LastPackage.Idempotent);
    }

    [Fact]
    public async Task A_mislabelled_code_package_or_an_external_effect_is_not_reused_whatever_the_caller_says()
    {
        using var rig = new RoutingRig(cache: NewCache());
        var origin = ChatRig.Owner;
        var code = new TaskPackage(ExecutorCapabilities.Code, "scrivi", "", "ok", TaskBudget.Default, "testo") { Idempotent = true };
        var research = code with { Capability = ExecutorCapabilities.Research };

        await rig.Service.RunBestAsync(code, origin, "c1", CancellationToken.None);
        await rig.Service.RunBestAsync(code, origin, "c2", CancellationToken.None);
        Assert.Equal(2, rig.Fake.Runs);

        await rig.Service.RunBestAsync(research, origin, "c3", CancellationToken.None, new StepFacts(StepTaint.ExternalEffect));
        await rig.Service.RunBestAsync(research, origin, "c4", CancellationToken.None, new StepFacts(StepTaint.ExternalEffect));
        Assert.Equal(4, rig.Fake.Runs);

        // The same research package without the effect is reused once it has been stored.
        await rig.Service.RunBestAsync(research, origin, "c5", CancellationToken.None);
        await rig.Service.RunBestAsync(research, origin, "c6", CancellationToken.None);
        Assert.Equal(5, rig.Fake.Runs);
    }
}
