using System.Net;
using System.Text;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>AUDITFIX1B (GAP-S3): the effective levels of PUT /permissions are kept and exposed, never invented.</summary>
public sealed class PermissionSyncLevelsTests : IDisposable
{
    private const string OkBody =
        """{"applied":{"comandi":"ask"},"diff":{"comandi":{"before":"off","requested":"on","after":"ask"}},"blocked":["governor_manage"],"unmapped":["browser_control"]}""";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-permsync-levels-" + Guid.NewGuid().ToString("n"));
    private readonly AuditLedger _ledger;
    private readonly ScriptedHandler _http = new();
    private readonly RyzhukOsAdapterClient _adapter;

    public PermissionSyncLevelsTests()
    {
        Directory.CreateDirectory(_dataRoot);
        var paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        TestPeerToken.Write(Path.Combine(_dataRoot, "ryzhuk_os_peer.token"), "test-peer-token-permsync-levels");
        _ledger = new AuditLedger(paths);
        _adapter = new RyzhukOsAdapterClient(
            new RyzhukOsPeerTokenStore(paths),
            new RyzhukOsReachabilityTracker(new AssistantEventBus()),
            new HttpClient(_http) { Timeout = Timeout.InfiniteTimeSpan },
            timeProvider: null,
            baseUrl: "http://127.0.0.1:8801/api/assistant-adapter/v1");
    }

    public void Dispose()
    {
        _adapter.Dispose();
        TestDirectories.DeleteRecursive(_dataRoot);
    }

    /// <summary>Answers each PUT with the next scripted (status, body); the last entry repeats.</summary>
    private sealed class ScriptedHandler : HttpMessageHandler
    {
        public List<(HttpStatusCode Status, string Body)> Script { get; } = [];

        private int _calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var index = Math.Min(Interlocked.Increment(ref _calls), Script.Count) - 1;
            var (status, body) = Script[index];
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private PermissionSyncService Create() =>
        new(new AssistantEventBus(), _adapter, () => new Dictionary<string, PermissionEntry> { ["execute_commands"] = new() { State = PermissionToggle.On } }, _ledger, startLoops: false);

    [Fact]
    public async Task FailedSyncAfterOk_KeepsLastKnownLevels_MarkedStale()
    {
        _http.Script.Add((HttpStatusCode.OK, OkBody));
        _http.Script.Add((HttpStatusCode.InternalServerError, """{"error":"boom"}"""));
        using var service = Create();

        await service.FlushIfDueAsync(CancellationToken.None);
        Assert.False(service.GetStatus().LevelsStale);

        service.ApplyTrigger();
        await service.FlushIfDueAsync(CancellationToken.None);

        var status = service.GetStatus();
        Assert.NotNull(status.LastError);
        Assert.True(status.LevelsStale, "levels from an earlier sync must be marked not up to date after a failed sync");
        Assert.Equal("ask", status.Applied!["comandi"]);
        Assert.Equal(["governor_manage"], status.Blocked!);
        Assert.Equal(["browser_control"], status.Unmapped!);
    }

    [Fact]
    public async Task FailedSyncWithoutEarlierOk_InventsNoLevels()
    {
        _http.Script.Add((HttpStatusCode.InternalServerError, """{"error":"boom"}"""));
        using var service = Create();

        await service.FlushIfDueAsync(CancellationToken.None);

        var status = service.GetStatus();
        Assert.NotNull(status.LastError);
        Assert.Null(status.Applied);
        Assert.Null(status.Reduced);
        Assert.Null(status.Blocked);
        Assert.Null(status.Unmapped);
        Assert.Null(status.LevelsAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{\"applied\":null}")]
    [InlineData("{\"applied\":{\"comandi\":\"ask\"},\"diff\":{\"comandi\":null}}")]
    [InlineData("{\"applied\":[1,2]}")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"applied\":{\"comandi\":\"ask\"}}")]
    [InlineData("{\"applied\":{},\"diff\":{},\"blocked\":[]}")]
    [InlineData("{\"applied\":{},\"diff\":{\"comandi\":{\"before\":\"off\",\"requested\":\"on\",\"after\":null}},\"blocked\":[],\"unmapped\":[]}")]
    public async Task EmptyOrMalformedBody_CreatesNoLevels_AndKeepsTheMatrixPending(string body)
    {
        _http.Script.Add((HttpStatusCode.OK, body));
        using var service = Create();

        await service.FlushIfDueAsync(CancellationToken.None);

        Assert.Contains(_ledger.ReadAll(), r => r.Action == "permission_sync" && r.Outcome == "error");
        var status = service.GetStatus();
        Assert.Null(status.Applied);
        Assert.Null(status.Reduced);
        Assert.Null(status.Blocked);
        Assert.Null(status.Unmapped);
        Assert.NotNull(status.LastError);
        Assert.True(status.Pending, "an unreadable answer is not a confirmed sync");
    }

