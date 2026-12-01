using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// QUALFIX1 S6 (audit R12): GET /missions and GET /approvals return a bounded page (default 200, max 1000, newest first) with a stable cursor,
/// 400 validation_error on a bad limit or cursor, a plain JSON array body, and stay behind the owner bearer. In-process Kestrel host, production defaults.
/// </summary>
/// <remarks>TESTSPEED2: every test only reads, so the class shares one host seeded once (1000 missions, 1000 pending + 100 approved approvals, one transaction each).</remarks>
[Trait("Category", "Slow")]
public sealed class ListPagingEndpointTests(ListPagingEndpointTests.SeededHost host) : IClassFixture<ListPagingEndpointTests.SeededHost>
{
    private const string MissionsRoute = "/v1/assistant/missions";
    private const string ApprovalsRoute = "/v1/assistant/approvals";
    private const string CursorHeader = "X-Next-Cursor";

    // Only 10 distinct timestamps for 1000 rows: the cursor must be stable under equal created_at.
    private static string StampFor(int i) => new DateTimeOffset(2026, 10, 1, 8, 0, 0, TimeSpan.Zero).AddMinutes(i % 10).ToString("O");

    private static MissionRecord Mission(int i) => new()
    {
        Id = $"m-{i:D4}",
        Goal = "paging",
        WorkingFolder = Path.Combine(Path.GetTempPath(), "rz-paging-not-used"),
        Branch = "rz/paging",
        RepositoryId = "test-repo",
        BudgetCapEur = 1m,
        AcceptanceCriteria = [],
        Status = MissionStatus.Paused,
        TranscriptJson = "[]",
        CreatedAt = StampFor(i),
        UpdatedAt = StampFor(i),
    };

