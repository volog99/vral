---
paths:
  - "scripts/rz/**/*.py"
---

# Python rules for the `rz` daemon (read before touching scripts/rz)
- Standard library only; Python 3.11+. No new dependency without an `STRUMENTI.md` entry. Security paths and fail-closed behaviour: `.claude/rules/security.md`.
- The daemon binds loopback only and every state-changing request needs the token; a `POST /cmd` is checked against its level (1-4) before it runs. Never log or echo the token.
- Subprocesses: argument lists only, no `shell=True`, a timeout on every call, output capped, the whole process tree killed on timeout (job object on Windows).
- State and registry writes are atomic (temp file + replace) and go through `StateStore.update`; two writers never edit the same file. Open files with an explicit `encoding="utf-8"`.
- A module's `tick` is idempotent, fast and never raises out of the loop: catch, log one line, continue. Destructive commands are two-phase and need a recorded consent.
- Tests: `python -m unittest` under `scripts/rz/tests`, a throwaway directory per test, no network, no real data dir, no sleeps as ordering (use events or a fake clock). A new behaviour starts with a test that fails.
- Paths are `pathlib.Path`; no hard-coded drive letters; never read or write `%LOCALAPPDATA%\RyzhukAssistant` from tests.
