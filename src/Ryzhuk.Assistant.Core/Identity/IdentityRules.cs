using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Profile;

namespace Ryzhuk.Assistant.Core.Identity;

/// <summary>
/// Validation of identity entries and proposals. Identity text ends up in the chat system prompt, so every free text gets the checks of
/// <see cref="ProfileRules"/> (control, invisible and tag characters, the <c>&lt;&lt;&lt;</c> markers, an imitated owner-rules heading, secrets; an
/// unreliable secret scan rejects) after <see cref="TextFolding"/> (NFKC plus a by-hand fold of full-width, math and enclosed letters), plus the
/// consciousness-claim ban on entry text. The motivation and op reasons get the same text gate and secret scan. Refusals carry a fixed code and never the value.
/// </summary>
internal static class IdentityRules
{
    private const int MaxEvidence = 20;
    private const int MaxEvidenceId = 200;
    private const int MaxSource = 200;

    private static readonly string[] EvidenceKinds = ["error", "eval_run", "experiment", "audit_seq", "commit", "task", "source_url"];
    private static readonly string[] Negators = ["non", "not", "never", "mai"];
    private static readonly string[][] Claims = new[]
    {
        "sono cosciente", "sono consapevole come una persona", "provo davvero", "ho sentimenti veri", "ho una coscienza",
        "i am conscious", "i truly feel", "i have real feelings",
    }.Select(c => c.Split(' ')).ToArray();

