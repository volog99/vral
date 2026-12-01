# Memoria unica di Ryzhuk.Assistant — documento di progetto

Data: 2026-10-31 · Stato: proposta, in attesa di approvazione dell'owner; punti aperti E1-E3 decisi dall'owner 2026-10-31 (§6); fonti dimenticate aggiunte il 2026-10-31 (§3.14), con i punti aperti E4-E6; E4 ed E5 decisi dall'owner 2026-11-01 con l'area «Fonti e accessi» (§3.15), E6 aperto · Autore: Carlo (coordinatore)

Punto di ingresso unico per tutta la memoria dell'assistente. Le spec e le ricerche citate restano valide per il dettaglio;
dove questo documento le contraddice, vale la risoluzione della Parte C. Niente di questo documento è implementato:
l'implementazione parte solo dopo l'approvazione dell'owner (regola O9).

## Indice

1. Scopo, fonti e regole dell'owner
   - 1.1 Scopo
   - 1.2 Fonti, dalla più vecchia
   - 1.3 Approvazioni già date, dalla più vecchia
   - 1.4 Regole vincolanti dell'owner (2026-10-31)
   - 1.5 Come leggere i requisiti
2. Parte A — La memoria in 10 minuti
   - 2.1 L'idea in una frase
   - 2.2 Le stanze della casa
   - 2.3 Chi può entrare: le fonti fidate
   - 2.4 Domande di esempio
   - 2.5 Come si dimostra che funziona
   - 2.6 Limiti onesti
3. Parte B — Requisiti normativi
   - 3.1 Archivio
   - 3.2 Fonti di cattura
   - 3.3 Segreti
   - 3.4 Fonti fidate
   - 3.5 Classificazione
   - 3.6 Ricerca e indici
   - 3.7 Conoscenza (registro P11)
   - 3.8 Riassunti periodici
   - 3.9 Misure
   - 3.10 Sonno
   - 3.11 Protezioni e integrità
   - 3.12 Lente «Memoria» e pannello
   - 3.13 Prova
   - 3.14 Fonti dimenticate
   - 3.15 Area «Fonti e accessi»
   - 3.16 Grezzo con punti di riferimento e chiusura dei buchi
4. Parte C — Conflitti tra le fonti e risoluzioni
   - 4.1 Correzioni del 2026-11-01 (C1-C12)
5. Parte D — Fasi ed elenco dei task
   - 5.1 Fase 1 (semplice, dichiarata)
   - 5.2 Fase 2
   - 5.3 Fase 3
   - 5.4 Ordine di esecuzione
6. Parte E — Cosa resta da decidere
   - 6.1 Decisioni B1-B15 (2026-11-01)
- Storico

## 1. Scopo, fonti e regole dell'owner

### 1.1 Scopo

Riunire in un solo documento, approvabile in una volta, archivio integrale, cattura di tutte le fonti, Segreti,
classificazione, ricerca, conoscenza, riassunti periodici, Misure, Sonno, protezioni e lente «Memoria» del pannello
`/assistant`. Vincoli fissi: un PC Windows 11, .NET 10, SQLite, tutto locale, RAM libera obiettivo 6.000 MB, nessuna
GitHub Action (DEC-033).

### 1.2 Fonti, dalla più vecchia

| # | Data e ora | Documento | Sigla | Commit |
|---|---|---|---|---|
| 1 | 2026-10-22 | `CHANGELOG-DECISIONS.md` DEC-033 (costo GitHub Actions) | DEC-033 | — |
| 2 | 2026-10-31 09:41 | `CHANGELOG-DECISIONS.md` DEC-040 (audit spec↔codice: niente cloud per sessioni riservate) | DEC-040 | ecfb64d0 |
| 3 | 2026-10-31 14:40 | `docs/superpowers/specs/2026-10-31-memoria-design.md` (P11, memoria a registro) | P11 | 5ace8f39 |
| 4 | 2026-10-31 15:25 | `docs/research/reports/Memoria a lungo termine assistente.md` | LT | 658f7f27 |
| 5 | 2026-10-31 15:43 | `docs/superpowers/specs/2026-10-31-archivio-memoria-design.md` (archivio; emendamento §13 alle 18:21 e 18:23) | ARC | 37e13251, c8229009, 77882b1e |
| 6 | 2026-10-31 15:43 | `docs/archive/plans/2026-10-31-memoria-fase1.md` (piano P11 fase 1) | PF1 | 9281f9b0 |
| 7 | 2026-10-31 16:44 | `docs/research/reports/Memoria assistente navigazione e gestione.md` | NAV | 8fc296c2 |
| 8 | 2026-10-31 18:26 | `docs/superpowers/specs/2026-10-31-registro-azioni-errori-design.md` | REG | 783a4cc8 |
| 9 | 2026-10-31 18:50 | `docs/research/reports/Memoria totale classificazione e conoscenza.md` (decisioni D1-D13) | TOT | f55d32fb |
| 10 | 2026-10-31 21:55 | `docs/research/reports/Memoria misure numeriche e andamenti.md` (decisioni M1-M13) | MIS | 2846aa62 |
| 11 | 2026-10-31 | Regole vincolanti dell'owner O1-O9 (§1.4) | O1-O9 | — |
| 12 | 2026-10-31 | Risposta dell'owner ai punti aperti E1-E3 (§6), da cui la regola O10 (§1.4) | O10 | — |
| 13 | 2026-10-31 | Osservazione dell'owner «Secondo me c'è qualcosa che non registriamo o che non teniamo conto» e censimento del coordinatore di `~/.claude`, `tools` e `%LOCALAPPDATA%\RyzhukAssistant` (§3.14) | CENS | — |
| 14 | 2026-11-01 | Richiesta dell'owner su E4 ed E5: «vorrei avere un pannello o area dove decide quali accessi e permessi dare» (§3.15) | FAC | — |
| 15 | 2026-11-01 12:09 | `docs/research/reports/Memoria totale buchi e velocità.md` (correzioni C1-C12, requisiti MU-120…MU-148, decisioni B1-B15) | BUCHI | ebd2b464 |
| 16 | 2026-11-01 | Regole dell'owner O11 (grezzo con punti di riferimento) e O12 (copia verificata e ordinata) (§1.4) | O11, O12 | — |

### 1.3 Approvazioni già date, dalla più vecchia

| Data e ora | Cosa | Prova |
|---|---|---|
| 2026-10-31 16:00 | ARC §1-§12 approvata («Sì a tutte», con nessun limite alle approvazioni al giorno, ARC §11) | commit 20a2402a |
| 2026-10-31 22:27 | ARC §13, REG, TOT D1-D13 e MIS M1-M13 approvati («Si a tutte») | commit cc5cca5c |
| 2026-10-31 22:31 | P11 registrata come approvata dall'owner il 2026-10-31 in `docs/DOCUMENTATION_INDEX.md` | commit 79f64c1d |
| 2026-10-31 | Regole O1-O9, che prevalgono su tutte le fonti | brief dell'owner al coordinatore |
| 2026-10-31 | E2 ed E3 approvati con il default; E1 sostituito dalla regola O10 (nessun agente legge il grezzo) | messaggio dell'owner al coordinatore |
| 2026-10-31 | Copia immediata delle cartelle a rischio e aggiunta delle fonti dimenticate a questo documento («Si»); i requisiti di §3.14 restano da approvare con il documento | messaggio dell'owner al coordinatore |
| 2026-11-01 | E4 ed E5 decisi: caselle email e cartelle si scelgono dall'area «Fonti e accessi» (§3.15); i requisiti di §3.15 restano da approvare con il documento | messaggio dell'owner al coordinatore |
| 2026-11-01 | Decisioni B1-B15 di BUCHI approvate con il default (Q6 = A per B15, Q7 = A per B1-B14, §6.1); regole O11 e O12 date dall'owner; i requisiti di §3.16 e le correzioni di §4.1 restano da approvare con il documento | messaggi dell'owner al coordinatore |

### 1.4 Regole vincolanti dell'owner (2026-10-31)

| # | Regola |
|---|---|
| O1 | Niente si cancella mai. La compressione è solo senza perdita, provata da un viaggio di andata e ritorno byte per byte verificato con hash. Aggregati e indici sono copie in più. |
| O2 | Ogni elemento derivato (fatto, punto di riassunto, numero) cita l'evento o il messaggio originale. |
| O3 | Riassunti periodici per giorno, settimana, mese e anno, fatti di punti chiave che linkano gli originali. Mese e anno si costruiscono dagli originali, non da altri riassunti. |
| O4 | L'owner sceglie quali fonti esterne (web, email, documenti) diventano memoria senza approvazione; l'elenco parte vuoto; tutto il resto richiede approvazione (regola anti-avvelenamento). |
| O5 | Password e chiavi DEVONO stare in memoria, nel compartimento cifrato «Segreti»: chiave legata all'utente Windows più chiave di recupero offline una tantum tenuta dall'owner; ogni segreto ha una scheda (nome, dove si usa, quando è stato ruotato); il valore non va mai in indici, riassunti cloud, Telegram o contesto degli agenti; si mostra solo su richiesta esplicita dell'owner con conferma; ogni accesso si registra; le trascrizioni grezze restano byte per byte, segreti compresi; il mascheramento vale solo per ciò che esce dall'archivio. (Nota 2026-11-01, spec verifica owner §12, approvata: l'assistente usa i valori tramite l'iniettore senza vederli; mostrare un valore richiede la regola della zona per il posto da cui si chiede, §7.2 della spec.) |
| O6 | Si conserva la trascrizione di ogni agente AI, qualunque sia il fornitore: byte grezzi più un modello normalizzato unico. |
| O7 | Un registro di tutto ciò che succede sul PC. La fase 1 non richiede diritti di amministratore; Sysmon, USN e PowerShell 4104 arrivano in fase 2 come azioni amministrative dell'owner. |
| O8 | Uno strato «Misure» conserva per sempre ogni valore numerico, per capire velocità e fluidità, confrontare con passato e futuro e trovare le cause. |
| O9 | Nessun tetto giornaliero alle richieste di approvazione. L'implementazione parte solo dopo l'approvazione di questo documento. |
| O10 | (2026-10-31, risposta a E1) Nessun agente legge l'archivio grezzo, in nessuna fase: né Claude Code e i suoi sub agenti, né le run cloud, né altri agenti AI. Al grezzo accede solo l'assistente locale, tramite l'archivista. Anche per l'assistente locale vale O5: i valori dei segreti non entrano nel contesto di alcun modello. |
| O11 | (2026-11-01) «vorrei mantenere anche tutti i file, dati, valori, qualsiasi cosa GREZZO, così come è stato salvato… anche questo deve avere dei punti di riferimento per facilitare e velocizzare la ricerca e il confronto o la verifica». Effetto: i file grezzi restano byte identici e non si risegmentano mai sul posto; ogni elemento derivato punta a file più offset; gli hash servono a confrontare le versioni (MU-120…MU-122). |
| O12 | (2026-11-01) «vorrei che la copia venga verificata, sistemata e organizzata in modo maniacale e perfetto dentro la memoria del assistente». Effetto: la copia provvisoria oraria è solo una rete di sicurezza grezza. L'archivista la importa con verifica degli hash contro i manifest (ogni buco o differenza segnalato), deduplicazione per contenuto, ordine anno/mese/giorno poi fonte e tipo, indice dei punti di riferimento e controlli periodici di fissità (PREMIS fixity, inventario stile OCFL). I byte originali non cambiano mai (MU-149). |
| O13 | (2026-11-01) «Io vorrei che nel archivio del assistente ci sia la trascrizione di ogni chat, sia locale, anche Cloud, dei sub agenti, di tutte le sessioni.» Effetto: rafforza O6 e MU-12. Ogni sessione di ogni programma entra nell'archivio con la sua trascrizione intera: sessioni locali, sottoagenti, sessioni cloud (anche quelle chiuse male), Codex, Cursor e Ollama. Il ponte copia già le sessioni locali e i sottoagenti di Claude Code (`projects\**`); cloud e altri programmi si aggiungono subito al ponte, senza aspettare l'archivista. Ogni sessione nota senza trascrizione diventa un avviso. |
| O14 | (2026-11-01) «Mi raccomando deve essere tutto sistemato e ordinato alla perfezione. Deve essere facilmente e velocemente consultabile e altrettanto veloce e facile recuperare informazioni necessarie» Effetto: rafforza O11, O12 e MU-149. Ogni fonte ha la sua cartella con lo stesso schema (giorno, programma, sessione); ogni giorno ha un indice delle sessioni, una riga per chat con fonte, id, titolo, inizio, ultimo aggiornamento e file; per trovare una chat si legge l'indice, non il grezzo. Il ponte applica la regola subito, prima dell'archivista. |

