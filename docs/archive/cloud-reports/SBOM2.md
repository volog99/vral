# SBOM2 report
Base 63c39119ca32 (origin/main), head = task/SBOM2 tip (see git log).
Files: scripts/verify.ps1 (+2/-2: header line 46, `if ($Stage -ne 'sbom')` guard on the final Write-LastGate), scripts/tests/proc2-selftest.ps1 (+19: 4 cases json-not-written-sbom*, sbom-keeps-previous, sbom-fail, sbom-fail-nofile).
Commands: pwsh verify.ps1 -Stage build -> exit 0, "BUILD PASS (135.8s): 0 errors, 0 warnings"; pwsh scripts/tests/sbom-selftest.ps1 -> exit 0, "SBOM1 SELFTEST PASS"; gitleaks scan origin/main -> "no leaks found".
proc2-selftest.ps1 NOT RUNNABLE on Linux (Add-Type -OutputType ConsoleApplication unsupported, line 109): new cases unverified on Windows. -Stage fast / full gate NOT run (no src/ change).
Red/green evidence: scratch probe (same 4 scenarios, temp repo, stub sbom.ps1) on origin/main verify.ps1: 4x FAIL (e.g. "FAIL: green, no prior file -> code=0 exists=True"); on modified: 4x PASS.
Criteria: 1 -> json-not-written-sbom, -keeps-previous; 2 -> -sbom-fail, -sbom-fail-nofile (exit 1 + SBOM stage FAILED); 3 -> -Stage all path untouched (only the sbom stage skips the write; reviewer probe confirmed all still writes); 4 -> mutation = original verify.ps1, probe 4x FAIL; 5 -> verify.ps1 header line 46.
Reviewers: revisore-codice APPROVE (no findings); revisore-sicurezza APPROVE WITH FIXES (no high).
Open (low, out of scope): (a) no selftest asserts that a full gate (-Stage all) writes the record; (b) NewRepo does not copy a stub sbom.ps1, so gate-idle-proceeds likely red on Windows since SBOM1.
Why not in the bot: n/a, no new script.
