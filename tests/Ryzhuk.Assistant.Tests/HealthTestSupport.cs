using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.Health;

namespace Ryzhuk.Assistant.Tests;

/// <summary>Shared fakes for the health-doctor tests: every probe is replaceable, nothing touches Docker, the network or the real data directory.</summary>
internal static class HealthTestSupport
{
    public static readonly DateTimeOffset Now = new(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);

    public static HealthDoctorOptions Options(
        string root,
        IEnvironmentInventorySource? inventory = null,
        Func<bool>? docker = null,
        Func<int, CancellationToken, Task<PortState>>? port = null,
        Func<bool?>? emergencyStop = null,
        Func<DateTimeOffset?>? lastBackup = null,
        string? rawPortSetting = null,
        HealthRunMode mode = HealthRunMode.Cli,
        TimeSpan? checkTimeout = null,
        TimeSpan? totalTimeout = null,
        TimeProvider? clock = null,
        TimeProvider? budgetTimers = null,
        Func<IReadOnlyList<string>>? recovery = null,
        bool recoveryKnown = true,
        Func<bool>? recoveryCopyFailed = null,
        Func<Ryzhuk.Assistant.Core.Audit.AuditVerifyResult>? auditVerify = null,
        IReadOnlyList<string>? sqliteDatabases = null,
        Func<IReadOnlyList<WaitingItem>>? waitingApprovals = null,
        Func<bool>? auditAnchorLagging = null) => new()
    {
        DataRoot = root,
        OwnerTokenPath = Path.Combine(root, "owner.token"),
        EventsDirectory = Path.Combine(root, "events"),
        DatabasePath = Path.Combine(root, "assistant.db"),
        Port = 5599,
        RawPortSetting = rawPortSetting,
        Mode = mode,
        CheckTimeout = checkTimeout ?? TimeSpan.FromSeconds(5),
        TotalTimeout = totalTimeout ?? TimeSpan.FromSeconds(15),
        Clock = clock ?? new MutableClock(Now),
        BudgetTimers = budgetTimers ?? TimeProvider.System,
        Inventory = inventory ?? new FakeInventory(),
        DockerProbe = docker ?? (static () => true),
        PortProbe = port ?? (static (_, _) => Task.FromResult(PortState.Free)),
        EmergencyStopProbe = emergencyStop ?? (static () => false),
        LastBackupProbe = lastBackup ?? (static () => null),
        RecoveryProbe = recoveryKnown ? recovery ?? (static () => []) : null,
        RecoveryCopyFailedProbe = recoveryCopyFailed,
        AuditVerifyProbe = auditVerify,
        AuditAnchorLaggingProbe = auditAnchorLagging,
        SqliteDatabasePaths = sqliteDatabases,
        WaitingApprovalsProbe = waitingApprovals,
    };

    public static EnvironmentInventoryValue Tool(string name, bool available) =>
        new($"tool.{name}.available", available ? "true" : "false", InventoryValueState.Observed, "test");

    /// <summary>Inventory with git, claude, ollama and dotnet present unless overridden.</summary>
    public sealed class FakeInventory : IEnvironmentInventorySource
    {
        private readonly Func<CancellationToken, Task<IReadOnlyList<EnvironmentInventoryValue>>> _collect;

        public FakeInventory(params EnvironmentInventoryValue[] values)
        {
            IReadOnlyList<EnvironmentInventoryValue> result = values.Length > 0
                ? values
                : [Tool("git", true), Tool("claude", true), Tool("ollama", true), Tool("dotnet", true), new("runtime.framework", ".NET 10.0.0", InventoryValueState.Observed, "test")];
            _collect = _ => Task.FromResult(result);
        }

        public FakeInventory(Func<CancellationToken, Task<IReadOnlyList<EnvironmentInventoryValue>>> collect)
        {
            _collect = collect;
        }

        public Task<IReadOnlyList<EnvironmentInventoryValue>> CollectAsync(CancellationToken cancellationToken) => _collect(cancellationToken);
    }

    public sealed class MutableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
