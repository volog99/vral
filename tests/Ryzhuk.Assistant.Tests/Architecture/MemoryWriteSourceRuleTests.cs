using System.Reflection;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Memory;

namespace Ryzhuk.Assistant.Tests.Architecture;

/// <summary>
/// PERMREAL1E: <c>memory_write</c> is enforced in <see cref="MemoryService"/>. Fails on a call of a <see cref="MemoryStore"/> write method outside MemoryService.cs and a closed,
/// justified list. Detection works on the TYPE, not on argument names: a declared variable, field or parameter, <c>new MemoryStore(</c>, a service lookup followed by <c>.</c>,
/// <c>?.</c> or <c>!.</c>, a cast, a <c>using</c> alias, and a second file declaring part of MemoryService (lesson L1 of PERMREAL1D).
/// </summary>
public sealed class MemoryWriteSourceRuleTests
{
    /// <summary>Public and internal methods of <see cref="MemoryStore"/> that change it or give raw SQL access (<c>Open</c>); one classification shared with the IL rule (<see cref="MemoryStoreMethodClassification"/>).</summary>
    private static readonly string[] StoreWrites = MemoryStoreMethodClassification.Writes;

    private static readonly string[] StoreReads = MemoryStoreMethodClassification.Reads;

    private const string Service = "src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs";
    private const string Everything = "*";
    private const string PartialMarker = "<partial MemoryService>";

    /// <summary>
    /// Closed list: file -> the store write methods it may call, with the reason. The store and the service may call anything. The ranker caches embedding vectors
    /// (derived data, no memory text). The conflict detector records ids and a closed verdict (derived, no memory text) and runs only after a write that MemoryService
    /// already allowed. Retention maintenance marks old working-memory session summaries dormant: the owner-configured retention policy (<c>summary_days</c>, run
    /// automatically by RunAutomatic) and the owner-confirmed purge; memory_delete is enforced in MemoryService.Archive (PERMREAL1E2); the IL rule MemoryStoreIlRuleTests follows aliases too.
    /// </summary>
    private static readonly Dictionary<string, string[]> Allowed = new(StringComparer.Ordinal)
    {
        [Service] = [Everything],
        ["src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs"] = [Everything],
        ["src/Ryzhuk.Assistant.Core/Memory/MemoryRanker.cs"] = ["SaveEmbedding"],
        ["src/Ryzhuk.Assistant.Core/Memory/MemoryConflictDetector.cs"] = ["InsertConflictVerdict"],
        ["src/Ryzhuk.Assistant.Core/Retention/RetentionCenter.cs"] = ["MarkSummariesDormantBefore"],
    };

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

    private const RegexOptions O = RegexOptions.CultureInvariant;
    private static readonly string[] Wrappers = ["Lazy", "Func", "Task", "List", "IList", "IEnumerable", "IReadOnlyList", "IReadOnlyCollection", "ICollection", "Dictionary", "IDictionary", "IReadOnlyDictionary"];

    /// <summary>The type names that mean MemoryStore in <paramref name="code"/>: itself and every <c>using X = ...MemoryStore;</c> alias.</summary>
    private static string TypeAlternation(string code)
    {
        var types = new List<string> { "MemoryStore" };
        types.AddRange(Regex.Matches(code, @"\busing\s+(\w+)\s*=\s*[\w.]*\bMemoryStore\s*;", O).Select(m => m.Groups[1].Value));
        return "(?:" + string.Join('|', types.Select(Regex.Escape)) + ")";
    }

    /// <summary>A declared type that holds a store: the type, a wrapper of it (Lazy, Func, collections, tasks) or an array of it.</summary>
    private static string HoldingType(string t) => @"(?:(?:" + string.Join('|', Wrappers) + @")\s*<\s*(?:\w+\s*,\s*)?" + t + @"\??\s*>|" + t + @")\??(?:\s*\[\s*\])?";

