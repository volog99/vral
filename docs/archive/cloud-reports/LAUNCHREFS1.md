# LAUNCHREFS1 report
ESITO: OK. Base origin/main cf98024, head a216f9a (code commit; this report commit comes after it). SERVE DA TE: merge (cloud-merge.ps1).
Files: scripts/cloud-launch.ps1 (1 line, step "# 3 refs": +csproj, +mjs, (?![\w]) after the extension), scripts/tests/cloud2-selftest.ps1 (+15, 5 `LR refs` cases, fixture src/A/A.csproj 20 lines + scripts/x.mjs).
Commands: pwsh scripts/tests/cloud2-selftest.ps1 exit 0 `ALL PASS`; verify -Stage build exit 0 `BUILD PASS: 0 errors, 0 warnings`; verify -Stage fast -NoRestore exit 0 `Failed: 0, Passed: 7477, Skipped: 34`; gitleaks scan origin/main `no leaks found`.
C1 csproj -> `LR refs csproj` red: `FAIL LR refs csproj (exit 0)`.
C2 mjs -> `LR refs mjs` red `FAIL LR refs mjs (exit 0)`; missing -> `LR refs mjsmiss` red `FAIL LR refs mjsmiss (exit 1)`.
C3 look-alikes -> `LR refs lookalike` red `FAIL LR refs lookalike (exit 0)`; mutation (lookahead removed) red: `FAIL LR refs lookalike (exit 0)`, reverted.
C4 `LR refs mixed` (paren, comma, space, `:3-3`, multi-line) green before and after; all existing cloud2 cases green: `ALL PASS`.
C5 `PASS A cloud-launch.ps1 is ASCII-only (PS 5.1 reads BOM-less files as ANSI)`.
RECURRING: [x] production defaults (real launcher -DryRun path) [x] failure path tested (missing mjs refused) [x] look-alike input (csx/jsonc/mdx/txtz) [x] every criterion red first, quoted.
Reviewers: revisore-codice VERDICT: APPROVE; revisore-sicurezza VERDICT: APPROVE (no root escape, no ReDoS, test writes only to temp).
Open (low, pre-existing, out of scope): `z.md:3` single-line form is not resolvable by context-pack.ps1 (it parses only start-end), so C4 uses `:3-3`; `foo.cs.bak` still yields `foo.cs` (lookahead blocks only word chars).
Not verified: Windows PowerShell 5.1 run (Linux pwsh only); Slow classes not run (none touched). Stop-hook false positive: local main stale, branch touches no src/tests.
