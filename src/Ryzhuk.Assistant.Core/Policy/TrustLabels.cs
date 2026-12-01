namespace Ryzhuk.Assistant.Core.Policy;

/// <summary>Trust label of a tool argument: where its value came from (SEC1 Rule of Two).</summary>
public enum TrustLabel
{
    /// <summary>Value authored by the owner or produced by trusted code.</summary>
    Trusted,

    /// <summary>Value derived from web pages, files, tool output, model text or other peers.</summary>
    Untrusted,
}

/// <summary>
/// Label attached to one named argument of a step. Carries only the argument NAME and its
/// label, never the value: the policy engine must not see (or echo) argument content.
/// </summary>
public sealed record LabeledArgument(string Name, TrustLabel Label);

/// <summary>
/// Taint of a step as declared by the caller: the three legs of the "lethal trifecta"
/// (Rule of Two). Combined with request origin/arguments inside <see cref="PolicyEngine"/>.
/// </summary>
[Flags]
public enum StepTaint
{
    None = 0,

    /// <summary>The step reads or carries private data (A).</summary>
    PrivateData = 1,

    /// <summary>The step consumes untrusted input (B).</summary>
    UntrustedInput = 2,

    /// <summary>The step communicates externally or changes external state (C).</summary>
    ExternalEffect = 4,
}
