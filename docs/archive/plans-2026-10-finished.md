# Piani di task concluse (volume storico)

Piani di agent-activity (v1, r2), coding agent tasks e RAM Guard: task chiuse, sostituiti da PROCESSO.md e dal codice. Solo consultazione.

Originali nello storico git (commit precedente a questo volume). Nessun testo modificato.

## Indice
- `docs/superpowers/plans/2026-10-13-agent-activity.md`
- `docs/superpowers/plans/2026-10-13-agent-activity-r2.md`
- `docs/superpowers/plans/2026-10-14-approved-coding-agent-tasks.md`
- `docs/superpowers/plans/2026-10-16-ram-guard.md`


---

<!-- BEGIN ORIGINAL: docs/superpowers/plans/2026-10-13-agent-activity.md -->

# Agent Activity (TASK-006) Implementation Plan

> **Superseded from Task 3 on (2026-10-13):** the owner asked for a roadmap-first page (spec §13). Tasks 0–2 of this plan are done and stay valid; the remaining work follows `docs/superpowers/plans/2026-10-13-agent-activity-r2.md`. Kept as design reference only.

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A read-only "Attività agenti" section in the `/assistant` panel showing which agents worked, what they did, when, how many tokens they used and their estimated cost, built from Claude Code transcripts (Phase 1). OTel/quota (Phase 2) and internal events (Phase 3) are outlined at the end.

**Architecture:** A pure transcript parser turns JSONL lines into records. A bounded filesystem collector feeds them, file by file and incrementally, into a separate SQLite file `agent-activity.db` behind `IAgentActivityStore`. Owner-authenticated read endpoints under `/v1/assistant/agent-activity/*` serve a new section of the existing dashboard HTML. Tokens and costs are stored per API call and aggregated at query time.

**Tech Stack:** .NET 10 / C#, ASP.NET Core minimal APIs, Microsoft.Data.Sqlite (via `SqliteConnectionFactory.Open`), System.Text.Json, xUnit; vanilla JS in the embedded dashboard; `scripts/smoke-panel.mjs` (Node) for the panel smoke test.

**Spec:** `docs/superpowers/specs/2026-10-13-agent-activity-design.md` (approved by the owner on 2026-10-13).

## Global Constraints

- Host binds `127.0.0.1` only. Every new route sits under `/v1/assistant` behind `OwnerBearerAuthMiddleware`. Only `GET /assistant` stays public; do not add new exemptions.
- Never store prompt text, model responses, file contents, command text/output, environment variables or tokens. The only strings stored from a transcript are: sanitized tool `description` (≤ 200 chars), agent type, SendMessage recipient, repo-relative path or `(fuori dal repo)`, model id, git branch, client version, and the commit SHA.
- Every stored string goes through `SecretRedactor.Redact`, then `UntrustedText.StripInvisible`, then `UntrustedText.Bound(text, 200)`.
- Unknown is `NULL` and renders as "sconosciuto", never 0. Every cost carries `cost_source` and `price_list_version`.
- Transcript limits: file ≤ 64 MiB, line ≤ 1 MiB, ≤ 5,000 files per scan, scan timeout 30 s; never follow links, junctions or reparse points (files or ancestors).
- Env vars, all invalid values falling back to the default:
  - `RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR`: local absolute `X:\` only; default `%USERPROFILE%\.claude\projects`.
  - `RYZHUK_ASSISTANT_ACTIVITY_PROJECT_FILTER`: default `Ryzhuk-Assistant`.
  - `RYZHUK_ASSISTANT_ACTIVITY_RETENTION_DAYS`: 1–3650, default 180.
  - `RYZHUK_ASSISTANT_ACTIVITY_SCAN_MINUTES`: 5–1440, default off.
- Page size: default 50; `limit` < 1 or > 200 → 400.
- JSON uses `RyzhukJson.Options` (snake_case). Enums serialize as snake_case strings via `[JsonStringEnumMemberName]`, as in `RepositorySelfInspectionReport.cs`.
- The project has **no `InternalsVisibleTo`**: anything a test calls directly must be `public`.
- UI copy is Italian; code, identifiers, comments and commits are English. Every dynamic value is rendered with `textContent`, never `innerHTML`.
- Tests and the gate never touch `%LOCALAPPDATA%\RyzhukAssistant` or the real `~/.claude/projects`. Every test sets temp `ProjectsRoot` and data paths, and any host start sets `RYZHUK_ASSISTANT_DATA`, `RYZHUK_ASSISTANT_PORT`, `RYZHUK_ASSISTANT_MISSIONS_DIR` and `RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR` to temp values in the same command.
- Gate commands:
  - iterate: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~<Class>"`;
  - full: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1`, run with `C:\Program Files\Git\usr\bin` prepended to `PATH`.

## Spec deviations (decided here, flag in review)

1. `agent_runs` stores no token or cost columns. Totals are `SUM` over `api_calls` at query time, so a price-list change needs only `RecalculateCosts`.
2. Cost is stored as integer `cost_micro_usd` (USD × 10⁶) instead of a float.
3. Extra issue kind `line_too_long` (spec §5.1 says "saltata e contata"), and an extra column `actions.commit_sha` (spec §7.3 "link al commit").
4. Phase 1 never emits outcome `error`. Outcomes are `stopped_by_user` (from meta), `running` (file modified < 5 min ago) or `completed`.
5. The panel is a new `<section id="agent-activity">` with a nav link. The existing dashboard is one page with anchored sections, not tabs.

## Review Focus

1. **A transcript being written during a scan.** The last line has no trailing `\n`. Expected: that partial line is not consumed and the offset stays before it, so the next scan reads it whole. Owner: Task 5.
2. **Main-session edits inside a worktree.** The session `cwd` is the repo root and `file_path` is under `.claude\worktrees\<name>\…`. Expected: the target is `src/…` (worktree prefix stripped), not `(fuori dal repo)`. Owner: Task 3.
3. **The same `message.id` across two incremental scans with growing `output_tokens`.** Expected: one `api_calls` row whose token columns are the max seen, so the cost is not double-counted. Owner: Task 4.
4. **A subagent `.meta.json` whose `toolUseId` matches no action**, because the parent transcript was not scanned or was trimmed by retention. Expected: the run is shown as a root with `parent_run_id` NULL, and the session tree still renders. Owner: Task 4.
5. **A session that spans the summary range boundary.** Expected: summaries attribute tokens and cost by `api_calls.at`, not by session start, so "oggi" counts only today's calls. Owner: Task 4.

---

## File Structure

New, namespace `Ryzhuk.Assistant.Core.Safety`:
- `src/Ryzhuk.Assistant.Core/Safety/LocalPathGuard.cs` — `TryGetLocalFullPath`, `IsReparsePoint`, `HasLinkedAncestor`, moved from `RepositorySelfInspectionService`.
- `src/Ryzhuk.Assistant.Core/Safety/UntrustedText.cs` — `StripInvisible`, `Bound`.

New, namespace `Ryzhuk.Assistant.Core.AgentActivity`, folder `src/Ryzhuk.Assistant.Core/AgentActivity/`:
- `AgentActivityModels.cs` — enums and records shared by parser, store, API.
- `AgentPriceList.cs` — price list load/default/estimate.
- `TranscriptLineParser.cs` — pure parser: lines → `TranscriptBatch`.
- `ActivityPaths.cs` — repo-relative path mapping.
- `IAgentActivityStore.cs`, `SqliteAgentActivityStore.cs` — schema, writes, queries.
- `AgentActivityOptions.cs` — env-derived settings.
- `TranscriptActivityCollector.cs` — bounded, incremental filesystem scan.
- `AgentActivityScanCoordinator.cs` — single-flight scan state, plus `AgentActivityScanScheduler` (BackgroundService) in the same file.

Modified:
- `src/Ryzhuk.Assistant.Core/CodingAgents/RepositorySelfInspection.cs` — delegate to the Safety helpers.
- `src/Ryzhuk.Assistant.Core/DependencyInjection.cs` — registrations.
- `src/Ryzhuk.Assistant.Api/Endpoints/AgentActivityEndpoints.cs` (new) and `src/Ryzhuk.Assistant.Api/AssistantApiHost.cs` (one `Map` call next to `CodingAgentsEndpoints.Map(group)`).
- `src/Ryzhuk.Assistant.Api/AgentActivityPanel.cs` (new; const HTML and JS strings) and `src/Ryzhuk.Assistant.Api/DashboardEndpoints.cs` (nav link and interpolation).
- `scripts/smoke-panel.ps1`, `scripts/smoke-panel.mjs`.

Tests (flat, `tests/Ryzhuk.Assistant.Tests/`):
- `UntrustedTextTests.cs`, `LocalPathGuardTests.cs`
- `AgentPriceListTests.cs`
- `TranscriptLineParserTests.cs`
- `SqliteAgentActivityStoreTests.cs`
- `TranscriptActivityCollectorTests.cs`
- `AgentActivityEndpointTests.cs`
- `TranscriptFixtures.cs` — builders for fake JSONL lines, shared by the parser, collector and endpoint tests.

---

## Task 0: Branch setup (coordinator, no code)

- [ ] Merge `docs/agent-activity-spec` into `main` with `--no-ff`. It contains the spec, this plan and the index entry.
- [ ] `git worktree add .claude/worktrees/006-agent-activity -b task/006-agent-activity main`.
- [ ] In `NEXT.md`, add TASK-006 as queued after TASK-003c (spec open point 4), unless the owner says otherwise.

## Task 1: Extract shared safety helpers

**Files:** Create `Safety/LocalPathGuard.cs`, `Safety/UntrustedText.cs`. Modify `CodingAgents/RepositorySelfInspection.cs` (lines ~201, 356, 373, 547, 576). Test `LocalPathGuardTests.cs`, `UntrustedTextTests.cs`.

**Interfaces — Produces:**
```csharp
public static class LocalPathGuard {
  public static string? TryGetLocalFullPath(string? candidate);               // moved verbatim
  public static bool IsReparsePoint(string path);
  public static bool HasLinkedAncestor(string baseDirectory, string fullPath);
}
public static class UntrustedText {
  public static string StripInvisible(string text);                           // moved verbatim
  public static string Bound(string text, int maxChars);                      // BoundHeading generalised; never splits a text element
}
```
`RepositorySelfInspectionService.TryGetLocalFullPath` stays as a one-line forwarder, so existing tests are unchanged.

- [ ] **Step 1: Write failing tests.**
  - `Bound_TruncatesOnTextElementBoundary`: "a" + 199×"x" + "👍🏽" with max 200 → length ≤ 200 and does not end with a lone surrogate.
  - `StripInvisible_RemovesBidiOverride`: "a\u202Eb" → "ab".
  - `LocalPathGuard_RejectsUnc`: `@"\\server\share"` → null.
  - `LocalPathGuard_DetectsJunctionAncestor`: create the junction with `cmd.exe /d /c mklink /J`, as in `RepositorySelfInspectionTests`; skip if `mklink` fails.
- [ ] **Step 2:** Run `-Filter "FullyQualifiedName~UntrustedText|FullyQualifiedName~LocalPathGuard"`. Expected: build FAIL (types missing).
- [ ] **Step 3:** Move the bodies and make `RepositorySelfInspectionService` call the new classes. No behaviour change.
- [ ] **Step 4:** Run the same filter plus `FullyQualifiedName~RepositorySelfInspection`. Expected: PASS, with the existing self-inspection tests still green.
- [ ] **Step 5:** Commit `refactor(safety): share local-path guard and untrusted-text helpers`.

## Task 2: Models and price list

**Files:** Create `AgentActivity/AgentActivityModels.cs`, `AgentActivity/AgentPriceList.cs`. Test `AgentPriceListTests.cs`.

**Interfaces — Produces** (snake_case `[JsonStringEnumMemberName]` on every enum member):
```csharp
public enum ActionKind { FileEdit, FileCreate, Command, AgentSpawn, Message, Commit, OtherTool }
public enum RunOutcome { Completed, StoppedByUser, Error, Running, Unknown }
public enum CostSource { EstimatedPriceList, OtelOfficial, Unknown }     // "estimated-price-list"/"otel-official"/"unknown" (spec uses hyphens)
public enum IngestIssueKind { UnparsedLine, UnknownVersion, FileTooLarge, LineTooLong, LinkSkipped, RejectedPayload }
public enum ScanState { Idle, Running, Completed, Partial, Failed }

public sealed record TokenUsage(long? Input, long? Output, long? CacheWrite5m, long? CacheWrite1h, long? CacheRead, long? Thinking);
public sealed record ApiCallRecord(string MessageId, string RunId, string? Model, DateTimeOffset At, TokenUsage Usage);
public sealed record ActionRecord(string Id, string RunId, DateTimeOffset At, ActionKind Kind, string ToolName,
                                  string? Target, int? LinesAdded, int? LinesRemoved, string? CommitSha);
public sealed record ActionResultUpdate(string ToolUseId, ActionKind? Kind, int? LinesAdded, int? LinesRemoved, string? CommitSha);
public sealed record SessionObservation(string SessionId, string ProjectLabel, string? GitBranch, string? ClientVersion,
                                        DateTimeOffset? FirstAt, DateTimeOffset? LastAt);
public sealed record RunObservation(string RunId, string SessionId, string AgentType, string? Description,
                                    string? ParentToolUseId, string? Model, DateTimeOffset? FirstAt, DateTimeOffset? LastAt, RunOutcome Outcome);
public sealed record IngestIssue(string Source, string? ClientVersion, IngestIssueKind Kind, int Count);
public sealed record TranscriptBatch(IReadOnlyList<ApiCallRecord> ApiCalls, IReadOnlyList<ActionRecord> Actions,
                                     IReadOnlyList<ActionResultUpdate> ResultUpdates, SessionObservation? Session,
                                     RunObservation? Run, IReadOnlyList<IngestIssue> Issues);
public sealed record ScanStatus(ScanState State, DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt,
                                int FilesScanned, int FilesSkipped, int LinesUnparsed, string? Message);

public sealed record ModelPrice(decimal Input, decimal Output, decimal CacheWrite5m, decimal CacheWrite1h, decimal CacheRead); // USD per MTok
public sealed class AgentPriceList {
  public required string Version { get; init; }
  public required DateOnly ValidFrom { get; init; }
  public string? Source { get; init; }
  public required IReadOnlyDictionary<string, ModelPrice> Models { get; init; }
  public static AgentPriceList Default { get; }
  public static AgentPriceList Load(string path, out string? error);   // missing → Default, error null; invalid/oversized (>64 KiB) → Default, error set
  public long? EstimateCostMicroUsd(string? model, TokenUsage usage);  // unknown model or all-null usage → null; null token fields count as 0
}
```
File format, spec §4: `{ "version", "valid_from", "source", "models": { "<id>": { "input", "output", "cache_write_5m", "cache_write_1h", "cache_read" } } }`. Model lookup: exact id first, then the id with a trailing `-\d{8}` date suffix removed.

**Default price list.** The coordinator verifies prices against the official pricing page on the day of execution and writes the values and the `source` URL into the brief.

Provisional values read on 2026-10-13 from `https://claude.com/pricing` through an automated summary, **to re-verify**, USD/MTok:

| Model | Input | Output | Cache write 5m | Cache read |
|---|---|---|---|---|
| `claude-opus-5-5` | 4 | 20 | 5 | 0.20 |
| `claude-sonnet-5-5` | 2 | 10 | 2.50 | 0.10 |
| `claude-fable-5-1` | 10 | 50 | 12.50 | 0.25 |

- The page showed no 1h cache-write price. Use the price the official page gives, or 2× input if the docs state that rule.
- Haiku 4.5 (`claude-haiku-4-5-20251001`) did not appear. Omit any model that cannot be verified: its cost then stays "sconosciuto", which is the honest result.

- [ ] **Step 1: Write failing tests.**
  - `Estimate_KnownModel`: opus, 1,000,000 input and 0 elsewhere → `Input * 1_000_000` micro-USD.
  - `Estimate_UnknownModel_ReturnsNull`.
  - `Estimate_DateSuffixedId_MatchesBase`: `claude-opus-5-5-20261001` priced like `claude-opus-5-5`.
  - `Load_MissingFile_ReturnsDefaultNoError`.
  - `Load_InvalidJson_ReturnsDefaultWithError`.
  - `Enums_SerializeSnakeCase`: `ActionKind.FileEdit` → `"file_edit"`, `CostSource.EstimatedPriceList` → `"estimated-price-list"`.
- [ ] **Step 2:** Run `-Filter "FullyQualifiedName~AgentPriceList"`. Expected: build FAIL.
- [ ] **Step 3:** Implement both files.
- [ ] **Step 4:** Run the same filter. Expected: PASS.
- [ ] **Step 5:** Commit `feat(agent-activity): models and versioned price list`.

## Task 3: Transcript line parser (pure)

**Files:** Create `AgentActivity/TranscriptLineParser.cs`, `AgentActivity/ActivityPaths.cs`. Test `TranscriptLineParserTests.cs`, `TranscriptFixtures.cs`.

**Interfaces:**
- Consumes: Task 1 `UntrustedText`; Task 2 records; `SecretRedactor` (`Ryzhuk.Assistant.Core.Broker`, `string Redact(string)`). Tests build it with `SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"))`.
- Produces:
```csharp
public sealed record SubagentMeta(string? AgentType, string? Description, string? ToolUseId, int? SpawnDepth, bool StoppedByUser);
public sealed record TranscriptFileContext(string SessionId, string RunId, string ProjectLabel, SubagentMeta? Meta);
public static class TranscriptLineParser {
  public static IReadOnlyList<string> KnownClientVersionPrefixes { get; }   // ["2.1."]
  public static SubagentMeta? ParseMeta(string json);                      // null on invalid JSON
  public static TranscriptBatch ParseLines(TranscriptFileContext context, IEnumerable<string> lines, SecretRedactor redactor);
}
public static class ActivityPaths {
  public const string OutsideRepo = "(fuori dal repo)";
  public static string? ToRepoRelative(string? absolutePath, string? cwd);
}
```

**Mapping rules** (formats verified on real transcripts, client 2.1.287):
- **Run id and agent type.** Run id is `main:<sessionId>` for the main file and `<agentId>` for `subagents/agent-<agentId>.jsonl`. `AgentType` is `"main"`, or `meta.AgentType ?? "unknown"`.
- **Session and run fields.** `SessionObservation` and `RunObservation` take the min/max of `timestamp`, the last `gitBranch` and `version`, and the last `message.model`. `Outcome` is `StoppedByUser` when `meta.StoppedByUser`, otherwise `Unknown` (the collector finalises it). `ParentToolUseId` is `meta.ToolUseId`.
- **`type == "assistant"` lines.**
  - API call: one `ApiCallRecord` per `message.id`.
  - Usage mapping:
    - `usage.input_tokens` → `Input`, `output_tokens` → `Output`;
    - `cache_read_input_tokens` → `CacheRead`;
    - `cache_creation.ephemeral_5m_input_tokens` / `ephemeral_1h_input_tokens` → `CacheWrite5m` / `CacheWrite1h`; if `cache_creation` is absent, all of `cache_creation_input_tokens` goes to 5m;
    - `output_tokens_details.thinking_tokens` → `Thinking`;
    - absent field → null.
  - Several lines with the same id inside one batch: keep the per-field max.
- **`tool_use` blocks** (`{id, name, input}`) → `ActionRecord`:
  - `Edit`, `MultiEdit` → `FileEdit`, target `input.file_path`. `NotebookEdit` → `FileEdit`, target `input.notebook_path`. `Write` → `FileCreate`, target `input.file_path`.
  - `Bash`, `PowerShell` → `Command`, target = sanitized `input.description` (null if absent).
    - Becomes `Commit` when `input.command` matches `(^|[;&|]\s*)git(\s+-C\s+("[^"]*"|\S+))?\s+commit\b`.
    - The command text itself is never stored.
  - `Agent` or `Task` → `AgentSpawn`, target `input.subagent_type`.
  - `SendMessage` → `Message`, target `input.to`.
  - Anything else → `OtherTool`, target null.
  - Paths go through `ActivityPaths.ToRepoRelative(path, line.cwd)`.
