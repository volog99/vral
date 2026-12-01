using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Install;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK033FIXA: <c>POST /v1/assistant/install/update/check</c> on an in-process Kestrel host.</summary>
[Trait("Category", "Slow")]
public sealed class UpdateCheckEndpointTests : IDisposable
{
    private const string Route = "/v1/assistant/install/update/check";
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-update-check-api-" + Guid.NewGuid().ToString("n"));
    private readonly BlockingApplier _applier = new();
    private bool _paused;

    public void Dispose()
    {
        _applier.Release.Set();
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-feed");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Without_a_valid_bearer_the_check_is_401_and_no_round_runs(string? token)
    {
        var (app, address, _) = await StartAsync();
        await using var _app = app;
        using var client = new HttpClient { BaseAddress = address, Timeout = Deadline };
        using var request = new HttpRequestMessage(HttpMethod.Post, Route);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, _applier.Calls);
    }

    [Fact]
    public async Task Two_simultaneous_checks_run_one_round_and_call_the_applier_once()
    {
        var (app, address, token) = await StartAsync();
        await using var _app = app;
        using var client = new HttpClient { BaseAddress = address, Timeout = Deadline };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var first = client.PostAsync(Route, null);
        Assert.True(_applier.Entered.Wait(Deadline), "the first round never reached the applier");
        using var second = await client.PostAsync(Route, null);
        _applier.Release.Set();
        using var firstResponse = await first;

        Assert.Equal("check-in-progress", Reason(await second.Content.ReadAsStringAsync()));
        Assert.Equal("applied", Reason(await firstResponse.Content.ReadAsStringAsync()));
        Assert.Equal(1, _applier.Calls);
    }

    // TASK033FIXC: the owner route (also what the tray "Controlla aggiornamenti" calls) is refused while paused; nothing is applied.
    [Fact]
    public async Task While_paused_the_check_route_answers_assistant_paused_and_applies_nothing()
    {
        _paused = true;
        _applier.Release.Set();
        var (app, address, token) = await StartAsync();
        await using var _app = app;
        using var client = new HttpClient { BaseAddress = address, Timeout = Deadline };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.PostAsync(Route, null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.False(body.GetProperty("applied").GetBoolean());
        Assert.Equal(Ryzhuk.Assistant.Core.CodingAgents.Tasks.CodingTaskErrors.AssistantPaused, body.GetProperty("reason").GetString());
        Assert.Equal(0, _applier.Calls);
    }

    private static string? Reason(string json) => JsonDocument.Parse(json).RootElement.GetProperty("reason").GetString();

    private async Task<(Microsoft.AspNetCore.Builder.WebApplication App, Uri Address, string Token)> StartAsync()
    {
        var paths = new AssistantDataPaths(_dataRoot);
        var feed = _dataRoot + "-feed";
        Directory.CreateDirectory(feed);
        var bytes = "package-9.0.0"u8.ToArray();
        File.WriteAllBytes(Path.Combine(feed, "RyzhukAssistant-9.0.0-full.nupkg"), bytes);
        var hashList = Path.Combine(_dataRoot, "SHA256SUMS");
        Directory.CreateDirectory(_dataRoot);
        File.WriteAllText(hashList, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant() + "  RyzhukAssistant-9.0.0-full.nupkg\n");
        new UpdateSettingsStore(paths).Save(new UpdateSettings(FeedFolder: feed, HashListPath: hashList));

        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0, configureServices: s =>
        {
            s.AddSingleton<IUpdateApplier>(_applier);
            // The test build stamps no MAJOR.MINOR.PATCH version: pin the running version so the feed package is newer.
            s.AddSingleton(sp => new UpdateCheckWorker(
                sp.GetRequiredService<UpdateSettingsStore>(), paths, sp.GetRequiredService<Ryzhuk.Assistant.Core.Audit.AuditLedger>(),
                sp.GetRequiredService<Ryzhuk.Assistant.Core.Capabilities.CapabilityEmergencyStop>(),
                () => _paused
                    ? sp.GetRequiredService<Ryzhuk.Assistant.Core.Runtime.AssistantService>().GetStatus() with { State = Ryzhuk.Assistant.Contracts.AssistantState.Paused }
                    : sp.GetRequiredService<Ryzhuk.Assistant.Core.Runtime.AssistantService>().GetStatus(),
                sp.GetRequiredService<Ryzhuk.Assistant.Core.Runtime.AssistantEventBus>(),
                _applier, currentVersion: "1.0.0"));
        });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return (app, new Uri(address), app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
    }

    private sealed class BlockingApplier : IUpdateApplier
    {
        private int _calls;

        public ManualResetEventSlim Entered { get; } = new();

        public ManualResetEventSlim Release { get; } = new();

        public int Calls => Volatile.Read(ref _calls);

        public UpdateApplyResult Apply(string verifiedStagedPath, string version)
        {
            Interlocked.Increment(ref _calls);
            Entered.Set();
            Release.Wait(Deadline);
            return new UpdateApplyResult(true, "applied");
        }
    }
}
