# PERMREAL1N1 — revisione di sicurezza 1 (revisore-sicurezza)

Verdict: APPROVE
Head: e79de71

Diff esaminato: `git diff fb77fdd e79de71 -- src tests` (commit rosso `dc30eab`, poi il fix). Rilievo corretto: N1 di `docs/cloud-reports/PERMREAL1E2-review-2.md`.

## Rilievi bloccanti
Nessuno.

## Rilievi non bloccanti
Nessuno con uno scenario di attacco concreto sul codice attuale.

## Verifiche fatte (tracce file:riga)
- Posizione del ricontrollo: `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:312-325`. `MemoryWriteGate.Check(..., "memory.conflict_mark", ...)` (r. 316) sta dentro `lock (_stateChangeGate)`, prima dell'audit `memory.conflict_detected` (r. 321) e di `TryMarkConflict` (r. 325); fra il controllo e la scrittura non c'è nessun `await` (solo l'audit sincrono). Negato → `continue`: nessuno dei due ricordi cambia stato e non c'è nessun audit "applicato" (`conflict_detected` / `conflict_mark_skipped`).
- Fail closed: `src/Ryzhuk.Assistant.Core/Policy/MemoryWriteGate.cs:33-44` trasforma l'eccezione in un rifiuto; in ogni caso il `catch` esterno (MemoryService.cs:340) e quello in background (r. 285) impediscono che arrivi al chiamante. `PermissionCheck.cs:39-67`: un audit fallito lascia comunque il rifiuto.
- Modalità/stop: `AssistantService.CheckPermission` (AssistantService.cs:927-946) legge la modalità corrente e `_state == Paused` sotto `_lock`. G1 viene negato in locked, safe_mode, emergency_stop e paused (tabella della spec §4.1).
- Audit senza testo: `PermissionCheck.WriteDenied` (r. 69-89) scrive solo action/correlation/origin già validati; il test Toggle verifica che non ci sia il testo del ricordo ("ufficio").
- Deadlock: il nuovo annidamento è `_stateChangeGate` → `AssistantService._lock`. Il percorso inverso non esiste: AssistantService non dipende da MemoryService e i chiamanti esterni di Archive/RestoreArchived/Invalidate sono solo gli endpoint API (MemoriesEndpoints.cs:142, WorkingMemoryEndpoints.cs:165/177), che non tengono `_lock`.
- Altri percorsi di scrittura della funzione conflitti: `ReconcileConflicts`/`TryClearConflict` (MemoryService.cs:354-394) girano in background PRIMA dell'attesa sul modello (r. 279, prima di `await` a r. 282) e altrimenti in modo sincrono subito dopo i controlli di Archive/Restore/Invalidate: nessuna attesa lunga. `InsertConflictVerdict` (MemoryConflictDetector.cs:128-136) arriva dopo il modello ma è uno scrittore esente per scelta di progetto (`tests/.../Architecture/MemoryWriteSourceRuleTests.cs:34`), è solo in aggiunta e non cambia lo stato di nessun ricordo.
- Test non vacui: `GatedModel` (MemoryConflictRecheckTests.cs:39-50) si blocca dentro la chiamata al modello. Il cambio avviene dopo il controllo `memory_read` iniziale e prima della marcatura, e il codice precedente non aveva nessun controllo dopo `StartConflictCheck`, quindi avrebbe marcato i due ricordi (le righe rosse in `PERMREAL1N1-impl.md` lo confermano: "2 out of 2"). Ogni test di rifiuto controlla anche `permission.denied` con `action=memory.conflict_mark`, quindi il rifiuto viene proprio dal nuovo controllo e non da un altro percorso.
- Nessun cambio di comportamento quando è tutto consentito: `Marking_unchanged_when_allowed` usa il motore di produzione con le opzioni predefinite (entrambi i ricordi `in_conflict`, un solo `conflict_detected`, nessun rifiuto).

## Criteri della brief
1. Toggle spento → nessuna marcatura + `permission.denied memory_write`: `Toggle_off_between_verdict_and_marking_marks_nothing` — ok.
2. locked/safe_mode/paused/emergency_stop: Theory `Emergency_stop_between_verdict_and_marking_marks_nothing` — ok.
3. Controllo che lancia eccezione → nessuna marcatura, task non in errore: `Throwing_recheck_marks_nothing` — ok.
4. Tutto acceso → marcatura come prima: `Marking_unchanged_when_allowed` — ok (era verde già prima: è una guardia contro le regressioni).

## Checklist
- Opzioni di produzione predefinite: ok (`NewEngineRig`, `Marking_unchanged_when_allowed`).
- Nessun segreto/testo nei dati: ok (Toggle: `DoesNotContain("ufficio")`).
- Percorso di errore negato + audit: ok per i rifiuti. Audit fallito: n/a a questo punto, perché con il registro rotto anche l'audit `conflict_detected` fallisce prima della scrittura e quindi non si marca comunque; il comportamento "audit fallito → resta negato" è coperto in PermissionCheck.
- Cancellazione / due chiamanti concorrenti: n/a (in background con `CancellationToken.None`; controllo e scrittura stanno nello stesso lock, una coppia alla volta).
- Input strano: n/a (nessun parsing nuovo). Conteggi grezzi dell'audit: ok (sempre filtrati per azione). Rosso prima: ok (righe citate nel rapporto impl). Filtro vuoto / regole git: n/a.

## Note informative (non sono rilievi)
- Un verdetto `contraddice` negato resta in `memory_conflict_verdicts` e `ContradictionPartners` (MemoryStore.cs:1028) lo conta come partner in `ReconcileConflicts`. Lo stesso caso esiste già oggi (coppia saltata con `mark_skipped`, poi ripristinata) ed è coerente con il contratto documentato in MemoryService.cs:349-353. Quando il permesso torna acceso la contraddizione non viene rivalutata: è il comportamento atteso per un rifiuto (l'effetto si scarta, non si rimanda).
- Non ho rieseguito i test: il lock del gate era occupato da un'altra sessione (pid 5255, gate in corso proprio su questo worktree). La valutazione si basa sulle tracce qui sopra e sulle righe del gate in `PERMREAL1N1-impl.md`.

Classe nuova per RECURRING-FINDINGS: nessuna (N1 rientra nella classe esistente "ricontrollo subito prima dell'effetto dopo un'attesa lunga").
