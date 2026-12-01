namespace Ryzhuk.Assistant.Core.Recovery;

/// <summary>Settings of the recovery controller (TASK-032b). The defaults are the production values.</summary>
public sealed record RecoveryOptions
{
    /// <summary>Environment variable that forces recovery safe mode when it is "1" or "true".</summary>
    public const string SafeModeEnvironmentVariable = "RYZHUK_ASSISTANT_SAFE_MODE";

    /// <summary>Command-line switch of <c>serve</c> that forces recovery safe mode.</summary>
    public const string SafeModeArgument = "--safe-mode";

    /// <summary>Consecutive unclean starts that trigger <see cref="RecoveryReason.RepeatedCrash"/>.</summary>
    public const int DefaultCrashThreshold = 2;

    /// <summary>How long the host must keep running to be considered healthy.</summary>
    public static readonly TimeSpan DefaultHealthyAfter = TimeSpan.FromMinutes(5);

    public bool ForceSafeMode { get; init; }

    public int CrashThreshold { get; init; } = DefaultCrashThreshold;

    public TimeSpan HealthyAfter { get; init; } = DefaultHealthyAfter;

    /// <summary>Pure resolution (testable): the switch among the arguments or the environment variable force safe mode.</summary>
    public static RecoveryOptions Resolve(IEnumerable<string> args, Func<string, string?> getEnvironmentVariable)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);
        var fromArgument = args.Any(a => string.Equals(a, SafeModeArgument, StringComparison.OrdinalIgnoreCase));
        var variable = getEnvironmentVariable(SafeModeEnvironmentVariable)?.Trim();
        var fromEnvironment = variable is "1" || string.Equals(variable, "true", StringComparison.OrdinalIgnoreCase);
        return new RecoveryOptions { ForceSafeMode = fromArgument || fromEnvironment };
    }

    public static RecoveryOptions FromEnvironment(IEnumerable<string>? args = null) =>
        Resolve(args ?? [], Environment.GetEnvironmentVariable);
}
