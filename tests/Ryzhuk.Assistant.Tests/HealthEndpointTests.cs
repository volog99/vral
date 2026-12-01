using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Health;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK D1: <c>GET /v1/assistant/health</c> (owner auth, 30 s cache, rate-limited refresh) and the "Salute" panel section.</summary>
public sealed class HealthEndpointTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "ryzhuk-health-api-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task Health_requires_the_owner_token_and_runs_no_probe_without_it()
    {
        var doctor = new CountingDoctor();
        await using var host = await StartAsync(doctor);
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        using var anonymous = await client.GetAsync("/v1/assistant/health", Cts().Token);
        using var wrong = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/health");
        wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-the-token");
        using var wrongResponse = await client.SendAsync(wrong, Cts().Token);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongResponse.StatusCode);
        Assert.Equal(0, doctor.Calls);
    }

    [Fact]
    public async Task Health_returns_the_report_as_snake_case_json()
    {
        var doctor = new CountingDoctor();
        await using var host = await StartAsync(doctor);

        var (status, body, _) = await GetAsync(host, "/v1/assistant/health");

        Assert.Equal(HttpStatusCode.OK, status);
        using var document = JsonDocument.Parse(body);
        Assert.Equal("ok", document.RootElement.GetProperty("overall").GetString());
        Assert.True(document.RootElement.TryGetProperty("checked_at_utc", out _));
        var check = Assert.Single(document.RootElement.GetProperty("checks").EnumerateArray());
        Assert.Equal("data_dir", check.GetProperty("id").GetString());
        Assert.Equal("Cartella dati", check.GetProperty("title_it").GetString());
        Assert.Equal("ok", check.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Health_is_cached_for_thirty_seconds()
    {
        var doctor = new CountingDoctor();
        var clock = new HealthTestSupport.MutableClock(HealthTestSupport.Now);
        await using var host = await StartAsync(doctor, clock);

        await GetAsync(host, "/v1/assistant/health");
        clock.Advance(TimeSpan.FromSeconds(29));
        await GetAsync(host, "/v1/assistant/health");
        Assert.Equal(1, doctor.Calls);

        clock.Advance(TimeSpan.FromSeconds(2));
        await GetAsync(host, "/v1/assistant/health");
        Assert.Equal(2, doctor.Calls);
    }

    [Fact]
    public async Task Refresh_reruns_the_probes_but_is_rate_limited_to_one_per_ten_seconds()
    {
        var doctor = new CountingDoctor();
        var clock = new HealthTestSupport.MutableClock(HealthTestSupport.Now);
        await using var host = await StartAsync(doctor, clock);

        await GetAsync(host, "/v1/assistant/health");
        clock.Advance(TimeSpan.FromSeconds(11));
        var (refreshed, _, _) = await GetAsync(host, "/v1/assistant/health?refresh=1");
        Assert.Equal(HttpStatusCode.OK, refreshed);
        Assert.Equal(2, doctor.Calls);

        clock.Advance(TimeSpan.FromSeconds(3));
        var (limited, body, headers) = await GetAsync(host, "/v1/assistant/health?refresh=1");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited);
        Assert.Equal(2, doctor.Calls);
        Assert.Equal("7", Assert.Single(headers.GetValues("Retry-After")));
        using var document = JsonDocument.Parse(body);
        Assert.Equal("rate_limited", document.RootElement.GetProperty("error").GetString());
        Assert.Equal(7, document.RootElement.GetProperty("retry_after_seconds").GetInt32());

        // A plain read inside the window is still served from the cache.
        var (cached, _, _) = await GetAsync(host, "/v1/assistant/health");
        Assert.Equal(HttpStatusCode.OK, cached);
        Assert.Equal(2, doctor.Calls);
    }

    [Fact]
    public async Task A_doctor_that_throws_gives_a_500_without_any_exception_detail()
    {
        await using var host = await StartAsync(new ThrowingDoctor());

        var (status, body, _) = await GetAsync(host, "/v1/assistant/health");

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.DoesNotContain("SECRET-LEAK", body, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", body, StringComparison.Ordinal);
        Assert.DoesNotContain("at Ryzhuk", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_real_doctor_over_http_never_leaks_the_owner_token()
    {
        // The default (non-fake) doctor, with fake external probes, pointed at the host's own data directory.
        var options = HealthTestSupport.Options(_dataRoot, mode: HealthRunMode.Service);
        await using var host = await StartAsync(new HealthDoctor(options));

        var (status, body, _) = await GetAsync(host, "/v1/assistant/health");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain(host.Token, body, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(body);
        var token = document.RootElement.GetProperty("checks").EnumerateArray().Single(c => c.GetProperty("id").GetString() == "owner_token");
        Assert.Equal("ok", token.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Panel_contains_the_health_section_nav_link_and_spliced_script()
    {
        await using var host = await StartAsync(new CountingDoctor());
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        var html = await client.GetStringAsync("/assistant", Cts().Token);

        Assert.Contains(HealthPanel.SectionHtml, html, StringComparison.Ordinal);
        Assert.Contains(HealthPanel.Css, html, StringComparison.Ordinal);
        Assert.Contains(HealthPanel.Script, html, StringComparison.Ordinal);
        Assert.Equal("sistema", Panel.PanelHtml.LensOf(html, "health"));
        Assert.Contains("<h2>Salute</h2>", html, StringComparison.Ordinal);
        Assert.Contains("Ricontrolla", html, StringComparison.Ordinal);
        Assert.Contains("loadHealth(false)", html, StringComparison.Ordinal);
        Assert.Contains("\"/health\"+(refresh?\"?refresh=1\":\"\")", html, StringComparison.Ordinal);
        Assert.DoesNotContain("HEALTH_CSS", html, StringComparison.Ordinal);
        Assert.DoesNotContain("HEALTH_SECTION", html, StringComparison.Ordinal);
        Assert.DoesNotContain("HEALTH_SCRIPT", html, StringComparison.Ordinal);
        // The roadmap stays in its own lens, apart from the health section.
        Assert.Equal("lavori", Panel.PanelHtml.LensOf(html, "roadmap"));
    }

    [Fact]
    public void Health_script_renders_report_values_as_text_only()
    {
        var script = HealthPanel.Script;

        Assert.Contains("createElement", script, StringComparison.Ordinal);
        Assert.Contains("textContent", script, StringComparison.Ordinal);
        foreach (var forbidden in new[]
                 {
                     "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "srcdoc",
                     "createContextualFragment", "DOMParser", ".href=", ".src=", "onerror", "setAttribute(", ".style.", "style=",
                 })
        {
            Assert.DoesNotContain(forbidden, script, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain("<script", script + HealthPanel.SectionHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick", HealthPanel.SectionHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("style=", HealthPanel.SectionHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("innerHTML", HealthPanel.SectionHtml + HealthPanel.Css, StringComparison.OrdinalIgnoreCase);
    }

    private static CancellationTokenSource Cts() => new(TimeSpan.FromSeconds(60));

    private static async Task<(HttpStatusCode Status, string Body, HttpResponseHeaders Headers)> GetAsync(ApiHost host, string path)
    {
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
        using var cts = Cts();
        using var response = await client.SendAsync(request, cts.Token);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(cts.Token), response.Headers);
    }

    private async Task<ApiHost> StartAsync(IHealthDoctor doctor, TimeProvider? clock = null)
    {
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services => services.AddSingleton(new HealthReportCache(doctor, clock ?? TimeProvider.System)));
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new ApiHost(app, new Uri(address), token);
    }

    private sealed class CountingDoctor : IHealthDoctor
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<HealthReport> RunAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(new HealthReport(
                HealthTestSupport.Now,
                HealthStatus.Ok,
                [new HealthCheckResult("data_dir", "Cartella dati", HealthStatus.Ok, "La cartella dati esiste ed è scrivibile.")]));
        }
    }

    private sealed class ThrowingDoctor : IHealthDoctor
    {
        public Task<HealthReport> RunAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("SECRET-LEAK C:\\Users\\someone\\private\\file.txt");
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
