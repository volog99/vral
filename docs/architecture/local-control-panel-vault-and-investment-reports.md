# RyzhukAssistant — Pannello locale, credenziali e richieste di investimento

Stato: specifica di prodotto e sicurezza; non è una dichiarazione che la UI o tutte le funzioni siano già implementate.

## Obiettivo

Il pannello di controllo locale è il punto unico dal quale il proprietario:
- gestisce gli account e le integrazioni autorizzate;
- inserisce e revoca credenziali senza metterle in chat o nei repository;
- concede permessi distinti per servizio, azione e finalità;
- imposta budget, limiti e scadenze;
- esamina richieste di nuovi servizi, software o hardware;
- confronta risultati reali, costi e miglioramenti misurati.

Il pannello e il vault devono funzionare sul PC locale. Nessun segreto deve essere inviato a GitHub, Cloudflare, Hetzner o ai log dell'applicazione. Un server remoto non deve poter leggere il vault locale.

## Categorie del vault

1. Provider AI e chiavi API.
2. Email e servizi di comunicazione.
3. Social network e piattaforme di pubblicazione.
4. GitHub e strumenti di sviluppo.
5. Cloudflare, domini, DNS e certificati.
6. SSH e infrastruttura.
7. Servizi cloud, storage e database.
8. Pagamenti: identificatore del metodo di pagamento, provider, limiti, valuta e stato di autorizzazione.
9. Altri account e integrazioni.

Ogni record contiene metadati non segreti (nome, categoria, servizio, scopo, titolare, data di creazione/scadenza, stato, permessi, limiti, note) e un riferimento al segreto conservato nel vault cifrato. L'interfaccia maschera il valore per impostazione predefinita; la visualizzazione temporanea richiede riautenticazione e viene registrata senza registrare il valore.

## Requisiti di sicurezza non negoziabili

- Vault locale cifrato con chiave protetta dal sistema operativo (Windows DPAPI/Credential Manager; su altri sistemi integrazione con keychain/secret service appropriato). Non considerare un semplice file con permessi 0600 come cifratura.
- Sblocco esplicito del proprietario, blocco automatico configurabile e possibilità di bloccare subito.
- Nessun segreto in Git, backup non cifrati, prompt, crash dump, telemetria o log.
- Non sincronizzare segreti con server remoti. Se in futuro si abilita un backup, deve essere cifrato end-to-end e attivato esplicitamente.
- Accesso per capacità: una credenziale è disponibile solo al connettore che ne ha bisogno; non esporre un elenco di segreti al modello AI.
- Separare lettura, invio/pubblicazione, modifica account, spesa e amministrazione. Permessi minimi per impostazione predefinita.
- Registrare chi/che cosa ha usato una credenziale, quale azione è stata eseguita, esito e identificativo del record; mai il valore segreto.
- Revoca rapida, rotazione, scadenze e avvisi.
- Le azioni distruttive, gli aumenti di budget e gli impegni finanziari richiedono conferma del proprietario.
- Credenziali non possono essere utilizzate per aggirare MFA, limiti del provider, condizioni di servizio o controlli di sicurezza.

## Pagamenti e carte

Preferire token del provider, carte virtuali dedicate, massimali e limiti per transazione. Memorizzare solo gli identificatori e le autorizzazioni necessari. Non archiviare CVV, PIN, codici monouso o dati completi della carta in un vault generico. Il proprietario inserisce i dati direttamente nell'interfaccia ufficiale del provider quando necessario; l'assistente riceve soltanto il metodo di pagamento autorizzato e i limiti applicabili. Nessun acquisto o trasferimento deve essere nascosto o effettuato per superare i limiti.

## Richiesta di nuovo servizio

Quando il Goal Engine identifica una dipendenza mancante, crea una richiesta con:
- problema concreto e obiettivo collegato;
- servizio/risorsa proposti e alternative gratuite o già disponibili;
- costo una tantum, costo mensile/annuale, tasse e costi variabili;
- permessi e dati a cui il servizio avrebbe accesso;
- beneficio atteso, ipotesi, probabilità/confidenza e fonte delle stime;
- piano di test, durata della prova, criterio di successo e condizione di arresto;
- costo massimo autorizzato, piano di disattivazione e possibilità di rollback.

