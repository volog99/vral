using System.Reflection;
using System.Reflection.Emit;
using Ryzhuk.Assistant.Core.Memory;

namespace Ryzhuk.Assistant.Tests.Architecture;

/// <summary>
/// PERMREAL1E2 (R1 of the PERMREAL1E security review): the regex source rules follow declared types, not values, so an alias (<c>var s = store;</c>), a lambda, an
/// awaited store or a method returning the store escape them. This rule reads the compiled IL of every method of every type of the production assemblies,
/// decodes the opcodes and resolves the tokens of call, callvirt, newobj, ldftn and ldvirtftn: ANY reference to a <see cref="MemoryStore"/> method or constructor from a
/// type other than the store, <see cref="MemoryService"/> and a closed per-method allow list fails. Compiler-generated types (lambdas, async state machines,
/// iterators) belong to the outermost declaring type that is not generated. The source rules stay (defence in depth).
/// </summary>
public sealed class MemoryStoreIlRuleTests
{
    private const string PlantedNamespace = "Ryzhuk.Assistant.Tests.Architecture.Planted";

    /// <summary>A type by identity: assembly name plus full name, so a look-alike type of the same full name in another assembly is a different key (L2 of the PERMREAL1E2 review).</summary>
    internal readonly record struct TypeKey(string Assembly, string FullName)
    {
        public static TypeKey Of(Type type) => new(type.Assembly.GetName().Name!, type.FullName!);
    }

    /// <summary>
    /// Production assemblies the IL scan cannot load on this platform, with the written reason and a source-level fallback (<see cref="Every_src_assembly_is_scanned"/>):
    /// the tray shell is a net10.0-windows WinExe the test project does not reference; it reaches Core only through Tray.Core (scanned) and its sources never name MemoryStore.
    /// </summary>
    private static readonly Dictionary<string, string> NotLoadable = new(StringComparer.Ordinal)
    {
        ["Ryzhuk.Assistant.Tray"] = "net10.0-windows WinExe, not referenced by the test project and not loadable on Linux; reaches Core only through Tray.Core, whose assembly is scanned",
    };

    /// <summary>Pure static helpers: no store state is read or changed (<c>MemoryStore.Iso</c>).</summary>
    private static readonly string[] PureStatics = ["Iso"];

