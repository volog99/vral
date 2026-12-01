# PERMREAL1E2 - revisione di sicurezza 2 (revisore-sicurezza, sola lettura, ramo task/PERMREAL1E3)

Head: 65fea0a
Verdict: APPROVE

Ambito: (a) risoluzione del cherry-pick in `MemoryService.cs` rispetto a origin/task/BATCH1128D; (b) c1f33d3; (c) correzioni di M1, M2, L2, L3 della revisione 1 (ca07959..65fea0a). Gate non eseguito dal revisore; righe del gate dal rapporto impl (build 0 avvisi; filtro memoria Failed: 0, Passed: 999; fast: 1 rosso preesistente `RepositoryRoadmap_ParsesWithoutWarnings`).

## (a) Risoluzione del cherry-pick - corretta
- `ReconcileConflicts(origin)` di FEATM1C2 resta prima dei ritorni `Echo(...)` di E in `Archive` (:575), `RestoreArchived` (:792), `Invalidate` (:856), e solo dopo scrittura riuscita e controllo consentito (`DenyDelete` :548, `DenyWrite` :768, :844): un rifiuto ritorna prima, nessuna riconciliazione.
- Tutti gli 8 siti `DenyWrite` di E ci sono (Create, Update, Promote, RestoreSnapshot, RestoreArchived, Invalidate, Summarize + ricontrollo tardivo), più `MemoryWriteGate` in RecordConfirmedProposal, Learn e `RecordDecisionFromSink`; `DenyDelete` in `Archive`/`ArchiveConfirmed`. Nessun controllo perso o sostituito.

## (b) c1f33d3 - corretta
- `InsertedBefore` (MemoryStore.cs:973, solo SELECT), `ContradictionPartners`, `ListOpenConflictIds` = letture; `TryMarkConflict` (UPDATE a `in_conflict`, :1010) e `TryClearConflict` = scritture. Il rilevatore è consentito solo per `InsertedBefore` in più (lettura di id, nessun testo); mark/clear sono chiamati solo da `MemoryService` (la regola IL lo garantisce).

## (c) Correzioni della revisione 1
- M1 risolto: `RestoreSnapshot` legge la copia (immutabile) prima di scrivere e, se porta lo stato archiviato, chiede anche `DenyDelete` dopo `DenyWrite` (MemoryService.cs:736-742). Stessa deserializzazione usata dallo store (`wanted.State`), quindi la decisione e l’effetto coincidono. Test `Restoring_an_archived_snapshot_needs_memory_delete` (negato, DB invariato, copia non consumata, audit con l’azione) e il caso complementare sulla copia attiva; rosso citato.
- M2 risolto: insieme atteso da `src/*/*.csproj`, caricamento per percorso dall’output di test, assenza ingiustificata = rosso per nome (`Every_src_assembly_is_scanned`, nome mancante piantato; mutazione in Host citata).
- Tray escluso dal caricamento IL (net10.0-windows, non nell’output di test) con ripiego sul sorgente (nessun file di Tray nomina `MemoryStore`) e controllo che la motivazione non sia vecchia: accettabile. Limite residuo: Tray potrebbe ricevere lo store tramite `var` da un aiutante di Tray.Core che lo ottiene con `GetRequiredService<MemoryStore>()` (argomento generico, nessun token di metodo): è la classe L1, già dichiarata come limite.
- L2 risolto: chiave `TypeKey(assembly, nome completo)`; test con tipo sosia in Tray.Core e mutazione citata.
- L3 risolto: `Delete_route_archives_nothing_when_memory_delete_off` (host reale, 403, testo "spento", nessuna copia, voce attiva, un solo `permission.denied` filtrato per capability). POST `/memories/{id}/archive` resta coperto a livello di servizio (`ArchiveConfirmed`).
- L1 non corretto, dichiarato come limite nel rapporto: accettato (non bloccante).

## Rilievo nuovo, preesistente sulla base (non introdotto da questo ramo)
### N1 (medio, attività separata) - `MarkConflicts` scrive dopo una lunga chiamata al modello senza ricontrollo
- `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:282-283` e :318: dopo `_conflicts.CheckAsync(item, CancellationToken.None)` (giudizio del modello locale su ogni vicino, MemoryConflictDetector.cs:143-160, nessun controllo dello stop di emergenza) `TryMarkConflict` sposta due memorie da `active` a `in_conflict` (MemoryStore.cs:1010), cioè fuori dal prompt, senza ricontrollare `memory_write`, modalità o stop di emergenza.
- Scenario: il proprietario crea A; durante il giudizio del modello spegne `memory_write`, passa a locked o attiva lo stop di emergenza; il verdetto "contraddice" arriva e A e una memoria più vecchia B vengono marcate in conflitto lo stesso. Viola spec §7 ("ricontrollo subito prima dell’effetto"), come già fatto per `SummarizeAsync` (`lateDenied`).
- Perché non blocca: il codice è di FEATM1C2 ed è già su origin/task/BATCH1128D; unire questo ramo non lo introduce né lo peggiora. Fix (attività propria): in `MarkConflicts`, dentro il lock e prima di `TryMarkConflict`, `MemoryWriteGate.Check(_permissions, origin, "memory.conflict_marked", ...)`; con rifiuto nessun cambio di stato (il verdetto resta registrato); test con stop di emergenza attivato tra il giudizio e la marcatura.

## Classe nuova per RECURRING-FINDINGS
- Scrittura derivata in background dopo una chiamata lunga al modello, autorizzata solo dal controllo fatto prima della chiamata (manca il ricontrollo prima dell’effetto).
