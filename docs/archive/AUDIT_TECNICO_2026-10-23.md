> Superseded (archived 2026-10-26): dated snapshot of 2026-10-23, history only; current rules: docs/ROADMAP.json
# Audit tecnico e stato reale — RyzhukAssistant

**Data snapshot:** 23 ottobre 2026  
**Repository:** `RyzhukAI/RyzhukAssistant`  
**Branch dell'audit:** `docs/ryzhukassistant-design`  
**Metodo:** lettura di README, roadmap, documentazione di processo, manifest dei progetti .NET, entry point Host, PR e commit recenti. Questo è un audit documentale e mirato, non una build eseguita in questo ambiente.

## 1. Sintesi esecutiva

Il progetto dispone già di una base considerevole. La roadmap documenta memoria di lavoro, obiettivi e piani, budget, limiti di autonomia, pannello, audit, gestione lavori di Claude Code, controlli di sicurezza, backup cifrati e modalità sicura. Il ramo principale contiene inoltre una recente integrazione del processo di sviluppo v2.

Non va avviata una riscrittura. Il lavoro prioritario è:
1. chiarire e chiudere i rischi residui di sicurezza e affidabilità del processo v2;
2. completare la ricerca/opportunità e il ciclo commerciale riutilizzando obiettivi, memoria, budget, approvazioni, audit e pannello;
3. distinguere rigorosamente capacità già operative, capacità disabilitate e requisiti solo progettati;
4. mantenere una roadmap unica e aggiornata.

## 2. Evidenze verificate

### Base applicativa
- README: soluzione Windows-first su .NET 10, con progetti Contracts, Core, Host e Tests; il progetto Host referenzia Core e Api.
- Il Core dichiara dipendenze per SQLite, protezione dei dati, crittografia, MCP, JSON Schema, Microsoft.Extensions.AI, OllamaSharp e Microsoft.Agents.AI. La presenza di una dipendenza non dimostra che ogni integrazione sia completa o abilitata.
- L'entry point Host implementa comandi per diagnostica `doctor`, backup cifrato, rotazione del token e preflight/credenziali infrastrutturali, oltre all'avvio del servizio API.
- README indica esplicitamente alcune capacità non abilitate per scelta: operazioni Windows privilegiate, merge automatico, modelli remoti, segreti e Screenpipe.

### Capacità documentate come completate nella roadmap
- Ispezione read-only del repository e integrazione controllata con Claude Code.
- Lavori di sviluppo in copia isolata, controlli richiesti, evidenze strutturate e passaggi di approvazione prima di promozione/merge.
- Memoria di lavoro, preferenze ispezionabili e ricerca semantica con ripiego deterministico.
- Obiettivi, sotto-obiettivi, dipendenze, progressi e pagina dedicata.
- Budget e contabilità con separazione tra fatturato e incassi, limiti per operazione/giorno/progetto e controllo prima delle chiamate a modelli più costosi.
- Livelli di autonomia e limiti del livello 4, che è negato quando i massimali necessari mancano o non sono leggibili.
- Ricerca web/opportunità (TASK-045) e orchestratore/registro unificato (TASK-046) risultano ancora in corso.
- Ciclo commerciale (TASK-047) risulta in corso: il riepilogo della roadmap descrive il nucleo/API e pannello/bozze, ma precisa che l'assistente non invia ancora autonomamente contatti commerciali.
- Profilo e personalità (TASK-048) risultano in corso.

### Branch e rischio di integrazione
- La branch documentale `docs/ryzhukassistant-design` è divergente: 3 commit avanti e 84 dietro `main` al momento del confronto. La PR #15 non va unita senza riallineamento e nuova verifica.
- Le branch `task/047A-FU` e `task/047B2` contengono modifiche pertinenti a opportunità, API commerciali, archivio/servizi commerciali, generazione bozze e pannello. Tuttavia risultano rispettivamente 3/6 commit avanti e 114 commit dietro `main`: non fare merge diretto né cherry-pick alla cieca. Prima confrontare i commit, verificare quali cambiamenti siano già stati integrati in main e recuperare solo le parti mancanti, con gate e revisione.
- Anche `task/EXEC2` e `task/GITHUB1` sono divergenti e molto indietro rispetto a `main`; vanno trattate come sorgenti da ispezionare, non come branch pronti da unire.

