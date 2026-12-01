using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OllamaSharp;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>Shared by every test that changes the process-wide current directory: they must not run next to other tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CurrentDirectoryCollection
{
    public const string Name = "ProcessCurrentDirectory";
}

/// <summary>TASK-040a: where the chat configuration comes from. No network, no Ollama, no host started.</summary>
[Collection(CurrentDirectoryCollection.Name)]
public sealed class ChatConfigurationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-chat-config-" + Guid.NewGuid().ToString("n"));

    public ChatConfigurationTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    [Trait("Category", "Slow")]
    public async Task AppsettingsInTheWorkingDirectory_IsIgnored_TheChatConfigurationComesFromNextToTheAssembly()
    {
        // A hostile appsettings.json in the current directory must not redirect the chat text to another host.
        var hostileDirectory = Path.Combine(_root, "cwd");
        Directory.CreateDirectory(hostileDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(hostileDirectory, "appsettings.json"),
            """{"Chat":{"OllamaBaseUrl":"http://evil.example.test:9999","Model":"hostile-model","HistoryTurns":3}}""");

        var previous = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(hostileDirectory);
        WebApplication app;
        try
        {
            app = AssistantApiHost.Build(args: [], dataRootOverride: Path.Combine(_root, "data"), portOverride: 0);
        }
        finally
        {
            Directory.SetCurrentDirectory(previous);
        }

        await using (app)
        {
            var settings = app.Services.GetRequiredService<ChatSettings>();
            Assert.Equal("http://localhost:11434", settings.OllamaBaseUrl);
            Assert.Equal("qwen3.5:4b", settings.Model);
            Assert.Equal(10, settings.HistoryTurns);
            var client = Assert.IsType<OllamaApiClient>(app.Services.GetRequiredService<IChatClient>());
            Assert.Equal(new Uri("http://localhost:11434"), client.Uri);
        }
    }

    [Fact]
    public void ConversationStore_AddsTheRepositoryColumn_ToADatabaseCreatedBeforeIt()
    {
        var paths = new AssistantDataPaths(_root);
        using (var connection = SqliteConnectionFactory.Open("Data Source=" + paths.DatabasePath))
        {
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE chat_proposals (id TEXT PRIMARY KEY, conversation_id TEXT NOT NULL, summary TEXT NOT NULL, steps_json TEXT NOT NULL,
                    status TEXT NOT NULL, mission_id TEXT, created_at TEXT NOT NULL, confirmed_at TEXT);
                INSERT INTO chat_proposals VALUES ('prop-0123456789ab', 'conv-0123456789', 'vecchio', '["uno"]', 'awaiting_owner_confirmation', NULL, '2026-01-01T00:00:00Z', NULL);
                """;
            create.ExecuteNonQuery();
        }

        var store = new ConversationStore(paths);

        var old = store.GetProposal("prop-0123456789ab")!;
        Assert.Equal("vecchio", old.Summary);
        Assert.Null(old.RepositoryId);
        store.AppendExchange("conv-0123456789", [], new ChatProposal("prop-aaaaaaaaaaaa", "conv-0123456789", "nuovo", ["uno"], ProposalStatus.AwaitingOwnerConfirmation, null, "2026-01-02T00:00:00Z", null, "repo-x"));
        Assert.Equal("repo-x", store.GetProposal("prop-aaaaaaaaaaaa")!.RepositoryId);
    }

    [Fact]
    public async Task RoutingSection_IsBoundFromTheFile_WithoutAppendingToTheDefaultLists()
    {
        var path = Path.Combine(_root, "appsettings.json");
        await File.WriteAllTextAsync(
            path,
            """
            {"Chat":{"Routing":{"StrongModel":"strong-x","StrongRole":"ruolo","HardMinChars":123,"HardKeywords":["alfa","beta"],
            "StrongHints":["forza"],"EstimatedCostPerCallEur":0.2,"UsdToEurRate":0.9,"BudgetProject":"p","BudgetCategory":"c"}}}
            """);
        var configuration = new ConfigurationBuilder().AddJsonFile(path, optional: false).Build();
        var services = new ServiceCollection();

        services.AddRyzhukChat(configuration);

        using var provider = services.BuildServiceProvider();
        var routing = provider.GetRequiredService<ChatSettings>().Routing;
        Assert.Equal("strong-x", routing.StrongModel);
        Assert.Equal("ruolo", routing.StrongRole);
        Assert.Equal(123, routing.HardMinChars);
        Assert.Equal(["alfa", "beta"], routing.EffectiveHardKeywords);
        Assert.Equal(["forza"], routing.EffectiveStrongHints);
        Assert.Contains("modello locale", routing.EffectiveLocalHints);
        Assert.Equal(0.2m, routing.EstimatedCostPerCallEur);
        Assert.Equal(0.9m, routing.UsdToEurRate);
        Assert.Equal("p", routing.BudgetProject);
        Assert.Equal("c", routing.BudgetCategory);
    }

    [Fact]
    public async Task ChatSection_IsBoundFromTheFile_WithNonDefaultValues()
    {
        // Proves the file is actually read: every value differs from the built-in default.
        var path = Path.Combine(_root, "appsettings.json");
        await File.WriteAllTextAsync(
            path,
            """
            {"Chat":{"OllamaBaseUrl":"http://127.0.0.2:12345","Model":"custom-model:7b",
            "FallbackModels":["fallback-a","fallback-b"],"HistoryTurns":4,"MaxMessageChars":1234,
            "MissionRepositoryId":"custom-repo","MissionBudgetCapEur":2.5}}
            """);
        var configuration = new ConfigurationBuilder().AddJsonFile(path, optional: false).Build();
        var services = new ServiceCollection();

        services.AddRyzhukChat(configuration);

        using var provider = services.BuildServiceProvider();
        var settings = provider.GetRequiredService<ChatSettings>();
        Assert.Equal("http://127.0.0.2:12345", settings.OllamaBaseUrl);
        Assert.Equal("custom-model:7b", settings.Model);
        Assert.Equal(["fallback-a", "fallback-b"], settings.EffectiveFallbackModels);
        Assert.Equal(4, settings.HistoryTurns);
        Assert.Equal(1234, settings.MaxMessageChars);
        Assert.Equal("custom-repo", settings.MissionRepositoryId);
        Assert.Equal(2.5m, settings.MissionBudgetCapEur);
        var client = Assert.IsType<OllamaApiClient>(provider.GetRequiredService<IChatClient>());
        Assert.Equal(new Uri("http://127.0.0.2:12345"), client.Uri);
        Assert.Equal("custom-model:7b", client.SelectedModel);
    }
}
