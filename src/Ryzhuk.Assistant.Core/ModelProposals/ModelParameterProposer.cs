using System.Globalization;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.ModelProposals;

/// <summary>One proposed value and the fixed lowercase code of the rule that produced it.</summary>
/// <param name="Value">The proposed value.</param>
/// <param name="ReasonCode">Fixed code, see <see cref="ModelParameterProposer"/>.</param>
/// <param name="Advisory">True when the local model profile has no field that can carry this value: it is information for the owner, never written.</param>
public sealed record ProposedField<T>(T Value, string ReasonCode, bool Advisory);

/// <summary>The proposal for one role: quantization and threads are advisory, <see cref="NumCtx"/> is the only carried value.</summary>
public sealed record ModelParameterProposal(
    ProposedField<string> Quantization,
    ProposedField<int> NumCtx,
    ProposedField<int> NumThread);

/// <summary>
/// TASK-021 (RFC-020 §5 AutoSet): a pure, deterministic proposal of local model parameters per role from the hardware profile.
/// No I/O and no clock: the same profile and role always give the same proposal. Nothing here applies anything.
/// <para>
/// Sizes are GiB (2^30 bytes). VRAM is the largest known <c>gpus[].vram_bytes</c>; RAM is <c>ram.physical_bytes</c>. A value the
/// profile reports as UNKNOWN (or that is not a plain unsigned integer) takes the conservative branch with the reason code
/// <c>&lt;field&gt;_unknown</c>.
/// </para>
/// <code>
/// quantization (advisory)   vram unknown -> q4_K_M (vram_unknown) | vram &lt; 8 -> q4_K_M (vram_lt_8gib)
///                           8 &lt;= vram &lt; 16 -> q5_K_M (vram_8_to_16gib) | vram &gt;= 16 -> q8_0 (vram_ge_16gib)
/// num_ctx base per role     planner, coder, reviewer, researcher, memory_curator = 8192; voice_dialogue, tool_operator, governor_advisor = 4096
///   VRAM stage              vram unknown (vram_unknown) or &lt; 8 (vram_lt_8gib) -> min(base, 4096); 8 &lt;= vram &lt; 16 -> base (vram_8_to_16gib);
///                           vram &gt;= 16 -> min(base * 2, 32768) (vram_ge_16gib)
///   RAM stage               ram unknown (ram_unknown) or &lt; 16 -> min(value, 4096) (ram_lt_16gib); its code replaces the VRAM code only when it
///                           actually lowered the value
/// num_thread (advisory)     logical processors known -> clamp(logical / 2, 1, 16): half_of_logical_processors, clamped_to_min_threads
///                           (logical / 2 &lt; 1) or clamped_to_max_threads (logical / 2 &gt; 16); unknown -> 4 (logical_processors_unknown)
/// </code>
/// </summary>
public static class ModelParameterProposer
{
    public const string Q4KM = "q4_K_M";
    public const string Q5KM = "q5_K_M";
    public const string Q80 = "q8_0";

    public const string VramUnknown = "vram_unknown";
    public const string VramLt8Gib = "vram_lt_8gib";
    public const string Vram8To16Gib = "vram_8_to_16gib";
    public const string VramGe16Gib = "vram_ge_16gib";
    public const string RamUnknown = "ram_unknown";
    public const string RamLt16Gib = "ram_lt_16gib";
    public const string HalfOfLogicalProcessors = "half_of_logical_processors";
    public const string ClampedToMinThreads = "clamped_to_min_threads";
    public const string ClampedToMaxThreads = "clamped_to_max_threads";
    public const string LogicalProcessorsUnknown = "logical_processors_unknown";

    private const ulong Gib = 1UL << 30;
    private const int ConservativeContext = 4096;
    private const int MaxContext = 32768;
    private const int MinThreads = 1;
    private const int MaxThreads = 16;
    private const int UnknownThreads = 4;

    /// <summary>All eight roles, in the order of the <see cref="ModelRole"/> contract.</summary>
    public static IReadOnlyList<ModelRole> Roles { get; } = Enum.GetValues<ModelRole>();

    /// <summary>The role named by its wire label (<c>planner</c>, <c>voice_dialogue</c>, ...); exact, lowercase, never a guess.</summary>
    public static bool TryParseRole(string? label, out ModelRole role)
    {
        foreach (var candidate in Roles)
        {
            if (string.Equals(RyzhukJson.EnumLabel(candidate), label, StringComparison.Ordinal))
            {
                role = candidate;
                return true;
            }
        }

        role = default;
        return false;
    }

    public static ModelParameterProposal Propose(HardwareProfile profile, ModelRole role)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var vram = MaxKnownVramBytes(profile);
        var ram = ParseUnsigned(profile.Ram.PhysicalBytes);
        return new ModelParameterProposal(
            Quantization(vram),
            NumCtx(role, vram, ram),
            NumThread(ParseUnsigned(profile.Cpu.LogicalProcessors)));
    }

    private static ProposedField<string> Quantization(ulong? vram) => vram switch
    {
        null => new(Q4KM, VramUnknown, true),
        < 8 * Gib => new(Q4KM, VramLt8Gib, true),
        < 16 * Gib => new(Q5KM, Vram8To16Gib, true),
        _ => new(Q80, VramGe16Gib, true),
    };

    private static ProposedField<int> NumCtx(ModelRole role, ulong? vram, ulong? ram)
    {
        var baseContext = BaseContext(role);
        var (value, reason) = vram switch
        {
            null => (Math.Min(baseContext, ConservativeContext), VramUnknown),
            < 8 * Gib => (Math.Min(baseContext, ConservativeContext), VramLt8Gib),
            < 16 * Gib => (baseContext, Vram8To16Gib),
            _ => (Math.Min(baseContext * 2, MaxContext), VramGe16Gib),
        };

        if ((ram is null || ram < 16 * Gib) && value > ConservativeContext)
        {
            value = ConservativeContext;
            reason = ram is null ? RamUnknown : RamLt16Gib;
        }

        return new ProposedField<int>(value, reason, false);
    }

    private static ProposedField<int> NumThread(ulong? logical)
    {
        if (logical is null)
        {
            return new ProposedField<int>(UnknownThreads, LogicalProcessorsUnknown, true);
        }

        var half = logical.Value / 2;
        return half switch
        {
            < MinThreads => new ProposedField<int>(MinThreads, ClampedToMinThreads, true),
            > MaxThreads => new ProposedField<int>(MaxThreads, ClampedToMaxThreads, true),
            _ => new ProposedField<int>((int)half, HalfOfLogicalProcessors, true),
        };
    }

    private static int BaseContext(ModelRole role) => role switch
    {
        ModelRole.VoiceDialogue or ModelRole.ToolOperator or ModelRole.GovernorAdvisor => 4096,
        _ => 8192,
    };

    private static ulong? MaxKnownVramBytes(HardwareProfile profile)
    {
        ulong? max = null;
        foreach (var gpu in profile.Gpus)
        {
            if (ParseUnsigned(gpu.VramBytes) is { } bytes && (max is null || bytes > max))
            {
                max = bytes;
            }
        }

        return max;
    }

    /// <summary>A plain unsigned integer, or null for UNKNOWN and anything else (never a guess).</summary>
    private static ulong? ParseUnsigned(string value) =>
        ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
}
