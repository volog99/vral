using System.Buffers.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using NSec.Cryptography;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Fabric;

/// <summary>The public half of the peer identity (<c>ryzhuk.peer.identity</c> 1.0): safe to show and to send to other peers.</summary>
/// <param name="PublicKey">Raw 32-byte Ed25519 public key, base64url without padding.</param>
/// <param name="KeyFingerprint"><c>sha256:</c> + lowercase hex SHA-256 of the raw public key.</param>
/// <param name="CreatedAt">UTC time the key pair was generated.</param>
public sealed record PeerPublicIdentity(string PublicKey, string KeyFingerprint, DateTimeOffset CreatedAt);

/// <summary>
/// The identity file is unreadable, corrupt, undecryptable or inconsistent, or it could not be created. Fail closed:
/// the message is fixed and carries no path, key material or inner exception text. The store never regenerates an existing identity.
/// </summary>
public sealed class PeerIdentityUnavailableException : Exception
{
    public const string Code = "peer_identity_unavailable";

    public PeerIdentityUnavailableException()
        : base(Code)
    {
    }
}

/// <summary>
/// Ed25519 identity of this assistant as a Fabric peer (TASK-019a, RFC-022). The key pair is generated once and persisted in
/// <c>peer_identity.json</c>: the public key in clear, the 32-byte private seed only as <see cref="LocalSecretBox"/> output
/// (DPAPI CurrentUser on Windows). The private key never leaves this class: callers get <see cref="Sign"/> and the public part.
/// An existing file that cannot be fully validated makes the identity unavailable instead of being replaced, because a new key
/// would silently change who this peer is. Rotation and revocation are out of scope.
/// </summary>
public sealed class PeerIdentityStore : IDisposable
{
    private const string SchemaVersion = "1.0";
    private const string KeyType = "ed25519";
    private const string FingerprintPrefix = "sha256:";
    private const int SeedLength = 32;
    private const int PublicKeyLength = 32;

    // Lazy and replaceable: the native libsodium is loaded on first use, so a load failure surfaces as "unavailable" (or as a
    // false Verify), never as a type-initializer crash of this class. The factory is the test seam for that mapping.
    private static readonly Lazy<SignatureAlgorithm> DefaultAlgorithm = new(() => SignatureAlgorithm.Ed25519, LazyThreadSafetyMode.ExecutionAndPublication);

    // Transient sharing-violation retry: 6 attempts, 25/50/75/100/125 ms between them (375 ms total).
    private const int ReadMaxAttempts = 6;
    private const int ReadBackoffStepMs = 25;
    private const int MaxFileBytes = 64 * 1024; // the real file is ~300 bytes

    private readonly string _path;
    private readonly Action<TimeSpan> _readDelay;
    private readonly TimeProvider _time;
    private readonly Func<SignatureAlgorithm> _algorithmFactory;
    private readonly Lock _lock = new();
    private Key? _key;
    private PeerPublicIdentity? _identity;
    private SignatureAlgorithm? _algorithm;

    private SignatureAlgorithm Algorithm => _algorithm!;

    public PeerIdentityStore(AssistantDataPaths paths, TimeProvider? timeProvider = null)
        : this(paths, timeProvider, algorithmFactory: null)
    {
    }

    internal PeerIdentityStore(AssistantDataPaths paths, TimeProvider? timeProvider, Func<SignatureAlgorithm>? algorithmFactory, Action<TimeSpan>? readDelay = null)
    {
        _readDelay = readDelay ?? Thread.Sleep;
        _path = paths.PeerIdentityPath;
        _time = timeProvider ?? TimeProvider.System;
        _algorithmFactory = algorithmFactory ?? (() => DefaultAlgorithm.Value);
    }

    /// <summary>The public identity, generating the key pair on first use. Throws <see cref="PeerIdentityUnavailableException"/> (fail closed).</summary>
    public PeerPublicIdentity GetPublicIdentity()
    {
        lock (_lock)
        {
            EnsureLoaded();
            return _identity!;
        }
    }

    /// <summary>Signs <paramref name="data"/> with the private key (Ed25519, 64-byte signature). Throws <see cref="PeerIdentityUnavailableException"/> (fail closed).</summary>
    public byte[] Sign(ReadOnlySpan<byte> data)
    {
        lock (_lock)
        {
            EnsureLoaded();
            try
            {
                return Algorithm.Sign(_key!, data);
            }
            catch (Exception ex) when (IsNativeFailure(ex))
            {
                throw new PeerIdentityUnavailableException();
            }
        }
    }

    /// <summary>True only when <paramref name="signature"/> is a valid Ed25519 signature of <paramref name="data"/> by <paramref name="publicKey"/>. Never throws on malformed input.</summary>
    public static bool Verify(ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        try
        {
            var algorithm = DefaultAlgorithm.Value;
            if (publicKey.Length != PublicKeyLength || signature.Length != algorithm.SignatureSize)
            {
                return false;
            }

            return PublicKey.TryImport(algorithm, publicKey, KeyBlobFormat.RawPublicKey, out var key)
                && algorithm.Verify(key!, data, signature);
        }
        catch (Exception ex) when (IsNativeFailure(ex))
        {
            return false;
        }
    }

