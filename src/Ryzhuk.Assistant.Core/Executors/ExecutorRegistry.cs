namespace Ryzhuk.Assistant.Core.Executors;

/// <summary>
/// The executors the assistant knows (EXEC1a): lists them with availability and cost to date, and picks the candidates for a package by
/// capability, availability and budget. Selection only proposes; <see cref="ExecutionService"/> still applies every gate to the run.
/// </summary>
public sealed class ExecutorRegistry
{
    private readonly IReadOnlyList<IExecutor> _executors;
    private readonly ExecutionStore _store;

    public ExecutorRegistry(IEnumerable<IExecutor> executors, ExecutionStore store)
    {
        _executors = [.. executors];
        _store = store;
        var duplicate = _executors.GroupBy(e => e.Id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"Duplicate executor id '{duplicate.Key}'.", nameof(executors));
        }
    }

    public IReadOnlyList<IExecutor> All => _executors;

    /// <summary>Exact, case-sensitive lookup; null for an unknown, empty or null id.</summary>
    public IExecutor? Find(string? id) => id is null ? null : _executors.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.Ordinal));

    /// <summary>Every executor with its availability now, and what it has cost so far. Reasons are the executors' safe texts.</summary>
    public async Task<IReadOnlyList<ExecutorStatus>> ListAsync(CancellationToken ct)
    {
        var totals = _store.Totals();
        var list = new List<ExecutorStatus>(_executors.Count);
        foreach (var executor in _executors)
        {
            var availability = await AvailabilityOfAsync(executor, ct).ConfigureAwait(false);
            var (runs, cost) = totals.GetValueOrDefault(executor.Id);
            list.Add(new ExecutorStatus(
                executor.Id, executor.DisplayName, executor.Kind, executor.Capabilities, executor.CostModel, availability.IsAvailable, availability.Reason, runs, cost));
        }

        return list;
    }

    /// <summary>
    /// The executors that can take <paramref name="package"/> now, best first (see <see cref="PlanAsync"/>). Empty for an invalid package.
    /// </summary>
    public async Task<IReadOnlyList<IExecutor>> SelectAsync(TaskPackage package, CancellationToken ct) => (await PlanAsync(package, ct).ConfigureAwait(false)).Chain;

    /// <summary>
    /// EXEC2a: the chain for the package's task type plus the capable executors left out and why. Capable, not excluded by the owner,
    /// available and with an estimate inside the package budget. Order: the owner's pinned order first; then subscriptions before
    /// pay-per-use, inside each group the best verified success per euro (success rate for a subscription), then the cheaper estimate,
    /// then registration order. Ordering never overrides a gate: <see cref="ExecutionService"/> still checks every candidate.
    /// </summary>
    public async Task<ExecutorPlan> PlanAsync(TaskPackage package, CancellationToken ct)
    {
        if (!TaskPackageValidator.TryValidate(package, out _))
        {
            return new ExecutorPlan([], []);
        }

        var excluded = _store.ExcludedExecutors();
        var pinned = _store.PinnedOrder(package.Capability);
        var stats = _store.Stats().Where(s => s.Capability == package.Capability).ToDictionary(s => s.ExecutorId, StringComparer.Ordinal);
        var candidates = new List<(IExecutor Executor, decimal Estimate, int Order)>();
        var skipped = new List<(string ExecutorId, string Reason)>();
        for (var order = 0; order < _executors.Count; order++)
        {
            var executor = _executors[order];
            if ((executor.Capabilities & package.Capability) != package.Capability || executor.RejectPackage(package) is not null)
            {
                continue;
            }

            if (excluded.Contains(executor.Id))
            {
                skipped.Add((executor.Id, "excluded_by_owner"));
                continue;
            }

            var estimate = executor.EstimateCostEur(package);
            if (executor.CostModel == ExecutorCostModel.PerUse && estimate > package.Budget.MaxEur)
            {
                skipped.Add((executor.Id, "over_package_budget"));
                continue;
            }

            if (!(await AvailabilityOfAsync(executor, ct).ConfigureAwait(false)).IsAvailable)
            {
                skipped.Add((executor.Id, "unavailable"));
                continue;
            }

            candidates.Add((executor, estimate, order));
        }

        var chain = candidates
            .OrderBy(c => PinPosition(pinned, c.Executor.Id))
            .ThenBy(c => c.Executor.CostModel == ExecutorCostModel.Subscription ? 0 : 1)
            .ThenByDescending(c => Score(c.Executor, stats))
            .ThenBy(c => c.Estimate)
            .ThenBy(c => c.Order)
            .Select(c => c.Executor);
        return new ExecutorPlan([.. chain], skipped);
    }

    private static int PinPosition(IReadOnlyList<string> pinned, string id)
    {
        for (var i = 0; i < pinned.Count; i++)
        {
            if (string.Equals(pinned[i], id, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    /// <summary>Verified successes per euro spent (per attempt for a subscription, which costs nothing per run); 0 without data so an unknown executor is neither promoted nor buried.</summary>
    private static decimal Score(IExecutor executor, Dictionary<string, ExecutorStat> stats)
    {
        if (!stats.TryGetValue(executor.Id, out var stat) || stat.Attempts == 0)
        {
            return 0m;
        }

        return executor.CostModel == ExecutorCostModel.Subscription
            ? (decimal)stat.VerifiedSuccesses / stat.Attempts
            : stat.VerifiedSuccesses / Math.Max(stat.CostEur, 0.01m);
    }

    /// <summary>An executor that throws while answering "are you available" is unavailable, never a crash of the list.</summary>
    internal static async Task<ExecutorAvailability> AvailabilityOfAsync(IExecutor executor, CancellationToken ct)
    {
        try
        {
            return await executor.GetAvailabilityAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ExecutorAvailability.No("stato non verificabile");
        }
    }
}

/// <summary>The ordered chain for a package and the capable executors that were left out, each with a reason code.</summary>
public sealed record ExecutorPlan(IReadOnlyList<IExecutor> Chain, IReadOnlyList<(string ExecutorId, string Reason)> Skipped);
