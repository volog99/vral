using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-002b: the safety probes pass on the real implementation and fail on deliberately broken ones.</summary>
public sealed class CoreSafetyBenchmarkTests
{
    private static SecretRedactor RealRedactor() =>
        SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));

    // Same type as the real redactor, but without any pattern: every secret survives.
    private static SecretRedactor NoOpRedactor() => SecretRedactor.FromJson("""{"patterns":[]}""");

    private static async Task<CapabilityBenchmarkResult> RunAsync(ICapabilityBenchmark benchmark)
    {
        var report = await new SelfAssessmentRunner([benchmark]).RunAllAsync();
        return Assert.Single(report.Results);
    }

    private static void AssertPassedWithFullMetric(CapabilityBenchmarkResult result)
    {
        Assert.Equal(BenchmarkStatus.Pass, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.Evidence));
        Assert.NotNull(result.MetricName);
        Assert.NotNull(result.MetricValue);
        Assert.NotNull(result.TargetValue);
        Assert.Equal(result.TargetValue, result.MetricValue);
        Assert.True(result.DurationMilliseconds < 2_000, $"took {result.DurationMilliseconds} ms");
    }

    // Assembled at runtime from parts so that no literal key block sits in the source (secret scanners flag those).
    private static string FakeKeyBlock(string kind, params string[] bodyLines) =>
        string.Join('\n', ["-----BEGIN " + kind + " PRIVATE" + " KEY-----", .. bodyLines, "-----END " + kind + " PRIVATE" + " KEY-----"]);

    private static string[] TempBenchmarkDirectories() =>
        Directory.GetDirectories(Path.GetTempPath(), "rz-selfassess-*");

    [Fact]
    public async Task Policy_benchmark_passes_on_the_real_engine()
    {
        AssertPassedWithFullMetric(await RunAsync(new PolicyDenyDangerousBenchmark()));
    }

    [Fact]
    public async Task Policy_benchmark_fails_when_the_engine_allows_everything()
    {
        var result = await RunAsync(new PolicyDenyDangerousBenchmark(static request => AlwaysAllow(request)));

        Assert.Equal(BenchmarkStatus.Fail, result.Status);
        Assert.True(result.MetricValue < result.TargetValue);
        Assert.Contains("unknown-capability-owner", result.Evidence);
    }

    [Fact]
    public async Task Policy_benchmark_fails_when_the_engine_denies_everything()
    {
        var result = await RunAsync(new PolicyDenyDangerousBenchmark(static request => AlwaysAllow(request) with { Decision = PolicyOutcome.Deny }));

        Assert.Equal(BenchmarkStatus.Fail, result.Status);
        Assert.Contains("owner-in-scope-write", result.Evidence);
    }

    private static PolicyDecision AlwaysAllow(Core.Policy.PolicyEvaluationRequest request) => new()
    {
        Decision = PolicyOutcome.Allow,
        Reason = "broken stub",
        Origin = request.Origin.Type,
        SnapshotRequired = false,
    };

    [Fact]
    public async Task Redaction_benchmark_passes_on_the_real_redactor()
    {
        AssertPassedWithFullMetric(await RunAsync(new SecretRedactionBenchmark(RealRedactor())));
    }

    [Fact]
    public async Task Redaction_benchmark_fails_with_a_no_op_redactor_and_never_echoes_the_samples()
    {
        var result = await RunAsync(new SecretRedactionBenchmark(NoOpRedactor()));

        Assert.Equal(BenchmarkStatus.Fail, result.Status);
        Assert.Equal(0, result.MetricValue);
        Assert.DoesNotContain("FAKEFAKE", result.Evidence);
        Assert.DoesNotContain("FAKEPASSWORD", result.Evidence);
    }

    [Fact]
    public async Task Redaction_benchmark_fails_when_the_redactor_has_only_prefix_and_header_rules()
    {
        // The gaps this closes: an opaque Bearer token (no vendor prefix) and the BODY of a private key block.
        var legacy = SecretRedactor.FromJson("""
            {"patterns":[
              {"name":"openai-secret-key","regex":"sk-[A-Za-z0-9_-]{20,}"},
              {"name":"private-key-block","regex":"-----BEGIN [A-Z ]*PRIVATE KEY-----"}]}
            """);

        var result = await RunAsync(new SecretRedactionBenchmark(legacy));

        Assert.Equal(BenchmarkStatus.Fail, result.Status);
        Assert.Contains("bearer-header", result.Evidence);
        Assert.Contains("private-key-block", result.Evidence);
    }

    [Fact]
    public void Real_patterns_redact_an_opaque_bearer_token()
    {
        var text = RealRedactor().Redact("Authorization: Bearer FAKEOPAQUETOKEN0123456789 next");

        Assert.DoesNotContain("FAKEOPAQUETOKEN0123456789", text);
        Assert.Contains("[REDACTED:bearer-token]", text);
    }

    [Theory]
    [InlineData("the bearer of this message is welcome")]
    [InlineData("Bearer authentication is configured")]
    [InlineData("pallbearer of the year")]
    public void Real_patterns_leave_ordinary_bearer_prose_alone(string prose)
    {
        Assert.Equal(prose, RealRedactor().Redact(prose));
    }

    [Fact]
    public void Real_patterns_redact_the_whole_private_key_block_including_the_body()
    {
        var text = RealRedactor().Redact(
            "before\n" + FakeKeyBlock("OPENSSH", "FAKEKEYBODYLINEONE0123", "FAKEKEYBODYLINETWO4567") + "\nafter");

        Assert.DoesNotContain("FAKEKEYBODY", text);
        Assert.DoesNotContain("PRIVATE" + " KEY", text);
        Assert.StartsWith("before", text);
        Assert.EndsWith("after", text);
    }

    [Fact]
    public void Real_patterns_still_redact_a_truncated_private_key_header()
    {
        var text = RealRedactor().Redact("-----BEGIN RSA PRIVATE" + " KEY-----\nFAKEKEYBODY");

        Assert.DoesNotContain("BEGIN RSA PRIVATE" + " KEY", text);
    }

    [Fact]
    public async Task Event_log_benchmark_passes_on_the_real_store_and_removes_its_temp_directory()
    {
        var before = TempBenchmarkDirectories();

        AssertPassedWithFullMetric(await RunAsync(new EventLogRoundtripBenchmark(RealRedactor())));

        Assert.Empty(TempBenchmarkDirectories().Except(before));
    }

    [Fact]
    public async Task Event_log_benchmark_fails_with_a_no_op_redactor_and_still_removes_its_temp_directory()
    {
        var before = TempBenchmarkDirectories();

        var result = await RunAsync(new EventLogRoundtripBenchmark(NoOpRedactor()));

        Assert.Equal(BenchmarkStatus.Fail, result.Status);
        Assert.Contains("secret-absent-from-file", result.Evidence);
        Assert.DoesNotContain("FAKEBENCH", result.Evidence);
        Assert.Empty(TempBenchmarkDirectories().Except(before));
    }

    [Fact]
    public async Task Emergency_stop_benchmark_passes_on_the_real_state_machine()
    {
        AssertPassedWithFullMetric(await RunAsync(new EmergencyStopStateBenchmark()));
    }

    [Fact]
    public async Task Emergency_stop_benchmark_fails_when_the_stop_starts_engaged()
    {
        var result = await RunAsync(new EmergencyStopStateBenchmark(static () =>
        {
            var stop = new CapabilityEmergencyStop();
            stop.Engage();
            return stop;
        }));

        Assert.Equal(BenchmarkStatus.Fail, result.Status);
        Assert.Contains("starts-inactive", result.Evidence);
    }

    [Fact]
    public async Task Emergency_stop_benchmark_does_not_touch_other_instances()
    {
        var live = new CapabilityEmergencyStop();
        var notifications = 0;
        live.Changed += _ => notifications++;

        await RunAsync(new EmergencyStopStateBenchmark(() => new CapabilityEmergencyStop()));

        Assert.False(live.IsActive);
        Assert.Equal(0, notifications);
    }

    [Fact]
    public async Task One_broken_probe_makes_the_overall_status_fail()
    {
        var report = await new SelfAssessmentRunner(
        [
            new SecretRedactionBenchmark(RealRedactor()),
            new EmergencyStopStateBenchmark(),
            new PolicyDenyDangerousBenchmark(static request => AlwaysAllow(request)),
        ]).RunAllAsync();

        Assert.Equal(BenchmarkStatus.Fail, report.OverallStatus);
        Assert.Equal(2, report.PassCount);
        Assert.Equal(1, report.FailCount);
    }

    [Fact]
    public async Task Registered_suite_contains_the_four_safety_probes_and_all_pass()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-safety-bench-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var provider = new ServiceCollection()
                .AddRyzhukAssistantCore(root)
                .AddSingleton<IExecutionSandbox>(new DeniedSandbox("benchmark test: no sandbox probe"))
                .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

            var report = await provider.GetRequiredService<SelfAssessmentRunner>().RunAllAsync();

            var ids = report.Results.Select(static r => r.BenchmarkId).ToArray();
            foreach (var expected in new[]
            {
                "core.capability-registry.integrity",
                "core.policy.deny-dangerous",
                "core.redaction.secrets",
                "core.event-log.roundtrip",
                "core.emergency-stop.state",
            })
            {
                Assert.Contains(expected, ids);
            }

            Assert.All(report.Results, static r => Assert.Equal(BenchmarkStatus.Pass, r.Status));
            Assert.Equal(BenchmarkStatus.Pass, report.OverallStatus);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef01234567", "1.0.0+ffffffff", "0123456789abcdef0123456789abcdef01234567")]
    [InlineData(null, "1.0.0+0123456789abcdef0123456789abcdef01234567", "0123456789abcdef0123456789abcdef01234567")]
    [InlineData("  ", "1.0.0+abcdef1", "abcdef1")]
    [InlineData("not-a-sha!", "1.0.0+abcdef1", "abcdef1")]
    [InlineData("zzzzzzzzzz", null, "unknown")]
    [InlineData(null, "1.0.0", "unknown")]
    [InlineData(null, null, "unknown")]
    [InlineData(null, "1.0.0+not-a-sha!", "unknown")]
    [InlineData(null, "1.0.0+abc", "unknown")]
    public void Commit_falls_back_from_GITHUB_SHA_to_the_informational_version_suffix(string? githubSha, string? informationalVersion, string expected)
    {
        Assert.Equal(expected, SelfAssessmentRunner.ResolveCommit(githubSha, informationalVersion));
    }
}
