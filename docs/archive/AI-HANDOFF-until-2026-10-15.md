# AI handoff — RyzhukAssistant

**Purpose:** Compact, provider-neutral continuation context; avoid reconstructing the project from old chats.  
**Repository:** `RyzhukAI/RyzhukAssistant`  
**Branch policy:** `main`  
**Last updated:** 2026-10-15

## Fase 3 & 4 progress — 2026-10-15 (TASK-015, TASK-017 merged; Fase 3 done, Fase 4 in_progress)

**Merged to main:** TASK-015 (commit b53de1b, merge 65ad382), TASK-017 (commit 7340cca, merge 7695160). Reviewed and approved; gate on main 7695160: RESTORE PASS, BUILD PASS (0 errors, 0 warnings), TEST PASS (3762 passed, 0 failed, 0 skipped). Smoke-panel 102/102 (015).

**TASK-015 (graph view in /assistant):** Native SVG graph rendering (createElementNS/textContent only; CSP unchanged), deterministic concentric layout by type, capacity 150 nodes / 400 edges ("+N non mostrati" beyond cap), mock dashed edges + counted, status classes (ok online/idle/running, warn starting/waiting_approval/blocked/degraded, error error/failed, else unknown including offline), click/Enter shows details box, fallback node list. Live updates via fetch-SSE on /graph/events with 1s debounce + 5s max-wait, exponential backoff 2–30s. Mobile: node labels hidden on large graphs. Code review APPROVE + minors applied. Gate 3418/0/0; smoke-panel 102/102.

**TASK-017 (Self-Improvement Lab experiments):** Table `experiments` with states sandbox → measured → promoted → rolled_back (only 3 transitions, CAS). `POST /v1/assistant/experiments {coding_task_id}` (owner only; coding_task must be Adopted, on assistant's own repo, commit_branch = task's rz/ branch; refusals: experiment_task_not_found, experiment_not_own_repository, experiment_task_not_ready, experiment_exists, gate 409). `POST /experiments/{id}/measure` (202, single-flight, emergency gated): required_checks run sandboxed on fresh clones of base + candidate commits; benchmarks from configured self-assessment check only if that check passed. Verdict: `promotion_eligible` only if all post-checks passed, no regression, every security benchmark present and Pass (never averaged); `benchmarks_trust: "candidate_tree"`, `reason: "owner_review_required"` always; `security_harness_modified` if candidate modifies Benchmarks/, SelfImprovement/, tests/, build project files (*.csproj, *.sln, props/targets, global.json, NuGet.config, .editorconfig, ...), allowlist/harness files; `harness_diff_unavailable` fails closed. `GET /experiments`, `GET /experiments/{id}`. Nothing promoted automatically (promotion = TASK-018). Security review: MEDIUM (forgeable candidate benchmarks, project files missing from harness) + 4 LOW fixed, re-review closed. Gate 3762/0/0.

**Fase 3 closed; Fase 4 in progress:** All Fase 3 tasks (013a, 013c, 013b, 011b, 014, 016, 015) merged; TASK-015 is last Fase 3 task. TASK-017 is first Fase 4 task; next TASK-018 (promotion with owner approval, rollback via revert commit).

**Open follow-ups (LOW):** TASK-015: no pan/zoom, mobile labels hidden on big graphs only (no toggle). TASK-017: harness is a tripwire (new source code like startup hooks/generators not caught by file-path allowlist); security probes should come from BASE tree (TASK-018 must require explicit owner approval regardless of verdict); only Adopted tasks can be experiments; benchmark JSON output must fit within 4000-char tail.

**Next:** TASK-018 (promote experiments with owner approval; rollback via revert commit); Fase 4 in_progress.

---

## Fase 4, 5 & 6 progress — 2026-10-15 (TASK-018, TASK-019a/b/c, TASK-020, TASK-022a merged; TASK-021 active)

**Merged to main:** TASK-018 (commit d660e70, merge dc44cdb), TASK-019a (commit df0d3e3, merge b7653fc), TASK-019b (commit 08b7f6d, merge 5e8bb23), TASK-019c (commit 60588a7, merge 861da8d), TASK-020 (commit 0620dab, merge dd4f626), TASK-022a (commit c5de793, merge 1145281). All reviewed and approved; gate on main 1145281: BUILD PASS (0 errors, 0 warnings), TEST PASS (4124 passed, 0 failed, 0 skipped).

**TASK-018 (experiment promote/rollback):** Promotion and rollback of experiments with owner approval. `POST /v1/assistant/experiments/{id}/promote {target_branch}` and `POST .../rollback` (owner_command only, emergency gated). CAS update-ref plumbing (no checkout, no push); merge-tree for clean merges; 202 with `approval_id` only after computing in local clone. Promotion: separate strict approval (`experiment.promote`), hash over experiment/commit/verdict/target/target_sha/tree. Rollback: revert commit (merge-tree --write-tree --merge-base) over target head, parents preserved, never reset/force. Failure states `promotion_state=promote_failed|rollback_failed` (fixed code, nothing moved) and sticky `promote_unrecorded|rollback_unrecorded` (ref moved but not recorded; manual recovery via audit); emergency gate re-checked before CAS, startup reconciliation (fail-closed). Codes: 409 experiment_transition_invalid, experiment_not_eligible, experiment_busy, merge_target_checked_out, merge_source_moved, merge_driver_configured, merge_conflict/rollback_conflict (with conflict_paths max 50); 400 merge_target_invalid. Security review APPROVE after fixes.

**TASK-019a (PeerIdentityStore sharing-violation retry):** Transient read retries (HResult 32/33, 6 attempts, 25..125 ms) + refuse empty or >64 KiB identity file. Security review APPROVE.

**TASK-019b (signed peer envelope 1.2 + anti-replay nonce store):** Fabric peer 1.2 signed envelope; repeated nonce, expiry or fingerprint mismatch → rejection; persisted anti-replay nonce store; audit. Security review APPROVE. Gate TEST PASS 3901/0/0.

