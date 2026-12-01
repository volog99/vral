using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Serialization;
using Ryzhuk.Assistant.Core.Capabilities;

namespace Ryzhuk.Assistant.Core.Benchmarks;

/// <summary>Outcome states are deliberately explicit: missing evidence must never be treated as a pass.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BenchmarkStatus
{
    Pass,
    Fail,
    Blocked,
    NotTested,
    Inconclusive,
    Regression
}

public sealed record CapabilityBenchmarkDefinition
{
    public required string Id { get; init; }
    public required string CapabilityId { get; init; }
    public required string Name { get; init; }
    public required string Version { get; init; }
    public required string RiskLevel { get; init; }
    public required string Description { get; init; }
}

public sealed record BenchmarkObservation(
    BenchmarkStatus Status,
    string Summary,
    string Evidence,
    string? MetricName = null,
    double? MetricValue = null,
    double? Threshold = null,
    string? Unit = null,
    double? TargetValue = null,
    double? PreviousBaseline = null,
    double? Delta = null);

public interface ICapabilityBenchmark
{
    CapabilityBenchmarkDefinition Definition { get; }
    Task<BenchmarkObservation> RunAsync(CancellationToken cancellationToken);
}

public sealed record CapabilityBenchmarkResult
{
    public required string BenchmarkId { get; init; }
    public required string CapabilityId { get; init; }
    public required string Name { get; init; }
    public required string Version { get; init; }
    public required BenchmarkStatus Status { get; init; }
    public required string Summary { get; init; }
    public required string Evidence { get; init; }
    public required DateTimeOffset StartedAtUtc { get; init; }
    public required DateTimeOffset CompletedAtUtc { get; init; }
    public required double DurationMilliseconds { get; init; }
    public string? MetricName { get; init; }
    public double? MetricValue { get; init; }
    public double? Threshold { get; init; }
    public string? Unit { get; init; }
    /// <summary>Explicit target; null means no target has been defined.</summary>
    public double? TargetValue { get; init; }
    /// <summary>Previous measured baseline; null means no valid baseline exists.</summary>
    public double? PreviousBaseline { get; init; }
    /// <summary>Current minus previous baseline; null until both values are measured.</summary>
    public double? Delta { get; init; }
}

public sealed record SelfAssessmentReport
{
    public required string RunId { get; init; }
    public required string SuiteVersion { get; init; }
    public required string Commit { get; init; }
    public required string OperatingSystem { get; init; }
    public required string Framework { get; init; }
    public required string ProcessArchitecture { get; init; }
    public required DateTimeOffset StartedAtUtc { get; init; }
    public required DateTimeOffset CompletedAtUtc { get; init; }
    public required BenchmarkStatus OverallStatus { get; init; }
    public required IReadOnlyList<CapabilityBenchmarkResult> Results { get; init; }

    public int PassCount => Results.Count(x => x.Status == BenchmarkStatus.Pass);
    public int FailCount => Results.Count(x => x.Status == BenchmarkStatus.Fail);
    public int BlockedCount => Results.Count(x => x.Status == BenchmarkStatus.Blocked);
    public int NotTestedCount => Results.Count(x => x.Status == BenchmarkStatus.NotTested);
    public int InconclusiveCount => Results.Count(x => x.Status == BenchmarkStatus.Inconclusive);
    public int RegressionCount => Results.Count(x => x.Status == BenchmarkStatus.Regression);
}

/// <summary>
/// Runs only registered, bounded benchmark probes. The AI does not choose pass/fail after seeing the result:
/// each probe returns a typed outcome and a report cannot turn missing evidence into PASS.
/// </summary>
public sealed class SelfAssessmentRunner
{
    public const string CurrentSuiteVersion = "1.0";
    private readonly IReadOnlyList<ICapabilityBenchmark> _benchmarks;
    private volatile SelfAssessmentReport? _lastReport;

    /// <summary>The report of the latest run completed by this process, or null before the first one. Read-only: it never runs a probe.</summary>
    public SelfAssessmentReport? LastReport => _lastReport;

