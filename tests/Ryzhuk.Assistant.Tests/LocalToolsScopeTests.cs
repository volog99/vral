using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// T-016, revisione del Direttore, requisito 1 BLOCCANTE ("fuga dagli scope tramite
/// link simbolici o junction"): LocalTools.IsInScope deve verificare il PERCORSO REALE,
/// non quello testuale. Test diretti su LocalTools (nessun host HTTP: piu' rapido, e
/// l'invariante e' interamente nella classe), veri link simbolici su Linux (qui), non
/// finti. Ogni test ha la propria cartella dati temporanea, isolata dalle altre.
/// </summary>
public sealed class LocalToolsScopeTests : IDisposable
{
    private readonly string _dataRoot;
    private readonly LocalTools _tools;
    private readonly string _workspace;
    private readonly string _outside;

    public LocalToolsScopeTests()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-localtools-" + Guid.NewGuid().ToString("n"));
        var paths = new AssistantDataPaths(_dataRoot);
        _tools = new LocalTools(paths, new RunningProcessRegistry());
        _workspace = _tools.WorkspaceRoot;

        _outside = Path.Combine(Path.GetTempPath(), "rz-localtools-outside-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_outside);
        File.WriteAllText(Path.Combine(_outside, "segreto.txt"), "fuori dallo scope");
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }

        if (Directory.Exists(_outside))
        {
            TestDirectories.DeleteRecursive(_outside);
        }
    }

    [Fact]
    public void Percorso_UNC_con_barre_in_avanti_e_rifiutato()
    {
        // T-061 IMPORTANTE I4: "//host/share" e' equivalente a "\\host\share" per il
        // resolver .NET/SO (puo' innescare un accesso SMB/NTLM prima di qualunque
        // confronto con le radici consentite) ma, senza normalizzare i separatori
        // prima del confronto, superava IsDangerousRawPath (solo StartsWith(@"\\")).
        Assert.False(_tools.IsInScope("//attacker-host/share/evil.txt", out _));
        Assert.False(_tools.IsInScope(@"\\attacker-host\share\evil.txt", out _));
        Assert.False(_tools.IsInScope("/??/C:/Windows", out _));
        Assert.False(_tools.IsInScope(@"\??\C:\Windows", out _));
    }

    [Fact]
    public void Percorso_normale_dentro_lo_scope_e_consentito()
    {
        File.WriteAllText(Path.Combine(_workspace, "nota.txt"), "ok");
        Assert.True(_tools.IsInScope("nota.txt", out var resolved));
        Assert.StartsWith(_workspace, resolved, StringComparison.Ordinal);
    }

    [Fact]
    public void Symlink_verso_una_cartella_esterna_viene_rifiutato()
    {
        // link dentro lo scope -> cartella FUORI dallo scope: il percorso testuale
        // "linkdir/segreto.txt" sta dentro _workspace, ma il percorso REALE no.
        var linkDir = Path.Combine(_workspace, "linkdir");
        Directory.CreateSymbolicLink(linkDir, _outside);

        Assert.False(_tools.IsInScope(Path.Combine("linkdir", "segreto.txt"), out _));
        Assert.False(_tools.FileExists(Path.Combine("linkdir", "segreto.txt")));
    }

    [Fact]
    public void Catena_di_due_symlink_verso_l_esterno_viene_rifiutata()
    {
        // linkA -> linkB -> _outside: la risoluzione deve seguire l'INTERA catena
        // (FileSystemInfo.ResolveLinkTarget(returnFinalTarget: true)), non fermarsi
        // al primo salto (che sembrerebbe ancora "dentro" solo testualmente).
        var linkB = Path.Combine(Path.GetTempPath(), "rz-localtools-linkb-" + Guid.NewGuid().ToString("n"));
        Directory.CreateSymbolicLink(linkB, _outside);
        try
        {
            var linkA = Path.Combine(_workspace, "linka");
            Directory.CreateSymbolicLink(linkA, linkB);

            Assert.False(_tools.IsInScope(Path.Combine("linka", "segreto.txt"), out _));
        }
        finally
        {
            // linkB e' un link simbolico a una CARTELLA (Directory.CreateSymbolicLink): su
            // Windows va rimosso con Directory.Delete (non ricorsivo, cancella solo il
            // link) - File.Delete lancia UnauthorizedAccessException sui reparse point a
            // cartella. File.Delete resta come ripiego per il caso (qui non atteso) in cui
            // fosse un link a file.
            if (Directory.Exists(linkB))
            {
                Directory.Delete(linkB);
            }
            else if (File.Exists(linkB))
            {
                File.Delete(linkB);
            }
        }
    }

    [Fact]
    public void Symlink_verso_la_cartella_padre_del_workspace_viene_rifiutato()
    {
        // Punta a paths.RootDirectory (il padre di "workspace"): non e' una radice
        // consentita (solo "workspace" e le RYZHUK_ASSISTANT_ALLOWED_ROOTS lo sono).
        var parentOfWorkspace = Path.GetDirectoryName(_workspace)!;
        var linkToParent = Path.Combine(_workspace, "al-padre");
        Directory.CreateSymbolicLink(linkToParent, parentOfWorkspace);

        Assert.False(_tools.IsInScope(Path.Combine("al-padre", "assistant.db"), out _));
    }

    [Fact]
    public void File_nuovo_in_una_cartella_che_e_essa_stessa_un_link_viene_rifiutato()
    {
        // Il file non esiste ancora (fs.write lo creerebbe): l'ultimo antenato che
        // esiste davvero e' la cartella "linkdir" stessa, un link verso l'esterno.
        // La risoluzione deve fermarsi li' e rifiutare, non "vedere" solo il file
        // mancante e concludere che non c'e' nulla da risolvere.
        var linkDir = Path.Combine(_workspace, "linkdir-scrittura");
        Directory.CreateSymbolicLink(linkDir, _outside);

        Assert.False(_tools.IsInScope(Path.Combine("linkdir-scrittura", "nuovo.txt"), out _));

        var write = _tools.Write(Path.Combine("linkdir-scrittura", "nuovo.txt"), "non deve scrivere qui");
        Assert.False(write.Success);
        Assert.Contains("scope", write.Error, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(_outside, "nuovo.txt")));
    }
}