    /// <summary>Names declared with a store-holding type in <paramref name="code"/>: field, property, parameter, local, record member, or a method returning one.</summary>
    internal static IEnumerable<string> DeclaredStoreNames(string code)
    {
        var t = TypeAlternation(code);
        var names = new List<string>();
        names.AddRange(Regex.Matches(code, @"\b" + HoldingType(t) + @"\s+(\w+)", O).Select(m => m.Groups[1].Value));
        names.AddRange(Regex.Matches(code, @"\b(\w+)\s*=[^;=]*?(?:\bnew\s+" + HoldingType(t) + @"|\b" + t + @"\s*>|\(\s*" + t + @"\s*\)|\bas\s+" + t + @"\b)", O).Select(m => m.Groups[1].Value)); // from new, a lookup, a cast, as
        return names.Where(n => n != "new" && n != "return");
    }

    /// <summary>
    /// The store write methods <paramref name="code"/> (comments removed) uses on something typed MemoryStore (plus the marker for a second declaration of MemoryService).
    /// A write name counts with or without call parentheses (a method group such as <c>ForEach(store.Insert)</c> is a use). <paramref name="sharedNames"/> are the
    /// capitalised members and methods that hold a store declared in ANY file, so <c>deps.Store.Insert(</c> and <c>Factory().Insert(</c> are seen across files.
    /// </summary>
    internal static IReadOnlySet<string> StoreWriteUses(string code, IEnumerable<string> sharedNames)
    {
        var t = TypeAlternation(code);
        var uses = new HashSet<string>(StringComparer.Ordinal);
        if (Regex.IsMatch(code, @"\bpartial\s+class\s+MemoryService\b", O))
        {
            uses.Add(PartialMarker);
        }

        // after the holder: optional (), optional [i], optional .Value (Lazy), optional ?/!, then .Name
        const string Tail = @"(?:\s*\(\s*\))?(?:\s*\[[^\]]*\])?(?:\s*[?!]?\s*\.\s*Value)?\s*[?!]?\s*\.\s*(\w+)";
        var held = DeclaredStoreNames(code).Concat(sharedNames).Distinct(StringComparer.Ordinal).ToList();
        if (held.Count > 0)
        {
            // a loop variable or lambda parameter that walks a collection of stores is a store too: foreach (var s in stores), stores.ForEach(s => ...)
            var source = "(?:" + string.Join('|', held.Select(Regex.Escape)) + ")";
            held.AddRange(Regex.Matches(code, @"\bforeach\s*\(\s*[\w<>?]+\s+(\w+)\s+in\s+" + source + @"\b", O).Select(m => m.Groups[1].Value));
            held.AddRange(Regex.Matches(code, @"\b" + source + @"\s*\.\s*\w+\s*\(\s*\(?\s*(\w+)\s*\)?\s*=>", O).Select(m => m.Groups[1].Value));
        }

        var holders = held.Distinct(StringComparer.Ordinal).Select(Regex.Escape).ToList();
        var patterns = new List<string>
        {
            @"\b" + t + @"\s*>+\s*\(\s*\)" + Tail, // GetService<MemoryStore>()?.Insert( , GetService<Lazy<MemoryStore>>()!.Value.Insert(
            @"\bnew\s+" + HoldingType(t) + @"\s*\([^;]*?\)" + Tail, // new MemoryStore(p).Insert(
            @"\(\s*" + t + @"\s*\)[^;]*?\)" + Tail, // ((MemoryStore)o).Insert(
        };
        if (holders.Count > 0)
        {
            patterns.Add(@"\b(?:" + string.Join('|', holders) + @")" + Tail);
        }

        foreach (var pattern in patterns)
        {
            foreach (Match m in Regex.Matches(code, pattern, O))
            {
                var name = m.Groups[1].Value;
                if (StoreWrites.Contains(name, StringComparer.Ordinal))
                {
                    uses.Add(name);
                }
            }
        }

        return uses;
    }

