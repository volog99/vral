using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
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
/// TASK-043a: the <c>/v1/assistant/working-memory*</c> routes on an in-process Kestrel host (ephemeral port, temp data root)
/// with the real audit ledger and stores and a scripted model. (<c>/memory</c> is the shared memory of Ryzhuk OS, T-018b3a.)
/// </summary>
[Trait("Category", "Slow")]
public sealed class WorkingMemoryEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/working-memory";
    private const string Sentinel = "SENTINEL-MEMORY-ENDPOINT-71c3d0";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-wm-api-" + Guid.NewGuid().ToString("n"));

    public WorkingMemoryEndpointsTests()
    {
        Directory.CreateDirectory(_dataRoot);
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work"); // the default coding work root: a sibling of the data directory
    }

    // ------------------------------------------------------------------ authentication and origin

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task EveryRoute_WithoutAValidBearer_401_AndNothingChanges(string? token)
    {
        await using var host = await StartAsync();
        var existing = host.Store.List();
        var requests = new[]
        {
            (HttpMethod.Get, Route, (object?)null),
            (HttpMethod.Get, Route + "/search?q=prova", null),
            (HttpMethod.Post, Route, new { kind = "decision", text = "Una decisione" }),
            (HttpMethod.Patch, Route + "/mem-0123456789ab", new { text = "x" }),
            (HttpMethod.Delete, Route + "/mem-0123456789ab", null),
            (HttpMethod.Post, Route + "/mem-0123456789ab/promote", new { preference_class = "regola" }),
            (HttpMethod.Get, Route + "/mem-0123456789ab/history", null),
            (HttpMethod.Post, Route + "/mem-0123456789ab/invalidate", null),
            (HttpMethod.Get, Route + "/snapshots", null),
            (HttpMethod.Get, Route + "/usage", null),
            (HttpMethod.Post, Route + "/snapshots/snap-0123456789ab/restore", null),
            (HttpMethod.Post, Route + "/summaries", new { conversation_id = "conversazione-di-prova" }),
        };

        foreach (var (method, path, body) in requests)
        {
            using var request = host.Request(method, path, body, bearer: false);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await host.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        Assert.Equal(existing, host.Store.List());
        Assert.Empty(host.Model.Calls);
    }

    [Fact]
    public async Task Create_Patch_Delete_FromAnUntrustedOrigin_403_AndNothingChanges()
    {
        await using var host = await StartAsync();
        var rule = host.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Regola esistente", null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr").Item!;
        var before = host.Store.List();

        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            using var post = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { kind = "preference", text = "Iniezione " + Sentinel, preference_class = "regola" }, origin: origin));
            using var patch = await host.SendAsync(host.Request(HttpMethod.Patch, Route + "/" + rule.Id, new { text = "Iniezione", preference_class = "ipotesi" }, origin: origin));
            using var delete = await host.SendAsync(host.Request(HttpMethod.Delete, Route + "/" + rule.Id, origin: origin));
            using var get = await host.SendAsync(host.Request(HttpMethod.Get, Route, origin: origin));
            using var history = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/" + rule.Id + "/history", origin: origin));
            using var invalidate = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/" + rule.Id + "/invalidate", origin: origin));

            Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, patch.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, get.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, history.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, invalidate.StatusCode);
            var body = await ReadJsonAsync(post);
            Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
        }

        Assert.Equal(before, host.Store.List());
    }

    [Fact]
    public async Task AnyRoute_WithoutAnOriginHeader_400()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route, origin: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ------------------------------------------------------------------ create, list, correct, delete

    [Fact]
    public async Task TheOwner_CreatesAListsPromotesAndDeletesAnItem()
    {
        await using var host = await StartAsync();

        using var created = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { kind = "preference", text = "Forse preferisce il tema scuro", preference_class = "ipotesi" }));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var item = await ReadJsonAsync(created);
        var id = item.GetProperty("id").GetString()!;
        Assert.Equal("ipotesi", item.GetProperty("preference_class").GetString());
        Assert.Equal("owner", item.GetProperty("source").GetString());

        using var listed = await host.SendAsync(host.Request(HttpMethod.Get, Route + "?kind=preference"));
        var list = await ReadJsonAsync(listed);
        Assert.Equal(id, Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("id").GetString());
        using var otherKind = await host.SendAsync(host.Request(HttpMethod.Get, Route + "?kind=decision"));
        Assert.Empty((await ReadJsonAsync(otherKind)).GetProperty("items").EnumerateArray());

        using var promoted = await host.SendAsync(host.Request(HttpMethod.Patch, Route + "/" + id, new { preference_class = "regola" }));
        Assert.Equal(HttpStatusCode.OK, promoted.StatusCode);
        Assert.Equal("regola", (await ReadJsonAsync(promoted)).GetProperty("preference_class").GetString());

        using var deleted = await host.SendAsync(host.Request(HttpMethod.Delete, Route + "/" + id));
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.True((await ReadJsonAsync(deleted)).GetProperty("archived").GetBoolean());
        Assert.Null(host.Store.Get(id));
        using var deletedAgain = await host.SendAsync(host.Request(HttpMethod.Delete, Route + "/" + id));
        Assert.Equal(HttpStatusCode.NotFound, deletedAgain.StatusCode);
    }

    [Fact]
    public async Task DeleteFacade_Returns200ArchivedTrue_RecordStillInDb()
    {
        await using var host = await StartAsync();
        var item = host.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "Decisione " + Sentinel, null, null, null), ChatRig.Owner, "corr").Item!;

        using var deleted = await host.SendAsync(host.Request(HttpMethod.Delete, Route + "/" + item.Id));

        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var body = await ReadJsonAsync(deleted);
        Assert.Equal(item.Id, body.GetProperty("id").GetString());
        Assert.True(body.GetProperty("archived").GetBoolean());
        Assert.Matches("^snap-[0-9a-f]{12}$", body.GetProperty("snapshot_id").GetString());
        Assert.DoesNotContain(Sentinel, body.GetRawText(), StringComparison.Ordinal);
        Assert.Null(host.Store.Get(item.Id));
        Assert.Equal(MemoryStates.Archived, host.Store.GetIncludingArchived(item.Id)!.State);
        using var again = await host.SendAsync(host.Request(HttpMethod.Delete, Route + "/" + item.Id));
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    [Fact]
    public async Task MemForget_DeleteKeepsASnapshot_OnlyTheOwnerListsAndRestoresIt_AndASecondRestoreIs404()
    {
        await using var host = await StartAsync();
        var item = host.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "Decisione " + Sentinel, null, null, null), ChatRig.Owner, "corr").Item!;

        using var deleted = await host.SendAsync(host.Request(HttpMethod.Delete, Route + "/" + item.Id));
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.True((await ReadJsonAsync(deleted)).GetProperty("archived").GetBoolean());
        using var listed = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/snapshots"));
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        var snapshot = Assert.Single((await ReadJsonAsync(listed)).GetProperty("snapshots").EnumerateArray());
        var snapshotId = snapshot.GetProperty("id").GetString()!;
        Assert.Equal(item.Id, snapshot.GetProperty("item_id").GetString());

        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            using var list = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/snapshots", origin: origin));
            using var restore = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/snapshots/" + snapshotId + "/restore", origin: origin));
            Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, restore.StatusCode);
            Assert.DoesNotContain(Sentinel, await list.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Null(host.Store.Get(item.Id, includeInvalidated: true));
        using var restored = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/snapshots/" + snapshotId + "/restore"));
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.Equal(item.Id, (await ReadJsonAsync(restored)).GetProperty("id").GetString());
        Assert.Equal(item.Text, host.Store.Get(item.Id)!.Text);
        using var again = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/snapshots/" + snapshotId + "/restore"));
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        using var bogus = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/snapshots/" + new string('a', 4000) + "/restore"));
        Assert.Equal(HttpStatusCode.NotFound, bogus.StatusCode);
    }

    [Fact]
    public async Task Usage_Route_OwnerOnlyAndValidatesLimit()
    {
        await using var host = await StartAsync();
        var rule = host.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Regola " + Sentinel, null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr").Item!;
        await host.Memory.BuildPromptBlockAsync("ciao", CancellationToken.None);

        using var ok = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/usage"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var body = await ReadJsonAsync(ok);
        var entry = Assert.Single(body.GetProperty("items").EnumerateArray());
        Assert.Equal(rule.Id, entry.GetProperty("item_id").GetString());
        Assert.Equal(1, entry.GetProperty("uses").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("last_used_at").GetString()));
        Assert.Equal(JsonValueKind.Number, body.GetProperty("never_used_90d").ValueKind);
        Assert.DoesNotContain(Sentinel, body.GetRawText(), StringComparison.Ordinal);

        using var limited = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/usage?limit=200"));
        Assert.Equal(HttpStatusCode.OK, limited.StatusCode);

        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            using var denied = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/usage", origin: origin));
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.DoesNotContain(rule.Id, await denied.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        foreach (var bad in new[] { "0", "abc", "201", "-1" })
        {
            using var invalid = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/usage?limit=" + bad));
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        using var unauthenticated = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/usage", bearer: false));
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
    }

    [Fact]
    public async Task Create_WithAnInvalidBody_422_AndAnUnknownKindFilter_422()
    {
        await using var host = await StartAsync();

        using var noClass = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { kind = "preference", text = "Senza classe" }));
        using var badKind = await host.SendAsync(host.Request(HttpMethod.Get, Route + "?kind=segreti"));
        using var badJson = await host.SendAsync(RawJson(host, HttpMethod.Post, Route, "{non json"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noClass.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badKind.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badJson.StatusCode);
        Assert.Empty(host.Store.List());

        var item = host.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "Una decisione", null, null, null), ChatRig.Owner, "corr").Item!;
        using var emptyPatch = await host.SendAsync(host.Request(HttpMethod.Patch, Route + "/" + item.Id, new { }));
        using var unknownPatch = await host.SendAsync(host.Request(HttpMethod.Patch, Route + "/mem-0123456789ab", new { text = "x" }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, emptyPatch.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownPatch.StatusCode);
        Assert.Equal(item, host.Store.Get(item.Id));
    }

    // ------------------------------------------------------------------ summaries

    [Fact]
    public async Task Summaries_StoreTheSummaryAndTheResumePoint_AndFailWith503WhenTheModelGivesNoJson()
    {
        await using var host = await StartAsync();
        using var chat = await host.SendAsync(host.Request(HttpMethod.Post, "/v1/assistant/chat", new { text = "Parliamo del backup" }));
        var conversationId = (await ReadJsonAsync(chat)).GetProperty("conversation_id").GetString()!;

        host.Model.EnqueueSummary("niente JSON");
        host.Model.EnqueueSummary("ancora niente JSON");
        using var failed = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/summaries", new { conversation_id = conversationId }));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace((await ReadJsonAsync(failed)).GetProperty("message").GetString()));
        Assert.Empty(host.Store.List());

        host.Model.EnqueueSummary("""{"summary":"Si è parlato del backup.","resume_point":"Scegliere la cartella."}""");
        using var ok = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/summaries", new { conversation_id = conversationId }));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var item = await ReadJsonAsync(ok);
        Assert.Equal("Si è parlato del backup.", item.GetProperty("text").GetString());
        Assert.Equal("Scegliere la cartella.", item.GetProperty("reason").GetString());
        Assert.Equal("chat:" + conversationId, item.GetProperty("source").GetString());
        Assert.Single(host.Store.List(MemoryKinds.SessionSummary));

        using var unknown = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/summaries", new { conversation_id = "conversazione-inesistente" }));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        using var untrusted = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/summaries", new { conversation_id = conversationId }, origin: "untrusted_content"));
        Assert.Equal(HttpStatusCode.Forbidden, untrusted.StatusCode);
    }

    // ------------------------------------------------------------------ audit and defaults

    [Fact]
    public async Task Audit_NeverContainsTheItemText()
    {
        await using var host = await StartAsync();

        using var created = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { kind = "decision", text = "Decisione " + Sentinel, reason = "Motivo " + Sentinel, alternatives = new[] { "Alternativa " + Sentinel } }));
        var id = (await ReadJsonAsync(created)).GetProperty("id").GetString()!;
        using var patched = await host.SendAsync(host.Request(HttpMethod.Patch, Route + "/" + id, new { text = "Nuovo " + Sentinel }));
        using var deleted = await host.SendAsync(host.Request(HttpMethod.Delete, Route + "/" + id));

        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.True((await ReadJsonAsync(deleted)).GetProperty("archived").GetBoolean());
        Assert.DoesNotContain(Sentinel, TestDirectories.ReadSharedText(host.AuditPath), StringComparison.Ordinal);
        foreach (var action in new[] { "memory.created", "memory.updated", "memory.archived" })
        {
            Assert.Contains(host.Audit, r => r.Action == action && r.Detail.Contains("id=" + id, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task TheHost_BindsMemoryPromptMaxChars_FromTheShippedAppsettings()
    {
        await using var host = await StartAsync();

        Assert.Equal(4000, host.Services.GetRequiredService<MemorySettings>().PromptMaxChars);
    }

    [Fact]
    public async Task TheHost_BindsTheSemanticSearchSettings_FromTheShippedAppsettings()
    {
        await using var host = await StartAsync();

        var settings = host.Services.GetRequiredService<MemorySettings>();

        Assert.Equal("qwen3-embedding:0.6b", settings.EmbeddingModel);
        Assert.Equal(5, settings.EmbeddingTimeoutSeconds);
        Assert.Equal(6, settings.RelevantItems);
        Assert.Equal(0.25, settings.MinRelevance);
    }

    // ------------------------------------------------------------------ TASK-043b: semantic search

    [Fact]
    public async Task Search_AsTheOwner_200_WithItemsScoreEmbedderAndFellBack()
    {
        await using var host = await StartAsync();
        host.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Preferisco risposte brevi", null, null, PreferenceClasses.Preferenza), ChatRig.Owner, "corr");
        host.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "Il budget scade a marzo", "Deciso dal titolare", null, null), ChatRig.Owner, "corr");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/search?q=risposte%20brevi&limit=2"));
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = body.GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal("Preferisco risposte brevi", items[0].GetProperty("item").GetProperty("text").GetString());
        Assert.True(items[0].GetProperty("score").GetDouble() > items[1].GetProperty("score").GetDouble());
        Assert.Equal("ollama:qwen3-embedding:0.6b", body.GetProperty("embedder").GetString());
        Assert.False(body.GetProperty("fell_back").GetBoolean());
        Assert.Equal("qwen3-embedding:0.6b", host.Embeddings.LastModelId);
    }

    [Fact]
    public async Task Search_WhenOllamaIsUnreachable_200_ButSaysItFellBack()
    {
        await using var host = await StartAsync();
        host.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Preferisco risposte brevi", null, null, PreferenceClasses.Preferenza), ChatRig.Owner, "corr");
        host.Embeddings.Throw = new HttpRequestException("connection refused");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/search?q=risposte"));
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("deterministico", body.GetProperty("embedder").GetString());
        Assert.True(body.GetProperty("fell_back").GetBoolean());
        Assert.Equal(1, body.GetProperty("items").GetArrayLength());
    }

    [Theory]
    [InlineData("untrusted_content")]
    [InlineData("self_initiative")]
    public async Task Search_FromANonOwnerOrigin_403_AndNothingIsEmbedded(string origin)
    {
        await using var host = await StartAsync();
        host.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Preferisco risposte brevi", null, null, PreferenceClasses.Preferenza), ChatRig.Owner, "corr");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/search?q=risposte", origin: origin));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("Preferisco", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, host.Embeddings.Calls);
    }

    [Theory]
    [InlineData("/search")]
    [InlineData("/search?q=")]
    [InlineData("/search?q=%20%20")]
    [InlineData("/search?q=ok&limit=0")]
    [InlineData("/search?q=ok&limit=21")]
    [InlineData("/search?q=ok&limit=abc")]
    [InlineData("/search?q=ok&limit=-3")]
    public async Task Search_WithABadQueryOrLimit_422(string path)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route + path));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(0, host.Embeddings.Calls);
    }

    [Fact]
    public async Task Search_AQueryLongerThan500Characters_422_And500IsFine()
    {
        await using var host = await StartAsync();

        using var tooLong = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/search?q=" + new string('a', 501)));
        using var fine = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/search?q=" + new string('a', 500)));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooLong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, fine.StatusCode);
    }

    [Fact]
    public async Task Search_Audit_HasTheLengthAndCount_NeverTheQueryNorAnItemText()
    {
        await using var host = await StartAsync();
        host.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Testo di una voce " + Sentinel, null, null, PreferenceClasses.Preferenza), ChatRig.Owner, "corr");
        var query = "cerca " + Sentinel;

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/search?q=" + Uri.EscapeDataString(query)));
        using var denied = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/search?q=" + Uri.EscapeDataString(query), origin: "untrusted_content"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var entry = Assert.Single(host.Audit, r => r.Action == "memory.searched" && r.Outcome == "ok");
        Assert.Contains("query_length=" + query.Length, entry.Detail, StringComparison.Ordinal);
        Assert.Contains("results=1", entry.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentinel, TestDirectories.ReadSharedText(host.AuditPath), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ the panel

    [Fact]
    public async Task Panel_HasAMemoriaSection_AfterTheChat_AndNoRawMarkupInjection()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/assistant"));
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("memoria", Panel.PanelHtml.LensOf(html, "memory"));
        Assert.Equal("filo", Panel.PanelHtml.LensOf(html, "chat"));
        Assert.Contains("id=\"memList\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("/*MEMORY_", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<!--MEMORY_", html, StringComparison.Ordinal);

        // Same rule as every panel: server and owner text only through textContent.
        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "createContextualFragment", "DOMParser", "document.write", "confirm(", "alert(", "prompt(" })
        {
            Assert.DoesNotContain(forbidden, MemoryPanel.Script, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("onclick", MemoryPanel.SectionHtml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("working-memory", MemoryPanel.Script, StringComparison.Ordinal);
        Assert.Contains("id=\"memSearchQuery\"", html, StringComparison.Ordinal);
        Assert.Contains("/working-memory/search", MemoryPanel.Script, StringComparison.Ordinal);
        Assert.Contains("Ricerca: deterministica (Ollama non raggiungibile)", MemoryPanel.Script, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ SEC1-S5: promoting an item of untrusted origin

    private static MemoryItem InsertTagged(MemoryHost host, string text = "Usa sempre il tu " + Sentinel)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        var item = new MemoryItem("mem-" + Guid.NewGuid().ToString("n")[..12], MemoryKinds.Preference, text, null, null, PreferenceClasses.Ipotesi, "chat:conv-x" + MemoryTrust.UntrustedSuffix, now, now);
        host.Store.Insert(item);
        return item;
    }

    [Fact]
    public async Task Promote_endpoint_owner_promotes_and_gets_the_item_back_with_a_text_free_audit()
    {
        await using var host = await StartAsync();
        var item = InsertTagged(host);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/" + item.Id + "/promote", new { preference_class = "regola" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal("regola", body.GetProperty("preference_class").GetString());
        Assert.Equal("owner-promoted", body.GetProperty("source").GetString());
        Assert.Equal("regola", host.Store.Get(item.Id)!.PreferenceClass);
        Assert.DoesNotContain(Sentinel, string.Join(' ', host.Audit.Where(a => a.Action.StartsWith("memory.", StringComparison.Ordinal)).Select(a => a.Detail + a.Reason)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Promote_endpoint_rejects_non_owner_origins_bad_bodies_and_unknown_ids()
    {
        await using var host = await StartAsync();
        var item = InsertTagged(host);
        var route = Route + "/" + item.Id + "/promote";

        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            using var denied = await host.SendAsync(host.Request(HttpMethod.Post, route, new { preference_class = "regola" }, origin: origin));
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        using var missingClass = await host.SendAsync(host.Request(HttpMethod.Post, route, new { }));
        using var ipotesi = await host.SendAsync(host.Request(HttpMethod.Post, route, new { preference_class = "ipotesi" }));
        using var badJson = await host.SendAsync(RawJson(host, HttpMethod.Post, route, "{non json"));
        using var wrongType = await host.SendAsync(RawJson(host, HttpMethod.Post, route, """{"preference_class":42}"""));
        using var unknown = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/mem-0123456789ab/promote", new { preference_class = "regola" }));
        using var noOrigin = await host.SendAsync(host.Request(HttpMethod.Post, route, new { preference_class = "regola" }, origin: null));
        using var tooBig = await host.SendAsync(RawJson(host, HttpMethod.Post, route, "{\"preference_class\":\"" + new string('a', 70 * 1024) + "\"}"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, missingClass.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, ipotesi.StatusCode);
        Assert.InRange((int)badJson.StatusCode, 400, 422);
        Assert.InRange((int)wrongType.StatusCode, 400, 422);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noOrigin.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
        Assert.Equal(item, host.Store.Get(item.Id));
    }

    [Fact]
    public async Task Promote_endpoint_replay_is_422_and_changes_nothing()
    {
        await using var host = await StartAsync();
        var item = InsertTagged(host);
        var route = Route + "/" + item.Id + "/promote";

        using var first = await host.SendAsync(host.Request(HttpMethod.Post, route, new { preference_class = "preferenza" }));
        using var replay = await host.SendAsync(host.Request(HttpMethod.Post, route, new { preference_class = "regola" }));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, replay.StatusCode);
        Assert.Equal("preferenza", host.Store.Get(item.Id)!.PreferenceClass);
    }

    [Fact]
    public async Task Production_defaults_enforce_the_gate()
    {
        // The real DI container, default MemorySettings: a tagged item cannot become a regola through PATCH, and only Promote does it.
        await using var host = await StartAsync();
        var item = InsertTagged(host);

        using var patch = await host.SendAsync(host.Request(HttpMethod.Patch, Route + "/" + item.Id, new { preference_class = "regola" }));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, patch.StatusCode);
        Assert.Equal(item, host.Store.Get(item.Id));
        Assert.Equal(MemoryOutcome.Invalid, host.Memory.Update(item.Id, new MemoryPatchRequest(null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr").Outcome);
        Assert.Equal(MemoryOutcome.Ok, host.Memory.Promote(item.Id, PreferenceClasses.Regola, ChatRig.Owner, "corr").Outcome);
    }

    // ------------------------------------------------------------------ MEMTEMP1B: history and invalidate

    [Fact]
    public async Task History_Endpoint_ReturnsPreviousValuesOldestFirst()
    {
        await using var host = await StartAsync();
        var id = host.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "Versione uno", null, null, null), ChatRig.Owner, "corr").Item!.Id;
        using (await host.SendAsync(host.Request(HttpMethod.Patch, Route + "/" + id, new { text = "Versione due" }))) { }
        using (await host.SendAsync(host.Request(HttpMethod.Patch, Route + "/" + id, new { text = "Versione tre" }))) { }

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/" + id + "/history"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entries = (await ReadJsonAsync(response)).GetProperty("entries").EnumerateArray().ToList();
        Assert.Equal(["Versione uno", "Versione due"], entries.Select(e => e.GetProperty("text").GetString()));
        Assert.All(entries, e =>
        {
            Assert.False(string.IsNullOrEmpty(e.GetProperty("valid_from").GetString()));
            Assert.False(string.IsNullOrEmpty(e.GetProperty("valid_to").GetString()));
            Assert.False(string.IsNullOrEmpty(e.GetProperty("changed_by").GetString()));
        });
        Assert.Equal(entries[0].GetProperty("valid_to").GetString(), entries[1].GetProperty("valid_from").GetString());

        foreach (var bad in new[] { "mem-0123456789ab", Uri.EscapeDataString("mem-000000000001' OR '1'='1"), Uri.EscapeDataString("'; DROP TABLE memory_items; --") })
        {
            using var missing = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/" + bad + "/history"));
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
    }

    [Fact]
    public async Task Invalidate_Endpoint_HidesTheItemAndKeepsItsHistory()
    {
        await using var host = await StartAsync();
        var id = host.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "Non più vera", null, null, null), ChatRig.Owner, "corr").Item!.Id;

        using var untrusted = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/" + id + "/invalidate", origin: "untrusted_content"));
        Assert.Equal(HttpStatusCode.Forbidden, untrusted.StatusCode);
        Assert.NotNull(host.Store.Get(id));

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/" + id + "/invalidate"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(id, (await ReadJsonAsync(response)).GetProperty("id").GetString());

        using var listed = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        Assert.DoesNotContain((await ReadJsonAsync(listed)).GetProperty("items").EnumerateArray(), i => i.GetProperty("id").GetString() == id);
        using var history = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/" + id + "/history"));
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        Assert.Equal("Non più vera", Assert.Single((await ReadJsonAsync(history)).GetProperty("entries").EnumerateArray()).GetProperty("text").GetString());
        using var again = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/" + id + "/invalidate"));
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    [Fact]
    public async Task Hostile_HistoryJson_RoundTripsOddText_AndNeverCarriesTheBearer()
    {
        await using var host = await StartAsync();
        var odd = "Perché € 日本語\r\nriga due\r\n";
        var longText = new string('x', 4000);
        var now = MemoryStore.Iso(DateTimeOffset.UtcNow);
        host.Store.Insert(new MemoryItem("mem-0000000000dd", MemoryKinds.Decision, odd, null, null, null, "owner", now, now));
        host.Store.Update("mem-0000000000dd", longText, null, clearReason: false, null, now, "corr-1");
        host.Store.Update("mem-0000000000dd", "fine", null, clearReason: false, null, now, "corr-2");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route + "/mem-0000000000dd/history"));
        var raw = await response.Content.ReadAsStringAsync();
        using var invalidated = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/mem-0000000000dd/invalidate"));
        var invalidatedRaw = await invalidated.Content.ReadAsStringAsync();

        var texts = JsonDocument.Parse(raw).RootElement.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("text").GetString()).ToList();
        Assert.Equal([odd, longText], texts);
        Assert.DoesNotContain(host.Token, raw, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Token, invalidatedRaw, StringComparison.Ordinal);
        Assert.Single(host.Audit, r => r.Action == "memory.invalidated" && r.Outcome == "ok");
        Assert.DoesNotContain(host.Token, TestDirectories.ReadSharedText(host.AuditPath), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ host

    private static HttpRequestMessage RawJson(MemoryHost host, HttpMethod method, string path, string json)
    {
        var request = host.Request(method, path);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private async Task<MemoryHost> StartAsync()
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
            });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new MemoryHost(app, new Uri(address), token, model, embeddings);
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

        public IServiceProvider Services => _app.Services;

        public MemoryStore Store => _app.Services.GetRequiredService<MemoryStore>();

        public MemoryService Memory => _app.Services.GetRequiredService<MemoryService>();

        public IReadOnlyList<AuditRecord> Audit => _app.Services.GetRequiredService<AuditLedger>().ReadAll();

        public string AuditPath => _app.Services.GetRequiredService<AssistantDataPaths>().AuditLogPath;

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

/// <summary>Reads the file that ships with the host, not a copy: the default must really be there.</summary>
public sealed class MemoryConfigurationTests
{
    [Fact]
    public void ShippedAppsettings_HasMemoryPromptMaxChars_4000()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(path, optional: false).Build();

        var settings = configuration.GetSection(MemorySettings.SectionName).Get<MemorySettings>();

        Assert.Equal("4000", configuration["Memory:PromptMaxChars"]);
        Assert.Equal(4000, settings!.PromptMaxChars);
    }

    [Fact]
    public void ShippedAppsettings_HasTheSemanticSearchDefaults()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(path, optional: false).Build();

        var settings = configuration.GetSection(MemorySettings.SectionName).Get<MemorySettings>()!;
        settings.Validate();

        Assert.Equal("qwen3-embedding:0.6b", configuration["Memory:EmbeddingModel"]);
        Assert.Equal("5", configuration["Memory:EmbeddingTimeoutSeconds"]);
        Assert.Equal("6", configuration["Memory:RelevantItems"]);
        Assert.Equal("0.25", configuration["Memory:MinRelevance"]);
        Assert.Equal("qwen3-embedding:0.6b", settings.EmbeddingModel);
        Assert.Equal(5, settings.EmbeddingTimeoutSeconds);
        Assert.Equal(6, settings.RelevantItems);
        Assert.Equal(0.25, settings.MinRelevance);
    }

    [Theory]
    [InlineData("EmbeddingModel", " ")]
    [InlineData("EmbeddingTimeoutSeconds", "0")]
    [InlineData("EmbeddingTimeoutSeconds", "61")]
    [InlineData("RelevantItems", "-1")]
    [InlineData("RelevantItems", "51")]
    [InlineData("MinRelevance", "-0.1")]
    [InlineData("MinRelevance", "1.5")]
    public void AnInvalidSemanticSearchValue_Throws_NamingTheKey(string key, string value)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Memory:" + key] = value }).Build();
        var settings = configuration.GetSection(MemorySettings.SectionName).Get<MemorySettings>()!;

        var ex = Assert.Throws<InvalidOperationException>(settings.Validate);

        Assert.Contains("Memory:" + key, ex.Message, StringComparison.Ordinal);
    }
}
