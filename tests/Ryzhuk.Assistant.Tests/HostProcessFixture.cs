using System.Diagnostics;
using System.Text;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Shared launcher for the real production binary (`dotnet Ryzhuk.Assistant.Host.dll serve`) in a
/// separate process. Test classes that use it open a real socket and a child process, so they must
/// carry <c>[Trait("Category", "Slow")]</c> (excluded from `verify.ps1 -Stage fast`).
/// The child never sees the owner's data: data dir, port (0 = ephemeral) and missions dir are
/// always temp values set on the child's environment.
/// </summary>
public sealed class HostProcessFixture : IAsyncDisposable
{
    private const int StartupTailLines = 40;
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(20);

    private readonly Process _server;

    private HostProcessFixture(string dataRoot, Process server, int port, string token)
    {
        DataRoot = dataRoot;
        _server = server;
        Port = port;
        Token = token;
    }

    public string DataRoot { get; }

    public int Port { get; }

    public string Token { get; }

    public Uri BaseAddress => new($"http://127.0.0.1:{Port}");

    /// <summary>Starts the host on an ephemeral port in a fresh temp data dir and waits until it logs its listening address.</summary>
    public static async Task<HostProcessFixture> StartAsync(string dataRootPrefix)
    {
        var dataRoot = Path.Combine(Path.GetTempPath(), dataRootPrefix + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dataRoot);

        // Create the token BEFORE starting the child so we know it without scraping logs: same file, same dataRoot.
        var token = new OwnerTokenStore(new AssistantDataPaths(dataRoot)).EnsureToken();

        var psi = new ProcessStartInfo("dotnet", $"\"{FindHostDll()}\" serve")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.Environment["RYZHUK_ASSISTANT_DATA"] = dataRoot;
        psi.Environment["RYZHUK_ASSISTANT_PORT"] = "0";
        // Never inherit the owner's missions dir: the host reconciles orphan clones at startup.
        psi.Environment["RYZHUK_ASSISTANT_MISSIONS_DIR"] = Path.Combine(dataRoot, "missions");

        var server = Process.Start(psi) ?? throw new InvalidOperationException("impossibile avviare il processo del servizio");

        var portFound = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tail = new System.Collections.Concurrent.ConcurrentQueue<string>();
        void Remember(string? line)
        {
            if (line is null)
            {
                return;
            }

            tail.Enqueue(line);
            while (tail.Count > StartupTailLines && tail.TryDequeue(out _))
            {
            }
        }

        server.ErrorDataReceived += (_, e) => Remember(e.Data);
        server.OutputDataReceived += (_, e) =>
        {
            Remember(e.Data);
            if (e.Data is { } line && line.Contains("Now listening on: http://127.0.0.1:", StringComparison.Ordinal))
            {
                var portText = line[(line.LastIndexOf(':') + 1)..].Trim();
                if (int.TryParse(portText, out var parsedPort))
                {
                    portFound.TrySetResult(parsedPort);
                }
            }
        };
        server.BeginOutputReadLine();
        server.BeginErrorReadLine();

        var fixture = new HostProcessFixture(dataRoot, server, 0, token);
        try
        {
            // A child that died at startup must not look like a slow start: wait for the port OR the exit, and name what happened.
            var exited = server.WaitForExitAsync();
            var winner = await Task.WhenAny(portFound.Task, exited, Task.Delay(StartupTimeout));
            if (winner != portFound.Task)
            {
                var state = server.HasExited ? "exited with code " + server.ExitCode : "still running, no listening line within " + StartupTimeout.TotalSeconds + " s";
                var output = string.Join('\n', tail).Replace(token, "[token]", StringComparison.Ordinal);
                throw new TimeoutException("the host process did not announce its port: " + state + "; last output:\n" + output);
            }

            return new HostProcessFixture(dataRoot, server, await portFound.Task, token);
        }
        catch
        {
            // Startup failed: do not leak the child process or the temp dir.
            await fixture.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_server.HasExited)
            {
                _server.Kill(entireProcessTree: true);
                await _server.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
        catch
        {
            // best-effort: the temp directory is still cleaned up below.
        }
        finally
        {
            _server.Dispose();
        }

        // Best-effort: on the startup-failure path this runs inside a catch, and an IOException (file still locked by the
        // dying child) must not replace the real startup error that is about to be rethrown.
        try
        {
            if (Directory.Exists(DataRoot))
            {
                TestDirectories.DeleteRecursive(DataRoot);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Reads the stream as chunks arrive until the needle appears or the timeout expires.</summary>
    public static async Task<string> ReadUntilAsync(Stream stream, string needle, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var buffer = new byte[4096];
        var text = new StringBuilder();

        while (!text.ToString().Contains(needle, StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(buffer, cts.Token);
            if (read == 0)
            {
                throw new IOException("lo stream SSE si e' chiuso prima di ricevere l'evento atteso");
            }

            text.Append(Encoding.UTF8.GetString(buffer, 0, read));
        }

        return text.ToString();
    }

    /// <summary>Finds Ryzhuk.Assistant.Host.dll next to this test assembly (same Configuration/TFM), walking up to the repository root.</summary>
    private static string FindHostDll()
    {
        var testBinDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var tfm = Path.GetFileName(testBinDir);
        var configuration = Path.GetFileName(Path.GetDirectoryName(testBinDir)!);

        var repoRoot = testBinDir;
        while (repoRoot is not null && !File.Exists(Path.Combine(repoRoot, "Ryzhuk.Assistant.sln")))
        {
            repoRoot = Path.GetDirectoryName(repoRoot);
        }

        if (repoRoot is null)
        {
            throw new InvalidOperationException("Ryzhuk.Assistant.sln non trovato risalendo da " + testBinDir);
        }

        var dll = Path.Combine(repoRoot, "src", "Ryzhuk.Assistant.Host", "bin", configuration, tfm, "Ryzhuk.Assistant.Host.dll");
        if (!File.Exists(dll))
        {
            throw new FileNotFoundException("Ryzhuk.Assistant.Host.dll non trovato (build il progetto Host prima dei test)", dll);
        }

        return dll;
    }
}
