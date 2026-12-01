using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Security.Grants;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Executors;

/// <summary>
/// EXEC2c: prompt caching on the Anthropic executor (cache_control on the fixed prefix, cache tokens in the trace and the cost) and the batch path
/// for deferrable jobs (submit, background poll, result resumes the mission). Recorded fakes only: no request leaves the process.
/// The batch tests run the REAL <see cref="ExecutionService"/> with the production grant-enforcing HTTP decorator, so a status check or a fetch
/// without its own grant would fail here.
/// </summary>
[Collection("SpanListener")]
public sealed class ExecutorCachingAndBatchTests
{
    private const string BatchId = "msgbatch_01ABCdef23456";
    private const string BatchesUrl = "https://api.anthropic.com/v1/messages/batches";

    private static string AnthropicBody(string text, long input, long output, long cacheWrite = 0, long cacheRead = 0) =>
        $"{{\"content\":[{{\"type\":\"text\",\"text\":{JsonSerializer.Serialize(text)}}}],\"usage\":{{\"input_tokens\":{input},\"output_tokens\":{output},\"cache_creation_input_tokens\":{cacheWrite},\"cache_read_input_tokens\":{cacheRead}}}}}";

    private static ExecutorHttpResponse ResultsLine(string runId, string resultJson) => new(200, $"{{\"custom_id\":\"{runId}\",\"result\":{resultJson}}}\n");

    private static TaskPackage Deferrable(string goal = "Prepara il riepilogo settimanale", string? missionId = null) =>
        ExecutorRig.Package(ExecutorCapabilities.Research, goal: goal) with { MemoryContext = "Regola R-12: gli importi sono in euro.", Deferrable = true, ResumeMissionId = missionId };

    private sealed class BatchRig : IDisposable
    {
        public BatchRig(IDeferredResultSink? sink = null)
        {
            Rig = new ExecutorRig();
            Rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
            Rig.AllowSpend();
            Grants = new ActionGrantService(Rig.Audit, Rig.Time);
            Executor = new AnthropicApiExecutor(Rig.Credentials, new GrantEnforcingExecutorHttp(Rig.Http, Grants), Rig.Options);
            Service = new ExecutionService(
                new ExecutorRegistry([Executor], Rig.Store), Rig.Store, Rig.Gateway, Rig.Budget, Rig.Approvals, Rig.Audit, Rig.Policy, Rig.Credentials, Rig.OwnerToken, Grants, agentMessages: Rig.AgentMessages, deferredSink: sink)
            {
                // Test-only switch (OFF in production): the batch machinery is driven directly, the guard itself is tested in ExecutorChainReviewFixTests.
                DeferredEnabled = true,
            };
        }

        public ExecutorRig Rig { get; }

        public ActionGrantService Grants { get; }

        public AnthropicApiExecutor Executor { get; }

        public ExecutionService Service { get; }

        public Task<ExecutionResult> SubmitAsync(TaskPackage package) => Service.RunAsync("anthropic-api", package, ExecutorRig.Owner, "corr-batch", CancellationToken.None);

        /// <summary>Scripts the provider: the batch is in the given state; results come from <paramref name="results"/>.</summary>
        public void Provider(string status, Func<string, ExecutorHttpResponse>? results = null)
        {
            Rig.Http.Responder = request => request.Url.AbsolutePath.EndsWith("/batches", StringComparison.Ordinal)
                ? new ExecutorHttpResponse(200, $"{{\"id\":\"{BatchId}\",\"processing_status\":\"in_progress\"}}")
                : FakeExecutorHttp.AnthropicOk("risposta sincrona");
            Rig.Http.GetResponder = request => request.Url.AbsolutePath.EndsWith("/results", StringComparison.Ordinal)
                ? results!(request.Url.AbsolutePath)
                : new ExecutorHttpResponse(200, $"{{\"id\":\"{BatchId}\",\"processing_status\":\"{status}\"}}");
        }

        public void Dispose() => Rig.Dispose();
    }

    // ---- caching ----

    [Fact]
    public async Task Anthropic_request_marks_the_fixed_prefix_for_caching_and_keeps_the_changing_task_after_it()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        var first = Deferrable("Primo compito") with { Deferrable = false };
        var second = Deferrable("Secondo compito, del tutto diverso") with { Deferrable = false };

        await rig.RunAsync("anthropic-api", first);
        await rig.RunAsync("anthropic-api", second);

