using Ryzhuk.Assistant.Core.SelfImprovement;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.SelfImprovement;

/// <summary>TASK-017: the experiment store. Every state change is a compare-and-set; the measurement and the verdict are written once.</summary>
public sealed class ExperimentStoreTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 15, 8, 0, 0, TimeSpan.Zero);
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";
    private const string Sha2 = "fedcba9876543210fedcba9876543210fedcba98";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-exp-store-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTime _time = new(T0);
    private readonly SqliteExperimentStore _store;

    public ExperimentStoreTests()
    {
        _store = new SqliteExperimentStore(new AssistantDataPaths(_dataRoot), _time);
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
    }

    private ExperimentRecord Record(string? id = null, string? task = null, DateTimeOffset? createdAt = null) =>
        new(id ?? ExperimentIds.New(), task ?? "ct-" + Guid.NewGuid().ToString("N")[..12], "ryzhuk-assistant", Sha, Sha2, ExperimentStatus.Sandbox, createdAt ?? T0);

    private static ExperimentMeasurementPair Pair() =>
        new(
            new ExperimentMeasurement([new ExperimentGateCheck("unit-tests", "passed", 0, 12)], [new ExperimentBenchmark("core.policy.deny-dangerous", null, "pass", null, null, null)]),
            new ExperimentMeasurement([new ExperimentGateCheck("unit-tests", "passed", 0, 9)], [new ExperimentBenchmark("core.policy.deny-dangerous", null, "pass", "latency", 3.5, "ms")]));

    /// <summary>The records hold lists, so equality is by content (the stored JSON), not by reference.</summary>
    private static void AssertSameMeasurement(ExperimentMeasurementPair expected, ExperimentMeasurementPair? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(expected, Ryzhuk.Assistant.Contracts.RyzhukJson.Options),
            System.Text.Json.JsonSerializer.Serialize(actual, Ryzhuk.Assistant.Contracts.RyzhukJson.Options));
    }

    private static ExperimentVerdict Verdict(ExperimentMeasurementPair pair) =>
        ExperimentVerdict.Compute(pair.Before, pair.After, SecurityBenchmarkIds.All);

    private static ExperimentPromotion Approval(string approvalId, string state) =>
        ExperimentPromotion.None with { State = state, ApprovalId = approvalId, Target = "dev", TargetSha = Sha, TreeId = Sha2 };

    private ExperimentRecord Inserted()
    {
        var record = Record();
        Assert.True(_store.TryInsert(record));
        return record;
    }

    [Fact]
    public void An_experiment_round_trips()
    {
        var record = Inserted();

        var read = _store.Get(record.Id);

        Assert.Equal(record, read);
        Assert.Null(_store.Get(ExperimentIds.New()));
    }

    [Fact]
    public void Only_one_experiment_exists_per_coding_task()
    {
        var first = Record(task: "ct-aaaaaaaaaaaa");
        var second = Record(task: "ct-aaaaaaaaaaaa");

        Assert.True(_store.TryInsert(first));
        Assert.False(_store.TryInsert(second));
        Assert.Null(_store.Get(second.Id));
        Assert.Single(_store.List(10));
    }

    [Fact]
    public void A_repeated_id_is_not_inserted_twice()
    {
        var first = Record();

        Assert.True(_store.TryInsert(first));
        Assert.False(_store.TryInsert(Record(id: first.Id)));
    }

    [Fact]
    public void A_new_experiment_must_start_in_sandbox_with_no_measurement()
    {
        var pair = Pair();

        Assert.Throws<ArgumentException>(() => _store.TryInsert(Record() with { Status = ExperimentStatus.Measured }));
        Assert.Throws<ArgumentException>(() => _store.TryInsert(Record() with { Measurement = pair }));
        Assert.Throws<ArgumentException>(() => _store.TryInsert(Record() with { Verdict = Verdict(pair) }));
    }

    [Fact]
    public void Sandbox_to_measured_writes_the_measurement_and_the_verdict_once()
    {
        var record = Inserted();
        var pair = Pair();
        var verdict = Verdict(pair);
        _time.Now = T0.AddMinutes(5);

        Assert.True(_store.TryTransition(record.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, pair, verdict));

        var read = _store.Get(record.Id)!;
        Assert.Equal(ExperimentStatus.Measured, read.Status);
        Assert.Equal(T0.AddMinutes(5), read.MeasuredAt);
        AssertSameMeasurement(pair, read.Measurement);
        Assert.Equal(verdict.PromotionEligible, read.Verdict!.PromotionEligible);
        Assert.Equal(verdict.BlockedReasons, read.Verdict.BlockedReasons);
        Assert.Equal(record.CodingTaskId, read.CodingTaskId);
        Assert.Equal(record.CreatedAt, read.CreatedAt);
        Assert.Null(read.ErrorCode);

        // The same move again finds the experiment already out of Sandbox.
        Assert.False(_store.TryTransition(record.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, pair, verdict));
    }

    [Fact]
    public void A_measurement_that_would_overwrite_an_existing_one_is_not_written()
    {
        var record = Inserted();
        var pair = Pair();
        Assert.True(_store.TryTransition(record.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, pair, Verdict(pair)));
        var other = Pair() with { Before = new ExperimentMeasurement([], []) };

        Assert.False(_store.TryTransition(record.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, other, Verdict(other)));

        AssertSameMeasurement(pair, _store.Get(record.Id)!.Measurement);
    }

    [Fact]
    public void A_transition_from_the_wrong_state_changes_nothing()
    {
        var record = Inserted();

        // TASK-018: the move to Promoted is only ever made with the promotion record of its approval (see ExperimentPromotionStoreTests).
        Assert.Throws<ArgumentException>(() => _store.TryTransition(record.Id, ExperimentStatus.Measured, ExperimentStatus.Promoted));
        Assert.False(_store.TryTransition(record.Id, ExperimentStatus.Measured, ExperimentStatus.Promoted, promotion: Approval("approval-1", ExperimentPromotionStates.None)));
        Assert.False(_store.TryTransition(ExperimentIds.New(), ExperimentStatus.Sandbox, ExperimentStatus.Measured, Pair(), Verdict(Pair())));

        Assert.Equal(ExperimentStatus.Sandbox, _store.Get(record.Id)!.Status);
    }

    [Theory]
    [InlineData(ExperimentStatus.Sandbox, ExperimentStatus.Sandbox)]
    [InlineData(ExperimentStatus.Sandbox, ExperimentStatus.Promoted)]
    [InlineData(ExperimentStatus.Sandbox, ExperimentStatus.RolledBack)]
    [InlineData(ExperimentStatus.Measured, ExperimentStatus.Sandbox)]
    [InlineData(ExperimentStatus.Measured, ExperimentStatus.RolledBack)]
    [InlineData(ExperimentStatus.Promoted, ExperimentStatus.Measured)]
    [InlineData(ExperimentStatus.RolledBack, ExperimentStatus.Sandbox)]
    public void A_disallowed_edge_returns_false_even_from_the_current_state(ExperimentStatus from, ExperimentStatus to)
    {
        var record = Inserted();

        Assert.False(_store.TryTransition(record.Id, from, to));
        Assert.Equal(ExperimentStatus.Sandbox, _store.Get(record.Id)!.Status);
    }

    [Fact]
    public void The_forward_chain_is_measured_promoted_rolled_back()
    {
        var record = Inserted();
        var pair = Pair();

        Assert.True(_store.TryTransition(record.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, pair, Verdict(pair)));
        var promote = Approval("approval-1", ExperimentPromotionStates.PendingApproval);
        Assert.True(_store.TryUpdatePromotion(record.Id, ExperimentStatus.Measured, ExperimentPromotion.None, promote));
        Assert.True(_store.TryTransition(record.Id, ExperimentStatus.Measured, ExperimentStatus.Promoted, promotion: promote with { State = ExperimentPromotionStates.None, PromotedCommit = Sha2 }));
        var rollback = Approval("approval-2", ExperimentPromotionStates.RollbackPendingApproval) with { PromotedCommit = Sha2 };
        Assert.True(_store.TryUpdatePromotion(record.Id, ExperimentStatus.Promoted, _store.Get(record.Id)!.Promotion, rollback));
        Assert.True(_store.TryTransition(record.Id, ExperimentStatus.Promoted, ExperimentStatus.RolledBack, promotion: rollback with { State = ExperimentPromotionStates.None, RollbackCommit = Sha }));

        var read = _store.Get(record.Id)!;
        Assert.Equal(ExperimentStatus.RolledBack, read.Status);
        AssertSameMeasurement(pair, read.Measurement);
    }

    [Fact]
    public void The_measurement_is_required_by_sandbox_to_measured_and_refused_elsewhere()
    {
        var record = Inserted();
        var pair = Pair();

        Assert.Throws<ArgumentException>(() => _store.TryTransition(record.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured));
        Assert.Throws<ArgumentException>(() => _store.TryTransition(record.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, pair));
        Assert.Throws<ArgumentException>(() => _store.TryTransition(record.Id, ExperimentStatus.Measured, ExperimentStatus.Promoted, pair, Verdict(pair)));
        Assert.Equal(ExperimentStatus.Sandbox, _store.Get(record.Id)!.Status);
    }

    [Fact]
    public async Task Racing_transitions_have_exactly_one_winner()
    {
        var record = Inserted();
        var pair = Pair();
        var verdict = Verdict(pair);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            Task.Run(() => _store.TryTransition(record.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, pair, verdict))));

        Assert.Equal(1, results.Count(r => r));
    }

    [Fact]
    public void Begin_measure_is_a_single_flight_marker()
    {
        var record = Inserted();

        Assert.True(_store.TryBeginMeasure(record.Id));
        Assert.False(_store.TryBeginMeasure(record.Id));
        Assert.Equal(ExperimentErrors.Measuring, _store.Get(record.Id)!.ErrorCode);
        Assert.False(_store.TryBeginMeasure(ExperimentIds.New()));
    }

    [Fact]
    public async Task Racing_begin_measure_calls_have_exactly_one_winner()
    {
        var record = Inserted();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => _store.TryBeginMeasure(record.Id))));

        Assert.Equal(1, results.Count(r => r));
    }

    [Fact]
    public void Begin_measure_is_refused_outside_sandbox()
    {
        var record = Inserted();
        var pair = Pair();
        Assert.True(_store.TryTransition(record.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, pair, Verdict(pair)));

        Assert.False(_store.TryBeginMeasure(record.Id));
    }

    [Fact]
    public void End_measure_replaces_the_marker_and_allows_a_new_attempt()
    {
        var record = Inserted();
        Assert.True(_store.TryBeginMeasure(record.Id));

        Assert.True(_store.TryEndMeasure(record.Id, ExperimentErrors.MeasureFailed));

        Assert.Equal(ExperimentErrors.MeasureFailed, _store.Get(record.Id)!.ErrorCode);
        Assert.False(_store.TryEndMeasure(record.Id, ExperimentErrors.MeasureFailed));
        Assert.True(_store.TryBeginMeasure(record.Id));
    }

    [Fact]
    public void End_measure_without_a_running_measurement_changes_nothing()
    {
        var record = Inserted();

        Assert.False(_store.TryEndMeasure(record.Id, ExperimentErrors.MeasureFailed));
        Assert.Null(_store.Get(record.Id)!.ErrorCode);
    }

    [Fact]
    public void A_successful_measurement_clears_the_marker()
    {
        var record = Inserted();
        var pair = Pair();
        Assert.True(_store.TryBeginMeasure(record.Id));

        Assert.True(_store.TryTransition(record.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, pair, Verdict(pair)));

        Assert.Null(_store.Get(record.Id)!.ErrorCode);
    }

    [Fact]
    public void A_restart_marks_every_running_measurement_interrupted()
    {
        var running = Inserted();
        var idle = Inserted();
        Assert.True(_store.TryBeginMeasure(running.Id));

        Assert.Equal(1, _store.InterruptMeasuring());

        Assert.Equal(ExperimentErrors.Interrupted, _store.Get(running.Id)!.ErrorCode);
        Assert.Null(_store.Get(idle.Id)!.ErrorCode);
        Assert.Equal(0, _store.InterruptMeasuring());
        Assert.True(_store.TryBeginMeasure(running.Id));
    }

    [Fact]
    public void The_list_is_newest_first_and_bounded()
    {
        var oldest = Record(createdAt: T0);
        var middle = Record(createdAt: T0.AddMinutes(1));
        var newest = Record(createdAt: T0.AddMinutes(2));
        Assert.True(_store.TryInsert(middle));
        Assert.True(_store.TryInsert(oldest));
        Assert.True(_store.TryInsert(newest));

        Assert.Equal([newest.Id, middle.Id, oldest.Id], _store.List(10).Select(e => e.Id));
        Assert.Equal([newest.Id, middle.Id], _store.List(2).Select(e => e.Id));
        Assert.Single(_store.List(1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(201)]
    public void A_limit_out_of_range_is_refused(int limit)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _store.List(limit));
    }

    [Fact]
    public void The_state_survives_a_new_store_on_the_same_database()
    {
        var record = Inserted();

        var reopened = new SqliteExperimentStore(new AssistantDataPaths(_dataRoot), _time);

        Assert.Equal(record, reopened.Get(record.Id));
    }

    private sealed class FakeTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
