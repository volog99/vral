using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Security.EmergencyStop;

/// <summary>
/// TRAYSTOP2: a real ledger on a slow disk. While <see cref="Armed"/>, the first write of each record the emergency stop produces
/// (policy version, processes killed, mode change) takes <see cref="Delay"/> before it is appended; every other write is normal.
/// The slowness is injected here only, never in production code.
/// </summary>
internal sealed class SlowStopAuditLedger(AssistantDataPaths paths, StoredSecretRedaction? redaction, IAuditAnchorStore? anchors, TimeProvider? time, TimeSpan delay)
    : AuditLedger(paths, redaction, anchors, time)
{
    public static readonly TimeSpan DefaultDelay = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan HoldCap = TimeSpan.FromSeconds(120);
    private static readonly HashSet<string> SlowActions = new(StringComparer.Ordinal) { "policy.version_created", "processes_killed", "autonomy.mode_change" };
    private readonly ConcurrentDictionary<string, byte> _delayed = new(StringComparer.Ordinal);
    private volatile bool _armed;

    public TimeSpan Delay { get; } = delay;

    /// <summary>While set and not signalled, every slow-action write waits for it (a ledger that is stuck, not just slow); capped so a failed test cannot hang the run.</summary>
    public ManualResetEventSlim? Hold { get; set; }

    public bool Armed
    {
        get => _armed;
        set => _armed = value;
    }

    public static SlowStopAuditLedger Create(IServiceProvider sp) => new(
        sp.GetRequiredService<AssistantDataPaths>(),
        sp.GetService<StoredSecretRedaction>(),
        sp.GetService<IAuditAnchorStore>(),
        sp.GetService<TimeProvider>(),
        DefaultDelay);

    public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
    {
        if (_armed && SlowActions.Contains(action) && _delayed.TryAdd(action, 0))
        {
            Thread.Sleep(Delay); // a slow disk, not an ordering mechanism: the assertions poll the ledger
            Hold?.Wait(HoldCap);
        }

        return base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }
}
