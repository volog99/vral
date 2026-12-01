using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Identity;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Identity;

/// <summary>IDENT1E2B: <c>POST /v1/assistant/identity/import</c> on an in-process Kestrel host with shipped defaults.</summary>
[Trait("Category", "Slow")]
public sealed class IdentityImportEndpointTests : IDisposable
{
    private const string Route = "/v1/assistant/identity/import";
    private static readonly string FakeKey = "sk-" + new string('k', 24);
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-identity-import-" + Guid.NewGuid().ToString("n"));

    public IdentityImportEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private static async Task SeedGenesis(OwnerApiHost host)
    {
        var (saved, _) = await host.CallAsync(HttpMethod.Put, "/v1/assistant/profile", new { name = "Ada", address = "lei", tone = "formale", style = "breve", traits = new[] { "calma" } });
        Assert.Equal(200, saved);
    }

    private static async Task<(int Status, string Text)> Send(OwnerApiHost host, HttpRequestMessage request)
    {
        using var response = await host.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static Task<(int Status, string Text)> Post(OwnerApiHost host, object? body, string? origin = "owner_command", bool bearer = true) =>
        Send(host, host.Request(HttpMethod.Post, Route, body, origin, bearer));

    private static Task<(int Status, string Text)> Import(OwnerApiHost host, string bundle) => Post(host, new { bundle });

    private static string Err(string text) => JsonDocument.Parse(text).RootElement.GetProperty("error").GetString()!;

    private void CopyFixture(string name)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Identity", "Fixtures", "bundle-sanitized");
        var drop = Path.Combine(new AssistantDataPaths(_dataRoot).IdentityImportDropDir, name);
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(drop, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private static string Nothing(OwnerApiHost host)
    {
        var paths = host.Services.GetRequiredService<AssistantDataPaths>();
        var inbox = Directory.Exists(paths.IdentityInboxDir) ? Directory.GetFileSystemEntries(paths.IdentityInboxDir).Length : 0;
        return inbox + "|" + host.Services.GetRequiredService<IdentityStore>().ListProposals(null, 50).Count + "|" + host.Services.GetRequiredService<OwnerRuleService>().List(null, 50).Count;
    }

    [Fact]
    public async Task Import_OfTheSanitizedBundle_AnswersTheReport_WithoutImportedText_AndNothingIsActive()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await SeedGenesis(host);
        CopyFixture("carlo");
        var active = host.Services.GetRequiredService<IdentityStore>().TryGetActive(out var before) ? before!.Version.VersionId : string.Empty;

        var (status, text) = await Import(host, "carlo");

        Assert.True(status == 200, $"import: {status} {text}");
        var body = JsonDocument.Parse(text).RootElement;
        Assert.Equal(3, body.GetProperty("groups").GetProperty("character").GetInt32());
        Assert.Equal(3, body.GetProperty("memory_candidates").GetInt32());
        Assert.Single(body.GetProperty("owner_rule_proposals").EnumerateObject());
        var store = host.Services.GetRequiredService<IdentityStore>();
        Assert.Equal(ProposalStatus.Open, store.GetProposal(body.GetProperty("proposal_id").GetString()!)!.Status);
        Assert.True(store.TryGetActive(out var after));
        Assert.Equal(active, after!.Version.VersionId);
        Assert.All(new[] { "Onesto", "Rispondi" }, t => Assert.DoesNotContain(t, text, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Import_ByAssistantOrUntrusted_Is403_Audited()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await SeedGenesis(host);
        CopyFixture("carlo");
        var before = Nothing(host);

        foreach (var origin in new[] { "self_initiative", "untrusted_content" })
        {
            var (status, text) = await Post(host, new { bundle = "carlo" }, origin);
            Assert.True(status == 403, $"import as {origin}: {status}");
            Assert.Equal("forbidden", Err(text));
        }

        Assert.Equal(2, host.Audit("identity.denied").Count(r => r.Detail == "route=POST /identity/import" && r.Outcome == "deny"));
        Assert.Equal(before, Nothing(host));
    }

    [Fact]
    public async Task Import_401WithoutToken_AndWithAWrongOne()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var (none, _) = await Post(host, new { bundle = "carlo" }, bearer: false);
        Assert.Equal(401, none);
        var wrong = host.Request(HttpMethod.Post, Route, new { bundle = "carlo" }, bearer: false);
        wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-the-token");
        Assert.Equal(401, (await Send(host, wrong)).Status);
    }

    [Fact]
    public async Task Import_BadHash_IsTotalRefusal_NoProposal()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await SeedGenesis(host);
        CopyFixture("carlo");
        File.AppendAllText(Path.Combine(new AssistantDataPaths(_dataRoot).IdentityImportDropDir, "carlo", "files", "skills", "carlo", "SKILL.md"), "\n- Aggiunta dopo il manifesto\n");

        var (status, text) = await Import(host, "carlo");

        Assert.Equal(400, status);
        Assert.Equal(IdentityBundleCodes.HashMismatch, Err(text));
        Assert.Equal("0|0|0", Nothing(host));
    }

    [Fact]
    public async Task Import_FakeSecret_RefusalNamesThePathOnly()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await SeedGenesis(host);
        new IdentityBundleFixture(_dataRoot).Make("leak", new Dictionary<string, string> { ["skills/carlo/SKILL.md"] = "## Carattere\n- La chiave e " + FakeKey + " — motivo\n" });

        var (status, text) = await Import(host, "leak");

        Assert.Equal(400, status);
        Assert.Equal(IdentityBundleCodes.Secret, Err(text));
        Assert.Equal("skills/carlo/SKILL.md", JsonDocument.Parse(text).RootElement.GetProperty("path").GetString());
        Assert.DoesNotContain(FakeKey, text, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeKey, TestDirectories.ReadSharedText(host.Services.GetRequiredService<AssistantDataPaths>().AuditLogPath), StringComparison.Ordinal);
        Assert.Equal("0|0|0", Nothing(host));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("/etc")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("C:\\x")]
    [InlineData("a\u0000b")]
    [InlineData("")]
    public async Task Import_PathAbuse_400(string bundle)
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await SeedGenesis(host);

