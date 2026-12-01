using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api.Endpoints;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>AUDITVIEW1: <c>GET /v1/assistant/audit</c> on an in-process Kestrel host built like production (real ledger, temp data dir).</summary>
[Trait("Category", "Slow")]
public sealed class AuditViewEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/audit";
    private const string Seed = "seed.item";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-auditview-" + Guid.NewGuid().ToString("n"));

    public AuditViewEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    private static void Seeds(OwnerApiHost host, int count)
    {
        var audit = host.Services.GetRequiredService<AuditLedger>();
        for (var i = 0; i < count; i++)
        {
            audit.Write("assistant", Seed, "ok", reason: "r" + i, detail: "d" + i);
        }
    }

    private static async Task<(HttpStatusCode Status, string Raw)> RawAsync(OwnerApiHost host, HttpRequestMessage request)
    {
        using var response = await host.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static long[] NsOf(JsonElement body) => body.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("n").GetInt64()).ToArray();

    [Fact]
    public async Task Audit_NoBearer_401()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Seeds(host, 1);

        var (none, noneRaw) = await RawAsync(host, host.Request(HttpMethod.Get, Route, bearer: false));
        var wrong = host.Request(HttpMethod.Get, Route, bearer: false);
        wrong.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "wrong-token");
        var (wrongStatus, _) = await RawAsync(host, wrong);

        Assert.Equal(HttpStatusCode.Unauthorized, none);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongStatus);
        Assert.DoesNotContain(Seed, noneRaw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Audit_NonOwner_403_Denied()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Seeds(host, 1);

        var (status, raw) = await RawAsync(host, host.Request(HttpMethod.Get, Route, origin: "untrusted_content"));

        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.DoesNotContain(Seed, raw, StringComparison.Ordinal);
        Assert.Equal("deny", Assert.Single(host.Audit("audit_view.denied")).Outcome);
    }

    [Fact]
    public async Task Audit_NoFilters_NewestFirst_Default50()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Seeds(host, 60);

        var (status, body) = await host.CallAsync(HttpMethod.Get, Route);

        Assert.Equal(200, status);
        Assert.True(body.GetProperty("ledger_verified").GetBoolean());
        var seqs = NsOf(body);
        Assert.Equal(50, seqs.Length);
        Assert.Equal(seqs.OrderByDescending(s => s), seqs);
        Assert.Equal(seqs[^1], body.GetProperty("next_before_n").GetInt64());
    }

    [Fact]
    public async Task Audit_Cap_And_Cursor()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Seeds(host, 250);

        var (over, overBody) = await host.CallAsync(HttpMethod.Get, Route + "?limit=201");
        var (status, first) = await host.CallAsync(HttpMethod.Get, Route + "?action_prefix=seed.&limit=200");
        var cursor = first.GetProperty("next_before_n").GetInt64();
        var (nextStatus, second) = await host.CallAsync(HttpMethod.Get, Route + $"?action_prefix=seed.&limit=200&before_n={cursor}");

        Assert.Equal(400, over);
        Assert.Equal("invalid_query", overBody.GetProperty("error").GetString());
        Assert.Equal(200, status);
        Assert.Equal(200, NsOf(first).Length);
        Assert.Equal(200, nextStatus);
        Assert.Equal(50, NsOf(second).Length);
        Assert.True(NsOf(second).All(s => s < cursor));
        Assert.Equal(JsonValueKind.Null, second.GetProperty("next_before_n").ValueKind);
    }

    [Fact]
    public async Task Audit_Filters_TimeWindow_And_Prefix()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var audit = host.Services.GetRequiredService<AuditLedger>();
        audit.Write("assistant", "other.thing", "ok");
        Seeds(host, 30);
        var seeds = audit.ReadAll().Where(r => r.Action == Seed).ToList();
        var from = seeds[10].At;
        var to = seeds[20].At;
        static DateTimeOffset T(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);
        var visible = audit.ReadAll().Where(r => !r.Action.StartsWith("trust.", StringComparison.Ordinal)).Select((r, i) => (Record: r, N: i + 1L)).ToList();
        var expected = visible.Where(v => v.Record.Action == Seed && T(v.Record.At) >= T(from) && T(v.Record.At) <= T(to)).Select(v => v.N).OrderByDescending(n => n).ToArray();

        var (_, windowed) = await host.CallAsync(HttpMethod.Get, Route + $"?action_prefix=seed.&from={Uri.EscapeDataString(from)}&to={Uri.EscapeDataString(to)}");
        var (_, other) = await host.CallAsync(HttpMethod.Get, Route + "?action_prefix=other.");

        Assert.True(expected.Length >= 11);
        Assert.Equal(expected, NsOf(windowed));
        Assert.Equal("other.thing", Assert.Single(other.GetProperty("entries").EnumerateArray()).GetProperty("action").GetString());
    }

    [Fact]
    public async Task Audit_EmptyResult_200()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Seeds(host, 3);

        var (status, body) = await host.CallAsync(HttpMethod.Get, Route + "?action_prefix=nothing.matches.");

        Assert.Equal(200, status);
        Assert.True(body.GetProperty("ledger_verified").GetBoolean());
        Assert.Empty(body.GetProperty("entries").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("next_before_n").ValueKind);
    }

    [Theory]
    [InlineData("from=not-a-date", "from")]
    [InlineData("from=2026-01-01T00:00:00", "from")]
    [InlineData("from=2026-02-01T00:00:00Z&to=2026-01-01T00:00:00Z", "from")]
    [InlineData("to=yesterday", "to")]
    [InlineData("action_prefix=Memory.", "action_prefix")]
    [InlineData("action_prefix=a%25b", "action_prefix")]
    [InlineData("action_prefix=a%00b", "action_prefix")]
    [InlineData("action_prefix=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "action_prefix")]
    [InlineData("before_n=0", "before_n")]
    [InlineData("before_n=99999999999999999999", "before_n")]
    [InlineData("limit=0", "limit")]
    [InlineData("limit=abc", "limit")]
    [InlineData("limit=1&limit=2", "limit")]
    public async Task Audit_InvalidQuery_400(string query, string field)
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Seeds(host, 1);

        var (status, body) = await host.CallAsync(HttpMethod.Get, Route + "?" + query);

        Assert.Equal(400, status);
        Assert.Equal("invalid_query", body.GetProperty("error").GetString());
        Assert.Equal(field, body.GetProperty("field").GetString());
        Assert.Contains(field, body.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Audit_RedactsDetail_And_HidesChainFields()
    {
        const string secret = "sk-ant-CANARY0123456789abcdef";
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var audit = host.Services.GetRequiredService<AuditLedger>();
        audit.Write("assistant", "leak.check", "ok", reason: "key " + secret, detail: "token " + secret);
        audit.Write("assistant", "long.check", "ok", detail: new string('d', 600));

        var (status, raw) = await RawAsync(host, host.Request(HttpMethod.Get, Route + "?action_prefix=leak."));
        var (_, longRaw) = await RawAsync(host, host.Request(HttpMethod.Get, Route + "?action_prefix=long."));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain(secret, raw, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Token, raw, StringComparison.Ordinal);
        Assert.Contains("REDACTED", raw, StringComparison.Ordinal);
        foreach (var hidden in new[] { "\"mac\"", "\"prev\"", "\"sig\"", "\"capability\"", "\"node_id\"" })
        {
            Assert.DoesNotContain(hidden, raw, StringComparison.Ordinal);
        }

        using var doc = JsonDocument.Parse(longRaw);
        var detail = Assert.Single(doc.RootElement.GetProperty("entries").EnumerateArray()).GetProperty("detail").GetString()!;
        Assert.Equal(500, detail.Length);
    }

    [Fact]
    public async Task Audit_BrokenChain_FailClosed()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Seeds(host, 5);
        var log = host.Services.GetRequiredService<AssistantDataPaths>().AuditLogPath;
        var lines = TestDirectories.ReadSharedLines(log);
        var index = Array.FindIndex(lines, l => l.Contains("\"r2\"", StringComparison.Ordinal));
        Assert.True(index >= 0);
        lines[index] = lines[index].Replace("\"outcome\":\"ok\"", "\"outcome\":\"deny\"", StringComparison.Ordinal);
        File.WriteAllLines(log, lines);

        var (status, body) = await host.CallAsync(HttpMethod.Get, Route);

        Assert.Equal(200, status);
        Assert.False(body.GetProperty("ledger_verified").GetBoolean());
        Assert.Equal(index + 1, body.GetProperty("broken_at_line").GetInt64());
        Assert.Empty(body.GetProperty("entries").EnumerateArray());
        var record = Assert.Single(host.Audit("audit_view.unavailable"));
        Assert.Equal("error", record.Outcome);
    }

    [Fact]
    public async Task Audit_ReadFailure_503_EvenIfAuditWriteFails()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot, services =>
        {
            services.RemoveAll<AuditLedger>();
            services.AddSingleton<AuditLedger>(sp => new FailingLedger(sp.GetRequiredService<AssistantDataPaths>()));
        });
        var ledger = (FailingLedger)host.Services.GetRequiredService<AuditLedger>();
        ledger.Failing = true;

        var (status, raw) = await RawAsync(host, host.Request(HttpMethod.Get, Route));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Contains("unavailable", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Audit_Read_WritesNothing()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Seeds(host, 3);

        var (status, body) = await host.CallAsync(HttpMethod.Get, Route + "?action_prefix=seed.");
        var (again, _) = await host.CallAsync(HttpMethod.Get, Route);

        Assert.Equal(3, NsOf(body).Length);
        Assert.Equal((200, 200), (status, again));
        Assert.Empty(host.Audit("audit_view"));
    }

    [Fact]
    public async Task Audit_NeverShowsAnyTrustRecord()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var audit = host.Services.GetRequiredService<AuditLedger>();
        foreach (var action in new[] { "trust.duress.phrase_set", "trust.proof.duress", "trust.pending.enqueued", "trust.proof.verified", "trust.shadow", "trust.zone.denied", "trust.epoch", "trust.future_unknown" })
        {
            audit.Write("trust", action, "ok", detail: "payloadsha256=abc;epoch=2");
        }

        Seeds(host, 1);

        foreach (var query in new[] { "", "?action_prefix=trust", "?action_prefix=trust.", "?action_prefix=trust.pending.", "?action_prefix=trust.duress." })
        {
            var (_, raw) = await RawAsync(host, host.Request(HttpMethod.Get, Route + query));
            Assert.DoesNotContain("trust.", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("payloadsha256", raw, StringComparison.Ordinal);
            using var doc = JsonDocument.Parse(raw);
            if (query.StartsWith("?action_prefix=trust", StringComparison.Ordinal))
            {
                Assert.Empty(doc.RootElement.GetProperty("entries").EnumerateArray());
            }
        }
    }

    [Fact]
    public async Task Audit_NoGapsInVisibleNumbering()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var audit = host.Services.GetRequiredService<AuditLedger>();
        audit.Write("assistant", "gap.a", "ok");
        audit.Write("trust", "trust.duress.phrase_set", "ok");
        audit.Write("trust", "trust.proof.duress", "deny");
        audit.Write("assistant", "gap.b", "ok");
        audit.Write("trust", "trust.alarm.closed", "ok");
        audit.Write("assistant", "gap.c", "ok");

        var (_, body) = await host.CallAsync(HttpMethod.Get, Route + "?action_prefix=gap.");
        var (_, all) = await host.CallAsync(HttpMethod.Get, Route);
        var (_, paged) = await host.CallAsync(HttpMethod.Get, Route + "?limit=1");

        var gap = NsOf(body);
        var everything = NsOf(all);
        Assert.Equal(3, gap.Length);
        Assert.Equal(Enumerable.Range((int)everything[^1], everything.Length).Reverse().Select(n => (long)n), everything);
        Assert.Equal(gap[0] - 1, gap[1]);
        Assert.Equal(gap[1] - 1, gap[2]);
        Assert.Equal(everything[0], paged.GetProperty("entries")[0].GetProperty("n").GetInt64());
        Assert.Equal(everything[0], paged.GetProperty("next_before_n").GetInt64());
    }

    [Fact]
    public async Task Audit_DuressPhraseSetVsReplaced_ViewsIdentical()
    {
        // First phrase: phrase_set + twin pending (noop payload). Replacement: pending (real mac) + applied + phrase_replaced. DEC-047: indistinguishable.
        var setRoot = Path.Combine(_dataRoot, "set");
        var replacedRoot = Path.Combine(_dataRoot, "replaced");
        Directory.CreateDirectory(setRoot);
        Directory.CreateDirectory(replacedRoot);
        await using var setHost = await OwnerApiHost.StartAsync(setRoot);
        await using var replacedHost = await OwnerApiHost.StartAsync(replacedRoot);
        var set = setHost.Services.GetRequiredService<AuditLedger>();
        var replaced = replacedHost.Services.GetRequiredService<AuditLedger>();
        set.Write("assistant", "before.mark", "ok");
        replaced.Write("assistant", "before.mark", "ok");
        set.Write("trust", "trust.duress.phrase_set", "ok", detail: "code=first");
        set.Write("trust", "trust.pending.enqueued", "ok", detail: "kind=trust.duress.replace;payloadsha256=f27d482b");
        replaced.Write("trust", "trust.pending.enqueued", "ok", detail: "kind=trust.duress.replace;payloadsha256=7c4974d9");
        replaced.Write("trust", "trust.pending.applied", "ok", detail: "kind=trust.duress.replace;payloadsha256=7c4974d9");
        replaced.Write("trust", "trust.duress.phrase_replaced", "ok", detail: "cleared=false");
        set.Write("assistant", "after.mark", "ok");
        replaced.Write("assistant", "after.mark", "ok");

        var (_, setBody) = await setHost.CallAsync(HttpMethod.Get, Route + "?limit=200");
        var (_, replacedBody) = await replacedHost.CallAsync(HttpMethod.Get, Route + "?limit=200");
        var setView = Comparable(setBody);
        Assert.Equal(setView, Comparable(replacedBody));
        Assert.Contains(",assistant,after.mark,", setView, StringComparison.Ordinal);
        foreach (var query in new[] { "?action_prefix=trust.", "?action_prefix=trust" })
        {
            Assert.Empty((await setHost.CallAsync(HttpMethod.Get, Route + query)).Item2.GetProperty("entries").EnumerateArray());
            Assert.Empty((await replacedHost.CallAsync(HttpMethod.Get, Route + query)).Item2.GetProperty("entries").EnumerateArray());
        }
    }

    // Times differ between two ledgers, and the host's periodic permission_sync lines land at random: drop both (the numbers keep their gaps, minus the sync lines).
    private static string Comparable(JsonElement body)
    {
        var rows = body.GetProperty("entries").EnumerateArray().Reverse().ToList();
        var sync = 0;
        var text = new System.Text.StringBuilder();
        foreach (var e in rows)
        {
            if (e.GetProperty("action").GetString() == "permission_sync")
            {
                sync++;
                continue;
            }

            text.Append(CultureInfo.InvariantCulture, $"{e.GetProperty("n").GetInt64() - sync},{e.GetProperty("actor")},{e.GetProperty("action")},{e.GetProperty("outcome")},{e.GetProperty("reason")},{e.GetProperty("detail")}\n");
        }

        return text.ToString();
    }

    [Fact]
    public async Task Audit_RedactsAndCutsActorAndAction()
    {
        const string secret = "sk-ant-CANARY0123456789abcdef";
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var audit = host.Services.GetRequiredService<AuditLedger>();
        audit.Write("actor-" + secret, "mission.tool_call:" + secret, "ok");
        audit.Write(new string('a', 600), "long.action." + new string('x', 600), "ok");

        var (_, leak) = await RawAsync(host, host.Request(HttpMethod.Get, Route + "?action_prefix=mission."));
        var (_, longRaw) = await RawAsync(host, host.Request(HttpMethod.Get, Route + "?action_prefix=long."));

        Assert.DoesNotContain(secret, leak, StringComparison.Ordinal);
        Assert.Contains("REDACTED", leak, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(longRaw);
        var entry = Assert.Single(doc.RootElement.GetProperty("entries").EnumerateArray());
        Assert.Equal(500, entry.GetProperty("action").GetString()!.Length);
        Assert.Equal(500, entry.GetProperty("actor").GetString()!.Length);
    }

    [Fact]
    public async Task Audit_CutsReasonAt500()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        host.Services.GetRequiredService<AuditLedger>().Write("assistant", "long.reason", "ok", reason: new string('r', 600));

        var (_, body) = await host.CallAsync(HttpMethod.Get, Route + "?action_prefix=long.");

        Assert.Equal(500, Assert.Single(body.GetProperty("entries").EnumerateArray()).GetProperty("reason").GetString()!.Length);
    }

    [Fact]
    public async Task Audit_ConcurrentVerification_Second429()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot, services =>
        {
            services.RemoveAll<AuditLedger>();
            services.AddSingleton<AuditLedger>(sp => new BlockingLedger(sp.GetRequiredService<AssistantDataPaths>()));
        });
        var ledger = (BlockingLedger)host.Services.GetRequiredService<AuditLedger>();
        Seeds(host, 1);
        ledger.Blocking = true;

        var first = host.CallAsync(HttpMethod.Get, Route);
        Assert.True(ledger.Entered.Wait(TimeSpan.FromSeconds(30)), "the first read never started");
        var (busy, busyBody) = await host.CallAsync(HttpMethod.Get, Route);
        ledger.Release.Set();
        var (firstStatus, _) = await first;
        var (after, _) = await host.CallAsync(HttpMethod.Get, Route);

        Assert.Equal(429, busy);
        Assert.Equal("busy", busyBody.GetProperty("error").GetString());
        Assert.Equal(200, firstStatus);
        Assert.Equal(200, after);
    }

    private sealed class BlockingLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public volatile bool Blocking;
        public ManualResetEventSlim Entered { get; } = new(false);
        public ManualResetEventSlim Release { get; } = new(false);

        protected override IReadOnlyList<string> ReadLogLines()
        {
            if (Blocking)
            {
                Entered.Set();
                Release.Wait(TimeSpan.FromSeconds(60));
            }

            return base.ReadLogLines();
        }
    }

    private sealed class FailingLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public bool Failing { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            Failing ? throw new IOException("audit write refused") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);

        protected override IReadOnlyList<string> ReadLogLines() => Failing ? throw new IOException("read refused") : base.ReadLogLines();
    }
}
