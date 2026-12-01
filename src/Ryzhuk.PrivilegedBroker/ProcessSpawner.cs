using System.Runtime.InteropServices;

namespace Ryzhuk.PrivilegedBroker;

/// <summary>Authenticode state of an image file on disk.</summary>
public sealed record ImageSignature(bool IsSigned, string? SignerThumbprint);

/// <summary>Checks the image file before it is started (Windows implementation with the client inspector, B2b).</summary>
public interface IImageVerifier
{
    ImageSignature Verify(string imagePath);
}

/// <summary>A primary token of an interactive user and the SID it was issued for; disposing closes the token.</summary>
public sealed class OwnerToken(SafeHandle token, string userSid) : IDisposable
{
    public SafeHandle Token { get; } = token;

    public string UserSid { get; } = userSid;

    public void Dispose() => Token.Dispose();
}

/// <summary>The token of the active session of <c>ownerSid</c> (Windows: WTS session + <c>WTSQueryUserToken</c>, B2b); null when there is none.</summary>
public interface IOwnerTokenSource
{
    OwnerToken? TryGetActiveSessionToken(string ownerSid);
}

/// <summary>Everything <c>CreateProcessAsUser</c> receives; built by the Broker, never by the caller.</summary>
public sealed record ProcessCreateRequest(
    SafeHandle Token,
    string ImagePath,
    string CommandLine,
    string EnvironmentBlock,
    string WorkingDirectory,
    bool InheritHandles,
    uint CreationFlags,
    bool HideWindow);

/// <summary>Result of a native create: the child's PID and its process and thread handles (owned by the receiver).</summary>
public sealed record CreatedProcess(int ProcessId, SafeHandle Process, SafeHandle Thread);

/// <summary>Creates the process (Windows: <see cref="WindowsProcessCreator"/>); a native failure throws.</summary>
public interface IProcessCreator
{
    CreatedProcess Create(ProcessCreateRequest request);

    bool HasExited(SafeHandle process);
}

/// <summary>The one Core process the Broker started in this run, as seen by <see cref="KeyHandover"/>.</summary>
public interface ISpawnedChildRegistry
{
    /// <summary>True only for the PID of the child this Broker run created, while that child is alive.</summary>
    bool IsLiveSpawnedChild(int processId);
}

/// <summary>Outcome of a start: the child's PID on success, a refusal code (and no process) otherwise.</summary>
public sealed record SpawnResult(int? ProcessId, string? RefusalCode)
{
    public bool Succeeded => ProcessId is not null;
}

/// <summary>
/// Starts the pinned Core as the owner with <c>CreateProcessAsUser</c> and an environment it builds itself (DEC-036), so
/// neither image nor environment comes from a client that started itself. Checks run before any token or process is
/// touched; the first failure refuses (fail closed) with audit <c>broker.spawn.&lt;code&gt;</c>. The child's process
/// handle stays open while it is the registered child: its PID cannot be reused while the Broker holds it.
/// </summary>
public sealed class ProcessSpawner : ISpawnedChildRegistry, IDisposable
{
    public const string ConfigMissing = "config_missing";
    public const string ChildRunning = "child_running";
    public const string WrongImagePath = "wrong_image_path";
    public const string BadSignature = "bad_signature";
    public const string WrongSigner = "wrong_signer";
    public const string BadEnvironment = "bad_environment";
    public const string NoOwnerSession = "no_owner_session";
    public const string CreateFailed = "create_failed";

    public const uint CreateUnicodeEnvironment = 0x00000400;
    public const uint CreateNoWindow = 0x08000000;

    private const string AuditPrefix = "broker.spawn.";
    private const string LocalSystemSid = "S-1-5-18";

    private readonly IPinnedConfigStore _configStore;
    private readonly IImageVerifier _verifier;
    private readonly IOwnerTokenSource _tokens;
    private readonly IProcessCreator _creator;
    private readonly IAuditSink _audit;
    private readonly string _ownerSid;
    private readonly IReadOnlyList<KeyValuePair<string, string>> _brokerEnvironment;
    private readonly Lock _gate = new();
    private CreatedProcess? _child;

    public ProcessSpawner(
        IPinnedConfigStore configStore,
        IImageVerifier verifier,
        IOwnerTokenSource tokens,
        IProcessCreator creator,
        IAuditSink audit,
        string ownerSid,
        IEnumerable<KeyValuePair<string, string>> brokerEnvironment)
    {
        ArgumentNullException.ThrowIfNull(configStore);
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(creator);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(brokerEnvironment);
        _configStore = configStore;
        _verifier = verifier;
        _tokens = tokens;
        _creator = creator;
        _audit = audit;
        _ownerSid = ownerSid ?? "";
        _brokerEnvironment = brokerEnvironment.ToList();
    }

