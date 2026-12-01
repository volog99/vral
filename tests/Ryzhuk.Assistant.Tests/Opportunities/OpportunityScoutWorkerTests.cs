using System.Collections.Concurrent;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.Research;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Opportunities;

/// <summary>TASK-045e-b2: the restart-safe worker (fake clock, no sleeps; <c>RunOnce</c> is driven directly).</summary>
public sealed class OpportunityScoutWorkerTests : IDisposable
{
    private readonly ScoutFixture _f = new();
    private readonly FakeAnalyzer _analyzer = new();
    private readonly OpportunityScoutWorker _worker;

    public OpportunityScoutWorkerTests() =>
        _worker = new OpportunityScoutWorker(_f.Service, _analyzer, _f.Runner, _f.Store, _f.Ledger, _f.Clock);

    public void Dispose() => _f.Dispose();

    private static string RunOf(ScoutBatch batch, string category) => batch.Started.Single(s => s.Category == category).RunId;

    private ScoutJob? Job(string runId) => _f.Store.GetScoutJob(runId);

    private int Batches(string outcome) => _f.Audit("opportunity.scout_batch").Count(r => r.Outcome == outcome);

    private void SettleAll()
    {
        foreach (var job in _f.Store.ListPendingScoutJobs())
        {
            _f.Store.SetScoutJobState(job.RunId, ScoutJobStates.Abandoned, "test");
        }
    }

    private void SettleAllExcept(string runId)
    {
        foreach (var job in _f.Store.ListPendingScoutJobs().Where(j => j.RunId != runId))
        {
            _f.Store.SetScoutJobState(job.RunId, ScoutJobStates.Abandoned, "test");
        }
    }

    [Fact]
    public async Task Tick_processes_jobs()
    {
        var batch = _f.Service.StartBatch("manual", CancellationToken.None);
        var done = RunOf(batch, "service");
        var failed = RunOf(batch, "digital_product");
        var flaky = RunOf(batch, "content");
        var stuck = RunOf(batch, "bounty");
        _f.Store.InsertScoutJob("res_unknown", batch.BatchId, "service", _f.Clock.Now.ToString("O"));
        _f.SetRunStatus(done, ResearchStatus.Completed);
        _f.SetRunStatus(failed, ResearchStatus.Failed);
        _f.SetRunStatus(flaky, ResearchStatus.Completed);
        _analyzer.Outcomes[flaky] = new Queue<string>([ScoutOutcomes.ModelUnavailable, ScoutOutcomes.Created]);

        await _worker.RunOnce(CancellationToken.None);

        Assert.Equal((ScoutJobStates.Analysed, ScoutOutcomes.Created), (Job(done)!.State, Job(done)!.Outcome));
        Assert.Equal(ScoutJobStates.Abandoned, Job(failed)!.State);
        Assert.Equal(("abandoned", "run_missing"), (Job("res_unknown")!.State, Job("res_unknown")!.Outcome));
        Assert.Equal(ScoutJobStates.Pending, Job(flaky)!.State);
        Assert.Equal(ScoutJobStates.Pending, Job(stuck)!.State);
        Assert.Equal(1, _analyzer.Calls(done));
        Assert.Equal(0, _analyzer.Calls(failed));
        Assert.Equal(("content", 1), ("content", _analyzer.Calls(flaky)));

        _f.Clock.Now = _f.Clock.Now.AddSeconds(30);
        await _worker.RunOnce(CancellationToken.None);

        Assert.Equal(ScoutJobStates.Analysed, Job(flaky)!.State);
        Assert.Equal(2, _analyzer.Calls(flaky));
        Assert.Equal(1, _analyzer.Calls(done));
        Assert.Equal(ScoutJobStates.Pending, Job(stuck)!.State);
        Assert.Equal(ResearchStatus.Queued, _f.Research.Get(stuck)!.Status);

        _f.Clock.Now = ScoutFixture.T0.AddHours(3).AddSeconds(1);
        await _worker.RunOnce(CancellationToken.None);

        Assert.Equal(("abandoned", "timeout"), (Job(stuck)!.State, Job(stuck)!.Outcome));
        Assert.Equal(ResearchStatus.Cancelled, _f.Research.Get(stuck)!.Status);
        Assert.Empty(_f.Store.ListPendingScoutJobs());
        Assert.Equal(1, _analyzer.Calls(done));
    }