    /// <summary><c>sha256:</c> + lowercase hex SHA-256 of the raw 32-byte public key.</summary>
    public static string ComputeFingerprint(ReadOnlySpan<byte> publicKey)
        => FingerprintPrefix + Convert.ToHexStringLower(SHA256.HashData(publicKey));

    /// <summary>The native crypto library could not be loaded or initialised (libsodium missing, wrong architecture, init failure).</summary>
    private static bool IsNativeFailure(Exception ex)
        => ex is DllNotFoundException or TypeInitializationException or BadImageFormatException or EntryPointNotFoundException
            or InvalidOperationException or CryptographicException;

    public void Dispose()
    {
        lock (_lock)
        {
            _key?.Dispose();
            _key = null;
            _identity = null;
        }
    }

    private void EnsureLoaded()
    {
        if (_key is not null)
        {
            return;
        }

        try
        {
            _algorithm ??= _algorithmFactory();
        }
        catch (Exception ex) when (IsNativeFailure(ex))
        {
            throw new PeerIdentityUnavailableException();
        }

        RemoveStaleTemporaries();
        var (key, identity) = File.Exists(_path) ? ReadExisting() : CreateOrAdopt();
        _key = key;
        _identity = identity;
    }

    /// <summary>
    /// Deletes leftovers of a crashed creator: exactly <c>peer_identity.json.&lt;32 hex&gt;.tmp</c> files in the identity directory, older than
    /// <see cref="StaleTemporaryAge"/> (a younger one may belong to a creator running right now). Reparse points/symlinks are skipped; best effort.
    /// </summary>
    private void RemoveStaleTemporaries()
    {
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return;
            }

            var prefix = Path.GetFileName(_path) + ".";
            foreach (var candidate in Directory.EnumerateFiles(directory, prefix + "*.tmp"))
            {
                var name = Path.GetFileName(candidate);
                var middle = name[prefix.Length..^".tmp".Length];
                if (middle.Length != 32 || !middle.All(char.IsAsciiHexDigitLower))
                {
                    continue;
                }

                var info = new FileInfo(candidate);
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.LinkTarget is not null
                    || _time.GetUtcNow() - info.LastWriteTimeUtc < StaleTemporaryAge)
                {
                    continue;
                }

