using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-029: <c>GET /v1/assistant/coding-tasks/dataset/export</c> on an in-process Kestrel host (ephemeral port, temp data root,
/// the background coding-task worker removed). Authentication, origin, query validation, headers, routing and the audit record.
/// </summary>
public sealed class CodingTaskDatasetEndpointTests : IDisposable
{
    private const string Route = "/v1/assistant/coding-tasks/dataset/export";
    private static readonly string SecretCanary = "AKIA" + "IOSFODNN7EXAMPLE";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-dataset-api-" + Guid.NewGuid().ToString("n"));

    public CodingTaskDatasetEndpointTests()
    {
        Directory.CreateDirectory(_dataRoot);
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task NoBearer_401_AndNothingAudited(string? token)
    {
        await using var host = await StartAsync();
        host.Seeder.Seed(CodingTaskStatus.Adopted);
        using var request = host.Request(Route, bearer: false);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(host.Audit.ReadAll(), r => r.Action == CodingTaskDatasetExporter.AuditAction);
    }

    [Theory]
    [InlineData("self_initiative")]
    [InlineData("untrusted_content")]
    public async Task NonOwnerOrigin_403_NoBodyNoAudit(string origin)
    {
        await using var host = await StartAsync();
        host.Seeder.Seed(CodingTaskStatus.Adopted, prompt: "PRIVATE-PROMPT");

        using var response = await host.Client.SendAsync(host.Request(Route, origin: origin));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("PRIVATE-PROMPT", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain(host.Audit.ReadAll(), r => r.Action == CodingTaskDatasetExporter.AuditAction);
    }

    [Fact]
    public async Task MissingOriginHeaders_400()
    {
        await using var host = await StartAsync();

        using var response = await host.Client.SendAsync(host.Request(Route, origin: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("?label=everything")]
    [InlineData("?since=not-a-date")]
    [InlineData("?since=10/15/2026")]
    [InlineData("?until=Oct%2015%202026")]
    [InlineData("?until=2026-99-99")]
    [InlineData("?since=2026-10-02&until=2026-10-01")]
    [InlineData("?limit=0")]
    [InlineData("?limit=abc")]
    [InlineData("?limit=-1")]
    public async Task InvalidQuery_400_DatasetInvalidQuery(string query)
    {
        await using var host = await StartAsync();

        using var response = await host.Client.SendAsync(host.Request(Route + query));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("dataset_invalid_query", document.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain(host.Audit.ReadAll(), r => r.Action == CodingTaskDatasetExporter.AuditAction);
    }

    [Fact]
    public async Task Owner_200_Ndjson_WithDownloadAndNoSniffNoStoreHeaders()
    {
        await using var host = await StartAsync();
        var task = host.Seeder.Seed(CodingTaskStatus.Adopted, prompt: "use " + SecretCanary);
        host.Seeder.Seed(CodingTaskStatus.Failed);

        using var response = await host.Client.SendAsync(host.Request(Route));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/x-ndjson; charset=utf-8", response.Content.Headers.ContentType!.ToString());
        var disposition = response.Content.Headers.ContentDisposition!;
        Assert.Equal("attachment", disposition.DispositionType);
        Assert.Matches(@"^coding-tasks-dataset-\d{8}T\d{6}Z\.jsonl$", disposition.FileName);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var line = Assert.Single(body.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        using var document = JsonDocument.Parse(line);
        Assert.Equal(task.Id, document.RootElement.GetProperty("task_id").GetString());
        Assert.DoesNotContain(SecretCanary, body, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:aws-access-key-id]", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Route_IsNotCapturedByTheIdRoute()
    {
        await using var host = await StartAsync();

        using var export = await host.Client.SendAsync(host.Request(Route));
        using var byId = await host.Client.SendAsync(host.Request("/v1/assistant/coding-tasks/dataset"));

        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Equal("", await export.Content.ReadAsStringAsync());
        // "dataset" is only ever an (unknown) task id on the single-segment route.
        Assert.Equal(HttpStatusCode.NotFound, byId.StatusCode);
        using var error = JsonDocument.Parse(await byId.Content.ReadAsStringAsync());
        Assert.Equal("task_not_found", error.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Filters_ApplyThroughTheQueryString()
    {
        await using var host = await StartAsync();
        var adopted = host.Seeder.Seed(CodingTaskStatus.Adopted, createdAt: new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero));
        var denied = host.Seeder.Seed(CodingTaskStatus.Denied, createdAt: new DateTimeOffset(2026, 10, 3, 0, 0, 0, TimeSpan.Zero), approval: ApprovalState.Denied);

        Assert.Equal([adopted.Id], await IdsAsync(host, "?label=approved"));
        Assert.Equal([denied.Id], await IdsAsync(host, "?label=rejected"));
        Assert.Equal([denied.Id], await IdsAsync(host, "?since=2026-10-02"));
        Assert.Equal([adopted.Id], await IdsAsync(host, "?until=2026-10-02T00:00:00Z"));
        Assert.Equal([adopted.Id], await IdsAsync(host, "?limit=1"));
        Assert.Equal([adopted.Id, denied.Id], await IdsAsync(host, "?limit=50000"));
    }

    [Fact]
    public async Task EmergencyStop_DoesNotBlockTheReadOnlyExport()
    {
        await using var host = await StartAsync();
        host.Seeder.Seed(CodingTaskStatus.Adopted);
        host.Gate.Closed = "emergency_stop_active";

        using var response = await host.Client.SendAsync(host.Request(Route));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEmpty(await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Export_IsAudited_CountsAndBodyHash_NoContent()
    {
        await using var host = await StartAsync();
        host.Seeder.Seed(CodingTaskStatus.Adopted, prompt: "AUDIT-ENDPOINT-CANARY");
        host.Seeder.Seed(CodingTaskStatus.Denied, approval: ApprovalState.Denied);

        using var response = await host.Client.SendAsync(host.Request(Route + "?label="));
        var body = await response.Content.ReadAsByteArrayAsync();

        var records = host.Audit.ReadAll().Where(r => r.Action == CodingTaskDatasetExporter.AuditAction).ToList();
        Assert.Equal(["started", "allow"], records.Select(r => r.Outcome));
        Assert.DoesNotContain("count", records[0].Detail, StringComparison.Ordinal);
        var record = records[1];
        using var detail = JsonDocument.Parse(record.Detail);
        Assert.Equal(2, detail.RootElement.GetProperty("count").GetInt32());
        Assert.Equal(1, detail.RootElement.GetProperty("approved_count").GetInt32());
        Assert.Equal(1, detail.RootElement.GetProperty("rejected_count").GetInt32());
        Assert.Equal(1, detail.RootElement.GetProperty("omitted_prompt_count").GetInt32());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(body)), detail.RootElement.GetProperty("sha256").GetString());
        Assert.DoesNotContain("AUDIT-ENDPOINT-CANARY", record.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnavailableAuditLedger_503_NothingStreamed_NoDownloadHeaders()
    {
        await using var host = await StartAsync();
        host.Seeder.Seed(CodingTaskStatus.Adopted, prompt: "NEVER-STREAMED-ENDPOINT");
        host.BreakAuditLedger();

        using var response = await host.Client.SendAsync(host.Request(Route));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("NEVER-STREAMED-ENDPOINT", body, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(body);
        Assert.Equal("dataset_audit_unavailable", document.RootElement.GetProperty("code").GetString());
        Assert.Equal("service_unavailable", document.RootElement.GetProperty("error").GetString());
        Assert.Null(response.Content.Headers.ContentDisposition);
        Assert.StartsWith("application/json", response.Content.Headers.ContentType!.ToString(), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ harness

    private static async Task<List<string>> IdsAsync(Host host, string query)
    {
        using var response = await host.Client.SendAsync(host.Request(Route + query));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        return body.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => JsonDocument.Parse(l).RootElement.GetProperty("task_id").GetString()!)
            .ToList();
    }

    private async Task<Host> StartAsync()
    {
        var gate = new SwitchGate();
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services =>
            {
                services.AddSingleton(new CodingTaskRuntimeOptions { IsPlatformSupported = () => true });

                // These tests drive the HTTP layer over seeded records: no background mutation (reconciliation, expiry, queue).
                foreach (var worker in services
                    .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(CodingTaskWorker))
                    .ToList())
                {
                    services.Remove(worker);
                }

                services.AddSingleton<ICodingTaskGate>(gate);
            });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new Host(app, new Uri(address), token, gate);
    }

    private sealed class SwitchGate : ICodingTaskGate
    {
        public string? Closed { get; set; }

        public string? ClosedReason() => Closed;
    }

    private sealed class Host : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly string _token;

        public Host(WebApplication app, Uri baseAddress, string token, SwitchGate gate)
        {
            _app = app;
            _token = token;
            Gate = gate;
            Client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
            Seeder = new DatasetSeeder(
                app.Services.GetRequiredService<ICodingTaskStore>(),
                app.Services.GetRequiredService<ApprovalsService>(),
                app.Services.GetRequiredService<ApprovalStore>(),
                app.Services.GetRequiredService<CodingTaskPaths>());
        }

        public HttpClient Client { get; }

        public SwitchGate Gate { get; }

        public DatasetSeeder Seeder { get; }

        public AuditLedger Audit => _app.Services.GetRequiredService<AuditLedger>();

        /// <summary>Replaces the audit file with a directory, so that every later append fails.</summary>
        public void BreakAuditLedger()
        {
            var auditLog = _app.Services.GetRequiredService<AssistantDataPaths>().AuditLogPath;
            TestDirectories.ReplaceFileWithDirectory(auditLog);
        }

        public HttpRequestMessage Request(string path, string? origin = "owner_command", bool bearer = true)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            if (bearer)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            }

            if (origin is not null)
            {
                request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
                request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            }

            return request;
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
