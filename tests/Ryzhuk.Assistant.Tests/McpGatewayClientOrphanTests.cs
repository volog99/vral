using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Mcp;
using Ryzhuk.Assistant.Core.Runtime;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// T-016, revisione del Direttore, requisito 2 BLOCCANTE ("processi orfani"): un
/// server MCP stdio che non risponde all'handshake deve essere terminato per davvero
/// (processo del sistema operativo, non solo "dimenticato" lato client) quando il
/// timeout di connessione scatta. Vero processo figlio (dotnet + FakeMcpServer
/// --hang), nessun finto: il PID reale viene ricavato dal registro (non piu' da
/// /proc, solo Linux) e verificato con Process.GetProcessById, multipiattaforma.
/// </summary>
public sealed class McpGatewayClientOrphanTests
{
    private static readonly string HangMarker = "--hang";

    [Fact]
    public async Task Server_mcp_stdio_che_non_risponde_viene_terminato_al_timeout_di_connessione()
    {
        var dll = TestBinaries.FindFakeMcpServerDll();
        var server = new McpServerDescriptor
        {
            Id = "hang-server",
            Name = "Hang",
            Transport = McpTransportKind.Stdio,
            Command = "dotnet",
            Arguments = [dll, HangMarker],
            CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
        };
        var registry = new RunningProcessRegistry();

        // dotnet is an interpreter: since MCP1FIX-A it starts in an empty launch directory, so a provider is required.
        var data = Path.Combine(Path.GetTempPath(), "rz-mcp-orphan-" + Guid.NewGuid().ToString("n"));
        var connectTask = McpGatewayClient.ConnectAsync(server, registry, TimeSpan.FromSeconds(2), CancellationToken.None, new McpLaunchDirectoryProvider(data));

        // Attende che il processo figlio sia DAVVERO registrato (quindi partito)
        // prima che scatti il timeout, cosi' la verifica finale ha un PID reale su
        // cui interrogare il sistema operativo invece di contare voci "dotnet"
        // generiche (isolamento da altri processi dotnet del sistema, prima ottenuto
        // filtrando --hang in /proc/*/cmdline).
        var startDeadline = DateTime.UtcNow.AddSeconds(2);
        while (registry.Count == 0 && DateTime.UtcNow < startDeadline)
        {
            await Task.Delay(20);
        }

        var pidsBefore = registry.Pids;
        Assert.NotEmpty(pidsBefore); // il server "--hang" di questo test non risulta partito in tempo.

        var ex = await Assert.ThrowsAsync<TimeoutException>(() => connectTask);
        Assert.Contains("timeout", ex.Message, StringComparison.OrdinalIgnoreCase);

        // Il registro non deve tenere in vita una voce per un processo gia' terminato:
        // KillChildProcessAsync deregistra sempre, anche sul percorso di errore.
        Assert.Equal(0, registry.Count);

        // La prova che conta: il processo del sistema operativo non c'e' PIU', non solo
        // che il nostro registro in memoria dice zero (potrebbe mentire per un bug di
        // contabilita' che non tocca il processo vero).
        var afterDeadline = DateTime.UtcNow.AddSeconds(5);
        bool allExited;
        do
        {
            allExited = pidsBefore.All(pid => !IsAlive(pid));
            if (allExited)
            {
                break;
            }

            await Task.Delay(100);
        } while (DateTime.UtcNow < afterDeadline);

        Assert.True(allExited, "il processo 'dotnet ... --hang' risulta ancora vivo dopo il timeout di connessione");
        TestDirectories.DeleteRecursive(data);
    }

    private static bool IsAlive(int pid)
    {
        try
        {
            return !System.Diagnostics.Process.GetProcessById(pid).HasExited;
        }
        catch (ArgumentException)
        {
            return false; // il PID non esiste piu': esattamente cio' che vogliamo.
        }
    }
}
