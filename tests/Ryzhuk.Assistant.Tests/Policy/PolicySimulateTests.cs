using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Policy;

/// <summary>
/// POLICYSIM1 («Prova un permesso»): GET /v1/assistant/policies/simulate answers what the real gate would decide now, with no
/// execution and no state change. The expected values come from the REAL call path (ControlPlaneGate -> AssistantService.EvaluateForGate),
/// never from a second copy of the rules.
/// </summary>
[Trait("Category", "Slow")]
public sealed class PolicySimulateTests : IAsyncLifetime
{
    private const string Simulate = "/v1/assistant/policies/simulate";
    private const string NotEnforcedItalian = "Questo permesso non ha ancora un controllo reale: per sicurezza è sempre negato";

    private string _dataRoot = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-polsim-" + Guid.NewGuid().ToString("n"));
        _app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await _app.StartAsync();

        var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        _token = _app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        _client = new HttpClient { BaseAddress = new Uri(addresses.First()) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }

    private AssistantService Service => _app.Services.GetRequiredService<AssistantService>();

    private Task<HttpResponseMessage> GetAsync(string query, string? token = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Simulate + query);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? _token);
        return _client.SendAsync(request);
    }

    private async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string Wire(PolicyOutcome outcome) => outcome switch
    {
        PolicyOutcome.Allow => "allow",
        PolicyOutcome.Deny => "deny",
        PolicyOutcome.RequireApproval => "require_approval",
        _ => "sandbox_only",
    };

    private static RiskClass RiskOf(string risk) => risk switch
    {
        "low" => RiskClass.G0Observation,
        "medium" => RiskClass.G2ReversibleExperiment,
        "high" => RiskClass.G3ControlledChange,
        _ => RiskClass.G4CriticalAction,
    };

    private static ActionOrigin OriginOf(string origin) => origin switch
    {
        "owner_command" => ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession),
        "self_initiative" => new ActionOrigin { Type = ActionOriginType.SelfInitiative },
        _ => new ActionOrigin { Type = ActionOriginType.UntrustedContent, SourceRef = "simulation" },
    };

    // Same permission matrix and same default mode of the host; "level change" cases move the autonomy mode first.
    public static IEnumerable<object[]> Cases() =>
    [
        ["write_files", "owner_command", "medium", AutonomyMode.Supervised, false],
        ["write_files", "self_initiative", "medium", AutonomyMode.Supervised, false],
        ["write_files", "untrusted_content", "high", AutonomyMode.Supervised, false],
        ["write_files", "owner_command", "critical", AutonomyMode.Supervised, false],
        ["write_files", "owner_command", "medium", AutonomyMode.Locked, false],
        ["execute_commands", "owner_command", "low", AutonomyMode.Locked, false],
        ["network_access", "owner_command", "medium", AutonomyMode.SafeMode, false],
        ["governor_manage", "self_initiative", "medium", AutonomyMode.Mission, false],
        ["write_files", "owner_command", "medium", AutonomyMode.Manual, false],
        ["write_files", "owner_command", "medium", AutonomyMode.Sandbox, false],
        ["write_files", "owner_command", "medium", AutonomyMode.Supervised, true],
        ["delete_files", "owner_command", "medium", AutonomyMode.Supervised, false],
    ];

    // Scope of the equivalence (review M1): this compares the simulation with the EvaluateForGate path only (ControlPlaneGate, executors, chat
    // actions). AutonomyGuard.Decide (capability approval, step risk flags) is a different real path: the response says so in simulated_path,
    // assumptions and note_it (PolicySimulate_ReportsPathAndAssumptions), and the guard is not driven here.
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task PolicySimulate_MatchesRealDecision(string permission, string origin, string risk, AutonomyMode mode, bool permissionOff)
    {
        var owner = ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli);
        var patch = new ConfigPatch
        {
            AutonomyMode = mode,
            Permissions = permissionOff ? new Dictionary<string, PermissionEntry> { [permission] = new() { State = PermissionToggle.Off } } : null,
        };
        Assert.Equal(PolicyOutcome.Allow, Service.PatchConfig(patch, owner, "polsim-setup").Decision!.Decision);

        var gate = _app.Services.GetRequiredService<ControlPlaneGate>();
        var real = await gate.ExecuteAsync(
            new GateRequest
            {
                Origin = OriginOf(origin),
                Capability = permission,
                RiskClass = RiskOf(risk),
                InScope = true,
                ActionName = "polsim.compare",
                CorrelationId = "polsim-real",
                ResourceRef = "policy:simulate",
                PendingActionKind = "polsim.compare",
                PayloadJson = "{}",
            },
            () => Task.FromResult<object?>(null));

        var response = await GetAsync($"?permission={permission}&origin={origin}&risk={risk}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonAsync(response);

        Assert.Equal(Wire(real.Decision.Decision), body.GetProperty("decision").GetString());
        Assert.Equal(permission, body.GetProperty("permission").GetString());
        Assert.Equal(origin, body.GetProperty("origin").GetString());
        Assert.Equal(risk, body.GetProperty("risk").GetString());
        Assert.Equal(real.Decision.AutonomyMode!.Value == AutonomyMode.SafeMode ? "safe_mode" : real.Decision.AutonomyMode.Value.ToString().ToLowerInvariant(), body.GetProperty("mode").GetString());
        // The host omits null fields: an absent required_approval means "none".
        Assert.Equal(real.Decision.RequiredApproval, body.TryGetProperty("required_approval", out var approval) ? approval.GetString() : null);
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("reason_it").GetString()));
    }

    [Fact]
    public async Task PolicySimulate_ProductionDefaults_OwnerWriteIsAllowedAndEnforced()
    {
        var body = await JsonAsync(await GetAsync("?permission=write_files&origin=owner_command"));

        Assert.Equal("allow", body.GetProperty("decision").GetString());
        Assert.True(body.GetProperty("enforced").GetBoolean());
        Assert.Equal("medium", body.GetProperty("risk").GetString());
    }

    [Fact]
    public async Task PolicySimulate_NotYetEnforced_DeniedAndMarked()
    {
        Assert.NotEmpty(PermissionCatalog.NotYetEnforced);
        foreach (var permission in PermissionCatalog.NotYetEnforced)
        {
            var body = await JsonAsync(await GetAsync($"?permission={permission}&origin=owner_command&risk=low"));

            Assert.Equal("deny", body.GetProperty("decision").GetString());
            Assert.False(body.GetProperty("enforced").GetBoolean());
            Assert.Equal(NotEnforcedItalian, body.GetProperty("reason_it").GetString());
        }
    }

    [Fact]
    public async Task PolicySimulate_NoSideEffects()
    {
        var audit = _app.Services.GetRequiredService<AuditLedger>();
        var approvals = _app.Services.GetRequiredService<ApprovalsService>();

        // The replication send loop writes its first-round record (audit_replication.purge) whenever it gets scheduled: the baseline is taken after it (STAB12).
        var baseline = await AuditBaseline.TakeAsync(_app.Services);

        var configBefore = JsonSerializer.Serialize(Service.GetConfig(), RyzhukJson.Options);
        var policyAuditBefore = audit.ReadAll().Count(r => r.Action.StartsWith("policy", StringComparison.Ordinal));
        var approvalsBefore = approvals.ListAll().Count;

        string[] queries =
        [
            "?permission=write_files&origin=self_initiative&risk=high",
            "?permission=delete_files&origin=owner_command",
            "?permission=governor_manage&origin=untrusted_content&risk=critical",
            "?permission=write_files&origin=bogus",
        ];
        for (var i = 0; i < 20; i++)
        {
            (await GetAsync(queries[i % queries.Length])).Dispose();
        }

        Assert.Equal(configBefore, JsonSerializer.Serialize(Service.GetConfig(), RyzhukJson.Options));
        Assert.Equal(policyAuditBefore, audit.ReadAll().Count(r => r.Action.StartsWith("policy", StringComparison.Ordinal)));
        var newRecords = baseline.DescribeHandler();
        Assert.True(newRecords.Length == 0, "the simulation wrote audit records: " + string.Join("; ", newRecords));
        Assert.Equal(approvalsBefore, approvals.ListAll().Count);
    }

    [Theory]
    [InlineData("?permission=nonexistent_permission&origin=owner_command", "invalid_permission")]
    [InlineData("?origin=owner_command", "invalid_permission")]
    [InlineData("?permission=write_files&origin=peer", "invalid_origin")]
    [InlineData("?permission=write_files", "invalid_origin")]
    [InlineData("?permission=write_files&origin=owner_command&risk=extreme", "invalid_risk")]
    public async Task PolicySimulate_BadInput_AndUnauthorized_BadInputCodes(string query, string code)
    {
        var response = await GetAsync(query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, (await JsonAsync(response)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task PolicySimulate_ReportsPathAndAssumptions()
    {
        var owner = await JsonAsync(await GetAsync("?permission=write_files&origin=owner_command"));
        Assert.Equal("control_plane_gate", owner.GetProperty("simulated_path").GetString());
        string[] fixedFacts = ["in_scope=true", "irreversible_external=false", "untainted", "channel=owner_session"];
        Assert.Equal(fixedFacts, owner.GetProperty("assumptions").EnumerateArray().Select(a => a.GetString()).ToArray());
        // allow on this path: other real checks can still ask or deny, and the answer says so.
        Assert.Equal("allow", owner.GetProperty("decision").GetString());
        Assert.Contains("potrebbe", owner.GetProperty("note_it").GetString(), StringComparison.Ordinal);

        var self = await JsonAsync(await GetAsync("?permission=execute_commands&origin=self_initiative&risk=low"));
        Assert.Equal("control_plane_gate", self.GetProperty("simulated_path").GetString());
        Assert.Equal(fixedFacts, self.GetProperty("assumptions").EnumerateArray().Select(a => a.GetString()).ToArray());
        var selfNote = self.GetProperty("note_it").GetString()!;
        Assert.Contains("da solo", selfNote, StringComparison.Ordinal);
        Assert.Contains("guardia", selfNote, StringComparison.Ordinal);
        Assert.Contains("approvat", selfNote, StringComparison.Ordinal);

        // A deny of an owner command needs no caveat: nothing is claimed beyond what the gate says.
        Assert.Equal(PolicyOutcome.Allow, Service.PatchConfig(new ConfigPatch { AutonomyMode = AutonomyMode.Locked }, ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli), "polsim-note").Decision!.Decision);
        var denied = await JsonAsync(await GetAsync("?permission=write_files&origin=owner_command"));
        Assert.Equal("deny", denied.GetProperty("decision").GetString());
        Assert.False(denied.TryGetProperty("note_it", out _));
    }

    [Fact]
    public async Task PolicySimulate_NotYetEnforced_FixedTextEvenWhenPaused()
    {
        var owner = ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli);
        Assert.False(Service.Start(owner, "polsim-start").Conflict);
        Assert.False(Service.Pause(owner, "polsim-pause").Conflict);
        Assert.Equal(AssistantState.Paused, Service.GetStatus().State);

        foreach (var permission in PermissionCatalog.NotYetEnforced)
        {
            var body = await JsonAsync(await GetAsync($"?permission={permission}&origin=owner_command&risk=low"));

            Assert.Equal("deny", body.GetProperty("decision").GetString());
            Assert.False(body.GetProperty("enforced").GetBoolean());
            Assert.Equal(NotEnforcedItalian, body.GetProperty("reason_it").GetString());
        }

        // An enforced permission keeps the paused sentence.
        var paused = await JsonAsync(await GetAsync("?permission=write_files&origin=owner_command"));
        Assert.Contains("pausa", paused.GetProperty("reason_it").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("?permission=write_files&permission=write_files&origin=owner_command")]
    [InlineData("?permission=write_files&origin=owner_command&origin=chat")]
    [InlineData("?permission=write_files&origin=owner_command&risk=low&risk=high")]
    public async Task PolicySimulate_DuplicateParameter_400(string query)
    {
        var response = await GetAsync(query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("duplicate_parameter", (await JsonAsync(response)).GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("low")]
    [InlineData("medium")]
    [InlineData("high")]
    [InlineData("critical")]
    public async Task PolicySimulate_UntrustedContent_HasOriginNote(string risk)
    {
        var body = await JsonAsync(await GetAsync($"?permission=write_files&origin=untrusted_content&risk={risk}"));
        var decision = body.GetProperty("decision").GetString();

        // Whatever the gate says, untrusted content also meets real untrusted-data checks this answer does not run.
        var note = body.GetProperty("note_it").GetString()!;
        Assert.True(note.Contains("non fidat", StringComparison.Ordinal), $"decision={decision} note={note}");
        Assert.True(note.Contains("non lo verifica", StringComparison.Ordinal), $"decision={decision} note={note}");
        Assert.True(note.Contains("contenuti non fidati", StringComparison.Ordinal), $"decision={decision} note={note}");
    }

    [Fact]
    public async Task PolicySimulate_UntrustedContent_NonDenyOutcomeExistsAndIsNoted()
    {
        var seen = new List<string>();
        foreach (var risk in new[] { "low", "medium", "high", "critical" })
        {
            foreach (var permission in new[] { "write_files", "read_files", "execute_commands" })
            {
                var body = await JsonAsync(await GetAsync($"?permission={permission}&origin=untrusted_content&risk={risk}"));
                var decision = body.GetProperty("decision").GetString();
                if (decision is "allow" or "require_approval")
                {
                    seen.Add(decision);
                    Assert.Contains("contenuti non fidati", body.GetProperty("note_it").GetString(), StringComparison.Ordinal);
                }
            }
        }

        Assert.NotEmpty(seen);
    }

    // Distinct phrase of the origin note of each non-owner origin. A new ActionOriginType value has no entry here and fails the test below.
    private static readonly Dictionary<ActionOriginType, string?> OriginNotePhrase = new()
    {
        [ActionOriginType.OwnerCommand] = null,
        [ActionOriginType.SelfInitiative] = "guardia dell'autonomia",
        [ActionOriginType.UntrustedContent] = "contenuti non fidati",
    };

    private static string WireOf(ActionOriginType origin) => origin switch
    {
        ActionOriginType.OwnerCommand => "owner_command",
        ActionOriginType.SelfInitiative => "self_initiative",
        ActionOriginType.UntrustedContent => "untrusted_content",
        _ => throw new InvalidOperationException($"origin {origin} has no wire name in the test"),
    };

    [Fact]
    public async Task PolicySimulate_OriginNote_PerOrigin()
    {
        foreach (var origin in Enum.GetValues<ActionOriginType>())
        {
            Assert.True(OriginNotePhrase.TryGetValue(origin, out var phrase), $"origin {origin} has no expected origin note: add it to the simulation and to OriginNotePhrase");
            var body = await JsonAsync(await GetAsync($"?permission=write_files&origin={WireOf(origin)}"));
            body.TryGetProperty("note_it", out var noteElement);
            var note = noteElement.ValueKind == JsonValueKind.String ? noteElement.GetString()! : string.Empty;

            foreach (var other in OriginNotePhrase.Where(p => p.Value is not null))
            {
                var has = note.Contains(other.Value!, StringComparison.Ordinal);
                Assert.True(has == (other.Key == origin), $"origin={origin} checked phrase of {other.Key}: present={has} note={note}");
            }
        }
    }

    [Fact]
    public async Task PolicySimulate_Deny_NoteConsistentAcrossNonOwnerOrigins()
    {
        Assert.Equal(PolicyOutcome.Allow, Service.PatchConfig(new ConfigPatch { AutonomyMode = AutonomyMode.Locked }, ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli), "polsim-deny-note").Decision!.Decision);

        // Decision: the origin note is kept on a deny of a non-owner origin (the real autonomy guard / untrusted-data checks run on top of the
        // simulated gate for those origins even when it denies); an owner command deny stays without note.
        var notes = new Dictionary<ActionOriginType, string?>();
        foreach (var origin in Enum.GetValues<ActionOriginType>())
        {
            var body = await JsonAsync(await GetAsync($"?permission=write_files&origin={WireOf(origin)}"));
            Assert.Equal("deny", body.GetProperty("decision").GetString());
            notes[origin] = body.TryGetProperty("note_it", out var n) ? n.GetString() : null;
        }

        Assert.Null(notes[ActionOriginType.OwnerCommand]);
        foreach (var origin in Enum.GetValues<ActionOriginType>().Where(o => o != ActionOriginType.OwnerCommand))
        {
            Assert.False(string.IsNullOrEmpty(notes[origin]), $"deny note missing for {origin}");
            Assert.Contains(OriginNotePhrase[origin]!, notes[origin], StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("?permission=write_files&origin=UNTRUSTED_CONTENT", "invalid_origin", "UNTRUSTED_CONTENT")]
    [InlineData("?permission=write_files&origin=Self_Initiative", "invalid_origin", "Self_Initiative")]
    [InlineData("?permission=write_files&origin=bogus_origin_zz", "invalid_origin", "bogus_origin_zz")]
    [InlineData("?permission=write_files&origin=", "invalid_origin", "origin=")]
    [InlineData("?permission=write_files&origin=untrusted_content&origin=owner_command", "duplicate_parameter", "owner_command")]
    [InlineData("?permission=write_files&origin=zzfirst&origin=zzsecond", "duplicate_parameter", "zzfirst")]
    public async Task PolicySimulate_HostileOrigin_NoNoteNoEcho(string query, string code, string echo)
    {
        var response = await GetAsync(query);
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, (await JsonAsync(response)).GetProperty("error").GetString());
        Assert.DoesNotContain("note_it", text, StringComparison.Ordinal);
        Assert.DoesNotContain(echo, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PolicySimulate_BadInput_AndUnauthorized()
    {
        var longInput = new string('x', 300);
        foreach (var query in new[] { $"?permission={longInput}&origin=owner_command", $"?permission=write_files&origin={longInput}", $"?permission=write_files&origin=owner_command&risk={longInput}", "?permission=a%00b%0d%0a&origin=owner_command" })
        {
            var response = await GetAsync(query);
            var text = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.DoesNotContain(new string('x', 65), text, StringComparison.Ordinal);
            Assert.DoesNotContain("\u0000", text, StringComparison.Ordinal);
        }

        var anonymous = await _client.GetAsync(Simulate + "?permission=write_files&origin=owner_command");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var wrong = await GetAsync("?permission=write_files&origin=owner_command", token: "not-the-owner-token");
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.DoesNotContain(_token, await wrong.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
