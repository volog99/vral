# Riuso — AUDITANCHOR1 (ancora esterna del registro di audit)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only; nessuna istruzione copiata dalle pagine.

- **Data:** 2026-11-27 · **Autore:** subagente di ricerca · **Ambito:** task AUDITANCHOR1
- **Cosa la task costruisce:** cancellando insieme registro di audit (catena di hash append-only) e checkpoint, `Verify()` torna Ok con zero record (`AuditLedger.cs` ~:338). Si salva un'ancora esterna (ultimo seq + hash) in un archivio separato (trust store); registro mancante o più corto con ancora presente = non verificabile, chiusura sicura.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `AuditLedger.VerifyCore`, `WriteCheckpoint`, `ReadCheckpoint`, `AuditTailCheckpointPath` | trovato: il checkpoint firmato (seq+MAC) sta nella stessa `AuditDirectory` del registro, quindi sparisce con lui |
| Codice del progetto | `TrustStore.GetSetting/SetSetting` (tabella `settings` chiave/BLOB, SQLite) | trovato: archivio chiave-valore pronto, separato dalla cartella audit |
| Codice del progetto | `AuditReplicaStore`, `AuditReplicationService`, `VerifyReceipts` | trovato: replica con ricevute Ed25519; l'ancora locale non la sostituisce |
| Librerie già nel progetto | `Directory.Packages.props` | niente di nuovo necessario |
| Online | tamper-evident log truncation / signed tree head / witness; C2SP tlog cosignature | vedi candidati |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Checkpoint firmato + verifica coda già nel Verify | repo: `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs` (:43-160, :326-360, :720, :784) | progetto | estendere: stesso confronto anche contro l'ancora | ~1 giorno | ordine di scrittura e crash a metà: ancora indietro di 1 record è lecito, avanti no |
| R2 | Archivio separato: `TrustStore.SetSetting("audit_anchor", bytes)` | repo: `Security/Trust/TrustStore.cs` (:178-195), `TrustStore.Sql.cs` | progetto | riuso diretto | ~100 righe | trust store non disponibile (`trust_store_unavailable`): non blocca le scritture di audit; la verifica diventa non verificabile |
| R3 | Tamper-evident logging: il logger che solo firma non è rilevabile finché manca un riferimento esterno ai vecchi commit; viste incoerenti vanno rilevate | https://www.usenix.org/conference/usenixsecurity09/technical-sessions/presentation/efficient-data-structures-tamper-evident | paper | solo idea | modello di minaccia | l'albero non serve: basta la catena |
| R4 | Signed tree head: il client conserva un proprio record degli hash di testa passati per scoprire riscritture retroattive | https://certificate-transparency.org/log-proofs-work ; https://research.swtch.com/tlog | doc/blog | solo idea (equivale alla nostra ancora) | motivazione | nessuno |
| R5 | Witness: tiene un solo checkpoint per log, accetta il nuovo solo se estende il precedente (409 se la dimensione non coincide); cosignature/v1 | https://github.com/C2SP/C2SP/blob/main/tlog-cosignature.md ; https://pkg.go.dev/github.com/transparency-dev/witness | spec C2SP; licenza del codice witness da verificare | solo idea: regola «ancora mai indietro, mai sostituita da una più corta» | regola di test | un witness remoto è fuori scope |

## Decisione
- **Si riusa:** R1 e R2 (struttura interna); R3-R5 come regole. L'ancora è `{seq, hash}` dell'ultimo record, aggiornata a ogni append dopo la scrittura del record. In verifica: registro assente/vuoto/con seq massimo minore dell'ancora, o hash diverso al seq dell'ancora, = `Ok=false`, motivo «non verificabile» (chiusura sicura); registro più lungo dell'ancora = ok (ancora in ritardo dopo un crash); ancora assente al primo avvio = creata dal registro verificato (migrazione, con voce di audit). Test: cancellare registro e checkpoint con ancora presente; troncare il registro; ancora rimossa (documentare che l'ancora locale non difende da chi controlla anche il trust store: la replica remota resta la difesa).
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs` (:43-160, :292-440, :700-800), `src/Ryzhuk.Assistant.Core/Audit/AuditRecord.cs`; `src/Ryzhuk.Assistant.Core/Security/Trust/TrustStore.cs`, `TrustStore.Sql.cs`; `src/Ryzhuk.Assistant.Core/Storage/AssistantDataPaths.cs` (:116); test: `tests/Ryzhuk.Assistant.Tests/AuditLedgerTests.cs`, `AuditAssert.cs`, `Audit/AuditLedgerTailReadTests.cs`.
