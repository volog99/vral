using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace Ryzhuk.Assistant.Core.Security;

/// <summary>
/// Protegge un segreto locale (token del proprietario, chiave dell'audit) a riposo.
/// Su Windows: DPAPI (ProtectedData, ambito CurrentUser) — richiesto dal contratto T-013.
/// Altrove (Linux/macOS, dove DPAPI non esiste): il segreto resta su disco in chiaro ma
/// il file viene creato con permessi 0600 (solo il proprietario del processo puo' leggerlo),
/// alternativa dichiarata esplicitamente qui come richiesto dal contratto — non e' cifratura
/// a riposo, e' controllo d'accesso a livello di filesystem. La chiamata a ProtectedData e'
/// dietro OperatingSystem.IsWindows(): l'analizzatore di piattaforma (CA1416) riconosce
/// questo guard come sufficiente, quindi nessun avviso su TFM non-Windows.
/// </summary>
public static class LocalSecretBox
{
    private static readonly byte[] Entropy = "ryzhuk-assistant/owner-secret/v1"u8.ToArray();

    public static byte[] Protect(byte[] plaintext)
    {
        if (OperatingSystem.IsWindows())
        {
            return ProtectWindows(plaintext);
        }

        return plaintext;
    }

    public static byte[] Unprotect(byte[] stored)
    {
        if (OperatingSystem.IsWindows())
        {
            return UnprotectWindows(stored);
        }

        return stored;
    }

    /// <summary>
    /// Permessi del file su disco: 0600 fuori da Windows (alternativa dichiarata a DPAPI);
    /// su Windows i permessi restano quelli di default della cartella utente, la protezione
    /// e' DPAPI stesso.
    /// </summary>
    public static void RestrictToOwner(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectWindows(byte[] plaintext)
        => System.Security.Cryptography.ProtectedData.Protect(plaintext, Entropy, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] UnprotectWindows(byte[] stored)
        => System.Security.Cryptography.ProtectedData.Unprotect(stored, Entropy, DataProtectionScope.CurrentUser);
}