### 1.5 Come leggere i requisiti

- Ogni requisito è `MU-NN`: una frase verificabile con un test, la fonte (sigla della §1.2 con sezione, D-numero o
  M-numero, oppure regola O) e la fase (1, 2 o 3).
- Precedenza: O1-O12, poi questo documento, poi le fonti di dettaglio.
- Le fasi di questo documento raggruppano il lavoro; le etichette interne delle fonti (per esempio F2a di ARC §10)
  restano solo come riferimento.

## 2. Parte A — La memoria in 10 minuti

### 2.1 L'idea in una frase

La memoria dell'assistente è una casa dove niente si butta: tutto ciò che succede entra in una cassaforte così com'è, e
tutto il resto (etichette, indice, quaderno, riassunti, numeri) sono copie in più che rimandano sempre all'originale.

### 2.2 Le stanze della casa

- **La cassaforte (archivio).** Ogni messaggio di ogni sessione con un'intelligenza artificiale (Claude Code sul PC e
  nel cloud, Codex, Cursor, Ollama, DeepSeek, ChatGPT, claude.ai), ogni messaggio Telegram, il registro delle azioni e il
  diario del PC entrano qui byte per byte, in una cartella per anno, mese e giorno. Due giorni dopo, alle 04:00, il giorno
  si sigilla: un'impronta matematica (hash e firma) fa scoprire anche un solo byte cambiato, e su Telegram arriva un
  messaggio per ogni sigillo. Solo un servizio dedicato, l'archivista, può scrivere; nessuno può cancellare. Più avanti i
  giorni vecchi si comprimono, ma solo se una prova dimostra che, decompressi, ridanno esattamente gli stessi byte.
- **Le etichette (classificazione).** Ogni cosa riceve etichette fisse: chi l'ha detta, quando, quale progetto, quale
  task, se è una decisione, un errore o una spesa, quanto è riservata, da dove viene. Se un'etichetta cambia, quella
  vecchia resta nella storia.
- **L'indice (ricerca).** Come l'indice analitico di un libro: trova per parole, anche senza accenti e con parole a metà,
  e più avanti anche per significato. Ogni risultato porta al punto esatto dell'originale. Se non trova niente risponde
  «non trovato», invece di inventare.
- **Il quaderno (conoscenza).** Qui stanno fatti, preferenze, decisioni e procedure che l'assistente ha imparato. Ogni
  riga cita il messaggio da cui viene. «Non usare più» non cancella: mette via la riga e la nasconde, e la puoi
  riprendere.
- **I riassunti.** Per ogni giorno, settimana, mese e anno, una lista di punti chiave; ogni punto ha il link agli
  originali. Il riassunto di un mese si fa rileggendo gli originali del mese, non i riassunti dei giorni: così un errore
  non si copia da un riassunto all'altro.
- **Le Misure.** Il quaderno dei numeri: durata del gate, test, RAM libera, costo del cloud, token, tempi di risposta, e
  i valori del PC ogni 10 secondi. Si tengono tutti, per sempre, ognuno con il suo punto d'origine. Servono a capire se
  l'assistente diventa più veloce o più lento, a confrontare con il passato e a trovare la causa di un cambiamento.
- **I Segreti.** Una cassetta chiusa a chiave dentro la casa, per password e chiavi. La chiave è legata al tuo utente
  Windows; in più c'è una chiave di riserva che tieni tu, su carta, fuori dal PC. Ogni segreto ha una scheda: nome, dove
  si usa, quando è stato cambiato. Il valore non finisce mai in indici, riassunti, Telegram o nel contesto di un agente.
  Lo vedi solo se lo chiedi tu, con una conferma, e ogni apertura viene scritta nel registro. Le trascrizioni originali
  nella cassaforte restano identiche, segreti compresi: il segreto si copre solo in ciò che esce dalla cassaforte.
- **Il Sonno.** Di notte, quando il PC è libero e la RAM lo permette, un modello locale rilegge la giornata e prepara
  proposte: un fatto nuovo, una contraddizione, una procedura da aggiornare. Non scrive mai da solo nel quaderno: propone,
  e decidi tu.
- **Le protezioni.** Ogni notte si riapre a caso un gruppo di citazioni per controllare che portino davvero
  all'originale. Ogni mese si prova a ripristinare un giorno dal backup. Le copie sono 3, su 2 supporti diversi, 1 fuori
  casa, 1 scollegata, con 0 errori alla verifica. Ciò che arriva da fuori (pagine web, email, documenti) è un dato, mai
  un ordine.
- **La lente «Memoria» nel pannello.** Sette viste: Oggi, Cronologia, Cerca, Ricordi, Proposte, Nascosti, Registro e
  integrità. Le approvazioni non hanno un limite al giorno; quelle non decise passano in «Scadute» dopo 30 giorni e si
  possono riprendere. Quello che guardi nella lente non entra nella testa dell'assistente.

### 2.3 Chi può entrare: le fonti fidate

Tu scegli quali fonti esterne (un sito, una casella email, una cartella di documenti) diventano memoria senza chiederti
ogni volta. L'elenco parte vuoto. Tutto il resto entra nel quaderno solo dopo la tua approvazione: è la difesa contro chi
prova ad «avvelenare» la memoria con testi scritti apposta. Anche dalle fonti in elenco le cose restano informazioni,
mai istruzioni. I repository e gli strumenti del progetto non sono fonti esterne.

### 2.4 Domande di esempio

| Domanda | Come risponde |
|---|---|
| «Cosa abbiamo deciso ieri su CASA-SPEC1?» | La data di «ieri» la calcola il programma, non il modello; la ricerca trova le decisioni di quel giorno; la risposta elenca i punti, ognuno con il link al messaggio originale. |
| «Il gate è più lento di ottobre?» | Il modello sceglie la misura giusta da un catalogo, il programma fa il conto, il numero entra nella risposta solo se un controllo lo ritrova nei dati. Con pochi dati la risposta è «dati insufficienti». |
| «Perché ieri il PC era lento?» | Si guardano i numeri del PC di ieri accanto ai cambiamenti (aggiornamenti, nuove versioni, task partiti) e ai programmi attivi; la risposta indica le cause probabili con le prove. |
| «Qual è la password del router?» | La scheda dice dove si usa e quando è stata cambiata; il valore compare solo nel pannello dopo la tua conferma, mai su Telegram, e l'accesso finisce nel registro. |
| «Che errori hanno ripetuto gli agenti questo mese?» | Il registro errori mostra gli errori ricaduti, la protezione aggiunta e il link all'episodio. |
| «Quanto abbiamo speso in cloud questa settimana?» | Somma dei costi dichiarati dai fornitori, o stima da un listino datato quando il costo manca, con il dettaglio per run. |

### 2.5 Come si dimostra che funziona

Prima di fissare i numeri si misura una settimana vera. Poi c'è un esame: da 150 a 300 domande tue, con la risposta
giusta già nota. Il punteggio si confronta con una semplice ricerca di testo e diventa anch'esso una Misura, ripetuta a
ogni cambiamento dell'indice o dei modelli.

### 2.6 Limiti onesti

- Il «pensiero» interno dei modelli cloud non si può catturare: Claude lo restituisce quasi sempre vuoto o cifrato
  (1.919 blocchi vuoti su 2.302 misurati). Si salva ciò che arriva. Ollama invece lo restituisce completo.
- Le sessioni di Claude Code precedenti al 2026-10-15 sono perse: la pulizia automatica del programma le aveva già
  eliminate. Per le run cloud chiuse prima della cattura delle trascrizioni si proverà un recupero su una run sola.
- Il diario completo del PC (Sysmon, USN, PowerShell 4104) richiede diritti di amministratore: arriva in fase 2, con una
  tua azione.
- I volumi sono stime finché non si misurano. Misurato finora: circa 30 GB l'anno di grezzo per il solo Claude Code; con
  tutte le fonti la stima è 35-80 GB l'anno.
