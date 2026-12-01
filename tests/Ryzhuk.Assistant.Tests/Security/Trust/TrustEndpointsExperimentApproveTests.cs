using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>TRUST10B3: the two opportunity-experiment approve routes get the zone check and the content compare-and-swap of the other approve routes; a bogus charset is a 400 on all four.</summary>
public sealed partial class TrustEndpointsTests
{
    private const string ExperimentsBase = "/v1/assistant/opportunity-experiments";

    private static OpportunityExperimentService Experiments(ApproveFixture f) => f.Host.Services.GetRequiredService<OpportunityExperimentService>();

    private static OpportunityExperimentStore ExperimentStore(ApproveFixture f) => f.Host.Services.GetRequiredService<OpportunityExperimentStore>();

    /// <summary>A fresh proposed experiment (own goal and opportunity, so several can coexist), approved when asked.</summary>
    private static OpportunityExperiment NewExperiment(ApproveFixture f, bool approved = false)
    {
        var sp = f.Host.Services;
        var goal = sp.GetRequiredService<GoalService>().CreateGoal(new NewGoal("Mac Studio", 4000, 0, "EUR", "EUR"));
        var opportunity = sp.GetRequiredService<OpportunityService>().Create(new OpportunityInput(
            "digital_products", "Template " + Guid.NewGuid().ToString("n"), ["https://a.example.com/x", "https://b.example.org/y"], 0, 500, 0.5, 1, 30, 0.5, 0.5));
        var proposed = Experiments(f).Propose(new ExperimentInput(
            goal.Id, opportunity.Id, "Il template si vende", "EUR incassati", 500, 100, DateTimeOffset.UtcNow.AddDays(20), ["Nessuna vendita dopo 10 contatti"],
            [new ExperimentStep(0, "Preparare il template", "coding_cli", 0, "Compila", "none"), new ExperimentStep(1, "Pagare l'inserzione", "manual", 40, "Online", "spend")]),
            ExperimentActors.Assistant);
        return approved ? Experiments(f).Approve(proposed.Id, ExperimentActors.Owner) : proposed;
    }

    private static ExperimentAction NewPendingAction(ApproveFixture f) =>
        Experiments(f).RequestAction(NewExperiment(f, approved: true).Id, 1, ExperimentActionKinds.Spend, 10, "Motivo", "Beneficio", ExperimentActors.Assistant);

    private static string ExperimentText(ApproveFixture f, string id) =>
        TrustTransactionText.Build("approve opportunity-experiment", id, ExperimentApprovalContent.ExperimentJson(ExperimentStore(f).Get(id)!));

    private static string ActionText(ApproveFixture f, string id) =>
        TrustTransactionText.Build("approve opportunity-action", id, ExperimentApprovalContent.ActionJson(ExperimentStore(f).GetAction(id)!));

    private static void ChangeActionRow(ApproveFixture f, string id)
    {
        var paths = f.Host.Services.GetRequiredService<AssistantDataPaths>();
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE experiment_actions SET amount_eur = 11, updated_at = $at WHERE id = $id";
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.AddMinutes(5).ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$id", id);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    [Fact]
    public async Task ExperimentApprove_WithoutProof_IsProofRequired()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var experiment = NewExperiment(f);

        var (status, body) = await ApproveAsync(f, $"{ExperimentsBase}/{experiment.Id}/approve");

        Assert.Equal(428, status);
        Assert.Equal(ExperimentText(f, experiment.Id), Json(body).GetProperty("trust").GetProperty("transaction_text").GetString());
        Assert.Equal(ExperimentStatuses.Proposed, ExperimentStore(f).Get(experiment.Id)!.Status);
    }

    [Fact]
    public async Task ExperimentActionApprove_WithoutProof_IsProofRequired()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var action = NewPendingAction(f);

        var (status, body) = await ApproveAsync(f, $"{ExperimentsBase}/actions/{action.Id}/approve");

