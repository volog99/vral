using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>
/// TASK-044b1: level 4 needs the owner's global mission caps (there is no built-in default). The shared mission test hosts seed
/// these generous caps into their temp data root before they start, so the pre-existing mission suites run unchanged.
/// </summary>
internal static class MissionLimitsTestSupport
{
    /// <summary>Caps far above anything the pre-existing mission tests do (their budgets are single digit EUR).</summary>
    public static readonly GlobalMissionCaps GenerousCaps = new(1000m, 24 * 365, 100_000, 100);

    /// <summary>The values used by the production-default tests (the example of the task contract: 100 EUR / 24 h).</summary>
    public static readonly GlobalMissionCaps ShippedExampleCaps = new(100m, 24, 200, 3);

    public static void SeedGenerousCaps(string dataRoot) => new MissionLimitsStore(new AssistantDataPaths(dataRoot)).Save(GenerousCaps);

    public static MissionRecord NewRecord(string createdAt, string? id = null) => new()
    {
        Id = id ?? "mission-" + Guid.NewGuid().ToString("n")[..12],
        Goal = "goal",
        WorkingFolder = Path.GetTempPath(),
        Branch = "rz/test",
        RepositoryId = "test-repo",
        BranchCreated = true,
        BudgetCapEur = 10m,
        SpentEur = 0m,
        AcceptanceCriteria = [],
        Status = MissionStatus.Running,
        TranscriptJson = "[]",
        CreatedAt = createdAt,
        UpdatedAt = createdAt,
    };

    public static string Iso(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>A deterministic clock: only moves when the test says so.</summary>
    public sealed class MutableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    /// <summary>The real DI container (shipped options) with only the clock replaced; built, NOT started: no listener, no queue worker.</summary>
    public static WebApplication BuildHost(string dataRoot, TimeProvider? clock = null) =>
        AssistantApiHost.Build(
            args: [],
            dataRootOverride: dataRoot,
            portOverride: 0,
            configureServices: clock is null ? null : services => services.Replace(ServiceDescriptor.Singleton(clock)));
}
