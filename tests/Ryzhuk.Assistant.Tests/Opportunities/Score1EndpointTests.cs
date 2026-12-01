using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Opportunities;

/// <summary>SCORE1 follow-ups through <c>GET /v1/assistant/opportunities</c> on an in-process Kestrel host built like production: the owner's profile makes a card ready, and one request reads each input once.</summary>
[Trait("Category", "Slow")]
public sealed class Score1EndpointTests : IDisposable
{
    private const string Route = "/v1/assistant/opportunities";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-score1-" + Guid.NewGuid().ToString("n"));

    public Score1EndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private static object Body(string category, string title) => new
    {
        category,
        title,
        evidence = new[] { "https://a.example.com/x", "https://b.example.org/y" },
        cost_eur = 0,
        expected_revenue_90d_eur = 500,
        probability = 0.5,
        owner_hours = 1,
        time_to_first_euro_days = 30,
        risk = 0.1,
        fit = 0.5,
    };

    [Fact]
    public async Task The_list_reads_config_profiles_and_each_category_history_once_and_the_owners_profile_makes_the_card_ready()
    {
        Score1FollowUpTests.CountingConfig? config = null;
        Score1FollowUpTests.CountingProfiles? profiles = null;
        Score1FollowUpTests.CountingStore? store = null;
        var paths = new AssistantDataPaths(_dataRoot);
        await using var host = await StartAsync(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<CandidateCardConfigSource>(_ => config = new Score1FollowUpTests.CountingConfig(paths)));
            services.Replace(ServiceDescriptor.Singleton<CandidateProfileSource>(_ => profiles = new Score1FollowUpTests.CountingProfiles(paths)));
            services.Replace(ServiceDescriptor.Singleton<OpportunityStore>(_ => store = new Score1FollowUpTests.CountingStore(paths)));
        });
        File.WriteAllText(Path.Combine(_dataRoot, CandidateProfileSource.FileName), """{"profiles":{"digital_products":{"taint":"none","class":"read","destination":"local","reversible":true,"scope":"none","approval_steps":1}}}""");
        foreach (var (category, title) in new[] { ("digital_products", "Uno"), ("digital_products", "Due"), ("digital_products", "Tre"), ("services", "Quattro"), ("services", "Cinque") })
        {
            using var created = await host.SendAsync(HttpMethod.Post, Route, Body(category, title));
            Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        }

        (config!.Reads, profiles!.Reads) = (0, 0);
        store!.Queries.Clear();
        using var listed = await host.SendAsync(HttpMethod.Get, Route);
        using var rows = JsonDocument.Parse(await listed.Content.ReadAsStringAsync());

        Assert.Equal(5, rows.RootElement.GetArrayLength());
        Assert.Equal(1, config.Reads);
        Assert.Equal(1, profiles.Reads);
        Assert.Equal(2, store.Queries.Count);
        // Only the category the owner described can be ready; the other has no profile.
        var ready = rows.RootElement.EnumerateArray().ToDictionary(r => r.GetProperty("title").GetString()!, r => r.GetProperty("card").GetProperty("ready").GetBoolean());
        Assert.True(ready["Uno"] && ready["Due"] && ready["Tre"]);
        Assert.False(ready["Quattro"] || ready["Cinque"]);
    }

    private async Task<Host> StartAsync(Action<IServiceCollection> configure)
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0, configureServices: configure);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new Host(app, new Uri(address), app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
    }

    private sealed class Host(WebApplication app, Uri baseAddress, string token) : IAsyncDisposable
    {
        private readonly HttpClient _client = new() { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };

        public Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? json = null)
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            if (json is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(json), Encoding.UTF8, "application/json");
            }

            return _client.SendAsync(request);
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
