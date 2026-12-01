# Come funziona la memoria — schema semplice

- **Data:** 2026-11-01
- **Stato:** proposta (descrive il progetto del documento unico, non ancora costruito)
- **Autore:** Carlo (Coordinatore), su richiesta del capo
- **Fonte:** `docs/superpowers/specs/2026-10-31-memoria-unica-design.md` (Parte A, §3.14, §3.15; dal 2026-11-01 anche
  O11, O12, §3.16 e §6.1 B1-B15) e, per i Segreti, `docs/superpowers/specs/2026-11-01-verifica-owner-design.md`
  (approvata 2026-11-01). Se questo schema e i documenti non coincidono, valgono i documenti.

## 1. L'idea in una frase

Una casa dove niente si butta: tutto quello che succede entra in una cassaforte così com'è, e tutto il resto
(etichette, indice, quaderno, riassunti, numeri) sono copie in più che rimandano sempre all'originale.

## 2. Il percorso, dall'ingresso alla risposta

```
   CHI PRODUCE                     INGRESSO                    CASSAFORTE
 (agenti AI, Telegram,   ──►   buca delle lettere   ──►   il custode la svuota
  PC, bot, progetto)          (si può solo imbucare,       e mette tutto nella
                               non leggere né togliere)    cartella del giorno
                                                           anno / mese / giorno
                                                                 │
                                    dopo 2 giorni, alle 04:00 ◄──┘
                                    il giorno si SIGILLA
                                    (un solo byte cambiato si vede)
                                                                 │
              ┌──────────────┬──────────────┬──────────────┬─────┴────────┐
              ▼              ▼              ▼              ▼              ▼
          ETICHETTE       INDICE         QUADERNO       RIASSUNTI       MISURE
          chi, quando,    trova per      fatti e        giorno,         ogni numero,
          progetto,       parole, porta  decisioni      settimana,      per sempre
          riservatezza    all'originale  imparati       mese, anno
                                         (tu approvi)
              └──────────────┴──────────────┴──────────────┴──────────────┘
                                         │
                                         ▼
                         ASSISTENTE LOCALE (solo lui, tramite il custode)
                                         │
                                         ▼
                         TU: lente «Memoria» nel pannello, risposte con link
```

- **Una sola porta d'ingresso:** la buca delle lettere. Chi produce dati può solo imbucare.
- **Un solo custode:** l'archivista, un servizio a parte. Solo lui scrive nella cassaforte e nessuno può cancellare.
- **Tutto il resto è una copia:** se un indice o un riassunto si rompe, si rifà dagli originali.
- **Il grezzo resta grezzo, con i segnalibri (O11, aggiunto 2026-11-01):** i file restano byte identici a come sono
  stati salvati. Ogni giorno ha una MAPPA: per ogni file la fonte, il percorso originale, l'ora, la dimensione e due
  impronte (SHA-512 e SHA-256); per ogni riga il numero, la posizione esatta nel file e la sua impronta. Così ogni
  riassunto o fatto porta a «file X, riga N» in un attimo, e due versioni si confrontano dalle impronte.
- **La copia provvisoria si sistema (O12, aggiunto 2026-11-01):** la copia oraria di oggi è solo una rete di sicurezza.
  Il custode la importa controllando ogni file con l'impronta del suo elenco (un buco o una differenza diventa un
  avviso, mai nascosto), toglie i doppioni lasciando un rimando, la ordina per anno, mese, giorno, fonte e tipo, e le dà
  la sua MAPPA.

## 3. Cosa registra, chi lo produce, come entra, perché