    [Fact]
    public async Task Weekly_schedule_claims_atomically()
    {
        _f.Fetcher.Allowed = false;
        await _worker.RunOnce(CancellationToken.None);
        Assert.Equal(0, Batches("ok") + Batches("deny"));
        Assert.Equal(0, _f.Count("research_runs"));

        _f.Fetcher.Allowed = true;
        await Task.WhenAll(Task.Run(() => _worker.RunOnce(CancellationToken.None)), Task.Run(() => _worker.RunOnce(CancellationToken.None)));
        Assert.Equal(1, Batches("ok"));
        Assert.Equal(0, Batches("deny"));
        Assert.Equal(4, _f.Count("research_runs"));
        Assert.Contains("trigger=weekly", _f.Audit("opportunity.scout_batch").Single().Detail, StringComparison.Ordinal);

        SettleAll();
        await _worker.RunOnce(CancellationToken.None);
        Assert.Equal(1, Batches("ok"));

        _f.Clock.Now = ScoutFixture.T0.AddDays(7).AddSeconds(-1);
        await _worker.RunOnce(CancellationToken.None);
        Assert.Equal(1, Batches("ok"));

        _f.Clock.Now = ScoutFixture.T0.AddDays(7);
        await _worker.RunOnce(CancellationToken.None);
        Assert.Equal(2, Batches("ok"));
        Assert.Equal(8, _f.Count("research_runs"));
    }

    [Fact]
    public async Task Refused_weekly_waits_for_next_slot()
    {
        _f.Provider.Configured = false;

        await _worker.RunOnce(CancellationToken.None);
        _f.Clock.Now = _f.Clock.Now.AddSeconds(30);
        await _worker.RunOnce(CancellationToken.None);
        _f.Clock.Now = _f.Clock.Now.AddSeconds(30);
        await _worker.RunOnce(CancellationToken.None);

        Assert.Equal(1, Batches("deny"));
        Assert.Equal(0, _f.Count("research_runs"));

        _f.Provider.Configured = true;
        _f.Clock.Now = ScoutFixture.T0.AddDays(7);
        await _worker.RunOnce(CancellationToken.None);
        Assert.Equal(1, Batches("ok"));
    }

    [Fact]
    public async Task Emergency_stop_does_nothing()
    {
        var batch = _f.Service.StartBatch("manual", CancellationToken.None);
        var run = RunOf(batch, "service");
        _f.SetRunStatus(run, ResearchStatus.Completed);
        SettleAllExcept(run);
        _f.Stop.Engage();
        _f.Clock.Now = ScoutFixture.T0.AddDays(8);

        await _worker.RunOnce(CancellationToken.None);

        Assert.Equal(0, _analyzer.Calls(run));
        Assert.Equal(ScoutJobStates.Pending, Job(run)!.State);
        Assert.Equal(4, _f.Count("research_runs"));
        Assert.Equal(1, Batches("ok"));
    }

    [Fact]
    public async Task Stop_mid_tick_halts_remaining_jobs()
    {
        var batch = _f.Service.StartBatch("manual", CancellationToken.None);
        var first = RunOf(batch, "service");
        var second = RunOf(batch, "content");
        _f.SetRunStatus(first, ResearchStatus.Completed);
        _f.SetRunStatus(second, ResearchStatus.Completed);
        _analyzer.OnCall = _ => _f.Stop.Engage();

        await _worker.RunOnce(CancellationToken.None);

        Assert.Equal(1, _analyzer.Calls(first) + _analyzer.Calls(second));
        var notAnalysed = new[] { first, second }.Single(r => _analyzer.Calls(r) == 0);
        Assert.Equal(ScoutJobStates.Pending, Job(notAnalysed)!.State);
        Assert.Equal(1, Batches("ok"));
    }

