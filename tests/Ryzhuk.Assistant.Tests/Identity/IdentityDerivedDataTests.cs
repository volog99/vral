using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Tests.Chat;
using Xunit;
using static Ryzhuk.Assistant.Tests.Identity.IdentityTestSupport;

namespace Ryzhuk.Assistant.Tests.Identity;

/// <summary>
/// IDENT1C: the confidentiality flag passes to everything derived from flagged data. A session summary made from a conversation with an identity-bearing local answer,
/// and any stored memory that holds a confidential identity text, never reaches a cloud prompt (strong route, approved re-ask) nor an executor package.
/// </summary>
public sealed class IdentityDerivedDataTests : IDisposable
{
    private const string StrongModel = "strong-test-model";
    private const string HardQuestion = "Analizza i pro e i contro di questa scelta.";
    private const string EasyQuestion = "Che ore sono a Roma adesso?";
    private const string Paraphrase = "PARAPHRASE-MARKER io sono fatto cosi per via del mio carattere";
    private const string Conversation = "c-derived-1";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-identderived-" + Guid.NewGuid().ToString("N"));
    private readonly Ryzhuk.Assistant.Core.Storage.AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly IdentityStore _store;

    public IdentityDerivedDataTests()
    {
        _paths = new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _store = new IdentityStore(_paths, _audit, new FixedTimeProvider(At));
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private static IdentityEntry E(string id, string text, IdentityLayer layer = IdentityLayer.Character, EpistemicLevel level = EpistemicLevel.Observed) =>
        Hashed(Entry(text: text, id: id, layer: layer, level: level));

    private void Commit(params IdentityEntry[] entries) =>
        _store.Commit(new IdentityCommit(null, entries, "motivo", IdentityActors.Owner, true, null, []),
            v => _audit.Write(IdentityActors.Owner, "identity.version", "ok", detail: v.VersionId));

    private void SeedConfidentialIdentity() =>
        Commit(
            Hashed(Entry(text: "SENTINEL-VALUE-TEXT", why: "SENTINEL-WHY-TEXT", id: "v", layer: IdentityLayer.Values)),
            E("c", "SENTINEL-CHARACTER-TEXT", IdentityLayer.Character),
            E("l", "SENTINEL-LESSON-TEXT", IdentityLayer.Lessons, EpistemicLevel.Tested));

    private IdentityPromptSource Source() => new(_store, new LexicalIdentityRelevance(), () => "0123456789abcdef", _audit);

    private ChatRig StrongRig() => new(s => s.Routing.StrongModel = StrongModel, identity: Source());

    private static void AllowStrongSpend(ChatRig rig) =>
        rig.Budget.UpdateSettings(new BudgetSettingsUpdate(100m, "no_confirm", null, null, null, null, "Mac Studio", 0m), ChatRig.Owner, "corr-setup");

    private static string TextOf(FakeChatCall call) => string.Join("\n", call.Messages.Select(m => m.Text));

    private static ChatTurn Owner(string text, string at) =>
        new("user", text, "domanda", null, null, null, at, Ryzhuk.Assistant.Core.Chat.ChatTurnOrigin.OwnerCommand, null);

    private static ChatTurn Assistant(string text, string at, bool flagged) =>
        new("assistant", text, "domanda", null, null, null, at, Ryzhuk.Assistant.Core.Chat.ChatTurnOrigin.Assistant, null, flagged);

    private static string SummaryJson(string summary, string resume) =>
        System.Text.Json.JsonSerializer.Serialize(new { summary, resume_point = resume });

    // ---- criterion 1: the summary transcript ----

    [Fact]
    public async Task Summarize_LeavesTheFlaggedAssistantAnswerOutOfTheTranscript_AndKeepsTheUnflaggedOnes()
    {
        SeedConfidentialIdentity();
        using var chat = StrongRig();
        chat.Store.AppendExchange(Conversation,
        [
            Owner(EasyQuestion, "2026-10-15T11:00:00Z"),
            Assistant(Paraphrase, "2026-10-15T11:00:01Z", flagged: true),
            Owner("Una domanda normale USER-KEEP-MARKER", "2026-10-15T11:00:02Z"),
            Assistant("Una risposta normale ASSISTANT-KEEP-MARKER", "2026-10-15T11:00:03Z", flagged: false),
        ]);
        chat.Client.EnqueueSummary(SummaryJson("Riassunto pulito.", "Riparti da qui."));

        var result = await chat.Memory.SummarizeAsync(Conversation, ChatRig.Owner, "corr-sum", CancellationToken.None);

        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        var transcript = chat.Client.CallsOf(FakeChatClient.SummaryKind).Single().Messages.Last().Text!;
        Assert.DoesNotContain("PARAPHRASE-MARKER", transcript, StringComparison.Ordinal);
        Assert.Contains(EasyQuestion, transcript, StringComparison.Ordinal);
        Assert.Contains("USER-KEEP-MARKER", transcript, StringComparison.Ordinal);
        Assert.Contains("ASSISTANT-KEEP-MARKER", transcript, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Summarize_LeavesOutAnyTurnThatHoldsAConfidentialText_WhateverItsFlag()
    {
        SeedConfidentialIdentity();
        using var chat = StrongRig();
        chat.Store.AppendExchange(Conversation,
        [
            Owner("Ricordi che SENTINEL-CHARACTER-TEXT?", "2026-10-15T11:00:00Z"),
            Assistant("Certo: sentinel-lesson-text (perche SENTINEL-WHY-TEXT).", "2026-10-15T11:00:01Z", flagged: false),
            Owner("Una domanda normale USER-KEEP-MARKER", "2026-10-15T11:00:02Z"),
        ]);
        chat.Client.EnqueueSummary(SummaryJson("Riassunto pulito.", "Riparti da qui."));

        var result = await chat.Memory.SummarizeAsync(Conversation, ChatRig.Owner, "corr-sum", CancellationToken.None);

        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        var transcript = chat.Client.CallsOf(FakeChatClient.SummaryKind).Single().Messages.Last().Text!;
        Assert.DoesNotContain("SENTINEL", transcript, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("USER-KEEP-MARKER", transcript, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Summarize_WhenEveryOwnerTurnIsConfidential_StoresNothing()
    {
        SeedConfidentialIdentity();
        using var chat = StrongRig();
        chat.Store.AppendExchange(Conversation, [Owner("Ricordi che SENTINEL-CHARACTER-TEXT?", "2026-10-15T11:00:00Z")]);

        var result = await chat.Memory.SummarizeAsync(Conversation, ChatRig.Owner, "corr-sum", CancellationToken.None);

        Assert.Equal(MemoryOutcome.Invalid, result.Outcome);
        Assert.Empty(chat.Client.CallsOf(FakeChatClient.SummaryKind));
        Assert.Empty(chat.MemoryStore.List(MemoryKinds.SessionSummary));
    }

    // ---- criterion 1: the memory block on the cloud paths ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StrongRoute_StoredSummaryThatHoldsAConfidentialText_IsNotInTheCloudMessages(bool inResumePoint)
    {
        SeedConfidentialIdentity();
        using var chat = StrongRig();
        chat.Client.Answer = Paraphrase;
        var first = await chat.SendAsync(EasyQuestion, Conversation);
        // A summarizer that carried the flagged answer's content over (it is the local model's own derivation of flagged data).
        chat.Client.EnqueueSummary(inResumePoint
            ? SummaryJson("SUMMARY-MARKER chiacchierata generica.", "Riparti da sentinel-value-text.")
            : SummaryJson("SUMMARY-MARKER il titolare crede in SENTINEL-VALUE-TEXT.", "Riparti da qui."));
        Assert.Equal(MemoryOutcome.Ok, (await chat.Memory.SummarizeAsync(Conversation, ChatRig.Owner, "corr-sum", CancellationToken.None)).Outcome);
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion, first.Response!.ConversationId);

        var call = Assert.Single(chat.StrongClient.Calls);
        Assert.DoesNotContain("SUMMARY-MARKER", TextOf(call), StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", TextOf(call), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Ultima sessione", TextOf(call), StringComparison.Ordinal);
    }

    [Fact]
    public async Task StrongRoute_SummaryBuiltOnlyFromUnflaggedTurns_StillGoes_AndTheLocalRouteCarriesEverySummary()
    {
        SeedConfidentialIdentity();
        using var chat = StrongRig();
        chat.Store.AppendExchange(Conversation, [Owner("Una domanda normale USER-KEEP-MARKER", "2026-10-15T11:00:00Z"), Assistant("Una risposta normale", "2026-10-15T11:00:01Z", flagged: false)]);
        chat.Client.EnqueueSummary(SummaryJson("SUMMARY-CLEAN-MARKER abbiamo parlato dei backup.", "RESUME-CLEAN-MARKER scegliere la cartella."));
        Assert.Equal(MemoryOutcome.Ok, (await chat.Memory.SummarizeAsync(Conversation, ChatRig.Owner, "corr-sum", CancellationToken.None)).Outcome);
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion, Conversation);

        var call = Assert.Single(chat.StrongClient.Calls);
        Assert.Contains("SUMMARY-CLEAN-MARKER", TextOf(call), StringComparison.Ordinal);
        Assert.Contains("RESUME-CLEAN-MARKER", TextOf(call), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LocalRoute_StillCarriesTheSummaryThatHoldsAConfidentialText()
    {
        SeedConfidentialIdentity();
        using var chat = StrongRig();
        chat.Store.AppendExchange(Conversation, [Owner("Una domanda normale", "2026-10-15T11:00:00Z")]);
        chat.Client.EnqueueSummary(SummaryJson("SUMMARY-MARKER il titolare crede in SENTINEL-VALUE-TEXT.", "Riparti da qui."));
        Assert.Equal(MemoryOutcome.Ok, (await chat.Memory.SummarizeAsync(Conversation, ChatRig.Owner, "corr-sum", CancellationToken.None)).Outcome);

        await chat.SendAsync(EasyQuestion, Conversation);

        var system = chat.Client.CallsOf(FakeChatClient.AnswerKind).Last().Messages.First(m => m.Role == ChatRole.System).Text!;
        Assert.Contains("SUMMARY-MARKER", system, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ApprovedStrongReAsk_StoredSummaryThatHoldsAConfidentialText_IsNotInTheCloudMessages()
    {
        SeedConfidentialIdentity();
        using var chat = StrongRig();
        chat.Store.AppendExchange(Conversation, [Owner("Una domanda normale", "2026-10-15T11:00:00Z")]);
        chat.Client.EnqueueSummary(SummaryJson("SUMMARY-MARKER il titolare crede in SENTINEL-VALUE-TEXT.", "Riparti da qui."));
        Assert.Equal(MemoryOutcome.Ok, (await chat.Memory.SummarizeAsync(Conversation, ChatRig.Owner, "corr-sum", CancellationToken.None)).Outcome);
        var asked = await chat.SendAsync(HardQuestion, Conversation);
        var approvalId = asked.Response!.ApprovalId;
        Assert.NotNull(approvalId);

        var approved = await chat.Approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        Assert.Equal(Ryzhuk.Assistant.Core.Approvals.ApprovalActionOutcome.Approved, approved.Outcome);
        var call = Assert.Single(chat.StrongClient.Calls);
        Assert.DoesNotContain("SUMMARY-MARKER", TextOf(call), StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", TextOf(call), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task StrongRoute_MemoryItemsThatHoldAConfidentialText_AreLeftOut_ButTheOwnerRulesStay()
    {
        SeedConfidentialIdentity();
        using var chat = StrongRig();
        Assert.Equal(MemoryOutcome.Ok, chat.Memory.Create(new MemoryCreateRequest("preference", "RULE-KEEP-MARKER rispondi breve", null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr-m1").Outcome);
        Assert.Equal(MemoryOutcome.Ok, chat.Memory.Create(new MemoryCreateRequest("decision", "DECISION-LEAK-MARKER il titolare crede in SENTINEL-VALUE-TEXT", "scelta", null, null), ChatRig.Owner, "corr-m2").Outcome);
        Assert.Equal(MemoryOutcome.Ok, chat.Memory.Create(new MemoryCreateRequest("preference", "RULE-LEAK-MARKER sentinel-character-text sempre", null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr-m3").Outcome);
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion);

        var call = Assert.Single(chat.StrongClient.Calls);
        Assert.Contains("RULE-KEEP-MARKER", TextOf(call), StringComparison.Ordinal);
        Assert.DoesNotContain("LEAK-MARKER", TextOf(call), StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", TextOf(call), StringComparison.OrdinalIgnoreCase);
    }

    // ---- criterion 2: the content check ----

    [Fact]
    public async Task StrongRoute_ShortIdentityTexts_DoNotDropEveryTurn_ButTheFlagStillCoversTheirAnswers()
    {
        Commit(Hashed(Entry(text: "no", why: "no", id: "v", layer: IdentityLayer.Values)), E("c", "SENTINEL-CHARACTER-TEXT", IdentityLayer.Character));
        using var chat = StrongRig();
        chat.Store.AppendExchange(Conversation,
        [
            Owner("Ho detto di no a Nino, non e un problema", "2026-10-15T11:00:00Z"),
            Assistant("Capito, non conosco nessuno ANSWER-KEEP-MARKER", "2026-10-15T11:00:01Z", flagged: false),
            Owner("Che ore sono a Roma?", "2026-10-15T11:00:02Z"),
            Assistant(Paraphrase, "2026-10-15T11:00:03Z", flagged: true),
        ]);
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion, Conversation);

        var call = Assert.Single(chat.StrongClient.Calls);
        Assert.Contains("Ho detto di no a Nino", TextOf(call), StringComparison.Ordinal);
        Assert.Contains("ANSWER-KEEP-MARKER", TextOf(call), StringComparison.Ordinal);
        Assert.DoesNotContain("PARAPHRASE-MARKER", TextOf(call), StringComparison.Ordinal);
    }

    [Fact]
    public async Task StrongRoute_FragmentInsideAnotherWord_IsNotAMatch_ButAtAWordEdgeIsOne()
    {
        SeedConfidentialIdentity();
        using var chat = StrongRig();
        chat.Store.AppendExchange(Conversation,
        [
            Owner("Parola incollata XSENTINEL-CHARACTER-TEXTX WORD-INSIDE-MARKER", "2026-10-15T11:00:00Z"),
            Owner("Con punteggiatura (SENTINEL-CHARACTER-TEXT), EDGE-MARKER", "2026-10-15T11:00:01Z"),
        ]);
        AllowStrongSpend(chat);

        await chat.SendAsync(HardQuestion, Conversation);

        var call = Assert.Single(chat.StrongClient.Calls);
        Assert.Contains("WORD-INSIDE-MARKER", TextOf(call), StringComparison.Ordinal);
        Assert.DoesNotContain("EDGE-MARKER", TextOf(call), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("no", "Ho detto di no a tutti", false)]
    [InlineData("elevenchars", "qui elevenchars qui", false)] // 11 characters: ignored
    [InlineData("twelve chars", "qui twelve chars qui", true)] // 12 characters: checked
    [InlineData("twelve chars", "qui TWELVE CHARS.", true)]
    [InlineData("twelve chars", "qui xtwelve charsx", false)]
    [InlineData("twelve chars", "qui twelve charsx", false)]
    [InlineData("twelve chars", "qui twelve", false)]
    [InlineData("  twelve chars  ", "qui twelve chars qui", true)]
    // IDENT1CB: near-copies are normalised on both sides (apostrophes, NFC/NFD accents, whitespace runs, trailing punctuation); the length floor applies to the normalised fragment.
    [InlineData("l'onesta e' tutto per me", "qui l\u2019onesta e\u2019 tutto per me qui", true)]
    [InlineData("l\u2019onesta e\u2019 tutto per me", "qui l'onesta e' tutto per me qui", true)]
    [InlineData("l'onesta e' tutto per me", "qui l\u02BConesta e\u02BC tutto per me qui", true)]
    [InlineData("la verit\u00E0 \u00E8 importante", "dico: la verita\u0300 e\u0300 importante, ok", true)]
    [InlineData("la verita\u0300 e\u0300 importante", "dico: la verit\u00E0 \u00E8 importante, ok", true)]
    [InlineData("twelve chars here", "qui twelve   chars\t here qui", true)]
    [InlineData("twelve chars here", "qui twelve\r\n chars here qui", true)]
    [InlineData("twelve chars here.", "qui twelve chars here qui", true)]
    [InlineData("twelve chars here", "qui twelve chars here!!! qui", true)]
    [InlineData("twelve chars here...", "qui TWELVE chars here\u2026", true)]
    [InlineData("twelve chars here", "qui twelve chars heres", false)]
    // IDENT1CB fix round: the 12-character floor is measured on the trimmed raw fragment, before normalising, so a 12-character entry that ends in punctuation or holds a double space is still checked.
    [InlineData("elevenchars.", "qui elevenchars qui", true)]
    [InlineData("eleven  char", "qui eleven char qui", true)]
    [InlineData("Mai mentire!", "Lui ha detto: mai mentire, mai", true)]
    [InlineData("  elevenchars ", "qui elevenchars qui", false)] // 11 characters once trimmed: ignored
    [InlineData("!!!!!!!!!!!!", "qui !!!! qui", false)] // nothing left after normalising: never matches
    // Invisible characters and fullwidth forms (the text and the fragment are folded alike).
    [InlineData("twelve chars here", "qui twe\u200Blve chars here qui", true)]
    [InlineData("twelve chars here", "qui twelve cha\u00ADrs here qui", true)]
    [InlineData("twelve chars here", "qui twelve chars\uFE0F here qui", true)]
    [InlineData("twelve chars here", "qui twelve chars\uDB40\uDD00 here qui", true)]
    [InlineData("twelve chars here", "qui twelve \u200B chars here qui", true)]
    [InlineData("twelve chars here", "qui twelve\nchars here qui", true)]
    [InlineData("twelve chars here", "qui \uFF54\uFF57\uFF45\uFF4C\uFF56\uFF45 \uFF43\uFF48\uFF41\uFF52\uFF53 \uFF48\uFF45\uFF52\uFF45 qui", true)]
    [InlineData("\uFF54\uFF57\uFF45\uFF4C\uFF56\uFF45 \uFF43\uFF48\uFF41\uFF52\uFF53 \uFF48\uFF45\uFF52\uFF45", "qui twelve chars here qui", true)]
    [InlineData("twe\u200Blve cha\u00ADrs here", "qui twelve chars here qui", true)]
    [InlineData("twelve chars here", "qui twelve \u200Bchars heres qui", false)]
    [InlineData("l'onesta e' tutto per me", "qui l\u2019onesta e\u2019 tuttox per me qui", false)]
    // IDENT1CB fix round 2: removing trailing punctuation exposes a space, which is trimmed too (a fixed point of punctuation and whitespace).
    [InlineData("Onest\u00e0 prima di tutto !", "ricorda: onest\u00e0 prima di tutto!", true)]
    [InlineData("Onest\u00e0 prima di tutto !", "ricorda: onest\u00e0 prima di tutto.", true)]
    [InlineData("Onest\u00e0 prima di tutto !", "ricorda: onest\u00e0 prima di tutto,", true)]
    [InlineData("Onest\u00e0 prima di tutto !", "ricorda: onest\u00e0 prima di tutto :)", true)]
    [InlineData("Onest\u00e0 prima di tutto !", "ricorda: onest\u00e0 prima di tutto \u2026", true)]
    [InlineData("Onest\u00e0 prima di tutto !", "ricorda: onest\u00e0 prima di tutto ! ! .", true)]
    [InlineData("Onest\u00e0 prima di tutto", "ricorda: onest\u00e0 prima di tutto !", true)]
    // The 12-character floor ignores invisible characters: "a" plus eleven zero-width spaces is one character.
    [InlineData("a\u200b\u200b\u200b\u200b\u200b\u200b\u200b\u200b\u200b\u200b\u200b", "qui a qui", false)]
    [InlineData("a\u200b\u200b\u200b\u200b\u200b\u200b\u200b\u200b\u200b\u200b\u200b", "qui a\u200b qui", false)]
    [InlineData("\u200b twelve chars \u200b", "qui twelve chars qui", true)]
    public void ConfidentialText_Holds_IgnoresShortFragments_AndMatchesOnWordBoundaries(string fragment, string text, bool expected)
    {
        Assert.Equal(expected, ConfidentialText.Holds(text, [fragment]));
    }

    [Fact]
    public void ConfidentialText_Normalise_IsIdempotent_OverOddSamples()
    {
        string[] samples =
        [
            "", " ", "!", " ! ", "Onestà prima di tutto !", "tutto . . .", "tutto …", "tutto … !", "tutto ​!​ ", "tutto !​",
            "tutto 😀", "tutto 😀 !", "tutto ! 😀 !", "ＡＢＣ ！", "a ​ , ​ . ", "x️ !", "x ️️ ,", "\t\r\n ! \t",
            "twelve chars here :)", "(twelve chars here)", "\"quoted text\" ,", "tutto ！！ ．",
        ];

        foreach (var sample in samples)
        {
            var once = ConfidentialText.Normalise(sample);
            Assert.True(once == ConfidentialText.Normalise(once), $"not idempotent for [{sample}]: once=[{once}] twice=[{ConfidentialText.Normalise(once)}]");
            Assert.True(once.Length == 0 || (!char.IsWhiteSpace(once[^1]) && !char.IsPunctuation(once[^1])), $"trailing space or punctuation left for [{sample}]: [{once}]");
        }
    }

    [Fact]
    public void ConfidentialText_Holds_FindsALaterOccurrenceAfterAnInnerWordMatch_AndNeverThrowsOnOddInput()
    {
        Assert.True(ConfidentialText.Holds("xtwelve chars e poi twelve chars", ["twelve chars"]));
        Assert.False(ConfidentialText.Holds("", ["twelve chars"]));
        Assert.False(ConfidentialText.Holds("qualcosa", []));
        Assert.False(ConfidentialText.Holds("twelve chars", [""]));
        Assert.True(ConfidentialText.Holds("a\0b twelve chars\r\n", ["twelve chars"]));
    }
}
