using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Api.Endpoints;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Tests.CodingTasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-003c step 11 (spec §6, §8 #5/#24): the <c>/v1/assistant/coding-tasks*</c> routes and the panel section, on an in-process
/// Kestrel host (ephemeral port, temp data root). The repository resolver, the platform probe, the gate and the process executor
/// are replaced by fakes, so no git repository is read, no Claude CLI is started and nothing outside the temp root is touched.
/// </summary>
[Trait("Category", "Slow")]
public sealed class CodingTasksEndpointTests : IDisposable
{
    private const string Route = "/v1/assistant/coding-tasks";
    private const string CanaryPrompt = "PROMPT-CANARY-7f3a refactor the parser please";
    private const string RepoId = "ryzhuk-assistant";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-codingtasks-api-" + Guid.NewGuid().ToString("n"));

    public CodingTasksEndpointTests()
    {
        Directory.CreateDirectory(_dataRoot);
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work"); // the default coding work root: a sibling of the data directory
    }

    // ------------------------------------------------------------------ authentication and origin

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Post_NoBearer_401(string? token)
    {
        await using var host = await StartAsync();
        var seeded = Seed(host, CodingTaskStatus.Quarantined);
        var requests = new[]
        {
            (HttpMethod.Post, Route, (object?)new { prompt = CanaryPrompt }),
            (HttpMethod.Get, Route, null),
            (HttpMethod.Get, Route + "/" + seeded.Id, null),
            (HttpMethod.Get, Route + "/" + seeded.Id + "/patch", null),
            (HttpMethod.Post, Route + "/" + seeded.Id + "/cancel", null),
            (HttpMethod.Post, Route + "/" + seeded.Id + "/promote", null),
            (HttpMethod.Post, Route + "/" + seeded.Id + "/discard", null),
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

        Assert.Equal(CodingTaskStatus.Quarantined, host.Store.Get(seeded.Id)!.Status);
        Assert.Single(host.Store.List(100));
    }

    [Theory]
    [InlineData("self_initiative")]
    [InlineData("untrusted_content")]
    public async Task Post_NonOwnerOrigin_403(string origin)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt }, origin: origin));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.Store.List(100));
        Assert.Empty(host.Executor.Calls);
    }

    [Fact]
    public async Task Post_MissingOriginHeader_400_NothingCreated()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt }, origin: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.Store.List(100));
    }

    [Theory]
    [InlineData("cancel", "self_initiative")]
    [InlineData("cancel", "untrusted_content")]
    [InlineData("promote", "self_initiative")]
    [InlineData("promote", "untrusted_content")]
    [InlineData("discard", "self_initiative")]
    [InlineData("discard", "untrusted_content")]
    public async Task Cancel_Promote_Discard_NonOwnerOrigin_403(string action, string origin)
    {
        await using var host = await StartAsync();
        var task = Seed(host, CodingTaskStatus.Quarantined);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{task.Id}/{action}", origin: origin));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var after = host.Store.Get(task.Id)!;
        Assert.Equal(CodingTaskStatus.Quarantined, after.Status);
        Assert.Null(after.PromotionApprovalId);
        Assert.Empty(host.Approvals.ListPending());
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("promote")]
    [InlineData("discard")]
    public async Task Mutating_NonOwnerOrigin_403_EvenForUnknownTask(string action)
    {
        await using var host = await StartAsync();

        // The origin is checked before the id is looked up: a non-owner learns nothing about which tasks exist.
        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/ct-000000000000/{action}", origin: "untrusted_content"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ------------------------------------------------------------------ submit

    [Fact]
    public async Task Post_Valid_202_PendingApproval_DefaultAllowBuildTestFalse()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt }));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var document = JsonDocument.Parse(body);
        var task = document.RootElement.GetProperty("task");
        Assert.Equal("pending_approval", task.GetProperty("status").GetString());
        Assert.False(task.GetProperty("limits").GetProperty("allow_build_test").GetBoolean());
        var approvalId = document.RootElement.GetProperty("approval_id").GetString();
        Assert.False(string.IsNullOrWhiteSpace(approvalId));
        Assert.Equal(approvalId, task.GetProperty("run_approval_id").GetString());

        var stored = host.Store.Get(task.GetProperty("id").GetString()!)!;
        Assert.Equal(CodingTaskStatus.PendingApproval, stored.Status);
        Assert.False(stored.Limits.AllowBuildTest);
        Assert.Equal(approvalId, Assert.Single(host.Approvals.ListPending()).Id);
        Assert.Empty(host.Executor.Calls);
        Assert.DoesNotContain(CanaryPrompt, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Post_WithEarlierFailuresInTheRepository_ExposesThemAsPriorFailures_NewestFirst()
    {
        await using var host = await StartAsync();
        host.FailureMemory.Record(new FailureMemoryInput(FailureMemorySources.CodingTask, "ct-aaaaaaaaaaaa", RepoId, "claude_code", "check_failed", "A check did not pass.", false));
        host.FailureMemory.Record(new FailureMemoryInput(FailureMemorySources.CodingTask, "ct-bbbbbbbbbbbb", RepoId, "claude_code", "task_timeout", "Out of time.", true));
        host.FailureMemory.Record(new FailureMemoryInput(FailureMemorySources.CodingTask, "ct-cccccccccccc", "another-repository", "claude_code", "task_failed", "Elsewhere.", false));

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt }));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var id = document.RootElement.GetProperty("task").GetProperty("id").GetString()!;

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var prior = document.RootElement.GetProperty("task").GetProperty("prior_failures").EnumerateArray().ToArray();
        Assert.Equal(["task_timeout", "check_failed"], prior.Select(p => p.GetProperty("code").GetString()));
        foreach (var name in new[] { "code", "message", "attempts", "status", "last_seen" })
        {
            Assert.True(prior[0].TryGetProperty(name, out _), $"missing {name}");
        }

        using var detail = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));
        using var detailDocument = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
        Assert.Equal(2, detailDocument.RootElement.GetProperty("task").GetProperty("prior_failures").GetArrayLength());
        using var list = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        Assert.Contains("\"prior_failures\"", await list.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Post_WithoutEarlierFailures_PriorFailuresIsAnEmptyArray()
    {
        await using var host = await StartAsync();
        host.FailureMemory.Record(new FailureMemoryInput(FailureMemorySources.CodingTask, "ct-cccccccccccc", "another-repository", "claude_code", "task_failed", "Elsewhere.", false));

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt }));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var prior = document.RootElement.GetProperty("task").GetProperty("prior_failures");
        Assert.Equal(JsonValueKind.Array, prior.ValueKind);
        Assert.Equal(0, prior.GetArrayLength());
    }

    [Fact]
    public async Task Submit_ThenApproveViaApprovalsRoute_TaskIsQueued()
    {
        await using var host = await StartAsync();
        using var created = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt }));
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = createdDocument.RootElement.GetProperty("task").GetProperty("id").GetString()!;
        var approvalId = createdDocument.RootElement.GetProperty("approval_id").GetString()!;

        using var approve = await host.SendAsync(host.Request(HttpMethod.Post, $"/v1/assistant/approvals/{approvalId}/approve"));

        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        Assert.Equal(CodingTaskStatus.Queued, host.Store.Get(id)!.Status);
        using var detail = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));
        using var detailDocument = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
        Assert.Equal("queued", detailDocument.RootElement.GetProperty("task").GetProperty("status").GetString());
        Assert.Empty(host.Approvals.ListPending());
    }

    [Fact]
    public async Task Post_AllowBuildTestTrue_IsStoredAndHashed()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt, allow_build_test = true }));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.True(document.RootElement.GetProperty("task").GetProperty("limits").GetProperty("allow_build_test").GetBoolean());
        var stored = host.Store.Get(document.RootElement.GetProperty("task").GetProperty("id").GetString()!)!;
        Assert.True(stored.Limits.AllowBuildTest);
        Assert.True(stored.HasConsistentResourceHash());
    }

    [Theory]
    [InlineData("""{"prompt":""}""", "prompt_length_out_of_range")]
    [InlineData("""{"prompt":"   "}""", "prompt_length_out_of_range")]
    [InlineData("""{}""", "prompt_length_out_of_range")]
    [InlineData("""{"prompt":null}""", "prompt_length_out_of_range")]
    [InlineData("""{"prompt":"a\ud800b"}""", "prompt_invalid_text")]
    [InlineData("""{"prompt":"a\udc00b"}""", "prompt_invalid_text")]
    [InlineData("""{"prompt":"ok","allow_build_test":"yes"}""", "invalid_json")]
    [InlineData("""{"prompt":42}""", "invalid_json")]
    [InlineData("""{"prompt":"ok","allowed_paths":["C:/x"]}""", "paths_invalid")]
    [InlineData("""{"prompt":"ok","allowed_paths":["../x"]}""", "paths_invalid")]
    [InlineData("""{"prompt":"ok","forbidden_paths":["a//b"]}""", "paths_invalid")]
    [InlineData("""{"prompt":"ok","forbidden_paths":["/etc"]}""", "paths_invalid")]
    [InlineData("""{"prompt":"ok","allowed_paths":["docs/**",""]}""", "paths_invalid")]
    [InlineData("""{"prompt":"ok","allowed_paths":["a\ud800b"]}""", "paths_invalid")]
    [InlineData("""{"prompt":"ok","allowed_paths":"docs"}""", "invalid_json")]
    [InlineData("""{"prompt":"ok","forbidden_paths":[1]}""", "invalid_json")]
    [InlineData("""{"prompt":"ok","forbidden_paths":{"a":"b"}}""", "invalid_json")]
    [InlineData("""{"prompt":"ok","required_checks":"unit-tests"}""", "invalid_json")]
    [InlineData("""{"prompt":"ok","required_checks":[1]}""", "invalid_json")]
    [InlineData("""{"prompt":"ok","required_checks":["Bad Id"]}""", "required_checks_invalid")]
    [InlineData("""{"prompt":"ok","required_checks":["a b"]}""", "required_checks_invalid")]
    [InlineData("""{"prompt":"ok","required_checks":["a","a"]}""", "required_checks_invalid")]
    [InlineData("""{"prompt":"ok","required_checks":["a\ud800b"]}""", "required_checks_invalid")]
    [InlineData("""{"prompt":"ok","required_checks":["no-such-check"]}""", "check_unknown")]
    [InlineData("""{"prompt":"ok","work_order_id":"bad id"}""", "work_order_id_invalid")]
    [InlineData("""{"prompt":"ok","work_order_id":""}""", "work_order_id_invalid")]
    [InlineData("""{"prompt":"ok","work_order_id":"../x"}""", "work_order_id_invalid")]
    [InlineData("""{"prompt":"ok","work_order_id":"a\ud800b"}""", "work_order_id_invalid")]
    [InlineData("""{"prompt":"ok","work_order_id":7}""", "invalid_json")]
    [InlineData("""{"prompt":"ok","work_order_id":["wo-1"]}""", "invalid_json")]
    [InlineData("""["not","an","object"]""", "invalid_json")]
    [InlineData("""{"prompt": """, "invalid_json")]
    [InlineData("", "invalid_json")]
    public async Task Post_InvalidBody_400_NothingCreated(string rawBody, string expectedCode)
    {
        await using var host = await StartAsync();
        using var request = host.Request(HttpMethod.Post, Route);
        request.Content = new StringContent(rawBody, Encoding.UTF8, "application/json");

        using var response = await host.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(expectedCode, document.RootElement.GetProperty("code").GetString());
        Assert.Empty(host.Store.List(100));
        Assert.Empty(host.Approvals.ListPending());
    }

    [Fact]
    public async Task Post_InvalidWorkOrderId_ErrorDoesNotEchoTheValue()
    {
        await using var host = await StartAsync();
        using var request = host.Request(HttpMethod.Post, Route);
        request.Content = new StringContent("""{"prompt":"ok","work_order_id":"secret-canary-id with spaces"}""", Encoding.UTF8, "application/json");

        using var response = await host.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("secret-canary-id", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Post_InvalidPath_ErrorDoesNotEchoTheValue()
    {
        await using var host = await StartAsync();
        using var request = host.Request(HttpMethod.Post, Route);
        request.Content = new StringContent("""{"prompt":"ok","allowed_paths":["../secret-canary-path"]}""", Encoding.UTF8, "application/json");

        using var response = await host.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("secret-canary-path", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Post_UnknownCheck_ErrorDoesNotEchoTheId()
    {
        await using var host = await StartAsync();
        using var request = host.Request(HttpMethod.Post, Route);
        request.Content = new StringContent("""{"prompt":"ok","required_checks":["secret-canary-check"]}""", Encoding.UTF8, "application/json");

        using var response = await host.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("secret-canary-check", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Post_PathLists_AreStoredHashedAndShownInTheDetail()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(
            HttpMethod.Post, Route, new { prompt = CanaryPrompt, allowed_paths = new[] { "docs/**", "README.md" }, forbidden_paths = new[] { "docs/private" } }));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var id = document.RootElement.GetProperty("task").GetProperty("id").GetString()!;
        var stored = host.Store.Get(id)!;
        Assert.Equal(["docs/**", "README.md"], stored.AllowedPaths);
        Assert.Equal(["docs/private"], stored.ForbiddenPaths);
        Assert.True(stored.HasConsistentResourceHash());

        using var detail = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));
        using var detailDocument = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
        var task = detailDocument.RootElement.GetProperty("task");
        Assert.Equal(["docs/**", "README.md"], task.GetProperty("allowed_paths").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["docs/private"], task.GetProperty("forbidden_paths").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Post_NoPathLists_AreNotSet_NotEmpty()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt, allowed_paths = (string[]?)null }));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var stored = host.Store.Get(document.RootElement.GetProperty("task").GetProperty("id").GetString()!)!;
        Assert.Null(stored.AllowedPaths);
        Assert.Null(stored.ForbiddenPaths);
    }

    [Fact]
    public async Task Post_EmptyAllowedList_IsKeptAsEmpty_NothingAllowed()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt, allowed_paths = Array.Empty<string>() }));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var stored = host.Store.Get(document.RootElement.GetProperty("task").GetProperty("id").GetString()!)!;
        Assert.NotNull(stored.AllowedPaths);
        Assert.Empty(stored.AllowedPaths);
        Assert.Null(stored.ForbiddenPaths);
    }

    [Fact]
    public async Task Post_PromptOverLimit_400()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = new string('x', CodingAgentTaskRequestValidator.MaxPromptCharacters + 1) }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.Store.List(100));
    }

    [Fact]
    public async Task Post_OversizedBody_413_NothingCreated()
    {
        await using var host = await StartAsync();
        using var request = host.Request(HttpMethod.Post, Route);
        request.Content = new StringContent("{\"prompt\":\"" + new string('x', 2 * 1024 * 1024) + "\"}", Encoding.UTF8, "application/json");

        using var response = await host.SendAsync(request);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(host.Store.List(100));
    }

    [Fact]
    public async Task Post_QueueFull_429()
    {
        await using var host = await StartAsync();
        for (var i = 0; i < 5; i++)
        {
            using var ok = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt + i }));
            Assert.Equal(HttpStatusCode.Accepted, ok.StatusCode);
        }

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt + "6" }));

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("queue_full", document.RootElement.GetProperty("error").GetString());
        Assert.Equal(5, host.Store.List(100).Count);
    }

    [Fact]
    public async Task Post_GateClosed_409_EmergencyStopActive()
    {
        await using var host = await StartAsync();
        host.Gate.Closed = "emergency_stop_active";

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("emergency_stop_active", document.RootElement.GetProperty("code").GetString());
        Assert.Empty(host.Store.List(100));
    }

    [Fact]
    public async Task Post_Paused_409_AssistantPaused()
    {
        await using var host = await StartAsync();
        host.Gate.Closed = "assistant_paused";

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("assistant_paused", document.RootElement.GetProperty("error").GetString());
        Assert.Equal("assistant_paused", document.RootElement.GetProperty("code").GetString());
        Assert.Empty(host.Store.List(100));
    }

    [Fact]
    public async Task Post_PlatformUnsupported_409()
    {
        await using var host = await StartAsync(platformSupported: false);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("platform_unsupported", document.RootElement.GetProperty("code").GetString());
        Assert.Empty(host.Store.List(100));
    }

    [Fact]
    public async Task Post_SourceRepositoryNotSelf_409()
    {
        await using var host = await StartAsync();
        host.Resolver.Result = SourceRepositoryResolution.Fail("repository_not_self");

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty(host.Store.List(100));
    }

    // ------------------------------------------------------------------ read views

    [Fact]
    public async Task List_DoesNotIncludeFullPrompt()
    {
        await using var host = await StartAsync();
        using var created = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt }));
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = createdDocument.RootElement.GetProperty("task").GetProperty("id").GetString()!;

        using var list = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        var listBody = await list.Content.ReadAsStringAsync();
        using var detail = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));
        var detailBody = await detail.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        foreach (var body in new[] { listBody, detailBody, await created.Content.ReadAsStringAsync() })
        {
            Assert.DoesNotContain("PROMPT-CANARY", body, StringComparison.Ordinal);
            Assert.DoesNotContain("parser", body, StringComparison.Ordinal);
            Assert.DoesNotContain("\"prompt\"", body, StringComparison.Ordinal);
        }

        using var listDocument = JsonDocument.Parse(listBody);
        var item = Assert.Single(listDocument.RootElement.EnumerateArray());
        Assert.Equal(id, item.GetProperty("id").GetString());
        Assert.Equal(CanaryPrompt.Length, item.GetProperty("prompt_length").GetInt32());
    }

    [Fact]
    public async Task List_IsCappedAtFiftyNewestFirst()
    {
        await using var host = await StartAsync();
        var origin = DateTimeOffset.UtcNow.AddHours(-1);
        var seeded = new List<string>();
        for (var i = 0; i < 52; i++)
        {
            // Strictly increasing creation times keep the expected order independent of the id tie-break.
            seeded.Add(Seed(host, CodingTaskStatus.Failed, createdAt: origin.AddSeconds(i)).Id);
        }

        using var list = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        using var document = JsonDocument.Parse(await list.Content.ReadAsStringAsync());

        Assert.Equal(50, document.RootElement.GetArrayLength());
        var ids = document.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
        Assert.Equal(seeded[^1], ids[0]);
        Assert.Equal(seeded[2], ids[^1]);
        Assert.Equal(Enumerable.Reverse(seeded).Take(50), ids);
    }

    [Fact]
    public async Task Status_SerializedAsString()
    {
        await using var host = await StartAsync();
        var quarantined = Seed(host, CodingTaskStatus.Quarantined);
        var timedOut = Seed(host, CodingTaskStatus.TimedOut);

        using var list = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        using var listDocument = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        using var detail = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{timedOut.Id}"));
        using var detailDocument = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());

        var statuses = listDocument.RootElement.EnumerateArray().ToDictionary(
            e => e.GetProperty("id").GetString()!, e => e.GetProperty("status"));
        Assert.All(statuses.Values, s => Assert.Equal(JsonValueKind.String, s.ValueKind));
        Assert.Equal("quarantined", statuses[quarantined.Id].GetString());
        Assert.Equal("timed_out", statuses[timedOut.Id].GetString());
        var detailTask = detailDocument.RootElement.GetProperty("task");
        Assert.Equal("timed_out", detailTask.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.String, detailTask.GetProperty("provider").ValueKind);
        Assert.Equal("claude_code", detailTask.GetProperty("provider").GetString());
    }

    [Fact]
    public async Task Detail_Unknown_404_AndMalformedIdIs404()
    {
        await using var host = await StartAsync();

        foreach (var id in new[] { "ct-000000000000", "ct-ZZZZZZZZZZZZ", "not-an-id", "..%2F..%2Fx" })
        {
            using var detail = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));
            using var patch = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}/patch"));
            Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, patch.StatusCode);
        }
    }

    [Fact]
    public async Task Detail_ShowsExcerptFlagsAndTripwireFindings()
    {
        await using var host = await StartAsync();
        var task = Seed(host, CodingTaskStatus.Quarantined, resultExcerpt: "excerpt <b>text</b>", flags: ["ci_workflow"], promotionBlocked: true,
            tripwireFindings: "settings_changed");

        using var detail = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{task.Id}"));
        using var document = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());

        var body = document.RootElement.GetProperty("task");
        Assert.Equal("excerpt <b>text</b>", body.GetProperty("result_excerpt").GetString());
        Assert.Equal("ci_workflow", Assert.Single(body.GetProperty("sensitive_flags").EnumerateArray()).GetString());
        Assert.True(body.GetProperty("promotion_blocked").GetBoolean());
        Assert.Equal("settings_changed", body.GetProperty("tripwire_findings").GetString());
    }

    // ------------------------------------------------------------------ patch

    [Theory]
    [InlineData(CodingTaskStatus.PendingApproval)]
    [InlineData(CodingTaskStatus.Queued)]
    [InlineData(CodingTaskStatus.Running)]
    [InlineData(CodingTaskStatus.Collecting)]
    [InlineData(CodingTaskStatus.Failed)]
    [InlineData(CodingTaskStatus.Discarded)]
    public async Task Patch_NotReady_409(CodingTaskStatus status)
    {
        await using var host = await StartAsync();
        var task = Seed(host, status);

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{task.Id}/patch"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("invalid_state", document.RootElement.GetProperty("error").GetString());
        Assert.Equal("patch_not_ready", document.RootElement.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(CodingTaskStatus.Quarantined)]
    [InlineData(CodingTaskStatus.PromotionPending)]
    [InlineData(CodingTaskStatus.Adopted)]
    public async Task Patch_Ready_TextPlainNosniff(CodingTaskStatus status)
    {
        await using var host = await StartAsync();
        var patch = "diff --git a/x.html b/x.html\n+<script>alert('xss')</script>\n+café\n";
        var task = Seed(host, status, patch: patch);

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{task.Id}/patch"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType.CharSet);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal(Encoding.UTF8.GetBytes(patch), await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Patch_FileChangedSinceCollection_409_NotServed()
    {
        await using var host = await StartAsync();
        var task = Seed(host, CodingTaskStatus.Quarantined, patch: "original patch\n");
        File.WriteAllText(Path.Combine(host.Paths.TaskRoot(task.Id), "result.patch"), "swapped patch\n");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{task.Id}/patch"));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.DoesNotContain("swapped", body, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(body);
        Assert.Equal("patch_tampered", document.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Patch_FileMissing_409()
    {
        await using var host = await StartAsync();
        var task = Seed(host, CodingTaskStatus.Quarantined, patch: "a patch\n");
        File.Delete(Path.Combine(host.Paths.TaskRoot(task.Id), "result.patch"));

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{task.Id}/patch"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("patch_missing", document.RootElement.GetProperty("code").GetString());
    }

    [SkippableTheory]
    [InlineData(CodingTaskStatus.Quarantined, "coding-tasks")]
    [InlineData(CodingTaskStatus.Adopted, "quarantine")]
    public async Task Patch_ParentDirectoryIsLinked_409_NotServed(CodingTaskStatus status, string linkedTopLevel)
    {
        await using var host = await StartAsync();
        var task = Seed(host, status, patch: "linked patch\n");
        // The clones' parent lives in the coding work root, the quarantine's parent in the data directory.
        var topLevel = linkedTopLevel == "coding-tasks" ? host.Paths.Root : Path.Combine(_dataRoot, linkedTopLevel);
        var relocated = Path.Combine(Path.GetTempPath(), "ryzhuk-ct-relocated-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.Move(topLevel, relocated);
            Skip.IfNot(RepositorySelfInspectionTests.TryCreateDirectoryLink(topLevel, relocated), "directory links cannot be created in this environment");

            using var response = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{task.Id}/patch"));
            var body = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.DoesNotContain("linked patch", body, StringComparison.Ordinal);
            using var document = JsonDocument.Parse(body);
            Assert.Equal("patch_missing", document.RootElement.GetProperty("code").GetString());
        }
        finally
        {
            // Remove the link itself (never its target through it), then the relocated tree.
            try { Directory.Delete(topLevel, recursive: false); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            try { Directory.Delete(relocated, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    // ------------------------------------------------------------------ cancel, promote, discard

    [Fact]
    public async Task Cancel_PendingApproval_200_Cancelled_ApprovalClosed()
    {
        await using var host = await StartAsync();
        using var created = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt }));
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = createdDocument.RootElement.GetProperty("task").GetProperty("id").GetString()!;

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/cancel"));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("cancelled", document.RootElement.GetProperty("task").GetProperty("status").GetString());
        Assert.Equal("cancelled_by_owner", document.RootElement.GetProperty("task").GetProperty("error_code").GetString());
        Assert.Empty(host.Approvals.ListPending());
    }

    [Fact]
    public async Task Cancel_Unknown_404_Terminal_409InvalidState()
    {
        await using var host = await StartAsync();
        var done = Seed(host, CodingTaskStatus.Failed);

        using var unknown = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/ct-000000000000/cancel"));
        using var terminal = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{done.Id}/cancel"));

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, terminal.StatusCode);
        using var document = JsonDocument.Parse(await terminal.Content.ReadAsStringAsync());
        Assert.Equal("invalid_state", document.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Promote_Quarantined_202_CreatesPromotionApproval()
    {
        await using var host = await StartAsync();
        var task = Seed(host, CodingTaskStatus.Quarantined, patch: "diff --git a/a b/a\n+x\n");

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{task.Id}/promote"));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("promotion_pending", document.RootElement.GetProperty("task").GetProperty("status").GetString());
        var approvalId = document.RootElement.GetProperty("approval_id").GetString();
        Assert.Equal(approvalId, Assert.Single(host.Approvals.ListPending()).Id);
        Assert.Equal(approvalId, document.RootElement.GetProperty("task").GetProperty("promotion_approval_id").GetString());
    }

    [Fact]
    public async Task Promote_Unknown_404()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/ct-000000000000/promote"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Promote_NotQuarantined_409InvalidState_KeepsSpecificCode()
    {
        await using var host = await StartAsync();
        var task = Seed(host, CodingTaskStatus.Failed);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{task.Id}/promote"));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("invalid_state", document.RootElement.GetProperty("error").GetString());
        Assert.Equal("not_quarantined", document.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Promote_Blocked_409InvalidState_KeepsSpecificCode()
    {
        await using var host = await StartAsync();
        var task = Seed(host, CodingTaskStatus.Quarantined, patch: "diff\n+x\n", promotionBlocked: true);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{task.Id}/promote"));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("invalid_state", document.RootElement.GetProperty("error").GetString());
        Assert.Equal("promotion_blocked", document.RootElement.GetProperty("code").GetString());
        Assert.Empty(host.Approvals.ListPending());
    }

    [Fact]
    public async Task Promote_Paused_409_AssistantPaused()
    {
        await using var host = await StartAsync();
        var task = Seed(host, CodingTaskStatus.Quarantined, patch: "diff --git a/a b/a\n+x\n");
        host.Gate.Closed = "assistant_paused";

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{task.Id}/promote"));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("assistant_paused", document.RootElement.GetProperty("code").GetString());
        Assert.Empty(host.Approvals.ListPending());
        Assert.Equal(CodingTaskStatus.Quarantined, host.Store.Get(task.Id)!.Status);
    }

    [Fact]
    public async Task Promote_GateClosed_409_EmergencyStopActive()
    {
        await using var host = await StartAsync();
        var task = Seed(host, CodingTaskStatus.Quarantined, patch: "diff --git a/a b/a\n+x\n");
        host.Gate.Closed = "emergency_stop_active";

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{task.Id}/promote"));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("emergency_stop_active", document.RootElement.GetProperty("error").GetString());
        Assert.Equal("emergency_stop_active", document.RootElement.GetProperty("code").GetString());
        Assert.Empty(host.Approvals.ListPending());
        Assert.Equal(CodingTaskStatus.Quarantined, host.Store.Get(task.Id)!.Status);
    }

    [Fact]
    public async Task Discard_Quarantined_200_Discarded_FilesRemoved()
    {
        await using var host = await StartAsync();
        var task = Seed(host, CodingTaskStatus.Quarantined, patch: "diff\n+x\n");

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{task.Id}/discard"));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("discarded", document.RootElement.GetProperty("task").GetProperty("status").GetString());
        Assert.False(Directory.Exists(host.Paths.TaskRoot(task.Id)));
    }

    [Fact]
    public async Task Discard_Unknown_404_NotQuarantined_409()
    {
        await using var host = await StartAsync();
        var running = Seed(host, CodingTaskStatus.Running);

        using var unknown = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/ct-000000000000/discard"));
        using var conflict = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{running.Id}/discard"));
        using var document = JsonDocument.Parse(await conflict.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("invalid_state", document.RootElement.GetProperty("error").GetString());
        Assert.Equal("not_quarantined", document.RootElement.GetProperty("code").GetString());
    }

    // ------------------------------------------------------------------ error mapping (one place)

    public static TheoryData<string, int, string> ExpectedMapping => new()
    {
        // Request validation (CodingAgentTaskRequestValidator) and body parsing: the caller's input is wrong.
        { "request_missing", 400, "bad_request" },
        { "task_id_invalid", 400, "bad_request" },
        { "working_directory_must_be_absolute", 400, "bad_request" },
        { "prompt_length_out_of_range", 400, "bad_request" },
        { "prompt_invalid_text", 400, "bad_request" },
        { "timeout_out_of_range", 400, "bad_request" },
        { "output_limit_out_of_range", 400, "bad_request" },
        { "task_mode_unsupported", 400, "bad_request" },
        { "invalid_json", 400, "bad_request" },
        { "paths_invalid", 400, "bad_request" },
        { "required_checks_invalid", 400, "bad_request" },
        { "work_order_id_invalid", 400, "bad_request" },
        { "check_unknown", 400, "bad_request" },
        { "check_not_sandboxed", 400, "bad_request" },
        { "check_not_literal", 400, "bad_request" },
        { "payload_too_large", 413, "payload_too_large" },
        // Capacity.
        { "queue_full", 429, "queue_full" },
        // The host cannot take work right now.
        { "emergency_stop_active", 409, "emergency_stop_active" },
        { "assistant_not_running", 409, "assistant_not_running" },
        { "assistant_paused", 409, "assistant_paused" },
        { "platform_unsupported", 409, "platform_unsupported" },
        { "repository_not_self", 409, "repository_not_self" },
        { "source_repository_invalid", 409, "source_repository_invalid" },
        // The task is in the wrong state for the operation.
        { "not_quarantined", 409, "invalid_state" },
        { "promotion_blocked", 409, "invalid_state" },
        { "patch_empty", 409, "invalid_state" },
        { "patch_missing", 409, "invalid_state" },
        { "patch_tampered", 409, "invalid_state" },
        { "patch_not_ready", 409, "invalid_state" },
        { "not_cancellable", 409, "invalid_state" },
        { "invalid_state", 409, "invalid_state" },
        // TASK-011b: the local merge.
        { "not_adopted", 409, "invalid_state" },
        { "merge_not_allowed", 409, "invalid_state" },
        { "merge_target_invalid", 400, "merge_target_invalid" },
        { "merge_target_checked_out", 409, "merge_target_checked_out" },
        { "merge_source_moved", 409, "merge_source_moved" },
        { "merge_conflict", 409, "merge_conflict" },
        { "merge_driver_configured", 409, "merge_driver_configured" },
        { "merge_failed", 500, "internal_error" },
        // Unknown task.
        { "task_not_found", 404, "not_found" },
    };

    [Theory]
    [MemberData(nameof(ExpectedMapping))]
    public void ErrorMapping_EveryCode_MapsToItsStatus(string code, int status, string error)
    {
        Assert.True(CodingTaskHttpErrors.TryGet(code, out var mapped));
        Assert.Equal(status, mapped.StatusCode);
        Assert.Equal(error, mapped.Error);
    }

    [Fact]
    public void ErrorMapping_UnknownCode_IsServerError_NotSilentlyClientError()
    {
        Assert.False(CodingTaskHttpErrors.TryGet("brand_new_code", out _));
        Assert.Equal(500, CodingTaskHttpErrors.Resolve("brand_new_code").StatusCode);
        Assert.Equal(500, CodingTaskHttpErrors.Resolve(null).StatusCode);
    }

    [Fact]
    public void ErrorMapping_EveryCoreErrorCode_IsMappedOrExplicitlyTaskOnly()
    {
        // Codes a task can only END with (stored in ErrorCode and shown by the panel): they never answer a request.
        var taskOutcomeOnly = new HashSet<string>(StringComparer.Ordinal)
        {
            "assistant_stop", "cancelled_by_owner", "host_shutdown", "cancelled", "host_restarted", "host_tamper_suspected",
            "hash_changed", "task_root_unsafe", "audit_unavailable", "approval_expired", "timeout", "process_start_failed",
            "agent_output_unparseable", "agent_reported_error", "runner_failed", "operation_aborted", "approved_task_required", "patch_paths_violation",
            "check_not_passed",
            // TASK-011a: outcomes of the branch commit during an approved promotion, surfaced through the approval flow.
            "branch_exists", "base_missing", "repository_unavailable", "commit_tree_mismatch", "commit_failed",
            // TASK-011b: outcomes of the approved merge, surfaced through the approval flow and stored in the merge error.
            "merge_target_moved", "merge_tree_changed", "merge_denied",
            // PERMREAL1F: the git_commit permission refused the ref move of an approved promotion or merge (stored on the task, never answers a request).
            "git_commit_denied",
        };

        var serviceCodes = StringConstants(typeof(CodingTaskService).Assembly.GetType("Ryzhuk.Assistant.Core.CodingAgents.Tasks.CodingTaskErrors")!);
        var validatorCodes = StringConstants(typeof(CodingAgentTaskRequestValidator));

        Assert.NotEmpty(serviceCodes);
        Assert.NotEmpty(validatorCodes);
        foreach (var code in serviceCodes.Concat(validatorCodes))
        {
            Assert.True(
                CodingTaskHttpErrors.TryGet(code, out _) || taskOutcomeOnly.Contains(code),
                $"Error code '{code}' is neither mapped to an HTTP status nor listed as a task-outcome-only code.");
        }

        // Every validator code answers a request, so none may hide in the task-outcome-only list.
        Assert.All(validatorCodes, code => Assert.True(CodingTaskHttpErrors.TryGet(code, out var mapped) && mapped.StatusCode == 400, $"Validator code '{code}' must map to 400."));

        // Reverse direction: the allow-list must not go stale. Each entry is a real service code that is not mapped to HTTP.
        foreach (var code in taskOutcomeOnly)
        {
            Assert.Contains(code, serviceCodes);
            Assert.False(CodingTaskHttpErrors.TryGet(code, out _), $"Task-outcome-only code '{code}' is also mapped; remove it from the allow-list.");
        }
    }

    private static List<string> StringConstants(Type type) => type
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.IsLiteral && f.FieldType == typeof(string))
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToList();

    // ------------------------------------------------------------------ events

    [Fact]
    public async Task Event_CarriesOnlyIdStatusError()
    {
        await using var host = await StartAsync();
        using var created = await host.SendAsync(host.Request(HttpMethod.Post, Route, new { prompt = CanaryPrompt }));
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = createdDocument.RootElement.GetProperty("task").GetProperty("id").GetString()!;
        using var cancelled = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/cancel"));
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);

        var changes = host.Events.GetRecent(2000).Where(e => e.Type == CodingTaskNotifier.EventType).ToList();

        Assert.True(changes.Count >= 2);
        var allowed = new HashSet<string>(["id", "status", "error_code"], StringComparer.Ordinal);
        foreach (var change in changes)
        {
            var json = JsonSerializer.Serialize(change.Data, RyzhukJson.Options);
            using var data = JsonDocument.Parse(json);
            var names = data.RootElement.EnumerateObject().Select(p => p.Name).ToList();
            Assert.All(names, n => Assert.Contains(n, allowed));
            Assert.Contains("id", names);
            Assert.Contains("status", names);
            Assert.DoesNotContain("PROMPT-CANARY", JsonSerializer.Serialize(change, RyzhukJson.Options), StringComparison.Ordinal);
        }

        using var last = JsonDocument.Parse(JsonSerializer.Serialize(changes[^1].Data, RyzhukJson.Options));
        Assert.Equal("cancelled", last.RootElement.GetProperty("status").GetString());
        Assert.Equal("cancelled_by_owner", last.RootElement.GetProperty("error_code").GetString());
    }

    // ------------------------------------------------------------------ panel

    [Fact]
    public void Panel_ContainsSectionAndUsesTextContent_NoInnerHtmlInCodingTasksScript()
    {
        var script = CodingTasksPanel.Script;

        Assert.Contains("textContent", script, StringComparison.Ordinal);
        // Markup sinks, code evaluation and attribute/URL assignment: none has a legitimate use in this script, so there is
        // no allow-list. Task data only ever reaches the DOM through createElement + textContent.
        var forbiddenIgnoringCase = new[]
        {
            "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "srcdoc",
            "createContextualFragment", "DOMParser", ".href=", ".src=", "setAttribute(", "onerror",
        };
        foreach (var forbidden in forbiddenIgnoringCase)
        {
            Assert.DoesNotContain(forbidden, script, StringComparison.OrdinalIgnoreCase);
        }

        // The Function constructor is case-sensitive: the lowercase `function(` keyword is fine.
        Assert.DoesNotContain("Function(", script, StringComparison.Ordinal);
        Assert.DoesNotContain(".href =", script, StringComparison.Ordinal);
        Assert.DoesNotContain(".src =", script, StringComparison.Ordinal);

        // Neither the section markup nor the stylesheet may carry script-capable content.
        Assert.Contains("id=\"codingtasks\"", CodingTasksPanel.SectionHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", CodingTasksPanel.SectionHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick", CodingTasksPanel.SectionHtml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Panel_ItalianLabelsPresent()
    {
        var panel = CodingTasksPanel.SectionHtml + CodingTasksPanel.Script;
        var labels = new[]
        {
            "Compiti di programmazione approvati",
            "Invia per approvazione",
            "Approva esecuzione", "Nega", "Annulla", "Vedi patch", "Chiedi adozione", "Approva adozione", "Scarta",
            "I controlli (build e test) girano nel container, mai sull'host",
            "Possibile manomissione dell'host: adozione bloccata",
            "In attesa di approvazione", "Nulla è stato eseguito.",
            "In coda", "Approvato, parte appena il compito precedente finisce.",
            "Preparazione clone", "Copia isolata del repository in corso.",
            "In esecuzione", "Claude Code lavora nel clone; puoi annullarlo.",
            "Raccolta risultato", "Calcolo della patch.",
            "In quarantena", "La patch è pronta da rivedere; nulla è stato applicato.",
            "Promozione in attesa", "Serve la tua approvazione per preparare l'adozione.",
            "Patch pronta", "Applicala tu con il comando mostrato, poi esegui build e test.",
            "Negato", "Scaduto", "Nessuna esecuzione.",
            "Fallito", "Tempo scaduto", "Annullato", "Vedi il codice errore.",
            "Scartato", "Clone e patch rimossi.",
            // TASK-010: contract status, checks table and blocking reasons.
            "In attesa di approvazione", "Completato", "Fallito", "Annullato",
            "Check richiesti", "Superato", "Non superato", "Durata",
            "Adozione bloccata", "Check non superato: ", "Path fuori ambito: ", "Tripwire: ", "Motivo del fallimento: ",
        };

        foreach (var label in labels)
        {
            Assert.Contains(label, panel, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Panel_PriorFailures_AreShownInItalianThroughTextContentOnly()
    {
        var script = CodingTasksPanel.Script;

        // TASK-016: the earlier failures of the repository reach the DOM only as the text of a ctEl span (textContent).
        Assert.Contains("Fallimenti precedenti in questo repository: ", script, StringComparison.Ordinal);
        Assert.Contains("t.prior_failures", script, StringComparison.Ordinal);
        Assert.Contains("ctEl(\"span\",\"ct-note\",\"Fallimenti precedenti in questo repository: \"", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Panel_ResultRendering_SendsCheckIdsReasonsAndFailureThroughTextContentOnly()
    {
        var script = CodingTasksPanel.Script;

        // A check id, a finding or a failure message that contains "<script>" is plain text: every one of them reaches the DOM
        // through ctEl (createElement + textContent) and nothing builds markup from it.
        Assert.Contains("ctEl(\"td\",null,String(c.check_id))", script, StringComparison.Ordinal);
        Assert.Contains("ctEl(\"span\",\"ct-block\",w)", script, StringComparison.Ordinal);
        Assert.Contains("String(r.failure.message)", script, StringComparison.Ordinal);
        Assert.Contains("ctEl(\"span\",\"ct-contract\"", script, StringComparison.Ordinal);
        Assert.Contains("function ctEl(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined&&text!==null)e.textContent=text;return e;}", script, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", script, StringComparison.OrdinalIgnoreCase);

        // The checks table scrolls inside its own container, so a 390 px viewport never gets a horizontal page scroll.
        Assert.Contains("#codingtasks .ct-scroll{overflow-x:auto", CodingTasksPanel.Css, StringComparison.Ordinal);
        Assert.Contains("ctEl(\"div\",\"ct-scroll\")", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Panel_PageSplicesSectionScriptAndNav_NoPlaceholderLeft()
    {
        await using var host = await StartAsync();

        using var response = await host.Client.GetAsync("/assistant");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(CodingTasksPanel.SectionHtml, html, StringComparison.Ordinal);
        Assert.Contains(CodingTasksPanel.Script, html, StringComparison.Ordinal);
        Assert.Contains(CodingTasksPanel.Css, html, StringComparison.Ordinal);
        Assert.Equal("lavori", Panel.PanelHtml.LensOf(html, "codingtasks"));
        Assert.DoesNotContain("CODING_TASKS_", html, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ development result (TASK-010)

    [Fact]
    public async Task Get_Quarantined_ExposesTheDevelopmentResultWhoseHashesCanBeRecomputed()
    {
        await using var host = await StartAsync();
        const string findings = "check_not_passed:dotnet-test,path_not_allowed:secrets/key.pem";
        var patch = "diff --git a/src/a.cs b/src/a.cs\n+one\n";
        var checks = new[]
        {
            new CodingTaskCheckResult(
                "dotnet-test", "failed", 1, 4200, "Failed! 1 test <script>alert(1)</script>",
                new StructuredFailure { Code = "check_failed", Message = "The required check exited with a non-zero code." }),
            new CodingTaskCheckResult("lint", "passed", 0, 90, CodingTaskCheckRunner.OutputWithheld, null),
        };
        var (id, _) = Seed(
            host, CodingTaskStatus.Quarantined, patch: patch, promotionBlocked: true, tripwireFindings: findings,
            checks: checks, patchFiles: ["src/a.cs", "../outside.txt"]);

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));
        var body = await response.Content.ReadAsStringAsync();
        using var patchResponse = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}/patch"));
        var patchBytes = await patchResponse.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(body);
        var task = document.RootElement.GetProperty("task");
        Assert.Equal("quarantined", task.GetProperty("status").GetString());
        var result = task.GetProperty("result");
        Assert.Equal("awaiting_approval", result.GetProperty("status").GetString());
        Assert.Equal("awaiting_approval", task.GetProperty("contract_status").GetString());
        Assert.Equal(id, result.GetProperty("work_order_id").GetString());
        Assert.Equal("1.1", result.GetProperty("schema_version").GetString());
        Assert.Equal(["src/a.cs"], result.GetProperty("files_touched").EnumerateArray().Select(e => e.GetString()!).ToArray());

        // The document is a valid ryzhuk.development.result 1.1 on the wire (strict enums, snake_case).
        var parsed = JsonSerializer.Deserialize<DevelopmentResult>(result.GetRawText(), RyzhukJson.Options)!;
        Assert.Empty(parsed.Validate());

        var evidence = result.GetProperty("evidence").EnumerateArray().ToList();
        var diff = Assert.Single(evidence, e => e.GetProperty("kind").GetString() == "diff");
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(patchBytes)), diff.GetProperty("sha256").GetString());
        Assert.Equal(patchBytes.Length, diff.GetProperty("size_bytes").GetInt64());
        Assert.Equal($"coding-task:{id}/patch", diff.GetProperty("ref").GetString());

        var returnedChecks = task.GetProperty("checks").EnumerateArray().ToList();
        var testEvidence = evidence.Where(e => e.GetProperty("kind").GetString() == "test").ToList();
        Assert.Equal(returnedChecks.Count, testEvidence.Count);
        for (var i = 0; i < returnedChecks.Count; i++)
        {
            var tail = returnedChecks[i].GetProperty("output_tail").GetString()!;
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(tail))), testEvidence[i].GetProperty("sha256").GetString());
        }

        var log = Assert.Single(evidence, e => e.GetProperty("kind").GetString() == "log");
        var returnedFindings = task.GetProperty("tripwire_findings").GetString()!;
        var canonical = string.Join(
            '\n', returnedFindings.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))), log.GetProperty("sha256").GetString());

        // Nothing local leaks into the result document: no data root, work root, clone path or temp path (raw or JSON-escaped).
        var resultJson = result.GetRawText();
        foreach (var local in new[] { host.Paths.Root, host.Paths.DataDirectory, Path.GetTempPath().TrimEnd('\\', '/') })
        {
            Assert.DoesNotContain(local, resultJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(local.Replace("\\", "\\\\", StringComparison.Ordinal), resultJson, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData(CodingTaskStatus.PendingApproval)]
    [InlineData(CodingTaskStatus.Queued)]
    [InlineData(CodingTaskStatus.Running)]
    [InlineData(CodingTaskStatus.Collecting)]
    public async Task Get_TaskWithoutResultYet_HasNullResultAndContractStatus(CodingTaskStatus status)
    {
        await using var host = await StartAsync();
        var (id, _) = Seed(host, status);

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var task = document.RootElement.GetProperty("task");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // The host JSON options omit null members: "result null" is an absent (or explicitly null) property.
        Assert.False(task.TryGetProperty("result", out var result) && result.ValueKind != JsonValueKind.Null);
        Assert.False(task.TryGetProperty("contract_status", out var contract) && contract.ValueKind != JsonValueKind.Null);
    }

    [Theory]
    [InlineData(CodingTaskStatus.PromotionPending, "awaiting_approval")]
    [InlineData(CodingTaskStatus.Adopted, "completed")]
    [InlineData(CodingTaskStatus.Discarded, "cancelled")]
    [InlineData(CodingTaskStatus.Failed, "failed")]
    [InlineData(CodingTaskStatus.TimedOut, "failed")]
    public async Task GetAndList_ContractStatusFollowsTheTaskStatusAndStatusIsUnchanged(CodingTaskStatus status, string contractStatus)
    {
        await using var host = await StartAsync();
        var (id, _) = Seed(host, status);

        using var detail = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/{id}"));
        using var detailDocument = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
        var task = detailDocument.RootElement.GetProperty("task");
        Assert.Equal(contractStatus, task.GetProperty("contract_status").GetString());
        Assert.Equal(contractStatus, task.GetProperty("result").GetProperty("status").GetString());
        Assert.Equal(
            JsonNamingPolicy.SnakeCaseLower.ConvertName(status.ToString()),
            task.GetProperty("status").GetString());
        if (contractStatus == "failed")
        {
            Assert.True(DevelopmentContractValidator.IsFailureCode(task.GetProperty("result").GetProperty("failure").GetProperty("code").GetString()));
        }

        using var list = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        using var listDocument = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        var item = listDocument.RootElement.EnumerateArray().Single(e => e.GetProperty("id").GetString() == id);
        Assert.Equal(contractStatus, item.GetProperty("contract_status").GetString());
        Assert.False(item.TryGetProperty("result", out _));
    }

    [Fact]
    public async Task Store_PatchFilesAreWrittenWithThePatchAndComeBackOnReload()
    {
        await using var host = await StartAsync();
        var (id, seeded) = Seed(host, CodingTaskStatus.Quarantined, patchFiles: ["a/b.cs", "c.md"]);

        var stored = host.Store.Get(id)!;

        Assert.Equal(["a/b.cs", "c.md"], stored.PatchFiles);
        Assert.Equal(seeded.PatchFiles, stored.PatchFiles);
    }

    // ------------------------------------------------------------------ harness

    private (string Id, CodingTaskRecord Record) Seed(
        ApiHost host,
        CodingTaskStatus target,
        string? patch = null,
        string? resultExcerpt = null,
        IReadOnlyList<string>? flags = null,
        bool promotionBlocked = false,
        string? tripwireFindings = null,
        DateTimeOffset? createdAt = null,
        IReadOnlyList<CodingTaskCheckResult>? checks = null,
        IReadOnlyList<string>? patchFiles = null)
    {
        var id = CodingTaskIds.New();
        var now = createdAt ?? DateTimeOffset.UtcNow;
        host.Store.Insert(CodingTaskRecord.CreatePending(
            id, CanaryPrompt, RepoId, new string('a', 40), CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default, "approval-" + id, now));

        var bytes = Encoding.UTF8.GetBytes(patch ?? "diff --git a/seed b/seed\n+seed\n");
        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var path = target switch
        {
            CodingTaskStatus.PendingApproval => Array.Empty<CodingTaskStatus>(),
            CodingTaskStatus.Queued => [CodingTaskStatus.Queued],
            CodingTaskStatus.Running => [CodingTaskStatus.Queued, CodingTaskStatus.Preparing, CodingTaskStatus.Running],
            CodingTaskStatus.Collecting => [CodingTaskStatus.Queued, CodingTaskStatus.Preparing, CodingTaskStatus.Running, CodingTaskStatus.Collecting],
            CodingTaskStatus.Failed => [CodingTaskStatus.Queued, CodingTaskStatus.Failed],
            CodingTaskStatus.TimedOut => [CodingTaskStatus.Queued, CodingTaskStatus.Preparing, CodingTaskStatus.Running, CodingTaskStatus.TimedOut],
            CodingTaskStatus.Quarantined => Quarantined(),
            CodingTaskStatus.PromotionPending => [.. Quarantined(), CodingTaskStatus.PromotionPending],
            CodingTaskStatus.Adopted => [.. Quarantined(), CodingTaskStatus.PromotionPending, CodingTaskStatus.Adopted],
            CodingTaskStatus.Discarded => [.. Quarantined(), CodingTaskStatus.Discarded],
            _ => throw new ArgumentOutOfRangeException(nameof(target)),
        };

        var from = CodingTaskStatus.PendingApproval;
        foreach (var next in path)
        {
            var isQuarantine = next == CodingTaskStatus.Quarantined;
            var moved = host.Store.TryTransition(id, from, next, isQuarantine
                ? t => t with
                {
                    PatchSha256 = sha,
                    PatchBytes = bytes.Length,
                    FilesChanged = 1,
                    WriteTreeId = new string('b', 40),
                    ResultExcerpt = resultExcerpt,
                    SensitiveFlags = flags ?? [],
                    PromotionBlocked = promotionBlocked,
                    TripwireFindings = tripwireFindings,
                    Checks = checks,
                    PatchFiles = patchFiles,
                }
                : null);
            var current = host.Store.Get(id);
            Assert.True(moved, $"Seeding {id}: {from} -> {next} refused; stored status {current?.Status}, error {current?.ErrorCode}.");
            from = next;
        }

        if (target is CodingTaskStatus.Quarantined or CodingTaskStatus.PromotionPending)
        {
            Directory.CreateDirectory(host.Paths.TaskRoot(id));
            File.WriteAllBytes(Path.Combine(host.Paths.TaskRoot(id), "result.patch"), bytes);
        }
        else if (target == CodingTaskStatus.Adopted)
        {
            Directory.CreateDirectory(host.Paths.QuarantineDir(id));
            File.WriteAllBytes(Path.Combine(host.Paths.QuarantineDir(id), "result.patch"), bytes);
        }

        return (id, host.Store.Get(id)!);

        static CodingTaskStatus[] Quarantined() =>
            [CodingTaskStatus.Queued, CodingTaskStatus.Preparing, CodingTaskStatus.Running, CodingTaskStatus.Collecting, CodingTaskStatus.Quarantined];
    }

    private async Task<ApiHost> StartAsync(bool platformSupported = true)
    {
        var gate = new SwitchGate();
        var resolver = new FixedResolver();
        var executor = new FakeCodingAgentProcessExecutor();
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services =>
            {
                // Hermetic: no git repository read, no Claude CLI started, no machine-wide state consulted.
                services.AddSingleton(new CodingTaskRuntimeOptions { IsPlatformSupported = () => platformSupported });

                // Defensive: these tests drive the HTTP layer over directly seeded records, so the background worker is removed
                // to keep them free of background mutation (startup reconciliation, expiry sweep, queue consumption). The
                // worker itself is covered by its own tests.
                foreach (var worker in services
                    .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(CodingTaskWorker))
                    .ToList())
                {
                    services.Remove(worker);
                }

                services.AddSingleton<ICodingTaskGate>(gate);
                services.AddSingleton<ICodingTaskSourceRepositoryResolver>(resolver);
                services.AddSingleton<ICodingAgentProcessExecutor>(executor);
            });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new ApiHost(app, new Uri(address), token, gate, resolver, executor);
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

        public SourceRepositoryResolution Resolve() => Result;
    }

    private sealed class ApiHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly string _token;

        public ApiHost(
            WebApplication app, Uri baseAddress, string token, SwitchGate gate, FixedResolver resolver, FakeCodingAgentProcessExecutor executor)
        {
            _app = app;
            _token = token;
            Gate = gate;
            Resolver = resolver;
            Executor = executor;
            Client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public HttpClient Client { get; }

        public SwitchGate Gate { get; }

        public FixedResolver Resolver { get; }

        public FakeCodingAgentProcessExecutor Executor { get; }

        public ICodingTaskStore Store => _app.Services.GetRequiredService<ICodingTaskStore>();

        public IFailureMemoryStore FailureMemory => _app.Services.GetRequiredService<IFailureMemoryStore>();

        public CodingTaskPaths Paths => _app.Services.GetRequiredService<CodingTaskPaths>();

        public Ryzhuk.Assistant.Core.Approvals.ApprovalsService Approvals => _app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Approvals.ApprovalsService>();

        public AssistantEventBus Events => _app.Services.GetRequiredService<AssistantEventBus>();

        public HttpRequestMessage Request(HttpMethod method, string path, object? json = null, string? origin = "owner_command", bool bearer = true)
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

            if (json is not null)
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
