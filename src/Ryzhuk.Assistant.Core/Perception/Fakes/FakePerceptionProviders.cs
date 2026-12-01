namespace Ryzhuk.Assistant.Core.Perception.Fakes;

// Scripted providers for tests and for the default host registration: they never touch the operating system.

/// <summary>Process provider that returns a scripted list.</summary>
public sealed class FakeProcessProvider : IProcessProvider
{
    private int _calls;

    public int CallCount => Volatile.Read(ref _calls);

    public IReadOnlyList<ProcessEntry> Items { get; set; } = [];

    /// <summary>When set, the call throws it.</summary>
    public Exception? Failure { get; set; }

    /// <summary>When set, the call stays in flight until it completes (or the call is cancelled).</summary>
    public Task? Gate { get; set; }

    /// <summary>Runs inside the call, after it was counted.</summary>
    public Action? OnCall { get; set; }

    public async Task<IReadOnlyList<ProcessEntry>> ListAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        OnCall?.Invoke();
        if (Gate is { } gate)
            await gate.WaitAsync(ct).ConfigureAwait(false);
        return Failure is { } failure ? throw failure : Items;
    }
}

/// <summary>Window provider that returns a scripted list.</summary>
public sealed class FakeWindowProvider : IWindowProvider
{
    private int _calls;

    public int CallCount => Volatile.Read(ref _calls);

    public IReadOnlyList<WindowEntry> Items { get; set; } = [];

    public Exception? Failure { get; set; }

    public Task? Gate { get; set; }

    public Action? OnCall { get; set; }

    public async Task<IReadOnlyList<WindowEntry>> ListAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        OnCall?.Invoke();
        if (Gate is { } gate)
            await gate.WaitAsync(ct).ConfigureAwait(false);
        return Failure is { } failure ? throw failure : Items;
    }
}
