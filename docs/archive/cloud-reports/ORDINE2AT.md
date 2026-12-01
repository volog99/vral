# ORDINE2AT report
Base 84768e0 (origin/main), head 504c11b (+ this report commit). Branch task/ORDINE2AT.
- C1 ANNEX D: already lists "plus the touched Slow classes with `-Filter`"; no change (git diff shows ANNEX untouched).
- C2 `.claude/rules/tests.md`: Windows-only test UNVERIFIED unless a local Windows run was green; early-return Linux run does not count.
- C3 `scripts/tests/lint-agents-selftest.ps1` (new): ALL PASS exit 0. Mutation (default dir -> agentsX): red "FAIL no args on a clean copy ... directory not found ...agentsX", SELFTEST FAIL (3); reverted.
- C4 `.claude/settings.json:138` matcher now Edit|Write|MultiEdit|NotebookEdit (the gap was real); `guard-sources.ps1` reads notebook_path when file_path is not a string. Self-tests added in guard-sources/guard-tests selftests. Mutation (drop NotebookEdit): red "FAIL settings.json: guard-sources.ps1 matcher contains NotebookEdit -- matcher=Edit|Write|MultiEdit"; reverted.
- C5 guard-tests.selftest ALL PASS (Linux). guard-sources.selftest is Windows-only (backslash paths, ComObject): fails on Linux before and after; its new NotebookEdit deny/allow cases are UNVERIFIED, need a local Windows run. Its settings checks PASS on Linux.
- verify.ps1 -Stage build: BUILD PASS 0 warnings; -Stage fast -NoRestore: exit 0. check-instruction-drift: DRIFT OK. Slow classes: none touched.
- Files: guard-sources.ps1, guard-sources.selftest.ps1, guard-tests.selftest.ps1, tests.md, settings.json, lint-agents-selftest.ps1 (+75/-2).
- Reviews: revisore-codice APPROVE; revisore-sicurezza APPROVE (no blocking).
- Open (LOW, optional): guard-sources.ps1 has no duplicate-key check for notebook_path and prefers file_path when both present; not reachable with the installed host (strict schema). Suggest pick key by tool_name + deny when both present.
- Coordinator: settings.json changed, so docs/process/cloud-parity.hashes is STALE (run cloud-parity-check -UpdateHashes after review). gitleaks binary missing: regex scan used.
