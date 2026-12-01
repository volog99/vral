using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Evals;

namespace Ryzhuk.Assistant.Core.Goals;

/// <summary>
/// Goals and plans (TASK-041a): goals with a metric, a target and criteria, sub-goals (at most <see cref="MaxDepth"/> levels) and the
/// activities that lead to them, with dependencies inside one goal. The progress percentage is always computed: a leaf goal is
/// <c>current / target</c> clamped to 0..100, a goal with sub-goals is the mean of its non-cancelled children (its own current value is
/// ignored; if every child is cancelled it counts as a leaf again), and a done goal is 100. It records and computes only: it starts
/// no mission and calls no model. Every change goes to the audit ledger with ids and titles only, never criteria or next-action text.
/// Authorisation (owner-only access) is the job of the API layer that exposes this service (TASK-041b).
/// </summary>
public sealed class GoalService
{
    public const int MaxDepth = 3;
    public const int MaxTitleLength = 200;
    public const int MaxTextLength = 60;
    public const int MaxCriteria = 20;
    public const int MaxCriterionLength = 200;
    public const int MaxNextActionLength = 300;
    public const int MaxMissionIdLength = 100;
    public const int MaxDependencies = 20;
    public const int MaxGoals = 500;
    public const int MaxActivitiesPerGoal = 200;

    private const string Actor = "assistant";

    private readonly GoalStore _store;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();

    public GoalService(GoalStore store, AuditLedger audit, TimeProvider time)
    {
        _store = store;
        _audit = audit;
        _time = time;
    }

    /// <summary>
    /// QA1c: mission id to the evidence that mission is concluded (<see cref="CompletionVerifier"/>). An activity linked to a mission
    /// closes only with passing evidence; with no lookup configured (the default) a linked activity cannot be closed. Activities without
    /// a mission are closed by the owner as before.
    /// </summary>
    public Func<string, CompletionEvidence?>? MissionEvidence { get; set; }

    public Goal CreateGoal(NewGoal request)
    {
        Goal goal;
        lock (_gate)
        {
            var goals = _store.ListGoals();
            if (goals.Count >= MaxGoals)
            {
                throw new GoalValidationException($"Troppi obiettivi: al massimo {MaxGoals}.");
            }

            if (request.ParentId is { } parentId)
            {
                var byId = goals.ToDictionary(g => g.Id, StringComparer.Ordinal);
                if (!byId.ContainsKey(parentId))
                {
                    throw new GoalValidationException("Obiettivo padre sconosciuto.");
                }

                if (Depth(parentId, byId) + 1 > MaxDepth)
                {
                    throw new GoalValidationException($"Troppi livelli: i sotto-obiettivi arrivano al massimo a {MaxDepth} livelli.");
                }
            }

            var now = _time.GetUtcNow();
            goal = new Goal(
                GoalStore.NewGoalId(),
                request.ParentId,
                CleanText(request.Title, "Titolo", MaxTitleLength, required: true)!,
                CleanText(request.Metric, "Metrica", MaxTextLength, required: false) ?? "",
                CleanText(request.Unit, "Unità", MaxTextLength, required: false) ?? "",
                RequireTarget(request.Target),
                RequireCurrent(request.Current),
                CleanCriteria(request.Criteria),
                RequireStatus(request.Status, GoalStatuses.All, "obiettivo"),
                request.Deadline,
                now,
                now);
            _store.InsertGoal(goal);
        }

        WriteAudit("goal.create", $"id={goal.Id} title={goal.Title}" + (goal.ParentId is null ? "" : $" parent={goal.ParentId}"));
        return goal;
    }

    public Goal UpdateGoal(string id, GoalUpdate update)
    {
        Goal updated;
        var changed = new List<string>();
        lock (_gate)
        {
            var old = _store.GetGoal(id) ?? throw new GoalNotFoundException("Obiettivo non trovato.");
            updated = old with
            {
                Title = update.Title is null ? old.Title : CleanText(update.Title, "Titolo", MaxTitleLength, required: true)!,
                Metric = update.Metric is null ? old.Metric : CleanText(update.Metric, "Metrica", MaxTextLength, required: false) ?? "",
                Unit = update.Unit is null ? old.Unit : CleanText(update.Unit, "Unità", MaxTextLength, required: false) ?? "",
                Target = update.Target is { } target ? RequireTarget(target) : old.Target,
                Current = update.Current is { } current ? RequireCurrent(current) : old.Current,
                Criteria = update.Criteria is null ? old.Criteria : CleanCriteria(update.Criteria),
                Status = update.Status is null ? old.Status : RequireStatus(update.Status, GoalStatuses.All, "obiettivo"),
                Deadline = update.ClearDeadline ? null : update.Deadline ?? old.Deadline,
                UpdatedAt = _time.GetUtcNow(),
            };

            Track(changed, "title", old.Title, updated.Title);
            Track(changed, "metric", old.Metric, updated.Metric);
            Track(changed, "unit", old.Unit, updated.Unit);
            Track(changed, "target", old.Target, updated.Target);
            Track(changed, "current", old.Current, updated.Current);
            Track(changed, "criteria", string.Join('\n', old.Criteria), string.Join('\n', updated.Criteria));
            Track(changed, "status", old.Status, updated.Status);
            Track(changed, "deadline", old.Deadline, updated.Deadline);
            _store.ReplaceGoal(updated);

            if (old.Status != updated.Status)
            {
                changed[changed.IndexOf("status")] = $"status={old.Status}->{updated.Status}";
            }
        }

        WriteAudit("goal.update", $"id={updated.Id} title={updated.Title} changed={(changed.Count == 0 ? "none" : string.Join(',', changed))}");
        return updated;
    }