- **`type == "user"` lines with `toolUseResult`.** Take the `tool_use_id` from the first `message.content[].tool_result`, then build an `ActionResultUpdate`:
  - `structuredPatch[].lines` → count lines starting with `+` (added) and `-` (removed);
  - `toolUseResult.type == "create"` with `content` → added = line count, removed = 0, `Kind = FileCreate`; `type == "update"` → `Kind = FileEdit`;
  - commit SHA from `toolUseResult.stdout` with regex `(?m)^\[[^\]\s]+(?: \(root-commit\))? ([0-9a-f]{7,40})\]`.
- **`ActivityPaths.ToRepoRelative`.**
  - Null or not rooted → null.
  - Under `cwd` → relative with `/`.
  - Then, if the relative path starts with `.claude/worktrees/<name>/`, strip that prefix.
  - Otherwise → `OutsideRepo`.
  - Case-insensitive comparison on Windows.
- **Issues.**
  - A line that is not a JSON object, or a known type with a malformed field → `UnparsedLine`, counted and keyed by version.
  - The first line whose `version` matches no `KnownClientVersionPrefixes` → one `UnknownVersion` issue for the batch; parsing continues for known fields.
  - `Source` = `"transcript"`.

- [ ] **Step 1: Write failing tests.** `TranscriptFixtures` provides `AssistantLine(id, model, usage, params toolUses)`, `UserToolResultLine(toolUseId, toolUseResultJson)` and `MetaJson(...)`. Tests:
  - `SameMessageIdRepeatedPerBlock_CountsOnce`: 3 lines with id `msg_1` → 1 ApiCall.
  - `CacheCreationSplit_5mAnd1h`.
  - `AbsentUsageField_IsNullNotZero`: no `cache_read_input_tokens` → `CacheRead == null`.
  - `Meta_StoppedByUser_SetsOutcome`.
  - `Meta_ToolUseId_BecomesParentToolUseId`.
  - `EditWithStructuredPatch_CountsLines`: lines `[" a","+b","+c","-d"]` → added 2, removed 1.
  - `WriteCreate_CountsContentLines`.
  - `PathOutsideCwd_IsFuoriDalRepo`.
  - `WorktreePrefixStripped`: cwd `C:\r`, path `C:\r\.claude\worktrees\t1\src\A.cs` → `src/A.cs` (Review Focus 2).
  - `CommandDescription_SecretRedacted`: description contains a GitHub-token-shaped string → stored value lacks it.
  - `CommandDescription_BidiStrippedAndBounded`: description with U+202E and 500 chars → no U+202E, length ≤ 200.
  - `CommandText_NeverStored`: no record field contains the `command` value `echo SENTINEL_CMD_7f3a`.
  - `GitCommit_DetectedWithSha`: stdout `[task/x 1a2b3c4] msg` → `Commit`, `CommitSha == "1a2b3c4"`.
  - `UnknownVersion_RecordsIssueAndStillParses`: version `9.0.1` → one `UnknownVersion` issue and the api call still parsed.
  - `GarbageLine_CountsUnparsed`.
- [ ] **Step 2:** Run `-Filter "FullyQualifiedName~TranscriptLineParser"`. Expected: build FAIL.
- [ ] **Step 3:** Implement with `JsonDocument` per line. No dynamic or reflection binding of untrusted JSON; read only the named properties.
- [ ] **Step 4:** Run the same filter. Expected: PASS.
- [ ] **Step 5:** Commit `feat(agent-activity): pure transcript parser`.

## Task 4: SQLite store

**Files:** Create `AgentActivity/IAgentActivityStore.cs`, `AgentActivity/SqliteAgentActivityStore.cs`. Test `SqliteAgentActivityStoreTests.cs`.

**Interfaces — Consumes** Task 2 records. **Produces:**
```csharp
public sealed record ScannedFileState(string RelativePath, long Length, DateTimeOffset LastWriteUtc, long Offset);
public sealed record TokenTotals(long? Input, long? Output, long? CacheWrite, long? CacheRead, long? Thinking);
public sealed record CostTotal(decimal? EstimatedUsd, int CallsWithoutPrice, string? PriceListVersion);
public sealed record GroupTotal(string Key, int Runs, TokenTotals Tokens, CostTotal Cost, long? AvgDurationMs, int StoppedByUser);
public sealed record SourceStatus(ScanStatus? LastScan, string PriceListVersion, DateOnly PriceListValidFrom, string? PriceListError,
                                  IReadOnlyList<IngestIssue> RecentIssues, IReadOnlyList<string> InactiveSources);
public sealed record ActivitySummary(string Range, DateTimeOffset From, DateTimeOffset To, int Sessions, int Runs, int FilesChanged,
                                     TokenTotals Tokens, CostTotal Cost, IReadOnlyList<GroupTotal> ByAgentType,
                                     IReadOnlyList<GroupTotal> ByModel, SourceStatus Sources);
public sealed record SessionQuery(DateTimeOffset? From, DateTimeOffset? To, string? AgentType, string? Model, RunOutcome? Outcome, int Limit, string? Cursor);
public sealed record SessionListItem(string Id, string Origin, string ProjectLabel, string? GitBranch, DateTimeOffset? StartedAt,
                                     DateTimeOffset? EndedAt, long? DurationMs, int Runs, TokenTotals Tokens, CostTotal Cost);
public sealed record SessionPage(IReadOnlyList<SessionListItem> Items, string? NextCursor);
public sealed record RunNode(string Id, string? ParentRunId, string AgentType, string? Description, string? Model,
                             DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, long? DurationMs, RunOutcome Outcome,
                             TokenTotals Tokens, CostTotal Cost, TokenTotals BranchTokens, CostTotal BranchCost,
                             CostSource CostSource, IReadOnlyList<RunNode> Children);
public sealed record SessionDetail(SessionListItem Session, IReadOnlyList<RunNode> Roots);
public sealed record ActionPage(IReadOnlyList<ActionRecord> Items, string? NextCursor);

public interface IAgentActivityStore {
  ScannedFileState? GetFileState(string relativePath);
  void ApplyBatch(TranscriptBatch batch, ScannedFileState newState, AgentPriceList prices);   // one transaction
  void RecordIssues(IReadOnlyList<IngestIssue> issues, DateTimeOffset at);
  void LinkParentRuns();
  int ApplyRetention(DateTimeOffset cutoff);
  int RecalculateCosts(AgentPriceList prices);
  void SaveScanStatus(ScanStatus status);
  ScanStatus? GetLastScanStatus();
  ActivitySummary GetSummary(string range, DateTimeOffset from, DateTimeOffset to, AgentPriceList prices, string? priceListError);
  SessionPage ListSessions(SessionQuery query);
  SessionDetail? GetSession(string sessionId);
  ActionPage ListActions(string runId, int limit, string? cursor);
}
public sealed class SqliteAgentActivityStore : IAgentActivityStore { public SqliteAgentActivityStore(string databasePath); }
public sealed class InvalidCursorException : Exception { }
```

**Schema v1.**
- Created lazily on first use and guarded by `PRAGMA user_version`: 0 → create everything and set it to 1. A value greater than 1 → throw `InvalidOperationException("agent-activity.db schema newer than this build")`.
- `PRAGMA journal_mode=WAL`.
- Tables (snake_case; timestamps ISO-8601 UTC text):
  - `sessions(id PK, origin, project_label, git_branch, client_version, started_at, ended_at, source)`
  - `agent_runs(id PK, session_id, parent_run_id, parent_tool_use_id, agent_type, description, model, effort, started_at, ended_at, outcome)`
  - `api_calls(message_id PK, run_id, model, at, input_tokens, output_tokens, cache_write_5m_tokens, cache_write_1h_tokens, cache_read_tokens, thinking_tokens, cost_micro_usd, cost_source, price_list_version)`
  - `actions(id PK, run_id, at, kind, tool_name, target, lines_added, lines_removed, commit_sha)`
  - `ingest_issues(day, source, client_version, kind, count, PRIMARY KEY(day, source, client_version, kind))` — store `client_version` as `''` when null
  - `scanned_files(relative_path PK, length, last_write_utc, offset)`
  - `scan_status(id INTEGER PK CHECK(id=1), json)`
- Indexes: `api_calls(run_id)`, `api_calls(at)`, `actions(run_id, at)`, `agent_runs(session_id)`, `sessions(started_at)`.

**Write rules.**
- Upserts are idempotent:
  - `api_calls`: each token column `= MAX(COALESCE(old,new), COALESCE(new,old))` (Review Focus 3); cost recomputed from the merged usage;
  - `sessions` and `agent_runs`: `started_at = MIN`, `ended_at = MAX`; non-null wins for the other fields;
  - `outcome`: `stopped_by_user` is sticky, otherwise the new value wins.
- `ActionResultUpdate` updates the matching action. If the action is not present yet (cross-chunk), insert a placeholder action row with `kind = other_tool`, `tool_name = ''` and the counts; the later `tool_use` upsert fills the remaining fields without overwriting non-null counts.
- `LinkParentRuns`: `UPDATE agent_runs SET parent_run_id = (SELECT run_id FROM actions WHERE id = agent_runs.parent_tool_use_id) WHERE parent_tool_use_id IS NOT NULL`. It leaves NULL when there is no match (Review Focus 4).
- `ApplyRetention`: deletes sessions whose `ended_at < cutoff`, together with their runs, calls and actions, and ingest_issues older than the cutoff. It keeps `scanned_files`, so trimmed history is not re-imported.

**Query rules.**
- Range totals filter `api_calls.at` within `[from, to)` (Review Focus 5).
- `FilesChanged` = distinct `target` of `file_edit`/`file_create` actions in range, excluding `OutsideRepo`.
- `CostTotal.EstimatedUsd` = sum of known costs, or null when every call is unpriced. `CallsWithoutPrice` counts NULL-cost calls.
- `InactiveSources` = `["otel", "statusline", "internal"]` in Phase 1.
- Pagination: order by `started_at DESC, id DESC` (`at ASC, id ASC` for actions). The cursor is base64url of `"<iso>|<id>"`; a malformed cursor → `InvalidCursorException`.

- [ ] **Step 1: Write failing tests** (temp db per test, deleted in `Dispose`):
  - `Schema_FreshDb_SetsUserVersion1`.
  - `Schema_NewerVersion_Throws`.
  - `ApplyBatch_Twice_SameCounts` (idempotence).
  - `SameMessageAcrossBatches_TakesMaxTokens`: output 10 then 25 → stored 25, single row.
  - `UnpricedModel_CostNull_CountedWithoutPrice`.
  - `RecalculateCosts_UpdatesVersionAndCost`.
  - `LinkParentRuns_MatchesSpawnAction`.
  - `LinkParentRuns_NoMatch_LeavesRoot` (and `GetSession` returns it in `Roots`).
  - `BranchTotals_IncludeDescendants`.
  - `Retention_DeletesOldSessionsKeepsFileState`.
  - `Summary_CountsByCallTimeNotSessionStart`.
  - `ListSessions_PaginatesWithCursor`: 3 sessions, limit 2 → 2 items plus cursor, then 1 item and null.
  - `ListSessions_InvalidCursor_Throws`.
  - `ResultUpdateBeforeToolUse_Merges`.
- [ ] **Step 2:** Run `-Filter "FullyQualifiedName~SqliteAgentActivityStore"`. Expected: build FAIL.
- [ ] **Step 3:** Implement. Open connections with `SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = path }.ToString())`. All SQL is parameterized.
- [ ] **Step 4:** Run the same filter. Expected: PASS.
- [ ] **Step 5:** Commit `feat(agent-activity): sqlite store with idempotent upserts and queries`.

## Task 5: Transcript collector, options, scan coordinator

**Files:** Create `AgentActivity/AgentActivityOptions.cs`, `AgentActivity/TranscriptActivityCollector.cs`, `AgentActivity/AgentActivityScanCoordinator.cs`. Test `TranscriptActivityCollectorTests.cs`.

**Interfaces — Consumes** Tasks 1–4. **Produces:**
```csharp
public sealed class AgentActivityOptions {
  public string? ProjectsRoot { get; init; }             // null → scan reports Failed "radice transcript non valida o assente"
  public string ProjectFilter { get; init; } = "Ryzhuk-Assistant";
  public long MaxFileBytes { get; init; } = 64L * 1024 * 1024;
  public int MaxLineBytes { get; init; } = 1024 * 1024;
  public int MaxFiles { get; init; } = 5000;
  public TimeSpan ScanTimeout { get; init; } = TimeSpan.FromSeconds(30);
  public TimeSpan RunningThreshold { get; init; } = TimeSpan.FromMinutes(5);
  public int RetentionDays { get; init; } = 180;
  public int? ScanIntervalMinutes { get; init; }
  public required string DatabasePath { get; init; }     // <data root>/agent-activity.db
  public required string PriceListPath { get; init; }    // <data root>/agent-pricing.json
  public static AgentActivityOptions FromEnvironment(AssistantDataPaths paths);
}
public sealed class TranscriptActivityCollector {
  public TranscriptActivityCollector(AgentActivityOptions options, IAgentActivityStore store, SecretRedactor redactor, TimeProvider? time = null);
  public Task<ScanStatus> ScanAsync(CancellationToken ct);
}
public sealed class AgentActivityScanCoordinator {
  public AgentActivityScanCoordinator(TranscriptActivityCollector collector, IAgentActivityStore store);
  public ScanStatus Current { get; }                      // last persisted status, or Idle
  public ScanStatus StartOrGetRunning();                  // starts a background scan if none is running; returns Running status
  public Task<ScanStatus> RunNowAsync(CancellationToken ct); // awaits; joins a scan already in flight
}
public sealed class AgentActivityScanScheduler : BackgroundService { /* returns immediately when ScanIntervalMinutes is null */ }
```

**Scan algorithm (fixed decisions):**
1. Enumerate the direct child directories of `ProjectsRoot` whose name contains `ProjectFilter` (ordinal ignore-case). Skip reparse-point dirs and record `LinkSkipped`.
2. In each one, take `*.jsonl` at top level (main) and `<sessionId>/subagents/agent-*.jsonl`, with `agent-<id>.meta.json` read alongside (≤ 64 KiB, through `ParseMeta`). Do not recurse elsewhere.
3. Skip files that are reparse points, or that have `LocalPathGuard.HasLinkedAncestor(ProjectsRoot, file)`, and record `LinkSkipped`. Files over `MaxFileBytes` → `FileTooLarge`. Stop enumerating at `MaxFiles`; the status becomes `Partial` with a message.
4. **Incremental read.**
   - Stored state with `length < state.Offset`, or same length with a different mtime → reread from 0. Otherwise resume at `state.Offset`.
   - Open with `FileShare.ReadWrite | FileShare.Delete` and read in 64 KiB chunks.
   - A line longer than `MaxLineBytes` → discard through the next `\n` and record `LineTooLong`.
   - **Trailing bytes without `\n` are not consumed** (Review Focus 1). The new offset is the byte after the last `\n`.
   - Decode each line as UTF-8.
5. **Outcome.** If the batch's run outcome is `Unknown`, it becomes `Running` when the file's `LastWriteUtc > now - RunningThreshold`, otherwise `Completed`.
6. `store.ApplyBatch(batch, newState, prices)` per file, as one transaction per file.
7. Check `ct` and the deadline (`ScanTimeout`, measured with `TimeProvider`) between files. Expiry → status `Partial`, keeping files already applied.
8. After the loop:
   - `LinkParentRuns()`;
   - `ApplyRetention(now - RetentionDays)`;
   - `RecalculateCosts(prices)` only when the loaded price-list version differs from the last stored one;
   - `RecordIssues(...)`, `SaveScanStatus(...)`.
   - `ProjectLabel` = the project folder name, sanitized through `UntrustedText`.
   - Prices come from `AgentPriceList.Load(PriceListPath, out _)` at scan start.

`FromEnvironment` validates `RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR` with `LocalPathGuard.TryGetLocalFullPath`. An invalid value → `ProjectsRoot = null`; the scan then fails with a message and **never** silently falls back to the default.

- [ ] **Step 1: Write failing tests** (temp `ProjectsRoot`, temp db, fixtures from Task 3):
  - `Scan_MainAndSubagent_BuildsTree`.
  - `Scan_Twice_IsIdempotent`.
  - `Scan_PartialTrailingLine_NotConsumedThenReadWhole`: write a line without `\n`, scan (0 calls), append `\n`, scan (1 call).
  - `Scan_FileGrew_ResumesFromOffset`.
  - `Scan_FileTruncated_RereadsFromStart`.
  - `Scan_OversizedFile_SkippedWithIssue`: set `MaxFileBytes = 1024` in the test.
  - `Scan_OverlongLine_SkippedRestParsed`: `MaxLineBytes = 512`.
  - `Scan_JunctionProjectFolder_Skipped` and `Scan_JunctionAncestorOfFile_Skipped`, both using `mklink /J` and skipped if unavailable.
  - `Scan_NonMatchingFolder_Ignored`.
  - `Scan_MaxFiles_Partial`: `MaxFiles = 1` with 2 files.
  - `Scan_Timeout_Partial`: a fake `TimeProvider` advances past `ScanTimeout` after the first file.
  - `Scan_InvalidRoot_Failed`.
  - `Scan_RecentFile_Running_OldFile_Completed`.
  - `Db_ContainsNoFixtureSecrets`: the fixture includes the prompt `SENTINEL_PROMPT_91c2`, an assistant text block `SENTINEL_REPLY_5d0e`, the command `SENTINEL_CMD_7f3a`, the file content `SENTINEL_CONTENT_e44b` and a tool output `SENTINEL_STDOUT_0b9d`; after the scan, the raw bytes of `agent-activity.db` (plus `-wal`, after a checkpoint) contain none of them. This is spec §11 Phase-1 acceptance.
  - `Coordinator_SecondStartWhileRunning_ReturnsRunning`.
  - `Options_InvalidProjectsDir_NullRoot` (UNC).
  - `Options_RetentionOutOfRange_Default`.
- [ ] **Step 2:** Run `-Filter "FullyQualifiedName~TranscriptActivityCollector"`. Expected: build FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the same filter. Expected: PASS.
- [ ] **Step 5:** Commit `feat(agent-activity): bounded incremental transcript collector`.

## Task 6: DI and read API

**Files:** Modify `DependencyInjection.cs` and `AssistantApiHost.cs`. Create `Api/Endpoints/AgentActivityEndpoints.cs`. Test `AgentActivityEndpointTests.cs`.

**Interfaces — Consumes** Tasks 4–5. **Produces** the routes, all under the existing `/v1/assistant` group, via `public static void Map(RouteGroupBuilder group)`:

| Route | OK | Errors |
|---|---|---|
| `GET agent-activity/summary?range=1d\|7d\|30d` (default `7d`) | 200 `ActivitySummary` | 400 `{error:"invalid_range"}` |
| `GET agent-activity/sessions?from&to&agent_type&model&outcome&limit&cursor` | 200 `SessionPage` | 400 `invalid_limit` / `invalid_cursor` / `invalid_outcome` / `invalid_date` |
| `GET agent-activity/sessions/{id}` | 200 `SessionDetail` | 404 `{error:"not_found"}` |
| `GET agent-activity/runs/{id}/actions?limit&cursor` | 200 `ActionPage` | 400 as above |
| `GET agent-activity/scan` | 200 `ScanStatus` (`Current`) | — |
| `POST agent-activity/scan` | 202 `ScanStatus` (`StartOrGetRunning()`) | — |

