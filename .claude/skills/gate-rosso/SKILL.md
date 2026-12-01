---
name: gate-rosso
description: Handle a red gate (build or tests failing after a task or batch) deterministically - rerun to classify, bisect with exit 125 for non-building commits, at most 2 rounds, then park with a note and a lesson. Use on any BUILD FAIL, TEST FAIL or red CI check (replaces ci-triage).
allowed-tools: Bash(powershell -NoProfile -File scripts/verify.ps1 *), Bash(powershell -NoProfile -File scripts/ci-failures.ps1 *), Bash(git bisect start *), Bash(git bisect good *), Bash(git bisect bad *), Bash(git bisect skip *), Bash(git bisect log), Bash(git bisect reset), Bash(git log --oneline *), Bash(git show --stat *), Bash(git show --name-only *)
---

# Red gate (process v2, spec section 5)

1. **Classify first, on the same tree.** Rerun only the failing tests (`verify.ps1 -Stage test -NoRestore -Filter ...`). Different outcome on the same tree = flaky: log it per `docs/process/FLAKY.txt` rules, open a follow-up, no bisect. Security tests are never flaky-listed. Two identical failures = real.
2. **Never read raw logs.** Failed test names and the first error line come from the summary or a grep of the log file it prints. A red CI check: `scripts/ci-failures.ps1 -Sha <head> -Pr <n>`; an event about an older commit is stale and needs no action. Never trigger or re-run GitHub Actions (DEC-033).
3. **Find the culprit, not the symptom.** Batch red: `git bisect run` over the batch merge commits with a script that exits 0 (good), 1 (bad) or **125** (does not build: skip). Run only the tests the file-to-project map selects. Root cause before any fix: no retry, sleep, longer timeout or looser assertion (`.claude/rules/tests.md`).
4. **One fresh agent fixes only that task**, then the gate runs again. The author of the fix is not its approver.
5. **Cap: 2 rounds.** Still red after the second: park every task of the batch with a note naming the failing test and the suspected commit, and stop. Do not start new work on top of a red tree.
6. **Record it:** one line in `docs/process/LEZIONI.md` (symptom, root cause, the rule or test that now prevents it); a recurring pattern also goes into `docs/process/RECURRING-FINDINGS.md`.
