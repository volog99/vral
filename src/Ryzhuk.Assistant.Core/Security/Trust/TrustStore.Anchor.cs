namespace Ryzhuk.Assistant.Core.Security.Trust;

public sealed partial class TrustStore
{
    /// <summary>
    /// AUDITANCHOR1: stores the audit anchor only when <paramref name="seq"/> is above the stored one, in one <c>BEGIN IMMEDIATE</c>
    /// transaction (the service and the tray can both append). A stored row that does not parse fails the call and is not replaced.
    /// </summary>
    internal void AdvanceAuditAnchor(long seq, string mac)
    {
        TrustAuditAnchorStore.RequireValid(seq, mac);
        Write(c =>
        {
            using var cmd = Command(c, "SELECT value FROM settings WHERE key = $k", ("$k", TrustAuditAnchorStore.SettingKey));
            using var r = cmd.ExecuteReader();
            if (r.Read() && TrustAuditAnchorStore.Parse(r.GetValue(0) as byte[] ?? throw Corrupt()).Seq >= seq)
            {
                return false;
            }

            r.Close();
            Execute(c, "INSERT INTO settings(key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = $v",
                ("$k", TrustAuditAnchorStore.SettingKey), ("$v", TrustAuditAnchorStore.Format(seq, mac)));
            return true;
        });
    }
}
