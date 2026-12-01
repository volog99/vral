using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Voice;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api.Trust;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>TRUST10: <c>/v1/assistant/trust/*</c>, the HTTP trust context and the chat duress phrase, on an in-process host built like production.</summary>
[Trait("Category", "Slow")]
public sealed partial class TrustEndpointsTests : IDisposable
{
    private const string Base = "/v1/assistant/trust";
    private const string Phrase = "correct horse battery staple";
    private const string Code = "918273";
    private readonly List<string> _roots = [];

    public void Dispose()
    {
        foreach (var root in _roots)
        {
            TestDirectories.DeleteRecursive(root);
        }
    }

    private async Task<OwnerApiHost> StartAsync(FakeFactorVerifier? c = null, MutableClock? clock = null, RecordingSilentSender? silent = null, IDuressSignal? signal = null, IFactorVerifier[]? verifiers = null, bool componentsUp = false, Action<IServiceCollection>? configure = null, params PlaceSignal[] places)
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-trust-api-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        _roots.Add(root);
        _roots.Add(root + "-work");
        return await OwnerApiHost.StartAsync(root, services =>
        {
            services.RemoveAll<ITrustSettingsSource>();
            services.AddSingleton<ITrustSettingsSource>(new FakeTrustSettings());
            if (c is not null)
            {
                services.RemoveAll<IFactorVerifier>();
                services.AddSingleton<IFactorVerifier>(c);
            }

            foreach (var verifier in verifiers ?? [])
            {
                services.AddSingleton<IFactorVerifier>(verifier);
            }

            if (clock is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            }

            if (componentsUp)
            {
                // The Tpm and the vault have no production probe until sub-plans 2 and 4: the zone check of the rules zone reads them as down.
                services.RemoveAll<ITrustComponentProbe>();
                services.AddSingleton<ITrustComponentProbe>(sp => new EngineTrustProbe(sp.GetRequiredService<ITrustEngine>()));
                services.AddSingleton<ITrustComponentProbe>(new UpProbe(TrustComponent.Tpm));
                services.AddSingleton<ITrustComponentProbe>(new UpProbe(TrustComponent.Vault));
            }

            services.RemoveAll<ISilentAlarmSender>();
            services.AddSingleton<ISilentAlarmSender>(silent ?? new RecordingSilentSender());
            services.RemoveAll<IDuressKeyProtector>();
            services.AddSingleton<IDuressKeyProtector>(new PassthroughProtector());
            if (signal is not null)
            {
                services.RemoveAll<IDuressSignal>();
                services.AddSingleton(signal);
            }

            foreach (var place in places)
            {
                services.AddSingleton<IPlaceEvidenceProvider>(new FakeEvidence(place));
            }

            configure?.Invoke(services);
        });
    }

    private static async Task<(int Status, string Text)> SendAsync(OwnerApiHost host, HttpRequestMessage request)
    {
        using var response = await host.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static async Task<JsonElement> StatusAsync(OwnerApiHost host, params (string Name, string Value)[] headers)
    {
        var request = host.Request(HttpMethod.Get, Base + "/status", origin: null);
        foreach (var (name, value) in headers)
        {
            request.Headers.Add(name, value);
        }

        var (status, text) = await SendAsync(host, request);
        Assert.Equal(200, status);
        return Json(text);
    }

    private static async Task<string> IssueAsync(OwnerApiHost host)
    {
        var (status, text) = await SendAsync(host, host.Request(HttpMethod.Post, Base + "/challenges", new { zone = "memory", op = "write", transaction_text = "Pay 42.90 EUR to ACME" }, origin: null));
        Assert.Equal(200, status);
        return Json(text).GetProperty("challenge_id").GetString()!;
    }

    private static Task<(int Status, string Text)> ProveAsync(OwnerApiHost host, string challengeId, string payload = Code) =>
        SendAsync(host, host.Request(HttpMethod.Post, Base + "/challenges/" + challengeId + "/proofs", new { factor = "C", payload }, origin: null));

    [Fact]
    public async Task OriginTypeConsoleHeader_WithoutDeviceKey_IsUnknownPlace()
    {
        await using var host = await StartAsync();

        var status = await StatusAsync(host, ("X-Ryzhuk-Origin-Type", "console"), ("X-Ryzhuk-Origin-Channel", "telegram"));

        Assert.Equal("sconosciuto", status.GetProperty("place").GetString());
    }

    [Fact]
    public async Task ThreeEvidenceProviders_GivePlaceCasa()
    {
        await using var host = await StartAsync(places: [PlaceSignal.ConsoleSession, PlaceSignal.PcDeviceKeyVerified, PlaceSignal.HomeNetworkMatched]);

        Assert.Equal("casa", (await StatusAsync(host)).GetProperty("place").GetString());
    }

    [Fact]
    public async Task CallerEvidence_Ignored()
    {
        await using var host = await StartAsync();
        var request = host.Request(HttpMethod.Get, Base + "/status", origin: null);
        request.Headers.Add("X-Ryzhuk-Place", "casa");
        var (_, text) = await SendAsync(host, request);
        Assert.Equal("sconosciuto", Json(text).GetProperty("place").GetString());

        var (status, bodyText) = await SendAsync(host, host.Request(HttpMethod.Post, Base + "/challenges", new { zone = "memory", op = "write", transaction_text = "Pay 1 EUR", place = "casa" }, origin: null));

        Assert.Equal(200, status);
        Assert.Equal("sconosciuto", Json((await SendAsync(host, host.Request(HttpMethod.Get, Base + "/status", origin: null))).Text).GetProperty("place").GetString());
        Assert.DoesNotContain("casa", bodyText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Suspect_Returns202_AndStatusShowsFreshProof()
    {
        await using var host = await StartAsync();
        Assert.False((await StatusAsync(host)).GetProperty("fresh_proof_required").GetBoolean());

        var (status, _) = await SendAsync(host, host.Request(HttpMethod.Post, Base + "/suspect", new { reason = "laptop left open" }, origin: null));

        Assert.Equal(202, status);
        Assert.True((await StatusAsync(host)).GetProperty("fresh_proof_required").GetBoolean());
    }

    [Fact]
    public async Task DuressPhraseInChat_ChatAnswersNormally_StatusShowsNoAlarm()
    {
        var silent = new RecordingSilentSender();
        await using var host = await StartAsync(silent: silent);
        host.Services.GetRequiredService<DuressPhraseMatcher>().SetPhrase(Phrase);
        var (plain, _) = await SendAsync(host, host.Request(HttpMethod.Post, "/v1/assistant/chat", new { text = "ciao, come stai" }));
        Assert.Empty(silent.Alarms);

        var (withPhrase, _) = await SendAsync(host, host.Request(HttpMethod.Post, "/v1/assistant/chat", new { text = Phrase }));

        Assert.Equal(plain, withPhrase);
        Assert.Equal(DuressSource.Phrase, Assert.Single(silent.Alarms).Source);
        Assert.False((await StatusAsync(host)).TryGetProperty("alarm", out _));
    }

    [Fact]
    public async Task DuressPhraseInChat_ReportDuressThrows_ChatStillAnswersNormally()
    {
        await using var host = await StartAsync(signal: new ThrowingSignal());
        host.Services.GetRequiredService<DuressPhraseMatcher>().SetPhrase(Phrase);
        var (plain, _) = await SendAsync(host, host.Request(HttpMethod.Post, "/v1/assistant/chat", new { text = "ciao, come stai" }));

        var (withPhrase, _) = await SendAsync(host, host.Request(HttpMethod.Post, "/v1/assistant/chat", new { text = Phrase }));

        Assert.Equal(plain, withPhrase);
    }

    [Fact]
    public async Task ProofRoute_WithUnavailableSeed_ReturnsUnavailable()
    {
        await using var host = await StartAsync();
        var id = await IssueAsync(host);

        var (status, text) = await ProveAsync(host, id);

        Assert.Equal(200, status);
        Assert.Equal("unavailable", Json(text).GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task DuressProof_JsonValuesEqualGenuine()
    {
        var clock = new MutableClock();
        await using var genuine = await StartAsync(new FakeFactorVerifier(FactorId.C), clock);
        await using var duress = await StartAsync(new FakeFactorVerifier(FactorId.C) { Duress = true }, clock);

        var genuineProof = await ProveAsync(genuine, await IssueAsync(genuine));
        var duressProof = await ProveAsync(duress, await IssueAsync(duress));

        Assert.Equal(200, genuineProof.Status);
        Assert.Equal("verified", Json(genuineProof.Text).GetProperty("outcome").GetString());
        Assert.Equal(genuineProof.Text, duressProof.Text);
        Assert.Equal((await StatusAsync(genuine)).GetRawText(), (await StatusAsync(duress)).GetRawText());
    }

    [Fact]
    public async Task TwoBearerClients_DoNotShareLevel()
    {
        await using var host = await StartAsync(new FakeFactorVerifier(FactorId.C));
        var proof = await ProveAsync(host, await IssueAsync(host));
        Assert.Equal("verified", Json(proof.Text).GetProperty("outcome").GetString());

        Assert.Equal(0, (await StatusAsync(host)).GetProperty("level").GetInt32());
    }

    [Fact]
    public async Task PanelSessions_KeepSeparateLevels()
    {
        await using var host = await StartAsync(new FakeFactorVerifier(FactorId.C));
        var sessions = host.Services.GetRequiredService<PanelSessionStore>();
        var one = sessions.TryRedeemCode(sessions.IssueLoginCode())!;
        var two = sessions.TryRedeemCode(sessions.IssueLoginCode())!;

        async Task<JsonElement> AsPanel(string cookie, HttpMethod method, string path, object? body = null)
        {
            var request = host.Request(method, Base + path, body, origin: null, bearer: false);
            request.Headers.Add("Cookie", PanelSessionStore.CookieName + "=" + cookie);
            request.Headers.Add("Sec-Fetch-Site", "same-origin");
            var (status, text) = await SendAsync(host, request);
            Assert.Equal(200, status);
            return Json(text);
        }

        var challenge = (await AsPanel(one, HttpMethod.Post, "/challenges", new { zone = "memory", op = "write", transaction_text = "Pay 42.90 EUR to ACME" })).GetProperty("challenge_id").GetString()!;
        var proof = await AsPanel(one, HttpMethod.Post, "/challenges/" + challenge + "/proofs", new { factor = "C", payload = Code });

        Assert.Equal("verified", proof.GetProperty("outcome").GetString());
        Assert.Equal(1, (await AsPanel(one, HttpMethod.Get, "/status")).GetProperty("level").GetInt32());
        Assert.Equal(0, (await AsPanel(two, HttpMethod.Get, "/status")).GetProperty("level").GetInt32());
        Assert.Equal(0, (await StatusAsync(host)).GetProperty("level").GetInt32());
    }

    [Fact]
    public async Task ProofReplay_SecondSubmitRejected()
    {
        var c = new FakeFactorVerifier(FactorId.C);
        await using var host = await StartAsync(c);
        var id = await IssueAsync(host);

        var first = await ProveAsync(host, id);
        var second = await ProveAsync(host, id);

        Assert.Equal("verified", Json(first.Text).GetProperty("outcome").GetString());
        Assert.NotEqual("verified", Json(second.Text).GetProperty("outcome").GetString());
        Assert.Equal(1, c.Calls);
    }

    [Fact]
    public async Task Responses_NeverContainCodeSeedOrToken()
    {
        await using var host = await StartAsync(new FakeFactorVerifier(FactorId.C));
        var id = await IssueAsync(host);
        var texts = new List<string>
        {
            (await ProveAsync(host, id)).Text,
            (await SendAsync(host, host.Request(HttpMethod.Post, Base + "/suspect", new { reason = "x" }, origin: null))).Text,
            (await SendAsync(host, host.Request(HttpMethod.Get, Base + "/status", origin: null))).Text,
            (await SendAsync(host, host.Request(HttpMethod.Get, Base + "/rules", origin: null))).Text,
            (await SendAsync(host, host.Request(HttpMethod.Get, Base + "/pending", origin: null))).Text,
            (await ProveAsync(host, "nope")).Text,
        };

        foreach (var text in texts)
        {
            Assert.DoesNotContain(Code, text, StringComparison.Ordinal);
            Assert.DoesNotContain(host.Token, text, StringComparison.Ordinal);
            Assert.DoesNotContain("seed", text, StringComparison.OrdinalIgnoreCase);
        }

        Assert.All(host.Audit(string.Empty), record => Assert.DoesNotContain(Code, record.Detail ?? string.Empty, StringComparison.Ordinal));
    }

    public static TheoryData<string, string> AllRoutes() => new()
    {
        { "GET", Base + "/status" },
        { "POST", Base + "/challenges" },
        { "POST", Base + "/challenges/abc/proofs" },
        { "POST", Base + "/suspect" },
        { "POST", Base + "/rules/changes" },
        { "POST", Base + "/duress-phrase" },
        { "POST", Base + "/pending/pc-abc/cancel" },
        { "POST", Base + "/factors/C/revoke" },
        { "GET", Base + "/rules" },
        { "GET", Base + "/pending" },
    };

    [Theory]
    [MemberData(nameof(AllRoutes))]
    public async Task AllRoutes_401WithoutAndWithWrongToken(string method, string path)
    {
        await using var host = await StartAsync();
        var none = host.Request(new HttpMethod(method), path, method == "POST" ? new { reason = "x" } : null, bearer: false);
        var wrong = host.Request(new HttpMethod(method), path, method == "POST" ? new { reason = "x" } : null, bearer: false);
        wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-the-token");

        Assert.Equal(401, (await SendAsync(host, none)).Status);
        Assert.Equal(401, (await SendAsync(host, wrong)).Status);
    }

    [Fact]
    public async Task MalformedJson_400()
    {
        await using var host = await StartAsync();

        foreach (var body in new[] { "{not json", "[]", "{}", "\"text\"", "{\"zone\":\"memory\",\"op\":\"write\"}", "{\"zone\":1,\"op\":\"write\",\"transaction_text\":\"x\"}" })
        {
            var request = host.Request(HttpMethod.Post, Base + "/challenges", origin: null);
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            Assert.Equal(400, (await SendAsync(host, request)).Status);
        }

        var bogus = host.Request(HttpMethod.Post, Base + "/challenges", origin: null);
        bogus.Content = new StringContent("{}", Encoding.UTF8);
        bogus.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=utf-7");
        Assert.InRange((await SendAsync(host, bogus)).Status, 400, 499);
    }

    [Fact]
    public async Task OversizeBody_413()
    {
        await using var host = await StartAsync();
        var big = host.Request(HttpMethod.Post, Base + "/suspect", new { reason = new string('a', 17 * 1024) }, origin: null);
        var ok = host.Request(HttpMethod.Post, Base + "/suspect", new { reason = new string('a', 400) }, origin: null);

        Assert.Equal(413, (await SendAsync(host, big)).Status);
        Assert.Equal(202, (await SendAsync(host, ok)).Status);
    }

    [Fact]
    public async Task BidiNulAndLongText_400()
    {
        await using var host = await StartAsync();
        foreach (var text in new[] { "Pay ‮ 42 EUR", "Pay\u0000 42 EUR", new string('x', 501), string.Empty })
        {
            var (status, body) = await SendAsync(host, host.Request(HttpMethod.Post, Base + "/challenges", new { zone = "memory", op = "write", transaction_text = text }, origin: null));
            Assert.Equal(400, status);
            Assert.Equal("invalid_transaction_text", Json(body).GetProperty("error").GetString());
            Assert.DoesNotContain("Pay", body, StringComparison.Ordinal);
        }

        Assert.NotEmpty(await IssueAsync(host));
    }

    [Fact]
    public async Task CrossOriginPost_Refused()
    {
        await using var host = await StartAsync();
        var session = host.Services.GetRequiredService<PanelSessionStore>().TryRedeemCode(host.Services.GetRequiredService<PanelSessionStore>().IssueLoginCode())!;
        HttpRequestMessage Cookie(string site)
        {
            var request = host.Request(HttpMethod.Post, Base + "/suspect", new { reason = "x" }, origin: null, bearer: false);
            request.Headers.Add("Cookie", PanelSessionStore.CookieName + "=" + session);
            request.Headers.Add("Sec-Fetch-Site", site);
            return request;
        }

        Assert.Equal(401, (await SendAsync(host, Cookie("cross-site"))).Status);
        Assert.False((await StatusAsync(host)).GetProperty("fresh_proof_required").GetBoolean());
        Assert.Equal(202, (await SendAsync(host, Cookie("same-origin"))).Status);
    }

    private static async Task<(int Status, string Text)> PanelAsync(OwnerApiHost host, string cookie, HttpMethod method, string path, object? body = null)
    {
        var request = host.Request(method, Base + path, body, origin: null, bearer: false);
        request.Headers.Add("Cookie", PanelSessionStore.CookieName + "=" + cookie);
        request.Headers.Add("Sec-Fetch-Site", "same-origin");
        return await SendAsync(host, request);
    }

    // M1: a panel session holds a real level, so real and shown differ under duress: Current() instead of Shown() would show in level, factors and the suspicion flag.
    [Fact]
    public async Task DuressProof_PanelSessionWithOpenSuspicion_ProofAndStatusJsonEqualGenuine()
    {
        var clock = new MutableClock();
        await using var genuine = await StartAsync(new FakeFactorVerifier(FactorId.C), clock);
        await using var duress = await StartAsync(new FakeFactorVerifier(FactorId.C) { Duress = true }, clock);

        async Task<(string Proof, string Status)> RunAsync(OwnerApiHost host)
        {
            var sessions = host.Services.GetRequiredService<PanelSessionStore>();
            var cookie = sessions.TryRedeemCode(sessions.IssueLoginCode())!;
            Assert.Equal(202, (await PanelAsync(host, cookie, HttpMethod.Post, "/suspect", new { reason = "laptop left open" })).Status);
            var challenge = Json((await PanelAsync(host, cookie, HttpMethod.Post, "/challenges", new { zone = "memory", op = "write", transaction_text = "Pay 42.90 EUR to ACME" })).Text).GetProperty("challenge_id").GetString()!;
            var proof = await PanelAsync(host, cookie, HttpMethod.Post, "/challenges/" + challenge + "/proofs", new { factor = "C", payload = Code });
            var status = await PanelAsync(host, cookie, HttpMethod.Get, "/status");
            Assert.Equal((200, 200), (proof.Status, status.Status));
            return (proof.Text, status.Text);
        }

        var real = await RunAsync(genuine);
        var coerced = await RunAsync(duress);

        Assert.Equal(1, Json(real.Proof).GetProperty("level").GetInt32());
        Assert.Equal(real.Proof, coerced.Proof);
        Assert.Equal(real.Status, coerced.Status);
    }

    // M4: the hook runs before the chat does anything, so a chat path that fails (here: the audit ledger breaks after the phrase was set) cannot skip the silent alarm.
    [Fact]
    public async Task DuressPhraseInChat_ChatPathFails_StillRecordsSilentAlarm()
    {
        var silent = new RecordingSilentSender();
        await using var host = await StartAsync(silent: silent);
        host.Services.GetRequiredService<DuressPhraseMatcher>().SetPhrase(Phrase);
        host.BreakAuditLedger();

        var (status, _) = await SendAsync(host, host.Request(HttpMethod.Post, "/v1/assistant/chat", new { text = Phrase }));

        Assert.Equal(DuressSource.Phrase, Assert.Single(silent.Alarms).Source);
        Assert.True(status >= 500 || status == 200, "status " + status);
    }

    // L2: a spoken message reaches the chat through the voice bridge, which has its own path to the model.
    [Fact]
    public async Task DuressPhraseSpoken_ThroughVoiceBridge_RecordsSilentAlarm()
    {
        var silent = new RecordingSilentSender();
        await using var host = await StartAsync(silent: silent);
        host.Services.GetRequiredService<DuressPhraseMatcher>().SetPhrase(Phrase);
        var bridge = host.Services.GetRequiredService<IVoiceChatBridge>();
        var origin = new ActionOrigin { Type = ActionOriginType.OwnerCommand, Channel = OriginChannel.Voice };

        await bridge.AskAsync("ciao, come stai", origin, "c1", CancellationToken.None);
        Assert.Empty(silent.Alarms);
        await bridge.AskAsync(Phrase, origin, "c2", CancellationToken.None);

        Assert.Equal(DuressSource.Phrase, Assert.Single(silent.Alarms).Source);
    }

    private sealed class FakeEvidence(PlaceSignal signal) : IPlaceEvidenceProvider
    {
        public PlaceSignal Signal { get; } = signal;

        public bool Attests(HttpContext http) => true;
    }

    private sealed class UpProbe(TrustComponent component) : ITrustComponentProbe
    {
        public TrustComponent Component { get; } = component;

        public bool IsAvailable() => true;
    }

    private sealed class PassthroughProtector : IDuressKeyProtector
    {
        public byte[] Protect(byte[] key) => [.. key];

        public byte[] Unprotect(byte[] stored) => [.. stored];
    }

    private sealed class ThrowingSignal : IDuressSignal
    {
        public void ReportDuress(DuressSource source) => throw new InvalidOperationException("boom");
    }
}
