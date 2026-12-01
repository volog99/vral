using System.Net;
using System.Text;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>QUALFIX1-S4 (audit T4/R3): triggers arriving while a sync is in flight are never lost; a faulting trigger does not end the consumer.</summary>
public sealed class PermissionSyncRaceTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-permsync-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly AssistantEventBus _bus = new();
    private readonly AuditLedger _ledger;
    private readonly ScriptedAdapter _http = new();
    private readonly RyzhukOsAdapterClient _adapter;
    private IReadOnlyDictionary<string, PermissionEntry> _matrix = Matrix(PermissionToggle.On);

    public PermissionSyncRaceTests()
    {
        Directory.CreateDirectory(_dataRoot);
        _paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        TestPeerToken.Write(Path.Combine(_dataRoot, "ryzhuk_os_peer.token"), "test-peer-token-permsync-race");
        _ledger = new AuditLedger(_paths);
        _adapter = new RyzhukOsAdapterClient(
            new RyzhukOsPeerTokenStore(_paths),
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

    private static Dictionary<string, PermissionEntry> Matrix(PermissionToggle state) =>
        new() { ["read_files"] = new PermissionEntry { State = state } };

    /// <summary>Records every PUT body; the first call can be held on an explicit gate and answered with a chosen status.</summary>
    private sealed class ScriptedAdapter : HttpMessageHandler
    {
        private readonly object _lock = new();
        private readonly List<string> _bodies = [];

        public TaskCompletionSource FirstEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource? FirstGate { get; set; }

        public HttpStatusCode FirstStatus { get; set; } = HttpStatusCode.OK;

        public IReadOnlyList<string> Bodies
        {
            get
            {
                lock (_lock)
                {
                    return _bodies.ToArray();
                }
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            int index;
            lock (_lock)
            {
                _bodies.Add(body);
                index = _bodies.Count;
            }

            var status = HttpStatusCode.OK;
            if (index == 1)
            {
                FirstEntered.TrySetResult();
                if (FirstGate is not null)
                {
                    await FirstGate.Task.WaitAsync(cancellationToken);
                }

                status = FirstStatus;
            }

            return new HttpResponseMessage(status) { Content = new StringContent("""{"applied":{},"diff":{},"blocked":[],"unmapped":[]}""", Encoding.UTF8, "application/json") };
        }
    }

    private PermissionSyncService Create(Func<IReadOnlyDictionary<string, PermissionEntry>>? source = null, bool startLoops = false) =>
        new(_bus, _adapter, source ?? (() => _matrix), _ledger, startLoops);

    private static bool IsOn(string body) => body.Contains("\"on\"", StringComparison.Ordinal) && !body.Contains("\"off\"", StringComparison.Ordinal);

    private static bool IsOff(string body) => body.Contains("\"off\"", StringComparison.Ordinal) && !body.Contains("\"on\"", StringComparison.Ordinal);

    [Fact]
    public async Task NotEnforced_marker_names_travel_off_even_with_state_on_and_the_others_are_unchanged()
    {
        _matrix = new Dictionary<string, PermissionEntry>
        {
            ["self_improve_experimental"] = new PermissionEntry { State = PermissionToggle.On, Scope = ["notes"] },
            ["governor_manage"] = new PermissionEntry { State = PermissionToggle.On, OwnerCommandOnly = true },
            ["read_files"] = new PermissionEntry { State = PermissionToggle.On, Scope = ["docs"] },
            ["write_files"] = new PermissionEntry { State = PermissionToggle.Off },
        };
        using var service = Create();

        await service.FlushIfDueAsync(CancellationToken.None);

        Assert.Single(_http.Bodies);
        var sent = System.Text.Json.JsonDocument.Parse(_http.Bodies[0]).RootElement.GetProperty("permissions");
        Assert.Equal("off", sent.GetProperty("self_improve_experimental").GetProperty("state").GetString());
        Assert.Equal("off", sent.GetProperty("governor_manage").GetProperty("state").GetString());
        Assert.Equal("on", sent.GetProperty("read_files").GetProperty("state").GetString());
        Assert.Equal("off", sent.GetProperty("write_files").GetProperty("state").GetString());
        Assert.Equal("docs", sent.GetProperty("read_files").GetProperty("scope")[0].GetString());
    }

    [Fact]
    public async Task TriggerDuringInFlightSync_IsNotLost_AndIsAppliedExactlyOnce()
    {
        using var service = Create();
        _http.FirstGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var firstFlush = service.FlushIfDueAsync(CancellationToken.None);
        await _http.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(15)); // the sync with the OLD matrix is now in flight

        _matrix = Matrix(PermissionToggle.Off);
        service.ApplyTrigger(); // e.g. rz.assistant.config_changed, arrives mid-flight
        _http.FirstGate.SetResult();
        await firstFlush;

        Assert.True(service.GetStatus().Pending, "the trigger that arrived mid-flight was wiped by the completion of the older sync");

        await service.FlushIfDueAsync(CancellationToken.None);
        Assert.Equal(2, _http.Bodies.Count);
        Assert.True(IsOn(_http.Bodies[0]));
        Assert.True(IsOff(_http.Bodies[1]), "the newer matrix must be the one applied after the in-flight sync");
        Assert.False(service.GetStatus().Pending);

        await service.FlushIfDueAsync(CancellationToken.None);
        await service.FlushIfDueAsync(CancellationToken.None);
        Assert.Equal(2, _http.Bodies.Count); // at most once per trigger generation
    }

    [Fact]
    public async Task ManyTriggersDuringOneSync_CollapseToOneFollowUpWithTheLatestMatrix()
    {
        using var service = Create();
        _http.FirstGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var firstFlush = service.FlushIfDueAsync(CancellationToken.None);
        await _http.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        _matrix = Matrix(PermissionToggle.Off);
        service.ApplyTrigger();
        service.ApplyTrigger();
        service.ApplyTrigger();
        _http.FirstGate.SetResult();
        await firstFlush;

        await service.FlushIfDueAsync(CancellationToken.None);
        await service.FlushIfDueAsync(CancellationToken.None);

        Assert.Equal(2, _http.Bodies.Count);
        Assert.True(IsOff(_http.Bodies[1]));
    }

    [Fact]
    public async Task FailedSyncWhileANewerTriggerArrived_RetriesTheNewerMatrixAtOnce_WithoutBackoff()
    {
        using var service = Create();
        _http.FirstGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _http.FirstStatus = HttpStatusCode.ServiceUnavailable;

        var firstFlush = service.FlushIfDueAsync(CancellationToken.None);
        await _http.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        _matrix = Matrix(PermissionToggle.Off);
        service.ApplyTrigger();
        _http.FirstGate.SetResult();
        await firstFlush;

        // The failed (older) attempt must not push the fresh trigger behind a 2 s backoff.
        await service.FlushIfDueAsync(CancellationToken.None);

        Assert.Equal(2, _http.Bodies.Count);
        Assert.True(IsOff(_http.Bodies[1]));
        Assert.False(service.GetStatus().Pending);
        Assert.Equal(1, AuditAssert.CountByAction(_ledger.ReadAll(), "permission_sync"));
    }

    [Fact]
    public async Task FailedSyncWithoutNewerTrigger_BacksOff_AndStaysPending()
    {
        using var service = Create();
        _http.FirstStatus = HttpStatusCode.ServiceUnavailable;

        await service.FlushIfDueAsync(CancellationToken.None);
        await service.FlushIfDueAsync(CancellationToken.None); // within the backoff window: no second call

        Assert.Single(_http.Bodies);
        Assert.True(service.GetStatus().Pending);
        Assert.False(string.IsNullOrEmpty(service.GetStatus().LastError));
    }

    [Fact]
    public async Task ReaderFault_AFailingTriggerDoesNotEndTheConsumer_TheNextTriggerIsProcessed()
    {
        var calls = 0;
        var thirdCall = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = Create(
            () =>
            {
                var n = Interlocked.Increment(ref calls);
                if (n == 2)
                {
                    throw new InvalidOperationException("config unreadable");
                }

                if (n >= 3)
                {
                    thirdCall.TrySetResult();
                }

                return _matrix;
            },
            startLoops: true);

        _bus.Publish(_bus.BuildEnvelope("rz.assistant.config_changed", "s", new { }, ActorType.System, "ryzhuk-assistant", EventVisibility.Owner, EventRisk.Low, "c1"));
        _bus.Publish(_bus.BuildEnvelope("rz.assistant.config_changed", "s", new { }, ActorType.System, "ryzhuk-assistant", EventVisibility.Owner, EventRisk.Low, "c2"));

        await thirdCall.Task.WaitAsync(TimeSpan.FromSeconds(15)); // the second trigger was read after the first one threw
    }

    [Fact]
    public void UnrelatedEvents_DoNotTriggerASync()
    {
        var calls = 0;
        using var service = Create(() => { calls++; return _matrix; });
        calls = 0;

        service.OnEnvelope(_bus.BuildEnvelope("rz.assistant.other", "s", new { }, ActorType.System, "x", EventVisibility.Owner, EventRisk.Low, "c"));

        Assert.Equal(0, calls);
    }
}
