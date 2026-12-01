# Riuso — FEATR3 (rimpianto dell'instradamento)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only; nessuna istruzione copiata dalle pagine.

- **Data:** 2026-11-28 · **Autore:** coordinatore della task · **Ambito:** task FEATR3 (ricerca R3 in `docs/research/2026-11-27-funzioni-avanzate.md`)
- **Cosa la task costruisce:** un segnale «risposta rifatta» per turno di chat (id del turno, motivo chiuso del router, booleano) e un aggregato settimanale per motivo nel blocco `routing` di `GET /v1/assistant/summary/week`, più una frase italiana in `text_it`.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `ChatTurnTrace.RouteReason`, `ChatService.TurnIdOf` (FEATS4) | trovato: motivo chiuso e id del turno già calcolati per turno |
| Codice del progetto | `RouteReasons.All`, `SpanAttributes.Sanitize` | trovato: insieme chiuso di etichette, riuso per validare il motivo salvato |
| Codice del progetto | `ConversationStore` (SQLite, `SqliteConnectionFactory`, `CREATE TABLE IF NOT EXISTS`) | trovato: modello per la nuova tabella nello stesso database |
| Codice del progetto | `ChatService.RunApprovedStrongAnswerAsync`, `ChatReply.ApprovalId` | trovato: la salita al modello forte approvata ha l'id dell'approvazione del turno |
| Codice del progetto | `WeeklySummaryService`, `WeeklySummaryEndpoints.ToJson` (WEEKLY1) | trovato: rotta esistente, nessuna rotta nuova (nessuna riga TrustRouteTable) |
| Online | "LLM router regret implicit feedback user correction rephrase" | idee (cascate e feedback implicito), nessun codice da copiare |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| C1 | Motivo e id del turno di FEATS4 | repo `Core/Chat/ChatTurnTrace.cs`, `ChatService.cs` | progetto | riuso diretto | nessun nuovo calcolo | tracing spento = nessun id, nessun dato |
| C2 | Schema SQLite e apertura connessione | repo `Core/Chat/ConversationStore.cs` | progetto | copia dello schema | ~1 ora | nessuno |
| C3 | Blocco JSON con null espliciti e frase italiana | repo `Api/Endpoints/WeeklySummaryEndpoints.cs`, `Core/Summary/WeeklySummaryRenderer.cs` | progetto | estensione | forma già testata | non cambiare i campi esistenti |
| C4 | Feedback implicito rumoroso: solo tendenza | https://web.stanford.edu/~shuhuiq/blog/review-routing-cascades.html | articolo | solo idea | conferma il disegno | nessuno |

## Decisione
- **Si riusa:** C1, C2, C3; C4 come conferma del «solo tendenza».
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** i file di C1-C3 e i test vicini (`tests/Ryzhuk.Assistant.Tests/Chat/ChatModelRoutingTests.cs`, `Summary/WeeklySummaryEndpointsTests.cs`).
