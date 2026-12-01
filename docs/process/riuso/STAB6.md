# Riuso — STAB6 (errori in sottofondo senza traccia)

- **Data:** 2026-11-27 · **Autore:** coordinatore STAB6 · **Ambito:** task STAB6 (audit di stabilità 2026-11-27)
- **Cosa la task costruisce:** un contatore thread-safe dei buchi d'audit (scritture d'audit "best effort" fallite) e degli errori dei cicli di invio, più un controllo `background_errors` nel dottore della salute che li legge.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | grep `_lastEnqueueError`, `_enqueueFailures`, `RecordEnqueueFailure` | trovato: modello già usato in `AuditReplicationService` (Interlocked + volatile, solo nome del tipo) |
| Codice del progetto | grep `RunCheckAsync`, `HealthDoctorOptions` | trovato: contratto del dottore (timeout per controllo, catch-all → Unknown, testi italiani) |
| Codice del progetto | grep `SupervisedLoop`, `OnConsumeLoopError` | trovato: callback che salva `nome: TipoEccezione` |
| Librerie già nel progetto | `System.Threading.Interlocked`, `TimeProvider` (BCL) | bastano, nessuna libreria nuova |
| Online | contatori thread-safe .NET (Interlocked, Volatile) | solo conferma del modello BCL, nulla da copiare |

## Candidati
| # | Cosa | Fonte (URL o percorso) | Licenza | Uso proposto | Risparmio stimato | Rischi |
|---|---|---|---|---|---|---|
| R1 | contatore + ultimo errore per tipo | `src/Ryzhuk.Assistant.Core/Audit/AuditReplicationService.cs` (`RecordEnqueueFailure`) | progetto | stesso schema per `_lastSendError` / `_sendFailures` | ~1 ora | nessuno |
| R2 | campi di stato `EnqueueFailures` / `LastEnqueueError` | `src/Ryzhuk.Assistant.Contracts/RyzhukOsAdapterModels.cs` (`AuditReplicaStatusDto`) | progetto | aggiungere `SendFailures` / `LastSendError` accanto (lettore per i contatori dei servizi) | ~30 min | nessuno |
| R3 | struttura di un controllo del dottore | `src/Ryzhuk.Assistant.Core/Health/HealthDoctor.cs` (`CheckEmergencyStop`, `RunCheckAsync`) | progetto | nuovo controllo in un file partial | ~1 ora | merge con HEALTH2: una sola riga nella lista |
| R4 | test del dottore con fake | `tests/Ryzhuk.Assistant.Tests/HealthDoctorTests.cs` | progetto | stesso costruttore delle opzioni nei test | ~1 ora | nessuno |

## Decisione
- **Si riusa:** R1–R4 (codice del progetto). Niente codice esterno.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** i cinque punti che ingoiano errori, `RecordEnqueueFailure`, `AuditReplicaStatusDto`, `PermissionSyncStatusDto`, `HealthDoctor.RunCheckAsync`, `HealthDoctorOptions`, `HealthDoctorTests`.
