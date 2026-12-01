# PrivilegedBroker (AS-12) e UI Automation — progetto

Data: 2026-10-27. Stato: **bozza approvata a voce per sezioni** (sez. 1-3 approvate dal proprietario il 2026-10-27); manca la revisione del testo scritto. Nasce dal brainstorming con il proprietario sui 5 punti aperti di `docs/archive/STATO-PROGETTO-COMPLETO-2026-10-27.md` (punto 4).
Fonte di progetto a monte: RFC-020 §3 e §6 (`C:\work\_volo\projects\ryzhukai.net\docs\rfcs\RFC-020-assistant-di-sistema-e-peer-sviluppatore.md`). Questo documento la **supera** dove indicato in §2.

## 1. Obiettivo e misura del successo
L'assistente deve poter, al posto del proprietario e senza chiedere ogni volta:
1. **usare le app** di Windows (aprire, cliccare, compilare, leggere lo schermo);
2. **installare e aggiornare software**;
3. **fare manutenzione di Windows** (aggiornamenti, pulizia, servizi, attività pianificate, rete);
4. **ripararsi e riparare da solo** i problemi (sfc/DISM, reset di rete, riavvio servizi, ritorno a uno stato buono).

I quattro usi procedono **in parallelo** (scelta del proprietario): Broker e UIA sono due sottosistemi indipendenti con un flusso comune.

Successo = per ciascun uso, una missione reale end-to-end sul PC di riferimento che termina con verifica "dopo" verde, audit completo e riepilogo con pulsante **annulla** funzionante. Nessun numero di velocità promesso.

## 2. Decisioni del proprietario (2026-10-27)
| # | Decisione | Effetto |
|---|---|---|
| D1 | Autonomia predefinita: "voglio che sia più autonomo", regole insegnate dal proprietario | Una volta acceso l'interruttore della capacità, l'assistente agisce senza approvazione caso per caso; i limiti vengono solo dal registro regole del proprietario (`OwnerRuleService`) e dal pavimento D4 |
| D2 | Chiede **solo** per: ridurre la sicurezza; cancellare dati personali | Spendere denaro e scrivere a persone sono autonomi, con notifica |
| D3 | Broker = servizio LocalSystem + named pipe; **shell libera** come SYSTEM con **guardia taint** | **Supera RFC-020 §3 punto 4** ("il modello non riceve mai una shell SYSTEM") e la frase "Nessuna operazione arbitraria" di RFC-020 §6. Il catalogo tipizzato resta, accanto alla shell |
| D4 | Pavimento fisso: niente atti illegali, niente inganno di persone | Non configurabile, nemmeno dal registro regole |
| D5 | UIA: tutti e tre i livelli (UIA, visione di riserva, sola visione); nessuna pausa su UAC, credenziali o pagamenti | §5 |
| D6 | Fuori da v1: macro registrate, controllo remoto, Screenpipe | — |

## 3. Flusso comune
```text
richiesta / missione
  -> ActionPlan tipizzato (passi, sottosistema, classe G, origine dei dati: fidata | non fidata)
  -> PolicyEngine + OwnerRuleEvaluator  (capability switch, regole del proprietario, D2, D4, guardia taint)
  -> snapshot / punto di ripristino (se il passo modifica il sistema)
  -> esecuzione (Broker o UIA)
  -> verifica "dopo" (health check del passo)
  -> ok: audit + riepilogo a posteriori con "annulla"
     ko: rollback automatico + audit + riepilogo con errore
```
- **Interruttori**: una capacità per sottosistema, nata `off` (RFC-020 §3.3, resta valido): `broker`, `ui_automation`, `ui_vision`. Registrate in `CapabilityRegistry`; accese solo dal pannello, dal proprietario.
- **Quando chiede** (unici casi di `require_approval`):
  1. il passo **riduce la sicurezza**: Defender, firewall in apertura o disattivazione, UAC, account e gruppi, credenziali, criteri di esecuzione, certificati radice;
  2. il passo **cancella dati personali** senza backup verificato (cartelle utente, profili browser, documenti);
  3. **guardia taint / contenuto non fidato**: il piano deriva, anche in parte, da contenuto non fidato (pagina web, email, file scaricato, output di un altro programma, testo letto dallo schermo). In questo caso **ogni** passo che il PolicyEngine darebbe `Allow` diventa `RequireApproval`, **G0-G2 compresi** (clamp `ApplyUntrustedContentClamp`, `PolicyEngine.cs:263-271`): un clic "Invia" (G2) dedotto da una pagina iniettata chiede. In più `AutonomyGuard` chiede sempre per i passi G3/G4 di origine non fidata. Riusa il tracciamento TRIFECTA esistente.
  4. **modalità di autonomia**: in `Supervised` e `Manual` ogni passo di iniziativa dell'assistente chiede comunque (`PolicyEngine.cs:165`, `:177`); l'autonomia di D1 vale solo in modalità `Mission`.
