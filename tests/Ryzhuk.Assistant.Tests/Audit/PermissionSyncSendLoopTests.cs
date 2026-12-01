using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Diagnostics;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>STAB6-S1: an exception that escapes one permission-sync round is swallowed so the loop survives, but it leaves a trace made of codes only.</summary>
public sealed class PermissionSyncSendLoopTests : IDisposable
{
    private const string Secret = "SECRET-xyz";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-permsync-loop-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;

    public PermissionSyncSendLoopTests()
    {
        Directory.CreateDirectory(_dataRoot);
        _paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        TestPeerToken.Write(Path.Combine(_dataRoot, "ryzhuk_os_peer.token"), "test-peer-token-permsync-loop");
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException(Secret);
    }

    private RyzhukOsAdapterClient ThrowingAdapter() => new(
        new RyzhukOsPeerTokenStore(_paths),
        new RyzhukOsReachabilityTracker(new AssistantEventBus()),
        new HttpClient(new ThrowingHandler()) { Timeout = Timeout.InfiniteTimeSpan },
        timeProvider: null,
        baseUrl: "http://127.0.0.1:8801/api/assistant-adapter/v1");

    private static IReadOnlyDictionary<string, PermissionEntry> Matrix() =>
        new Dictionary<string, PermissionEntry> { ["execute_commands"] = new() { State = PermissionToggle.On } };

    [Fact]
    public async Task SendLoopFailure_IsCountedWithoutMessage()
    {
        using var adapter = ThrowingAdapter();
        var sendLoopErrors = new BackgroundErrorCounter();
        using var service = new PermissionSyncService(new AssistantEventBus(), adapter, Matrix, new AuditLedger(_paths), startLoops: true, sendLoopErrors: sendLoopErrors);

        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (service.GetStatus().SendFailures < 1)
        {
            guard.Token.ThrowIfCancellationRequested();
            await Task.Delay(5);
        }

        var status = service.GetStatus();
        Assert.Equal("send_loop: InvalidOperationException", status.LastSendError);
        var snapshot = sendLoopErrors.Snapshot();
        Assert.True(snapshot.Count >= 1, "injected counter saw " + snapshot.Count);
        Assert.Equal("permission_sync.send_loop", snapshot.LastSite);
        var everything = System.Text.Json.JsonSerializer.Serialize(status, RyzhukJson.Options) + snapshot.LastSite + snapshot.LastAt;
        Assert.DoesNotContain(Secret, everything);
    }

    [Fact]
    public void GetStatus_ReportsNoSendFailures_ByDefault()
    {
        using var adapter = ThrowingAdapter();
        using var service = new PermissionSyncService(new AssistantEventBus(), adapter, Matrix, new AuditLedger(_paths), startLoops: false);

        var status = service.GetStatus();
        Assert.Equal(0, status.SendFailures);
        Assert.Null(status.LastSendError);
    }
}
