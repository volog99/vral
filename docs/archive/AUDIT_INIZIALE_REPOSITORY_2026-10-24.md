# Audit iniziale del repository RyzhukAssistant

**Data:** 24 ottobre 2026  
**Ambito:** ispezione documentale e metadati GitHub disponibili durante questa sessione.  
**Branch di proposta:** `docs/intervista-70-audit-2026-10-24`  
**Stato:** audit iniziale, non audit completo del codice. Non sono stati eseguiti build, test locali o workflow CI in questa sessione.

## Evidenze consultate

- `README.md` sul branch predefinito: descrive soluzione .NET 10 Windows-first con progetti Contracts, Core, Host e Tests.
- `docs/PROGETTAZIONE_RYZHUKASSISTANT.md`: specifica di prodotto/architettura già estesa; dichiara che la specifica non certifica l'implementazione.
- `NEXT.md`: indica `docs/ROADMAP.json` come stato autorevole e riporta task ancora aperti.
- Branch e PR: individuate PR aperte con lavoro rilevante per sicurezza, validazione Windows, flusso commerciale e configurazione agenti.
- Ultimi commit osservati: il 24 ottobre 2026 sono entrati commit di integrazione per TASK-025 e TOKEN1/CLOUD2; il repository è in attività, quindi ogni modifica va coordinata con il lavoro concorrente.

## Stato tecnico: ciò che la documentazione dichiara

Il README descrive un'applicazione .NET 10 Windows-first e i progetti Contracts, Core, Host e Tests. Descrive anche script di avvio/arresto, pannello locale, Ollama, sincronizzazione Git tramite PR e diagnostica. Lo stesso README elenca capacità non abilitate per scelta, fra cui operazioni Windows privilegiate, merge automatico, modelli remoti, segreti e Screenpipe.

Queste sono dichiarazioni documentali, non una verifica indipendente del codice né una prova che ogni percorso funzioni nell'ambiente dell'utente.

## Elementi aperti e rischi documentati

1. **Validazione Windows da eseguire:** la PR #25 propone un workflow manuale per verificare la PR #22 su runner Windows (.NET 10, self-test e build/test), ma il testo della PR dice che il workflow non è stato ancora eseguito. Non considerare la validazione Windows conclusa finché non esistono risultati verdi.
2. **PR di sicurezza #22:** riguarda helper di merge/pubblicazione e richiede, secondo la sua descrizione, self-test pertinenti verdi su Windows prima del merge.
3. **PR commerciale #10 (WIP):** descrive gate mancanti sull'albero combinato, revisione mirata del pannello, un test smoke solo Windows e aggiornamenti documentali da completare. La descrizione segnala anche rischi residui; non trattare la funzione come pronta per uso commerciale autonomo.
4. **PR #9 / MCP e agenti:** la descrizione riporta test filtrati positivi, ma gate completo sull'albero combinato non eseguito e merge lasciato all'owner.
5. **NEXT.md e roadmap:** NEXT.md riporta task aperti e rinvia a `docs/ROADMAP.json` come fonte autorevole. Non ho trovato `ROADMAP.md` alla radice; non sostituire la roadmap JSON con una copia manuale concorrente.
6. **Coordinamento con Claude:** sono presenti branch di task e PR prodotte da Claude. Prima di intervenire su file coinvolti, verificare PR, branch e documenti di handoff; non fare merge o avviare workflow senza gate richiesti.
7. **Specifiche duplicate/canoniche:** README indica `07_RYZHUK_ASSISTANT_SPEC.md` in documentazione canonica pubblicata sul sito, mentre nel repository è presente `docs/PROGETTAZIONE_RYZHUKASSISTANT.md`. Occorre stabilire esplicitamente quale file è fonte canonica e come vengono sincronizzati, evitando divergenze.

## Limiti di questo audit

- Non è stato effettuato checkout del repository né eseguito il codice.
- Non sono stati eseguiti `dotnet restore`, `dotnet build`, `dotnet test`, test PowerShell, self-test di sicurezza o workflow GitHub Actions.
- Non è stata verificata la completezza di tutte le PR e di tutti i branch; l'elenco recuperato è parziale/paginato.
- Non sono state modificate o unite le PR esistenti.
- Non sono state modificate credenziali, impostazioni di sicurezza, deployment o branch `main`.

## Piano raccomandato per il prossimo audit

