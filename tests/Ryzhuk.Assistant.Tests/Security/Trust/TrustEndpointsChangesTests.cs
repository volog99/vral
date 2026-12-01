using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api.Trust;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>TRUST10B1: the rules-change, duress-phrase, pending-cancel and factor-revoke routes, from Casa with panel sessions (a bearer client has no level).</summary>
public sealed partial class TrustEndpointsTests
{
    private static readonly PlaceSignal[] Home = [PlaceSignal.ConsoleSession, PlaceSignal.PcDeviceKeyVerified, PlaceSignal.HomeNetworkMatched];

    private Task<OwnerApiHost> StartHomeAsync(MutableClock? clock = null, bool duress = false) =>
        StartAsync(new FakeFactorVerifier(FactorId.C) { Duress = duress }, clock, verifiers: [new FakeFactorVerifier(FactorId.A), new FakeFactorVerifier(FactorId.B)], componentsUp: true, places: Home);

    // A null cookie is a bearer client: no level of its own, so only a proof opens the rule (a panel session proven at L3 already holds the level).
    private static Task<(int Status, string Text)> CallAsync(OwnerApiHost host, string? cookie, HttpMethod method, string path, object? body = null) =>
        cookie is null ? SendAsync(host, host.Request(method, Base + path, body, origin: null)) : PanelAsync(host, cookie, method, path, body);

    private static string NewCookie(OwnerApiHost host)
    {
        var sessions = host.Services.GetRequiredService<PanelSessionStore>();
        return sessions.TryRedeemCode(sessions.IssueLoginCode())!;
    }

    private static async Task<string> ProveTextAsync(OwnerApiHost host, string? cookie, string text, params string[] factors)
    {
        var issued = await CallAsync(host, cookie, HttpMethod.Post, "/challenges", new { zone = "rules", op = "loosen", transaction_text = text });
        Assert.Equal(200, issued.Status);
        var id = Json(issued.Text).GetProperty("challenge_id").GetString()!;
        foreach (var factor in factors)
        {
            var proof = await CallAsync(host, cookie, HttpMethod.Post, "/challenges/" + id + "/proofs", new { factor, payload = Code });
            Assert.Equal("verified", Json(proof.Text).GetProperty("outcome").GetString());
        }

        return id;
    }

    private static Dictionary<string, object?> Loosening(OwnerApiHost host, string? challengeId, string summary = "open memory read")
    {
        var active = host.Services.GetRequiredService<ZoneRuleSetProvider>().Active;
        var open = new ZoneRequirement(RequirementKind.None, TrustLevel.L0, [], false, false, DelayRule.None);
        var rules = active with { Cells = [.. active.Cells.Select(c => c.Zone == ZoneIds.Memory && c.Place == Place.Casa && c.Op == ZoneOperation.Read ? c with { Requirement = open } : c)] };
        return new() { ["rules"] = JsonDocument.Parse(rules.ToCanonicalJson()).RootElement.Clone(), ["summary"] = summary, ["challenge_id"] = challengeId };
    }

    private static async Task<string> TextOfAsync(OwnerApiHost host, string? cookie, string path, object body)
    {
        var (status, text) = await CallAsync(host, cookie, HttpMethod.Post, path, body);
        Assert.Equal(428, status);
        return Json(text).GetProperty("transaction_text").GetString()!;
    }

    // The 428 gives a text and a server salt; the owner proves the text; the post sends the salt back with the challenge.
    private static async Task<Dictionary<string, object?>> ProvenPhraseAsync(OwnerApiHost host, string? cookie, string phrase)
    {
        var (status, text) = await CallAsync(host, cookie, HttpMethod.Post, "/duress-phrase", new { phrase });
        Assert.Equal(428, status);
        var answer = Json(text);
        var challenge = await ProveTextAsync(host, cookie, answer.GetProperty("transaction_text").GetString()!, "A", "B");
        return new() { ["phrase"] = phrase, ["challenge_id"] = challenge, ["salt"] = answer.GetProperty("salt").GetString() };
    }

