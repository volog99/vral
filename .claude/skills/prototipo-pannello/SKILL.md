---
name: prototipo-pannello
description: Change, rebuild and verify the panel design prototype (docs/design/pannello-strumento). Use when the owner asks to see, change or extend the panel design before implementation, or when a panel slice needs the reference rendering.
---

# Prototipo del pannello «Strumento»

Design source of truth: `docs/superpowers/specs/2026-10-29-pannello-strumento-design.md` (grep the section, never read it whole). The prototype is a design asset, not product code.

## Change
1. Edit only the files in `docs/design/pannello-strumento/src/` (one file per area: `shell`, `decide`, `filo`, `lenses`, `palette`, `nucleo`, `rete`, `com`, `mem`; styles in `tokens.css`, `layout.css`, `nucleo.css`; scenarios in `data.js`). Never edit `anteprima.html` by hand.
2. Keep the spec rules: no blur/shadow/glow/soft gradient (§7), text ≥ 11 px and ≥ 4.5:1, `textContent` only (the `h()` helper), focus/inert via `Layers` (§10).
3. A design decision that changes behaviour goes into the spec section it belongs to (surgical edit), not only into the prototype.

## Rebuild and verify
1. `python3 docs/design/pannello-strumento/build.py`
2. `node docs/design/pannello-strumento/verifica.js <scratch-dir>` — must end with `VERIFICA OK` (page errors, banned effects, horizontal scroll, palette, Esc layers, inert, focus, reduced motion, fps ≥ 30 under load).
3. Look at a few screenshots from the scratch dir (contact-sheet them if many); quote the `VERIFICA OK` line in the report.

## Real data
To refresh `docs/design/pannello-strumento/src/dati-reali.json`, start the host ONLY with throwaway `RYZHUK_ASSISTANT_DATA` / `RYZHUK_ASSISTANT_PORT` / `RYZHUK_ASSISTANT_MISSIONS_DIR` in the same command (CLAUDE.md), call `/v1/assistant/...` with the temp token plus `X-Ryzhuk-Origin-Type: owner_command` and `X-Ryzhuk-Origin-Channel: assistant_owner_session`, stop the host you started, and never store owner data in the repo.
