# Riuso — PANELFLAKE2 (nessun test del browser dipende dal margine dell'orologio reale)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore della task · **Ambito:** seguito di PANELFLAKE1 (review: `Holding_stop…` righe ~469-475, `Riprendi_disarms…` righe ~523-524 senza pausa)
- **Cosa la task costruisce:** la pausa dell'orologio finto (`PauseClockAsync`, PANELFLAKE1) in ogni test che usa `NewClockPageAsync` e poi conta richieste o timer; una prova rossa per schema.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Test del progetto | `Clock.InstallAsync`, `PauseAtAsync`, `RunForAsync`, `NewClockPageAsync` in `tests/` | solo `tests/Ryzhuk.Assistant.Tests/Panel/PanelShellBrowserTests.cs` (43 righe) |
| Test del progetto | `PauseClockAsync` e il test di prova `Battito_backoff_wait_moves_only_with_the_fake_clock` (PANELFLAKE1) | riuso diretto: stesso helper e stessa iniezione di guasto |

## Decisione
- **Si riusa:** helper e modello di prova di PANELFLAKE1. **Dipendenze nuove:** nessuna.
