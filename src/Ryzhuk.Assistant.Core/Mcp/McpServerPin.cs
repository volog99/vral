using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Safety;
using Ryzhuk.Assistant.Core.Snapshots;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Mcp;

/// <summary>The launch command is a known launcher/interpreter without an exact version or an existing file argument (MCP1AFIX F1).</summary>
public sealed class McpLaunchPolicyException(string message) : InvalidOperationException(message);

/// <summary>
/// Server pin (MCP1a): the launch identity of an MCP server (stdio command resolved to ONE absolute path + arguments +
/// SHA-256 of the executable file and of every argument that is an existing file, or the http URL) is recorded at create
/// or first refresh and verified before every connection. Anything that cannot be computed (executable not found or
/// unreadable) is a mismatch: fail closed, no process is started. The resolved absolute path is what gets launched.
/// </summary>
public static partial class McpServerPin
{
    /// <param name="Fingerprint">Hash of transport, resolved path, arguments and the hashes of argument files.</param>
    /// <param name="ExecutableSha256">SHA-256 of the resolved executable (null for http).</param>
    /// <param name="ResolvedPath">Absolute path of the executable to launch (null for http).</param>
    public sealed record Pin(string Fingerprint, string? ExecutableSha256, string? ResolvedPath = null);

    // Allowlist policy (MCP1AFIX3, fail closed): a stdio command is accepted only as (a) a native executable (PE/ELF/Mach-O header) whose
    // resolved file name is not a known wrapper, pinned by its own SHA-256, or (b) a launcher with an explicit per-launcher exact-version rule.
    // Everything else is refused. Names below are compared after normalisation (lower case, extensions and version suffix stripped).
    // Residual (documented in NEXT.md): an unknown wrapper that is itself a native executable under a name not listed here cannot be told
    // from a native server by name.
    private static readonly HashSet<string> Refused = new(StringComparer.Ordinal)
    {
        "cmd", "powershell", "pwsh", "pwsh-preview", "powershell_ise", "sh", "bash", "zsh", "dash", "ksh", "fish", "csh", "tcsh", "busybox",
        "env", "uv", "npm", "pnpm", "pnpx", "yarn", "corepack", "py", "pyw", "pipx", "pip", "wsl", "start", "cscript", "wscript", "mshta", "xargs", "sudo", "nohup",
        "docker", "docker-compose", "podman", "go", "conda", "mamba", "micromamba", "poetry", "pipenv", "pdm", "hatch", "rye", "pixi", "mise", "volta", "fnm", "nvm", "asdf", "pyenv",
        "tsx", "ts-node", "conhost", "forfiles", "ruby", "perl", "php", "lua", "luajit", "tclsh", "rscript", "julia", "groovy", "jshell", "cargo", "mvn", "gradle", "make", "nix", "nix-shell",
        "nodemon", "ts-node-dev", "pm2", "forever", "rundll32", "regsvr32", "msbuild", "wmic", "explorer", "runas", "schtasks", "bitsadmin", "certutil", "msiexec", "dotnet-script",
        // MCP1FIX-D MED-B: package/command runners and env wrappers (they run a command or package given as an argument) and -c-style interpreters (ipython, jython, graalpy, awk family).
        "supergateway", "mcp-proxy", "dotenv-cli", "dotenv", "env-cmd", "pkgx", "jbang", "python-dotenv", "ipython", "jython", "graalpy", "awk", "gawk", "mawk",
        // MCP1FIX2 MED-C: native exec wrappers and more shells (they run the command given as an argument); Windows launchers pcalua, scriptrunner, wt.
        "timeout", "nice", "setsid", "stdbuf", "chrt", "taskset", "unshare", "flock", "script", "strace", "rbash", "mksh", "ash", "yash", "nu", "pcalua", "scriptrunner", "wt",
        "ionice", "prlimit", "setpriv", "nsenter", "runuser", "su", "doas", "chroot", "time", "watch", "find",
    };

    // Package launchers: the first non-flag argument is the package spec and must be exact. Only flags that cannot add code are allowed before it.
    private static readonly HashSet<string> PackageFlags = new(StringComparer.Ordinal)
    {
        "-y", "--yes", "-q", "--quiet", "--silent", "--no", "--no-install", "--offline", "--prefer-offline",
    };

    [GeneratedRegex(@"\.(exe|cmd|bat|com|ps1)$")]
    private static partial Regex ExecutableExtension();

    [GeneratedRegex(@"[\d._-]+$")]
    private static partial Regex VersionSuffix();

    // Interpreters are recognised by the EXACT name (extensions already stripped) with an optional version suffix (python3.13t, node18, pypy3.10).
    // A prefix match would admit wrappers (nodemon, pythonista) under an interpreter rule.
    // MCP1FIX-C LOW-3: the family may be followed by separator-led tags (python_d, pythonw_d, python3-dbg), never by letters glued to it (nodemon, pythonista).
    [GeneratedRegex(@"^(node|nodejs|python|pythonw|pypy|dotnet|java|javaw)(\d+([._-]\d+)*[a-z]?)?([._-][a-z0-9]+)*$")]
    private static partial Regex InterpreterName();

    // 8.3 short-name marker (~1): the real name behind it is not what the text says.
    [GeneratedRegex(@"~\d")]
    private static partial Regex ShortNameMarker();

    // Defence in depth for a package-launcher spec: no space, shell metacharacter, %, comma, semicolon or other punctuation.
    [GeneratedRegex(@"^[A-Za-z0-9._@/=+-]+\z")]
    private static partial Regex SpecCharacters();

    // MCP1AFIX11: strict semver.org 2.0.0 (the only syntax npm-package-arg reads as a version; anything else, e.g. 1.2.3-a..b, 1.2.3-rc.1. or 999999999999999999.2.3,
    // is a mutable dist-tag the publisher can move after approval). MAJOR.MINOR.PATCH without leading zeros and at most 15 digits (below MAX_SAFE_INTEGER),
    // prerelease identifiers non-empty and numeric ones without leading zeros (also at most 15 digits), build identifiers non-empty.
    // [0-9] and not \d: \d matches other Unicode digits. The lookahead after '@' bounds the whole version (no '@' inside it) to 256 characters.
    private const string SemverNumber = "(?:0|[1-9][0-9]{0,14})";
    private const string SemverPreId = "(?:0|[1-9][0-9]{0,14}|[0-9]*[A-Za-z-][0-9A-Za-z-]*)";
    private const string SemverVersion = "(?=[^@]{1,256}\\z)" + SemverNumber + "\\." + SemverNumber + "\\." + SemverNumber
        + "(?:-" + SemverPreId + "(?:\\." + SemverPreId + ")*)?(?:\\+[0-9A-Za-z-]+(?:\\.[0-9A-Za-z-]+)*)?\\z";

