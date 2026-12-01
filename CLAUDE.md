# CLAUDE.md — Ryzhuk Assistant

Rules for every agent live in `AGENTS.md` (authoritative). This file only adds
Claude Code specifics. Keep it short and stable: it is loaded and cached every session.

## Process rules
Single source: `docs/process/PROCESSO.md` (process v2 rules in sec. 15; supersedes the 2026-10-18 version). Other process files only cite it.

## Orientation (read in this order, only what the task needs)
`AGENTS.md` first. Required reading is only the active task in `NEXT.md` and the latest section of
`docs/AI-HANDOFF.md`; `CHANGELOG-DECISIONS.md` / `docs/DEVELOPMENT-PROTOCOL.md` only when the task needs them (grep).
Status source: `docs/ROADMAP.json` (`scripts/status.ps1`). These supersede the 2026-10-09 cleanup snapshot.
Use `docs/DOCUMENTATION_INDEX.md` only to locate task-specific detail.
Design sources (grep the section/task ID, never read whole): `C:\work\_volo\projects\ryzhukai.net\docs\`
`07_RYZHUK_ASSISTANT_SPEC.md`, `10_NEXT_TASKS_FOR_CLINE.md`, `rfcs/RFC-008…`, `RFC-009…`, `RFC-020…`.

## Working rules
- Do not read every PDF or Markdown file by default; prefer grep + narrow reads.
- `docs/sources/`, `docs/superpowers/`, RFCs and old plans are design input, not evidence of implementation.
- Before changing behavior, inspect the relevant source and its nearest tests.
- Locate code with `powershell -NoProfile -File scripts/ref.ps1 <Symbol>` (exact file:start-end from the Roslyn index), then Read with offset=start and limit=end-start+1; Grep for text that is not a symbol.
- Never run the assistant host (`serve`, `token …`, `infra …`) against the real data dir (`%LOCALAPPDATA%\RyzhukAssistant`): set `RYZHUK_ASSISTANT_DATA`, `RYZHUK_ASSISTANT_PORT` and `RYZHUK_ASSISTANT_MISSIONS_DIR` to temp values in the SAME command (shell env does not persist between tool calls). Never run `token rotate` on real data, never kill processes you did not start.
- GitHub Actions (DEC-058 supersedes DEC-033, owner 2026-12-01): `volog99/vral` is public, so hosted runners are free; `quality` and `secrets` run by themselves on every PR into main: Ubuntu always, Windows only when the PR is ready for review or labelled `windows-ci` (open PRs as drafts, mark ready after the independent review). Never add paid runners, never make a workflow run on every branch push, and if the repository turns private stop and ask first. Verify locally.
- Never delete or overwrite source documents; supersede them with a note. Update
  `docs/DOCUMENTATION_INDEX.md` when adding an important doc.

## Verify — always through the compact gate
- `powershell -NoProfile -File scripts/verify.ps1` (restore+build+test, Release, warnings=errors)
- `… -Stage build` · `… -Stage test -NoRestore -Filter "FullyQualifiedName~<Class>"`
- `… -Stage fast -NoRestore` = tests without `[Trait("Category","Slow")]` (real git/process/host classes, security sandbox tests), no build, no lock: the inner loop; run `-Stage build` first. Tag new git/process/Kestrel test classes Slow and run the touched Slow classes with `-Filter`.
- Gate policy, lock, `-SkipIfGated`, RAM wait and flaky retry: `docs/process/PROCESSO.md` §5 (single source). Never kill a lock holder.
- Never run raw `dotnet build/test` at default verbosity and never read `bin/`, `obj/`, `TestResults/`.
  If the summary is not enough, grep the log file path it prints instead of re-running.

## Delegation (project subagents in `.claude/agents/`)
| Agent | Model | Use for |
|---|---|---|
| `implementatore-dotnet` | sonnet | one bounded C# task: tests first + code + green gate; repairs its own failing tests (area rules in `.claude/rules/`) |
| `implementatore-pannello-script` | sonnet | one panel HTML/JS change (panel tests + smoke) or one PowerShell script/hook (throwaway-dir self-test) |
| `revisore-codice` | sonnet | read-only correctness review, only when `scripts/pick-reviewer.ps1` ends `REVIEWER: revisore-codice` (non-trivial src) |
| `revisore-sicurezza` | opus | independent read-only review of security-sensitive diffs |
| `sincronizzatore-doc` | haiku | only cross-file realignment on request (no per-task step; coordinator runs `scripts/status.ps1`) |
| `esploratore` | haiku | locate files/symbols/usages, return paths + short excerpts |

Models/effort per DEC-031 (usage report: `/resoconto`). The author of a change never approves it alone (DEC-005): implementation → independent review.
Multi-model team (DEC-029): routing, cross-family review and session rules in `docs/process/PROCESSO.md` §13; owner guide `docs/process/SQUADRA.md`.
Brief subagents with exact paths, acceptance criteria and the verify command — never "explore the repo".
Briefs: template in `docs/process/briefs/`, refs from `scripts/context-pack.ps1`, `scripts/lint-brief.ps1` must print `BRIEF OK`; reviewer from `scripts/pick-reviewer.ps1`; agent reports are at most 15 lines. Method: personal skill `scrivere-task`.

## Git
Rules: `docs/process/PROCESSO.md` §3 and §6 (authoritative). One branch + worktree per task (`.claude/worktrees/<task>`);
close with `scripts/close-task.ps1 -Push` only. Local `main` == origin main; never force-push. Commit messages in English.

## Compact instructions
When compacting keep: active task ID and acceptance criteria, worktree/branch paths, files changed,
last gate result lines, open review findings, owner decisions. Drop: file dumps, full logs, exploration dead ends.

## Stack
.NET 10 / C# (`src/`, `tests/`), Android/Kotlin companion (`android/`). Owner language: Italian;
code, identifiers, commits and comments: English.
