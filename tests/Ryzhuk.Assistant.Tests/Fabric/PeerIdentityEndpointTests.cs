using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Fabric;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Fabric;

/// <summary>TASK-019a: <c>GET /v1/assistant/peer/identity</c> on an in-process Kestrel host (ephemeral port, temp data root).</summary>
[Trait("Category", "Slow")]
public sealed class PeerIdentityEndpointTests : IDisposable
{
    private const string Route = "/v1/assistant/peer/identity";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-peer-identity-api-" + Guid.NewGuid().ToString("n"));

    public PeerIdentityEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private async Task<TestHost> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new TestHost(app, new Uri(address));
    }

    [Fact]
    public async Task Owner_gets_the_public_identity_document_and_nothing_private()
    {
        await using var host = await StartAsync();
        using var client = host.Client(bearer: true);

        using var response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(raw);
        var root = document.RootElement;
        Assert.Equal(
            ["created_at", "device_type", "key_fingerprint", "key_type", "public_key", "schema_version", "status", "type"],
            root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("ryzhuk.peer.identity", root.GetProperty("type").GetString());
        Assert.Equal("1.0", root.GetProperty("schema_version").GetString());
        Assert.Equal("ed25519", root.GetProperty("key_type").GetString());
        Assert.Equal("pc", root.GetProperty("device_type").GetString());
        Assert.Equal("active", root.GetProperty("status").GetString());
        var publicKey = Base64Url.DecodeFromChars(root.GetProperty("public_key").GetString()!);
        Assert.Equal(32, publicKey.Length);
        Assert.Equal("sha256:" + Convert.ToHexStringLower(SHA256.HashData(publicKey)), root.GetProperty("key_fingerprint").GetString());
        Assert.True(root.GetProperty("created_at").GetDateTimeOffset() <= DateTimeOffset.UtcNow.AddMinutes(1));

        // The same identity as the one persisted in the data dir, and no private material in the body.
        using var reader = new PeerIdentityStore(new AssistantDataPaths(_dataRoot));
        var persisted = reader.GetPublicIdentity();
        Assert.Equal(persisted.KeyFingerprint, root.GetProperty("key_fingerprint").GetString());
        Assert.DoesNotContain("private", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("seed", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Second_call_returns_the_same_identity()
    {
        await using var host = await StartAsync();
        using var client = host.Client(bearer: true);

        var first = await client.GetStringAsync(Route);
        var second = await client.GetStringAsync(Route);

        Assert.Equal(first, second);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Without_the_owner_bearer_the_route_is_401_and_reveals_nothing(string? token)
    {
        await using var host = await StartAsync();
        using var client = host.Client(bearer: false);
        if (token is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("public_key", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ed25519", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("self_initiative")]
    [InlineData("untrusted_content")]
    public async Task A_non_owner_origin_is_403_and_reveals_nothing(string origin)
    {
        await using var host = await StartAsync();
        using var client = host.Client(bearer: true, origin: origin);

        using var response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("public_key", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ed25519", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_request_without_an_origin_is_400()
    {
        await using var host = await StartAsync();
        using var client = host.Client(bearer: true, origin: null);

        using var response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_unusable_identity_file_is_503_with_a_fixed_code_the_host_still_starts_and_the_file_is_untouched()
    {
        var path = new AssistantDataPaths(_dataRoot).PeerIdentityPath;
        File.WriteAllText(path, "{ not a valid identity }");
        var before = File.ReadAllBytes(path);

        await using var host = await StartAsync();
        using var client = host.Client(bearer: true);
        using var response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("""{"error":"peer_identity_unavailable"}""", await response.Content.ReadAsStringAsync());
        Assert.Equal(before, File.ReadAllBytes(path));

        // The rest of the API keeps working.
        using var status = await client.GetAsync("/v1/assistant/status");
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
    }

    private sealed class TestHost(WebApplication app, Uri baseAddress) : IAsyncDisposable
    {
        public HttpClient Client(bool bearer, string? origin = "owner_command")
        {
            var client = new HttpClient { BaseAddress = baseAddress };
            if (bearer)
            {
                var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            if (origin is not null)
            {
                client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
                client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            }

            return client;
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
