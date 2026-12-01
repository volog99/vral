using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Profile;
using Ryzhuk.Assistant.Tests.AssistantPersona;
using Ryzhuk.Assistant.Tests.Chat;
using Xunit;
using static Ryzhuk.Assistant.Tests.Identity.IdentityTestSupport;

namespace Ryzhuk.Assistant.Tests.Identity;

/// <summary>IDENT1C: the compiled identity block sits after the answer prompt and before the owner rules; an unusable identity never fails the chat.</summary>
public sealed class ChatIdentityPromptTests : IDisposable
{
    private const string Nonce = "0123456789abcdef";

    private readonly ProfileRig _profile = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-identprompt-" + Guid.NewGuid().ToString("N"));
    private readonly Ryzhuk.Assistant.Core.Storage.AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly IdentityStore _store;

    public ChatIdentityPromptTests()
    {
        _paths = new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _store = new IdentityStore(_paths, _audit, new FixedTimeProvider(At));
    }

    public void Dispose()
    {
        _profile.Dispose();
        TestDirectories.DeleteRecursive(_root);
    }

    private static string SystemOf(ChatRig chat) =>
        chat.Client.CallsOf(FakeChatClient.AnswerKind).Last().Messages.First(m => m.Role == ChatRole.System).Text;

    private static IdentityEntry E(string id, string text, IdentityLayer layer = IdentityLayer.Character, EpistemicLevel level = EpistemicLevel.Observed) =>
        Hashed(Entry(text: text, id: id, layer: layer, level: level));

    private IdentityVersion Commit(IdentityStore store, string? parent, params IdentityEntry[] entries) =>
        store.Commit(new IdentityCommit(parent, entries, "motivo", IdentityActors.Owner, true, null, []),
            v => _audit.Write(IdentityActors.Owner, "identity.version", "ok", detail: v.VersionId));

    private IdentityPromptSource Source(IdentityStore? store = null, Func<string>? nonce = null, IIdentityRelevance? relevance = null, AuditLedger? audit = null) =>
        new(store ?? _store, relevance ?? new LexicalIdentityRelevance(), nonce ?? (() => Nonce), audit);

