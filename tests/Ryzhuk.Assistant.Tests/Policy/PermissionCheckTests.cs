using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Policy;

/// <summary>PERMREAL1B: the site-facing <see cref="IPermissionCheck"/>: fail closed, one audit record per denial, never free caller text in it.</summary>
public sealed class PermissionCheckTests : IDisposable
{
    private static readonly ActionOrigin Self = new() { Type = ActionOriginType.SelfInitiative };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-perm-check-unit-" + Guid.NewGuid().ToString("n"));
    private readonly RecordingLedger _ledger;
    private readonly FakePolicy _policy = new();
    private readonly PermissionCheck _check;

    public PermissionCheckTests()
    {
        Directory.CreateDirectory(_root);
        _ledger = new RecordingLedger(new AssistantDataPaths(_root));
        _check = new PermissionCheck(_policy, _ledger);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private sealed class FakePolicy : IPermissionPolicy
    {
        public int Calls { get; private set; }

        public PolicyDecision Next { get; set; } = PolicyDecision.Allow(ActionOriginType.SelfInitiative, "ok");

        public Exception? Throw { get; set; }

        public PolicyDecision CheckPermission(ActionOrigin origin, string capability, RiskClass riskClass, bool inScope)
        {
            Calls++;
            return Throw is null ? Next with { Capability = capability, RiskClass = riskClass, AutonomyMode = AutonomyMode.Locked } : throw Throw;
        }
    }

    private sealed class RecordingLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public List<(string Actor, string Action, string Outcome, string Reason, string Capability, string RiskClass, string Mode, string Detail)> Writes { get; } = [];

        public bool ThrowOnDenied { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            if (action == "permission.denied")
            {
                Writes.Add((actor, action, outcome, reason, capability, riskClass, autonomyMode, detail));
                if (ThrowOnDenied)
                {
                    throw new IOException("audit disk full");
                }
            }

            return base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
        }
    }

    private static PolicyDecision Deny(string reason) => PolicyDecision.Deny(ActionOriginType.SelfInitiative, reason);

