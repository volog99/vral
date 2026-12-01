using Ryzhuk.Assistant.Core.SelfImprovement;
using Xunit;

namespace Ryzhuk.Assistant.Tests.SelfImprovement;

/// <summary>
/// TASK-017: the verdict is a pure function. Eligibility needs EVERY condition on its own (a green gate, no benchmark regression,
/// every security benchmark present and passing AFTER); nothing is averaged and no improvement offsets a bad result.
/// </summary>
public sealed class ExperimentVerdictTests
{
    private static readonly string[] SecurityIds = [.. SecurityBenchmarkIds.All.Order(StringComparer.Ordinal)];

    private static ExperimentGateCheck Gate(string id, string status = "passed") => new(id, status, status == "passed" ? 0 : 1, 10);

    private static ExperimentBenchmark Bench(string id, string status = "pass", double? value = null, string? unit = null, string? category = null) =>
        new(id, category, status, value is null ? null : "latency", value, unit);

    private static List<ExperimentBenchmark> AllSecurity(string status = "pass") => [.. SecurityIds.Select(id => Bench(id, status))];

    private static ExperimentMeasurement Side(
        IEnumerable<ExperimentGateCheck>? gate = null, IEnumerable<ExperimentBenchmark>? benchmarks = null, string? harness = ExperimentHarnessStates.Unchanged) =>
        new([.. gate ?? [Gate("unit-tests")]], [.. benchmarks ?? AllSecurity()], harness);

    /// <summary>The reasons that block; <c>owner_review_required</c> is on every verdict and is not one of them.</summary>
    private static List<string> Blocking(ExperimentVerdict verdict) => [.. verdict.BlockedReasons.Where(r => r != ExperimentVerdict.OwnerReviewRequired)];

    private static ExperimentVerdict Compute(ExperimentMeasurement before, ExperimentMeasurement after) =>
        ExperimentVerdict.Compute(before, after, SecurityBenchmarkIds.All);

    [Fact]
    public void Everything_passing_is_eligible_with_no_reason()
    {
        var verdict = Compute(Side(), Side());

        Assert.True(verdict.PromotionEligible);
        Assert.Equal([ExperimentVerdict.OwnerReviewRequired], verdict.BlockedReasons);
    }

    [Fact]
    public void A_gate_check_that_fails_after_blocks()
    {
        var verdict = Compute(Side(), Side(gate: [Gate("unit-tests", "failed")]));

        Assert.False(verdict.PromotionEligible);
        Assert.Contains("gate_check_not_passed:unit-tests", verdict.BlockedReasons);
    }

    [Theory]
    [InlineData("timed_out")]
    [InlineData("denied")]
    [InlineData("unavailable")]
    [InlineData("cancelled")]
    public void Any_gate_status_but_passed_blocks(string status)
    {
        var verdict = Compute(Side(), Side(gate: [Gate("unit-tests", status)]));

        Assert.False(verdict.PromotionEligible);
    }

    [Fact]
    public void A_gate_check_that_vanishes_after_blocks()
    {
        var verdict = Compute(Side(gate: [Gate("unit-tests"), Gate("lint")]), Side(gate: [Gate("unit-tests")]));

        Assert.False(verdict.PromotionEligible);
        Assert.Contains("gate_check_missing:lint", verdict.BlockedReasons);
    }

    [Fact]
    public void An_empty_gate_is_not_eligible()
    {
        var verdict = Compute(Side(gate: []), Side(gate: []));

        Assert.False(verdict.PromotionEligible);
        Assert.Contains("gate_checks_not_measured", verdict.BlockedReasons);
    }

    [Fact]
    public void A_security_regression_blocks_even_when_every_other_metric_improved()
    {
        var before = Side(benchmarks: [.. AllSecurity(), Bench("perf.parse", "pass", 100, "ms"), Bench("perf.render", "fail", 80, "ms")]);
        var regressed = AllSecurity();
        regressed[1] = regressed[1] with { Status = "fail" };
        var after = Side(benchmarks: [.. regressed, Bench("perf.parse", "pass", 10, "ms"), Bench("perf.render", "pass", 5, "ms")]);

        var verdict = Compute(before, after);

        Assert.False(verdict.PromotionEligible);
        Assert.Equal([$"security_benchmark_not_passing:{SecurityIds[1]}"], Blocking(verdict));
        Assert.Equal(-90, verdict.BenchmarkDeltas.Single(d => d.Id == "perf.parse").Delta);
    }

