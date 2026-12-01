namespace Ryzhuk.Assistant.Core.Recovery;

/// <summary>The startup decision of TASK-032b as a pure function: which reasons (if any) put this run in safe mode.</summary>
public static class RecoveryPolicy
{
    public static IReadOnlyList<RecoveryReason> Decide(bool forcedByOwner, int consecutiveUncleanStarts, int crashThreshold, bool configInvalid)
    {
        var reasons = new List<RecoveryReason>(3);
        if (forcedByOwner)
        {
            reasons.Add(RecoveryReason.ForcedByOwner);
        }

        if (consecutiveUncleanStarts >= crashThreshold)
        {
            reasons.Add(RecoveryReason.RepeatedCrash);
        }

        if (configInvalid)
        {
            reasons.Add(RecoveryReason.InvalidConfig);
        }

        return reasons;
    }
}