    /// <summary>
    /// Closed list: the type that may reference a store method, and which. The ranker caches embedding vectors (derived data, no memory text); the conflict detector records
    /// ids and a closed verdict, reads neighbours and runs only after a write MemoryService allowed; retention maintenance counts and marks old session summaries dormant
    /// (owner-configured retention, no archive and no memory_delete); the explainer and the hygiene endpoint read after asking memory_read. Entries are checked for staleness.
    /// </summary>
    private static readonly Dictionary<TypeKey, string[]> Allowed = new()
    {
        [TypeKey.Of(typeof(MemoryStore))] = ["*"],
        [TypeKey.Of(typeof(MemoryService))] = ["*"],
        [TypeKey.Of(typeof(Core.Memory.MemoryRanker))] = ["GetEmbeddings", "SaveEmbedding"],
        [TypeKey.Of(typeof(Core.Memory.MemoryConflictDetector))] = ["InsertConflictVerdict", "InsertedBefore", "SearchText"],
        [TypeKey.Of(typeof(Core.Retention.RetentionCenter))] = ["CountSummariesUpdatedBefore", "MarkSummariesDormantBefore"],
        [TypeKey.Of(typeof(Core.Explain.ChatTurnExplainer))] = ["Get"], // asks memory_read first (MemoryReadSourceRuleTests.CheckedSites)
        [TypeKey.Of(typeof(Api.Endpoints.MemoryHygieneEndpoints))] = ["List"], // asks memory_read first (MemoryReadSourceRuleTests.CheckedSites)
    };

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => o.Value);

    private static readonly HashSet<short> MethodReferences = [OpCodes.Call.Value, OpCodes.Callvirt.Value, OpCodes.Newobj.Value, OpCodes.Ldftn.Value, OpCodes.Ldvirtftn.Value];

    /// <summary>The assembly names of every production project: <c>src/*/*.csproj</c> (the file name is the assembly name; no src project overrides it).</summary>
    internal static IReadOnlyList<string> ExpectedAssemblyNames() =>
        [.. Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.csproj", SearchOption.AllDirectories).Select(f => Path.GetFileNameWithoutExtension(f)!).Order(StringComparer.Ordinal)];

    private static string RepoRoot()
    {
        var root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        while (root is not null && !File.Exists(Path.Combine(root, "Ryzhuk.Assistant.sln")))
        {
            root = Path.GetDirectoryName(root);
        }

        return root ?? throw new InvalidOperationException("Ryzhuk.Assistant.sln not found above " + AppContext.BaseDirectory);
    }

    /// <summary>Loads a production assembly: already loaded, else by path from the test output (the ProjectReference copies it even when no type of it is used). Null when it is not there.</summary>
    private static Assembly? LoadProduction(string name)
    {
        if (AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name) is { } loaded)
        {
            return loaded;
        }

        var path = Path.Combine(AppContext.BaseDirectory, name + ".dll");
        return File.Exists(path) ? Assembly.LoadFrom(path) : null;
    }

    /// <summary>The names in <paramref name="expected"/> that <paramref name="load"/> cannot provide and that <paramref name="notLoadable"/> does not justify (never the test assembly).</summary>
    internal static string[] MissingAssemblies(IEnumerable<string> expected, Func<string, Assembly?> load, IReadOnlyDictionary<string, string> notLoadable) =>
        [.. expected.Where(n => load(n) is null && !notLoadable.ContainsKey(n)).Order(StringComparer.Ordinal)];

    /// <summary>The scanned production assemblies: every <c>src/*/*.csproj</c> assembly that loads (a justified <see cref="NotLoadable"/> one is skipped; any other missing one fails by name).</summary>
    internal static List<Assembly> ProductionAssemblies()
    {
        var expected = ExpectedAssemblyNames();
        var missing = MissingAssemblies(expected, LoadProduction, NotLoadable);
        Assert.True(missing.Length == 0, "Production assemblies not found in the test output, so not scanned: " + string.Join(", ", missing));
        return [.. expected.Select(LoadProduction).OfType<Assembly>().Where(a => a != typeof(MemoryStoreIlRuleTests).Assembly).Distinct()];
    }

    internal static IEnumerable<Type> TypesOf(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            throw new InvalidOperationException("cannot inspect " + assembly.GetName().Name + ": " + string.Join("; ", e.LoaderExceptions.Select(x => x?.Message)), e);
        }
    }

    /// <summary>The outermost declaring type that is not compiler generated: where a lambda, async state machine or iterator body is attributed.</summary>
    internal static Type Owner(Type type)
    {
        while (type.DeclaringType is { } outer && (type.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), inherit: false) || type.Name.Contains('<', StringComparison.Ordinal)))
        {
            type = outer;
        }

        return type;
    }

    /// <summary>The metadata tokens of every method reference in <paramref name="il"/> (decodes each opcode and skips its operand).</summary>
    internal static IEnumerable<int> MethodTokens(byte[] il)
    {
        var i = 0;
        while (i < il.Length)
        {
            var value = (short)il[i++];
            if (value == 0xFE)
            {
                value = (short)(0xFE00 | il[i++]);
            }

            var op = OpCodesByValue[value];
            if (MethodReferences.Contains(value))
            {
                yield return BitConverter.ToInt32(il, i);
            }

            i += op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, i)),
                _ => 4,
            };
        }
    }

    /// <summary>Every (owning type, referencing method, referenced MemoryStore method) found in the types of <paramref name="assemblies"/> accepted by <paramref name="include"/>.</summary>
    internal static List<(TypeKey Owner, string Caller, string StoreMethod)> References(IEnumerable<Assembly> assemblies, Func<Type, bool> include)
    {
        var found = new List<(TypeKey, string, string)>();
        foreach (var type in assemblies.SelectMany(TypesOf).Where(include))
        {
            var members = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Cast<MethodBase>()
                .Concat(type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly));
            foreach (var member in members)
            {
                if (member.GetMethodBody()?.GetILAsByteArray() is not { } il)
                {
                    continue;
                }

                foreach (var token in MethodTokens(il))
                {
                    var target = member.Module.ResolveMethod(token, type.IsGenericType ? type.GetGenericArguments() : null, member.IsGenericMethod ? member.GetGenericArguments() : null)
                        ?? throw new InvalidOperationException($"{type.FullName}.{member.Name}: token {token:x8} did not resolve");
                    if (target.DeclaringType == typeof(MemoryStore))
                    {
                        found.Add((TypeKey.Of(Owner(type)), $"{Owner(type).Name}.{member.Name}", target.Name));
                    }
                }
            }
        }

        return found;
    }

    /// <summary>Violations as "Type.method → MemoryStore.method" for references outside <paramref name="allowed"/>; instance methods not in the shared classification are violations too (fail closed).</summary>
    internal static string[] Violations(IEnumerable<(TypeKey Owner, string Caller, string StoreMethod)> references, IReadOnlyDictionary<TypeKey, string[]> allowed) =>
        [.. references
            .Where(r => !(allowed.TryGetValue(r.Owner, out var ok) && (ok.Contains("*") || ok.Contains(r.StoreMethod, StringComparer.Ordinal))) && !PureStatics.Contains(r.StoreMethod, StringComparer.Ordinal))
            .Select(r => $"{r.Caller} → MemoryStore.{r.StoreMethod}").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    [Fact]
    public void Memory_store_is_referenced_only_by_memory_service_or_allowed_methods()
    {
        var assemblies = ProductionAssemblies();
        var references = References(assemblies, _ => true);

        Assert.True(assemblies.Count >= ExpectedAssemblyNames().Count - NotLoadable.Count && references.Count > 50, $"The IL scan saw {assemblies.Count} assemblies and {references.Count} store references: it is probably not looking at the production code.");
        var violations = Violations(references, Allowed);
        Assert.True(violations.Length == 0, "MemoryStore referenced outside MemoryService (the memory_write and memory_delete checks) and the allowed list: " + string.Join("; ", violations));
        foreach (var (owner, methods) in Allowed.Where(kv => !kv.Value.Contains("*")))
        {
            var stale = methods.Where(m => !references.Any(r => r.Owner == owner && r.StoreMethod == m)).ToList();
            Assert.True(stale.Count == 0, $"Allowlist entry no longer references {string.Join(", ", stale)} in {owner}, remove it.");
        }

        var classified = MemoryStoreMethodClassification.Reads.Concat(MemoryStoreMethodClassification.Writes).Concat(PureStatics).Append(".ctor").ToList();
        var unclassified = references.Where(r => r.Owner != TypeKey.Of(typeof(MemoryStore))).Select(r => r.StoreMethod).Distinct().Where(n => !classified.Contains(n, StringComparer.Ordinal)).ToList();
        Assert.True(unclassified.Count == 0, "MemoryStore methods referenced but not classified: " + string.Join(", ", unclassified));
    }

    [Fact]
    public void Every_src_assembly_is_scanned()
    {
        var expected = ExpectedAssemblyNames();
        var scanned = ProductionAssemblies().Select(a => a.GetName().Name!).Order(StringComparer.Ordinal).ToList();

        Assert.Contains("Ryzhuk.Assistant.Host", expected);
        Assert.Equal(expected.Where(n => !NotLoadable.ContainsKey(n)), scanned);
        Assert.All(NotLoadable.Keys, n => Assert.Contains(n, expected)); // a stale justification fails
        Assert.DoesNotContain("Ryzhuk.Assistant.Tests", expected);
        foreach (var name in NotLoadable.Keys) // the source-level fallback for what cannot be loaded
        {
            var offending = Directory.GetFiles(Path.Combine(RepoRoot(), "src", name), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && File.ReadAllText(f).Contains("MemoryStore", StringComparison.Ordinal)).ToList();
            Assert.True(offending.Count == 0, $"{name} cannot be scanned and names MemoryStore: " + string.Join(", ", offending));
        }

        // a project that is expected but not scanned fails with its name; a justified one does not
        Assert.Equal(["Ryzhuk.Planted.Missing"], MissingAssemblies([.. expected, "Ryzhuk.Planted.Missing"], LoadProduction, NotLoadable));
        Assert.Empty(MissingAssemblies(["Ryzhuk.Planted.Missing"], LoadProduction, new Dictionary<string, string> { ["Ryzhuk.Planted.Missing"] = "reason" }));
    }

    [Fact]
    public void Allow_list_matches_the_type_identity_not_the_bare_full_name()
    {
        var real = TypeKey.Of(typeof(MemoryService));
        var lookAlike = new TypeKey("Ryzhuk.Assistant.Tray.Core", real.FullName); // same full name, another assembly (no CS0436: it never uses the real service)
        var rows = new (TypeKey, string, string)[] { (real, "Real.Run", "Insert"), (lookAlike, "Planted.Run", "Insert") };

        var violations = Violations(rows, Allowed);

        Assert.Equal(["Planted.Run → MemoryStore.Insert"], violations);
    }

    [Fact]
    public void Planted_aliases_and_compiler_generated_callers_are_detected()
    {
        var references = References([typeof(MemoryStoreIlRuleTests).Assembly], t => t.Namespace == PlantedNamespace || (t.DeclaringType?.Namespace == PlantedNamespace));
        var violations = Violations(references, new Dictionary<TypeKey, string[]>());
        string[] expected =
        [
            "PlantedLocalAlias.Run → MemoryStore.Insert", "PlantedPartial.Run → MemoryStore.Invalidate", "PlantedReturnedStore.Run → MemoryStore.TryArchive",
            "PlantedRead.Run → MemoryStore.List", "PlantedConstructor.Run → MemoryStore..ctor", "PlantedMethodGroup.Make → MemoryStore.Insert",
        ];
        Assert.All(expected, e => Assert.Contains(e, violations));
        // compiler-generated bodies: reported against the declaring method's generated type but attributed to the outer type
        Assert.Contains(violations, v => v.StartsWith("PlantedAwaitedStore.MoveNext", StringComparison.Ordinal) && v.EndsWith("MemoryStore.Insert", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.StartsWith("PlantedLambda.<Make>b__", StringComparison.Ordinal) && v.EndsWith("MemoryStore.Insert", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.StartsWith("PlantedIterator.MoveNext", StringComparison.Ordinal) && v.EndsWith("MemoryStore.RecordUsage", StringComparison.Ordinal));
        var owners = references.Select(r => r.Owner.FullName.Split('.')[^1]).ToHashSet();
        Assert.All(new[] { "PlantedAwaitedStore", "PlantedLambda", "PlantedIterator" }, name => Assert.Contains(name, owners));
        Assert.DoesNotContain(owners, o => o.Contains('<', StringComparison.Ordinal));
        Assert.DoesNotContain(violations, v => v.StartsWith("PlantedUnclassifiedStatic", StringComparison.Ordinal) || v.StartsWith("PlantedThroughService", StringComparison.Ordinal));
    }

    [Fact]
    public void Il_decoder_skips_switch_tables_and_two_byte_opcodes_without_losing_the_next_call()
    {
        // switch (2 targets), then ceq (0xFE 0x01), then call token 0x0A000001
        byte[] il = [0x45, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xFE, 0x01, 0x28, 1, 0, 0, 0x0A, 0x2A];
        Assert.Equal([0x0A000001], MethodTokens(il));
    }
}
