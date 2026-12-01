using System.ComponentModel;
using System.Diagnostics;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>Verifica UNA VOLTA, all'avvio (T-061d, unico punto di composizione in <c>DependencyInjection.cs</c>), se il demone Docker e' raggiungibile: <c>docker info</c>, mai un comando di missione. Se Docker si avvia/si ferma a processo Assistant gia' in esecuzione, la scelta dell'adapter non cambia fino al riavvio — compromesso deliberato (fail-closed e deterministico per tutta la vita del processo, niente probe ripetuti a ogni comando).</summary>
public static class DockerAvailability
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    /// <summary>T-061 REVIEW2 N8 (MINORE): variabili che identificano DOVE si trova il demone (rootless, un contesto non predefinito, Docker Desktop via named pipe/TCP) — NON nella whitelist generica di <see cref="ProcessEnvironmentAllowlist"/> (che serve a git/dotnet/pnpm/..., dove non devono comparire), ma indispensabili al client 'docker' stesso: senza di esse il sondaggio qui e le esecuzioni reali di <see cref="RealDockerProcessRunner"/> vedrebbero demoni DIVERSI (o nessuno) se l'una le ha e l'altro no.</summary>
    internal static readonly string[] DockerClientEnvironmentNames = ["DOCKER_HOST", "DOCKER_CONTEXT", "DOCKER_CONFIG"];

    /// <summary>Le variabili di <see cref="DockerClientEnvironmentNames"/> presenti nell'ambiente del processo Assistant CORRENTE — stesso valore, passato sia al sondaggio sia a ogni esecuzione reale (vedi <see cref="RealDockerProcessRunner"/>), cosi' sondano/eseguono contro lo stesso demone.</summary>
    internal static IReadOnlyDictionary<string, string> DockerClientEnvironment() =>
        DockerClientEnvironmentNames
            .Select(name => (name, value: Environment.GetEnvironmentVariable(name)))
            .Where(pair => pair.value is not null)
            .ToDictionary(pair => pair.name, pair => pair.value!, StringComparer.Ordinal);

    /// <summary>T-061k (diagnosi CI verificata, run 36469593716): su <c>windows-latest</c> <c>docker info</c> RISPONDE (exit 0) ma il motore attivo e' per contenitori WINDOWS — <c>docker run</c> con un <c>--mount type=bind</c> a percorso stile Linux ('/work') fallisce con «invalid mount path» PRIMA di lanciare qualunque comando. Il PC del proprietario usa sempre Docker Desktop col motore Linux (commento di classe sopra). Quindi il sondaggio non si ferma a "il demone risponde": deve confermare anche <c>OSType=="linux"</c> (<c>docker info --format '{{.OSType}}'</c>), altrimenti fail-closed con motivo esplicito — mai un tentativo di <c>docker run</c> contro un motore che non sa montare i nostri percorsi.</summary>
    private const string RequiredOsType = "linux";

    public static bool IsAvailable(out string reason)
    {
        Process? process = null;
        try
        {
            var psi = new ProcessStartInfo("docker")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("info");
            psi.ArgumentList.Add("--format");
            psi.ArgumentList.Add("{{.OSType}}");

            // T-061 REVIEW2 N8: stesso ambiente RISTRETTO del runner reale (whitelist
            // generica + le variabili DOCKER_* esplicite sopra) — MAI l'ambiente
            // completo ereditato dal processo Assistant: un sondaggio con di piu'
            // (o di meno) di quello che il runner user davvero potrebbe dare un
            // risultato che poi le esecuzioni reali non confermano (demone raggiunto
            // qui, non raggiunto li' o viceversa).
            ProcessEnvironmentAllowlist.Apply(psi, missionHomeDirectory: null);
            foreach (var (key, value) in DockerClientEnvironment())
            {
                psi.Environment[key] = value;
            }

            process = WindowsJobLauncher.StartUncontained(psi);
            if (process is null)
            {
                reason = "impossibile avviare il client 'docker'";
                return false;
            }

            if (!process.WaitForExit((int)ProbeTimeout.TotalMilliseconds))
            {
                TryKill(process);
                reason = $"'docker info' oltre il timeout di sondaggio ({ProbeTimeout.TotalSeconds}s)";
                return false;
            }

            if (process.ExitCode != 0)
            {
                reason = "'docker info' fallito: demone non raggiungibile (dockerd assente o socket non accessibile)";
                return false;
            }

            var osType = process.StandardOutput.ReadToEnd().Trim();
            if (!string.Equals(osType, RequiredOsType, StringComparison.OrdinalIgnoreCase))
            {
                reason = $"motore Docker non Linux (OSType='{osType}'): il sandbox richiede Docker Desktop/dockerd col motore Linux (visto su windows-latest con i contenitori Windows)";
                return false;
            }

            reason = "";
            return true;
        }
        catch (Win32Exception)
        {
            reason = "eseguibile 'docker' non trovato nel PATH";
            return false;
        }
        catch (Exception ex)
        {
            reason = $"sondaggio 'docker info' fallito: {ex.Message}";
            return false;
        }
        finally
        {
            process?.Dispose();
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Migliore sforzo: gia' uscito o accesso negato dal SO.
        }
    }
}
