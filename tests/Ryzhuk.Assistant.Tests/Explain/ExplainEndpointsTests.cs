using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Explain;

/// <summary>EXPLAIN1: <c>GET /v1/assistant/explain/{kind}/{id}</c> on an in-process Kestrel host built like production (real services, temp data dir).</summary>
[Trait("Category", "Slow")]
public sealed class ExplainEndpointsTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-explain-api-" + Guid.NewGuid().ToString("n"));

    public ExplainEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private static string SaveMission(OwnerApiHost host, MissionStatus status)
    {
        var id = "mission-" + Guid.NewGuid().ToString("n")[..12];
        var now = DateTimeOffset.UtcNow.ToString("O");
        host.Services.GetRequiredService<MissionStore>().Save(new MissionRecord
        {
            Id = id,
            Goal = "Riordina la cartella dei report",
            WorkingFolder = "work",
            Branch = "rz/" + id,
            BudgetCapEur = 1m,
            AcceptanceCriteria = [],
            Status = status,
            TranscriptJson = "[]",
            CreatedAt = now,
            UpdatedAt = now,
        });
        return id;
    }

    private static async Task<(HttpStatusCode Status, string Raw)> RawAsync(OwnerApiHost host, HttpRequestMessage request)
    {
        using var response = await host.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static HttpRequestMessage WithBearer(OwnerApiHost host, string token)
    {
        var request = host.Request(HttpMethod.Get, "/v1/assistant/explain/mission/mission-x", bearer: false);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    [Fact]
    public async Task Explain_Mission_FullHistory()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var id = SaveMission(host, MissionStatus.AwaitingApproval);
        Assert.Equal(MissionStatus.Completed, (await host.Services.GetRequiredService<MissionService>().ApproveAsync(id))!.Status);

        var (status, body) = await host.CallAsync(HttpMethod.Get, $"/v1/assistant/explain/mission/{id}");

        Assert.Equal(200, status);
        Assert.True(body.GetProperty("found").GetBoolean());
        Assert.True(body.GetProperty("ledger_verified").GetBoolean());
        Assert.False(body.GetProperty("truncated").GetBoolean());
        Assert.Equal("owner", body.GetProperty("approved_by").GetString());
        var approve = Assert.Single(body.GetProperty("steps").EnumerateArray());
        Assert.Equal("mission.approve", approve.GetProperty("action").GetString());
        Assert.Equal("allow", approve.GetProperty("outcome").GetString());
        Assert.Equal("missions", approve.GetProperty("capability").GetString());
        var summary = body.GetProperty("summary_it").GetString()!;
        Assert.Contains("approvata", summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("completata", summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Explain_Approval_Refused_ShowsReason()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var approvals = host.Services.GetRequiredService<ApprovalsService>();
        var item = approvals.Enqueue(ApprovalKind.Cost, "res/1", "hash-1", "assistant", "Troppo costoso per ora", "model.patch", "{}", snapshotRequired: false);
        approvals.Deny(item.Id);

        var (status, body) = await host.CallAsync(HttpMethod.Get, $"/v1/assistant/explain/approval/{item.Id}");

        Assert.Equal(200, status);
        var step = Assert.Single(body.GetProperty("steps").EnumerateArray());
        Assert.Equal("approval_deny", step.GetProperty("action").GetString());
        Assert.Equal("Troppo costoso per ora", step.GetProperty("reason_it").GetString());
        var summary = body.GetProperty("summary_it").GetString()!;
        Assert.Contains("rifiutata", summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Troppo costoso per ora", summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explain_TamperedLedger_ShowsNoSteps()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var id = SaveMission(host, MissionStatus.AwaitingApproval);
        await host.Services.GetRequiredService<MissionService>().ApproveAsync(id);
        var log = host.Services.GetRequiredService<AssistantDataPaths>().AuditLogPath;
        var lines = TestDirectories.ReadSharedLines(log);
        var index = Array.FindIndex(lines, l => l.Contains(id, StringComparison.Ordinal));
        Assert.True(index >= 0);
        lines[index] = lines[index].Replace("\"outcome\":\"allow\"", "\"outcome\":\"deny\"", StringComparison.Ordinal);
        File.WriteAllLines(log, lines);

        var (status, body) = await host.CallAsync(HttpMethod.Get, $"/v1/assistant/explain/mission/{id}");

        Assert.Equal(200, status);
        Assert.False(body.GetProperty("ledger_verified").GetBoolean());
        Assert.Empty(body.GetProperty("steps").EnumerateArray());
        Assert.False(body.TryGetProperty("approved_by", out _));
        Assert.Contains("non è affidabile", body.GetProperty("summary_it").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explain_NotFound_BadKind_Unauthorized()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);

        var (missing, missingBody) = await host.CallAsync(HttpMethod.Get, "/v1/assistant/explain/mission/mission-doesnotexist");
        var (missingApproval, _) = await host.CallAsync(HttpMethod.Get, "/v1/assistant/explain/approval/appr-doesnotexist");
        var (longId, _) = await host.CallAsync(HttpMethod.Get, "/v1/assistant/explain/mission/" + new string('a', 3000));
        var (badChars, _) = await host.CallAsync(HttpMethod.Get, "/v1/assistant/explain/mission/mission-%0Ax%09y");
        // Kestrel itself refuses an encoded NUL in the path before routing (400, nothing reaches the service; NUL in an id is a unit test).
        var (nulInPath, _) = await host.CallAsync(HttpMethod.Get, "/v1/assistant/explain/mission/mission-%00x");
        var (badKind, badKindBody) = await host.CallAsync(HttpMethod.Get, "/v1/assistant/explain/goal/whatever");
        var (notOwner, _) = await host.CallAsync(HttpMethod.Get, "/v1/assistant/explain/mission/mission-x", origin: "untrusted_content");
        var (noToken, _) = await RawAsync(host, host.Request(HttpMethod.Get, "/v1/assistant/explain/mission/mission-x", bearer: false));
        var (wrongToken, _) = await RawAsync(host, WithBearer(host, "wrong-token"));

        Assert.Equal(404, missing);
        Assert.Equal("not_found", missingBody.GetProperty("error").GetString());
        Assert.Equal(404, missingApproval);
        Assert.Equal(404, longId);
        Assert.Equal(404, badChars);
        Assert.Equal(400, nulInPath);
        Assert.Equal(400, badKind);
        Assert.Equal("invalid_kind", badKindBody.GetProperty("error").GetString());
        Assert.Equal(403, notOwner);
        Assert.Equal(HttpStatusCode.Unauthorized, noToken);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongToken);
    }

    [Fact]
    public async Task Explain_Truncates_AndNeverLeaksSecrets()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var id = SaveMission(host, MissionStatus.Running);
        var audit = host.Services.GetRequiredService<AuditLedger>();
        for (var i = 0; i < 60; i++)
        {
            audit.Write("assistant:mission:" + id, "mission.step", "ok", reason: i == 59 ? "" : "passo " + i, capability: "missions", riskClass: "low", nodeId: "mission:" + id, detail: i == 59 ? "mission=" + id + " " + new string('d', 1000) : "");
        }

        var (status, raw) = await RawAsync(host, host.Request(HttpMethod.Get, $"/v1/assistant/explain/mission/{id}"));

        Assert.Equal(HttpStatusCode.OK, status);
        using var doc = JsonDocument.Parse(raw);
        var steps = doc.RootElement.GetProperty("steps").EnumerateArray().ToList();
        Assert.Equal(50, steps.Count);
        Assert.True(doc.RootElement.GetProperty("truncated").GetBoolean());
        var last = steps[^1].GetProperty("reason_it").GetString()!;
        Assert.True(last.Length <= 300, last.Length.ToString());
        Assert.EndsWith("…", last, StringComparison.Ordinal);
        Assert.Equal("passo 58", steps[^2].GetProperty("reason_it").GetString());
        Assert.DoesNotContain("\"mac\"", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("\"sig\"", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("\"prev\"", raw, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Token, raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explain_StoreError_503_Audited()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var approvals = host.Services.GetRequiredService<ApprovalsService>();
        var item = approvals.Enqueue(ApprovalKind.Cost, "res/1", "hash-1", "assistant", "Spesa da 5 euro", "model.patch", "{}", snapshotRequired: false);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = host.Services.GetRequiredService<AssistantDataPaths>().DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE approvals";
            drop.ExecuteNonQuery();
        }

        var (status, raw) = await RawAsync(host, host.Request(HttpMethod.Get, $"/v1/assistant/explain/approval/{item.Id}"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.DoesNotContain("Spesa da 5 euro", raw, StringComparison.Ordinal);
        var record = Assert.Single(host.Audit("explain.unavailable"));
        Assert.Equal("error", record.Outcome);
        Assert.DoesNotContain("Spesa da 5 euro", record.Reason + record.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explain_UnverifiedLedger_Audited()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var id = SaveMission(host, MissionStatus.AwaitingApproval);
        await host.Services.GetRequiredService<MissionService>().ApproveAsync(id);
        var log = host.Services.GetRequiredService<AssistantDataPaths>().AuditLogPath;
        var lines = TestDirectories.ReadSharedLines(log);
        var index = Array.FindIndex(lines, l => l.Contains(id, StringComparison.Ordinal));
        lines[index] = lines[index].Replace("\"outcome\":\"allow\"", "\"outcome\":\"deny\"", StringComparison.Ordinal);
        File.WriteAllLines(log, lines);

        var (status, _) = await host.CallAsync(HttpMethod.Get, $"/v1/assistant/explain/mission/{id}");

        Assert.Equal(200, status);
        var record = Assert.Single(host.Audit("explain.unavailable"));
        Assert.Equal("error", record.Outcome);
        Assert.DoesNotContain(id, record.Reason + record.Detail, StringComparison.Ordinal);
    }

    private const string TurnId = "a1b2c3d4e5f60718293a4b5c6d7e8f90";
    private const string MissionTraceId = "b1b2c3d4e5f60718293a4b5c6d7e8f90";

    private static void StoreTurn(OwnerApiHost host, string traceId, string kind)
    {
        var attributes = new Dictionary<string, string>
        {
            [SpanAttributes.RequestModel] = "test-model",
            [SpanAttributes.MemoryCount] = "0",
            [SpanAttributes.RouteReason] = RouteReasons.SimpleQuestion,
        };
        host.Services.GetRequiredService<SpanStore>().Insert(new SpanRecord(traceId, "00f067aa0ba902b7", null, kind, DateTimeOffset.UtcNow, 10, attributes));
    }

    [Fact]
    public async Task ExplainRoute_ChatTurn_ReturnsExplanationOfStoredSpan()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        StoreTurn(host, TurnId, SpanKinds.ChatTurn);

        var (status, body) = await host.CallAsync(HttpMethod.Get, $"/v1/assistant/explain/chat_turn/{TurnId}");

        Assert.Equal(200, status);
        Assert.Equal("chat_turn", body.GetProperty("kind").GetString());
        Assert.False(body.GetProperty("ledger_verified").GetBoolean());
        Assert.Equal("model:test-model", Assert.Single(body.GetProperty("steps").EnumerateArray()).GetProperty("action").GetString());
        Assert.Empty(host.Audit("explain.unavailable"));
    }

    [Fact]
    public async Task ExplainRoute_ChatTurn_UnknownIs404()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        StoreTurn(host, MissionTraceId, SpanKinds.Mission);
        StoreTurn(host, TurnId, SpanKinds.ChatTurn);
        var (missionStatus, missionBody) = await RawAsync(host, host.Request(HttpMethod.Get, "/v1/assistant/explain/mission/mission-doesnotexist"));

        var unknownIds = new[] { "c1b2c3d4e5f60718293a4b5c6d7e8f90", "not-a-turn-id", TurnId.ToUpperInvariant(), TurnId[..31], MissionTraceId, new string('a', 3000) };
        foreach (var id in unknownIds)
        {
            var (status, raw) = await RawAsync(host, host.Request(HttpMethod.Get, $"/v1/assistant/explain/chat_turn/{id}"));

            Assert.Equal(HttpStatusCode.NotFound, status);
            Assert.Equal(missionBody, raw);
        }

        Assert.Equal(HttpStatusCode.NotFound, missionStatus);
        var (_, notFound) = await host.CallAsync(HttpMethod.Get, $"/v1/assistant/explain/chat_turn/{MissionTraceId}");
        Assert.Equal("not_found", notFound.GetProperty("error").GetString());
    }

    [Fact]
    public async Task ExplainRoute_ChatTurn_RequiresOwner()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        StoreTurn(host, TurnId, SpanKinds.ChatTurn);
        var path = $"/v1/assistant/explain/chat_turn/{TurnId}";

        var (noToken, noTokenRaw) = await RawAsync(host, host.Request(HttpMethod.Get, path, bearer: false));
        var (wrongToken, _) = await RawAsync(host, WithBearer(host, "wrong-token"));
        var (notOwner, notOwnerRaw) = await RawAsync(host, host.Request(HttpMethod.Get, path, origin: "untrusted_content"));

        Assert.Equal(HttpStatusCode.Unauthorized, noToken);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongToken);
        Assert.Equal(HttpStatusCode.Forbidden, notOwner);
        Assert.DoesNotContain("test-model", noTokenRaw + notOwnerRaw, StringComparison.Ordinal);
        var denied = Assert.Single(host.Audit("explain.denied"));
        Assert.Equal("deny", denied.Outcome);
    }
}
