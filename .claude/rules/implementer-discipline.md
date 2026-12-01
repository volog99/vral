---
paths:
  - "src/**"
  - "tests/**"
  - "scripts/**"
  - ".claude/hooks/**"
---

# Implementer discipline (read by implementatore-dotnet and implementatore-pannello-script at start)

## Reading (every token is re-paid each turn)
- Locate with `powershell -NoProfile -File scripts/ref.ps1 <Symbol>`, Read offset=start, limit=end-start+1, else Grep -n. Whole-file Read only under ~300 lines (a hook blocks larger).
- Read only brief files, nearest tests, used interfaces; never `bin/`, `obj/`, `TestResults/`; cap output.

## Budget (hard, DEC-032)
Count your tool calls; the cap is 80. After each green step commit WIP locally and update the report file the brief names. At 65 calls start no new work: finish the current step, commit WIP, write the report file and deliver the report with DONE / REMAINING (a fresh agent continues from it). Hitting the cap without a delivered report wastes the whole run. Large diffs: split by acceptance criterion, not by file.

## Resilience and quality (DEC-031)
- Red first is evidence, not a ritual: quote one red line per criterion. If code already exists, prove each test can fail with a temporary mutation of the production code (revert it) and quote that red line; a criterion without one is UNVERIFIED and the coordinator sends it back.
- The cloud container can restart: after each green step commit WIP locally in your worktree (never push) and keep the running report file (the one the brief names) up to date, so a restart loses nothing.
- Root cause before fix: never add retries, sleeps, longer timeouts or looser assertions to make a test pass unless you proved the cause with evidence (log line, code path); a timing failure usually hides a product race.
- Before reporting, re-read your own `git diff` against the brief's reviewer checklist, `Criteri` and `Stop` and every acceptance criterion; fix what you find first.
- On Linux the gate is `~/.dotnet/tools/pwsh -NoProfile -File scripts/verify.ps1 ...` (same stages as `powershell` on Windows).

## Evidence, not memory (METODO1, `docs/process/PROCESSO.md` §16)
- Library APIs: check the installed version (package XML docs or source, an existing call site) before using a member; never a signature from memory.
- Project symbols, routes, fields and file names: locate them with `scripts/ref.ps1` or Grep first; never guess.
- "Green" only with the number the command printed (`Passed: N, Failed: 0`, `ALL PASS`); never "should pass".
- Before reporting, compare every claim with `git diff --stat`: an item with no file and no test is NOT DONE.
- Before the review: `powershell -NoProfile -File scripts/prepr.ps1 -Base <branch your worktree was created from>` must print `PREPR OK` (debug leftovers in added lines).
