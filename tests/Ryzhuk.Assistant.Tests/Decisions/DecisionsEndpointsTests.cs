using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Decisions;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Decisions;

/// <summary>PANEL-P3a: <c>GET /v1/assistant/decisions</c> on an in-process Kestrel host built like production (real services, temp data dir, real cap).</summary>
[Trait("Category", "Slow")]
public sealed class DecisionsEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/decisions";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-decisions-api-" + Guid.NewGuid().ToString("n"));

    public DecisionsEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private static object Ask(string what, string kind) => new
    {
        kind,
        what,
        why = "Per l'esperimento",
        steps = new[] { "Apri il sito" },
        cost_eur = 0,
        expected_benefit = "Primi incassi",
        deadline = DateTimeOffset.UtcNow.AddDays(2),
        fallback = "Si usa l'alternativa gratuita",
    };

    private static ApprovalItemDto Enqueue(OwnerApiHost host, ApprovalKind kind, string reason = "Motivo") =>
        host.Services.GetRequiredService<ApprovalsService>().Enqueue(kind, "res/1", "hash-1", "assistant", reason, "model.patch", "{}", snapshotRequired: false);

    private static async Task<string> OpenRequestAsync(OwnerApiHost host, string what, string kind)
    {
        var (status, body) = await host.CallAsync(HttpMethod.Post, "/v1/assistant/owner-requests", Ask(what, kind), "self_initiative");
        Assert.True(status is 200 or 201, $"open request: {status}");
        return body.GetProperty("id").GetString()!;
    }

    private static async Task<(HttpStatusCode Status, string Raw)> RawAsync(OwnerApiHost host, HttpRequestMessage request)
    {
        using var response = await host.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Get_returns_pending_approvals_and_open_requests_only()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Enqueue(host, ApprovalKind.Cost);
        Enqueue(host, ApprovalKind.Review);
        await OpenRequestAsync(host, "Serve un account", "access");
        await OpenRequestAsync(host, "Firma il modulo", "human_action");
        var answered = await OpenRequestAsync(host, "Serve uno strumento", "tool_or_software");
        Assert.Equal(200, (await host.CallAsync(HttpMethod.Post, $"/v1/assistant/owner-requests/{answered}/answer", new { answer = "yes" })).Status);

        var (status, body) = await host.CallAsync(HttpMethod.Get, Route);

        Assert.Equal(200, status);
        Assert.False(body.GetProperty("truncated").GetBoolean());
        var items = body.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(4, items.Count);
        Assert.DoesNotContain(items, i => i.GetProperty("source_id").GetString() == answered);
        foreach (var item in items)
        {
            foreach (var field in new[] { "id", "source", "source_id", "area", "kind", "title", "subject", "why", "effect", "risk", "deadline_at", "default_it", "group_key", "created_at" })
            {
                Assert.False(string.IsNullOrWhiteSpace(item.GetProperty(field).ToString()), field);
            }
        }

        Assert.Equal(["external", "high", "low", "low"], items.Select(i => i.GetProperty("risk").GetString()!).Order(StringComparer.Ordinal));
        Assert.Equal("hash-1", items.First(i => i.GetProperty("source").GetString() == "approval").GetProperty("resource_hash").GetString());
    }

    [Fact]
    public async Task Decisions_requires_bearer()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Enqueue(host, ApprovalKind.Cost);

        var (none, noneBody) = await RawAsync(host, host.Request(HttpMethod.Get, Route, bearer: false));
        var wrongRequest = host.Request(HttpMethod.Get, Route, bearer: false);
        wrongRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-" + Guid.NewGuid().ToString("n"));
        var (wrong, wrongBody) = await RawAsync(host, wrongRequest);
        var (ok, okBody) = await RawAsync(host, host.Request(HttpMethod.Get, Route));

        Assert.Equal(HttpStatusCode.Unauthorized, none);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong);
        Assert.Equal(HttpStatusCode.OK, ok);
        foreach (var raw in new[] { noneBody, wrongBody, okBody })
        {
            Assert.DoesNotContain(host.Token, raw, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Decisions_is_owner_only_and_audits_other_origins()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Enqueue(host, ApprovalKind.Cost);

        foreach (var origin in new[] { "self_initiative", "untrusted_content" })
        {
            var (status, raw) = await RawAsync(host, host.Request(HttpMethod.Get, Route, origin: origin));
            Assert.Equal(HttpStatusCode.Forbidden, status);
            Assert.DoesNotContain("items", raw, StringComparison.Ordinal);
        }

        Assert.Equal(2, host.Audit("decisions.denied").Count);
    }

    [Fact]
    public async Task Unreadable_source_with_a_broken_audit_still_returns_503()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        DropOwnerRequests(host);
        host.BreakAuditLedger();

        var (status, raw) = await RawAsync(host, host.Request(HttpMethod.Get, Route));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.DoesNotContain("items", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Expired_approvals_do_not_crowd_out_live_items()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        for (var i = 0; i <= DecisionQueue.Cap; i++)
        {
            Enqueue(host, ApprovalKind.Anomaly);
        }

        SetAllExpiries(host, DateTimeOffset.UtcNow.AddHours(-1).ToString("O"));
        var live = Enqueue(host, ApprovalKind.Review);

        var (status, body) = await host.CallAsync(HttpMethod.Get, Route);

        Assert.Equal(200, status);
        Assert.False(body.GetProperty("truncated").GetBoolean());
        Assert.Equal(live.Id, Assert.Single(body.GetProperty("items").EnumerateArray()).GetProperty("source_id").GetString());
        Assert.Equal(DecisionQueue.Cap + 1, body.GetProperty("expired_skipped").GetInt32());
        Assert.Equal(0, body.GetProperty("unparsable_skipped").GetInt32());
    }

    [Fact]
    public async Task Unparsable_approval_is_counted_and_never_a_500()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Enqueue(host, ApprovalKind.Anomaly);
        SetAllExpiries(host, "not-a-date");
        var live = Enqueue(host, ApprovalKind.Review);

        var (status, body) = await host.CallAsync(HttpMethod.Get, Route);

        Assert.Equal(200, status);
        Assert.Equal(live.Id, Assert.Single(body.GetProperty("items").EnumerateArray()).GetProperty("source_id").GetString());
        Assert.Equal((1, 0), (body.GetProperty("unparsable_skipped").GetInt32(), body.GetProperty("expired_skipped").GetInt32()));
    }

    private static void SetAllExpiries(OwnerApiHost host, string expiresAt)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = host.Services.GetRequiredService<AssistantDataPaths>().DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var update = connection.CreateCommand();
        update.CommandText = "UPDATE approvals SET expires_at = $expires";
        update.Parameters.AddWithValue("$expires", expiresAt);
        update.ExecuteNonQuery();
    }

    private static void DropOwnerRequests(OwnerApiHost host)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = host.Services.GetRequiredService<AssistantDataPaths>().DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var drop = connection.CreateCommand();
        drop.CommandText = "DROP TABLE owner_requests";
        drop.ExecuteNonQuery();
    }

    [Fact]
    public async Task Decisions_ignores_unknown_query_and_rejects_oversize_query()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Enqueue(host, ApprovalKind.Review);

        var (unknown, _) = await RawAsync(host, host.Request(HttpMethod.Get, Route + "?limit=-1&status=%00%ff&x=<script>"));
        var (oversize, raw) = await RawAsync(host, host.Request(HttpMethod.Get, Route + "?q=" + new string('a', 20_000)));

        Assert.Equal(HttpStatusCode.OK, unknown);
        Assert.True((int)oversize is 400 or 414 or 431, $"oversize query: {(int)oversize}");
        Assert.DoesNotContain(host.Token, raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Decisions_renders_hostile_text_as_data()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Enqueue(host, ApprovalKind.Review, "<script>alert(1)</script>\0\u0001\u001b[31m" + new string('x', 10_000));

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        var status = response.StatusCode;
        var raw = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        // Data, never markup: a JSON string value under application/json, with the control characters gone.
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("\\u0000", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u001B", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(host.Token, raw, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(raw);
        var why = doc.RootElement.GetProperty("items")[0].GetProperty("why").GetString()!;
        Assert.True(why.Length <= DecisionQueue.MaxTextLength, $"why length {why.Length}");
        Assert.StartsWith("<script>", why, StringComparison.Ordinal);
        Assert.DoesNotContain(why, char.IsControl);
    }

    [Fact]
    public async Task Decisions_is_read_only_on_repeat()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Enqueue(host, ApprovalKind.Promotion);
        await OpenRequestAsync(host, "Serve un account", "access");
        var approvals = host.Services.GetRequiredService<ApprovalsService>();
        var before = JsonSerializer.Serialize(approvals.ListAll());
        var requestsBefore = (await host.CallAsync(HttpMethod.Get, "/v1/assistant/owner-requests")).Body.ToString();
        var auditBefore = host.Audit("approval").Count + host.Audit("owner_request.").Count;

        var first = (await host.CallAsync(HttpMethod.Get, Route)).Body.ToString();
        var second = (await host.CallAsync(HttpMethod.Get, Route)).Body.ToString();

        Assert.Equal(first, second);
        Assert.Equal(before, JsonSerializer.Serialize(approvals.ListAll()));
        Assert.Equal(requestsBefore, (await host.CallAsync(HttpMethod.Get, "/v1/assistant/owner-requests")).Body.ToString());
        Assert.Equal(auditBefore, host.Audit("approval").Count + host.Audit("owner_request.").Count);
    }

    [Fact]
    public async Task Decisions_rejects_non_get_methods()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);

        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Delete, HttpMethod.Put })
        {
            var (status, _) = await RawAsync(host, host.Request(method, Route, new { }));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, status);
        }
    }

    [Fact]
    public async Task More_than_the_cap_sets_truncated_on_the_real_host()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        // The oldest pending item expires first: it must survive the cut even when more than one page of newer items follows it.
        var oldest = Enqueue(host, ApprovalKind.Review);
        for (var i = 0; i <= DecisionQueue.Cap; i++)
        {
            Enqueue(host, ApprovalKind.Review);
        }

        var (status, body) = await host.CallAsync(HttpMethod.Get, Route);

        Assert.Equal(200, status);
        Assert.Equal(DecisionQueue.Cap, body.GetProperty("items").GetArrayLength());
        Assert.True(body.GetProperty("truncated").GetBoolean());
        Assert.Equal(oldest.Id, body.GetProperty("items")[0].GetProperty("source_id").GetString());
    }

    [Fact]
    public async Task Unreadable_source_returns_503_and_an_audit_record_never_a_partial_list()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Enqueue(host, ApprovalKind.Review);
        DropOwnerRequests(host);

        var (status, raw) = await RawAsync(host, host.Request(HttpMethod.Get, Route));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.DoesNotContain("items", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("owner_requests", raw, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Token, raw, StringComparison.Ordinal);
        Assert.Single(host.Audit("decisions.unavailable"));
    }
}
