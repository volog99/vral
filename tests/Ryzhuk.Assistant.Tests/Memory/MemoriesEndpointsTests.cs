using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>
/// MEMLOCAL1B1: the owner-only <c>/v1/assistant/memories</c> list and status on an in-process Kestrel host (ephemeral port, temp data
/// root) with the real audit ledger and stores. Reads are always local: no model, no embedder, no network.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class MemoriesEndpointsTests : IDisposable
{
    private const string Base = "/v1/assistant/memories";
    private const string WorkingBase = "/v1/assistant/working-memory";
    private const string Sentinel = "SENTINEL-MEMORIES-ENDPOINT-5e21a9";
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";

    /// <summary>Every <c>/memories</c> route; later tasks (1B2, 1C) extend this list and so the hostile theories below.</summary>
    private static readonly string[] Routes = [Base, Base + "?limit=5", Base + "/status", Base + "/mem-0123456789ab", Base + "/mem-0123456789ab/versions", Base + "/search?q=x", Base + "/search?q=x&mode=hybrid", Base + "/galaxy", Base + "/archive", Base + "/archive?limit=5", Post + Base + "/mem-0123456789ab/archive", Post + Base + "/mem-0123456789ab/restore"];

    // A route entry starting with this prefix is a POST; every other entry is a GET.
    private const string Post = "POST ";
    private const string ConfirmHeader = "X-Confirm-Id";

    private static HttpMethod MethodOf(string route) => route.StartsWith(Post, StringComparison.Ordinal) ? HttpMethod.Post : HttpMethod.Get;

    private static string PathOf(string route) => route.StartsWith(Post, StringComparison.Ordinal) ? route[Post.Length..] : route;

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-mem-api-" + Guid.NewGuid().ToString("n"));
    private int _seq;

    public MemoriesEndpointsTests()
    {
        Directory.CreateDirectory(_dataRoot);
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work"); // the default coding work root: a sibling of the data directory
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task EveryMemoriesRoute_WithoutValidBearer_401_AndNothingChanges(string? token)
    {
        await using var host = await StartAsync();
        Seed(host, Sentinel, "2026-05-01T10:00:00.0000000+00:00");
        var before = host.Store.List();
        var auditBefore = DenyCount(host);

        foreach (var route in Routes)
        {
            using var request = host.Request(MethodOf(route), PathOf(route), bearer: false);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await host.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.DoesNotContain(Sentinel, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Equal(before, host.Store.List());
        Assert.Equal(auditBefore, DenyCount(host));
        Assert.Empty(host.Model.Calls);
    }

    [Fact]
    public async Task EveryMemoriesRoute_NonOwnerOrigin_403_SameBody_NothingChanged_DenyAudited()
    {
        await using var host = await StartAsync();
        Seed(host, Sentinel, "2026-05-01T10:00:00.0000000+00:00");
        var before = host.Store.List();
        var denyBefore = DenyCount(host);
        var calls = 0;

        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            foreach (var route in Routes)
            {
                using var response = await host.SendAsync(host.Request(MethodOf(route), PathOf(route), origin: origin));
                calls++;

                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
                Assert.Equal("""{"error":"forbidden"}""", await response.Content.ReadAsStringAsync());
            }
        }

        Assert.Equal(before, host.Store.List());
        Assert.Equal(denyBefore + calls, DenyCount(host));
        var memoryAudit = host.Audit.Where(r => r.Action.StartsWith("memory.", StringComparison.Ordinal)).ToList();
        Assert.All(memoryAudit, r => Assert.DoesNotContain(Sentinel, r.Detail + r.Reason, StringComparison.Ordinal));
        Assert.Contains(memoryAudit, r => r.Action == "memory.records_read" && r.Outcome == "deny");
        Assert.Contains(memoryAudit, r => r.Action == "memory.status_read" && r.Outcome == "deny");
        Assert.Contains(memoryAudit, r => r.Action == "memory.record_read" && r.Outcome == "deny");
        Assert.Contains(memoryAudit, r => r.Action == "memory.versions_read" && r.Outcome == "deny");
        Assert.Contains(memoryAudit, r => r.Action == "memory.records_searched" && r.Outcome == "deny");
        Assert.Contains(memoryAudit, r => r.Action == "memory.galaxy_read" && r.Outcome == "deny");
        Assert.Contains(memoryAudit, r => r.Action == "memory.archive_read" && r.Outcome == "deny");
        Assert.Contains(memoryAudit, r => r.Action == "memory.archived" && r.Outcome == "deny");
        Assert.Contains(memoryAudit, r => r.Action == "memory.restored" && r.Outcome == "deny");
    }

    [Theory]
    [InlineData("untrusted_content", "")]
    [InlineData("self_initiative", "")]
    [InlineData("untrusted_content", "?state=archived")]
    [InlineData("self_initiative", "?limit=0")]
    [InlineData("untrusted_content", "?limit=201")]
    [InlineData("self_initiative", "?cursor=%25%25%25")]
    [InlineData("untrusted_content", "?limit=1&limit=2")]
    [InlineData("self_initiative", "?area=nope&kind=session_summary")]
    [InlineData("untrusted_content", "/..%2f")]
    [InlineData("self_initiative", "/mem-")]
    [InlineData("untrusted_content", "/mem-ffffffffffff")]
    [InlineData("self_initiative", "/mem-ffffffffffff/versions")]
    [InlineData("untrusted_content", "/..%2f/versions")]
    [InlineData("self_initiative", "/mem-/versions")]
    [InlineData("untrusted_content", "/search?q=x")]
    [InlineData("self_initiative", "/search")]
    [InlineData("untrusted_content", "/search?q=")]
    [InlineData("self_initiative", "/search?q=x&mode=semantic&limit=0")]
    [InlineData("untrusted_content", "/search?q=x&q=y&mode=text&mode=text&limit=1&limit=2")]
    [InlineData("self_initiative", "/search?q=%22%00NEAR(a%20b)&limit=abc")]
    [InlineData("untrusted_content", "/search?q=x&mode=hybrid&limit=0")]
    [InlineData("self_initiative", "/search?q=&mode=hybrid")]
    [InlineData("untrusted_content", "/galaxy")]
    [InlineData("self_initiative", "/galaxy?x=%00&x=2")]
    public async Task MemoriesRoute_NonOwnerOrigin_InvalidInput_403BeforeValidation_OneDenyAudit_NothingChanged(string origin, string suffix)
    {
        await using var host = await StartAsync();
        var seeded = Seed(host, Sentinel, "2026-05-01T10:00:00.0000000+00:00");
        var before = host.Store.List();
        var denyBefore = DenyCount(host);
        // An unknown id is NotFound for the owner: the non-owner must not learn that either, so 403 holds for known and unknown ids alike.
        var route = Base + suffix;

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, route, origin: origin));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("""{"error":"forbidden"}""", body);
        Assert.Equal(denyBefore + 1, DenyCount(host));
        Assert.Equal(before, host.Store.List());
        Assert.Equal(seeded, Assert.Single(host.Store.List()).Id);
        Assert.All(host.Audit.Where(r => r.Action.StartsWith("memory.", StringComparison.Ordinal)), r => Assert.DoesNotContain(Sentinel, r.Detail + r.Reason, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnyMemoriesRoute_WithoutAnOriginHeader_400()
    {
        await using var host = await StartAsync();

        foreach (var route in Routes)
        {
            using var response = await host.SendAsync(host.Request(MethodOf(route), PathOf(route), origin: null));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task GetMemories_RyzhukOsUnreachable_200_WithLocalData()
    {
        TestPeerToken.Write(Path.Combine(_dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");
        var closedPort = FindFreeEphemeralPort();
        var original = Environment.GetEnvironmentVariable("RYZHUK_OS_ADAPTER_URL");
        Environment.SetEnvironmentVariable("RYZHUK_OS_ADAPTER_URL", $"http://127.0.0.1:{closedPort}");
        try
        {
            await using var host = await StartAsync();
            var id = Seed(host, "Decisione locale", "2026-05-01T10:00:00.0000000+00:00");

            using var control = await host.SendAsync(host.Request(HttpMethod.Get, "/v1/assistant/memory?q=prova"));
            using var list = await host.SendAsync(host.Request(HttpMethod.Get, Base));
            using var status = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/status"));

            Assert.Equal(HttpStatusCode.ServiceUnavailable, control.StatusCode);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            Assert.Equal(id, Assert.Single((await ReadJsonAsync(list)).GetProperty("items").EnumerateArray()).GetProperty("id").GetString());
            Assert.Equal(HttpStatusCode.OK, status.StatusCode);
            Assert.Equal(1, (await ReadJsonAsync(status)).GetProperty("active").GetInt32());
        }
        finally
        {
            Environment.SetEnvironmentVariable("RYZHUK_OS_ADAPTER_URL", original);
        }
    }

    [Fact]
    public async Task MemoriesReads_SpyEmbedder_ZeroModelCalls()
    {
        var spy = new CountingEmbedder();
        await using var host = await StartAsync(spy);
        var id = Seed(host, "Una decisione", "2026-05-01T10:00:00.0000000+00:00");

        using var list = await host.SendAsync(host.Request(HttpMethod.Get, Base));
        using var status = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/status"));
        using var card = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/" + id));
        using var versions = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/" + id + "/versions"));

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        Assert.Equal(HttpStatusCode.OK, card.StatusCode);
        Assert.Equal(HttpStatusCode.OK, versions.StatusCode);
        Assert.Equal(0, spy.Calls);
        Assert.Equal(0, host.Embeddings.Calls);
        Assert.Empty(host.Model.Calls);
    }

    [Fact]
    public async Task GetMemories_FirstPageWithoutCursor_NewestFirst()
    {
        await using var host = await StartAsync();
        var oldest = Seed(host, "uno", "2026-05-01T10:00:00.0000000+00:00");
        var newest = Seed(host, "tre", "2026-05-03T10:00:00.0000000+00:00");
        var middle = Seed(host, "due", "2026-05-02T10:00:00.0000000+00:00");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base));
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([newest, middle, oldest], Ids(body));
        Assert.True(IsNullOrAbsent(body, "next_cursor"));
    }

    [Fact]
    public async Task GetMemories_FiltersAreaKindState_AndPagesWithCursor()
    {
        await using var host = await StartAsync();
        var all = new List<string>();
        for (var i = 0; i < 60; i++)
        {
            // Records 49 and 50 share one updated_at: newest first they are the last of page one and the first of page two.
            var slot = i == 50 ? 49 : i;
            var at = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(-slot * 7).ToString("O", CultureInfo.InvariantCulture);
            all.Add(Seed(host, "record " + i, at));
        }

        using var firstResponse = await host.SendAsync(host.Request(HttpMethod.Get, Base + "?limit=50"));
        var first = await ReadJsonAsync(firstResponse);
        var cursor = first.TryGetProperty("next_cursor", out var firstCursor) ? firstCursor.GetString() : null;
        Assert.Equal(50, Ids(first).Count);
        Assert.False(string.IsNullOrEmpty(cursor));

        using var secondResponse = await host.SendAsync(host.Request(HttpMethod.Get, Base + "?limit=50&cursor=" + Uri.EscapeDataString(cursor!)));
        var second = await ReadJsonAsync(secondResponse);
        Assert.Equal(10, Ids(second).Count);
        Assert.True(IsNullOrAbsent(second, "next_cursor"));

        var seen = Ids(first).Concat(Ids(second)).ToList();
        Assert.Equal(60, seen.Count);
        Assert.Equal(60, seen.Distinct().Count());
        Assert.Equal(all.Order(), seen.Order());

        // Two records with the very same updated_at at the page edge: a page of 1 must walk both, once each.
        var walked = new List<string>();
        string? next = null;
        var guard = 0;
        do
        {
            var route = Base + "?limit=1&area=projects&kind=decision" + (next is null ? "" : "&cursor=" + Uri.EscapeDataString(next));
            using var step = await host.SendAsync(host.Request(HttpMethod.Get, route));
            var page = await ReadJsonAsync(step);
            walked.AddRange(Ids(page));
            next = page.TryGetProperty("next_cursor", out var nextCursor) ? nextCursor.GetString() : null;
        }
        while (next is not null && ++guard < 100);

        Assert.Equal(60, walked.Count);
        Assert.Equal(60, walked.Distinct().Count());

        // Filters: area and kind narrow, state=dormant shows only dormant rows.
        var owner = Seed(host, "preferenza", "2026-08-01T00:00:00.0000000+00:00", MemoryKinds.Preference);
        var dormant = Seed(host, "dormiente", "2026-08-02T00:00:00.0000000+00:00");
        SetState(host, dormant, "dormant");
        using var byArea = await host.SendAsync(host.Request(HttpMethod.Get, Base + "?area=owner"));
        using var byKind = await host.SendAsync(host.Request(HttpMethod.Get, Base + "?kind=preference"));
        using var byState = await host.SendAsync(host.Request(HttpMethod.Get, Base + "?state=dormant"));
        Assert.Equal([owner], Ids(await ReadJsonAsync(byArea)));
        Assert.Equal([owner], Ids(await ReadJsonAsync(byKind)));
        Assert.Equal([dormant], Ids(await ReadJsonAsync(byState)));
        using var defaultList = await host.SendAsync(host.Request(HttpMethod.Get, Base + "?limit=200"));
        Assert.DoesNotContain(dormant, Ids(await ReadJsonAsync(defaultList)));
    }

    [Fact]
    public async Task GetMemories_StateArchived_422()
    {
        await using var host = await StartAsync();
        var id = Seed(host, Sentinel, "2026-05-01T10:00:00.0000000+00:00");
        SetState(host, id, "archived");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base + "?state=archived"));
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("use /memories/archive", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentinel, text, StringComparison.Ordinal);
        using var defaultList = await host.SendAsync(host.Request(HttpMethod.Get, Base));
        Assert.Empty(Ids(await ReadJsonAsync(defaultList)));
    }

    [Theory]
    [InlineData("cursor=%25%25%25")]
    [InlineData("cursor=eHx0b28tbG9uZw")]
    [InlineData("limit=0")]
    [InlineData("limit=201")]
    [InlineData("limit=abc")]
    [InlineData("limit=1&limit=2")]
    [InlineData("area=nope")]
    [InlineData("kind=session_summary")]
    [InlineData("limit=%00")]
    public async Task GetMemories_MalformedCursorOrLimit_422_Never500(string query)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base + "?" + query));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("validation_error", (await ReadJsonAsync(response)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task GetMemories_OversizedCursor_422_Never500()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base + "?cursor=" + new string('A', 5000)));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task GetMemories_KindIsForm_SessionSummaryShownAsSummary()
    {
        await using var host = await StartAsync();
        var summary = Seed(host, "Riassunto", "2026-05-02T10:00:00.0000000+00:00", MemoryKinds.SessionSummary, "chat:conv-1");
        var untrusted = Seed(host, "Dal web", "2026-05-01T10:00:00.0000000+00:00", MemoryKinds.Decision, "web+untrusted");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base));
        var items = (await ReadJsonAsync(response)).GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("id").GetString()!);
        using var summaries = await host.SendAsync(host.Request(HttpMethod.Get, Base + "?kind=summary"));

        Assert.Equal("summary", items[summary].GetProperty("kind").GetString());
        Assert.Equal("from-assistant", items[summary].GetProperty("author").GetString());
        Assert.Equal("projects", items[summary].GetProperty("area").GetString());
        Assert.Equal("active", items[summary].GetProperty("state").GetString());
        Assert.Equal("external", items[untrusted].GetProperty("author").GetString());
        Assert.Equal("decision", items[untrusted].GetProperty("kind").GetString());
        Assert.Equal([summary], Ids(await ReadJsonAsync(summaries)));
    }

    [Fact]
    public async Task GetMemoriesStatus_CountsByState_NoNetwork()
    {
        await using var host = await StartAsync();
        Seed(host, "uno", "2026-05-01T10:00:00.0000000+00:00");
        Seed(host, "due", "2026-05-02T10:00:00.0000000+00:00");
        SetState(host, Seed(host, "tre", "2026-05-03T10:00:00.0000000+00:00"), "dormant");
        SetState(host, Seed(host, "quattro", "2026-05-04T10:00:00.0000000+00:00"), "archived");
        var invalidated = Seed(host, "non piu vero", "2026-05-05T10:00:00.0000000+00:00");
        host.Store.Invalidate(invalidated, "2026-05-06T10:00:00.0000000+00:00", "corr-status");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/status"));
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, body.GetProperty("active").GetInt32());
        Assert.Equal(1, body.GetProperty("dormant").GetInt32());
        Assert.Equal(1, body.GetProperty("archived").GetInt32());
        Assert.Equal("not_checked", body.GetProperty("shared_memory").GetString());
        Assert.Equal("not_checked", body.GetProperty("integrity").GetString());
        Assert.True(IsNullOrAbsent(body, "last_sleep"));
        Assert.Equal("ollama:" + MemorySettings.DefaultEmbeddingModel, body.GetProperty("semantic_search").GetString());
        Assert.Empty(host.Model.Calls);
    }

    [Fact]
    public async Task GetMemoriesStatus_EmptyStore_AllZero()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/status"));
        var body = await ReadJsonAsync(response);

        Assert.Equal(0, body.GetProperty("active").GetInt32());
        Assert.Equal(0, body.GetProperty("dormant").GetInt32());
        Assert.Equal(0, body.GetProperty("archived").GetInt32());
    }

    [Fact]
    public async Task GetMemoryRecord_Dormant200_Archived404()
    {
        await using var host = await StartAsync();
        var dormant = Seed(host, "dormiente", "2026-05-01T10:00:00.0000000+00:00");
        var archived = Seed(host, Sentinel, "2026-05-02T10:00:00.0000000+00:00");
        SetState(host, dormant, "dormant");
        // Give the archived item real history (its old text is the Sentinel) so the versions guard is exercised, not vacuous.
        using var edit = await host.SendAsync(host.Request(HttpMethod.Patch, WorkingBase + "/" + archived, new { text = "testo successivo" }));
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        SetState(host, archived, "archived");

        using var dormantCard = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/" + dormant));
        using var archivedCard = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/" + archived));
        using var archivedVersions = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/" + archived + "/versions"));
        using var dormantVersions = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/" + dormant + "/versions"));
        using var unknownCard = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/mem-0000000000ff"));
        using var unknownVersions = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/mem-0000000000ff/versions"));

        Assert.Equal(HttpStatusCode.OK, dormantCard.StatusCode);
        var card = await ReadJsonAsync(dormantCard);
        Assert.Equal("dormant", card.GetProperty("state").GetString());
        Assert.Equal(dormant, card.GetProperty("id").GetString());
        Assert.Equal("dormiente", card.GetProperty("text").GetString());
        Assert.Equal(HttpStatusCode.NotFound, archivedCard.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, archivedVersions.StatusCode);
        Assert.DoesNotContain(Sentinel, await archivedCard.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var archivedVersionsBody = await archivedVersions.Content.ReadAsStringAsync();
        Assert.DoesNotContain(Sentinel, archivedVersionsBody, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, dormantVersions.StatusCode);
        // An archived id is indistinguishable from an unknown one: same status and same body, no existence oracle.
        Assert.Equal(HttpStatusCode.NotFound, unknownCard.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownVersions.StatusCode);
        Assert.Equal(await unknownCard.Content.ReadAsStringAsync(), await archivedCard.Content.ReadAsStringAsync());
        Assert.Equal(await unknownVersions.Content.ReadAsStringAsync(), archivedVersionsBody);
    }

    [Fact]
    public async Task GetMemoryRecord_Invalidated200_WithInvalidatedAt()
    {
        await using var host = await StartAsync();
        var id = Seed(host, "non piu vero", "2026-05-01T10:00:00.0000000+00:00");

        using var invalidate = await host.SendAsync(host.Request(HttpMethod.Post, WorkingBase + "/" + id + "/invalidate"));
        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/" + id));
        var card = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, invalidate.StatusCode);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.String, card.GetProperty("invalidated_at").ValueKind);
    }

    [Fact]
    public async Task GetMemoryVersions_AfterCorrection_ListsPreviousValue()
    {
        await using var host = await StartAsync();
        var id = Seed(host, "valore vecchio", "2026-05-01T10:00:00.0000000+00:00");

        using var patch = await host.SendAsync(host.Request(HttpMethod.Patch, WorkingBase + "/" + id, new { text = "valore nuovo" }));
        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/" + id + "/versions"));
        var entries = (await ReadJsonAsync(response)).GetProperty("entries").EnumerateArray().ToList();

        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("valore vecchio", Assert.Single(entries).GetProperty("text").GetString());
    }

    [Fact]
    public async Task GetMemoriesStatus_NotShadowedByIdRoute()
    {
        await using var host = await StartAsync();
        Seed(host, "uno", "2026-05-01T10:00:00.0000000+00:00");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/status"));
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, body.GetProperty("active").GetInt32());
        Assert.False(body.TryGetProperty("error", out _));
    }

    [Theory]
    [InlineData("mem-ffffffffffff")]
    [InlineData("..%2f")]
    [InlineData("mem-")]
    [InlineData("MEM-0123456789AB")]
    [InlineData("LONG")]
    public async Task GetMemoryRecord_UnknownOrMalformedId_404(string id)
    {
        await using var host = await StartAsync();
        Seed(host, Sentinel, "2026-05-01T10:00:00.0000000+00:00");
        var segment = id == "LONG" ? new string('a', 300) : id;

        using var unknown = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/mem-eeeeeeeeeeee"));
        using var card = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/" + segment));
        using var versions = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/" + segment + "/versions"));

        Assert.Equal(HttpStatusCode.NotFound, card.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, versions.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(), await card.Content.ReadAsStringAsync());
        Assert.Equal(await unknown.Content.ReadAsStringAsync(), await versions.Content.ReadAsStringAsync());
    }

    // ------------------------------------------------------------------ MEMLOCAL1C1: /memories/search (text mode, FTS5)

    private static string SearchRoute(string q, string? extra = null) => Base + "/search?q=" + Uri.EscapeDataString(q) + extra;

    private static List<JsonElement> Hits(JsonElement body) => [.. body.GetProperty("items").EnumerateArray()];

    [Fact]
    public async Task TextSearch_PercheFindsPerche_ZeroModelCalls()
    {
        var spy = new CountingEmbedder();
        await using var host = await StartAsync(spy);
        var id = Seed(host, "Scelgo questa strada perch\u00e9 \u00e8 la pi\u00f9 sicura", "2026-05-01T10:00:00.0000000+00:00");
        Seed(host, "Un altro appunto senza relazione", "2026-05-02T10:00:00.0000000+00:00");

        using var plain = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("perche")));
        using var accented = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("PERCH\u00c9")));
        using var prefix = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("sicur")));
        var body = await ReadJsonAsync(plain);

        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        var hit = Assert.Single(Hits(body));
        Assert.Equal(id, hit.GetProperty("record").GetProperty("id").GetString());
        Assert.Equal(JsonValueKind.Number, hit.GetProperty("rank").ValueKind);
        Assert.Equal("text", body.GetProperty("mode").GetString());
        Assert.True(IsNullOrAbsent(body, "embedder"));
        Assert.False(body.GetProperty("fell_back").GetBoolean());
        Assert.Equal(id, Assert.Single(Hits(await ReadJsonAsync(accented))).GetProperty("record").GetProperty("id").GetString());
        Assert.Equal(id, Assert.Single(Hits(await ReadJsonAsync(prefix))).GetProperty("record").GetProperty("id").GetString());
        Assert.Equal(0, spy.Calls);
        Assert.Equal(0, host.Embeddings.Calls);
        Assert.Empty(host.Model.Calls);
    }

    [Fact]
    public async Task TextSearch_NoModeNoLimit_DefaultsToTextAndTwentyHits()
    {
        await using var host = await StartAsync();
        for (var i = 0; i < 25; i++)
        {
            Seed(host, "gatto numero " + i, "2026-05-01T10:00:00.0000000+00:00");
        }

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("gatto")));
        using var limited = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("gatto", "&mode=text&limit=3")));
        using var maximum = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("gatto", "&limit=100")));

        Assert.Equal(20, Hits(await ReadJsonAsync(response)).Count);
        Assert.Equal(3, Hits(await ReadJsonAsync(limited)).Count);
        Assert.Equal(25, Hits(await ReadJsonAsync(maximum)).Count);

        // An empty optional value counts as absent, like the list route: the defaults apply, the request does not fail.
        using var empty = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("gatto", "&mode=&limit=")));
        var emptyBody = await ReadJsonAsync(empty);
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        Assert.Equal(20, Hits(emptyBody).Count);
        Assert.Equal("text", emptyBody.GetProperty("mode").GetString());
    }

    [Fact]
    public async Task TextSearch_BestMatchFirst_RankAscending()
    {
        await using var host = await StartAsync();
        var weak = Seed(host, "cane " + string.Join(' ', Enumerable.Repeat("parola", 40)), "2026-05-01T10:00:00.0000000+00:00");
        var strong = Seed(host, "cane", "2026-05-02T10:00:00.0000000+00:00");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("cane")));
        var hits = Hits(await ReadJsonAsync(response));

        Assert.Equal(new[] { strong, weak }, hits.Select(h => h.GetProperty("record").GetProperty("id").GetString()!).ToArray());
        Assert.True(hits[0].GetProperty("rank").GetDouble() <= hits[1].GetProperty("rank").GetDouble());
    }

    [Theory]
    [InlineData("\"")]
    [InlineData("*")]
    [InlineData("NEAR(a b)")]
    [InlineData("-x")]
    [InlineData("a OR b")]
    [InlineData("col:x")]
    [InlineData("%00")]
    [InlineData("\"unterminated AND")]
    [InlineData("text:perche")]
    [InlineData("{reason} ^ ~")]
    [InlineData("LONG")]
    public async Task TextSearch_HostileQuery_NeverServerError(string q)
    {
        await using var host = await StartAsync();
        Seed(host, "una voce con perche e una decisione", "2026-05-01T10:00:00.0000000+00:00");
        var before = host.Store.List();
        var raw = q == "%00" ? "\0" : q == "LONG" ? new string('a', 1000) : q;

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute(raw)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Array, (await ReadJsonAsync(response)).GetProperty("items").ValueKind);
        Assert.Equal(before, host.Store.List());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("TOOLONG")]
    [InlineData("MISSING")]
    [InlineData("DUPLICATE")]
    public async Task TextSearch_EmptyMissingOrOversizedQuery_422(string q)
    {
        await using var host = await StartAsync();
        Seed(host, "una voce", "2026-05-01T10:00:00.0000000+00:00");

        var route = q switch
        {
            "TOOLONG" => SearchRoute(new string('a', 1001)),
            "MISSING" => Base + "/search",
            "DUPLICATE" => Base + "/search?q=aa&q=bb",
            _ => SearchRoute(q),
        };
        using var response = await host.SendAsync(host.Request(HttpMethod.Get, route));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("validation_error", (await ReadJsonAsync(response)).GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("&limit=0")]
    [InlineData("&limit=101")]
    [InlineData("&limit=-1")]
    [InlineData("&limit=abc")]
    [InlineData("&limit=1&limit=2")]
    [InlineData("&limit=99999999999999999999")]
    public async Task TextSearch_BadLimit_422_Never500(string extra)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("aa", extra)));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Theory]
    [InlineData("semantic")]
    [InlineData("TEXT")]
    [InlineData("text&mode=text")]
    public async Task TextSearch_ModeOtherThanText_422(string mode)
    {
        await using var host = await StartAsync();
        Seed(host, "gatto", "2026-05-01T10:00:00.0000000+00:00");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("gatto", "&mode=" + mode)));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task TextSearch_AfterCorrection_FindsOnlyNewText()
    {
        await using var host = await StartAsync();
        var id = Seed(host, "preferisco la lavanda", "2026-05-01T10:00:00.0000000+00:00");

        using var patch = await host.SendAsync(host.Request(HttpMethod.Patch, WorkingBase + "/" + id, new { text = "preferisco il rosmarino" }));
        using var oldWord = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("lavanda")));
        using var newWord = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("rosmarino")));

        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        Assert.Empty(Hits(await ReadJsonAsync(oldWord)));
        var hit = Assert.Single(Hits(await ReadJsonAsync(newWord)));
        Assert.Equal(id, hit.GetProperty("record").GetProperty("id").GetString());
        Assert.Equal("preferisco il rosmarino", hit.GetProperty("record").GetProperty("text").GetString());
    }

    [Fact]
    public async Task TextSearch_IncludesDormant_ExcludesArchived()
    {
        await using var host = await StartAsync();
        var active = Seed(host, "cantina attiva", "2026-05-01T10:00:00.0000000+00:00");
        var dormant = Seed(host, "cantina dormiente", "2026-05-02T10:00:00.0000000+00:00");
        var archived = Seed(host, "cantina archiviata", "2026-05-03T10:00:00.0000000+00:00");
        var invalidated = Seed(host, "cantina invalidata", "2026-05-04T10:00:00.0000000+00:00");
        SetState(host, dormant, "dormant");
        SetState(host, archived, "archived");
        using var invalidate = await host.SendAsync(host.Request(HttpMethod.Post, WorkingBase + "/" + invalidated + "/invalidate"));

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("cantina")));
        var hits = Hits(await ReadJsonAsync(response));

        Assert.Equal(HttpStatusCode.OK, invalidate.StatusCode);
        Assert.Equal(new[] { active, dormant }, hits.Select(h => h.GetProperty("record").GetProperty("id").GetString()!).Order().ToArray());
        Assert.DoesNotContain(hits, h => h.GetProperty("record").GetProperty("id").GetString() == archived);
        Assert.Contains(hits, h => h.GetProperty("record").GetProperty("state").GetString() == "dormant");
    }

    [Fact]
    public async Task TextSearch_StaleFtsRowWithoutItem_OrArchivedItemWithMatchingText_NeverReturned()
    {
        await using var host = await StartAsync();
        var live = Seed(host, "bottiglia nel frigo", "2026-05-01T10:00:00.0000000+00:00");
        var archived = Seed(host, "bottiglia archiviata", "2026-05-02T10:00:00.0000000+00:00");
        SetState(host, archived, "archived");
        // A hard delete elsewhere (or a restored backup) can leave an index row whose item is gone: the search joins on the item.
        using (var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = host.DatabasePath }.ToString()))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "INSERT INTO memory_fts(id, text, reason) VALUES ('mem-deadbeef0000', 'bottiglia fantasma', '')";
            Assert.Equal(1, command.ExecuteNonQuery());
        }

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("bottiglia")));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(live, Assert.Single(Hits(JsonDocument.Parse(body).RootElement)).GetProperty("record").GetProperty("id").GetString());
        Assert.DoesNotContain("fantasma", body, StringComparison.Ordinal);
        Assert.DoesNotContain("archiviata", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MemoriesRoutes_SentinelTextAndQuery_NeverInAuditOrDenyBody()
    {
        const string TextSentinel = "SENTINELTEXTc41d9e07";
        const string QuerySentinel = "QUERYSENTINELb27f6a13";
        await using var host = await StartAsync();
        Seed(host, TextSentinel + " " + QuerySentinel, "2026-05-01T10:00:00.0000000+00:00");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(QuerySentinel))).ToLowerInvariant();

        using var ok = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute(QuerySentinel)));
        using var denied = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute(QuerySentinel), origin: "untrusted_content"));
        using var deniedInvalid = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute(QuerySentinel, "&mode=semantic&limit=0"), origin: "self_initiative"));
        using var invalid = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute(QuerySentinel, "&mode=semantic")));
        using var hybrid = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute(QuerySentinel, "&mode=hybrid")));
        using var hybridDenied = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute(QuerySentinel, "&mode=hybrid"), origin: "untrusted_content"));
        using var galaxy = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/galaxy"));
        using var galaxyDenied = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/galaxy", origin: "untrusted_content"));

        var sentinelId = host.Store.List().Single().Id;
        using var archiveNoConfirm = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/" + sentinelId + "/archive"));
        using var archiveDenied = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/" + sentinelId + "/archive", origin: "untrusted_content"));
        using var archiveOk = await host.SendAsync(ConfirmedArchive(host, sentinelId));
        using var archiveList = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/archive"));
        using var archiveListDenied = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/archive?cursor=" + QuerySentinel, origin: "untrusted_content"));
        using var archiveListInvalid = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/archive?cursor=" + QuerySentinel));
        using var restoreDenied = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/" + sentinelId + "/restore", origin: "self_initiative"));
        using var restoreOk = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/" + sentinelId + "/restore"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, archiveNoConfirm.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, archiveDenied.StatusCode);
        Assert.Equal(HttpStatusCode.OK, archiveOk.StatusCode);
        Assert.Contains(TextSentinel, await archiveList.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, archiveListDenied.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, archiveListInvalid.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, restoreDenied.StatusCode);
        Assert.Equal(HttpStatusCode.OK, restoreOk.StatusCode);
        foreach (var body in new[] { await archiveNoConfirm.Content.ReadAsStringAsync(), await archiveDenied.Content.ReadAsStringAsync(), await archiveOk.Content.ReadAsStringAsync(), await archiveListDenied.Content.ReadAsStringAsync(), await archiveListInvalid.Content.ReadAsStringAsync(), await restoreDenied.Content.ReadAsStringAsync() })
        {
            Assert.DoesNotContain(QuerySentinel, body, StringComparison.Ordinal);
            Assert.DoesNotContain(TextSentinel, body, StringComparison.Ordinal);
        }

        Assert.Equal(2, host.Audit.Count(r => r.Action == "memory.archived" && r.Outcome == "deny"));
        Assert.Single(host.Audit, r => r.Action == "memory.archived" && r.Outcome == "ok");
        Assert.Single(host.Audit, r => r.Action == "memory.restored" && r.Outcome == "ok");
        Assert.Single(host.Audit, r => r.Action == "memory.archive_read" && r.Outcome == "deny");
        Assert.Equal(HttpStatusCode.OK, hybrid.StatusCode);
        Assert.Equal(HttpStatusCode.OK, galaxy.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, hybridDenied.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, galaxyDenied.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains(TextSentinel, await ok.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deniedInvalid.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        foreach (var body in new[] { await denied.Content.ReadAsStringAsync(), await deniedInvalid.Content.ReadAsStringAsync(), await invalid.Content.ReadAsStringAsync(), await hybridDenied.Content.ReadAsStringAsync(), await galaxyDenied.Content.ReadAsStringAsync() })
        {
            Assert.DoesNotContain(QuerySentinel, body, StringComparison.Ordinal);
            Assert.DoesNotContain(TextSentinel, body, StringComparison.Ordinal);
        }

        var audit = TestDirectories.ReadSharedText(host.AuditPath);
        Assert.DoesNotContain(TextSentinel, audit, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(QuerySentinel, audit, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(hash, audit, StringComparison.OrdinalIgnoreCase);
        var searched = host.Audit.Where(r => r.Action == "memory.records_searched").ToList();
        var entry = Assert.Single(searched, r => r.Outcome == "ok");
        Assert.Contains("mode=text", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("q_len=" + QuerySentinel.Length, entry.Detail, StringComparison.Ordinal);
        Assert.Contains("terms=1", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("results=1", entry.Detail, StringComparison.Ordinal);
        Assert.Equal(3, searched.Count(r => r.Outcome == "deny"));
        // Hybrid is audited once, by the semantic search it calls (lengths and counts only); the outer method adds no entry of its own.
        var semantic = Assert.Single(host.Audit, r => r.Action == "memory.searched");
        Assert.Contains("query_length=" + QuerySentinel.Length, semantic.Detail, StringComparison.Ordinal);
        Assert.Equal("deny", Assert.Single(host.Audit, r => r.Action == "memory.galaxy_read").Outcome);
    }

    // ------------------------------------------------------------------ MEMLOCAL1C2: hybrid search and /memories/galaxy

    [Fact]
    public async Task HybridSearch_DeclaresEmbedderAndFellBack()
    {
        var embedder = new NamedEmbedder("embed-finto", fellBack: false);
        await using var host = await StartAsync(embedder);
        var id = Seed(host, "il gatto dorme sul divano", "2026-05-01T10:00:00.0000000+00:00");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("gatto", "&mode=hybrid")));
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("hybrid", body.GetProperty("mode").GetString());
        Assert.Equal("embed-finto", body.GetProperty("embedder").GetString());
        Assert.False(body.GetProperty("fell_back").GetBoolean());
        Assert.Equal(id, Assert.Single(Hits(body)).GetProperty("record").GetProperty("id").GetString());
        Assert.True(embedder.Calls > 0);

        // The embedder contract never throws: a model that is down answers with the deterministic embedder flagged as a fallback.
        embedder.Name = HashingMemoryEmbedder.Name;
        embedder.FellBack = true;
        using var fallback = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("gatto", "&mode=hybrid")));
        var fallbackBody = await ReadJsonAsync(fallback);

        Assert.Equal(HttpStatusCode.OK, fallback.StatusCode);
        Assert.Equal(HashingMemoryEmbedder.Name, fallbackBody.GetProperty("embedder").GetString());
        Assert.True(fallbackBody.GetProperty("fell_back").GetBoolean());
        Assert.Equal(id, Assert.Single(Hits(fallbackBody)).GetProperty("record").GetProperty("id").GetString());
    }

    [Fact]
    public async Task HybridSearch_ExcludesArchived()
    {
        await using var host = await StartAsync();
        var active = Seed(host, "cantina attiva", "2026-05-01T10:00:00.0000000+00:00");
        var dormant = Seed(host, "cantina dormiente", "2026-05-02T10:00:00.0000000+00:00");
        var archived = Seed(host, "cantina archiviata", "2026-05-03T10:00:00.0000000+00:00");
        SetState(host, dormant, "dormant");
        SetState(host, archived, "archived");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("cantina", "&mode=hybrid")));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(active, Assert.Single(Hits(JsonDocument.Parse(body).RootElement)).GetProperty("record").GetProperty("id").GetString());
        Assert.DoesNotContain("dormiente", body, StringComparison.Ordinal);
        Assert.DoesNotContain("archiviata", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("&mode=hybrid&limit=0")]
    [InlineData("&mode=hybrid&limit=101")]
    [InlineData("&mode=hybrid&limit=21&limit=2")]
    public async Task HybridSearch_BadLimit_422_Never500(string extra)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("gatto", extra)));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Galaxy_ActiveOnly_PreviewCapped_NoModelCalls()
    {
        var spy = new CountingEmbedder();
        await using var host = await StartAsync(spy);
        var longId = Seed(host, new string('a', 300), "2026-05-05T10:00:00.0000000+00:00");
        var multiline = Seed(host, "riga uno\r\nriga\tdue\u202e\u200b", "2026-05-04T10:00:00.0000000+00:00");
        var dormant = Seed(host, "dormiente", "2026-05-03T10:00:00.0000000+00:00");
        var archived = Seed(host, "archiviata", "2026-05-02T10:00:00.0000000+00:00");
        var invalidated = Seed(host, "invalidata", "2026-05-01T10:00:00.0000000+00:00");
        SetState(host, dormant, "dormant");
        SetState(host, archived, "archived");
        using var invalidate = await host.SendAsync(host.Request(HttpMethod.Post, WorkingBase + "/" + invalidated + "/invalidate"));

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/galaxy"));
        var body = await ReadJsonAsync(response);
        var nodes = body.GetProperty("nodes").EnumerateArray().ToList();

        Assert.Equal(HttpStatusCode.OK, invalidate.StatusCode);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new[] { longId, multiline }, nodes.Select(n => n.GetProperty("id").GetString()!).ToArray());
        Assert.All(nodes, n => Assert.True(n.GetProperty("preview").GetString()!.Length <= 80));
        Assert.Equal(80, nodes[0].GetProperty("preview").GetString()!.Length);
        Assert.Equal("riga uno riga due", nodes[1].GetProperty("preview").GetString());
        Assert.Equal("projects", nodes[0].GetProperty("area").GetString());
        Assert.Equal("from-owner", nodes[0].GetProperty("author").GetString());
        Assert.False(body.GetProperty("truncated").GetBoolean());
        Assert.Equal(2, body.GetProperty("areas").EnumerateArray().First(a => a.GetProperty("id").GetString() == "projects").GetProperty("count").GetInt32());
        Assert.Equal(0, spy.Calls);
        Assert.Equal(0, host.Embeddings.Calls);
        Assert.Empty(host.Model.Calls);
    }

    [Fact]
    public async Task Galaxy_AllEightAreasListed_EvenWhenEmpty()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/galaxy"));
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var areas = body.GetProperty("areas").EnumerateArray().ToList();
        Assert.Equal(MemoryAreas.All, areas.Select(a => a.GetProperty("id").GetString()!).ToArray());
        Assert.All(areas, a => Assert.Equal(0, a.GetProperty("count").GetInt32()));
        Assert.Equal(8, areas.Count);
        Assert.Empty(body.GetProperty("nodes").EnumerateArray());
        Assert.False(body.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task Galaxy_Over2000_TruncatedFlag()
    {
        await using var host = await StartAsync();
        InsertMany(host, 2001);

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/galaxy"));
        var body = await ReadJsonAsync(response);
        var ids = body.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("id").GetString()!).ToList();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2000, ids.Count);
        Assert.True(body.GetProperty("truncated").GetBoolean());
        // Newest first: the oldest of the 2 001 rows is the one left out.
        Assert.DoesNotContain("mem-" + 0.ToString("x12", CultureInfo.InvariantCulture), ids);
        Assert.Contains("mem-" + 2000.ToString("x12", CultureInfo.InvariantCulture), ids);
        // The area counts cover the nodes shown, so the panel never counts a node it does not receive.
        Assert.Equal(2000, body.GetProperty("areas").EnumerateArray().Sum(a => a.GetProperty("count").GetInt32()));
    }

    [Fact]
    public async Task Galaxy_Exactly2000_NotTruncated()
    {
        await using var host = await StartAsync();
        InsertMany(host, 2000);

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/galaxy"));
        var body = await ReadJsonAsync(response);

        Assert.Equal(2000, body.GetProperty("nodes").GetArrayLength());
        Assert.False(body.GetProperty("truncated").GetBoolean());
    }

    private static void InsertMany(MemoryHost host, int count, string state = "active", int offset = 0)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = host.DatabasePath }.ToString());
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO memory_items (id, kind, text, source, created_at, updated_at, area, form, state) VALUES ($id, 'decision', $text, 'owner', $at, $at, 'projects', 'decision', $state)";
        command.Parameters.AddWithValue("$state", state);
        var id = command.Parameters.Add("$id", SqliteType.Text);
        var text = command.Parameters.Add("$text", SqliteType.Text);
        var at = command.Parameters.Add("$at", SqliteType.Text);
        var start = new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < count; i++)
        {
            id.Value = "mem-" + (i + offset).ToString("x12", CultureInfo.InvariantCulture);
            text.Value = "voce " + i.ToString(CultureInfo.InvariantCulture);
            at.Value = start.AddSeconds(i).ToString("O", CultureInfo.InvariantCulture);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    // ------------------------------------------------------------------ MEMARCH1D: archive, restore and the archive list

    [Fact]
    public async Task ArchiveRoute_RequiresMatchingConfirmHeader_422_NothingChanged()
    {
        await using var host = await StartAsync();
        var id = Seed(host, Sentinel, "2026-05-01T10:00:00.0000000+00:00");
        var other = Seed(host, "altra voce", "2026-05-02T10:00:00.0000000+00:00");
        var before = host.Store.List();
        var denyBefore = DenyCount(host);
        var attempts = 0;

        // Missing, empty, different case, the id of another memory, a prefix, a longer value, a comma list, and a duplicated header below.
        // Leading and trailing blanks are not tested: HTTP trims them before the header reaches the route.
        var values = new List<string?> { null, "", id.ToUpperInvariant(), other, id[..^1], id + "x", id + "," + id, "mem-ffffffffffff" };
        foreach (var value in values)
        {
            using var request = host.Request(HttpMethod.Post, Base + "/" + id + "/archive");
            if (value is not null)
            {
                request.Headers.TryAddWithoutValidation(ConfirmHeader, value);
            }

            using var response = await host.SendAsync(request);
            attempts++;
            Assert.True(response.StatusCode == HttpStatusCode.UnprocessableEntity, $"value '{value}' gave {(int)response.StatusCode}");
            var body = await response.Content.ReadAsStringAsync();
            Assert.Contains("validation_error", body, StringComparison.Ordinal);
            Assert.DoesNotContain(Sentinel, body, StringComparison.Ordinal);
        }

        using (var duplicated = host.Request(HttpMethod.Post, Base + "/" + id + "/archive"))
        {
            duplicated.Headers.TryAddWithoutValidation(ConfirmHeader, id);
            duplicated.Headers.TryAddWithoutValidation(ConfirmHeader, id);
            using var response = await host.SendAsync(duplicated);
            attempts++;
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        }

        Assert.Equal(before, host.Store.List());
        Assert.Equal(MemoryStates.Active, Assert.Single(host.Store.List(), i => i.Id == id).State);
        Assert.Empty(host.Store.ListSnapshots());
        Assert.Equal(denyBefore + attempts, DenyCount(host));
        Assert.Equal(attempts, host.Audit.Count(r => r.Action == "memory.archived" && r.Outcome == "deny"));
        Assert.DoesNotContain(Sentinel, TestDirectories.ReadSharedText(host.AuditPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ArchiveRoute_Ok_ReturnsIdStateSnapshot_SecondCall404_NoSecondSnapshot()
    {
        await using var host = await StartAsync();
        var id = Seed(host, "voce da dimenticare", "2026-05-01T10:00:00.0000000+00:00");

        using var first = await host.SendAsync(ConfirmedArchive(host, id));
        var body = await ReadJsonAsync(first);
        using var second = await host.SendAsync(ConfirmedArchive(host, id));
        using var unknown = await host.SendAsync(ConfirmedArchive(host, "mem-ffffffffffff"));
        using var malformed = await host.SendAsync(ConfirmedArchive(host, "mem-"));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(id, body.GetProperty("id").GetString());
        Assert.Equal("archived", body.GetProperty("state").GetString());
        Assert.StartsWith("snap-", body.GetProperty("snapshot_id").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
        Assert.Single(host.Store.ListSnapshots());
        Assert.Equal(MemoryStates.Archived, host.Store.GetIncludingArchived(id)!.State);
    }

    [Fact]
    public async Task ArchiveRoute_BodyIsIgnored_OversizedBody413_NonOwnerOversized403()
    {
        await using var host = await StartAsync();
        var a = Seed(host, "uno", "2026-05-01T10:00:00.0000000+00:00");
        var b = Seed(host, "due", "2026-05-02T10:00:00.0000000+00:00");
        var c = Seed(host, "tre", "2026-05-03T10:00:00.0000000+00:00");

        using var junk = ConfirmedArchive(host, a);
        junk.Content = new StringContent("{not json\0\u0001", Encoding.UTF8, "text/plain");
        junk.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-7" };
        using var junkResponse = await host.SendAsync(junk);

        using var oversized = ConfirmedArchive(host, b);
        oversized.Content = new StringContent(new string('x', OwnerJsonBodyCap + 1), Encoding.UTF8, "application/json");
        using var oversizedResponse = await host.SendAsync(oversized);

        using var nonOwner = host.Request(HttpMethod.Post, Base + "/" + c + "/archive", origin: "untrusted_content");
        nonOwner.Content = new StringContent(new string('x', OwnerJsonBodyCap + 1), Encoding.UTF8, "application/json");
        using var nonOwnerResponse = await host.SendAsync(nonOwner);

        Assert.Equal(HttpStatusCode.OK, junkResponse.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversizedResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, nonOwnerResponse.StatusCode);
        Assert.Equal(MemoryStates.Archived, host.Store.GetIncludingArchived(a)!.State);
        Assert.Equal(MemoryStates.Active, host.Store.GetIncludingArchived(b)!.State);
        Assert.Equal(MemoryStates.Active, host.Store.GetIncludingArchived(c)!.State);
    }

    [Fact]
    public async Task ArchiveRoute_ThenHiddenEverywhere_ThenRestoreBringsBack()
    {
        var embedder = new NamedEmbedder("embed-finto", fellBack: false);
        await using var host = await StartAsync(embedder);
        var id = Seed(host, "il tartufo cresce sotto la quercia", "2026-05-01T10:00:00.0000000+00:00");
        var other = Seed(host, "il tartufo bianco costa molto", "2026-05-02T10:00:00.0000000+00:00");

        using var archive = await host.SendAsync(ConfirmedArchive(host, id));
        var hidden = await SeenEverywhereAsync(host, id);
        using var archived = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/archive"));
        using var restore = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/" + id + "/restore"));
        var restoreBody = await ReadJsonAsync(restore);
        var back = await SeenEverywhereAsync(host, id);
        using var archivedAfter = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/archive"));

        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        Assert.Equal(new SeenIn(false, false, false, false, false, false), hidden);
        Assert.Equal([id], Ids(await ReadJsonAsync(archived)));
        Assert.Equal("archived", (await ReadJsonAsync(archived)).GetProperty("items")[0].GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        Assert.Equal(id, restoreBody.GetProperty("id").GetString());
        Assert.Equal("active", restoreBody.GetProperty("state").GetString());
        Assert.Equal(new SeenIn(true, true, true, true, true, true), back);
        Assert.Empty(Ids(await ReadJsonAsync(archivedAfter)));
        // The other memory was visible all along.
        using var list = await host.SendAsync(host.Request(HttpMethod.Get, Base));
        Assert.Contains(other, Ids(await ReadJsonAsync(list)));
    }

    private sealed record SeenIn(bool List, bool Card, bool Versions, bool TextSearch, bool HybridSearch, bool Galaxy);

    private async Task<SeenIn> SeenEverywhereAsync(MemoryHost host, string id)
    {
        using var list = await host.SendAsync(host.Request(HttpMethod.Get, Base));
        using var card = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/" + id));
        using var versions = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/" + id + "/versions"));
        using var text = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("tartufo")));
        using var hybrid = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("tartufo", "&mode=hybrid")));
        using var galaxy = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/galaxy"));
        Assert.True(list.IsSuccessStatusCode && text.IsSuccessStatusCode && hybrid.IsSuccessStatusCode && galaxy.IsSuccessStatusCode);
        Assert.True(card.StatusCode is HttpStatusCode.OK or HttpStatusCode.NotFound);
        Assert.True(versions.StatusCode is HttpStatusCode.OK or HttpStatusCode.NotFound);
        return new SeenIn(
            Ids(await ReadJsonAsync(list)).Contains(id),
            card.StatusCode == HttpStatusCode.OK,
            versions.StatusCode == HttpStatusCode.OK,
            Hits(await ReadJsonAsync(text)).Any(h => h.GetProperty("record").GetProperty("id").GetString() == id),
            Hits(await ReadJsonAsync(hybrid)).Any(h => h.GetProperty("record").GetProperty("id").GetString() == id),
            (await ReadJsonAsync(galaxy)).GetProperty("nodes").EnumerateArray().Any(n => n.GetProperty("id").GetString() == id));
    }

    [Fact]
    public async Task RestoreRoute_NotArchivedUnknownOrMalformed_404_ReplayAndRaceHaveOneWinner()
    {
        await using var host = await StartAsync();
        var id = Seed(host, "voce attiva", "2026-05-01T10:00:00.0000000+00:00");

        using var notArchived = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/" + id + "/restore"));
        using var unknown = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/mem-ffffffffffff/restore"));
        using var malformed = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/mem-/restore"));
        Assert.Equal(HttpStatusCode.NotFound, notArchived.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);

        // Eight concurrent archives of the same id: exactly one wins; then eight concurrent restores: exactly one wins.
        var archives = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var response = await host.SendAsync(ConfirmedArchive(host, id));
            return response.StatusCode;
        }));
        var restores = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var response = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/" + id + "/restore"));
            return response.StatusCode;
        }));

        Assert.Equal(1, archives.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(7, archives.Count(s => s == HttpStatusCode.NotFound));
        Assert.Equal(1, restores.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(7, restores.Count(s => s == HttpStatusCode.NotFound));
        Assert.Single(host.Store.ListSnapshots());
        Assert.Equal(MemoryStates.Active, host.Store.GetIncludingArchived(id)!.State);
    }

    [Fact]
    public async Task RestoreRoute_BringsBackThePriorState_DormantStaysDormant()
    {
        await using var host = await StartAsync();
        var id = Seed(host, "voce dormiente", "2026-05-01T10:00:00.0000000+00:00");
        SetState(host, id, "dormant");

        using var archive = await host.SendAsync(ConfirmedArchive(host, id));
        using var restore = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/" + id + "/restore"));

        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        Assert.Equal("dormant", (await ReadJsonAsync(restore)).GetProperty("state").GetString());
    }

    [Fact]
    public async Task GetMemoriesArchive_PagesWithCursor_ArchivedOnly()
    {
        await using var host = await StartAsync();
        var active = new[] { Seed(host, "attiva uno", "2026-06-01T10:00:00.0000000+00:00"), Seed(host, "attiva due", "2026-06-02T10:00:00.0000000+00:00"), Seed(host, "attiva tre", "2026-06-03T10:00:00.0000000+00:00") };
        InsertMany(host, 55, "archived", offset: 1000);

        using var first = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/archive"));
        var firstBody = await ReadJsonAsync(first);
        var cursor = firstBody.GetProperty("next_cursor").GetString();
        using var second = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/archive?cursor=" + Uri.EscapeDataString(cursor!)));
        var secondBody = await ReadJsonAsync(second);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(50, Ids(firstBody).Count);
        Assert.Equal(5, Ids(secondBody).Count);
        Assert.True(IsNullOrAbsent(secondBody, "next_cursor"));
        var all = Ids(firstBody).Concat(Ids(secondBody)).ToList();
        Assert.Equal(55, all.Distinct().Count());
        Assert.Empty(all.Intersect(active));
        Assert.All(firstBody.GetProperty("items").EnumerateArray().Concat(secondBody.GetProperty("items").EnumerateArray()), i => Assert.Equal("archived", i.GetProperty("state").GetString()));
    }

    [Fact]
    public async Task GetMemoriesArchive_ShowsArchivedInvalidated_AndTheRestoredOneLeavesTheList()
    {
        await using var host = await StartAsync();
        var invalidated = Seed(host, "non piu vera", "2026-05-01T10:00:00.0000000+00:00", MemoryKinds.Preference);
        using var invalidate = await host.SendAsync(host.Request(HttpMethod.Post, WorkingBase + "/" + invalidated + "/invalidate"));
        using var archive = await host.SendAsync(ConfirmedArchive(host, invalidated));

        using var list = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/archive"));
        var item = Assert.Single((await ReadJsonAsync(list)).GetProperty("items").EnumerateArray());

        Assert.Equal(HttpStatusCode.OK, invalidate.StatusCode);
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        Assert.Equal(invalidated, item.GetProperty("id").GetString());
        Assert.False(string.IsNullOrEmpty(item.GetProperty("invalidated_at").GetString()));

        // Restore brings it out of the archive but it stays "no longer true": invalidated_at set, in no list, search, prompt or archive page.
        // The prompt block carries preferences: both memories are preferences, so a leaked invalidated one would show there.
        var control = Seed(host, "voce ancora valida", "2026-05-02T10:00:00.0000000+00:00", MemoryKinds.Preference);
        using var restore = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/" + invalidated + "/restore"));
        var restoredBody = await ReadJsonAsync(restore);
        using var afterList = await host.SendAsync(host.Request(HttpMethod.Get, Base));
        using var afterSearch = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("vera")));
        using var afterArchive = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/archive"));
        var prompt = host.Get<MemoryService>().BuildPromptBlock();

        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        Assert.False(string.IsNullOrEmpty(host.Store.GetIncludingArchived(invalidated)!.InvalidatedAt), "restore must not clear invalidated_at");
        Assert.False(string.IsNullOrEmpty(restoredBody.GetProperty("invalidated_at").GetString()), "the restore answer must still show invalidated_at");
        var listedIds = Ids(await ReadJsonAsync(afterList));
        Assert.DoesNotContain(invalidated, listedIds);
        Assert.Contains(control, listedIds);
        Assert.DoesNotContain(invalidated, Ids(await ReadJsonAsync(afterSearch)));
        Assert.DoesNotContain(invalidated, Ids(await ReadJsonAsync(afterArchive)));
        Assert.DoesNotContain("non piu vera", prompt);
        Assert.Contains("voce ancora valida", prompt);
    }

    [Theory]
    [InlineData("?limit=0")]
    [InlineData("?limit=201")]
    [InlineData("?limit=abc")]
    [InlineData("?limit=-1")]
    [InlineData("?limit=1&limit=2")]
    [InlineData("?cursor=%25%25%25")]
    [InlineData("?cursor=a&cursor=b")]
    public async Task GetMemoriesArchive_BadLimitOrCursor_422_Never500(string query)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/archive" + query));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("validation_error", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetMemoriesArchive_LimitAtTheCaps_AndEmptyOrUnknownParametersTakeDefaults()
    {
        await using var host = await StartAsync();
        InsertMany(host, 3, "archived", offset: 1000);

        using var one = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/archive?limit=1"));
        using var max = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/archive?limit=200"));
        using var empty = await host.SendAsync(host.Request(HttpMethod.Get, Base + "/archive?limit=&cursor=&state=active&area=nope"));

        Assert.Single((await ReadJsonAsync(one)).GetProperty("items").EnumerateArray());
        Assert.False(IsNullOrAbsent(await ReadJsonAsync(one), "next_cursor"));
        Assert.Equal(HttpStatusCode.OK, max.StatusCode);
        Assert.Equal(3, Ids(await ReadJsonAsync(empty)).Count);
    }

    [Theory]
    [InlineData("GET", "/archive?limit=0", "untrusted_content")]
    [InlineData("GET", "/archive?cursor=%25%25", "self_initiative")]
    [InlineData("GET", "/archive?limit=1&limit=2", "untrusted_content")]
    [InlineData("POST", "/mem-ffffffffffff/archive", "untrusted_content")]
    [InlineData("POST", "/mem-/archive", "self_initiative")]
    [InlineData("POST", "/..%2f/archive", "untrusted_content")]
    [InlineData("POST", "/mem-0000000000001/archive", "self_initiative")]
    [InlineData("POST", "/mem-ffffffffffff/restore", "untrusted_content")]
    [InlineData("POST", "/mem-/restore", "self_initiative")]
    [InlineData("POST", "/..%2f/restore", "untrusted_content")]
    public async Task MemoriesWriteRoute_NonOwnerOrigin_InvalidInput_403BeforeValidation_OneDenyAudit_NothingChanged(string method, string suffix, string origin)
    {
        await using var host = await StartAsync();
        var seeded = Seed(host, Sentinel, "2026-05-01T10:00:00.0000000+00:00");
        var before = host.Store.List();
        var denyBefore = DenyCount(host);

        using var response = await host.SendAsync(host.Request(new HttpMethod(method), Base + suffix, origin: origin));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("""{"error":"forbidden"}""", await response.Content.ReadAsStringAsync());
        Assert.Equal(denyBefore + 1, DenyCount(host));
        Assert.Equal(before, host.Store.List());
        Assert.Equal(seeded, Assert.Single(host.Store.List()).Id);
        Assert.Empty(host.Store.ListSnapshots());
        Assert.All(host.Audit.Where(r => r.Action.StartsWith("memory.", StringComparison.Ordinal)), r => Assert.DoesNotContain(Sentinel, r.Detail + r.Reason, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ArchiveRoute_NonOwnerWithMatchingConfirm_403_NothingChanged()
    {
        await using var host = await StartAsync();
        var id = Seed(host, Sentinel, "2026-05-01T10:00:00.0000000+00:00");

        using var request = ConfirmedArchive(host, id, origin: "untrusted_content");
        using var response = await host.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(MemoryStates.Active, host.Store.GetIncludingArchived(id)!.State);
        Assert.Empty(host.Store.ListSnapshots());
    }

    [Fact]
    public async Task ArchiveRoute_DenyWithBrokenAuditLedger_Refused_NothingChanged()
    {
        await using var host = await StartAsync();
        var id = Seed(host, "voce", "2026-05-01T10:00:00.0000000+00:00");
        TestDirectories.ReplaceFileWithDirectory(host.AuditPath);

        using var missing = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/" + id + "/archive"));
        using var nonOwner = await host.SendAsync(ConfirmedArchive(host, id, origin: "untrusted_content"));

        Assert.NotEqual(HttpStatusCode.OK, missing.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, nonOwner.StatusCode);
        Assert.Equal(MemoryStates.Active, host.Store.GetIncludingArchived(id)!.State);
        Assert.Empty(host.Store.ListSnapshots());
    }

    [Fact]
    public async Task NeverDelete_EndToEnd_RowCountsNonDecreasing()
    {
        await using var host = await StartAsync();
        var decision = Seed(host, "decisione da dimenticare", "2026-05-01T10:00:00.0000000+00:00");
        host.Store.SaveEmbedding(decision, "embed-finto", "hash-1", [0.1f, 0.2f, 0.3f]);
        host.Store.ReplaceSummary(new MemoryItem("mem-0000000000a1", MemoryKinds.SessionSummary, "ripresa vecchia", "Ripresa", null, null, "chat:c1", "2026-01-01T00:00:00.0000000+00:00", "2026-01-01T00:00:00.0000000+00:00"));
        var start = Counts(host);

        // 1. forget
        using var forget = await host.SendAsync(ConfirmedArchive(host, decision));
        var afterForget = Counts(host);
        // 2. retention run
        var dormant = host.Store.MarkSummariesDormantBefore(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero));
        var afterRetention = Counts(host);
        // 3. summary replacement
        host.Store.ReplaceSummary(new MemoryItem("mem-0000000000a2", MemoryKinds.SessionSummary, "ripresa nuova", "Ripresa", null, null, "chat:c1", "2026-06-01T00:00:00.0000000+00:00", "2026-06-01T00:00:00.0000000+00:00"));
        var afterReplace = Counts(host);
        // 4. restore
        using var restore = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/" + decision + "/restore"));
        var afterRestore = Counts(host);

        Assert.Equal(HttpStatusCode.OK, forget.StatusCode);
        Assert.Equal(1, dormant);
        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        Assert.Equal(start.Embeddings, afterForget.Embeddings);
        Assert.Equal(start.Items, afterForget.Items);
        Assert.True(afterForget.Snapshots > start.Snapshots);
        var steps = new[] { start, afterForget, afterRetention, afterReplace, afterRestore };
        for (var i = 1; i < steps.Length; i++)
        {
            Assert.True(
                steps[i].Items >= steps[i - 1].Items && steps[i].History >= steps[i - 1].History && steps[i].Snapshots >= steps[i - 1].Snapshots && steps[i].Embeddings >= steps[i - 1].Embeddings,
                $"step {i}: {steps[i - 1]} -> {steps[i]}");
        }

        Assert.Equal(start.Embeddings, afterRestore.Embeddings);
        Assert.True(afterReplace.History > afterRetention.History);
    }

    private sealed record TableCounts(long Items, long History, long Snapshots, long Embeddings);

    private static TableCounts Counts(MemoryHost host) => new(
        CountRows(host, "memory_items"), CountRows(host, "memory_item_history"), CountRows(host, "memory_snapshots"), CountRows(host, "memory_embeddings"));

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the table name is a literal passed by the calling test; no external input reaches it.")]
    private static long CountRows(MemoryHost host, string table)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = host.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM " + table;
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task TextSearch_AfterCorrectionSummaryReplacementAndRestore_FindsOnlyCurrentText()
    {
        await using var host = await StartAsync();
        var id = Seed(host, "preferisco la lavanda", "2026-05-01T10:00:00.0000000+00:00");
        host.Store.ReplaceSummary(new MemoryItem("mem-0000000000b1", MemoryKinds.SessionSummary, "ripresa con la mela", "Ripresa", null, null, "chat:c1", "2026-05-01T00:00:00.0000000+00:00", "2026-05-01T00:00:00.0000000+00:00"));

        using var patch = await host.SendAsync(host.Request(HttpMethod.Patch, WorkingBase + "/" + id, new { text = "preferisco il rosmarino" }));
        var replaced = host.Store.ReplaceSummary(new MemoryItem("mem-0000000000b2", MemoryKinds.SessionSummary, "ripresa con la pera", "Ripresa", null, null, "chat:c1", "2026-05-02T00:00:00.0000000+00:00", "2026-05-02T00:00:00.0000000+00:00"));
        using var archiveDecision = await host.SendAsync(ConfirmedArchive(host, id));
        using var archiveSummary = await host.SendAsync(ConfirmedArchive(host, replaced.Id));
        using var restoreDecision = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/" + id + "/restore"));
        using var restoreSummary = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/" + replaced.Id + "/restore"));

        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        Assert.Equal(HttpStatusCode.OK, archiveDecision.StatusCode);
        Assert.Equal(HttpStatusCode.OK, archiveSummary.StatusCode);
        Assert.Equal(HttpStatusCode.OK, restoreDecision.StatusCode);
        Assert.Equal(HttpStatusCode.OK, restoreSummary.StatusCode);
        Assert.Equal("mem-0000000000b1", replaced.Id);
        foreach (var gone in new[] { "lavanda", "mela" })
        {
            using var response = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute(gone)));
            Assert.Empty(Hits(await ReadJsonAsync(response)));
        }

        foreach (var (current, expectedId, expectedText) in new[] { ("rosmarino", id, "preferisco il rosmarino"), ("pera", replaced.Id, "ripresa con la pera") })
        {
            using var response = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute(current)));
            var hit = Assert.Single(Hits(await ReadJsonAsync(response))).GetProperty("record");
            Assert.Equal(expectedId, hit.GetProperty("id").GetString());
            Assert.Equal(expectedText, hit.GetProperty("text").GetString());
        }
    }

    [Fact]
    public async Task Retention_DormantSummary_NotInPromptOrLatestSummary_ButTextSearchable()
    {
        await using var host = await StartAsync();
        var summary = host.Store.ReplaceSummary(new MemoryItem("mem-0000000000c1", MemoryKinds.SessionSummary, "ripresa sul pistacchio", "Ripresa", null, null, "chat:c9", "2026-01-01T00:00:00.0000000+00:00", "2026-01-01T00:00:00.0000000+00:00"));
        Assert.Contains("pistacchio", host.Get<MemoryService>().BuildPromptBlock(), StringComparison.Ordinal);
        Assert.NotNull(host.Store.LatestSummary());

        var marked = host.Store.MarkSummariesDormantBefore(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero));
        using var search = await host.SendAsync(host.Request(HttpMethod.Get, SearchRoute("pistacchio")));
        using var dormantList = await host.SendAsync(host.Request(HttpMethod.Get, Base + "?state=dormant"));

        Assert.Equal(1, marked);
        Assert.DoesNotContain("pistacchio", host.Get<MemoryService>().BuildPromptBlock(), StringComparison.Ordinal);
        Assert.Null(host.Store.LatestSummary());
        var hit = Assert.Single(Hits(await ReadJsonAsync(search))).GetProperty("record");
        Assert.Equal(summary.Id, hit.GetProperty("id").GetString());
        Assert.Equal("dormant", hit.GetProperty("state").GetString());
        Assert.Equal([summary.Id], Ids(await ReadJsonAsync(dormantList)));
    }

    [Fact]
    public async Task MemoriesRoutes_HaveNoDeleteVerb()
    {
        await using var host = await StartAsync();
        var id = Seed(host, "voce intoccabile", "2026-05-01T10:00:00.0000000+00:00");
        var before = Counts(host);

        foreach (var path in new[] { Base, Base + "/" + id, Base + "/" + id + "/archive", Base + "/" + id + "/restore", Base + "/archive", Base + "/search", Base + "/galaxy", Base + "/status" })
        {
            using var response = await host.SendAsync(host.Request(HttpMethod.Delete, path));
            Assert.True(response.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotFound, $"DELETE {path} gave {(int)response.StatusCode}");
        }

        var memoriesDeletes = host.Get<Microsoft.AspNetCore.Routing.EndpointDataSource>().Endpoints
            .OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText is { } text && text.StartsWith(Base, StringComparison.Ordinal)
                && e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>() is { } methods
                && methods.HttpMethods.Contains("DELETE", StringComparer.OrdinalIgnoreCase))
            .ToList();
        Assert.Empty(memoriesDeletes);
        Assert.Equal(before, Counts(host));
        Assert.Equal(MemoryStates.Active, host.Store.GetIncludingArchived(id)!.State);
    }

    // ------------------------------------------------------------------ audit write fails after the change (MEMARCH1D fix F2)

    [Theory]
    [InlineData("active")]
    [InlineData("dormant")]
    public async Task ArchiveRoute_SuccessAuditFails_UndoesTheArchive_Answers503(string startState)
    {
        await using var host = await StartAsync();
        var id = Seed(host, "voce da dimenticare", "2026-05-01T10:00:00.0000000+00:00");
        if (startState != "active")
        {
            SetState(host, id, startState);
        }

        var before = ReadRow(host, id);
        TestDirectories.ReplaceFileWithDirectory(host.AuditPath);

        using var response = await host.SendAsync(ConfirmedArchive(host, id));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("audit_unavailable", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(before, ReadRow(host, id));
        Assert.Empty(host.Store.ListSnapshots());
        Assert.Equal(startState, host.Store.GetIncludingArchived(id)!.State);
    }

    [Theory]
    [InlineData("active")]
    [InlineData("dormant")]
    public async Task RestoreRoute_SuccessAuditFails_ReArchives_Answers503(string startState)
    {
        await using var host = await StartAsync();
        var id = Seed(host, "voce da ripristinare", "2026-05-01T10:00:00.0000000+00:00");
        if (startState != "active")
        {
            SetState(host, id, startState);
        }

        using var archive = await host.SendAsync(ConfirmedArchive(host, id));
        var archived = ReadRow(host, id);
        TestDirectories.ReplaceFileWithDirectory(host.AuditPath);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Base + "/" + id + "/restore"));

        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        Assert.Equal(MemoryStates.Archived, archived.State);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("audit_unavailable", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(archived, ReadRow(host, id));
    }

    [Fact]
    public async Task WorkingMemoryDelete_SuccessAuditFails_SharedArchivePathUndoes_Answers503()
    {
        await using var host = await StartAsync();
        var id = Seed(host, "voce da dimenticare", "2026-05-01T10:00:00.0000000+00:00");
        var before = ReadRow(host, id);
        TestDirectories.ReplaceFileWithDirectory(host.AuditPath);

        using var response = await host.SendAsync(host.Request(HttpMethod.Delete, WorkingBase + "/" + id));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("audit_unavailable", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(before, ReadRow(host, id));
        Assert.Empty(host.Store.ListSnapshots());
    }

    // ------------------------------------------------------------------ helpers (copied from WorkingMemoryEndpointsTests, not shared)

    private static IReadOnlyList<string> Ids(JsonElement body) => [.. body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()!)];

    // The host omits null properties (the shared JSON options), so "no cursor" is either absent or null.
    private static bool IsNullOrAbsent(JsonElement body, string name) => !body.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null;

    // The existing owner-route body cap (OwnerJsonBody.MaxBodyBytes, 64 KiB); the archive route ignores a body but refuses one above it.
    private const int OwnerJsonBodyCap = 64 * 1024;

    private static HttpRequestMessage ConfirmedArchive(MemoryHost host, string id, string? origin = "owner_command")
    {
        var request = host.Request(HttpMethod.Post, Base + "/" + id + "/archive", origin: origin);
        request.Headers.TryAddWithoutValidation(ConfirmHeader, id);
        return request;
    }

    private static int DenyCount(MemoryHost host) => host.Audit.Count(r => r.Action.StartsWith("memory.", StringComparison.Ordinal) && r.Outcome == "deny");

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static int FindFreeEphemeralPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private string Seed(MemoryHost host, string text, string updatedAt, string kind = MemoryKinds.Decision, string source = "owner")
    {
        var id = "mem-" + (++_seq).ToString("x12", CultureInfo.InvariantCulture);
        host.Store.Insert(new MemoryItem(id, kind, text, null, null, kind == MemoryKinds.Preference ? PreferenceClasses.Preferenza : null, source, updatedAt, updatedAt));
        return id;
    }

    // Full: every column of the row, so a failure path that changed anything (text, trust, validity) shows in the comparison.
    private sealed record MemoryRow(string State, string? PriorState, string UpdatedAt, string Full);

    private static MemoryRow ReadRow(MemoryHost host, string id)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = host.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM memory_items WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read(), "row " + id + " must exist");
        var columns = Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, i => reader.IsDBNull(i) ? null : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture));
        var full = string.Join("|", columns.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => c.Key + "=" + (c.Value ?? "<null>")));
        return new MemoryRow(columns["state"]!, columns["prior_state"], columns["updated_at"]!, full);
    }

    private static void SetState(MemoryHost host, string id, string state)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = host.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        // A dormant row as MEMARCH1B leaves it: prior_state keeps the state it left, so an undo that drops it is seen.
        command.CommandText = "UPDATE memory_items SET state = $state, prior_state = CASE WHEN $state = 'dormant' THEN 'active' ELSE prior_state END WHERE id = $id";
        command.Parameters.AddWithValue("$state", state);
        command.Parameters.AddWithValue("$id", id);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private async Task<MemoryHost> StartAsync(IMemoryEmbedder? embedder = null)
    {
        var model = new FakeChatClient();
        var embeddings = new FakeEmbeddingGenerator();
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services =>
            {
                services.AddSingleton<IChatClient>(model);
                services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(embeddings);
                if (embedder is not null)
                {
                    services.AddSingleton(embedder);
                }
            });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new MemoryHost(app, new Uri(address), token, model, embeddings);
    }

    private sealed class NamedEmbedder(string name, bool fellBack) : IMemoryEmbedder
    {
        private int _calls;

        public string Name { get; set; } = name;

        public bool FellBack { get; set; } = fellBack;

        public int Calls => Volatile.Read(ref _calls);

        public Task<MemoryEmbedding> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(new MemoryEmbedding(HashingMemoryEmbedder.Embed(texts), Name, FellBack));
        }
    }

    private sealed class CountingEmbedder : IMemoryEmbedder
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<MemoryEmbedding> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return HashingMemoryEmbedder.Instance.EmbedAsync(texts, ct);
        }
    }

    private sealed class MemoryHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        public MemoryHost(WebApplication app, Uri baseAddress, string token, FakeChatClient model, FakeEmbeddingGenerator embeddings)
        {
            _app = app;
            Token = token;
            Model = model;
            Embeddings = embeddings;
            _client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public string Token { get; }

        public FakeChatClient Model { get; }

        public FakeEmbeddingGenerator Embeddings { get; }

        public MemoryStore Store => _app.Services.GetRequiredService<MemoryStore>();

        public T Get<T>() where T : notnull => _app.Services.GetRequiredService<T>();

        public IReadOnlyList<AuditRecord> Audit => _app.Services.GetRequiredService<AuditLedger>().ReadAll();

        public string AuditPath => _app.Services.GetRequiredService<AssistantDataPaths>().AuditLogPath;

        public string DatabasePath => _app.Services.GetRequiredService<AssistantDataPaths>().DatabasePath;

        public HttpRequestMessage Request(HttpMethod method, string path, object? json = null, string? origin = "owner_command", bool bearer = true)
        {
            var request = new HttpRequestMessage(method, path);
            if (bearer)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            }

            if (origin is not null)
            {
                request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
                request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            }

            if (json is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(json), Encoding.UTF8, "application/json");
            }

            return request;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            using (request)
            {
                return await _client.SendAsync(request, cts.Token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
