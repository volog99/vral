using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Ryzhuk.PrivilegedBroker;

namespace Ryzhuk.Assistant.Tests.PrivilegedBroker;

/// <summary>
/// BROKERSVC1B: the Broker pipe ACL (owner + SYSTEM only) and the refusal to start when the pipe name is already taken
/// (<c>FirstPipeInstance</c>). Portable: the listener factory is a fake; the real Windows pipe is in <see cref="PipeServerWindowsTests"/>.
/// </summary>
public sealed class PipeServerTests
{
    private const string Owner = "S-1-5-21-1004336348-1177238915-682003330-1001";

    [Fact]
    public void AllowedSids_AreExactlyTheOwnerAndLocalSystem()
    {
        Assert.Equal([Owner, "S-1-5-18"], PipeAcl.AllowedSids(Owner));
    }

    [Fact]
    public void Rules_DenyNetworkLogons_FirstAndAllowOnlyTheOwnerAndSystem()
    {
        var rules = PipeAcl.Rules(PipeAcl.AllowedSids(Owner));

        var deny = Assert.Single(rules, r => r.IsDeny);
        Assert.Equal("S-1-5-2", deny.Sid);
        Assert.Equal(PipeAccessRights.FullControl, deny.Rights);
        Assert.Same(deny, rules[0]);
        Assert.Equal([Owner, "S-1-5-18"], rules.Where(r => !r.IsDeny).Select(r => r.Sid));
    }

    [Fact]
    public void AllowedSids_AcceptsTheBuiltInAdministratorAccount()
    {
        const string admin = "S-1-5-21-1004336348-1177238915-682003330-500";

        Assert.Equal([admin, "S-1-5-18"], PipeAcl.AllowedSids(admin));
    }

    [Theory]
    [InlineData("S-1-1-0")] // Everyone
    [InlineData("S-1-5-11")] // Authenticated Users
    [InlineData("S-1-5-32-545")] // Users
    [InlineData("S-1-5-32-544")] // Administrators
    [InlineData("S-1-5-4")] // Interactive
    [InlineData("S-1-5-7")] // Anonymous
    [InlineData("S-1-5-18")] // SYSTEM is not an owner
    [InlineData("S-1-5-21-1-2-3")] // a domain, not a user
    [InlineData("S-1-5-21-1004336348-1177238915-682003330-513")] // None / Domain Users: every user is a member
    [InlineData("S-1-5-21-1004336348-1177238915-682003330-512")] // Domain Admins
    [InlineData("S-1-5-21-1004336348-1177238915-682003330-501")] // Guest
    [InlineData("S-1-5-21-1004336348-1177238915-682003330-999")]
    [InlineData("S-1-12-1-1234567890-1234567890-1234567890-1234567890")] // Entra ID: user and group share the form
    [InlineData("S-1-5-21-1004336348-1177238915-682003330-1001-5")]
    [InlineData(" S-1-5-21-1004336348-1177238915-682003330-1001")]
    [InlineData("S-1-5-21-1004336348-1177238915-682003330-1001\n")]
    [InlineData("")]
    public void AllowedSids_RefusesAnOwnerThatIsNotOneUser(string owner)
    {
        Assert.Throws<ArgumentException>(() => PipeAcl.AllowedSids(owner));
    }

