namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>
/// Adapter fail-closed di <see cref="IExecutionSandbox"/> (T-061d, ADR-113): usato
/// quando Docker non e' disponibile sulla macchina che esegue l'Assistant — MAI un
/// tentativo di eseguire il comando comunque (fuori sandbox, sull'host). Nessun
/// <c>docker</c> viene mai invocato da questa classe: e' scelta all'avvio, nell'unico
/// punto di composizione (<c>DependencyInjection.cs</c>), quando <see
/// cref="DockerAvailability.IsAvailable"/> e' <c>false</c>.
/// </summary>
public sealed class DeniedSandbox : IExecutionSandbox
{
    private readonly string _reason;

    public DeniedSandbox(string reason) => _reason = reason;

    public Task<SandboxExecutionResult> RunAsync(SandboxExecutionRequest request, CancellationToken ct) =>
        Task.FromResult(new SandboxExecutionResult(
            Started: false,
            ExitCode: null,
            Stdout: "",
            Stderr: "",
            Duration: TimeSpan.Zero,
            Error: $"sandbox container non disponibile, comando negato (fail-closed): {_reason}",
            DockerArgs: []));
}
