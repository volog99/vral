using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Decisions;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.OwnerRequests;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD4: the owner cards of the coordinator (closed copy, one open card per subject, assistant actor). Real SQLite, audit ledger and event bus.</summary>
public sealed class CoordinatorCardsTests : IDisposable
{
    private const string Run = "run-0123456789ab";
    private const string Node = "node-0123456789ab";
    private static readonly DateTimeOffset T0 = new(2026, 10, 31, 9, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-coord-cards-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly TestClock _clock = new(T0);
    private readonly AssistantEventBus _bus = new();
    private readonly OwnerRequestService _requests;
    private readonly CoordinatorCards _cards;

    public CoordinatorCardsTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _requests = new OwnerRequestService(new OwnerRequestStore(_paths), _audit, _clock, new NoMissions(), new NoMemory());
        _cards = new CoordinatorCards(_requests, _bus);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public void Unknown_state_card_has_the_spec_copy_and_safe_default()
    {
        var id = _cards.Raise(CoordinatorCardCodes.UnknownState, Run, Node);
        var r = _requests.Get(id)!;
        Assert.Equal("Stato ignoto: non ripagare?", r.What);
        Assert.Equal("non ripagare", r.Fallback);
        Assert.Equal(Node, r.SubjectId);
        Assert.Null(r.MissionId);
        Assert.Null(r.Deadline);
    }

    [Theory]
    [InlineData(CoordinatorCardCodes.ApprovePlan, "Approva piano", "rifiuta")]
    [InlineData(CoordinatorCardCodes.Parked, "Nodo parcheggiato", null)]
    [InlineData(CoordinatorCardCodes.JournalBroken, "Registro del coordinatore alterato: run in pausa", null)]
    [InlineData(CoordinatorCardCodes.LimitReached, "Limite raggiunto: alzare?", null)]
    public void Every_card_code_has_its_closed_copy_and_only_ids_and_the_code_in_the_free_fields(string code, string what, string? fallback)
    {
        var r = _requests.Get(_cards.Raise(code, Run, null))!;
        Assert.Equal(what, r.What);
        if (fallback is not null)
        {
            Assert.Equal(fallback, r.Fallback);
        }

        Assert.Equal(Run, r.SubjectId); // nodeId null: the subject is the run
        Assert.Contains(Run, r.Why, StringComparison.Ordinal);
        Assert.Contains(code, r.Why, StringComparison.Ordinal);
        Assert.Empty(r.Steps);
        Assert.Null(r.MissionId);
    }

    [Fact]
    public void Raising_the_same_card_twice_opens_one_request()   // Review Focus 5
    {
        var a = _cards.Raise(CoordinatorCardCodes.UnknownState, Run, Node);
        var b = _cards.Raise(CoordinatorCardCodes.UnknownState, Run, Node);
        Assert.Equal(a, b);
        Assert.Single(_requests.List(OwnerRequestStatuses.Open, 50), r => r.SubjectId == Node);
    }

    [Fact]
    public void Parallel_raises_of_the_same_card_open_one_request()
    {
        var ids = new string[16];
        var errors = new List<Exception>();
        Parallel.For(0, ids.Length, i =>
        {
            try { ids[i] = _cards.Raise(CoordinatorCardCodes.Parked, Run, Node); }
            catch (Exception ex) { lock (errors) { errors.Add(ex); } }
        });
        Assert.Empty(errors);
        Assert.Single(ids.Distinct());
        Assert.Single(_requests.List(OwnerRequestStatuses.Open, 50), r => r.SubjectId == Node);
    }

    [Fact]
    public void Two_instances_raising_the_same_card_in_parallel_get_the_same_id_and_one_row()   // M1(a): the lock is per instance, the store dedupes
    {
        var other = new CoordinatorCards(_requests, _bus);
        var ids = new string[16];
        var errors = new List<Exception>();
        using var start = new Barrier(ids.Length);
        Parallel.For(0, ids.Length, new ParallelOptions { MaxDegreeOfParallelism = ids.Length }, i =>
        {
            try
            {
                start.SignalAndWait();
                ids[i] = (i % 2 == 0 ? _cards : other).Raise(CoordinatorCardCodes.UnknownState, Run, Node);
            }
            catch (Exception ex) { lock (errors) { errors.Add(ex); } }
        });
        Assert.True(errors.Count == 0, string.Join(" | ", errors.Select(e => e.GetType().Name + ":" + (e as OwnerRequestException)?.Code)));
        Assert.Single(ids.Distinct());
        Assert.Single(_requests.List(OwnerRequestStatuses.Open, 50), r => r.SubjectId == Node);
    }

    [Theory]
    [InlineData(OwnerRequestStatuses.No)]
    [InlineData(OwnerRequestStatuses.Partial)]
    public async Task After_a_generic_no_or_partial_answer_a_new_attempt_opens_a_new_card(string answer)   // M1(b)
    {
        var first = _cards.Raise(CoordinatorCardCodes.ApprovePlan, Run, null, attempt: 1);
        await _requests.AnswerAsync(first, answer, null, OwnerRequestActors.Owner);

        var second = _cards.Raise(CoordinatorCardCodes.ApprovePlan, Run, null, attempt: 2);

        Assert.NotEqual(first, second);
        Assert.Equal(OwnerRequestStatuses.Open, _requests.Get(second)!.Status);
        Assert.Contains("attempt=2", _requests.Get(second)!.Evidence, StringComparison.Ordinal);
        Assert.Contains("attempt=1", _requests.Get(first)!.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_same_attempt_after_a_no_answer_is_the_documented_no_new_evidence_refusal_and_the_default_attempt_adds_no_marker()
    {
        var first = _cards.Raise(CoordinatorCardCodes.Parked, Run, Node);
        Assert.DoesNotContain("attempt=", _requests.Get(first)!.Evidence, StringComparison.Ordinal);
        await _requests.AnswerAsync(first, OwnerRequestStatuses.No, null, OwnerRequestActors.Owner);

        var ex = Assert.Throws<OwnerRequestException>(() => _cards.Raise(CoordinatorCardCodes.Parked, Run, Node));
        Assert.Equal(OwnerRequestCodes.NoNewEvidence, ex.Code);
        Assert.Empty(_requests.List(OwnerRequestStatuses.Open, 50));
    }

    [Fact]
    public void A_negative_attempt_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _cards.Raise(CoordinatorCardCodes.Parked, Run, Node, attempt: -1));
        Assert.Empty(_requests.List(OwnerRequestStatuses.Open, 50));
    }

    [Fact]
    public void Raise_with_too_many_open_requests_throws_the_documented_too_many_open_and_opens_nothing()   // M1(c)
    {
        for (var i = 0; i < 50; i++)
        {
            _requests.Open(new OwnerRequestInput(OwnerRequestKinds.Other, "filler " + i, "why", [], 0d, "benefit", null, "fallback", null, null, "filler-" + i, null), OwnerRequestActors.Assistant);
        }

        var ex = Assert.Throws<OwnerRequestException>(() => _cards.Raise(CoordinatorCardCodes.UnknownState, Run, Node));
        Assert.Equal(OwnerRequestCodes.TooManyOpen, ex.Code);
        Assert.DoesNotContain(_requests.List(OwnerRequestStatuses.Open, 200), r => r.SubjectId == Node);
    }

    [Fact]
    public void Different_cards_for_one_node_stay_separate()
    {
        var a = _cards.Raise(CoordinatorCardCodes.UnknownState, Run, Node);
        var b = _cards.Raise(CoordinatorCardCodes.Parked, Run, Node);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Unknown_card_code_throws_ArgumentException()
    {
        Assert.Throws<ArgumentException>(() => _cards.Raise("not_a_card", Run, Node));
        Assert.Throws<ArgumentException>(() => _cards.Resolve("not_a_card", Run, Node, "x"));
        Assert.Throws<ArgumentException>(() => _cards.Notify("not_a_notice", Run));
        Assert.Throws<ArgumentException>(() => _cards.Raise(null!, Run, Node));
        Assert.Throws<ArgumentException>(() => _cards.Raise("", Run, Node));
    }

    [Theory]
    [InlineData("")]
    [InlineData("run 1")]
    [InlineData("run-1\nforged")]
    [InlineData("run-1\n")]   // a trailing newline: `$` alone would accept it
    [InlineData("node-1\r\n")]
    [InlineData("run-\u0000")]
    [InlineData("../../etc")]
    [InlineData("token=sk-ant-0000")]
    public void A_malformed_id_is_refused_before_it_reaches_a_card(string bad)
    {
        Assert.Throws<ArgumentException>(() => _cards.Raise(CoordinatorCardCodes.Parked, bad, Node));
        Assert.Throws<ArgumentException>(() => _cards.Raise(CoordinatorCardCodes.Parked, Run, bad));
        Assert.Throws<ArgumentException>(() => _cards.Raise(CoordinatorCardCodes.Parked, new string('a', 200), Node));
        Assert.Throws<ArgumentException>(() => _cards.Raise(CoordinatorCardCodes.Parked, new string('a', 65), Node));
        Assert.Throws<ArgumentException>(() => _cards.Resolve(CoordinatorCardCodes.Parked, bad, Node, "x"));
        Assert.Throws<ArgumentException>(() => _cards.Notify(CoordinatorNoticeCodes.SpendOverEstimate, bad));
        Assert.Empty(_requests.List(OwnerRequestStatuses.Open, 50));
    }

    [Fact]
    public void Cards_are_opened_with_the_assistant_actor()
    {
        var id = _cards.Raise(CoordinatorCardCodes.ApprovePlan, Run, null);
        Assert.Equal(OwnerRequestActors.Assistant, _requests.Get(id)!.CreatedBy);
        Assert.Equal(OwnerRequestActors.Assistant, Assert.Single(_requests.History(id)).Actor);
        Assert.Contains(_audit.ReadAll(), a => a.Action == "owner_request.opened" && a.Actor == OwnerRequestActors.Assistant);
    }

    [Fact]
    public void Resolve_marks_the_open_card_done_and_a_second_resolve_is_false()
    {
        var id = _cards.Raise(CoordinatorCardCodes.ApprovePlan, Run, null);
        Assert.True(_cards.Resolve(CoordinatorCardCodes.ApprovePlan, Run, null, "approve"));
        Assert.NotEqual(OwnerRequestStatuses.Open, _requests.Get(id)!.Status);
        Assert.False(_cards.Resolve(CoordinatorCardCodes.ApprovePlan, Run, null, "approve"));
    }

    [Fact]
    public void Resolve_without_an_open_card_or_for_another_node_is_false_and_leaves_the_card_open()
    {
        Assert.False(_cards.Resolve(CoordinatorCardCodes.Parked, Run, Node, "x"));
        var id = _cards.Raise(CoordinatorCardCodes.Parked, Run, Node);
        Assert.False(_cards.Resolve(CoordinatorCardCodes.Parked, Run, "node-other00000", "x"));
        Assert.False(_cards.Resolve(CoordinatorCardCodes.UnknownState, Run, Node, "x"));
        Assert.Equal(OwnerRequestStatuses.Open, _requests.Get(id)!.Status);
    }

    [Fact]
    public void A_resolved_card_can_be_raised_again_as_a_new_request()
    {
        var first = _cards.Raise(CoordinatorCardCodes.Parked, Run, Node);
        Assert.True(_cards.Resolve(CoordinatorCardCodes.Parked, Run, Node, "ok"));
        var second = _cards.Raise(CoordinatorCardCodes.Parked, Run, Node);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void The_card_appears_in_the_decision_queue()
    {
        var id = _cards.Raise(CoordinatorCardCodes.UnknownState, Run, Node);
        var approvals = new ApprovalsService(new ApprovalStore(_paths), _audit, _bus);
        var queue = new DecisionQueue(approvals, _requests, _clock).Read();
        Assert.Contains(queue.Items, i => i.Id == "request:" + id);
    }

    [Fact]
    public void Notify_publishes_one_owner_event_with_only_the_code_and_the_run()
    {
        using var subscription = _bus.Subscribe(out var reader);
        _cards.Notify(CoordinatorNoticeCodes.SpendOverEstimate, Run);
        Assert.True(reader.TryRead(out var envelope));
        var json = System.Text.Json.JsonSerializer.Serialize(envelope);
        Assert.Contains(CoordinatorNoticeCodes.SpendOverEstimate, json, StringComparison.Ordinal);
        Assert.Contains(Run, json, StringComparison.Ordinal);
        Assert.False(reader.TryRead(out _));
    }

    [Fact]
    public void Notify_without_a_bus_is_a_no_op_and_Notify_with_a_bad_run_id_is_refused()
    {
        new CoordinatorCards(_requests, null).Notify(CoordinatorNoticeCodes.SpendOverEstimate, Run);
        Assert.Throws<ArgumentException>(() => _cards.Notify(CoordinatorNoticeCodes.SpendOverEstimate, "run 1\n"));
    }

    private sealed class NoMissions : IMissionPauser
    {
        public bool Exists(string missionId) => false;

        public bool Pause(string missionId, string reason) => false;

        public bool IsPausedForRequest(string missionId) => false;

        public Task<bool> ResumeAsync(string missionId, CancellationToken ct) => Task.FromResult(false);
    }

    private sealed class NoMemory : IRequestMemorySink
    {
        public void RecordDecision(string text, string reason, string source)
        {
        }
    }
}
