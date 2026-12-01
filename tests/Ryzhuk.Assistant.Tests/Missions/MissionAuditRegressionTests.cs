using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;
using static Ryzhuk.Assistant.Tests.Autonomy.MissionLimitsTestSupport;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>Regression tests of the code audit 1017 findings A-010, A-011 and A-012 (mission queue, step history, pause transcript).</summary>
public sealed class MissionAuditRegressionTests
{
    /// <summary>A-010: a sub-task queued during a model call survives the runner's end-of-turn checkpoint (a stale snapshot) and is drained once.</summary>
    [Fact]
    public void A010_subtask_queued_during_a_turn_survives_the_end_of_turn_checkpoint()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-subtask-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        try
        {
            var store = new MissionStore(new AssistantDataPaths(root));
            var service = new MissionService(store, null!, null!, null!, null!, null!, null!, TimeProvider.System, null!);
            var seeded = NewRecord(Iso(DateTimeOffset.UtcNow));
            store.Save(seeded);

            var runnerSnapshot = store.Get(seeded.Id)!; // what MissionRunner.ContinueAsync holds for the whole model call
            Assert.NotNull(service.EnqueueSubTask(seeded.Id, "first follow-up"));
            Assert.NotNull(service.EnqueueSubTask(seeded.Id, "second follow-up"));
            store.Save(runnerSnapshot with { StepCount = 1, UpdatedAt = Iso(DateTimeOffset.UtcNow) }); // the end-of-turn checkpoint

            Assert.Equal(["first follow-up", "second follow-up"], store.Get(seeded.Id)!.PendingSubTasks);
            Assert.Equal(["first follow-up", "second follow-up"], store.DrainSubTasks(seeded.Id));
            Assert.Empty(store.Get(seeded.Id)!.PendingSubTasks);
            Assert.Empty(store.DrainSubTasks(seeded.Id));
            Assert.Null(service.EnqueueSubTask("no-such-mission", "x"));
        }
        finally
        {
            TestDirectories.DeleteRecursive(root);
        }
    }

    /// <summary>A-011: two tool calls in one model answer are both kept in the recorded history (mission_steps is keyed by index and kind).</summary>
    [Fact]
    public async Task A011_two_tool_calls_in_one_turn_record_two_steps()
    {
        await using var host = RunnerHost.Create(_ => RunnerScript.TwoReads());
        File.WriteAllText(Path.Combine(host.Work, "a.txt"), "alpha\n");
        File.WriteAllText(Path.Combine(host.Work, "b.txt"), "beta\n");
        var mission = host.Seed("mission-a011", maxSteps: 1); // the step ceiling pauses the mission after the first turn: no second model call

        await host.Service<MissionRunner>().RunToCompletionAsync(mission.Id, CancellationToken.None);

        var recorded = host.Service<MissionStore>().ListSteps(mission.Id).Where(s => s.Kind == "tool_call").ToList();
        Assert.Equal(2, recorded.Count);
        Assert.Contains("a.txt", recorded[0].DetailJson, StringComparison.Ordinal);
        Assert.Contains("b.txt", recorded[1].DetailJson, StringComparison.Ordinal);
    }

    /// <summary>A-012: a pause consumed between two tool calls stores a transcript where every requested tool call has a tool message.</summary>
    [Fact]
    public async Task A012_pause_between_tool_calls_answers_every_requested_tool_call()
    {
        RunnerHost? holder = null;
        await using var host = RunnerHost.Create(_ =>
        {
            holder!.Service<MissionCancellationRegistry>().RequestStop("mission-a012", MissionStatus.Paused, "owner pause during the model call");
            return RunnerScript.TwoReads();
        });
        holder = host;
        File.WriteAllText(Path.Combine(host.Work, "a.txt"), "alpha\n");
        File.WriteAllText(Path.Combine(host.Work, "b.txt"), "beta\n");
        var mission = host.Seed("mission-a012");

        var after = await host.Service<MissionRunner>().RunToCompletionAsync(mission.Id, CancellationToken.None);

        Assert.Equal(MissionStatus.Paused, after.Status);
        var transcript = JsonSerializer.Deserialize<List<RyzhukOsChatMessage>>(after.TranscriptJson, RyzhukJson.Options)!;
        var requested = transcript.SelectMany(m => m.ToolCalls ?? []).Select(c => c.Id).ToList();
        var answered = transcript.Where(m => m.Role == "tool").Select(m => m.ToolCallId).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(2, requested.Count);
        Assert.All(requested, id => Assert.Contains(id, answered));
    }

    /// <summary>
    /// FLAKE-LOAD: the host's permission sync sends PUT /permissions through the same peer client as the model call, on its own loop.
    /// Forcing that request before the run pins the order that made A012 fail under load: only the model call may run the script.
    /// </summary>
    [Fact]
    public async Task A012_a_background_peer_request_before_the_run_never_runs_the_model_script()
    {
        RunnerHost? holder = null;
        var scriptRuns = 0;
        await using var host = RunnerHost.Create(_ =>
        {
            Interlocked.Increment(ref scriptRuns);
            holder!.Service<MissionCancellationRegistry>().RequestStop("mission-a012-sync", MissionStatus.Paused, "owner pause during the model call");
            return RunnerScript.TwoReads();
        });
        holder = host;
        File.WriteAllText(Path.Combine(host.Work, "a.txt"), "alpha\n");
        File.WriteAllText(Path.Combine(host.Work, "b.txt"), "beta\n");
        var mission = host.Seed("mission-a012-sync");
        await host.Service<PermissionSyncService>().FlushIfDueAsync(CancellationToken.None);
        Assert.Equal(0, Volatile.Read(ref scriptRuns));

        var after = await host.Service<MissionRunner>().RunToCompletionAsync(mission.Id, CancellationToken.None);

        Assert.Equal(MissionStatus.Paused, after.Status);
        Assert.Equal(1, Volatile.Read(ref scriptRuns));
        var transcript = JsonSerializer.Deserialize<List<RyzhukOsChatMessage>>(after.TranscriptJson, RyzhukJson.Options)!;
        var requested = transcript.SelectMany(m => m.ToolCalls ?? []).Select(c => c.Id).ToList();
        var answered = transcript.Where(m => m.Role == "tool").Select(m => m.ToolCallId).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(2, requested.Count);
        Assert.All(requested, id => Assert.Contains(id, answered));
    }
}
