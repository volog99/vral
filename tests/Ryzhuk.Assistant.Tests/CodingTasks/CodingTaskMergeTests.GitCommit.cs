using System.Net;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>PERMREAL1F (criterion 2): the forward merge of a coding task checks <c>git_commit</c> through the production permission engine (PATCH /permissions) before the target ref moves.</summary>
public sealed partial class CodingTaskMergeTests
{
    private static async Task SetGitCommitAsync(Host host, bool on)
    {
        using var response = await host.SendAsync(host.Request(HttpMethod.Patch, "/v1/assistant/permissions", new Dictionary<string, object> { ["git_commit"] = new { state = on ? "on" : "off" } }));
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Forward_merge_leaves_target_unchanged_when_git_commit_off()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        using var request = await Merge(host, id, "dev");
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;
        var dev = repo.Rev("dev");
        var refs = repo.Git("for-each-ref", "--format=%(refname) %(objectname)");
        await SetGitCommitAsync(host, on: false);

        using var approve = await Approve(host, approvalId);

        var result = (await Json(approve)).GetProperty("result");
        Assert.False(result.GetProperty("merged").GetBoolean());
        Assert.Equal("git_commit_denied", result.GetProperty("code").GetString());
        Assert.Equal(dev, repo.Rev("dev"));
        Assert.Equal(refs, repo.Git("for-each-ref", "--format=%(refname) %(objectname)"));
        Assert.Equal("git_commit_denied", host.Store.Get(id)!.Merge!.Error);
        Assert.Contains(host.Audit(), a => a.Action == "permission.denied" && a.Capability == "git_commit");
        Assert.Equal("git_commit_denied", Assert.Single(host.Audit(), a => a.Action == "coding_task.merge_blocked").Reason);
        Assert.DoesNotContain(host.Audit(), a => a.Action == "coding_task.merged");
    }

    [Fact]
    public async Task Forward_merge_proceeds_when_git_commit_on_after_being_off_and_on_again()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        using var request = await Merge(host, id, "dev");
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;
        await SetGitCommitAsync(host, on: false);
        await SetGitCommitAsync(host, on: true);

        using var approve = await Approve(host, approvalId);

        Assert.True((await Json(approve)).GetProperty("result").GetProperty("merged").GetBoolean());
        Assert.Equal(2, repo.Parents(repo.Rev("dev")).Count);
        Assert.DoesNotContain(host.Audit(), a => a.Action == "permission.denied" && a.Capability == "git_commit");
    }
}
