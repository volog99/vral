---
name: status
description: Project status from docs/ROADMAP.json (owner-invoked only).
disable-model-invocation: true
---

# Stato progetto

1. Run `powershell -NoProfile -File scripts/status.ps1` from the repo root. It prints nothing on success: it refreshes the status blocks from `docs/ROADMAP.json`.
2. Read only the block between `<!-- status:begin -->` and `<!-- status:end -->` in `NEXT.md` (Grep the markers with `-A4`; never read the whole file or the script).
3. Reply in Italian, at most 5 lines: done/total, current phase, open task IDs. If the script fails, say so in one line with its error and stop.
