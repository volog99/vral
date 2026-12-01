using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.OwnerRules;

/// <summary>In-process Kestrel host built like production (real DI, shipped defaults, real audit ledger), shared by the TASK-047a endpoint tests.</summary>
internal sealed class OwnerApiHost : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly HttpClient _client;

    private OwnerApiHost(WebApplication app, Uri baseAddress, string token)
    {
        _app = app;
        Token = token;
        _client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
    }

    public string Token { get; }

    public IServiceProvider Services => _app.Services;

    /// <summary>
    /// Test-only <c>configureServices</c> for tests that drive <c>ExperimentRunner</c> by hand: removes the <c>ExperimentSupervisor</c> hosted service so no 10 s wall-clock tick races the test.
    /// Production composition is untouched (a test proves it still registers the supervisor).
    /// </summary>
    public static void WithoutExperimentSupervisor(Microsoft.Extensions.DependencyInjection.IServiceCollection services)
    {
        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)
            && d.ImplementationType == typeof(Ryzhuk.Assistant.Core.OpportunityExperiments.ExperimentSupervisor)).ToList())
        {
            services.Remove(descriptor);
        }
    }

    public static async Task<OwnerApiHost> StartAsync(string dataRoot, Action<Microsoft.Extensions.DependencyInjection.IServiceCollection>? configureServices = null, Action<Microsoft.AspNetCore.Routing.RouteGroupBuilder>? extraGroupEndpoints = null)
    {
        var app = AssistantApiHost.BuildCore([], dataRoot, 0, configureServices, null, extraGroupEndpoints);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new OwnerApiHost(app, new Uri(address), app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
    }

    public IReadOnlyList<AuditRecord> Audit(string prefix) =>
        _app.Services.GetRequiredService<AuditLedger>().ReadAll().Where(r => r.Action.StartsWith(prefix, StringComparison.Ordinal)).ToList();

    /// <summary>Replaces the audit file with a directory, so that every later append fails.</summary>
    public void BreakAuditLedger()
    {
        var auditLog = _app.Services.GetRequiredService<AssistantDataPaths>().AuditLogPath;
        TestDirectories.ReplaceFileWithDirectory(auditLog);
    }

    public HttpRequestMessage Request(HttpMethod method, string path, object? json = null, string? origin = "owner_command", bool bearer = true)
    {
        var request = new HttpRequestMessage(method, path);
        if (bearer)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        }

        if (origin is not null)
        {
            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        }

        if (json is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(json), Encoding.UTF8, "application/json");
        }

        return request;
    }

    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using (request)
        {
            return await _client.SendAsync(request, cts.Token);
        }
    }

    public async Task<(int Status, JsonElement Body)> CallAsync(HttpMethod method, string path, object? json = null, string? origin = "owner_command")
    {
        using var response = await SendAsync(Request(method, path, json, origin));
        var text = await response.Content.ReadAsStringAsync();
        return ((int)response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
