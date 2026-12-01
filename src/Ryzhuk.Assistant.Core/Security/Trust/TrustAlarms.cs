using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Security.Trust;

public enum RedAlarmReason
{
    DecoyUsed,
    InjectorBypassed,
    RulesSignatureInvalid,
    TooManyFailedProofs,
}

/// <summary>Raises the red alarm for the sub-plans that detect a decoy hit, an injector bypass or a bad rules signature.</summary>
public interface IRedAlarm
{
    void Raise(RedAlarmReason reason, string detailCode);

    LockdownKind Current { get; }
}

public enum DuressSource
{
    Pin,
    Phrase,
}

/// <summary>A duress report from outside the proof path (the duress phrase in a chat message).</summary>
public interface IDuressSignal
{
    void ReportDuress(DuressSource source);
}

public sealed record SilentAlarm(DuressSource Source, DateTimeOffset At);

/// <summary>Sends the silent alarm to the owner's trusted contact (sub-plan 4); nothing visible is ever raised on the machine.</summary>
public interface ISilentAlarmSender
{
    ValueTask SendAsync(SilentAlarm alarm, CancellationToken ct);
}

/// <summary>The default until sub-plan 4 brings the contact: an audit record only.</summary>
public sealed class AuditOnlySilentAlarmSender(AuditLedger audit) : ISilentAlarmSender
{
    public ValueTask SendAsync(SilentAlarm alarm, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(alarm);
        audit.Write("trust", "trust.duress.silent_sent", "ok", detail: $"source={alarm.Source.ToString().ToLowerInvariant()}");
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// The public doors to the red alarm and to a duress report. The state changes themselves live in <see cref="TrustEngine"/>
/// (the engine also raises them on the proof path, so it cannot depend on this class: no DI cycle). Creating it at startup
/// reconciles an alarm row that was deleted from <c>trust.db</c> against the audit log.
/// </summary>
public sealed class TrustAlarms : IRedAlarm, IDuressSignal
{
    private readonly TrustStore _store;
    private readonly TrustEngine _engine;

    public TrustAlarms(TrustStore store, TrustEngine engine)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _engine.ReconcileAlarm();
    }

    public LockdownKind Current => _store.GetAlarm().Kind;

    public void Raise(RedAlarmReason reason, string detailCode) => _engine.RaiseRedAlarm(reason, detailCode);

    public void ReportDuress(DuressSource source) => _engine.EnterDuress(source);
}
