using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Explain;

/// <summary>
/// «Perché?»: read-only explanation of one mission, approval or chat turn (<see cref="ChatTurnExplainer"/>); a mission or approval is built only from the item itself and the audit records that name it
/// in the field their writer reserves for the subject (missions: node_id equal to <c>mission:{id}</c>; approvals: detail starting with
/// <c>id={id}</c> as a whole token). Records that merely mention the id in free text (reason, resource) are foreign and never count, and a
/// decision is taken only from records of the item's own kind. If the ledger does not verify no record is shown: it never explains from an
/// unverified ledger. Nothing here writes, calls a model or returns a MAC, a signature or raw record text beyond <see cref="MaxTextChars"/>.
/// </summary>
public sealed class ExplanationService
{
    public const string MissionKind = "mission";
    public const string ApprovalKind = "approval";
    public const string ChatTurnKind = "chat_turn";
    public const int MaxSteps = 50;
    public const int MaxTextChars = 300;
    private const int MaxIdChars = 100;
    private const int MaxTitleChars = 80;

    private readonly MissionStore _missions;
    private readonly ApprovalStore _approvals;
    private readonly AuditLedger _audit;

    private readonly ChatTurnExplainer? _chatTurns;

    public ExplanationService(MissionStore missions, ApprovalStore approvals, AuditLedger audit, SpanStore? spans = null, MemoryStore? memory = null, IPermissionCheck? permissions = null)
    {
        _missions = missions;
        _approvals = approvals;
        _audit = audit;
        _chatTurns = spans is not null && memory is not null && permissions is not null ? new ChatTurnExplainer(spans, memory, permissions) : null;
    }

    public static bool IsKnownKind(string kind) => kind is MissionKind or ApprovalKind or ChatTurnKind;

    /// <summary>Null when the item does not exist (or the id cannot be one): the caller answers 404 without telling which.</summary>
    public Explanation? Explain(string kind, string id)
    {
        if (kind == ChatTurnKind)
        {
            // A chat turn is explained from its stored span, not from the ledger; without the span, the memory store or the permission check there is nothing to say.
            return _chatTurns?.Explain(id);
        }

        if (!IsKnownKind(kind) || !IsPlausibleId(id))
        {
            return null;
        }

        var isMission = kind == MissionKind;
        string title;
        string stateIt;
        bool pending;
        string createdAt;
        if (isMission)
        {
            if (_missions.Get(id) is not { } record)
            {
                return null;
            }

            var dto = MissionService.ToDto(record);
            title = Cut(dto.Goal, MaxTitleChars);
            stateIt = MissionStateIt(dto.EngineStatus);
            pending = dto.EngineStatus == MissionStatus.AwaitingApproval;
            createdAt = LocalTime(dto.CreatedAt);
        }
        else
        {
            if (_approvals.Get(id) is not { } record)
            {
                return null;
            }

            title = Cut(RyzhukJson.EnumLabel(record.Kind) + " / " + record.ActionKind, MaxTitleChars);
            stateIt = ApprovalStateIt(record.State);
            pending = record.State == ApprovalState.Pending;
            createdAt = LocalTime(record.CreatedAt);
        }

        var (verified, matched) = ReadMatching(isMission, id);
        var truncated = matched.Count > MaxSteps;
        var shown = truncated ? matched.Skip(matched.Count - MaxSteps) : matched;
        var steps = shown.Select(ToStep).ToList();
        var decision = verified ? LastDecision(matched, isMission) : null;
        var facts = new ExplanationFacts
        {
            IsMission = isMission,
            Title = title,
            StateIt = stateIt,
            Pending = pending,
            CreatedAt = createdAt,
            LedgerVerified = verified,
            RecordCount = matched.Count,
            Last = steps.Count > 0 ? steps[^1] : null,
            Decision = decision,
        };

        return new Explanation
        {
            Kind = kind,
            Id = id,
            Found = true,
            SummaryIt = ExplanationRenderer.Render(facts),
            Steps = steps,
            ApprovedBy = decision is { Approved: true } ? decision.By : null,
            LedgerVerified = verified,
            Truncated = truncated,
        };
    }