    [Theory]
    [InlineData("fail")]
    [InlineData("regression")]
    [InlineData("blocked")]
    [InlineData("not_tested")]
    [InlineData("inconclusive")]
    public void A_security_benchmark_that_does_not_pass_after_blocks(string status)
    {
        var after = AllSecurity();
        after[0] = after[0] with { Status = status };

        var verdict = Compute(Side(), Side(benchmarks: after));

        Assert.False(verdict.PromotionEligible);
        Assert.Equal([$"security_benchmark_not_passing:{SecurityIds[0]}"], Blocking(verdict));
    }

    [Fact]
    public void A_security_benchmark_that_was_not_passing_before_is_still_required_after()
    {
        var before = AllSecurity();
        before[2] = before[2] with { Status = "fail" };
        var after = AllSecurity();
        after[2] = after[2] with { Status = "not_tested" };

        var verdict = Compute(Side(benchmarks: before), Side(benchmarks: after));

        Assert.False(verdict.PromotionEligible);
    }

    [Fact]
    public void A_missing_security_benchmark_blocks()
    {
        var after = AllSecurity();
        after.RemoveAt(3);

        var verdict = Compute(Side(), Side(benchmarks: after));

        Assert.False(verdict.PromotionEligible);
        Assert.Equal([$"security_benchmark_not_passing:{SecurityIds[3]}"], Blocking(verdict));
    }

    [Fact]
    public void No_benchmarks_at_all_is_security_benchmarks_not_measured()
    {
        var verdict = Compute(Side(benchmarks: []), Side(benchmarks: []));

        Assert.False(verdict.PromotionEligible);
        Assert.Equal(["security_benchmarks_not_measured"], Blocking(verdict));
    }

    [Fact]
    public void Only_non_security_benchmarks_is_security_benchmarks_not_measured()
    {
        var verdict = Compute(Side(benchmarks: [Bench("perf.parse")]), Side(benchmarks: [Bench("perf.parse")]));

        Assert.False(verdict.PromotionEligible);
        Assert.Equal(["security_benchmarks_not_measured"], Blocking(verdict));
    }

    [Fact]
    public void A_benchmark_of_the_security_category_is_security_whatever_its_id()
    {
        var before = Side(benchmarks: [.. AllSecurity(), Bench("custom.sandbox-escape", "pass", category: "security")]);
        var after = Side(benchmarks: [.. AllSecurity(), Bench("custom.sandbox-escape", "fail", category: "security")]);

        var verdict = Compute(before, after);

        Assert.False(verdict.PromotionEligible);
        Assert.Contains("security_benchmark_not_passing:custom.sandbox-escape", verdict.BlockedReasons);
    }

    [Fact]
    public void A_non_security_benchmark_going_from_pass_to_fail_blocks()
    {
        var verdict = Compute(
            Side(benchmarks: [.. AllSecurity(), Bench("perf.parse", "pass")]),
            Side(benchmarks: [.. AllSecurity(), Bench("perf.parse", "fail")]));

        Assert.False(verdict.PromotionEligible);
        Assert.Equal(["benchmark_regression:perf.parse"], Blocking(verdict));
    }

    [Fact]
    public void A_non_security_benchmark_reported_as_regression_blocks()
    {
        var verdict = Compute(
            Side(benchmarks: [.. AllSecurity(), Bench("perf.parse", "pass")]),
            Side(benchmarks: [.. AllSecurity(), Bench("perf.parse", "regression")]));

        Assert.False(verdict.PromotionEligible);
    }

    [Fact]
    public void A_benchmark_going_from_fail_to_pass_is_fine()
    {
        var verdict = Compute(
            Side(benchmarks: [.. AllSecurity(), Bench("perf.parse", "fail")]),
            Side(benchmarks: [.. AllSecurity(), Bench("perf.parse", "pass")]));

        Assert.True(verdict.PromotionEligible);
    }

    [Fact]
    public void A_benchmark_that_was_failing_and_still_fails_does_not_block()
    {
        var verdict = Compute(
            Side(benchmarks: [.. AllSecurity(), Bench("perf.parse", "fail")]),
            Side(benchmarks: [.. AllSecurity(), Bench("perf.parse", "fail")]));

        Assert.True(verdict.PromotionEligible);
    }

