using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Backup;
using Ryzhuk.Assistant.Core.Health;
using Ryzhuk.Assistant.Core.Infrastructure;
using Ryzhuk.Assistant.Core.Install;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;

// TASK033FIXB: Velopack install/update hooks run (and may exit) before anything else; a no-op when not launched by Velopack.
// Auto-apply is OFF: a package left in Velopack's folder must never be applied at startup, past the stop gate and the audit.
Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();

// Ryzhuk.Assistant.Host e' il processo (contratto T-013): comando di default `serve`
// (avvia il servizio HTTP), `--check` invariato (avvio a vuoto, nessun servizio),
// `token rotate` (rigenera il token del proprietario e lo stampa una sola volta).
if (args.Contains("--check", StringComparer.OrdinalIgnoreCase))
{
    Console.WriteLine("Ryzhuk Assistant host ready");
    return 0;
}

if (args.Length > 0 && string.Equals(args[0], "infra", StringComparison.OrdinalIgnoreCase)
    && args.Length > 1 && string.Equals(args[1], "preflight", StringComparison.OrdinalIgnoreCase))
{
    var paths = new AssistantDataPaths();
    return await InfrastructurePreflightCli.RunAsync(paths);
}

if (args.Length > 1 && string.Equals(args[0], "infra", StringComparison.OrdinalIgnoreCase)
    && string.Equals(args[1], "credential", StringComparison.OrdinalIgnoreCase))
{
    var paths = new AssistantDataPaths();
    return InfrastructureCredentialCli.Run(args.Skip(1).ToArray(), paths);
}

if (args.Length > 0 && string.Equals(args[0], "token", StringComparison.OrdinalIgnoreCase))
{
    if (args.Length > 1 && string.Equals(args[1], "rotate", StringComparison.OrdinalIgnoreCase))
    {
        var paths = new AssistantDataPaths();
        var store = new OwnerTokenStore(paths);
        var fresh = store.Rotate();
        Console.WriteLine("Nuovo token del proprietario (mostrato una sola volta, conservalo altrove):");
        Console.WriteLine(fresh);
        return 0;
    }

    Console.Error.WriteLine("Uso: Ryzhuk.Assistant.Host token rotate");
    return 1;
}

// `doctor [--json]`: read-only health report. No HTTP service, no token creation, no state change except a temp probe file.
if (args.Length > 0 && string.Equals(args[0], "doctor", StringComparison.OrdinalIgnoreCase))
{
    Console.OutputEncoding = new System.Text.UTF8Encoding(false);
    return await HealthCli.RunAsync(
        args.Skip(1).ToArray(),
        Console.Out,
        Console.Error,
        HealthDoctorOptions.ForCli(
            AssistantDataPaths.ResolveRootDirectory(),
            AssistantApiHost.ResolvePort(),
            Environment.GetEnvironmentVariable("RYZHUK_ASSISTANT_PORT")));
}

// `backup create|verify|restore`: encrypted backup of the data directory (TASK-032a). The passphrase comes from the environment or a prompt, never from arguments.
if (args.Length > 0 && string.Equals(args[0], "backup", StringComparison.OrdinalIgnoreCase))
{
    Console.OutputEncoding = new System.Text.UTF8Encoding(false);
    return BackupCli.Run(
        args.Skip(1).ToArray(),
        Console.Out,
        Console.Error,
        AssistantDataPaths.ResolveRootDirectory(),
        Environment.GetEnvironmentVariable,
        BackupCli.PromptOnConsole);
}

// Default: serve.
// TASK033FIXB: the real applier replaces the empty one; its only source is the verified staging folder.
await using var app = AssistantApiHost.Build(args, configureServices: services => services.Replace(ServiceDescriptor.Singleton<IUpdateApplier>(sp =>
    new VelopackUpdateApplier(sp.GetRequiredService<AssistantDataPaths>().UpdateStagingDirectory, new Ryzhuk.Assistant.Host.VelopackUpdater(sp.GetRequiredService<IHostApplicationLifetime>())))));
await app.RunAsync();
return 0;
