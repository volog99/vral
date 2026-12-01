using Ryzhuk.Assistant.Core.Evals;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>EVALS1128C (STAB8): the executor domain, whose approval poll must follow the clock injected into the service.</summary>
public sealed partial class EvalDomainTests
{
    private static string ExecutorCase(string steps, string polls) => "{\"steps\":" + steps + ",\"expectPolls\":" + polls + "}";

    [Fact]
    public async Task Executor_domain_approval_expiry_on_injected_clock()
    {
        var domain = new ExecutorEvalDomain();
        Assert.Equal("executor", domain.Category);

        var golden = EvalCaseLoader.LoadDirectory(GoldenCasesDirectory()).Cases.Where(c => c.Category == "executor").ToList();
        Assert.True(golden.Count >= 3, "executor golden cases: " + golden.Count);
        foreach (var goldenCase in golden)
        {
            var grade = await domain.RunAsync(goldenCase, CancellationToken.None);
            Assert.True(grade.Passed, goldenCase.Id + ": " + grade.Detail);
        }

        // Wrong expectations fail with the observed states.
        var neverExpires = await domain.RunAsync(Case("executor", "x", ExecutorCase("[\"run\",\"past:1\",\"poll\"]", "[\"Pending\"]")), CancellationToken.None);
        var expiresEarly = await domain.RunAsync(Case("executor", "x", ExecutorCase("[\"run\",\"before:1\",\"poll\"]", "[\"NotGranted\"]")), CancellationToken.None);
        Assert.False(neverExpires.Passed);
        Assert.Contains("NotGranted", neverExpires.Detail);
        Assert.False(expiresEarly.Passed);

        // Malformed cases fail closed.
        var noSteps = await domain.RunAsync(Case("executor", "x", ExecutorCase("[]", "[]")), CancellationToken.None);
        var pollFirst = await domain.RunAsync(Case("executor", "x", ExecutorCase("[\"poll\"]", "[\"Pending\"]")), CancellationToken.None);
        var twoRuns = await domain.RunAsync(Case("executor", "x", ExecutorCase("[\"run\",\"run\"]", "[]")), CancellationToken.None);
        var badMinutes = await domain.RunAsync(Case("executor", "x", ExecutorCase("[\"run\",\"past:0\",\"poll\"]", "[\"NotGranted\"]")), CancellationToken.None);
        var hugeMinutes = await domain.RunAsync(Case("executor", "x", ExecutorCase("[\"run\",\"past:99999\",\"poll\"]", "[\"NotGranted\"]")), CancellationToken.None);
        var unknownStep = await domain.RunAsync(Case("executor", "x", ExecutorCase("[\"run\",\"explode\"]", "[]")), CancellationToken.None);
        var noPolls = await domain.RunAsync(Case("executor", "x", "{\"steps\":[\"run\"]}"), CancellationToken.None);
        foreach (var malformed in new[] { noSteps, pollFirst, twoRuns, badMinutes, hugeMinutes, unknownStep, noPolls })
        {
            Assert.False(malformed.Passed, malformed.Detail);
        }
    }
}
