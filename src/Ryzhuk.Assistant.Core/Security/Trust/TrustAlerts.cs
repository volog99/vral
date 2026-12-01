using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>Writes a trust alert to the audit ledger and publishes it as <c>rz.assistant.trust.alert</c> (high risk) for the PC and Telegram.</summary>
public sealed class EventBusTrustAlertSink(AuditLedger audit, AssistantEventBus events, TimeProvider time) : ITrustAlertSink
{
    public const string EventType = "rz.assistant.trust.alert";

    public void Raise(TrustAlert alert)
    {
        ArgumentNullException.ThrowIfNull(alert);
        // The record first: a notice nobody can audit is not raised.
        audit.Write("trust", "trust.alert", "alert", alert.Code, detail: $"kind={alert.Kind}");
        var data = new { kind = alert.Kind.ToString(), code = alert.Code, text = alert.Text, at = alert.At, raisedAt = time.GetUtcNow() };
        events.Publish(events.BuildEnvelope(EventType, alert.Code, data, ActorType.System, "assistant:trust", EventVisibility.Owner, EventRisk.High, alert.Code));
    }
}
