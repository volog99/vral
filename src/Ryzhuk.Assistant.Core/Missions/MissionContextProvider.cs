using System.Globalization;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.Missions;

/// <summary>
/// Punto di estensione (E-16, INCARICO MIS requisito 3): contesto del repository da
/// iniettare nel messaggio di sistema dell'esecutore e del revisore di una missione.
/// Oggi l'unica implementazione e' <see cref="RepositoryMapContextProvider"/>
/// (deterministica, nessun modello); il Context Engine (RFC-024) la sostituira'
/// registrando un'altra implementazione in <c>DependencyInjection</c>, senza toccare
/// <see cref="MissionRunner"/>. Contratto: testo pronto per il prompt (stringa vuota =
/// nessun contesto), mai contenuto di file segreti, lunghezza entro il budget che
/// l'implementazione dichiara.
/// </summary>
public interface IMissionContextProvider
{
    Task<string> BuildAsync(MissionRecord mission, CancellationToken ct);
}

/// <summary>
/// Contesto deterministico della cartella di lavoro della missione: mappa (riassunta per
/// cartella sui repository grandi), file di istruzioni del progetto, manifest e file piu'
/// pertinenti all'obiettivo. Stesso input (albero + obiettivo) = stesso testo, byte per
/// byte: ordinamenti ordinali ovunque, nessuna data, nessuna casualita'. Esclude i file
/// <c>.env*</c>, le chiavi/certificati per nome e ogni file il cui contenuto corrisponde
/// a un pattern di <see cref="SecretRedactor"/>.
/// </summary>
public sealed class RepositoryMapContextProvider : IMissionContextProvider
{
    public const string BudgetEnvVar = "RYZHUK_ASSISTANT_MISSION_CONTEXT_CHARS";
    public const int DefaultBudgetChars = 24_000;
    public const string Heading = "## Contesto del repository (calcolato all'avvio o alla ripresa della missione)";

    private const int MaxFilesWalked = 20_000;
    private const int MaxFilesListedInFull = 300;
    private const int MaxRelevanceFileBytes = 256 * 1024;
    private const int MaxRelevanceFilesScanned = 3000;
    private const int MaxRelevantFiles = 10;
    private const int MaxMatchingLinesPerFile = 3;
    private const int MaxInstructionChars = 3000;
    private const int MaxGoalWords = 20;

