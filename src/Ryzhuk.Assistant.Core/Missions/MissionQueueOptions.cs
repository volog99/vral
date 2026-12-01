namespace Ryzhuk.Assistant.Core.Missions;

/// <summary>
/// Concorrenza del worker della coda missioni (E-14 — regola come dato, non costante nel
/// motore): <c>RYZHUK_ASSISTANT_MISSION_CONCURRENCY</c>, predefinita 1 (T-019b3 requisito
/// 1). Risolta una sola volta nel punto di composizione DI (E-04,
/// <see cref="DependencyInjection.AddRyzhukAssistantCore"/>), stesso stile di
/// <c>AssistantApiHost.ResolvePort</c>.
/// </summary>
public sealed record MissionQueueOptions
{
    public required int Concurrency { get; init; }

    public static MissionQueueOptions Resolve()
    {
        var raw = Environment.GetEnvironmentVariable("RYZHUK_ASSISTANT_MISSION_CONCURRENCY");
        var concurrency = int.TryParse(raw, out var parsed) && parsed > 0 ? parsed : 1;
        return new MissionQueueOptions { Concurrency = concurrency };
    }
}