1. Recuperare l'elenco completo di branch, PR aperte/chiuse recenti, commit e workflow rilevanti.
2. Confrontare la specifica canonica esterna, `docs/PROGETTAZIONE_RYZHUKASSISTANT.md`, README, `NEXT.md`, `docs/ROADMAP.json`, ADR/RFC e decisioni recenti.
3. Costruire una matrice requisito-modulo-test, separando funzionalità abilitate, disabilitate, parziali e non verificate.
4. Eseguire o richiedere in ambiente Windows autorizzato restore/build/test e gli script di sicurezza necessari; non usare un esito documentato come sostituto dell'esecuzione attuale.
5. Dare priorità alla chiusura dei gate Windows per le PR di sicurezza, quindi ai gate combinati e ai rischi della parte commerciale.
6. Concordare con Claude un file/area di lavoro per ciascun task e un handoff unico; mantenere `main` protetto e integrare solo tramite PR con verifiche richieste.
7. Dopo la revisione del proprietario, integrare i requisiti dell'intervista nella specifica canonica e aggiornare gli indici/handoff senza sovrascrivere decisioni esistenti.


## Aggiornamento audit: tracciamento operativo

Ulteriori evidenze recuperate durante la revisione:

- `docs/AI-HANDOFF.md` e `docs/DOCUMENTATION_INDEX.md` sono indicati dalle regole del repository come punti di orientamento; `NEXT.md` mantiene un solo task successivo e `docs/ROADMAP.json` è la fonte autorevole dello stato. L'indice è stato aggiornato in questa branch per includere il presente audit.
- La regola `.claude/rules/docs.md` stabilisce che le specifiche canoniche vivono nel repository `RyzhukAI/ryzhukai.net` (file 07_RYZHUK_ASSISTANT_SPEC.md nella cartella docs/ di quel repository) e che non vanno duplicate nel repository applicativo. Per questo l'addendum delle 70 decisioni è stato spostato nel percorso canonico invece di restare come seconda specifica qui.
- Issue #18 documenta un rischio di sicurezza sugli helper PowerShell invocati dopo il merge; la PR #22 dichiara di includere correzioni, ma la PR #25 richiede ancora una validazione Windows manuale prima di considerare i gate conclusi.
- Issue #19 documenta il fallback di recupero dell'URL della PR pubblicata e richiede self-test Windows; verificare che gli esiti effettivi siano presenti prima di chiudere la questione.
- Issue #23 segnala che la PR #10 commerciale è basata su un ramo obsoleto e chiede di portare la funzionalità su `main`, riconciliare le API correnti e completare i gate Windows. Non unire direttamente il ramo obsoleto.
- La ricerca di branch restituisce più branch di task, integrazione, fix e pubblicazione. L'elenco consultato non prova che siano tutti abbandonati: confrontare ciascun branch con `main` e con PR/issue prima di eliminare o integrare qualsiasi ramo.

Queste sono indicazioni per il coordinamento e la priorità, non una dichiarazione che i problemi siano risolti o che i test siano stati eseguiti.

## Secondo passaggio — stato aggiornato di roadmap e PR

**Verifica documentale aggiuntiva (24 ottobre 2026):** ho letto `docs/ROADMAP.json` sul branch predefinito e ricontrollato le PR aperte. La roadmap dichiara `updated_at: 2026-10-22` e contiene 12 attività non chiuse; quindi il conteggio è uno snapshot documentale, non prova che lo stato del codice sia invariato oggi.

### Attività aperte nella roadmap

- **In corso:** USE1 (sessione pannello), TASK-045 (ricerca web/opportunità), TASK-046 (orchestratore/registro agenti), TASK-047 (ciclo commerciale) e TASK-048 (profilo).
- **Da fare / subordinate:** TASK-023 (voce, richiede owner), TASK-025 (percezione processi, esplicitamente rimandata), EXEC2 (fallback e confronto qualità/costo), MCP1 (client MCP con allowlist/versioni), TASK-033 (installer, ultimo per decisione del proprietario).
- **Assorbite in TASK-045:** TASK-026 e TASK-027. Prima di chiuderle amministrativamente va verificato che i criteri SSRF, limiti di download e quarantena siano coperti e provati dal task assorbente.

### Priorità operativa raccomandata

1. **Sicurezza e gate prima delle nuove funzioni:** PR #22 (helper merge/pubblicazione) resta aperta e dichiara obbligatori self-test Windows verdi; PR #25 aggiunge il workflow manuale, ma la sua descrizione dice che non è stato eseguito. Verificare branch, trigger e contenuto effettivo; poi registrare URL ed esito dei run. Non fondere #22 sulla sola base di test Linux o descrizioni.
2. **Allineare la base di lavoro prima di scegliere il prossimo task:** PR #8 (FLAKE-LOAD), #9 (AGENTS/MCP), #7 (047A-FU) e #10 (commerciale WIP) sono aperte su basi `main` che, nelle rispettive descrizioni, differiscono dalla base attuale o non hanno il gate combinato. Confrontare ogni branch con `main` corrente, non fondere direttamente branch datati e non eseguire gate concorrenti.
3. **Task commerciale:** seguire issue #23: portare la funzionalità di PR #10 sulla `main` corrente, riconciliare le API, aggiungere test e fare gate Windows completo. Non presentare il pannello commerciale come pronto finché la revisione mirata e lo smoke test Windows sono verdi.
4. **Orchestrazione e MCP:** PR #9 riporta test filtrati positivi ma nessun gate completo sul tree combinato. Eseguire il gate completo una sola volta quando la macchina è libera e la RAM sufficiente; acquisire revisione indipendente e di sicurezza dove richiesta.
5. **Aggiornare la roadmap solo dopo evidenza:** `NEXT.md` dichiara `docs/ROADMAP.json` come fonte autorevole. Aggiornare entrambi solo tramite il processo del repository, senza creare una seconda roadmap concorrente.

