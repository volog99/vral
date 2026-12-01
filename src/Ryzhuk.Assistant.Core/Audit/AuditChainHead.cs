using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Ryzhuk.Assistant.Core.Audit;

/// <summary>
/// Running SHA-256 head over the audit ledger records (AUDITANCHOR2A):
/// <c>head_0 = SHA-256(label)</c>, <c>head_n = SHA-256(label || head_{n-1} || u64be seq_n || mac_n)</c> with the mac as its 32 raw bytes.
/// A pure value computation: it neither reads nor writes the ledger.
/// </summary>
public static class AuditChainHead
{
    private const int HashLength = 32;
    private const int MacHexLength = HashLength * 2;
    private static readonly byte[] Label = Encoding.ASCII.GetBytes("rz-audit-head-v1");
    private static readonly byte[] InitialHead = SHA256.HashData(Label);

    /// <summary>The head of an empty ledger (a fresh copy on every call, so a caller cannot alter the constant).</summary>
    public static byte[] Initial => (byte[])InitialHead.Clone();

    /// <summary>The head after appending the record (<paramref name="seq"/>, <paramref name="macHex"/>) to <paramref name="head"/>.</summary>
    /// <exception cref="ArgumentException">The head is not 32 bytes, or the mac is not exactly 64 lowercase hex characters.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The seq is below 1.</exception>
    public static byte[] Next(ReadOnlySpan<byte> head, long seq, string macHex)
    {
        if (head.Length != HashLength)
        {
            throw new ArgumentException($"head must be {HashLength} bytes", nameof(head));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(seq, 1L);
        var mac = DecodeMac(macHex);

        var buffer = new byte[Label.Length + HashLength + sizeof(ulong) + HashLength];
        Label.CopyTo(buffer, 0);
        head.CopyTo(buffer.AsSpan(Label.Length));
        BinaryPrimitives.WriteUInt64BigEndian(buffer.AsSpan(Label.Length + HashLength), (ulong)seq);
        mac.CopyTo(buffer, Label.Length + HashLength + sizeof(ulong));
        return SHA256.HashData(buffer);
    }

    /// <summary>
    /// The head over a run of records (the seq of the last one, or 0 for none, and the head). The seqs must start at 1 (head_n is defined
    /// from seq 1) and rise by exactly 1; a gap, a repeat, a decrease or another first seq is refused.
    /// </summary>
    public static (long Seq, byte[] Head) Compute(IEnumerable<AuditRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        var head = Initial;
        long last = 0;
        foreach (var record in records)
        {
            if (record.Seq != last + 1)
            {
                throw new ArgumentException($"audit seq {record.Seq} does not follow {last}", nameof(records));
            }

            head = Next(head, record.Seq, record.Mac);
            last = record.Seq;
        }

        return (last, head);
    }

    private static byte[] DecodeMac(string macHex)
    {
        ArgumentNullException.ThrowIfNull(macHex);
        if (macHex.Length != MacHexLength)
        {
            throw new ArgumentException($"mac must be {MacHexLength} hex characters", nameof(macHex));
        }

        foreach (var c in macHex)
        {
            if (!char.IsAsciiHexDigitLower(c))
            {
                throw new ArgumentException("mac must be lowercase hexadecimal", nameof(macHex));
            }
        }

        return Convert.FromHexString(macHex);
    }
}