    // npm style: [@scope/]name@1.2.3[-pre][+build]; no URL, git, file, tarball, '#', range or tag.
    [GeneratedRegex("^(@[a-z0-9][a-z0-9._~-]*/)?[a-z0-9][a-z0-9._~-]*@" + SemverVersion, RegexOptions.IgnoreCase)]
    private static partial Regex NpmExactSpec();

    // NuGet style (dnx): Package.Id@1.2.3[-pre][+build], same strict grammar.
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]*@" + SemverVersion)]
    private static partial Regex NuGetExactSpec();

    // PyPI style: name[extras]==1.2.3[.post1|rc1|+local]; no wildcard, range, URL or VCS; the version (no '=' inside it) is at most 256 characters.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*(\[[A-Za-z0-9,._-]+\])?==(?=[^=]{1,256}\z)\d+(\.\d+)*([.+!-]?[0-9A-Za-z]+)*\z")]
    private static partial Regex PythonExactSpec();

    // MCP1AFIX10: a spec ending in an archive suffix is a local file for the launcher even when it looks like an exact version (x@1.2.3+a.tgz).
    [GeneratedRegex(@"\.(tgz|tar\.gz|tar|zip|whl|nupkg|snupkg|gz|egg|bz2|xz|tbz2?|txz|7z|rar|jar|dll)\z", RegexOptions.IgnoreCase)]
    private static partial Regex ArchiveSuffix();

    /// <summary>Normalised name of a file name: lower case, known executable extensions stripped repeatedly (cmd.exe.exe -> cmd).</summary>
    private static string NormalisedName(string fileName)
    {
        var name = fileName.Trim().ToLowerInvariant();
        for (var previous = string.Empty; previous != name;)
        {
            previous = name;
            name = ExecutableExtension().Replace(name, string.Empty);
        }

        return name;
    }

    private static bool IsSeparator(char c) => c is '\\' or '/';

    private static DriveType DefaultDriveType(string root) => OperatingSystem.IsWindows() ? new DriveInfo(root).DriveType : DriveType.Fixed;

    private const string LocationRefusal = "percorso non locale o speciale (rete UNC, prefisso dispositivo/NT, radice senza unita'): non ammesso, il pin aprirebbe una risorsa remota; usare una lettera di unita' fissa o un percorso relativo";

    /// <summary>
    /// G1 path-shape allowlist (MCP1AFIX5). A path text is accepted ONLY as (a) a drive-letter absolute path (X:\ or X:/) on a Fixed drive or
    /// (b) a plain relative path with no leading separator. Everything else is refused from the TEXT, before any File.Exists/GetFullPath/hash:
    /// a leading separator (UNC, \??\, \?\, \.\, root-relative), an NT or long prefix anywhere, a colon outside the drive position,
    /// a drive-relative form (C:x). On a non-Windows host a single-root POSIX absolute path (/x, not //, /?, /.) is the only extra form.
    /// A drive probe that fails is a refusal.
    /// </summary>
    private static string? PathTextRefusal(string text, Func<string, DriveType> probe)
    {
        if (text.Length == 0)
        {
            return null;
        }

        var normalised = text.Replace('/', '\\');
        if (normalised.Contains("\\??\\", StringComparison.Ordinal) || normalised.Contains("\\\\?\\", StringComparison.Ordinal))
        {
            return LocationRefusal;
        }

        if (IsSeparator(text[0]))
        {
            var posixRoot = !OperatingSystem.IsWindows() && text.Length > 1 && text[0] == '/' && !text.Contains('\\') && text[1] is not ('/' or '?' or '.');
            if (!posixRoot)
            {
                return LocationRefusal;
            }
        }

        if (text.Length >= 2 && char.IsAsciiLetter(text[0]) && text[1] == ':')
        {
            if (text.Length < 3 || !IsSeparator(text[2]))
            {
                return "percorso relativo a un'unita' (X:nome) o senza radice: non ammesso, usare X:\\ o un percorso relativo semplice";
            }

            if (text.IndexOf(':', 2) >= 0)
            {
                return "il percorso contiene ':' oltre la lettera di unita' (flusso alternativo NTFS o percorso speciale)";
            }

            try
            {
                if (probe(char.ToUpperInvariant(text[0]) + ":\\") != DriveType.Fixed)
                {
                    return "percorso su un'unita' non locale fissa (rete, rimovibile, CD, RAM o sconosciuta): non ammesso, usare un disco fisso locale";
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return "tipo di unita' non verificabile: percorso rifiutato (rete o unita' sconosciuta)";
            }

            return null;
        }

        return text.Contains(':') ? "il percorso contiene ':' oltre la lettera di unita' (flusso alternativo NTFS o percorso speciale)" : null;
    }

    // An argument "looks like a path" when it carries a separator or a drive-letter prefix; options (-x, --x=...) are not paths.
    private static bool LooksLikePath(string argument) =>
        !argument.StartsWith('-') && (argument.AsSpan().IndexOfAny('/', '\\') >= 0 || (argument.Length >= 2 && char.IsAsciiLetter(argument[0]) && argument[1] == ':'));

    private static string? NetworkRefusal(McpServerDescriptor server, Func<string, DriveType> probe, bool windowsHost)
    {
        if (server.Command is { } command && PathTextRefusal(command, probe) is { } commandRefusal)
        {
            return commandRefusal;
        }

        if (!windowsHost && server.Command is { } posixCommand && HasParentSegment(posixCommand))
        {
            return ParentText;
        }

        foreach (var argument in server.Arguments ?? [])
        {
            if (argument.StartsWith('-'))
            {
                continue;
            }

            // MCP1AFIX7: off Windows the kernel follows a symlink BEFORE applying "..", GetFullPath resolves it as text: the checked file is not the opened one.
            if (!windowsHost && HasParentSegment(argument))
            {
                return ParentText;
            }

            // Every non-option argument, bare names included: node and python open the literal text, .NET drops a trailing dot or space.
            if (SegmentRefusal(argument) is { } segmentRefusal)
            {
                return segmentRefusal;
            }

            if (LooksLikePath(argument) && (PathTextRefusal(argument, probe) ?? ConsistencyRefusal(argument)) is { } refusal)
            {
                return refusal;
            }
        }

        return null;
    }

    private const string ParentText = "il percorso contiene un segmento '..': fuori da Windows il kernel risolve prima un eventuale collegamento simbolico, quindi il file verificato potrebbe non essere quello aperto";

    private static bool HasParentSegment(string text) => text.Split('/', '\\').Contains("..");

    private const string SegmentText = "un segmento del percorso termina con punto o spazio: la normalizzazione di .NET lo scarta ma il programma avviato apre il testo letterale, quindi il file verificato non e' quello eseguito";

    /// <summary>MCP1AFIX6: refuses a raw text with any segment (other than . and ..) ending in a dot or a space, checked on EVERY segment before GetFullPath or any filesystem call.</summary>
    private static string? SegmentRefusal(string text)
    {
        foreach (var segment in text.Split('/', '\\'))
        {
            if (segment.Length > 0 && segment is not ("." or "..") && (segment[^1] == '.' || segment[^1] == ' '))
            {
                return SegmentText;
            }
        }

        return null;
    }

    private const string ConsistencyText = "la normalizzazione del percorso cambia il testo oltre alla risoluzione relativa/assoluta e al verso degli slash: il file verificato non sarebbe quello eseguito";

    /// <summary>
    /// MCP1AFIX6: consistent by construction. The path is rebuilt by hand (root or working directory, then each segment, "." skipped, ".." up one level)
    /// and must equal Path.GetFullPath (injectable for tests) of the raw text modulo separator style, case and a trailing separator; anything else GetFullPath altered is refused.
    /// </summary>
    internal static string? ConsistencyRefusal(string raw, Func<string, string>? fullPath = null)
    {
        try
        {
            var root = Path.GetPathRoot(raw);
            var current = string.IsNullOrEmpty(root) ? Directory.GetCurrentDirectory() : root;
            foreach (var segment in raw[(root?.Length ?? 0)..].Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
            {
                current = segment == "." ? current
                    : segment == ".." ? Path.GetDirectoryName(current.TrimEnd('/', '\\')) is { Length: > 0 } parent ? parent : current
                    : Path.Combine(current, segment);
            }

            return string.Equals(Canonical(current), Canonical((fullPath ?? Path.GetFullPath)(raw)), StringComparison.OrdinalIgnoreCase) ? null : ConsistencyText;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return ConsistencyText;
        }

        static string Canonical(string path) => path.Replace('\\', '/').TrimEnd('/');
    }

    private static string WithoutVersion(string name)
    {
        var stripped = VersionSuffix().Replace(name, string.Empty);
        return stripped.Length > 0 ? stripped : name;
    }

    /// <summary>
    /// Refusal for a command text whose spelling can change meaning under OS normalisation: control characters, a trailing dot or space
    /// (Windows drops them, so the checked name differs from the launched one), ':' after the drive letter (NTFS alternate data stream),
    /// an 8.3 short-name marker in the file name. The name is checked on the raw text; the launch uses the normalised path.
    /// </summary>
    private static string? ShapeRefusal(string command)
    {
        if (command.Any(char.IsControl))
        {
            return "il comando contiene caratteri di controllo";
        }

        if (SegmentRefusal(command) is { } directoryRefusal)
        {
            return directoryRefusal;
        }

        var segment = command[(command.LastIndexOfAny(['/', '\\']) + 1)..];
        if (segment.Length == 0 || segment != segment.Trim() || segment.EndsWith('.'))
        {
            return "il nome del file del comando termina con punto o spazio (o e' vuoto): la normalizzazione del sistema lo cambierebbe";
        }

        var afterDrive = command.Length >= 2 && char.IsAsciiLetter(command[0]) && command[1] == ':' ? command[2..] : command;
        if (afterDrive.Contains(':'))
        {
            return "il comando contiene ':' oltre la lettera di unita' (flusso alternativo NTFS o percorso speciale)";
        }

        if (ShortNameMarker().IsMatch(segment))
        {
            return "il nome del file del comando e' in forma breve 8.3 (~n): indicare il nome completo";
        }

        try
        {
            if (!string.Equals(Path.GetFileName(Path.GetFullPath(command)), segment, StringComparison.Ordinal))
            {
                return "il nome del file del comando cambia con la normalizzazione del percorso";
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "percorso del comando non valido";
        }

        return null;
    }

    /// <summary>Allowlist launch policy (MCP1AFIX3, see the comment above). Returns the refusal reason, or null when the server may be pinned.</summary>
    /// <param name="searchPath">PATH-style list used to resolve a bare command name; null means the process PATH.</param>
    /// <param name="driveTypeProbe">Drive type of a root such as "C:\" (injectable for tests); null uses <see cref="DriveInfo"/>.</param>
    public static string? CheckLaunchPolicy(McpServerDescriptor server, string? searchPath = null, Func<string, DriveType>? driveTypeProbe = null, bool? windowsHost = null, string? ownerRoot = null)
    {
        if (server.Transport != McpTransportKind.Stdio || string.IsNullOrWhiteSpace(server.Command))
        {
            return null;
        }

        // Network paths are refused from the text BEFORE anything touches the filesystem (ValidateCreate runs this before approval).
        var probe = driveTypeProbe ?? DefaultDriveType;
        if (NetworkRefusal(server, probe, windowsHost ?? OperatingSystem.IsWindows()) is { } network)
        {
            return network;
        }

        // A command that fails the shape check is never resolved (resolution would already normalise it).
        return ShapeRefusal(server.Command) is { } shape ? shape : PolicyRefusal(server, ResolveExecutable(server.Command, searchPath, probe), ownerRoot);
    }

    private static string BaseNameOf(string normalisedName) => normalisedName.Contains('.') ? normalisedName[..normalisedName.IndexOf('.')] : normalisedName;

    // The launcher the per-launcher rules apply to: the interpreter family when the name is one (python3.13t -> python), else the version-free base name.
    private static string LauncherName(string normalisedName, string key) =>
        InterpreterName().Match(normalisedName) is { Success: true } match ? match.Groups[1].Value : key;

    /// <summary>
    /// MCP1AFIX11: true when <paramref name="command"/> is a package launcher (npx, uvx, dnx), which reads project configuration (.npmrc, nuget.config, uv.toml,
    /// node_modules/.bin) from its working directory. Same <see cref="LauncherName"/> decision as the launch policy.
    /// </summary>
    /// <summary>MCP1FIX-A: folder name, inside the data root, of the owner MCP root: the only place an interpreter (node, python, dotnet, java) may load its server script from.</summary>
    public const string OwnerRootFolderName = "mcp-servers";

    /// <summary>The owner MCP root of the running host: <c>&lt;data&gt;/mcp-servers</c> (not created here; a missing root refuses every interpreter script, fail closed).</summary>
    public static string DefaultOwnerRoot() => Path.Combine(AssistantDataPaths.ResolveRootDirectory(), OwnerRootFolderName);

    private static readonly AsyncLocal<string?> OwnerRootOverride = new();

    /// <summary>Test seam (InternalsVisibleTo): replaces the default owner root for the current async flow, for tests that go through the registry.</summary>
    internal static IDisposable UseOwnerRootForTests(string root)
    {
        var previous = OwnerRootOverride.Value;
        OwnerRootOverride.Value = root;
        return new RootScope(previous);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> ExtraOwnerRoots = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>Test seam (InternalsVisibleTo): an additional owner root valid in every flow (a Kestrel host does not inherit the async-local override). Only scripts under that folder gain access.</summary>
    internal static IDisposable AddOwnerRootForAllFlowsForTests(string root)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        ExtraOwnerRoots[full] = 0;
        return new ExtraRootScope(full);
    }

    private sealed class ExtraRootScope(string root) : IDisposable
    {
        public void Dispose() => ExtraOwnerRoots.TryRemove(root, out _);
    }

    private static bool IsUnder(string fullPath, string rootFull) =>
        fullPath.StartsWith(rootFull + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private sealed class RootScope(string? previous) : IDisposable
    {
        public void Dispose() => OwnerRootOverride.Value = previous;
    }

    private static bool IsInterpreterLauncher(string launcher) => launcher is "node" or "nodejs" or "python" or "pythonw" or "pypy" or "dotnet" or "java" or "javaw";

    /// <summary>
    /// MCP1FIX-A: true when <paramref name="command"/> starts in a fresh empty launch directory: a package launcher (project config in the cwd) or an interpreter
    /// (a node/python/dotnet process can be steered to a launcher through its cwd: node_modules/.bin, .npmrc, pyvenv.cfg, global.json, nuget.config).
    /// </summary>
    public static bool UsesEmptyLaunchDirectory(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return false;
        }

        var name = NormalisedName(command[(command.LastIndexOfAny(['/', '\\']) + 1)..]);
        var launcher = LauncherName(name, WithoutVersion(BaseNameOf(name)));
        return launcher is "npx" or "uvx" or "dnx" || IsInterpreterLauncher(launcher);
    }

    // MCP1FIX-A: file names (extensions stripped) that are package-manager or SDK entry points; an interpreter running one is a trampoline to code the pin does not cover.
    private static readonly HashSet<string> LauncherEntryNames = new(StringComparer.Ordinal)
    {
        "npx-cli", "npm-cli", "npx", "npm", "pnpm", "pnpx", "yarn", "yarnpkg", "corepack", "pip", "pip3", "pipx", "uv", "uvx", "dnx", "dotnet",
        "bun", "bunx", "deno", "poetry", "pdm", "hatch", "pipenv", "conda", "mamba", "rye", "pixi", "volta", "fnm", "nvm", "tsx", "ts-node",
    };

    // Package directories whose __main__ (or any file) is a launcher: node_modules/<name>, site-packages/<name>, or the package folder itself for __main__.
    private static readonly HashSet<string> LauncherPackages = new(StringComparer.Ordinal)
    {
        "npm", "npx", "pnpm", "yarn", "corepack", "pip", "pipx", "uv", "poetry", "pdm", "hatch", "pipenv", "virtualenv", "conda",
    };

    // MCP1FIX-C MED-2: runner packages (they execute a command line, a script or a package given as an argument) and wrapper entry points.
    private static readonly HashSet<string> RunnerNames = new(StringComparer.Ordinal)
    {
        "cross-env", "concurrently", "npm-run-all", "run-p", "run-s", "zx", "jiti", "npx", "npm", "pnpm", "yarn", "corepack", "pipx", "uv", "pip", "poetry", "hatch",
        "mvnw", "gradlew", "gradle-wrapper", "maven-wrapper", "tsx", "ts-node", "nodemon", "pm2", "forever", "ts-node-dev",
        "inspector", // @modelcontextprotocol/inspector (MCP1FIX-D MED-B); the other new runner names are in Refused, which IsEntryDenied also consults
    };

    // Plausible server script names that are also in the command denylist: not refused as a bare script file name (they stay refused as a package folder).
    private static readonly HashSet<string> GenericScriptNames = new(StringComparer.Ordinal) { "start", "env", "go", "make", "py", "pyw", "explorer" };

    // Options that load or run code; refused anywhere after the interpreter's script (the script may hand them to a runner: nodemon --exec).
    private static readonly HashSet<string> CodeLoadingOptions = new(StringComparer.Ordinal)
    {
        "--exec", "--require", "--import", "--loader", "--experimental-loader", "-e", "--eval", "--print", "-c", "--command", "-m", "-r", "-p", "-x",
    };

    private static bool IsEntryDenied(string name, bool asPackageFolder) =>
        RunnerNames.Contains(name) || LauncherEntryNames.Contains(name) || LauncherPackages.Contains(name)
        || (Refused.Contains(name) && (asPackageFolder || !GenericScriptNames.Contains(name)));

    [GeneratedRegex(@"\.(js|cjs|mjs|ts|py|pyw|pyz|jar|dll|exe|cmd|bat|ps1|sh)$")]
    private static partial Regex ScriptExtension();

    /// <summary>Why <paramref name="path"/> (any spelling, case-insensitive, either separator) names a package launcher entry script; null when it does not.</summary>
    private static string? LauncherEntryReason(string path)
    {
        var segments = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim().ToLowerInvariant()).Where(s => s is not "." and not "").ToArray();
        if (segments.Length == 0)
        {
            return null;
        }

        var name = segments[^1];
        for (var previous = string.Empty; previous != name;)
        {
            previous = name;
            name = ScriptExtension().Replace(name, string.Empty);
        }

        if (IsEntryDenied(name, asPackageFolder: false) || IsEntryDenied(name.Replace('_', '-'), asPackageFolder: false) || name.EndsWith("-wrapper", StringComparison.Ordinal))
        {
            return $"'{name}' e' il punto di ingresso di un launcher di pacchetti, di un runner o di un wrapper";
        }

        for (var i = 0; i < segments.Length - 1; i++)
        {
            var next = segments[i + 1];
            // A scoped package (@scope/name) hides the package folder one segment further.
            if (segments[i] is "node_modules" && next.StartsWith('@') && i + 2 < segments.Length)
            {
                next = segments[i + 2];
            }

            if ((segments[i] is "node_modules" or "site-packages" or "dist-packages" && (IsEntryDenied(next, asPackageFolder: true) || IsEntryDenied(next.Replace('_', '-'), asPackageFolder: true)))
                || (segments[i] == "sdk" && next.Length > 0 && char.IsAsciiDigit(next[0])))
            {
                return $"il percorso attraversa '{segments[i]}/{next}', un launcher di pacchetti, un runner o l'SDK";
            }
        }

        if (name == "__main__" && segments[..^1].Any(s => IsEntryDenied(s, asPackageFolder: true)))
        {
            return "__main__ di un pacchetto launcher";
        }

        return null;
    }

    /// <summary>
    /// MCP1FIX-A HIGH-1: the interpreter rule. The script (at <paramref name="scriptIndex"/>, no option may precede it: FileAt already refused that) must be a real file
    /// under the owner MCP root, reached without a link, and neither it nor any later argument may name a package launcher entry script.
    /// </summary>
    private static string? InterpreterScriptRefusal(string launcher, IReadOnlyList<string> arguments, int scriptIndex, string? ownerRoot)
    {
        var root = OwnerRootOverride.Value ?? ownerRoot ?? DefaultOwnerRoot(); // the async-local override is a test-only seam (internal)
        string rootFull;
        string scriptFull;
        try
        {
            scriptFull = Path.GetFullPath(arguments[scriptIndex]);
            rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            if (!IsUnder(scriptFull, rootFull))
            {
                // Test seam only: roots added with allFlows (a Kestrel host does not inherit the async-local override).
                rootFull = ExtraOwnerRoots.Keys.FirstOrDefault(extra => IsUnder(scriptFull, extra)) ?? rootFull;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return $"il comando '{launcher}': radice dei server MCP o script non valido";
        }

        if (!Directory.Exists(rootFull))
        {
            return $"il comando '{launcher}' richiede che lo script sia nella cartella dei server MCP del proprietario ({OwnerRootFolderName} nella cartella dati), che non esiste: fail closed";
        }

        if (!IsUnder(scriptFull, rootFull))
        {
            return $"il comando '{launcher}' richiede che lo script sia dentro la cartella dei server MCP del proprietario ({OwnerRootFolderName} nella cartella dati)";
        }

        if (PathHasLink(rootFull, scriptFull))
        {
            return $"il comando '{launcher}': lo script e' raggiunto attraverso un link (symlink o junction) dentro la cartella dei server MCP: non ammesso";
        }

        if (LauncherEntryReason(scriptFull[(rootFull.Length + 1)..]) is { } entry)
        {
            return $"il comando '{launcher}' non puo' eseguire uno script di launcher (trampolino verso codice fuori dal pin): {entry}";
        }

        for (var i = scriptIndex + 1; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (LaterArgumentRefusal(argument) is { } code)
            {
                return $"il comando '{launcher}': un argomento successivo allo script {code}";
            }

            var value = argument.StartsWith('-') && argument.Contains('=') ? argument[(argument.IndexOf('=') + 1)..] : argument;

            // MCP1FIX-D MED-B: the name denylist above cannot see through quoting or shell syntax (n^px, n''px, x & evil.exe). An argument is plain text: no shell metacharacter,
            // no quote, no whitespace, unless it is an existing file under the owner root (the only thing the pin can prove).
            // MCP1FIX2 review: the option prefix (--name=) must itself be a plain option name, or the owner-file value would exempt a payload placed in the prefix.
            var plainOptionPrefix = argument.StartsWith('-') && argument.Contains('=') && OptionName().IsMatch(argument[..argument.IndexOf('=')]);
            if (!(IsOwnerFile(argument, rootFull) || (plainOptionPrefix && IsOwnerFile(value, rootFull))))
            {
                if (argument.IndexOfAny(ShellMetacharacters) >= 0)
                {
                    return $"il comando '{launcher}': un argomento successivo allo script contiene metacaratteri di shell o virgolette (; & | ` $ ^ % < > ' \" o a capo)";
                }

                if (argument.Any(char.IsWhiteSpace))
                {
                    return $"il comando '{launcher}': un argomento successivo allo script contiene spazi e non e' un file esistente nella cartella dei server MCP (una riga di comando non e' ammessa)";
                }

                // MCP1FIX2 MED-A: off Windows the argument may reach /bin/sh through the script; backslash, globs and braces change the words it sees.
                if (!OperatingSystem.IsWindows() && !PosixPlainArgument().IsMatch(argument))
                {
                    return $"il comando '{launcher}': un argomento successivo allo script contiene caratteri non ammessi (solo lettere, cifre e . _ / = + : @ -)";
                }
            }

            var pathLike = value.IndexOfAny(['/', '\\']) >= 0 || ScriptExtension().IsMatch(value.Trim().ToLowerInvariant()) || IsExistingFile(value);
            if (pathLike && LauncherEntryReason(value) is { } later)
            {
                return $"il comando '{launcher}': un argomento successivo allo script nomina un launcher ({later})";
            }
        }

        return null;
    }

    [GeneratedRegex(@"^--?[A-Za-z0-9][A-Za-z0-9-]*\z")]
    private static partial Regex OptionName();

    [GeneratedRegex(@"^[A-Za-z0-9._/=+:@-]*\z")]
    private static partial Regex PosixPlainArgument();

    private static readonly char[] ShellMetacharacters = [';', '&', '|', '`', '$', '^', '%', '<', '>', '\'', '"', '\r', '\n', '\0'];

    // An existing regular file under the owner root, reached without a link; the only later-argument form allowed to carry whitespace or shell characters.
    private static bool IsOwnerFile(string argument, string rootFull)
    {
        if (string.IsNullOrWhiteSpace(argument) || !IsExistingFile(argument))
        {
            return false;
        }

        try
        {
            var full = Path.GetFullPath(argument);
            return (IsUnder(full, rootFull) || ExtraOwnerRoots.Keys.Any(extra => IsUnder(full, extra))) && !PathHasLink(rootFull, full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static readonly char[] CommandTokenSeparators = [' ', '\t', '\r', '\n', ';', '&', '|', '"', '\'', '`', '(', ')', ',', '='];

    // Interpreter names that count as a launcher command word only inside a multi-word argument ("node -e ..."), not as a lone value such as --runtime node.
    private static bool IsInterpreterWord(string word) => InterpreterName().IsMatch(word);

    /// <summary>
    /// MCP1FIX-C MED-2: why a later argument (after the interpreter's script) is refused; null when it is acceptable. The script may hand its arguments to a runner
    /// (nodemon --exec "npx -y evil@latest"), so (a) a code-loading option, (b) a launcher/runner command word inside the text (split on whitespace and shell
    /// punctuation, path and extension stripped, case-insensitive) and (c) in a multi-word argument an interpreter name or option, are refused.
    /// </summary>
    private static string? LaterArgumentRefusal(string argument)
    {
        if (argument.StartsWith('-') && CodeLoadingOptions.Contains(argument.Split(['=', ' ', '\t'], 2)[0].ToLowerInvariant()))
        {
            return "e' un'opzione che carica o esegue codice (--exec, --require, --import, --loader, -e, --eval, -c, -m)";
        }

        // argparse-style parsers accept an abbreviated long option (--exe= is --exec=): refuse any prefix (2 letters or more) of a listed long option.
        if (argument.StartsWith("--", StringComparison.Ordinal) && argument.Split('=', 2)[0].ToLowerInvariant() is { Length: > 3 } longName
            && CodeLoadingOptions.Any(o => o.StartsWith("--", StringComparison.Ordinal) && o.StartsWith(longName, StringComparison.Ordinal)))
        {
            return "e' l'abbreviazione di un'opzione lunga che carica o esegue codice (--exe = --exec)";
        }

        // MCP1FIX2 MED-B: a short option glued to its value (-mpip, -cCODE, -pe) is the same option.
        // Grouped letters count too (-Bmpip is -B -m pip for CPython): any letter before an '=' that is a listed short option.
        if (argument.Length > 2 && argument[0] == '-' && argument[1] != '-' && argument.TakeWhile(c => c != '=').Skip(1).Any(c => CodeLoadingOptions.Contains("-" + char.ToLowerInvariant(c))))
        {
            return "e' un'opzione breve che carica o esegue codice con il valore attaccato (-mpip, -cCODE, -pe)";
        }

        var multiWord = argument.IndexOfAny([' ', '\t', '\r', '\n']) >= 0;
        var seenWord = false;
        foreach (var raw in argument.Split(CommandTokenSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            var token = raw[(raw.LastIndexOfAny(['/', '\\']) + 1)..].Trim().ToLowerInvariant();
            if (token.Length == 0)
            {
                continue;
            }

            if (multiWord && CodeLoadingOptions.Contains(token))
            {
                return "contiene un'opzione che carica o esegue codice";
            }

            for (var previous = string.Empty; previous != token;)
            {
                previous = token;
                token = ScriptExtension().Replace(token, string.Empty);
            }

            // The first non-option word of a multi-word argument is in command position: the full denylist applies there (go run, env X=1, make).
            // MCP1FIX-D MED-B: also for a single bare word (go, start, env): the script may hand the argument to a runner as a command. An option value (--mode=start) keeps the narrower rule.
            var commandPosition = !seenWord && !token.StartsWith('-') && !argument.StartsWith('-');
            seenWord |= !token.StartsWith('-');
            if (IsEntryDenied(token, commandPosition) || IsEntryDenied(token.Replace('_', '-'), commandPosition) || ((multiWord || commandPosition) && IsInterpreterWord(token)))
            {
                return $"contiene il comando di un launcher o runner ('{token}')";
            }
        }

        return null;
    }

    // A link (symlink, junction, any reparse point) on the way from the owner root down to the script moves the real file elsewhere.
    private static bool PathHasLink(string rootFull, string scriptFull)
    {
        try
        {
            for (var current = scriptFull; ; current = Path.GetDirectoryName(current)!)
            {
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                {
                    return true;
                }

                if (string.Equals(current, rootFull, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) || Path.GetDirectoryName(current) is null)
                {
                    return false;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return true; // unreadable: not proven link-free, refused
        }
    }

    public static bool IsPackageLauncher(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return false;
        }

        var name = NormalisedName(command[(command.LastIndexOfAny(['/', '\\']) + 1)..]);
        return LauncherName(name, WithoutVersion(BaseNameOf(name))) is "npx" or "uvx" or "dnx";
    }

    private static string? PolicyRefusal(McpServerDescriptor server, string? resolved, string? ownerRoot)
    {
        var command = server.Command!;
        if (ShapeRefusal(command) is { } shape)
        {
            return shape;
        }

        var arguments = server.Arguments ?? [];
        if (arguments.Any(a => a.Contains('\0')))
        {
            return "argomento non valido";
        }

        // The name judged is the one of the RESOLVED full path (what actually runs); an unresolved command is judged by its own name.
        if (resolved is not null && ShapeRefusal(resolved) is { } resolvedShape)
        {
            return resolvedShape;
        }

        var fileName = resolved is null ? command[(command.LastIndexOfAny(['/', '\\']) + 1)..] : Path.GetFileName(resolved);
        var name = NormalisedName(fileName);
        var baseName = BaseNameOf(name);
        var key = WithoutVersion(baseName);
        // MCP1AFIX12: bun, bunx and deno are not supported at all. Bun reads its root subcommands (x, install, exec) BEFORE a file argument and loads ./bunfig.toml and
        // package.json from the host cwd, so no file check can prove which code runs; it cannot be exercised here either. Fail closed, never an allowlist entry.
        if (key is "bun" or "bunx" or "deno")
        {
            return $"il lanciatore '{key}' non supportato: bun, bunx e deno non sono ammessi come server MCP (sottocomandi come 'bun x' o file di configurazione del progetto cambierebbero il codice eseguito), usare node, python, dotnet, npx, uvx o dnx";
        }

        if (Refused.Contains(name) || Refused.Contains(baseName) || Refused.Contains(key) || Refused.Contains(WithoutVersion(name)))
        {
            return $"il comando '{key}' e' una shell, un meta-launcher o un wrapper: non e' ammesso come server MCP, indicare direttamente l'interprete o il pacchetto con versione esatta";
        }

        // MCP1FIX2 MED-C: a symlink alias (srv -> /usr/bin/timeout) is judged on its final target name too.
        if (resolved is not null && LinkTargetFileName(resolved) is { } targetFile)
        {
            var targetName = NormalisedName(targetFile);
            var targetBase = BaseNameOf(targetName);
            var targetKey = WithoutVersion(targetBase);
            if (targetKey is "bun" or "bunx" or "deno" || Refused.Contains(targetName) || Refused.Contains(targetBase) || Refused.Contains(targetKey) || Refused.Contains(WithoutVersion(targetName)))
            {
                return $"il comando '{key}' e' un collegamento a '{targetKey}', una shell, un meta-launcher o un wrapper: non e' ammesso come server MCP";
            }

            // A link to an interpreter or package launcher would run under the link's own name, skipping that launcher's rules: refuse (run the real name instead).
            // The common case (dotnet -> /usr/share/dotnet/dotnet, node -> node22) keeps the same launcher and stays allowed.
            if (IsLauncherFamily(LauncherName(targetName, targetKey)) && !IsLauncherFamily(LauncherName(name, key)))
            {
                return $"il comando '{key}' e' un collegamento a '{targetKey}', un interprete o launcher diverso: indicare direttamente '{targetKey}'";
            }
        }

        // Per-launcher rule: exactly ONE argument names the code and it must carry an exact version (package launchers) or be an existing file hashed into the pin (interpreters).
        var launcher = LauncherName(name, key);
        // G2: '@file' is a response file for dnx, dotnet, java, node, python... and adds code or options outside the pin. Refused for EVERY command;
        // the only '@' text accepted is an exact scoped npm package (@scope/name@1.2.3) for npx, which never expands response files.
        foreach (var argument in arguments)
        {
            if (argument.StartsWith('@') && !(launcher is "npx" && NpmExactSpec().IsMatch(argument)))
            {
                return $"il comando '{launcher}' non ammette argomenti che iniziano con '@' (file di risposta @file espansi dal launcher, codice fuori dal pin)";
            }
        }

        bool? codeOk = launcher switch
        {
            "node" or "nodejs" or "python" or "pythonw" or "pypy" => FileAt(arguments, 0),
            "npx" => PackageCode(arguments, NpmExactSpec()),
            "uvx" => PackageCode(arguments, PythonExactSpec()),
            "dnx" => PackageCode(arguments, NuGetExactSpec()) && arguments.Where(a => a.StartsWith('-')).All(PackageFlags.Contains), // dnx options may follow the package (--source, --version)
            "dotnet" => FileAt(arguments, arguments.Count > 0 && arguments[0] == "exec" ? 1 : 0, ".dll"),
            "java" or "javaw" => arguments.Count > 0 && arguments[0] == "-jar" ? FileAt(arguments, 1) : false,
            _ => null,
        };

        if (codeOk == false)
        {
            return $"il comando '{key}' richiede che l'argomento che nomina il codice sia una versione esatta (pacchetto@1.2.3, pacchetto==1.2.3) o un file esistente non iniziante con '-' (dotnet: .dll): il pin non coprirebbe il codice del server";
        }

        // MCP1FIX-A HIGH-1: an interpreter whose script is a package-manager entry point (node npx-cli.js, python pipx/__main__.py, dotnet sdk/dotnet.dll tool exec)
        // runs code the pin does not cover; the script must be a plain file under the owner root and no later argument may name a launcher script.
        if (codeOk == true && IsInterpreterLauncher(launcher))
        {
            var scriptIndex = launcher is "dotnet" && arguments[0] == "exec" ? 1 : launcher is "java" or "javaw" ? 1 : 0;
            if (InterpreterScriptRefusal(launcher, arguments, scriptIndex, ownerRoot) is { } interpreterRefusal)
            {
                return interpreterRefusal;
            }
        }

        // Every file needs a native executable header, except the npm/NuGet script shims: G3 the EXACT file name npx.cmd / dnx.cmd
        // (not a name cut at the first dot) with a native node.exe / dotnet.exe in the same directory.
        if (resolved is not null && !IsNativeExecutable(resolved) && !IsPackageShim(resolved))
        {
            return $"il comando '{key}' non e' un eseguibile nativo (PE/ELF/Mach-O): script, shim e wrapper sono ammessi solo come npx.cmd (con node.exe accanto) e dnx.cmd (con dotnet.exe accanto) con versione esatta";
        }

        if (resolved is not null
            && (resolved.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || resolved.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
            && arguments.Any(a => a.IndexOfAny(['&', '|', '<', '>', '^', '%', '"', '\r', '\n']) >= 0))
        {
            return "un target .cmd/.bat non ammette argomenti con & | < > ^ % virgolette o a capo: la shell li interpreterebbe";
        }

        return null;
    }

    private static bool IsLauncherFamily(string launcher) => launcher is "npx" or "uvx" or "dnx" || IsInterpreterLauncher(launcher);

    // File name of the final target of a symlink chain; null when <paramref name="path"/> is not a link or the chain cannot be read.
    private static string? LinkTargetFileName(string path)
    {
        try
        {
            return File.ResolveLinkTarget(path, returnFinalTarget: true) is { } target ? target.Name : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsPackageShim(string resolved)
    {
        var name = Path.GetFileName(resolved);
        var interpreter = string.Equals(name, "npx.cmd", StringComparison.OrdinalIgnoreCase) ? "node.exe"
            : string.Equals(name, "dnx.cmd", StringComparison.OrdinalIgnoreCase) ? "dotnet.exe"
            : null;
        var directory = Path.GetDirectoryName(resolved);
        if (interpreter is null || directory is null)
        {
            return false;
        }

        var neighbour = Path.Combine(directory, interpreter);
        return File.Exists(neighbour) && IsNativeExecutable(neighbour);
    }

    // PE ("MZ"), ELF (0x7F "ELF") or thin Mach-O magic. Unreadable means not proven native: refused (fail closed).
    private static bool IsNativeExecutable(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var magic = new byte[4];
            var read = stream.ReadAtLeast(magic, 4, throwOnEndOfStream: false);
            if (read >= 2 && magic[0] == 0x4D && magic[1] == 0x5A)
            {
                return true;
            }

            if (read < 4)
            {
                return false;
            }

            return (magic[0] == 0x7F && magic[1] == 0x45 && magic[2] == 0x4C && magic[3] == 0x46)
                || (magic[0] == 0xFE && magic[1] == 0xED && magic[2] == 0xFA && (magic[3] == 0xCE || magic[3] == 0xCF))
                || (magic[3] == 0xFE && magic[2] == 0xED && magic[1] == 0xFA && (magic[0] == 0xCE || magic[0] == 0xCF));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // true: the argument naming the code is acceptable; false: refused.
    private static bool FileAt(IReadOnlyList<string> arguments, int index, string? extension = null) =>
        index < arguments.Count && !arguments[index].StartsWith('-') && IsExistingFile(arguments[index])
        && (extension is null || arguments[index].EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    // MCP1AFIX9: a package launcher accepts NO file form (npx reads an existing file through libnpmexec's local-bin branch and runs it via cmd.exe, so the
    // hashed file is never what runs): only the exact-version registry spec, and only when the whole argument stays in [A-Za-z0-9._@/=+-].
    private static bool PackageCode(IReadOnlyList<string> arguments, Regex exactSpec)
    {
        foreach (var argument in arguments)
        {
            if (argument.StartsWith('-'))
            {
                if (!PackageFlags.Contains(argument))
                {
                    return false; // --package=evil@latest, -p, --from, --config, --source...: could add code the pin does not cover
                }

                continue;
            }

            return !ArchiveSuffix().IsMatch(argument) && SpecCharacters().IsMatch(argument) && exactSpec.IsMatch(argument);
        }

        return false;
    }

    /// <summary>Computes the current pin of <paramref name="server"/>; throws <see cref="InvalidOperationException"/> when it cannot be computed or the launch policy refuses it.</summary>
    /// <param name="searchPath">PATH-style directory list used to resolve a bare command name; null means the process PATH.</param>
    public static Pin Compute(McpServerDescriptor server, string? searchPath = null, Func<string, DriveType>? driveTypeProbe = null, bool? windowsHost = null, string? ownerRoot = null)
    {
        var probe = driveTypeProbe ?? DefaultDriveType;
        if (server.Transport != McpTransportKind.Http && NetworkRefusal(server, probe, windowsHost ?? OperatingSystem.IsWindows()) is { } network)
        {
            throw new McpLaunchPolicyException(network);
        }

        if (server.Transport == McpTransportKind.Http)
        {
            var url = server.Url ?? throw new InvalidOperationException("url mancante");
            return new Pin(CanonicalJson.Sha256Hex(new { transport = "http", url }), null);
        }

        var command = server.Command ?? throw new InvalidOperationException("command mancante");
        if (!string.IsNullOrWhiteSpace(command) && ShapeRefusal(command) is { } shapeRefusal)
        {
            throw new McpLaunchPolicyException(shapeRefusal);
        }

        // Resolved ONCE: the path the policy judged and hashed is the path that is launched.
        var resolvedOnce = string.IsNullOrWhiteSpace(command) ? null : ResolveExecutable(command, searchPath, probe);
        if (!string.IsNullOrWhiteSpace(command) && PolicyRefusal(server, resolvedOnce, ownerRoot) is { } refusal)
        {
            throw new McpLaunchPolicyException(refusal);
        }

        var resolved = resolvedOnce ?? throw new InvalidOperationException("eseguibile non trovato: " + UntrustedText.Bound(UntrustedText.StripInvisible(command), 120));
        try
        {
            var hash = HashFile(resolved);
            var argumentFiles = new List<object>();
            var index = 0;
            foreach (var argument in server.Arguments ?? [])
            {
                if (IsExistingFile(argument))
                {
                    argumentFiles.Add(new { index, sha256 = HashFile(Path.GetFullPath(argument)) });
                }

                index++;
            }

            var fingerprint = CanonicalJson.Sha256Hex(new { transport = "stdio", path = resolved, arguments = server.Arguments ?? [], argument_files = argumentFiles });
            return new Pin(fingerprint, hash, resolved);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("eseguibile illeggibile");
        }
    }

    /// <summary>True when <paramref name="server"/> has a stored pin and the freshly computed one is identical.</summary>
    public static bool Matches(McpServerDescriptor server, Pin current) =>
        server.PinFingerprint is { } fingerprint
        && string.Equals(fingerprint, current.Fingerprint, StringComparison.Ordinal)
        && string.Equals(server.PinExecutableSha256, current.ExecutableSha256, StringComparison.Ordinal);

    private static bool IsExistingFile(string argument)
    {
        if (string.IsNullOrWhiteSpace(argument) || argument.Contains('\0'))
        {
            return false;
        }

        if (SegmentRefusal(argument) is not null || ConsistencyRefusal(argument) is not null)
        {
            return false;
        }

        try
        {
            return File.Exists(Path.GetFullPath(argument));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    // FileShare.Read: a concurrent writer makes the open fail (fail closed) instead of racing the hash.
    private static string HashFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static string? ResolveExecutable(string command, string? searchPath, Func<string, DriveType> probe)
    {
        if (command.Contains(Path.DirectorySeparatorChar) || command.Contains(Path.AltDirectorySeparatorChar) || Path.IsPathRooted(command))
        {
            var full = Path.GetFullPath(command);
            return File.Exists(full) ? full : null;
        }

        // Windows CreateProcess would also look in the application and working directories; the resolution here
        // is the only one used (the absolute result is launched), so those never take part.
        var extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD").Split(';', StringSplitOptions.RemoveEmptyEntries)
            : [];
        foreach (var dir in (searchPath ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var extension in extensions.Append(string.Empty))
            {
                try
                {
                    var directory = dir.Trim().Trim('"');
                    if (PathTextRefusal(directory, probe) is not null)
                    {
                        continue; // a PATH entry on a share or a non-fixed drive is never searched
                    }

                    if (!Path.IsPathRooted(directory))
                    {
                        continue; // a relative PATH entry depends on the working directory: not a stable identity
                    }

                    var candidate = Path.GetFullPath(Path.Combine(directory, command + extension));
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    // Malformed PATH entry: skip it.
                }
            }
        }

        return null;
    }
}
