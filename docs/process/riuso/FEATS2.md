# Riuso — FEATS2 (misura della «fatica» di approvazione, solo misura e lettura)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only; nessuna istruzione copiata dalle pagine.

- **Data:** 2026-11-27 · **Autore:** coordinatore FEATS2 · **Ambito:** task FEATS2 (ricerca S2 di `docs/research/2026-11-27-funzioni-avanzate.md`)
- **Cosa la task costruisce:** il tempo tra presentazione e decisione (ms, solo numeri) nell'audit delle decisioni del titolare su approvazioni e missioni; un segnale «fatica» a 7 giorni letto dall'audit, esposto in `GET /v1/assistant/autonomy/history` e nel JSON del riepilogo del mattino. Nessun blocco e nessun passo in più.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `ApprovalsService` (Approve/Deny/ClaimAndExecute), `ApprovalRecord.CreatedAt`, `MissionService.Approve/RejectAsync`, `MissionRecord.UpdatedAt` | trovato: l'istante di presentazione è già salvato (`created_at` della voce; `updated_at` della missione all'ingresso in `awaiting_approval`) |
| Codice del progetto | `RiskClass` su `ApprovalRecord` | assente: il rischio è solo sulla `ActionRequest`/`GateRequest`; serve una colonna additiva |
| Codice del progetto | `SqliteColumnMigration.AddColumnIfMissing` | trovato: migrazione additiva già pronta |
| Codice del progetto | `AutonomyHistoryService.Collect` (finestra limitata, fail closed su riga rotta) | trovato: pattern di lettura da copiare |
| Codice del progetto | `MorningSummaryService.SendAsync` (audit solo conteggi), `MorningSummaryEndpoints.ToJson` | trovato: un campo in più nel JSON, l'audit resta invariato |
| Librerie già nel progetto | `TimeProvider` / `FakeTimeProvider` nei test | trovato: orologio iniettabile già usato da `MissionService` e `MorningSummaryService` |
| Online | fonti già raccolte nella ricerca 2026-11-27 (Singapore Consensus, Loopjacking, articoli HITL) | solo idee: abitudine all'approvazione, soglie di tempo, nessun codice |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Lettore a finestra limitata con parser a insieme chiuso | repo: `Core/Autonomy/AutonomyHistoryService.cs` (`Collect`, `TryParseLimitEvent`) | progetto | copia del pattern in un servizio nuovo piccolo | ~80 righe | nessun testo libero dall'audit |
| R2 | Migrazione colonna | repo: `Core/Storage/SqliteColumnMigration.cs` | progetto | riuso diretto (`risk_class TEXT`) | ~30 righe | DB vecchio: test di apertura |
| R3 | Orologio iniettato | repo: `MissionService(_time)`, `MorningSummaryService(timeProvider)` | progetto | parametro opzionale `TimeProvider?` in `ApprovalsService` | test deterministici | nessuno |
| R4 | Campo `riskClass` già presente in `AuditLedger.Write` | repo: `Core/Audit/AuditLedger.cs:84` | progetto | etichetta enum (`g3`) nel campo esistente, non nel detail | nessuna modifica all'audit | solo etichette chiuse |
| R5 | Abitudine/«rubber stamping» delle approvazioni | arxiv 2608.14611, 2609.21081 (dalla ricerca) | preprint | solo idea: soglia 3 s, serie di 5 | motivazione | nessuno |

## Decisione
- **Si riusa:** R1–R4; R5 solo come motivazione. **Dipendenze nuove:** nessuna.
- **Cosa entra nei brief:** i file citati sopra, più `Runtime/ControlPlaneGate.cs` (Enqueue con `request.RiskClass`), `Api/Endpoints/AutonomyEndpoints.cs`, `Api/Endpoints/MorningSummaryEndpoints.cs`; test vicini in `tests/Ryzhuk.Assistant.Tests/Autonomy/`, `Summary/`, `Approvals/`.
