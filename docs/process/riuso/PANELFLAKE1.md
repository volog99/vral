# Riuso — PANELFLAKE1 (Battito: 2 richieste /health invece di 1 dopo 29 s)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore della task · **Ambito:** `PanelShellBrowserTests.Battito_backs_off_and_shows_unreachable_when_health_fails` (fallito una volta nel gate completo sotto carico, riga ~746)
- **Causa ipotizzata dal codice:** `NewClockPageAsync` (riga ~299) chiama `page.Clock.InstallAsync()` senza pausa: l'orologio finto segue anche il tempo reale. Il test avanza 29 s con `RunForAsync` e si aspetta che il timer di 30 s (`BASE_MS`, `BattitoPanel.cs:114`) non sia scattato: se tra l'asserzione e la fine di `RunForAsync` passa più di 1 s reale (macchina carica), il timer scatta e arriva la seconda richiesta.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `BattitoPanel.cs` `start`/`clear`/`tick` (generazione `gen`) | trovato: le risposte di un giro vecchio sono scartate; nessun secondo timer |
| Codice del progetto | altri `dispatchEvent(... "panel:connected")` | solo il clic «Collega» (una volta, prima che `LoginAsync` ritorni) |
| Test del progetto | `StoppedPageAsync` (~riga 604): `EvaluateAsync("Date.now()")` + `Clock.PauseAtAsync(now + 500)` con commento «a slow machine cannot…» | trovato: stessa correzione già usata nella classe, da riusare |
| Documentazione Playwright (nota) | `Clock.InstallAsync` senza `PauseAt`: il tempo scorre naturalmente | conferma la causa |

## Decisione
- **Si riusa:** il modello di `StoppedPageAsync` (pausa dell'orologio finto prima dei passi misurati in tempo finto).
- **Dipendenze esterne nuove:** nessuna.
