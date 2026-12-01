# Riuso — FEATS4 («Perché?» per le risposte in chat)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only; nessuna istruzione copiata dalle pagine.

- **Data:** 2026-11-27 · **Autore:** coordinatore della task · **Ambito:** task FEATS4 (ricerca S4 in `docs/research/2026-11-27-funzioni-avanzate.md`)
- **Cosa la task costruisce:** lo span `chat_turn` registra solo id ed etichette chiuse (ricordi usati, modello, motivo del router); `ExplanationService` aggiunge il tipo `chat_turn` servito da `GET /v1/assistant/explain/chat_turn/{turnId}`.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `ExplanationService`, `ExplanationRenderer`, `ExplainEndpoints` (EXPLAIN1) | trovato: forma JSON, auth owner, 404 senza oracolo, `Cut` |
| Codice del progetto | `AssistantTelemetry`, `SpanAttributes` (allowlist + `Sanitize`), `SpanRecorder`, `SpanStore.GetTree` | trovato: span per turno di chat con trace nuova; allowlist chiusa |
| Codice del progetto | `ModelRouter`/`TaskRouter` (`Reason` = etichetta italiana letterale) | trovato: insieme chiuso di 12 etichette |
| Codice del progetto | `MemoryService.BuildPromptBlockAsync`, `MemoryItem.Area`, `MemoryAreas.All` | trovato: il blocco è testo, servono gli id; aree chiuse |
| Online | "AI answer provenance retrieved memory ids trace without prompt text" | idee, nessun codice |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Forma `Explanation`/`ExplanationStep`, `Cut`, route con auth e 404 | repo `src/Ryzhuk.Assistant.Core/Explain/*`, `Api/Endpoints/ExplainEndpoints.cs` | progetto | riuso diretto | ~1 giorno | non cambiare mission/approval |
| R2 | Allowlist span + sanitizzazione fail-closed | repo `Observability/AssistantTelemetry.cs` | progetto | estendere con 2 chiavi (lista id, motivo chiuso) | ~100 righe | mai testo libero |
| R3 | Trace id come id del turno (una trace per turno già oggi) + `SpanStore.GetTree` | repo `ChatService.cs:144`, `SpanStore.cs:69` | progetto | riuso diretto, nessuna tabella nuova | ~1 tabella | tracing spento = nessuna spiegazione (404) |
| R4 | "Answer receipt" separata dal raw trace: id e versioni, non il testo | https://dev.to/jackm-singularity/ai-output-provenance-for-saas-trace-answers-before-they-become-liability-1dc5 | articolo | solo idea | conferma il disegno | nessuno |
| R5 | Id dei ricordi per risposta, legati da un id di trace | https://www.twilio.com/en-us/blog/insights/ai-agent-audit-trail | articolo | solo idea | conferma | nessuno |
| R6 | Minimizzazione dati nella provenienza | https://arxiv.org/pdf/2609.25913 | preprint | solo idea | test di assenza testo | nessuno |

## Decisione
- **Si riusa:** R1, R2, R3; R4-R6 come conferma del disegno «solo id».
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** i file di R1-R3, `Chat/ModelRouter.cs`, `Chat/TaskRouter.cs`, `Memory/MemoryService.cs` (`BuildPromptBlockAsync` :938), `Memory/MemoryModels.cs` (`MemoryAreas`); test vicini di explain, telemetry e chat.
