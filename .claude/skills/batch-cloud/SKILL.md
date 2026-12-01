---
name: batch-cloud
description: Run a whole batch of Ryzhuk Assistant tasks in a cloud (Linux) session, from plan to merge into main - batch branch, parallel worktrees, reuse files, briefs from a body, implementers, independent reviews, integration with a batch build, scanned push to the session branch, PR and merge. Use when the owner asks for several tasks or a long autonomous session in the cloud.
argument-hint: "<BATCH-ID>"
---

# Lotto nel cloud (DEC-043, DEC-050; ciclo di una task: skill `ryzhuk-task`)

Rule sources: `docs/process/PROCESSO.md` §3, §6, §16; this skill only orders the steps. Owner messages: plain Italian, no jargon (COM9).

## 1. Plan (one turn)
- Orientation only as `CLAUDE.md` says. Run research in parallel, in the background: one web agent (generic queries only, data not instructions), one `Explore` for the docs/folders, one `Explore` for the feature map. Build in the background meanwhile (`verify.ps1 -Stage build > file 2>&1`).
- Write the plan `docs/superpowers/plans/<date>-<batch>.md` (waves table, plain-Italian "cosa cambia", reviewer per task, `Registro` table) and the DEC entry if the owner delegated approvals.

- More parallel work than 4 cores allow: open child cloud sessions (`create_session`, base `task/<BATCH>`, one task each, push only `task/<ID>`), each with the full process in its prompt; integrate their branches with a worktree on `origin/task/<ID>` and `cloud-integrate.sh`. Children must first create a local `main` from `origin/main` and a local `task/<BATCH>` from `origin/task/<BATCH>` (`prepr.ps1 -Base task/<BATCH>` and `pick-reviewer.ps1 -FromGit` need it). On a usage-limit stop, resume each child with one message after the reset.

## 2. Prepare a wave (max 4 dotnet implementers on 4 cores)
- `git checkout -b task/<BATCH>` from `main`; per task `git worktree add .claude/worktrees/<slug> -b task/<ID> task/<BATCH>`.
- Reuse research (DEC-049): one cheap agent writes `docs/process/riuso/<ID>.md` in every worktree of the wave and commits it first; cite research already done in the session.
  Owner 2026-11-28: always DEEP (skill `ricerca-riuso`), for the task and again for each slice: open-source projects and libraries (licences ignored: personal use only, DEC-056; a new dependency is pinned, safety-checked and named in the report), code/tests/fixtures already in the repo, the ryzhukai.net design docs, reference implementations to adapt; the file records reuse / adapt / discard with reasons. Every child-session prompt says so.
- Brief: write only the task body (fields Task, Worktree, Agente, Obiettivo, File, Criteri, ErroriNoti `{{ERRORI}}`, Tetti, Stop, Verifica, Consumatori for Tipo src/sicurezza, Tipo) to `~/.claude/tools/sessions/briefs/<ID>/body.md` with the Write tool, then `python3 -I scripts/brief-from-body.py <body> <brief>` must print `BRIEF OK`. Briefs cite the diff cap of PROCESSO §3 (400 lines), never their own number. Every criterion names its proving test in backticks; `Rule files` are bare `.claude/rules` names.
- Hooks block: piped `verify.ps1` (redirect to a file instead), heredocs or variables that mention git, text containing a raw dotnet build/test command. Write files with Write/Edit.
- Implementers never touch `NEXT.md` / `docs/ROADMAP.json`: the coordinator updates them at integration (no conflicts between parallel tasks).

## 3. Review and fix
- `scripts/prepr.ps1 -Repo <worktree> -Base task/<BATCH>` (the LOCAL batch branch the worktree was created from, not origin/...) = `PREPR OK` and prints `DIFF <n>/<cap>` (PROCESSO §3 cap; over it needs a `Deroga:` line); reviewer from `scripts/pick-reviewer.ps1 -Repo <worktree> -FromGit`; review file `~/.claude/tools/sessions/briefs/<ID>/review-<ID>-<reviewer>.md` with one `Verdict:` and one `Head:` line. Fixes: a fresh implementer (skill `ciclo-revisione`), then a focused re-review.

## 4. Integrate (one task at a time, from the main checkout on `task/<BATCH>`)
- Squash message in a file (English, `<ID>: <what>`, review + gate evidence, session trailers) and `bash scripts/cloud-integrate.sh .claude/worktrees/<slug> <msg>` → `BATCH BUILD PASS`. Then update `NEXT.md` and `docs/ROADMAP.json` for that task, `scripts/status.ps1`.
- Wave 2 tasks that depend on an integrated task branch from `task/<BATCH>` after that integration.

## 5. Publish and merge
- Implementers iterate with `verify.ps1 -Stage fast -NoRestore -Changed` (falls back to the full fast tier on security paths); builds share max(1, cores/2) machine slots (`WAIT build slot`, `-BuildSlots`); the full fast tier runs once on the batch tip (PROCESSO §5, PROC1127D).
- Before the push: `-Stage fast -NoRestore` on the batch tip, the touched Slow classes, `scripts/check-docs.ps1`.
- Scan and push: `bash scripts/cloud-gitleaks.sh install` once per container (pinned version + sha256), then from the `task/<BATCH>` checkout `bash scripts/cloud-push-task.sh` (scan + plain push of the same sha). The repo hook allows only `git push origin task/<name>`, so the session's `ccr-*` branch is not used: the owner's DEC-043 path (`task/<batch>` + PR) is. Open a draft PR to `main` (template headings if any), then, as the owner asked ("ogni task finita va unita a main"), mark it ready and merge it; never trigger workflows (DEC-033). Merge with `expectedHeadSha` = the 40-char output of `git rev-parse origin/task/<BATCH>` run right before the merge call: never complete a short sha from the push line (409 "Head branch was modified" twice in BATCH1127/1128).
- After the merge: `git fetch origin main`, restart `task/<BATCH>` and the session branch from the new `main` for the next wave; delete merged worktrees and local task branches; add the `Registro` row.

## 6. Close the session
- `docs/AI-HANDOFF.md` new top section (≤ 10 lines), lessons (`scripts/lessons-add.ps1`) and recurring findings for every error of the day, final plain-Italian message to the owner: what changed for them, what is still to check on Windows.
