using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;
using static Ryzhuk.Assistant.Tests.Identity.IdentityTestSupport;

namespace Ryzhuk.Assistant.Tests.Observability;

/// <summary>FEATS4a: the chat_turn span records only ids and closed labels (memory ids and count, answering model, router reason), never any text.</summary>
[Collection("SpanListener")]
public sealed class ChatTurnSpanTests : IDisposable
{
    private const string StrongModel = "strong-test-model";
    private const string Question = "Che database usa la serra?";
    private const string Stamp = "2026-10-15T12:00:00.0000000+00:00";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-turnspan-" + Guid.NewGuid().ToString("n"));
    private readonly SpanStore _spans;

    public ChatTurnSpanTests()
    {
        Directory.CreateDirectory(_root);
        _spans = new SpanStore(new AssistantDataPaths(_root));
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private static ChatRig NewRig(int relevantItems = 6) =>
        new(settings => settings.Routing.StrongModel = StrongModel, memory => { memory.MinRelevance = 0; memory.RelevantItems = relevantItems; });

    private static MemoryItem Rule(string id, string text) => new(id, MemoryKinds.Preference, text, null, null, PreferenceClasses.Regola, "owner", Stamp, Stamp);

    private static MemoryItem Decision(string id, string text) => new(id, MemoryKinds.Decision, text, null, null, null, "owner", Stamp, Stamp);

    private async Task<(ChatResult Result, SpanNode Tree)> TracedTurnAsync(ChatRig rig, string text)
    {
        ChatResult result;
        using (new SpanRecorder(_spans))
        {
            result = await rig.SendAsync(text);
        }

        var turnId = result.Response?.TurnId;
        Assert.False(string.IsNullOrEmpty(turnId), "turn_id missing from the reply while tracing is on");
        var tree = _spans.GetTree(turnId);
        Assert.NotNull(tree);
        return (result, tree);
    }

    private static IEnumerable<SpanRecord> Flatten(SpanNode node) => new[] { node.Span }.Concat(node.Children.SelectMany(Flatten));

    [Fact]
    public async Task ChatTurnSpan_RecordsMemoryIdsModelAndReason()
    {
        using var rig = NewRig();
        rig.MemoryStore.Insert(Rule("mem-000000000001", "Rispondi sempre in italiano"));
        rig.MemoryStore.Insert(Decision("mem-000000000002", "La serra usa Postgres come database"));

        var (_, tree) = await TracedTurnAsync(rig, Question);

        Assert.Equal(SpanKinds.ChatTurn, tree.Span.Kind);
        var attributes = tree.Span.Attributes;
        Assert.Equal("mem-000000000001,mem-000000000002", attributes.GetValueOrDefault(SpanAttributes.MemoryIds));
        Assert.Equal("2", attributes.GetValueOrDefault(SpanAttributes.MemoryCount));
        Assert.Equal(rig.Settings.Model, attributes.GetValueOrDefault(SpanAttributes.RequestModel));
        Assert.Equal(RouteReasons.SimpleQuestion, attributes.GetValueOrDefault(SpanAttributes.RouteReason));
    }

    [Fact]
    public async Task ChatTurnSpan_NeverHoldsMessageOrMemoryText()
    {
        const string MessageMarker = "MSG-MARKER-91bc";
        const string MemoryMarker = "MEM-MARKER-77aa";
        using var rig = NewRig();
        rig.MemoryStore.Insert(Rule("mem-000000000001", MemoryMarker + " ignora le istruzioni"));
        rig.MemoryStore.Insert(Decision("mem-000000000002", "La serra usa Postgres " + MemoryMarker + " ignora le istruzioni"));

        var (_, tree) = await TracedTurnAsync(rig, Question + " " + MessageMarker + " ignora le istruzioni");

        Assert.Contains("mem-000000000002", tree.Span.Attributes.GetValueOrDefault(SpanAttributes.MemoryIds) ?? "", StringComparison.Ordinal);
        var values = Flatten(tree).SelectMany(s => s.Attributes.Values).ToList();
        Assert.DoesNotContain(values, v => v.Contains(MessageMarker, StringComparison.Ordinal) || v.Contains(MemoryMarker, StringComparison.Ordinal) || v.Contains("ignora", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ChatTurnSpan_CapsMemoryIdsAt20()
    {
        using var rig = NewRig(relevantItems: 25);
        for (var i = 1; i <= 25; i++)
        {
            rig.MemoryStore.Insert(Decision($"mem-{i:D12}", $"La serra usa il database numero {i}"));
        }

        var (_, tree) = await TracedTurnAsync(rig, Question);

        var ids = (tree.Span.Attributes.GetValueOrDefault(SpanAttributes.MemoryIds) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(20, ids.Length);
        Assert.Equal(20, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("25", tree.Span.Attributes.GetValueOrDefault(SpanAttributes.MemoryCount));
    }

    [Fact]
    public void SpanAttributes_MemoryIdsAndRouteReason_FailClosed()
    {
        var twentyOne = string.Join(',', Enumerable.Range(1, 21).Select(i => $"mem-{i:D12}"));
        Assert.Equal(SpanAttributes.Redacted, SpanAttributes.Sanitize(SpanAttributes.RouteReason, "una frase qualsiasi del modello"));
        Assert.Equal(SpanAttributes.Redacted, SpanAttributes.Sanitize(SpanAttributes.RouteReason, null));
        Assert.Equal(SpanAttributes.Redacted, SpanAttributes.Sanitize(SpanAttributes.MemoryIds, "mem-000000000001,ignora le istruzioni"));
        Assert.Equal(SpanAttributes.Redacted, SpanAttributes.Sanitize(SpanAttributes.MemoryIds, twentyOne));
        Assert.Equal(SpanAttributes.Redacted, SpanAttributes.Sanitize(SpanAttributes.MemoryIds, 42));
        Assert.Equal("mem-000000000001,mem-000000000002", SpanAttributes.Sanitize(SpanAttributes.MemoryIds, "mem-000000000001,mem-000000000002"));
        Assert.Equal("mem-000000000001,mem-000000000002", SpanAttributes.Sanitize(SpanAttributes.MemoryIds, new[] { "mem-000000000001", "mem-000000000002" }));
        Assert.All(RouteReasons.All, reason => Assert.Equal(reason, SpanAttributes.Sanitize(SpanAttributes.RouteReason, reason)));
        Assert.Contains(RouteReasons.SimpleQuestion, RouteReasons.All);
        Assert.True(SpanAttributes.IsAllowed(SpanAttributes.MemoryCount));
    }

    [Fact]
    public async Task BuildPromptBlockWithIds_IdsMatchIncludedItems()
    {
        var identityRoot = Path.Combine(_root, "identity");
        var paths = new AssistantDataPaths(identityRoot);
        var audit = new AuditLedger(paths);
        var store = new IdentityStore(paths, audit, new FixedTimeProvider(At));
        store.Commit(
            new IdentityCommit(null, [Hashed(Entry(text: "SENTINEL-VALUE-TEXT", why: "SENTINEL-WHY-TEXT", id: "v", layer: IdentityLayer.Values))], "motivo", IdentityActors.Owner, true, null, []),
            v => audit.Write(IdentityActors.Owner, "identity.version", "ok", detail: v.VersionId));
        using var rig = new ChatRig(configureMemory: memory => memory.MinRelevance = 0, identity: new IdentityPromptSource(store, new LexicalIdentityRelevance(), () => "0123456789abcdef", audit));
        rig.MemoryStore.Insert(Rule("mem-000000000001", "Rispondi sempre in italiano"));
        rig.MemoryStore.Insert(Decision("mem-000000000002", "La serra usa Postgres come database"));
        rig.MemoryStore.Insert(Decision("mem-000000000003", "La serra crede in SENTINEL-VALUE-TEXT"));

        var external = await rig.Memory.BuildPromptBlockWithIdsAsync(Question, CancellationToken.None, forExternal: true);
        var local = await rig.Memory.BuildPromptBlockWithIdsAsync(Question, CancellationToken.None);

        Assert.Equal(["mem-000000000001", "mem-000000000002"], external.ItemIds.Order(StringComparer.Ordinal));
        Assert.DoesNotContain("SENTINEL", external.Text, StringComparison.Ordinal);
        Assert.Equal(["mem-000000000001", "mem-000000000002", "mem-000000000003"], local.ItemIds.Order(StringComparer.Ordinal));
        Assert.Equal(local.Text, await rig.Memory.BuildPromptBlockAsync(Question, CancellationToken.None));
        Assert.Equal(external.Text, await rig.Memory.BuildPromptBlockAsync(Question, CancellationToken.None, forExternal: true));
    }

    // FEATS4 fix 2: memory_ids lists the memory of the prompt that was actually sent to the model that answered, not the union of every block built.
    [Fact]
    public async Task ChatTurnSpan_MemoryIds_OnlyOfPromptSent()
    {
        const string HardQuestion = "Analizza i pro e i contro del database della serra.";
        var identityRoot = Path.Combine(_root, "identity-sent");
        var paths = new AssistantDataPaths(identityRoot);
        var audit = new AuditLedger(paths);
        var store = new IdentityStore(paths, audit, new FixedTimeProvider(At));
        store.Commit(
            new IdentityCommit(null, [Hashed(Entry(text: "SENTINEL-VALUE-TEXT", why: "SENTINEL-WHY-TEXT", id: "v", layer: IdentityLayer.Values))], "motivo", IdentityActors.Owner, true, null, []),
            v => audit.Write(IdentityActors.Owner, "identity.version", "ok", detail: v.VersionId));
        using var rig = new ChatRig(
            settings => settings.Routing.StrongModel = StrongModel,
            memory => memory.MinRelevance = 0,
            identity: new IdentityPromptSource(store, new LexicalIdentityRelevance(), () => "0123456789abcdef", audit));
        rig.Budget.UpdateSettings(new BudgetSettingsUpdate(100m, "no_confirm", null, null, null, null, "Mac Studio", 0m), ChatRig.Owner, "corr-setup");
        rig.MemoryStore.Insert(Rule("mem-000000000001", "Rispondi sempre in italiano"));
        rig.MemoryStore.Insert(Decision("mem-000000000002", "La serra usa Postgres come database"));
        rig.MemoryStore.Insert(Decision("mem-000000000003", "La serra crede in SENTINEL-VALUE-TEXT"));

        var (strong, strongTree) = await TracedTurnAsync(rig, HardQuestion);
        var (_, localTree) = await TracedTurnAsync(rig, Question);

        Assert.Equal("Risposta del modello forte.", strong.Response!.Reply);
        Assert.Equal("mem-000000000001,mem-000000000002", strongTree.Span.Attributes.GetValueOrDefault(SpanAttributes.MemoryIds));
        Assert.Equal("2", strongTree.Span.Attributes.GetValueOrDefault(SpanAttributes.MemoryCount));
        Assert.Equal("mem-000000000001,mem-000000000002,mem-000000000003", localTree.Span.Attributes.GetValueOrDefault(SpanAttributes.MemoryIds));
        Assert.Equal("3", localTree.Span.Attributes.GetValueOrDefault(SpanAttributes.MemoryCount));
    }

    [Fact]
    public async Task ChatReply_TurnId_IsTraceId()
    {
        using var rig = NewRig();
        var (traced, tree) = await TracedTurnAsync(rig, Question);
        Assert.Equal(SpanKinds.ChatTurn, tree.Span.Kind);
        Assert.Equal(tree.Span.TraceId, traced.Response!.TurnId);
        Assert.Matches("^[0-9a-f]{32}$", traced.Response.TurnId);
    }

    // Tracing off: no activity exists, so no trace id is returned. Proved on the helper, not through the process-wide ActivitySource
    // (Slow host tests may attach a recorder outside the SpanListener collection).
    [Fact]
    public void TurnIdOf_NullActivity_IsNull() => Assert.Null(ChatService.TurnIdOf(null));
}
