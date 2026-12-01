using System.Globalization;
using System.IO.Pipes;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Ryzhuk.PrivilegedBroker;

/// <summary>Outcome of one handover attempt: the key on success, a refusal code (and never a key) otherwise.</summary>
public sealed class KeyHandoverResult
{
    private KeyHandoverResult(byte[]? key, string? refusalCode)
    {
        Key = key;
        RefusalCode = refusalCode;
    }

    public bool Succeeded => Key is not null;

    /// <summary>A copy of the HMAC key, only on success.</summary>
    public byte[]? Key { get; }

    /// <summary>One of the <see cref="KeyHandover"/> refusal codes; null on success.</summary>
    public string? RefusalCode { get; }

    internal static KeyHandoverResult Success(byte[] key) => new(key, null);

    internal static KeyHandoverResult Refused(string code) => new(null, code);
}

/// <summary>
/// Custody and one-time handover of the Broker HMAC key (spec 2026-10-27 §4, "Custodia della chiave HMAC" and
/// "Vincolo all'istanza"). The key is generated in memory at construction and handed over at most once, only to the
/// pinned Core instance: image inside the install folder, expected Authenticode signer, the pinned data root and port,
/// and no runtime injection variables. Checks run in a fixed order, the first failure refuses (fail closed) with an
/// audit record <c>broker.key.&lt;code&gt;</c>; a refusal does not consume the handover.
/// </summary>
public sealed class KeyHandover
{
    public const string ConfigMissing = "config_missing";
    public const string RemoteClient = "remote_client";
    public const string ClientGone = "client_gone";
    public const string WrongImagePath = "wrong_image_path";
    public const string BadSignature = "bad_signature";
    public const string WrongSigner = "wrong_signer";
    public const string DataRootMismatch = "data_root_mismatch";
    public const string PortMismatch = "port_mismatch";
    public const string StartupHooksSet = "startup_hooks_set";
    public const string AlreadyHandedOver = "already_handed_over";

    /// <summary>The client is not the live Core this Broker run started (<see cref="ProcessSpawner"/>).</summary>
    public const string NotSpawnedChild = "not_spawned_child";

    private const string AuditPrefix = "broker.key.";
    private const int KeyLength = 32;

    /// <summary>The key left the Broker's checks but writing it to the pipe failed; the handover stays consumed.</summary>
    public const string DeliveryFailed = "delivery_failed";

    /// <summary>
    /// Prefixes of the host and runtime knobs (startup hooks, extra deps, alternate runtime root or shared store, CLR and
    /// notification profilers, standalone GC, diagnostic ports, and their COMPlus_ aliases). A client with any such variable
    /// set and not empty, outside <see cref="AllowedRuntimeVariables"/>, is refused with <see cref="StartupHooksSet"/>.
    /// A deny-list of single names would miss the next knob; names match without case.
    /// </summary>
    private static readonly string[] RuntimeVariablePrefixes = ["DOTNET_", "COMPlus_", "CORECLR_", "COREHOST_"];

    /// <summary>SDK/CLI switches that the runtime host does not read (set by the owner's tooling, harmless to the Core).</summary>
    private static readonly string[] AllowedRuntimeVariables = ["DOTNET_NOLOGO", "DOTNET_CLI_TELEMETRY_OPTOUT", "DOTNET_CLI_UI_LANGUAGE"];

    private readonly IClientProcessInspector _inspector;
    private readonly IPinnedConfigStore _configStore;
    private readonly IAuditSink _audit;
    private readonly int _defaultPort;
    private readonly ISpawnedChildRegistry _spawnedChildren;
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(KeyLength);
    private int _handedOver;

    /// <summary>
    /// There is no default data root: the Broker runs as LocalSystem, whose profile is not the client's, so a client
    /// without <c>RYZHUK_ASSISTANT_DATA</c> is refused with <see cref="DataRootMismatch"/>. The port default is a constant.
    /// </summary>
    public KeyHandover(IClientProcessInspector inspector, IPinnedConfigStore configStore, IAuditSink audit, int defaultPort, ISpawnedChildRegistry spawnedChildren)
    {
        ArgumentNullException.ThrowIfNull(inspector);
        ArgumentNullException.ThrowIfNull(configStore);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(spawnedChildren);
        _spawnedChildren = spawnedChildren;
        _inspector = inspector;
        _configStore = configStore;
        _audit = audit;
        _defaultPort = defaultPort;
    }

