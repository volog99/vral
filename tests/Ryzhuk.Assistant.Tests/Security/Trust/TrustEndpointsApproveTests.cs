using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>TRUST10B2: the approval and mission approve routes ask the zone check before they run, and the approved content is re-checked at the approve itself.</summary>
public sealed partial class TrustEndpointsTests
{
    private const string ApprovalsBase = "/v1/assistant/approvals";
    private const string MissionsBase = "/v1/assistant/missions";
    private const string ActionKind = "memory.test";
    private const string PayloadOne = "{\"text\":\"alpha\"}";
    private const string PayloadTwo = "{\"text\":\"beta\"}";

    /// <summary>Wraps the real authorizer; <see cref="AfterAllowed"/> runs once right after an Allowed decision (the window between the zone check and the approve).</summary>
    private sealed class AfterAllowedAuthorizer(IZoneAuthorizer inner) : IZoneAuthorizer
    {
        public Action? AfterAllowed { get; set; }

        public ZoneAuthorization Authorize(string zone, ZoneOperation op, AuthorizationContext ctx)
        {
            var result = inner.Authorize(zone, op, ctx);
            if (result is ZoneAuthorization.Decided { Decision: ZoneDecision.Allowed } && AfterAllowed is { } hook)
            {
                AfterAllowed = null;
                hook();
            }

            return result;
        }
    }

    private sealed class ApproveFixture(OwnerApiHost host)
    {
        public OwnerApiHost Host { get; } = host;

        public AfterAllowedAuthorizer Zones { get; } = (AfterAllowedAuthorizer)host.Services.GetRequiredService<IZoneAuthorizer>();

        public int Runs;

        public ApprovalItemDto Approval(string id) => Host.Services.GetRequiredService<ApprovalsService>().Get(id)!;

        public MissionRecord Mission(string id) => Host.Services.GetRequiredService<MissionStore>().Get(id)!;
    }

    private async Task<ApproveFixture> StartApproveAsync(bool enforce)
    {
        var host = await StartAsync(new FakeFactorVerifier(FactorId.C), verifiers: [new FakeFactorVerifier(FactorId.A), new FakeFactorVerifier(FactorId.B)], componentsUp: true, configure: services =>
        {
            // Production has no user-presence signer and no anchor yet: Enforce can only be switched on with fakes.
            services.AddSingleton<IRuleSetSigner>(new FakeRuleSetSigner(SignerAssurance.UserPresence, "up-key"));
            services.RemoveAll<IRuleVersionAnchor>();
            services.AddSingleton<IRuleVersionAnchor>(new FakeRuleVersionAnchor());
            services.AddSingleton(sp => new AfterAllowedAuthorizer(sp.GetRequiredService<ZoneAuthorizer>()));
            services.RemoveAll<IZoneAuthorizer>();
            services.AddSingleton<IZoneAuthorizer>(sp => sp.GetRequiredService<AfterAllowedAuthorizer>());
        }, places: Home);
        var fixture = new ApproveFixture(host);
        host.Services.GetRequiredService<ApprovalsService>().RegisterHandler(ActionKind, (_, _) =>
        {
            Interlocked.Increment(ref fixture.Runs);
            return Task.FromResult<object?>("ran");
        });
        if (enforce)
        {
            var rules = host.Services.GetRequiredService<ZoneRuleSetProvider>();
            rules.Save(rules.Active with { EnabledFactors = FactorSet.Of(FactorId.A, FactorId.B, FactorId.C), Enforcement = TrustEnforcement.Enforce }, null);
            rules.Reload();
        }

        return fixture;
    }

    private static string Enqueue(ApproveFixture f, string payload = PayloadOne) =>
        f.Host.Services.GetRequiredService<ApprovalsService>().Enqueue(ApprovalKind.Approval, "memory:test", "", "assistant", "test", ActionKind, payload, snapshotRequired: false).Id;

    private static MissionRecord NewMission(string id, string diff) => new()
    {
        Id = id,
        Goal = "goal",
        WorkingFolder = "work",
        Branch = "branch",
        BudgetCapEur = 1m,
        AcceptanceCriteria = ["done"],
        Status = MissionStatus.AwaitingApproval,
        TranscriptJson = "[]",
        Diff = diff,
        CreatedAt = "2026-11-27T10:00:00.0000000+00:00",
        UpdatedAt = "2026-11-27T10:00:00.0000000+00:00",
    };

    private static string EnqueueMission(ApproveFixture f)
    {
        var id = "mis-" + Guid.NewGuid().ToString("n");
        f.Host.Services.GetRequiredService<MissionStore>().Save(NewMission(id, "diff-one"));
        return id;
    }

