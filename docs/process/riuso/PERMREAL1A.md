# Riuso — PERMREAL1A (visibilità dei permessi non applicati + governor_manage nel marcatore)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. La ricerca della spec (`docs/process/riuso/PERMREAL1S.md`) copre la parte web; qui solo le query della slice.

- **Data:** 2026-11-27 · **Autore:** coordinatore · **Ambito:** PERMREAL1A, spec `docs/superpowers/specs/2026-11-27-permessi-reali-design.md` §4.3, §5
- **Cosa la task costruisce:** DTO di lettura per GET `/permissions` con `enforced` ed `effective_state`; stato `blocked` nel grafo; `"off"` verso Ryzhuk OS per i nomi del marcatore; `governor_manage` nel marcatore senza esenzione per nome.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `PermissionCatalog.NotYetEnforced`, `PermissionCatalog.EffectiveState`, `GraphService` permessi, `PermissionSyncService` payload | trovato, si estende |
| Test esistenti | `NotYetEnforcedPermissionTests`, `NotYetEnforcedPermissionSourceRuleTests`, `PermissionSyncIntegrationTests`, `RegistryIntegrationTests` | si estendono |
| Online | coperto dalla spec (nessuna query nuova: la slice è solo presentazione) | — |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | `PermissionCatalog.NotYetEnforced` + `EffectiveState` | `src/Ryzhuk.Assistant.Core/Policy/PermissionCatalog.cs:77-102` | progetto | unica fonte di "applicato sì/no" | nessuna logica doppia | nessuno |
| R2 | forma del nodo grafo | `src/Ryzhuk.Assistant.Core/Graph/GraphService.cs:183-195` | progetto | cambiare solo `Status`/`Label` | — | test del grafo esistenti |
| R3 | payload sync | `src/Ryzhuk.Assistant.Core/RyzhukOs/PermissionSyncService.cs:185-193` | progetto | `"off"` per i nomi del marcatore | — | test di sync che si aspettano `"on"` |

## Decisione
- **Si riusa:** R1-R3 (codice del progetto).
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** R1-R3, i test elencati, spec §4.3.