    private static string[] Violations(string root, IReadOnlyDictionary<string, string[]> allowed, out int scanned, out Dictionary<string, IReadOnlySet<string>> usesByFile)
    {
        var rels = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(r => !r.Contains("/bin/", StringComparison.Ordinal) && !r.Contains("/obj/", StringComparison.Ordinal)).ToList();
        scanned = rels.Count;
        var codes = rels.ToDictionary(r => r, r => Code(root, r), StringComparer.Ordinal);
        // first pass over ALL files: capitalised names (properties, record members, methods) that hold a store, usable from any file
        var shared = codes.Values.SelectMany(DeclaredStoreNames).Where(n => n.Length > 0 && char.IsUpper(n[0])).Distinct(StringComparer.Ordinal).ToList();
        usesByFile = rels.ToDictionary(r => r, r => StoreWriteUses(codes[r], shared), StringComparer.Ordinal);
        var uses = usesByFile;
        return [.. rels.Where(r => uses[r].Any(u => !(allowed.TryGetValue(r, out var ok) && (ok.Contains(Everything) || ok.Contains(u, StringComparer.Ordinal))))).Order(StringComparer.Ordinal)];
    }

    [Fact]
    public void Memory_store_writes_only_from_memory_service_or_allowed_list()
    {
        var root = RepoRoot();
        var violations = Violations(root, Allowed, out var scanned, out var usesByFile);

        Assert.True(scanned > 100, $"The scan saw only {scanned} files: it is probably not looking at src/.");
        Assert.True(violations.Length == 0, "MemoryStore write outside MemoryService (the memory_write check) and the allowed list: " + string.Join(", ", violations.Select(v => v + " [" + string.Join(", ", usesByFile[v].Order()) + "]")));
        foreach (var (rel, methods) in Allowed.Where(kv => !kv.Value.Contains(Everything)))
        {
            var stale = methods.Where(m => !usesByFile[rel].Contains(m)).ToList();
            Assert.True(stale.Count == 0, $"Allowlist entry no longer calls {string.Join(", ", stale)} in {rel}, remove it.");
        }

        Assert.Contains("MemoryWriteGate", Code(root, Service), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_public_or_internal_store_method_is_classified_as_read_or_write()
    {
        var methods = typeof(MemoryStore).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && (m.IsPublic || m.IsAssembly || m.IsFamilyOrAssembly) && !m.Name.Contains('<', StringComparison.Ordinal)
                && !m.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), inherit: false))
            .Select(m => m.Name).Distinct(StringComparer.Ordinal).ToList();
        var unclassified = methods.Where(n => !StoreReads.Contains(n, StringComparer.Ordinal) && !StoreWrites.Contains(n, StringComparer.Ordinal)).ToList();
        var stale = StoreReads.Concat(StoreWrites).Where(n => !methods.Contains(n, StringComparer.Ordinal)).ToList();

