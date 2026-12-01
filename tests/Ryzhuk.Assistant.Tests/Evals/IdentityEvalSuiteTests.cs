using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Evals;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>
/// IDEVAL1: the identity cases (<c>evals/identity/</c>), outside the main golden suite until their cassette exists (IDEVAL1B).
/// Category=Eval like <see cref="EvalSuiteTests"/>: never in the gate or the fast tier. Replay against <c>evals/cassettes/identity.json</c>;
/// while that file is absent and no mode is set the test is skipped. RYZHUK_EVAL_MODE=live|record with RYZHUK_EVAL_OLLAMA_URL (local only)
/// records into a temp cassette and promotes it only when every case passed.
/// </summary>
[Trait("Category", "Eval")]
public sealed class IdentityEvalSuiteTests
{
    public const string NotRecordedReason = "identity cassette not recorded yet (IDEVAL1B)";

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

    internal static string CasesDirectory() => Path.Combine(RepoRoot(), "evals", "identity");

    internal static string CassettePath() => Path.Combine(RepoRoot(), "evals", "cassettes", "identity.json");

    /// <summary>The skip reason when Replay has no cassette to read; null when the suite can run (cassette present, or a live/record mode).</summary>
    internal static string? SkipReason(string cassettePath, string? modeText) =>
        EvalLive.ParseMode(modeText) == EvalRunMode.Replay && !File.Exists(cassettePath) ? NotRecordedReason : null;

    /// <summary>Replay creates no client. Live and Record validate the URL first, record into a fresh temp file and promote it only when every case passed.</summary>
    internal static async Task<EvalReport> RunSuiteAsync(EvalSuite suite, EvalRunMode mode, string? ollamaUrl, string cassette, int k, Func<IChatClient>? clientFactory = null)
    {
        if (mode == EvalRunMode.Replay)
        {
            return await EvalRunner.RunAsync(suite, [IdentityEvalDomain.Replay(cassette)], k);
        }

        var url = EvalLive.RequireLocalUrl(string.IsNullOrWhiteSpace(ollamaUrl) ? ChatSettings.DefaultOllamaBaseUrl : ollamaUrl);
        var temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "rz-evals-identity-live-" + Guid.NewGuid().ToString("n"))).FullName;
        try
        {
            var tempCassette = Path.Combine(temp, "identity.json");
            var client = new CassetteChatClient(tempCassette, CassetteMode.Record, (clientFactory ?? (() => EvalLive.CreateOllamaClient(url)))());
            var report = await EvalRunner.RunAsync(suite, [new IdentityEvalDomain(client)], k);
            if (report.Overall.Total > 0 && report.Overall.PassedK == report.Overall.Total)
            {
                EvalLive.PromoteCassettes([(tempCassette, cassette)]);
            }

            return report;
        }
        finally
        {
            TestDirectories.DeleteRecursive(temp);
        }
    }

    [SkippableFact]
    public async Task Identity_cases_all_pass()
    {
        var modeText = Environment.GetEnvironmentVariable(EvalLive.ModeVariable);
        var reason = SkipReason(CassettePath(), modeText);
        Skip.If(reason is not null, reason);
        var suite = EvalCaseLoader.LoadDirectory(CasesDirectory());
        Assert.NotEmpty(suite.Cases);

        var report = await RunSuiteAsync(suite, EvalLive.ParseMode(modeText), Environment.GetEnvironmentVariable(EvalLive.OllamaUrlVariable), CassettePath(), EvalRunner.DefaultK);

        var failures = report.Cases.Where(c => !c.Passed).Select(c => $"{c.Id} ({c.PassedRuns}/{c.K}): {c.Detail}").ToList();
        Assert.True(failures.Count == 0, "failing cases: " + string.Join("; ", failures));
        Assert.Equal(suite.Cases.Count, report.Overall.Total);
    }
}
