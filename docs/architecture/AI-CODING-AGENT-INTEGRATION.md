# AI Coding Agent Integration — Claude Code + OpenAI/Codex

**Status:** Partially implemented; source committed but not compiled or runtime-verified.
**Repository:** `RyzhukAI/RyzhukAssistant`
**Branch policy:** `main`
**Priority:** First practical step toward self-understanding and bounded self-improvement.

## Goal

RyzhukAssistant should be able to ask the coding tools the owner already uses—Claude Code with the Claude Max subscription and OpenAI/Codex tooling available to the owner's ChatGPT plan—to inspect this repository, explain its own architecture, propose improvements, implement scoped changes, and report test evidence. This capability should arrive early, not after the whole assistant is complete.

## Important product/account boundary

- A Claude Max or ChatGPT subscription is not the same thing as API billing or an API key. Do not silently switch a subscription workflow to paid API calls.
- Prefer supported official CLI sign-in/authentication flows for the owner's existing subscriptions where the installed product and plan permit it.
- Keep optional Anthropic/OpenAI API adapters separate and disabled unless the owner explicitly configures API credentials and budgets.
- Never scrape browser sessions, copy private web-app cookies, automate hidden web interfaces, or reuse undocumented authentication mechanisms.
- On startup, detect whether supported CLI tools are installed and authenticated; report missing/unsupported states truthfully. Do not print auth details.

## Initial architecture

1. **Provider-neutral contract:** a project-owned interface for capability discovery, bounded coding tasks, cancellation, process status, structured result, and usage/cost metadata when the CLI provides it.
2. **Adapters:** separate Claude Code and OpenAI/Codex adapters. Detect executable/version and supported non-interactive modes; do not assume identical flags or output formats.
3. **Repository inspector:** read the repository tree, solution/project files, instructions, active task, recent changes, tests, and relevant source only. Produce a compact architecture map and cite file paths/line ranges where possible.
4. **Task planner:** turn an owner request or detected gap into a bounded work order with target files, acceptance criteria, risk class, estimated effort/cost, and expected tests.
5. **Isolated implementer:** use a disposable Git worktree or equivalent sandbox; pass only the relevant context; impose time/output limits and cancellation.
6. **Independent verification:** run deterministic build/tests and policy checks outside the authoring model's control. A second provider may review the diff, but model review never substitutes for tests.
7. **Change review:** show summary, diff, test evidence, cost/usage when available, risks, and rollback path. Never auto-merge to `main` or promote a self-modification to stable without the owner's required approval.
8. **Learning memory:** persist verified architecture notes, decisions, failure lessons, and capability benchmark results in repository-owned files. Do not treat raw model output or an untested hypothesis as learned fact.

## Security boundaries

- Run only known executable paths with argument arrays; never construct a shell command from model output.
- Do not inherit the assistant's full environment into a coding process. Use an explicit environment allowlist and narrowly scoped user-approved auth access.
- Do not expose credentials, tokens, private keys, personal files, or unrelated repositories in prompts, logs, telemetry, or task workspaces.
- Enforce repository/worktree boundaries, file-operation allowlists, timeout/output quotas, cancellation, audit records, and a kill switch.
- The authoring agent cannot change its own trusted policy gate, approval logic, secret handling, evidence store, or rollback controls as part of an ordinary task. Such changes require a separate owner-approved review.
- Default mode: inspect and propose. Code modification is allowed only within a scoped work order; stable adoption requires passing tests and approval.
- External communication, publishing, spending, production operations, permission escalation, destructive actions, and live infrastructure changes remain separately gated.

## Windows resolution and confirmed Claude Code schema (TASK-003a)

