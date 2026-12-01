using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Mcp;

public sealed record McpToolInfo(string Name, string? Description, string InputSchemaJson);

/// <summary>Outcome of one MCP tool call. The text comes from an external server, so it is untrusted by default (MCP1a, SEC1).</summary>
public sealed record McpCallOutcome(bool Success, string? OutputExcerpt, string? Error, TrustLabel Trust = TrustLabel.Untrusted);

/// <summary>One open connection to an MCP server (seam so the registry logic is testable without a process).</summary>
public interface IMcpSession : IAsyncDisposable
{
    Task<IReadOnlyList<McpToolInfo>> ListToolsAsync(CancellationToken ct);

    Task<McpCallOutcome> CallToolAsync(string toolName, IReadOnlyDictionary<string, object?> input, CancellationToken ct);
}

/// <summary>Opens an <see cref="IMcpSession"/>; the production implementation is <see cref="McpGatewayClient"/>.</summary>
public interface IMcpConnector
{
    Task<IMcpSession> ConnectAsync(McpServerDescriptor server, RunningProcessRegistry processes, CancellationToken ct);
}

/// <param name="launchDirectory">Provides a fresh empty directory per package-launcher start (<see cref="McpLaunchDirectoryProvider.Acquire"/>); null refuses package launchers (fail closed).</param>
internal sealed class GatewayMcpConnector(McpLaunchDirectoryProvider? launchDirectory = null) : IMcpConnector
{
    public async Task<IMcpSession> ConnectAsync(McpServerDescriptor server, RunningProcessRegistry processes, CancellationToken ct) =>
        await McpGatewayClient.ConnectAsync(server, processes, timeout: null, ct, launchDirectory).ConfigureAwait(false);
}

/// <summary>
/// MCP Gateway (T-016, requisito 4): un client per server, SDK ufficiale C#
/// (NuGet ModelContextProtocol). Stdio (comando + argomenti) e HTTP/SSE (URL), come
/// da RFC-008 §3.1 ("MCP Gateway (SDK ufficiale C#, NuGet ModelContextProtocol)").
///
/// Revisione del Direttore (BLOCCANTE, requisito 2 — "processi orfani"): per stdio
/// NON deleghiamo l'avvio/la terminazione del processo figlio a
/// <see cref="StdioClientTransport"/> dell'SDK ufficiale, che non lo espone e non lo
/// termina in modo affidabile alla dispose (bug noti upstream,
/// modelcontextprotocol/csharp-sdk #1836/#1894). Avviamo il processo noi stessi
/// (ProcessStartInfo/Process.Start) e ne incapsuliamo gli stream in
/// <see cref="StreamClientTransport"/> (pubblico nell'SDK, stesso ruolo di
/// StdioClientTransport ma sopra stream arbitrari): questo ci da controllo diretto
/// sul processo, che registriamo in <see cref="RunningProcessRegistry"/> cosi'
/// emergency_stop e POST /stop possono terminarlo anche a meta' di una chiamata.
/// Connect/list/call hanno ciascuno un proprio timeout (default 30s, configurabile
/// via RYZHUK_ASSISTANT_MCP_TIMEOUT_SECONDS): su timeout o errore il processo figlio
/// viene comunque terminato, in un try/finally fuori dall'eventuale await using del
/// chiamante.
/// </summary>
public sealed class McpGatewayClient : IMcpSession
{
    public static TimeSpan DefaultTimeout
    {
        get
        {
            var raw = Environment.GetEnvironmentVariable("RYZHUK_ASSISTANT_MCP_TIMEOUT_SECONDS");
            return double.TryParse(raw, out var seconds) && seconds > 0
                ? TimeSpan.FromSeconds(seconds)
                : TimeSpan.FromSeconds(30);
        }
    }

    private readonly TimeSpan _timeout;
    private readonly RunningProcessRegistry? _processes;
    private McpLaunchDirectoryProvider? _launchDirectory;
    private string? _launchPath;
    private WindowsProcessJob? _job;
    private McpClient? _client;
    private Process? _process;
    private LaunchedProcess? _launched;
    private string? _processRegistrationId;

    private McpGatewayClient(TimeSpan timeout, RunningProcessRegistry? processes)
    {
        _timeout = timeout;
        _processes = processes;
    }

