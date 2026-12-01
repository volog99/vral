using System.Runtime.ExceptionServices;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>
/// The red alarm and duress (VO-21, VO-24). They live in the engine because the proof path raises them (tenth failure, a duress proof)
/// and the engine must not depend on a class that depends on it; <see cref="TrustAlarms"/> is the public door. Lowering always comes
/// first, then every remaining step is tried and the first failure is reported afterwards, so a failed write never leaves a level up.
/// </summary>
public sealed partial class TrustEngine
{
    private readonly ISilentAlarmSender _silent = silent ?? new AuditOnlySilentAlarmSender(audit);

    private static string ReasonCode(RedAlarmReason reason) => reason switch
    {
        RedAlarmReason.DecoyUsed => "decoy_used",
        RedAlarmReason.InjectorBypassed => "injector_bypassed",
        RedAlarmReason.RulesSignatureInvalid => "rules_signature_invalid",
        RedAlarmReason.TooManyFailedProofs => "too_many_failed_proofs",
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };

    private static void Attempt(ref Exception? failure, Action step)
    {
        try
        {
            step();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failure ??= ex;
        }
    }

    /// <summary>Every session (real and shown) to L0, the alarm persisted, an audit record and a visible alert; the epoch moves once per alarm.</summary>
    internal void RaiseRedAlarm(RedAlarmReason reason, string detailCode)
    {
        var code = ReasonCode(reason);
        var detail = Code(detailCode);
        var now = _time.GetUtcNow();
        var first = false;
        Exception? failure = null;
        lock (_table.Gate)
        {
            _table.ClearSessions();
            Attempt(ref failure, () =>
            {
                var existing = _store.GetAlarm();
                first = existing.Kind != LockdownKind.RedAlarm;
                _store.SetAlarm(new AlarmState(LockdownKind.RedAlarm, code, first ? now : existing.Since));
            });
            if (first && failure is null)
            {
                Attempt(ref failure, () => ((ITrustEpoch)this).Bump("red_alarm"));
            }
        }

        Attempt(ref failure, () => Audit("trust.alarm.red", "deny", $"reason={code};code={detail}"));
        if (first)
        {
            Attempt(ref failure, () => _alerts.Raise(new TrustAlert(TrustAlertKind.RedAlarm, "trust.red_alarm", $"Red alarm: {code}", now)));
        }

        Rethrow(failure);
    }

    /// <summary>Real levels to L0, the duress alarm persisted (renewed), the duress epoch and the silent alarm. No alert, no event; the shown view is left as it is.</summary>
    internal void EnterDuress(DuressSource source)
    {
        if (!Enum.IsDefined(source))
        {
            throw new ArgumentOutOfRangeException(nameof(source));
        }

        var code = source.ToString().ToLowerInvariant();
        var now = _time.GetUtcNow();
        Exception? failure = null;
        lock (_table.Gate)
        {
            foreach (var session in _table.Sessions)
            {
                session.Real = LevelState.None;
            }

            // The client cannot see a duress, so a challenge it holds open must not let a factor given before the duress count toward closing it.
            _table.MarkDuressOnChallenges();

            // A red alarm is stronger and visible: it is never replaced by the silent one.
            Attempt(ref failure, () =>
            {
                if (_store.GetAlarm().Kind != LockdownKind.RedAlarm)
                {
                    _store.SetAlarm(new AlarmState(LockdownKind.Duress, code, now));
                }
            });
            Attempt(ref failure, ((ITrustEpoch)this).BumpDuress);
        }

        Attempt(ref failure, () => Audit("trust.duress", "deny", $"source={code}"));
        SendSilent(new SilentAlarm(source, now));
        Rethrow(failure);
    }

