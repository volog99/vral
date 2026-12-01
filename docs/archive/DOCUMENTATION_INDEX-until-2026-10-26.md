# Documentation Index

Use this as the first map before opening detailed documents.

## Required First Reads

- `AGENTS.md`
- `NEXT.md` — only the active task section
- `docs/AI-HANDOFF.md` — only the latest section
- `CHANGELOG-DECISIONS.md` and `docs/DEVELOPMENT-PROTOCOL.md` — only when the task touches a decision or the protocol (grep the DEC id)

The list below is the preserved 2026-10-09 documentation inventory, not an
exhaustive index of later additions. Current task and verification evidence
live in `NEXT.md` and `docs/AI-HANDOFF.md`.

## Search

- Offline full-text search over docs, sessions notes and memory (no whole-file reads): `python -I scripts/docs-search.py query "terms" [--area docs|sessions|memory|all] [--limit 10] [--context 1]` (output capped at 3500 chars, snippets redacted).
- `python -I scripts/docs-search.py build` refreshes the incremental index (hash per file); `query` auto-builds when missing. Index: `C:\Users\volob\.claude\tools\sessions\docs-index\docs.sqlite` (outside git).
- Self-test: `python -I scripts/tests/docs_search_test.py`.

## Scripts and archives (2026-10-15)

- `scripts/check-docs.ps1` — docs hygiene gate: valid UTF-8 for `*.md`/`*.json`, `docs/ROADMAP.json` parses; prints `DOCS PASS (n files)`.
- `scripts/mattina.ps1` — morning queue (`docs/process/MATTINA.json`): items an unattended run could not resolve; no args lists them, `-Run` runs the ready ones (repo-relative `.ps1` + args, no command strings), `-Done <id>` closes a decision, `-Add` parks one. Zero AI tokens; selftest `scripts/tests/mattina-selftest.ps1`.
- `scripts/status.ps1 [-Check]` — renders the status blocks (between `<!-- status:begin -->` / `<!-- status:end -->`) of `docs/PROJECT_STATUS.md` and `NEXT.md` from `docs/ROADMAP.json`, the single status source; `-Check` exits 1 if stale.
- `docs/archive/NEXT-until-2026-10-15.md` — verbatim previous `NEXT.md` (per-task implementation notes, TASK-003c/004/005 history).
- `docs/archive/AI-HANDOFF-until-2026-10-15.md` — verbatim previous `docs/AI-HANDOFF.md` (all sections up to 2026-10-15).

- `docs/archive/README.md` — index of archived material (2026-10-22): former `docs/cloud-reports/`, `docs/audits/` (dated), one-off briefs, BLOCK-3..5 notes. History only.

## Moved documents (2026-10-22)

Older entries in `CHANGELOG-DECISIONS.md`, `docs/archive/` and `docs/superpowers/` still cite the former paths; they are history and left unchanged.

| Former path | Current path |
|---|---|
| `docs/AI-CODING-AGENT-INTEGRATION.md`, `ASSISTANT-ARCHITECTURE.md`, `CAPABILITY-SECURITY.md`, `LOCAL_AI_POCKETPAL_INTEGRATION.md`, `LOCAL_PERSONAL_AI_REPOSITORY.md`, `SELF-ASSESSMENT-BENCHMARKS.md` | `docs/architecture/` (same file name) |
| `docs/TOKEN-EFFICIENCY.md` | `docs/process/TOKEN-EFFICIENCY.md` |
| `docs/PIANO-FASI-SUCCESSIVE.md` | `docs/vision/PIANO-FASI-SUCCESSIVE.md` |
| `docs/BLOCK-3..5-*.md`, `docs/cloud-reports/`, `docs/audits/` (dated) | `docs/archive/` (see its README) |

