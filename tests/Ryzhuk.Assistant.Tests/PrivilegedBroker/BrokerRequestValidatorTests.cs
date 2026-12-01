using System.Text;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.PrivilegedBroker;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.PrivilegedBroker;

public sealed class BrokerRequestValidatorTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 29, 12, 0, 0, TimeSpan.Zero);
    private const string SecretValue = "arg-value-must-not-leak";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-brokerproto-" + Guid.NewGuid().ToString("N"));
    private readonly CapabilityEmergencyStop _stop = new();
    private readonly BrokerLeaseStore _leases;
    private readonly BrokerRequestSigner _signer = new(BrokerRequestSigner.GenerateKey());
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly BrokerRequestValidator _validator;

    public BrokerRequestValidatorTests()
    {
        _paths = new AssistantDataPaths(Path.Combine(_root, "data"), Path.Combine(_root, "missions"));
        _audit = new AuditLedger(_paths);
        _leases = new BrokerLeaseStore(_stop, new ManualClock(T0));
        _validator = new BrokerRequestValidator(_signer, _leases, _audit, Catalog);
    }

    // Test-only names: B1 ships no real operation, so production starts from an empty catalog.
    private static readonly string[] Catalog = ["service.stop", "winget.install", "shell.run"];

    public void Dispose()
    {
        _leases.Dispose();
        TestDirectories.DeleteRecursive(_root);
    }

    private BrokerRequest Signed(string operation = "service.stop", Dictionary<string, string>? args = null, string? leaseId = null,
        string? nonce = null, DateTimeOffset? issuedAt = null, string version = BrokerProtocol.Version)
    {
        args ??= DefaultArgs();
        leaseId ??= Lease(operation, args).Id;
        var unsigned = new BrokerRequest(version, operation, args, leaseId, nonce ?? Guid.NewGuid().ToString("N"), issuedAt ?? T0, "");
        return unsigned with { Signature = _signer.Sign(unsigned) };
    }

    private static Dictionary<string, string> DefaultArgs() => new() { ["name"] = SecretValue };

    private BrokerLease Lease(string operation = "service.stop", Dictionary<string, string>? args = null, double ttlSeconds = 300, int maxUses = 1) =>
        _leases.Issue(BrokerLeaseStore.ScopeFor(operation, args ?? DefaultArgs()), TimeSpan.FromSeconds(ttlSeconds), maxUses, "test");

    private void AssertRejected(BrokerRequest request, string reason, DateTimeOffset? now = null)
    {
        var result = _validator.Validate(request, now ?? T0);
        Assert.False(result.Ok);
        Assert.Equal(reason, result.Reason);
        var records = _audit.ReadAll().Where(r => r.Action.StartsWith("broker.reject.", StringComparison.Ordinal)).ToList();
        Assert.Contains(records, r => r.Action == "broker.reject." + reason);
        var log = TestDirectories.ReadSharedText(_paths.AuditLogPath);
        Assert.DoesNotContain(SecretValue, log, StringComparison.Ordinal);
        if (request.Signature.Length > 8)
            Assert.DoesNotContain(request.Signature, log, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidSignedRequest_WithValidLease_IsOk()
    {
        var result = _validator.Validate(Signed(), T0);
        Assert.True(result.Ok, result.Reason);
    }

    [Fact]
    public void Rejects_BadVersion() => AssertRejected(Signed(version: "rz.api.privileged_broker/2.0"), "bad_version");

    [Fact]
    public void Rejects_TamperedSignature()
    {
        var request = Signed();
        AssertRejected(request with { Args = new Dictionary<string, string> { ["name"] = SecretValue + "x" } }, "bad_signature");
    }

    [Fact]
    public void Rejects_Stale_BothDirections()
    {
        AssertRejected(Signed(issuedAt: T0.AddSeconds(-61)), "stale");
        AssertRejected(Signed(issuedAt: T0.AddSeconds(61)), "stale");
        Assert.True(_validator.Validate(Signed(issuedAt: T0.AddSeconds(-60)), T0).Ok);
    }

    [Fact]
    public void Rejects_ReplayedNonce()
    {
        var request = Signed(leaseId: Lease(maxUses: 5).Id);
        Assert.True(_validator.Validate(request, T0).Ok);
        AssertRejected(request, "replay");
    }

    [Fact]
    public void Rejects_LeaseStates()
    {
        AssertRejected(Signed(leaseId: "unknown-lease"), "lease_unknown");
        var expired = Signed(leaseId: Lease(ttlSeconds: 1).Id, issuedAt: T0.AddSeconds(2));
        AssertRejected(expired, "lease_expired", T0.AddSeconds(2));
        AssertRejected(Signed(leaseId: Lease("winget.install").Id), "lease_scope");
        var once = Lease();
        Assert.True(_validator.Validate(Signed(leaseId: once.Id), T0).Ok);
        AssertRejected(Signed(leaseId: once.Id), "lease_exhausted");
    }

    [Fact]
    public void LeaseScope_BindsArgumentValues_NotOnlyTheOperation()
    {
        var spooler = Lease(args: new() { ["name"] = "Spooler", ["mode"] = "x" }, maxUses: 3);
        AssertRejected(Signed(args: new() { ["name"] = "WinDefend", ["mode"] = "x" }, leaseId: spooler.Id), "lease_scope");
        Assert.True(_validator.Validate(Signed(args: new() { ["mode"] = "x", ["name"] = "Spooler" }, leaseId: spooler.Id), T0).Ok);
        var script = Lease("shell.run", new() { ["script"] = "Get-Service" });
        AssertRejected(Signed("shell.run", new() { ["script"] = "Get-Service; Remove-Item C:\\x" }, script.Id), "lease_scope");
    }

    [Fact]
    public void EmergencyStop_MakesEarlierLeasesRevoked()
    {
        var request = Signed();
        _stop.Engage();
        _stop.Reset();
        AssertRejected(request, "lease_revoked");
    }

    [Fact]
    public void Signature_IsUnambiguous_ForByteChangeAndKeyValueShift()
    {
        var request = Signed(args: new Dictionary<string, string> { ["a"] = "bc", ["z"] = "1" });
        var shifted = request with { Args = new Dictionary<string, string> { ["ab"] = "c", ["z"] = "1" } };
        AssertRejected(shifted, "bad_signature");
        var oneByte = request with { Args = new Dictionary<string, string> { ["a"] = "bd", ["z"] = "1" } };
        AssertRejected(oneByte, "bad_signature");
        var reordered = request with { Args = new Dictionary<string, string> { ["z"] = "1", ["a"] = "bc" } };
        Assert.True(_validator.Validate(reordered, T0).Ok);
    }

    [Fact]
    public void Hostile_TooManyArguments_IsMalformed()
    {
        var args = Enumerable.Range(0, 10_000).ToDictionary(i => "k" + i, _ => SecretValue);
        AssertRejected(Signed(args: args), "malformed");
    }

    [Fact]
    public void Hostile_OneMegabyteValue_IsMalformed() =>
        AssertRejected(Signed(args: new Dictionary<string, string> { ["script"] = SecretValue + new string('x', 1024 * 1024) }), "malformed");

    [Theory]
    [InlineData("service.stop\0")]
    [InlineData("service\u0001stop")]
    [InlineData("service.stop\n")]
    [InlineData("")]
    public void Hostile_ControlCharsInOperation_IsMalformed(string operation) =>
        AssertRejected(Signed(operation: operation), "malformed");

    [Theory]
    [InlineData(10)]
    [InlineData(-1)]
    public void Hostile_TruncatedOrNonBase64Signature_IsBadSignature(int keep)
    {
        var request = Signed();
        var signature = keep < 0 ? "!!not*base64!!" : request.Signature[..keep];
        AssertRejected(request with { Signature = signature }, "bad_signature");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Hostile_NulOrUnpairedSurrogateInValue_IsMalformed(int which)
    {
        // Built here, not in InlineData: attribute metadata cannot carry a lone surrogate.
        var value = which == 0 ? "a\0b" : "a" + (char)0xD800;
        var request = new BrokerRequest(BrokerProtocol.Version, "service.stop", new Dictionary<string, string> { ["name"] = value },
            Lease().Id, Guid.NewGuid().ToString("N"), T0, "");
        AssertRejected(request, "malformed");
    }

    [Fact]
    public void BadSignature_DoesNotBurnTheNonce()
    {
        var request = Signed();
        AssertRejected(request with { Signature = Signed().Signature }, "bad_signature");
        Assert.True(_validator.Validate(request, T0).Ok);
    }

    [Fact]
    public void ClockGoingBack_PastTheSkewWindow_IsStale()
    {
        Assert.True(_validator.Validate(Signed(issuedAt: T0.AddMinutes(2)), T0.AddMinutes(2)).Ok);
        AssertRejected(Signed(), "stale");
    }

    [Fact]
    public void AuditWriteFailure_StillRefusesTheRequest()
    {
        TestDirectories.ReplaceFileWithDirectory(_paths.AuditLogPath);
        Assert.ThrowsAny<Exception>(() => _validator.Validate(Signed(version: "bad"), T0));
    }

    [Fact]
    public void UnknownOperation_WithValidSignatureFreshnessAndLease_IsDenied_WithoutBurningNonceOrLease()
    {
        var lease = Lease("foo.bar");
        var request = Signed("foo.bar", leaseId: lease.Id);
        AssertRejected(request, "unknown_operation");
        Assert.True(_validator.Validate(Signed(nonce: request.Nonce), T0).Ok, "the nonce of a denied unknown operation must stay unused");
        Assert.True(_leases.TryConsume(lease.Id, lease.Scope, T0, out var reason), reason);
    }

    [Fact]
    public void UnknownOperation_WithBadSignature_IsBadSignature_SoTheCatalogIsNotProbedUnsigned()
    {
        var request = Signed("foo.bar");
        AssertRejected(request with { Signature = Signed("foo.bar").Signature }, "bad_signature");
    }

    [Fact]
    public void DefaultCatalog_IsEmpty_EveryOperationIsUnknown()
    {
        var production = new BrokerRequestValidator(_signer, _leases, _audit);
        Assert.Equal("unknown_operation", production.Validate(Signed(), T0).Reason);
    }

    [Fact]
    public void Catalog_IsCopiedAtConstruction()
    {
        var names = new List<string> { "service.stop" };
        var validator = new BrokerRequestValidator(_signer, _leases, _audit, names);
        names.Add("shell.run");
        Assert.Equal("unknown_operation", validator.Validate(Signed("shell.run", new() { ["script"] = "x" }), T0).Reason);
    }

    [Fact]
    public void NonceStoreAtCapacity_RefusesWhileFresh_EvictsAfterRetention()
    {
        var validator = new BrokerRequestValidator(_signer, _leases, _audit, Catalog, maxTrackedNonces: 2);
        var lease = Lease(maxUses: 10).Id;
        var first = Signed(leaseId: lease);
        Assert.True(validator.Validate(first, T0).Ok);
        Assert.True(validator.Validate(Signed(leaseId: lease), T0).Ok);
        Assert.Equal("replay", validator.Validate(Signed(leaseId: lease), T0.AddSeconds(60)).Reason);
        var later = T0.AddSeconds(121);
        Assert.True(validator.Validate(Signed(leaseId: lease, issuedAt: later), later).Ok, "nonces older than the retention must be evicted");
        Assert.Equal("stale", validator.Validate(first, later).Reason);
    }

    [Fact]
    public void Signer_RejectsWrongKeyLength() =>
        Assert.Throws<ArgumentException>(() => new BrokerRequestSigner(Encoding.UTF8.GetBytes("short")));
}
