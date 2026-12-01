using System.Text;
using Ryzhuk.Assistant.Core.Evals;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>FEATE1-b: <see cref="EvalHistory.Read"/> shows the proposed group apart from the baseline and fails closed to null on a bad status file.</summary>
public sealed class EvalHistoryProposedTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-history-proposed-" + Guid.NewGuid().ToString("n"));

    public EvalHistoryProposedTests() => Directory.CreateDirectory(Path.Combine(_root, "evals"));

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private void WriteEval(string name, string content) =>
        File.WriteAllText(Path.Combine(_root, "evals", name), content, new UTF8Encoding(false));

    internal static string Entry(string id, bool passed, int streak, bool stable, string category = "router") =>
        "{\"id\":\"" + id + "\",\"category\":\"" + category + "\",\"passed\":" + (passed ? "true" : "false") + ",\"consecutivePasses\":" + streak + ",\"stable\":" + (stable ? "true" : "false") + "}";

    internal static string Status(string cases, int version = 1, int skipped = 2) =>
        "{\"version\":" + version + ",\"updated\":\"2026-11-27T08:00:00+00:00\",\"skipped\":" + skipped + ",\"cases\":[" + cases + "]}";

    private QualityProposed? Proposed(Func<string, string>? redact = null) => EvalHistory.Read(_root, redact, CancellationToken.None).Proposed;

    [Fact]
    public void Read_exposes_the_proposed_group_apart_from_the_baseline()
    {
        WriteEval("baseline.json", "{\"passed\":78,\"total\":80,\"k\":3}");
        WriteEval("proposed-status.json", Status(Entry("p-stable", true, 3, true) + "," + Entry("p-trying", true, 1, false) + "," + Entry("p-red-SECRET", false, 0, false, "rou\\u0007ter")));

        var snapshot = EvalHistory.Read(_root, s => s.Replace("SECRET", "***", StringComparison.Ordinal), CancellationToken.None);

        Assert.Equal(new QualityBaseline(78, 80), snapshot.Baseline);
        Assert.Null(snapshot.Last);
        var proposed = Assert.IsType<QualityProposed>(snapshot.Proposed);
        Assert.Equal((3, 2, 1, 2), (proposed.Total, proposed.Passed, proposed.Stable, proposed.Skipped));
        Assert.Equal(["p-stable", "p-trying", "p-red-***"], proposed.Cases.Select(c => c.Id));
        Assert.Equal(new QualityProposedCase("p-stable", "router", true, 3, true), proposed.Cases[0]);
        Assert.Equal("router", proposed.Cases[2].Category);
    }

    [Fact]
    public void Read_caps_the_listed_cases_but_not_the_counts()
    {
        WriteEval("proposed-status.json", Status(string.Join(",", Enumerable.Range(0, 60).Select(i => Entry($"p-{i:00}", true, 1, false)))));

        var proposed = Assert.IsType<QualityProposed>(Proposed());

        Assert.Equal(60, proposed.Total);
        Assert.Equal(60, proposed.Passed);
        Assert.Equal(EvalHistory.MaxFailedCases, proposed.Cases.Count);
    }

    [Fact]
    public void Read_without_a_status_file_has_no_proposed_group()
    {
        Assert.Null(Proposed());
    }

    [Theory]
    [InlineData("malformed")]
    [InlineData("version")]
    [InlineData("stable-without-three")]
    [InlineData("failed-with-streak")]
    [InlineData("passed-with-zero-streak")]
    [InlineData("negative-skipped")]
    [InlineData("empty-id")]
    [InlineData("duplicate-id")]
    [InlineData("cases-not-array")]
    [InlineData("oversize")]
    public void Read_fails_closed_on_a_bad_proposed_status(string kind)
    {
        var content = kind switch
        {
            "malformed" => "{\"version\":1,\"cases\":[",
            "version" => Status(Entry("p-1", true, 1, false), version: 2),
            "stable-without-three" => Status(Entry("p-1", true, 1, true)),
            "failed-with-streak" => Status(Entry("p-1", false, 2, false)),
            "passed-with-zero-streak" => Status(Entry("p-1", true, 0, false)),
            "negative-skipped" => Status(Entry("p-1", true, 1, false), skipped: -1),
            "empty-id" => Status(Entry(" ", true, 1, false)),
            "duplicate-id" => Status(Entry("p-1", true, 1, false) + "," + Entry("p-1", true, 1, false)),
            "cases-not-array" => "{\"version\":1,\"skipped\":0,\"cases\":{}}",
            _ => Status(Entry("p-1", true, 1, false)).TrimEnd('}') + ",\"pad\":\"" + new string('a', EvalHistory.MaxFileBytes) + "\"}",
        };
        WriteEval("proposed-status.json", content);

        Assert.Null(Proposed());
    }
}
