using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Tests.Research;

/// <summary>
/// TASK-045b slice 2: <c>/v1/assistant/research</c> on an in-process Kestrel host (ephemeral port, temp data root). The fetcher is
/// replaced by a fake that still asks the real <c>research.web</c> policy, so no test touches the network.
/// </summary>
[Trait("Category", "Slow")]
public sealed class ResearchEndpointsTests : IDisposable
{
    private const string Base = "/v1/assistant/research";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-research-api-" + Guid.NewGuid().ToString("n"));

    public ResearchEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    /// <summary>Holds every fetch until opened (or until the run is cancelled).</summary>
    private sealed class Gate
    {
        private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Open() => _open.TrySetResult();

        public Task WaitAsync(CancellationToken ct) => _open.Task.WaitAsync(ct);
    }

    private sealed class HostFetcher(SafeWebFetcher real, string quarantineDirectory, Gate? gate) : IWebFetcher
    {
        public bool IsResearchAllowed(string actor) => real.IsResearchAllowed(actor);

        public async Task<WebFetchResult> FetchAsync(Uri url, string actor, CancellationToken cancellationToken = default)
        {
            if (gate is not null)
                await gate.WaitAsync(cancellationToken);

            var bytes = Encoding.UTF8.GetBytes($"<html><title>Titolo {url.Host}</title><body><p>Testo di {url.AbsolutePath}</p></body></html>");
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            Directory.CreateDirectory(quarantineDirectory);
            var path = Path.Combine(quarantineDirectory, sha + ".bin");
            await File.WriteAllBytesAsync(path, bytes, cancellationToken);
            return new WebFetchResult(new Uri(url.GetLeftPart(UriPartial.Path)), 200, "text/html", bytes.Length, sha, path);
        }
    }

