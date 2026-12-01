using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Orchestration;

/// <summary>TASK-046a: <see cref="ExecutionService"/> records who asked what of whom (ids, lengths, outcome), never the text of the answer.</summary>
public sealed class AgentMessageRecordingTests
{
    private const string Project = "gol-0123456789ab";
    private const string Activity = "act-0123456789ab";
    private const string OutputSentinel = "RUN-OUTPUT-SENTINEL-8841";

    private static TaskPackage Package(string goal = "Riassumi le novità del progetto") =>
        ExecutorRig.Package(goal: goal) with { ProjectId = Project, ActivityId = Activity };

    private static ExecutorRig ReadyRig()
    {
        var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        return rig;
    }

    private static IReadOnlyList<AgentMessage> Chronological(ExecutorRig rig, string? correlation = null) =>
        [.. rig.AgentMessages.Query(new AgentMessageFilter(CorrelationId: correlation, Limit: 200)).Reverse()];

    [Fact]
    public async Task CompletedRun_RecordsRequestAndResult()
    {
        using var rig = ReadyRig();
        rig.StrongClient.CostEur = 0.04m;

        var result = await rig.Service.RunBestAsync(Package(), ExecutorRig.Owner, "corr-best", CancellationToken.None);

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        var messages = Chronological(rig);
        Assert.Equal(2, messages.Count);
        var (request, answer) = (messages[0], messages[1]);
        Assert.Equal((AgentMessageKinds.Request, "assistant", result.ExecutorId, (string?)null), (request.Kind, request.Sender, request.Recipient, request.Certainty));
        Assert.Equal((AgentMessageKinds.Result, result.ExecutorId, "assistant"), (answer.Kind, answer.Sender, answer.Recipient));
        Assert.Equal(["corr-best", "corr-best"], messages.Select(m => m.CorrelationId));
        Assert.All(messages, m => Assert.Equal((result.RunId, Project, Activity), (m.RunId, m.ProjectId, m.ActivityId)));
        // Fresh runs are Unverified: "alta" is only reachable through the brain's verdict (see the next test).
        Assert.Equal(AgentCertainty.Media, answer.Certainty);
        Assert.Equal("obiettivo 31 car.; contesto 15 car.; criteri 25 car.; schema 12 car.", request.Visibility);
        Assert.StartsWith("Completed ok", answer.Summary, StringComparison.Ordinal);
        Assert.Contains(result.ArtifactId!, answer.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AcceptedVerdict_AppendsAHighCertaintyMessageForTheSameRun()
    {
        using var rig = ReadyRig();
        rig.StrongClient.CostEur = 0.04m;
        var result = await rig.Service.RunBestAsync(Package(), ExecutorRig.Owner, "corr-verdict", CancellationToken.None);

        Assert.True(rig.Service.RecordVerdict(result.RunId, ExecutionVerdict.Accepted, ExecutorRig.Owner));

        var verdict = Chronological(rig).Last();
        Assert.Equal((AgentMessageKinds.Verdict, "assistant", result.ExecutorId, AgentCertainty.Alta), (verdict.Kind, verdict.Sender, verdict.Recipient, verdict.Certainty));
        Assert.Equal((result.RunId, "corr-verdict", Project, Activity), (verdict.RunId, verdict.CorrelationId, verdict.ProjectId, verdict.ActivityId));
        Assert.Equal(3, Chronological(rig).Count);

        Assert.True(rig.Service.RecordVerdict(result.RunId, ExecutionVerdict.Rejected, ExecutorRig.Owner));
        Assert.Equal(AgentCertainty.Bassa, Chronological(rig).Last().Certainty);
    }

    [Fact]
    public void RejectedVerdictOfAnUnknownRun_RecordsNothing()
    {
        using var rig = ReadyRig();

        Assert.False(rig.Service.RecordVerdict("run-000000000000", ExecutionVerdict.Rejected, ExecutorRig.Owner));

        Assert.Empty(rig.AgentMessages.Query(new AgentMessageFilter()));
    }

    public static TheoryData<ExecutionStatus, ExecutionVerdict, string?> CertaintyTable()
    {
        var data = new TheoryData<ExecutionStatus, ExecutionVerdict, string?>();
        foreach (var status in Enum.GetValues<ExecutionStatus>())
        {
            foreach (var verdict in Enum.GetValues<ExecutionVerdict>())
            {
                string? expected = (status, verdict) switch
                {
                    (ExecutionStatus.Completed, ExecutionVerdict.Accepted) => "alta",
                    (ExecutionStatus.Completed, ExecutionVerdict.Unverified) => "media",
                    (ExecutionStatus.Completed, ExecutionVerdict.Rejected) => "bassa",
                    (ExecutionStatus.Failed, _) => "bassa",
                    _ => null,
                };
                data.Add(status, verdict, expected);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(CertaintyTable))]
    public void Certainty_FollowsStatusAndVerdict(ExecutionStatus status, ExecutionVerdict verdict, string? expected) =>
        Assert.Equal(expected, AgentCertainty.For(status, verdict));

    [Theory]
    [InlineData("completed", "media")]
    [InlineData("failed", "bassa")]
    [InlineData("refused", null)]
    [InlineData("approval", null)]
    public async Task Certainty_OfTheResultMessage_MatchesTheRealOutcome(string scenario, string? expected)
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        switch (scenario)
        {
            case "completed": rig.AllowSpend(); break;
            case "failed": rig.AllowSpend(); rig.Http.Responder = _ => new ExecutorHttpResponse(500, "{}"); break;
            case "refused": rig.AllowSpend(); rig.Policy.Outcome = PolicyOutcome.Deny; break;
        }

        var result = await rig.Service.RunAsync("anthropic-api", Package(), ExecutorRig.Owner, "corr-" + scenario, CancellationToken.None);

        var answer = Chronological(rig, "corr-" + scenario).Single(m => m.Kind == AgentMessageKinds.Result);
        Assert.Equal(expected, answer.Certainty);
        Assert.Contains(result.Status.ToString(), answer.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefusedRun_IsRecorded_WithoutSecret()
    {
        using var rig = ReadyRig();
        var goal = "usa la chiave " + ExecutorRig.Key + " per chiamare";

        var result = await rig.Service.RunAsync("anthropic-api", Package(goal), ExecutorRig.Owner, "corr-secret", CancellationToken.None);

        Assert.Equal((ExecutionStatus.Refused, ExecutionService.SecretReason), (result.Status, result.ReasonCode));
        var messages = Chronological(rig, "corr-secret");
        Assert.Equal([AgentMessageKinds.Request, AgentMessageKinds.Result], messages.Select(m => m.Kind));
        Assert.Contains("Refused secret_in_package", messages[1].Summary, StringComparison.Ordinal);
        Assert.DoesNotContain(ExecutorRig.Key, JsonSerializer.Serialize(rig.AgentMessages.Query(new AgentMessageFilter(Limit: 200))), StringComparison.Ordinal);
        Assert.DoesNotContain("chiave", messages[0].Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_Summary_IsClippedAndRedacted_AndOutputTextIsNeverStored()
    {
        using var rig = ReadyRig();
        rig.Http.Responder = _ => FakeExecutorHttp.AnthropicOk(OutputSentinel);
        var goal = "Scrivi\r\n" + new string('a', 400) + " ghp_abcdefghijklmnopqrstuvwxyz0123456789";

        var result = await rig.Service.RunAsync("anthropic-api", Package(goal), ExecutorRig.Owner, "corr-clip", CancellationToken.None);

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        var stored = JsonSerializer.Serialize(rig.AgentMessages.Query(new AgentMessageFilter(Limit: 200)));
        Assert.DoesNotContain(OutputSentinel, stored, StringComparison.Ordinal);
        Assert.Equal(OutputSentinel, rig.Service.ReadArtifact(result.ArtifactId));
        var request = Chronological(rig, "corr-clip")[0];
        Assert.Equal(AgentMessageStore.MaxSummaryChars, request.Summary.Length);
        Assert.StartsWith("Scrivi", request.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("ghp_", stored, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Redaction_RunsBeforeTheClip_SoASecretCrossingTheLimitIsNotHalfStored()
    {
        using var rig = ReadyRig();
        var goal = new string('b', 280) + " ghp_abcdefghijklmnopqrstuvwxyz0123456789";

        await rig.Service.RunAsync("anthropic-api", Package(goal), ExecutorRig.Owner, "corr-cross", CancellationToken.None);

        var request = Chronological(rig, "corr-cross")[0];
        Assert.DoesNotContain("ghp_", request.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("abcdefghij", request.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProjectIds_NotSentToExecutor()
    {
        using var rig = ReadyRig();
        var package = Package();

        Assert.DoesNotContain(Project, package.RenderPrompt(), StringComparison.Ordinal);
        Assert.DoesNotContain(Activity, package.RenderPrompt(), StringComparison.Ordinal);
        Assert.DoesNotContain(package.TextParts(), part => part.Contains(Project, StringComparison.Ordinal) || part.Contains(Activity, StringComparison.Ordinal));

        await rig.Service.RunAsync("anthropic-api", package, ExecutorRig.Owner, "corr-ids", CancellationToken.None);

        var body = Assert.Single(rig.Http.Requests).Body;
        Assert.DoesNotContain(Project, body, StringComparison.Ordinal);
        Assert.DoesNotContain(Activity, body, StringComparison.Ordinal);
        Assert.Equal(Project, Chronological(rig, "corr-ids")[0].ProjectId);
    }

    [Fact]
    public void ProjectIds_AreNotPartOfTheSerializedPackageWhenAbsent()
    {
        // The approval binding hashes the serialized package: an absent id must serialize exactly as before the fields existed.
        var json = JsonSerializer.Serialize(ExecutorRig.Package(), RyzhukJson.Options);

        Assert.DoesNotContain("project_id", json, StringComparison.Ordinal);
        Assert.DoesNotContain("activity_id", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StoreFailure_DoesNotChangeOutcome()
    {
        using var baseline = ReadyRig();
        var expected = await baseline.Service.RunAsync("anthropic-api", Package(), ExecutorRig.Owner, "corr-base", CancellationToken.None);
        using var rig = ReadyRig();
        using (var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = rig.Paths.DatabasePath }.ToString()))
        {
            using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE agent_messages";
            drop.ExecuteNonQuery();
        }

        var result = await rig.Service.RunAsync("anthropic-api", Package(), ExecutorRig.Owner, "corr-broken", CancellationToken.None);

        Assert.Equal((expected.Status, expected.ReasonCode, expected.ExecutorId), (result.Status, result.ReasonCode, result.ExecutorId));
        Assert.Equal(ExecutionStatus.Completed, result.Status);
        Assert.NotNull(rig.Service.GetResult(result.RunId));
        Assert.Single(rig.Http.Requests);
        Assert.Contains(rig.AuditOf("executor.agent_message"), r => r.Outcome == "error");
    }

    [Fact]
    public async Task StoreFailure_DoesNotOpenAGate_ARefusalStaysRefused()
    {
        using var rig = ReadyRig();
        rig.Policy.Outcome = PolicyOutcome.Deny;
        using (var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = rig.Paths.DatabasePath }.ToString()))
        {
            using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE agent_messages";
            drop.ExecuteNonQuery();
        }

        var result = await rig.Service.RunAsync("anthropic-api", Package(), ExecutorRig.Owner, "corr-gate", CancellationToken.None);

        Assert.Equal((ExecutionStatus.Refused, "policy_denied"), (result.Status, result.ReasonCode));
        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task Cancelled_Run_RecordsARequestAndAFailedResult()
    {
        using var rig = ReadyRig();
        var gate = new TaskCompletionSource();
        rig.Http.Gate = gate.Task;
        using var cts = new CancellationTokenSource();

        var run = rig.Service.RunAsync("anthropic-api", Package(), ExecutorRig.Owner, "corr-cancel", cts.Token);
        Assert.True(SpinWait.SpinUntil(() => rig.Http.Requests.Count > 0, TimeSpan.FromSeconds(30)), "the provider call never started");
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        var messages = Chronological(rig, "corr-cancel");
        Assert.Equal([AgentMessageKinds.Request, AgentMessageKinds.Result], messages.Select(m => m.Kind));
        Assert.Equal(AgentCertainty.Bassa, messages[1].Certainty);
        Assert.Contains("cancelled", messages[1].Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ApprovedRun_RecordsTheResumeUnderTheApprovalCorrelation()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);

        var first = await rig.Service.RunAsync("anthropic-api", Package(), ExecutorRig.Owner, "corr-ask", CancellationToken.None);
        Assert.Equal(ExecutionStatus.ApprovalRequired, first.Status);
        Assert.Null(Chronological(rig, "corr-ask").Single(m => m.Kind == AgentMessageKinds.Result).Certainty);

        await rig.Approvals.ApproveAsync(first.ApprovalId!, null, null, CancellationToken.None);

        var resumed = Chronological(rig, "approval-" + first.ApprovalId);
        Assert.Equal([AgentMessageKinds.Request, AgentMessageKinds.Result], resumed.Select(m => m.Kind));
        Assert.All(resumed, m => Assert.Equal((first.RunId, Project, Activity), (m.RunId, m.ProjectId, m.ActivityId)));
        Assert.Equal(AgentCertainty.Media, resumed[1].Certainty);
    }

    [Fact]
    public async Task DuplicateApproval_ResultPairsWithItsRequest()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        var first = await rig.Service.RunAsync("anthropic-api", Package(), ExecutorRig.Owner, "corr-dup1", CancellationToken.None);

        var second = await rig.Service.RunAsync("anthropic-api", Package(), ExecutorRig.Owner, "corr-dup2", CancellationToken.None);

        // The dedupe hands back the id of the run that already waits.
        Assert.Equal(first.RunId, second.RunId);
        var pair = Chronological(rig, "corr-dup2");
        Assert.Equal([AgentMessageKinds.Request, AgentMessageKinds.Result], pair.Select(m => m.Kind));
        Assert.Equal(pair[0].RunId, pair[1].RunId);
        Assert.NotEqual(first.RunId, pair[0].RunId);
        Assert.Contains("waiting " + first.RunId, pair[1].Summary, StringComparison.Ordinal);
        Assert.Null(pair[1].Certainty);
    }

    [Fact]
    public async Task ApprovalMismatch_IsRecordedAsARefusedResultUnderTheApprovalCorrelation()
    {
        using var rig = ReadyRig();
        var request = new { RunId = "run-forged", ExecutorId = "anthropic-api", Package = Package(), EstimateEur = 0.10m };
        var approval = rig.Approvals.Enqueue(
            ApprovalKind.Cost, "executor:run-forged", resourceHash: "", "owner", "forged", ExecutionService.ApprovalActionKind,
            JsonSerializer.Serialize(request, RyzhukJson.Options), snapshotRequired: false);

        await rig.Approvals.ApproveAsync(approval.Id, null, null, CancellationToken.None);

        Assert.Empty(rig.Http.Requests);
        var refusal = Assert.Single(Chronological(rig, "approval-" + approval.Id));
        Assert.Equal((AgentMessageKinds.Result, "run-forged", Project, Activity, (string?)null), (refusal.Kind, refusal.RunId, refusal.ProjectId, refusal.ActivityId, refusal.Certainty));
        Assert.Contains("Refused approval_mismatch", refusal.Summary, StringComparison.Ordinal);
    }
}
