using System.Globalization;
using System.Text;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.OwnerRequests;
using Ryzhuk.Assistant.Core.Safety;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Decisions;

/// <summary>
/// PANEL-P3a: the owner's «Da decidere» read model. Pending approvals and open owner requests become one ordered list with risk, effect,
/// deadline and safe default (owner decisions R1-R6, 2026-10-30). It never approves, denies or answers anything; the only state change is the
/// existing deadline sweep of <see cref="OwnerRequestService.List"/> (an overdue request expires, as on <c>GET /owner-requests</c>). Fail closed: an unknown
/// kind is high risk and never grouped; a cut list says <see cref="DecisionListDto.Truncated"/>. Titles and effects come only from the closed
/// vocabulary below; the sources' own text is data, trimmed and stripped of invisible characters.
/// </summary>
public sealed class DecisionQueue
{
    public const int Cap = 200;
    public const int MaxTextLength = 500;

    public const string RiskLow = "low";
    public const string RiskMedium = "medium";
    public const string RiskHigh = "high";
    public const string RiskExternal = "external";

    /// <summary>R4: an expired approval is never executed, so doing nothing is the default.</summary>
    public const string ApprovalDefault = "Non faccio nulla: un'approvazione scaduta non viene mai eseguita.";

    /// <summary>R4 for a request without its own fallback text.</summary>
    public const string RequestDefault = "Non faccio nulla.";

    private const string UnknownKind = "unknown";
    private const string UnknownEffect = "Tipo non classificato: trattala come una decisione ad alto rischio.";

    private static readonly Dictionary<string, (string Risk, string Title, string Effect)> ApprovalVocabulary = new(StringComparer.Ordinal)
    {
        ["approval"] = (RiskMedium, "Approvi questa azione?", "Se approvi, l'assistente esegue l'azione richiesta."),
        ["cost"] = (RiskExternal, "Approvi questa spesa?", "Se approvi, si spende denaro reale."),
        ["promotion"] = (RiskMedium, "Approvi che questa modifica passi in uso?", "Se approvi, la modifica diventa quella usata d'ora in poi."),
        ["anomaly"] = (RiskHigh, "Approvi l'intervento su questa anomalia?", "Se approvi, si interviene su un comportamento anomalo."),
        ["review"] = (RiskLow, "Approvi questa revisione?", "Se approvi, il risultato rivisto viene accettato."),
    };

    private static readonly Dictionary<string, (string Risk, string Title, string Effect)> RequestVocabulary = new(StringComparer.Ordinal)
    {
        [OwnerRequestKinds.Access] = (RiskHigh, "Concedi questo accesso?", "Se dici sì, l'assistente riceve un accesso che oggi non ha."),
        [OwnerRequestKinds.Capital] = (RiskExternal, "Metti a disposizione questo capitale?", "Se dici sì, si usa denaro reale."),
        [OwnerRequestKinds.ToolOrSoftware] = (RiskMedium, "Fornisci questo strumento?", "Se dici sì, l'assistente usa un nuovo strumento o programma."),
        [OwnerRequestKinds.HumanAction] = (RiskLow, "Puoi fare tu questo passo?", "Se lo fai, il lavoro riprende da dove si era fermato."),
        [OwnerRequestKinds.Other] = (RiskMedium, "Rispondi a questa richiesta?", "Se dici sì, l'assistente procede come descritto."),
    };

    private static readonly (string Risk, string Title, string Effect) UnknownApproval = (RiskHigh, "Approvi questa azione non classificata?", UnknownEffect);
    private static readonly (string Risk, string Title, string Effect) UnknownRequest = (RiskHigh, "Rispondi a questa richiesta non classificata?", UnknownEffect);

    private readonly ApprovalsService _approvals;
    private readonly OwnerRequestService _requests;
    private readonly TimeProvider _time;

    public DecisionQueue(ApprovalsService approvals, OwnerRequestService requests, TimeProvider time)
    {
        _approvals = approvals;
        _requests = requests;
        _time = time;
    }

    /// <summary>
    /// Every page of pending approvals is read (pages are newest first, so stopping early would drop the most urgent ones before the R5 sort);
    /// open requests are bounded by <see cref="OwnerRequestStore.MaxOpen"/>, below the cap. The cap is applied after the sort. Any source error
    /// propagates: never a partial list.
    /// </summary>
    public DecisionListDto Read()
    {
        var approvals = new List<ApprovalItemDto>();
        var page = new PageRequest(PageRequest.MaxLimit, null);
        while (true)
        {
            var result = _approvals.ListPendingPage(page);
            approvals.AddRange(result.Items);
            if (result.NextCursor is null)
            {
                break;
            }

            if (!PageCursor.TryDecode(result.NextCursor, out var cursor))
            {
                throw new InvalidOperationException("Approval page cursor could not be decoded.");
            }

            page = new PageRequest(PageRequest.MaxLimit, cursor);
        }

        return Build(approvals, _requests.List(OwnerRequestStatuses.Open, Cap + 1), _time);
    }

    /// <summary>
    /// PANEL-P3aFIX1: a pending approval whose expiry is at or before <paramref name="time"/>'s now is never executed, so it is counted in
    /// <see cref="DecisionListDto.ExpiredSkipped"/> instead of taking a slot under the cap; a missing or unreadable expiry fails closed into
    /// <see cref="DecisionListDto.UnparsableSkipped"/>. <see cref="DecisionListDto.Truncated"/> then speaks only of live items.
    /// </summary>
    public static DecisionListDto Build(IReadOnlyList<ApprovalItemDto> approvals, IReadOnlyList<OwnerRequest> requests, TimeProvider time) =>
        Build(approvals, requests, time.GetUtcNow());

