# Chiudere i buchi e accelerare la memoria totale

Data: 2026-11-01 · Stato: ricerca consegnata (proposta, nulla di implementato) · Autore: subagente di ricerca per Carlo (coordinatore)

Domanda: per la memoria personale locale dell'owner (design in
`docs/superpowers/specs/2026-10-31-memoria-unica-design.md`, regole O1-O10, requisiti MU-01…MU-119), quali valori o dati
non si registrano ancora, anche se non servono ogni giorno ma per sicurezza o per un uso futuro? E come si struttura la
memoria per registrare tutto e, insieme, cercare in fretta, correggere in modo mirato, confrontare e verificare?

Fonti: sei note di ricerca in `docs/research/research_notes/Memoria totale buchi e velocità/`, i rapporti precedenti
`Memoria totale classificazione e conoscenza.md` e `Memoria misure numeriche e andamenti.md`, e il documento unico
consultato solo per ricerca mirata. L'archivio `C:\RyzhukArchivio` non è stato letto. Il rapporto non contiene valori
segreti. Le affermazioni a bassa fiducia hanno l'etichetta **(fiducia bassa)**.

**In breve.** Il design copre già bene le fonti AI, le cartelle di `~/.claude`, il prodotto, git, Telegram e il
registro del PC senza amministratore. I buchi che restano sono di tre tipi.

- **Archivi del sistema e dei servizi che si cancellano da soli**, a finestra di tempo o a tetto di dimensione:
  - finestre di ore o giorni: BAM 7 giorni, Defender 15 giorni, SRUM circa 30 giorni, log di sicurezza di Google 28
    giorni e di GitHub 90 giorni;
  - tetti di dimensione: canali EventLog da 1 MB, cronologia PSReadLine a 4.096 comandi, `~/.claude.json` con 5 soli
    backup.
- **Il contesto che spiega una sessione:** versioni degli strumenti, schemi MCP, digest dei modelli Ollama,
  intestazioni HTTP dei fornitori, esiti delle modifiche.
- **Il mondo fuori dal PC:** scadenze legali (fatture elettroniche, log SPID) e rischi di perdere un account inattivo.

Sulla struttura la richiesta dell'owner del 2026-11-01 decide l'impianto: **il grezzo resta byte identico a come è
stato salvato**. Si aggiunge una **mappa del grezzo**, cioè un indice per giorno con file, fonte, ora, dimensione, hash,
catena di versioni e offset di ogni messaggio. Ogni dato derivato cita file, offset e lunghezza. Tutto il resto (copia
compressa a segmenti, indici FTS a shard annuali, Parquet per i numeri, vettori selettivi) è una copia in più,
ricostruibile. Vanno corretti prima del primo sigillo:

- il profilo hash del Merkle: RFC 9162 usa SHA-256, i manifest usano SHA-512;
- il criterio di MU-10: oggi comprime dopo 30 giorni, il default proposto è nessuna compressione finché basta il disco;
- `~/.claude.json` e i `.heapsnapshot`.

## Sintesi

Il design attuale cattura **quello che le applicazioni scrivono nei propri file**. Perde invece **quello che il
sistema operativo e i servizi tengono in buffer circolari o con scadenza**, e **il contesto con cui ogni byte è stato
prodotto**. Le perdite più rapide si misurano in ore:

- intestazioni HTTP delle risposte dei fornitori, mai presenti nelle trascrizioni;
- `shell-snapshots` di Claude Code, cancellati all'uscita pulita;
- cronologia delle notifiche di Android, 24 ore;
- cache DNS.

Poi in giorni:

- BAM circa 7 giorni;
- `wlanreport` 3 giorni;
- sleep study da 3 a 7 giorni;
- cronologia di Defender 15 giorni.

Infine in settimane: SRUM circa 30 giorni, log di sicurezza di Google 28 giorni, di Microsoft circa 30 e di GitHub 90.

Una seconda famiglia non scade a tempo ma **a tetto di dimensione**. Su un PC di sviluppo molto attivo questi tetti si
riempiono in poche ore:

| Archivio | Tetto |
|---|---|
| Canali EventLog | 1 MB |
| Log del firewall | 4 MB |
| PCA | 2-4 MB |
| RecentDocs | 149 voci |
| PSReadLine | 4.096 comandi |
| Prefetch | 8 esecuzioni per circa 1.024 file |
| `file-history` | 100 checkpoint |
| `~/.claude.json` | 5 backup |

La terza famiglia è **stabile ma non ancora fotografata**: attività pianificate, servizi, certificati radice, profili
Wi-Fi, dispositivi USB, variabili d'ambiente, pacchetti e lockfile. Per questa basta una fotografia giornaliera con
le differenze.