DI, in `AddAssistantCore`:
- `TryAddSingleton(sp => AgentActivityOptions.FromEnvironment(sp.GetRequiredService<AssistantDataPaths>()))`;
- `AddSingleton<IAgentActivityStore>(sp => new SqliteAgentActivityStore(opts.DatabasePath))`;
- `AddSingleton<TranscriptActivityCollector>()`, `AddSingleton<AgentActivityScanCoordinator>()`;
- `AddHostedService<AgentActivityScanScheduler>()`.

Nothing scans at startup.

- [ ] **Step 1: Write failing tests.** Build the host as `SelfInspectionEndpointTests` does: `AssistantApiHost.Build(args: [], dataRootOverride: temp, portOverride: 0, configureServices: s => s.AddSingleton(new AgentActivityOptions { ProjectsRoot = tempProjects, DatabasePath = …, PriceListPath = … }))`, then `StartAsync` and `OwnerTokenStore.EnsureToken()`.
  - `AllRoutes_WithoutToken_401`: theory over the 6 routes.
  - `Scan_ThenSummary_ShowsCostAndPriceVersion`: POST scan, poll `GET scan` until not Running (≤ 10 s), then summary contains `estimated_usd` and `price_list_version`.
  - `Sessions_LimitOver200_400`, `Sessions_Limit0_400`.
  - `Sessions_BadCursor_400`.
  - `Summary_BadRange_400`.
  - `SessionDetail_Unknown_404`.
  - `Responses_ContainNoAbsolutePaths`: the serialized bodies of summary, sessions, detail and actions match neither `[A-Za-z]:\\` nor `\\\\`.
  - `Enums_AreSnakeCaseStrings`: `"stopped_by_user"` / `"file_edit"` appear in the JSON.
- [ ] **Step 2:** Run `-Filter "FullyQualifiedName~AgentActivityEndpoint"`. Expected: build FAIL.
- [ ] **Step 3:** Implement. `InvalidCursorException` → 400 `invalid_cursor`.
- [ ] **Step 4:** Run the same filter. Expected: PASS.
- [ ] **Step 5:** Commit `feat(agent-activity): owner-authenticated read API`.

## Task 7: Panel section and smoke

**Files:** Create `src/Ryzhuk.Assistant.Api/AgentActivityPanel.cs` (`internal static class AgentActivityPanel { public const string SectionHtml; public const string Script; }`). Modify `DashboardEndpoints.cs`: add the nav link `<a href="#agent-activity">Attività agenti</a>` and interpolate the section and script. Modify `scripts/smoke-panel.ps1` and `scripts/smoke-panel.mjs`.

**Section content** (spec §7, Phase 1 parts; Italian; each block has a one-line `muted small` explanation):
1. **Riepilogo.** Range buttons Oggi / 7 giorni / 30 giorni. Shows costo stimato (with "listino <version> del <date>"; "parziale: N chiamate senza prezzo" when `calls_without_price > 0`; "sconosciuto" when null), token by type, agenti (run), file modificati. Quota bars are a placeholder: "Quota Max: disponibile dalla Fase 2".
2. **Sessioni.** Filter inputs (agente, modello, esito) and a table (inizio, progetto, branch, durata, run, token, costo). "Altre" loads the next cursor. Clicking a row loads the detail tree as nested `<ul>`, coordinator → subagent, each node showing tipo, descrizione, modello, durata, esito, token, costo with source label and branch totals.
3. **Dettaglio agente.** Clicking a run node loads the action timeline (ora, tipo, strumento, target, +/− righe, commit SHA as text).
4. **Per tipo di agente.** From `by_agent_type`: run, costo medio, durata media, fermato dall'utente.
5. **Stato fonti.** Last scan state, timing and counts; recent issues by version; price list in use and its error; inactive sources. Button "Aggiorna" → `POST scan`, then poll `GET scan` every 1 s until it is no longer `running`, then reload.

Reuse the existing in-memory token and fetch helper. Errors show in a `role="status"` line. No horizontal scroll at 1366px and 390px: tables sit in an `overflow-x:auto` wrapper inside the card, so the page itself never scrolls sideways.

- [ ] **Step 1:** Extend `smoke-panel.mjs` (failing first).
  - Seed: the `.ps1` sets `RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR` to a temp dir and writes one fixture transcript there (main + 1 subagent, model `claude-opus-5-5`) before starting the host.
  - At desktop 1366 and mobile 390: connect; click "Aggiorna"; wait for the sessions table to have ≥ 1 row; open the row; the tree shows 2 nodes; open the subagent; the action timeline has ≥ 1 row.
  - Assert `document.documentElement.scrollWidth <= innerWidth`, no console errors, and that no `<script>` or `<img>` was injected from fixture strings (the fixture description contains `<img src=x onerror=alert(1)>`).
- [ ] **Step 2:** Run `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/smoke-panel.ps1`. Expected: FAIL (section missing).
- [ ] **Step 3:** Implement the section and script.
- [ ] **Step 4:** Run the smoke again. Expected: `PASS`. Then run the full gate. Expected: `BUILD PASS … 0 warnings`, `TEST PASS`.
- [ ] **Step 5:** Commit `feat(agent-activity): Attività agenti panel section`.

## Task 8: Acceptance on real-transcript copy, docs, review (coordinator plus agents)

- [ ] **Step 1:** Copy the real `~/.claude/projects/*Ryzhuk-Assistant*` folders to a temp dir (copy only, read-only on the originals). Start the host from the worktree build with temp `RYZHUK_ASSISTANT_DATA`, `RYZHUK_ASSISTANT_PORT`, `RYZHUK_ASSISTANT_MISSIONS_DIR` and `RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR=<copy>` in the same command, and get the token from the temp data dir only. POST scan, then confirm:
  - sessions > 0;
  - at least one session tree with subagents;
  - `estimated_usd` non-null for priced models;
  - actions with repo-relative targets.

  Stop only the host process this step started, then delete the temp copy.
- [ ] **Step 2:** `docs-sync` updates `NEXT.md`, `docs/AI-HANDOFF.md`, `CHANGELOG-DECISIONS.md` and `docs/PROJECT_STATUS.md`, with a DEC entry for "separate derived db; transcript format best-effort". It also adds an operator note in `docs/AI-CODING-AGENT-INTEGRATION.md` listing the env vars and `agent-pricing.json`.
- [ ] **Step 3:** Independent reviews (DEC-005):
  - `security-reviewer` (filesystem reads of untrusted files, links, redaction, new API surface, HTML injection);
  - `code-reviewer` (correctness, spec deviations above).
  - Findings go back to the implementer; re-gate afterwards.
- [ ] **Step 4:** Merge into `main` with `--no-ff`, re-run the gate on `main`, remove the worktree. No push.

---

## Phase 2 outline — OTel + quota (separate plan after Phase 1 ships)

- Close open points 1–2 first by reading the official docs:
  - how `OTEL_EXPORTER_OTLP_HEADERS` or `otelHeadersHelper` can supply the bearer without plaintext in versioned files;
  - whether custom `agent.name` can be un-redacted.
- Schema v2: `quota_samples`, plus `otel_costs(session_id, agent_key, model, cost_micro_usd, at)`. Read paths prefer `otel-official` over the estimate per session and run.
- `POST /v1/otel/v1/metrics` and `/v1/otel/v1/logs`: `application/json` only, ≤ 1 MiB, a closed allow-list of metrics and attributes, rejects counted as `rejected_payload`.
- `POST /v1/assistant/agent-activity/quota`: percentages 0–100, `resets_at` within ±8 days, ≤ 1 per 30 s.
- `scripts/statusline-ryzhuk.ps1`: ≤ 1 s timeout, token from a data-dir file, silent on failure.
- Panel: quota bars with reset time and the "letto alle" timestamp.

## Phase 3 outline — internal persistent events

- `InternalActivityRecorder` subscribes to `AssistantEventBus`. It maps missions, coding-agent calls, approvals and errors to `sessions`/`agent_runs`/`actions` with `origin = ryzhuk-mission` and `source = internal`.
- Acceptance: the records survive a host restart and appear in the same panel. This closes TASK-005 point 4.


<!-- END ORIGINAL: docs/superpowers/plans/2026-10-13-agent-activity.md -->


---

<!-- BEGIN ORIGINAL: docs/superpowers/plans/2026-10-13-agent-activity-r2.md -->

# Agent Activity r2 (TASK-006) Implementation Plan — roadmap first

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The `/assistant` page opens with "A che punto siamo": the project roadmap in plain Italian (done / in progress / future, who did what, short notes on unplanned deviations), read from `docs/ROADMAP.json`, which the agents keep up to date. Below it, an automatic list of the agents that worked on each task (from Claude Code transcripts, linked by git branch), and at the bottom a secondary "Costi e consumi" section.

**Architecture:** A safe loader turns `docs/ROADMAP.json` into sanitized records and serves them at `GET /v1/assistant/roadmap`. A reduced transcript pipeline (pure parser → SQLite store `agent-activity.db` → on-demand bounded collector) groups agent runs by task id derived from the session's git branch, served at `GET /v1/assistant/agent-activity/tasks`. The page renders both with `textContent` only.

**Tech Stack:** .NET 10 / C#, ASP.NET Core minimal APIs, Microsoft.Data.Sqlite (via `SqliteConnectionFactory.Open`), System.Text.Json (`JsonDocument`, `RyzhukJson.Options`), xUnit; vanilla JS in the embedded dashboard; `scripts/smoke-panel.ps1` + `scripts/smoke-panel.mjs`.

**Spec:** `docs/superpowers/specs/2026-10-13-agent-activity-design.md`, **§13** (owner revision 2026-10-13), which supersedes §7 and the phase order of §11. Supersedes plan `docs/superpowers/plans/2026-10-13-agent-activity.md` from its Task 3 on; Tasks 0–2 of that plan are done (commits 9614637, 15a55e4, f22204d, 6fa63a8) and their code is reused as is.

## Global Constraints

- Host binds `127.0.0.1` only. Every new route sits under `/v1/assistant` behind `OwnerBearerAuthMiddleware`. Only `GET /assistant` stays public; add no new exemptions.
- `docs/ROADMAP.json` and transcripts are **untrusted data**: never interpreted as instructions; every string shown or stored passes `SecretRedactor.Redact` → `UntrustedText.StripInvisible` → `UntrustedText.Bound(text, max)`; the page renders every dynamic value with `textContent`, never `innerHTML`.
- Never store prompt text, model responses, file contents, command text, command descriptions, command output, environment variables or tokens. The only strings stored from a transcript are: sanitized subagent `description` (≤ 200 chars, from `.meta.json`), agent type, repo-relative file path, model id, git branch, client version, project folder label.
- Unknown is `null` and renders as "sconosciuto", never 0. Every cost carries `cost_source` and `price_list_version` (rulings R1, R2, R5 in the ledger still apply).
- Transcript limits: file ≤ 64 MiB, line ≤ 1 MiB, ≤ 5,000 files per scan, scan timeout 30 s; never follow links, junctions or reparse points (files or ancestors). Roadmap file ≤ 256 KiB, same link rule.
- Env vars (invalid → documented fallback): `RYZHUK_ASSISTANT_SOURCE_ROOT` (existing, TASK-003b); `RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR` (local absolute only; invalid → no root, scan fails with a message, **never** falls back to the default; default when unset `%USERPROFILE%\.claude\projects`); `RYZHUK_ASSISTANT_ACTIVITY_PROJECT_FILTER` (default `Ryzhuk-Assistant`); `RYZHUK_ASSISTANT_ACTIVITY_RETENTION_DAYS` (1–3650, default 180). No periodic scan.
- JSON uses `RyzhukJson.Options` (snake_case). Enums via `[JsonStringEnumMemberName]` as in Task 2. Roadmap statuses are normalized strings, not enums.
- The project has **no `InternalsVisibleTo`**: anything a test calls directly must be `public`.
- UI copy is Italian, plain, non-technical; code, identifiers, comments, commits are English.
- Tests and the gate never touch `%LOCALAPPDATA%\RyzhukAssistant` or the real `~/.claude/projects`. Any host start sets `RYZHUK_ASSISTANT_DATA`, `RYZHUK_ASSISTANT_PORT`, `RYZHUK_ASSISTANT_MISSIONS_DIR` and `RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR` to temp values in the same command.
- Gate: iterate `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1 -Stage build -NoRestore`, then `… -Stage test -NoRestore -Filter "FullyQualifiedName~<Class>"` (test stage uses `--no-build`); full gate `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1` with `C:\Program Files\Git\usr\bin` prepended to `PATH` in the same command. UI tasks also run `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/smoke-panel.ps1`.
- Implementers commit each task on `task/006-agent-activity` (ruling R4); no merge, no push.

## Review Focus

1. **Hand-edited roadmap with an unknown status, a missing optional field, or a trailing comma.** Expected: the page still renders; unknown status shows "sconosciuto"; a warning code is returned; nothing throws. Owner: Task 3.
2. **Host running from binaries outside the repo, or `docs/ROADMAP.json` missing/oversized/malformed.** Expected: `available:false` with an error code, and the page shows a clear Italian message instead of breaking. Owner: Tasks 3–4.
3. **Branch names that are not task branches** (`main`, `task/p0-panel-smoke-fixes`, `docs/agent-activity-spec`, null) **and real task branches** (`task/006-agent-activity` → `TASK-006`, `task/003b-self-inspection` → `TASK-003b`). Expected: non-task runs grouped as "non collegato", never mislinked. Owner: Task 6.
4. **A transcript being written during a scan** (last line without `\n`). Expected: the partial line is not consumed; the next scan reads it whole. Owner: Task 8.
5. **The same `message.id` across two incremental scans with growing `output_tokens`.** Expected: one `api_calls` row with the max tokens, cost not double-counted. Owner: Task 7.

---

## File Structure

New, namespace `Ryzhuk.Assistant.Core.Roadmap`, folder `src/Ryzhuk.Assistant.Core/Roadmap/`:
- `RoadmapModels.cs` — records and status constants.
- `RoadmapReader.cs` — locate, bound, parse and sanitize `docs/ROADMAP.json`.

New, namespace `Ryzhuk.Assistant.Core.CodingAgents`:
- `RepositoryRootLocator.cs` — repo-root resolution extracted from `RepositorySelfInspectionService` (behaviour unchanged).

New, `src/Ryzhuk.Assistant.Core/AgentActivity/`:
- `TranscriptLineParser.cs`, `ActivityPaths.cs`, `TaskBranch.cs` — pure parsing.
- `IAgentActivityStore.cs`, `SqliteAgentActivityStore.cs` — reduced schema and the per-task query.
- `AgentActivityOptions.cs`, `TranscriptActivityCollector.cs`, `AgentActivityScanCoordinator.cs`.

API: `src/Ryzhuk.Assistant.Api/Endpoints/RoadmapEndpoints.cs`, `src/Ryzhuk.Assistant.Api/Endpoints/AgentActivityEndpoints.cs`, `src/Ryzhuk.Assistant.Api/RoadmapPanel.cs` (const HTML/CSS/JS strings), modified `DashboardEndpoints.cs`, `AssistantApiHost.cs`, `src/Ryzhuk.Assistant.Core/DependencyInjection.cs`.

Docs/process: `docs/ROADMAP.json` (seeded by the coordinator, already committed with this plan), `.claude/agents/docs-sync.md`, `.claude/skills/ryzhuk-task/SKILL.md`, `AGENTS.md`, `docs/DEVELOPMENT-PROTOCOL.md`.

Tests (flat, `tests/Ryzhuk.Assistant.Tests/`): `RoadmapReaderTests.cs`, `RepositoryRoadmapFileTests.cs`, `RoadmapEndpointTests.cs`, `TranscriptLineParserTests.cs`, `TranscriptFixtures.cs`, `SqliteAgentActivityStoreTests.cs`, `TranscriptActivityCollectorTests.cs`, `AgentActivityEndpointTests.cs`.

---

## Task 3: Roadmap reader and repo-root locator

**Files:** Create `CodingAgents/RepositoryRootLocator.cs`, `Roadmap/RoadmapModels.cs`, `Roadmap/RoadmapReader.cs`. Modify `CodingAgents/RepositorySelfInspection.cs` (`ResolveSourceRoot`, `TryNormalizeAbsoluteLocalDirectory`, `IsRepositoryRoot` move to the locator; the service calls it). Test `RoadmapReaderTests.cs`, `RepositoryRoadmapFileTests.cs`.

**Interfaces — Produces:**
```csharp
namespace Ryzhuk.Assistant.Core.CodingAgents;
public sealed record RepositoryRootResult(SelfInspectionStatus Status, string? Root);
public static class RepositoryRootLocator {
  public static RepositoryRootResult Resolve(RepositorySelfInspectionOptions options); // moved verbatim: configured root, else walk up ≤ MaxDiscoveryLevels looking for AGENTS.md + *.sln/*.slnx
}

namespace Ryzhuk.Assistant.Core.Roadmap;
public static class RoadmapStatus {            // normalized lower-case strings
  public const string Done = "done", InProgress = "in_progress", Paused = "paused", Blocked = "blocked",
                      Next = "next", Todo = "todo", Unknown = "unknown";
  // phase: done|in_progress|todo; task: done|in_progress|paused|blocked|next|todo; step: done|in_progress|todo
}
public sealed record RoadmapStep(string Title, string Status, string? Note);
public sealed record RoadmapWork(string Role, string? AgentType, string What);
public sealed record RoadmapIssue(string Title, string Text);
public sealed record RoadmapTask(string Id, string Title, string Status, string? Summary, string? Now,
                                 IReadOnlyList<RoadmapStep> Steps, IReadOnlyList<RoadmapWork> Work,
                                 IReadOnlyList<RoadmapIssue> Issues, string? Result);
public sealed record RoadmapPhase(string Id, string Title, string Status, DateOnly? CompletedOn, IReadOnlyList<RoadmapTask> Tasks);
public sealed record RoadmapDocument(int Version, DateTimeOffset? UpdatedAt, string Project, IReadOnlyList<RoadmapPhase> Phases);
public sealed record RoadmapLoadResult(RoadmapDocument? Roadmap, string? Error, IReadOnlyList<string> Warnings);

public sealed class RoadmapReader {
  public const string RelativePath = "docs/ROADMAP.json";
  public const long MaxBytes = 256 * 1024;
  public RoadmapReader(RepositorySelfInspectionOptions options, SecretRedactor redactor);
  public RoadmapLoadResult Read();                                        // resolves the root, then ReadFile
  public RoadmapLoadResult ReadFile(string repositoryRoot);               // reads <root>/docs/ROADMAP.json
  public static RoadmapLoadResult Parse(string json, SecretRedactor redactor); // pure; used by ReadFile and tests
}
```

**Fixed decisions:**
- Error codes (the only values of `Error`): `source_root_not_found`, `not_found`, `link_skipped`, `too_large`, `invalid_json`, `unsupported_version`, `read_failed`. With an error, `Roadmap` is null.
- File checks in order, before reading: `LocalPathGuard.IsReparsePoint(file)` or `LocalPathGuard.HasLinkedAncestor(root, file)` → `link_skipped`; missing → `not_found`; length > `MaxBytes` → `too_large`. Read the bytes, strip a UTF-8 BOM, decode UTF-8. `IOException`/`UnauthorizedAccessException` → `read_failed`.
- Parse with `JsonDocument` (`AllowTrailingCommas = true`, `CommentHandling = Skip`, `MaxDepth = 16`); read only named properties; no reflection binding. Root not an object → `invalid_json`. `version` must be the number `1`, else `unsupported_version`.
- Required: phase `id`, `title`; task `id`, `title`; step `title`; work `role`, `what`; issue `title`, `text`. An element missing a required string is skipped with warning `missing_field: <path>`. Missing arrays → empty. Missing `project` → `"Ryzhuk Assistant"`.
- Status: trimmed, lower-cased; not in the allowed set for its level → `unknown`, warning `unknown_status: <path>`. A missing task/phase status → `unknown` with the same warning.
- Dates: `updated_at` ISO-8601 → `DateTimeOffset`, `completed_on` `yyyy-MM-dd` → `DateOnly`; invalid → null + warning `invalid_date: <path>`.
- Caps: ≤ 20 phases, ≤ 50 tasks per phase, ≤ 30 steps / work / issues per task; excess dropped with warning `truncated: <path>`. Warnings capped at 50.
- String bounds after `Redact` → `StripInvisible`: `id` 40, `title` 160, `role` 60, `agent_type` 60, `project` 80, every other text 600. A string that is blank after sanitizing counts as missing.
- `<path>` in warnings is structural only, e.g. `phases[1].tasks[3].status` — never file text.