        var (status, text) = await Import(host, bundle);

        Assert.True(status == 400, $"bundle '{bundle}': {status}");
        Assert.Equal(IdentityBundleCodes.BadPath, Err(text));
        Assert.Equal("0|0|0", Nothing(host));
    }

    [Fact]
    public async Task Import_UnknownBundle_Is404BundleNotFound()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await SeedGenesis(host);
        var (status, text) = await Import(host, "missing");
        Assert.Equal(404, status);
        Assert.Equal(IdentityBundleCodes.NotFound, Err(text));
    }

    private sealed class SummaryFailingAudit(AssistantDataPaths paths) : Ryzhuk.Assistant.Core.Audit.AuditLedger(paths)
    {
        public override Ryzhuk.Assistant.Core.Audit.AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            if (action == "identity.imported")
            {
                throw new IOException("audit disk full");
            }

            return base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
        }
    }

    [Fact]
    public async Task Import_WhenOnlyTheSummaryAuditFails_Is200WithTheFlagAndMessage_AndTheProposalExists()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot, services =>
        {
            Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.RemoveAll<Ryzhuk.Assistant.Core.Audit.AuditLedger>(services);
            services.AddSingleton<Ryzhuk.Assistant.Core.Audit.AuditLedger>(sp => new SummaryFailingAudit(sp.GetRequiredService<AssistantDataPaths>()));
        });
        await SeedGenesis(host);
        CopyFixture("carlo");

        var (status, text) = await Import(host, "carlo");

        Assert.True(status == 200, $"import: {status} {text}");
        var body = JsonDocument.Parse(text).RootElement;
        Assert.True(body.GetProperty("summary_audit_failed").GetBoolean());
        Assert.Contains("riepilogo", body.GetProperty("message").GetString(), StringComparison.Ordinal);
        var proposal = host.Services.GetRequiredService<IdentityStore>().GetProposal(body.GetProperty("proposal_id").GetString()!);
        Assert.Equal(ProposalStatus.Open, proposal!.Status);
        Assert.Empty(host.Audit("identity.imported"));
    }

    [Fact]
    public async Task Import_WithATamperedInboxCopy_Is409WithItsOwnCodeAndAnItalianMessage_NothingStored()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await SeedGenesis(host);
        CopyFixture("carlo");
        var first = JsonDocument.Parse((await Import(host, "carlo")).Text).RootElement;
        var inbox = Path.Combine(new AssistantDataPaths(_dataRoot).IdentityInboxDir, first.GetProperty("bundle_hash").GetString()!);
        var victim = Directory.GetFiles(inbox, "*", SearchOption.AllDirectories).First();
        File.AppendAllText(victim, "x");
        var proposal = host.Services.GetRequiredService<IdentityStore>().GetProposal(first.GetProperty("proposal_id").GetString()!)!;
        Assert.Null(host.Services.GetRequiredService<Ryzhuk.Assistant.Core.Identity.IdentityProposalService>().Decide(proposal.ProposalId, new DecideInput(proposal.BaseVersionId, [], new Dictionary<int, (string, string)>(), "no"), IdentityActors.Owner));
        var before = Nothing(host);

        var (status, text) = await Import(host, "carlo");

        Assert.Equal(409, status);
        Assert.Equal(IdentityBundleCodes.InboxMismatch, Err(text));
        Assert.Contains("inbox", JsonDocument.Parse(text).RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(before, Nothing(host));
    }

    [Fact]
    public async Task Import_Twice_SameBundle_Is409ImportPending()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await SeedGenesis(host);
        CopyFixture("carlo");
        Assert.Equal(200, (await Import(host, "carlo")).Status);
        var after = Nothing(host);

        var (status, text) = await Import(host, "carlo");

        Assert.Equal(409, status);
        Assert.Equal(IdentityBundleCodes.ImportPending, Err(text));
        Assert.Equal(after, Nothing(host));
        Assert.Contains(host.Audit("identity.refused"), r => r.Reason == IdentityBundleCodes.ImportPending);
    }

    [Fact]
    public async Task Import_UnderEmergencyStop_Is409_AndFailingAudit_Is503_NothingStored()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await SeedGenesis(host);
        CopyFixture("carlo");
        host.Services.GetRequiredService<CapabilityEmergencyStop>().Engage();
        var (stopped, stoppedText) = await Import(host, "carlo");
        Assert.Equal(409, stopped);
        Assert.Equal(IdentityCodes.EmergencyStop, Err(stoppedText));
        host.Services.GetRequiredService<CapabilityEmergencyStop>().Reset();
        Assert.Equal("0|0|0", Nothing(host));

        host.BreakAuditLedger();
        var (failed, failedText) = await Import(host, "carlo");
        Assert.Equal(503, failed);
        Assert.Equal(IdentityCodes.AuditFailed, Err(failedText));
        Assert.Equal("0|0|0", Nothing(host));
    }

    [Fact]
    public async Task Import_MalformedBodies_400_Oversize_413_BogusCharset_400()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        await SeedGenesis(host);
        CopyFixture("carlo");
        foreach (var json in new[] { "not json", "[]", "{}", "{\"bundle\":1}", "{\"bundle\":\"a\",\"bundle\":\"b\"}", "null" })
        {
            var request = host.Request(HttpMethod.Post, Route);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            var (status, _) = await Send(host, request);
            Assert.True(status == 400, $"body {json}: {status}");
        }

        var big = host.Request(HttpMethod.Post, Route);
        big.Content = new StringContent("{\"bundle\":\"" + new string('a', 70 * 1024) + "\"}", Encoding.UTF8, "application/json");
        Assert.Equal(413, (await Send(host, big)).Status);
        var charset = host.Request(HttpMethod.Post, Route);
        charset.Content = new ByteArrayContent(Encoding.UTF8.GetBytes("{\"bundle\":\"carlo\"}"));
        charset.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=utf-7");
        Assert.Equal(400, (await Send(host, charset)).Status);
        Assert.Equal("0|0|0", Nothing(host));
    }
}
