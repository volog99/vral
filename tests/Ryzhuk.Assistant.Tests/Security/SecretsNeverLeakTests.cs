using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Infrastructure;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Security;

/// <summary>
/// SEC1-S5 (E5): canary credentials (two provider keys and the owner token) are seeded into the real host, then an executor API
/// run through the chat, a plain chat turn and a memory summary happen. The canaries must be absent from every message the local
/// model got, every audit record, every log line, every reply, every file in the data directory (but the two secret stores), and
/// from the string form of the request objects; the only legitimate place is the provider Authorization / x-api-key header.
/// </summary>
[Trait("Category", "Slow")]
public sealed class SecretsNeverLeakTests : IDisposable
{
    private const string AnthropicCanary = "sk-ant-CANARY0123456789abcdef";
    private const string OpenAiCanary = "sk-proj-CANARY9876543210fedcba";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-leak-" + Guid.NewGuid().ToString("n"));

    public SecretsNeverLeakTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    [Fact]
    public async Task executor_run()
    {
        await using var host = await StartAsync();

        var reply = await host.ChatAsync("fammi una ricerca approfondita sui database vettoriali");

        // The key really was used (so the test below is not vacuous) and only in the provider header.
        var request = Assert.Single(host.Http.Requests, r => r.Headers.ContainsKey("x-api-key"));
        Assert.Equal(AnthropicCanary, request.Headers["x-api-key"]);
        Assert.DoesNotContain(AnthropicCanary, request.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(AnthropicCanary, request.Url.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(OpenAiCanary, request.Body + request.Url + string.Join(' ', request.Headers.Values), StringComparison.Ordinal);
        Assert.All(host.Http.Requests, r => Assert.DoesNotContain(host.Canaries, c => (r.ToString() ?? "").Contains(c, StringComparison.Ordinal)));
        Assert.Contains("risposta del provider", reply, StringComparison.Ordinal);
        host.AssertNoCanaryAnywhere();
    }

    [Fact]
    public async Task chat_turn()
    {
        await using var host = await StartAsync();

        var reply = await host.ChatAsync("che ore sono");

        Assert.Equal(host.Model.Answer, JsonDocument.Parse(reply).RootElement.GetProperty("reply").GetString());
        Assert.NotEmpty(host.Model.Calls);
        Assert.Empty(host.Http.Requests);
        host.AssertNoCanaryAnywhere();
    }

    [Fact]
    public async Task memory_summary()
    {
        await using var host = await StartAsync();
        var conversationId = JsonDocument.Parse(await host.ChatAsync("Ciao, parliamo di backup")).RootElement.GetProperty("conversation_id").GetString();
        host.Model.EnqueueSummary("""{"summary":"Abbiamo parlato dei backup.","resume_point":"Scegliere la cartella."}""");

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, "/v1/assistant/working-memory/summaries", new { conversation_id = conversationId }));
        host.Seen.Add(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEmpty(host.Model.CallsOf(FakeChatClient.SummaryKind));
        host.AssertNoCanaryAnywhere();
    }

    [Fact]
    public async Task audit_ledger_scan()
    {
        await using var host = await StartAsync();
        await host.ChatAsync("fammi una ricerca approfondita sui database vettoriali");
        await host.ChatAsync("che ore sono");

        var ledger = host.Audit.ReadAll();

        Assert.Contains(ledger, r => r.Action.StartsWith("executor.", StringComparison.Ordinal));
        Assert.DoesNotContain(host.Canaries, c => JsonSerializer.Serialize(ledger).Contains(c, StringComparison.Ordinal));
        Assert.DoesNotContain(host.Canaries, c => TestDirectories.ReadSharedText(host.Paths.AuditLogPath).Contains(c, StringComparison.Ordinal));
        host.AssertNoCanaryAnywhere();
    }

    [Fact]
    public async Task a_provider_that_echoes_the_key_is_redacted_in_the_reply_and_everywhere_stored()
    {
        await using var host = await StartAsync(echoKey: true);

        var reply = await host.ChatAsync("fammi una ricerca approfondita sui database vettoriali");

        Assert.Single(host.Http.Requests, r => r.Headers.ContainsKey("x-api-key"));
        Assert.DoesNotContain(AnthropicCanary, reply, StringComparison.Ordinal);
        host.AssertNoCanaryAnywhere();
    }

    // ------------------------------------------------------------------ host

    private async Task<LeakHost> StartAsync(bool echoKey = false)
    {
        var model = new FakeChatClient();
        var http = new FakeExecutorHttp();
        if (echoKey)
        {
            http.Responder = _ => FakeExecutorHttp.AnthropicOk("risposta del provider, chiave " + AnthropicCanary);
        }
        else
        {
            http.Responder = _ => FakeExecutorHttp.AnthropicOk("risposta del provider");
        }

        var logs = new CapturingLoggerProvider();
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services =>
            {
                services.AddSingleton<IChatClient>(model);
                services.RemoveAll<ICodingAgentProviderAdapter>();
                services.AddSingleton<ICodingAgentProviderAdapter>(new FakeProviderAdapter(CodingAgentProvider.ClaudeCode, CodingAgentAvailability.Missing));
                services.AddSingleton<ICodingAgentProviderAdapter>(new FakeProviderAdapter(CodingAgentProvider.OpenAiCodex, CodingAgentAvailability.Missing));
                services.RemoveAll<IExecutorHttp>();
                services.AddSingleton<IExecutorHttp>(http);
                services.AddSingleton<ILoggerProvider>(logs);
            });
        await app.StartAsync();
        var credentials = app.Services.GetRequiredService<InfrastructureCredentialStore>();
        credentials.Set("anthropic.token", AnthropicCanary);
        credentials.Set("openai.token", OpenAiCanary);
        app.Services.GetRequiredService<BudgetService>().UpdateSettings(
            new BudgetSettingsUpdate(100m, "no_confirm", null, null, null, null, "Mac Studio", 0m), ExecutorRig.Owner, "corr-leak");
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new LeakHost(app, new Uri(address), app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken(), model, http, logs);
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public IReadOnlyCollection<string> Lines => _lines;

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _lines.Enqueue(formatter(state, exception) + (exception is null ? "" : " " + exception));

        public void Dispose()
        {
        }
    }

