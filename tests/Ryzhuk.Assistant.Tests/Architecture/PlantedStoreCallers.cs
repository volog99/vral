#pragma warning disable CA1822, IDE0051, IDE0052, CS0649, CS0169, CS8618
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Storage;

// PERMREAL1E2: callers of MemoryStore in the shapes the regex rules cannot see. They are never run: MemoryStoreIlRuleTests reads their compiled IL in "planted" mode
// (this namespace only, empty allow list) and must report every type. The production rule skips this namespace, which lives in the test assembly.
namespace Ryzhuk.Assistant.Tests.Architecture.Planted;

internal sealed class PlantedLocalAlias(MemoryStore store)
{
    public void Run(MemoryItem item)
    {
        var alias = store;
        alias.Insert(item);
    }
}

internal sealed class PlantedAwaitedStore
{
    public async Task Run(Task<MemoryStore> pending, MemoryItem item)
    {
        await Task.Yield();
        (await pending).Insert(item);
    }
}

internal sealed partial class PlantedPartial
{
    private readonly MemoryStore _hidden = null!;
}

internal sealed partial class PlantedPartial
{
    public void Run() => _hidden.Invalidate("mem-1", "t", null);
}

internal sealed class PlantedLambda(MemoryStore store)
{
    public Action<MemoryItem> Make() => item => store.Insert(item);
}

internal sealed class PlantedReturnedStore
{
    private static MemoryStore Pick(MemoryStore store, int unused) => store;

    public void Run(MemoryStore store) => Pick(store, 1).TryArchive("mem-1", null, "t", null);
}

internal sealed class PlantedIterator(MemoryStore store)
{
    public IEnumerable<int> Run()
    {
        store.RecordUsage([], "t");
        yield return 1;
    }
}

internal sealed class PlantedMethodGroup(MemoryStore store)
{
    public Action<MemoryItem> Make() => store.Insert;
}

internal sealed class PlantedRead(MemoryStore store)
{
    public object Run() => store.List();
}

internal sealed class PlantedConstructor
{
    public object Run(AssistantDataPaths paths) => new MemoryStore(paths);
}

internal sealed class PlantedUnclassifiedStatic
{
    public string Run() => MemoryStore.Iso(default); // a pure static helper: allowed, so this type must NOT be reported
}

internal sealed class PlantedThroughService(MemoryService service)
{
    public object Run() => service.Status(null!, "c"); // the service is the allowed door: must NOT be reported
}
