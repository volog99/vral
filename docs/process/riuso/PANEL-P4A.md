# Riuso — PANEL-P4A (palette Ctrl K: apri e chiedi)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore (sessione figlia BATCH1127) · **Ambito:** prima fetta di P4 della spec `docs/superpowers/specs/2026-10-29-pannello-strumento-design.md` §4.7 + rilievi minori di `docs/cloud-reports/PANEL-P2C-review.md`
- **Cosa la task costruisce:** palette modale (Ctrl K, `/` nel composer vuoto) con ricerca senza accenti su lenti e sezioni del pannello e «Chiedi all'assistente: …» che scrive nel composer senza inviare. Nessuna azione che modifica (fetta P4b).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Prototipo | `docs/design/pannello-strumento/src/palette.js` (52 righe: combobox + listbox, `aria-activedescendant`, frecce/Invio/Esc, filtro con `normalize('NFD')`) | si riprende il modello di interazione; il prototipo usa `h()` e innerHTML indiretto: si riscrive con `createElement`/`textContent` |
| Codice del progetto | `ShellPanel.cs` `Layers` (inert, focus, Esc solo sullo strato in cima), `Lenses`, `route()` | la palette è uno strato di `Layers`; aprire = impostare `location.hash` |
| Codice del progetto | DOM del pannello: `.sheet[data-lens]` e `section.card[id] > h2` | elenco «Apri» costruito dal DOM, nessun elenco duplicato da mantenere |
| Online | WAI-ARIA APG, pattern «Combobox» con listbox popup (w3.org/WAI/ARIA/apg/patterns/combobox) | ruoli e tasti già riflessi nella spec §4.7; nessun codice copiato |

## Decisione
- **Si riusa:** modello di interazione del prototipo, `Layers` e `route()` del guscio.
- **Dipendenze esterne nuove:** nessuna. **Rotte nuove:** nessuna.
