# scripts/ catalogue

Facts only: each description is the script's own synopsis (first lines), nothing more. "purpose unknown (no synopsis)" means the file has none.
Counting rule: a file appears exactly once as the FIRST cell of a row (`| \`name\` |`); other cells only cite it. Rules for new scripts: `.claude/rules/powershell-script.md`. Process: `docs/process/PROCESSO.md`.

## Root scripts (64 files, grouped by function)

### Gate / verify

| script | what it does | self-test |
|---|---|---|
| `verify.ps1` | Compact restore/build/test gate (Release, warnings = errors); prints unique diagnostics and one summary line per stage | `scripts/tests/verify-filter-selftest.ps1`, `scripts/tests/verify-lock-selftest.ps1`, `scripts/tests/verify-ram-selftest.ps1`, `scripts/tests/gate-selftest.ps1` |
| `gate-ledger.ps1` | Dot-sourced by verify.ps1: per-branch count of full gates, kept next to the gated-trees file | `scripts/tests/gate-selftest.ps1` |
| `gate-summary.ps1` | Shrinks a verify.ps1 log to at most 10 lines (no AI) | `scripts/tests/gate-selftest.ps1` |
| `summarize-failure.ps1` | Shrinks a failing gate log to at most 20 lines before an agent reads it | `scripts/tests/gate-selftest.ps1` |
| `select-tests.ps1` | Maps changed files to a dotnet test filter for `verify.ps1 -Stage fast -Changed` (iteration only) | `scripts/tests/gate-selftest.ps1` |
| `coverage-gate.ps1` | Diff coverage gate: share of added coverable src/ lines hit in a cobertura report vs the ratcheted threshold | `scripts/tests/gate-selftest.ps1` |
| `coverage-threshold.txt` | not a script: the ratcheted threshold read by coverage-gate.ps1 (data file, listed for completeness only) | none |
| `mutation-report.ps1` | Weekly report-only mutation testing (Stryker.NET) of the security core | `scripts/tests/gate-selftest.ps1` |
| `load-repro.ps1` | Reproduces a flaky test under CPU load (N burners, C cycles of the filtered test stage) | `scripts/tests/proc6-selftest.ps1` |
| `eval.ps1` | Runs the golden-case eval suite (Category=Eval) and prints a compact summary | none |
| `smoke-panel.ps1` | Isolated browser smoke test of the /assistant panel (temp data dir, temp token, headless Chrome/Edge) | none |
| `smoke-panel.mjs` | Headless Chrome/Edge (CDP) smoke test for the /assistant panel, Node, no npm deps (driven by smoke-panel.ps1) | none |
| `task-retro.ps1` | Three-line retrospective of a finished task (tokens, gates, review findings) | `scripts/tests/gate-selftest.ps1` |
| `ref.ps1` | Exact symbol lookup from the Roslyn code index (.index/symbols.tsv (generated)) | `scripts/tests/auto1-selftest.ps1` |
| `code-index.cs` | Precise code index for Ryzhuk Assistant (IMP-INDEX); file-based C# program that builds the index used by ref.ps1 | none |

### Git / task lifecycle / close

