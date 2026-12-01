using System.Security.Cryptography;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Security;

/// <summary>
/// Token del proprietario (contratto T-013): 32 byte casuali, base64url, creato al
/// primo avvio, conservato cifrato (DPAPI su Windows) o a permessi 0600 altrove
/// (LocalSecretBox). Confronto sempre a tempo costante. Mai in chiaro nei test/log.
/// </summary>
public sealed class OwnerTokenStore
{
    private readonly string _path;
    private readonly Lock _lock = new();
    private byte[]? _cachedTokenBytes;
    private byte[]? _cachedFileBytes;

    public OwnerTokenStore(AssistantDataPaths paths)
    {
        _path = paths.OwnerTokenPath;
    }

    /// <summary>Il token in chiaro, generandolo al primo accesso se manca. Solo per l'operatore (CLI/log locale), mai per rete.</summary>
    public string EnsureToken()
    {
        lock (_lock)
        {
            var bytes = LoadOrCreate();
            return Base64UrlEncode(bytes);
        }
    }

    /// <summary>
    /// Read-only access for local clients such as the tray app (TASK-022b): the plain token stored at <paramref name="path"/>,
    /// or null when the file is missing, unreadable, not protected for the current user or not a 32-byte token. It never
    /// creates, rotates or rewrites the file and never throws for those cases.
    /// </summary>
    public static string? TryReadToken(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var stored = LocalSecretBox.Unprotect(File.ReadAllBytes(path));
            var bytes = Base64UrlDecode(System.Text.Encoding.UTF8.GetString(stored).Trim());
            return bytes.Length == 32 ? Base64UrlEncode(bytes) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or FormatException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Raised after this process rotated the token (outside the lock), so derived sessions end at once (SECFIX-USE1). A rotation by
    /// another process is caught by the periodic sweep of <see cref="PanelSessionStore"/>. A throwing handler never fails the rotation.
    /// </summary>
    public event Action? Rotated;

    /// <summary>Rigenera il token (comando `token rotate`) e lo restituisce in chiaro una sola volta.</summary>
    public string Rotate()
    {
        string token;
        lock (_lock)
        {
            var fresh = RandomNumberGenerator.GetBytes(32);
            Persist(fresh);
            _cachedTokenBytes = fresh;
            token = Base64UrlEncode(fresh);
        }

        try
        {
            Rotated?.Invoke();
        }
        catch (Exception)
        {
            // The token is already rotated; the sweep and the fingerprint check still end every derived session.
        }

        return token;
    }

    /// <summary>
    /// SHA-256 of the current owner token (re-read like <see cref="Matches"/>, so a rotation from another process is seen at once).
    /// SECFIX-USE1: lets a derived session prove which token it was created under; not the token, never to be logged or sent.
    /// </summary>
    public byte[] Fingerprint()
    {
        lock (_lock)
        {
            return SHA256.HashData(LoadOrCreate());
        }
    }

    /// <summary>Confronto a tempo costante fra il bearer ricevuto e il token conservato.</summary>
    public bool Matches(string? presentedToken)
    {
        if (string.IsNullOrEmpty(presentedToken))
        {
            return false;
        }

        lock (_lock)
        {
            var expected = LoadOrCreate();
            byte[] presented;
            try
            {
                presented = Base64UrlDecode(presentedToken);
            }
            catch (FormatException)
            {
                return false;
            }

            return presented.Length == expected.Length && CryptographicOperations.FixedTimeEquals(presented, expected);
        }
    }

    private byte[] LoadOrCreate()
    {
        if (File.Exists(_path))
        {
            // `token rotate` rewrites the file from another process: the file is re-read on every call and the decoded bytes are
            // reused only while the stored (protected) bytes are unchanged, so a revoked token stops matching immediately.
            var raw = File.ReadAllBytes(_path);
            if (_cachedTokenBytes is not null && _cachedFileBytes is not null && raw.AsSpan().SequenceEqual(_cachedFileBytes))
            {
                return _cachedTokenBytes;
            }

            var stored = LocalSecretBox.Unprotect(raw);
            // Su disco (T-013/T-014) il file contiene il testo base64url del token, non i
            // 32 byte grezzi: e' lo stesso contratto che assistant_proxy.py di Ryzhuk OS
            // legge con owner_token() ("raw.decode('utf-8').strip()") per usarlo com'e' nel
            // suo header Authorization: Bearer. Scriverci i byte grezzi (bug corretto qui,
            // trovato nella prova end-to-end reale T-015/AS-3) avrebbe reso owner.token
            // illeggibile a chiunque non sia questo stesso processo .NET.
            _cachedTokenBytes = Base64UrlDecode(System.Text.Encoding.UTF8.GetString(stored).Trim());
            _cachedFileBytes = raw;
            return _cachedTokenBytes;
        }

        if (_cachedTokenBytes is not null)
        {
            // The file vanished after a successful load: keep honouring the in-memory token rather than minting a new one.
            return _cachedTokenBytes;
        }

        var fresh = RandomNumberGenerator.GetBytes(32);
        Persist(fresh);
        _cachedTokenBytes = fresh;
        return fresh;
    }

    private void Persist(byte[] tokenBytes)
    {
        var text = Base64UrlEncode(tokenBytes);
        var protectedBytes = LocalSecretBox.Protect(System.Text.Encoding.UTF8.GetBytes(text));
        File.WriteAllBytes(_path, protectedBytes);
        LocalSecretBox.RestrictToOwner(_path);
        _cachedFileBytes = protectedBytes;
    }

    private static string Base64UrlEncode(byte[] bytes) => Convert.ToBase64String(bytes)
        .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    private static byte[] Base64UrlDecode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        var padding = (4 - (padded.Length % 4)) % 4;
        padded += new string('=', padding);
        return Convert.FromBase64String(padded);
    }
}
