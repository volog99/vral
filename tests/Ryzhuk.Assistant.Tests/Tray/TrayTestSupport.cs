using System.Net;
using System.Text;
using Ryzhuk.Assistant.Tray;

namespace Ryzhuk.Assistant.Tests.Tray;

/// <summary>Canary token: must never appear in any message, tooltip or captured text.</summary>
internal static class Canary
{
    public const string Token = "CANARY-owner-token-0123456789abcdef";
}

internal sealed class FixedTokenSource : ITrayTokenSource
{
    private readonly string? _token;

    public FixedTokenSource(string? token) => _token = token;

    public int Reads { get; private set; }

    /// <summary>Called with the running read count on every read (lets a test stop an otherwise endless loop).</summary>
    public Action<int>? OnRead { get; init; }

    public string? TryGetToken()
    {
        Reads++;
        OnRead?.Invoke(Reads);
        return _token;
    }
}

internal sealed record RecordedRequest(HttpMethod Method, string Path, string? Authorization, string? OriginType, string? OriginChannel, string? Body);

/// <summary>Fake HTTP server: routes by "METHOD /path" and records every request.</summary>
internal sealed class FakeApiHandler : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> _routes = new();

    public List<RecordedRequest> Requests { get; } = [];

    public Exception? ThrowOnSend { get; set; }

    public FakeApiHandler Route(string key, HttpStatusCode status, string json)
    {
        _routes[key] = () => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        return this;
    }

    public FakeApiHandler Route(string key, Func<HttpResponseMessage> factory)
    {
        _routes[key] = factory;
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new RecordedRequest(
            request.Method,
            request.RequestUri!.AbsolutePath,
            request.Headers.Authorization?.ToString(),
            request.Headers.TryGetValues("X-Ryzhuk-Origin-Type", out var type) ? type.Single() : null,
            request.Headers.TryGetValues("X-Ryzhuk-Origin-Channel", out var channel) ? channel.Single() : null,
            body));
        if (ThrowOnSend is not null)
        {
            throw ThrowOnSend;
        }

        return _routes.TryGetValue($"{request.Method} {request.RequestUri.AbsolutePath}", out var factory)
            ? factory()
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}

/// <summary>Clock where every timer fires at once (recording its due time), so delays cost nothing and are observable.</summary>
internal sealed class ImmediateTimeProvider : TimeProvider
{
    private long _ticks;

    public List<TimeSpan> Delays { get; } = [];

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _ticks);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Delays.Add(dueTime);
        Advance(dueTime);
        callback(state);
        return new NoopTimer();
    }

    private sealed class NoopTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>Manually driven clock for the rate limiter (no timers).</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private long _ticks = 1;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _ticks;

    public void Advance(TimeSpan by) => _ticks += by.Ticks;
}

internal static class Json
{
    public static string Status(string state, string autonomy, string? model = "qwen2.5-coder:7b") =>
        model is null
            ? $$"""{"state":"{{state}}","autonomy_mode":"{{autonomy}}"}"""
            : $$"""{"state":"{{state}}","autonomy_mode":"{{autonomy}}","primary_model":"{{model}}"}""";

    public static string Config(string presence) => $$$"""{"autonomy_mode":"supervised","presence_mode":"{{{presence}}}","permissions":{}}""";

    public static string Envelope(string data) => $$$"""{"specversion":"1.0","type":"x","data":{{{data}}}}""";
}
