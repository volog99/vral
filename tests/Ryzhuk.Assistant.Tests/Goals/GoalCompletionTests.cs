using Ryzhuk.Assistant.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Goals;

/// <summary>QA1c: a mission-linked activity closes only when its mission is Completed (the shared CompletionVerifier); a manual activity is unchanged.</summary>
public sealed class GoalCompletionTests : IDisposable
{
    private const string Refused = "Missione non conclusa: attività non chiudibile.";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-goalc-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly GoalService _goals;
    private readonly MissionStore _missions;

    public GoalCompletionTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _goals = new GoalService(new GoalStore(_paths), _audit, TimeProvider.System);
        _missions = new MissionStore(_paths);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private Activity Linked(string missionId = "msn-1")
    {
        var goal = _goals.CreateGoal(new NewGoal("Obiettivo", Target: 1));
        return _goals.AddActivity(new NewActivity(goal.Id, "Passo", MissionId: missionId));
    }

    private void SaveMission(string id, MissionStatus status) => _missions.Save(new MissionRecord
    {
        Id = id,
        Goal = "g",
        WorkingFolder = _root,
        Branch = "b",
        BudgetCapEur = 1m,
        AcceptanceCriteria = [],
        Status = status,
        TranscriptJson = "[]",
        CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
        UpdatedAt = DateTimeOffset.UtcNow.ToString("O"),
    });

    [Fact]
    public void Linked_activity_without_a_lookup_cannot_be_closed()
    {
        var activity = Linked();

        var ex = Assert.Throws<GoalValidationException>(() => _goals.UpdateActivity(activity.Id, new ActivityUpdate(Status: ActivityStatuses.Done)));

        Assert.Equal(Refused, ex.Message);
        Assert.Equal(ActivityStatuses.Todo, _goals.ListActivities(activity.GoalId).Single().Status);
        var deny = Assert.Single(_audit.ReadAll(), r => r.Action == "goal.activity.update" && r.Outcome == "deny");
        Assert.Equal("no_evidence", deny.Reason);
    }

    [Fact]
    public void Linked_activity_with_a_running_mission_cannot_be_closed_but_a_completed_one_can()
    {
        var activity = Linked("msn-9");
        _goals.MissionEvidence = DependencyInjection.MissionEvidenceFrom(_missions);
        SaveMission("msn-9", MissionStatus.Running);

        Assert.Equal(Refused, Assert.Throws<GoalValidationException>(() => _goals.UpdateActivity(activity.Id, new ActivityUpdate(Status: ActivityStatuses.Done))).Message);
        Assert.Contains(_audit.ReadAll(), r => r.Action == "goal.activity.update" && r.Outcome == "deny" && r.Reason == "check_failed");

        SaveMission("msn-9", MissionStatus.Completed);
        var done = _goals.UpdateActivity(activity.Id, new ActivityUpdate(Status: ActivityStatuses.Done));

        Assert.Equal(ActivityStatuses.Done, done.Status);
    }

    [Fact]
    public void Linked_activity_with_an_unknown_mission_or_a_throwing_lookup_stays_open()
    {
        var unknown = Linked("msn-missing");
        _goals.MissionEvidence = DependencyInjection.MissionEvidenceFrom(_missions);

        Assert.Throws<GoalValidationException>(() => _goals.UpdateActivity(unknown.Id, new ActivityUpdate(Status: ActivityStatuses.Done)));

        _goals.MissionEvidence = _ => throw new InvalidOperationException("store down");
        Assert.Throws<GoalValidationException>(() => _goals.UpdateActivity(unknown.Id, new ActivityUpdate(Status: ActivityStatuses.Done)));
        Assert.Equal(ActivityStatuses.Todo, _goals.ListActivities(unknown.GoalId).Single().Status);
    }

