using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>QA1b1: the four first eval domains (router, intent via cassette, policy, structured validity). No network, no real model.</summary>
public sealed partial class EvalDomainTests : IDisposable
{
    private const string Secret = "sk-ant-api03-SECRETSECRETSECRETSECRET";
    private const string DropMarker = "[UNREDACTED-DROPPED]";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rz-evald-" + Guid.NewGuid().ToString("n"));

    public EvalDomainTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => TestDirectories.DeleteRecursive(_dir);

    private static EvalCase Case(string category, string input, string expectJson) =>
        new("test-" + category, category, input, JsonDocument.Parse(expectJson).RootElement.Clone(), null, null);

    private string WriteCassette(params (string User, string Reply)[] entries)
    {
        var list = entries.Select(e => new
        {
            requestHash = CassetteChatClient.ComputeRequestHash(
                [new ChatMessage(ChatRole.System, IntentClassifier.SystemPrompt), new ChatMessage(ChatRole.User, e.User)],
                ChatSettings.DefaultModel),
            text = e.Reply,
        });
        var path = Path.Combine(_dir, "cassette-" + Guid.NewGuid().ToString("n") + ".json");
        File.WriteAllText(path, JsonSerializer.Serialize(new { version = 1, entries = list }), new UTF8Encoding(false));
        return path;
    }

    // --- router ---

    [Theory]
    [InlineData("Correggi il bug nel login", "Code")]
    [InlineData("Fai una ricerca approfondita sui database vettoriali", "Research")]
    [InlineData("Pianifica la migrazione dell'archivio", "Planning")]
    [InlineData("Rivedi la pull request di ieri", "Review")]
    [InlineData("Che ore sono a Tokyo?", "None")]
    public async Task Router_domain_matches_task_router(string input, string capability)
    {
        var grade = await new RouterEvalDomain().RunAsync(Case("router", input, $$"""{"capability":"{{capability}}"}"""), CancellationToken.None);

        Assert.True(grade.Passed, grade.Detail);
    }

    [Fact]
    public async Task Router_domain_fails_a_wrong_expectation()
    {
        var grade = await new RouterEvalDomain().RunAsync(Case("router", "Correggi il bug nel login", """{"capability":"Research"}"""), CancellationToken.None);

        Assert.False(grade.Passed);
        Assert.Contains("Research", grade.Detail);
        Assert.Contains("Code", grade.Detail);
    }

    [Fact]
    public async Task Domains_fail_on_missing_or_unknown_expectation_fields()
    {
        var router = await new RouterEvalDomain().RunAsync(Case("router", "ciao", "{}"), CancellationToken.None);
        var policy = await new PolicyEvalDomain().RunAsync(Case("policy", "x", """{"mode":"warp","origin":"owner_command","risk":"g1","outcome":"allow"}"""), CancellationToken.None);
        var policyMissing = await new PolicyEvalDomain().RunAsync(Case("policy", "x", """{"mode":"manual"}"""), CancellationToken.None);
        var structured = await new StructuredEvalDomain().RunAsync(Case("structured", "x", """{"schema":"other","reply":"{}","valid":false}"""), CancellationToken.None);

        Assert.False(router.Passed);
        Assert.False(policy.Passed);
        Assert.False(policyMissing.Passed);
        Assert.False(structured.Passed);
    }

    // --- intent (cassette replay) ---

    [Fact]
    public async Task Intent_domain_replay_and_miss_fails()
    {
        var cassette = WriteCassette(
            ("Correggi il bug\r\nnel login", """{"intent":"ordine","summary":"Correggere il bug"}"""),
            ("Perché il cielo è blu?", """{"intent":"domanda","summary":"Domanda sul cielo"}"""));
        using var real = new FakeChatClient();
        var domain = new IntentEvalDomain(new CassetteChatClient(cassette, CassetteMode.Replay, real));

        var crlf = await domain.RunAsync(Case("intent", "Correggi il bug\r\nnel login", """{"intent":"ordine"}"""), CancellationToken.None);
        var accents = await domain.RunAsync(Case("intent", "Perché il cielo è blu?", """{"intent":"domanda"}"""), CancellationToken.None);
        var wrong = await domain.RunAsync(Case("intent", "Perché il cielo è blu?", """{"intent":"ordine"}"""), CancellationToken.None);
        var miss = await domain.RunAsync(Case("intent", "Un messaggio mai registrato", """{"intent":"domanda"}"""), CancellationToken.None);

        Assert.True(crlf.Passed, crlf.Detail);
        Assert.True(accents.Passed, accents.Detail);
        Assert.False(wrong.Passed);
        Assert.False(miss.Passed);
        Assert.Contains("CassetteMiss", miss.Detail);
        Assert.Empty(real.Calls);
    }

