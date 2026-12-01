using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Health;
using Ryzhuk.Assistant.Tests.Chat;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>NAME1: the display name has one configuration point (<see cref="ProductInfo"/>), the panel carries a stable marker, and no identifier hard-codes the name.</summary>
public sealed class ProductInfoTests : IDisposable
{
    private const string Nonce = "bm9uY2UtZm9yLXRlc3Rz";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-productinfo-" + Guid.NewGuid().ToString("n"));

    public ProductInfoTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    [Fact]
    public void Default_IsTheDefaultDisplayName_WhenTheKeyIsMissing()
    {
        var empty = new ConfigurationBuilder().AddInMemoryCollection().Build();

        Assert.Equal("Carlo", ProductInfo.DefaultDisplayName);
        Assert.Equal("Carlo", ProductInfo.FromConfiguration(empty).DisplayName);
        Assert.Equal("Carlo", new ProductInfo(null).DisplayName);
        Assert.Equal("Assistant:DisplayName", ProductInfo.ConfigKey);
    }

    [Fact]
    public void ConfiguredValue_IsReadFromTheConfigurationKeyAndTrimmed()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [ProductInfo.ConfigKey] = "  Prova  " }).Build();

        Assert.Equal("Prova", ProductInfo.FromConfiguration(configuration).DisplayName);
        Assert.Equal(new string('x', 40), new ProductInfo(new string('x', 40)).DisplayName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Pro\u0007va")]
    [InlineData("Pro\nva")]
    [InlineData("Pro\0va")]
    public void InvalidConfiguredValue_FallsBackToTheDefault(string configured)
    {
        Assert.Equal(ProductInfo.DefaultDisplayName, new ProductInfo(configured).DisplayName);
    }

    [Fact]
    public void ValueOf41Characters_FallsBackToTheDefault()
    {
        Assert.Equal(ProductInfo.DefaultDisplayName, new ProductInfo(new string('x', 41)).DisplayName);
    }

    [Fact]
    public void PanelTitleAndHeader_ReadTheDisplayName()
    {
        var page = DashboardEndpoints.RenderPage(new ProductInfo("Prova"), Nonce, hasSession: false);
        var encoded = DashboardEndpoints.RenderPage(new ProductInfo("<b>x</b>"), Nonce, hasSession: false);

        Assert.Contains("<title>Pannello Prova</title>", page, StringComparison.Ordinal);
        Assert.Contains("<h1>Prova</h1>", page, StringComparison.Ordinal);
        Assert.Contains("<title>Pannello &lt;b&gt;x&lt;/b&gt;</title>", encoded, StringComparison.Ordinal);
        Assert.Contains("<h1>&lt;b&gt;x&lt;/b&gt;</h1>", encoded, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>x</b>", encoded, StringComparison.Ordinal);
        Assert.DoesNotContain("{{DISPLAY_NAME}}", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Prova")]
    [InlineData(null)]
    public void RenderedPanel_ContainsThePanelMarker_ForAnyDisplayName(string? name)
    {
        var page = DashboardEndpoints.RenderPage(new ProductInfo(name), Nonce, hasSession: true);

        Assert.Contains(HealthProbes.PanelMarker, page, StringComparison.Ordinal);
        Assert.Contains("<meta name=\"ryzhuk-assistant-panel\" content=\"1\">", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChatSystemPrompt_UsesTheDisplayName()
    {
        using var named = new ChatRig(product: new ProductInfo("Prova"));
        using var plain = new ChatRig();

        await named.SendAsync("Che cosa devo fare oggi?");
        await plain.SendAsync("Che cosa devo fare oggi?");

        var namedSystem = named.Client.CallsOf(FakeChatClient.AnswerKind).Last().Messages.First(m => m.Role == Microsoft.Extensions.AI.ChatRole.System).Text;
        var plainSystem = plain.Client.CallsOf(FakeChatClient.AnswerKind).Last().Messages.First(m => m.Role == Microsoft.Extensions.AI.ChatRole.System).Text;
        Assert.StartsWith("Sei Prova, ", namedSystem, StringComparison.Ordinal);
        Assert.Equal(ChatService.AnswerSystemPromptFor("Prova"), namedSystem);
        Assert.Equal(ChatService.AnswerSystemPrompt, plainSystem);
        Assert.StartsWith("Sei " + ProductInfo.DefaultDisplayName + ", ", ChatService.AnswerSystemPrompt, StringComparison.Ordinal);
    }

    [Fact]
    public void NoPanelOrGreetingLiteral_HardCodesTheProductName()
    {
        // RoadmapPanel.cs doc.project fallback is document data, deliberately left out of this scan.
        const string Sentinel = "ZZSENTINELNAME";
        var literals = typeof(DashboardEndpoints)
            .GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Append(ChatService.AnswerSystemPromptFor(Sentinel))
            .ToList();

        Assert.Contains(literals, l => l.Contains("{{DISPLAY_NAME}}", StringComparison.Ordinal));
        foreach (var literal in literals)
        {
            Assert.DoesNotContain("Ryzhuk Assistant", literal, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(ProductInfo.DefaultDisplayName, literal, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains(Sentinel, ChatService.AnswerSystemPromptFor(Sentinel), StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoSrcIdentifier_ContainsTheDisplayName()
    {
        var needle = ProductInfo.DefaultDisplayName;
        var hits = new List<string>();
        var srcRoot = Path.Combine(RepoRoot(), "src");
        foreach (var file in Directory.EnumerateFiles(srcRoot, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(srcRoot, file);
            var parts = relative.Split(Path.DirectorySeparatorChar);
            if (parts.Skip(1).Any(p => p is "bin" or "obj")) continue;
            if (relative.Contains(needle, StringComparison.OrdinalIgnoreCase)) hits.Add("file " + relative);
        }

        var assemblies = new[]
        {
            typeof(ProductInfo).Assembly, typeof(AssistantApiHost).Assembly, typeof(ContractVersion).Assembly,
            Assembly.Load(new AssemblyName("Ryzhuk.Assistant.Host")),
        };
        foreach (var assembly in assemblies)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (type.Namespace?.Contains(needle, StringComparison.OrdinalIgnoreCase) == true) hits.Add("namespace " + type.Namespace);
                if (type.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)) hits.Add("type " + type.FullName);
            }
        }

        await using var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>().ToList();
        Assert.NotEmpty(routes);
        hits.AddRange(routes.Where(r => r.RoutePattern.RawText?.Contains(needle, StringComparison.OrdinalIgnoreCase) == true).Select(r => "route " + r.RoutePattern.RawText));

        Assert.True(hits.Count == 0, "identifiers containing the display name: " + string.Join("; ", hits.Distinct()));
    }

    private static string RepoRoot()
    {
        var root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        while (root is not null && !File.Exists(Path.Combine(root, "Ryzhuk.Assistant.sln"))) root = Path.GetDirectoryName(root);
        return root ?? throw new InvalidOperationException("Ryzhuk.Assistant.sln not found above " + AppContext.BaseDirectory);
    }
}
