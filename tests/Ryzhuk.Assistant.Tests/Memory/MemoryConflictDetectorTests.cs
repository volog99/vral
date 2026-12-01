using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>
/// FEATM1A: the background check of a new owner memory against its nearest neighbours, with a closed verdict of the LOCAL model
/// recorded under a replay key. Scripted client and embedder: no network, no Ollama.
/// </summary>
public sealed class MemoryConflictDetectorTests : IDisposable
{
    private const string Sentinel = "SENTINEL-CONFLICT-4e82b1";
    private const string Now = "2026-11-28T10:00:00.0000000+00:00";
    private const string Earlier = "2026-11-27T10:00:00.0000000+00:00";
    private const string Later = "2026-11-29T10:00:00.0000000+00:00";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-conflict-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly ConflictClient _client = new();
    private readonly ScriptedEmbedder _embedder = new();
    private readonly ChatSettings _settings = new();

    public MemoryConflictDetectorTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        Store = new MemoryStore(_paths);
    }

    private MemoryStore Store { get; }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private MemoryItem? _pendingNew;

    private MemoryConflictDetector NewDetector(TimeSpan? timeout = null)
    {
        // The memory under check is inserted last (older = inserted before it), however early a test creates it.
        if (_pendingNew is { } pending)
        {
            Store.Insert(pending);
            _pendingNew = null;
        }

        return new(Store, new MemoryRanker(Store, _embedder), new ChatModelInvoker(_client, _settings), timeout);
    }

    // The memory under check is created at Now; its neighbours are older (Earlier) unless a test says otherwise.
    private MemoryItem AddNew(string id, string text, float[]? vector = null) => Add(id, text, vector: vector, createdAt: Now, defer: true);

    private MemoryItem Add(string id, string text, string area = MemoryAreas.Owner, string form = MemoryForms.Preference, float[]? vector = null, string createdAt = Earlier, bool defer = false)
    {
        var item = new MemoryItem(id, MemoryKinds.Preference, text, null, null, PreferenceClasses.Preferenza, "owner", createdAt, createdAt, ValidFrom: createdAt, Area: area, Form: form);
        if (defer)
        {
            _pendingNew = item;
        }
        else
        {
            Store.Insert(item);
        }

        if (vector is not null)
        {
            _embedder.Vectors[MemoryRanker.EmbedText(item)] = vector;
        }

        return item;
    }

    // ------------------------------------------------------------------ 1. parser

    [Theory]
    [InlineData("""{"verdict":"stesso"}""", "stesso")]
    [InlineData("""{"verdict":"contraddice"}""", "contraddice")]
    [InlineData("""{"verdict":"precisa"}""", "precisa")]
    [InlineData("""{"verdict":"scollegato"}""", "scollegato")]
    [InlineData("<think>forse</think>{\"verdict\":\"contraddice\"}", "contraddice")]
    [InlineData("```json\n{\"verdict\":\"stesso\"}\n```", "stesso")]
    [InlineData("﻿{\"verdict\":\"precisa\"}", "precisa")]
    [InlineData(null, "scollegato")]
    [InlineData("", "scollegato")]
    [InlineData("   ", "scollegato")]
    [InlineData("contraddice", "scollegato")]
    [InlineData("non e' JSON", "scollegato")]
    [InlineData("{}", "scollegato")]
    [InlineData("""{"other":"stesso"}""", "scollegato")]
    [InlineData("""{"verdict":"forse"}""", "scollegato")]
    [InlineData("""{"verdict":"Stesso"}""", "scollegato")]
    [InlineData("""{"verdict":" stesso"}""", "scollegato")]
    [InlineData("""{"verdict":5}""", "scollegato")]
    [InlineData("""{"verdict":null}""", "scollegato")]
    [InlineData("""{"verdict":["stesso"]}""", "scollegato")]
    [InlineData("""["stesso"]""", "scollegato")]
    public void ParseVerdict_ClosedValues_And_Garbage(string? text, string expected) =>
        Assert.Equal(expected, MemoryConflictDetector.ParseVerdict(text));

    [Fact]
    public void ProductionConstants_AreTheDocumentedOnes()
    {
        Assert.Equal(5, MemoryConflictDetector.Neighbours);
        Assert.Equal(0.80, MemoryConflictDetector.SimilarityThreshold);
        Assert.Equal(TimeSpan.FromSeconds(20), MemoryConflictDetector.ModelTimeout);
        Assert.Equal(["stesso", "contraddice", "precisa", "scollegato"], new[] { MemoryConflictVerdicts.Same, MemoryConflictVerdicts.Contradicts, MemoryConflictVerdicts.Refines, MemoryConflictVerdicts.Unrelated });
    }

    // ------------------------------------------------------------------ 2. loopback only

    [Theory]
    [InlineData("http://example.com:11434")]
    [InlineData("http://10.0.0.5:11434")]
    [InlineData("https://api.ollama.example/")]
    public async Task CheckAsync_NonLoopbackEndpoint_NeverCallsModel(string endpoint)
    {
        _settings.OllamaBaseUrl = endpoint;
        var created = AddNew("mem-conflict-new1", "caffè nuovo", vector: [1, 0]);
        var near = Add("mem-conflict-old1", "caffè vecchio", vector: [4, 3]);
        _client.Reply = """{"verdict":"contraddice"}""";

        var records = await NewDetector().CheckAsync(created, CancellationToken.None);

        Assert.Equal(0, _client.CallCount);
        var record = Assert.Single(records);
        Assert.Equal((near.Id, "scollegato", "none"), (record.OtherId, record.Verdict, record.Model));
        Assert.Equal(records, Store.ListConflictVerdicts());
    }

    [Fact]
    public async Task CheckAsync_LoopbackEndpoint_CallsTheLocalModelWithTheClosedSchema()
    {
        var created = AddNew("mem-conflict-new1", "caffè nuovo", vector: [1, 0]);
        var near = Add("mem-conflict-old1", "caffè vecchio", vector: [4, 3]);
        _client.Reply = """{"verdict":"contraddice"}""";

        var records = await NewDetector().CheckAsync(created, CancellationToken.None);

        var call = Assert.Single(_client.Calls);
        var format = Assert.IsType<ChatResponseFormatJson>(call.Options?.ResponseFormat);
        var allowed = format.Schema!.Value.GetProperty("properties").GetProperty("verdict").GetProperty("enum").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal(["stesso", "contraddice", "precisa", "scollegato"], allowed);
        Assert.Equal(_settings.Model, call.Options!.ModelId);
        var record = Assert.Single(records);
        Assert.Equal((created.Id, near.Id, "contraddice", _settings.Model), (record.NewId, record.OtherId, record.Verdict, record.Model));
        Assert.Equal(MemoryConflictDetector.ReplayKey(created.Id, created.Text, near.Id, near.Text, _settings.Model, "contraddice"), record.ReplayKey);
    }

    // ------------------------------------------------------------------ 3. failures never block

    [Fact]
    public async Task CheckAsync_Timeout_IsUnrelated()
    {
        var created = AddNew("mem-conflict-new1", "caffè nuovo", vector: [1, 0]);
        Add("mem-conflict-old1", "caffè vecchio", vector: [4, 3]);
        _client.Hang = true;

        var records = await NewDetector(TimeSpan.FromMilliseconds(150)).CheckAsync(created, CancellationToken.None);

        var record = Assert.Single(records);
        Assert.Equal(("scollegato", "none"), (record.Verdict, record.Model));
        Assert.Equal(records, Store.ListConflictVerdicts());
    }

    [Fact]
    public async Task CheckAsync_CallerCancelled_Throws_AndRecordsNothing()
    {
        var created = AddNew("mem-conflict-new1", "caffè nuovo", vector: [1, 0]);
        Add("mem-conflict-old1", "caffè vecchio", vector: [4, 3]);
        _client.Hang = true;
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NewDetector().CheckAsync(created, cts.Token));

        Assert.Empty(Store.ListConflictVerdicts());
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("""{"verdict":"forse"}""")]
    public async Task CheckAsync_UnreadableReply_IsUnrelated(string reply)
    {
        var created = AddNew("mem-conflict-new1", "caffè nuovo", vector: [1, 0]);
        Add("mem-conflict-old1", "caffè vecchio", vector: [4, 3]);
        _client.Reply = reply;

        var record = Assert.Single(await NewDetector().CheckAsync(created, CancellationToken.None));

        Assert.Equal("scollegato", record.Verdict);
    }

    [Fact]
    public async Task Create_ModelThrows_SaveNotBlocked()
    {
        using var rig = new ChatRig();
        rig.Client.FailAll = new HttpRequestException("ollama down");
        await Settled(rig, Create(rig, "ufficio: lunedì"));

        var result = Create(rig, "ufficio: martedì");
        await Assert.IsAssignableFrom<Task>(rig.Memory.LastConflictCheck);

        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        Assert.Equal("ufficio: martedì", rig.MemoryStore.Get(result.Item!.Id)!.Text);
        var record = Assert.Single(rig.MemoryStore.ListConflictVerdicts());
        Assert.Equal((result.Item.Id, "scollegato", "none"), (record.NewId, record.Verdict, record.Model));
    }

    [Fact]
    public async Task Create_HangingModel_SaveReturnsBeforeCheck()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.Gate = gate.Task;
        using var rig = new ChatRig(memoryClient: _client);
        await Settled(rig, Create(rig, "ufficio: lunedì"));

        // If the save awaited the check it would sit on the gate: the bounded wait turns that regression into a failure instead of a hang.
        var result = await Task.Run(() => Create(rig, "ufficio: martedì")).WaitAsync(TimeSpan.FromSeconds(10));
        await _client.Arrived.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        Assert.Equal("ufficio: martedì", rig.MemoryStore.Get(result.Item!.Id)!.Text);
        var check = rig.Memory.LastConflictCheck!;
        Assert.False(check.IsCompleted);
        Assert.Empty(rig.MemoryStore.ListConflictVerdicts());

        gate.SetException(new HttpRequestException("ollama hung then failed"));
        await check.WaitAsync(TimeSpan.FromSeconds(10));

        var record = Assert.Single(rig.MemoryStore.ListConflictVerdicts());
        Assert.Equal((result.Item.Id, "scollegato", "none"), (record.NewId, record.Verdict, record.Model));
    }

    [Fact]
    public async Task ConflictChecks_RunOneAtATime()
    {
        _client.Delay = TimeSpan.FromMilliseconds(150);
        using var rig = new ChatRig(memoryClient: _client);
        await Settled(rig, Create(rig, "ufficio: lunedì"));

        Create(rig, "ufficio: martedì");
        var first = rig.Memory.LastConflictCheck!;
        Create(rig, "ufficio: mercoledì");
        var second = rig.Memory.LastConflictCheck!;
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(_client.CallCount >= 2, "both checks must reach the model for the test to mean something");
        Assert.Equal(1, _client.MaxConcurrent);
    }

    [Fact]
    public async Task Create_SameSubjectDifferentValue_GoesToTheModelEvenBelowTheThreshold()
    {
        using var rig = new ChatRig();
        rig.Client.Answer = """{"verdict":"contraddice"}""";
        var first = await Settled(rig, Create(rig, "ufficio: lunedì"));

        var second = Create(rig, "ufficio: martedì").Item!;
        await rig.Memory.LastConflictCheck!;

        var record = Assert.Single(rig.MemoryStore.ListConflictVerdicts());
        Assert.Equal((second.Id, first.Id, "contraddice"), (record.NewId, record.OtherId, record.Verdict));
    }

    [Fact]
    public async Task Create_ModelAnswers_ResultIsTheSameAsWithoutCheck()
    {
        using var rig = new ChatRig();
        rig.Client.Answer = """{"verdict":"stesso"}""";
        await Settled(rig, Create(rig, "ufficio: lunedì"));

        var result = Create(rig, "ufficio: martedì");
        await rig.Memory.LastConflictCheck!;

        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        Assert.Equal(2, rig.MemoryStore.List(MemoryKinds.Preference).Count);
        Assert.All(rig.MemoryStore.List(), i => Assert.Equal(MemoryStates.Active, i.State));
    }

    // ------------------------------------------------------------------ 4. replay key

    [Fact]
    public void ReplayKey_Stable_And_FieldSensitive()
    {
        const string NewText = "Il caffè è senza zucchero";
        const string OtherText = "Il caffè è con lo zucchero";
        var key = MemoryConflictDetector.ReplayKey("mem-a", NewText, "mem-b", OtherText, "qwen3.5:4b", "contraddice");

        Assert.Equal(key, MemoryConflictDetector.ReplayKey("mem-a", NewText, "mem-b", OtherText, "qwen3.5:4b", "contraddice"));
        Assert.Matches("^[0-9a-f]{64}$", key);
        Assert.DoesNotContain("caffè", key, StringComparison.Ordinal);
        Assert.DoesNotContain("mem-a", key, StringComparison.Ordinal);
        string[] others =
        [
            MemoryConflictDetector.ReplayKey("mem-x", NewText, "mem-b", OtherText, "qwen3.5:4b", "contraddice"),
            MemoryConflictDetector.ReplayKey("mem-a", NewText + ".", "mem-b", OtherText, "qwen3.5:4b", "contraddice"),
            MemoryConflictDetector.ReplayKey("mem-a", NewText, "mem-x", OtherText, "qwen3.5:4b", "contraddice"),
            MemoryConflictDetector.ReplayKey("mem-a", NewText, "mem-b", OtherText + ".", "qwen3.5:4b", "contraddice"),
            MemoryConflictDetector.ReplayKey("mem-a", NewText, "mem-b", OtherText, "other-model", "contraddice"),
            MemoryConflictDetector.ReplayKey("mem-a", NewText, "mem-b", OtherText, "qwen3.5:4b", "stesso"),
        ];
        Assert.All(others, other => Assert.NotEqual(key, other));
        Assert.Equal(others.Length, others.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void ReplayKey_MovingCharactersBetweenFields_ChangesTheKey()
    {
        var one = MemoryConflictDetector.ReplayKey("mem-a", "ab", "mem-b", "c", "m", "stesso");
        var two = MemoryConflictDetector.ReplayKey("mem-a", "a", "mem-b", "bc", "m", "stesso");
        var three = MemoryConflictDetector.ReplayKey("mem-a", "ab", "mem-bc", string.Empty, "m", "stesso");
        var four = MemoryConflictDetector.ReplayKey("mem-a", "ab", "mem-b", "c", "mstesso", string.Empty);

        Assert.Equal(4, new[] { one, two, three, four }.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task CheckAsync_SameInputsTwice_StoresOneRow()
    {
        var created = AddNew("mem-conflict-new1", "caffè nuovo", vector: [1, 0]);
        Add("mem-conflict-old1", "caffè vecchio", vector: [4, 3]);
        _client.Reply = """{"verdict":"precisa"}""";
        var detector = NewDetector();

        var results = await Task.WhenAll(detector.CheckAsync(created, CancellationToken.None), detector.CheckAsync(created, CancellationToken.None));

        Assert.Equal(results[0].Single().ReplayKey, results[1].Single().ReplayKey);
        Assert.Single(Store.ListConflictVerdicts());
    }

    // ------------------------------------------------------------------ 5. threshold

    [Fact]
    public async Task CheckAsync_ThresholdBoundary()
    {
        Add("mem-conflict-below", "caffè sotto", vector: [4, 3.1f]);
        var atThreshold = Add("mem-conflict-equal", "caffè uguale", vector: [4, 3]);
        var created = AddNew("mem-conflict-new1", "caffè nuovo", vector: [1, 0]);
        _client.Reply = """{"verdict":"stesso"}""";

        var record = Assert.Single(await NewDetector().CheckAsync(created, CancellationToken.None));

        Assert.Equal(1, _client.CallCount);
        Assert.Equal(atThreshold.Id, record.OtherId);
    }

    // ------------------------------------------------------------------ 6. neighbours

    [Fact]
    public async Task CheckAsync_PicksAtMostFiveSameAreaAndForm()
    {
        var created = AddNew("mem-conflict-new1", "caffè nuovo", vector: [1, 0]);
        for (var k = 1; k <= 7; k++)
        {
            Add($"mem-conflict-same{k}", $"caffè vicino{k}", vector: [10, k]);
        }

        Add("mem-conflict-area", "caffè altra area", area: MemoryAreas.Projects, vector: [1, 0]);
        Add("mem-conflict-form", "caffè altra forma", form: MemoryForms.Decision, vector: [1, 0]);
        _client.Reply = """{"verdict":"scollegato"}""";

        var records = await NewDetector().CheckAsync(created, CancellationToken.None);

        Assert.Equal(5, records.Count);
        Assert.Equal(5, _client.CallCount);
        Assert.Equal(
            ["mem-conflict-same1", "mem-conflict-same2", "mem-conflict-same3", "mem-conflict-same4", "mem-conflict-same5"],
            records.Select(r => r.OtherId).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(records, r => r.OtherId == created.Id);
    }

    [Fact]
    public async Task CheckAsync_OlderByInsertOrder_NotByTimestamp()
    {
        // Inserted before the new memory but stamped later, and inserted after it but stamped earlier: only the insert order counts.
        var before = Add("mem-conflict-z-before", "caffè prima", vector: [4, 3], createdAt: Later);
        var created = Add("mem-conflict-m", "caffè nuovo", vector: [1, 0], createdAt: Now);
        Add("mem-conflict-a-after", "caffè dopo", vector: [4, 3], createdAt: Earlier);
        _client.Reply = """{"verdict":"scollegato"}""";

        var records = await NewDetector().CheckAsync(created, CancellationToken.None);

        Assert.Equal([before.Id], records.Select(r => r.OtherId));
        Assert.Equal(1, _client.CallCount);
    }

    [Fact]
    public async Task CheckAsync_NoCandidates_NoCallAndNoRecord()
    {
        var created = AddNew("mem-conflict-new1", "caffè nuovo", vector: [1, 0]);
        Add("mem-conflict-other", "tutt'altro argomento", vector: [1, 0]);

        Assert.Empty(await NewDetector().CheckAsync(created, CancellationToken.None));

        Assert.Equal(0, _client.CallCount);
    }

    // ------------------------------------------------------------------ 7. table

    [Fact]
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test: literal SQL, no external input.")]
    public async Task ConflictVerdictTable_StoresNoText_MigrationIdempotent()
    {
        var created = AddNew("mem-conflict-new1", Sentinel + " nuovo", vector: [1, 0]);
        Add("mem-conflict-old1", Sentinel + " vecchio", vector: [4, 3]);
        _client.Reply = """{"verdict":"contraddice"}""";
        await NewDetector().CheckAsync(created, CancellationToken.None);

        using (var raw = Raw())
        {
            Assert.Equal(["replay_key", "new_id", "other_id", "verdict", "model", "created_at"], Strings(raw, "SELECT name FROM pragma_table_info('memory_conflict_verdicts') ORDER BY cid"));
            Assert.Equal(5, Scalar(raw, "SELECT MAX(version) FROM memory_schema"));
            var dump = Strings(raw, "SELECT replay_key || '|' || new_id || '|' || other_id || '|' || verdict || '|' || model || '|' || created_at FROM memory_conflict_verdicts");
            Assert.Single(dump);
            Assert.DoesNotContain(Sentinel, dump[0], StringComparison.Ordinal);
            Assert.DoesNotContain("nuovo", dump[0], StringComparison.Ordinal);
        }

        // A reopen changes nothing; an older database (version 4, no table) gains it without losing the memory items.
        _ = new MemoryStore(_paths);
        using (var raw = Raw())
        {
            Assert.Equal(1, Scalar(raw, "SELECT COUNT(*) FROM memory_schema"));
            Assert.Equal(1, Scalar(raw, "SELECT COUNT(*) FROM memory_conflict_verdicts"));
            Run(raw, "DROP TABLE memory_conflict_verdicts");
            Run(raw, "UPDATE memory_schema SET version = 4");
        }

        var upgraded = new MemoryStore(_paths);
        upgraded.InsertConflictVerdict(new MemoryConflictRecord("key", "mem-a", "mem-b", "stesso", "m", Now));
        upgraded.InsertConflictVerdict(new MemoryConflictRecord("key", "mem-a", "mem-b", "precisa", "m", Now));
        _ = new MemoryStore(_paths);

        using var check = Raw();
        Assert.Equal(5, Scalar(check, "SELECT MAX(version) FROM memory_schema"));
        Assert.Equal(1, Scalar(check, "SELECT COUNT(*) FROM memory_schema"));
        var kept = Assert.Single(upgraded.ListConflictVerdicts());
        Assert.Equal("stesso", kept.Verdict);
        Assert.Equal(2, upgraded.List().Count);
    }

    // ------------------------------------------------------------------ 8. origin

    [Fact]
    public async Task Create_NonOwnerOrigin_NoConflictCheck()
    {
        using var rig = new ChatRig();
        rig.Client.Answer = """{"verdict":"contraddice"}""";
        var seeded = Create(rig, "ufficio: lunedì").Item!;
        var ownerCheck = Assert.IsAssignableFrom<Task>(rig.Memory.LastConflictCheck);
        await ownerCheck;
        var callsBefore = rig.Client.Calls.Count;

        var denied = rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, "ufficio: martedì", null, null, PreferenceClasses.Preferenza), ChatRig.Untrusted, "corr-conflict");
        rig.Memory.RecordConfirmedProposal(Proposal("ufficio: mercoledì"), ChatRig.Untrusted, "corr-conflict");
        rig.Memory.RecordConfirmedProposal(Proposal("ufficio: giovedì"), new ActionOrigin { Type = ActionOriginType.OwnerCommand, BelowConfidenceThreshold = true }, "corr-conflict");

        Assert.NotEqual(MemoryOutcome.Ok, denied.Outcome);
        Assert.Equal(callsBefore, rig.Client.Calls.Count);
        Assert.DoesNotContain(rig.MemoryStore.ListConflictVerdicts(), r => r.NewId != seeded.Id);
        Assert.Same(ownerCheck, rig.Memory.LastConflictCheck);
    }

    [Fact]
    public async Task RecordConfirmedProposal_OwnerOrigin_RunsTheCheck()
    {
        using var rig = new ChatRig();
        rig.Client.Answer = """{"verdict":"precisa"}""";
        var seeded = rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "ufficio: lunedì", null, null, null), ChatRig.Owner, "corr-conflict").Item!;
        await rig.Memory.LastConflictCheck!;

        rig.Memory.RecordConfirmedProposal(Proposal("ufficio: martedì"), ChatRig.Owner, "corr-conflict");
        await rig.Memory.LastConflictCheck!;

        var record = Assert.Single(rig.MemoryStore.ListConflictVerdicts());
        Assert.Equal((seeded.Id, "precisa"), (record.OtherId, record.Verdict));
    }

    // ------------------------------------------------------------------ FEATM1B: in_conflict

    private const string Contradicts = """{"verdict":"contraddice"}""";

    private sealed class FailingAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public bool Fails { get; set; }

        public string FailingPrefix { get; set; } = "memory.conflict_";

        /// <summary>Runs right after an audit record is written, with its action: lets a test change the store between the audit and the state change.</summary>
        public Action<string>? AfterWrite { get; set; }

        /// <summary>Runs right before an audit record is written (and before a scripted failure), with its action.</summary>
        public Action<string>? BeforeWrite { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            BeforeWrite?.Invoke(action);
            if (Fails && action.StartsWith(FailingPrefix, StringComparison.Ordinal))
            {
                throw new IOException("scripted audit failure");
            }

            var record = base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
            AfterWrite?.Invoke(action);
            return record;
        }
    }

    private MemoryService NewService(AuditLedger audit) =>
        new(Store, new ConversationStore(_paths), new ChatModelInvoker(_client, _settings), audit, new MemorySettings(), HashingMemoryEmbedder.Instance, Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow);

    private static IReadOnlyList<AuditRecord> ConflictAudits(AuditLedger audit) => [.. audit.ReadAll().Where(r => r.Action.StartsWith("memory.conflict_", StringComparison.Ordinal))];

    private static async Task<MemoryItem> CreateOwner(MemoryService service, string text)
    {
        var result = service.Create(new MemoryCreateRequest(MemoryKinds.Preference, text, null, null, PreferenceClasses.Preferenza), ChatRig.Owner, "corr-conflict");
        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        await service.LastConflictCheck!;
        return result.Item!;
    }

    private string? StateOf(string id) => Store.GetIncludingArchived(id)?.State;

    [Fact]
    public async Task Contradicts_MarksBothInConflict_AuditsIdsOnly()
    {
        var audit = new FailingAudit(_paths);
        var service = NewService(audit);
        _client.Reply = Contradicts;
        var older = await CreateOwner(service, "ufficio: lunedì");
        var newer = await CreateOwner(service, "ufficio: martedì");

        Assert.Equal([MemoryStates.InConflict, MemoryStates.InConflict], [StateOf(older.Id)!, StateOf(newer.Id)!]);
        var record = Assert.Single(ConflictAudits(audit));
        Assert.Equal("memory.conflict_detected", record.Action);
        Assert.Contains(older.Id, record.Detail, StringComparison.Ordinal);
        Assert.Contains(newer.Id, record.Detail, StringComparison.Ordinal);
        Assert.Contains("contraddice", record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("lunedì", record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("martedì", record.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("stesso")]
    [InlineData("precisa")]
    [InlineData("scollegato")]
    public async Task NonContradictVerdicts_DoNotChangeState(string verdict)
    {
        var audit = new FailingAudit(_paths);
        var service = NewService(audit);
        _client.Reply = "{\"verdict\":\"" + verdict + "\"}";
        var older = await CreateOwner(service, "ufficio: lunedì");
        var newer = await CreateOwner(service, "ufficio: martedì");

        Assert.Equal(verdict, Assert.Single(Store.ListConflictVerdicts()).Verdict);
        Assert.Equal([MemoryStates.Active, MemoryStates.Active], [StateOf(older.Id)!, StateOf(newer.Id)!]);
        Assert.Empty(ConflictAudits(audit));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UntrustedSource_NeverMarkedInConflict(bool newIsUntrusted)
    {
        var audit = new FailingAudit(_paths);
        var service = NewService(audit);
        _client.Reply = Contradicts;
        // A confirmed proposal is a decision, so the older owner item is one too (the check compares memories of the same area and form).
        var older = newIsUntrusted
            ? new MemoryItem("mem-conflict-ext1", MemoryKinds.Decision, "ufficio: lunedì", null, null, null, "owner", Earlier, Earlier, ValidFrom: Earlier)
            : new MemoryItem("mem-conflict-ext1", MemoryKinds.Preference, "ufficio: lunedì", null, null, PreferenceClasses.Preferenza, MemoryTrust.Tag("web"), Earlier, Earlier, ValidFrom: Earlier, Area: MemoryAreas.Owner, Form: MemoryForms.Preference);
        Store.Insert(older);
        if (newIsUntrusted)
        {
            // A confirmed proposal from a conversation that read external content is stored tagged, and its check starts with owner origin.
            new ConversationStore(_paths).AppendExchange("conv-conflict", [new ChatTurn("user", "pagina esterna", null, null, null, null, Now, ChatTurnOrigin.UntrustedContent)]);
            service.RecordConfirmedProposal(Proposal("ufficio: martedì"), ChatRig.Owner, "corr-conflict");
            await service.LastConflictCheck!;
        }
        else
        {
            await CreateOwner(service, "ufficio: martedì");
        }

        var record = Assert.Single(Store.ListConflictVerdicts());
        Assert.Equal("contraddice", record.Verdict);
        Assert.Equal(newIsUntrusted, MemoryTrust.IsUntrusted(Store.GetIncludingArchived(record.NewId)!.Source));
        Assert.Equal([MemoryStates.Active, MemoryStates.Active], [StateOf(older.Id)!, StateOf(record.NewId)!]);
        Assert.Empty(ConflictAudits(audit));
    }

    [Fact]
    public async Task AuditFails_NoStateChange()
    {
        var audit = new FailingAudit(_paths) { Fails = true };
        var service = NewService(audit);
        _client.Reply = Contradicts;
        var older = await CreateOwner(service, "ufficio: lunedì");
        var newer = await CreateOwner(service, "ufficio: martedì");

        Assert.Equal("contraddice", Assert.Single(Store.ListConflictVerdicts()).Verdict);
        Assert.Equal([MemoryStates.Active, MemoryStates.Active], [StateOf(older.Id)!, StateOf(newer.Id)!]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryMarkConflict_OneNotActive_ChangesNothing(bool archived)
    {
        var a = Add("mem-conflict-a1", "caffè uno");
        var b = Add("mem-conflict-b1", "caffè due");
        if (archived)
        {
            Assert.NotNull(Store.TryArchive(b.Id, null, Now, null));
        }
        else
        {
            Assert.NotNull(Store.Invalidate(b.Id, Now, null));
        }

        Assert.False(Store.TryMarkConflict(a.Id, b.Id, Now));
        Assert.False(Store.TryMarkConflict(b.Id, a.Id, Now));

        Assert.Equal(MemoryStates.Active, StateOf(a.Id));
        using var raw = Raw();
        Assert.Equal(0, Scalar(raw, "SELECT COUNT(*) FROM memory_items WHERE prior_state IS NOT NULL AND id = 'mem-conflict-a1'"));
    }

    [Fact]
    public async Task InConflict_ExcludedFromPrompt_CountedInStatus()
    {
        var a = Add("mem-conflict-a1", "caffè alfa");
        var b = Add("mem-conflict-b1", "caffè beta");
        var c = Add("mem-conflict-c1", "caffè gamma");
        Assert.True(Store.TryMarkConflict(a.Id, b.Id, Now));
        var service = NewService(new FailingAudit(_paths));

        var block = await service.BuildPromptBlockAsync("alfa beta gamma", CancellationToken.None);

        Assert.Contains("gamma", block, StringComparison.Ordinal);
        Assert.DoesNotContain("alfa", block, StringComparison.Ordinal);
        Assert.DoesNotContain("beta", block, StringComparison.Ordinal);
        Assert.Equal(2, Store.CountByState()[MemoryStates.InConflict]);
        Assert.Equal(1, Store.CountByState()[MemoryStates.Active]);
        Assert.Equal(c.Id, Assert.Single(Store.List()).Id);
    }

    private (MemoryItem Winner, MemoryItem Loser) SeedConflict(string winnerId = "mem-aaaaaaaaaa01", string loserId = "mem-bbbbbbbbbb01")
    {
        var winner = Add(winnerId, "caffè vincitore");
        var loser = Add(loserId, "caffè perdente");
        Store.InsertConflictVerdict(new MemoryConflictRecord("k-" + winnerId + loserId, loserId, winnerId, "contraddice", "m", Now));
        Assert.True(Store.TryMarkConflict(winnerId, loserId, Now));
        return (winner, loser);
    }

    [Fact]
    public void Invalidate_ResolvesConflict_RestoresPartner()
    {
        var audit = new FailingAudit(_paths);
        var (winner, loser) = SeedConflict();

        Assert.Equal(MemoryOutcome.Ok, NewService(audit).Invalidate(loser.Id, ChatRig.Owner, "corr-conflict").Outcome);

        Assert.Equal(MemoryStates.Active, StateOf(winner.Id));
        Assert.NotNull(Store.GetIncludingArchived(loser.Id)!.InvalidatedAt);
        var record = Assert.Single(ConflictAudits(audit));
        Assert.Equal("memory.conflict_resolved", record.Action);
        Assert.Contains(winner.Id, record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("vincitore", record.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Invalidate_ResolveAuditFails_PartnerStaysInConflict_InvalidateOk()
    {
        var audit = new FailingAudit(_paths) { Fails = true, FailingPrefix = "memory.conflict_resolved" };
        var (winner, loser) = SeedConflict();

        var result = NewService(audit).Invalidate(loser.Id, ChatRig.Owner, "corr-conflict");

        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        Assert.NotNull(Store.GetIncludingArchived(loser.Id)!.InvalidatedAt);
        Assert.Equal(MemoryStates.InConflict, StateOf(winner.Id));
        Assert.Empty(ConflictAudits(audit));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reconcile_PartnerWithOtherOpenConflict_StaysInConflict(bool archive)
    {
        var audit = new FailingAudit(_paths);
        var (winner, loser) = SeedConflict();
        // A second, still open conflict of the same winner: another memory that is in conflict with someone else.
        var other = Add("mem-conflict-o1", "caffè terzo");
        var otherPartner = Add("mem-conflict-o2", "caffè quarto");
        Store.InsertConflictVerdict(new MemoryConflictRecord("k-pair", other.Id, otherPartner.Id, "contraddice", "m", Now));
        Assert.True(Store.TryMarkConflict(other.Id, otherPartner.Id, Now));
        Store.InsertConflictVerdict(new MemoryConflictRecord("k-second", other.Id, winner.Id, "contraddice", "m", Now));
        var service = NewService(audit);

        var result = archive ? service.Archive(loser.Id, ChatRig.Owner, "corr-conflict") : service.Invalidate(loser.Id, ChatRig.Owner, "corr-conflict");

        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        Assert.Equal([MemoryStates.InConflict, MemoryStates.InConflict, MemoryStates.InConflict], [StateOf(winner.Id)!, StateOf(other.Id)!, StateOf(otherPartner.Id)!]);
        Assert.Empty(ConflictAudits(audit));
    }

    // ------------------------------------------------------------------ FEATM1C: reconciliation

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Archive_InConflictItem_ResolvesPartner(bool confirmed)
    {
        var audit = new FailingAudit(_paths);
        var (winner, loser) = SeedConflict();
        var service = NewService(audit);

        var result = confirmed ? service.ArchiveConfirmed(loser.Id, [loser.Id], ChatRig.Owner, "corr-conflict") : service.Archive(loser.Id, ChatRig.Owner, "corr-conflict");

        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        Assert.Equal(MemoryStates.Active, StateOf(winner.Id));
        var record = Assert.Single(ConflictAudits(audit));
        Assert.Equal("memory.conflict_resolved", record.Action);
        Assert.Equal("id=" + winner.Id, record.Detail);
    }

    [Fact]
    public async Task StrandedPartner_ReconciledOnNextOccasion()
    {
        var audit = new FailingAudit(_paths) { Fails = true, FailingPrefix = "memory.conflict_resolved" };
        var service = NewService(audit);
        var (winner, loser) = SeedConflict();
        Assert.Equal(MemoryOutcome.Ok, service.Archive(loser.Id, ChatRig.Owner, "corr-conflict").Outcome);
        Assert.Equal(MemoryStates.InConflict, StateOf(winner.Id));

        audit.Fails = false;
        await CreateOwner(service, "ufficio: giovedì");

        Assert.Equal(MemoryStates.Active, StateOf(winner.Id));
        Assert.Equal("memory.conflict_resolved", Assert.Single(ConflictAudits(audit)).Action);
    }

    [Fact]
    public void RestoreArchived_LoneInConflict_Reconciled()
    {
        var audit = new FailingAudit(_paths);
        var (winner, loser) = SeedConflict();
        var service = NewService(audit);
        Assert.Equal(MemoryOutcome.Ok, service.Archive(loser.Id, ChatRig.Owner, "corr-conflict").Outcome);
        Assert.Equal(MemoryStates.Active, StateOf(winner.Id));

        var restored = service.RestoreArchived(loser.Id, ChatRig.Owner, "corr-conflict");

        Assert.Equal(MemoryOutcome.Ok, restored.Outcome);
        Assert.Equal(MemoryStates.Active, StateOf(loser.Id));
        Assert.Equal(["id=" + winner.Id, "id=" + loser.Id], ConflictAudits(audit).Select(r => r.Detail));
    }

    [Fact]
    public async Task MarkSkipped_IsAudited()
    {
        var audit = new FailingAudit(_paths);
        var service = NewService(audit);
        var older = await CreateOwner(service, "ufficio: lunedì");
        _client.Reply = Contradicts;
        audit.AfterWrite = action => { if (action == "memory.conflict_detected") { Assert.NotNull(Store.Invalidate(older.Id, Now, null)); } };

        var newer = await CreateOwner(service, "ufficio: martedì");

        Assert.Equal(["memory.conflict_detected", "memory.conflict_mark_skipped"], ConflictAudits(audit).Select(r => r.Action));
        Assert.Equal($"new={newer.Id} other={older.Id}", ConflictAudits(audit)[1].Detail);
        Assert.Equal(MemoryStates.Active, StateOf(newer.Id));
    }

    [Fact]
    public void ResolveSkipped_IsAudited()
    {
        var audit = new FailingAudit(_paths);
        var (winner, loser) = SeedConflict();
        audit.AfterWrite = action => { if (action == "memory.conflict_resolved") { Assert.True(Store.TryClearConflict(winner.Id, Now)); } };

        Assert.Equal(MemoryOutcome.Ok, NewService(audit).Invalidate(loser.Id, ChatRig.Owner, "corr-conflict").Outcome);

        Assert.Equal(["memory.conflict_resolved", "memory.conflict_resolve_skipped"], ConflictAudits(audit).Select(r => r.Action));
        Assert.Equal("id=" + winner.Id, ConflictAudits(audit)[1].Detail);
    }

    [Fact]
    public void ResolveSkipped_AuditFails_NeverThrows()
    {
        var audit = new FailingAudit(_paths);
        var (winner, loser) = SeedConflict();
        audit.AfterWrite = action =>
        {
            if (action == "memory.conflict_resolved")
            {
                Assert.True(Store.TryClearConflict(winner.Id, Now));
                audit.Fails = true;
                audit.FailingPrefix = "memory.conflict_resolve_skipped";
            }
        };

        Assert.Equal(MemoryOutcome.Ok, NewService(audit).Invalidate(loser.Id, ChatRig.Owner, "corr-conflict").Outcome);

        Assert.Equal("memory.conflict_resolved", Assert.Single(ConflictAudits(audit)).Action);
    }

    [Fact]
    public void NonOwnerArchive_NoReconcile()
    {
        var audit = new FailingAudit(_paths);
        var (winner, loser) = SeedConflict();
        Assert.NotNull(Store.Invalidate(loser.Id, Now, null)); // the winner is now stranded: only an owner occasion may free it
        var service = NewService(audit);
        var spare = Add("mem-cccccccccc01", "caffè spare");

        Assert.NotEqual(MemoryOutcome.Ok, service.Archive(spare.Id, ChatRig.Untrusted, "corr-conflict").Outcome);
        Assert.NotEqual(MemoryOutcome.Ok, service.Invalidate(spare.Id, ChatRig.Untrusted, "corr-conflict").Outcome);

        Assert.Equal(MemoryStates.InConflict, StateOf(winner.Id));
        Assert.Empty(ConflictAudits(audit));
    }

    [Fact]
    public async Task Reconcile_ConcurrentOccasions_ResolveOnce()
    {
        var audit = new FailingAudit(_paths);
        var (winner, loser) = SeedConflict();
        Assert.NotNull(Store.Invalidate(loser.Id, Now, null));
        var service = NewService(audit);
        var spares = Enumerable.Range(1, 8).Select(i => Add($"mem-cccccccc{i:D4}", $"caffè spare {i}")).ToArray();
        using var start = new ManualResetEventSlim();

        var tasks = spares.Select(spare => Task.Run(() =>
        {
            start.Wait();
            return service.Invalidate(spare.Id, ChatRig.Owner, "corr-conflict");
        })).ToArray();
        start.Set();

        Assert.All(await Task.WhenAll(tasks), result => Assert.Equal(MemoryOutcome.Ok, result.Outcome));

        Assert.Equal(MemoryStates.Active, StateOf(winner.Id));
        var record = Assert.Single(ConflictAudits(audit));
        Assert.Equal("memory.conflict_resolved", record.Action);
    }

    [Fact]
    public async Task Archive_AuditFails_ConcurrentReconcileWaitsForUndo()
    {
        var audit = new FailingAudit(_paths) { Fails = true, FailingPrefix = "memory.archived" };
        var (winner, loser) = SeedConflict();
        var spare = Add("mem-cccccccccc01", "caffè spare");
        var service = NewService(audit);
        Task<MemoryResult>? concurrent = null;
        using var finished = new ManualResetEventSlim();
        audit.BeforeWrite = action =>
        {
            if (action == "memory.archived")
            {
                concurrent = Task.Run(() =>
                {
                    try
                    {
                        return service.Invalidate(spare.Id, ChatRig.Owner, "corr-conflict");
                    }
                    finally
                    {
                        finished.Set();
                    }
                });
                finished.Wait(TimeSpan.FromMilliseconds(500)); // returns at once on the unfixed code; blocks on the state-change gate otherwise
            }
        };

        Assert.Equal(MemoryOutcome.AuditUnavailable, service.Archive(loser.Id, ChatRig.Owner, "corr-conflict").Outcome);
        Assert.Equal(MemoryOutcome.Ok, (await concurrent!).Outcome);

        Assert.Equal(MemoryStates.InConflict, StateOf(winner.Id));
        Assert.Equal(MemoryStates.InConflict, StateOf(loser.Id));
        Assert.Empty(ConflictAudits(audit));
    }

    [Fact]
    public async Task Restore_AuditFails_BackgroundMarkWaitsForUndo()
    {
        var audit = new FailingAudit(_paths);
        var service = NewService(audit);
        var older = await CreateOwner(service, "ufficio: lunedì");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.Reply = Contradicts;
        _client.Gate = gate.Task;
        var newer = service.Create(new MemoryCreateRequest(MemoryKinds.Preference, "ufficio: martedì", null, null, PreferenceClasses.Preferenza), ChatRig.Owner, "corr-conflict").Item!;
        var check = service.LastConflictCheck!;
        await _client.Arrived.WaitAsync(TimeSpan.FromSeconds(10)); // the verdict call started while the older memory was still active
        Assert.Equal(MemoryOutcome.Ok, service.Archive(older.Id, ChatRig.Owner, "corr-conflict").Outcome);
        audit.Fails = true;
        audit.FailingPrefix = "memory.restored";
        audit.BeforeWrite = action =>
        {
            if (action == "memory.restored")
            {
                gate.SetResult(); // the verdict arrives right between the restore and its undo
                check.Wait(TimeSpan.FromMilliseconds(500)); // returns at once on the unfixed code; blocks on the state-change gate otherwise
            }
        };

        Assert.Equal(MemoryOutcome.AuditUnavailable, service.RestoreArchived(older.Id, ChatRig.Owner, "corr-conflict").Outcome);
        await check.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(MemoryStates.Archived, StateOf(older.Id));
        Assert.Equal(MemoryStates.Active, StateOf(newer.Id));
    }

    [Theory]
    [InlineData("memory.conflict_resolved", "memory.conflict_resolve_skipped")]
    [InlineData("memory.conflict_detected", "memory.conflict_mark_skipped")]
    public async Task StoreThrowsAfterOkAudit_WritesSkippedRecord(string okAction, string skippedAction)
    {
        var audit = new FailingAudit(_paths);
        var service = NewService(audit);
        var older = await CreateOwner(service, "ufficio: lunedì");
        var loser = older;
        if (okAction == "memory.conflict_resolved")
        {
            (_, loser) = SeedConflict();
        }
        else
        {
            _client.Reply = Contradicts;
        }

        audit.AfterWrite = action =>
        {
            if (action == okAction)
            {
                using var connection = Raw();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TRIGGER scripted_store_failure BEFORE UPDATE ON memory_items BEGIN SELECT RAISE(ABORT, 'scripted store failure'); END";
                command.ExecuteNonQuery();
            }
        };

        if (okAction == "memory.conflict_resolved")
        {
            Assert.Equal(MemoryOutcome.Ok, service.Invalidate(loser.Id, ChatRig.Owner, "corr-conflict").Outcome);
        }
        else
        {
            await CreateOwner(service, "ufficio: martedì");
        }

        Assert.Equal([okAction, skippedAction], ConflictAudits(audit).Select(r => r.Action));
        Assert.DoesNotContain("ufficio", ConflictAudits(audit)[1].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Invalidate_InConflictItem_Succeeds()
    {
        var (_, loser) = SeedConflict();

        var result = NewService(new FailingAudit(_paths)).Invalidate(loser.Id, ChatRig.Owner, "corr-conflict");

        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        Assert.NotNull(result.Item!.InvalidatedAt);
        Assert.Equal(MemoryOutcome.NotFound, NewService(new FailingAudit(_paths)).Invalidate(loser.Id, ChatRig.Owner, "corr-conflict").Outcome);
    }

    // ------------------------------------------------------------------ helpers

    private static MemoryResult Create(ChatRig rig, string text)
    {
        var result = rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, text, null, null, PreferenceClasses.Preferenza), ChatRig.Owner, "corr-conflict");
        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        return result;
    }

    // The check of a creation runs in the background and reads the store later: wait for it before the next creation, or it sees that one too.
    private static async Task<MemoryItem> Settled(ChatRig rig, MemoryResult created)
    {
        await rig.Memory.LastConflictCheck!;
        return created.Item!;
    }

    private static ChatProposal Proposal(string summary) => new("prop-" + Guid.NewGuid().ToString("n")[..8], "conv-conflict", summary, [], "confirmed", null, Now, Now);

    private SqliteConnection Raw()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: literal SQL from the calling test.")]
    private static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: literal SQL from the calling test.")]
    private static void Run(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: literal SQL from the calling test.")]
    private static List<string> Strings(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var values = new List<string>();
        while (reader.Read())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    /// <summary>Scripted client of the verdict call: counts calls, answers <see cref="Reply"/>, can hang until cancelled.</summary>
    private sealed class ConflictClient : IChatClient
    {
        private int _calls;
        private int _running;

        public string Reply { get; set; } = """{"verdict":"scollegato"}""";

        public bool Hang { get; set; }

        /// <summary>When set, every call waits for it (a faulted gate makes the call fail) after being counted and after <see cref="Arrived"/> is released.</summary>
        public Task? Gate { get; set; }

        /// <summary>Time every call takes; <see cref="MaxConcurrent"/> shows whether two calls ever overlapped.</summary>
        public TimeSpan Delay { get; set; }

        public SemaphoreSlim Arrived { get; } = new(0);

        public int MaxConcurrent { get; private set; }

        public List<FakeChatCall> Calls { get; } = [];

        public int CallCount => Volatile.Read(ref _calls);

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            lock (Calls)
            {
                Calls.Add(new FakeChatCall([.. messages], options, "conflict"));
            }

            Interlocked.Increment(ref _calls);
            var running = Interlocked.Increment(ref _running);
            try
            {
                lock (Calls)
                {
                    MaxConcurrent = Math.Max(MaxConcurrent, running);
                }

                Arrived.Release();
                if (Hang)
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }

                if (Gate is not null)
                {
                    await Gate.WaitAsync(cancellationToken);
                }

                if (Delay > TimeSpan.Zero)
                {
                    await Task.Delay(Delay, cancellationToken);
                }
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }

            return new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    /// <summary>A model embedder with a vector chosen per text; an unknown text gets a vector orthogonal to the queries (score 0).</summary>
    private sealed class ScriptedEmbedder : IMemoryEmbedder
    {
        public Dictionary<string, float[]> Vectors { get; } = [];

        public Task<MemoryEmbedding> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct) =>
            Task.FromResult(new MemoryEmbedding([.. texts.Select(t => Vectors.TryGetValue(t, out var v) ? v : [0f, 1f])], "scripted", FellBack: false));
    }
}
