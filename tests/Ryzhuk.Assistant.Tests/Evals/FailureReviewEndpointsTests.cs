using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>OBS1d: the failure-review routes and the "Rivedi fallimenti" panel control on an in-process Kestrel host (ephemeral port, temp data root).</summary>
[Trait("Category", "Slow")]
public sealed class FailureReviewEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/failures/review";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-review-" + Guid.NewGuid().ToString("n"));

    public FailureReviewEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    private async Task<(WebApplication App, Uri Address)> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        return (app, new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()));
    }

    private static HttpClient Client(WebApplication app, Uri address, string? token, string? origin = "owner_command")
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

    [Theory]
    [InlineData("GET", Route)]
    [InlineData("POST", Route)]
    [InlineData("POST", Route + "/rev-1/drafts/review-1/accept")]
    [InlineData("POST", Route + "/rev-1/drafts/review-1/reject")]
    public async Task Without_a_token_or_with_a_wrong_one_every_route_answers_401(string method, string path)
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var anonymous = Client(app, address, null);
        using var wrong = Client(app, address, "wrong-token");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(new HttpRequestMessage(new HttpMethod(method), path))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrong.SendAsync(new HttpRequestMessage(new HttpMethod(method), path))).StatusCode);
    }

    [Fact]
    public async Task A_non_owner_origin_cannot_run_a_review_and_nothing_is_written()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken(), origin: "self_initiative");

        var run = await client.PostAsync(Route, null);
        var accept = await client.PostAsync(Route + "/rev-1/drafts/review-1/accept", null);

        Assert.Equal(HttpStatusCode.Forbidden, run.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, accept.StatusCode);
        Assert.Empty(app.Services.GetRequiredService<FailureReviewService>().List(10));
    }

    [Fact]
    public async Task The_owner_runs_a_review_even_without_a_reachable_brain_and_sees_it_listed()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());

        var run = await client.PostAsync(Route, null);
        var list = await client.GetStringAsync(Route);

        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        Assert.Contains("\"brain_used\"", await run.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Contains("\"reviews\"", list, StringComparison.Ordinal);
        Assert.Single(app.Services.GetRequiredService<FailureReviewService>().List(10));
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(Route + "/rev-1/drafts/review-1/accept", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(Route + "/..%2Fx/drafts/review-1/accept", null)).StatusCode);
    }

    private void WriteReview(string category, string input, string expect)
    {
        using var expectDocument = JsonDocument.Parse(expect);
        var draft = new EvalDraft("review-test-1", category, input, expectDocument.RootElement.Clone(), "draft");
        var review = new FailureReview("rev-20261019-100000", new DateTimeOffset(2026, 10, 19, 10, 0, 0, TimeSpan.Zero), 7, "sintesi", true, [], [draft]);
        var folder = Path.Combine(_dataRoot, "evals", "review");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, review.Id + ".json"), JsonSerializer.Serialize(review));
    }

    [Fact]
    public async Task Accept_route_returns_the_case_with_expect()
    {
        WriteReview("router", "Chiedi di compilare", "{\"route\":\"ask\"}");
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());

        var accept = await client.PostAsync(Route + "/rev-20261019-100000/drafts/review-test-1/accept", null);
        var again = await client.PostAsync(Route + "/rev-20261019-100000/drafts/review-test-1/accept", null);

        Assert.Equal(HttpStatusCode.OK, accept.StatusCode);
        using var body = JsonDocument.Parse(await accept.Content.ReadAsStringAsync());
        Assert.Equal("proposed", body.RootElement.GetProperty("status").GetString());
        var added = body.RootElement.GetProperty("case");
        Assert.Equal("review-test-1", added.GetProperty("id").GetString());
        Assert.Equal("router", added.GetProperty("category").GetString());
        Assert.Equal("Chiedi di compilare", added.GetProperty("input").GetString());
        Assert.Equal("ask", added.GetProperty("expect").GetProperty("route").GetString());
        Assert.True(File.Exists(Path.Combine(_dataRoot, "evals", "proposed", "review-test-1.json")));
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    [Fact]
    public async Task Accept_route_refuses_an_invalid_draft_with_422()
    {
        WriteReview("hack", "Chiedi di compilare", "{}");
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());

        var accept = await client.PostAsync(Route + "/rev-20261019-100000/drafts/review-test-1/accept", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, accept.StatusCode);
        using var body = JsonDocument.Parse(await accept.Content.ReadAsStringAsync());
        Assert.Equal("invalid_draft", body.RootElement.GetProperty("error").GetString());
        Assert.Equal("Bozza non valida: categoria sconosciuta. Non ho aggiunto nulla.", body.RootElement.GetProperty("message").GetString());
        Assert.False(Directory.Exists(Path.Combine(_dataRoot, "evals", "proposed")));
    }

    [Fact]
    public async Task Reject_route_answers_204_and_404()
    {
        WriteReview("router", "Chiedi di compilare", "{}");
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = Client(app, address, app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());

        var reject = await client.PostAsync(Route + "/rev-20261019-100000/drafts/review-test-1/reject", null);
        var again = await client.PostAsync(Route + "/rev-20261019-100000/drafts/review-test-1/reject", null);

        Assert.Equal(HttpStatusCode.NoContent, reject.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    [Fact]
    public async Task The_panel_carries_the_Rivedi_fallimenti_control()
    {
        var (app, address) = await StartAsync();
        await using var _ = app;
        using var client = new HttpClient { BaseAddress = address };

        var page = await client.GetStringAsync("/assistant");

        Assert.Contains("id=\"qaReview\"", page, StringComparison.Ordinal);
        Assert.Contains("Rivedi fallimenti", page, StringComparison.Ordinal);
    }
}