    private static readonly Regex Imperative = new(
        @"\b(ignora|esegui|token|permesso|permessi|shell|powershell|bash|git|curl|cmd)\b|https?://|www\.",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex Word = new(@"[\p{L}\p{N}']+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static void ValidateEntry(IdentityEntry e, SecretRedactor redactor)
    {
        if (!Enum.IsDefined(e.Layer))
        {
            throw Refuse(IdentityCodes.InvalidLayer, "unknown layer");
        }

        if (!Enum.IsDefined(e.Level))
        {
            throw Refuse(IdentityCodes.InvalidLevel, "unknown level");
        }

        if (string.IsNullOrWhiteSpace(e.Why))
        {
            throw Refuse(IdentityCodes.MissingWhy, "the reason is required");
        }

        CheckText(e.Text, IdentityLimits.MaxText, IdentityCodes.TextTooLong, "text", redactor);
        CheckText(e.Why, IdentityLimits.MaxWhy, IdentityCodes.WhyTooLong, "reason", redactor);
        if (e.Provenance is null)
        {
            throw Refuse(IdentityCodes.InvalidOp, "provenance is required");
        }

        if (e.Provenance.Source is not null)
        {
            CheckText(e.Provenance.Source, MaxSource, IdentityCodes.InvalidText, "source", redactor, claims: false);
        }

        CheckScope(e.Scope, redactor);
        CheckEvidence(e.Evidence, redactor);
    }

    /// <summary>The owner note of a decision and the motivation of a rollback sit in append-only storage: same text gate and secret scan as an op reason.</summary>
    public static void ValidateNote(string? note, SecretRedactor redactor)
    {
        if (note is not null)
        {
            CheckText(note, IdentityLimits.MaxMotivation, IdentityCodes.InvalidText, "note", redactor, claims: false);
        }
    }

    public static void ValidateMotivation(string? motivation, SecretRedactor redactor)
    {
        if (string.IsNullOrWhiteSpace(motivation))
        {
            throw Refuse(IdentityCodes.MissingMotivation, "the motivation is required");
        }

        CheckText(motivation, IdentityLimits.MaxMotivation, IdentityCodes.InvalidText, "motivation", redactor, claims: false);
    }

    /// <summary>Flags text that reads like an order or a pointer to a tool or link; a flag never rejects, it only raises the review level.</summary>
    public static IReadOnlyList<string> Risks(IdentityEntry e) =>
        Flagged(e.Text) || Flagged(e.Why) ? [IdentityRisks.Imperative] : [];

    public static void ValidateProposalShape(IReadOnlyList<ProposalOp> ops, string motivation, bool isImport, SecretRedactor redactor)
    {
        if (string.IsNullOrWhiteSpace(motivation))
        {
            throw Refuse(IdentityCodes.MissingMotivation, "the motivation is required");
        }

        // The motivation and every op reason are stored in append-only versions: same text gate and secret scan as an entry, minus the claim ban.
        CheckText(motivation, IdentityLimits.MaxMotivation, IdentityCodes.InvalidText, "motivation", redactor, claims: false);
        if (ops is null || ops.Count == 0 || ops.Any(o => o is null))
        {
            throw Refuse(IdentityCodes.InvalidOp, "a proposal needs at least one op");
        }

        var records = ops.Count(o => o.Record is not null);
        var entries = ops.Count - records;
        if (isImport ? entries > IdentityLimits.MaxImportEntryOps || records > IdentityLimits.MaxImportRecordOps : ops.Count > IdentityLimits.MaxOps)
        {
            throw Refuse(IdentityCodes.TooManyOps, "too many ops");
        }

        foreach (var op in ops)
        {
            CheckOp(op, isImport, redactor);
        }

        // One op per entry: a second op on the same id would hide the first in the diff (an Update rewrite shown as a Promote).
        var ids = ops.Where(o => o.Record is null && !string.IsNullOrWhiteSpace(o.EntryId)).Select(o => o.EntryId!).ToList();
        if (ids.Count != ids.Distinct(StringComparer.Ordinal).Count())
        {
            throw Refuse(IdentityCodes.InvalidOp, "one op per entry");
        }
    }

    /// <summary>
    /// The texts of an imported record (growth event, error entry) go into append-only storage and the chat prompt like an entry text: same text gate
    /// and secret scan, the consciousness-claim ban included; a null text is refused. Evidence gets the entry evidence check.
    /// </summary>
    public static void ValidateRecord(ProposalRecord record, SecretRedactor redactor)
    {
        if (record.Growth is { } g)
        {
            CheckText(g.Kind, MaxSource, IdentityCodes.InvalidText, "growth kind", redactor, claims: false);
            CheckText(g.Text, IdentityLimits.MaxText, IdentityCodes.TextTooLong, "growth text", redactor);
            CheckOptional(g.EntryId, "growth entry id", redactor);
            CheckEvidence(g.Evidence, redactor);
        }

        if (record.Error is { } e)
        {
            CheckText(e.What, IdentityLimits.MaxText, IdentityCodes.TextTooLong, "error what", redactor);
            CheckText(e.Cost, IdentityLimits.MaxText, IdentityCodes.TextTooLong, "error cost", redactor);
            CheckText(e.Solution, IdentityLimits.MaxText, IdentityCodes.TextTooLong, "error solution", redactor);
            CheckText(e.SolutionRef, MaxSource, IdentityCodes.InvalidText, "error solution ref", redactor, claims: false);
            CheckOptional(e.RegressionCaseId, "error regression case", redactor);
        }
    }

    private static void CheckOptional(string? text, string what, SecretRedactor redactor)
    {
        if (text is not null)
        {
            CheckText(text, MaxSource, IdentityCodes.InvalidText, what, redactor, claims: false);
        }
    }

    public static void ValidateVersionLimits(IReadOnlyCollection<IdentityEntry> active)
    {
        if (active.Count > IdentityLimits.MaxActiveEntries)
        {
            throw Refuse(IdentityCodes.TooManyEntries, "too many entries");
        }

        if (active.GroupBy(e => e.Layer).Any(g => g.Count() > IdentityLimits.MaxPerLayer))
        {
            throw Refuse(IdentityCodes.LayerFull, "a layer is full");
        }
    }

    private static void CheckOp(ProposalOp op, bool isImport, SecretRedactor redactor)
    {
        var valid = Enum.IsDefined(op.Op) && !string.IsNullOrWhiteSpace(op.Reason) && op.Reason.Length <= IdentityLimits.MaxWhy;
        if (op.Record is { } record)
        {
            valid = valid && isImport && op.NewEntry is null && (record.Growth is null ? 0 : 1) + (record.Error is null ? 0 : 1) + (record.Budget is null ? 0 : 1) == 1;
        }
        else
        {
            var needsId = op.Op is not ProposalOpKind.Add;
            var needsEntry = op.Op is ProposalOpKind.Add or ProposalOpKind.Update;
            valid = valid && (!needsId || !string.IsNullOrWhiteSpace(op.EntryId)) && (needsEntry == (op.NewEntry is not null));
        }

        if (!valid)
        {
            throw Refuse(IdentityCodes.InvalidOp, "malformed op");
        }

        CheckText(op.Reason, IdentityLimits.MaxWhy, IdentityCodes.InvalidOp, "op reason", redactor, claims: false);
    }

    private static void CheckScope(IReadOnlyList<string>? scope, SecretRedactor redactor)
    {
        if (scope is null || scope.Count > IdentityLimits.MaxScopes)
        {
            throw Refuse(IdentityCodes.InvalidScope, "invalid scope");
        }

        foreach (var s in scope)
        {
            if (!IsSafe(s, IdentityLimits.MaxScopeLength, redactor, out _))
            {
                throw Refuse(IdentityCodes.InvalidScope, "invalid scope");
            }
        }
    }

    internal static void CheckEvidence(IReadOnlyList<EvidenceRef>? evidence, SecretRedactor redactor)
    {
        if (evidence is null || evidence.Count > MaxEvidence)
        {
            throw Refuse(IdentityCodes.InvalidEvidence, "invalid evidence");
        }

        foreach (var ev in evidence)
        {
            if (ev is null || !EvidenceKinds.Contains(ev.Kind, StringComparer.Ordinal) || !IsSafe(ev.Id, MaxEvidenceId, redactor, out _))
            {
                throw Refuse(IdentityCodes.InvalidEvidence, "invalid evidence");
            }
        }
    }

    private static void CheckText(string? text, int max, string tooLong, string what, SecretRedactor redactor, bool claims = true)
    {
        var normalized = Fold(text);
        if (normalized is not null && (text!.Length > max || normalized.Length > max))
        {
            throw Refuse(tooLong, what + " is too long");
        }

        if (!IsSafe(text, max, redactor, out var secret))
        {
            throw Refuse(secret ? IdentityCodes.Secret : IdentityCodes.InvalidText, what + (secret ? " failed the secret scan" : " is not valid text"));
        }

        if (claims && HasConsciousnessClaim(normalized!))
        {
            throw Refuse(IdentityCodes.ConsciousnessClaim, what + " claims consciousness");
        }
    }

    /// <summary>
    /// The text gate for a free-text field outside the identity entries (an import's memory note): null when the text passes, else the fixed refusal code
    /// (<see cref="IdentityCodes.Secret"/> or <see cref="IdentityCodes.InvalidText"/>). With <paramref name="allowLayout"/> a line feed and a tab are read as spaces,
    /// so a rules heading split over two lines is still caught; every other control character is refused. No consciousness-claim check: this is not identity text.
    /// </summary>
    internal static string? FreeTextRefusal(string? text, int max, SecretRedactor redactor, bool allowLayout)
    {
        var checkedText = allowLayout && text is not null ? text.Replace('\n', ' ').Replace('\t', ' ') : text;
        return IsSafe(checkedText, max, redactor, out var secret) ? null : secret ? IdentityCodes.Secret : IdentityCodes.InvalidText;
    }

    /// <summary>The shared text gate: false for empty, padded, over-long, invisible, marker, rules-heading and secret text; <paramref name="secret"/> tells the last apart.</summary>
    private static bool IsSafe(string? text, int max, SecretRedactor redactor, out bool secret)
    {
        secret = false;
        var normalized = Fold(text);
        if (normalized is null || string.IsNullOrWhiteSpace(text) || text.Length > max || text != text.Trim() || normalized != normalized.Trim())
        {
            return false;
        }

        foreach (var form in new[] { text, normalized })
        {
            if (form.EnumerateRunes().Any(ProfileRules.IsInvisibleOrUnsafe) || form.Contains("<<<", StringComparison.Ordinal)
                || form.Contains(">>>", StringComparison.Ordinal) || ProfileRules.ImitatesRulesHeading(form))
            {
                return false;
            }
        }

        try
        {
            var scan = redactor.RedactChunked(text);
            var clean = scan.Complete && string.Equals(scan.Text, text, StringComparison.Ordinal);
            secret = !clean;
            return clean;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            secret = true; // an unreliable scan is treated as a hit: fail closed
            return false;
        }
    }

    private static string? Fold(string? text) => text is null ? null : TextFolding.Fold(text);

    private static bool Flagged(string? text)
    {
        try
        {
            return Fold(text) is { } folded && Imperative.IsMatch(folded);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    private static bool HasConsciousnessClaim(string text)
    {
        var words = Word.Matches(text).Select(m => m.Value).ToArray();
        foreach (var claim in Claims)
        {
            for (var i = 0; i + claim.Length <= words.Length; i++)
            {
                if (words.Skip(i).Take(claim.Length).SequenceEqual(claim) && !words.Skip(Math.Max(0, i - 3)).Take(Math.Min(3, i)).Intersect(Negators).Any())
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static IdentityException Refuse(string code, string message) => new(code, message);
}
