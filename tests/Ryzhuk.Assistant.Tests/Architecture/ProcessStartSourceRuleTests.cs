using System.Text;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Tests.Architecture;

/// <summary>
/// ARCH1: processes start only from the command broker. <see cref="ArchitectureTests"/> checks Core and Api by reflection; this source
/// scan covers EVERY project under src/ (Host, Tray, Tray.Core, Contracts too) and is a ratchet: a new file that starts a process
/// fails here unless it is added to <see cref="Allowed"/> with a reason, which is a visible, reviewable change.
/// The allowlist is per FILE: a second, unrelated process start added inside an already allowlisted file is NOT caught here, so a
/// change to an allowlisted file needs a human review of every process-related line, not only a green run.
/// </summary>
public sealed class ProcessStartSourceRuleTests
{
    private const string Fq = @"System\s*\.\s*Diagnostics\s*\.\s*";

    private static readonly Regex StartPattern = new(
        @"\bProcessStartInfo\b|\bProcess\s*\.\s*Start\s*\(|\bnew\s+(?:" + Fq + @")?Process\s*\("
        + @"|\b" + Fq + @"Process\b"                                          // fully-qualified use, also the right side of a using alias
        + @"|\busing\s+static\s+(?:" + Fq + @")?Process\s*;"                 // using static ...Process
        + @"|\busing\s+\w+\s*=\s*(?:" + Fq + @")?Process\s*;"                // using X = Process
        + @"|\bCreateProcess\w*|\bShellExecute\w*",                           // native entry points
        RegexOptions.CultureInvariant);

    /// <summary>
    /// SECFIX-JOB1: a RAW start (<c>Process.Start(</c>, <c>new Process(</c>, a static-using or alias of Process) is allowed only in the launcher.
    /// Every other starter goes through <c>WindowsJobLauncher.Start</c> (contained) or <c>StartUncontained</c> (same lock), otherwise a sibling
    /// created by .NET with bInheritHandles=TRUE could inherit a contained child's pipe ends. Reverting one routed call site turns this red.
    /// </summary>
    private static readonly Regex RawStartPattern = new(
        @"\bProcess\s*\.\s*Start\s*\(|\bnew\s+(?:" + Fq + @")?Process\s*[({]"
        + @"|\busing\s+static\s+(?:" + Fq + @")?Process\s*;"
        + @"|\busing\s+\w+\s*=\s*(?:" + Fq + @")?Process\s*;",
        RegexOptions.CultureInvariant);

    /// <summary>Files allowed to start a process raw: the launcher itself, and the Tray (a separate process that never launches contained children).</summary>
    private static readonly string[] RawAllowed =
    [
        "src/Ryzhuk.Assistant.Core/Runtime/WindowsJobLauncher.cs",
        "src/Ryzhuk.Assistant.Tray/TrayApplicationContext.cs",
    ];

    /// <summary>Files (relative to the repo root, '/' separators) that may start a process. Broker/* is the broker itself; the others are the grandfathered starters of ArchitectureTests.</summary>
    private static readonly string[] Allowed =
    [
        "src/Ryzhuk.Assistant.Core/Broker/DockerAvailability.cs",
        "src/Ryzhuk.Assistant.Core/Broker/RegularFileGuard.cs",
        "src/Ryzhuk.Assistant.Core/Broker/SafeProcessRunner.cs",
        "src/Ryzhuk.Assistant.Core/Capabilities/WindowsCapabilities.cs",
        "src/Ryzhuk.Assistant.Core/Infrastructure/HetznerSshAdapter.cs",
        "src/Ryzhuk.Assistant.Core/Mcp/McpGatewayClient.cs",
        "src/Ryzhuk.Assistant.Core/Registries/LocalTools.cs",
        "src/Ryzhuk.Assistant.Core/Runtime/ProcessEnvironmentAllowlist.cs",
        "src/Ryzhuk.Assistant.Core/Runtime/WindowsJobLauncher.cs",   // SECFIX-JOB1: CreateProcessW CREATE_SUSPENDED -> job -> resume; the only starter the four call sites use on Windows
        "src/Ryzhuk.Assistant.Tray/TrayApplicationContext.cs",   // opens the panel URL in the default browser (owner-initiated tray click)
        "src/Ryzhuk.PrivilegedBroker/WindowsProcessCreator.cs",   // BROKERSPAWN1 (DEC-036): the LocalSystem Broker starts the pinned Core as the owner, CreateProcessAsUser, bInheritHandles=FALSE, closed env
    ];

