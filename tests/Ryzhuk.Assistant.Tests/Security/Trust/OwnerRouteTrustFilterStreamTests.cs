using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Api.Trust;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>TRUST11C1: the filter keeps <c>GET /events</c> open only while the grant it was opened under holds (real Kestrel, fake clock, 50 ms re-check).</summary>
public sealed partial class OwnerRouteTrustFilterTests
{
    private static readonly TimeSpan StreamDeadline = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Fifteen = TimeSpan.FromMinutes(15);

    private sealed class RoundCounter
    {
        private int _completed;
        private int _inFlight;
        private int _maxInFlight;

        public int Completed => Volatile.Read(ref _completed);

        public int InFlight => Volatile.Read(ref _inFlight);

        public int MaxInFlight => Volatile.Read(ref _maxInFlight);

        /// <summary>Runs inside every round, after it is counted (a test makes a round slow or learns that one began).</summary>
        public Action? StartedHook { get; set; }

        public void Started()
        {
            var now = Interlocked.Increment(ref _inFlight);
            int seen;
            while ((seen = Volatile.Read(ref _maxInFlight)) < now && Interlocked.CompareExchange(ref _maxInFlight, now, seen) != seen)
            {
            }

            StartedHook?.Invoke();
        }

        public void Done()
        {
            Interlocked.Decrement(ref _inFlight);
            Interlocked.Increment(ref _completed);
        }
    }

    /// <summary>Delegates to the real engine; <see cref="PeekOverride"/> replaces only what a stream reads about its session.</summary>
    private sealed class PeekingEngine(ITrustEngine inner) : ITrustEngine
    {
        public Func<TrustSnapshot?, TrustSnapshot?>? PeekOverride { get; set; }

        public TrustSnapshot Current() => inner.Current();

        public TrustSnapshot Shown() => inner.Shown();

        public ProofChallenge IssueChallenge(string transactionText) => inner.IssueChallenge(transactionText);

        public ValueTask<ProofResult> SubmitProofAsync(FactorProof proof, CancellationToken ct) => inner.SubmitProofAsync(proof, ct);

        public void ApplySignal(RiskSignal signal) => inner.ApplySignal(signal);

        public bool TryConsumeOperationProof(OperationProof proof) => inner.TryConsumeOperationProof(proof);

        public TrustSnapshot? Peek(string sessionKey) => PeekOverride is { } over ? over(inner.Peek(sessionKey)) : inner.Peek(sessionKey);

        public long SecurityEpoch => inner.SecurityEpoch;

        public long DuressEpoch => inner.DuressEpoch;
    }

    /// <summary>
    /// Moves the security epoch once, just before it delegates: the epoch moves between the filter's read and the decision. A suspicion would cap the session at L1
    /// and the decision could no longer be Allowed, so the bump is the one a rules activation makes (it leaves the session level alone).
    /// </summary>
    private sealed class SuspectingAuthorizer : IZoneAuthorizer
    {
        private IZoneAuthorizer? _inner;
        private Action? _bump;
        private int _armed;

        public void Wire(IZoneAuthorizer inner, Action bump) => (_inner, _bump) = (inner, bump);

        public void Arm() => Volatile.Write(ref _armed, 1);

        public ZoneAuthorization Authorize(string zone, ZoneOperation op, AuthorizationContext ctx)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                _bump!();
            }

