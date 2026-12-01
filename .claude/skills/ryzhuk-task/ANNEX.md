# ryzhuk-task annex (read only the section you need; the core is SKILL.md)

## A. Prepare and slice sizing
- `git status` clean on `main`; `git worktree add .claude/worktrees/<slug> -b task/<task-id>-<slug> main`; `git merge-base --is-ancestor main HEAD` before the first brief.
- Gather only what the brief needs: the `NEXT.md` task section, the spec section (via `esploratore` grep by task ID), target files.
- Superseded 2026-11-27 (DEC-050): the one diff cap is PROCESSO §3 (400 lines with tests, enforced by `scripts/prepr.ps1`); the ~300 below is history. Slice target ~300 diff lines including tests (OPS2 G1: smaller slices mean fewer fix rounds). ~1000 lines is a warning, not a block (owner 2026-10-16): over it, write the reason in the ledger instead of cutting artificially (041a/041b/044a at 850-1106 lines: implementers 87k-121k, minor findings only, one gate each). Split only at natural boundaries (core, API, panel), never mid-feature. Measured 2026-10-14: an implementer that ran 458 turns at up to 168k context cost 7.35M input-equivalent tokens, 20% of all subagent spend; slices of ~50 turns cost ~0.6M each.

- Handover: an agent that reaches about 40 turns or 140k context writes `STATE.md` (done, remaining; never committed) and reports DONE / REMAINING; a fresh agent continues. `maxTurns` in each agent's frontmatter is the hard cap (`implementatore-*` 80, `revisore-*` 60, `esploratore` and `sincronizzatore-doc` 20); the agent then stops and a fresh one resumes from the state file.

## B. Brief
- Templates per task type: `docs/process/briefs/{feature,bugfix,script,panel-ui,red-tests}.md`. Fill every `{{placeholder}}`; `scripts/lint-brief.ps1 -Path <brief>` must print `BRIEF OK` (files with paths, numbered Given/When/Then acceptance, gate via verify.ps1, out of scope, 15-line report).
- `Refs:` come from `scripts/context-pack.ps1 <symbols|paths>` (exact file:start-end via ref.ps1). Spec: paste the 10-40 lines that matter, never a path to a whole document.
- Acceptance names the test (class.method) that proves each criterion, including negative/security cases; the implementer writes the failing test first and shows it red.
- Paste the checklist of `docs/process/RECURRING-FINDINGS.md` into every brief (C5): it is what reviewers found most often.
- Defaults and secrets: at least one test with production default options (real values), and, if data is stored/exported/logged, one test proving keys/tokens/secrets are absent (both missing cost a review round each on 032a).
- Safety line in every brief: never run the host (serve/token/infra) against `%LOCALAPPDATA%\RyzhukAssistant`; any host start sets `RYZHUK_ASSISTANT_DATA`, `RYZHUK_ASSISTANT_PORT`, `RYZHUK_ASSISTANT_MISSIONS_DIR` to temp values in the SAME command; never `token rotate` on real data; never kill processes you did not start; never print tokens; scripts run as `powershell -NoProfile -File ...` (no `-ExecutionPolicy Bypass`).
- Gate line: iterate with `scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~X"`; finish with `git rebase --autostash main` (never `git merge main`), `-Stage build`, `-Stage fast -NoRestore` and the touched Slow classes filtered. No full gate: the coordinator runs it. UI changes: also `scripts/smoke-panel.ps1`.

## C. Coordinator token discipline
Measured 2026-10-14: subagents 72% of spend, coordinator 28%; the coordinator re-paid ~123k context on 908 turns and compacted 18 times.
- One coordinator session per task; after merge, end it. The next task starts fresh from `NEXT.md` and `docs/AI-HANDOFF.md`.
- Heavy process skills (brainstorming, writing-plans, subagent-driven-development, writing-skills) only for the stage actually being done; their text is re-injected after every compaction.
- Do not read source files, specs or logs in the main session: `esploratore`, or the `local-first` skill for long logs/diffs. Gate output: summary lines only.
- Reviewer briefs give the exact diff command and the claims to verify; ask for scoped re-reviews of the fix round only.

