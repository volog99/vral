using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>Deterministic clock for the panel session tests (the only thing that moves time is <see cref="Advance"/>).</summary>
internal sealed class PanelClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 10, 16, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>USE1b: the in-memory login-code / browser-session store, always with the production limits.</summary>
public sealed class PanelSessionStoreTests
{
    private readonly PanelClock _clock = new();

    private PanelSessionStore NewStore() => new(_clock);

    [Fact]
    public void PanelSession_code_is_single_use()
    {
        var store = NewStore();
        var code = store.IssueLoginCode();

        var first = store.TryRedeemCode(code);
        var second = store.TryRedeemCode(code);

        Assert.NotNull(first);
        Assert.Null(second);
    }

    [Fact]
    public void PanelSession_code_is_valid_just_before_60_seconds_and_expired_at_60_seconds()
    {
        var store = NewStore();
        var early = store.IssueLoginCode();
        var late = store.IssueLoginCode();

        _clock.Advance(TimeSpan.FromSeconds(59));
        Assert.NotNull(store.TryRedeemCode(early));

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(store.TryRedeemCode(late));
    }

    [Fact]
    public void PanelSession_session_is_valid_before_12_hours_and_expired_at_12_hours()
    {
        var store = NewStore();
        var session = store.TryRedeemCode(store.IssueLoginCode())!;

        // SECFIX-USE1: the session is kept alive (used every 20 minutes) so only the absolute cap is under test.
        for (var i = 0; i < 35; i++)
        {
            _clock.Advance(TimeSpan.FromMinutes(20));
            Assert.True(store.IsSessionValid(session));
        }

        _clock.Advance(TimeSpan.FromMinutes(19) + TimeSpan.FromSeconds(59));
        Assert.True(store.IsSessionValid(session)); // 12 h minus one second after the login

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(store.IsSessionValid(session));
    }

