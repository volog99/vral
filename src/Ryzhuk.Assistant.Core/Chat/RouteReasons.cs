namespace Ryzhuk.Assistant.Core.Chat;

/// <summary>
/// FEATS4a: the closed set of reason labels the routers give (<see cref="ModelRouter"/>, <see cref="TaskRouter"/>). A label is a constant,
/// never text taken from a request; the chat_turn span stores a reason only when it is exactly one of <see cref="All"/>.
/// </summary>
public static class RouteReasons
{
    public const string NotOwner = "origine non del titolare";
    public const string StrongNotConfigured = "modello forte non configurato";
    public const string OwnerAskedLocal = "il titolare ha chiesto il modello locale";
    public const string OwnerAskedStrong = "il titolare ha chiesto il modello forte";
    public const string LongQuestion = "domanda lunga";
    public const string HardKeyword = "parola chiave di una domanda difficile";
    public const string SimpleQuestion = "domanda semplice";
    public const string ReviewRequest = "richiesta di revisione";
    public const string ResearchRequest = "richiesta di ricerca";
    public const string PlanningRequest = "richiesta di pianificazione";
    public const string CodeRequest = "richiesta di codice";
    public const string LongWriting = "testo lungo da scrivere";
    public const string WritingRequest = "richiesta di scrittura";
    public const string SimpleRequest = "richiesta semplice";

    public static IReadOnlyList<string> All { get; } =
    [
        NotOwner, StrongNotConfigured, OwnerAskedLocal, OwnerAskedStrong, LongQuestion, HardKeyword, SimpleQuestion,
        ReviewRequest, ResearchRequest, PlanningRequest, CodeRequest, LongWriting, WritingRequest, SimpleRequest,
    ];
}
