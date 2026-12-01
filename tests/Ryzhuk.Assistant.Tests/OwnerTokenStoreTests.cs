using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Contratto su disco di `owner.token` (T-013/T-014, trovato con una prova end-to-end
/// reale in T-015/AS-3): `ryzhuk_os/assistant_proxy.py.owner_token()` di Ryzhuk OS legge
/// questo file con `raw.decode('utf-8').strip()` e usa il risultato COSI' COM'E' come
/// Bearer nell'header Authorization verso questo servizio - deve quindi essere testo
/// UTF-8 valido uguale al token che `EnsureToken()` restituisce, non i 32 byte grezzi
/// (che un lettore Python non-.NET non puo' in generale nemmeno decodificare come UTF-8).
/// Prima della correzione, `Persist` scriveva i byte grezzi: questo test sarebbe fallito.
/// </summary>
public sealed class OwnerTokenStoreTests : IDisposable
{
    private readonly string _dataRoot;

    public OwnerTokenStoreTests()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-owner-token-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_dataRoot);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { }
    }

    /// <summary>Entropia DPAPI usata da <see cref="LocalSecretBox"/> per il token del proprietario (v1, fissa).</summary>
    private static readonly byte[] OwnerSecretEntropy = "ryzhuk-assistant/owner-secret/v1"u8.ToArray();

    [Fact]
    public void Il_file_su_disco_e_protetto_per_piattaforma_e_corrisponde_al_token_restituito()
    {
        var store = new OwnerTokenStore(new AssistantDataPaths(_dataRoot));
        var token = store.EnsureToken();

        var path = Path.Combine(_dataRoot, "owner.token");
        var onDisk = File.ReadAllBytes(path);

        if (OperatingSystem.IsWindows())
        {
            // Su Windows il file e' cifrato con DPAPI (LocalSecretBox): non deve contenere
            // il token in chiaro, e va decifrato con la stessa entropia del prodotto.
            Assert.DoesNotContain(token, Encoding.UTF8.GetString(onDisk));

            var unprotected = ProtectedData.Unprotect(onDisk, OwnerSecretEntropy, DataProtectionScope.CurrentUser);
            Assert.Equal(token, Encoding.UTF8.GetString(unprotected).Trim());
        }
        else
        {
            // Altrove (nessuna DPAPI) il file e' il token in chiaro, UTF-8, a permessi 0600.
            Assert.Equal(token, Encoding.UTF8.GetString(onDisk).Trim());
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }
    }

    [Fact]
    public void Il_token_letto_da_una_nuova_istanza_sopravvive_a_un_riavvio_del_processo()
    {
        var primo = new OwnerTokenStore(new AssistantDataPaths(_dataRoot)).EnsureToken();

        // Una seconda istanza, nessuna cache in comune: simula il servizio che riparte
        // e rilegge lo stesso file - deve ottenere ESATTAMENTE lo stesso token.
        var secondo = new OwnerTokenStore(new AssistantDataPaths(_dataRoot)).EnsureToken();

        Assert.Equal(primo, secondo);
    }

    [Fact]
    public void Matches_accetta_il_token_restituito_da_EnsureToken()
    {
        var store = new OwnerTokenStore(new AssistantDataPaths(_dataRoot));
        var token = store.EnsureToken();

        Assert.True(store.Matches(token));
        Assert.False(store.Matches("qualcosa-di-sbagliato"));
    }

    [Fact]
    public void Un_token_ruotato_da_un_altro_processo_invalida_il_vecchio_in_uno_store_in_esecuzione()
    {
        var paths = new AssistantDataPaths(_dataRoot);
        var running = new OwnerTokenStore(paths);
        var oldToken = running.EnsureToken();
        Assert.True(running.Matches(oldToken));

        var newToken = new OwnerTokenStore(paths).Rotate(); // what `token rotate` does

        Assert.False(running.Matches(oldToken));
        Assert.True(running.Matches(newToken));
    }
}
