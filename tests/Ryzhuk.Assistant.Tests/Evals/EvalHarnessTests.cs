using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>QA1a: eval harness core (loader, graders, cassette client, pass^k runner, report). No network, no real model.</summary>
public sealed class EvalHarnessTests : IDisposable
{
    private const string Secret = "sk-ant-api03-SECRETSECRETSECRETSECRET";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rz-eval-" + Guid.NewGuid().ToString("n"));

    public EvalHarnessTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => TestDirectories.DeleteRecursive(_dir);

    private static string CaseJson(string id, string category = "route", string input = "ciao") =>
        $$$"""{"id":"{{{id}}}","category":"{{{category}}}","input":{{{JsonSerializer.Serialize(input)}}},"expect":{"route":"chat"}}""";

    private string WriteCases(string file, params string[] cases) =>
        WriteRaw(file, $$"""{"version":1,"cases":[{{string.Join(",", cases)}}]}""");

    private string WriteRaw(string file, string text)
    {
        var path = Path.Combine(_dir, file);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private static EvalSuite SuiteOf(params EvalCase[] cases) => new(cases);

    private static EvalCase Case(string id, string category = "route", string input = "ciao") =>
        new(id, category, input, JsonDocument.Parse("""{"route":"chat"}""").RootElement.Clone(), null, null);

    // --- loader ---

    [Fact]
    public void Loader_reads_all_cases_ordered()
    {
        WriteCases("one.json", CaseJson("b-2"), CaseJson("a-1"));
        WriteCases("two.json", CaseJson("c-3"));

        var suite = EvalCaseLoader.LoadDirectory(_dir);

        Assert.Equal(["a-1", "b-2", "c-3"], suite.Cases.Select(c => c.Id).ToArray());
        Assert.Equal("chat", suite.Cases[0].Expect.GetProperty("route").GetString());
    }

    [Fact]
    public void Loader_rejects_duplicate_id()
    {
        WriteCases("one.json", CaseJson("dup"));
        WriteCases("two.json", CaseJson("dup"), CaseJson("ok"));

        Assert.Throws<EvalLoadException>(() => EvalCaseLoader.LoadDirectory(_dir));
    }

    [Fact]
    public void Loader_rejects_empty_input()
    {
        WriteCases("one.json", CaseJson("a", input: ""));

        Assert.Throws<EvalLoadException>(() => EvalCaseLoader.LoadDirectory(_dir));
    }

    [Fact]
    public void Loader_rejects_unknown_version()
    {
        WriteRaw("one.json", $$"""{"version":2,"cases":[{{CaseJson("a")}}]}""");

        Assert.Throws<EvalLoadException>(() => EvalCaseLoader.LoadDirectory(_dir));
    }

    [Fact]
    public void Loader_fails_closed_on_malformed_json_empty_category_missing_expect_and_missing_directory()
    {
        WriteRaw("bad.json", "{ not json");
        Assert.Throws<EvalLoadException>(() => EvalCaseLoader.LoadDirectory(_dir));
        File.Delete(Path.Combine(_dir, "bad.json"));

        WriteCases("cat.json", CaseJson("a", category: ""));
        Assert.Throws<EvalLoadException>(() => EvalCaseLoader.LoadDirectory(_dir));
        File.Delete(Path.Combine(_dir, "cat.json"));

        WriteRaw("noexpect.json", """{"version":1,"cases":[{"id":"a","category":"route","input":"x"}]}""");
        Assert.Throws<EvalLoadException>(() => EvalCaseLoader.LoadDirectory(_dir));

        Assert.Throws<EvalLoadException>(() => EvalCaseLoader.LoadDirectory(Path.Combine(_dir, "missing")));
    }

    [Fact]
    public void Loader_accepts_bom_crlf_control_chars_and_very_long_input_but_rejects_control_id()
    {
        var longInput = new string('x', 1_000_000);
        var text = $$"""{"version":1,"cases":[{{"\r\n"}}{{CaseJson("a", input: "line1\r\nline2\0end\u001b[31m")}},{{CaseJson("z", input: longInput)}}]}""";
        File.WriteAllText(Path.Combine(_dir, "odd.json"), text, new UTF8Encoding(true));

        var suite = EvalCaseLoader.LoadDirectory(_dir);

        Assert.Equal(2, suite.Cases.Count);
        Assert.Contains('\0', suite.Cases[0].Input);
        Assert.Equal(1_000_000, suite.Cases[1].Input.Length);

        File.Delete(Path.Combine(_dir, "odd.json"));
        WriteCases("ctl.json", CaseJson("bad\u0001id"));
        Assert.Throws<EvalLoadException>(() => EvalCaseLoader.LoadDirectory(_dir));
    }

    // --- runner ---

    [Fact]
    public async Task Runner_pass_hat_k_needs_all_runs()
    {
        var calls = new Dictionary<string, int>();
        var domain = new LambdaDomain("route", (c, _) =>
        {
            calls[c.Id] = calls.GetValueOrDefault(c.Id) + 1;
            var pass = c.Id == "good" || calls[c.Id] != 3;
            return Task.FromResult(new EvalGrade(pass, pass ? "ok" : "flaky"));
        });

        var report = await EvalRunner.RunAsync(SuiteOf(Case("flaky"), Case("good")), [domain], 3);

        var flaky = report.Cases.Single(c => c.Id == "flaky");
        Assert.Equal(2, flaky.PassedRuns);
        Assert.Equal(3, flaky.K);
        Assert.False(flaky.Passed);
        Assert.True(report.Cases.Single(c => c.Id == "good").Passed);
        var category = report.Categories["route"];
        Assert.Equal(2, category.Total);
        Assert.Equal(1, category.PassedK);
        Assert.Equal(0.5, category.PassRate);
        Assert.Equal(0.5, report.Overall.PassRate);
        Assert.Equal(3, calls["good"]);
    }

    [Fact]
    public async Task Runner_missing_domain_fails_case()
    {
        var domain = new LambdaDomain("route", (_, _) => Task.FromResult(new EvalGrade(true, "ok")));

        var report = await EvalRunner.RunAsync(SuiteOf(Case("a", "other"), Case("b")), [domain]);

        var missing = report.Cases.Single(c => c.Id == "a");
        Assert.False(missing.Passed);
        Assert.Equal(0, missing.PassedRuns);
        Assert.Equal("no domain", missing.Detail);
        Assert.True(report.Cases.Single(c => c.Id == "b").Passed);
        Assert.Equal(0, report.Categories["other"].PassedK);
    }

    [Fact]
    public async Task Runner_domain_exception_fails_run_only()
    {
        var calls = 0;
        var domain = new LambdaDomain("route", (c, _) =>
        {
            if (c.Id == "boom")
            {
                calls++;
                throw new InvalidOperationException("secret detail " + Secret);
            }

            return Task.FromResult(new EvalGrade(true, "ok"));
        });

        var report = await EvalRunner.RunAsync(SuiteOf(Case("boom"), Case("fine")), [domain], 3);

        var boom = report.Cases.Single(c => c.Id == "boom");
        Assert.False(boom.Passed);
        Assert.Equal("InvalidOperationException", boom.Detail);
        Assert.Equal(3, calls);
        Assert.True(report.Cases.Single(c => c.Id == "fine").Passed);
    }

    [Fact]
    public async Task Runner_honors_cancellation_between_cases()
    {
        using var cts = new CancellationTokenSource();
        var ran = new List<string>();
        var domain = new LambdaDomain("route", (c, _) =>
        {
            ran.Add(c.Id);
            cts.Cancel();
            return Task.FromResult(new EvalGrade(true, "ok"));
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            EvalRunner.RunAsync(SuiteOf(Case("a"), Case("b")), [domain], 1, cts.Token));

        Assert.Equal(["a"], ran);
    }

    [Fact]
    public async Task Runner_rejects_invalid_k_and_duplicate_domains()
    {
        var domain = new LambdaDomain("route", (_, _) => Task.FromResult(new EvalGrade(true, "ok")));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => EvalRunner.RunAsync(SuiteOf(Case("a")), [domain], 0));
        await Assert.ThrowsAsync<ArgumentException>(() => EvalRunner.RunAsync(SuiteOf(Case("a")), [domain, domain]));
    }

    [Fact]
    public async Task Defaults_are_k3_and_replay()
    {
        Assert.Equal(3, EvalRunner.DefaultK);
        var runs = 0;
        var domain = new LambdaDomain("route", (_, _) =>
        {
            runs++;
            return Task.FromResult(new EvalGrade(true, "ok"));
        });
        var report = await EvalRunner.RunAsync(SuiteOf(Case("a")), [domain]);
        Assert.Equal(3, report.K);
        Assert.Equal(3, runs);
        Assert.Equal(1, report.Version);

        // Default cassette mode: replay. A missing cassette file answers nothing and never reaches the inner client.
        var inner = new FakeChatClient();
        using var client = new CassetteChatClient(Path.Combine(_dir, "none.json"), inner: inner);
        Assert.Equal(CassetteMode.Replay, client.Mode);
        await Assert.ThrowsAsync<CassetteMissException>(() => client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")]));
        Assert.Empty(inner.Calls);
    }

    // --- report ---

    [Fact]
    public async Task Report_never_contains_input_or_secret()
    {
        var failing = new LambdaDomain("route", (_, _) => throw new InvalidOperationException(Secret));
        var echoing = new LambdaDomain("echo", (c, _) => Task.FromResult(new EvalGrade(false, "got " + c.Input)));

        var report = await EvalRunner.RunAsync(SuiteOf(Case("a", input: Secret), Case("b", "echo", Secret)), [failing, echoing], 2);
        var path = Path.Combine(_dir, "out", "report.json");
        EvalReportWriter.Write(report, path);

        var text = File.ReadAllText(path);
        Assert.DoesNotContain("SECRETSECRET", text);
        Assert.Contains("\"id\": \"a\"", text);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        using var parsed = JsonDocument.Parse(text);
        Assert.Equal(2, parsed.RootElement.GetProperty("k").GetInt32());
    }

    // --- cassette ---

    private static ChatMessage[] Request(string user) =>
        [new ChatMessage(ChatRole.System, "sys"), new ChatMessage(ChatRole.User, user)];

    private string WriteCassette(string name, ChatMessage[] request, string? modelId, string text)
    {
        var hash = CassetteChatClient.ComputeRequestHash(request, modelId);
        return WriteRaw(name, $$"""{"version":1,"entries":[{"requestHash":"{{hash}}","text":{{JsonSerializer.Serialize(text)}}}]}""");
    }

    [Fact]
    public async Task Cassette_replay_hits()
    {
        var path = WriteCassette("c.json", Request("ciao"), "m1", "risposta registrata");
        using var client = new CassetteChatClient(path);

        var response = await client.GetResponseAsync(Request("ciao"), new ChatOptions { ModelId = "m1" });

        Assert.Equal("risposta registrata", response.Text);
    }

    [Fact]
    public async Task Cassette_replay_miss_throws_without_inner_call()
    {
        var path = WriteCassette("c.json", Request("ciao"), "m1", "x");
        var inner = new FakeChatClient();
        using var client = new CassetteChatClient(path, CassetteMode.Replay, inner);

        await Assert.ThrowsAsync<CassetteMissException>(() => client.GetResponseAsync(Request("altro"), new ChatOptions { ModelId = "m1" }));
        await Assert.ThrowsAsync<CassetteMissException>(() => client.GetResponseAsync(Request("ciao"), new ChatOptions { ModelId = "other-model" }));

        Assert.Empty(inner.Calls);
    }

    [Fact]
    public async Task Cassette_record_then_replay_roundtrip()
    {
        var path = Path.Combine(_dir, "rec", "c.json");
        var inner = new FakeChatClient { Answer = "salvata" };
        using (var recorder = new CassetteChatClient(path, CassetteMode.Record, inner))
        {
            await recorder.GetResponseAsync(Request("ciao"), new ChatOptions { ModelId = "m1" });
            await recorder.GetResponseAsync(Request("ciao"), new ChatOptions { ModelId = "m1" });
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(1, doc.RootElement.GetProperty("entries").GetArrayLength());
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));

        var replayInner = new FakeChatClient();
        using var replayer = new CassetteChatClient(path, CassetteMode.Replay, replayInner);
        var response = await replayer.GetResponseAsync(Request("ciao"), new ChatOptions { ModelId = "m1" });
        Assert.Equal("salvata", response.Text);
        Assert.Empty(replayInner.Calls);
    }

    [Fact]
    public async Task Cassette_record_redacts_secrets_and_record_without_inner_is_rejected()
    {
        var path = Path.Combine(_dir, "c.json");
        var inner = new FakeChatClient { Answer = "key " + Secret };
        using (var recorder = new CassetteChatClient(path, CassetteMode.Record, inner))
        {
            await recorder.GetResponseAsync(Request("ciao"));
        }

        Assert.DoesNotContain("SECRETSECRET", File.ReadAllText(path));
        Assert.Throws<ArgumentException>(() => new CassetteChatClient(path, CassetteMode.Record));
    }

    [Fact]
    public async Task Cassette_unknown_version_or_malformed_file_fails_closed()
    {
        var inner = new FakeChatClient();
        using var v2 = new CassetteChatClient(WriteRaw("v2.json", """{"version":2,"entries":[]}"""), inner: inner);
        await Assert.ThrowsAsync<EvalLoadException>(() => v2.GetResponseAsync(Request("a")));
        using var bad = new CassetteChatClient(WriteRaw("bad.json", "{ nope"), inner: inner);
        await Assert.ThrowsAsync<EvalLoadException>(() => bad.GetResponseAsync(Request("a")));
        Assert.Empty(inner.Calls);
    }

    // --- graders ---

    [Fact]
    public void Graders_fields_subset()
    {
        var expected = JsonDocument.Parse("""{"intent":"domanda","n":2,"nested":{"a":1}}""").RootElement;

        Assert.True(EvalGraders.FieldsSubset(expected, """{"intent":"domanda","n":2.0,"nested":{"a":1},"extra":true}""").Passed);
        Assert.False(EvalGraders.FieldsSubset(expected, """{"intent":"altro","n":2,"nested":{"a":1}}""").Passed);
        var missing = EvalGraders.FieldsSubset(expected, """{"intent":"domanda","n":2}""");
        Assert.False(missing.Passed);
        Assert.Contains("nested", missing.Detail);
        Assert.False(EvalGraders.FieldsSubset(expected, "not json").Passed);
        Assert.False(EvalGraders.FieldsSubset(expected, "[1]").Passed);
    }

    [Fact]
    public void Graders_detail_is_truncated()
    {
        var actual = new string('x', 5000);

        var grade = EvalGraders.Equals("a", actual);

        Assert.False(grade.Passed);
        Assert.Contains(new string('x', 200), grade.Detail);
        Assert.DoesNotContain(new string('x', 201), grade.Detail);
        Assert.False(EvalGraders.NotContains(actual, "xx").Passed);
        Assert.DoesNotContain(new string('x', 201), EvalGraders.Contains(actual, "zzz").Detail);
    }

    [Fact]
    public void Graders_contains_not_contains_equals_and_required_fields()
    {
        Assert.True(EvalGraders.Equals("a", "a").Passed);
        Assert.True(EvalGraders.Contains("Hello World", "WORLD").Passed);
        Assert.False(EvalGraders.Contains("Hello", "xyz").Passed);
        Assert.True(EvalGraders.NotContains("Hello", "xyz").Passed);
        Assert.True(EvalGraders.RequiredFields("""{"a":1,"b":null}""", ["a", "b"]).Passed);
        var grade = EvalGraders.RequiredFields("""{"a":1}""", ["a", "b"]);
        Assert.False(grade.Passed);
        Assert.Contains("b", grade.Detail);
        Assert.False(EvalGraders.RequiredFields("oops", ["a"]).Passed);
    }

    private sealed class LambdaDomain(string category, Func<EvalCase, CancellationToken, Task<EvalGrade>> run) : IEvalDomain
    {
        public string Category { get; } = category;

        public Task<EvalGrade> RunAsync(EvalCase c, CancellationToken ct) => run(c, ct);
    }
}
