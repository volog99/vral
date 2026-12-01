using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Profile;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;
using Ryzhuk.Assistant.Tests.Memory;
using Xunit;
using static Ryzhuk.Assistant.Tests.Identity.IdentityTestSupport;

namespace Ryzhuk.Assistant.Tests.Identity;

/// <summary>
/// IDENT1CB: the confidentiality filter fails closed. An identity store that is unavailable, degraded or without a verified version makes the confidential texts UNKNOWN
/// (null, not "none"): a cloud prompt then carries only the owner rules and the history of the owner, and the strong route's fallback block stays filtered.
/// </summary>
public sealed class IdentityUnknownConfidentialityTests : IDisposable
{
    private const string StrongModel = "strong-test-model";
    private const string HardQuestion = "Analizza i pro e i contro di questa scelta.";
    private const string EasyQuestion = "Che ore sono a Roma adesso?";
    private const string Conversation = "c-unknown-1";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-identunknown-" + Guid.NewGuid().ToString("N"));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly IdentityStore _store;

    public IdentityUnknownConfidentialityTests()
    {
        _paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _store = new IdentityStore(_paths, _audit, new FixedTimeProvider(At));
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    public static TheoryData<string> Degradations() => new() { "corrupt", "tampered", "fallback" };

    private IdentityVersion Commit(string? parent, params IdentityEntry[] entries) =>
        _store.Commit(new IdentityCommit(parent, entries, "motivo", IdentityActors.Owner, true, null, []),
            v => _audit.Write(IdentityActors.Owner, "identity.version", "ok", detail: v.VersionId));

    private static IdentityEntry E(string id, string text, IdentityLayer layer = IdentityLayer.Character) => Hashed(Entry(text: text, id: id, layer: layer));

    private IdentityPromptSource Source() => new(_store, new LexicalIdentityRelevance(), () => "0123456789abcdef", _audit);

    private void RawSql(string sql)
    {
        using var c = SqliteConnectionFactory.Open(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = _paths.IdentityDbPath }.ToString());
        using var cmd = c.CreateCommand();
#pragma warning disable CA2100 // Test helper: every caller passes a literal.
        cmd.CommandText = sql;
#pragma warning restore CA2100
        cmd.ExecuteNonQuery();
    }

    /// <summary>Leaves the identity store in one of the three states in which no verified version can be read: unavailable, only version tampered, newest version tampered (ancestor fallback).</summary>
    private void Degrade(string kind)
    {
        switch (kind)
        {
            case "corrupt":
                Directory.CreateDirectory(_paths.IdentityDir);
                File.WriteAllBytes(_paths.IdentityDbPath, Enumerable.Range(0, 4096).Select(i => (byte)(i * 31 % 251)).ToArray());
                break;
            case "tampered":
                Commit(null, E("c", "SENTINEL-CHARACTER-TEXT"));
                RawSql("UPDATE entries SET json = replace(json, 'SENTINEL-CHARACTER-TEXT', 'SENTINEL-ALTERED-TEXT')");
                break;
            default:
                var first = Commit(null, E("c", "SENTINEL-CHARACTER-TEXT"));
                Commit(first.VersionId, E("c", "SENTINEL-CHARACTER-TEXT"), E("n", "SENTINEL-NEWEST-TEXT"));
                RawSql("UPDATE entries SET json = replace(json, 'SENTINEL-NEWEST-TEXT', 'SENTINEL-ALTERED-TEXT') WHERE entry_id = 'n'");
                break;
        }
    }

    private static string TextOf(FakeChatCall call) => string.Join("\n", call.Messages.Select(m => m.Text));

    private static ChatTurn Turn(string role, string text, string at, string? origin, bool flagged = false) =>
        new(role, text, "domanda", null, null, null, at, origin, null, flagged);

    private static void AllowStrongSpend(ChatRig rig) =>
        rig.Budget.UpdateSettings(new BudgetSettingsUpdate(100m, "no_confirm", null, null, null, null, "Mac Studio", 0m), ChatRig.Owner, "corr-setup");

