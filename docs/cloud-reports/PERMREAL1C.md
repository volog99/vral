# PERMREAL1C — rapporto
Ora il permesso "Leggere i repository" funziona davvero: se lo spegni, l'assistente non copia più un repository.
Una missione già in corso su un repository si ferma prima del passo successivo e ti dice perché.
Anche il resoconto "auto-ispezione" del codice dell'assistente viene rifiutato se il permesso è spento.
Con il permesso acceso (com'è oggi) non cambia nulla.
La revisione di sicurezza ha approvato due volte; restano due piccoli miglioramenti da fare più avanti.

- Branch `task/PERMREAL1C` da `task/BATCH1128A` (ricostruito per cherry-pick dopo lo stop per limite d'uso; contenuto invariato).
- Commit: 69318ab riuso, 4f5df52 `test:` (rossi per asserzione), de6a371 codice, f7891dc rapporto implementatore (`PERMREAL1C-impl.md`), 33e15d7 correzioni revisione (B1-B3).
- Siti: `IsolatedCloneManager.CreateAsync/CreateAtCommitAsync` (prima di ogni file o git; nuovo `permission_denied`), contesto missione vuoto, `MissionRunner` ricontrollo per turno (dopo emergency stop) e prima di ogni tool, GET `/self-inspection` 403; misura esperimenti `permission_denied`; `repo_read` tolto dal marcatore.
- Nuovi: `Policy/RepoReadGate.cs`, `Policy/DeferredPermissionPolicy.cs` (rompe il ciclo DI AssistantService → MissionService → MissionRunner → IPermissionCheck).
- Comportamento cambiato: GET `/self-inspection` richiede gli header di origine (`TryParseOrigin`, come gli altri endpoint); senza → 400. Il pannello non lo chiama.
- Dimensione: ~726 righe src+test senza spazi (oltre il tetto 400); in più 97 righe di sola indentazione in `MissionRunner.ExecuteToolCallAsync` imposta dal controllo `dotnet format` (verificato dal revisore).
- `revisore-sicurezza`: giro 1 APPROVE con B1-B3 bassi (`PERMREAL1C-review-1.md`); correzioni 33e15d7; giro 2 APPROVE Head 33e15d7 (`PERMREAL1C-review-2.md`).
- Aperti (bassi): B3 parziale — la regola architetturale sul `Build` del contesto si basa sui nomi degli argomenti (meglio rendere `Build` internal); N1 — il testo "permesso spento" si sceglie confrontando la frase del motore senza un test che la fissi.
- Gate completo su 33e15d7: BUILD PASS 0 errori 0 warning; TEST PASS Passed 14208, Failed 0, Skipped 122; SBOM PASS.
- Classi per RECURRING-FINDINGS: regola architetturale basata sui nomi degli argomenti; testo per il proprietario scelto confrontando una stringa del motore senza test.
