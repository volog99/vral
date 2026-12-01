using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>TASK046C: the owner chat proposes a delegation of a goal activity; it runs only on the explicit confirm, never from a non-owner origin.</summary>
public sealed class ChatDelegationTests : IDisposable
{
    private readonly ExecutorRig _exec = new();
    private readonly GoalService _goals;
    private readonly ChatRig _chat;

    public ChatDelegationTests()
    {
        _exec.Credentials.Set("anthropic.token", ExecutorRig.Key);
        _exec.AllowSpend();
        _goals = new GoalService(new GoalStore(_exec.Paths), _exec.Audit, _exec.Time);
        var orchestrator = new Orchestrator(_goals, _exec.Service, new CapabilityEmergencyStop(), _exec.Audit);
        _chat = new ChatRig(orchestrator: orchestrator);
    }

    public void Dispose()
    {
        _chat.Dispose();
        _exec.Dispose();
    }

    private (Goal Goal, Activity Activity) NewActivity()
    {
        var goal = _goals.CreateGoal(new NewGoal("Ottenere il primo cliente", 100, 10, "clienti", "pezzi", ["contratto firmato"]));
        return (goal, _goals.AddActivity(new NewActivity(goal.Id, "Ricerca fonti sul mercato", NextAction: "Elenca tre fonti")));
    }

    private string StatusOf(Activity activity) => _goals.ListActivities(activity.GoalId).Single(a => a.Id == activity.Id).Status;

    private int RunCount(string goalId) => _exec.AgentMessages.Query(new AgentMessageFilter(ProjectId: goalId, Limit: 200)).Count;

    [Fact]
    public async Task OwnerOrder_CreatesProposal_AndRunsNothingUntilConfirm()
    {
        var (goal, activity) = NewActivity();

        var proposed = await _chat.SendAsync($"delega {goal.Id} {activity.Id}");

        Assert.Equal(ChatOutcome.Ok, proposed.Outcome);
        var proposalId = proposed.Response!.ProposalId!;
        Assert.Equal(ProposalStatus.AwaitingOwnerConfirmation, _chat.Store.GetProposal(proposalId)!.Status);
        Assert.Equal(ActivityStatuses.Todo, StatusOf(activity));
        Assert.Equal(0, RunCount(goal.Id));
        Assert.Empty(_exec.AuditOf("orchestrator.delegate"));

        var confirmed = await _chat.Service.ConfirmProposalAsync(proposalId, ChatRig.Owner, "corr-test", CancellationToken.None);

        Assert.Equal(ChatOutcome.Ok, confirmed.Outcome);
        Assert.Equal(ActivityStatuses.Doing, StatusOf(activity));
        Assert.Single(_exec.AuditOf("orchestrator.delegate"));
        Assert.Equal(ProposalStatus.Confirmed, _chat.Store.GetProposal(proposalId)!.Status);
    }

    [Fact]
    public async Task NonOwnerOrder_IsRefusedAndAudited_NoProposal()
    {
        var (goal, activity) = NewActivity();

        var result = await _chat.SendAsync($"delega {goal.Id} {activity.Id}", origin: ChatRig.Untrusted);

        Assert.Equal(ChatOutcome.Denied, result.Outcome);
        Assert.Null(result.Response?.ProposalId);
        var audit = Assert.Single(_chat.AuditOf("chat.delegate_proposal"));
        Assert.Equal("deny", audit.Outcome);
        Assert.Equal(ActivityStatuses.Todo, StatusOf(activity));
        Assert.Equal(0, RunCount(goal.Id));
    }

    [Fact]
    public async Task ConfirmOfResolvedProposal_IsRejected_AndDelegatesOnlyOnce()
    {
        var (goal, activity) = NewActivity();
        var proposalId = (await _chat.SendAsync($"delega {goal.Id} {activity.Id}")).Response!.ProposalId!;
        Assert.Equal(ChatOutcome.Ok, (await _chat.Service.ConfirmProposalAsync(proposalId, ChatRig.Owner, "corr-1", CancellationToken.None)).Outcome);
        var messagesAfterFirst = RunCount(goal.Id);

        var second = await _chat.Service.ConfirmProposalAsync(proposalId, ChatRig.Owner, "corr-2", CancellationToken.None);

        Assert.Equal(ChatOutcome.Rejected, second.Outcome);
        Assert.Single(_exec.AuditOf("orchestrator.delegate"));
        Assert.Equal(messagesAfterFirst, RunCount(goal.Id));
    }

    [Fact]
    public async Task ConfirmOfUnacceptedRun_IsRejected_NotReportedAsDelegated()
    {
        using var bare = new ExecutorRig();
        bare.Credentials.Set("anthropic.token", ExecutorRig.Key);
        bare.AllowSpend();
        bare.Policy.Outcome = PolicyOutcome.Deny; // the run is refused: not accepted, the activity stays todo
        var goals = new GoalService(new GoalStore(bare.Paths), bare.Audit, bare.Time);
        using var chat = new ChatRig(orchestrator: new Orchestrator(goals, bare.Service, new CapabilityEmergencyStop(), bare.Audit));
        var goal = goals.CreateGoal(new NewGoal("Ottenere il primo cliente", 100, 10, "clienti", "pezzi", ["contratto firmato"]));
        var activity = goals.AddActivity(new NewActivity(goal.Id, "Ricerca fonti sul mercato", NextAction: "Elenca tre fonti"));
        var proposalId = (await chat.SendAsync($"delega {goal.Id} {activity.Id}")).Response!.ProposalId!;

        var result = await chat.Service.ConfirmProposalAsync(proposalId, ChatRig.Owner, "corr-test", CancellationToken.None);

        Assert.Equal(ChatOutcome.Rejected, result.Outcome);
        Assert.Equal(ActivityStatuses.Todo, goals.ListActivities(goal.Id).Single().Status);
        Assert.NotEqual(ProposalStatus.Confirmed, chat.Store.GetProposal(proposalId)!.Status);
    }

    [Fact]
    public async Task UppercaseIds_AreNotADelegationOrder()
    {
        var (goal, activity) = NewActivity();

        var result = await _chat.SendAsync($"delega {goal.Id.ToUpperInvariant()} {activity.Id.ToUpperInvariant()}");

        Assert.Null(result.Response?.ProposalId);
    }

    [Fact]
    public async Task NonOwnerConfirm_DoesNotDelegate()
    {
        var (goal, activity) = NewActivity();
        var proposalId = (await _chat.SendAsync($"delega {goal.Id} {activity.Id}")).Response!.ProposalId!;

        var result = await _chat.Service.ConfirmProposalAsync(proposalId, ChatRig.Untrusted, "corr-x", CancellationToken.None);

        Assert.Equal(ChatOutcome.Denied, result.Outcome);
        Assert.Equal(ActivityStatuses.Todo, StatusOf(activity));
        Assert.Equal(0, RunCount(goal.Id));
    }

    [Fact]
    public async Task MalformedIds_AreNotADelegationOrder()
    {
        var result = await _chat.SendAsync("delega gol-xyz act-123");

        // Falls through to the normal classifier path (the fake model has no scripted reply, so the chat answers with its own failure), never a delegation proposal.
        Assert.Null(result.Response?.ProposalId);
        Assert.Empty(_exec.AuditOf("orchestrator.delegate"));
    }
}