### Processo v2 e lavoro recente di Claude
- PR #16, “Process v2 integration (tasks 1-9)”, è chiusa come merge; il commit di merge rilevato è `c81458288006927c91440244d5f75e4697872c40`.
- La descrizione della PR riporta 345 test della suite `rz` e gate .NET con 8.491 test superati, 0 falliti e 40 saltati sul commit dichiarato, oltre a self-test e controlli di segreti verdi. Questi sono risultati riportati nella PR, non una nuova esecuzione effettuata durante questo audit.
- Il processo v2 introduce un demone/CLI `rz`, moduli per stato, lancio, RAM, pulizia, gate, costi, liveness, Telegram, pannello e automazione. I vecchi script devono essere ritirati uno alla volta dopo prove equivalenti.
- Il file `docs/process/MATTINA.json` mantiene decisioni e lacune aperte: la migrazione non è completamente conclusa e diversi moduli sono ancora in DRY-RUN o attendono autorizzazione del proprietario.

## 3. Rischi e blocchi da risolvere

### Priorità P0 — prima di ampliare l'autonomia
1. **Helper eseguiti dal ramo già unito:** il registro segnala che alcuni script post-merge possono eseguire helper dalla copia del ramo unito con le credenziali del proprietario. Va corretto prima di affidare a branch meno fidati ulteriori capacità di automazione.
2. **Gate finale del processo v2:** il registro riporta che il gate completo sull'albero finale è stato interrotto due volte per memoria libera insufficiente. Occorre un'esecuzione completa e documentata sullo stato finale, senza dichiarare verde il risultato in assenza di evidenza.
3. **Residui guard-git:** sono documentate lacune su variabili d'ambiente, script che eseguono comandi costruiti, alcuni casi di push e copertura dei test. La protezione non deve essere considerata completa; mantenere la regola di sicurezza sul push verso main e le approvazioni indipendenti.
4. **Self-test/controlli rossi noti:** `auto1-selftest` ha casi falliti segnalati, `check-instruction-drift.ps1` fallisce anche sulla base e altri controlli sono saltati o non inclusi nel repository. Classificare ciascun caso come bug, test obsoleto o falso positivo e risolverlo o documentare esplicitamente il motivo.

### Priorità P1 — completamento del processo operativo
5. **Pubblicazione PR:** `publish-main-pr.ps1` non cattura correttamente l'URL stampato da `gh pr create`; è documentato un workaround manuale. Correggere e coprire con self-test.
6. **Moduli v2 ancora non armati:** RAM, Telegram, lancio e automazione risultano in DRY-RUN; il watchdog non è stato registrato. Non abilitarli in massa: attivare un modulo alla volta dopo test, revisione e autorizzazione specifica.
7. **Pannello:** il registro segnala che il pannello del processo v2 non è stato ancora provato nel browser reale. La roadmap precedente riporta test browser su componenti diversi: non considerarli prova del nuovo pannello v2.
8. **Lacune dei moduli rz:** sono elencati collector RAM mancante, wrapper non commutato, controllo incompleto del livello comando, fonti costi vuote e altri residui. Allineare codice, test e documentazione prima di ritirare gli script esistenti.
9. **Sessione pannello:** USE1 è ancora in corso e il registro segnala una revisione di sicurezza pendente per la gestione delle sessioni. Non trattare il flusso di accesso semplificato come completato finché non passa la revisione.

### Priorità P2 — autonomia commerciale e crescita
10. **TASK-045:** completare ricerca web e opportunità con fonti, provenienza, confidenza, protezione SSRF e distinzione tra fatti e ipotesi.
11. **TASK-046:** completare orchestrazione e registro unificato, evitando doppioni tra agenti, missioni, lavori e processi v2.
12. **TASK-047:** completare il ciclo commerciale a fasi: ricerca/qualificazione e CRM persistente; bozze e approvazioni; un canale autorizzato con opt-out e limiti; risposte e follow-up; conversioni, incassi e costo acquisizione. L'invio autonomo va abilitato solo quando esiste una policy esplicita per canale, destinatario e limiti.
13. **TASK-048:** completare profilo/personalità senza permettere che superino le policy e i permessi del proprietario.
14. **EXEC2 e MCP1:** fallback tra esecutori e client MCP con allowlist/versioni bloccate risultano ancora da fare nella roadmap.

