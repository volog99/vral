using System.Globalization;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.Roadmap;

/// <summary>
/// Reads <c>docs/ROADMAP.json</c>, which agents and the owner edit by hand, as untrusted data: bounded size, no links followed,
/// lenient JSON (comments and trailing commas), named properties only (no reflection binding), and every string passes
/// <see cref="SecretRedactor.Redact"/> then <see cref="UntrustedText.StripInvisible"/> then <see cref="UntrustedText.Bound"/>.
/// A malformed element is skipped or normalized with a structural warning; nothing throws.
/// </summary>
public sealed class RoadmapReader
{
    public const string RelativePath = "docs/ROADMAP.json";
    public const long MaxBytes = 256 * 1024;

    private const int MaxPhases = 20;
    private const int MaxTasksPerPhase = 50;
    private const int MaxItemsPerTask = 30;
    private const int MaxWarnings = 50;
    private const int MaxJsonDepth = 16;
    private const string DefaultProject = "Ryzhuk Assistant";

    private const int IdMax = 40;
    private const int TitleMax = 160;
    private const int RoleMax = 60;
    private const int AgentTypeMax = 60;
    private const int ProjectMax = 80;
    private const int TextMax = 600;

    private static readonly string[] PhaseStatuses = [RoadmapStatus.Done, RoadmapStatus.InProgress, RoadmapStatus.Todo];
    private static readonly string[] TaskStatuses =
        [RoadmapStatus.Done, RoadmapStatus.InProgress, RoadmapStatus.Paused, RoadmapStatus.Blocked, RoadmapStatus.Next, RoadmapStatus.Todo];
    private static readonly string[] StepStatuses = [RoadmapStatus.Done, RoadmapStatus.InProgress, RoadmapStatus.Todo];

    private static readonly string[] DateTimeFormats =
        ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mmK", "yyyy-MM-dd"];

    private readonly RepositorySelfInspectionOptions _options;
    private readonly SecretRedactor _redactor;

    public RoadmapReader(RepositorySelfInspectionOptions options, SecretRedactor redactor)
    {
        _options = options;
        _redactor = redactor;
    }

    /// <summary>Resolves the repository root, then reads its roadmap file.</summary>
    public RoadmapLoadResult Read()
    {
        try
        {
            var located = RepositoryRootLocator.Resolve(_options);
            return located.Status == SelfInspectionStatus.Ok && located.Root is { } root
                ? ReadFile(root)
                : Failure("source_root_not_found");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failure("read_failed");
        }
    }

