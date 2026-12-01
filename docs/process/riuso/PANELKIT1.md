# Riuso — PANELKIT1 (kit comune dei 9 stati delle schede del pannello)

Rule: PROCESSO.md §16 step 2 (DEC-049). Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore della sessione figlia · **Ambito:** lacuna AUDIT2-G5 (`docs/audits/2026-11-28-rfc008-vs-codice.md`), prima fetta.
- **Cosa la task costruisce:** un modulo del pannello (`PanelStates`: CSS + JS) con i 9 stati di RFC-008 D11 e un fetch che distingue 401/403, rete assente e errore del servizio; la scheda «Salute» migrata come esempio.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `Endpoints/DashboardEndpoints.cs:299` `api()` | nasconde il codice di stato: la regola panel-js chiede un `fetch` proprio per distinguere 401 da 5xx da irraggiungibile |
| Codice del progetto | `Panels/HealthPanel.cs` (50 righe), iniezione `/*HEALTH_CSS*/` e `/*HEALTH_SCRIPT*/` in `DashboardEndpoints.cs:62-64` | scheda piccola da migrare; il kit si inietta con lo stesso segnaposto, senza toccare il modello HTML |
| Codice del progetto | `Panels/PanelFonts.cs`, `ShellPanel.cs` | schema «classe statica con costanti Css/Script» |
| Test del progetto | `tests/.../Panel/PanelBrowserTests.cs` (Playwright, `page.Clock`), `scripts/smoke-panel.ps1` | test nel browser e prova di fumo |
| Spec | RFC-008 §8 (ryzhukai.net @ 3da79a8), `docs/superpowers/specs/2026-10-29-pannello-strumento-design.md` §6-§7, §10 | elenco degli stati; stile 1px, niente ombre |

## Decisione
- **Si riusa:** schema delle classi `*Panel` e il segnaposto della scheda Salute; nessuna libreria nuova.
- **Cosa entra nel brief:** `src/Ryzhuk.Assistant.Api/Panels/HealthPanel.cs`, `src/Ryzhuk.Assistant.Api/Endpoints/DashboardEndpoints.cs` (righe 62-64, 299), `tests/Ryzhuk.Assistant.Tests/Panel/PanelBrowserTests.cs`, `scripts/smoke-panel.ps1`.
