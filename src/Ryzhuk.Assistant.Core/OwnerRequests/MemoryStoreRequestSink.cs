using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Memory;

namespace Ryzhuk.Assistant.Core.OwnerRequests;

/// <summary>
/// Production <see cref="IRequestMemorySink"/>: one <c>decision</c> item in the working memory (the source carries the untrusted tag).
/// PERMREAL1E: the write goes through <see cref="MemoryService"/> (memory_write check, self-initiative origin); a denied write stores nothing,
/// is audited by the check and does not throw, so the resolved request is never undone by a switched-off permission. The service is resolved on
/// first use (like <c>DeferredPermissionPolicy</c>: no construction cycle); a composition that has no <see cref="MemoryService"/> writes nothing (fail closed).
/// </summary>
public sealed class MemoryStoreRequestSink(IServiceProvider services) : IRequestMemorySink
{
    private readonly Lazy<MemoryService?> _memory = new(services.GetService<MemoryService>, LazyThreadSafetyMode.ExecutionAndPublication);

    public void RecordDecision(string text, string reason, string source) => _memory.Value?.RecordDecisionFromSink(text, reason, source);
}
