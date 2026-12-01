using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.SelfImprovement;

/// <summary>
/// The hashes the owner's promotion and rollback approvals (TASK-018) are bound to. Lowercase hex SHA-256 over length-framed UTF-8
/// parts behind a domain string, so no two different part lists can give the same input and the two hashes (and the coding-task
/// ones) can never be exchanged.
/// </summary>
public static class ExperimentHashing
{
    private const string PromoteDomain = "rz.experiment.promote.v1";
    private const string RollbackDomain = "rz.experiment.rollback.v1";

    /// <summary>
    /// The promotion: experiment, the candidate commit being merged, the SHA-256 of the verdict the owner saw (<see cref="VerdictSha256"/>),
    /// the target branch, the commit it pointed to and the merged tree id.
    /// </summary>
    public static string PromoteHash(string experimentId, string candidateCommit, string verdictSha256, string target, string targetSha, string treeId) =>
        Hash(PromoteDomain, experimentId, candidateCommit, verdictSha256, target, targetSha, treeId);

    /// <summary>The rollback: experiment, the promoted merge commit, the target branch, the head it is reverted on and the revert tree id.</summary>
    public static string RollbackHash(string experimentId, string promotedCommit, string target, string headSha, string treeId) =>
        Hash(RollbackDomain, experimentId, promotedCommit, target, headSha, treeId);

    /// <summary>The SHA-256 of the canonical (store) JSON form of a verdict: any change to it changes the approval hash.</summary>
    public static string VerdictSha256(ExperimentVerdict verdict)
    {
        ArgumentNullException.ThrowIfNull(verdict);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(verdict, RyzhukJson.Options))));
    }

    private static string Hash(string domain, params string[] parts)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, domain);
        foreach (var part in parts)
        {
            ArgumentException.ThrowIfNullOrEmpty(part);
            Append(hash, part);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static void Append(IncrementalHash hash, string text)
    {
        // Strict encoding: an unpaired surrogate throws instead of being replaced (two different texts could collide).
        var bytes = new UTF8Encoding(false, throwOnInvalidBytes: true).GetBytes(text);
        Span<byte> length = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(length, bytes.Length);
        hash.AppendData(length);
        hash.AppendData(bytes);
    }
}
