using System.Globalization;
using System.Text;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>
/// AUDITANCHOR1: <see cref="IAuditAnchorStore"/> over the trust store (<c>trust/trust.db</c>, a different folder from the audit log),
/// one <c>settings</c> row <c>audit_anchor</c> = "seq mac". The forward-only move is one transaction in <see cref="TrustStore"/>.
/// A row that does not parse is a fault (<see cref="TrustStoreUnavailableException"/>), never an absent anchor.
/// </summary>
public sealed class TrustAuditAnchorStore(TrustStore store) : IAuditAnchorStore
{
    internal const string SettingKey = "audit_anchor";
    private const int MacLength = 64;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public (long Seq, string Mac)? Read() => store.GetSetting(SettingKey) is { } row ? Parse(row) : null;

    public void Advance(long seq, string mac)
    {
        RequireValid(seq, mac);
        store.AdvanceAuditAnchor(seq, mac);
    }

    internal static byte[] Format(long seq, string mac) => Encoding.ASCII.GetBytes(seq.ToString(CultureInfo.InvariantCulture) + " " + mac);

    internal static void RequireValid(long seq, string mac)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(seq, 1);
        ArgumentNullException.ThrowIfNull(mac);
        if (mac.Length != MacLength || !mac.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')))
        {
            throw new ArgumentException("invalid mac", nameof(mac));
        }
    }

    internal static (long Seq, string Mac) Parse(byte[] row)
    {
        try
        {
            var parts = StrictUtf8.GetString(row).Split(' ');
            if (parts.Length == 2 && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var seq))
            {
                RequireValid(seq, parts[1]);
                return (seq, parts[1]);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or DecoderFallbackException)
        {
            // Falls through to the single fault below.
        }

        throw new TrustStoreUnavailableException(TrustStore.UnavailableCode);
    }
}
