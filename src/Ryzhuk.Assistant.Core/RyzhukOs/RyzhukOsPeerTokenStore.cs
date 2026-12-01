using System.Runtime.Versioning;
using System.Security.Cryptography;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.RyzhukOs;

/// <summary>
/// Legge il token peer che Ryzhuk OS lascia nella cartella dati dell'Assistant (T-017,
/// <c>ryzhuk_os/assistant_proxy.py.write_peer_token_for_assistant</c>): file
/// <c>ryzhuk_os_peer.token</c> accanto a <c>owner.token</c>. NON usa
/// <see cref="Ryzhuk.Assistant.Core.Security.LocalSecretBox"/>: quel file e' scritto da
/// un processo Python con la propria chiamata DPAPI (nessuna entropia aggiuntiva),
/// mentre LocalSecretBox usa un'entropia fissa propria — le due non sono
/// intercambiabili. Su Windows si decifra quindi con <c>ProtectedData.Unprotect</c>
/// senza entropia; altrove il file e' testo semplice (permessi 0600, scritto da
/// Ryzhuk OS con lo stesso schema del proprio owner.token).
/// </summary>
public sealed class RyzhukOsPeerTokenStore
{
    private const string FileName = "ryzhuk_os_peer.token";

    private readonly string _path;

    public RyzhukOsPeerTokenStore(AssistantDataPaths paths)
    {
        _path = Path.Combine(paths.RootDirectory, FileName);
    }

    /// <summary>Il token peer in chiaro, o null se Ryzhuk OS non lo ha ancora scritto (mai installato/mai avviato su questo PC, D7: degrado silenzioso, non un errore).</summary>
    public string? TryRead()
    {
        if (!File.Exists(_path))
        {
            return null;
        }

        try
        {
            var raw = File.ReadAllBytes(_path);
            if (raw.Length == 0)
            {
                return null;
            }

            if (OperatingSystem.IsWindows())
            {
                return UnprotectWindows(raw);
            }

            return System.Text.Encoding.UTF8.GetString(raw).Trim();
        }
        catch (IOException)
        {
            return null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static string UnprotectWindows(byte[] raw) =>
        System.Text.Encoding.UTF8.GetString(ProtectedData.Unprotect(raw, optionalEntropy: null, DataProtectionScope.CurrentUser)).Trim();
}