            return _inner!.Authorize(zone, op, ctx);
        }
    }

    /// <summary>A real streaming client: <see cref="IsClosed"/> once the server ended or reset the response.</summary>
    private sealed class OpenStream : IAsyncDisposable
    {
        private readonly HttpClient _client;
        private readonly HttpResponseMessage _response;
        private readonly Task _reader;

        private OpenStream(HttpClient client, HttpResponseMessage response)
        {
            _client = client;
            _response = response;
            _reader = Task.Run(async () =>
            {
                try
                {
                    await using var body = await response.Content.ReadAsStreamAsync();
                    var buffer = new byte[1024];
                    while (await body.ReadAsync(buffer) > 0)
                    {
                    }
                }
                catch (Exception)
                {
                    // A reset connection is the way the server closes a stream: any end counts as closed.
                }
            });
        }

        public bool IsClosed => _reader.IsCompleted;

        public int Status => (int)_response.StatusCode;

        public static async Task<OpenStream> OpenAsync(OwnerApiHost host, string? cookie, string? challenge = null, string path = "/events")
        {
            var address = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            var client = new HttpClient { BaseAddress = new Uri(address), Timeout = Timeout.InfiniteTimeSpan };
            using var request = new HttpRequestMessage(HttpMethod.Get, Api + path);
            if (cookie is null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
            }
            else
            {
                request.Headers.Add("Cookie", PanelSessionStore.CookieName + "=" + cookie);
                request.Headers.Add("Sec-Fetch-Site", "same-origin");
            }

            if (challenge is not null)
            {
                request.Headers.Add(ProofHeader, challenge);
            }

            using var deadline = new CancellationTokenSource(StreamDeadline);
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            return new OpenStream(client, response);
        }

        public async ValueTask DisposeAsync()
        {
            _response.Dispose();
            _client.Dispose();
            await _reader;
        }
    }

    /// <summary>The bearer alone has no level: the stream opens with a proof of the text the filter asked for (a Proof basis).</summary>
    private static async Task<OpenStream> OpenWithProofAsync(OwnerApiHost host, params string[] factors)
    {
        var (status, text) = await SendAsync(host, HttpMethod.Get, "/events");
        Assert.True(status == 428, $"GET /events gave {status}: {text}");
        var challenge = await ProveAsync(host, null, TextOf(text), factors.Length == 0 ? ["A"] : factors);
        var stream = await OpenStream.OpenAsync(host, null, challenge);
        Assert.Equal(200, stream.Status);
        return stream;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, Func<string> observed)
    {
        var until = DateTime.UtcNow + StreamDeadline;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "condition not reached: " + observed());
            await Task.Delay(10);
        }
    }

    /// <summary>At least <paramref name="rounds"/> whole check rounds after now: a "still open" line without rounds would pass on nothing.</summary>
    private static Task RoundsAsync(RoundCounter counter, int rounds = 2)
    {
        var target = counter.Completed + rounds;
        return WaitUntilAsync(() => counter.Completed >= target, () => $"{counter.Completed} rounds done, wanted {target}");
    }

    private static async Task AssertStillOpenAsync(OwnerApiHost host, OpenStream stream, RoundCounter counter, int rounds = 2)
    {
        await RoundsAsync(counter, rounds);
        Assert.False(stream.IsClosed, "the stream was closed");
        Assert.Equal(1, host.Services.GetRequiredService<EventStreamLimiter>().Active);
        Assert.Empty(host.Audit("trust.stream.closed"));
    }

    /// <summary>The client sees the end, the handler's RequestAborted fired (its slot is back) and the audit names the reason.</summary>
    private static async Task<string> ClosedReasonAsync(OwnerApiHost host, OpenStream stream)
    {
        await WaitUntilAsync(() => stream.IsClosed, () => "stream still open");
        await WaitUntilAsync(() => host.Services.GetRequiredService<EventStreamLimiter>().Active == 0, () => "handler still running after the abort");
        await WaitUntilAsync(() => host.Audit("trust.stream.closed").Count > 0, () => "no trust.stream.closed record");
        var detail = host.Audit("trust.stream.closed")[0].Detail;
        return detail.Split(';').Single(p => p.StartsWith("reason=", StringComparison.Ordinal))["reason=".Length..];
    }

    private async Task<(OwnerApiHost Host, MutableClock Clock, RoundCounter Counter, PeekingEngine Engine, SuspectingAuthorizer Authorizer)> StartStreamHostAsync(bool enforce = true, Action<RouteGroupBuilder>? extra = null, ILoggerProvider? logs = null)
    {
        var clock = new MutableClock();
        var counter = new RoundCounter();
        PeekingEngine? engine = null;
        var authorizer = new SuspectingAuthorizer();
        var host = await StartAsync(enforce: enforce, home: true, clock: clock, configure: services =>
        {
            if (logs is not null)
            {
                services.AddLogging(builder => builder.AddProvider(logs));
            }

            services.RemoveAll<TrustStreamOptions>();
            services.AddSingleton(new TrustStreamOptions { CheckInterval = TimeSpan.FromMilliseconds(50), CheckStarted = counter.Started, CheckCompleted = counter.Done });
            services.RemoveAll<ITrustEngine>();
            services.AddSingleton<ITrustEngine>(sp => engine = new PeekingEngine(sp.GetRequiredService<TrustEngine>()));
            services.RemoveAll<IZoneAuthorizer>();
            services.AddSingleton<IZoneAuthorizer>(sp =>
            {
                var trust = sp.GetRequiredService<TrustEngine>();
                authorizer.Wire(sp.GetRequiredService<ZoneAuthorizer>(), () => ((ITrustEpoch)trust).Bump("rules_activated"));
                return authorizer;
            });
        }, extra: extra);
        engine ??= (PeekingEngine)host.Services.GetRequiredService<ITrustEngine>();
        return (host, clock, counter, engine, authorizer);
    }

    private static void SwitchRules(OwnerApiHost host, TrustEnforcement mode)
    {
        var rules = host.Services.GetRequiredService<ZoneRuleSetProvider>();
        rules.Save(rules.Active with { EnabledFactors = FactorSet.Of(FactorId.A, FactorId.B, FactorId.C), Enforcement = mode }, null);
        rules.Reload();
    }

    public static TheoryData<string, string> GrantChanges => new()
    {
        { "clock", "expired" },
        { "suspect", "security_epoch" },
        { "red_alarm", "security_epoch" },
        { "factor_revoked", "security_epoch" },
        { "rules_activated", "security_epoch" },
        { "level_1", "session_level" },
        { "session_revoked", "session_level" },
        { "duress", "duress" },
    };

    [Theory]
    [MemberData(nameof(GrantChanges))]
    public async Task EventStream_ClosesOnGrantChange(string change, string reason)
    {
        var (host, clock, counter, engine, _) = await StartStreamHostAsync();
        await using var hostScope = host;
        var cookie = await PanelL2Async(host);
        await using var stream = await OpenStream.OpenAsync(host, cookie);
        Assert.Equal(200, stream.Status);
        await AssertStillOpenAsync(host, stream, counter);
        var securityEpoch = engine.SecurityEpoch;

        switch (change)
        {
            case "clock":
                clock.Advance(TimeSpan.FromDays(2));
                break;
            case "suspect":
                Assert.Equal(202, (await SendAsync(host, HttpMethod.Post, "/trust/suspect", new { reason = "laptop left open" })).Status);
                break;
            case "red_alarm":
                host.Services.GetRequiredService<TrustAlarms>().Raise(RedAlarmReason.DecoyUsed, "decoy");
                break;
            case "factor_revoked":
                var revoke = await ProveAsync(host, null, RuleChangeService.RevokeTextFor(FactorId.C), "A", "B");
                Assert.Equal(200, (await SendAsync(host, HttpMethod.Post, "/trust/factors/C/revoke", new { challenge_id = revoke })).Status);
                break;
            case "rules_activated":
                ((ITrustEpoch)host.Services.GetRequiredService<TrustEngine>()).Bump("rules_activated");
                break;
            case "level_1":
                engine.PeekOverride = real => real is null ? null : new TrustSnapshot(real.SessionKey, real.Place, TrustLevel.L1, real.Factors, real.ExpiresAt, real.FreshProofRequired, real.Lockdown);
                break;
            case "session_revoked":
                engine.PeekOverride = _ => null;
                break;
            case "duress":
                host.Services.GetRequiredService<IDuressSignal>().ReportDuress(DuressSource.Phrase);
                Assert.Equal(securityEpoch, engine.SecurityEpoch);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change), change, null);
        }

        Assert.Equal(reason, await ClosedReasonAsync(host, stream));
    }

    [Fact]
    public async Task EventStream_ProofBasis_LivesUntilDeadline()
    {
        var (host, clock, counter, _, _) = await StartStreamHostAsync();
        await using var hostScope = host;
        await using var stream = await OpenWithProofAsync(host);

        clock.Advance(TimeSpan.FromSeconds(5));
        await AssertStillOpenAsync(host, stream, counter);
        clock.Advance(TimeSpan.FromMinutes(14) - TimeSpan.FromSeconds(5));
        await AssertStillOpenAsync(host, stream, counter);
        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal("expired", await ClosedReasonAsync(host, stream));
    }

    [Fact]
    public async Task EventStream_ProofBasis_ClosesAtOnceOnSecurityEpochChange()
    {
        var (host, _, counter, _, _) = await StartStreamHostAsync();
        await using var hostScope = host;
        await using var stream = await OpenWithProofAsync(host);
        await AssertStillOpenAsync(host, stream, counter);

        Assert.Equal(202, (await SendAsync(host, HttpMethod.Post, "/trust/suspect", new { reason = "laptop left open" })).Status);

        Assert.Equal("security_epoch", await ClosedReasonAsync(host, stream));
    }

    [Fact]
    public async Task EventStream_ProofBasis_ClosesOnDuress_ButAStreamOpenedAfterItStaysOpen()
    {
        var (host, _, counter, _, _) = await StartStreamHostAsync();
        await using var hostScope = host;
        await using var before = await OpenWithProofAsync(host);
        await AssertStillOpenAsync(host, before, counter);

        host.Services.GetRequiredService<IDuressSignal>().ReportDuress(DuressSource.Phrase);
        Assert.Equal("duress", await ClosedReasonAsync(host, before));

        await using var after = await OpenWithProofAsync(host, "A", "B");
        await RoundsAsync(counter, 4);
        Assert.False(after.IsClosed, "a stream opened after the duress was closed by it");
        Assert.Single(host.Audit("trust.stream.closed"));
    }

    [Fact]
    public async Task EventStream_ShadowThenEnforce_ClosesNotEnforced()
    {
        var (host, _, counter, _, _) = await StartStreamHostAsync(enforce: false);
        await using var hostScope = host;
        await using var stream = await OpenStream.OpenAsync(host, null);
        Assert.Equal(200, stream.Status);
        await AssertStillOpenAsync(host, stream, counter);

        SwitchRules(host, TrustEnforcement.Enforce);

        Assert.Equal("not_enforced", await ClosedReasonAsync(host, stream));
    }

    [Fact]
    public async Task EventStream_Shadow_NeverCloses()
    {
        var (host, clock, counter, _, _) = await StartStreamHostAsync(enforce: false);
        await using var hostScope = host;
        await using var stream = await OpenStream.OpenAsync(host, null);
        Assert.Equal(200, stream.Status);

        Assert.Equal(202, (await SendAsync(host, HttpMethod.Post, "/trust/suspect", new { reason = "laptop left open" })).Status);
        clock.Advance(Fifteen + TimeSpan.FromHours(1));
        await AssertStillOpenAsync(host, stream, counter, rounds: 10);
    }

    [Fact]
    public async Task StreamEpoch_ReadBeforeAuthorize()
    {
        var (host, _, counter, _, authorizer) = await StartStreamHostAsync();
        await using var hostScope = host;
        var cookie = await PanelL2Async(host);
        authorizer.Arm();
        await using var stream = await OpenStream.OpenAsync(host, cookie);
        Assert.Equal(200, stream.Status);

        Assert.Equal("security_epoch", await ClosedReasonAsync(host, stream));
        // The round writes the close record (TrustStreamWatch.Close) before it signals CheckCompleted: wait for the signal, never read it once.
        await WaitUntilAsync(() => counter.Completed > 0, () => $"no round completed after the close (completed={counter.Completed})");
        Assert.True(counter.Completed > 0);
    }

    [Fact]
    public async Task EventStream_AuditWriteFails_StillClosesTheStream()
    {
        var (host, clock, counter, _, _) = await StartStreamHostAsync();
        await using var hostScope = host;
        await using var stream = await OpenWithProofAsync(host);
        await AssertStillOpenAsync(host, stream, counter);
        host.BreakAuditLedger();

        clock.Advance(Fifteen);

        await WaitUntilAsync(() => stream.IsClosed, () => "stream still open with the audit broken");
        await WaitUntilAsync(() => host.Services.GetRequiredService<EventStreamLimiter>().Active == 0, () => "handler still running");
        var health = await SendAsync(host, HttpMethod.Get, "/health");
        Assert.True(health.Status == 200, $"the host stopped answering after the broken audit: {health.Status} {health.Text}");
    }

    /// <summary>Keeps the error lines the host logs: the unhandled-exception middleware logs the exception type, so a test sees the type that left the filter and not only the 500.</summary>
    private sealed class ExceptionLog : ILoggerProvider, ILogger
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _seen = new();

        public IReadOnlyCollection<string> Seen => [.. _seen];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
            {
                _seen.Enqueue(formatter(state, exception));
            }
        }

        public void Dispose()
        {
        }
    }

    private static IReadOnlyList<string> ShadowRechecks(OwnerApiHost host) =>
        [.. host.Audit("trust.shadow").Select(r => r.Detail).Where(d => d.Contains("phase=recheck", StringComparison.Ordinal))];

    [Fact]
    public async Task StreamShadow_OneAuditPerReason()
    {
        var (host, clock, counter, _, _) = await StartStreamHostAsync(enforce: false);
        await using var hostScope = host;
        await using var stream = await OpenStream.OpenAsync(host, null);
        Assert.Equal(200, stream.Status);

        Assert.Equal(202, (await SendAsync(host, HttpMethod.Post, "/trust/suspect", new { reason = "laptop left open" })).Status);
        await WaitUntilAsync(() => ShadowRechecks(host).Any(d => d.Contains("reason=security_epoch", StringComparison.Ordinal)), () => "no security_epoch record: " + string.Join(" | ", ShadowRechecks(host)));
        await RoundsAsync(counter, 10);
        clock.Advance(Fifteen + TimeSpan.FromHours(1));
        await WaitUntilAsync(() => ShadowRechecks(host).Any(d => d.Contains("reason=expired", StringComparison.Ordinal)), () => "no expired record: " + string.Join(" | ", ShadowRechecks(host)));
        await RoundsAsync(counter, 10);

        var records = ShadowRechecks(host);
        Assert.True(records.Count(d => d.Contains("reason=security_epoch", StringComparison.Ordinal)) == 1, "security_epoch must be written once: " + string.Join(" | ", records));
        Assert.True(records.Count(d => d.Contains("reason=expired", StringComparison.Ordinal)) == 1, "expired must be written once: " + string.Join(" | ", records));
        Assert.False(stream.IsClosed, "a Shadow stream was closed");
        Assert.Empty(host.Audit("trust.stream.closed"));
    }

    [Fact]
    public async Task StreamCheck_SlowRound_NeverOverlaps()
    {
        var (host, _, counter, engine, _) = await StartStreamHostAsync();
        await using var hostScope = host;
        var cookie = await PanelL2Async(host);
        await using var stream = await OpenStream.OpenAsync(host, cookie);
        Assert.Equal(200, stream.Status);
        SwitchRules(host, TrustEnforcement.Shadow);
        var peeks = 0;
        engine.PeekOverride = snapshot =>
        {
            Interlocked.Increment(ref peeks);
            Thread.Sleep(200);
            return snapshot;
        };

        await AssertStillOpenAsync(host, stream, counter, rounds: 10);

        Assert.True(Volatile.Read(ref peeks) >= 10, $"the rounds did not read the session: {peeks} peeks");
        Assert.True(counter.MaxInFlight == 1, $"rounds overlapped: {counter.MaxInFlight} in flight at once");
        Assert.Empty(host.Audit("trust.stream.closed"));
    }

    [Fact]
    public async Task StreamCheck_HandlerThrows_NoRoundAfterExit()
    {
        var log = new ExceptionLog();
        var roundBegan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (host, _, counter, _, _) = await StartStreamHostAsync(enforce: false, extra: group => group.AddEndpointFilter(async (context, next) =>
        {
            if (context.HttpContext.Request.Path.Value == Api + "/graph/events")
            {
                // The handler fails while a round is running: the filter must wait for that round, and start no other.
                await roundBegan.Task.WaitAsync(StreamDeadline);
                throw new InvalidOperationException("stream handler boom");
            }

            return await next(context);
        }), logs: log);
        await using var hostScope = host;
        counter.StartedHook = () =>
        {
            roundBegan.TrySetResult();
            Thread.Sleep(300);
        };

        var (status, _) = await SendAsync(host, HttpMethod.Get, "/graph/events");

        Assert.Equal(500, status);
        await WaitUntilAsync(() => log.Seen.Any(line => line.Contains("Unhandled exception of type System.InvalidOperationException", StringComparison.Ordinal)), () => $"the host logged {log.Seen.Count} error lines: " + string.Join(" | ", log.Seen));
        Assert.True(counter.InFlight == 0, $"a round was still running when the filter left: {counter.InFlight}");
        var after = counter.Completed;
        Assert.True(after >= 1, "the round that began was not completed before the filter left");
        await Task.Delay(TimeSpan.FromMilliseconds(50 * 10));
        Assert.True(counter.Completed == after, $"rounds went on after the filter left: {after} then {counter.Completed}");
        Assert.Equal(0, host.Services.GetRequiredService<EventStreamLimiter>().Active);
    }

    [Fact]
    public async Task StreamCheck_Exception_ClosesCheckFailed()
    {
        var unobserved = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        void Watch(object? sender, UnobservedTaskExceptionEventArgs e) => unobserved.Enqueue(e.Exception);
        TaskScheduler.UnobservedTaskException += Watch;
        try
        {
            var (host, _, counter, engine, _) = await StartStreamHostAsync();
            await using var hostScope = host;
            var cookie = await PanelL2Async(host);
            await using var stream = await OpenStream.OpenAsync(host, cookie);
            await AssertStillOpenAsync(host, stream, counter);

            engine.PeekOverride = _ => throw new InvalidOperationException("peek boom");

            Assert.Equal("check_failed", await ClosedReasonAsync(host, stream));
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.DoesNotContain(unobserved, e => e.ToString().Contains("peek boom", StringComparison.Ordinal));
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Watch;
        }
    }

    [Fact]
    public async Task StreamClosedAudit_HasNoSecrets()
    {
        var (host, clock, counter, _, _) = await StartStreamHostAsync();
        await using var hostScope = host;
        var cookie = await PanelL2Async(host);
        await using var stream = await OpenStream.OpenAsync(host, cookie);
        await AssertStillOpenAsync(host, stream, counter);

        clock.Advance(Fifteen + TimeSpan.FromHours(1));

        Assert.Equal("expired", await ClosedReasonAsync(host, stream));
        var record = System.Text.Json.JsonSerializer.Serialize(host.Audit("trust.stream.closed"));
        Assert.DoesNotContain(host.Token, record, StringComparison.Ordinal);
        Assert.DoesNotContain(cookie, record, StringComparison.Ordinal);
        Assert.DoesNotContain("panel:", record, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EventStream_ProductionDefaults_CheckEveryFiveSeconds()
    {
        await using var host = await StartAsync();

        Assert.Equal(TimeSpan.FromSeconds(5), host.Services.GetRequiredService<TrustStreamOptions>().CheckInterval);
        Assert.Equal(TimeSpan.FromSeconds(5), new TrustStreamOptions().CheckInterval);
    }
}
