using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Security.Grants;

namespace Ryzhuk.Assistant.Tests.Security.Grants;

public sealed class ActionGrantServiceTests : IDisposable
{
    private const string Action = "executor.run";
    private const string Host = "api.example.com";
    private const string SecretRecipient = "SENTINEL-recipient-text-91c4";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-grant-" + Guid.NewGuid().ToString("n"));
    private readonly ManualClock _clock = new();
    private readonly ToggleAudit _audit;

    public ActionGrantServiceTests()
    {
        Directory.CreateDirectory(_root);
        _audit = new ToggleAudit(new AssistantDataPaths(_root));
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    public static TheoryData<string, string?, string, string?, string> Mismatches => new()
    {
        { "other.action", Host, "0.50", "r1", "action_mismatch" },
        { Action, "evil.example.com", "0.50", "r1", "host_mismatch" },
        { Action, null, "0.50", "r1", "host_mismatch" },
        { Action, Host, "1.01", "r1", "amount_over_cap" },
        { Action, Host, "0.50", "r2", "recipient_mismatch" },
        { Action, Host, "0.50", null, "recipient_mismatch" },
    };

    public static TheoryData<GrantScope> InvalidScopes => new()
    {
        new GrantScope("", Host, 1m, null, "run-1"),
        new GrantScope("   ", Host, 1m, null, "run-1"),
        new GrantScope(new string('a', 65), Host, 1m, null, "run-1"),
        new GrantScope(Action, Host, -0.01m, null, "run-1"),
        new GrantScope(Action, Host, 10_000.01m, null, "run-1"),
        new GrantScope(Action, "", 1m, null, "run-1"),
        new GrantScope(Action, "  ", 1m, null, "run-1"),
        new GrantScope("exec\nutor", Host, 1m, null, "run-1"),
        new GrantScope(Action, "api\0.example.com", 1m, null, "run-1"),
        new GrantScope(Action, Host, 1m, "a\u0007b", "run-1"),
        new GrantScope(Action, Host, 1m, null, ""),
        new GrantScope(Action, Host, 1m, null, "run\r\n1"),
    };

    [Fact]
    public void Grant_is_single_use()
    {
        var grants = NewService();
        var id = grants.Issue(Scope());

        Assert.Matches("^g_[0-9a-f]{32}$", id);
        Assert.True(grants.Authorize(id, Use()).Allowed);

        var second = grants.Authorize(id, Use());
        Assert.False(second.Allowed);
        Assert.Equal("grant_unknown", second.ReasonCode);
    }

    [Theory]
    [MemberData(nameof(Mismatches))]
    public void Mismatch_theory_burns_the_grant(string action, string? host, string amount, string? recipient, string expectedReason)
    {
        var grants = NewService();
        var id = grants.Issue(Scope());

        var denied = grants.Authorize(id, new GrantUse(action, host, decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), recipient));

        Assert.False(denied.Allowed);
        Assert.Equal(expectedReason, denied.ReasonCode);
        var retry = grants.Authorize(id, Use());
        Assert.False(retry.Allowed);
        Assert.Equal("grant_unknown", retry.ReasonCode);
        Assert.Equal(0, grants.LiveCount);
    }

    [Fact]
    public void Host_match_ignores_case_and_the_cap_itself_is_accepted()
    {
        var grants = NewService();
        var id = grants.Issue(Scope(host: "  API.Example.COM "));

        Assert.True(grants.Authorize(id, new GrantUse(Action, "Api.EXAMPLE.com", 1.00m, "r1")).Allowed);
    }

    [Fact]
    public void A_grant_without_host_or_recipient_authorises_only_uses_without_them()
    {
        var grants = NewService();

        var hostless = grants.Issue(new GrantScope(Action, null, 1m, null, "run-1"));
        Assert.Equal("host_mismatch", grants.Authorize(hostless, new GrantUse(Action, Host, 0m, null)).ReasonCode);

        var recipientless = grants.Issue(new GrantScope(Action, null, 1m, null, "run-2"));
        Assert.Equal("recipient_mismatch", grants.Authorize(recipientless, new GrantUse(Action, null, 0m, "someone")).ReasonCode);

        var fine = grants.Issue(new GrantScope(Action, null, 1m, null, "run-3"));
        Assert.True(grants.Authorize(fine, new GrantUse(Action, null, 1m, null)).Allowed);
    }

    [Fact]
    public void Ttl_expiry()
    {
        var grants = NewService();
        var early = grants.Issue(Scope());
        var late = grants.Issue(Scope());

        _clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        Assert.True(grants.Authorize(early, Use()).Allowed);

        _clock.Advance(TimeSpan.FromSeconds(2));
        var expired = grants.Authorize(late, Use());
        Assert.False(expired.Allowed);
        Assert.Equal("grant_unknown", expired.ReasonCode);
    }

    [Fact]
    public void Full_refuses_without_evicting_live()
    {
        var grants = NewService(maxLive: 2);
        var first = grants.Issue(Scope());
        grants.Issue(Scope());

        Assert.Throws<InvalidOperationException>(() => grants.Issue(Scope()));
        Assert.Equal(2, grants.LiveCount);
        Assert.True(grants.Authorize(first, Use()).Allowed);

        // The consumed slot is free again; an expired grant is evicted before a live one is ever refused.
        grants.Issue(Scope());
        _clock.Advance(TimeSpan.FromMinutes(6));
        grants.Issue(Scope());
        Assert.Equal(1, grants.LiveCount);
    }

