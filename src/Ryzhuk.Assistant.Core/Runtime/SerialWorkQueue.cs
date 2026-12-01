namespace Ryzhuk.Assistant.Core.Runtime;

/// <summary>
/// TRAYSTOP2 / DEC-054: runs batches of work one after the other on a single background chain, off the request path. The order of the
/// batches (and of the items inside one) is the order they were enqueued in. An item that throws is reported to
/// <paramref name="onFailure"/> and never stops the following items or batches.
/// </summary>
internal sealed class SerialWorkQueue(Action<Exception> onFailure)
{
    private readonly Lock _gate = new();
    private Task _tail = Task.CompletedTask;

    public void Enqueue(IReadOnlyList<Action> batch)
    {
        if (batch.Count == 0)
        {
            return;
        }

        lock (_gate)
        {
            _tail = _tail.ContinueWith(_ => Run(batch), CancellationToken.None, TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
        }
    }

    /// <summary>True when everything enqueued before this call has run; false when it is still running after <paramref name="timeout"/>.</summary>
    public bool Wait(TimeSpan timeout)
    {
        Task tail;
        lock (_gate)
        {
            tail = _tail;
        }

        return tail.Wait(timeout);
    }

    private void Run(IReadOnlyList<Action> batch)
    {
        foreach (var item in batch)
        {
            try
            {
                item();
            }
            catch (Exception ex)
            {
                try
                {
                    onFailure(ex);
                }
                catch (Exception)
                {
                    // Reporting is best effort: the queue itself must keep running.
                }
            }
        }
    }
}