    public GoalView? GetGoal(string id)
    {
        var goals = _store.ListGoals();
        var views = BuildViews(goals);
        return views.FirstOrDefault(v => v.Goal.Id == id);
    }

    /// <summary>
    /// The goals in creation order. <paramref name="parentId"/> null means every goal regardless of level; otherwise only the direct
    /// sub-goals of that goal. <paramref name="status"/> null means any status; an unknown status is refused.
    /// </summary>
    public IReadOnlyList<GoalView> ListGoals(string? parentId = null, string? status = null)
    {
        if (status is not null)
        {
            RequireStatus(status, GoalStatuses.All, "obiettivo");
        }

        return BuildViews(_store.ListGoals())
            .Where(v => (parentId is null || v.Goal.ParentId == parentId) && (status is null || v.Goal.Status == status))
            .ToList();
    }

    /// <summary>Deletes a goal with all its sub-goals and activities in one transaction; false when it does not exist.</summary>
    public bool DeleteGoal(string id)
    {
        Goal goal;
        int goalCount, activityCount;
        lock (_gate)
        {
            var goals = _store.ListGoals();
            var found = goals.FirstOrDefault(g => g.Id == id);
            if (found is null)
            {
                return false;
            }

            goal = found;

            var doomed = new HashSet<string>(StringComparer.Ordinal) { id };
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var candidate in goals)
                {
                    if (candidate.ParentId is { } parent && doomed.Contains(parent) && doomed.Add(candidate.Id))
                    {
                        grew = true;
                    }
                }
            }

