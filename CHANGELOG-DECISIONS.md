# Product decisions and change log

This file records accepted changes to product direction, requirements, architecture, and development workflow—not every code edit.

## DEC-001 — Provider-independent project continuity
- **Date:** 2026-10-13
- **Decision:** Development must resume across AI providers using repository-owned state, without full repository rereads or private chat history.
- **Implementation:** `AGENTS.md`, `NEXT.md`, `docs/AI-HANDOFF.md`, and `docs/DEVELOPMENT-PROTOCOL.md`.
- **Status:** Workflow documented; future task completion must keep it synchronized.

## DEC-002 — Owner changes are first-class inputs
- **Date:** 2026-10-13
- **Decision:** Any owner-requested addition, modification, removal, or reprioritization interrupts the previous task at a safe boundary. Assess impact, synchronize control documents first, implement affected requirements/code/tests, verify, then resume only the still-valid roadmap.
- **Constraints:** Preserve existing work. Ask one concise question for material ambiguity or high-risk choices. Documentation alone does not count as implementation.
- **Status:** Accepted; mandatory for all future tasks.

## DEC-003 — One canonical next task
- **Date:** 2026-10-13
- **Decision:** `NEXT.md` is the sole pointer to the next task. Keep completed history in this log and `docs/AI-HANDOFF.md`, not in competing next-step files.
- **Status:** Active.

## DEC-004 — Synchronize project state before resuming development
- **Date:** 2026-10-13
- **Decision:** When requirements change, update the applicable control documents and decision log first, then the detailed specification, source code, and tests. Reconcile them before continuing.
- **Status:** Active. Automated validation of consistency is a future implementation task, not yet claimed to exist.

## DEC-005 — Self-assessment must be evidence-based and benchmarked
- **Date:** 2026-10-13
- **Decision:** RyzhukAssistant must assess its capabilities through executable tests and repeatable benchmarks and report evidence, rather than relying on a manually maintained checklist or its own verbal claims.
- **Rationale:** The owner wants the assistant itself to discover, test, measure, and report the real status of its capabilities, including what is missing and what needs improvement.
- **Requirements:** A generated/maintained capability catalog; layered tests; per-capability metrics and thresholds; explicit PASS, FAIL, BLOCKED, NOT TESTED, INCONCLUSIVE, and REGRESSION states; commit/environment/test-version provenance; baseline comparisons; independent validation; safe isolated testing; honest reporting of untested owner-environment capabilities; cost/benefit estimates clearly marked as estimates.
- **Safety boundary:** The AI agent that authors a change cannot be the sole judge of its own success. Test execution, policy enforcement, evidence storage, and rollback need a trusted control boundary. Live, destructive, financial, credential, publishing, or production actions require separate approvals.

## DEC-006 — Early coding-agent bridge
- **Date:** 2026-10-13
- **Decision:** Prioritize safe early integration of Claude Code/Claude Max and supported OpenAI/Codex CLI tooling so RyzhukAssistant can inspect its own source, propose changes, implement bounded approved tasks, and verify evidence.
- **Account/cost boundary:** Prefer supported subscription CLI sign-in when the installed product/plan allows it. Do not treat a subscription as API credits, silently fall back to paid API billing, scrape browser sessions/cookies, or use undocumented web interfaces. API adapters need explicit credentials and budget configuration.
- **Safety constraints:** Read-only inspection first; process execution through known executable paths and argument arrays; no model-generated shell strings; minimal context and explicit environment allowlist; isolated worktree; bounded runtime/output; cancellation; audit; independent deterministic tests; owner approval before stable promotion, auto-merge, permission escalation, production actions, spending, publishing, or destructive operations.
- **Specification:** `docs/AI-CODING-AGENT-INTEGRATION.md`.
- **Status:** Provider-neutral contracts, bounded task validation/tests, read-only CLI version/auth probes, DI registration, and fail-closed task tests committed. Repository inspection, approval-backed worktree execution, compilation, and runtime verification remain outstanding.

## How to add a decision
Log meaningful owner-approved changes to scope, behavior, architecture, or workflow. Include date, decision, rationale when known, impacts, and status. Do not log every refactor. Never record secrets or sensitive payment data.

## DEC-012 — Repair the synchronized main baseline before dashboard continuation
- **Date:** 2026-10-13
- **Decision:** After synchronizing GitHub and local work, repair the observed compile blockers before continuing TASK-005 browser acceptance. Keep infrastructure adapters read-only and share one DI-managed HTTP client with the existing 15-second timeout.
- **Event history:** A no-argument in-process history query returns the retained capacity of 2,000 events; HTTP/dashboard callers keep their explicit smaller limits.
- **Evidence:** Release build passes with zero warnings/errors; 16 targeted tests and host `--check` pass. Full-suite normal-profile verification and browser acceptance remain pending because the sandbox identity cannot use CurrentUser DPAPI or traverse the owner's AppData path.
- **Status:** Implemented locally; normal-profile verification still required.

## DEC-007 — Adaptive self-development with environment detection and measurable targets
- **Date:** 2026-10-13
- **Decision:** RyzhukAssistant must develop capabilities through a controlled self-improvement loop and detect relevant software, hardware, runtime, tool, and model changes.
- **Requirements:** Maintain a timestamped inventory and compare snapshots; expose scan coverage and limitations; benchmark each important capability with separate measured current value, explicit target, previous known-good baseline, delta, and evidence. Never invent baseline values. Show UNKNOWN until measured.
- **Initial benchmark gates:** 100% pass for authorization/emergency-stop negative tests; zero tolerated critical security/data-loss regressions; 100% of required independent tests must pass before promotion. Task success and recovery targets are provisional until measured against a fixed versioned suite. See `docs/SELF-ASSESSMENT-BENCHMARKS.md`.
- **Owner control:** Owner can inspect, pause, cancel, approve, reject, and roll back supported changes. Permission escalation, privileged installation, destructive changes, spending, publication, and production changes require separate approval.
- **Status:** Accepted requirements; implementation and owner-PC baselines not yet verified.


## DEC-008 — Continue with measured, read-only inventory before autonomous changes
**Date:** 2026-10-13
- **Decision:** The next implementation slice is a testable read-only environment inventory and deterministic snapshot diff, integrated with the existing benchmark/reporting system rather than a parallel framework.
- **Evidence rules:** Reports distinguish measured values from unsupported/unknown fields and include observation time, source/coverage, target, previous baseline, delta, and evidence. First scan may establish a baseline but cannot claim a change.
- **Security:** No secret-bearing environment values, browser sessions, unrestricted command output, or arbitrary shell execution. Discovery grants no permission to install, change settings, restart, or promote self-modifications.
- **Remote-work rule:** Continue repository work while the owner PC is off; explicitly request a PC-on validation only when a Windows/.NET build, real CLI auth probe, or owner-machine measurement is the next blocking step.
- **Status:** Accepted and queued for implementation; no inventory behavior is claimed until source and tests exist and are verified.


## DEC-009 — First read-only inventory/report slice
**Date:** 2026-10-13
- **Implementation:** Added runtime/OS/logical CPU/storage and known executable-presence observations; persisted bounded snapshots with validation; added deterministic snapshot diffs and owner-authenticated `GET /v1/assistant/environment-inventory`.
- **Benchmark reporting:** Current metric, target, previous measured baseline, and delta now have separate fields. Missing measurements remain null/unknown, never zero or guessed.
- **Limitations:** Physical RAM, GPU models, and driver versions are deliberately `Unknown` until Windows-specific discovery is implemented and run. Tool detection checks presence only; it does not execute CLIs.
- **Verification:** Source and tests are committed but uncompiled/unexecuted. GitHub Actions fails before steps (`runner_id=0`, no runner name, empty steps); cause remains unknown. Do not mark PASS until .NET 10 tests execute.


## DEC-010 — Italian observability panel as the owner's primary window into the assistant
**Date:** 2026-10-13
- **Decision:** All observations/events that the assistant actually detects or receives should be visible in a clear, ordered owner panel, in Italian wherever practical, with a short explanation next to every field/function.
- **First implementation slice:** /assistant now surfaces service status, environment inventory and diffs, coding-agent status, benchmark reports, and the existing SSE event stream; the page states which sources are not connected/active. Token is not persisted in browser storage and event data is rendered as text.
- **Scope honesty:** The panel now also loads up to 100 recent event envelopes from a 2,000-entry in-memory process history, then can display live SSE events. This is not a durable archive and does not yet capture all intermediate agent-to-agent messages. Audio/video/screen/window/browser observation remains not active until dedicated authorized providers, visible indicators, and privacy controls are implemented.
- **Verification:** Source committed, but build/test and browser smoke test remain pending. Do not mark the dashboard as working until these checks run.


