using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Tests.Architecture;

/// <summary>
/// MEMARCH1A1 (spec D6, never delete): a source scan, in two layers, that no code path deletes, drops or replaces memory data.
/// Inside the two memory folders any destructive keyword is suspect (strict, comments and strings included); across src/ only
/// statements aimed at a memory table are flagged (quoting, brackets, schema prefixes and line breaks handled). The allow-list holds
/// the deletes that exist today, keyed by file + method + exact count (never by line text), and every entry names the task that
/// removes it. Nothing is permanent: a removal deletes its entry, and <see cref="AllowList_EveryEntryStillMatchesSource"/> fails
/// while a stale entry remains. What no regex can see is closed at run time by the schema v3 triggers (MEMARCH1T).
/// </summary>
public sealed class MemoryNeverDeleteSourceRuleTests
{
    internal sealed record AllowEntry(string File, string Method, int Count, string RemovedBy);

    internal sealed record Hit(string File, int Line, string Method);

    private const string MemoryStoreFile = "src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs";

    // One entry per line, each with its own comment, so the parallel MEMARCH1B / MEMARCH1C removals touch non-adjacent lines.
    internal static readonly AllowEntry[] AllowList =
    [
    ];

    /// <summary>Dynamic table names that are allowed: neither is a memory store (asserted below).</summary>
    internal static readonly (string File, string Method, int Count)[] DynamicSqlAllowList =
    [
        ("src/Ryzhuk.Assistant.Core/AgentActivity/SqliteAgentActivityStore.cs", "ApplyRetention", 1),
        ("src/Ryzhuk.Assistant.Core/Commercial/CommercialStore.cs", "DeleteClosedBefore", 1),
    ];

    private static readonly string[] StrictFolders =
    [
        "src/Ryzhuk.Assistant.Core/Memory",
        "src/Ryzhuk.Assistant.Core/Retention",
    ];

    // The scan reads SOURCE text, so every pattern is written for what a .cs file contains: escaped quotes (\"), doubled quotes in verbatim
    // strings (""), SQL single-quoted identifiers, C# escapes (\n \r \t), SQL comments (/* */ and --) and string concatenation ("A " + "B")
    // between the words of a statement. Start lets a keyword follow a C# escape (\nDELETE), where \b sees no word boundary.
    private const string Start = @"(?:\b|(?<=\\[nrt]))";

    // Atomic group: the separator loop never backtracks (a long run of "--" took seconds per pattern; ReDoS, MEMARCH1A1 re-review MEDIUM-5).
    private const string Sep = @"(?>(?:\s|\\[nrtf]|\\x20|/\*(?:(?!\*/).)*\*/|--(?:(?!\\[nrtf])[^\r\n])*|""+\s*\+\s*[@$]*""+)+)";

    private const string QOpen = @"(?:""""|\\?[""'`\[])?";

    private const string QClose = @"(?:""""|\\?[""'`\]])?";

    private const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant;

    // Case-sensitive keyword (BEFORE/AFTER DELETE in a trigger is allowed) plus the case-insensitive multi-word forms.
    private static readonly Regex StrictKeyword = new(
        @"(?<!\b(?:BEFORE|AFTER)(?:\s|\\[nrt])+)" + Start + @"(?:DELETE|DROP|REPLACE|TRUNCATE)\b", RegexOptions.CultureInvariant);

    internal static readonly Regex[] StrictPattern =
    [
        StrictKeyword,
        new("delete" + Sep + "from", Loose),
        new("drop" + Sep + "(?:table|index|trigger|view|column)", Loose),
        new("replace" + Sep + "into", Loose),
        new(Start + "or" + Sep + @"replace\b", Loose),
        new("truncate" + Sep + "(?:table|memory_|mem_)", Loose),
        new(@"'delete(?:-all)?\\?'", Loose),
    ];

    // Optional quoted schema prefix, then a quoted or bracketed memory table name.
    private const string Name = @"(?:" + QOpen + @"\w+" + QClose + @"\s*\.\s*)?" + QOpen + @"(?:memory_|mem_)\w*" + QClose;

