# Riuso — PERMREAL1D (permesso `memory_read` applicato davvero)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. La parte web è nella ricerca della spec (`docs/process/riuso/PERMREAL1S.md`: OWASP Authorization "controllo a ogni richiesta", LLM06 mediazione completa); qui solo le query della slice.

- **Data:** 2026-11-28 · **Autore:** coordinatore · **Ambito:** PERMREAL1D, spec `docs/superpowers/specs/2026-11-27-permessi-reali-design.md` §4.2 riga `memory_read`, §5
- **Cosa la task costruisce:** controllo `memory_read` in ogni metodo pubblico di lettura di `MemoryService` e nei blocchi di memoria del prompt; lettori diretti di `MemoryStore` fuori dal servizio coperti o motivati.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `IPermissionCheck`, `RepoReadGate`, `DeferredPermissionPolicy` (PERMREAL1B/1C), `MemoryService.Deny`, metodi pubblici di lettura di `MemoryService`, `ChatService` `BuildPromptBlockWithIdsAsync` | trovato: si riusa |
| Lettori diretti dello store | `MemoryHygieneEndpoints`, `ChatTurnExplainer`, `ExplanationService`, `RetentionCenter`, `MemoryRanker` | da coprire o motivare nel test architetturale |
| Test esistenti | `RepoReadSourceRuleTests`, `ProcessStartSourceRuleTests`, `TestPermissionChecks` | modello e helper |
| Librerie | `Directory.Packages.props` | nessuna necessaria |
| Online | coperto dalla spec | — |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | `RepoReadGate` (un controllo, fail closed, testi italiani dal verdetto) | `src/Ryzhuk.Assistant.Core/Policy/RepoReadGate.cs` | progetto | stessa forma per `memory_read` | — | — |
| R2 | `MemoryService.Deny` (audit del rifiuto "solo proprietario") | `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs` | progetto | il nuovo controllo si mette accanto, stesso tipo di risultato negato | — | ordine dei controlli |
| R3 | `RepoReadSourceRuleTests` | `tests/Ryzhuk.Assistant.Tests/Architecture/` | progetto | test chiamanti di `MemoryStore` letture | — | regola basata sui nomi (lezione PERMREAL1C) |

## Decisione
- **Si riusa:** R1-R3.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** R1-R3, spec §4.2 riga `memory_read`.
