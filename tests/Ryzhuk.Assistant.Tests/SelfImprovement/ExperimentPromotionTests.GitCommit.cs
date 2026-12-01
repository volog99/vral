using System.Net;
using Xunit;

namespace Ryzhuk.Assistant.Tests.SelfImprovement;

/// <summary>PERMREAL1F (criteria 2 and 3, D5): an experiment promotion (forward merge) asks <c>git_commit</c>; an approved rollback never does but the emergency stop still stops it.</summary>
public sealed partial class ExperimentPromotionTests
{
    private static async Task SetGitCommitAsync(Host host, bool on)
    {
        using var response = await host.SendAsync(host.Request(HttpMethod.Patch, "/v1/assistant/permissions", new Dictionary<string, object> { ["git_commit"] = new { state = on ? "on" : "off" } }));
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Experiment_promotion_leaves_target_unchanged_when_git_commit_off()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var dev = repo.Rev("dev");
        var approvalId = await RequestPromote(host, experiment.Id, "dev");
        await SetGitCommitAsync(host, on: false);

        using var approve = await Approve(host, approvalId);

        var result = (await Json(approve)).GetProperty("result");
        Assert.False(result.GetProperty("promoted").GetBoolean());
        Assert.Equal("git_commit_denied", result.GetProperty("code").GetString());
        Assert.Equal(dev, repo.Rev("dev"));
        AssertPromoteFailed(host, experiment.Id, "git_commit_denied");
        Assert.Contains(host.Audit(), a => a.Action == "permission.denied" && a.Capability == "git_commit");
    }

    [Fact]
    public async Task Approved_rollback_proceeds_with_git_commit_off_but_not_under_emergency_stop()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var merge = await PromoteAsync(host, repo, experiment.Id, "dev");
        var firstApproval = await RequestRollback(host, experiment.Id);
        await SetGitCommitAsync(host, on: false);

        host.Gate.Closed = "emergency_stop_active";
        using (var stop = await Approve(host, firstApproval))
        {
            var blocked = (await Json(stop)).GetProperty("result");
            Assert.False(blocked.GetProperty("rolled_back").GetBoolean());
            Assert.Equal("emergency_stop_active", blocked.GetProperty("code").GetString());
        }

        Assert.Equal(merge, repo.Rev("dev"));

        host.Gate.Closed = null; // the stop is lifted, git_commit stays off: the approved undo goes through (D5)
        var secondApproval = await RequestRollback(host, experiment.Id);
        using var approve = await Approve(host, secondApproval);

        Assert.True((await Json(approve)).GetProperty("result").GetProperty("rolled_back").GetBoolean());
        Assert.NotEqual(merge, repo.Rev("dev"));
        Assert.DoesNotContain(host.Audit(), a => a.Action == "permission.denied" && a.Capability == "git_commit");
    }

    [Fact]
    public async Task Approved_rollback_with_git_commit_off_moves_the_ref_and_declares_it_in_the_audit()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var experiment = SeedMeasured(host, repo);
        var merge = await PromoteAsync(host, repo, experiment.Id, "dev");
        var approvalId = await RequestRollback(host, experiment.Id);
        await SetGitCommitAsync(host, on: false);

        using var approve = await Approve(host, approvalId);

        Assert.True((await Json(approve)).GetProperty("result").GetProperty("rolled_back").GetBoolean());
        Assert.NotEqual(merge, repo.Rev("dev"));
        Assert.DoesNotContain(host.Audit(), a => a.Action == "permission.denied" && a.Capability == "git_commit");
        var declared = Assert.Single(host.Audit(), a => a.Action == "experiment.rollback_approved");
        Assert.Contains("git_commit_not_required_d5", declared.Detail, StringComparison.Ordinal);
    }
}