- La regola O10 protegge l'archivio. I file originali che i programmi scrivono come `volob` restano leggibili dagli
  agenti finché esistono nella loro cartella (per esempio `~/.claude/projects`, le sessioni di Codex) e così anche la
  copia una tantum in `C:\Users\volob\RyzhukArchivio\`, finché ARC1D non la importa nell'archivio protetto.
- Il 2026-10-31 il censimento (§3.14) ha trovato cartelle che nessuna fonte copriva. Le cartelle a rischio di
  cancellazione o riscrittura di `~/.claude` e `tools` sono state copiate subito in
  `C:\Users\volob\RyzhukArchivio\claude-extra-2026-10-31\` (14.006 file, 1.745,1 MB, conteggi e byte uguali
  all'origine, `MANIFEST-sha256.txt` con 0 errori). Esclusi di proposito `.credentials.json` e i dati del prodotto,
  che contengono chiavi. Ciò che è cambiato prima di quel giorno nello stato dei bot, nei messaggi Telegram modificati e
  nel reflog oltre i 90 giorni (30 per i commit non più raggiungibili, come i rami cancellati) è perso.
- Le esportazioni di ChatGPT e claude.ai richiedono un tuo clic: il sistema ti ricorda quando farle.
- La fase 1 è volutamente semplice: cattura, sigilla, cerca per parole, conta i numeri esatti, protegge i segreti. La
  ricerca per significato, i riassunti scritti da un modello e i confronti statistici arrivano dopo.

## 3. Parte B — Requisiti normativi

### 3.1 Archivio

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-01 | Ogni byte catturato si scrive in `C:\RyzhukArchivio\Archivio\<AAAA>\<MM>\<AAAA-MM-GG>\data\…`, un bag BagIt (RFC 8493, manifest SHA-512) per giorno, e nessun processo cancella o riscrive un byte già scritto. | ARC §4.1, §13.1, §13.9; O1 | 1 |
| MU-02 | Solo `NT SERVICE\RyzhukArchivist` scrive nell'archivio, e un giorno sigillato nega la scrittura anche all'archivista. | ARC §3.3, §10 ARC1C | 1 |
| MU-03 | Il giorno D si sigilla alle 04:00 di D+2 con `MANIFEST.json`, `MANIFEST.sig` Ed25519 e radice Merkle RFC 9162 su foglie salate (`SALI.jsonl`); le righe tardive vanno in `ritardatari` senza riaprire il giorno; ogni sigillo invia un testimone Telegram. | ARC §4.4, §13.3 | 1 |
| MU-04 | Il giorno di una riga è la sua ora in Europe/Rome, l'ordinamento è in UTC, e una sessione a cavallo della mezzanotte si mostra sotto il giorno di inizio con «continua da» nel giorno dopo. | ARC §13.2, §13.9 ARC1E | 1 |
| MU-05 | La deduplica usa `uuid` o hash della riga, mai `message.id`; 5 riscansioni producono 0 duplicati. | ARC §4.2, §10 ARC1A | 1 |
| MU-06 | Ogni evento dopo il sigillo (verifica, copia, ripristino, compressione, accesso a un segreto) si scrive in `Eventi\<AAAA>\<MM>\<AAAA-MM-GG>.events.jsonl` con vocabolario PREMIS. | ARC §13.1; O5 | 1 |
| MU-07 | Le viste `Viste\<AAAA>\<MM>\…\<HHMM>-<slug>.md` con ancore `#m<n>` e gli `INDICE.md` di giorno, mese, anno e globale si rigenerano dal grezzo byte per byte identici. | ARC §5.1, §5.2, §13.9 ARC1E | 1 |
| MU-08 | Il pensiero dei modelli si archivia così come arriva, blocchi vuoti e `signature` cifrata compresi, con `showThinkingSummaries=true`; il pensiero di Ollama si archivia completo. | ARC §4.5 | 1 |
| MU-09 | Il dimensionamento usa il valore misurato (88 MB/giorno, circa 30 GB/anno di grezzo per il solo Claude Code) e un volume dedicato ≥ 1 TB per 5 anni; il peso per giorno e per fonte è una serie Misure. | TOT D12; ARC §4.6 corretto (Parte C n. 1) | 1 |
| MU-10 | Un giorno sigillato da almeno 30 giorni si comprime con zstd solo dopo un viaggio di andata e ritorno che ridà lo SHA-256 del manifest per ogni file; il manifest continua a descrivere i byte originali; la copia in chiaro si sostituisce solo quando il giorno esiste in ≥ 2 copie di backup verificate; l'esito va nel giornale e in `Eventi\`. | O1; MIS M10 | 2 |

