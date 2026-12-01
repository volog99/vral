using System.Text;

namespace Ryzhuk.Assistant.Tray;

/// <summary>One parsed server-sent event: the <c>event:</c> name (default "message") and the joined <c>data:</c> lines.</summary>
public sealed record SseEvent(string Type, string Data);

/// <summary>
/// Incremental, bounded SSE parser (text/event-stream). Feed it arbitrary byte chunks; it returns the events completed by
/// each chunk. Comments (<c>:</c>) and the <c>id</c>/<c>retry</c> fields are ignored. A line or an event larger than
/// <see cref="MaxEventBytes"/> is dropped (the parser resynchronises at the next blank line), so a hostile or broken
/// stream can never grow memory without bound.
/// </summary>
public sealed class SseParser
{
    /// <summary>Upper bound for one line and for the event name plus data of one event (64 KiB).</summary>
    public const int MaxEventBytes = 64 * 1024;

    private const int MaxTypeLength = 128;

    // A line may exceed the event cap only by its field name and separator; the event cap itself is enforced by Account().
    private const int MaxLineChars = MaxEventBytes + 64;

    private readonly Decoder _decoder = new UTF8Encoding(false).GetDecoder();
    private readonly StringBuilder _line = new();
    private readonly StringBuilder _data = new();
    private string? _type;
    private int _eventBytes;
    private bool _hasData;
    private bool _dropEvent;
    private bool _discardLine;
    private bool _skipLineFeed;

    /// <summary>Number of events discarded because they exceeded <see cref="MaxEventBytes"/>.</summary>
    public int DroppedEvents { get; private set; }

    public IReadOnlyList<SseEvent> Feed(ReadOnlySpan<byte> chunk)
    {
        var events = new List<SseEvent>();
        var chars = new char[_decoder.GetCharCount(chunk, flush: false)];
        var written = _decoder.GetChars(chunk, chars, flush: false);
        for (var i = 0; i < written; i++)
        {
            var ch = chars[i];
            if (_skipLineFeed)
            {
                _skipLineFeed = false;
                if (ch == '\n')
                {
                    continue;
                }
            }

            if (ch is '\n' or '\r')
            {
                _skipLineFeed = ch == '\r';
                EndLine(events);
            }
            else if (_discardLine)
            {
                // Rest of an oversized line: ignored until its terminator.
            }
            else if (_line.Length >= MaxLineChars)
            {
                _line.Clear();
                _discardLine = true;
                MarkDropped();
            }
            else
            {
                _line.Append(ch);
            }
        }

        return events;
    }

    private void EndLine(List<SseEvent> events)
    {
        var wasDiscarded = _discardLine;
        _discardLine = false;
        if (wasDiscarded)
        {
            _line.Clear();
            return;
        }

        if (_line.Length == 0)
        {
            Dispatch(events);
            return;
        }

        var line = _line.ToString();
        _line.Clear();
        if (line[0] == ':')
        {
            return;
        }

        var colon = line.IndexOf(':');
        var field = colon < 0 ? line : line[..colon];
        var value = colon < 0 ? "" : line[(colon + 1)..];
        if (value.StartsWith(' '))
        {
            value = value[1..];
        }

        switch (field)
        {
            case "event":
                _type = value.Length <= MaxTypeLength ? value : value[..MaxTypeLength];
                Account(Encoding.UTF8.GetByteCount(value));
                break;
            case "data":
                if (_dropEvent)
                {
                    // Already over the cap: nothing more may be buffered until the event ends.
                    return;
                }

                // The +1 pays for the line separator, which is only appended once the line is accepted.
                if (Account(Encoding.UTF8.GetByteCount(value) + 1))
                {
                    if (_hasData)
                    {
                        _data.Append('\n');
                    }

                    _data.Append(value);
                }

                _hasData = true;
                break;
        }
    }

    /// <summary>Counts UTF-8 bytes of the current event; false (and the event is marked dropped) once over the cap.</summary>
    private bool Account(int bytes)
    {
        if (_dropEvent)
        {
            return false;
        }

        _eventBytes += bytes;
        if (_eventBytes > MaxEventBytes)
        {
            MarkDropped();
            return false;
        }

        return true;
    }

    private void MarkDropped()
    {
        if (!_dropEvent)
        {
            _dropEvent = true;
            DroppedEvents++;
        }

        _data.Clear();
    }

    private void Dispatch(List<SseEvent> events)
    {
        if (_hasData && !_dropEvent)
        {
            events.Add(new SseEvent(string.IsNullOrEmpty(_type) ? "message" : _type, _data.ToString()));
        }

        _data.Clear();
        _type = null;
        _eventBytes = 0;
        _hasData = false;
        _dropEvent = false;
    }
}
