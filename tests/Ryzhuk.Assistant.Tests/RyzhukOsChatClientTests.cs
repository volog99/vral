using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// T-019b requisito 1: RyzhukOsChatClient (IChatClient, Microsoft.Extensions.AI) verso
/// POST /models/chat - mapping messaggi/tool_calls e i due esiti applicativi (402/423)
/// diventano eccezioni dedicate, non un errore generico.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
public sealed class RyzhukOsChatClientTests
{
    [Fact]
    public async Task GetResponseAsync_mappa_testo_e_tool_call_in_entrambe_le_direzioni()
    {
        const string peerToken = "test-peer-token-chatclient";
        var dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-chatclient-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dataRoot);
        TestPeerToken.Write(Path.Combine(dataRoot, "ryzhuk_os_peer.token"), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse
        {
            Message = new RyzhukOsChatMessage
            {
                Role = "assistant",
                Content = "eseguo",
                ToolCalls = [new RyzhukOsToolCall { Id = "call-1", Function = new RyzhukOsToolCallFunction { Name = "fs.write", Arguments = """{"path":"a.txt","content":"x"}""" } }],
            },
            Usage = new RyzhukOsChatUsage { PromptTokens = 10, CompletionTokens = 5 },
            CostEur = 0.02m,
            Model = "deepseek-coder-v3",
        });

        var original = Environment.GetEnvironmentVariable("RYZHUK_OS_ADAPTER_URL");
        Environment.SetEnvironmentVariable("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        try
        {
            var tokenStore = new RyzhukOsPeerTokenStore(new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(dataRoot));
            using var adapter = new RyzhukOsAdapterClient(tokenStore, new RyzhukOsReachabilityTracker(new Ryzhuk.Assistant.Core.Runtime.AssistantEventBus()));
            IChatClient client = new RyzhukOsChatClient(adapter) { DefaultRole = "executor", DefaultMissionId = "mission-x" };

            var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "aggiungi a.txt")]);

            Assert.Equal("eseguo", response.Text);
            Assert.Equal("deepseek-coder-v3", response.ModelId);
            Assert.Equal(10, response.Usage!.InputTokenCount);
            var call = Assert.Single(response.Messages[0].Contents.OfType<FunctionCallContent>());
            Assert.Equal("fs.write", call.Name);
            Assert.Equal("a.txt", call.Arguments!["path"]!.ToString()!.Trim('"'));
        }
        finally
        {
            Environment.SetEnvironmentVariable("RYZHUK_OS_ADAPTER_URL", original);
            if (Directory.Exists(dataRoot))
            {
                TestDirectories.DeleteRecursive(dataRoot);
            }
        }
    }

    [Fact]
    public async Task GetResponseAsync_su_402_lancia_RyzhukOsChatBudgetExceededException()
    {
        const string peerToken = "test-peer-token-chatclient-402";
        var dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-chatclient402-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dataRoot);
        TestPeerToken.Write(Path.Combine(dataRoot, "ryzhuk_os_peer.token"), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.ChatBudgetExceeded = true;

        var original = Environment.GetEnvironmentVariable("RYZHUK_OS_ADAPTER_URL");
        Environment.SetEnvironmentVariable("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        try
        {
            var tokenStore = new RyzhukOsPeerTokenStore(new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(dataRoot));
            using var adapter = new RyzhukOsAdapterClient(tokenStore, new RyzhukOsReachabilityTracker(new Ryzhuk.Assistant.Core.Runtime.AssistantEventBus()));
            IChatClient client = new RyzhukOsChatClient(adapter);

            await Assert.ThrowsAsync<RyzhukOsChatBudgetExceededException>(() => client.GetResponseAsync([new ChatMessage(ChatRole.User, "ciao")]));
        }
        finally
        {
            Environment.SetEnvironmentVariable("RYZHUK_OS_ADAPTER_URL", original);
            if (Directory.Exists(dataRoot))
            {
                TestDirectories.DeleteRecursive(dataRoot);
            }
        }
    }
}