    [Fact]
    public async Task MalformedBodyAfterOk_KeepsEarlierLevels_MarkedStale()
    {
        _http.Script.Add((HttpStatusCode.OK, OkBody));
        _http.Script.Add((HttpStatusCode.OK, "null"));
        using var service = Create();

        await service.FlushIfDueAsync(CancellationToken.None);
        service.ApplyTrigger();
        await service.FlushIfDueAsync(CancellationToken.None);

        var status = service.GetStatus();
        Assert.True(status.LevelsStale);
        Assert.Equal("ask", status.Applied!["comandi"]);
    }
}

/// <summary>AUDITFIX1B criterion 1 against the HTTP fake of Ryzhuk OS (real listener: Slow).</summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class PermissionSyncLevelsFakeServerTests : IDisposable
{
    private const string PeerToken = "test-peer-token-permsync-levels-fake";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-permsync-levels-fake-" + Guid.NewGuid().ToString("n"));

    public PermissionSyncLevelsFakeServerTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    [Fact]
    public async Task OkSync_ExposesApplied_ReducedByTheOs_Blocked_AndUnmapped()
    {
        var paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        TestPeerToken.Write(Path.Combine(_dataRoot, "ryzhuk_os_peer.token"), PeerToken);
        using var fake = FakeRyzhukOsAdapterServer.Start(PeerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fake.PermissionsSyncResponse = new RyzhukOsPermissionSyncResult
        {
            Applied = new Dictionary<string, string> { ["comandi"] = "ask", ["memoria"] = "on" },
            Diff = new Dictionary<string, RyzhukOsPermissionDiffEntry>
            {
                ["comandi"] = new() { Before = "off", Requested = "on", After = "ask" }, // reduced by Ryzhuk OS
                ["memoria"] = new() { Before = "off", Requested = "on", After = "on" },
            },
            Blocked = ["governor_manage"],
            Unmapped = ["browser_control"],
        };
        using var adapter = new RyzhukOsAdapterClient(
            new RyzhukOsPeerTokenStore(paths),
            new RyzhukOsReachabilityTracker(new AssistantEventBus()),
            new HttpClient { Timeout = TimeSpan.FromSeconds(10) },
            timeProvider: null,
            baseUrl: fake.BaseUrl);
        using var service = new PermissionSyncService(
            new AssistantEventBus(), adapter, () => new Dictionary<string, PermissionEntry> { ["execute_commands"] = new() { State = PermissionToggle.On } }, new AuditLedger(paths), startLoops: false);

        await service.FlushIfDueAsync(CancellationToken.None);

        var status = service.GetStatus();
        Assert.Null(status.LastError);
        Assert.Equal("ask", status.Applied!["comandi"]);
        Assert.Equal("on", status.Applied["memoria"]);
        var reduced = Assert.Single(status.Reduced!);
        Assert.Equal("comandi", reduced.Key);
        Assert.Equal("on", reduced.Value.Requested);
        Assert.Equal("ask", reduced.Value.After);
        Assert.Equal(["governor_manage"], status.Blocked!);
        Assert.Equal(["browser_control"], status.Unmapped!);
        Assert.False(status.LevelsStale);
        Assert.NotNull(status.LevelsAt);
    }
}