    /// <summary>
    /// <see cref="TryHandOver"/> on the handle of <paramref name="pipe"/> and, on success, writes the key to that same pipe:
    /// the connection whose client was checked is the one that receives the key. A failed write is audited as
    /// <c>broker.key.delivery_failed</c> and returns no key; the handover stays consumed (fail closed: part of the key may
    /// have left the Broker, so it is never handed out twice in one run).
    /// </summary>
    public KeyHandoverResult HandOverTo(NamedPipeServerStream pipe) => HandOverTo((PipeStream)pipe);

    /// <summary>Test seam: any pipe stream (anonymous pipes in portable tests); the handle and the write target are one object.</summary>
    internal KeyHandoverResult HandOverTo(PipeStream pipe)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        var result = TryHandOver(pipe.SafePipeHandle);
        if (!result.Succeeded)
        {
            return result;
        }

        try
        {
            pipe.Write(result.Key!);
            pipe.Flush();
        }
#pragma warning disable CA1031 // any write failure is the same outcome: audited, no key returned.
        catch (Exception)
#pragma warning restore CA1031
        {
            CryptographicOperations.ZeroMemory(result.Key!);
            _audit.Write(AuditPrefix + DeliveryFailed, "failed", "");
            return KeyHandoverResult.Refused(DeliveryFailed);
        }

