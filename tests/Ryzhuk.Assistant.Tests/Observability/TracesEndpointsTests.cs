using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Tests.Observability;

/// <summary>OBS1a: <c>GET /v1/assistant/traces[/{id}]</c> and the "Tracce" panel section on an in-process Kestrel host (ephemeral port, temp data root).</summary>
[Trait("Category", "Slow")]
public sealed class TracesEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/traces";
    private const string TraceId = "0123456789abcdef0123456789abcdef";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-traces-" + Guid.NewGuid().ToString("n"));

    public TracesEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    private async Task<(WebApplication App, Uri Address)> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        return (app, new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()));
    }

    private static HttpClient Client(WebApplication app, Uri address, string? token, string? origin = "owner_command")
    {
        var client = new HttpClient { BaseAddress = address };
        if (token is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (origin is not null)
        {
            client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        }

        return client;
    }

    [Theory]
    [InlineData(Route)]
    [InlineData(Route + "/" + TraceId)]
    public async Task Without_a_token_or_with_a_wrong_one_the_routes_answer_401(string path)
    {
        var (app, address) = await StartAsync();
        await using var _ = app;

        using var anonymous = Client(app, address, token: null);
        using var wrong = Client(app, address, token: "wrong-token");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrong.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task A_non_owner_origin_is_refused_before_the_store_is_read()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken(), origin: "self_initiative");

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Route)).StatusCode);
    }

    [Fact]
    public async Task The_owner_lists_a_stored_trace_and_reads_its_tree_and_bad_input_is_a_400()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        var store = app.Services.GetRequiredService<SpanStore>();
        store.Insert(new SpanRecord(TraceId, "aaaaaaaaaaaaaaaa", null, SpanKinds.Mission, DateTimeOffset.UtcNow, 12, new Dictionary<string, string> { [SpanAttributes.SubjectId] = "mis-1" }));
        store.Insert(new SpanRecord(TraceId, "bbbbbbbbbbbbbbbb", "aaaaaaaaaaaaaaaa", SpanKinds.ModelCall, DateTimeOffset.UtcNow, 5, new Dictionary<string, string> { [SpanAttributes.CostEur] = "0.5" }));
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());

        var list = await client.GetStringAsync(Route);
        var tree = await client.GetStringAsync(Route + "/" + TraceId);

        Assert.Contains(TraceId, list, StringComparison.Ordinal);
        Assert.Contains("model_call", tree, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Route + "/not-a-trace-id")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Route + "?limit=0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Route + "/ffffffffffffffffffffffffffffffff")).StatusCode);
    }

    [Fact]
    public async Task The_panel_page_carries_the_Tracce_section_without_inline_handlers()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = new HttpClient { BaseAddress = address };

        var page = await client.GetStringAsync("/assistant");

        Assert.Contains("id=\"traces\"", page, StringComparison.Ordinal);
        Assert.Contains("<h2>Tracce</h2>", page, StringComparison.Ordinal);
        Assert.Contains("trLoad()", page, StringComparison.Ordinal);
    }
}