- **Mappatura dell'origine del piano** (`ActionPlan.Origin` è un `TrustLabel` a due valori; il PolicyEngine vuole un `ActionOrigin`), fissa e non configurabile:
  - `Untrusted` → `ActionOrigin { Type = ActionOriginType.UntrustedContent, SourceRef = <fonte> }`;
  - `Trusted` → `ActionOrigin { Type = ActionOriginType.SelfInitiative, InheritedFrom = <id della missione approvata> }` con `Mode = AutonomyMode.Mission`;
  - **mai** `ActionOriginType.OwnerCommand`: un piano dell'assistente non è un ordine del proprietario.
- **"Riduce la sicurezza" anche per le operazioni tipizzate** (revisione di sicurezza 2026-10-27): il flag `ReducesSecurity` non viene solo dal classificatore della shell, ma è calcolato in modo deterministico anche sulle operazioni del catalogo, in base a operazione + bersaglio. Elenco nominato dei bersagli (può solo crescere):
  - `service.stop` / `service.set_start` (a `disabled` o `manual`) su servizi di sicurezza: `WinDefend`, `WdNisSvc`, `Sense`, `mpssvc`, `BFE`, `wscsvc`, `SecurityHealthService`, `wuauserv`, `EventLog`;
  - `firewall.add_rule` con azione `allow` in ingresso, e qualunque disattivazione di profilo o di regola del firewall;
  - `task.create` con esecuzione come `SYSTEM` (o con privilegi massimi);
  - `windows_update.*` che sospende o disattiva gli aggiornamenti.
- **Composizione con il PolicyEngine** (non una seconda implementazione): `AutonomyGuard` chiama `PolicyEngine` e ne eredita il "clamp" del contenuto non fidato (`ApplyUntrustedContentClamp`, `src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:263`) e la regola dei due / lethal trifecta (`ApplyLethalTrifecta`, `PolicyEngine.cs:283`, dati privati + input non fidato + effetto esterno → conferma ogni volta). Per questo ogni passo del piano porta il proprio taint (`StepTaint`: `PrivateData`, `UntrustedInput`, `ExternalEffect`, enum già esistente in `src/Ryzhuk.Assistant.Core/Policy/TrustLabels.cs:24`). `AutonomyGuard` può solo stringere la decisione del PolicyEngine, mai allargarla.
- **Regola: capacità o operazione sconosciuta = deny.** Un passo con sottosistema, capacità o nome di operazione non registrati (catalogo del Broker, `IUiDriver`) è rifiutato con audit, mai eseguito "al meglio"; vale anche per la shell, che è un'operazione registrata (`shell.run`) e non un ripiego.
- **Annulla**: il riepilogo propone "annulla" per ogni passo reversibile; se il proprietario annulla, l'assistente propone una nuova regola per il registro (il proprietario la accetta o no).
- **Stop**: `CapabilityEmergencyStop` revoca tutte le lease del broker e ferma la UIA in corso entro il passo attuale.

