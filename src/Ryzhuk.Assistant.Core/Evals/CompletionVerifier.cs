using System.Collections.Frozen;

namespace Ryzhuk.Assistant.Core.Evals;

/// <summary>One piece of proof that a step or result is really done. <c>Ref</c> is an id (run, mission, report), never content.</summary>
public sealed record CompletionEvidence(string Kind, bool Passed, string Ref);

/// <summary>The verdict of <see cref="CompletionVerifier.Verify"/>. <c>Reason</c> is a fixed code, never text taken from the evidence.</summary>
public sealed record CompletionDecision(bool Allowed, string Reason);

/// <summary>
/// QA1c (IMPROVEMENTS A6): a step or result counts as done or accepted only with a passing check. One pure, deterministic helper shared by
/// the executor verdicts and the mission-linked goal activities. Fails closed on null, empty, unknown, failed, oversized or odd input and
/// never throws; the reason is one of a few fixed codes and never echoes a <c>Ref</c>.
/// </summary>
public static class CompletionVerifier
{
    public const string ExecutionCompleted = "execution_completed";
    public const string MissionCompleted = "mission_completed";
    public const string TestsPassed = "tests_passed";
    public const string OwnerConfirmed = "owner_confirmed";

    public const int MaxRefLength = 200;
    public const int MaxItems = 50;

    /// <summary>The kinds both call sites accept (ordinal, case-sensitive).</summary>
    public static readonly IReadOnlySet<string> ProductionKinds =
        new[] { ExecutionCompleted, MissionCompleted, TestsPassed, OwnerConfirmed }.ToFrozenSet(StringComparer.Ordinal);

    public static CompletionDecision Verify(IReadOnlyList<CompletionEvidence>? evidence, IReadOnlySet<string>? acceptedKinds)
    {
        try
        {
            if (evidence is null || evidence.Count == 0)
            {
                return Deny("no_evidence");
            }

            if (evidence.Count > MaxItems)
            {
                return Deny("too_many");
            }

            if (acceptedKinds is null || acceptedKinds.Count == 0)
            {
                return Deny("unknown_kind");
            }

            var hasRef = false;
            var allPassed = true;
            foreach (var item in evidence)
            {
                if (item?.Kind is not { } kind || !acceptedKinds.Contains(kind))
                {
                    return Deny("unknown_kind");
                }

                allPassed &= item.Passed;
                hasRef |= IsUsableRef(item.Ref);
            }

            if (!allPassed)
            {
                return Deny("check_failed");
            }

            return hasRef ? new CompletionDecision(true, "ok") : Deny("no_ref");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A hostile collection that throws while being read is a refusal, not a crash and never an allow.
            return Deny("no_evidence");
        }
    }

    private static CompletionDecision Deny(string reason) => new(false, reason);

    private static bool IsUsableRef(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference) || reference.Length > MaxRefLength)
        {
            return false;
        }

        foreach (var c in reference)
        {
            if (char.IsControl(c))
            {
                return false;
            }
        }

        return true;
    }
}