- [ ] **Step 1: Write failing tests** (`RoadmapReaderTests`; redactor from `SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"))`; temp dirs deleted in `Dispose`):
  - `Parse_MinimalValid_ReturnsDocument`: one phase, one task → no error, no warnings, values round-trip.
  - `Parse_UnknownStatus_IsUnknownWithWarning`: task status `"quasi"` → `"unknown"`, warning `unknown_status: phases[0].tasks[0].status`.
  - `Parse_StatusIsNormalized`: `" Done "` → `"done"`.
  - `Parse_TrailingCommaAndComment_Accepted`.
  - `Parse_TaskMissingTitle_SkippedWithWarning`.
  - `Parse_Version2_UnsupportedVersion`, `Parse_NotJson_InvalidJson`, `Parse_ArrayRoot_InvalidJson`.
  - `Parse_StringsSanitized`: title with U+202E and a GitHub-token-shaped string (use a pattern present in `secret-patterns.json`) → no U+202E, token absent; summary of 2,000 chars → length ≤ 600.
  - `Parse_HtmlIsKeptAsPlainText`: title `<img src=x onerror=alert(1)>` is returned unchanged as text (escaping is the page's job via `textContent`).
  - `Parse_Caps_TruncateWithWarning`: 60 tasks in one phase → 50 tasks, warning `truncated: phases[0].tasks`.
  - `Parse_InvalidDate_NullWithWarning`.
  - `ReadFile_Missing_NotFound`, `ReadFile_TooLarge_TooLarge` (write `MaxBytes + 1` bytes), `ReadFile_Bom_Accepted`.
  - `ReadFile_JunctionDocsFolder_LinkSkipped`: `docs` is a `mklink /J` junction; skip the test if `mklink` fails (as in `RepositorySelfInspectionTests`).
  - `Read_NoRepositoryRoot_SourceRootNotFound`: options with `ConfiguredSourceRoot = null`, `StartDirectory` = an empty temp dir, `MaxDiscoveryLevels = 0`.
  - `Read_ConfiguredRoot_ReadsFile`: temp root with `AGENTS.md`, `X.sln`, `docs/ROADMAP.json`.
  - `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings`: walk up from `AppContext.BaseDirectory` with `RepositoryRootLocator.Resolve(new RepositorySelfInspectionOptions())`; if no root is found, skip (`Skip.If`); else `ReadFile(root)` → no error, **zero warnings**. This test guards the real file that agents edit.
- [ ] **Step 2:** Run `-Stage build -NoRestore`. Expected: BUILD FAIL (types missing).
- [ ] **Step 3:** Implement. Move root resolution into `RepositoryRootLocator` with no behaviour change; `RepositorySelfInspectionService` calls it.
- [ ] **Step 4:** Run `-Stage build -NoRestore`, then `-Filter "FullyQualifiedName~Roadmap|FullyQualifiedName~RepositorySelfInspection"`. Expected: PASS; existing self-inspection tests still green.
- [ ] **Step 5:** Commit `feat(roadmap): safe reader for docs/ROADMAP.json and shared repo-root locator`.

## Task 4: Roadmap endpoint and "A che punto siamo" page section

**Files:** Create `Api/Endpoints/RoadmapEndpoints.cs`, `Api/RoadmapPanel.cs` (`internal static class RoadmapPanel { public const string Css; public const string SectionHtml; public const string Script; }`). Modify `DependencyInjection.cs` (`TryAddSingleton<RoadmapReader>()`), `AssistantApiHost.cs` (one `RoadmapEndpoints.Map(group)` next to the other `Map` calls), `DashboardEndpoints.cs`, `scripts/smoke-panel.ps1`, `scripts/smoke-panel.mjs`. Test `RoadmapEndpointTests.cs`.

**Interfaces:**
- Consumes: Task 3 `RoadmapReader.Read()`.
- Produces: `GET /v1/assistant/roadmap` → always 200 with
  ```csharp
  public sealed record RoadmapResponse(bool Available, string? Error, IReadOnlyList<string> Warnings, RoadmapDocument? Roadmap);
  ```
  serialized with `RyzhukJson.Options` (`available`, `error`, `warnings`, `roadmap.phases[].tasks[].steps[]`, `completed_on` as `"yyyy-MM-dd"`). Read the file on every request (no cache).

**Page** — design: the approved preview v2 (`C:\Users\volob\.claude\jobs\90dceac1\tmp\preview\attivita-agenti.html`; read it, reuse its CSS classes and structure; drop its banner and hard-coded data; map its colours to the existing dashboard tokens `--bg --panel --line --text --muted --accent --ok --warn --bad`).
- New `<section id="roadmap">` placed **first** in the page body after the token/connect area, nav link `<a href="#roadmap">A che punto siamo</a>` first in the nav. Loaded right after the owner connects with the token, using the existing `api()` helper; reloaded by a small "Ricarica" button.
- Header: `h2` "A che punto siamo", `project` as title, "Aggiornato il <date>" (`toLocaleString("it-IT")`, or "data sconosciuta"). Count line: phases with status (`completata` / `in corso` / `da fare`) and task counts per status.
- **Adesso:** one card per task with status `in_progress`; if none, per task with status `paused`; if none, the text "Nessun task in corso in questo momento.". Card: title + chip, `now` (fallback `summary`), steps bar (one segment per step: done → green, in_progress → accent, todo → line colour) with `aria-label` "N passi fatti su M".
- **Roadmap:** per phase a heading "<title>" + "completata il dd/mm/yyyy" / "in corso" / "da fare"; an `ol.road` of tasks, each a `<details>` (open by default for `in_progress`/`paused`) with summary = id, title, chip, summary line; body blocks shown only when non-empty: "Passi" (✓ done / ▶ in corso / ○ da fare, title in bold + note), "Chi ci ha lavorato" (role → what), "Imprevisti" (yellow notes: **title:** text), "Risultato".
- Chip labels: done "fatto", in_progress "in corso", paused "in pausa", blocked "bloccato", next "prossimo", todo "da fare", unknown "sconosciuto".
- `available:false` → one `role="status"` line, Italian: `source_root_not_found` "Non trovo la cartella del progetto. Avvia l'assistente dal repository oppure imposta RYZHUK_ASSISTANT_SOURCE_ROOT."; `not_found` "Il file della roadmap (docs/ROADMAP.json) non esiste ancora."; `too_large` "Il file della roadmap è troppo grande (massimo 256 KB)."; `invalid_json` / `unsupported_version` "Il file della roadmap non è leggibile: va corretto."; `link_skipped` "Il file della roadmap è un collegamento: per sicurezza non viene letto."; `read_failed` "Non riesco a leggere il file della roadmap.". Non-empty `warnings` → a muted line "Alcune voci della roadmap non sono complete (N avvisi)."
- Every dynamic value via `textContent` / `document.createElement`; no `innerHTML` with data. No horizontal page scroll at 1366px and 390px.

- [ ] **Step 1: Write failing tests.**
  - `RoadmapEndpointTests` (host built like `SelfInspectionEndpointTests`: `AssistantApiHost.Build(args: [], dataRootOverride: temp, portOverride: 0, configureServices: s => s.AddSingleton(new RepositorySelfInspectionOptions { ConfiguredSourceRoot = tempRoot }))`, then `StartAsync`, `OwnerTokenStore.EnsureToken()`):
    - `Roadmap_WithoutToken_401`.
    - `Roadmap_ValidFile_AvailableWithPhases`: JSON has `"available":true`, `"phases"`, `"completed_on":"2026-10-13"`.
    - `Roadmap_MissingFile_NotFoundError`: `"available":false`, `"error":"not_found"`.
    - `Roadmap_ResponseHasNoAbsolutePaths`: body matches neither `[A-Za-z]:\\` nor `\\\\`.
  - Smoke (`smoke-panel.ps1` creates a temp source root with `AGENTS.md`, `Smoke.sln`, `docs/ROADMAP.json` fixture and sets `RYZHUK_ASSISTANT_SOURCE_ROOT` to it in the same command as the host start, along with the other temp env vars). Fixture: 2 phases; one `in_progress` task with 3 steps, 1 work entry, 1 issue; one task with status `"quasi"`; one task title `<img src=x onerror=alert(1)>`. `smoke-panel.mjs`, at 1366 and 390: connect; `#roadmap` shows both phase titles; the "Adesso" card exists; a chip with text "sconosciuto" exists; no `<img>` inside `#roadmap`; `document.documentElement.scrollWidth <= innerWidth`; no console errors.
- [ ] **Step 2:** Run the filter `FullyQualifiedName~RoadmapEndpoint` and the smoke. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Filter PASS; smoke prints PASS; full gate `BUILD PASS … 0 warnings`, `TEST PASS`.
- [ ] **Step 5:** Commit `feat(roadmap): owner roadmap endpoint and "A che punto siamo" section`.

**After review approval, the coordinator starts a temp-data host from the worktree** (all four temp env vars, `RYZHUK_ASSISTANT_SOURCE_ROOT` unset so the real `docs/ROADMAP.json` of the worktree is read) and gives the owner the URL.

## Task 5: Process rules — agents keep the roadmap up to date (coordinator, docs only)

**Files:** Modify `.claude/agents/docs-sync.md`, `.claude/skills/ryzhuk-task/SKILL.md`, `AGENTS.md`, `docs/DEVELOPMENT-PROTOCOL.md`. Reviewer: `code-reviewer`.

- `AGENTS.md`: one rule, in the section on closing work: "`docs/ROADMAP.json` is the owner's roadmap (Italian, plain language). Whoever closes a step or a task updates it in the same branch: status, steps, `work` (role → what was done), `issues` for every unplanned deviation (1–2 sentences: what happened, how it was handled), `result`. Schema: spec §13.1. It must parse with zero warnings (`RepositoryRoadmapFileTests`)."
- `docs-sync.md`: add `docs/ROADMAP.json` to the files it owns, with the editing rules: Italian, short, no jargon, no secrets/paths/tokens, never delete history (a finished task keeps its `work`/`issues`), keep JSON valid (check with `node -e "JSON.parse(require('fs').readFileSync('docs/ROADMAP.json','utf8'))"`), and the evidence it needs in the brief (task id, step, who did what, deviations, result).
- `ryzhuk-task/SKILL.md`: in "4. Close", the docs-sync brief must include roadmap evidence (step closed, roles and what each did, deviations from the plan, result); also after each reviewed step of a multi-step task, not only at the end.
- `DEVELOPMENT-PROTOCOL.md`: one line citing the AGENTS.md rule (no duplication).
- [ ] Commit `docs(process): agents keep docs/ROADMAP.json up to date at every closed step`.

## Task 6: Transcript line parser (reduced, pure)

**Files:** Create `AgentActivity/TranscriptLineParser.cs`, `AgentActivity/ActivityPaths.cs`, `AgentActivity/TaskBranch.cs`. Test `TranscriptLineParserTests.cs`, `TranscriptFixtures.cs`.

**Interfaces:**
- Consumes: Task 1 `UntrustedText`; Task 2 records (`TranscriptBatch`, `ApiCallRecord`, `ActionRecord`, `SessionObservation`, `RunObservation`, `IngestIssue`, `TokenUsage`, enums); `SecretRedactor`.
- Produces:
```csharp
public sealed record SubagentMeta(string? AgentType, string? Description, string? ToolUseId, bool StoppedByUser);
public sealed record TranscriptFileContext(string SessionId, string RunId, string ProjectLabel, SubagentMeta? Meta);
public static class TranscriptLineParser {
  public static IReadOnlyList<string> KnownClientVersionPrefixes { get; }   // ["2.1."]
  public static SubagentMeta? ParseMeta(string json);                      // null on invalid JSON; reads agentType, description, toolUseId, stoppedByUser
  public static TranscriptBatch ParseLines(TranscriptFileContext context, IEnumerable<string> lines, SecretRedactor redactor);
}
public static class ActivityPaths {
  public const string OutsideRepo = "(fuori dal repo)";
  public static string? ToRepoRelative(string? absolutePath, string? cwd);
}
public static class TaskBranch {
  public static string? ToTaskId(string? gitBranch);   // ^task/([0-9]{3}[a-z]?)(?:-|$) (ordinal, case-sensitive) → "TASK-" + group 1; else null
}
```

**Mapping rules** (formats verified on real transcripts, client 2.1.287):
- Run id: `main:<sessionId>` for the main file, `<agentId>` for `subagents/agent-<agentId>.jsonl`. `AgentType` = `"main"`, or `meta.AgentType ?? "unknown"`. `Description` = `meta.Description` sanitized (`Redact` → `StripInvisible` → `Bound(…, 200)`), null for main.
- `SessionObservation` / `RunObservation`: min/max `timestamp`, last non-null `gitBranch`, `version`, `message.model`. `Outcome` = `StoppedByUser` when `meta.StoppedByUser`, else `Unknown` (the collector finalises it). `ParentToolUseId` = `meta.ToolUseId`. `gitBranch` is stored bounded to 200 chars after `StripInvisible`.
- `type == "assistant"` lines → one `ApiCallRecord` per `message.id`; usage: `input_tokens` → Input, `output_tokens` → Output, `cache_read_input_tokens` → CacheRead, `cache_creation.ephemeral_5m_input_tokens` / `ephemeral_1h_input_tokens` → CacheWrite5m / CacheWrite1h (if `cache_creation` is absent, all of `cache_creation_input_tokens` → 5m), `output_tokens_details.thinking_tokens` → Thinking (informational only, ruling R5); absent → null; same id repeated in a batch → per-field max.
- `tool_use` blocks → `ActionRecord` **only** for: `Edit`, `MultiEdit` → `FileEdit` (target `input.file_path`); `NotebookEdit` → `FileEdit` (`input.notebook_path`); `Write` → `FileCreate` (`input.file_path`); `Agent`/`Task` → `AgentSpawn` (target `input.subagent_type`, bounded 60). Every other tool is ignored: no record at all, and its `input` is never read (so command text and descriptions are never touched). `ResultUpdates` is always empty. Paths via `ActivityPaths.ToRepoRelative(path, line.cwd)`.
- `ToRepoRelative`: null or not rooted → null; under `cwd` → relative with `/`; then strip a leading `.claude/worktrees/<name>/`; otherwise `OutsideRepo`; case-insensitive on Windows.
- Issues (`Source = "transcript"`): non-object line or malformed known field → `UnparsedLine` (counted, keyed by version); first line whose `version` matches no known prefix → one `UnknownVersion` issue per batch, parsing continues.

- [ ] **Step 1: Write failing tests.** `TranscriptFixtures`: `AssistantLine(id, model, usage, cwd, gitBranch, params toolUses)`, `MetaJson(agentType, description, toolUseId, stoppedByUser)`. Tests:
  - `SameMessageIdRepeatedPerBlock_CountsOnce`, `CacheCreationSplit_5mAnd1h`, `AbsentUsageField_IsNullNotZero`.
  - `Meta_StoppedByUser_SetsOutcome`, `Meta_ToolUseId_BecomesParentToolUseId`, `Meta_Description_SanitizedAndBounded` (U+202E + 500 chars + secret → clean, ≤ 200).
  - `Edit_And_Write_BecomeFileActions`, `AgentTool_BecomesSpawnWithSubagentType`.
  - `BashTool_ProducesNoRecord_AndCommandNeverStored`: a `Bash` tool_use with command `echo SENTINEL_CMD_7f3a` and description `SENTINEL_DESC_22aa` → no action; neither sentinel appears in any field of the batch (serialize the batch with `RyzhukJson.Options` and search).
  - `PathOutsideCwd_IsFuoriDalRepo`, `WorktreePrefixStripped` (cwd `C:\r`, path `C:\r\.claude\worktrees\t1\src\A.cs` → `src/A.cs`).
  - `TaskBranch_Maps` (theory): `task/006-agent-activity` → `TASK-006`; `task/003b-self-inspection` → `TASK-003b`; `task/006` → `TASK-006`; `task/p0-panel-smoke-fixes`, `main`, `docs/agent-activity-spec`, `task/0061-x`, `Task/006-x`, `""`, null → null.
  - `UnknownVersion_RecordsIssueAndStillParses`, `GarbageLine_CountsUnparsed`.
- [ ] **Step 2:** `-Stage build -NoRestore` → BUILD FAIL.
- [ ] **Step 3:** Implement with `JsonDocument` per line; read only named properties.
- [ ] **Step 4:** `-Filter "FullyQualifiedName~TranscriptLineParser"` → PASS.
- [ ] **Step 5:** Commit `feat(agent-activity): reduced pure transcript parser and task-branch mapping`.

## Task 7: SQLite store (reduced) with per-task query

**Files:** Create `AgentActivity/IAgentActivityStore.cs`, `AgentActivity/SqliteAgentActivityStore.cs`. Test `SqliteAgentActivityStoreTests.cs`.

**Interfaces — Consumes** Tasks 2 and 6. **Produces:**
```csharp
public sealed record ScannedFileState(string RelativePath, long Length, DateTimeOffset LastWriteUtc, long Offset);
public sealed record TokenTotals(long? Input, long? Output, long? CacheWrite, long? CacheRead);
public sealed record CostTotal(decimal? EstimatedUsd, int CallsWithoutPrice, string? PriceListVersion);
public sealed record RunItem(string Id, string? ParentRunId, string AgentType, string? Description, string? Model,
                             DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, long? DurationMs, RunOutcome Outcome,
                             int FilesChanged, TokenTotals Tokens, CostTotal Cost);
public sealed record TaskActivity(string? TaskId, int RunCount, DateTimeOffset? FirstAt, DateTimeOffset? LastAt,
                                  TokenTotals Tokens, CostTotal Cost, IReadOnlyList<RunItem> Runs);   // TaskId null = "non collegato"
public sealed record AgentTypeTotal(string AgentType, int Runs, TokenTotals Tokens, CostTotal Cost, long? AvgDurationMs, int StoppedByUser);
public sealed record SourceStatus(ScanStatus? LastScan, string PriceListVersion, DateOnly PriceListValidFrom, string? PriceListError,
                                  IReadOnlyList<IngestIssue> RecentIssues);
public sealed record TaskActivityReport(IReadOnlyList<TaskActivity> Tasks, IReadOnlyList<AgentTypeTotal> ByAgentType,
                                        TokenTotals Tokens, CostTotal Cost, SourceStatus Sources);
public interface IAgentActivityStore {
  ScannedFileState? GetFileState(string relativePath);
  void ApplyBatch(TranscriptBatch batch, ScannedFileState newState, AgentPriceList prices);   // one transaction
  void RecordIssues(IReadOnlyList<IngestIssue> issues, DateTimeOffset at);
  void LinkParentRuns();
  int ApplyRetention(DateTimeOffset cutoff);
  int RecalculateCosts(AgentPriceList prices);
  void SaveScanStatus(ScanStatus status);
  ScanStatus? GetLastScanStatus();
  TaskActivityReport GetTaskActivity(AgentPriceList prices, string? priceListError);
}
public sealed class SqliteAgentActivityStore : IAgentActivityStore { public SqliteAgentActivityStore(string databasePath); }
```

**Schema v1** (lazy, `PRAGMA user_version` 0 → create + set 1; > 1 → `InvalidOperationException("agent-activity.db schema newer than this build")`; `journal_mode=WAL`; ISO-8601 UTC text timestamps):
- `sessions(id PK, project_label, git_branch, task_id, client_version, started_at, ended_at)` — `task_id = TaskBranch.ToTaskId(git_branch)`, recomputed on every upsert.
- `agent_runs(id PK, session_id, parent_run_id, parent_tool_use_id, agent_type, description, model, started_at, ended_at, outcome)`
- `api_calls(message_id PK, run_id, model, at, input_tokens, output_tokens, cache_write_5m_tokens, cache_write_1h_tokens, cache_read_tokens, thinking_tokens, cost_micro_usd, cost_source, price_list_version)`
- `run_files(run_id, target, PRIMARY KEY(run_id, target))` — only `FileEdit`/`FileCreate` targets that are not `OutsideRepo`/null.
- `spawn_links(tool_use_id PK, run_id)` — from `AgentSpawn` actions.
- `ingest_issues(day, source, client_version, kind, count, PRIMARY KEY(day, source, client_version, kind))` (`client_version` `''` when null); `scanned_files(relative_path PK, length, last_write_utc, offset)`; `scan_status(id INTEGER PK CHECK(id=1), json)`.
- Indexes: `api_calls(run_id)`, `agent_runs(session_id)`, `sessions(task_id)`.

**Write rules:** idempotent upserts; `api_calls` token columns take the max of old and new (Review Focus 5) and cost is recomputed from the merged usage; `sessions`/`agent_runs`: `started_at` MIN, `ended_at` MAX, non-null wins elsewhere (last non-null `git_branch` wins); `outcome` `stopped_by_user` is sticky, else the new value wins. `LinkParentRuns`: `parent_run_id = (SELECT run_id FROM spawn_links WHERE tool_use_id = agent_runs.parent_tool_use_id)`, NULL when no match. `ApplyRetention`: deletes sessions with `ended_at < cutoff` and their runs, calls, run_files, spawn_links; issues older than cutoff; keeps `scanned_files`. `RecalculateCosts`: ruling R2. Enum text read back from SQLite maps through a tolerant switch (unknown text → `RunOutcome.Unknown` / `CostSource.Unknown`), never `JsonSerializer` (parked P2).

**Query rules (`GetTaskActivity`):** runs inherit their session's `task_id`. Groups ordered by `LastAt` desc, at most 100 (the `null` group included); per group the 50 newest runs by `StartedAt` (`RunCount` is the full count). `DurationMs` = `ended_at - started_at` when both known. `FilesChanged` = rows in `run_files`. `CostTotal.EstimatedUsd` = sum of known costs (micro-USD / 10⁶), null when every call is unpriced; `CallsWithoutPrice` counts NULL-cost calls; `PriceListVersion` = current list version. `ByAgentType` over all runs. `RecentIssues` = last 7 days, summed by kind and version.

- [ ] **Step 1: Write failing tests** (temp db per test):
  - `Schema_FreshDb_SetsUserVersion1`, `Schema_NewerVersion_Throws`.
  - `ApplyBatch_Twice_SameCounts`.
  - `SameMessageAcrossBatches_TakesMaxTokens` (output 10 then 25 → 25, one row).
  - `UnpricedModel_CostNull_CountedWithoutPrice`, `RecalculateCosts_UpdatesVersionAndCost`.
  - `LinkParentRuns_MatchesSpawn`, `LinkParentRuns_NoMatch_LeavesNull`.
  - `TaskActivity_GroupsByBranchTaskId`: sessions on `task/006-a` and `task/003b-b` and `main` → groups `TASK-006`, `TASK-003b`, null.
  - `TaskActivity_FilesChanged_ExcludesOutsideRepo`.
  - `TaskActivity_CapsRunsPerGroupAt50_RunCountIsFull`.
  - `Retention_DeletesOldSessionsKeepsFileState`.
  - `UnknownOutcomeText_ReadsAsUnknown` (write `'weird'` with raw SQL, query does not throw).
- [ ] **Step 2:** build FAIL. **Step 3:** implement, all SQL parameterized, connections via `SqliteConnectionFactory.Open(...)`. **Step 4:** `-Filter "FullyQualifiedName~SqliteAgentActivityStore"` PASS.
- [ ] **Step 5:** Commit `feat(agent-activity): reduced sqlite store grouped by task`.

## Task 8: Transcript collector, options, scan coordinator

**Files:** Create `AgentActivity/AgentActivityOptions.cs`, `AgentActivity/TranscriptActivityCollector.cs`, `AgentActivity/AgentActivityScanCoordinator.cs`. Test `TranscriptActivityCollectorTests.cs`.

**Interfaces — Consumes** Tasks 1, 2, 6, 7. **Produces:**
```csharp
public sealed class AgentActivityOptions {
  public const string ProjectsDirEnvVar = "RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR";
  public string? ProjectsRoot { get; init; }             // null → scan Failed "radice transcript non valida o assente"
  public string ProjectFilter { get; init; } = "Ryzhuk-Assistant";
  public long MaxFileBytes { get; init; } = 64L * 1024 * 1024;
  public int MaxLineBytes { get; init; } = 1024 * 1024;
  public int MaxFiles { get; init; } = 5000;
  public TimeSpan ScanTimeout { get; init; } = TimeSpan.FromSeconds(30);
  public TimeSpan RunningThreshold { get; init; } = TimeSpan.FromMinutes(5);
  public int RetentionDays { get; init; } = 180;
  public required string DatabasePath { get; init; }     // <data root>/agent-activity.db
  public required string PriceListPath { get; init; }    // <data root>/agent-pricing.json
  public static AgentActivityOptions FromEnvironment(AssistantDataPaths paths);
}
public sealed class TranscriptActivityCollector {
  public TranscriptActivityCollector(AgentActivityOptions options, IAgentActivityStore store, SecretRedactor redactor, TimeProvider? time = null);
  public Task<ScanStatus> ScanAsync(CancellationToken ct);
}
public sealed class AgentActivityScanCoordinator {
  public AgentActivityScanCoordinator(TranscriptActivityCollector collector, IAgentActivityStore store);
  public ScanStatus Current { get; }                         // last persisted status, or Idle
  public ScanStatus StartOrGetRunning();                     // starts a background scan if none; returns Running
  public Task<ScanStatus> RunNowAsync(CancellationToken ct); // joins a scan already in flight
}
```

**Scan algorithm (fixed):**
1. Direct child dirs of `ProjectsRoot` whose name contains `ProjectFilter` (ordinal ignore-case); reparse-point dirs skipped → `LinkSkipped`.
2. In each: top-level `*.jsonl` (main) and `<sessionId>/subagents/agent-*.jsonl` with `agent-<id>.meta.json` alongside (≤ 64 KiB, `ParseMeta`). No other recursion.
3. Files that are reparse points or have `LocalPathGuard.HasLinkedAncestor(ProjectsRoot, file)` → skipped, `LinkSkipped`. Over `MaxFileBytes` → `FileTooLarge`. At `MaxFiles` stop; status `Partial` with a message.
4. Incremental read: stored `length < offset`, or same length with different mtime → reread from 0, else resume at offset. Open with `FileShare.ReadWrite | FileShare.Delete`, 64 KiB chunks; a line over `MaxLineBytes` → discarded through the next `\n`, `LineTooLong`; **trailing bytes without `\n` are not consumed** (Review Focus 4); new offset = byte after the last `\n`; UTF-8 per line.
5. Run outcome `Unknown` → `Running` if the file's `LastWriteUtc > now - RunningThreshold`, else `Completed`.
6. `store.ApplyBatch` per file (one transaction per file). Check `ct` and the deadline (`TimeProvider`) between files; expiry → `Partial`.
7. After the loop: `LinkParentRuns()`, `ApplyRetention(now - RetentionDays)`, `RecalculateCosts(prices)` (R2), `RecordIssues`, `SaveScanStatus`. `ProjectLabel` = project folder name through `UntrustedText`. Prices from `AgentPriceList.Load(PriceListPath, out _)` at scan start.

`FromEnvironment`: `RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR` set → must pass `Path.IsPathFullyQualified`, contain no `..` segment, and pass `LocalPathGuard.TryGetLocalFullPath` (parked P1); otherwise `ProjectsRoot = null` (never the default). Unset → `%USERPROFILE%\.claude\projects`. Retention outside 1–3650 → 180. Filter blank → default.

- [ ] **Step 1: Write failing tests** (temp `ProjectsRoot`, temp db, fixtures from Task 6): `Scan_MainAndSubagent_LinksParent`, `Scan_Twice_IsIdempotent`, `Scan_PartialTrailingLine_NotConsumedThenReadWhole`, `Scan_FileGrew_ResumesFromOffset`, `Scan_FileTruncated_RereadsFromStart`, `Scan_OversizedFile_SkippedWithIssue` (`MaxFileBytes = 1024`), `Scan_OverlongLine_SkippedRestParsed` (`MaxLineBytes = 512`), `Scan_JunctionProjectFolder_Skipped` and `Scan_JunctionAncestorOfFile_Skipped` (`mklink /J`, skip if unavailable), `Scan_NonMatchingFolder_Ignored`, `Scan_MaxFiles_Partial`, `Scan_Timeout_Partial` (fake `TimeProvider`), `Scan_InvalidRoot_Failed`, `Scan_RecentFile_Running_OldFile_Completed`, `Scan_TaskBranch_GroupedInReport` (`gitBranch` `task/006-x` → report has `TASK-006`), `Db_ContainsNoFixtureSecrets` (fixture has prompt `SENTINEL_PROMPT_91c2`, assistant text `SENTINEL_REPLY_5d0e`, Bash command `SENTINEL_CMD_7f3a` and description `SENTINEL_DESC_22aa`, Write content `SENTINEL_CONTENT_e44b`, tool output `SENTINEL_STDOUT_0b9d`; after scan + WAL checkpoint, raw bytes of `agent-activity.db` and `-wal` contain none), `Coordinator_SecondStartWhileRunning_ReturnsRunning`, `Options_UncProjectsDir_NullRoot`, `Options_RelativeOrDotDotProjectsDir_NullRoot`, `Options_RetentionOutOfRange_Default`.
- [ ] **Step 2:** build FAIL. **Step 3:** implement. **Step 4:** `-Filter "FullyQualifiedName~TranscriptActivityCollector"` PASS.
- [ ] **Step 5:** Commit `feat(agent-activity): bounded incremental transcript collector`.

## Task 9: DI and agent-activity API

**Files:** Modify `DependencyInjection.cs`, `AssistantApiHost.cs`. Create `Api/Endpoints/AgentActivityEndpoints.cs`. Test `AgentActivityEndpointTests.cs`.

| Route (under `/v1/assistant`) | OK |
|---|---|
| `GET agent-activity/tasks` | 200 `TaskActivityReport` (prices: `AgentPriceList.Load(options.PriceListPath, out error)` per request) |
| `GET agent-activity/scan` | 200 `ScanStatus` (`Current`) |
| `POST agent-activity/scan` | 202 `ScanStatus` (`StartOrGetRunning()`) |

DI in `AddAssistantCore`: `TryAddSingleton(sp => AgentActivityOptions.FromEnvironment(sp.GetRequiredService<AssistantDataPaths>()))`; `AddSingleton<IAgentActivityStore>(sp => new SqliteAgentActivityStore(opts.DatabasePath))`; `AddSingleton<TranscriptActivityCollector>()`; `AddSingleton<AgentActivityScanCoordinator>()`. Nothing scans at startup.

- [ ] **Step 1: Write failing tests** (host as in Task 4, with `s.AddSingleton(new AgentActivityOptions { ProjectsRoot = tempProjects, DatabasePath = …, PriceListPath = … })`): `AllRoutes_WithoutToken_401` (theory, 3 routes); `Scan_ThenTasks_ShowsTaskGroupCostAndPriceVersion` (POST scan, poll `GET scan` ≤ 10 s until not `running`, then `tasks` has `"task_id":"TASK-006"`, `estimated_usd`, `price_list_version`); `Responses_ContainNoAbsolutePaths`; `Enums_AreSnakeCaseStrings` (`"stopped_by_user"` appears).
- [ ] **Step 2–4:** build FAIL → implement → `-Filter "FullyQualifiedName~AgentActivityEndpoint"` PASS.
- [ ] **Step 5:** Commit `feat(agent-activity): owner-authenticated per-task API`.

## Task 10: Agents and costs on the page

**Files:** Modify `Api/RoadmapPanel.cs`, `scripts/smoke-panel.ps1`, `scripts/smoke-panel.mjs`.

- Each roadmap task `<details>` gets a block **"Agenti al lavoro"** (automatic) filled from `GET agent-activity/tasks`, matched by exact `task_id` (case-sensitive) = roadmap task `id`. Rows: agent label, description (or "sessione principale" for `main`), "il <data> alle <ora>", duration ("<n> min" / "sconosciuta"), outcome label, "<n> file modificati". Subagents indented under their parent when `parent_run_id` is in the same list. Nothing found → the block is omitted.
- After the roadmap: a card **"Agenti non collegati a un task"** for the `null` group (collapsed `<details>`), and a button **"Aggiorna elenco agenti"** → `POST agent-activity/scan`, then poll `GET agent-activity/scan` every 1 s until not `running` (stop after 60 s with a message), then reload; status line `role="status"` with "Ultimo aggiornamento: …" or the failure message.
- At the bottom, **"Costi e consumi"** (secondary, collapsed `<details>`): total estimated cost ("circa $X,XX", "sconosciuto" when null, "parziale: N chiamate senza prezzo" when > 0), "listino del <valid_from> (versione <version>)"; table per task (task, agenti, token totali, costo); table per agent type (agente, volte, durata media, costo, fermato da te). Tables inside an `overflow-x:auto` wrapper.
- Labels: `main` "Coordinatore", `dotnet-implementer` "Implementatore", `code-reviewer` "Revisore del codice", `security-reviewer` "Revisore di sicurezza", `docs-sync` "Aggiornatore documenti", `repo-scout` / `Explore` "Esploratore", `test-fixer` "Correttore test", `general-purpose` "Agente generico", `Plan` "Pianificatore", anything else shown as is. Outcomes: `completed` "completato", `stopped_by_user` "fermato da te", `running` "in corso", `error` "errore", `unknown` "sconosciuto".
- [ ] **Step 1:** Extend the smoke (failing first): the `.ps1` also writes a fixture transcript into a temp `RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR` (main + 1 subagent, `gitBranch` `task/006-smoke`, model `claude-opus-5-5`, subagent description `<img src=x onerror=alert(1)>`); the roadmap fixture has a task with id `TASK-006`. At 1366 and 390: connect, click "Aggiorna elenco agenti", wait until the `TASK-006` "Agenti al lavoro" block has 2 rows; "Costi e consumi" shows a value that is not "sconosciuto"; no `<img>` inside `#roadmap`; no horizontal scroll; no console errors.
- [ ] **Step 2:** smoke FAIL. **Step 3:** implement. **Step 4:** smoke PASS; full gate PASS.
- [ ] **Step 5:** Commit `feat(agent-activity): agents per task and secondary costs on the roadmap page`.

## Task 11: Acceptance, reviews, docs, merge (coordinator)

- [ ] Acceptance run: copy (read-only) the real `~/.claude/projects/*Ryzhuk-Assistant*` folders into a temp dir; start a temp-data host from the worktree with the four temp env vars (`RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR` = the copy); open the page; click "Aggiorna elenco agenti"; check that TASK-006 shows its real agents and costs; check the db holds no prompt text (grep the db for a known prompt phrase from the copy). Stop the host.
- [ ] Final whole-branch reviews: `security-reviewer` (opus) and the final code review on the most capable model; one fix dispatch, one scoped re-review.
- [ ] `docs-sync`: `NEXT.md` (TASK-006 done, next task unchanged TASK-003c), `docs/AI-HANDOFF.md`, `CHANGELOG-DECISIONS.md` (new DEC: owner roadmap file kept by agents), `docs/PROJECT_STATUS.md`, `docs/ROADMAP.json` (TASK-006 done with work/issues/result), `docs/DOCUMENTATION_INDEX.md`.
- [ ] Merge `--no-ff` into local `main`, full gate on `main`, remove the worktree. No push.


<!-- END ORIGINAL: docs/superpowers/plans/2026-10-13-agent-activity-r2.md -->


---

<!-- BEGIN ORIGINAL: docs/superpowers/plans/2026-10-14-approved-coding-agent-tasks.md -->

# Approved Coding-Agent Tasks (TASK-003c) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The owner submits a coding prompt for the Assistant's own repo. After an owner approval, headless `claude.exe -p --restricted` runs in an isolated clone. The result lands in quarantine as a patch. A second, hash-bound approval only copies the patch and shows an import command; nothing is ever applied automatically.

**Architecture:** A small dedicated pipeline (`CodingAgents/Tasks/`) instead of the mission executor/reviewer loop. Existing security primitives are hardened first: strict hash approvals, bounded stdin and a mandatory Job Object, an emergency-stop event, and clone-at-SHA. Then come the store and state machine, the CLI invocation builder, collection through an assistant-owned `trusted.git`, host tripwires, a single background worker, and finally the endpoints and panel. No Docker dependency.

**Tech Stack:** .NET 10 / C#, ASP.NET Core minimal APIs, Microsoft.Data.Sqlite, xUnit, host `git`.

**Spec:** `docs/superpowers/specs/2026-10-13-approved-coding-agent-tasks-design.md` (revision 1, owner-approved 2026-10-14). Section refs below (§n) point there.

## Global Constraints

- Code, identifiers, comments and commits are in English; panel and user-facing labels are in Italian (spec §6 tables are verbatim copy).
- Processes run only via `SafeProcessRunner` with argument arrays: never `cmd.exe`, never a shell string. Untrusted paths go through `PathScope`/`LocalPathGuard`; persisted text goes through `SecretRedactor`.
- Every route is behind the owner bearer. Mutating `/coding-tasks*` routes also require origin `OwnerCommand` (403 otherwise).
- Tests NEVER launch the real `claude.exe` or Docker and never touch `%LOCALAPPDATA%\RyzhukAssistant`. Use `FakeCodingAgentProcessExecutor`, temp dirs and temp git repos.
- Limits (§5): prompt 1–20 000 chars; timeout default 10 min, max 15 min; stdout parsed ≤ 100 000 chars (tail); `--max-turns 40`; `--max-budget-usd 2` (optional); patch ≤ 2 MB and ≤ 200 files; 1 running task, queue ≤ 5; approval TTL 24 h; result excerpt ≤ 4 000 redacted chars; scan ≤ 20 000 entries and ≤ 30 s; Job memory ≤ 4 GB, ≤ 64 active processes.
- `AllowBuildTest` defaults to `false`, is part of the hashed payload, and when true adds ONLY `Bash(dotnet build --no-restore)` and `Bash(dotnet test --no-build)` (owner decision 2026-10-14).
- Never `--dangerously-skip-permissions`, `bypassPermissions`, `--bare` or `--setting-sources`; `--restricted` is mandatory.
- v1 is patch-only: no bundle, no commit-tree, no `git apply/am/merge/push` executed by the Assistant.
- Enums in new DTOs serialize as snake_case strings (`JsonStringEnumMemberName`), not numbers.
- Iteration gate: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~<Class>"`. Run the full gate (`scripts/verify.ps1`) once at the end of each task. Panel changes also need `scripts/smoke-panel.ps1`.
- Implementers do not commit: each task ends with "Report; leave uncommitted". The coordinator commits after review.

## Review Focus

1. Approve arrives after `main` moved while the panel still holds the old hash: expected 409 and no run. Pinned in Task 2 (`Approve_StrictKind_ClientEchoOfStoredHash_WhenFreshDiffers_Returns409`).
2. The owner presses Stop or emergency stop while Claude is mid-run, including the panel's `/stop`: expected that the process tree dies within seconds and the task becomes `Cancelled`. Pinned in Tasks 4 and 10.
3. Host restarts with a task `Queued` or `Running`: expected that nothing resumes by itself and the task is `Failed/host_restarted`. Pinned in Task 10.
4. Claude Code updates itself, or the exe is swapped between runs: expected `cli_binary_untrusted` and no launch. Pinned in Task 7.
5. A prompt or result containing HTML/script, or a patch with secrets: expected to be shown as text, redacted and flagged. Pinned in Tasks 8 and 11.

## Review Cadence (owner decision 2026-10-14)

- Per task: `code-reviewer` (sonnet). Security-sensitive tasks are marked in their titles; for those, the reviewer also checks the matching Security review checklist items below.
- `security-reviewer` (opus) runs exactly twice:
  - **Security checkpoint A**, after Task 5: Tasks 1–5, the security foundations.
  - **Security checkpoint B**, after Task 12: the whole branch, before merge.
- Reviewers receive the Security review checklist instead of re-exploring the repo.
- In every security-sensitive task, Step 1 writes that task's spec §8 tests. They must fail before any implementation starts.

---

### Task 1: Self-inspection follow-ups L1–L3 (security-sensitive: yes, reparse handling)

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/CodingAgents/RepositorySelfInspection.cs` (gitdir 606, commondir 633, FindInPackedRefs 662-699, ReadSmallText 706, ReadSafe 265-290, FindTargetFramework 446-470)
- Modify: `docs/AI-CODING-AGENT-INTEGRATION.md` (self-inspection section: mapped-drive note)
- Test: `tests/Ryzhuk.Assistant.Tests/RepositorySelfInspectionTests.cs`

**Interfaces:** Consumes `LocalPathGuard.IsReparsePoint(string)` (`Safety/LocalPathGuard.cs:47-55`, which returns true on missing paths and errors). Produces no new public API.

- [ ] **Step 1 (security tests first, Appendix L1–L3): Write failing tests**
  - `PackedRefs_SingleOversizedLine_RejectedWithoutBufferingWholeLine`: write `packed-refs` as one line of `MaxPackedRefsChars + 10` chars, with no newline; assert the ref is unresolved (null/unknown status) and no exception is thrown.
  - `PackedRefs_GrowsAfterLengthCheck_StillCapped`: a file whose content is `cap+1` chars is rejected (test the internal `ReadBounded(path, cap)` helper directly).
  - `GitDir_JunctionInsteadOfDirectory_NotFollowed` (skip on non-Windows): `.git` is a junction to a temp repo; assert the report says the git dir is rejected/unknown.
  - `ReadSafe_SmallFile_BufferSizedToLength`: an internal `ComputeReadBufferSize(long length, int max)` returns `min(length, max) + 1` for (10, 1 MiB) = 11 and (2 MiB, 1 MiB) = 1 MiB + 1.
  - `TargetFramework_DirectoryBuildPropsReadOncePerRun`: with 3 projects and a counting file reader seam, `Directory.Build.props` is read once.
- [ ] **Step 2: Run** `… -Filter "FullyQualifiedName~RepositorySelfInspectionTests"`. Expected: the new tests FAIL.
- [ ] **Step 3: Implement**
  - L1: call `IsReparsePoint(path)` BEFORE `File.Exists`/`Directory.Exists` at 606, 633, 664 and 706.
  - L2: `internal static string? ReadBounded(string path, int capChars)` reads into a `char[capChars + 1]` buffer and returns null if it is filled. `FindInPackedRefs` then splits that string into lines; the existing `consumed` counter (677-685) goes away.
  - L3: `ComputeReadBufferSize` as above, used by `ReadSafe`. A per-`Inspect` `Dictionary<string,string?>` caches `Directory.Build.props` contents.
  - Docs: one paragraph saying mapped and network drives are treated like local paths but reparse and UNC roots are rejected.
- [ ] **Step 4: Run** the same filter (PASS), then the full gate.
- [ ] **Step 5: Report; leave uncommitted.**

### Task 2: Strict hash approvals, claim-before-handler, deny hook (security-sensitive: yes)

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Approvals/ApprovalsService.cs` (51, 60, 108-158, 160-178, 186-195)
- Modify: `src/Ryzhuk.Assistant.Core/Storage/ApprovalStore.cs` (add a conditional update next to `Update`, 99)
- Test: `tests/Ryzhuk.Assistant.Tests/Approvals/ApprovalsServiceStrictTests.cs` (new)

**Interfaces:** Produces:
- `void RegisterHashProvider(string resourceType, Func<string, string?> provider, bool strict = false)`
- `void RegisterDenyHandler(string actionKind, Action<string /*approvalId*/, string /*payloadJson*/> onDenied)`
- `bool ResolveAsDenied(string approvalId, string actor, string reason)`: system resolution for cancel/expiry. It runs the conditional transition plus the deny handler, and writes audit `approval_auto_deny`.
- `bool ApprovalStore.TryTransitionState(string id, ApprovalState from, ApprovalState to)`: `UPDATE approvals SET state=$to WHERE id=$id AND state=$from`, returning rows == 1.

- [ ] **Step 1 (security tests first, §8 #2, #3, #4 (approval layer)): Write failing tests** (temp `AssistantDataPaths`; the handler counts its calls):
  - `Approve_StrictKind_ClientEchoOfStoredHash_WhenFreshDiffers_Returns409`: the provider returns `"h2"`, stored is `"h1"`, the client sends `"h1"`. Assert `HashMismatch`, handler calls == 0, state stays `Pending`.
  - `Approve_StrictKind_FreshHashNull_ReturnsHashMismatch`.
  - `Approve_StrictKind_ClientHashDiffers_ReturnsHashMismatch`: fresh is `"h1"`, the client sends `"x"`.
  - `Approve_NonStrictKind_LegacyCurrentHashBehaviourUnchanged`: regression for line 129.
  - `Approve_StrictKind_ConcurrentTwice_HandlerRunsOnce`: `Task.WhenAll` of 2 approves gives exactly one `Approved` outcome and one `AlreadyResolved`.
  - `Deny_ThenApprove_HandlerNeverRuns`, plus `ApproveAndDenyRace_AtMostOneWins` (50 iterations: handler calls + deny-handler calls == 1).
  - `ResolveAsDenied_PendingStrict_InvokesDenyHandlerOnce_AndApproveThenAlreadyResolved`.
  - `HashProvider_InvokedOutsideLock`: provider A blocks on a `ManualResetEventSlim`; in parallel, a `RegisterHandler` call and an approve of type B complete in < 1 s.
- [ ] **Step 2: Run** `… -Filter "FullyQualifiedName~ApprovalsServiceStrictTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.**
  - Strict types only: fresh hash must be non-null and equal to stored. If `currentHash` is non-null it must ALSO equal stored.
  - Then `TryTransitionState(Pending→Approved)` BEFORE the handler; if the claim fails, return `AlreadyResolved`.
  - If the handler throws after the claim, the approval stays `Approved` (no re-run) and the exception propagates as today.
  - Deny for strict kinds uses the conditional transition, then calls the deny handler.
  - `ResolveCurrentHash` copies the delegate under `_lock` and invokes it outside.
  - Non-strict kinds keep today's code path unchanged.
- [ ] **Step 4: Run** the filter (PASS), plus `… -Filter "FullyQualifiedName~Approval"` for existing approval tests, then the full gate.
- [ ] **Step 5: Report; leave uncommitted.**

### Task 3: SafeProcessRunner bounded stdin, mandatory Job, Job limits (security-sensitive: yes)

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Broker/SafeProcessRunner.cs:36, 82-112`
- Modify: `src/Ryzhuk.Assistant.Core/Runtime/WindowsProcessJob.cs:33, 83`
- Modify: `src/Ryzhuk.Assistant.Core/CodingAgents/CodingAgentProcessAbstractions.cs:7-17, 40-59`
- Test: `tests/Ryzhuk.Assistant.Tests/SafeProcessRunnerStdinTests.cs` (new)

**Interfaces:** Produces:
- `public sealed record ProcessJobLimits(long JobMemoryBytes, int ActiveProcessLimit)` in `Runtime/WindowsProcessJob.cs`, with `ProcessJobLimits.CodingTask = new(4L << 30, 64)`.
- `WindowsProcessJob.CreateAndAssign(Process process, ProcessJobLimits? limits = null)`.
- `SafeProcessRunner.RunAsync(..., string? missionHomeDirectory = null, string? standardInput = null, bool requireJob = false, ProcessJobLimits? jobLimits = null)`.
  - `standardInput.Length > 20_000` throws `ArgumentOutOfRangeException`.
  - With `requireJob` and a null job, the process is killed and the result is `Started=false, Error="job_assignment_failed"`.
- `internal static Func<Process, ProcessJobLimits?, WindowsProcessJob?> JobFactory` (test seam, defaults to `CreateAndAssign`).
- `ICodingAgentProcessExecutor.RunAsync(..., string? userHomeDirectory, string? standardInput = null, IReadOnlyDictionary<string,string>? extraEnvironment = null, bool requireJob = false)`.

- [ ] **Step 1 (security tests first, §8 #25, #9 (runner layer)): Write failing tests** (use `git` and `findstr.exe` as real children, launched by argument arrays):
  - `Stdin_ExactUtf8NoBom_Delivered`: `git hash-object --stdin` with `"àé\n"`. Assert stdout equals the SHA computed in-test over the UTF-8 bytes without BOM.
  - `Stdin_LargePayloadWithLargeStdout_NoDeadlock`: 20 000 chars into `findstr.exe /R /C:"."`. Completes before a 30 s timeout with exit code 0.
  - `Stdin_Null_BehaviourUnchanged`: regression; the child sees EOF immediately.
  - `Stdin_OverLimit_Throws`.
  - `RequireJob_AssignmentFails_ProcessKilled_JobAssignmentFailed` (seam returns null).
  - `RequireJob_ChildSpawnsGrandchild_TreeTerminatedBeforeReturn` (Windows only): after return, no process with the grandchild PID is alive.
- [ ] **Step 2: Run** `… -Filter "FullyQualifiedName~SafeProcessRunner"`. Expected: the new tests FAIL.
- [ ] **Step 3: Implement.**
  - Write stdin on a separate task, started after `CreateAndAssign` and concurrently with the `BoundedTailReader` reads, then close it. Use `new UTF8Encoding(false)`.
  - Job limits go through `JOB_OBJECT_LIMIT_JOB_MEMORY | JOB_OBJECT_LIMIT_ACTIVE_PROCESS`.
  - With `requireJob`, call `job.TerminateAndWait(5 s)` after the main process exits.
  - `SafeCodingAgentProcessExecutor` passes the new parameters through.
- [ ] **Step 4: Run** the filter (PASS), then the full gate.
- [ ] **Step 5: Report; leave uncommitted.**

### Task 4: Emergency-stop event and coding-task cancellation registry (security-sensitive: yes)

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityEmergencyStop.cs:7-13`
- Create: `src/Ryzhuk.Assistant.Core/CodingAgents/Tasks/CodingTaskCancellationRegistry.cs`
- Modify: `src/Ryzhuk.Assistant.Core/Runtime/AssistantService.cs` (constructor 47; `KillRunningProcessesAndPublish` 515)
- Modify: `src/Ryzhuk.Assistant.Core/DependencyInjection.cs` (singleton)
- Test: `tests/Ryzhuk.Assistant.Tests/CodingTasks/CodingTaskCancellationRegistryTests.cs` (new)

**Interfaces:** Produces:
- `event Action<bool>? CapabilityEmergencyStop.Changed`: raised by `Engage()`/`Reset()` only on an actual state change.
- `sealed class CodingTaskCancellationRegistry` with:
  - `CancellationToken Register(string taskId)`
  - `bool Cancel(string taskId, string reason)`
  - `int CancelAll(string reason)`
  - `string? GetReason(string taskId)`
  - `void Unregister(string taskId)`
- `AssistantService.KillRunningProcessesAndPublish` also calls `CancelAll("assistant_stop")`, which covers both `/stop` (252) and emergency stop (345).

- [ ] **Step 1 (security tests first, §8 #7 (event and registry layer)): Write failing tests:**
  - `Engage_RaisesChangedOnce_ResetRaisesFalse`, and `Engage_Twice_RaisesOnce`.
  - `CancelAll_CancelsEveryRegisteredToken_AndRecordsReason`.
  - `Cancel_UnknownTask_ReturnsFalse`.
  - `AssistantStop_CancelsRegisteredCodingTask`: build `AssistantService` as existing tests do, register a token, call `Stop(ownerOrigin, "c")`; the token is cancelled and the reason is `assistant_stop`.
- [ ] **Step 2: Run** `… -Filter "FullyQualifiedName~CodingTaskCancellationRegistryTests"`. Expected: FAIL.
- [ ] **Step 3: Implement** with a `ConcurrentDictionary<string,(CancellationTokenSource, string?)>`.
- [ ] **Step 4: Run** the filter, plus `… -Filter "FullyQualifiedName~AssistantService"` (existing tests), then the full gate.
- [ ] **Step 5: Report; leave uncommitted.**

### Task 5: `IsolatedCloneManager.CreateAtCommitAsync` (security-sensitive: yes)

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Worktree/IsolatedCloneManager.cs` (new method beside `CreateAsync` 51-245; reuse `RunHardenedGitAsync` 280)
- Test: `tests/Ryzhuk.Assistant.Tests/CodingTasks/CloneAtCommitTests.cs` (new)

**Interfaces:** Produces:
- `Task<CloneAtCommitResult> CreateAtCommitAsync(string repositoryId, string cloneRoot, string taskId, string approvedBaseSha, CancellationToken ct)`
- `public sealed record CloneAtCommitResult(bool Ok, string? ErrorCode, string? ClonePath, string? Branch)`, where ErrorCode ∈ {`repository_not_allowed`, `clone_failed`, `base_mismatch`}.
- Clone path: `<cloneRoot>/repo`.
- Steps: `clone --no-hardlinks --no-local --branch main`, then `checkout --detach <sha>`, then `rev-parse HEAD` == sha, then `checkout -b ct/<taskId>`, then `remote remove origin`.
- Does NOT call `RegisterTrustedClone` and does NOT write under `MissionsDirectory`.

- [ ] **Step 1 (security tests first, §8 #16): Write failing tests** (temp source repo with 2 commits; the allowlist registers it):
  - `CloneAtCommit_OlderSha_HeadEqualsApprovedSha`.
  - `CloneAtCommit_MainMovedAfterApproval_StillAtApprovedSha`: add a 3rd commit before the call.
  - `CloneAtCommit_UnknownSha_BaseMismatchOrCloneFailed_NoCloneLeft`: the directory is deleted on failure.
  - `CloneAtCommit_NoOriginRemote_AndNotRegisteredTrusted`: `git remote` output is empty, and the allowlist does not contain the path.
  - `CloneAtCommit_RepositoryNotInAllowlist_RepositoryNotAllowed`.
- [ ] **Step 2: Run** `… -Filter "FullyQualifiedName~CloneAtCommitTests"`. Expected: FAIL.
- [ ] **Step 3: Implement** reusing the hardening, evidence writing and cleanup helpers of `CreateAsync`.
- [ ] **Step 4: Run** the filter, plus `… -Filter "FullyQualifiedName~IsolatedClone"`, then the full gate.
- [ ] **Step 5: Report; leave uncommitted.**

### Security checkpoint A (after Tasks 1–5)

- [ ] **Step 1:** Dispatch `security-reviewer` on the branch diff vs `main`, limited to Tasks 1–5, with checklist items S1–S6, S13 and S16 and the gate result lines of Tasks 1–5.
- [ ] **Step 2:** Fix Critical/Important findings (`test-fixer` or the original implementer), re-run the full gate, and re-review the fixes only. Task 10 starts only after checkpoint A is clean. Tasks 6–9 may proceed meanwhile, since they consume only interfaces.

### Task 6: Coding-task model, store and state machine (security-sensitive: yes, resource hash)

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/CodingAgents/Tasks/CodingTaskModels.cs`, `CodingTaskStore.cs`, `CodingTaskHashing.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/CodingTasks/CodingTaskStoreTests.cs`, `CodingTaskHashingTests.cs`

**Interfaces:** Produces (exact names used by Tasks 7–11):
- `enum CodingTaskStatus { PendingApproval, Queued, Preparing, Running, Collecting, Quarantined, PromotionPending, Adopted, Discarded, Denied, Expired, Failed, TimedOut, Cancelled }`, with snake_case `JsonStringEnumMemberName`.
- `record CodingTaskLimits(TimeSpan Timeout, int MaxTurns, decimal? MaxBudgetUsd, long MaxPatchBytes, int MaxFilesChanged, bool AllowBuildTest = false)` with `static CodingTaskLimits Default` = (10 min, 40, 2m, 2_000_000, 200, false).
- `record CodingTaskRecord(...)`: the fields of spec §3.2, plus `string ResourceHash`, `string? WriteTreeId`, `IReadOnlyList<string> SensitiveFlags`, `string? TripwireFindings`, `bool PromotionBlocked`. Ids match `^ct-[0-9a-f]{12}$`.
- `ICodingTaskStore` / `SqliteCodingTaskStore(AssistantDataPaths)`: table `coding_tasks` in `assistant.db`, with `Insert`, `Get`, `List(int limit)` and `bool TryTransition(string id, CodingTaskStatus from, CodingTaskStatus to, Func<CodingTaskRecord,CodingTaskRecord>? mutate = null)` (`UPDATE … WHERE id=$id AND status=$from`).
- `static class CodingTaskTransitions { bool IsAllowed(CodingTaskStatus from, CodingTaskStatus to); }`: exactly the edges in spec §2.
- `static class CodingTaskHashing`:
  - `string RunHash(string prompt, string repositoryId, string baseSha, CodingAgentProvider provider, CodingTaskLimits limits)`: SHA-256 hex over a canonical JSON with fixed property order.
  - `string PromotionHash(ReadOnlySpan<byte> patch, string writeTreeId, string baseSha)`.
- `CodingTaskPaths(AssistantDataPaths)`:
  - `Root = <data>/coding-tasks`
  - `TaskRoot(id)`, `QuarantineDir(id) = <data>/quarantine/coding-tasks/<id>`

- [ ] **Step 1 (security tests first, §8 #20 and #23 (hash inputs)): Write failing tests:**
  - `TryTransition_WrongFrom_ReturnsFalse_StatusUnchanged`.
  - `TryTransition_Concurrent_OnlyOneWins` (20 parallel attempts).
  - `Transitions_MatchSpecDiagram`: table-driven over all pairs; the allowed set is exactly the §2 edges (including `Queued→Failed` for `host_restarted` and `PromotionPending→Quarantined` on deny).
  - `RunHash_ChangesWhen_AllowBuildTestFlips` and `RunHash_ChangesWhen_BaseShaOrPromptChanges`; `RunHash_StableAcrossCalls`.
  - `PromotionHash_ChangesWhenAnyPatchByteChanges`.
  - `Status_SerializesAsSnakeCaseString` (`"promotion_pending"`).
  - `Paths_RootIsNotUnderMissionsDirectory`.
- [ ] **Step 2: Run** `… -Filter "FullyQualifiedName~CodingTaskStoreTests|FullyQualifiedName~CodingTaskHashingTests"`. Expected: FAIL.
- [ ] **Step 3: Implement** with the `MissionStore` schema pattern (`CREATE TABLE IF NOT EXISTS`, plus `EnsureColumn` for later columns). Lists are stored as JSON text.
- [ ] **Step 4: Run** the filter (PASS), then the full gate.
- [ ] **Step 5: Report; leave uncommitted.**

### Task 7: Claude Code invocation builder: args, inline policy, environment, exe pin (security-sensitive: yes)

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/CodingAgents/Tasks/ClaudeCodeInvocation.cs`, `ClaudeCodeExecutablePin.cs`, `CodingAgentTaskEnvironment.cs`
- Modify: `src/Ryzhuk.Assistant.Core/CodingAgents/CodingAgentCliAdapter.cs:173-196, 209-218` (`ClaudeCodeAdapter.RunTaskAsync` delegates to an injected `ICodingTaskRunner`; with none configured, the error is still `approved_worktree_runner_not_configured`)
- Test: `tests/Ryzhuk.Assistant.Tests/CodingTasks/ClaudeCodeInvocationTests.cs`, `ClaudeCodeExecutablePinTests.cs`

**Interfaces:** Produces:
- `record ClaudeCodeExecutableOptions(string? ExecutablePath, string? ExpectedSha256, string? ExpectedVersion)`: bound from config section `CodingTasks:ClaudeCode`.
- `static class ClaudeCodeExecutablePin`:
  - `PinCheckResult Verify(ClaudeCodeExecutableOptions o, out FileStream? heldHandle)`.
  - ErrorCode ∈ {`executable_not_found`, `cli_binary_untrusted`}.
  - Requires a drive-rooted `.exe` path, no reparse point on any ancestor, and a SHA-256 match.
  - The handle is opened with `FileShare.Read` and held until the process has started.
- `static class ClaudeCodeInvocation`:
  - `IReadOnlyList<string> BuildArguments(CodingTaskLimits limits, string settingsJson, string? model)`.
  - `string BuildSettingsJson(CodingTaskLimits limits, string dataRoot)`: allow/deny exactly as in spec §3.5; the `dotnet` rules only when `AllowBuildTest`.
- `static class CodingAgentTaskEnvironment`:
  - `IReadOnlyDictionary<string,string> Build(string emptyGitConfigPath)`, returning `NoDefaultCurrentDirectoryInExePath=1`, `DISABLE_AUTOUPDATER=1`, `GIT_CONFIG_NOSYSTEM=1`, `GIT_CONFIG_GLOBAL=<emptyGitConfigPath>`, `GIT_AUTHOR_NAME/GIT_COMMITTER_NAME=Ryzhuk coding task`, `GIT_AUTHOR_EMAIL/GIT_COMMITTER_EMAIL=coding-task@localhost`.
  - `string RealUserProfile()`: passed as `userHomeDirectory`, so the allowlist sets the real HOME/USERPROFILE.
- Exact argument list:

```
-p --output-format json --restricted --tools Read Edit Write Glob Grep Bash --safe-mode
--strict-mcp-config --permission-mode dontAsk --permission-prompts none --settings <json>
--max-turns <N> --no-session-persistence --disable-slash-commands [--max-budget-usd <B>] [--model <m>]
```

- [ ] **Step 1 (security tests first, §8 #10, #21, #22, #23, #26): Write failing tests:**
  - `Args_ContainRestrictedAndExactToolsSequence`: `--tools` is followed by exactly `Read, Edit, Write, Glob, Grep, Bash`, then `--safe-mode`.
  - `Args_ContainDontAsk_PermissionPromptsNone`.
  - `Args_NeverContain_SettingSources_Bare_DangerouslySkip_BypassPermissions`.
  - `Args_NeverContainPromptText` (sentinel prompt string).
  - `Settings_DenyWebFetchWebSearchAgentPowerShellGitPush_AndHomeClaudeSshDataRoot`.
  - `Settings_NoAllowRuleEndsWithStar`.
  - `Settings_DotnetRulesOnlyWhenAllowBuildTest`: both exact strings present when true and absent when false.
  - `Environment_HasHardenedGitAndAutoupdaterOff_NoApiKeys`: after `ProcessEnvironmentAllowlist.Apply` plus `Build`, with `ANTHROPIC_API_KEY`, `ANTHROPIC_AUTH_TOKEN`, `CLAUDE_CODE_OAUTH_TOKEN`, `APPDATA` and `LOCALAPPDATA` set in the test process: all absent, and USERPROFILE equals the real profile.
  - `Pin_MissingFile_ExecutableNotFound`, `Pin_ShaMismatch_CliBinaryUntrusted`, `Pin_CmdShimPath_Rejected`, `Pin_RelativePath_Rejected`.
  - `Pin_HeldHandle_BlocksConcurrentWrite`: opening the file for write while the handle is held throws `IOException`.
  - `CodexAdapter_RunTask_StillNotConfigured` (regression).
- [ ] **Step 2: Run** `… -Filter "FullyQualifiedName~ClaudeCodeInvocationTests|FullyQualifiedName~ClaudeCodeExecutablePinTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.** Serialize the settings with `System.Text.Json` from typed records (no string concatenation). `<data-root>` is rendered as `//` + the path with forward slashes.
- [ ] **Step 4: Run** the filter, plus `… -Filter "FullyQualifiedName~CodingAgentCliAdapterTests"`, then the full gate.
- [ ] **Step 5: Report; leave uncommitted.**

### Task 8: Collection: tree scan, trusted.git, patch, sensitive flags, result parsing (security-sensitive: yes)

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/CodingAgents/Tasks/CloneTreeScanner.cs`, `CodingTaskTrustedGit.cs`, `SensitivePathClassifier.cs`, `ClaudeCodeResultParser.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/CodingTasks/CloneTreeScannerTests.cs`, `CodingTaskTrustedGitTests.cs`, `SensitivePathClassifierTests.cs`, `ClaudeCodeResultParserTests.cs`

**Interfaces:** Consumes `CodingTaskPaths`, `CodingTaskLimits`, `CodingTaskHashing.PromotionHash` (Task 6), `GitHardening.HardenArgs`, and the `WithExplicitGitDir` ordering of `MissionQuarantine.cs:251` (extract it into a shared `internal static` helper in `GitHardening` if it is private). Produces:
- `static ScanResult CloneTreeScanner.Scan(string cloneRoot, int maxEntries, TimeSpan maxTime)`:
  - ErrorCode ∈ {null, `path_escape`, `nested_repository`, `scan_limit_exceeded`}.
  - Rejects reparse points, hard links (`nNumberOfLinks > 1` via `GetFileInformationByHandle`), case-insensitive `.git` variants (`.git`, `git~1`, names that equal `.git` after trimming trailing dots/spaces) anywhere except the root `.git` directory, gitfiles, and `.gitmodules`.
- `sealed class CodingTaskTrustedGit(string taskRoot, string sourceRepoPath, string approvedBaseSha)`:
  - `Task<string?> InitAsync(CancellationToken)`: `init --bare`, fetch the base, write the expected config bytes; returns an error code.
  - `Task<PatchResult> BuildPatchAsync(string workTree, long maxPatchBytes, int maxFiles, CancellationToken)`, with `PatchResult(string? ErrorCode, string? PatchPath, string? WriteTreeId, IReadOnlyList<string> Files, long Bytes, bool HasBinary)`.
  - Every git call first checks the config bytes (`trusted_git_tampered`). Order: `read-tree <base>`, then `add -A`, then `write-tree`, then `diff --cached --binary --no-renames <base> --output=<path>`, with env `GIT_NO_REPLACE_OBJECTS=1`.
  - A truncated output or more than `maxPatchBytes` gives `patch_too_large` and deletes the partial file.
- `static IReadOnlyList<string> SensitivePathClassifier.Classify(IReadOnlyList<string> files, string patchText)`: flag ids `claude_config`, `agent_instructions`, `gitattributes`, `build_props`, `msbuild_target`, `scripts`, `security_core`, `binary`, `secret_pattern`.
- `static ClaudeRunSummary ClaudeCodeResultParser.Parse(string stdoutTail, string stderrTail)`, with `ClaudeRunSummary(bool Parsed, bool IsError, string ResultExcerpt, decimal? CostUsd, long? InputTokens, long? OutputTokens, int? NumTurns, TimeSpan? Duration, string StderrRedacted)`.
  - Uses the LAST complete top-level JSON object.
  - The excerpt is ≤ 4 000 chars and passed through `SecretRedactor`.

- [ ] **Step 1 (security tests first, §8 #11 (parser), #12, #13, #14, #15, #18): Write failing tests:**
  - Scanner:
    - `Junction_PathEscape`, `Symlink_PathEscape`, `HardLink_PathEscape` (Windows only; `CreateHardLink` via P/Invoke in the test).
    - `NestedDotGit_NestedRepository`, plus a variants theory over `.GIT`, `git~1`, `.git.`, `".git "` and a gitfile.
    - `Gitmodules_NestedRepository`, `TooManyEntries_ScanLimitExceeded` (maxEntries 10).
    - `CleanTree_Ok`.
  - Trusted git (temp source repo, clone created via Task 5):
    - `ModifiedAndDeletedFiles_InPatch_IgnoredTrackedUnchanged_NotInPatch` (read-tree case).
    - `ClaudeCommitsInClone_Ignored_FinalTreeOnly`.
    - `PatchOverLimit_PatchTooLarge_NoFileLeft`.
    - `TamperedConfigWithFilter_TrustedGitTampered_FilterNeverRuns`: append `[filter "x"] clean = <marker-writing exe>` plus a `.gitattributes` line; assert the error and that no marker file exists.
    - `CloneDotGitNeverUsed`: replace the clone's `.git/config` with garbage; the patch still builds.
    - `WriteTreeId_Returned_AndPromotionHashStable`.
  - Classifier: a table of paths to flags, including `src/Ryzhuk.Assistant.Core/Approvals/X.cs` → `security_core`, `a.csproj` containing `<Exec` → `msbuild_target`, and a binary hunk → `binary`.
  - Parser:
    - `TwoJsonObjects_UsesLast`, `TruncatedJson_ParsedFalse`, `IsErrorTrue_Mapped`.
    - `SecretInResult_Redacted`, `HtmlInResult_KeptAsPlainText` (no encoding here; the panel uses textContent).
    - `StderrRedacted`.
- [ ] **Step 2: Run** `… -Filter "FullyQualifiedName~CloneTreeScannerTests|FullyQualifiedName~CodingTaskTrustedGitTests|FullyQualifiedName~SensitivePathClassifierTests|FullyQualifiedName~ClaudeCodeResultParserTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.** The scanner uses `FileSystemEnumerable` with `RecurseSubdirectories=false` and manual recursion that skips reparse directories (never follows them).
- [ ] **Step 4: Run** the filter, plus `… -Filter "FullyQualifiedName~GitHostExecutionArchitectureTests|FullyQualifiedName~IsolatedCloneGitConfigAttackTests"` (existing architecture guards must still pass, or be extended to allow the new trusted-git call sites explicitly), then the full gate.
- [ ] **Step 5: Report; leave uncommitted.**

### Task 9: Host tripwires (security-sensitive: yes)

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/CodingAgents/Tasks/CodingTaskTripwire.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/CodingTasks/CodingTaskTripwireTests.cs`

**Interfaces:** Produces:
- `sealed class CodingTaskTripwire(TripwireTargets targets, ApprovalStore approvals)`
  - `TripwireSnapshot Take()`
  - `IReadOnlyList<string> Compare(TripwireSnapshot before, string ownApprovalId)`
- `record TripwireTargets(string SourceRepoGitDir, string UserClaudeSettings, string UserClaudeJson, string OwnerTokenPath, IReadOnlyList<string> StartupDirectories, string? ScheduledTasksDirectory)`, with `static TripwireTargets ForHost(AssistantDataPaths, string sourceRepoGitDir)`.
- The snapshot holds SHA-256 values of:
  - the source `HEAD`, `packed-refs` and every file under `refs/`, plus the index, the `hooks/` listing and `config`;
  - the user Claude files and the owner token file (missing = a distinct marker value);
  - approval ids with their states;
  - counts of Startup entries and scheduled-task files. When `ScheduledTasksDirectory` is unreadable, the finding is `scheduled_tasks_unreadable`, recorded as informational and not tampering.
- Finding ids: `source_repo_changed`, `claude_settings_changed`, `claude_json_changed`, `owner_token_changed`, `approvals_changed`, `startup_entries_changed`, `scheduled_tasks_changed`.

- [ ] **Step 1 (security tests first, §8 #17 (detection layer)): Write failing tests** (all targets in temp dirs):
  - `NoChange_NoFindings`.
  - `RefWrittenInSourceRepo_SourceRepoChanged`, `HookAdded_SourceRepoChanged`.
  - `ApprovalCreatedDuringRun_ApprovalsChanged`, `OwnApprovalStateChange_Ignored`.
  - `TokenFileTouched_OwnerTokenChanged`, `StartupEntryAdded_StartupEntriesChanged`.
  - `MissingFileBeforeAndAfter_NoFinding`.
- [ ] **Step 2: Run** `… -Filter "FullyQualifiedName~CodingTaskTripwireTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.** Reads only, bounded: skip files over 8 MiB and hash the length instead.
- [ ] **Step 4: Run** the filter (PASS), then the full gate.
- [ ] **Step 5: Report; leave uncommitted.**

### Task 10: CodingTaskService and worker: approvals, lifecycle, stop, restart, expiry (security-sensitive: yes)

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/CodingAgents/Tasks/CodingTaskService.cs`, `CodingTaskWorker.cs`, `CodingTaskRunner.cs`
- Modify: `src/Ryzhuk.Assistant.Core/DependencyInjection.cs` (registrations, approval handlers/hash providers at startup)
- Create (tests): `tests/Ryzhuk.Assistant.Tests/CodingTasks/FakeCodingAgentProcessExecutor.cs`, `CodingTaskLifecycleTests.cs`

**Interfaces:** Consumes Tasks 2–9. Produces:
- `CodingTaskService`:
  - `SubmitResult Submit(string prompt, bool allowBuildTest, string requestedBy)`: validates with `CodingAgentTaskRequestValidator`, resolves `main` HEAD of the self repo into `approvedBaseSha`, computes `RunHash`, and calls `Enqueue(ApprovalKind.Approval, "coding_task:<id>", hash, …, actionKind: "coding_task.run")`. Errors: `emergency_stop_active`, `queue_full`, validation codes.
  - `bool Cancel(string id)`: from `PendingApproval` it calls `ResolveAsDenied`; from `Queued/Preparing/Running` it calls `registry.Cancel`.
  - `CodingTaskRecord RequestPromotion(string id)`: only from `Quarantined` and when not `PromotionBlocked`. Calls `Enqueue(ApprovalKind.Promotion, "coding_task_patch:<id>", PromotionHash, …, actionKind: "coding_task.promote")`; the reason lists the `SensitiveFlags`.
  - `bool Discard(string id)`.
  - `void ReconcileOnStartup()`: `Queued/Preparing/Running/Collecting` become `Failed/host_restarted`; orphaned `<data>/coding-tasks/*` directories are deleted.
  - `int ExpireDue(DateTimeOffset now)`.
- Approval wiring:
  - hash providers `coding_task` and `coding_task_patch`, registered with `strict: true`;
  - handler `coding_task.run` = `TryTransition(PendingApproval→Queued)` + `worker.Enqueue(id)`;
  - handler `coding_task.promote` = read the patch once, re-hash, write the same bytes to `QuarantineDir`, then `Adopted`;
  - deny handlers move to `Denied` and `PromotionPending→Quarantined`.
- `CodingTaskWorker : BackgroundService`:
  - `Channel<string>` with capacity 5 and `SemaphoreSlim(1)`;
  - `ExpireDue` sweep every 60 s;
  - subscribes to `CapabilityEmergencyStop.Changed` → `CancelAll("emergency_stop_active")`;
  - `public void Enqueue(string id)`.
- `CodingTaskRunner.RunAsync(string id, CancellationToken ct)` performs the per-task sequence of spec §3.4–§3.6. Before EVERY transition it calls `GateOpen()`: `!emergencyStop.IsActive && status.AutonomyMode != EmergencyStop && status.State is not (Paused or Offline or Error)`.

- [ ] **Step 1 (security tests first, §8 #1–#4, #6–#11, #16, #17, #19, #20 (end-to-end)): Write the fake and failing lifecycle tests.** The fake records exe/args/env/stdin/cwd and can sleep, write files into the cwd, write into the source repo, emit stdout JSON and set an exit code. The executable pin points to a temp file with a matching hash.
  - `Deny_TaskDenied_ExecutorNeverCalled_NoCloneDir`.
  - `MainMovedBeforeApprove_409_ExecutorNeverCalled`.
  - `DoubleApproveConcurrent_ExecutorCalledOnce`; `CancelThenApprove_NeverRuns`.
  - `RunApprovalExpired_TaskExpired`, `PromotionApprovalExpired_TaskBackToQuarantined`.
  - `HappyPath_QuarantinedWithPatch_ThenPromote_Adopted`. Assert the quarantine file bytes == the hashed bytes, and that the source repo HEAD, index and tree are unchanged after `Adopted`. Assert the recorded commands contain no `apply`, `am`, `merge`, `push` or `commit` run against the source.
  - `PatchTamperedAfterPromote_ApproveReturns409`.
  - `Timeout_TimedOut_CloneCleaned`.
  - `EmergencyStopDuringRunning_Cancelled_EmergencyStopActive`; `AssistantStopDuringRunning_Cancelled`; `AutonomyEmergencyStopOrPaused_QueuedNeverStarts`; `StopActiveAtSubmit_Rejected`.
  - `CancelWhileRunning_Cancelled`.
  - `RestartWithQueued_FailedHostRestarted_NeverRuns`.
  - `JobAssignmentFails_Failed`.
  - `PinMismatch_CliBinaryUntrusted_ExecutorNeverCalled`.
  - `OversizedStdout_AgentOutputUnparseable`.
  - `AgentWritesSourceRepoRef_HostTamperSuspected_PromoteRejected`.
  - `AgentCreatesJunction_PathEscape_NoPatch`.
  - `RecordHashTamperedBeforePreparing_FailedHashChanged`.
  - `ExecutorReceivesPromptOnStdinOnly_AndRealUserProfile`.
  - `EmptyDiff_QuarantinedPatchEmpty_PromoteRejected`.
- [ ] **Step 2: Run** `… -Filter "FullyQualifiedName~CodingTaskLifecycleTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.**
  - The runner owns the try/finally that unregisters the token, releases the pin handle and deletes the clone on terminal failure.
  - Audit actions: `coding_task.submit|approve|start|finish|cancel|promote|adopt|discard`. They carry hashes and lengths only, never the prompt or result.
  - The event `rz.assistant.coding_task_changed` carries `{id, status, error_code}`.
- [ ] **Step 4: Run** the filter, plus `… -Filter "FullyQualifiedName~CoreCompositionTests"`, then the full gate.
- [ ] **Step 5: Report; leave uncommitted.**

### Task 11: Endpoints and panel (security-sensitive: yes, origin checks and XSS)

**Files:**
- Modify: `src/Ryzhuk.Assistant.Api/Endpoints/CodingAgentsEndpoints.cs:10-25`
- Create: `src/Ryzhuk.Assistant.Api/CodingTasksPanel.cs` (spliced like `RoadmapPanel`, `DashboardEndpoints.cs:13-17`)
- Modify: `src/Ryzhuk.Assistant.Api/DashboardEndpoints.cs` (placeholders, plus the `connect` loader list at 142)
- Modify: `scripts/smoke-panel.mjs` (assert the section renders)
- Test: `tests/Ryzhuk.Assistant.Tests/CodingTasksEndpointTests.cs` (new)

**Interfaces:** Consumes `CodingTaskService` (Task 10). Routes are those of spec §6 under `/v1/assistant`:
- POST body `{ "prompt": string, "allow_build_test": bool }`.
- Mutating routes check the origin with the same helper `ApprovalsEndpoints` uses (`ActionOriginHeaderParser`); a non-`OwnerCommand` origin gets 403.
- `GET /coding-tasks/{id}/patch` returns `text/plain; charset=utf-8` with `X-Content-Type-Options: nosniff`, and 409 outside `Quarantined/PromotionPending/Adopted`.
- Status mapping: invalid transition → 409 `invalid_state`; queue full → 429 `queue_full`.
- Panel: section «Compiti di programmazione approvati» with the exact labels, buttons and checkbox text from spec §6. Approve and deny go through the existing `/approvals/{id}/approve|deny` endpoints. All dynamic text is set with `textContent`.

- [ ] **Step 1 (security tests first, §8 #5, #24): Write failing tests** (in-process host on a temp data dir; the fake executor is injected):
  - `Post_NoBearer_401`; `Post_NonOwnerOrigin_403`; `Cancel_Promote_Discard_NonOwnerOrigin_403`.
  - `Post_Valid_202_PendingApproval_DefaultAllowBuildTestFalse`.
  - `Patch_NotReady_409`; `Patch_Ready_TextPlainNosniff`.
  - `List_DoesNotIncludeFullPrompt`.
  - `Status_SerializedAsString`.
  - `Panel_ContainsSectionAndUsesTextContent_NoInnerHtmlInCodingTasksScript`: the `CodingTasksPanel.Script` string contains no `innerHTML` and contains `textContent`.
  - `Panel_ItalianLabelsPresent` (the spec §6 labels).
  - `Event_CarriesOnlyIdStatusError`.
- [ ] **Step 2: Run** `… -Filter "FullyQualifiedName~CodingTasksEndpointTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the filter, the full gate, and `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/smoke-panel.ps1`. Expected: smoke PASS, with the new section visible in the screenshot.
- [ ] **Step 5: Report; leave uncommitted.**

### Task 12: Documentation sync (docs-sync; security-sensitive: no)

**Files:**
- Modify: `docs/AI-CODING-AGENT-INTEGRATION.md` (approved tasks: launch, policy, environment, accepted risks with a link to the spec, PC confirmations still pending)
- Modify: `NEXT.md`, `docs/AI-HANDOFF.md`, `CHANGELOG-DECISIONS.md` (owner decisions of 2026-10-13/14 as a DEC entry), `docs/ROADMAP.json`, `docs/DOCUMENTATION_INDEX.md` (spec + plan)

- [ ] **Step 1:** Brief `docs-sync` with the gate result lines and the review verdicts of Tasks 1–11. Status words follow `.claude/rules/docs.md` (implemented/verified only with an observed command).
- [ ] **Step 2:** Record the manual PC checks as **not run**: real login with `--restricted`, stdin-only prompt, `DISABLE_AUTOUPDATER`, Git Bash/APPDATA, and the pinned SHA-256 of the installed `claude.exe`.
- [ ] **Step 3: Report; leave uncommitted.**

### Security checkpoint B (whole branch, before merge)

- [ ] **Step 1:** Dispatch `security-reviewer` on the full branch diff vs `main` with the complete checklist (S1–S16), the spec, this plan, the last full gate and smoke-panel results.
- [ ] **Step 2:** Fix findings, re-run the full gate and smoke, and re-review the fixes only. Merge into local `main` only when checkpoint B is clean.

## Security review checklist

Each item maps to spec §4 and to the §8 tests that prove it. The reviewer confirms that the code does what the item says and that the named tests assert it.

1. **S1 (§4.8, §4.9)** Strict hash checks:
   - for strict kinds, the fresh hash must be non-null and equal to the stored hash, and a non-null client hash must also be equal;
   - the claim `WHERE state='pending'` happens before the handler runs;
   - the hash provider is invoked outside `_lock`.

   Tests: §8 #2, #3 (T2 `ApprovalsServiceStrictTests`, T10 lifecycle).
2. **S2 (§4.8)** Run handler and state changes:
   - the run handler does only the CAS `PendingApproval→Queued` and the enqueue;
   - the record hash is re-checked at `Queued→Preparing`;
   - deny, cancel and expiry use conditional transitions.

   Tests: §8 #3, `RecordHashTamperedBeforePreparing_FailedHashChanged`.
3. **S3 (§4.8)** Run and promotion approvals that expire resolve with no action. Tests: §8 #4.
4. **S4 (§4.6)** Job Object:
   - mandatory via `requireJob`, with limits of 4 GB and 64 processes;
   - if assignment fails, the process is killed;
   - the process tree is terminated before `RunAsync` returns.

   Tests: §8 #9 and the T3 grandchild test.
5. **S5 (§4.6)** Stdin:
   - at most 20 000 chars, UTF-8 without BOM;
   - written after job assignment and concurrently with the stdout/stderr reads;
   - `null` keeps today's behaviour.

   Tests: §8 #25.
6. **S6 (§4.6)** Stop paths: the capability stop `Changed` event, `/stop`, emergency stop and the `AutonomyMode`/`AssistantState` gate all cancel a running task or block a queued one. Tests: §8 #7, #8.
7. **S7 (§4.1, §4.3, §4.5)** Arguments and inline policy:
   - the argument list is exact: `--restricted`, the exact `--tools` list, `dontAsk`, `--safe-mode` and `--strict-mcp-config`;
   - no forbidden flags appear, and the prompt is never in the arguments;
   - the inline deny list is complete;
   - no allow rule ends in `*`;
   - the `dotnet` rules appear only with `AllowBuildTest`, which is part of the hash.

   Tests: §8 #22, #23.
8. **S8 (§4.4)** Environment:
   - the real HOME/USERPROFILE are set, along with the hardened git variables and `DISABLE_AUTOUPDATER=1`;
   - none of the API key/token variables, APPDATA or LOCALAPPDATA are present.

   Tests: §8 #21.
9. **S9 (§4.2)** Executable pin:
   - a drive-rooted `.exe` path, with no reparse point in its ancestors;
   - the SHA-256 matches, and the file handle is held until the process starts;
   - the launch never goes through `cmd.exe`.

   Tests: §8 #10, #22.
10. **S10 (§4.5)** Tree scan:
    - never follows links;
    - rejects reparse points, hard links, `.git` variants, gitfiles and `.gitmodules`;
    - bounded by entry count and time.

    Tests: §8 #12.
11. **S11 (§4.10, T-061f deviation)** Host git:
    - runs only against `trusted.git`, whose config is byte-checked before every call;
    - sets `GIT_NO_REPLACE_OBJECTS=1` and runs `read-tree` of the base;
    - writes the patch with `--output` under the size cap.

    Tests: §8 #13, #14, #15.
12. **S12 (C3)** Tripwires cover the source repo, the Claude settings, the owner token, approvals and startup entries; any finding blocks promotion. Tests: §8 #17.
13. **S13 (§4.9, §4.10)** Clone:
    - created at the approved SHA, with no origin remote;
    - not registered as a trusted clone, and kept outside `MissionsDirectory`.

    Tests: §8 #16.
14. **S14 (§4.10)** Promotion:
    - bound to the patch bytes, the write-tree id and the base SHA;
    - the bytes copied to quarantine are exactly the hashed bytes;
    - nothing is applied, merged, pushed or committed to the source;
    - sensitive flags appear in the approval reason.

    Tests: §8 #18, #19, #20.
15. **S15 (§4.1, §4.11)** Endpoints and panel:
    - mutating routes accept only the `OwnerCommand` origin;
    - the panel uses `textContent`, and `/patch` sends `nosniff`;
    - events carry only id, status and error;
    - stored excerpts and stderr are redacted.

    Tests: §8 #5, #11, #24.
16. **S16 (regressions)** Unchanged behaviour:
    - Codex stays fail-closed;
    - non-strict approvals behave as before;
    - the self-inspection reparse checks happen in the corrected order (Appendix L1–L3).

    Tests: §8 #26, the T2 legacy test and the T1 tests.

## Parallelism

Task N+1 may start while N is in review only if they share no files and N+1 uses only N's Interfaces block.

- **May overlap:**
  - T1 ∥ T2;
  - T2 → T3;
  - T3 → T4: T4 edits `AssistantService`, `CapabilityEmergencyStop` and `DependencyInjection`, none of which T3 touches;
  - T4 → T5;
  - T5 → T6, T6 → T7, T8 → T9: new files only.
- **Must stay sequential:**
  - T3 before T7: T7 relies on the extended `ICodingAgentProcessExecutor` signature;
  - T5 before T8: T8's trusted-git tests use `CreateAtCommitAsync`;
  - T7 before T8: they are adjacent in the order, and T8 must not overlap T7's adapter edit;
  - T10 after checkpoint A and after T6–T9 are reviewed (T10 also edits `DependencyInjection.cs`, as T4 does);
  - T11 after T10, T12 after T11, checkpoint B last.

---

## Self-review notes

- **Spec coverage:**
  - §2 states/restart/expiry → T6 and T10.
  - §3.1 reuse changes → T2–T5.
  - §3.3 → T3; §3.4 → T5, T7 and T10; §3.5 → T7; §3.6 → T8 and T9; §3.7 → T6 and T10.
  - §4.1–4.11 and C3 → T2, T3, T4 and T7–T11.
  - §5 → Global Constraints; §6 → T11; §7 codes → T5, T7, T8 and T10; §8 tests 1–26 → spread across T2–T11 (test 26 in T7).
  - Appendix → T1.
- **Rulings on spec gaps:**
  1. "Paused/Offline" are `AssistantState`, while EmergencyStop is `AutonomyMode`. The gate checks both, and treats `AssistantState.Error` as closed (fail-closed). `Locked`/`SafeMode` do not block, because the owner's explicit approval is the trigger.
  2. `ApprovalState` has no `Expired`. Expiry resolves the approval as `Denied` via `ResolveAsDenied` (audit `approval_auto_deny`), and the task becomes `Expired`.
  3. The claim-before-handler applies to strict kinds only, so existing approval flows keep their behaviour.
  4. A handler failure after the claim leaves the approval `Approved` and the task `Failed`. There is no retry.
- **Review cadence:** `code-reviewer` runs per task. `security-reviewer` runs at checkpoint A (after T5) and checkpoint B (whole branch). Checklist items S1–S16 cover §4.1–4.11, C3 and §8 #1–#26.
- **Type consistency:** the names in the Interfaces blocks are the ones used by later tasks. In particular `CodingTaskCancellationRegistry`, `CodingTaskHashing.RunHash/PromotionHash`, `CodingTaskPaths`, `ClaudeCodeExecutablePin.Verify`, `CodingTaskTrustedGit.BuildPatchAsync` and `CodingTaskTripwire.Compare`.


<!-- END ORIGINAL: docs/superpowers/plans/2026-10-14-approved-coding-agent-tasks.md -->


---

<!-- BEGIN ORIGINAL: docs/superpowers/plans/2026-10-16-ram-guard.md -->

# RAM Guard Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Script PowerShell autonomo che, sotto pressione di RAM, chiude i processi inutili di TUTTO il PC dell'utente, con protezioni non aggirabili, DryRun iniziale ed eventi JSONL.

**Architecture:** `scripts/ram-guard.ps1` (CLI) dot-source i moduli `scripts/ram-guard/*.ps1`. Logica pura (config, protezioni, classificazione, selezione) separata da I/O di sistema (`Get-ProcessFacts`, `Stop-Victim`), così i test usano fatti finti. Nessuna dipendenza dall'host C#.

**Tech Stack:** Windows PowerShell 5.1, CIM/Win32 (`GlobalMemoryStatusEx`), attività pianificata, self-test PowerShell su cartelle temporanee (stile `scripts/tests/gate-selftest.ps1`).

**Spec:** `docs/superpowers/specs/2026-10-16-ram-guard-design.md` (approvata dal proprietario 2026-10-16; soglie e liste come da §12).

## Global Constraints
- Nessun LLM; nessuna rete; solo processi dell'utente corrente.
- Soglie: alta 85%, bassa 75%, 3 letture consecutive, ciclo 10 s, attesa 3 s tra kill, max 6 kill/ora, cooldown 10 min per nome.
- Chiusura: `CloseMainWindow` + 5 s, poi `Stop-Process -Force`. Match esatto su nome (case-insensitive), mai jolly.
- Modalità `observe | dryrun | active`; default `dryrun`; `active` solo dopo `-Arm`. Livello C (`heuristic_enabled`) false di default, `heuristic_min_mb` 300.
- Dati in `%LOCALAPPDATA%\RyzhukRamGuard`, override `RYZHUK_RAMGUARD_DATA`; eventi mai con riga di comando, env, titoli finestra.
- Mai toccare processi reali del proprietario nei test (solo figli finti avviati dal test).
- Commit in inglese; revisione `security-reviewer` obbligatoria; un solo gate completo (`verify.ps1`) a fine task.

## Review Focus
1. Pid riciclato (stesso pid, altra ora di avvio) → mai colpito (test in Task 4).
2. Percorso illeggibile/accesso negato → trattato come protetto (Task 2).
3. Voce di `kill_list` che combacia con la deny list → il bot rifiuta di avviarsi (Task 1).
4. `config.json` malformato o soglie incoerenti (bassa ≥ alta) → rifiuto con messaggio, nessuna azione (Task 1).
5. Processo che si rilancia da solo → cooldown + limite orario, ciclo non in loop (Task 4).

---

### Task 1: Config, eventi, deny list
**Files:** Create `scripts/ram-guard/Config.ps1`, `scripts/ram-guard/Events.ps1`, `scripts/ram-guard/DenyList.ps1`, `scripts/tests/ram-guard-selftest.ps1` (sezioni 1–2, 10)
**Interfaces:**
- Produces: `Get-RamGuardDataDir() -> string`; `Read-RamGuardConfig(path) -> object{mode,thresholds,kill_list[],protect[],heuristic_enabled,heuristic_min_mb}` (throws `RamGuardConfigError` con messaggio italiano); `Write-GuardEvent(type, fields) -> void` (append JSONL, rotazione 5 MB × 5); `$script:DenyNames` (array fisso, spec §5); `Test-DenyListed(name) -> bool`.
- [ ] Test rossi: soglia bassa ≥ alta rifiutata; JSON malformato rifiutato; voce kill_list `explorer`/`WindowsTerminal`/`MsMpEng` rifiutata con evento `refused_entry`; default mode = `dryrun`; evento senza campi `cmdline`/`env`/`title` anche se passati.
- [ ] Verifica rosso: `powershell -NoProfile -File scripts/tests/ram-guard-selftest.ps1` → FAIL.
- [ ] Implementare le firme sopra (JSON di config con valori di default dalla Global Constraints; `Write-GuardEvent` scarta le chiavi vietate).
- [ ] Verifica verde: stesso comando → `SELFTEST PASS`. Commit `feat(ram-guard): config, events, deny list`.

### Task 2: Protezioni, classificazione, selezione (pure)
**Files:** Create `scripts/ram-guard/Protect.ps1`, `Classify.ps1`, `catalog.json`; test sezioni 3, 5
**Interfaces:**
- Consumes: Task 1 (`Test-DenyListed`, config). Fatto processo = `[pscustomobject]@{Name;Pid;Path;StartTime;SessionId;Owner;AgeMin;PrivateMB;CpuPct5m;CpuPct60s;HasVisibleWindow;InForeground;RecentInput;HasAudio;IsService;Listening;ParentAlive;InGateTree}`.
- Produces: `Test-Protected(fact, config) -> @{Protected=[bool];Reason=[string]}`; `Get-UselessLevel(fact, config, catalog) -> 'A'|'B'|'C'|$null`; `Select-Victims(facts, config, catalog) -> fact[]` (ordine A→B→C, poi MB decrescenti).
- [ ] Test rossi: ogni condizione di §5 protegge (primo piano, audio, servizio, sessione 0/altro utente, lock gate/InGateTree, Listening, Path nullo, lista `protect`); livello C non produce candidati con `heuristic_enabled=false`; con true richiede TUTTE le condizioni di §4-C; livello B richiede senza finestra e CPU<1% o orfano; ordine A→B→C e per MB.
- [ ] Verifica rosso; implementare; `catalog.json` con voci `{name,reason,category}` per `testhost`, `vstest.console`, `MSBuild`, `node`, `conhost` (solo orfani), aggiornatori comuni.
- [ ] Verifica verde (`SELFTEST PASS`). Commit `feat(ram-guard): protections, classification, victim selection`.

### Task 3: Fatti di sistema
**Files:** Create `scripts/ram-guard/Facts.ps1`; test sezione 9 parziale (fatti su figlio finto)
**Interfaces:** Produces `Get-MemoryState() -> @{UsedPct;FreeMB}` (`GlobalMemoryStatusEx`); `Get-ProcessFacts() -> fact[]` (struttura Task 2; errori di accesso → `Path=$null`, mai eccezioni; legge `ryzhuk-verify-lock.txt` per `InGateTree`).
- [ ] Test rosso: un figlio `powershell -c Start-Sleep 60` avviato dal test appare nei fatti con Path, StartTime e PrivateMB>0; `Get-MemoryState` restituisce 0<UsedPct<100.
- [ ] Implementare con CIM `Win32_Process` + `Get-Process`; finestra/primo piano via `GetForegroundWindow`, audio via sessioni WASAPI se disponibile altrimenti `HasAudio=$true` per i processi con handle audio noti (fail-closed: dubbio = protetto).
- [ ] Verifica verde; commit `feat(ram-guard): system facts`.

### Task 4: Ciclo, chiusura, modalità
**Files:** Create `scripts/ram-guard/Cycle.ps1`; test sezioni 1, 4, 6, 7, 8, 9
**Interfaces:** Consumes Task 1–3. Produces `Stop-Victim(fact) -> 'killed'|'gone'|'failed'|'identity_changed'` (rilegge nome, percorso e StartTime PRIMA di chiudere); `Invoke-Cycle(state, config, deps) -> state` con `deps` iniettabile (`GetMemory`, `GetFacts`, `Stop`, `Sleep`, `Now`) per i test.
- [ ] Test rossi: isteresi (3 letture, nessuna azione tra le soglie); `observe`/`dryrun` emettono `would_kill` e non chiamano `Stop`; `active` senza `-Arm` non chiude; rimisura dopo ogni kill e stop sotto soglia bassa; pid riciclato → `identity_changed`, nessun kill; cooldown 10 min e max 6/ora; `ram-guard.off` → solo osservazione; errore su un processo → cooldown, ciclo continua; kill reale solo del figlio finto del test.
- [ ] Implementare; `state.json` per contatori; evento per `pressure_on|pressure_off|would_kill|killed|kill_failed|skipped`.
- [ ] Verifica verde; commit `feat(ram-guard): cycle, stop, modes`.

### Task 5: CLI, installazione, notifica, documentazione
**Files:** Create `scripts/ram-guard.ps1`; Modify `README.md` (sezione «RAM Guard»), `docs/ROADMAP.json` (task RAMGUARD1), `docs/DOCUMENTATION_INDEX.md`
**Interfaces:** `ram-guard.ps1 -Run | -Arm | -Disarm | -Stop | -Status | -Install | -Uninstall [-WhatIf]`. `-Install` registra attività pianificata «RyzhukRamGuard» all'accesso utente (idempotente); `-Arm` scrive `mode=active` con evento `armed`; `-Stop` crea `ram-guard.off`.
- [ ] Test rossi: `-Status` stampa modalità e ultimi eventi; `-Install -WhatIf` non crea nulla; `-Arm` richiesto per `active`; `-Stop` impedisce azioni; config con voce vietata → exit code ≠ 0 e messaggio.
- [ ] Implementare; il formato `events.jsonl` è già leggibile da tg-panel (nessuna modifica fuori repo in questo task; la riga di notifica è lavoro di tg-panel, annotato in NEXT.md).
- [ ] Documentare in README (uso, DryRun, `-Arm`, file, arresto); ROADMAP/INDEX; gate completo `powershell -NoProfile -File scripts/verify.ps1`.
- [ ] Revisione `security-reviewer`; correggere; commit `feat(ram-guard): CLI, install, docs`.

## Self-review
Copertura spec: §3→T4, §4→T2, §5→T1/T2/T4, §6→T4/T5, §7→T1/T5 (notifica fuori repo), §8→test per task, §10 fuori ambito rispettato. Nomi coerenti tra task (fatto, `Test-Protected`, `Select-Victims`, `Stop-Victim`).


<!-- END ORIGINAL: docs/superpowers/plans/2026-10-16-ram-guard.md -->
