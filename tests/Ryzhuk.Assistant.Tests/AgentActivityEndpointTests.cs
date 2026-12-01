using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Security;
using Xunit;
using static Ryzhuk.Assistant.Tests.TranscriptFixtures;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// /v1/assistant/agent-activity on an in-process Kestrel host (ephemeral port, temp data root, temp projects root, temp database):
/// owner bearer required, scan on demand, per-task report, no absolute paths, enums as snake_case strings.
/// The real ~/.claude/projects is never read: the options are overridden with temp paths.
/// </summary>
[Trait("Category", "Slow")]
public sealed partial class AgentActivityEndpointTests : IDisposable
{
    private const string TasksRoute = "/v1/assistant/agent-activity/tasks";
    private const string ScanRoute = "/v1/assistant/agent-activity/scan";
    private const string ModelsRoute = "/v1/assistant/agent-activity/models";
    private const string Project = "C--work-Ryzhuk-Assistant";
    private const string TaskBranch = "task/006-agent-activity";
    private const string Sonnet = "claude-sonnet-5-5";
    private const string FixtureCwd = "/work/repo";
    private const string LeakyText = "SECRET_EXCEPTION_TEXT at /var/secret/agent-activity.db";
    private const string Usage = "{\"input_tokens\":1000,\"output_tokens\":500}";

    // The scan bounds its own file work by AgentActivityOptions.ScanTimeout (pinned here, not left to the product default), then makes six
    // short writes to a database only this host opens. Waiting less than that budget asserted a latency the product never promised (FIX-CI9:
    // a fixture scan measured ~0.4 s cold and ~10 ms warm missed a 10 s wait on a starved Windows runner). A scan that really hits the budget
    // still fails the tests, as a "partial" state; the extra budget only covers the trailing writes.
    private static readonly TimeSpan ScanBudget = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ScanWaitDeadline = ScanBudget * 2;

    private readonly string _base = Path.Combine(Path.GetTempPath(), "rz-assistant-activity-api-" + Guid.NewGuid().ToString("n"));
    private readonly string _dataRoot;
    private readonly string _projectsRoot;
    private readonly string _priceListPath;

    public AgentActivityEndpointTests()
    {
        _dataRoot = Path.Combine(_base, "data");
        _projectsRoot = Path.Combine(_base, "projects");
        _priceListPath = Path.Combine(_base, "agent-pricing.json");
        Directory.CreateDirectory(_dataRoot);
        Directory.CreateDirectory(_projectsRoot);
        WriteFixtureTranscripts();
    }