    private sealed class LeakHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;
        private readonly string _ownerToken;
        private readonly CapturingLoggerProvider _logs;

        public LeakHost(WebApplication app, Uri address, string ownerToken, FakeChatClient model, FakeExecutorHttp http, CapturingLoggerProvider logs)
        {
            _app = app;
            _ownerToken = ownerToken;
            _logs = logs;
            Model = model;
            Http = http;
            _client = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromSeconds(60) };
            Canaries = [AnthropicCanary, OpenAiCanary, ownerToken];
        }

        public FakeChatClient Model { get; }

        public FakeExecutorHttp Http { get; }

        public string[] Canaries { get; }

        /// <summary>Every response body the host sent back.</summary>
        public ConcurrentBag<string> Seen { get; } = [];

        public AssistantDataPaths Paths => _app.Services.GetRequiredService<AssistantDataPaths>();

        public AuditLedger Audit => _app.Services.GetRequiredService<AuditLedger>();

        public HttpRequestMessage Request(HttpMethod method, string path, object? json = null)
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _ownerToken);
            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            if (json is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(json), Encoding.UTF8, "application/json");
            }

            return request;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            using (request)
            {
                return await _client.SendAsync(request, cts.Token);
            }
        }

        /// <summary>One chat turn; returns the response body (also recorded in <see cref="Seen"/>).</summary>
        public async Task<string> ChatAsync(string text)
        {
            using var response = await SendAsync(Request(HttpMethod.Post, "/v1/assistant/chat", new { text }));
            var body = await response.Content.ReadAsStringAsync();
            Seen.Add(body);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return body;
        }

        public IReadOnlyList<FakeChatCall> CallsOf(string kind) => Model.CallsOf(kind);

        /// <summary>
        /// Prompts, replies, audit, logs, string forms and every file of the data directory except the two stores that must hold a
        /// secret (provider keys, owner token): none may contain a canary.
        /// </summary>
        public void AssertNoCanaryAnywhere()
        {
            Assert.True(_logs.Lines.Count > 0, "the log capture saw nothing: the log check would be vacuous");
            // Locked snapshots (CallsOf takes the fake's lock): enumerating the raw Calls list races a model call still being recorded. Every call
            // has exactly one of these four kinds (anything unrecognised counts as an answer), so nothing is left out.
            var modelCalls = new[] { FakeChatClient.ClassifierKind, FakeChatClient.PlanKind, FakeChatClient.AnswerKind, FakeChatClient.SummaryKind }.SelectMany(Model.CallsOf);
            var prompts = string.Join('\n', modelCalls.SelectMany(c => c.Messages).Select(m => m.Text ?? ""));
            var surfaces = new Dictionary<string, string>
            {
                ["model prompts"] = prompts,
                ["audit ledger"] = JsonSerializer.Serialize(Audit.ReadAll()),
                ["logs"] = string.Join('\n', _logs.Lines),
                ["replies"] = string.Join('\n', Seen),
                ["request objects"] = string.Join('\n', Http.Requests.Select(r => r.ToString() + r.Url + r.Body)),
            };
            var root = _app.Services.GetRequiredService<AssistantDataPaths>().RootDirectory;
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(file);
                if (name is "infrastructure-credentials.json" or AssistantDataPaths.OwnerTokenFileName)
                {
                    continue;
                }

                // The SQLite -shm file is the WAL index (page numbers, frame counters, checksums), never row data, and Windows holds
                // byte-range locks on it while a connection is open, so reading it fails (CI windows-latest 2026-10-22). The -wal file,
                // which does carry row data, is still read.
                if (name.EndsWith("-shm", StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(stream, Encoding.Latin1);
                    surfaces["file " + Path.GetRelativePath(root, file)] = reader.ReadToEnd();
                }
                catch (FileNotFoundException) when (name.EndsWith("-wal", StringComparison.Ordinal) || name.EndsWith("-shm", StringComparison.Ordinal) || name.EndsWith("-journal", StringComparison.Ordinal))
                {
                    // A SQLite -wal/-shm file can vanish between the listing and the open (checkpoint on close): a file that no longer exists holds no canary.
                }
            }

            Assert.Contains(surfaces.Keys, k => k.StartsWith("file ", StringComparison.Ordinal));
            foreach (var (surface, text) in surfaces)
            {
                foreach (var canary in Canaries)
                {
                    Assert.False(text.Contains(canary, StringComparison.Ordinal), "a canary leaked into: " + surface);
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
