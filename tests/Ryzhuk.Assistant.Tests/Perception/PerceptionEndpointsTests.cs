using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Perception;
using Ryzhuk.Assistant.Core.Perception.Fakes;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Tests.Perception;

/// <summary>TASK-025: the owner's perception routes on an in-process Kestrel host (ephemeral port, temp data root) with fake providers.</summary>
[Trait("Category", "Slow")]
public sealed class PerceptionEndpointsTests : IDisposable
{
    private const string Api = "/v1/assistant";
    private const string Sentinel = "SENTINEL-WINDOW-TITLE-77c1";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-perception-api-" + Guid.NewGuid().ToString("n"));

    public PerceptionEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    [Fact]
    public async Task DefaultHost_BothCapabilitiesAreOff_AndListingIsRefused()
    {
        await using var host = await StartAsync();

        var caps = await ReadAsync(await host.SendAsync(HttpMethod.Get, Api + "/perception/capabilities"));
        var windows = await ReadAsync(await host.SendAsync(HttpMethod.Get, Api + "/perception/windows"));
        var processes = await ReadAsync(await host.SendAsync(HttpMethod.Get, Api + "/perception/processes"));

        Assert.False(caps.GetProperty("processes").GetProperty("enabled").GetBoolean());
        Assert.False(caps.GetProperty("windows").GetProperty("enabled").GetBoolean());
        Assert.False(windows.GetProperty("ok").GetBoolean());
        Assert.Equal("capability_off", windows.GetProperty("code").GetString());
        Assert.Equal("capability_off", processes.GetProperty("code").GetString());
        Assert.Equal(0, ((FakeWindowProvider)host.Services.GetRequiredService<IWindowProvider>()).CallCount);
    }