        return result;
    }

    /// <summary>
    /// Verifies the client at the other end of <paramref name="pipe"/> and, if every check passes and no handover happened
    /// yet in this Broker run, returns a copy of the key. The client process stays open until the end of the call.
    /// An audit write that fails propagates and leaves the handover unconsumed.
    /// </summary>
    internal KeyHandoverResult TryHandOver(SafePipeHandle pipe)
    {
        ArgumentNullException.ThrowIfNull(pipe);

        PinnedClientConfig? config;
        try
        {
            config = _configStore.Read();
        }
#pragma warning disable CA1031 // fail closed: an unreadable pinned config means no handover.
        catch (Exception)
#pragma warning restore CA1031
        {
            config = null;
        }

        if (config is null)
        {
            return Refuse(ConfigMissing);
        }

        bool local;
        try
        {
            local = _inspector.IsLocalClient(pipe);
        }
#pragma warning disable CA1031 // fail closed: a client whose locality cannot be read is treated as remote.
        catch (Exception)
#pragma warning restore CA1031
        {
            local = false;
        }

        if (!local)
        {
            return Refuse(RemoteClient);
        }

        ClientProcess? client;
        try
        {
            client = _inspector.OpenFromPipe(pipe);
        }
#pragma warning disable CA1031 // fail closed: a client that cannot be opened is treated as gone.
        catch (Exception)
#pragma warning restore CA1031
        {
            client = null;
        }

        if (client is null)
        {
            return Refuse(ClientGone);
        }

        using (client)
        {
            string? failure;
            try
            {
                failure = Check(client, config);
            }
#pragma warning disable CA1031 // fail closed: a read that fails on the open handle means the client went away mid-check.
            catch (Exception)
#pragma warning restore CA1031
            {
                failure = ClientGone;
            }

            if (failure is not null)
            {
                return Refuse(failure);
            }

            if (Interlocked.CompareExchange(ref _handedOver, 1, 0) != 0)
            {
                return Refuse(AlreadyHandedOver);
            }

            try
            {
                _audit.Write(AuditPrefix + "handover", "allowed", "");
            }
            catch
            {
                // No audit, no key: release the claim so the legitimate Core can retry.
                Volatile.Write(ref _handedOver, 0);
                throw;
            }

            return KeyHandoverResult.Success((byte[])_key.Clone());
        }
    }

    private string? Check(ClientProcess client, PinnedClientConfig config)
    {
        if (client.HasExited)
        {
            return ClientGone;
        }

        if (!IsSpawnedChild(client.ProcessId))
        {
            return NotSpawnedChild;
        }

        if (!IsInsideFolder(client.ImagePath, config.InstallDir))
        {
            return WrongImagePath;
        }

        if (!client.IsSigned)
        {
            return BadSignature;
        }

        if (!string.Equals(client.SignerThumbprint, config.SignerThumbprint, StringComparison.OrdinalIgnoreCase))
        {
            return WrongSigner;
        }

        // Defence in depth: the Broker now creates the Core itself with a closed environment (ProcessSpawner,
        // BROKERSPAWN1) and only its live child passes NotSpawnedChild above. The environment block (PEB) is the
        // client's own mutable memory, so this re-check detects a mismatch but guarantees nothing on its own.
        var environment = client.ReadEnvironmentBlock();
        if (!TryLookup(environment, "RYZHUK_ASSISTANT_DATA", out var dataRoot) || dataRoot is null || !SamePath(dataRoot, config.DataRoot))
        {
            return DataRootMismatch;
        }

        if (!TryLookup(environment, "RYZHUK_ASSISTANT_PORT", out var rawPort) || ParsePort(rawPort) != config.Port)
        {
            return PortMismatch;
        }

        if (HasRuntimeInjection(environment))
        {
            return StartupHooksSet;
        }

        // The process may have died during the checks: its PID could now name another process.
        return client.HasExited ? ClientGone : null;
    }

    /// <summary>Unknown PID or an unreadable registry is not the child (fail closed).</summary>
    private bool IsSpawnedChild(int? processId)
    {
        try
        {
            return processId is { } pid && _spawnedChildren.IsLiveSpawnedChild(pid);
        }
#pragma warning disable CA1031 // fail closed, see the summary.
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }

    private KeyHandoverResult Refuse(string code)
    {
        // Code only: never the key, the client environment or its paths.
        _audit.Write(AuditPrefix + code, "denied", "");
        return KeyHandoverResult.Refused(code);
    }

    /// <summary>Default port when absent; NumberStyles.None refuses a sign, spaces and an empty value (-1 never matches).</summary>
    private int ParsePort(string? raw) =>
        raw is null ? _defaultPort
        : int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ? port : -1;

    /// <summary>True when a runtime knob is set (see <see cref="RuntimeVariablePrefixes"/>) or any such name is repeated.</summary>
    private static bool HasRuntimeInjection(IReadOnlyList<KeyValuePair<string, string>> environment)
    {
        var runtime = environment
            .Where(entry => RuntimeVariablePrefixes.Any(prefix => entry.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (runtime.GroupBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
        {
            return true;
        }

        return runtime.Any(entry => !string.IsNullOrEmpty(entry.Value)
            && !AllowedRuntimeVariables.Contains(entry.Key, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Windows environment names are case-insensitive. False when the name appears more than once in the block (which
    /// entry the runtime would honour is not something to guess); otherwise true with the value, or null when absent.
    /// </summary>
    private static bool TryLookup(IReadOnlyList<KeyValuePair<string, string>> environment, string name, out string? value)
    {
        value = null;
        var found = false;
        foreach (var entry in environment)
        {
            if (!string.Equals(entry.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (found)
            {
                value = null;
                return false;
            }

            found = true;
            value = entry.Value;
        }

        return true;
    }

    internal static bool IsInsideFolder(string path, string folder)
    {
        if (!TryNormalize(path, out var fullPath) || !TryNormalize(folder, out var fullFolder))
        {
            return false;
        }

        var prefix = fullFolder + Path.DirectorySeparatorChar;
        return fullPath.Length > prefix.Length && fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static bool SamePath(string left, string right) =>
        TryNormalize(left, out var a) && TryNormalize(right, out var b) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Absolute paths only (a relative one would depend on the client's working folder), resolved and without a trailing separator.</summary>
    private static bool TryNormalize(string path, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrEmpty(path) || path.Any(char.IsControl) || !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return true;
    }
}