        var (a, b) = (rig.Http.Requests[0], rig.Http.Requests[1]);
        using var docA = JsonDocument.Parse(a.Body);
        using var docB = JsonDocument.Parse(b.Body);
        var system = docA.RootElement.GetProperty("system")[0];
        Assert.Equal(AnthropicApiExecutor.SystemPrefix, system.GetProperty("text").GetString());
        Assert.Equal("ephemeral", system.GetProperty("cache_control").GetProperty("type").GetString());
        var content = docA.RootElement.GetProperty("messages")[0].GetProperty("content");
        Assert.Equal(2, content.GetArrayLength());
        Assert.StartsWith("Contesto:\n", content[0].GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal("ephemeral", content[0].GetProperty("cache_control").GetProperty("type").GetString());
        Assert.False(content[1].TryGetProperty("cache_control", out _));
        Assert.Contains("Primo compito", content[1].GetProperty("text").GetString(), StringComparison.Ordinal);
        // The prefix (system + context block) is byte-identical between two different tasks; only what comes after changes.
        Assert.Equal(docA.RootElement.GetProperty("system").GetRawText(), docB.RootElement.GetProperty("system").GetRawText());
        Assert.Equal(content[0].GetRawText(), docB.RootElement.GetProperty("messages")[0].GetProperty("content")[0].GetRawText());
        Assert.NotEqual(content[1].GetRawText(), docB.RootElement.GetProperty("messages")[0].GetProperty("content")[1].GetRawText());
        // Unverified memory keeps the user role: it never moves into system.
        Assert.DoesNotContain("R-12", system.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cache_tokens_are_priced_in_the_cost_and_recorded_on_the_executor_span()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        rig.Http.Responder = _ => new ExecutorHttpResponse(200, AnthropicBody("ok", input: 100, output: 50, cacheWrite: 1000, cacheRead: 9000));
        var spans = new SpanStore(rig.Paths);

        ExecutionResult result;
        string traceId;
        using (new SpanRecorder(spans))
        {
            using var root = AssistantTelemetry.Start(SpanKinds.Mission, newTrace: true);
            traceId = root!.TraceId.ToString();
            result = await rig.RunAsync("anthropic-api");
        }

        // 100 x 2 + 50 x 10 + 1000 x 2.50 + 9000 x 0.10 = 4100 micro-USD (the sonnet price list), not the 0.10 estimate.
        Assert.Equal(0.0041m, result.CostEur);
        var tree = spans.GetTree(traceId)!;
        var executorSpan = Assert.Single(tree.Children, c => c.Span.Kind == SpanKinds.ExecutorCall).Span;
        Assert.Equal("1000", executorSpan.Attributes[SpanAttributes.CacheWriteTokens]);
        Assert.Equal("9000", executorSpan.Attributes[SpanAttributes.CacheReadTokens]);
        Assert.Equal("100", executorSpan.Attributes[SpanAttributes.InputTokens]);
    }

    // ---- batch ----

    [Fact]
    public async Task A_deferrable_job_goes_to_the_batch_api_and_is_submitted_not_run()
    {
        using var rig = new BatchRig();
        rig.Provider("in_progress");

        var result = await rig.SubmitAsync(Deferrable());

        Assert.Equal(ExecutionStatus.Submitted, result.Status);
        Assert.Equal(ExecutionService.DeferredReason, result.ReasonCode);
        Assert.Equal(BatchId, result.ExternalRef);
        var post = Assert.Single(rig.Rig.Http.Requests);
        Assert.Equal(BatchesUrl, post.Url.ToString());
        using var body = JsonDocument.Parse(post.Body);
        var request = Assert.Single(body.RootElement.GetProperty("requests").EnumerateArray());
        Assert.Equal(result.RunId, request.GetProperty("custom_id").GetString());
        // The batch request carries the same cached prefix as a normal call.
        Assert.Equal("ephemeral", request.GetProperty("params").GetProperty("system")[0].GetProperty("cache_control").GetProperty("type").GetString());
        Assert.Equal(0m, result.CostEur);
        Assert.Single(rig.Rig.Store.PendingDeferred());
    }

    [Fact]
    public async Task A_job_not_flagged_deferrable_never_touches_the_batch_api()
    {
        using var rig = new BatchRig();
        rig.Provider("in_progress");

        var result = await rig.SubmitAsync(Deferrable() with { Deferrable = false });

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        Assert.DoesNotContain(rig.Rig.Http.Requests, r => r.Url.AbsolutePath.Contains("batches", StringComparison.Ordinal));
        Assert.Empty(rig.Rig.Store.PendingDeferred());
    }

    [Fact]
    public async Task A_batch_still_in_progress_stays_pending_and_costs_nothing()
    {
        using var rig = new BatchRig();
        rig.Provider("in_progress");
        await rig.SubmitAsync(Deferrable());

        var settled = await rig.Service.CompleteDeferredAsync(CancellationToken.None);

        Assert.Equal(0, settled);
        Assert.Single(rig.Rig.Store.PendingDeferred());
        Assert.Single(rig.Rig.Http.Gets);
        Assert.Equal(0, rig.Grants.LiveCount);
    }

    [Fact]
    public async Task An_ended_batch_completes_the_run_at_the_batch_price_and_resumes_the_mission_once()
    {
        var sink = new RecordingDeferredSink();
        using var rig = new BatchRig(sink);
        rig.Provider("ended", _ => ResultsLine(string.Empty, "{}"));
        var submitted = await rig.SubmitAsync(Deferrable(missionId: "mission-00000000002a"));
        rig.Provider("ended", _ => ResultsLine(submitted.RunId, $"{{\"type\":\"succeeded\",\"message\":{AnthropicBody("Riepilogo pronto", input: 100, output: 50, cacheRead: 0)}}}"));

        var settled = await rig.Service.CompleteDeferredAsync(CancellationToken.None);
        var again = await rig.Service.CompleteDeferredAsync(CancellationToken.None);

        Assert.Equal(1, settled);
        Assert.Equal(0, again);
        var run = rig.Rig.Store.Get(submitted.RunId)!;
        Assert.Equal(ExecutionStatus.Completed, run.Status);
        // (100 x 2 + 50 x 10) = 700 micro-USD, half price in a batch.
        Assert.Equal(0.00035m, run.CostEur);
        Assert.Equal("Riepilogo pronto", rig.Rig.Store.ReadArtifact(run.ArtifactId));
        var delivered = Assert.Single(sink.Delivered);
        Assert.Equal(("mission-00000000002a", submitted.RunId, "ok", "Riepilogo pronto"), delivered);
        Assert.Empty(rig.Rig.Store.PendingDeferred());
        Assert.Equal(0, rig.Grants.LiveCount);
        // The status check and the fetch each needed their own grant (the production decorator would refuse a second use).
        Assert.Equal(2, rig.Rig.Http.Gets.Count(g => g.Url.AbsolutePath.StartsWith("/v1/messages/batches/" + BatchId, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Two_pollers_settling_the_same_ended_batch_book_the_spend_once()
    {
        using var rig = new BatchRig();
        rig.Provider("in_progress");
        var submitted = await rig.SubmitAsync(Deferrable());
        using var barrier = new Barrier(2);
        rig.Provider("ended", _ =>
        {
            // Both pollers hold the ended batch's result before either settles it: the claim, not the timing, must keep the booking single.
            Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(30)));
            return ResultsLine(submitted.RunId, $"{{\"type\":\"succeeded\",\"message\":{AnthropicBody("Riepilogo pronto", input: 100, output: 50)}}}");
        });

        var passes = await Task.WhenAll(
            Task.Run(() => rig.Service.CompleteDeferredAsync(CancellationToken.None)),
            Task.Run(() => rig.Service.CompleteDeferredAsync(CancellationToken.None)));

        Assert.Equal(1, passes.Sum());
        Assert.Single(rig.Rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries, e => e.Description.Contains("anthropic-api", StringComparison.Ordinal));
        Assert.Equal(0.00035m, rig.Rig.Store.Get(submitted.RunId)!.CostEur);
    }

    [Fact]
    public async Task DeferredJob_Completion_RecordsTheResultMessage()
    {
        using var rig = new BatchRig();
        rig.Provider("in_progress");
        var package = Deferrable() with { ProjectId = "gol-0123456789ab", ActivityId = "act-0123456789ab" };
        var submitted = await rig.SubmitAsync(package);
        rig.Provider("ended", _ => ResultsLine(submitted.RunId, $"{{\"type\":\"succeeded\",\"message\":{AnthropicBody("Riepilogo pronto", input: 100, output: 50)}}}"));
        AgentMessage[] ForRun() => [.. rig.Rig.AgentMessages.Query(new AgentMessageFilter(ProjectId: "gol-0123456789ab", ActivityId: "act-0123456789ab", Limit: 200)).Where(m => m.RunId == submitted.RunId)];

        // The submission already left its request and the "Submitted" result line.
        Assert.Equal(2, ForRun().Length);

        await rig.Service.CompleteDeferredAsync(CancellationToken.None);

        var run = rig.Rig.Store.Get(submitted.RunId)!;
        var settled = Assert.Single(ForRun(), m => m.Kind == AgentMessageKinds.Result && m.Summary.StartsWith("Completed", StringComparison.Ordinal));
        Assert.Equal(("anthropic-api", AgentIds.Assistant, "corr-batch"), (settled.Sender, settled.Recipient, settled.CorrelationId));
        Assert.Equal(AgentCertainty.For(run.Status, run.Verdict), settled.Certainty);
        Assert.Equal($"Completed {run.ReasonCode} {run.ArtifactId}", settled.Summary);
        Assert.DoesNotContain("Riepilogo pronto", string.Join('|', ForRun().Select(m => m.Summary)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_resume_mission_the_sink_does_not_know_is_refused_before_any_provider_call()
    {
        var sink = new RecordingDeferredSink { MissionKnown = false };
        using var rig = new BatchRig(sink);
        rig.Provider("in_progress");

        var refused = await rig.SubmitAsync(Deferrable(missionId: "mission-00000000002a"));
        using var bare = new BatchRig();
        var withoutSink = await bare.SubmitAsync(Deferrable(missionId: "mission-00000000002a"));

        Assert.Equal((ExecutionStatus.Refused, "invalid_package"), (refused.Status, refused.ReasonCode));
        Assert.Equal((ExecutionStatus.Refused, "invalid_package"), (withoutSink.Status, withoutSink.ReasonCode));
        Assert.Empty(rig.Rig.Http.Requests);
        Assert.Empty(rig.Rig.Store.PendingDeferred());
    }

    [Fact]
    public void The_validator_accepts_only_a_well_formed_resume_mission_id()
    {
        var package = Deferrable();
        Assert.True(TaskPackageValidator.TryValidate(package, out _));
        Assert.True(TaskPackageValidator.TryValidate(package with { ResumeMissionId = "mission-0123456789ab" }, out _));
        foreach (var bad in new[] { "", "mission-42", "mission-0123456789AB", "mission-0123456789ab\n", "run-0123456789ab", "mission-0123456789abc", "../mission-0123456789ab" })
        {
            Assert.False(TaskPackageValidator.TryValidate(package with { ResumeMissionId = bad }, out _), $"ResumeMissionId '{bad}'");
        }
    }

    [Fact]
    public void A_package_without_the_EXEC2_fields_keeps_its_pre_EXEC2_serialized_shape_and_binding_hash()
    {
        var package = ExecutorRig.Package(ExecutorCapabilities.Research);

        var shape = JsonSerializer.Serialize(package, RyzhukJson.Options);
        var names = JsonDocument.Parse(shape).RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();

        // The property set an approval bound before EXEC2 was hashed over: a new non-null default would change the hash of every pending approval.
        Assert.Equal(["budget", "capability", "goal", "idempotent", "memory_context", "result_schema", "success_criteria"], names);
        var request = new ExecutorApprovalRequest("run-aaaaaaaaaaaa", "anthropic-api", package, 0.1m);
        Assert.Equal(ExecutionService.BindingHash(request), ExecutionService.BindingHash(request with { Package = package with { Deferrable = false, ResumeMissionId = null } }));
        // A deferred package still binds its flag, so the owner approves exactly what runs.
        Assert.NotEqual(ExecutionService.BindingHash(request), ExecutionService.BindingHash(request with { Package = package with { Deferrable = true } }));
        Assert.Contains("\"deferrable\":true", JsonSerializer.Serialize(package with { Deferrable = true }, RyzhukJson.Options), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_booking_that_throws_after_the_claim_is_retried_on_the_next_pass_and_books_exactly_once()
    {
        using var rig = new BatchRig();
        rig.Provider("in_progress");
        var submitted = await rig.SubmitAsync(Deferrable());
        rig.Provider("ended", _ => ResultsLine(submitted.RunId, $"{{\"type\":\"succeeded\",\"message\":{AnthropicBody("Riepilogo pronto", input: 100, output: 50)}}}"));
        var baseline = rig.Rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries.Count;
        var project = rig.Rig.Gateway.Settings.BudgetProject;
        rig.Rig.Gateway.Settings.BudgetProject = "progetto\u0001non valido"; // the ledger refuses it: RecordModelSpend throws after the claim

        Assert.Equal(1, await rig.Service.CompleteDeferredAsync(CancellationToken.None));
        Assert.Equal(baseline, rig.Rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries.Count);

        rig.Rig.Gateway.Settings.BudgetProject = project;
        await rig.Service.CompleteDeferredAsync(CancellationToken.None);
        await rig.Service.CompleteDeferredAsync(CancellationToken.None);

        Assert.Equal(baseline + 1, rig.Rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries.Count);
        Assert.Equal(ExecutionStatus.Completed, rig.Rig.Store.Get(submitted.RunId)!.Status);
    }

    [Fact]
    public async Task The_stop_engaging_during_a_status_call_stops_the_result_fetch_and_every_later_run_of_the_pass()
    {
        var sink = new RecordingDeferredSink();
        using var rig = new BatchRig(sink);
        rig.Provider("in_progress");
        var first = await rig.SubmitAsync(Deferrable(missionId: "mission-00000000002a"));
        var second = await rig.SubmitAsync(Deferrable(goal: "Seconda sintesi", missionId: "mission-00000000002a"));
        var stop = new CapabilityEmergencyStop();
        var poller = new DeferredRunPoller(rig.Service, rig.Rig.Options, NullLogger<DeferredRunPoller>.Instance, stop);
        rig.Provider("ended", _ => new ExecutorHttpResponse(200,
            $"{{\"custom_id\":\"{first.RunId}\",\"result\":{$"{{\"type\":\"succeeded\",\"message\":{AnthropicBody("Riepilogo pronto", input: 100, output: 50)}}}"}}}\n{{\"custom_id\":\"{second.RunId}\",\"result\":{$"{{\"type\":\"succeeded\",\"message\":{AnthropicBody("Riepilogo pronto", input: 100, output: 50)}}}"}}}\n"));
        var status = rig.Rig.Http.GetResponder;
        // The gate: the owner engages the stop while the first status call is at the provider.
        rig.Rig.Http.GetResponder = request =>
        {
            stop.Engage();
            return status(request);
        };

        var settled = await poller.PollOnceAsync(CancellationToken.None);

        Assert.Equal(0, settled);
        var only = Assert.Single(rig.Rig.Http.Gets);
        Assert.False(only.Url.AbsolutePath.EndsWith("/results", StringComparison.Ordinal));
        Assert.Equal(2, rig.Rig.Store.PendingDeferred().Count);
        Assert.Empty(sink.Delivered);

        // The poller is not dead after a stop: once reset, the next pass collects.
        rig.Rig.Http.GetResponder = status;
        stop.Reset();
        Assert.Equal(2, await poller.PollOnceAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_run_held_by_policy_or_exclusion_is_audited_once_per_change_not_once_per_pass()
    {
        using var rig = new BatchRig();
        rig.Provider("in_progress");
        var submitted = await rig.SubmitAsync(Deferrable());
        rig.Rig.Policy.Outcome = PolicyOutcome.Deny;

        await rig.Service.CompleteDeferredAsync(CancellationToken.None);
        await rig.Service.CompleteDeferredAsync(CancellationToken.None);
        rig.Rig.Store.SetExcluded("anthropic-api", true);
        await rig.Service.CompleteDeferredAsync(CancellationToken.None);
        await rig.Service.CompleteDeferredAsync(CancellationToken.None);

        var held = rig.Rig.AuditOf("executor.deferred").Where(r => r.Outcome == "deny").ToList();
        Assert.Equal(["policy_denied", "excluded_by_owner"], held.Select(r => r.Reason));
        Assert.All(held, r => Assert.Contains("run=" + submitted.RunId, r.Detail, StringComparison.Ordinal));
        Assert.Empty(rig.Rig.Http.Gets);
    }

    [Fact]
    public async Task Repeated_failing_passes_write_one_audit_record_per_failure_reason()
    {
        using var rig = new BatchRig();
        rig.Provider("in_progress");
        var submitted = await rig.SubmitAsync(Deferrable());
        rig.Provider("ended", _ => ResultsLine(submitted.RunId, $"{{\"type\":\"succeeded\",\"message\":{AnthropicBody("Riepilogo pronto", input: 100, output: 50)}}}"));
        rig.Rig.Policy.Throw = new InvalidOperationException("policy store down");

        for (var pass = 0; pass < 3; pass++)
        {
            await rig.Service.CompleteDeferredAsync(CancellationToken.None);
        }

        rig.Rig.Policy.Throw = null;
        var project = rig.Rig.Gateway.Settings.BudgetProject;
        rig.Rig.Gateway.Settings.BudgetProject = "progetto\u0001non valido";
        for (var pass = 0; pass < 3; pass++)
        {
            await rig.Service.CompleteDeferredAsync(CancellationToken.None);
        }

        Assert.Single(rig.Rig.AuditOf("executor.deferred"), r => r.Reason == "policy_error");
        var unknown = Assert.Single(rig.Rig.AuditOf("budget.model_spend_unknown"));
        Assert.Contains("attempt=1", unknown.Detail, StringComparison.Ordinal);

        rig.Rig.Gateway.Settings.BudgetProject = project;
        await rig.Service.CompleteDeferredAsync(CancellationToken.None);
        Assert.Empty(rig.Rig.Store.PendingDeferredSpends());
    }

    [Fact]
    public async Task A_leftover_marker_whose_entry_is_already_in_the_ledger_books_nothing_more_and_is_cleared()
    {
        using var rig = new BatchRig();
        rig.Provider("in_progress");
        var submitted = await rig.SubmitAsync(Deferrable());
        var baseline = rig.Rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries.Count;
        // The crash after the ledger insert and before the marker was cleared: both exist.
        Assert.True(rig.Rig.Store.CompleteDeferred(submitted.RunId, ExecutionStatus.Completed, "ok", 0.00035m, artifactId: null,
            new DeferredSpend(submitted.RunId, "anthropic-api", "corr-batch", 0.00035m, 100, 50)));
        rig.Rig.Budget.RecordModelSpend("anthropic-api", 0.00035m, rig.Rig.Gateway.Settings.BudgetProject, rig.Rig.Gateway.Settings.BudgetCategory, "corr-batch",
            entryId: ExecutionService.DeferredSpendEntryId(submitted.RunId));

        await rig.Service.CompleteDeferredAsync(CancellationToken.None);
        await rig.Service.CompleteDeferredAsync(CancellationToken.None);

        Assert.Equal(baseline + 1, rig.Rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries.Count);
        Assert.Empty(rig.Rig.Store.PendingDeferredSpends());
    }

    [Fact]
    public async Task The_stop_engaging_during_the_result_fetch_leaves_the_run_pending_with_no_artifact_and_nothing_delivered()
    {
        var sink = new RecordingDeferredSink();
        using var rig = new BatchRig(sink);
        rig.Provider("in_progress");
        var submitted = await rig.SubmitAsync(Deferrable(missionId: "mission-00000000002a"));
        var stop = new CapabilityEmergencyStop();
        var poller = new DeferredRunPoller(rig.Service, rig.Rig.Options, NullLogger<DeferredRunPoller>.Instance, stop);
        // The gate: the owner engages the stop while the result body is at the provider.
        rig.Provider("ended", _ =>
        {
            stop.Engage();
            return ResultsLine(submitted.RunId, $"{{\"type\":\"succeeded\",\"message\":{AnthropicBody("Riepilogo pronto", input: 100, output: 50)}}}");
        });

        var settled = await poller.PollOnceAsync(CancellationToken.None);

        Assert.Equal(0, settled);
        Assert.Contains(rig.Rig.Http.Gets, g => g.Url.AbsolutePath.EndsWith("/results", StringComparison.Ordinal));
        Assert.Single(rig.Rig.Store.PendingDeferred());
        Assert.Equal(ExecutionStatus.Submitted, rig.Rig.Store.Get(submitted.RunId)!.Status);
        Assert.Empty(sink.Delivered);
        var artifacts = Path.Combine(rig.Rig.Paths.RootDirectory, "executors", "artifacts");
        Assert.True(!Directory.Exists(artifacts) || Directory.GetFiles(artifacts).Length == 0, "an artifact was written for a run that did not settle");
    }

    [Fact]
    public async Task A_policy_denial_stops_collecting_before_any_provider_call_and_the_run_stays_pending()
    {
        using var rig = new BatchRig();
        rig.Provider("in_progress");
        var submitted = await rig.SubmitAsync(Deferrable());
        rig.Provider("ended", _ => ResultsLine(submitted.RunId, $"{{\"type\":\"succeeded\",\"message\":{AnthropicBody("Riepilogo pronto", input: 100, output: 50)}}}"));
        rig.Rig.Policy.Outcome = PolicyOutcome.Deny;

        var settled = await rig.Service.CompleteDeferredAsync(CancellationToken.None);

        Assert.Equal(0, settled);
        Assert.Empty(rig.Rig.Http.Gets);
        Assert.Single(rig.Rig.Store.PendingDeferred());
        Assert.Equal(ExecutionStatus.Submitted, rig.Rig.Store.Get(submitted.RunId)!.Status);
    }

    [Fact]
    public async Task The_poller_skips_the_whole_pass_while_the_emergency_stop_is_active()
    {
        using var rig = new BatchRig();
        rig.Provider("in_progress");
        var submitted = await rig.SubmitAsync(Deferrable());
        rig.Provider("ended", _ => ResultsLine(submitted.RunId, $"{{\"type\":\"succeeded\",\"message\":{AnthropicBody("Riepilogo pronto", input: 100, output: 50)}}}"));
        var stop = new CapabilityEmergencyStop();
        var poller = new DeferredRunPoller(rig.Service, rig.Rig.Options, NullLogger<DeferredRunPoller>.Instance, stop);
        stop.Engage();

        var whileStopped = await poller.PollOnceAsync(CancellationToken.None);

        Assert.Equal(0, whileStopped);
        Assert.Empty(rig.Rig.Http.Gets);
        Assert.Single(rig.Rig.Store.PendingDeferred());

        stop.Reset();
        Assert.Equal(1, await poller.PollOnceAsync(CancellationToken.None));
        Assert.Empty(rig.Rig.Store.PendingDeferred());
    }

    [Fact]
    public async Task A_lost_completion_claim_books_no_spend_so_a_later_pass_cannot_double_book()
    {
        using var rig = new BatchRig();
        rig.Provider("in_progress");
        var submitted = await rig.SubmitAsync(Deferrable());
        rig.Provider("ended", _ => ResultsLine(submitted.RunId, $"{{\"type\":\"succeeded\",\"message\":{AnthropicBody("Riepilogo pronto", input: 100, output: 50)}}}"));
        var baseline = rig.Rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries.Count;
        // Another poller settles the run while this pass is fetching the result: this pass loses the claim.
        var inner = rig.Rig.Http.GetResponder;
        rig.Rig.Http.GetResponder = request =>
        {
            var response = inner(request);
            if (request.Url.AbsolutePath.EndsWith("/results", StringComparison.Ordinal))
            {
                Assert.True(rig.Rig.Store.CompleteDeferred(submitted.RunId, ExecutionStatus.Completed, "ok", 0.00035m, artifactId: null));
            }

            return response;
        };

        var settled = await rig.Service.CompleteDeferredAsync(CancellationToken.None);
        var again = await rig.Service.CompleteDeferredAsync(CancellationToken.None);

        Assert.Equal(0, settled);
        Assert.Equal(0, again);
        Assert.Equal(baseline, rig.Rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries.Count);
    }

    [Theory]
    [InlineData("expired", "batch_expired")]
    [InlineData("errored", "batch_errored")]
    [InlineData("canceled", "batch_canceled")]
    public async Task A_batch_that_did_not_succeed_fails_the_run_with_a_closed_code_and_tells_the_mission(string type, string expectedReason)
    {
        var sink = new RecordingDeferredSink();
        using var rig = new BatchRig(sink);
        rig.Provider("in_progress");
        var submitted = await rig.SubmitAsync(Deferrable(missionId: "mission-000000000007"));
        rig.Provider("ended", _ => ResultsLine(submitted.RunId, $"{{\"type\":\"{type}\",\"error\":{{\"message\":\"PROVIDER-TEXT-SENTINEL\"}}}}"));

        await rig.Service.CompleteDeferredAsync(CancellationToken.None);

        var run = rig.Rig.Store.Get(submitted.RunId)!;
        Assert.Equal(ExecutionStatus.Failed, run.Status);
        Assert.Equal(expectedReason, run.ReasonCode);
        Assert.Equal(("mission-000000000007", submitted.RunId, expectedReason, (string?)null), Assert.Single(sink.Delivered));
        Assert.DoesNotContain("PROVIDER-TEXT-SENTINEL", rig.Rig.EverythingStored(), StringComparison.Ordinal);
        // A failed batch counts against the executor in the stats like any failed run.
        Assert.Contains(rig.Rig.Store.Stats(), s => s.ExecutorId == "anthropic-api" && s.Attempts == 1 && s.VerifiedSuccesses == 0);
    }

    [Fact]
    public async Task An_owner_exclusion_stops_collecting_and_nothing_is_fetched()
    {
        using var rig = new BatchRig();
        rig.Provider("ended", _ => ResultsLine("x", "{}"));
        await rig.SubmitAsync(Deferrable());
        rig.Rig.Store.SetExcluded("anthropic-api", true);

        var settled = await rig.Service.CompleteDeferredAsync(CancellationToken.None);

        Assert.Equal(0, settled);
        Assert.Empty(rig.Rig.Http.Gets);
        Assert.Single(rig.Rig.Store.PendingDeferred());
    }

    [Fact]
    public async Task A_provider_that_returns_an_odd_batch_id_is_not_followed()
    {
        using var rig = new BatchRig();
        rig.Rig.Http.Responder = _ => new ExecutorHttpResponse(200, "{\"id\":\"../../v1/organizations\",\"processing_status\":\"in_progress\"}");

        var result = await rig.SubmitAsync(Deferrable());

        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Equal("bad_response", result.ReasonCode);
        Assert.Empty(rig.Rig.Store.PendingDeferred());
        Assert.Contains(rig.Rig.AuditOf("budget.model_spend_unknown"), r => r.Detail.Contains("anthropic-api", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_poller_job_drives_the_same_completion_and_survives_a_failing_pass()
    {
        var sink = new RecordingDeferredSink();
        using var rig = new BatchRig(sink);
        rig.Provider("in_progress");
        var submitted = await rig.SubmitAsync(Deferrable(missionId: "mission-000000000009"));
        rig.Provider("ended", _ => ResultsLine(submitted.RunId, $"{{\"type\":\"succeeded\",\"message\":{AnthropicBody("fatto", 10, 5)}}}"));
        var poller = new DeferredRunPoller(rig.Service, rig.Rig.Options, Microsoft.Extensions.Logging.Abstractions.NullLogger<DeferredRunPoller>.Instance);

        Assert.Equal(1, await poller.PollOnceAsync(CancellationToken.None));

        Assert.Single(sink.Delivered);
    }

    // ---- transport ----

    [Fact]
    public async Task A_get_needs_a_grant_exactly_like_a_post()
    {
        using var rig = new ExecutorRig();
        var grants = new ActionGrantService(rig.Audit, rig.Time);
        var http = new GrantEnforcingExecutorHttp(rig.Http, grants);
        var request = new ExecutorHttpRequest(new Uri(BatchesUrl + "/" + BatchId), new Dictionary<string, string>(), "");

        await Assert.ThrowsAsync<GrantRequiredException>(() => http.GetAsync(request, CancellationToken.None));
        Assert.Empty(rig.Http.Gets);

        var id = grants.Issue(new GrantScope("executor.run", "api.anthropic.com", 0m, null, "run-1"));
        using (GrantScopeContext.Enter(id))
        {
            await http.GetAsync(request, CancellationToken.None);
            await Assert.ThrowsAsync<GrantRequiredException>(() => http.GetAsync(request, CancellationToken.None));
        }

        Assert.Single(rig.Http.Gets);
    }

    [Theory]
    [InlineData("https://api.anthropic.com/v1/messages")]
    [InlineData("https://api.anthropic.com/v1/organizations/members")]
    [InlineData("https://api.anthropic.com/v1/messages/batches/msgbatch_x?after_id=1")]
    [InlineData("https://evil.example/v1/messages/batches/msgbatch_x")]
    [InlineData("http://api.anthropic.com/v1/messages/batches/msgbatch_x")]
    public async Task The_production_get_reaches_only_batch_paths_on_the_provider_hosts(string url)
    {
        var handler = new CountingHandler();
        using var http = new HttpExecutorHttp(handler, maxResponseBytes: 1024, timeout: TimeSpan.FromSeconds(5));

        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => http.GetAsync(new ExecutorHttpRequest(new Uri(url), new Dictionary<string, string>(), ""), CancellationToken.None));

        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task The_production_get_sends_a_get_to_a_batch_path()
    {
        var handler = new CountingHandler();
        using var http = new HttpExecutorHttp(handler, maxResponseBytes: 1024, timeout: TimeSpan.FromSeconds(5));

        var response = await http.GetAsync(new ExecutorHttpRequest(new Uri(BatchesUrl + "/" + BatchId), new Dictionary<string, string> { ["x-api-key"] = "k" }, ""), CancellationToken.None);

        Assert.Equal(200, response.StatusCode);
        Assert.Equal(HttpMethod.Get, handler.Last!.Method);
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public HttpRequestMessage? Last { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Last = request;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{}") });
        }
    }
}