    [Fact]
    public async Task Switch_ThenList_ReturnsTheDataMarkedUntrusted_AndSwitchOffClosesItAgain()
    {
        await using var host = await StartAsync();
        ((FakeWindowProvider)host.Services.GetRequiredService<IWindowProvider>()).Items = [new(4, Sentinel, true)];

        using var on = await host.SendAsync(HttpMethod.Put, Api + "/perception/capabilities/windows", Json("""{"enabled":true}"""));
        var listed = await ReadAsync(await host.SendAsync(HttpMethod.Get, Api + "/perception/windows"));
        var again = await host.SendAsync(HttpMethod.Put, Api + "/perception/capabilities/windows", Json("""{"enabled":true}"""));
        using var off = await host.SendAsync(HttpMethod.Put, Api + "/perception/capabilities/windows", Json("""{"enabled":false}"""));
        var closed = await ReadAsync(await host.SendAsync(HttpMethod.Get, Api + "/perception/windows"));

        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.True(listed.GetProperty("ok").GetBoolean());
        Assert.True(listed.GetProperty("untrusted").GetBoolean());
        Assert.Equal(Sentinel, listed.GetProperty("windows")[0].GetProperty("title").GetString());
        Assert.False(closed.GetProperty("ok").GetBoolean());
        Assert.DoesNotContain(host.Audit, a => (a.Detail ?? "").Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Switch_EmergencyStop_Gives409()
    {
        await using var host = await StartAsync();
        using var stop = await host.SendAsync(HttpMethod.Post, Api + "/emergency-stop");
        Assert.Equal(HttpStatusCode.OK, stop.StatusCode);

        using var on = await host.SendAsync(HttpMethod.Put, Api + "/perception/capabilities/processes", Json("""{"enabled":true}"""));

        Assert.Equal(HttpStatusCode.Conflict, on.StatusCode);
    }

    public static TheoryData<string, string, string, string> NonOwnerOrigins() => new()
    {
        { "self_initiative", "local_cli", "GET", "/perception/capabilities" },
        { "self_initiative", "local_cli", "PUT", "/perception/capabilities/windows" },
        { "self_initiative", "local_cli", "GET", "/perception/processes" },
        { "self_initiative", "local_cli", "GET", "/perception/windows" },
        { "owner_command", "voice", "PUT", "/perception/capabilities/processes" },
        { "owner_command", "voice", "GET", "/perception/windows" },
    };

    [Theory]
    [MemberData(nameof(NonOwnerOrigins))]
    public async Task Endpoints_RequireOwner(string origin, string channel, string method, string route)
    {
        await using var host = await StartAsync();

        using var request = host.Request(new HttpMethod(method), Api + route, origin, channel, asr: channel == "voice" ? "0.10" : null);
        if (method == "PUT")
        {
            request.Content = Json("""{"enabled":true}""");
        }

        using var response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(host.Services.GetRequiredService<PerceptionSwitch>().GetState(PerceptionKind.Windows).Enabled);
        Assert.False(host.Services.GetRequiredService<PerceptionSwitch>().GetState(PerceptionKind.Processes).Enabled);
        Assert.Equal(0, ((FakeWindowProvider)host.Services.GetRequiredService<IWindowProvider>()).CallCount);
        Assert.DoesNotContain(host.Audit, a => a.Action.StartsWith("perception.", StringComparison.Ordinal) || a.Action.StartsWith("capability.perception_", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Endpoints_WithoutOrWithAWrongBearer_AreUnauthorized()
    {
        await using var host = await StartAsync();

        foreach (var (method, route) in new[] { (HttpMethod.Get, "/perception/capabilities"), (HttpMethod.Put, "/perception/capabilities/windows"), (HttpMethod.Get, "/perception/processes"), (HttpMethod.Get, "/perception/windows") })
        {
            using var none = host.Request(method, Api + route, bearer: false);
            using var wrong = host.Request(method, Api + route, bearer: false);
            wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-the-token");
            Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.SendAsync(none)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.SendAsync(wrong)).StatusCode);
        }
    }

    [Theory]
    [InlineData("""{"enabled":"yes"}""")]
    [InlineData("""{}""")]
    [InlineData("""not json""")]
    [InlineData("""{"enabled":true""")]
    public async Task Switch_MalformedBody_Gives400AndChangesNothing(string body)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(HttpMethod.Put, Api + "/perception/capabilities/windows", Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(host.Services.GetRequiredService<PerceptionSwitch>().GetState(PerceptionKind.Windows).Enabled);
    }

    [Fact]
    public async Task Switch_HostileRequests_AreRefusedAndChangeNothing()
    {
        await using var host = await StartAsync();
        var route = Api + "/perception/capabilities/windows";

        using var oversize = await host.SendAsync(HttpMethod.Put, route, Json("{\"enabled\":true,\"pad\":\"" + new string('x', 5000) + "\"}"));
        using var plain = await host.SendAsync(HttpMethod.Put, route, new StringContent("""{"enabled":true}""", Encoding.UTF8, "text/plain"));
        var bogusCharset = new StringContent("""{"enabled":true}""", Encoding.UTF8);
        bogusCharset.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=utf-7");
        using var charset = await host.SendAsync(HttpMethod.Put, route, bogusCharset);
        using var unknownKind = await host.SendAsync(HttpMethod.Put, Api + "/perception/capabilities/screen", Json("""{"enabled":true}"""));
        using var controlKind = await host.SendAsync(HttpMethod.Put, Api + "/perception/capabilities/win%00dows", Json("""{"enabled":true}"""));

        Assert.Contains(oversize.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.RequestEntityTooLarge, HttpStatusCode.UnsupportedMediaType });
        Assert.Contains(plain.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.UnsupportedMediaType });
        Assert.Contains(charset.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.UnsupportedMediaType });
        Assert.Equal(HttpStatusCode.NotFound, unknownKind.StatusCode);
        Assert.Contains(controlKind.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.BadRequest });
        Assert.False(host.Services.GetRequiredService<PerceptionSwitch>().GetState(PerceptionKind.Windows).Enabled);
    }

    // ------------------------------------------------------------------ host

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.Clone();
        }
    }

    private async Task<PerceptionHost> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new PerceptionHost(app, new Uri(address));
    }

    private sealed class PerceptionHost(WebApplication app, Uri baseAddress) : IAsyncDisposable
    {
        public HttpClient Client { get; } = new() { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };

        public IServiceProvider Services => app.Services;

        public IReadOnlyList<AuditRecord> Audit => app.Services.GetRequiredService<AuditLedger>().ReadAll();

        public HttpRequestMessage Request(HttpMethod method, string path, string origin = "owner_command", string channel = "local_cli", string? asr = null, bool bearer = true)
        {
            var request = new HttpRequestMessage(method, path);
            if (bearer)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
            }

            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, channel);
            if (asr is not null)
            {
                request.Headers.Add(ActionOriginHeaderParser.AsrConfidenceHeader, asr);
            }

            return request;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content = null)
        {
            using var request = Request(method, path);
            request.Content = content;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            return await Client.SendAsync(request, cts.Token);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