    /// <summary>
    /// Starts <paramref name="imagePath"/> when it lies in the pinned install folder with the pinned signer and no child of
    /// this run is alive. An audit write that fails propagates before any process exists.
    /// </summary>
    public SpawnResult Spawn(string imagePath)
    {
        lock (_gate)
        {
            PinnedClientConfig? config;
            try
            {
                config = _configStore.Read();
            }
#pragma warning disable CA1031 // fail closed: an unreadable pinned config means no start.
            catch (Exception)
#pragma warning restore CA1031
            {
                config = null;
            }

            if (config is null)
            {
                return Refuse(ConfigMissing);
            }

            if (_child is not null)
            {
                if (!SafeHasExited(_child.Process))
                {
                    return Refuse(ChildRunning);
                }

                _child.Process.Dispose();
                _child = null;
            }

            var failure = CheckImage(imagePath, config);
            if (failure is not null)
            {
                return Refuse(failure);
            }

            var environment = EnvironmentBlock.Build(config, _brokerEnvironment);
            if (environment is null)
            {
                return Refuse(BadEnvironment);
            }

            using var token = TryGetOwnerToken();
            if (token is null)
            {
                return Refuse(NoOwnerSession);
            }

            _audit.Write(AuditPrefix + "start", "allowed", "");
            var request = new ProcessCreateRequest(
                token.Token,
                imagePath,
                "\"" + imagePath + "\"",
                EnvironmentBlock.ToNative(environment),
                config.InstallDir,
                InheritHandles: false,
                CreateUnicodeEnvironment | CreateNoWindow,
                HideWindow: true);
            CreatedProcess created;
            try
            {
                created = _creator.Create(request);
            }
#pragma warning disable CA1031 // a Win32 or any other create failure is the same outcome: audited refusal, no process.
            catch (Exception)
#pragma warning restore CA1031
            {
                return Refuse(CreateFailed);
            }

            created.Thread.Dispose();
            _child = created;
            return new SpawnResult(created.ProcessId, null);
        }
    }

    public bool IsLiveSpawnedChild(int processId)
    {
        lock (_gate)
        {
            if (_child is null || _child.ProcessId != processId)
            {
                return false;
            }

            try
            {
                return !_creator.HasExited(_child.Process);
            }
#pragma warning disable CA1031 // fail closed: a child whose state cannot be read is not handed the key.
            catch (Exception)
#pragma warning restore CA1031
            {
                return false;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _child?.Process.Dispose();
            _child = null;
        }
    }

    private string? CheckImage(string imagePath, PinnedClientConfig config)
    {
        if (!KeyHandover.IsInsideFolder(imagePath, config.InstallDir))
        {
            return WrongImagePath;
        }

        ImageSignature signature;
        try
        {
            signature = _verifier.Verify(imagePath);
        }
#pragma warning disable CA1031 // fail closed: an image that cannot be verified is not signed.
        catch (Exception)
#pragma warning restore CA1031
        {
            return BadSignature;
        }

        if (!signature.IsSigned)
        {
            return BadSignature;
        }

        return string.Equals(signature.SignerThumbprint, config.SignerThumbprint, StringComparison.OrdinalIgnoreCase) ? null : WrongSigner;
    }

    /// <summary>The owner's token, never SYSTEM's: null when the SID is missing or LocalSystem or the token names another user.</summary>
    private OwnerToken? TryGetOwnerToken()
    {
        if (_ownerSid.Length == 0 || string.Equals(_ownerSid, LocalSystemSid, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        OwnerToken? token;
        try
        {
            token = _tokens.TryGetActiveSessionToken(_ownerSid);
        }
#pragma warning disable CA1031 // fail closed: no token means no start.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }

        if (token is not null && !string.Equals(token.UserSid, _ownerSid, StringComparison.OrdinalIgnoreCase))
        {
            token.Dispose();
            return null;
        }

        return token;
    }

    /// <summary>A child whose state cannot be read counts as alive: it is never replaced blindly.</summary>
    private bool SafeHasExited(SafeHandle process)
    {
        try
        {
            return _creator.HasExited(process);
        }
#pragma warning disable CA1031 // fail closed, see the summary.
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }

    private SpawnResult Refuse(string code)
    {
        _audit.Write(AuditPrefix + code, "denied", "");
        return new SpawnResult(null, code);
    }
}
