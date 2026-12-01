using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// GET /v1/assistant/roadmap on an in-process Kestrel host (ephemeral port, temp data root and temp source root):
/// owner bearer required, always 200 with an <c>available</c> flag, the file is read on every request.
/// </summary>
[Trait("Category", "Slow")]
public sealed partial class RoadmapEndpointTests : IDisposable
{
    private const string ValidRoadmap = """
        {
          "version": 1,
          "updated_at": "2026-10-13T13:40:00+02:00",
          "project": "Ryzhuk Assistant",
          "phases": [
            {
              "id": "phase-0",
              "title": "Stabilizzazione",
              "status": "done",
              "completed_on": "2026-10-13",
              "tasks": [
                { "id": "TASK-001", "title": "Basi", "status": "done", "steps": [ { "title": "Passo uno", "status": "done" } ] }
              ]
            }
          ]
        }
        """;

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-roadmap-api-" + Guid.NewGuid().ToString("n"));

    private readonly string _sourceRoot;

    public RoadmapEndpointTests()
    {
        Directory.CreateDirectory(_dataRoot);
        _sourceRoot = Path.Combine(_dataRoot, "fixture-repo");
        Directory.CreateDirectory(Path.Combine(_sourceRoot, "docs"));
        File.WriteAllText(Path.Combine(_sourceRoot, "AGENTS.md"), "# Agents\n");
        File.WriteAllText(Path.Combine(_sourceRoot, "Fixture.sln"), "Microsoft Visual Studio Solution File\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Roadmap_WithoutToken_401(string? token)
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/roadmap");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var response = await client.SendAsync(request, cts.Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Roadmap_ValidFile_AvailableWithPhases()
    {
        File.WriteAllText(Path.Combine(_sourceRoot, "docs", "ROADMAP.json"), ValidRoadmap);
        await using var host = await StartAsync();

        var (status, body) = await GetRoadmapAsync(host);

        Assert.Equal(HttpStatusCode.OK, status);
        using var document = JsonDocument.Parse(body);
        Assert.True(document.RootElement.GetProperty("available").GetBoolean());
        Assert.Contains("\"phases\"", body, StringComparison.Ordinal);
        Assert.Contains("\"completed_on\":\"2026-10-13\"", body, StringComparison.Ordinal);
        var task = document.RootElement.GetProperty("roadmap").GetProperty("phases")[0].GetProperty("tasks")[0];
        Assert.Equal("TASK-001", task.GetProperty("id").GetString());
        Assert.Equal("Passo uno", task.GetProperty("steps")[0].GetProperty("title").GetString());
    }

    [Fact]
    public async Task Roadmap_MissingFile_NotFoundError()
    {
        await using var host = await StartAsync();

        var (status, body) = await GetRoadmapAsync(host);

        Assert.Equal(HttpStatusCode.OK, status);
        using var document = JsonDocument.Parse(body);
        Assert.False(document.RootElement.GetProperty("available").GetBoolean());
        Assert.Equal("not_found", document.RootElement.GetProperty("error").GetString());
        Assert.Contains("\"available\":false", body, StringComparison.Ordinal);
        Assert.Contains("\"error\":\"not_found\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Roadmap_FileEditedBetweenRequests_IsReadAgain()
    {
        await using var host = await StartAsync();
        var (_, first) = await GetRoadmapAsync(host);
        Assert.Contains("\"error\":\"not_found\"", first, StringComparison.Ordinal);

        File.WriteAllText(Path.Combine(_sourceRoot, "docs", "ROADMAP.json"), ValidRoadmap);
        var (_, second) = await GetRoadmapAsync(host);

        Assert.Contains("\"available\":true", second, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Roadmap_ResponseHasNoAbsolutePaths()
    {
        File.WriteAllText(Path.Combine(_sourceRoot, "docs", "ROADMAP.json"), ValidRoadmap);
        await using var host = await StartAsync();

        var (okStatus, ok) = await GetRoadmapAsync(host);
        File.Delete(Path.Combine(_sourceRoot, "docs", "ROADMAP.json"));
        var (missingStatus, missing) = await GetRoadmapAsync(host);

        Assert.Equal(HttpStatusCode.OK, okStatus);
        Assert.Equal(HttpStatusCode.OK, missingStatus);
        foreach (var body in new[] { ok, missing })
        {
            Assert.DoesNotMatch(DriveLetterPath(), body);
            Assert.DoesNotContain("\\\\", body, StringComparison.Ordinal);
            Assert.DoesNotContain(_sourceRoot, body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(_dataRoot, body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(host.Token, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Assistant_Page_HasRoadmapSectionFirst_AndNoTemplatePlaceholders()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        var html = await client.GetStringAsync("/assistant");

        Assert.DoesNotContain("ROADMAP_", html, StringComparison.Ordinal);
        Assert.Contains("<section class=\"card\" id=\"roadmap\">", html, StringComparison.Ordinal);
        Assert.Equal("lavori", Panel.PanelHtml.LensOf(html, "roadmap"));
        Assert.Equal("adesso", Panel.PanelHtml.LensOf(html, "overview"));
    }

    [Fact]
    public async Task Assistant_Page_AgentActivityPanel_IsWired_AndBuildsTranscriptTextWithoutHtml()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        var html = await client.GetStringAsync("/assistant");

        Assert.Contains("id=\"refreshActivity\"", html, StringComparison.Ordinal);
        Assert.Contains("Aggiorna elenco agenti", html, StringComparison.Ordinal);
        Assert.Contains("\"/agent-activity/tasks\"", html, StringComparison.Ordinal);
        Assert.Contains("Archivio attività non disponibile", html, StringComparison.Ordinal);
        Assert.Contains("Costi e consumi", html, StringComparison.Ordinal);
        Assert.Contains("Agenti al lavoro", html, StringComparison.Ordinal);
        Assert.Contains("Agenti non collegati a un task", html, StringComparison.Ordinal);

        // Everything derived from transcripts (descriptions, agent types, task ids) must reach the DOM as text, never as markup.
        // The whole roadmap/agent script (helpers included): it starts at its first statement and ends at the last listener of RoadmapPanel.Script.
        const string lastStatement = "$(\"refreshActivity\").addEventListener(\"click\",refreshActivity);";
        var start = html.IndexOf("const rmChip=", StringComparison.Ordinal);
        var end = html.IndexOf(lastStatement, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "The roadmap script must be part of the page.");
        var script = html[start..(end + lastStatement.Length)];
        Assert.Contains("function rmEl(", script, StringComparison.Ordinal);
        Assert.Contains("function rmBlock(", script, StringComparison.Ordinal);
        Assert.Contains("function rmStatusLine(", script, StringComparison.Ordinal);
        foreach (var forbidden in new[]
        {
            "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "createContextualFragment", "DOMParser",
            ".style.", "setAttribute(\"on", ".href=", ".src=", "srcdoc",
        })
        {
            Assert.DoesNotContain(forbidden, script, StringComparison.Ordinal);
        }
    }

    [GeneratedRegex(@"[A-Za-z]:\\")]
    private static partial Regex DriveLetterPath();

    private static async Task<(HttpStatusCode Status, string Body)> GetRoadmapAsync(ApiHost host)
    {
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/roadmap");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var response = await client.SendAsync(request, cts.Token);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(cts.Token));
    }

    private async Task<ApiHost> StartAsync()
    {
        // Hermetic options: a machine-level RYZHUK_ASSISTANT_SOURCE_ROOT must not influence the host under test.
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services => services.AddSingleton(new RepositorySelfInspectionOptions { ConfiguredSourceRoot = _sourceRoot, StartDirectory = _sourceRoot }));
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new ApiHost(app, new Uri(address), token);
    }

    private sealed class ApiHost(WebApplication app, Uri baseAddress, string token) : IAsyncDisposable
    {
        public Uri BaseAddress { get; } = baseAddress;
        public string Token { get; } = token;

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
