Task F7-fix: close 2 security review findings in scripts/sync-git.ps1 -Push (commit 06b1903).
Worktree: C:\Users\volob\Desktop\Ryzhuk Assistant\.claude\worktrees\F7-sync (work only there; first run `git rev-parse --show-toplevel` and stop if it differs)
Agent: implementatore-script. Rule files to read: powershell-script, security
Files (estimated lines each): edit scripts/sync-git.ps1 (~30) | edit scripts/tests/sync-git-selftest.ps1 (~80) | edit docs/process/RECURRING-FINDINGS.md (1 line)
Refs: scripts/sync-git.ps1:381-382 gitleaks config read from $state.MainSha; :392 scan; :426 checks; :473 push of symbolic refs/heads/main; Test-CloseLockLive; scripts/close-task.ps1:423,440 (config from the trusted base)
Contracts: exit codes unchanged 0 aligned / 1 misaligned or stray / 2 usage / 11 gitleaks
Acceptance (new self-test cases, red first, throwaway repos under %TEMP% only):
1. Given an unpushed commit that adds BOTH a `.gitleaks.toml` allowlist and a planted secret, then -Push exits 11 and pushes nothing: the config is read from $state.OriginSha (the tree already on origin), else built-in defaults (case S6c).
2. Given main moves forward between the scan and the push (simulate with a seam or a hook that commits during the scan), then -Push refuses, nothing pushed (case S6d): push the scanned SHA as `"<MainSha>:refs/heads/main"` (plain push, never force) and, right before the push, require `refs/heads/main` still equals MainSha.
3. Given a live close-task lock, then -Push refuses with exit 1, nothing pushed (case S6e, same Test-CloseLockLive as -Apply).
4. Existing cases S1..S14 still pass; whole self-test ALL PASS under Windows PowerShell 5.1.
5. RECURRING-FINDINGS.md: add the class "scan-then-push TOCTOU / policy from scanned content".
Recurring findings (tick each in the report): self-registering bypass (policy from scanned content); scan-then-push TOCTOU; argument injection; destructive action on unmerged work.
Safety: never touch the real repo refs, real remote, real data dir or other worktrees; run scripts as `powershell -NoProfile -File ...` (Windows PowerShell 5.1 syntax only). Do not run -Apply or -Push on the real repo.
Gate: `powershell -NoProfile -File scripts/tests/sync-git-selftest.ps1` must end ALL PASS; no C# change, so no scripts/verify.ps1 -Stage run; never raw dotnet.
Out of scope: src/, close-task.ps1, verify.ps1, other worktrees.
Report (at most 15 lines): files changed; self-test summary lines; per criterion the red-first case, else UNVERIFIED; risks. Do NOT commit, push or merge.