## 3A. Azione di tracciamento aperta
- Issue #18: [SECURITY — eseguire gli helper post-merge dalla versione pre-merge verificata](https://github.com/RyzhukAI/RyzhukAssistant/issues/18). L'issue formalizza la lacuna `SEC-POSTMERGE-HELPER`, richiede test negativi per `close-task.ps1` e `cloud-merge.ps1`, revisione di sicurezza indipendente e prove sul commit. È aperta e non va considerata risolta.
- Il registro `docs/process/MATTINA.json` contiene ulteriori decisioni del proprietario (attivazione telemetria/statusLine, armamento moduli, watchdog, modelli agenti, prezzi e pilota Task 9). Non ho modificato queste impostazioni né armato automazioni: richiedono decisioni o consenso esplicito e vanno gestite una per volta.
- Altri problemi da trattare dopo la sicurezza: parsing dell'URL PR in `publish-main-pr.ps1`, residui dei self-test, pannello v2 non verificato nel browser, fonti costo vuote, collector RAM mancante e guard-git incompleto. Sono riportati nel registro operativo e richiedono modifiche testate, non una semplice modifica della documentazione.

## 4. Piano operativo raccomandato

### Fase A — stabilizzare e rendere verificabile
- Chiudere le lacune P0 del processo v2.
- Eseguire il gate completo finale quando il PC dispone di memoria sufficiente; registrare commit, comando, esito, test superati/falliti/saltati e revisori.
- Riparare il flusso di pubblicazione PR e i self-test rossi.
- Risolvere la revisione della sessione pannello e verificare l'interfaccia in un browser reale.
- Non armare tutti i moduli contemporaneamente.

### Fase B — completare il nucleo di autonomia
- Collegare obiettivi, missioni, memoria, agenti, stato, budget e audit a un solo registro coerente.
- Verificare ripresa dopo riavvio, timeout, stop d'emergenza, errori provider e limiti di spesa.
- Definire una matrice dei permessi per ogni azione esterna: ricerca, preparazione bozza, invio, acquisto, pubblicazione, merge e modifica di policy.

### Fase C — motore commerciale
- Usare EasyBook come primo caso, ma mantenere il motore riutilizzabile per altri prodotti.
- MVP 1: ricerca e qualificazione con fonti, deduplicazione, CRM e report, senza invii.
- MVP 2: messaggi personalizzati in bozza e coda di approvazione.
- MVP 3: un canale di contatto autorizzato con limiti, log, soppressione/opt-out e verifica dell'esito.
- MVP 4: gestione risposte, follow-up, appuntamenti, conversioni e ricavi incassati.
- MVP 5: autonomia limitata alle azioni abilitate da policy e budget.
- Misurare clienti paganti, incassi, margine, costo acquisizione, tempo impiegato e conversione per canale.

### Fase D — miglioramento continuo
- Aggiungere fallback esecutori, MCP e altri moduli solo dopo prove di sicurezza e costo/beneficio.
- Ogni requisito deve avere stato, file responsabili, dipendenze, test di accettazione, rischi e costi una tantum/ricorrenti.
- Aggiornare roadmap e documentazione nella stessa unità di lavoro che cambia lo stato implementativo.

## 5. Regole di collaborazione con Claude e GitHub

- Prima di assegnare un lavoro, verificare branch, commit recenti, PR e modifiche già presenti.
- Non duplicare moduli o piani già realizzati.
- Un task deve dichiarare file autorizzati, file vietati, test richiesti, prove, rollback e responsabile della revisione.
- Non eseguire helper scritti da un ramo non fidato con credenziali proprietario senza una revisione esplicita.
- Non usare merge automatico come scorciatoia per gate mancanti.
- Un risultato documentato come completato deve avere un commit verificabile e prove pertinenti.

## 6. Limiti dell'audit

Questo documento sintetizza le evidenze disponibili in README, roadmap, entry point Host, manifest Core/Host, PR #16 e `docs/process/MATTINA.json`. Non equivale a una revisione completa di ogni file sorgente, né a una build o test eseguiti da questo ambiente. Le attività classificate come completate nella roadmap vanno confermate tramite test/evidenze quando diventano dipendenze di una nuova funzione.

## 7. Prossima azione concreta

**Prima:** affrontare i rischi P0 del processo v2 e completare il gate finale documentato.  
**Poi:** chiudere TASK-045/046/047 in ordine di dipendenza, costruendo il ciclo commerciale sopra memoria, obiettivi, budget, approvazioni e audit già esistenti.  
**Non fare ora:** riscrivere la memoria, il budget, il pannello o l'orchestratore senza dimostrare che i moduli presenti non soddisfano il requisito.