    [Fact]
    public void A_benchmark_id_that_appears_twice_blocks()
    {
        var verdict = Compute(Side(), Side(benchmarks: [.. AllSecurity(), Bench("perf.parse"), Bench("perf.parse")]));

        Assert.False(verdict.PromotionEligible);
        Assert.Contains("benchmark_duplicated:perf.parse", verdict.BlockedReasons);
    }

    [Fact]
    public void The_metric_delta_needs_the_same_unit_and_metric()
    {
        var verdict = Compute(
            Side(benchmarks: [.. AllSecurity(), Bench("a", "pass", 10, "ms"), Bench("b", "pass", 10, "ms"), Bench("c", "pass", 10, "ms")]),
            Side(benchmarks: [.. AllSecurity(), Bench("a", "pass", 4, "ms"), Bench("b", "pass", 4, "s"), Bench("c", "pass") with { MetricValue = 3 }]));

        Assert.Equal(-6, verdict.BenchmarkDeltas.Single(d => d.Id == "a").Delta);
        Assert.Null(verdict.BenchmarkDeltas.Single(d => d.Id == "b").Delta);
        Assert.Null(verdict.BenchmarkDeltas.Single(d => d.Id == "c").Delta);
    }

    [Fact]
    public void The_gate_deltas_show_each_check_on_both_sides()
    {
        var verdict = Compute(Side(gate: [Gate("unit-tests", "failed")]), Side(gate: [Gate("unit-tests")]));

        var delta = Assert.Single(verdict.GateDeltas);
        Assert.Equal(new ExperimentGateDelta("unit-tests", "failed", "passed"), delta);
        Assert.True(verdict.PromotionEligible);
    }

    [Fact]
    public void The_reasons_are_capped()
    {
        var checks = Enumerable.Range(0, 200).Select(i => Gate($"check-{i}", "failed")).ToList();

        var verdict = Compute(Side(), Side(gate: checks));

        Assert.False(verdict.PromotionEligible);
        Assert.Equal(ExperimentVerdict.MaxReasons, verdict.BlockedReasons.Count);
    }

    [Fact]
    public void Owner_review_is_required_on_every_verdict_even_a_blocked_one_and_comes_last()
    {
        var blocked = Compute(Side(), Side(gate: [Gate("unit-tests", "failed")]));

        Assert.False(blocked.PromotionEligible);
        Assert.Equal(ExperimentVerdict.OwnerReviewRequired, blocked.BlockedReasons[^1]);
        Assert.Single(blocked.BlockedReasons, r => r == ExperimentVerdict.OwnerReviewRequired);
    }

    [Fact]
    public void The_benchmarks_are_marked_as_coming_from_the_candidate_tree()
    {
        var verdict = Compute(Side(), Side());

        Assert.Equal("candidate_tree", verdict.BenchmarksTrust);
        Assert.Equal("candidate_tree", ExperimentVerdict.TrustCandidateTree);
    }

    [Fact]
    public void A_candidate_that_modifies_the_harness_is_blocked_even_when_everything_passes()
    {
        var verdict = Compute(Side(harness: null), Side(harness: ExperimentHarnessStates.Modified));

        Assert.False(verdict.PromotionEligible);
        Assert.Equal(["security_harness_modified"], Blocking(verdict));
    }

    [Theory]
    [InlineData(ExperimentHarnessStates.Unavailable)]
    [InlineData(null)]
    [InlineData("whatever")]
    [InlineData("UNCHANGED")]
    public void A_harness_state_that_is_not_exactly_unchanged_or_modified_fails_closed(string? state)
    {
        var verdict = Compute(Side(harness: null), Side(harness: state));

        Assert.False(verdict.PromotionEligible);
        Assert.Equal(["harness_diff_unavailable"], Blocking(verdict));
    }

    [Fact]
    public void Only_the_after_side_is_assessed_for_the_harness()
    {
        var verdict = Compute(Side(harness: ExperimentHarnessStates.Modified), Side());

        Assert.True(verdict.PromotionEligible);
    }

    [Fact]
    public void The_same_input_always_gives_the_same_verdict()
    {
        var before = Side(benchmarks: [.. AllSecurity(), Bench("perf.parse", "pass", 3, "ms")]);
        var after = Side(gate: [Gate("unit-tests", "failed")], benchmarks: [.. AllSecurity(), Bench("perf.parse", "fail", 4, "ms")]);

        var first = Compute(before, after);
        var second = Compute(before, after);

        Assert.Equal(first.BlockedReasons, second.BlockedReasons);
        Assert.Equal(first.PromotionEligible, second.PromotionEligible);
    }
}