    public void Dispose()
    {
        try { Directory.Delete(_base, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData("GET", TasksRoute, null)]
    [InlineData("GET", ModelsRoute, null)]
    [InlineData("GET", ScanRoute, null)]
    [InlineData("POST", ScanRoute, null)]
    [InlineData("GET", TasksRoute, "wrong-token")]
    [InlineData("GET", ModelsRoute, "wrong-token")]
    [InlineData("GET", ScanRoute, "wrong-token")]
    [InlineData("POST", ScanRoute, "wrong-token")]
    public async Task AllRoutes_WithoutToken_401(string method, string route, string? token)
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(new HttpMethod(method), route);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var response = await client.SendAsync(request, cts.Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // The global middleware answers 401 even for unmapped paths, so the 401 theory alone cannot prove the routes exist.
    [Theory]
    [InlineData("GET", TasksRoute, 200)]
    [InlineData("GET", ModelsRoute, 200)]
    [InlineData("GET", ScanRoute, 200)]
    [InlineData("POST", ScanRoute, 202)]
    public async Task AllRoutes_WithToken_AreMapped(string method, string route, int expectedStatus)
    {
        await using var host = await StartAsync();

        var (status, _) = await SendAsync(host, new HttpMethod(method), route);

        Assert.NotEqual(HttpStatusCode.NotFound, status);
        Assert.Equal((HttpStatusCode)expectedStatus, status);
        await WaitForScanAsync(host);
    }

    [Fact]
    public async Task Tasks_BeforeAnyScan_IsEmptyAndNothingScansAtStartup()
    {
        await using var host = await StartAsync();

        var (tasksStatus, tasks) = await SendAsync(host, HttpMethod.Get, TasksRoute);
        var (scanStatus, scan) = await SendAsync(host, HttpMethod.Get, ScanRoute);

        Assert.Equal(HttpStatusCode.OK, tasksStatus);
        using var report = JsonDocument.Parse(tasks);
        Assert.Equal(0, report.RootElement.GetProperty("tasks").GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, scanStatus);
        using var status = JsonDocument.Parse(scan);
        Assert.Equal("idle", status.RootElement.GetProperty("state").GetString());
    }

    [Fact]
    public async Task Scan_ThenTasks_ShowsTaskGroupCostAndPriceVersion()
    {
        await using var host = await StartAsync();

        var (postStatus, post) = await SendAsync(host, HttpMethod.Post, ScanRoute);
        Assert.Equal(HttpStatusCode.Accepted, postStatus);
        using (var started = JsonDocument.Parse(post))
        {
            Assert.Equal("running", started.RootElement.GetProperty("state").GetString());
        }

        var finished = await WaitForScanAsync(host);
        Assert.Equal("completed", finished);

        var (tasksStatus, tasks) = await SendAsync(host, HttpMethod.Get, TasksRoute);
        Assert.Equal(HttpStatusCode.OK, tasksStatus);
        Assert.Contains("\"task_id\":\"TASK-006\"", tasks, StringComparison.Ordinal);
        Assert.Contains("\"estimated_usd\"", tasks, StringComparison.Ordinal);
        Assert.Contains("\"price_list_version\":\"" + AgentPriceList.Default.Version + "\"", tasks, StringComparison.Ordinal);
        using var report = JsonDocument.Parse(tasks);
        var task = report.RootElement.GetProperty("tasks")[0];
        Assert.Equal(2, task.GetProperty("run_count").GetInt32());
        Assert.Equal("completed", await ScanStateAsync(host));
    }

    [Fact]
    public async Task Models_AfterScan_ShowsPerModelShapeWithHonestLatencyPlaceholder()
    {
        await using var host = await StartAsync();
        await SendAsync(host, HttpMethod.Post, ScanRoute);
        await WaitForScanAsync(host);

        var (status, body) = await SendAsync(host, HttpMethod.Get, ModelsRoute);

        Assert.Equal(HttpStatusCode.OK, status);
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        Assert.Equal(AgentPriceList.Default.Version, root.GetProperty("price_list_version").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("from").ValueKind);
        var models = root.GetProperty("models");
        Assert.Equal(1, models.GetArrayLength());
        var model = models[0];
        Assert.Equal(Sonnet, model.GetProperty("model").GetString());
        Assert.Equal(2, model.GetProperty("api_calls").GetInt32());
        Assert.Equal(2, model.GetProperty("runs").GetInt32());
        Assert.Equal(2000, model.GetProperty("tokens").GetProperty("input").GetProperty("total").GetInt64());
        Assert.Equal(2, model.GetProperty("tokens").GetProperty("input").GetProperty("known_calls").GetInt32());
        // The fixture reports no cache or thinking counters: unknown, never zero.
        Assert.Equal(JsonValueKind.Null, model.GetProperty("tokens").GetProperty("cache_read").GetProperty("total").ValueKind);
        Assert.Equal(JsonValueKind.Null, model.GetProperty("tokens").GetProperty("cache_write_5m").GetProperty("total").ValueKind);
        Assert.Equal(2, model.GetProperty("cost").GetProperty("cost_known_calls").GetInt32());
        Assert.Contains("estimated-price-list", model.GetProperty("cost").GetProperty("cost_sources").EnumerateArray().Select(e => e.GetString()));
        Assert.True(model.TryGetProperty("run_duration_ms", out var duration));
        Assert.True(duration.TryGetProperty("count", out _));
        Assert.Equal(JsonValueKind.Null, model.GetProperty("latency_per_call").ValueKind);
        Assert.Equal("not_recorded", model.GetProperty("latency_source").GetString());
        Assert.Null(root.GetProperty("totals").GetProperty("model").GetString());
        Assert.Equal(2, root.GetProperty("totals").GetProperty("api_calls").GetInt32());
        AssertNoAbsolutePaths(body, host);
    }

    [Theory]
    [InlineData("?from=not-a-date")]
    [InlineData("?to=garbage")]
    [InlineData("?from=2026-10-02T00:00:00Z&to=2026-10-01T00:00:00Z")]
    public async Task Models_InvalidRange_Is400WithStableCode(string query)
    {
        await using var host = await StartAsync();

        var (status, body) = await SendAsync(host, HttpMethod.Get, ModelsRoute + query);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        using var document = JsonDocument.Parse(body);
        Assert.Equal("invalid_range", document.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Models_RangeOutsideTheCalls_IsEmptyWithZeroTotals()
    {
        await using var host = await StartAsync();
        await SendAsync(host, HttpMethod.Post, ScanRoute);
        await WaitForScanAsync(host);

        var (status, body) = await SendAsync(host, HttpMethod.Get, ModelsRoute + "?from=2001-01-01T00:00:00Z&to=2001-01-02T00:00:00Z");

        Assert.Equal(HttpStatusCode.OK, status);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(0, document.RootElement.GetProperty("models").GetArrayLength());
        Assert.Equal(0, document.RootElement.GetProperty("totals").GetProperty("api_calls").GetInt32());
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("totals").GetProperty("tokens").GetProperty("input").GetProperty("total").ValueKind);
        Assert.Equal(JsonValueKind.String, document.RootElement.GetProperty("from").ValueKind);
    }

    [Fact]
    public async Task Models_BrokenPriceList_Is200WithGenericError()
    {
        File.WriteAllText(_priceListPath, "{ not json");
        await using var host = await StartAsync();

        var (status, body) = await SendAsync(host, HttpMethod.Get, ModelsRoute);

        Assert.Equal(HttpStatusCode.OK, status);
        using var document = JsonDocument.Parse(body);
        Assert.False(string.IsNullOrWhiteSpace(document.RootElement.GetProperty("price_list_error").GetString()));
        AssertNoAbsolutePaths(body, host);
    }

    [Fact]
    public async Task Scan_AbsurdTokenCounts_AreRejectedAndTheReportStays200()
    {
        // Two lines whose counts would overflow the store's totals if they were summed; they are malformed, not data.
        const string huge = "{\"input_tokens\":5000000000000000000,\"output_tokens\":5}";
        var at = Stamp(DateTimeOffset.UtcNow.AddHours(-1));
        var hugePath = Path.Combine(_projectsRoot, Project, "sess-huge.jsonl");
        File.WriteAllText(
            hugePath,
            AssistantLineAt(at, KnownVersion, "msg_huge1", Sonnet, huge, FixtureCwd, TaskBranch) + "\n"
            + AssistantLineAt(at, KnownVersion, "msg_huge2", Sonnet, huge, FixtureCwd, TaskBranch) + "\n");
        File.SetLastWriteTimeUtc(hugePath, DateTime.UtcNow.AddHours(-1));
        await using var host = await StartAsync();

        await SendAsync(host, HttpMethod.Post, ScanRoute);
        await WaitForScanAsync(host);
        var (status, body) = await SendAsync(host, HttpMethod.Get, TasksRoute);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("5000000000000000000", body, StringComparison.Ordinal);
        Assert.DoesNotContain("msg_huge", body, StringComparison.Ordinal);
        using var report = JsonDocument.Parse(body);
        Assert.Equal(1, report.RootElement.GetProperty("tasks").GetArrayLength());
    }

    [Fact]
    public async Task Scan_PostTwice_BothAccepted()
    {
        // Only the HTTP contract is checked here: the single-flight guard itself is covered by the coordinator tests.
        await using var host = await StartAsync();

        var (firstStatus, _) = await SendAsync(host, HttpMethod.Post, ScanRoute);
        var (secondStatus, _) = await SendAsync(host, HttpMethod.Post, ScanRoute);

        Assert.Equal(HttpStatusCode.Accepted, firstStatus);
        Assert.Equal(HttpStatusCode.Accepted, secondStatus);

        await WaitForScanAsync(host);
    }

    [Fact]
    public async Task Tasks_BrokenPriceList_Is200WithGenericError()
    {
        File.WriteAllText(_priceListPath, "{ not json");
        await using var host = await StartAsync();

        var (status, body) = await SendAsync(host, HttpMethod.Get, TasksRoute);

        Assert.Equal(HttpStatusCode.OK, status);
        using var document = JsonDocument.Parse(body);
        var error = document.RootElement.GetProperty("sources").GetProperty("price_list_error").GetString();
        Assert.False(string.IsNullOrWhiteSpace(error));
        AssertNoAbsolutePaths(body, host);
        AssertNoAbsolutePaths(error!, host);
    }

    [Fact]
    public async Task Responses_ContainNoAbsolutePaths()
    {
        File.WriteAllText(_priceListPath, "{ not json");
        await using var host = await StartAsync();

        var (_, idle) = await SendAsync(host, HttpMethod.Get, ScanRoute);
        var (_, started) = await SendAsync(host, HttpMethod.Post, ScanRoute);
        await WaitForScanAsync(host);
        var (_, finished) = await SendAsync(host, HttpMethod.Get, ScanRoute);
        var (_, tasks) = await SendAsync(host, HttpMethod.Get, TasksRoute);

        Assert.Contains("TASK-006", tasks, StringComparison.Ordinal);
        foreach (var body in new[] { idle, started, finished, tasks })
        {
            AssertNoAbsolutePaths(body, host);
            Assert.DoesNotContain(FixtureCwd, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Scan_NonexistentProjectsRoot_FailsWithoutPaths()
    {
        var missingRoot = Path.Combine(_base, "no-such-projects");
        await using var host = await StartAsync(projectsRoot: missingRoot);

        var (postStatus, started) = await SendAsync(host, HttpMethod.Post, ScanRoute);
        var state = await WaitForScanAsync(host);
        var (scanStatus, finished) = await SendAsync(host, HttpMethod.Get, ScanRoute);
        var (tasksStatus, tasks) = await SendAsync(host, HttpMethod.Get, TasksRoute);

        Assert.Equal(HttpStatusCode.Accepted, postStatus);
        Assert.Equal(HttpStatusCode.OK, scanStatus);
        Assert.Equal(HttpStatusCode.OK, tasksStatus);
        Assert.Contains(state, new[] { "failed", "partial" });
        foreach (var body in new[] { started, finished, tasks })
        {
            AssertNoAbsolutePaths(body, host);
            Assert.DoesNotContain(missingRoot, body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(JsonSerializer.Serialize(missingRoot).Trim('"'), body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData(TasksRoute, "invalid")]
    [InlineData(ScanRoute, "invalid")]
    [InlineData(TasksRoute, "sqlite")]
    [InlineData(ScanRoute, "sqlite")]
    [InlineData(TasksRoute, "io")]
    [InlineData(ScanRoute, "io")]
    [InlineData(TasksRoute, "unauthorized")]
    [InlineData(ScanRoute, "unauthorized")]
    [InlineData(ModelsRoute, "invalid")]
    [InlineData(ModelsRoute, "sqlite")]
    [InlineData(ModelsRoute, "io")]
    [InlineData(ModelsRoute, "unauthorized")]
    public async Task StoreFailure_Is500WithStableCodeAndNoExceptionText(string route, string kind)
    {
        Exception failure = kind switch
        {
            "sqlite" => new SqliteException(LeakyText, 14),
            "io" => new IOException(LeakyText),
            "unauthorized" => new UnauthorizedAccessException(LeakyText),
            _ => new InvalidOperationException(LeakyText),
        };
        await using var host = await StartAsync(store: new ThrowingStore(failure));

        var (status, body) = await SendAsync(host, HttpMethod.Get, route);

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        using var document = JsonDocument.Parse(body);
        Assert.Equal("activity_store_unavailable", document.RootElement.GetProperty("error").GetString());
        Assert.DoesNotContain("SECRET_EXCEPTION_TEXT", body, StringComparison.Ordinal);
        AssertNoAbsolutePaths(body, host);
    }

    [Fact]
    public async Task Scan_PostAgainstFailingStore_Is202AndTheHostStaysAlive()
    {
        await using var host = await StartAsync(store: new ThrowingStore(new IOException(LeakyText)));

        var (postStatus, post) = await SendAsync(host, HttpMethod.Post, ScanRoute);

        Assert.Equal(HttpStatusCode.Accepted, postStatus);
        Assert.DoesNotContain("SECRET_EXCEPTION_TEXT", post, StringComparison.Ordinal);

        // While the scan is in flight the in-memory status answers "running"; once it ends, GET scan reads the last status back
        // from the store, which fails: the only possible final answer is the stable 500 (a "failed" state is never served from memory).
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var (status, body) = await SendAsync(host, HttpMethod.Get, ScanRoute);
            Assert.DoesNotContain("SECRET_EXCEPTION_TEXT", body, StringComparison.Ordinal);
            using var document = JsonDocument.Parse(body);
            if (status != HttpStatusCode.OK)
            {
                Assert.Equal(HttpStatusCode.InternalServerError, status);
                Assert.Equal("activity_store_unavailable", document.RootElement.GetProperty("error").GetString());
                break;
            }

            Assert.Equal("running", document.RootElement.GetProperty("state").GetString());
            Assert.True(waited.Elapsed < ScanWaitDeadline, $"The scan was still running after {waited.Elapsed.TotalSeconds:F1} s (deadline {ScanWaitDeadline.TotalSeconds} s).");
            await Task.Delay(50);
        }

        // The host still answers: authenticated reads get the stable code, and unauthenticated ones are still refused.
        var (tasksStatus, tasks) = await SendAsync(host, HttpMethod.Get, TasksRoute);
        Assert.Equal(HttpStatusCode.InternalServerError, tasksStatus);
        Assert.Contains("activity_store_unavailable", tasks, StringComparison.Ordinal);
        using var anonymous = new HttpClient { BaseAddress = host.BaseAddress };
        using var refused = await anonymous.GetAsync(TasksRoute);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    [Fact]
    public async Task Enums_AreSnakeCaseStrings()
    {
        await using var host = await StartAsync();
        await SendAsync(host, HttpMethod.Post, ScanRoute);
        await WaitForScanAsync(host);

        var (_, tasks) = await SendAsync(host, HttpMethod.Get, TasksRoute);

        Assert.Contains("\"outcome\":\"stopped_by_user\"", tasks, StringComparison.Ordinal);
        Assert.Contains("\"outcome\":\"completed\"", tasks, StringComparison.Ordinal);
        Assert.DoesNotMatch(NumericEnum(), tasks);
        Assert.Contains("\"state\":\"completed\"", (await SendAsync(host, HttpMethod.Get, ScanRoute)).Body, StringComparison.Ordinal);
    }

    [GeneratedRegex("\"(?:outcome|state|kind)\":\\d")]
    private static partial Regex NumericEnum();

    [GeneratedRegex(@"[A-Za-z]:[\\/]")]
    private static partial Regex DriveLetterPath();

    /// <summary>A main session and one subagent the owner stopped, both on a task branch, stamped just before now so retention keeps them.</summary>
    private void WriteFixtureTranscripts()
    {
        var at = Stamp(DateTimeOffset.UtcNow.AddHours(-1));
        var projectDir = Path.Combine(_projectsRoot, Project);
        var subagents = Path.Combine(projectDir, "sess1", "subagents");
        Directory.CreateDirectory(subagents);
        WriteTranscript(Path.Combine(projectDir, "sess1.jsonl"), AssistantLineAt(at, KnownVersion, "msg_main", Sonnet, Usage, FixtureCwd, TaskBranch));
        WriteTranscript(Path.Combine(subagents, "agent-abc.jsonl"), AssistantLineAt(at, KnownVersion, "msg_sub", Sonnet, Usage, FixtureCwd, TaskBranch));
        File.WriteAllText(Path.Combine(subagents, "agent-abc.meta.json"), MetaJson("reviewer", "Review the change", null, stoppedByUser: true));
    }

    private static void WriteTranscript(string path, string line)
    {
        File.WriteAllText(path, line + "\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1));
    }

    private static string Stamp(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private void AssertNoAbsolutePaths(string body, ApiHost host)
    {
        Assert.DoesNotMatch(DriveLetterPath(), body);
        Assert.DoesNotContain("\\\\", body, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Token, body, StringComparison.Ordinal);
        foreach (var root in new[] { _base, _dataRoot, _projectsRoot, _priceListPath, Path.GetTempPath().TrimEnd('/', '\\') })
        {
            Assert.DoesNotContain(root, body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(JsonSerializer.Serialize(root).Trim('"'), body, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static async Task<string> ScanStateAsync(ApiHost host)
    {
        var (_, body) = await SendAsync(host, HttpMethod.Get, ScanRoute);
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("state").GetString()!;
    }

    /// <summary>Polls GET scan until the state is no longer "running" (<see cref="ScanWaitDeadline"/> at most) and returns that state.</summary>
    private static async Task<string> WaitForScanAsync(ApiHost host)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var state = await ScanStateAsync(host);
            if (state != "running")
            {
                return state;
            }

            Assert.True(waited.Elapsed < ScanWaitDeadline, $"The scan was still running after {waited.Elapsed.TotalSeconds:F1} s (deadline {ScanWaitDeadline.TotalSeconds} s).");
            await Task.Delay(50);
        }
    }

    private static async Task<(HttpStatusCode Status, string Body)> SendAsync(ApiHost host, HttpMethod method, string route)
    {
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(method, route);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var response = await client.SendAsync(request, cts.Token);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(cts.Token));
    }

    private async Task<ApiHost> StartAsync(string? projectsRoot = null, IAgentActivityStore? store = null)
    {
        // Hermetic options: a machine-level RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR must not influence the host under test.
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services =>
            {
                services.AddSingleton(new AgentActivityOptions
                {
                    ProjectsRoot = projectsRoot ?? _projectsRoot,
                    DatabasePath = Path.Combine(_base, "agent-activity.db"),
                    PriceListPath = _priceListPath,
                    ScanTimeout = ScanBudget,
                });
                if (store is not null)
                {
                    services.AddSingleton(store);
                }
            });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new ApiHost(app, new Uri(address), token);
    }

    /// <summary>A store whose every call fails, as an unopenable database or a schema newer than this build would.</summary>
    private sealed class ThrowingStore(Exception failure) : IAgentActivityStore
    {
        public ScannedFileState? GetFileState(string relativePath) => throw failure;

        public void ApplyBatch(TranscriptBatch batch, ScannedFileState newState, AgentPriceList prices) => throw failure;

        public void RecordIssues(IReadOnlyList<IngestIssue> issues, DateTimeOffset at) => throw failure;

        public void LinkParentRuns() => throw failure;

        public int ApplyRetention(DateTimeOffset cutoff) => throw failure;

        public int RecalculateCosts(AgentPriceList prices) => throw failure;

        public int CompleteStaleRuns(DateTimeOffset cutoff) => throw failure;

        public void SaveScanStatus(ScanStatus status) => throw failure;

        public ScanStatus? GetLastScanStatus() => throw failure;

        public TaskActivityReport GetTaskActivity(AgentPriceList prices, string? priceListError) => throw failure;

        public ModelActivityReport GetModelActivity(DateTimeOffset? from, DateTimeOffset? to) => throw failure;
    }

    private sealed class ApiHost(WebApplication app, Uri baseAddress, string token) : IAsyncDisposable
    {
        public Uri BaseAddress { get; } = baseAddress;
        public string Token { get; } = token;

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
