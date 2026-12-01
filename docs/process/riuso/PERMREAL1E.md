# Riuso — PERMREAL1E (permesso `memory_write` applicato davvero, avviso D6)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. La parte web è nella ricerca della spec (`docs/process/riuso/PERMREAL1S.md`); qui solo le query della slice.

- **Data:** 2026-11-28 · **Autore:** coordinatore · **Ambito:** PERMREAL1E, spec `docs/superpowers/specs/2026-11-27-permessi-reali-design.md` §4.2 riga `memory_write`, §5 riga PERMREAL1E, §6 D6
- **Cosa la task costruisce:** controllo `memory_write` in ogni scrittura di `MemoryService` e nei due sink che oggi scrivono diretti nello store (instradati nel servizio); avviso D6 una volta per conversazione; risposte di scrittura senza testo se `memory_read` è spento (M1 di PERMREAL1D). `memory_delete` e il test architetturale completo dello store vanno nella slice PERMREAL1E2 (divisione per restare vicino al tetto).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `MemoryReadGate`, `RepoReadGate` (PERMREAL1C/1D), `MemoryService` scritture, `ChatService.LearnFromOwnerMessage` + `WithLearningNotice` | trovato: si riusa; l'avviso D6 si aggiunge come l'avviso di apprendimento esistente |
| Sink diretti | `OwnerRequests/MemoryStoreRequestSink.cs`, `OpportunityExperiments/ExperimentAdapters.cs` `StoreExperimentLessonSink` | da instradare in un metodo di `MemoryService` |
| Test | `MemoryReadPermissionTests`, `MemoryReadSourceRuleTests` | modello |
| Librerie | `Directory.Packages.props` | nessuna necessaria |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | `MemoryReadGate` | `src/Ryzhuk.Assistant.Core/Policy/MemoryReadGate.cs` | progetto | stessa forma per `memory_write` | — | — |
| R2 | `WithLearningNotice` | `src/Ryzhuk.Assistant.Core/Chat/ChatService.cs` | progetto | canale dell'avviso D6 | nessun nuovo campo di risposta | testo dell'avviso passa da `SanitizeResult` |
| R3 | `MemoryReadSourceRuleTests` | `tests/Ryzhuk.Assistant.Tests/Architecture/` | progetto | regola sui chiamanti di scrittura dello store | — | lezione L1 di PERMREAL1D |

## Decisione
- **Si riusa:** R1-R3.
- **Dipendenze esterne nuove:** nessuna.
