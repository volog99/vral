# PERMREAL1C — revisione di sicurezza 1 (revisore-sicurezza, sola lettura)

Verdict: APPROVE
Head: 0e650d7

Diff esaminato: d433e90..0e650d7 su src e tests (merge 5680df8 escluso).
Riformattazione di MissionRunner: confermata solo indentazione (versioni a/b con spazi iniziali tolti differiscono solo nelle 26 righe
del costruttore e dei due controlli repo_read; nessuna graffa aggiunta o tolta). Nessun altro file ha differenze di soli spazi.

## Bloccanti
Nessuno.

## Non bloccanti (correttezza, nessun aggiramento del permesso)

### B1 (bassa) — Annullamento del proprietario trasformato in pausa, richiesta pendente non consumata
- `src/Ryzhuk.Assistant.Core/Missions/MissionRunner.cs:188-191` (controllo per turno) e `:271` (`PauseForRepoRead` = `ApplyStop` diretto),
  confrontare con `PauseForEmergencyStop` `:256-264` che consuma la richiesta pendente e fa vincere l'annullamento (SECFIX1).
- Scenario: missione in esecuzione, il proprietario chiama cancel (`MissionService.cs:324-327` registra solo `RequestStop(Cancelled)`),
  repo_read e' spento. Al punto sicuro il controllo repo_read viene PRIMA di `TryConsume` (`:199`): la missione va in Paused (non
  Cancelled), il clone non viene rilasciato e la richiesta resta nel registro; dopo riaccensione e resume la vecchia richiesta scatta al
  primo turno (una vecchia "pausa" rimette in pausa subito). Sicurezza invariata (nessun turno parte), ma l'ordine del proprietario non vince.
- Correzione: in `PauseForRepoRead` consumare la richiesta come `PauseForEmergencyStop` (annullamento vince, pausa assorbita) piu' un test.

### B2 (bassa) — Motivo visibile perso o fuorviante
- `src/Ryzhuk.Assistant.Core/SelfImprovement/ExperimentMeasurer.cs:99-102`: `permission_denied` di `CreateAtCommitAsync` diventa
  `ExperimentMeasureReasons.CloneFailed`; il criterio §5 PERMREAL1C ("una misura ... motivo visibile") non ha test e il proprietario vede
  "clone fallito".
- `MissionRunner.cs:268-271` e `src/Ryzhuk.Assistant.Api/Endpoints/CodingAgentsEndpoints.cs:38-42` scartano `verdict.Reason` e mostrano
  sempre "permesso spento, riaccendilo": con assistente in pausa (`AssistantService.cs:942-943`), modalita' emergency_stop o regola del
  proprietario la missione si ferma con un'istruzione sbagliata (riaccendere un permesso gia' acceso non serve).
- Correzione: codice o motivo dedicato nella misura; testo che distingue "spento" da "negato dalla modalita'" (motivo del motore, testo fisso).

### B3 (bassa) — Test architetturale non copre l'operazione "mappa del repository"
- `tests/Ryzhuk.Assistant.Tests/Architecture/RepoReadSourceRuleTests.cs:13-26` copre solo il letterale "clone" e la chiamata InspectAsync.
  `RepositoryMapContextProvider.Build(root, goal)` (`src/Ryzhuk.Assistant.Core/Missions/MissionContextProvider.cs:97`) e' pubblico e senza
  controllo; un nuovo chiamante in src (o un nuovo `IMissionContextProvider`, previsto da RFC-024) leggerebbe un repository registrato
  con repo_read spento senza far diventare rosso il test (spec §7 "nuovo chiamante ... test architetturale rosso").
- Oggi non sfruttabile: nessun chiamante di Build in src e il controllo per turno (`MissionRunner.cs:189`) precede
  `BuildRepositoryContextAsync` (`:212`).
- Correzione: aggiungere la chiamata Build di `RepositoryMapContextProvider`/`IMissionContextProvider` alla regola, o rendere Build internal.

## Verificato e sano
Controllo prima di ogni attivita' su file system o processi in CreateAsync (`IsolatedCloneManager.cs:61-66`) e CreateAtCommitAsync
(`:292-296`; entrambi i letterali "clone" stanno dentro i metodi protetti); fail-closed su eccezione (RepoReadGate e PermissionCheck;
DeferredPermissionPolicy: errore di risoluzione, eccezione, nega; cablaggio DI provato dai test su host reale); ricontrollo per turno subito
dopo lo stop di emergenza e prima di ogni chiamata di tool con trascrizione chiusa; contesto vuoto se negato; GET /self-inspection 403 dopo
TryParseOrigin, nessun dato del repository; audit `permission.denied` con azione fissa, correlation filtrata da regex, nessun percorso
(testato); acceso in supervised invariato (testato); repo_read tolto dal marcatore con siti reali e test che falliscono senza controllo;
nessun altro chiamante del gate repo_read nel motore; modifiche ai test esistenti solo adattamenti di costruttore o elenco, nessuna
asserzione indebolita.
