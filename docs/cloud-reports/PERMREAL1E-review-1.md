# PERMREAL1E: revisione di sicurezza 1 (revisore-sicurezza)

Verdict: REQUEST_CHANGES
Head: e5de025

Ambito: `git diff task/PERMREAL1D2 HEAD -- src tests` (db79f0d, 324f143, e5de025). Revisione in sola lettura; test non rieseguiti dal revisore (prove per traccia file:riga e con una copia Python della regex della regola sorgente, fuori dal worktree).

Sintesi: l'applicazione di `memory_write` nel codice è corretta (nessun aggiramento trovato nel codice attuale). Blocca solo il criterio 6: la regola sorgente non vede uno scrittore già presente fuori da `MemoryService` e alcune forme comuni. La correzione tocca solo il test.

## Bloccante

### B1 (media) La regola sorgente delle scritture non è chiusa: uno scrittore attuale non in elenco e forme di chiamata non rilevate
- `tests/Ryzhuk.Assistant.Tests/Architecture/MemoryWriteSourceRuleTests.cs:91`: la classificazione per reflection usa solo `BindingFlags.Public`. Il metodo `internal void InsertConflictVerdict` (`src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:956`, è un `Insert*`) e `internal SqliteConnection Open()` (`MemoryStore.cs:1416`, SQL libero) non sono classificati e non compaiono in `StoreWrites` (righe 15-19).
- Effetto oggi: `src/Ryzhuk.Assistant.Core/Memory/MemoryConflictDetector.cs:140` (`store.InsertConflictVerdict(record)`) scrive nello store fuori da `MemoryService`, non è nell'elenco chiuso (riga 33) e la regola resta verde. Il criterio 6 del brief («ogni chiamata a un metodo di scrittura di MemoryStore (Insert*, …) fuori da MemoryService e dall'elenco chiuso motivato fa fallire») non è rispettato. (Il dato scritto contiene solo id e verdetto e parte dopo una scrittura già controllata; però dopo la chiamata al modello non c'è un secondo controllo, spec §7.)
- Scenario di regressione: in futuro una classe di Core fa `_store.InsertConflictVerdict(...)` oppure `using var c = _store.Open(); … INSERT INTO memory_items …` con `memory_write` spento. La memoria cambia e la regola resta verde.
- Altre forme non rilevate (verificate sulla copia della regex, riga 51-66; script in scratchpad `rule.py`): gruppo di metodi `xs.ForEach(store.Insert)` (la riga 60 vuole sempre `(` dopo il nome); `Lazy<MemoryStore>` con `_s.Value.Insert(` (proprio la forma `Lazy<…>` che questa slice introduce nei sink); `Func<MemoryStore> f` con `f().Insert(`; un metodo che restituisce lo store, `Store().Insert(`; un elemento di raccolta, `stores[0].Insert(`; un membro di tipo MemoryStore dichiarato in un altro file, `deps.Store.Insert(` (il caso pianificato alla riga 112 funziona solo perché `Deps` sta nello stesso file).
- Correzione: classificare anche i metodi non pubblici (`Public | NonPublic`, esclusi i metodi del compilatore), aggiungere `InsertConflictVerdict` e `Open` alle scritture, mettere `MemoryConflictDetector.cs` nell'elenco con il motivo («verdetti derivati, solo id») oppure farlo passare dal servizio. Rilevare anche il nome di scrittura non seguito da `(` (gruppo di metodi) e `.Value.`/`()` dopo un nome di tipo `Lazy<MemoryStore>`/`Func<MemoryStore>`. Pianificare un test per ciascuna di queste forme. Se il rilevamento tra file resta fuori portata, dichiararlo e lasciarlo a PERMREAL1E2.

## Non bloccanti (opzionali)

### O1 (bassa) L'elenco consentito vale per file, non per metodo
`MemoryWriteSourceRuleTests.cs:33,73`: `RetentionCenter.cs` e `MemoryRanker.cs` sono esentati per intero. Se un domani in `RetentionCenter.cs` compare `_memory.Insert(...)` o `_memory.Update(...)`, la regola resta verde, anche se il motivo scritto copre solo `MarkSummariesDormantBefore` e `SaveEmbedding`. Correzione: elenco di coppie (file, metodi consentiti). Nota: `RetentionCenter.RunAutomatic` (riga ~544) marca come dormienti i riassunti in modo automatico, non come «azione confermata dal proprietario» come dice il commento della riga 31; va bene rimandarlo a PERMREAL1E2 (memory_delete), ma il motivo va corretto.

### O2 (bassa) D6: un rifiuto per modalità consuma l'unico avviso della conversazione
`src/Ryzhuk.Assistant.Core/Chat/ChatService.cs:206,1132-1136`: `NoticeOnce` segna la conversazione per qualunque motivo di rifiuto. Scenario: turno 1 in safe_mode o in pausa, l'avviso dice «…negata (…)»; il proprietario esce da safe_mode ma `memory_write` è spento; dal turno 2 l'apprendimento è fermo e la frase D6 «…è spento…» non compare mai. Il proprietario può credere che l'apprendimento sia ripreso. Correzione: chiave (conversationId, spento/altro) oppure segnare solo il caso "spento", con un test.

### O3 (bassa) M1 su SummarizeAsync senza test
`src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:1012` usa `Echo`, ma `Write_responses_have_no_text_when_memory_read_off` (riga 375 del test) chiama `SummarizeAsync` su una conversazione che non esiste (NotFound). Se `Echo` venisse tolto da qui, il riassunto del modello tornerebbe all'endpoint `/working-memory/summarize` con `memory_read` spento e nessun test fallirebbe. Il rapporto dell'implementatore dichiara questo caso coperto. Correzione: inviare prima un turno nella conversazione, poi asserire che il testo è vuoto.

### O4 (bassa) ChatEndpointsTests: l'uguaglianza esatta diventa un prefisso
`tests/Ryzhuk.Assistant.Tests/Chat/ChatEndpointsTests.cs:334`: il testo della risposta e l'inizio dell'avviso restano fissati, ma la coda (motivo, punto finale, eventuale contenuto in più come un avviso doppio) non è più controllata. È un indebolimento parziale. Correzione: confronto esatto con la frase attesa per SafeMode ed EmergencyStop, oppure una regex ancorata a `$`.

### O5 (processo) Prova del rosso
Il rapporto `docs/cloud-reports/PERMREAL1E-impl.md` non cita nessuna riga rossa, nessuna riga di esito della verifica e nessuna riga `ERRORE:`, e manca un commit `test:` dedicato. Per traccia ho verificato che ogni test dei criteri 1-5 fallirebbe togliendo il controllo: gli esiti `Denied` e i conteggi `permission.denied` filtrati, l'insieme D6, il controllo con lettura accesa in M1, il motore reale nei sink. La sostanza regge; la prova va però citata nel rapporto (checklist RECURRING-FINDINGS).

## Criteri
1 ok (`Every_public_write_leaves_db_unchanged_when_memory_write_off`, `Every_public_write_method_is_covered`) · 2 ok (`Sinks_write_nothing_when_memory_write_off`, motore e DI reali) · 3 ok (tre test D6) · 4 ok (`Writes_unchanged_when_on`, `Writes_follow_mode_table`) · 5 ok per gli 8 metodi del brief (SummarizeAsync vedi O3) · 6 NON ok (B1) · 7 ok.

## Controllato e sano
Ogni scrittura pubblica controlla `memory_write` dopo `Deny` e prima di qualunque accesso allo store, snapshot compresi; SummarizeAsync ricontrolla subito prima di `ReplaceSummary`, senza await in mezzo; Learn controlla prima di leggere le preferenze. Il controllo è chiuso in caso di eccezione e l'audit non contiene testo né caratteri CR/LF/NUL. I sink risolvono `MemoryService` in modo lazy dal provider radice (singleton, senza ciclo né scope); se non lo trovano non scrivono e non lanciano eccezioni. Il set D6 è protetto da lock, limitato a 2000 voci e raggiungibile solo da turni del proprietario, quindi non riempibile né azzerabile da un'origine non proprietario. Testi dei rifiuti fissi, mai testo del chiamante. Marcatore tolto con un test rosso in caso di regressione; con il permesso acceso nulla cambia in manual/supervised/sandbox.

Nuova classe per RECURRING-FINDINGS: «una regola sorgente classificata per reflection solo sui membri pubblici non vede gli scrittori `internal` dello stesso assembly; un elenco consentito per file esenta qualunque scrittura futura in quel file».