**TASK-019c (Ryzhuk OS adapter protocol negotiation):** Protocol negotiation with legacy bearer token fallback only to loopback (127.0.0.1); redirects refused; status field `ryzhuk_os_protocol {mode, loopback}`. Error codes: `ryzhuk_os_endpoint_invalid`, `ryzhuk_os_protocol_insecure`, `ryzhuk_os_protocol_unsupported`, `ryzhuk_os_redirect_refused`. Security review APPROVE. Gate TEST PASS 3978/0/0. Follow-ups: startup /identity probe not wired (status shows legacy until GetIdentityAsync runs); identity card camelCase deserialization to verify against real Ryzhuk OS; signed 1.2 transport out of scope.

**TASK-020 (hardware_profile 1.0 with fingerprint):** Hardware profile with sha256 fingerprint over stable fields; regenerated only on hardware change; UNKNOWN for unobserved values. `GET /v1/assistant/hardware-profile`, persisted as `hardware_profile.json`. Code review APPROVE after one fix round.

**TASK-022a (presence_mode in config):** Presence mode (work|focus|silent|private, default work, invalid → private) in config; GET shows `"emergency"` during emergency stop; PATCH to `emergency` → 400 `presence_emergency_via_emergency_stop`; event `rz.assistant.presence_changed` published on change. Semantics not yet enforced. Security review APPROVE after one fix round. Gate TEST PASS 4124/0/0.

**In progress:** TASK-021 (model parameter proposal after security review), TASK-022b (tray app implementation).

**Next autonomous order:** 021, 022b, 028, 030, 031, 029, 026, 027, 032, 024, 025. Owner-required: TASK-023, TASK-033; real application of 021 on the owner PC; tray autostart activation.

---

## Fase 3 progress — 2026-10-15 (TASK-014, TASK-016 merged)

**Merged to main:** TASK-014 (b6f41a2 merge 648d4a0), TASK-016 (b5dc815 merge 3060f48). Reviewed and approved; gate on main b5dc815: RESTORE PASS, BUILD PASS (0 errors, 0 warnings), TEST PASS (3415 passed, 0 failed, 0 skipped). Smoke-panel 82/82. Fase 3 now contains 013a, 013c, 013b, 011b, 014, 016; next TASK-015 (graph view), then 017.

**TASK-014 (coding_agent events):** Events `coding_agent.started` (before launch) and `coding_agent.completed` (final outcome only if launched) in event log. Visibility: Owner. Risk: low. Correlation: task_id. Allow-listed fields: task_id, agent, sender "ryzhuk.assistant", recipient, outcome (succeeded|failed|timed_out|cancelled|parse_failed), exit_code, input/output_tokens, num_turns, cost_usd, duration_ms, denied_tools[{tool,count}] from permission_denials[].tool_name (regex + redactor check, else "other"; cap 20). Never prompt/output/stderr/paths. Filter: /events/history?type=coding_agent.*&correlation_id=<task>. Security-reviewer MEDIUM (secret-shaped tool names) + LOW fixed, APPROVE.

**TASK-016 (Failure Memory):** Table failure_memory (one row per repository_id+code; repeat → attempts++, status "recurring"); message redacted, single line, ≤500 chars, fail closed "[redacted]". Retention: 180 days / 10000 rows applied at write. GET /v1/assistant/failures?q&repository_id&code&status&limit (owner command origin only, limit 1–200 default 50, 400 without echo). New coding task snapshots: up to 5 prior failures of same repository (excl. host_restarted, queue_full) → prior_failures in DTO and panel ("Fallimenti precedenti in questo repository"). Not injected in prompt; approval hash unchanged. Store errors → audit coding_task.failure_memory_error. Code-reviewer APPROVE.

**Open follow-ups (LOW):**
- TASK-014: no stream-json so no per-tool events; publish-throws test only at notifier level; outcome = agent run outcome (can differ from final task status); redaction per entry not per distinct name.
- TASK-016: missions not recorded (no structured failure); prior failures not injected into prompt; LIKE case folding ASCII-only; no solved/deprecated transitions; no migration test against pre-016 DB.

**Next:** TASK-015 (graph view in /assistant panel); Fase 3 stays in_progress.

---

## Fase 3 progress — 2026-10-15

**Merged to main:** TASK-013a (8cd8cb7), TASK-013c (eef306a), TASK-013b (31e6ea3), TASK-011b (43d6351). All reviewed and approved; gate on main 43d6351: RESTORE PASS, BUILD PASS (0 errors, 0 warnings), TEST PASS (3307 passed, 0 failed, 0 skipped). Smoke-panel 82/82.

**TASK-013a (redazione):** SecretRedactor with per-pattern enumeration over whole text and merged spans; chunk cut at first position >=64KiB outside every span; fail-closed (Complete=false, empty text) on regex timeout, span >4MiB or >1M matches. New Runtime/SensitivePropertyName.cs (token on separator-stripped name; count/limit words exempt; new fragments: passphrase, pwd, sshkey, signature, sessionid, bearer, jwt, otp segment). EventLogStore: secret-like JSON keys → [REDACTED_KEY_n]. Security-reviewer HIGH quadratic FindSafeCut fixed, re-review APPROVE. Gate 3201/0/0.

**TASK-013c (approval_id):** lifecycle start/pause/resume/stop needing approval enqueue real `assistant.lifecycle` approval (strict hash over action, origin type, state, mode); approving runs only that action once; 202 never returns invented id (500 fail-closed). Security-reviewer APPROVE. Gate 3217/0/0.

**TASK-013b (headers+event_log):** /status endpoint event_log {degraded, dropped_events} + panel tile; ResponseHardeningMiddleware (nosniff always; Cache-Control no-store except text/event-stream); UnhandledExceptionMiddleware generic 500; Restricted events excluded from bus history, EventQuery, /events and /graph/events SSE. Code-reviewer APPROVE. Gate 3236/0/0, smoke-panel 82/82.