    /// <summary>Shared with the read-only repository self-inspection (TASK-003b) so both walkers skip the same noise directories.</summary>
    internal static readonly HashSet<string> ExcludedDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "dist", "build", ".next", "bin", "obj", "coverage", "generated", ".turbo", "vendor",
    };

    private static readonly string[] InstructionFiles = ["AGENTS.md", "CLAUDE.md", ".clinerules", ".cursorrules", "CONTRIBUTING.md", "README.md"];

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        // italiano
        "alla", "alle", "allo", "agli", "anche", "ancora", "avere", "come", "cosa", "dalla", "dalle", "dallo", "dagli", "degli", "della", "delle", "dello",
        "deve", "devi", "devono", "dopo", "dove", "essere", "fare", "hanno", "loro", "molto", "nella", "nelle", "nello", "negli", "ogni", "oppure", "perche",
        "perché", "poi", "prima", "quale", "quali", "quando", "quella", "quelle", "quello", "questa", "queste", "questo", "sono", "senza", "sulla", "sulle",
        "sullo", "tutti", "tutte", "tutto", "venga", "viene", "vuoi", "aggiungi", "modifica", "crea", "rendi", "file",
        // inglese
        "about", "after", "also", "been", "before", "could", "each", "from", "have", "into", "just", "make", "more", "only", "should", "some", "than",
        "that", "their", "them", "then", "there", "these", "they", "this", "those", "were", "what", "when", "which", "will", "with", "would", "your",
        "files", "please", "need", "want", "must",
    };

    private readonly SecretRedactor _redactor;
    private readonly IPermissionCheck _permissionCheck;

    public RepositoryMapContextProvider(SecretRedactor redactor, IPermissionCheck permissionCheck, int budgetChars = DefaultBudgetChars)
    {
        _redactor = redactor;
        _permissionCheck = permissionCheck;
        BudgetChars = budgetChars;
    }

    /// <summary>Budget massimo in caratteri del testo prodotto (0 = contesto disattivato).</summary>
    public int BudgetChars { get; }

    /// <summary>Budget da <see cref="BudgetEnvVar"/>: intero &gt;= 0 (0 disattiva il contesto); assente o non valido = <see cref="DefaultBudgetChars"/>.</summary>
    public static int ResolveBudget(string? raw) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 0 ? value : DefaultBudgetChars;

    public Task<string> BuildAsync(MissionRecord mission, CancellationToken ct)
    {
        // PERMREAL1C: with repo_read off a mission with a repository gets an empty context and no file is read.
        if (mission.RepositoryId is not null && !RepoReadGate.CheckSelfInitiative(_permissionCheck, "mission.context", mission.Id).Allowed)
        {
            return Task.FromResult("");
        }

        return Task.Run(() => Build(mission.WorkingFolder, mission.Goal, ct), ct);
    }

    /// <summary>Costruzione sincrona (pubblica per i test): stesso risultato di <see cref="BuildAsync"/>.</summary>
    public string Build(string root, string goal, CancellationToken ct = default)
    {
        if (BudgetChars <= 0 || string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            return "";
        }

        root = Path.GetFullPath(root);
        var (files, walkTruncated) = WalkFiles(root, ct);

        var sb = new StringBuilder();
        sb.Append(Heading).Append('\n');
        sb.Append("Cartelle escluse: ").Append(string.Join(", ", ExcludedDirNames.Order(StringComparer.Ordinal))).Append(". ");
        sb.Append("Preferisci fs.edit per modificare file esistenti e fs.read con start_line/end_line per i file lunghi.\n\n");

        AppendSection(sb, "### Mappa della cartella di lavoro", BuildMap(files, walkTruncated), Share(0.35));
        AppendSection(sb, "### Istruzioni del progetto", BuildInstructions(root, ct), Share(0.25));
        AppendSection(sb, "### Manifest", BuildManifests(root, files, ct), Share(0.15));
        AppendSection(sb, "### File piu' pertinenti all'obiettivo", BuildRelevant(root, files, goal, ct), BudgetChars - sb.Length);

        var text = sb.ToString().TrimEnd('\n');
        if (text.Length > BudgetChars)
        {
            const string marker = "\n[contesto troncato al budget]";
            text = BudgetChars > marker.Length ? text[..(BudgetChars - marker.Length)] + marker : text[..BudgetChars];
        }

        return text;
    }

    private int Share(double fraction) => (int)(BudgetChars * fraction);

    private static void AppendSection(StringBuilder sb, string title, string body, int maxChars)
    {
        if (string.IsNullOrWhiteSpace(body) || maxChars <= title.Length + 20)
        {
            return;
        }

        var room = maxChars - title.Length - 2;
        const string cut = "\n[sezione troncata]";
        var content = body.Length <= room ? body : body[..Math.Max(0, room - cut.Length)] + cut;
        sb.Append(title).Append('\n').Append(content.TrimEnd('\n')).Append("\n\n");
    }

    /// <summary>Tutti i file (percorsi relativi con '/', ordinati) fuori dalle cartelle escluse; i link simbolici a cartelle non si seguono.</summary>
    private static (List<string> Files, bool Truncated) WalkFiles(string root, CancellationToken ct)
    {
        var result = new List<string>();
        var stack = new Stack<string>();
        stack.Push(root);
        var truncated = false;
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            string[] subDirs, files;
            try
            {
                subDirs = Directory.GetDirectories(dir);
                files = Directory.GetFiles(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                if (result.Count >= MaxFilesWalked)
                {
                    truncated = true;
                    break;
                }

                if (!IsSecretFileName(file))
                {
                    result.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
                }
            }

            foreach (var sub in subDirs.OrderByDescending(d => d, StringComparer.Ordinal))
            {
                if (ExcludedDirNames.Contains(Path.GetFileName(sub)) || IsLink(sub))
                {
                    continue;
                }

                stack.Push(sub);
            }
        }

        result.Sort(StringComparer.Ordinal);
        return (result, truncated);
    }

    private static bool IsLink(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static string BuildMap(List<string> files, bool walkTruncated)
    {
        var sb = new StringBuilder();
        if (files.Count <= MaxFilesListedInFull)
        {
            sb.Append(files.Count).Append(" file:\n");
            foreach (var f in files)
            {
                sb.Append(f).Append('\n');
            }
        }
        else
        {
            // Repository grande: file della radice elencati, il resto riassunto per
            // cartella (primi due livelli) con il conteggio dei file.
            sb.Append(files.Count).Append(walkTruncated ? "+" : "").Append(" file, riassunti per cartella (primi due livelli):\n");
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var f in files)
            {
                var parts = f.Split('/');
                if (parts.Length == 1)
                {
                    sb.Append(f).Append('\n');
                    continue;
                }

                var key = parts.Length == 2 ? parts[0] + "/" : parts[0] + "/" + parts[1] + "/";
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }

            foreach (var (dir, count) in counts)
            {
                sb.Append(dir).Append(" (").Append(count).Append(" file)\n");
            }
        }

        return sb.ToString();
    }

    private string BuildInstructions(string root, CancellationToken ct)
    {
        var sb = new StringBuilder();
        foreach (var name in InstructionFiles)
        {
            ct.ThrowIfCancellationRequested();
            var full = Path.Combine(root, name);
            if (File.Exists(full))
            {
                AppendFileExcerpt(sb, name, full, MaxInstructionChars);
            }
            else if (Directory.Exists(full) && !IsLink(full))
            {
                // .clinerules come cartella: ogni file diretto, in ordine.
                foreach (var file in SafeGetFiles(full).Order(StringComparer.Ordinal))
                {
                    AppendFileExcerpt(sb, name + "/" + Path.GetFileName(file), file, MaxInstructionChars);
                }
            }
        }

        return sb.ToString();
    }

    private string BuildManifests(string root, List<string> files, CancellationToken ct)
    {
        var sb = new StringBuilder();
        foreach (var rel in files.Where(f => Path.GetFileName(f) == "package.json" && f.Count(c => c == '/') <= 3))
        {
            ct.ThrowIfCancellationRequested();
            var text = ReadSafeText(Path.Combine(root, rel));
            if (text is null)
            {
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(text);
                var name = doc.RootElement.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                sb.Append(rel).Append(name is null ? "" : $" ({name})").Append(": script ");
                if (doc.RootElement.TryGetProperty("scripts", out var scripts) && scripts.ValueKind == JsonValueKind.Object)
                {
                    var entries = scripts.EnumerateObject().Select(p => $"{p.Name}=\"{Shorten(p.Value.ToString(), 120)}\"").ToList();
                    sb.Append(entries.Count == 0 ? "(nessuno)" : string.Join("; ", entries));
                }
                else
                {
                    sb.Append("(nessuno)");
                }

                sb.Append('\n');
            }
            catch (JsonException)
            {
                sb.Append(rel).Append(": JSON non valido\n");
            }
        }

        foreach (var name in new[] { "pnpm-workspace.yaml", "pyproject.toml" })
        {
            var full = Path.Combine(root, name);
            if (File.Exists(full))
            {
                AppendFileExcerpt(sb, name, full, 1500);
            }
        }

        var dotnet = files.Where(f => f.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).ToList();
        if (dotnet.Count > 0)
        {
            sb.Append(".NET: ").Append(string.Join(", ", dotnet.Take(60))).Append(dotnet.Count > 60 ? $" (+{dotnet.Count - 60})" : "").Append('\n');
        }

        return sb.ToString();
    }

    private string BuildRelevant(string root, List<string> files, string goal, CancellationToken ct)
    {
        var words = GoalWords(goal);
        if (words.Count == 0)
        {
            return "";
        }

        var scored = new List<(string Path, int Score, List<string> Lines)>();
        var scanned = 0;
        foreach (var rel in files)
        {
            ct.ThrowIfCancellationRequested();
            if (scanned >= MaxRelevanceFilesScanned)
            {
                break;
            }

            if (IsSecretFileName(rel))
            {
                continue;
            }

            var full = Path.Combine(root, rel);
            long length;
            try
            {
                length = new FileInfo(full).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (length == 0 || length >= MaxRelevanceFileBytes)
            {
                continue;
            }

            scanned++;
            var text = ReadSafeText(full);
            if (text is null)
            {
                continue;
            }

            var score = 0;
            var lowerPath = rel.ToLowerInvariant();
            foreach (var w in words)
            {
                if (lowerPath.Contains(w, StringComparison.Ordinal))
                {
                    score += 5;
                }
            }

            var matching = new List<string>();
            var lineNo = 0;
            foreach (var rawLine in text.Split('\n'))
            {
                lineNo++;
                var line = rawLine.TrimEnd('\r');
                var hits = words.Count(w => line.Contains(w, StringComparison.OrdinalIgnoreCase));
                if (hits == 0)
                {
                    continue;
                }

                score += hits;
                if (matching.Count < MaxMatchingLinesPerFile)
                {
                    matching.Add($"  {lineNo}: {Shorten(line.Trim(), 160)}");
                }
            }

            if (score > 0)
            {
                scored.Add((rel, score, matching));
            }
        }

        var sb = new StringBuilder();
        sb.Append("Parole cercate: ").Append(string.Join(", ", words)).Append('\n');
        foreach (var (path, score, lines) in scored.OrderByDescending(s => s.Score).ThenBy(s => s.Path, StringComparer.Ordinal).Take(MaxRelevantFiles))
        {
            sb.Append(path).Append(" (punteggio ").Append(score).Append(")\n");
            foreach (var l in lines)
            {
                sb.Append(l).Append('\n');
            }
        }

        return scored.Count == 0 ? "" : sb.ToString();
    }

    /// <summary>Parole dell'obiettivo: almeno 4 lettere, minuscole, senza parole vuote comuni italiane/inglesi, in ordine di prima comparsa, al massimo <see cref="MaxGoalWords"/>.</summary>
    public static IReadOnlyList<string> GoalWords(string goal)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        foreach (var ch in (goal ?? "") + " ")
        {
            if (char.IsLetterOrDigit(ch) || ch == '_')
            {
                current.Append(char.ToLowerInvariant(ch));
                continue;
            }

            if (current.Length >= 4)
            {
                var w = current.ToString();
                if (w.Count(char.IsLetter) >= 4 && !StopWords.Contains(w) && !words.Contains(w))
                {
                    words.Add(w);
                }
            }

            current.Clear();
        }

        return words.Take(MaxGoalWords).ToList();
    }

    private void AppendFileExcerpt(StringBuilder sb, string label, string fullPath, int maxChars)
    {
        if (IsSecretFileName(label))
        {
            return;
        }

        var text = ReadSafeText(fullPath);
        if (text is null)
        {
            sb.Append("--- ").Append(label).Append(": omesso (binario, troppo grande o con pattern di segreto)\n");
            return;
        }

        sb.Append("--- ").Append(label).Append('\n');
        sb.Append(text.Length <= maxChars ? text : text[..maxChars] + "\n[troncato]").Append('\n');
    }

    /// <summary>Testo del file, oppure null se illeggibile, binario, oltre il limite o se contiene un pattern di segreto (<see cref="SecretRedactor"/>): in quel caso nessuna parte del file entra nel contesto.</summary>
    private string? ReadSafeText(string fullPath)
    {
        if (IsSecretFileName(Path.GetFileName(fullPath)) || IsLink(fullPath))
        {
            return null;
        }

        try
        {
            var info = new FileInfo(fullPath);
            if (info.Length >= MaxRelevanceFileBytes)
            {
                return null;
            }

            var bytes = File.ReadAllBytes(fullPath);
            if (MissionFileTools.IsBinary(bytes))
            {
                return null;
            }

            var text = new UTF8Encoding(false).GetString(bytes).TrimStart('﻿');
            return ContainsSecret(text) ? null : text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private bool ContainsSecret(string text) => ContainsSecret(_redactor, text);

    /// <summary>True when any <see cref="SecretRedactor"/> pattern matches or redaction could not complete (fail-closed). Shared with the repository self-inspection.</summary>
    internal static bool ContainsSecret(SecretRedactor redactor, string text)
    {
        try
        {
            var redacted = redactor.RedactChunked(text);
            return !redacted.Complete || !string.Equals(redacted.Text, text, StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return true;
        }
    }

    /// <summary>File mai letti per nome: <c>.env*</c> e chiavi/certificati comuni.</summary>
    public static bool IsSecretFileName(string pathOrName)
    {
        var name = Path.GetFileName(pathOrName.Replace('\\', '/').TrimEnd('/'));
        if (name.StartsWith(".env", StringComparison.OrdinalIgnoreCase) || name.StartsWith("id_rsa", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("id_ed25519", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var ext = Path.GetExtension(name);
        return ext.Equals(".pem", StringComparison.OrdinalIgnoreCase) || ext.Equals(".key", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".pfx", StringComparison.OrdinalIgnoreCase) || ext.Equals(".p12", StringComparison.OrdinalIgnoreCase);
    }

    private static string[] SafeGetFiles(string dir)
    {
        try
        {
            return Directory.GetFiles(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string Shorten(string value, int max) => value.Length <= max ? value : value[..max] + "…";
}