    private (bool Verified, List<AuditRecord> Matched) ReadMatching(bool isMission, string id)
    {
        try
        {
            var (result, records) = _audit.ReadVerified();
            if (!result.Ok)
            {
                return (false, []);
            }

            return (true, records.Where(r => IsSubject(r, isMission, id)).OrderBy(r => r.Seq).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException)
        {
            // Fail closed: a ledger that cannot be read is a ledger that cannot be trusted.
            return (false, []);
        }
    }

    /// <summary>Missions write <c>node_id = "mission:{id}"</c>; approvals write <c>detail = "id={id} resource=..."</c>. Nothing else names the subject.</summary>
    private static bool IsSubject(AuditRecord record, bool isMission, string id) =>
        isMission
            ? record.NodeId == MissionNodePrefix + id
            : record.Detail.StartsWith("id=", StringComparison.Ordinal) && IsLeadingToken(record.Detail, 3, id);

    private const string MissionNodePrefix = "mission:";

    /// <summary>True when <paramref name="text"/> has <paramref name="id"/> at <paramref name="start"/> followed by the end or a character that cannot belong to an id.</summary>
    private static bool IsLeadingToken(string text, int start, string id) =>
        string.CompareOrdinal(text, start, id, 0, id.Length) == 0
        && (text.Length == start + id.Length || !IsIdChar(text[start + id.Length]));

    private static bool IsIdChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';

    private static bool IsPlausibleId(string id) => id.Length is > 0 and <= MaxIdChars && id.All(IsIdChar);

    private static ExplanationStep ToStep(AuditRecord record) => new()
    {
        At = record.At,
        Action = Cut(record.Action, MaxTextChars),
        Outcome = Cut(record.Outcome, MaxTextChars),
        ReasonIt = Cut(record.Reason.Length > 0 ? record.Reason : record.Detail, MaxTextChars),
        Capability = Cut(record.Capability, MaxTextChars),
        RiskClass = Cut(record.RiskClass, MaxTextChars),
    };

    private static ExplanationDecision? LastDecision(List<AuditRecord> records, bool isMission)
    {
        for (var i = records.Count - 1; i >= 0; i--)
        {
            var r = records[i];
            var approved = isMission ? r.Action is "mission.approve" : r.Action is "approval_approve";
            var refused = isMission ? r.Action is "mission.reject" : r.Action is "approval_deny" or "approval_auto_deny";
            if (!approved && !refused)
            {
                continue;
            }

            // The mission routes are owner-only; their audit actor is the mission itself, so the decider is the owner.
            var by = isMission ? "owner" : Cut(r.Actor, 60);
            return new ExplanationDecision(approved, by, Cut(r.Reason, MaxTextChars), Cut(r.Capability, 60), Cut(r.RiskClass, 60));
        }

        return null;
    }

    /// <summary>Single line, no control characters, at most <paramref name="max"/> characters (the last one «…» when cut).</summary>
    internal static string Cut(string text, int max)
    {
        var clean = string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = char.IsControl(source[i]) ? ' ' : source[i];
            }
        });
        if (clean.Length <= max)
        {
            return clean;
        }

        var keep = max - 1;
        if (char.IsHighSurrogate(clean[keep - 1]))
        {
            keep--;
        }

        return clean[..keep] + "…";
    }

    private static string LocalTime(string iso) =>
        DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
            ? at.ToUniversalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) + " UTC"
            : "";

    private static string MissionStateIt(MissionStatus status) => status switch
    {
        MissionStatus.Draft => "pianificata",
        MissionStatus.Running => "in corso",
        MissionStatus.Paused => "in pausa",
        MissionStatus.AwaitingApproval => "in attesa di approvazione",
        MissionStatus.Completed => "completata",
        MissionStatus.Failed => "fallita",
        MissionStatus.Cancelled => "annullata",
        _ => "in uno stato sconosciuto",
    };

    private static string ApprovalStateIt(ApprovalState state) => state switch
    {
        ApprovalState.Pending => "in attesa",
        ApprovalState.Approved => "approvata",
        ApprovalState.Denied => "rifiutata",
        ApprovalState.Postponed => "rimandata",
        _ => "in uno stato sconosciuto",
    };
}
