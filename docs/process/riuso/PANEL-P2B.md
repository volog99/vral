# Riuso — PANEL-P2B (riepilogo del mattino nel Filo)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore (sessione figlia BATCH1127) · **Ambito:** fetta P2b della spec `docs/superpowers/specs/2026-10-29-pannello-strumento-design.md` §4.2 («Riepilogo del mattino») + rilievi bassi di `docs/cloud-reports/PANEL-P2A-review.md`
- **Cosa la task costruisce:** scheda «Mentre dormivi» in cima al Filo da `GET /summary/morning`, schede azione (FEATP1A) come chip verso le sezioni del pannello.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `Panels/MattinoPanel.cs` (`mtFetch`, `mtText`, gestione 401/403/404/503) | stesso schema di lettura e di errore, nessuna modifica a MattinoPanel |
| Codice del progetto | `Endpoints/MorningSummaryEndpoints.cs` (`CardJson`, `CardActionJson`), `Core/Summary/ActionCardSource.cs` (percorsi delle azioni) | contratto esistente; mappa fissa percorso → sezione del pannello |
| Codice del progetto | `ShellPanel.cs` `route()` / `Lenses.of` | un hash di sezione apre già la lente giusta |
| Test | `FiloPanelBrowserTests.cs` (P2A), `MattinoPanelTests.cs` | impalcatura e risposte finte con `page.RouteAsync` |
| Online | non necessario: nessuna libreria, solo DOM | — |

## Decisione
- **Si riusa:** schema di MattinoPanel, routing del guscio, impalcatura dei test di P2A.
- **Dipendenze esterne nuove:** nessuna. **Rotte nuove:** nessuna (solo GET esistente).