| Cosa | Chi lo produce | Come entra | Perché |
|---|---|---|---|
| Ogni messaggio delle conversazioni con le AI | Claude Code (PC e cloud), Codex, Cursor, Ollama, DeepSeek | copia automatica, identica all'originale | ricordare cosa si è detto e deciso, e chi l'ha detto |
| Conversazioni di ChatGPT e claude.ai | tu, con un clic di esportazione | il sistema ti ricorda quando farla | non perdere ciò che sta solo sui siti |
| Messaggi Telegram (in entrata, in uscita, modificati) | tu e i bot | copia automatica | sapere cosa ti è stato detto e cosa hai risposto |
| Registro delle azioni | ogni agente e bot | scritto a ogni azione | chi ha fatto cosa, quando, perché, con che esito |
| Registro degli errori | gli agenti AI | ogni errore con la protezione aggiunta | non ripetere gli stessi sbagli |
| Permessi chiesti e risposte | Claude Code | copia automatica | sapere cosa è stato permesso o negato |
| Diario del PC | il PC | finestra attiva, programmi, file toccati | capire cosa succedeva e perché il PC era lento |
| Diario completo del PC | il PC | **più avanti**, solo con una tua azione da amministratore | sicurezza: ogni programma avviato e ogni file cambiato |
| Numeri (Misure) | PC, gate, cloud, modelli | ogni 10 secondi per il PC, a ogni evento per il resto | vedere se si va più veloci o più lenti e trovarne la causa |
| Dati del progetto | assistente, bot, git | copie regolari: database, stato dei bot, cartelle di Claude, storia del codice | poter tornare a qualsiasi momento passato |
| Stato del PC | il PC | salute del disco, orologio, programmi installati | capire i cambiamenti e i guasti |
| Email, documenti, fatture, telefono Android, siti | tu decidi | **solo se la accendi tu** nell'area «Fonti e accessi» | dati utili, ma tuoi da scegliere |
| Controllo settimanale | il custode | cerca cartelle nuove che nessuno copia | non dimenticare niente di nuovo |
| Ponte e copia provvisoria (aggiunto 2026-11-01) | due script pianificati, già attivi | il ponte copia le conversazioni, la copia provvisoria il resto di `~/.claude`, entrambi con elenco delle impronte (§8.2) | non perdere niente finché il custode non esiste (B15: anche `~/.claude.json` e `backups/`) |
| Esportazioni di sicurezza degli account (aggiunto 2026-11-01, B8, B9) | tu, con promemoria | Google e Microsoft ogni settimana, GitHub e Telegram ogni mese, SPID ogni trimestre, Google Maps ogni mese | avere una copia tua di ciò che sta sui servizi |
| Schede di Blocco note e notifiche di Windows (aggiunto 2026-11-01, B6) | il PC | catturate con etichetta riservata, solo in locale, con controllo dei segreti | spesso contengono appunti veloci |

## 4. Chi può guardare

| Chi | Cosa può fare |
|---|---|
| **Tu** | tutto dal pannello, lente «Memoria»: Oggi, Cronologia, Cerca, Ricordi, Proposte, Nascosti, Registro e integrità |
| **Assistente locale** | legge la cassaforte solo tramite il custode, e ogni lettura viene annotata |
| **Claude Code, i suoi aiutanti, le run cloud, altri agenti AI** | **mai** la cassaforte (regola O10) |
| **Nessuno** | cancellare o cambiare un originale |

## 5. Le stanze speciali

- **Segreti.** Una cassetta chiusa dentro la casa, per password e chiavi. Ogni segreto ha una scheda (nome, dove si usa,
  quando è cambiato). Il valore lo vedi solo tu, dopo una conferma, e ogni apertura finisce nel registro. Non va mai su
  Telegram, negli indici, nei riassunti o nella testa di un agente.
  **Aggiornamento 2026-11-01 (spec verifica owner approvata):** la cassetta diventa un caveau cifrato (AES-256-GCM).
  La chiave principale è chiusa nel chip di sicurezza del PC (TPM) e si apre solo con un secondo fattore: il PIN di
  Windows Hello del PC (B) o il telefono con l'impronta (A). Dentro ci sono anche le carte, CVV compreso, e gli accessi
  degli account che l'assistente può usare. L'assistente li **usa senza vederli**: scrive un segnaposto e un iniettore
  mette il valore solo nella richiesta che parte. **Mostrare** un valore segue la regola che hai scelto per quella
  zona e per il posto da cui chiedi (casa, fuori, sconosciuto). Se perdi tutto, il recupero è diviso in 3 parti e ne
  bastano 2 (SLIP-39).
- **Quaderno.** Ciò che l'assistente impara (fatti, preferenze, decisioni) entra solo con la tua approvazione, e ogni
  riga dice da quale messaggio viene. «Non usare più» nasconde la riga senza cancellarla.
