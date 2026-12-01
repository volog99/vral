using System.Threading.Channels;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// Ids of approved tasks waiting for the worker. A bounded channel (never an unbounded list): when it is full the
/// approval handler fails the task with <c>queue_full</c> instead of buffering without limit. It also keeps the service
/// (producer) and the worker (consumer) from referencing each other.
/// </summary>
public sealed class CodingTaskQueue
{
    private readonly Channel<string> _channel;
    private readonly object _writeLock = new();

    public CodingTaskQueue(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(capacity, 0);
        _channel = Channel.CreateBounded<string>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false,
        });
    }

    public ChannelReader<string> Reader => _channel.Reader;

    /// <summary>False when the queue is full (the caller must then fail the task).</summary>
    public bool TryEnqueue(string taskId) => TryEnqueue(taskId, null);

    /// <summary>
    /// Like <see cref="TryEnqueue(string)"/>, but a full channel is first drained of ids for which
    /// <paramref name="isStillQueued"/> is false (a task cancelled or settled while it waited), keeping the order of the
    /// live ones. Writers are serialized, so the live ids always fit back (the worker may only free more room meanwhile).
    /// </summary>
    public bool TryEnqueue(string taskId, Func<string, bool>? isStillQueued)
    {
        lock (_writeLock)
        {
            if (_channel.Writer.TryWrite(taskId))
            {
                return true;
            }

            if (isStillQueued is null)
            {
                return false;
            }

            var live = new List<string>();
            while (_channel.Reader.TryRead(out var queued))
            {
                if (isStillQueued(queued))
                {
                    live.Add(queued);
                }
            }

            foreach (var id in live)
            {
                _channel.Writer.TryWrite(id);
            }

            return _channel.Writer.TryWrite(taskId);
        }
    }
}
