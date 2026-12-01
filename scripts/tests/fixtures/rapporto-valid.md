task: DEMO
base sha: 6b1958b
verdict: FIX
finding: medium | scripts/demo.ps1:12 | blocking no | missing -LiteralPath
finding: high | scripts/demo.ps1:30 | blocking yes | path not validated
criterio 1: MET lint-selftest valid_fixture_ok
criterio 2: UNVERIFIED needs Slow class
non verificato: Slow classes not run here
decisioni: none
