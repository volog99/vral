using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.AssistantPersona;

/// <summary>Task 048: <c>/v1/assistant/profile*</c> on an in-process Kestrel host built like production.</summary>
[Trait("Category", "Slow")]
public sealed class ProfileEndpointTests : IDisposable
{
    private const string Route = "/v1/assistant/profile";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-profile-api-" + Guid.NewGuid().ToString("n"));

    public ProfileEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private string ProfileFile => Path.Combine(_dataRoot, "profile.json");

    // IDENT1B3: profile.json is frozen after migration (spec sec. 5.3), so the state a write must leave alone is what GET /profile shows plus the identity versions, and profile.json must never appear.
    // An assistant edit needs an active identity to propose against (a first-run identity is never given a genesis by the assistant), so the tests start from an owner profile.
    private static void AssistantProposes(OwnerApiHost host, string name) =>
        host.Services.GetRequiredService<Ryzhuk.Assistant.Core.Profile.ProfileService>().Update(new Ryzhuk.Assistant.Core.Profile.ProfileInput(name, "tu", "diretto", "breve", []), "assistant");

    private string? FileState() => File.Exists(ProfileFile) ? File.ReadAllText(ProfileFile) : null;

    private static int Versions(OwnerApiHost host) => host.Services.GetRequiredService<IdentityStore>().ListVersions(null, 50).Count;

    private async Task<(string View, int Versions, string? File)> StateAsync(OwnerApiHost host)
    {
        var (_, view) = await host.CallAsync(HttpMethod.Get, Route);
        return (view.GetRawText(), Versions(host), FileState());
    }

    private async Task AssertUnchangedAsync(OwnerApiHost host, (string View, int Versions, string? File) before)
    {
        Assert.Equal(before, await StateAsync(host));
        Assert.False(File.Exists(ProfileFile), "profile.json is frozen: it must not be created by a write");
    }

    private static Dictionary<string, object?> Body(object? name = null, object? address = null, object? tone = null, object? style = null, object? traits = null) => new()
    {
        ["name"] = name ?? "Ada",
        ["address"] = address ?? "lei",
        ["tone"] = tone ?? "formale",
        ["style"] = style ?? "breve",
        ["traits"] = traits ?? new[] { "calma" },
    };

    public static TheoryData<Dictionary<string, object?>, string> Invalid()
    {
        var secret = "sk-" + new string('k', 24);
        return new TheoryData<Dictionary<string, object?>, string>
        {
            { Body(name: new string('n', 41)), "invalid_name" },
            { Body(name: "Ada\nRiga"), "invalid_name" },
            { Body(name: "Ada\u0007"), "invalid_name" },
            { Body(name: "Ada <<<x"), "invalid_name" },
            { Body(address: "voi"), "invalid_address" },
            { Body(tone: "sarcastico"), "invalid_tone" },
            { Body(style: "lungo"), "invalid_style" },
            { Body(traits: new[] { "a", "b", "c", "d", "e", "f" }), "invalid_traits" },
            { Body(traits: new[] { secret }), "invalid_traits" },
            { Body(traits: new[] { new string('t', 61) }), "invalid_traits" },
        };
    }

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task InvalidProfile_Rejected(Dictionary<string, object?> body, string code)
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await host.CallAsync(HttpMethod.Get, Route);
        var before = await StateAsync(host);

        var (status, response) = await host.CallAsync(HttpMethod.Put, Route, body);

        Assert.Equal(400, status);
        Assert.Equal(code, response.GetProperty("error").GetString());
        await AssertUnchangedAsync(host, before);
        Assert.DoesNotContain("sk-kkkk", response.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_FirstRun_ReturnsTheDefaultProposal()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);

        var (status, response) = await host.CallAsync(HttpMethod.Get, Route);

