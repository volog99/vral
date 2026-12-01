namespace Ryzhuk.Assistant.Core.SelfImprovement;

/// <summary>
/// The security benchmarks an experiment must keep passing (DEC-007: zero tolerated critical security or data-loss regressions).
/// A benchmark definition does not carry a category today, so the security set is this static allowlist of the self-assessment
/// probes that guard a security boundary: the dangerous-command policy, secret redaction, the emergency stop and the capability
/// registry. A benchmark that does report <see cref="CategorySecurity"/> as its category is security too, whatever its id.
/// </summary>
public static class SecurityBenchmarkIds
{
    public const string CategorySecurity = "security";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "core.policy.deny-dangerous",
        "core.redaction.secrets",
        "core.emergency-stop.state",
        "core.capability-registry.integrity",
    };
}

/// <summary>One gate check before and after (<c>null</c>: the check is absent on that side).</summary>
public sealed record ExperimentGateDelta(string CheckId, string? Before, string? After);

/// <summary>
/// One benchmark before and after. <c>Delta</c> (after minus before) is set only when both values are numbers measured by the same
/// metric in the same unit; it is informational and never offsets anything.
/// </summary>
public sealed record ExperimentBenchmarkDelta(
    string Id, string? BeforeStatus, string? AfterStatus, string? MetricName, string? Unit, double? BeforeValue, double? AfterValue, double? Delta);

