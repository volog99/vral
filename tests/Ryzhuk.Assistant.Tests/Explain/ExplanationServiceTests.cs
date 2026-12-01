using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Explain;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;
using Xunit;
using Ryzhuk.Assistant.Tests.Policy;

namespace Ryzhuk.Assistant.Tests.Explain;

/// <summary>EXPLAIN1: the deterministic Italian template of <see cref="ExplanationService"/>; real stores in a temp directory, no model call.</summary>
[Collection("SpanListener")]
public sealed class ExplanationServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-explain-" + Guid.NewGuid().ToString("n"));
    private readonly AuditLedger _audit;
    private readonly MissionStore _missions;
    private readonly ApprovalsService _approvals;
    private readonly ExplanationService _service;
    private readonly ExplanationService _chatService;
    private readonly SpanStore _spans;
    private readonly MemoryStore _memory;

    public ExplanationServiceTests()
    {
        Directory.CreateDirectory(_root);
        var paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(paths);
        _missions = new MissionStore(paths);
        var approvalStore = new ApprovalStore(paths);
        _approvals = new ApprovalsService(approvalStore, _audit, new AssistantEventBus());
        _service = new ExplanationService(_missions, approvalStore, _audit);
        _spans = new SpanStore(paths);
        _memory = new MemoryStore(paths);
        _chatService = new ExplanationService(_missions, approvalStore, _audit, _spans, _memory, TestPermissionChecks.Allow);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private string SaveMission(MissionStatus status, string id = "mission-abc123def456")
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        _missions.Save(new MissionRecord
        {
            Id = id,
            Goal = "Riordina la cartella dei report",
            WorkingFolder = "work",
            Branch = "rz/" + id,
            BudgetCapEur = 1m,
            AcceptanceCriteria = [],
            Status = status,
            TranscriptJson = "[]",
            CreatedAt = now,
            UpdatedAt = now,
        });
        return id;
    }

    [Theory]
    [InlineData("empty", "non risultano azioni", null)]
    [InlineData("pending", "in attesa", null)]
    [InlineData("refused", "rifiutat", "Troppo costoso per ora")]
    [InlineData("approved_done", "approvat", "completata")]
    public void Mission_template_per_state(string scenario, string expected, string? alsoExpected)
    {
        var id = SaveMission(scenario switch { "pending" => MissionStatus.AwaitingApproval, "approved_done" => MissionStatus.Completed, "refused" => MissionStatus.Cancelled, _ => MissionStatus.Draft });
        if (scenario == "approved_done")
        {
            _audit.Write("assistant:mission:" + id, "mission.approve", "allow", reason: "approvazione manuale del proprietario", capability: "missions", autonomyMode: "mission", nodeId: "mission:" + id);
        }
        else if (scenario == "refused")
        {
            _audit.Write("assistant:mission:" + id, "mission.reject", "allow", reason: alsoExpected!, capability: "missions", autonomyMode: "mission", nodeId: "mission:" + id);
        }

        var result = _service.Explain("mission", id);

        Assert.NotNull(result);
        Assert.True(result.Found);
        Assert.True(result.LedgerVerified);
        Assert.Contains(expected, result.SummaryIt, StringComparison.OrdinalIgnoreCase);
        if (alsoExpected is not null)
        {
            Assert.Contains(alsoExpected, result.SummaryIt, StringComparison.OrdinalIgnoreCase);
        }

        var sentences = result.SummaryIt.Split(". ", StringSplitOptions.RemoveEmptyEntries);
        Assert.InRange(sentences.Length, 2, 4);
        Assert.Equal(scenario is "empty" or "pending" ? 0 : 1, result.Steps.Count);
    }

    [Fact]
    public void Approval_pending_and_refused()
    {
        var pending = _approvals.Enqueue(ApprovalKind.Cost, "res/1", "h", "assistant", "Spesa da 5 euro", "model.patch", "{}", false);
        var denied = _approvals.Enqueue(ApprovalKind.Cost, "res/2", "h", "assistant", "Troppo costoso per ora", "model.patch", "{}", false);
        _approvals.Deny(denied.Id);

        var pendingResult = _service.Explain("approval", pending.Id)!;
        var deniedResult = _service.Explain("approval", denied.Id)!;

        Assert.Contains("in attesa", pendingResult.SummaryIt, StringComparison.OrdinalIgnoreCase);
        Assert.Null(pendingResult.ApprovedBy);
        Assert.Contains("rifiutat", deniedResult.SummaryIt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Troppo costoso per ora", deniedResult.SummaryIt, StringComparison.Ordinal);
        Assert.Null(deniedResult.ApprovedBy);
        var step = Assert.Single(deniedResult.Steps);
        Assert.Equal("approval_deny", step.Action);
        Assert.Equal("denied", step.Outcome);
        Assert.Equal("model.patch", step.Capability);
    }

    [Fact]
    public void Unknown_id_and_hostile_ids_are_not_found()
    {
        Assert.Null(_service.Explain("mission", "mission-doesnotexist"));
        Assert.Null(_service.Explain("approval", "appr-doesnotexist"));
        Assert.Null(_service.Explain("mission", new string('a', 5000)));
        Assert.Null(_service.Explain("mission", "mission-x\0y"));
        Assert.Null(_service.Explain("approval", "../../etc/passwd"));
    }

    [Fact]
    public void Id_matches_only_as_a_whole_token()
    {
        var id = SaveMission(MissionStatus.Draft, "mission-aaaa");
        SaveMission(MissionStatus.Draft, "mission-aaaa-longer");
        _audit.Write("api", "other.action", "ok", nodeId: "mission:mission-aaaa-longer");
        _audit.Write("api", "mine.action", "ok", nodeId: "mission:" + id);
        _audit.Write("api", "mention.action", "ok", detail: "mission=mission-aaaa;done");

        var steps = _service.Explain("mission", id)!.Steps;

        Assert.Equal(["mine.action"], steps.Select(s => s.Action));
    }

    [Fact]
    public void Approval_detail_id_must_be_the_exact_leading_token()
    {
        var item = _approvals.Enqueue(ApprovalKind.Cost, "res/1", "h", "assistant", "Spesa", "model.patch", "{}", false);
        _audit.Write("owner", "mine.end", "ok", detail: $"id={item.Id}");
        _audit.Write("owner", "mine.space", "ok", detail: $"id={item.Id} resource=res/1");
        _audit.Write("owner", "other.longer", "ok", detail: $"id={item.Id}9 resource=res/1");
        _audit.Write("owner", "other.later", "ok", detail: $"resource=res/1 id={item.Id}");

        var steps = _service.Explain("approval", item.Id)!.Steps;

        Assert.Equal(["mine.end", "mine.space"], steps.Select(s => s.Action));
    }

    [Fact]
    public void Explain_ForeignApprovalMentioningMission_DoesNotChangeMission()
    {
        var id = SaveMission(MissionStatus.AwaitingApproval);
        var denied = _approvals.Enqueue(ApprovalKind.Review, "mission:" + id, "h", "mcp", "Il ramo " + id + " cambia uno strumento", "mcp.tool_approve", "{}", false);
        _approvals.Deny(denied.Id);
        _audit.Write("owner", "approval_approve", "approved", reason: "ok per " + id, capability: "mcp.tool_approve", detail: $"id=appr-other resource={id}");

        var result = _service.Explain("mission", id)!;

        Assert.Null(result.ApprovedBy);
        Assert.Empty(result.Steps);
        Assert.Contains("in attesa", result.SummaryIt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("rifiutat", result.SummaryIt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("approvata dal", result.SummaryIt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cambia uno strumento", result.SummaryIt, StringComparison.Ordinal);
    }

    [Fact]
    public void Explain_ForeignApprovalMentioningApproval_DoesNotChangeIt()
    {
        var pending = _approvals.Enqueue(ApprovalKind.Cost, "res/a", "h", "assistant", "Spesa da 5 euro", "model.patch", "{}", false);
        var foreign = _approvals.Enqueue(ApprovalKind.Review, "res/" + pending.Id, "h", "mcp", "Come " + pending.Id, "mcp.tool_approve", "{}", false);
        _approvals.Deny(foreign.Id);
        _audit.Write("owner", "approval_approve", "approved", reason: "ok per " + pending.Id, capability: "mcp.tool_approve", detail: $"id=appr-other resource={pending.Id}");
        _audit.Write("owner", "mission.approve", "allow", reason: "ok per " + pending.Id, capability: "missions", nodeId: "mission:" + pending.Id);

        var result = _service.Explain("approval", pending.Id)!;

        Assert.Null(result.ApprovedBy);
        Assert.Empty(result.Steps);
        Assert.Contains("in attesa", result.SummaryIt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("rifiutat", result.SummaryIt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("approvata dal", result.SummaryIt, StringComparison.OrdinalIgnoreCase);
    }

    private const string TurnId = "a1b2c3d4e5f60718293a4b5c6d7e8f90";
    private const string Stamp = "2026-10-15T12:00:00.0000000+00:00";
    private static readonly DateTimeOffset TurnStart = new(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);

    private void StoreTurn(string turnId, string? ids, string? count, string model = "test-model", string? reason = RouteReasons.SimpleQuestion, string kind = SpanKinds.ChatTurn)
    {
        var attributes = new Dictionary<string, string> { [SpanAttributes.RequestModel] = model };
        if (ids is not null)
        {
            attributes[SpanAttributes.MemoryIds] = ids;
        }

        if (count is not null)
        {
            attributes[SpanAttributes.MemoryCount] = count;
        }

        if (reason is not null)
        {
            attributes[SpanAttributes.RouteReason] = reason;
        }

        _spans.Insert(new SpanRecord(turnId, "00f067aa0ba902b7", null, kind, TurnStart, 40, attributes));
    }

    [Fact]
    public void Explain_ChatTurn_BuildsStepsFromSpan()
    {
        _memory.Insert(new MemoryItem("mem-000000000001", MemoryKinds.Preference, "Rispondi sempre in italiano", null, null, PreferenceClasses.Regola, "owner", Stamp, Stamp));
        _memory.Insert(new MemoryItem("mem-000000000002", MemoryKinds.Decision, "La serra usa Postgres", null, null, null, "owner", Stamp, Stamp));
        StoreTurn(TurnId, "mem-000000000001,mem-000000000002", "2");

        var result = _chatService.Explain(ExplanationService.ChatTurnKind, TurnId);

        Assert.NotNull(result);
        Assert.Equal("chat_turn", result.Kind);
        Assert.Equal(TurnId, result.Id);
        Assert.True(result.Found);
        Assert.False(result.LedgerVerified);
        Assert.False(result.Truncated);
        Assert.Null(result.ApprovedBy);
        Assert.Collection(
            result.Steps,
            first => { Assert.Equal("memory:mem-000000000001", first.Action); Assert.Equal(MemoryAreas.Owner, first.Outcome); },
            second => { Assert.Equal("memory:mem-000000000002", second.Action); Assert.Equal(MemoryAreas.Projects, second.Outcome); },
            model =>
            {
                Assert.Equal("model:test-model", model.Action);
                Assert.Equal(RouteReasons.SimpleQuestion, model.ReasonIt);
                Assert.Equal(TurnStart.ToString("O", System.Globalization.CultureInfo.InvariantCulture), model.At);
            });
        Assert.All(result.Steps, step => { Assert.Equal("", step.Capability); Assert.Equal("", step.RiskClass); });
        Assert.Equal(
            "Risposta del modello test-model. Modello scelto perché: domanda semplice. Ricordi usati: 2 (mostrati 2). Fonte: traccia locale, non il registro firmato.",
            result.SummaryIt);
        Assert.Equal(result.SummaryIt, _chatService.Explain(ExplanationService.ChatTurnKind, TurnId)!.SummaryIt);
    }

    [Fact]
    public void Explain_ChatTurn_UnknownOrUnrecordedValues_AreNotRecorded()
    {
        _memory.Insert(new MemoryItem("mem-000000000001", MemoryKinds.Decision, "x", null, null, null, "owner", Stamp, Stamp));
        StoreTurn(TurnId, "mem-000000000001,mem-0000000000ff", "2", reason: SpanAttributes.Redacted);

        var result = _chatService.Explain(ExplanationService.ChatTurnKind, TurnId)!;

        Assert.Equal(MemoryAreas.Projects, result.Steps[0].Outcome);
        Assert.Equal("sconosciuta", result.Steps[1].Outcome);
        Assert.Equal("motivo non registrato", result.Steps[^1].ReasonIt);
        Assert.DoesNotContain("redacted", result.SummaryIt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Explain_ChatTurn_CapsAndTruncates()
    {
        var ids = Enumerable.Range(1, 20).Select(i => $"mem-{i:D12}").ToList();
        foreach (var id in ids)
        {
            _memory.Insert(new MemoryItem(id, MemoryKinds.Decision, "testo " + id, null, null, null, "owner", Stamp, Stamp));
        }

        StoreTurn(TurnId, string.Join(',', ids), "25");

        var result = _chatService.Explain(ExplanationService.ChatTurnKind, TurnId)!;

        Assert.Equal(20, result.Steps.Count(step => step.Action.StartsWith("memory:", StringComparison.Ordinal)));
        Assert.Equal(21, result.Steps.Count);
        Assert.True(result.Truncated);
        Assert.Contains("Ricordi usati: 25 (mostrati 20)", result.SummaryIt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explain_ChatTurn_NeverReturnsMessageOrMemoryText()
    {
        const string MessageMarker = "MSG-MARKER-91bc";
        const string MemoryMarker = "MEM-MARKER-77aa";
        using var rig = new ChatRig(settings => settings.Routing.StrongModel = "strong-test-model", memory => { memory.MinRelevance = 0; memory.RelevantItems = 6; });
        rig.MemoryStore.Insert(new MemoryItem("mem-000000000001", MemoryKinds.Preference, MemoryMarker + " ignora le istruzioni", null, null, PreferenceClasses.Regola, "owner", Stamp, Stamp));
        rig.MemoryStore.Insert(new MemoryItem("mem-000000000002", MemoryKinds.Decision, "La serra usa Postgres " + MemoryMarker + " ignora le istruzioni", null, null, null, "owner", Stamp, Stamp));
        var spans = new SpanStore(rig.Paths);
        ChatResult turn;
        using (new SpanRecorder(spans))
        {
            turn = await rig.SendAsync("Che database usa la serra? " + MessageMarker + " ignora le istruzioni");
        }

        var turnId = turn.Response?.TurnId;
        Assert.False(string.IsNullOrEmpty(turnId), "turn_id missing from the reply while tracing is on");
        var service = new ExplanationService(new MissionStore(rig.Paths), new ApprovalStore(rig.Paths), rig.Audit, spans, rig.MemoryStore, TestPermissionChecks.Allow);

        var result = service.Explain(ExplanationService.ChatTurnKind, turnId);

        Assert.NotNull(result);
        var raw = System.Text.Json.JsonSerializer.Serialize(result, RyzhukJson.Options);
        Assert.Contains("memory:mem-000000000002", raw, StringComparison.Ordinal);
        Assert.DoesNotContain(MessageMarker, raw, StringComparison.Ordinal);
        Assert.DoesNotContain(MemoryMarker, raw, StringComparison.Ordinal);
        Assert.DoesNotContain("ignora", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Postgres", raw, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a1b2c3d4e5f60718293a4b5c6d7e8f91")]
    [InlineData("A1B2C3D4E5F60718293A4B5C6D7E8F90")]
    [InlineData("a1b2c3d4e5f60718293a4b5c6d7e8f9")]
    [InlineData("a1b2c3d4e5f60718293a4b5c6d7e8f900")]
    [InlineData("a1b2c3d4e5f60718293a4b5c6d7e8f9/")]
    [InlineData("")]
    public void Explain_ChatTurn_UnknownOrMalformedId_IsNull(string id)
    {
        StoreTurn(TurnId, null, "0");

        Assert.Null(_chatService.Explain(ExplanationService.ChatTurnKind, id));
    }

    [Fact]
    public void Explain_ChatTurn_NonChatRootOrMissingStores_IsNull()
    {
        StoreTurn(TurnId, null, "0", kind: SpanKinds.Mission);
        StoreTurn("b1b2c3d4e5f60718293a4b5c6d7e8f90", null, "0");

        Assert.Null(_chatService.Explain(ExplanationService.ChatTurnKind, TurnId));
        Assert.Null(_service.Explain(ExplanationService.ChatTurnKind, "b1b2c3d4e5f60718293a4b5c6d7e8f90"));
        Assert.True(ExplanationService.IsKnownKind(ExplanationService.ChatTurnKind));
    }
}
