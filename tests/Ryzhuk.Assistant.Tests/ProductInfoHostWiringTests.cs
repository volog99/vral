using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Tests.Chat;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>NAME1 (review L1): the configured display name reaches the served panel and the chat prompt through the real host wiring.</summary>
[Trait("Category", "Slow")]
public sealed class ProductInfoHostWiringTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-productinfo-host-" + Guid.NewGuid().ToString("n"));

    public ProductInfoHostWiringTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    [Fact]
    public async Task ConfiguredDisplayName_ReachesTheServedPanelAndTheChatPrompt()
    {
        var client = new FakeChatClient();
        await using var app = AssistantApiHost.Build(
            args: ["--" + ProductInfo.ConfigKey + "=Prova"],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services => services.AddSingleton<IChatClient>(client));
        await app.StartAsync();

        Assert.Equal("Prova", app.Services.GetRequiredService<ProductInfo>().DisplayName);

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var http = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(60) };
        var page = await http.GetStringAsync("/assistant");
        Assert.Contains("<title>Pannello Prova</title>", page, StringComparison.Ordinal);

        var chat = app.Services.GetRequiredService<ChatService>();
        await chat.HandleMessageAsync(null, "Che cosa devo fare oggi?", ChatRig.Owner, "corr-test", CancellationToken.None);
        var system = client.CallsOf(FakeChatClient.AnswerKind).Last().Messages.First(m => m.Role == ChatRole.System).Text;
        Assert.StartsWith("Sei Prova, ", system, StringComparison.Ordinal);
    }
}
