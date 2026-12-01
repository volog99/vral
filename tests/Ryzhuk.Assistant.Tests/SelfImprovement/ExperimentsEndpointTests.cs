using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.SelfImprovement;
using Xunit;

namespace Ryzhuk.Assistant.Tests.SelfImprovement;

/// <summary>
/// TASK-017: the <c>/v1/assistant/experiments*</c> routes on an in-process Kestrel host (ephemeral port, temp data root). The
/// repository resolver, the gate and the measurer are fakes: no git, no container, no network, nothing outside the temp root.
/// </summary>
[Trait("Category", "Slow")]
public sealed class ExperimentsEndpointTests : IDisposable
{
    private const string Route = "/v1/assistant/experiments";
    private const string RepoId = "ryzhuk-assistant";
    private const string OutputCanary = "OUTPUT-CANARY-91d2 C:\\Users\\owner\\secret.txt";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-experiments-api-" + Guid.NewGuid().ToString("n"));

    public ExperimentsEndpointTests()
    {
        Directory.CreateDirectory(_dataRoot);
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private static string[] SecurityIds => [.. SecurityBenchmarkIds.All.Order(StringComparer.Ordinal)];

    private static ExperimentMeasurement Healthy(double latencyMs) => new(
        [new ExperimentGateCheck("unit-tests", "passed", 0, 11)],
        [
            .. SecurityIds.Select(id => new ExperimentBenchmark(id, null, "pass", null, null, null)),
            new ExperimentBenchmark("perf.parse", "performance", "pass", "latency", latencyMs, "ms"),
        ],
        ExperimentHarnessStates.Unchanged);

    private static CodingTaskRecord SeedAdopted(ApiHost host, string repository = RepoId) =>
        ExperimentTestSupport.SeedTask(host.Tasks, repository, ["unit-tests"]);

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static async Task<string> CreateAsync(ApiHost host, CodingTaskRecord task)
    {
        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { coding_task_id = task.Id }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadAsync(response)).GetProperty("experiment").GetProperty("id").GetString()!;
    }

