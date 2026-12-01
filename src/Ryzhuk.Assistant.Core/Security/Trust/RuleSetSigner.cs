using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>How much the owner must be present for a signature: <see cref="Software"/> can be made by any process of the same user.</summary>
public enum SignerAssurance
{
    Software = 0,
    UserPresence = 1,
}

/// <summary>Signs and verifies a rule version digest. Sub-plan 2 registers a <see cref="SignerAssurance.UserPresence"/> signer (a gesture at every signature).</summary>
public interface IRuleSetSigner
{
    string KeyId { get; }

    SignerAssurance Assurance { get; }

    ValueTask<byte[]> SignAsync(ReadOnlyMemory<byte> digest, CancellationToken ct);

    bool Verify(ReadOnlySpan<byte> digest, ReadOnlySpan<byte> signature);
}

/// <summary>What is signed and hashed for a rule version: sequence and previous body hash are inside the signed digest (anti-rollback).</summary>
internal static class RuleSigning
{
    public static byte[] Digest(long seq, string prevBodySha256, string bodySha256) =>
        SHA256.HashData(Encoding.UTF8.GetBytes($"ryzhuk-rules-v2\n{seq.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n{prevBodySha256}\n{bodySha256}"));

    public static string Sha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

/// <summary>
/// The software rule signer (Ed25519). The seed lives in <c>rules-signing.key</c> protected by <see cref="LocalSecretBox"/>; every process
/// of the same user can use it, so it is <see cref="SignerAssurance.Software"/> and can never sign <c>Enforce</c> (TRUST8).
/// </summary>
public sealed class Ed25519RuleSetSigner(AssistantDataPaths paths) : IRuleSetSigner
{
    private const int SeedLength = 32;
    private static readonly SignatureAlgorithm Algorithm = SignatureAlgorithm.Ed25519;
    private readonly Lock _lock = new();
    private Key? _key;
    private string? _keyId;

    public SignerAssurance Assurance => SignerAssurance.Software;

    public string KeyId
    {
        get
        {
            lock (_lock)
            {
                Load();
                return _keyId!;
            }
        }
    }

    public ValueTask<byte[]> SignAsync(ReadOnlyMemory<byte> digest, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return ValueTask.FromResult(Algorithm.Sign(_key!, digest.Span));
        }
    }

    public bool Verify(ReadOnlySpan<byte> digest, ReadOnlySpan<byte> signature)
    {
        try
        {
            lock (_lock)
            {
                Load();
                return signature.Length == Algorithm.SignatureSize && Algorithm.Verify(_key!.PublicKey, digest, signature);
            }
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or FormatException)
        {
            return false;
        }
    }

    private void Load()
    {
        if (_key is not null)
        {
            return;
        }

        var path = paths.TrustRulesKeyPath;
        if (!File.Exists(path))
        {
            Create(path);
        }

        var seed = LocalSecretBox.Unprotect(File.ReadAllBytes(path));
        if (seed.Length != SeedLength || seed.All(b => b == 0))
        {
            throw new CryptographicException("invalid rules signing key");
        }

        _key = Key.Import(Algorithm, seed, KeyBlobFormat.RawPrivateKey);
        _keyId = "sw-" + Convert.ToHexStringLower(SHA256.HashData(_key.PublicKey.Export(KeyBlobFormat.RawPublicKey)))[..16];
    }

    private static void Create(string path) => WriteKeyFile(path, LocalSecretBox.Protect(RandomNumberGenerator.GetBytes(SeedLength)), null);

    /// <summary>
    /// Writes the key to a temporary file in the same folder, flushes it to disk and renames it without overwrite: a failed write (disk full)
    /// leaves no partial key under <paramref name="path"/>. <paramref name="beforeCommit"/> is a test seam run after the content was written.
    /// </summary>
    internal static void WriteKeyFile(string path, byte[] content, Action? beforeCommit)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6)) + ".tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        try
        {
            using (var stream = new FileStream(temp, options))
            {
                LocalSecretBox.RestrictToOwner(temp);
                stream.Write(content);
                beforeCommit?.Invoke();
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, path, overwrite: false);
        }
        catch (IOException) when (File.Exists(path))
        {
            // Another creator won the race; its key is used.
        }
        finally
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best effort: a leftover temp file is never read as the key.
            }
        }
    }
}

public sealed record RuleAnchor(long Seq, string BodySha256);

/// <summary>A monotonic counter outside the data folder (sub-plan 2: TPM, written with a user-presence gesture).</summary>
public interface IRuleVersionAnchor
{
    bool IsAvailable { get; }

    /// <summary>Null when no version was ever anchored.</summary>
    RuleAnchor? Read();

    /// <summary>Advancing to the version already held (same <c>Seq</c> and hash) is a no-op for the provider: it never calls this then, so a failed append can be retried.</summary>
    /// <exception cref="TrustException"><c>anchor_not_monotonic</c> when <c>Seq</c> is not above the current one.</exception>
    ValueTask AdvanceAsync(RuleAnchor anchor, CancellationToken ct);
}

/// <summary>The default of this plan: no anchor exists.</summary>
public sealed class NoRuleVersionAnchor : IRuleVersionAnchor
{
    public bool IsAvailable => false;

    public RuleAnchor? Read() => null;

    public ValueTask AdvanceAsync(RuleAnchor anchor, CancellationToken ct) => throw new TrustException("rules_anchor_unavailable");
}
