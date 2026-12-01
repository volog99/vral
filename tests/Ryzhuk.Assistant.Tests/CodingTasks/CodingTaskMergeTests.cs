using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-011b: the local merge of <c>rz/&lt;id&gt;</c> into an owner-chosen branch, end to end on an in-process Kestrel host and
/// REAL temporary git repositories (no network, no real repository). The merge is requested through
/// <c>POST /coding-tasks/{id}/merge</c> and executed only by the real <c>/approvals/{id}/approve</c> endpoint.
/// </summary>
[Trait("Category", "Slow")]
public sealed partial class CodingTaskMergeTests : IDisposable, IClassFixture<CodingTaskMergeTests.RepoTemplate>
{
    private const string Route = "/v1/assistant/coding-tasks";
    private const string RepoId = "ryzhuk-assistant";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-assistant-merge-" + Guid.NewGuid().ToString("n"));
    private readonly RepoTemplate _template;

    public CodingTaskMergeTests(RepoTemplate template)
    {
        _template = template;
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_root);
        TestDirectories.DeleteRecursive(Path.Combine(_root, "data") + "-work");
    }

    // ------------------------------------------------------------------ the flow

    [Fact]
    public async Task CleanMerge_EndToEnd_MovesOnlyTheTargetRefAndLeavesTheOwnerCheckoutUntouched()
    {
        var repo = CreateRepo();
        repo.MakeOwnerDirty();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        var oldDev = repo.Rev("dev");
        var before = repo.Snapshot();

        using var request = await Merge(host, id, "dev");
        var requested = await Json(request);
        Assert.True(request.StatusCode == HttpStatusCode.Accepted, requested.ToString());
        var approvalId = requested.GetProperty("approval_id").GetString()!;
        Assert.Equal("pending_approval", requested.GetProperty("task").GetProperty("merge_state").GetString());
        Assert.Equal(oldDev, repo.Rev("dev"));
        Assert.Equal(before, repo.Snapshot());

        // The list view (what the panel renders) carries the merge state and the approval to answer.
        using var list = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        using var listDocument = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        var item = listDocument.RootElement.EnumerateArray().Single(e => e.GetProperty("id").GetString() == id);
        Assert.Equal("pending_approval", item.GetProperty("merge_state").GetString());
        Assert.Equal("dev", item.GetProperty("merge_target").GetString());
        Assert.Equal(approvalId, item.GetProperty("merge_approval_id").GetString());

        using var approve = await Approve(host, approvalId);
        var approved = await Json(approve);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        Assert.True(approved.GetProperty("result").GetProperty("merged").GetBoolean());

        var merged = repo.Rev("dev");
        Assert.NotEqual(oldDev, merged);
        Assert.Equal([oldDev, repo.RzSha], repo.Parents(merged));
        Assert.Contains("rz(" + repo.TaskId + "): merge into dev", repo.Git("log", "-1", "--format=%B", merged), StringComparison.Ordinal);
        Assert.Contains("Approved-Merge: " + approvalId, repo.Git("log", "-1", "--format=%B", merged), StringComparison.Ordinal);
        Assert.Equal("Ryzhuk Assistant", repo.Git("log", "-1", "--format=%an", merged).Trim());
        Assert.Equal(repo.Git("merge-tree", "--write-tree", oldDev, repo.RzSha).Trim(), repo.Git("rev-parse", merged + "^{tree}").Trim());

        var edit = repo.Git("show", merged + ":edit.txt");
        Assert.StartsWith("rz-first\n", edit.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.EndsWith("dev-last\n", edit.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Equal("rz\n", repo.Git("show", merged + ":rz-new.txt").ReplaceLineEndings("\n"));
        Assert.Equal("dev\n", repo.Git("show", merged + ":dev-new.txt").ReplaceLineEndings("\n"));

        // The owner's HEAD (on another branch), index, work tree, status and HEAD reflog are byte-identical.
        Assert.Equal(before, repo.Snapshot());

        using var detail = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));
        var task = (await Json(detail)).GetProperty("task");
        Assert.Equal("adopted", task.GetProperty("status").GetString());
        Assert.Equal("merged", task.GetProperty("merge_state").GetString());
        Assert.Equal("dev", task.GetProperty("merge_target").GetString());
        Assert.Equal(merged, task.GetProperty("merge_commit_sha").GetString());

        var audit = host.Audit().Select(a => a.Action).ToList();
        Assert.Contains("coding_task.merge_requested", audit);
        Assert.Contains("coding_task.merge_approved", audit);
        Assert.Contains("coding_task.merged", audit);
        Assert.True(audit.IndexOf("coding_task.merge_approved") < audit.IndexOf("coding_task.merged"));
    }

    [Fact]
    public async Task WithoutApproval_TheTargetNeverMoves_AndDeniedLeavesItUnchanged()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        var oldDev = repo.Rev("dev");
        var refsBefore = repo.Git("for-each-ref", "--format=%(refname) %(objectname)");

        using var request = await Merge(host, id, "dev");
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;

        Assert.Equal(oldDev, repo.Rev("dev"));
        Assert.Equal(refsBefore, repo.Git("for-each-ref", "--format=%(refname) %(objectname)"));
        Assert.Single(host.Approvals.ListPending(), a => a.Id == approvalId);

        // A second request while the approval is pending is refused.
        using var again = await Merge(host, id, "dev");
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        using var deny = await host.SendAsync(host.Request(HttpMethod.Post, $"/v1/assistant/approvals/{approvalId}/deny"));
        Assert.Equal(HttpStatusCode.OK, deny.StatusCode);
        Assert.Equal(oldDev, repo.Rev("dev"));
        Assert.Equal(refsBefore, repo.Git("for-each-ref", "--format=%(refname) %(objectname)"));
        Assert.Equal("failed", host.Store.Get(id)!.Merge!.State);
        Assert.Equal("merge_denied", host.Store.Get(id)!.Merge!.Error);

        // The denied approval cannot be approved any more.
        using var late = await Approve(host, approvalId);
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal(oldDev, repo.Rev("dev"));
    }

    [Fact]
    public async Task Conflict_RecordsMergeConflictWithPaths_NoApproval_NoRefChange()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        var oldClash = repo.Rev("clash");
        var refsBefore = repo.Git("for-each-ref", "--format=%(refname) %(objectname)");

        using var response = await Merge(host, id, "clash");
        var body = await Json(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("merge_conflict", body.GetProperty("code").GetString());
        Assert.Empty(host.Approvals.ListPending());
        Assert.Equal(oldClash, repo.Rev("clash"));
        Assert.Equal(refsBefore, repo.Git("for-each-ref", "--format=%(refname) %(objectname)"));

        using var detail = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));
        var task = (await Json(detail)).GetProperty("task");
        Assert.Equal("merge_conflict", task.GetProperty("merge_state").GetString());
        Assert.Equal(["edit.txt"], task.GetProperty("merge_conflict_paths").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Contains("coding_task.merge_conflict", host.Audit().Select(a => a.Action));

        // After the conflict the owner may try another target.
        using var retry = await Merge(host, id, "dev");
        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
    }

    [Fact]
    public async Task TargetCheckedOutInTheMainWorktree_409_NothingChanges()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        var work = repo.Rev("work");

        using var response = await Merge(host, id, "work");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("merge_target_checked_out", (await Json(response)).GetProperty("code").GetString());
        Assert.Equal(work, repo.Rev("work"));
        Assert.Empty(host.Approvals.ListPending());
    }

    [Fact]
    public async Task TargetCheckedOutInALinkedWorktree_409_NothingChanges()
    {
        var repo = CreateRepo();
        var linked = Path.Combine(_root, "linked");
        repo.Git("worktree", "add", linked, "dev");
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        var dev = repo.Rev("dev");

        using var response = await Merge(host, id, "dev");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("merge_target_checked_out", (await Json(response)).GetProperty("code").GetString());
        Assert.Equal(dev, repo.Rev("dev"));
        Assert.Empty(host.Approvals.ListPending());
    }

    [Fact]
    public async Task TargetCheckedOutAfterTheRequest_TheApprovalDoesNotMerge()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        using var request = await Merge(host, id, "dev");
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;
        var dev = repo.Rev("dev");

        repo.Git("worktree", "add", Path.Combine(_root, "linked"), "dev");
        using var approve = await Approve(host, approvalId);

        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var result = (await Json(approve)).GetProperty("result");
        Assert.False(result.GetProperty("merged").GetBoolean());
        Assert.Equal("merge_target_checked_out", result.GetProperty("code").GetString());
        Assert.Equal(dev, repo.Rev("dev"));
        Assert.Contains("coding_task.merge_blocked", host.Audit().Select(a => a.Action));
    }

    [Fact]
    public async Task InvalidTargetNames_400_NoEchoNoApproval()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        string[] names =
        [
            "rz/x", "RZ/x", "-x", "--force", "a..b", "refs/heads/dev", "", "has space", "ctlchar", "tab	char", "dev.lock", "HEAD", "no-such-branch",
        ];

        foreach (var name in names)
        {
            using var response = await Merge(host, id, name);
            var text = await response.Content.ReadAsStringAsync();

            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"'{name}' gave {response.StatusCode}");
            Assert.Contains("merge_target_invalid", text, StringComparison.Ordinal);
            if (name.Length > 0)
            {
                Assert.DoesNotContain(name, text, StringComparison.Ordinal);
            }
        }

        Assert.Empty(host.Approvals.ListPending());
        Assert.Equal("none", host.Store.Get(id)!.Merge?.State ?? "none");
    }

    [Fact]
    public async Task TargetThatIsASymbolicRef_400()
    {
        var repo = CreateRepo();
        repo.Git("symbolic-ref", "refs/heads/alias", "refs/heads/dev");
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        var dev = repo.Rev("dev");

        using var response = await Merge(host, id, "alias");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(dev, repo.Rev("dev"));
    }

    [Fact]
    public async Task MissingOrMalformedBody_400()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);

        using var none = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/merge"));
        using var wrongType = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/merge", new { target_branch = 5 }));
        using var other = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/merge", new { branch = "dev" }));

        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrongType.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, other.StatusCode);
        Assert.Empty(host.Approvals.ListPending());
    }

    [Fact]
    public async Task NotOwnerCommand_403_NoBearer_401()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);

        using var untrusted = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/merge", new { target_branch = "dev" }, origin: "untrusted_content"));
        using var anonymous = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/merge", new { target_branch = "dev" }, bearer: false));

        Assert.Equal(HttpStatusCode.Forbidden, untrusted.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Empty(host.Approvals.ListPending());
    }

    [Fact]
    public async Task UnknownTask_404_AndNotAdoptedTask_409()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var notAdopted = SeedAdopted(host, repo, adopted: false);

        using var unknown = await Merge(host, "ct-000000000000", "dev");
        using var early = await Merge(host, notAdopted, "dev");

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Empty(host.Approvals.ListPending());
    }

    [Fact]
    public async Task TaskBranchMovedBeforeTheRequest_409_MergeSourceMoved()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        repo.MoveRef("rz/" + repo.TaskId);

        using var response = await Merge(host, id, "dev");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("merge_source_moved", (await Json(response)).GetProperty("code").GetString());
        Assert.Empty(host.Approvals.ListPending());
    }

    [Fact]
    public async Task TaskBranchMovedAfterTheRequest_TheApprovalDoesNotMerge()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        using var request = await Merge(host, id, "dev");
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;
        var dev = repo.Rev("dev");

        repo.MoveRef("rz/" + repo.TaskId);
        using var approve = await Approve(host, approvalId);

        var result = (await Json(approve)).GetProperty("result");
        Assert.False(result.GetProperty("merged").GetBoolean());
        Assert.Equal("merge_source_moved", result.GetProperty("code").GetString());
        Assert.Equal(dev, repo.Rev("dev"));
        Assert.Equal("failed", host.Store.Get(id)!.Merge!.State);
    }

    [Fact]
    public async Task TargetMovedBetweenRequestAndApprove_NotMerged_StaleRecorded()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        using var request = await Merge(host, id, "dev");
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;

        var moved = repo.MoveRef("dev");
        using var approve = await Approve(host, approvalId);

        var result = (await Json(approve)).GetProperty("result");
        Assert.False(result.GetProperty("merged").GetBoolean());
        Assert.Equal("merge_target_moved", result.GetProperty("code").GetString());
        Assert.Equal(moved, repo.Rev("dev"));
        Assert.Equal("merge_target_moved", host.Store.Get(id)!.Merge!.Error);
        Assert.Contains("coding_task.merge_blocked", host.Audit().Select(a => a.Action));
    }

    [Fact]
    public async Task ReplayedApprove_DoesNotMergeTwice()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        using var request = await Merge(host, id, "dev");
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;

        using var first = await Approve(host, approvalId);
        var afterFirst = repo.Rev("dev");
        using var second = await Approve(host, approvalId);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(afterFirst, repo.Rev("dev"));
        Assert.Equal("1", repo.Git("rev-list", "--merges", "--count", "dev").Trim());

        // A merged branch cannot be merged again.
        using var again = await Merge(host, id, "main");
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task ConcurrentApproves_MergeExactlyOnce()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        using var request = await Merge(host, id, "dev");
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Approve(host, approvalId)));
        try
        {
            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
            Assert.Equal("1", repo.Git("rev-list", "--merges", "--count", "dev").Trim());
            Assert.Equal(1, host.Audit().Count(a => a.Action == "coding_task.merged"));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task EmergencyStopAtExecution_BlocksTheMergeAndIsAudited()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        using var request = await Merge(host, id, "dev");
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;
        var dev = repo.Rev("dev");

        host.Gate.Closed = "emergency_stop";
        using var approve = await Approve(host, approvalId);

        var result = (await Json(approve)).GetProperty("result");
        Assert.False(result.GetProperty("merged").GetBoolean());
        Assert.Equal("emergency_stop", result.GetProperty("code").GetString());
        Assert.Equal(dev, repo.Rev("dev"));
        var blocked = Assert.Single(host.Audit(), a => a.Action == "coding_task.merge_blocked");
        Assert.Equal("emergency_stop", blocked.Reason);
        Assert.DoesNotContain(host.Audit(), a => a.Action is "coding_task.merge_approved" or "coding_task.merged");
    }

    [Fact]
    public async Task EmergencyStopAtRequest_NoApprovalIsCreated()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        host.Gate.Closed = "emergency_stop";

        using var response = await Merge(host, id, "dev");

        Assert.False(response.IsSuccessStatusCode);
        Assert.Empty(host.Approvals.ListPending());
    }

    private static string RealSafeModeGateReason()
    {
        var gate = new CodingTaskGate(new CapabilityEmergencyStop(), () => new AssistantStatusDto { State = AssistantState.Online, AutonomyMode = AutonomyMode.SafeMode });
        return gate.ClosedReason() ?? "gate_open";
    }

    [Fact]
    public async Task RecoverySafeModeAtExecution_BlocksTheApprovedMerge()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        using var request = await Merge(host, id, "dev");
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;
        var dev = repo.Rev("dev");

        host.Gate.Closed = RealSafeModeGateReason();
        using var approve = await Approve(host, approvalId);

        var result = (await Json(approve)).GetProperty("result");
        Assert.False(result.GetProperty("merged").GetBoolean());
        Assert.Equal("safe_mode_active", result.GetProperty("code").GetString());
        Assert.Equal(dev, repo.Rev("dev"));
        Assert.DoesNotContain(host.Audit(), a => a.Action is "coding_task.merge_approved" or "coding_task.merged");
    }

    [Fact]
    public async Task RecoverySafeModeAtRequest_NoApprovalIsCreated_AndTheCodeIsMapped()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        host.Gate.Closed = RealSafeModeGateReason();

        using var response = await Merge(host, id, "dev");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("safe_mode_active", (await Json(response)).GetProperty("code").GetString());
        Assert.Empty(host.Approvals.ListPending());
    }

    // ------------------------------------------------------------------ nothing from the repositories executes

    /// <summary>Marker-writing driver command: it would leave a file behind if git ever ran it.</summary>
    private static string DriverCommand(string marker) => $"echo hit > \"{marker.Replace('\\', '/')}\" #";

    [Theory]
    [InlineData("dev")]
    [InlineData("rz")]
    public async Task ConfiguredMergeDriver_WithAnAttributeInEitherTree_IsRefusedAndNeverRuns(string side)
    {
        var repo = CreateRepo(side, ".gitattributes", "edit.txt merge=evil\n");
        var marker = Path.Combine(repo.Root, "marker-driver");
        repo.Git("config", "merge.evil.driver", DriverCommand(marker));

        await AssertDriverRefused(repo, marker);
    }

    [Fact]
    public async Task ConfiguredMergeDriver_SelectedByInfoAttributes_IsRefusedAndNeverRuns()
    {
        var repo = CreateRepo();
        var marker = Path.Combine(repo.Root, "marker-driver");
        repo.Git("config", "merge.evil.driver", DriverCommand(marker));
        Directory.CreateDirectory(Path.Combine(repo.Src, ".git", "info"));
        File.WriteAllText(Path.Combine(repo.Src, ".git", "info", "attributes"), "edit.txt merge=evil\n");

        await AssertDriverRefused(repo, marker);
    }

    [Fact]
    public async Task ConfiguredMergeDriver_SelectedByMergeDefault_IsRefusedAndNeverRuns()
    {
        var repo = CreateRepo();
        var marker = Path.Combine(repo.Root, "marker-driver");
        repo.Git("config", "merge.evil.driver", DriverCommand(marker));
        repo.Git("config", "merge.default", "evil");

        await AssertDriverRefused(repo, marker);
    }

    [Fact]
    public async Task MergeDriverAddedAfterTheRequest_TheApprovalDoesNotMergeAndNeverRunsIt()
    {
        var repo = CreateRepo();
        var marker = Path.Combine(repo.Root, "marker-driver");
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        using var request = await Merge(host, id, "dev");
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;
        var dev = repo.Rev("dev");

        repo.Git("config", "merge.evil.driver", DriverCommand(marker));
        repo.Git("config", "merge.default", "evil");
        using var approve = await Approve(host, approvalId);

        var result = (await Json(approve)).GetProperty("result");
        Assert.False(result.GetProperty("merged").GetBoolean());
        Assert.Equal("merge_driver_configured", result.GetProperty("code").GetString());
        Assert.False(File.Exists(marker), "The merge driver ran.");
        Assert.Equal(dev, repo.Rev("dev"));
        Assert.Contains("coding_task.merge_blocked", host.Audit().Select(a => a.Action));
        Assert.DoesNotContain("evil", string.Join('\n', host.Audit().Select(a => a.Detail + a.Reason)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AttributeNamingAnUndefinedDriver_StillMergesWithoutRunningAnything()
    {
        var repo = CreateRepo("dev", ".gitattributes", "edit.txt merge=evil\n");
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);

        await MergeAndApprove(host, id, "dev", repo);
    }

    private async Task AssertDriverRefused(Repo repo, string marker)
    {
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        var dev = repo.Rev("dev");
        var refsBefore = repo.Git("for-each-ref", "--format=%(refname) %(objectname)");

        using var response = await Merge(host, id, "dev");
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("merge_driver_configured", text, StringComparison.Ordinal);
        Assert.DoesNotContain("evil", text, StringComparison.Ordinal);
        Assert.DoesNotContain("echo", text, StringComparison.Ordinal);
        Assert.False(File.Exists(marker), "The merge driver ran.");
        Assert.Equal(dev, repo.Rev("dev"));
        Assert.Equal(refsBefore, repo.Git("for-each-ref", "--format=%(refname) %(objectname)"));
        Assert.Empty(host.Approvals.ListPending());
        var blocked = Assert.Single(host.Audit(), a => a.Action == "coding_task.merge_blocked");
        Assert.Equal("merge_driver_configured", blocked.Reason);
        Assert.DoesNotContain("evil", blocked.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("echo", blocked.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OngoingRebaseOfTheTarget_InTheMainGitDir_409CheckedOut()
    {
        var repo = CreateRepo();
        var rebase = Path.Combine(repo.Src, ".git", "rebase-merge");
        Directory.CreateDirectory(rebase);
        File.WriteAllText(Path.Combine(rebase, "head-name"), "refs/heads/dev\n");
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        var dev = repo.Rev("dev");

        using var response = await Merge(host, id, "dev");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("merge_target_checked_out", (await Json(response)).GetProperty("code").GetString());
        Assert.Equal(dev, repo.Rev("dev"));

        // Another branch is unaffected by that rebase.
        using var other = await Merge(host, id, "main");
        Assert.Equal(HttpStatusCode.Accepted, other.StatusCode);
    }

    [Fact]
    public async Task OngoingRebaseOfTheTarget_InALinkedWorktree_409CheckedOut()
    {
        var repo = CreateRepo();
        var linked = Path.Combine(_root, "linked-detached");
        repo.Git("worktree", "add", "--detach", linked, "main");
        var rebase = Path.Combine(repo.Src, ".git", "worktrees", "linked-detached", "rebase-apply");
        Directory.CreateDirectory(rebase);
        File.WriteAllText(Path.Combine(rebase, "head-name"), "refs/heads/dev\n");
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        var dev = repo.Rev("dev");

        using var response = await Merge(host, id, "dev");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("merge_target_checked_out", (await Json(response)).GetProperty("code").GetString());
        Assert.Equal(dev, repo.Rev("dev"));
    }

    [Fact]
    public async Task EmergencyStopRaisedJustBeforeTheRefMoves_NoRefChange_Audited()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        using var request = await Merge(host, id, "dev");
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;
        var dev = repo.Rev("dev");

        // Calls during the approval: 1 before resolving the repository, 2 before the audit, 3 inside the merger right before update-ref.
        host.Gate.Hook = n => n == 3 ? "emergency_stop" : null;
        using var approve = await Approve(host, approvalId);

        var result = (await Json(approve)).GetProperty("result");
        Assert.False(result.GetProperty("merged").GetBoolean());
        Assert.Equal("emergency_stop", result.GetProperty("code").GetString());
        Assert.Equal(dev, repo.Rev("dev"));
        var audit = host.Audit().Select(a => a.Action).ToList();
        Assert.Contains("coding_task.merge_blocked", audit);
        Assert.DoesNotContain("coding_task.merged", audit);
    }

    [Fact]
    public async Task ExpirySweep_NeverSettlesAClaimedApproval_WhileTheMergeExecutes()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        using var request = await Merge(host, id, "dev");
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;
        var service = host.Service;

        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        host.Gate.Hook = n =>
        {
            if (n == 1)
            {
                entered.Set();
                release.Wait(TimeSpan.FromSeconds(30));
            }

            return null;
        };
        var approving = Approve(host, approvalId);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(30)), "The merge handler did not start.");

        // The approval is claimed (Approved) and the handler is running; a sweep far in the future must leave it alone.
        service.ExpireDue(DateTimeOffset.UtcNow.AddDays(30));
        Assert.Equal("pending_approval", host.Store.Get(id)!.Merge!.State);

        release.Set();
        using var approve = await approving;
        Assert.True((await Json(approve)).GetProperty("result").GetProperty("merged").GetBoolean());
        Assert.Equal("merged", host.Store.Get(id)!.Merge!.State);
        Assert.Equal("1", repo.Git("rev-list", "--merges", "--count", "dev").Trim());
    }

    [Fact]
    public async Task ExpirySweep_SettlesAPendingApprovalThatRanOut()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        using var request = await Merge(host, id, "dev");
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;

        host.Service.ExpireDue(DateTimeOffset.UtcNow.AddDays(30));

        Assert.Equal("failed", host.Store.Get(id)!.Merge!.State);
        Assert.Empty(host.Approvals.ListPending());
        using var late = await Approve(host, approvalId);
        Assert.NotEqual(HttpStatusCode.OK, late.StatusCode);
        Assert.Equal(repo.Rev("dev"), repo.Git("rev-parse", "dev").Trim());
    }

    [Fact]
    public async Task CleanFilterFromGitAttributes_OnEitherSide_NeverRuns()
    {
        foreach (var side in new[] { "dev", "rz" })
        {
            var repo = CreateRepo(side, ".gitattributes", "* filter=evil\n");
            var marker = Path.Combine(repo.Root, "marker-filter");
            repo.Git("config", "filter.evil.clean", $"echo hit > \"{marker.Replace('\\', '/')}\" #");
            repo.Git("config", "filter.evil.smudge", $"echo hit > \"{marker.Replace('\\', '/')}\" #");
            await using var host = await StartAsync(repo);
            var id = SeedAdopted(host, repo);

            await MergeAndApprove(host, id, "dev", repo);

            Assert.False(File.Exists(marker), $"A filter ran ({side} side).");
        }
    }

    [Fact]
    public async Task Hooks_InTheOwnerRepository_NeverRun()
    {
        var repo = CreateRepo();
        var marker = Path.Combine(repo.Root, "marker-hook");
        var script = "#!/bin/sh\necho hit >> \"" + marker.Replace('\\', '/') + "\"\n";
        var hooksDir = Path.Combine(repo.Src, ".git", "hooks");
        var elsewhere = Path.Combine(repo.Root, "other-hooks");
        Directory.CreateDirectory(elsewhere);
        foreach (var dir in new[] { hooksDir, elsewhere })
        {
            foreach (var hook in new[] { "reference-transaction", "pre-merge-commit", "post-merge", "pre-commit", "commit-msg", "post-commit", "pre-auto-gc" })
            {
                var path = Path.Combine(dir, hook);
                File.WriteAllText(path, script.ReplaceLineEndings("\n"), new UTF8Encoding(false));
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }
        }

        repo.Git("config", "core.hooksPath", elsewhere);
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);

        await MergeAndApprove(host, id, "dev", repo);

        Assert.False(File.Exists(marker), "A repository hook ran.");
    }

    // ------------------------------------------------------------------ unit level

    [Theory]
    [InlineData("dev", true)]
    [InlineData("main", true)]
    [InlineData("feature/x-1", true)]
    [InlineData("release/1.2.3", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("rz/x", false)]
    [InlineData("-x", false)]
    [InlineData("/a", false)]
    [InlineData("a/", false)]
    [InlineData(".a", false)]
    [InlineData("a.", false)]
    [InlineData("a//b", false)]
    [InlineData("a/.b", false)]
    [InlineData("x.lock", false)]
    [InlineData("a.lock/b", false)]
    [InlineData("@", false)]
    [InlineData("HEAD", false)]
    [InlineData("a@{b}", false)]
    [InlineData("a~b", false)]
    [InlineData("a^b", false)]
    [InlineData("a:b", false)]
    [InlineData("a?b", false)]
    [InlineData("a*b", false)]
    [InlineData("a[b", false)]
    [InlineData("a\\b", false)]
    [InlineData("café", false)]
    public void IsValidTargetBranch_FollowsTheNarrowAllowList(string? name, bool expected) =>
        Assert.Equal(expected, CodingTaskBranchMerger.IsValidTargetBranch(name));

    [Fact]
    public void IsValidTargetBranch_RejectsOverlongNames()
    {
        Assert.True(CodingTaskBranchMerger.IsValidTargetBranch(new string('a', 200)));
        Assert.False(CodingTaskBranchMerger.IsValidTargetBranch(new string('a', 201)));
    }

    [Fact]
    public void MergeHash_BindsEveryField()
    {
        var sha1 = new string('1', 40);
        var sha2 = new string('2', 40);
        var tree = new string('3', 40);
        var baseline = CodingTaskHashing.MergeHash("ct-aaaaaaaaaaaa", sha1, "dev", sha2, tree);

        Assert.Equal(baseline, CodingTaskHashing.MergeHash("ct-aaaaaaaaaaaa", sha1, "dev", sha2, tree));
        Assert.NotEqual(baseline, CodingTaskHashing.MergeHash("ct-bbbbbbbbbbbb", sha1, "dev", sha2, tree));
        Assert.NotEqual(baseline, CodingTaskHashing.MergeHash("ct-aaaaaaaaaaaa", sha2, "dev", sha2, tree));
        Assert.NotEqual(baseline, CodingTaskHashing.MergeHash("ct-aaaaaaaaaaaa", sha1, "main", sha2, tree));
        Assert.NotEqual(baseline, CodingTaskHashing.MergeHash("ct-aaaaaaaaaaaa", sha1, "dev", sha1, tree));
        Assert.NotEqual(baseline, CodingTaskHashing.MergeHash("ct-aaaaaaaaaaaa", sha1, "dev", sha2, sha1));
        // Field boundaries are framed: moving a character between two fields changes the hash.
        Assert.NotEqual(
            CodingTaskHashing.MergeHash("ct-aaaaaaaaaaaa", sha1, "de", sha2, tree),
            CodingTaskHashing.MergeHash("ct-aaaaaaaaaaaa", sha1, "d", sha2, tree));
    }

    [Fact]
    public async Task Store_MergeFieldsAreWriteOnceAndFollowTheStateMachine()
    {
        var repo = CreateRepo();
        await using var host = await StartAsync(repo);
        var id = SeedAdopted(host, repo);
        var sha = new string('9', 40);

        Assert.Equal("none", (await Json(await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}")))).GetProperty("task").GetProperty("merge_state").GetString());
        Assert.False(host.Store.TryUpdateMerge(id, "merged", new CodingTaskMerge("merged", "dev")));
        Assert.True(host.Store.TryUpdateMerge(id, "none", new CodingTaskMerge("pending_approval", "dev", sha, sha, "ap-1")));
        Assert.False(host.Store.TryUpdateMerge(id, "none", new CodingTaskMerge("pending_approval", "dev", sha, sha, "ap-2")));
        Assert.False(host.Store.TryUpdateMerge(id, "pending_approval", new CodingTaskMerge("merged", "dev", sha, sha, "ap-1", sha), "ap-other"));
        Assert.True(host.Store.TryUpdateMerge(id, "pending_approval", new CodingTaskMerge("merged", "dev", sha, sha, "ap-1", sha), "ap-1"));
        Assert.False(host.Store.TryUpdateMerge(id, "merged", new CodingTaskMerge("failed", "dev")));
        Assert.False(host.Store.TryUpdateMerge(id, "merged", new CodingTaskMerge("merged", "dev", sha, sha, "ap-1", new string('8', 40))));
        Assert.Equal(sha, host.Store.Get(id)!.Merge!.CommitSha);

        var notAdopted = SeedAdopted(host, repo, adopted: false);
        Assert.False(host.Store.TryUpdateMerge(notAdopted, "none", new CodingTaskMerge("merge_conflict", "dev")));
    }

    // ------------------------------------------------------------------ harness

    private async Task MergeAndApprove(Host host, string id, string target, Repo repo)
    {
        using var request = await Merge(host, id, target);
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        var approvalId = (await Json(request)).GetProperty("approval_id").GetString()!;
        using var approve = await Approve(host, approvalId);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        Assert.True((await Json(approve)).GetProperty("result").GetProperty("merged").GetBoolean(), "The merge was expected to complete.");
        Assert.Equal(2, repo.Parents(repo.Rev(target)).Count);
    }

    private static Task<HttpResponseMessage> Merge(Host host, string id, string target) =>
        host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/merge", new { target_branch = target }));

    private static Task<HttpResponseMessage> Approve(Host host, string approvalId) =>
        host.SendAsync(host.Request(HttpMethod.Post, $"/v1/assistant/approvals/{approvalId}/approve"));

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private string SeedAdopted(Host host, Repo repo, bool adopted = true)
    {
        var id = adopted ? repo.TaskId : CodingTaskIds.New();
        host.Store.Insert(CodingTaskRecord.CreatePending(
            id, "merge the branch please", RepoId, new string('a', 40), CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default, "approval-" + id, DateTimeOffset.UtcNow));
        var bytes = Encoding.UTF8.GetBytes("diff --git a/seed b/seed\n+seed\n");
        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        CodingTaskStatus[] path =
        [
            CodingTaskStatus.Queued, CodingTaskStatus.Preparing, CodingTaskStatus.Running, CodingTaskStatus.Collecting, CodingTaskStatus.Quarantined,
            .. adopted ? new[] { CodingTaskStatus.PromotionPending, CodingTaskStatus.Adopted } : [],
        ];
        var from = CodingTaskStatus.PendingApproval;
        foreach (var next in path)
        {
            var moved = host.Store.TryTransition(id, from, next, next switch
            {
                CodingTaskStatus.Quarantined => t => t with
                {
                    PatchSha256 = sha,
                    PatchBytes = bytes.Length,
                    FilesChanged = 1,
                    WriteTreeId = new string('b', 40),
                    SensitiveFlags = [],
                },
                CodingTaskStatus.Adopted => t => t with { CommitBranch = "rz/" + id, CommitSha = repo.RzSha },
                _ => null,
            });
            Assert.True(moved, $"Seeding {id}: {from} -> {next} refused.");
            from = next;
        }

        return id;
    }

    private async Task<Host> StartAsync(Repo repo)
    {
        var gate = new SwitchGate();
        var resolver = new FixedResolver(new SourceRepositoryResolution(null, RepoId, repo.Src, Path.Combine(repo.Src, ".git"), repo.Rev("main")));
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: Path.Combine(_root, "data"),
            portOverride: 0,
            configureServices: services =>
            {
                services.AddSingleton(new CodingTaskRuntimeOptions { IsPlatformSupported = () => true });
                foreach (var worker in services
                    .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(CodingTaskWorker))
                    .ToList())
                {
                    services.Remove(worker);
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
        return new Host(app, new Uri(address), token, gate);
    }

    /// <summary>
    /// A temp repository: <c>main</c> (base), <c>dev</c> (edits the last line of edit.txt, adds dev-new.txt), <c>clash</c> (edits the
    /// first line of edit.txt like the task branch does, so it conflicts), <c>work</c> = the owner's checked-out branch, and
    /// <c>rz/&lt;taskId&gt;</c> (edits the first line of edit.txt, adds rz-new.txt). Optionally one extra file is committed on the
    /// <c>dev</c> or the <c>rz</c> side (attribute files for the isolation tests).
    /// Without an extra file each test gets its OWN copy (work tree and .git) of the class template <see cref="RepoTemplate"/> with a
    /// fresh task id: only the ~20 git commands that build the history are shared; every merge and assertion still runs real git on
    /// the private copy. With an extra file the repository is built from scratch as before.
    /// </summary>
    private Repo CreateRepo(string? extraSide = null, string? extraPath = null, string? extraContent = null)
    {
        var src = Path.Combine(_root, "src-" + Guid.NewGuid().ToString("n")[..6]);
        if (extraSide is null)
        {
            TestDirectories.CopyRecursive(_template.Src, src);
            var copy = new Repo(_root, src, CodingTaskIds.New()) { RzSha = _template.RzSha };
            copy.Git("branch", "-m", "rz/" + _template.TaskId, "rz/" + copy.TaskId);

            // The copied index holds the template's stat data (times, inode): refresh it so the copy is as clean as the template.
            copy.Git("update-index", "-q", "--refresh");
            return copy;
        }

        Directory.CreateDirectory(src);
        var repo = new Repo(_root, src, CodingTaskIds.New());
        BuildHistory(repo, extraSide, extraPath, extraContent);
        return repo;
    }

    /// <summary>The template repository of <see cref="CreateRepo"/>, built once per test class and never handed to a host.</summary>
    public sealed class RepoTemplate : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-assistant-merge-template-" + Guid.NewGuid().ToString("n"));

        public RepoTemplate()
        {
            var src = Path.Combine(_root, "src");
            Directory.CreateDirectory(src);
            var repo = new Repo(_root, src, CodingTaskIds.New());
            BuildHistory(repo, null, null, null);
            Src = src;
            TaskId = repo.TaskId;
            RzSha = repo.RzSha;
        }

        public string Src { get; }

        public string TaskId { get; }

        public string RzSha { get; }

        public void Dispose() => TestDirectories.DeleteRecursive(_root);
    }

    private static void BuildHistory(Repo repo, string? extraSide, string? extraPath, string? extraContent)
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

        repo.Git("checkout", "-b", "rz/" + id);
        repo.Write("edit.txt", "rz-first\n" + string.Concat(Enumerable.Range(2, 9).Select(i => $"line{i}\n")));
        repo.Write("rz-new.txt", "rz\n");
        if (extraSide == "rz")
        {
            repo.Write(extraPath!, extraContent!);
        }

        repo.Git("add", "-A");
        repo.Git("commit", "-m", "rz change");
        repo.RzSha = repo.Rev("rz/" + id);

        repo.Git("checkout", "-b", "dev", "main");
        repo.Write("edit.txt", string.Concat(Enumerable.Range(1, 9).Select(i => $"line{i}\n")) + "dev-last\n");
        repo.Write("dev-new.txt", "dev\n");
        if (extraSide == "dev")
        {
            repo.Write(extraPath!, extraContent!);
        }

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

        public string RzSha { get; set; } = "";

        public string Rev(string name) => Git("rev-parse", "--verify", "refs/heads/" + name).Trim();

        public IReadOnlyList<string> Parents(string commit) =>
            Git("rev-list", "--parents", "-n", "1", commit).Trim().Split(' ').Skip(1).ToArray();

        public void Write(string relative, string content) => File.WriteAllText(Path.Combine(Src, relative), content, new UTF8Encoding(false));

        /// <summary>Moves <paramref name="branch"/> to a new commit (same tree, extra parent) without touching the checkout.</summary>
        public string MoveRef(string branch)
        {
            var current = Git("rev-parse", "--verify", "refs/heads/" + branch).Trim();
            var commit = Git("commit-tree", current + "^{tree}", "-p", current, "-m", "moved").Trim();
            Git("update-ref", "refs/heads/" + branch, commit, current);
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

        public OwnerSnapshot Snapshot()
        {
            var gitDir = Path.Combine(Src, ".git");
            var files = Directory.EnumerateFiles(Src, "*", SearchOption.AllDirectories)
                .Where(f => !f.StartsWith(gitDir + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .Select(f => Path.GetRelativePath(Src, f) + ":" + Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(f))));
            var headLog = Path.Combine(gitDir, "logs", "HEAD");
            return new OwnerSnapshot(
                Git("rev-parse", "HEAD").Trim(),
                Git("symbolic-ref", "HEAD").Trim(),
                Convert.ToBase64String(File.ReadAllBytes(Path.Combine(gitDir, "index"))),
                Git("status", "--porcelain=v1", "--untracked-files=all"),
                string.Join('\n', files),
                File.Exists(headLog) ? File.ReadAllText(headLog) : "");
        }

        public string Git(params string[] args)
        {
            var psi = new ProcessStartInfo("git") { WorkingDirectory = Src, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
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

    private sealed record OwnerSnapshot(string Head, string HeadRef, string IndexBase64, string Status, string WorkTree, string HeadReflog);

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

    private sealed class FixedResolver(SourceRepositoryResolution result) : ICodingTaskSourceRepositoryResolver
    {
        public SourceRepositoryResolution Resolve() => result;
    }

    private sealed class Host : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly string _token;

        public Host(WebApplication app, Uri baseAddress, string token, SwitchGate gate)
        {
            _app = app;
            _token = token;
            Gate = gate;
            Client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public HttpClient Client { get; }

        public SwitchGate Gate { get; }

        public ICodingTaskStore Store => _app.Services.GetRequiredService<ICodingTaskStore>();

        public CodingTaskService Service => _app.Services.GetRequiredService<CodingTaskService>();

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
