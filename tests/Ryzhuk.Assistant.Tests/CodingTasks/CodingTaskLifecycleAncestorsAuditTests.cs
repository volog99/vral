using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Xunit;
using LocalProcessSandbox = Ryzhuk.Assistant.Tests.Broker.LocalProcessSandbox;
using TestDirectories = Ryzhuk.Assistant.Tests.TestDirectories;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>Patch ancestors, what the executor is given, audit/events/secrets and the policy and gate units.</summary>
[Trait("Category", "Slow")]
public sealed class CodingTaskLifecycleAncestorsAuditTests : CodingTaskLifecycleTestBase
{
    // ---------------------------------------------------------------- patch ancestors

    [SkippableFact]
    public async Task LinkedCodingTasksDirectory_PromotionRefused_PatchMissing()
    {
        using var h = new Harness();
        var quarantined = await h.RunToQuarantinedAsync();
        var root = h.TaskPaths.Root;
        var moved = Path.Combine(h.WorkRoot, "moved-coding-tasks");
        Directory.Move(root, moved);
        try
        {
            Directory.CreateSymbolicLink(root, moved);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Directory.Move(moved, root);
            Skip.If(true, "symbolic links are not available to this user");
        }

        // The patch is intact behind the link, but a linked ancestor redirects the whole subtree: never read.
        var result = h.Service.RequestPromotion(quarantined.Id);

        Assert.Equal("patch_missing", result.ErrorCode);
        Assert.Equal(CodingTaskStatus.Quarantined, h.Get(quarantined.Id).Status);
        Assert.Null(h.Get(quarantined.Id).PromotionApprovalId);
    }