Per la velocità i numeri dicono che il collo di bottiglia non è l'hash. Lo SHA-512 del giorno richiede meno di 1 s.
Il collo di bottiglia è la **ricostruzione degli indici**: un indice trigram FTS5 si costruisce a circa 80 s per GB in
un solo thread, quindi circa 9 ore per 400 GB e circa 22 ore per 1 TB
([ai-session-search](https://docs.rs/crate/ai-session-search/latest/source/src/trigram_index.rs)). Da qui tre scelte:

- **shard per anno**, ricostruiti in parallelo, con il solo shard caldo scritto in modo incrementale;
- **numeri in Parquet letti da DuckDB**, da 3-8 a 30-50 volte più veloce di SQLite sulle scansioni
  ([VLDB 2022](https://vldb.org/pvldb/volumes/15/paper/SQLite:%20Past,%20Present,%20and%20Future));
- **vettori solo per una parte scelta**. Incorporare tutto vorrebbe dire 100-400 milioni di frammenti, oltre la
  memoria di qualsiasi indice in RAM su 32 GB.

## Inventario dei buchi per urgenza di perdita

Legenda delle colonne:

- **Admin:** sì se servono diritti di amministratore o una copia VSS (istantanea di volume di Windows).
- **Conservazione:** quanto tiene la fonte da sola.
- **Privacy:** il rischio se il dato esce dal PC (A alto, M medio, B basso).
- **Fase:** quella proposta.

Le voci che il design copre già non compaiono. Dove una voce estende un requisito esistente, il requisito è citato.

### Si perde in ore

| Cosa | Perché serve | Dove | Admin | Conservazione | Privacy | Fase |
|---|---|---|---|---|---|---|
| Intestazioni HTTP delle risposte dei fornitori: `request-id`, id di organizzazione e workspace, intestazioni di rate limit, `retry-after` ([rate limits](https://platform.claude.com/docs/en/api/rate-limits), [API overview](https://platform.claude.com/docs/en/api/overview)) | Ticket di supporto; prova di quale workspace ha pagato; analisi dei 429 | Solo sul filo: non sono nelle trascrizioni; serve il proxy di MU-108, che deve salvare anche le intestazioni, non solo i corpi | no | 0: perse subito | M (gli id di account vanno trattati come dati personali) | 2 (MU-108); in fase 1 l'id della richiesta arriva via OTel |
| Eventi OpenTelemetry di Claude Code ([monitoring](https://code.claude.com/docs/en/monitoring-usage)) | Costo e token per richiesta, cache 5 min contro 1 h, `api_error`, compattazioni, cambi di modello dei sub agenti, origine di ogni decisione su uno strumento, hook e plugin caricati, `retention_sweep` | `CLAUDE_CODE_ENABLE_TELEMETRY=1` più un esportatore su file o un collettore locale | no | 0 se non si accende | M (`OTEL_LOG_TOOL_DETAILS` porta i comandi Bash) | 1 |
| `shell-snapshots` di Claude Code (alias, funzioni, opzioni applicate a ogni comando) ([.claude](https://code.claude.com/docs/en/claude-directory)) | Riprodurre esattamente l'ambiente di un comando | `~/.claude/shell-snapshots` | no | Cancellati all'uscita pulita: la scansione ogni 10 minuti di MU-99 può mancarli | A (possono contenere variabili con token) | 1 (correzione a MU-99: copia alla creazione) |
| Scratchpad di sessione e immagini incollate ([.claude](https://code.claude.com/docs/en/claude-directory)) | File di lavoro e allegati della sessione | `%TEMP%\claude\<progetto>\<sessione>\scratchpad\` e immagini nella cartella temporanea | no | Il sistema può svuotarli al riavvio | M | 1 (estende MU-99) |
| Schemi MCP (`tools/list`) e versioni dei server | Sapere quali strumenti vedeva il modello in quella sessione | Risposta del server MCP all'avvio, evento OTel `mcp_server_connection` | no | 0 | B | 1 |
| Ollama: tag → digest del manifest e parametri effettivi per richiesta | Lo stesso tag può puntare a pesi diversi dopo un `pull` | API locale di Ollama e manifest su disco | no | Il tag si riscrive al `pull` | B | 1 (estende MU-14) |
| Cache DNS | Quali domini ha contattato il PC | `Get-DnsClientCache` campionato ogni minuto; la fedeltà piena richiede il canale ETW DNS-Client | no (campione) / sì (ETW) | Minuti | M | 1 campione, 2 ETW |
| Appunti in ActivitiesCache ([inversecos](https://inversecos.com/2022/05/how-to-perform-clipboard-forensics.html)) | Contenuto copiato | `ActivitiesCache.db` | no | Circa 12 h | A | **resta spento** (TOT D5, MU-18) |
| Cronologia delle notifiche di Android ([AOSP](https://source.android.com/docs/core/display/notification-history?hl=en)) | Avvisi di banca, codici, chiamate perse | Telefono, solo tramite l'app companion | no | 24 h | A (codici OTP) | 2 (estende MU-112 con cadenza giornaliera) |

### Si perde in giorni

| Cosa | Perché serve | Dove | Admin | Conservazione | Privacy | Fase |
|---|---|---|---|---|---|---|
| BAM (ultima esecuzione per programma) ([it-connect](https://www.it-connect.tech/forensic-windows-part-5-analyzing-bam-and-dam/)) | Prova di esecuzione | Hive SYSTEM | sì | Circa 7 giorni | B | 2 |
| `wlanreport` e `Wifi.etl` ([Elcomsoft ProgramData](https://blog.elcomsoft.com/2026/03/windows-file-system-artefacts-under-cprogramdata/)) | Disconnessioni, reti viste | `powercfg`/`netsh` | sì | 3 giorni, circolare | M | 2 |
| Sleep study ([elevenforum](https://www.elevenforum.com/t/generate-sleep-study-report-in-windows-11.8298/latest)) e batteria ([Microsoft Q&A](https://learn.microsoft.com/en-us/answers/a/6524083)) | Sonno e risveglio, consumo, degrado della batteria | `powercfg /sleepstudy`, `/batteryreport` | in parte | Sleep study da 3 a 7 giorni, analisi della batteria 14 giorni | B | 1 dove gira da utente, altrimenti 2 |
| Cronologia di rilevamento di Defender ([usekudu](https://usekudu.com/cleaners/system-defender-scan-history), **fiducia bassa**: fonte secondaria) | Cosa ha bloccato l'antivirus | `ProgramData\Microsoft\Windows Defender\Scans\History`, MPLog | sì | 15 giorni (`ScanPurgeItemsAfterDelay`) | M | 2 |
| UsageStats grezzi di Android ([UsageStatsManager](https://developer.android.com/reference/android/app/usage/UsageStatsManager)) | Uso delle app al minuto | Telefono | no (permesso speciale) | Pochi giorni al dettaglio pieno (**fiducia bassa**) | M | 2 |

### Si perde in settimane o mesi

| Cosa | Perché serve | Dove | Admin | Conservazione | Privacy | Fase |
|---|---|---|---|---|---|---|
| SRUM: byte di rete ed energia per app ([Elcomsoft SRUM](https://blog.elcomsoft.com/2025/08/analyzing-the-windows-srum-database/)) | Quale programma ha mandato dati e quanti | `SRUDB.dat` (bloccato a sistema acceso) | sì (VSS) | Circa 30 giorni | M | 2 (copia VSS settimanale o giornaliera) |
| Reliability Monitor ([flamingo](https://www.flamingo.run/blog/windows-reliability-monitor)) | Crash, installazioni, aggiornamenti in una linea temporale | WMI `Win32_ReliabilityRecords` | no | 28 giorni (**fiducia bassa**: una sola fonte; «1 anno» non confermato) | B | 1 |
| Attività di sicurezza di Google ([Google](https://support.google.com/accounts/answer/6076895)) | Accessi, dispositivi nuovi, cambi di password | Account Google | no | 28 giorni | M | 1 (promemoria settimanale) |
| Accessi all'account Microsoft ([Microsoft Q&A](https://learn.microsoft.com/en-us/answers/a/37639), **fiducia bassa**) | Come sopra | Account Microsoft | no | Circa 30 giorni | M | 1 (promemoria settimanale) |
| Health Connect ([Android](https://developer.android.com/guide/health-and-fitness/health-connect/develop/read-data)) | Dati di salute | Telefono | no | Un'app legge solo 30 giorni prima del primo permesso, se non ha `PERMISSION_READ_HEALTH_DATA_HISTORY` | A | 2 (chiedere subito il permesso storico) |
| Log di sicurezza di GitHub ([GitHub](https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/reviewing-your-security-log)) | Token creati, accessi, chiavi aggiunte | API o pagina dell'account | no | 90 giorni | M | 1 (export mensile) |
| Log delle GitHub Actions ([GitHub](https://docs.github.com/en/organizations/managing-organization-settings/configuring-the-retention-period-for-github-actions-artifacts-and-logs-in-your-organization)) | Cosa ha girato in CI | GitHub | no | 90 giorni di default (massimo 400 per i repo privati) | B | 2 (estende MU-20; si scarica senza avviare nulla, DEC-033) |
| Risposte salvate e log di abuso di OpenAI ([OpenAI](https://developers.openai.com/api/docs/guides/your-data)) e dati lato Anthropic ([Anthropic](https://platform.claude.com/docs/en/build-with-claude/api-and-data-retention)) | Promemoria: il fornitore non è un archivio | Fornitori | no | Circa 30 giorni; alcuni contenuti segnalati fino a 2 anni | — | nessuna azione, solo regola |
| Cronologia di Google Maps, ora solo sul telefono ([Google](https://support.google.com/maps/answer/14169818), [TechRadar](https://www.techradar.com/phones/youve-got-more-time-the-great-google-maps-timeline-switch-gets-a-new-deadline-date)) | Dove è stato l'owner | Telefono (non più sul cloud) | no | Auto-eliminazione a scelta; persa se si cambia telefono senza backup | A | 2 (export mensile dal telefono) |
| Auto-eliminazione di Google a 18 o 36 mesi ([9to5google](https://9to5google.com/2020/06/24/google-auto-delete-history/), **fiducia bassa**: fonte del 2020) | Cronologia web e YouTube | Account Google | no | 18 mesi di default per gli account nuovi | M | 1 (estende MU-105: la regola si osserva) |
| Log degli accessi SPID dell'identity provider ([AgID](https://www.agid.gov.it/sites/default/files/repository_files/spid-avviso-n41-integrazione_ll.gg_._openid_connect_in_spid.pdf)) | Prova di chi ha usato l'identità digitale | Identity provider | no | 24 mesi | M | 1 (promemoria trimestrale) |
| File XML delle fatture elettroniche nell'area dell'Agenzia delle Entrate ([Provv. 24/02/2024 n. 105669](https://www.dirittobancario.it/wp-content/uploads/2024/03/Provvedimento-AE-24-febbraio-2024-n.-105669.pdf)) | Spese, garanzie, dichiarazione | Fatture e corrispettivi | no | Fino al 31 dicembre del secondo anno successivo, salvo adesione al servizio di consultazione | B | 1 (scarico annuale con promemoria) |
| Copie dei documenti bancari ([art. 119 TUB](https://www.studiocataldi.it/articoli/36394-il-diritto-di-copia-dei-documenti-bancari.asp)) | Estratti conto e contratti | Banca | no | Diritto di copia per 10 anni | A | 2 (MU-109 o export manuale) |

### Si perde quando si riempie un tetto di dimensione

| Cosa | Perché serve | Dove | Admin | Tetto | Privacy | Fase |
|---|---|---|---|---|---|---|
| Canali EventLog ([Microsoft](https://learn.microsoft.com/intune/configmgr/protect/tech-ref/bitlocker/about-event-logs)): Security a 20 MB ([Microsoft](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-eventlogservice#specifymaximumfilesizesecuritylog)), molti canali operativi a 1 MB | Il registro del PC di MU-18 legge solo ciò che c'è ancora | `wevtutil` | lettura no per molti canali; ingrandirli sì | 1-20 MB, sovrascrittura | M | 1 la lettura frequente; 2 l'ingrandimento a 64-256 MB e l'accensione di TaskScheduler, DriverFrameworks-UserMode, DNS-Client, PrintService, CAPI2 (nomi da verificare con `wevtutil el`) |
| Log del firewall ([Microsoft](https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/windows-firewall/configure-the-windows-firewall-log)) | Connessioni bloccate e consentite | `pfirewall.log` | sì | Spento di default, 4 MB se acceso | M | 2 (acceso a 20-32 MB) |
| PCA, Program Compatibility Assistant ([Sygnia](https://www.sygnia.co/?p=133)) | Esecuzioni su Windows 11 22H2 e successivi | `C:\Windows\appcompat\pca` | sì | 2-4 MB a rotazione | B | 2 |
| Prefetch ([Elcomsoft C:\Windows](https://blog.elcomsoft.com/2026/03/investigating-windows-file-system-artifacts-under-cwindows/)) | Ultime 8 esecuzioni per programma | `C:\Windows\Prefetch` | sì | Circa 1.024 file da 8 orari | B | 2 (copia giornaliera: `dotnet`, `git` e `pwsh` riempiono gli 8 orari in fretta) |
| PSReadLine ([GitHub issue](https://github.com/PowerShell/PSReadLine/issues/1309)) | Ogni comando PowerShell scritto a mano | `ConsoleHost_history.txt` | no | 4.096 comandi | A (token scritti a mano) | 1 (lettura della coda ogni 5-15 minuti, scansione segreti di MU-26) |
| HKCU: UserAssist, RunMRU, TypedPaths, WordWheelQuery, RecentDocs, OpenSave/LastVisited, ShellBags, MUICache, Terminal Server Client, MountPoints2, Run ([Cyber Triage](https://www.cybertriage.com/blog/windows-registry-forensics-cheat-sheet-2026/)) | File aperti, cartelle visitate, ricerche, desktop remoti, dischi collegati | Registro utente letto dal vivo | no | RecentDocs 149 voci; le MRU sono liste corte | M | 1 (esportazione ogni ora con differenze) |
| Recent `*.lnk` e Jump List | File aperti per programma | `%APPDATA%\Microsoft\Windows\Recent` | no | Tetto per lista | M | 1 (ogni 5-15 minuti) |
| Schede di Blocco note, anche non salvate ([CybersecurityNews](https://cybersecuritynews.com/windows-11-forensic-artifacts/)) | Appunti scritti e mai salvati | `...WindowsNotepad_8wekyb3d8bbwe\LocalState\TabState` | no | Finché la scheda resta aperta | A | 1 con etichetta AMBER e scansione segreti (decisione B6) |
| Notifiche di Windows ([Velociraptor](https://docs.velociraptor.app/exchange/artifacts/pages/windows.forensics.notificationsdatabase)) | Avvisi e codici ricevuti | `wpndatabase.db` (SQLite) | no | Cancellate alla chiusura dell'avviso | A | 1 (copia ogni ora tramite API di backup SQLite) |
| `file-history` di Claude Code ([.claude](https://code.claude.com/docs/en/claude-directory)) | Lo stato del file prima di ogni modifica | `~/.claude/file-history` | no | 100 checkpoint | M | 1 (già in MU-99; da verificare che la cattura avvenga prima del 101°) |
| `~/.claude.json`: stato dell'app, server MCP personali, decisioni di fiducia sui progetti ([.claude](https://code.claude.com/docs/en/claude-directory)) | Come era configurato Claude Code in quel giorno | Profilo utente, fuori da `~/.claude`, più `backups/` | no | 5 backup | A (dati di account e OAuth) | 1 (correzione a MU-99 e alla copia di emergenza) |
| Registro chiamate e export di WhatsApp ([tenorshare](https://www.tenorshare.com/whatsapp-tips/whatsapp-export-more-than-40000-messages.html), **fiducia bassa**) | Chiamate, chat | Telefono | no | Registro chiamate circa 500 righe (blog); export WhatsApp con limite di 40.000 messaggi, 10.000 con i media | A | 2 |

### Non si perde, ma nessuno lo fotografa

Fotografia giornaliera più differenze. Quasi tutto si legge da utente. Estende MU-107, che oggi copre disco, orologio e
programmi installati.

| Cosa | Perché serve | Dove | Admin | Privacy | Fase |
|---|---|---|---|---|---|
| Attività pianificate, servizi, chiavi Run, cartelle di avvio, sottoscrizioni WMI permanenti | Persistenza di malware; «cosa parte da solo» | `Get-ScheduledTask`, `Win32_Service`, `root\subscription` | in parte | B | 1 |
| Archivi dei certificati, CA radice comprese | Una CA radice estranea intercetta HTTPS | `Cert:\CurrentUser`, `Cert:\LocalMachine` | no | B | 1 |
| `hosts`, proxy di sistema, profili di rete (NetworkList), profili Wi-Fi (solo i nomi; le chiavi vanno in Segreti) | Reindirizzamenti, reti a cui il PC si è collegato | Registro e `Wlansvc\Profiles` | in parte | M | 1 |
| Dispositivi USB, `setupapi.dev.log`, monitor, stampanti, BIOS | Quale disco o chiavetta è stato collegato e quando | USBSTOR, `C:\Windows\inf` | sì per una parte | B | 1 il PnP da utente, 2 i log |
| Amcache e Shimcache | Programmi visti dal sistema, con hash | `Amcache.hve`, hive SYSTEM | sì | B | 2 |
| BITS (`qmgr.db`), WER, minidump, log di Windows Update, CBS, Panther ([Elcomsoft ProgramData](https://blog.elcomsoft.com/2026/03/windows-file-system-artefacts-under-cprogramdata/)) | Download nascosti, crash, aggiornamenti | `ProgramData`, `C:\Windows` | sì | M (i dump possono contenere segreti) | 2 |
| Manifest dell'ambiente: nomi delle variabili più lo SHA-256 dei valori (mai i valori); liste di winget, pip, npm, dotnet; estensioni di VS Code; impostazioni del Terminale; profili di PowerShell; WSL; digest Docker; manifest Ollama | «Funzionava ieri»: cosa è cambiato nell'ambiente | Comandi da utente | no | B con il solo hash | 1 (ogni giorno e a ogni gate) |
| Toolchain per sessione: versione di Claude Code (`app.version` è spento di default, `OTEL_METRICS_INCLUDE_VERSION`), plugin con versione e `.trash`, skill, hook, hash delle impostazioni effettive, hash di ogni file di istruzioni (`CLAUDE.md`, `AGENTS.md`, regole, agenti, `SKILL.md`) ([monitoring](https://code.claude.com/docs/en/monitoring-usage)) | «Quale versione del brief e degli strumenti ha prodotto questo risultato» diventa una join | Hook di avvio sessione più id dei blob git | no | B (gli `env` delle impostazioni possono contenere token: scansione) | 1 |
| Artefatti di sviluppo: TRX dei test, log di `verify.ps1`, coverage, benchmark, dump di blocco e di crash; binlog di MSBuild, che **contengono le variabili d'ambiente** | Riprodurre un gate; capire una regressione | `TestResults`, cartelle di log | no | A per i binlog (vanno in Segreti) | 1 |
| Registro dei risultati delle modifiche: accettata o respinta → sopravvive al merge? → test dopo la modifica | Il segnale migliore per imparare dai propri errori e per trovare la causa delle regressioni | Join tra `tool_use`, `file-history` e git | no | B | 2 |
| Tabella dei rilievi dei revisori, discendenza dei brief, provenienza SLSA v1 dei build ([SLSA](https://slsa.dev/provenance/v1)), impronta del certificato di firma | Chi ha detto cosa su quale diff; quale build viene da quale commit | Repo, report degli agenti | no | B | 2 |
| Manifest di provenienza di ogni indice vettoriale: modello, digest, dimensione, quantizzazione, versione del chunker | Senza manifest un indice non si può confrontare con il successivo | Accanto all'indice | no | B | 2 |
| Fuori dal PC: concessioni OAuth ad app di terzi; inventario di codici di recupero 2FA, TOTP, passkey e id delle chiavi API (solo schede in Segreti, MU-24); dominio `ryzhukai.net` (registrar, zona DNS, certificati da crt.sh, log dell'hosting); export personale di Telegram con `sessions` e `web_sessions` ([Telegram](https://core.telegram.org/import-export)) | Sicurezza degli account; prova di proprietà del dominio | Account e servizi | no | A per i codici (solo Segreti) | 1 promemoria, 2 adattatori |
| Rischio di perdere account per inattività: account Microsoft dopo 2 anni, SPID non usato per 24 mesi (**fiducia bassa** per Microsoft) | Si perde l'account, non solo i dati | — | no | — | 1 (allarme di inattività) |

Restano fuori, per legge o per scelta: telecamere che riprendono spazio pubblico (sentenza Ryneš C-212/13, che esclude
l'esenzione domestica ([Helbing](https://www.thomashelbing.com/en/wissen/dsgvo-hub/rechtsprechung/1.4.20-eugh-rynes)))
e audio ambientale con terzi (art. 615-bis c.p., **fiducia bassa**: non verificato). Il traffico telefonico dettagliato
è conservato dall'operatore per 24 mesi e quello internet per 12, ma si ottiene solo con decreto
([art. 132](https://www.brocardi.it/codice-della-privacy/parte-ii/titolo-x/capo-i/art132.html)). Per l'owner è
utile solo il dettaglio in bolletta.

## Struttura e velocità per strato

La regola dell'owner del 2026-11-01 viene prima di tutto: **i file, i dati e i valori grezzi restano così come sono stati
salvati**; poi si classificano, si ordinano, si sistemano e si verificano. Anche il grezzo deve però avere punti di
riferimento per cercare, confrontare e verificare in fretta. Le note di ricerca proponevano di riscrivere i messaggi in
segmenti JSONL compressi ([seekable zstd](https://github.com/facebook/zstd/blob/dev/contrib/seekable_format/zstd_seekable_compression_format.md)).
Con questa regola quella forma diventa al massimo **una copia di lettura in più**. Il grezzo non si risegmenta, non si
ricodifica e non si sostituisce.

### Strato 0: grezzo byte identico con la mappa del grezzo

Ogni file entra nel bag del giorno (MU-01) con i byte esatti della fonte. Accanto, l'archivista scrive la **mappa del
grezzo**, un indice SQLite per giorno (`MAPPA.db`, più un `MAPPA.jsonl` testuale con lo stesso contenuto per la
conservazione a lungo termine). La mappa è derivata: si rigenera dal grezzo byte per byte identica, come le viste di
MU-07.

| Tabella | Campi | A cosa serve |
|---|---|---|
| `file` | `sha512`, `sha256`, giorno, fonte, percorso originale, percorso nel bag, ora di cattura UTC, `mtime` e `ctime` della fonte, dimensione, motivo della cattura (watcher, scansione, export, fotografia) | Trovare in 1 ms ogni file per fonte, ora o hash |
| `versione` | percorso originale, `n`, `sha512`, `sha512` della versione precedente, ora del cambio | Catena di versioni dei file che si riscrivono (`STATO.json`, `.claude.json`, database): confronto e «com'era il giorno X» |
| `record` | `sha256` del file, numero di riga, `byte_offset`, `byte_length`, `sha256` del record, `uuid` o id della fonte, ora del record, tipo | Aprire un messaggio senza leggere il file intero: una ricerca nel B-tree più una lettura di N byte |
| `buco` | fonte, intervallo, motivo | I `capture.gap` di MU-21 si leggono insieme ai dati |

Tre regole tengono la mappa onesta:

- **Ogni elemento derivato cita `(sha256 del file, byte_offset, byte_length)`.** È lo stesso `raw_blob_sha256` più
  offset del modello canonico del rapporto precedente, esteso da MU-66 a tutto: record di P11, punti dei riassunti,
  righe FTS, vettori.
- **Una versione nuova nasce solo da un hash nuovo.** Una riscrittura identica non crea niente, come già vuole MU-100.
- **Il confronto tra due versioni avviene sui record, non sui byte.** Gli `sha256` dei record dicono quali sono
  aggiunti, tolti o cambiati, senza diff testuali su file da centinaia di MB.

Volume stimato della mappa, **(fiducia bassa: da misurare in MISURA0)**: con record medi di 2-5 KB, gli 88 MB al giorno
di Claude Code fanno 20-40 mila righe al giorno, circa 2-4 MB al giorno di mappa, circa 1 GB all'anno. Il tempo per aprire
una citazione è una ricerca nel B-tree più una lettura casuale su NVMe, quindi sotto il millisecondo per inferenza.
L'obiettivo proposto è **p95 ≤ 10 ms** a citazione, misurato da CITA1.

I file grandi che cambiano spesso (database di Cursor, `SRUDB.dat`, `wpndatabase.db`) entrano come versioni intere,
deduplicate per hash del file intero. Lo spezzettamento a contenuto variabile FastCDC, circa 10 volte più veloce di
Rabin ([USENIX ATC'16](https://www.usenix.org/conference/atc16/technical-sessions/presentation/xia)), serve solo a una
copia derivata, e solo se la misura mostra che le versioni intere pesano troppo. Allegati e immagini vanno in un
archivio per contenuto (`blobs/<hash[0:2]>/<hash>`): la deduplica per messaggi JSON rende poco, per gli allegati molto.

### Compressione: nessuna finché basta il disco

Il default del coordinatore, coerente con la regola dell'owner: **il grezzo non si comprime finché il disco lo permette.**
Si comprime solo all'allarme del budget del disco, senza perdita, con prova di andata e ritorno.

| Tema | Proposta |
|---|---|
| Quando | Soglia proposta (decisione B1): spazio libero sul volume dell'archivio sotto il 25%, oppure riempimento previsto in meno di 12 mesi al ritmo misurato (MU-09). |
| Cosa | Prima i giorni più vecchi, sigillati e con ≥ 2 backup verificati (MU-10 resta valido per queste condizioni). |
| Come | zstd -1 dà un rapporto di 2,896 a 510 MB/s in compressione e 1.550 MB/s in decompressione ([zstd](https://github.com/facebook/zstd/blob/dev/README.md)). Il JSONL dovrebbe comprimersi 3-6 volte (**fiducia bassa**, stima). ZstdSharp, in C# puro, sta entro circa il 13% dello zstd nativo ([ZstdSharp](https://github.com/oleg-st/ZstdSharp)). |
| Prova | Il manifest descrive sempre i byte originali. La copia compressa ha il proprio hash, registrato in un evento PREMIS. La decompressione deve ridare lo SHA-512 del manifest per ogni file prima che la copia in chiaro esca dal disco principale. |
| Dizionari | Con frame da 128 KB rendono poco, perché il guadagno sta nei primi KB. Se si usano, il dizionario sta dentro il bag. |

Stima del margine: a 35-80 GB all'anno (Parte C n. 1) il volume da 1 TB regge circa 12-28 anni senza compressione, al netto
degli indici. Gli indici possono pesare quanto il grezzo, quindi la stima realistica è 6-14 anni (**fiducia bassa**). Con
questi numeri l'allarme scatta tardi e la compressione resta un piano B.

### Strato 1: copia di lettura veloce, facoltativa

Se la misura dirà che aprire o rileggere il grezzo è lento (per esempio la ricostruzione degli indici legge tutto),
si costruisce una **copia derivata** in segmenti JSONL seekable zstd per giorno e fonte. I frame sono da circa 128 KB e
ogni segmento si chiude a 64-256 MB o a fine giorno. Una tabella `locatore` porta da id a giorno, segmento, frame,
offset, lunghezza e sha. Questa copia:

- non sostituisce il grezzo;
- si rigenera dal grezzo;
- cita gli stessi `sha256` dei record della mappa.

È utile anche per i backup fuori sede, dove pesa 3-6 volte meno. Default: **non si costruisce** finché la misura non lo
chiede (decisione B13).

### Strato 2: indici di testo FTS5 a shard

| Scelta | Valore | Fonte |
|---|---|---|
| Shard | Uno per anno (`fts_2026.db`…); lo shard caldo copre mese o settimana corrente; i livelli caldo 90 giorni, tiepido 2 anni e freddo restano come nel rapporto precedente | [ai-session-search](https://docs.rs/crate/ai-session-search/latest/source/src/trigram_index.rs) per il tempo di build |
| Tempo di ricostruzione | Circa 80 s per GB in un solo thread: 100 GB circa 2,2 h, 400 GB circa 9 h; con shard annuali in parallelo su 8 core circa 1,5-2 h, se l'I/O regge (**inferenza**) | idem |
| `detail` | Su 1.636 MiB di testo: `full` 743 MiB, `column` 340 MiB, `none` 134 MiB. `full` va sullo shard caldo e su quello tiepido (frasi e NEAR); `column` sul freddo | [SQLite FTS5](https://www.sqlite.org/fts5.html) |
| Tokenizzatore di parole | `unicode61 remove_diacritics 2`: il default 1 non piega le lettere con più diacritici. **Niente Porter**, che è solo inglese | idem |
| Trigram | Solo per sottostringhe, con `detail=none` o `column`. Pesa circa 2,6 volte la tabella semplice; MATCH 2,56 ms contro LIKE 32,8 ms su 50 mila righe. **Con `remove_diacritics` il LIKE indicizzato si spegne**: gli accenti si piegano nell'applicazione, in una colonna normalizzata | [issoh](https://www.issoh.co.jp/tech/details/9314/), [SQLite FTS5](https://www.sqlite.org/fts5.html) |
| Unione | `automerge` 2-4 sullo shard caldo; `merge` incrementale in idle; `crisismerge` lontano dal percorso di ingresso; `optimize` solo sugli shard chiusi | [SQLite FTS5](https://www.sqlite.org/fts5.html) |
| Tabelle | Contenuto esterno con trigger, oppure `contentless_delete=1` (SQLite 3.43+) per non duplicare il testo; si indicizza solo testo estratto, mai base64 | idem |
| Ricerca su più shard | Ricerca in parallelo su connessioni separate. `ATTACH` ha un limite di 10 database di default (**da verificare**) | — |
| Ultima istanza | Grep sul grezzo, solo da parte dell'archivista (O10): ripgrep arriva a circa 12,5 GB/s da RAM ([ripgrep](https://github.com/BurntSushi/ripgrep)); da NVMe 400 GB richiedono 1-2 minuti o più (**inferenza**) | — |

FTS5 resta il motore della fase 1:

- Tantivy 0.27.0 non ha binding .NET ([crates.io](https://crates.io/api/v1/crates/tantivy));
- Lucene.NET è ancora alla 4.8.0-beta00017 ([ASF](https://whimsy.apache.org/board/minutes/Lucene_Net.html));
- Typesense vuole l'indice in RAM ([Typesense](https://typesense.org/docs/guide/system-requirements.html));
- zoekt pesa circa 3,5 volte il corpus ([zoekt](https://github.com/sourcegraph/zoekt/blob/main/doc/design.md)).

Tantivy via FFI è la strada di riserva se il p95 misurato a scala piena manca l'obiettivo. Non esiste una misura
pubblica della latenza di FTS5 sopra i 100 GB. Gli obiettivi proposti vanno quindi verificati su un anno sintetico:

- **p95 ≤ 200 ms** su caldo e tiepido;
- **p95 ≤ 2 s** su tutti gli anni.

### Strato 3: numeri in Parquet letti da DuckDB

MU-68 prevede già il Parquet mensile. Le note aggiungono la forma:

- partizioni Hive `fonte=…/anno=…/mese=…`, file da 64-256 MB, row group di circa 128 MB;
- ordinamento per `(series_id, ts)`, così le statistiche min e max scartano i blocchi inutili;
- mese corrente in SQLite;
- niente file giornalieri, che moltiplicherebbero il numero di file per 365 × fonti × anni.

DuckDB batte SQLite sulle scansioni da 3-8 a 30-50 volte
([VLDB 2022](https://vldb.org/pvldb/volumes/15/paper/SQLite:%20Past,%20Present,%20and%20Future)). DuckDB.NET 1.5.6.1
supporta net10 ([NuGet](https://www.nuget.org/packages/DuckDB.NET.Data.Full)). DuckLake, che darebbe istantanee e viaggio
nel tempo, è ancora giovane ([Thoughtworks Radar](https://www.thoughtworks.com/radar/platforms/ducklake)): da rivalutare
in fase 3.

### Strato 4: vettori solo per una parte scelta

| Memoria per 1 milione di vettori a 768 dimensioni | f32 | int8 | binario |
|---|---|---|---|
| Spazio | 3,1 GB | 0,77 GB | 96 MB |

Incorporare tutto vorrebbe dire 100-400 milioni di frammenti, cioè da 300 GB a oltre 1 TB in f32. Le scelte proposte:

- **Cosa incorporare:** solo il testo dell'owner, le decisioni, i punti dei riassunti e i record di P11 (decisione B12).
  Il resto lo copre FTS.
- **Indice:** binario in RAM con ricalcolo del punteggio sui vettori int8 su disco, che conserva circa il 96% della
  qualità ([sbert](https://sbert.net/examples/applications/embedding-quantization/README.html)). La libreria è usearch
  (`Cloud.Unum.USearch` 2.26.6), con i8 e b1 e indice mappato in memoria ([usearch](https://github.com/unum-cloud/usearch)).
- **Perché non sqlite-vec:** la ricerca esatta costa 395 ms a 1M×512 e va bene solo sotto circa 50 mila vettori
  ([benchmark](https://forum.golangbridge.org/t/benchmarking-a-pure-go-vector-index-against-hnswlib-and-sqlite-vec-every-number-i-got-wrong-first/42173)).
  L'ANN di sqlite-vec è ancora alpha ([sqlite-vec](https://github.com/asg017/sqlite-vec/releases)).
- **Modelli:**
  - Qwen3-Embedding-0.6B a 64,34 su MMTEB ([Qwen3](https://arxiv.org/html/2506.05176));
  - EmbeddingGemma 61,15, 578 MB, troncabile fino a 128 dimensioni, quasi senza perdita in int4
    ([EmbeddingGemma](https://arxiv.org/html/2509.20354v3));
  - reranker Qwen3-Reranker-0.6B, 66,36 contro 58,36 di bge.
- **ColBERT/PLAID:** solo come reranker. L'indice pesa 16-25 GiB per 8,8 milioni di passaggi
  ([PLAID](https://arxiv.org/pdf/2205.09707)).
- **Fusione:** RRF in fase 2. La combinazione convessa tarata, che batte RRF
  ([Bruch et al.](https://arxiv.org/abs/2210.11934)), arriva solo quando l'esame dà etichette sufficienti.
- **Tempo:** il filtro sull'intervallo di date estratto dalla domanda vale +6,8%…+11,3%, e le chiavi sessione+fatto
  portano R@10 da 0,692 a 0,862 ([LongMemEval](https://arxiv.org/html/2410.10813v2)). Recognizers-Text supporta
  l'italiano ([Recognizers](https://github.com/microsoft/Recognizers-Text)).
- **GPU:** DirectML è in manutenzione e il successore è Windows ML ([Microsoft](https://learn.microsoft.com/windows/ai/directml)).

### Modifiche mirate senza toccare il grezzo

- **Fatti bitemporali** in `memoria.db`:
  `fact(id, entity, attr, value, valid_from, valid_to, tx_from, tx_to, source_msg_ids, asserted_by, supersedes)`.
  Correggere un fatto significa chiudere `tx_to` sulla riga vecchia, l'unico UPDATE ammesso da trigger, e inserirne
  una nuova. «Cosa credeva l'assistente il giorno X sul periodo Y» è una sola query. Il modello è quello di XTDB v2
  ([XTDB](https://docs.xtdb.com/reference/main/sql/txs)), senza adottarne il motore.
- **Correzioni al grezzo come strato sovrapposto:** `(message_id, json-pointer, valore_nuovo, motivo, autore)`.
  Le viste e gli indici applicano la correzione in proiezione, e il byte originale resta. Una trascrizione sbagliata o
  un orario errato della fonte si correggono così.
- **Giornale delle modifiche:** l'estensione session di SQLite darebbe changeset invertibili
  ([SQLite session](https://sqlite.org/session/sqlite3session_patchset.html)), ma la build e_sqlite3 di
  Microsoft.Data.Sqlite non la include (vedi Correzioni). Si usa quindi una tabella `memoria_changes` scritta da
  trigger, con vecchio e nuovo valore. «Annulla le ultime N modifiche» diventa una nuova transazione inversa, mai una
  cancellazione.
- **Durabilità:** WAL con `synchronous=FULL` per il registro della conoscenza e per la mappa del grezzo; `NORMAL` per gli
  indici ricostruibili.

### Confronto e verifica

- **Verifica della conservazione:** la verifica mensile con SHA-512 dei bag sigillati contro i manifest firmati (MU-85)
  basta. Migrare a ReFS non conviene: su un disco singolo le integrity stream rilevano gli errori ma non li riparano, e
  rallentano le scritture ([Microsoft](https://learn.microsoft.com/sv-se/windows-server/storage/refs/integrity-streams)).
  La riparazione viene dai backup 3-2-1-1-0 (MU-83).
- **Confronto tra versioni:** catena `versione` per hash più differenze per record (strato 0). Lo stesso schema
  confronta fotografie di sistema, manifest d'ambiente e toolchain.
- **Allarmi di restringimento:** un archivio sorgente che si accorcia o sparisce è un evento. Esempi: canale EventLog
  svuotato (eventi 1102 e 104), cronologia PSReadLine più corta di ieri, BAM vuoto. Strumenti come PrivaZer cancellano
  questi archivi ([PrivaZer](https://privazer.com/how-to-delete-bam-background-activity-monitor-on-windows.php)).
- **Esame per classe:** recall e nDCG si riportano per classe di domanda (date, persone, codice, decisioni). Con 150-300
  domande la differenza di +0,05 di MU-96 è vicina al rumore, quindi il cancello si applica solo alle classi semantiche
  (**fiducia bassa** sull'entità del rumore).
- **Formati di lunga durata:** JSON, CSV, XML e SQLite sono nell'elenco della Library of Congress
  ([LoC](https://SQLite.org/locrsf.html)); Parquet resta derivato. Niente Kùzu, archiviato il 2025-10-10
  ([The Register](https://www.theregister.com/2025/10/14/kuzudb_abandoned/)): il grafo sta in una tabella di archi
  dentro `memoria.db`, con esportazione N-Quads.

## Correzioni al design attuale

| n. | Dove | Cosa dice ora | Problema | Correzione proposta |
|---|---|---|---|---|
| C1 | MU-03, ARC1B | Radice Merkle RFC 9162 su foglie salate; manifest SHA-512 | RFC 9162, come implementato, è SHA-256 con prefissi 0x00 e 0x01 ([R. Cox](https://research.swtch.com/tlog.pdf)). Mescolare SHA-512 in silenzio rompe i verificatori standard e i checkpoint C2SP di MU-86 | **Prima del primo sigillo**: albero RFC 9162 vero (SHA-256) le cui foglie sono `SHA-256(0x00 ‖ sale ‖ SHA-512 del record)`; SHA-512 resta nei manifest BagIt. Profilo scritto in `MANIFEST.json` (`merkle_profile`). In alternativa, un «profilo SHA-512» documentato come non standard (decisione B2). |
| C2 | Parte C n. 10, MU-03 | Nessun byte si rimuove; le foglie salate permettono una futura redazione | Le foglie salate ci sono già ([USPTO 8266439](https://image-ppubs.uspto.gov/dirsearch-public/print/downloadPdf/8266439); senza sale un'impronta conferma un contenuto indovinato, [USPTO 10027473](https://image-ppubs.uspto.gov/dirsearch-public/print/downloadPdf/10027473)). Manca il percorso nel caso in cui una legge imponga di togliere dati di terzi. Datomic nel 2025 ha scoperto che l'«excision» lasciava i dati negli indici storici ([Datomic](https://docs.datomic.com/operation/excision.html)) | O1 resta: nessun codice di rimozione. Si scrive però ora, in una pagina, la procedura che servirebbe: tutti gli strati (grezzo, mappa, FTS, vettori, Parquet, backup), un evento di motivo della redazione ([IETF TRANS](https://mailarchive.ietf.org/arch/msg/trans/IUrBKfUKifYTFETFsBKpw5026X0/)) e un test che cerca il dato in ogni strato. Entra in uso solo con una nuova regola dell'owner (decisione B3). |
| C3 | MU-10, ARCZ1 | zstd dopo 30 giorni sigillati | Contraddice la richiesta dell'owner del 2026-11-01 e il default del coordinatore | Il criterio diventa «all'allarme del budget del disco» (MU-123). Le altre condizioni di MU-10 restano: andata e ritorno, ≥ 2 backup, manifest sui byte originali. |
| C4 | Ogni progetto con changeset | — | e_sqlite3 di SQLitePCLRaw definisce FTS5, JSON1, RTREE, SNAPSHOT ma **non** `SQLITE_ENABLE_SESSION` né `PREUPDATE_HOOK` ([cb.cs](https://raw.githubusercontent.com/ericsink/cb/master/bld/cb.cs)). Verificato solo sullo script 2.x; la 3.x usa `SourceGear.sqlite3` ([v3](https://github.com/ericsink/SQLitePCL.raw/blob/main/v3.md)) | Giornale con trigger (`memoria_changes`). Una build personalizzata tramite `config.e_sqlite3` solo se servisse la replica. Il caricamento di estensioni non è escluso, quindi `sqlite-vec` si carica. |
| C5 | §2.6, MU-99, ARC1D | La copia di emergenza `claude-extra-2026-10-31` e la lista di MU-99 | `~/.claude.json` sta nel profilo utente, non in `~/.claude`, e ha solo 5 backup. Mancano anche `session-env`, `debug`, `mcp-tasks`, `tasks`, `usage-data`, `plugins` (con `installed_plugins.json` e `.trash`), `skills/.trash`, `stats-cache.json` (si riscrive: va versionato come MU-100) e le cartelle in `%TEMP%` ([.claude](https://code.claude.com/docs/en/claude-directory)) | Lista estesa in MU-126. `~/.claude.json` va in Segreti con la sua scheda, per le parti di account e OAuth, e nel grezzo con i valori sostituiti dagli id `S-…` (MU-31). **Una copia immediata di `~/.claude.json` e di `backups/` va fatta prima che ruoti ancora**, con la stessa autorizzazione della §2.6. |
| C6 | MU-99 | Scansione ogni 10 minuti più watcher | `shell-snapshots` sparisce all'uscita pulita. Una sessione breve sfugge alla scansione | Copia su evento di creazione o modifica del watcher, con test «sessione chiusa dopo 1 s → file in archivio». |
| C7 | Nuovo | — | `/heapdump` scrive `.heapsnapshot` con la conversazione intera **e le credenziali del processo**. Né la pulizia automatica né `claude purge` li toccano ([.claude](https://code.claude.com/docs/en/claude-directory)) | **Mai copiati, né nel grezzo né nei backup.** Si registrano solo nome, dimensione, SHA-256 e data, più un allarme all'owner. Lo stesso vale per i dump di crash dei processi che tengono token. Regola di esclusione firmata (MU-104) e test. |
| C8 | ARC2A | «perche» trova «perché» su FTS più trigram | Con `remove_diacritics` il trigram perde il LIKE indicizzato; il default 1 sbaglia sui diacritici multipli | Parole: `unicode61 remove_diacritics 2`. Trigram: colonna già piegata dall'applicazione. Niente Porter. |
| C9 | MU-18 | Canali EventLog leggibili da utente | Con canali da 1 MB, che si riempiono in poche ore, conta la frequenza di lettura | Lettura per segnalibro di canale, ogni ≤ 5 minuti; elenco dei canali scritto; `capture.gap` se un record più vecchio del segnalibro è già sovrascritto. |
| C10 | MU-108 | Il proxy cattura il corpo byte identico | `OTEL_LOG_RAW_API_BODIES` dà solo i corpi; le intestazioni di risposta servono per id della richiesta, workspace e rate limit | Il proxy salva anche le intestazioni di risposta, con quelle di autenticazione sostituite da `S-…`. |
| C11 | MU-105 | Osserva `cleanupPeriodDays` e simili | Mancano le regole di pulizia del sistema e degli account | Aggiungere: `ScanPurgeItemsAfterDelay` di Defender, dimensione massima e criterio di ogni canale EventLog, numero di backup di `.claude.json`, auto-eliminazione di Google, scadenza dei log delle Actions. |
| C12 | MU-107 | Disco, orologio, programmi installati | Gli elenchi dei programmi non bastano per «cosa è cambiato» | Esteso dal manifest d'ambiente e dalla fotografia di sicurezza (MU-136, MU-138). |

## Nuovi requisiti e task proposti

Requisiti nello stile del documento unico. Tutti sono **proposti**.

| ID | Requisito | Origine | Fase |
|---|---|---|---|
| MU-120 | Ogni giorno ha una mappa del grezzo (`MAPPA.db` più `MAPPA.jsonl`) con file, fonte, percorso originale, ora di cattura, `mtime`, dimensione, SHA-512, SHA-256, motivo della cattura, e per ogni record numero di riga, offset, lunghezza, hash e id della fonte. La mappa si rigenera dal grezzo byte identica. | Richiesta dell'owner 2026-11-01; O1, O2 | 1 |
| MU-121 | Ogni percorso sorgente ha una catena di versioni per hash. Il confronto tra due versioni dice quali record sono aggiunti, tolti o cambiati, senza leggere i file interi due volte. | Owner 2026-11-01; MU-100 | 1 |
| MU-122 | Ogni elemento derivato (record P11, punto di riassunto, riga FTS, vettore, punto Misure, correzione) cita `(sha256 del file, byte_offset, byte_length)`, e il controllo notturno di MU-82 lo riapre. | O2; MU-66 esteso | 1 |
| MU-123 | Il grezzo non si comprime finché il volume ha spazio sopra la soglia di B1; all'allarme si comprime il giorno sigillato più vecchio con le condizioni di MU-10. Ogni passo è un evento PREMIS. | Owner 2026-11-01; correzione C3 | 2 |
| MU-124 | Una copia di lettura in segmenti seekable zstd con tabella `locatore` si costruisce solo se la misura lo chiede, è derivata, e il test «segmento → record → sha uguale alla mappa» passa al 100%. | Note di archiviazione | 2 |
| MU-125 | Il profilo hash del Merkle (`merkle_profile`) è scelto e scritto prima del primo sigillo, con i vettori di test del profilo. | Correzione C1 | 1 |
| MU-126 | La cattura di `~/.claude` comprende anche `~/.claude.json` e `backups/`, `session-env`, `debug`, `mcp-tasks`, `tasks`, `usage-data`, `plugins` (anche `.trash`), `skills/.trash`, `stats-cache.json` versionato, lo scratchpad e le immagini in `%TEMP%`. `shell-snapshots` si copia alla creazione. | Correzioni C5, C6 | 1 |
| MU-127 | I `.heapsnapshot` e i dump dei processi che tengono credenziali non entrano mai nel grezzo né nei backup; se ne registrano nome, dimensione, SHA-256 e data, con allarme. | Correzione C7; O5 | 1 |
| MU-128 | La telemetria OTel di Claude Code va su file locale nel bag del giorno: metriche ed eventi con `OTEL_LOG_TOOL_DETAILS=1` e `OTEL_METRICS_INCLUDE_VERSION=1`; i corpi grezzi (`OTEL_LOG_RAW_API_BODIES=file:`) solo dopo una settimana misurata (B5). Prompt e risposte restano spenti, perché già nelle trascrizioni. | Note AI | 1 |
| MU-129 | Ogni sessione ha una fotografia della toolchain: versione di Claude Code, plugin con versione, skill, hook, server MCP con il loro `tools/list`, hash delle impostazioni effettive e di ogni file di istruzioni. | Note AI | 1 |
| MU-130 | Ogni richiesta a Ollama registra tag, digest del manifest e parametri effettivi; ogni indice vettoriale ha un manifest di provenienza. | Note AI | 1 (Ollama), 2 (indici) |
| MU-131 | Gli artefatti di ogni gate (TRX, log di `verify.ps1`, coverage, dump di blocco) entrano nel grezzo; i binlog di MSBuild, se prodotti, solo in Segreti. | Note AI; O5 | 1 |
| MU-132 | Un registro degli esiti delle modifiche collega ogni Edit o Write a decisione, sopravvivenza al merge e test successivo; una tabella raccoglie i rilievi dei revisori con esito. | Note AI | 2 |
| MU-133 | Il registro del PC da utente legge la coda di PSReadLine e di Recent/Jump List ogni 5-15 minuti, esporta le chiavi MRU di HKCU ogni ora, copia `wpndatabase.db` ogni ora con l'API di backup, e le schede di Blocco note con etichetta AMBER e scansione dei segreti. | Note Windows; MU-18 esteso | 1 |
| MU-134 | In fase 2, con un'azione dell'owner insieme a MU-19: copia VSS giornaliera di SRUM, Amcache, hive SYSTEM e SOFTWARE, Prefetch, PCA, Defender (più `ScanPurgeItemsAfterDelay=0`), BITS, WER, setupapi, log del firewall (acceso a 20-32 MB), log di Windows Update; canali EventLog portati a 64-256 MB e canali in più accesi. | Note Windows | 2 |
| MU-135 | Un archivio sorgente che si restringe o si svuota (eventi 1102 e 104, PSReadLine più corto, BAM vuoto, file sorgente sparito) genera un evento e un allarme. | Note Windows | 1 |
| MU-136 | Ogni giorno una fotografia di sicurezza con differenze: attività pianificate, servizi, chiavi Run, avvio, sottoscrizioni WMI, certificati radice, `hosts`, proxy, profili di rete e Wi-Fi (solo nomi), dispositivi PnP e USB. | Note Windows; MU-107 esteso | 1 |
| MU-137 | Energia e hardware: report di `powercfg` ogni giorno, `lastwake` e `requests` campionati, eventi Kernel-Power; temperatura e consumo della GPU con `nvidia-smi` ogni minuto nel campionatore di MU-68. | Note Windows | 1 |
| MU-138 | Il manifest d'ambiente, ogni giorno e a ogni gate, contiene i nomi delle variabili con lo SHA-256 dei valori (mai il valore), le liste dei pacchetti, le estensioni, i profili, WSL, i digest Docker e Ollama. | Note AI e Windows; MU-107 esteso | 1 |
| MU-139 | Promemoria con cadenza legata alla finestra della fonte: Google e Microsoft ogni settimana, GitHub (log di sicurezza e Actions) e Telegram (export con `sessions`) ogni mese, SPID ogni trimestre, Maps dal telefono ogni mese. L'export entra come grezzo di fedeltà C. | Note fuori dal PC; MU-16 esteso | 1 |
| MU-140 | Un calendario delle scadenze di perdita (fatture elettroniche AE al 31 dicembre del secondo anno, log SPID a 24 mesi, inattività degli account) avvisa l'owner 30 giorni prima. | Note fuori dal PC | 1 |
| MU-141 | L'app companion esporta ogni giorno ciò che scade in ore o giorni (cronologia delle notifiche, UsageStats, registro chiamate) e chiede subito il permesso di lettura storica di Health Connect. | Note fuori dal PC; MU-112 esteso | 2 |
| MU-142 | Segreti tiene una scheda per ogni codice di recupero 2FA, TOTP, passkey e chiave API (fuori da Segreti solo id e date), e un inventario mensile delle concessioni OAuth ad app di terzi con differenze. | Note fuori dal PC; O5 | 1 (schede), 2 (OAuth) |
| MU-143 | Il dominio `ryzhukai.net` ha una fotografia mensile: dati del registrar, zona DNS, certificati emessi (crt.sh), log dell'hosting se disponibili. | Note fuori dal PC | 2 |
| MU-144 | Gli indici FTS sono a shard per anno con shard caldo incrementale e parametri scritti (`detail`, tokenizzatori, `automerge`); la ricostruzione di uno shard non ferma la ricerca sugli altri. | Note ricerca; MU-45…MU-50 | 1 |
| MU-145 | I vettori coprono solo le classi scelte in B12, con indice binario più ricalcolo int8 e un manifest di provenienza; la fusione resta RRF finché l'esame non ha etichette sufficienti. | Note ricerca; MU-96 | 2 |
| MU-146 | Le modifiche a `memoria.db` passano da un giornale scritto da trigger con vecchio e nuovo valore; «annulla» è una transazione inversa. Le correzioni al grezzo sono uno strato sovrapposto `(message_id, json-pointer, valore, motivo)`. | Correzione C4; O1 | 1 |
| MU-147 | L'esame di MU-95 riporta le metriche per classe di domanda, e il cancello di MU-96 vale solo sulle classi semantiche. | Note ricerca | 2 |
| MU-148 | La procedura di redazione per obbligo legale è scritta e testata a secco su tutti gli strati, ma resta spenta senza una regola nuova dell'owner. | Correzione C2 | 2 |

Task proposti (id controllati: nessuna collisione con `docs/ROADMAP.json`, `NEXT.md`, `docs/`, `scripts/` e `tools/` al
2026-11-01).

| Task | Requisiti | Criteri di accettazione misurabili | Fase |
|---|---|---|---|
| HASHPROF1 | MU-125 | Vettori RFC 9162 superati nel profilo scelto; un verificatore indipendente ricalcola la radice di un giorno di prova; il profilo è scritto nel manifest. Prima di ARC1B. | 1 |
| GREZZOMAP1 | MU-120, MU-121, MU-122 | Due rigenerazioni della mappa sono byte identiche; 1.000 record a caso riaperti per offset danno lo sha della mappa; file riscritto 3 volte → 3 versioni con le differenze di record corrette; apertura di una citazione p95 misurata. | 1 |
| ARCCC2 | MU-126, MU-127 | Sessione chiusa 1 s dopo la scrittura di uno shell snapshot → file in archivio; `.heapsnapshot` di prova → 0 byte nel grezzo e nei backup, 1 allarme; `~/.claude.json` → 0 valori di account in chiaro fuori da Segreti, ricomposizione byte identica. | 1 |
| OTELCC1 | MU-128 | Collettore su file locale; una sessione di prova produce `api_request` con id della richiesta e costo; RAM e latenza aggiunte misurate. | 1 |
| TOOLCHAIN1 | MU-129, MU-130 (Ollama), MU-138 | Fotografia per sessione presente al 100% su 7 giorni; skill modificata → hash diverso; `pull` Ollama → digest nuovo registrato; 0 valori di variabili d'ambiente nel manifest (test con un valore noto). | 1 |
| ARCDEV1 | MU-131, MU-132 | Gate di prova → TRX e log archiviati con sha uguale; binlog → solo in Segreti; registro degli esiti popolato su un ramo di prova. | 1 (artefatti), 2 (esiti) |
| ARCWIN1 | MU-133, MU-135, MU-136, MU-137 | Gira come utente standard; PSReadLine con 4.100 comandi scritti → 0 comandi persi; canale svuotato su VM di prova → allarme; attività pianificata creata → 1 differenza; CPU dell'agente misurata. | 1 |
| ARCWIN2 | MU-134 | Dopo l'azione dell'owner: VSS giornaliera con SRUM e gli altri archivi copiati con hash; dimensioni dei canali verificate con `wevtutil gl`; costo di disco misurato. | 2 |
| FUORI1 | MU-139, MU-140, MU-142 (schede) | Promemoria alla cadenza giusta con orologio finto; scadenza a 30 giorni → avviso; export di prova importato byte identico. | 1 |
| ARCDROID2 | MU-141 | Export giornaliero di prova importato byte identico; permesso storico di Health Connect richiesto (test sull'app). | 2 |
| FTSSHARD1 | MU-144 | Anno sintetico caricato: p95 misurato per parole, frase, trigram e prefisso; ricostruzione di uno shard con ricerca attiva sugli altri; tempo di build per GB registrato. | 1 |
| MEMCHG1 | MU-146 | 100 modifiche → 100 righe di giornale; «annulla 10» → stato uguale al punto di partenza; DELETE rifiutato; correzione sovrapposta visibile nella vista e byte del grezzo invariato. | 1 |
| ARCLETT1 | MU-124 | Solo se la misura lo chiede: segmento ricostruito con 0 sha diversi dalla mappa; rapporto di compressione misurato. | 2 |
| VETTSEL1 | MU-145, MU-130 (indici) | Indice binario più ricalcolo: recall rispetto a f32 misurato sull'esame; RAM residente dopo il lavoro ≥ 6.000 MB liberi (MU-80). | 2 |

## Decisioni per l'owner

| n. | Domanda | Default raccomandato |
|---|---|---|
| B1 | Quando comprimere il grezzo? | **Mai finché c'è disco.** Allarme sotto il 25% libero sul volume dell'archivio o a meno di 12 mesi di riempimento previsto; poi solo giorni sigillati con ≥ 2 backup, senza perdita e con andata e ritorno. |
| B2 | Profilo hash del Merkle | RFC 9162 vero (SHA-256) con foglie `SHA-256(0x00 ‖ sale ‖ SHA-512 del record)`; SHA-512 resta nei manifest BagIt. Da decidere prima del primo sigillo. |
| B3 | Rimozione per obbligo legale (dati di terzi) | O1 resta. Procedura scritta e testata a secco, spenta; si accende solo con una regola nuova dell'owner. |
| B4 | `.heapsnapshot` e dump con credenziali | Mai copiati; solo metadati e allarme. |
| B5 | Corpi grezzi delle richieste via OTel in fase 1 | Una settimana di prova misurata, poi decisione sul volume; le intestazioni restano compito del proxy di fase 2. |
| B6 | Schede di Blocco note e notifiche di Windows | Catturate, con etichetta AMBER, solo in locale, con scansione dei segreti. |
| B7 | Azioni amministrative una tantum (canali EventLog a 64-256 MB, canali in più, firewall log, Defender senza scadenza, VSS giornaliera) | Sì, in fase 2 insieme a Sysmon (MU-19). |
| B8 | Cadenza degli export di sicurezza degli account | Google e Microsoft ogni settimana, GitHub e Telegram ogni mese, SPID ogni trimestre, con promemoria. |
| B9 | Cronologia di Google Maps dal telefono | Export mensile con promemoria; prima della prossima sostituzione del telefono, un export completo. |
| B10 | Log del router e traffico telefonico dettagliato | Spenti; eventualmente il dettaglio in bolletta come documento. Nessun log di ospiti o vicini. |
| B11 | Telecamere e audio ambientale | Restano spenti (Ryneš; art. 615-bis c.p. da confermare con un legale). |
| B12 | Cosa incorporare in vettori | Solo testo dell'owner, decisioni, punti dei riassunti e record P11; il resto con FTS. |
| B13 | Copia di lettura compressa a segmenti | Non si costruisce finché la misura non mostra che serve. |
| B14 | Binlog di MSBuild | Solo per i gate rossi, e solo in Segreti. |
| B15 | Copia immediata di `~/.claude.json` e `backups/` | Sì, subito, con le stesse regole della copia del 2026-10-31 e con i valori di account trattati come Segreti. |

## Lacune oneste

- **Misure che mancano:**
  - nessuna latenza misurata di FTS5 sopra i 100 GB, né tempi di unione incrementale a quella scala: gli obiettivi
    di 200 ms e 2 s sono proposte da verificare con FTSSHARD1;
  - nessuna latenza CPU misurata per Qwen3-Reranker-0.6B.
- **Volumi stimati, non misurati:** mappa del grezzo, compressione del JSONL (3-6 volte) e durata del volume da 1 TB.
  Li fissa MISURA0 (MU-94).
- **Fonti secondarie o vecchie:**
  - la scadenza di Defender (15 giorni) e il registro chiamate (circa 500 righe) vengono da blog;
  - Reliability a 28 giorni ha una sola fonte;
  - l'auto-eliminazione di Google viene da un articolo del 2020;
  - la finestra di accesso di Microsoft viene da una risposta Q&A;
  - i limiti di export di WhatsApp vengono da un venditore di software.
- **Da verificare:**
  - i permessi effettivi (utente o amministratore) su PCA, sui database dell'indice di ricerca e sui log setupapi
    sono inferenze da verificare con `icacls`;
  - i nomi dei canali EventLog da accendere vanno verificati con `wevtutil el`;
  - i define della build e_sqlite3 sono confermati solo per lo script 2.x di SQLitePCLRaw, non per il binario 3.x;
  - il limite di 10 `ATTACH` è da verificare;
  - l'ordine di durabilità su NTFS (`FlushFileBuffers`, poi rinomina atomica, poi manifest, poi radice firmata)
    viene dalla conoscenza delle API e non è stato riverificato su una fonte Microsoft in questa ricerca.
- **Argomenti non studiati:**
  - WDI StartupInfo, StateRepository, il repository WMI e thumbcache sono nominati ma non studiati;
  - per l'art. 615-bis c.p. serve una conferma legale prima di qualsiasi funzione audio;
  - non è stato verificato se Claude Code scrive gli eventi OTel anche quando il collettore non risponde;
  - per i limiti di disco degli export delle Actions resta solo la regola dei 90 giorni.

## Conclusione

Registrare tutto non vuol dire copiare più file. Vuol dire **correre prima che le fonti si cancellino da sole** e
**fotografare il contesto che spiega i byte**. Le azioni di fase 1 che chiudono le perdite più rapide costano poco e
girano da utente. In ordine:

1. la copia immediata di `~/.claude.json`;
2. `shell-snapshots` copiati alla creazione;
3. OTel su file;
4. la coda di PSReadLine e le MRU;
5. le fotografie giornaliere di sicurezza e d'ambiente;
6. i promemoria tarati sulle finestre di Google, Microsoft e GitHub.

La fase 2 aggiunge, con un'azione dell'owner, gli archivi di sistema che richiedono VSS.

La struttura che rispetta la regola dell'owner è un **grezzo intoccabile con una mappa che lo rende consultabile al
byte**. Sopra ci sono copie derivate, ciascuna con la propria forma ottimale: shard FTS per anno, Parquet per i numeri,
vettori binari per una parte scelta, fatti bitemporali e uno strato di correzioni sovrapposte. Ogni copia cita file,
offset e lunghezza del grezzo, e ogni copia si può ricostruire. Due scelte non si possono rinviare, perché dopo il primo
sigillo costano una migrazione: il profilo hash del Merkle (B2) e la forma della mappa del grezzo (GREZZOMAP1).

## Storico

- 2026-11-01 · subagente di ricerca per Carlo (coordinatore) · creato il rapporto dalle sei note in
  `research_notes/Memoria totale buchi e velocità/`, dai rapporti «Memoria totale classificazione e conoscenza» e
  «Memoria misure numeriche e andamenti» e dal documento unico (MU-01…MU-119, Parte C, Parte E, consultati per ricerca
  mirata); applicata la richiesta dell'owner del 2026-11-01 sul grezzo byte identico con punti di riferimento e il
  default del coordinatore sulla compressione · perché: domanda dell'owner sui dati non ancora registrati e sulla
  struttura veloce.