Stati: proposta → in revisione → approvata/rifiutata → configurazione guidata → test → attiva → riesame/scadenza. La proposta non attiva automaticamente abbonamenti o pagamenti.

## Report per hardware dedicato o capacità AI

Il report deve confrontare almeno: continuare con hardware attuale, ottimizzare software/modelli, noleggiare temporaneamente capacità, acquistare hardware. Deve dichiarare quando non ci sono dati sufficienti.

Ogni proposta include:
1. Carico di lavoro che oggi è limitato (latenza, memoria, throughput, contesto, concurrency o costo per task).
2. Baseline misurata sul sistema corrente con data, modello, versione, quantizzazione, prompt/test set e configurazione.
3. Benchmark comparabile sul candidato, distinguendo dati misurati da stime del produttore o ipotesi.
4. Miglioramento assoluto e percentuale su metriche pertinenti: token/s, tempo al primo token, latenza p50/p95, attività completate per ora, tasso di errore, qualità del risultato, RAM/VRAM utilizzata e costo per attività riuscita.
5. Beneficio operativo ed economico atteso; costi totali inclusi hardware, energia, rete, manutenzione, licenze e costo opportunità.
6. Periodo di ammortamento e scenari prudente/base/ottimistico, con ipotesi esplicite.
7. Compatibilità con software, alimentazione, spazio, raffreddamento e manutenzione.
8. Rischi, alternative, criterio misurabile di successo, piano di prova e criterio di stop.
9. Raccomandazione: non acquistare / ottimizzare prima / testare a noleggio / acquistare, con livello di confidenza.

Non dichiarare un miglioramento come fatto se deriva solo da una scheda tecnica o da una stima. Se non è possibile benchmarkare un candidato, il report deve etichettare la previsione come non verificata. L'acquisto resta subordinato all'approvazione del proprietario.

## Roadmap di implementazione

### Fase 1 — Sicurezza del vault
- Revisione dell'implementazione credenziali esistente.
- Storage cifrato con protezione OS, schema versionato, migrazione sicura e test.
- Nessun segreto nei log; test di redazione, revoca e blocco.
- Distinguere i segreti dal catalogo dei metadati.

### Fase 2 — UI locale
- Dashboard stato/sicurezza.
- Catalogo credenziali con ricerca e categorie.
- Modulo aggiungi/modifica/revoca, permessi e scadenze.
- Scheda per connettore con stato della connessione e test non distruttivo.
- Storico audit e gestione delle autorizzazioni.
- Binding solo a loopback per impostazione predefinita; nessuna esposizione pubblica.

### Fase 3 — Richieste e budget
- Form di richiesta servizio con costo, scopo, permessi, rischio e piano di rollback.
- Approvazione esplicita, limiti di budget e scadenza.
- Registro finanziario locale e riconciliazione con evidenze reali.

### Fase 4 — Report hardware
- Harness benchmark ripetibile e baseline salvate localmente.
- Confronto modelli/hardware su task rappresentativi.
- Report con misure, stime chiaramente separate, ROI e raccomandazione.
- Nessun acquisto automatico.

## Criteri di accettazione

- Nessuna credenziale è inviata a servizi remoti dal solo fatto di essere salvata.
- La UI mostra valori mascherati per default.
- I test verificano che log, errori e audit non contengano segreti.
- Un connettore non può leggere credenziali di altri connettori senza permesso esplicito.
- Tutte le spese sono vincolate da limiti e registrate.
- Ogni richiesta di investimento presenta alternative, costi completi, metriche e incertezza.
- Una raccomandazione hardware distingue sempre misurazioni reali e stime.
- L'interfaccia resta in locale e non richiede un servizio cloud a pagamento per funzionare.