    private async Task<TestHost> StartAsync(Gate? gate = null, bool fakeFetcher = true)
    {
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: fakeFetcher
                ? services => services.Replace(ServiceDescriptor.Singleton<IWebFetcher>(sp =>
                    new HostFetcher(sp.GetRequiredService<SafeWebFetcher>(), Path.Combine(_dataRoot, "fake-quarantine"), gate)))
                : null);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new TestHost(app, new Uri(address));
    }

    /// <summary>The same approval a real owner gives: research.web for the actor "owner" (the label of an owner command).</summary>
    private void ApproveResearch()
    {
        var approvals = new FileCapabilityApprovalStore(new AssistantDataPaths(_dataRoot));
        var approval = approvals.Create(new CapabilityRequest(CapabilityIds.ResearchWeb, "owner", SafeWebFetcher.ApprovalReason));
        Assert.True(approvals.Approve(approval.ApprovalId, "owner"));
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static string Body(string question, params string[] urls) =>
        JsonSerializer.Serialize(new { question, urls });

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static async Task<string> StartRunAsync(HttpClient client, string question, params string[] urls)
    {
        using var response = await client.PostAsync(Base, Json(Body(question, urls)));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetString()!;
    }

    private static async Task<JsonElement> WaitForAsync(HttpClient client, string id, Func<JsonElement, bool> predicate)
    {
        using var deadline = new CancellationTokenSource(Timeout);
        while (true)
        {
            using var response = await client.GetAsync($"{Base}/{id}", deadline.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var run = await ReadJsonAsync(response);
            if (predicate(run))
                return run;
            await Task.Delay(25, deadline.Token);
        }
    }

    private static Task<JsonElement> WaitTerminalAsync(HttpClient client, string id) =>
        WaitForAsync(client, id, run => run.GetProperty("status").GetString() is "completed" or "failed" or "cancelled");

    private sealed record SseEvent(string Name, JsonElement Envelope);

    /// <summary>Reads the stream until the server ends it; fails after the timeout so a stream that never closes cannot hang the run.</summary>
    private static async Task<(List<SseEvent> Events, string Raw)> ReadSseToEndAsync(HttpResponseMessage response)
    {
        using var deadline = new CancellationTokenSource(Timeout);
        await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var raw = new StringBuilder();
        var events = new List<SseEvent>();
        string? name = null;
        string? data = null;
        while (await reader.ReadLineAsync(deadline.Token) is { } line)
        {
            raw.Append(line).Append('\n');
            if (line.StartsWith("event: ", StringComparison.Ordinal))
            {
                name = line[7..];
            }
            else if (line.StartsWith("data: ", StringComparison.Ordinal))
            {
                data = line[6..];
            }
            else if (line.Length == 0 && name is not null)
            {
                using var document = JsonDocument.Parse(data ?? "{}");
                events.Add(new SseEvent(name, document.RootElement.Clone()));
                name = null;
                data = null;
            }
        }

        return (events, raw.ToString());
    }

    private static string[] PhasesOf(IEnumerable<SseEvent> events) =>
        events.Where(e => e.Name == "research.phase_changed").Select(e => e.Envelope.GetProperty("data").GetProperty("phase").GetString()!).ToArray();

    [Fact]
    public async Task PostRefusedWhenCapabilityOff()
    {
        // Production defaults: the real fetcher over an approval store that never granted research.web.
        await using var host = await StartAsync(fakeFetcher: false);
        using var client = host.Client();

        using var response = await client.PostAsync(Base, Json(Body("Che cosa dice la pagina?", "https://example.com/")));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal("capability_disabled", body.GetProperty("error").GetString());
        Assert.Equal(0, host.Services.GetRequiredService<ResearchStore>().CountRuns());
    }

    [Fact]
    public async Task PostRunsAndGetReturnsSources()
    {
        ApproveResearch();
        await using var host = await StartAsync();
        using var client = host.Client();

        using var post = await client.PostAsync(Base, Json(Body("Che cosa dice la pagina?", "https://example.com/a?token=abc", "https://example.org/b")));

        Assert.Equal(HttpStatusCode.Accepted, post.StatusCode);
        var started = await ReadJsonAsync(post);
        var id = started.GetProperty("id").GetString()!;
        Assert.StartsWith("res_", id, StringComparison.Ordinal);
        Assert.Equal("research", started.GetProperty("kind").GetString());
        Assert.Equal("queued", started.GetProperty("status").GetString());
        Assert.Equal($"{Base}/{id}", post.Headers.Location?.OriginalString);

        var run = await WaitTerminalAsync(client, id);

        Assert.Equal("completed", run.GetProperty("status").GetString());
        Assert.Equal("done", run.GetProperty("phase").GetString());
        Assert.Equal("owner_urls", run.GetProperty("provider").GetString());
        Assert.Equal(JsonValueKind.Null, run.GetProperty("error").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, run.GetProperty("completed_at").ValueKind);
        Assert.Equal(2, run.GetProperty("counts").GetProperty("requested").GetInt32());
        Assert.Equal(2, run.GetProperty("counts").GetProperty("extracted").GetInt32());
        var sources = run.GetProperty("sources").EnumerateArray().ToArray();
        Assert.Equal(["https://example.com/a", "https://example.org/b"], sources.Select(s => s.GetProperty("url").GetString()));
        Assert.Equal(["example.com", "example.org"], sources.Select(s => s.GetProperty("domain").GetString()));
        Assert.All(sources, s =>
        {
            Assert.Equal("extracted", s.GetProperty("status").GetString());
            Assert.Equal(64, s.GetProperty("sha256").GetString()!.Length);
            Assert.True(s.GetProperty("text_chars").GetInt32() > 0);
            Assert.False(s.TryGetProperty("excerpt", out _));
        });
        Assert.Equal("Titolo example.com", sources[0].GetProperty("title").GetString());
    }

    public static TheoryData<string, string> Routes => new()
    {
        { "POST", Base },
        { "GET", $"{Base}/res_0000" },
        { "GET", $"{Base}/res_0000/report" },
        { "GET", $"{Base}/res_0000/events" },
        { "POST", $"{Base}/res_0000/cancel" },
    };

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task NonOwnerForbidden(string method, string path)
    {
        ApproveResearch();
        await using var host = await StartAsync();
        foreach (var origin in new[] { "self_initiative", "untrusted_content" })
        {
            using var client = host.Client(origin: origin);
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            if (method == "POST")
                request.Content = Json(Body("domanda", "https://example.com/"));

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.Contains("owner_command", body, StringComparison.Ordinal);
        }

        Assert.Equal(0, host.Services.GetRequiredService<ResearchStore>().CountRuns());
    }

    [Fact]
    public async Task EveryRouteWithoutBearerIs401()
    {
        await using var host = await StartAsync();
        using var client = host.Client(bearer: false);

        using var post = await client.PostAsync(Base, Json(Body("domanda", "https://example.com/")));
        using var events = await client.GetAsync($"{Base}/res_0000/events", HttpCompletionOption.ResponseHeadersRead);

        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, events.StatusCode);
    }

    [Fact]
    public async Task QueryOnlyWithoutProvider409()
    {
        ApproveResearch();
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.PostAsync(Base, Json(Body("Che cosa dice la pagina?")));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal("search_provider_not_configured", body.GetProperty("error").GetString());
        Assert.Contains("Fornitore di ricerca non configurato", body.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, host.Services.GetRequiredService<ResearchStore>().CountRuns());
    }

    public static TheoryData<string, string> InvalidBodies()
    {
        var tooMany = JsonSerializer.Serialize(new { question = "q", urls = Enumerable.Range(0, 11).Select(i => $"https://example.com/{i}").ToArray() });
        return new TheoryData<string, string>
        {
            { """{"question":"q","urls":["ftp://example.com/x"]}""", "invalid_url" },
            { """{"question":"q","urls":["not a url"]}""", "invalid_url" },
            { """{"question":"q","urls":["https://user:pw@example.com/"]}""", "invalid_url" },
            { tooMany, "too_many_sources" },
            { """{"question":"   ","urls":["https://example.com/"]}""", "invalid_question" },
            { """{"urls":["https://example.com/"]}""", "invalid_question" },
            { """{"question":""", "invalid_body" },
            { """{"question":5}""", "invalid_body" },
            { """{"question":"q","urls":"https://example.com/"}""", "invalid_body" },
            { "[]", "invalid_body" },
            { "null", "invalid_body" },
        };
    }

    [Theory]
    [MemberData(nameof(InvalidBodies))]
    public async Task InvalidRequests400(string body, string code)
    {
        ApproveResearch();
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.PostAsync(Base, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(0, host.Services.GetRequiredService<ResearchStore>().CountRuns());
    }

    [Fact]
    public async Task NonJsonBodyIs415()
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.PostAsync(Base, new StringContent("question=q", Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal("unsupported_media_type", (await ReadJsonAsync(response)).GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("bogus")]
    [InlineData("utf-7")]
    public async Task UnsupportedBodyCharsetIs400(string charset)
    {
        ApproveResearch();
        await using var host = await StartAsync();
        using var client = host.Client();
        using var content = new ByteArrayContent(Encoding.UTF8.GetBytes(Body("Che cosa dice la pagina?", "https://example.com/")));
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=" + charset);

        using var response = await client.PostAsync(Base, content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_body", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(0, host.Services.GetRequiredService<ResearchStore>().CountRuns());
    }

    [Fact]
    public async Task BodyOverTheCapByContentLengthIs400()
    {
        ApproveResearch();
        await using var host = await StartAsync();
        using var client = host.Client();
        var padding = new string('x', 70 * 1024);

        using var response = await client.PostAsync(Base, Json(Body(padding, "https://example.com/")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_body", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(0, host.Services.GetRequiredService<ResearchStore>().CountRuns());
    }

    /// <summary>A body whose length is unknown up front, so the client sends it chunked.</summary>
    private sealed class ChunkedJsonContent(byte[] bytes) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            await stream.WriteAsync(bytes);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Fact]
    public async Task ChunkedBodyOverTheCapIs400()
    {
        ApproveResearch();
        await using var host = await StartAsync();
        using var client = host.Client();
        using var content = new ChunkedJsonContent(Encoding.UTF8.GetBytes(Body(new string('x', 70 * 1024), "https://example.com/")));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using var response = await client.PostAsync(Base, content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_body", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(0, host.Services.GetRequiredService<ResearchStore>().CountRuns());
    }

    [Fact]
    public async Task FullQueueIs429AndStoresNoRun()
    {
        ApproveResearch();
        var gate = new Gate();
        await using var host = await StartAsync(gate);
        using var client = host.Client();
        var max = new ResearchOptions().MaxActiveRuns;
        for (var i = 0; i < max; i++)
            await StartRunAsync(client, "domanda", $"https://example.com/{i}");
        var store = host.Services.GetRequiredService<ResearchStore>();
        Assert.Equal(max, store.CountRuns());

        using var response = await client.PostAsync(Base, Json(Body("una in piu", "https://example.com/extra")));

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("queue_full", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(max, store.CountRuns());
        gate.Open();
    }

    [Fact]
    public async Task UnknownRunIs404OnEveryRoute()
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        foreach (var (method, path) in new[]
        {
            (HttpMethod.Get, $"{Base}/res_unknown"),
            (HttpMethod.Get, $"{Base}/res_unknown/report"),
            (HttpMethod.Get, $"{Base}/res_unknown/events"),
            (HttpMethod.Post, $"{Base}/res_unknown/cancel"),
        })
        {
            using var request = new HttpRequestMessage(method, path);
            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("not_found", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        }
    }

    [Fact]
    public async Task EventsStreamPhasesAndCompletes()
    {
        ApproveResearch();
        var gate = new Gate();
        await using var host = await StartAsync(gate);
        using var client = host.Client();
        var id = await StartRunAsync(client, "Che cosa dice la pagina?", "https://example.com/a");

        using var response = await client.GetAsync($"{Base}/{id}/events", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        // The headers are out, so the stream is subscribed: now let the run go on.
        gate.Open();
        var (events, raw) = await ReadSseToEndAsync(response);

        Assert.StartsWith(": connected\n", raw, StringComparison.Ordinal);
        Assert.All(events, e => Assert.Equal(id, e.Envelope.GetProperty("subject").GetString()));
        Assert.All(events, e => Assert.StartsWith("research.", e.Name, StringComparison.Ordinal));
        Assert.Equal("research.phase_changed", events[0].Name); // the snapshot comes first
        Assert.Equal(id, events[0].Envelope.GetProperty("data").GetProperty("run_id").GetString());
        Assert.Equal("research.completed", events[^1].Name);
        Assert.Equal(1, events.Count(e => e.Name == "research.completed"));
        var order = new[] { "plan", "fetch", "extract", "report", "done" };
        var phases = PhasesOf(events).Select(p => Array.IndexOf(order, p)).ToArray();
        Assert.DoesNotContain(-1, phases);
        Assert.Equal(phases.Order(), phases); // never goes back
        Assert.Equal("done", PhasesOf(events)[^1]);
        Assert.Equal("completed", events[^1].Envelope.GetProperty("data").GetProperty("status").GetString());
        Assert.Equal(1, events[^1].Envelope.GetProperty("data").GetProperty("counts").GetProperty("extracted").GetInt32());
    }

    [Fact]
    public async Task EventsAreScopedToTheirRun()
    {
        ApproveResearch();
        var gate = new Gate();
        await using var host = await StartAsync(gate);
        using var client = host.Client();
        var first = await StartRunAsync(client, "prima", "https://example.com/first");
        var second = await StartRunAsync(client, "seconda", "https://example.com/second");

        // The second run waits behind the first one, so the first one's events are published while this stream is open.
        using var response = await client.GetAsync($"{Base}/{second}/events", HttpCompletionOption.ResponseHeadersRead);
        gate.Open();
        var (events, raw) = await ReadSseToEndAsync(response);
        await WaitTerminalAsync(client, first);

        Assert.NotEmpty(events);
        Assert.All(events, e => Assert.Equal(second, e.Envelope.GetProperty("subject").GetString()));
        Assert.DoesNotContain(first, raw, StringComparison.Ordinal);
        Assert.Equal("research.completed", events[^1].Name);
    }

    [Fact]
    public async Task EventsOnTerminalRunEndsImmediately()
    {
        ApproveResearch();
        await using var host = await StartAsync();
        using var client = host.Client();
        var id = await StartRunAsync(client, "Che cosa dice la pagina?", "https://example.com/a");
        await WaitTerminalAsync(client, id);

        using var response = await client.GetAsync($"{Base}/{id}/events", HttpCompletionOption.ResponseHeadersRead);
        var (events, _) = await ReadSseToEndAsync(response);

        Assert.Equal(["research.phase_changed", "research.completed"], events.Select(e => e.Name));
        var phase = events[0].Envelope.GetProperty("data");
        Assert.Equal(("done", "completed"), (phase.GetProperty("phase").GetString(), phase.GetProperty("status").GetString()));
        Assert.Equal(1, events[1].Envelope.GetProperty("data").GetProperty("counts").GetProperty("requested").GetInt32());
    }

    [Fact]
    public async Task CancelRun()
    {
        ApproveResearch();
        var gate = new Gate(); // never opened: the fetch blocks until the run is cancelled
        await using var host = await StartAsync(gate);
        using var client = host.Client();
        var id = await StartRunAsync(client, "Che cosa dice la pagina?", "https://example.com/a");
        await WaitForAsync(client, id, run => run.GetProperty("phase").GetString() == "fetch");

        using var cancel = await client.PostAsync($"{Base}/{id}/cancel", null);

        Assert.Equal(HttpStatusCode.Accepted, cancel.StatusCode);
        var accepted = await ReadJsonAsync(cancel);
        Assert.Equal(id, accepted.GetProperty("id").GetString());
        var run = await WaitTerminalAsync(client, id);
        Assert.Equal("cancelled", run.GetProperty("status").GetString());
        Assert.Equal("cancelled", run.GetProperty("sources")[0].GetProperty("reject_reason").GetString());

        using var again = await client.PostAsync($"{Base}/{id}/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("not_cancellable", (await ReadJsonAsync(again)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task ReportFormats()
    {
        ApproveResearch();
        var gate = new Gate();
        await using var host = await StartAsync(gate);
        using var client = host.Client();
        var id = await StartRunAsync(client, "Che cosa dice la pagina?", "https://example.com/a?token=abc");
        await WaitForAsync(client, id, run => run.GetProperty("phase").GetString() == "fetch");

        using var early = await client.GetAsync($"{Base}/{id}/report");
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Equal("not_ready", (await ReadJsonAsync(early)).GetProperty("error").GetString());

        gate.Open();
        await WaitTerminalAsync(client, id);

        using var asJson = await client.GetAsync($"{Base}/{id}/report");
        Assert.Equal(HttpStatusCode.OK, asJson.StatusCode);
        var report = await ReadJsonAsync(asJson);
        Assert.Equal("rz.data.research_report", report.GetProperty("schema").GetString());
        Assert.Equal(id, report.GetProperty("run_id").GetString());
        Assert.Equal("https://example.com/a", report.GetProperty("sources")[0].GetProperty("url").GetString());

        using var asMarkdown = await client.GetAsync($"{Base}/{id}/report?format=md");
        Assert.Equal(HttpStatusCode.OK, asMarkdown.StatusCode);
        Assert.Equal("text/markdown", asMarkdown.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", asMarkdown.Content.Headers.ContentType?.CharSet);
        var markdown = await asMarkdown.Content.ReadAsStringAsync();
        Assert.Matches(@"<<untrusted:source-1:[0-9a-f]{16}>>", markdown);
        Assert.Matches(@"<</untrusted:source-1:[0-9a-f]{16}>>", markdown);
        Assert.DoesNotContain("token=abc", markdown, StringComparison.Ordinal);

        using var explicitJson = await client.GetAsync($"{Base}/{id}/report?format=json");
        Assert.Equal(HttpStatusCode.OK, explicitJson.StatusCode);

        using var xml = await client.GetAsync($"{Base}/{id}/report?format=xml");
        Assert.Equal(HttpStatusCode.BadRequest, xml.StatusCode);
    }

    [Fact]
    public async Task ReportOfCancelledRunIs404NoReport()
    {
        ApproveResearch();
        var gate = new Gate();
        await using var host = await StartAsync(gate);
        using var client = host.Client();
        var id = await StartRunAsync(client, "Che cosa dice la pagina?", "https://example.com/a");
        await WaitForAsync(client, id, run => run.GetProperty("phase").GetString() == "fetch");
        using var cancel = await client.PostAsync($"{Base}/{id}/cancel", null);
        await WaitTerminalAsync(client, id);

        using var response = await client.GetAsync($"{Base}/{id}/report");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("no_report", (await ReadJsonAsync(response)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task NoQuestionOrQueryInEventsOrErrors()
    {
        ApproveResearch();
        var gate = new Gate();
        await using var host = await StartAsync(gate);
        using var client = host.Client();
        var bodies = new List<string>();

        // 4xx bodies: nothing the owner typed comes back.
        foreach (var (content, expected) in new[]
        {
            (Body("segreto-XYZ"), HttpStatusCode.Conflict),
            (Body("segreto-XYZ", "ftp://user:pw@example.com/?token=abc&q=segreto-XYZ"), HttpStatusCode.BadRequest),
            ("""{"question":"segreto-XYZ","urls":""", HttpStatusCode.BadRequest),
            (Body(new string('x', 5000) + "segreto-XYZ", "https://example.com/?token=abc"), HttpStatusCode.BadRequest),
        })
        {
            using var rejected = await client.PostAsync(Base, Json(content));
            Assert.Equal(expected, rejected.StatusCode);
            bodies.Add(await rejected.Content.ReadAsStringAsync());
        }

        var id = await StartRunAsync(client, "segreto-XYZ", "https://example.com/p?token=abc#frag");
        using var stream = await client.GetAsync($"{Base}/{id}/events", HttpCompletionOption.ResponseHeadersRead);
        gate.Open();
        var (events, raw) = await ReadSseToEndAsync(stream);
        Assert.Equal("research.completed", events[^1].Name);
        bodies.Add(raw);
        await WaitTerminalAsync(client, id);
        using var state = await client.GetAsync($"{Base}/{id}");
        bodies.Add(await state.Content.ReadAsStringAsync());
        using var missing = await client.GetAsync($"{Base}/res_missing");
        bodies.Add(await missing.Content.ReadAsStringAsync());

        Assert.All(bodies, body =>
        {
            Assert.DoesNotContain("segreto-XYZ", body, StringComparison.Ordinal);
            Assert.DoesNotContain("token=abc", body, StringComparison.Ordinal);
            Assert.DoesNotContain("pw@", body, StringComparison.Ordinal);
            Assert.DoesNotContain(host.Token, body, StringComparison.Ordinal);
        });
    }

    private sealed class TestHost(WebApplication app, Uri baseAddress) : IAsyncDisposable
    {
        public IServiceProvider Services => app.Services;

        public string Token => app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();

        public HttpClient Client(bool bearer = true, string? origin = "owner_command")
        {
            var client = new HttpClient { BaseAddress = baseAddress };
            if (bearer)
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);

            if (origin is not null)
            {
                client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
                client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            }

            return client;
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
