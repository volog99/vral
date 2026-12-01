using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.OwnerRequests;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Policy;

/// <summary>PERMREAL1E (spec permessi-reali 4.2 row memory_write, D6, M1 of the PERMREAL1D review): the toggle protects every public write of <see cref="MemoryService"/>, the two sinks and the learning from chat.</summary>
public sealed class MemoryWritePermissionTests : IDisposable
{
    private const string Sentinel = "SENTINEL-MEMORY-7c3a91";
    private const string Stamp = "2026-10-15T12:00:00.0000000+00:00";
    private const string DecisionId = "mem-000000000002";
    private const string UntrustedId = "mem-000000000004";
    private const string Capability = "memory_write";
    private const string LearnText = "Ricorda che il venerdì non lavoro";
    private const string PinnedOffNotice = "Non sto imparando da questa conversazione perché il permesso “Scrivere in memoria” è spento. Puoi riaccenderlo in Permessi."; // pinned, not read from the constant
    private const string PinnedOffText = "Il permesso di scrittura in memoria è spento: riaccendilo in Permessi per modificare la memoria.";
    private static readonly ActionOrigin Owner = ChatRig.Owner;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-memory-write-" + Guid.NewGuid().ToString("n"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        _disposables.ForEach(d => d.Dispose());
        TestDirectories.DeleteRecursive(_root);
    }

    /// <summary>Denies the capabilities in <see cref="Denied"/>; after <see cref="WriteChecksLeft"/> allowed memory_write checks it denies memory_write too (a toggle flipped mid-operation).</summary>
    private sealed class CapPolicy : IPermissionPolicy
    {
        public ConcurrentDictionary<string, bool> Denied { get; } = new();

        public int WriteChecksLeft = int.MaxValue;

        public ConcurrentBag<string> Asked { get; } = [];

        public PolicyDecision CheckPermission(ActionOrigin origin, string capability, RiskClass riskClass, bool inScope)
        {
            Asked.Add(capability);
            var deny = Denied.ContainsKey(capability) || (capability == Capability && Interlocked.Decrement(ref WriteChecksLeft) < 0);
            return (deny ? PolicyDecision.Deny(origin.Type, "test: permission off") : PolicyDecision.Allow(origin.Type, "test: allowed")) with { Capability = capability, RiskClass = riskClass };
        }
    }

    private static void Seed(MemoryStore store)
    {
        store.Insert(new MemoryItem("mem-000000000001", MemoryKinds.Preference, Sentinel + " regola", null, null, PreferenceClasses.Regola, "owner", Stamp, Stamp));
        store.Insert(new MemoryItem(DecisionId, MemoryKinds.Decision, "La serra usa Postgres " + Sentinel, Sentinel + " motivo", null, null, "owner", Stamp, Stamp));
        store.Insert(new MemoryItem(UntrustedId, MemoryKinds.Preference, Sentinel + " da una pagina", null, null, PreferenceClasses.Ipotesi, MemoryTrust.Tag("chat:c1"), Stamp, Stamp));
    }

    private (ChatRig Rig, CapPolicy Policy) NewRig(params string[] denied)
    {
        var policy = new CapPolicy();
        foreach (var d in denied)
        {
            policy.Denied[d] = true;
        }

        var rig = new ChatRig(configureMemory: m => { m.MinRelevance = 0; m.RelevantItems = 6; }, permissions: audit => new PermissionCheck(policy, audit));
        _disposables.Add(rig);
        Seed(rig.MemoryStore);
        return (rig, policy);
    }

    /// <summary>A real engine behind the real <see cref="PermissionCheck"/> with the production default catalog (memory_write on, scope *), plus a chat rig that asks it.</summary>
    private (ChatRig Rig, AssistantService Assistant, AuditLedger EngineAudit, ServiceProvider Provider) NewEngineRig()
    {
        Directory.CreateDirectory(Path.Combine(_root, "engine"));
        var provider = new ServiceCollection().AddRyzhukAssistantCore(Path.Combine(_root, "engine")).AddRyzhukChat(new ConfigurationBuilder().Build()).AddSingleton<IExecutionSandbox>(new DeniedSandbox("memory write test: no sandbox probe")).BuildServiceProvider();
        _disposables.Add(provider);
        var rig = new ChatRig(configureMemory: m => m.MinRelevance = 0, permissions: _ => provider.GetRequiredService<IPermissionCheck>());
        _disposables.Add(rig);
        Seed(rig.MemoryStore);
        return (rig, provider.GetRequiredService<AssistantService>(), provider.GetRequiredService<AuditLedger>(), provider);
    }

    private static void Patch(AssistantService assistant, ConfigPatch patch) => Assert.NotNull(assistant.PatchConfig(patch, Owner, "memory-write-patch").UpdatedConfig);

    private static void SetWrite(AssistantService assistant, PermissionToggle state) =>
        Patch(assistant, new ConfigPatch { Permissions = new Dictionary<string, PermissionEntry> { [Capability] = new() { State = state, Scope = ["memory"] } } });

    private static Task<object> T(object result) => Task.FromResult(result);

    /// <summary>Every public write of <see cref="MemoryService"/> under memory_write, with a valid call for the owner.</summary>
    private static readonly IReadOnlyDictionary<string, Func<MemoryService, Task<object>>> Writes = new Dictionary<string, Func<MemoryService, Task<object>>>
    {
        [nameof(MemoryService.Create)] = m => T(m.Create(new MemoryCreateRequest(MemoryKinds.Decision, Sentinel + " nuova", null, null, null), Owner, "c-create")),
        [nameof(MemoryService.Update)] = m => T(m.Update(DecisionId, new MemoryPatchRequest(Sentinel + " nuovo", null, null), Owner, "c-update")),
        [nameof(MemoryService.Promote)] = m => T(m.Promote(UntrustedId, PreferenceClasses.Regola, Owner, "c-promote")),
        [nameof(MemoryService.RestoreSnapshot)] = m => T(m.RestoreSnapshot("snap-000000000001", Owner, "c-restore-snap")),
        [nameof(MemoryService.RestoreArchived)] = m => T(m.RestoreArchived(DecisionId, Owner, "c-restore-arch")),
        [nameof(MemoryService.Invalidate)] = m => T(m.Invalidate(DecisionId, Owner, "c-invalidate")),
        [nameof(MemoryService.RecordConfirmedProposal)] = m => { m.RecordConfirmedProposal(new ChatProposal("prop-1", "conv-w", Sentinel + " proposta", [], "confirmed", null, Stamp, Stamp), Owner, "c-proposal"); return T("void"); },
        [nameof(MemoryService.SummarizeAsync)] = async m => await m.SummarizeAsync("conv-w", Owner, "c-summarize", CancellationToken.None),
        [nameof(MemoryService.LearnFromOwnerMessage)] = m => T(m.LearnFromOwnerMessage(LearnText, Owner, "conv-w", "c-learn")),
        [nameof(MemoryService.LearnFromOwnerMessageChecked)] = m => T(m.LearnFromOwnerMessageChecked(LearnText, Owner, "conv-w", "c-learn2")),
        [nameof(MemoryService.RecordDecisionFromSink)] = m => T(m.RecordDecisionFromSink(Sentinel + " sink", "motivo", MemoryTrust.Tag("owner-request:r1"))),
    };

    /// <summary>Public methods that are not a memory_write write: forgetting is memory_delete (PERMREAL1E2), the rest are reads (PERMREAL1D) or pure helpers.</summary>
    private static readonly string[] NotWrites =
    [
        nameof(MemoryService.Archive), nameof(MemoryService.ArchiveConfirmed), nameof(MemoryService.RestProposal), nameof(MemoryService.List), nameof(MemoryService.ListRecords), nameof(MemoryService.ListArchived),
        nameof(MemoryService.Status), nameof(MemoryService.Usage), nameof(MemoryService.ListSnapshots), nameof(MemoryService.History), nameof(MemoryService.GetRecord),
        nameof(MemoryService.SearchRecordsAsync), nameof(MemoryService.Galaxy), nameof(MemoryService.Versions), nameof(MemoryService.SearchAsync), nameof(MemoryService.BuildPromptBlock),
        nameof(MemoryService.BuildPromptBlockAsync), nameof(MemoryService.BuildPromptBlockWithIdsAsync), nameof(MemoryService.ContainsUnverified), nameof(MemoryService.SplitUnverified),
    ];

    public static TheoryData<string> WriteNames() => [.. Writes.Keys];

    [Fact]
    public void Every_public_write_method_is_covered()
    {
        var methods = typeof(MemoryService).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(m => !m.IsSpecialName).Select(m => m.Name).Distinct(StringComparer.Ordinal).ToList();
        var unclassified = methods.Where(n => !Writes.ContainsKey(n) && !NotWrites.Contains(n, StringComparer.Ordinal)).ToList();
        var stale = Writes.Keys.Concat(NotWrites).Where(n => !methods.Contains(n, StringComparer.Ordinal)).ToList();

        Assert.True(unclassified.Count == 0, "public MemoryService methods neither a covered write nor a listed non-write (add a Writes row or a NotWrites entry): " + string.Join(", ", unclassified));
        Assert.True(stale.Count == 0, "listed methods that no longer exist: " + string.Join(", ", stale));
    }

    private static string Dump(MemoryStore store) => JsonSerializer.Serialize(new { items = store.List(), decision = store.GetIncludingArchived(DecisionId), snapshots = store.ListSnapshots(), counts = store.CountByState(), usage = store.ListUsage(50) });

    private static string Render(object result) => result as string ?? JsonSerializer.Serialize(result, result.GetType());

    [Theory]
    [MemberData(nameof(WriteNames))]
    public async Task Every_public_write_leaves_db_unchanged_when_memory_write_off(string method)
    {
        var (rig, policy) = NewRig(Capability);
        await rig.SendAsync("Che database usa la serra?", "conv-w", ChatRig.Owner); // a conversation to summarize; its own learning check is denied too
        var before = Dump(rig.MemoryStore);
        var auditBefore = rig.Audit.ReadAll().Count(r => r.Action == "permission.denied" && r.Capability == Capability);

        var result = await Writes[method](rig.Memory);

        Assert.Equal(before, Dump(rig.MemoryStore));
        Assert.Empty(rig.MemoryStore.ListSnapshots());
        Assert.DoesNotContain(rig.Memory.History(DecisionId, Owner, "c-h").Entries ?? [], e => e.Text.Contains("nuovo", StringComparison.Ordinal));
        switch (result)
        {
            case MemoryResult r:
                Assert.Equal(MemoryOutcome.Denied, r.Outcome);
                Assert.Null(r.Item);
                Assert.Equal("La scrittura in memoria è negata (test: permission off): riaccendere il permesso non basta, rimuovi la causa.", r.Message);
                break;
            case bool stored:
                Assert.False(stored);
                break;
            case LearnOutcome learn:
                Assert.Empty(learn.Learned);
                Assert.NotNull(learn.Denied);
                break;
            case IReadOnlyList<string> learned:
                Assert.Empty(learned);
                break;
        }

        var denied = rig.Audit.ReadAll().Where(r => r.Action == "permission.denied" && r.Capability == Capability).ToList();
        Assert.True(denied.Count > auditBefore, $"{method}: no new permission.denied audit record");
        Assert.All(denied, r => { Assert.DoesNotContain(Sentinel, r.Detail + r.Reason, StringComparison.Ordinal); Assert.Contains("action=memory.", r.Detail, StringComparison.Ordinal); });
        Assert.Contains(Capability, policy.Asked);
    }

    [Fact]
    public async Task Non_owner_never_reaches_the_check_and_throwing_check_unaudited_and_concurrent_writes_stay_denied()
    {
        var (rig, policy) = NewRig();
        var untrusted = rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "x", null, null, null), ChatRig.Untrusted, "c-untrusted");
        Assert.Equal(MemoryOutcome.Denied, untrusted.Outcome);
        Assert.Equal("Solo il titolare può modificare la memoria di lavoro.", untrusted.Message);
        Assert.Empty(policy.Asked);

        var (off, _) = NewRig(Capability);
        var before = Dump(off.MemoryStore);
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Run(() => off.Memory.Invalidate(DecisionId, Owner, "c-par-" + i))));
        Assert.All(results, r => Assert.Equal(MemoryOutcome.Denied, r.Outcome));
        Assert.Equal(16, off.Audit.ReadAll().Count(r => r.Action == "permission.denied" && r.Capability == Capability));
        Assert.Equal(MemoryOutcome.Denied, off.Memory.Update("mem-\0\r\n" + Sentinel + "‮", new MemoryPatchRequest("y", null, null), Owner, "c-hostile\r\nforged").Outcome);
        Assert.DoesNotContain(off.Audit.ReadAll().Where(r => r.Action == "permission.denied"), r => r.Detail.Contains('\0') || r.Detail.Contains("forged", StringComparison.Ordinal));

        TestDirectories.ReplaceFileWithDirectory(off.Paths.AuditLogPath); // a broken ledger: the denial still holds
        Assert.Equal(MemoryOutcome.Denied, off.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "z", null, null, null), Owner, "c-no-audit").Outcome);
        Assert.Equal(before, Dump(off.MemoryStore));

        var throwing = new ChatRig(permissions: _ => new ThrowingCheck());
        _disposables.Add(throwing);
        Assert.Equal(MemoryOutcome.Denied, throwing.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "z", null, null, null), Owner, "c-throw").Outcome);
        Assert.Empty(throwing.MemoryStore.List());
    }

    private sealed class ThrowingCheck : IPermissionCheck
    {
        public PermissionVerdict Check(ActionOrigin origin, string? capability, RiskClass riskClass, string action, string correlationId, bool inScope = true) =>
            throw new InvalidOperationException("check broke " + Sentinel);
    }

    [Fact]
    public async Task Summary_is_not_stored_when_the_permission_goes_off_during_the_model_call()
    {
        var (rig, policy) = NewRig();
        var conversation = (await rig.SendAsync("Che database usa la serra?")).Response!.ConversationId;
        var before = Dump(rig.MemoryStore);
        policy.WriteChecksLeft = 1; // the first check (before the model call) allows, the one right before the write denies

        var result = await rig.Memory.SummarizeAsync(conversation, Owner, "c-late", CancellationToken.None);

        Assert.Equal(MemoryOutcome.Denied, result.Outcome);
        Assert.Equal(before, Dump(rig.MemoryStore));
        Assert.Contains(rig.Audit.ReadAll(), r => r.Action == "permission.denied" && r.Capability == Capability);
    }

    [Fact]
    public void Sinks_write_nothing_when_memory_write_off()
    {
        var (_, assistant, engineAudit, provider) = NewEngineRig();
        var store = provider.GetRequiredService<MemoryStore>();
        var requests = provider.GetRequiredService<IRequestMemorySink>();
        var lessons = provider.GetRequiredService<IExperimentLessonSink>();
        Assert.IsType<MemoryStoreRequestSink>(requests);
        Assert.IsType<StoreExperimentLessonSink>(lessons);

        requests.RecordDecision("risposta uno", "motivo", MemoryTrust.Tag("owner-request:r1"));
        lessons.RecordDecision("lezione uno", "motivo", MemoryTrust.Tag("experiment:e1"));
        Assert.Equal(2, store.List(MemoryKinds.Decision).Count); // on: both written as before

        SetWrite(assistant, PermissionToggle.Off);
        var before = Dump(store);
        requests.RecordDecision("risposta due", "motivo", MemoryTrust.Tag("owner-request:r2"));
        lessons.RecordDecision("lezione due", "motivo", MemoryTrust.Tag("experiment:e2"));

        Assert.Equal(before, Dump(store));
        Assert.Equal(2, engineAudit.ReadAll().Count(r => r.Action == "permission.denied" && r.Capability == Capability && r.Detail.Contains("action=memory.decision_recorded", StringComparison.Ordinal)));
    }

    private static string? Reply(ChatResult r) => r.Response?.Reply;

    [Fact]
    public async Task Learning_notice_once_per_conversation()
    {
        var (rig, assistant, engineAudit, _) = NewEngineRig();
        SetWrite(assistant, PermissionToggle.Off);

        var first = await rig.SendAsync(LearnText);
        var conversation = first.Response!.ConversationId;
        var second = await rig.SendAsync("Ricorda che il sabato riposo", conversation);

        Assert.Equal(1, Reply(first)!.Split(PinnedOffNotice).Length - 1);
        Assert.DoesNotContain("Non sto imparando", Reply(second)!, StringComparison.Ordinal);
        Assert.Equal(2, engineAudit.ReadAll().Count(r => r.Action == "permission.denied" && r.Capability == Capability && r.Detail.Contains("action=memory.learned", StringComparison.Ordinal)));
        Assert.DoesNotContain(rig.MemoryStore.List(MemoryKinds.Preference), p => p.Source?.StartsWith(MemoryService.LearnedSourcePrefix, StringComparison.Ordinal) == true);
        Assert.Equal(PinnedOffNotice, MemoryWriteGate.LearningOffNotice);
    }

    [Fact]
    public async Task Learning_notice_again_in_new_conversation()
    {
        var (rig, assistant, _, _) = NewEngineRig();
        SetWrite(assistant, PermissionToggle.Off);

        var first = await rig.SendAsync(LearnText);
        var other = await rig.SendAsync(LearnText); // no conversation id: a new conversation
        var again = await rig.SendAsync(LearnText, other.Response!.ConversationId);

        Assert.NotEqual(first.Response!.ConversationId, other.Response!.ConversationId);
        Assert.Contains(PinnedOffNotice, Reply(first)!, StringComparison.Ordinal);
        Assert.Contains(PinnedOffNotice, Reply(other)!, StringComparison.Ordinal);
        Assert.DoesNotContain(PinnedOffNotice, Reply(again)!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Learning_notice_not_repeated_after_toggle()
    {
        var (rig, assistant, _, _) = NewEngineRig();
        SetWrite(assistant, PermissionToggle.Off);
        var first = await rig.SendAsync(LearnText);
        var conversation = first.Response!.ConversationId;

        SetWrite(assistant, PermissionToggle.On);
        var learning = await rig.SendAsync("Ricorda che il sabato riposo", conversation);
        SetWrite(assistant, PermissionToggle.Off);
        var off = await rig.SendAsync("Ricorda che la domenica studio", conversation);

        Assert.Contains(PinnedOffNotice, Reply(first)!, StringComparison.Ordinal);
        Assert.Contains("Ho annotato come ipotesi", Reply(learning)!, StringComparison.Ordinal);
        Assert.DoesNotContain("Non sto imparando", Reply(off)!, StringComparison.Ordinal);
        Assert.Single(rig.MemoryStore.List(MemoryKinds.Preference), p => p.Source?.StartsWith(MemoryService.LearnedSourcePrefix, StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task Off_notice_still_shown_after_a_mode_notice()
    {
        var (rig, assistant, _, _) = NewEngineRig();
        void SetMode(AutonomyMode mode) { Patch(assistant, new ConfigPatch { AutonomyMode = mode }); Assert.Equal(mode, assistant.GetConfig().AutonomyMode); }

        SetMode(AutonomyMode.SafeMode);
        var first = await rig.SendAsync(LearnText);
        var conversation = first.Response!.ConversationId;
        var again = await rig.SendAsync("Ricorda che il sabato riposo", conversation);
        SetMode(AutonomyMode.Supervised);
        SetWrite(assistant, PermissionToggle.Off);
        var off = await rig.SendAsync("Ricorda che la domenica studio", conversation);
        var offAgain = await rig.SendAsync("Ricorda che il lunedì corro", conversation);

        Assert.Contains("la scrittura in memoria è negata", Reply(first)!, StringComparison.Ordinal); // the mode notice
        Assert.DoesNotContain("Non sto imparando", Reply(again)!, StringComparison.Ordinal); // mode notice at most once per conversation
        Assert.Equal(1, Reply(off)!.Split(PinnedOffNotice).Length - 1); // the exact D6 sentence still comes, once
        Assert.DoesNotContain("Non sto imparando", Reply(offAgain)!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Summarize_response_has_no_text_when_memory_read_off()
    {
        var (rig, _) = NewRig("memory_read");
        var conversation = (await rig.SendAsync("Che database usa la serra?")).Response!.ConversationId;
        rig.Client.EnqueueSummary(JsonSerializer.Serialize(new { summary = Sentinel + " riassunto dei backup", resume_point = Sentinel + " riparti da qui" }));

        var summarized = await rig.Memory.SummarizeAsync(conversation, Owner, "c-sum-read-off", CancellationToken.None);

        Assert.True(summarized.Outcome == MemoryOutcome.Ok, $"outcome {summarized.Outcome} {summarized.Message}");
        Assert.True(string.IsNullOrEmpty(summarized.Item!.Id) is false && string.IsNullOrEmpty(summarized.Item.Text) && summarized.Item.Reason is null && summarized.Item.Source is null, "summary text still in the answer");
        Assert.DoesNotContain(Sentinel, Render(summarized), StringComparison.Ordinal);
        Assert.Contains(Sentinel, rig.MemoryStore.LatestSummary()?.Text ?? "", StringComparison.Ordinal); // not vacuous: the summary really was stored
    }

    [Fact]
    public async Task Writes_unchanged_when_on()
    {
        var (rig, assistant, _, _) = NewEngineRig();
        foreach (var mode in new[] { AutonomyMode.Manual, AutonomyMode.Supervised, AutonomyMode.Sandbox })
        {
            Patch(assistant, new ConfigPatch { AutonomyMode = mode });
            Assert.Equal(PermissionToggle.On, assistant.GetConfig().Permissions[Capability].State);
            var text = $"{Sentinel} {mode}";

            var created = rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, text, null, null, null), Owner, "c-on-" + mode);
            var updated = rig.Memory.Update(DecisionId, new MemoryPatchRequest(text + " nuovo", null, null), Owner, "c-on-up-" + mode);

            Assert.Equal(MemoryOutcome.Ok, created.Outcome);
            Assert.Equal(text, created.Item!.Text);
            Assert.Equal(MemoryOutcome.Ok, updated.Outcome);
            Assert.NotNull(updated.SnapshotId);
            Assert.Equal(text + " nuovo", rig.MemoryStore.Get(DecisionId)!.Text);
        }

        Assert.True((await Writes[nameof(MemoryService.SummarizeAsync)](rig.Memory)) is MemoryResult { Outcome: not MemoryOutcome.Denied });
    }

    [Fact]
    public void Writes_follow_mode_table()
    {
        var (rig, assistant, engineAudit, _) = NewEngineRig();
        MemoryResult Make(string c) => rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "tabella " + c, null, null, null), Owner, c);
        void SetMode(AutonomyMode mode) { Patch(assistant, new ConfigPatch { AutonomyMode = mode }); Assert.Equal(mode, assistant.GetConfig().AutonomyMode); }

        foreach (var mode in new[] { AutonomyMode.Locked, AutonomyMode.SafeMode })
        {
            SetMode(mode);
            var denied = Make("c-" + mode);
            Assert.Equal(MemoryOutcome.Denied, denied.Outcome);
            Assert.Contains("La scrittura in memoria è negata", denied.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("spento", denied.Message, StringComparison.Ordinal);
            Assert.NotNull(rig.Memory.LearnFromOwnerMessageChecked(LearnText, Owner, "conv-m", "c-learn-" + mode).Denied);
        }

        SetMode(AutonomyMode.Supervised);
        Assert.Equal(MemoryOutcome.Ok, Make("c-supervised").Outcome);
        Assert.False(assistant.Start(Owner, "c-start").Conflict);
        Assert.False(assistant.Pause(Owner, "c-pause").Conflict);
        Assert.Equal(MemoryOutcome.Denied, Make("c-paused").Outcome);
        Assert.False(assistant.Resume(Owner, "c-resume").Conflict);
        Assert.Equal(MemoryOutcome.Ok, Make("c-running").Outcome);
        assistant.EngageEmergencyStop(Owner, "c-stop");
        Assert.Equal(MemoryOutcome.Denied, Make("c-stopped").Outcome);
        Assert.DoesNotContain(rig.MemoryStore.List(), i => i.Text == "tabella c-stopped");
        Assert.Contains(engineAudit.ReadAll(), r => r.Action == "permission.denied" && r.Capability == Capability);

        var (_, assistant2, _, _) = NewEngineRig();
        SetWrite(assistant2, PermissionToggle.Off);
        Assert.Equal(PinnedOffText, MemoryWriteGate.OffText);
    }

    [Fact]
    public async Task Write_responses_have_no_text_when_memory_read_off()
    {
        var (rig, _) = NewRig("memory_read");
        var m = rig.Memory;
        var created = m.Create(new MemoryCreateRequest(MemoryKinds.Decision, Sentinel + " creata", Sentinel + " motivo", null, null), Owner, "c1");
        var updated = m.Update(DecisionId, new MemoryPatchRequest(Sentinel + " cambiata", null, null), Owner, "c2");
        var promoted = m.Promote(UntrustedId, PreferenceClasses.Regola, Owner, "c3");
        var restoredSnapshot = m.RestoreSnapshot(updated.SnapshotId!, Owner, "c4");
        var invalidated = m.Invalidate(created.Item!.Id, Owner, "c5");
        var archived = m.Archive(DecisionId, Owner, "c6");
        var restoredArchived = m.RestoreArchived(DecisionId, Owner, "c7");
        var confirmed = m.ArchiveConfirmed(DecisionId, [DecisionId], Owner, "c8");
        var summarized = await m.SummarizeAsync("conv-w", Owner, "c9", CancellationToken.None); // NotFound here: no conversation, so no echo to inspect

        var all = new Dictionary<string, MemoryResult> { ["Create"] = created, ["Update"] = updated, ["Promote"] = promoted, ["RestoreSnapshot"] = restoredSnapshot, ["Invalidate"] = invalidated, ["Archive"] = archived, ["RestoreArchived"] = restoredArchived, ["ArchiveConfirmed"] = confirmed };
        foreach (var (name, result) in all)
        {
            Assert.True(result.Outcome == MemoryOutcome.Ok, $"{name}: outcome {result.Outcome} {result.Message}");
            Assert.False(string.IsNullOrEmpty(result.Item!.Id), name);
            Assert.True(string.IsNullOrEmpty(result.Item.Text) && result.Item.Reason is null && result.Item.Alternatives is null && result.Item.Source is null, $"{name}: text still in the answer");
            Assert.DoesNotContain(Sentinel, Render(result), StringComparison.Ordinal);
        }

        Assert.Equal(MemoryStates.Archived, archived.Item!.State);
        Assert.Equal(MemoryStates.Active, restoredArchived.Item!.State);
        Assert.NotEqual(MemoryOutcome.Ok, summarized.Outcome);
        var (readOn, _) = NewRig();
        Assert.Contains("creata", readOn.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "creata", null, null, null), Owner, "c10").Item!.Text, StringComparison.Ordinal); // not vacuous: with read on the text is echoed
        Assert.Contains(rig.Audit.ReadAll(), r => r.Action == "permission.denied" && r.Capability == "memory_read" && r.Detail.Contains("action=memory.write_response", StringComparison.Ordinal));
    }
}
