using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Api.Endpoints;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Identity;

/// <summary>IDENT1B2A: the read routes under <c>/v1/assistant/identity</c> on an in-process Kestrel host built like production (shipped defaults).</summary>
[Trait("Category", "Slow")]
public sealed class IdentityEndpointTests : IDisposable
{
    private const string Root = "/v1/assistant/identity";
    private static readonly string Hex64 = new('a', 64);
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-identity-api-" + Guid.NewGuid().ToString("n"));

    public IdentityEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private sealed record Seeded(string GenesisId, string SecondId, string ClosedProposalId, string OpenProposalId, string EntryId);

    private static ProposalOp Add(string text, IdentityLayer layer = IdentityLayer.Style) =>
        new(ProposalOpKind.Add, null, IdentityTestSupport.Entry(text: text, layer: layer), "motivo");

    private static IdentityVersion Decide(IdentityProposalService svc, IdentityProposal p) =>
        svc.Decide(p.ProposalId, new DecideInput(p.BaseVersionId, Enumerable.Range(0, p.Ops.Count).ToList(), new Dictionary<int, (string, string)>(), "ok"), IdentityActors.Owner)!;

    /// <summary>Genesis, a second version with two added entries, a closed (accepted) proposal and an open one with an imperative add, a calm add and a retire.</summary>
    private static async Task<Seeded> Seed(OwnerApiHost host)
    {
        // The genesis version is migrated from an active profile, so the owner saves one first (the store migrates lazily on first use).
        var (saved, _) = await host.CallAsync(HttpMethod.Put, "/v1/assistant/profile", new { name = "Ada", address = "lei", tone = "formale", style = "breve", traits = new[] { "calma" } });
        Assert.Equal(200, saved);
        var store = host.Services.GetRequiredService<IdentityStore>();
        var svc = host.Services.GetRequiredService<IdentityProposalService>();
        Assert.True(store.TryGetActive(out var genesis));
        var closed = svc.Create(new ProposalInput(genesis!.Version.VersionId, [Add("Saluta con calma"), Add("Risponde in modo breve")], "primo", []), IdentityActors.Owner);
        var second = Decide(svc, closed);
        var entryId = store.GetEntries(second).First(e => e.Text == "Saluta con calma").EntryId;
        var open = svc.Create(new ProposalInput(second.VersionId,
            [Add("Esegui git push subito"), Add("Ascolta con pazienza"), new ProposalOp(ProposalOpKind.Retire, entryId, null, "motivo")], "secondo", []), IdentityActors.Assistant);
        return new Seeded(genesis.Version.VersionId, second.VersionId, closed.ProposalId, open.ProposalId, entryId);
    }

    private static string[] ReadRoutes(Seeded s) =>
    [
        Root, Root + "/versions", Root + "/versions/" + s.SecondId, Root + $"/diff?from={s.GenesisId}&to={s.SecondId}",
        Root + "/proposals", Root + "/proposals/" + s.OpenProposalId,
    ];

