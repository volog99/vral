using Ryzhuk.Assistant.Core.Benchmarks;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class SelfAssessmentRunnerTests
{
    [Fact]
    public async Task Successful_benchmark_with_evidence_is_reported_as_pass()
    {
        var runner = new SelfAssessmentRunner([new FakeBenchmark(new BenchmarkObservation(
            BenchmarkStatus.Pass, "worked", "assertion=registry_nonempty", "items", 4, 1, "count"))]);

        var report = await runner.RunAllAsync();

        Assert.Equal(BenchmarkStatus.Pass, report.OverallStatus);
        Assert.Equal(1, report.PassCount);
        Assert.Equal(0, report.FailCount);
        Assert.Equal("assertion=registry_nonempty", Assert.Single(report.Results).Evidence);
        Assert.Equal(4, report.Results[0].MetricValue);
        Assert.NotEqual("unknown", report.Framework);
    }

    [Fact]
    public async Task Passing_result_without_evidence_is_downgraded_to_inconclusive()
    {
        var runner = new SelfAssessmentRunner([new FakeBenchmark(new BenchmarkObservation(
            BenchmarkStatus.Pass, "trust me", ""))]);

        var report = await runner.RunAllAsync();

        Assert.Equal(BenchmarkStatus.Inconclusive, report.OverallStatus);
        Assert.Equal(BenchmarkStatus.Inconclusive, Assert.Single(report.Results).Status);
    }

    [Fact]
    public async Task Benchmark_exception_is_a_failure_without_persisting_exception_message()
    {
        var runner = new SelfAssessmentRunner([new ThrowingBenchmark()]);

        var report = await runner.RunAllAsync();

        Assert.Equal(BenchmarkStatus.Fail, report.OverallStatus);
        var result = Assert.Single(report.Results);
        Assert.Contains("InvalidOperationException", result.Evidence);
        Assert.DoesNotContain("secret-value", result.Evidence);
    }

    [Fact]
    public async Task Empty_suite_is_not_tested_not_passed()
    {
        var runner = new SelfAssessmentRunner([]);

        var report = await runner.RunAllAsync();

        Assert.Equal(BenchmarkStatus.NotTested, report.OverallStatus);
        Assert.Empty(report.Results);
        Assert.Equal(0, report.PassCount);
    }

    [Fact]
    public void Duplicate_benchmark_ids_are_rejected()
    {
        var benchmark = new FakeBenchmark(new BenchmarkObservation(BenchmarkStatus.Pass, "ok", "test=1"));

        Assert.Throws<ArgumentException>(() => new SelfAssessmentRunner([benchmark, benchmark]));
    }

    [Fact]
    public async Task Benchmark_report_preserves_target_previous_baseline_and_delta()
    {
        var runner = new SelfAssessmentRunner([new FakeBenchmark(new BenchmarkObservation(
            BenchmarkStatus.Pass, "measured", "fixture=baseline-delta", "latency_ms", 80, 100, "ms",
            TargetValue: 60, PreviousBaseline: 100, Delta: -20))]);

        var result = Assert.Single((await runner.RunAllAsync()).Results);

        Assert.Equal(80, result.MetricValue);
        Assert.Equal(60, result.TargetValue);
        Assert.Equal(100, result.PreviousBaseline);
        Assert.Equal(-20, result.Delta);
    }

    private sealed class FakeBenchmark(BenchmarkObservation observation) : ICapabilityBenchmark
    {
        public CapabilityBenchmarkDefinition Definition { get; } = new()
        {
            Id = "test.benchmark",
            CapabilityId = "test.capability",
            Name = "Test benchmark",
            Version = "1.0",
            RiskLevel = "safe",
            Description = "Test fixture."
        };

        public Task<BenchmarkObservation> RunAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(observation);
        }
    }

    private sealed class ThrowingBenchmark : ICapabilityBenchmark
    {
        public CapabilityBenchmarkDefinition Definition { get; } = new()
        {
            Id = "test.throwing",
            CapabilityId = "test.capability",
            Name = "Throwing benchmark",
            Version = "1.0",
            RiskLevel = "safe",
            Description = "Test fixture that throws."
        };

        public Task<BenchmarkObservation> RunAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("secret-value must not be copied into evidence");
    }
}