## DEC-011 — Bounded event history for the observability panel
**Date:** 2026-10-13
- **Implementation:** AssistantEventBus retains up to 2,000 envelopes in process memory; an authenticated history endpoint returns a bounded recent slice. The dashboard loads the latest 100 and deduplicates live SSE events by event ID.
- **Reason:** Give the owner useful recent context even when opening the panel after an event was emitted, without claiming durable retention or a complete trace of agent-to-agent internal messages.
- **Retention/security:** Memory-only history is lost on service restart. The endpoint remains behind owner bearer authentication. A durable full trace requires a separate retention/redaction design and is still pending.
- **Verification:** Unit tests were added for ordering and limits but have not run because GitHub Actions jobs fail before starting a runner.

## DEC-015 — Owner roadmap file kept by agents and per-task agent activity
**Date:** 2026-10-13
- **Decision:** `/docs/ROADMAP.json` is the owner's roadmap in Italian, maintained by agents after each closed task (rule in AGENTS.md:45). A panel `/assistant` ("A che punto siamo") renders it and shows per-task agent activity, unlinked agents, cost estimates, and usage counters.
- **Metadata-only transcript reading:** Agent activity data comes from Claude Code transcripts under `~/.claude/projects`. Only metadata is stored: names, timestamps, models, token counts, branch, file-edit counts. No prompts, responses, commands, or raw output are included. Storage is a local SQLite database in the assistant data directory.
- **Attribution (R17):** Each agent run is attributed to the task of the last git branch appearing in that run's own transcript, falling back to the session's latest branch if a run has no branch record. A non-task branch (e.g., `main`, `fix/...`) means the run is unlinked.
- **Outcome merge rules (R11/R18):** `stopped_by_user` and `error` states are sticky and do not change on rescan. An inferred `completed` state (inferred from staleness, not logged) may revert to `running` if newer activity appears in the same run. Run states and transitions are deterministic and repeatable.
- **Subagent run identity:** A run under a subagent is identified as `<sessionId>/<agentId>`.
- **Schema migration:** Upgrade to schema v2 forces a single full rescan; subsequent scans are incremental.
- **Pricing:** Thinking tokens are not separately priced; they are included in the model's total token count.
- **Accepted residuals:** Hard links and filesystem races with same-user writers under the projects root are out of scope; they are inherent to concurrent transcript writes. The poison-file write-off counter caps wasted I/O per scan, not cumulatively.
- **Implementation:** 10 tasks completed and reviewed (code/security); 34 real-data runs verified on 2026-10-13 (owner-authorized temp-data acceptance). Total cost $39.11; 0 unpriced calls.
- **Verification:** Gate: Release build PASS (0 warnings), 1209/0/29 of 1238; smoke-panel 66/66. Security review approved. Code review approved (c004cbf fixes).
- **Status:** Implemented and verified on task/006-agent-activity; merged into local main 2026-10-13 (gate on main 1209/0/29, smoke 66/66).

## DEC-014 — Self-inspection as deterministic in-process service
**Date:** 2026-10-13
- **Decision:** Repository self-inspection is implemented as a deterministic, read-only in-process service with no external CLI invocation, LLM call, or child process. Information collected: source paths, project inventory, git state, and instruction file checksums.
- **Implementation:** `RepositorySelfInspectionService` reads git metadata from .git (worktree gitdir/commondir, packed-refs with bounded buffer), source root from environment or walk-up to AGENTS.md + .sln, projects from solution, instruction files with SHA-256. Endpoint: owner-authenticated `GET /v1/assistant/self-inspection`.
- **Safety:** No secret-bearing environment, unbounded file reads, SMB/UNC paths before reparse-point checks, or path traversal. Symbolic links in .git resolution and packed-refs growth handled by follow-up hardening (TASK-003c: L1, L2, L3).
- **Verified:** Gate 810/0/29 (baseline 740/0/29 of 769). Security review approved with minor findings, all fixed.
- **Status:** Implemented and verified; CLI-driven execution stays in TASK-003c behind approval.

