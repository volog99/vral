# Riuso — FEATO3 (sentinelle di deriva nel punto del mattino)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only: URLs, licences, short descriptions in our words and the decision.

- **Data:** 2026-11-28 · **Autore:** coordinatore della sessione figlia · **Ambito:** task FEATO3 (voce O3 di `docs/research/2026-11-27-funzioni-avanzate.md`)
- **Cosa la task costruisce:** un aggregatore puro giornaliero sugli span (tasso di errore di esecutori e modelli, p95 della latenza delle risposte locali, token per risposta) che confronta l'ultimo giorno con la mediana dei 14 precedenti e, oltre soglie fisse, aggiunge una carta di tipo chiuso `drift` al punto del mattino.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `Observability/SpanStore.cs` (`ListFailedSince`, `ReadTrace`, schema `trace_spans`) | lettura SQL e insieme degli esiti "buoni" da riusare |
| Codice del progetto | `Observability/AssistantTelemetry.cs` (`SpanKinds`, `SpanAttributes`) | tipi `model_call`/`executor_call`, `gen_ai.system`, token, `ryzhuk.outcome` |
| Codice del progetto | `Chat/ChatModelInvoker.cs` (span `model_call` con `gen_ai.system=ollama`, esiti `ok`/`error`/`cancelled`; i colpi di cache non hanno `gen_ai.system`) | definizione di "risposta locale" |
| Codice del progetto | `Executors/ExecutionService.cs` (span `executor_call`, esito `completed` o codice di motivo) | definizione di errore dell'esecutore |
| Codice del progetto | `Summary/ActionCardSource.cs`, `CardFeedbackStore.cs` (FEATP1A/B) | modello delle carte, priorità, nascondi per tipo, nomi wire |
| Codice del progetto | `Retention/RetentionCenter.cs` (`trace_spans` tenuti `Events.Days`, predefinito 30) | 15 giorni di storia restano disponibili |
| Test del progetto | `tests/.../Summary/ActionCardSourceTests.cs` (`MutableClock`, store reali in cartella temporanea) | struttura dei test da copiare |
| Online | mediana come base robusta per anomalie; p95 per "nearest rank" | solo idee |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio stimato | Rischi |
|---|---|---|---|---|---|---|
| R1 | Carte, priorità e riscontro per tipo | `src/Ryzhuk.Assistant.Core/Summary/ActionCardSource.cs` | progetto | aggiungere `ActionCardType.Drift` (`drift`) e far entrare le carte nella stessa finestra (tetto 7, nascondi per tipo) | ~3 h | i test che elencano i tipi wire vanno estesi, non cambiati |
| R2 | Lettura degli span per data | `SpanStore.ListFailedSince` | progetto | un metodo gemello di sola lettura per tipo e data, con tetto di righe | ~1 h | non restituire mai testo: gli span contengono solo attributi ammessi |
| R3 | p95 "nearest rank" (indice `ceil(0,95·n)−1` sui valori ordinati) e mediana dei 14 valori giornalieri | https://en.wikipedia.org/wiki/Percentile#The_nearest-rank_method | CC BY-SA (solo idea) | solo idea, codice nostro in interi/double | ~1 h | con pochi campioni il p95 coincide col massimo: accettato |
| R4 | Base mobile con mediana per falsi allarmi bassi | https://sre.google/workbook/alerting-on-slos/ | solo idea | soglie doppie (×2 e +5 punti) come costanti | design | |

## Decisione
- **Si riusa:** R1, R2 (codice del progetto). R3, R4 solo come idea; nessun codice esterno.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `src/Ryzhuk.Assistant.Core/Observability/SpanStore.cs`, `src/Ryzhuk.Assistant.Core/Observability/AssistantTelemetry.cs`, `src/Ryzhuk.Assistant.Core/Summary/ActionCardSource.cs`, `src/Ryzhuk.Assistant.Core/DependencyInjection.cs`, `tests/Ryzhuk.Assistant.Tests/Summary/ActionCardSourceTests.cs`, `tests/Ryzhuk.Assistant.Tests/Summary/MorningSummaryEndpointsTests.cs`, `tests/Ryzhuk.Assistant.Tests/Summary/CardFeedbackStoreTests.cs`.
