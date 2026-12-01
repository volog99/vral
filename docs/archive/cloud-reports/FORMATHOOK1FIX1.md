# FORMATHOOK1FIX1 report
Base origin/task/FORMATHOOK1 a3f2dfa; fix commit 1c5487a (this report is the next commit). perche' non nel bot: git pre-commit hook, runs before any bot.
Red on base (selftest, FAILED: 5): `FAIL 7d msys: x=/y.cs arrives as ./x=/y.cs -- args=...|--include|x=/y.cs`; `FAIL 7e ... -- env=DOTNET_CLI_TELEMETRY_OPTOUT=|DOTNET_NOLOGO=`; `FAIL 7f ... --include|n ü中 m.cs`.
Fix: every staged name passed as ./name (rule, not special case); `DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1` prefix on the dotnet call. Quoted-name refusal, gitleaks, case 9 untouched.
Mutation drop ./ -> FAIL 7, 7b, 7c, 7d msys, 7f, 8 (FAILED: 6); mutation drop env prefix -> `FAIL 7e ...` (FAILED: 1); both reverted.
precommit-selftest.ps1 (pwsh on Linux): exit 0, `ALL PASS`. Windows PowerShell 5.1 not available here: not run.
verify -Stage build: exit 0, `BUILD PASS (134.3s): 0 errors, 0 warnings`. -Stage fast -NoRestore: exit 0, `Passed: 7225, Failed: 0, Skipped: 34`. Slow classes: none touched, not run.
gitleaks scan origin/task/FORMATHOOK1: `no leaks found`.
Files: scripts/hooks/pre-commit (8 +-), scripts/tests/precommit-selftest.ps1 (+39 -3); cases 7 and 8 expectations now include ./ (stricter, not weakened).
revisore-codice: VERDICT: APPROVE (LOW: two cases share label 7d, cosmetic). revisore-sicurezza: VERDICT: APPROVE (traced msys2-runtime path conv: ./ args returned as RELATIVE_PATH unchanged before = handling; unverified by a real Git for Windows run).
Open: one manual run of the hook on Git for Windows to confirm the MSYS behaviour; naming: new cases are '7d msys', 7e, 7f because '7d' already existed (git-quoted name).
