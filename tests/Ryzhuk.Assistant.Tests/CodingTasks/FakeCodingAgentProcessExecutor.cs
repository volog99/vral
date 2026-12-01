using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>Everything the runner handed to the (fake) process executor for one launch.</summary>
public sealed record FakeExecutorCall(
    string Executable,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    TimeSpan Timeout,
    int MaxOutputCharacters,
    string UserHomeDirectory,
    string? StandardInput,
    IReadOnlyDictionary<string, string>? ExtraEnvironment,
    bool RequireJob);

/// <summary>
/// Deterministic stand-in for the Job-Object process host. It never starts a process: it records the launch and runs a
/// test-supplied <see cref="Behavior"/> that may sleep, write into the working directory (the isolated clone), write
/// anywhere else (to simulate a hostile agent), and return any stdout / exit code / error.
/// </summary>
public sealed class FakeCodingAgentProcessExecutor : ICodingAgentProcessExecutor
{
    /// <summary>A well-formed Claude Code <c>--output-format json</c> result.</summary>
    public const string SuccessStdout =
        """{"type":"result","subtype":"success","is_error":false,"result":"done","total_cost_usd":0.01,"num_turns":2,"duration_ms":1500,"usage":{"input_tokens":10,"output_tokens":5}}""";

    private readonly object _gate = new();
    private readonly List<FakeExecutorCall> _calls = [];
    private readonly TaskCompletionSource _firstCall = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Runs inside <see cref="RunAsync"/>; the default succeeds with <see cref="SuccessStdout"/> and changes nothing.</summary>
    public Func<FakeExecutorCall, CancellationToken, Task<SafeProcessResult>> Behavior { get; set; } =
        (_, _) => Task.FromResult(Success());

    public IReadOnlyList<FakeExecutorCall> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>Completes once the first launch has been recorded (the behavior is then running).</summary>
    public Task WaitUntilCalledAsync() => _firstCall.Task.WaitAsync(WaitTimeout);

    /// <summary>
    /// Upper bound for every "wait until X happens" in the coding-task tests. All of them are event-driven (a transition of the
    /// task store, the first executor call), so X normally happens within milliseconds; this bound is only reached when something
    /// is really broken and must then fail quickly with a diagnostic (the waits that know the task also fail at once when it settles
    /// in a status that can never lead to X). Never use it for "X must NOT happen" windows.
    /// </summary>
    public static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    public static SafeProcessResult Success(string stdout = SuccessStdout) =>
        new(Started: true, ExitCode: 0, Stdout: stdout, Stderr: "", Duration: TimeSpan.FromSeconds(1), Error: null);

    public static SafeProcessResult Cancelled() =>
        new(Started: true, ExitCode: null, Stdout: "", Stderr: "", Duration: TimeSpan.FromMilliseconds(5), Error: "annullato");

    public static SafeProcessResult TimedOut() =>
        new(Started: true, ExitCode: null, Stdout: "", Stderr: "", Duration: TimeSpan.FromMinutes(10), Error: "timeout (600s)");

    /// <summary>Blocks until the token trips, then reports the cancellation the way the real host does.</summary>
    public static async Task<SafeProcessResult> BlockUntilCancelledAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        return Cancelled();
    }

    public Task<SafeProcessResult> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        int maxOutputCharacters,
        string userHomeDirectory,
        string? standardInput = null,
        IReadOnlyDictionary<string, string>? extraEnvironment = null,
        bool requireJob = false)
    {
        var call = new FakeExecutorCall(
            executable, [.. arguments], workingDirectory, timeout, maxOutputCharacters, userHomeDirectory, standardInput, extraEnvironment, requireJob);
        lock (_gate)
        {
            _calls.Add(call);
        }

        _firstCall.TrySetResult();
        return Behavior(call, cancellationToken);
    }
}
