# CLOSEFLOW2 report
Base 97714f9 (origin/main), head: see `git log task/CLOSEFLOW2` (code head e23548a, plus this report commit).
Files: scripts/close-flow.ps1, scripts/tests/flow1-selftest.ps1 (66+/7-). No hunk in cloud-merge/close-task/stato.py/RAM/Postino.
- Branch lookup: full refnames, regex `^refs/heads/task/<Id>(-.*)?$` (exact + dashed; `<Id>X` never matched; tag with the same short name no longer hides a branch). >1 match: exit 1 "resolve by hand".
- No branch left + origin exists + main ahead: exit 1 `MAIN AHEAD <n> of origin/main: push it (scripts/cloud-merge.ps1 -SyncOnly) before close-flow`; origin without origin/main: exit 1 "cannot compare". No origin: unchanged.
- Red first: before the code `FAIL exact branch name found`, `FAIL two matches refused`, `FAIL main ahead refused` (prefix case already green, by design).
- Prefix mutation (`.*` instead of `(-.*)?`): `FAIL prefix-only branch never matched`; reverted.
- Green: `flow1-selftest.ps1` all close-flow cases PASS (old ZZ1/ZZ2/ZZ3 cases unchanged = criterion 3) and 6 new PASS. Overall line is `FLOW1 SELFTEST FAIL (2)` ONLY for the 2 review-dispatch cases, which need `powershell.exe` (Windows) and failed before my change too. NO `ALL PASS` line was obtainable on Linux.
- rambase1-selftest: prints `RAMBASE1 SELFTEST OK` but with an unrelated USERPROFILE-null error on Linux (not touched). check-instruction-drift: `DRIFT OK`. verify.ps1 -Stage build: `BUILD PASS`; -Stage fast -NoRestore: `TEST PASS fast (162s)`, 7138 passed, 0 failed, 34 skipped (no C# change in the diff).
- Self-test portability edits: stato.py fallback to scripts/rz, $HOME fallback, PATH separator + sh dotnet stub that swallows only `build-server`.
- Reviews: revisore-codice VERDICT: OK. revisore-sicurezza VERDICT: FINDINGS (tag-collision hiding a branch, PATH shim no-op on Linux, missing unfetched-origin test) -> all three fixed in e23548a; not re-reviewed.
- Secret scan: gitleaks not installed; regex scan of the diff origin/main..HEAD: 0 hits.
- Slow classes: none. Run the self-test on Windows once to confirm ALL PASS incl. review-dispatch.
- Why not in the bot: the fix is to an existing script, no new script or model step.
