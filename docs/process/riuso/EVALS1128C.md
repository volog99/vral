# Riuso — EVALS1128C (domini eval per FEATO3, STAB8, STAB9)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore · **Ambito:** casi eval che EVALS1128/B avevano saltato perché mancava un dominio adatto.
- **Ramo:** sopra `task/EVALS1128B`, che a sua volta sta su `task/BATCH1128C` 7c492fc.

## Cercato
| Dove | Cosa | Esito |
|---|---|---|
| Harness | `tests/.../Evals/EvalTestDomains.cs` (`Create()` :33; domini memory, approval, injection) | schema di un dominio: `Category`, `RunAsync(EvalCase, ct)`, `Checks`, `EvalDomains.Fail`, campi `expect*` letti dalla produzione |
| FEATO3 | `Core/Observability/DriftSentinel.cs` (`DriftSentinel(SpanStore, TimeProvider)`, `Evaluate()`, costanti `BaseDays = 14`, `RatioThreshold = 2.0`, `ErrorPointsThreshold = 5.0`, `LocalSystem = "ollama"`) e `DriftSentinelTests` | dominio piccolo: un `SpanStore` temporaneo seminato per giorno e un clock fisso |
| STAB8 | `ExecutionService.PollApproval` e riuso delle approvazioni sul clock iniettato; rig di test `tests/.../Executors/ExecutorTestSupport.cs` (`ExecutorRig`, `serviceClock`) e `ExecutionServiceClockTests` | il rig si può riusare dal dominio |
| STAB9 | `docs/cloud-reports/STAB9.md`: la finestra `(since, now]` di `MorningSummaryService.CountDone` esclude le righe dopo `until`; correzione solo nei test | per un dominio servono i servizi del riepilogo: candidato più costoso |
| Online | nessuna ricerca: estensione di un harness interno | — |

## Decisione
- Priorità FEATO3, poi STAB8, poi STAB9, entro 400 righe; quello che non entra resta elencato con la stima. Dipendenze nuove: nessuna.