    internal static readonly Regex MemoryTablePattern = new(
        Start + @"(?:DELETE" + Sep + "FROM|DROP" + Sep + "(?:TABLE|INDEX|TRIGGER|VIEW)(?:" + Sep + "IF" + Sep + "EXISTS)?|(?:INSERT" + Sep + "OR" + Sep
        + "|)REPLACE" + Sep + "INTO|TRUNCATE(?:" + Sep + "TABLE)?)(?:" + Sep + ")?" + Name
        + "|" + Start + "OR" + Sep + "REPLACE(?:" + Sep + "INTO)?(?:" + Sep + ")?" + Name
        + "|" + Start + "ALTER" + Sep + "TABLE" + Sep + Name + Sep + @"(?:DROP|RENAME)\b"
        + @"|memory_fts(?:" + Sep + @")?\((?:" + Sep + ")?" + QOpen + "memory_fts",
        Loose);

    // A statement whose table name is not a literal: {interpolation}, "+ concatenation, a following string.Concat argument.
    internal static readonly Regex DynamicSqlPattern = new(
        Start + @"(?:DELETE" + Sep + "FROM|DROP" + Sep + "(?:TABLE|INDEX|TRIGGER|VIEW)|REPLACE" + Sep + "INTO)(?:" + Sep + ")?"
        + "(?:" + QOpen + @"(?:\w+" + QClose + @"\s*\.\s*)?\{|""+\s*[+,]|\+)",
        Loose);

    private const string DbOrWal = @"(?:DatabasePath|assistant\.db|-wal\b|-shm\b)";

