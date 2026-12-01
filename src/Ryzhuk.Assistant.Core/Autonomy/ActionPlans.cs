using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.Autonomy;

/// <summary>What a command does beyond its risk class: either flag makes the owner decide, never the assistant (PrivilegedBroker plan T1).</summary>
[Flags]
public enum CommandRiskFlags
{
    None = 0,

    /// <summary>Lowers the machine security (antivirus, firewall, UAC, execution policy, ...).</summary>
    ReducesSecurity = 1,

    /// <summary>Deletes personal data without a backup.</summary>
    DeletesPersonalData = 2,
}

/// <summary>One step of a plan. <paramref name="Taint"/> is the existing Rule of Two taint, reused, not duplicated.</summary>
public sealed record ActionStep(
    string Id,
    string Operation,
    IReadOnlyDictionary<string, string> Args,
    RiskClass Risk,
    CommandRiskFlags Flags,
    StepTaint Taint,
    bool Reversible);

/// <summary>An ordered plan of steps for one subsystem ("broker" or "ui"); <paramref name="Origin"/> says whether its content can be trusted.</summary>
public sealed record ActionPlan(string Id, string Subsystem, IReadOnlyList<ActionStep> Steps, TrustLabel Origin);
