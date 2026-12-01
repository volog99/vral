using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// The two hashes the owner's approvals are bound to (TASK-003c spec §3.7, §4.8, §8 #20/#23).
/// Both are lowercase hex SHA-256 and are never empty.
/// </summary>
public static class CodingTaskHashing
{
    private const string PromotionDomain = "rz.coding_task.promotion.v1";
    private const string MergeDomain = "rz.coding_task.merge.v1";

    /// <summary>
    /// Hash of everything the owner approves for a run: SHA-256 over the UTF-8 bytes of a canonical JSON
    /// document with a FIXED property order, compact, ASCII-escaped:
    /// <c>{"v":1,"prompt":…,"repositoryId":…,"baseSha":…,"provider":"claude_code","limits":{"timeoutTicks":…,
    /// "maxTurns":…,"maxBudgetUsd":"2"|null,"maxPatchBytes":…,"maxFilesChanged":…,"allowBuildTest":false}}</c>.
    /// The prompt is hashed exactly as given (no line-ending or whitespace normalization). Numbers are integers
    /// or invariant-culture strings (the budget decimal is normalized, so <c>2m</c> and <c>2.00m</c> agree), so the
    /// digest does not depend on the current culture.
    /// <para>
    /// TASK-008: when the task has a path scope the document gains, after <c>limits</c>, <c>"allowedPaths":[…]|null</c> and
    /// <c>"forbiddenPaths":[…]|null</c> (entries and order as given). A task without any list hashes exactly as before, so
    /// tasks created before TASK-008 keep their approved hash.
    /// </para>
    /// <para>
    /// TASK-009: when the task has required checks the document gains, last, <c>"requiredChecks":[…]</c> (ids and order as given).
    /// Null means "not set" and adds nothing (tasks created before TASK-009 keep their approved hash); an empty list is written
    /// as <c>[]</c> and so hashes differently from null.
    /// </para>
    /// <para>
    /// TASK-012: when the task is linked to a WorkOrder the document gains, after <c>requiredChecks</c>, <c>"workOrderId":"…"</c>.
    /// Null means "not linked" and adds nothing (older tasks keep their approved hash); any value hashes differently from null.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">An empty prompt, repository or base SHA, or text with an unpaired UTF-16 surrogate.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An unknown provider or a non-positive limit.</exception>
    public static string RunHash(
        string prompt,
        string repositoryId,
        string baseSha,
        CodingAgentProvider provider,
        CodingTaskLimits limits,
        IReadOnlyList<string>? allowedPaths = null,
        IReadOnlyList<string>? forbiddenPaths = null,
        IReadOnlyList<string>? requiredChecks = null,
        string? workOrderId = null)
    {
        RequireText(prompt, nameof(prompt));
        RequireText(repositoryId, nameof(repositoryId));
        RequireText(baseSha, nameof(baseSha));
        ArgumentNullException.ThrowIfNull(limits);
        ValidateLimits(limits);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("v", 1);
            writer.WriteString("prompt", prompt);
            writer.WriteString("repositoryId", repositoryId);
            writer.WriteString("baseSha", baseSha);
            writer.WriteString("provider", ProviderName(provider));
            writer.WriteStartObject("limits");
            writer.WriteNumber("timeoutTicks", limits.Timeout.Ticks);
            writer.WriteNumber("maxTurns", limits.MaxTurns);
            if (limits.MaxBudgetUsd is { } budget)
            {
                writer.WriteString("maxBudgetUsd", NormalizeDecimal(budget));
            }
            else
            {
                writer.WriteNull("maxBudgetUsd");
            }

            writer.WriteNumber("maxPatchBytes", limits.MaxPatchBytes);
            writer.WriteNumber("maxFilesChanged", limits.MaxFilesChanged);
            writer.WriteBoolean("allowBuildTest", limits.AllowBuildTest);
            writer.WriteEndObject();
            if (allowedPaths is not null || forbiddenPaths is not null)
            {
                WritePathList(writer, "allowedPaths", allowedPaths);
                WritePathList(writer, "forbiddenPaths", forbiddenPaths);
            }

            if (requiredChecks is not null)
            {
                WritePathList(writer, "requiredChecks", requiredChecks);
            }

            if (workOrderId is not null)
            {
                RequireText(workOrderId, nameof(workOrderId));
                writer.WriteString("workOrderId", workOrderId);
            }

            writer.WriteEndObject();
        }