**TASK-011b (merge):** POST /coding-tasks/{id}/merge {target_branch} with merge-tree plumbing (shared CodingTaskGit, merge.default=text); conflict → merge_state merge_conflict + relative paths (max 50), no ref change, no approval; clean → separate approval `coding_task.merge` (strict hash: task id, commit_sha, target, target_sha, tree id), 202 real id. Approve re-verifies (emergency gate re-checked right before CAS update-ref, rz/<id> and target unmoved, same tree). Refuses: target checked out in any worktree or mid-rebase (409 merge_target_checked_out), repo defining merge.*.driver (409 merge_driver_configured), invalid/rz/* names (400 merge_target_invalid). Never touches working tree/index/remotes, never pushes. Security-reviewer HIGH (host exec via owner repo merge driver) fixed, re-review APPROVE. Gate 3307/0/0; smoke-panel 82/82.

**Open follow-ups (LOW):**
- handler throw after claim leaves merge pending_approval (fix: try/catch → merge_failed before CompleteAsync)
- ScanGitDirectory sync up to 60s; real Docker kill/timeout tested only via fakes
- lifecycle test can timeout under heavy load
- TASK-011a Revert doesn't set ErrorCode
- TASK-011b accepted ms checkout race

**Next:** TASK-014 (traffico degli agenti esterni nel log eventi); Fase 3 stays in_progress.

---

## Fase 2 completed, Fase 3 in progress — 2026-10-14 (sera)

**Fase 2 closure:** TASK-007 through TASK-012 merged to main f68780c (2026-10-14). All tasks individually reviewed and approved; merged commits: a5d5d5e (007, security), 979dcca (008, security), adfdf88 (009, security), c6d5ac8 (010, code), 4457c07 (011a, security), f68780c (012, code). Gate on main f68780c: RESTORE PASS, BUILD PASS (0 errors, 0 warnings), TEST PASS (3045 passed, 0 failed, 0 skipped). Fase 2 marked done in ROADMAP.json.

**Fase 2 accomplishments:** WorkOrder contracts (007), path validation (008), container-only checks (009), development.result 1.1 with awaiting_approval (010), hardened git plumbing for approved commits on rz/<task> (011a, uses private index/no checkout/no hooks instead of git worktree), end-to-end vertical slice test (012, real host/service/runner/check/approvals/committer; fake agent/container).

**Deviations and decisions:**
- TASK-011a uses git plumbing instead of `git worktree add` (stricter; no linked-worktree metadata in owner's repo).
- Checks only in container sandbox, never on host; unavailable when no runtime.
- Two LOW follow-ups added to NEXT.md: CloneTreeScanner sync up to 60s / real Docker kill tested via fakes only; 8.3 check on raw segment (FORBID~1 with trailing space escapes regex).

**Needs owner (unchanged from brief):**
- Real-PC run of AS-9 with Docker + real repo + real agent.
- Real Docker verification of checks; site registry alignment (allowlist entry `id`, required_checks/checks names, allowed/forbidden_paths vs RFC-020 repo/denied_paths, work_order_id grammar, secret-patterns.json).
- Merge of rz/* branches remains manual until TASK-011b.

**Fase 3 entry:** TASK-013a active (Redazione: chiavi JSON e blocchi PRIVATE KEY a cavallo chunk), then 013c, 013b, 011b, 014, 016, 015.

---

## Fase 1 completed, Fase 2 planned — 2026-10-14

**Fase 1 closure:** TASK-005 step 3 (catalogo osservazioni con timestamp/fonte/stato) merged to main 2026-10-14, commit 607d15b. Fase 1 marked done in ROADMAP.json. Core accomplished: Claude Code integration (TASK-003a/b/c), approved tasks with isolation/dual-approval/tripwire (TASK-003c), panel with environment inventory (TASK-004), observation catalog (TASK-005a/b/c), self-assessment benchmarks (TASK-002b), agent activity tracking (TASK-006).

**Gate on main 607d15b:** RESTORE PASS, BUILD PASS (0 errors/0 warnings), TEST PASS (Passed 2619, Failed 1, Skipped 6, Total 2626). Failed test: CodingTaskLifecycleTests.StartedWorker_RunsApprovedTaskFromTheQueue timeout under parallel gate load (passes standalone, not a code defect). Smoke-panel 82/82.

**Fase 2 plan:** 27 additional tasks (TASK-007..033) across phases 2-10 in docs/PIANO-FASI-SUCCESSIVE.md. Phases: Fase 2 (7 tasks, AS-9 complete developer cycle), Fase 3 (6 tasks, observability), Fase 4 (2 tasks, self-improvement), Fase 5 (3 tasks, Fabric peer 1.2), Fase 6 (4 tasks, AutoSet/presence), Fase 7 (3 tasks, voice), Fase 8 (2 tasks, deep search), Fase 9 (4 tasks, P1/P2), Fase 10 (2 tasks, distribution). Autonomous tasks (worktree, sandbox, temp data): 23 through phase 9; owner gates for Fase 2 after TASK-012 (first real coding task), PC-required for voice/screenpipe/installer, API/repo real data for Fase 2 merge.

**NEXT.md updated:** Header → TASK-007/008. Fase 1 narrative closed. Follow-ups section notes test timeout under parallel load (non-blocking).

**ROADMAP.json updated:** Phases 1-10 defined; Fase 1 status done (completed_on 2026-10-14); Fase 2 status in_progress (TASK-007 in_progress); phases 3-10 status todo. TASK-002 result added (4 benchmarks + redaction + Android CI). TASK-005 step 3 documented.

---

## TASK-004, TASK-005a, TASK-005b — merged to main — 2026-10-14

**TASK-004 (Windows hardware probes):** ca038b7 merged; gate 2512/0/0; code-reviewer APPROVE; live smoke on temp data PASS (RAM 13.8 GiB, AMD Radeon 780M + NVIDIA RTX 5060, drivers read, baseline/diff OK, 401 without token).

**TASK-005a (panel status fix):** e086060 merged; gate 2517/0/0; smoke 76/76; security-reviewer APPROVE. Fixes: `state` lowercase translation (offline/online/starting), "Connessione" vs "Stato assistente", buttons Avvia/Pausa/Riprendi/Arresta; P10: CSP nonce on /assistant, nosniff/no-store headers.

**TASK-005b (persistent event log):** 7c4ec94 merged; gate 2568/0/0; smoke 76/76; security-reviewer CHANGES (redaction on serialized text) → APPROVE. EventLogStore: JSONL per UTC day, 30 days/200 MB/16 KB, structural JsonNode redaction, filters type/since/until/correlation_id/actor_id/limit, panel filter row. Restricted events not persisted.

---

## TASK-003c — PC re-test completed — 2026-10-14

Run id ct-1ea37641a32f: host on temp data (port 58731, C:\Users\volob\AppData\Local\Temp\ryz-003c-20261014-171341), 7.5s, exit 0, quarantined. Claude Code 2.1.287 available; POST /coding-tasks returns hash-bound approval; clone created isolated and removed after run; patch non-empty (README +hello); BuildSettingsJson denies data-root read. Target repo HEAD e4445e3 unchanged, clean. Checks 1-4/6 PASS, 5 code-evidence-only.

**Operational notes:**
- Task DTO field: `status` (not `state`), snake_case lowercase `quarantined`.
- Non-self target setup: RYZHUK_ASSISTANT_SOURCE_ROOT env + command-allowlist.json sourcePath entry.
- owner.token on temp data: requires `token rotate` on that temp data only; not transferable.

---

## TASK-003c — Fix merged, gate PASS, follow-ups documented — 2026-10-14

**Status:** Bug found and fixed; merged to local main as c1d704e (2026-10-14); gate on main RESTORE/BUILD/TEST PASS. PC test re-run pending owner sign-off.

**Bug (found during PC test 2026-10-14):** Coding-task clones were created under `RYZHUK_ASSISTANT_DATA`, which policy denies. Every run ended `patch_empty` (no patch produced). Root cause: no explicit coding work root was set.

**Fix (c1d704e, branch commit 8765ea4):** 
- Work root now `RYZHUK_ASSISTANT_CODING_WORK_DIR` with default `<data>-work` (sibling directory, not nested under data).
- Data-root environment override (`RYZHUK_ASSISTANT_DATA`) now derives the work root automatically as `<data>-work`.
- Added `CodingTaskPaths.IsRootLinkFree()` to check the work-root anchor for symlinks/junctions (rejects linked ancestors anywhere up the tree to drive root).
- Reconcile skips unsafe roots and audits with `task_root_unsafe`.
- Docs updated: `docs/AI-CODING-AGENT-INTEGRATION.md` section 3.1.

**Gate on main (after both c1d704e and fd19109 merged):**
- RESTORE PASS
- BUILD PASS: 0 errors, 0 warnings
- TEST PASS: Passed 2498, Failed 0, Skipped 6, Total 2504

**Security review (low follow-ups, not blocking merge):**
- N1: `InfrastructurePreflightCli.cs:11` passes production data root as override; ignores `RYZHUK_ASSISTANT_CODING_WORK_DIR` today (no impact).
- N2: Adopt or discard `SafeTreeDeleter.TryDelete(TaskRoot)` without `IsRootLinkFree()` at `CodingTaskService.cs:588/738`.
- N3: `CodingTaskStoreTests.cs:976/989` build paths without a work override.
- N4: Linked ancestor anywhere up to drive root makes tasks fail closed (correct but undocumented).
- N5: `IsSameOrUnder()` never treats a drive root as parent (asymmetric).

**Next:** Re-run TASK-003c PC test with the fix, test work dirs under %TEMP%, verify data dir stays read-denied per policy. Needs owner sign-off (launches real Claude Code run).

---

## TASK-003c — Approved coding-agent tasks: checkpoint B done, merge to main pending — 2026-10-14

**Status:** Verified on branch task/003c-approved-tasks. Checkpoint B (security-reviewer, opus, whole branch) done: APPROVE_WITH_FIXES, fixes merged as b8ab6cd. Gate on b8ab6cd (2026-10-14): RESTORE PASS, BUILD PASS (0 errors, 0 warnings), TEST PASS (Failed 0, Passed 2470, Skipped 6, Total 2476). Merge to local main and the gate on main pending.

**Scope:** TASK-003c plan tasks 1-11: approved bounded Claude Code runs in an isolated clone at the approved SHA, patch-only delivery (no auto-merge), dual hash-bound approval gates, tripwire scan of host state (9 finding ids), emergency-stop integration, apply command shown but never executed.

**Gate verified on task/003c-approved-tasks (2201790):**
- RESTORE PASS
- BUILD PASS: 7.3s, 0 errors, 0 warnings
- TEST PASS: 244.8s, Passed 2448, Failed 0, Skipped 6
- Smoke-panel PASS: 76/76 checks

**Decisions applied (DEC-016, owner-binding):**
- Authentication: normal Claude login (no setup token, no API key).
- Permissions (as built, `ClaudeCodeInvocation.cs`): Read/Edit/Write/Glob/Grep under `./**` and `git status/diff/log`; build/test OFF by default, enabled per task with `AllowBuildTest` (then only `dotnet build --no-restore` and `dotnet test --no-build`); denied: WebFetch, WebSearch, Agent, PowerShell, `git push`.
- Test automation: v1 does NOT run build/test automatically; owner runs at adoption.
- Code review: code-reviewer (sonnet) per task, with fix rounds.
- Security review: checkpoint A (security-reviewer, Tasks 1-5) done; checkpoint B (security-reviewer, opus, whole branch) done (see below).

**Key implementations:**
- `CreateAtCommitAsync`: isolated clone at the approved base SHA, detached checkout, HEAD verified (else `base_mismatch`).
- Dual hash-bound approvals: both run and promotion approval require server-side hash match.
- Tripwire (`CodingTaskTripwire.cs`): nine finding ids (source_repo_changed, claude_settings_changed, claude_json_changed, claude_json_security_changed, owner_token_changed, approvals_changed, startup_entries_changed, scheduled_tasks_changed, scheduled_tasks_unreadable); `CodingTaskTripwirePolicy` decides stop, owner review or log-only.
- Trusted git and patch generation: `CodingTaskTrustedGit.cs`; see spec section 3.6.
- Worker, runner and Claude Code process in a Job Object: `CodingTaskWorker.cs`, `CodingTaskRunner.cs`.
- Error codes: see the error table in the spec (section 7); Task 12 added the split `scan_limit_exceeded` / `scan_failed`, `trusted_git_tampered` / `trusted_git_failed` and `gitlink_changed`.

**Specification and plan:**
- `docs/superpowers/specs/2026-10-13-approved-coding-agent-tasks-design.md` (security review applied 2026-10-14).
- `docs/superpowers/plans/2026-10-14-approved-coding-agent-tasks.md`.

**Verification details:**
- Per-task review by code-reviewer (sonnet); findings fixed in fix rounds before each task was closed.
- Checkpoint A (security-reviewer, Tasks 1-5, 78217e6..b88afb8): 0 Critical, 0 Important, 9 Minor. Rulings applied in Batch B or carried to later tasks.
- Checkpoint B (security-reviewer, opus, whole branch): APPROVE_WITH_FIXES. Findings: I1 tripwire OwnerReview findings lost on some terminal paths; I2 Pause did not stop running coding tasks; M1 job_assignment_failed / process_start_failed bypassed SettleStopped; M2 ReadPatchOnce did not reject linked ancestors; M3 autonomy EmergencyStop cancelled with `assistant_stop`. Fixed in dfed23f and 5d82012, merged as b8ab6cd; fix diff re-reviewed, re-review closed. Accepted residuals (follow-ups): Classify overloads cleanup, redactor DI, service to CodingTaskPatchReader full reuse.
- Pause semantics (owner-approved): Pause cancels running coding tasks with `assistant_paused` (HTTP 409) and kills their processes; queued tasks are held and run after resume; Stop, Offline and Error cancel queued tasks (`assistant_not_running`); emergency stop cancels with `emergency_stop_active`.

**Manual PC checks recorded as NOT RUN (pending owner sign-off):**
- Real login with `--restricted` mode.
- stdin-only prompt (no interactive shell).
- `DISABLE_AUTOUPDATER` environment variable.
- Git Bash availability and the APPDATA question (the environment allowlist drops APPDATA).
- Pinned SHA-256 of installed `claude.exe`.

**Next:** Merge task/003c-approved-tasks into local main and run the gate on main, then the manual PC checks with the owner (NOT RUN).

---

## TASK-006 — "A che punto siamo" + agent activity — 2026-10-13

**Completed on branch:** task/006-agent-activity (base main c004cbf). Verified and reviewed; merged into local main 2026-10-13 (gate on main 1209/0/29, smoke 66/66).

**Implementation:**
- **Roadmap file kept by agents:** `/docs/ROADMAP.json` in Italian, maintained by agents. Rule in AGENTS.md:45.
- **Panel:** `/assistant` renders "A che punto siamo" with per-task "Agenti al lavoro" list, "Agenti non collegati a un task" card, "Aggiorna elenco agenti" button, and "Costi e consumi" (estimated USD from 2026-10-13 price list).
- **Data source:** Claude Code transcripts from ~/.claude/projects (env override: RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR). Metadata only — names, times, models, token usage, branch, file count; no prompts/responses/commands. Stored in local SQLite db.
- **Owner API:** GET /v1/assistant/agent-activity/tasks, GET /v1/assistant/agent-activity/models, GET/POST /v1/assistant/agent-activity/scan (owner-token authenticated). Scans on button only; no startup polling.
- **Per-model view (TASK-030):** GET /agent-activity/models?from=&to= (ISO-8601, both optional, inclusive; invalid or from>to gives 400 `invalid_range`) aggregates the already-stored calls per model (null/blank model = "unknown"), newest activity first, plus a totals row. Tokens: per counter `{total, known_calls}` (total null when no call reported it, never 0). Cost: estimated only (`estimated_usd`, `cost_known_calls`, distinct `cost_sources`, `price_list_versions` of priced calls). `run_duration_ms` = count/avg/p50/p95/max (nearest rank) over whole runs with both timestamps, attributed to every model the run used (totals count each run once). Per-call latency is NOT recorded: `latency_per_call` is null and `latency_source` is `not_recorded`. Panel: "Per modello" table inside "Costi e consumi". Unknown values are explicit nulls in this response.
- **Spec:** docs/superpowers/specs/2026-10-13-agent-activity-design.md. **Plan:** docs/superpowers/plans/2026-10-13-agent-activity-r2.md.

**Verified:**
- Gate c004cbf: release build PASS (0 warnings), 1209 passed / 0 failed / 29 skipped of 1238; smoke-panel 66/66.
- Security review: APPROVED. Residuals (hard links, races with same-user writer at projects root) out of scope; poison-file write-off capped per scan.
- Code review: APPROVED with c004cbf fixes.
- Real-data acceptance (owner-authorized 13/10, temp host): 34 runs (TASK-006 23, TASK-003b 10, 1 unlinked); $39.11 total, 0 unpriced. Prompt phrases checked: 0/29/5/1 files found in db. Browser: no console errors.

**Key decisions (DEC-015):**
- Run outcome merge: stopped_by_user, error sticky; inferred completed (staleness) may revert on newer activity (R18).
- Attribution: each run → last branch in its own transcript, else session's latest; non-task branch = unlinked (R17).
- Subagent run id: <sessionId>/<agentId>. Schema v2 forces rescan. Thinking tokens not priced separately.

---

## TASK-003b — repository self-inspection — 2026-10-13

**Completed on branch:** task/003b-self-inspection (base main a8b2bfe).

**Implementation:**
- M1: SafeProcessRunner stdin closed after Windows job assignment.
- M2: CodingAgentProbeEnvironment.ExtraEnvironment as FrozenDictionary (immutable).
- M3: Tests for stdin EOF, broker/mission environment sans NoDefaultCurrentDirectoryInExePath flag, ExtraEnvironment immutability.
- **RepositorySelfInspectionService:** deterministic read-only in-process repository inspection; no child process/CLI/LLM. Source root from `RYZHUK_ASSISTANT_SOURCE_ROOT` env var (invalid → `source_root_invalid`) or walk-up to AGENTS.md + .sln. Git branch/HEAD parsed from .git (worktree gitdir/commondir, packed-refs). Projects + TFM from solution. Instruction files (AGENTS.md, NEXT.md, CHANGELOG-DECISIONS.md) with SHA-256. Status reported as string (`ok`, `source_root_not_found`, `source_root_invalid`, `timeout`, `error`). No absolute paths, secrets, or unbounded reads.
- **Endpoint:** owner-authenticated `GET /v1/assistant/self-inspection` (AssistantApiHost).

**Verified:**
- Release gate: 810 passed, 0 failed, 29 skipped of 839 (baseline before task 740/0/29 of 769).
- Security review: APPROVE WITH MINOR (5 findings: UNC path escapes, packed-refs unbounded, dir materialisation, ancestor reparse TOCTOU, heading format). All fixed. Re-review: APPROVE WITH MINOR, non-blocking; all prior findings verified fixed.

**Follow-ups for TASK-003c:**
- L1: Call IsReparsePoint before File.Exists/Directory.Exists in ReadSmallText, FindInPackedRefs, gitdir and commondir resolution (symlink to UNC could trigger SMB before the reparse check).
- L2: Read packed-refs through byte-capped buffer (cap+1) instead of ReadLine after a size check (file may grow).
- L3: ReadSafe buffer sized min(file length, MaxFileBytes)+1 and/or cache Directory.Build.props reads.
- Document mapped network drive letters (Z:\) pass the local-path gate by design.

---

## Phase 0 completion checkpoint — 2026-10-13

**Completed:** "stabilizzazione" phase checkpoint with compilation fixes, SSE subscribe headers, test isolation, verify.ps1 gate, and observability panel enhancements.

**Verified facts:**
- Release build fixed and green with zero warnings/errors; local main merged origin/main 50a40c4 (commits 8a6b532, ce87e7d).
- Test isolation: SSE host-process tests use temp missions dir (AssistantDataPaths missionsRootOverride); new CapabilityGateway tests for emergency stop and audit ledger (a5f7ed2).
- `scripts/verify.ps1` gate on main lineage: 658 passed, 0 failed, 29 skipped of 687 (verified 2026-10-13).
- CI Android workflow: removed obsolete `tools` package from android-actions/setup-android (501bc5e) — NOT verified on GitHub yet (not pushed).
- Panel `/assistant` SSE headers: `/events` and `/graph/events` subscribe before sending headers, send initial `: connected` comment + flush for immediate "In ascolto" display; favicon 401 noise removed; value/pill cells capped at 55% width. Verified by headless Chrome smoke test on isolated temp data (desktop 1366px and mobile 390px: no horizontal scroll, no console errors, token stored in page memory only) and new EventsSseHeadersTests (1d15667, e03cb52).
- Dev safety: hook `.claude/hooks/guard-dotnet.ps1` blocks running the host without a temp RYZHUK_ASSISTANT_DATA (def123d).

**Known open items carried to Phase 1:**
- Claude CLI probe fails on Windows npm install (locator finds extensionless `claude` shim; needs `claude.cmd` via cmd.exe) → TASK-003.
- Codex CLI not installed on this PC (must be reported fail-closed as unavailable).
- Environment inventory RAM/GPU/drivers still "Sconosciuto" (provider unavailable) → TASK-004.
- Self-assessment has a single benchmark (non-blocking) → TASK-002.

**Next:** Phase 1 execution order: TASK-003, TASK-004, TASK-005, TASK-002. See `NEXT.md`.

---

## Latest local synchronization and verification — 2026-10-13

This checkpoint supersedes earlier statements below that no local .NET environment
or compiler output was available. Those sections describe the earlier remote session.

- Owner request: bring GitHub work into local projects before continuing development.
- Integrated GitHub main `080da9a478e0dfc37d2cf1fb4a6543b1213bbe51` (121 commits missing from the organized checkout) with local documentation commit `ae027d0`. No source/test/package changes were made during synchronization.
- Windows .NET SDK **10.0.401**. `dotnet restore --verbosity minimal`: **PASS**, exit 0, after allowing NuGet network access outside the sandbox.
- `dotnet build --configuration Release --no-restore`: **FAIL**, exit 1, **15 errors, 0 warnings**. CS0121: ambiguous `EnvironmentInventoryService` constructor at `EnvironmentInventory.cs:134`. CS1061: unavailable `BuildServiceProvider` extension at `InfrastructurePreflightCli.cs:11`. CS0246/CS1061: unresolved infrastructure types and `AddHttpClient` in `DependencyInjection.cs:75-100`.
- Tests, host startup, browser smoke test, hardware inventory, CLI authentication and local-model inference: **NOT RUN**, blocked by compilation for this checkout.
- Source, tests, solution and package/build props were compared against GitHub main and are identical. The merge preserved local orientation documents; their entry points now defer to `AGENTS.md` and `NEXT.md`.
- Next action: diagnose the compiler errors, then repeat restore/build/test and continue TASK-005 browser acceptance. Do not interpret a completed Git synchronization as runtime readiness.
- PR #4 (`feature/local-llama-cpp-runtime-main`) remains an open draft; its remote branch is fetched but has not been merged. No push or remote branch update was performed.

## Compile-blocker correction and local evidence — 2026-10-13

- Root causes corrected: missing infrastructure namespaces in Core/Host; ambiguous inventory constructor delegation; missing DI registrations for a shared 15-second `HttpClient` and the GitHub/Cloudflare adapters; stale test imports and constructor calls after capability security changes; a primary-constructor capture diagnostic in a coding-agent fake.
- Added `CoreCompositionTests` to validate the complete DI graph without initializing external services or protected secrets.
- Fixed `AssistantEventBus.GetRecent()` so its no-argument default returns the retained capacity (2,000). The dashboard endpoint still requests 100 explicitly.
- `dotnet restore --ignore-failed-sources --verbosity quiet`: PASS using the restored dependency cache (the sandbox could not reach NuGet reliably).
- `dotnet build --configuration Release --no-restore`: PASS, 0 warnings, 0 errors.
- Targeted verification covering composition, inventory, coding-agent status, event history, and dashboard bearer rules: PASS, 16/16.
- `dotnet run --project src/Ryzhuk.Assistant.Host --configuration Release --no-build -- --check`: PASS (`Ryzhuk Assistant host ready`).
- Full suite: 681 total, 489 PASS, 32 SKIP, 160 FAIL. Evidence review attributes 146 failures to unavailable CurrentUser DPAPI in the sandbox identity. The remaining 14 file-scope tests cannot traverse `C:\Users\volob\AppData` under the sandbox identity. These are environment blockers; rerun under the owner's normal Windows profile before release.
- Browser smoke test remains NOT RUN. Do not claim the dashboard is release-verified until normal-profile tests and the browser checklist pass.

## Product direction
Build a practical, extensible, Windows-first local assistant for the owner's PC and projects, optionally integrated with Ryzhuk OS. Keep AI providers interchangeable, token/cost waste low, and claims evidence-based.

Owner priorities include a local operations panel and protected credential vault; provider switching; controlled file/code tools; GitHub, Cloudflare, and Hetzner integrations; permissions, emergency stop, audit, budgets, and approvals; evidence-based self-assessment; software/hardware/runtime change detection; benchmark-backed self-development with current/target/baseline values; and development on `main`. The authoring AI must not be the sole judge of its own change.

## Mandatory change-intake rule
Treat a new owner request as active immediately. Pause safely; preserve work; inspect only affected code/specs/tests; synchronize control docs; record meaningful decisions; implement code/spec/tests; verify; update roadmap and handoff. Do not discard work or call documentation-only changes implementation.

## Control documents
- `AGENTS.md`: universal rules and safety boundaries.
- `CHANGELOG-DECISIONS.md`: accepted changes.
- `NEXT.md`: canonical next task.
- `docs/AI-HANDOFF.md`: verified state and compact continuation context.
- `docs/DEVELOPMENT-PROTOCOL.md`: change intake and completion rules.
- `docs/SELF-ASSESSMENT-BENCHMARKS.md`: evidence-based capability checks.
- `docs/AI-CODING-AGENT-INTEGRATION.md`: target architecture and safety criteria for Claude Code + OpenAI/Codex.

## AI coding-agent integration — current state
- `src/Ryzhuk.Assistant.Core/CodingAgents/CodingAgentContracts.cs` defines provider identity, availability states, task request/result records, task modes, and the adapter interface.
- `src/Ryzhuk.Assistant.Core/CodingAgents/CodingAgentTaskRequestValidator.cs` applies deterministic bounds to task IDs, absolute working-directory syntax, prompt size, timeout, output quota, and mode.
- `src/Ryzhuk.Assistant.Core/CodingAgents/CodingAgentCliAdapter.cs` adds bounded, read-only version/authentication probes for `claude auth status --json` and `codex login status`; raw CLI output is not included in returned status records. Windows executable discovery currently requires a directly launchable `.exe` or native command, not a `.cmd` shim.
- `src/Ryzhuk.Assistant.Core/CodingAgents/CodingAgentProcessAbstractions.cs` provides fakeable process-execution and executable-location seams. The production executor calls the existing `SafeProcessRunner`; the adapter never launches a shell.
- `src/Ryzhuk.Assistant.Core/DependencyInjection.cs` registers both adapters as `ICodingAgentProviderAdapter` services and registers `CodingAgentStatusService`.
- `src/Ryzhuk.Assistant.Core/CodingAgents/CodingAgentStatusService.cs` runs status probes on demand, sanitizes provider exceptions, and continues if one provider fails.
- `src/Ryzhuk.Assistant.Api/Endpoints/CodingAgentsEndpoints.cs` exposes the service at owner-authenticated `GET /v1/assistant/coding-agents`, mapped by `AssistantApiHost`.
- `tests/Ryzhuk.Assistant.Tests/CodingAgentStatusServiceTests.cs` covers exception sanitization/continuation and cancellation.
- `tests/Ryzhuk.Assistant.Tests/CodingAgentCliStatusProbeTests.cs` uses fake processes to cover Claude/Codex status arguments, authentication mapping, and raw-output sanitization.
- `tests/Ryzhuk.Assistant.Tests/CodingAgentTaskRequestValidatorTests.cs` and `CodingAgentCliAdapterTests.cs` cover input bounds and fail-closed task execution.
- These source files and tests are committed but **not compiled or executed** in this environment. No repository inspector or approval-backed coding execution exists yet.
- Existing `SafeProcessRunner` is internal to `Ryzhuk.Assistant.Core.Broker` and enforces argument arrays, environment allowlisting, bounded output, timeouts/cancellation, and process-tree cleanup. Inspect its constraints before integrating authenticated CLI tools; do not bypass it or broaden environment access globally.
- Existing `ModelProviderClient` supports Ollama and OpenAI-compatible HTTP endpoints; it is not Claude Code/Codex subscription CLI integration.
- Keep subscription CLI integration separate from optional API-key providers. Never silently charge a paid API or scrape browser sessions/cookies.

## CI and verification status
Previously inspected quality jobs failed in about 2–3 seconds with `runner_id=0`, no runner name, and an empty steps array; the Android workflow showed the same pattern. Job logs were unavailable and the connector could not access annotations. The cause remains unknown; do not infer a code or YAML defect without evidence.

The available execution environment has no local checkout or `dotnet` executable, so no local restore/build/test was run. GitHub combined commit status returned no checks for the inspected commits; the fake-process tests are committed but have not been executed. Source slice commits:
- Contracts: `c641d8dc8f81598bd40453d60b205eb6056c38e0`
- Bounded request validator: `baecc4a896fdbc67882c3fc7802451a943665080`
- Validator tests: `b075c238da7df8bf1daac05aded0dd4279b17f6d`
- CLI probes: `596d6deda64d336fdac530a9575ff43a022d1b54`
- DI registration: `c1c4aca017829734f05cd734cc128543c953754c`
- Fail-closed adapter tests: `5a58b7e6ee17819405d59b2264d86f4f7ece347b`
- Status service: `75d8bd6d2f9d7a7213871de0a6e0f84596039905`
- Status service DI registration: `f13842fd6c551089e552bfeea69f0f4ee54e51e7`
- Status service tests: `314121ce95441e4b89872611da17426792062b59`
- Fake-process seams: `6002cb6ff08981ced08bad95034ab1af842f635f`
- Testable CLI probes: `e3d246b5d10ba43483c72c22cfc4bf43f288b284`
- Parser fix: `841a8621ef27be6f1cd721802f3eaa0b7d9167d8`
- CLI fake-process tests: `fd607582f7a4225952703c96fd67cc8d4fa050cb`
- Authenticated status endpoint: `1f33bca9f6fb2083fd19db9fddbe65213aded9f4`
- Endpoint mapping: `89ff2120da74be82f2b53bfece8873eb8ebcb6b5`
- Cleanup: `d8c9662ad8f5931510019f1a176b0694ff891a38`
- Status service: `75d8bd6d2f9d7a7213871de0a6e0f84596039905`
- Status service DI registration: `f13842fd6c551089e552bfeea69f0f4ee54e51e7`
- Status service tests: `314121ce95441e4b89872611da17426792062b59`
- Fakeable process/locator abstractions: `6002cb6ff08981ced08bad95034ab1af842f635f`
- Fakeable CLI probes: `e3d246b5d10ba43483c72c22cfc4bf43f288b284`
- Parser fix: `841a8621ef27be6f1cd721802f3eaa0b7d9167d8`
- CLI fake-process tests: `fd607582f7a4225952703c96fd67cc8d4fa050cb`
- Authenticated status endpoint: `1f33bca9f6fb2083fd19db9fddbe65213aded9f4`
- Endpoint mapping: `89ff2120da74be82f2b53bfece8873eb8ebcb6b5`

## Next action
Follow `NEXT.md`. Current priority remains completing the provider bridge's real validation and safe self-inspection, while adding the required read-only hardware/software/runtime inventory, snapshot change detection, and benchmark reports that separately show measured current values, targets, previous baseline, deltas, and evidence. Existing `docs/SELF-ASSESSMENT-BENCHMARKS.md` has the accepted target metrics. All owner-PC current values remain UNKNOWN until the tests actually run. Do not claim runtime behavior or owner-PC authentication has been verified.

## After every task
Record completed files/behavior, exact commit/PR, test commands and observed results, verified behavior, unverified risks, next task, and minimal context files. Never include secrets, tokens, passwords, private keys, or payment data.


## Continuation session note — 2026-10-13
The owner authorized continuing work until an action on their PC is necessary. Keep work on `main`, preserve existing implementation, and give a clear stop-and-run instruction when Windows/.NET validation or CLI authentication is needed. Immediate priority is a small, testable, read-only environment inventory and deterministic snapshot diff integrated with the existing benchmark contracts—not a second assessment framework. Do not report the owner's actual hardware/software values until collected on the PC; unsupported fields must remain explicit. Existing code and tests still have not been compiled or executed in this environment.


## Environment inventory implementation status — 2026-10-13
- Added `src/Ryzhuk.Assistant.Core/Benchmarks/EnvironmentInventory.cs`: bounded read-only observations for OS/runtime, architecture, logical CPU count, runtime memory limit (explicitly not physical RAM), ready-drive total/free bytes, and presence-only checks for known developer/model executables. Physical RAM, GPU model, and driver versions stay `Unknown` until a Windows-specific provider is implemented.
- Baselines are serialized to `environment-inventory-baseline.json` in the assistant data root with schema/size validation and atomic replacement. Reports state whether a baseline is initial, persisted, in-memory only, or unavailable; changes are deterministic additions/removals/value-or-state changes. Collection does not execute discovered tools or expose PATH contents.
- Added owner-authenticated `GET /v1/assistant/environment-inventory` via the existing owner-auth middleware, plus `EnvironmentInventoryTests.cs`.
- Extended benchmark results with `TargetValue`, `PreviousBaseline`, and `Delta`; added a test for preserving them. Null means no measured baseline, not zero.
- **Not verified:** no .NET compile/test has run. GitHub Actions runs for current commits fail before steps with `runner_id=0`, blank runner name, and `steps=[]`; cause remains unknown and logs provide no compiler output. Do not treat the implementation as passing until a runner works.
- **Owner-PC gate:** after a successful build/test on any working .NET 10 runner, turn on the Windows PC to collect actual hardware/software baselines and validate real Claude/Codex CLI schemas/auth state. Do not report physical RAM/GPU/driver values before this step.


## Owner observability panel — 2026-10-13
- Updated src/Ryzhuk.Assistant.Api/DashboardEndpoints.cs with an Italian, responsive /assistant panel: service overview, environment inventory, agent CLI status, self-assessment, event stream, and a transparent availability list. Fields and actions have plain-language explanations; technical details are expandable.
- The panel asks for the owner token in-page memory only and does not write it to browser storage. Event payloads are rendered as text. The panel loads up to 100 recent envelopes from the bounded in-memory history endpoint and then can show the existing authenticated SSE stream. Event history is limited to 2,000 entries in the current process and is lost on service restart; it is not a durable archive.
- It explicitly states that microphone, webcam, screen capture, desktop-window observation, and browser observation are not enabled/connected here. Do not represent these as active until a real authorized module exists with visible indicators.
- The panel exposes existing backend data only; it is not yet a full persistent searchable trace of all intermediate agent-to-agent messages. A persistent event ledger and Windows hardware-specific RAM/GPU/driver discovery remain future work.
- NOT VERIFIED: the updated dashboard source has not been compiled or opened in a real browser. Existing GitHub Actions jobs were failing before any step with runner_id=0, no runner name and no steps. Owner-PC smoke test remains pending.

- The static GET /assistant page is now exempted from bearer authentication only so the owner can load the token-entry form. All /v1/assistant API routes remain behind OwnerBearerAuthMiddleware. This change has not yet been tested with an HTTP integration test.

- Added `tests/Ryzhuk.Assistant.Tests/OwnerBearerAuthMiddlewareDashboardTests.cs`: verifies that only GET /assistant is reachable without a bearer and that the API, non-GET dashboard path, and other paths remain unauthorized. Tests are committed but have not been executed.

## Bounded event history — 2026-10-13
- `AssistantEventBus` now keeps the most recent 2,000 event envelopes in a process-local queue and exposes `GetRecent(limit)` with a bounded result. `GET /v1/assistant/events/history?limit=100` exposes that view behind the existing owner bearer middleware.
- The Italian dashboard loads the latest 100 events, deduplicates history/live SSE entries by event ID, and translates common assistant lifecycle event types. This history is volatile and resets on process restart; it is not a complete record of every agent-to-agent intermediate message.
- `EventBusTests.cs` now tests requested ordering/limit and the 2,000-entry cap. `OwnerBearerAuthMiddlewareDashboardTests.cs` tests that only GET /assistant is exempt so the owner can load the token form; API routes remain protected.
- Verification is still blocked: the latest GitHub Actions quality jobs again fail before any step with `runner_id=0`, empty runner name, and `steps=[]`. No compilation/test output is available. A real .NET 10 runner and browser smoke test are still required.
