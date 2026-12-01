# Riuso — PANEL-P2A (Filo al centro: chat a tutta altezza, composer)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore (sessione figlia BATCH1127) · **Ambito:** fetta P2a della spec `docs/superpowers/specs/2026-10-29-pannello-strumento-design.md` §4.2, §12 riga P2
- **Cosa la task costruisce:** il Filo occupa il centro: lista dei messaggi a tutta altezza, composer fisso in basso con modello e contesto, pulsante «parla» nel composer; i riquadri Voce (interruttore del microfono) e Profilo passano nella lente Sistema.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `src/Ryzhuk.Assistant.Api/Panels/ChatPanel.cs` (chat, voce, profilo, conferma proposte) | si riusa tutto lo script: cambiano solo markup e CSS, gli id restano |
| Codice del progetto | `ShellPanel.cs` (`.filo`, `Layers`, `Lenses.of`, `route`) | il routing degli id dentro le lenti porta già `#voce`/`#profilo` nella lente Sistema |
| Codice del progetto | `DashboardEndpoints.cs` `refreshStatus` (`#primaryModel`) | fonte del nome del modello per la riga del composer; nessuna rotta nuova |
| Prototipo | `docs/design/pannello-strumento/src/filo.js`, `layout.css` | solo riferimento visivo (usa `innerHTML`: non si copia, spec §10) |
| Test | `tests/Ryzhuk.Assistant.Tests/Panel/PanelShellBrowserTests.cs`, `PanelBrowser.cs` | stessa impalcatura Playwright per i nuovi test |
| Online | non necessario: layout CSS flex standard, nessuna libreria | — |

## Decisione
- **Si riusa:** script della chat invariato, impalcatura dei test del guscio, token di §7.1 già in `ShellPanel.Css`.
- **Dipendenze esterne nuove:** nessuna. **Rotte nuove:** nessuna.
