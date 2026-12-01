using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.PrivilegedBroker;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.PrivilegedBroker;

namespace Ryzhuk.Assistant.Tests.PrivilegedBroker;

/// <summary>BROKERSVC1C: one framed request read from the connection, gated by the validator, run only from the registry. Portable: in-memory streams.</summary>
public sealed class BrokerDispatcherTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 29, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-brokerdispatch-" + Guid.NewGuid().ToString("N"));
    private readonly BrokerLeaseStore _leases;
    private readonly BrokerRequestSigner _signer = new(BrokerRequestSigner.GenerateKey());
    private readonly AuditLedger _ledger;
    private readonly SpyRegistry _registry = new();
    private readonly RecordingSink _audit = new();
    private readonly BrokerDispatcher _dispatcher;

    public BrokerDispatcherTests()
    {
        var clock = new ManualClock(T0);
        _ledger = new AuditLedger(new AssistantDataPaths(Path.Combine(_root, "data"), Path.Combine(_root, "missions")));
        _leases = new BrokerLeaseStore(new CapabilityEmergencyStop(), clock);
        var validator = new BrokerRequestValidator(_signer, _leases, _ledger, _registry.Names);
        _dispatcher = new BrokerDispatcher(validator, _registry, _audit, clock);
    }

    public void Dispose()
    {
        _leases.Dispose();
        TestDirectories.DeleteRecursive(_root);
    }

    [Fact]
    public async Task ValidRequest_ForAnOperationNotInTheEmptyRegistry_IsUnknownOperation_Audited_AndNotRun()
    {
        var reply = await DispatchAsync(Frame(Json(Signed())));

        Assert.False(reply.Ok);
        Assert.Equal("unknown_operation", reply.Code);
        Assert.Contains(_ledger.ReadAll(), r => r.Action == "broker.reject.unknown_operation");
        Assert.Equal(0, _registry.Runs);
    }

    [Fact]
    public void ProductionRegistry_IsEmpty()
    {
        Assert.Empty(BrokerOperationRegistry.Empty.Names);
    }

    [Fact]
    public async Task OversizeBody_IsRefusedFromTheHeader_BeforeTheBodyIsReadOrAllocated()
    {
        var claimed = BrokerDispatcher.MaxBodyBytes + 1;
        using var input = new CountingStream(Frame(new byte[claimed]));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var reply = await _dispatcher.DispatchAsync(input, new MemoryStream(), CancellationToken.None);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        AssertFramingRefused(reply, "oversize");
        Assert.Equal(4, input.BytesRead);
        Assert.True(allocated < BrokerDispatcher.MaxBodyBytes, "allocated " + allocated);
    }

    [Fact]
    public async Task ZeroLengthBody_IsMalformed()
    {
        AssertFramingRefused(await DispatchAsync(Frame([])), "malformed");
    }

    [Fact]
    public async Task BodyWithNul_IsMalformed()
    {
        var body = Json(Signed());
        body[body.Length / 2] = 0;

        AssertFramingRefused(await DispatchAsync(Frame(body)), "malformed");
    }

    [Fact]
    public async Task TruncatedJson_IsMalformed()
    {
        var body = Json(Signed());

        AssertFramingRefused(await DispatchAsync(Frame(body[..(body.Length - 7)])), "malformed");
    }

    [Fact]
    public async Task InvalidUtf8_IsMalformed()
    {
        AssertFramingRefused(await DispatchAsync(Frame([0x7B, 0xC3, 0x28, 0x7D])), "malformed");
    }

    [Fact]
    public async Task FrameShorterThanItsHeader_IsTruncated()
    {
        var frame = Frame(Json(Signed()));

        AssertFramingRefused(await DispatchAsync(frame[..(frame.Length - 10)]), "truncated");
        AssertFramingRefused(await DispatchAsync(frame[..2]), "truncated");
    }

    [Fact]
    public async Task TruncatedSignature_IsRefusedByTheValidator_AndNotRun()
    {
        var request = Signed();
        request = request with { Signature = request.Signature[..10] };

        var reply = await DispatchAsync(Frame(Json(request)));

        Assert.False(reply.Ok);
        Assert.Equal("bad_signature", reply.Code);
        Assert.Contains(_ledger.ReadAll(), r => r.Action == "broker.reject.bad_signature");
        Assert.Equal(0, _registry.Runs);
    }

    [Fact]
    public async Task FramingRefusal_WhoseAuditWriteFails_Throws_RunsNothing_AndWritesNoReply()
    {
        _audit.ThrowOn = "broker.request.malformed";
        using var output = new MemoryStream();

        await Assert.ThrowsAsync<IOException>(() => _dispatcher.DispatchAsync(new MemoryStream(Frame([])), output, CancellationToken.None));

        Assert.Equal(0, output.Length);
        Assert.Equal(0, _registry.Runs);
    }

    [Fact]
    public async Task Reply_IsWrittenAsOneFrame()
    {
        using var output = new MemoryStream();

        await _dispatcher.DispatchAsync(new MemoryStream(Frame([])), output, CancellationToken.None);

        var bytes = output.ToArray();
        Assert.Equal(bytes.Length - 4, BinaryPrimitives.ReadInt32LittleEndian(bytes));
        Assert.Contains("\"malformed\"", Encoding.UTF8.GetString(bytes, 4, bytes.Length - 4), StringComparison.Ordinal);
    }

    private void AssertFramingRefused(BrokerReply reply, string code)
    {
        Assert.False(reply.Ok);
        Assert.Equal(code, reply.Code);
        Assert.Contains(_audit.Actions, a => a == "broker.request." + code);
        // The protected steps did not run: the validator never saw it (no lease or nonce touched) and nothing executed.
        Assert.DoesNotContain(_ledger.ReadAll(), r => r.Action.StartsWith("broker.reject.", StringComparison.Ordinal));
        Assert.Equal(0, _registry.Runs);
    }

    private Task<BrokerReply> DispatchAsync(byte[] input) =>
        _dispatcher.DispatchAsync(new MemoryStream(input), new MemoryStream(), CancellationToken.None);

    private BrokerRequest Signed()
    {
        var args = new Dictionary<string, string> { ["name"] = "Spooler" };
        var lease = _leases.Issue(BrokerLeaseStore.ScopeFor("service.stop", args), TimeSpan.FromMinutes(5), 1, "test");
        var unsigned = new BrokerRequest(BrokerProtocol.Version, "service.stop", args, lease.Id, Guid.NewGuid().ToString("N"), T0, "");
        return unsigned with { Signature = _signer.Sign(unsigned) };
    }

    private static byte[] Json(BrokerRequest request) => JsonSerializer.SerializeToUtf8Bytes(request, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static byte[] Frame(byte[] body)
    {
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        return frame;
    }

    private sealed class SpyRegistry : IBrokerOperationRegistry
    {
        private int _runs;

        public int Runs => Volatile.Read(ref _runs);

        public IReadOnlyCollection<string> Names { get; } = [];

        public Task<BrokerReply> RunAsync(BrokerRequest request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _runs);
            return Task.FromResult(new BrokerReply(true, "done"));
        }
    }

    private sealed class RecordingSink : IAuditSink
    {
        public List<string> Actions { get; } = [];

        public string? ThrowOn { get; set; }

        public void Write(string action, string outcome, string detail)
        {
            if (action == ThrowOn)
            {
                throw new IOException("audit disk full");
            }

            Actions.Add(action);
        }
    }

    private sealed class CountingStream(byte[] data) : MemoryStream(data)
    {
        public long BytesRead { get; private set; }

        // The span overload of a derived MemoryStream forwards here, so every read is counted exactly once.
        public override int Read(byte[] buffer, int offset, int count) => Count(base.Read(buffer, offset, count));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromResult(Read(buffer, offset, count));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Read(buffer.Span));

        private int Count(int read)
        {
            BytesRead += read;
            return read;
        }
    }
}
