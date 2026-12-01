using System.Reflection;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Memory;

namespace Ryzhuk.Assistant.Tests.Architecture;

/// <summary>PERMREAL1D: <c>memory_read</c> is enforced in <see cref="MemoryService"/>. Fails on a call of a <see cref="MemoryStore"/> read method outside MemoryService.cs and a closed, justified list; works on the type (declared variable, field, parameter or service lookup), never on argument names (PERMREAL1C).</summary>
public sealed class MemoryReadSourceRuleTests
{
    private static readonly string[] StoreReads = MemoryStoreMethodClassification.Reads;

    /// <summary>Methods that change the store (memory_write and memory_delete, PERMREAL1E); one classification shared with the write and IL rules.</summary>
    private static readonly string[] StoreWrites = MemoryStoreMethodClassification.Writes;

    private const string Service = "src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs";

    /// <summary>Sites that read the store themselves and ask <c>memory_read</c> first (the file must name MemoryReadGate).</summary>
    private static readonly string[] CheckedSites = ["src/Ryzhuk.Assistant.Api/Endpoints/MemoryHygieneEndpoints.cs", "src/Ryzhuk.Assistant.Core/Explain/ChatTurnExplainer.cs"];

    /// <summary>
    /// Internal readers that never return memory text: the ranker's embedding cache (vectors only), retention maintenance (counts only) and the
    /// FEATM1A conflict detector (its records hold ids and a closed verdict; the text goes only to the local model, and MemoryService.StartConflictCheck asks memory_read before starting it).
    /// </summary>
    private static readonly string[] InternalReaders = ["src/Ryzhuk.Assistant.Core/Memory/MemoryRanker.cs", "src/Ryzhuk.Assistant.Core/Retention/RetentionCenter.cs", "src/Ryzhuk.Assistant.Core/Memory/MemoryConflictDetector.cs"];

    private static readonly Regex ReadMethodNames = new("(?:" + string.Join('|', StoreReads) + ")", RegexOptions.CultureInvariant);

    private static string RepoRoot()
    {
        var root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        while (root is not null && !File.Exists(Path.Combine(root, "Ryzhuk.Assistant.sln")))
        {
            root = Path.GetDirectoryName(root);
        }

        return root ?? throw new InvalidOperationException("Ryzhuk.Assistant.sln not found above " + AppContext.BaseDirectory);
    }

    private static string Code(string root, string rel) => ProcessStartSourceRuleTests.StripComments(File.ReadAllText(Path.Combine(root, rel)));

    /// <summary>True when <paramref name="code"/> (comments removed) calls a read method on something typed MemoryStore.</summary>
    internal static bool CallsStoreRead(string code)
    {
        var names = Regex.Matches(code, @"\bMemoryStore\??\s+(\w+)|\b(?:var|\w+)\s+(\w+)\s*=\s*[^;]*\bMemoryStore\s*>", RegexOptions.CultureInvariant).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        return Regex.IsMatch(code, @"\bMemoryStore\s*>\s*\(\s*\)\s*\.\s*" + ReadMethodNames + @"\s*\(", RegexOptions.CultureInvariant)
            || names.Any(n => Regex.IsMatch(code, @"\b" + Regex.Escape(n) + @"\s*\??\s*\.\s*" + ReadMethodNames + @"\s*\(", RegexOptions.CultureInvariant));
    }

    private static string[] Violations(string root, IReadOnlyCollection<string> allowed, out int scanned)
    {
        var rels = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(r => !r.Contains("/bin/", StringComparison.Ordinal) && !r.Contains("/obj/", StringComparison.Ordinal)).ToList();
        scanned = rels.Count;
        return [.. rels.Where(r => !allowed.Contains(r, StringComparer.Ordinal) && CallsStoreRead(Code(root, r))).Order(StringComparer.Ordinal)];
    }

    [Fact]
    public void Memory_store_reads_only_from_memory_service_or_allowed_list()
    {
        var root = RepoRoot();
        var violations = Violations(root, [Service, "src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs", .. CheckedSites, .. InternalReaders], out var scanned);

        Assert.True(scanned > 100, $"The scan saw only {scanned} files: it is probably not looking at src/.");
        Assert.True(violations.Length == 0, "MemoryStore read outside MemoryService (the memory_read check) and the allowed list: " + string.Join(", ", violations));
        Assert.All(CheckedSites.Concat(InternalReaders), rel => Assert.True(CallsStoreRead(Code(root, rel)), "Allowlist entry no longer reads the store, remove it: " + rel));
        Assert.All(CheckedSites, rel => Assert.Contains("MemoryReadGate", Code(root, rel), StringComparison.Ordinal));
    }

    [Fact]
    public void Every_public_store_method_is_classified_as_read_or_write()
    {
        var methods = typeof(MemoryStore).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && (m.IsPublic || m.IsAssembly || m.IsFamilyOrAssembly) && !m.Name.Contains('<', StringComparison.Ordinal)).Select(m => m.Name).Distinct(StringComparer.Ordinal).ToList();
        var unclassified = methods.Where(n => !StoreReads.Contains(n, StringComparer.Ordinal) && !StoreWrites.Contains(n, StringComparer.Ordinal)).ToList();
        var stale = StoreReads.Concat(StoreWrites).Where(n => !methods.Contains(n, StringComparer.Ordinal)).ToList();

        Assert.True(unclassified.Count == 0, "MemoryStore methods neither listed as read nor as write (decide, then add them here): " + string.Join(", ", unclassified));
        Assert.True(stale.Count == 0, "listed MemoryStore methods that no longer exist: " + string.Join(", ", stale));
    }

    [Theory]
    [InlineData("class R(MemoryStore store) { object M() => store.List(); }", true)]
    [InlineData("class R { private readonly MemoryStore zzz; object M() => zzz.GetEmbeddings(\"x\"); }", true)]
    [InlineData("class R { object M(MemoryStore? anything) => anything?.Get(\"id\"); }", true)]
    [InlineData("class R { object M(IServiceProvider sp) => sp.GetRequiredService<Ryzhuk.Assistant.Core.Memory.MemoryStore>().Page(null); }", true)]
    [InlineData("class R { object M(IServiceProvider sp) { var s = sp.GetRequiredService<MemoryStore>(); return s.CountByState(); } }", true)]
    [InlineData("class R(MemoryStore store) { void M() { store.Insert(null); var t = MemoryStore.Iso(default); } }", false)]
    [InlineData("class R(MemoryService memory, IFailureMemoryStore failures) { object M() => memory.List(null, null); object N() => failures.List(); }", false)]
    [InlineData("class R(MemoryStore store) { void M() { // store.List() in a comment only\n } }", false)]
    public void A_planted_store_read_is_detected(string code, bool detected)
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-memory-read-arch-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(root, "src", "Fake.Project"));
        try
        {
            File.WriteAllText(Path.Combine(root, "src", "Fake.Project", "Rogue.cs"), code + "\n");
            Assert.True(Violations(root, [], out _) is var v && (detected ? v is ["src/Fake.Project/Rogue.cs"] : v.Length == 0), $"detected={detected} expected for: {code}");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