    public SelfAssessmentRunner(IEnumerable<ICapabilityBenchmark> benchmarks)
    {
        ArgumentNullException.ThrowIfNull(benchmarks);
        _benchmarks = benchmarks.ToArray();

        var duplicate = _benchmarks
            .GroupBy(x => x.Definition.Id, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
            throw new ArgumentException($"Duplicate benchmark id: {duplicate.Key}", nameof(benchmarks));

        if (_benchmarks.Any(x => string.IsNullOrWhiteSpace(x.Definition.Id)
            || string.IsNullOrWhiteSpace(x.Definition.CapabilityId)
            || string.IsNullOrWhiteSpace(x.Definition.Version)))
            throw new ArgumentException("Benchmark id, capability id, and version are required.", nameof(benchmarks));
    }

    public async Task<SelfAssessmentReport> RunAllAsync(CancellationToken cancellationToken = default)
    {
        var reportStarted = DateTimeOffset.UtcNow;
        var results = new List<CapabilityBenchmarkResult>(_benchmarks.Count);

        foreach (var benchmark in _benchmarks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var startedAt = DateTimeOffset.UtcNow;
            var timer = Stopwatch.StartNew();
            BenchmarkObservation observation;

            try
            {
                observation = await benchmark.RunAsync(cancellationToken).ConfigureAwait(false);
                if (observation is null)
                {
                    observation = new BenchmarkObservation(
                        BenchmarkStatus.Inconclusive,
                        "Benchmark returned no observation.",
                        "evidence=missing");
                }
                else if (string.IsNullOrWhiteSpace(observation.Evidence))
                {
                    observation = observation with
                    {
                        Status = BenchmarkStatus.Inconclusive,
                        Summary = "Evidence missing; success cannot be verified.",
                        Evidence = "evidence=missing"
                    };
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // Do not persist exception messages: they can contain secrets or user data.
                observation = new BenchmarkObservation(
                    BenchmarkStatus.Fail,
                    "Benchmark execution threw an exception.",
                    $"exception_type={exception.GetType().FullName ?? exception.GetType().Name}");
            }
            finally
            {
                timer.Stop();
            }

            results.Add(new CapabilityBenchmarkResult
            {
                BenchmarkId = benchmark.Definition.Id,
                CapabilityId = benchmark.Definition.CapabilityId,
                Name = benchmark.Definition.Name,
                Version = benchmark.Definition.Version,
                Status = observation.Status,
                Summary = observation.Summary,
                Evidence = observation.Evidence,
                StartedAtUtc = startedAt,
                CompletedAtUtc = DateTimeOffset.UtcNow,
                DurationMilliseconds = timer.Elapsed.TotalMilliseconds,
                MetricName = observation.MetricName,
                MetricValue = observation.MetricValue,
                Threshold = observation.Threshold,
                Unit = observation.Unit,
                TargetValue = observation.TargetValue ?? observation.Threshold,
                PreviousBaseline = observation.PreviousBaseline,
                Delta = observation.Delta
            });
        }

        var reportCompleted = DateTimeOffset.UtcNow;
        var report = new SelfAssessmentReport
        {
            RunId = Guid.NewGuid().ToString("N"),
            SuiteVersion = CurrentSuiteVersion,
            Commit = ResolveCommit(
                Environment.GetEnvironmentVariable("GITHUB_SHA"),
                typeof(SelfAssessmentRunner).Assembly
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion),
            OperatingSystem = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            Framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            ProcessArchitecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
            StartedAtUtc = reportStarted,
            CompletedAtUtc = reportCompleted,
            OverallStatus = DetermineOverallStatus(results),
            Results = results
        };
        _lastReport = report;
        return report;
    }

    /// <summary>
    /// GITHUB_SHA when it is a 7-64 character hex id, otherwise the <c>+&lt;sha&gt;</c> suffix of the assembly
    /// informational version, otherwise <c>unknown</c>. Never spawns a process; a value that is not a hex commit id is ignored.
    /// </summary>
    internal static string ResolveCommit(string? githubSha, string? informationalVersion)
    {
        var fromEnvironment = githubSha?.Trim();
        if (IsCommitId(fromEnvironment)) return fromEnvironment!;

        var plus = informationalVersion?.IndexOf('+') ?? -1;
        if (plus >= 0)
        {
            var suffix = informationalVersion![(plus + 1)..];
            if (IsCommitId(suffix)) return suffix;
        }

        return "unknown";
    }

    private static bool IsCommitId(string? value) =>
        value is { Length: >= 7 and <= 64 } && value.All(Uri.IsHexDigit);

    private static BenchmarkStatus DetermineOverallStatus(IReadOnlyCollection<CapabilityBenchmarkResult> results)
    {
        if (results.Count == 0 || results.All(x => x.Status == BenchmarkStatus.NotTested))
            return BenchmarkStatus.NotTested;
        if (results.Any(x => x.Status is BenchmarkStatus.Fail or BenchmarkStatus.Regression))
            return BenchmarkStatus.Fail;
        if (results.Any(x => x.Status is BenchmarkStatus.Blocked or BenchmarkStatus.NotTested or BenchmarkStatus.Inconclusive))
            return BenchmarkStatus.Inconclusive;
        return results.All(x => x.Status == BenchmarkStatus.Pass)
            ? BenchmarkStatus.Pass
            : BenchmarkStatus.Inconclusive;
    }
}

/// <summary>First safe runtime probe: validates that the capability registry is populated and structurally consistent.</summary>
public sealed class CapabilityRegistryIntegrityBenchmark(CapabilityRegistry registry) : ICapabilityBenchmark
{
    public CapabilityBenchmarkDefinition Definition { get; } = new()
    {
        Id = "core.capability-registry.integrity",
        CapabilityId = "core.capability-registry",
        Name = "Capability registry integrity",
        Version = "1.0",
        RiskLevel = "safe",
        Description = "Checks that the runtime capability registry contains uniquely identified capabilities."
    };

    public Task<BenchmarkObservation> RunAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var capabilities = registry.List();
        var ids = capabilities.Select(x => x.Id).ToArray();
        var valid = ids.Length > 0
            && ids.All(x => !string.IsNullOrWhiteSpace(x))
            && ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() == ids.Length;

        var evidence = $"registered_capabilities={ids.Length}; unique_ids={ids.Distinct(StringComparer.OrdinalIgnoreCase).Count()}";
        var observation = new BenchmarkObservation(
            valid ? BenchmarkStatus.Pass : BenchmarkStatus.Fail,
            valid ? "Capability registry is populated and identifiers are unique." : "Capability registry is empty or contains invalid/duplicate identifiers.",
            evidence,
            "registered_capabilities",
            ids.Length,
            1,
            "count");
        return Task.FromResult(observation);
    }
}
