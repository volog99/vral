# PERMREAL1E2 — rapporto (consegnato come copia lineare PERMREAL1E3 = E + E2)
Ora anche il permesso "Cancellare dalla memoria" funziona davvero: se lo spegni, l'assistente non archivia più nulla.
Neppure il tasto "annulla" può rimettere in archivio un ricordo quando il permesso è spento.
Un nuovo controllo automatico legge il programma compilato e segnala chiunque tocchi la memoria senza passare dai controlli.
Con il permesso acceso (com'è oggi) non cambia nulla.
La revisione di sicurezza ha chiesto due correzioni importanti, fatte e approvate; resta un punto vecchio da sistemare a parte.

- Branch `task/PERMREAL1E3` da `origin/task/BATCH1128D`: cherry-pick di tutta PERMREAL1E e PERMREAL1E2; tre conflitti in `MemoryService.cs` risolti tenendo `ReconcileConflicts(origin)` (FEATM1C2) prima dei ritorni con `Echo` (M1).
- c1f33d3: metodi nuovi della base classificati (`InsertedBefore`, `ContradictionPartners`, `ListOpenConflictIds` letture di soli id; `TryMarkConflict`, `TryClearConflict` scritture); il rilevatore dei conflitti può solo `InsertedBefore` in più.
- E2: `memory_delete` (G2) in `Archive`/`ArchiveConfirmed` e in `RestoreSnapshot` quando la copia ripristinata è archiviata; nuovo `Policy/MemoryDeleteGate.cs`; `memory_delete` tolto dal marcatore; test HTTP su DELETE `/working-memory/{id}` (403, niente archiviato).
- Regola IL `MemoryStoreIlRuleTests`: legge `call/callvirt/newobj/ldftn/ldvirtftn` di ogni assembly di `src/*/*.csproj` (insieme atteso dai file di progetto; Tray escluso perché net10.0-windows, con controllo sul sorgente), elenco consentito per assembly + tipo + metodo; forme piantate (alias, await, partial, lambda, iteratori, gruppi di metodi, sosia di tipo). Limite dichiarato: `dynamic` ed expression tree.
- Prove rosse: test e mutazioni citati in `PERMREAL1E2-impl.md` (es. ripristino archiviato `outcome Ok` prima della correzione; DELETE `200 ... "archived":true` con il controllo tolto).
- `revisore-sicurezza`: giro 1 REQUEST_CHANGES (M1 ripristino che riarchivia, M2 assembly Host non scansionato; L2, L3 bassi), giro 2 APPROVE Head 65fea0a (anche sulla risoluzione dei conflitti e su c1f33d3).
- Aperto, fuori slice (medio, già nella base): N1 `MarkConflicts` sposta due ricordi in conflitto dopo la lunga chiamata al modello senza ricontrollare `memory_write`, modalità ed emergency stop (spec §7) → task propria.
- Deroga dimensione E2: ~670 righe (~480 test, regola IL); la parte di produzione è piccola.
- Gate completo su 3e4c97c (codice = 65fea0a): BUILD PASS 0/0; TEST PASS Passed 14697, Failed 0, Skipped 122; SBOM PASS (test browser reali inclusi).
- Classi per RECURRING-FINDINGS: un ripristino generico ricrea l'effetto di un'azione protetta da un altro permesso; una regola IL che trova gli assembly con `GetReferencedAssemblies` salta i progetti non usati; scrittura in background dopo una lunga chiamata al modello autorizzata solo dal controllo iniziale.
