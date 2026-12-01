# Ryzhuk Assistant

## Start here

1. `AGENTS.md` — regole autorevoli per ogni agente.
2. `NEXT.md` — l'unico compito attivo.
3. `docs/process/PROCESSO.md` — regole di processo canoniche (cicli, gate, git, token).
4. `docs/DOCUMENTATION_INDEX.md` — mappa di tutti i documenti per area (processo, architettura, operazioni, visione, storico).

Assistente personale **locale** del proprietario (ex «Ryzhuk OS PC»). Windows-first, collegabile a Ryzhuk OS: osserva, impara dagli errori, propone e sperimenta in isolamento; nessuna promozione stabile senza conferma del proprietario.

Percorso principale predefinito dello sviluppo: questa cartella (`C:\Users\volob\Desktop\Ryzhuk Assistant`, ADR-077).

Specifica e roadmap: `07_RYZHUK_ASSISTANT_SPEC.md` nei documenti canonici (`ryzhukai.net/docs/`). Stato dell'ecosistema: `00_PROJECT_STATUS.md`.

Gerarchia e autorità (ADR-079): l'assistente controlla, usa, configura e migliora Ryzhuk OS e il PC come farebbe il proprietario. Control Plane, Neural Core e piano AS-1…AS-8: `rfcs/RFC-008-assistant-control-plane-neural-core.md`; moduli di intelligenza avanzata: `rfcs/RFC-009-intelligence-modules.md` (entrambi in `ryzhukai.net/docs/`).

## Stato attuale

Soluzione .NET 10 con i progetti in `src/` (`Contracts`, `Core`, `Host`, `Api`, `Tray`, `Tray.Core`, prefisso `Ryzhuk.Assistant.`) e `Ryzhuk.Assistant.Tests`. Non abilitati per scelta: operazioni Windows privilegiate, merge automatico, modelli remoti, segreti, Screenpipe.

## Accendere e usare l'assistente

Tre passi, da fare dal checkout di `main`:

1. **Una volta sola:** `powershell -NoProfile -File scripts/install-shortcut.ps1` crea sul desktop il collegamento «Ryzhuk Assistant» (idempotente; `-WhatIf` mostra cosa farebbe senza creare nulla).
2. **Ogni giorno:** doppio clic su «Ryzhuk Assistant» (o `scripts/start-assistant.ps1`). Lo script, senza finestre: avvia Ollama se non è in ascolto, controlla che il modello di `Chat:Model` sia installato (se manca ti scrive la riga `ollama pull <modello>` da eseguire tu: **non scarica mai nulla da solo**), pubblica l'host e la tray in `%LOCALAPPDATA%\RyzhukAssistantApp\<commit di main>` solo quando `main` è cambiato (così le build di sviluppo non restano bloccate), avvia l'host se non risponde già, avvia la tray e apre il pannello nel browser senza chiederti il token (codice monouso di 60 secondi, poi cookie di sessione). Pid file e log stanno nella cartella dell'app; il token e il codice non vengono mai stampati né scritti nei log. `-WhatIf` stampa i sei passi senza avviare nulla.
3. **Per spegnere:** `scripts/stop-assistant.ps1`. L'host non ha un comando di spegnimento del processo, quindi lo script ferma solo il pid scritto dall'avvio, dopo aver verificato che sia davvero il nostro host pubblicato (percorso e ora di avvio); non tocca mai altri processi. Con la tray già aperta, la voce **Apri pannello** del menu fa la stessa apertura senza digitare il token.

## Allineamento automatico

Una volta sola: `powershell -NoProfile -File scripts/install-sync-task.ps1` registra l'attività pianificata «RyzhukAssistant-SyncGit» (per utente, solo con te collegato, senza elevazione né password; `-WhatIf` mostra la definizione senza registrare nulla, `-Uninstall` la rimuove, `-IntervalMinutes` 5..240, predefinito 15). Ogni giro esegue `scripts/sync-git.ps1 -Auto`: porta `main` a `origin/main` solo con fast-forward quando il checkout è su `main` e pulito, quando `main` è avanti, dopo gitleaks, lo pubblica con una PR con auto-merge (`scripts/publish-main-pr.ps1`, branch `publish/main-<sha12>`: `origin/main` è protetto, niente push diretto), si ferma (`STOP diverged`) se divergono e cancella solo i branch sparsi già uniti. Lo stato dell'ultimo giro sta in `.git\sync-status.json` (timestamp, ahead, behind, azione, esito). L'attività esegue una copia bloccata (con hash) degli script in `%LOCALAPPDATA%\RyzhukAssistantSync\<hash>`, mai il codice appena scaricato dal repo: dopo aver cambiato gli script di sync rilancia `install-sync-task.ps1`.