        return Convert.ToHexStringLower(SHA256.HashData(stream.GetBuffer().AsSpan(0, (int)stream.Length)));
    }

    private static void WritePathList(Utf8JsonWriter writer, string name, IReadOnlyList<string>? paths)
    {
        if (paths is null)
        {
            writer.WriteNull(name);
            return;
        }

        writer.WriteStartArray(name);
        foreach (var path in paths)
        {
            RequireText(path, nameof(paths));
            writer.WriteStringValue(path);
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// Hash of what the owner approves for promotion: SHA-256 over a domain tag, the exact patch bytes, the
    /// write-tree id and the base SHA, each part prefixed by its 8-byte little-endian length (UTF-8 for text).
    /// This is the spec's SHA-256(patch ‖ writeTreeId ‖ baseSha) with explicit framing, so no byte can migrate
    /// between adjacent parts without changing the digest.
    /// </summary>
    /// <exception cref="ArgumentException">An empty patch, write-tree id or base SHA, or text with an unpaired UTF-16 surrogate.</exception>
    public static string PromotionHash(ReadOnlySpan<byte> patch, string writeTreeId, string baseSha)
    {
        if (patch.IsEmpty)
        {
            throw new ArgumentException("An empty patch cannot be promoted.", nameof(patch));
        }

        RequireText(writeTreeId, nameof(writeTreeId));
        RequireText(baseSha, nameof(baseSha));

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendFramed(hash, Encoding.UTF8.GetBytes(PromotionDomain));
        AppendFramed(hash, patch);
        AppendFramed(hash, Encoding.UTF8.GetBytes(writeTreeId));
        AppendFramed(hash, Encoding.UTF8.GetBytes(baseSha));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>
    /// TASK-011b: hash of what the owner approves for a local merge: SHA-256 over a domain tag (so it can never equal a promotion
    /// or run hash), the task id, the commit being merged, the target branch name, the commit the target pointed to and the
    /// merged tree id, each part framed like <see cref="PromotionHash"/>.
    /// </summary>
    /// <exception cref="ArgumentException">An empty part, or text with an unpaired UTF-16 surrogate.</exception>
    public static string MergeHash(string taskId, string commitSha, string targetBranch, string targetSha, string treeId)
    {
        RequireText(taskId, nameof(taskId));
        RequireText(commitSha, nameof(commitSha));
        RequireText(targetBranch, nameof(targetBranch));
        RequireText(targetSha, nameof(targetSha));
        RequireText(treeId, nameof(treeId));

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendFramed(hash, Encoding.UTF8.GetBytes(MergeDomain));
        AppendFramed(hash, Encoding.UTF8.GetBytes(taskId));
        AppendFramed(hash, Encoding.UTF8.GetBytes(commitSha));
        AppendFramed(hash, Encoding.UTF8.GetBytes(targetBranch));
        AppendFramed(hash, Encoding.UTF8.GetBytes(targetSha));
        AppendFramed(hash, Encoding.UTF8.GetBytes(treeId));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>
    /// Non-empty and well-formed UTF-16. A lone surrogate would be encoded as U+FFFD (or make the JSON writer throw a
    /// writer-specific exception), so two different inputs could collide: refuse it with a defined exception type.
    /// </summary>
    private static void RequireText(string? value, string paramName)
    {
        ArgumentException.ThrowIfNullOrEmpty(value, paramName);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(c))
            {
                throw new ArgumentException("Text contains an unpaired UTF-16 surrogate.", paramName);
            }
        }
    }

    private static void AppendFramed(IncrementalHash hash, ReadOnlySpan<byte> part)
    {
        Span<byte> length = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(length, part.Length);
        hash.AppendData(length);
        hash.AppendData(part);
    }

    // Explicit names (not Enum.ToString()) so renaming an enum member can never silently change approved hashes.
    internal static string ProviderName(CodingAgentProvider provider) => provider switch
    {
        CodingAgentProvider.ClaudeCode => "claude_code",
        CodingAgentProvider.OpenAiCodex => "openai_codex",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unknown coding agent provider."),
    };

    private static string NormalizeDecimal(decimal value) =>
        value.ToString("0.############################", CultureInfo.InvariantCulture);

    private static void ValidateLimits(CodingTaskLimits limits)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(limits.Timeout, TimeSpan.Zero, nameof(limits));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(limits.MaxTurns, 0, nameof(limits));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(limits.MaxPatchBytes, 0, nameof(limits));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(limits.MaxFilesChanged, 0, nameof(limits));
        if (limits.MaxBudgetUsd is <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), "MaxBudgetUsd must be positive when set.");
        }
    }
}