    private static ApprovalRecord Approval(int i, ApprovalState state = ApprovalState.Pending) => new()
    {
        Id = $"a-{i:D4}",
        Kind = ApprovalKind.Approval,
        ResourceRef = "res:" + i,
        State = state,
        RequestedBy = "test",
        Reason = "paging",
        CreatedAt = StampFor(i),
        ExpiresAt = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero).ToString("O"),
        ActionKind = "test.paging",
        PayloadJson = "{}",
    };

    private static List<string> Newest(IEnumerable<(string Id, string At)> rows) =>
        rows.OrderByDescending(r => r.At, StringComparer.Ordinal).ThenByDescending(r => r.Id, StringComparer.Ordinal).Select(r => r.Id).ToList();

    [Theory]
    [InlineData(MissionsRoute, null)]
    [InlineData(MissionsRoute, "wrong-token")]
    [InlineData(ApprovalsRoute, null)]
    [InlineData(ApprovalsRoute, "wrong-token")]
    public async Task Both_list_routes_require_the_owner_bearer(string route, string? token)
    {
        var (status, _, _) = await GetAsync(host, route, token ?? "", sendBearer: token is not null);
        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [Fact]
    public async Task Missions_default_page_is_the_200_newest_of_1000_as_a_plain_array_with_a_next_cursor()
    {
        var expected = Newest(Enumerable.Range(0, 1000).Select(i => ($"m-{i:D4}", StampFor(i))));

        var (status, body, headers) = await GetAsync(host, MissionsRoute, host.Token);

        Assert.Equal(HttpStatusCode.OK, status);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.Equal(expected.Take(200), doc.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetString()!));
        Assert.True(headers.Contains(CursorHeader));
    }

    [Fact]
    public async Task Missions_cursor_pages_return_every_one_of_1000_rows_once_in_order_even_under_equal_timestamps()
    {
        var expected = Newest(Enumerable.Range(0, 1000).Select(i => ($"m-{i:D4}", StampFor(i))));

        var seen = await WalkAsync(host, MissionsRoute, "limit=137");

        Assert.Equal(expected, seen);
    }

    [Fact]
    public async Task Missions_limit_1000_returns_everything_and_no_cursor_on_the_last_page()
    {
        var (status, body, headers) = await GetAsync(host, MissionsRoute + "?limit=1000", host.Token);

        Assert.Equal(HttpStatusCode.OK, status);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal(1000, doc.RootElement.GetArrayLength());
        Assert.False(headers.Contains(CursorHeader));
    }

    [Fact]
    public async Task Approvals_list_pages_only_pending_rows_newest_first_with_a_stable_cursor()
    {
        var expected = Newest(Enumerable.Range(0, 1000).Select(i => ($"a-{i:D4}", StampFor(i))));

        var (status, body, _) = await GetAsync(host, ApprovalsRoute, host.Token);
        Assert.Equal(HttpStatusCode.OK, status);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal(expected.Take(200), doc.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetString()!));

        Assert.Equal(expected, await WalkAsync(host, ApprovalsRoute, "limit=333"));
    }

    [Theory]
    [InlineData(MissionsRoute, "limit=0")]
    [InlineData(MissionsRoute, "limit=1001")]
    [InlineData(MissionsRoute, "limit=-5")]
    [InlineData(MissionsRoute, "limit=abc")]
    [InlineData(MissionsRoute, "limit=99999999999999999999")]
    [InlineData(MissionsRoute, "before=not-a-cursor")]
    [InlineData(MissionsRoute, "before=%00")]
    [InlineData(MissionsRoute, "before=%C3%A8%C3%A8%C3%A8")]
    [InlineData(ApprovalsRoute, "limit=0")]
    [InlineData(ApprovalsRoute, "limit=1001")]
    [InlineData(ApprovalsRoute, "limit=abc")]
    [InlineData(ApprovalsRoute, "before=not-a-cursor")]
    [InlineData(ApprovalsRoute, "before=%00")]
    public async Task Bad_limit_or_cursor_gives_400_validation_error_without_echoing_the_value(string route, string query)
    {
        var (status, body, _) = await GetAsync(host, route + "?" + query, host.Token);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("validation_error", doc.RootElement.GetProperty("error").GetString());
        Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("message").GetString()));
        Assert.DoesNotContain("not-a-cursor", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_very_long_cursor_gives_400_not_500()
    {
        var (status, _, _) = await GetAsync(host, MissionsRoute + "?before=" + new string('A', 3_000), host.Token);
        Assert.Equal(HttpStatusCode.BadRequest, status);

        // Beyond Kestrel's request-line cap the transport refuses it (4xx); it must never reach a 5xx.
        var (huge, _, _) = await GetAsync(host, MissionsRoute + "?before=" + new string('A', 20_000), host.Token);
        Assert.InRange((int)huge, 400, 499);
    }

    private static async Task<List<string>> WalkAsync(SeededHost host, string route, string firstQuery)
    {
        var seen = new List<string>();
        string? cursor = null;
        for (var guard = 0; guard < 50; guard++)
        {
            var query = firstQuery + (cursor is null ? "" : "&before=" + Uri.EscapeDataString(cursor));
            var (status, body, headers) = await GetAsync(host, route + "?" + query, host.Token);
            Assert.Equal(HttpStatusCode.OK, status);
            using var doc = JsonDocument.Parse(body);
            seen.AddRange(doc.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetString()!));
            cursor = headers.TryGetValues(CursorHeader, out var values) ? values.Single() : null;
            if (cursor is null) return seen;
        }

        Assert.Fail("paging did not terminate");
        return seen;
    }

    private static async Task<(HttpStatusCode Status, string Body, HttpResponseHeaders Headers)> GetAsync(SeededHost host, string route, string token, bool sendBearer = true)
    {
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        if (sendBearer) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var response = await client.SendAsync(request, cts.Token);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(cts.Token), response.Headers);
    }

    /// <summary>One in-process host (production defaults) for the whole class, seeded once before the first test.</summary>
    public sealed class SeededHost : IAsyncLifetime
    {
        private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-paging-" + Guid.NewGuid().ToString("n"));
        private WebApplication _app = null!;

        public Uri BaseAddress { get; private set; } = null!;
        public string Token { get; private set; } = null!;

        public async Task InitializeAsync()
        {
            _app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
            await _app.StartAsync();
            BaseAddress = new Uri(_app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
            Token = _app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();

            // The stores own the schema: resolve them before seeding their tables directly.
            _app.Services.GetRequiredService<MissionStore>();
            _app.Services.GetRequiredService<ApprovalStore>();
            var database = _app.Services.GetRequiredService<AssistantDataPaths>().DatabasePath;
            BulkSeed.Missions(database, Enumerable.Range(0, 1000).Select(i => Mission(i)));
            BulkSeed.Approvals(database, Enumerable.Range(0, 1000).Select(i => Approval(i))
                .Concat(Enumerable.Range(1000, 100).Select(i => Approval(i, ApprovalState.Approved))));
        }

        public async Task DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }
}
