# LINTBRIEF2 report
base 97714f9, head ca67797 (report commit follows). Linux pwsh 7; verify.ps1 NOT run (no src/tests/android change).
Files: CLAUDE.md (+1 sentence), TESTA.txt (+1 bullet), lint-brief.ps1, selftests pv2-agents, proc6, pv2-restart, token1 (7 files, +36/-12).
1. Per-criterion proof: pv2-agents case 'criterion without proof -> exactly Criteri 2: no proof named' PASS; split "2." + next-line case PASS; continuation-line proof PASS. Red-first by mutation was not run separately (code written before the case): the old token1 case failed red on the new code (WARN case expected) before I updated it.
2. TESTA bullet added; no hash/self-test pins its bytes (Grep TESTA: flow1 StartsWith(file), pv2 copies file) -> none updated; both pass.
3. Templates in docs/process/briefs/*.md are all CRITERI placeholders (out of scope); fixtures with proofs lint BRIEF OK (pv2-agents ALL PASS exit 0).
4. Unnumbered Criteri keeps `Criteri has no numbered criteria`, no per-criterion line: pv2-agents case PASS.
5. `git diff CLAUDE.md` one line; check-instruction-drift DRIFT OK.
Other selftests: proc6 only load-repro fails (Start-Process, Linux); process only pick-reviewer quoted path fails (same on origin/main, verified); pv2-restart 2 fails "powershell non trovato" (Linux); token1 passed exit 0 once, later runs exit 1 with Broken pipe in a hook test and no FAIL line (env).
Changed fixtures: token1 old WARN case now expects BRIEF FAIL (brief intent changed warning->fail).
Review: revisore-codice VERDICT: OK (2 minor: plural `tests` not accepted; skill scrivere-task not in repo). revisore-sicurezza VERDICT: findings low, all fixed (List.Add instead of +=, bare "N." criterion, pv2-restart fixture); older quadratic `\s+` at lint-brief:80 left (pre-existing).
gitleaks missing: regex scan of added lines found nothing.
Why not in bot: lint is a deterministic script already.
