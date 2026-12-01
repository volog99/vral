using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Criterio di accettazione #4: ogni riga di audit verifica la catena hash; una riga
/// alterata a mano rompe la verifica. Stessa logica di ryzhuk_os/ledger.py (prev/mac,
/// HMAC-SHA256, un solo scrittore) ma nel proprio registro (non quello di Ryzhuk OS).
/// </summary>
public sealed class AuditLedgerTests : IDisposable
{
    private readonly string _dataRoot;

    public AuditLedgerTests()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-tests-" + Guid.NewGuid().ToString("n"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }

    private AuditLedger NewLedger() => new(new AssistantDataPaths(_dataRoot));

    [Fact]
    public void At_comes_from_the_injected_clock_and_follows_it()
    {
        var first = new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var clock = new Chat.AdvanceableTimeProvider(first);
        var ledger = new AuditLedger(new AssistantDataPaths(_dataRoot), time: clock);

        var a = ledger.Write("owner", "start", "allow");
        clock.Advance(TimeSpan.FromMinutes(7));
        var b = ledger.Write("owner", "stop", "allow");

        Assert.Equal(first.ToString("O"), a.At);
        Assert.Equal(first.AddMinutes(7).ToString("O"), b.At);
        var result = ledger.Verify();
        Assert.True(result.Ok, result.Why);
        Assert.Equal(a.Seq + 1, b.Seq);
    }

    [Fact]
    public void Registro_vuoto_verifica_ok()
    {
        var ledger = NewLedger();
        var result = ledger.Verify();
        Assert.True(result.Ok);
        Assert.Equal(0, result.Lines);
    }

    [Fact]
    public void Catena_di_piu_righe_verifica_ok()
    {
        var ledger = NewLedger();
        ledger.Write("owner", "start", "allow");
        ledger.Write("ryzhuk-assistant", "patch_config", "require_approval");
        ledger.Write("owner", "stop", "allow");

        var result = ledger.Verify();
        Assert.True(result.Ok);
        Assert.Equal(4, result.Lines); // 3 records + the pins-created marker written by the first Append
    }

    [Fact]
    public void Ogni_riga_si_aggancia_al_mac_della_precedente()
    {
        var ledger = NewLedger();
        var first = ledger.Write("owner", "start", "allow");
        var second = ledger.Write("owner", "stop", "allow");

        Assert.Equal(new string('0', 64), ledger.ReadAll()[0].Prev);
        Assert.Equal(first.Mac, second.Prev);
        Assert.NotEqual(first.Mac, second.Mac);
    }

    [Fact]
    public void Riga_alterata_a_mano_rompe_la_verifica_e_indica_la_riga()
    {
        var paths = new AssistantDataPaths(_dataRoot);
        var ledger = new AuditLedger(paths);
        ledger.Write("owner", "start", "allow", reason: "ordine nel perimetro");
        ledger.Write("owner", "patch_config", "allow", reason: "cambio autonomy_mode");
        ledger.Write("owner", "stop", "allow", reason: "fine turno");

        var lines = TestDirectories.ReadSharedLines(paths.AuditLogPath);
        Assert.Equal(4, lines.Length); // 3 records + the pins-created marker

        // Altera il "reason" della seconda riga senza ricalcolare il mac: la firma
        // non torna piu' e la catena successiva si aggancia a un mac che non e' cambiato
        // (qui la firma stessa smaschera la manomissione, come ledger.py).
        var tampered = JsonSerializer.Deserialize<JsonDocument>(lines[2])!.RootElement;
        var tamperedJson = tampered.GetRawText().Replace("cambio autonomy_mode", "AZIONE MANOMESSA");
        lines[2] = tamperedJson;
        File.WriteAllLines(paths.AuditLogPath, lines);

        var freshLedger = new AuditLedger(paths);
        var result = freshLedger.Verify();

        Assert.False(result.Ok);
        Assert.Equal(3, result.BrokenAtLine);
    }

    [Fact]
    public void Riga_rimossa_rompe_l_aggancio_alla_precedente()
    {
        var paths = new AssistantDataPaths(_dataRoot);
        var ledger = new AuditLedger(paths);
        ledger.Write("owner", "start", "allow");
        ledger.Write("owner", "patch_config", "allow");
        ledger.Write("owner", "stop", "allow");

        var lines = TestDirectories.ReadSharedLines(paths.AuditLogPath).ToList();
        lines.RemoveAt(2); // toglie la riga di mezzo: la terza non si aggancia piu' alla prima
        File.WriteAllLines(paths.AuditLogPath, lines);

        var freshLedger = new AuditLedger(paths);
        var result = freshLedger.Verify();

        Assert.False(result.Ok);
        Assert.Equal(3, result.BrokenAtLine);
    }

    [Fact]
    public void ReadAll_restituisce_le_righe_nell_ordine_di_scrittura()
    {
        var ledger = NewLedger();
        ledger.Write("owner", "start", "allow");
        ledger.Write("owner", "stop", "allow");

        var all = ledger.ReadAll().Where(r => !r.Action.StartsWith("audit.pins_created", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, all.Count);
        Assert.Equal("start", all[0].Action);
        Assert.Equal("stop", all[1].Action);
    }
}
