using System.Globalization;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Identity.Import;

/// <param name="Groups">Ops per import group (group name, fixed vocabulary, to op count).</param>
/// <param name="OwnerRuleProposals">Source path to the id of the owner rule proposed from it (provenance of each proposed rule).</param>
public sealed record ImportReport(string ProposalId, string BundleHash, IReadOnlyDictionary<string, int> Groups,
    IReadOnlyDictionary<string, string> OwnerRuleProposals, int MemoryCandidates, IReadOnlyList<string> ReferenceOnly, IReadOnlyList<ImportSkip> Skipped, bool SummaryAuditFailed = false);

/// <summary>
/// Orchestrates the move of a verified bundle: intake, parsers, then ONE import proposal (actor <c>import</c>, groups the owner accepts separately).
/// It writes proposals only: nothing becomes active, feedback notes become <c>proposed</c> owner rules authored by the assistant, memory candidates and skill
/// texts stay in <c>inbox/&lt;bundleHash&gt;/</c>. The imported text is confidential: the audit summary carries counts and ids, never text, and nothing here
/// goes to a provider. Owner only; one import at a time (the open-proposal check and the proposal save are one serialized step).
/// </summary>
public sealed class IdentityImporter
{
    private const string FeedbackScope = OwnerRuleScopes.Request, MemoryFile = IdentityBundleIntake.MemoryCandidatesFileName;
    private readonly IdentityBundleIntake _intake;
    private readonly IdentityProposalService _proposals;
    private readonly IdentityStore _store;
    private readonly OwnerRuleService _ownerRules;
    private readonly SecretRedactor _redactor;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;
    private readonly CapabilityEmergencyStop _stop;
    private readonly AssistantDataPaths _paths;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public IdentityImporter(IdentityBundleIntake intake, IdentityProposalService proposals, IdentityStore store, OwnerRuleService ownerRules,
        SecretRedactor redactor, AuditLedger audit, TimeProvider time, CapabilityEmergencyStop stop, AssistantDataPaths paths)
    {
        ArgumentNullException.ThrowIfNull(intake);
        ArgumentNullException.ThrowIfNull(proposals);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(ownerRules);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(stop);
        ArgumentNullException.ThrowIfNull(paths);
        _intake = intake;
        _proposals = proposals;
        _store = store;
        _ownerRules = ownerRules;
        _redactor = redactor;
        _audit = audit;
        _time = time;
        _stop = stop;
        _paths = paths;
    }

