using Ryzhuk.Assistant.Core.Broker;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// T-061g requisito 1: la pulizia dei contenitori orfani all'avvio deve colpire SOLO i
/// contenitori del PROPRIO archivio dati (etichetta <c>rz-archive=&lt;hash&gt;</c>), mai
/// tutti i contenitori con la sola etichetta generica 'rz-mission' — root cause
/// verificata dei fallimenti exit 137/143 (log U-t061f1: un avvio dell'Host uccideva i
/// contenitori Docker di un test in esecuzione in parallelo, di un'ALTRA istanza).
/// </summary>
public sealed class DockerOrphanCleanupTests
{
    [Fact]
    public async Task Filtra_per_etichetta_del_proprio_archivio_non_per_rz_mission_generico()
    {
        var runner = new RecordingRunner();
        runner.PsResult = new SafeProcessResult(true, 0, "", "", TimeSpan.Zero, null);

        await DockerOrphanCleanup.CleanupAsync(runner, "hash-archivio-a", CancellationToken.None);

        var psCall = Assert.Single(runner.Calls);
        Assert.Equal("ps", psCall[0]);
        // MAI 'label=rz-mission' da solo (colpirebbe i contenitori di ogni istanza) —
        // sempre scoperto per l'etichetta rz-archive del PROPRIO archivio dati.
        Assert.Contains("label=rz-archive=hash-archivio-a", psCall);
        Assert.DoesNotContain(psCall, a => a == "label=rz-mission");
    }

    [Fact]
    public async Task Non_rimuove_nulla_se_nessun_contenitore_del_proprio_archivio_e_in_esecuzione()
    {
        // Simula: contenitori di UN'ALTRA istanza/test in esecuzione in parallelo (con
        // un archivio dati diverso) — il filtro per 'rz-archive' del proprio archivio
        // non li trova mai (il demone reale li escluderebbe dal 'docker ps -aq
        // --filter label=rz-archive=<proprio>' prima ancora che questo codice giri):
        // qui si verifica che, a fronte di un elenco vuoto restituito dal demone,
        // nessun 'docker rm' parta.
        var runner = new RecordingRunner { PsResult = new SafeProcessResult(true, 0, "", "", TimeSpan.Zero, null) };

        var removed = await DockerOrphanCleanup.CleanupAsync(runner, "hash-archivio-b", CancellationToken.None);

        Assert.Equal(0, removed);
        Assert.Single(runner.Calls); // solo 'ps', nessun 'rm -f'.
    }

    [Fact]
    public async Task Rimuove_solo_i_contenitori_elencati_dal_filtro_del_proprio_archivio()
    {
        var runner = new RecordingRunner
        {
            PsResult = new SafeProcessResult(true, 0, "container-1\ncontainer-2\n", "", TimeSpan.Zero, null),
        };

        var removed = await DockerOrphanCleanup.CleanupAsync(runner, "hash-archivio-a", CancellationToken.None);

        Assert.Equal(2, removed);
        Assert.Equal(3, runner.Calls.Count); // ps + 2 rm.
        Assert.Equal(["rm", "-f", "container-1"], runner.Calls[1]);
        Assert.Equal(["rm", "-f", "container-2"], runner.Calls[2]);
    }

    private sealed class RecordingRunner : IDockerProcessRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];
        public SafeProcessResult PsResult { get; set; } = new(true, 0, "", "", TimeSpan.Zero, null);

        public Task<SafeProcessResult> RunAsync(IReadOnlyList<string> dockerArgs, TimeSpan timeout, CancellationToken ct)
        {
            Calls.Add(dockerArgs);
            var result = dockerArgs[0] == "ps" ? PsResult : new SafeProcessResult(true, 0, "", "", TimeSpan.Zero, null);
            return Task.FromResult(result);
        }
    }
}
