using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Policy;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>TASK-044a: the autonomy levels are a read-only view over <see cref="AutonomyMode"/>; they never widen the capability policy.</summary>
public sealed class AutonomyLevelsTests
{
    [Fact]
    public void EveryModeMapsToExactlyOneLevel()
    {
        foreach (var mode in Enum.GetValues<AutonomyMode>())
        {
            var owners = AutonomyLevels.All.Where(l => l.Modes.Contains(mode)).ToList();
            Assert.True(owners.Count == 1, $"{mode} is listed by {owners.Count} levels");
            Assert.Same(owners[0], AutonomyLevels.ForMode(mode));
        }

        // The table lists nothing that is not a defined mode.
        Assert.All(AutonomyLevels.All.SelectMany(l => l.Modes), mode => Assert.True(Enum.IsDefined(mode)));
    }

    [Theory]
    [InlineData(AutonomyMode.Locked, 1, "observe")]
    [InlineData(AutonomyMode.SafeMode, 1, "observe")]
    [InlineData(AutonomyMode.EmergencyStop, 1, "observe")]
    [InlineData(AutonomyMode.Sandbox, 2, "controlled")]
    [InlineData(AutonomyMode.Manual, 3, "approved")]
    [InlineData(AutonomyMode.Supervised, 3, "approved")]
    [InlineData(AutonomyMode.Mission, 4, "recurring")]
    public void MappingValues(AutonomyMode mode, int number, string id)
    {
        var level = AutonomyLevels.ForMode(mode);

        Assert.Equal(number, level.Number);
        Assert.Equal(id, level.Id);
    }

    [Fact]
    public void LevelTableIsOrderedAndDescribedInItalian()
    {
        Assert.Equal([1, 2, 3, 4], AutonomyLevels.All.Select(l => l.Number));
        Assert.Equal(["Osserva", "Ambiente controllato", "Azioni approvate", "Ricorrente con limiti"], AutonomyLevels.All.Select(l => l.Label));
        Assert.All(AutonomyLevels.All, l => Assert.False(string.IsNullOrWhiteSpace(l.Description)));
    }

    [Theory]
    [InlineData(999)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void UnknownModeFailsClosedToLevel1(int raw)
    {
        var level = AutonomyLevels.ForMode((AutonomyMode)raw);

        Assert.Equal(1, level.Number);
        Assert.Equal("observe", level.Id);
    }

    [Fact]
    public void OnlyEmergencyStopIsFlaggedStopped()
    {
        foreach (var mode in Enum.GetValues<AutonomyMode>())
        {
            Assert.Equal(mode == AutonomyMode.EmergencyStop, AutonomyLevels.IsStopped(mode));
        }

        Assert.False(AutonomyLevels.IsStopped((AutonomyMode)999));
        Assert.Equal(1, AutonomyLevels.ForMode(AutonomyMode.EmergencyStop).Number);
    }

    [Fact]
    public void MissionLevel4_StillRequiresApprovalForG4()
    {
        // Level 4 does not widen the capability policy: the engine is untouched and a G4 action stays gated, even for the owner.
        var request = new PolicyEvaluationRequest
        {
            Origin = new ActionOrigin { Type = ActionOriginType.OwnerCommand, Channel = OriginChannel.LocalCli },
            Mode = AutonomyMode.Mission,
            RiskClass = RiskClass.G4CriticalAction,
            Permission = PermissionState.On(inScope: true),
            Capability = "write_files",
        };

        Assert.Equal(4, AutonomyLevels.ForMode(request.Mode).Number);
        Assert.Equal(PolicyOutcome.RequireApproval, PolicyEngine.Decide(request).Decision);
    }
}
