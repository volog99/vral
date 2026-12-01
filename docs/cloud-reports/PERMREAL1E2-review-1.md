# PERMREAL1E2 - revisione di sicurezza 1 (revisore-sicurezza, sola lettura)

Head: 7abddf8
Verdict: REQUEST_CHANGES

Intervallo: diff 379b051..7abddf8 su src e tests (fe03b16 test rossi, 059f783 codice, 7abddf8 rapporto). Gate non eseguito dal revisore (sola lettura); evidenze = tracce file:riga.

## Rilievi bloccanti

### M1 (medio) - `RestoreSnapshot` ri-archivia una voce con `memory_delete` spento
- `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:602-622`: `RestoreSnapshot` chiede solo `Deny` (proprietario) e `DenyWrite` (:611), poi `_store.RestoreSnapshot` (:622).
- `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:656-658`: la copia "annulla" fotografa la voce corrente in qualunque stato (`ReadItemAnyState` :1076-1083, la `Select` include `state`), quindi anche archiviata; :672 e :684: il ripristino scrive `state = COALESCE($state, ’active’)` preso dalla copia.
- Scenario: (1) `memory_delete` acceso, il proprietario dimentica X -> copia S1 (attiva), X archiviata. (2) Ripristina S1 (endpoint `WorkingMemoryEndpoints.cs:201`): nasce la copia annulla U1 con X archiviata, X torna attiva. (3) Il proprietario spegne `memory_delete`. (4) Ripristino di U1 con `memory_write` acceso (manual/supervised/sandbox): X torna archiviata, cioè "dimenticata", senza alcun `permission.denied` per `memory_delete`. Viola §4.2 riga `memory_delete` ("nessun archivio se negato") e il paragrafo "Copertura completa"; il rapporto impl dice "No other caller (proved by the IL rule)", ma la regola IL consente `MemoryService` per intero e non vede i percorsi interni al servizio.
- Fix: in `MemoryService.RestoreSnapshot` chiedere anche `DenyDelete` (dopo `DenyWrite`, entrambi restano) quando la copia porta lo stato archiviato e la voce corrente no (la copia è immutabile salvo `consumed_at`: leggerla prima, oppure far rifiutare allo store il ripristino senza scrivere); se il proprietario vuole che "l’annulla passa" (D5) valga anche qui, dichiararlo nella spec e nell’audit. Test: archivia -> ripristina -> delete off -> ripristino della copia annulla = Denied, X attiva, nessuna copia nuova, audit `memory_delete`; con delete on invariato.

### M2 (medio) - la regola IL non scansiona `Ryzhuk.Assistant.Host` (criterio 4 del brief)
- `tests/Ryzhuk.Assistant.Tests/Architecture/MemoryStoreIlRuleTests.cs:43-46`: gli assembly oltre Core/Api vengono da `GetReferencedAssemblies()` dell’assembly di test, che elenca solo gli assembly di cui il compilatore ha emesso un AssemblyRef (tipi realmente usati). `tests/Ryzhuk.Assistant.Tests/Ryzhuk.Assistant.Tests.csproj:31-34` dichiara che i test non usano alcun tipo di Host (tipi tutti `internal`, Host non ha `InternalsVisibleTo`): Host non viene mai caricato. Il commento di :42 ("every other Ryzhuk.* assembly the test project references") e il brief ("altri di src/ referenziati dal progetto di test") non sono soddisfatti; l’asserzione :143 (almeno 3 assembly) non se ne accorge. Anche `Ryzhuk.Assistant.Tray` (raggiunge Core tramite Tray.Core) resta fuori.
- Scenario: un comando CLI in `src/Ryzhuk.Assistant.Host/Program.cs` (dove già vivono `token`/`infra` e `new AssistantDataPaths()`) che usa lo store tramite alias (`var t = store; t.TryArchive(...)`): dimentica senza `memory_delete`; la regex non segue l’alias (R1 di PERMREAL1E-review-2) e la regola IL non guarda Host, quindi entrambe verdi.
- Fix: ricavare l’elenco atteso da `src/*/*.csproj` (o caricare esplicitamente `Ryzhuk.Assistant.Host` dalla cartella di output, già copiato dal ProjectReference) e asserire che l’insieme scansionato coincide con l’elenco (Tray solo con motivazione scritta o caricato su Windows), così un progetto mancante o nuovo fa fallire.

