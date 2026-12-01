using Ryzhuk.Assistant.Core.Executors;

namespace Ryzhuk.Assistant.Core.Chat;

/// <summary>Who does an owner request and why. <see cref="Capability"/> None = the local model may answer. The reason is a short Italian label of the rule that fired, never the request.</summary>
public sealed record TaskRouteDecision(ExecutorCapabilities Capability, string Reason);

/// <summary>
/// EXEC1b: the deterministic complexity router, applied BEFORE any work. The local model is only for classify / route / extract / confirm /
/// short summary / verify; code, research, planning, review and long writing go to an external executor. Same text = same route, no model
/// decides, routing costs nothing. Pure: no I/O, no state.
/// <para>
/// Rules (Italian, whole word, case and accent insensitive, first match wins in this order): Review, Research, Planning, specific Code words,
/// Writing (text of at least <see cref="WritingMinChars"/> characters starting with a writing verb), then a bare "scrivi" = Code.
/// </para>
/// <para>
/// Known trade-off: the lists are deliberately simple, so a harmless request that uses one word ("il piano del pavimento", "codice
/// fiscale", "scrivi a Mario che arrivo tardi") is still sent to an executor. That costs at most one gated, budgeted run, while the opposite
/// error (a real code or research job answered by the small local model) is the failure this router exists to prevent.
/// </para>
/// <para>
/// Matching is on bare verb forms only: inflections ("implementare", "progettare", "pianificare") are not matched and stay local. The
/// owner keywords confronta, progetta, strategia, architettura and pianifica now take the executor route BEFORE
/// <see cref="ModelRouter"/>'s strong-model hints; an explicit "usa il modello locale/forte" does not override it.
/// </para>
/// </summary>
public static class TaskRouter
{
    /// <summary>A writing request shorter than this is a quick note the local model may do; from this length it is "long writing".</summary>
    public const int WritingMinChars = 600;

    private static readonly string[] ReviewWords = ["rivedi", "revisiona", "code review", "audit"];
    private static readonly string[] ResearchWords = ["ricerca approfondita", "ricerca", "fonti", "confronta", "approfondisci", "indaga"];
    private static readonly string[] PlanningWords = ["pianifica", "piano", "roadmap", "strategia", "architettura", "progetta"];
    private static readonly string[] CodeWords = ["implementa", "correggi", "refactor", "codice", "funzione", "bug", "script", "test unitari"];
    private static readonly string[] WritingVerbs = ["scrivi", "redigi", "stendi"];

    /// <summary>The route of everything that does not come from the owner: its content must never trigger a spend.</summary>
    public static TaskRouteDecision NotOwner { get; } = new(ExecutorCapabilities.None, RouteReasons.NotOwner);

    /// <summary>Decides the route of a request the OWNER made (the caller never lets another origin reach an executor).</summary>
    public static TaskRouteDecision Decide(string text)
    {
        var normalized = ModelRouter.Normalize(text.Trim());
        if (ContainsAny(normalized, ReviewWords))
        {
            return new TaskRouteDecision(ExecutorCapabilities.Review, RouteReasons.ReviewRequest);
        }

        if (ContainsAny(normalized, ResearchWords))
        {
            return new TaskRouteDecision(ExecutorCapabilities.Research, RouteReasons.ResearchRequest);
        }

        if (ContainsAny(normalized, PlanningWords))
        {
            return new TaskRouteDecision(ExecutorCapabilities.Planning, RouteReasons.PlanningRequest);
        }

        if (ContainsAny(normalized, CodeWords))
        {
            return new TaskRouteDecision(ExecutorCapabilities.Code, RouteReasons.CodeRequest);
        }

        if (normalized.Length >= WritingMinChars && StartsWithAny(normalized, WritingVerbs))
        {
            return new TaskRouteDecision(ExecutorCapabilities.Writing, RouteReasons.LongWriting);
        }

        return ModelRouter.Contains(normalized, "scrivi", wholeWord: true)
            ? new TaskRouteDecision(ExecutorCapabilities.Code, RouteReasons.WritingRequest)
            : new TaskRouteDecision(ExecutorCapabilities.None, RouteReasons.SimpleRequest);
    }

    private static bool ContainsAny(string normalizedText, string[] needles)
    {
        foreach (var needle in needles)
        {
            if (ModelRouter.Contains(normalizedText, needle, wholeWord: true))
            {
                return true;
            }
        }

        return false;
    }

    private static bool StartsWithAny(string normalizedText, string[] verbs)
    {
        foreach (var verb in verbs)
        {
            if (normalizedText.StartsWith(verb, StringComparison.Ordinal) && (normalizedText.Length == verb.Length || !char.IsLetterOrDigit(normalizedText[verb.Length])))
            {
                return true;
            }
        }

        return false;
    }
}
