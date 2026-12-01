using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-016: <c>GET /v1/assistant/failures</c> on an in-process Kestrel host (ephemeral port, temp data root): owner-only,
/// read-only search of the failure memory with escaped LIKE wildcards, bounded limit and no echo of invalid input.
/// </summary>
[Trait("Category", "Slow")]
public sealed class FailuresEndpointTests : IDisposable
{
    private const string Route = "/v1/assistant/failures";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-failures-" + Guid.NewGuid().ToString("n"));

    public FailuresEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Without_a_valid_bearer_the_route_is_401(string? token)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(Route, bearer: false, token: token));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("self_initiative")]
    [InlineData("untrusted_content")]
    public async Task A_non_owner_origin_is_403_and_learns_nothing(string origin)
    {
        await using var host = await StartAsync();
        host.Seed("repo-a", "task_failed", "Distinctive text of a failure.");

        using var response = await host.SendAsync(host.Request(Route, origin: origin));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("task_failed", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Distinctive", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_origin_header_is_400()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(Route, origin: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_empty_memory_returns_an_empty_list()
    {
        await using var host = await StartAsync();

        var failures = await host.GetFailuresAsync("");

        Assert.Empty(failures);
    }

    [Fact]
    public async Task Entries_are_snake_case_newest_first_and_carry_no_internal_fields()
    {
        await using var host = await StartAsync();
        host.Seed("repo-a", "first_one", "Older.");
        host.Seed("repo-a", "second_one", "Newer.");
        host.Seed("repo-a", "second_one", "Newer, again.");

        var failures = await host.GetFailuresAsync("");

        Assert.Equal(["second_one", "first_one"], failures.Select(f => f.GetProperty("code").GetString()));
        var entry = failures[0];
        foreach (var name in new[]
                 {
                     "id", "source_type", "source_id", "repository_id", "provider", "code", "message", "retryable",
                     "status", "attempts", "first_seen", "last_seen",
                 })
        {
            Assert.True(entry.TryGetProperty(name, out _), $"missing {name}");
        }

        Assert.Equal(2, entry.GetProperty("attempts").GetInt32());
        Assert.Equal("recurring", entry.GetProperty("status").GetString());
        Assert.Equal("Newer, again.", entry.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Filters_by_text_code_status_and_repository()
    {
        await using var host = await StartAsync();
        host.Seed("repo-a", "task_timeout", "The task ran out of time.");
        host.Seed("repo-a", "check_failed", "A required check did not pass.");
        host.Seed("repo-b", "check_failed", "A required check did not pass.");
        host.Seed("repo-b", "check_failed", "A required check did not pass.");

        Assert.Equal(["task_timeout"], Codes(await host.GetFailuresAsync("?q=OUT%20OF%20TIME")));
        Assert.Equal(["task_timeout"], Codes(await host.GetFailuresAsync("?q=timeout")));
        Assert.Equal(2, (await host.GetFailuresAsync("?code=check_failed")).Count);
        Assert.Equal(["check_failed"], Codes(await host.GetFailuresAsync("?status=recurring")));
        Assert.Equal(2, (await host.GetFailuresAsync("?status=open")).Count);
        Assert.Equal(2, (await host.GetFailuresAsync("?repository_id=repo-a")).Count);
        Assert.Equal(["check_failed"], Codes(await host.GetFailuresAsync("?repository_id=repo-b&code=check_failed&status=recurring")));
        Assert.Empty(await host.GetFailuresAsync("?q=nothing%20matches"));
    }

    [Fact]
    public async Task Like_wildcards_in_the_text_are_literal()
    {
        await using var host = await StartAsync();
        host.Seed("repo-a", "task_timeout", "The task ran out of time.");
        host.Seed("repo-a", "check_failed", "Progress 100% done.");

        Assert.Equal(["check_failed"], Codes(await host.GetFailuresAsync("?q=%25")));
        Assert.Empty(await host.GetFailuresAsync("?q=10%25"));
        Assert.Empty(await host.GetFailuresAsync("?q=t_s"));
        Assert.Equal(["task_timeout"], Codes(await host.GetFailuresAsync("?q=k_t")));
    }

    [Fact]
    public async Task Limit_defaults_to_fifty_and_is_bounded_to_two_hundred()
    {
        await using var host = await StartAsync();
        for (var i = 0; i < 60; i++)
        {
            host.Seed("repo-a", $"code_{i}", "A failure.");
        }

        Assert.Equal(50, (await host.GetFailuresAsync("")).Count);
        Assert.Single(await host.GetFailuresAsync("?limit=1"));
        Assert.Equal(60, (await host.GetFailuresAsync("?limit=200")).Count);
        Assert.Equal(3, (await host.GetFailuresAsync("?limit=3")).Count);
    }

    [Theory]
    [InlineData("limit=0", "limit")]
    [InlineData("limit=201", "limit")]
    [InlineData("limit=-1", "limit")]
    [InlineData("limit=abc", "limit")]
    [InlineData("limit=", "limit")]
    [InlineData("limit=1&limit=2", "limit")]
    [InlineData("status=solvedish", "status")]
    [InlineData("code=Bad-Code", "code")]
    [InlineData("code=", "code")]
    [InlineData("q=", "q")]
    [InlineData("q=a%00b", "q")]
    [InlineData("q=a&q=b", "q")]
    [InlineData("repository_id=", "repository_id")]
    public async Task Invalid_parameters_are_400_naming_the_parameter(string query, string parameter)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(Route + "?" + query));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var document = JsonDocument.Parse(body);
        Assert.Equal("invalid_parameter", document.RootElement.GetProperty("error").GetString());
        Assert.Equal(parameter, document.RootElement.GetProperty("parameter").GetString());
    }

    [Fact]
    public async Task An_invalid_value_is_never_echoed()
    {
        await using var host = await StartAsync();
        const string Canary = "ECHO-CANARY-9c1d";

        using var codeResponse = await host.SendAsync(host.Request(Route + "?code=" + Canary));
        using var statusResponse = await host.SendAsync(host.Request(Route + "?status=" + Canary));
        using var limitResponse = await host.SendAsync(host.Request(Route + "?limit=" + Canary));
        using var longResponse = await host.SendAsync(host.Request(Route + "?q=" + new string('x', 201)));

        foreach (var response in new[] { codeResponse, statusResponse, limitResponse, longResponse })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(Canary, body, StringComparison.Ordinal);
            Assert.DoesNotContain("xxxxx", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_declared_retention_is_not_part_of_the_response()
    {
        await using var host = await StartAsync();
        host.Seed("repo-a", "task_failed", "A failure.");

        using var response = await host.SendAsync(host.Request(Route));
        var body = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain("retention", body, StringComparison.OrdinalIgnoreCase);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(JsonValueKind.Array, document.RootElement.GetProperty("failures").ValueKind);
    }

    private static string[] Codes(IReadOnlyList<JsonElement> failures) =>
        failures.Select(f => f.GetProperty("code").GetString()!).ToArray();

    private async Task<FailuresHost> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new FailuresHost(app, new Uri(address), token);
    }

    private sealed class FailuresHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly string _token;
        private readonly HttpClient _client;

        public FailuresHost(WebApplication app, Uri baseAddress, string token)
        {
            _app = app;
            _token = token;
            _client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public void Seed(string repository, string code, string message) =>
            _app.Services.GetRequiredService<IFailureMemoryStore>().Record(new FailureMemoryInput(
                FailureMemorySources.CodingTask, "ct-aaaaaaaaaaaa", repository, "claude_code", code, message, false));

        public HttpRequestMessage Request(string path, string? origin = "owner_command", bool bearer = true, string? token = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            if (bearer || token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? _token);
            }

            if (origin is not null)
            {
                request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
                request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            }

            return request;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            return await _client.SendAsync(request, cts.Token);
        }

        public async Task<IReadOnlyList<JsonElement>> GetFailuresAsync(string query)
        {
            using var response = await SendAsync(Request(Route + query));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.GetProperty("failures").EnumerateArray().Select(e => e.Clone()).ToList();
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