Root of `docs/` keeps the control documents (`AI-HANDOFF.md`, `DEVELOPMENT-PROTOCOL.md`, `DOCUMENTATION_INDEX.md`, `PROJECT_STATUS.md`, `ROADMAP.json`) plus two reference documents: `PROGETTAZIONE_RYZHUKASSISTANT.md` (design, newest sections §24) and `AUDIT_TECNICO_2026-10-23.md` (dated snapshot). `docs/cloud-reports/` is live again for in-flight cloud reports (finished ones go to `docs/archive/cloud-reports/`). 2026-10-26 tidy-up: plans of finished tasks and the 2026-10-15 research are merged verbatim into `docs/archive/plans-2026-10-finished.md` and `docs/archive/research-2026-10-15.md`.

## Existing Markdown Documents

- `docs/sources/intervista-2026-10-25/` (4 unchanged source files of the 2026-10-25 owner interview; design input, not evidence of implementation; integrated in `docs/PROGETTAZIONE_RYZHUKASSISTANT.md` sec. 24, DEC-035)
- `docs/architecture/infrastructure-control-plane.md`
- `docs/architecture/infrastructure-provider-contract.md`
- `docs/architecture/ASSISTANT-ARCHITECTURE.md`
- `docs/archive/blocks/BLOCK-3-WINDOWS-CONTROL.md`, `BLOCK-4-PERMISSION-AUDIT.md`, `BLOCK-5-WINDOWS-SCOPE.md` (archived 2026-10-22)
- `docs/architecture/AUDIT-STORAGE-GROWTH-DESIGN.md` (moved from `docs/audits/`, 2026-10-22)
- `docs/architecture/CAPABILITY-SECURITY.md`
- `docs/operations/infrastructure-adapter-status.md`
- `docs/operations/infrastructure-bootstrap.md`
- `docs/operations/infrastructure-credentials.md`
- `docs/operations/infrastructure-preflight.md`
- `docs/operations/searxng.md`
- `docs/operations/USAGE-CAPS.md` (how a usage cap is set and raised: only `PUT /budget/usage-caps`)
- `docs/PROJECT_STATUS.md`

## Design specs and plans (post 2026-10-09)