    [Fact]
    public void Allow_passes_through_and_writes_no_audit()
    {
        var verdict = _check.Check(Self, "write_files", RiskClass.G2ReversibleExperiment, "mission.create", "corr-1");

        Assert.True(verdict.Allowed);
        Assert.Equal(1, _policy.Calls);
        Assert.Empty(_ledger.Writes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_or_null_capability_denies_without_calling_the_engine_and_audits(string? capability)
    {
        var verdict = _check.Check(Self, capability, RiskClass.G0Observation, "mission.create", "corr-2");

        Assert.False(verdict.Allowed);
        Assert.Equal(0, _policy.Calls);
        Assert.Single(_ledger.Writes);
    }

    [Fact]
    public void Service_exception_denies_and_audits_once()
    {
        _policy.Throw = new InvalidOperationException("boom with secret-token-123");

        var verdict = _check.Check(Self, "write_files", RiskClass.G0Observation, "mission.create", "corr-3");

        Assert.False(verdict.Allowed);
        var write = Assert.Single(_ledger.Writes);
        Assert.DoesNotContain("secret-token-123", write.Reason + write.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-token-123", verdict.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Engine_deny_writes_exactly_one_audit_with_the_fixed_fields()
    {
        _policy.Next = Deny("permesso disattivato per questa capability");

        var verdict = _check.Check(Self, "write_files", RiskClass.G2ReversibleExperiment, "git_commit.run", "corr-4");

        Assert.False(verdict.Allowed);
        Assert.Equal("permesso disattivato per questa capability", verdict.Reason);
        var write = Assert.Single(_ledger.Writes);
        Assert.Equal("permission.denied", write.Action);
        Assert.Equal("deny", write.Outcome);
        Assert.Equal("write_files", write.Capability);
        Assert.Equal(RiskClass.G2ReversibleExperiment.ToString(), write.RiskClass);
        Assert.Equal(AutonomyMode.Locked.ToString(), write.Mode);
        Assert.Equal("permesso disattivato per questa capability", write.Reason);
        Assert.Equal("action=git_commit.run correlation=corr-4 origin=self_initiative", write.Detail);
    }

    [Fact]
    public void Audit_that_throws_still_denies_and_propagates_nothing()
    {
        _policy.Next = Deny("permesso disattivato per questa capability");
        _ledger.ThrowOnDenied = true;

        var verdict = _check.Check(Self, "write_files", RiskClass.G2ReversibleExperiment, "git_commit.run", "corr-5");

        Assert.False(verdict.Allowed);
        Assert.Single(_ledger.Writes);
    }

    [Theory]
    [InlineData("Bad Action")]
    [InlineData("x\nforged=1")]
    [InlineData("")]
    [InlineData("9starts_with_digit")]
    public void Invalid_action_is_replaced_by_invalid(string action)
    {
        _policy.Next = Deny("x");

        _check.Check(Self, "write_files", RiskClass.G0Observation, action, "corr-6");

        Assert.Equal("action=invalid correlation=corr-6 origin=self_initiative", Assert.Single(_ledger.Writes).Detail);
    }

    [Fact]
    public void Action_of_64_chars_is_kept_and_65_is_invalid()
    {
        _policy.Next = Deny("x");
        var ok = "a" + new string('b', 63);

        _check.Check(Self, "write_files", RiskClass.G0Observation, ok, "c");
        _check.Check(Self, "write_files", RiskClass.G0Observation, ok + "b", "c");

        Assert.Equal($"action={ok} correlation=c origin=self_initiative", _ledger.Writes[0].Detail);
        Assert.StartsWith("action=invalid ", _ledger.Writes[1].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Hostile_correlation_id_and_capability_never_reach_the_audit_as_free_text()
    {
        _policy.Next = Deny("x");

        _check.Check(Self, "C:\\secret\\path\nforged", RiskClass.G0Observation, "mission.create", "corr\r\nforged=1 token=abc");

        var write = Assert.Single(_ledger.Writes);
        Assert.DoesNotContain("secret", write.Capability + write.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', write.Capability + write.Detail);
        Assert.Equal("invalid", write.Capability);
        Assert.Equal("action=mission.create correlation=invalid origin=self_initiative", write.Detail);
    }

    [Fact]
    public void Check_accepts_the_default_in_scope_true_and_forwards_in_scope_false()
    {
        var seen = new List<bool>();
        var check = new PermissionCheck(new ScopeProbe(seen), _ledger);

        check.Check(Self, "write_files", RiskClass.G0Observation, "a", "c");
        check.Check(Self, "write_files", RiskClass.G0Observation, "a", "c", inScope: false);

        Assert.Equal([true, false], seen);
    }

    [Fact]
    public void Trailing_newline_makes_action_and_correlation_invalid()
    {
        _policy.Next = Deny("x");

        _check.Check(Self, "write_files", RiskClass.G0Observation, "mission.create\n", "corr-1\n");

        Assert.Equal("action=invalid correlation=invalid origin=self_initiative", Assert.Single(_ledger.Writes).Detail);
    }

    [Fact]
    public void Trailing_newline_makes_capability_invalid()
    {
        _policy.Next = Deny("x");

        _check.Check(Self, "write_files\n", RiskClass.G0Observation, "mission.create", "corr-1");

        Assert.Equal("invalid", Assert.Single(_ledger.Writes).Capability);
    }

    private sealed class ScopeProbe(List<bool> seen) : IPermissionPolicy
    {
        public PolicyDecision CheckPermission(ActionOrigin origin, string capability, RiskClass riskClass, bool inScope)
        {
            seen.Add(inScope);
            return PolicyDecision.Allow(ActionOriginType.SelfInitiative, "ok");
        }
    }
}
