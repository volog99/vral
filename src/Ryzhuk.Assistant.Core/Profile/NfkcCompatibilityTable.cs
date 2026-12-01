namespace Ryzhuk.Assistant.Core.Profile;

/// <summary>
/// Lookup over the generated range table (<c>NfkcCompatibilityTable.g.cs</c>, from <c>scripts/gen-nfkc-table.py</c>) of every code point whose NFKC form
/// differs from itself. The host runs with invariant globalization where <c>Normalize</c> is a no-op, so the safety gate cannot ask the runtime.
/// </summary>
internal static partial class NfkcCompatibilityTable
{
    internal static bool Contains(int codePoint) => InRanges(Ranges, codePoint);

    /// <summary>True when the code point is unassigned in the generator's Unicode version (the runtime may know it: refused anyway).</summary>
    internal static bool IsUnassigned(int codePoint) => InRanges(Unassigned, codePoint);

    private static bool InRanges((int Start, int End)[] ranges, int codePoint)
    {
        var low = 0;
        var high = ranges.Length - 1;
        while (low <= high)
        {
            var mid = low + ((high - low) / 2);
            var (start, end) = ranges[mid];
            if (codePoint < start)
            {
                high = mid - 1;
            }
            else if (codePoint > end)
            {
                low = mid + 1;
            }
            else
            {
                return true;
            }
        }

        return false;
    }
}
