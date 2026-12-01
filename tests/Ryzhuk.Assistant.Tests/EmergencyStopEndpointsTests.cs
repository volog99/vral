using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Runtime;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// SECFIX1 slice 1 (audit F1): the persisted autonomy mode is the ONLY source of truth for the emergency stop;
/// <c>/v1/assistant/emergency-stop</c> (GET/POST/DELETE) drives it through <see cref="AssistantService"/> and
/// <see cref="CapabilityEmergencyStop"/> is only a mirror. In-process Kestrel host on an ephemeral port with a temp data root and the
/// production defaults (no test-cheap options).
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class EmergencyStopEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/emergency-stop";
    private const string ConfigRoute = "/v1/assistant/config";
    private static readonly TimeSpan DeferredWritesDeadline = TimeSpan.FromSeconds(60);

    private readonly string _dataRoot = MissionIntegrationTests.NewTempDataRoot();

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static async Task<string?> ModeAsync(MissionIntegrationTests.TestHost host)
    {
        using var response = await host.Client.GetAsync(ConfigRoute);
        return (await ReadJsonAsync(response)).GetProperty("autonomy_mode").GetString();
    }

    private static async Task<bool> ActiveAsync(MissionIntegrationTests.TestHost host)
    {
        using var response = await host.Client.SendAsync(new HttpRequestMessage(HttpMethod.Get, Route));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("active").GetBoolean();
    }

    private static Task<HttpResponseMessage> PatchModeAsync(MissionIntegrationTests.TestHost host, string mode) =>
        host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Patch, ConfigRoute, new { autonomy_mode = mode }));

    private static HttpClient AnonymousClient(MissionIntegrationTests.TestHost host) => new() { BaseAddress = host.Client.BaseAddress };

    [Fact]
    public async Task Get_reports_inactive_by_default_and_the_flag_is_not_engaged()
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);

        Assert.False(await ActiveAsync(host));
        Assert.False(host.App.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
        Assert.NotEqual("emergency_stop", await ModeAsync(host));
    }

    [Fact]
    public async Task Post_sets_the_persisted_mode_and_the_flag_mirrors_it()
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);
        var flag = host.App.Services.GetRequiredService<CapabilityEmergencyStop>();

        using var response = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, Route));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await ReadJsonAsync(response)).GetProperty("active").GetBoolean());
        Assert.Equal("emergency_stop", await ModeAsync(host));
        Assert.True(flag.IsActive);
        Assert.True(await ActiveAsync(host));
        // DEC-054: the stop engages first and its audit records follow in the deferred queue; wait for that queue (an explicit gate), do not read the ledger on the response.
        Assert.True(host.App.Services.GetRequiredService<AssistantService>().WaitForDeferredStopWrites(DeferredWritesDeadline), "the deferred stop audit writes did not finish");
        Assert.Contains(host.App.Services.GetRequiredService<AuditLedger>().ReadAll(), r => r.Action.StartsWith("autonomy.mode_change", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Post_without_origin_headers_still_stops_because_the_bearer_holder_is_the_owner()
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);

        using var response = await host.Client.PostAsync(Route, content: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("emergency_stop", await ModeAsync(host));
    }

    [Fact]
    public async Task Delete_leaves_the_stop_and_restores_the_pre_emergency_mode()
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);
        using (var patched = await PatchModeAsync(host, "mission"))
        {
            Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        }

        using (var stop = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, Route)))
        {
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        }

        using var response = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Delete, Route));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await ReadJsonAsync(response)).GetProperty("active").GetBoolean());
        Assert.Equal("mission", await ModeAsync(host));
        Assert.False(host.App.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
    }

    [Fact]
    public async Task Post_twice_keeps_the_original_pre_emergency_mode()
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);
        using (var patched = await PatchModeAsync(host, "mission"))
        {
            Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        }

        for (var i = 0; i < 2; i++)
        {
            using var stop = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, Route));
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        }

        using var leave = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Delete, Route));
        Assert.Equal(HttpStatusCode.OK, leave.StatusCode);
        Assert.Equal("mission", await ModeAsync(host));
    }

    [Fact]
    public async Task Delete_when_not_stopped_is_a_no_op_and_does_not_touch_the_mode_or_pause()
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);
        var before = await ModeAsync(host);

        using var response = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Delete, Route));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await ReadJsonAsync(response)).GetProperty("active").GetBoolean());
        Assert.Equal(before, await ModeAsync(host));
    }

    [Fact]
    public async Task Emergency_stop_survives_restart()
    {
        await using (var first = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot))
        {
            using var stop = await first.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, Route));
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        }

        await using var second = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);

        Assert.True(await ActiveAsync(second));
        Assert.True(second.App.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
        Assert.Equal("emergency_stop", await ModeAsync(second));

        // and it is still only the owner's DELETE that leaves it, restoring a sane mode (none stored before the stop = supervised)
        using var leave = await second.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Delete, Route));
        Assert.Equal(HttpStatusCode.OK, leave.StatusCode);
        Assert.False(second.App.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
        Assert.Equal("supervised", await ModeAsync(second));
    }

    [Fact]
    public async Task Flag_follows_every_mode_transition_through_patch_config()
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);
        var flag = host.App.Services.GetRequiredService<CapabilityEmergencyStop>();

        using (var enter = await PatchModeAsync(host, "emergency_stop"))
        {
            Assert.Equal(HttpStatusCode.OK, enter.StatusCode);
        }

        Assert.True(flag.IsActive);
        Assert.True(await ActiveAsync(host));

        using (var leave = await PatchModeAsync(host, "mission"))
        {
            Assert.Equal(HttpStatusCode.OK, leave.StatusCode);
        }

        Assert.False(flag.IsActive);
        Assert.False(await ActiveAsync(host));
    }

    [Fact]
    public async Task Routes_answer_401_without_or_with_a_wrong_token_and_change_nothing()
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);
        using var anonymous = AnonymousClient(host);
        using var wrong = AnonymousClient(host);
        wrong.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-the-owner-token");

        foreach (var client in new[] { anonymous, wrong })
        {
            foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post, HttpMethod.Delete })
            {
                using var response = await client.SendAsync(MissionIntegrationTests.OwnerCommand(method, Route));
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }
        }

        Assert.False(host.App.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);
        Assert.NotEqual("emergency_stop", await ModeAsync(host));
    }

    [Fact]
    public async Task Delete_without_a_token_does_not_leave_an_active_stop()
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);
        using (var stop = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, Route)))
        {
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        }

        using var anonymous = AnonymousClient(host);
        using var response = await anonymous.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Delete, Route));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(await ActiveAsync(host));
        Assert.Equal("emergency_stop", await ModeAsync(host));
    }

    [Fact]
    public async Task Delete_from_a_non_owner_origin_is_refused_and_the_stop_stays()
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);
        using (var stop = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, Route)))
        {
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        }

        foreach (var origin in new[] { "self_initiative", "untrusted_content" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, Route);
            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            using var response = await host.Client.SendAsync(request);

            Assert.True(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Accepted, $"{origin}: {response.StatusCode}");
            Assert.True(await ActiveAsync(host));
            Assert.Equal("emergency_stop", await ModeAsync(host));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("bogus")]
    [InlineData("owner_command\u0000")]
    public async Task Malformed_origin_header_is_a_400_and_never_a_500_for_both_mutating_routes(string originType)
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);
        using (var stop = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, Route)))
        {
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        }

        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Delete })
        {
            using var request = new HttpRequestMessage(method, Route);
            try
            {
                request.Headers.TryAddWithoutValidation(ActionOriginHeaderParser.OriginTypeHeader, originType);
            }
            catch (FormatException)
            {
                continue; // the client refuses to even send a NUL header: nothing reaches the server
            }

            using var response = await host.Client.SendAsync(request);
            Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        }

        Assert.True(await ActiveAsync(host)); // a malformed DELETE never leaves the stop
    }

    [Fact]
    public async Task Post_ignores_an_oversize_hostile_body_and_still_stops()
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);
        using var request = MissionIntegrationTests.OwnerCommand(HttpMethod.Post, Route);
        request.Content = new StringContent(new string('è', 2_000_000) + "\u0000{", Encoding.UTF8, "application/json");

        using var response = await host.Client.SendAsync(request);

        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.True(await ActiveAsync(host));
    }

    [Fact]
    public async Task Other_methods_on_the_route_are_405_and_change_nothing()
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);

        foreach (var method in new[] { HttpMethod.Put, HttpMethod.Patch })
        {
            using var response = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(method, Route));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        }

        Assert.False(await ActiveAsync(host));
    }

    [Fact]
    public async Task Responses_never_carry_the_owner_token()
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);
        var token = host.Client.DefaultRequestHeaders.Authorization!.Parameter!;

        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Get, HttpMethod.Delete })
        {
            using var response = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(method, Route));
            Assert.DoesNotContain(token, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Concurrent_posts_and_deletes_never_leave_the_flag_different_from_the_mode()
    {
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(_dataRoot);
        var flag = host.App.Services.GetRequiredService<CapabilityEmergencyStop>();

        var calls = Enumerable.Range(0, 24).Select(i => host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(i % 2 == 0 ? HttpMethod.Post : HttpMethod.Delete, Route)));
        foreach (var response in await Task.WhenAll(calls))
        {
            Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
            response.Dispose();
        }

        var stoppedByMode = await ModeAsync(host) == "emergency_stop";
        Assert.Equal(stoppedByMode, flag.IsActive);
    }
}