    /// <summary>Owner only. Bundle refusals surface as <see cref="IdentityBundleException"/> (the intake audits them); every other refusal is an <see cref="IdentityException"/>.</summary>
    public ImportReport Import(string bundleName, string actor, CancellationToken ct)
    {
        _gate.Wait(ct);
        try
        {
            ParsedImport parsed;
            VerifiedBundle bundle;
            string inbox;
            ProposalInput input;
            try
            {
                if (_stop.IsActive)
                {
                    throw new IdentityException(IdentityCodes.EmergencyStop, "the emergency stop is active");
                }

                if (actor != IdentityActors.Owner)
                {
                    throw new IdentityException(IdentityCodes.Forbidden, "only the owner may import");
                }

                // Every precondition is checked before the first write: the identity, then (inside the intake, once the bundle hash is known and before
                // anything reaches the inbox) the open-import check. A refused import therefore leaves the inbox of an open import untouched.
                if (!_store.TryGetActive(out var active) || active is null)
                {
                    throw new IdentityException(IdentityCodes.Unavailable, "no identity is available");
                }

                if (active.FellBack)
                {
                    throw new IdentityException(IdentityCodes.IntegrityFailed, "the active identity failed its integrity check");
                }

                bundle = _intake.Receive(bundleName, ct, hash =>
                {
                    if (_store.HasOpenImportFor(hash))
                    {
                        throw new IdentityException(IdentityBundleCodes.ImportPending, "an import of this bundle is still open");
                    }
                });
                inbox = ExpectedInboxDir(bundle);
                var now = _time.GetUtcNow();
                parsed = IdentitySourceParsers.Parse(bundle, active.Entries, _redactor, now);
                var motivation = "Trasloco di Carlo " + now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " (pacchetto " + bundle.BundleHash + ")";
                input = new ProposalInput(active.Version.VersionId, parsed.Ops, motivation, []);
            }
            catch (IdentityException ex)
            {
                Refused(actor, ex.Code);
                throw;
            }

            // The proposal service audits its own refusals; the commit point of the import is this save.
            return Finish(_proposals.CreateImport(input, bundle.BundleHash), bundle, inbox, parsed, actor);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>After the proposal is saved nothing is cancelled or lost: the rules are proposed one by one, a failing one is a skip, then the summary is audited.</summary>
    private ImportReport Finish(IdentityProposal proposal, VerifiedBundle bundle, string inbox, ParsedImport parsed, string actor)
    {
        var rules = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var skipped = parsed.Skipped.ToList();
        try
        {
            // Written only now that the proposal exists: a refused import leaves no candidates file behind.
            WriteMemoryCandidates(inbox, parsed.Memory);
        }
        catch (IdentityException ex)
        {
            skipped.Add(new ImportSkip(MemoryFile, ex.Code));
        }

        foreach (var candidate in parsed.Feedback)
        {
            if (_stop.IsActive)
            {
                // The stop is re-checked for every rule: the proposal stays, the remaining rules are skipped.
                skipped.Add(new ImportSkip(candidate.SourcePath, IdentityCodes.EmergencyStop));
                continue;
            }

            try
            {
                rules[candidate.SourcePath] = _ownerRules.Propose(new OwnerRuleInput(candidate.Text, FeedbackScope, OwnerRuleEffects.Ask, null), OwnerRuleActors.Assistant).Id;
            }
            catch (OwnerRuleException ex)
            {
                skipped.Add(new ImportSkip(candidate.SourcePath, ex.Code));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                skipped.Add(new ImportSkip(candidate.SourcePath, IdentityCodes.Unavailable));
            }
        }

        var groups = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var op in proposal.Ops)
        {
            var group = op.Group ?? string.Empty;
            groups[group] = groups.GetValueOrDefault(group) + 1;
        }

        var detail = "proposal=" + proposal.ProposalId + " bundle=" + bundle.BundleHash
            + " groups=" + string.Join(',', groups.Select(g => g.Key + ":" + g.Value.ToString(CultureInfo.InvariantCulture)))
            + " memory=" + parsed.Memory.Count.ToString(CultureInfo.InvariantCulture)
            + " rules=" + string.Join(',', rules.Select(r => r.Key + "=" + r.Value));
        var summaryAuditFailed = false;
        try
        {
            _audit.Write(actor, "identity.imported", "ok", detail: detail);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The import is committed: the proposal and every rule keep their own audit records and only this summary is missing. The gap is explicit
            // in the report, never an "operation not performed" answer for a proposal that exists.
            summaryAuditFailed = true;
        }

        return new ImportReport(proposal.ProposalId, bundle.BundleHash, groups, rules, parsed.Memory.Count, parsed.ReferenceOnly, skipped, summaryAuditFailed);
    }

    /// <summary>The inbox of this bundle is the one folder the importer writes to; it is checked against the data root before anything is proposed.</summary>
    private string ExpectedInboxDir(VerifiedBundle bundle)
    {
        var hash = bundle.BundleHash ?? string.Empty;
        var expected = Path.GetFullPath(Path.Combine(_paths.IdentityInboxDir, hash));
        if (hash.Length is 0 or > 128 || !hash.All(char.IsAsciiHexDigit) || !string.Equals(Path.GetFullPath(bundle.InboxDir), expected, StringComparison.Ordinal))
        {
            throw new IdentityException(IdentityCodes.IntegrityFailed, "the inbox folder is not the expected one");
        }

        return expected;
    }

    /// <summary>The candidates file lives NEXT TO the content-addressed bundle folder (<c>inbox/&lt;hash&gt;.candidates.json</c>), never inside it: the folder is verified byte for byte on every re-import.</summary>
    private static void WriteMemoryCandidates(string expected, IReadOnlyList<MemoryCandidate> memory)
    {
        var json = JsonSerializer.Serialize(memory.Select(m => new { source_path = m.SourcePath, type = m.Type, name = m.Name, text = m.Text }));
        var target = expected + ".candidates.json";
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, target, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            throw new IdentityException(IdentityCodes.Unavailable, "the inbox cannot be written");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: the original failure is the one reported.
        }
    }

    private void Refused(string actor, string code)
    {
        try
        {
            // Only the code is audited; an unknown actor name is never echoed.
            _audit.Write(actor is IdentityActors.Owner or IdentityActors.Assistant or IdentityActors.Import ? actor : "unknown", "identity.refused", "refused", reason: code);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The import is refused either way.
        }
    }
}
