# PERMREAL1D2: revisione di sicurezza (solo la risoluzione, revisore-sicurezza)

Verdict: APPROVE
Head: abc29be

Oggetto: la copia lineare di PERMREAL1D su origin/task/BATCH1128C (33943da..f2cb170), poi 18c0877 e abc29be. La revisione 1 (APPROVE su 5efe5c9) resta valida per il resto.

## 1. Conflitti del cherry-pick
- Ho confrontato il diff -U0 9908750..fa293e3 con il diff -U0 33943da..f2cb170, senza le righe index/@@. Ci sono solo due differenze.
  - Una riga vuota in più in MemoryService.cs, tolta da 18c0877 (solo una cancellazione).
  - Il costruttore di ChatRig (tests/Ryzhuk.Assistant.Tests/Chat/ChatTestSupport.cs:274) tiene sia memoryClient (usato a :286 per l'invoker di memoria, come nella base) sia permissions (passato a :290, con TestPermissionChecks.Allow come default).
- List ha la firma di D, e il seam FEATM1A LastConflictCheck (MemoryService.cs:85, internal) è intatto. Nessuna logica di D persa o cambiata.

## 2. Commit abc29be
- StartConflictCheck (MemoryService.cs:264-276): passa prima per «solo proprietario» e poi per MemoryReadGate.Check (origine del salvataggio, action memory.conflict_read, correlation generata, nessun input). Se il controllo nega, non parte nessuna lettura dei vicini e nessuna chiamata al modello.
- Fallisce chiuso: un'eccezione nel controllo viene catturata in MemoryReadGate.Check, la verifica non parte e il salvataggio resta valido.
- I tre chiamanti (Create:255, RecordConfirmedProposal:914, LearnFromOwnerMessage:1020) passano tutti da qui; _conflicts.CheckAsync ha un solo chiamante (:276).
- Test: il Theory A_saved_memory_starts_the_background_conflict_check_only_when_memory_read_is_on controlla LastConflictCheck null/non null e conta gli audit filtrati per action.
- RestProposal (:506-519): Deny, poi DenyRead, poi ListRestCandidates. È nelle righe Reads, quindi coperto dal Theory «spento = negato, nessun Sentinel, audit senza testo». L'unica route (WorkingMemoryEndpoints.cs:102) passa dal servizio.
- UsageSince e ListRestCandidates sono classificati come letture dello store. UsageSince ha un solo uso (ReadAllUsageBestEffort, :527), raggiunto solo da BuildPromptBlockWithIdsAsync dopo PromptReadAllowed.
- MemoryConflictDetector.cs è nell'elenco chiuso con una motivazione verificata. Le sue letture sono SearchText dei candidati e gli embedding; i record contengono solo id, verdetto chiuso e nome del modello. Il testo va solo al modello locale (:150, IsLocalEndpoint).
- ListConflictVerdicts (internal) non ha chiamanti in src/.

## 3. Nient'altro scivola fuori nella nuova base
- I file di src/ che citano MemoryStore sono gli stessi della revisione 1, più MemoryConflictDetector.cs.
- I metodi pubblici nuovi di MemoryService si riducono a RestProposal, che è coperto.
- Gli audit di rifiuto vengono da PermissionCheck (regex su action e correlation) e non contengono testo né id di memoria.

## Rilievi
Nessuno nuovo. Restano aperti, invariati e non bloccanti, i rilievi M1 (le scritture restituiscono il testo con memory_read spento) e L1 (forme che la regola a scansione non vede) della revisione 1: da portare in PERMREAL1E o in un follow-up.
