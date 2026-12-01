# GITLEAKSCLOUD1 report
Base 97714f9 (origin/main); head = the commit that carries this file (see git log). Files: scripts/cloud-gitleaks.sh (new), scripts/tests/gitleakscloud1-selftest.sh (new), docs/process/cloud-prompt.md, docs/operations/CLOUD-RUNBOOK.md, docs/process/cloud-parity.hashes. No hunk in close-task/sync-git/cloud-merge/scan-range-guard/pre-commit/.gitleaks.toml.
- Pin: gitleaks 8.30.1, gitleaks_8.30.1_linux_x64.tar.gz sha256 551f6fc83ea457d62a0d98237cbad105af8d557003051f41f3e7ca7b3f2470eb, from https://github.com/gitleaks/gitleaks/releases/download/v8.30.1/gitleaks_8.30.1_checksums.txt
- C1 red before code: 1a/1b/1c FAIL (script missing); green after: tampered or wrong hash -> one line GITLEAKS CHECKSUM MISMATCH, no binary.
- C2/C3: 2a-2b, 3a-3e green (3b/3c/3d = committed file fp, commit fp, untracked .gitleaksignore; 3e = base-tree .gitleaks.toml applies). Mutation (config from HEAD) -> FAIL 3a; mutation (no --gitleaks-ignore-path) -> FAIL 3b,3c,3d; both reverted.
- C4: install -> `gitleaks version` = 8.30.1; `scan origin/main` on this branch: "no leaks found", rc 0.
- C5: cloud-parity-check "PARITY OK (9 rules)" after -UpdateHashes; prompt has `cloud-gitleaks.sh scan`, 0 matches of `regex scan`.
- Self-test: ALL PASS (14 cases). check-instruction-drift: DRIFT OK. verify -Stage build PASS (0 warnings), -Stage fast ran (scripts-only change). Slow classes not run.
- cloud2-selftest.ps1: FAILS on Linux also on clean origin/main (cannot find docs/process/cloud-parity.hashes in its temp repo): pre-existing, not touched.
- Reviews: revisore-codice VERDICT BLOCK (high: branch .gitleaksignore bypass; 3b could not fail) -> fixed (--gitleaks-ignore-path to base-only dir, neutral cwd) and tests 3b-3e added. revisore-sicurezza VERDICT BLOCK (same high, plus merge-commit blind spot) -> fixed (scan refuses merge commits, test 4). Not re-reviewed after the fix.
- Open/low: scripts/hooks are mode 644 so core.hooksPath hooks do not run on Linux; chmod would touch out-of-scope files, runbook now says the scan is the gate. 2b/3x check rc != 0 only; 2a guards against erroring scans. Why not in rz: bash-only cloud container, no PowerShell closer there.