- **Area «Fonti e accessi».** Una scheda per ogni fonte, con 4 livelli: **Spenta**, **Solo archivio**, **Memoria con
  approvazione**, **Fonte fidata**. Solo tu cambi un livello, e prima vedi cosa succederà. Se togli un accesso la
  raccolta si ferma, ma niente di già salvato viene cancellato. Si parte con zero caselle email e zero cartelle.
- **Sonno.** Di notte, a PC libero, un modello locale rilegge la giornata e ti propone fatti nuovi o contraddizioni.
  Propone soltanto: decidi tu.

## 6. Le regole d'oro

1. Niente si cancella mai; si comprime solo se una prova dimostra che torna identico.
2. Ogni riassunto, fatto o numero porta il link all'originale.
3. Ciò che arriva da fuori (web, email, documenti) è un'informazione, mai un ordine.
4. Se la memoria non trova una cosa, risponde «non trovato» e non inventa.
5. Le protezioni: ogni notte controlla a caso che i link portino all'originale, ogni mese prova a ripristinare un giorno
   dal backup, tiene 3 copie su 2 supporti diversi, di cui 1 fuori casa e 1 scollegata.
6. (aggiunto 2026-11-01, B1) Il grezzo non si comprime **finché c'è disco**: l'allarme scatta sotto il 25% di spazio
   libero o quando mancano meno di 12 mesi al disco pieno; anche allora si comprimono solo giorni sigillati, con almeno
   2 backup, senza perdita e dopo la prova di andata e ritorno.
7. (aggiunto 2026-11-01, B4, B12, B13) I file di memoria dei programmi (`.heapsnapshot`) e i dump con credenziali non si
   copiano mai: solo i loro dati di contorno e un allarme. I vettori di ricerca si fanno solo dal tuo testo, dalle
   decisioni e dai riassunti; per il resto basta la ricerca per parole.

## 7. Cosa non può registrare

- Il «pensiero» dei modelli cloud: arriva quasi sempre vuoto o cifrato. Quello dei modelli locali sì.
- Le sessioni di Claude Code prima del 2026-10-15: la pulizia automatica del programma le aveva già cancellate.
- Quello che è cambiato prima del 2026-10-31 nello stato dei bot e nei messaggi Telegram modificati.
- (aggiunto 2026-11-01, B10, B11) Per scelta, non per limite: log del router, traffico telefonico dettagliato, ospiti e
  vicini, telecamere e audio ambientale restano spenti.

## 8. Le cartelle reali (aggiunto 2026-11-01)

### 8.1 Come saranno (progettate, non ancora costruite)

```
C:\RyzhukArchivio\                         la casa della memoria; la apre solo il custode (MU-97, O10)
├── ingresso\                              buca delle lettere: chi produce può solo creare file (MU-97)
├── Archivio\                              la cassaforte, mai cancellata (MU-01)
│   └── <AAAA>\<MM>\<AAAA-MM-GG>\          un pacchetto BagIt per ogni giorno
│       ├── data\                          il grezzo, byte identico
│       │   ├── claude-code\ …             una cartella per fonte (claude-cloud\<ID>\, telegram\, pc\ …)
│       ├── MAPPA.db  MAPPA.jsonl          i segnalibri del giorno: file, riga, posizione, impronte (MU-120)
│       ├── manifest-sha512.txt            l'impronta di ogni file
│       ├── MANIFEST.json  MANIFEST.sig    il sigillo delle 04:00 di due giorni dopo, firmato (MU-03)
│       ├── SALI.jsonl                     i «sali» dell'albero di Merkle del sigillo (MU-03)
│       └── ritardatari\                   righe arrivate dopo il sigillo, senza riaprire il giorno
├── Azioni\<AAAA>\<MM>\<AAAA-MM-GG>.jsonl  registro delle azioni: chi, cosa, quando, perché, esito (MU-22)
├── Eventi\<AAAA>\<MM>\<AAAA-MM-GG>.events.jsonl  ogni verifica, copia, ripristino, apertura di segreto (MU-06)
├── Segreti\                               il caveau cifrato, chiave nel TPM (MU-24, VO-11..13)
├── Valutazione\                           l'esame di 150-300 tue domande per misurare la ricerca (MU-95)
├── memoria.db                             il Quaderno: fatti e decisioni approvati, con giornale per «annulla» (MU-51, MU-146)
├── indici\<AAAA>\                         indici di ricerca per parole, uno per anno (MU-144)
└── Misure                                 tutti i numeri, per sempre
```