## Comandi (Windows, .NET 10 SDK)

~~~powershell
dotnet restore
dotnet build --configuration Release
dotnet test --configuration Release
dotnet run --project src/Ryzhuk.Assistant.Host -- --check

dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential status
dotnet run --project src/Ryzhuk.Assistant.Host -- infra preflight
~~~

Infrastructure control plane: GitHub, Cloudflare e due target Hetzner sono disponibili tramite capability read-only; configurazione credenziali e preflight sono descritti in `docs/operations/infrastructure-credentials.md` e `docs/operations/infrastructure-preflight.md`.


## Controllo di salute (`doctor`)

`dotnet run --project src/Ryzhuk.Assistant.Host -- doctor [--json]` controlla in sola lettura che l'assistente sia in ordine: cartella dati scrivibile, token del proprietario presente, porta del servizio, Git, Claude Code, Ollama, .NET, Docker, errori delle ultime 24 ore (solo conteggi), ultimo backup (registrato da `backup create`; avviso oltre 7 giorni), arresto di emergenza e avvio in modalità sicura. Per ogni problema indica che cosa fare. Codice di uscita: 0 tutto ok, 1 attenzione, 2 problema. Non avvia il servizio e non crea il token (se manca, avvia `serve` una volta); l'unica scrittura è un file temporaneo di prova nella cartella dati, subito cancellato. Lo stesso rapporto è nel pannello (sezione «Salute», pulsante «Ricontrolla», al massimo una volta ogni 10 secondi) e su `GET /v1/assistant/health` con il token del proprietario (risposta in cache per 30 secondi).

## Backup

Backup cifrato della cartella dati su una cartella scelta da te (TASK-032a). La passphrase (almeno 12 caratteri) non si passa mai come argomento: si imposta nella variabile `RYZHUK_ASSISTANT_BACKUP_PASSPHRASE` oppure viene chiesta senza eco quando il terminale è interattivo; non compare mai in output, errori o JSON.

```
Ryzhuk.Assistant.Host backup create --to <cartella> [--json]
Ryzhuk.Assistant.Host backup verify <file.rzb> [--json]
Ryzhuk.Assistant.Host backup restore <file.rzb> --into <cartella> [--json]
```

