# Solo development audit — 2026-11-06

Owner instruction: Claude is offline; ChatGPT works alone until a new owner order. This file is an evidence log, not a claim that unattended work is running.

## Verified
- The canonical NEXT.md currently displays 58/85 tasks done and contains an audit snapshot based on older main revisions; its active tasks must be rechecked against newer merges.
- PR #22 (security merge helpers) and PR #77 (model usage counter) require independent comparison and testing before integration.
- A comparison against an assumed branch name returned NOT_FOUND; do not infer branch names from PR titles.
- Latest Windows verification has **not** been executed in this session. No CI was dispatched.

## Next safe steps
1. Retrieve exact PR head refs and compare each to main, determine superseded changes.
2. Audit roadmap status against actual merged commits and code.
3. Prepare minimal isolated patches with relevant tests and evidence.
4. Execute Windows verification only when a suitable Windows runner is available, without touching real profile data.

## Boundaries
No direct changes to main; no destructive branch deletion, spending, production writes, or unattended Claude assignments. Issue #121 is a tracking record, not an automatically executing agent.

## PR scope verified (2026-11-06)
- PR #22: docs/process/MATTINA.json; docs/process/RECURRING-FINDINGS.md; scripts/close-task.ps1; scripts/cloud-merge.ps1; scripts/publish-main-pr.ps1; scripts/tests/auto1-selftest.ps1; scripts/tests/cloud-merge-selftest.ps1. Seven changed paths; process/merge security surface. Requires Windows PowerShell self-tests and precise comparison to current main.
- PR #77: scripts/smoke-panel.mjs, scripts/smoke-panel.ps1, API BudgetEndpoints.cs and BudgetPanel.cs, core EnvironmentInventory.cs and UsageGuard.cs, plus four test files. Ten changed paths; cost accounting and API surface. Requires current build and targeted tests before merge.
- Branch search for guessed names `cloud-merge` and `usage-counter` yielded no branches. PR metadata/head refs must be retrieved, not guessed. A search for `model` returned `task/SEC-MODELLI-SPEC1`, not evidence of either PR's head.

## Decision
Keep PR #22 and #77 open; no merges until diffs and tests can be evaluated. No runtime verification was performed.

## Exact PR ancestry and code-diff review
- PR #22 head `fix/security-and-publish-guards` (`433e670000f7e94d370f830b44f2bab69bc4cf5c`): diverged from main; 14 commits ahead, 1339 behind. Seven changed files. Its patch adds pre-merge refusal of branch-controlled privileged helper paths in `cloud-merge.ps1`, a manual gate for changed `publish-main-pr.ps1` in `close-task.ps1`, and a GitHub PR URL fallback bound to repo/head SHA in `publish-main-pr.ps1`, plus regression tests. **Risk:** security-sensitive merge helper changes must be manually validated on Windows before use.
- PR #77 head `ccr-d54398af-di6pyv` (`0b80382f649cab4ba6ab5d53d42f8664072f1dd1`): diverged from main; 6 ahead, 967 behind. Ten changed files. Patch introduces `UsageGuard.ByModel`, owner-only `/budget/usage` by-model data, panel table, date validation and tests; it also modifies Linux smoke/browser startup and inventory probing. **Risk:** broad unrelated changes and stale API contracts; split before porting.
- Both heads confirmed through GitHub PR metadata and `main...head` comparison, not inferred names. Neither PR merged. Historical PR #77 reports 35 targeted tests passed in its own branch; this is **not** evidence of current-main verification.

## Next integration decision
Prefer fresh minimal PRs on current main for (a) security helper boundary and (b) model usage accounting separately. Do not cherry-pick the entire stale branches. Run `scripts/tests/cloud-merge-selftest.ps1`, `scripts/tests/auto1-selftest.ps1`, and relevant `dotnet test` in isolated Windows test roots before proposing merge. CI dispatch remains prohibited without owner authorization.
