using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Executors;

public sealed class ExecutionServiceTests
{
    private const string GoalSentinel = "GOAL-SENTINEL-c0ffee";

    private static ExecutorRig ReadyApiRig(Action<ExecutorOptions>? configure = null, bool strongEnabled = true)
    {
        var rig = new ExecutorRig(configure, strongEnabled);
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        return rig;
    }

    [Fact]
    public async Task Forbidden_spend_mode_refuses_without_any_http_call_and_audits_the_denial()
    {
        using var rig = ReadyApiRig();
        rig.SetBudget("forbidden");

        var result = await rig.RunAsync("anthropic-api");

        Assert.Equal(ExecutionStatus.Refused, result.Status);
        Assert.Equal("budget_denied", result.ReasonCode);
        Assert.Empty(rig.Http.Requests);
        var audit = Assert.Single(rig.AuditOf("executor.run"));
        Assert.Equal("deny", audit.Outcome);
        Assert.Contains("anthropic-api", audit.Detail, StringComparison.Ordinal);
        Assert.Empty(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);
    }

    [Fact]
    public async Task Estimate_above_the_package_budget_is_refused_without_a_call_even_when_spend_is_allowed()
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();

        var result = await rig.RunAsync("anthropic-api", ExecutorRig.Package(maxEur: 0.01m));

