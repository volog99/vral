using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Api.Endpoints;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>TASK-009: the required checks of a coding task (REAL Command Broker over a FAKE container sandbox).</summary>
[Trait("Category", "Slow")]
public sealed class CodingTaskLifecycleChecksTests : CodingTaskLifecycleTestBase
{
    private static void TamperRequiredChecksInDatabase(Harness h, string id, string requiredChecksJson)
    {
        SqliteConnection.ClearAllPools();
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = h.DataPaths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE coding_tasks SET required_checks_json = $json WHERE id = $id;";
        command.Parameters.AddWithValue("$json", requiredChecksJson);
        command.Parameters.AddWithValue("$id", id);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static async Task<CodingTaskRecord> RunWithChecksAsync(Harness h, params string[] checks)
    {
        var (task, approvalId) = h.Submit(requiredChecks: checks);
        Assert.Equal(ApprovalActionOutcome.Approved, (await h.ApproveAsync(approvalId)).Outcome);
        await h.Worker.ProcessAsync(task.Id, CancellationToken.None);
        return h.Get(task.Id);
    }

    // ---------------------------------------------------------------- submit

    [Theory]
    [InlineData("no-such-check", "check_unknown")]
    [InlineData("host-only", "check_not_sandboxed")]
    [InlineData("net-install", "check_not_sandboxed")]
    [InlineData("placeholder", "check_not_literal")]
    [InlineData("Bad Id", "required_checks_invalid")]
    [InlineData("dotnet test", "required_checks_invalid")]
    [InlineData("", "required_checks_invalid")]
    public void Checks_Submit_UnusableId_Rejected_NothingCreated(string id, string expectedCode)
    {
        using var h = new Harness();

        var result = h.Service.Submit(DefaultPrompt, false, "owner", null, null, [id]);

        Assert.Equal(expectedCode, result.ErrorCode);
        Assert.Null(result.Task);
        Assert.Empty(h.Store.List(100));
        Assert.Empty(h.ApprovalStore.ListAll());
    }

    [Fact]
    public void Checks_Submit_DuplicateId_Rejected()
    {
        using var h = new Harness();

        Assert.Equal("required_checks_invalid", h.Service.Submit(DefaultPrompt, false, "owner", null, null, [UnitTests, UnitTests]).ErrorCode);
    }

    [Fact]
    public void Checks_Submit_UnknownIdAmongValidOnes_RejectsTheWholeSubmission()
    {
        using var h = new Harness();

        Assert.Equal("check_unknown", h.Service.Submit(DefaultPrompt, false, "owner", null, null, [UnitTests, "gone"]).ErrorCode);
        Assert.Empty(h.Store.List(100));
    }

    [Fact]
    public void Checks_Submit_Valid_IsStoredInOrderAndHashed()
    {
        using var h = new Harness();

        var (task, _) = h.Submit(requiredChecks: [Lint, UnitTests]);

        var stored = h.Get(task.Id);
        Assert.Equal([Lint, UnitTests], stored.RequiredChecks);
        Assert.Null(stored.Checks);
        Assert.True(stored.HasConsistentResourceHash());
    }

    [Fact]
    public void Checks_RunHash_NullEmptyAndListedChecksAreAllDistinct_SameListSameHash()
    {
        using var h = new Harness();

        var none = h.Submit().Task.ResourceHash;
        var empty = h.Submit(requiredChecks: []).Task.ResourceHash;
        var one = h.Submit(requiredChecks: [UnitTests]).Task.ResourceHash;
        var sameOne = h.Submit(requiredChecks: [UnitTests]).Task.ResourceHash;
        var other = h.Submit(requiredChecks: [Lint]).Task.ResourceHash;

        Assert.Equal(4, new HashSet<string> { none, empty, one, other }.Count);
        Assert.Equal(one, sameOne);
    }

    [Fact]
    public async Task Checks_ChangedInTheDatabaseAfterSubmit_NoLongerMatchesTheApprovedHash_NothingRuns()
    {
        using var h = new Harness();
        var (task, approvalId) = h.Submit(requiredChecks: [UnitTests]);
        TamperRequiredChecksInDatabase(h, task.Id, "[\"lint\"]");

        Assert.Equal(ApprovalActionOutcome.HashMismatch, (await h.ApproveAsync(approvalId)).Outcome);
        await h.Worker.ProcessAsync(task.Id, CancellationToken.None);

        Assert.NotEqual(CodingTaskStatus.Quarantined, h.Get(task.Id).Status);
        Assert.Empty(h.Executor.Calls);
        Assert.Empty(h.Sandbox.Calls);
    }

    [Fact]
    public async Task Checks_NotRequested_BehaveExactlyAsBefore_NothingIsRun()
    {
        using var h = new Harness();

        var task = await h.RunToQuarantinedAsync();

        Assert.Null(task.RequiredChecks);
        Assert.Null(task.Checks);
        Assert.False(task.PromotionBlocked);
        Assert.Empty(h.Sandbox.Calls);
        Assert.Empty(h.Broker.Requests);
    }

    [Fact]
    public async Task Checks_EmptyList_RunsNothing_AndStaysPromotable()
    {
        using var h = new Harness();

        var task = await RunWithChecksAsync(h);

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.Empty(task.RequiredChecks!);
        Assert.Null(task.Checks);
        Assert.False(task.PromotionBlocked);
        Assert.Empty(h.Sandbox.Calls);
    }

    // ---------------------------------------------------------------- run

    [Fact]
    public async Task Checks_AllPass_QuarantinedAndPromotable_ResultsStoredAndInTheDto()
    {
        using var h = new Harness();
        h.Sandbox.Behavior = (_, _) => Task.FromResult(FakeCheckSandbox.Finished(0, "Passed! 12 tests"));

        var task = await RunWithChecksAsync(h, UnitTests, Lint);

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.False(task.PromotionBlocked);
        Assert.Null(task.ErrorCode);
        Assert.Equal([UnitTests, Lint], task.Checks!.Select(c => c.CheckId));
        Assert.All(task.Checks!, c =>
        {
            Assert.Equal("passed", c.Status);
            Assert.Equal(0, c.ExitCode);
            Assert.Null(c.Failure);
            Assert.Equal("Passed! 12 tests", c.OutputTail);
        });

        // Sequential, in the approved order, each in the container of the repository, offline, with its own timeout.
        Assert.Equal(2, h.Sandbox.Calls.Count);
        Assert.Equal(["test", "--no-build"], h.Sandbox.Calls[0].Arguments);
        Assert.Equal(["format", "--verify-no-changes"], h.Sandbox.Calls[1].Arguments);
        Assert.Equal(TimeSpan.FromSeconds(300), h.Sandbox.Calls[0].Timeout);
        Assert.Equal(TimeSpan.FromSeconds(CodingTaskCheckRunner.DefaultTimeoutSeconds), h.Sandbox.Calls[1].Timeout);
        Assert.All(h.Sandbox.Calls, call =>
        {
            Assert.False(call.AllowNetwork);
            Assert.StartsWith("rz-mission-test@sha256:", call.Image, StringComparison.Ordinal);
            Assert.StartsWith(h.TaskPaths.TaskRoot(task.Id), call.WorkingDirectory, StringComparison.OrdinalIgnoreCase);
        });

        // The clone is released after the phase, and the task stays promotable.
        Assert.Contains(h.Sandbox.Released, path => string.Equals(path, h.Sandbox.Calls[0].WorkingDirectory, StringComparison.OrdinalIgnoreCase));
        Assert.Null(h.Service.RequestPromotion(task.Id).ErrorCode);

        // The owner view carries both the approved ids and the results (snake_case).
        var dto = JsonSerializer.SerializeToElement(CodingTaskDtos.Detail(task), RyzhukJson.Options);
        Assert.Equal([UnitTests, Lint], dto.GetProperty("required_checks").EnumerateArray().Select(e => e.GetString()));
        var first = dto.GetProperty("checks")[0];
        Assert.Equal(UnitTests, first.GetProperty("check_id").GetString());
        Assert.Equal("passed", first.GetProperty("status").GetString());
        Assert.Equal(0, first.GetProperty("exit_code").GetInt32());
        Assert.True(first.TryGetProperty("duration_ms", out _));
        Assert.Equal("Passed! 12 tests", first.GetProperty("output_tail").GetString());
    }

    [Fact]
    public async Task Checks_FailingExit_CheckFailed_PatchKept_PromotionBlocked_OtherChecksStillRun()
    {
        using var h = new Harness();
        h.Sandbox.Behavior = (request, _) => Task.FromResult(FakeCheckSandbox.Finished(request.Arguments[0] == "test" ? 1 : 0, "boom"));

        var task = await RunWithChecksAsync(h, UnitTests, Lint);

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.True(task.PromotionBlocked);
        Assert.Equal("check_not_passed", task.ErrorCode);
        Assert.Equal("check_not_passed:unit-tests", task.TripwireFindings);
        Assert.NotNull(task.PatchSha256);
        Assert.True(File.Exists(Path.Combine(h.TaskPaths.TaskRoot(task.Id), "result.patch")));

        var failed = task.Checks![0];
        Assert.Equal("failed", failed.Status);
        Assert.Equal(1, failed.ExitCode);
        Assert.Equal("check_failed", failed.Failure!.Code);
        Assert.Equal("passed", task.Checks![1].Status);
        Assert.Equal(2, h.Sandbox.Calls.Count);

        Assert.Equal("promotion_blocked", h.Service.RequestPromotion(task.Id).ErrorCode);
    }

    [Fact]
    public async Task Checks_Timeout_TimedOut_CheckTimeout_PromotionBlocked()
    {
        using var h = new Harness();
        // What the real sandbox reports for a container killed by its timeout: started, no exit code.
        h.Sandbox.Behavior = (_, _) => Task.FromResult(FakeCheckSandbox.Killed());

        var task = await RunWithChecksAsync(h, UnitTests);

        var check = Assert.Single(task.Checks!);
        Assert.Equal("timed_out", check.Status);
        Assert.Null(check.ExitCode);
        Assert.Equal("check_timeout", check.Failure!.Code);
        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.True(task.PromotionBlocked);
        Assert.Equal("check_not_passed:unit-tests", task.TripwireFindings);
    }

    [Fact]
    public async Task Checks_ContainerRuntimeUnavailable_Unavailable_NothingRunsOnTheHost()
    {
        using var h = new Harness(containerUnavailable: true);

        var task = await RunWithChecksAsync(h, UnitTests, Lint);

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.True(task.PromotionBlocked);
        Assert.All(task.Checks!, c =>
        {
            Assert.Equal("unavailable", c.Status);
            Assert.Null(c.ExitCode);
            Assert.Equal("check_unavailable", c.Failure!.Code);
        });

        // Both checks went through the broker's container path (the denied sandbox answered); the fake container
        // never ran anything and no result carries the evidence of a host execution.
        Assert.Equal(2, h.Broker.Requests.Count);
        Assert.Empty(h.Sandbox.Calls);
        Assert.All(h.Broker.Results, r => Assert.StartsWith("[sandbox image=", r.EvidenceLine, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("no_longer_sandboxed")]
    [InlineData("now_with_network")]
    [InlineData("now_with_placeholder")]
    public async Task Checks_AllowlistChangedBetweenSubmitAndRun_Denied_NothingExecuted(string change)
    {
        using var h = new Harness();
        var (task, approvalId) = h.Submit(requiredChecks: [UnitTests]);
        var index = h.CheckEntries.FindIndex(e => e.Id == UnitTests);
        switch (change)
        {
            case "removed":
                h.CheckEntries.RemoveAt(index);
                break;
            case "no_longer_sandboxed":
                h.CheckEntries[index] = h.CheckEntries[index] with { Sandbox = null };
                break;
            case "now_with_network":
                h.CheckEntries[index] = h.CheckEntries[index] with { Network = "install" };
                break;
            default:
                h.CheckEntries[index] = h.CheckEntries[index] with { Args = ["test", "<value>"] };
                break;
        }

        Assert.Equal(ApprovalActionOutcome.Approved, (await h.ApproveAsync(approvalId)).Outcome);
        await h.Worker.ProcessAsync(task.Id, CancellationToken.None);

        var stored = h.Get(task.Id);
        var check = Assert.Single(stored.Checks!);
        Assert.Equal("denied", check.Status);
        Assert.Equal("check_denied", check.Failure!.Code);
        Assert.True(stored.PromotionBlocked);
        Assert.Equal("check_not_passed:unit-tests", stored.TripwireFindings);
        Assert.Empty(h.Sandbox.Calls);
        Assert.Empty(h.Broker.Requests);
    }

    [Fact]
    public async Task Checks_SecretInTheOutput_IsRedactedInTheResultTheDtoAndTheAudit()
    {
        using var h = new Harness();
        var secret = "ghp_" + new string('b', 36);
        h.Sandbox.Behavior = (_, _) => Task.FromResult(FakeCheckSandbox.Finished(1, "token " + secret + " leaked", "also " + secret));

        var task = await RunWithChecksAsync(h, UnitTests);

        var check = Assert.Single(task.Checks!);
        Assert.NotEmpty(check.OutputTail);
        Assert.DoesNotContain(secret, check.OutputTail, StringComparison.Ordinal);
        Assert.DoesNotContain("ghp_", check.OutputTail, StringComparison.Ordinal);
        var dto = JsonSerializer.Serialize(CodingTaskDtos.Detail(task), RyzhukJson.Options);
        Assert.DoesNotContain("ghp_", dto, StringComparison.Ordinal);

        // The finish audit lists id, status, exit code and duration only: never the output.
        var finish = Assert.Single(h.Audit.ReadAll(), r => r.Action == "coding_task.finish");
        Assert.Contains(UnitTests, finish.Detail, StringComparison.Ordinal);
        Assert.Contains("failed", finish.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("leaked", finish.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("ghp_", finish.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Checks_RedactionIncomplete_OutputIsWithheld()
    {
        using var h = new Harness();
        var secret = "ghp_" + new string('c', 36);
        h.Broker.Override = _ => new CommandExecutionResult
        {
            Allowed = true,
            Success = true,
            ExitCode = 0,
            Duration = TimeSpan.FromMilliseconds(5),
            OutputTail = "raw " + secret,
            EvidenceLine = "fake",
            Started = true,
            RedactionComplete = false,
        };

        var task = await RunWithChecksAsync(h, UnitTests);

        var check = Assert.Single(task.Checks!);
        Assert.Equal("[output withheld]", check.OutputTail);
        Assert.Equal("passed", check.Status);
        Assert.DoesNotContain("ghp_", JsonSerializer.Serialize(CodingTaskDtos.Detail(task), RyzhukJson.Options), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Checks_HugeOutput_IsBoundedToTheTail()
    {
        using var h = new Harness();
        h.Sandbox.Behavior = (_, _) => Task.FromResult(FakeCheckSandbox.Finished(0, new string('x', 20_000) + "THE-END"));

        var task = await RunWithChecksAsync(h, UnitTests);

        var tail = Assert.Single(task.Checks!).OutputTail;
        Assert.True(tail.Length <= CodingTaskCheckRunner.MaxOutputChars);
        Assert.EndsWith("THE-END", tail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Checks_EmergencyStopDuringACheck_Cancelled_ProcessTreeKillRequested_RemainingChecksNotStarted()
    {
        using var h = new Harness();
        h.Sandbox.Behavior = (_, ct) => h.Sandbox.BlockUntilCancelledAsync(ct);
        var (task, approvalId) = h.Submit(requiredChecks: [UnitTests, Lint]);
        Assert.Equal(ApprovalActionOutcome.Approved, (await h.ApproveAsync(approvalId)).Outcome);

        var run = h.Worker.ProcessAsync(task.Id, CancellationToken.None);
        await h.Sandbox.WaitUntilCalledAsync();
        h.Stop.Engage();
        await run;

        var stored = h.Get(task.Id);
        // A stop during the collecting phase fails the task (as for every other step of that phase); the results gathered so far stay.
        Assert.Equal(CodingTaskStatus.Failed, stored.Status);
        Assert.Equal("emergency_stop_active", stored.ErrorCode);
        // The token handed to the sandbox (which kills the container's process tree on cancellation) was cancelled.
        Assert.True(h.Sandbox.CancellationObserved);
        Assert.Single(h.Sandbox.Calls);
        Assert.Equal(["cancelled", "cancelled"], stored.Checks!.Select(c => c.Status));
        Assert.Null(stored.Checks![0].Failure);
    }

    [Fact]
    public async Task Checks_BrokerSecurityIncident_HardStop_PatchDiscarded_RemainingChecksDenied()
    {
        using var h = new Harness();
        h.Broker.Override = _ => new CommandExecutionResult
        {
            Allowed = false,
            Success = false,
            Duration = TimeSpan.Zero,
            DenyReason = "clone marked compromised",
            EvidenceLine = "denied",
            SecurityIncident = true,
        };

        var task = await RunWithChecksAsync(h, UnitTests, Lint);

        Assert.Equal("host_tamper_suspected", task.ErrorCode);
        Assert.True(task.PromotionBlocked);
        Assert.Null(task.PatchSha256);
        Assert.Contains("check_security_incident", task.TripwireFindings, StringComparison.Ordinal);
        Assert.Equal(["denied", "denied"], task.Checks!.Select(c => c.Status));
        Assert.Single(h.Broker.Requests);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
        Assert.Equal("promotion_blocked", h.Service.RequestPromotion(task.Id).ErrorCode);
    }

    [Fact]
    public async Task Checks_EmptyPatch_ChecksAreNotRun()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, _) => Task.FromResult(FakeCodingAgentProcessExecutor.Success());

        var task = await RunWithChecksAsync(h, UnitTests);

        Assert.Empty(h.Sandbox.Calls);
        Assert.Null(task.Checks);
        Assert.Empty(h.Broker.Requests);
    }

    [Fact]
    public async Task Checks_TwoEntriesWithTheSameCommandLine_TheResolvedEntryRuns_NotTheFirstMatch()
    {
        using var h = new Harness();
        // Listed first, same command line, but with network access and no id: matching by command line would pick it.
        h.CheckEntries.Insert(0, new CommandAllowlistEntry { Program = "dotnet", Args = ["test", "--no-build"], Sandbox = "container", Network = "install" });

        var task = await RunWithChecksAsync(h, UnitTests);

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.Equal(UnitTests, Assert.Single(h.Broker.Requests).EntryId);
        Assert.False(Assert.Single(h.Sandbox.Calls).AllowNetwork);
        Assert.Equal(["passed"], task.Checks!.Select(c => c.Status));
    }

    // The agent plants a link in the clone's .git, which the check container would mount: a hard stop before any check starts.
    [SkippableFact]
    public async Task Checks_HardLinkPlantedInTheCloneGitDirectory_HardStop_NoCheckRuns()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Hard-link detection uses GetFileInformationByHandle (Windows only).");
        using var h = new Harness();
        var outside = Path.Combine(h.WorkRoot, "outside-secret.txt");
        File.WriteAllText(outside, "outside");
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "agent change\n");
            Assert.True(LinkTestHelpers.CreateHardLink(Path.Combine(call.WorkingDirectory, ".git", "planted"), outside), "CreateHardLink failed");
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await RunWithChecksAsync(h, UnitTests, Lint);

        AssertPathEscapeHardStop(h, task);
    }

    [SkippableFact]
    public async Task Checks_JunctionPlantedInTheCloneGitDirectory_HardStop_NoCheckRuns()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Junctions exist on Windows only.");
        using var h = new Harness();
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "agent change\n");
            LinkTestHelpers.CreateJunction(Path.Combine(call.WorkingDirectory, ".git", "planted"), h.HomeDir);
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await RunWithChecksAsync(h, UnitTests, Lint);

        AssertPathEscapeHardStop(h, task);
        Assert.True(Directory.Exists(h.HomeDir), "The junction target must be untouched.");
    }

    private static void AssertPathEscapeHardStop(Harness h, CodingTaskRecord task)
    {
        Assert.Equal("host_tamper_suspected", task.ErrorCode);
        Assert.True(task.PromotionBlocked);
        Assert.Null(task.PatchSha256);
        Assert.Contains("path_escape", task.TripwireFindings, StringComparison.Ordinal);
        Assert.Equal(["denied", "denied"], task.Checks!.Select(c => c.Status));
        Assert.Empty(h.Broker.Requests);
        Assert.Empty(h.Sandbox.Calls);
    }
}