    /// <summary>Without a clock no expiry is judged; unreadable expiries are still left out. Production reads through <see cref="Read"/>.</summary>
    public static DecisionListDto Build(IReadOnlyList<ApprovalItemDto> approvals, IReadOnlyList<OwnerRequest> requests) =>
        Build(approvals, requests, (DateTimeOffset?)null);

    private static DecisionListDto Build(IReadOnlyList<ApprovalItemDto> approvals, IReadOnlyList<OwnerRequest> requests, DateTimeOffset? now)
    {
        var expired = 0;
        var unparsable = 0;
        var live = new List<DecisionItemDto>();
        foreach (var approval in approvals.Where(a => a.State == ApprovalState.Pending))
        {
            if (ParseTime(approval.ExpiresAt) is not { } expiresAt)
            {
                unparsable++;
            }
            else if (expiresAt <= now)
            {
                expired++;
            }
            else
            {
                live.Add(FromApproval(approval, expiresAt));
            }
        }

        var items = live
            .Concat(requests.Where(r => r.Status == OwnerRequestStatuses.Open).Select(FromRequest))
            .OrderBy(i => i.DeadlineAt is null ? 1 : 0)
            .ThenBy(i => i.DeadlineAt)
            .ThenBy(i => RiskRank(i.Risk))
            .ThenBy(i => i.CreatedAt)
            .ThenBy(i => i.Id, StringComparer.Ordinal)
            .ToList();
        var truncated = items.Count > Cap;
        return new DecisionListDto(truncated ? items.Take(Cap).ToList() : items, truncated, expired, unparsable);
    }

    private static DecisionItemDto FromApproval(ApprovalItemDto a, DateTimeOffset expiresAt)
    {
        var kind = ApprovalKindName(a.Kind);
        var (risk, title, effect) = ApprovalVocabulary.TryGetValue(kind, out var known) ? known : UnknownApproval;
        var area = Clean(a.ActionKind) is { Length: > 0 } action ? action : kind;
        var id = "approval:" + a.Id;
        return new DecisionItemDto
        {
            Id = id,
            Source = "approval",
            SourceId = a.Id,
            Area = area,
            Kind = kind,
            Title = title,
            Subject = Clean(a.ResourceRef),
            Why = Clean(a.Reason),
            Effect = effect,
            Risk = risk,
            DeadlineAt = expiresAt,
            DefaultIt = ApprovalDefault,
            GroupKey = GroupKey(id, area, kind, risk),
            CreatedAt = ParseTime(a.CreatedAt) ?? DateTimeOffset.MinValue,
            ResourceHash = a.ResourceHash,
        };
    }

    private static DecisionItemDto FromRequest(OwnerRequest r)
    {
        var known = RequestVocabulary.TryGetValue(r.Kind, out var entry);
        var (risk, title, effect) = known ? entry : UnknownRequest;
        var kind = known ? r.Kind : UnknownKind;
        var id = "request:" + r.Id;
        return new DecisionItemDto
        {
            Id = id,
            Source = "owner_request",
            SourceId = r.Id,
            Area = kind,
            Kind = kind,
            Title = title,
            Subject = Clean(r.What),
            Why = Clean(r.Why),
            Effect = effect,
            Risk = risk,
            DeadlineAt = r.Deadline,
            DefaultIt = Clean(r.Fallback) is { Length: > 0 } fallback ? fallback : RequestDefault,
            GroupKey = GroupKey(id, kind, kind, risk),
            CreatedAt = r.CreatedAt,
            ResourceHash = null,
        };
    }

    /// <summary>R6: a high-risk item is never grouped.</summary>
    private static string GroupKey(string id, string area, string kind, string risk) => risk == RiskHigh ? id : $"{area}|{kind}|{risk}";

    private static int RiskRank(string risk) => risk switch
    {
        RiskHigh => 0,
        RiskExternal => 1,
        RiskMedium => 2,
        RiskLow => 3,
        _ => 0,
    };

    private static string ApprovalKindName(ApprovalKind kind) => kind switch
    {
        ApprovalKind.Approval => "approval",
        ApprovalKind.Cost => "cost",
        ApprovalKind.Promotion => "promotion",
        ApprovalKind.Anomaly => "anomaly",
        ApprovalKind.Review => "review",
        _ => UnknownKind,
    };

    private static DateTimeOffset? ParseTime(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) ? parsed : null;

    /// <summary>
    /// Control characters become spaces, then the other invisible ones (bidi overrides, zero-width) are dropped; the text is cut at
    /// <see cref="MaxTextLength"/> without splitting a surrogate pair.
    /// </summary>
    private static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            builder.Append(char.IsControl(c) ? ' ' : c);
        }

        var cleaned = UntrustedText.StripInvisible(builder.ToString()).Trim();
        if (cleaned.Length <= MaxTextLength)
        {
            return cleaned;
        }

        var cut = char.IsHighSurrogate(cleaned[MaxTextLength - 1]) ? MaxTextLength - 1 : MaxTextLength;
        return cleaned[..cut].TrimEnd();
    }
}
