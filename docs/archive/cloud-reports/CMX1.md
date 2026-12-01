task: CMX1 (report schema v1 + scripts/lint-rapporto.ps1)
base sha: 6b1958b  head sha: 3642bb1 (before this report commit)
commands: lint-rapporto-selftest.ps1 exit 0 "ALL PASS" (19 cases); verify -Stage build exit 0 "BUILD PASS 0 errors, 0 warnings"; verify -Stage fast -NoRestore exit 0 (no C# changed); Slow classes not run
files: docs/process/RAPPORTO-SCHEMA.md, scripts/lint-rapporto.ps1, scripts/tests/lint-rapporto-selftest.ps1, scripts/tests/fixtures/rapporto-{valid,invalid}.md (222 insertions)
criterio 1: MET self-test valid_fixture_report_ok_exit_0
criterio 2: MET self-test invalid_warn_mode_exit_0 and invalid_enforce_mode_exit_1
criterio 3: MET self-test runs on throwaway %TEMP% dir, ALL PASS
criterio 4: MET RAPPORTO-SCHEMA.md table lists keys, values, mode (R01-R06)
revisore-codice: FIX (no high); 3 minors fixed (blocking field parse, empty -Path exit 2, ASCII-safe test); range file:line left as is
revisore-sicurezza: FIX (no high); medium near-miss lines, low path base, low echo sanitising: all fixed with tests; no re-review of the fixes
non verificato: gitleaks binary missing, regex scan of diff clean; Slow classes not run; reviewers did not re-check the final fixes; COMUNICAZIONE.md untouched; schema doc not added to DOCUMENTATION_INDEX.md
why not in the bot: deterministic lint, no model needed (PROCESSO.md section 15)