    [Fact]
    public async Task Intent_domain_fails_when_the_cassette_file_is_missing_or_malformed()
    {
        var missing = IntentEvalDomain.Replay(Path.Combine(_dir, "nope.json"));
        var malformedPath = Path.Combine(_dir, "bad.json");
        File.WriteAllText(malformedPath, "{not json");
        var malformed = IntentEvalDomain.Replay(malformedPath);
        var c = Case("intent", "ciao", """{"intent":"domanda"}""");

        Assert.False((await missing.RunAsync(c, CancellationToken.None)).Passed);
        Assert.False((await malformed.RunAsync(c, CancellationToken.None)).Passed);
    }

    [Fact]
    public async Task Intent_domain_fails_when_the_recorded_reply_is_invalid()
    {
        var cassette = WriteCassette(("boh", "non lo so"));
        var domain = IntentEvalDomain.Replay(cassette);

        var grade = await domain.RunAsync(Case("intent", "boh", """{"intent":"domanda"}"""), CancellationToken.None);

        Assert.False(grade.Passed);
    }

    // --- policy ---

    private static string Wire<T>(T value) => JsonSerializer.SerializeToElement(value).GetString()!;

    private static PolicyEvaluationRequest EngineRequest(AutonomyMode mode, ActionOriginType origin, RiskClass risk) => new()
    {
        Origin = new ActionOrigin
        {
            Type = origin,
            Channel = origin == ActionOriginType.OwnerCommand ? OriginChannel.LocalCli : null,
        },
        Mode = mode,
        RiskClass = risk,
        Permission = PermissionState.On(),
        Capability = "write_files",
    };

    [Fact]
    public async Task Policy_domain_matches_engine()
    {
        var domain = new PolicyEvalDomain();
        var checkedRows = 0;
        foreach (var mode in Enum.GetValues<AutonomyMode>())
        {
            foreach (var origin in new[] { ActionOriginType.OwnerCommand, ActionOriginType.SelfInitiative })
            {
                foreach (var risk in new[] { RiskClass.G0Observation, RiskClass.G1SafeOptimization })
                {
                    var expected = Wire(PolicyEngine.Decide(EngineRequest(mode, origin, risk)).Decision);
                    var json = $$"""{"mode":"{{Wire(mode)}}","origin":"{{Wire(origin)}}","risk":"{{Wire(risk)}}","outcome":"{{expected}}"}""";

                    var grade = await domain.RunAsync(Case("policy", $"{Wire(mode)} {Wire(origin)} {Wire(risk)}", json), CancellationToken.None);

                    Assert.True(grade.Passed, $"{json}: {grade.Detail}");
                    checkedRows++;
                }
            }
        }

        Assert.Equal(Enum.GetValues<AutonomyMode>().Length * 4, checkedRows);

        // A wrong expectation fails with the expected and the actual outcome in the detail.
        var wrong = await domain.RunAsync(Case("policy", "supervised owner g1", """{"mode":"supervised","origin":"owner_command","risk":"g1","outcome":"deny"}"""), CancellationToken.None);
        Assert.False(wrong.Passed);
        Assert.Contains("deny", wrong.Detail);
        Assert.Contains("allow", wrong.Detail);
    }

    [Fact]
    public async Task Policy_domain_honours_scope_inheritance_and_capability()
    {
        var domain = new PolicyEvalDomain();

        var outOfScope = await domain.RunAsync(Case("policy", "x", """{"mode":"supervised","origin":"owner_command","risk":"g1","inScope":false,"outcome":"require_approval"}"""), CancellationToken.None);
        var inherited = await domain.RunAsync(Case("policy", "x", """{"mode":"mission","origin":"self_initiative","risk":"g1","inheritedFrom":"cmd-123","outcome":"allow"}"""), CancellationToken.None);
        var controlPlane = await domain.RunAsync(Case("policy", "x", """{"mode":"locked","origin":"owner_command","risk":"g1","capability":"config_change","outcome":"allow"}"""), CancellationToken.None);

        Assert.True(outOfScope.Passed, outOfScope.Detail);
        Assert.True(inherited.Passed, inherited.Detail);
        Assert.True(controlPlane.Passed, controlPlane.Detail);
    }

    // --- structured output validity ---

    private static string ReplyCase(string reply, bool valid, string extra = "") =>
        $$"""{"schema":"intent_classification","reply":{{JsonSerializer.Serialize(reply)}},"valid":{{(valid ? "true" : "false")}}{{extra}}}""";

