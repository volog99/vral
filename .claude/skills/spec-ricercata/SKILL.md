---
name: spec-ricercata
description: Write a research-backed design spec (code facts + current web research + owner decisions + slices). Use when the owner asks for a spec, a design or "fai una ricerca e scrivi la spec" on a new capability.
---

# Spec con ricerca

Goal: one spec the owner can approve, at minimum token cost. The coordinator writes; subagents only collect facts.

1. **Facts in parallel, in background, in one message** (never duplicate their work yourself):
   - `cloud-esploratore` (or `esploratore`): numbered questions on the code: file:line ranges, the DEC lines that apply,
     related specs in `docs/superpowers/specs/`, owner constraints (hardware, budget). Report of at most 70 lines;
     mark UNCONFIRMED.
   - `general-purpose` web research: today's date in the brief, candidates or options with sources, each fact marked
     [V] (checked on the page) or [I] (inferred), sources R1..Rn, at most 120 lines. It also lists **reuse candidates**
     (this repo first, then online projects and examples): what it does, where, licence, saving, adaptation, risks
     (`docs/process/PROCESSO.md` §16 step 2). External APIs and formats are checked live or marked "not verified".
2. While they run, read only the spec template from the newest file in `docs/superpowers/specs/` (`head -40`) and the
   index rows of the area.
3. Ask the owner only for facts that change the design (e.g. hardware). Everything else becomes a row in the decisions
   table with a proposal.
4. Spec `docs/superpowers/specs/YYYY-MM-DD-<slug>-design.md`, in English, with these sections:
   - header (status `spec, waiting for owner review`, date, origin, builds-on DEC/specs);
   - 1 Goal;
   - 2 What exists today (a table with file:line and state);
   - Reuse (pieces to adapt, with source, licence and checks; no new dependency without the owner's ok) — deep search per skill `ricerca-riuso` (DEC-049), saved also as `docs/process/riuso/<ID>.md`;
   - design;
   - `## Percorsi e consumatori` (required from 2026-11-28, checked by `scripts/lint-spec.py --percorsi-only`): who reads every new type, route, table, flag and counter, and the `TrustRouteTable` row for every new route; a section with no new item says `nessuno: <why>`;
   - phases (if hardware or budget limits apply);
   - slices (`ID | slice | done when`; default behaviour unchanged until the owner opts in);
   - owner decisions (`# | question | proposal`);
   - edge cases (the empty field always);
   - Never;
   - condensed sources.
5. Put the full research in `docs/research/reports/YYYY-MM-DD-<slug>-ricerca.md` and cite it from the spec. Security
   topics get a "needs `revisore-sicurezza`" line in the slice table.
6. Add two rows to `docs/DOCUMENTATION_INDEX.md` (spec `proposed`, research `current`). Do not touch `NEXT.md`,
   `ROADMAP.json` or `CHANGELOG-DECISIONS.md` until the owner approves; the DEC entry lands with the first slice.
7. Run `python3 -I scripts/lint-spec.py --percorsi-only <spec>` (must print SPEC OK) and `powershell -NoProfile -File scripts/check-docs.ps1`, then commit in English and open the PR (cloud: the session
   branch, as a draft).
8. Reply to the owner in Italian in at most 15 lines: what the spec says, the decisions D1..Dn to take, and the next step.
