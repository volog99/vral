namespace Ryzhuk.Assistant.Core.Recovery;

/// <summary>Why the host starts in recovery safe mode (TASK-032b). Any single reason is enough.</summary>
public enum RecoveryReason
{
    /// <summary>The owner asked for it: <c>serve --safe-mode</c> or RYZHUK_ASSISTANT_SAFE_MODE=1.</summary>
    ForcedByOwner,

    /// <summary>The previous runs did not shut down cleanly, at least <see cref="RecoveryOptions.CrashThreshold"/> times in a row.</summary>
    RepeatedCrash,

    /// <summary>The stored configuration could not be read or failed validation.</summary>
    InvalidConfig,
}

/// <summary>Stable wire labels of <see cref="RecoveryReason"/> (audit, status DTO, health check). Never free text.</summary>
public static class RecoveryReasons
{
    public static string Label(RecoveryReason reason) => reason switch
    {
        RecoveryReason.ForcedByOwner => "forced_by_owner",
        RecoveryReason.RepeatedCrash => "repeated_crash",
        RecoveryReason.InvalidConfig => "invalid_config",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "unknown recovery reason"),
    };

    public static IReadOnlyList<string> Labels(IEnumerable<RecoveryReason> reasons) => [.. reasons.Select(Label)];
}