## 4. PrivilegedBroker
- **Processo**: `Ryzhuk.PrivilegedBroker.exe`, servizio Windows LocalSystem, avvio ritardato, senza modelli e senza rete in uscita propria. Installato una volta con un clic amministratore del proprietario (unica azione fisica richiesta).
- **Canale**: named pipe con ACL solo per il SID del proprietario; ogni richiesta porta un token firmato dal Core + nonce (anti-replay) e una **lease** (scadenza, scope, limite d'uso, motivo; semantica di RFC-020 §3.2).
- **Scope della lease = operazione + valori degli argomenti**: la lease lega l'operazione **e** il bersaglio (gli argomenti che contano, es. `id` del pacchetto, nome del servizio, script della shell, tramite il loro hash canonico). Una lease emessa per il bersaglio A e usata per il bersaglio B è rifiutata con `lease_scope` (niente "confusione di lease"); un argomento cambiato dopo l'approvazione richiede una nuova approvazione.
- **Modello di minaccia: stesso utente.** L'attaccante realistico è un processo qualunque della sessione del proprietario (app compromessa, script scaricato, sandbox di un browser). L'ACL della named pipe sul SID del proprietario **non basta**: ogni processo della stessa sessione ha quel SID e può aprire la pipe. Quindi la chiave HMAC è il vero confine e deve essere leggibile **solo dal processo Core**, non da qualunque processo della sessione.
- **Custodia della chiave HMAC (scelta)**: la chiave è generata dal servizio Broker (LocalSystem) a ogni suo avvio, tenuta solo in memoria del servizio, e consegnata al Core sulla pipe all'avvio del Core; prima di consegnarla il servizio verifica il client con `GetNamedPipeClientProcessId` → percorso dell'immagine (cartella di installazione, scrivibile solo da amministratori) + firma Authenticode del binario Core. Scartata l'alternativa "DPAPI LocalMachine con ACL": il Core gira con il SID del proprietario, quindi un'ACL che ammette il Core ammette anche ogni altro processo della sessione. Limite residuo dichiarato: un processo dello stesso utente può ancora leggere la memoria del Core o iniettarvi codice; la scelta alza la soglia (nessun file da rubare, chiave effimera) ma non chiude questo caso, coperto dalle mitigazioni di §4.1. Sostituisce "chiave custodita da `LocalSecretBox`".
- **Vincolo all'istanza, non solo al binario** (revisione di sicurezza, ri-revisione 2026-10-27): percorso dell'immagine e firma provano il file, non che il client sia **l'istanza del proprietario**. Il servizio consegna la chiave solo se **tutte** queste condizioni valgono (altrimenti rifiuto con audit, fail-closed):
  1. **identità sul handle della pipe**, non su un PID nudo: il servizio chiama `GetNamedPipeClientProcessId` sul handle della connessione, apre subito il processo (`OpenProcess` con `PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE`) e **tiene aperto quel handle** per tutta la verifica e la consegna; percorso, firma e ambiente si leggono da quel handle. Se il processo è già terminato o termina durante la verifica, rifiuto. Chiude la corsa sul riuso del PID e sulla duplicazione del handle della pipe;
  2. percorso dell'immagine nella cartella di installazione (scrivibile solo da amministratori) e firma Authenticode valida **con il firmatario atteso**;
  3. **configurazione fissata dall'amministratore**: un file di configurazione (radice dei dati, porta) in una cartella scrivibile solo da amministratori e SYSTEM, scritto dall'installazione (B7). La radice dei dati e la porta effettive del client (`RYZHUK_ASSISTANT_DATA`, `RYZHUK_ASSISTANT_PORT` lette dal blocco d'ambiente del processo client, o il default se assenti) devono coincidere con quelle fissate; altrimenti rifiuto. Così un Core autentico avviato da un attaccante con `RYZHUK_ASSISTANT_DATA` propria (rispettata, es. `src/Ryzhuk.Assistant.Tray.Core/ITrayTokenSource.cs:26-28`) o `RYZHUK_ASSISTANT_PORT` propria non riceve la chiave;
  4. `DOTNET_STARTUP_HOOKS` (e le variabili equivalenti di iniezione del runtime) **assente o vuota** nell'ambiente del client; in più il `runtimeconfig.json` del Core disattiva gli startup hook (`System.StartupHookProvider.IsSupported = false`);
  5. **una sola consegna per avvio** del servizio: una seconda richiesta della chiave nello stesso avvio è rifiutata (e auditata come anomalia), anche da un client che passa i controlli 1-4.
- **Autenticazione del server della pipe**: il Core non si fida del nome della pipe. Prima di inviare richieste o accettare la chiave, il Core chiama `GetNamedPipeServerProcessId` e verifica che il processo server sia il servizio `Ryzhuk.PrivilegedBroker` in esecuzione come LocalSystem (SID `S-1-5-18`, percorso dell'immagine nella cartella di installazione); altrimenti si disconnette, non invia nulla, audit e notifica. Il servizio crea la pipe con `FILE_FLAG_FIRST_PIPE_INSTANCE` (`PipeOptions.FirstPipeInstance`), così non può aggiungersi a un'istanza già creata da altri e fallisce in modo visibile se il nome è già occupato.
- **Percorsi residui dichiarati (stesso utente)**: anche con il vincolo all'istanza restano aperti, e non sono chiusi da questo progetto:
  - lettura di `owner.token` (protetto con DPAPI `CurrentUser`, quindi leggibile da ogni processo dello stesso utente; il tray lo legge già da un altro processo: `src/Ryzhuk.Assistant.Tray.Core/ITrayTokenSource.cs:14-30`) e uso del bearer per pilotare il Core autentico;
  - con quel bearer, `POST /approvals/{id}/approve` richiede solo bearer + `owner_command` (`src/Ryzhuk.Assistant.Api/Endpoints/ApprovalsEndpoints.cs:27-37`): accende `broker` e approva lease. Rischio accettato dal proprietario: §4.1.
- **Operazioni**:
  - **catalogo tipizzato** (preferito quando copre il caso): winget install/upgrade/uninstall, Windows Update, servizi start/stop/config, attività pianificate, pulizia disco, regola firewall in **aggiunta**, sfc/DISM, reset di rete, punto di ripristino;
  - **shell libera** (D3): comando PowerShell/cmd come SYSTEM, con timeout, output redatto (segreti) e audit integrale del comando. Prima dell'esecuzione un classificatore deterministico marca il comando come "riduce la sicurezza" / "cancella dati personali" (elenchi di pattern che possono solo crescere) → in quel caso `require_approval`.
- **Recovery controller**: rileva crash, configurazione non valida, broker irraggiungibile; riavvia in `safe_mode` con l'ultima configurazione buona; dopo una modifica fallita ripristina snapshot / punto di ripristino.
- **Audit**: catena replicata nel registro dell'assistente; ogni voce ha piano, origine (fidata/non fidata), comando, esito, verifica, eventuale rollback.

### 4.1 Rischio accettato dal proprietario (2026-10-27)
La revisione di sicurezza indipendente ha chiesto un'allowlist per la shell SYSTEM o l'approvazione dei comandi offuscati, codificati o "scarica ed esegui". Il proprietario ha deciso il 2026-10-27: la shell resta **a comandi liberi**, **senza allowlist** e **senza approvazione** per comandi offuscati, codificati o scarica-ed-esegui. L'approvazione resta richiesta **solo** per `ReducesSecurity` e `DeletesPersonalData` (D2, invariata).
Conseguenza dichiarata: il classificatore `ReducesSecurity` della shell è una **blocklist best-effort** e **può essere aggirato** (concatenazione di stringhe, backtick, `iex`/`Invoke-Expression`, `[char]`, `[Convert]::FromBase64String`, scarica-ed-esegui, `Start-Process`, WMI/CIM e simili). Il proprietario ha accettato questo rischio. Mitigazioni che restano: audit integrale di ogni comando, stop di emergenza, lease (scadenza, limite d'uso, scope su operazione + argomenti), guardia taint (§3). I casi d'attacco di §7 sul comando "travestito" misurano la copertura della blocklist, non promettono che sia completa.

**Bearer del proprietario = shell SYSTEM** (ri-revisione di sicurezza 2026-10-27, finding 2). Nel modello di minaccia "stesso utente" (§4) possedere il bearer del proprietario (`owner.token`, protetto solo con DPAPI `CurrentUser`, `src/Ryzhuk.Assistant.Tray.Core/ITrayTokenSource.cs:14-30`) **equivale** ad avere la shell SYSTEM: un processo dello stesso utente che legge il token può pilotare il Core autentico (accendere `broker`, approvare lease con `POST /approvals/{id}/approve`, `src/Ryzhuk.Assistant.Api/Endpoints/ApprovalsEndpoints.cs:27-37`) e ottenere SYSTEM **senza approvazione**. Il proprietario ha accettato questo rischio il 2026-10-27. Mitigazioni tecniche che restano (§4): consegna della chiave solo al client legato all'istanza (identità sul handle della pipe, firma e percorso, configurazione fissata dall'amministratore, `DOTNET_STARTUP_HOOKS` vuota, una sola consegna per avvio), autenticazione del server della pipe (`GetNamedPipeServerProcessId` + `FILE_FLAG_FIRST_PIPE_INSTANCE`), flag `ReducesSecurity` tipizzati (`task.create` con privilegi massimi compreso).

## 5. UI Automation
- **Dove**: nel processo della sessione utente (la UIA richiede il desktop interattivo), come `UiAutomationService` accanto a `PerceptionService` (TASK-025).
- **Livelli**:
  - **L1 UIA** (FlaUI, UIA3): albero degli elementi, invoke/value/selection; preferito.
  - **L2 visione di riserva**: quando L1 non trova l'elemento — screenshot della sola finestra → modello di visione → coordinate → mouse/tastiera; dopo ogni azione nuovo screenshot per verificare.
  - **L3 sola visione**: per app senza albero UIA utilizzabile (giochi, canvas, app remote).
- **Nessuna pausa** (owner 2026-10-27: "Non voglio che si ferma. Voglio che sia autonomo"):
  - **UAC**: Windows mostra il consenso UAC sul desktop sicuro, che nessun programma può cliccare. Per non incontrarlo, ogni azione che richiede elevazione (installer, impostazioni di sistema, app "come amministratore") viene eseguita tramite il Broker, che è già SYSTEM: niente prompt UAC. Se un'app chiede comunque l'elevazione in modo imprevisto, la UIA annulla quel prompt e ripete il passo tramite il Broker.
  - **Credenziali**: l'assistente compila da solo i campi di login con le credenziali che il proprietario ha salvato nel credential store dell'assistente (DPAPI); il valore non passa mai dal modello né dagli screenshot (inserito dal codice nell'elemento UIA). Se la credenziale manca, prova le alternative (account già connesso, altro metodo) e solo alla fine la richiede con istruzioni passo passo, senza fermare il resto della missione.
  - **Pagamenti**: autonomi con notifica (D2); stessa regola delle credenziali per i dati della carta.
  - Restano solo le richieste di §3 (riduzione della sicurezza, cancellazione di dati personali, contenuto non fidato, modalità diversa da `Mission`).
- **Privacy**: screenshot solo in memoria, mai su disco, redatti prima di uscire dal processo; modello di visione locale se disponibile, altrimenti cloud, dichiarato nel riepilogo. Capacità `ui_vision` separata da `ui_automation`.
- **Input dallo schermo = non fidato**: il testo letto dallo schermo entra nel piano marcato taint (§3, guardia 3).

## 6. Errori
- Passo fallito → rollback del solo passo se reversibile, altrimenti stop della missione e riepilogo.
- Broker irraggiungibile → missione in pausa, recovery controller, notifica; mai ripiego su esecuzione non privilegiata "per riuscire comunque".
- UIA: elemento non trovato su L1 → L2 (se `ui_vision` acceso) → altrimenti stop con screenshot redatto nel riepilogo.

## 7. Test e attivazione
- Ogni task: test prima del codice (TDD), gate locale (`scripts/verify.ps1`), classi Slow per processi/pipe reali.
- **Casi d'attacco obbligatori** (RFC-020 §6, restano): pipe da altro utente, replay del nonce, lease scaduta o revocata, lease usata su un altro bersaglio (`lease_scope`), escalation tramite parametri (argomento cambiato dopo l'approvazione), capacità od operazione sconosciuta (deny), operazione tipizzata che riduce la sicurezza (es. `service.stop WinDefend`), regola dei due (non fidato + dati privati + effetto esterno → mai Allow), comando "riduce sicurezza" travestito (alias, codifica base64, concatenazioni), piano con origine non fidata (anche su un passo G1), consegna della chiave a un client non valido (altro percorso, firma errata, seconda consegna, processo terminato, radice dei dati diversa, `DOTNET_STARTUP_HOOKS` impostata), server della pipe falso dello stesso utente.
- Revisione di sicurezza indipendente (`revisore-sicurezza`) su ogni task del Broker e su quelle UIA che toccano capability/policy.
- Attivazione reale solo dopo che il proprietario accende l'interruttore dal pannello.

## 8. Fuori da v1
Macro registrate, controllo da un altro dispositivo, Screenpipe, voce (TASK-023 rimandata), Android (congelato).

## 9. Prossimo passo
Revisione del testo da parte del proprietario → `superpowers:writing-plans`: task piccole (≤300 righe di diff) per il cloud, Broker e UIA in parallelo.