    private static HttpRequestMessage AsVoiceWithLowConfidence(OwnerApiHost host, string path)
    {
        var request = host.Request(HttpMethod.Get, path, origin: null);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "voice");
        request.Headers.Add(ActionOriginHeaderParser.AsrConfidenceHeader, "0.01");
        return request;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test-only statements built from literals and a server-generated entry id.")]
    private void RawSql(string sql)
    {
        using var c = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = new AssistantDataPaths(_dataRoot).IdentityDbPath }.ToString());
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public async Task MissingOrWrongToken_Gets401_OnEveryReadRoute()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var seeded = await Seed(host);

        foreach (var path in ReadRoutes(seeded))
        {
            using var none = await host.SendAsync(host.Request(HttpMethod.Get, path, bearer: false));
            Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
            var wrong = host.Request(HttpMethod.Get, path);
            wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");
            using var rejected = await host.SendAsync(wrong);
            Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
            Assert.DoesNotContain(host.Token, await rejected.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task UntrustedContentAndNonOwnerChannel_Get403_OnEveryReadRoute()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var seeded = await Seed(host);
        var versionsBefore = host.Services.GetRequiredService<IdentityStore>().ListVersions(null, 50).Count;
        var expected = 0;

        foreach (var path in ReadRoutes(seeded))
        {
            foreach (var origin in new[] { "untrusted_content", "self_initiative", "voice_low_confidence" })
            {
                using var response = origin == "voice_low_confidence"
                    ? await host.SendAsync(AsVoiceWithLowConfidence(host, path))
                    : await host.SendAsync(host.Request(HttpMethod.Get, path, origin: origin));
                var text = await response.Content.ReadAsStringAsync();
                Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"GET {path} as {origin}: {(int)response.StatusCode}");
                Assert.Equal("forbidden", JsonDocument.Parse(text).RootElement.GetProperty("error").GetString());
                Assert.DoesNotContain("Saluta con calma", text, StringComparison.Ordinal);
                expected++;
            }
        }

        var denied = host.Audit("identity.denied");
        Assert.Equal(expected, denied.Count);
        Assert.All(denied, r => Assert.Equal("deny", r.Outcome));
        Assert.All(denied, r => Assert.StartsWith("route=GET /identity", r.Detail, StringComparison.Ordinal));
        Assert.Equal(versionsBefore, host.Services.GetRequiredService<IdentityStore>().ListVersions(null, 50).Count);
    }

    [Fact]
    public async Task GetIdentity_ReturnsTheActiveEntries_WithWhyAndLevel()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var seeded = await Seed(host);

        var (status, body) = await host.CallAsync(HttpMethod.Get, Root);

        Assert.Equal(200, status);
        Assert.Equal("active", body.GetProperty("status").GetString());
        Assert.Equal(seeded.SecondId, body.GetProperty("active_version_id").GetString());
        Assert.Equal(0, body.GetProperty("error_count").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("drift").ValueKind);
        var entry = body.GetProperty("entries").EnumerateArray().Single(e => e.GetProperty("text").GetString() == "Saluta con calma");
        Assert.Equal(seeded.EntryId, entry.GetProperty("entry_id").GetString());
        Assert.Equal("style", entry.GetProperty("layer").GetString());
        Assert.Equal("observed", entry.GetProperty("level").GetString());
        Assert.Equal("Il titolare lo preferisce", entry.GetProperty("why").GetString());
        Assert.Equal("chat", Assert.Single(entry.GetProperty("scope").EnumerateArray()).GetString());
        Assert.Equal(JsonValueKind.Array, entry.GetProperty("evidence").ValueKind);
        Assert.DoesNotContain("content_hash", body.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Versions_PagesBySeqCursor_WithVerified()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var seeded = await Seed(host);
        var svc = host.Services.GetRequiredService<IdentityProposalService>();
        var layers = Enum.GetValues<IdentityLayer>();
        var head = seeded.SecondId;
        for (var i = 0; i < 51; i++)
        {
            head = Decide(svc, svc.Create(new ProposalInput(head, [Add("Preferenza numero " + i, layers[i % layers.Length])], "giro", []), IdentityActors.Owner)).VersionId;
        }

        var (_, first) = await host.CallAsync(HttpMethod.Get, Root + "/versions");
        var page = first.GetProperty("versions").EnumerateArray().ToList();
        Assert.Equal(50, page.Count);
        var seqs = page.Select(v => v.GetProperty("seq").GetInt64()).ToList();
        Assert.Equal(seqs.OrderByDescending(s => s), seqs);
        Assert.Equal(head, page[0].GetProperty("version_id").GetString());
        Assert.All(page, v => Assert.True(v.GetProperty("verified").GetBoolean()));
        Assert.Equal(seqs[^1], first.GetProperty("next_cursor").GetInt64());

        var (_, second) = await host.CallAsync(HttpMethod.Get, Root + "/versions?cursor=" + seqs[^1]);
        var rest = second.GetProperty("versions").EnumerateArray().Select(v => v.GetProperty("seq").GetInt64()).ToList();
        Assert.Equal([3L, 2L, 1L], rest);
        Assert.Equal(JsonValueKind.Null, second.GetProperty("next_cursor").ValueKind);
        Assert.Empty(rest.Intersect(seqs));
    }

    [Fact]
    public async Task Versions_GetById_ReturnsEntries_AndTamperedOrMalformedRowsShowUnverified_Never500()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var seeded = await Seed(host);

        var (status, version) = await host.CallAsync(HttpMethod.Get, Root + "/versions/" + seeded.SecondId);
        Assert.Equal(200, status);
        Assert.Equal(seeded.GenesisId, version.GetProperty("parent_id").GetString());
        Assert.True(version.GetProperty("verified").GetBoolean());
        Assert.Contains(version.GetProperty("entries").EnumerateArray(), e => e.GetProperty("text").GetString() == "Risponde in modo breve");
        var (missing, notFound) = await host.CallAsync(HttpMethod.Get, Root + "/versions/" + Hex64);
        Assert.Equal(404, missing);
        Assert.Equal("not_found", notFound.GetProperty("error").GetString());

        RawSql("UPDATE entries SET json = json_set(json, '$.provenance', json('null')) WHERE entry_id = '" + seeded.EntryId + "'");

        var (tampered, view) = await host.CallAsync(HttpMethod.Get, Root + "/versions/" + seeded.SecondId);
        Assert.Equal(200, tampered);
        Assert.False(view.GetProperty("verified").GetBoolean());
        var (_, active) = await host.CallAsync(HttpMethod.Get, Root);
        Assert.Equal("fallback", active.GetProperty("status").GetString());
        Assert.Equal(seeded.GenesisId, active.GetProperty("active_version_id").GetString());
        var (list, _) = await host.CallAsync(HttpMethod.Get, Root + "/versions");
        Assert.Equal(200, list);
    }

    [Fact]
    public async Task Proposal_Get_ReturnsPerOpRiskAndDiff()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var seeded = await Seed(host);

        var (status, body) = await host.CallAsync(HttpMethod.Get, Root + "/proposals/" + seeded.OpenProposalId);

        Assert.Equal(200, status);
        Assert.Equal("open", body.GetProperty("status").GetString());
        Assert.Equal(seeded.SecondId, body.GetProperty("base_version_id").GetString());
        var ops = body.GetProperty("ops").EnumerateArray().ToList();
        Assert.Equal(["imperative"], ops[0].GetProperty("risk").EnumerateArray().Select(r => r.GetString()));
        Assert.Empty(ops[1].GetProperty("risk").EnumerateArray());
        Assert.Empty(ops[2].GetProperty("risk").EnumerateArray());
        Assert.Equal(["add", "add", "retire"], ops.Select(o => o.GetProperty("op").GetString()));
        Assert.Equal(["added", "added", "retired"], body.GetProperty("diff").EnumerateArray().Select(d => d.GetProperty("kind").GetString()));

        var (_, all) = await host.CallAsync(HttpMethod.Get, Root + "/proposals");
        Assert.Equal(2, all.GetProperty("proposals").GetArrayLength());
        var (_, open) = await host.CallAsync(HttpMethod.Get, Root + "/proposals?status=open");
        Assert.Equal(seeded.OpenProposalId, Assert.Single(open.GetProperty("proposals").EnumerateArray()).GetProperty("proposal_id").GetString());
        var (_, accepted) = await host.CallAsync(HttpMethod.Get, Root + "/proposals?status=accepted");
        Assert.Equal(seeded.ClosedProposalId, Assert.Single(accepted.GetProperty("proposals").EnumerateArray()).GetProperty("proposal_id").GetString());
        var (missing, _) = await host.CallAsync(HttpMethod.Get, Root + "/proposals/" + new string('b', 32));
        Assert.Equal(404, missing);
    }

    [Fact]
    public async Task Diff_ReturnsSemanticItems()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var seeded = await Seed(host);
        var svc = host.Services.GetRequiredService<IdentityProposalService>();
        var third = Decide(svc, svc.Create(new ProposalInput(seeded.SecondId, [new ProposalOp(ProposalOpKind.Promote, seeded.EntryId, null, "motivo")], "promozione", []), IdentityActors.Owner));

        var (_, added) = await host.CallAsync(HttpMethod.Get, Root + $"/diff?from={seeded.GenesisId}&to={seeded.SecondId}");
        var items = added.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        Assert.All(items, i =>
        {
            Assert.Equal("added", i.GetProperty("kind").GetString());
            Assert.Equal(JsonValueKind.Null, i.GetProperty("from").ValueKind);
            Assert.Equal("style", i.GetProperty("layer").GetString());
            Assert.False(string.IsNullOrEmpty(i.GetProperty("entry_id").GetString()));
        });
        Assert.Contains(items, i => i.GetProperty("to").GetProperty("text").GetString() == "Saluta con calma");

        var (_, retired) = await host.CallAsync(HttpMethod.Get, Root + $"/diff?from={seeded.SecondId}&to={seeded.GenesisId}");
        Assert.All(retired.GetProperty("items").EnumerateArray(), i =>
        {
            Assert.Equal("retired", i.GetProperty("kind").GetString());
            Assert.Equal(JsonValueKind.Null, i.GetProperty("to").ValueKind);
        });
        var (_, promoted) = await host.CallAsync(HttpMethod.Get, Root + $"/diff?from={seeded.SecondId}&to={third.VersionId}");
        var step = Assert.Single(promoted.GetProperty("items").EnumerateArray());
        Assert.Equal("promoted", step.GetProperty("kind").GetString());
        Assert.Equal("observed", step.GetProperty("from").GetProperty("level").GetString());
        Assert.Equal("theory", step.GetProperty("to").GetProperty("level").GetString());
        var (unknown, _) = await host.CallAsync(HttpMethod.Get, Root + $"/diff?from={seeded.SecondId}&to={Hex64}");
        Assert.Equal(404, unknown);
    }

    [Fact]
    public async Task UnavailableStore_Gives503Unavailable()
    {
        var dir = Path.Combine(_dataRoot, "identity");
        Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(Path.Combine(dir, "identity.db"), "this is not a database, secret-canary-77");
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);

        foreach (var path in new[] { Root, Root + "/versions", Root + "/versions/" + Hex64, Root + $"/diff?from={Hex64}&to={Hex64}", Root + "/proposals", Root + "/proposals/" + new string('c', 32) })
        {
            var (status, body) = await host.CallAsync(HttpMethod.Get, path);
            Assert.True(status == 503, $"GET {path}: {status}");
            Assert.Equal("unavailable", body.GetProperty("error").GetString());
            Assert.DoesNotContain("secret-canary-77", body.GetRawText(), StringComparison.Ordinal);
        }

        var (bad, _) = await host.CallAsync(HttpMethod.Get, Root + "/versions/zz");
        Assert.Equal(400, bad);
    }

    public static TheoryData<string> BadIds()
    {
        var hex32 = new string('a', 32);
        return new TheoryData<string>
        {
            "%00", "..", new string('a', 10 * 1024), new string('a', 3000), hex32[..31], hex32 + "a", Hex64[..63], hex32.ToUpperInvariant(), Hex64.ToUpperInvariant(), "g" + hex32[1..], "%C3%A0" + hex32[2..],
        };
    }

    [Theory]
    [MemberData(nameof(BadIds))]
    public async Task BadIdOrCursor_PathAndEncodingAbuse_400_Ids(string bad)
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var inPath = bad == ".." ? "..%2F" : bad;
        var urls = new List<string>
        {
            Root + "/versions/" + inPath, Root + "/proposals/" + inPath,
            Root + $"/diff?from={bad}&to={Hex64}", Root + $"/diff?from={Hex64}&to={bad}", Root + "/diff", Root + $"/diff?from={Hex64}",
            Root + "/versions/" + new string('a', 32), Root + "/proposals/" + Hex64,
        };

        foreach (var url in urls)
        {
            var (status, body) = await host.CallAsync(HttpMethod.Get, url);
            // Kestrel refuses an encoded NUL (400, empty body) and a request line over its limit (414) before routing: the id never reaches the app.
            var byServer = body.ValueKind == JsonValueKind.Undefined && status is 400 or 414;
            Assert.True(status == 400 || byServer, $"GET {url[..Math.Min(url.Length, 90)]}: {status}");
            if (!byServer)
            {
                Assert.Equal("invalid_op", body.GetProperty("error").GetString());
                if (bad.Length > 8)
                {
                    Assert.DoesNotContain(bad, body.GetRawText(), StringComparison.Ordinal);
                }
            }
        }

        Assert.Empty(host.Audit("identity.proposal"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("%2B5")]
    [InlineData("1e3")]
    [InlineData("%207")]
    [InlineData("9223372036854775808")]
    [InlineData("12345678901234567890")]
    [InlineData("%D9%A3")]
    [InlineData("")]
    [InlineData("5&cursor=6")]
    public async Task BadIdOrCursor_PathAndEncodingAbuse_400_Cursor(string cursor)
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);

        var (status, body) = await host.CallAsync(HttpMethod.Get, Root + "/versions?cursor=" + cursor);

        Assert.True(status == 400, $"cursor '{cursor}': {status}");
        var (ok, _) = await host.CallAsync(HttpMethod.Get, Root + "/versions?cursor=9223372036854775807");
        Assert.Equal(200, ok);
        Assert.Contains(body.GetProperty("error").GetString(), new[] { "invalid_op" });
    }

    [Theory]
    [InlineData("Open")]
    [InlineData("OPEN")]
    [InlineData("bogus")]
    [InlineData("")]
    [InlineData("open%00")]
    [InlineData("0")]
    [InlineData("open&status=stale")]
    public async Task BadStatus_400(string status)
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);

        var (code, body) = await host.CallAsync(HttpMethod.Get, Root + "/proposals?status=" + status);

        Assert.True(code == 400, $"status '{status}': {code}");
        Assert.Equal("invalid_op", body.GetProperty("error").GetString());
    }

    private const string SecondEntries = "json_extract(json, '$.text') = 'Risponde in modo breve'";
    private const string FirstEntries = "json_extract(json, '$.text') = 'Saluta con calma'";

    public static TheoryData<string, bool> TamperShapes() => new()
    {
        { "UPDATE entries SET json = json_set(json, '$.entryId', json('null')) WHERE " + SecondEntries, true },
        { "UPDATE entries SET json = json_set(json, '$.entryId', (SELECT entry_id FROM entries WHERE " + FirstEntries + ")) WHERE " + SecondEntries, true },
        { "UPDATE proposals SET json = json_set(json, '$.ops', json('null')) WHERE status = 'Open'", false },
        { "UPDATE proposals SET json = json_set(json, '$.ops', json('[null]')) WHERE status = 'Open'", false },
        { "UPDATE proposals SET json = '{x' WHERE status = 'Open'", false },
    };

    private static void AssertIntegrityFailed(int status, JsonElement body, string route)
    {
        Assert.True(status == 409, $"GET {route}: {status} {body.GetRawText()}");
        Assert.Equal("integrity_failed", body.GetProperty("error").GetString());
        Assert.DoesNotContain("Exception", body.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("Null", body.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(TamperShapes))]
    public async Task TamperedRows_NeverGive500_OnDiffProposalAndProposalList(string tamper, bool entryShape)
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var seeded = await Seed(host);
        var store = host.Services.GetRequiredService<IdentityStore>();
        var versionsBefore = store.ListVersions(null, 50).Count;
        RawSql(tamper);

        var diff = Root + $"/diff?from={seeded.GenesisId}&to={seeded.SecondId}";
        var (diffStatus, diffBody) = await host.CallAsync(HttpMethod.Get, diff);
        if (entryShape)
        {
            AssertIntegrityFailed(diffStatus, diffBody, diff);
        }
        else
        {
            Assert.Equal(200, diffStatus);
            Assert.Equal(2, diffBody.GetProperty("items").GetArrayLength());
        }

        var one = Root + "/proposals/" + seeded.OpenProposalId;
        var (oneStatus, oneBody) = await host.CallAsync(HttpMethod.Get, one);
        AssertIntegrityFailed(oneStatus, oneBody, one);

        var (listStatus, list) = await host.CallAsync(HttpMethod.Get, Root + "/proposals");
        Assert.True(listStatus == 200, $"GET /proposals: {listStatus} {list.GetRawText()}");
        var items = list.GetProperty("proposals").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        var good = items.Single(i => i.GetProperty("proposal_id").GetString() == seeded.ClosedProposalId);
        Assert.True(good.GetProperty("verified").GetBoolean());
        Assert.Equal("accepted", good.GetProperty("status").GetString());
        Assert.Equal(2, good.GetProperty("ops").GetArrayLength());
        var bad = items.Single(i => i.GetProperty("proposal_id").GetString() == seeded.OpenProposalId);
        Assert.False(bad.GetProperty("verified").GetBoolean());
        Assert.Equal("integrity_failed", bad.GetProperty("error").GetString());
        Assert.False(bad.TryGetProperty("ops", out _));
        Assert.Equal(versionsBefore, store.ListVersions(null, 50).Count);
        Assert.Equal(seeded.OpenProposalId, Assert.Single(store.ListProposals(ProposalStatus.Open, 50)).ProposalId);
    }

    [Fact]
    public async Task OneMalformedProposalRow_NeverHidesTheOthers_AndTheSingleRouteIs409_NotA404()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var seeded = await Seed(host);
        RawSql("UPDATE proposals SET json = '{x' WHERE status = 'Open'");

        var (listStatus, list) = await host.CallAsync(HttpMethod.Get, Root + "/proposals?status=open");
        var (allStatus, all) = await host.CallAsync(HttpMethod.Get, Root + "/proposals");
        var (oneStatus, one) = await host.CallAsync(HttpMethod.Get, Root + "/proposals/" + seeded.OpenProposalId);
        var (goneStatus, gone) = await host.CallAsync(HttpMethod.Get, Root + "/proposals/" + new string('b', 32));

        Assert.Equal(200, listStatus);
        var bad = Assert.Single(list.GetProperty("proposals").EnumerateArray());
        Assert.Equal(seeded.OpenProposalId, bad.GetProperty("proposal_id").GetString());
        Assert.Equal("open", bad.GetProperty("status").GetString());
        Assert.False(bad.GetProperty("verified").GetBoolean());
        Assert.Equal(200, allStatus);
        Assert.Equal(2, all.GetProperty("proposals").GetArrayLength());
        AssertIntegrityFailed(oneStatus, one, Root + "/proposals/{id}");
        Assert.Equal(404, goneStatus);
        Assert.Equal("not_found", gone.GetProperty("error").GetString());
    }

    [Fact]
    public async Task AForgedProposalIdInTheJson_ShowsTheRowUnviewable_NeverHidesOrDuplicatesAProposal_AndTheSingleRouteIs409()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var seeded = await Seed(host);
        RawSql("UPDATE proposals SET json = json_set(json, '$.proposalId', '" + seeded.ClosedProposalId + "') WHERE status = 'Open'");

        var (listStatus, list) = await host.CallAsync(HttpMethod.Get, Root + "/proposals");
        var (oneStatus, one) = await host.CallAsync(HttpMethod.Get, Root + "/proposals/" + seeded.OpenProposalId);
        var (closedStatus, closed) = await host.CallAsync(HttpMethod.Get, Root + "/proposals/" + seeded.ClosedProposalId);

        Assert.True(listStatus == 200, $"GET /proposals: {listStatus} {list.GetRawText()}");
        var items = list.GetProperty("proposals").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        var real = Assert.Single(items, i => i.GetProperty("proposal_id").GetString() == seeded.ClosedProposalId);
        Assert.True(real.GetProperty("verified").GetBoolean());
        Assert.Equal("accepted", real.GetProperty("status").GetString());
        var bad = Assert.Single(items, i => i.GetProperty("proposal_id").GetString() == seeded.OpenProposalId);
        Assert.False(bad.GetProperty("verified").GetBoolean());
        Assert.Equal("integrity_failed", bad.GetProperty("error").GetString());
        AssertIntegrityFailed(oneStatus, one, Root + "/proposals/{id}");
        Assert.Equal(200, closedStatus);
        Assert.Equal(seeded.ClosedProposalId, closed.GetProperty("proposal_id").GetString());
        Assert.Equal("accepted", closed.GetProperty("status").GetString());
    }

    [Fact]
    public async Task ProposalReadsOnAnUnreadableStore_Are503Unavailable_NeitherAnEmptyListNorA404()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var seeded = await Seed(host);
        RawSql("DROP TABLE proposals");

        var (listStatus, list) = await host.CallAsync(HttpMethod.Get, Root + "/proposals");
        var (oneStatus, one) = await host.CallAsync(HttpMethod.Get, Root + "/proposals/" + seeded.OpenProposalId);

        Assert.True(listStatus == 503, $"GET /proposals: {listStatus} {list.GetRawText()}");
        Assert.Equal("unavailable", list.GetProperty("error").GetString());
        Assert.True(oneStatus == 503, $"GET /proposals/{{id}}: {oneStatus} {one.GetRawText()}");
        Assert.Equal("unavailable", one.GetProperty("error").GetString());
    }

    [Fact]
    public async Task GetIdentity_WhenTheVersionsTableIsGone_Is409IntegrityFailed_NotAnEmpty200()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await Seed(host);
        RawSql("DROP TABLE versions");

        var (status, body) = await host.CallAsync(HttpMethod.Get, Root);

        AssertIntegrityFailed(status, body, Root);
        Assert.False(body.TryGetProperty("entries", out _));
    }

    [Fact]
    public async Task Versions_ARowWithANullVersionId_IsShownUnverified_TheOthersStayListed()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var seeded = await Seed(host);
        RawSql("INSERT INTO versions(version_id, parent_id, seq, motivation, author, created_at, proposal_id, json) VALUES(NULL, NULL, 99, 'm', 'a', '2026-01-01T00:00:00.0000000Z', NULL, '{}')");

        var (status, body) = await host.CallAsync(HttpMethod.Get, Root + "/versions");

        Assert.True(status == 200, $"GET /versions: {status}");
        var versions = body.GetProperty("versions").EnumerateArray().ToList();
        Assert.Equal(3, versions.Count);
        Assert.Equal(99, versions[0].GetProperty("seq").GetInt64());
        Assert.False(versions[0].GetProperty("verified").GetBoolean());
        Assert.Equal(seeded.SecondId, versions[1].GetProperty("version_id").GetString());
        Assert.True(versions[1].GetProperty("verified").GetBoolean());
        Assert.Equal(seeded.GenesisId, versions[2].GetProperty("version_id").GetString());
    }

    [Fact]
    public async Task ProposalWithNullEvidenceItem_SkipsIt_AndStaysViewable()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var seeded = await Seed(host);
        RawSql("UPDATE proposals SET json = json_set(json, '$.evidence', json('[null]')) WHERE status = 'Open'");

        var (status, body) = await host.CallAsync(HttpMethod.Get, Root + "/proposals/" + seeded.OpenProposalId);
        var (listStatus, list) = await host.CallAsync(HttpMethod.Get, Root + "/proposals?status=open");

        Assert.True(status == 200, $"{status} {body.GetRawText()}");
        Assert.Empty(body.GetProperty("evidence").EnumerateArray());
        Assert.Equal(3, body.GetProperty("ops").GetArrayLength());
        Assert.Equal(200, listStatus);
        Assert.True(Assert.Single(list.GetProperty("proposals").EnumerateArray()).GetProperty("verified").GetBoolean());
    }

    [Fact]
    public async Task GetIdentity_OnAFreshDataRoot_IsEmpty200_NotATamperAlarm()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);

        var (status, body) = await host.CallAsync(HttpMethod.Get, Root);

        Assert.True(status == 200, $"GET /identity: {status} {body.GetRawText()}");
        Assert.Equal("empty", body.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("active_version_id").ValueKind);
        Assert.Empty(body.GetProperty("entries").EnumerateArray());
        Assert.Empty(host.Services.GetRequiredService<IdentityStore>().ListVersions(null, 50));
        var (versions, list) = await host.CallAsync(HttpMethod.Get, Root + "/versions");
        Assert.Equal(200, versions);
        Assert.Empty(list.GetProperty("versions").EnumerateArray());
    }

    [Fact]
    public async Task GetIdentity_WhenVersionsExistButNoneVerifies_Is409IntegrityFailed()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await Seed(host);
        RawSql("UPDATE versions SET json = '{not json'");

        var (status, body) = await host.CallAsync(HttpMethod.Get, Root);

        AssertIntegrityFailed(status, body, Root);
        Assert.Equal(2, host.Services.GetRequiredService<IdentityStore>().ListVersions(null, 50).Count);
    }

    [Theory]
    [InlineData("'{not json'")]
    [InlineData("'null'")]
    [InlineData("'[]'")]
    [InlineData("'{}'")]
    public async Task Versions_OneMalformedRow_IsShownUnverified_TheOthersStayListed(string json)
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var seeded = await Seed(host);
        RawSql("UPDATE versions SET json = " + json + " WHERE version_id = '" + seeded.SecondId + "'");

        var (status, body) = await host.CallAsync(HttpMethod.Get, Root + "/versions");

        Assert.True(status == 200, $"GET /versions: {status}");
        var versions = body.GetProperty("versions").EnumerateArray().ToList();
        Assert.Equal(2, versions.Count);
        var bad = versions[0];
        Assert.Equal(seeded.SecondId, bad.GetProperty("version_id").GetString());
        Assert.Equal(2, bad.GetProperty("seq").GetInt64());
        Assert.False(bad.GetProperty("verified").GetBoolean());
        Assert.Equal(seeded.GenesisId, versions[1].GetProperty("version_id").GetString());
        Assert.True(versions[1].GetProperty("verified").GetBoolean());
    }

    [Fact]
    public void EveryIdentityCode_HasAnItalianMessage_AndItsDocumentedStatus()
    {
        var codes = new[] { typeof(IdentityCodes), typeof(IdentityBundleCodes) }
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!)).ToList();

        Assert.Contains(IdentityCodes.AuditFailed, codes);
        foreach (var code in codes)
        {
            Assert.True(IdentityEndpoints.MessageFor(code) is { Length: > 10 } message && message != "Richiesta rifiutata.", $"no message for {code}");
        }

        Assert.Equal(403, IdentityEndpoints.StatusFor(IdentityCodes.Forbidden));
        // [modifica-test] IDENT1E2B: import_pending and bundle_inbox_mismatch join the 409 codes (they were in the 400 remainder).
        Assert.All(new[] { IdentityCodes.EmergencyStop, IdentityCodes.ProposalChanged, IdentityCodes.ProposalClosed, IdentityCodes.IntegrityFailed, IdentityBundleCodes.ImportPending, IdentityBundleCodes.InboxMismatch }, c => Assert.Equal(409, IdentityEndpoints.StatusFor(c)));
        Assert.All(new[] { IdentityCodes.Unavailable, IdentityCodes.AuditFailed }, c => Assert.Equal(503, IdentityEndpoints.StatusFor(c)));
        Assert.All(new[] { IdentityCodes.NotFound, IdentityBundleCodes.NotFound }, c => Assert.Equal(404, IdentityEndpoints.StatusFor(c)));
        Assert.All(codes.Except([IdentityCodes.Forbidden, IdentityCodes.EmergencyStop, IdentityCodes.ProposalChanged, IdentityCodes.ProposalClosed, IdentityCodes.IntegrityFailed,
            IdentityCodes.Unavailable, IdentityCodes.AuditFailed, IdentityCodes.NotFound, IdentityBundleCodes.NotFound, IdentityBundleCodes.ImportPending, IdentityBundleCodes.InboxMismatch]), c => Assert.Equal(400, IdentityEndpoints.StatusFor(c)));
    }
}
