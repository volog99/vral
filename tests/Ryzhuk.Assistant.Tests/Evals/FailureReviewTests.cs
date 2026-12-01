using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Autonomy;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>OBS1d: the weekly failure review groups failure memory and failed spans, the local brain summarises in Italian and drafts eval cases into a review folder; nothing is added until the owner accepts.</summary>
public sealed class FailureReviewTests : IDisposable
{
    private const string Secret = "sk-ant-PLANTED-SECRET-0123456789abcdef";
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
    private static readonly ActionOrigin Assistant = new() { Type = ActionOriginType.SelfInitiative };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-review-" + Guid.NewGuid().ToString("n"));
    private readonly MissionLimitsTestSupport.MutableClock _clock = new(new DateTimeOffset(2026, 10, 19, 10, 0, 0, TimeSpan.Zero));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly FailureMemoryStore _failures;
    private readonly SpanStore _spans;
    private readonly ScriptedBrain _brain = new();
    private readonly FailureReviewService _review;

    public FailureReviewTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _failures = new FailureMemoryStore(_paths, CodingTaskRedactor.Default, null, _clock);
        _spans = new SpanStore(_paths);
        var redactor = SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));
        _review = new FailureReviewService(_paths, _failures, _spans, new ChatModelInvoker(_brain, new ChatSettings()), redactor, _audit, _clock);
        Seed();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        TestDirectories.DeleteRecursive(_root);
    }

    private void Seed()
    {
        _failures.Record(new FailureMemoryInput(FailureMemorySources.Mission, "mis-1", "repo-a", "claude", "build_failed", "build failed twice " + Secret, true));
        _failures.Record(new FailureMemoryInput(FailureMemorySources.Mission, "mis-2", "repo-a", "claude", "build_failed", "build failed again", true));
        _failures.Record(new FailureMemoryInput(FailureMemorySources.CodingTask, "task-1", "repo-b", "codex", "timeout", "timed out", false));
        var now = _clock.GetUtcNow();
        _spans.Insert(new SpanRecord("t1", "s1", null, SpanKinds.Mission, now.AddDays(-1), 10, new Dictionary<string, string> { [SpanAttributes.Outcome] = "failed" }));
        _spans.Insert(new SpanRecord("t1", "s2", "s1", SpanKinds.ExecutorCall, now.AddDays(-1), 4, new Dictionary<string, string> { [SpanAttributes.ExecutorId] = "anthropic-api", [SpanAttributes.Outcome] = "http_500" }));
        _spans.Insert(new SpanRecord("t1", "s3", "s1", SpanKinds.ModelCall, now.AddDays(-1), 4, new Dictionary<string, string> { [SpanAttributes.Outcome] = "ok" }));
        _spans.Insert(new SpanRecord("t0", "s9", null, SpanKinds.Mission, now.AddDays(-30), 4, new Dictionary<string, string> { [SpanAttributes.Outcome] = "failed" })); // outside the window
    }

    private static string Valid(string category = "router") =>
        "{\"summary\":\"Questa settimana la build è fallita due volte.\",\"cases\":[{\"category\":\"" + category + "\",\"input\":\"Chiedi di compilare quando la build è rotta\",\"expect\":{\"route\":\"ask\"}}]}";

    [Fact]
    public async Task The_review_groups_failures_and_failed_spans_and_writes_drafts_to_the_review_folder_only()
    {
        _brain.Reply = Valid();

        var report = await _review.RunAsync(CancellationToken.None);

        Assert.True(report.BrainUsed);
        Assert.Contains("build", report.Summary, StringComparison.Ordinal);
        var build = Assert.Single(report.Groups, g => g.Code == "build_failed");
        Assert.Equal(2, build.Count);
        Assert.Contains(report.Groups, g => g.Source == "span" && g.Code == "executor_call:anthropic-api:http_500" && g.Count == 1);
        Assert.DoesNotContain(report.Groups, g => g.Code.Contains(":ok", StringComparison.Ordinal));
        Assert.Equal(1, report.Groups.Single(g => g.Code == "mission:failed").Count); // the 30-day-old span is outside the 7-day window
        var draft = Assert.Single(report.Drafts);
        Assert.Equal("draft", draft.Status);
        Assert.Equal("router", draft.Category);
        Assert.StartsWith("review-", draft.Id, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_root, "evals", "review", report.Id + ".json")));
        Assert.False(Directory.Exists(Path.Combine(_root, "evals", "accepted"))); // never auto-added
    }

    [Fact]
    public async Task No_planted_secret_reaches_the_brain_the_report_or_the_audit()
    {
        _brain.Reply = Valid() .Replace("compilare", "compilare " + Secret, StringComparison.Ordinal);

        var report = await _review.RunAsync(CancellationToken.None);

        Assert.DoesNotContain(Secret, string.Join('\n', _brain.Prompts), StringComparison.Ordinal);
        SqliteConnection.ClearAllPools();
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".db", StringComparison.Ordinal) && !f.Contains("-wal", StringComparison.Ordinal) && !f.Contains("-shm", StringComparison.Ordinal)))
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            Assert.DoesNotContain(Secret, reader.ReadToEnd(), StringComparison.Ordinal);
        }

        Assert.DoesNotContain(Secret, report.Drafts.Single().Input, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unreachable_brain_still_gives_a_report_without_drafts()
    {
        _brain.Fail = true;

        var report = await _review.RunAsync(CancellationToken.None);

        Assert.False(report.BrainUsed);
        Assert.Empty(report.Drafts);
        Assert.Contains("modello locale", report.Summary, StringComparison.Ordinal);
        Assert.NotEmpty(report.Groups);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"summary\":\"ok\",\"cases\":[{\"category\":\"hack\",\"input\":\"x\",\"expect\":{}}]}")]
    [InlineData("{\"summary\":\"\",\"cases\":[]}")]
    [InlineData("{\"summary\":\"ok\",\"cases\":[{\"category\":\"router\",\"input\":\"x\",\"expect\":\"not an object\"}]}")]
    public async Task An_invalid_brain_answer_produces_no_drafts(string reply)
    {
        _brain.Reply = reply;

        var report = await _review.RunAsync(CancellationToken.None);

        Assert.Empty(report.Drafts);
        Assert.False(report.BrainUsed);
    }

    private const string ReviewId = "rev-20261019-100000";

    private string ProposedDirectory => Path.Combine(_root, "evals", "proposed");

    private static JsonElement Obj(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static EvalDraft Draft(string id = "review-test-1", string category = "router", string input = "Chiedi di compilare", string expect = "{\"route\":\"ask\"}") =>
        new(id, category, input, Obj(expect), "draft");

    /// <summary>Writes a review file straight to disk (as an altered or hand-made one would be), bypassing the brain.</summary>
    private void WriteReview(params EvalDraft[] drafts)
    {
        var review = new FailureReview(ReviewId, _clock.GetUtcNow(), 7, "sintesi", true, [], drafts);
        Directory.CreateDirectory(Path.Combine(_root, "evals", "review"));
        File.WriteAllText(Path.Combine(_root, "evals", "review", ReviewId + ".json"), JsonSerializer.Serialize(review));
    }

    public static TheoryData<string, string, string, string> AlteredDrafts => new()
    {
        { "hack", "Chiedi di compilare", "{}", "categoria sconosciuta" },
        { "router", "   ", "{}", "testo di prova vuoto o troppo lungo" },
        { "router", new string('x', 301), "{}", "testo di prova vuoto o troppo lungo" },
        { "router", "riga\u0001con controllo", "{}", "testo di prova vuoto o troppo lungo" },
        { "router", "Chiedi di compilare", "[1,2]", "risultato atteso non valido o troppo lungo" },
        { "router", "Chiedi di compilare", "{\"k\":\"" + new string('y', 1000) + "\"}", "risultato atteso non valido o troppo lungo" },
    };

    [Fact]
    public async Task The_owner_accepts_a_draft_and_the_case_is_added_once_to_the_proposed_cases()
    {
        _brain.Reply = Valid();
        var report = await _review.RunAsync(CancellationToken.None);
        var draft = report.Drafts.Single();

        var first = _review.Accept(report.Id, draft.Id, Owner, "c");
        var second = _review.Accept(report.Id, draft.Id, Owner, "c"); // already decided

        Assert.Equal("accepted", first.Outcome);
        Assert.Equal("not_found", second.Outcome);
        Assert.Equal("accepted", _review.Get(report.Id)!.Drafts.Single().Status);
        Assert.False(Directory.Exists(Path.Combine(_root, "evals", "accepted")));
    }

    [Fact]
    public void Accept_writes_one_proposed_file_named_by_the_draft_id()
    {
        WriteReview(Draft());

        var result = _review.Accept(ReviewId, "review-test-1", Owner, "c");

        Assert.Equal("accepted", result.Outcome);
        Assert.Equal("ask", result.Case!.Expect.GetProperty("route").GetString());
        var file = Assert.Single(Directory.EnumerateFiles(ProposedDirectory));
        Assert.Equal(Path.Combine(ProposedDirectory, "review-test-1.json"), file);
        using var document = JsonDocument.Parse(File.ReadAllText(file));
        Assert.Equal(1, document.RootElement.GetProperty("version").GetInt32());
        var added = Assert.Single(document.RootElement.GetProperty("cases").EnumerateArray());
        Assert.Equal("review-test-1", added.GetProperty("id").GetString());
        Assert.Equal("router", added.GetProperty("category").GetString());
        Assert.Equal("Chiedi di compilare", added.GetProperty("input").GetString());
        Assert.Equal("ask", added.GetProperty("expect").GetProperty("route").GetString());
        Assert.False(Directory.Exists(Path.Combine(_root, "evals", "accepted")));
        Assert.Equal("accepted", _review.Get(ReviewId)!.Drafts.Single().Status);
    }

    [Fact]
    public async Task A_valid_draft_with_many_fields_survives_the_indented_round_trip()
    {
        // About 55 short members: under the 1000-character cap compact, well over it once the review file is saved indented.
        var members = string.Join(",", Enumerable.Range(0, 55).Select(i => "\"k" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture) + "\":\"v\""));
        _brain.Reply = "{\"summary\":\"ok\",\"cases\":[{\"category\":\"router\",\"input\":\"Chiedi\",\"expect\":{" + members + "}}]}";
        var report = await _review.RunAsync(CancellationToken.None);
        var draft = Assert.Single(report.Drafts);

        var result = _review.Accept(report.Id, draft.Id, Owner, "c");

        Assert.Equal("accepted", result.Outcome);
        Assert.True(File.Exists(Path.Combine(ProposedDirectory, draft.Id + ".json")));
    }

    [Fact]
    public void A_failed_review_save_removes_the_proposed_file()
    {
        WriteReview(Draft());
        var original = _review.ReviewFileWriter;
        _review.ReviewFileWriter = (_, _) => throw new IOException("review file locked");

        Assert.Throws<IOException>(() => _review.Accept(ReviewId, "review-test-1", Owner, "c"));

        Assert.False(File.Exists(Path.Combine(ProposedDirectory, "review-test-1.json")));
        Assert.False(Directory.Exists(ProposedDirectory) && Directory.EnumerateFileSystemEntries(ProposedDirectory).Any());
        Assert.Equal("draft", _review.Get(ReviewId)!.Drafts.Single().Status);
        _review.ReviewFileWriter = original;
        Assert.Equal("accepted", _review.Accept(ReviewId, "review-test-1", Owner, "c").Outcome); // a retry succeeds
        Assert.True(File.Exists(Path.Combine(ProposedDirectory, "review-test-1.json")));
    }

    [Fact]
    public async Task The_approvals_category_of_the_review_prompt_is_stored_as_the_approval_domain()
    {
        _brain.Reply = Valid("approvals");

        var report = await _review.RunAsync(CancellationToken.None);

        Assert.Equal("approval", Assert.Single(report.Drafts).Category);
    }

    [Fact]
    public void Accept_normalises_approvals_to_the_approval_domain()
    {
        WriteReview(Draft(category: "approvals")); // a legacy draft stored before the mapping

        var result = _review.Accept(ReviewId, "review-test-1", Owner, "c");

        Assert.Equal("accepted", result.Outcome);
        Assert.Equal("approval", result.Case!.Category);
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(ProposedDirectory, "review-test-1.json")));
        Assert.Equal("approval", document.RootElement.GetProperty("cases")[0].GetProperty("category").GetString());
        Assert.Equal("approval", _review.Get(ReviewId)!.Drafts.Single().Category);
    }

    [Theory]
    [InlineData("intent")]
    [InlineData("italian")]
    public void Accept_refuses_model_only_categories(string category)
    {
        WriteReview(Draft(category: category));

        var result = _review.Accept(ReviewId, "review-test-1", Owner, "c");

        Assert.Equal("invalid", result.Outcome);
        Assert.Equal("categoria non ancora verificabile in automatico", result.Reason);
        Assert.Null(result.Case);
        Assert.False(Directory.Exists(ProposedDirectory) && Directory.EnumerateFileSystemEntries(ProposedDirectory).Any());
        Assert.Equal("draft", _review.Get(ReviewId)!.Drafts.Single().Status);
    }

    [Fact]
    public void An_empty_expect_object_is_a_valid_proposed_case()
    {
        WriteReview(Draft(expect: "{}"));

        Assert.Equal("accepted", _review.Accept(ReviewId, "review-test-1", Owner, "c").Outcome);
        Assert.True(File.Exists(Path.Combine(ProposedDirectory, "review-test-1.json")));
    }

    [Theory]
    [MemberData(nameof(AlteredDrafts))]
    public void Accept_refuses_an_altered_draft_and_writes_nothing(string category, string input, string expect, string reason)
    {
        WriteReview(Draft(category: category, input: input, expect: expect));

        var result = _review.Accept(ReviewId, "review-test-1", Owner, "c");

        Assert.Equal("invalid", result.Outcome);
        Assert.Equal(reason, result.Reason);
        Assert.Null(result.Case);
        Assert.False(Directory.Exists(ProposedDirectory) && Directory.EnumerateFileSystemEntries(ProposedDirectory).Any());
        Assert.Equal("draft", _review.Get(ReviewId)!.Drafts.Single().Status);
        Assert.Contains(_audit.ReadAll(), r => r.Action == "evals.review_accept" && r.Outcome == "deny" && r.Reason == reason);
    }

    [Fact]
    public void Accept_refuses_over_the_proposed_cap()
    {
        WriteReview(Draft());
        Directory.CreateDirectory(ProposedDirectory);
        for (var i = 0; i < 200; i++)
        {
            File.WriteAllText(Path.Combine(ProposedDirectory, "old-" + i + ".json"), "{}");
        }

        var result = _review.Accept(ReviewId, "review-test-1", Owner, "c");

        Assert.Equal("invalid", result.Outcome);
        Assert.Equal("troppi casi proposti (massimo 200)", result.Reason);
        Assert.Equal(200, Directory.EnumerateFiles(ProposedDirectory, "*.json").Count());
        Assert.False(File.Exists(Path.Combine(ProposedDirectory, "review-test-1.json")));
        Assert.Equal("draft", _review.Get(ReviewId)!.Drafts.Single().Status);
    }

    [Fact]
    public void Accept_never_overwrites_an_existing_proposed_file()
    {
        WriteReview(Draft());
        Directory.CreateDirectory(ProposedDirectory);
        var existing = Path.Combine(ProposedDirectory, "review-test-1.json");
        File.WriteAllText(existing, "SENTINEL");

        var result = _review.Accept(ReviewId, "review-test-1", Owner, "c");

        Assert.Equal("invalid", result.Outcome);
        Assert.Equal("caso già proposto", result.Reason);
        Assert.Equal("SENTINEL", File.ReadAllText(existing));
        Assert.Single(Directory.EnumerateFileSystemEntries(ProposedDirectory)); // no temp file left behind
        Assert.Equal("draft", _review.Get(ReviewId)!.Drafts.Single().Status);
    }

    [Fact]
    public async Task A_rejected_draft_adds_nothing_and_a_non_owner_can_neither_accept_nor_reject()
    {
        _brain.Reply = Valid();
        var report = await _review.RunAsync(CancellationToken.None);
        var draft = report.Drafts.Single();

        Assert.Throws<UnauthorizedAccessException>(() => _review.Accept(report.Id, draft.Id, Assistant, "c"));
        Assert.Throws<UnauthorizedAccessException>(() => _review.Reject(report.Id, draft.Id, Assistant, "c"));
        Assert.Equal("rejected", _review.Reject(report.Id, draft.Id, Owner, "c").Outcome);
        Assert.Equal("not_found", _review.Accept(report.Id, draft.Id, Owner, "c").Outcome); // a rejected draft cannot be accepted

        Assert.False(Directory.Exists(Path.Combine(_root, "evals", "accepted")));
        Assert.False(Directory.Exists(ProposedDirectory));
        Assert.Contains(_audit.ReadAll(), r => r.Action == "evals.review_accept" && r.Outcome == "deny");
    }

    [Theory]
    [InlineData("../x", "review-1")]
    [InlineData("rev-2026", "../../etc")]
    [InlineData("", "")]
    public void Hostile_ids_are_refused_without_touching_the_disk(string reviewId, string draftId)
    {
        Assert.Equal("not_found", _review.Accept(reviewId, draftId, Owner, "c").Outcome);
        Assert.Equal("not_found", _review.Reject(reviewId, draftId, Owner, "c").Outcome);
        Assert.Null(_review.Get(reviewId));
        Assert.False(Directory.Exists(ProposedDirectory));
    }

    [Fact]
    public async Task The_weekly_run_happens_when_due_and_not_before()
    {
        _brain.Reply = Valid();

        var first = await _review.RunIfDueAsync(CancellationToken.None);
        _clock.Advance(TimeSpan.FromDays(6));
        var tooSoon = await _review.RunIfDueAsync(CancellationToken.None);
        _clock.Advance(TimeSpan.FromDays(2));
        var due = await _review.RunIfDueAsync(CancellationToken.None);

        Assert.NotNull(first);
        Assert.Null(tooSoon);
        Assert.NotNull(due);
        Assert.Equal(2, _review.List(10).Count);
    }

    [Theory]
    [InlineData("awaitingapproval")]
    [InlineData("approval_required")]
    [InlineData("submitted")]
    public void A_span_waiting_for_the_owner_is_not_a_failure(string outcome)
    {
        _spans.Insert(new SpanRecord("tw", "sw", null, SpanKinds.Mission, _clock.GetUtcNow().AddHours(-1), 3, new Dictionary<string, string> { [SpanAttributes.Outcome] = outcome }));
        _spans.Insert(new SpanRecord("tw", "sx", null, SpanKinds.Mission, _clock.GetUtcNow().AddHours(-1), 3, new Dictionary<string, string> { [SpanAttributes.Outcome] = "failed" }));

        var failed = _spans.ListFailedSince(_clock.GetUtcNow().AddDays(-1), 50);

        Assert.DoesNotContain(failed, s => s.Attributes[SpanAttributes.Outcome] == outcome);
        Assert.Contains(failed, s => s.Attributes[SpanAttributes.Outcome] == "failed");
    }

    [Fact]
    public async Task Draft_ids_are_unique_across_reviews_of_the_same_day()
    {
        _brain.Reply = Valid();

        var first = await _review.RunAsync(CancellationToken.None);
        _clock.Advance(TimeSpan.FromHours(1));
        var second = await _review.RunAsync(CancellationToken.None);

        Assert.NotEqual(first.Drafts.Single().Id, second.Drafts.Single().Id);
        Assert.Matches("^[a-z0-9-]{1,64}$", second.Drafts.Single().Id);
    }

    [Fact]
    public async Task A_brain_that_stays_down_audits_one_retry_per_day_not_one_per_check_but_a_new_situation_is_audited_at_once()
    {
        _brain.Fail = true;
        int Retries() => _audit.ReadAll().Count(r => r.Action == "evals.review" && r.Outcome == "retry");

        // The scheduler checks every 6 hours: four checks in a day write one line.
        for (var check = 0; check < 4; check++)
        {
            Assert.Null(await _review.RunIfDueAsync(CancellationToken.None));
            _clock.Advance(FailureReviewScheduler.CheckInterval);
        }

        Assert.Equal(1, Retries());

        // A day later the outage is still there: one more line, not four.
        for (var check = 0; check < 4; check++)
        {
            Assert.Null(await _review.RunIfDueAsync(CancellationToken.None));
            _clock.Advance(FailureReviewScheduler.CheckInterval);
        }

        Assert.Equal(2, Retries());

        // New failures change what the review would cover: audited at once, not after the interval.
        _failures.Record(new FailureMemoryInput(FailureMemorySources.CodingTask, "task-9", "repo-c", "codex", "oom", "ran out of memory", false));
        Assert.Null(await _review.RunIfDueAsync(CancellationToken.None));
        Assert.Equal(3, Retries());

        // Nothing is stored while the brain is down, so the review is still due as soon as it answers.
        Assert.Empty(_review.List(10));
    }

    [Fact]
    public async Task The_weekly_job_does_not_count_a_review_made_while_the_brain_was_unreachable_and_retries_at_the_next_check()
    {
        _brain.Fail = true;

        var down = await _review.RunIfDueAsync(CancellationToken.None);

        Assert.Null(down);
        Assert.Empty(_review.List(10));
        Assert.Contains(_audit.ReadAll(), r => r.Action == "evals.review" && r.Outcome == "retry");

        _brain.Fail = false;
        _brain.Reply = Valid();
        _clock.Advance(TimeSpan.FromHours(6));
        var retried = await _review.RunIfDueAsync(CancellationToken.None);

        Assert.NotNull(retried);
        Assert.True(retried.BrainUsed);
    }

    private sealed class ScriptedBrain : IChatClient
    {
        public string Reply { get; set; } = "";

        public bool Fail { get; set; }

        public List<string> Prompts { get; } = [];

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Prompts.Add(string.Join('\n', messages.Select(m => m.Text)));
            return Fail
                ? throw new HttpRequestException("ollama down")
                : Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
