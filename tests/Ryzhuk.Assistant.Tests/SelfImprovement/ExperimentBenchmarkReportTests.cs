using System.Text;
using Ryzhuk.Assistant.Core.SelfImprovement;
using Xunit;

namespace Ryzhuk.Assistant.Tests.SelfImprovement;

/// <summary>
/// TASK-017: the self-assessment report a measured check prints is UNTRUSTED text. The reader is bounded (size, depth, number of
/// results, id shape); anything that does not fit makes the whole report unreadable, which means "no benchmarks" and never a pass.
/// </summary>
public sealed class ExperimentBenchmarkReportTests
{
    private static string Result(string id, string status = "pass", string? extra = null) =>
        $$"""{"benchmark_id":"{{id}}","status":"{{status}}"{{extra}}}""";

    private static string Report(params string[] results) => "{\"results\":[" + string.Join(",", results) + "]}";

    [Fact]
    public void A_valid_report_is_read()
    {
        var text = Report(
            Result("core.policy.deny-dangerous"),
            Result("perf.parse", "regression", ",\"category\":\"Performance\",\"metric_name\":\"latency\",\"metric_value\":12.5,\"unit\":\"ms\",\"summary\":\"IGNORED TEXT\""));

        var benchmarks = ExperimentBenchmarkReport.TryParse(text);

        Assert.NotNull(benchmarks);
        Assert.Equal(2, benchmarks.Count);
        Assert.Equal(new ExperimentBenchmark("core.policy.deny-dangerous", null, "pass", null, null, null), benchmarks[0]);
        Assert.Equal(new ExperimentBenchmark("perf.parse", "performance", "regression", "latency", 12.5, "ms"), benchmarks[1]);
    }

    [Fact]
    public void Camel_case_pascal_case_and_short_keys_and_status_spellings_are_read()
    {
        var text = """{"Results":[{"benchmarkId":"a","Status":"NotTested"},{"id":"b","status":"not-tested"},{"BenchmarkId":"c","status":"Pass","MetricValue":3}]}""";

        var benchmarks = ExperimentBenchmarkReport.TryParse(text);

        Assert.NotNull(benchmarks);
        Assert.Equal(["not_tested", "not_tested", "pass"], benchmarks.Select(b => b.Status));
        Assert.Equal(3, benchmarks[2].MetricValue);
    }

    [Fact]
    public void The_report_is_found_on_the_last_line_of_a_longer_output()
    {
        var text = "restoring...\nbuild ok\n" + Report(Result("a")) + "\n";

        var benchmarks = ExperimentBenchmarkReport.TryParse(text);

        Assert.NotNull(benchmarks);
        Assert.Equal("a", Assert.Single(benchmarks).Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("[output withheld]")]
    [InlineData("not json at all")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"results\":{}}")]
    [InlineData("{\"results\":[1]}")]
    [InlineData("{\"results\":[{\"status\":\"pass\"}]}")]
    public void Anything_that_is_not_a_report_is_unreadable(string? text)
    {
        Assert.Null(ExperimentBenchmarkReport.TryParse(text));
    }

    [Fact]
    public void An_oversized_report_is_unreadable()
    {
        var filler = new string('x', ExperimentBenchmarkReport.MaxChars);
        var text = Report(Result("a", extra: $",\"summary\":\"{filler}\""));

        Assert.True(text.Length > ExperimentBenchmarkReport.MaxChars);
        Assert.Null(ExperimentBenchmarkReport.TryParse(text));
    }

    [Fact]
    public void A_deeply_nested_report_is_unreadable()
    {
        var depth = ExperimentBenchmarkReport.MaxDepth + 20;
        var nested = new StringBuilder().Append('[', depth).Append(']', depth).ToString();
        var text = Report(Result("a", extra: $",\"evidence\":{nested}"));

        Assert.Null(ExperimentBenchmarkReport.TryParse(text));
    }

    [Fact]
    public void More_than_two_hundred_results_are_unreadable_and_exactly_two_hundred_are_read()
    {
        var ok = ExperimentBenchmarkReport.TryParse(Report([.. Enumerable.Range(0, ExperimentBenchmarkReport.MaxResults).Select(i => Result($"b{i}"))]));
        var tooMany = ExperimentBenchmarkReport.TryParse(Report([.. Enumerable.Range(0, ExperimentBenchmarkReport.MaxResults + 1).Select(i => Result($"b{i}"))]));

        Assert.NotNull(ok);
        Assert.Equal(ExperimentBenchmarkReport.MaxResults, ok.Count);
        Assert.Null(tooMany);
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("semi;colon")]
    [InlineData("slash/id")]
    [InlineData("new\\nline")]
    [InlineData("unicode-\\u00e9")]
    [InlineData("<script>")]
    public void A_bad_id_makes_the_whole_report_unreadable(string id)
    {
        Assert.Null(ExperimentBenchmarkReport.TryParse(Report(Result("good"), Result(id))));
    }

    [Fact]
    public void An_id_longer_than_sixty_four_characters_is_unreadable_and_sixty_four_is_read()
    {
        Assert.NotNull(ExperimentBenchmarkReport.TryParse(Report(Result(new string('a', 64)))));
        Assert.Null(ExperimentBenchmarkReport.TryParse(Report(Result(new string('a', 65)))));
    }

    [Theory]
    [InlineData("pass")]
    [InlineData("a.b:c-d_e")]
    public void A_valid_id_is_accepted(string id)
    {
        Assert.True(ExperimentBenchmarkReport.IsValidId(id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("a\n")]
    public void An_invalid_id_is_refused(string? id)
    {
        Assert.False(ExperimentBenchmarkReport.IsValidId(id));
    }

    [Fact]
    public void An_unknown_status_a_repeated_id_or_a_repeated_key_is_unreadable()
    {
        Assert.Null(ExperimentBenchmarkReport.TryParse(Report(Result("a", "great"))));
        Assert.Null(ExperimentBenchmarkReport.TryParse(Report(Result("a"), Result("a", "fail"))));
        Assert.Null(ExperimentBenchmarkReport.TryParse("{\"results\":[{\"id\":\"a\",\"status\":\"pass\",\"status\":\"fail\"}]}"));
        Assert.Null(ExperimentBenchmarkReport.TryParse("{\"results\":[{\"id\":\"a\",\"benchmark_id\":\"b\",\"status\":\"pass\"}]}"));
    }

    [Fact]
    public void A_descriptive_field_that_does_not_fit_is_dropped_without_losing_the_benchmark()
    {
        var text = Report(Result("a", extra: ",\"category\":\"has space\",\"metric_name\":\"x y\",\"metric_value\":\"NaN\",\"unit\":\"" + new string('u', 40) + "\""));

        var benchmark = Assert.Single(ExperimentBenchmarkReport.TryParse(text)!);

        Assert.Equal(new ExperimentBenchmark("a", null, "pass", null, null, null), benchmark);
    }

    [Theory]
    [InlineData("pass", "pass")]
    [InlineData("Fail", "fail")]
    [InlineData("NotTested", "not_tested")]
    [InlineData("INCONCLUSIVE", "inconclusive")]
    [InlineData("Blocked", "blocked")]
    [InlineData("regression", "regression")]
    public void Status_names_are_normalized(string name, string expected)
    {
        Assert.Equal(expected, ExperimentBenchmarkStatuses.Normalize(name));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ok")]
    [InlineData("passed")]
    public void An_unknown_status_name_is_never_a_pass(string? name)
    {
        Assert.Null(ExperimentBenchmarkStatuses.Normalize(name));
    }
}
