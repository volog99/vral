using System.Globalization;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace Ryzhuk.PrivilegedBroker;

/// <summary>ACL of the Broker pipe: the one owner user and LocalSystem, nobody else (plan 2026-10-27 Task B2).</summary>
public static partial class PipeAcl
{
    public const string LocalSystemSid = "S-1-5-18";

    /// <summary>
    /// The SIDs allowed on the pipe, in order owner then SYSTEM. The owner must look like one local or domain user account:
    /// <c>S-1-5-21-a-b-c-RID</c> with RID 500 (built-in Administrator) or 1000 and above. Well-known groups (Everyone,
    /// Authenticated Users, Users, Administrators, None/Domain Users and the other RIDs below 1000), SYSTEM and Entra ID
    /// SIDs (users and groups share the <c>S-1-12-1</c> form) are refused with <see cref="ArgumentException"/>. A custom
    /// group created with RID 1000+ has the same form: confirming the SID type on Windows comes with the real inspector.
    /// </summary>
    public static IReadOnlyList<string> AllowedSids(string ownerSid)
    {
        ArgumentNullException.ThrowIfNull(ownerSid);
        var match = UserSid().Match(ownerSid);
        if (!match.Success || !uint.TryParse(match.Groups["rid"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var rid)
            || rid is not (500 or >= 1000))
        {
            throw new ArgumentException("The pipe owner must be a single user SID.", nameof(ownerSid));
        }

        return [ownerSid, LocalSystemSid];
    }

    /// <summary>The NETWORK logon SID: present in the token of every client that reaches the pipe through the SMB redirector.</summary>
    public const string NetworkSid = "S-1-5-2";

    /// <summary>
    /// The access rules of the pipe, portable so they can be checked anywhere: first a Deny of everything to
    /// <see cref="NetworkSid"/> (a remote logon of the owner's own account is refused too), then the owner may read and
    /// write but not create a further server instance or change the ACL, and SYSTEM has full control.
    /// </summary>
    public static IReadOnlyList<PipeAclRule> Rules(IReadOnlyList<string> allowedSids)
    {
        ArgumentNullException.ThrowIfNull(allowedSids);
        var rules = new List<PipeAclRule> { new(NetworkSid, PipeAccessRights.FullControl, IsDeny: true) };
        foreach (var sid in allowedSids)
        {
            var rights = sid == LocalSystemSid ? PipeAccessRights.FullControl : PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize;
            rules.Add(new PipeAclRule(sid, rights, IsDeny: false));
        }

        return rules;
    }

    /// <summary>Builds the pipe security from <see cref="Rules"/> with inheritance removed.</summary>
    [SupportedOSPlatform("windows")]
    public static PipeSecurity Build(IReadOnlyList<string> allowedSids)
    {
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var rule in Rules(allowedSids))
        {
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(rule.Sid), rule.Rights, rule.IsDeny ? AccessControlType.Deny : AccessControlType.Allow));
        }

        return security;
    }

    [GeneratedRegex(@"^S-1-5-21(-[0-9]{1,10}){3}-(?<rid>[0-9]{1,10})\z", RegexOptions.CultureInvariant)]
    private static partial Regex UserSid();
}

/// <summary>One access rule of the Broker pipe, as a SID string.</summary>
public sealed record PipeAclRule(string Sid, PipeAccessRights Rights, bool IsDeny);

/// <summary>
/// Creates the listening pipe as the first instance of its name. Throws (Windows: <see cref="UnauthorizedAccessException"/>
/// or <see cref="IOException"/>) when another server already created that name.
/// </summary>
public interface IPipeListenerFactory
{
    IDisposable CreateFirstInstance(string pipeName, IReadOnlyList<string> allowedSids);
}

/// <summary>Windows listener: <see cref="PipeOptions.FirstPipeInstance"/> (<c>FILE_FLAG_FIRST_PIPE_INSTANCE</c>) with the <see cref="PipeAcl"/> security.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPipeListenerFactory : IPipeListenerFactory
{
    public IDisposable CreateFirstInstance(string pipeName, IReadOnlyList<string> allowedSids) =>
        NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance,
            inBufferSize: 0,
            outBufferSize: 0,
            PipeAcl.Build(allowedSids));
}

public enum PipeServerState
{
    NotStarted,
    Listening,
    Faulted,
}

/// <summary>The pipe server could not start; <see cref="Code"/> is the audited reason.</summary>
public sealed class PipeServerStartException(string code, Exception? inner = null)
    : Exception("Broker pipe server did not start: " + code, inner)
{
    public string Code { get; } = code;
}

/// <summary>
/// The Broker pipe endpoint. <see cref="Start"/> creates the first instance of the name with the owner + SYSTEM ACL; if
/// the name is already taken (a squatter created it first) or the owner is not one user, the server audits
/// <c>broker.pipe.&lt;code&gt;</c>, turns <see cref="PipeServerState.Faulted"/> and throws, so the service cannot start silently.
/// Connection handling and dispatch arrive with the request validator (B1) in a later slice.
/// </summary>
public sealed class PipeServer : IDisposable
{
    public const string NameTaken = "name_taken";
    public const string BadOwner = "bad_owner";
    public const string ListenerFailed = "listener_failed";

    private const string AuditPrefix = "broker.pipe.";

    private readonly string _pipeName;
    private readonly string _ownerSid;
    private readonly IPipeListenerFactory _factory;
    private readonly IAuditSink _audit;
    private IDisposable? _listener;

    public PipeServer(string pipeName, string ownerSid, IPipeListenerFactory factory, IAuditSink audit)
    {
        ArgumentException.ThrowIfNullOrEmpty(pipeName);
        ArgumentNullException.ThrowIfNull(ownerSid);
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(audit);
        _pipeName = pipeName;
        _ownerSid = ownerSid;
        _factory = factory;
        _audit = audit;
    }

    public PipeServerState State { get; private set; } = PipeServerState.NotStarted;

    public void Start()
    {
        if (State != PipeServerState.NotStarted)
        {
            throw new InvalidOperationException("The Broker pipe server starts once.");
        }

        IReadOnlyList<string> sids;
        try
        {
            sids = PipeAcl.AllowedSids(_ownerSid);
        }
        catch (ArgumentException ex)
        {
            throw Fault(BadOwner, ex);
        }

        IDisposable listener;
        try
        {
            listener = _factory.CreateFirstInstance(_pipeName, sids);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            throw Fault(NameTaken, ex);
        }
#pragma warning disable CA1031 // any other creation failure is audited too: the service never starts silently.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            throw Fault(ListenerFailed, ex);
        }

        try
        {
            _audit.Write(AuditPrefix + "listening", "allowed", "");
        }
        catch
        {
            // No audit, no endpoint.
            State = PipeServerState.Faulted;
            listener.Dispose();
            throw;
        }

        _listener = listener;
        State = PipeServerState.Listening;
    }

    public void Dispose()
    {
        _listener?.Dispose();
        _listener = null;
    }

    private PipeServerStartException Fault(string code, Exception inner)
    {
        State = PipeServerState.Faulted;
        // Code only: never the owner SID or the exception text.
        _audit.Write(AuditPrefix + code, "denied", "");
        return new PipeServerStartException(code, inner);
    }
}
