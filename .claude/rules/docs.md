---
paths:
  - "*.md"
  - "docs/**"
---

# Documentation rules (loaded only when touching docs)
- Surgical edits to the affected sections; never regenerate a whole document.
- Status words: proposed / implemented / verified / blocked / not run. "Verified" requires an observed command result (command + outcome + date).
- `NEXT.md` holds exactly one canonical next task; history goes to `docs/AI-HANDOFF.md`, decisions to `CHANGELOG-DECISIONS.md`.
- A rule lives in one place; cite it elsewhere instead of duplicating.
- Never delete source documents; supersede with a note. Update `docs/DOCUMENTATION_INDEX.md` when adding an important doc.
- Naming (new files only, never rename existing ones): dated docs start with `YYYY-MM-DD-`; new files use lowercase-hyphen names.
- Finished reports and plans move to `docs/archive/` (same sub-path) with `git mv`, updating every live reference.
- Each archive move gets one row in `docs/archive/README.md` (what, when, why, live replacement).
- Canonical design docs live in the ryzhukai.net repo (`07_RYZHUK_ASSISTANT_SPEC.md`, `02_STEP_BY_STEP_CHECKLIST.md`, under `docs/` of that repository, not of this one); do not copy them here.