    /// <summary>Reads <c>&lt;repositoryRoot&gt;/docs/ROADMAP.json</c>.</summary>
    public RoadmapLoadResult ReadFile(string repositoryRoot)
    {
        try
        {
            var file = Path.Combine(repositoryRoot, "docs", "ROADMAP.json");

            // Existence first: IsReparsePoint fails closed (true) for a path that cannot be inspected, which would
            // misreport a missing file as a link.
            if (!File.Exists(file))
            {
                return Failure("not_found");
            }

            if (LocalPathGuard.IsReparsePoint(file) || LocalPathGuard.HasLinkedAncestor(repositoryRoot, file))
            {
                return Failure("link_skipped");
            }

            if (new FileInfo(file).Length > MaxBytes)
            {
                return Failure("too_large");
            }

            // Read at most MaxBytes + 1 so a file that grows after the length check is still bounded.
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 4096, FileOptions.SequentialScan);
            var buffer = new byte[MaxBytes + 1];
            var total = 0;
            int read;
            while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
            {
                total += read;
            }

            if (total > MaxBytes)
            {
                return Failure("too_large");
            }

            var offset = buffer.AsSpan(0, total).StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
            return Parse(Encoding.UTF8.GetString(buffer, offset, total - offset), _redactor);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never throw to the caller (nor expose exception text, which can carry absolute paths).
            return Failure("read_failed");
        }
    }

    /// <summary>Pure parse and sanitize step shared by <see cref="ReadFile"/> and tests. Never throws on malformed input.</summary>
    public static RoadmapLoadResult Parse(string json, SecretRedactor redactor)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
                MaxDepth = MaxJsonDepth,
            });

            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Failure("invalid_json");
            }

            if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var versionNumber) || versionNumber != 1)
            {
                return Failure("unsupported_version");
            }

            var parser = new Builder(redactor);
            return new RoadmapLoadResult(parser.BuildDocument(root, versionNumber), null, parser.Warnings);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            // Malformed string escapes (a lone UTF-16 surrogate escape) surface as ArgumentException from Parse or as
            // InvalidOperationException from GetString, not as JsonException.
            return Failure("invalid_json");
        }
    }

    private static RoadmapLoadResult Failure(string error) => new(null, error, []);

    /// <summary>Single-use parsing state: the warning list (capped) and the sanitizer.</summary>
    private sealed class Builder(SecretRedactor redactor)
    {
        private readonly List<string> _warnings = [];

        public IReadOnlyList<string> Warnings => _warnings;

        public RoadmapDocument BuildDocument(JsonElement root, int version)
        {
            var updatedAt = TryGetDateTime(root, "updated_at", "updated_at");
            var project = Text(root, "project", ProjectMax) ?? DefaultProject;

            var phases = new List<RoadmapPhase>();
            foreach (var (element, index) in Items(root, "phases", "phases", MaxPhases))
            {
                if (BuildPhase(element, $"phases[{index}]") is { } phase)
                {
                    phases.Add(phase);
                }
            }

            return new RoadmapDocument(version, updatedAt, project, phases);
        }

        private RoadmapPhase? BuildPhase(JsonElement element, string path)
        {
            if (!Require(element, path, "id", IdMax, out var id) || !Require(element, path, "title", TitleMax, out var title))
            {
                return null;
            }

            var status = Status(element, path, PhaseStatuses);
            DateOnly? completedOn = null;
            if (element.TryGetProperty("completed_on", out var completed) && completed.ValueKind != JsonValueKind.Null)
            {
                if (completed.ValueKind == JsonValueKind.String
                    && DateOnly.TryParseExact(completed.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    completedOn = date;
                }
                else
                {
                    Warn($"invalid_date: {path}.completed_on");
                }
            }

            var tasks = new List<RoadmapTask>();
            foreach (var (taskElement, index) in Items(element, "tasks", $"{path}.tasks", MaxTasksPerPhase))
            {
                if (BuildTask(taskElement, $"{path}.tasks[{index}]") is { } task)
                {
                    tasks.Add(task);
                }
            }

            return new RoadmapPhase(id, title, status, completedOn, tasks);
        }

        private RoadmapTask? BuildTask(JsonElement element, string path)
        {
            if (!Require(element, path, "id", IdMax, out var id) || !Require(element, path, "title", TitleMax, out var title))
            {
                return null;
            }

            var steps = new List<RoadmapStep>();
            foreach (var (stepElement, index) in Items(element, "steps", $"{path}.steps", MaxItemsPerTask))
            {
                var stepPath = $"{path}.steps[{index}]";
                if (Require(stepElement, stepPath, "title", TitleMax, out var stepTitle))
                {
                    steps.Add(new RoadmapStep(stepTitle, Status(stepElement, stepPath, StepStatuses), Text(stepElement, "note", TextMax)));
                }
            }

            var work = new List<RoadmapWork>();
            foreach (var (workElement, index) in Items(element, "work", $"{path}.work", MaxItemsPerTask))
            {
                var workPath = $"{path}.work[{index}]";
                if (Require(workElement, workPath, "role", RoleMax, out var role) && Require(workElement, workPath, "what", TextMax, out var what))
                {
                    work.Add(new RoadmapWork(role, Text(workElement, "agent_type", AgentTypeMax), what));
                }
            }

            var issues = new List<RoadmapIssue>();
            foreach (var (issueElement, index) in Items(element, "issues", $"{path}.issues", MaxItemsPerTask))
            {
                var issuePath = $"{path}.issues[{index}]";
                if (Require(issueElement, issuePath, "title", TitleMax, out var issueTitle) && Require(issueElement, issuePath, "text", TextMax, out var issueText))
                {
                    issues.Add(new RoadmapIssue(issueTitle, issueText));
                }
            }

            return new RoadmapTask(
                id,
                title,
                Status(element, path, TaskStatuses),
                Text(element, "summary", TextMax),
                Text(element, "now", TextMax),
                steps,
                work,
                issues,
                Text(element, "result", TextMax));
        }

        /// <summary>Object elements of a named array (missing = empty), capped at <paramref name="max"/> with a <c>truncated</c> warning. Non-object elements are skipped with a warning.</summary>
        private IEnumerable<(JsonElement Element, int Index)> Items(JsonElement parent, string name, string path, int max)
        {
            if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var array) || array.ValueKind == JsonValueKind.Null)
            {
                yield break;
            }

            if (array.ValueKind != JsonValueKind.Array)
            {
                Warn($"missing_field: {path}");
                yield break;
            }

            var index = 0;
            foreach (var element in array.EnumerateArray())
            {
                if (index >= max)
                {
                    Warn($"truncated: {path}");
                    yield break;
                }

                if (element.ValueKind == JsonValueKind.Object)
                {
                    yield return (element, index);
                }
                else
                {
                    Warn($"missing_field: {path}[{index}]");
                }

                index++;
            }
        }

        private bool Require(JsonElement element, string path, string name, int max, out string value)
        {
            var text = Text(element, name, max);
            value = text ?? "";
            if (text is null)
            {
                Warn($"missing_field: {path}.{name}");
                return false;
            }

            return true;
        }

        /// <summary>Sanitized string property, or null when absent, not a string or blank after sanitizing.</summary>
        private string? Text(JsonElement element, string name, int max)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var raw = value.GetString();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var clean = UntrustedText.Bound(UntrustedText.StripInvisible(redactor.Redact(raw)), max).Trim();
            return clean.Length == 0 ? null : clean;
        }

        private string Status(JsonElement element, string path, string[] allowed)
        {
            var status = element.TryGetProperty("status", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()?.Trim().ToLowerInvariant()
                : null;
            if (status is not null && Array.IndexOf(allowed, status) >= 0)
            {
                return status;
            }

            Warn($"unknown_status: {path}.status");
            return RoadmapStatus.Unknown;
        }

        private DateTimeOffset? TryGetDateTime(JsonElement element, string name, string path)
        {
            if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParseExact(value.GetString(), DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
            {
                return parsed;
            }

            Warn($"invalid_date: {path}");
            return null;
        }

        private void Warn(string warning)
        {
            if (_warnings.Count < MaxWarnings)
            {
                _warnings.Add(warning);
            }
        }
    }
}