    [Fact]
    public async Task Concurrent_authorize_has_one_winner()
    {
        var grants = NewService();
        var id = grants.Issue(Scope());
        using var start = new ManualResetEventSlim(false);

        var callers = Enumerable.Range(0, 64).Select(_ => Task.Run(() =>
        {
            start.Wait();
            return grants.Authorize(id, Use());
        })).ToArray();
        start.Set();
        var results = await Task.WhenAll(callers);

        Assert.Equal(1, results.Count(r => r.Allowed));
        Assert.All(results.Where(r => !r.Allowed), r => Assert.Equal("grant_unknown", r.ReasonCode));
    }

    [Fact]
    public void Revoke_is_idempotent_and_an_authorize_after_it_is_denied()
    {
        var grants = NewService();
        var id = grants.Issue(Scope());

        grants.Revoke(id);
        grants.Revoke(id);
        grants.Revoke("g_does_not_exist");

        Assert.Equal("grant_unknown", grants.Authorize(id, Use()).ReasonCode);
        Assert.Equal(0, grants.LiveCount);
    }

    [Fact]
    public void Audit_records_allow_and_deny_under_one_action_and_hold_no_secret_material()
    {
        var grants = NewService();
        var allowed = grants.Issue(Scope(recipient: SecretRecipient));
        var denied = grants.Issue(Scope(recipient: SecretRecipient));

        Assert.True(grants.Authorize(allowed, new GrantUse(Action, Host, 0.5m, SecretRecipient)).Allowed);
        Assert.False(grants.Authorize(denied, new GrantUse(Action, "evil.example.com", 0.5m, SecretRecipient)).Allowed);

        var records = _audit.ReadAll().Where(r => r.Action.StartsWith("grant.", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, records.Count(r => r.Action == "grant.issue"));
        var uses = records.Where(r => r.Action == "grant.use").ToList();
        Assert.Contains(uses, r => r.Outcome == "allow");
        Assert.Contains(uses, r => r.Outcome == "deny" && r.Reason == "host_mismatch");
        var dump = JsonSerializer.Serialize(records);
        Assert.DoesNotContain(SecretRecipient, dump, StringComparison.Ordinal);
        Assert.DoesNotContain(allowed, dump, StringComparison.Ordinal);
        Assert.DoesNotContain(denied, dump, StringComparison.Ordinal);
        Assert.Contains("recipient_len=" + SecretRecipient.Length, dump, StringComparison.Ordinal);
    }

    [Fact]
    public void Audit_failure_on_use_consumes_the_grant_and_denies_with_audit_error()
    {
        var grants = NewService();
        var id = grants.Issue(Scope());

        _audit.FailOn = "grant.use";
        var check = grants.Authorize(id, Use());
        _audit.FailOn = null;

        Assert.False(check.Allowed);
        Assert.Equal("audit_error", check.ReasonCode);
        Assert.Equal("grant_unknown", grants.Authorize(id, Use()).ReasonCode);
    }

    [Fact]
    public void Audit_failure_on_issue_leaves_no_live_grant()
    {
        var grants = NewService();

        _audit.FailOn = "grant.issue";
        Assert.ThrowsAny<Exception>(() => grants.Issue(Scope()));
        _audit.FailOn = null;

        Assert.Equal(0, grants.LiveCount);
    }

    [Theory]
    [MemberData(nameof(InvalidScopes))]
    public void Invalid_scopes_throw_argument_exception(GrantScope scope)
    {
        var grants = NewService();

        Assert.ThrowsAny<ArgumentException>(() => grants.Issue(scope));
        Assert.Equal(0, grants.LiveCount);
    }

    [Fact]
    public void Invalid_scopes_and_production_defaults()
    {
        // Boundaries of the real limits are accepted.
        var grants = new ActionGrantService(_audit, _clock);
        grants.Issue(new GrantScope(new string('a', 64), Host, 10_000m, null, "run-1"));
        grants.Issue(new GrantScope(Action, null, 0m, null, "run-2"));

        // Production defaults: 256 live grants, five minutes.
        for (var i = 0; i < 254; i++)
        {
            grants.Issue(Scope());
        }

        Assert.Equal(256, grants.LiveCount);
        Assert.Throws<InvalidOperationException>(() => grants.Issue(Scope()));
        _clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        Assert.Equal(256, grants.LiveCount);
        _clock.Advance(TimeSpan.FromSeconds(2));
        grants.Issue(Scope());
        Assert.Equal(1, grants.LiveCount);
    }

    private ActionGrantService NewService(int maxLive = 256) => new(_audit, _clock, maxLive);

    private static GrantScope Scope(string? host = Host, string? recipient = "r1") => new(Action, host, 1.00m, recipient, "run-1");

    private static GrantUse Use() => new(Action, Host, 0.50m, "r1");

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 10, 17, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class ToggleAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public string? FailOn { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            if (FailOn is not null && action == FailOn)
            {
                throw new IOException("audit down");
            }

            return base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
        }
    }
}
