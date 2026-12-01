# TRUFFLE1 report
Base d71888f (origin/main), head = tip of task/TRUFFLE1 (3 commits). Files: scripts/trufflehog-scan.sh (new), scripts/tests/trufflehog-scan-selftest.ps1 (new), docs/operations/CLOUD-RUNBOOK.md (+1 line); ~150 lines total.
Version: trufflehog 3.99.7 (newest found; the "latest" redirect and API are blocked by the proxy, so probed tags). sha256 bdbea0508e439b144f49de14e775908de5f902f3d14ea7ae8354bae72b0b72ef from https://github.com/trufflesecurity/trufflehog/releases/download/v3.99.7/trufflehog_3.99.7_checksums.txt (linux_amd64.tar.gz), re-verified on the downloaded archive.
- Self-test (pwsh 7, Linux): exit 0, "TRUFFLEHOG SELFTEST OK", 10 PASS lines. PS 5.1 not run here (no Windows host); native calls wrapped in ErrorActionPreference=Continue.
- C1 bad sha: "PASS bad-sha exit 2" + "PASS bad-sha leaves nothing"; mutation (sha check disabled) -> "FAIL bad-sha exit 2 ... EXTRACT FAILED".
- C2: "PASS clean history exit 0", "PASS fake secret exit 1", "PASS secret value not printed" (fake ghp_ token built at runtime).
- C3: "PASS cmdline has --no-verification"; mutation (flag removed) -> "FAIL cmdline has --no-verification"; restored.
- C4: bash scripts/trufflehog-scan.sh scan origin/main -> "TRUFFLEHOG CLEAN", exit 0.
- C5: shellcheck (pip shellcheck-py) exit 0.
- Not red-first: the self-test was written after the script (the mutations above prove the cases can fail).
- Review: revisore-codice APPROVE WITH FIXES (PS native calls under Stop: fixed). revisore-sicurezza APPROVE WITH FIXES: M1 --no-ignore-tag, M2 merge refusal (exit 2), M3 print mode exit 3: all fixed with self-test cases. Not fixed (low): install seams usable without INSTALL_DIR, PATH fallback to an unpinned trufflehog; Windows path quoting in the self-test (Linux/cloud only).
- Why not in the bot: a gate script run by hand/cloud, not a repetitive model step. Slow classes: none touched. Open: none high.