        Assert.Equal(ExecutionStatus.Refused, result.Status);
        Assert.Equal("over_package_budget", result.ReasonCode);
        Assert.Empty(rig.Http.Requests);
        Assert.Contains(rig.AuditOf("executor.run"), r => r.Outcome == "deny");
    }

    [Fact]
    public async Task Daily_limit_below_the_estimate_asks_the_owner_instead_of_calling()
    {
        using var rig = ReadyApiRig();
        rig.SetBudget("within_limit", perOperation: 1m, perDay: 0.05m);

        var result = await rig.RunAsync("anthropic-api");

        Assert.Equal(ExecutionStatus.ApprovalRequired, result.Status);
        Assert.Empty(rig.Http.Requests);
    }

    [Theory]
    [InlineData(PolicyOutcome.Deny)]
    [InlineData(PolicyOutcome.SandboxOnly)]
    public async Task A_policy_that_denies_or_sandboxes_stops_the_run_before_any_spend_check_or_call(PolicyOutcome outcome)
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();
        rig.Policy.Outcome = outcome;

        var result = await rig.RunAsync("anthropic-api");

        Assert.Equal(ExecutionStatus.Refused, result.Status);
        Assert.Equal("policy_denied", result.ReasonCode);
        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.AuditOf("budget.spend_check"));
        Assert.Contains(rig.AuditOf("executor.run"), r => r.Outcome == "deny");
    }

    [Fact]
    public async Task A_policy_gate_that_throws_fails_closed()
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();
        rig.Policy.Throw = new InvalidOperationException("boom");

        var result = await rig.RunAsync("anthropic-api");

        Assert.Equal(ExecutionStatus.Refused, result.Status);
        Assert.Equal("policy_error", result.ReasonCode);
        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task A_policy_that_requires_approval_queues_one_approval_even_when_the_budget_allows()
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();
        rig.Policy.Outcome = PolicyOutcome.RequireApproval;

        var result = await rig.RunAsync("anthropic-api");

        Assert.Equal(ExecutionStatus.ApprovalRequired, result.Status);
        Assert.NotNull(result.ApprovalId);
        Assert.Empty(rig.Http.Requests);
        Assert.Single(rig.Approvals.ListPending());
    }

    [Fact]
    public async Task Spend_above_the_threshold_requires_approval_then_runs_once_and_books_the_cost_once()
    {
        using var rig = ReadyApiRig();
        // The owner's default: within-limit with every limit at 0, so any spend asks.
        var result = await rig.RunAsync("anthropic-api", ExecutorRig.Package(goal: GoalSentinel));

        Assert.Equal(ExecutionStatus.ApprovalRequired, result.Status);
        Assert.Empty(rig.Http.Requests);
        var pending = Assert.Single(rig.Approvals.ListPending());
        Assert.Equal(result.ApprovalId, pending.Id);
        Assert.Equal(ApprovalKind.Cost, pending.Kind);
        Assert.Empty(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);

        var approved = await rig.Approvals.ApproveAsync(pending.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);
        var request = Assert.Single(rig.Http.Requests);
        Assert.Contains(GoalSentinel, request.Body, StringComparison.Ordinal);
        Assert.Single(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);

        var again = await rig.Approvals.ApproveAsync(pending.Id, null, null, CancellationToken.None);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, again.Outcome);
        Assert.Single(rig.Http.Requests);
        Assert.Single(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);
    }

    [Fact]
    public async Task Denying_the_approval_runs_nothing()
    {
        using var rig = ReadyApiRig();
        var result = await rig.RunAsync("anthropic-api");

        rig.Approvals.Deny(result.ApprovalId!);

        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);
    }

    [Fact]
    public async Task Policy_that_denies_by_the_time_the_owner_approves_blocks_the_run()
    {
        using var rig = ReadyApiRig();
        var result = await rig.RunAsync("anthropic-api");
        rig.Policy.Outcome = PolicyOutcome.Deny;

        await rig.Approvals.ApproveAsync(result.ApprovalId!, null, null, CancellationToken.None);

        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);
        Assert.Contains(rig.AuditOf("executor.run"), r => r.Outcome == "deny" && r.Detail.Contains("approval=" + result.ApprovalId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Forbidden_mode_set_after_the_request_blocks_the_approved_run()
    {
        using var rig = ReadyApiRig();
        var result = await rig.RunAsync("anthropic-api");
        rig.SetBudget("forbidden");

        await rig.Approvals.ApproveAsync(result.ApprovalId!, null, null, CancellationToken.None);

        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task An_approved_run_the_gates_then_refuse_is_stored_so_the_poll_settles_and_nothing_runs_twice()
    {
        using var rig = ReadyApiRig();
        var result = await rig.RunAsync("anthropic-api");
        Assert.Equal(ApprovalPollState.Pending, rig.Service.PollApproval(result.ApprovalId!).State);
        rig.Policy.Outcome = PolicyOutcome.Deny;

        await rig.Approvals.ApproveAsync(result.ApprovalId!, null, null, CancellationToken.None);

        var poll = rig.Service.PollApproval(result.ApprovalId!);
        Assert.Equal(ApprovalPollState.Settled, poll.State);
        Assert.Equal(ExecutionStatus.Refused, poll.Result!.Status);
        Assert.Equal("policy_denied", poll.Result.ReasonCode);
        Assert.Equal(result.RunId, poll.Result.RunId);
        var again = await rig.Approvals.ApproveAsync(result.ApprovalId!, null, null, CancellationToken.None);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, again.Outcome);
        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);
    }

    [Fact]
    public async Task An_approved_run_the_budget_then_denies_settles_the_poll_as_refused()
    {
        using var rig = ReadyApiRig();
        var result = await rig.RunAsync("anthropic-api");
        rig.SetBudget("forbidden");

        await rig.Approvals.ApproveAsync(result.ApprovalId!, null, null, CancellationToken.None);

        var poll = rig.Service.PollApproval(result.ApprovalId!);
        Assert.Equal(ApprovalPollState.Settled, poll.State);
        Assert.Equal(ExecutionStatus.Refused, poll.Result!.Status);
        Assert.Empty(rig.Http.Requests);
        // The experiment step maps it to a refusal, so the step settles as failed instead of waiting for ever.
        var outcome = await new ExecutionServiceStepExecutor(rig.Service).PollApprovalAsync(result.ApprovalId!, CancellationToken.None);
        Assert.Equal(StepOutcomeKind.Refused, outcome!.Kind);
    }

    [Fact]
    public async Task Asking_again_for_the_same_content_returns_the_waiting_run_id_not_a_fresh_one()
    {
        using var rig = ReadyApiRig();
        var first = await rig.RunAsync("anthropic-api");
        var second = await rig.RunAsync("anthropic-api");

        Assert.Equal(first.ApprovalId, second.ApprovalId);
        Assert.Equal(first.RunId, second.RunId);
    }

    [Fact]
    public async Task Allowed_spend_runs_immediately_and_books_the_cost_once()
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();

        var result = await rig.RunAsync("anthropic-api");

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        Assert.Single(rig.Http.Requests);
        var entry = Assert.Single(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);
        Assert.Equal((long)Math.Ceiling(result.CostEur * 100m), entry.AmountCents);
        Assert.Equal("modelli", entry.Project);
        Assert.Single(rig.AuditOf("budget.model_spend"));
    }

    /// <summary>Default options and default budget with a FAKE allowing policy gate; the real gate is asserted through the host in ExecutorsEndpointsTests.</summary>
    [Fact]
    public async Task Default_options_and_default_budget_with_an_allowing_fake_policy_still_ask_before_the_first_paid_call()
    {
        var defaults = new ExecutorOptions();
        Assert.Equal("claude-sonnet-5-5", defaults.AnthropicModel);
        Assert.Equal(4096, defaults.MaxOutputTokens);
        Assert.Equal(0.10m, defaults.EstimatedApiRunEur);
        Assert.True(TaskBudget.Default.MaxEur >= defaults.EstimatedApiRunEur, "the default package budget must fit one default api run");
        defaults.Validate();

        // Fresh data directory, nothing configured: exactly what the owner has on the first day.
        using var rig = ReadyApiRig(strongEnabled: false);
        rig.Credentials.Set("openai.token", ExecutorRig.OpenAiKey);
        var package = new TaskPackage(ExecutorCapabilities.Writing, "scrivi una nota", "", "breve", TaskBudget.Default, "testo");

        var first = await rig.Service.RunBestAsync(package, ExecutorRig.Owner, "corr-prod", CancellationToken.None);

        Assert.Equal(ExecutionStatus.ApprovalRequired, first.Status);
        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.StrongClient.Calls);
        await rig.Approvals.ApproveAsync(first.ApprovalId!, null, null, CancellationToken.None);
        Assert.Single(rig.Http.Requests);
    }

    [Fact]
    public async Task Concurrent_runs_are_serialized_so_the_second_sees_the_first_booking()
    {
        using var rig = ReadyApiRig();
        // The limit fits one run (0.10) but not two; the response carries no usage so each run costs the estimate.
        rig.SetBudget("within_limit", perOperation: 1m, perDay: 0.15m);

        var results = await Task.WhenAll(rig.RunAsync("anthropic-api"), rig.RunAsync("anthropic-api"));

        Assert.Single(results, r => r.Status == ExecutionStatus.Completed);
        Assert.Single(results, r => r.Status == ExecutionStatus.ApprovalRequired);
        Assert.Single(rig.Http.Requests);
    }

    [Fact]
    public async Task Chat_strong_calls_and_executor_runs_share_one_spend_gate()
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();
        var release = new TaskCompletionSource();
        rig.Http.Gate = release.Task;

        var run = rig.RunAsync("anthropic-api");
        while (rig.Http.Requests.Count == 0)
        {
            await Task.Delay(5);
        }

        var other = rig.Gateway.EnterAsync(CancellationToken.None);
        await Task.Delay(50);
        Assert.False(other.IsCompleted, "the gateway gate must be held while an executor run is in flight");

        release.SetResult();
        await run;
        (await other).Dispose();
    }

    [Fact]
    public async Task Result_is_persisted_with_the_output_stored_as_an_artifact_not_in_the_audit()
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();
        const string Output = "Riga uno\r\nRiga due — àèìòù 日本語 😀\r\n";
        rig.Http.Responder = _ => FakeExecutorHttp.AnthropicOk(Output);

        var result = await rig.RunAsync("anthropic-api", ExecutorRig.Package(goal: GoalSentinel));

        Assert.NotNull(result.ArtifactId);
        Assert.Equal(Output, rig.Service.ReadArtifact(result.ArtifactId));
        var stored = rig.Service.GetResult(result.RunId);
        Assert.Equal(result with { }, stored);
        Assert.Equal(ExecutionVerdict.Unverified, stored!.Verdict);

        var everything = rig.EverythingStored();
        Assert.DoesNotContain("Riga uno", everything, StringComparison.Ordinal);
        Assert.DoesNotContain(GoalSentinel, everything, StringComparison.Ordinal);
        var audit = Assert.Single(rig.AuditOf("executor.run"));
        Assert.Equal("ok", audit.Outcome);
        Assert.Contains("executor=anthropic-api", audit.Detail, StringComparison.Ordinal);
        Assert.Contains("run=" + result.RunId, audit.Detail, StringComparison.Ordinal);
        Assert.Contains("artifact=" + result.ArtifactId, audit.Detail, StringComparison.Ordinal);
        Assert.Contains("cost=", audit.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../secret")]
    [InlineData("..\\..\\assistant.db")]
    [InlineData("art-../../x")]
    [InlineData("art-0123456789ab/../../x")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("art-0123456789ab\0")]
    [InlineData("")]
    [InlineData("art-ZZZZZZZZZZZZ")]
    public void Artifact_ids_that_are_not_ours_read_nothing(string id)
    {
        using var rig = new ExecutorRig();
        File.WriteAllText(Path.Combine(rig.Paths.RootDirectory, "secret.txt"), "TOP-SECRET");

        Assert.Null(rig.Service.ReadArtifact(id));
    }

    [Fact]
    public async Task Verdict_is_recorded_by_the_brain_and_audited()
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();
        var result = await rig.RunAsync("anthropic-api");

        Assert.True(rig.Service.RecordVerdict(result.RunId, ExecutionVerdict.Accepted, ExecutorRig.Owner));
        Assert.Equal(ExecutionVerdict.Accepted, rig.Service.GetResult(result.RunId)!.Verdict);
        Assert.Contains(rig.AuditOf("executor.verdict"), r => r.Detail.Contains("run=" + result.RunId, StringComparison.Ordinal));
        Assert.False(rig.Service.RecordVerdict("run-does-not-exist", ExecutionVerdict.Rejected, ExecutorRig.Owner));
        Assert.False(rig.Service.RecordVerdict(result.RunId, (ExecutionVerdict)99, ExecutorRig.Owner));
    }

    [Fact]
    public async Task Unknown_executor_and_wrong_capability_are_refused_and_never_echo_the_untrusted_id()
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();

        var unknown = await rig.RunAsync("rm -rf / \"; DROP TABLE");
        var wrong = await rig.RunAsync("claude-code", ExecutorRig.Package(ExecutorCapabilities.Writing));

        Assert.Equal("unknown_executor", unknown.ReasonCode);
        Assert.Equal("capability_mismatch", wrong.ReasonCode);
        Assert.DoesNotContain("DROP TABLE", rig.EverythingStored(), StringComparison.Ordinal);
        Assert.Empty(rig.Submitter.Submitted);
    }

    [Fact]
    public async Task Invalid_packages_are_refused_before_anything_else()
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();

        var result = await rig.RunAsync("anthropic-api", ExecutorRig.Package(goal: "ok\0nope"));

        Assert.Equal("invalid_package", result.ReasonCode);
        Assert.Empty(rig.Http.Requests);
        Assert.Equal(0, rig.Policy.Calls);
    }

    [Fact]
    public async Task Ryzhuk_os_executor_goes_through_the_gateway_and_books_the_cost_exactly_once()
    {
        using var rig = new ExecutorRig();
        rig.AllowSpend();
        rig.StrongClient.Reply = "risposta del modello forte";
        rig.StrongClient.CostEur = 0.07m;

        var result = await rig.RunAsync("ryzhuk-os");

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        Assert.Equal(0.07m, result.CostEur);
        Assert.Single(rig.StrongClient.Calls);
        Assert.Equal("risposta del modello forte", rig.Service.ReadArtifact(result.ArtifactId!));
        var entry = Assert.Single(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);
        Assert.Equal(7, entry.AmountCents);
    }

    [Fact]
    public async Task Ryzhuk_os_executor_is_unavailable_when_the_strong_model_is_not_configured()
    {
        using var rig = new ExecutorRig(strongEnabled: false);
        rig.AllowSpend();

        var availability = await rig.RyzhukOs.GetAvailabilityAsync(CancellationToken.None);
        var result = await rig.RunAsync("ryzhuk-os");

        Assert.False(availability.IsAvailable);
        Assert.Equal("unavailable", result.ReasonCode);
        Assert.Empty(rig.StrongClient.Calls);
    }

    [Fact]
    public async Task Ryzhuk_os_failure_after_the_request_is_a_failed_run_and_never_a_free_one()
    {
        using var rig = new ExecutorRig();
        rig.AllowSpend();
        rig.StrongClient.Fail = new HttpRequestException("down");

        var result = await rig.RunAsync("ryzhuk-os");

        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.NotEmpty(rig.AuditOf("budget.model_spend_unknown"));
        Assert.Empty(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);
    }

    [Fact]
    public async Task Claude_code_submits_through_the_coding_task_service_and_never_runs_the_agent_itself()
    {
        using var rig = new ExecutorRig();

        var result = await rig.RunAsync("claude-code", ExecutorRig.Package(ExecutorCapabilities.Code, goal: GoalSentinel));

        Assert.Equal(ExecutionStatus.Submitted, result.Status);
        Assert.Equal("task-0001", result.ExternalRef);
        Assert.Equal("appr-test", result.ApprovalId);
        Assert.Equal(0m, result.CostEur);
        var (prompt, requestedBy) = Assert.Single(rig.Submitter.Submitted);
        Assert.Contains(GoalSentinel, prompt, StringComparison.Ordinal);
        Assert.StartsWith("owner", requestedBy, StringComparison.Ordinal);
        Assert.Equal(0, rig.ClaudeAdapter.RunCalls);
        Assert.Empty(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);
        Assert.DoesNotContain(GoalSentinel, rig.EverythingStored(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Claude_code_does_not_add_a_second_approval_when_the_policy_asks_because_the_coding_task_has_its_own()
    {
        using var rig = new ExecutorRig();
        rig.Policy.Outcome = PolicyOutcome.RequireApproval;

        var result = await rig.RunAsync("claude-code", ExecutorRig.Package(ExecutorCapabilities.Code));

        Assert.Equal(ExecutionStatus.Submitted, result.Status);
        Assert.Empty(rig.Approvals.ListPending());
    }

    [Fact]
    public async Task Claude_code_is_stopped_by_a_policy_deny_and_submits_nothing()
    {
        using var rig = new ExecutorRig();
        rig.Policy.Outcome = PolicyOutcome.Deny;

        var result = await rig.RunAsync("claude-code", ExecutorRig.Package(ExecutorCapabilities.Code));

        Assert.Equal(ExecutionStatus.Refused, result.Status);
        Assert.Empty(rig.Submitter.Submitted);
    }

    [Fact]
    public async Task A_refused_coding_task_submission_is_a_failed_run_with_its_error_code()
    {
        using var rig = new ExecutorRig();
        rig.Submitter.Result = new CodingTaskSubmission(null, null, "emergency_stop");

        var result = await rig.RunAsync("claude-code", ExecutorRig.Package(ExecutorCapabilities.Code));

        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Equal("emergency_stop", result.ReasonCode);
    }

    [Fact]
    public async Task Claude_code_that_is_not_installed_is_unavailable_and_submits_nothing()
    {
        using var rig = new ExecutorRig();
        rig.ClaudeAdapter.Availability = Ryzhuk.Assistant.Core.CodingAgents.CodingAgentAvailability.Missing;

        var result = await rig.RunAsync("claude-code", ExecutorRig.Package(ExecutorCapabilities.Code));

        Assert.Equal("unavailable", result.ReasonCode);
        Assert.Empty(rig.Submitter.Submitted);
    }

    [Fact]
    public async Task A_prompt_longer_than_the_coding_task_limit_never_reaches_the_submitter_even_with_a_maximal_package()
    {
        using var rig = new ExecutorRig();
        var big = new string('x', TaskPackageValidator.MaxGoalChars);
        var package = ExecutorRig.Package(ExecutorCapabilities.Code) with
        {
            Goal = big,
            MemoryContext = new string('y', TaskPackageValidator.MaxMemoryChars),
            SuccessCriteria = new string('z', TaskPackageValidator.MaxCriteriaChars),
            ResultSchema = new string('w', TaskPackageValidator.MaxSchemaChars),
        };

        var result = await rig.RunAsync("claude-code", package);

        Assert.Equal(ExecutionStatus.Submitted, result.Status);
        Assert.True(Assert.Single(rig.Submitter.Submitted).Prompt.Length <= 20_000);
    }

    [Fact]
    public async Task Run_best_picks_the_cheapest_available_executor_and_stops_after_one_run()
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();
        rig.StrongClient.CostEur = 0.04m;

        var result = await rig.Service.RunBestAsync(ExecutorRig.Package(), ExecutorRig.Owner, "corr-best", CancellationToken.None);

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        Assert.Equal("ryzhuk-os", result.ExecutorId);
        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task Run_best_without_any_capable_available_executor_asks_the_owner_and_audits()
    {
        using var rig = new ExecutorRig(strongEnabled: false);
        rig.AllowSpend();

        var result = await rig.Service.RunBestAsync(ExecutorRig.Package(), ExecutorRig.Owner, "corr-best", CancellationToken.None);

        // EXEC2a: nobody can take it -> an owner request, never a local attempt.
        Assert.Equal(ExecutionStatus.ApprovalRequired, result.Status);
        Assert.Equal("owner_request", result.ReasonCode);
        Assert.Contains(rig.AuditOf("executor.owner_request"), r => r.Outcome == "require_approval");
    }

    [Fact]
    public async Task Run_best_falls_through_a_refusal_to_the_next_candidate()
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();
        // ryzhuk-os is cheapest but its package budget is fine; make it refuse through the policy for that executor only.
        rig.Policy.DenyExecutorIds.Add("ryzhuk-os");

        var result = await rig.Service.RunBestAsync(ExecutorRig.Package(), ExecutorRig.Owner, "corr-best", CancellationToken.None);

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        Assert.Equal("anthropic-api", result.ExecutorId);
    }

    [Fact]
    public async Task Cost_to_date_counts_only_money_that_was_booked_per_executor()
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();
        rig.StrongClient.CostEur = 0.04m;
        rig.Http.Responder = _ => FakeExecutorHttp.AnthropicOk("x");

        await rig.RunAsync("ryzhuk-os");
        await rig.RunAsync("ryzhuk-os");
        await rig.RunAsync("anthropic-api");
        rig.Http.Responder = _ => new ExecutorHttpResponse(401, "");
        await rig.RunAsync("anthropic-api");
        rig.SetBudget("forbidden");
        await rig.RunAsync("anthropic-api");

        var list = await rig.Registry.ListAsync(CancellationToken.None);
        var os = list.Single(s => s.Id == "ryzhuk-os");
        var api = list.Single(s => s.Id == "anthropic-api");
        Assert.Equal(0.08m, os.CostToDateEur);
        Assert.Equal(2, os.RunCount);
        Assert.Equal(rig.Options.EstimatedApiRunEur, api.CostToDateEur);
        Assert.Equal(2, api.RunCount);
        Assert.Equal(0m, list.Single(s => s.Id == "openai-api").CostToDateEur);
    }

    // ---- EXEC1a fix round: approval binding (S1), one secret scan (S2), capabilities (S3), time limit (R3) ----

    [Fact]
    public async Task The_approval_is_bound_to_a_hash_of_the_package_and_tells_the_owner_origin_size_hash_and_a_masked_preview()
    {
        using var rig = ReadyApiRig();
        const string Goal = "Riassumi questo: token abcdefghijklmnopqrstuvwxyz0123456789 e poi un testo molto lungo che supera comunque la lunghezza dell'anteprima concessa";

        var result = await rig.RunAsync("anthropic-api", ExecutorRig.Package(goal: Goal));

        var pending = Assert.Single(rig.Approvals.ListPending());
        Assert.Equal("executor:" + result.RunId, pending.ResourceRef);
        Assert.Matches("^[0-9A-F]{64}$", pending.ResourceHash);
        Assert.Contains(ExecutorRig.Owner.Type.ToString(), pending.Reason, StringComparison.Ordinal);
        Assert.Contains($"obiettivo di {Goal.Length} caratteri", pending.Reason, StringComparison.Ordinal);
        Assert.Contains(pending.ResourceHash[..12], pending.Reason, StringComparison.Ordinal);
        Assert.Contains("Riassumi questo", pending.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("abcdefghijklmnopqrstuvwxyz0123456789", pending.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_payload_changed_after_the_request_is_refused_at_execution_even_when_no_hash_is_echoed()
    {
        using var rig = ReadyApiRig();
        var result = await rig.RunAsync("anthropic-api", ExecutorRig.Package(goal: "Riassumi le novita"));
        var store = new ApprovalStore(rig.Paths);
        var record = store.Get(result.ApprovalId!)!;
        store.Update(record with { PayloadJson = record.PayloadJson.Replace("Riassumi", "Cancella", StringComparison.Ordinal) });

        // Without an echo the generic check agrees with the stored hash; only the execution-time binding can catch the swap.
        await rig.Approvals.ApproveAsync(result.ApprovalId!, null, null, CancellationToken.None);

        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);
        Assert.Contains(rig.AuditOf("executor.run"), r => r.Outcome == "deny" && r.Reason == "approval_mismatch");
    }

    [Fact]
    public async Task An_executor_run_approval_without_a_hash_is_never_executed()
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();
        var request = new { RunId = "run-forged", ExecutorId = "anthropic-api", Package = ExecutorRig.Package(), EstimateEur = 0.10m };
        var approval = rig.Approvals.Enqueue(
            ApprovalKind.Cost,
            "executor:run-forged",
            resourceHash: "",
            "owner",
            "forged",
            ExecutionService.ApprovalActionKind,
            System.Text.Json.JsonSerializer.Serialize(request, RyzhukJson.Options),
            snapshotRequired: false);

        await rig.Approvals.ApproveAsync(approval.Id, null, null, CancellationToken.None);

        Assert.Empty(rig.Http.Requests);
        Assert.Contains(rig.AuditOf("executor.run"), r => r.Reason == "approval_mismatch");
    }

    [Fact]
    public async Task A_stored_key_in_the_package_ends_a_run_best_in_one_refusal_and_no_executor_is_called()
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();
        rig.Credentials.Set("openai.token", ExecutorRig.OpenAiKey);
        var package = ExecutorRig.Package(goal: "usa questa chiave " + ExecutorRig.Key);

        var result = await rig.Service.RunBestAsync(package, ExecutorRig.Owner, "corr-secret", CancellationToken.None);

        Assert.Equal(ExecutionStatus.Refused, result.Status);
        Assert.Equal("secret_in_package", result.ReasonCode);
        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.StrongClient.Calls);
        Assert.Empty(rig.Submitter.Submitted);
        Assert.Empty(rig.Approvals.ListPending());
        var audit = Assert.Single(rig.AuditOf("executor.run"));
        Assert.Equal("deny", audit.Outcome);
        Assert.DoesNotContain(ExecutorRig.Key, rig.EverythingStored(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ryzhuk-os", ExecutorCapabilities.Research)]
    [InlineData("claude-code", ExecutorCapabilities.Code)]
    [InlineData("openai-api", ExecutorCapabilities.Writing)]
    public async Task Every_executor_refuses_a_package_with_any_stored_credential_in_any_part(string executorId, ExecutorCapabilities capability)
    {
        using var rig = ReadyApiRig();
        rig.AllowSpend();
        rig.Credentials.Set("openai.token", ExecutorRig.OpenAiKey);
        rig.Credentials.Set("telegram.bot", "123456:TELEGRAM-SENTINEL-abcdef");
        var package = ExecutorRig.Package(capability) with { MemoryContext = "nota: 123456:TELEGRAM-SENTINEL-abcdef" };

        var result = await rig.RunAsync(executorId, package);

        Assert.Equal("secret_in_package", result.ReasonCode);
        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.StrongClient.Calls);
        Assert.Empty(rig.Submitter.Submitted);
    }

    [Fact]
    public async Task The_owner_token_in_the_package_is_refused_for_every_executor()
    {
        using var rig = new ExecutorRig();
        rig.AllowSpend();
        var package = ExecutorRig.Package(ExecutorCapabilities.Code) with { SuccessCriteria = "bearer " + rig.OwnerToken.EnsureToken() };

        var result = await rig.RunAsync("claude-code", package);

        Assert.Equal("secret_in_package", result.ReasonCode);
        Assert.Empty(rig.Submitter.Submitted);
    }

    [Fact]
    public async Task A_credential_stored_after_the_request_is_caught_when_the_owner_approves()
    {
        using var rig = ReadyApiRig();
        var result = await rig.RunAsync("anthropic-api", ExecutorRig.Package(goal: "usa " + ExecutorRig.OpenAiKey));
        Assert.Equal(ExecutionStatus.ApprovalRequired, result.Status);
        rig.Credentials.Set("openai.token", ExecutorRig.OpenAiKey);

        await rig.Approvals.ApproveAsync(result.ApprovalId!, null, null, CancellationToken.None);

        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public void Coding_cli_executors_offer_code_only_so_a_review_is_never_routed_to_a_writing_runner()
    {
        using var rig = new ExecutorRig();

        Assert.Equal(ExecutorCapabilities.Code, rig.ClaudeCode.Capabilities);
        Assert.Equal(ExecutorCapabilities.Code, rig.Codex.Capabilities);
    }

    [Fact]
    public async Task A_review_package_is_refused_by_claude_code_and_run_best_does_not_pick_it()
    {
        using var rig = new ExecutorRig(strongEnabled: false);

        var direct = await rig.RunAsync("claude-code", ExecutorRig.Package(ExecutorCapabilities.Review));
        var best = await rig.Service.RunBestAsync(ExecutorRig.Package(ExecutorCapabilities.Review), ExecutorRig.Owner, "corr-review", CancellationToken.None);

        Assert.Equal("capability_mismatch", direct.ReasonCode);
        Assert.Equal("owner_request", best.ReasonCode);
        Assert.Empty(rig.Submitter.Submitted);
    }

    [Fact]
    public async Task A_run_that_exceeds_the_package_max_duration_fails_with_timeout_and_releases_the_spend_gate()
    {
        using var rig = new ExecutorRig();
        rig.AllowSpend();
        var hanging = new HangingExecutor();
        var service = new ExecutionService(new ExecutorRegistry([hanging], rig.Store), rig.Store, rig.Gateway, rig.Budget, rig.Approvals, rig.Audit, rig.Policy, rig.Credentials, rig.OwnerToken);
        var package = ExecutorRig.Package(ExecutorCapabilities.Writing) with { Budget = new TaskBudget(0.50m, 5, TimeSpan.FromMilliseconds(150)) };

        var result = await service.RunAsync("hanging", package, ExecutorRig.Owner, "corr-timeout", CancellationToken.None);

        Assert.True(hanging.Started);
        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Equal("timeout", result.ReasonCode);
        Assert.Empty(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);
        Assert.Contains(rig.AuditOf("budget.model_spend_unknown"), r => r.Detail.Contains("timeout", StringComparison.Ordinal));
        var gate = rig.Gateway.EnterAsync(CancellationToken.None);
        Assert.True(await Task.WhenAny(gate, Task.Delay(TimeSpan.FromSeconds(5))) == gate, "the spend gate must be released after a timeout");
        (await gate).Dispose();
    }

    [Fact]
    public async Task The_callers_cancellation_still_wins_over_the_time_limit()
    {
        using var rig = new ExecutorRig();
        rig.AllowSpend();
        var service = new ExecutionService(new ExecutorRegistry([new HangingExecutor()], rig.Store), rig.Store, rig.Gateway, rig.Budget, rig.Approvals, rig.Audit, rig.Policy, rig.Credentials, rig.OwnerToken);
        using var cts = new CancellationTokenSource();
        var run = service.RunAsync("hanging", ExecutorRig.Package(ExecutorCapabilities.Writing), ExecutorRig.Owner, "corr-cancel", cts.Token);
        await Task.Delay(50);

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task A_handler_that_throws_after_the_claim_stores_a_terminal_marker_and_the_approval_never_runs_twice()
    {
        using var rig = new ExecutorRig();
        var thrower = new ThrowingAfterRequestExecutor();
        var service = new ExecutionService(new ExecutorRegistry([thrower], rig.Store), rig.Store, rig.Gateway, rig.Budget, rig.Approvals, rig.Audit, rig.Policy, rig.Credentials, rig.OwnerToken);
        var requested = await service.RunAsync("thrower", ExecutorRig.Package(ExecutorCapabilities.Writing), ExecutorRig.Owner, "corr-throw", CancellationToken.None);
        Assert.Equal(ExecutionStatus.ApprovalRequired, requested.Status);
        Assert.Equal(ApprovalPollState.Pending, service.PollApproval(requested.ApprovalId!).State);
        thrower.ThrowNow = true;

        try
        {
            await rig.Approvals.ApproveAsync(requested.ApprovalId!, null, null, CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            // The handler's failure may surface to the approver; the marker below is what the waiting caller sees.
        }

        var poll = service.PollApproval(requested.ApprovalId!);
        Assert.Equal(ApprovalPollState.Settled, poll.State);
        Assert.Equal(ExecutionStatus.Failed, poll.Result!.Status);
        Assert.Equal("run_error", poll.Result.ReasonCode);
        Assert.Equal(requested.RunId, poll.Result.RunId);
        Assert.Equal(ApprovalState.Approved, rig.Approvals.Get(requested.ApprovalId!)!.State);
        var again = await rig.Approvals.ApproveAsync(requested.ApprovalId!, null, null, CancellationToken.None);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, again.Outcome);
        Assert.Equal(0, thrower.Executed);
    }

    private sealed class ThrowingAfterRequestExecutor : IExecutor
    {
        public volatile bool ThrowNow;

        public int Executed;

        public string Id => "thrower";

        public string DisplayName => "Thrower";

        public ExecutorKind Kind => ExecutorKind.Api;

        public ExecutorCapabilities Capabilities => ExecutorCapabilities.Writing;

        public ExecutorCostModel CostModel => ExecutorCostModel.PerUse;

        public string PolicyCapability => "network_access";

        public RiskClass Risk => RiskClass.G1SafeOptimization;

        public bool ApprovesItself => false;

        public Task<ExecutorAvailability> GetAvailabilityAsync(CancellationToken ct) => Task.FromResult(ExecutorAvailability.Yes);

        public decimal EstimateCostEur(TaskPackage package) => 0.01m;

        public string? RejectPackage(TaskPackage package) => ThrowNow ? throw new InvalidOperationException("boom") : null;

        public Task<ExecutorOutput> ExecuteAsync(TaskPackage package, ExecutorRunContext context, CancellationToken ct)
        {
            Interlocked.Increment(ref Executed);
            return Task.FromResult(ExecutorOutput.Fail("unreachable"));
        }
    }

    private sealed class HangingExecutor : IExecutor
    {
        public volatile bool Started;

        public string Id => "hanging";

        public string DisplayName => "Hanging";

        public ExecutorKind Kind => ExecutorKind.Api;

        public ExecutorCapabilities Capabilities => ExecutorCapabilities.Writing;

        public ExecutorCostModel CostModel => ExecutorCostModel.PerUse;

        public string PolicyCapability => "network_access";

        public RiskClass Risk => RiskClass.G1SafeOptimization;

        public bool ApprovesItself => false;

        public Task<ExecutorAvailability> GetAvailabilityAsync(CancellationToken ct) => Task.FromResult(ExecutorAvailability.Yes);

        public decimal EstimateCostEur(TaskPackage package) => 0.01m;

        public string? RejectPackage(TaskPackage package) => null;

        public async Task<ExecutorOutput> ExecuteAsync(TaskPackage package, ExecutorRunContext context, CancellationToken ct)
        {
            Started = true;
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            return ExecutorOutput.Fail("unreachable");
        }
    }
}
