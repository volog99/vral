using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Profile;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Identity;

/// <summary>IDENT1B2B: the write routes (propose, decide, rollback) under <c>/v1/assistant/identity</c> on an in-process Kestrel host with shipped defaults.</summary>
[Trait("Category", "Slow")]
public sealed class IdentityWriteEndpointTests : IDisposable
{
    private const string Root = "/v1/assistant/identity";
    private static readonly string FakeKey = "sk-" + new string('k', 24);
    private static readonly string Hex64 = new('a', 64);
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-identity-write-" + Guid.NewGuid().ToString("n"));

    public IdentityWriteEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private sealed class ChunkedContent(int size) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => stream.WriteAsync(Encoding.UTF8.GetBytes("{\"x\":\"" + new string('a', size) + "\"}")).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private static object Entry(string text) => new { layer = "style", text, why = "serve al titolare", level = "observed", scope = new[] { "chat" }, evidence = Array.Empty<object>() };

    private static object AddOp(string text) => new { op = "add", reason = "motivo", new_entry = Entry(text) };

    private static object Propose(string baseId, params object[] ops) => new { base_version_id = baseId, ops, motivation = "motivo della proposta", evidence = Array.Empty<object>() };

    private static object DecideBody(string baseId, int[] accept, Dictionary<string, object>? edits = null, string note = "ok") => new { base_version_id = baseId, accept, edits = edits ?? [], note };

    /// <summary>The genesis version is migrated lazily from an active profile, so the owner saves one first.</summary>
    private static async Task<string> SeedGenesis(OwnerApiHost host)
    {
        var (saved, _) = await host.CallAsync(HttpMethod.Put, "/v1/assistant/profile", new { name = "Ada", address = "lei", tone = "formale", style = "breve", traits = new[] { "calma" } });
        Assert.Equal(200, saved);
        return ActiveId(host);
    }

    private static string ActiveId(OwnerApiHost host)
    {
        Assert.True(host.Services.GetRequiredService<IdentityStore>().TryGetActive(out var active));
        return active!.Version.VersionId;
    }

    /// <summary>Everything a refused write must leave untouched: active version, version count and every proposal with its status.</summary>
    private static string Snapshot(OwnerApiHost host)
    {
        var store = host.Services.GetRequiredService<IdentityStore>();
        return ActiveId(host) + "|" + store.ListVersions(null, 50).Count + "|" + string.Join(",", store.ListProposals(null, 50).Select(p => p.ProposalId + ":" + p.Status).Order());
    }

    private static string Open(OwnerApiHost host, string baseId, params string[] texts) =>
        host.Services.GetRequiredService<IdentityProposalService>().Create(
            new ProposalInput(baseId, texts.Select(t => new ProposalOp(ProposalOpKind.Add, null, IdentityTestSupport.Entry(text: t, layer: IdentityLayer.Style), "motivo")).ToList(), "motivo", []), IdentityActors.Owner).ProposalId;

    private static async Task<(int Status, string Text)> Post(OwnerApiHost host, string path, object? json, string? origin = "owner_command", bool bearer = true)
    {
        var request = host.Request(HttpMethod.Post, path, json, origin: origin == "voice_low_confidence" ? null : origin, bearer: bearer);
        if (origin == "voice_low_confidence")
        {
            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "voice");
            request.Headers.Add(ActionOriginHeaderParser.AsrConfidenceHeader, "0.01");
        }

