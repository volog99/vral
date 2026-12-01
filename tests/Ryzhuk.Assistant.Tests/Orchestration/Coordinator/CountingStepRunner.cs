using Ryzhuk.Assistant.Core.Orchestration.Coordinator;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>Deterministic <see cref="ICoordinatorStepRunner"/>: counts RunAsync calls and returns a scripted outcome, throws, or waits on a gate.</summary>
internal sealed class CountingStepRunner : ICoordinatorStepRunner
{
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public List<CoordinatorStepRequest> Requests { get; } = [];

    public StepOutcome Outcome { get; set; } = Ok();

    public Exception? Throw { get; set; }

    /// <summary>Runs inside RunAsync before the outcome returns (a step that takes time: the test clock moves here).</summary>
    public Action? OnRun { get; set; }

    /// <summary>When set, RunAsync signals <see cref="Entered"/> and waits until this completes.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public static StepOutcome Ok(string evt = "step_succeeded", string? runRef = null, long? cents = 12, string reason = "ok") =>
        new(evt, runRef, "exec-1", "family", "model", cents, 0, 0, reason);

    public async Task<StepOutcome> RunAsync(CoordinatorStepRequest request, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        lock (Requests)
        {
            Requests.Add(request);
        }

        Entered.TrySetResult();
        OnRun?.Invoke();
        if (Gate is { } gate)
        {
            await gate.Task.ConfigureAwait(false);
        }

        if (Throw is { } ex)
        {
            throw ex;
        }

        return Outcome;
    }

    private int _queryCalls;
    private int _resultCalls;

    public int QueryCalls => Volatile.Read(ref _queryCalls);

    public int ResultCalls => Volatile.Read(ref _resultCalls);

    /// <summary>What <see cref="QueryAsync"/> returns (null = the call is unknown).</summary>
    public StepOutcome? QueryOutcome { get; set; }

    /// <summary>Scripted answers of <see cref="ResultAsync"/>, one per call; an empty queue answers null (still pending).</summary>
    public Queue<StepOutcome?> ResultOutcomes { get; } = new();

    /// <summary>When set, <see cref="QueryAsync"/> throws it (after counting the call).</summary>
    public Exception? QueryThrow { get; set; }

    /// <summary>When set, <see cref="ResultAsync"/> throws it (after counting the call).</summary>
    public Exception? ResultThrow { get; set; }

    public Task<StepOutcome?> QueryAsync(string idemKey, CancellationToken ct)
    {
        Interlocked.Increment(ref _queryCalls);
        if (QueryThrow is { } queryEx)
        {
            throw queryEx;
        }

        return Task.FromResult(QueryOutcome);
    }

    /// <summary>Runs inside <see cref="ResultAsync"/> before it answers: lets a test change the store while the reconciler waits for the answer.</summary>
    public Action? ResultHook { get; set; }

    public Task<StepOutcome?> ResultAsync(string runRef, CancellationToken ct)
    {
        Interlocked.Increment(ref _resultCalls);
        ResultHook?.Invoke();
        if (ResultThrow is { } resultEx)
        {
            throw resultEx;
        }

        return Task.FromResult(ResultOutcomes.Count > 0 ? ResultOutcomes.Dequeue() : null);
    }
}