            goalCount = doomed.Count;
            activityCount = _store.ListActivities().Count(a => doomed.Contains(a.GoalId));
            _store.DeleteTree(doomed);
        }

        WriteAudit("goal.delete", $"id={goal.Id} title={goal.Title} goals={goalCount} activities={activityCount}");
        return true;
    }

    public Activity AddActivity(NewActivity request)
    {
        Activity activity;
        lock (_gate)
        {
            var goal = _store.GetGoal(request.GoalId) ?? throw new GoalValidationException("Obiettivo sconosciuto.");
            var siblings = _store.ListActivities(goal.Id);
            if (siblings.Count >= MaxActivitiesPerGoal)
            {
                throw new GoalValidationException($"Troppe attività per obiettivo: al massimo {MaxActivitiesPerGoal}.");
            }

            var now = _time.GetUtcNow();
            activity = new Activity(
                GoalStore.NewActivityId(),
                goal.Id,
                CleanText(request.Title, "Titolo", MaxTitleLength, required: true)!,
                ActivityStatuses.Todo,
                RequireDependencies(request.DependsOn, null, siblings.ToDictionary(a => a.Id, StringComparer.Ordinal)),
                request.Deadline,
                CleanText(request.NextAction, "Prossima azione", MaxNextActionLength, required: false) ?? "",
                CleanText(request.MissionId, "Missione", MaxMissionIdLength, required: false),
                now,
                now);
            _store.InsertActivity(activity);
        }

        WriteAudit("goal.activity.add", $"id={activity.Id} goal={activity.GoalId} title={activity.Title}");
        return activity;
    }

    public Activity UpdateActivity(string id, ActivityUpdate update)
    {
        Activity updated;
        var changed = new List<string>();
        lock (_gate)
        {
            var old = _store.GetActivity(id) ?? throw new GoalNotFoundException("Attività non trovata.");
            var siblings = _store.ListActivities(old.GoalId).ToDictionary(a => a.Id, StringComparer.Ordinal);
            updated = old with
            {
                Title = update.Title is null ? old.Title : CleanText(update.Title, "Titolo", MaxTitleLength, required: true)!,
                Status = update.Status is null ? old.Status : RequireStatus(update.Status, ActivityStatuses.All, "attività"),
                DependsOn = update.DependsOn is null ? old.DependsOn : RequireDependencies(update.DependsOn, old.Id, siblings),
                Deadline = update.ClearDeadline ? null : update.Deadline ?? old.Deadline,
                NextAction = update.NextAction is null ? old.NextAction : CleanText(update.NextAction, "Prossima azione", MaxNextActionLength, required: false) ?? "",
                MissionId = update.MissionId is null ? old.MissionId : CleanText(update.MissionId, "Missione", MaxMissionIdLength, required: false),
                UpdatedAt = _time.GetUtcNow(),
            };

            // Starting or finishing needs every dependency done. Checked only when the patch touches status or dependencies, so a
            // rename never fails because a dependency was reopened after this activity had finished.
            if ((update.Status is not null || update.DependsOn is not null)
                && updated.Status is ActivityStatuses.Doing or ActivityStatuses.Done
                && updated.DependsOn.Any(dep => !siblings.TryGetValue(dep, out var d) || d.Status != ActivityStatuses.Done))
            {
                _audit.Write(
                    actor: Actor,
                    action: "goal.activity.update",
                    outcome: "deny",
                    reason: "dependencies open",
                    detail: $"id={old.Id} goal={old.GoalId} title={old.Title} status={updated.Status}");
                throw new GoalValidationException("Non puoi avviare o chiudere l'attività finché le sue dipendenze non sono concluse.");
            }

            // Closing (or linking a mission to a closed) activity needs the mission to be concluded; reason codes only in the audit.
            if (updated.Status == ActivityStatuses.Done
                && !string.IsNullOrEmpty(updated.MissionId)
                && (update.Status is not null || update.MissionId is not null)
                && MissionVerdict(updated.MissionId) is { Allowed: false } refusal)
            {
                AuditActivityDenied(old, refusal.Reason);
                throw new GoalValidationException("Missione non conclusa: attività non chiudibile.");
            }

            Track(changed, "title", old.Title, updated.Title);
            Track(changed, "status", old.Status, updated.Status);
            Track(changed, "depends_on", string.Join(',', old.DependsOn), string.Join(',', updated.DependsOn));
            Track(changed, "deadline", old.Deadline, updated.Deadline);
            Track(changed, "next_action", old.NextAction, updated.NextAction);
            Track(changed, "mission", old.MissionId, updated.MissionId);
            _store.ReplaceActivity(updated);

            if (old.Status != updated.Status)
            {
                changed[changed.IndexOf("status")] = $"status={old.Status}->{updated.Status}";
            }
        }

        WriteAudit("goal.activity.update", $"id={updated.Id} goal={updated.GoalId} title={updated.Title} changed={(changed.Count == 0 ? "none" : string.Join(',', changed))}");
        return updated;
    }

    private CompletionDecision MissionVerdict(string missionId)
    {
        try
        {
            var evidence = MissionEvidence?.Invoke(missionId);
            return CompletionVerifier.Verify(evidence is null ? null : [evidence], CompletionVerifier.ProductionKinds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An unreadable mission store is "not concluded", never "concluded".
            return new CompletionDecision(false, "no_evidence");
        }
    }

    private void AuditActivityDenied(Activity activity, string reason)
    {
        try
        {
            _audit.Write(actor: Actor, action: "goal.activity.update", outcome: "deny", reason: reason, detail: $"id={activity.Id} goal={activity.GoalId} title={activity.Title} status=done");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The refusal stands even when the ledger cannot be written.
        }
    }

    public IReadOnlyList<Activity> ListActivities(string goalId) => _store.ListActivities(goalId);

    /// <summary>
    /// The activities that can be worked on now: neither done nor blocked, every dependency done, and the goal and every ancestor goal
    /// <c>active</c> (a paused, cancelled or done goal, or a sub-goal under one, contributes nothing). Deadline first (none last),
    /// then creation order.
    /// </summary>
    public IReadOnlyList<Activity> NextActions()
    {
        var all = _store.ListActivities();
        var byId = all.ToDictionary(a => a.Id, StringComparer.Ordinal);
        var goals = _store.ListGoals().ToDictionary(g => g.Id, StringComparer.Ordinal);
        return all
            .Where(a => a.Status is not (ActivityStatuses.Done or ActivityStatuses.Blocked)
                && GoalAndAncestorsActive(a.GoalId, goals)
                && a.DependsOn.All(dep => byId.TryGetValue(dep, out var d) && d.Status == ActivityStatuses.Done))
            .OrderBy(a => a.Deadline is null ? 1 : 0)
            .ThenBy(a => a.Deadline)
            .ThenBy(a => a.CreatedAt)
            .ToList();
    }

    private static bool GoalAndAncestorsActive(string goalId, Dictionary<string, Goal> goals)
    {
        // Bounded walk up to the root: a corrupt parent loop can never spin; a missing goal counts as not active.
        var current = goalId;
        for (var steps = 0; current is not null && steps <= MaxDepth; steps++)
        {
            if (!goals.TryGetValue(current, out var goal) || goal.Status != GoalStatuses.Active)
            {
                return false;
            }

            current = goal.ParentId;
        }

        return current is null;
    }

    private static List<GoalView> BuildViews(IReadOnlyList<Goal> goals)
    {
        var children = goals.Where(g => g.ParentId is not null).ToLookup(g => g.ParentId!, StringComparer.Ordinal);
        var memo = new Dictionary<string, double>(StringComparer.Ordinal);
        return goals.Select(g => new GoalView(g, Progress(g, children, memo), children[g.Id].Select(c => c.Id).ToList())).ToList();
    }

    private static double Progress(Goal goal, ILookup<string, Goal> children, Dictionary<string, double> memo)
    {
        if (memo.TryGetValue(goal.Id, out var known))
        {
            return known;
        }

        double value;
        var live = children[goal.Id].Where(c => c.Status != GoalStatuses.Cancelled).ToList();
        if (goal.Status == GoalStatuses.Done)
        {
            value = 100;
        }
        else if (live.Count > 0)
        {
            value = live.Average(c => Progress(c, children, memo));
        }
        else
        {
            value = Math.Clamp(goal.Current / goal.Target * 100, 0, 100);
        }

        memo[goal.Id] = value;
        return value;
    }

    private static int Depth(string goalId, Dictionary<string, Goal> byId)
    {
        // Bounded walk up to the root: a corrupt parent loop can never spin.
        var depth = 0;
        var current = goalId;
        while (current is not null && depth <= MaxDepth && byId.TryGetValue(current, out var goal))
        {
            depth++;
            current = goal.ParentId;
        }

        return depth;
    }

    /// <summary>Distinct dependencies that exist in the same goal, are not the activity itself and do not close a cycle.</summary>
    private static List<string> RequireDependencies(IReadOnlyList<string>? requested, string? selfId, Dictionary<string, Activity> sameGoal)
    {
        var dependencies = new List<string>();
        foreach (var dep in requested ?? [])
        {
            if (dep == selfId)
            {
                throw new GoalValidationException("Un'attività non può dipendere da se stessa.");
            }

            if (!sameGoal.ContainsKey(dep))
            {
                throw new GoalValidationException("Dipendenza sconosciuta o di un altro obiettivo.");
            }

            if (!dependencies.Contains(dep))
            {
                dependencies.Add(dep);
            }
        }

        if (dependencies.Count > MaxDependencies)
        {
            throw new GoalValidationException($"Troppe dipendenze: al massimo {MaxDependencies}.");
        }

        if (selfId is not null)
        {
            // Walk the stored graph from the new dependencies: reaching this activity again would close a cycle.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<string>(dependencies);
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (node == selfId)
                {
                    throw new GoalValidationException("Dipendenza circolare.");
                }

                if (seen.Add(node))
                {
                    foreach (var next in sameGoal[node].DependsOn)
                    {
                        pending.Push(next);
                    }
                }
            }
        }

        return dependencies;
    }

    private static double RequireTarget(double target) =>
        double.IsFinite(target) && target > 0 ? target : throw new GoalValidationException("Target: deve essere un numero maggiore di zero.");

    private static double RequireCurrent(double current) =>
        double.IsFinite(current) && current >= 0 ? current : throw new GoalValidationException("Valore attuale: deve essere un numero non negativo.");

    private static string RequireStatus(string? status, IReadOnlyList<string> allowed, string what) =>
        status is not null && allowed.Contains(status)
            ? status
            : throw new GoalValidationException($"Stato dell'{what} sconosciuto: usa {string.Join(", ", allowed)}.");

    private static List<string> CleanCriteria(IReadOnlyList<string>? criteria)
    {
        if (criteria is null)
        {
            return [];
        }

        if (criteria.Count > MaxCriteria)
        {
            throw new GoalValidationException($"Troppi criteri: al massimo {MaxCriteria}.");
        }

        return criteria.Select(c => CleanText(c, "Criterio", MaxCriterionLength, required: true)!).ToList();
    }

    private static string? CleanText(string? value, string field, int maxLength, bool required)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return required ? throw new GoalValidationException($"{field}: valore obbligatorio.") : null;
        }

        if (text.Length > maxLength || text.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator))
        {
            throw new GoalValidationException($"{field}: al massimo {maxLength} caratteri, senza caratteri di controllo.");
        }

        return text;
    }

    private static void Track<T>(List<string> changed, string field, T before, T after)
    {
        if (!EqualityComparer<T>.Default.Equals(before, after))
        {
            changed.Add(field);
        }
    }

    private void WriteAudit(string action, string detail) =>
        _audit.Write(actor: Actor, action: action, outcome: "ok", detail: detail);
}
