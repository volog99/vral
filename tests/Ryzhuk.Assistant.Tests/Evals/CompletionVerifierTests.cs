using Ryzhuk.Assistant.Core.Evals;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>QA1c (IMPROVEMENTS A6): the shared completion check. Fails closed on every odd shape and never echoes a Ref.</summary>
public sealed class CompletionVerifierTests
{
    private const string PlantedSecret = "sk-ant-api03-SECRETSECRETSECRETSECRET";

    private static readonly IReadOnlySet<string> Kinds = CompletionVerifier.ProductionKinds;

    private static CompletionEvidence Good(string kind = "execution_completed", string reference = "run-0123456789ab") => new(kind, true, reference);

    public static TheoryData<string, CompletionEvidence[]?, string> BadShapes() => new()
    {
        { "null", null, "no_evidence" },
        { "empty", Array.Empty<CompletionEvidence>(), "no_evidence" },
        { "unknown_kind", [new CompletionEvidence("totally_made_up", true, "ref-1")], "unknown_kind" },
        { "kind_case_differs", [new CompletionEvidence("Execution_Completed", true, "ref-1")], "unknown_kind" },
        { "empty_kind", [new CompletionEvidence("", true, "ref-1")], "unknown_kind" },
        { "null_kind", [new CompletionEvidence(null!, true, "ref-1")], "unknown_kind" },
        { "null_item", [Good(), null!], "unknown_kind" },
        { "one_failed_among_passed", [Good(), new CompletionEvidence("tests_passed", false, "ref-2"), Good("owner_confirmed", "ref-3")], "check_failed" },
        { "all_refs_empty", [new CompletionEvidence("execution_completed", true, ""), new CompletionEvidence("tests_passed", true, "")], "no_ref" },
        { "null_ref", [new CompletionEvidence("execution_completed", true, null!)], "no_ref" },
        { "ref_over_200", [new CompletionEvidence("execution_completed", true, new string('r', 201))], "no_ref" },
        { "ref_with_nul", [new CompletionEvidence("execution_completed", true, "run-1\0x")], "no_ref" },
        { "ref_with_crlf", [new CompletionEvidence("execution_completed", true, "run-1\r\nInjected: header")], "no_ref" },
    };

    [Fact]
    public void Verify_allows_passing_evidence()
    {
        var decision = CompletionVerifier.Verify([Good()], Kinds);

        Assert.True(decision.Allowed);
        Assert.Equal("ok", decision.Reason);
    }

    [Fact]
    public void Verify_allows_when_one_item_has_a_ref_and_another_has_none()
    {
        Assert.True(CompletionVerifier.Verify([Good("tests_passed", ""), Good()], Kinds).Allowed);
    }

    [Theory]
    [MemberData(nameof(BadShapes))]
    public void Verify_denies_each_bad_shape(string name, CompletionEvidence[]? evidence, string reason)
    {
        var decision = CompletionVerifier.Verify(evidence, Kinds);

        Assert.False(decision.Allowed);
        Assert.Equal(reason, decision.Reason);
        Assert.NotEmpty(name);
    }

    [Fact]
    public void Verify_denies_when_the_accepted_kinds_are_missing_or_empty()
    {
        Assert.False(CompletionVerifier.Verify([Good()], null!).Allowed);
        Assert.False(CompletionVerifier.Verify([Good()], new HashSet<string>()).Allowed);
        Assert.False(CompletionVerifier.Verify([Good("tests_passed")], new HashSet<string> { "execution_completed" }).Allowed);
    }

    [Fact]
    public void Verify_bounds_a_huge_list_and_denies()
    {
        var huge = Enumerable.Repeat(Good(), 10_000).ToArray();

        var decision = CompletionVerifier.Verify(huge, Kinds);

        Assert.False(decision.Allowed);
        Assert.Equal("too_many", decision.Reason);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("failed")]
    [InlineData("noref")]
    public void Verify_reason_never_echoes_ref(string shape)
    {
        CompletionEvidence[] evidence = shape switch
        {
            "unknown" => [new CompletionEvidence("kind-" + PlantedSecret, true, PlantedSecret)],
            "failed" => [new CompletionEvidence("tests_passed", false, PlantedSecret)],
            _ => [new CompletionEvidence("tests_passed", true, PlantedSecret + new string('x', 300))],
        };

        var decision = CompletionVerifier.Verify(evidence, Kinds);

        Assert.False(decision.Allowed);
        Assert.DoesNotContain("SECRET", decision.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-ant", decision.Reason, StringComparison.Ordinal);
        // The allowed path does not echo it either.
        Assert.DoesNotContain("SECRET", CompletionVerifier.Verify([Good(reference: PlantedSecret)], Kinds).Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Defaults_use_production_kind_set()
    {
        Assert.Equal(
            new[] { "execution_completed", "mission_completed", "owner_confirmed", "tests_passed" },
            CompletionVerifier.ProductionKinds.Order(StringComparer.Ordinal).ToArray());
        Assert.False(CompletionVerifier.ProductionKinds.Contains("EXECUTION_COMPLETED"));
    }
}
