# Riuso — EXPLAIN1 (spiegazione in italiano di una missione o approvazione)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only; nessuna istruzione copiata dalle pagine.

- **Data:** 2026-11-27 · **Autore:** subagente di ricerca · **Ambito:** task EXPLAIN1
- **Cosa la task costruisce:** route di sola lettura `GET /v1/assistant/explain/{kind}/{id}` (kind = mission | approval) che unisce record del registro di audit, span di traccia e record di approvazione in una spiegazione breve in italiano: cosa, chi ha approvato, quale regola di policy ha permesso, costo.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `AuditLedger.ReadAll/ReadRecent/ReadVerified` (`Audit/AuditLedger.cs:159,195,298`), `AuditRecord` | trovato: nessun filtro per id; si legge e si filtra su `action`/`detail` |
| Codice del progetto | `DecisionsEndpoints.cs` (unico lettore del ledger via API) | trovato: modello di route + guardia owner |
| Codice del progetto | `SpanStore.GetTree(traceId)`, `ListTraces`; `TracesEndpoints.cs` (`RequireOwner`) | trovato: albero di span con costo; attributi in allowlist, mai prompt o segreti |
| Codice del progetto | `ApprovalsService`, `MissionsEndpoints`, `OwnerRouteKit` (`Error`, `NotFound`, `Guard`) | trovato |
| Codice del progetto | `Summary/MorningSummaryRenderer.cs` (render italiano a righe) | trovato: schema da copiare |
| Librerie già nel progetto | `Directory.Packages.props` | nessuna nuova |
| Online | agent explainability provenance W3C PROV OpenTelemetry GenAI | vedi candidati |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Renderer italiano a StringBuilder, righe etichettate, importi | repo: `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryRenderer.cs` | progetto | copia lo stile: renderer statico puro, testabile | ~1 giorno | mai payload grezzo nel testo |
| R2 | Route owner di sola lettura con `RequireOwner` e 404 su id ignoto | repo: `Api/Endpoints/TracesEndpoints.cs`, `DecisionsEndpoints.cs`, `OwnerRouteKit.cs` | progetto | copia il pattern, registra in `AssistantApiHost.cs` | ~80 righe | solo `owner_command` |
| R3 | Costo per traccia aggregato dagli span | repo: `Core/Observability/SpanStore.cs` (:94-146) | progetto | riuso diretto (`TraceSummary.CostEur`) | ~50 righe | traccia mancante: scrivere «costo non disponibile» |
| R4 | W3C PROV / PROV-AGENT: modello entità-attività-agente per collegare azione, agente e dati | https://arxiv.org/pdf/2508.02866 | preprint | solo idea: struttura (azione, attore, evidenza) | schema | nessun codice da copiare |
| R5 | OpenTelemetry GenAI descrive il percorso ma non le ragioni; spiegare collegando l'azione a evidenze (regola, approvazione), senza ricostruire il ragionamento | https://arxiv.org/pdf/2603.21692 ; https://arxiv.org/pdf/2608.18398 | preprint | solo idea: spiegare con fatti verificabili | evita testo inventato | non affermare il «perché» se manca il record |

## Decisione
- **Si riusa:** R1-R3 (nessun codice esterno). Servizio in Core che legge `AuditLedger.ReadVerified` (filtra le voci della missione/approvazione), `ApprovalsService` per il record e `SpanStore` per costo e tempi; renderer puro in italiano con sezioni Cosa / Chi ha approvato / Regola che ha permesso / Costo; campo mancante = «non risulta». R4-R5: ogni frase cita un fatto presente nei record; se il registro non è verificabile lo si dichiara. Nessun payload o segreto esposto; kind sconosciuto = 400, id ignoto = 404.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs` (:159-300), `AuditRecord.cs`; `src/Ryzhuk.Assistant.Api/Endpoints/DecisionsEndpoints.cs`, `TracesEndpoints.cs`, `OwnerRouteKit.cs`, `MissionsEndpoints.cs`, `ApprovalsEndpoints.cs`; `src/Ryzhuk.Assistant.Core/Approvals/ApprovalsService.cs`; `src/Ryzhuk.Assistant.Core/Observability/SpanStore.cs`; `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryRenderer.cs`, `MorningSummaryService.cs`; `src/Ryzhuk.Assistant.Api/AssistantApiHost.cs` (registrazione route); test: `tests/Ryzhuk.Assistant.Tests/Summary/MorningSummaryServiceTests.cs`, `Summary/MorningSummaryEndpointsTests.cs`, `Decisions/DecisionsEndpointsTests.cs`.