    private static void SeedMemory(ChatRig chat)
    {
        Assert.Equal(MemoryOutcome.Ok, chat.Memory.Create(new MemoryCreateRequest("preference", "RULE-KEEP-MARKER rispondi breve", null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr-m1").Outcome);
        Assert.Equal(MemoryOutcome.Ok, chat.Memory.Create(new MemoryCreateRequest("preference", "PREF-DROP-MARKER analizza con calma", null, null, PreferenceClasses.Preferenza), ChatRig.Owner, "corr-m2").Outcome);
        Assert.Equal(MemoryOutcome.Ok, chat.Memory.Create(new MemoryCreateRequest("decision", "DECISION-DROP-MARKER scelta pro e contro", "motivo", null, null), ChatRig.Owner, "corr-m3").Outcome);
    }

    private static string SummaryJson(string summary) => System.Text.Json.JsonSerializer.Serialize(new { summary, resume_point = "RESUME-DROP-MARKER riparti da qui" });

    // ---- the source: unknown is null, "no identity yet" is empty ----

    [Theory]
    [MemberData(nameof(Degradations))]
    public void ConfidentialFragments_WhenNoVerifiedVersionCanBeRead_IsUnknown_NotEmpty(string kind)
    {
        Degrade(kind);

        Assert.Null(Source().ConfidentialFragments());
    }

    [Fact]
    public void ConfidentialFragments_OfAnEmptyAvailableStore_IsEmpty_AndOfAHealthyOneHoldsTheTexts()
    {
        var empty = Source().ConfidentialFragments();
        Assert.NotNull(empty);
        Assert.Empty(empty);

        Commit(null, E("c", "SENTINEL-CHARACTER-TEXT"));
        var healthy = Source().ConfidentialFragments();
        Assert.NotNull(healthy);
        Assert.Contains("SENTINEL-CHARACTER-TEXT", healthy);
    }

    // ---- criterion 1: the strong route and the executor package with an unknown identity ----

    [Theory]
    [MemberData(nameof(Degradations))]
    public async Task StrongRoute_WithAnUnknownIdentity_CarriesOnlyOwnerRulesAndOwnerHistory_AndTheLocalRouteIsUnchanged(string kind)
    {
        Degrade(kind);
        using var chat = new ChatRig(s => s.Routing.StrongModel = StrongModel, identity: Source());
        SeedMemory(chat);
        var ownerOrigin = ChatTurnOrigin.OwnerCommand;
        var forwarded = ChatTurnOrigin.TypeOf(ChatRig.Untrusted);
        chat.Store.AppendExchange(Conversation,
        [
            Turn("user", "OWNER-TURN-MARKER una domanda normale", "2026-10-15T11:00:00Z", ownerOrigin),
            Turn("assistant", "OWNER-ANSWER-MARKER una risposta normale", "2026-10-15T11:00:01Z", ChatTurnOrigin.Assistant),
            Turn("user", "FORWARDED-TURN-MARKER testo inoltrato", "2026-10-15T11:00:02Z", forwarded),
            Turn("assistant", "FORWARDED-ANSWER-MARKER risposta al testo inoltrato", "2026-10-15T11:00:03Z", ChatTurnOrigin.Assistant),
        ]);
        // A summary stored before the outage (a summary cannot be built while the identity is unknown: see Summarize_WhileTheIdentityIsUnknown_...).
        chat.MemoryStore.ReplaceSummary(new MemoryItem("mem-seeded-summary", MemoryKinds.SessionSummary, "SUMMARY-DROP-MARKER abbiamo parlato dei backup.", "RESUME-DROP-MARKER riparti da qui", null, null, "chat:" + Conversation, "2026-10-15T11:30:00Z", "2026-10-15T11:30:00Z", ValidFrom: "2026-10-15T11:30:00Z"));
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion, Conversation);

        var text = TextOf(Assert.Single(chat.StrongClient.Calls));
        Assert.Contains("RULE-KEEP-MARKER", text, StringComparison.Ordinal);
        Assert.Contains("OWNER-TURN-MARKER", text, StringComparison.Ordinal);
        Assert.Contains("OWNER-ANSWER-MARKER", text, StringComparison.Ordinal);
        foreach (var dropped in new[] { "PREF-DROP-MARKER", "DECISION-DROP-MARKER", "SUMMARY-DROP-MARKER", "RESUME-DROP-MARKER", "Ultima sessione", "FORWARDED-TURN-MARKER", "FORWARDED-ANSWER-MARKER" })
        {
            Assert.DoesNotContain(dropped, text, StringComparison.Ordinal);
        }

        await chat.SendAsync(EasyQuestion, Conversation);
        var local = TextOf(chat.Client.CallsOf(FakeChatClient.AnswerKind).Last());
        Assert.Contains("RULE-KEEP-MARKER", local, StringComparison.Ordinal);
        Assert.Contains("SUMMARY-DROP-MARKER", local, StringComparison.Ordinal);
        Assert.Contains("FORWARDED-TURN-MARKER", local, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StrongRoute_WithAKnownIdentity_StillCarriesTheOtherItemsAndHistory()
    {
        Commit(null, E("c", "SENTINEL-CHARACTER-TEXT"));
        using var chat = new ChatRig(s => s.Routing.StrongModel = StrongModel, identity: Source());
        SeedMemory(chat);
        chat.Store.AppendExchange(Conversation,
        [
            Turn("user", "OWNER-TURN-MARKER una domanda normale", "2026-10-15T11:00:00Z", ChatTurnOrigin.OwnerCommand),
            Turn("user", "FORWARDED-TURN-MARKER testo inoltrato", "2026-10-15T11:00:02Z", ChatTurnOrigin.TypeOf(ChatRig.Untrusted)),
        ]);
        chat.Client.EnqueueSummary(SummaryJson("SUMMARY-KEEP-MARKER abbiamo parlato dei backup."));
        Assert.Equal(MemoryOutcome.Ok, (await chat.Memory.SummarizeAsync(Conversation, ChatRig.Owner, "corr-sum", CancellationToken.None)).Outcome);
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion, Conversation);

        var text = TextOf(Assert.Single(chat.StrongClient.Calls));
        Assert.Contains("RULE-KEEP-MARKER", text, StringComparison.Ordinal);
        Assert.Contains("FORWARDED-TURN-MARKER", text, StringComparison.Ordinal);
        Assert.Contains("SUMMARY-KEEP-MARKER", text, StringComparison.Ordinal);
    }

    // ---- IDENT1CB fix round: a summary is never built while the confidential texts are unknown ----

    private void Tamper(bool restore)
    {
        RawSql(restore
            ? "UPDATE entries SET json = replace(json, 'SENTINEL-ALTERED-TEXT', 'SENTINEL-CHARACTER-TEXT')"
            : "UPDATE entries SET json = replace(json, 'SENTINEL-CHARACTER-TEXT', 'SENTINEL-ALTERED-TEXT')");
    }

    [Fact]
    public async Task Summarize_WhileTheIdentityIsUnknown_IsRefusedAndStoresNothing_AndAfterTheStoreIsBackTheStrongPromptHasNoSummary()
    {
        Commit(null, E("c", "SENTINEL-CHARACTER-TEXT"));
        using var chat = new ChatRig(s => s.Routing.StrongModel = StrongModel, identity: Source());
        chat.Store.AppendExchange(Conversation,
        [
            Turn("user", "Per me conta SENTINEL-CHARACTER-TEXT sopra ogni cosa", "2026-10-15T11:00:00Z", ChatTurnOrigin.OwnerCommand),
            Turn("assistant", "Capisco, e' un valore importante.", "2026-10-15T11:00:01Z", ChatTurnOrigin.Assistant),
        ]);
        Tamper(restore: false);
        Assert.Null(Source().ConfidentialFragments());
        chat.Client.EnqueueSummary(SummaryJson("PARAPHRASE-LEAK-MARKER il titolare mette quel valore sopra tutto."));

        var result = await chat.Memory.SummarizeAsync(Conversation, ChatRig.Owner, "corr-sum", CancellationToken.None);

        Assert.Equal(MemoryOutcome.ModelUnavailable, result.Outcome);
        Assert.Contains("riprova più tardi", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", result.Message, StringComparison.Ordinal);
        Assert.Empty(chat.Client.CallsOf(FakeChatClient.SummaryKind));
        Assert.Empty(chat.MemoryStore.List(MemoryKinds.SessionSummary));
        Assert.Contains(chat.AuditOf("memory.summarized"), r => r.Outcome == "identity_unknown");

        Tamper(restore: true);
        Assert.NotNull(Source().ConfidentialFragments());
        AllowStrongSpend(chat);
        await chat.SendAsync(HardQuestion, Conversation);

        var text = TextOf(Assert.Single(chat.StrongClient.Calls));
        Assert.DoesNotContain("PARAPHRASE-LEAK-MARKER", text, StringComparison.Ordinal);
        Assert.DoesNotContain("RESUME-DROP-MARKER", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Ultima sessione", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Summarize_WithAKnownIdentity_StillWorks()
    {
        Commit(null, E("c", "SENTINEL-CHARACTER-TEXT"));
        using var chat = new ChatRig(s => s.Routing.StrongModel = StrongModel, identity: Source());
        chat.Store.AppendExchange(Conversation, [Turn("user", "Una domanda normale sui backup", "2026-10-15T11:00:00Z", ChatTurnOrigin.OwnerCommand)]);
        chat.Client.EnqueueSummary(SummaryJson("SUMMARY-KEEP-MARKER abbiamo parlato dei backup."));

        Assert.Equal(MemoryOutcome.Ok, (await chat.Memory.SummarizeAsync(Conversation, ChatRig.Owner, "corr-sum", CancellationToken.None)).Outcome);
    }

    // ---- IDENT1CB fix round: a history window that opens on an assistant turn (odd HistoryTurns) ----

    [Fact]
    public async Task StrongRoute_WithAnUnknownIdentity_DropsAnAssistantTurnThatOpensTheWindow_WhateverItAnswered()
    {
        Degrade("corrupt");
        using var chat = new ChatRig(s => { s.Routing.StrongModel = StrongModel; s.HistoryTurns = 3; }, identity: Source());
        chat.Store.AppendExchange(Conversation,
        [
            Turn("user", "FORWARDED-TURN-MARKER testo inoltrato", "2026-10-15T11:00:00Z", ChatTurnOrigin.TypeOf(ChatRig.Untrusted)),
            Turn("assistant", "FORWARDED-ANSWER-MARKER risposta al testo inoltrato", "2026-10-15T11:00:01Z", ChatTurnOrigin.Assistant),
            Turn("user", "OWNER-TURN-MARKER una domanda normale", "2026-10-15T11:00:02Z", ChatTurnOrigin.OwnerCommand),
            Turn("assistant", "OWNER-ANSWER-MARKER una risposta normale", "2026-10-15T11:00:03Z", ChatTurnOrigin.Assistant),
        ]);
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion, Conversation);

        var text = TextOf(Assert.Single(chat.StrongClient.Calls));
        Assert.Contains("OWNER-TURN-MARKER", text, StringComparison.Ordinal);
        Assert.Contains("OWNER-ANSWER-MARKER", text, StringComparison.Ordinal);
        Assert.DoesNotContain("FORWARDED-ANSWER-MARKER", text, StringComparison.Ordinal);
        Assert.DoesNotContain("FORWARDED-TURN-MARKER", text, StringComparison.Ordinal);
    }

    // ---- IDENT1CB fix round: the approved re-ask path with an unknown identity ----

    [Fact]
    public async Task ApprovedStrongReAsk_WithAnUnknownIdentity_CarriesOnlyOwnerRulesAndOwnerHistory()
    {
        Degrade("corrupt");
        using var chat = new ChatRig(s => s.Routing.StrongModel = StrongModel, identity: Source());
        SeedMemory(chat);
        chat.Store.AppendExchange(Conversation,
        [
            Turn("user", "FORWARDED-TURN-MARKER testo inoltrato", "2026-10-15T11:00:00Z", ChatTurnOrigin.TypeOf(ChatRig.Untrusted)),
            Turn("assistant", "FORWARDED-ANSWER-MARKER risposta al testo inoltrato", "2026-10-15T11:00:01Z", ChatTurnOrigin.Assistant),
            Turn("user", "OWNER-TURN-MARKER una domanda normale", "2026-10-15T11:00:02Z", ChatTurnOrigin.OwnerCommand),
            Turn("assistant", "OWNER-ANSWER-MARKER una risposta normale", "2026-10-15T11:00:03Z", ChatTurnOrigin.Assistant),
        ]);
        chat.MemoryStore.ReplaceSummary(new MemoryItem("mem-seeded-summary", MemoryKinds.SessionSummary, "SUMMARY-DROP-MARKER abbiamo parlato dei backup.", "RESUME-DROP-MARKER riparti da qui", null, null, "chat:" + Conversation, "2026-10-15T11:30:00Z", "2026-10-15T11:30:00Z", ValidFrom: "2026-10-15T11:30:00Z"));

        var asked = await chat.SendAsync(HardQuestion, Conversation);
        var approvalId = asked.Response!.ApprovalId;
        Assert.NotNull(approvalId);
        Assert.Empty(chat.StrongClient.Calls);

        var approved = await chat.Approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        Assert.Equal(Ryzhuk.Assistant.Core.Approvals.ApprovalActionOutcome.Approved, approved.Outcome);
        var text = TextOf(Assert.Single(chat.StrongClient.Calls));
        Assert.Contains("RULE-KEEP-MARKER", text, StringComparison.Ordinal);
        Assert.Contains("OWNER-TURN-MARKER", text, StringComparison.Ordinal);
        Assert.Contains("OWNER-ANSWER-MARKER", text, StringComparison.Ordinal);
        foreach (var dropped in new[] { "PREF-DROP-MARKER", "DECISION-DROP-MARKER", "SUMMARY-DROP-MARKER", "RESUME-DROP-MARKER", "FORWARDED-TURN-MARKER", "FORWARDED-ANSWER-MARKER" })
        {
            Assert.DoesNotContain(dropped, text, StringComparison.Ordinal);
        }
    }

    // ---- criterion 3: the failing-ranking fallback and the production container ----

    [Fact]
    public async Task StrongRoute_WhenTheRankingFails_FallsBackToTheFilteredBlock_NotTheFullOne()
    {
        Commit(null, E("c", "SENTINEL-CHARACTER-TEXT"));
        using var chat = new ChatRig(s => s.Routing.StrongModel = StrongModel, createEmbedder: _ => new ThrowingMemoryEmbedder(), identity: Source());
        Assert.Equal(MemoryOutcome.Ok, chat.Memory.Create(new MemoryCreateRequest("preference", "PREF-LEAK-MARKER sentinel-character-text sempre", null, null, PreferenceClasses.Preferenza), ChatRig.Owner, "corr-m1").Outcome);
        Assert.Equal(MemoryOutcome.Ok, chat.Memory.Create(new MemoryCreateRequest("preference", "PREF-CLEAN-MARKER analizza con calma", null, null, PreferenceClasses.Preferenza), ChatRig.Owner, "corr-m2").Outcome);
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion);

        var text = TextOf(Assert.Single(chat.StrongClient.Calls));
        Assert.Contains("PREF-CLEAN-MARKER", text, StringComparison.Ordinal); // the fallback block was used
        Assert.DoesNotContain("PREF-LEAK-MARKER", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task StrongRoute_WhenTheRankingFailsAndTheIdentityIsUnknown_FallsBackToOwnerRulesOnly()
    {
        Degrade("corrupt");
        using var chat = new ChatRig(s => s.Routing.StrongModel = StrongModel, createEmbedder: _ => new ThrowingMemoryEmbedder(), identity: Source());
        SeedMemory(chat);
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion);

        var text = TextOf(Assert.Single(chat.StrongClient.Calls));
        Assert.Contains("RULE-KEEP-MARKER", text, StringComparison.Ordinal);
        Assert.DoesNotContain("PREF-DROP-MARKER", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProductionContainer_GivesMemoryServiceTheIdentityPromptSource_SoTheConfidentialTextStaysOutOfTheExternalBlock()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_paths);
        services.AddSingleton(_audit);
        services.AddSingleton(new CapabilityEmergencyStop());
        services.AddSingleton(Redactor());
        services.AddSingleton(new ProfileStore(_paths, Redactor()));
        services.AddSingleton<IChatClient>(new FakeChatClient());
        services.AddSingleton<IMemoryEmbedder>(HashingMemoryEmbedder.Instance);
        services.AddSingleton<Ryzhuk.Assistant.Core.Policy.IPermissionCheck>(Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow); // the memory_read check (PERMREAL1D) comes from the core container in production
        services.AddRyzhukChat(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IdentityStore>().Commit(
            new IdentityCommit(null, [E("c", "SENTINEL-CHARACTER-TEXT")], "motivo", IdentityActors.Owner, true, null, []),
            v => _audit.Write(IdentityActors.Owner, "identity.version", "ok", detail: v.VersionId));
        var memory = provider.GetRequiredService<MemoryService>();
        Assert.Equal(MemoryOutcome.Ok, memory.Create(new MemoryCreateRequest("preference", "PREF-LEAK-MARKER sentinel-character-text sempre", null, null, PreferenceClasses.Preferenza), ChatRig.Owner, "corr-m1").Outcome);
        Assert.Equal(MemoryOutcome.Ok, memory.Create(new MemoryCreateRequest("preference", "PREF-CLEAN-MARKER analizza con calma", null, null, PreferenceClasses.Preferenza), ChatRig.Owner, "corr-m2").Outcome);

        var external = await memory.BuildPromptBlockAsync("sentinel analizza sempre con calma", CancellationToken.None, forExternal: true);
        var local = await memory.BuildPromptBlockAsync("sentinel analizza sempre con calma", CancellationToken.None, forExternal: false);

        Assert.DoesNotContain("PREF-LEAK-MARKER", external, StringComparison.Ordinal);
        Assert.Contains("PREF-CLEAN-MARKER", external, StringComparison.Ordinal);
        Assert.Contains("PREF-LEAK-MARKER", local, StringComparison.Ordinal);
    }
}