        Assert.Equal(428, status);
        Assert.Equal(ActionText(f, action.Id), Json(body).GetProperty("trust").GetProperty("transaction_text").GetString());
        Assert.Equal((ExperimentActionStatuses.Pending, 0.0), (ExperimentStore(f).GetAction(action.Id)!.Status, ExperimentStore(f).Get(action.ExperimentId)!.SpentEur));
    }

    [Fact]
    public async Task ExperimentApprove_ProofForOtherPayload_IsRejected()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var experiment = NewExperiment(f);
        var other = NewExperiment(f);
        var action = NewPendingAction(f);
        var otherAction = NewPendingAction(f);
        var experimentProofForOther = await ProveAsync(f, ExperimentText(f, other.Id));
        var actionProofForOther = await ProveAsync(f, ActionText(f, otherAction.Id));

        var experimentResult = await ApproveAsync(f, $"{ExperimentsBase}/{experiment.Id}/approve", experimentProofForOther);
        var actionResult = await ApproveAsync(f, $"{ExperimentsBase}/actions/{action.Id}/approve", actionProofForOther);

        Assert.True((experimentResult.Status, actionResult.Status) == (428, 428), $"experiment {experimentResult.Status}, action {actionResult.Status}");
        Assert.Equal((ExperimentStatuses.Proposed, ExperimentActionStatuses.Pending), (ExperimentStore(f).Get(experiment.Id)!.Status, ExperimentStore(f).GetAction(action.Id)!.Status));
    }

    [Fact]
    public async Task ExperimentApprove_ContentChangedAfterCheck_IsRejected()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var experiment = NewExperiment(f);
        var challenge = await ProveAsync(f, ExperimentText(f, experiment.Id));
        f.Zones.AfterAllowed = () => ExperimentStore(f).Mutate(experiment.Id, "test", string.Empty, "test", DateTimeOffset.UtcNow.AddMinutes(5), e => e with { ActualValue = 7 });

        var (status, body) = await ApproveAsync(f, $"{ExperimentsBase}/{experiment.Id}/approve", challenge);

        Assert.Equal(409, status);
        Assert.Equal("content_changed", Json(body).GetProperty("error").GetString());
        Assert.Equal((ExperimentStatuses.Proposed, (double?)7.0), (ExperimentStore(f).Get(experiment.Id)!.Status, ExperimentStore(f).Get(experiment.Id)!.ActualValue));
    }

    [Fact]
    public async Task ExperimentActionApprove_ContentChangedAfterCheck_IsRejected()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var action = NewPendingAction(f);
        var challenge = await ProveAsync(f, ActionText(f, action.Id));
        f.Zones.AfterAllowed = () => ChangeActionRow(f, action.Id);

        var (status, body) = await ApproveAsync(f, $"{ExperimentsBase}/actions/{action.Id}/approve", challenge);

        Assert.Equal(409, status);
        Assert.Equal("content_changed", Json(body).GetProperty("error").GetString());
        Assert.Equal((ExperimentActionStatuses.Pending, 11.0, 0.0), (ExperimentStore(f).GetAction(action.Id)!.Status, ExperimentStore(f).GetAction(action.Id)!.AmountEur, ExperimentStore(f).Get(action.ExperimentId)!.SpentEur));
    }

    [Fact]
    public async Task ExperimentApprove_ValidProof_RunsOnce_ReplayRefused()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var experiment = NewExperiment(f);
        var action = NewPendingAction(f);
        var experimentChallenge = await ProveAsync(f, ExperimentText(f, experiment.Id));
        var actionChallenge = await ProveAsync(f, ActionText(f, action.Id));

        var first = await ApproveAsync(f, $"{ExperimentsBase}/{experiment.Id}/approve", experimentChallenge);
        var replay = await ApproveAsync(f, $"{ExperimentsBase}/{experiment.Id}/approve", experimentChallenge);
        var actionFirst = await ApproveAsync(f, $"{ExperimentsBase}/actions/{action.Id}/approve", actionChallenge);
        var actionReplay = await ApproveAsync(f, $"{ExperimentsBase}/actions/{action.Id}/approve", actionChallenge);

        Assert.True((first.Status, replay.Status, actionFirst.Status, actionReplay.Status) == (200, 428, 200, 428), $"{first.Status} {replay.Status} {actionFirst.Status} {actionReplay.Status}: {actionFirst.Text}");
        Assert.Equal((ExperimentStatuses.Approved, ExperimentActionStatuses.Approved, 10.0), (ExperimentStore(f).Get(experiment.Id)!.Status, ExperimentStore(f).GetAction(action.Id)!.Status, ExperimentStore(f).Get(action.ExperimentId)!.SpentEur));
    }

    [Fact]
    public async Task ExperimentApproveRoutes_Shadow_BehaveAsToday()
    {
        var f = await StartApproveAsync(enforce: false);
        await using var _ = f.Host;
        var experiment = NewExperiment(f);
        var action = NewPendingAction(f);

        var experimentResult = await ApproveAsync(f, $"{ExperimentsBase}/{experiment.Id}/approve", "c-shadow-secret");
        var actionResult = await ApproveAsync(f, $"{ExperimentsBase}/actions/{action.Id}/approve", "c-shadow-secret");

        Assert.True((experimentResult.Status, actionResult.Status) == (200, 200), $"experiment {experimentResult.Status} {experimentResult.Text}; action {actionResult.Status} {actionResult.Text}");
        Assert.Equal((ExperimentStatuses.Approved, ExperimentActionStatuses.Approved), (ExperimentStore(f).Get(experiment.Id)!.Status, ExperimentStore(f).GetAction(action.Id)!.Status));
        foreach (var text in new[] { experimentResult.Text, actionResult.Text })
        {
            Assert.DoesNotContain(f.Host.Token, text, StringComparison.Ordinal);
            Assert.DoesNotContain("c-shadow-secret", text, StringComparison.Ordinal);
            Assert.DoesNotContain("trust", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    // F3 (review of TRUST10B2): a charset the framework cannot decode used to pass HasJsonContentType and make ReadFromJsonAsync throw InvalidOperationException (500).
    [Theory]
    [InlineData("approval")]
    [InlineData("mission")]
    [InlineData("experiment")]
    [InlineData("action")]
    public async Task ApproveRoutes_BogusCharset_400(string route)
    {
        var f = await StartApproveAsync(enforce: false);
        await using var _ = f.Host;
        var approvalId = Enqueue(f);
        var missionId = EnqueueMission(f);
        var experiment = NewExperiment(f);
        var action = NewPendingAction(f);
        var path = route switch
        {
            "approval" => $"{ApprovalsBase}/{approvalId}/approve",
            "mission" => $"{MissionsBase}/{missionId}/approve",
            "experiment" => $"{ExperimentsBase}/{experiment.Id}/approve",
            _ => $"{ExperimentsBase}/actions/{action.Id}/approve",
        };

        var (status, text) = await PostRawAsync(f, path, Body("{\"challenge_id\":\"c-1\"}", "application/json; charset=bogus"));

        Assert.True(status == 400, $"{route}: status {status}, body {text}");
        Assert.Equal((0, ApprovalState.Pending, MissionStatus.AwaitingApproval, ExperimentStatuses.Proposed, ExperimentActionStatuses.Pending),
            (f.Runs, f.Approval(approvalId).State, f.Mission(missionId).Status, ExperimentStore(f).Get(experiment.Id)!.Status, ExperimentStore(f).GetAction(action.Id)!.Status));
    }
}
