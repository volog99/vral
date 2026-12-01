using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.SelfImprovement;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.CodingTasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.SelfImprovement;

/// <summary>
/// TASK-018 (AS-8): promotion of a measured experiment and its rollback, end to end on an in-process Kestrel host and REAL temporary
/// git repositories (no network, no real repository). The experiments are seeded straight into the store; a request goes through
/// <c>POST /experiments/{id}/promote|rollback</c> and the refs move only through the real <c>/approvals/{id}/approve</c> endpoint.
/// </summary>
[Trait("Category", "Slow")]
public sealed partial class ExperimentPromotionTests : IDisposable, IClassFixture<ExperimentPromotionTests.RepoTemplate>
{
    private const string Route = "/v1/assistant/experiments";
    private const string RepoId = "ryzhuk-assistant";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-assistant-promote-" + Guid.NewGuid().ToString("n"));
    private readonly RepoTemplate _template;

    public ExperimentPromotionTests(RepoTemplate template)
    {
        _template = template;
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_root);
        TestDirectories.DeleteRecursive(Path.Combine(_root, "data") + "-work");
    }

    // ------------------------------------------------------------------ promotion: refusals

    [Fact]
    public async Task NotEligible_409_NoApproval_NoRefChange()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo, eligible: false);
        var dev = repo.Rev("dev");

        using var response = await Promote(host, experiment.Id, "dev");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("experiment_not_eligible", (await Json(response)).GetProperty("error").GetString());
        Assert.Empty(host.Approvals.ListPending());
        Assert.Equal(dev, repo.Rev("dev"));
        Assert.Equal("none", host.Experiments.Get(experiment.Id)!.Promotion.State);
    }

    [Fact]
    public async Task NotMeasured_409_TransitionInvalid()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var sandbox = new ExperimentRecord(ExperimentIds.New(), repo.TaskId, RepoId, repo.MainSha, repo.RzSha, ExperimentStatus.Sandbox, DateTimeOffset.UtcNow);
        Assert.True(host.Experiments.TryInsert(sandbox));

        using var response = await Promote(host, sandbox.Id, "dev");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("experiment_transition_invalid", (await Json(response)).GetProperty("error").GetString());
        Assert.Empty(host.Approvals.ListPending());
    }

    [Fact]
    public async Task UnknownExperiment_404_AndNotOwnerCommand_403_NoBearer_401()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);

        using var unknown = await Promote(host, "exp-000000000000", "dev");
        using var agent = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{experiment.Id}/promote", new { target_branch = "dev" }, origin: "untrusted_content"));
        using var rollbackAgent = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{experiment.Id}/rollback", origin: "untrusted_content"));
        using var anonymous = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{experiment.Id}/promote", new { target_branch = "dev" }, bearer: false));

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, agent.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, rollbackAgent.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Empty(host.Approvals.ListPending());
    }

    [Theory]
    [InlineData("rz/anything")]
    [InlineData("../main")]
    [InlineData("--force")]
    [InlineData("HEAD")]
    [InlineData("")]
    public async Task InvalidTarget_400_NoEchoNoApproval(string target)
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);

        using var response = await Promote(host, experiment.Id, target);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("merge_target_invalid", text, StringComparison.Ordinal);
        Assert.DoesNotContain(target.Length > 2 ? target : "\0", text, StringComparison.Ordinal);
        Assert.Empty(host.Approvals.ListPending());
    }

    [Fact]
    public async Task MissingTargetInBody_400()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{experiment.Id}/promote", new { other = 1 }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("merge_target_invalid", (await Json(response)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task CheckedOutTarget_409_NothingChanges()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);

        using var response = await Promote(host, experiment.Id, "work");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("merge_target_checked_out", (await Json(response)).GetProperty("error").GetString());
        Assert.Empty(host.Approvals.ListPending());
    }

    [Fact]
    public async Task Conflict_409_WithRelativePaths_NoApproval_NoRefChange()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var clash = repo.Rev("clash");

        using var response = await Promote(host, experiment.Id, "clash");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("merge_conflict", body.GetProperty("error").GetString());
        Assert.Equal(["edit.txt"], body.GetProperty("conflict_paths").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Empty(host.Approvals.ListPending());
        Assert.Equal(clash, repo.Rev("clash"));
        Assert.Equal("none", host.Experiments.Get(experiment.Id)!.Promotion.State);
    }

    [Fact]
    public async Task EmergencyStopAtRequest_NoApprovalIsCreated()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        host.Gate.Closed = "emergency_stop_active";

        using var response = await Promote(host, experiment.Id, "dev");

        Assert.False(response.IsSuccessStatusCode);
        Assert.Empty(host.Approvals.ListPending());
    }

    // ------------------------------------------------------------------ promotion: the flow

    [Fact]
    public async Task CleanPromote_EndToEnd_MergesIntoTheTargetOnlyAfterApproval()
    {
        var repo = CreateRepo();
        repo.MakeOwnerDirty();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var oldDev = repo.Rev("dev");
        var before = repo.OwnerState();

        using var request = await Promote(host, experiment.Id, "dev");
        var requested = await Json(request);
        Assert.True(request.StatusCode == HttpStatusCode.Accepted, requested.ToString());
        var approvalId = requested.GetProperty("approval_id").GetString()!;
        var pendingView = requested.GetProperty("experiment");
        Assert.Equal("measured", pendingView.GetProperty("status").GetString());
        Assert.Equal("pending_approval", pendingView.GetProperty("promotion_state").GetString());
        Assert.Equal(approvalId, pendingView.GetProperty("promotion_approval_id").GetString());
        Assert.Equal(oldDev, repo.Rev("dev"));
        Assert.Equal(before, repo.OwnerState());

        var pending = Assert.Single(host.Approvals.ListPending());
        Assert.Equal(approvalId, pending.Id);
        Assert.Equal(ExperimentService.PromoteActionKind, pending.ActionKind);
        Assert.Equal("experiment_promote:" + experiment.Id, pending.ResourceRef);
        Assert.Contains("advisory", pending.Reason, StringComparison.Ordinal);
        Assert.Contains(ExperimentVerdict.TrustCandidateTree, pending.Reason, StringComparison.Ordinal);
        var tree = repo.Git("merge-tree", "--write-tree", oldDev, repo.RzSha).Trim();
        Assert.Equal(
            ExperimentHashing.PromoteHash(
                experiment.Id, experiment.CandidateCommit, ExperimentHashing.VerdictSha256(experiment.Verdict!), "dev", oldDev, tree),
            pending.ResourceHash);

        using var approve = await Approve(host, approvalId);
        var approved = await Json(approve);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        Assert.True(approved.GetProperty("result").GetProperty("promoted").GetBoolean(), approved.ToString());

        var merged = repo.Rev("dev");
        Assert.NotEqual(oldDev, merged);
        Assert.Equal([oldDev, repo.RzSha], repo.Parents(merged));
        Assert.Equal(tree, repo.Git("rev-parse", merged + "^{tree}").Trim());
        Assert.Equal(before, repo.OwnerState());

        var view = await GetExperiment(host, experiment.Id);
        Assert.Equal("promoted", view.GetProperty("status").GetString());
        Assert.Equal("none", view.GetProperty("promotion_state").GetString());
        Assert.Equal("dev", view.GetProperty("target_branch").GetString());
        Assert.Equal(merged, view.GetProperty("promoted_commit").GetString());
        Assert.False(view.TryGetProperty("rollback_commit", out var rollbackCommit) && rollbackCommit.ValueKind != JsonValueKind.Null);

        var audit = host.Audit().Select(a => a.Action).ToList();
        Assert.Contains("experiment.promote_requested", audit);
        Assert.Contains("experiment.promote_approved", audit);
        Assert.Contains("experiment.promoted", audit);
        Assert.True(audit.IndexOf("experiment.promote_approved") < audit.IndexOf("experiment.promoted"));
    }

    [Fact]
    public async Task SecondPendingRequest_409_Busy()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        using var first = await Promote(host, experiment.Id, "dev");
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);

        using var second = await Promote(host, experiment.Id, "main");

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("experiment_busy", (await Json(second)).GetProperty("error").GetString());
        Assert.Single(host.Approvals.ListPending());
    }

    [Fact]
    public async Task TargetMovedBetweenRequestAndApprove_PromoteFailed_NoRefChange()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");

        var moved = repo.MoveRef("dev");
        using var approve = await Approve(host, approvalId);

        var result = (await Json(approve)).GetProperty("result");
        Assert.False(result.GetProperty("promoted").GetBoolean());
        Assert.Equal("merge_target_moved", result.GetProperty("code").GetString());
        Assert.Equal(moved, repo.Rev("dev"));
        AssertPromoteFailed(host, experiment.Id, "merge_target_moved");
        Assert.Contains("experiment.promote_failed", host.Audit().Select(a => a.Action));
    }

    [Fact]
    public async Task CandidateBranchMovedAfterTheRequest_PromoteFailed()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");
        var dev = repo.Rev("dev");

        repo.MoveRef("rz/" + repo.TaskId);
        using var approve = await Approve(host, approvalId);

        Assert.Equal("merge_source_moved", (await Json(approve)).GetProperty("result").GetProperty("code").GetString());
        Assert.Equal(dev, repo.Rev("dev"));
        AssertPromoteFailed(host, experiment.Id, "merge_source_moved");
    }

    [Fact]
    public async Task VerdictTamperedAfterTheRequest_TheApprovalIsRefused_NoRefChange()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");
        var dev = repo.Rev("dev");

        using (var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = host.Services.GetRequiredService<AssistantDataPaths>().DatabasePath }.ToString()))
        {
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE experiments SET verdict_json = REPLACE(verdict_json, 'owner_review_required', 'owner_review_required_x') WHERE id = $id";
            command.Parameters.AddWithValue("$id", experiment.Id);
            Assert.Equal(1, command.ExecuteNonQuery());
        }

        using var approve = await Approve(host, approvalId);

        Assert.NotEqual(HttpStatusCode.OK, approve.StatusCode);
        Assert.Equal(dev, repo.Rev("dev"));
        Assert.Equal(ExperimentStatus.Measured, host.Experiments.Get(experiment.Id)!.Status);
    }

    [Fact]
    public async Task EmergencyStopBetweenRequestAndApprove_NoRefChange()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");
        var dev = repo.Rev("dev");

        host.Gate.Closed = "emergency_stop_active";
        using var approve = await Approve(host, approvalId);

        var result = (await Json(approve)).GetProperty("result");
        Assert.False(result.GetProperty("promoted").GetBoolean());
        Assert.Equal("emergency_stop_active", result.GetProperty("code").GetString());
        Assert.Equal(dev, repo.Rev("dev"));
        AssertPromoteFailed(host, experiment.Id, "emergency_stop_active");
        Assert.DoesNotContain(host.Audit(), a => a.Action is "experiment.promote_approved" or "experiment.promoted");
    }

    [Fact]
    public async Task EmergencyStopRaisedJustBeforeTheRefMoves_NoRefChange()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");
        var dev = repo.Rev("dev");

        // Call 1 is the handler's own check, the next ones are the merger's last look before the compare-and-swap.
        host.Gate.Hook = n => n >= 2 ? "emergency_stop_active" : null;
        using var approve = await Approve(host, approvalId);

        var result = (await Json(approve)).GetProperty("result");
        Assert.False(result.GetProperty("promoted").GetBoolean());
        Assert.Equal("emergency_stop_active", result.GetProperty("code").GetString());
        Assert.Equal(dev, repo.Rev("dev"));
        AssertPromoteFailed(host, experiment.Id, "emergency_stop_active");
        Assert.DoesNotContain("experiment.promoted", host.Audit().Select(a => a.Action));
    }

    [Fact]
    public async Task HandlerThrowingAfterTheClaim_SettlesPromoteFailed()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");
        var dev = repo.Rev("dev");

        host.Gate.Hook = n => n >= 2 ? throw new InvalidOperationException("boom: C:\\secret\\path") : null;
        using var approve = await Approve(host, approvalId);

        var text = await approve.Content.ReadAsStringAsync();
        Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
        Assert.Equal(dev, repo.Rev("dev"));
        AssertPromoteFailed(host, experiment.Id, "promote_failed");
        Assert.DoesNotContain(host.Audit(), a => (a.Reason ?? "").Contains("secret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReplayedAndConcurrentApproves_PromoteExactlyOnce()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Approve(host, approvalId)));
        try
        {
            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        using var replay = await Approve(host, approvalId);
        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        Assert.Equal("1", repo.Git("rev-list", "--merges", "--count", "dev").Trim());
        Assert.Equal(1, host.Audit().Count(a => a.Action == "experiment.promoted"));
        Assert.Equal(ExperimentStatus.Promoted, host.Experiments.Get(experiment.Id)!.Status);
    }

    [Fact]
    public async Task Denied_StaysMeasured_AndCanBeRequestedAgain()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");
        var dev = repo.Rev("dev");

        using var deny = await host.SendAsync(host.Request(HttpMethod.Post, $"/v1/assistant/approvals/{approvalId}/deny"));

        Assert.Equal(HttpStatusCode.OK, deny.StatusCode);
        var stored = host.Experiments.Get(experiment.Id)!;
        Assert.Equal(ExperimentStatus.Measured, stored.Status);
        Assert.Equal("none", stored.Promotion.State);
        Assert.Equal("promote_denied", stored.Promotion.ErrorCode);
        Assert.Equal(dev, repo.Rev("dev"));
        using var late = await Approve(host, approvalId);
        Assert.NotEqual(HttpStatusCode.OK, late.StatusCode);
        Assert.Equal(dev, repo.Rev("dev"));

        var again = await RequestPromote(host, experiment.Id, "dev");
        Assert.NotEqual(approvalId, again);
    }

    [Fact]
    public async Task ExpiredApproval_StaysMeasured_NothingMoves()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo, approvalTtl: TimeSpan.FromSeconds(1));
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");
        var dev = repo.Rev("dev");

        JsonElement view = default;
        var settled = false;
        for (var attempt = 0; attempt < 100 && !settled; attempt++)
        {
            await Task.Delay(150);
            view = await GetExperiment(host, experiment.Id);
            settled = view.GetProperty("promotion_state").GetString() == "none";
        }

        Assert.True(settled, "The expired approval was never settled.");
        Assert.Equal("measured", view.GetProperty("status").GetString());
        Assert.Equal("promote_expired", view.GetProperty("promotion_error_code").GetString());
        Assert.Empty(host.Approvals.ListPending());
        using var late = await Approve(host, approvalId);
        Assert.NotEqual(HttpStatusCode.OK, late.StatusCode);
        Assert.Equal(dev, repo.Rev("dev"));
    }

    [Fact]
    public async Task StartupSettlesAPendingPromotionWhoseApprovalIsGone()
    {
        var repo = CreateRepo();
        var store = new SqliteExperimentStore(new AssistantDataPaths(Path.Combine(_root, "data")));
        var record = new ExperimentRecord(ExperimentIds.New(), repo.TaskId, RepoId, repo.MainSha, repo.RzSha, ExperimentStatus.Sandbox, DateTimeOffset.UtcNow);
        Assert.True(store.TryInsert(record));
        Assert.True(store.TryTransition(record.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, Pair(), EligibleVerdict()));
        Assert.True(store.TryUpdatePromotion(
            record.Id,
            ExperimentStatus.Measured,
            ExperimentPromotion.None,
            ExperimentPromotion.None with
            {
                State = ExperimentPromotionStates.PendingApproval,
                ApprovalId = "approval-that-never-existed",
                Target = "dev",
                TargetSha = repo.Rev("dev"),
                TreeId = new string('b', 40),
            }));

        await using var host = await StartAsync(repo);

        var stored = host.Experiments.Get(record.Id)!;
        Assert.Equal(ExperimentStatus.Measured, stored.Status);
        Assert.Equal("none", stored.Promotion.State);
        Assert.Equal("promote_expired", stored.Promotion.ErrorCode);
    }

    // ------------------------------------------------------------------ rollback

    [Fact]
    public async Task Rollback_WhenTheHeadIsTheMerge_AddsARevertCommitWithTheFirstParentsTree()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var oldDev = repo.Rev("dev");
        var merge = await PromoteAsync(host, repo, experiment.Id, "dev");
        var before = repo.OwnerState();

        using var request = await Rollback(host, experiment.Id);
        var requested = await Json(request);
        Assert.True(request.StatusCode == HttpStatusCode.Accepted, requested.ToString());
        var approvalId = requested.GetProperty("approval_id").GetString()!;
        Assert.Equal("rollback_pending_approval", requested.GetProperty("experiment").GetProperty("promotion_state").GetString());
        Assert.Equal(merge, repo.Rev("dev"));

        var pending = Assert.Single(host.Approvals.ListPending());
        Assert.Equal(ExperimentService.RollbackActionKind, pending.ActionKind);
        Assert.Equal("experiment_rollback:" + experiment.Id, pending.ResourceRef);
        Assert.Equal(
            ExperimentHashing.RollbackHash(experiment.Id, merge, "dev", merge, repo.Git("rev-parse", oldDev + "^{tree}").Trim()),
            pending.ResourceHash);

        using var approve = await Approve(host, approvalId);
        var approved = await Json(approve);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        Assert.True(approved.GetProperty("result").GetProperty("rolled_back").GetBoolean(), approved.ToString());

        var revert = repo.Rev("dev");
        Assert.NotEqual(merge, revert);
        Assert.Equal([merge], repo.Parents(revert));
        Assert.Equal(repo.Git("rev-parse", merge + "^1^{tree}").Trim(), repo.Git("rev-parse", revert + "^{tree}").Trim());
        Assert.Equal(
            $"Revert experiment {experiment.Id} (promoted {merge[..12]})",
            repo.Git("log", "-1", "--format=%B", revert).Trim());
        Assert.Equal(before, repo.OwnerState());

        var view = await GetExperiment(host, experiment.Id);
        Assert.Equal("rolled_back", view.GetProperty("status").GetString());
        Assert.Equal(revert, view.GetProperty("rollback_commit").GetString());
        Assert.Equal(merge, view.GetProperty("promoted_commit").GetString());
        var audit = host.Audit().Select(a => a.Action).ToList();
        Assert.Contains("experiment.rollback_requested", audit);
        Assert.Contains("experiment.rollback_approved", audit);
        Assert.Contains("experiment.rolled_back", audit);
    }

    [Fact]
    public async Task Rollback_AfterAnUnrelatedCommit_KeepsItAndRemovesOnlyThePromotedChanges()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var merge = await PromoteAsync(host, repo, experiment.Id, "dev");
        var later = repo.CommitOn("dev", "later.txt", "later\n");
        Assert.NotEqual(merge, later);

        var approvalId = await RequestRollback(host, experiment.Id);
        using var approve = await Approve(host, approvalId);
        Assert.True((await Json(approve)).GetProperty("result").GetProperty("rolled_back").GetBoolean());

        var revert = repo.Rev("dev");
        Assert.Equal([later], repo.Parents(revert));
        Assert.Equal("later\n", repo.Git("show", revert + ":later.txt").ReplaceLineEndings("\n"));
        Assert.Equal("dev\n", repo.Git("show", revert + ":dev-new.txt").ReplaceLineEndings("\n"));
        Assert.StartsWith("line1\n", repo.Git("show", revert + ":edit.txt").ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.False(repo.Exists(revert, "rz-new.txt"), "The promoted file must be gone.");
    }

    [Fact]
    public async Task Rollback_WhenALaterChangeConflicts_409_WithPaths_NoApproval()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        await PromoteAsync(host, repo, experiment.Id, "dev");
        var later = repo.CommitOn("dev", "edit.txt", "later-first\n" + string.Concat(Enumerable.Range(2, 8).Select(i => $"line{i}\n")) + "dev-last\n");

        using var response = await Rollback(host, experiment.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("rollback_conflict", body.GetProperty("error").GetString());
        Assert.Equal(["edit.txt"], body.GetProperty("conflict_paths").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Empty(host.Approvals.ListPending());
        Assert.Equal(later, repo.Rev("dev"));
        Assert.Equal(ExperimentStatus.Promoted, host.Experiments.Get(experiment.Id)!.Status);
    }

    [Fact]
    public async Task Rollback_ApprovedAfterTheHeadMoved_RollbackFailed_NoRefChange()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        await PromoteAsync(host, repo, experiment.Id, "dev");
        var approvalId = await RequestRollback(host, experiment.Id);

        var moved = repo.MoveRef("dev");
        using var approve = await Approve(host, approvalId);

        var result = (await Json(approve)).GetProperty("result");
        Assert.False(result.GetProperty("rolled_back").GetBoolean());
        Assert.Equal("merge_target_moved", result.GetProperty("code").GetString());
        Assert.Equal(moved, repo.Rev("dev"));
        var stored = host.Experiments.Get(experiment.Id)!;
        Assert.Equal(ExperimentStatus.Promoted, stored.Status);
        Assert.Equal("rollback_failed", stored.Promotion.State);
        Assert.Equal("merge_target_moved", stored.Promotion.ErrorCode);
        Assert.Contains("experiment.rollback_failed", host.Audit().Select(a => a.Action));

        // A failed rollback can be requested again on the new head.
        var again = await RequestRollback(host, experiment.Id);
        Assert.NotEqual(approvalId, again);
    }

    [Fact]
    public async Task Rollback_EmergencyStop_AtRequestAndBetweenRequestAndApprove_NoRefChange()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var merge = await PromoteAsync(host, repo, experiment.Id, "dev");

        host.Gate.Closed = "emergency_stop_active";
        using var refused = await Rollback(host, experiment.Id);
        Assert.False(refused.IsSuccessStatusCode);
        Assert.Empty(host.Approvals.ListPending());

        host.Gate.Closed = null;
        var approvalId = await RequestRollback(host, experiment.Id);
        host.Gate.Closed = "emergency_stop_active";
        using var approve = await Approve(host, approvalId);

        Assert.Equal("emergency_stop_active", (await Json(approve)).GetProperty("result").GetProperty("code").GetString());
        Assert.Equal(merge, repo.Rev("dev"));
        Assert.Equal(ExperimentStatus.Promoted, host.Experiments.Get(experiment.Id)!.Status);

        host.Gate.Closed = null;
        host.Gate.Hook = n => n >= 2 ? "emergency_stop_active" : null;
        var third = await RequestRollback(host, experiment.Id);
        host.Gate.Hook = n => n >= 2 ? "emergency_stop_active" : null;
        using var lastLook = await Approve(host, third);
        Assert.Equal("emergency_stop_active", (await Json(lastLook)).GetProperty("result").GetProperty("code").GetString());
        Assert.Equal(merge, repo.Rev("dev"));
    }

    [Fact]
    public async Task Rollback_TargetCheckedOutByTheOwner_409()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var merge = await PromoteAsync(host, repo, experiment.Id, "dev");
        repo.Git("checkout", "dev");

        using var response = await Rollback(host, experiment.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("merge_target_checked_out", (await Json(response)).GetProperty("error").GetString());
        Assert.Empty(host.Approvals.ListPending());
        Assert.Equal(merge, repo.Rev("dev"));
    }

    [Fact]
    public async Task Rollback_NeverRewritesHistory_TheBranchOnlyFastForwards()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var oldDev = repo.Rev("dev");
        var merge = await PromoteAsync(host, repo, experiment.Id, "dev");
        var later = repo.CommitOn("dev", "later.txt", "later\n");
        var countBefore = int.Parse(repo.Git("rev-list", "--count", "dev").Trim(), System.Globalization.CultureInfo.InvariantCulture);

        var approvalId = await RequestRollback(host, experiment.Id);
        using var approve = await Approve(host, approvalId);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        var revert = repo.Rev("dev");
        foreach (var kept in new[] { oldDev, merge, later, repo.RzSha })
        {
            repo.Git("merge-base", "--is-ancestor", kept, revert);
        }

        Assert.Equal(countBefore + 1, int.Parse(repo.Git("rev-list", "--count", "dev").Trim(), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(repo.RzSha, repo.Rev("rz/" + repo.TaskId));
        var reflog = repo.Git("reflog", "show", "--format=%gs", "dev");
        Assert.DoesNotContain("reset", reflog, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("forced", reflog, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RolledBack_IsFinal_NoFurtherRequestOrTransition()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        await PromoteAsync(host, repo, experiment.Id, "dev");
        var approvalId = await RequestRollback(host, experiment.Id);
        using var approve = await Approve(host, approvalId);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var dev = repo.Rev("dev");

        using var promote = await Promote(host, experiment.Id, "main");
        using var rollback = await Rollback(host, experiment.Id);

        Assert.Equal(HttpStatusCode.Conflict, promote.StatusCode);
        Assert.Equal("experiment_transition_invalid", (await Json(promote)).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.Conflict, rollback.StatusCode);
        Assert.Equal("experiment_transition_invalid", (await Json(rollback)).GetProperty("error").GetString());
        foreach (var target in Enum.GetValues<ExperimentStatus>())
        {
            Assert.False(host.Experiments.TryTransition(experiment.Id, ExperimentStatus.RolledBack, target));
        }

        Assert.Empty(host.Approvals.ListPending());
        Assert.Equal(dev, repo.Rev("dev"));
        Assert.Equal(ExperimentStatus.RolledBack, host.Experiments.Get(experiment.Id)!.Status);
    }

    [Fact]
    public async Task Rollback_OnlyFromPromoted_409()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);

        using var response = await Rollback(host, experiment.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("experiment_transition_invalid", (await Json(response)).GetProperty("error").GetString());
        Assert.Empty(host.Approvals.ListPending());
    }

    [Fact]
    public async Task ReplayedRollbackApprove_RevertsExactlyOnce()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        await PromoteAsync(host, repo, experiment.Id, "dev");
        var approvalId = await RequestRollback(host, experiment.Id);

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Approve(host, approvalId)));
        try
        {
            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        Assert.Equal(1, host.Audit().Count(a => a.Action == "experiment.rolled_back"));
        Assert.Single(repo.Git("log", "--format=%s", "--grep", "^Revert experiment", "dev").Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task NothingIsEverPushed_TheRemoteStaysEmpty()
    {
        var repo = CreateRepo();
        var remote = Path.Combine(_root, "remote.git");
        Directory.CreateDirectory(remote);
        new Repo(_root, remote, "x").GitIn(remote, "init", "--bare", "-b", "main");
        repo.Git("remote", "add", "origin", remote);
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        await PromoteAsync(host, repo, experiment.Id, "dev");
        var approvalId = await RequestRollback(host, experiment.Id);
        using var approve = await Approve(host, approvalId);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        Assert.Equal(string.Empty, repo.GitIn(remote, "for-each-ref").Trim());
        Assert.False(File.Exists(Path.Combine(repo.Src, ".git", "FETCH_HEAD")));
        Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/remotes").Trim());
    }

    // ------------------------------------------------------------------ the ref moved but the store could not record it

    [Fact]
    public async Task Promote_StoreFailsAfterTheMerge_IsUnrecorded_NotFailed_AndBlocksFurtherRequests()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo, flaky: true);
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");
        var oldDev = repo.Rev("dev");
        host.Store!.FailTransitionsTo = ExperimentStatus.Promoted;

        using var approve = await Approve(host, approvalId);

        var body = await Json(approve);
        var merge = repo.Rev("dev");
        Assert.NotEqual(oldDev, merge);
        Assert.Equal([oldDev, repo.RzSha], repo.Parents(merge));
        var result = body.GetProperty("result");
        Assert.True(result.GetProperty("promoted").GetBoolean(), body.ToString());
        Assert.False(result.GetProperty("recorded").GetBoolean());
        Assert.Equal("promote_unrecorded", result.GetProperty("code").GetString());
        Assert.Equal(2, host.Store.TransitionAttempts);

        var stored = host.Experiments.Get(experiment.Id)!;
        Assert.Equal(ExperimentStatus.Measured, stored.Status);
        Assert.Equal("promote_unrecorded", stored.Promotion.State);
        Assert.Equal(merge, stored.Promotion.PromotedCommit);
        var view = await GetExperiment(host, experiment.Id);
        Assert.Equal("promote_unrecorded", view.GetProperty("promotion_state").GetString());
        Assert.Equal(merge, view.GetProperty("promoted_commit").GetString());
        var unrecorded = Assert.Single(host.Audit(), a => a.Action == "experiment.promote_unrecorded");
        Assert.Contains(merge, unrecorded.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Audit(), a => a.Action is "experiment.promote_failed");

        using var again = await Promote(host, experiment.Id, "dev");
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("promote_unrecorded", (await Json(again)).GetProperty("error").GetString());
        using var rollback = await Rollback(host, experiment.Id);
        Assert.Equal(HttpStatusCode.Conflict, rollback.StatusCode);
        Assert.Equal(merge, repo.Rev("dev"));
    }

    [Fact]
    public async Task Promote_StoreFailsOnceAfterTheMerge_IsRetriedAndRecorded()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo, flaky: true);
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");
        host.Store!.FailTransitionsTo = ExperimentStatus.Promoted;
        host.Store.FailuresLeft = 1;

        using var approve = await Approve(host, approvalId);

        var body = await Json(approve);
        Assert.True(body.GetProperty("result").GetProperty("promoted").GetBoolean(), body.ToString());
        Assert.Equal(2, host.Store.TransitionAttempts);
        var stored = host.Experiments.Get(experiment.Id)!;
        Assert.Equal(ExperimentStatus.Promoted, stored.Status);
        Assert.Equal(repo.Rev("dev"), stored.Promotion.PromotedCommit);
    }

    [Fact]
    public async Task Rollback_StoreFailsAfterTheRevert_IsUnrecorded_NotFailed_AndBlocksFurtherRequests()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo, flaky: true);
        var experiment = SeedMeasured(host, repo);
        var merge = await PromoteAsync(host, repo, experiment.Id, "dev");
        var approvalId = await RequestRollback(host, experiment.Id);
        host.Store!.FailTransitionsTo = ExperimentStatus.RolledBack;

        using var approve = await Approve(host, approvalId);

        var body = await Json(approve);
        var revert = repo.Rev("dev");
        Assert.NotEqual(merge, revert);
        Assert.Equal([merge], repo.Parents(revert));
        var result = body.GetProperty("result");
        Assert.True(result.GetProperty("rolled_back").GetBoolean(), body.ToString());
        Assert.False(result.GetProperty("recorded").GetBoolean());
        Assert.Equal("rollback_unrecorded", result.GetProperty("code").GetString());

        var stored = host.Experiments.Get(experiment.Id)!;
        Assert.Equal(ExperimentStatus.Promoted, stored.Status);
        Assert.Equal("rollback_unrecorded", stored.Promotion.State);
        Assert.Equal(revert, stored.Promotion.RollbackCommit);
        Assert.Equal(merge, stored.Promotion.PromotedCommit);
        var view = await GetExperiment(host, experiment.Id);
        Assert.Equal("rollback_unrecorded", view.GetProperty("promotion_state").GetString());
        Assert.Single(host.Audit(), a => a.Action == "experiment.rollback_unrecorded");
        Assert.DoesNotContain(host.Audit(), a => a.Action is "experiment.rollback_failed");

        using var again = await Rollback(host, experiment.Id);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("rollback_unrecorded", (await Json(again)).GetProperty("error").GetString());
        Assert.Equal(revert, repo.Rev("dev"));
    }

    // ------------------------------------------------------------------ startup: an approval claimed by a process that died

    [Fact]
    public async Task Startup_ClaimedPromotion_WhoseMergeCommitIsOnTheTarget_IsRecordedAsPromoted()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");
        var pending = host.Experiments.Get(experiment.Id)!.Promotion;
        ClaimApproval(host, approvalId);
        var merge = repo.Git("commit-tree", pending.TreeId!, "-p", pending.TargetSha!, "-p", repo.RzSha, "-m", "merge made before the crash").Trim();
        repo.Git("update-ref", "refs/heads/dev", merge, pending.TargetSha!);

        await host.Services.GetRequiredService<ExperimentService>().ReconcileOnStartupAsync(CancellationToken.None);

        var stored = host.Experiments.Get(experiment.Id)!;
        Assert.Equal(ExperimentStatus.Promoted, stored.Status);
        Assert.Equal("none", stored.Promotion.State);
        Assert.Equal(merge, stored.Promotion.PromotedCommit);
        Assert.Contains(host.Audit(), a => a.Action == "experiment.promoted");
    }

    [Fact]
    public async Task Startup_ClaimedPromotion_WhoseTargetStillHasThePreImage_IsFailedAndInterrupted()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");
        var dev = repo.Rev("dev");
        ClaimApproval(host, approvalId);

        await host.Services.GetRequiredService<ExperimentService>().ReconcileOnStartupAsync(CancellationToken.None);

        AssertPromoteFailed(host, experiment.Id, "experiment_interrupted");
        Assert.Equal(dev, repo.Rev("dev"));
    }

    [Fact]
    public async Task Startup_ClaimedPromotion_WhoseTargetIsSomethingElse_IsUnrecordedAndBlocksRequests()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");
        ClaimApproval(host, approvalId);
        var other = repo.MoveRef("dev");

        await host.Services.GetRequiredService<ExperimentService>().ReconcileOnStartupAsync(CancellationToken.None);

        var stored = host.Experiments.Get(experiment.Id)!;
        Assert.Equal(ExperimentStatus.Measured, stored.Status);
        Assert.Equal("promote_unrecorded", stored.Promotion.State);
        Assert.Equal(other, repo.Rev("dev"));
        using var again = await Promote(host, experiment.Id, "dev");
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("promote_unrecorded", (await Json(again)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Startup_ClaimedPromotion_WithTheApprovedTreeButOtherParents_IsUnrecorded()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var approvalId = await RequestPromote(host, experiment.Id, "dev");
        var pending = host.Experiments.Get(experiment.Id)!.Promotion;
        ClaimApproval(host, approvalId);

        // The approved tree, but not the merge of the candidate: only the pre-image is a parent.
        var impostor = repo.Git("commit-tree", pending.TreeId!, "-p", pending.TargetSha!, "-m", "same tree, other parents").Trim();
        repo.Git("update-ref", "refs/heads/dev", impostor, pending.TargetSha!);

        await host.Services.GetRequiredService<ExperimentService>().ReconcileOnStartupAsync(CancellationToken.None);

        var stored = host.Experiments.Get(experiment.Id)!;
        Assert.Equal(ExperimentStatus.Measured, stored.Status);
        Assert.Equal("promote_unrecorded", stored.Promotion.State);
        Assert.Null(stored.Promotion.PromotedCommit);
        Assert.Equal(impostor, repo.Rev("dev"));
    }

    [Fact]
    public async Task Startup_ClaimedRollback_WithTheApprovedTreeButOtherParents_IsUnrecorded()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var oldDev = repo.Rev("dev");
        var merge = await PromoteAsync(host, repo, experiment.Id, "dev");
        var approvalId = await RequestRollback(host, experiment.Id);
        var pending = host.Experiments.Get(experiment.Id)!.Promotion;
        ClaimApproval(host, approvalId);

        // The approved revert tree, but on top of the pre-promotion commit instead of the head the revert was approved on.
        var impostor = repo.Git("commit-tree", pending.TreeId!, "-p", oldDev, "-m", "same tree, other parent").Trim();
        repo.Git("update-ref", "refs/heads/dev", impostor, merge);

        await host.Services.GetRequiredService<ExperimentService>().ReconcileOnStartupAsync(CancellationToken.None);

        var stored = host.Experiments.Get(experiment.Id)!;
        Assert.Equal(ExperimentStatus.Promoted, stored.Status);
        Assert.Equal("rollback_unrecorded", stored.Promotion.State);
        Assert.Null(stored.Promotion.RollbackCommit);
        Assert.Equal(impostor, repo.Rev("dev"));
    }

    [Fact]
    public async Task Startup_ClaimedRollback_WhoseRevertCommitIsOnTheTarget_IsRecordedAsRolledBack()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var merge = await PromoteAsync(host, repo, experiment.Id, "dev");
        var approvalId = await RequestRollback(host, experiment.Id);
        var pending = host.Experiments.Get(experiment.Id)!.Promotion;
        ClaimApproval(host, approvalId);
        var revert = repo.Git("commit-tree", pending.TreeId!, "-p", merge, "-m", "revert made before the crash").Trim();
        repo.Git("update-ref", "refs/heads/dev", revert, merge);

        await host.Services.GetRequiredService<ExperimentService>().ReconcileOnStartupAsync(CancellationToken.None);

        var stored = host.Experiments.Get(experiment.Id)!;
        Assert.Equal(ExperimentStatus.RolledBack, stored.Status);
        Assert.Equal(revert, stored.Promotion.RollbackCommit);
        Assert.Equal(merge, stored.Promotion.PromotedCommit);
    }

    [Fact]
    public async Task Startup_ClaimedRollback_PreImageIsFailed_AndAnythingElseIsUnrecorded()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var merge = await PromoteAsync(host, repo, experiment.Id, "dev");
        var approvalId = await RequestRollback(host, experiment.Id);
        ClaimApproval(host, approvalId);

        await host.Services.GetRequiredService<ExperimentService>().ReconcileOnStartupAsync(CancellationToken.None);

        var failed = host.Experiments.Get(experiment.Id)!;
        Assert.Equal(ExperimentStatus.Promoted, failed.Status);
        Assert.Equal("rollback_failed", failed.Promotion.State);
        Assert.Equal("experiment_interrupted", failed.Promotion.ErrorCode);
        Assert.Equal(merge, repo.Rev("dev"));

        // A second experiment whose target ref moved to a commit that is not the approved revert.
        var repo2 = CreateRepo();
        await using var host2 = await StartAsync(repo2);
        var experiment2 = SeedMeasured(host2, repo2);
        var merge2 = await PromoteAsync(host2, repo2, experiment2.Id, "dev");
        var approvalId2 = await RequestRollback(host2, experiment2.Id);
        ClaimApproval(host2, approvalId2);
        var other = repo2.MoveRef("dev");

        await host2.Services.GetRequiredService<ExperimentService>().ReconcileOnStartupAsync(CancellationToken.None);

        var unrecorded = host2.Experiments.Get(experiment2.Id)!;
        Assert.Equal(ExperimentStatus.Promoted, unrecorded.Status);
        Assert.Equal("rollback_unrecorded", unrecorded.Promotion.State);
        Assert.Equal(merge2, unrecorded.Promotion.PromotedCommit);
        Assert.Equal(other, repo2.Rev("dev"));
    }

    // ------------------------------------------------------------------ request-time merge failures

    [Fact]
    public async Task Promote_RequestTimeMergeFailure_IsA409WithItsCode_Not500()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var record = new ExperimentRecord(ExperimentIds.New(), repo.TaskId, RepoId, repo.MainSha, "0123456789ab", ExperimentStatus.Sandbox, DateTimeOffset.UtcNow);
        Assert.True(host.Experiments.TryInsert(record));
        Assert.True(host.Experiments.TryTransition(record.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, Pair(), EligibleVerdict()));

        using var response = await Promote(host, record.Id, "dev");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("merge_failed", (await Json(response)).GetProperty("error").GetString());
        Assert.Empty(host.Approvals.ListPending());
    }

    // ------------------------------------------------------------------ helpers

    private static Task<HttpResponseMessage> Promote(Host host, string id, string target) =>
        host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/promote", new { target_branch = target }));

    private static Task<HttpResponseMessage> Rollback(Host host, string id) =>
        host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/rollback"));

    private static Task<HttpResponseMessage> Approve(Host host, string approvalId) =>
        host.SendAsync(host.Request(HttpMethod.Post, $"/v1/assistant/approvals/{approvalId}/approve"));

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static async Task<JsonElement> GetExperiment(Host host, string id)
    {
        using var response = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await Json(response)).GetProperty("experiment");
    }

    private static async Task<string> RequestPromote(Host host, string id, string target)
    {
        using var response = await Promote(host, id, target);
        var body = await Json(response);
        Assert.True(response.StatusCode == HttpStatusCode.Accepted, body.ToString());
        return body.GetProperty("approval_id").GetString()!;
    }

    private static async Task<string> RequestRollback(Host host, string id)
    {
        using var response = await Rollback(host, id);
        var body = await Json(response);
        Assert.True(response.StatusCode == HttpStatusCode.Accepted, body.ToString());
        return body.GetProperty("approval_id").GetString()!;
    }

    /// <summary>Requests and approves a promotion; returns the merge commit now at the head of <paramref name="target"/>.</summary>
    private static async Task<string> PromoteAsync(Host host, Repo repo, string id, string target)
    {
        var approvalId = await RequestPromote(host, id, target);
        using var approve = await Approve(host, approvalId);
        var body = await Json(approve);
        Assert.True(body.GetProperty("result").GetProperty("promoted").GetBoolean(), body.ToString());
        return repo.Rev(target);
    }

    private static void AssertPromoteFailed(Host host, string id, string code)
    {
        var stored = host.Experiments.Get(id)!;
        Assert.Equal(ExperimentStatus.Measured, stored.Status);
        Assert.Equal("promote_failed", stored.Promotion.State);
        Assert.Equal(code, stored.Promotion.ErrorCode);
        Assert.Null(stored.Promotion.PromotedCommit);
    }

    /// <summary>The approval layer claimed the approval (Pending to Approved) and the process died before the handler finished.</summary>
    private static void ClaimApproval(Host host, string approvalId) =>
        Assert.True(host.Services.GetRequiredService<ApprovalStore>().TryTransitionState(approvalId, ApprovalState.Pending, ApprovalState.Approved));

    private static ExperimentMeasurementPair Pair() =>
        new(
            new ExperimentMeasurement([new ExperimentGateCheck("unit-tests", "passed", 0, 12)], [new ExperimentBenchmark("core.policy.deny-dangerous", null, "pass", null, null, null)]),
            new ExperimentMeasurement([new ExperimentGateCheck("unit-tests", "passed", 0, 9)], [new ExperimentBenchmark("core.policy.deny-dangerous", null, "pass", "latency", 3.5, "ms")]));

    private static ExperimentVerdict EligibleVerdict() =>
        new(true, [ExperimentVerdict.OwnerReviewRequired], [], []);

    private static ExperimentVerdict BlockedVerdict() =>
        new(false, ["gate_check_not_passed:unit-tests", ExperimentVerdict.OwnerReviewRequired], [], []);

    private static ExperimentRecord SeedMeasured(Host host, Repo repo, bool eligible = true)
    {
        var record = new ExperimentRecord(ExperimentIds.New(), repo.TaskId, RepoId, repo.MainSha, repo.RzSha, ExperimentStatus.Sandbox, DateTimeOffset.UtcNow);
        Assert.True(host.Experiments.TryInsert(record));
        Assert.True(host.Experiments.TryTransition(record.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, Pair(), eligible ? EligibleVerdict() : BlockedVerdict()));
        return host.Experiments.Get(record.Id)!;
    }

    private async Task<Host> StartAsync(Repo repo, TimeSpan? approvalTtl = null, bool flaky = false)
    {
        var gate = new SwitchGate();
        FlakyStore? flakyStore = null;
        var resolver = new FixedResolver(new SourceRepositoryResolution(null, RepoId, repo.Src, Path.Combine(repo.Src, ".git"), repo.Rev("main")));
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: Path.Combine(_root, "data"),
            portOverride: 0,
            configureServices: services =>
            {
                services.AddSingleton(new CodingTaskRuntimeOptions { IsPlatformSupported = () => true, ApprovalTtl = approvalTtl ?? TimeSpan.FromHours(24) });
                foreach (var worker in services
                    .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(CodingTaskWorker))
                    .ToList())
                {
                    services.Remove(worker);
                }

                if (flaky)
                {
                    foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IExperimentStore)).ToList())
                    {
                        services.Remove(descriptor);
                    }

                    services.AddSingleton<IExperimentStore>(sp => flakyStore = new FlakyStore(new SqliteExperimentStore(sp.GetRequiredService<AssistantDataPaths>())));
                }

                services.AddSingleton<ICodingTaskGate>(gate);
                services.AddSingleton<ICodingTaskSourceRepositoryResolver>(resolver);
                services.AddSingleton<ICodingAgentProcessExecutor>(new FakeCodingAgentProcessExecutor());
            });
        await app.StartAsync();

        // The worker (which creates the coding work root at startup) is removed above; the merge plumbing expects the root to exist.
        Directory.CreateDirectory(app.Services.GetRequiredService<CodingTaskPaths>().Root);
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new Host(app, new Uri(address), token, gate, flakyStore);
    }

    /// <summary>
    /// A temp repository: <c>main</c> (base), <c>dev</c> (edits the last line of edit.txt, adds dev-new.txt), <c>clash</c> (edits the
    /// first line of edit.txt like the task branch does, so it conflicts), <c>work</c> = the owner's checked-out branch, and
    /// <c>rz/&lt;taskId&gt;</c> (edits the first line of edit.txt, adds rz-new.txt).
    /// Each test gets its OWN copy (work tree and .git) of the class template <see cref="RepoTemplate"/>: only the ~20 git commands
    /// that build the history are shared; every promotion, rollback and assertion still runs real git on the private copy.
    /// </summary>
    private Repo CreateRepo()
    {
        var src = Path.Combine(_root, "src-" + Guid.NewGuid().ToString("n")[..6]);
        TestDirectories.CopyRecursive(_template.Src, src);
        var repo = new Repo(_root, src, CodingTaskIds.New()) { MainSha = _template.MainSha, RzSha = _template.RzSha };

        // A fresh task id per repository, as before the template: experiments are keyed by task, and one test may create two repos.
        repo.Git("branch", "-m", "rz/" + _template.TaskId, "rz/" + repo.TaskId);

        // The copied index holds the template's stat data (times, inode): refresh it so the copy is as clean as the template.
        repo.Git("update-index", "-q", "--refresh");
        return repo;
    }

    /// <summary>The template repository of <see cref="CreateRepo"/>, built once per test class and never handed to a host.</summary>
    public sealed class RepoTemplate : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-assistant-promote-template-" + Guid.NewGuid().ToString("n"));

        public RepoTemplate()
        {
            var src = Path.Combine(_root, "src");
            Directory.CreateDirectory(src);
            var repo = new Repo(_root, src, CodingTaskIds.New());
            BuildHistory(repo);
            Src = src;
            TaskId = repo.TaskId;
            MainSha = repo.MainSha;
            RzSha = repo.RzSha;
        }

        public string Src { get; }

        public string TaskId { get; }

        public string MainSha { get; }

        public string RzSha { get; }

        public void Dispose() => TestDirectories.DeleteRecursive(_root);
    }

    private static void BuildHistory(Repo repo)
    {
        var id = repo.TaskId;
        repo.Git("init", "-b", "main");
        repo.Git("config", "user.email", "owner@example.com");
        repo.Git("config", "user.name", "Owner");
        repo.Git("config", "commit.gpgsign", "false");
        repo.Git("config", "core.autocrlf", "false");

        repo.Write("base.txt", "base\n");
        repo.Write("other.txt", "other\n");
        repo.Write("edit.txt", string.Concat(Enumerable.Range(1, 10).Select(i => $"line{i}\n")));
        repo.Git("add", "-A");
        repo.Git("commit", "-m", "base");
        repo.MainSha = repo.Rev("main");

        repo.Git("checkout", "-b", "rz/" + id);
        repo.Write("edit.txt", "rz-first\n" + string.Concat(Enumerable.Range(2, 9).Select(i => $"line{i}\n")));
        repo.Write("rz-new.txt", "rz\n");
        repo.Git("add", "-A");
        repo.Git("commit", "-m", "rz change");
        repo.RzSha = repo.Rev("rz/" + id);

        repo.Git("checkout", "-b", "dev", "main");
        repo.Write("edit.txt", string.Concat(Enumerable.Range(1, 9).Select(i => $"line{i}\n")) + "dev-last\n");
        repo.Write("dev-new.txt", "dev\n");
        repo.Git("add", "-A");
        repo.Git("commit", "-m", "dev change");

        repo.Git("checkout", "-b", "clash", "main");
        repo.Write("edit.txt", "clash-first\n" + string.Concat(Enumerable.Range(2, 9).Select(i => $"line{i}\n")));
        repo.Git("add", "-A");
        repo.Git("commit", "-m", "clash change");

        repo.Git("checkout", "-b", "work", "main");
    }

    private sealed class Repo(string root, string src, string taskId)
    {
        public string Root { get; } = root;

        public string Src { get; } = src;

        public string TaskId { get; } = taskId;

        public string MainSha { get; set; } = "";

        public string RzSha { get; set; } = "";

        public string Rev(string name) => Git("rev-parse", "--verify", "refs/heads/" + name).Trim();

        public IReadOnlyList<string> Parents(string commit) =>
            Git("rev-list", "--parents", "-n", "1", commit).Trim().Split(' ').Skip(1).ToArray();

        public void Write(string relative, string content) => File.WriteAllText(Path.Combine(Src, relative), content, new UTF8Encoding(false));

        public bool Exists(string commit, string path) =>
            Git("ls-tree", "--name-only", commit, path).Trim().Length > 0;

        /// <summary>Moves <paramref name="branch"/> to a new commit (same tree, extra parent) without touching the checkout.</summary>
        public string MoveRef(string branch)
        {
            var current = Rev(branch);
            var commit = Git("commit-tree", current + "^{tree}", "-p", current, "-m", "moved").Trim();
            Git("update-ref", "refs/heads/" + branch, commit, current);
            return commit;
        }

        /// <summary>The owner's later work: a commit on <paramref name="branch"/> that writes one file (the checkout goes back to <c>work</c>).</summary>
        public string CommitOn(string branch, string path, string content)
        {
            Git("checkout", branch);
            Write(path, content);
            Git("add", "-A");
            Git("commit", "-m", "later work");
            var commit = Rev(branch);
            Git("checkout", "work");
            return commit;
        }

        /// <summary>An unstaged edit, a staged new file and an untracked file: state that a checkout/merge would disturb.</summary>
        public void MakeOwnerDirty()
        {
            Write("other.txt", "other, locally edited\n");
            Write("staged.txt", "staged\n");
            Git("add", "staged.txt");
            Write("untracked.txt", "untracked\n");
        }

        /// <summary>HEAD, status and every work tree file: what a checkout or merge would change.</summary>
        public string OwnerState()
        {
            var files = Directory.EnumerateFiles(Src, "*", SearchOption.AllDirectories)
                .Where(f => !f.StartsWith(Path.Combine(Src, ".git") + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .Select(f => Path.GetRelativePath(Src, f) + ":" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))));
            return string.Join('\n', Git("symbolic-ref", "HEAD").Trim(), Git("rev-parse", "HEAD").Trim(), Git("status", "--porcelain=v1", "--untracked-files=all"), string.Join('\n', files));
        }

        public string Git(params string[] args) => GitIn(Src, args);

        public string GitIn(string workingDirectory, params string[] args)
        {
            var psi = new ProcessStartInfo("git") { WorkingDirectory = workingDirectory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in args)
            {
                psi.ArgumentList.Add(a);
            }

            psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0)
            {
                throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
            }

            return stdout.GetAwaiter().GetResult();
        }
    }

    private sealed class SwitchGate : ICodingTaskGate
    {
        private int _calls;

        public string? Closed { get; set; }

        /// <summary>Called with the 1-based call number from now on; a non-null result closes the gate for that call only.</summary>
        public Func<int, string?>? Hook
        {
            get;
            set
            {
                Interlocked.Exchange(ref _calls, 0);
                field = value;
            }
        }

        public string? ClosedReason() => Hook?.Invoke(Interlocked.Increment(ref _calls)) ?? Closed;
    }

    /// <summary>
    /// The real store, except that a status move TO <see cref="FailTransitionsTo"/> throws (the next <see cref="FailuresLeft"/> calls,
    /// all of them by default): the ref has moved when the host calls it, so this is "the store fails after the merge".
    /// </summary>
    private sealed class FlakyStore(IExperimentStore inner) : IExperimentStore
    {
        public ExperimentStatus? FailTransitionsTo { get; set; }

        public int FailuresLeft { get; set; } = int.MaxValue;

        public int TransitionAttempts { get; private set; }

        public bool TryInsert(ExperimentRecord experiment) => inner.TryInsert(experiment);

        public ExperimentRecord? Get(string id) => inner.Get(id);

        public IReadOnlyList<ExperimentRecord> List(int limit) => inner.List(limit);

        public bool TryTransition(
            string id, ExperimentStatus from, ExperimentStatus to, ExperimentMeasurementPair? measurement = null, ExperimentVerdict? verdict = null,
            ExperimentPromotion? promotion = null)
        {
            if (to == FailTransitionsTo)
            {
                TransitionAttempts++;
                if (FailuresLeft > 0)
                {
                    FailuresLeft--;
                    throw new InvalidOperationException("The store is unavailable.");
                }
            }

            return inner.TryTransition(id, from, to, measurement, verdict, promotion);
        }

        public bool TryUpdatePromotion(string id, ExperimentStatus status, ExperimentPromotion expected, ExperimentPromotion next) =>
            inner.TryUpdatePromotion(id, status, expected, next);

        public IReadOnlyList<ExperimentRecord> ListPendingPromotions() => inner.ListPendingPromotions();

        public bool TryBeginMeasure(string id) => inner.TryBeginMeasure(id);

        public bool TryEndMeasure(string id, string errorCode) => inner.TryEndMeasure(id, errorCode);

        public int InterruptMeasuring() => inner.InterruptMeasuring();
    }

    private sealed class FixedResolver(SourceRepositoryResolution result) : ICodingTaskSourceRepositoryResolver
    {
        public SourceRepositoryResolution Resolve() => result;
    }

    private sealed class Host : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly string _token;

        public Host(WebApplication app, Uri baseAddress, string token, SwitchGate gate, FlakyStore? store)
        {
            _app = app;
            Store = store;
            _token = token;
            Gate = gate;
            Client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public HttpClient Client { get; }

        public SwitchGate Gate { get; }

        /// <summary>The failing store wrapper, when the host was started with <c>flaky: true</c>.</summary>
        public FlakyStore? Store { get; }

        public IServiceProvider Services => _app.Services;

        public IExperimentStore Experiments => _app.Services.GetRequiredService<IExperimentStore>();

        public ApprovalsService Approvals => _app.Services.GetRequiredService<ApprovalsService>();

        public IReadOnlyList<AuditRecord> Audit() => _app.Services.GetRequiredService<AuditLedger>().ReadAll();

        public HttpRequestMessage Request(HttpMethod method, string path, object? json = null, string? origin = "owner_command", bool bearer = true)
        {
            var request = new HttpRequestMessage(method, path);
            if (bearer)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            }

            if (origin is not null)
            {
                request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
                request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            }

            if (json is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(json), Encoding.UTF8, "application/json");
            }

            return request;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            return await Client.SendAsync(request, cts.Token);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