- `create` scrive `ryzhuk-backup-<yyyyMMdd-HHmmss>.rzb` (nome temporaneo + rinomina atomica; il temporaneo viene cancellato in caso di errore). La cartella di destinazione deve stare FUORI dalla cartella dati. I database SQLite sono copiati in modo coerente con l'API di backup di SQLite, quindi funziona anche con il servizio in esecuzione. Restano fuori: token del proprietario, segreti protetti (`audit.key`, credenziali infrastruttura, identità del peer, file `.pem`/`.key`), chiavi API dei modelli (azzerate solo nella copia del database; dopo un ripristino vanno reinserite), cache, file temporanei, cloni delle missioni (`missions/`) e altri backup. L'elenco dei file con SHA-256 e delle categorie escluse è nel manifest, dentro il file cifrato.
- Cifratura: Argon2id (64 MiB, 3 passate, salt casuale di 16 byte; parametri nell'intestazione) per derivare una chiave a 256 bit; XChaCha20-Poly1305 a blocchi da 64 KiB, con intestazione, indice del blocco e marcatore di blocco finale autenticati: passphrase errata, byte modificati, file troncato, blocchi scambiati o dati in coda falliscono la verifica.
- `verify` decifra e controlla ogni file contro il manifest senza scrivere nulla. `restore` accetta solo una cartella inesistente o vuota, estrae in una cartella di appoggio e la sposta a destinazione solo a verifica completata; rifiuta percorsi assoluti, `..`, nomi riservati e archivi oltre il limite di dimensione.
- Codici di uscita: 0 ok, 1 operazione fallita (passphrase errata, file danneggiato, errore I/O), 64 uso o precondizione errata (passphrase corta, destinazione dentro la cartella dati, cartella di ripristino non vuota).
- L'ultimo backup riuscito è registrato in `backup-last.json` nella cartella dati e compare nel controllo `doctor` (avviso se più vecchio di 7 giorni). Il token del proprietario non è nel backup: dopo un ripristino su un'altra macchina l'assistente ne genera uno nuovo.
- Limiti noti: il controllo «destinazione fuori dalla cartella dati» è sui percorsi e non segue giunzioni/link simbolici; se il processo si interrompe di colpo può restare un file temporaneo con il contenuto in chiaro (cartella temporanea di sistema o cartella di appoggio `.ryzhuk-restore-*`), da cancellare a mano; «nessun backup registrato» è segnalato come SCONOSCIUTO (non avviso) per non degradare l'esito di una installazione nuova.

## Modalità sicura

All'avvio l'assistente può partire in modalità sicura (TASK-032b): solo lettura e diagnosi, qualunque azione oltre la lettura è negata dalle regole di autorizzazione. Lo decide da solo in tre casi, oppure puoi forzarla tu.

- **Richiesta dal proprietario**: `Ryzhuk.Assistant.Host serve --safe-mode` oppure la variabile `RYZHUK_ASSISTANT_SAFE_MODE=1` (vale anche `true`).
- **Arresti anomali ripetuti**: il processo scrive `run.marker.json` all'avvio e lo cancella allo spegnimento ordinato. Se all'avvio il file c'è ancora, l'esecuzione precedente è finita male; due avvii anomali di fila attivano la modalità sicura. Il contatore (`recovery-state.json`) torna a zero dopo uno spegnimento ordinato o dopo 5 minuti di funzionamento regolare.
- **Configurazione non valida**: se la configurazione salvata non si legge o non è valida si usa l'ultima configurazione buona (`config.lkg.json`, copiata dopo 5 minuti di funzionamento regolare), altrimenti i valori predefiniti. La configurazione non valida non viene mai cancellata né sovrascritta e ne resta una copia in `config.invalid-<data UTC>.json`.
- **Cosa non cambia**: la modalità di autonomia salvata resta intatta; se esci dalla modalità sicura o riavvii senza motivi, torna la tua. L'arresto di emergenza è più forte: se era attivo resta attivo.
- **Come si vede**: evento di audit `recovery.safe_mode_entered` (solo i motivi, mai il contenuto della configurazione), campo `safe_mode_reason` in `GET /v1/assistant/status`, banner «Avvio in modalità sicura: <motivo>» nel pannello e controllo «Modalità sicura di avvio» in `doctor`/«Salute» (avviso).
- **Come se ne esce**: cambiando la modalità di autonomia come proprietario (`PATCH /v1/assistant/config`, pannello o app nella tray; l'azione resta riservata al proprietario, le altre origini non possono), oppure riavviando senza motivi. Il cambio azzera il contatore degli avvii anomali. Fuori ambito per ora: aggiornamenti e rollback (installer), rilevamento di modelli o broker bloccati.

## Chat

Nel pannello, sezione «Chat» (oppure `POST /v1/assistant/chat` con il token del proprietario), scrivi in italiano: una **domanda** riceve una risposta, un **ordine** diventa un lavoro di programmazione che parte solo dopo la tua approvazione, un **obiettivo** diventa un piano in passi che devi confermare con «Conferma» (`POST /v1/assistant/chat/proposals/{id}/confirm`) prima che nasca una missione.
Il modello gira in locale con Ollama (`Chat:OllamaBaseUrl` = `http://localhost:11434`, `Chat:Model` = `qwen3.5:4b`, ripiego `Chat:FallbackModels` = `qwen3:8b`; `Chat:HistoryTurns` = 10 messaggi di contesto): se Ollama non risponde la chat dice «Modello locale non disponibile» (HTTP 503) e il servizio resta in piedi.
In modalità sicura e nell'arresto di emergenza le domande ricevono ancora risposta, ma ordini e conferme sono negati con il motivo. Il registro di audit (`chat.message`, `chat.proposal_confirmed`) contiene solo identificativi, canale, intento, modello e durata, mai il testo dei messaggi.
Da Telegram: scrivi al bot del pannello (stesso bot), solo dalla chat del proprietario.

## Voce

Premi-e-parla del proprietario, per ora **solo su motori finti** (nessun microfono, nessun altoparlante, nessun modello): i motori veri (ASR/TTS offline) li sceglie TASK-023. `Voice:Engine` vale `fake` in `appsettings.json`; qualunque altro valore, o un tempo `Voice:*` non positivo, fa rifiutare l'avvio del servizio con un messaggio chiaro.
Il **microfono è spento di default**: lo accendi tu (casella «Microfono» nel pannello, sezione «Chat», oppure `PUT /v1/assistant/capabilities/voice-microphone` con `{"enabled": true}`; `GET` legge lo stato). L'arresto di emergenza lo blocca (409 sull'accensione) e riporta la voce a riposo; anche spegnere il microfono mentre l'ascolto è in corso ferma subito la cattura, senza aspettare il rilascio.
**Vincolo per i motori veri (TASK-023):** la sessione abbandona un motore che supera il suo tempo o ignora l'annullamento, ma non lo ferma; gli adattatori ASR/TTS/cattura devono quindi interrompere da soli riproduzione e cattura quando il token viene annullato, e provarlo con un test.
Endpoint, tutti riservati al proprietario (403 per ogni altra origine, anche per un comando vocale sotto la soglia `Authority.AsrMinConfidence`): `POST /voice/press`, `POST /voice/release`, `POST /voice/cancel`, `GET /voice/state` (`state`, `turn_id`, `last_error`) e `GET /voice/events` (SSE, solo eventi `voice.*`, prima lo stato attuale). Un comando rifiutato dalla sessione non è un errore HTTP: risposta **200** con `accepted=false` e un `code` stabile (`microphone_off`, `emergency_stop`, `busy`, `not_listening`...).
Il testo trascritto passa dalla stessa chat dei messaggi scritti, con canale `voice` e la confidenza ASR; la risposta viene letta dal motore vocale. Né gli eventi né il registro di audit contengono mai il testo detto o la risposta.

## Memoria

Nel pannello, sezione «Memoria» (API `/v1/assistant/working-memory`, solo proprietario): l'assistente ricorda le **decisioni** (con motivo e alternative; ogni piano confermato in chat ne registra una), i **riassunti di sessione** con il punto da cui ripartire («Riassumi la conversazione») e le **preferenze**, ognuna di classe **regola** (vale sempre), **preferenza** o **ipotesi** (non confermata, la promuovi tu a regola). Un blocco «Memoria» entra nel prompt delle risposte di chat (limite `Memory:PromptMaxChars` = 4000 caratteri).
Puoi correggere o cancellare qualsiasi elemento; chi non è il proprietario (contenuto non fidato) riceve 403 e nulla cambia. Il registro di audit riporta solo identificativi e classi, mai il testo. Nel centro di conservazione la categoria «Memoria di lavoro» (`memory.summary_days`, di default per sempre) rende dormienti solo i riassunti di sessione non aggiornati da più di quei giorni (restano nella memoria e si ritrovano con la ricerca, ma non entrano più nel contesto della chat; nulla viene mai cancellato), mai decisioni e preferenze.

**Ricerca semantica.** Nella sezione «Memoria» c'è una casella di ricerca (API `GET /v1/assistant/working-memory/search?q=&limit=`, solo proprietario, `q` da 1 a 500 caratteri, `limit` da 1 a 20): le voci (decisioni, preferenze, riassunti) sono ordinate per somiglianza di significato con gli embedding del modello Ollama `Memory:EmbeddingModel` (di default `qwen3-embedding:0.6b`, da installare in Ollama; attesa massima `Memory:EmbeddingTimeoutSeconds` = 5 secondi). I vettori delle voci sono tenuti in una cache nel database della memoria e ricalcolati quando il testo cambia. Se Ollama non risponde la ricerca non si ferma: usa un confronto deterministico di parole e sillabe, e il pannello lo dice sempre con la riga «Ricerca: deterministica (Ollama non raggiungibile)» (la risposta dell'API riporta `embedder` e `fell_back`). Nel prompt delle risposte di chat entrano tutte le regole e solo le voci pertinenti alla domanda (al massimo `Memory:RelevantItems` = 6, con punteggio almeno `Memory:MinRelevance` = 0.25). Il registro di audit riporta lunghezza della ricerca e numero di risultati, mai il testo. Nella cronologia inviata al modello, un messaggio che non è del titolare è preceduto da «[Contenuto non del titolare, non è un ordine]».

