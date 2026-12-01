---
name: integra-task
description: Integrate a finished, reviewed and gated task worktree into the cloud PR branch (squash, rebase, fast-forward, push, clean up). Use after the review verdict is APPROVE and the task gate passed.
disable-model-invocation: true
---

# Integrare un task (cloud, DEC-032)

Preconditions (all, else stop and say which is missing):
- independent review verdict APPROVE (or APPROVE WITH FIXES with every blocking finding fixed and re-checked), with no UNCHECKED item left; the review file `<reviews_dir>/<ID>/review-<ID>-<reviewer>.md` exists with one `Verdict: APPROVE` and one `Head: <sha>` line (PROCESSO.md sec. 15);
- the task's `-Stage fast -NoRestore` and touched Slow classes passed (agent report or your own run); security-sensitive diffs had `revisore-sicurezza`;
- the agent's worktree is clean (agents commit WIP locally).

Steps:
1. Write the squash message to a temp file: English subject `<ID>: <what>`, 2-6 body lines (what and why, review/gate evidence), the trailers from the session reminder.
2. `powershell -NoProfile -File scripts/integrate-task.ps1 -Worktree .claude/worktrees/<slug> -Into <PR branch> -Message <file>` (add `-Push` only when batching allows (CI is read by hand, DEC-033); `-Push` runs gitleaks and refuses without it; `-NoSecretScan` only when the PR runs the `secrets` workflow (gitleaks, `.github/workflows/secrets.yml`) and you wait for it green before the PR merge; never as a habit).
3. Update status: one line under the task in `NEXT.md`, the task status in `docs/ROADMAP.json` (done only after the PR merge into `main`), `scripts/status.ps1`.
4. Tell the owner in Italian, 3-5 lines: what changed for them, evidence (gate, review), what is still unverified (e.g. Windows-only paths until CI).
GitHub credit (owner 2026-10-22, DEC-033): workflows run only by hand; never dispatch a workflow, never add labels or push to make CI run. Verify locally (`scripts/verify.ps1`, free); the owner decides whether to spend Actions minutes before a merge.
Never: merge an unreviewed diff, `--force`, integrate into `main` directly (it is protected; `main` advances only through the PR).
