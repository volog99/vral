# OSVSCAN1 report
Base d71888f (origin/main), branch task/OSVSCAN1. New: scripts/osv-scan.ps1, scripts/osv-scanner-empty.toml, scripts/tests/osv-scan-selftest.ps1 (no existing file changed).
Pin: osv-scanner v2.7.0 (asset 2026-10-12, 15 days old), sha256 from the release SHA256SUMS, matched on the downloaded linux asset.
- selftest: exit 0, "osv-scan selftest: all passed" (21 checks). Red first: "FAIL tampered binary: CHECKSUM MISMATCH printed" (script absent).
- Crit 1: tampered binary refused, exit != 0, no file left (3 checks). Crit 2/3: exit 1 with package/version/id/fixed only (canary details not printed), 0 clean, 2 on tool error/empty/unparseable/no-results/missing tool; each lockfile named with its count; rz and ANDROID lines.
- Crit 4 mutation (hash check -> `if ($false)`): "FAIL tampered binary: exit != 0 code=0" and "no file left"; reverted.
- Crit 5 real run after -Install (exit 0): "SUMMARY lockfiles=9 findings=0" (8 packages.lock.json + requirements). Sanity: pyyaml==5.3 fixture gives 4 findings, exit 1; an untracked osv-scanner.toml ignore does not hide them (--config pinned to the empty toml).
- gitleaks scan origin/main: no leaks. Slow classes: none touched. No dotnet code touched, verify.ps1 not needed.
- revisore-codice: APPROVE WITH FIXES, medium 1 (empty output fail-open) and 2 (non-ASCII paths) fixed with tests.
- revisore-sicurezza: APPROVE WITH FIXES, medium (per-directory osv-scanner.toml could silence findings) fixed with --config + test; low untested fail-closed paths now tested.
Open (low, not fixed): scan does not re-hash the installed binary; failed -Install exits 1 and deletes a previous good binary; exit 128 treated as zero packages.
RESTA: ANDROID has no lockfile and no wrapper, `gradle.lockfile` not generated (needs dependencyLocking edits and Maven network; skipped). Why not in the bot: it is a pre-merge supply-chain check, not a repeated model step.
