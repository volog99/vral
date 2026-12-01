# PROC1127F review (revisore-sicurezza, independent, read-only)

Verdict: APPROVE
Head: f4254eb93251e0df87796af167f3ac22f50ba561

## Round 2 (focused re-review of fix round 1: 787906d..f4254eb, commits 9f6481e and f4254eb)

All five round-1 findings are closed, and I found no regression. I proved each fix by re-applying a mutant to a scratch copy (outside every worktree): every mutant now fails the self-test.
- F1 test gaps: closed. `:207`, the backslash normalization (m_norm), fails 5 checks: the c6 report keys with C:\ backslashes. `:125`, the prefix rule (m_prefix), fails c6 BrokerRequestSigner. `:127`, the security-files rule (m_files), fails c6 Marker.cs. The empty-key fail-closed check (m_empty) fails c6 empty key. Removing the kill (m_nokill) fails c7, and so does `Kill($true)` changed to a non-tree `Kill()` (m_notree). So the real one-minute timeout case does prove the tree kill: the sleeping grandchild has to be gone.
- F2 unknown parameter: closed. `[CmdletBinding()]` plus `ValueFromRemainingArguments` give exit 2 before any action. Removing the `$Unknown` check (m_unknown) fails c4: a fake dotnet on PATH proves that `dotnet tool` is never called. The self-test no longer starts the real dotnet tool commands.
- F3 swallowed reason: closed. New-TempConfig no longer returns output, and putting `| Out-Null` back (m_outnull) fails c5.
- F4 security list from the base: closed. `git show <validated sha>:docs/process/SECURITY-PATHS.txt` is used whenever `-Base` is given, and the case with no list in the base fails closed. Reading HEAD instead (m_headsec) fails c6, because the head of the fixture weakens its own list.
- F5 inventory: closed. `scripts/mutation-diff.ps1 -Repo C:/t` is in notAllowed (settings-hardening-selftest.ps1:251), the new vector passes, and the riuso note is corrected.
- Runs at f4254eb:
  - mutation-diff-selftest, full run including the slow c7 (not -SkipSlow): ALL PASS. No `sleep 600` process and no `ryzhuk-mutdiff-*` dir is left; the only remaining one belongs to the real Stryker run of the coordinator.
  - settings-hardening-selftest: the same 7 FAIL names as at a3593ab and at 787906d, all pre-existing, none about mutation-diff.
- Regressions checked:
  - Probing `-Base` with option-like values still gives exit 2.
  - c1, c2 and c3 still pass with the list committed into each fixture base.
  - The fake dotnet only intercepts `tool`, and only in child processes, so the pwsh host shim on Linux is unaffected.
  - Cleanup stops only the fake PID that the case itself wrote.
- Not executed here: the Windows path of c7 (`dotnet.cmd` with `taskkill /T`), because there is no Windows host. I read it and judge it consistent; the owner can run the self-test once on Windows.
- Diff cap: the task adds 487 lines without riuso (script 249, self-test 236, 2 lines elsewhere), over the 400 cap. I accept the proposed `Deroga:` reason. The overage is the mutation-killing and timeout-kill cases that this review asked for, and splitting them from the code they prove would leave an unproven slice.

## Round 1 history (head 787906d, outcome CHANGES, all now closed)
1. MEDIUM: the self-test did not prove `:207` backslash keys, `:125` prefix rule, `:127` security-files rule, `:117` empty-list fail-closed, or `:173` timeout kill (five mutants all gave ALL PASS).
2. MEDIUM: the unknown-parameter case passed for the wrong reason. Without CmdletBinding, `-RunnerExe x` was silently ignored and the case ran the real dotnet tool commands.
3. LOW: `New-TempConfig | Out-Null` swallowed the unavailable reason.
4. LOW: SECURITY-PATHS was read from the head under review instead of the base.
5. LOW: mutation-diff was missing from the notAllowed inventory, and the riuso note was wrong.

## Notes (not findings, unchanged)
- A timeout kill skips the Stryker `.stryker-unchanged` restore, so the instrumented Core.dll can stay in the ignored Release test bin until the next build. Do not run the script alongside verify in the same worktree.
- The real 4.16 report key format is still unconfirmed, because the background run has not finished. The mapping handles absolute keys (either separator) and project-relative keys.

New finding class for RECURRING-FINDINGS (round 1): a negative self-test passes for the wrong reason. A PowerShell script without CmdletBinding silently ignores an unknown parameter and falls through to the real side effect; assert the exact exit code and reason, with a fake executable proving it was never called.