### 3.2 Fonti di cattura

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-11 | Claude Code locale (sessioni, `subagents\`, `tool-results\`) si cattura con FileSystemWatcher più scansione ogni 10 minuti; latenza riga→archivio ≤ 60 s con watcher e ≤ 10 min con sola scansione. | ARC §4.2, §10 ARC1C, §13.10 | 1 |
| MU-12 | Ogni run cloud lascia la trascrizione in un tar cifrato prima di uscire dal container, sul ramo orfano `task/<ID>-trascrizione`, senza GitHub Actions; `queue-check` segnala ogni run chiusa senza pacchetto; l'archivista decifra, verifica il manifest e archivia in `data\claude-cloud\<ID>\…`. Decisione dell'owner 2026-11-01: A (cifratura con una chiave pubblica nel repo; la chiave privata solo sul PC; finché manca l'archivista lo fa il ponte). Nota 2026-11-01: la documentazione Anthropic non offre esportazione delle sessioni cloud (`--teleport` non copia i messaggi compattati nel cloud), quindi MU-12 è l'unica via. | ARC §13.10; DEC-033 | 1 |
| MU-13 | Codex CLI, Cursor (righe cambiate tramite API di backup SQLite più una copia iniziale completa), Codex cloud, ChatGPT e claude.ai hanno ciascuno un adattatore che archivia i byte grezzi così come arrivano, con il livello di fedeltà A-D dichiarato. | O6; TOT «Otto fonti AI», D9 | 1 |
| MU-14 | Ollama e DeepSeek si catturano tramite un proxy di loopback che inoltra le chiavi senza modificarle e restituisce al client risposte byte identiche. | TOT «Il proxy di cattura», D4 | 1 |
| MU-15 | Ogni fonte AI ha un solo modello normalizzato (Conversation/Message/Part/Span/Provenance) che supera il test «mappato + ext == originale»; le forme sconosciute vanno in quarantena e non si scartano; ogni versione del normalizzato si conserva. | O6; TOT «Il modello canonico» | 2 |
| MU-16 | Il sistema ricorda all'owner l'export di claude.ai ogni settimana (link valido 24 h), di ChatGPT ogni mese e di Telegram, e l'export scaricato entra come grezzo di fedeltà C. | TOT D7 | 1 |
| MU-17 | Ogni update Telegram si scrive in archivio prima di confermare l'offset al server. | TOT D8 | 1 |
| MU-18 | Il registro del PC di fase 1, senza diritti di amministratore, cattura finestra in primo piano, inattività, processi, i canali EventLog leggibili da utente e i file osservati, in `data\pc\<produttore>.events.jsonl` con busta CloudEvents, campo `why` e id UUIDv7; appunti, schermo e audio restano spenti. | O7; TOT «Il registro del PC», D5 | 1 |
| MU-19 | In fase 2, come azioni amministrative dell'owner: Sysmon profilo Balanced dopo 14 giorni di fase 1, journal USN, 4688, e 4104 solo con Protected Event Logging attivo. | O7; TOT D1, D2, D3 | 2 |
| MU-20 | La cronologia del browser entra come istantanea settimanale con etichetta personale AMBER, e GitHub (issue, PR, run) entra tramite REST con ETag. | TOT D6, «Le fonti fuori dal PC» | 2 |
| MU-21 | Ogni giorno si produce un rapporto di copertura per fonte, e ogni buco genera un evento `capture.gap` visibile nella lente. | TOT «Id, tempo e buchi» | 1 |
| MU-22 | Il registro azioni scrive un file per giorno `C:\RyzhukArchivio\Azioni\<AAAA>\<MM>\<AAAA-MM-GG>.jsonl` con chi, cosa, perche, esito, rif e catena `prev`, tramite `azioni_hook.py` e `azioni.py log`, con hook ≤ 30 ms medi e ≤ 80 ms p95. | REG §1, §5 | 1 |
| MU-23 | Il registro errori `docs\process\ERRORI-AGENTI.jsonl` (vista .md generata) usa categorie fisse e gli stati aperto → protezione in corso → prevenuto (solo con prova rossa) → ricaduto, importa lo storico senza cancellare, e i brief ricevono al massimo 5 voci passate. | REG §2 | 1 |

### 3.3 Segreti

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-24 | Il compartimento cifrato «Segreti» usa una chiave legata all'utente Windows più una chiave di recupero offline generata una volta e consegnata all'owner, e il ripristino con la sola chiave di recupero su un profilo pulito ridà valori identici. (Nota 2026-11-01, spec verifica owner §12, approvata: la chiave principale è sigillata nel TPM e si apre solo con un secondo fattore, B Windows Hello o A telefono; il recupero è SLIP-39 2 su 3 al posto della chiave di recupero unica.) | O5; MIS M11; P11 §9; VO-11..13 | 1 |
| MU-25 | Ogni segreto ha una scheda con nome, dove si usa, data dell'ultima rotazione e id d'origine (evento o file da cui è entrato). | O5; O2 | 1 |
| MU-26 | I file di credenziali (`~/.codex/auth.json`, `~/.claude/.credentials.json`, `~/.ollama/id_ed25519` e simili) e i valori di autenticazione visti dal proxy entrano in Segreti cifrati con scheda; nella cattura del proxy resta il segnaposto `⟦segreto:S-…⟧` e la ricomposizione ridà i byte originali. | O5; TOT «Il proxy di cattura» corretto (Parte C n. 5) | 1 |
| MU-27 | Le trascrizioni grezze restano byte per byte, segreti compresi; il mascheramento si applica a ogni copia che esce dall'archivio: viste, indici, riassunti, `open` verso qualunque modello o agente (locali compresi), Telegram, Misure. | O5; ARC §4.6, §6 corretto (Parte C n. 8) | 1 |
| MU-28 | Su un corpus di 50 segreti noti iniettati nelle catture, si trovano 0 valori in chiaro in indici, viste, DB Misure, payload cloud, messaggi Telegram e contesto degli agenti. | O5; ARC §10 ARC1E | 1 |
| MU-29 | Il valore di un segreto si mostra solo nel pannello, su richiesta esplicita dell'owner con conferma, mai su Telegram; ogni accesso, riuscito o negato, si registra con chi, quando e quale scheda nel registro azioni e in `Eventi\`. | O5; ARC §13.7 corretto (Parte C n. 7) | 1 |
| MU-30 | Un hook di guardia blocca la lettura diretta di `C:\RyzhukArchivio\Archivio\` e del compartimento Segreti da parte degli agenti, che leggono solo tramite strumenti che mascherano. | O5 | 1 |
| MU-97 | (aggiunto 2026-10-31, O10) L'ACL di `C:\RyzhukArchivio\Archivio\` e del compartimento Segreti dà la lettura solo all'account dell'archivista (`NT SERVICE\RyzhukArchivist`). `volob`, e quindi ogni agente, non ha né lettura né elenco. I produttori che girano come `volob` (ponte, hook) consegnano solo in una cartella d'ingresso, con il solo diritto di creare file. L'assistente locale legge il grezzo solo tramite l'API dell'archivista, con l'autenticazione dell'owner. Test: lettura ed elenco come `volob` → negati; una consegna nell'ingresso → archiviata entro 60 s. | O10; O5 | 1 |
| MU-31 | Quando il registro azioni maschera il testo di un comando, lo span originale che contiene un segreto va cifrato in Segreti e la riga ne cita l'id `S-…`. | REG §3 corretto (Parte C n. 6); O1; O5 | 1 |
| MU-32 | I record P11 di livello `secret` contengono solo il riferimento alla scheda `S-…`, mai il valore. | P11 §9 (domanda 2 decisa da O5) | 1 |
| MU-33 | La rotazione di un segreto aggiunge una versione nuova e le versioni precedenti restano cifrate e leggibili con le stesse regole. | O1; O5 | 1 |

### 3.4 Fonti fidate

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-34 | L'elenco delle fonti esterne che diventano memoria senza approvazione parte vuoto, lo modifica solo l'owner, e ogni aggiunta o revoca è un atto firmato per singola fonte. | O4; MIS M12 | 1 |
| MU-35 | Il contenuto di una fonte esterna fuori elenco resta solo grezzo d'archivio e diventa conoscenza o contesto solo dopo un'approvazione dell'owner nella vista Proposte. | O4; ARC §8; P11 §6 | 1 |
| MU-36 | Anche da una fonte in elenco il contenuto resta `trust=external` con taint ereditato, è dato e mai istruzione o preferenza, e il gate di lineage `ControlPlaneGate` blocca ogni azione con origine esterna. | ARC §8; O4 | 1 |
| MU-37 | Repository e strumenti propri del progetto sono interni (`trust=tool`) e non entrano nell'elenco delle fonti esterne. | MIS M12 | 1 |
| MU-38 | La sensibilità segue TLP (CLEAR e GREEN possono andare al cloud, AMBER solo locale, RED mai in un prompt) e sale soltanto, salvo atto dell'owner. | ARC §8 | 1 |
| MU-39 | Una ricostruzione in ombra settimanale di indici e riassunti dal grezzo produce un diff che fa da rilevatore di avvelenamento. | ARC §8, §10 ARC3C | 2 |

### 3.5 Classificazione

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-40 | Ogni elemento riceve le 7 faccette deterministiche del registro SKOS, salvate in `classifier_run` e `assignment` con stato current/superseded, e una riclassificazione aggiunge righe senza sovrascriverne. | TOT «Dieci faccette»; O1 | 1 |
| MU-41 | Ogni elemento porta il tag `purpose`. | TOT D13 | 1 |
| MU-42 | Esiste una mappatura dichiarata e testata su tutti i valori tra faccette dell'archivio e assi area/forma di P11, e tra le scale di fiducia owner/assistant/tool/external e sealed/owner/derived/external. | P11 §4.2, §4.3; TOT «Le dieci faccette»; Parte C n. 20 | 1 |
| MU-43 | Le 3 faccette non deterministiche usano un modello locale distillato (TnT-LLM, GLiNER2), e ogni cambio di tassonomia è solo una proposta all'owner. | TOT «La pipeline», D11 | 2 |
| MU-44 | Ogni errore degli agenti riceve failure mode MAST e `fault_locus`. | TOT «Gli errori degli agenti»; REG §2.2 | 2 |

### 3.6 Ricerca e indici

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-45 | `archivio-indice.db` è separato e ricostruibile da zero con conteggi identici, con FTS5 `unicode61 remove_diacritics 2` più trigram, strumenti `search` e `open` senza percorso di scrittura, e mai risultati `hidden`. | ARC §6, §10 ARC2A | 1 |
| MU-46 | Ogni risultato cita id e ancora dell'originale, e senza risultati la risposta è «non trovato». | ARC §6; O2 | 1 |
| MU-47 | Le date relative si risolvono nel codice (Microsoft Recognizers-Text), mai dal modello. | ARC §6, §10 ARC2B | 2 |
| MU-48 | La ricerca ibrida aggiunge sqlite-vec, fusione RRF k=60 e rerank con Qwen3-Embedding-0.6B e Qwen3-Reranker-0.6B locali mai residenti, e il server MCP `ryzhuk-archivio` espone `search`, `open` e `list_decisions`. | ARC §6, §10 ARC2B, ARC2C; TOT D10 | 2 |
| MU-49 | L'indice ha tre livelli: caldo (90 giorni, detail=full più trigram, vettori int8), tiepido (da 90 giorni a 2 anni, detail=column, binari 1024d), freddo (detail=none più tabella trigram di identificatori e percorsi, binari 256d in mmap). | TOT «I tre livelli», D10 | 2 |
| MU-50 | Le ricostruzioni sono blu-verde con `index_cursor`, e le generazioni superate si conservano compresse senza perdita, mai cancellate automaticamente, con il peso misurato. | TOT «Indici versionati e query»; O1; Parte C n. 3 | 2 |

### 3.7 Conoscenza (registro P11)

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-51 | La conoscenza vive in `memoria.db`, copiata dalle tabelle di memoria di `assistant.db` con conteggi uguali, e le tabelle originali non si eliminano. | P11 D7, §4.1; PF1 | 1 |
| MU-52 | Ogni record ha ULID, area, forma, origin, `origin_ref`, `parents`, fiducia, taint, due tempi, catena di versioni, accesso e stato active/dormant/in_conflict/archived. | P11 §4.3 | 1 |
| MU-53 | Nessun DELETE fisico sulle righe di memoria: «Non usare più» porta a `archived` più `hidden`, la conservazione porta a `dormant`, e i trigger dello schema v3 rifiutano ogni DELETE con allow-list vuota. | P11 D6, §3.2; PF1 MEMARCH1A1, MEMARCH1T; O1 | 1 |
| MU-54 | Un record derivato senza una citazione risolvibile verso un id d'archivio o un messaggio originale non entra nello stato `active`. | O2; P11 §4.3 | 1 |
| MU-55 | I comandi dell'owner sono atti firmati con id e hash, mai testo, e le route `/memories` non hanno DELETE. | P11 §4.6, §4.8 | 1 |
| MU-56 | Il richiamo fonde 4 canali con RRF, emette l'evento `memory.recall` e cita con `[m:id]` spiegando perché ricorda. | P11 §4.4 | 2 |
| MU-57 | L'import dei file di Carlo conferma in blocco la fiducia per `user` e `feedback` con un atto firmato, il resto voce per voce. | P11 §9 (default approvato) | 2 |
| MU-58 | Le cinque proiezioni di conoscenza (nucleo, episodi, fatti, procedure, grafo) si ricostruiscono dal grezzo con contratti ODCS, eventi OpenLineage, `projection_state` e budget di contesto dichiarati. | TOT «Cinque memorie», «Il budget del contesto» | 3 |

### 3.8 Riassunti periodici

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-59 | Per ogni giorno, settimana, mese e anno chiuso esiste un riassunto di punti chiave, e ogni punto linka almeno un originale con id e ancora. | O3; O2 | 1 |
| MU-60 | L'input di ogni riassunto periodico sono span originali scelti con segnali deterministici (decisioni, errori, eventi di cambiamento, anomalie Misure, span citati dai riassunti di sessione risolti agli originali), e nessun job legge il testo di un altro riassunto. | O3; ARC §5.2 corretto (Parte C n. 11) | 1 |
| MU-61 | Ogni rigenerazione di un riassunto crea una versione nuova e le precedenti restano. | ARC §7; O1 | 1 |
| MU-62 | Ogni riassunto periodico contiene la sezione «Numeri chiave» calcolata dai punti grezzi delle Misure, ogni numero con la sua ricetta. | MIS «Riassunti periodici fatti di punti chiave citati» | 1 |
| MU-63 | I riassunti scritti da modello usano Claude cloud con Citations API solo su testo mascherato di sessioni sotto `confidential`, e un modello locale per le altre. | ARC §7; DEC-040 | 2 |
| MU-64 | Ogni riga scritta da modello passa validatore, verificatore MiniCheck e giudice solo sulle righe rifiutate, e le righe senza supporto vanno in «Non verificato». | ARC §7, §10 ARC3A, ARC3B | 2 |

### 3.9 Misure

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-65 | Ogni valore numerico misurato si conserva per sempre come punto con nome, unità UCUM, tipo di punto OTel, identità di serie (nome, versione della misura, versione del metodo, istantanea della macchina) e impronta di contesto, e zero è distinto da mancante. | O8; MIS «Ogni misura ha un nome» | 1 |
| MU-66 | Ogni punto riapre il suo byte d'origine con SHA-256 uguale, e ogni numero derivato ha una ricetta con esempio e radice Merkle degli id che contribuiscono. | O2; MIS «La ricetta di ogni numero derivato» | 1 |
| MU-67 | L'estrazione è di livello A (parser esatti) in fase 1, B (Drain) e C (quantità citate con Recognizers-Text) in fase 2, D (modello locale, con il valore presente letteralmente nello span) in fase 3. | MIS M2 | 1, 2, 3 |
| MU-68 | Il campionatore del PC legge circa 20 valori ogni 10 s, il grezzo va nel bag del giorno, e il Parquet zstd mensile entra solo dopo una prova di andata e ritorno; gli aggregati sono copie in più. | MIS M1, «La prova del viaggio di andata e ritorno»; O1 | 1 |
| MU-69 | I tre obiettivi misurati sono gate p90 sotto la mediana di ottobre +10%, tetto settimanale di costo cloud e RAM libera ≥ 6.000 MB. | MIS M6 | 1 |
| MU-70 | Il costo è quello dichiarato dal fornitore, altrimenti una stima da una tabella prezzi datata, con l'etichetta «stima». | MIS M13 | 1 |
| MU-71 | Le domande sui numeri in italiano funzionano così: il modello sceglie dal catalogo, il C# calcola, i numeri entrano solo come segnaposto `{{v1}}` controllati da un verificatore, e senza misura la risposta è «non lo misuro». | MIS «Domande in italiano» | 1 |
| MU-72 | Telegram riceve un solo digest al giorno, push solo per consumo del budget o gate rosso ripetuto, più un tocco di soddisfazione da 1 a 5 al giorno. | MIS M5, M9 | 1 |
| MU-73 | Il confronto usa due cancelli (intervallo bootstrap più soglia pratica 5%/2%, ≥ 12 punti per lato), risponde «dati insufficienti» sotto i 5 punti, e usa EWMA λ=0.2, E-Divisive in C# verificato contro Apache Otava, PELT, consenso 2 su 3, baseline con nome e fasce conformal. | MIS M3, M4, «Confrontare col passato» | 2 |
| MU-74 | «Perché è cambiato?» usa eventi di cambiamento, covariate e bisect sulla misura con exit 125 per i commit che non si costruiscono. | MIS «Trovare la causa» | 2 |
| MU-75 | La fluidità dell'assistente si misura con una suite d'oro di 15 compiti × 3 esecuzioni. | MIS M8 | 2 |
| MU-76 | Le abitudini si misurano al minuto con etichetta personale AMBER, solo in locale. | MIS M7 | 2 |
| MU-77 | La vista «Andamento» della lente mostra le serie con sparkline e confronto con le baseline. | MIS «La vista Andamento» | 2 |

### 3.10 Sonno

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-78 | Il Sonno di P11 gira solo con un modello locale, in idle, di notte, con RAM libera sopra `gate_idle` (5 GB), e scrive solo in `mem_proposals`. | P11 §4.5, §9 | 2 |
| MU-79 | I job di riassunto cloud sono separati dal Sonno, possono girare nella stessa finestra idle e lavorano solo su testo mascherato. | ARC §7; DEC-040; Parte C n. 12 | 2 |
| MU-80 | Dopo ogni lavoro locale la RAM libera torna a ≥ 6.000 MB, e i modelli di embedding e rerank non restano residenti. | MIS M6; TOT D10 | 1 |

### 3.11 Protezioni e integrità

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-81 | `archivist verify` ricalcola manifest, firme, sali e radici, e fallisce indicando giorno, file e foglia se cambia 1 byte. | ARC §10 ARC1B, §13.9 | 1 |
| MU-82 | Ogni notte un campione di citazioni (record derivati, punti di riassunto, numeri) si riapre sull'originale, il tasso di citazioni valide è una serie Misure, e una citazione rotta compare nel digest. | O2; ARC §13.4 | 1 |
| MU-83 | Il backup segue 3-2-1-1-0 (3 copie, 2 supporti, 1 fuori sede, 1 offline o immutabile, 0 errori a `archivist verify`), cifrato file per file con AES-256-GCM e chiave offline, con `robocopy` senza `/MIR`. | TOT «Contratti, ricostruzione e backup»; ARC §4.6, §11.2, §11.3 | 1 |
| MU-84 | Ogni mese si ripristina un giorno a caso dal backup con confronto byte per byte, e ogni anno si ripristinano tutte le copie; gli esiti vanno in `Eventi\`. | TOT «Contratti, ricostruzione e backup»; ARC §13.4 | 1 |
| MU-85 | Le verifiche periodiche campionano ogni giorno circa 1/30 dei giorni e validano ogni mese la copia principale, con allarme Telegram su un guasto. | ARC §13.4, §13.9 ARC4C | 2 |
| MU-86 | Il log globale RFC 9162 in `Registro\` con checkpoint C2SP firmato e ancora OpenTimestamps (solo hash del checkpoint) si aggiunge senza Rekor. | ARC §13.4, §13.9 ARC4A, ARC4B | 2 |

### 3.12 Lente «Memoria» e pannello

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-87 | La lente ha 7 viste: Oggi, Cronologia, Cerca, Ricordi, Proposte, Nascosti, Registro e integrità; Registro e integrità mostra sigilli, verifiche, copertura, buchi e accessi ai Segreti. | ARC §13.5; O5 | 1, 2 |
| MU-88 | Le proposte non hanno tetto giornaliero (il conteggio si mostra, non si tronca), scadono dopo 30 giorni in «Scadute» recuperabili, e «Approva gruppo» produce un atto firmato per ogni elemento. | ARC §11.4 risposta, §13.6; O9 | 1 |
| MU-89 | Le parole dei pulsanti sono «Non usare più» e «Nascondi dalla ricerca», e nessun pulsante cancella. | ARC §13.7; P11 D6; O1 | 1 |
| MU-90 | Ciò che l'owner guarda nella lente non entra nel contesto dell'assistente. | ARC §13.5, §13.9 MEMLENS1A-C | 1 |
| MU-91 | Il pannello si blocca dopo 10 minuti di inattività e rispetta WCAG 2.2 AA. | ARC §13.5, §13.7 | 1 |
| MU-92 | Cerca interroga sia `archivio-indice.db` sia `mem_fts`, con un'etichetta che dice da quale dei due viene ogni risultato. | Parte C n. 20; ARC §9; P11 §4.4 | 1 |
| MU-93 | La galassia di P11 è un modo di visualizzazione della vista Ricordi, e la lista resta la fonte di verità. | P11 §4.7; ARC §13.5 | 2 |

### 3.13 Prova

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-94 | Prima di fissare volumi, soglie e budget si misura una settimana reale di tutte le fonti di fase 1, e fino a quel rapporto ogni numero di questo documento non misurato resta una stima dichiarata. | O8; ARC §11 rischio (e); TOT «Quanto costa davvero «tutto»» | 1 |
| MU-95 | Un esame di 150-300 domande dell'owner in `C:\RyzhukArchivio\Valutazione\`, con originali attesi, misura recall@10, recall@50 e nDCG@10 contro una baseline grep, e il punteggio è una serie Misure ripetuta a ogni cambio di indice o di modello. | ARC §12; O8 | 1 |
| MU-96 | La ricerca ibrida entra in uso solo con recall@10 ≥ 0,85 e ≥ FTS da solo + 0,05 sull'esame. | ARC §10 ARC2B | 2 |

### 3.14 Fonti dimenticate

Aggiunta il 2026-10-31 dopo il censimento CENS. Ogni adattatore di questa sezione gira come archivista oppure consegna
nella cartella d'ingresso dove si possono solo creare file (MU-97, O10). L'archivista riceve la sola lettura sulle
cartelle sorgente che gli servono.

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-98 | Ogni giorno i database del prodotto in `%LOCALAPPDATA%\RyzhukAssistant` (`assistant.db`, `agent-activity.db`, audit, missioni, approvazioni) si archiviano in `data\prodotto\…` tramite l'API di backup di SQLite, mai con la copia dei file aperti. `owner.token` e `audit.key` vanno solo nel compartimento Segreti con la loro scheda; il bag ne registra nome, SHA-256 e data. | CENS; O1, O5 | 1 |
| MU-99 | Lo stesso watcher di MU-11 cattura le cartelle di `~/.claude` che non sono trascrizioni: `file-history`, `history.jsonl`, `uploads`, `plans`, `handoffs`, `paste-cache`, `settings.json` con i suoi backup, `skills`, `memory`, `shell-snapshots`, `scheduled-tasks` e `jobs`. `jobs` si cattura prima della cancellazione alla chiusura del job: scansione ogni 10 minuti più un passaggio alla chiusura. `.credentials.json` non entra nel grezzo e va solo in Segreti. | CENS; O1, O5, O6 | 1 |
| MU-100 | I file di stato che i bot riscrivono sul posto (`STATO.json`, `cloud-runs.json`, i registri e i log della Sentinella in `tools`) si archiviano a ogni cambio di hash come nuova versione con l'ora del cambio; 100 riscritture di prova danno 100 versioni leggibili. | CENS; O1, O8 | 1 |
| MU-101 | Il git locale si archivia ogni giorno e prima di ogni `close-task.ps1`: `git bundle --all` più l'export del reflog di ogni repo. Un ramo, un worktree o uno stash cancellati restano ripristinabili dal bundle, anche dopo la scadenza predefinita del reflog (90 giorni, 30 per i commit non più raggiungibili). | CENS; O1 | 1 |
| MU-102 | Ogni messaggio Telegram inviato dai bot si archivia prima dell'invio, e ogni modifica successiva (`editMessageText`, `edited_message`) si archivia come nuova versione dello stesso messaggio, senza sostituire quella precedente. | CENS; O1; TOT D8 | 1 |
| MU-103 | Ogni richiesta di permesso dell'interfaccia degli agenti, con l'esito (approvata, negata, negata dal classificatore) e chi l'ha decisa, si archivia come evento. Prima si misura quante ne contengono già le trascrizioni; per le altre si usa un hook. | CENS; REG §1 | 1 |
| MU-104 | Un censimento settimanale delle cartelle sotto il profilo utente, `%LOCALAPPDATA%`, `%APPDATA%` e i repo trova ogni cartella cresciuta nella settimana che nessuna fonte copre e genera un `capture.gap` con percorso e crescita. L'owner sceglie se diventa una fonte o un'esclusione firmata. Nessuna esclusione è implicita. | CENS; MU-21 | 1 |
| MU-105 | Per ogni fonte si registra la regola di pulizia automatica del programma che la produce: `cleanupPeriodDays` di Claude Code, Codex, Cursor, Ollama, Telegram, browser e reflog. Un controllo settimanale la confronta con l'ultima vista; un cambio o un valore sotto 36.500 giorni genera un allarme in lente e su Telegram. | CENS; lezione delle sessioni perse prima del 2026-10-15 (§2.6) | 1 |
| MU-106 | Ogni lettura del grezzo da parte dell'assistente locale tramite l'API dell'archivista scrive un evento in `Eventi\` con chi, cosa, quando e perché, non solo gli accessi ai Segreti. | O10; MU-06 | 1 |
| MU-107 | L'ambiente che dà valore alle prove è una serie Misure giornaliera: stato di salute del disco dell'archivio, scarto dell'orologio rispetto a NTP (oltre 2 s → allarme, perché il giorno di ogni riga dipende dall'ora) ed elenco dei programmi e dei driver installati, con le differenze registrate come eventi. Tutto senza diritti di amministratore. | CENS; O7, O8; MU-04 | 1 |
| MU-108 | Le richieste esatte inviate ai modelli cloud da Claude Code (prompt di sistema, strumenti, parametri, token e costo reali di ogni risposta) si catturano con un proxy di loopback. Il corpo resta byte identico. Le intestazioni di autenticazione si salvano solo come id `S-…`, con il valore in Segreti. Il proxy entra in uso solo se la latenza aggiunta, misurata, resta ≤ 20 ms p95. | CENS; O6, O8; MU-14 | 2 |
| MU-109 | Le email delle sole caselle che l'owner accende nell'area «Fonti e accessi» (MU-114) entrano tramite IMAP in sola lettura come `.eml` grezzi byte identici. Diventano memoria solo se la casella o il mittente sono nell'elenco delle fonti fidate. La password per app sta in Segreti. | CENS; O4, O5; TOT «Le fonti fuori dal PC» | 2 |
| MU-110 | Le fatture reali dei fornitori (Anthropic, OpenAI, GitHub, DeepSeek) entrano come grezzo, e i loro importi diventano serie Misure confrontate ogni mese con le stime di spesa dei bot. | CENS; O8 | 2 |
| MU-111 | Le versioni dei documenti delle sole cartelle che l'owner accende nell'area «Fonti e accessi» (MU-114; candidate Desktop, Documenti e il repo `ryzhukai.net`) si archiviano come istantanea giornaliera dei soli file cambiati, deduplicati per hash, con etichetta personale. Entrano nella memoria solo con O4. Prima si misura il volume di una settimana. | CENS; O1, O4 | 2 |
| MU-112 | I dati dell'app Android companion che l'host non riceve già (log, stato locale, notifiche) entrano con un'esportazione periodica avviata dall'owner. Finché manca, ogni giorno il rapporto di copertura la dichiara come buco. | CENS; MU-21 | 2 |
| MU-113 | Ogni fonte di questa sezione compare nel rapporto di copertura di MU-21 dal primo giorno, anche prima del suo adattatore, come «non coperta». | CENS; MU-21 | 1 |

### 3.15 Area «Fonti e accessi»

Aggiunta il 2026-11-01 su richiesta dell'owner (fonte n. 14): le caselle email, le cartelle e ogni altro accesso non si
fissano nel documento, li sceglie l'owner da un'area del pannello. L'area governa la cattura, quindi sta nel pannello
accanto alla lente «Memoria», con un collegamento da «Registro e integrità».

| ID | Requisito | Fonte | Fase |
|---|---|---|---|
| MU-114 | L'area «Fonti e accessi» mostra una scheda per ogni fonte di §3.2 e §3.14 e per ogni cartella proposta dal censimento. Ogni scheda indica cosa cattura, l'ambito (caselle, cartelle, account), il livello, l'ultima cattura, la copertura e il volume misurato. I livelli sono 4: «Spenta», «Solo archivio», «Memoria con approvazione», «Fonte fidata». «Fonte fidata» è l'elenco di MU-34. | FAC; O4; MU-21, MU-34 | 1 |
| MU-115 | Ogni cambio di livello o di ambito è un atto firmato dell'owner, autenticato come owner. Prima della conferma un'anteprima mostra cosa entrerà, il volume stimato e dove finiranno i segreti. L'atto si registra in `Eventi\` e nel registro azioni. La revoca è sempre possibile e ferma la cattura da quel momento, senza cancellare ciò che è già archiviato (O1). | FAC; O1, O4; MU-06, MU-22 | 1 |
| MU-116 | Nessun agente può modificare l'area: nessuna API di scrittura dell'area accetta un token di agente (test), e `ControlPlaneGate` blocca ogni cambio con origine diversa dall'owner. | FAC; O4, O10; MU-36 | 1 |
| MU-117 | L'area parte con 0 caselle email e 0 cartelle di documenti accese. Le fonti di fase 1 già decise in questo documento partono in «Solo archivio». Ogni `capture.gap` del censimento compare come proposta «Aggiungi come fonte» o «Escludi», e l'esclusione è un atto firmato (MU-104). | FAC; E4, E5; MU-104 | 1 |
| MU-118 | Una credenziale richiesta da una fonte, come la password per app di una casella, si inserisce nell'area e va direttamente in Segreti con la sua scheda. Dopo il salvataggio l'area non la mostra più in chiaro. | FAC; O5 | 1 |
| MU-119 | Le regole O5 e O10 compaiono nell'area come lucchetti che l'area non può allentare. Cambiarle richiede una decisione scritta dell'owner registrata in questo documento. | FAC; O5, O10 | 1 |

### 3.16 Grezzo con punti di riferimento e chiusura dei buchi

Aggiunta il 2026-11-01 dal rapporto BUCHI (fonte n. 15) e dalle regole O11 e O12. MU-120…MU-148 sono copiati dal
rapporto con la sua numerazione; MU-149 traduce O12. Tutti sono proposti e si approvano con il documento. Le decisioni
B1-B15 citate qui sono in §6.1.

| ID | Requisito | Fonte | Fase |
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
| MU-149 | La copia provvisoria oraria è solo una rete di sicurezza grezza: l'archivista la importa nella memoria verificando ogni file con l'hash del manifest (ogni buco o differenza diventa un evento e un avviso, mai nascosto), deduplica per contenuto (indirizzamento per hash, i doppioni diventano rimandi), la ordina per anno/mese/giorno poi fonte e tipo, la indicizza con i punti di riferimento di MU-120 e ne ripete periodicamente il controllo di fissità (evento PREMIS fixity, inventario stile OCFL); i byte originali non cambiano mai. Test: una copia con 1 file alterato e 1 file mancante produce esattamente 2 eventi segnalati; un doppione si conserva una volta sola; un bit cambiato dopo l'import fa scattare l'allarme al controllo di fissità successivo. | O12; O11; MU-120 | 1 |

## 4. Parte C — Conflitti tra le fonti e risoluzioni

| n. | Conflitto | Risoluzione applicata |
|---|---|---|
| 1 | ARC §4.6 stima ~18 GB/anno; misurati 88 MB/giorno, circa 30 GB/anno per il solo Claude Code (TOT, 35-80 GB/anno stimati in totale). | Vale il valore misurato e il volume dedicato ≥ 1 TB (TOT D12). I numeri si fissano dopo la settimana di misura (MU-09, MU-94). |
| 2 | ARC §4.6 ammette la compressione solo nel backup; MIS M10 comprime i giorni sigillati dopo 30 giorni. | Vale O1 con M10: zstd solo dopo il viaggio di andata e ritorno verificato sullo SHA-256 del manifest, il manifest descrive sempre i byte originali, e la copia in chiaro si sostituisce solo con ≥ 2 backup verificati (MU-10, fase 2, ARCZ1). |
| 3 | TOT D12 «il grezzo non si cancella mai, gli indici sì» e LT «strati derivati… si possono buttare e rigenerare». | Vale O1: indici e strati derivati sono copie in più, ricostruibili ma mai cancellati automaticamente; le generazioni superate si conservano compresse senza perdita (MU-50). |
| 4 | TOT «la forma normalizzata è una proiezione che si può cancellare». | Vale O6: il normalizzato si conserva e si versiona; una versione nuova supera la vecchia senza rimuoverla (MU-15). |
| 5 | TOT: il proxy toglie le intestazioni Authorization e i file di credenziali «non si archiviano mai» (criterio «0 file di credenziali archiviati»). | Vale O5: credenziali e valori di autenticazione entrano in Segreti cifrati con scheda; la cattura tiene il segnaposto e la ricomposizione ridà i byte originali. Il criterio diventa «0 credenziali in chiaro fuori da Segreti e dal grezzo delle trascrizioni» (MU-26). |
| 6 | REG §3 maschera il testo dei comandi alla scrittura: per le azioni dei bot il valore originale andrebbe perso. | Vale O1 con O5: la riga mascherata resta la registrazione leggibile; lo span originale con un segreto va in Segreti e la riga ne cita l'id (MU-31). Per le azioni di Claude Code l'originale è già nella trascrizione. |
| 7 | ARC §13.7 «rivelazione con un clic» dei segreti mascherati nelle viste. | Vale O5: rivelazione solo su richiesta esplicita con conferma, solo nel pannello, ogni accesso registrato (MU-29). |
| 8 | ARC §6 maschera `open` solo per i chiamanti cloud, e `volob` (quindi gli agenti) ha RX sul grezzo. | Vale O5 («mai nel contesto degli agenti»): mascheramento per ogni modello o agente, anche locale (MU-27), più hook di guardia sulle letture dirette (MU-30). La riduzione dell'ACL è nella Parte E. Decisa dall'owner il 2026-10-31 con la regola O10: ACL ridotta già in fase 1, nessun agente legge il grezzo (MU-97). |
| 9 | ARC §9 e P11 §9 domanda 2: livello `secret` escluso o rinviato a dopo F2. | Deciso da O5: compartimento Segreti in fase 1; i record `secret` di P11 puntano alla scheda, mai al valore (MU-24, MU-32). |
| 10 | ARC §13.3 prevede una futura redazione che rimuove contenuto e sale di una foglia. | Vale O1: nessun byte si rimuove; l'«oscuramento» è solo controllo di accesso più `hidden`. Una redazione con rimozione richiederebbe una nuova regola dell'owner. |
| 11 | ARC §5.2 fa i riassunti di periodo selezionando Punti chiave già validati (riassunti di riassunti), come l'albero RAPTOR di TOT. | Vale O3: l'input sono span originali scelti con segnali deterministici; i punti dei riassunti di sessione si usano solo come puntatori risolti agli originali, mai come testo (MU-60). |
| 12 | P11 §4.5: il Sonno non usa mai un modello via API; ARC §7: il job dei riassunti gira «nel Sonno» con Claude cloud. | Due job distinti nella stessa finestra idle: il Sonno di P11 resta solo locale; i riassunti cloud girano solo su testo mascherato e mai per sessioni `confidential` o superiori (MU-78, MU-79; DEC-040). |
| 13 | O4 (fonti in elenco senza approvazione) contro ARC §8 e P11 §6 (niente scrittura fidata senza l'owner) e MIS M12 «solo repo e strumenti propri». | L'atto dell'owner che mette una fonte in elenco è l'approvazione, firmato e revocabile per fonte; il contenuto resta `external` e il gate di lineage resta attivo. Repo e strumenti propri sono `tool`, quindi l'elenco esterno parte davvero vuoto (MU-34…MU-37). |
| 14 | ARC R12 cattura due fonti sole. | Esteso da O6, O7 e TOT D8 a tutti i fornitori AI, a Telegram e al registro del PC (MU-11…MU-21). |
| 15 | Note di ricerca MIS: conservazione breve per campioni del PC e abitudini. | Già sostituita in MIS («Sei miglioramenti») da controlli di accesso: AMBER, solo locale, nessuna cancellazione (MU-68, MU-76). |
| 16 | P11 §3.2: `Memory.SummaryDays` e la cancellazione fisica; MEMFORGET1 chiedeva DELETE su Ryzhuk OS. | Già risolto in P11: conservazione = `dormant`, MEMFORGET1 ridefinito come contratto archive/patch RFC-009 fuori dal percorso critico (MU-53). |
| 17 | ARC §2 e §4.6 «backup 3-2-1». | Elevato a 3-2-1-1-0 con test di ripristino mensile (TOT; MU-83, MU-84). |
| 18 | ARC §13.4 prova di ripristino annuale; TOT e il brief chiedono un test mensile. | Entrambi: ripristino mensile di un giorno a caso più ripristino annuale di tutte le copie (MU-84). |
| 19 | MIS «Piano a fasi» mette M11 (chiavi dei Segreti) in fase 2. | O5 dice «DEVONO»: Segreti in fase 1 (SEGRETI1A, SEGRETI1B). |
| 20 | Sovrapposizioni P11 e ARC: due archivi FTS (`mem_fts` per i record, `archivio-indice.db` per gli episodi); due «dimentica»; galassia (P11 §4.7) e vista Ricordi; tassonomie area/forma e 10 faccette; due scale di fiducia; `summary` di P11 e riassunti di sessione ARC. | Cerca interroga entrambi con etichetta (MU-92); un solo comando «Non usare più» = `archived` P11 più `hidden` sulle fonti (MU-89); la galassia è un modo di Ricordi (MU-93); mappature dichiarate e testate (MU-42); entrambi i tipi di riassunto citano id d'archivio (MU-54, MU-59). |
| 21 | TOT D5: titolo della finestra acceso «con mascheramento». | Vale O5: il titolo grezzo resta nel bag del giorno; il mascheramento vale per ciò che esce dall'archivio (MU-18, MU-27). |
| 22 | ARC §11.4 default «≤ 5 approvazioni al giorno». | Già sostituito dalla risposta dell'owner in ARC §11 e da O9: nessun limite, il conteggio si mostra (MU-88). |

### 4.1 Correzioni del 2026-11-01 (C1-C12)

Copiate dal rapporto BUCHI (fonte n. 15) con la sua numerazione. Sono proposte e si approvano con il documento; le
decisioni B citate sono in §6.1, i requisiti MU-120…MU-148 in §3.16.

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

## 5. Parte D — Fasi ed elenco dei task

Ogni task è una fetta con test prima e gate verde (`scripts/verify.ps1`). I task nuovi sono marcati «nuovo»; gli id
sono stati controllati contro `docs/ROADMAP.json`, `NEXT.md`, `docs/`, `scripts/` e `tools/` il 2026-10-31 (nessuna
collisione; `INTEG1` esiste già in coda e non si riusa).

### 5.1 Fase 1 (semplice, dichiarata)

Fase 1 è volutamente semplice: cattura tutto in grezzo, sigilla, protegge i segreti, cerca per parole, fa riassunti
periodici estrattivi senza modello, misura i numeri esatti, prova backup e citazioni. Niente vettori, niente riassunti
scritti da modello, niente statistica sui cambiamenti.

| Task | Contenuto | Criteri di accettazione misurabili |
|---|---|---|
| ARC1A | cattura Claude Code locale | criteri ARC §10 F1a e §13.9; sessione con 2 sub agenti finti → 3 file con hash uguali alle sorgenti. |
| ARC1B | giornale, Merkle, firma, `verify` | vettori RFC 9162 superati; 1 byte alterato (riga o sale) → `verify` fallisce indicando giorno, file e foglia. |
| ARC1B2 | bag BagIt al sigillo | validatore BagIt indipendente valida il giorno; 1 byte alterato → invalido; `Payload-Oxum` corretto. |
| ARC1C | servizio, identità, ACL, testimone | scrittura come `volob` → negata; lettura ed elenco del grezzo come `volob` → negati (MU-97, O10); giorno sigillato → negato anche all'archivista; latenza ≤ 60 s con watcher; ogni lettura tramite API → un evento in `Eventi\` (MU-106). |
| ARC1D | import ponte e snapshot | 0 hash di riga persi tra ponte, snapshot (3.231 file, 1,415 GB) e archivio; `Importati\` byte identico; anche la copia `claude-extra-2026-10-31` (14.006 file) importata con 0 hash diversi dal suo `MANIFEST-sha256.txt`. |
| ARC1E | viste e `INDICE.md` | 2 rigenerazioni byte identiche; 50 segreti noti → 0 in chiaro nelle viste; 0 link rotti. |
| ARCCLOUD1 | trascrizioni cloud cifrate | criteri ARC §13.10; 0 GitHub Actions avviate. |
| ARCAI1 (nuovo) | grezzo di Codex CLI, Cursor, Codex cloud, export ChatGPT e claude.ai, promemoria | per ogni fonte una fixture finta → grezzo byte identico; Cursor letto con DB aperto senza blocchi (test); promemoria alla cadenza D7 con orologio finto. |
| ARCPROXY1 (nuovo) | proxy di loopback Ollama e DeepSeek | risposta al client byte identica con e senza proxy; chiave inoltrata invariata; segnaposto `⟦segreto:S-…⟧` e ricomposizione byte identica; latenza aggiunta misurata e riportata. |
| ARCTG1 (nuovo) | Telegram prima dell'offset | 1.000 update da server finto, processo ucciso tra scrittura e conferma → 0 update persi, 0 duplicati dopo il riavvio. |
| ARCPC1 (nuovo) | registro PC senza admin, rapporto di copertura | gira come utente standard (test); 100% eventi validi contro lo schema CloudEvents; agente fermo 5 minuti → un `capture.gap`; 0 eventi da appunti, schermo e audio; CPU e RAM dell'agente misurate. |
| SEGRETI1A (nuovo) | compartimento cifrato e schede | 0 occorrenze del valore nei file a riposo; un altro utente Windows non decifra (test); ripristino con sola chiave di recupero su profilo pulito → valori identici; rotazione → 2 versioni leggibili. |
| SEGRETI1B (nuovo) | ingresso, mascheramento, rivelazione, hook di guardia | corpus di 50 segreti: 50/50 in Segreti con scheda, 0 in chiaro in indici, viste, DB Misure, payload cloud e Telegram finti, contesto agenti; rivelazione senza conferma → negata; 100% accessi registrati; lettura di `Archivio\` da un agente → bloccata. |
| FONTI1 (nuovo) | elenco fonti fidate | elenco iniziale vuoto (test); contenuto da fonte fuori elenco → solo proposta; aggiunta e revoca = atti firmati; istruzione iniettata in una fonte in elenco → nessuna azione (test `ControlPlaneGate`). |
| AZIONI1, AZIONI2 | registro azioni | criteri REG §5; hook ≤ 30 ms medi su 200 chiamate, ≤ 80 ms p95; catena `prev` verificata; span con segreto → id `S-…` nella riga. |
| ERRORI1, ERRORI2 | registro errori, import, iniezione nei brief | criteri REG §5; import con conteggio uguale alle fonti e 0 righe rimosse; brief con ≤ 5 voci passate. |
| MEMLOCAL1A…MEMLOCAL1D | `memoria.db` e nucleo locale | criteri PF1; copia da `assistant.db` con conteggi uguali e tabelle originali presenti; MEMLOCAL1D dopo PANEL-P1. |
| MEMARCH1A1…MEMARCH1E | mai cancellare | criteri PF1; schema v3 con trigger: ogni DELETE rifiutato (test); revert di fiducia → `reverted_at`. |
| CLASS1 (nuovo) | 7 faccette deterministiche, `purpose`, mappature | 100% elementi con 7 faccette e `purpose`; riclassificazione → `superseded`, 0 righe sovrascritte; mappature testate su tutti i valori. |
| ARC2A | FTS più trigram, `search`, `open` | criteri ARC §10 F2a; «perche» trova «perché»; `hidden` mai restituito. |
| MEMLENS1A, MEMLENS1B | Oggi, Cronologia, Registro; Cerca | criteri ARC §13.9; test «l'osservazione dell'owner non entra nel contesto»; controllo WCAG 2.2 AA. |
| RIASS1 (nuovo) | riassunti periodici estrattivi, senza modello | un riassunto per ogni giorno, settimana, mese e anno chiuso; link checker → 100% punti con id esistente; grafo delle dipendenze → 0 input che sono riassunti; rigenerazione byte identica; versioni precedenti presenti. |
| MISURE1A (nuovo) | schema Misure, livello A, costo | 100% run del gate su 14 giorni con punti; 100 punti a caso riaperti con SHA-256 uguale; 0 segreti nel DB Misure; test zero ≠ mancante. |
| MISURE1B (nuovo) | campionatore PC e Parquet mensile | andata e ritorno Parquet → valori identici al grezzo; CPU del campionatore misurata; RAM libera ≥ 6.000 MB dopo il lavoro. |
| MISURE1C (nuovo) | domande italiane, digest, «Numeri chiave» | 30 domande con 0 numeri senza fonte; 10/10 «non lo misuro» corretti; un solo digest al giorno su 7 giorni. |
| BACKUP1 (nuovo) | 3-2-1-1-0 e ripristino mensile | 3 copie con `verify` a 0 errori, una offline; ripristino di un giorno a caso byte identico con evento in `Eventi\`; `robocopy` senza `/MIR` (test). |
| CITA1 (nuovo) | campionamento notturno delle citazioni | 50 citazioni a notte riaperte; tasso registrato come serie Misure; citazione rotta iniettata nel test → compare nel digest. |
| MISURA0 (nuovo) | settimana di misura reale | 7 giorni consecutivi: byte e righe per giorno e per fonte, RAM e CPU dei servizi, durata del sigillo; 0 buchi non dichiarati; rapporto all'owner prima di fissare soglie. |
| ESAME1 (nuovo) | esame dell'owner | 150-300 domande con originali attesi; baseline grep misurata; recall@10, recall@50 e nDCG@10 registrati in Misure. |
| ARCPROD1 (nuovo) | database del prodotto (MU-98) | backup SQLite con DB aperto e scritto durante il test → copia integra (`PRAGMA integrity_check` = ok); 0 byte di `owner.token` e `audit.key` nel grezzo, schede presenti in Segreti; test solo su una cartella dati temporanea, mai su quella reale. |
| ARCCC1 (nuovo) | cartelle di `~/.claude` fuori dalle trascrizioni (MU-99) | job finto chiuso 1 s dopo la scrittura → file in archivio; 0 byte di `.credentials.json` nel grezzo; conteggi e hash uguali alla sorgente su una cartella di prova. |
| ARCSTATO1 (nuovo) | versioni dello stato dei bot (MU-100) | 100 riscritture → 100 versioni con hash diversi e ora del cambio; riscrittura identica → nessuna versione nuova. |
| ARCGIT1 (nuovo) | bundle e reflog (MU-101) | ramo, worktree e stash cancellati su un repo di prova → ripristinati dal bundle con lo stesso SHA; hook in `close-task.ps1` misurato in secondi. |
| ARCTGOUT1 (nuovo) | messaggi Telegram inviati e modificati (MU-102) | server finto: invio più 3 modifiche → 4 versioni; invio fallito → il messaggio è già in archivio con esito «non inviato». |
| ARCPERM1 (nuovo) | permessi dell'interfaccia (MU-103) | rapporto su quanti permessi stanno già nelle trascrizioni; hook → 100% delle richieste di prova con esito e decisore; hook ≤ 30 ms medi. |
| CENSO1 (nuovo) | censimento settimanale e regole di pulizia (MU-104, MU-105, MU-113) | cartella di prova che cresce fuori dalle fonti → un `capture.gap`; `cleanupPeriodDays` portato a 30 in una copia di prova → allarme; tutte le fonti di §3.14 presenti nel rapporto di copertura. |
| FONTIPAN1 (nuovo) | area «Fonti e accessi» (MU-114…MU-119) | cambio di livello senza autenticazione owner → negato; token di agente sull'API di scrittura → negato (test); revoca → 0 byte catturati dopo l'atto e grezzo precedente intatto (hash uguali); password inserita → presente in Segreti e assente da pagina, log e DB dell'area; lucchetti O5 e O10 non modificabili (test); controllo WCAG 2.2 AA. |
| ARCENV1 (nuovo) | disco, orologio, programmi installati (MU-107) | gira come utente standard (test); orologio finto spostato di 3 s → allarme; programma di prova installato e rimosso → 2 eventi. |

### 5.2 Fase 2

| Task | Contenuto | Criteri di accettazione misurabili |
|---|---|---|
| ARC2B, ARC2C | vettori, RRF, rerank, date, server MCP | criteri ARC §10 F2b e F2c; recall@10 ≥ 0,85 e ≥ FTS + 0,05; 60 casi di date al 100%. |
| ARC3A, ARC3B, ARC3C | riassunti scritti da modello, verificatore, decisioni verso P11, ricostruzione in ombra | criteri ARC §10 F3a-F3c; 0 sessioni `confidential` e 0 segreti nei payload; righe non supportate ≤ 2%; costo per sessione misurato e approvato prima del backfill. |
| ARC4A, ARC4B, ARC4C | log globale, OpenTimestamps, verifiche periodiche | criteri ARC §13.9. |
| ARCZ1 (nuovo) | compressione senza perdita dei giorni sigillati e delle generazioni di indice | andata e ritorno byte identico per ogni file; 0 sostituzioni con meno di 2 backup verificati; evento in `Eventi\`; risparmio misurato. |
| ARCNORM1 (nuovo) | modello normalizzato per tutte le fonti AI | test «mappato + ext == originale» al 100% sulle fixture; forma sconosciuta → quarantena. |
| ARCPC2 (nuovo) | Sysmon, USN, 4688, 4104 con Protected Event Logging | dopo 14 giorni di fase 1 e azione dell'owner; costo CPU e disco misurato; 4104 rifiutato senza Protected Event Logging (test). |
| ARCAI2 (nuovo) | cronologia browser AMBER, GitHub REST con ETag | istantanea settimanale con etichetta AMBER; seconda lettura GitHub senza modifiche → 304. |
| CLASS2 (nuovo) | faccette con modello locale, MAST | accuratezza misurata su un set etichettato dall'owner; cambi di tassonomia solo come proposte. |
| MISURE2 (nuovo) | livelli B e C, confronti, causa, suite d'oro, abitudini, «Andamento» | E-Divisive in C# uguale ad Apache Otava sui dati di riferimento; < 5 punti → «dati insufficienti»; suite d'oro 15 × 3 eseguita. |
| MEMLENS1C | Ricordi, Proposte, Nascosti, galassia | criteri ARC §13.9 MEMLENS1C, dopo MEMPROV1. |
| MEMPROV1, MEMRECALL1, MEMIMPORT1, MEMSLEEP1, MEMGATE1 | fasi P11 F2-F6 | criteri P11 §7 e §8; il Sonno scrive solo in `mem_proposals` (test). |
| ARCPROXY2 (nuovo) | proxy di cattura per Claude Code (MU-108) | corpo byte identico con e senza proxy; 0 intestazioni di autenticazione in chiaro nel grezzo; latenza aggiunta ≤ 20 ms p95 misurata, altrimenti il proxy resta spento. |
| ARCMAIL1 (nuovo) | email IMAP e fatture (MU-109, MU-110) | casella non accesa nell'area → 0 messaggi letti; seconda lettura senza posta nuova → 0 messaggi duplicati; `.eml` byte identico; mittente fuori elenco → solo proposta; importo di una fattura di prova uguale alla serie Misure. |
| ARCDOC1 (nuovo) | versioni dei documenti dell'owner (MU-111) | cartella non accesa nell'area → 0 file letti; settimana di misura del volume prima dell'uso; file cambiato due volte → 2 versioni; file uguale → 0 byte in più. |
| ARCDROID1 (nuovo) | esportazione dell'app Android (MU-112) | esportazione di prova importata byte identica; senza esportazione il rapporto di copertura dichiara il buco ogni giorno. |

### 5.3 Fase 3

| Task | Contenuto | Criteri di accettazione misurabili |
|---|---|---|
| MISURE3 (nuovo) | estrazione di livello D | ogni valore estratto presente letteralmente nello span (test 100%). |
| CONOSC1 (nuovo) | cinque proiezioni di conoscenza con contratti | ricostruzione da zero con contenuto identico; budget di contesto rispettato su 30 domande. |
| MEMLENS2 (nuovo) | lente fase 2 (heatmap, «Chiedi», «Perché lo ricordo?») | pianificata dopo 30 giorni di uso reale della fase 1, con misure (ARC §13.9). |
| MEMFORGET1 | contratto archive/patch con Ryzhuk OS | richiede il contratto RFC-009 (P11 §10); 0 richieste DELETE verso Ryzhuk OS. |

### 5.4 Ordine di esecuzione

1. Dopo l'approvazione: ARC1A, SEGRETI1A, AZIONI1 ed ERRORI1 in parallelo; ARCCLOUD1 prima del prossimo lancio cloud.
2. ARC1B, ARC1B2, ARC1C, ARC1D; ARC1E dopo ARC1A; SEGRETI1B dopo SEGRETI1A e ARC1E.
3. ARCAI1, ARCPROXY1, ARCTG1, ARCPC1; ARCPROD1, ARCCC1, ARCSTATO1, ARCGIT1, ARCTGOUT1, ARCPERM1, CENSO1 e ARCENV1 dopo ARC1C (prima ARCCC1, ARCSTATO1 e ARCGIT1, perché le loro fonti si cancellano o si riscrivono da sole); MEMLOCAL1 e MEMARCH1 secondo PF1; MISURA0 parte quando ARC1C è in produzione.
4. ARC2A, CLASS1, FONTI1, FONTIPAN1 dopo FONTI1 e MEMLENS1A, MISURE1A-C, RIASS1, BACKUP1, CITA1, MEMLENS1A-B, poi ESAME1.
5. La fase 2 parte dopo il rapporto di MISURA0 e 7 giorni di fase 1 in produzione (ARC §10); la fase 3 dopo la fase 2.
6. (2026-11-01) I 14 task proposti da BUCHI per §3.16 (HASHPROF1, GREZZOMAP1, ARCCC2, OTELCC1, TOOLCHAIN1, ARCDEV1,
   ARCWIN1, ARCWIN2, FUORI1, ARCDROID2, FTSSHARD1, MEMCHG1, ARCLETT1, VETTSEL1) entrano in §5.1-§5.3 con i loro criteri
   quando l'owner approva questo aggiornamento; contenuto, criteri e fase sono nel rapporto. HASHPROF1 va prima del
   primo sigillo (MU-125).

## 6. Parte E — Cosa resta da decidere

| n. | Punto aperto | Default raccomandato |
|---|---|---|
| E1 | Togliere a `volob` (e quindi agli agenti) il permesso RX diretto su `C:\RyzhukArchivio\Archivio\`, lasciando all'owner l'accesso al grezzo tramite archivista e pannello? | Sì in fase 2; in fase 1 bastano hook di guardia e mascheramento (MU-27, MU-30). **Deciso dall'owner 2026-10-31, diverso dal default:** nessun agente legge il grezzo, in nessuna fase; vi accede solo l'assistente locale (regola O10, MU-97, ACL già in fase 1 con ARC1C). |
| E2 | Dove tenere la chiave di recupero dei Segreti. | Come ARC §11.2: foglio stampato (base32 più QR) in un posto fisico più chiavetta USB separata; mai nel repo, mai in cloud. **Approvato dall'owner 2026-10-31.** |
| E3 | Quale supporto fa da copia offline o immutabile del 3-2-1-1-0. | Disco esterno USB scollegato dopo la copia mensile, cifrato file per file come ARC §11.3. **Approvato dall'owner 2026-10-31.** |
| E4 | (2026-10-31, §3.14) Quale casella email entra con ARCMAIL1. | La casella Gmail principale, IMAP in sola lettura con una password per app tenuta in Segreti; nessun mittente fidato all'inizio (O4). **Deciso dall'owner 2026-11-01, diverso dal default:** la casella non si fissa qui, la sceglie l'owner nell'area «Fonti e accessi» (§3.15), che parte con 0 caselle accese. |
| E5 | (2026-10-31, §3.14) Quali cartelle di documenti versiona ARCDOC1. | Desktop e Documenti più il repo `ryzhukai.net`; escluse le cartelle già coperte da altre fonti e quelle di sistema; decisione finale dopo la settimana di misura. **Deciso dall'owner 2026-11-01, diverso dal default:** le cartelle le sceglie l'owner nell'area «Fonti e accessi» (§3.15), che parte con 0 cartelle accese e mostra il volume misurato prima della conferma. |
| E6 | (2026-10-31, §3.14) Il proxy di Claude Code (ARCPROXY2) in fase 2 o subito. | Fase 2, dopo una misura della latenza: tocca ogni richiesta di ogni sessione, e un errore fermerebbe il lavoro. |

### 6.1 Decisioni B1-B15 (2026-11-01)

Domande e default copiati dal rapporto BUCHI (fonte n. 15). **Tutte approvate dall'owner 2026-11-01 con il default**
(Q6 = A per B15, Q7 = A per B1-B14). B4 e B15 sono già applicate nello script della copia provvisoria: `~/.claude.json`
e `backups/` copiati, `*.heapsnapshot` mai copiati; autotest 26/0; esecuzione del 2026-11-01 con 0 errori.

| n. | Domanda | Decisione (approvata) |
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

## Storico

- 2026-10-31 · Carlo (coordinatore) · creato il documento unico sopra le fonti, in ordine: DEC-033 (2026-10-22), DEC-040 (2026-10-31 09:41), P11 (14:40), LT (15:25), ARC e PF1 (15:43), approvazione ARC §1-§12 (16:00), NAV (16:44), emendamento ARC §13 (18:21, 18:23), REG (18:26), TOT (18:50), MIS (21:55), approvazione ARC §13, REG, D1-D13, M1-M13 (22:27), P11 registrata come approvata (22:31), regole O1-O9 (2026-10-31); applicata la regola dell'owner del 2026-10-31 su ordine e cura dei documenti · perché: un solo punto di ingresso da approvare.
- 2026-10-31 · owner · risposta ai punti aperti: E2 ed E3 approvati con il default; E1 sostituito dalla regola O10 («non voglio che gli agenti leggano l'archivio grezzo. Solo assistente locale può accedere»). Carlo ha aggiunto O10 (§1.4), MU-97, le fonti e le approvazioni (§1.2, §1.3), la nota a Parte C n. 8, il criterio di ARC1C e un limite onesto in §2.6 · perché: decisione dell'owner
- 2026-10-31 · Carlo (coordinatore) · dopo l'osservazione dell'owner «Secondo me c'è qualcosa che non registriamo» e il suo «Si»: censimento CENS, copia immediata delle cartelle a rischio (§2.6), nuova §3.14 con MU-98…MU-113, fonte n. 13 (§1.2), approvazione della copia (§1.3), criteri aggiunti ad ARC1C e ARC1D, 8 task di fase 1 e 4 di fase 2 (§5.1, §5.2), ordine (§5.4), punti aperti E4-E6 · perché: fonti che nessun requisito copriva
- 2026-11-01 · owner · E4 ed E5: «vorrei avere un pannello o area dove decide quali accessi e permessi dare». Carlo ha aggiunto la §3.15 con MU-114…MU-119, la fonte n. 14 (§1.2), l'approvazione (§1.3), il task FONTIPAN1 (§5.1, §5.4), l'aggancio di MU-109, MU-111, ARCMAIL1 e ARCDOC1 all'area e le decisioni in E4 ed E5 · perché: decisione dell'owner
- 2026-11-01 · Carlo (coordinatore) · MU-101 e §2.6 corretti: la scadenza predefinita del reflog è 90 giorni, ma 30 per i commit non più raggiungibili (verificato: `gc.reflogExpire` e `gc.reflogExpireUnreachable` non impostati nel repo) · perché: il testo precedente diceva solo 90 giorni
- 2026-11-01 · owner e Carlo (coordinatore) · regole O11 e O12 dell'owner (§1.4); decisioni B1-B15 del rapporto BUCHI approvate con il default (§6.1; B4 e B15 già applicate nella copia provvisoria); Carlo ha aggiunto le fonti n. 15 e 16 (§1.2), l'approvazione (§1.3), la §3.16 con MU-120…MU-148 copiati dal rapporto e MU-149 per O12, la §4.1 con le correzioni C1-C12, il rimando ai 14 task del rapporto (§5.4) e la precedenza O1-O12 (§1.5); O5 e MU-24 non toccati, attendono l'approvazione della spec di verifica dell'owner · perché: decisioni dell'owner
- 2026-11-01 · Carlo (coordinatore) · note datate su O5 e MU-24 dopo l'approvazione della spec `2026-11-01-verifica-owner-design.md` (§12): uso dei segreti tramite l'iniettore e regola per zona; chiave principale nel TPM più secondo fattore, recupero 2 su 3 · perché: la spec della verifica supera la chiave di recupero unica.
- 2026-11-01 · owner e Carlo (coordinatore) · regola O13 dell'owner (§1.4): la trascrizione di ogni chat (locale, cloud, sottoagenti, tutte le sessioni e tutti i programmi) va nell'archivio; il ponte si allarga subito a cloud, Codex, Cursor e Ollama.
- 2026-11-01 · owner e Carlo (coordinatore) · regola O14 dell'owner (§1.4): archivio ordinato alla perfezione e veloce da consultare; una cartella per fonte e un indice giornaliero delle sessioni, applicati subito al ponte.
- 2026-11-01 · owner e Carlo (coordinatore) · decisione A dell'owner su MU-12 (§3): ogni run cloud cifra e pusha la propria trascrizione su un ramo del repo privato; chiave privata solo sul PC; nessuna esportazione documentata da Anthropic.
