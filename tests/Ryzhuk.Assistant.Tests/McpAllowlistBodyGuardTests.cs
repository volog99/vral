using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Api.Endpoints;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>MCP1BAFIX1: pins the two body guards of PUT /mcp/servers/{id}/allowlist (hash read after the body, chunked size cap).</summary>
[Trait("Category", "Slow")]
public sealed class McpAllowlistBodyGuardTests : IAsyncLifetime
{
    private const string ServerId = "srv";
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(60);
    private string _dataRoot = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-mcpguard-" + Guid.NewGuid().ToString("n"));
        _app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await _app.StartAsync();

        var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        _token = _app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        // The server sends 100 Continue only when the handler starts reading the body, i.e. after its existence check.
        _client = new HttpClient(new SocketsHttpHandler { Expect100ContinueTimeout = StepTimeout * 2 }) { BaseAddress = new Uri(addresses.First()) };

        _app.Services.GetRequiredService<McpServerStore>().Upsert(new McpServerDescriptor
        {
            Id = ServerId,
            Name = "Server",
            Transport = McpTransportKind.Http,
            Url = "http://127.0.0.1:1/mcp",
            ToolAllowlist = ["keep", "drop"],
            CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
        });
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }

    private HttpRequestMessage Put(HttpContent content)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/v1/assistant/mcp/servers/{ServerId}/allowlist") { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "self_initiative");
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        return request;
    }

    private async Task<List<ApprovalItemDto>> PendingForServer()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/approvals");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        using var response = await _client.SendAsync(request);
        var items = await response.Content.ReadFromJsonAsync<List<ApprovalItemDto>>(RyzhukJson.Options);
        return items!.Where(a => a.ResourceRef == $"mcp:{ServerId}" && a.State == ApprovalState.Pending).ToList();
    }

    [Fact]
    public async Task Server_deleted_while_the_body_streams_is_404_and_creates_no_approval()
    {
        var content = new PausedChunkedContent("""{"allowlist":[""", "\"keep\"]}");
        using var request = Put(content);
        request.Headers.ExpectContinue = true;

        var send = _client.SendAsync(request);
        await content.FirstBytesSent.Task.WaitAsync(StepTimeout);
        Assert.True(_app.Services.GetRequiredService<McpServerRegistry>().ApplyDelete(ServerId));
        content.Release.SetResult();
        using var response = await send.WaitAsync(StepTimeout);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await PendingForServer());
    }

    [Fact]
    public async Task Chunked_body_over_the_production_cap_is_413_and_creates_no_approval()
    {
        var body = $"{{\"allowlist\":[\"keep\"],\"pad\":\"{new string('x', OwnerRouteKit.MaxBodyBytes)}\"}}";
        var content = new PausedChunkedContent(body, "");
        content.Release.SetResult();

        using var request = Put(content);
        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(await PendingForServer());
        Assert.Equal(["keep", "drop"], _app.Services.GetRequiredService<McpServerStore>().Get(ServerId)!.ToolAllowlist);
    }

    /// <summary>JSON body without Content-Length (chunked): writes the head, signals, waits for the test, then writes the tail.</summary>
    private sealed class PausedChunkedContent : HttpContent
    {
        private readonly byte[] _head;
        private readonly byte[] _tail;

        public PausedChunkedContent(string head, string tail)
        {
            _head = Encoding.UTF8.GetBytes(head);
            _tail = Encoding.UTF8.GetBytes(tail);
            Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        }

        public TaskCompletionSource FirstBytesSent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync(_head);
            await stream.FlushAsync();
            FirstBytesSent.TrySetResult();
            await Release.Task;
            await stream.WriteAsync(_tail);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
