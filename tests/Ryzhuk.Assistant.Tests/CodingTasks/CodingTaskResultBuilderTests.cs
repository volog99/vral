using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>TASK-010: the stored coding task as a <c>ryzhuk.development.result</c> 1.1 document.</summary>
public sealed class CodingTaskResultBuilderTests
{
    private static readonly byte[] PatchBytes = Encoding.UTF8.GetBytes("diff --git a/src/a.cs b/src/a.cs\n+x\n");

    private static string PatchSha => Convert.ToHexStringLower(SHA256.HashData(PatchBytes));

    [Theory]
    [InlineData(CodingTaskStatus.PendingApproval)]
    [InlineData(CodingTaskStatus.Queued)]
    [InlineData(CodingTaskStatus.Preparing)]
    [InlineData(CodingTaskStatus.Running)]
    [InlineData(CodingTaskStatus.Collecting)]
    public void Build_TaskWithoutResultYet_IsNull(CodingTaskStatus status)
    {
        Assert.Null(CodingTaskResultBuilder.Build(Record(status)));
        Assert.Null(CodingTaskResultBuilder.ContractStatus(status));
    }

    [Theory]
    [InlineData(CodingTaskStatus.Quarantined, DevelopmentResultStatus.AwaitingApproval)]
    [InlineData(CodingTaskStatus.PromotionPending, DevelopmentResultStatus.AwaitingApproval)]
    [InlineData(CodingTaskStatus.Adopted, DevelopmentResultStatus.Completed)]
    [InlineData(CodingTaskStatus.Discarded, DevelopmentResultStatus.Cancelled)]
    [InlineData(CodingTaskStatus.Denied, DevelopmentResultStatus.Cancelled)]
    [InlineData(CodingTaskStatus.Expired, DevelopmentResultStatus.Cancelled)]
    [InlineData(CodingTaskStatus.Cancelled, DevelopmentResultStatus.Cancelled)]
    [InlineData(CodingTaskStatus.Failed, DevelopmentResultStatus.Failed)]
    [InlineData(CodingTaskStatus.TimedOut, DevelopmentResultStatus.Failed)]
    public void Build_MapsStatusAndValidatesWithZeroErrors(CodingTaskStatus status, DevelopmentResultStatus expected)
    {
        var result = CodingTaskResultBuilder.Build(Rich(status));

        Assert.NotNull(result);
        Assert.Equal(expected, result.Status);
        Assert.Equal(expected, CodingTaskResultBuilder.ContractStatus(status));
        Assert.Empty(result.Validate());
        Assert.Equal(status is CodingTaskStatus.Failed or CodingTaskStatus.TimedOut, result.Failure is not null);
        Assert.Equal(Rich(status).Id, result.WorkOrderId);
    }

    [Fact]
    public void Build_LinkedWorkOrder_UsesItsId_ElseTheTaskId()
    {
        var linked = CodingTaskResultBuilder.Build(Rich(CodingTaskStatus.Quarantined) with { WorkOrderId = "wo-2026.10-a" })!;
        var unlinked = CodingTaskResultBuilder.Build(Rich(CodingTaskStatus.Quarantined))!;

        Assert.Equal("wo-2026.10-a", linked.WorkOrderId);
        Assert.Empty(linked.Validate());
        Assert.Equal(Rich(CodingTaskStatus.Quarantined).Id, unlinked.WorkOrderId);
    }