    private static Task<(int Status, string Text)> ApproveAsync(ApproveFixture f, string path, string? challengeId = null) =>
        SendAsync(f.Host, f.Host.Request(HttpMethod.Post, path, challengeId is null ? null : new { challenge_id = challengeId }));

    private static string ApprovalText(string id, string payload) => TrustTransactionText.Build("approve " + ActionKind, id, payload);

    private static string MissionText(ApproveFixture f, string id) => TrustTransactionText.Build("approve mission", id, MissionService.ApprovalContentJson(f.Mission(id)));

    private static Task<string> ProveAsync(ApproveFixture f, string text) => ProveTextAsync(f.Host, null, text, "A", "B");

    [Fact]
    public async Task ApproveRoute_WithoutProof_IsProofRequired()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var id = Enqueue(f);

        var (status, body) = await ApproveAsync(f, $"{ApprovalsBase}/{id}/approve");

        Assert.Equal(428, status);
        Assert.Equal(ApprovalText(id, PayloadOne), Json(body).GetProperty("trust").GetProperty("transaction_text").GetString());
        Assert.Equal((0, ApprovalState.Pending), (f.Runs, f.Approval(id).State));
    }

    [Fact]
    public async Task MissionApprove_WithoutProof_IsProofRequired()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var id = EnqueueMission(f);

        var (status, body) = await ApproveAsync(f, $"{MissionsBase}/{id}/approve");

        Assert.Equal(428, status);
        Assert.Equal(MissionText(f, id), Json(body).GetProperty("trust").GetProperty("transaction_text").GetString());
        Assert.Equal(MissionStatus.AwaitingApproval, f.Mission(id).Status);
    }

    [Fact]
    public async Task ApproveRoute_ProofForOtherPayload_IsRejected()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var id = Enqueue(f);
        var challenge = await ProveAsync(f, ApprovalText(id, PayloadTwo));

        var (status, _) = await ApproveAsync(f, $"{ApprovalsBase}/{id}/approve", challenge);

        Assert.Equal(428, status);
        Assert.Equal((0, ApprovalState.Pending), (f.Runs, f.Approval(id).State));
    }

    [Fact]
    public async Task ApproveRoute_ContentChangedAfterCheck_IsRejected()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var id = Enqueue(f);
        var challenge = await ProveAsync(f, ApprovalText(id, PayloadOne));
        var store = f.Host.Services.GetRequiredService<ApprovalStore>();
        f.Zones.AfterAllowed = () => store.Update(store.Get(id)! with { PayloadJson = PayloadTwo });

        var (status, body) = await ApproveAsync(f, $"{ApprovalsBase}/{id}/approve", challenge);

        Assert.Equal(409, status);
        Assert.Equal("content_changed", Json(body).GetProperty("error").GetString());
        Assert.Equal((0, ApprovalState.Pending), (f.Runs, f.Approval(id).State));
    }

    [Fact]
    public async Task MissionApprove_ContentChangedAfterCheck_IsRejected()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var id = EnqueueMission(f);
        var challenge = await ProveAsync(f, MissionText(f, id));
        var store = f.Host.Services.GetRequiredService<MissionStore>();
        f.Zones.AfterAllowed = () => store.Save(f.Mission(id) with { Diff = "diff-two", UpdatedAt = "2026-11-27T10:00:01.0000000+00:00" });

        var (status, body) = await ApproveAsync(f, $"{MissionsBase}/{id}/approve", challenge);

        Assert.Equal(409, status);
        Assert.Equal("content_changed", Json(body).GetProperty("error").GetString());
        Assert.Equal(MissionStatus.AwaitingApproval, f.Mission(id).Status);
    }

    [Fact]
    public async Task ApproveRoute_ValidProof_RunsOnce_ReplayRefused()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var id = Enqueue(f);
        var challenge = await ProveAsync(f, ApprovalText(id, PayloadOne));

        var first = await ApproveAsync(f, $"{ApprovalsBase}/{id}/approve", challenge);
        var replay = await ApproveAsync(f, $"{ApprovalsBase}/{id}/approve", challenge);

        Assert.Equal((200, 428), (first.Status, replay.Status));
        Assert.Equal((1, ApprovalState.Approved), (f.Runs, f.Approval(id).State));
    }

    [Fact]
    public async Task MissionApprove_ValidProof_Approves_ReplayRefused()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var id = EnqueueMission(f);
        var challenge = await ProveAsync(f, MissionText(f, id));

        var first = await ApproveAsync(f, $"{MissionsBase}/{id}/approve", challenge);
        var replay = await ApproveAsync(f, $"{MissionsBase}/{id}/approve", challenge);

        Assert.Equal(200, first.Status);
        Assert.Equal(MissionStatus.Completed, f.Mission(id).Status);
        Assert.Equal(428, replay.Status);
    }

    [Fact]
    public async Task ApproveRoutes_Shadow_BehaveAsToday_NoSecretsInBody()
    {
        var f = await StartApproveAsync(enforce: false);
        await using var _ = f.Host;
        var approvalId = Enqueue(f);
        var missionId = EnqueueMission(f);

        var approval = await ApproveAsync(f, $"{ApprovalsBase}/{approvalId}/approve", "c-shadow-secret");
        var mission = await ApproveAsync(f, $"{MissionsBase}/{missionId}/approve", "c-shadow-secret");

        Assert.Equal((200, 200), (approval.Status, mission.Status));
        Assert.Equal((1, MissionStatus.Completed), (f.Runs, f.Mission(missionId).Status));
        foreach (var text in new[] { approval.Text, mission.Text })
        {
            Assert.DoesNotContain(f.Host.Token, text, StringComparison.Ordinal);
            Assert.DoesNotContain("c-shadow-secret", text, StringComparison.Ordinal);
            Assert.DoesNotContain("sha256", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("trust", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>A body whose length is not known up front, so HttpClient sends it chunked (no Content-Length).</summary>
    private sealed class ChunkedContent(byte[] bytes) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => stream.WriteAsync(bytes, 0, bytes.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private static HttpContent Body(string text, string? contentType, bool chunked = false)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
        HttpContent content = chunked ? new ChunkedContent(bytes) : new ByteArrayContent(bytes);
        if (contentType is not null)
        {
            content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
        }

        return content;
    }

    private static Task<(int Status, string Text)> PostRawAsync(ApproveFixture f, string path, HttpContent content)
    {
        var request = f.Host.Request(HttpMethod.Post, path);
        request.Content = content;
        return SendAsync(f.Host, request);
    }

    /// <summary>Both approve routes with one fresh pending item each; the check of "nothing happened" is in <see cref="AssertUntouched"/>.</summary>
    private static (string ApprovalId, string MissionId, string ApprovalPath, string MissionPath) NewRoutes(ApproveFixture f)
    {
        var approvalId = Enqueue(f);
        var missionId = EnqueueMission(f);
        return (approvalId, missionId, $"{ApprovalsBase}/{approvalId}/approve", $"{MissionsBase}/{missionId}/approve");
    }

    private static void AssertUntouched(ApproveFixture f, (string ApprovalId, string MissionId, string ApprovalPath, string MissionPath) routes)
    {
        Assert.Equal((0, ApprovalState.Pending, MissionStatus.AwaitingApproval), (f.Runs, f.Approval(routes.ApprovalId).State, f.Mission(routes.MissionId).Status));
    }

    [Fact]
    public async Task ApproveRoute_MalformedJson_400()
    {
        var f = await StartApproveAsync(enforce: false);
        await using var _ = f.Host;
        var routes = NewRoutes(f);

        foreach (var path in new[] { routes.ApprovalPath, routes.MissionPath })
        {
            var (status, body) = await PostRawAsync(f, path, Body("{\"challenge_id\":", "application/json"));

            Assert.True(status == 400, $"{path}: status {status}, body {body}");
        }

        AssertUntouched(f, routes);
    }

    [Fact]
    public async Task ApproveRoute_OversizeBody_413()
    {
        var f = await StartApproveAsync(enforce: false);
        await using var _ = f.Host;
        var routes = NewRoutes(f);
        var big = "{\"challenge_id\":\"" + new string('a', 20 * 1024) + "\"}";

        foreach (var path in new[] { routes.ApprovalPath, routes.MissionPath })
        {
            var declared = await PostRawAsync(f, path, Body(big, "application/json"));
            var streamed = await PostRawAsync(f, path, Body(big, "application/json", chunked: true));

            Assert.True((declared.Status, streamed.Status) == (413, 413), $"{path}: declared {declared.Status} streamed {streamed.Status}");
        }

        AssertUntouched(f, routes);
    }

    // The group endpoint filter answers 415 to any body that is not JSON before a route runs, and did so before TRUST10B2: the answer is unchanged, in both modes.
    [Fact]
    public async Task ApproveRoute_NonJsonBody_ShadowApprovesAsBefore()
    {
        foreach (var enforce in new[] { false, true })
        {
            var f = await StartApproveAsync(enforce);
            await using var _ = f.Host;
            var routes = NewRoutes(f);

            foreach (var contentType in new string?[] { null, "text/plain", "application/x-www-form-urlencoded" })
            {
                var approval = await PostRawAsync(f, routes.ApprovalPath, Body("challenge_id=x", contentType));
                var mission = await PostRawAsync(f, routes.MissionPath, Body("challenge_id=x", contentType));

                Assert.True((approval.Status, mission.Status) == (415, 415), $"enforce {enforce}, content type {contentType}: approval {approval.Status} mission {mission.Status}");
            }

            AssertUntouched(f, routes);
        }
    }

    // Without the filter (a direct call) a body that is not JSON must still be "no challenge_id", never an exception (HttpRequest.ReadFromJsonAsync throws InvalidOperationException).
    [Theory]
    [InlineData(null)]
    [InlineData("text/plain")]
    [InlineData("application/x-www-form-urlencoded")]
    public async Task ReadBody_NonJsonContentType_IsNoBody(string? contentType)
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        var bytes = System.Text.Encoding.UTF8.GetBytes("{\"challenge_id\":\"c-1\"}");
        context.Request.Body = new MemoryStream(bytes);
        context.Request.ContentLength = bytes.Length;
        context.Request.ContentType = contentType;

        var body = await Ryzhuk.Assistant.Api.Trust.ApproveRouteGuard.ReadBodyAsync(context.Request, CancellationToken.None);

        Assert.Equal((System.Text.Json.JsonValueKind.Undefined, null), (body.Root.ValueKind, (object?)body.Refusal));
    }

    [Fact]
    public async Task ApproveRoute_ChunkedBody_Works()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var routes = NewRoutes(f);
        var approvalChallenge = await ProveAsync(f, ApprovalText(routes.ApprovalId, PayloadOne));
        var missionChallenge = await ProveAsync(f, MissionText(f, routes.MissionId));

        var approval = await PostRawAsync(f, routes.ApprovalPath, Body("{\"challenge_id\":\"" + approvalChallenge + "\"}", "application/json", chunked: true));
        var mission = await PostRawAsync(f, routes.MissionPath, Body("{\"challenge_id\":\"" + missionChallenge + "\"}", "application/json", chunked: true));

        Assert.True((approval.Status, mission.Status) == (200, 200), $"approval {approval.Status} {approval.Text}; mission {mission.Status} {mission.Text}");
        Assert.Equal((1, ApprovalState.Approved, MissionStatus.Completed), (f.Runs, f.Approval(routes.ApprovalId).State, f.Mission(routes.MissionId).Status));
    }

    [Theory]
    [InlineData("{\"challenge_id\":\"a\u0000b\"}")]
    [InlineData("{\"challenge_id\":\"a\\u0000b\"}")]
    [InlineData("{\"challenge_id\":\"a\\u001fb\"}")]
    [InlineData("{\"challenge_id\":\"a\\nb\"}")]
    public async Task ApproveRoute_NulAndControlChars_400(string json)
    {
        var f = await StartApproveAsync(enforce: false);
        await using var _ = f.Host;
        var routes = NewRoutes(f);

        foreach (var path in new[] { routes.ApprovalPath, routes.MissionPath })
        {
            var (status, body) = await PostRawAsync(f, path, Body(json, "application/json"));

            Assert.True(status == 400, $"{path}: status {status}, body {body}");
            Assert.DoesNotContain("a\0b", body, StringComparison.Ordinal);
        }

        AssertUntouched(f, routes);
    }

    [Fact]
    public async Task ApproveRoute_ChangeInsideUpdateWindow_Is409()
    {
        var f = await StartApproveAsync(enforce: true);
        await using var _ = f.Host;
        var approvals = f.Host.Services.GetRequiredService<ApprovalsService>();
        var store = f.Host.Services.GetRequiredService<ApprovalStore>();
        var id = approvals.Enqueue(ApprovalKind.Approval, "window:1", "h1", "assistant", "test", ActionKind, PayloadOne, snapshotRequired: false).Id;
        var challenge = await ProveAsync(f, ApprovalText(id, PayloadOne));
        // The service has read the row and passed its own hash recheck when it calls the provider: a change made here lands between that recheck and the UPDATE.
        approvals.RegisterHashProvider("window", _ =>
        {
            store.Update(store.Get(id)! with { PayloadJson = PayloadTwo });
            return "h1";
        });

        var (status, body) = await ApproveAsync(f, $"{ApprovalsBase}/{id}/approve", challenge);

        Assert.True(status == 409, $"status {status}, body {body}");
        Assert.Equal("content_changed", Json(body).GetProperty("error").GetString());
        Assert.Equal((0, ApprovalState.Pending), (f.Runs, f.Approval(id).State));
    }
}