| script | what it does | self-test |
|---|---|---|
| `new-task.ps1` | One-call task start: worktree + branch from local main + job dir with a brief.md skeleton (no AI, no push) | `scripts/tests/auto1-selftest.ps1` |
| `close-task.ps1` | One-call task closer: checks, gitleaks over main..branch, `git merge --no-ff` (see its synopsis) | `scripts/tests/close-task-batch-selftest.ps1`, `scripts/tests/close-task-stop1-selftest.ps1`, `scripts/tests/proc6-selftest.ps1`, `scripts/tests/auto1-selftest.ps1` |
| `close-flow.ps1` | Mechanical tail of a task close in one command, run after close-task.ps1 merged the branch | `scripts/tests/flow1-selftest.ps1`, `scripts/tests/rambase1-selftest.ps1` |
| `integrate-task.ps1` | Integrates a finished task worktree into a branch: squash to one commit, rebase, fast-forward, optional plain push, remove worktree and branch | `scripts/tests/integrate-task-selftest.ps1` |
| `sync-git.ps1` | Keeps local main == origin/main with no stray branches (deterministic) | `scripts/tests/sync-git-selftest.ps1` |
| `install-sync-task.ps1` | Registers (or removes) the per-user scheduled task "RyzhukAssistant-SyncGit" | `scripts/tests/install-sync-task-selftest.ps1` |
| `publish-main-pr.ps1` | Publishes an already-scanned local main tip through a pull request (origin/main is protected) | `scripts/tests/publish-main-pr-selftest.ps1` |
| `scan-range-guard.ps1` | Shared by close-task.ps1 and sync-git.ps1 (dot-sourced): refuses a commit range in which scanned commits could suppress the gitleaks scan | `scripts/tests/sync-git-selftest.ps1`, `scripts/tests/integrate-task-selftest.ps1` |
| `ci-failures.ps1` | CI failure triage: check runs of one commit and, per failed job, failed test names and first error line (uses `gh api` only) | `scripts/tests/ci-failures-selftest.ps1` |
| `prev-check.ps1` | Session-start checks of the previous task session (OK/FAIL lines, read-only) | `scripts/tests/ops-selftest.ps1` |
| `mattina.ps1` | Morning queue: things an unattended run could not resolve, parked for the owner | `scripts/tests/mattina-selftest.ps1` |
| `install-hooks.ps1` | Installs the repository git hooks (pre-commit gitleaks scan + `dotnet format whitespace` check on staged `.cs`, commit-msg `Task:` trailer) into the shared hooks directory | none |

### Process v2: briefs, review, lessons

| script | what it does | self-test |
|---|---|---|
| `make-brief.ps1` | Builds a subagent brief in one step (fixed head + task part), then runs lint-brief.ps1 | `scripts/tests/flow1-selftest.ps1`, `scripts/tests/pv2-agents-selftest.ps1` |
| `context-pack.ps1` | Builds the `Refs:` block of a brief: exact `file:start-end` ranges for symbols and paths | `scripts/tests/cloud2-selftest.ps1`, `scripts/tests/auto1-selftest.ps1` |
| `pick-reviewer.ps1` | Chooses the independent reviewer for a diff from the touched paths (revisore-codice, revisore-sicurezza or both) | `scripts/tests/proc3-selftest.ps1`, `scripts/tests/pv2-agents-selftest.ps1` |
| `review-pack.ps1` | Builds ONE file with the minimum context a reviewer needs (brief criteria, recommendation, diff stat and diff) | `scripts/tests/proc3-selftest.ps1`, `scripts/tests/flow1-selftest.ps1` |
| `review-dispatch.ps1` | Turns a finished task branch into ready-to-send reviewer prompts (runs review-pack.ps1) | `scripts/tests/flow1-selftest.ps1` |
| `lessons-add.ps1` | Appends one lesson `- <date> | <area> | <cause> | <rule>` to docs/process/LEZIONI.md without duplicates | `scripts/tests/cmx4-selftest.ps1` |
| `agent-usage.ps1` | Agent usage report: measures every subagent run from the local Claude Code transcripts (read-only) | `scripts/tests/agent-usage-selftest.ps1` |
| `audit-export.ps1` | Secret-free summary of STATO.json, events, ledger and cloud costs for AUDIT-PROC (runs on the cloud) | `scripts/audit-export.selftest.ps1` |
| `audit-export.selftest.ps1` | Throwaway-dir self-test for audit-export.ps1 | itself |

### Cloud

