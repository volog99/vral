using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Registries;

/// <summary>
/// Il ruolo dell'assistente (<see cref="ModelRole"/>, gli 8 di T-016) non e' lo stesso
/// concetto dell'alias di capacita' di Ryzhuk OS (`model_gateway.CAPABILITY_ALIASES`,
/// RFC-009 §3.4): l'Adapter parla di alias, il registro modelli dell'assistente parla
/// di ruolo. Mappatura deterministica, decisa qui (T-018a2) in assenza di un contratto
/// dedicato che leghi i due lessici: un ruolo -&gt; sempre lo stesso alias, mai a caso.
/// </summary>
public static class ModelRoleAliasMap
{
    public static string AliasFor(ModelRole role) => role switch
    {
        ModelRole.Coder => "coding-strong",
        ModelRole.Reviewer => "independent-review",
        ModelRole.VoiceDialogue => "realtime-voice",
        ModelRole.Researcher => "research-grounded",
        ModelRole.GovernorAdvisor => "reasoning-premium",
        ModelRole.MemoryCurator => "summarization",
        ModelRole.Planner => "balanced-general",
        ModelRole.ToolOperator => "balanced-general",
        _ => "balanced-general",
    };
}
