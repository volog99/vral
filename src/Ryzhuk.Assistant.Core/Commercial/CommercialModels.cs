using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.Commercial;

/// <summary>Stable refusal codes of the commercial cycle (the API maps them to 400/403/404/409/503).</summary>
public static class CommercialCodes
{
    public const string InvalidField = "invalid_field";
    public const string LegalityFloor = "legality_floor";
    public const string NotFound = "not_found";
    public const string InvalidState = "invalid_state";
    public const string Forbidden = "forbidden";
    public const string Duplicate = "duplicate";
    public const string TooMany = "too_many";

    /// <summary>The experiment's commercial share of contact approvals is used up (decisions do not free it: it counts every request ever made).</summary>
    public const string ApprovalLimit = "approval_limit";

    /// <summary>The money was booked but the prospect could not be updated: retrying is safe (the booking is found again, never repeated).</summary>
    public const string StateNotUpdated = "state_not_updated";

    /// <summary>TASK-047b2: a draft proposal for this prospect is already running (one in flight per prospect).</summary>
    public const string DraftingBusy = "drafting_busy";

    /// <summary>TASK-047b2: the pending proposal was already collected or closed (a draft is stored at most once per approval).</summary>
    public const string AlreadyCollected = "already_collected";
}

/// <summary>TASK-047b2: a draft proposal waiting for the owner's executor approval (ids only; <see cref="State"/> is pending, collected or closed).</summary>
public sealed record DraftProposalRow(string ApprovalId, string ExperimentId, string ProspectId, string OfferId, DateTimeOffset CreatedAt, string State);

public static class DraftProposalStates
{
    public const string Pending = "pending";
    public const string Collected = "collected";
    public const string Closed = "closed";
}

/// <summary>TASK-047b2: the outcome of one proposal: <c>drafted</c>, <c>approval_required</c>, <c>pending</c> or <c>refused</c> with a closed-set reason code.</summary>
public sealed record DraftProposal(string Outcome, OutreachDraft? Draft, string? ApprovalId, string ReasonCode);

public sealed class CommercialException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public static class CommercialActors
{
    public const string Owner = "owner";
    public const string Assistant = "assistant";
}

/// <summary>Where the assistant may look for a business to write to. The address is the business's public contact, never a private person's.</summary>
public static class ProspectChannels
{
    public const string Email = "email";
    public const string WebForm = "web_form";
    public const string Marketplace = "marketplace";
    public const string Social = "social";
    public const string Other = "other";

    public static bool IsKnown(string? channel) => channel is Email or WebForm or Marketplace or Social or Other;
}

/// <summary>new -> contacted -> replied -> converted | lost. Only forward moves; lost from any non-terminal state.</summary>
public static class ProspectStatuses
{
    public const string New = "new";
    public const string Contacted = "contacted";
    public const string Replied = "replied";
    public const string Converted = "converted";
    public const string Lost = "lost";

    public static bool IsKnown(string? status) => status is New or Contacted or Replied or Converted or Lost;

    public static bool IsTerminal(string status) => status is Converted or Lost;

    /// <summary>The pipeline: contact only follows <c>new</c>, a reply follows a contact, a sale follows a contact or a reply, and a loss ends any open prospect.</summary>
    public static bool CanMove(string from, string to) => (from, to) switch
    {
        (New, Contacted) => true,
        (Contacted, Replied) => true,
        (Contacted or Replied, Converted) => true,
        (New or Contacted or Replied, Lost) => true,
        _ => false,
    };
}

/// <summary>draft -> pending_approval -> approved -> sent | rejected. <c>approved</c> is never stored: it is read live from the experiment action.</summary>
public static class DraftStatuses
{
    public const string Draft = "draft";
    public const string PendingApproval = "pending_approval";
    public const string Approved = "approved";
    public const string Sent = "sent";
    public const string Rejected = "rejected";
}

