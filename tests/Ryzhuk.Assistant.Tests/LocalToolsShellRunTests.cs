using System.Diagnostics;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// T-016, revisione del Direttore, requisito 3 IMPORTANTE (shell.run: working_directory
/// obbligatoria nello scope, argomenti-percorso risolti e verificati, variabili
/// d'ambiente segrete non ereditate) e requisito 2 BLOCCANTE (annullamento: il
/// processo va terminato e ATTESO, non abbandonato). Test diretti su LocalTools.
/// </summary>
public sealed class LocalToolsShellRunTests : IDisposable
{
    private readonly string _dataRoot;
    private readonly LocalTools _tools;
    private readonly RunningProcessRegistry _registry;

    public LocalToolsShellRunTests()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-shellrun-" + Guid.NewGuid().ToString("n"));
        var paths = new AssistantDataPaths(_dataRoot);
        _registry = new RunningProcessRegistry();
        _tools = new LocalTools(paths, _registry);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }

    [Fact]
    public async Task Working_directory_mancante_viene_rifiutata_prima_di_avviare_un_processo()
    {
        var outcome = await _tools.RunAsync("echo", ["ciao"], workingDirectory: null, CancellationToken.None);
        Assert.False(outcome.Success);
        Assert.Contains("working_directory", outcome.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Working_directory_fuori_scope_viene_rifiutata()
    {
        var outcome = await _tools.RunAsync("echo", ["ciao"], workingDirectory: "/etc", CancellationToken.None);
        Assert.False(outcome.Success);
        Assert.Contains("scope", outcome.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Argomento_che_sembra_un_percorso_ma_e_fuori_scope_da_deny_con_motivo()
    {
        var outcome = await _tools.RunAsync("cat", ["/etc/passwd"], workingDirectory: ".", CancellationToken.None);
        Assert.False(outcome.Success);
        Assert.Contains("scope", outcome.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/etc/passwd", outcome.Error, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task Argomento_percorso_dentro_scope_e_consentito()
    {
        TestTools.Require("cat");
        var write = _tools.Write("dentro.txt", "ok");
        Assert.True(write.Success);

        var outcome = await _tools.RunAsync("cat", ["dentro.txt"], workingDirectory: ".", CancellationToken.None);
        Assert.True(outcome.Success);
        Assert.Contains("ok", outcome.OutputExcerpt);
    }

    [SkippableFact]
    public async Task Variabili_ambiente_con_token_o_chiavi_non_sono_ereditate_dal_figlio()
    {
        TestTools.Require("printenv");
        // T-061 IMPORTANTE I3: il filtro non e' piu' una blacklist per nome (che
        // lasciava passare qualunque variabile "innocua" per nome, es. DATABASE_URL,
        // SSH_AUTH_SOCK) ma una WHITELIST (ProcessEnvironmentAllowlist) — quindi anche
        // una variabile "innocua" non nell'elenco NON e' piu' ereditata, non solo
        // quelle che sembrano segreti. "printenv NOME" esce con codice diverso da zero
        // e nessun output se la variabile non e' nell'ambiente del processo: piu'
        // affidabile di "env" (il cui output completo puo' superare il troncamento a
        // 4000 caratteri di LocalTools e nascondere un fallimento o un successo dietro
        // il taglio).
        Environment.SetEnvironmentVariable("RYZHUK_ASSISTANT_TEST_TOKEN", "segreto-non-deve-uscire");
        Environment.SetEnvironmentVariable("RYZHUK_ASSISTANT_TEST_API_KEY", "altra-chiave-segreta");
        Environment.SetEnvironmentVariable("RYZHUK_ASSISTANT_TEST_INNOCUO", "questo-non-e-in-whitelist");
        try
        {
            var token = await _tools.RunAsync("printenv", ["RYZHUK_ASSISTANT_TEST_TOKEN"], workingDirectory: ".", CancellationToken.None);
            Assert.False(token.Success); // non ereditata: printenv non la trova.

            var key = await _tools.RunAsync("printenv", ["RYZHUK_ASSISTANT_TEST_API_KEY"], workingDirectory: ".", CancellationToken.None);
            Assert.False(key.Success);

            var innocuo = await _tools.RunAsync("printenv", ["RYZHUK_ASSISTANT_TEST_INNOCUO"], workingDirectory: ".", CancellationToken.None);
            Assert.False(innocuo.Success); // fuori whitelist: negata come le altre, non e' piu' solo un filtro sui "nomi sospetti".

            var path = await _tools.RunAsync("printenv", ["PATH"], workingDirectory: ".", CancellationToken.None);
            Assert.True(path.Success); // in whitelist (necessaria per trovare/eseguire i programmi).
        }
        finally
        {
            Environment.SetEnvironmentVariable("RYZHUK_ASSISTANT_TEST_TOKEN", null);
            Environment.SetEnvironmentVariable("RYZHUK_ASSISTANT_TEST_API_KEY", null);
            Environment.SetEnvironmentVariable("RYZHUK_ASSISTANT_TEST_INNOCUO", null);
        }
    }

    [SkippableFact]
    public async Task Annullamento_termina_il_processo_e_lo_attende_non_lo_abbandona()
    {
        TestTools.Require("sleep");
        using var cts = new CancellationTokenSource();
        var runTask = _tools.RunAsync("sleep", ["45"], workingDirectory: ".", cts.Token);

        // Attende che il processo sia DAVVERO partito (non solo che il Task sia in
        // corso) prima di annullare, cosi' il test prova per davvero "termina un
        // processo in esecuzione", non una gara contro l'avvio.
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (_registry.Count == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        var sleepPidsBefore = _registry.Pids;
        Assert.NotEmpty(sleepPidsBefore); // il 'sleep 45' di questo test non risulta partito entro 5s

        cts.Cancel();
        var outcome = await runTask;

        Assert.False(outcome.Success);
        Assert.Contains("annullato", outcome.Error, StringComparison.OrdinalIgnoreCase);

        // Non solo "il metodo e' tornato": il processo del sistema operativo deve
        // essere DAVVERO uscito, non solo abbandonato in background (requisito 2).
        // Verificato con Process.GetProcessById sul PID reale (multipiattaforma), non
        // scandendo /proc (solo Linux).
        Assert.Equal(0, _registry.Count);
        Assert.All(sleepPidsBefore, pid => Assert.False(IsAlive(pid)));
    }

    private static bool IsAlive(int pid)
    {
        try
        {
            return !Process.GetProcessById(pid).HasExited;
        }
        catch (ArgumentException)
        {
            return false; // il PID non esiste piu': esattamente cio' che vogliamo.
        }
    }
}
