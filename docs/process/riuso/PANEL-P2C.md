# Riuso — PANEL-P2C (proposte da confermare come schede nel Filo)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore (sessione figlia BATCH1127) · **Ambito:** fetta P2c della spec `docs/superpowers/specs/2026-10-29-pannello-strumento-design.md` §4.2 («Proposte da confermare») + rilievi minori di `docs/cloud-reports/PANEL-P2B-review.md`
- **Cosa la task costruisce:** un piano proposto in chat diventa una scheda con passi, repository, stato e «Conferma» (`POST /chat/proposals/{id}/confirm`, già esistente).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `Panels/ChatPanel.cs` `chPush`/`chRender`/`chConfirm` | il bottone Conferma e i passi esistono già: cambia la resa (scheda) e lo stato dopo la conferma |
| Codice del progetto | `Core/Chat/ChatModels.cs` `ProposalStatus` (awaiting_owner_confirmation, confirming, confirmed), `Core/Chat/ChatService.cs` `ConfirmProposalAsync` (403/404/409 con messaggio italiano) | stati e messaggi riusati; nessuna rotta nuova |
| Prototipo | `docs/design/pannello-strumento/src/filo.js` `Cards.mission` | solo aspetto (usa innerHTML: non si copia) |
| Test | `FiloPanelBrowserTests.cs` (P2A/P2B), `ChatEndpointsTests.cs` | impalcatura e risposte finte con `page.RouteAsync` |
| Online | non necessario | — |

## Decisione
- **Si riusa:** logica di conferma esistente, stati del server, impalcatura dei test.
- **Dipendenze esterne nuove:** nessuna. **Rotte nuove:** nessuna.
