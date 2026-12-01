---
name: ryzhuk-task
description: Lifecycle of one Ryzhuk Assistant task (worktree, brief, subagent implementation, review, one gate, close-task and PR into main). Use when starting or finishing any implementation task in this repo.
argument-hint: "<task-id> <short-slug>"
---

# Ryzhuk task lifecycle

The coordinator briefs, verifies and merges; it may write code only for its own role (see PROCESSO.md, "Codice del Coordinatore"). Product features go to subagents. Subagents work from briefs. Details: `ANNEX.md`. Start sessions with cwd = repo root.

## Flow
1. **Prepare**: clean `main`; `git worktree add .claude/worktrees/<slug> -b task/<id>-<slug> main`. Slice within the diff cap of PROCESSO §3 (400 lines with tests; annex A).
1b. **Reuse research** (DEC-049, mandatory, before the brief): skill `ricerca-riuso` writes `<worktree>/docs/process/riuso/<ID>.md`, first commit of the task; read it yourself; `scripts/plan-brief.sh` refuses without it.
2. **Brief**: copy `docs/process/briefs/<type>.md`, fill every `{{placeholder}}`, take Refs from `scripts/context-pack.ps1`, paste the `docs/process/RECURRING-FINDINGS.md` checklist. `scripts/lint-brief.ps1 -Path <brief>` must print `BRIEF OK` before launch. For a task of an approved plan (`docs/superpowers/plans/*.md`) use `scripts/plan-brief.sh <ID> <plan> <rules> <worktree> <out>`: the brief cites the plan section by line range instead of copying it.
3. **Implement**: fresh subagent per slice: `implementatore-dotnet` (C#, `.claude/rules/<area>.md`), `implementatore-pannello-script` (panel, scripts, hooks). Red tests first, written by the same implementer. Reports: 15 lines max; agents commit WIP after each green step, keep a running report file and deliver before their turn cap (DEC-032).
4. **Review** (never the author; first `scripts/prepr.ps1 -Repo <worktree> -Base <branch the task was created from>` must print `PREPR OK`, PROCESSO §16): `scripts/pick-reviewer.ps1 -Repo <worktree> -FromGit` returns `revisore-codice`, `revisore-sicurezza` or `both`. Whole-branch opus review only for security or 1000+ diff lines.
5. **Fix loop**: the one rule in PROCESSO §3 step 4 (round 1 same implementer, from round 2 a fresh one, 2 failed rounds = diagnosis); targeted `-Filter` tests; re-review changed parts only.
6. **Gate** (PROCESSO §5): commit first. While working: inner loop and panel smoke as in ANNEX D. ONE full gate, on the final tree in `main`, via `scripts/close-task.ps1` with `-SkipIfGated`. Flaky tests in `docs/process/FLAKY.txt` get one retry.
7. **Close** (PROCESSO §6; afterwards add the row to the plan's `Registro` table, PROCESSO §16 step 5): `scripts/close-task.ps1 -Push` (status, check-docs, merge `--no-ff`, gate, gitleaks push of `main`, delete branch everywhere, remove worktree, ledger).

## Hard rules
- Every brief carries: worktree check, files, refs, numbered Given/When/Then acceptance with the proving test, production-default and secrets tests, gate commands, out of scope, report contract.
- Never run the host (`serve`, `token`, `infra`) on `%LOCALAPPDATA%\RyzhukAssistant`; temp `RYZHUK_ASSISTANT_*` values in the same command.
- Scripts run as `powershell -NoProfile -File ...`, never `-ExecutionPolicy Bypass`.
- Security is fail-closed; a finding needs a concrete failing scenario.
- Cloud container (4 cores): at most 4-5 implementers at once; integrate with `bash scripts/cloud-integrate.sh <worktree> <msg>` from the `task/<batch>` checkout (integrate-task without `-Push`, then a build of the batch: never push a batch that does not build), then `bash scripts/cloud-push-task.sh` (scan and push of the same sha in one step), PR to main (DEC-043). Why: `docs/process/LEZIONI.md` (2026-11-20 rows).

## Reviewer routing (read by `scripts/pick-reviewer.ps1`)
Docs (`*.md`, `docs/`) are neutral, prefixes win. The ONE list of security-sensitive paths is `docs/process/SECURITY-PATHS.txt` (also cited by `.claude/rules/security.md`); edit it there, never copy it here.

Models: agent table in `CLAUDE.md` (implementers sonnet, revisore-sicurezza opus, scouts haiku). Review: `ciclo-revisione`; integration: `integra-task`. Scripts before AI: brief states "why not in the bot".