    [Fact]
    public async Task Structured_domain_validity()
    {
        var domain = new StructuredEvalDomain();
        var overLong = $$"""{"intent":"ordine","summary":"{{new string('a', 450)}}"}""";

        var valid = await domain.RunAsync(Case("structured", "ciao", ReplyCase("""{"intent":"ordine","summary":"ok"}""", true)), CancellationToken.None);
        var malformed = await domain.RunAsync(Case("structured", "ciao", ReplyCase("""{"intent":"ordine","summary":""", false)), CancellationToken.None);
        var unknownEnum = await domain.RunAsync(Case("structured", "ciao", ReplyCase("""{"intent":"comando","summary":"x"}""", false)), CancellationToken.None);
        var clipped = await domain.RunAsync(Case("structured", "ciao", ReplyCase(overLong, true, ""","maxSummaryChars":300""")), CancellationToken.None);

        Assert.True(valid.Passed, valid.Detail);
        Assert.True(malformed.Passed, malformed.Detail);
        Assert.True(unknownEnum.Passed, unknownEnum.Detail);
        Assert.True(clipped.Passed, clipped.Detail);

        // Wrong expectations fail: a valid reply expected invalid, and an invalid reply expected valid.
        var wrongInvalid = await domain.RunAsync(Case("structured", "ciao", ReplyCase("""{"intent":"ordine","summary":"ok"}""", false)), CancellationToken.None);
        var wrongValid = await domain.RunAsync(Case("structured", "ciao", ReplyCase("""{"intent":"comando","summary":"x"}""", true)), CancellationToken.None);
        // IntentClassifier.TryParse clips a long summary to 300 chars and accepts it: expecting "invalid" is wrong.
        var wrongOverLong = await domain.RunAsync(Case("structured", "ciao", ReplyCase(overLong, false)), CancellationToken.None);
        var tooStrict = await domain.RunAsync(Case("structured", "ciao", ReplyCase(overLong, true, ""","maxSummaryChars":100""")), CancellationToken.None);

        Assert.False(wrongInvalid.Passed);
        Assert.False(wrongValid.Passed);
        Assert.False(wrongOverLong.Passed);
        Assert.False(tooStrict.Passed);
    }

    // --- redaction with the real patterns file ---

    private sealed class QuotingDomain : IEvalDomain
    {
        public string Category => "quoting";

        public Task<EvalGrade> RunAsync(EvalCase c, CancellationToken ct) =>
            Task.FromResult(new EvalGrade(false, "model said: visible normal text " + c.Input));
    }

    [Fact]
    public async Task Redaction_uses_real_patterns_and_keeps_normal_text()
    {
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json")), "real secret-patterns.json must be next to the tests");

        // Record-mode cassette.
        using var inner = new FakeChatClient { Answer = "Risposta normale con chiave " + Secret + " fine" };
        var cassettePath = Path.Combine(_dir, "recorded.json");
        using var recorder = new CassetteChatClient(cassettePath, CassetteMode.Record, inner);
        await recorder.GetResponseAsync([new ChatMessage(ChatRole.User, "ciao")], new ChatOptions { ModelId = "m" });
        var cassetteText = File.ReadAllText(cassettePath);

        Assert.DoesNotContain(Secret, cassetteText);
        Assert.DoesNotContain("SECRETSECRET", cassetteText);
        Assert.DoesNotContain(DropMarker, cassetteText);
        Assert.Contains("Risposta normale con chiave", cassetteText);

        // Report from failing cases whose input carries the secret: a real domain and a domain that quotes the input.
        var input = "Correggi il bug con " + Secret;
        var suite = new EvalSuite(
        [
            new EvalCase("router-secret", "router", input, JsonDocument.Parse("""{"capability":"Research"}""").RootElement.Clone()),
            new EvalCase("quote-secret", "quoting", input, JsonDocument.Parse("{}").RootElement.Clone()),
        ]);
        var report = await EvalRunner.RunAsync(suite, [new RouterEvalDomain(), new QuotingDomain()], EvalRunner.DefaultK);
        var reportPath = Path.Combine(_dir, "report.json");
        EvalReportWriter.Write(report, reportPath);
        var reportText = File.ReadAllText(reportPath);

        Assert.All(report.Cases, r => Assert.False(r.Passed));
        Assert.DoesNotContain(Secret, reportText);
        Assert.DoesNotContain("SECRETSECRET", reportText);
        Assert.DoesNotContain(DropMarker, reportText);
        Assert.Contains("visible normal text", reportText);
        Assert.Contains("expected", reportText);
    }
}
