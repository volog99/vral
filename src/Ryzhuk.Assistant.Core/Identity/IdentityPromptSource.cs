using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.Identity;

/// <summary>
/// IDENT1C: the identity block the chat adds to its system prompt, read from <see cref="IdentityStore.TryGetActive"/>. It never throws and never gives a partial
/// identity: an unavailable store, no verified version, an empty genesis, an entry set with nothing eligible or any fault gives null. When the active version fell
/// back to a verified ancestor the entries are the ancestor's (the store returns no unverified row), and they are hash-checked once more here.
/// A degraded version (tampered, unreadable, or one the compiler faulted on) is audited once as <c>identity.prompt_degraded</c> (reason code and version id,
/// never a text), not once per chat turn; a failing audit never breaks the prompt.
/// </summary>
public sealed partial class IdentityPromptSource
{
    private const string DegradedAction = "identity.prompt_degraded";

    /// <summary>The reports are remembered up to this many; past it the memory restarts (one more record per version at worst, never an unbounded set).</summary>
    private const int MaxRemembered = 1024;

    /// <summary>The request scope of a chat turn.</summary>
    private static readonly string[] ChatScope = ["chat"];

    private readonly IdentityStore _store;
    private readonly IIdentityRelevance _relevance;
    private readonly Func<string> _nonce;
    private readonly AuditLedger? _audit;
    private readonly Lock _reportedGate = new();
    private readonly HashSet<string> _reported = new(StringComparer.Ordinal);

    /// <param name="nonceFactory">The delimiter nonce of one block; default: a fresh random nonce per call.</param>
    /// <param name="audit">Where a degraded version is recorded; null = not recorded (a Core-only container).</param>
    public IdentityPromptSource(IdentityStore store, IIdentityRelevance relevance, Func<string>? nonceFactory = null, Ryzhuk.Assistant.Core.Audit.AuditLedger? audit = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(relevance);
        _store = store;
        _relevance = relevance;
        _nonce = nonceFactory ?? UntrustedText.NewNonce;
        _audit = audit;
    }

    public string? BuildPromptBlock(string question)
    {
        string? versionId = null;
        try
        {
            var found = _store.TryGetActive(out var active, out var skipped);
            foreach (var degraded in skipped)
            {
                ReportDegraded(degraded.Reason, degraded.VersionId);
            }

            if (!found || active is null)
            {
                return null;
            }

            versionId = active.Version.VersionId;
            if (!IdentityHashing.Verify(active.Version, active.Entries))
            {
                ReportDegraded(IdentityDegradationReasons.HashMismatch, versionId);
                return null;
            }

            return IdentityCompiler.Compile(active.Entries, question ?? string.Empty, ChatScope, _nonce(), _relevance);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Fail closed: no identity block, the chat goes on with the profile block.
            if (versionId is not null)
            {
                ReportDegraded(IdentityDegradationReasons.CompileFault, versionId);
            }

            return null;
        }
    }

    /// <summary>
    /// The texts and reasons of the active entries that are eligible and not <c>style</c> (raw, and as the compiler renders them): what no cloud model may read.
    /// Style is left out because the style profile block already goes to the cloud. Never throws (the stored
    /// turns' own identity flag still keeps the identity-bearing answers out). No degradation audit here: the prompt build reports it.
    /// IDENT1CB: fails closed. NULL means UNKNOWN (an unavailable store, a version that could not be verified or read, a fallback to an older version because a newer one
    /// is degraded, an active read that failed): the caller must then treat every text as possibly confidential. An empty list means "no identity yet" (an available
    /// store with no version at all), never a fault.
    /// </summary>
    public IReadOnlyList<string>? ConfidentialFragments()
    {
        try
        {
            if (!_store.TryGetActive(out var active, out var skipped) || active is null)
            {
                return _store.Availability == IdentityAvailability.Available && !_store.HasVersions() ? [] : null;
            }

            if (skipped.Count > 0 || !IdentityHashing.Verify(active.Version, active.Entries))
            {
                return null;
            }

            var fragments = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in active.Entries.Where(e => e.Layer != IdentityLayer.Style && IdentityCompiler.IsEligible(e)))
            {
                foreach (var raw in new[] { entry.Text, entry.Why })
                {
                    foreach (var variant in new[] { raw?.Trim() ?? "", IdentityCompiler.Clean(raw ?? "") })
                    {
                        if (variant.Length > 0)
                        {
                            fragments.Add(variant);
                        }
                    }
                }
            }

            return [.. fragments];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>One <c>identity.prompt_degraded</c> record per (reason, version); the id is copied only when it has the shape of a generated one. Never throws.</summary>
    private void ReportDegraded(string reason, string versionId)
    {
        if (_audit is null)
        {
            return;
        }

        var safeId = SafeId().IsMatch(versionId) ? versionId : "unknown";
        var key = reason + "|" + safeId;
        lock (_reportedGate)
        {
            if (_reported.Contains(key))
            {
                return;
            }
        }

        try
        {
            _audit.Write("assistant", DegradedAction, "error", reason, detail: "version=" + safeId);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The chat goes on; the report is tried again on the next turn (it is not remembered).
            return;
        }

        lock (_reportedGate)
        {
            if (_reported.Count >= MaxRemembered)
            {
                _reported.Clear();
            }

            _reported.Add(key);
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SafeId();
}