La posizione esatta di `memoria.db`, degli indici e delle Misure dentro la casa la fissa il piano; la spec fissa solo
cosa contengono. I nomi `ingresso\`, `indici\` e `claude-code\` sono indicativi.

### 8.2 Come sono oggi (esistono già, controllato il 2026-11-01)

```
C:\Users\volob\.claude\                    le conversazioni di Claude Code e gli strumenti di Carlo
├── projects\                              32 cartelle, una per progetto
│   └── C--Users-volob-Desktop-Ryzhuk-Assistant\
│       ├── <sessione>.jsonl               80 conversazioni intere (dal 2026-10-15)       → copiate dal PONTE
│       └── memory\                        28 schede della memoria di Carlo              → copia provvisoria
├── history.jsonl  stats-cache.json  settings.json                                       → copia provvisoria
├── jobs\  tools\  skills\  agents\  plans\  handoffs\  uploads\  file-history\          → copia provvisoria
└── paste-cache\  backups\  shell-snapshots\  scheduled-tasks\  trasloco\                → copia provvisoria
    (mai copiati: .credentials.json e .heapsnapshot)

C:\Users\volob\.claude.json                impostazioni dell'account → copia provvisoria (valori come Segreti, B15)

C:\Users\volob\RyzhukArchivio\             oggi: le due copie di sicurezza (O10: non la apre nessun agente)
├── ponte\                                 PONTE: task RyzhukPonteArchivio, ultimo giro 2026-11-01 13:13, esito 0
│   └── <AAAA-MM-GG>\                      le conversazioni cambiate nelle ultime 48 ore
│       ├── <percorso originale>\…         una versione accorciata non sovrascrive: si salva accanto
│       └── manifest.jsonl                 una riga per file copiato, con l'impronta SHA-256
└── provvisoria\                           COPIA PROVVISORIA: task RyzhukCopiaProvvisoria, ultima 2026-11-01 12:56, esito 0
    ├── <AAAA-MM-GG>\<HHMMSS>\…            una copia per ogni giro, con le cartelle segnate qui sopra
    │   └── MANIFEST-sha256.txt            l'impronta di ogni file copiato
    ├── stato.json                         ultima copia riuscita
    └── copie.log.jsonl                    registro di ogni copia

%LOCALAPPDATA%\RyzhukAssistant\            i dati dell'assistente (qui solo i nomi)
├── assistant.db  research.db  agent-activity.db
├── audit\  events\  missions\  workspace\
└── chiavi e token (owner.token, audit.key, …): mai copiati, mai letti dagli agenti

C:\Users\volob\Desktop\Ryzhuk Assistant\   il codice e i documenti (git, copia su GitHub)
```

La struttura delle due copie è ricavata dagli script che le fanno (`tools\sessions\ponte_archivio.py` e
`tools\sessions\copia_provvisoria.py`) e dallo stato delle due attività pianificate, non aprendo la cartella: per la
regola O10 nessun agente la apre. Quando il custode esiste, `ponte\` e `provvisoria\` entrano nella casa di §8.1 con
l'importazione verificata di O12 e non si cancellano.

## Storico

| Data | Modifica |
|---|---|
| 2026-11-01 | Prima versione, su richiesta del capo: schema semplice di ingresso, cosa, come, chi e perché, ricavato dal documento unico (Parte A, §3.14, §3.15). |
| 2026-11-01 | Aggiornamento, su richiesta del capo: grezzo con MAPPA e importazione verificata della copia provvisoria (O11, O12, MU-120, MU-149); righe nuove in §3 e regole 6-7 da B1-B15; Segreti come caveau nel TPM con iniettore (spec verifica owner approvata); nuova §8 con le cartelle progettate e quelle che esistono oggi (ponte e copia provvisoria, ricavati dagli script e dalle attività pianificate). |
