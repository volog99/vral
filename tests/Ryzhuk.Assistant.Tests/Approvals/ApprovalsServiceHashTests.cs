using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Approvals;

/// <summary>
/// SECFIX1 slice 4 (SEC-AUDIT-1016 F6): on the non-strict path with a hash provider bound, the server's fresh hash is ALWAYS
/// compared with the stored one; a client-supplied <c>current_hash</c> is only an additional check (never the sole decider).
/// </summary>
public sealed class ApprovalsServiceHashTests : IDisposable
{
    private const string Type = "legacyhash";
    private const string ActionKind = "hash_action";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-approvals-hash-" + Guid.NewGuid().ToString("n"));
    private readonly ApprovalStore _store;
    private readonly ApprovalsService _service;
    private int _handlerCalls;

    public ApprovalsServiceHashTests()
    {
        var paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        _store = new ApprovalStore(paths);
        _service = new ApprovalsService(_store, new AuditLedger(paths), new AssistantEventBus());
        _service.RegisterHandler(ActionKind, (_, _) =>
        {
            Interlocked.Increment(ref _handlerCalls);
            return Task.FromResult<object?>("ran");
        });
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }

    private ApprovalItemDto Enqueue(string type, string storedHash) =>
        _service.Enqueue(ApprovalKind.Approval, $"{type}:t1", storedHash, "test", "reason", ActionKind, "{}", snapshotRequired: false);

    [Fact]
    public async Task EchoedStaleHashIsRefused()
    {
        var fresh = "H0";
        _service.RegisterHashProvider(Type, _ => fresh);
        var item = Enqueue(Type, "H0");
        fresh = "H1"; // the resource changed after the request

        var result = await _service.ApproveAsync(item.Id, "H0", null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Equal(0, _handlerCalls);
        Assert.Equal(ApprovalState.Pending, _store.Get(item.Id)!.State);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("H0")]
    public async Task FreshHashMatchApproves(string? clientHash)
    {
        _service.RegisterHashProvider(Type, _ => "H0");
        var item = Enqueue(Type, "H0");

        var result = await _service.ApproveAsync(item.Id, clientHash, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
        Assert.Equal(1, _handlerCalls);
    }

    [Fact]
    public async Task ClientHashMismatchRefused()
    {
        _service.RegisterHashProvider(Type, _ => "H0");
        var item = Enqueue(Type, "H0");

        var result = await _service.ApproveAsync(item.Id, "other", null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Equal(0, _handlerCalls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("H0")]
    public async Task ProviderNullRefused(string? clientHash)
    {
        _service.RegisterHashProvider(Type, _ => null);
        var item = Enqueue(Type, "H0");

        var result = await _service.ApproveAsync(item.Id, clientHash, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Equal(0, _handlerCalls);
        Assert.Equal(ApprovalState.Pending, _store.Get(item.Id)!.State);
    }

    [Fact]
    public async Task NoProviderBound_ClientHashDecides()
    {
        var matching = Enqueue("unbound", "H0");
        var matched = await _service.ApproveAsync(matching.Id, "H0", null, CancellationToken.None);
        var withoutHash = await _service.ApproveAsync(Enqueue("unbound", "H0").Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, matched.Outcome);
        Assert.Equal(ApprovalActionOutcome.HashMismatch, withoutHash.Outcome);
    }
}
