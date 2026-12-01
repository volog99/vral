# Riuso — PANELKIT2 (scheda Approvazioni sul kit degli stati)

Rule: PROCESSO.md §16 step 2 (DEC-049). Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore della sessione figlia · **Ambito:** lacuna AUDIT2-G1 (`docs/audits/2026-11-28-rfc008-vs-codice.md` sul ramo task/AUDIT2, riga Approvals: parziale; approva/nega solo dentro Compiti e Commerciale).
- **Cosa la task costruisce:** una scheda «Approvazioni» che elenca `GET /approvals` con rischio e scadenza e permette approva/nega, usando il kit `PanelStates` di PANELKIT1.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `Endpoints/ApprovalsEndpoints.cs:23,28,92` | lista paginata, approve con `current_hash` e `challenge_id` (TRUST10B2), deny; solo `owner_command` |
| Codice del progetto | `Trust/ApproveRouteGuard.cs` | rifiuto 428/503 quando serve la prova d'identità; 422 per corpo non valido |
| Codice del progetto | `Panels/CodingTasksPanel.cs:113` `ctResolve`, `ctOwnerHeaders`; `Panels/CommercialPanel.cs:50` | schema di chiamata approve/deny con le intestazioni di origine del proprietario |
| Codice del progetto | `Panels/PerchePanel.cs` («Da decidere», `GET /decisions`, sola lettura) e iniezione `DashboardEndpoints.cs:89-91` | posto naturale della scheda (lente Adesso), stesso segnaposto |
| Codice del progetto | `Panels/PanelStates.cs` (PANELKIT1) | `pkFetch`/`pkSet` e i 9 stati |
| Test del progetto | `tests/.../Panel/PanelStatesTests.cs`, `PanelBrowserTests.cs`, `scripts/smoke-panel.mjs` | modelli di test nel browser con `RouteAsync` |

## Decisione
- **Si riusa:** il kit di PANELKIT1, lo schema approve/deny di `CodingTasksPanel`, il segnaposto di `PerchePanel`. Nessuna libreria nuova.
- **Cosa entra nel brief:** i file sopra.