    private static async Task<JsonElement[]> PendingAsync(OwnerApiHost host, string? cookie) =>
        Json((await CallAsync(host, cookie, HttpMethod.Get, "/pending")).Text).EnumerateArray().ToArray();

    private static async Task<string> QueueLooseningAsync(OwnerApiHost host, string? cookie)
    {
        var text = await TextOfAsync(host, cookie, "/rules/changes", Loosening(host, null));
        var challenge = await ProveTextAsync(host, cookie, text, "A", "B");
        var (status, body) = await CallAsync(host, cookie, HttpMethod.Post, "/rules/changes", Loosening(host, challenge));
        Assert.Equal(202, status);
        return Json(body).GetProperty("pending_id").GetString()!;
    }

    [Fact]
    public async Task RulesChange_Loosen_ReturnsDelayedWithPendingId()
    {
        await using var host = await StartHomeAsync();
        var cookie = NewCookie(host);
        var version = host.Services.GetRequiredService<ZoneRuleSetProvider>().Active.Version;
        var text = await TextOfAsync(host, cookie, "/rules/changes", Loosening(host, null));
        var challenge = await ProveTextAsync(host, cookie, text, "A", "B");
        var body = Loosening(host, challenge);
        body["wait_seconds"] = 1;
        body["place"] = "fuori";

        var (status, answer) = await CallAsync(host, cookie, HttpMethod.Post, "/rules/changes", body);

        Assert.Equal(202, status);
        var decision = Json(answer);
        Assert.Equal("delayed", decision.GetProperty("decision").GetString());
        var pending = Assert.Single(await PendingAsync(host, cookie));
        Assert.Equal(decision.GetProperty("pending_id").GetString(), pending.GetProperty("id").GetString());
        // Casa and a proven L3: the one-hour loosening row, whatever wait the caller asked for.
        Assert.Equal(TimeSpan.FromHours(1), pending.GetProperty("activates_at").GetDateTimeOffset() - pending.GetProperty("requested_at").GetDateTimeOffset());
        Assert.Equal(version, host.Services.GetRequiredService<ZoneRuleSetProvider>().Active.Version);
        Assert.DoesNotContain(host.Token, answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RulesChange_ProofForOtherPayload_IsRejected_AndNotBurned()
    {
        await using var host = await StartHomeAsync();
        string? cookie = null;
        var challenge = await ProveTextAsync(host, cookie, await TextOfAsync(host, cookie, "/rules/changes", Loosening(host, null)), "A", "B");

        var other = await CallAsync(host, cookie, HttpMethod.Post, "/rules/changes", Loosening(host, challenge, "another summary"));
        var right = await CallAsync(host, cookie, HttpMethod.Post, "/rules/changes", Loosening(host, challenge));
        var again = await CallAsync(host, cookie, HttpMethod.Post, "/rules/changes", Loosening(host, challenge));

        Assert.Equal((428, 202, 428), (other.Status, right.Status, again.Status));
        Assert.Single(await PendingAsync(host, cookie));
    }

    [Fact]
    public async Task RulesChange_ProofOfAnotherSession_IsRejected()
    {
        await using var host = await StartHomeAsync();
        var one = NewCookie(host);
        var two = NewCookie(host);
        var challenge = await ProveTextAsync(host, one, await TextOfAsync(host, one, "/rules/changes", Loosening(host, null)), "A", "B");

        Assert.Equal(428, (await CallAsync(host, two, HttpMethod.Post, "/rules/changes", Loosening(host, challenge))).Status);
        Assert.Equal(202, (await CallAsync(host, one, HttpMethod.Post, "/rules/changes", Loosening(host, challenge))).Status);
    }

    [Fact]
    public async Task RulesChange_BadBodies_Are400()
    {
        await using var host = await StartHomeAsync();
        string? cookie = null;
        var good = Loosening(host, null);
        Dictionary<string, object?> With(string key, object? value) => new(good) { [key] = value };

        foreach (var body in new[] { With("rules", new[] { 1 }), With("rules", new { }), With("summary", " "), With("summary", "Pay \u202e 1"), With("summary", "a\u0000b"), With("summary", new string('x', 501)), With("challenge_id", new string('c', 200)) })
        {
            Assert.Equal(400, (await CallAsync(host, cookie, HttpMethod.Post, "/rules/changes", body)).Status);
        }

        Assert.Equal(428, (await CallAsync(host, cookie, HttpMethod.Post, "/rules/changes", good)).Status);
    }

    // DEC-046: a panel session with an open suspicion holds a real level, so the raised requirement of a duress lockdown would show.
    [Fact]
    public async Task RulesChange_NeedsProof_UnderDuress_BodyEqualsGenuine()
    {
        var clock = new MutableClock();
        await using var genuine = await StartHomeAsync(clock);
        await using var duress = await StartHomeAsync(clock, duress: true);

        async Task<string> RunAsync(OwnerApiHost host)
        {
            var cookie = NewCookie(host);
            Assert.Equal(202, (await CallAsync(host, cookie, HttpMethod.Post, "/suspect", new { reason = "laptop left open" })).Status);
            var challenge = Json((await CallAsync(host, cookie, HttpMethod.Post, "/challenges", new { zone = "memory", op = "write", transaction_text = "Pay 42.90 EUR to ACME" })).Text).GetProperty("challenge_id").GetString()!;
            Assert.Equal(200, (await CallAsync(host, cookie, HttpMethod.Post, "/challenges/" + challenge + "/proofs", new { factor = "C", payload = Code })).Status);
            var (status, text) = await CallAsync(host, cookie, HttpMethod.Post, "/rules/changes", Loosening(host, null));
            Assert.Equal(428, status);
            return text;
        }

        var real = await RunAsync(genuine);
        var coerced = await RunAsync(duress);

        Assert.Equal("needs_proof", Json(real).GetProperty("decision").GetString());
        Assert.Equal(real, coerced);
        Assert.Equal(LockdownKind.Duress, duress.Services.GetRequiredService<ITrustEngine>().Current().Lockdown);
        Assert.Equal(LockdownKind.None, genuine.Services.GetRequiredService<ITrustEngine>().Current().Lockdown);
    }

    [Fact]
    public async Task DuressPhrase_Replace_Returns202Pending()
    {
        await using var host = await StartHomeAsync();
        var matcher = host.Services.GetRequiredService<DuressPhraseMatcher>();
        matcher.SetPhrase(Phrase);
        string? cookie = null;
        const string Replacement = "a completely different phrase";
        var proven = await ProvenPhraseAsync(host, cookie, Replacement);

        var (status, answer) = await CallAsync(host, cookie, HttpMethod.Post, "/duress-phrase", proven);

        Assert.Equal(202, status);
        var pending = Assert.Single(await PendingAsync(host, cookie));
        Assert.Equal(DuressPhraseMatcher.ReplaceKind, pending.GetProperty("kind").GetString());
        Assert.Equal(pending.GetProperty("id").GetString(), Json(answer).GetProperty("pending_id").GetString());
        Assert.True(matcher.Matches(Phrase));
        Assert.DoesNotContain("different", answer + pending.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DuressPhraseReplace_ProofReused_NotQueuedTwice()
    {
        await using var host = await StartHomeAsync();
        host.Services.GetRequiredService<DuressPhraseMatcher>().SetPhrase(Phrase);
        string? cookie = null;
        var body = await ProvenPhraseAsync(host, cookie, "another long phrase here");

        var first = await CallAsync(host, cookie, HttpMethod.Post, "/duress-phrase", body);
        var second = await CallAsync(host, cookie, HttpMethod.Post, "/duress-phrase", body);

        Assert.Equal((202, 428), (first.Status, second.Status));
        Assert.Equal(1, (await PendingAsync(host, cookie)).Count(p => p.GetProperty("kind").GetString() == DuressPhraseMatcher.ReplaceKind));
    }

    [Fact]
    public async Task DuressPhrase_First_Returns202AndAppliesAtOnce_AndTooShortIs400WithoutBurningTheProof()
    {
        await using var host = await StartHomeAsync();
        var matcher = host.Services.GetRequiredService<DuressPhraseMatcher>();
        string? cookie = null;
        var proven = await ProvenPhraseAsync(host, cookie, Phrase);

        var tooShort = await CallAsync(host, cookie, HttpMethod.Post, "/duress-phrase", new { phrase = "too short", challenge_id = proven["challenge_id"], salt = proven["salt"] });
        Assert.Equal(400, tooShort.Status);
        Assert.False(matcher.HasPhrase);

        var (status, answer) = await CallAsync(host, cookie, HttpMethod.Post, "/duress-phrase", proven);

        Assert.Equal(202, status);
        Assert.StartsWith("pc-", Json(answer).GetProperty("pending_id").GetString(), StringComparison.Ordinal);
        Assert.True(matcher.Matches(Phrase));
    }

    [Fact]
    public async Task PendingCancel_NeedsProofOfTheCancelText_AndCancels()
    {
        await using var host = await StartHomeAsync();
        string? cookie = null;
        var id = await QueueLooseningAsync(host, cookie);
        var wrong = await ProveTextAsync(host, cookie, "Annulla modifica pc-other", "A", "B");
        var right = await ProveTextAsync(host, cookie, PendingChangeQueue.CancelTextPrefix + id, "A", "B");

        var none = await CallAsync(host, cookie, HttpMethod.Post, "/pending/" + id + "/cancel", new { challenge_id = (string?)null });
        var other = await CallAsync(host, cookie, HttpMethod.Post, "/pending/" + id + "/cancel", new { challenge_id = wrong });
        Assert.Equal((403, 403), (none.Status, other.Status));
        Assert.Equal("proof_required", Json(none.Text).GetProperty("error").GetString());
        Assert.Single(await PendingAsync(host, cookie));
        Assert.NotEmpty(host.Audit("trust.pending"));

        Assert.Equal(200, (await CallAsync(host, cookie, HttpMethod.Post, "/pending/" + id + "/cancel", new { challenge_id = right })).Status);
        Assert.Empty(await PendingAsync(host, cookie));
        Assert.Equal(403, (await CallAsync(host, cookie, HttpMethod.Post, "/pending/" + id + "/cancel", new { challenge_id = right })).Status);
    }

    [Fact]
    public async Task FactorRevoke_WithTheOtherTwo_Revokes_AndOnlyForThatFactor()
    {
        await using var host = await StartHomeAsync();
        string? cookie = null;
        var store = host.Services.GetRequiredService<TrustStore>();
        var revokeC = await ProveTextAsync(host, cookie, RuleChangeService.RevokeTextFor(FactorId.C), "A", "B");
        var onlyA = await ProveTextAsync(host, cookie, RuleChangeService.RevokeTextFor(FactorId.B), "A");

        Assert.Equal(403, (await CallAsync(host, cookie, HttpMethod.Post, "/factors/B/revoke", new { challenge_id = onlyA })).Status);
        Assert.Equal(403, (await CallAsync(host, cookie, HttpMethod.Post, "/factors/B/revoke", new { challenge_id = revokeC })).Status);
        Assert.Null(store.GetFactorState(FactorId.C).RevokedAt);
        Assert.NotEmpty(host.Audit("trust.factor.revoke"));
        Assert.Equal(400, (await CallAsync(host, cookie, HttpMethod.Post, "/factors/Z/revoke", new { challenge_id = revokeC })).Status);

        Assert.Equal(200, (await CallAsync(host, cookie, HttpMethod.Post, "/factors/C/revoke", new { challenge_id = revokeC })).Status);
        Assert.NotNull(store.GetFactorState(FactorId.C).RevokedAt);
    }

    [Fact]
    public async Task FactorRevoke_ProofOlderThanTheChallenge_IsRefused()
    {
        var clock = new MutableClock();
        await using var host = await StartHomeAsync(clock);
        string? cookie = null;
        var stale = await ProveTextAsync(host, cookie, RuleChangeService.RevokeTextFor(FactorId.C), "A", "B");
        clock.Advance(TrustDefaults.ChallengeLifetime + TimeSpan.FromSeconds(1));
        var fresh = await ProveTextAsync(host, cookie, RuleChangeService.RevokeTextFor(FactorId.C), "A", "B");

        Assert.Equal(403, (await CallAsync(host, cookie, HttpMethod.Post, "/factors/C/revoke", new { challenge_id = stale })).Status);
        Assert.Null(host.Services.GetRequiredService<TrustStore>().GetFactorState(FactorId.C).RevokedAt);
        Assert.Equal(200, (await CallAsync(host, cookie, HttpMethod.Post, "/factors/C/revoke", new { challenge_id = fresh })).Status);
    }

    [Fact]
    public async Task FactorRevoke_AuditLedgerBroken_Is503_AndTheFactorStaysActive()
    {
        await using var host = await StartHomeAsync();
        string? cookie = null;
        var challenge = await ProveTextAsync(host, cookie, RuleChangeService.RevokeTextFor(FactorId.C), "A", "B");
        host.BreakAuditLedger();

        Assert.Equal(503, (await CallAsync(host, cookie, HttpMethod.Post, "/factors/C/revoke", new { challenge_id = challenge })).Status);
        Assert.Null(host.Services.GetRequiredService<TrustStore>().GetFactorState(FactorId.C).RevokedAt);
    }

    private static string Shape(string text)
    {
        var json = Json(text);
        return string.Join("|", json.EnumerateObject().Select(p => p.Name)) + "|" + json.GetProperty("decision") + "|" + json.GetProperty("any_of") + "|" + json.GetProperty("min_level") + "|" + json.GetProperty("notify");
    }

    // DEC-047: nothing visible tells whether a phrase exists: the 428, the answer, the queue rows, the pending count and the cancel.
    [Fact]
    public async Task DuressPhrase_AnswersAndQueueLookTheSame_WithAndWithoutAPhrase()
    {
        await using var without = await StartHomeAsync();
        await using var with = await StartHomeAsync();
        with.Services.GetRequiredService<DuressPhraseMatcher>().SetPhrase(Phrase);
        const string Wanted = "a brand new phrase here";
        var shapes = new List<string>();
        var answers = new List<(int Status, string Text)>();
        var rows = new List<string>();
        var counts = new List<int>();
        var cancels = new List<int>();
        foreach (var host in new[] { without, with })
        {
            shapes.Add(Shape((await CallAsync(host, null, HttpMethod.Post, "/duress-phrase", new { phrase = Wanted })).Text));
            answers.Add(await CallAsync(host, null, HttpMethod.Post, "/duress-phrase", await ProvenPhraseAsync(host, null, Wanted)));
            var row = Assert.Single(await PendingAsync(host, null));
            rows.Add(row.GetProperty("kind").GetString() + "|" + row.GetProperty("summary").GetString() + "|" + (row.GetProperty("activates_at").GetDateTimeOffset() - row.GetProperty("requested_at").GetDateTimeOffset()));
            counts.Add(Json((await CallAsync(host, null, HttpMethod.Get, "/status")).Text).GetProperty("pending_count").GetInt32());
            var id = Json(answers[^1].Text).GetProperty("pending_id").GetString()!;
            Assert.Equal(id, row.GetProperty("id").GetString());
            var proof = await ProveTextAsync(host, null, PendingChangeQueue.CancelTextPrefix + id, "A", "B");
            cancels.Add((await CallAsync(host, null, HttpMethod.Post, "/pending/" + id + "/cancel", new { challenge_id = proof })).Status);
        }

        Assert.Equal(shapes[0], shapes[1]);
        Assert.Equal((202, 202), (answers[0].Status, answers[1].Status));
        Assert.Equal(Json(answers[0].Text).EnumerateObject().Select(p => p.Name), Json(answers[1].Text).EnumerateObject().Select(p => p.Name));
        Assert.Equal(rows[0], rows[1]);
        Assert.Equal(counts[0], counts[1]);
        Assert.Equal(1, counts[0]);
        Assert.Equal((200, 200), (cancels[0], cancels[1]));
        Assert.True(without.Services.GetRequiredService<DuressPhraseMatcher>().Matches(Wanted));
        Assert.False(with.Services.GetRequiredService<DuressPhraseMatcher>().Matches(Wanted));
    }

    // T1: a phrase that is long enough raw but too short once spaces collapse is refused the same way with and without a phrase, and queues nothing.
    [Fact]
    public async Task DuressPhrase_TooShortAfterNormalization_Is400AndQueuesNothing_WithAndWithoutAPhrase()
    {
        await using var without = await StartHomeAsync();
        await using var with = await StartHomeAsync();
        with.Services.GetRequiredService<DuressPhraseMatcher>().SetPhrase(Phrase);
        var spaced = "a" + new string(' ', 10) + "b";

        foreach (var host in new[] { without, with })
        {
            var (status, answer) = await CallAsync(host, null, HttpMethod.Post, "/duress-phrase", await ProvenPhraseAsync(host, null, spaced));
            Assert.Equal(400, status);
            Assert.Equal("invalid_phrase", Json(answer).GetProperty("error").GetString());
            Assert.Empty(await PendingAsync(host, null));
        }

        Assert.False(without.Services.GetRequiredService<DuressPhraseMatcher>().HasPhrase);
    }

    // R2: the text of a 428 carries a fresh server salt, so a guessed phrase never gives a fixed text to compare with a hash in the audit.
    [Fact]
    public async Task DuressPhrase_428Text_DiffersPerRequest_AndAClientSaltIsNeverEchoed()
    {
        await using var host = await StartHomeAsync();
        var one = Json((await CallAsync(host, null, HttpMethod.Post, "/duress-phrase", new { phrase = "the same guessed phrase" })).Text);
        var two = Json((await CallAsync(host, null, HttpMethod.Post, "/duress-phrase", new { phrase = "the same guessed phrase" })).Text);
        var mine = new string('a', 32);
        var third = Json((await CallAsync(host, null, HttpMethod.Post, "/duress-phrase", new { phrase = "the same guessed phrase", salt = mine })).Text);

        Assert.NotEqual(one.GetProperty("transaction_text").GetString(), two.GetProperty("transaction_text").GetString());
        Assert.NotEqual(one.GetProperty("salt").GetString(), two.GetProperty("salt").GetString());
        Assert.NotEqual(mine, third.GetProperty("salt").GetString());
        Assert.DoesNotContain(mine, third.GetRawText(), StringComparison.Ordinal);
    }

    // A proof carries one phrase and one salt: the text holds a keyed tag of both, never the phrase.
    [Fact]
    public async Task DuressPhrase_ProofForOtherPhraseOrSalt_IsRejected_AndNotBurned()
    {
        await using var host = await StartHomeAsync();
        host.Services.GetRequiredService<DuressPhraseMatcher>().SetPhrase(Phrase);
        var proven = await ProvenPhraseAsync(host, null, "the first new phrase");

        var otherPhrase = await CallAsync(host, null, HttpMethod.Post, "/duress-phrase", new Dictionary<string, object?>(proven) { ["phrase"] = "the second new phrase" });
        var otherSalt = await CallAsync(host, null, HttpMethod.Post, "/duress-phrase", new Dictionary<string, object?>(proven) { ["salt"] = new string('b', 32) });
        var right = await CallAsync(host, null, HttpMethod.Post, "/duress-phrase", proven);

        Assert.Equal((428, 428, 202), (otherPhrase.Status, otherSalt.Status, right.Status));
    }

    // The queue waits at least what the rules computed for this change: a stricter rules table lengthens the replacement.
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 24)]
    public async Task DuressPhraseReplace_WaitsAtLeastTheRulesWait(bool tighten, int hours)
    {
        await using var host = await StartHomeAsync();
        host.Services.GetRequiredService<DuressPhraseMatcher>().SetPhrase(Phrase);
        var cookie = NewCookie(host);
        await ProveTextAsync(host, cookie, "Open the session", "A", "B");
        if (tighten)
        {
            var body = Loosening(host, null);
            var active = host.Services.GetRequiredService<ZoneRuleSetProvider>().Active;
            var slow = active.RequirementFor(ZoneIds.Rules, Place.Casa, ZoneOperation.Loosen) with { Delay = DelayRule.TwentyFourHours };
            var rules = active with { Cells = [.. active.Cells.Select(c => c.Zone == ZoneIds.Rules && c.Place == Place.Casa && c.Op == ZoneOperation.Loosen ? c with { Requirement = slow } : c)] };
            body["rules"] = JsonDocument.Parse(rules.ToCanonicalJson()).RootElement.Clone();
            Assert.Equal(200, (await CallAsync(host, cookie, HttpMethod.Post, "/rules/changes", body)).Status);
        }

        Assert.Equal(202, (await CallAsync(host, cookie, HttpMethod.Post, "/duress-phrase", await ProvenPhraseAsync(host, cookie, "a replacement phrase"))).Status);

        var pending = (await PendingAsync(host, cookie)).Single(p => p.GetProperty("kind").GetString() == DuressPhraseMatcher.ReplaceKind);
        Assert.Equal(TimeSpan.FromHours(hours), pending.GetProperty("activates_at").GetDateTimeOffset() - pending.GetProperty("requested_at").GetDateTimeOffset());
    }

    // Plan :64: a component that is down answers 503 on every rules route, rule changes included.
    [Fact]
    public async Task RulesChange_WithAComponentDown_Is503_AndNothingIsQueued()
    {
        await using var host = await StartAsync(new FakeFactorVerifier(FactorId.C), verifiers: [new FakeFactorVerifier(FactorId.A), new FakeFactorVerifier(FactorId.B)], places: Home);
        var body = Loosening(host, null);
        var change = new RuleChangeRequest(ZoneRuleSet.Parse(((JsonElement)body["rules"]!).GetRawText()), "open memory read");
        var challenge = await ProveTextAsync(host, null, host.Services.GetRequiredService<RuleChangeService>().TransactionTextFor(change), "A", "B");
        body["challenge_id"] = challenge;

        Assert.Equal(503, (await CallAsync(host, null, HttpMethod.Post, "/rules/changes", body)).Status);
        Assert.Empty(await PendingAsync(host, null));
    }

    // DEC-048: a session that already holds L3 still needs a fresh proof bound to the operation to loosen the rules or set the phrase.
    [Fact]
    public async Task L3Session_WithoutAFreshProof_Gets428_OnLoosenAndDuressPhrase_AndWithOneGets202()
    {
        await using var host = await StartHomeAsync();
        host.Services.GetRequiredService<DuressPhraseMatcher>().SetPhrase(Phrase);
        var cookie = NewCookie(host);
        await ProveTextAsync(host, cookie, "Open the session", "A", "B");
        Assert.Equal(3, Json((await CallAsync(host, cookie, HttpMethod.Get, "/status")).Text).GetProperty("level").GetInt32());

        var rules = await CallAsync(host, cookie, HttpMethod.Post, "/rules/changes", Loosening(host, null));
        var phrase = await CallAsync(host, cookie, HttpMethod.Post, "/duress-phrase", new { phrase = "some other phrase" });

        Assert.Equal((428, 428), (rules.Status, phrase.Status));
        Assert.Empty(await PendingAsync(host, cookie));
        var rulesProof = await ProveTextAsync(host, cookie, Json(rules.Text).GetProperty("transaction_text").GetString()!, "A", "B");
        var phraseBody = await ProvenPhraseAsync(host, cookie, "some other phrase");
        Assert.Equal(202, (await CallAsync(host, cookie, HttpMethod.Post, "/rules/changes", Loosening(host, rulesProof))).Status);
        Assert.Equal(202, (await CallAsync(host, cookie, HttpMethod.Post, "/duress-phrase", phraseBody)).Status);
        Assert.Equal(2, (await PendingAsync(host, cookie)).Length);
    }
}
