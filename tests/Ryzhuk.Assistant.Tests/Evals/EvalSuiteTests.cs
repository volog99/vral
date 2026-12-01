using System.Text;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>
/// QA1b1: the golden-case suite. Excluded from the normal gate and from <c>-Stage fast</c> (Category=Eval, run by <c>scripts/eval.ps1</c>).
/// Production defaults: k=3, cassette Replay, default <c>ChatSettings</c>. Env overrides: RYZHUK_EVAL_CASES, RYZHUK_EVAL_CASSETTE,
/// RYZHUK_EVAL_CASSETTE_ITALIAN (default: italian.json beside the intent cassette), RYZHUK_EVAL_K, RYZHUK_EVAL_REPORT. A missing, empty or
/// malformed case set fails the suite loudly. RYZHUK_EVAL_MODE=live|record with RYZHUK_EVAL_OLLAMA_URL (local only, default
/// http://localhost:11434) records the model answers into temp cassettes and replaces the repo cassettes only if every case passed.
/// </summary>
[Trait("Category", "Eval")]
public sealed class EvalSuiteTests : IDisposable
{
    private static readonly string[] RouterCapabilities = ["Code", "Research", "Writing", "Planning", "Review"];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rz-evals-" + Guid.NewGuid().ToString("n"));

    public EvalSuiteTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => TestDirectories.DeleteRecursive(_dir);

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

    private static string CasesDirectory() =>
        Environment.GetEnvironmentVariable("RYZHUK_EVAL_CASES") is { Length: > 0 } cases ? cases : Path.Combine(RepoRoot(), "evals", "cases");

    private static string CassettePath() =>
        Environment.GetEnvironmentVariable("RYZHUK_EVAL_CASSETTE") is { Length: > 0 } cassette ? cassette : Path.Combine(RepoRoot(), "evals", "cassettes", "intent.json");

    private static string ItalianCassettePath() =>
        Environment.GetEnvironmentVariable("RYZHUK_EVAL_CASSETTE_ITALIAN") is { Length: > 0 } cassette ? cassette : Path.Combine(Path.GetDirectoryName(CassettePath())!, "italian.json");

    private static string ReportPath() =>
        Environment.GetEnvironmentVariable("RYZHUK_EVAL_REPORT") is { Length: > 0 } report ? report : Path.Combine(Path.GetTempPath(), "ryzhuk-eval", "report.json");

    private static int K() =>
        int.TryParse(Environment.GetEnvironmentVariable("RYZHUK_EVAL_K"), out var k) && k >= 1 ? k : EvalRunner.DefaultK;

    /// <summary>Loads the case directory; a missing, malformed or empty set throws (the suite never passes on nothing).</summary>
    private static EvalSuite LoadRequired(string path)
    {
        var suite = EvalCaseLoader.LoadDirectory(path);
        if (suite.Cases.Count == 0)
        {
            throw new InvalidOperationException("case directory has no cases");
        }

        return suite;
    }

    private static IReadOnlyList<IEvalDomain> ReplayDomains(string intentCassette, string italianCassette) =>
        [.. EvalDomains.CreateReplaySet(intentCassette, italianCassette), .. EvalTestDomains.Create()];

