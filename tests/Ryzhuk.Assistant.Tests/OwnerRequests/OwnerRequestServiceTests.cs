using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.OwnerRequests;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.OwnerRequests;

/// <summary>TASK-047a2: owner requests (register, answers, fallback, re-ask rule, blocker tickets). Real SQLite and audit ledger, fake mission/memory.</summary>
public sealed class OwnerRequestServiceTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 19, 9, 0, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-owner-requests-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly OwnerRequestStore _store;
    private readonly AuditLedger _audit;
    private readonly TestClock _clock = new(T0);
    private readonly FakeMissions _missions = new();
    private readonly FakeMemory _memory = new();
    private readonly OwnerRequestService _service;

    public OwnerRequestServiceTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _store = new OwnerRequestStore(_paths);
        _audit = new AuditLedger(_paths);
        _service = new OwnerRequestService(_store, _audit, _clock, _missions, _memory);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private OwnerRequestInput Input(string what = "Un account sulla piattaforma X", string kind = "access", string? evidence = null, string? blocker = null, string? mission = null, DateTimeOffset? deadline = null, string? subject = "opp-000000000001") => new(
        kind, what, "Serve per l'esperimento", kind == "human_action" || blocker is not null ? ["Apri il sito", "Clicca su Registrati"] : [], 0, "Primi incassi", deadline ?? T0.AddDays(3),
        "Si usa la piattaforma gratuita Y", blocker, mission, subject, evidence);

    [Fact]
    public void Request_opens_audited_with_italian_steps_and_grants_nothing()
    {
        var created = _service.Open(Input("Firma il contratto", "human_action"), OwnerRequestActors.Assistant);
        Assert.Equal("open", created.Status);
        Assert.Equal(["Apri il sito", "Clicca su Registrati"], created.Steps);
        Assert.Equal("assistant", created.CreatedBy);
        Assert.False(created.BudgetZero);

        var audit = _audit.ReadAll().Where(r => r.Action == "owner_request.opened").ToList();
        Assert.Single(audit);
        Assert.DoesNotContain("Firma", System.Text.Json.JsonSerializer.Serialize(audit), StringComparison.Ordinal);
        Assert.Empty(_memory.Items);
    }

    [Fact]
    public async Task Only_the_owner_answers_and_the_answer_is_saved_in_memory_and_audited()
    {
        var created = _service.Open(Input(), OwnerRequestActors.Assistant);
        foreach (var actor in new[] { "assistant", "system", "untrusted" })
        {
            await Assert.ThrowsAsync<OwnerRequestException>(() => _service.AnswerAsync(created.Id, "yes", null, actor));
            await Assert.ThrowsAsync<OwnerRequestException>(() => _service.MarkDoneAsync(created.Id, null, actor));
        }

        Assert.Equal("open", _service.Get(created.Id)!.Status);

        var answered = await _service.AnswerAsync(created.Id, "yes", "Fatto, account creato", OwnerRequestActors.Owner);
        Assert.Equal("yes", answered.Status);
        Assert.False(answered.BudgetZero);
        var memory = Assert.Single(_memory.Items);
        Assert.Contains(created.Id, memory.Text, StringComparison.Ordinal);
        Assert.EndsWith("+untrusted", memory.Source, StringComparison.Ordinal);
        Assert.Single(_audit.ReadAll(), r => r.Action == "owner_request.answered");
        Assert.Equal(["opened", "answered"], _service.History(created.Id).Select(h => h.Event).ToArray());
    }

    [Fact]
    public async Task Double_answer_keeps_the_first_and_writes_nothing_more()
    {
        var created = _service.Open(Input(), OwnerRequestActors.Assistant);
        await _service.AnswerAsync(created.Id, "no", null, OwnerRequestActors.Owner);
        var ex = await Assert.ThrowsAsync<OwnerRequestException>(() => _service.AnswerAsync(created.Id, "yes", null, OwnerRequestActors.Owner));
        Assert.Equal(OwnerRequestCodes.InvalidState, ex.Code);
        Assert.Equal("no", _service.Get(created.Id)!.Status);
        Assert.Single(_memory.Items);
        Assert.Equal(2, _service.History(created.Id).Count);
        Assert.Equal(OwnerRequestCodes.InvalidAnswer, (await Assert.ThrowsAsync<OwnerRequestException>(() => _service.AnswerAsync(_service.Open(Input("Altro"), OwnerRequestActors.Owner).Id, "maybe", null, OwnerRequestActors.Owner))).Code);
        Assert.Equal(OwnerRequestCodes.NotFound, (await Assert.ThrowsAsync<OwnerRequestException>(() => _service.AnswerAsync("req-ffffffffffff", "yes", null, OwnerRequestActors.Owner))).Code);
    }

    [Theory]
    [InlineData("no")]
    [InlineData("partial")]
    public async Task No_or_partial_continues_at_budget_zero_and_is_asked_again_only_with_new_evidence(string answer)
    {
        var first = _service.Open(Input(evidence: "Nessun cliente ancora"), OwnerRequestActors.Assistant);
        var resolved = await _service.AnswerAsync(first.Id, answer, null, OwnerRequestActors.Owner);
        Assert.True(resolved.BudgetZero);
        Assert.Contains("budget zero", Assert.Single(_memory.Items).Text, StringComparison.Ordinal);

        foreach (var evidence in new string?[] { null, "", "  ", "nessun   CLIENTE ancora" })
        {
            Assert.Equal(OwnerRequestCodes.NoNewEvidence, Assert.Throws<OwnerRequestException>(() => _service.Open(Input(evidence: evidence), OwnerRequestActors.Assistant)).Code);
        }

        var again = _service.Open(Input(evidence: "Due clienti hanno risposto"), OwnerRequestActors.Assistant);
        Assert.Equal("open", again.Status);
        Assert.NotEqual(first.Id, again.Id);

        // The same new evidence is not new a second time.
        await _service.AnswerAsync(again.Id, "no", null, OwnerRequestActors.Owner);
        Assert.Equal(OwnerRequestCodes.NoNewEvidence, Assert.Throws<OwnerRequestException>(() => _service.Open(Input(evidence: "Due clienti hanno risposto"), OwnerRequestActors.Assistant)).Code);
    }

    [Fact]
    public async Task Yes_does_not_block_a_later_ask_and_an_identical_open_ask_is_refused()
    {
        var first = _service.Open(Input(), OwnerRequestActors.Assistant);
        Assert.Equal(OwnerRequestCodes.DuplicateOpen, Assert.Throws<OwnerRequestException>(() => _service.Open(Input(), OwnerRequestActors.Assistant)).Code);
        await _service.AnswerAsync(first.Id, "yes", null, OwnerRequestActors.Owner);
        Assert.Equal("open", _service.Open(Input(), OwnerRequestActors.Assistant).Status);
    }

    [Fact]
    public async Task Expired_request_records_the_fallback_and_cannot_be_answered_afterwards()
    {
        var created = _service.Open(Input(deadline: T0.AddHours(2)), OwnerRequestActors.Assistant);
        _clock.Advance(TimeSpan.FromHours(3));

        Assert.Equal(1, await _service.ExpireOverdueAsync());
        var expired = _service.Get(created.Id)!;
        Assert.Equal("expired", expired.Status);
        Assert.True(expired.BudgetZero);
        Assert.Contains("budget zero", Assert.Single(_memory.Items).Text, StringComparison.Ordinal);
        Assert.Equal(OwnerRequestCodes.InvalidState, (await Assert.ThrowsAsync<OwnerRequestException>(() => _service.AnswerAsync(created.Id, "yes", null, OwnerRequestActors.Owner))).Code);
        Assert.Equal(0, await _service.ExpireOverdueAsync());
        Assert.Single(_audit.ReadAll(), r => r.Action == "owner_request.expired");
    }

    [Fact]
    public void Reading_expires_overdue_requests_without_a_worker()
    {
        var created = _service.Open(Input(deadline: T0.AddHours(1)), OwnerRequestActors.Assistant);
        _clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal("expired", Assert.Single(_service.List(null, 10)).Status);
        Assert.Equal("expired", _service.Get(created.Id)!.Status);
    }

    [Fact]
    public async Task Reading_an_overdue_request_does_not_wait_for_the_mission_resume()
    {
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _missions.ResumeGate = gate;
        _missions.Known.Add("mission-slow");
        _service.Open(Input("Passo umano", "human_action", blocker: "captcha", mission: "mission-slow", deadline: T0.AddHours(1), subject: null), OwnerRequestActors.Assistant);
        _clock.Advance(TimeSpan.FromHours(2));

        var listed = await Task.Run(() => _service.List(null, 10)).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("expired", Assert.Single(listed).Status);
        Assert.DoesNotContain(_audit.ReadAll(), r => r.Action == "owner_request.mission_resumed");
        gate.SetResult(true);
        await _service.WhenResumesIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(_audit.ReadAll(), r => r.Action == "owner_request.mission_resumed");
    }

    [Fact]
    public async Task Two_concurrent_answers_with_a_suspended_resume_do_not_block_each_other()
    {
        var first = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _missions.ResumeGates["mission-1"] = first;
        _missions.ResumeGates["mission-2"] = second;
        _missions.Known.Add("mission-1");
        _missions.Known.Add("mission-2");
        var one = _service.Open(Input("Passo uno", "human_action", blocker: "captcha", mission: "mission-1", subject: null), OwnerRequestActors.Assistant);
        var two = _service.Open(Input("Passo due", "human_action", blocker: "kyc", mission: "mission-2", subject: null), OwnerRequestActors.Assistant);

        // StartNew keeps the returned task wrapped: the call itself must come back within 5 s (a blocking resume would hold the calling thread).
        var answerOne = await Task.Factory.StartNew(() => _service.AnswerAsync(one.Id, "yes", null, OwnerRequestActors.Owner), TaskCreationOptions.LongRunning).WaitAsync(TimeSpan.FromSeconds(5));
        var answerTwo = await Task.Factory.StartNew(() => _service.AnswerAsync(two.Id, "yes", null, OwnerRequestActors.Owner), TaskCreationOptions.LongRunning).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(answerOne.IsCompleted);
        Assert.False(answerTwo.IsCompleted);

        second.SetResult(true);
        Assert.Equal("yes", (await answerTwo.WaitAsync(TimeSpan.FromSeconds(5))).Status);
        Assert.False(answerOne.IsCompleted);
        first.SetResult(true);
        Assert.Equal("yes", (await answerOne.WaitAsync(TimeSpan.FromSeconds(5))).Status);
        Assert.Equal(2, _missions.Resumed.Count);
    }

    [Fact]
    public async Task A_failing_deferred_resume_is_audited_and_never_faults_the_background_task()
    {
        _missions.ThrowOnResume = true;
        _missions.Known.Add("mission-bad");
        var created = _service.Open(Input("Passo umano", "human_action", blocker: "captcha", mission: "mission-bad", deadline: T0.AddHours(1), subject: null), OwnerRequestActors.Assistant);
        _clock.Advance(TimeSpan.FromHours(2));

        Assert.Equal("expired", Assert.Single(_service.List(null, 10)).Status);
        await _service.WhenResumesIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Contains(_audit.ReadAll(), r => r.Action == "owner_request.resume_failed");
        Assert.DoesNotContain(_audit.ReadAll(), r => r.Action == "owner_request.mission_resumed");
        Assert.Equal("expired", _service.Get(created.Id)!.Status);
    }

    [Fact]
    public async Task The_synchronous_mark_done_hands_the_resume_to_the_background()
    {
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _missions.ResumeGate = gate;
        _missions.Known.Add("mission-sync");
        var created = _service.Open(Input("Passo umano", "human_action", blocker: "captcha", mission: "mission-sync", subject: null), OwnerRequestActors.Assistant);

        var done = await Task.Run(() => _service.MarkDone(created.Id, null, OwnerRequestActors.Owner)).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("done", done.Status);
        gate.SetResult(true);
        await _service.WhenResumesIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["mission-sync"], _missions.Resumed);
        Assert.Contains(_audit.ReadAll(), r => r.Action == "owner_request.mission_resumed");
    }

    [Fact]
    public async Task Blocker_ticket_pauses_the_mission_and_resumes_it_when_the_owner_marks_it_done()
    {
        _missions.Known.Add("mission-abc");
        var created = _service.Open(Input("Risolvi il captcha", "human_action", blocker: "captcha", mission: "mission-abc", subject: null), OwnerRequestActors.Assistant);
        Assert.Equal(["mission-abc"], _missions.Paused);
        Assert.Empty(_missions.Resumed);

        var done = await _service.MarkDoneAsync(created.Id, "Risolto", OwnerRequestActors.Owner);
        Assert.Equal("done", done.Status);
        Assert.False(done.BudgetZero);
        Assert.Equal(["mission-abc"], _missions.Resumed);
        Assert.Contains("fatta dal titolare", Assert.Single(_memory.Items).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_resumed_audit_is_not_written_when_the_resume_did_not_happen()
    {
        _missions.Known.Add("mission-1");
        _service.Open(Input("Passo umano", "human_action", blocker: "captcha", mission: "mission-1", deadline: T0.AddHours(1), subject: null), OwnerRequestActors.Assistant);
        _missions.ResumeHappens = false;

        _clock.Advance(TimeSpan.FromHours(2));
        await _service.ExpireOverdueAsync();

        Assert.Equal(["mission-1"], _missions.Resumed);
        Assert.DoesNotContain(_audit.ReadAll(), r => r.Action == "owner_request.mission_resumed");
        Assert.Contains(_audit.ReadAll(), r => r.Action == "owner_request.mission_left_paused");
    }

    [Theory]
    [InlineData("kyc")]
    [InlineData("2fa")]
    [InlineData("signature")]
    [InlineData("funds")]
    public async Task Every_blocker_kind_pauses_and_an_expired_one_resumes_the_mission_on_the_fallback(string blocker)
    {
        _missions.Known.Add("mission-1");
        var created = _service.Open(Input("Passo umano", "human_action", blocker: blocker, mission: "mission-1", deadline: T0.AddHours(1), subject: null), OwnerRequestActors.Assistant);
        Assert.Equal(["mission-1"], _missions.Paused);

        _clock.Advance(TimeSpan.FromHours(2));
        await _service.ExpireOverdueAsync();
        Assert.Equal(["mission-1"], _missions.Resumed);
        Assert.True(_service.Get(created.Id)!.BudgetZero);
        Assert.Contains(_audit.ReadAll(), r => r.Action == "owner_request.mission_resumed");
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("no")]
    [InlineData("partial")]
    public async Task Every_answer_resumes_a_mission_the_request_paused(string answer)
    {
        _missions.Known.Add("mission-a");
        var created = _service.Open(Input("Passo", "human_action", blocker: "captcha", mission: "mission-a", subject: null), OwnerRequestActors.Assistant);
        await _service.AnswerAsync(created.Id, answer, null, OwnerRequestActors.Owner);
        Assert.Equal(["mission-a"], _missions.Resumed);
    }

    [Theory]
    [InlineData("done")]
    [InlineData("yes")]
    [InlineData("no")]
    [InlineData("partial")]
    [InlineData("expired")]
    public async Task A_mission_the_owner_had_already_paused_stays_paused_after_answer_done_or_expiry(string resolution)
    {
        _missions.Known.Add("mission-own");
        _missions.PauseChanges = false;
        var created = _service.Open(Input("Passo", "human_action", blocker: "kyc", mission: "mission-own", deadline: T0.AddHours(1), subject: null), OwnerRequestActors.Assistant);

        switch (resolution)
        {
            case "done":
                await _service.MarkDoneAsync(created.Id, null, OwnerRequestActors.Owner);
                break;
            case "expired":
                _clock.Advance(TimeSpan.FromHours(2));
                await _service.ExpireOverdueAsync();
                break;
            default:
                await _service.AnswerAsync(created.Id, resolution, null, OwnerRequestActors.Owner);
                break;
        }

        Assert.NotEqual("open", _service.Get(created.Id)!.Status);
        Assert.Empty(_missions.Resumed);
    }

    [Fact]
    public async Task A_mission_is_resumed_only_when_the_last_open_blocker_is_resolved()
    {
        _missions.Known.Add("mission-two");
        var first = _service.Open(Input("Primo passo", "human_action", blocker: "captcha", mission: "mission-two", subject: null), OwnerRequestActors.Assistant);
        var second = _service.Open(Input("Secondo passo", "human_action", blocker: "2fa", mission: "mission-two", subject: null), OwnerRequestActors.Assistant);

        await _service.MarkDoneAsync(first.Id, null, OwnerRequestActors.Owner);
        Assert.Empty(_missions.Resumed);

        await _service.MarkDoneAsync(second.Id, null, OwnerRequestActors.Owner);
        Assert.Equal(["mission-two"], _missions.Resumed);
    }

    [Fact]
    public async Task A_mission_no_longer_paused_by_a_request_is_not_resumed_by_it()
    {
        _missions.Known.Add("mission-moved");
        var created = _service.Open(Input("Passo", "human_action", blocker: "captcha", mission: "mission-moved", subject: null), OwnerRequestActors.Assistant);
        _missions.PausedForRequest = false;

        await _service.MarkDoneAsync(created.Id, null, OwnerRequestActors.Owner);
        Assert.Empty(_missions.Resumed);
    }

    [Fact]
    public void The_pause_flag_is_stored_with_the_request()
    {
        _missions.Known.Add("mission-flag");
        var ours = _service.Open(Input("Nostro", "human_action", blocker: "captcha", mission: "mission-flag", subject: null), OwnerRequestActors.Assistant);
        Assert.True(new OwnerRequestStore(_paths).Get(ours.Id)!.PausedMission);

        _missions.Known.Add("mission-own");
        _missions.PauseChanges = false;
        _missions.PausedForRequest = false;
        var theirs = _service.Open(Input("Loro", "human_action", blocker: "captcha", mission: "mission-own", subject: null), OwnerRequestActors.Assistant);
        Assert.False(new OwnerRequestStore(_paths).Get(theirs.Id)!.PausedMission);
    }

    [Fact]
    public void Blocker_on_an_unknown_mission_or_without_one_is_refused_and_nothing_is_stored()
    {
        Assert.Equal(OwnerRequestCodes.InvalidMission, Assert.Throws<OwnerRequestException>(() => _service.Open(Input("x", "human_action", blocker: "captcha", mission: "mission-zzz", subject: null), OwnerRequestActors.Assistant)).Code);
        Assert.Equal(OwnerRequestCodes.InvalidField, Assert.Throws<OwnerRequestException>(() => _service.Open(Input("x", "human_action", blocker: "captcha", mission: null, subject: null), OwnerRequestActors.Assistant)).Code);
        Assert.Equal(OwnerRequestCodes.InvalidField, Assert.Throws<OwnerRequestException>(() => _service.Open(Input("x", "human_action", blocker: "teleport", mission: "m", subject: null), OwnerRequestActors.Assistant)).Code);
        Assert.Empty(_missions.Paused);
        Assert.Empty(_service.List(null, 10));
    }

    [Fact]
    public async Task A_failing_pause_or_memory_write_never_undoes_the_owner_answer_and_is_audited()
    {
        _missions.Known.Add("mission-9");
        _missions.ThrowOnResume = true;
        _memory.Throw = true;
        var created = _service.Open(Input("Passo", "human_action", blocker: "kyc", mission: "mission-9", subject: null), OwnerRequestActors.Assistant);

        var done = await _service.MarkDoneAsync(created.Id, null, OwnerRequestActors.Owner);
        Assert.Equal("done", done.Status);
        Assert.Equal("done", _service.Get(created.Id)!.Status);
        Assert.Single(_audit.ReadAll(), r => r.Action == "owner_request.memory_failed");
        Assert.Single(_audit.ReadAll(), r => r.Action == "owner_request.resume_failed");
    }

    [Theory]
    [InlineData("answer")]
    [InlineData("done")]
    [InlineData("expire")]
    public async Task A_cancellation_after_the_commit_still_records_the_memory_and_resumes_the_mission(string path)
    {
        using var cts = new CancellationTokenSource();
        var cancelling = new OwnerRequestService(_store, new CancellingAudit(_paths, cts), _clock, _missions, _memory);
        _missions.Known.Add("mission-late");
        var created = cancelling.Open(Input("Passo umano", "human_action", blocker: "captcha", mission: "mission-late", deadline: T0.AddHours(1), subject: null), OwnerRequestActors.Assistant);
        if (path == "expire")
        {
            _clock.Advance(TimeSpan.FromHours(2));
        }

        // The commit's own audit callback cancels the token: the answer is already stored, so the memory record and the resume must still happen.
        _ = path switch
        {
            "answer" => await cancelling.AnswerAsync(created.Id, "yes", null, OwnerRequestActors.Owner, cts.Token),
            "done" => await cancelling.MarkDoneAsync(created.Id, null, OwnerRequestActors.Owner, cts.Token),
            _ => (await cancelling.ExpireOverdueAsync(cts.Token)) == 1 ? created : throw new InvalidOperationException("nothing expired"),
        };

        Assert.True(cts.IsCancellationRequested);
        Assert.Contains(created.Id, Assert.Single(_memory.Items).Text, StringComparison.Ordinal);
        Assert.Equal(["mission-late"], _missions.Resumed);
        Assert.False(_missions.LastResumeToken.CanBeCanceled, "the resume after the commit takes no cancellable token");
        Assert.Contains(_audit.ReadAll(), r => r.Action == "owner_request.mission_resumed");
    }

    [Fact]
    public async Task Stopping_the_host_waits_for_a_pending_background_resume()
    {
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _missions.ResumeGate = gate;
        _missions.Known.Add("mission-stop");
        var created = _service.Open(Input("Passo umano", "human_action", blocker: "captcha", mission: "mission-stop", subject: null), OwnerRequestActors.Assistant);
        _ = _service.MarkDone(created.Id, null, OwnerRequestActors.Owner);
        var drain = new OwnerRequestResumeDrain(_service);
        await drain.StartAsync(CancellationToken.None);

        var stopping = drain.StopAsync(CancellationToken.None);

        Assert.False(stopping.IsCompleted, "the resume is still pending, so the stop waits");
        gate.SetResult(true);
        await stopping.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(_audit.ReadAll(), r => r.Action == "owner_request.mission_resumed");
    }

    [Fact]
    public async Task Stopping_the_host_gives_up_when_the_stop_token_is_cancelled()
    {
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _missions.ResumeGate = gate;
        _missions.Known.Add("mission-stop-late");
        var created = _service.Open(Input("Passo umano", "human_action", blocker: "captcha", mission: "mission-stop-late", subject: null), OwnerRequestActors.Assistant);
        _ = _service.MarkDone(created.Id, null, OwnerRequestActors.Owner);
        using var cts = new CancellationTokenSource();
        var stopping = new OwnerRequestResumeDrain(_service).StopAsync(cts.Token);

        await cts.CancelAsync();

        await stopping.WaitAsync(TimeSpan.FromSeconds(5));
        gate.SetResult(true);
        await _service.WhenResumesIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Failing_audit_rolls_back_open_and_answer()
    {
        var created = _service.Open(Input(), OwnerRequestActors.Assistant);
        var failing = new OwnerRequestService(_store, new ThrowingAudit(_paths), _clock, _missions, _memory);

        await Assert.ThrowsAsync<IOException>(() => failing.AnswerAsync(created.Id, "yes", null, OwnerRequestActors.Owner));
        Assert.Throws<IOException>(() => failing.Open(Input("Altro"), OwnerRequestActors.Assistant));

        Assert.Equal("open", _service.Get(created.Id)!.Status);
        Assert.Single(_service.List(null, 10));
        Assert.Empty(_memory.Items);
    }

    [Fact]
    public void Open_requests_are_capped_so_the_assistant_cannot_flood_the_owner()
    {
        for (var i = 0; i < OwnerRequestStore.MaxOpen; i++)
        {
            _service.Open(Input("Richiesta numero " + i, subject: "opp-" + i), OwnerRequestActors.Assistant);
        }

        Assert.Equal(OwnerRequestCodes.TooManyOpen, Assert.Throws<OwnerRequestException>(() => _service.Open(Input("Una in piu"), OwnerRequestActors.Assistant)).Code);
        Assert.Equal(OwnerRequestStore.MaxOpen, _service.List("open", 200).Count);
    }

    [Fact]
    public void Concurrent_identical_asks_open_exactly_one()
    {
        var outcomes = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 8, _ =>
        {
            try
            {
                outcomes.Add(_service.Open(Input(), OwnerRequestActors.Assistant).Id);
            }
            catch (OwnerRequestException ex)
            {
                outcomes.Add(ex.Code);
            }
        });

        Assert.Single(outcomes, o => o.StartsWith("req-", StringComparison.Ordinal));
        Assert.Single(_service.List("open", 10));
    }

    [Theory]
    [InlineData("kind", "bogus")]
    [InlineData("what", "")]
    [InlineData("what", "nul\0byte")]
    [InlineData("cost", "-1")]
    [InlineData("cost", "NaN")]
    [InlineData("deadline", "past")]
    [InlineData("steps", "toomany")]
    [InlineData("human_action", "nosteps")]
    public void Invalid_input_is_refused_and_nothing_is_stored(string field, string value)
    {
        var good = Input();
        var bad = (field, value) switch
        {
            ("kind", _) => good with { Kind = value },
            ("what", _) => good with { What = value },
            ("cost", "-1") => good with { CostEur = -1 },
            ("cost", _) => good with { CostEur = double.NaN },
            ("deadline", _) => good with { Deadline = T0.AddMinutes(-1) },
            ("steps", _) => good with { Steps = Enumerable.Repeat("passo", OwnerRequestService.MaxSteps + 1).ToList() },
            _ => good with { Kind = "human_action", Steps = [] },
        };

        Assert.Throws<OwnerRequestException>(() => _service.Open(bad, OwnerRequestActors.Assistant));
        Assert.Throws<OwnerRequestException>(() => _service.Open(good with { Why = new string('x', OwnerRequestService.MaxTextLength + 1) }, OwnerRequestActors.Assistant));
        Assert.Empty(_service.List(null, 10));
    }

    [Fact]
    public void Events_are_append_only_in_the_database()
    {
        var created = _service.Open(Input(), OwnerRequestActors.Assistant);
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        foreach (var sql in new[] { "UPDATE owner_request_events SET status = 'x'", "DELETE FROM owner_request_events" })
        {
            using var command = connection.CreateCommand();
#pragma warning disable CA2100
            command.CommandText = sql;
#pragma warning restore CA2100
            Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
        }

        Assert.Single(_service.History(created.Id));
    }

    private sealed class FakeMissions : IMissionPauser
    {
        public HashSet<string> Known { get; } = [];

        public List<string> Paused { get; } = [];

        public List<string> Resumed { get; } = [];

        public bool ThrowOnResume { get; set; }

        /// <summary>False models the owner replacing the pause between the check and the resume: nothing was resumed.</summary>
        public bool ResumeHappens { get; set; } = true;

        /// <summary>False models a mission the owner already paused: the request's pause changes nothing.</summary>
        public bool PauseChanges { get; set; } = true;

        /// <summary>Whether the mission is paused with a request's reason right now (false once the owner resumed or re-paused it by hand).</summary>
        public bool PausedForRequest { get; set; }

        public bool Exists(string missionId) => Known.Contains(missionId);

        public bool Pause(string missionId, string reason)
        {
            Paused.Add(missionId);
            if (PauseChanges)
            {
                PausedForRequest = true;
            }

            return PauseChanges;
        }

        public bool IsPausedForRequest(string missionId) => PausedForRequest;

        /// <summary>When set, every resume stays pending until the test completes it.</summary>
        public TaskCompletionSource<bool>? ResumeGate { get; set; }

        /// <summary>Per mission: that resume stays pending until the test completes it.</summary>
        public Dictionary<string, TaskCompletionSource<bool>> ResumeGates { get; } = [];

        /// <summary>The token the last resume was given (default when none ran yet).</summary>
        public CancellationToken LastResumeToken { get; private set; }

        public async Task<bool> ResumeAsync(string missionId, CancellationToken ct)
        {
            LastResumeToken = ct;
            if (ThrowOnResume)
            {
                throw new InvalidOperationException("resume failed");
            }

            lock (Resumed)
            {
                Resumed.Add(missionId);
            }

            var gate = ResumeGates.GetValueOrDefault(missionId) ?? ResumeGate;
            if (gate is not null)
            {
                await gate.Task.WaitAsync(ct);
            }

            return ResumeHappens;
        }
    }

    private sealed class FakeMemory : IRequestMemorySink
    {
        public List<(string Text, string Reason, string Source)> Items { get; } = [];

        public bool Throw { get; set; }

        public void RecordDecision(string text, string reason, string source)
        {
            if (Throw)
            {
                throw new IOException("memory down");
            }

            Items.Add((text, reason, source));
        }
    }

    private sealed class ThrowingAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw new IOException("audit down");
    }

    /// <summary>Cancels the given token right after the answer's audit row is written, i.e. after the store committed the resolution.</summary>
    private sealed class CancellingAudit(AssistantDataPaths paths, CancellationTokenSource cts) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            var record = base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
            if (action is "owner_request.answered" or "owner_request.expired")
            {
                cts.Cancel();
            }

            return record;
        }
    }
}