                File.Delete(candidate);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: a stale temporary never blocks the identity.
        }
    }

    private static readonly TimeSpan StaleTemporaryAge = TimeSpan.FromMinutes(1);

    private (Key Key, PeerPublicIdentity Identity) CreateOrAdopt()
    {
        var seed = RandomNumberGenerator.GetBytes(SeedLength);
        string? temporary = null;
        Key? key = null;
        try
        {
            key = Key.Import(Algorithm, seed, KeyBlobFormat.RawPrivateKey);
            var publicKey = key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
            var createdAt = new DateTimeOffset(_time.GetUtcNow().UtcDateTime);
            var protectedSeed = LocalSecretBox.Protect(seed);

            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            temporary = _path + "." + Guid.NewGuid().ToString("n") + ".tmp";
            // Unix: created 0600 from the first instant (no window at the umask mode); Windows keeps the default ACL + RestrictToOwner.
            var createOptions = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
            };
            if (!OperatingSystem.IsWindows())
            {
                createOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using (var stream = new FileStream(temporary, createOptions))
            {
                LocalSecretBox.RestrictToOwner(temporary);
                using var writer = new Utf8JsonWriter(stream);
                writer.WriteStartObject();
                writer.WriteString("schema_version", SchemaVersion);
                writer.WriteString("key_type", KeyType);
                writer.WriteString("public_key", Base64Url.EncodeToString(publicKey));
                writer.WriteString("private_key_protected", Convert.ToBase64String(protectedSeed));
                writer.WriteString("created_at", createdAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
                writer.WriteEndObject();
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            try
            {
                // No overwrite: a concurrent creator (another process) that got there first wins and its identity is adopted.
                // The temporary stays registered for the finally block: after a hard-link publish it is still present (File.Delete of an already moved file is a no-op).
                PublishWithoutOverwrite(temporary, _path);
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && File.Exists(_path))
            {
                key.Dispose();
                key = null;
                return ReadExisting();
            }

            var identity = new PeerPublicIdentity(Base64Url.EncodeToString(publicKey), ComputeFingerprint(publicKey), createdAt);
            var created = (key, identity);
            key = null;
            return created;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException or NotSupportedException || IsNativeFailure(ex))
        {
            throw new PeerIdentityUnavailableException();
        }
        finally
        {
            key?.Dispose();
            CryptographicOperations.ZeroMemory(seed);
            if (temporary is not null)
            {
                DeleteTemporary(temporary);
            }
        }
    }

    /// <summary>
    /// Atomically publishes <paramref name="source"/> as <paramref name="destination"/> and throws <see cref="IOException"/> when the destination already exists.
    /// .NET on Unix implements <c>File.Move(overwrite: false)</c> as a non-atomic exists-check followed by rename, so concurrent creators can all win and each
    /// keep a different identity; <c>link(2)</c> fails atomically with EEXIST instead. Windows <c>MoveFileEx</c> without replace is already atomic.
    /// </summary>
    private static void PublishWithoutOverwrite(string source, string destination)
    {
        if (OperatingSystem.IsWindows())
        {
            File.Move(source, destination, overwrite: false);
            return;
        }

        if (HardLink(source, destination) == 0)
        {
            // Published: drop the temporary name at once so no second path to the private key lingers (best effort; the caller's finally retries).
            try
            {
                File.Delete(source);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            return;
        }

        if (Marshal.GetLastPInvokeError() == ErrnoExists)
        {
            throw new IOException("peer identity already exists");
        }

        // Filesystem without hard links: the runtime fallback is the best available.
        File.Move(source, destination, overwrite: false);
    }

    private const int ErrnoExists = 17; // EEXIST (Linux and macOS)

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int HardLink([MarshalAs(UnmanagedType.LPUTF8Str)] string existingPath, [MarshalAs(UnmanagedType.LPUTF8Str)] string newPath);

    /// <summary>
    /// Removes the losing creator's temporary file. A scanner or indexer may hold the fresh file for a moment (sharing violation): a few short
    /// retries keep a second <c>peer_identity*</c> file from lingering. Best effort: it never throws and never touches <c>peer_identity.json</c>.
    /// </summary>
    private void DeleteTemporary(string temporary)
    {
        for (var attempt = 1; attempt <= ReadMaxAttempts; attempt++)
        {
            try
            {
                File.Delete(temporary);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == ReadMaxAttempts)
                {
                    return;
                }

                _readDelay(TimeSpan.FromMilliseconds(ReadBackoffStepMs * attempt));
            }
        }
    }

    /// <summary>
    /// Reads the identity file, retrying only transient Windows sharing/lock violations (a concurrent creator or a scanner briefly
    /// holding the freshly moved file). Any other failure propagates immediately and is mapped to "unavailable" by the caller.
    /// FileShare.Read | Delete: this reader never blocks another process from renaming or deleting the file.
    /// </summary>
    private byte[] ReadFileBytes()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (stream.Length is <= 0 or > MaxFileBytes)
                {
                    throw new PeerIdentityUnavailableException(); // a planted huge/empty file is never allocated or parsed
                }

                var buffer = new byte[stream.Length];
                stream.ReadExactly(buffer);
                return buffer;
            }
            catch (IOException ex) when (attempt < ReadMaxAttempts && IsTransientSharingViolation(ex))
            {
                _readDelay(TimeSpan.FromMilliseconds(ReadBackoffStepMs * attempt));
            }
        }
    }

    private static bool IsTransientSharingViolation(IOException ex)
        => (ex.HResult & 0xFFFF) is 32 or 33; // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION

    private (Key Key, PeerPublicIdentity Identity) ReadExisting()
    {
        byte[]? seed = null;
        Key? key = null;
        try
        {
            using var document = JsonDocument.Parse(ReadFileBytes());
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || root.GetProperty("schema_version").GetString() != SchemaVersion
                || root.GetProperty("key_type").GetString() != KeyType)
            {
                throw new PeerIdentityUnavailableException();
            }

            var storedPublic = Base64Url.DecodeFromChars(root.GetProperty("public_key").GetString()!);
            var createdAt = DateTimeOffset.Parse(
                root.GetProperty("created_at").GetString()!,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
            seed = LocalSecretBox.Unprotect(Convert.FromBase64String(root.GetProperty("private_key_protected").GetString()!));
            if (seed.Length != SeedLength || storedPublic.Length != PublicKeyLength)
            {
                throw new PeerIdentityUnavailableException();
            }

            key = Key.Import(Algorithm, seed, KeyBlobFormat.RawPrivateKey);
            var derivedPublic = key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
            if (!CryptographicOperations.FixedTimeEquals(derivedPublic, storedPublic))
            {
                throw new PeerIdentityUnavailableException();
            }

            var identity = new PeerPublicIdentity(Base64Url.EncodeToString(derivedPublic), ComputeFingerprint(derivedPublic), createdAt);
            var loaded = (key, identity);
            key = null;
            return loaded;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or FormatException
            or CryptographicException or ArgumentException or InvalidOperationException or KeyNotFoundException or NotSupportedException
            || IsNativeFailure(ex))
        {
            throw new PeerIdentityUnavailableException();
        }
        finally
        {
            key?.Dispose();
            if (seed is not null)
            {
                CryptographicOperations.ZeroMemory(seed);
            }
        }
    }
}
