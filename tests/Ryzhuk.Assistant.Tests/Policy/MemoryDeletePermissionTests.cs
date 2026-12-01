using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Policy;

/// <summary>PERMREAL1E2 (spec permessi-reali 4.2 row memory_delete, D6, D7): forgetting is archiving, so the toggle protects <see cref="MemoryService.Archive"/> and <see cref="MemoryService.ArchiveConfirmed"/> (and through them DELETE /working-memory/{id} and POST /memories/{id}/archive): no archive and no snapshot when denied.</summary>
public sealed class MemoryDeletePermissionTests : IDisposable
{
    private const string Sentinel = "SENTINEL-MEMORY-DEL-5d21f8";
    private const string Stamp = "2026-10-15T12:00:00.0000000+00:00";
    private const string ItemId = "mem-000000000002";
    private const string Capability = "memory_delete";
    private const string PinnedOffText = "Il permesso di cancellare dalla memoria è spento: riaccendilo in Permessi per dimenticare un ricordo."; // pinned, not read from the constant
    private static readonly ActionOrigin Owner = ChatRig.Owner;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-memory-delete-" + Guid.NewGuid().ToString("n"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        _disposables.ForEach(d => d.Dispose());
        TestDirectories.DeleteRecursive(_root);
    }

    /// <summary>Denies memory_delete when <see cref="DenyDelete"/> is set and records the risk class and scope the site declares.</summary>
    private sealed class RecordingPolicy : IPermissionPolicy
    {
        public volatile bool DenyDelete;

        public ConcurrentBag<(string Capability, RiskClass Risk, bool InScope)> Asked { get; } = [];

        public PolicyDecision CheckPermission(ActionOrigin origin, string capability, RiskClass riskClass, bool inScope)
        {
            Asked.Add((capability, riskClass, inScope));
            var deny = DenyDelete && capability == Capability;
            return (deny ? PolicyDecision.Deny(origin.Type, "test: permission off") : PolicyDecision.Allow(origin.Type, "test: allowed")) with { Capability = capability, RiskClass = riskClass };
        }
    }

    private static void Seed(MemoryStore store)
    {
        store.Insert(new MemoryItem("mem-000000000001", MemoryKinds.Preference, Sentinel + " regola", null, null, PreferenceClasses.Regola, "owner", Stamp, Stamp));
        store.Insert(new MemoryItem(ItemId, MemoryKinds.Decision, "La serra usa Postgres " + Sentinel, Sentinel + " motivo", null, null, "owner", Stamp, Stamp));
    }

    private (ChatRig Rig, RecordingPolicy Policy) NewRig(bool denyDelete)
    {
        var policy = new RecordingPolicy { DenyDelete = denyDelete };
        var rig = new ChatRig(permissions: audit => new PermissionCheck(policy, audit));
        _disposables.Add(rig);
        Seed(rig.MemoryStore);
        return (rig, policy);
    }

    /// <summary>A real engine behind the real <see cref="PermissionCheck"/> with the production default catalog (memory_delete on, scope *), plus a chat rig that asks it.</summary>
    private (ChatRig Rig, AssistantService Assistant, AuditLedger EngineAudit) NewEngineRig()
    {
        Directory.CreateDirectory(Path.Combine(_root, "engine"));
        var provider = new ServiceCollection().AddRyzhukAssistantCore(Path.Combine(_root, "engine")).AddRyzhukChat(new ConfigurationBuilder().Build()).AddSingleton<IExecutionSandbox>(new DeniedSandbox("memory delete test: no sandbox probe")).BuildServiceProvider();
        _disposables.Add(provider);
        var rig = new ChatRig(permissions: _ => provider.GetRequiredService<IPermissionCheck>());
        _disposables.Add(rig);
        Seed(rig.MemoryStore);
        return (rig, provider.GetRequiredService<AssistantService>(), provider.GetRequiredService<AuditLedger>());
    }

    private static void Patch(AssistantService assistant, ConfigPatch patch) => Assert.NotNull(assistant.PatchConfig(patch, Owner, "memory-delete-patch").UpdatedConfig);

    private static void SetMode(AssistantService assistant, AutonomyMode mode) { Patch(assistant, new ConfigPatch { AutonomyMode = mode }); Assert.Equal(mode, assistant.GetConfig().AutonomyMode); }

    private static void SetDelete(AssistantService assistant, PermissionToggle state) =>
        Patch(assistant, new ConfigPatch { Permissions = new Dictionary<string, PermissionEntry> { [Capability] = new() { State = state, Scope = ["memory"] } } });

    /// <summary>Every way to forget through <see cref="MemoryService"/>: the plain archive (DELETE /working-memory/{id}) and the confirmed one (POST /memories/{id}/archive).</summary>
    private static readonly IReadOnlyDictionary<string, Func<MemoryService, string, MemoryResult>> Forgets = new Dictionary<string, Func<MemoryService, string, MemoryResult>>
    {
        [nameof(MemoryService.Archive)] = (m, c) => m.Archive(ItemId, Owner, c),
        [nameof(MemoryService.ArchiveConfirmed)] = (m, c) => m.ArchiveConfirmed(ItemId, [ItemId], Owner, c),
    };

    public static TheoryData<string> ForgetNames() => [.. Forgets.Keys];

    private static string Dump(MemoryStore store) => JsonSerializer.Serialize(new { items = store.List(), item = store.GetIncludingArchived(ItemId), snapshots = store.ListSnapshots(), counts = store.CountByState(), archived = store.PageArchived(new MemoryArchiveQuery(50, null)).Items });

    private static List<AuditRecord> Denials(AuditLedger audit) => [.. audit.ReadAll().Where(r => r.Action == "permission.denied" && r.Capability == Capability)];

    [Theory]
    [MemberData(nameof(ForgetNames))]
    public void Archive_creates_no_archive_and_no_snapshot_when_memory_delete_off(string method)
    {
        var (rig, policy) = NewRig(denyDelete: true);
        var before = Dump(rig.MemoryStore);

        var result = Forgets[method](rig.Memory, "c-forget-" + method);

        Assert.True(result.Outcome == MemoryOutcome.Denied, $"{method}: outcome {result.Outcome} {result.Message}");
        Assert.Null(result.Item);
        Assert.Null(result.SnapshotId);
        Assert.Equal(before, Dump(rig.MemoryStore));
        Assert.Empty(rig.MemoryStore.ListSnapshots());
        Assert.Equal(MemoryStates.Active, rig.MemoryStore.GetIncludingArchived(ItemId)!.State);
        var denied = Denials(rig.Audit);
        Assert.True(denied.Count == 1, $"{method}: {denied.Count} permission.denied records for memory_delete");
        Assert.All(denied, r => { Assert.DoesNotContain(Sentinel, r.Detail + r.Reason, StringComparison.Ordinal); Assert.Contains("action=memory.archived", r.Detail, StringComparison.Ordinal); });
        Assert.Contains((Capability, RiskClass.G2ReversibleExperiment, true), policy.Asked); // G2, in scope (D7)
        Assert.Contains("è negato (test: permission off)", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentinel, result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Non_owner_never_reaches_the_check_and_concurrent_and_broken_audit_cases_stay_denied()
    {
        var (rig, policy) = NewRig(denyDelete: false);
        var untrusted = rig.Memory.Archive(ItemId, ChatRig.Untrusted, "c-untrusted");
        Assert.Equal(MemoryOutcome.Denied, untrusted.Outcome);
        Assert.Equal("Solo il titolare può modificare la memoria di lavoro.", untrusted.Message);
        Assert.DoesNotContain(policy.Asked, a => a.Capability == Capability);

        var (off, _) = NewRig(denyDelete: true);
        var before = Dump(off.MemoryStore);
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Run(() => off.Memory.Archive(ItemId, Owner, "c-par-" + i))));
        Assert.All(results, r => Assert.Equal(MemoryOutcome.Denied, r.Outcome));
        Assert.Equal(16, Denials(off.Audit).Count);
        Assert.Equal(MemoryOutcome.Denied, off.Memory.Archive("mem-\0\r\n" + Sentinel + "‮", Owner, "c-hostile\r\nforged").Outcome);
        Assert.DoesNotContain(off.Audit.ReadAll().Where(r => r.Action == "permission.denied"), r => r.Detail.Contains('\0') || r.Detail.Contains("forged", StringComparison.Ordinal));

        TestDirectories.ReplaceFileWithDirectory(off.Paths.AuditLogPath); // a broken ledger: the denial still holds
        Assert.Equal(MemoryOutcome.Denied, off.Memory.ArchiveConfirmed(ItemId, [ItemId], Owner, "c-no-audit").Outcome);
        Assert.Equal(before, Dump(off.MemoryStore));
    }

    [Fact]
    public void Archive_unchanged_when_on()
    {
        var (rig, assistant, _) = NewEngineRig();
        foreach (var mode in new[] { AutonomyMode.Manual, AutonomyMode.Supervised, AutonomyMode.Sandbox })
        {
            Patch(assistant, new ConfigPatch { AutonomyMode = mode });
            Assert.Equal(PermissionToggle.On, assistant.GetConfig().Permissions[Capability].State);
            var id = "mem-0000000000" + (int)mode + "0";
            rig.MemoryStore.Insert(new MemoryItem(id, MemoryKinds.Decision, $"{Sentinel} {mode}", null, null, null, "owner", Stamp, Stamp));

            var archived = mode == AutonomyMode.Supervised ? rig.Memory.ArchiveConfirmed(id, [id], Owner, "c-on-" + mode) : rig.Memory.Archive(id, Owner, "c-on-" + mode);

            Assert.True(archived.Outcome == MemoryOutcome.Ok, $"{mode}: {archived.Outcome} {archived.Message}");
            Assert.Equal(MemoryStates.Archived, archived.Item!.State);
            Assert.NotNull(archived.SnapshotId);
            Assert.True(rig.MemoryStore.HasSnapshot(archived.SnapshotId!));
            Assert.Equal(MemoryStates.Archived, rig.MemoryStore.GetIncludingArchived(id)!.State);
        }
    }

    [Fact]
    public void Archive_follows_mode_table()
    {
        var (rig, assistant, engineAudit) = NewEngineRig();
        var n = 0;
        MemoryResult Forget(string c)
        {
            var id = "mem-0000000001" + (n++).ToString("00");
            rig.MemoryStore.Insert(new MemoryItem(id, MemoryKinds.Decision, "tabella " + c, null, null, null, "owner", Stamp, Stamp));
            return rig.Memory.Archive(id, Owner, c);
        }

        foreach (var mode in new[] { AutonomyMode.Locked, AutonomyMode.SafeMode })
        {
            SetMode(assistant, mode);
            var denied = Forget("c-" + mode);
            Assert.Equal(MemoryOutcome.Denied, denied.Outcome);
            Assert.Contains("Dimenticare un ricordo è negato", denied.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("spento", denied.Message, StringComparison.Ordinal);
        }

        SetMode(assistant, AutonomyMode.Supervised);
        Assert.Equal(MemoryOutcome.Ok, Forget("c-supervised").Outcome);
        Assert.False(assistant.Start(Owner, "c-start").Conflict);
        Assert.False(assistant.Pause(Owner, "c-pause").Conflict);
        Assert.Equal(MemoryOutcome.Denied, Forget("c-paused").Outcome);
        Assert.False(assistant.Resume(Owner, "c-resume").Conflict);
        Assert.Equal(MemoryOutcome.Ok, Forget("c-running").Outcome);
        assistant.EngageEmergencyStop(Owner, "c-stop");
        var stopped = Forget("c-stopped");
        Assert.Equal(MemoryOutcome.Denied, stopped.Outcome);
        Assert.Null(stopped.SnapshotId);
        Assert.DoesNotContain(rig.MemoryStore.PageArchived(new MemoryArchiveQuery(50, null)).Items, i => i.Text == "tabella c-stopped");
        Assert.Contains(Denials(engineAudit), r => r.Capability == Capability);
    }

    [Fact]
    public void Off_text_is_pinned()
    {
        var (rig, assistant, engineAudit) = NewEngineRig();
        SetDelete(assistant, PermissionToggle.Off);

        var result = rig.Memory.Archive(ItemId, Owner, "c-off");

        Assert.Equal(PinnedOffText, MemoryDeleteGate.OffText);
        Assert.Equal(MemoryOutcome.Denied, result.Outcome);
        Assert.Equal(PinnedOffText, result.Message);
        Assert.Contains("spento", result.Message, StringComparison.Ordinal);
        Assert.Single(Denials(engineAudit));
        Assert.Equal(MemoryStates.Active, rig.MemoryStore.GetIncludingArchived(ItemId)!.State);
        Assert.Empty(rig.MemoryStore.ListSnapshots());
    }

    [Fact]
    public void Restoring_an_archived_snapshot_needs_memory_delete()
    {
        // M1 of the PERMREAL1E2 review: the undo copy of a restore keeps the archived state; restoring it archives the item again, which is forgetting.
        var (rig, policy) = NewRig(denyDelete: false);
        var forgotten = rig.Memory.Archive(ItemId, Owner, "c-forget");
        Assert.Equal(MemoryOutcome.Ok, forgotten.Outcome);
        var restored = rig.Memory.RestoreSnapshot(forgotten.SnapshotId!, Owner, "c-restore");
        Assert.Equal(MemoryOutcome.Ok, restored.Outcome);
        var undoId = restored.SnapshotId!;
        Assert.Equal(MemoryStates.Active, rig.MemoryStore.GetIncludingArchived(ItemId)!.State);
        Assert.Equal(MemoryStates.Archived, rig.MemoryStore.ListSnapshots().Single(s => s.Id == undoId).Item.State);
        policy.DenyDelete = true;
        var before = Dump(rig.MemoryStore);

        var denied = rig.Memory.RestoreSnapshot(undoId, Owner, "c-undo-off");

        Assert.True(denied.Outcome == MemoryOutcome.Denied, $"outcome {denied.Outcome} {denied.Message}");
        Assert.Null(denied.SnapshotId);
        Assert.Equal(before, Dump(rig.MemoryStore));
        Assert.Equal(MemoryStates.Active, rig.MemoryStore.GetIncludingArchived(ItemId)!.State);
        Assert.True(rig.MemoryStore.HasSnapshot(undoId));
        var records = Denials(rig.Audit);
        Assert.Single(records);
        Assert.All(records, r => Assert.Contains("action=memory.snapshot_restored", r.Detail, StringComparison.Ordinal));

        policy.DenyDelete = false;
        var allowed = rig.Memory.RestoreSnapshot(undoId, Owner, "c-undo-on");
        Assert.Equal(MemoryOutcome.Ok, allowed.Outcome);
        Assert.Equal(MemoryStates.Archived, rig.MemoryStore.GetIncludingArchived(ItemId)!.State);
    }

    [Fact]
    public void Restoring_an_active_snapshot_does_not_need_memory_delete()
    {
        var (rig, policy) = NewRig(denyDelete: false);
        var forgotten = rig.Memory.Archive(ItemId, Owner, "c-forget");
        policy.DenyDelete = true;

        var restored = rig.Memory.RestoreSnapshot(forgotten.SnapshotId!, Owner, "c-restore-off");

        Assert.Equal(MemoryOutcome.Ok, restored.Outcome);
        Assert.Equal(MemoryStates.Active, rig.MemoryStore.GetIncludingArchived(ItemId)!.State);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public async Task Delete_route_archives_nothing_when_memory_delete_off()
    {
        // L3 of the PERMREAL1E2 review: the route itself (real host, real engine and ledger) answers the denial and writes nothing.
        var dataRoot = Path.Combine(_root, "host");
        Directory.CreateDirectory(dataRoot);
        var app = AssistantApiHost.Build(args: [], dataRootOverride: dataRoot, portOverride: 0, configureServices: services =>
        {
            services.AddSingleton<Microsoft.Extensions.AI.IChatClient>(new FakeChatClient());
            services.AddSingleton<Microsoft.Extensions.AI.IEmbeddingGenerator<string, Microsoft.Extensions.AI.Embedding<float>>>(new Ryzhuk.Assistant.Tests.Memory.FakeEmbeddingGenerator());
        });
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>().Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.First();
            var token = app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Security.OwnerTokenStore>().EnsureToken();
            var memory = app.Services.GetRequiredService<MemoryService>();
            var store = app.Services.GetRequiredService<MemoryStore>();
            var item = memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "Decisione " + Sentinel, null, null, null), Owner, "c-create").Item!;
            SetDelete(app.Services.GetRequiredService<AssistantService>(), PermissionToggle.Off);
            var before = Dump(store);
            using var client = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(60) };
            using var request = new HttpRequestMessage(HttpMethod.Delete, "/v1/assistant/working-memory/" + item.Id);
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");

            using var response = await client.SendAsync(request);

            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == System.Net.HttpStatusCode.Forbidden, $"{(int)response.StatusCode} {body}");
            Assert.Contains("spento", body, StringComparison.Ordinal);
            Assert.DoesNotContain(Sentinel, body, StringComparison.Ordinal);
            Assert.Equal(before, Dump(store));
            Assert.Equal(MemoryStates.Active, store.GetIncludingArchived(item.Id)!.State);
            Assert.Empty(store.ListSnapshots());
            Assert.Single(Denials(app.Services.GetRequiredService<AuditLedger>()));
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Fact]
    public void Throwing_check_denies_and_archives_nothing()
    {
        var rig = new ChatRig(permissions: _ => new ThrowingCheck());
        _disposables.Add(rig);
        Seed(rig.MemoryStore);

        Assert.Equal(MemoryOutcome.Denied, rig.Memory.Archive(ItemId, Owner, "c-throw").Outcome);
        Assert.Equal(MemoryStates.Active, rig.MemoryStore.GetIncludingArchived(ItemId)!.State);
        Assert.Empty(rig.MemoryStore.ListSnapshots());
    }

    private sealed class ThrowingCheck : IPermissionCheck
    {
        public PermissionVerdict Check(ActionOrigin origin, string? capability, RiskClass riskClass, string action, string correlationId, bool inScope = true) =>
            throw new InvalidOperationException("check broke " + Sentinel);
    }
}
