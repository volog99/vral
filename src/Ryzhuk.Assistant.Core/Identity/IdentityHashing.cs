using Ryzhuk.Assistant.Core.Snapshots;

namespace Ryzhuk.Assistant.Core.Identity;

/// <summary>Content addressing of entries and versions (canonical JSON, SHA-256) and the integrity check of a stored version.</summary>
public static class IdentityHashing
{
    /// <summary>
    /// The hash of every field of the entry except <c>ContentHash</c>; scope and evidence are sorted first, so their order is not significant.
    /// A null part (a corrupt stored row) hashes differently from an empty one and never throws.
    /// </summary>
    public static string ContentHash(IdentityEntry e) => CanonicalJson.Sha256Hex(new
    {
        entryId = e.EntryId,
        layer = e.Layer.ToString(),
        text = e.Text,
        why = e.Why,
        level = e.Level.ToString(),
        scope = e.Scope?.OrderBy(s => s, StringComparer.Ordinal).ToArray(),
        provenance = e.Provenance is null ? null : new { kind = e.Provenance.Kind.ToString(), source = e.Provenance.Source, bundleHash = e.Provenance.BundleHash, untrusted = e.Provenance.Untrusted },
        evidence = e.Evidence?.OrderBy(x => x is null ? 0 : 1).ThenBy(x => x?.Kind, StringComparer.Ordinal).ThenBy(x => x?.Id, StringComparer.Ordinal).ThenBy(x => x?.Verified)
            .Select(x => x is null ? new { kind = (string?)"\u0000null-evidence", id = (string?)null, verified = false } : new { kind = (string?)x.Kind, id = (string?)x.Id, verified = x.Verified }).ToArray(),
        createdAt = e.CreatedAt.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        supersedes = e.Supersedes,
    });

    /// <summary>The id of a version: the parent and the entry hashes, sorted ordinally before hashing.</summary>
    public static string VersionId(string? parentId, IEnumerable<string> entryHashes) => CanonicalJson.Sha256Hex(new
    {
        parentId,
        entries = entryHashes.OrderBy(h => h, StringComparer.Ordinal).ToArray(),
    });

    /// <summary>True only when every entry still hashes to its stored hash, the entries are exactly the ones the version lists, and the version id matches.</summary>
    public static bool Verify(IdentityVersion v, IReadOnlyCollection<IdentityEntry> entries)
    {
        // A row deserialized with a null part is corrupt: report it as unverified instead of throwing, so callers fall back to the last good version.
        if (v?.EntryHashes is null || entries is null || entries.Any(e => e is null || e.Scope is null || e.Evidence is null || e.Evidence.Any(x => x is null) || e.Provenance is null))
        {
            return false;
        }

        if (entries.Any(e => !string.Equals(ContentHash(e), e.ContentHash, StringComparison.Ordinal)))
        {
            return false;
        }

        var listed = v.EntryHashes.OrderBy(h => h, StringComparer.Ordinal).ToArray();
        var actual = entries.Select(e => e.ContentHash).OrderBy(h => h, StringComparer.Ordinal).ToArray();
        return listed.SequenceEqual(actual, StringComparer.Ordinal) && string.Equals(VersionId(v.ParentId, v.EntryHashes), v.VersionId, StringComparison.Ordinal);
    }
}