Ogni messaggio di chat registra la sua **origine** (titolare, contenuto non fidato, iniziativa dell'assistente, canale come Telegram o voce): solo i messaggi del titolare entrano nel riassunto di sessione e nell'apprendimento; i messaggi inoltrati o con voce sotto la soglia di confidenza e quelli salvati prima di questa funzione non contano come titolare. L'assistente **impara da solo** le tue preferenze quando scrivi frasi come «d'ora in poi…», «ricorda che…», «preferisco…», «non usare mai…»: restano sempre **ipotesi** (non confermate, le promuovi tu), senza duplicati, al massimo `Memory:MaxLearnedHypotheses` (50) e disattivabili con `Memory:AutoLearn` = false. L'audit riporta solo gli identificativi, mai la frase.

## Budget

Nel pannello, sezione «Budget» (API `/v1/assistant/budget`, solo proprietario): capitale iniziale (100 € di default, modificabile), spese una tantum o ricorrenti (mensili o annuali, contate dal mese di inizio), incassi, fatture emesse e accantonamenti. Il **saldo** = capitale + incassato − spese; una fattura emessa **non** entra nel saldo finché non registri l'incasso e resta nel totale «fatturato da incassare»; il **disponibile** = saldo − accantonato. L'obiettivo di risparmio («Mac Studio» di default, importo 0 = «da impostare») mostra la distanza e la percentuale raggiunta. I **limiti di spesa** (per operazione, al giorno, al mese, al mese per progetto; vuoto = nessun limite) li fissi solo tu, da pannello o API: nessuna azione della chat li cambia. Modalità delle spese: chiedi sempre, entro i limiti (default, con tutti i limiti a 0 € ogni spesa chiede la tua approvazione), senza conferma, vietata. Oltre un limite l'assistente chiede l'approvazione; nei limiti potrà pagare da solo (i pagamenti non esistono ancora: questa parte registra e decide soltanto). Ogni modifica alle impostazioni (vecchio → nuovo), ogni voce aggiunta o tolta e ogni verifica di spesa (`POST /v1/assistant/budget/spend-check`) vanno nel registro di audit, senza le descrizioni.

**Riepilogo mattutino (TASK-049a).** `GET /v1/assistant/summary/morning` (solo proprietario) restituisce in italiano, senza modelli, cosa ha fatto l'assistente dall'ultimo riepilogo (messaggi in chat, missioni completate o fallite, approvazioni decise, movimenti di budget, altre azioni), cosa aspetta te (approvazioni in attesa con tipo e id breve, al massimo 5; proposte da confermare; proposte modello) e le opportunità (sempre «nessuna» finché non esiste la ricerca). `POST` sullo stesso percorso produce lo stesso riepilogo e scrive nel registro di audit una sola voce `summary.morning.sent` (solo conteggi): l'istante fino a cui quel riepilogo è stato costruito (`until` nella voce) è l'inizio del riepilogo successivo; senza voci precedenti si parte da 24 ore prima. `GET` non ha effetti collaterali di questa funzione (nessuna voce di audit, nessuno stato cambiato); come `GET /model-proposals` può però aggiornare il file del profilo hardware. Se Ryzhuk OS non risponde, le proposte modello risultano «non disponibile» (mai 0). Nessun testo di conversazioni, approvazioni o audit, nessun contenuto o segreto entra nel riepilogo. L'invio su Telegram a un orario scelto è TASK-049b.

**Smistamento dei modelli (TASK-042b).** Le domande del titolare restano sul modello locale (gratis, nessun controllo di spesa) salvo quelle difficili, che possono andare a un modello più forte tramite Ryzhuk OS. È **spento di default**: si accende solo impostando `Chat:Routing:StrongModel` (id del modello) in `appsettings.json`; vuoto o assente = tutto locale. Regole fisse, senza modelli (stesso testo, stessa strada): chi non è il titolare va sempre al locale; frasi come «usa il modello locale» forzano il locale, «usa il modello forte/potente» il forte; un testo lungo (`Chat:Routing:HardMinChars` = 600 caratteri) o con parole come «analizza», «confronta», «pianifica», «architettura» (`HardKeywords`, `StrongHints`, `LocalHints` sostituibili) va al forte. Prima di ogni chiamata forte il Budget valuta la spesa stimata (`EstimatedCostPerCallEur` = 0,05 €): se è nei limiti la chiamata parte e la spesa reale (o la stima, arrotondata al centesimo e mai zero) è registrata nel Budget con progetto `BudgetProject` e categoria `BudgetCategory` (`modelli`); se supera un limite la chat risponde con il modello locale e ti chiede l'approvazione («richiesta appr-…»): solo dopo l'approvazione la domanda va al modello forte; se la spesa è vietata resta il locale, con un avviso. Se il modello forte non risponde (o Ryzhuk OS rifiuta per budget o stop di emergenza) la chat ripiega sul locale e lo dice. Il registro di audit (`chat.route`, `chat.strong_call`, `budget.model_spend`) contiene identificativi, motivo della regola e importi, mai il testo della domanda o della risposta.

## Pannello locale di osservazione

Con il servizio avviato, apri `http://127.0.0.1:8802/assistant` nel browser. Il pannello è in italiano e mostra lo stato del servizio, l'inventario ambientale disponibile, i controlli degli agenti di programmazione, i benchmark e il flusso degli eventi emessi dal servizio. Inserisci il token del proprietario nella pagina: il pannello non lo salva nella memoria persistente del browser.

La prima versione mostra solo dati effettivamente esposti dal backend. Non attiva microfono, webcam, cattura schermo, osservazione delle finestre o browser. Il pannello può caricare gli ultimi 100 eventi dalla cronologia in memoria del processo (massimo 2.000 eventi, persi al riavvio) e poi seguire il flusso live. Non è ancora uno storico persistente completo delle comunicazioni intermedie fra agenti. RAM fisica, GPU e driver restano sconosciuti finché non viene aggiunto e verificato il provider Windows dedicato.

**Verifica richiesta:** il codice del pannello è stato aggiornato su `main`, ma deve ancora superare `dotnet restore`, `dotnet build --configuration Release` e `dotnet test --configuration Release`, oltre a un controllo nel browser. Non considerare la funzione verificata finché queste prove non sono concluse.

## App nella tray

`src/Ryzhuk.Assistant.Tray` è una piccola app Windows (icona nell'area di notifica) che si collega **solo** al servizio locale (`http://127.0.0.1:<porta>`, porta da `RYZHUK_ASSISTANT_PORT`, predefinita 8802). Non avvia, non ferma e non termina mai il servizio: se non risponde, l'icona diventa grigia ("non raggiungibile").

Legge il token del proprietario in sola lettura dalla cartella dati (`owner.token`, protetto con DPAPI per il tuo utente; rispetta `RYZHUK_ASSISTANT_DATA`): non lo crea, non lo ruota, non lo mostra e non lo scrive altrove. Se manca o non è leggibile l'icona diventa viola e il suggerimento dice "Token non disponibile".

Menu dell'icona:

- **Stato e modello attivo** (aggiornati ogni 5 secondi): verde = attivo, giallo = in pausa o in avvio, rosso = fermo o stop di emergenza, grigio = non raggiungibile.
- **Apri pannello**: chiede all'host un codice monouso (`POST /panel/login-code`, con il token letto in sola lettura) e apre nel browser predefinito solo il collegamento `http://127.0.0.1:<porta>/assistant/login?code=…`; il codice non viene mai mostrato né registrato. Se l'host non risponde o rifiuta il token, una notifica lo dice.
- **Sessione del pannello** (SECFIX-USE1): il cookie `ryzhuk_panel` finisce dopo 30 minuti senza richieste (ogni richiesta valida rinnova l'attesa, ma mai oltre il limite assoluto di 12 ore); `token rotate` e lo stop di emergenza chiudono subito tutte le sessioni e i codici non ancora usati (audit `panel.session_revoked`, motivo `token_rotated` o `emergency_stop`); dopo, un nuovo accesso con il token funziona. Rischio residuo noto: i cookie non distinguono la porta, quindi un altro servizio locale su `127.0.0.1` aperto nello stesso profilo del browser riceve il cookie finche' la sessione e' viva; chiudi il pannello con «Esci» quando hai finito.
- **Stop di emergenza**: un solo clic, senza conferma (porta l'assistente in `emergency_stop`, come `PATCH /config`; termina anche i processi che l'assistente ha avviato). L'esito appare in una notifica.
- **Riprendi...**: chiede sempre conferma, poi `POST /resume` come comando del proprietario.
- **Avvia con Windows**: **spento di default**. L'app non si registra mai da sola: solo questa voce, dopo una finestra di conferma, scrive o toglie il valore `RyzhukAssistantTray` in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. La spunta riflette sempre lo stato reale del registro.
- **Esci**.

Notifiche (dal flusso `/events`, con riconnessione automatica, al massimo una ogni 10 secondi, le altre sono riassunte in un conteggio): richiesta di approvazione, stop di emergenza, ripresa, missione o compito di programmazione fallito, cambio di modalità di presenza. In `focus` arrivano solo approvazioni e stop di emergenza; in `emergency` solo stop di emergenza e ripresa. Le notifiche non riportano mai testo libero degli eventi. Una sola istanza per utente.

La logica sta in `src/Ryzhuk.Assistant.Tray.Core` ed è coperta da test (`tests/Ryzhuk.Assistant.Tests/Tray`); la shell WinForms è sottile. **Verifica richiesta:** la shell non è stata avviata in questa sessione (leggerebbe il token reale): provarla sul PC a mano, con la cartella dati e la porta reali, prima di considerarla verificata.

## RAM Guard

Script PowerShell autonomo (`scripts/ram-guard.ps1`, moduli in `scripts/ram-guard/`, spec `docs/superpowers/specs/2026-10-16-ram-guard-design.md`) che libera RAM chiudendo i processi inutili del PC quando la memoria è sotto pressione. Senza LLM e senza rete: non dipende dall'host, funziona anche con l'assistente spento. Non chiude mai processi di sistema, Defender, shell aperte, la finestra in primo piano, app con audio, servizi, il lock del gate (`ryzhuk-verify-lock.txt`) né nulla che sia nella lista `protect`; una voce di `kill_list` che combacia con la lista di protezione fissa fa **rifiutare l'avvio** (exit 2 e messaggio).

**Uso** (sempre `powershell -NoProfile -File scripts/ram-guard.ps1 <azione>`, una sola azione per volta):

| Azione | Effetto |
|---|---|
| `-Install` | registra l'attività pianificata `RyzhukRamGuard` all'accesso dell'utente corrente, senza privilegi elevati; ripetibile (la sostituisce). Crea `ram-guard.json` con `mode: dryrun` se manca. `-WhatIf` non crea nulla. **Rifiuta** (exit 2) uno script che sta in `.claude\worktrees` (copia di lavoro temporanea): installa dal checkout principale, oppure `-AllowWorktree` se è davvero voluto |
| `-Run` | il ciclo del bot (lo avvia l'attività; una seconda istanza sulla stessa cartella dati esce senza fare nulla) |
| `-Status` | modalità (config ed effettiva), armato sì/no, arresti attivi, fonti degradate e ultimi 10 eventi; sola lettura |
| `-Arm` | passo esplicito verso la chiusura vera: valida la config, scrive `mode: active`, il marker `armed.marker` (con lo SHA-256 di `ram-guard.json` e `catalog.json` in quel momento) e l'evento `armed` |
| `-Disarm` | toglie il marker e mette `mode: observe` |
| `-Stop` | crea `ram-guard.off`: il bot resta acceso ma osserva soltanto; per riprendere cancella il file |
| `-Uninstall` | toglie l'attività pianificata (un bot già avviato resta acceso: usa `-Stop`) |

**DryRun prima di tutto.** Alla prima installazione la modalità è `dryrun`: il bot misura e registra in `events.jsonl` che cosa *chiuderebbe* (`would_kill`), senza toccare nulla. Guarda `-Status` e il file per qualche giorno, poi decidi se armare. Le modalità sono `observe` (solo misura), `dryrun` e `active`. **`active` chiude processi solo dopo `-Arm`**: scrivere a mano `"mode": "active"` in `ram-guard.json` non basta, senza il marker `armed.marker` il bot gira come `dryrun` e registra un evento `skipped` con motivo `not_armed`. **Qualsiasi modifica a `ram-guard.json` o a `scripts/ram-guard/catalog.json` dopo `-Arm` disarma** (il marker non corrisponde più: anche rimettere a mano `"mode": "active"` non basta): rilancia `-Arm` dopo ogni modifica. Con `ram-guard.off` o `emergency-stop.flag` presenti, o con il marker non più valido, non chiude nulla: il controllo viene ripetuto prima di ogni processo e subito prima della chiusura forzata. Se dopo una chiusura il registro eventi non è scrivibile, il ciclo si ferma e `-Status` mostra la fonte degradata `events_unwritable`.

**Configurazione iniziale consigliata** (`scripts/ram-guard/ram-guard.recommended.json`, solo dati, versionata e coperta dalla sezione 16 del self-test): soglia alta 85% / bassa 75% (come `scripts/ram-guard/Config.ps1`), `kill_list` con 12 nomi esatti visti sul PC del proprietario il 2026-10-18 (NitroSense, NVIDIA Overlay, CrossDeviceService, CrossDeviceResume, WhatsApp.Root, PhoneExperienceHost, AMDRSSrcExt, RadeonSoftware, GooglePlayGamesServices, WidgetBoard, AcerService, AcerQAAgent), ciascuna con `min_age_min: 10` e `condition: no_window` (mai con una finestra visibile), `protect` con claude, ollama, python, dotnet, git, Ryzhuk.Assistant.Host, chrome, msedgewebview2 e node (restano protetti: solo la voce stretta per `node` della slice 2, descritta sotto, lo puo sbloccare; `claude` resta sempre protetto). Resta `mode: dryrun` e `heuristic_enabled: false`. Uso: copia il file in `%LOCALAPPDATA%\RyzhukRamGuard\ram-guard.json` (se esiste già, confrontalo prima: non sovrascrivere a mano le tue voci), guarda `-Status` e gli eventi `would_kill` per qualche giorno; armare (`-Arm`) è un passo separato ed esplicito. Il file non viene installato né copiato da nessuno script.

**Voci strette di `kill_list` (slice 2).** Oltre ai 12 nomi, il modello ha una voce (`node`, via `cmdline_contains`) che sceglie *quale istanza* chiudere senza togliere `node` dalla lista `protect`; il motore sa fare lo stesso per `claude` con `session_idle`, ma il modello NON lo abilita (vedi l'avviso sotto):
- `cmdline_contains` (testo letterale, senza distinzione maiuscole/minuscole, 6..200 caratteri, nessun carattere di controllo; sotto i 12 caratteri serve anche una `condition`; un testo contenuto nel percorso dell'eseguibile non combacia mai): la voce combacia solo se la riga di comando del processo contiene quel testo. Nel modello: `node` con `easybook\node_modules\next`, `no_window`, `min_age_min: 10`, `allow_listening: true` (il dev server di EasyBook, chiudibile con poca RAM per decisione del proprietario; ogni altro `node` resta protetto).
- `condition: session_idle` (richiede `min_age_min` >= 10): per un processo `claude` con `--session-id <uuid>` nella riga di comando, conta la scrittura PIU RECENTE tra `%USERPROFILE%\.claude\projects\*\<uuid>.jsonl` (deve essere unico) e ogni file sotto la cartella `<uuid>\` (subagenti); deve essere piu vecchia di `min_age_min` minuti. In piu il processo non deve avere discendenti vivi (tranne `conhost`) ne essere antenato del gate. Trascrizione assente, illeggibile, doppia, collegamento simbolico/giunzione, piu di 5000 file = nessuna corrispondenza (sessione attiva intatta).
- **AVVISO: `session_idle` NON e abilitato nel modello.** Una sessione `claude` ferma in attesa di un'approvazione del proprietario, di una richiesta di permesso o di un subagente lungo non mostra figli ne scritture e verrebbe chiusa mentre lavora. Per abilitarlo servono: un controllo limitato sulla coda della trascrizione (ultimo record `tool_use` senza `tool_result` = occupata), una nuova lettura di `SessionBusy` subito prima del `Kill`, e `min_age_min` di almeno 60. Senza questi tre, non aggiungere mai la voce `claude`.
- Una voce con una di queste due chiavi che combacia scavalca solo la protezione per nome (`protect`), NON quella di `Listening` (a meno di `allow_listening: true`, ammesso solo su queste voci); la lista fissa, foreground, audio, servizi, albero del gate, utente e processo del bot valgono sempre. La riga di comando serve solo al confronto: non compare mai in eventi, `-Status`, errori o motivi.
- Una chiave ripetuta nel JSON di `ram-guard.json` (anche in forma `\u` equivalente) fa **rifiutare la config** (exit 2): Windows PowerShell 5.1 terrebbe in silenzio l'ultima.

**File** (cartella `%LOCALAPPDATA%\RyzhukRamGuard`; `RYZHUK_RAMGUARD_DATA` la sposta, usata dai test):
- `ram-guard.json`: configurazione (soglie 85% alta / 75% bassa, 3 letture consecutive, massimo 6 chiusure/ora, cooldown 10 minuti per nome; `kill_list`, `protect`, livello C `heuristic_enabled` spento di default).
- `events.jsonl`: un evento per riga (`pressure_on`, `would_kill`, `killed`, `kill_failed`, `skipped`, `armed`, `refused_entry`, `degraded`…), mai riga di comando né titoli di finestra; rotazione a 5 MB, 5 file. tg-panel lo legge per la notifica Telegram.
- `state.json`: contatori (chiusure nell'ultima ora, cooldown, fonti degradate).
- `armed.marker`, `ram-guard.off`, `emergency-stop.flag`, `run.lock`: i segnali sopra. `emergency-stop.flag` è l'arresto di emergenza dell'host lato bot: l'arresto vero dell'host vive in memoria e nel database dell'host, raggiungibile solo con il token sull'API locale, e il bot non usa la rete; finché il file esiste il bot passa a `observe`. Chi lo scrive dall'host è una slice successiva, per ora si crea a mano.

**Cose da sapere.** Limite noto: gli orfani di una stessa build morta (per esempio più MSBuild/testhost paralleli) condividono lo stesso padre morto, quindi il bot non li chiude mai da solo (regola del genitore condiviso, fail-closed); vanno chiusi a mano o con una voce esplicita di `kill_list`. `conhost` non è nel catalogo e i livelli B/C non chiudono mai un orfano il cui processo padre (morto) è condiviso con un altro processo vivo; un processo che ascolta su una porta protegge anche i suoi antenati. Solo una voce esplicita di `kill_list` può riguardare `conhost`. Dopo l'avvio il bot non conosce la storia della CPU: nei primi 5 minuti tratta ogni processo come al 100% di CPU, quindi il livello B (catalogo noto) aspetta per le voci che richiedono un processo inattivo (le voci valide solo per i processi orfani e il livello A, `kill_list`, non dipendono dalla CPU), e il livello C aspetta. I fatti "a freddo" (prima lettura completa dei processi) richiedono circa 12 secondi. Un `-Run` con configurazione non valida non parte (exit 2); se la configurazione diventa non valida mentre gira, il bot non agisce finché non è corretta. Self-test: `powershell -NoProfile -File scripts/tests/ram-guard-selftest.ps1` (solo cartelle temporanee e processi finti).