| script | what it does | self-test |
|---|---|---|
| `cloud-launch.ps1` | One launcher for a cloud task: checks (task not on origin and in_coda; a task already in `cloud-runs.json` is refused, `-AllowRerun` relaunches it only with the owner's approval and prints `RERUN <Id>`), gitleaks on the brief, publishes it on `brief/<ID>`, prints a short prompt and the RemoteTrigger body; `-Cleanup` removes the brief branch | `scripts/tests/cloud2-selftest.ps1`, `scripts/tests/cloudshort1-selftest.ps1` |
| `cloud-merge.ps1` | Merges a finished cloud branch task/CLOUD-* into local main with gate, secret scan and PR publication; also -SyncOnly | `scripts/tests/cloud-merge-selftest.ps1` |
| `cloud-parity-check.ps1` | Mechanical cloud-parity check: prompt template, repo files it needs and the hash list agree | `scripts/tests/cloud2-selftest.ps1` |
| `cloud-cost-report.ps1` | Cloud run cost and liveness report (actual vs estimate per run) | `scripts/tests/token1-selftest.ps1` |
| `cloud-notify.sh` | Sends Telegram messages (ACK / REPORT / BLOCKED) from a cloud session to the owner | `scripts/tests/cloud2-selftest.ps1`, `scripts/tests/token1-selftest.ps1` |
| `cloud-notify-format.py` | Formats one cloud-notify message as Telegram HTML (stdlib only) | `scripts/tests/cloud_notify_format_test.py` |

### Docs / lint

| script | what it does | self-test |
|---|---|---|
| `check-docs.ps1` | Documentation hygiene gate: *.md / *.json valid UTF-8, docs/ROADMAP.json parses | none |
| `check-instruction-drift.ps1` | Deterministic drift check between CLAUDE.md / AGENTS.md and the repo | `scripts/check-instruction-drift.selftest.ps1`, `scripts/tests/pv2-docs-selftest.ps1` |
| `check-instruction-drift.selftest.ps1` | Self-test of check-instruction-drift.ps1 on throwaway repos under %TEMP% | itself |
| `lint-docs-size.ps1` | Caps the line count of CLAUDE.md and AGENTS.md (warn or enforce mode) | `scripts/tests/lint-docs-size-selftest.ps1` |
| `lint-agents.ps1` | Mechanical check of the subagent definitions in .claude/agents/*.md | `scripts/tests/agentcfg1-selftest.ps1`, `scripts/tests/pv2-agents-selftest.ps1` |
| `lint-automazioni.ps1` | Mechanical check of the automations registry scripts/rz/automazioni.toml | `scripts/tests/lint-automazioni-selftest.ps1` |
| `lint-brief.ps1` | Mechanical check of a subagent brief before launch (the eight process-v2 fields) | `scripts/tests/process-selftest.ps1`, `scripts/tests/pv2-agents-selftest.ps1`, `scripts/tests/flow1-selftest.ps1` |
| `lint-rapporto.ps1` | Lints an agent report against report schema v1 (docs/process/RAPPORTO-SCHEMA.md) | `scripts/tests/lint-rapporto-selftest.ps1` |
| `lint-strumenti.ps1` | Mechanical check of docs/process/STRUMENTI.md (external tools registry) | `scripts/tests/pv2-strumenti-selftest.ps1` |
| `lint-tests.ps1` | Flags raw audit-count assertions in tests/ (plus further rules in its synopsis) | `scripts/tests/lint-tests-selftest.ps1` |
| `lint-tests.allow` | not a script: allow list read by lint-tests.ps1 (data file, listed for completeness only) | none |
| `status.ps1` | Renders the status blocks from docs/ROADMAP.json into docs/PROJECT_STATUS.md and NEXT.md | `scripts/tests/auto1-selftest.ps1` |
| `docs-sync.ps1` | Mechanical docs sync after a task closes: sets the task status in docs/ROADMAP.json, then runs status.ps1 | `scripts/tests/auto1-selftest.ps1` |
| `docs-search.py` | Offline SQLite FTS5 full-text search over Ryzhuk Assistant documents (`build` / `query`) | `scripts/tests/docs_search_test.py` |

### Assistant operation (owner machine)

| script | what it does | self-test |
|---|---|---|
| `start-assistant.ps1` | Starts the assistant and opens the panel in one click (USE1a) | none |
| `stop-assistant.ps1` | Stops the host started by start-assistant.ps1 (only the pid in its pid file) | `scripts/tests/process-selftest.ps1` |
| `install-shortcut.ps1` | Creates the desktop shortcut "Ryzhuk Assistant" that starts the assistant in one click | none |
| `package-velopack.ps1` | Builds the per-user Velopack package of the tray app and records its hash in the owner's hash list | `scripts/tests/package-velopack-selftest.ps1` |
| `ram-guard.ps1` | RAM Guard: frees RAM by closing useless processes under memory pressure (code in `scripts/ram-guard/`) | `scripts/tests/ram-guard-selftest.ps1` |
| `rz.ps1` | Thin wrapper for the rz CLI (`python -I scripts/rz <args>`) | none |
| `localpersonalai-install.sh` | purpose unknown (no synopsis) | none |
| `localpersonalai-update.sh` | purpose unknown (no synopsis) | none |

## scripts/hooks/ (git hooks, installed by install-hooks.ps1)

| script | what it does | self-test |
|---|---|---|
| `commit-msg` | Task traceability: adds the trailer `Task: <ID>` from CLAUDE_TASK_ID or the branch name task/<ID>[-<slug>] | `scripts/tests/proc3-selftest.ps1` |
| `pre-commit` | Secret scan on staged changes with gitleaks; blocks the commit on any leak. After a clean scan, staged `.cs` files must pass `dotnet format whitespace --verify-no-changes` (fails closed if dotnet is missing) | `scripts/tests/precommit-selftest.ps1` |

## scripts/ram-guard/ (RAM Guard units, dot-sourced by ram-guard.ps1; self-test `scripts/tests/ram-guard-selftest.ps1`)

| file | what it does |
|---|---|
| `Classify.ps1` | Classification and victim selection (pure, no OS calls) |
| `Cli.ps1` | Command line operations |
| `Config.ps1` | Data dir and owner configuration |
| `Cycle.ps1` | Cycle, closing of one process, modes (fail closed) |
| `DenyList.ps1` | Fixed deny list (lives in code on purpose) |
| `Events.ps1` | JSONL event log |
| `Facts.ps1` | System facts (the only file that talks to the OS) |
| `Protect.ps1` | Protections (allow-list design, pure) |
| `catalog.json` | not a script: data file (listed for completeness) |
| `ram-guard.recommended.json` | not a script: data file (listed for completeness) |

## scripts/tools-mirror/ (zero-token idle bots and their registration)

| file | what it does | self-test |
|---|---|---|
| `gate_idle.py` | Idle gate bot: runs the full gate on main when the machine is idle (stdlib only) | `scripts/tools-mirror/test_gate_idle.py` |
| `pulitore_finestre.py` | Zero-token closer of idle task windows (+ optional RAM hogs on low RAM) | `scripts/tools-mirror/test_pulitore_finestre.py` |
| `register-gate-idle.ps1` | Registers (idempotent) the Task Scheduler job that runs gate_idle.py every 10 minutes | none |
| `register-pulitore-finestre.ps1` | Registers (idempotent) the Task Scheduler job that runs pulitore_finestre.py every 10 minutes | none |
| `test_gate_idle.py` | Self-test of gate_idle (fake state, git, lock, RAM, process, spawner) | itself |
| `test_pulitore_finestre.py` | Self-test of pulitore_finestre (fake process table, killer, clock) | itself |

## scripts/rz/ (rz CLI + daemon, Python stdlib; data files: automazioni.toml, rz.example.toml, panel/index.html, hooks/settings.proposed.json, .gitignore)

| file | what it does |
|---|---|
| `__main__.py` | rz CLI: talks to the daemon on loopback, never writes STATO.json itself |
| `config.py` | rz configuration: one rz.toml, environment overrides RZ_DATA / RZ_PORT / RZ_CONFIG |
| `daemon.py` | rz daemon: single instance, the only writer of STATO.json, tick loop of the enabled modules |
| `docs.py` | `rz docs --write|--check`: renders the generated blocks from docs/ROADMAP.json |
| `events.py` | Event archive of the panel: one JSONL file, appended by the daemon only |
| `ipc.py` | Loopback IPC between the rz CLI and the daemon |
| `metrics.py` | `rz metrics --since <date>`: minutes and tokens per task, share of `normale` tasks |
| `state.py` | STATO.json store: validated read, atomic write, backup, restore |
| `stato.py` | Single source of truth for the Ryzhuk task pipeline (state machine CLI) |
| `terminal.py` | Level 4 terminal commands (`rz git push|force-push|branch-delete`, `rz kill`, `rz stato set`, `rz token` ...) |
| `usage.py` | Usage windows, context fill and token sources (counts and estimates only) |
| `winproc.py` | Windows process identity and job objects (ctypes, stdlib only) |
| `register-watchdog.ps1` | Builds (and only with -Register registers) the external scheduled task "RyzhukRzWatchdog" (self-test `scripts/tests/rz-watchdog-register-selftest.ps1`) |
| `scripts/rz/hooks/rz_hook.py` | Minimal Claude Code hook client: forwards the hook event to rz, always exits 0 within 1 s |
| `scripts/rz/hooks/rz_statusline.py` | Claude Code `statusLine` command: appends a numbers-only sample to usage.jsonl |
| `scripts/rz/modules/__init__.py` | rz modules; each file defines a Module subclass |
| `scripts/rz/modules/base.py` | Common interface of the rz modules |
| `scripts/rz/modules/auto.py` | Registry of the automations and the `rz auto` commands |
| `scripts/rz/modules/costi.py` | Token and cost per task from Claude transcripts, cloud alarm |
| `scripts/rz/modules/gate.py` | Area batches (`rz batch merge|overlap|close`) and the proof of green (`rz gate prove`) |
| `scripts/rz/modules/lancio.py` | `rz launch <id>|--next` |
| `scripts/rz/modules/liveness.py` | Coordinator heartbeat, dead task sessions, rz heartbeat, doctor checks, external watchdog decision |
| `scripts/rz/modules/pannello.py` | Event archive fed by the Claude Code hooks, cache/cost figures, the control page |
| `scripts/rz/modules/pulizia.py` | Closes what a finished task left behind, and idle task windows |
| `scripts/rz/modules/ram.py` | RAM baseline at task start, release at task end, check around each gate |
| `scripts/rz/modules/telegram.py` | The only rz path that sends to Telegram |

### scripts/rz/tests/ (run with python; one test file per module)

| file | what it does |
|---|---|
| `support.py` | Shared helpers for the rz tests (everything under a fresh %TEMP% dir) |
| `compat_cases.py` | Command cases shared by test_compat and fixtures/make_legacy_expected.py |
| `scripts/rz/tests/fixtures/make_legacy_expected.py` | Regenerates legacy_expected.json by running the original stato.py on a temp copy of legacy_STATO.json |
| `test_auto.py` | Tests the auto module registry |
| `test_cli.py` | Tests the rz CLI (daemon down, idempotent pause/resume, usage errors, docs and metrics) |
| `test_compat.py` | Checks the rz stato.py wrapper prints exactly what the legacy stato.py printed |
| `test_costi.py` | Tests the costi module |
| `test_events.py` | Tests the event archive (events.EventStore) |
| `test_gate.py` | Tests the gate module on throwaway git repos |
| `test_hook.py` | Tests hooks/rz_hook.py |
| `test_ipc.py` | Tests the loopback IPC |
| `test_lancio.py` | Tests the lancio module |
| `test_liveness.py` | Tests the liveness module |
| `test_pannello.py` | Tests the panel module |
| `test_pulizia.py` | Tests the pulizia module (fakes only) |
| `test_ram.py` | Tests the ram module (simulated facts only) |
| `test_restart.py` | Tests `rz doctor --restart` |
| `test_state.py` | Tests StateStore |
| `test_telegram.py` | Tests the telegram module |
| `test_terminal.py` | Tests the level 3-4 terminal commands |
| `test_usage.py` | Tests usage parsing and windows |
| `test_winproc.py` | Tests winproc |

## scripts/tests/ (self-tests; throwaway dirs under %TEMP%, never the real data dir; `.ps1` run with `powershell -NoProfile -File`, `.py` with `python -I`)

| file | what it tests (synopsis) |
|---|---|
| `agent-usage-selftest.ps1` | agent-usage.ps1 on a throwaway fixture tree |
| `agentcfg1-selftest.ps1` | lint-agents.ps1 on throwaway agent files |
| `auto1-selftest.ps1` | AUTO1 helpers: new-task.ps1, gate-summary.ps1 and others named in its synopsis |
| `ci-failures-selftest.ps1` | ci-failures.ps1 with a fake gh |
| `close-task-batch-selftest.ps1` | close-task.ps1 (batch behaviour; no synopsis text beyond the header) |
| `close-task-stop1-selftest.ps1` | close-task.ps1 resolving "STOP 1: git branch -d failed" itself |
| `cloud-merge-selftest.ps1` | cloud-merge.ps1 on throwaway repos |
| `cloud2-selftest.ps1` | cloud-launch.ps1, cloud-parity-check.ps1 and run recording (CLOUD2) |
| `cloudshort1-selftest.ps1` | cloud-launch.ps1 short prompt, brief branch, TRIGGER-BODY, gitleaks fail-closed, -Cleanup (CLOUDSHORT1) |
| `cloud_notify_format_test.py` | cloud-notify-format.py (stdlib, offline) |
| `cmx4-selftest.ps1` | lessons-add.ps1 owner + expiry fields |
| `docs_search_test.py` | docs-search.py |
| `flow1-selftest.ps1` | FLOW1: make-brief.ps1, lint-brief.ps1, review dispatch |
| `gate-selftest.ps1` | OPS2c gate tooling: verify.ps1 repeat-gate refusal, select-tests.ps1, summarize-failure.ps1 and others |
| `install-sync-task-selftest.ps1` | install-sync-task.ps1 |
| `integrate-task-selftest.ps1` | integrate-task.ps1 in throwaway git repos |
| `lint-automazioni-selftest.ps1` | lint-automazioni.ps1 |
| `lint-docs-size-selftest.ps1` | lint-docs-size.ps1 |
| `lint-rapporto-selftest.ps1` | lint-rapporto.ps1 (fixtures in `scripts/tests/fixtures/`) |
| `lint-tests-selftest.ps1` | lint-tests.ps1 |
| `mattina-selftest.ps1` | mattina.ps1 in a throwaway directory |
| `ops-selftest.ps1` | prev-check.ps1 on a throwaway repo + ledger |
| `package-velopack-selftest.ps1` | package-velopack.ps1 (-PackageDir) on throwaway folders |
| `precommit-selftest.ps1` | scripts/hooks/pre-commit in a throwaway git repo |
| `proc1-selftest.ps1` | PROC1: stato.py show / move --chain and ledger-entry.py on throwaway dirs |
| `proc2-selftest.ps1` | PROC2: verify.ps1 -RequireIdle / -CheckIdleOnly and the last-gate.json record |
| `proc3-selftest.ps1` | PROC3/PROC4: commit-msg hook, review-pack.ps1, pick-reviewer.ps1 |
| `proc6-selftest.ps1` | PROC6: lint-brief Rule files check, load-repro.ps1 and others named in its synopsis |
| `process-selftest.ps1` | OPS2b process tooling: guard-read.ps1, lint-brief.ps1 and others |
| `publish-main-pr-selftest.ps1` | publish-main-pr.ps1 on throwaway repos |
| `pv2-agents-selftest.ps1` | Process v2 stage 1: six agents, risk-based reviewer, generated briefs |
| `pv2-docs-selftest.ps1` | Process v2 stage 8: documents (PROCESSO.md, CLAUDE.md consistency) |
| `pv2-restart-selftest.ps1` | `rz doctor --restart` on a throwaway STATO.json |
| `pv2-strumenti-selftest.ps1` | lint-strumenti.ps1 on fixture registries plus the real registry |
| `ram-guard-selftest.ps1` | RAM Guard (ram-guard.ps1 and `scripts/ram-guard/`) |
| `rambase1-selftest.ps1` | the "RAM baseline" step of close-flow.ps1 |
| `rz-watchdog-register-selftest.ps1` | purpose unknown (no synopsis text beyond the header; name suggests rz/register-watchdog.ps1) |
| `sync-git-selftest.ps1` | sync-git.ps1 on throwaway repos |
| `token1-selftest.ps1` | cloud-cost-report.ps1, lint-brief stable-prefix warning, settings.json wiring |
| `verify-filter-selftest.ps1` | the verify.ps1 effective xUnit filter via -ShowFilter |
| `verify-lock-selftest.ps1` | gate serialisation (machine-wide lock) in verify.ps1 |
| `verify-ram-selftest.ps1` | the free-RAM wait of verify.ps1 |