    [SkippableFact]
    public void LinkedWorkDirectory_ReconcileOnStartup_DeletesNothingBehindTheLink()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var h = new Harness();
        var orphan = Path.Combine(h.TaskPaths.Root, "ct-aaaaaaaaaaaa");
        Directory.CreateDirectory(Path.Combine(orphan, "repo"));
        File.WriteAllText(Path.Combine(orphan, "repo", "marker.txt"), "must survive");
        var moved = LinkWorkDirectory(h);
        try
        {
            h.Service.ReconcileOnStartup();

            // An unlinked work directory would have lost this orphan (see ReconcileOnStartup_DeletesOrphans_...).
            Assert.True(File.Exists(Path.Combine(moved, "coding-tasks", "ct-aaaaaaaaaaaa", "repo", "marker.txt")));
        }
        finally
        {
            UnlinkWorkDirectory(h, moved);
        }
    }

    [SkippableFact]
    public async Task LinkedWorkDirectory_PatchReader_RefusesAndPromotionRefused()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var h = new Harness();
        var quarantined = await h.RunToQuarantinedAsync();
        Assert.NotNull(CodingTaskPatchReader.Read(h.Get(quarantined.Id), h.TaskPaths).Bytes);
        var moved = LinkWorkDirectory(h);
        try
        {
            var read = CodingTaskPatchReader.Read(h.Get(quarantined.Id), h.TaskPaths);
            var promotion = h.Service.RequestPromotion(quarantined.Id);

            Assert.Null(read.Bytes);
            Assert.Equal("patch_missing", read.ErrorCode);
            Assert.Equal("patch_missing", promotion.ErrorCode);
            Assert.Equal(CodingTaskStatus.Quarantined, h.Get(quarantined.Id).Status);
        }
        finally
        {
            UnlinkWorkDirectory(h, moved);
        }
    }

    [Theory]
    [InlineData("flip_existing")]
    [InlineData("insert_approved")]
    public async Task ApprovalsChanged_UnrelatedApprovalApprovedDuringRun_BlocksPromotion(string how)
    {
        using var h = new Harness();
        var unrelated = h.Approvals.Enqueue(ApprovalKind.Approval, "other:thing", "", "tester", "unrelated pending request", "other.kind", "{}", false);
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            if (how == "flip_existing")
            {
                Assert.True(h.ApprovalStore.TryTransitionState(unrelated.Id, ApprovalState.Pending, ApprovalState.Approved));
            }
            else
            {
                h.ApprovalStore.Insert(new ApprovalRecord
                {
                    Id = "appr-" + Guid.NewGuid().ToString("n"),
                    Kind = ApprovalKind.Approval,
                    ResourceRef = "other:planted",
                    State = ApprovalState.Approved,
                    RequestedBy = "agent",
                    Reason = "planted",
                    CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
                    ExpiresAt = DateTimeOffset.UtcNow.AddHours(1).ToString("O"),
                    ActionKind = "other.kind",
                    PayloadJson = "{}",
                });
            }

            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.True(task.PromotionBlocked);
        Assert.Equal("host_tamper_suspected", task.ErrorCode);
        Assert.Contains("approvals_changed", task.TripwireFindings, StringComparison.Ordinal);
        Assert.Equal("promotion_blocked", h.Service.RequestPromotion(task.Id).ErrorCode);
    }

    [SkippableFact]
    public async Task AgentCreatesJunction_PathEscape_NoPatch()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var h = new Harness();
        var outside = Path.Combine(h.WorkRoot, "outside-target");
        Directory.CreateDirectory(outside);
        var marker = Path.Combine(outside, "marker.txt");
        File.WriteAllText(marker, "must survive");
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            CreateJunction(Path.Combine(call.WorkingDirectory, "escape"), outside);
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("path_escape", task.ErrorCode);
        Assert.Null(task.PatchSha256);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
        // Deleting the clone removed the link only, never what it points at.
        Assert.True(File.Exists(marker));
    }

    // ---------------------------------------------------------------- what the executor is given

    [Fact]
    public async Task ExecutorReceivesPromptOnStdinOnly_AndRealUserProfile()
    {
        using var h = new Harness();
        const string prompt = "UNIQUE-PROMPT-MARKER-8841 refactor the thing";
        var gitConfigExistedAtLaunch = false;
        var hostGitDirExistedAtLaunch = false;
        h.Executor.Behavior = (call, _) =>
        {
            gitConfigExistedAtLaunch = File.Exists(call.ExtraEnvironment!["GIT_CONFIG_GLOBAL"]);
            hostGitDirExistedAtLaunch = File.Exists(Path.Combine(call.ExtraEnvironment["GIT_DIR"], "HEAD"));
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await h.RunAsync(prompt);

        var call = Assert.Single(h.Executor.Calls);
        Assert.Equal(prompt, call.StandardInput);
        Assert.DoesNotContain(call.Arguments, a => a.Contains("UNIQUE-PROMPT-MARKER", StringComparison.Ordinal));
        Assert.DoesNotContain(call.ExtraEnvironment!.Values, v => v.Contains("UNIQUE-PROMPT-MARKER", StringComparison.Ordinal));
        Assert.Equal(h.ClaudePath, call.Executable);
        Assert.Equal(CodingAgentTaskEnvironment.RealUserProfile(), call.UserHomeDirectory);
        Assert.True(call.RequireJob);
        Assert.True(gitConfigExistedAtLaunch);
        // SECFIX1 F5: the child's git reads the host-owned trusted.git (outside the clone), prepared before the launch.
        Assert.True(hostGitDirExistedAtLaunch);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(call.WorkingDirectory)!, "trusted.git"), call.ExtraEnvironment!["GIT_DIR"]);
        Assert.Equal(call.WorkingDirectory, call.ExtraEnvironment["GIT_WORK_TREE"]);
        Assert.Equal("repo", Path.GetFileName(call.WorkingDirectory));
        Assert.Equal(task.Id, Path.GetFileName(Path.GetDirectoryName(call.WorkingDirectory)));
        Assert.Equal(task.Limits.Timeout, call.Timeout);
        Assert.Equal("-p", call.Arguments[0]);
        Assert.Contains("--restricted", call.Arguments);
        Assert.True(call.ExtraEnvironment!.ContainsKey("GIT_CONFIG_GLOBAL"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BuildTestFlag_OnlyShapesTheCliPolicy_HostNeverBuildsOrApplies(bool allowBuildTest)
    {
        using var h = new Harness();

        var task = await h.RunAsync(allowBuildTest: allowBuildTest);

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.Equal(allowBuildTest, task.Limits.AllowBuildTest);
        var call = Assert.Single(h.Executor.Calls);
        var settings = call.Arguments[call.Arguments.ToList().IndexOf("--settings") + 1];
        var allow = JsonDocument.Parse(settings).RootElement.GetProperty("permissions").GetProperty("allow")
            .EnumerateArray().Select(e => e.GetString()!).ToArray();
        // SECFIX1 F4: the flag is recorded and hashed but never adds a host build/test rule.
        Assert.DoesNotContain(allow, rule => rule.Contains("dotnet", StringComparison.OrdinalIgnoreCase));
        // The host itself runs no build, test or apply step: the only launch is the pinned CLI, once.
        Assert.Equal(h.ClaudePath, call.Executable);
        foreach (var record in h.Audit.ReadAll())
        {
            Assert.DoesNotContain("dotnet", record.Action + " " + record.Detail, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---------------------------------------------------------------- audit, events, secrets

    [Fact]
    public async Task AuditAndEventsAndApprovals_CarryNoPromptOrResultText()
    {
        using var h = new Harness();
        const string prompt = "SECRET-PROMPT-MARKER-5521 change the readme";
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success(
                """{"type":"result","subtype":"success","is_error":false,"result":"SECRET-RESULT-MARKER-9077 done","num_turns":1}"""));
        };

        var task = await h.RunToQuarantinedAsync(prompt);
        Assert.Null(h.Service.RequestPromotion(task.Id).ErrorCode);
        var promotionApprovalId = h.Get(task.Id).PromotionApprovalId!;
        Assert.Equal(ApprovalActionOutcome.Approved, (await h.ApproveAsync(promotionApprovalId)).Outcome);

        var audit = JsonSerializer.Serialize(h.Audit.ReadAll());
        var events = JsonSerializer.Serialize(h.Events.GetRecent().Select(e => new { e.Type, e.Subject, e.Data }));
        var approvals = JsonSerializer.Serialize(h.ApprovalStore.ListAll().Select(a => new { a.ResourceRef, a.Reason, a.PayloadJson, a.RequestedBy }));
        foreach (var marker in new[] { "SECRET-PROMPT-MARKER", "SECRET-RESULT-MARKER" })
        {
            Assert.DoesNotContain(marker, audit, StringComparison.Ordinal);
            Assert.DoesNotContain(marker, events, StringComparison.Ordinal);
            Assert.DoesNotContain(marker, approvals, StringComparison.Ordinal);
        }

        var actions = h.Audit.ReadAll().Select(r => r.Action).ToHashSet();
        foreach (var expected in new[] { "coding_task.submit", "coding_task.approve", "coding_task.start", "coding_task.finish", "coding_task.promote", "coding_task.adopt" })
        {
            Assert.Contains(expected, actions);
        }

        Assert.Contains(h.Events.GetRecent(), e => e.Type == "rz.assistant.coding_task_changed");
    }

    // ---------------------------------------------------------------- policy and gate units

    [Theory]
    [InlineData(CodingTaskTripwire.OwnerTokenChanged, CodingTaskTripwirePolicy.Tier.HardStop)]
    [InlineData(CodingTaskTripwire.ClaudeSettingsChanged, CodingTaskTripwirePolicy.Tier.HardStop)]
    [InlineData(CodingTaskTripwire.ClaudeJsonSecurityChanged, CodingTaskTripwirePolicy.Tier.HardStop)]
    [InlineData(CodingTaskTripwire.StartupEntriesChanged, CodingTaskTripwirePolicy.Tier.HardStop)]
    [InlineData(CodingTaskTripwire.ScheduledTasksChanged, CodingTaskTripwirePolicy.Tier.HardStop)]
    [InlineData(CodingTaskTripwire.SourceRepoChanged, CodingTaskTripwirePolicy.Tier.OwnerReview)]
    [InlineData(CodingTaskTripwire.ApprovalsChanged, CodingTaskTripwirePolicy.Tier.OwnerReview)]
    [InlineData(CodingTaskTripwire.ClaudeJsonChanged, CodingTaskTripwirePolicy.Tier.LogOnly)]
    [InlineData(CodingTaskTripwire.ScheduledTasksUnreadable, CodingTaskTripwirePolicy.Tier.LogOnly)]
    [InlineData("some_future_finding", CodingTaskTripwirePolicy.Tier.HardStop)]
    public void TripwirePolicy_TiersEveryFinding_UnknownIsHardStop(string finding, CodingTaskTripwirePolicy.Tier expected)
    {
        Assert.Equal(expected, CodingTaskTripwirePolicy.TierOf(finding));
    }

    [Fact]
    public void TripwirePolicy_LogOnlyTier_IsExactlyTheInformationalFindings()
    {
        var logOnly = new[]
        {
            CodingTaskTripwire.OwnerTokenChanged, CodingTaskTripwire.ClaudeSettingsChanged, CodingTaskTripwire.ClaudeJsonChanged,
            CodingTaskTripwire.ClaudeJsonSecurityChanged, CodingTaskTripwire.StartupEntriesChanged, CodingTaskTripwire.ScheduledTasksChanged,
            CodingTaskTripwire.ScheduledTasksUnreadable, CodingTaskTripwire.SourceRepoChanged, CodingTaskTripwire.ApprovalsChanged,
        }.Where(f => CodingTaskTripwirePolicy.TierOf(f) == CodingTaskTripwirePolicy.Tier.LogOnly).Order().ToArray();

        Assert.Equal(CodingTaskTripwire.InformationalFindings.Order().ToArray(), logOnly);
    }

    [Theory]
    [InlineData(false, AssistantState.Online, AutonomyMode.Supervised, null)]
    [InlineData(false, AssistantState.Starting, AutonomyMode.Manual, null)]
    [InlineData(true, AssistantState.Online, AutonomyMode.Supervised, "emergency_stop_active")]
    [InlineData(false, AssistantState.Online, AutonomyMode.EmergencyStop, "emergency_stop_active")]
    [InlineData(false, AssistantState.Paused, AutonomyMode.Supervised, "assistant_paused")]
    [InlineData(false, AssistantState.Online, AutonomyMode.SafeMode, "safe_mode_active")]
    [InlineData(false, AssistantState.Online, AutonomyMode.Locked, "safe_mode_active")]
    [InlineData(false, AssistantState.Offline, AutonomyMode.Supervised, "assistant_not_running")]
    [InlineData(false, AssistantState.Error, AutonomyMode.Supervised, "assistant_not_running")]
    public void Gate_ClosesOnStopPausedOfflineErrorOrEmergencyMode(bool capabilityStop, AssistantState state, AutonomyMode mode, string? expected)
    {
        var stop = new CapabilityEmergencyStop();
        if (capabilityStop)
        {
            stop.Engage();
        }

        var gate = new CodingTaskGate(stop, () => new AssistantStatusDto { State = state, AutonomyMode = mode });

        Assert.Equal(expected, gate.ClosedReason());
    }

    [Fact]
    public void Gate_StatusReadFailure_FailsClosed()
    {
        var gate = new CodingTaskGate(new CapabilityEmergencyStop(), () => throw new InvalidOperationException("boom"));

        Assert.NotNull(gate.ClosedReason());
    }

    [Fact]
    public async Task RunTaskAsync_DirectRunnerCall_IsFailClosed()
    {
        using var h = new Harness();
        var request = new CodingAgentTaskRequest(
            "direct-1", h.WorkRoot, DefaultPrompt, CodingAgentTaskMode.ApprovedCodeChange, TimeSpan.FromMinutes(1), 1000);

        var result = await h.Runner.RunTaskAsync(request, CancellationToken.None);

        Assert.False(result.Started);
        Assert.NotNull(result.ErrorCode);
        Assert.Empty(h.Executor.Calls);
    }
}