## DEC-016 — TASK-003c: approved coding-agent tasks delivery, implementation gated and verified
**Date:** 2026-10-13/14
- **Decision:** TASK-003c implements approved bounded Claude Code runs in an isolated clone at the approved SHA with patch-only delivery, dual hash-bound approvals, and no auto-merge. Gate verified; checkpoint B security review (security-reviewer, opus, whole branch) done (APPROVE_WITH_FIXES, fixes merged b8ab6cd); merge to main pending.
- **Owner rules (binding for this design):**
  - Authentication: Claude Code uses normal owner login (not setup token, not API key).
  - Commands: allowlist only (spec section 9, decision 2); never `--dangerously-skip-permissions` or `bypassPermissions`. Build/test is OFF by default and enabled per task with `AllowBuildTest` (then only `dotnet build --no-restore` and `dotnet test --no-build`); confirmed by the owner on 2026-10-13/14 (the spec's "to be confirmed" note is superseded by this entry).
  - Test automation: in v1 the assistant does NOT run build/test automatically; the owner runs them at adoption.
  - Security tests first: security-relevant tests are written before the implementation and a red run is recorded; independent tasks may be pipelined.
  - Code review: code-reviewer (sonnet) per task, with fix rounds.
  - Security review: checkpoint A (security-reviewer, Tasks 1-5) done; checkpoint B (security-reviewer, opus, whole branch) done before merge to main.
- **Implementation summary:** plan tasks 1-11 completed (Task 11 merged as 2201790): approval hardening, isolated clone at the approved SHA (`CreateAtCommitAsync`), emergency-stop integration, clone tree scan, trusted git and patch generation, tripwire (9 finding ids), promotable quarantine model with dual-hash approval gates, HTTP routes under `/v1/assistant/coding-tasks` and dashboard panel; the apply command is shown, never executed. Parallel task worktrees were used when files were disjoint; builds and gates were serialized in the shared worktree. Checkpoint A (security-reviewer, 78217e6..b88afb8): 0 Critical, 0 Important, 9 Minor; Batch B hardening committed. Token note: Task 10 cost about 226k implementation and 111k review tokens; invariants embedded in briefs reduce fix rounds.
- **Gated and verified on task/003c-approved-tasks (commit 2201790, merged):** gate RESTORE PASS, BUILD PASS (7.3s, 0 errors/warnings), TEST PASS (244.8s, 2448 passed / 0 failed / 6 skipped), smoke-panel PASS (76/76). Per-task review by code-reviewer (sonnet) with fix rounds.
- **Checkpoint B (done, APPROVE_WITH_FIXES):** findings I1 (tripwire OwnerReview findings lost on some terminal paths), I2 (Pause did not stop running coding tasks), M1 (job_assignment_failed / process_start_failed bypassed SettleStopped), M2 (ReadPatchOnce did not reject linked ancestors), M3 (autonomy EmergencyStop cancelled with `assistant_stop`). Fixed in dfed23f and 5d82012 (branch task/003c-cpb), merged as b8ab6cd; the fix diff was re-reviewed and the re-review is closed. Accepted residuals, deferred as follow-ups: Classify overloads cleanup, redactor DI, service to CodingTaskPatchReader full reuse.
- **Pause semantics (owner-approved):** Pause cancels running coding tasks with `assistant_paused` (HTTP 409) and kills their processes; queued tasks are held and run after resume; Stop, Offline and Error cancel queued tasks (`assistant_not_running`); emergency stop cancels with `emergency_stop_active`.
- **Gate on b8ab6cd, 2026-10-14** (`scripts/verify.ps1`): RESTORE PASS, BUILD PASS (0 errors, 0 warnings), TEST PASS (Failed 0, Passed 2470, Skipped 6, Total 2476). Supersedes the 2448-test figure above for the branch tip.
- **Pending:** merge to local main plus the gate on main. Manual PC checks (real login with --restricted, stdin-only prompt, DISABLE_AUTOUPDATER, Git Bash/APPDATA, pinned SHA-256 of installed claude.exe) recorded as NOT RUN pending owner sign-off.
- **Specification and plan:** `docs/superpowers/specs/2026-10-13-approved-coding-agent-tasks-design.md` (security review applied 2026-10-14); `docs/superpowers/plans/2026-10-14-approved-coding-agent-tasks.md`.
- **Status:** Verified on the task branch (checkpoint B done); merge to main pending.

## DEC-017 — Coding-task work root outside the data directory
**Date:** 2026-10-14
- **Decision:** Approved coding-task clones and work directories are created outside `RYZHUK_ASSISTANT_DATA` to comply with policy that denies nested writes under the data directory. Work root is `RYZHUK_ASSISTANT_CODING_WORK_DIR` (environment override) with default sibling directory `<data>-work`.
- **Discovery (PC test 2026-10-14):** During real-world PC testing of TASK-003c, every coding-task run failed with `patch_empty` because the clone was being created inside the denied data directory. Root cause: no explicit work-root specification.
- **Fix (merged 2026-10-14 as c1d704e):**
  - Work root now explicitly set via `RYZHUK_ASSISTANT_CODING_WORK_DIR` environment variable.
  - Default work root derived as `<data>-work` (sibling of data directory, not nested).
  - Data-root environment override automatically derives the work root as `<data>-work`.
  - Added `CodingTaskPaths.IsRootLinkFree()` to detect and reject symbolic links or junctions in the work-root path.
  - Reconciliation skips unsafe roots and audits with `task_root_unsafe` finding.
  - Specification updated: `docs/AI-CODING-AGENT-INTEGRATION.md` section 3.1.
- **Gated on main:** RESTORE PASS, BUILD PASS (0 errors, 0 warnings), TEST PASS (Passed 2498, Failed 0, Skipped 6, Total 2504).
- **Status:** Implemented, gated, and merged to main. PC test re-run pending owner sign-off.

## DEC-018 — Persistent event log with 30-day retention and structural redaction
**Date:** 2026-10-14
- **Decision:** Persistent event logging writes assistant-internal bus events to JSONL files organized by UTC date under `<data>/events`, with structural secret redaction and retention limits.
- **Implementation:** `EventLogStore` appends to `events-YYYYMMDD.jsonl`, skips `Restricted` event types, redacts structurally on a JsonNode tree (whole value of credential-named keys at any depth, `secret-patterns.json` rules on unescaped string leaves, nested JSON strings parsed; timeout or depth >48 drops the event), enforces 30-day retention and 200 MB cumulative size limit (deletes oldest file when exceeded), truncates payloads at 16 KB with `truncated` field.
- **Query API:** `GET /v1/assistant/events/history` accepts filters: `limit` (1–1000, default 100), `type` (exact or `*` prefix), `since`/`until` (ISO-8601 UTC), `correlation_id`, `actor_id`; returns memory-first then disk (max 31 files); 400 on invalid values.
- **Panel integration:** Filter row above event list in `/assistant` for type, since, until, correlation_id, actor_id.
- **I/O resilience:** I/O errors set `degraded` flag; do not block `Publish()`.
- **Verification:** Gate 2568/0/0; smoke 76/76; security-reviewer CHANGES (redaction on serialized text) → APPROVE.
- **Status:** Implemented and merged 7c4ec94; 2026-10-14.

## DEC-019 — TASK-011a: hardened git plumbing for approved patch commits
**Date:** 2026-10-14
- **Decision:** Approved coding-task patches are committed to a new branch `rz/<task-id>` using git plumbing (low-level commands: `read-tree`, `apply --cached`, `write-tree`, `commit-tree`, `update-ref`) on a private index, instead of `git worktree add` and linked-worktree metadata.
- **Rationale:** Avoid creating linked-worktree references in the owner's repository and enforce stricter isolation during the commit operation (no checkout, no hooks, no helper credentials, no GPG, no system/global git config).
- **Implementation:** Private index via `GIT_INDEX_FILE` in a task-scoped scratch directory under TaskRoot; the approved patch bytes are applied with `apply --cached`; `write-tree` is compared (constant time) with the approved `WriteTreeId` BEFORE `commit-tree` (parent = `BaseSha`); `update-ref` creates `refs/heads/rz/<id>` only against the zero sha (never overwrites). Hardening: empty hooks dir, fsmonitor off, `protocol.allow=never`, `GIT_NO_LAZY_FETCH=1`, `GIT_NO_REPLACE_OBJECTS`, `GIT_CONFIG_NOSYSTEM`, `GIT_TERMINAL_PROMPT=0`, fixed identity `Ryzhuk Assistant <assistant@ryzhuk.local>`. Order in `PromoteApprovedAsync`: gate re-check → commit → quarantine copy → `Adopted`; any failure triggers a conditional `update-ref -d` of our own commit in a `finally`.
- **Owner control:** The owner merges the branch manually (e.g., `git merge rz/<id>` or `git cherry-pick`). The assistant never merges or pushes. Merge with second approval is handled by TASK-011b.
- **Panel:** Adopted task shows branch and commit SHA in plaintext.
- **Verification:** Merged 4457c07 (2026-10-14); security-reviewer APPROVE after M1+4 low fixes (ref deletion on all exit paths, emergency-stop re-check pre-commit, filters/attributes tests, rollback on exception after commit).
- **Status:** Implemented and merged; TASK-011b (merge with second approval) remains todo.

## DEC-020 — TASK-009: required checks run only in container sandbox
**Date:** 2026-10-14
- **Decision:** Approved coding-task required checks (build, test, lint, etc.) are executed only within a container sandbox, never on the host system. If container runtime is unavailable, checks are marked `unavailable`.
- **Rationale:** The clone contains untrusted agent-produced code; executing it on the host poses a security risk. Container enforcement ensures all checks are sandboxed.
- **Implementation:** The allowlist command entry must have `sandbox:"container"` (not `host` or missing). No `network:"install"`. Allowlist entries gain an optional `id` field (assistant-local, grammar matches check IDs; unique per repository; schemaVersion unchanged). `POST /coding-tasks` accepts `required_checks` array of check IDs (optional; validated for grammar, duplicates, unknown IDs, non-sandboxed entries, non-literal arguments). Check execution happens in sequence after patch and path-scope validation, within the cloned tree root (no symbolic links). Timeout (default 600 s, max 3600), cancellation, and emergency-stop kill the container. Check status values: `passed`, `failed`, `timed_out`, `denied` (entry absent or no longer sandboxed at execution time), `unavailable` (container runtime missing), `cancelled`. A failed check creates an `OwnerReview` finding `check_not_passed:<id>` and blocks promotion. Output is redacted (max 4000 chars; `[output withheld]` if redaction is incomplete). Audit reports only check ID, status, exit code, and duration.
- **Site registry alignment:** Pending alignment of required_checks entries and IDs with the Ryzhuk site registry (RFC-020).
- **Verification:** Merged adfdf88 (2026-10-14); security-reviewer APPROVE after fixes.
- **Status:** Implemented and merged to main.

## DEC-021 — TASK-011b: merge rz/<task> to target branch with separate approval
**Date:** 2026-10-15
- **Decision:** Approved coding-task patches, committed to `rz/<task-id>` via TASK-011a, are merged to a target branch chosen by the owner through a separate HTTP request with a new approval kind.
- **Implementation:** `POST /coding-tasks/{id}/merge {target_branch}` calls `git merge-tree` to apply the approved commit's tree to the target branch without modifying working tree, index, or remotes. Conflict result: HTTP 409 `merge_conflict` with conflicting file paths (max 50, relative); no approval generated, no refs modified. Clean merge: generates a separate `coding_task.merge` approval with strict hash (task id, commit SHA, target branch name, target SHA, resulting tree ID); 202 returns real `approval_id` (not invented). On approval: re-verify that emergency-stop gate is still open, `rz/<id>` and target are unmoved and unchanged, resulting tree matches; then perform atomic CAS update-ref to commit the merge. Refuses: target branch checked out in any worktree (409 `merge_target_checked_out`), repository mid-rebase (409), repo defining custom merge drivers (409 `merge_driver_configured`), invalid or `rz/*` target names (400 `merge_target_invalid`). Never touches working tree, index, remotes, or performs push. Owner merges manually if target is checked out (e.g., `git merge rz/<id>`).
- **Plumbing hardening:** Uses `merge.default=text` for consistent behavior; shared `CodingTaskGit` context; no shell invocation; `protocol.allow=never`, `GIT_NO_LAZY_FETCH=1` on all calls.
- **Verification:** Merged 43d6351 (2026-10-15); security-reviewer HIGH (host code execution via custom merge driver) found and fixed, re-review APPROVE. Gate 3307/0/0, smoke-panel 82/82.
- **Status:** Implemented, verified, and merged to main. Fase 3 TASK-011b closed.

## DEC-022 — TASK-016: Failure Memory design with snapshot and retention
**Date:** 2026-10-15
- **Decision:** RyzhukAssistant maintains a structured failure history (table `failure_memory`, one row per repository_id+code) to identify recurring failure patterns and inform retry strategies without injecting failures into the prompt or changing the approval hash.
- **Design:**
  - One row per unique (repository_id, code) pair; `attempts` counter increments on each failure; `status` transitions to "recurring" after the first repeat.
  - Failure message is redacted: single line, ≤500 chars, fail-closed to "[redacted]" if redaction fails.
  - Retention: 180 days or 10,000 rows, whichever is exceeded first; cleanup applied on write.
  - Query API: `GET /v1/assistant/failures?q=<pattern>&repository_id=<id>&code=<code>&status=<status>&limit=<1–200>` (default limit 50; 400 without echo; owner command origin only).
  - New coding-task snapshots: up to 5 prior failures from the same repository (excl. `host_restarted`, `queue_full`) captured in `prior_failures` array in the coding-task DTO and visible in the panel ("Fallimenti precedenti in questo repository").
  - Snapshot timing: captured at submit, not injected into the prompt, to preserve the approval hash binding and avoid prompt-injection risk.
  - Error handling: store errors audit as `coding_task.failure_memory_error` (coding task outcome unchanged).
- **Deferred items (LOW):**
  - Mission failures (kind: research, etc.) are not yet structured or recorded.
  - LIKE query case-folding uses ASCII rules only; locale-specific collation deferred.
  - `solved` and `deprecated` transition rules not defined yet.
  - No migration test against a pre-016 database.
- **Verification:** Code review APPROVE; gate 3415/0/0; smoke-panel 82/82.
- **Status:** Implemented, verified, and merged to main. TASK-016 closed; Fase 3 continues.

## DEC-023 — TASK-017: Experiment verdict trust model (candidate-tree benchmarks, harness tripwire, security non-compensable)
**Date:** 2026-10-15
- **Decision:** Self-improvement experiments produce an advisory verdict based on benchmarks run against a candidate code commit. The verdict is never binding and owner approval is mandatory for all promotions, regardless of the verdict's recommendation.
- **Benchmark trust:**
  - Benchmarks run in a sandboxed container on a fresh clone of the candidate commit's code.
  - `benchmarks_trust: "candidate_tree"` signals that benchmark definitions themselves come from untrusted (candidate) code and can be forged to show false success.
  - Verdict `promotion_eligible` only if all required checks pass, no regression detected, and every security benchmark returns `Pass` status (never averaged; a missing gate check blocks eligibility).
- **Harness security (tripwire, not catch-all):**
  - Harness file-path list (Benchmarks/, tests/, build projects, allowlist) is conservative and incomplete; new types of code changes (startup hooks, code generators, shared libraries) may escape detection.
  - Harness diff unavailable = fail-closed (no promotion without harness verification).
  - Follow-up: security probes should be sourced from the BASE tree, not the candidate tree; until then owner review is the control.
- **Non-compensable security:**
  - No security verdict can be reversed by score or other metric. A failed security benchmark or a detected harness modification blocks promotion unconditionally.
  - `security_harness_modified` blocks eligibility and requires owner investigation; it is never auto-promoted.
- **Owner approval mandatory:**
  - Promotion (TASK-018, not yet implemented) will always require a separate owner approval.
  - Verdict `promotion_eligible: true` is advisory and does not trigger automatic promotion.
  - Owner decides approval based on verdict, harness flags, code review, and risk tolerance; verdict alone is insufficient.
- **Only Adopted tasks qualify:**
  - Coding tasks must reach `Adopted` state (approved patch, committed to `rz/<id>`) before they can be submitted as experiments.
  - Non-Adopted tasks are rejected with `experiment_task_not_ready`.
- **Benchmark output constraints:**
  - Benchmark JSON output must fit within the 4000-character tail limit for `output_tail` (common with required_checks). Oversized output is truncated; excess is never used for verdict calculation.
- **Verification:** Security review MEDIUM (forgeable candidate benchmarks, project files missing from harness) + 4 LOW fixed, re-review APPROVE. Gate 3762/0/0.
- **Status:** Implemented, verified, and merged to main. Fase 4 TASK-017 closed; next TASK-018 (promotion with mandatory owner approval and rollback via revert).

## DEC-013 — Phase 0 (stabilizzazione) completion
**Date:** 2026-10-13
- **Decision:** Phase 0 "stabilizzazione" stabilization is verified complete with documented evidence and known open items carried forward to Phase 1.
- **Verified facts:**
  - Release build fixed and green; local main merged origin/main 50a40c4 (commits 8a6b532, ce87e7d).
  - Test isolation: SSE host-process tests use temp missions dir (AssistantDataPaths missionsRootOverride); new CapabilityGateway tests for emergency stop and audit ledger (a5f7ed2).
  - `scripts/verify.ps1` gate: 658 passed, 0 failed, 29 skipped of 687 (verified 2026-10-13).
  - Panel SSE headers: `/events` and `/graph/events` subscribe before headers, send initial `: connected` + flush; "In ascolto" displays immediately. Verified by headless Chrome on isolated temp data (1366px and 390px: no scroll, no errors) and EventsSseHeadersTests (1d15667, e03cb52).
  - Dev safety: guard hook `.claude/hooks/guard-dotnet.ps1` blocks host without temp RYZHUK_ASSISTANT_DATA (def123d).
  - CI Android: removed obsolete `tools` package (501bc5e) — not yet pushed/verified on GitHub.
- **Known open items → Phase 1:**
  - Claude CLI probe fails on Windows npm install (needs `claude.cmd`) → TASK-003.
  - Codex CLI not installed on this PC (fail-closed).
  - Environment inventory RAM/GPU/drivers "Sconosciuto" → TASK-004.
  - Self-assessment single benchmark (non-blocking) → TASK-002.
- **Next order:** TASK-003, TASK-004, TASK-005, TASK-002.
- **Status:** Phase 0 closed; Phase 1 ready.

## DEC-024 — Docs process: single status source, no per-task docs-sync (2026-10-15)

Owner-approved (improvement package B). `docs/ROADMAP.json` is the single authoritative status source; `scripts/status.ps1` renders it into `docs/PROJECT_STATUS.md` and a "Stato" header in `NEXT.md` (between `<!-- status:begin -->` / `<!-- status:end -->`, `-Check` for gates), and `scripts/check-docs.ps1` enforces valid UTF-8 and a parseable ROADMAP. The per-task `docs-sync` step is dropped: the implementer updates its own task section and ROADMAP entry, the coordinator runs `scripts/status.ps1` after merge; `docs-sync` remains only for cross-file realignment on request. Mandatory reading is cut to the active `NEXT.md` task and the latest `docs/AI-HANDOFF.md` section. `NEXT.md` (257 to ~50 lines) and `docs/AI-HANDOFF.md` (411 to ~46 lines) were slimmed by moving the old text verbatim to `docs/archive/*-until-2026-10-15.md`; stale ROADMAP statuses fixed from git evidence (021, 022b, 028, 030 merged). Invalid UTF-8 bytes in `NEXT.md` were re-encoded.

## DEC-025 — TASK-042: autonomous spending only within owner-set limits (2026-10-15)

Owner decision, replacing "mai pagamenti autonomi" in the TASK-042 roadmap summary: the assistant may pay autonomously ONLY within limits the owner has set (per operation, per day, per month, per project); above a limit it asks for approval (asking is not a block). Limits exist only as owner-configured settings, never as a value in code; the seeded default is mode `within_limit` with every limit at 0 EUR, so every spend asks until the owner sets limits. The settings change only through the owner-authenticated `PUT /v1/assistant/budget/settings` (no chat action or tool writes them) and every change is audited with old and new values. TASK-042a records and decides only: no payment provider exists, so no money moves; the evaluator (`BudgetService.EvaluateSpend`) returns allowed / requires_approval / denied. Per-action mode: `ask_always`, `within_limit`, `no_confirm`, `forbidden`.

## DEC-026 — TASK-045d: web search provider = local SearxNG (2026-10-16)

Supersedes the 045b "provider none / pending decision". The owner delegated the choice ("scegli tu il migliore") to the coordinator, who chose a local SearxNG instance (Docker, bound to 127.0.0.1, no account, no API key, pinned image tag). The provider is off by default (`Research:Search:Provider=none`); `Research:Search:BaseUrl` must be loopback or the host refuses to start. A SearxNG outage fails the run with `search_provider_unavailable` (audited in `research.run.finished`). Result URLs are untrusted and still pass through `SafeWebFetcher` SSRF rules; titles/snippets are discarded. Brave Search API stays an optional future keyed provider behind the `ISearchProvider` seam, only if the owner supplies a key. Ops: `docs/operations/searxng.md`, `deploy/searxng/`.

## DEC-027 — Local brain, external executors (2026-10-16)

Owner decision (full text in `docs/archive/vision/MIGLIORAMENTI-2026-10-16.md` §0). The local Ollama model is the brain: memory and rules, routing, choice of the executor, confirmations and approvals, short summaries, structured extraction, deterministic checks of results, talking to the owner. It does NOT try hard tasks first: long reasoning, code, deep research, quality writing and complex plans go to external executors (Claude Code, Anthropic/OpenAI APIs, Codex). Missing keys or subscriptions become a request to the owner with cost and benefit; without them the assistant uses what exists.

Consequences (EXEC1a): one `IExecutor` registry (`Core/Executors`) with a standard task package (goal, minimal memory context, success criteria, budget, result schema). Every execution passes the PolicyEngine and, for per-use executors, the shared spend gate and BudgetService with the same approval threshold as the strong model gateway; subscription executors (Claude Code, Codex) reuse the coding-task approval and sandbox. API keys live ONLY in `InfrastructureCredentialStore` (`anthropic.token`, `openai.token`), go into one request header, and are never in a prompt, log, audit event, artifact or panel JSON; a missing key makes the executor unavailable ("chiave mancante") and no request is sent. Audit lines carry ids and cost only. The panel gets a read-only "Esecutori" section. Complexity router and structured output schema are EXEC1b; fallback between executors is EXEC2; MCP is MCP1.

Consequences (EXEC1b): `Chat/TaskRouter` decides before any work, by whole-word keywords (code, research, planning, review, long writing); only the owner reaches an executor through `ExecutionService.RunBestAsync`, a non-owner or a missing/refusing executor gets a fixed notice and the local model never attempts the work (also for intent obiettivo). A goal over 8000 characters is refused and an over-long memory block omitted, never truncated before the secret scan. Local JSON calls (`ChatModelInvoker.CompleteStructuredAsync`) send a JSON schema, temperature 0, validate and retry once. Known trade-offs: only bare verb forms match; owner keywords confronta/progetta/strategia/architettura/pianifica now take the executor route before the strong-model hints.

## DEC-RAMCUT1 — verify.ps1 restore/build use 2 MSBuild nodes (2026-10-16)

`scripts/verify.ps1` passes `-maxcpucount:2` to restore and build (override `RYZHUK_VERIFY_MAXCPU`, disable `RYZHUK_VERIFY_LOWRAM=0`): measured MSBuild-node RAM at build peak 840 -> 290 MB (whole build incl. shared VBCSCompiler about 1.7-1.9 -> 1.1-1.3 GB) for about +0.3 min. GC env vars and xunit `maxParallelThreads` 2/3/4 gave no lower test peak (about 1.0-1.3 GB testhost tree, noisy) and 35-120% longer runs, so they stay unchanged. No test removed or skipped.

## DEC-028 — Opportunity definition delegated to the coordinator (2026-10-16)

The owner delegated the definition of "opportunity" and of the try-and-learn loop ("Definisci tutto tu… deve trovare lui quelle più interessanti e provare") and then removed all coordinator-set limits ("Tu non impostare nessun limite. Insegnerò io il buon senso secondo le mie regole"). Full text: `docs/vision/OPPORTUNITA-ED-ESPERIMENTI.md`. TASK-045e implements the register, the deterministic score (cashed 90-day revenue x probability / (cost + owner hours x 15 EUR), adjusted by time to first euro, fit and risk) and the scout. No threshold, exclusion or cap is set by the coordinator; the only fixed floor is the legality check (no illegal acts, no deception), implemented as a pluggable `IOpportunityRuleCheck` so the owner rules register (047a) adds checks without code changes to the register. Scout input is untrusted (SEC1): web text only through `QuarantinedExtractor`, evidence links taken from the research report, never from the model, at least two distinct domains, research questions are fixed templates. The scout never contacts anyone, spends or signs up.

## DEC-029 — Multi-model AI team with one orchestrator (2026-10-21)

Owner-approved plan (`docs/process/PROC-TEAM-PIANO.md`, guide `docs/process/SQUADRA.md`, rules `docs/process/PROCESSO.md` §13). One Opus orchestrator is the only agent that talks to the owner; deterministic coordination stays in bots (a single `rt` front end over the existing scripts and `stato.py`, no AI middle managers). Three accounts, about 150 USD/month: Claude Max 5x (orchestrator, Sonnet implementers for security-sensitive areas, Opus security review), DeepSeek API prepaid with a cap (implementer for ordinary work, run inside Claude Code through DeepSeek's Anthropic-compatible endpoint), ChatGPT Plus (Codex as the independent cross-family reviewer, so DEC-005 is no longer Claude reviewing Claude). Google, OpenRouter and Copilot are excluded to keep the account count low; Max 20x only if the ledger shows frequent limit hits. Executors never ask questions mid-task (report `BLOCKED`), every launch has a turn cap, timeout, watchdog and cost cap, every failure carries a fixed cause code, and a retrospective every 5 closed tasks proposes at most 3 measurable improvements that are reverted if they do not help. Priority is the product: after SETUP-1/SETUP-2 the team returns to the open tasks in `docs/ROADMAP.json` (025, 026, 027, 033, 045-048), routing per slice: security-sensitive slices to Sonnet, ordinary slices to DeepSeek; the DeepSeek pilot is the first ordinary slice, chosen in SETUP-2. Status: rules and guide written; `rt`, engines and Codex review are proposed (SETUP-1), not implemented.

## DEC-030 — Agent levels and game mechanics (2026-10-21)

Owner idea: every agent earns levels and experience, and the whole system works like a video game that rewards the best result in the least time. Design (`docs/process/PROC-TEAM-PIANO.md` §12b-§12c, rule R14 in `PROCESSO.md` §13): the scored unit is the pair role x engine; XP is computed only by the bot from recorded facts (size x importance base; first-pass bonus; speed and efficiency bonuses only when gate and review pass first time; penalties for own gate failures, scope violations, failed tasks and regressions found after merge, shared with the reviewer who missed them; no penalty for causes outside the agent, such as an ambiguous brief or a provider rate limit). A model cannot be motivated across sessions, so continuity comes from a ~300-token character sheet (level, XP, streak, top 5 lessons from its own failures) injected into every fresh mission; long-lived sessions are rejected because they grow cost and degrade quality. Levels change slice size, routing priority and extra checks only, never the gate, the security review or owner approvals. Game framing (visible bounty, streaks, achievements, rare duels between engines, monthly leaderboard, self-assessment) is kept only if an A/B over the first 20 missions improves first-pass rate, rounds, cost or time. Status: proposed, part of SETUP-1; not implemented.

## DEC-031 — Stronger agent models and the /resoconto usage report (2026-10-22)

Owner request: strengthen the subagents with a stronger model and better configuration, and compare the old and new setup in real use on demand (`/resoconto`). Change (`.claude/agents/*.md`): implementers (dotnet, panel, script), `scrittore-test`, `riparatore-test` and `revisore-codice` move from Sonnet to Opus; reviewers run at effort xhigh; `esploratore` and `sincronizzatore-doc` move from Haiku/low to Sonnet/medium; implementer and repairer turn caps 60 -> 80, reviewer caps 40 -> 60 (two xhigh reviews hit 40 on 2026-10-22). SECFIX-JOB1 (2026-10-22, coordinator under the sprint authorisation): on Windows a failed Job assignment now fails closed for every process starter, not only requireJob callers. Every writing agent gains the rules learned this sprint (local WIP checkpoint commits and a running report because the cloud container restarts; root cause before any retry/sleep/timeout change; self-review of the diff against the brief before reporting); reviewers must trace each finding to file:line and check every acceptance criterion has a regression-catching test. Trade-off: Opus spends the Max 5x quota faster; the comparison is measured, not assumed: `scripts/agent-usage.ps1` reads the local Claude Code transcripts and groups subagent runs by agent x model (runs, success, turns, tokens, duration), and `/resoconto` turns it into an Italian report. Revert if the report shows no quality gain for the extra quota. DEC-005 still holds (author and reviewer are different agents); cross-family review arrives with Codex (DEC-029). Status: configuration implemented; report script pending review.

## DEC-032 — Rules and skills learned during development (2026-10-22)

Owner request: look for ways to improve the agents and the work, and create skills and rules while developing. Evidence from the 2026-10-22 sprint: three agents and two reviewers hit their turn cap without delivering a report; one implementer wrote tests after the code with no red-first evidence; Windows CI failed repeatedly on a handful of test patterns (live-file reads, data-root deletion, audit-breaking fixtures, -shm reads, racy fake clocks); the coordinator repeated by hand CI log triage, task integration and the review/fix loop. Changes: hard turn budgets in every writing and reviewing agent (deliver at cap-15, WIP commits, running report file); red first as evidence (a quoted red line per criterion or a reverted mutation); `.claude/rules/tests.md` section "Windows CI patterns"; brief templates carry a Checkpoint line; three coordinator skills (`ci-triage`, `integra-task`, `ciclo-revisione`); `scripts/lint-agents.ps1` aligned with DEC-031 (caps 80/60/40, effort xhigh allowed); TOOLS1 adds `scripts/ci-failures.ps1`, `scripts/integrate-task.ps1` and two `lint-tests.ps1` rules enforcing the Windows patterns. Measured by the next `/resoconto` (share of runs ending at the cap without a report, review rounds per task). Status: implemented on branch, pending review.

## DEC-033 — GitHub Actions cost control (2026-10-22)

Owner received a 50 USD GitHub charge. Measured from the repository: October used ~5,755 Windows and ~1,822 Linux job minutes (Windows counts double on private repos, so ~13,300 billable minutes against 2,000-3,000 included), almost all on 2026-10-20..22, because every commit ran twice (push + pull_request) and the Windows suite takes 1-2 h. Owner decision: Windows only on the PR, once, before the merge. `quality.yml`: pull_request runs Linux on every update and Windows only when the PR has the label `windows` (added by the coordinator right before the merge, `integra-task` skill); push runs only on `main`, Linux only. `secrets.yml`: push only on `main`. Coordinator batches tasks into few pushes. Required check names are unchanged; a skipped Windows job reports "skipped", so the label step is the gate. Superseded the same day by the owner ("non consumare piu' credito su GitHub"): every workflow (quality, secrets, Android) runs only by hand (`workflow_dispatch`), never on push or pull_request; the coordinator never dispatches a workflow, verifies locally with `scripts/verify.ps1` (free) and spends GitHub credit only on an explicit owner request. The `main-protetto` required checks therefore need an owner decision (dispatch by hand before a merge, or remove them while the minutes are exhausted). Status: implemented on branch, pending PR.

## DEC-034 — Process v2 documents and switch preparation (2026-10-23)
`docs/process/PROCESSO.md` gains sec. 15 (process v2) and a note that it supersedes the 2026-10-18 version; `scripts/gate-tier.ps1` and its self-test are retired (the legacy `close-task.ps1` always runs the full gate; `rz batch` keeps an optional injected tier classifier and the reviewer router decides the security area); `ryzhuk-task`, `ciclo-revisione`, `integra-task` and `AGENTS.md` aligned (one integration route, scripts before AI, the six agents); `docs/AI-HANDOFF.md` has GENERATED markers and `check-docs.ps1` runs `rz docs --check` by default. Arming the `rz` modules, switching off the old scripts, retiring `RyzhukGateIdle`, `process_version: 2` and making `rz batch merge` the default of `close-task.ps1` stay owner decisions, not done.

## DEC-035 — Owner interview import (2026-10-25)
Four owner-supplied documents (interview Q&A, unified design, design document, sources handoff) stored unchanged under `docs/sources/intervista-2026-10-25/` and integrated as a delta in `docs/PROGETTAZIONE_RYZHUKASSISTANT.md` sec. 24. Precedence: security/permissions, latest explicit owner decision, this file, authoritative specs, historical plans; task status only in `docs/ROADMAP.json`. Flagged, not resolved: "last cent" spending permission vs operating-reserve guard (needs an owner choice before any new limit). Requirement-to-code gap matrix is proposed, not started. Status: proposed, no runtime evidence.

Update 2026-10-25 (DEC-035 follow-up): the 6 divergences between the interview and the spec were decided one by one by the owner (consciousness behaviour, budget reserve as warning, hybrid approvals, hybrid verification, hybrid experiments, hybrid self-improvement); recorded in spec sec. 24.1. 43 missing decisions added in sec. 25. 5 ambiguous points remain open (sec. 24.2). Status: proposed, no runtime evidence.

Update 2026-10-25 (DEC-035 follow-up 2): the 5 ambiguous points were decided by the owner (global budget, keep all data organized, offline commands refused, autonomous marketing/contacts within rules, autonomous investments within budget); recorded in spec sec. 24.2. Status: proposed, no runtime evidence.

## DEC-036 — Panel «Strumento» redesign (2026-10-29)
The owner approved a new design for the `/assistant` panel (PR #87, merge 26d8619): spec `docs/superpowers/specs/2026-10-29-pannello-strumento-design.md`, reference prototype `docs/design/pannello-strumento/` (rebuilt and checked by its `verifica.js`; skill `prototipo-pannello`). Choices recorded there: chat («Filo») in the foreground with lenses opened on demand instead of a dashboard; a live «Nucleo» (network, communications, memory) drawn on canvas; a crisp linear visual system (no blur, no shadows, no radial gradients) with tokens in spec §7 and the module contract in §6; the owner can watch the assistant without it seeing the observation (panel reads produce no event, context or memory entry visible to the assistant, while interventions stay visible and audited; spec §5.4 and §10, delivered by slice P7 with tests); every advanced function sits on an existing endpoint, the missing data is marked [NUOVO] in spec §9. Delivery is 17 slices in roadmap phase `fase-12` (PANEL-P1..P17), in order, run by the coordinator through `ryzhuk-task`; P1 plan in `docs/superpowers/plans/2026-10-29-pannello-p1-ossatura.md` (fonts inlined as `data:` under the CSP `font-src data:` instead of a new `/assistant/fonts` route, so the only unauthenticated route stays `GET /assistant`). Slices P7 and P9 touch observation and captured content and need `revisore-sicurezza`. Status: proposed, no runtime evidence.

Note 2026-10-30 (AUDIT1): the number DEC-036 was also given, on other branches, to the Broker chain decisions (commit `c2ca6341`, never merged) and to a TOOLS3 draft (`3662a74c`). This entry keeps DEC-036 for the panel; the Broker chain decisions are recorded as DEC-039.

## DEC-039 — Broker chain decisions taken by the coordinator (2026-10-29, recorded 2026-10-30)
Text of commit `c2ca6341` (branch `worktree-nobatchblock`, not merged), first written as DEC-036, which was already the panel decision above. Owner delegated these decisions to the coordinator. (1) The Broker starts the Core with CreateProcessAsUser and hands the key only to the child on a handle created before start; module check stays detection only; this task precedes the B5 wiring (review BROKERSVC1B, env/PEB bypass). (2) The 601-line diff of BROKERRECOV1 is accepted (cohesive, full independent security review); the 400-line cap applies to new tasks. (3) Text over 64 KB in CMDRISK1 is ReducesSecurity (fail-closed). (4) Integration moves to a Linux cloud integrator plus a local Windows window for Slow classes (no GitHub minutes, DEC-033); PROCESSO.md sec. 5/6 changes only through a normal reviewed task. Alias: every "DEC-036" reference outside the panel (src/Ryzhuk.PrivilegedBroker, `CommandRiskClassifier.cs`, `scripts/win-slow-window.ps1`, tests, `docs/cloud-reports/BROKERSPAWN1.md`, `docs/cloud-reports/PROCCLOUDINT1.md`) means DEC-039. Status: decided, no runtime evidence.

## DEC-040 — Owner decisions on the spec↔code audit (2026-10-31)
The owner reopened development on 2026-10-31, starting with AUDITFIX1. They then decided the open points of `docs/audits/SPEC-CODE-AUDIT-2026-10-30.md` one by one in an interview. (1) GAP-S6: `Authority.ConfirmIrreversibleExternal` stays switchable by ConfigPatch, unchanged. (2) `self_improve_stable` follows RFC-008: it cannot be set Off, and every use stays require_approval plus snapshot (task SELFIMPROVE1). (3) `shell.run` and the critical tools stay On with no confirmation, as the RFC-008 sec. 5 table says; the D8 summary line "critical tools OFF" gets a correction note (SPECNOTES1). (4) PATCH/DELETE `/memory/{id}`: owner only, with a snapshot of the memory taken before the change so «Dimentica» can be undone; agents and models keep 403 (MEMFORGET1). (5) API models (OpenRouter, DeepSeekApi) do research only and the local model decides, as spec 07 says. A provider-vs-role guard rejects an API model as primary of a deciding role, fail closed (APIROLE1, after AUDITFIX1A); the Local Setter is still to be designed. (6) These spec texts are superseded by the code and get dated notes: isolated clone instead of worktree, SVG graph instead of Cytoscape, net10.0 with only the Tray on net10.0-windows, 8 panel lenses. This was the coordinator's recommendation, which the owner asked for («Consigliami tu») and can reverse (SPECNOTES1). (7) Android stays frozen (ADR-065) and stays in the repo. (8) GAP-S4: the `<path>` matcher keeps accepting the worktree root (`git add .`); a test pins the behaviour (PATHROOT1). (9) RFC-008 "truncated at line 181" was wrong: the file has 241 lines with sec. 8 (line 183), 9 and 12. The audit counted with `Measure-Object -Line`, which skips blank lines. The sec. 8 panel tabs are audited separately (AUDIT2). (10) Phase 5 is reopened for Peer 1.2 signed on the wire (PEER12WIRE1). The PANEL-P1a..g slices are ported from their old branches to main one at a time (PANEL-P1 in progress). Status: decided, no runtime evidence.

## DEC-041 — Owner decisions on the SELFIMPROVE1, AUDITFIX1C and DOCSYNC6B open points (2026-10-31)
(1) SELFIMPROVE1: refusing Off for `self_improve_stable` answers **422** `validation_error` (not 400), the same contract as an unknown permission; the code in `main` already does this. (2) AUDITFIX1C: the owner asked for the real enforcement, not only the deny: «bisogna creare il pezzo di conosce e svilupparli funzionanti ovviamente». Each permission in `PermissionCatalog.NotYetEnforced` (`delete_files`, `browser_control`, `repo_read`, `git_commit`, `memory_read`, `memory_write`, `memory_delete`, `self_improve_experimental`) plus `governor_manage` gets a real enforcement site at the operation it guards, with tests, and leaves the marker; until then the fail-closed deny stays. The panel stops showing a not-yet-enforced permission as "on" (task PERMREAL1, spec first, approved by the owner). (3) Batch rule «batch as soon as 2 tasks are approved» (DOCSYNC6B open LOW): the batch is always the integration batch (one full gate, then the PR to `main`), and the RAM guard of PROCESSO §4 still applies: below 5 GB free the coordinator frees RAM (`ram_trim.py`) and then starts, never skipping the check. This was the coordinator's proposal, approved by the owner («Approvo la tua proposta»). Status: decided, no runtime evidence.

## DEC-042 — Memory: never delete, separate memory database (owner-approved 2026-10-31, recorded 2026-11-20)
The owner approved the memory design `docs/superpowers/specs/2026-10-31-memoria-design.md` on 2026-10-31. Two decisions from its §2 are recorded here verbatim.
- **D6:** "Dimentica" **does not delete**. It archives the record and hides it from recall. The record is kept forever and can be restored. **Never delete anything.** The "forget forever after 30 days" option of the draft is dropped.
- **D7:** Separate database file `memoria.db` (decision delegated to Carlo; chosen for backup, move to the Mac Studio and per-level encryption).
Consequence: MEMFORGET1 is re-scoped to shared-memory archive/patch, which needs an RFC-009 contract; the new roadmap tasks are MEMLOCAL1 and MEMARCH1. The panel memory view of the 2026-10-29 spec is superseded (dated pointer notes added, text unchanged). Status: decided, no runtime evidence.
## DEC-043 — Cloud integration path (owner 2026-11-20, recorded 2026-11-20)

Owner preference "ogni task finita va unita a main" and owner answer of 2026-11-20 ("un branch per task" for unfinished work). In the cloud Linux container, where `close-task.ps1 -Push` and `publish-main-pr.ps1` need Windows PowerShell: reviewed tasks are squash-integrated with `integrate-task.ps1` (no `-Push`) into `task/<batch>`, published only with `scripts/cloud-push-task.sh` (gitleaks scan of origin/main..HEAD and plain push of the same sha), and merged into `main` through a PR (PR #132, #133). Unfinished work is pushed one `task/<id>` branch per task. Supersedes nothing; PROCESSO.md §6 cites this entry.

## DEC-044 — Every error is recorded at once with the rule that prevents it (owner 2026-11-20)

Owner: "qualsiasi errore che viene fatto deve essere segnato con la sua soluzione per non farlo più accadere in futuro". Every error (coordinator, implementer, or found by a reviewer) is recorded in the same turn it is understood and fixed: code defect classes in `docs/process/RECURRING-FINDINGS.md`, process/command/tool errors in `docs/process/LEZIONI.md` via `scripts/lessons-add.ps1`. Agents report `ERRORE: <cause> -> <rule>` lines (or `ERRORE: nessuno`); only the coordinator writes the files. A recorded error that repeats becomes an automatic check. Rule text: PROCESSO.md §3; brief head: `docs/process/briefs/TESTA.txt`. Tightens PROCESSO.md §16 step 7 (previously end of block only).

## DEC-058 — GitHub moves to volog99/vral; free Actions on every pull request (owner 2026-12-01)
The owner created `volog99/vral` as the new repository, asked to keep it «ordinato in modo maniacale» (one branch per task, merged into main and deleted at once; GitHub's automatic deletion of merged branches is on) and to use only free Actions. The repository stays public (owner answer 2026-12-01), so GitHub-hosted standard runners, Windows included, cost nothing: `quality` (Ubuntu and Windows) and `secrets` now run on every pull request into main (`secrets` also on pushes to main), which gives the Windows test run the cloud sessions could not do. Supersedes DEC-033 for this repository. Guard rails: no paid or larger runners, no trigger on every branch push, and if the repository ever becomes private the triggers are revisited before anything else (private minutes are capped, Windows counts double).

## DEC-056 — Reuse ignores licences: personal use only (owner 2026-11-28)
The assistant is never distributed, only used by the owner, so licence terms are not a reason to discard reusable material (projects, libraries, code, data) in the reuse research (DEC-049). Supply-chain safety still applies to anything brought in: pinned version, known maintainer/source, no telemetry or unexpected network use, gitleaks and SBOM in the gate; a new runtime dependency is still named in the reuse file and in the slice report so the owner sees it.

## DEC-055 — Panel redesign «pannello chiaro» approved (owner 2026-11-28)
The owner approved the interactive preview `docs/design/pannello-chiaro/anteprima.html` and asked for an «ultra interactive and simple» panel with explanations everywhere and no feature removed. Spec: `docs/superpowers/specs/2026-11-28-pannello-chiaro-design.md` (slices PC1-PC10; PANEL-P4B and PANEL-P13 fold into PC9 and PC10). Build after the owner-PC acceptance run (COLLAUDO1) or after the weekly usage reset (Friday 4/12 16:00).

## DEC-054 — Emergency stop engages before its audit records (owner 2026-11-28)
Owner answer, asked by the coordinator on 2026-11-28 after TRAYSTOP1 (`docs/cloud-reports/TRAYSTOP1.md` on branch task/TRAYSTOP1): `EngageEmergencyStop` wrote 3-4 fsynced audit records under the global lock before setting the stop flag, so on a very slow disk the stop answered after the tray's 5 s deadline (the stop still engaged; the tray showed «Esito sconosciuto»). Decision: for the emergency stop only, the flag is set and running work is stopped FIRST, then the audit records are written; if writing them fails the assistant stays stopped (stopping is the safe side). This is a named exception to the «side effect before its audit» rule; every other action keeps audit-first. Implementation: TRAYSTOP2 (red test under injected slow audit writes).

## DEC-053 — Previous memory values only with local models; week plan until Friday 4/12 (owner 2026-11-27)
Owner answers of 2026-11-27: the «Prima:» lines that show the previous value of a corrected memory (FEATM4) are used only when a local model on the owner's PC answers; external/API models and executors get only the current value (fail closed when locality is unknown). Owner: «riprendi il lavoro ma organizzati per sfruttare l'utilizzo settimanale terminandolo prima di venerdì»: plan `docs/superpowers/plans/2026-11-28-settimana-batch.md`, coordinator rounds every 4 hours (one-shot reminders re-armed each round), child cloud sessions per task, no new launches after Friday 4/12 09:00 UTC.

## DEC-052 — Audit witness inside the existing Broker, no phone witness (owner 2026-11-27)
Owner answers, asked by the coordinator in the session of 2026-11-27, on the AUDITANCHOR2 spec (`docs/superpowers/specs/2026-11-27-testimone-registro-design.md`, branch task/AUDITANCHOR2S2): D1 the audit witness lives inside the existing privileged Broker (instead of the recommended separate least-privilege service; kept to a narrow pipe verb that stores and returns the anchor); D2 no phone witness (phase 2 dropped); D4 Health warns at 15 min without a witness and turns red at 24 h (security consumers still fail closed at once); D6 one-time admin install with a fresh proof, opt-in. D3 (checkpoint every 30 s and right after security actions), D5 (no TPM now) and D7 (linear proof) follow the spec's proposals, decided by the coordinator under DEC-050; the owner may revisit them.

## DEC-051 — PERMREAL1 spec approved with the owner's answers to D1-D7 (owner 2026-11-27)
Owner answers, asked by the coordinator in the session of 2026-11-27: the spec `docs/superpowers/specs/2026-11-27-permessi-reali-design.md` (branch task/PERMREAL1S, revisore-sicurezza APPROVE in round 3) is approved with the proposals for D1 (delete_files and browser_control stay "not yet available"), D2 (governor_manage joins the marker), D3 (sites check "permission on + mode" only), D4 (in locked/safe_mode the owner can no longer write memory or commit; in emergency_stop and paused memory reads stop too), D5 (an approved rollback is never blocked by git_commit; still stopped by emergency stop, audited) and D7 (inScope true declared for now). D6 differs from the proposal: when memory_write is off and learning from chat stops, the assistant tells the owner once in chat, in plain Italian, why (plus the per-turn audit record). Implementation: slices PERMREAL1A-G, each with revisore-sicurezza.

## DEC-050 — Autonomous day BATCH1127 and plain-language messages to the owner (owner 2026-11-27)
Owner: «in totale autonomia e con il massimo della fantasia, migliora assistente ... sistema e ordina ... tutta la documentazione ... sfrutta i subagenti» and «devi parlare come se davanti a te hai un ragazzo che non conosce i tecnicismi informatici». For BATCH1127 the coordinator approves the small specs of the day itself (with an independent reviewer per task, DEC-005 unchanged); plan `docs/superpowers/plans/2026-11-27-batch1127-autonomia.md`. Every message to the owner (chat, reports, Telegram) uses plain Italian without jargon; a needed technical word is explained in the same sentence. Rule text: `docs/process/COMUNICAZIONE.md` (COM9).

## DEC-049 — Mandatory deep reuse research before every spec and every task (owner 2026-11-24)
Owner rule for the design and development process: when a spec is created, and again before each task starts, a thorough online research looks for material to reuse (whole or partial projects, files, code, tests, data, anything that saves time, tokens and money). The result is written to `docs/process/riuso/<ID>.md` (template `docs/process/riuso/MODELLO.md`, skill `ricerca-riuso`), even when nothing is found; `scripts/plan-brief.sh` refuses to build a brief without it. No new external dependency: copy and adapt code instead; a dependency is proposed to the owner only when its impact is high and measured. Rule text: `docs/process/PROCESSO.md` §16 step 2.
Owner: «o alla creazione della spec o prima di avviare una task fai fare una ricerca online molto approfondita per trovare materiale da riutilizzare ... Ma non creare dipendenze esterne, solo se realmente di alto impatto me le proponi».

## DEC-048 — Trust engine: fresh per-operation proof to loosen rules or replace the duress phrase; coerced-session 428 accepted (owner 2026-11-23)
Two owner decisions raised by the TRUST10B1 security review:
1. Loosening the zone rules and setting or replacing the duress phrase always need a fresh proof bound to that operation (operation signature, A+B), even when a panel session already holds L3. A live or stolen session alone can no longer queue them.
2. Under duress, a coerced panel session that would normally get 202 gets a 428 instead (the lockdown raises proofs; any proof then fails silently). The owner accepts this visible difference; no fake acceptance queue is built. DEC-046 stands as is.
Owner: «Sì, prova per ogni operazione» and «Accetta il rischio». The plan's ZoneDefaults rows for rules/Loosen and the duress phrase are superseded on point 1.

## DEC-047 — Trust engine: setting the duress phrase always answers the same way (owner 2026-11-23)
Owner decision raised by TRUST10B1: the plan answered 204 for a first duress phrase (applied at once) and 202 with a pending id for a replacement (applied after the wait), so whoever holds the owner's phone or panel could learn whether a phrase already exists. Decision: both cases answer 202 with a pending id and the same body shape; the first phrase is still applied at once behind the scenes. The plan's TRUST10 table is superseded on this point. Test: first set and replacement give equal status and equal body shape.
Owner: «Risposta sempre uguale».

## DEC-046 — Trust engine: the 428 shows the normal requirement under duress (owner 2026-11-22)
Owner decision raised by the TRUST9B security review: during a duress lockdown (duress PIN or phrase) the engine raises the requirement of every cell, and the 428 "proof required" body would show that raised any_of/min_level, so a coercer comparing two answers learns of the duress. Decision: under duress the 428 body shows the same requirement as without lockdown; any proof then fails silently as duress already requires. Under the red alarm (known only to the owner) the 428 shows the raised requirement. Applied in TRUST10 with a test that two 428 bodies for the same route, with and without duress, are equal.
Owner: «Requisito normale».

## DEC-045 — Trust engine: alert when factor C locks; no silent skip of the halfway alert (owner 2026-11-22)
Two owner decisions on the approved owner-verification plan (sub-plan 1), raised by the TRUST4 and TRUST6 security reviews:
1. When the fifth wrong TOTP code locks factor C for 15 minutes, a `FactorLocked` alert is sent at that moment (not only on a retry during the lock).
2. If the halfway alert of a pending security change was never sent (host down from before halfway until after the activation time), the change is not applied: the halfway alert goes out, and the activation moves to now + half the original wait, so start, halfway and end alerts always precede the change.
Owner: «Sì, avviso subito» and «Riavvia l'attesa». Plan sections Task 4 and Task 6 are superseded on these points by this decision.

## DEC-038 — No owner approval prompts in the development cycle (2026-10-29)
The owner removed rule R6 (owner approvals) from `docs/process/PROCESSO.md` and asked that no command used by the development cycle (`close-task.ps1`, `integrate-task.ps1`, `context-pack.ps1`, `git push` of task branches, and the rest) ever stops the cycle with a permission prompt («non voglio più nessun blocco», «non devi mantenere nessun blocco»). Consequences: the coordinator closes and merges without asking in chat; the `ask` list in `.claude/settings.json` is emptied (the edit was refused to the coordinator by the Claude Code auto-mode classifier as self-modification, so the owner applies it; text in the coordinator's `PERMESSI-DA-DARE.md`). What stays, because it never prompts and is set above the coordinator (CLAUDE.md, AGENTS.md): independent review (DEC-005), `revisore-sicurezza` on sensitive diffs (R5), the `deny` rules on force-push and direct pushes to `main`/`master`, and the actions the agent's own safety rules reserve to the owner (accounts, payments, sending messages, permanent data deletion). Prompt-free pushes are exactly `git push [-q|--quiet|-u|--set-upstream] origin task/<name>` (settings allow the Bash and PowerShell forms of `git push [-q|-u] origin task/*`; guard-git also accepts the long flags, only with origin pinned to the owner repo, also inside `2>&1 | tail -3`) and `powershell -NoProfile -File scripts/close-task.ps1 -Push`. Scripts: settings allow, in literal form only (no wildcard, no `..`), 24 cycle scripts listed in `scripts/tests/settings-hardening-selftest.ps1` (`$script:CycleScripts`); `close-task.ps1 -Repo` is pinned to the repo holding the script and `integrate-task.ps1 -GitleaksCmd` to `gitleaks` (PERMASK1FIX3/FIX4). Scripts whose parameters choose a write path or a foreign repo (mutation-report, make-brief, lessons-add, cloud-parity-check, publish-main-pr, prev-check, coverage-gate, new-task, integrate-task, review-pack, review-dispatch) are not in the project allow list (PERMASK1FIX5); locally they still run without prompts through the owner's user-level PowerShell allow. Every other push form is denied by the settings `deny` rules or blocked by `.claude/hooks/guard-git.ps1`, which no longer asks: what it asked before (other flags, remotes, URLs, `--repo`, unpinned or unreadable origin, unverifiable repo) now blocks with the accepted form named (PERMASK1FIX1; self-tests `scripts/tests/guard-git-push-selftest.ps1`, `scripts/tests/settings-hardening-selftest.ps1`, `.claude/hooks/guard-git.selftest.ps1`). Status: implemented (branch task/PERMASK1, head 8976722c, security review round 4 APPROVE; self-tests ALL PASS 2026-10-29).
