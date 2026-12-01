using Ryzhuk.Assistant.Core.Evals;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>EVALS1128C (FEATO3): the drift domain over the real sentinel, with production thresholds and the golden cases of <c>evals/cases/drift.json</c>.</summary>
public sealed partial class EvalDomainTests
{
    private static string DriftCase(int baseDays, int baseFailed, int lastFailed, string cards, string extra = "") =>
        "{\"baseDays\":" + baseDays + ",\"baseFailed\":" + baseFailed + ",\"lastFailed\":" + lastFailed + ",\"expectCards\":" + cards + extra + "}";

    [Fact]
    public async Task Drift_domain_cards_and_quiet_baseline()
    {
        var domain = new DriftEvalDomain();
        Assert.Equal("drift", domain.Category);

        // The golden file: every case passes, and it covers a card, the exact boundary, the short base and the two latency sides.
        var golden = EvalCaseLoader.LoadDirectory(GoldenCasesDirectory()).Cases.Where(c => c.Category == "drift").ToList();
        Assert.True(golden.Count >= 6, "drift golden cases: " + golden.Count);
        foreach (var goldenCase in golden)
        {
            var grade = await domain.RunAsync(goldenCase, CancellationToken.None);
            Assert.True(grade.Passed, goldenCase.Id + ": " + grade.Detail);
        }

        // Wrong expectations must fail (the domain grades, it does not echo).
        var errorsNotExpected = await domain.RunAsync(Case("drift", "x", DriftCase(14, 1, 4, "[]")), CancellationToken.None);
        var quietExpectedCard = await domain.RunAsync(Case("drift", "x", DriftCase(14, 1, 1, "[\"drift:errors\"]")), CancellationToken.None);
        var shortBaseExpectedCard = await domain.RunAsync(Case("drift", "x", DriftCase(13, 1, 4, "[\"drift:errors\"]")), CancellationToken.None);
        var wrongText = await domain.RunAsync(Case("drift", "x", DriftCase(14, 1, 4, "[\"drift:errors\"]", ",\"expectText\":\"dal 5% al 21%\"")), CancellationToken.None);
        var latencyUnder = await domain.RunAsync(Case("drift", "x", DriftCase(14, 1, 1, "[\"drift:latency\"]", ",\"baseDurationMs\":100,\"lastDurationMs\":190")), CancellationToken.None);
        Assert.False(errorsNotExpected.Passed);
        Assert.Contains("drift:errors", errorsNotExpected.Detail);
        Assert.False(quietExpectedCard.Passed);
        Assert.False(shortBaseExpectedCard.Passed);
        Assert.False(wrongText.Passed);
        Assert.False(latencyUnder.Passed);

        // Malformed cases fail closed.
        var noBase = await domain.RunAsync(Case("drift", "x", "{\"baseFailed\":1,\"lastFailed\":1,\"expectCards\":[]}"), CancellationToken.None);
        var tooManyDays = await domain.RunAsync(Case("drift", "x", DriftCase(15, 1, 1, "[]")), CancellationToken.None);
        var tooManyFailed = await domain.RunAsync(Case("drift", "x", DriftCase(14, 1, 16, "[]")), CancellationToken.None);
        var noCards = await domain.RunAsync(Case("drift", "x", "{\"baseDays\":14,\"baseFailed\":1,\"lastFailed\":1}"), CancellationToken.None);
        var badCardType = await domain.RunAsync(Case("drift", "x", DriftCase(14, 1, 1, "[1]")), CancellationToken.None);
        var badDuration = await domain.RunAsync(Case("drift", "x", DriftCase(14, 1, 1, "[]", ",\"lastDurationMs\":0")), CancellationToken.None);
        foreach (var malformed in new[] { noBase, tooManyDays, tooManyFailed, noCards, badCardType, badDuration })
        {
            Assert.False(malformed.Passed, malformed.Detail);
        }
    }

    private static string GoldenCasesDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Ryzhuk.Assistant.sln")))
            {
                return Path.Combine(dir.FullName, "evals", "cases");
            }
        }

        throw new InvalidOperationException("repository root not found");
    }
}