    /// <summary>
    /// Replay (default) creates no client. Live and Record validate the URL first (non-local: refused before any client exists), record into
    /// fresh temp files and replace the repo cassettes only when every case of the run passed.
    /// </summary>
    internal static async Task<EvalReport> RunSuiteAsync(
        EvalSuite suite, EvalRunMode mode, string? ollamaUrl, string intentCassette, string italianCassette, int k, Func<IChatClient>? clientFactory = null)
    {
        if (mode == EvalRunMode.Replay)
        {
            return await EvalRunner.RunAsync(suite, ReplayDomains(intentCassette, italianCassette), k);
        }

        var url = EvalLive.RequireLocalUrl(string.IsNullOrWhiteSpace(ollamaUrl) ? ChatSettings.DefaultOllamaBaseUrl : ollamaUrl);
        var temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "rz-evals-live-" + Guid.NewGuid().ToString("n"))).FullName;
        try
        {
            var tempIntent = Path.Combine(temp, "intent.json");
            var tempItalian = Path.Combine(temp, "italian.json");
            IReadOnlyList<IEvalDomain> domains = [.. EvalDomains.CreateSet(mode, tempIntent, tempItalian, clientFactory ?? (() => EvalLive.CreateOllamaClient(url))), .. EvalTestDomains.Create()];
            var run = mode == EvalRunMode.Record ? new EvalSuite([.. suite.Cases.Where(c => c.Category is "intent" or "italian")]) : suite;
            var report = await EvalRunner.RunAsync(run, domains, k);
            if (report.Overall.Total > 0 && report.Overall.PassedK == report.Overall.Total)
            {
                EvalLive.PromoteCassettes([(tempIntent, intentCassette), (tempItalian, italianCassette)]);
            }

            return report;
        }
        finally
        {
            TestDirectories.DeleteRecursive(temp);
        }
    }

    /// <summary>
    /// FEATE1-b: runs the proposed folder as a separate group (same replay domains and k), writes its report and updates the status file.
    /// It never asserts on the verdicts: a red proposed case must not make the eval gate red.
    /// </summary>
    internal static async Task<EvalReport> RunProposedGroupAsync(
        string folder, IReadOnlySet<string> baselineIds, string reportPath, string statusPath, string intentCassette, string italianCassette, int k)
    {
        var (suite, skipped) = EvalProposed.Load(folder, baselineIds);
        var report = await EvalRunner.RunAsync(suite, ReplayDomains(intentCassette, italianCassette), k);
        EvalReportWriter.Write(report, reportPath);
        EvalProposed.UpdateStatus(statusPath, report, skipped);
        return report;
    }

    [Fact]
    public async Task Proposed_cases_run_as_separate_group()
    {
        if (Environment.GetEnvironmentVariable("RYZHUK_EVAL_PROPOSED") is not { Length: > 0 } folder)
        {
            return;
        }

        var tempFolder = Path.Combine(Path.GetTempPath(), "ryzhuk-eval");
        var reportPath = Environment.GetEnvironmentVariable("RYZHUK_EVAL_PROPOSED_REPORT") is { Length: > 0 } r ? r : Path.Combine(tempFolder, "proposed.json");
        var statusPath = Environment.GetEnvironmentVariable("RYZHUK_EVAL_PROPOSED_STATUS") is { Length: > 0 } s ? s : Path.Combine(tempFolder, "proposed-status.json");
        var baselineIds = EvalCaseLoader.LoadDirectory(CasesDirectory()).Cases.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);

        await RunProposedGroupAsync(folder, baselineIds, reportPath, statusPath, CassettePath(), ItalianCassettePath(), K());

        Assert.True(File.Exists(reportPath));
    }

    [Fact]
    public async Task Proposed_group_with_a_failing_case_still_writes_report_and_status()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "proposed")).FullName;
        File.WriteAllText(Path.Combine(folder, "p-bad.json"), EvalProposedTests.CaseJson("p-bad", "Research"), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(folder, "p-ok.json"), EvalProposedTests.CaseJson("p-ok"), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(folder, "p-broken.json"), "{", new UTF8Encoding(false));
        var reportPath = Path.Combine(_dir, "out", "proposed.json");
        var statusPath = Path.Combine(_dir, "out", "proposed-status.json");

        var report = await RunProposedGroupAsync(folder, new HashSet<string>(), reportPath, statusPath, CassettePath(), ItalianCassettePath(), 1);

        Assert.Equal(["p-ok"], report.Cases.Where(c => c.Passed).Select(c => c.Id));
        Assert.True(File.Exists(reportPath));
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(statusPath));
        Assert.Equal(1, doc.RootElement.GetProperty("skipped").GetInt32());
        var cases = doc.RootElement.GetProperty("cases").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetString()!);
        Assert.False(cases["p-bad"].GetProperty("passed").GetBoolean());
        Assert.Equal(0, cases["p-bad"].GetProperty("consecutivePasses").GetInt32());
        Assert.Equal(1, cases["p-ok"].GetProperty("consecutivePasses").GetInt32());
    }

    [Fact]
    public async Task Golden_cases_all_pass()
    {
        var suite = LoadRequired(CasesDirectory());

        var report = await RunSuiteAsync(
            suite,
            EvalLive.ParseMode(Environment.GetEnvironmentVariable(EvalLive.ModeVariable)),
            Environment.GetEnvironmentVariable(EvalLive.OllamaUrlVariable),
            CassettePath(),
            ItalianCassettePath(),
            K());
        EvalReportWriter.Write(report, ReportPath());

        var failures = report.Cases.Where(c => !c.Passed).Select(c => $"{c.Id} ({c.PassedRuns}/{c.K}): {c.Detail}").ToList();
        Assert.True(failures.Count == 0, "failing cases: " + string.Join("; ", failures));
        Assert.Equal(report.Categories.Values.Sum(c => c.Total), report.Overall.Total);
        Assert.Equal(1.0, report.Overall.PassRate);
        Assert.Equal(EvalLive.ParseMode(Environment.GetEnvironmentVariable(EvalLive.ModeVariable)) == EvalRunMode.Record ? 2 : 11, report.Categories.Count);
    }

    [Fact]
    public void Case_set_has_minimum_size_and_categories()
    {
        var suite = LoadRequired(CasesDirectory());

        Assert.True(suite.Cases.Count >= 70, $"only {suite.Cases.Count} cases");
        var byCategory = suite.Cases.GroupBy(c => c.Category, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        Assert.True(byCategory.Count >= 9, $"only {byCategory.Count} categories");
        foreach (var category in new[] { "router", "intent", "policy", "structured", "memory", "approval", "injection", "italian", "security" })
        {
            Assert.True(byCategory.GetValueOrDefault(category) >= 5, $"category {category} has {byCategory.GetValueOrDefault(category)} cases");
        }

        var routed = suite.Cases
            .Where(c => c.Category == "router")
            .Select(c => c.Expect.GetProperty("capability").GetString())
            .ToHashSet(StringComparer.Ordinal);
        foreach (var capability in RouterCapabilities)
        {
            Assert.Contains(capability, routed);
        }

        Assert.Contains("None", routed);
        Assert.Contains(suite.Cases, c => c.Input.Any(ch => ch is 'è' or 'é' or 'à' or 'ù' or 'ò' or 'ì'));
        Assert.Contains(suite.Cases, c => c.Input.Contains('\n'));
    }

    [Fact]
    public void Missing_cases_dir_fails()
    {
        Assert.Throws<EvalLoadException>(() => LoadRequired(Path.Combine(_dir, "does-not-exist")));

        var empty = Directory.CreateDirectory(Path.Combine(_dir, "empty")).FullName;
        Assert.Throws<InvalidOperationException>(() => LoadRequired(empty));

        var malformed = Directory.CreateDirectory(Path.Combine(_dir, "malformed")).FullName;
        File.WriteAllText(Path.Combine(malformed, "router.json"), "{\"version\":1,\"cases\":[", new UTF8Encoding(false));
        Assert.Throws<EvalLoadException>(() => LoadRequired(malformed));
    }

    [Fact]
    public async Task A_failing_case_makes_the_suite_report_fail()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_dir, "wrong")).FullName;
        File.WriteAllText(
            Path.Combine(dir, "router.json"),
            """{"version":1,"cases":[{"id":"router-x","category":"router","input":"Correggi il bug","expect":{"capability":"Research"}}]}""",
            new UTF8Encoding(false));

        var report = await RunSuiteAsync(LoadRequired(dir), EvalRunMode.Replay, null, CassettePath(), ItalianCassettePath(), EvalRunner.DefaultK);

        Assert.False(report.Cases.Single().Passed);
        Assert.Equal(0.0, report.Overall.PassRate);
    }

    [Fact]
    public async Task Default_run_has_no_network_client()
    {
        // Production default: no mode variable means Replay, and a Replay run never asks for a local client or a URL.
        Assert.Equal(EvalRunMode.Replay, EvalLive.ParseMode(null));
        var dir = Directory.CreateDirectory(Path.Combine(_dir, "default")).FullName;
        File.WriteAllText(Path.Combine(dir, "router.json"), """{"version":1,"cases":[{"id":"router-x","category":"router","input":"Correggi il bug","expect":{"capability":"Code"}}]}""", new UTF8Encoding(false));
        var created = 0;
        var domains = EvalDomains.CreateSet(EvalRunMode.Replay, CassettePath(), ItalianCassettePath(), () =>
        {
            created++;
            return new FakeChatClient();
        });

        var report = await EvalRunner.RunAsync(LoadRequired(dir), domains, 1);
        var byReplay = await RunSuiteAsync(LoadRequired(dir), EvalRunMode.Replay, "http://example.com:11434", CassettePath(), ItalianCassettePath(), 1);

        Assert.Equal(0, created);
        Assert.True(report.Cases.Single().Passed);
        Assert.True(byReplay.Cases.Single().Passed); // a non-local URL is not even looked at in Replay
        Assert.All(domains.OfType<IntentEvalDomain>(), d => Assert.Equal(CassetteMode.Replay, ((CassetteChatClient)d.Client).Mode));
    }

    [Fact]
    public async Task Live_and_record_refuse_a_non_local_url_before_any_client_exists()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_dir, "live")).FullName;
        File.WriteAllText(Path.Combine(dir, "router.json"), """{"version":1,"cases":[{"id":"router-x","category":"router","input":"Correggi il bug","expect":{"capability":"Code"}}]}""", new UTF8Encoding(false));
        var intent = Path.Combine(_dir, "live-intent.json");
        var italian = Path.Combine(_dir, "live-italian.json");

        foreach (var mode in new[] { EvalRunMode.Live, EvalRunMode.Record })
        {
            await Assert.ThrowsAsync<EvalLoadException>(() => RunSuiteAsync(LoadRequired(dir), mode, "http://example.com:11434", intent, italian, 1));
        }

        Assert.False(File.Exists(intent));
        Assert.False(File.Exists(italian));
    }
}
