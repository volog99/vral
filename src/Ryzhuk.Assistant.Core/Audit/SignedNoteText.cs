namespace Ryzhuk.Assistant.Core.Audit;

/// <summary>The text rules shared by the C2SP signed-note checkpoint and the witness cosignature (one copy, no behaviour of its own).</summary>
internal static class SignedNoteText
{
    private const int MaxNameLength = 200;

    /// <summary>Printable ASCII only (no space, no '+'): a lone UTF-16 surrogate or a look-alike letter must not survive the UTF-8 round trip.</summary>
    internal static bool ValidName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
        {
            return false;
        }

        foreach (var c in name)
        {
            if (c is < '!' or > '~' or '+')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Standard base64 that re-encodes to the same text (no stray padding bits, whitespace or alternate forms).</summary>
    internal static bool CanonicalBase64(string text, out byte[] bytes)
    {
        bytes = [];
        if (text.Length == 0 || text.Length % 4 != 0)
        {
            return false;
        }

        var buffer = new byte[text.Length / 4 * 3];
        if (!Convert.TryFromBase64String(text, buffer, out var written))
        {
            return false;
        }

        bytes = buffer[..written];
        return string.Equals(Convert.ToBase64String(bytes), text, StringComparison.Ordinal);
    }
}