    public static Task<McpGatewayClient> ConnectAsync(McpServerDescriptor server, CancellationToken ct) =>
        ConnectAsync(server, processes: null, timeout: null, ct);

    public static async Task<McpGatewayClient> ConnectAsync(McpServerDescriptor server, RunningProcessRegistry? processes, TimeSpan? timeout, CancellationToken ct, McpLaunchDirectoryProvider? launchDirectory = null)
    {
        var gateway = new McpGatewayClient(timeout ?? DefaultTimeout, processes) { _launchDirectory = launchDirectory };
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(gateway._timeout);

        try
        {
            IClientTransport transport = server.Transport switch
            {
                McpTransportKind.Stdio => gateway.CreateSelfManagedStdioTransport(server),
                McpTransportKind.Http => new HttpClientTransport(new HttpClientTransportOptions
                {
                    Endpoint = new Uri(server.Url ?? throw new InvalidOperationException("url obbligatorio per un server http")),
                    Name = server.Name,
                }),
                _ => throw new NotSupportedException($"trasporto non supportato: {server.Transport}"),
            };

            gateway._client = await McpClient.CreateAsync(
                transport,
                new McpClientOptions { ClientInfo = new Implementation { Name = "ryzhuk-assistant", Version = "1.0" } },
                NullLoggerFactory.Instance,
                timeoutCts.Token).ConfigureAwait(false);
            return gateway;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await gateway.KillChildProcessAsync().ConfigureAwait(false);
            throw new TimeoutException($"timeout MCP ({gateway._timeout.TotalSeconds}s) durante la connessione al server '{server.Id}'");
        }
        catch
        {
            // Fallito prima che l'oggetto raggiunga l'await using del chiamante: il
            // processo, se avviato, va terminato comunque qui.
            await gateway.KillChildProcessAsync().ConfigureAwait(false);
            throw;
        }
    }

    private IClientTransport CreateSelfManagedStdioTransport(McpServerDescriptor server)
    {
        var psi = BuildStartInfo(server, _launchDirectory, out _launchPath);
        return CreateTransport(server, psi);
    }

    internal static ProcessStartInfo BuildStartInfo(McpServerDescriptor server, McpLaunchDirectoryProvider? launchDirectory, out string? launchPath)
    {
        var command = server.Command ?? throw new InvalidOperationException("command obbligatorio per un server stdio");
        var psi = new ProcessStartInfo(command)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in server.Arguments ?? [])
        {
            psi.ArgumentList.Add(arg);
        }

        launchPath = ApplyWorkingDirectory(psi, server, launchDirectory);

