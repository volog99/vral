using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>Coda delle missioni: nessuna richiesta di esecuzione persa (diagnosi T-061l).</summary>
public sealed class SqliteMissionQueueTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-queue-" + Guid.NewGuid().ToString("n"));

    public SqliteMissionQueueTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    [Fact]
    public async Task Riaccodare_mentre_il_worker_la_esegue_la_rimette_in_coda_alla_conferma()
    {
        var queue = new SqliteMissionQueue(new AssistantDataPaths(_dataRoot));
        await queue.EnqueueAsync("mission-a", CancellationToken.None);
        var leased = await queue.DequeueAsync(CancellationToken.None);
        Assert.Equal("mission-a", leased!.MissionId);

        // /resume arriva mentre il turno e' ancora in carico al worker
        await queue.EnqueueAsync("mission-a", CancellationToken.None);
        Assert.Null(await queue.DequeueAsync(CancellationToken.None)); // mai due esecuzioni insieme

        await queue.CompleteAsync("mission-a", CancellationToken.None);
        var again = await queue.DequeueAsync(CancellationToken.None);
        Assert.NotNull(again); // la richiesta non e' andata persa
        Assert.Equal("mission-a", again!.MissionId);

        await queue.CompleteAsync("mission-a", CancellationToken.None);
        Assert.Null(await queue.DequeueAsync(CancellationToken.None)); // e poi la riga sparisce
    }

    [Fact]
    public async Task Accodare_due_volte_prima_del_prelievo_esegue_una_volta_sola()
    {
        var queue = new SqliteMissionQueue(new AssistantDataPaths(_dataRoot));
        await queue.EnqueueAsync("mission-b", CancellationToken.None);
        await queue.EnqueueAsync("mission-b", CancellationToken.None);
        Assert.NotNull(await queue.DequeueAsync(CancellationToken.None));
        await queue.CompleteAsync("mission-b", CancellationToken.None);
        Assert.Null(await queue.DequeueAsync(CancellationToken.None));
    }
}
