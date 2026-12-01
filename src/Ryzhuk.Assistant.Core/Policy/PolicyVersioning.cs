using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Snapshots;

namespace Ryzhuk.Assistant.Core.Policy;

/// <summary>Ids of the three live policy rules (GET /policies, TASK-016) and of the entries of a policy version diff.</summary>
public static class PolicyRuleIds
{
    public const string ConfirmIrreversibleExternal = "confirm_irreversible_external";

    public const string AsrMinConfidence = "asr_min_confidence";

    public const string AutonomyMode = "autonomy_mode";
}

/// <summary>Stable values of <see cref="PolicyVersionDto.Source"/>: which path applied the change.</summary>
public static class PolicyVersionSources
{
    public const string PolicyPatch = "policy_patch";

    public const string ConfigPatch = "config_patch";

    public const string Approval = "approval";

    public const string SnapshotRestore = "snapshot_restore";

    public const string Resume = "resume";

    /// <summary>A config patch that enters emergency_stop (the only way in).</summary>
    public const string EmergencyStop = "emergency_stop";

    public const string Rollback = "rollback";
}

/// <summary>
/// The policy version could not be persisted together with the configuration change (TASK-028, fail closed): the
/// configuration was NOT changed. Mapped to <c>500 policy_version_write_failed</c> by the API.
/// </summary>
public sealed class PolicyVersionWriteException(Exception inner)
    : Exception("policy version could not be written; the configuration was not changed", inner)
{
    public const string ErrorCode = "policy_version_write_failed";
}

/// <summary>A policy version ready to be inserted (the store assigns <c>version</c> and prunes).</summary>
public sealed record PolicyVersionWrite(
    string Source,
    string Origin,
    string CorrelationId,
    string? ApprovalId,
    int? RolledBackFrom,
    string PreviousJson,
    string CurrentJson,
    string DiffJson,
    string Sha256,
    IReadOnlyList<string> ChangedIds);

/// <summary>A stored policy version row.</summary>
public sealed record PolicyVersionRecord(
    int Version,
    string CreatedAt,
    string Source,
    string Origin,
    string CorrelationId,
    string? ApprovalId,
    int? RolledBackFrom,
    string PreviousJson,
    string CurrentJson,
    string DiffJson,
    string Sha256)
{
    public PolicyVersionDto ToDto() => new()
    {
        Version = Version,
        CreatedAt = CreatedAt,
        Source = Source,
        Origin = Origin,
        CorrelationId = CorrelationId,
        ApprovalId = ApprovalId,
        RolledBackFrom = RolledBackFrom,
        Previous = JsonSerializer.Deserialize<PolicyValuesDto>(PreviousJson, RyzhukJson.Options)!,
        Current = JsonSerializer.Deserialize<PolicyValuesDto>(CurrentJson, RyzhukJson.Options)!,
        Diff = JsonSerializer.Deserialize<List<PolicyDiffEntryDto>>(DiffJson, RyzhukJson.Options)!,
        Sha256 = Sha256,
    };
}

/// <summary>Extraction and diff of the three policy values of a configuration (TASK-028). Pure functions.</summary>
public static class PolicyVersioning
{
    public static PolicyValuesDto Extract(ConfigDto config) => new()
    {
        ConfirmIrreversibleExternal = config.Authority.ConfirmIrreversibleExternal,
        AsrMinConfidence = config.Authority.AsrMinConfidence,
        AutonomyMode = RyzhukJson.EnumLabel(config.AutonomyMode),
    };

    public static IReadOnlyList<PolicyDiffEntryDto> Diff(PolicyValuesDto previous, PolicyValuesDto current)
    {
        var diff = new List<PolicyDiffEntryDto>(3);
        if (previous.ConfirmIrreversibleExternal != current.ConfirmIrreversibleExternal)
        {
            diff.Add(Entry(PolicyRuleIds.ConfirmIrreversibleExternal, previous.ConfirmIrreversibleExternal, current.ConfirmIrreversibleExternal));
        }

        if (previous.AsrMinConfidence != current.AsrMinConfidence)
        {
            diff.Add(Entry(PolicyRuleIds.AsrMinConfidence, previous.AsrMinConfidence, current.AsrMinConfidence));
        }

        if (!string.Equals(previous.AutonomyMode, current.AutonomyMode, StringComparison.Ordinal))
        {
            diff.Add(Entry(PolicyRuleIds.AutonomyMode, previous.AutonomyMode, current.AutonomyMode));
        }

        return diff;
    }

    /// <summary>Null when the effective stored policy values are identical (no version to create).</summary>
    public static PolicyVersionWrite? TryBuild(
        ConfigDto previous,
        ConfigDto next,
        string source,
        ActionOrigin origin,
        string correlationId,
        string? approvalId = null,
        int? rolledBackFrom = null)
    {
        var previousValues = Extract(previous);
        var currentValues = Extract(next);
        var diff = Diff(previousValues, currentValues);
        if (diff.Count == 0)
        {
            return null;
        }

        var currentJson = CanonicalJson.Serialize(currentValues);
        return new PolicyVersionWrite(
            source,
            RyzhukJson.EnumLabel(origin.Type),
            correlationId,
            approvalId,
            rolledBackFrom,
            CanonicalJson.Serialize(previousValues),
            currentJson,
            JsonSerializer.Serialize(diff, RyzhukJson.Options),
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(currentJson))),
            diff.Select(entry => entry.Id).ToList());
    }

    /// <summary>The patch that brings <paramref name="current"/> to <paramref name="target"/>: only the fields that differ; null when none.</summary>
    public static ConfigPatch? BuildRollbackPatch(PolicyValuesDto current, PolicyValuesDto target)
    {
        var diff = Diff(current, target);
        if (diff.Count == 0)
        {
            return null;
        }

        return new ConfigPatch
        {
            ConfirmIrreversibleExternal = diff.Any(e => e.Id == PolicyRuleIds.ConfirmIrreversibleExternal) ? target.ConfirmIrreversibleExternal : null,
            AsrMinConfidence = diff.Any(e => e.Id == PolicyRuleIds.AsrMinConfidence) ? target.AsrMinConfidence : null,
            AutonomyMode = diff.Any(e => e.Id == PolicyRuleIds.AutonomyMode)
                ? JsonSerializer.Deserialize<AutonomyMode>(JsonSerializer.Serialize(target.AutonomyMode), RyzhukJson.Options)
                : null,
        };
    }

    private static PolicyDiffEntryDto Entry<T>(string id, T from, T to) => new()
    {
        Id = id,
        From = JsonSerializer.SerializeToElement(from),
        To = JsonSerializer.SerializeToElement(to),
    };
}
