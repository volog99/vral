using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.RyzhukOs;
using static Ryzhuk.Assistant.Tests.Autonomy.MissionLimitsTestSupport;

namespace Ryzhuk.Assistant.Tests.Missions;

internal sealed class ScriptedChat(Func<int, RyzhukOsChatResponse> next, List<string>? requests = null) : HttpMessageHandler
{
    private int _calls;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // FLAKE-LOAD: the host's own loops (permission sync PUT /permissions, audit replication POST /audit) share this client. Only the
        // model call runs the script, so its side effects and its call counter never depend on when a background request lands.
        if (request.Method != HttpMethod.Post || request.RequestUri?.AbsolutePath.EndsWith("/models/chat", StringComparison.Ordinal) != true)
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        }

        if (requests is not null && request.Content is not null)
        {
            var body = await request.Content.ReadAsStringAsync(cancellationToken);
            lock (requests)
            {
                requests.Add(body);
            }
        }

        var json = JsonSerializer.Serialize(next(Interlocked.Increment(ref _calls)), RyzhukJson.Options);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}

internal sealed class RunnerHost : IAsyncDisposable
{
    private readonly HttpClient _http;

    private RunnerHost(string root, string work, WebApplication app, HttpClient http)
    {
        Root = root;
        Work = work;
        App = app;
        _http = http;
    }

    public string Root { get; }

    public string Work { get; }

    public WebApplication App { get; }

    public T Service<T>() where T : notnull => App.Services.GetRequiredService<T>();

    public static RunnerHost Create(Func<int, RyzhukOsChatResponse>? script, List<string>? requests = null, Action<IServiceCollection>? extraServices = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-runner-" + Guid.NewGuid().ToString("n"));
        var work = Path.Combine(root, "work");
        Directory.CreateDirectory(work);
        TestPeerToken.Write(Path.Combine(root, "ryzhuk_os_peer.token"), "test-peer-token-audit-red");
        var http = new HttpClient(new ScriptedChat(script ?? (_ => throw new InvalidOperationException("no model call expected")), requests)) { Timeout = Timeout.InfiniteTimeSpan };
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: root,
            portOverride: 0,
            configureServices: services =>
            {
                services.Replace(ServiceDescriptor.Singleton(sp => new RyzhukOsAdapterClient(
                    sp.GetRequiredService<RyzhukOsPeerTokenStore>(),
                    sp.GetRequiredService<RyzhukOsReachabilityTracker>(),
                    http,
                    baseUrl: "http://127.0.0.1:1")));
                extraServices?.Invoke(services);
            });
        app.Services.GetRequiredService<MissionLimitsStore>().Save(GenerousCaps);
        return new RunnerHost(root, work, app, http);
    }

    public MissionRecord Seed(string id, int? maxSteps = null, string? goal = null)
    {
        var record = NewRecord(Iso(DateTimeOffset.UtcNow), id) with { WorkingFolder = Work, MaxSteps = maxSteps, Goal = goal ?? NewRecord(Iso(DateTimeOffset.UtcNow), id).Goal };
        Service<MissionStore>().Save(record);
        return record;
    }

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        _http.Dispose();
        TestDirectories.DeleteRecursive(Root);
    }
}

internal static class RunnerScript
{
    internal static RyzhukOsToolCall ReadCall(string id, string path) => new()
    {
        Id = id,
        Function = new RyzhukOsToolCallFunction { Name = "fs.read", Arguments = JsonSerializer.Serialize(new { path }) },
    };

    internal static RyzhukOsChatResponse TwoReads() => new()
    {
        Message = new RyzhukOsChatMessage { Role = "assistant", ToolCalls = [ReadCall("call-a", "a.txt"), ReadCall("call-b", "b.txt")] },
    };
}
