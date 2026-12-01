namespace Ryzhuk.Assistant.Core.Audit;

/// <summary>
/// AUDITANCHOR1: the highest audit record the ledger has ever checkpointed (seq and mac), kept OUTSIDE the audit folder so that deleting
/// the log and its tail checkpoint together is still seen. Moves only forward. <see cref="Read"/> returns null only when nothing was ever
/// recorded; an unreadable or malformed store throws, and the ledger then treats the log as unverifiable, never as ok.
/// <para>
/// LIMIT (stated plainly): the production anchor lives in trust.db under the same data root and the same user as the audit log. It detects a
/// wipe or cut confined to the audit folder, but NOT an attacker with same-user write access who also deletes or lowers the trust.db row or
/// replays an older checkpoint. A stronger anchor (a privileged broker or a remote replica as witness) is follow-up AUDITANCHOR2.
/// </para>
/// </summary>
public interface IAuditAnchorStore
{
    (long Seq, string Mac)? Read();

    /// <summary>Records the anchor if <paramref name="seq"/> is above the stored one; a lower or equal seq is ignored, never an overwrite.</summary>
    void Advance(long seq, string mac);
}