    private static async Task<JsonElement> GetExperimentAsync(ApiHost host, string id)
    {
        using var response = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ReadAsync(response)).GetProperty("experiment");
    }

    private static string? Error(JsonElement body) => body.GetProperty("error").GetString();

    // ------------------------------------------------------------------ authentication and origin

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Every_route_without_the_owner_bearer_is_401(string? token)
    {
        await using var host = await StartAsync();
        var task = SeedAdopted(host);
        var id = await CreateAsync(host, task);
        var requests = new[]
        {
            (HttpMethod.Post, Route, (object?)new { coding_task_id = task.Id }),
            (HttpMethod.Post, $"{Route}/{id}/measure", null),
            (HttpMethod.Get, Route, null),
            (HttpMethod.Get, $"{Route}/{id}", null),
        };

        foreach (var (method, path, body) in requests)
        {
            using var request = host.Request(method, path, body, bearer: false);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await host.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        Assert.Single(host.Store.List(100));
        Assert.Empty(host.Measurer.Calls);
    }

    [Theory]
    [InlineData("self_initiative")]
    [InlineData("untrusted_content")]
    public async Task Every_route_for_a_non_owner_origin_is_403_and_changes_nothing(string origin)
    {
        await using var host = await StartAsync();
        var task = SeedAdopted(host);
        var id = await CreateAsync(host, task);
        var second = SeedAdopted(host);
        var requests = new[]
        {
            (HttpMethod.Post, Route, (object?)new { coding_task_id = second.Id }),
            (HttpMethod.Post, $"{Route}/{id}/measure", null),
            (HttpMethod.Get, Route, null),
            (HttpMethod.Get, $"{Route}/{id}", null),
            // The origin is checked before the id is looked up: a non-owner learns nothing about which experiments exist.
            (HttpMethod.Get, $"{Route}/exp-000000000000", null),
            (HttpMethod.Post, $"{Route}/exp-000000000000/measure", null),
        };

        foreach (var (method, path, body) in requests)
        {
            using var response = await host.SendAsync(host.Request(method, path, body, origin: origin));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        Assert.Single(host.Store.List(100));
        Assert.Equal(ExperimentStatus.Sandbox, host.Store.Get(id)!.Status);
        Assert.Null(host.Store.Get(id)!.ErrorCode);
        Assert.Empty(host.Measurer.Calls);
    }

    [Fact]
    public async Task A_request_without_an_origin_header_is_400_and_creates_nothing()
    {
        await using var host = await StartAsync();
        var task = SeedAdopted(host);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { coding_task_id = task.Id }, origin: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.Store.List(100));
    }

    // ------------------------------------------------------------------ create

    [Fact]
    public async Task Create_for_an_adopted_task_is_201_in_sandbox_with_the_task_commits()
    {
        await using var host = await StartAsync();
        var task = SeedAdopted(host);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { coding_task_id = task.Id }));
        var body = await ReadAsync(response);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var experiment = body.GetProperty("experiment");
        Assert.Equal("sandbox", experiment.GetProperty("status").GetString());
        Assert.Equal(task.Id, experiment.GetProperty("coding_task_id").GetString());
        Assert.Equal(RepoId, experiment.GetProperty("repository_id").GetString());
        Assert.Equal(task.BaseSha, experiment.GetProperty("base_commit").GetString());
        Assert.Equal(task.CommitSha, experiment.GetProperty("candidate_commit").GetString());
        Assert.False(experiment.GetProperty("measuring").GetBoolean());
        Assert.StartsWith("exp-", experiment.GetProperty("id").GetString(), StringComparison.Ordinal);

        var stored = Assert.Single(host.Store.List(10));
        Assert.Equal(ExperimentStatus.Sandbox, stored.Status);
        Assert.Null(stored.Measurement);
        Assert.Empty(host.Measurer.Calls);
        var audit = host.Audit.ReadAll().Single(r => r.Action == "experiment.create");
        Assert.Equal("ok", audit.Outcome);
    }

    [Theory]
    [InlineData("{\"coding_task_id\":\"ct-aaaaaaaaaaaa\"}")]
    [InlineData("{\"coding_task_id\":\"not-an-id\"}")]
    [InlineData("{\"coding_task_id\":\"CT-AAAAAAAAAAAA\"}")]
    [InlineData("{\"coding_task_id\":\"../../etc/passwd\"}")]
    [InlineData("{\"coding_task_id\":\"ct-aaaaaaaaaaaa\\n\"}")]
    [InlineData("{\"coding_task_id\":42}")]
    [InlineData("{\"coding_task_id\":null}")]
    [InlineData("{\"other\":\"ct-aaaaaaaaaaaa\"}")]
    [InlineData("{}")]
    public async Task Create_for_an_unknown_or_malformed_task_is_404_with_a_fixed_code_and_no_echo(string rawBody)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, rawBody: rawBody));
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("{\"error\":\"experiment_task_not_found\"}", text);
        Assert.Empty(host.Store.List(10));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("\"ct-aaaaaaaaaaaa\"")]
    [InlineData("{\"coding_task_id\":")]
    public async Task Create_with_a_body_that_is_not_a_json_object_is_400(string rawBody)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, rawBody: rawBody));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_json", Error(await ReadAsync(response)));
        Assert.Empty(host.Store.List(10));
    }

    [Fact]
    public async Task Create_with_an_oversized_body_is_413()
    {
        await using var host = await StartAsync();
        var raw = "{\"coding_task_id\":\"" + new string('a', 4096) + "\"}";

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, rawBody: raw));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("payload_too_large", Error(await ReadAsync(response)));
        Assert.Empty(host.Store.List(10));
    }

    [Fact]
    public async Task Create_for_a_task_of_another_repository_is_409_not_own_repository()
    {
        await using var host = await StartAsync();
        var task = SeedAdopted(host, repository: "another-repository");

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { coding_task_id = task.Id }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("experiment_not_own_repository", Error(await ReadAsync(response)));
        Assert.Empty(host.Store.List(10));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Create_when_the_own_repository_cannot_be_resolved_fails_closed(bool throws)
    {
        await using var host = await StartAsync();
        var task = SeedAdopted(host);
        if (throws)
        {
            host.Resolver.Throw = true;
        }
        else
        {
            host.Resolver.Result = SourceRepositoryResolution.Fail("repository_unresolved");
        }

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { coding_task_id = task.Id }));
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("{\"error\":\"experiment_not_own_repository\"}", text);
        Assert.Empty(host.Store.List(10));
    }

    [Theory]
    [InlineData(CodingTaskStatus.PendingApproval)]
    [InlineData(CodingTaskStatus.Failed)]
    [InlineData(CodingTaskStatus.Discarded)]
    [InlineData(CodingTaskStatus.Quarantined)]
    [InlineData(CodingTaskStatus.PromotionPending)]
    public async Task Create_for_a_task_without_a_promoted_commit_is_409_task_not_ready(CodingTaskStatus status)
    {
        await using var host = await StartAsync();
        var task = ExperimentTestSupport.SeedTask(host.Tasks, RepoId, ["unit-tests"], status);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { coding_task_id = task.Id }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("experiment_task_not_ready", Error(await ReadAsync(response)));
        Assert.Empty(host.Store.List(10));
    }

    [Theory]
    [InlineData(null, "fedcba9876543210fedcba9876543210fedcba98")]
    [InlineData("rz/ct-aaaaaaaaaaaa", null)]
    [InlineData("rz/ct-aaaaaaaaaaaa", "not-a-sha")]
    [InlineData("main", "fedcba9876543210fedcba9876543210fedcba98")]
    [InlineData("rz/../main", "fedcba9876543210fedcba9876543210fedcba98")]
    [InlineData("--upload-pack=x", "fedcba9876543210fedcba9876543210fedcba98")]
    public async Task Create_for_an_adopted_task_with_a_bad_branch_or_commit_is_409_task_not_ready(string? branch, string? sha)
    {
        await using var host = await StartAsync();
        var task = ExperimentTestSupport.SeedTask(host.Tasks, RepoId, ["unit-tests"], commitBranch: branch, commitSha: sha);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { coding_task_id = task.Id }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("experiment_task_not_ready", Error(await ReadAsync(response)));
        Assert.Empty(host.Store.List(10));
    }

    [Fact]
    public async Task Create_twice_for_the_same_task_is_409_exists_and_keeps_the_first()
    {
        await using var host = await StartAsync();
        var task = SeedAdopted(host);
        var first = await CreateAsync(host, task);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { coding_task_id = task.Id }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("experiment_exists", Error(await ReadAsync(response)));
        Assert.Equal(first, Assert.Single(host.Store.List(10)).Id);
    }

    [Theory]
    [InlineData("emergency_stop_active")]
    [InlineData("assistant_paused")]
    [InlineData("assistant_not_running")]
    public async Task Create_with_a_closed_gate_is_refused_and_creates_nothing(string reason)
    {
        await using var host = await StartAsync();
        var task = SeedAdopted(host);
        host.Gate.Closed = reason;

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { coding_task_id = task.Id }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(reason, Error(await ReadAsync(response)));
        Assert.Empty(host.Store.List(10));
    }

    [Theory]
    [InlineData("rz/ct-ffffffffffff")]
    [InlineData("rz/ct-FFFFFFFFFFFF")]
    [InlineData("rz/other")]
    [InlineData("refs/heads/rz/ct-aaaaaaaaaaaa")]
    public async Task Create_for_an_adopted_task_whose_branch_is_not_its_own_is_409_task_not_ready(string branch)
    {
        await using var host = await StartAsync();
        var task = ExperimentTestSupport.SeedTask(host.Tasks, RepoId, ["unit-tests"], commitBranch: branch);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { coding_task_id = task.Id }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("experiment_task_not_ready", Error(await ReadAsync(response)));
        Assert.Empty(host.Store.List(10));
    }

    [Theory]
    [InlineData("platform_unsupported")]
    [InlineData("some-future-gate-code")]
    [InlineData("C:\\Users\\owner\\secret path")]
    public async Task A_gate_that_closes_with_any_other_code_is_still_a_409_with_a_fixed_code_never_a_500(string reason)
    {
        await using var host = await StartAsync();
        var task = SeedAdopted(host);
        var id = await CreateAsync(host, task);
        var second = SeedAdopted(host);
        host.Gate.Closed = reason;
        var expected = reason == "platform_unsupported" ? reason : "assistant_not_running";

        using var create = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { coding_task_id = second.Id }));
        var createText = await create.Content.ReadAsStringAsync();
        using var measure = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure"));
        var measureText = await measure.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, measure.StatusCode);
        Assert.Equal("{\"error\":\"" + expected + "\"}", createText);
        Assert.Equal("{\"error\":\"" + expected + "\"}", measureText);
        Assert.Single(host.Store.List(10));
        Assert.DoesNotContain(host.Audit.ReadAll(), r => r.Reason == reason && reason != expected);
    }

    // ------------------------------------------------------------------ measure

    [Fact]
    public async Task Measure_runs_in_the_background_and_ends_measured_with_deltas_and_a_verdict_but_never_promoted()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, SeedAdopted(host));
        host.Measurer.OnMeasure = (_, side, _) => Task.FromResult(Healthy(side == ExperimentSide.Base ? 10 : 4));

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure"));
        var accepted = (await ReadAsync(response)).GetProperty("experiment");
        await host.Service.WhenIdleAsync();

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        // A fast fake can finish before the 202 body is read, so only the status of the accepted body is not fixed.
        Assert.Contains(accepted.GetProperty("status").GetString(), new[] { "sandbox", "measured" });
        var experiment = await GetExperimentAsync(host, id);
        Assert.Equal("measured", experiment.GetProperty("status").GetString());
        Assert.False(experiment.GetProperty("measuring").GetBoolean());
        Assert.True(experiment.TryGetProperty("measured_at", out var measuredAt) && measuredAt.ValueKind == JsonValueKind.String);
        var before = experiment.GetProperty("measurement").GetProperty("before");
        var after = experiment.GetProperty("measurement").GetProperty("after");
        Assert.Equal("unit-tests", before.GetProperty("gate")[0].GetProperty("check_id").GetString());
        Assert.Equal("passed", after.GetProperty("gate")[0].GetProperty("status").GetString());
        var verdict = experiment.GetProperty("verdict");
        Assert.True(verdict.GetProperty("promotion_eligible").GetBoolean());
        // Eligible is advisory: the owner's review is on every verdict.
        Assert.Equal(["owner_review_required"], verdict.GetProperty("blocked_reasons").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal("candidate_tree", verdict.GetProperty("benchmarks_trust").GetString());
        Assert.Equal("candidate_tree", experiment.GetProperty("benchmarks_trust").GetString());
        var delta = verdict.GetProperty("benchmark_deltas").EnumerateArray().Single(d => d.GetProperty("id").GetString() == "perf.parse");
        Assert.Equal(-6, delta.GetProperty("delta").GetDouble());
        Assert.Equal(10, delta.GetProperty("before_value").GetDouble());
        Assert.Equal(4, delta.GetProperty("after_value").GetDouble());
        Assert.Equal("unit-tests", verdict.GetProperty("gate_deltas")[0].GetProperty("check_id").GetString());

        // Nothing is promoted by a good verdict.
        Assert.Equal(ExperimentStatus.Measured, host.Store.Get(id)!.Status);
        Assert.Equal([ExperimentSide.Base, ExperimentSide.Candidate], host.Measurer.Calls.Select(c => c.Side));
    }

    [Fact]
    public async Task Measure_with_a_regression_is_measured_but_not_eligible()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, SeedAdopted(host));
        host.Measurer.OnMeasure = (_, side, _) => Task.FromResult(
            side == ExperimentSide.Base
                ? Healthy(10)
                : Healthy(1) with { Gate = [new ExperimentGateCheck("unit-tests", "failed", 1, 3)] });

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure"));
        await host.Service.WhenIdleAsync();

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var verdict = (await GetExperimentAsync(host, id)).GetProperty("verdict");
        Assert.False(verdict.GetProperty("promotion_eligible").GetBoolean());
        Assert.Equal(["gate_check_not_passed:unit-tests", "owner_review_required"], verdict.GetProperty("blocked_reasons").EnumerateArray().Select(r => r.GetString()));
    }

    [Fact]
    public async Task A_second_measure_while_one_is_running_is_409_busy_and_only_one_measurement_happens()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, SeedAdopted(host));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Measurer.OnMeasure = async (_, side, ct) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
            return Healthy(side == ExperimentSide.Base ? 10 : 4);
        };

        using var first = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure"));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var running = await GetExperimentAsync(host, id);
        using var second = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure"));
        var secondBody = await ReadAsync(second);
        release.SetResult();
        await host.Service.WhenIdleAsync();

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.True(running.GetProperty("measuring").GetBoolean());
        Assert.False(running.TryGetProperty("error_code", out var marker) && marker.ValueKind == JsonValueKind.String);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("experiment_busy", Error(secondBody));
        Assert.Equal(2, host.Measurer.Calls.Count);
        Assert.Equal(ExperimentStatus.Measured, host.Store.Get(id)!.Status);
    }

    [Fact]
    public async Task Racing_measure_calls_start_exactly_one_measurement()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, SeedAdopted(host));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Measurer.OnMeasure = async (_, side, ct) =>
        {
            await release.Task.WaitAsync(ct);
            return Healthy(side == ExperimentSide.Base ? 10 : 4);
        };

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure"))));
        release.SetResult();
        await host.Service.WhenIdleAsync();
        var codes = responses.Select(r => r.StatusCode).ToList();
        foreach (var response in responses)
        {
            response.Dispose();
        }

        Assert.Equal(1, codes.Count(c => c == HttpStatusCode.Accepted));
        Assert.Equal(5, codes.Count(c => c == HttpStatusCode.Conflict));
        Assert.Equal(2, host.Measurer.Calls.Count);
    }

    [Fact]
    public async Task A_measurer_that_throws_leaves_sandbox_with_measure_failed_and_no_partial_measurement()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, SeedAdopted(host));
        host.Measurer.OnMeasure = (_, side, _) => side == ExperimentSide.Base
            ? Task.FromResult(Healthy(10))
            : throw new InvalidOperationException(OutputCanary);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure"));
        await host.Service.WhenIdleAsync();

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var stored = host.Store.Get(id)!;
        Assert.Equal(ExperimentStatus.Sandbox, stored.Status);
        Assert.Equal(ExperimentErrors.MeasureFailed, stored.ErrorCode);
        Assert.Null(stored.Measurement);
        Assert.Null(stored.Verdict);
        Assert.Null(stored.MeasuredAt);

        using var read = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));
        var text = await read.Content.ReadAsStringAsync();
        Assert.Contains("\"error_code\":\"experiment_measure_failed\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("OUTPUT-CANARY", text, StringComparison.Ordinal);
        AssertNoCanaryAnywhere(host);
    }

    [Fact]
    public async Task A_failed_measurement_can_be_retried()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, SeedAdopted(host));
        host.Measurer.OnMeasure = (_, _, _) => throw new ExperimentMeasureException(ExperimentMeasureReasons.ChecksNotRun);
        using (var failed = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure")))
        {
            Assert.Equal(HttpStatusCode.Accepted, failed.StatusCode);
        }

        await host.Service.WhenIdleAsync();
        Assert.Equal(ExperimentErrors.MeasureFailed, host.Store.Get(id)!.ErrorCode);
        host.Measurer.OnMeasure = (_, side, _) => Task.FromResult(Healthy(side == ExperimentSide.Base ? 10 : 4));

        using var retry = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure"));
        await host.Service.WhenIdleAsync();

        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        var stored = host.Store.Get(id)!;
        Assert.Equal(ExperimentStatus.Measured, stored.Status);
        Assert.Null(stored.ErrorCode);
        Assert.Contains(host.Audit.ReadAll(), r => r.Action == "experiment.measure" && r.Outcome == "failed" && r.Reason == ExperimentMeasureReasons.ChecksNotRun);
    }

    [Fact]
    public async Task Measure_of_an_experiment_that_is_not_in_sandbox_is_409_transition_invalid()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, SeedAdopted(host));
        host.Measurer.OnMeasure = (_, side, _) => Task.FromResult(Healthy(side == ExperimentSide.Base ? 10 : 4));
        using (var first = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure")))
        {
            Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        }

        await host.Service.WhenIdleAsync();
        var calls = host.Measurer.Calls.Count;

        using var again = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure"));

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("experiment_transition_invalid", Error(await ReadAsync(again)));
        Assert.Equal(calls, host.Measurer.Calls.Count);
        Assert.Equal(ExperimentStatus.Measured, host.Store.Get(id)!.Status);
    }

    [Theory]
    [InlineData("exp-aaaaaaaaaaaa")]
    [InlineData("not-an-id")]
    [InlineData("EXP-AAAAAAAAAAAA")]
    public async Task Measure_of_an_unknown_or_malformed_id_is_404_experiment_not_found(string id)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure"));
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("{\"error\":\"experiment_not_found\"}", text);
        Assert.Empty(host.Measurer.Calls);
    }

    [Theory]
    [InlineData("emergency_stop_active")]
    [InlineData("assistant_paused")]
    public async Task Measure_with_a_closed_gate_is_refused_and_leaves_no_marker(string reason)
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, SeedAdopted(host));
        host.Gate.Closed = reason;

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(reason, Error(await ReadAsync(response)));
        Assert.Null(host.Store.Get(id)!.ErrorCode);
        Assert.Empty(host.Measurer.Calls);

        // Open again: the same experiment measures normally.
        host.Gate.Closed = null;
        host.Measurer.OnMeasure = (_, side, _) => Task.FromResult(Healthy(side == ExperimentSide.Base ? 10 : 4));
        using var retry = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure"));
        await host.Service.WhenIdleAsync();
        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        Assert.Equal(ExperimentStatus.Measured, host.Store.Get(id)!.Status);
    }

    [Fact]
    public async Task Measure_when_the_repository_is_no_longer_the_own_one_is_409_and_runs_nothing()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, SeedAdopted(host));
        host.Resolver.Result = SourceRepositoryResolution.Fail("repository_unresolved");

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("experiment_not_own_repository", Error(await ReadAsync(response)));
        Assert.Empty(host.Measurer.Calls);
        Assert.Null(host.Store.Get(id)!.ErrorCode);
    }

    [Theory]
    [InlineData(ExperimentHarnessStates.Modified, "security_harness_modified")]
    [InlineData(ExperimentHarnessStates.Unavailable, "harness_diff_unavailable")]
    [InlineData(null, "harness_diff_unavailable")]
    public async Task A_candidate_that_touches_the_harness_or_whose_diff_is_unknown_is_measured_but_not_eligible(string? harness, string reason)
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, SeedAdopted(host));
        host.Measurer.OnMeasure = (_, side, _) => Task.FromResult(
            side == ExperimentSide.Base ? Healthy(10) : Healthy(4) with { Harness = harness });

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure"));
        await host.Service.WhenIdleAsync();

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var experiment = await GetExperimentAsync(host, id);
        Assert.Equal("measured", experiment.GetProperty("status").GetString());
        var verdict = experiment.GetProperty("verdict");
        Assert.False(verdict.GetProperty("promotion_eligible").GetBoolean());
        Assert.Equal([reason, "owner_review_required"], verdict.GetProperty("blocked_reasons").EnumerateArray().Select(r => r.GetString()));
        Assert.Contains(host.Audit.ReadAll(), r => r.Action == "experiment.measure" && r.Outcome == "ok" && r.Reason == "blocked");
    }

    // ------------------------------------------------------------------ restart (D6)

    [Fact]
    public async Task A_restart_in_the_middle_of_a_measurement_leaves_sandbox_with_experiment_interrupted()
    {
        string id;
        await using (var first = await StartAsync())
        {
            id = await CreateAsync(first, SeedAdopted(first));
            // The host "crashed" while measuring: the durable marker is all that is left.
            Assert.True(first.Store.TryBeginMeasure(id));
        }

        await using var second = await StartAsync();

        var experiment = await GetExperimentAsync(second, id);
        Assert.Equal("sandbox", experiment.GetProperty("status").GetString());
        Assert.False(experiment.GetProperty("measuring").GetBoolean());
        Assert.Equal("experiment_interrupted", experiment.GetProperty("error_code").GetString());
        Assert.False(experiment.TryGetProperty("measurement", out var measurement) && measurement.ValueKind == JsonValueKind.Object);
        Assert.Contains(second.Audit.ReadAll(), r => r.Action == "experiment.reconcile");

        // And it can be measured again.
        second.Measurer.OnMeasure = (_, side, _) => Task.FromResult(Healthy(side == ExperimentSide.Base ? 10 : 4));
        using var retry = await second.SendAsync(second.Request(HttpMethod.Post, $"{Route}/{id}/measure"));
        await second.Service.WhenIdleAsync();
        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        Assert.Equal(ExperimentStatus.Measured, second.Store.Get(id)!.Status);
    }

    [Fact]
    public async Task A_graceful_shutdown_in_the_middle_of_a_measurement_ends_it_as_interrupted()
    {
        string id;
        await using (var first = await StartAsync())
        {
            id = await CreateAsync(first, SeedAdopted(first));
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            first.Measurer.OnMeasure = async (_, _, ct) =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return Healthy(1);
            };
            using var response = await first.SendAsync(first.Request(HttpMethod.Post, $"{Route}/{id}/measure"));
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }

        await using var second = await StartAsync();

        var stored = second.Store.Get(id)!;
        Assert.Equal(ExperimentStatus.Sandbox, stored.Status);
        Assert.Equal(ExperimentErrors.Interrupted, stored.ErrorCode);
        Assert.Null(stored.Measurement);
    }

    [Fact]
    public async Task Stopping_the_service_after_the_container_disposed_it_does_not_throw()
    {
        // Hosts that are disposed without an explicit StopAsync dispose the singleton first and call StopAsync afterwards.
        await using var host = await StartAsync();

        host.Service.Dispose();

        await host.Service.StopAsync(CancellationToken.None);
    }

    // ------------------------------------------------------------------ read

    [Fact]
    public async Task List_is_newest_first_with_a_default_and_a_bounded_limit()
    {
        await using var host = await StartAsync();
        var ids = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            ids.Add(await CreateAsync(host, SeedAdopted(host)));
        }

        using var all = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        using var two = await host.SendAsync(host.Request(HttpMethod.Get, Route + "?limit=2"));
        using var max = await host.SendAsync(host.Request(HttpMethod.Get, Route + "?limit=200"));

        Assert.Equal(HttpStatusCode.OK, all.StatusCode);
        var allIds = (await ReadAsync(all)).GetProperty("experiments").EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
        Assert.Equal([ids[2], ids[1], ids[0]], allIds);
        Assert.Equal([ids[2], ids[1]], (await ReadAsync(two)).GetProperty("experiments").EnumerateArray().Select(e => e.GetProperty("id").GetString()));
        Assert.Equal(HttpStatusCode.OK, max.StatusCode);
    }

    [Fact]
    public async Task List_of_nothing_is_an_empty_array()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        var body = await ReadAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Array, body.GetProperty("experiments").ValueKind);
        Assert.Equal(0, body.GetProperty("experiments").GetArrayLength());
    }

    [Theory]
    [InlineData("?limit=0")]
    [InlineData("?limit=201")]
    [InlineData("?limit=-1")]
    [InlineData("?limit=abc")]
    [InlineData("?limit=")]
    [InlineData("?limit=1.5")]
    [InlineData("?limit=%2B5")]
    [InlineData("?limit=1&limit=2")]
    [InlineData("?limit=999999999999")]
    public async Task List_with_a_bad_limit_is_400(string query)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route + query));
        var body = await ReadAsync(response);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_parameter", Error(body));
        Assert.Equal("limit", body.GetProperty("parameter").GetString());
    }

    [Theory]
    [InlineData("exp-aaaaaaaaaaaa")]
    [InlineData("nope")]
    public async Task Get_of_an_unknown_experiment_is_404(string id)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("experiment_not_found", Error(await ReadAsync(response)));
    }

    // ------------------------------------------------------------------ events and audit

    [Fact]
    public async Task The_event_and_the_audit_carry_ids_status_and_codes_only_never_an_output_text()
    {
        await using var host = await StartAsync();
        var task = SeedAdopted(host);
        var id = await CreateAsync(host, task);
        host.Measurer.OnMeasure = (_, side, _) => side == ExperimentSide.Base
            ? Task.FromResult(Healthy(10))
            : throw new InvalidOperationException(OutputCanary);
        using (var failed = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure")))
        {
            Assert.Equal(HttpStatusCode.Accepted, failed.StatusCode);
        }

        await host.Service.WhenIdleAsync();
        host.Measurer.OnMeasure = (_, side, _) => Task.FromResult(Healthy(side == ExperimentSide.Base ? 10 : 4));
        using (var ok = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/measure")))
        {
            Assert.Equal(HttpStatusCode.Accepted, ok.StatusCode);
        }

        await host.Service.WhenIdleAsync();

        var events = host.Events.GetRecent().Where(e => e.Type == ExperimentNotifier.EventType).ToList();
        Assert.NotEmpty(events);
        Assert.All(events, e => Assert.Equal(EventVisibility.Owner, e.RzVisibility));
        Assert.All(events, e =>
        {
            using var data = JsonDocument.Parse(JsonSerializer.Serialize(e.Data, RyzhukJson.Options));
            var names = data.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            Assert.Subset(new HashSet<string> { "id", "coding_task_id", "status", "promotion_eligible", "error_code", "promotion_state", "promotion_error_code", "approval_id" }, names);
            Assert.Equal(id, data.RootElement.GetProperty("id").GetString());
        });
        var last = JsonDocument.Parse(JsonSerializer.Serialize(events[^1].Data, RyzhukJson.Options)).RootElement;
        Assert.Equal("measured", last.GetProperty("status").GetString());
        Assert.True(last.GetProperty("promotion_eligible").GetBoolean());

        var actions = host.Audit.ReadAll().Where(r => r.Action.StartsWith("experiment.", StringComparison.Ordinal)).ToList();
        Assert.Contains(actions, r => r.Action == "experiment.create" && r.Outcome == "ok");
        Assert.Contains(actions, r => r.Action == "experiment.measure_started");
        Assert.Contains(actions, r => r.Action == "experiment.measure" && r.Outcome == "failed" && r.Reason == "measurer_error");
        Assert.Contains(actions, r => r.Action == "experiment.measure" && r.Outcome == "ok" && r.Reason == "eligible");
        Assert.All(actions, r => Assert.Equal("experiment", r.Actor));
        AssertNoCanaryAnywhere(host);
    }

    [Fact]
    public async Task A_refusal_is_audited_with_its_fixed_code_and_no_request_value()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, rawBody: "{\"coding_task_id\":\"REQUEST-VALUE-CANARY-77\"}"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var refusal = host.Audit.ReadAll().Single(r => r.Action == "experiment.create");
        Assert.Equal("denied", refusal.Outcome);
        Assert.Equal("experiment_task_not_found", refusal.Reason);
        Assert.DoesNotContain("REQUEST-VALUE-CANARY", refusal.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("REQUEST-VALUE-CANARY", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private static void AssertNoCanaryAnywhere(ApiHost host)
    {
        var audit = JsonSerializer.Serialize(host.Audit.ReadAll());
        var events = JsonSerializer.Serialize(host.Events.GetRecent().Select(e => e.Data), RyzhukJson.Options);
        Assert.DoesNotContain("OUTPUT-CANARY", audit, StringComparison.Ordinal);
        Assert.DoesNotContain("OUTPUT-CANARY", events, StringComparison.Ordinal);
        Assert.DoesNotContain("PROMPT-CANARY", audit, StringComparison.Ordinal);
        Assert.DoesNotContain("PROMPT-CANARY", events, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ harness

    private async Task<ApiHost> StartAsync()
    {
        var gate = new SwitchGate();
        var resolver = new FixedResolver();
        var measurer = new FakeMeasurer();
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services =>
            {
                services.AddSingleton(new CodingTaskRuntimeOptions { IsPlatformSupported = () => true });

                // These tests drive the HTTP layer over directly seeded records: the coding-task worker is removed so nothing
                // mutates them in the background. The experiment service stays (it reconciles at start).
                foreach (var worker in services
                    .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(CodingTaskWorker))
                    .ToList())
                {
                    services.Remove(worker);
                }

                services.AddSingleton<ICodingTaskGate>(gate);
                services.AddSingleton<ICodingTaskSourceRepositoryResolver>(resolver);
                services.AddSingleton<IExperimentMeasurer>(measurer);
            });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new ApiHost(app, new Uri(address), token, gate, resolver, measurer);
    }

    private sealed class SwitchGate : ICodingTaskGate
    {
        public string? Closed { get; set; }

        public string? ClosedReason() => Closed;
    }

    private sealed class FixedResolver : ICodingTaskSourceRepositoryResolver
    {
        public SourceRepositoryResolution Result { get; set; } =
            new(null, RepoId, "unused-source-path", "unused-git-dir", new string('a', 40));

        public bool Throw { get; set; }

        public SourceRepositoryResolution Resolve() =>
            Throw ? throw new InvalidOperationException("resolver broke at C:\\somewhere") : Result;
    }

    private sealed class FakeMeasurer : IExperimentMeasurer
    {
        private readonly object _lock = new();
        private readonly List<(string ExperimentId, ExperimentSide Side)> _calls = [];

        public Func<ExperimentRecord, ExperimentSide, CancellationToken, Task<ExperimentMeasurement>> OnMeasure { get; set; } =
            (_, _, _) => Task.FromResult(Healthy(1));

        public IReadOnlyList<(string ExperimentId, ExperimentSide Side)> Calls
        {
            get
            {
                lock (_lock)
                {
                    return [.. _calls];
                }
            }
        }

        public Task<ExperimentMeasurement> MeasureAsync(ExperimentRecord experiment, ExperimentSide side, CancellationToken ct)
        {
            lock (_lock)
            {
                _calls.Add((experiment.Id, side));
            }

            return OnMeasure(experiment, side, ct);
        }
    }

    private sealed class ApiHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly string _token;

        public ApiHost(WebApplication app, Uri baseAddress, string token, SwitchGate gate, FixedResolver resolver, FakeMeasurer measurer)
        {
            _app = app;
            _token = token;
            Gate = gate;
            Resolver = resolver;
            Measurer = measurer;
            Client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public HttpClient Client { get; }

        public SwitchGate Gate { get; }

        public FixedResolver Resolver { get; }

        public FakeMeasurer Measurer { get; }

        public ICodingTaskStore Tasks => _app.Services.GetRequiredService<ICodingTaskStore>();

        public IExperimentStore Store => _app.Services.GetRequiredService<IExperimentStore>();

        public ExperimentService Service => _app.Services.GetRequiredService<ExperimentService>();

        public AuditLedger Audit => _app.Services.GetRequiredService<AuditLedger>();

        public AssistantEventBus Events => _app.Services.GetRequiredService<AssistantEventBus>();

        public HttpRequestMessage Request(HttpMethod method, string path, object? json = null, string? origin = "owner_command", bool bearer = true, string? rawBody = null)
        {
            var request = new HttpRequestMessage(method, path);
            if (bearer)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            }

            if (origin is not null)
            {
                request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
                request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            }

            if (rawBody is not null)
            {
                request.Content = new StringContent(rawBody, Encoding.UTF8, "application/json");
            }
            else if (json is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(json), Encoding.UTF8, "application/json");
            }

            return request;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            return await Client.SendAsync(request, cts.Token);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
