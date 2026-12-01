using System.Text.Json;
using Ryzhuk.Assistant.Core.Broker;

namespace Ryzhuk.Assistant.Core.Evals;

public sealed record EvalCategoryResult(int Total, int PassedK, double PassRate);

/// <summary>One case: it passed only if all <see cref="K"/> runs passed (pass^k). <see cref="Detail"/> is short, redacted, never the input.</summary>
public sealed record EvalCaseResult(string Id, string Category, int PassedRuns, int K, bool Passed, string Detail);

public sealed record EvalReport(
    int Version,
    DateTimeOffset StartedAt,
    int K,
    IReadOnlyDictionary<string, EvalCategoryResult> Categories,
    EvalCategoryResult Overall,
    IReadOnlyList<EvalCaseResult> Cases);

/// <summary>Runs every case k times through the domain of its category; pass^k = share of cases whose k runs ALL passed.</summary>
public static class EvalRunner
{
    public const int DefaultK = 3;
    public const int ReportVersion = 1;

    public static async Task<EvalReport> RunAsync(
        EvalSuite suite,
        IEnumerable<IEvalDomain> domains,
        int k = DefaultK,
        CancellationToken ct = default,
        SecretRedactor? redactor = null,
        TimeProvider? time = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(k, 1);
        var byCategory = new Dictionary<string, IEvalDomain>(StringComparer.Ordinal);
        foreach (var domain in domains)
        {
            if (!byCategory.TryAdd(domain.Category, domain))
            {
                throw new ArgumentException($"duplicate domain for category '{domain.Category}'", nameof(domains));
            }
        }

        redactor ??= CassetteChatClient.DefaultRedactor();
        var startedAt = (time ?? TimeProvider.System).GetUtcNow();
        var results = new List<EvalCaseResult>();
        foreach (var c in suite.Cases)
        {
            ct.ThrowIfCancellationRequested();
            if (!byCategory.TryGetValue(c.Category, out var domain))
            {
                results.Add(new EvalCaseResult(c.Id, c.Category, 0, k, false, "no domain"));
                continue;
            }

            var passedRuns = 0;
            var failure = "";
            for (var run = 0; run < k; run++)
            {
                ct.ThrowIfCancellationRequested();
                var grade = await RunOnceAsync(domain, c, redactor, ct).ConfigureAwait(false);
                if (grade.Passed)
                {
                    passedRuns++;
                }
                else if (failure.Length == 0)
                {
                    failure = grade.Detail;
                }
            }

            var passed = passedRuns == k;
            results.Add(new EvalCaseResult(c.Id, c.Category, passedRuns, k, passed, passed ? "ok" : failure));
        }

        var categories = new SortedDictionary<string, EvalCategoryResult>(StringComparer.Ordinal);
        foreach (var group in results.GroupBy(r => r.Category, StringComparer.Ordinal))
        {
            categories[group.Key] = Summarize(group.ToList());
        }

        return new EvalReport(ReportVersion, startedAt, k, categories, Summarize(results), results);
    }

    private static EvalCategoryResult Summarize(IReadOnlyList<EvalCaseResult> cases)
    {
        var passed = cases.Count(r => r.Passed);
        return new EvalCategoryResult(cases.Count, passed, cases.Count == 0 ? 0 : (double)passed / cases.Count);
    }

    private static async Task<EvalGrade> RunOnceAsync(IEvalDomain domain, EvalCase c, SecretRedactor? redactor, CancellationToken ct)
    {
        try
        {
            var grade = await domain.RunAsync(c, ct).ConfigureAwait(false);
            // Domain text may quote model output: redact first (a missing redactor drops the text), then cap it.
            var detail = redactor is null ? "" : redactor.Redact(grade.Detail ?? "");
            return grade with { Detail = EvalGraders.Truncate(detail) };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Type name only: the message may quote the input or a secret.
            return new EvalGrade(false, ex.GetType().Name);
        }
    }
}

/// <summary>Writes the report as indented JSON, atomically.</summary>
public static class EvalReportWriter
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static void Write(EvalReport report, string path) =>
        EvalFiles.WriteAtomic(path, JsonSerializer.Serialize(report, Options));
}