    /// <summary>
    /// Removes real C# comments only. A small tokenizer walks the text so that // and /* inside "...", @"...", $"...", $@"...", raw
    /// strings and char literals are NOT taken for comments (a regex strip let <c>var u = "http://x"; Process.Start(u);</c> hide the call).
    /// String contents are kept, so the scan errs towards reporting, never towards hiding. Holes of regular interpolated strings are
    /// scanned as code; raw interpolated strings are treated as plain raw strings.
    /// </summary>
    internal static string StripComments(string text)
    {
        var sb = new StringBuilder(text.Length);
        var i = 0;
        ScanCode(text, ref i, sb, inHole: false);
        return sb.ToString();
    }

    private static void ScanCode(string s, ref int i, StringBuilder sb, bool inHole)
    {
        var depth = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
            {
                while (i < s.Length && s[i] != '\n' && s[i] != '\r')
                {
                    i++;
                }

                sb.Append(' ');
            }
            else if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
            {
                var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? s.Length : end + 2;
                sb.Append(' ');
            }
            else if (c == '\'')
            {
                sb.Append(c);
                i++;
                while (i < s.Length && s[i] != '\'' && s[i] != '\n')
                {
                    if (s[i] == '\\' && i + 1 < s.Length)
                    {
                        sb.Append(s[i++]);
                    }

                    sb.Append(s[i++]);
                }

                if (i < s.Length && s[i] == '\'')
                {
                    sb.Append(s[i++]);
                }
            }
            else if (c is '"' or '$' or '@' && StringStart(s, i, out var interp, out var verbatim, out var quoteAt))
            {
                sb.Append(s, i, quoteAt - i);
                i = quoteAt;
                ScanString(s, ref i, sb, interp, verbatim);
            }
            else if (inHole && c == '}' && depth == 0)
            {
                return;
            }
            else
            {
                if (inHole)
                {
                    depth += c == '{' ? 1 : c == '}' ? -1 : 0;
                }

                sb.Append(c);
                i++;
            }
        }
    }

    private static bool StringStart(string s, int i, out bool interp, out bool verbatim, out int quoteAt)
    {
        interp = false;
        verbatim = false;
        var j = i;
        while (j < s.Length && s[j] is '$' or '@')
        {
            interp |= s[j] == '$';
            verbatim |= s[j] == '@';
            j++;
        }

        quoteAt = j;
        return j < s.Length && s[j] == '"';
    }

    /// <summary>Copies one string literal to <paramref name="sb"/>; <paramref name="i"/> is at the opening quote on entry and after the closing one on exit.</summary>
    private static void ScanString(string s, ref int i, StringBuilder sb, bool interp, bool verbatim)
    {
        var quotes = 0;
        while (i + quotes < s.Length && s[i + quotes] == '"')
        {
            quotes++;
        }

        if (!verbatim && quotes >= 3)
        {
            // Raw string: ends at a run of the same number of quotes.
            var end = s.IndexOf(new string('"', quotes), i + quotes, StringComparison.Ordinal);
            var stop = end < 0 ? s.Length : end + quotes;
            sb.Append(s, i, stop - i);
            i = stop;
            return;
        }

        if (!verbatim && quotes == 2)
        {
            sb.Append("\"\"");
            i += 2;
            return;
        }

        sb.Append(s[i++]);
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '"')
            {
                if (verbatim && i + 1 < s.Length && s[i + 1] == '"')
                {
                    sb.Append("\"\"");
                    i += 2;
                    continue;
                }

                sb.Append(c);
                i++;
                return;
            }

            if (!verbatim && c == '\\' && i + 1 < s.Length)
            {
                sb.Append(c).Append(s[i + 1]);
                i += 2;
                continue;
            }

            if (!verbatim && (c == '\n' || c == '\r'))
            {
                return;   // unterminated regular string: fail towards scanning the rest as code
            }

            if (interp && c == '{')
            {
                sb.Append(c);
                i++;
                if (i < s.Length && s[i] == '{')
                {
                    sb.Append('{');
                    i++;
                    continue;
                }

                ScanCode(s, ref i, sb, inHole: true);
                if (i < s.Length && s[i] == '}')
                {
                    sb.Append('}');
                    i++;
                }

                continue;
            }

            sb.Append(c);
            i++;
        }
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

    /// <summary>Relative paths (under <paramref name="srcDir"/>'s parent <paramref name="root"/>) of .cs files that start a process and are not allowed.</summary>
    internal static string[] Violations(string root, string srcDir, IReadOnlyCollection<string> allowed, out int scanned) =>
        Violations(root, srcDir, allowed, StartPattern, out scanned);

    internal static string[] Violations(string root, string srcDir, IReadOnlyCollection<string> allowed, Regex pattern, out int scanned)
    {
        var count = 0;
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(srcDir, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.Contains("/bin/", StringComparison.Ordinal) || rel.Contains("/obj/", StringComparison.Ordinal))
            {
                continue;
            }

            count++;
            if (pattern.IsMatch(StripComments(File.ReadAllText(file))) && !allowed.Contains(rel, StringComparer.Ordinal))
            {
                found.Add(rel);
            }
        }

        scanned = count;
        return [.. found.Order(StringComparer.Ordinal)];
    }

    [Fact]
    public void Only_the_allowlisted_source_files_start_processes()
    {
        var root = RepoRoot();
        var violations = Violations(root, Path.Combine(root, "src"), Allowed, out var scanned);
        Assert.True(scanned > 100, $"The scan saw only {scanned} files: it is probably not looking at src/.");
        Assert.True(violations.Length == 0, "Process start outside the broker allowlist: " + string.Join(", ", violations));
    }

    [Fact]
    public void Raw_process_starts_only_in_the_launcher()
    {
        var root = RepoRoot();
        var violations = Violations(root, Path.Combine(root, "src"), RawAllowed, RawStartPattern, out var scanned);
        Assert.True(scanned > 100, $"The scan saw only {scanned} files: it is probably not looking at src/.");
        Assert.True(violations.Length == 0, "Raw Process.Start outside WindowsJobLauncher (use WindowsJobLauncher.Start or StartUncontained): " + string.Join(", ", violations));
        foreach (var rel in RawAllowed)
        {
            var path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(RawStartPattern.IsMatch(StripComments(File.ReadAllText(path))), "Raw allowlist entry no longer starts a process, remove it: " + rel);
        }
    }

    [Fact]
    public void A_planted_raw_start_is_detected_and_a_routed_start_is_not()
    {
        var root = Path.Combine(Path.GetTempPath(), "ryzhuk-arch1raw-" + Guid.NewGuid().ToString("N")[..8]);
        var src = Path.Combine(root, "src", "Fake.Project");
        Directory.CreateDirectory(src);
        try
        {
            File.WriteAllText(Path.Combine(src, "Routed.cs"), "class Routed { void M(System.Diagnostics.ProcessStartInfo psi) { using var p = WindowsJobLauncher.StartUncontained(psi); using var l = WindowsJobLauncher.Start(psi); } }\n");
            Assert.Empty(Violations(root, Path.Combine(root, "src"), [], RawStartPattern, out _));

            var planted = new[]
            {
                "class Rogue { void M(System.Diagnostics.ProcessStartInfo psi) { using var p = Process.Start(psi); } }",
                "class Rogue { void M() { System.Diagnostics.Process.Start(\"git\"); } }",
                "class Rogue { void M() { using var p = new Process { StartInfo = new(\"git\") }; p.Start(); } }",
                "class Rogue { void M() { using var p = new System.Diagnostics.Process(); } }",
                "using static System.Diagnostics.Process;\nclass Rogue { void M() { Start(\"git\"); } }",
                "using P = System.Diagnostics.Process;\nclass Rogue { void M() { P.Start(\"git\"); } }",
            };
            foreach (var code in planted)
            {
                File.WriteAllText(Path.Combine(src, "Rogue.cs"), code + "\n");
                Assert.True(
                    Violations(root, Path.Combine(root, "src"), [], RawStartPattern, out _) is ["src/Fake.Project/Rogue.cs"],
                    "Not detected: " + code);
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Every_allowlist_entry_exists_and_really_starts_a_process()
    {
        var root = RepoRoot();
        foreach (var rel in Allowed)
        {
            var path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "Stale allowlist entry (file gone): " + rel);
            Assert.True(StartPattern.IsMatch(StripComments(File.ReadAllText(path))), "Allowlist entry no longer starts a process, remove it: " + rel);
        }
    }

    [Fact]
    public void A_planted_violation_in_a_fixture_is_detected_and_clean_or_commented_code_is_not()
    {
        var root = Path.Combine(Path.GetTempPath(), "ryzhuk-arch1-" + Guid.NewGuid().ToString("N")[..8]);
        var src = Path.Combine(root, "src", "Fake.Project");
        Directory.CreateDirectory(src);
        try
        {
            File.WriteAllText(Path.Combine(src, "Clean.cs"), "class Clean { void M() { /* Process.Start(\"x\") */ } } // new Process()\n");
            Assert.Empty(Violations(root, Path.Combine(root, "src"), [], out _));

            // Comment markers inside literals must not start a comment, and a quote char must not start a string.
            var planted = new[]
            {
                "class Rogue { void M() { System.Diagnostics.Process.Start(\"calc\"); } }",
                "class Rogue { void M() { new System.Diagnostics.ProcessStartInfo(\"sh\"); } }",
                "class Rogue { void M() { using var p = new Process (); } }",
                "class Rogue { void M() { var u = \"http://x\"; Process.Start(u); } }",
                "class Rogue { void M() { var u = \"/*\"; Process.Start(u); } }",
                "class Rogue { void M() { var u = @\"C:\\a // b \"\" /* \"; Process.Start(u); } }",
                "class Rogue { void M(string n) { var u = $\"http://{n}\"; Process.Start(u); } }",
                "class Rogue { void M() { var u = \"\"\"http://x /* \"\"\"; Process.Start(u); } }",
                "class Rogue { void M() { var q = '\"'; var u = \"//\"; Process.Start(u); } }",
                "class Rogue { void M() { var u = $\"{(true ? \"//\" : \"b\")}\"; Process.Start(u); } }",
                "class Rogue { void M() { System.Diagnostics.Process.GetCurrentProcess(); } }",
                "using static System.Diagnostics.Process;\nclass Rogue { void M() { Start(\"calc\"); } }",
                "using P = System.Diagnostics.Process;\nclass Rogue { void M() { P.Start(\"calc\"); } }",
                "class Rogue { [System.Runtime.InteropServices.DllImport(\"kernel32\")] static extern bool CreateProcessW(); }",
                "class Rogue { [System.Runtime.InteropServices.DllImport(\"shell32\")] static extern nint ShellExecuteW(); }",
            };
            foreach (var code in planted)
            {
                File.WriteAllText(Path.Combine(src, "Rogue.cs"), code + "\n");
                Assert.True(
                    Violations(root, Path.Combine(root, "src"), [], out _) is ["src/Fake.Project/Rogue.cs"],
                    "Not detected: " + code);
                Assert.Empty(Violations(root, Path.Combine(root, "src"), ["src/Fake.Project/Rogue.cs"], out _));
            }

            // Strings that merely contain comment markers around real comments stay clean.
            File.Delete(Path.Combine(src, "Rogue.cs"));
            File.WriteAllText(Path.Combine(src, "Clean.cs"), "class Clean { string a = \"http://x\"; /* Process.Start(a) */ string b = \"y\"; // new Process()\n}\n");
            Assert.Empty(Violations(root, Path.Combine(root, "src"), [], out _));
        }
        finally
        {
            TestDirectories.DeleteRecursive(root);
        }
    }
}