### Snapshot PR ricontrollato

- **#28** — audit documentale: aperta, draft; `mergeable: true` al momento della lettura. Nessun test runtime dichiarato.
- **#25** — workflow manuale Windows: aperta, non merged; workflow non ancora eseguito secondo la descrizione.
- **#22** — sicurezza merge/pubblicazione: aperta, non merged; test Windows richiesti prima del merge.
- **#10** — pannello commerciale WIP: aperta, draft; gate combinato e verifiche indicate nella descrizione ancora pendenti.
- **#9** — agenti/MCP: aperta, draft; gate combinato non eseguito.
- **#8** — test deterministici sotto carico: aperta; descrizione riporta verifiche Linux, Windows non verificato.
- **#7** — follow-up sicurezza 047A: aperta; descrizione riporta verifiche Linux e gate completo demandato al coordinatore.

Lo stato `mergeable` è soltanto un'indicazione GitHub al momento della lettura e non equivale ad approvazione o a gate superati.

### Limiti rimasti

Questo passaggio resta un audit documentale via GitHub. Non ho eseguito checkout, compilazione, test, workflow Actions né scansione completa di tutti i branch. Non posso quindi certificare l'implementazione delle capacità descritte o dichiarare superati i gate. La prossima verifica tecnica deve produrre prove ripetibili (commit SHA, comando, ambiente, esito e link del run), senza segreti nei log.
## Terzo passaggio — ricontrollo live del 24 ottobre

### Main e aggiornamenti intervenuti

Al controllo più recente, `main` punta a `dc28d6e280204bff97448172222e1542eede2c42`, commit di merge della PR #27 (TASK-025). Quindi la roadmap JSON del 22 ottobre non riflette ancora questo merge: TASK-025 risulta nel file come da fare, mentre la PR #27 è stata unita. Aggiornare lo stato roadmap dopo aver verificato la convenzione prevista e i follow-up di sicurezza, senza sovrascrivere attività concorrenti.

La PR #27 dichiara gate cloud verdi (build 0 errori/0 avvisi, fast 6226, Perception 31) e revisione sicurezza senza finding HIGH/MEDIUM. Restano però debiti LOW indicati nella descrizione: redazione prima del limite dimensione e fuori dal budget temporale, ramo di redazione incompleta non testato, percorsi di rifiuto non auditati e possibile taglio di una coppia surrogate al carattere 120. È quindi un merge effettuato, non assenza totale di debito.

### PR e decisione operativa aggiornata

- **#22 sicurezza helper:** aperta, non merged; la descrizione stessa vieta il merge finché `cloud-merge` e `close-task/auto1` self-test non sono verdi su Windows.
- **#25 validazione Windows:** aperta, non merged; trigger dichiarato `workflow_dispatch`, nessun run trovato associato al commit `main` controllato. Non ho avviato il workflow: la PR #9 contiene la nota esplicita «Nessun workflow GitHub va avviato (DEC-033)». Prima di un lancio manuale occorre rispettare quella regola o ricevere una decisione esplicita del proprietario che la aggiorni.
- **#9 agenti/MCP:** `mergeable: false`, draft; gate combinato non eseguito. Non integrare né tentare merge automatici.
- **#10 commerciale:** aperta, draft; fix pannello non verificato, gate combinato mancante e smoke Windows pendente. Restano anche i rischi di blocco prospect in memoria e approvazione orfana se il salvataggio fallisce.
- **#7 follow-up 047A e #8 FLAKE-LOAD:** aperte, con verifiche Linux dichiarate ma gate completo lasciato al coordinatore; la loro `base_sha` è `799aca0f…`, più vecchia della `main` attuale. Prima di qualsiasi integrazione confrontare/aggiornare la base e rieseguire i gate sul tree corrente.
- **#28 audit:** aperta, draft, base allineata al `main` corrente al momento della lettura; contenuto documentale soltanto.

### Sequenza sicura proposta