    private void SendSilent(SilentAlarm alarm)
    {
        try
        {
            var pending = _silent.SendAsync(alarm, CancellationToken.None);
            if (!pending.IsCompletedSuccessfully)
            {
                _ = ObserveAsync(pending);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            TryAuditSendFailure();
        }
    }

    private async Task ObserveAsync(ValueTask pending)
    {
        try
        {
            await pending.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            TryAuditSendFailure();
        }
    }

    private void TryAuditSendFailure()
    {
        try
        {
            Audit("trust.duress.send_failed", "deny", "code=silent_alarm_not_sent");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The duress itself is complete; the failed notice is all that is lost.
        }
    }

    private static bool ClosesAlarm(FactorSet verified, Place place) =>
        (place == Place.Casa && verified.Contains(FactorSet.Of(FactorId.A, FactorId.B))) || (place == Place.Fuori && verified.Contains(FactorSet.Of(FactorId.A, FactorId.C)));

    /// <summary>The audit record first, then the alarm row; the visible notice only for the red alarm.</summary>
    private void CloseAlarm(LockdownKind kind, DateTimeOffset now, string challengeId)
    {
        Audit("trust.alarm.closed", "ok", $"kind={kind};challenge={challengeId}");
        if (kind == LockdownKind.RedAlarm)
        {
            // The failures that raised it are spent: one wrong proof right after closing must not raise it again.
            _store.ClearProofFailures();
        }

        _store.SetAlarm(new AlarmState(LockdownKind.None, null, null));
        if (kind == LockdownKind.RedAlarm)
        {
            _alerts.Raise(new TrustAlert(TrustAlertKind.RedAlarmClosed, "trust.red_alarm_closed", "The red alarm was closed", now));
        }
    }

    /// <summary>
    /// At startup: an alarm row that is gone (deleted from <c>trust.db</c>) is put back from the audit log, so deleting the row never ends a
    /// lockdown. Only a log whose whole chain, receipts and tail checkpoint verify is believed, and only the records that one verifying read
    /// returned are used (the ledger's documented limit: an attacker who can rewrite the whole log and its keys is out of scope, and a line
    /// appended after the read is picked up at the next start): an unverifiable log restores the red alarm
    /// (fail closed), a raise after the last <c>trust.alarm.closed</c> is found wherever it sits in the log, and a red raise wins over a
    /// duress report that came after it.
    /// </summary>
    internal void ReconcileAlarm()
    {
        try
        {
            if (_store.GetAlarm().Kind != LockdownKind.None)
            {
                return;
            }

            var (kind, reason, at, basis) = RestoreFromAudit();
            if (kind == LockdownKind.None)
            {
                return;
            }

            var since = at ?? _time.GetUtcNow();
            _store.SetAlarm(new AlarmState(kind, reason, since));
            Audit("trust.alarm.reconciled", "deny", $"kind={kind};basis={basis}");
            if (kind == LockdownKind.RedAlarm)
            {
                RaiseRestoredAlert(reason, since);
            }
        }
        catch (TrustStoreUnavailableException)
        {
            // The store itself reports the fault on every use; nothing to reconcile against.
        }
    }

    /// <summary>A restored red alarm is as visible as a fresh one (a duress stays silent). The alarm row and its audit record are already written, so a failing sink cannot undo the lockdown.</summary>
    private void RaiseRestoredAlert(string reason, DateTimeOffset since)
    {
        try
        {
            _alerts.Raise(new TrustAlert(TrustAlertKind.RedAlarm, "trust.red_alarm", $"Red alarm: {reason}", since));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The sink writes its own audit record first; the lockdown stays in force whatever it does.
        }
    }

    private (LockdownKind Kind, string Reason, DateTimeOffset? At, string Basis) RestoreFromAudit()
    {
        IReadOnlyList<AuditRecord> records;
        try
        {
            // One read: the records used below are the ones the verification checked, never a second read of a file that may have changed.
            var (result, verified) = _audit.ReadVerified();
            if (!result.Ok)
            {
                return (LockdownKind.RedAlarm, "audit_unverified", null, "audit_unverified");
            }

            records = verified;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return (LockdownKind.RedAlarm, "audit_unverified", null, "audit_unverified");
        }

        AuditRecord? red = null;
        AuditRecord? duress = null;
        foreach (var record in records)
        {
            if (record.Actor != "trust")
            {
                continue;
            }

            switch (record.Action)
            {
                case "trust.alarm.closed":
                    red = null;
                    duress = null;
                    break;
                case "trust.alarm.red":
                    red = record;
                    break;
                case "trust.duress":
                    duress = record;
                    break;
            }
        }

        if (red is not null)
        {
            return (LockdownKind.RedAlarm, ReasonFrom(red.Detail), AtOf(red), "audit");
        }

        return duress is null
            ? (LockdownKind.None, string.Empty, null, "audit")
            : (LockdownKind.Duress, duress.Detail.StartsWith("source=phrase", StringComparison.Ordinal) ? "phrase" : "pin", AtOf(duress), "audit");
    }

    private static DateTimeOffset? AtOf(AuditRecord record) => DateTimeOffset.TryParse(record.At, out var at) ? at : null;

    private static string ReasonFrom(string detail)
    {
        const string prefix = "reason=";
        var start = detail.IndexOf(prefix, StringComparison.Ordinal);
        if (start < 0)
        {
            return "unknown";
        }

        var end = detail.IndexOf(';', start);
        return Code(detail[(start + prefix.Length)..(end < 0 ? detail.Length : end)]);
    }

    private static void Rethrow(Exception? failure)
    {
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
