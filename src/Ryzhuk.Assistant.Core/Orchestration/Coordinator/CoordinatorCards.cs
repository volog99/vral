using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.OwnerRequests;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Orchestration.Coordinator;

/// <summary>The closed set of owner cards the coordinator raises (COORD4); the copy of each lives in <see cref="CoordinatorCards"/>.</summary>
public static class CoordinatorCardCodes
{
    public const string ApprovePlan = "approve_plan";
    public const string UnknownState = "unknown_state";
    public const string Parked = "parked";
    public const string JournalBroken = "journal_broken";
    public const string LimitReached = "limit_reached";
}

/// <summary>Notices are events for the owner, never a decision card.</summary>
public static class CoordinatorNoticeCodes
{
    public const string SpendOverEstimate = "spend_over_estimate";
}

public interface ICoordinatorCards
{
    /// <summary>
    /// Opens the card, or returns the id of the one already open for the same subject and copy (also when another instance opened it first).
    /// <paramref name="attempt"/> is the plan version / retry number of the ask (0 = first): it goes into the card evidence so that a new ask after the owner
    /// answered no/partial (generically, through the owner-request answer path) is a new decision; the same attempt again is refused as <c>no_new_evidence</c>.
    /// Throws <see cref="ArgumentException"/> for an unknown code, a malformed id or a negative attempt, and <see cref="OwnerRequestException"/> (an
    /// <see cref="ArgumentException"/>) with the store code <c>too_many_open</c> (50 open requests from any source) or <c>no_new_evidence</c>.
    /// A caller that gets any exception from Raise keeps the node blocked and never repays: the card guarding "do not pay again" is not on screen.
    /// </summary>
    string Raise(string cardCode, string runId, string? nodeId, int attempt = 0);

    /// <summary>Marks the open card done; false when none is open. Call it only after the owner decided (an API decision), never on the coordinator's own initiative.</summary>
    bool Resolve(string cardCode, string runId, string? nodeId, string note);

    void Notify(string noticeCode, string runId);
}

/// <summary>
/// COORD4: opens the coordinator's cards in the owner's decision queue. The free fields hold only ids and the card code (never provider text, paths or
/// tokens); <c>MissionId</c> stays null because a mission id would make <see cref="IMissionPauser"/> pause a mission. One open card per (subject, copy).
/// </summary>
public sealed partial class CoordinatorCards(OwnerRequestService requests, AssistantEventBus? bus) : ICoordinatorCards
{
    public const string NoticeEventType = "rz.assistant.coordinator_notice";

    private const string Benefit = "Il coordinatore attende la tua decisione.";

    private static readonly Dictionary<string, (string What, string Fallback)> Copy = new(StringComparer.Ordinal)
    {
        [CoordinatorCardCodes.ApprovePlan] = ("Approva piano", "rifiuta"),
        [CoordinatorCardCodes.UnknownState] = ("Stato ignoto: non ripagare?", "non ripagare"),
        [CoordinatorCardCodes.Parked] = ("Nodo parcheggiato", "lascia il nodo parcheggiato"),
        [CoordinatorCardCodes.JournalBroken] = ("Registro del coordinatore alterato: run in pausa", "lascia il run in pausa"),
        [CoordinatorCardCodes.LimitReached] = ("Limite raggiunto: alzare?", "non alzare il limite"),
    };

    private readonly OwnerRequestService _requests = requests;
    private readonly AssistantEventBus? _bus = bus;
    private readonly Lock _gate = new();

    public string Raise(string cardCode, string runId, string? nodeId, int attempt = 0)
    {
        var (what, fallback) = Lookup(cardCode);
        var subject = SubjectOf(runId, nodeId);
        ArgumentOutOfRangeException.ThrowIfNegative(attempt);
        var evidence = attempt == 0 ? $"run={runId} code={cardCode}" : $"run={runId} code={cardCode} attempt={attempt}";
        var input = new OwnerRequestInput(
            OwnerRequestKinds.Other, what, $"coordinator run={runId} node={nodeId ?? "-"} code={cardCode}", [], 0d, Benefit, null, fallback,
            null, null, subject, evidence);
        lock (_gate)
        {
            // The lock only serialises this instance; another instance (or host) on the same store can open the card between the scan and the insert:
            // the store then refuses with duplicate_open and the card that is open is the answer. A card closed in between is retried once.
            for (var tries = 0; ; tries++)
            {
                if (FindOpen(what, subject) is { } existing)
                {
                    return existing.Id;
                }

                try
                {
                    return _requests.Open(input, OwnerRequestActors.Assistant).Id;
                }
                catch (OwnerRequestException ex) when (ex.Code == OwnerRequestCodes.DuplicateOpen && tries < 2)
                {
                    // look it up again
                }
            }
        }
    }

    public bool Resolve(string cardCode, string runId, string? nodeId, string note)
    {
        var (what, _) = Lookup(cardCode);
        var subject = SubjectOf(runId, nodeId);
        lock (_gate)
        {
            if (FindOpen(what, subject) is not { } open)
            {
                return false;
            }

            try
            {
                // MarkDone accepts only the owner as actor (OwnerRequestService.RequireOwner): the assistant cannot close its own card. This is called
                // only after an owner decision reached the coordinator through the owner-bearer API, so the actor is the owner who decided.
                _requests.MarkDone(open.Id, note, OwnerRequestActors.Owner);
                return true;
            }
            catch (OwnerRequestException)
            {
                return false; // closed by the owner in the meantime
            }
        }
    }

    public void Notify(string noticeCode, string runId)
    {
        if (noticeCode is not CoordinatorNoticeCodes.SpendOverEstimate)
        {
            throw new ArgumentException("Unknown notice code.", nameof(noticeCode));
        }

        RequireId(runId, nameof(runId));
        _bus?.Publish(_bus.BuildEnvelope(
            NoticeEventType,
            $"coordinator/{runId}",
            new { code = noticeCode, run = runId },
            ActorType.Ai,
            "coordinator",
            EventVisibility.Owner,
            EventRisk.Medium,
            runId));
    }

    private static (string What, string Fallback) Lookup(string? cardCode) =>
        cardCode is not null && Copy.TryGetValue(cardCode, out var copy) ? copy : throw new ArgumentException("Unknown card code.", nameof(cardCode));

    private static string SubjectOf(string runId, string? nodeId)
    {
        RequireId(runId, nameof(runId));
        if (nodeId is not null)
        {
            RequireId(nodeId, nameof(nodeId));
        }

        return nodeId ?? runId;
    }

    private static void RequireId(string? id, string name)
    {
        if (id is not { Length: > 0 and <= 64 } || !IdPattern().IsMatch(id))
        {
            throw new ArgumentException("Malformed id.", name);
        }
    }

    private OwnerRequest? FindOpen(string what, string subject) =>
        _requests.List(OwnerRequestStatuses.Open, 200).FirstOrDefault(r =>
            string.Equals(r.SubjectId, subject, StringComparison.Ordinal) && string.Equals(r.What, what, StringComparison.Ordinal));

    // \z, not $: $ also matches before a trailing newline. The length is checked before the pattern as well.
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();
}