    [Fact]
    public void Activity_without_a_mission_closes_as_before()
    {
        var goal = _goals.CreateGoal(new NewGoal("Obiettivo", Target: 1));
        var manual = _goals.AddActivity(new NewActivity(goal.Id, "Manuale"));

        var done = _goals.UpdateActivity(manual.Id, new ActivityUpdate(Status: ActivityStatuses.Done));

        Assert.Equal(ActivityStatuses.Done, done.Status);
    }

    [Fact]
    public void Linking_a_mission_to_an_already_done_manual_activity_is_refused_without_evidence()
    {
        var goal = _goals.CreateGoal(new NewGoal("Obiettivo", Target: 1));
        var manual = _goals.AddActivity(new NewActivity(goal.Id, "Manuale"));
        _goals.UpdateActivity(manual.Id, new ActivityUpdate(Status: ActivityStatuses.Done));

        Assert.Throws<GoalValidationException>(() => _goals.UpdateActivity(manual.Id, new ActivityUpdate(MissionId: "msn-late")));
    }

    [Fact]
    public void Other_edits_of_a_linked_activity_do_not_need_evidence()
    {
        var activity = Linked();

        var renamed = _goals.UpdateActivity(activity.Id, new ActivityUpdate(Title: "Nuovo titolo", Status: ActivityStatuses.Doing));

        Assert.Equal(ActivityStatuses.Doing, renamed.Status);
    }

    [Fact]
    public void A_failing_audit_does_not_turn_the_refusal_into_a_close()
    {
        var audit = new ThrowingAudit(_paths);
        var goals = new GoalService(new GoalStore(_paths), audit, TimeProvider.System);
        var goal = goals.CreateGoal(new NewGoal("Obiettivo", Target: 1));
        var activity = goals.AddActivity(new NewActivity(goal.Id, "Passo", MissionId: "msn-1"));
        audit.Armed = true;

        Assert.Throws<GoalValidationException>(() => goals.UpdateActivity(activity.Id, new ActivityUpdate(Status: ActivityStatuses.Done)));
        Assert.Equal(ActivityStatuses.Todo, goals.ListActivities(goal.Id).Single().Status);
    }

    [Fact]
    public void Defaults_use_production_kind_set()
    {
        var evidence = DependencyInjection.MissionEvidenceFrom(_missions)("msn-none");
        SaveMission("msn-prod", MissionStatus.Completed);
        var completed = DependencyInjection.MissionEvidenceFrom(_missions)("msn-prod");

        Assert.Null(evidence);
        Assert.Equal(new CompletionEvidence(CompletionVerifier.MissionCompleted, true, "msn-prod"), completed);
        Assert.True(CompletionVerifier.ProductionKinds.Contains(completed!.Kind));
    }

    [Fact]
    public void Production_container_wires_the_mission_lookup()
    {
        using var provider = new ServiceCollection().AddRyzhukAssistantCore(_root).BuildServiceProvider();
        var service = provider.GetRequiredService<GoalService>();
        var goal = service.CreateGoal(new NewGoal("Obiettivo", Target: 1));
        var activity = service.AddActivity(new NewActivity(goal.Id, "Passo", MissionId: "msn-prod2"));

        Assert.NotNull(service.MissionEvidence);
        Assert.Throws<GoalValidationException>(() => service.UpdateActivity(activity.Id, new ActivityUpdate(Status: ActivityStatuses.Done)));

        provider.GetRequiredService<MissionStore>().Save(new MissionRecord
        {
            Id = "msn-prod2",
            Goal = "g",
            WorkingFolder = _root,
            Branch = "b",
            BudgetCapEur = 1m,
            AcceptanceCriteria = [],
            Status = MissionStatus.Completed,
            TranscriptJson = "[]",
            CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
            UpdatedAt = DateTimeOffset.UtcNow.ToString("O"),
        });

        Assert.Equal(ActivityStatuses.Done, service.UpdateActivity(activity.Id, new ActivityUpdate(Status: ActivityStatuses.Done)).Status);
    }

    private sealed class ThrowingAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public bool Armed { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            Armed ? throw new IOException("audit sink down") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }
}
