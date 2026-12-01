using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>Outcome of <see cref="CodingTaskPatchReader.Read"/>: the verified patch bytes, or one error code.</summary>
public sealed record CodingTaskPatchReadResult(byte[]? Bytes, string? ErrorCode);

/// <summary>
/// Read-only access to the patch of a coding task for the owner's review (TASK-003c spec §6). The patch is untrusted agent
/// output: it is only ever returned as bytes (the HTTP layer serves it as <c>text/plain</c>, never interpreted), and only
/// after it has been re-hashed against the SHA-256 recorded when it was collected, so a file swapped on disk is never shown.
/// </summary>
public static class CodingTaskPatchReader
{
    public const string PatchNotReady = "patch_not_ready";

    private const string PatchFileName = "result.patch";

    /// <summary>True for the statuses in which a verified patch exists on disk (Quarantined, PromotionPending, Adopted).</summary>
    public static bool IsReadableStatus(CodingTaskStatus status) =>
        status is CodingTaskStatus.Quarantined or CodingTaskStatus.PromotionPending or CodingTaskStatus.Adopted;

    /// <summary>
    /// Codes: <c>patch_not_ready</c> (wrong status), <c>patch_missing</c> (no file, a link, or a size outside the task's
    /// limit), <c>patch_tampered</c> (the SHA-256 differs from the recorded one). Links are never followed; I/O errors
    /// count as a missing patch.
    /// </summary>
    public static CodingTaskPatchReadResult Read(CodingTaskRecord task, CodingTaskPaths paths)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(paths);

        if (!IsReadableStatus(task.Status))
        {
            return new CodingTaskPatchReadResult(null, PatchNotReady);
        }

        if (task.PatchSha256 is null)
        {
            return new CodingTaskPatchReadResult(null, CodingTaskErrors.PatchMissing);
        }

        try
        {
            // Adopted tasks keep only the quarantine copy (the task root is deleted on adoption).
            var directory = task.Status == CodingTaskStatus.Adopted ? paths.QuarantineDir(task.Id) : paths.TaskRoot(task.Id);
            var path = Path.Combine(directory, PatchFileName);

            // The ancestors below the anchor (the data directory for the quarantine, the work directory for the clones) must
            // not be links either, or a swapped parent would redirect the whole subtree. IsReparsePoint is true for a missing
            // path, so a missing patch is refused too.
            // The walk starts below the anchor, so for the clones the anchor itself is verified through the real path of the root.
            var adopted = task.Status == CodingTaskStatus.Adopted;
            var anchor = adopted ? paths.DataDirectory : paths.WorkDirectory;
            if ((!adopted && !paths.IsRootLinkFree())
                || LocalPathGuard.HasLinkedAncestor(anchor, Path.GetFullPath(path))
                || LocalPathGuard.IsReparsePoint(directory)
                || LocalPathGuard.IsReparsePoint(path))
            {
                return new CodingTaskPatchReadResult(null, CodingTaskErrors.PatchMissing);
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length <= 0 || stream.Length > task.Limits.MaxPatchBytes)
            {
                return new CodingTaskPatchReadResult(null, CodingTaskErrors.PatchMissing);
            }

            var buffer = new byte[stream.Length];
            stream.ReadExactly(buffer);

            var actual = Convert.ToHexStringLower(SHA256.HashData(buffer));
            return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(actual), Encoding.UTF8.GetBytes(task.PatchSha256))
                ? new CodingTaskPatchReadResult(buffer, null)
                : new CodingTaskPatchReadResult(null, CodingTaskErrors.PatchTampered);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new CodingTaskPatchReadResult(null, CodingTaskErrors.PatchMissing);
        }
    }
}
