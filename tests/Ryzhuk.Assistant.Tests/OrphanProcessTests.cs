using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// T-016, revisione del Direttore, requisito 2 BLOCCANTE ("processi orfani"): un
/// shell.run in corso non deve sopravvivere a emergency_stop, ne' al proprio timeout.
/// Processo reale (System.Diagnostics.Process, "sleep"), verificato leggendo lo stato
/// del sistema operativo tramite Process.GetProcessById sul PID (multipiattaforma),
/// non solo il registro interno.
/// </summary>
public sealed class OrphanProcessTests : IAsyncLifetime
{
    private string _dataRoot = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-orphan-" + Guid.NewGuid().ToString("n"));
        _app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await _app.StartAsync();

        var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        _token = _app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        _client = new HttpClient { BaseAddress = new Uri(addresses.First()) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }

    private HttpRequestMessage OwnerJson(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, "/v1/assistant" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: RyzhukJson.Options);
        }

        return request;
    }

    [SkippableFact]
    public async Task Emergency_stop_durante_shell_run_termina_il_processo_e_svuota_il_registro()
    {
        TestTools.Require("sleep");
        var processes = _app.Services.GetRequiredService<RunningProcessRegistry>();
        var (own, runTask) = await StartShellSleepAsync(processes);

        await StopAndAssertOwnGoneAsync(runTask, processes, own);
    }

    [SkippableFact]
    public async Task Un_processo_estraneo_non_avviato_da_questa_esecuzione_non_e_nel_registro_e_sopravvive_a_emergency_stop()
    {
        // Sta per il testhost di un altro gate che gira nello stesso momento: non e' stato avviato da questa esecuzione
        // (altro padre, altra ora di avvio), quindi ne' il registro ne' l'esito del test devono riguardarlo.
        TestTools.Require("sleep");
        using var foreign = StartForeignSleep();
        try
        {
            var foreignIdentity = ProcessIdentity.Capture(foreign.Id);
            Assert.NotNull(foreignIdentity.StartTimeUtc);

            var processes = _app.Services.GetRequiredService<RunningProcessRegistry>();
            var (own, runTask) = await StartShellSleepAsync(processes);
            Assert.DoesNotContain(foreign.Id, processes.Pids);

            await StopAndAssertOwnGoneAsync(runTask, processes, own);

            // L'esito dipende solo dai processi di questa esecuzione: quello estraneo non e' stato toccato.
            Assert.True(IsSameProcessAlive(foreignIdentity), "emergency_stop ha terminato un processo che non aveva avviato");
        }
        finally
        {
            KillForeign(foreign);
        }
    }

    [SkippableFact]
    public void Identita_del_processo_richiede_pid_e_ora_di_avvio_uguali_un_pid_riusato_non_e_il_nostro()
    {
        TestTools.Require("sleep");
        using var foreign = StartForeignSleep();
        try
        {
            var real = ProcessIdentity.Capture(foreign.Id);
            Assert.True(IsSameProcessAlive(real));

            // Stesso pid, altra ora di avvio = pid riusato da un altro processo: non e' il processo che avevamo registrato.
            Assert.False(IsSameProcessAlive(real with { StartTimeUtc = real.StartTimeUtc!.Value.AddMinutes(-5) }));
            // Pid inesistente (o gia' uscito) = non vivo.
            Assert.False(IsSameProcessAlive(new ProcessIdentity(int.MaxValue - 1, null)));
        }
        finally
        {
            KillForeign(foreign);
        }
    }

    private async Task<(IReadOnlyList<ProcessIdentity> Own, Task<HttpResponseMessage> RunTask)> StartShellSleepAsync(RunningProcessRegistry processes)
    {
        await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/tools/shell.run", new ToolPatchRequest { State = PermissionToggle.On }));

        var runTask = _client.SendAsync(OwnerJson(HttpMethod.Post, "/tool-calls", new ToolCallRequest
        {
            ToolId = "shell.run",
            Input = new Dictionary<string, object?> { ["command"] = "sleep", ["args"] = new[] { "60" }, ["working_directory"] = "." },
        }));

        await WaitForAsync(() => processes.Count > 0, TimeSpan.FromSeconds(5), "il processo shell.run avviato non risulta nel registro entro 5s");

        var own = processes.Pids.Select(ProcessIdentity.Capture).ToList();
        Assert.NotEmpty(own); // il nostro "sleep 60" e' davvero partito.
        return (own, runTask);
    }

    private async Task StopAndAssertOwnGoneAsync(Task<HttpResponseMessage> runTask, RunningProcessRegistry processes, IReadOnlyList<ProcessIdentity> own)
    {
        var emergencyStop = await _client.SendAsync(OwnerJson(HttpMethod.Patch, "/config", new ConfigPatch { AutonomyMode = AutonomyMode.EmergencyStop }));
        Assert.Equal(System.Net.HttpStatusCode.OK, emergencyStop.StatusCode);

        var runResponse = await runTask;
        Assert.Equal(System.Net.HttpStatusCode.OK, runResponse.StatusCode);
        var runBody = await runResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(runBody.GetProperty("result").GetProperty("success").GetBoolean());

        // Nessuna voce dimenticata nel registro...
        Assert.Equal(0, processes.Count);
        // ...e il processo del sistema operativo non c'e' piu' per davvero.
        await WaitForAsync(() => own.All(identity => !IsSameProcessAlive(identity)), TimeSpan.FromSeconds(5),
            "il processo 'sleep 60' risulta ancora vivo dopo emergency_stop");
    }

    private static Process StartForeignSleep()
    {
        var info = new ProcessStartInfo("sleep") { UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add("60");
        return Process.Start(info) ?? throw new InvalidOperationException("sleep non e' partito");
    }

    private static void KillForeign(Process foreign)
    {
        try
        {
            if (!foreign.HasExited)
            {
                foreign.Kill(entireProcessTree: true); // lo abbiamo avviato noi, in questo test.
                foreign.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException)
        {
            // gia' uscito.
        }
    }

    /// <summary>Pid e ora di avvio: un pid da solo puo' essere riusato da un altro processo (un altro gate, un altro testhost).</summary>
    private readonly record struct ProcessIdentity(int Pid, DateTime? StartTimeUtc)
    {
        public static ProcessIdentity Capture(int pid)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                return new ProcessIdentity(pid, process.StartTime.ToUniversalTime());
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return new ProcessIdentity(pid, null); // gia' uscito o non leggibile.
            }
        }
    }

    private static bool IsSameProcessAlive(ProcessIdentity identity)
    {
        try
        {
            using var process = Process.GetProcessById(identity.Pid);
            if (process.HasExited)
            {
                return false;
            }

            // Stessa ora di avvio = lo stesso processo; se non e' leggibile non si puo' provare l'identita' e vale il solo pid.
            return identity.StartTimeUtc is null || process.StartTime.ToUniversalTime() == identity.StartTimeUtc;
        }
        catch (ArgumentException)
        {
            return false; // il PID non esiste piu': esattamente cio' che vogliamo.
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false; // uscito nel frattempo o non piu' leggibile: non e' piu' il nostro processo vivo.
        }
    }

    private static async Task WaitForAsync(Func<bool> condition, TimeSpan timeout, string failureMessage)
    {
        var deadline = DateTime.UtcNow.Add(timeout);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.True(condition(), failureMessage);
    }
}