- `docs/vision/RyzhukAssistant_Visione_e_Requisiti_v1.0.docx` (+ `VISIONE-E-REQUISITI-v1.0.txt`) — owner vision v1.0 (2026-10-15): goal-driven entrepreneurial assistant, budget, Mac Studio target, autonomy levels 1-4. Source document, do not edit.
- `docs/vision/PIANO-INTEGRAZIONE-VISIONE.md` — approved integration plan (2026-10-15): phases V1-V9 = TASK-040..048 (fase-11).
- `docs/vision/research/research-components.md` and `research-devspeed.md` — online research (2026-10-15): reusable components per vision area (licenses flagged, some marked "verify") and faster-development methods. Design input, not evidence. **[archived 2026-10-26 in `docs/archive/research-2026-10-15.md`]**
- `docs/vision/research/PIANO-MIGLIORAMENTO-AZ.md` + `az-*.md` — A-Z improvement research (2026-10-15): package F ranked by benefit/effort (Claude Code, .NET, process/evals, Android/security/release). Proposed; design input. **[archived 2026-10-26 in `docs/archive/research-2026-10-15.md`]**
- `docs/vision/MIGLIORAMENTI-2026-10-16.md` — owner-approved improvement list (2026-10-16): §0 "local brain, external executors" architecture binds the rest; K = executors (EXEC1/EXEC2), A1 = QA1, E1/E2 = SEC1, H1 = OBS1, F2 = MCP1. Design input, not evidence of implementation.
- `docs/vision/OPPORTUNITA-ED-ESPERIMENTI.md` — opportunities, experiments, owner requests and owner-rules register (owner-delegated definition, DEC-028): §1-2 implemented by TASK-045e, §3-§6 design for 047a/047b, §7 binding (local brain, external executors).
- `docs/vision/PIANO-FASI-SUCCESSIVE.md` — Piano delle fasi dopo la Fase 1 (Fase 2..10): gap analysis, task descriptions, security classification, recommended order, owner verification milestones (2026-10-14).
- `docs/superpowers/specs/2026-10-13-agent-activity-design.md` — "Attività agenti" panel: who did what, tokens, cost, Max quota (approved by the owner 2026-10-13).
- `docs/superpowers/specs/2026-10-13-approved-coding-agent-tasks-design.md` — approved coding-agent tasks (TASK-003c): bounded Claude Code runs in an isolated clone at the approved SHA, patch-only delivery, dual hash-bound approvals, tripwire, error table, and threat model (security review applied 2026-10-14).
- `docs/superpowers/plans/2026-10-13-agent-activity.md` — implementation plan for the spec above (Phase 1 detailed: tasks 0–8; Phases 2–3 outlined). Superseded from Task 3 on by the r2 plan. **[archived 2026-10-26 in `docs/archive/plans-2026-10-finished.md`]**
- `docs/superpowers/plans/2026-10-13-agent-activity-r2.md` — r2 plan (roadmap first, spec §13): tasks 3–11 (used for TASK-006 implementation). **[archived 2026-10-26 in `docs/archive/plans-2026-10-finished.md`]**
- `docs/superpowers/plans/2026-10-14-approved-coding-agent-tasks.md` — implementation plan for approved coding tasks: tasks 1-11 with review cadence, security review checklist and parallelism notes. **[archived 2026-10-26 in `docs/archive/plans-2026-10-finished.md`]**
- `docs/ROADMAP.json` — owner roadmap in Italian, kept up to date by agents at every closed step; shown in "A che punto siamo" on `/assistant`.
- `docs/process/PROCESSO.md` — **canonical process rules** (owner 2026-10-18): roles, task cycle, RAM, gate policy, git sync, tokens, cloud. Supersedes conflicting rules in PROTOCOL/START-WORK/SKILL.
- `docs/process/COMUNICAZIONE.md` — single registry of communication rules COM1..COM8 (ID, rule, automatic check, state trial|armed, removal criterion); all seeded in state `trial` (COM0). Research archive and design input: `docs/process/ricerca/COMUNICAZIONE-RICERCA.md` (rule numbers cited as R<n>).
- `docs/process/SQUADRA.md` — guida breve dell'owner per la squadra multi-modello (setup una tantum, comandi quotidiani, divieti); `docs/process/PROC-TEAM-PIANO.md` — piano approvato della squadra (DEC-029, 2026-10-21); regole in `PROCESSO.md` §13.
- `docs/process/` — task-process tooling (OPS2b, 2026-10-16): `briefs/*.md` brief templates per task type, `RECURRING-FINDINGS.md` checklist pasted into every brief; used with `scripts/lint-brief.ps1`, `scripts/context-pack.ps1`, `scripts/pick-reviewer.ps1` (self-test `scripts/tests/process-selftest.ps1`). Process v2 stage 1 (2026-10-23): briefs generated by `scripts/make-brief.ps1 -Task <id>` (fixed head `briefs/TESTA.txt` + 8 fields), `LEZIONI.md` lessons per area via `scripts/lessons-add.ps1`, last line `REVIEWER: ...` of `pick-reviewer.ps1` (self-test `scripts/tests/pv2-agents-selftest.ps1`).
- `docs/process/RAPPORTO-SCHEMA.md` — agent report schema v1 (`verdict:`, `finding:`, `criterio N:`, `non verificato:`; rules R01-R06, warn or enforce), checked by `scripts/lint-rapporto.ps1` (self-test `scripts/tests/lint-rapporto-selftest.ps1`) — CMX1.
- `docs/process/RIPARTENZA.md` — process v2 stage 9: restart checklist (`rz doctor --restart`, self-test `scripts/tests/pv2-restart-selftest.ps1`) and rollback plan (disarm module, reactivate old script, `process_version: 1` last).
- `docs/process/SECURITY-PATHS.txt` — the ONE list of security-sensitive paths (read by `scripts/pick-reviewer.ps1`, cited by `.claude/rules/security.md`); `docs/process/PERMISSIONS-PROPOSED.md` — permission rules for the owner to paste (deny `--no-verify`/force-push, stall-free allows, closed process list), nothing applied — PROC-AUDIT-FIX, 2026-10-20. Token hygiene: `docs/process/PROCESSO.md` §13.
- `docs/process/TEST-SPEED.md` (top-20 slow tests, one idle-run measurement, dotnet-tia status), `docs/process/LSP-NOISE.md` (worktree LSP noise, `omnisharp.json`), `scripts/audit-export.ps1` (secret-free STATO/ledger export for AUDIT-PROC; self-test `scripts/audit-export.selftest.ps1`) — PROC5, 2026-10-19.
- `docs/process/PROCESSO.md` sec. 15 (process v2, 2026-10-23: supersedes the 2026-10-18 version; review-file rule, quality rules sec. 5c, scripts-before-AI, `gate-tier.ps1` retired). `docs/process/STRUMENTI.md` — external tools registry (spec 6e), checked by `scripts/lint-strumenti.ps1` (self-test `scripts/tests/pv2-strumenti-selftest.ps1`). `scripts/rz/automazioni.toml` — automation registry (spec 6f), checked by `scripts/lint-automazioni.ps1` (self-test `scripts/tests/lint-automazioni-selftest.ps1`). `scripts/check-docs.ps1` runs `rz docs --check` by default (`-NoGenerated` to skip).
- `docs/process/AGENT-CONFIG.md` — agent frontmatter tiers (model/effort/maxTurns caps), `scripts/lint-agents.ps1` (self-test `scripts/tests/agentcfg1-selftest.ps1`), permission-classifier limits — AGENTCFG1, 2026-10-19.
- `scripts/agent-usage.ps1 [-ProjectsDir] [-ProjectFilter] [-Since] [-Json]` — read-only report of subagent runs from the local Claude Code transcripts, grouped by agent x model x effort (DEC-031, `/resoconto`); self-test `scripts/tests/agent-usage-selftest.ps1`.
- `scripts/ci-failures.ps1 [-Sha] [-Pr] [-Repo] [-All]` — CI triage via `gh api` only: check runs of a commit, failed test names + first error line + `Failed!` summary per failed job, `STALE:` for a non-head sha, 40-line cap (TOOLS1, DEC-032); self-test `scripts/tests/ci-failures-selftest.ps1`.
- `scripts/integrate-task.ps1 -Worktree -Into [-Message] [-Push [-NoSecretScan] [-GitleaksCmd]] [-KeepBranch]` — squash + rebase + ff-only merge of a task worktree into a non-main branch, plain (never forced) push after scan-range-guard + gitleaks (`--ignore-gitleaks-allow`, `-m`, config and ignore list from origin/main), worktree/branch removal (TOOLS1, DEC-032); self-test `scripts/tests/integrate-task-selftest.ps1`. `scripts/lint-tests.ps1` rules (raw audit count, raw read of the live audit log, File.Delete+CreateDirectory): self-test `scripts/tests/lint-tests-selftest.ps1`.
- `.github/workflows/secrets.yml` — CI secret scan of every push and PR: pinned gitleaks 8.30.1 (SHA-256 verified), range base..head (new branch/force push: merge-base with origin/main) with `-m` for merge diffs, config and .gitleaksignore from origin/main only, bare mirror + `--ignore-gitleaks-allow`; push runs never cancelled (TOOLS1 review F2).
- `docs/process/TOKEN-EFFICIENCY.md` — measured token spend of agent sessions (2026-10-14) and the reading/gate/slice-size rules applied to `.claude/agents` and the `ryzhuk-task` skill.
- `docs/superpowers/specs/2026-10-16-ram-guard-design.md` — RAM Guard (RAMGUARD1, 2026-10-16): bot PowerShell senza LLM che libera RAM chiudendo i processi inutili (modalità observe/dryrun/active, `-Arm`, deny list nel codice, eventi JSONL). Uso e file in `README.md` sezione «RAM Guard»; codice `scripts/ram-guard.ps1` + `scripts/ram-guard/`; self-test `scripts/tests/ram-guard-selftest.ps1`.
- [CLOUD-RUNBOOK](../operations/CLOUD-RUNBOOK.md) — cloud session limits, token and cache discipline, setup additions
- [REQUISITI_MATRICE](../REQUISITI_MATRICE.md) — matrice requisito → codice → test → stato → gap per le sez. 1-25 della progettazione, con gap ordinati per rischio (DOC-MATRIX1, 2026-10-25; ispezione statica, nessuna riga «verified»)