## D. Gate tiers
- Inner loop: `scripts/verify.ps1 -Stage build` then `-Stage fast -NoRestore` (no `Category=Slow`, no lock) plus the touched Slow classes with `-Filter`. Iteration: `-Stage test -NoRestore -Filter "FullyQualifiedName~X"`.
- Full gate takes a machine-wide lock: a concurrent gate prints `WAIT verify lock held by pid N` and waits (`-LockTimeoutMinutes`, default 60); never kill the holder or start a second one.
- After merging a gated branch into main: `scripts/verify.ps1 -SkipIfGated` (exit 0, `GATE SKIP: tree <hash> already gated`, only for a clean tree identical to a gated one).
- Full gate = coordinator only: commit the branch, review first, start the gate (background) only AFTER the review verdict and fix round (042b: a gate run in parallel with the review was repeated). Red: failing names to a fresh riparatore-test; a failure outside the slice that passes alone is a flake (flaky list), do not re-run the whole gate for it. Subagents never wait on a full gate (measured 2026-10-15: 48 cache re-writes after >5 min waits = 16% of subagent tokens; 70 full gates in one day; 86 full runs for ~25 implementer dispatches, ~6.5 h of waiting).
- Panel/UI changes: `powershell -NoProfile -File scripts/smoke-panel.ps1` (isolated temp data/port; must print PASS).
- Pipeline: while task N is in gate or review, task N+1 may start in its own worktree if it touches different files. Never two full gates at once, never merge into main during a gate on main.

## E. Review
- Reviewer by paths: run from the MAIN checkout `scripts/pick-reviewer.ps1 -Repo <worktree> -FromGit` (security lists read from `main:docs/process/SECURITY-PATHS.txt`, so a branch cannot weaken its own router; router files are always security). Security-sensitive: process spawning, auth, approvals, audit, emergency stop, sandbox, filesystem writes outside the worktree, capabilities, policy, credentials/secrets, peer/adapter or infrastructure code, hooks/guards. Use both when in doubt.
- F5 whole-branch final review on opus (revisore-sicurezza) only for security or large tasks (diff above 1000 lines); otherwise the per-slice review is the last one.
- Fresh agent per task: briefs are self-contained files. Fix loop (superseded 2026-11-27 by PROCESSO §3 step 4: round 1 same implementer if alive, from round 2 a fresh one; history below): always a fresh `riparatore-test` with three files (brief, review findings, `git diff main` saved to a file); never resume the implementer (resumed implementers cost 0.98M-1.19M tokens on 042b/043b). Fix rounds run only the targeted `-Filter` tests plus `-Stage build`; no per-task full gate is required (rule removed 2026-10-17, new policy pending). Re-review only the changed parts.
- Recurring findings: after each review add new classes of finding to `docs/process/RECURRING-FINDINGS.md` (one line each, falsifiable).

## F. Close
- No per-task sincronizzatore-doc (DEC-024). The implementer updates its own task's section (NEXT.md) and its `docs/ROADMAP.json` entry (step closed, roles, deviations, result, merge commit once known). `docs-sync` (haiku) only for cross-file realignment on request.
- After merge into main: `powershell -NoProfile -File scripts/status.ps1` and `scripts/check-docs.ps1`; commit that result on main. `docs/AI-HANDOFF.md` / `CHANGELOG-DECISIONS.md` entries only when a decision or cross-task context needs them.
- Commit in the worktree (English message, trailer from the session's attribution rules). Then close with `scripts/close-task.ps1 -Id <task-id> -Push` only: merge, gate, push, branch and worktree cleanup are its job, never done by hand (`docs/process/PROCESSO.md` §3 and §6, owner 2026-10-18).
- Efficiency check (every task): `python ~/.claude/tools/token-report/token_report.py <session.jsonl> --since <task start ISO> --top 5 --log "<task-id>"`, compare the new `trend.tsv` line with the previous ones. If full gates > 1, idle re-writes > 5% or a subagent > 100 turns, name the cause and change one rule before the next task.

## G. Model/effort guide
Opus (orchestration, design of security-sensitive slices, security review) · Sonnet high (implementation, fixes, code review) · Haiku (docs sync, locating). Raise effort only for a genuinely hard sub-problem; prefer a precise brief over higher effort.
