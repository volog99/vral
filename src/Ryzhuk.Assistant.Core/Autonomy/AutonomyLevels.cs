using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Autonomy;

/// <summary>One of the four owner-facing autonomy levels and the <see cref="AutonomyMode"/> values it covers.</summary>
public sealed record AutonomyLevelInfo(int Number, string Id, string Label, string Description, IReadOnlyList<AutonomyMode> Modes);

/// <summary>
/// TASK-044a: the four autonomy levels as a READ-ONLY view over <see cref="AutonomyMode"/>. A level is only a label for the mode
/// in force: it grants nothing, the capability policy (<c>PolicyEngine</c>) still decides every action, and the level changes only
/// when the owner changes the mode through PATCH /config. The table below is the single place that maps mode to level; a mode
/// the table does not list (an undefined value) falls back to level 1, never higher (fail closed).
/// </summary>
public static class AutonomyLevels
{
    /// <summary>The levels in ascending order. Every <see cref="AutonomyMode"/> value must be listed by exactly one (a test enforces it).</summary>
    public static IReadOnlyList<AutonomyLevelInfo> All { get; } =
    [
        new(1, "observe", "Osserva", "Osserva e riferisce: non agisce (bloccato, modalità sicura o arresto di emergenza).", [AutonomyMode.Locked, AutonomyMode.SafeMode, AutonomyMode.EmergencyStop]),
        new(2, "controlled", "Ambiente controllato", "Agisce solo in un ambiente isolato (sandbox), senza toccare il resto del PC.", [AutonomyMode.Sandbox]),
        new(3, "approved", "Azioni approvate", "Ogni azione che non sia di sola lettura o iniziativa propria richiede la tua approvazione.", [AutonomyMode.Manual, AutonomyMode.Supervised]),
        new(4, "recurring", "Ricorrente con limiti", "Esegue missioni già approvate dentro il loro perimetro e il loro budget.", [AutonomyMode.Mission]),
    ];

    /// <summary>The level of <paramref name="mode"/>; level 1 for a mode the table does not list.</summary>
    public static AutonomyLevelInfo ForMode(AutonomyMode mode)
    {
        foreach (var level in All)
        {
            if (level.Modes.Contains(mode))
            {
                return level;
            }
        }

        return All[0];
    }

    /// <summary>True only for the emergency stop: level 1 with the "stopped" flag.</summary>
    public static bool IsStopped(AutonomyMode mode) => mode == AutonomyMode.EmergencyStop;
}