    [Fact]
    public void PanelSession_production_defaults_are_60_seconds_12_hours_and_256_bit_secrets()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), PanelSessionStore.CodeLifetime);
        Assert.Equal(TimeSpan.FromHours(12), PanelSessionStore.SessionLifetime);
        Assert.Equal(16, PanelSessionStore.MaxCodes);
        Assert.Equal(32, PanelSessionStore.MaxSessions);
        var store = new PanelSessionStore();
        var code = store.IssueLoginCode();
        var session = store.TryRedeemCode(code)!;

        // 32 random bytes in base64url without padding = 43 characters, no '+', '/' or '='.
        Assert.Equal(43, code.Length);
        Assert.Equal(43, session.Length);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", code);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", session);
        Assert.NotEqual(code, session);
        Assert.NotEqual(code, store.IssueLoginCode());
    }

    [Fact]
    public void PanelSession_code_cap_evicts_the_oldest_code()
    {
        var store = NewStore();
        var codes = Enumerable.Range(0, PanelSessionStore.MaxCodes + 1).Select(_ => store.IssueLoginCode()).ToList();

        Assert.Null(store.TryRedeemCode(codes[0]));
        Assert.All(codes.Skip(1), code => Assert.NotNull(store.TryRedeemCode(code)));
    }

    [Fact]
    public void PanelSession_session_cap_evicts_the_oldest_session()
    {
        var store = NewStore();
        var sessions = Enumerable.Range(0, PanelSessionStore.MaxSessions + 1).Select(_ => store.TryRedeemCode(store.IssueLoginCode())!).ToList();

        Assert.False(store.IsSessionValid(sessions[0]));
        Assert.All(sessions.Skip(1), session => Assert.True(store.IsSessionValid(session)));
    }

    [Fact]
    public void PanelSession_revoked_session_is_no_longer_valid_and_revoking_twice_is_false()
    {
        var store = NewStore();
        var session = store.TryRedeemCode(store.IssueLoginCode())!;
        var other = store.TryRedeemCode(store.IssueLoginCode())!;

        Assert.True(store.Revoke(session));
        Assert.False(store.IsSessionValid(session));
        Assert.False(store.Revoke(session));
        Assert.True(store.IsSessionValid(other));
    }

    [Fact]
    public async Task PanelSession_concurrent_redeem_of_one_code_creates_exactly_one_session()
    {
        var store = NewStore();
        var code = store.IssueLoginCode();
        using var gate = new ManualResetEventSlim(false);

        var tasks = Enumerable.Range(0, 32).Select(_ => Task.Run(() =>
        {
            gate.Wait();
            return store.TryRedeemCode(code);
        })).ToList();
        gate.Set();
        var results = await Task.WhenAll(tasks);

        Assert.Single(results, result => result is not null);
    }

    public static TheoryData<string?> HostileValues => new()
    {
        null,
        "",
        " ",
        "short",
        new string('A', 43) + "A",
        new string('A', 100_000),
        "AAAA\0AAAA",
        "\r\nSet-Cookie: x=1",
        "ключ-ключ-ключ-ключ-ключ-ключ-ключ-ключ",
        "﻿" + new string('A', 43),
    };

    [Theory]
    [MemberData(nameof(HostileValues))]
    public void PanelSession_malformed_codes_and_session_ids_are_rejected_without_throwing(string? value)
    {
        var store = NewStore();
        store.IssueLoginCode();

        Assert.Null(store.TryRedeemCode(value));
        Assert.False(store.IsSessionValid(value));
        Assert.False(store.Revoke(value));
    }

    [Fact]
    public void PanelSession_a_code_is_not_a_session_and_a_session_is_not_a_code()
    {
        var store = NewStore();
        var code = store.IssueLoginCode();
        var session = store.TryRedeemCode(store.IssueLoginCode())!;

        Assert.False(store.IsSessionValid(code));
        Assert.Null(store.TryRedeemCode(session));
    }

    [Fact]
    public void PanelSession_rejection_audit_is_throttled()
    {
        var store = NewStore();

        Assert.True(store.ShouldAuditRejection("host", out var first));
        Assert.Equal(0, first);
        Assert.False(store.ShouldAuditRejection("host", out _));
        Assert.False(store.ShouldAuditRejection("host", out _));
        _clock.Advance(TimeSpan.FromSeconds(10));
        Assert.True(store.ShouldAuditRejection("host", out var suppressed));
        Assert.Equal(2, suppressed);
    }

    [Fact]
    public void PanelSession_rejection_audit_has_one_slot_per_reason()
    {
        var store = NewStore();

        Assert.True(store.ShouldAuditRejection("invalid_code", out _));
        Assert.False(store.ShouldAuditRejection("invalid_code", out _));
        Assert.True(store.ShouldAuditRejection("host", out _));
        Assert.False(store.ShouldAuditRejection("host", out _));
    }

    [Fact]
    public void PanelSession_short_id_never_contains_the_secret()
    {
        var store = NewStore();
        var session = store.TryRedeemCode(store.IssueLoginCode())!;

        var shortId = PanelSessionStore.ShortId(session);

        // 8 hex characters of a SHA-256 of the secret: a log correlation id, not a prefix of the secret.
        Assert.Matches("^[0-9a-f]{8}$", shortId);
        Assert.NotEqual(session[..8], shortId);
    }

    // SECFIX-USE1: idle timeout (sliding, 30 min), absolute cap stays 12 h.
    [Theory]
    [InlineData(29, true)]
    [InlineData(30, false)]
    [InlineData(31, false)]
    public void IdleTimeout_RejectsASessionNotUsedForThirtyMinutes(int idleMinutes, bool expectedValid)
    {
        var store = NewStore();
        var session = store.TryRedeemCode(store.IssueLoginCode())!;

        _clock.Advance(TimeSpan.FromMinutes(idleMinutes));

        Assert.Equal(expectedValid, store.IsSessionValid(session));
    }

    [Fact]
    public void IdleTimeout_AnUsedSessionStaysValid_UsedEvery20MinutesForTwoHours()
    {
        var store = NewStore();
        var session = store.TryRedeemCode(store.IssueLoginCode())!;

        for (var minute = 20; minute <= 120; minute += 20)
        {
            _clock.Advance(TimeSpan.FromMinutes(20));
            Assert.True(store.IsSessionValid(session), $"minute {minute}");
        }
    }

    [Fact]
    public void IdleTimeout_RefreshNeverExtendsPastTheTwelveHourCap()
    {
        var store = NewStore();
        var session = store.TryRedeemCode(store.IssueLoginCode())!;

        for (var minute = 20; minute < 12 * 60; minute += 20)
        {
            _clock.Advance(TimeSpan.FromMinutes(20));
            Assert.True(store.IsSessionValid(session), $"minute {minute}");
        }

        _clock.Advance(TimeSpan.FromMinutes(20)); // exactly 12 h after the login, used 20 minutes ago
        Assert.False(store.IsSessionValid(session));
    }

    [Fact]
    public void IdleTimeout_AnInvalidCheckDoesNotRefreshTheSession()
    {
        var store = NewStore();
        var session = store.TryRedeemCode(store.IssueLoginCode())!;

        _clock.Advance(TimeSpan.FromMinutes(31));
        Assert.False(store.IsSessionValid(session));
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.False(store.IsSessionValid(session));
    }

    [Fact]
    public void IdleTimeout_ProductionDefaultsAreThirtyMinutesAndTwelveHours()
    {
        Assert.Equal(TimeSpan.FromMinutes(30), PanelSessionStore.SessionIdleTimeout);
        Assert.Equal(TimeSpan.FromHours(12), PanelSessionStore.SessionLifetime);
        Assert.True(PanelSessionStore.SessionIdleTimeout < PanelSessionStore.SessionLifetime);
    }

    [Fact]
    public void RevokeAll_EndsEverySessionAndPendingCode_AndReportsReasonAndCountOnce()
    {
        var reports = new List<(string Reason, int Count)>();
        var store = new PanelSessionStore(_clock, null, (reason, count) => reports.Add((reason, count)));
        var sessions = Enumerable.Range(0, 3).Select(_ => store.TryRedeemCode(store.IssueLoginCode())!).ToList();
        var pending = store.IssueLoginCode();

        Assert.Equal(3, store.RevokeAll("emergency_stop"));

        Assert.All(sessions, s => Assert.False(store.IsSessionValid(s)));
        Assert.Null(store.TryRedeemCode(pending));
        Assert.Equal([("emergency_stop", 3)], reports);
        Assert.Equal(0, store.RevokeAll("emergency_stop"));
        Assert.Single(reports); // nothing to revoke: no second report
        Assert.NotNull(store.TryRedeemCode(store.IssueLoginCode())); // a later login still works
    }

    [Fact]
    public void RevokeAll_IsSafeUnderConcurrentUse_AndASinkFailureNeverEscapes()
    {
        var store = new PanelSessionStore(_clock, null, (_, _) => throw new IOException("audit disk full"));
        var sessions = Enumerable.Range(0, 8).Select(_ => store.TryRedeemCode(store.IssueLoginCode())!).ToList();

        Parallel.For(0, 64, i =>
        {
            if (i % 8 == 0)
            {
                store.RevokeAll("emergency_stop");
            }
            else
            {
                store.IsSessionValid(sessions[i % sessions.Count]);
                store.IssueLoginCode();
            }
        });

        Assert.All(sessions, s => Assert.False(store.IsSessionValid(s)));
    }

    [Fact]
    public void Rotation_AFingerprintChangeRevokesEverySessionAndCodeOnce()
    {
        var fingerprint = new byte[] { 1, 2, 3 };
        var reports = new List<(string Reason, int Count)>();
        var store = new PanelSessionStore(_clock, () => fingerprint, (reason, count) => reports.Add((reason, count)));
        var session = store.TryRedeemCode(store.IssueLoginCode())!;
        var other = store.TryRedeemCode(store.IssueLoginCode())!;
        var pending = store.IssueLoginCode();
        Assert.True(store.IsSessionValid(session));

        fingerprint = [9, 9, 9];

        Assert.False(store.IsSessionValid(session));
        Assert.False(store.IsSessionValid(session));
        Assert.False(store.IsSessionValid(other));
        Assert.Null(store.TryRedeemCode(pending));
        Assert.Equal([("token_rotated", 2)], reports);
        var fresh = store.TryRedeemCode(store.IssueLoginCode())!; // a login under the new token works
        Assert.True(store.IsSessionValid(fresh));
    }

    [Fact]
    public void Rotation_AFailingFingerprintReadFailsClosed()
    {
        var fail = false;
        var store = new PanelSessionStore(_clock, () => fail ? throw new IOException("locked") : [1], null);
        var session = store.TryRedeemCode(store.IssueLoginCode())!;

        fail = true;

        Assert.False(store.IsSessionValid(session));
    }

    // SECFIX-USE1 review fix 1: a long-lived stream authorized by a cookie must end when the session ends.
    private static async Task AssertCancelledAsync(CancellationToken token)
    {
        var done = new TaskCompletionSource();
        using var registration = token.Register(() => done.TrySetResult());
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private (PanelSessionStore Store, string Session, CancellationToken Token) NewAuthorizedSession(Func<byte[]>? fingerprint = null)
    {
        var store = new PanelSessionStore(_clock, fingerprint, null);
        var session = store.TryRedeemCode(store.IssueLoginCode())!;
        Assert.True(store.TryAuthorize(session, out var token));
        Assert.False(token.IsCancellationRequested);
        return (store, session, token);
    }

    [Fact]
    public async Task Stream_TokenEndsOnLogout()
    {
        var (store, session, token) = NewAuthorizedSession();
        Assert.True(store.Revoke(session));
        await AssertCancelledAsync(token);
    }

    [Fact]
    public async Task Stream_TokenEndsOnRevokeAll_ButNotForAnUnrelatedRevoke()
    {
        var (store, _, token) = NewAuthorizedSession();
        var other = store.TryRedeemCode(store.IssueLoginCode())!;
        Assert.True(store.Revoke(other));
        Assert.False(token.IsCancellationRequested);

        store.RevokeAll("emergency_stop");

        await AssertCancelledAsync(token);
    }

    [Fact]
    public async Task Stream_TokenEndsWhenTheTokenRotates_WithoutAnotherRequest()
    {
        var fingerprint = new byte[] { 1 };
        var (store, _, token) = NewAuthorizedSession(() => fingerprint);

        fingerprint = [2];
        store.Sweep(); // the periodic sweep sees a rotation done by another process

        await AssertCancelledAsync(token);
    }

    [Fact]
    public async Task Stream_TokenEndsAfterTheIdleTimeout_AndAfterTheTwelveHourCap()
    {
        var (store, _, token) = NewAuthorizedSession();
        _clock.Advance(PanelSessionStore.SessionIdleTimeout);
        store.Sweep();
        await AssertCancelledAsync(token);

        var kept = new PanelSessionStore(_clock);
        var session = kept.TryRedeemCode(kept.IssueLoginCode())!;
        Assert.True(kept.TryAuthorize(session, out var capToken));
        for (var i = 0; i < 36; i++)
        {
            _clock.Advance(TimeSpan.FromMinutes(20));
            if (i < 35)
            {
                Assert.True(kept.IsSessionValid(session));
            }

            kept.Sweep();
        }

        await AssertCancelledAsync(capToken); // 12 h reached although the session was used every 20 minutes
    }

    [Fact]
    public void Peek_DoesNotRefreshTheIdleWindow()
    {
        var store = NewStore();
        var session = store.TryRedeemCode(store.IssueLoginCode())!;

        _clock.Advance(TimeSpan.FromMinutes(20));
        Assert.True(store.PeekSessionValid(session));
        _clock.Advance(TimeSpan.FromMinutes(20));

        Assert.False(store.IsSessionValid(session)); // 40 minutes since the last real use
    }

    [Fact]
    public void Sweep_WithNothingToDoIsHarmless_AndKeepsLiveSessions()
    {
        var store = NewStore();
        store.Sweep();
        var session = store.TryRedeemCode(store.IssueLoginCode())!;
        _clock.Advance(TimeSpan.FromMinutes(29));
        store.Sweep();
        Assert.True(store.IsSessionValid(session));
    }
}
