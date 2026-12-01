WINWINDOW1 base 00b1abc (origin/main) head ff63266 (+ this report); files: scripts/win-slow-window.ps1 +93, scripts/tests/win-slow-window-selftest.ps1 +165
verdict: APPROVE
criterio 1: MET params (red: "FAIL params -- script missing")
criterio 2: MET low_ram_skips (red: "FAIL low_ram_skips -- exit=1 log=")
criterio 3: MET single_filter (red: "FAIL single_filter -- calls=0 marker=")
criterio 4: MET pass_logged, fail_logged, no_tests (red: "FAIL no_tests -- exit=0 ... result PASS"; zero tests is FAIL no_tests, exit 1)
criterio 5: MET no_kill (red: "FAIL no_kill -- source missing or contains a kill")
criterio 6: MET empty_classes, bad_chars incl. '.' '_._' (red: "FAIL bad_chars -- [. exit=0][_._ exit=0]"); extra: duplicate_classes, log_unwritable, missing_verify
cmd: powershell -NoProfile -File scripts/tests/win-slow-window-selftest.ps1 exit 0 "ALL PASS" (12 cases, pwsh 7.6 Linux)
cmd: scripts/verify.ps1 -Stage build exit 0 "BUILD PASS: 0 errors, 0 warnings"; -Stage fast -NoRestore exit 0 "Passed! Failed: 0, Passed: 7456"
review: revisore-codice VERDICT: APPROVE (3 low, 2 fixed); revisore-sicurezza VERDICT: CHANGES (1 medium zero-test false PASS, 2 low) then APPROVE after fixes
finding: low | scripts/tests/win-slow-window-selftest.ps1 | blocking no | ram_unreadable path and -MinFreeMb <= 0 untested (both fail closed)
non verificato: Windows PowerShell 5.1 run of the self-test; the real Slow window on Windows; repo agents run as general-purpose with their .md definitions (not loaded at session start)
perché non nel bot: brief-requested standalone script; it can be wired into rz later (scripts/rz/automazioni.toml lint passes unchanged)
