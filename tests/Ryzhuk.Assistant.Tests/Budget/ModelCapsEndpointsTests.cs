using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Tests.Budget;

/// <summary>SERVIZI1B: <c>GET</c>/<c>PUT /budget/model-caps</c> on an in-process Kestrel host (ephemeral port, temp data root), hostile pass.</summary>
[Trait("Category", "Slow")]
public sealed class ModelCapsEndpointsTests : IDisposable
{
    private const string ModelCaps = "/v1/assistant/budget/model-caps";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-modelcaps-" + Guid.NewGuid().ToString("n"));

    public ModelCapsEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    private async Task<(WebApplication App, Uri Address)> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        return (app, new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()));
    }

    private static HttpClient Client(Uri address, string? token, string? origin = "owner_command")
    {
        var client = new HttpClient { BaseAddress = address };
        if (token is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (origin is not null)
        {
            client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        }

        return client;
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    [Fact]
    public async Task ModelCaps_requires_bearer()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var anonymous = Client(address, null);
        using var wrong = Client(address, "wrong-token-value-zz");

        var get = await anonymous.GetAsync(ModelCaps);
        var put = await wrong.PutAsync(ModelCaps, Json("{\"model_id\":\"m1\",\"day_eur\":1}"));

        Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, put.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrong.GetAsync(ModelCaps)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsync(ModelCaps, Json("{\"model_id\":\"m1\",\"day_eur\":1}"))).StatusCode);
        Assert.DoesNotContain("wrong-token-value-zz", await put.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(app.Services.GetRequiredService<UsageGuard>().GetModelCaps());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"model_id\":\"m1\"}")] // a missing key must not silently lift a cap
    [InlineData("{\"day_eur\":1}")]
    [InlineData("{\"model_id\":5,\"day_eur\":1}")]
    [InlineData("{\"model_id\":\"m1\",\"day_eur\":\"x\"}")]
    [InlineData("{\"model_id\":\"m1\",\"day_eur\":-1}")]
    [InlineData("{\"model_id\":\"m1\",\"day_eur\":1.001}")]
    [InlineData("[]")]
    public async Task ModelCaps_rejects_malformed_json_and_wrong_types(string body)
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());

        var response = await client.PutAsync(ModelCaps, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(app.Services.GetRequiredService<UsageGuard>().GetModelCaps());
    }

    [Fact]
    public async Task ModelCaps_rejects_oversize_body()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());

        var response = await client.PutAsync(ModelCaps, Json("{\"model_id\":\"m1\",\"day_eur\":1,\"pad\":\"" + new string('x', 70 * 1024) + "\"}"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(app.Services.GetRequiredService<UsageGuard>().GetModelCaps());
    }

    [Fact]
    public async Task ModelCaps_put_is_idempotent_on_replay()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());

        var first = await client.PutAsync(ModelCaps, Json("{\"model_id\":\"m1\",\"day_eur\":2.5}"));
        var second = await client.PutAsync(ModelCaps, Json("{\"model_id\":\"m1\",\"day_eur\":2.5}"));
        var read = await client.GetStringAsync(ModelCaps);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        var cap = Assert.Single(app.Services.GetRequiredService<UsageGuard>().GetModelCaps());
        Assert.Equal(("m1", 250L), (cap.Key, cap.Value));
        Assert.Contains("\"model_id\":\"m1\"", read, StringComparison.Ordinal);
        Assert.Contains("\"day_eur\":2.5", read, StringComparison.Ordinal);
        Assert.Contains("\"spent_today_eur\":0", read, StringComparison.Ordinal);

        var cleared = await client.PutAsync(ModelCaps, Json("{\"model_id\":\"m1\",\"day_eur\":null}"));
        Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        Assert.Empty(app.Services.GetRequiredService<UsageGuard>().GetModelCaps());
    }

    [Theory]
    [InlineData("{\"model_id\":\"m\\u00001\",\"day_eur\":1}")]
    [InlineData("{\"model_id\":\"m\\u001b1\",\"day_eur\":1}")]
    [InlineData("{\"model_id\":\"m 1\",\"day_eur\":1}")]
    [InlineData("{\"model_id\":\"\",\"day_eur\":1}")]
    [InlineData("LONG")]
    [InlineData("CHARSET")]
    public async Task ModelCaps_rejects_hostile_model_id(string body)
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
        HttpContent content = body switch
        {
            "LONG" => Json("{\"model_id\":\"" + new string('a', 10_000) + "\",\"day_eur\":1}"),
            "CHARSET" => new StringContent("{\"model_id\":\"m1\",\"day_eur\":1}", Encoding.UTF8, "application/json"),
            _ => Json(body),
        };
        if (body == "CHARSET")
        {
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=utf-7");
        }

        var response = await client.PutAsync(ModelCaps, content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(app.Services.GetRequiredService<UsageGuard>().GetModelCaps());
    }

    [Fact]
    public async Task ModelCaps_refuses_a_non_owner_origin()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken(), origin: "self_initiative");

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(ModelCaps)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsync(ModelCaps, Json("{\"model_id\":\"m1\",\"day_eur\":1}"))).StatusCode);
        Assert.Empty(app.Services.GetRequiredService<UsageGuard>().GetModelCaps());
    }

    [Fact]
    public async Task A_failing_audit_on_PUT_answers_503_without_paths_and_leaves_the_stored_caps_unchanged()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
        var guard = app.Services.GetRequiredService<UsageGuard>();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsync(ModelCaps, Json("{\"model_id\":\"m1\",\"day_eur\":1}"))).StatusCode);
        var before = guard.GetModelCaps().ToDictionary(p => p.Key, p => p.Value);
        TestDirectories.ReplaceFileWithDirectory(new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(_dataRoot).AuditLogPath);

        var raised = await client.PutAsync(ModelCaps, Json("{\"model_id\":\"m1\",\"day_eur\":5}"));
        var inserted = await client.PutAsync(ModelCaps, Json("{\"model_id\":\"m2\",\"day_eur\":2}"));
        var cleared = await client.PutAsync(ModelCaps, Json("{\"model_id\":\"m1\",\"day_eur\":0}"));

        foreach (var response in new[] { raised, inserted, cleared })
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(_dataRoot, body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("audit.jsonl", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Exception", body, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(before, guard.GetModelCaps().ToDictionary(p => p.Key, p => p.Value));
    }
}
