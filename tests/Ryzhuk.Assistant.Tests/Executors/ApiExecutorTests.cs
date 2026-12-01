using System.Text.Json;
using Ryzhuk.Assistant.Core.Executors;

namespace Ryzhuk.Assistant.Tests.Executors;

public sealed class ApiExecutorTests
{
    private static readonly ExecutorRunContext Context = new("run-test", "corr-test", 0.10m);

    [Fact]
    public async Task Missing_key_makes_api_executors_unavailable_and_execute_makes_no_http_call()
    {
        using var rig = new ExecutorRig();

        foreach (var executor in new IExecutor[] { rig.Anthropic, rig.OpenAi })
        {
            var availability = await executor.GetAvailabilityAsync(CancellationToken.None);
            Assert.False(availability.IsAvailable);
            Assert.Equal("chiave mancante", availability.Reason);

            var output = await executor.ExecuteAsync(ExecutorRig.Package(), Context, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Failed, output.Status);
            Assert.Equal("key_missing", output.ReasonCode);
            Assert.Equal(0m, output.CostEur);
        }

        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task Missing_key_through_the_service_is_refused_as_unavailable_with_no_http_call()
    {
        using var rig = new ExecutorRig();
        rig.AllowSpend();

        var result = await rig.RunAsync("anthropic-api");

        Assert.Equal(ExecutionStatus.Refused, result.Status);
        Assert.Equal("unavailable", result.ReasonCode);
        Assert.Empty(rig.Http.Requests);
        Assert.Contains(rig.AuditOf("executor.run"), r => r.Outcome == "deny");
    }

    [Fact]
    public async Task Unreadable_credential_store_means_unavailable_not_a_crash()
    {
        using var rig = new ExecutorRig();
        File.WriteAllText(Path.Combine(rig.Paths.RootDirectory, "infrastructure-credentials.json"), "{ not json");

        var availability = await rig.Anthropic.GetAvailabilityAsync(CancellationToken.None);

        Assert.False(availability.IsAvailable);
        Assert.Equal("chiave mancante", availability.Reason);
    }

    [Fact]
    public async Task Sentinel_key_is_only_in_the_auth_header_never_in_body_audit_approvals_budget_or_artifact()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        // A hostile or buggy provider echoes the key back: it must not reach the artifact.
        rig.Http.Responder = _ => FakeExecutorHttp.AnthropicOk("ecco la chiave " + ExecutorRig.Key + " fine");

        var result = await rig.RunAsync("anthropic-api");

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        var request = Assert.Single(rig.Http.Requests);
        Assert.Equal(ExecutorRig.Key, request.Headers["x-api-key"]);
        Assert.DoesNotContain(ExecutorRig.Key, request.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(ExecutorRig.Key, request.Url.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(ExecutorRig.Key, rig.EverythingStored(), StringComparison.Ordinal);

        var artifact = rig.Service.ReadArtifact(result.ArtifactId!);
        Assert.NotNull(artifact);
        Assert.DoesNotContain(ExecutorRig.Key, artifact, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", artifact, StringComparison.Ordinal);

        var statuses = JsonSerializer.Serialize(await rig.Registry.ListAsync(CancellationToken.None));
        Assert.DoesNotContain(ExecutorRig.Key, statuses, StringComparison.Ordinal);
        Assert.DoesNotContain(ExecutorRig.Key, JsonSerializer.Serialize(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Package_that_contains_the_key_is_refused_before_approval_or_http()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        // Default budget: a clean package would stop at an approval, which would store the package. The leak must stop earlier.
        var package = ExecutorRig.Package(goal: "usa questa chiave " + ExecutorRig.Key);

        var result = await rig.RunAsync("anthropic-api", package);

        Assert.Equal(ExecutionStatus.Refused, result.Status);
        Assert.Equal("secret_in_package", result.ReasonCode);
        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.Approvals.ListAll());
        Assert.DoesNotContain(ExecutorRig.Key, rig.EverythingStored(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Key_in_the_memory_context_or_criteria_is_refused_too()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("openai.token", ExecutorRig.OpenAiKey);
        rig.AllowSpend();
        var baseline = ExecutorRig.Package();

        foreach (var package in new[]
        {
            baseline with { MemoryContext = "nota " + ExecutorRig.OpenAiKey },
            baseline with { SuccessCriteria = ExecutorRig.OpenAiKey },
            baseline with { ResultSchema = "{" + ExecutorRig.OpenAiKey + "}" },
        })
        {
            var result = await rig.RunAsync("openai-api", package);
            Assert.Equal("secret_in_package", result.ReasonCode);
        }

        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task Anthropic_request_uses_production_defaults_and_the_documented_shape()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();

        var result = await rig.RunAsync("anthropic-api");

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        var request = Assert.Single(rig.Http.Requests);
        Assert.Equal("https://api.anthropic.com/v1/messages", request.Url.ToString());
        Assert.Equal("2023-06-01", request.Headers["anthropic-version"]);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("claude-sonnet-5-5", body.RootElement.GetProperty("model").GetString());
        Assert.Equal(4096, body.RootElement.GetProperty("max_tokens").GetInt32());
        var user = body.RootElement.GetProperty("messages")[0];
        Assert.Equal("user", user.GetProperty("role").GetString());
        var content = user.GetProperty("content");
        Assert.Contains("Riassumi le novità del progetto", content[content.GetArrayLength() - 1].GetProperty("text").GetString(), StringComparison.Ordinal);
        // EXEC2c: the fixed system prefix is marked for prompt caching.
        Assert.Equal("ephemeral", body.RootElement.GetProperty("system")[0].GetProperty("cache_control").GetProperty("type").GetString());
    }

    [Fact]
    public async Task Openai_request_uses_bearer_auth_and_parses_the_reply()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("openai.token", ExecutorRig.OpenAiKey);
        rig.AllowSpend();

        var result = await rig.RunAsync("openai-api");

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        var request = Assert.Single(rig.Http.Requests);
        Assert.Equal("https://api.openai.com/v1/chat/completions", request.Url.ToString());
        Assert.Equal("Bearer " + ExecutorRig.OpenAiKey, request.Headers["Authorization"]);
        Assert.DoesNotContain(ExecutorRig.OpenAiKey, request.Body, StringComparison.Ordinal);
        Assert.Equal("risposta openai", rig.Service.ReadArtifact(result.ArtifactId!));
        Assert.DoesNotContain(ExecutorRig.OpenAiKey, rig.EverythingStored(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(401, "auth_rejected")]
    [InlineData(403, "auth_rejected")]
    [InlineData(429, "rate_limited")]
    [InlineData(500, "http_500")]
    [InlineData(302, "http_302")]
    public async Task Http_errors_are_failures_with_a_code_never_the_provider_body_and_cost_nothing(int status, string code)
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        rig.Http.Responder = _ => new ExecutorHttpResponse(status, "{\"error\":\"PROVIDER-BODY-SENTINEL " + ExecutorRig.Key + "\"}");

        var result = await rig.RunAsync("anthropic-api");

        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Equal(code, result.ReasonCode);
        Assert.Equal(0m, result.CostEur);
        Assert.Null(result.ArtifactId);
        Assert.DoesNotContain("PROVIDER-BODY-SENTINEL", rig.EverythingStored(), StringComparison.Ordinal);
        Assert.Empty(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{\"content\":[]}")]
    [InlineData("{\"content\":\"nope\"}")]
    [InlineData("")]
    public async Task A_200_reply_that_cannot_be_read_is_failed_but_the_received_call_is_booked_at_the_estimate(string body)
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        rig.Http.Responder = _ => new ExecutorHttpResponse(200, body);

        var result = await rig.RunAsync("anthropic-api");

        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Equal("bad_response", result.ReasonCode);
        Assert.Equal(rig.Options.EstimatedApiRunEur, result.CostEur);
        Assert.Single(rig.Budget.GetSummary(ExecutorRig.Owner, "c").Entries);
    }

    [Fact]
    public async Task Exception_after_the_request_was_sent_is_failed_and_audited_as_spend_unknown()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        rig.Http.Responder = _ => throw new HttpRequestException("connection reset " + ExecutorRig.Key);

        var result = await rig.RunAsync("anthropic-api");

        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Equal("transport_error", result.ReasonCode);
        Assert.Single(rig.Http.Requests);
        Assert.Contains(rig.AuditOf("budget.model_spend_unknown"), r => r.Detail.Contains("anthropic-api", StringComparison.Ordinal));
        Assert.DoesNotContain(ExecutorRig.Key, rig.EverythingStored(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cost_comes_from_the_reported_usage_and_is_never_zero()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        rig.Http.Responder = _ => FakeExecutorHttp.AnthropicOk("ok", inputTokens: 1000, outputTokens: 500);

        var result = await rig.RunAsync("anthropic-api");

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        Assert.True(result.CostEur > 0m);
        Assert.True(result.CostEur < rig.Options.EstimatedApiRunEur, "1.5k tokens must cost less than the flat estimate");
    }

    [Fact]
    public async Task Oversized_provider_text_is_cut_to_the_response_cap()
    {
        using var rig = new ExecutorRig(o => o.MaxResponseChars = 1000);
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        rig.Http.Responder = _ => FakeExecutorHttp.AnthropicOk(new string('é', 50_000));

        var result = await rig.RunAsync("anthropic-api");

        Assert.Equal(ExecutionStatus.Completed, result.Status);
        Assert.Equal(1000, rig.Service.ReadArtifact(result.ArtifactId!)!.Length);
    }

    [Fact]
    public async Task Cancellation_while_the_request_is_in_flight_propagates_and_audits_spend_unknown()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        var never = new TaskCompletionSource().Task;
        rig.Http.Gate = never;
        using var cts = new CancellationTokenSource();

        var run = rig.RunAsync("anthropic-api", ct: cts.Token);
        while (rig.Http.Requests.Count == 0)
        {
            await Task.Delay(5);
        }

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        Assert.NotEmpty(rig.AuditOf("budget.model_spend_unknown"));
        // The spend gate was released: the next run is not stuck behind the cancelled one.
        rig.Http.Gate = null;
        var next = await rig.RunAsync("anthropic-api");
        Assert.Equal(ExecutionStatus.Completed, next.Status);
    }
}
