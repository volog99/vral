using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.OwnerRules;

namespace Ryzhuk.Assistant.Core.Identity.Import;

/// <summary>A memory note staged by an import; it is not written to memory here.</summary>
public sealed record MemoryCandidate(string SourcePath, string Type, string Name, string Text);

/// <summary>A feedback note staged as an owner-rule proposal: <c>Text</c> is one line of at most <see cref="OwnerRuleService.MaxTextLength"/> characters.</summary>
public sealed record OwnerRuleCandidate(string SourcePath, string Text);

/// <summary>One source item that was not imported; the code is a fixed <see cref="IdentityCodes"/> string and never carries the rejected text.</summary>
public sealed record ImportSkip(string SourcePath, string Code);

public sealed record ParsedImport(IReadOnlyList<ProposalOp> Ops, IReadOnlyList<OwnerRuleCandidate> Feedback,
    IReadOnlyList<MemoryCandidate> Memory, IReadOnlyList<string> ReferenceOnly, IReadOnlyList<ImportSkip> Skipped);

/// <summary>
/// Pure, deterministic parsers of a verified Carlo bundle (spec 5.9 step 4): no LLM, no execution, no network, and nothing is read but the inbox copies that
/// <see cref="IdentityBundleIntake"/> wrote (each is hashed again before it is parsed). Every entry and record is run through <see cref="IdentityRules"/> here, so
/// the proposal service accepts what this returns; an item that fails becomes an <see cref="ImportSkip"/> and the rest goes on. Only <c>Add</c> ops with explicit
/// levels (never <c>Tested</c>) come out, and the per-layer and total caps are taken from the active base so that accepting every group can never overflow it.
/// </summary>
public static class IdentitySourceParsers
{
    private const string SkillPath = "skills/carlo/SKILL.md", CrescitaPath = "skills/carlo/CRESCITA.md", FeedbackPrefix = "[import] ";
    private const string DevScope = "sviluppo-ryzhuk", ChatScope = "chat", CraftWhy = "Skill di mestiere importata dal bundle; il testo completo resta nell'inbox finche' il titolare non accetta.";
    private const int MaxLineChars = 2000, MaxBudget = 10000;
    private static readonly string[] CraftSkills = ["scrivere-task", "writing-prompts", "local-first", "avvio-lavoro"];
    private static readonly string[] EntryGroups = ["character", "style", "procedures", "lessons"];
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);
    private static readonly Regex MemoryFile = new(@"^projects/[^/]+/memory/([^/]+\.md)$", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex Sentence = new(@"(?<=[.!?])\s+", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex ErrorLine = new(@"^(?:[-*]|\d{1,6}\.)\s+#(\d{1,6})\s+(\d{4}-\d{2}-\d{2})\s*\|(.*)$", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex ListMarker = new(@"^(?:[-*]|\d{1,6}\.)\s", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex EvidenceText = new(@"^(error|eval_run|experiment|audit_seq|commit|task|source_url)[\s:]+(\S.*)$", RegexOptions.CultureInvariant, Timeout);

    /// <summary>One entry to import; the pieces of one long bullet share a <paramref name="Unit"/> and are imported together or not at all.</summary>
    private sealed record Candidate(string Group, IdentityEntry Entry, string Source, int Unit);

    private sealed record Lesson(Candidate? Entry, ProposalOp Growth, DateTime Date, int Line);

    public static ParsedImport Parse(VerifiedBundle bundle, IReadOnlyCollection<IdentityEntry> activeAtBase, SecretRedactor redactor, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(activeAtBase);
        ArgumentNullException.ThrowIfNull(redactor);
        var run = new Run(bundle, redactor, at);
        var byPath = new Dictionary<string, BundleFile>(StringComparer.Ordinal);
        foreach (var file in bundle.Files.OrderBy(f => f.RelativePath, StringComparer.Ordinal))
        {
            byPath.TryAdd(file.RelativePath, file);
        }

        var handled = new HashSet<string>(StringComparer.Ordinal);
        if (byPath.TryGetValue(SkillPath, out var skill) && handled.Add(SkillPath) && run.Read(skill) is { } skillText)
        {
            run.ParseSkill(skillText);
        }

        if (byPath.TryGetValue(CrescitaPath, out var crescita) && handled.Add(CrescitaPath) && run.Read(crescita) is { } crescitaText)
        {
            run.ParseCrescita(crescitaText);
        }

        foreach (var (path, file) in byPath)
        {
            var m = MemoryFile.Match(path);
            if (!m.Success || m.Groups[1].Value.Equals("MEMORY.md", StringComparison.OrdinalIgnoreCase) || !handled.Add(path))
            {
                continue;
            }

            if (run.Read(file) is { } text)
            {
                run.ParseMemory(path, m.Groups[1].Value, text);
            }
        }

        foreach (var name in CraftSkills)
        {
            var path = "skills/" + name + "/SKILL.md";
            if (byPath.TryGetValue(path, out var craft) && handled.Add(path) && run.Read(craft) is { } text)
            {
                run.ParseCraft(path, name, text);
            }
        }

        return run.Finish(activeAtBase, byPath.Keys.Where(p => !handled.Contains(p)).ToList());
    }

    private sealed class Run(VerifiedBundle bundle, SecretRedactor redactor, DateTimeOffset at)
    {
        private readonly List<Candidate> _entries = [];
        private readonly List<Lesson> _lessons = [];
        private readonly List<ProposalOp> _errors = [];
        private readonly List<OwnerRuleCandidate> _feedback = [];
        private readonly List<MemoryCandidate> _memory = [];
        private readonly List<ImportSkip> _skipped = [];
        private bool _errorsSeen;
        private int _nextUnit;

        /// <summary>Reads one inbox copy: the path is re-checked against the inbox, the bytes against the hash recorded at intake. A bad copy fails the whole parse; invalid UTF-8 skips the file.</summary>
        public string? Read(BundleFile file)
        {
            byte[] bytes;
            try
            {
                if (!PathScope.IsWithin(bundle.InboxDir, bundle.InboxDir, file.RelativePath, out var real))
                {
                    throw new IdentityBundleException(IdentityBundleCodes.BadPath, null);
                }

                bytes = File.ReadAllBytes(real);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IdentityBundleException(IdentityBundleCodes.NotFound, null);
            }

            if (bytes.Length > IdentityBundleIntake.MaxFileBytes || !string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new IdentityBundleException(IdentityBundleCodes.HashMismatch, null);
            }

            try
            {
                return StrictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                Skip(file.RelativePath, IdentityCodes.InvalidText);
                return null;
            }
        }

        public void ParseSkill(string text)
        {
            foreach (var (section, lead, bullet) in Bullets(Split(text).Body))
            {
                var (group, layer, level, scope) = section.ToLowerInvariant() switch
                {
                    "carattere" => ("character", IdentityLayer.Character, EpistemicLevel.Observed, ChatScope),
                    "risposte" => ("style", IdentityLayer.Style, EpistemicLevel.Observed, ChatScope),
                    "ciclo" or "agenti" or "consumo" => ("procedures", IdentityLayer.Procedures, EpistemicLevel.Procedure, DevScope),
                    _ => (string.Empty, default(IdentityLayer), default(EpistemicLevel), string.Empty),
                };
                if (group.Length == 0)
                {
                    continue;
                }

                var cut = bullet.IndexOf(" — ", StringComparison.Ordinal);
                var (body, why) = cut > 0 ? (bullet[..cut].Trim(), bullet[(cut + 3)..].Trim()) : (bullet, lead ?? string.Empty);
                if (Chunks(body) is not { } chunks)
                {
                    Skip(SkillPath, IdentityCodes.TextTooLong);
                    continue;
                }

                // The pieces of one bullet are one unit: every piece passes the gate or none is kept, and Finish reserves room for all of them.
                var unit = _nextUnit++;
                var pieces = new List<Candidate>();
                string? refused = null;
                foreach (var chunk in chunks)
                {
                    if (Build(group, layer, chunk, why, level, scope, SkillPath, [], unit, out var code) is { } piece)
                    {
                        pieces.Add(piece);
                    }
                    else
                    {
                        refused ??= code;
                    }
                }

                if (refused is null)
                {
                    _entries.AddRange(pieces);
                }
                else
                {
                    Skip(SkillPath, refused);
                }
            }
        }

        public void ParseCraft(string path, string name, string text)
        {
            var description = Split(text).Meta.GetValueOrDefault("description");
            if (string.IsNullOrWhiteSpace(description))
            {
                Skip(path, IdentityCodes.InvalidText);
                return;
            }

            Add("procedures", IdentityLayer.Procedures, name + ": " + Spaces.Replace(description, " ").Trim(), CraftWhy, EpistemicLevel.Procedure, DevScope, path, []);
        }

        public void ParseCrescita(string text)
        {
            var order = 0;
            foreach (var raw in Split(text).Body)
            {
                var line = raw.Trim();
                if (!line.StartsWith("- ", StringComparison.Ordinal))
                {
                    continue;
                }

                order++;
                if (line.Length > MaxLineChars)
                {
                    Skip(CrescitaPath, IdentityCodes.TextTooLong);
                    continue;
                }

                var rest = line[2..].TrimStart();
                if (rest.Length < 12 || !DateTime.TryParseExact(rest[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) || rest[10] != ' ')
                {
                    Skip(CrescitaPath, IdentityCodes.InvalidText);
                    continue;
                }

                var entryText = rest[11..].Trim();
                var evidence = Array.Empty<EvidenceRef>();
                var open = entryText.LastIndexOf('(');
                if (entryText.EndsWith(')') && open > 0 && entryText.IndexOf(')', open) == entryText.Length - 1)
                {
                    var inner = entryText[(open + 1)..^1].Trim();
                    var m = EvidenceText.Match(inner);
                    evidence = inner.Length == 0 ? [] : [m.Success ? new EvidenceRef(m.Groups[1].Value, m.Groups[2].Value.Trim(), false) : new EvidenceRef("task", inner, false)];
                    entryText = entryText[..open].Trim();
                }

                var day = new DateTimeOffset(date, TimeSpan.Zero);
                var growth = new GrowthEvent(0, day, "skill", entryText, null, null, EpistemicLevel.Procedure, evidence);
                var op = new ProposalOp(ProposalOpKind.Add, null, null, Reason("growth"), "growth", new ProposalRecord(growth, null, null));
                if (!Valid(() => IdentityRules.ValidateRecord(op.Record!, redactor), CrescitaPath))
                {
                    continue;
                }

                var lesson = BuildOrSkip("lessons", IdentityLayer.Lessons, entryText, "Lezione registrata in CRESCITA.md il " + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    EpistemicLevel.Procedure, DevScope, CrescitaPath, evidence);
                _lessons.Add(new Lesson(lesson, op, date, order));
                CheckRecordCap(); // stop here: the rest of the file is not scanned once the proposal cannot fit
            }
        }

        public void ParseMemory(string path, string fileName, string text)
        {
            var (meta, body) = Split(text);
            if (fileName.Equals("owner-regola-50-errori.md", StringComparison.OrdinalIgnoreCase))
            {
                ParseErrors(path, body);
                return;
            }

            var type = meta.GetValueOrDefault("type")?.Trim().ToLowerInvariant();
            if (type == "feedback")
            {
                var line = FeedbackPrefix + Spaces.Replace(string.Join(' ', body), " ").Trim();
                if (line.Length > OwnerRuleService.MaxTextLength)
                {
                    Skip(path, IdentityCodes.TextTooLong);
                }
                else if (line.Length == FeedbackPrefix.Length || IdentityRules.FreeTextRefusal(line, OwnerRuleService.MaxTextLength, redactor, false) is not null)
                {
                    Skip(path, IdentityCodes.InvalidText);
                }
                else
                {
                    _feedback.Add(new OwnerRuleCandidate(path, line));
                }

                return;
            }

            var content = string.Join('\n', body).Trim();
            if (type is not ("user" or "project" or "reference"))
            {
                Skip(path, IdentityCodes.InvalidOp);
            }
            else if (content.Length > MemoryService.MaxTextChars)
            {
                Skip(path, IdentityCodes.TextTooLong);
            }
            else
            {
                // Body and name go through the same hostile-text gate as the entries (a line feed and a tab are allowed in the body).
                var name = meta.GetValueOrDefault("name")?.Trim() is { Length: > 0 and <= 200 } n ? n : Path.GetFileNameWithoutExtension(fileName);
                var refusal = content.Length == 0 ? IdentityCodes.InvalidText
                    : IdentityRules.FreeTextRefusal(content, MemoryService.MaxTextChars, redactor, true) ?? IdentityRules.FreeTextRefusal(name, 200, redactor, false);
                if (refusal is null)
                {
                    _memory.Add(new MemoryCandidate(path, type, name, content));
                }
                else
                {
                    Skip(path, refusal);
                }
            }
        }

        public ParsedImport Finish(IReadOnlyCollection<IdentityEntry> active, List<string> reference)
        {
            // Lessons: the newest lines get the layer room first; the rest stays a growth event only.
            var byNewest = _lessons.Where(l => l.Entry is not null).OrderByDescending(l => l.Date).ThenByDescending(l => l.Line).ToList();
            var layerFree = Enum.GetValues<IdentityLayer>().ToDictionary(l => l, l => Math.Max(0, IdentityLimits.MaxPerLayer - active.Count(e => e.Layer == l)));
            var totalFree = Math.Max(0, Math.Min(IdentityLimits.MaxActiveEntries - active.Count, IdentityLimits.MaxImportEntryOps));
            var accepted = new HashSet<Candidate>();
            foreach (var unit in EntryGroups.SelectMany(g => g == "lessons" ? byNewest.Select(l => l.Entry!) : _entries.Where(e => e.Group == g)).GroupBy(c => c.Unit))
            {
                // A unit (all the pieces of one bullet) gets room for every piece or is skipped whole, with one code.
                var pieces = unit.ToList();
                var layer = pieces[0].Entry.Layer;
                if (layerFree[layer] < pieces.Count || totalFree < pieces.Count)
                {
                    Skip(pieces[0].Source, layerFree[layer] < pieces.Count ? IdentityCodes.LayerFull : IdentityCodes.TooManyEntries);
                    continue;
                }

                layerFree[layer] -= pieces.Count;
                totalFree -= pieces.Count;
                accepted.UnionWith(pieces);
            }

            var ops = new List<ProposalOp>();
            foreach (var c in EntryGroups.SelectMany(g => g == "lessons" ? _lessons.Where(l => l.Entry is not null).Select(l => l.Entry!) : _entries.Where(e => e.Group == g)))
            {
                if (accepted.Contains(c))
                {
                    ops.Add(new ProposalOp(ProposalOpKind.Add, null, c.Entry, Reason(c.Group), c.Group));
                }
            }

            ops.AddRange(_lessons.Select(l => l.Growth));
            ops.AddRange(_errors);
            if (ops.Count(o => o.Record is not null) > IdentityLimits.MaxImportRecordOps)
            {
                throw new IdentityException(IdentityCodes.TooManyOps, "too many record ops");
            }

            return new ParsedImport(ops, _feedback, _memory, reference, _skipped);
        }

        private void ParseErrors(string path, List<string> body)
        {
            if (_errorsSeen)
            {
                Skip(path, IdentityCodes.InvalidOp);
                return;
            }

            _errorsSeen = true;
            var lines = body.Select(l => l.Trim()).ToList();
            var budget = lines.Where(l => l.StartsWith("Budget:", StringComparison.OrdinalIgnoreCase)).Select(l => l[7..].Trim()).FirstOrDefault();
            var declared = lines.Where(l => l.StartsWith("Conteggio:", StringComparison.OrdinalIgnoreCase)).Select(l => l[10..].Trim()).FirstOrDefault();
            ProposalOp? budgetOp = null;
            if (budget is { Length: > 0 and <= 5 } && budget.All(char.IsAsciiDigit) && int.Parse(budget, CultureInfo.InvariantCulture) is > 0 and <= MaxBudget and var value)
            {
                budgetOp = new ProposalOp(ProposalOpKind.Add, null, null, Reason("errors"), "errors", new ProposalRecord(null, null, new ErrorBudget(value, IdentityActors.Import, at)));
            }
            else
            {
                Skip(path, IdentityCodes.InvalidText);
            }

            var entries = new List<ProposalOp>();
            var counted = 0;
            foreach (var raw in lines.Where(l => ListMarker.IsMatch(l)))
            {
                var m = raw.Length <= MaxLineChars ? ErrorLine.Match(raw) : Match.Empty;
                var f = m.Success ? m.Groups[3].Value.Split('|').Select(x => x.Trim()).ToArray() : [];
                if (!m.Success || f.Length is not (4 or 5) || (f.Length == 5 && !f[4].Equals("non contato", StringComparison.OrdinalIgnoreCase))
                    || !DateTime.TryParseExact(m.Groups[2].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    Skip(path, IdentityCodes.InvalidText);
                    continue;
                }

                var entry = new ErrorEntry(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), new DateTimeOffset(date, TimeSpan.Zero), f[0], f[1], f[2], f[3], null, f.Length == 4);
                var op = new ProposalOp(ProposalOpKind.Add, null, null, Reason("errors"), "errors", new ProposalRecord(null, entry, null));
                if (Valid(() => IdentityRules.ValidateRecord(op.Record!, redactor), path))
                {
                    entries.Add(op);
                    counted += entry.Counted ? 1 : 0;
                    if (_lessons.Count + _errors.Count + entries.Count + (budgetOp is null ? 0 : 1) > IdentityLimits.MaxImportRecordOps)
                    {
                        throw new IdentityException(IdentityCodes.TooManyOps, "too many record ops"); // stop scanning: the proposal cannot fit
                    }
                }
            }

            // The budget is only as good as the register behind it: a declared count that differs from the counted entries parsed drops the budget op.
            if (budgetOp is not null && declared is not null && !(declared is { Length: > 0 and <= 6 } && declared.All(char.IsAsciiDigit) && int.Parse(declared, CultureInfo.InvariantCulture) == counted))
            {
                Skip(path, IdentityCodes.InvalidText);
                budgetOp = null;
            }

            if (budgetOp is not null)
            {
                _errors.Add(budgetOp);
            }

            _errors.AddRange(entries);
        }

        private void Add(string group, IdentityLayer layer, string text, string why, EpistemicLevel level, string scope, string source, EvidenceRef[] evidence)
        {
            if (BuildOrSkip(group, layer, text, why, level, scope, source, evidence) is { } candidate)
            {
                _entries.Add(candidate);
            }
        }

        private Candidate? BuildOrSkip(string group, IdentityLayer layer, string text, string why, EpistemicLevel level, string scope, string source, EvidenceRef[] evidence)
        {
            var candidate = Build(group, layer, text, why, level, scope, source, evidence, _nextUnit++, out var refusal);
            if (refusal is not null)
            {
                Skip(source, refusal);
            }

            return candidate;
        }

        /// <summary>Runs the entry gate; on a refusal returns null with the fixed code in <paramref name="refusal"/> and records no skip (the caller decides).</summary>
        private Candidate? Build(string group, IdentityLayer layer, string text, string why, EpistemicLevel level, string scope, string source, EvidenceRef[] evidence, int unit, out string? refusal)
        {
            var entry = new IdentityEntry(string.Empty, layer, text, why, level, [scope], new Provenance(ProvenanceKind.Import, source, bundle.BundleHash, false), evidence, at, null, string.Empty);
            refusal = Refusal(() => IdentityRules.ValidateEntry(entry, redactor));
            return refusal is null ? new Candidate(group, entry, source, unit) : null;
        }

        private static string? Refusal(Action check)
        {
            try
            {
                check();
                return null;
            }
            catch (IdentityException ex)
            {
                return ex.Code;
            }
        }

        private bool Valid(Action check, string source)
        {
            var refusal = Refusal(check);
            if (refusal is not null)
            {
                Skip(source, refusal);
            }

            return refusal is null;
        }

        private void CheckRecordCap()
        {
            if (_lessons.Count + _errors.Count > IdentityLimits.MaxImportRecordOps)
            {
                throw new IdentityException(IdentityCodes.TooManyOps, "too many record ops");
            }
        }

        private void Skip(string source, string code) => _skipped.Add(new ImportSkip(source, code));
    }

    private static string Reason(string group) => "Import from the Carlo bundle, group " + group;

    private static (Dictionary<string, string> Meta, List<string> Body) Split(string text)
    {
        var lines = text.TrimStart('﻿').Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n').ToList();
        var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var end = lines[0].Trim() == "---" ? lines.FindIndex(1, l => l.Trim() == "---") : -1;
        if (end > 0)
        {
            foreach (var l in lines.Skip(1).Take(end - 1))
            {
                var colon = l.IndexOf(':', StringComparison.Ordinal);
                if (colon > 0)
                {
                    meta[l[..colon].Trim()] = l[(colon + 1)..].Trim();
                }
            }

            lines = lines.Skip(end + 1).ToList();
        }

        return (meta, lines);
    }

    private static IEnumerable<(string Section, string? Lead, string Bullet)> Bullets(List<string> body)
    {
        string? section = null, lead = null;
        var leadOpen = false;
        foreach (var line in body.Select(l => l.Trim()))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                (section, lead, leadOpen) = (line[3..].Trim(), null, true);
            }
            else if (section is not null && line.Length > 0)
            {
                if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
                {
                    leadOpen = false;
                    yield return (section, lead, line[2..].Trim());
                }
                else if (leadOpen && lead is null && line[0] != '#')
                {
                    lead = line;
                }
            }
        }
    }

    /// <summary>Text over the entry limit is split at sentence boundaries (never cut inside a sentence); null when one sentence alone is too long.</summary>
    private static List<string>? Chunks(string text)
    {
        if (text.Length <= IdentityLimits.MaxText)
        {
            return [text];
        }

        var chunks = new List<string>();
        var current = string.Empty;
        foreach (var sentence in Sentence.Split(text))
        {
            if (sentence.Length > IdentityLimits.MaxText)
            {
                return null;
            }

            if (current.Length > 0 && current.Length + 1 + sentence.Length <= IdentityLimits.MaxText)
            {
                current += " " + sentence;
            }
            else
            {
                if (current.Length > 0)
                {
                    chunks.Add(current);
                }

                current = sentence;
            }
        }

        chunks.Add(current);
        return chunks;
    }
}
