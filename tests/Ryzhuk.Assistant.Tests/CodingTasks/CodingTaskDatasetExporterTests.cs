using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-029: the dataset export. Real SQLite store, real approvals and audit ledger in a temp root, the real published secret
/// patterns; only the redaction-failure cases swap the redactor.
/// </summary>
public sealed class CodingTaskDatasetExporterTests : IDisposable
{
    // An AWS-style key id assembled at run time, so no secret-shaped literal sits in the source.
    private static readonly string SecretCanary = "AKIA" + "IOSFODNN7EXAMPLE";

    private static readonly string[] AllowedKeys =
    [
        "schema", "schema_version", "task_id", "label", "status", "created_at", "updated_at", "agent", "prompt", "prompt_omitted",
        "result_excerpt", "result_excerpt_omitted", "patch", "patch_omitted", "patch_truncated", "patch_sha256", "files_changed",
        "duration_ms", "estimated_cost_usd", "error_code", "prior_failures",
    ];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-assistant-dataset-" + Guid.NewGuid().ToString("n"));
    private readonly SecretRedactor _redactor = SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));
    private readonly SqliteCodingTaskStore _store;
    private readonly AuditLedger _audit;
    private readonly DatasetSeeder _seeder;
    private readonly CodingTaskPaths _paths;
    private readonly ApprovalsService _approvals;
    private readonly ApprovalStore _approvalStore;
    private readonly AssistantDataPaths _data;

    // A stand-in user profile, outside the data root, so the home scrubbing is deterministic on every machine.
    private readonly string _home = Path.Combine(Path.GetTempPath(), "rz-home-" + Guid.NewGuid().ToString("n"), "alice");

    public CodingTaskDatasetExporterTests()
    {
        _data = new AssistantDataPaths(_root, Path.Combine(_root, "missions"), _root + "-work");
        _paths = new CodingTaskPaths(_data);
        _store = new SqliteCodingTaskStore(_data);
        _audit = new AuditLedger(_data);
        _approvalStore = new ApprovalStore(_data);
        _approvals = new ApprovalsService(_approvalStore, _audit, new AssistantEventBus());
        _seeder = new DatasetSeeder(_store, _approvals, _approvalStore, _paths);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        TestDirectories.DeleteRecursive(_root);
        TestDirectories.DeleteRecursive(_root + "-work");
    }

    [Fact]
    public async Task Adopted_IsApproved_WithRedactedPromptPatchAndResult()
    {
        var task = _seeder.Seed(
            CodingTaskStatus.Adopted,
            prompt: $"use key {SecretCanary} to deploy",
            patch: $"diff --git a/x b/x\n+key = {SecretCanary}\n",
            resultExcerpt: $"done with {SecretCanary}");

        var (body, summary) = await ExportAsync();

        var line = Assert.Single(Lines(body));
        Assert.DoesNotContain(SecretCanary, body, StringComparison.Ordinal);
        Assert.Equal("approved", line.GetProperty("label").GetString());
        Assert.Equal("adopted", line.GetProperty("status").GetString());
        Assert.Equal("rz.data.coding_task_example", line.GetProperty("schema").GetString());
        Assert.Equal("1.0", line.GetProperty("schema_version").GetString());
        Assert.Equal(task.Id, line.GetProperty("task_id").GetString());
        Assert.Contains("[REDACTED:aws-access-key-id]", line.GetProperty("prompt").GetString(), StringComparison.Ordinal);
        Assert.Contains("[REDACTED:aws-access-key-id]", line.GetProperty("patch").GetString(), StringComparison.Ordinal);
        Assert.Contains("[REDACTED:aws-access-key-id]", line.GetProperty("result_excerpt").GetString(), StringComparison.Ordinal);
        Assert.False(line.TryGetProperty("prompt_omitted", out _));
        Assert.Equal(2, line.GetProperty("files_changed").GetInt32());
        Assert.Equal(3000, line.GetProperty("duration_ms").GetInt64());
        Assert.Equal(0.25m, line.GetProperty("estimated_cost_usd").GetDecimal());
        Assert.Equal("claude_code", line.GetProperty("agent").GetString());
        Assert.Equal(new CodingTaskDatasetSummary(1, 1, 0, 0, 0, summary.Sha256), summary);
    }

    [Fact]
    public async Task Discarded_IsRejected_PromptKept_PatchUnavailable()
    {
        _seeder.Seed(CodingTaskStatus.Discarded, prompt: "rename the module");

        var (body, summary) = await ExportAsync();

        var line = Assert.Single(Lines(body));
        Assert.Equal("rejected", line.GetProperty("label").GetString());
        Assert.Equal("discarded", line.GetProperty("status").GetString());
        Assert.Equal("rename the module", line.GetProperty("prompt").GetString());
        Assert.Equal(JsonValueKind.Null, line.GetProperty("patch").ValueKind);
        Assert.Equal("unavailable", line.GetProperty("patch_omitted").GetString());
        Assert.Equal(1, summary.RejectedCount);
        Assert.Equal(0, summary.OmittedPromptCount);
    }

    [Fact]
    public async Task Denied_IsRejected_PromptNull_NotApproved()
    {
        _seeder.Seed(CodingTaskStatus.Denied, prompt: "PROMPT-NEVER-APPROVED " + SecretCanary, approval: ApprovalState.Denied);

        var (body, summary) = await ExportAsync();

        var line = Assert.Single(Lines(body));
        Assert.Equal("rejected", line.GetProperty("label").GetString());
        Assert.Equal("denied", line.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, line.GetProperty("prompt").ValueKind);
        Assert.Equal("not_approved", line.GetProperty("prompt_omitted").GetString());
        Assert.DoesNotContain("PROMPT-NEVER-APPROVED", body, StringComparison.Ordinal);
        Assert.Equal(1, summary.OmittedPromptCount);
    }

    [Theory]
    [InlineData(ApprovalState.Pending)]
    [InlineData(ApprovalState.Denied)]
    [InlineData(ApprovalState.Postponed)]
    public async Task Adopted_WithRunApprovalNotApproved_OmitsPromptResultAndPatch(ApprovalState state)
    {
        _seeder.Seed(CodingTaskStatus.Adopted, prompt: "SHOULD-NOT-LEAK", resultExcerpt: "RESULT-NOT-LEAK", approval: state);

        var (body, summary) = await ExportAsync();

        Assert.DoesNotContain("SHOULD-NOT-LEAK", body, StringComparison.Ordinal);
        Assert.DoesNotContain("RESULT-NOT-LEAK", body, StringComparison.Ordinal);
        var line = Assert.Single(Lines(body));
        Assert.Equal("not_approved", line.GetProperty("prompt_omitted").GetString());
        Assert.Equal("not_approved", line.GetProperty("result_excerpt_omitted").GetString());
        Assert.Equal("not_approved", line.GetProperty("patch_omitted").GetString());
        Assert.Equal(1, summary.OmittedPromptCount);
    }

    [Fact]
    public async Task Adopted_WithRunApprovalOfAnotherHash_OmitsPrompt()
    {
        _seeder.Seed(CodingTaskStatus.Adopted, prompt: "HASH-MISMATCH-PROMPT", approvalHashOverride: new string('0', 64));

        var (body, _) = await ExportAsync();

        Assert.DoesNotContain("HASH-MISMATCH-PROMPT", body, StringComparison.Ordinal);
        Assert.Equal("not_approved", Assert.Single(Lines(body)).GetProperty("prompt_omitted").GetString());
    }

    [Theory]
    [InlineData(CodingTaskStatus.Adopted)]
    [InlineData(CodingTaskStatus.Discarded)]
    public async Task ApprovedApprovalOfAnotherActionKind_OmitsPrompt(CodingTaskStatus status)
    {
        _seeder.Seed(status, prompt: "WRONG-ACTION-PROMPT", approvalActionKindOverride: "fs.write");

        var (body, summary) = await ExportAsync();

        Assert.DoesNotContain("WRONG-ACTION-PROMPT", body, StringComparison.Ordinal);
        Assert.Equal("not_approved", Assert.Single(Lines(body)).GetProperty("prompt_omitted").GetString());
        Assert.Equal(1, summary.OmittedPromptCount);
    }

    [Theory]
    [InlineData(CodingTaskStatus.Adopted)]
    [InlineData(CodingTaskStatus.Discarded)]
    public async Task ApprovedApprovalOfAnotherTask_OmitsPrompt(CodingTaskStatus status)
    {
        _seeder.Seed(status, prompt: "OTHER-TASK-PROMPT", approvalResourceRefOverride: "coding_task:" + CodingTaskIds.New());

        var (body, summary) = await ExportAsync();

        Assert.DoesNotContain("OTHER-TASK-PROMPT", body, StringComparison.Ordinal);
        Assert.Equal("not_approved", Assert.Single(Lines(body)).GetProperty("prompt_omitted").GetString());
        Assert.Equal(1, summary.OmittedPromptCount);
    }

    [Theory]
    [InlineData(CodingTaskStatus.Adopted)]
    [InlineData(CodingTaskStatus.Discarded)]
    public async Task PromptTamperedInTheDatabaseAfterApproval_IsNeverExported(CodingTaskStatus status)
    {
        var task = _seeder.Seed(status, prompt: "APPROVED-PROMPT");
        using (var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _data.DatabasePath }.ToString()))
        {
            using var update = connection.CreateCommand();
            update.CommandText = "UPDATE coding_tasks SET prompt = $prompt WHERE id = $id";
            update.Parameters.AddWithValue("$prompt", "TAMPERED-PROMPT");
            update.Parameters.AddWithValue("$id", task.Id);
            Assert.Equal(1, update.ExecuteNonQuery());
        }

        var (body, summary) = await ExportAsync();

        Assert.DoesNotContain("TAMPERED-PROMPT", body, StringComparison.Ordinal);
        Assert.DoesNotContain("APPROVED-PROMPT", body, StringComparison.Ordinal);
        var line = Assert.Single(Lines(body));
        Assert.Equal(JsonValueKind.Null, line.GetProperty("prompt").ValueKind);
        Assert.Equal("not_approved", line.GetProperty("prompt_omitted").GetString());
        Assert.Equal(1, summary.OmittedPromptCount);
    }

    [Theory]
    [InlineData(CodingTaskStatus.Failed)]
    [InlineData(CodingTaskStatus.TimedOut)]
    [InlineData(CodingTaskStatus.Cancelled)]
    [InlineData(CodingTaskStatus.Expired)]
    [InlineData(CodingTaskStatus.PendingApproval)]
    [InlineData(CodingTaskStatus.Queued)]
    [InlineData(CodingTaskStatus.Quarantined)]
    public async Task UndecidedOrFailedTasks_AreExcluded(CodingTaskStatus status)
    {
        _seeder.Seed(status, prompt: "EXCLUDED-PROMPT");

        var (body, summary) = await ExportAsync();

        Assert.Equal("", body);
        Assert.Equal(0, summary.Count);
    }

    [Theory]
    [InlineData("throw")]
    [InlineData("incomplete")]
    public async Task RedactionFailure_OmitsEveryTextField_FailClosed(string mode)
    {
        _seeder.Seed(
            CodingTaskStatus.Adopted,
            prompt: "UNREDACTED-PROMPT",
            patch: "diff --git a/x b/x\n+UNREDACTED-PATCH\n",
            resultExcerpt: "UNREDACTED-RESULT",
            priorFailures: [new PriorFailure("check_failed", "UNREDACTED-FAILURE", 1, "open", DateTimeOffset.UtcNow)]);
        Func<string, RedactionResult> redact = mode == "throw"
            ? _ => throw new RegexMatchTimeoutException()
            : text => new RedactionResult(text, false);

        var (body, summary) = await ExportAsync(redact: redact);

        Assert.DoesNotContain("UNREDACTED", body, StringComparison.Ordinal);
        var line = Assert.Single(Lines(body));
        Assert.Equal("redaction_failed", line.GetProperty("prompt_omitted").GetString());
        Assert.Equal("redaction_failed", line.GetProperty("result_excerpt_omitted").GetString());
        Assert.Equal("redaction_failed", line.GetProperty("patch_omitted").GetString());
        Assert.Equal(JsonValueKind.Null, line.GetProperty("prompt").ValueKind);
        Assert.Equal(JsonValueKind.Null, line.GetProperty("patch").ValueKind);
        var failure = Assert.Single(line.GetProperty("prior_failures").EnumerateArray());
        Assert.Equal("check_failed", failure.GetProperty("code").GetString());
        Assert.Equal(JsonValueKind.Null, failure.GetProperty("message").ValueKind);
        Assert.Equal(4, summary.RedactionFailedCount);
        Assert.Equal(1, summary.OmittedPromptCount);
    }

    [Fact]
    public async Task PriorFailures_AreCodesAndRedactedMessages()
    {
        _seeder.Seed(
            CodingTaskStatus.Adopted,
            priorFailures: [new PriorFailure("task_timeout", $"leaked {SecretCanary}", 2, "open", DateTimeOffset.UtcNow)]);

        var (body, _) = await ExportAsync();

        Assert.DoesNotContain(SecretCanary, body, StringComparison.Ordinal);
        var failure = Assert.Single(Assert.Single(Lines(body)).GetProperty("prior_failures").EnumerateArray());
        Assert.Equal(["code", "message"], failure.EnumerateObject().Select(p => p.Name));
        Assert.Equal("leaked [REDACTED:aws-access-key-id]", failure.GetProperty("message").GetString());
    }

    [Fact]
    public async Task HostPaths_AreScrubbedFromResultPatchAndPriorFailures_AfterRedaction()
    {
        var dataSlash = _root.Replace('\\', '/');
        var dataEscaped = _root.Replace("\\", "\\\\");
        var work = _root + "-work";
        _seeder.Seed(
            CodingTaskStatus.Adopted,
            prompt: $"look at {_root} first",
            patch: $"diff --git a/x b/x\n+log = \"{dataEscaped}\\\\audit\" and {_home.ToUpperInvariant()}/.ssh/config and {work}\n",
            resultExcerpt: $"wrote {dataSlash}/coding/x.patch from {_home}\\proj",
            priorFailures: [new PriorFailure("check_failed", $"cannot open {_root.ToLowerInvariant()}\\assistant.db or {_home}", 1, "open", DateTimeOffset.UtcNow)]);

        var (body, summary) = await ExportAsync();

        foreach (var hostPath in new[] { _root, dataSlash, dataEscaped, work, _home, _home.Replace('\\', '/'), _home.Replace("\\", "\\\\") })
        {
            Assert.DoesNotContain(hostPath, body, StringComparison.OrdinalIgnoreCase);
        }

        var line = Assert.Single(Lines(body));
        Assert.Equal("look at <data> first", line.GetProperty("prompt").GetString());
        Assert.Equal("wrote <data>/coding/x.patch from <home>\\proj", line.GetProperty("result_excerpt").GetString());
        var patch = line.GetProperty("patch").GetString()!;
        Assert.Contains("<data>", patch, StringComparison.Ordinal);
        Assert.Contains("<home>/.ssh/config", patch, StringComparison.Ordinal);
        var failure = Assert.Single(line.GetProperty("prior_failures").EnumerateArray());
        Assert.Equal("cannot open <data>\\assistant.db or <home>", failure.GetProperty("message").GetString());
        Assert.Equal(0, summary.RedactionFailedCount);
    }

    [Fact]
    public async Task PathsAreScrubbed_AfterRedaction_NotInsteadOfIt()
    {
        _seeder.Seed(CodingTaskStatus.Adopted, resultExcerpt: $"{_root}\\run uses {SecretCanary}");

        var (body, _) = await ExportAsync();

        Assert.DoesNotContain(SecretCanary, body, StringComparison.Ordinal);
        Assert.Equal(
            "<data>\\run uses [REDACTED:aws-access-key-id]",
            Assert.Single(Lines(body)).GetProperty("result_excerpt").GetString());
    }

    [Fact]
    public async Task LongPatch_IsCappedOnACharacterBoundary_AndHashIsOfTheOriginal()
    {
        // 3-byte characters: 100 000 of them are 300 000 bytes, over the 256 KiB cap, and 262 144 is not a multiple of 3.
        var patch = "diff --git a/x b/x\n+" + new string('€', 100_000) + "\n";
        var task = _seeder.Seed(CodingTaskStatus.Adopted, patch: patch);
        var originalSha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(patch)));

        var (body, _) = await ExportAsync();

        var line = Assert.Single(Lines(body));
        var exported = line.GetProperty("patch").GetString()!;
        Assert.True(line.GetProperty("patch_truncated").GetBoolean());
        Assert.True(Encoding.UTF8.GetByteCount(exported) <= CodingTaskDatasetExporter.MaxPatchBytes);
        Assert.True(Encoding.UTF8.GetByteCount(exported) > CodingTaskDatasetExporter.MaxPatchBytes - 4);
        Assert.DoesNotContain('�', exported);
        Assert.StartsWith("diff --git a/x b/x\n+", exported, StringComparison.Ordinal);
        Assert.Equal(originalSha, line.GetProperty("patch_sha256").GetString());
        Assert.Equal(task.PatchSha256, line.GetProperty("patch_sha256").GetString());
    }

    [Fact]
    public async Task ShortPatch_IsNotFlaggedTruncated()
    {
        _seeder.Seed(CodingTaskStatus.Adopted);

        var (body, _) = await ExportAsync();

        Assert.False(Assert.Single(Lines(body)).TryGetProperty("patch_truncated", out _));
    }

    [Fact]
    public async Task TamperedPatchOnDisk_IsNeverExported()
    {
        var task = _seeder.Seed(CodingTaskStatus.Adopted, patch: "diff --git a/x b/x\n+original\n");
        File.WriteAllText(Path.Combine(_paths.QuarantineDir(task.Id), "result.patch"), "diff --git a/x b/x\n+TAMPERED\n");

        var (body, _) = await ExportAsync();

        Assert.DoesNotContain("TAMPERED", body, StringComparison.Ordinal);
        Assert.Equal("unavailable", Assert.Single(Lines(body)).GetProperty("patch_omitted").GetString());
    }

    [Fact]
    public async Task EveryLine_UsesOnlyTheAllowList_AndNoHostPath()
    {
        _seeder.Seed(CodingTaskStatus.Adopted, resultExcerpt: "ok");
        _seeder.Seed(CodingTaskStatus.Discarded);
        _seeder.Seed(CodingTaskStatus.Denied, approval: ApprovalState.Denied);

        var (body, _) = await ExportAsync();

        foreach (var line in Lines(body))
        {
            Assert.All(line.EnumerateObject().Select(p => p.Name), name => Assert.Contains(name, AllowedKeys));
        }

        Assert.DoesNotContain(_root, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Path.GetTempPath().TrimEnd('\\', '/'), body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("appr-", body, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "run_approval", "resource_hash", "repository", "base_sha", "write_tree", "worktree", "token" })
        {
            Assert.DoesNotContain(forbidden, body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Lines_AreIndependentJson_OldestFirst_NewlineTerminated()
    {
        var now = DateTimeOffset.UtcNow;
        var third = _seeder.Seed(CodingTaskStatus.Adopted, createdAt: now.AddMinutes(-1));
        var first = _seeder.Seed(CodingTaskStatus.Denied, createdAt: now.AddMinutes(-30), approval: ApprovalState.Denied);
        var second = _seeder.Seed(CodingTaskStatus.Discarded, createdAt: now.AddMinutes(-10));

        var (body, _) = await ExportAsync();

        Assert.EndsWith("\n", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", body, StringComparison.Ordinal);
        var rawLines = body.TrimEnd('\n').Split('\n');
        Assert.Equal(3, rawLines.Length);
        Assert.Equal([first.Id, second.Id, third.Id], rawLines.Select(l => JsonDocument.Parse(l).RootElement.GetProperty("task_id").GetString()));
    }

    [Fact]
    public async Task LabelFilter_SelectsApprovedOrRejected()
    {
        var adopted = _seeder.Seed(CodingTaskStatus.Adopted);
        var discarded = _seeder.Seed(CodingTaskStatus.Discarded);
        var denied = _seeder.Seed(CodingTaskStatus.Denied, approval: ApprovalState.Denied);

        var (approvedBody, approved) = await ExportAsync(new CodingTaskDatasetQuery("approved", null, null, 1000));
        var (rejectedBody, rejected) = await ExportAsync(new CodingTaskDatasetQuery("rejected", null, null, 1000));
        var (_, both) = await ExportAsync();

        Assert.Equal([adopted.Id], Lines(approvedBody).Select(l => l.GetProperty("task_id").GetString()));
        Assert.Equal(new[] { discarded.Id, denied.Id }.Order(), Lines(rejectedBody).Select(l => l.GetProperty("task_id").GetString()!).Order());
        Assert.Equal((1, 0), (approved.ApprovedCount, approved.RejectedCount));
        Assert.Equal((0, 2), (rejected.ApprovedCount, rejected.RejectedCount));
        Assert.Equal(3, both.Count);
    }

    [Fact]
    public async Task SinceUntil_BoundCreationTime_SinceInclusiveUntilExclusive()
    {
        var t0 = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        var early = _seeder.Seed(CodingTaskStatus.Adopted, createdAt: t0.AddDays(-5));
        var edge = _seeder.Seed(CodingTaskStatus.Adopted, createdAt: t0);
        var inside = _seeder.Seed(CodingTaskStatus.Adopted, createdAt: t0.AddDays(1));
        var late = _seeder.Seed(CodingTaskStatus.Adopted, createdAt: t0.AddDays(2));

        var (body, _) = await ExportAsync(new CodingTaskDatasetQuery(null, t0, t0.AddDays(2), 1000));

        Assert.Equal([edge.Id, inside.Id], Lines(body).Select(l => l.GetProperty("task_id").GetString()));
        Assert.DoesNotContain(early.Id, body, StringComparison.Ordinal);
        Assert.DoesNotContain(late.Id, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Limit_CapsTheCount_KeepingTheOldest_AcrossPages()
    {
        var start = DateTimeOffset.UtcNow.AddHours(-5);
        var ids = new List<string>();
        for (var i = 0; i < 103; i++)
        {
            ids.Add(_seeder.Seed(CodingTaskStatus.Denied, createdAt: start.AddSeconds(i), approval: ApprovalState.Denied).Id);
        }

        var (all, allSummary) = await ExportAsync();
        var (limited, limitedSummary) = await ExportAsync(new CodingTaskDatasetQuery(null, null, null, 101));

        Assert.Equal(103, allSummary.Count);
        Assert.Equal(ids, Lines(all).Select(l => l.GetProperty("task_id").GetString()));
        Assert.Equal(101, limitedSummary.Count);
        Assert.Equal(ids.Take(101), Lines(limited).Select(l => l.GetProperty("task_id").GetString()));
    }

    [Fact]
    public async Task Audit_HasCountsAndBodyHash_NoContent()
    {
        _seeder.Seed(CodingTaskStatus.Adopted, prompt: "AUDIT-CANARY-PROMPT " + SecretCanary, patch: "diff\n+AUDIT-CANARY-PATCH\n");
        _seeder.Seed(CodingTaskStatus.Denied, approval: ApprovalState.Denied);
        var since = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var (body, summary) = await ExportAsync(new CodingTaskDatasetQuery(null, since, null, 500));

        var record = Assert.Single(_audit.ReadAll(), r => r.Action == CodingTaskDatasetExporter.AuditAction && r.Outcome == "allow");
        using var detail = JsonDocument.Parse(record.Detail);
        var root = detail.RootElement;
        Assert.Equal(2, root.GetProperty("count").GetInt32());
        Assert.Equal(1, root.GetProperty("approved_count").GetInt32());
        Assert.Equal(1, root.GetProperty("rejected_count").GetInt32());
        Assert.Equal(1, root.GetProperty("omitted_prompt_count").GetInt32());
        Assert.Equal(0, root.GetProperty("redaction_failed_count").GetInt32());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body))), root.GetProperty("sha256").GetString());
        Assert.Equal(summary.Sha256, root.GetProperty("sha256").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("label").ValueKind);
        Assert.StartsWith("2020-01-01", root.GetProperty("since").GetString(), StringComparison.Ordinal);
        Assert.Equal(500, root.GetProperty("limit").GetInt32());
        Assert.DoesNotContain("AUDIT-CANARY", record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretCanary, record.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailureWhileWriting_IsAudited_WithoutBodyHash_AndRethrown()
    {
        _seeder.Seed(CodingTaskStatus.Denied, approval: ApprovalState.Denied);
        var exporter = NewExporter(_redactor.RedactChunked);

        await Assert.ThrowsAsync<IOException>(
            () => exporter.WriteAsync(() => new ThrowingStream(), new CodingTaskDatasetQuery(null, null, null, 10), CancellationToken.None));

        var records = _audit.ReadAll().Where(r => r.Action == CodingTaskDatasetExporter.AuditAction).ToList();
        Assert.Equal(["started", "error"], records.Select(r => r.Outcome));
        using var detail = JsonDocument.Parse(records[1].Detail);
        Assert.Equal(JsonValueKind.Null, detail.RootElement.GetProperty("sha256").ValueKind);
    }

    [Fact]
    public async Task StartedAudit_IsWrittenBeforeTheOutputIsOpened_WithFiltersOnly()
    {
        _seeder.Seed(CodingTaskStatus.Adopted, prompt: "STARTED-CANARY-PROMPT");
        var since = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var exporter = NewExporter(_redactor.RedactChunked);
        using var stream = new MemoryStream();
        string? outcomesWhenOpened = null;

        await exporter.WriteAsync(
            () =>
            {
                outcomesWhenOpened = string.Join(",", _audit.ReadAll().Where(r => r.Action == CodingTaskDatasetExporter.AuditAction).Select(r => r.Outcome));
                return stream;
            },
            new CodingTaskDatasetQuery("approved", since, null, 25),
            CancellationToken.None);

        Assert.Equal("started", outcomesWhenOpened);
        var records = _audit.ReadAll().Where(r => r.Action == CodingTaskDatasetExporter.AuditAction).ToList();
        Assert.Equal(["started", "allow"], records.Select(r => r.Outcome));
        using var detail = JsonDocument.Parse(records[0].Detail);
        Assert.Equal(["label", "since", "until", "limit"], detail.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal("approved", detail.RootElement.GetProperty("label").GetString());
        Assert.StartsWith("2020-01-01", detail.RootElement.GetProperty("since").GetString(), StringComparison.Ordinal);
        Assert.Equal(25, detail.RootElement.GetProperty("limit").GetInt32());
        Assert.DoesNotContain("STARTED-CANARY", records[0].Detail, StringComparison.Ordinal);
        Assert.Contains("sha256", records[1].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnavailableLedger_FailsBeforeAnythingIsOpenedOrWritten()
    {
        _seeder.Seed(CodingTaskStatus.Adopted, prompt: "NEVER-STREAMED");
        BreakAuditLedger();
        var exporter = NewExporter(_redactor.RedactChunked);
        var opened = false;

        var ex = await Assert.ThrowsAsync<CodingTaskDatasetAuditUnavailableException>(
            () => exporter.WriteAsync(
                () =>
                {
                    opened = true;
                    return new MemoryStream();
                },
                new CodingTaskDatasetQuery(null, null, null, 10),
                CancellationToken.None));

        Assert.False(opened);
        Assert.NotNull(ex.InnerException);
    }

    /// <summary>Replaces the audit file with a directory, so that every later append fails.</summary>
    private void BreakAuditLedger()
    {
        TestDirectories.ReplaceFileWithDirectory(_data.AuditLogPath);
    }

    [Theory]
    [InlineData(null, null, null, null, true, null, 1000)]
    [InlineData("approved", null, null, null, true, "approved", 1000)]
    [InlineData("rejected", "2026-10-01", "2026-10-02T00:00:00Z", "5", true, "rejected", 5)]
    [InlineData(null, null, null, "10000", true, null, 10000)]
    [InlineData(null, null, null, "999999", true, null, 10000)]
    [InlineData("everything", null, null, null, false, null, 0)]
    [InlineData("APPROVED", null, null, null, false, null, 0)]
    [InlineData(null, "2026-10-01T08:30:00+02:00", "2026-10-02T08:30:00.1234567-05:00", null, true, null, 1000)]
    [InlineData(null, "2026-10-01T08:30:00", "2026-10-02T08:30:00.5Z", null, true, null, 1000)]
    [InlineData(null, "yesterday", null, null, false, null, 0)]
    [InlineData(null, "10/15/2026", null, null, false, null, 0)]
    [InlineData(null, null, "Oct 15 2026", null, false, null, 0)]
    [InlineData(null, "15 October 2026", null, null, false, null, 0)]
    [InlineData(null, "2026-10-15 08:30", null, null, false, null, 0)]
    [InlineData(null, "20261015", null, null, false, null, 0)]
    [InlineData(null, "2026-10", null, null, false, null, 0)]
    [InlineData(null, null, "2026-13-45", null, false, null, 0)]
    [InlineData(null, "2026-10-02", "2026-10-01", null, false, null, 0)]
    [InlineData(null, "2026-10-01", "2026-10-01", null, false, null, 0)]
    [InlineData(null, null, null, "0", false, null, 0)]
    [InlineData(null, null, null, "-3", false, null, 0)]
    [InlineData(null, null, null, "abc", false, null, 0)]
    [InlineData(null, null, null, "99999999999999999999", false, null, 0)]
    public void Query_Parse(string? label, string? since, string? until, string? limit, bool valid, string? expectedLabel, int expectedLimit)
    {
        var ok = CodingTaskDatasetQuery.TryParse(label, since, until, limit, out var query);

        Assert.Equal(valid, ok);
        if (valid)
        {
            Assert.Equal(expectedLabel, query.Label);
            Assert.Equal(expectedLimit, query.Limit);
            Assert.Equal(since is null, query.Since is null);
            Assert.Equal(until is null, query.Until is null);
        }
    }

    // ------------------------------------------------------------------ harness

    private CodingTaskDatasetExporter NewExporter(Func<string, RedactionResult> redact) => new(_store, _approvals, _paths, _audit, redact, _home);

    private async Task<(string Body, CodingTaskDatasetSummary Summary)> ExportAsync(
        CodingTaskDatasetQuery? query = null, Func<string, RedactionResult>? redact = null)
    {
        using var stream = new MemoryStream();
        var summary = await NewExporter(redact ?? _redactor.RedactChunked)
            .WriteAsync(() => stream, query ?? new CodingTaskDatasetQuery(null, null, null, CodingTaskDatasetQuery.DefaultLimit), CancellationToken.None);
        return (Encoding.UTF8.GetString(stream.ToArray()), summary);
    }

    private static List<JsonElement> Lines(string body) =>
        body.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement).ToList();

    private sealed class ThrowingStream : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("client gone");

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new IOException("client gone");
    }
}
