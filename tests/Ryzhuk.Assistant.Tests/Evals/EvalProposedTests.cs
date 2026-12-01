using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Evals;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>FEATE1-b: the proposed-case folder is loaded per file (a bad file never takes the others down) and its status file counts green runs.</summary>
public sealed class EvalProposedTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rz-proposed-" + Guid.NewGuid().ToString("n"));

    public EvalProposedTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => TestDirectories.DeleteRecursive(_dir);

    internal static string CaseJson(string id, string capability = "Code") =>
        "{\"version\":1,\"cases\":[{\"id\":\"" + id + "\",\"category\":\"router\",\"input\":\"Correggi il bug\",\"expect\":{\"capability\":\"" + capability + "\"}}]}";

    private string Write(string folder, string name, string content)
    {
        var path = Path.Combine(_dir, folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    private static EvalReport Report(params (string Id, string Category, bool Passed)[] cases) =>
        new(EvalRunner.ReportVersion, DateTimeOffset.UnixEpoch, 3, new Dictionary<string, EvalCategoryResult>(), new EvalCategoryResult(cases.Length, cases.Count(c => c.Passed), 0),
            [.. cases.Select(c => new EvalCaseResult(c.Id, c.Category, c.Passed ? 3 : 0, 3, c.Passed, c.Passed ? "ok" : "x"))]);

    private static JsonElement[] StatusCases(string path, out JsonElement root)
    {
        var doc = JsonDocument.Parse(File.ReadAllText(path));
        root = doc.RootElement;
        return [.. root.GetProperty("cases").EnumerateArray()];
    }

    [Fact]
    public void Load_skips_bad_files_and_baseline_ids()
    {
        Write("p", "a-good.json", CaseJson("proposed-a"));
        Write("p", "b-good.json", CaseJson("proposed-b"));
        Write("p", "c-malformed.json", "{\"version\":1,\"cases\":[");
        Write("p", "d-version.json", CaseJson("proposed-v").Replace("\"version\":1", "\"version\":2", StringComparison.Ordinal));
        Write("p", "e-baseline.json", CaseJson("router-001"));
        Write("p", "f-invalid.json", CaseJson("").Replace("\"id\":\"\"", "\"id\":\" \"", StringComparison.Ordinal));
        Write("p", "g-duplicate.json", CaseJson("proposed-a", "Research"));
        Write("p", "notes.txt", "not a case file");
        var huge = Path.Combine(_dir, "p", "h-huge.json");
        using (var stream = File.Create(huge))
        {
            stream.SetLength(9L * 1024 * 1024);
        }

        var (suite, skipped) = EvalProposed.Load(Path.Combine(_dir, "p"), new HashSet<string>(StringComparer.Ordinal) { "router-001" });

        Assert.Equal(["proposed-a", "proposed-b"], suite.Cases.Select(c => c.Id));
        Assert.Equal("Code", suite.Cases[0].Expect.GetProperty("capability").GetString());
        Assert.Equal(6, skipped);
    }

    [Fact]
    public void Load_of_a_missing_folder_is_empty()
    {
        var missing = EvalProposed.Load(Path.Combine(_dir, "nope"), new HashSet<string>());
        Directory.CreateDirectory(Path.Combine(_dir, "empty"));
        var empty = EvalProposed.Load(Path.Combine(_dir, "empty"), new HashSet<string>());

        Assert.Empty(missing.Suite.Cases);
        Assert.Equal(0, missing.Skipped);
        Assert.Empty(empty.Suite.Cases);
        Assert.Equal(0, empty.Skipped);
    }

    [Fact]
    public void Load_reads_at_most_200_files()
    {
        for (var i = 0; i < 205; i++)
        {
            Write("many", $"case-{i:000}.json", CaseJson($"proposed-{i:000}"));
        }

        var (suite, skipped) = EvalProposed.Load(Path.Combine(_dir, "many"), new HashSet<string>());

        Assert.Equal(200, suite.Cases.Count);
        Assert.Equal(5, skipped);
        Assert.DoesNotContain(suite.Cases, c => c.Id == "proposed-204");
    }

    [Fact]
    public void Three_green_runs_make_a_case_stable_and_a_red_resets_it()
    {
        var status = Path.Combine(_dir, "evals", "proposed-status.json");
        var now = new FixedTime(new DateTimeOffset(2026, 11, 27, 8, 0, 0, TimeSpan.Zero));
        var expected = new (bool Passed, int Streak, bool Stable)[] { (true, 1, false), (true, 2, false), (true, 3, true), (true, 4, true), (false, 0, false), (true, 1, false) };

        foreach (var step in expected)
        {
            EvalProposed.UpdateStatus(status, Report(("p-1", "router", step.Passed), ("p-gone", "router", true)), 2, now);
            var c = StatusCases(status, out var root).Single(x => x.GetProperty("id").GetString() == "p-1");
            Assert.Equal(step.Passed, c.GetProperty("passed").GetBoolean());
            Assert.Equal(step.Streak, c.GetProperty("consecutivePasses").GetInt32());
            Assert.Equal(step.Stable, c.GetProperty("stable").GetBoolean());
            Assert.Equal(1, root.GetProperty("version").GetInt32());
            Assert.Equal(2, root.GetProperty("skipped").GetInt32());
            Assert.StartsWith("2026-11-27", root.GetProperty("updated").GetString(), StringComparison.Ordinal);
            Assert.Equal("router", c.GetProperty("category").GetString());
        }

        // A case that left the report is dropped, and coming back starts from zero.
        EvalProposed.UpdateStatus(status, Report(("p-1", "router", true)), 0, now);
        var only = Assert.Single(StatusCases(status, out _));
        Assert.Equal("p-1", only.GetProperty("id").GetString());
        EvalProposed.UpdateStatus(status, Report(("p-1", "router", true), ("p-gone", "router", true)), 0, now);
        var back = StatusCases(status, out _).Single(x => x.GetProperty("id").GetString() == "p-gone");
        Assert.Equal(1, back.GetProperty("consecutivePasses").GetInt32());
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(status)!, "*.tmp"));
    }

    [Theory]
    [InlineData("garbage{{")]
    [InlineData("{\"version\":2,\"cases\":[{\"id\":\"p-1\",\"category\":\"router\",\"passed\":true,\"consecutivePasses\":5,\"stable\":true}]}")]
    [InlineData("OVERSIZE")]
    [InlineData("[1,2]")]
    [InlineData("{\"version\":\"1\",\"cases\":[{\"id\":\"p-1\",\"category\":\"router\",\"passed\":true,\"consecutivePasses\":5,\"stable\":true}]}")]
    [InlineData("{\"version\":1,\"cases\":[{\"id\":\"p-1\",\"category\":\"router\",\"passed\":true,\"consecutivePasses\":\"3\",\"stable\":false}]}")]
    [InlineData("{\"version\":1,\"cases\":[{\"id\":\"p-1\",\"category\":\"router\",\"passed\":true,\"consecutivePasses\":5,\"stable\":\"yes\"}]}")]
    [InlineData("{\"version\":{\"v\":1},\"cases\":[{\"id\":\"p-1\",\"category\":\"router\",\"passed\":true,\"consecutivePasses\":5,\"stable\":true}]}")]
    public void A_corrupt_status_file_restarts_from_zero(string previous)
    {
        var status = Path.Combine(_dir, "evals", "proposed-status.json");
        var content = previous == "OVERSIZE"
            ? "{\"version\":1,\"cases\":[{\"id\":\"p-1\",\"category\":\"router\",\"passed\":true,\"consecutivePasses\":5,\"stable\":true}],\"pad\":\"" + new string('a', 1024 * 1024) + "\"}"
            : previous;
        Write("evals", "proposed-status.json", content);

        EvalProposed.UpdateStatus(status, Report(("p-1", "router", true)), 0);

        var c = Assert.Single(StatusCases(status, out _));
        Assert.Equal(1, c.GetProperty("consecutivePasses").GetInt32());
        Assert.False(c.GetProperty("stable").GetBoolean());
    }

    [Fact]
    public void A_non_numeric_streak_restarts_only_that_case_and_keeps_the_others()
    {
        var status = Path.Combine(_dir, "evals", "proposed-status.json");
        Write("evals", "proposed-status.json",
            "{\"version\":1,\"cases\":[{\"id\":\"p-1\",\"consecutivePasses\":\"3\"},{\"id\":\"p-2\",\"consecutivePasses\":2}]}");

        EvalProposed.UpdateStatus(status, Report(("p-1", "router", true), ("p-2", "router", true)), 0);

        var cases = StatusCases(status, out _).ToDictionary(c => c.GetProperty("id").GetString()!, c => c.GetProperty("consecutivePasses").GetInt32());
        Assert.Equal(1, cases["p-1"]);
        Assert.Equal(3, cases["p-2"]);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