- **Resolution:** on Windows the locator walks absolute `PATH` directories (only `X:\` drive-rooted entries; relative, quoted, UNC, `\\?\`, `\\.\` and `..` entries are skipped) and only accepts `.exe`, `.cmd`, `.bat` (PATHEXT order restricted to that allowlist, default `.exe` first). Extensionless files are POSIX shell shims (npm installs `claude`, `claude.cmd`, `claude.ps1` in `%APPDATA%\npm`) and are never launched.
- **`.cmd`/`.bat` launch:** `CreateProcess` cannot start batch files, so they run as `%SystemRoot%\System32\cmd.exe /d /s /c <absolute script> <fixed args>`. Arguments come only from code constants (`--version`, `auth status --json`); the script path must match the positive ASCII allowlist `^[A-Za-z]:\\[A-Za-z0-9._\-\\~]+$` (no UNC, spaces or non-ASCII) and arguments must not contain `& | < > ^ % " ! ( ) , ; =`, CR/LF, whitespace or control characters; otherwise the probe fails closed (status `Error`, no process started). Paths with spaces are therefore unsupported for batch shims. The environment stays the existing allowlist (PATH/PATHEXT/SystemRoot/ComSpec/TEMP; USERPROFILE is the real home) plus, for coding-agent probes only, `NoDefaultCurrentDirectoryInExePath=1`; the working directory is `Environment.SystemDirectory` (not the user-writable app folder) so the shim's bare `node` is not resolved from the cwd. The child's stdin is closed right after it has been assigned to the Windows job object (TASK-003b), so it gets EOF only once contained. The reported version must match `[A-Za-z0-9 ._()+-]`, max 64 chars, else `Unsupported`.
- **APPDATA:** deliberately not passed anywhere (the shim does not need it) and it must never be added to the shared broker/mission allowlist. If a real probe ever needs it, add it only through `CodingAgentProbeEnvironment` (value from `Environment.GetFolderPath`) together with a test that broker/mission env lacks it.
- **Confirmed schema, Claude Code 2.1.287:** `claude --version` prints `2.1.287 (Claude Code)`; `claude auth status --json` returns `loggedIn, authMethod, apiProvider, analyticsDisabled, projectsDirectory, configDirectory, email, orgId, orgName, subscriptionType`.
- **PII handling:** `loggedIn` maps to Available/AuthRequired. Only `authMethod`, `apiProvider`, `subscriptionType` are surfaced (max 64 chars of `[A-Za-z0-9 ._-]`, otherwise dropped). `email`, `orgId`, `orgName`, `projectsDirectory`, `configDirectory` are never stored, logged or returned. Missing/non-boolean `loggedIn` or malformed JSON gives `Unsupported` with `auth_state_unknown`, never Available. Timeouts (8 s), non-zero version exit and output at the 16000-char cap are `Error`. A missing executable (for example Codex, not installed on the owner PC) is `Missing`/`executable_not_found` with no probe.
- Codex CLI output schema is still unconfirmed (not installed).

## Repository self-inspection (TASK-003b)

`GET /v1/assistant/self-inspection` (owner bearer required, like every `/v1/assistant` route) returns a deterministic, read-only report of the Assistant's own source tree. It starts no process and calls no CLI or model; git state is read by parsing `.git` files. Statuses are serialized as strings (`ok`, `source_root_not_found`, `source_root_invalid`, `timeout`, `error`) and always come in a 200 body; any status other than `ok` carries only `status` and `inspected_at_utc`.

- **Source root resolution:** `RYZHUK_ASSISTANT_SOURCE_ROOT` if set and non-blank: it must be an absolute, existing, local directory (no relative path, `..` segment, UNC or `\\?\`/`\\.\` device path), otherwise `source_root_invalid` (no fallback to discovery). Otherwise the walk goes up from `AppContext.BaseDirectory` (at most 8 parent levels) to the first directory containing `AGENTS.md` and a `*.sln`/`*.slnx` file; none found gives `source_root_not_found`.
- **Report fields:** `root_name` (directory name only) and `root_path` (always `"."`); `git` (`state` ok/partial/unknown, `branch`, `head_commit`, `detached`; `.git` may be a directory or a worktree `gitdir:` file, loose refs, `commondir` and `packed-refs` are handled, ref names are validated before any file access); `solutions` (root level); `projects` (`path`, `kind` src/tests/other by top-level folder, `target_framework` from a single-line `<TargetFramework(s)>` in the csproj or the nearest `Directory.Build.props`, `cs_file_count`); `instruction_files` (AGENTS.md, CLAUDE.md, README.md, NEXT.md, CONTRIBUTING.md, CHANGELOG-DECISIONS.md, docs/AI-HANDOFF.md, docs/DEVELOPMENT-PROTOCOL.md when present: `size_bytes`, `line_count`, SHA-256 of the raw bytes, or a `note`); `active_task` (the first `# ` heading of NEXT.md, control characters stripped, max 200 chars: the only file content ever returned); `has_android`; `evidence` (`path`, `line_start`, `line_end`, `note` for the NEXT.md heading and each distinct TargetFramework line); `notes` (`enumeration_truncated`, `projects_truncated`).
- **Safety:** all paths are repository-relative with `/` and verified to stay under the root; symlinks/junctions are never followed or reported; directories excluded as in `RepositoryMapContextProvider` (`.git`, `bin`, `obj`, `node_modules`, ...); `.env*`, key/certificate files and `*.token` are never enumerated; a file whose content matches a `SecretRedactor` pattern is listed with `note: secret_pattern` and is neither hashed nor parsed (a withheld NEXT.md yields no `active_task`). No absolute path, user name, environment value or token is emitted.
- **Bounds:** 20,000 filesystem entries, 1 MiB per file read (larger: `note: too_large`, no hash, no line count), 200 projects, 100 evidence entries, 10 s internal budget. Budget exhaustion returns `timeout` with no partial data; a cancelled caller token throws `OperationCanceledException`.
- **Path hardening:** every path taken from untrusted text (the env root, `gitdir:` in a worktree `.git` file, `commondir`) is normalized with `Path.GetFullPath` and validated BEFORE any `Exists`/attribute call: on Windows the root must be exactly `X:\` (so `\\server\share`, the mixed forms `/\server\share` and `\/server\share`, and `\\?\`/`\\.\` device paths are rejected and never probed, which would start an outbound SMB connection); elsewhere a single leading `/`. File reads and loose-ref reads re-check that no directory between the root (resp. git dir) and the file is a reparse point. Enumeration never materializes more than the remaining entry budget of a directory, and `packed-refs` is read through a buffer capped at 8 Mi characters (a larger file, however its lines are laid out, makes the git state `partial`). `active_task` also drops format (bidi override, zero-width), private-use and line/paragraph separator characters and is truncated on a text-element boundary.
- **Mapped and network drives (TASK-003c):** a mapped drive letter (`Z:\`) is treated like any local path, since the OS presents it as `X:\`; UNC roots (`\\server\share`) and device paths are rejected before any I/O, and every reparse point (symlink, junction, including a reparse `.git`) is rejected fail-closed. The reparse check always runs before the existence probe, so a link is never followed or even inspected as a directory. `packed-refs` and the `.git`/`HEAD`/ref files are read through character-bounded buffers (a single endless line cannot exhaust memory) and `Directory.Build.props` is read once per run.
- **Accepted limits (security review of TASK-003b):** the SHA-256, size and line count of the fixed instruction files, and the `secret_pattern` note (which reveals that such a file contains secret-like text), are small oracles accepted for an owner-authenticated, loopback-only endpoint. Every reparse point is skipped fail-closed, including OneDrive Files On-Demand placeholders, so a repository kept under OneDrive may report almost nothing; keep the source tree outside OneDrive or fully downloaded as plain files. `active_task` is untrusted repository text: render it as plain text and never use it as an instruction to a model or tool.

## Approved coding tasks (TASK-003c, 2026-10-14)

Bounded, owner-approved Claude Code runs in an isolated clone at the approved commit, with patch-only delivery and two hash-bound approvals (run, promotion). Implemented and gated on branch task/003c-approved-tasks. Checkpoint B (security review, opus, whole branch) is done (APPROVE_WITH_FIXES, fixes merged b8ab6cd); merge to main is pending. Pause cancels running coding tasks with `assistant_paused` (HTTP 409) and kills their processes, while queued tasks are held and run after resume; Stop, Offline and Error cancel queued tasks (`assistant_not_running`), and emergency stop cancels with `emergency_stop_active`. Full design, error table and threat model: `docs/superpowers/specs/2026-10-13-approved-coding-agent-tasks-design.md`.

### Launch and policy

- **Routes** (owner bearer, under `/v1/assistant`, `CodingTasksEndpoints.cs`): `POST /coding-tasks` (body: `prompt`, `allow_build_test`; answers 202 with the task and the approval id), `GET /coding-tasks` (latest 50), `GET /coding-tasks/{id}`, `GET /coding-tasks/{id}/patch` (plain text), `POST /coding-tasks/{id}/cancel`, `POST /coding-tasks/{id}/promote`, `POST /coding-tasks/{id}/discard`. The mutating (POST) routes require the `owner_command` origin.
- **Dataset export (TASK-029):** `GET /coding-tasks/dataset/export?label=approved|rejected&since=&until=&limit=` (owner bearer + `owner_command` origin; read-only, so it works during an emergency stop). Streams `application/x-ndjson` (attachment `coding-tasks-dataset-<utc>.jsonl`, `nosniff`, `no-store`), one `rz.data.coding_task_example` 1.0 object per line, oldest first by creation time; nothing is written to disk. `since` is inclusive, `until` exclusive (strict ISO-8601 `yyyy-MM-dd` or date-time with `Z`/offset, UTC when none; anything else is rejected), `limit` defaults to 1000 and is capped at 10000; a bad parameter is `400 dataset_invalid_query`. Scope: only owner decisions, `approved` = Adopted, `rejected` = Denied or Discarded (failed, timed out, cancelled, expired and in-flight tasks are excluded). ADR-072: the prompt, result excerpt and patch are included only when the run approval is Approved and carries the task's resource hash; otherwise `prompt` is null with `prompt_omitted: "not_approved"`. Every text field is redacted with the published secret patterns; if redaction fails or times out the field is omitted (`<field>_omitted: "redaction_failed"`), never emitted raw. After redaction a deterministic scrubber replaces the data/work directories with `<data>` and the user profile with `<home>` (case-insensitive, both slash styles and the JSON-escaped form), before the patch cap; a scrubber failure omits the field the same way. The patch (Adopted only: a discarded task's copy is deleted, so `patch_omitted: "unavailable"`) is re-hashed against the stored SHA-256 first, capped at 256 KiB UTF-8 (`patch_truncated`), and `patch_sha256` is the hash of the original. The line shape is an explicit allow-list (`CodingTaskDatasetExample`). Each export is audited as `dataset.exported`, audit-first: a `started` record (label/since/until/limit only) is written before the first byte, and if the ledger cannot record it the route answers `503 dataset_audit_unavailable` and streams nothing; the final `allow` record carries the counts and the SHA-256 of the body (no content), or outcome `error` with the partial counts if the stream fails midway. Approve/deny go through the existing `/approvals/{id}/approve|deny` routes.
- **Task states:** PendingApproval, Queued, Preparing, Running, Collecting, Quarantined, PromotionPending, Adopted; terminal alternatives Discarded, Denied, Expired, Failed, TimedOut, Cancelled (`CodingTaskModels.cs`).
- **Adopted** means the promotion approval was granted, the patch copy was kept in quarantine and (TASK-011a) the approved patch was committed on a new branch `rz/<task-id>` of the source repository (one commit on the approved base; the tree id is checked against the approved one before committing). The assistant never merges or pushes and never touches the owner's branch or work tree; the API shows `commit_branch` and `commit_sha`, and the owner merges by hand (`git merge rz/<task-id>`) and runs build and test.
- **No auto-merge:** after Adopted the source repository is untouched.
- **Isolation:** the run happens in an isolated clone of the repository checked out at the approved SHA (`IsolatedCloneManager.CreateAtCommitAsync`), not in a Git worktree of the source. If HEAD differs from the approved SHA the task fails with `base_mismatch`.
- **Execution:** the Claude Code process is started with the prompt on stdin only, `--restricted`, `--permission-mode dontAsk` and an inline permission policy (`ClaudeCodeInvocation.cs`); cancellation and the emergency stop terminate it.

### Limits

From `CodingAgentTaskRequestValidator.cs` and `CodingTaskLimits.Default` (`CodingTaskModels.cs`):

- Prompt: at most 20,000 characters. Output captured: at most 100,000 characters.
- Timeout: default 10 minutes; the validator maximum is 15 minutes.
- Default per-task limits: 40 turns, USD 2 budget, 2,000,000 bytes of patch, 200 changed files.
- Build/test is OFF by default; `AllowBuildTest` is chosen per task and is part of the approved hash.

### Permissions (what the code does)

- Allowed: `Read`, `Edit`, `Write`, `Glob`, `Grep` under `./**`; `Bash(git status)`, `Bash(git diff)`, `Bash(git log)`.
- Only when `AllowBuildTest` is true: `Bash(dotnet build --no-restore)` and `Bash(dotnet test --no-build)`.
- Denied: `WebFetch`, `WebSearch`, `Agent`, `PowerShell`, `Bash(git push*)`, edits to `.git` and `.claude` in the clone, reads of ` /.claude`, ` /.ssh` and the assistant data directory.
- `git add` and `git commit` are not in the allowlist; the assistant produces the patch itself with its own trusted git step.
- In v1 the assistant does not run build/test automatically.

### Environment

The process environment goes through `ProcessEnvironmentAllowlist`, which drops variables that are not allowlisted (APPDATA and LOCALAPPDATA are not in the allowlist). `CodingAgentTaskEnvironment` then adds `DISABLE_AUTOUPDATER=1`, `NoDefaultCurrentDirectoryInExePath=1`, `GIT_CONFIG_NOSYSTEM=1`, an empty `GIT_CONFIG_GLOBAL` file and a fixed git identity. The real user profile is used so the normal owner login works.

### Safety checks after a run

- **Tripwire:** `CodingTaskTripwire` compares host state before and after the run and reports nine finding ids: `source_repo_changed`, `claude_settings_changed`, `claude_json_changed`, `claude_json_security_changed`, `owner_token_changed`, `approvals_changed`, `startup_entries_changed`, `scheduled_tasks_changed`, `scheduled_tasks_unreadable`. What stops the task, what needs owner review and what is log-only is set by `CodingTaskTripwirePolicy`.
- **Hash-bound approvals:** the run and promotion approvals are checked against a server-side hash of the stored task; a client hash must also match.
- **Patch-only delivery:** no bundle or pre-applied state.
- **Reparse points:** rejected fail-closed in the clone scan.

### Setup on the owner PC

- `RYZHUK_ASSISTANT_CLAUDE_CODE_PATH` must be the real `claude.exe` (an npm install puts it at `%APPDATA%\npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe`); the `claude.cmd` shim is rejected.
- `RYZHUK_ASSISTANT_CLAUDE_CODE_SHA256` must be set to the SHA-256 of that file and re-set after every Claude Code update (a changed file fails the task with `hash_changed`).
- `command-allowlist.json` in the data directory must list the assistant repository with `sourcePath`, otherwise the task fails with `repository_not_self`.
- The assistant must be started (`POST /v1/assistant/start`), otherwise the task fails with `assistant_not_running`.
- **Work directory:** the clones live in `<work>/coding-tasks/<id>`, outside the data directory, because the inline policy denies reads of the whole data directory (a clone below it made every Claude Code operation fail). Optional `RYZHUK_ASSISTANT_CODING_WORK_DIR` (absolute local path; relative, UNC and device paths are rejected); default is the sibling `<data folder name>-work`, i.e. `%LOCALAPPDATA%\RyzhukAssistant-work`. `CodingTaskPaths` is a lazy singleton resolved when the hosted coding-task services are constructed at host start; if the work directory is, contains or is inside the data directory, overlaps the missions directory, is a filesystem root, or is inside `~/.claude` or `~/.ssh`, it throws and the whole host start aborts (nothing is created in the work directory). A host built with an explicit test data root never reads `RYZHUK_ASSISTANT_CODING_WORK_DIR`: its work directory is `<data>-work` unless a test passes one. The quarantine stays at `<data>/quarantine/coding-tasks/<id>`.
- **Old clones:** clones created under `<data>/coding-tasks` before this change are no longer reconciled by the host and can be deleted by hand.
- **Known limitation:** the work-directory overlap checks are lexical and do not expand 8.3 short names (the value is configured by the owner only).

### PC checks still NOT RUN (pending owner)

- First real run on the owner PC (2026-10-14) found a bug: the clone was under the denied data directory, so every Claude Code operation was denied and the task ended `patch_empty`. Fixed on branch task/003c-fix-workroot (clone moved to the work directory above); the re-run on the PC is NOT RUN.
- Real owner login with `--restricted`.
- stdin-only prompt on the real CLI.
- `DISABLE_AUTOUPDATER` honoured by the installed Claude Code.
- Git Bash availability and the APPDATA question on Windows.
- Pinned SHA-256 of the installed `claude.exe`.

## First milestone (MVP)

- [x] Add read-only detection of Claude Code and OpenAI/Codex CLI availability, version, and auth status without returning raw auth output. Runtime schema/Windows verification remains pending.
- [x] Add an on-demand status service that reports both providers without probing during app startup and sanitizes unexpected errors.
- [x] Expose sanitized status through owner-authenticated `GET /v1/assistant/coding-agents`.
- [x] Add fake-process tests for CLI command arguments, login-state mapping, and non-disclosure of raw auth output. Tests committed and gated.
- [ ] Show each provider as `AVAILABLE`, `MISSING`, `AUTH_REQUIRED`, `UNSUPPORTED`, or `ERROR`. (Not confirmed done; status is currently returned as numbers, see NEXT.md note.)
- [x] Run a read-only self-inspection task against the current repository and return a structured report with source paths. (TASK-003b: `GET /v1/assistant/self-inspection`, see above.)
- [ ] Generate a bounded change proposal with acceptance criteria and explicit approval state. Partial: TASK-003c stores a submitted task as PendingApproval with a run approval; acceptance criteria are not generated.
- [x] Execute an approved low-risk task in an isolated clone, with cancellation and output/time limits. (TASK-003c: implemented and gated; real-PC check NOT RUN.)
- [ ] Run tests independently, retain logs/evidence, compare the diff to the acceptance criteria, and produce a rollback-ready summary. Not done in v1: tests are not run automatically (the owner runs build/test after applying the patch). Partial: patch and tripwire evidence are produced.
- [ ] Add deterministic fake-process tests for missing executable, auth-required, nonzero exit, timeout/cancellation, oversized output, malformed output, secret redaction, path escape, and approval denial. Partially covered by TASK-003c tests; not checked item by item.
- [ ] Verify on the owner's Windows PC; cloud GitHub inspection alone is not proof that the local CLIs work. (PC checks listed above are NOT RUN.)

## Acceptance criteria

The MVP is not complete until all deterministic tests pass in a real .NET 10 environment and the owner-PC smoke test confirms the actual installed CLIs and authentication state. Current adapter probes are a partial source implementation only; no compilation, test execution, or local CLI probe has been observed yet. If a CLI does not support the required subscription/auth flow or non-interactive mode, mark it blocked and ask the owner rather than silently using API billing.

## Deferred

Multi-agent debate, autonomous merging, unattended self-rewriting, browser automation of AI chat websites, and unrestricted PC control. First prove a safe single-provider read-only loop, then controlled coding, then dual-provider review and scheduling.
