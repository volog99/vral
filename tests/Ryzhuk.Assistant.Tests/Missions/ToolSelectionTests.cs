using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>
/// EXEC2b: a step declares only the tools it can need (a configurable maximum, a shipped default), and the tool the step needs is always among them.
/// Driven through the real <see cref="MissionRunner"/> (the scripted adapter records what the request carries), not only the selector.
/// </summary>
public sealed class ToolSelectionTests
{
    private static readonly string[] AllTools = ["fs.edit", "fs.write", "shell.run", "fs.read", "fs.list", "fs.search"];

    private static IReadOnlyList<string> ToolsOf(string requestJson)
    {
        using var doc = JsonDocument.Parse(requestJson);
        return doc.RootElement.TryGetProperty("tools", out var tools)
            ? tools.EnumerateArray().Select(t => t.GetProperty("function").GetProperty("name").GetString()!).ToList()
            : [];
    }

    private static async Task<IReadOnlyList<string>> FirstExecutorToolsAsync(string goal, int? maxTools = null)
    {
        var requests = new List<string>();
        await using var host = RunnerHost.Create(
            _ => new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } },
            requests,
            maxTools is { } m ? services => services.AddSingleton(new ToolSelector(new ToolSelectionSettings { MaxTools = m })) : null);
        var mission = host.Seed("mission-tools-" + Guid.NewGuid().ToString("n")[..8], goal: goal);
        await host.Service<MissionRunner>().RunToCompletionAsync(mission.Id, CancellationToken.None);
        return ToolsOf(requests.First(r => r.StartsWith("{\"messages\"", StringComparison.Ordinal)));
    }

    [Fact]
    public void Shipped_default_declares_fewer_tools_than_the_full_set()
    {
        Assert.InRange(ToolSelectionSettings.DefaultMaxTools, 1, AllTools.Length - 1);
        Assert.Equal(ToolSelectionSettings.DefaultMaxTools, new ToolSelectionSettings().MaxTools);
    }

    [Theory]
    [InlineData("Crea un nuovo file hello.txt con un saluto", "fs.write")]
    [InlineData("Modifica la funzione in listino.txt e cambia lo sconto", "fs.edit")]
    [InlineData("Esegui i test e la build del progetto", "shell.run")]
    [InlineData("Cerca dove si usa la costante SCONTO nei file", "fs.search")]
    public async Task Real_mission_request_carries_few_tools_and_the_needed_one(string goal, string needed)
    {
        var tools = await FirstExecutorToolsAsync(goal);

        Assert.True(tools.Count <= ToolSelectionSettings.DefaultMaxTools, string.Join(",", tools));
        Assert.True(tools.Count < AllTools.Length);
        Assert.Contains(needed, tools);
        Assert.Equal(tools.Count, tools.Distinct().Count());
    }

    [Fact]
    public async Task Configured_maximum_is_honoured_on_the_real_path()
    {
        var tools = await FirstExecutorToolsAsync("Leggi il file listino.txt", maxTools: 2);

        Assert.Equal(2, tools.Count);
        Assert.Contains("fs.read", tools);
    }

    [Fact]
    public async Task A_maximum_covering_every_tool_declares_them_all()
    {
        var tools = await FirstExecutorToolsAsync("Leggi il file listino.txt", maxTools: 50);

        Assert.Equal(AllTools.OrderBy(x => x), tools.OrderBy(x => x));
    }

    [Fact]
    public async Task A_tool_named_by_the_step_is_present_even_over_the_maximum()
    {
        var tools = await FirstExecutorToolsAsync("Usa fs.write e fs.edit e shell.run per sistemare tutto", maxTools: 1);

        Assert.Contains("fs.write", tools);
        Assert.Contains("fs.edit", tools);
        Assert.Contains("shell.run", tools);
    }

    [Fact]
    public void Selector_keeps_the_tool_of_the_previous_call_and_ignores_nothing_it_needs()
    {
        var selector = new ToolSelector(new ToolSelectionSettings { MaxTools = 2 });
        var all = AllTools;

        var picked = selector.Select(all, "continua", recentToolNames: ["fs.search"]);

        Assert.Contains(picked, t => t == "fs.search");
        Assert.True(picked.Count >= 1);
    }

    [Fact]
    public void Selector_never_returns_an_empty_set_for_a_nonempty_tool_list()
    {
        var selector = new ToolSelector(new ToolSelectionSettings { MaxTools = 0 });

        Assert.NotEmpty(selector.Select(AllTools, "", recentToolNames: []));
    }
}