## Rilievi non bloccanti

- L1 (basso) - chiamate legate a runtime: `dynamic s = store; s.TryArchive(...)` produce solo un CallSite con il nome come stringa (nessun token call/callvirt); un `Expression<Action<MemoryStore>>` produce `ldtoken` del metodo (operando InlineTok, assente da `MethodReferences` :40). La regola IL resta verde. Fix: segnalare ogni riferimento al TIPO `MemoryStore` fuori dai tipi consentiti (ldtoken di metodo o tipo, argomento generico come `GetRequiredService<MemoryStore>`, campo/parametro/locale di tipo `MemoryStore`).
- L2 (basso) - elenco consentito per nome stringa (:122, :134): un tipo dichiarato `Ryzhuk.Assistant.Core.Memory.MemoryService` in un altro assembly scansionato che non usa il servizio vero (Tray.Core, PrivilegedBroker: nessun CS0436) riceve `*`. Fix: confrontare l’identità del `Type` (dizionario indicizzato per `Type`).
- L3 (basso) - il criterio 1 nomina l’endpoint DELETE `/working-memory/{id}`: esiste solo il test di servizio. Oggi è una delega di una riga (`WorkingMemoryEndpoints.cs:177`, `MemoriesEndpoints.cs:128`); aggiungere un caso HTTP (403/negato, nessun archivio) per DELETE `/working-memory/{id}` e POST `/memories/{id}/archive`.
- Processo: `docs/cloud-reports/PERMREAL1E2-impl.md` non riporta le righe del gate (Passed/Failed, PREPR OK) richieste dal brief.

## Verificato e corretto
- `Archive`/`ArchiveConfirmed`: `Deny` proprietario -> `DenyDelete` (G2, inScope true per D7) -> solo dopo lock, id copia e `TryArchive` (MemoryService.cs:428-445, :473-496); `ArchiveConfirmed` ricontrolla passando da `Archive` (:496); nessun controllo `memory_write` sostituito (Archive non ne aveva).
- Ordine in `ArchiveConfirmed` (rifiuto prima dell’errore di conferma): accettabile, solo proprietario, nessun id nel rifiuto.
- Fail closed: eccezione del controllo -> negato (MemoryDeleteGate.cs:24-34, test `Throwing_check_denies_and_archives_nothing`); registro di audit rotto -> resta negato (test).
- Audit `permission.denied` senza testo né id (sentinella, NUL, CRLF nei test); filtri per azione e capability, nessun conteggio grezzo.
- Tabella modalità: manual/supervised/sandbox consentono; locked/safe_mode/paused/emergency_stop negano (test con motore reale e catalogo di default).
- Frase "spento" fissata con letterale nel test.
- Marcatore: `memory_delete` tolto; l’unico a chiedere `memory_delete` è `MemoryDeleteGate` (CapabilityGateway usa la propria policy): nessun altro percorso si apre.
- Chiamanti dello store per l’archivio: solo `MemoryService.Archive`; RetentionCenter marca solo dormienti (motivato); igiene solo `List`; nessun altro SQL su `memory_items`.
- Regola IL: decodifica opcode corretta (switch, prefisso 0xFE, ShortInlineR 4 byte), call/callvirt/newobj/ldftn/ldvirtftn, contesto generico, tipi generati attribuiti al tipo esterno, elenco consentito minimo con controllo stale, metodo non classificato = rosso.
- Namespace Planted: sicuro; la regola di produzione esclude l’intero assembly di test, non un namespace, quindi codice di produzione in un namespace omonimo viene scansionato.
- Test modificati: solo `memory_delete` -> `git_commit` (ancora marcato) e classificazione condivisa; la regola di classificazione ora include anche i metodi `internal` (più forte). Nessun indebolimento.

## Classi nuove per RECURRING-FINDINGS
- Ripristino generico che ricrea l’effetto di un’operazione con permesso proprio (copia annulla con stato archiviato ripristinata sotto `memory_write`).
- Regola sull’IL che scopre gli assembly con `GetReferencedAssemblies()`: il compilatore omette i progetti di cui non usa tipi.