    [Fact]
    public void Start_CreatesTheFirstInstanceWithTheExpectedSids_AndListens()
    {
        var factory = new FakeFactory();
        var audit = new FakeAudit();
        using var server = new PipeServer("ryzhuk-broker-test", Owner, factory, audit);

        server.Start();

        Assert.Equal(PipeServerState.Listening, server.State);
        Assert.Equal("ryzhuk-broker-test", factory.LastName);
        Assert.Equal([Owner, "S-1-5-18"], factory.LastSids);
        Assert.Contains(audit.Records, r => r.Action == "broker.pipe.listening");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Start_WhenTheNameIsAlreadyTaken_FaultsLoudly_WithAudit_AndNoListener(bool accessDenied)
    {
        var factory = new FakeFactory { Failure = accessDenied ? new UnauthorizedAccessException("first instance") : new IOException("pipe busy") };
        var audit = new FakeAudit();
        using var server = new PipeServer("ryzhuk-broker-test", Owner, factory, audit);

        var error = Assert.Throws<PipeServerStartException>(server.Start);

        Assert.Equal("name_taken", error.Code);
        Assert.Equal(PipeServerState.Faulted, server.State);
        Assert.Contains(audit.Records, r => r.Action == "broker.pipe.name_taken" && r.Outcome == "denied");
        Assert.DoesNotContain(audit.Records, r => r.Action == "broker.pipe.listening");
        Assert.Null(factory.Created);
    }

    [Fact]
    public void Start_WhenCreationFailsForAnotherReason_FaultsWithAudit()
    {
        var factory = new FakeFactory { Failure = new PlatformNotSupportedException("no pipes here") };
        var audit = new FakeAudit();
        using var server = new PipeServer("ryzhuk-broker-test", Owner, factory, audit);

        var error = Assert.Throws<PipeServerStartException>(server.Start);

        Assert.Equal("listener_failed", error.Code);
        Assert.Equal(PipeServerState.Faulted, server.State);
        Assert.Contains(audit.Records, r => r.Action == "broker.pipe.listener_failed" && r.Outcome == "denied");
        Assert.DoesNotContain(audit.Records, r => r.Action == "broker.pipe.listening");
    }

    [Fact]
    public void Start_WithAnInvalidOwner_FaultsBeforeCreatingThePipe()
    {
        var factory = new FakeFactory();
        var audit = new FakeAudit();
        using var server = new PipeServer("ryzhuk-broker-test", "S-1-1-0", factory, audit);

        var error = Assert.Throws<PipeServerStartException>(server.Start);

        Assert.Equal("bad_owner", error.Code);
        Assert.Equal(PipeServerState.Faulted, server.State);
        Assert.Equal(0, factory.Calls);
        Assert.Contains(audit.Records, r => r.Action == "broker.pipe.bad_owner");
    }

    [Fact]
    public void Start_WhenTheListeningAuditFails_DisposesTheListener_AndFaults()
    {
        var factory = new FakeFactory();
        var audit = new FakeAudit { ThrowOn = "broker.pipe.listening" };
        using var server = new PipeServer("ryzhuk-broker-test", Owner, factory, audit);

        Assert.ThrowsAny<IOException>(server.Start);

        Assert.Equal(PipeServerState.Faulted, server.State);
        Assert.True(factory.Created!.Disposed);
    }

    [Fact]
    public void Start_Twice_IsRefused_AndDisposeReleasesTheListener()
    {
        var factory = new FakeFactory();
        var server = new PipeServer("ryzhuk-broker-test", Owner, factory, new FakeAudit());
        server.Start();

        Assert.Throws<InvalidOperationException>(server.Start);
        Assert.Equal(1, factory.Calls);

        server.Dispose();
        Assert.True(factory.Created!.Disposed);
    }

    [Fact]
    public async Task Worker_WhenTheFirstInstanceFails_FaultsWithAudit_AndStopsTheHost()
    {
        var factory = new FakeFactory { Failure = new IOException("All pipe instances are busy.") };
        var audit = new FakeAudit();
        var lifetime = new FakeLifetime();
        using var server = new PipeServer("ryzhuk-broker-test", Owner, factory, audit);
        using var worker = new BrokerWorker(server, audit, lifetime);

        await worker.StartAsync(CancellationToken.None);
        var error = await Assert.ThrowsAsync<PipeServerStartException>(() => worker.ExecuteTask!);

        Assert.Equal("name_taken", error.Code);
        Assert.Equal(PipeServerState.Faulted, server.State);
        Assert.True(worker.Faulted);
        Assert.Equal(1, lifetime.StopCalls);
        Assert.Contains(audit.Records, r => r.Action == "broker.pipe.name_taken");
        Assert.Contains(audit.Records, r => r.Action == "broker.service.faulted" && r.Outcome == "failed");
        Assert.DoesNotContain(audit.Records, r => r.Action == "broker.pipe.listening");
    }

    [Fact]
    public async Task Worker_WhenThePipeStarts_KeepsListening_UntilStopped()
    {
        var factory = new FakeFactory();
        var audit = new FakeAudit();
        var lifetime = new FakeLifetime();
        using var server = new PipeServer("ryzhuk-broker-test", Owner, factory, audit);
        using var worker = new BrokerWorker(server, audit, lifetime);

        await worker.StartAsync(CancellationToken.None);
        // .NET 10 runs ExecuteAsync in the background: wait for the state, bounded.
        Assert.True(SpinWait.SpinUntil(() => server.State != PipeServerState.NotStarted, WorkerStartTimeoutMs), "state " + server.State);
        Assert.Equal(PipeServerState.Listening, server.State);
        Assert.False(worker.ExecuteTask!.IsCompleted);

        await worker.StopAsync(CancellationToken.None);

        Assert.False(worker.Faulted);
        Assert.Equal(0, lifetime.StopCalls);
        Assert.True(factory.Created!.Disposed);
    }

    private const int WorkerStartTimeoutMs = 10_000;

    private sealed class FakeLifetime :Microsoft.Extensions.Hosting.IHostApplicationLifetime
    {
        public int StopCalls { get; private set; }

        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => StopCalls++;
    }

    private sealed class FakeListener : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeFactory : IPipeListenerFactory
    {
        public Exception? Failure { get; init; }

        public int Calls { get; private set; }

        public string? LastName { get; private set; }

        public IReadOnlyList<string>? LastSids { get; private set; }

        public FakeListener? Created { get; private set; }

        public IDisposable CreateFirstInstance(string pipeName, IReadOnlyList<string> allowedSids)
        {
            Calls++;
            LastName = pipeName;
            LastSids = allowedSids;
            if (Failure is not null)
            {
                throw Failure;
            }

            Created = new FakeListener();
            return Created;
        }
    }

    private sealed record AuditEntry(string Action, string Outcome);

    private sealed class FakeAudit : IAuditSink
    {
        public List<AuditEntry> Records { get; } = [];

        public string? ThrowOn { get; init; }

        public void Write(string action, string outcome, string detail)
        {
            if (action == ThrowOn)
            {
                throw new IOException("audit disk full");
            }

            Records.Add(new AuditEntry(action, outcome));
        }
    }
}

/// <summary>Real named pipe on Windows (UNVERIFIED unless a local Windows run showed it green; on other OSes it returns early).</summary>
[Trait("Category", "Slow")]
public sealed class PipeServerWindowsTests
{
    private static readonly string[] Broad = ["S-1-1-0", "S-1-5-11", "S-1-5-32-545", "S-1-5-4", "S-1-5-7"];

