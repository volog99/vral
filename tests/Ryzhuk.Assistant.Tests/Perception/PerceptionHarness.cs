using System.Text.Json;
using System.Threading.Channels;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Perception;
using Ryzhuk.Assistant.Core.Perception.Fakes;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Perception;

/// <summary>An audit ledger that can be told to fail, to prove the perception service fails closed.</summary>
internal sealed class FlakyAuditLedger(AssistantDataPaths paths) : AuditLedger(paths)
{
    public bool FailWrites { get; set; }

    public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
        FailWrites ? throw new IOException("audit unavailable") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
}

/// <summary>A perception service over the real switch, ledger and bus with fake providers.</summary>
internal sealed class PerceptionHarness : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-perception-" + Guid.NewGuid().ToString("N"));
    private readonly IDisposable _subscription;
    private readonly ChannelReader<EventEnvelope> _reader;
    private readonly List<EventEnvelope> _events = [];

    public PerceptionHarness(PerceptionOptions? options = null)
    {
        Directory.CreateDirectory(_root);
        var paths = new AssistantDataPaths(_root);
        Approvals = new FileCapabilityApprovalStore(paths);
        Audit = new FlakyAuditLedger(paths);
        Switch = new PerceptionSwitch(Approvals, EmergencyStop, Audit);
        Bus = new AssistantEventBus();
        _subscription = Bus.Subscribe(out _reader);
        var redactor = SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));
        Service = new PerceptionService(Processes, Windows, Switch, EmergencyStop, Bus, Audit, redactor.RedactChunked, options ?? new PerceptionOptions());
    }

    public FileCapabilityApprovalStore Approvals { get; }

    public CapabilityEmergencyStop EmergencyStop { get; } = new();

    public FlakyAuditLedger Audit { get; }

    public AssistantEventBus Bus { get; }

    public PerceptionSwitch Switch { get; }

    public FakeProcessProvider Processes { get; } = new();

    public FakeWindowProvider Windows { get; } = new();

    public PerceptionService Service { get; }

    public void Dispose()
    {
        _subscription.Dispose();
        TestDirectories.DeleteRecursive(_root);
    }

    public IReadOnlyList<EventEnvelope> Events()
    {
        while (_reader.TryRead(out var envelope))
            _events.Add(envelope);
        return _events.Where(e => e.Type.StartsWith("perception.", StringComparison.Ordinal)).ToArray();
    }

    public AuditRecord[] PerceptionAudit() => Audit.ReadAll()
        .Where(r => r.Action.StartsWith("perception.", StringComparison.Ordinal) || r.Action.StartsWith("capability.perception_", StringComparison.Ordinal))
        .ToArray();

    /// <summary>Every perception event and audit row as one string, to prove what never appears in it.</summary>
    public string Everything() => JsonSerializer.Serialize(Events()) + JsonSerializer.Serialize(PerceptionAudit());

    public void Enable(PerceptionKind kind) => Assert.Equal(PerceptionSwitchOutcome.Enabled, Switch.Set(kind, enabled: true).Outcome);
}