    [Fact]
    public void Build_Adopted_WithCommit_NamesTheBranchAndCommitInTheSummaryOnly()
    {
        var sha = new string('d', 40);
        var task = Rich(CodingTaskStatus.Adopted) with { CommitBranch = "rz/" + Rich(CodingTaskStatus.Adopted).Id, CommitSha = sha };

        var result = CodingTaskResultBuilder.Build(task)!;

        Assert.Empty(result.Validate());
        Assert.Equal(DevelopmentResultStatus.Completed, result.Status);
        Assert.Contains(task.CommitBranch!, result.Summary, StringComparison.Ordinal);
        Assert.Contains(sha[..12], result.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain(result.Evidence, e => e.Ref.Contains(sha, StringComparison.Ordinal));
    }

    [Fact]
    public void Build_EveryStatusIsMappedOrExplicitlyPending()
    {
        foreach (var status in Enum.GetValues<CodingTaskStatus>())
        {
            var result = CodingTaskResultBuilder.Build(Rich(status));
            Assert.Equal(CodingTaskResultBuilder.ContractStatus(status), result?.Status);
            if (result is not null)
            {
                Assert.Empty(result.Validate());
            }
        }
    }

    [Fact]
    public void Build_BlockedQuarantined_IsStillAwaitingApprovalAndSaysWhy()
    {
        var task = Rich(CodingTaskStatus.Quarantined) with
        {
            PromotionBlocked = true,
            TripwireFindings = "check_not_passed:dotnet-test,path_not_allowed:secrets/key.pem,git_hooks_changed",
        };

        var result = CodingTaskResultBuilder.Build(task)!;

        Assert.Equal(DevelopmentResultStatus.AwaitingApproval, result.Status);
        Assert.Empty(result.Validate());
        Assert.Contains("Promotion is blocked", result.Summary, StringComparison.Ordinal);
        Assert.Contains("required check did not pass", result.Summary, StringComparison.Ordinal);
        Assert.Contains("outside the approved scope", result.Summary, StringComparison.Ordinal);
        Assert.Contains("tripwire finding", result.Summary, StringComparison.Ordinal);
        // Only the kinds are named: the (redacted) finding text lives in the evidence, never in the summary.
        Assert.DoesNotContain("secrets/key.pem", result.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_NotBlockedQuarantined_DoesNotMentionBlocking()
    {
        var result = CodingTaskResultBuilder.Build(Rich(CodingTaskStatus.Quarantined))!;

        Assert.DoesNotContain("blocked", result.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_DiffEvidence_IsTheHashAndSizeOfTheStoredPatchBytes()
    {
        var result = CodingTaskResultBuilder.Build(Rich(CodingTaskStatus.Quarantined))!;

        var diff = Assert.Single(result.Evidence, e => e.Kind == EvidenceKinds.Diff);
        Assert.Equal(PatchSha, diff.Sha256);
        Assert.Equal(PatchBytes.Length, diff.SizeBytes);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(PatchBytes)), diff.Sha256);
        Assert.Equal("coding-task:" + Rich(CodingTaskStatus.Quarantined).Id + "/patch", diff.Ref);
        Assert.Equal("ryzhuk-assistant", diff.Producer);
        Assert.Equal(ContractVersion.EvidenceReferenceVersion, diff.SchemaVersion);
    }

    [Fact]
    public void Build_ChecksWithinTheLimit_DoNotMentionOmittedEvidence()
    {
        var result = CodingTaskResultBuilder.Build(Rich(CodingTaskStatus.Quarantined))!;

        Assert.DoesNotContain("omitted", result.Summary, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(CodingTaskStatus.Quarantined, true)]
    [InlineData(CodingTaskStatus.PromotionPending, true)]
    [InlineData(CodingTaskStatus.Adopted, true)]
    [InlineData(CodingTaskStatus.Discarded, false)]
    [InlineData(CodingTaskStatus.Failed, false)]
    [InlineData(CodingTaskStatus.TimedOut, false)]
    [InlineData(CodingTaskStatus.Cancelled, false)]
    public void Build_DiffEvidence_OnlyWhenThePatchCanStillBeFetched(CodingTaskStatus status, bool expectDiff)
    {
        // A stored digest alone is not evidence: /patch refuses these statuses, so a client could not re-hash it.
        var result = CodingTaskResultBuilder.Build(Rich(status))!;

        Assert.Equal(expectDiff, result.Evidence.Any(e => e.Kind == EvidenceKinds.Diff));
        Assert.Empty(result.Validate());
    }

    [Theory]
    [InlineData("patch_tampered")]
    [InlineData("patch_missing")]
    public void Build_FailedByPatchProblem_HasNoDiffEvidenceAndStillValidates(string errorCode)
    {
        var result = CodingTaskResultBuilder.Build(Rich(CodingTaskStatus.Failed) with { ErrorCode = errorCode })!;

        Assert.DoesNotContain(result.Evidence, e => e.Kind == EvidenceKinds.Diff);
        Assert.Equal(errorCode, result.Failure!.Code);
        Assert.Empty(result.Validate());
    }

    [Fact]
    public void Build_CheckEvidence_IsTheHashOfTheStoredOutputTail()
    {
        var task = Rich(CodingTaskStatus.Quarantined) with
        {
            Checks =
            [
                new CodingTaskCheckResult("dotnet-test", "passed", 0, 1200, "Passed! 42 tests ünïcode", null),
                new CodingTaskCheckResult("dotnet-build", "failed", 1, 300, CodingTaskCheckRunner.OutputWithheld, Failure("check_failed")),
                new CodingTaskCheckResult("lint", "cancelled", null, 0, "", null),
            ],
        };

        var result = CodingTaskResultBuilder.Build(task)!;

        var tests = result.Evidence.Where(e => e.Kind == EvidenceKinds.Test).ToList();
        Assert.Equal(3, tests.Count);
        for (var i = 0; i < tests.Count; i++)
        {
            var bytes = Encoding.UTF8.GetBytes(task.Checks![i].OutputTail);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), tests[i].Sha256);
            Assert.Equal(bytes.Length, tests[i].SizeBytes);
            Assert.Equal($"{task.Checks[i].CheckId}: {task.Checks[i].Status}", tests[i].Summary);
            Assert.Equal($"coding-task:{task.Id}/checks/{task.Checks[i].CheckId}", tests[i].Ref);
        }

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("[output withheld]"))), tests[1].Sha256);
        Assert.Empty(result.Validate());
    }

    [Fact]
    public void Build_FindingsEvidence_UsesAStableCanonicalForm()
    {
        var one = Rich(CodingTaskStatus.Quarantined) with { PromotionBlocked = true, TripwireFindings = "path_not_allowed:b.txt,check_not_passed:t, path_not_allowed:b.txt" };
        var two = one with { TripwireFindings = "check_not_passed:t,path_not_allowed:b.txt" };

        var first = Assert.Single(CodingTaskResultBuilder.Build(one)!.Evidence, e => e.Kind == EvidenceKinds.Log);
        var second = Assert.Single(CodingTaskResultBuilder.Build(two)!.Evidence, e => e.Kind == EvidenceKinds.Log);
        var again = Assert.Single(CodingTaskResultBuilder.Build(one)!.Evidence, e => e.Kind == EvidenceKinds.Log);

        const string canonical = "check_not_passed:t\npath_not_allowed:b.txt";
        Assert.Equal(canonical, CodingTaskResultBuilder.CanonicalFindings(one.TripwireFindings));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))), first.Sha256);
        Assert.Equal(first.Sha256, second.Sha256);
        Assert.Equal(first.Sha256, again.Sha256);
        Assert.Equal(Encoding.UTF8.GetByteCount(canonical), first.SizeBytes);
        Assert.Equal($"coding-task:{one.Id}/findings", first.Ref);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" , ,")]
    public void Build_NoFindings_NoFindingsEvidence(string? findings)
    {
        var result = CodingTaskResultBuilder.Build(Rich(CodingTaskStatus.Quarantined) with { TripwireFindings = findings })!;

        Assert.DoesNotContain(result.Evidence, e => e.Kind == EvidenceKinds.Log);
        Assert.Equal(string.Empty, CodingTaskResultBuilder.CanonicalFindings(findings));
    }

    [Fact]
    public void Build_FilesTouched_OmitsUnsafePathsAndCountsThem()
    {
        var task = Rich(CodingTaskStatus.Quarantined) with
        {
            PatchFiles = ["src/a.cs", "../escape.txt", "/etc/passwd", @"C:\Windows\x.dll", "docs/readme.md", "bad:stream"],
        };

        var result = CodingTaskResultBuilder.Build(task)!;

        Assert.Equal(["src/a.cs", "docs/readme.md"], result.FilesTouched);
        Assert.Contains("2 file(s) in the patch, 4 omitted", result.Summary, StringComparison.Ordinal);
        Assert.Empty(result.Validate());
    }

    [Fact]
    public void Build_TaskCollectedBeforeFileListWasStored_HasNoFilesAndStillValidates()
    {
        var result = CodingTaskResultBuilder.Build(Rich(CodingTaskStatus.Quarantined) with { PatchFiles = null })!;

        Assert.Empty(result.FilesTouched);
        Assert.Empty(result.Validate());
    }

    [Fact]
    public void Build_TimedOut_UsesTaskTimeoutCode()
    {
        var failure = CodingTaskResultBuilder.Build(Rich(CodingTaskStatus.TimedOut) with { ErrorCode = "timeout" })!.Failure!;

        Assert.Equal("task_timeout", failure.Code);
        Assert.True(DevelopmentContractValidator.IsFailureCode(failure.Code));
        Assert.True(failure.Retryable);
    }

    [Theory]
    [InlineData("runner_failed", "runner_failed")]
    [InlineData("host_restarted", "host_restarted")]
    [InlineData("some_future_code", "some_future_code")]
    [InlineData(null, "task_failed")]
    [InlineData("", "task_failed")]
    [InlineData("Not A Code", "task_failed")]
    [InlineData(@"C:\Users\owner\AppData\clone\secret.txt", "task_failed")]
    [InlineData("password=hunter2 failed", "task_failed")]
    public void Build_Failed_CodeComesFromTheStoredReasonOnlyWhenItFitsTheGrammar(string? errorCode, string expectedCode)
    {
        var result = CodingTaskResultBuilder.Build(Rich(CodingTaskStatus.Failed) with { ErrorCode = errorCode, Checks = null })!;

        Assert.Equal(expectedCode, result.Failure!.Code);
        Assert.Empty(result.Validate());
        var json = JsonSerializer.Serialize(result, RyzhukJson.Options);
        Assert.DoesNotContain("hunter2", json, StringComparison.Ordinal);
        Assert.DoesNotContain("AppData", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_FailedByACheck_ReusesTheCheckFailureAndLinksItsEvidence()
    {
        var task = Rich(CodingTaskStatus.Failed) with
        {
            ErrorCode = null,
            Checks =
            [
                new CodingTaskCheckResult("lint", "passed", 0, 10, "ok", null),
                new CodingTaskCheckResult("dotnet-test", "timed_out", null, 600000, "tail", Failure("check_timeout", "dotnet-test")),
            ],
        };

        var failure = CodingTaskResultBuilder.Build(task)!.Failure!;

        Assert.Equal("check_timeout", failure.Code);
        Assert.Equal("dotnet-test", failure.Details!["check_id"]);
        Assert.NotNull(failure.Log);
        Assert.Equal(EvidenceKinds.Test, failure.Log.Kind);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData("tail"u8.ToArray())), failure.Log.Sha256);
        Assert.Empty(CodingTaskResultBuilder.Build(task)!.Validate());
    }

    [Fact]
    public void Build_FailedWithAnotherStoredReason_DoesNotBorrowACheckFailure()
    {
        var task = Rich(CodingTaskStatus.Failed) with
        {
            ErrorCode = "host_restarted",
            Checks = [new CodingTaskCheckResult("dotnet-test", "failed", 1, 5, "x", Failure("check_failed"))],
        };

        Assert.Equal("host_restarted", CodingTaskResultBuilder.Build(task)!.Failure!.Code);
    }

    [Fact]
    public void Build_ManyChecks_StaysWithinTheEvidenceLimitAndValidates()
    {
        var checks = Enumerable.Range(0, 100)
            .Select(i => new CodingTaskCheckResult($"check-{i}", "passed", 0, 1, "ok", null))
            .ToArray();
        var task = Rich(CodingTaskStatus.Quarantined) with { Checks = checks, PromotionBlocked = true, TripwireFindings = "git_hooks_changed" };

        var result = CodingTaskResultBuilder.Build(task)!;

        Assert.Equal(DevelopmentContractLimits.MaxEvidenceEntries, result.Evidence.Count);
        Assert.Contains("38 check evidence entries omitted", result.Summary, StringComparison.Ordinal);
        Assert.Empty(result.Validate());
    }

    [Fact]
    public void Build_EmptyPatchQuarantine_HasNoDiffEvidenceAndSaysItIsBlocked()
    {
        var task = Rich(CodingTaskStatus.Quarantined) with
        {
            PatchSha256 = null,
            PatchBytes = 0,
            FilesChanged = 0,
            PatchFiles = null,
            Checks = null,
            PromotionBlocked = true,
            ErrorCode = "patch_empty",
        };

        var result = CodingTaskResultBuilder.Build(task)!;

        Assert.Equal(DevelopmentResultStatus.AwaitingApproval, result.Status);
        Assert.DoesNotContain(result.Evidence, e => e.Kind == EvidenceKinds.Diff);
        Assert.Contains("the patch is empty", result.Summary, StringComparison.Ordinal);
        Assert.Empty(result.Validate());
    }

    [Fact]
    public void Build_JsonCarriesNoAbsolutePathOrCloneRoot()
    {
        var clone = Path.Combine(Path.GetTempPath(), "rz-clone-root", "coding-tasks");
        var task = Rich(CodingTaskStatus.Failed) with
        {
            ErrorCode = clone, // a hostile stored reason that looks like a path
            ResultExcerpt = "see " + clone,
            PatchFiles = [clone + Path.DirectorySeparatorChar + "x.cs", "src/a.cs"],
        };

        var json = JsonSerializer.Serialize(CodingTaskResultBuilder.Build(task), RyzhukJson.Options);

        Assert.DoesNotContain("rz-clone-root", json, StringComparison.Ordinal);
        Assert.Contains("\"status\":\"failed\"", json, StringComparison.Ordinal);
    }

    private static StructuredFailure Failure(string code, string? checkId = null) => new()
    {
        Code = code,
        Message = "constant",
        Details = new Dictionary<string, string> { ["check_id"] = checkId ?? "dotnet-build" },
    };

    private static CodingTaskRecord Record(CodingTaskStatus status) =>
        CodingTaskRecord.CreatePending(
            "ct-" + new string('c', 12), "a prompt", "ryzhuk-assistant", new string('a', 40), CodingAgentProvider.ClaudeCode,
            CodingTaskLimits.Default, "approval-1", new DateTimeOffset(2026, 10, 14, 10, 0, 0, TimeSpan.Zero))
        with
        { Status = status };

    /// <summary>A task with everything the builder can use: a patch, its files, a passed check and a clean findings list.</summary>
    private static CodingTaskRecord Rich(CodingTaskStatus status) =>
        Record(status) with
        {
            PatchSha256 = PatchSha,
            PatchBytes = PatchBytes.Length,
            FilesChanged = 1,
            PatchFiles = ["src/a.cs"],
            Checks = [new CodingTaskCheckResult("dotnet-test", "passed", 0, 1200, "Passed! 42 tests", null)],
            ErrorCode = status == CodingTaskStatus.Cancelled ? "cancelled_by_owner" : null,
        };
}
