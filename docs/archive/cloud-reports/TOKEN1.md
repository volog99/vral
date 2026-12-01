# TOKEN1 report: PARTIAL, settings.json wiring BLOCKED (needs owner)
Base fa55a1c (origin/cloud/BASE-1022), head see `git log task/TOKEN1`. Red first: selftest 35 FAIL before code, 38+ PASS after.
- `token1-selftest.ps1`: exit 0, "ALL PASS" (settings-wiring cases SKIP until the edit lands). verify -Stage build: BUILD PASS 0 warn. -Stage fast -NoRestore: TEST PASS 5853/0 (one run hit the PeerIdentityStore concurrency flake, green alone). Slow classes not run (no C# touched). gitleaks missing: regex scan of new files, 0 hits.
- Files: filter-output.ps1, hook-state.ps1, stop-guard.ps1, run-ps.sh (new hooks); cloud-cost-report.ps1; lint-brief.ps1 (stable-prefix WARN; not in the touch list but item 4 needs it); PROCESSO.md §8 +1 line; token1-selftest.ps1.
- BLOCKED: the one `.claude/settings.json` hooks edit was DENIED by the auto-mode classifier ("self-modification"); I did not work around it. Hooks are inert until wired: PostToolUse + PostToolUseFailure (Bash|PowerShell) -> `bash "$CLAUDE_PROJECT_DIR/.claude/hooks/run-ps.sh" filter-output.ps1`; Stop (after stop-gate) -> same wrapper with `stop-guard.ps1`.
- Reviews: revisore-codice CHANGES REQUESTED (3 major, 4 minor), all fixed. revisore-sicurezza APPROVE WITH FIXES (2 medium, 4 low): fixed 1, 2, 4, 6, pinned runs file name (3); fixes after both reviews are NOT re-reviewed.
- Open: selftest runs in no gate (verify.ps1 is a security path, outside this brief). `updatedToolOutput` on PostToolUse unverified against the live CLI (fails open: full output shown). Pre-existing: stop-gate.ps1 `\(\d+s\)` misses one-decimal times (`TEST FAIL (41.2s)`): separate task. TaskCompleted hook not added.
- Findings classes ticked: marker regex tested on real producer lines; output rewriting keeps parsed lines; private state dir; send-then-record.

## Fix round 2
Base head 8de9773; fix commit 63f2312 plus a follow-up test-only commit (see git log task/TOKEN1). Red first: 3 FAIL before the fix, ALL PASS after.
- token1-selftest.ps1 via pwsh -NoProfile -File: exit 0, "token1-selftest: ALL PASS" (settings wiring SKIP, owner action). verify.ps1 -Stage build: exit 0, "BUILD PASS (115.5s): 0 errors, 0 warnings".
- 1 cloud-cost-report.ps1: recorded as sent only on stdout "cloud-notify: http 200" (skipped and http 500 are not recorded; fake notify script in selftest).
- 2 hook-state.ps1: SetUnixFileMode skipped when $IsWindows. 4 filter-output.ps1: PostToolUseFailure sends header + log path (+STOP line) only.
- 3 selftest: other.json unchanged, cloud-runs-missing.json exit 2, CreateNew unique logs, 3-day retention, old symlink, symlinked logs dir.
- Reviews on 8de9773..63f2312: revisore-sicurezza VERDICT APPROVE (3 low); revisore-codice VERDICT APPROVE (3 low). Low fixes applied after review (-NoSend on other.json case, unused var, pwsh.exe lookup) are not re-reviewed.
- Open: no Windows test of the $IsWindows branch; gitleaks binary missing, regex scan of the diff 0 hits (run after the first push, not before); settings.json wiring still an owner action.
