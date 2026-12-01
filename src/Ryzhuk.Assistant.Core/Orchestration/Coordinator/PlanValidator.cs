namespace Ryzhuk.Assistant.Core.Orchestration.Coordinator;

/// <summary>Result of a plan check. Codes: empty, duplicate, invalid_kind, invalid_risk, orphan_dependency, cycle.</summary>
public sealed record PlanCheck(bool Ok, string? Code);

/// <summary>Pure structural check of a proposed plan; the order of the checks is part of the contract.</summary>
public static class PlanValidator
{
    public static PlanCheck Validate(IReadOnlyList<CoordinatorNodeInput> nodes)
    {
        if (nodes is null || nodes.Count == 0)
        {
            return new PlanCheck(false, "empty");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            // A missing or blank activity id cannot be addressed by a dependency: same refusal as a repeated one.
            if (node is null || string.IsNullOrEmpty(node.ActivityId) || !ids.Add(node.ActivityId))
            {
                return new PlanCheck(false, "duplicate");
            }
        }

        foreach (var node in nodes)
        {
            if (!NodeKinds.All.Contains(node.Kind, StringComparer.Ordinal))
            {
                return new PlanCheck(false, "invalid_kind");
            }
        }

        foreach (var node in nodes)
        {
            if (!NodeRisks.All.Contains(node.Risk, StringComparer.Ordinal))
            {
                return new PlanCheck(false, "invalid_risk");
            }
        }

        foreach (var node in nodes)
        {
            foreach (var dependency in node.DependsOnActivityIds ?? [])
            {
                if (dependency is null || !ids.Contains(dependency))
                {
                    return new PlanCheck(false, "orphan_dependency");
                }
            }
        }

        // Kahn's algorithm: whatever cannot be peeled off is on a cycle (a self-dependency is a one-node cycle).
        var pending = new Dictionary<string, int>(StringComparer.Ordinal);
        var dependants = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            var distinct = (node.DependsOnActivityIds ?? []).Distinct(StringComparer.Ordinal).ToList();
            pending[node.ActivityId] = distinct.Count;
            foreach (var dependency in distinct)
            {
                if (!dependants.TryGetValue(dependency, out var list))
                {
                    dependants[dependency] = list = [];
                }

                list.Add(node.ActivityId);
            }
        }

        var ready = new Queue<string>(pending.Where(p => p.Value == 0).Select(p => p.Key));
        var peeled = 0;
        while (ready.Count > 0)
        {
            var id = ready.Dequeue();
            peeled++;
            if (!dependants.TryGetValue(id, out var next))
            {
                continue;
            }

            foreach (var dependant in next)
            {
                if (--pending[dependant] == 0)
                {
                    ready.Enqueue(dependant);
                }
            }
        }

        return peeled == nodes.Count ? new PlanCheck(true, null) : new PlanCheck(false, "cycle");
    }
}