        // MCP1FIX-A MED-3: the child never inherits the host environment (tokens, DATABASE_URL, SSH_AUTH_SOCK...): the process allowlist applies and HOME/USERPROFILE
        // point to the launch directory (a native server without one has no HOME at all, never the real one).
        ProcessEnvironmentAllowlist.Apply(psi, launchPath);
        return psi;
    }

    private IClientTransport CreateTransport(McpServerDescriptor server, ProcessStartInfo psi)
    {
        // Stesso trattamento di shell.run: i server MCP lanciati via npx/uvx/cmd
        // generano nipoti (node, python) che su Windows sopravvivrebbero alla sola
        // terminazione del processo diretto. Su Windows il figlio nasce sospeso, entra nel
        // Job Object e solo dopo viene ripreso (SECFIX-JOB1): nessun nipote nasce fuori dal job;
        // un'assegnazione fallita termina il figlio mai ripreso e solleva (fail closed).
        _launched = WindowsJobLauncher.Start(psi);
        _process = _launched.Process;
        _job = _launched.Job;
        _processRegistrationId = _processes?.Register(_process, "mcp:" + server.Id, _job);

        return new StreamClientTransport(
            serverInput: _launched.StandardInput!.BaseStream,
            serverOutput: _launched.StandardOutput!.BaseStream,
            NullLoggerFactory.Instance);
    }

    /// <summary>
    /// MCP1AFIX11/12 + MCP1FIX-A: a package launcher or an interpreter (decided by the launch policy's own launcher name) starts in a FRESH empty directory of its own, never in the host cwd
    /// where it would read a project .npmrc, nuget.config, uv.toml or node_modules/.bin. A native server keeps the working directory: its relative
    /// script arguments are pinned against it. Returns the directory to release after the process tree exits (null when none was needed);
    /// throws <see cref="McpLaunchDirectoryException"/> (fail closed) when no directory can be created.
    /// </summary>
    internal static string? ApplyWorkingDirectory(ProcessStartInfo psi, McpServerDescriptor server, McpLaunchDirectoryProvider? launchDirectory)
    {
        if (!McpServerPin.UsesEmptyLaunchDirectory(server.Command))
        {
            return null;
        }

        var directory = (launchDirectory ?? throw new McpLaunchDirectoryException("no MCP launch directory is configured: a package launcher or interpreter is not started in the host cwd")).Acquire();
        psi.WorkingDirectory = directory;

        // MCP1FIX-A: the pin resolved relative script arguments against the host cwd; the process no longer starts there, so the same absolute path is handed over.
        // MCP1FIX2 LOW-1: only an interpreter's code argument; an npx/uvx/dnx spec that matches a file in the host cwd stays a registry spec.
        for (var i = 0; i < psi.ArgumentList.Count && !McpServerPin.IsPackageLauncher(server.Command); i++)
        {
            var argument = psi.ArgumentList[i];
            try
            {
                if (!Path.IsPathRooted(argument) && !argument.StartsWith('-') && File.Exists(Path.GetFullPath(argument)))
                {
                    psi.ArgumentList[i] = Path.GetFullPath(argument);
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // Not a path: left as is.
            }
        }

        return directory;
    }

    // The process tree has exited (or never started): the per-launch directory goes with it. Best effort, never throws.
    private void ReleaseLaunchDirectory()
    {
        var path = _launchPath;
        _launchPath = null;
        if (path is not null)
        {
            _launchDirectory?.Release(path);
        }
    }

    public async Task<IReadOnlyList<McpToolInfo>> ListToolsAsync(CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_timeout);
        try
        {
            var tools = await _client!.ListToolsAsync(cancellationToken: timeoutCts.Token).ConfigureAwait(false);
            return tools.Select(t => new McpToolInfo(t.Name, t.Description, t.JsonSchema.GetRawText())).ToList();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await KillChildProcessAsync().ConfigureAwait(false);
            throw new TimeoutException($"timeout MCP ({_timeout.TotalSeconds}s) durante list_tools");
        }
    }

    public async Task<McpCallOutcome> CallToolAsync(string toolName, IReadOnlyDictionary<string, object?> input, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_timeout);
        try
        {
            var result = await _client!.CallToolAsync(toolName, input, cancellationToken: timeoutCts.Token).ConfigureAwait(false);
            var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(c => c.Text));
            return new McpCallOutcome(result.IsError != true, text, result.IsError == true ? text : null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await KillChildProcessAsync().ConfigureAwait(false);
            return new McpCallOutcome(false, null, $"timeout MCP ({_timeout.TotalSeconds}s) durante la chiamata al tool '{toolName}'");
        }
        catch (Exception ex)
        {
            return new McpCallOutcome(false, null, ex.Message);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_client is IAsyncDisposable disposable)
            {
                await disposable.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            // Fuori dall'await using del chiamante (revisione requisito 2): il processo
            // figlio va terminato comunque, anche se la dispose del client MCP fallisce
            // o si blocca. Non ci affidiamo alla dispose dell'SDK per questo.
            await KillChildProcessAsync().ConfigureAwait(false);
        }
    }

    private async Task KillChildProcessAsync()
    {
        if (_process is null)
        {
            ReleaseLaunchDirectory();
            return;
        }

        try
        {
            WindowsProcessJob.KillTreeAndWait(_process, _job, TimeSpan.FromSeconds(5));
            await _process.WaitForExitAsync().ConfigureAwait(false);
        }
        catch
        {
            // Migliore sforzo: gia' uscito o accesso negato dal SO.
        }
        finally
        {
            if (_processRegistrationId is not null)
            {
                // Dispone anche il Job Object (RunningProcessRegistry.Unregister).
                _processes?.Unregister(_processRegistrationId);
                _processRegistrationId = null;
            }
            else
            {
                _job?.Dispose();
            }

            _job = null;

            _launched?.Dispose();
            _launched = null;
            _process.Dispose();
            _process = null;
            ReleaseLaunchDirectory();
        }
    }
}