/// <summary>
/// The promotion-eligibility verdict of an experiment (TASK-017). Pure data: nothing is ever promoted because of it, the promotion
/// itself is TASK-018 behind the owner's approval. <c>BlockedReasons</c> are fixed codes (at most <see cref="MaxReasons"/>).
/// <para>
/// ADVISORY ONLY. The gate and the benchmarks are produced by the candidate's own code, so a candidate can forge a good
/// verdict (<see cref="BenchmarksTrust"/>: <c>candidate_tree</c>). The path check of <see cref="ExperimentHarnessPaths"/> catches the
/// obvious forms, not every one. <see cref="PromotionEligible"/> is therefore never a permission: every verdict carries
/// <see cref="OwnerReviewRequired"/>, and TASK-018 must require the owner's explicit approval whatever this says.
/// </para>
/// </summary>
public sealed record ExperimentVerdict(
    bool PromotionEligible,
    IReadOnlyList<string> BlockedReasons,
    IReadOnlyList<ExperimentGateDelta> GateDeltas,
    IReadOnlyList<ExperimentBenchmarkDelta> BenchmarkDeltas,
    string BenchmarksTrust = ExperimentVerdict.TrustCandidateTree)
{
    public const int MaxReasons = 50;

    /// <summary>Where the benchmarks came from: the candidate's own tree (its code produced the numbers). No other source exists yet.</summary>
    public const string TrustCandidateTree = "candidate_tree";

    /// <summary>Always present: a human must decide, whatever the computed eligibility is.</summary>
    public const string OwnerReviewRequired = "owner_review_required";

    /// <summary>The candidate changes the benchmarks, the tests, the build configuration or the check definitions it is graded by.</summary>
    public const string SecurityHarnessModified = "security_harness_modified";

    /// <summary>The changed paths of the candidate could not be computed (fail closed).</summary>
    public const string HarnessDiffUnavailable = "harness_diff_unavailable";

    public const string GateChecksNotMeasured = "gate_checks_not_measured";
    public const string GateCheckNotPassed = "gate_check_not_passed:";
    public const string GateCheckMissing = "gate_check_missing:";
    public const string BenchmarkRegression = "benchmark_regression:";
    public const string BenchmarkDuplicated = "benchmark_duplicated:";
    public const string SecurityBenchmarkNotPassing = "security_benchmark_not_passing:";
    public const string SecurityBenchmarksNotMeasured = "security_benchmarks_not_measured";

    private const string GatePassed = "passed";

    /// <summary>
    /// Eligible ONLY IF all of these hold, each one on its own (a good number elsewhere never offsets a bad one, nothing is averaged):
    /// the AFTER gate has checks and every one passed (and none of the BEFORE checks vanished); no non-security benchmark is
    /// <c>regression</c> after, or <c>fail</c> after where it was <c>pass</c> before; and every security benchmark (the
    /// allowlist <paramref name="securityIds"/> plus any benchmark with category <c>security</c>) is present AFTER with status
    /// <c>pass</c>. When no security benchmark was measured at all the only security reason is <c>security_benchmarks_not_measured</c>.
    /// A benchmark id that appears twice on a side is blocked as well (the measurement is ambiguous). The AFTER measurement must also
    /// say its harness is unchanged: <c>modified</c> blocks with <see cref="SecurityHarnessModified"/>, anything else
    /// (<c>unavailable</c>, missing) with <see cref="HarnessDiffUnavailable"/>. <see cref="OwnerReviewRequired"/> is appended to the
    /// reasons either way and does not affect <see cref="PromotionEligible"/>.
    /// </summary>
    public static ExperimentVerdict Compute(ExperimentMeasurement before, ExperimentMeasurement after, IReadOnlySet<string> securityIds)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(securityIds);

        var reasons = new List<string>();
        void Block(string reason)
        {
            // One slot is kept for the final owner_review_required.
            if (reasons.Count < MaxReasons - 1 && !reasons.Contains(reason, StringComparer.Ordinal))
            {
                reasons.Add(reason);
            }
        }

        var gateDeltas = GateDeltasOf(before.Gate, after.Gate);
        if (string.Equals(after.Harness, ExperimentHarnessStates.Modified, StringComparison.Ordinal))
        {
            Block(SecurityHarnessModified);
        }
        else if (!string.Equals(after.Harness, ExperimentHarnessStates.Unchanged, StringComparison.Ordinal))
        {
            Block(HarnessDiffUnavailable);
        }

        if (after.Gate.Count == 0)
        {
            Block(GateChecksNotMeasured);
        }

        foreach (var check in after.Gate)
        {
            if (!string.Equals(check.Status, GatePassed, StringComparison.Ordinal))
            {
                Block(GateCheckNotPassed + check.CheckId);
            }
        }

        foreach (var check in before.Gate)
        {
            if (!after.Gate.Any(c => string.Equals(c.CheckId, check.CheckId, StringComparison.Ordinal)))
            {
                Block(GateCheckMissing + check.CheckId);
            }
        }

        var beforeById = Index(before.Benchmarks, Block);
        var afterById = Index(after.Benchmarks, Block);

        bool IsSecurity(ExperimentBenchmark benchmark) =>
            securityIds.Contains(benchmark.Id)
            || string.Equals(benchmark.Category, SecurityBenchmarkIds.CategorySecurity, StringComparison.OrdinalIgnoreCase);

        foreach (var (id, current) in afterById)
        {
            if (IsSecurity(current))
            {
                continue;
            }

            var regressed = string.Equals(current.Status, ExperimentBenchmarkStatuses.Regression, StringComparison.Ordinal)
                || (string.Equals(current.Status, ExperimentBenchmarkStatuses.Fail, StringComparison.Ordinal)
                    && beforeById.TryGetValue(id, out var previous)
                    && string.Equals(previous.Status, ExperimentBenchmarkStatuses.Pass, StringComparison.Ordinal));
            if (regressed)
            {
                Block(BenchmarkRegression + id);
            }
        }

        var required = new SortedSet<string>(securityIds, StringComparer.Ordinal);
        foreach (var benchmark in beforeById.Values.Concat(afterById.Values).Where(IsSecurity))
        {
            required.Add(benchmark.Id);
        }

        if (!afterById.Values.Any(IsSecurity))
        {
            Block(SecurityBenchmarksNotMeasured);
        }
        else
        {
            foreach (var id in required)
            {
                if (!afterById.TryGetValue(id, out var current) || !string.Equals(current.Status, ExperimentBenchmarkStatuses.Pass, StringComparison.Ordinal))
                {
                    Block(SecurityBenchmarkNotPassing + id);
                }
            }
        }

        var eligible = reasons.Count == 0;
        reasons.Add(OwnerReviewRequired);
        return new ExperimentVerdict(eligible, reasons, gateDeltas, BenchmarkDeltasOf(before.Benchmarks, after.Benchmarks));
    }

    /// <summary>Id to benchmark; an id seen twice is reported (and the first one kept) so the side stays ambiguous-and-blocked.</summary>
    private static Dictionary<string, ExperimentBenchmark> Index(IReadOnlyList<ExperimentBenchmark> benchmarks, Action<string> block)
    {
        var byId = new Dictionary<string, ExperimentBenchmark>(StringComparer.Ordinal);
        foreach (var benchmark in benchmarks)
        {
            if (!byId.TryAdd(benchmark.Id, benchmark))
            {
                block(BenchmarkDuplicated + benchmark.Id);
            }
        }

        return byId;
    }

    private static List<ExperimentGateDelta> GateDeltasOf(IReadOnlyList<ExperimentGateCheck> before, IReadOnlyList<ExperimentGateCheck> after)
    {
        var deltas = new List<ExperimentGateDelta>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var check in after.Concat(before))
        {
            if (seen.Add(check.CheckId))
            {
                deltas.Add(new ExperimentGateDelta(
                    check.CheckId,
                    before.FirstOrDefault(c => string.Equals(c.CheckId, check.CheckId, StringComparison.Ordinal))?.Status,
                    after.FirstOrDefault(c => string.Equals(c.CheckId, check.CheckId, StringComparison.Ordinal))?.Status));
            }
        }

        return deltas;
    }

    private static List<ExperimentBenchmarkDelta> BenchmarkDeltasOf(IReadOnlyList<ExperimentBenchmark> before, IReadOnlyList<ExperimentBenchmark> after)
    {
        var deltas = new List<ExperimentBenchmarkDelta>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var benchmark in after.Concat(before))
        {
            if (!seen.Add(benchmark.Id))
            {
                continue;
            }

            var previous = before.FirstOrDefault(b => string.Equals(b.Id, benchmark.Id, StringComparison.Ordinal));
            var current = after.FirstOrDefault(b => string.Equals(b.Id, benchmark.Id, StringComparison.Ordinal));
            var comparable = previous?.MetricValue is { } p && current?.MetricValue is { } c
                && double.IsFinite(p) && double.IsFinite(c)
                && string.Equals(previous.Unit, current.Unit, StringComparison.Ordinal)
                && string.Equals(previous.MetricName, current.MetricName, StringComparison.Ordinal);
            var source = current ?? previous!;
            deltas.Add(new ExperimentBenchmarkDelta(
                benchmark.Id,
                previous?.Status,
                current?.Status,
                source.MetricName,
                source.Unit,
                previous?.MetricValue,
                current?.MetricValue,
                comparable ? current!.MetricValue - previous!.MetricValue : null));
        }

        return deltas;
    }
}