    private void RawSql(string sql)
    {
        using var c = Ryzhuk.Assistant.Core.Storage.SqliteConnectionFactory.Open(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = _paths.IdentityDbPath }.ToString());
        using var cmd = c.CreateCommand();
#pragma warning disable CA2100 // Test helper: every caller passes a literal.
        cmd.CommandText = sql;
#pragma warning restore CA2100
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public async Task IdentityBlock_IsAfterAnswerSystemPrompt_AndBeforeTheOwnerRulesBlock()
    {
        Commit(_store, null, E("v", "Dice sempre la verita", IdentityLayer.Values), E("s", "name: Ada", IdentityLayer.Style));
        _profile.Service.Update(ProfileRig.Input("Nova", "tu", "diretto", "dettagliato"), "owner");
        using var chat = new ChatRig(profile: _profile.Service, identity: Source());
        var rule = chat.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "Rispondi sempre con una sola frase", null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr-identity");
        Assert.Equal(MemoryOutcome.Ok, rule.Outcome);

        var reply = await chat.SendAsync("Che cosa devo fare oggi?");

        Assert.Equal(ChatOutcome.Ok, reply.Outcome);
        var system = SystemOf(chat);
        var prompt = system.IndexOf(ChatService.AnswerSystemPrompt, StringComparison.Ordinal);
        var frame = system.IndexOf(IdentityCompiler.Frame, StringComparison.Ordinal);
        var entry = system.IndexOf("> [values] Dice sempre la verita", StringComparison.Ordinal);
        var rules = system.IndexOf("Regole del titolare (valgono sempre):", StringComparison.Ordinal);
        Assert.Equal(0, prompt);
        Assert.True(frame > prompt && entry > frame && rules > entry, $"prompt={prompt} frame={frame} entry={entry} rules={rules}");
        Assert.StartsWith(ChatService.AnswerSystemPrompt + "\n\n" + IdentityCompiler.Frame, system, StringComparison.Ordinal);
        Assert.Contains("Rispondi sempre con una sola frase", system[rules..], StringComparison.Ordinal);
        // The identity block replaces the profile block: the profile is one source of the style layer, not a second block.
        Assert.DoesNotContain("Profilo dell'assistente", system, StringComparison.Ordinal);
        Assert.DoesNotContain("Nova", system, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnavailableIdentity_FallsBackToTheProfileBlock_AndTheChatDoesNotFail()
    {
        Directory.CreateDirectory(_paths.IdentityDir);
        File.WriteAllBytes(_paths.IdentityDbPath, Enumerable.Range(0, 4096).Select(i => (byte)(i * 31 % 251)).ToArray());
        var broken = new IdentityStore(_paths, _audit, new FixedTimeProvider(At));
        _profile.Service.Update(ProfileRig.Input("Ada", "tu", "diretto", "dettagliato"), "owner");
        using var chat = new ChatRig(profile: _profile.Service, identity: Source(broken));

        var reply = await chat.SendAsync("Che cosa devo fare oggi?");

        Assert.Equal(ChatOutcome.Ok, reply.Outcome);
        Assert.Null(Source(broken).BuildPromptBlock("x"));
        var system = SystemOf(chat);
        Assert.StartsWith(ChatService.AnswerSystemPrompt + "\n\nProfilo dell'assistente", system, StringComparison.Ordinal);
        Assert.DoesNotContain(IdentityCompiler.Frame, system, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptyGenesisActive_GivesNoIdentityBlock_AndTheChatDoesNotFail()
    {
        Commit(_store, null);
        Assert.True(_store.TryGetActive(out var active) && active!.Entries.Count == 0);
        Assert.Null(Source().BuildPromptBlock("qualsiasi domanda"));
        using var chat = new ChatRig(identity: Source());

        var reply = await chat.SendAsync("Che cosa devo fare oggi?");

        Assert.Equal(ChatOutcome.Ok, reply.Outcome);
        Assert.Equal(ChatService.AnswerSystemPrompt, SystemOf(chat));
    }

    [Fact]
    public async Task ProposalOnly_NeverEntersThePrompt()
    {
        Commit(_store, null, E("v", "Valore attivo", IdentityLayer.Values));
        _store.SaveProposal(new IdentityProposal("p1", "base", [new ProposalOp(ProposalOpKind.Add, null, E("n", "SENTINEL-PROPOSAL-TEXT"), "motivo")], "motivo", [],
            IdentityActors.Assistant, Ryzhuk.Assistant.Core.Identity.ProposalStatus.Open, [], null, At, null, null), x => _audit.Write(IdentityActors.Assistant, "identity.proposal", "ok", detail: x.ProposalId));
        using var chat = new ChatRig(identity: Source());

        await chat.SendAsync("Che cosa devo fare oggi?");

        var system = SystemOf(chat);
        Assert.Contains("Valore attivo", system, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL-PROPOSAL-TEXT", system, StringComparison.Ordinal);

        // Only a proposal exists: no active version, so no block at all.
        using var other = new ChatRig(identity: Source(new IdentityStore(new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(Path.Combine(_root, "other")), _audit, new FixedTimeProvider(At))));
        await other.SendAsync("Che cosa devo fare oggi?");
        Assert.Equal(ChatService.AnswerSystemPrompt, SystemOf(other));
    }

    [Fact]
    public void ActiveFallingBackToAnAncestor_UsesOnlyTheVerifiedVersion()
    {
        var first = Commit(_store, null, E("a", "Voce verificata"));
        Commit(_store, first.VersionId, E("a", "Voce verificata"), E("b", "Seconda voce manomessa"));
        RawSql("UPDATE entries SET json = replace(json, 'Seconda voce manomessa', 'Seconda voce cambiata') WHERE entry_id = 'b'");

        var block = Source().BuildPromptBlock("domanda");

        Assert.NotNull(block);
        Assert.Contains("Voce verificata", block, StringComparison.Ordinal);
        Assert.DoesNotContain("Seconda voce", block, StringComparison.Ordinal);
    }

    [Fact]
    public void NoVerifiedVersionAtAll_GivesNoBlock()
    {
        Commit(_store, null, E("a", "Voce unica"));
        RawSql("UPDATE entries SET json = replace(json, 'Voce unica', 'Voce alterata')");

        Assert.Null(Source().BuildPromptBlock("domanda"));
    }

    [Fact]
    public void ThrowingCollaborators_NeverEscape_AndNeverGiveAPartialBlock()
    {
        Commit(_store, null, E("a", "Voce"), E("p", "Procedura", IdentityLayer.Procedures, EpistemicLevel.Tested));

        Assert.Null(Source(nonce: () => throw new InvalidOperationException("nonce")).BuildPromptBlock("d"));
        Assert.Null(Source(nonce: () => "not-hex").BuildPromptBlock("d"));
        Assert.Null(Source(relevance: new ThrowingRelevance()).BuildPromptBlock("d"));
    }

    [Fact]
    public void DefaultNonce_IsFreshPerCall_WithTheProductionFactory()
    {
        Commit(_store, null, E("a", "Voce"));
        var source = new IdentityPromptSource(_store, new LexicalIdentityRelevance());

        var one = source.BuildPromptBlock("d");
        var two = source.BuildPromptBlock("d");

        Assert.NotNull(one);
        Assert.NotEqual(one, two);
    }

    [Fact]
    public void Block_NeverCarriesSecretsOrPathsOfTheStore()
    {
        Commit(_store, null, E("a", "Voce"));

        var block = Source().BuildPromptBlock("d")!;

        Assert.DoesNotContain(_root, block, StringComparison.Ordinal);
        Assert.DoesNotContain("identity.db", block, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ fix 1: confidential identity never reaches the cloud model

    private const string StrongModel = "strong-test-model";
    private const string HardQuestion = "Analizza i pro e i contro di questa scelta.";
    private static readonly string[] Sentinels = ["SENTINEL-VALUE-TEXT", "SENTINEL-CHARACTER-TEXT", "SENTINEL-LESSON-TEXT", "SENTINEL-WHY-TEXT"];

    private void SeedConfidentialIdentity() =>
        Commit(_store, null,
            Hashed(Entry(text: "SENTINEL-VALUE-TEXT", why: "SENTINEL-WHY-TEXT", id: "v", layer: IdentityLayer.Values)),
            E("c", "SENTINEL-CHARACTER-TEXT", IdentityLayer.Character),
            E("l", "SENTINEL-LESSON-TEXT", IdentityLayer.Lessons, EpistemicLevel.Tested));

    private ChatRig StrongRig(ProfileService? profile, IdentityPromptSource? identity) =>
        new(s => s.Routing.StrongModel = StrongModel, profile: profile, identity: identity);

    private static void AllowStrongSpend(ChatRig rig) =>
        rig.Budget.UpdateSettings(new BudgetSettingsUpdate(100m, "no_confirm", null, null, null, null, "Mac Studio", 0m), ChatRig.Owner, "corr-setup");

    private static string TextOf(FakeChatCall call) => string.Join("\n", call.Messages.Select(m => m.Text));

    private static void AssertNoIdentity(string text)
    {
        Assert.DoesNotContain(IdentityCompiler.Frame, text, StringComparison.Ordinal);
        Assert.DoesNotContain("<<untrusted:identity", text, StringComparison.Ordinal);
        foreach (var sentinel in Sentinels)
        {
            Assert.DoesNotContain(sentinel, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task StrongRoute_NeverCarriesTheIdentityBlock_ButCarriesTheStyleProfileBlock()
    {
        SeedConfidentialIdentity();
        _profile.Service.Update(ProfileRig.Input("Zorbax", "tu", "diretto", "dettagliato"), "owner");
        using var chat = StrongRig(_profile.Service, Source());
        AllowStrongSpend(chat);

        var reply = await chat.SendAsync(HardQuestion);

        Assert.Equal(ChatOutcome.Ok, reply.Outcome);
        var call = Assert.Single(chat.StrongClient.Calls);
        Assert.Empty(chat.Client.CallsOf(FakeChatClient.AnswerKind));
        var system = call.Messages.First(m => m.Role == ChatRole.System).Text;
        AssertNoIdentity(TextOf(call));
        // Today's behaviour of the cloud route is kept: the style profile block is there.
        Assert.StartsWith(ChatService.AnswerSystemPrompt + "\n\nProfilo dell'assistente", system, StringComparison.Ordinal);
        Assert.Contains("Zorbax", system, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StrongRoute_FallingBackToLocal_AndEasyQuestions_StillCarryTheIdentityBlock()
    {
        SeedConfidentialIdentity();
        using var chat = StrongRig(null, Source());

        // Over the limit: the paid call is not made, the local model answers and gets the identity.
        var overLimit = await chat.SendAsync(HardQuestion);
        Assert.Equal(ChatOutcome.Ok, overLimit.Outcome);
        Assert.Empty(chat.StrongClient.Calls);
        Assert.Contains(IdentityCompiler.Frame, SystemOf(chat), StringComparison.Ordinal);
        Assert.Contains("SENTINEL-VALUE-TEXT", SystemOf(chat), StringComparison.Ordinal);

        // Strong model configured and allowed, but the question is not hard: local route, identity block.
        AllowStrongSpend(chat);
        var easy = await chat.SendAsync("Che ore sono a Roma adesso?");
        Assert.Equal(ChatOutcome.Ok, easy.Outcome);
        Assert.Empty(chat.StrongClient.Calls);
        Assert.StartsWith(ChatService.AnswerSystemPrompt + "\n\n" + IdentityCompiler.Frame, SystemOf(chat), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ApprovedStrongReAsk_NeverCarriesTheIdentityBlock()
    {
        SeedConfidentialIdentity();
        _profile.Service.Update(ProfileRig.Input("Zorbax", "tu", "diretto", "dettagliato"), "owner");
        using var chat = StrongRig(_profile.Service, Source());
        var asked = await chat.SendAsync(HardQuestion);
        var approvalId = asked.Response!.ApprovalId;
        Assert.NotNull(approvalId);
        Assert.Contains(IdentityCompiler.Frame, SystemOf(chat), StringComparison.Ordinal);

        var approved = await chat.Approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);
        var call = Assert.Single(chat.StrongClient.Calls);
        AssertNoIdentity(TextOf(call));
        var system = call.Messages.First(m => m.Role == ChatRole.System).Text;
        Assert.StartsWith(ChatService.AnswerSystemPrompt + "\n\nProfilo dell'assistente", system, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StrongRoute_WithTheProfileServedFromTheIdentityStyleLayer_StillNeverCarriesTheIdentityBlock()
    {
        var profile = FacadeProfile();
        Commit(_store, null,
            [.. IdentityProfileMapping.ToStyleEntries(new AssistantProfile("Zorbax", "tu", "diretto", "dettagliato", ["calma"], ProfileStatuses.Active, At, ProfileActors.Owner), Owner(), At)
                .Concat([Hashed(Entry(text: "SENTINEL-VALUE-TEXT", id: "v", layer: IdentityLayer.Values))])]);
        using var chat = StrongRig(profile, Source());
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion);

        var call = Assert.Single(chat.StrongClient.Calls);
        AssertNoIdentity(TextOf(call));
        Assert.Contains("Zorbax", TextOf(call), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ stored history: a local answer made with the identity block never reaches the cloud

    private const string EasyQuestion = "Che ore sono a Roma adesso?";
    private const string Echo = "Io credo in SENTINEL-VALUE-TEXT perche SENTINEL-WHY-TEXT";
    private const string Paraphrase = "PARAPHRASE-MARKER io sono fatto cosi per via del mio carattere";

    private static IReadOnlyList<ChatMessage> NonSystem(FakeChatCall call) => [.. call.Messages.Where(m => m.Role != ChatRole.System)];

    [Fact]
    public async Task StrongRoute_LocalAnswerThatEchoedTheIdentity_IsLeftOutOfTheCloudHistory_ButTheUserTurnStays()
    {
        SeedConfidentialIdentity();
        using var chat = StrongRig(null, Source());
        chat.Client.Answer = Echo;
        var first = await chat.SendAsync(EasyQuestion);
        Assert.Contains("SENTINEL-VALUE-TEXT", first.Response!.Reply, StringComparison.Ordinal);
        AllowStrongSpend(chat);

        var second = await chat.SendAsync(HardQuestion, first.Response.ConversationId);

        Assert.Equal(ChatOutcome.Ok, second.Outcome);
        var call = Assert.Single(chat.StrongClient.Calls);
        AssertNoIdentity(TextOf(call));
        var history = NonSystem(call);
        Assert.Contains(history, m => m.Role == ChatRole.User && m.Text == EasyQuestion);
        Assert.DoesNotContain(history, m => m.Role == ChatRole.Assistant);
        Assert.Equal(HardQuestion, history[^1].Text);
    }

    [Fact]
    public async Task StrongRoute_LocalAnswerMadeWithTheIdentityBlock_IsLeftOutEvenWhenItQuotesNothing()
    {
        SeedConfidentialIdentity();
        using var chat = StrongRig(null, Source());
        chat.Client.Answer = Paraphrase;
        var first = await chat.SendAsync(EasyQuestion);
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion, first.Response!.ConversationId);

        var call = Assert.Single(chat.StrongClient.Calls);
        Assert.DoesNotContain("PARAPHRASE-MARKER", TextOf(call), StringComparison.Ordinal);
        Assert.Contains(NonSystem(call), m => m.Role == ChatRole.User && m.Text == EasyQuestion);
    }

    [Fact]
    public async Task StrongRoute_LocalAnswerMadeWithoutAnIdentityBlock_StaysInTheCloudHistory()
    {
        // No identity source: nothing confidential was in the prompt, the history is as before IDENT1C.
        using var chat = StrongRig(null, null);
        chat.Client.Answer = Paraphrase;
        var first = await chat.SendAsync(EasyQuestion);
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion, first.Response!.ConversationId);

        var call = Assert.Single(chat.StrongClient.Calls);
        Assert.Contains(NonSystem(call), m => m.Role == ChatRole.Assistant && m.Text == Paraphrase);
    }

    [Fact]
    public async Task ApprovedStrongReAsk_HistoryWithAnIdentityAnswer_IsLeftOut()
    {
        SeedConfidentialIdentity();
        using var chat = StrongRig(null, Source());
        chat.Client.Answer = Echo;
        var first = await chat.SendAsync(EasyQuestion);
        var asked = await chat.SendAsync(HardQuestion, first.Response!.ConversationId);
        var approvalId = asked.Response!.ApprovalId;
        Assert.NotNull(approvalId);
        Assert.Empty(chat.StrongClient.Calls);

        var approved = await chat.Approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);
        var call = Assert.Single(chat.StrongClient.Calls);
        AssertNoIdentity(TextOf(call));
        var history = NonSystem(call);
        Assert.Contains(history, m => m.Role == ChatRole.User && m.Text == EasyQuestion);
        Assert.DoesNotContain(history, m => m.Role == ChatRole.Assistant);
    }

    [Fact]
    public async Task LocalRoute_HistoryStillIncludesTheIdentityAnswer()
    {
        SeedConfidentialIdentity();
        using var chat = StrongRig(null, Source());
        chat.Client.Answer = Echo;
        var first = await chat.SendAsync(EasyQuestion);

        await chat.SendAsync("Che giorno e domani?", first.Response!.ConversationId);

        var call = chat.Client.CallsOf(FakeChatClient.AnswerKind).Last();
        Assert.Contains(NonSystem(call), m => m.Role == ChatRole.Assistant && m.Text == Echo);
    }

    [Fact]
    public async Task StrongRoute_StoredTurnsThatHoldAnEligibleNonStyleText_AreDroppedWhateverTheirFlag()
    {
        // Defence in depth: turns stored by an older build (no flag), or whose text came back through the user, are dropped when they hold the exact text or reason.
        SeedConfidentialIdentity();
        using var chat = StrongRig(null, Source());
        const string conversation = "c-history-1";
        chat.Store.AppendExchange(conversation,
        [
            new ChatTurn("user", "Ricordi che SENTINEL-CHARACTER-TEXT?", "domanda", null, null, null, "2026-10-15T11:00:00Z", Ryzhuk.Assistant.Core.Chat.ChatTurnOrigin.OwnerCommand, null),
            new ChatTurn("assistant", "Certo: sentinel-lesson-text (perche SENTINEL-WHY-TEXT).", "domanda", null, null, null, "2026-10-15T11:00:01Z", Ryzhuk.Assistant.Core.Chat.ChatTurnOrigin.Assistant),
            new ChatTurn("user", "Una domanda normale USER-KEEP-MARKER", "domanda", null, null, null, "2026-10-15T11:00:02Z", Ryzhuk.Assistant.Core.Chat.ChatTurnOrigin.OwnerCommand, null),
            new ChatTurn("assistant", "Una risposta normale ASSISTANT-KEEP-MARKER", "domanda", null, null, null, "2026-10-15T11:00:03Z", Ryzhuk.Assistant.Core.Chat.ChatTurnOrigin.Assistant),
        ]);
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion, conversation);

        var call = Assert.Single(chat.StrongClient.Calls);
        AssertNoIdentity(TextOf(call));
        Assert.DoesNotContain("SENTINEL-CHARACTER-TEXT", TextOf(call), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SENTINEL-LESSON-TEXT", TextOf(call), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("USER-KEEP-MARKER", TextOf(call), StringComparison.Ordinal);
        Assert.Contains("ASSISTANT-KEEP-MARKER", TextOf(call), StringComparison.Ordinal);
    }

    [Fact]
    public async Task StrongRoute_StyleEntryText_InAStoredTurn_IsNotTreatedAsConfidential()
    {
        // Style already goes to the cloud (the profile block): its text in a turn is no reason to drop the turn.
        Commit(_store, null, E("s", "STYLE-ONLY-TEXT", IdentityLayer.Style), E("v", "SENTINEL-VALUE-TEXT", IdentityLayer.Values));
        using var chat = StrongRig(null, Source());
        const string conversation = "c-history-2";
        chat.Store.AppendExchange(conversation, [new ChatTurn("user", "Parliamo di STYLE-ONLY-TEXT", "domanda", null, null, null, "2026-10-15T11:00:00Z", Ryzhuk.Assistant.Core.Chat.ChatTurnOrigin.OwnerCommand, null)]);
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion, conversation);

        var call = Assert.Single(chat.StrongClient.Calls);
        Assert.Contains("Parliamo di STYLE-ONLY-TEXT", TextOf(call), StringComparison.Ordinal);
    }

    [Fact]
    public void ConversationStore_IdentityFlag_RoundTrips_AndAnOldDatabaseWithoutTheColumnReadsAsNotFlagged()
    {
        var dir = Path.Combine(_root, "oldchat");
        var paths = new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(dir);
        Directory.CreateDirectory(dir);
        using (var c = Ryzhuk.Assistant.Core.Storage.SqliteConnectionFactory.Open(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString()))
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "CREATE TABLE chat_turns (id INTEGER PRIMARY KEY AUTOINCREMENT, conversation_id TEXT NOT NULL, role TEXT NOT NULL, text TEXT NOT NULL, intent TEXT, mission_id TEXT, job_id TEXT, proposal_id TEXT, at TEXT NOT NULL, origin_type TEXT, origin_channel TEXT); "
                + "INSERT INTO chat_turns (conversation_id, role, text, at) VALUES ('c1', 'assistant', 'old answer', '2026-10-01T00:00:00Z');";
            cmd.ExecuteNonQuery();
        }

        var store = new ConversationStore(paths);
        store.AppendExchange("c1", [new ChatTurn("assistant", "new with identity", null, null, null, null, "2026-10-02T00:00:00Z", "assistant", null, true), new ChatTurn("assistant", "new without", null, null, null, null, "2026-10-02T00:00:01Z", "assistant", null, false)]);

        var turns = store.GetTurns("c1");
        Assert.Equal(["old answer", "new with identity", "new without"], turns.Select(t => t.Text));
        Assert.Equal([false, true, false], turns.Select(t => t.IdentityInPrompt));
    }

    // ------------------------------------------------------------------ fix 3: a null identity block is neutral on the facade path


    private ProfileService FacadeProfile()
    {
        var redactor = Redactor();
        var stop = new CapabilityEmergencyStop();
        var clock = new FixedTimeProvider(At);
        var proposals = new IdentityProposalService(_store, _audit, stop, redactor, clock);
        var facade = new IdentityProfileFacade(_store, proposals, _audit, stop, redactor, clock);
        return new ProfileService(new ProfileStore(_paths, redactor), _audit, stop, clock, facade);
    }

    private void WriteLegacyProfileFile(string name) =>
        new ProfileService(new ProfileStore(_paths, Redactor()), _audit, new CapabilityEmergencyStop(), new FixedTimeProvider(At)).Update(ProfileRig.Input(name, "tu", "diretto", "dettagliato"), "owner");

    private static IReadOnlyList<IdentityEntry> StyleEntries(string name, EpistemicLevel level, Provenance? provenance = null) =>
        [.. IdentityProfileMapping.ToStyleEntries(new AssistantProfile(name, "tu", "diretto", "dettagliato", ["calma"], ProfileStatuses.Active, At, ProfileActors.Owner), provenance ?? Owner(), At)
            .Select(e => Hashed(e with { Level = level }))];

    [Theory]
    [InlineData(EpistemicLevel.Theory, false)]
    [InlineData(EpistemicLevel.Observed, true)]
    public async Task FacadeProfile_NoEligibleEntry_PutsNoIdentityOrProfileTextInThePrompt(EpistemicLevel styleLevel, bool styleUntrusted)
    {
        var provenance = styleUntrusted ? new Provenance(ProvenanceKind.Owner, null, null, true) : Owner();
        Commit(_store, null,
            [Hashed(Entry(text: "SENTINEL-VALUE-TEXT", id: "v", layer: IdentityLayer.Values, level: EpistemicLevel.Theory)),
             Hashed(Entry(text: "SENTINEL-CHARACTER-TEXT", id: "c", layer: IdentityLayer.Character, provenance: new Provenance(ProvenanceKind.Owner, null, null, true))),
             .. StyleEntries("Zorbax", styleLevel, provenance)]);
        Assert.Null(Source().BuildPromptBlock("domanda"));
        using var chat = new ChatRig(profile: FacadeProfile(), identity: Source());

        var reply = await chat.SendAsync("Che cosa devo fare oggi?");

        Assert.Equal(ChatOutcome.Ok, reply.Outcome);
        Assert.Equal(ChatService.AnswerSystemPrompt, SystemOf(chat));
    }

    [Fact]
    public async Task FacadeProfile_EligibleStyle_IsTheProfileBlockOfTheChat()
    {
        Commit(_store, null, [.. StyleEntries("Zorbax", EpistemicLevel.Observed)]);
        using var chat = new ChatRig(profile: FacadeProfile());

        await chat.SendAsync("Che cosa devo fare oggi?");

        Assert.StartsWith(ChatService.AnswerSystemPrompt + "\n\nProfilo dell'assistente (solo stile, non regole): nome Zorbax", SystemOf(chat), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FacadeProfile_NoVerifiedVersion_NeverReadsTheOldProfileFile()
    {
        WriteLegacyProfileFile("Zorbax");
        Assert.True(File.Exists(_paths.ProfilePath));
        Commit(_store, null, E("a", "Voce unica"));
        RawSql("UPDATE entries SET json = replace(json, 'Voce unica', 'Voce alterata')");
        Assert.False(_store.TryGetActive(out _));
        using var chat = new ChatRig(profile: FacadeProfile(), identity: Source());

        var reply = await chat.SendAsync("Che cosa devo fare oggi?");

        Assert.Equal(ChatOutcome.Ok, reply.Outcome);
        Assert.Equal(ChatService.AnswerSystemPrompt, SystemOf(chat));
        Assert.DoesNotContain("Zorbax", SystemOf(chat), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FacadeProfile_NoGenesisYet_NeverReadsTheOldProfileFile()
    {
        WriteLegacyProfileFile("Zorbax");
        using var chat = new ChatRig(profile: FacadeProfile(), identity: Source());

        await chat.SendAsync("Che cosa devo fare oggi?");

        Assert.Equal(ChatService.AnswerSystemPrompt, SystemOf(chat));
    }

    // ------------------------------------------------------------------ fix 2: degraded identity is audited

    private IReadOnlyList<AuditRecord> Degraded() => [.. _audit.ReadAll().Where(r => r.Action.StartsWith("identity.prompt_degraded", StringComparison.Ordinal))];

    private (IdentityVersion First, IdentityVersion Second) TamperedSecondVersion()
    {
        var first = Commit(_store, null, E("a", "Voce verificata"));
        var second = Commit(_store, first.VersionId, E("a", "Voce verificata"), E("b", "Seconda voce manomessa"));
        RawSql("UPDATE entries SET json = replace(json, 'Seconda voce manomessa', 'Seconda voce cambiata') WHERE entry_id = 'b'");
        return (first, second);
    }

    [Fact]
    public void FallbackToAnAncestor_AuditsOneDegradedRecord_PerVersion_NotPerTurn()
    {
        var (_, second) = TamperedSecondVersion();
        var source = Source(audit: _audit);

        var blocks = new[] { source.BuildPromptBlock("uno"), source.BuildPromptBlock("due"), source.BuildPromptBlock("tre") };

        Assert.All(blocks, b => Assert.Contains("Voce verificata", b, StringComparison.Ordinal));
        var record = Assert.Single(Degraded());
        Assert.Equal("hash_mismatch", record.Reason);
        Assert.Equal("version=" + second.VersionId, record.Detail);
        Assert.DoesNotContain("Seconda voce", record.Detail + record.Reason + record.Action, StringComparison.Ordinal);
        Assert.DoesNotContain("Voce verificata", record.Detail + record.Reason + record.Action, StringComparison.Ordinal);
    }

    [Fact]
    public void NoVerifiedVersion_AuditsTheDegradedVersion_AndGivesNoBlock()
    {
        var only = Commit(_store, null, E("a", "Voce unica"));
        RawSql("UPDATE entries SET json = replace(json, 'Voce unica', 'Voce alterata')");
        var source = Source(audit: _audit);

        Assert.Null(source.BuildPromptBlock("uno"));
        Assert.Null(source.BuildPromptBlock("due"));

        var record = Assert.Single(Degraded());
        Assert.Equal("hash_mismatch", record.Reason);
        Assert.Equal("version=" + only.VersionId, record.Detail);
        Assert.DoesNotContain("Voce", record.Detail + record.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void UnreadableVersion_IsAudited_WithoutAnyTextOfTheRow_AndAHostileIdIsNeverCopied()
    {
        Commit(_store, null, E("a", "Voce unica"));
        RawSql("UPDATE active SET version_id = 'SENTINEL-ID forged\nline/../x'");
        var source = Source(audit: _audit);

        Assert.Null(source.BuildPromptBlock("uno"));

        var record = Assert.Single(Degraded());
        Assert.Equal("version_unreadable", record.Reason);
        Assert.Equal("version=unknown", record.Detail);
    }

    [Fact]
    public void CompileFault_IsAuditedOncePerVersion_AndGivesNoBlock()
    {
        var active = Commit(_store, null, E("a", "Voce"), E("p", "Procedura", IdentityLayer.Procedures, EpistemicLevel.Tested));
        var source = Source(relevance: new ThrowingRelevance(), audit: _audit);

        Assert.Null(source.BuildPromptBlock("uno"));
        Assert.Null(source.BuildPromptBlock("due"));

        var record = Assert.Single(Degraded());
        Assert.Equal("compile_fault", record.Reason);
        Assert.Equal("version=" + active.VersionId, record.Detail);
        Assert.DoesNotContain("relevance", record.Detail + record.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoDegradedVersionsInOneChain_AreAuditedSeparately_OneRecordEachWithItsOwnVersionId()
    {
        var first = Commit(_store, null, E("a", "Voce uno"));
        var second = Commit(_store, first.VersionId, E("a", "Voce uno"), E("b", "Voce due"));
        var third = Commit(_store, second.VersionId, E("a", "Voce uno"), E("b", "Voce due"), E("c", "Voce tre"));
        RawSql("UPDATE entries SET json = replace(json, 'Voce due', 'Voce DUE alterata') WHERE entry_id = 'b'");
        RawSql("UPDATE entries SET json = replace(json, 'Voce tre', 'Voce TRE alterata') WHERE entry_id = 'c'");
        var source = Source(audit: _audit);

        var block = source.BuildPromptBlock("uno");
        source.BuildPromptBlock("due");

        Assert.Contains("Voce uno", block, StringComparison.Ordinal);
        var records = Degraded();
        Assert.Equal(2, records.Count);
        Assert.All(records, r => Assert.Equal("hash_mismatch", r.Reason));
        Assert.Equivalent(new[] { "version=" + second.VersionId, "version=" + third.VersionId }, records.Select(r => r.Detail));
        Assert.NotEqual(records[0].Detail, records[1].Detail);
    }

    [Fact]
    public void HealthyIdentity_AndEmptyGenesis_AuditNothing()
    {
        Commit(_store, null, E("a", "Voce"));
        var source = Source(audit: _audit);
        Assert.NotNull(source.BuildPromptBlock("uno"));
        Assert.Empty(Degraded());

        var empty = new IdentityStore(new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(Path.Combine(_root, "empty")), _audit, new FixedTimeProvider(At));
        Commit(empty, null);
        Assert.Null(Source(empty, audit: _audit).BuildPromptBlock("uno"));
        Assert.Empty(Degraded());
    }

    [Fact]
    public async Task FailingAudit_NeverBreaksThePromptSource_OrTheChat()
    {
        TamperedSecondVersion();
        var failing = new FailingAudit(_paths, nonIoFailure: false);
        var failingOther = new FailingAudit(_paths, nonIoFailure: true);
        Assert.Contains("Voce verificata", Source(audit: failing).BuildPromptBlock("uno"), StringComparison.Ordinal);
        Assert.Contains("Voce verificata", Source(audit: failingOther).BuildPromptBlock("uno"), StringComparison.Ordinal);
        using var chat = new ChatRig(identity: Source(audit: failing));

        var reply = await chat.SendAsync("Che cosa devo fare oggi?");

        Assert.Equal(ChatOutcome.Ok, reply.Outcome);
        Assert.Contains("Voce verificata", SystemOf(chat), StringComparison.Ordinal);
        Assert.DoesNotContain("Seconda voce", SystemOf(chat), StringComparison.Ordinal);
        Assert.Empty(Degraded());
    }

    [Fact]
    public void AnAuditThatFailedOnce_IsRetriedOnTheNextTurn_NotLostForever()
    {
        TamperedSecondVersion();
        var flaky = new FlakyAudit(_paths);
        var source = Source(audit: flaky);

        Assert.NotNull(source.BuildPromptBlock("uno"));
        Assert.Empty(Degraded());
        Assert.NotNull(source.BuildPromptBlock("due"));
        Assert.NotNull(source.BuildPromptBlock("tre"));

        Assert.Single(Degraded());
    }

    private sealed class FailingAudit(Ryzhuk.Assistant.Core.Storage.AssistantDataPaths paths, bool nonIoFailure) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw (nonIoFailure ? new InvalidOperationException("ledger corrupt") : new IOException("ledger unavailable"));
    }

    private sealed class FlakyAudit(Ryzhuk.Assistant.Core.Storage.AssistantDataPaths paths) : AuditLedger(paths)
    {
        private int _calls;

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            Interlocked.Increment(ref _calls) == 1 ? throw new IOException("ledger unavailable") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }

    private sealed class ThrowingRelevance : IIdentityRelevance
    {
        public IReadOnlyList<IdentityEntry> Rank(IReadOnlyCollection<IdentityEntry> candidates, string question, IReadOnlyCollection<string> scope) =>
            throw new InvalidOperationException("relevance");
    }
}