public sealed record Offer(string Id, string ExperimentId, string Title, string Description, decimal PriceEur, string? DemoUrl, string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>Name and Address are personal-ish data: they live in this row only (never in audit, events, logs or errors).</summary>
public sealed record Prospect(
    string Id,
    string ExperimentId,
    string Name,
    string Channel,
    string Address,
    string Source,
    string Status,
    string? BudgetEntryId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ContactedAt,
    DateTimeOffset? RepliedAt,
    DateTimeOffset? ConvertedAt);

public sealed record OutreachDraft(
    string Id,
    string ExperimentId,
    string ProspectId,
    string OfferId,
    string Subject,
    string Body,
    string Status,
    string? ActionId,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? SentAt);

/// <summary>Ids, event names and actors only.</summary>
public sealed record CommercialEvent(long Id, string ExperimentId, DateTimeOffset At, string Event, string Detail, string Actor);

/// <summary>Funnel numbers: <c>Contacted</c>, <c>Replied</c> and <c>Converted</c> count prospects that ever reached the stage; <c>CollectedEur</c> is read back from the linked budget entries.</summary>
public sealed record CommercialMetrics(
    int Prospects,
    IReadOnlyDictionary<string, int> ByStatus,
    int Contacted,
    int Replied,
    int Converted,
    int DraftsSent,
    double ConversionRate,
    decimal CollectedEur);

public sealed record CommercialSummary(IReadOnlyList<Offer> Offers, IReadOnlyList<Prospect> Prospects, IReadOnlyList<OutreachDraft> Drafts, CommercialMetrics Metrics)
{
    /// <summary>TASK-047b2: proposals still waiting for the owner's executor approval (ids only).</summary>
    public IReadOnlyList<DraftProposalRow> Proposals { get; init; } = [];
}

/// <summary>Ids of the commercial entities: a prefix and 12 lowercase hex digits.</summary>
public static partial class CommercialIds
{
    public const string OfferPrefix = "off-";
    public const string ProspectPrefix = "pro-";
    public const string DraftPrefix = "drf-";

    public static string NewOffer() => OfferPrefix + Hex();

    public static string NewProspect() => ProspectPrefix + Hex();

    public static string NewDraft() => DraftPrefix + Hex();

    public static bool IsExperiment(string? id) => id is not null && ExperimentRegex().IsMatch(id);

    public static bool IsOffer(string? id) => id is not null && OfferRegex().IsMatch(id);

    public static bool IsProspect(string? id) => id is not null && ProspectRegex().IsMatch(id);

    public static bool IsDraft(string? id) => id is not null && DraftRegex().IsMatch(id);

    private static string Hex() => Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6));

    [GeneratedRegex("^exp-[0-9a-f]{12}$", RegexOptions.CultureInvariant)]
    private static partial Regex ExperimentRegex();

    [GeneratedRegex("^off-[0-9a-f]{12}$", RegexOptions.CultureInvariant)]
    private static partial Regex OfferRegex();

    [GeneratedRegex("^pro-[0-9a-f]{12}$", RegexOptions.CultureInvariant)]
    private static partial Regex ProspectRegex();

    [GeneratedRegex("^drf-[0-9a-f]{12}$", RegexOptions.CultureInvariant)]
    private static partial Regex DraftRegex();

    /// <summary>TASK-047b2: an executor approval id (<c>appr-</c> + 32 hex), shape-checked before any lookup.</summary>
    public static bool IsApproval(string? id) => id is not null && ApprovalRegex().IsMatch(id);

    [GeneratedRegex("^appr-[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex ApprovalRegex();
}

/// <summary>Free-text validation by code point (a per-char check misses supplementary-plane invisibles and lone surrogates).</summary>
public static class CommercialText
{
    /// <summary>Plain visible text of 1..<paramref name="max"/> UTF-16 units; control, format, separator, private-use, unassigned, variation-selector and lone-surrogate code points are refused (CR, LF and tab only when <paramref name="multiline"/>).</summary>
    public static string Required(string? value, int max, bool multiline, string field)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > max || !IsClean(value, multiline))
        {
            throw new CommercialException(CommercialCodes.InvalidField, string.Create(CultureInfo.InvariantCulture, $"Invalid {field}: 1..{max} characters of plain text."));
        }

        return value;
    }

    /// <summary>An https URL of at most <paramref name="max"/> characters, no userinfo, no control characters.</summary>
    public static string HttpsUrl(string? value, int max, string field)
    {
        if (string.IsNullOrEmpty(value) || value.Length > max || !IsClean(value, multiline: false) || value.Any(char.IsWhiteSpace)
            || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrEmpty(uri.Host))
        {
            throw new CommercialException(CommercialCodes.InvalidField, $"Invalid {field}: an https URL.");
        }

        return value;
    }

    private static bool IsClean(string text, bool multiline)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune == Rune.ReplacementChar)
            {
                return false; // a lone surrogate enumerates as U+FFFD; a genuine U+FFFD is refused too
            }

            if (multiline && rune.Value is '\r' or '\n' or '\t')
            {
                continue;
            }

            var value = rune.Value;
            if (value is >= 0xFE00 and <= 0xFE0F or >= 0x180B and <= 0x180F or >= 0xE0100 and <= 0xE01EF)
            {
                return false;
            }

            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate)
            {
                return false;
            }
        }

        return true;
    }
}
