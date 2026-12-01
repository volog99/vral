# SBOM1 report
Base d71888f (main), head = task/SBOM1 tip (see git log). Tool flags: `dotnet-cyclonedx <sln> -o <Out> -fn bom.json -F Json -t` (-t = exclude test projects).
- verify.ps1 -Stage build: exit 0, "BUILD PASS (130.9s): 0 errors, 0 warnings"
- verify.ps1 -Stage fast -NoRestore: exit 0, "TEST PASS fast (125.3s)"; no artifacts/ created by build or fast
- verify.ps1 -Stage sbom: exit 0, "SBOM PASS: .../artifacts/sbom/bom.json"
- scripts/tests/sbom-selftest.ps1: red first ("FAIL script exists"), then exit 0 "SBOM1 SELFTEST PASS" (14 cases)
Criteria: 1 selftest cases real solution + bom.json valid/CycloneDX/pkg:nuget/no .Tests; 2 "no solution: exit 1" + "missing root: exit 1 + reason" (verify sets $failed on sbom.ps1 exit != 0; stage red not tested via verify itself); 3 dotnet-tools.json cyclonedx 6.3.1, rollForward false, "manifest: cyclonedx pinned"; 4 build/fast runs above.
Files: .gitignore, dotnet-tools.json, scripts/sbom.ps1, scripts/verify.ps1, scripts/tests/sbom-selftest.ps1, docs/process/SECURITY-PATHS.txt + reviewer-routing.json (sbom.ps1 added, per security review).
Reviews: revisore-codice APPROVE WITH FIXES (SBOM before gated-tree record, only on full gate: fixed). revisore-sicurezza APPROVE WITH FIXES (security-route sbom.ps1, env scrub CYCLONEDX_*/GITHUB_TOKEN/GH_TOKEN, flag/scrub tests: fixed). Not re-reviewed after fixes.
Open: last-gate.json is written for -Stage sbom (low, left); lint-security tools missing here (not run); Slow classes not run; stage 'all' sbom path not run end to end.
Why not in the bot: gate step is a fixed deterministic script, no model involved.
