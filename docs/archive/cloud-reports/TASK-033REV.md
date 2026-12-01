# TASK-033REV — re-review of origin/task/TASK-033 (round-2 fixes)
Verdict: CHANGES. Nothing is wired into host/tray yet, so no exploit today; the integrity story is incomplete.
Reviewers: revisore-sicurezza + self. No source/test file changed.

MED
- M1 UpdateHashList.cs:23, UpdateService.cs:65,75 — `NotConfigured` is a public fail-open mode and no loader exists (no caller in repo). Missing/unreadable/oversize list is not handled anywhere; a host loader written "missing => NotConfigured" stages any newer feed package. Parse itself rejects malformed/duplicate/NUL/BOM, but NO test covers NUL, BOM, oversize, missing, unreadable. Fix: add `UpdateHashList.Load(path, feedDir)` (size cap, outside-feed check, reparse check) and make the service refuse when not configured.
- M2 scripts/package-velopack.ps1:31-44 — hash is taken from the untrusted feed copy (trust on first use). Proven: planted 2.0.0 package + `-HashOnly` was blessed (exit 0). Fix: pack to a private temp dir, hash there, then copy to feed; drop or constrain `-HashOnly`.
- M3 UpdateService.cs:81,85 — `Path.Combine(staging, best.FileName)` trusts the name from any IUpdateSource; a rooted or `..\` name escapes staging when no hash list is set (File.Move overwrite). Local-folder source is regex-safe, the interface is not. Fix: validate name with the strict regex, check parent == staging, add fake-source traversal test.
- M4 src/Ryzhuk.Assistant.Tray/Program.cs:25 — tray still uses raw WindowsAutostartRegistration; AuditedAutostartRegistration is never wired, so real autostart changes are unaudited. No wiring test.

LOW
- L1 UpdateModel.cs:75-78 — IsPerUser is lexical; junction/symlink under the root escapes it. Staged file is not re-hashed before apply (same-user swap window after Stage). Refuse reparse points; re-hash at apply.
- L2 package-velopack.ps1:48 — duplicate names resolved last-wins and rewritten clean: a list that fails closed in C# becomes valid. Refuse duplicates. Also non-atomic list write; `-notmatch` hash regex is lowercase-only (stricter than C#).
- L3 LocalFolderUpdateSource.cs:38 — symlink check at list time, open later; hardlinks/junctioned feed pass. Harmless only because hash is on the copied bytes; no test.
- L4 AuditedAutostartRegistration.cs:22 — "allowed" logged before Register; if the registry write fails the ledger is wrong. Also audited when no real change.
- L5 Tests: none proves hashing is on the copy; none for size cap, symlink skip, bad-current-version, script.
Sound: version parsing, constant-time compare, hash computed over the bytes written to the copy, temp cleanup, audit-before-stage / before-autostart (failing-ledger tests), audit detail = version + package name only.
Recurring-findings candidates: allow-list generated from the source it protects (TOFU); security control with fail-open NotConfigured; sink trusts names from an interface; decorator never wired.

Gate (Linux, pwsh): build PASS 0 errors 0 warnings; fast -NoRestore: Passed 6245, Failed 0, Skipped 34.
Merge: `git merge-tree --write-tree origin/main origin/task/TASK-033` clean (tree 660faa1); fast-forward not needed, no conflicts.