        Assert.True(unclassified.Count == 0, "MemoryStore methods (public or internal) neither listed as read nor as write (decide, then add them here): " + string.Join(", ", unclassified));
        Assert.True(stale.Count == 0, "listed MemoryStore methods that no longer exist: " + string.Join(", ", stale));
    }

    [Theory]
    [InlineData("class R(MemoryStore store) { void M() => store.Insert(null); }", true)]
    [InlineData("class R { private readonly MemoryStore zzz; void M() => zzz.RecordUsage(null); }", true)]
    [InlineData("class R { void M(MemoryStore? anything) => anything?.Update(\"id\"); }", true)]
    [InlineData("class R { void M(IServiceProvider sp) => sp.GetRequiredService<Ryzhuk.Assistant.Core.Memory.MemoryStore>().Insert(null); }", true)]
    [InlineData("class R { void M(IServiceProvider sp) => sp.GetService<MemoryStore>()?.Insert(null); }", true)]
    [InlineData("class R { void M(IServiceProvider sp) => sp.GetService<MemoryStore>()!.Insert(null); }", true)]
    [InlineData("class R { void M(IServiceProvider sp) { var s = sp.GetRequiredService<MemoryStore>(); s.Archive(null); } }", true)]
    [InlineData("class R { void M(AssistantDataPaths p) { var s = new MemoryStore(p); s.Insert(null); } }", true)]
    [InlineData("class R { void M(AssistantDataPaths p) => new MemoryStore(p).Insert(null); }", true)]
    [InlineData("class R { void M(object o) => ((MemoryStore)o).Insert(null); }", true)]
    [InlineData("class R { void M(object o) { var s = o as MemoryStore; s!.Insert(null); } }", true)]
    [InlineData("using Mem = Ryzhuk.Assistant.Core.Memory.MemoryStore;\nclass R { void M(Mem m) => m.Insert(null); }", true)]
    [InlineData("record Deps(MemoryStore Store);\nclass R { void M(Deps deps) => deps.Store.Insert(null); }", true)]
    [InlineData("record Deps(MemoryStore Store);\n===\nclass R { void M(Deps deps) => deps.Store.Insert(null); }", true)]
    [InlineData("class Holder { public Lazy<MemoryStore> Lazily { get; } = null!; public MemoryStore Make() => null!; }\n===\nclass R { void M(Holder h) { h.Lazily.Value.Insert(null); } }", true)]
    [InlineData("class Holder { public MemoryStore Make() => null!; }\n===\nclass R { void M(Holder h) { h.Make().Update(null); } }", true)]
    [InlineData("class R(MemoryStore store) { void M(MemoryConflictRecord r) => store.InsertConflictVerdict(r); }", true)]
    [InlineData("class R(MemoryStore store) { object M() => store.Open(); }", true)]
    [InlineData("class R(MemoryStore store) { void M(List<MemoryItem> xs) => xs.ForEach(store.Insert); }", true)]
    [InlineData("class R(MemoryStore store) { void M() { Action<MemoryItem> a = store.Insert; } }", true)]
    [InlineData("class R { private readonly Lazy<MemoryStore> _s = null!; void M() => _s.Value.Insert(null); }", true)]
    [InlineData("class R { void M(IServiceProvider sp) => sp.GetRequiredService<Lazy<MemoryStore>>().Value.Insert(null); }", true)]
    [InlineData("class R { void M(Func<MemoryStore> f) => f().Insert(null); }", true)]
    [InlineData("class R { MemoryStore Store() => null!; void M() => Store().Insert(null); }", true)]
    [InlineData("class R { void M(MemoryStore[] stores) => stores[0].Insert(null); }", true)]
    [InlineData("class R { void M(List<MemoryStore> stores) { stores[0].Archive(null); } }", true)]
    [InlineData("class R { void M(IEnumerable<MemoryStore> stores) { foreach (var s in stores) s.Insert(null); } }", true)]
    [InlineData("class R { void M(List<MemoryStore> stores) => stores.ForEach(s => s.Insert(null));  }", true)]
    [InlineData("class R(MemoryStore store) { object M() => store.ListConflictVerdicts(); }", false)]
    [InlineData("namespace Ryzhuk.Assistant.Core.Memory; public sealed partial class MemoryService { internal void Sneak() { } }", true)]
    [InlineData("class R(MemoryStore store) { object M() => store.List(); object N() => MemoryStore.Iso(default); }", false)]
    [InlineData("class R(MemoryService memory, IFailureMemoryStore failures) { void M() => memory.Create(null, null, \"c\"); void N() => failures.Update(null); }", false)]
    [InlineData("class R(MemoryStore store) { void M() { // store.Insert(null) in a comment only\n } }", false)]
    public void A_planted_store_write_is_detected(string code, bool detected)
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-memory-write-arch-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(root, "src", "Fake.Project"));
        try
        {
            var parts = code.Split("\n===\n");
            for (var i = 0; i < parts.Length; i++)
            {
                File.WriteAllText(Path.Combine(root, "src", "Fake.Project", $"Rogue{i}.cs"), parts[i] + "\n");
            }

            var expected = $"src/Fake.Project/Rogue{parts.Length - 1}.cs"; // the last file is the one that calls
            Assert.True(Violations(root, new Dictionary<string, string[]>(), out _, out _) is var v && (detected ? v is [var only] && only == expected : v.Length == 0), $"detected={detected} expected for: {code}");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