1. Nessun merge automatico e nessun workflow avviato da questo passaggio.
2. Aggiornare il rapporto e la roadmap con il merge reale di #27 e i relativi debiti LOW, tramite branch documentale dedicato.
3. Chiedere al proprietario/coordinatore di chiarire DEC-033 prima di avviare Actions. Se autorizzato, eseguire #25 manualmente sulla branch prevista e registrare il run; solo dopo decidere su #22.
4. Per #7, #8, #9 e #10, ricontrollare diff e dipendenze contro `main` attuale; un solo gate completo alla volta, con RAM sufficiente e macchina inattiva.
5. Non marcare alcuna funzione come pronta solo perché una PR è `mergeable` o perché un gate filtrato è verde.

**Nuovo limite:** questo passaggio ha consultato metadati PR e SHA di `main`, ma non ha eseguito il codice, il workflow o i test. La lista di workflow run disponibile tramite lo strumento per il commit controllato era vuota; non è una prova universale che non esistano altri run in ogni contesto/branch.
## Quarto passaggio — sincronizzazione roadmap

- Aggiornato `docs/ROADMAP.json` in questa stessa branch documentale: TASK-025 ora risulta `done`, collegato al merge della PR #27 e con i quattro debiti LOW mantenuti esplicitamente nel riepilogo.
- Il campo `result` distingue i risultati dichiarati nella descrizione della PR da test rieseguiti in questa sessione: non ho rieseguito i gate.
- `NEXT.md` contiene uno status block generato da `scripts/status.ps1`; non l'ho modificato manualmente per evitare divergenza. Dopo l'approvazione/merge della PR documentale, rigenerare lo status con la procedura prevista dal repository.
- Il testo di sprint in `NEXT.md` menziona una scadenza del 23 ottobre 2026 già trascorsa e non va interpretato come autorizzazione corrente al merge. Inoltre la nota DEC-033 della PR #9 dice di non avviare workflow GitHub: nessuna Actions è stata avviata in questo passaggio.

**File modificato nella branch della PR #28:** `docs/ROADMAP.json`. Il cambiamento è documentale e attende revisione/merge; `main` non è stato modificato.
## Quinto passaggio — confronto branch PR con `main`

Confronto aggiornato tramite GitHub compare API rispetto alla `main` corrente. Il risultato `diverged` indica che la branch contiene commit propri ma anche è indietro rispetto a `main`; non è un via libera al merge.

| PR | Commit propri / indietro da `main` | File principali | Decisione prudente |
|---|---:|---|---|
| #22 sicurezza helper | 14 / 26 | helper PowerShell, self-test, finding ricorrenti | Non integrare direttamente; riallineare e mantenere il gate Windows richiesto dalla PR. |
| #25 ambiente validazione Windows | 1 / 20 | workflow manuale `.github/workflows/windows-validation-manual.yml` | Non avviare: la nota DEC-033 in PR #9 vieta l'avvio dei workflow finché non chiarito dal titolare. |
| #9 AGENTS/MCP | 33 / 141 | MCP, policy/registry, agenti, test e roadmap | Molto divergente e `mergeable:false`; richiede piano di riallineamento e gate combinato, non merge diretto. |
| #10 commerciale WIP | 6 / 141 | CommercialDrafter, API/pannello, store e test | Lasciare WIP; riallineare per tranche, revisione API e test negativi/Windows prima di valutarla. |
| #8 FLAKE-LOAD | 5 / 141 | test deterministici, supporto timer/thread e health tests | Riesaminare sul codice corrente e rieseguire gate; i risultati storici non provano il tree combinato attuale. |
| #7 047A-FU | 3 / 141 | esperimenti commerciali, pattern segreti e test | Verificare anche l'allineamento di `secret-patterns.json` e i test sul codice corrente prima del merge. |

Le PR #7/#8/#9/#10 sono basate su una storia molto più vecchia di `main` e toccano aree sovrapposte (commerciale, agenti/MCP, test e sicurezza). È più sicuro trattarle come sorgenti di patch da integrare per tranche, non come sei merge indipendenti. La PR #22 è meno indietro, ma resta bloccata dal proprio gate Windows. La PR #28 è aggiornata sulla `main` osservata (`dc28d6e...`) e contiene solo documentazione.

### Vincolo di processo documentale

Il controllo di `.claude/rules/docs.md` conferma: modifiche chirurgiche, una regola in un solo posto, fonte autorevole `docs/ROADMAP.json`, status generati con `scripts/status.ps1`, handoff in `docs/AI-HANDOFF.md`, decisioni in `CHANGELOG-DECISIONS.md`. L'indice già include il rapporto di audit, quindi non è stato creato un ulteriore indice o documento di riepilogo.

**Limiti:** il confronto riporta metadati e file toccati, non dimostra che i test passino. Non è stato eseguito checkout, merge, build, test locale, né workflow. La situazione può cambiare mentre Claude lavora.