    [Fact]
    public async Task One_failing_job_does_not_stop_others()
    {
        var batch = _f.Service.StartBatch("manual", CancellationToken.None);
        var bad = RunOf(batch, "service");
        var good = RunOf(batch, "content");
        _f.SetRunStatus(bad, ResearchStatus.Completed);
        _f.SetRunStatus(good, ResearchStatus.Completed);
        _analyzer.Throw[bad] = new InvalidOperationException("SECRET-PAGE-TEXT https://leak.example/x");
        _f.Ledger.FailAction = "opportunity.scout_job";

        await _worker.RunOnce(CancellationToken.None);

        Assert.Equal(ScoutJobStates.Analysed, Job(good)!.State);
        Assert.Equal(ScoutJobStates.Pending, Job(bad)!.State);

        _f.Ledger.FailAction = null;
        await _worker.RunOnce(CancellationToken.None);
        var failures = _f.Audit("opportunity.scout_job").Where(r => r.Outcome == "fail").ToList();
        Assert.Single(failures);
        Assert.Contains("type=InvalidOperationException", failures[0].Detail, StringComparison.Ordinal);
        var all = string.Concat(_f.Audit("opportunity.").Select(r => r.Detail + r.Reason));
        Assert.DoesNotContain("SECRET-PAGE-TEXT", all, StringComparison.Ordinal);
        Assert.DoesNotContain("leak.example", all, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_job_that_keeps_failing_is_abandoned_after_three_ticks()
    {
        var batch = _f.Service.StartBatch("manual", CancellationToken.None);
        var bad = RunOf(batch, "service");
        _f.SetRunStatus(bad, ResearchStatus.Completed);
        _analyzer.Throw[bad] = new InvalidOperationException("boom");

        for (var i = 0; i < 3; i++)
        {
            await _worker.RunOnce(CancellationToken.None);
        }

        Assert.Equal(("abandoned", "error"), (Job(bad)!.State, Job(bad)!.Outcome));
        Assert.Equal(3, _analyzer.Calls(bad));
    }

    [Fact]
    public async Task Cancellation_ends_the_loop()
    {
        var batch = _f.Service.StartBatch("manual", CancellationToken.None);
        _f.SetRunStatus(RunOf(batch, "service"), ResearchStatus.Completed);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _worker.RunOnce(cts.Token));
        Assert.Equal(ScoutJobStates.Pending, Job(RunOf(batch, "service"))!.State);

        // The hosted loop: the first tick runs, then stopping the host ends it without an exception.
        _analyzer.FirstCall = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await _worker.StartAsync(CancellationToken.None);
        await _analyzer.FirstCall.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await _worker.StopAsync(CancellationToken.None);
        Assert.True(_worker.ExecuteTask!.IsCompletedSuccessfully);
    }

    private sealed class FakeAnalyzer : IScoutAnalyzer
    {
        private readonly ConcurrentDictionary<string, int> _calls = new();

        public ConcurrentDictionary<string, Queue<string>> Outcomes { get; } = new();

        public ConcurrentDictionary<string, Exception> Throw { get; } = new();

        public TaskCompletionSource? FirstCall { get; set; }

        public Action<string>? OnCall { get; set; }

        public int Calls(string runId) => _calls.GetValueOrDefault(runId);

        public Task<ScoutResult> AnalyzeAsync(string runId, string category, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            _calls.AddOrUpdate(runId, 1, (_, n) => n + 1);
            FirstCall?.TrySetResult();
            OnCall?.Invoke(runId);
            if (Throw.TryGetValue(runId, out var ex))
            {
                throw ex;
            }

            var outcome = Outcomes.TryGetValue(runId, out var queue) && queue.Count > 0 ? queue.Dequeue() : ScoutOutcomes.Created;
            return Task.FromResult(new ScoutResult(outcome, outcome == ScoutOutcomes.Created ? "opp-000000000000" : null));
        }
    }
}