    // Deleting, moving or replacing the database file (or its -wal/-shm) or the whole data root: the direct forms, FileInfo/DirectoryInfo
    // forms, and a local variable assigned from DatabasePath/RootDirectory and used within 600 characters. A path that travels through a
    // field, a method return or a helper (File.Delete(Resolve())) cannot be seen by a regex: MEMARCH1T triggers cover the rows.
    internal static readonly Regex DbFilePattern = new(
        @"\bFile\.(?:Delete|Move|Replace)\s*\([^;]*?" + DbOrWal
        + @"|\bnew\s+FileInfo\s*\([^;]*?" + DbOrWal + @"[^;]*?\)\s*\.\s*(?:Delete|MoveTo|Replace)\b"
        + @"|\bDirectory\.Delete\s*\([^;]*?\bRootDirectory\b"
        + @"|\bnew\s+DirectoryInfo\s*\([^;]*?\bRootDirectory\b[^;]*?\)\s*\.\s*Delete\b"
        + @"|\b(?:var|string|FileInfo|DirectoryInfo)\s+(?<v>\w+)\s*=[^;]*?(?:" + DbOrWal + @"|\bRootDirectory\b)[^;]*;[\s\S]{0,600}?"
        + @"(?:\bFile\.(?:Delete|Move|Replace)\s*\(\s*\k<v>\b|\bDirectory\.Delete\s*\(\s*\k<v>\b"
        + @"|\bnew\s+(?:FileInfo|DirectoryInfo)\s*\(\s*\k<v>\s*\)\s*\.\s*(?:Delete|MoveTo|Replace)\b|\b\k<v>\s*\.\s*(?:Delete|MoveTo|Replace)\s*\()",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex MethodHeader = new(
        @"^\s*(?:public|private|internal|protected)\b[^=;{]*?\b(\w+)\s*\(",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    internal static string EnclosingMethod(string text, int index)
    {
        var name = "<none>";
        foreach (Match header in MethodHeader.Matches(text))
        {
            if (header.Index > index)
            {
                break;
            }

            name = header.Groups[1].Value;
        }

        return name;
    }

    private static string RepoRoot()
    {
        var root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        while (root is not null && !File.Exists(Path.Combine(root, "Ryzhuk.Assistant.sln")))
        {
            root = Path.GetDirectoryName(root);
        }

        return root ?? throw new InvalidOperationException("Ryzhuk.Assistant.sln not found above " + AppContext.BaseDirectory);
    }

    private static IEnumerable<(string Rel, string Text)> SourceFiles(string root, string folder)
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.Contains("/obj/", StringComparison.Ordinal) || rel.Contains("/bin/", StringComparison.Ordinal))
            {
                continue;
            }

            yield return (rel, File.ReadAllText(file));
        }
    }

    private static int LineOf(string text, int index)
    {
        var line = 1;
        for (var i = 0; i < index; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    /// <summary>Match ranges of all patterns, overlapping ones merged (one statement is one hit however many patterns see it).</summary>
    internal static List<(int Start, int End)> MergedRanges(string text, IEnumerable<Regex> patterns)
    {
        var ranges = patterns.SelectMany(p => p.Matches(text).Select(m => (Start: m.Index, End: m.Index + m.Length))).OrderBy(r => r.Start).ToList();
        var merged = new List<(int Start, int End)>();
        foreach (var range in ranges)
        {
            if (merged.Count > 0 && range.Start < merged[^1].End)
            {
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, range.End));
            }
            else
            {
                merged.Add(range);
            }
        }

        return merged;
    }

    private static List<Hit> Scan(string root, string folder, params Regex[] patterns)
    {
        var hits = new List<Hit>();
        foreach (var (rel, text) in SourceFiles(root, folder))
        {
            foreach (var range in MergedRanges(text, patterns))
            {
                hits.Add(new Hit(rel, LineOf(text, range.Start), EnclosingMethod(text, range.Start)));
            }
        }

        return hits;
    }

    private static List<Hit> StrictHits(string root) =>
        StrictFolders.SelectMany(folder => Scan(root, folder, StrictPattern)).ToList();

    private static string Describe(IEnumerable<Hit> hits) => string.Join("; ", hits.Select(h => $"{h.File}:{h.Line}:{h.Method}"));

    /// <summary>Hits grouped by (file, method) must equal the allow-list counts; the failure lists file:line:method of every unexpected group.</summary>
    private static void AssertOnlyAllowListed(IReadOnlyCollection<Hit> hits, IEnumerable<(string File, string Method, int Count)> allowed)
    {
        var allow = allowed.ToDictionary(a => (a.File, a.Method), a => a.Count);
        var bad = new List<string>();
        foreach (var group in hits.GroupBy(h => (h.File, h.Method)))
        {
            if (!allow.TryGetValue(group.Key, out var count) || count != group.Count())
            {
                bad.Add($"{Describe(group)} (found {group.Count()}, allowed {(allow.TryGetValue(group.Key, out var c) ? c : 0)})");
            }
        }

        Assert.True(bad.Count == 0, "Destructive memory statements outside the allow-list: " + string.Join(" | ", bad));
    }

    private static IEnumerable<(string File, string Method, int Count)> MemoryAllow() => AllowList.Select(a => (a.File, a.Method, a.Count));

    [Fact]
    public void MemoryFolders_NoDeleteDropReplaceLiteral_OutsideAllowList() =>
        AssertOnlyAllowListed(StrictHits(RepoRoot()), MemoryAllow());

    [Fact]
    public void AllSrc_NoDeleteDropReplaceOnMemoryTables() =>
        AssertOnlyAllowListed(Scan(RepoRoot(), "src", MemoryTablePattern), MemoryAllow());

    [Fact]
    public void AllSrc_DynamicTableDelete_OnlyAllowListed_AndNeverMemoryTables()
    {
        var root = RepoRoot();
        AssertOnlyAllowListed(Scan(root, "src", DynamicSqlPattern), DynamicSqlAllowList);
        foreach (var (file, _, _) in DynamicSqlAllowList)
        {
            var text = File.ReadAllText(Path.Combine(root, file));
            Assert.DoesNotContain("memory_", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("mem_", text, StringComparison.OrdinalIgnoreCase);
        }

        // An allow-listed method must still be hit exactly: a removed dynamic delete deletes its entry.
        var hits = Scan(root, "src", DynamicSqlPattern);
        foreach (var (file, method, count) in DynamicSqlAllowList)
        {
            Assert.Equal(count, hits.Count(h => h.File == file && h.Method == method));
        }
    }

    [Fact]
    public void AllSrc_NoFileDeleteOrMoveOfTheDatabase()
    {
        var hits = Scan(RepoRoot(), "src", DbFilePattern);
        Assert.True(hits.Count == 0, "File.Delete/Move/Replace of the database or its -wal/-shm: " + Describe(hits));
    }

    [Fact]
    public void AllowList_IsEmpty()
    {
        // MEMARCH1T: every product delete is gone, so the database triggers can treat any delete as a bug or a bypass.
        Assert.Empty(AllowList);
        Assert.Equal(["CommercialStore.cs", "SqliteAgentActivityStore.cs"], DynamicSqlAllowList.Select(e => Path.GetFileName(e.File)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AllowList_EveryEntryStillMatchesSource()
    {
        var hits = StrictHits(RepoRoot());
        foreach (var entry in AllowList)
        {
            var found = hits.Count(h => h.File == entry.File && h.Method == entry.Method);
            Assert.True(found == entry.Count, $"Allow-list entry {entry.Method} (removed by {entry.RemovedBy}) expects {entry.Count} hits, found {found}: delete the entry when its removal lands.");
        }
    }

    // Every positive is the SOURCE text as it appears in a .cs file (escaped quotes, "" in verbatim strings, \n escapes, concatenation),
    // because Scan reads source files, not runtime string values. Raw string literals keep the backslashes.
    [Theory]
    [InlineData("""var s = "delete from memory_items";""")]
    [InlineData("""var s = "DELETE FROM \"memory_items\" WHERE id = $id";""")]
    [InlineData("""var s = @"DELETE FROM ""memory_items"" WHERE id = $id";""")]
    [InlineData("""var s = "DELETE FROM 'memory_items' WHERE id = $id";""")]
    [InlineData("""var s = "DELETE FROM [memory_items] WHERE id = $id";""")]
    [InlineData("""var s = "DELETE FROM main.memory_items WHERE id = $id";""")]
    [InlineData("""var s = "DELETE FROM \"main\".\"memory_items\" WHERE id = $id";""")]
    [InlineData("""var s = "DELETE\nFROM memory_items WHERE id = $id";""")]
    [InlineData("""var s = "DELETE\r\n\tFROM\n\tmemory_items WHERE id = $id";""")]
    [InlineData("""var s = "x;\nDELETE FROM memory_items";""")]
    [InlineData("""var s = "DELETE/**/FROM memory_items WHERE id = $id";""")]
    [InlineData("""var s = "DELETE FROM /* c */ memory_items WHERE id = $id";""")]
    [InlineData("""var s = "DELETE -- c\nFROM memory_items WHERE id = $id";""")]
    [InlineData("""var s = "DELETE " + "FROM memory_items WHERE id = $id";""")]
    [InlineData("""var s = "DELETE FROM " + "memory_items WHERE id = $id";""")]
    [InlineData("""var s = "DELETE FROM " + "\"memory_items\" WHERE id = $id";""")]
    [InlineData("""var s = "REPLACE INTO memory_items (id) VALUES ($id)";""")]
    [InlineData("""var s = "INSERT OR REPLACE INTO \"memory_embeddings\" (item_id) VALUES ($id)";""")]
    [InlineData("""var s = "INSERT OR REPLACE INTO\nmemory_embeddings (item_id) VALUES ($id)";""")]
    [InlineData("""var s = "INSERT OR REPLACE INTO 'memory_embeddings' (item_id) VALUES ($id)";""")]
    [InlineData("""var s = "INSERT OR REPLACE /**/ INTO memory_embeddings (item_id) VALUES ($id)";""")]
    [InlineData("""var s = "INSERT OR REPLACE INTO memory_embeddings (item_id) VALUES ($id)";""")]
    [InlineData("""var s = "UPDATE OR REPLACE memory_items SET id = 'x'";""")]
    [InlineData("""var s = "UPDATE OR\nREPLACE \"memory_items\" SET id = 'x'";""")]
    [InlineData("""var s = "DROP TRIGGER IF EXISTS memory_items_no_delete";""")]
    [InlineData("""var s = "DROP TABLE IF EXISTS \"memory_fts\"";""")]
    [InlineData("""var s = "DROP/**/TABLE memory_fts";""")]
    [InlineData("""var s = "TRUNCATE TABLE memory_items";""")]
    [InlineData("""var s = "ALTER TABLE memory_items DROP COLUMN area";""")]
    [InlineData("""var s = "ALTER TABLE \"memory_items\" RENAME TO x";""")]
    [InlineData("""var s = "ALTER\nTABLE memory_items\nRENAME TO x";""")]
    [InlineData("""var s = "INSERT INTO memory_fts(memory_fts) VALUES('delete-all')";""")]
    [InlineData("""var s = $"DELETE FROM {table} WHERE id = $id";""")]
    [InlineData("""var s = $"DELETE FROM main.{table} WHERE id = $id";""")]
    [InlineData("""var s = $"DELETE FROM \"{table}\" WHERE id = $id";""")]
    [InlineData("""var s = "DELETE FROM " + t + " WHERE id = $id";""")]
    [InlineData("""var s = string.Concat("DELETE FROM ", t);""")]
    [InlineData("""var s = string.Format("DELETE FROM {0}", t);""")]
    [InlineData("""File.Delete(_paths.DatabasePath + "-wal");""")]
    [InlineData("""File.Move(Path.Combine(root, "assistant.db"), other);""")]
    [InlineData("""var db = _paths.DatabasePath; File.Delete(db);""")]
    [InlineData("""var db = _paths.DatabasePath;\n  var x = 1;\n  File.Move(db, other, true);""")]
    [InlineData("""new FileInfo(_paths.DatabasePath).Delete();""")]
    [InlineData("""new FileInfo(_paths.DatabasePath + "-wal").MoveTo(other);""")]
    [InlineData("""var f = new FileInfo(_paths.DatabasePath); f.Delete();""")]
    [InlineData("""Directory.Delete(_paths.RootDirectory, true);""")]
    [InlineData("""new DirectoryInfo(_paths.RootDirectory).Delete(true);""")]
    [InlineData("""var root = _paths.RootDirectory; Directory.Delete(root, true);""")]
    public void Patterns_CatchKnownBypasses(string snippet) =>
        Assert.True(
            MemoryTablePattern.IsMatch(snippet) || DynamicSqlPattern.IsMatch(snippet) || DbFilePattern.IsMatch(snippet),
            "No src-wide pattern matched: " + snippet);

    [Theory]
    [InlineData("CREATE TRIGGER t BEFORE DELETE ON memory_items")]
    [InlineData("""var s = "CREATE TRIGGER t BEFORE\nDELETE ON memory_items";""")]
    [InlineData("""var s = "CREATE TRIGGER t AFTER DELETE ON \"memory_items\"";""")]
    [InlineData("ALTER TABLE memory_items ADD COLUMN area TEXT")]
    [InlineData("public bool DeleteSummariesUpdatedBefore(")]
    [InlineData("UPDATE memory_items SET state = 'archived'")]
    [InlineData("""File.Delete(temporary);""")]
    [InlineData("""var p = _paths.RunMarkerPath; File.Delete(p);""")]
    [InlineData("""Directory.Delete(_paths.AuditPinsDirectory, true);""")]
    [InlineData("""new FileInfo(path).Delete();""")]
    public void Patterns_DoNotFlagSafeStatements(string snippet)
    {
        Assert.False(MemoryTablePattern.IsMatch(snippet), snippet);
        Assert.False(DynamicSqlPattern.IsMatch(snippet), snippet);
        Assert.False(DbFilePattern.IsMatch(snippet), snippet);
        Assert.Empty(MergedRanges(snippet, StrictPattern));
    }

    [Theory]
    [InlineData("""var s = "DELETE FROM sessions WHERE id = $id";""")]
    [InlineData("""var s = "DELETE FROM \"sessions\" WHERE id = $id";""")]
    [InlineData("""var s = "DELETE FROM main.sessions WHERE id = $id";""")]
    [InlineData("""var s = "DELETE\nFROM sessions";""")]
    public void SrcWidePatterns_DoNotFlagOtherTables(string snippet)
    {
        Assert.False(MemoryTablePattern.IsMatch(snippet), snippet);
        Assert.False(DynamicSqlPattern.IsMatch(snippet), snippet);
    }

    [Theory]
    [InlineData("DELETE FROM anything")]
    [InlineData("INSERT OR REPLACE INTO t")]
    [InlineData("-- DROP TABLE x")]
    [InlineData("'delete-all'")]
    [InlineData("""VALUES(\'delete-all\')""")]
    [InlineData("TRUNCATE x")]
    [InlineData("""var s = "x;\nDELETE FROM t";""")]
    [InlineData("""var s = "delete from memory_items";""")]
    [InlineData("""var s = "delete/**/from memory_items";""")]
    [InlineData("""var s = "delete\nfrom memory_items";""")]
    [InlineData("""var s = "delete" + " from memory_items";""")]
    [InlineData("""var s = "delete -- c\nfrom memory_items";""")]
    [InlineData("""var s = "replace/**/into memory_items";""")]
    [InlineData("""var s = "insert or\nreplace into memory_items";""")]
    [InlineData("""var s = "drop/**/table memory_items";""")]
    [InlineData("""var s = "drop" + " trigger x";""")]
    [InlineData("""var s = "truncate\ntable memory_items";""")]
    public void StrictPattern_FlagsEveryDestructiveLiteral(string snippet) =>
        Assert.NotEmpty(MergedRanges(snippet, StrictPattern));

    [Fact]
    public void EnclosingMethod_NamesTheNearestPrecedingMethod()
    {
        const string code = "public sealed class C\n{\n    public void First()\n    {\n    }\n\n    private static int Second(int a)\n    {\n        var x = 1;\n    }\n}";
        Assert.Equal("Second", EnclosingMethod(code, code.IndexOf("var x", StringComparison.Ordinal)));
        Assert.Equal("First", EnclosingMethod(code, code.IndexOf("    {\n    }", StringComparison.Ordinal)));
    }
}
