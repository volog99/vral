using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD2: structural validation of a proposed plan, in the contract order of the checks.</summary>
public sealed class PlanValidatorTests
{
    private static CoordinatorNodeInput N(string id, params string[] dependsOn) => new(id, NodeKinds.Code, dependsOn, "area", NodeRisks.Low);

    [Fact]
    public void A_two_node_cycle_is_rejected_with_code_cycle()
    {
        Assert.Equal(new PlanCheck(false, "cycle"), PlanValidator.Validate([N("a1", "a2"), N("a2", "a1")]));
    }

    [Fact]
    public void A_cycle_behind_a_valid_root_and_a_self_dependency_are_cycles()
    {
        Assert.Equal(new PlanCheck(false, "cycle"), PlanValidator.Validate([N("a0"), N("a1", "a0", "a3"), N("a2", "a1"), N("a3", "a2")]));
        Assert.Equal(new PlanCheck(false, "cycle"), PlanValidator.Validate([N("a1", "a1")]));
    }

    [Fact]
    public void A_dependency_on_an_activity_outside_the_plan_is_orphan_dependency()
    {
        Assert.Equal(new PlanCheck(false, "orphan_dependency"), PlanValidator.Validate([N("a1"), N("a2", "ghost")]));
    }

    [Fact]
    public void Empty_duplicate_bad_kind_bad_risk_have_their_codes()
    {
        Assert.Equal(new PlanCheck(false, "empty"), PlanValidator.Validate([]));
        Assert.Equal(new PlanCheck(false, "empty"), PlanValidator.Validate(null!));
        Assert.Equal(new PlanCheck(false, "duplicate"), PlanValidator.Validate([N("a1"), N("a1")]));
        Assert.Equal(new PlanCheck(false, "duplicate"), PlanValidator.Validate([N("")]));
        Assert.Equal(new PlanCheck(false, "invalid_kind"), PlanValidator.Validate([new("a1", "wizardry", [], "area", NodeRisks.Low)]));
        Assert.Equal(new PlanCheck(false, "invalid_risk"), PlanValidator.Validate([new("a1", NodeKinds.Code, [], "area", "extreme")]));
    }

    [Fact]
    public void The_checks_run_in_the_documented_order()
    {
        // duplicate beats kind, kind beats risk, risk beats orphan, orphan beats cycle.
        Assert.Equal("duplicate", PlanValidator.Validate([new("a1", "x", [], "a", "y"), new("a1", "x", [], "a", "y")]).Code);
        Assert.Equal("invalid_kind", PlanValidator.Validate([new("a1", "x", ["ghost"], "a", "y")]).Code);
        Assert.Equal("invalid_risk", PlanValidator.Validate([new("a1", NodeKinds.Code, ["ghost"], "a", "y")]).Code);
        Assert.Equal("orphan_dependency", PlanValidator.Validate([N("a1", "a2"), N("a2", "a1", "ghost")]).Code);
    }

    [Fact]
    public void Case_differences_are_different_ids_and_kinds_are_exact()
    {
        Assert.Equal(new PlanCheck(true, null), PlanValidator.Validate([N("A1"), N("a1", "A1")]));
        Assert.Equal("invalid_kind", PlanValidator.Validate([new("a1", "Code", [], "a", NodeRisks.Low)]).Code);
    }

    [Fact]
    public void A_valid_diamond_passes()
    {
        Assert.Equal(new PlanCheck(true, null), PlanValidator.Validate([N("a1"), N("a2", "a1"), N("a3", "a1"), N("a4", "a2", "a3")]));
    }

    [Fact]
    public void A_repeated_dependency_entry_and_a_null_dependency_list_are_tolerated_as_specified()
    {
        Assert.Equal(new PlanCheck(true, null), PlanValidator.Validate([N("a1"), N("a2", "a1", "a1")]));
        Assert.Equal(new PlanCheck(true, null), PlanValidator.Validate([new("a1", NodeKinds.Code, null!, "area", NodeRisks.Low)]));
    }
}