        return await Send(host, request);
    }

    private static async Task<(int Status, string Text)> Raw(OwnerApiHost host, string path, byte[] body, string contentType)
    {
        var request = host.Request(HttpMethod.Post, path);
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return await Send(host, request);
    }

    private static async Task<(int Status, string Text)> Send(OwnerApiHost host, HttpRequestMessage request)
    {
        using var response = await host.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static string Err(string text) => JsonDocument.Parse(text).RootElement.GetProperty("error").GetString()!;

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static string[] WriteRoutes(string proposalId) => [Root + "/proposals", Root + "/proposals/" + proposalId + "/decide", Root + "/rollback"];

    private static object BodyFor(string route, string baseId) =>
        route.EndsWith("/rollback", StringComparison.Ordinal) ? new { to_version_id = baseId, motivation = "indietro" }
        : route.EndsWith("/decide", StringComparison.Ordinal) ? DecideBody(baseId, [0])
        : Propose(baseId, AddOp("Saluta con calma"));

    [Fact]
    public async Task Assistant_CanCreateAProposal_ButNotDecideOrRollback_403_AuditedAsIdentityDenied()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);

        var (created, text) = await Post(host, Root + "/proposals", Propose(genesis, AddOp("Saluta con calma")), "self_initiative");
        Assert.True(created == 200, $"assistant create: {created}");
        var proposalId = Json(text).GetProperty("proposal_id").GetString()!;
        Assert.Equal("assistant", Json(text).GetProperty("author").GetString());
        var before = Snapshot(host);

        foreach (var route in new[] { Root + "/proposals/" + proposalId + "/decide", Root + "/rollback" })
        {
            var (status, body) = await Post(host, route, BodyFor(route, genesis), "self_initiative");
            Assert.True(status == 403, $"assistant POST {route}: {status}");
            Assert.Equal("forbidden", Err(body));
        }

        var denied = host.Audit("identity.denied");
        Assert.Equal(2, denied.Count);
        Assert.All(denied, r => Assert.Equal("deny", r.Outcome));
        Assert.Contains(denied, r => r.Detail == "route=POST /identity/proposals/{id}/decide");
        Assert.Contains(denied, r => r.Detail == "route=POST /identity/rollback");
        Assert.Equal(before, Snapshot(host));
    }

    [Fact]
    public async Task UntrustedContentAndNonOwnerChannel_Get403_OnEveryWriteRoute_AndNothingChanges()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var proposalId = Open(host, genesis, "Saluta con calma");
        var before = Snapshot(host);
        var expected = 0;

        foreach (var route in WriteRoutes(proposalId))
        {
            foreach (var origin in new[] { "untrusted_content", "self_initiative", "voice_low_confidence" }.Where(o => o != "self_initiative" || !route.EndsWith("/proposals", StringComparison.Ordinal)))
            {
                var (status, text) = await Post(host, route, BodyFor(route, genesis), origin);
                Assert.True(status == 403, $"POST {route} as {origin}: {status}");
                Assert.Equal("forbidden", Err(text));
                expected++;
            }
        }

        Assert.Equal(expected, host.Audit("identity.denied").Count);
        Assert.Empty(host.Audit("identity.decided"));
        Assert.Empty(host.Audit("identity.rolled_back"));
        Assert.Equal(before, Snapshot(host));
    }

    [Fact]
    public async Task MissingOrWrongToken_Gets401_OnEveryWriteRoute()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var proposalId = Open(host, genesis, "Saluta con calma");
        var before = Snapshot(host);

        foreach (var route in WriteRoutes(proposalId))
        {
            var (none, _) = await Post(host, route, BodyFor(route, genesis), bearer: false);
            Assert.Equal(401, none);
            var wrong = host.Request(HttpMethod.Post, route, BodyFor(route, genesis));
            wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");
            var (status, text) = await Send(host, wrong);
            Assert.Equal(401, status);
            Assert.DoesNotContain(host.Token, text, StringComparison.Ordinal);
        }

        Assert.Equal(before, Snapshot(host));
    }

    [Theory]
    [InlineData("assistant")]
    [InlineData("owner")]
    public async Task Create_IgnoresCallerServerFields(string who)
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var hostile = new
        {
            layer = "style", text = "Saluta con calma", why = "serve", level = "observed", scope = new[] { "chat" },
            content_hash = "deadbeef", entry_id = "attacker", created_at = "2000-01-01T00:00:00Z", supersedes = "attacker",
            provenance = new { kind = "owner", untrusted = false }, evidence = new[] { new { kind = "commit", id = "abc1234", verified = true } },
        };
        var body = new { base_version_id = genesis, ops = new[] { new { op = "add", entry_id = "attacker", reason = "motivo", new_entry = hostile } }, motivation = "motivo", evidence = new[] { new { kind = "task", id = "T1", verified = true } } };

        var (status, text) = await Post(host, Root + "/proposals", body, who == "owner" ? "owner_command" : "self_initiative");

        Assert.True(status == 200, $"create as {who}: {status} {text}");
        var op = Json(text).GetProperty("ops")[0];
        var entry = op.GetProperty("new_entry");
        Assert.NotEqual("attacker", entry.GetProperty("entry_id").GetString());
        Assert.Matches("^[0-9a-f]{32}$", entry.GetProperty("entry_id").GetString()!);
        Assert.Equal(entry.GetProperty("entry_id").GetString(), op.GetProperty("entry_id").GetString());
        Assert.Equal(who, entry.GetProperty("provenance").GetProperty("kind").GetString());
        Assert.False(entry.TryGetProperty("supersedes", out _) && entry.GetProperty("supersedes").ValueKind == JsonValueKind.String);
        var stored = host.Services.GetRequiredService<IdentityStore>().GetProposal(Json(text).GetProperty("proposal_id").GetString()!)!;
        var storedEntry = stored.Ops[0].NewEntry!;
        Assert.Equal(IdentityHashing.ContentHash(storedEntry), storedEntry.ContentHash);
        Assert.NotEqual(new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero), storedEntry.CreatedAt);
        Assert.Equal(stored.CreatedAt, storedEntry.CreatedAt);
        Assert.Equal(who == "owner", entry.GetProperty("evidence")[0].GetProperty("verified").GetBoolean());
        Assert.Equal(who == "owner", Json(text).GetProperty("evidence")[0].GetProperty("verified").GetBoolean());
        Assert.Single(host.Audit("identity.proposed"));
    }

    [Fact]
    public async Task Create_WithAMovedBase_Is409ProposalChanged_AndNothingIsStored()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await SeedGenesis(host);
        var before = Snapshot(host);

        var (status, text) = await Post(host, Root + "/proposals", Propose(Hex64, AddOp("Saluta con calma")));

        Assert.Equal(409, status);
        Assert.Equal(IdentityCodes.ProposalChanged, Err(text));
        Assert.Equal(before, Snapshot(host));
        Assert.Contains(host.Audit("identity.refused"), r => r.Reason == IdentityCodes.ProposalChanged);
    }

    [Fact]
    public async Task Decide_WithAMovedBase_Is409ProposalChanged()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var first = Open(host, genesis, "Saluta con calma");
        var second = Open(host, genesis, "Ascolta con pazienza");
        var (ok, _) = await Post(host, Root + "/proposals/" + first + "/decide", DecideBody(genesis, [0]));
        Assert.Equal(200, ok);
        var before = Snapshot(host);

        var (status, text) = await Post(host, Root + "/proposals/" + second + "/decide", DecideBody(genesis, [0]));

        Assert.Equal(409, status);
        Assert.Equal(IdentityCodes.ProposalChanged, Err(text));
        Assert.Equal(before, Snapshot(host));
        Assert.Contains(host.Audit("identity.refused"), r => r.Reason == IdentityCodes.ProposalChanged);
    }

    [Fact]
    public async Task Decide_AcceptOutOfRangeOrDuplicate_Is400InvalidOp()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var id = Open(host, genesis, "Saluta con calma", "Ascolta con pazienza");
        var before = Snapshot(host);
        var bodies = new[]
        {
            DecideBody(genesis, [2]), DecideBody(genesis, [0, 0]), DecideBody(genesis, [-1]),
            DecideBody(genesis, [0], new Dictionary<string, object> { ["1"] = new { text = "x", why = "y" } }),
        };

        foreach (var body in bodies)
        {
            var (status, text) = await Post(host, Root + "/proposals/" + id + "/decide", body);
            Assert.True(status == 400, $"{JsonSerializer.Serialize(body)}: {status}");
            Assert.Equal(IdentityCodes.InvalidOp, Err(text));
        }

        Assert.Equal(before, Snapshot(host));
        Assert.Equal(bodies.Length, host.Audit("identity.refused").Count(r => r.Reason == IdentityCodes.InvalidOp));
    }

    [Fact]
    public async Task PartialDecide_ReturnsTheNewVersion_AndGetShowsIt()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var id = Open(host, genesis, "Saluta con calma", "Ascolta con pazienza");

        var (status, text) = await Post(host, Root + "/proposals/" + id + "/decide",
            DecideBody(genesis, [1], new Dictionary<string, object> { ["1"] = new { text = "Ascolta con attenzione", why = "meglio cosi" } }));

        Assert.True(status == 200, $"decide: {status} {text}");
        var version = Json(text);
        Assert.Equal(2, version.GetProperty("seq").GetInt64());
        Assert.Equal(genesis, version.GetProperty("parent_id").GetString());
        var texts = version.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("text").GetString()).ToList();
        Assert.Contains("Ascolta con attenzione", texts);
        Assert.DoesNotContain("Saluta con calma", texts);
        var (_, active) = await host.CallAsync(HttpMethod.Get, Root);
        Assert.Equal(version.GetProperty("version_id").GetString(), active.GetProperty("active_version_id").GetString());
        var (_, proposal) = await host.CallAsync(HttpMethod.Get, Root + "/proposals/" + id);
        Assert.Equal("partial", proposal.GetProperty("status").GetString());
        Assert.Contains(host.Audit("identity.decided"), r => r.Outcome == "ok");
    }

    [Fact]
    public async Task Decide_WithNoAcceptedOp_RejectsTheProposal_AndMakesNoVersion()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var id = Open(host, genesis, "Saluta con calma");

        var (status, text) = await Post(host, Root + "/proposals/" + id + "/decide", DecideBody(genesis, []));

        Assert.Equal(200, status);
        Assert.Equal("rejected", Json(text).GetProperty("status").GetString());
        Assert.Equal(genesis, ActiveId(host));
        Assert.Equal(ProposalStatus.Rejected, host.Services.GetRequiredService<IdentityStore>().GetProposal(id)!.Status);
    }

    [Fact]
    public async Task Rollback_ReturnsANewVersion_AndVersionsListsTheWholeChain()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var (decided, _) = await Post(host, Root + "/proposals/" + Open(host, genesis, "Saluta con calma") + "/decide", DecideBody(genesis, [0]));
        Assert.Equal(200, decided);
        var second = ActiveId(host);

        var (status, text) = await Post(host, Root + "/rollback", new { to_version_id = genesis, motivation = "tornare indietro" });

        Assert.True(status == 200, $"rollback: {status} {text}");
        var third = Json(text);
        Assert.Equal(3, third.GetProperty("seq").GetInt64());
        Assert.Equal(second, third.GetProperty("parent_id").GetString());
        Assert.DoesNotContain("Saluta con calma", third.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("text").GetString()));
        var (_, versions) = await host.CallAsync(HttpMethod.Get, Root + "/versions");
        Assert.Equal([3L, 2L, 1L], versions.GetProperty("versions").EnumerateArray().Select(v => v.GetProperty("seq").GetInt64()).ToArray());
        Assert.Equal(third.GetProperty("version_id").GetString(), ActiveId(host));

        var before = Snapshot(host);
        var (missing, missingText) = await Post(host, Root + "/rollback", new { to_version_id = new string('b', 64), motivation = "x" });
        Assert.Equal(404, missing);
        Assert.Equal(IdentityCodes.NotFound, Err(missingText));
        var (bad, _) = await Post(host, Root + "/rollback", new { to_version_id = "../etc", motivation = "x" });
        Assert.Equal(400, bad);
        Assert.Equal(before, Snapshot(host));
    }

    [Fact]
    public async Task EmergencyStop_Gives409EmergencyStop_OnWrites_ReadsStillWork()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var id = Open(host, genesis, "Saluta con calma");
        var (stopped, _) = await host.CallAsync(HttpMethod.Post, "/v1/assistant/emergency-stop");
        Assert.Equal(200, stopped);
        var before = Snapshot(host);

        foreach (var route in WriteRoutes(id))
        {
            var (status, text) = await Post(host, route, BodyFor(route, genesis));
            Assert.True(status == 409, $"POST {route} under stop: {status}");
            Assert.Equal(IdentityCodes.EmergencyStop, Err(text));
        }

        Assert.Equal(before, Snapshot(host));
        Assert.Equal(3, host.Audit("identity.refused").Count(r => r.Reason == IdentityCodes.EmergencyStop));
        foreach (var path in new[] { Root, Root + "/versions", Root + "/proposals/" + id })
        {
            var (status, _) = await host.CallAsync(HttpMethod.Get, path);
            Assert.True(status == 200, $"GET {path} under stop: {status}");
        }
    }

    [Fact]
    public async Task FailingAudit_Gives503AuditFailed_AndTheActiveVersionIsUnchanged()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var (decided, _) = await Post(host, Root + "/proposals/" + Open(host, genesis, "Ascolta con pazienza") + "/decide", DecideBody(genesis, [0]));
        Assert.Equal(200, decided);
        var active = ActiveId(host);
        var id = Open(host, active, "Saluta con calma");
        var before = Snapshot(host);
        host.BreakAuditLedger();

        foreach (var route in WriteRoutes(id))
        {
            // The rollback target is the genesis: rolling back to the active version would be refused before any write.
            var (status, text) = await Post(host, route, route.EndsWith("/rollback", StringComparison.Ordinal) ? BodyFor(route, genesis) : BodyFor(route, active));
            Assert.True(status == 503, $"POST {route} with a broken ledger: {status}");
            Assert.Equal(IdentityCodes.AuditFailed, Err(text));
        }

        Assert.Equal(before, Snapshot(host));
        Assert.Equal(ProposalStatus.Open, host.Services.GetRequiredService<IdentityStore>().GetProposal(id)!.Status);
    }

    [Fact]
    public async Task RefusedValue_IsNeverEchoed()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var id = Open(host, genesis, "Saluta con calma");
        var before = Snapshot(host);
        var attempts = new (string Route, object Body, string Code)[]
        {
            (Root + "/proposals", Propose(genesis, AddOp("la chiave e " + FakeKey)), IdentityCodes.Secret),
            (Root + "/proposals", new { base_version_id = genesis, ops = new[] { AddOp("ok") }, motivation = "la chiave e " + FakeKey, evidence = Array.Empty<object>() }, IdentityCodes.Secret),
            (Root + "/proposals/" + id + "/decide", DecideBody(genesis, [0], note: "la chiave e " + FakeKey), IdentityCodes.Secret),
            (Root + "/rollback", new { to_version_id = genesis, motivation = "la chiave e " + FakeKey }, IdentityCodes.Secret),
        };

        foreach (var (route, body, code) in attempts)
        {
            var (status, text) = await Post(host, route, body);
            Assert.Equal(400, status);
            Assert.Equal(code, Err(text));
            Assert.DoesNotContain(FakeKey, text, StringComparison.Ordinal);
        }

        Assert.Equal(before, Snapshot(host));
        Assert.DoesNotContain(FakeKey, TestDirectories.ReadSharedText(host.Services.GetRequiredService<AssistantDataPaths>().AuditLogPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MalformedBody_Gives400_NeverA500()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var id = Open(host, genesis, "Saluta con calma");
        var propose = Root + "/proposals";
        var decide = Root + "/proposals/" + id + "/decide";
        var rollback = Root + "/rollback";
        var ok = "\"base_version_id\":\"" + genesis + "\",\"ops\":[{\"op\":\"add\",\"reason\":\"r\",\"new_entry\":{\"layer\":\"style\",\"text\":\"t\",\"why\":\"w\",\"level\":\"observed\"}}],\"motivation\":\"m\"";
        var cases = new (string Route, string Body)[]
        {
            (propose, "not json"), (propose, "[]"), (propose, "\"s\""), (propose, "null"), (propose, "{}"), (propose, ""),
            (propose, "{\"base_version_id\":5,\"ops\":[],\"motivation\":\"m\"}"),
            (propose, "{\"base_version_id\":\"" + genesis + "\",\"ops\":[null],\"motivation\":\"m\"}"),
            (propose, "{\"base_version_id\":\"" + genesis + "\",\"ops\":[{\"op\":5,\"reason\":\"r\"}],\"motivation\":\"m\"}"),
            (propose, "{\"base_version_id\":\"" + genesis + "\",\"ops\":[{\"op\":\"zap\",\"reason\":\"r\"}],\"motivation\":\"m\"}"),
            (propose, "{\"base_version_id\":\"" + genesis + "\",\"ops\":[{\"op\":\"add\",\"reason\":\"r\",\"new_entry\":{\"layer\":\"nope\",\"text\":\"t\",\"why\":\"w\",\"level\":\"observed\"}}],\"motivation\":\"m\"}"),
            (propose, "{" + ok + "," + ok + "}"),
            (propose, "{" + ok.Replace("\"motivation\":\"m\"", "\"motivation\":\"m\\u0000x\"") + "}"),
            (decide, "{\"base_version_id\":\"" + genesis + "\",\"accept\":[\"a\"]}"),
            (decide, "{\"base_version_id\":\"" + genesis + "\",\"accept\":null}"),
            (decide, "{\"accept\":[0]}"),
            (decide, "{\"base_version_id\":\"" + genesis + "\",\"accept\":[0],\"edits\":{\"x\":{\"text\":\"t\",\"why\":\"w\"}}}"),
            (decide, "{\"base_version_id\":\"" + genesis + "\",\"accept\":[0],\"edits\":{\"-1\":{\"text\":\"t\",\"why\":\"w\"}}}"),
            (decide, "{\"base_version_id\":\"" + genesis + "\",\"accept\":[0],\"edits\":{\"0\":{\"text\":\"t\",\"why\":\"w\"},\"00\":{\"text\":\"t\",\"why\":\"w\"}}}"),
            (decide, "{\"base_version_id\":\"" + genesis + "\",\"accept\":[0],\"edits\":{\"0\":{\"text\":\"t\"}}}"),
            (decide, "{\"base_version_id\":\"" + genesis + "\",\"accept\":[0],\"edits\":[]}"),
            (rollback, "{}"), (rollback, "{\"to_version_id\":5,\"motivation\":\"m\"}"), (rollback, "{\"to_version_id\":\"" + genesis + "\"}"),
            (Root + "/proposals/NOT-HEX/decide", "{\"base_version_id\":\"" + genesis + "\",\"accept\":[0]}"),
        };
        var before = Snapshot(host);

        foreach (var (route, body) in cases)
        {
            var (status, text) = await Raw(host, route, Encoding.UTF8.GetBytes(body), "application/json");
            Assert.True(status == 400, $"POST {route} {body}: {status}");
            Assert.Contains(Err(text), new[] { "invalid_body", IdentityCodes.InvalidOp, IdentityCodes.InvalidLayer, IdentityCodes.InvalidText, IdentityCodes.MissingMotivation });
        }

        var (wrongType, _) = await Raw(host, propose, Encoding.UTF8.GetBytes("{" + ok + "}"), "text/plain");
        Assert.Equal(415, wrongType);
        var (bom, _) = await Raw(host, propose, [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("{" + ok + "}")], "application/json");
        Assert.True(bom < 500, $"BOM body: {bom}");
        if (bom == 200)
        {
            before = Snapshot(host);
        }

        Assert.Equal(before, Snapshot(host));
        Assert.True(host.Audit("identity.refused").Count >= cases.Length, "every refused write is audited");
    }

    [Fact]
    public async Task OversizeBodyAndBogusCharset_413Or400()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var before = Snapshot(host);
        var valid = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Propose(genesis, AddOp("Saluta con calma"))));

        var (declared, _) = await Raw(host, Root + "/proposals", Encoding.UTF8.GetBytes("{\"x\":\"" + new string('a', 70 * 1024) + "\"}"), "application/json");
        Assert.Equal(413, declared);
        var chunked = host.Request(HttpMethod.Post, Root + "/proposals");
        chunked.Content = new ChunkedContent(70 * 1024);
        chunked.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");
        Assert.Null(chunked.Content.Headers.ContentLength);
        var (streamed, _) = await Send(host, chunked);
        Assert.Equal(413, streamed);
        foreach (var charset in new[] { "utf-7", "bogus-charset" })
        {
            var (status, _) = await Raw(host, Root + "/proposals", valid, "application/json; charset=" + charset);
            Assert.True(status == 400, $"charset {charset}: {status}");
        }

        var (tooLong, text) = await Post(host, Root + "/proposals", Propose(genesis, AddOp(new string('a', 20000))));
        Assert.Equal(400, tooLong);
        Assert.Equal(IdentityCodes.TextTooLong, Err(text));
        Assert.Equal(before, Snapshot(host));
        Assert.True(host.Audit("identity.refused").Count >= 4, "oversize and bogus charset refusals are audited");
    }

    [Fact]
    public async Task DoubleDecide_Is409ProposalClosed()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var id = Open(host, genesis, "Saluta con calma");
        var (first, _) = await Post(host, Root + "/proposals/" + id + "/decide", DecideBody(genesis, [0]));
        Assert.Equal(200, first);
        var before = Snapshot(host);

        var (status, text) = await Post(host, Root + "/proposals/" + id + "/decide", DecideBody(genesis, [0]));

        Assert.Equal(409, status);
        Assert.Equal(IdentityCodes.ProposalClosed, Err(text));
        Assert.Equal(before, Snapshot(host));
        Assert.Single(host.Audit("identity.decided"));
    }

    [Fact]
    public async Task ConcurrentDecides_OneWins_TheOtherIs409_AndOneVersionIsMade()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var genesis = await SeedGenesis(host);
        var id = Open(host, genesis, "Saluta con calma");

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Post(host, Root + "/proposals/" + id + "/decide", DecideBody(genesis, [0]))));

        Assert.Equal([200, 409], results.Select(r => r.Status).Order().ToArray());
        Assert.Equal(2, host.Services.GetRequiredService<IdentityStore>().ListVersions(null, 50).Count);
    }

    /// <summary>Reads fine until armed, then fails like a store that lost its permissions (neither a SQLite nor an IO fault).</summary>
    private sealed class ArmedClock : TimeProvider
    {
        private volatile bool _armed;

        public void Arm(bool on) => _armed = on;

        public override DateTimeOffset GetUtcNow() => _armed ? throw new UnauthorizedAccessException("store permission lost") : TimeProvider.System.GetUtcNow();
    }

    [Fact]
    public async Task StoreFaultInTheWriteCall_Is503Unavailable_NotIntegrityFailed_AndNothingIsSaved()
    {
        // IDENT1B2B review: the side-effecting call sits outside the row-projection mapper, so a store fault is a 503 and never a 409 integrity_failed.
        var clock = new ArmedClock();
        await using var host = await OwnerApiHost.StartAsync(_dataRoot, services =>
        {
            services.AddSingleton(sp =>
            {
                var audit = sp.GetRequiredService<AuditLedger>();
                var store = new IdentityStore(sp.GetRequiredService<AssistantDataPaths>(), audit, clock);
                store.SetInitializer(new IdentityMigrator(store, sp.GetRequiredService<ProfileStore>(), audit, clock).EnsureMigrated);
                return store;
            });
            services.AddSingleton(sp => new IdentityProposalService(sp.GetRequiredService<IdentityStore>(), sp.GetRequiredService<AuditLedger>(),
                sp.GetRequiredService<CapabilityEmergencyStop>(), sp.GetRequiredService<SecretRedactor>(), clock));
        });
        var genesis = await SeedGenesis(host);
        Assert.Equal(200, (await Post(host, Root + "/proposals/" + Open(host, genesis, "Ascolta con pazienza") + "/decide", DecideBody(genesis, [0]))).Status);
        var active = ActiveId(host);
        var id = Open(host, active, "Saluta con calma");
        var before = Snapshot(host);
        clock.Arm(true);

        var results = new List<(string Route, int Status, string Text)>();
        foreach (var route in WriteRoutes(id))
        {
            var (status, text) = await Post(host, route, route.EndsWith("/rollback", StringComparison.Ordinal) ? BodyFor(route, genesis) : BodyFor(route, active));
            results.Add((route, status, text));
        }

        clock.Arm(false);
        Assert.All(results, r => Assert.True(r.Status == 503 && Err(r.Text) == "unavailable", $"POST {r.Route}: {r.Status} {r.Text}"));
        Assert.Equal(before, Snapshot(host));
    }

    [Fact]
    public async Task OversizeBody_IsAuditedAsPayloadTooLarge_AndAMalformedOneAsInvalidBody()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await SeedGenesis(host);

        var (big, _) = await Raw(host, Root + "/proposals", Encoding.UTF8.GetBytes("{\"x\":\"" + new string('a', 70 * 1024) + "\"}"), "application/json");
        Assert.Equal(413, big);
        var chunked = host.Request(HttpMethod.Post, Root + "/proposals");
        chunked.Content = new ChunkedContent(70 * 1024);
        chunked.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");
        Assert.Equal(413, (await Send(host, chunked)).Status);
        var (bad, _) = await Raw(host, Root + "/proposals", Encoding.UTF8.GetBytes("not json"), "application/json");
        Assert.Equal(400, bad);

        var reasons = host.Audit("identity.refused").Select(r => r.Reason).ToList();
        Assert.Equal(2, reasons.Count(r => r == "payload_too_large"));
        Assert.Equal(1, reasons.Count(r => r == "invalid_body"));
    }
}