        Assert.Equal(200, status);
        Assert.Equal("proposed", response.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, response.GetProperty("error").ValueKind);
        Assert.Equal(JsonValueKind.Null, response.GetProperty("active").ValueKind);
        var profile = response.GetProperty("proposal");
        Assert.Equal("Ryzhuk", profile.GetProperty("name").GetString());
        Assert.Equal("assistant", profile.GetProperty("updated_by").GetString());
        Assert.Equal(2, profile.GetProperty("traits").GetArrayLength());
        Assert.False(File.Exists(ProfileFile));
        Assert.Equal(0, Versions(host));
    }

    [Fact]
    public async Task Put_ByTheOwner_ActivatesTheProfile_AndAcceptActivatesAProposal()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);

        var (_, first) = await host.CallAsync(HttpMethod.Get, Route);
        var (accept, accepted) = await host.CallAsync(HttpMethod.Post, Route + "/accept", new { proposal_hash = first.GetProperty("proposal_hash").GetString() });
        Assert.Equal(200, accept);
        Assert.Equal("active", accepted.GetProperty("status").GetString());
        var (again, conflict) = await host.CallAsync(HttpMethod.Post, Route + "/accept");
        Assert.Equal(409, again);
        Assert.Equal("no_proposal", conflict.GetProperty("error").GetString());

        var (put, saved) = await host.CallAsync(HttpMethod.Put, Route, Body(name: "Àdà"));
        Assert.Equal(200, put);
        Assert.Equal("active", saved.GetProperty("status").GetString());
        Assert.Equal("owner", saved.GetProperty("active").GetProperty("updated_by").GetString());
        Assert.Equal(JsonValueKind.Null, saved.GetProperty("proposal").ValueKind);
        var (_, read) = await host.CallAsync(HttpMethod.Get, Route);
        Assert.Equal("Àdà", read.GetProperty("active").GetProperty("name").GetString());
        Assert.Equal(2, Versions(host));
        Assert.False(File.Exists(ProfileFile));
    }

    [Fact]
    public async Task Accept_WithStaleOrMissingHash_Is409_Audited_AndAcceptsNothing()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await host.CallAsync(HttpMethod.Put, Route, Body(name: "Attivo"));
        AssistantProposes(host, "Bea");
        var (_, seen) = await host.CallAsync(HttpMethod.Get, Route);
        var staleHash = seen.GetProperty("proposal_hash").GetString();
        AssistantProposes(host, "Nova");
        var before = await StateAsync(host);

        var (stale, staleBody) = await host.CallAsync(HttpMethod.Post, Route + "/accept", new { proposal_hash = staleHash });
        var (missing, missingBody) = await host.CallAsync(HttpMethod.Post, Route + "/accept");
        var (empty, _) = await host.CallAsync(HttpMethod.Post, Route + "/accept", new { proposal_hash = "" });

        Assert.Equal((409, 409, 409), (stale, missing, empty));
        Assert.Equal("proposal_changed", staleBody.GetProperty("error").GetString());
        Assert.Equal("proposal_changed", missingBody.GetProperty("error").GetString());
        Assert.Contains("La proposta è cambiata", staleBody.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain(staleHash!, staleBody.ToString() + missingBody, StringComparison.Ordinal);
        await AssertUnchangedAsync(host, before);
        Assert.Equal(3, host.Audit("profile.refused").Count);
        var (_, view) = await host.CallAsync(HttpMethod.Get, Route);
        Assert.Equal("Attivo", view.GetProperty("active").GetProperty("name").GetString());
        Assert.Equal("Nova", view.GetProperty("proposal").GetProperty("name").GetString());
    }

    [Fact]
    public async Task Get_ReturnsBothSlots_AfterAnAssistantProposalOverAnActiveProfile()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await host.CallAsync(HttpMethod.Put, Route, Body(name: "Ada"));
        AssistantProposes(host, "Nova");

        var (_, view) = await host.CallAsync(HttpMethod.Get, Route);

        Assert.Equal("active", view.GetProperty("status").GetString());
        Assert.Equal("Ada", view.GetProperty("active").GetProperty("name").GetString());
        Assert.Equal("Nova", view.GetProperty("proposal").GetProperty("name").GetString());
        var (accept, accepted) = await host.CallAsync(HttpMethod.Post, Route + "/accept", new { proposal_hash = view.GetProperty("proposal_hash").GetString() });
        Assert.Equal(200, accept);
        Assert.Equal("Nova", accepted.GetProperty("active").GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, accepted.GetProperty("proposal").ValueKind);
    }

    [Fact]
    public async Task NonOwnerOrigins_Get403_OnEveryRoute_AndNothingChanges()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await host.CallAsync(HttpMethod.Get, Route);
        var before = await StateAsync(host);

        var expected = 0;
        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            foreach (var (method, path, body) in new (HttpMethod, string, object?)[] { (HttpMethod.Get, Route, null), (HttpMethod.Put, Route, Body()), (HttpMethod.Post, Route + "/accept", null) })
            {
                var (status, _) = await host.CallAsync(method, path, body, origin);
                Assert.True(status == 403, $"{method} {path} as {origin}: {status}");
                expected++;
            }
        }

        await AssertUnchangedAsync(host, before);
        var denied = host.Audit("profile.denied");
        Assert.Equal(expected, denied.Count);
        Assert.All(denied, r => Assert.Equal("deny", r.Outcome));
    }

    [Fact]
    public async Task MissingOrWrongToken_Gets401()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);

        foreach (var (method, path) in new[] { (HttpMethod.Get, Route), (HttpMethod.Put, Route), (HttpMethod.Post, Route + "/accept") })
        {
            using var none = await host.SendAsync(host.Request(method, path, bearer: false));
            Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
            var wrong = host.Request(method, path);
            wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");
            using var rejected = await host.SendAsync(wrong);
            Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        }
    }

    [Fact]
    public async Task EmergencyStop_Gives409_OnWrites_AndTheReadStillWorks()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await host.CallAsync(HttpMethod.Get, Route);
        var before = await StateAsync(host);
        host.Services.GetRequiredService<CapabilityEmergencyStop>().Engage();

        var (put, putBody) = await host.CallAsync(HttpMethod.Put, Route, Body());
        var (accept, acceptBody) = await host.CallAsync(HttpMethod.Post, Route + "/accept");
        var (get, _) = await host.CallAsync(HttpMethod.Get, Route);

        Assert.Equal((409, 409, 200), (put, accept, get));
        Assert.Equal("emergency_stop", putBody.GetProperty("error").GetString());
        Assert.Equal("emergency_stop", acceptBody.GetProperty("error").GetString());
        await AssertUnchangedAsync(host, before);
        Assert.Equal(2, host.Audit("profile.refused").Count);
    }

    [Fact]
    public async Task Audit_HoldsFieldNamesOnly_NeverValues()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await host.CallAsync(HttpMethod.Get, Route);

        await host.CallAsync(HttpMethod.Put, Route, Body(name: "NomeUnicoRiservato", traits: new[] { "tratto-unico-riservato" }));
        await host.CallAsync(HttpMethod.Put, Route, Body(name: "x\ny-rifiutato-unico"));

        // The owner write on a first run is the identity genesis, audited as identity.genesis_created (ids only); the refused write is audited as profile.refused.
        var records = host.Audit("profile.").Concat(host.Audit("identity.")).ToList();
        Assert.Single(records, r => r.Action == "identity.genesis_created");
        Assert.Contains(records, r => r.Action == "profile.refused");
        Assert.All(records, r =>
        {
            var text = r.Detail + "|" + r.Reason;
            Assert.DoesNotContain("NomeUnicoRiservato", text, StringComparison.Ordinal);
            Assert.DoesNotContain("tratto-unico-riservato", text, StringComparison.Ordinal);
            Assert.DoesNotContain("rifiutato-unico", text, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task FailingAudit_Gives503_AndLeavesTheFileUnchanged()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await host.CallAsync(HttpMethod.Get, Route);
        var before = await StateAsync(host);
        host.BreakAuditLedger();

        var (status, _) = await host.CallAsync(HttpMethod.Put, Route, Body(name: "NonDeveRestare"));

        Assert.Equal(503, status);
        await AssertUnchangedAsync(host, before);
    }

    [Fact]
    public async Task CorruptFile_GetReportsProfileFileInvalid_AndAPutRepairsIt()
    {
        File.WriteAllText(ProfileFile, "{ broken");
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);

        var (status, response) = await host.CallAsync(HttpMethod.Get, Route);
        Assert.Equal(200, status);
        Assert.Equal("profile_file_invalid", response.GetProperty("error").GetString());
        var (accept, _) = await host.CallAsync(HttpMethod.Post, Route + "/accept");
        Assert.Equal(409, accept);
        Assert.Equal("{ broken", File.ReadAllText(ProfileFile));

        var (put, _) = await host.CallAsync(HttpMethod.Put, Route, Body());
        Assert.Equal(200, put);
        var (_, repaired) = await host.CallAsync(HttpMethod.Get, Route);
        Assert.Equal(JsonValueKind.Null, repaired.GetProperty("error").ValueKind);
        Assert.Equal("{ broken", File.ReadAllText(ProfileFile));
        Assert.Equal(1, Versions(host));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"name":"Ada"}""")]
    [InlineData("""{"name":5,"address":"tu","tone":"cordiale","style":"breve","traits":[]}""")]
    [InlineData("""{"name":"Ada","address":"tu","tone":"cordiale","style":"breve","traits":"calma"}""")]
    [InlineData("﻿{\"name\":\"Ada\"")]
    public async Task MalformedBody_Gives400_NeverAn500(string json)
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var request = host.Request(HttpMethod.Put, Route);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await host.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(File.Exists(ProfileFile));
        Assert.Equal(0, Versions(host));
    }

    [Fact]
    public async Task OversizeBogusCharsetAndWrongContentType_AreRefusedCleanly()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);

        var huge = host.Request(HttpMethod.Put, Route);
        huge.Content = new StringContent("{\"name\":\"" + new string('n', 70 * 1024) + "\"}", Encoding.UTF8, "application/json");
        using var tooLarge = await host.SendAsync(huge);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);

        var chunked = host.Request(HttpMethod.Put, Route);
        chunked.Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes("{\"name\":\"" + new string('n', 70 * 1024) + "\"}")));
        chunked.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        chunked.Headers.TransferEncodingChunked = true;
        using var tooLargeChunked = await host.SendAsync(chunked);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLargeChunked.StatusCode);

        var utf7 = host.Request(HttpMethod.Put, Route);
        utf7.Content = new StringContent("{}", Encoding.UTF8);
        utf7.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=utf-7");
        using var badCharset = await host.SendAsync(utf7);
        Assert.Equal(HttpStatusCode.BadRequest, badCharset.StatusCode);

        var text = host.Request(HttpMethod.Put, Route);
        text.Content = new StringContent(JsonSerializer.Serialize(Body()), Encoding.UTF8, "text/plain");
        using var wrongType = await host.SendAsync(text);
        // A non-JSON media type is refused up front with 415 (framework behaviour, as on the other routes); a bad charset stays 400.
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongType.StatusCode);
        Assert.False(File.Exists(ProfileFile));
        Assert.Equal(0, Versions(host));
    }

    [Theory]
    [InlineData("not json eco-rifiutato")]
    [InlineData("""["eco-rifiutato"]""")]
    [InlineData("""{"proposal_hash":5,"eco-rifiutato":1}""")]
    [InlineData("""{"proposal_hash":{"eco-rifiutato":"y"}}""")]
    [InlineData("{\"proposal_hash\":\"ab\u0000eco-rifiutato\"}")]
    [InlineData("﻿{\"proposal_hash\":\"eco-rifiutato\"")]
    public async Task Accept_MalformedBody_Gives400_NeverAn500(string json)
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await host.CallAsync(HttpMethod.Put, Route, Body(name: "Attivo"));
        AssistantProposes(host, "Nova");
        var before = await StateAsync(host);
        var request = host.Request(HttpMethod.Post, Route + "/accept");
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await host.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertUnchangedAsync(host, before);
        Assert.DoesNotContain("eco-rifiutato", text, StringComparison.Ordinal);
        Assert.Empty(host.Audit("profile.accepted"));
    }

    [Fact]
    public async Task Accept_OversizeBogusCharsetAndWrongContentType_AreRefusedCleanly()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await host.CallAsync(HttpMethod.Put, Route, Body(name: "Attivo"));
        AssistantProposes(host, "Bea");
        var (_, seen) = await host.CallAsync(HttpMethod.Get, Route);
        AssistantProposes(host, "Nova");
        var (_, stored) = await host.CallAsync(HttpMethod.Get, Route);
        var hash = stored.GetProperty("proposal_hash").GetString()!;
        Assert.NotEqual(seen.GetProperty("proposal_hash").GetString(), hash);
        var before = await StateAsync(host);
        var padded = "{\"proposal_hash\":\"" + hash + "\",\"pad\":\"" + new string('n', 70 * 1024) + "\"}";
        var valid = JsonSerializer.Serialize(new { proposal_hash = hash });

        var huge = host.Request(HttpMethod.Post, Route + "/accept");
        huge.Content = new StringContent(padded, Encoding.UTF8, "application/json");
        using var tooLarge = await host.SendAsync(huge);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);

        var chunked = host.Request(HttpMethod.Post, Route + "/accept");
        chunked.Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(padded)));
        chunked.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        chunked.Headers.TransferEncodingChunked = true;
        using var tooLargeChunked = await host.SendAsync(chunked);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLargeChunked.StatusCode);

        foreach (var charset in new[] { "utf-7", "x-bogus" })
        {
            var bogus = host.Request(HttpMethod.Post, Route + "/accept");
            bogus.Content = new StringContent(valid, Encoding.UTF8);
            bogus.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=" + charset);
            using var badCharset = await host.SendAsync(bogus);
            Assert.Equal(HttpStatusCode.BadRequest, badCharset.StatusCode);
        }

        var text = host.Request(HttpMethod.Post, Route + "/accept");
        text.Content = new StringContent(valid, Encoding.UTF8, "text/plain");
        using var wrongType = await host.SendAsync(text);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongType.StatusCode);

        await AssertUnchangedAsync(host, before);
        Assert.Empty(host.Audit("profile.accepted"));
    }

    [Fact]
    public async Task Accept_EscapedControlCharsInHash_AreRefused_NotEchoed_AndAcceptNothing()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await host.CallAsync(HttpMethod.Put, Route, Body(name: "Attivo"));
        AssistantProposes(host, "Nova");
        var before = await StateAsync(host);

        // Valid JSON whose string holds control chars: it can never equal a hash, so it is the stale-hash refusal (409), not a parse error.
        var (status, response) = await host.CallAsync(HttpMethod.Post, Route + "/accept", new { proposal_hash = "ab\u0000\u0007\r\ncd-eco-rifiutato" });

        Assert.Equal(409, status);
        Assert.Equal("proposal_changed", response.GetProperty("error").GetString());
        Assert.DoesNotContain("eco-rifiutato", response.GetRawText(), StringComparison.Ordinal);
        await AssertUnchangedAsync(host, before);
        Assert.Empty(host.Audit("profile.accepted"));
        Assert.Single(host.Audit("profile.refused"));
    }

    [Fact]
    public async Task Accept_StaleHash_WithFailingAudit_IsStillRefused_AndAcceptsNothing()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await host.CallAsync(HttpMethod.Put, Route, Body(name: "Attivo"));
        AssistantProposes(host, "Bea");
        var (_, seen) = await host.CallAsync(HttpMethod.Get, Route);
        var staleHash = seen.GetProperty("proposal_hash").GetString();
        AssistantProposes(host, "Nova");
        var before = await StateAsync(host);
        host.BreakAuditLedger();

        var (status, response) = await host.CallAsync(HttpMethod.Post, Route + "/accept", new { proposal_hash = staleHash });

        // ProfileService.Refuse keeps the refusal when its audit write fails ("a failing audit does not hide the refusal"): 409, never an accept.
        Assert.Equal(409, status);
        Assert.Equal("proposal_changed", response.GetProperty("error").GetString());
        await AssertUnchangedAsync(host, before);
    }

    [Fact]
    public async Task Accept_ValidHash_WithFailingAudit_Gives503_AndLeavesTheFileUnchanged()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await host.CallAsync(HttpMethod.Put, Route, Body(name: "Attivo"));
        AssistantProposes(host, "Nova");
        var (_, seen) = await host.CallAsync(HttpMethod.Get, Route);
        var before = await StateAsync(host);
        host.BreakAuditLedger();

        var (status, _) = await host.CallAsync(HttpMethod.Post, Route + "/accept", new { proposal_hash = seen.GetProperty("proposal_hash").GetString() });

        Assert.Equal(503, status);
        await AssertUnchangedAsync(host, before);
    }

    [Fact]
    public async Task ReplayedPut_IsIdempotent_AndLeavesOneActiveProfile()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);

        var (first, _) = await host.CallAsync(HttpMethod.Put, Route, Body());
        var (second, _) = await host.CallAsync(HttpMethod.Put, Route, Body());

        Assert.Equal((200, 200), (first, second));
        // The first PUT is the genesis; the identical replay changes nothing: no new version, no second genesis, no decision.
        Assert.Equal(1, Versions(host));
        Assert.Single(host.Audit("identity.genesis_created"));
        Assert.Empty(host.Audit("identity.decided"));
        var (_, view) = await host.CallAsync(HttpMethod.Get, Route);
        Assert.Equal("Ada", view.GetProperty("active").GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, view.GetProperty("proposal").ValueKind);
        Assert.False(File.Exists(ProfileFile));
    }
}
