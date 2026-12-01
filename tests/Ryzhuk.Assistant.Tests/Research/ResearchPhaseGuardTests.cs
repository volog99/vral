using Ryzhuk.Assistant.Api.Endpoints;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Research;

/// <summary>
/// The research SSE stream subscribes, then reads its snapshot while the run keeps going. These tests replay the interleavings
/// that sent a phase backwards on CI (snapshot "extract", then the queued "plan" and "fetch" behind it).
/// </summary>
public sealed class ResearchPhaseGuardTests
{
    private readonly AssistantEventBus _bus = new();

    private EventEnvelope Phase(string phase) =>
        _bus.BuildEnvelope("research.phase_changed", "res_1", new { run_id = "res_1", phase, status = "running" },
            ActorType.Ai, "assistant:research:res_1", EventVisibility.Owner, EventRisk.Low, "res_1");

    [Fact]
    public void Phases_already_passed_by_the_snapshot_are_not_replayed_from_the_channel()
    {
        // Watermark read first, run advances, snapshot read second: the queued envelopes are all NEWER than the watermark.
        var watermark = _bus.CurrentSequence;
        var queued = new[] { Phase("plan"), Phase("fetch"), Phase("extract"), Phase("report"), Phase("done") };
        Assert.All(queued, e => Assert.True(AssistantEventBus.TryGetSequence(e, out var s) && s > watermark));
        var guard = new ResearchPhaseGuard();
        guard.Admit("extract"); // what the snapshot showed

        var sent = queued.Where(guard.Admit).Select(e => e.Data).ToArray();

        Assert.Equal(2, sent.Length); // report, done: plan, fetch and the extract duplicate are dropped
        Assert.Equal(["report", "done"], sent.Select(d => (string)d!.GetType().GetProperty("phase")!.GetValue(d)!).ToArray());
    }

    [Fact]
    public void A_stream_never_goes_back_whatever_the_arrival_order()
    {
        var guard = new ResearchPhaseGuard();

        Assert.True(guard.Admit("fetch"));
        Assert.False(guard.Admit("plan"));
        Assert.False(guard.Admit("fetch"));
        Assert.True(guard.Admit("report"));
        Assert.False(guard.Admit("extract"));
        Assert.True(guard.Admit("done"));
    }

    [Fact]
    public void Events_that_are_not_phase_changes_and_unknown_phases_pass_through()
    {
        var guard = new ResearchPhaseGuard();
        guard.Admit("done");

        var source = _bus.BuildEnvelope("research.source_rejected", "res_1", new { reason = "x" },
            ActorType.Ai, "a", EventVisibility.Owner, EventRisk.Low, "res_1");

        Assert.True(guard.Admit(source));
        Assert.True(guard.Admit("future_phase"));
        Assert.False(guard.Admit(Phase("plan")));
    }
}
