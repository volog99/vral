# PERMREAL1E — rapporto
Ora il permesso "Scrivere in memoria" funziona davvero: se lo spegni, l'assistente non salva, non modifica e non impara più nulla.
In chat ti avvisa una sola volta per conversazione: «Non sto imparando da questa conversazione perché il permesso “Scrivere in memoria” è spento. Puoi riaccenderlo in Permessi.»
Anche le scritture automatiche (richieste registrate, lezioni degli esperimenti) passano dallo stesso controllo.
Se "Leggere la memoria" è spento, le risposte alle modifiche non mostrano più il testo ricordato.
Con i permessi accesi (com'è oggi) non cambia nulla. La revisione di sicurezza ha chiesto correzioni, fatte e approvate.

- Branch `task/PERMREAL1E` su `task/PERMREAL1D2` (ricostruito da quello su D vecchio per cherry-pick; un conflitto in `MemoryService.Create` risolto tenendo il controllo dei conflitti FEATM1A e l'eco M1).
- Commit: fa9acde riuso, db79f0d codice + test, 324f143 test chat + rapporto implementatore, e5de025 liste di guardia allineate alla base, 5162afa/8fd700b correzioni revisione.
- Siti: tutte le scritture di `MemoryService` (anche `SummarizeAsync` ricontrollato subito prima della scrittura, `RecordConfirmedProposal`, `LearnFromOwnerMessage`); sink `MemoryStoreRequestSink` e `StoreExperimentLessonSink` instradati nel servizio (risoluzione pigra, nessuna scrittura se manca); D6 in `ChatService` (una volta per causa e conversazione, insieme in memoria limitato a 2000); M1: risposte di scrittura solo id e stato con `memory_read` spento; `memory_write` tolto dal marcatore.
- Regola sorgente `MemoryWriteSourceRuleTests`: metodi pubblici e interni dello store (`Open`, `InsertConflictVerdict`), scansione su tutti i file, elenco consentito per metodo (`MemoryRanker.SaveEmbedding`, `MemoryConflictDetector.InsertConflictVerdict`, `RetentionCenter.MarkSummariesDormantBefore`).
- Prove rosse per mutazione (codice scritto prima dei test: ERRORE dichiarato dall'implementatore): Failed 18/24 al primo giro, Failed 6/37 sulle correzioni (`PERMREAL1E-impl.md`).
- Deroga dimensione: ~770 righe src+test (tetto 400), circa 520 di test; il nome esce dal marcatore con tutti i siti.
- `revisore-sicurezza`: giro 1 REQUEST_CHANGES (B1 medio: regola sorgente cieca a metodi interni e forme fra file; O1-O5 bassi), giro 2 APPROVE Head 8fd700b.
- Aperti (bassi): R1 la regola regex non segue gli alias locali (`var s = store; s.Insert`), proposta: scansione IL in PERMREAL1E2; un riavvio può ripetere l'avviso D6 una volta.
- Gate completo su ae00222 (codice = 8fd700b): BUILD PASS 0/0; TEST Passed 14571, Failed 1, Skipped 122; unico rosso `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings` ("truncated: phases[13].tasks"), della base (`docs/ROADMAP.json` non toccato).
- Classi per RECURRING-FINDINGS: regola sorgente per riflessione solo sui membri pubblici; elenco consentito per file intero; regola regex che non segue il flusso dei dati (alias, partial, await).
