Task F4-fix: close the 5 review findings on commit 8356423 (verify.ps1 flaky retry).
Worktree: C:\Users\volob\Desktop\Ryzhuk Assistant\.claude\worktrees\F4-gate (work only there; first run `git rev-parse --show-toplevel` and stop if it differs)
Agent: implementatore-script. Rule files to read: powershell-script, security
Files (estimated lines each): edit scripts/verify.ps1 (~60) | edit scripts/tests/auto1-selftest.ps1 (~80, section G) | edit .claude/skills/ryzhuk-task/SKILL.md (1 line) | edit docs/process/RECURRING-FINDINGS.md (2 lines) | edit docs/process/PROCESSO.md (line 31 only)
Refs: scripts/verify.ps1:248 denylist; :276 segment rule; :352-357 retry count check; :478 trx name; scripts/pick-reviewer.ps1:136; SKILL.md `security-prefixes` line
Contracts: exit codes unchanged 0 ok / 1 failed / 2 usage
Acceptance (new G cases, red first, files under %TEMP% only, stubbed runner as in G1-G9):
1. Given a diff touching docs/process/FLAKY.txt, then pick-reviewer returns revisore-sicurezza or both: add `docs/process/FLAKY.txt` to security-prefixes in SKILL.md (case G10).
2. Given a registered name containing Owner Token Bearer Secret Path Guard Capabilit Process Hardening Docker Broker Peer Grant Quarantine Leak Sandbox Auth Credential Policy Approval Audit, then it is never retried (case G11, one per word).
3. Given a registry entry that is a namespace prefix of more than one class in the trx TestDefinitions className, then refuse it: no retry (case G12). Exact class or class.method only.
4. Given a retry trx where a name was not Passed, or where the passed tests differ from the failed names, then TEST FAIL; names come from TestMethod className+name, not testName (case G13).
5. Given two runs in the same second, then trx file names differ (GUID suffix) and a trx not belonging to this run is never read (case G14).
6. PROCESSO.md line 31: replace `[F4: oggi verify.ps1 non ritenta]` with the real behavior in one short sentence; add the two new finding classes to RECURRING-FINDINGS.md: "gate-policy data file routed as neutral doc (self-registering bypass)" and "security exclusion by name denylist instead of the routing source of truth".
7. `-Only C`, `-Only F`, `-Only G` ALL PASS.
Recurring findings (tick each in the report): argument injection from parsed log text; reparse points; trailing-backslash quoting; self-registering bypass; denylist instead of source of truth.
Safety: never touch the real data dir, ledger, `%LOCALAPPDATA%\RyzhukAssistant` or other worktrees; run scripts as `powershell -NoProfile -File ...` (Windows PowerShell 5.1 syntax only).
Gate: `powershell -NoProfile -File scripts/tests/auto1-selftest.ps1 -Only G` (also C, F) must end ALL PASS; no C# change, so no scripts/verify.ps1 -Stage run; never raw dotnet.
Out of scope: src/, tests/ C#, close-task.ps1, other worktrees.
Report (at most 15 lines): files changed; self-test summary lines; per criterion the red-first case, else UNVERIFIED; risks. Do NOT commit, push or merge.
