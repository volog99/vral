# PERMREAL1E: revisione di sicurezza 2 (revisore-sicurezza, rilettura mirata)

Verdict: APPROVE
Head: 8fd700b

Ambito: `git diff e5de025 8fd700b -- src tests docs/cloud-reports/PERMREAL1E-impl.md` (5162afa, 8fd700b). Revisione in sola lettura. Test non rieseguiti dal revisore: ho portato in Python le nuove regex della regola (script in scratchpad `rule2.py`, fuori dal worktree) e verificato il resto per traccia file:riga.

## Esito dei rilievi della revisione 1
- **B1 risolto.** `Every_public_or_internal_store_method_is_classified_as_read_or_write` ora classifica i metodi pubblici e `internal`. `InsertConflictVerdict` e `Open` sono scritture, `ListConflictVerdicts` è una lettura (`MemoryWriteSourceRuleTests.cs:19-28`). La scansione avviene in due passi: i nomi con iniziale maiuscola che contengono uno store vengono condivisi tra i file (riga ~145). Ogni forma che avevo indicato ha la sua riga pianificata e la mia copia Python le rileva tutte: gruppo di metodi, `Lazy<>.Value` (anche `?.`), `Func<>()`, metodo che restituisce lo store, `[0]` su array e `List`, membro dichiarato in un altro file, `foreach` e parametri di lambda. `MemoryConflictDetector` è in elenco solo per `InsertConflictVerdict`, con motivo.
- **O1 risolto.** L'elenco è ora file -> metodi consentiti; una voce non più usata fa fallire il test; il motivo per RetentionCenter è stato corretto (RunAutomatic più l'eliminazione confermata).
- **O2 risolto.** La chiave è `off|` / `mode|` + conversationId (`ChatService.cs:1137`). La frase esatta D6 compare al massimo una volta per conversazione e non torna dopo uno spegni-riaccendi-spegni; l'avviso per modalità compare anche lui una volta. Al massimo 2 avvisi per conversazione, 2000 voci in tutto, raggiungibili solo da turni del proprietario: non c'è modo di inondare il proprietario o di azzerare l'avviso. Test: `Off_notice_still_shown_after_a_mode_notice`.
- **O3 risolto.** `Summarize_response_has_no_text_when_memory_read_off` usa una conversazione reale e verifica anche che il riassunto sia salvato davvero, quindi il test non è vuoto.
- **O4 risolto.** `ChatEndpointsTests.cs:334-337` ora confronta la risposta completa con le frasi del motivo scritte nel test.
- **O5 risolto.** Il rapporto cita le righe rosse ottenute per mutazione (6 fallimenti su 37), la riga `ERRORE:` e le righe del gate. Il test che fallisce nella fase fast (`RepositoryRoadmapFileTests`) è dichiarato come problema della base; non l'ho verificato e non tocca src.

## Non bloccante (opzionale, da portare in PERMREAL1E2)
### R1 (bassa) La regola regex non segue il dato attraverso le variabili locali
Verificato sulla copia Python delle regex attuali (righe 66-135); nessuna di queste forme fa fallire la regola:
- `var s = store; s.Insert(x);`
- `var s = deps.Store; s.Insert(x);` (Deps dichiarato in un altro file)
- `var s = h.Make(); s.Insert(x);`
- `(store).Insert(x)`
- `Store(1).Insert(x)` (metodo con argomenti)
- `(await t).Insert(x)` con `Task<MemoryStore> t`
- un campo privato di una classe `partial` usato da un secondo file: i nomi condivisi sono solo quelli con l'iniziale maiuscola.

Oggi nessun file di `src` usa queste forme: ho controllato tutti i file che dichiarano un `MemoryStore` (ChatTurnExplainer, ExplanationService, MemoryHygieneEndpoints, DependencyInjection) e nessuno chiama un metodo di scrittura. Scenario futuro: un nuovo componente fa `var m = _store; m.Insert(...)` con `memory_write` spento e la regola resta verde.

Correzione consigliata in PERMREAL1E2, dove è previsto il test completo dello store: cercare nell'IL degli assembly compilati le istruzioni `call`/`callvirt`/`ldftn` verso i metodi di `MemoryStore`, risolte con `Module.ResolveMethod`. Il controllo diventa esatto sul tipo e copre alias, partial, await e gruppi di metodi senza regex. In alternativa, un passo iterativo che consideri store ogni variabile assegnata da un nome che contiene già uno store.

Rischio dichiarato dall'implementatore: i nomi maiuscoli condivisi tra file possono dare falsi positivi (es. una proprietà `Store` di un altro tipo). In quel caso il test fallisce, cioè si va verso il rifiuto: accettabile.

## Controllato e sano
In src cambia solo `NoticeOnce`. Il resto dell'applicazione di `memory_write` è identico a e5de025, già approvato nel merito in review-1. Le righe pianificate controllano che a fallire sia proprio il file che chiama.

Nuova classe per RECURRING-FINDINGS: «una regola sorgente a regex non segue il dato (alias locali, partial, await); per un tipo protetto conviene scansionare l'IL o usare l'analisi semantica».