    [Fact]
    public void BuiltPipeSecurity_ContainsOnlyTheOwnerAndSystem_WithInheritanceProtected()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // Windows ACL types: nothing to read elsewhere.
        }

        var owner = WindowsIdentity.GetCurrent().User!.Value;
        var security = PipeAcl.Build(PipeAcl.AllowedSids(owner));

        AssertOnlyExpectedSids(security, owner);
        Assert.True(security.AreAccessRulesProtected);
    }

    [Fact]
    public void RealPipe_ReadBackAcl_ContainsOnlyTheOwnerAndSystem()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // named pipe ACLs exist only on Windows.
        }

        var owner = WindowsIdentity.GetCurrent().User!.Value;
        var name = "ryzhuk-broker-test-" + Guid.NewGuid().ToString("N");
        using var listener = (NamedPipeServerStream)new WindowsPipeListenerFactory().CreateFirstInstance(name, PipeAcl.AllowedSids(owner));

        AssertOnlyExpectedSids(listener.GetAccessControl(), owner);
    }

    [Fact]
    public void RealPipe_NameAlreadyCreatedByAnotherServer_DoesNotStartSilently()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // FILE_FLAG_FIRST_PIPE_INSTANCE is a Windows flag.
        }

        var owner = WindowsIdentity.GetCurrent().User!.Value;
        var name = "ryzhuk-broker-test-" + Guid.NewGuid().ToString("N");
        using var squatter = new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances);
        var audit = new RecordingAudit();
        using var server = new PipeServer(name, owner, new WindowsPipeListenerFactory(), audit);

        var error = Assert.Throws<PipeServerStartException>(server.Start);

        Assert.Equal("name_taken", error.Code);
        Assert.Equal(PipeServerState.Faulted, server.State);
        Assert.Contains("broker.pipe.name_taken", audit.Actions);
    }

    [Fact]
    public void RealPipe_ReadBackAcl_DeniesNetworkLogonBeforeAnyAllow()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // the NETWORK logon SID and pipe ACLs exist only on Windows.
        }

        // Not a connect through \\127.0.0.1\pipe: loopback arrives with the owner's LOCAL token (no S-1-5-2), so it cannot exercise the Deny.
        var owner = WindowsIdentity.GetCurrent().User!.Value;
        var name = "ryzhuk-broker-test-" + Guid.NewGuid().ToString("N");
        using var listener = (NamedPipeServerStream)new WindowsPipeListenerFactory().CreateFirstInstance(name, PipeAcl.AllowedSids(owner));

        AssertNetworkDenyPrecedesEveryAllow(listener.GetAccessControl());
    }

    [Fact]
    public async Task RealPipe_LocalClient_IsLocal()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // GetNamedPipeClientComputerName is a Windows API.
        }

        var owner = WindowsIdentity.GetCurrent().User!.Value;
        var name = "ryzhuk-broker-test-" + Guid.NewGuid().ToString("N");
        using var listener = (NamedPipeServerStream)new WindowsPipeListenerFactory().CreateFirstInstance(name, PipeAcl.AllowedSids(owner));
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut);
        var accepted = listener.WaitForConnectionAsync();
        client.Connect(ConnectTimeoutMs);
        await accepted.WaitAsync(TimeSpan.FromMilliseconds(ConnectTimeoutMs));

        // A local client must count as local, or the real inspector would refuse the legitimate Core as remote_client.
        Assert.True(PipeClientLocality.IsLocal(listener.SafePipeHandle));
    }

    private const int ConnectTimeoutMs = 10_000;

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void AssertNetworkDenyPrecedesEveryAllow(PipeSecurity security)
    {
        var rules = security
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<PipeAccessRule>()
            .ToArray();

        var denyIndex = Array.FindIndex(rules, r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Value == PipeAcl.NetworkSid);
        Assert.True(denyIndex >= 0, "no Deny rule for NETWORK (S-1-5-2) on the real pipe");
        Assert.Equal(PipeAccessRights.FullControl, rules[denyIndex].PipeAccessRights & PipeAccessRights.FullControl);
        var firstAllowIndex = Array.FindIndex(rules, r => r.AccessControlType == AccessControlType.Allow);
        Assert.True(firstAllowIndex > denyIndex, $"an Allow rule (index {firstAllowIndex}) precedes the NETWORK Deny (index {denyIndex})");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void AssertOnlyExpectedSids(PipeSecurity security, string owner)
    {
        var rules = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<PipeAccessRule>()
            .ToArray();

        // The owner may connect but never add a server instance (that would let it answer the Core) nor change the ACL.
        const PipeAccessRights ownerForbidden = PipeAccessRights.CreateNewInstance | PipeAccessRights.ChangePermissions | PipeAccessRights.TakeOwnership;
        Assert.All(rules.Where(r => r.IdentityReference.Value == owner), r => Assert.Equal((PipeAccessRights)0, r.PipeAccessRights & ownerForbidden));

        // A remote logon carries NETWORK (S-1-5-2) in its token: denied outright, even for the owner's own account.
        var deny = Assert.Single(rules, r => r.AccessControlType == AccessControlType.Deny);
        Assert.Equal("S-1-5-2", deny.IdentityReference.Value);
        Assert.Equal(PipeAccessRights.FullControl, deny.PipeAccessRights & PipeAccessRights.FullControl);

        var sids = rules
            .Where(rule => rule.AccessControlType == AccessControlType.Allow)
            .Select(rule => rule.IdentityReference.Value)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(new[] { owner, "S-1-5-18" }.Order(StringComparer.Ordinal), sids);
        Assert.DoesNotContain(sids, Broad.Contains);
    }

    private sealed class RecordingAudit : IAuditSink
    {
        public List<string> Actions { get; } = [];

        public void Write(string action, string outcome, string detail) => Actions.Add(action);
    }
}
