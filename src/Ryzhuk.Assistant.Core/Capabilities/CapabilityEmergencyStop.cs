namespace Ryzhuk.Assistant.Core.Capabilities;

public sealed class CapabilityEmergencyStop
{
    private int _active;

    public bool IsActive => Volatile.Read(ref _active) == 1;

    /// <summary>
    /// Raised after an actual state change only (<c>true</c> = engaged, <c>false</c> = reset); a repeated
    /// Engage/Reset is silent. Handlers run synchronously on the caller's thread with no lock held, and
    /// the state is already updated when they run, so a handler may read <see cref="IsActive"/> and a
    /// registering consumer can close the race by re-checking it after it publishes itself.
    /// A throwing handler never prevents the state change or the other handlers.
    /// </summary>
    public event Action<bool>? Changed;

    // SECFIX1 (audit F1): this flag is a MIRROR of the persisted autonomy mode (AutonomyMode.EmergencyStop). Only AssistantService drives
    // it, on every mode transition and at startup, so the flag can never be set or cleared independently of the mode. Hence internal.
    internal void Engage()
    {
        if (Interlocked.Exchange(ref _active, 1) == 0)
            RaiseChanged(engaged: true);
    }

    internal void Reset()
    {
        if (Interlocked.Exchange(ref _active, 0) == 1)
            RaiseChanged(engaged: false);
    }

    /// <summary>
    /// A token that is cancelled when the caller's token is cancelled OR the stop engages (also when it was already engaged). The subscription is
    /// published before the state is re-checked, so an Engage racing with the call is never missed.
    /// </summary>
    public EmergencyStopLink LinkTo(CancellationToken ct) => new(this, ct);

    public void ThrowIfActive()
    {
        if (IsActive)
            throw new CapabilityEmergencyStopException();
    }

    private void RaiseChanged(bool engaged)
    {
        var handlers = Changed;
        if (handlers is null)
            return;

        foreach (var handler in handlers.GetInvocationList().Cast<Action<bool>>())
        {
            try
            {
                handler(engaged);
            }
            catch (Exception)
            {
                // Best-effort fan-out: the state change has already taken effect and one faulty
                // subscriber must not stop the remaining ones (e.g. task cancellation).
            }
        }
    }
}

/// <summary>
/// Cancellation linked to <see cref="CapabilityEmergencyStop"/> (see <see cref="CapabilityEmergencyStop.LinkTo"/>). The cancel runs on the
/// thread pool, never inside the <c>Changed</c> fan-out: the callbacks of a cancelled token (process-tree kill, <c>docker kill</c>) may block
/// and must not run under the AssistantService lock that raises the event.
/// </summary>
public sealed class EmergencyStopLink : IDisposable
{
    private readonly CapabilityEmergencyStop _stop;
    private readonly CancellationTokenSource _cts;
    private readonly Action<bool> _handler;

    internal EmergencyStopLink(CapabilityEmergencyStop stop, CancellationToken ct)
    {
        _stop = stop;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _handler = engaged =>
        {
            if (engaged)
                CancelInBackground();
        };
        _stop.Changed += _handler;
        if (_stop.IsActive)
            CancelInBackground();
    }

    public CancellationToken Token => _cts.Token;

    public void Dispose()
    {
        _stop.Changed -= _handler;
        _cts.Dispose();
    }

    private void CancelInBackground() =>
        _ = Task.Run(() =>
        {
            try
            {
                _cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The guarded operation already finished and disposed the link.
            }
        });
}

public sealed class CapabilityEmergencyStopException()
    : InvalidOperationException("Capability execution is blocked by the emergency stop.");
