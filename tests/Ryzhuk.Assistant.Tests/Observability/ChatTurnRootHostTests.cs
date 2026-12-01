using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;
using Ryzhuk.Assistant.Tests.OwnerRules;

namespace Ryzhuk.Assistant.Tests.Observability;

/// <summary>
/// FEATS4 fix 2: through the real host (the ASP.NET request activity is built from the caller's <c>traceparent</c>) every chat turn is its own
/// parentless chat_turn root: the turn id is never the caller-chosen trace id, so two turns can never share a trace.
/// </summary>
[Collection("SpanListener")]
[Trait("Category", "Slow")]
public sealed class ChatTurnRootHostTests : IDisposable
{
    private const string CallerTraceId = "0af7651916cd43dd8448eb211c80319c";
    private const string CallerTraceparent = "00-" + CallerTraceId + "-b7ad6b7169203331-01";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-turnroot-" + Guid.NewGuid().ToString("n"));

    public ChatTurnRootHostTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private static async Task<string> PostChatAsync(OwnerApiHost host, string text)
    {
        using var request = host.Request(HttpMethod.Post, "/v1/assistant/chat", new { text });
        request.Headers.Add("traceparent", CallerTraceparent);
        using var response = await host.SendAsync(request);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"chat failed: {(int)response.StatusCode} {raw}");
        return JsonDocument.Parse(raw).RootElement.GetProperty("turn_id").GetString()!;
    }

    [Fact]
    public async Task ChatRoute_SameTraceparent_DistinctRootTurns()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot, services => services.AddSingleton<IChatClient>(new FakeChatClient()));
        var spans = host.Services.GetRequiredService<SpanStore>();

        var first = await PostChatAsync(host, "Che ore sono a Roma?");
        var second = await PostChatAsync(host, "Che tempo fa a Roma?");

        Assert.NotEqual(first, second);
        Assert.All([first, second], turnId => Assert.NotEqual(CallerTraceId, turnId));
        foreach (var turnId in new[] { first, second })
        {
            var tree = spans.GetTree(turnId);
            Assert.NotNull(tree);
            Assert.Equal(SpanKinds.ChatTurn, tree.Span.Kind);
            Assert.Null(tree.Span.ParentSpanId);
            Assert.Equal(turnId, tree.Span.TraceId);
        }

        Assert.Null(spans.GetTree(CallerTraceId));
    }
}
