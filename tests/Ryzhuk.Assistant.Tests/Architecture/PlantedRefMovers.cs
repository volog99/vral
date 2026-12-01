#pragma warning disable CA1822, IDE0051, IDE0052, CS0649, CS0169, CS8618
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;

// PERMREAL1F: callers of the ref-moving methods in the shapes a text scan cannot see. They are never run: GitCommitIlRuleTests reads their compiled IL in "planted" mode
// (this namespace only, empty allow list) and must report every type.
namespace Ryzhuk.Assistant.Tests.Architecture.PlantedGit;

internal sealed class PlantedCommitCaller(CodingTaskBranchCommitter committer)
{
    public Task<BranchCommitResult> Run(CodingTaskRecord task, SourceRepositoryResolution source) => committer.CommitAsync(task, [], source, static () => null, CancellationToken.None);
}

internal sealed class PlantedMergeCaller(CodingTaskBranchMerger merger)
{
    public async Task<BranchMergeResult> Run(SourceRepositoryResolution source)
    {
        await Task.Yield();
        return await merger.CompleteAsync("t", "c", "dev", "a", "b", "id", source, static () => null, CancellationToken.None);
    }
}

internal sealed class PlantedLambdaCaller(CodingTaskBranchCommitter committer)
{
    public Func<CodingTaskRecord, SourceRepositoryResolution, Task<BranchCommitResult>> Make() => (task, source) => committer.CommitAsync(task, [], source, static () => null, CancellationToken.None);
}

internal sealed class PlantedCheckedMerge(CodingTaskBranchMerger merger, Ryzhuk.Assistant.Core.Policy.IPermissionCheck permission)
{
    public async Task<BranchMergeResult> Run(SourceRepositoryResolution source) =>
        await merger.CompleteAsync("t", "c", "dev", "a", "b", "id", source, ClosedReason("t"), CancellationToken.None);

    public async Task<BranchMergeResult> Skips(SourceRepositoryResolution source) =>
        await merger.CompleteAsync("t", "c", "dev", "a", "b", "id", source, PlainReason(), CancellationToken.None);

    private Func<string?> ClosedReason(string id) => () => Ryzhuk.Assistant.Core.Policy.GitCommitGate.DeniedCodeOrNull(permission, "git_commit.merge", id);

    private static Func<string?> PlainReason() => static () => null;
}
