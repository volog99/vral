using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;
using Ryzhuk.Assistant.Tests.OwnerRules;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>FEATM3B: the boost inside the real "Memoria" block (production default settings) and the read-only "at rest" proposal.</summary>
[Trait("Category", "Slow")]
public sealed class MemoryUsageRestTests : IDisposable
{
    private const string Sentinel = "SENTINEL-REST-71c0de";

    private readonly ChatRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private static string Ago(double days) => MemoryStore.Iso(DateTimeOffset.UtcNow.AddDays(-days));

    private static void SetCreated(AssistantDataPaths paths, string id, double days)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE memory_items SET created_at = $at WHERE id = $id";
        command.Parameters.AddWithValue("$at", Ago(days));
        command.Parameters.AddWithValue("$id", id);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static MemoryItem Decision(ChatRig rig, string text, double createdDaysAgo)
    {
        var item = rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, text, null, null, null), ChatRig.Owner, "corr-rest").Item!;
        SetCreated(rig.Paths, item.Id, createdDaysAgo);
        return item;
    }

    private (MemoryItem Pinned, MemoryItem Used10, MemoryItem Never100, MemoryItem Used120, MemoryItem New5) Seed()
    {
        var pinned = _rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Rispondi sempre in italiano", null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr-rest").Item!;
        SetCreated(_rig.Paths, pinned.Id, 400);
        var used10 = Decision(_rig, "Usata da poco", 200);
        var never100 = Decision(_rig, "Mai usata " + Sentinel, 100);
        var used120 = Decision(_rig, "Vecchia e lunga " + new string('x', 300), 300);
        var new5 = Decision(_rig, "Appena creata", 5);
        _rig.MemoryStore.RecordUsage([used10.Id], Ago(10));
        _rig.MemoryStore.RecordUsage([used120.Id], Ago(120));
        return (pinned, used10, never100, used120, new5);
    }

    [Fact]
    public async Task EmptyUsage_SameOrderAsPlainRanking_ViaService()
    {
        var items = new[] { "database fatture SQLite", "database clienti SQLite", "report mensile fatture", "calendario riunioni" }
            .Select(t => _rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, t, null, null, null), ChatRig.Owner, "corr-rest").Item!).ToList();
        const string Query = "database fatture SQLite";
        var ranker = new MemoryRanker(_rig.MemoryStore, HashingMemoryEmbedder.Instance);
        var plain = (await ranker.RankAsync(Query, items, CancellationToken.None)).Items.Where(s => s.Score >= _rig.MemorySettings.MinRelevance).Take(_rig.MemorySettings.RelevantItems).Select(s => s.Item.Id).ToList();
        Assert.NotEmpty(plain);
        Assert.Empty(_rig.MemoryStore.ListUsage(10));

        var block = await _rig.Memory.BuildPromptBlockWithIdsAsync(Query, CancellationToken.None);

        Assert.Equal(plain, block.ItemIds);
    }

    [Fact]
    public async Task Boost_ReordersTheRealBlock_WithProductionDefaults()
    {
        Assert.Equal((6, 0.25), (new MemorySettings().RelevantItems, new MemorySettings().MinRelevance));
        const string At = "2026-01-01T00:00:00.0000000+00:00";
        foreach (var id in new[] { "mem-aaaaaaaaaaaa", "mem-bbbbbbbbbbbb" })
        {
            _rig.MemoryStore.Insert(new MemoryItem(id, MemoryKinds.Decision, "database fatture SQLite", null, null, null, "owner", At, At));
        }

        var plain = await _rig.Memory.BuildPromptBlockWithIdsAsync("database fatture SQLite", CancellationToken.None);
        Assert.Equal(["mem-aaaaaaaaaaaa", "mem-bbbbbbbbbbbb"], plain.ItemIds); // equal cosine: the id breaks the tie
        _rig.MemoryStore.RecordUsage(["mem-bbbbbbbbbbbb"], Ago(1));

        var boosted = await _rig.Memory.BuildPromptBlockWithIdsAsync("database fatture SQLite", CancellationToken.None);

        Assert.Equal(["mem-bbbbbbbbbbbb", "mem-aaaaaaaaaaaa"], boosted.ItemIds);
    }

    [Fact]
    public async Task Service_DiscoveryUsesFullUsageTable()
    {
        Assert.Equal((6, 0.25), (new MemorySettings().RelevantItems, new MemorySettings().MinRelevance));
        const string At = "2026-01-01T00:00:00.0000000+00:00";
        const string Query = "database fatture SQLite";
        var pushed = new[] { "mem-a00000000001", "mem-a00000000002", "mem-a00000000003", "mem-a00000000004" };
        foreach (var id in pushed.Append("mem-b00000000001"))
        {
            _rig.MemoryStore.Insert(new MemoryItem(id, MemoryKinds.Decision, Query, null, null, null, "owner", At, At));
        }

        foreach (var id in new[] { "mem-c00000000001", "mem-c00000000002" })
        {
            _rig.MemoryStore.Insert(new MemoryItem(id, MemoryKinds.Decision, "database fatture", null, null, null, "owner", At, At));
        }

        _rig.MemoryStore.RecordUsage(pushed, Ago(1));
        _rig.MemoryStore.RecordUsage(["mem-b00000000001"], Ago(60));
        var ranking = (await new MemoryRanker(_rig.MemoryStore, HashingMemoryEmbedder.Instance).RankAsync(Query, _rig.MemoryStore.List(), CancellationToken.None)).Items;
        Assert.All(ranking.Where(s => s.Item.Id.StartsWith("mem-c", StringComparison.Ordinal)), s => Assert.True(s.Score >= _rig.MemorySettings.MinRelevance && s.Score < 1, $"score {s.Score}"));

        var block = await _rig.Memory.BuildPromptBlockWithIdsAsync(Query, CancellationToken.None);

        Assert.DoesNotContain("mem-b00000000001", block.ItemIds);
        Assert.Equal(["mem-c00000000001", "mem-c00000000002"], block.ItemIds.Where(i => i.StartsWith("mem-c", StringComparison.Ordinal)));
        Assert.Equal(6, block.ItemIds.Count);
    }

    [Fact]
    public async Task UsageReadFails_NoBoostBlockStillBuilt()
    {
        var item = Decision(_rig, "database fatture SQLite", 1);
        var expected = await _rig.Memory.BuildPromptBlockWithIdsAsync("database fatture SQLite", CancellationToken.None);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE memory_usage";
            drop.ExecuteNonQuery();
        }

        var block = await _rig.Memory.BuildPromptBlockWithIdsAsync("database fatture SQLite", CancellationToken.None);

        Assert.Equal(expected.Text, block.Text);
        Assert.Equal([item.Id], block.ItemIds);
    }

    [Fact]
    public void RestProposal_ListsOnlyUnpinnedUnusedFor90Days()
    {
        var seeded = Seed();

        var result = _rig.Memory.RestProposal(ChatRig.Owner, "corr-rest");

        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        Assert.Equal([seeded.Used120.Id, seeded.Never100.Id], result.Items!.Select(i => i.Id));
        Assert.All(result.Items!, i => Assert.True(i.Text.Length <= MemoryUsageRules.RestTextChars, $"text length {i.Text.Length}"));
        Assert.True(result.Items![0].LastUsedAt is { Length: > 0 });
        Assert.Null(result.Items![1].LastUsedAt);
        Assert.Equal("DELETE /v1/assistant/working-memory/" + seeded.Used120.Id, result.Items![0].ArchiveRoute);
    }

    [Fact]
    public void RestProposal_SkipsArchivedAndInvalidatedItems()
    {
        var seeded = Seed();
        var archived = Decision(_rig, "Archiviata", 200);
        var invalidated = Decision(_rig, "Invalidata", 200);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Archive(archived.Id, ChatRig.Owner, "corr-rest").Outcome);
        Assert.NotNull(_rig.MemoryStore.Invalidate(invalidated.Id, Ago(1), "owner"));

        var ids = _rig.Memory.RestProposal(ChatRig.Owner, "corr-rest").Items!.Select(i => i.Id).ToList();

        Assert.Equal([seeded.Used120.Id, seeded.Never100.Id], ids);
    }

    [Fact]
    public void RestProposal_ListsUntrustedRuleAndPlainPreference_NotThePinnedRule()
    {
        var seeded = Seed();
        var at = Ago(200);
        _rig.MemoryStore.Insert(new MemoryItem("mem-dddddddddddd", MemoryKinds.Preference, "Regola da pagina esterna", null, null, PreferenceClasses.Regola, "web" + MemoryTrust.UntrustedSuffix, at, at));
        var plain = _rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Preferisco il tè", null, null, PreferenceClasses.Preferenza), ChatRig.Owner, "corr-rest").Item!;
        SetCreated(_rig.Paths, plain.Id, 150);

        var ids = _rig.Memory.RestProposal(ChatRig.Owner, "corr-rest").Items!.Select(i => i.Id).ToList();

        Assert.Equal(["mem-dddddddddddd", plain.Id, seeded.Used120.Id, seeded.Never100.Id], ids);
        Assert.DoesNotContain(seeded.Pinned.Id, ids);
    }

    [Fact]
    public void RestProposal_CapsAtTheProposalMax()
    {
        for (var i = 0; i < MemoryUsageRules.RestProposalMax + 5; i++)
        {
            Decision(_rig, "Vecchia " + i, 200);
        }

        Assert.Equal(MemoryUsageRules.RestProposalMax, _rig.Memory.RestProposal(ChatRig.Owner, "corr-rest").Items!.Count);
    }

    [Fact]
    public void RestProposal_HasNoSideEffect()
    {
        Seed();
        var itemsBefore = _rig.MemoryStore.List();
        var usageBefore = _rig.MemoryStore.ListUsage(200);

        _rig.Memory.RestProposal(ChatRig.Owner, "corr-rest");

        Assert.Equal(itemsBefore, _rig.MemoryStore.List());
        Assert.Equal(usageBefore, _rig.MemoryStore.ListUsage(200));
    }

    [Fact]
    public void RestProposal_DeniedAudit_HasNoItemText()
    {
        Seed();

        var result = _rig.Memory.RestProposal(ChatRig.Untrusted, "corr-rest");

        Assert.Equal(MemoryOutcome.Denied, result.Outcome);
        Assert.Null(result.Items);
        var records = _rig.Audit.ReadAll().Where(r => r.Action.StartsWith("memory.rest_proposal", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(records);
        Assert.All(records, r => Assert.DoesNotContain(Sentinel, r.Detail ?? "", StringComparison.Ordinal));
        Assert.DoesNotContain(Sentinel, string.Concat(_rig.Audit.ReadAll().Select(r => r.Detail)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RestProposalEndpoint_OwnerOnly()
    {
        var dataRoot = Path.Combine(Path.GetTempPath(), "rz-rest-api-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dataRoot);
        try
        {
            await using var host = await OwnerApiHost.StartAsync(dataRoot);
            var at = DateTimeOffset.UtcNow.AddDays(-100).ToString("O");
            host.Services.GetRequiredService<MemoryStore>().Insert(new MemoryItem("mem-cccccccccccc", MemoryKinds.Decision, "Decisione ferma " + Sentinel, null, null, null, "owner", at, at));
            const string Route = "/v1/assistant/memory/rest-proposal";

            var (status, body) = await host.CallAsync(HttpMethod.Get, Route);
            Assert.Equal(200, status);
            var entry = body.GetProperty("items")[0];
            Assert.Equal("mem-cccccccccccc", entry.GetProperty("id").GetString());
            Assert.Contains(Sentinel, entry.GetProperty("text").GetString(), StringComparison.Ordinal);
            Assert.Equal(System.Text.Json.JsonValueKind.Null, entry.GetProperty("last_used_at").ValueKind);
            Assert.Equal("DELETE /v1/assistant/working-memory/mem-cccccccccccc", entry.GetProperty("archive_route").GetString());

            using var denied = await host.SendAsync(host.Request(HttpMethod.Get, Route, origin: "untrusted_content"));
            var raw = await denied.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.DoesNotContain(Sentinel, raw, StringComparison.Ordinal);
            using var noBearer = await host.SendAsync(host.Request(HttpMethod.Get, Route, bearer: false));
            Assert.Equal(HttpStatusCode.Unauthorized, noBearer.StatusCode);
        }
        finally
        {
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(dataRoot + "-work");
        }
    }
}
