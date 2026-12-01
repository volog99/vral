# Archivio integrale delle sessioni e memoria di richiamo — design

Data: 2026-10-31 · Stato: approvata dall'owner 2026-10-31 (§11: sì a tutti i default, tranne 11.4 senza limite giornaliero) · Autore: Carlo (coordinatore)
Emendamento §13 (2026-10-31, decisioni A–I della ricerca «Memoria assistente navigazione e gestione», owner «Si a tutte»): testo approvato dall'owner 2026-10-31 («Si a tutte», insieme alle decisioni D1-D13 e M1-M13 delle ricerche «Memoria totale classificazione e conoscenza» e «Memoria misure numeriche e andamenti»).
Fonti: `docs/research/reports/Memoria a lungo termine assistente.md` (ricerca 2026-10-31),
spec P11 `docs/superpowers/specs/2026-10-31-memoria-design.md` (strato 4, non modificato da questa spec).
Questa spec estende P11 verso il basso: aggiunge gli strati 1-3 e il confine di fiducia; non cambia nessuna decisione di P11.

## 1. Obiettivo e requisiti dell'owner (2026-10-31, testuali)

Obiettivo: nulla di ciò che accade nelle sessioni va perso o alterato; ogni informazione passata si ritrova in pochi secondi
con la citazione del punto esatto; la memoria a lungo termine non si danneggia e non si avvelena.

| ID | Requisito owner |
|---|---|
| R1 | Ogni messaggio, azione, pensiero, qualsiasi cosa di ogni sessione è copiato **integralmente**, in una cartella per giorno, **mai cancellato**. |
| R2 | Richiamo facile tra conversazioni diverse. |
| R3 | Ogni sessione ha un riassunto alla fine. |
| R4 | Memoria a lungo termine precisa, mai danneggiata, mai avvelenata. |
| R5 | Approccio 1: archivista .NET separato con identità Windows propria, l'unica che scrive l'archivio; l'host legge soltanto. |
| R6 | Cattura: file watcher + scansione periodica, copia JSONL byte per byte, dedup per `uuid` o hash di riga, cartella del giorno in data locale Europe/Rome. |
| R7 | Integrità: catena di hash, radice Merkle giornaliera (RFC 9162), manifest firmato, testimone esterno su Telegram. |
| R8 | Ponte 3 (`ponte_archivio.py`, già attivo) finché l'archivista non lo sostituisce; il suo output si importa, mai si cancella. |
| R9 | Riassunti opzione A: Claude cloud con Citations API, su testo mascherato, esclusi i livelli `confidential` e superiori; sempre rifatti dal grezzo, mai da riassunti precedenti; ogni riga cita `[#m<n>]`, le righe senza supporto vanno in «non verificato». |
| R10 | Ogni file creato ha punti chiave e indice: vista per sessione, `INDICE.md` giornaliero, mensile e globale; tutto rigenerabile dal grezzo. |
| R11 | Pensiero: `showThinkingSummaries=true`; si archivia il testo del pensiero così come arriva più la `signature` verbatim. |
| R12 | Due fonti: sessioni Claude Code e chat propria dell'assistente. |
| R13 | Ricerca in un db separato e ricostruibile (non `memoria.db`): FTS5 `unicode61 remove_diacritics 2` + trigram + sqlite-vec, RRF k=60, embedding e reranker Qwen3 locali; strumenti `search`, `open`, `list_decisions`; le risposte citano gli episodi o dicono «non trovato». |
| R14 | Avvelenamento: provenienza e fiducia ereditate dalla fonte meno fidata; il contenuto esterno non autorizza azioni e non diventa preferenza senza approvazione dell'owner; gli strati derivati citano gli id sorgente e sono ricostruibili; «dimentica» nasconde dalla ricerca, l'archivio non ha comando di oblio. |

Già fatto (fase 0): `cleanupPeriodDays=36500` e `showThinkingSummaries=true` in `~/.claude/settings.json`;
snapshot `C:\Users\volob\RyzhukArchivio\claude-projects-2026-10-31`; ponte `C:\Users\volob\.claude\tools\sessions\ponte_archivio.py`
(prima esecuzione reale: 299 file, 0 errori). **Lo storico precedente al 2026-10-15 è perso** e non è recuperabile.

## 2. Non-obiettivi

- Recuperare il ragionamento interno completo dei modelli Claude (vedi §4.5: non è ottenibile).
- Recuperare lo storico prima del 2026-10-15.
- Sostituire `memoria.db` o i flussi di P11 (proposte, Sonno, conferme): restano come sono.
- Un comando di cancellazione dell'archivio, per nessuno, owner compreso, dall'interno del prodotto.
- Indicizzare con embedding l'output degli strumenti (resta solo in FTS e trigram, §6).
- Sincronizzare l'archivio con Ryzhuk OS o con il cloud: l'archivio è locale più backup 3-2-1.
- Rilevatori di iniezione come difesa primaria: sono solo allarmi aggiuntivi (§8).

## 3. Architettura

### 3.1 I cinque strati

| Strato | Contenuto | Chi scrive | Ricostruibile |
|---|---|---|---|
| 1 Archivio | JSONL byte per byte per giorno, `JOURNAL`, `MANIFEST` + Merkle | solo l'archivista, mai un modello | no: è la verità |
| 2 Riassunti | righe con citazioni `[#m<n>]` | job riassunti (modello) → validatore (codice) | sì, dallo strato 1 |
| 3 Indice di richiamo | `archivio-indice.db`: FTS5, trigram, sqlite-vec, decisioni | indicizzatore dell'host | sì, dallo strato 1 (+ 2 per le decisioni) |
| 4 Memoria derivata | `memoria.db` (P11 D7) | il Sonno propone, l'owner conferma | P11 |
| 5 Confine di fiducia | regole deterministiche §8 | codice | regole, non dati |

### 3.2 Componenti

- **`Ryzhuk.Archivist`** (nuovo progetto .NET 10, Worker Service + `Microsoft.Extensions.Hosting.WindowsServices`):
  cattura, giornale, sigillo giornaliero, firma, verifica, import del ponte, generazione delle viste deterministiche.
  Non chiama modelli, non apre porte di rete in ascolto, nessun riferimento di codice all'host; dell'host legge soltanto
  (in `RX`) il log chat e i riassunti validati in `archivio-indice.db`.
- **Indicizzatore** (nell'host, `Ryzhuk.Assistant.Core`): legge archivio e viste, scrive solo `archivio-indice.db`.
- **Job riassunti** (nell'host, eseguito nel Sonno P11 §4.5): legge l'archivio, chiama il modello, passa dal validatore,
  scrive i riassunti validati in `archivio-indice.db`; l'archivista li rende nelle viste (§5).
- **Server MCP `ryzhuk-archivio`** (stdio, sola lettura) per Claude Code + gli stessi strumenti esposti all'assistente.
- **Testimone**: l'archivista scrive `WITNESS-OUTBOX/<giorno>.json`; il notificatore Telegram esistente dell'host lo invia
  e registra l'id del messaggio. L'archivista non possiede il token Telegram.

### 3.3 Identità Windows e confini

- L'archivista gira come **account virtuale di servizio** `NT SERVICE\RyzhukArchivist` (nessuna password da custodire;
  alternativa: utente locale standard `RyzhukArchiver`, domanda aperta §11.1).
- Radice archivio `C:\RyzhukArchivio\` (fuori dal profilo utente, così `volob` non ne è proprietario per ereditarietà).
  ACL: proprietario e scrittura solo `NT SERVICE\RyzhukArchivist`; `volob` e l'host: sola lettura (`RX`).
  Sui giorni sigillati: deny `DE, DC, WD, AD, WDAC, WO` anche per l'archivista; il sigillo è l'ultima scrittura del giorno.
- Sorgenti in lettura: `~/.claude/projects/**`, `~/.claude/history.jsonl`, `~/.claude/{plans,todos,file-history}/**`,
  log chat dell'host (§3.4). All'archivista si concede `RX` su queste cartelle e nient'altro.
- Claude Code, l'host, i subagenti e qualsiasi modello girano come `volob` (token non elevato): **non possono scrivere
  l'archivio**. Un amministratore elevato può prendere possesso: è fuori dal modello di minaccia (lo copre il testimone).
- Il ponte (Python, utente `volob`) continua a scrivere in `C:\Users\volob\RyzhukArchivio\ponte\` finché la fase 1 non è
  accettata; poi l'owner disattiva il task `RyzhukPonteArchivio` (`register-ponte.ps1 -Remove`) e la cartella resta.

### 3.4 Chat dell'assistente

L'host non scrive l'archivio: scrive il proprio log `chat-log/<conversazione>.jsonl` nella sua cartella dati, una riga per
messaggio con `uuid`, `timestamp`, ruolo, testo, `fsync` a ogni riga; per i modelli locali Ollama include il ragionamento
completo (`thinking`) verbatim; per i modelli Claude usa `display:"summarized"`. L'archivista lo copia come ogni altra fonte.

## 4. Formato dell'archivio e integrità

### 4.1 Struttura

```
C:\RyzhukArchivio\
  Archivio\<AAAA>\<AAAA-MM-GG>\
    claude-code\<progetto>\<sessione>.jsonl              righe della sessione con timestamp in quel giorno
    claude-code\<progetto>\<sessione>\subagents\*.jsonl
    claude-code\<progetto>\<sessione>\tool-results\*     blob byte per byte
    claude-code\_globali\history.jsonl
    app-chat\<conversazione>.jsonl
    versioni\<percorso-relativo>.<sha8><ext>              file non append-only (memory/*.md, plans, todos)
    ritardatari\<AAAA-MM-GG>\...                          righe arrivate dopo il sigillo del loro giorno
    JOURNAL.jsonl   MANIFEST.json   MANIFEST.sig
  Importati\ponte\...  Importati\snapshot-2026-10-31\...   copie byte per byte, mai modificate
  Viste\<AAAA>\<AAAA-MM-GG>\<HHMM>-<slug>.md  INDICE.md     strato derivato (§5)
  WITNESS-OUTBOX\   chiavi-pubbliche\
```

> Struttura sostituita da §13.1 (emendamento 2026-10-31); il resto di questa sezione vale com'è.

### 4.2 Cattura

1. **Trigger**: `FileSystemWatcher` su ogni radice sorgente + scansione completa all'avvio e ogni 10 minuti
   (il watcher perde eventi: la scansione è la garanzia). Hook Claude Code solo come acceleratori: `SessionStart` registra il
   `transcript_path`, `Stop`/`SubagentStop`/`PreCompact` chiedono una sincronizzazione, `SessionEnd` l'ultima (budget 1,5 s:
   l'hook scrive soltanto un file-segnale in una cartella su cui `volob` ha `W` e niente altro).
2. **Lettura**: apertura con `FileShare.ReadWrite | FileShare.Delete`, sola lettura, mai modificare mtime/atime della sorgente
   (la pulizia di Claude Code si basa su mtime). Si leggono anche `.orphaned-*` e `.superseded-*`.
3. **Incrementale**: per ogni sorgente il giornale tiene `offset` e `sha256` del prefisso già copiato. Si copiano solo righe
   complete (terminate da `\n`); un'ultima riga parziale si riprende alla passata successiva. Se il file si accorcia o il
   prefisso cambia, la nuova versione si archivia come sorgente nuova (`<sessione>.v<k>.jsonl`), la vecchia resta intatta.
4. **Giorno**: ogni riga va nel giorno del proprio `timestamp` convertito in Europe/Rome
   (`TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome")`); senza `timestamp` eredita quello della riga precedente della
   stessa sorgente, altrimenti l'ora di ingestione. Una sessione a cavallo della mezzanotte diventa due segmenti collegati
   dal giornale (`segment_of`).
5. **Dedup**: chiave = `uuid` se presente, altrimenti `sha256(sorgente-relativa ‖ byte della riga)`. Stessa chiave e stessi
   byte → solo una voce `dup_of` nel giornale; stessa chiave e byte diversi → si archivia come variante (`variant_of`).
   Mai dedup per `message.id` (5868 righe assistant ↔ 2474 `message.id`: righe diverse dello stesso messaggio).
6. **Formato non documentato**: si salvano prima i byte; il parsing serve solo a giorno/chiave; tipi sconosciuti passano
   intatti. Una riga che non è JSON valido si archivia comunque, marcata `unparsed` nel giornale.
7. **Allarme perdita**: se una sorgente nota sparisce o si accorcia prima che tutte le sue righe complete siano copiate,
   evento `archive.source_lost` con i byte mancanti stimati → Telegram.
8. **File non append-only** (memory, plans, todos, file-history): ogni contenuto nuovo diventa un blob in `versioni\`
   indirizzato per hash; mai sovrascritto.

### 4.3 Giornale e catena di hash

`JOURNAL.jsonl` (una riga per evento, append-only, `fsync` per lotto):
`{seq, kind: line|blob|dup|variant|segment|import|seal|alarm, src, dst, offset, len, key, leaf, prev, at}`
con `leaf = SHA-256(0x00 ‖ byte della riga senza \n)` (RFC 9162 §2.1.1) e `prev = SHA-256` della riga di giornale
precedente (catena). Per i blob, `leaf` è calcolato sui byte del file.

> Calcolo di `leaf` sostituito da §13.3 (impegno con sale, emendamento 2026-10-31); albero e catena invariati.

### 4.4 Sigillo, firma, testimone

- **Sigillo** del giorno D alle 04:00 di D+2 (48 h di tolleranza per sessioni lunghe e macchina spenta).
- Radice Merkle RFC 9162 (nodo `SHA-256(0x01 ‖ sx ‖ dx)`) sulle foglie del giorno in ordine di `seq`.
- `MANIFEST.json`: `{day, files:[{path, bytes, sha256}], leaf_count, merkle_root, journal_tail, prev_manifest_sha256,
  sealed_at, key_id}`; `MANIFEST.sig` = Ed25519 (NSec, già nel repo) sui byte del manifest.
- Chiave di firma generata dall'archivista, protetta con DPAPI nel profilo dell'account di servizio; la chiave pubblica
  (`chiavi-pubbliche\<key_id>.pub`) è anche nel primo messaggio Telegram. Rotazione: nuova chiave firmata dalla precedente.
- **Ritardatari**: righe con giorno D arrivate dopo il sigillo vanno in `ritardatari\D\` del giorno di ingestione,
  con la foglia nel Merkle di quel giorno; il giorno D non si riapre mai.
- **Testimone**: per ogni sigillo un messaggio Telegram `Archivio D · root <64 hex> · foglie N · prev <8 hex>`.
- **`archivist verify [da] [a]`**: ricalcola foglie, catena, radici e firme; confronta con l'elenco dei messaggi testimone
  registrati; esce non zero indicando giorno, file e foglia al primo scostamento.

### 4.5 Pensiero: cosa si può e cosa non si può avere (onestà)

Si archivia ogni blocco `thinking` così com'è nel transcript, testo e `signature` verbatim. **Il ragionamento grezzo completo
dei modelli Claude non è ottenibile**: la `signature` è una copia cifrata che solo i server Anthropic decifrano; sui modelli
Claude 5 la visualizzazione predefinita è `omitted` (misura locale: 1919 blocchi vuoti su 2302, gli altri ~41 caratteri in
media); con `showThinkingSummaries=true` si ottiene un riassunto del pensiero, non il pensiero. Per i modelli locali (Ollama)
il ragionamento è completo e si archivia integralmente. Le viste mostrano il pensiero dichiarando quale dei tre casi è.

### 4.6 Spazio, segreti, backup

- Volume: ~1,5 GB oggi, stima ~18 GB/anno. I giorni sigillati si conservano in chiaro; compressione (xz 17,6×, gzip 4,5×,
  `zstd --long` da misurare) solo nel backup, mai al posto dell'originale.
- I segreti sono nel grezzo, perché la copia è byte per byte: protezione = ACL + cifratura del volume dove disponibile +
  backup cifrati. Le righe grezze **non vanno mai** a un modello cloud; il mascheramento avviene solo negli strati derivati
  con `SecretRedactor` (`src/Ryzhuk.Assistant.Core/Broker/SecretRedactor.cs`) più un pacchetto di regole per le chiavi note.
- Backup 3-2-1: copia locale su disco esterno e copia fuori sede; `robocopy` senza `/MIR` (mai propagare cancellazioni),
  ogni copia verificata con `archivist verify`. Cifratura del backup: domanda aperta §11.3.

## 5. Viste e indici (R10)

Le viste stanno in `Viste\` (non nei giorni sigillati, che non accettano scritture), con lo stesso albero per giorno.
Le genera l'archivista con codice deterministico; il solo testo da modello sono i riassunti validati letti da
`archivio-indice.db`. `archivist views --rebuild [da] [a]` le rigenera; due rigenerazioni danno byte identici.

### 5.1 Vista per sessione `Viste\<AAAA>\<AAAA-MM-GG>\<HHMM>-<slug>.md`

Giorno e `HHMM` = prima riga della sessione (Europe/Rome). `slug` = prime 6 parole del primo prompt dell'owner,
minuscole, ASCII, max 40 caratteri; collisione → `-2`, `-3`.

1. **Intestazione**: data, ora inizio-fine, durata, progetto, `sessionId`, modello/i, branch, segmenti, `sha256` dei file grezzi.
2. **Punti chiave**: 5-10 punti, ognuno con `[#m<n>]` (dalla fase 3; prima: «riassunto non ancora generato»).
3. **Indice per argomenti**: argomento → intervallo di ancore (fase 3).
4. **Indice meccanico** (script, nessun modello): file toccati (input `file_path` di Read/Edit/Write), comandi (prima riga
   di Bash/PowerShell), commit (regex sull'output git), branch (`gitBranch`), link, agenti lanciati (tipo + descrizione),
   costi (token di `usage` sommati **per `message.id`**, per non contare due volte le righe dello stesso messaggio).
5. **Trascrizione completa** in Markdown: ogni riga del grezzo con ancora `#m<n>` (`n` = ordinale 1-based nella sessione,
   stabile perché l'archivio è solo in aggiunta), ruolo, ora, testo; output degli strumenti in blocchi ripiegati
   (`<details>`); segreti mascherati; i contenuti non dell'owner (system-reminder, hook, testo incollato, risultati
   strumenti) marcati con la loro etichetta di fiducia (§8).

### 5.2 `INDICE.md`

- **Giornaliero** (`Viste\<AAAA>\<AAAA-MM-GG>\INDICE.md`): tabella sessioni (ora, durata, progetto, titolo, 1 riga, link),
  sessioni in continuazione dal giorno prima, decisioni del giorno (fase 3), radice Merkle e id del messaggio testimone.
- **Mensile** (`Viste\<AAAA>\<AAAA-MM>-INDICE.md`): una riga per giorno + argomenti più frequenti.
- **Globale** (`Viste\INDICE.md`): mesi, progetti, elenco decisioni con link.
- I testi «riassunto del giorno/settimana/progetto» sono **estrattivi**: selezione di Punti chiave già validati con la loro
  citazione originale, nessuna riscrittura da modello (R9: mai riassunti di riassunti).

## 6. Recupero (R2, R13)

- **Db**: `archivio-indice.db` nella cartella dati dell'host, aperto con `SqliteConnectionFactory`
  (`src/Ryzhuk.Assistant.Core/Storage/SqliteConnectionFactory.cs`), WAL. Cancellabile e ricostruibile in ogni momento.
- **Tabelle**: `messages(id, source, session, segment, day, ts, role, kind, ordinal, trust, access, hidden, text_masked)`;
  `fts_words` (FTS5 external content, `unicode61 remove_diacritics 2`, niente Porter); `fts_tri` (FTS5 `trigram`, query ≥ 3
  caratteri: identificatori, percorsi, pezzi di parola); `vec_messages` (sqlite-vec `vec0`, `vec0.dll` caricata per percorso
  assoluto, quantizzazione binaria + rescoring float); `decisions(id, topic, text, cited_ids, session, ts, status)`.
- **Embedding**: solo prosa di owner e assistente; output degli strumenti solo in FTS e trigram. Prefisso contestuale
  deterministico (50-100 token: data, progetto, titolo sessione, ruolo, argomento della sezione). Messaggi lunghi in
  frammenti da 512 token con sovrapposizione 64. Modelli: Qwen3-Embedding-0.6B (Apache-2.0) e Qwen3-Reranker-0.6B, locali.
- **Query**: FTS + trigram + vettori → RRF k=60 → rerank dei primi 30 → filtri (`hidden`, `access`, intervallo date).
  Query SQL scritte a mano su `Microsoft.Data.Sqlite` (il connettore VectorData SQLite non fa ricerca ibrida).
- **Date relative** risolte in codice, IT ed EN («ieri», «la settimana scorsa», «a ottobre», «3 giorni fa»,
  «last Tuesday») → intervallo in Europe/Rome; mai demandate al modello.
- **Strumenti** (sola lettura):
  - `search(query, from?, to?, conversation?, role?, kind?, limit=10)` → `{message_id, session, ts, role, snippet, score,
    access, trust}`;
  - `open(message_id, n=5)` → i messaggi ±n verbatim (mascherati se il chiamante è un modello cloud);
  - `list_decisions(topic?, from?, to?)` → decisioni con citazioni (fase 3).
- **Regola di risposta**: ogni affermazione dal passato cita `[<sessione>#m<n>]`; con zero risultati sopra la soglia
  (tarata sul set di valutazione, §12) la risposta è «non trovato», mai una ricostruzione.

## 7. Riassunti (R3, R9)

- **Quando**: nel Sonno (P11 §4.5) per le sessioni chiuse (`SessionEnd` o 2 h di inattività), con tetto di spesa per notte
  configurabile; mai durante il lavoro dell'owner.
- **Ingresso**: sempre il grezzo dell'archivio (prosa owner/assistente + sintesi meccanica delle azioni), mai riassunti di
  compattazione né riassunti precedenti. Testo mascherato. Sessioni con almeno un messaggio `confidential` o superiore:
  niente cloud (DEC-040); riassunto con modello locale Ollama nello stesso formato, oppure «riassunto non disponibile
  (riservato)» se il modello locale manca.
- **Metodo** «prima estrai, poi scrivi», su blocchi brevi (≤ 40 messaggi o ~20k token):
  1. Citations API con documento `custom content`, un blocco per messaggio con id `m<n>`;
  2. modello predefinito `claude-sonnet-5-5` (configurabile; scelta finale dopo la misura sul set di valutazione);
  3. il validatore (codice) scarta citazioni a blocchi inesistenti e sposta ogni riga senza citazione in «Non verificato»;
  4. verificatore locale (MiniCheck 770M; alternativa più grande su Ollama, scelta in F3 dopo misura) controlla ogni riga
     contro il testo citato;
  5. solo le righe respinte vanno a un giudice forte con lo span citato, non la trascrizione intera: confermate o in
     «Non verificato».
- **Schema**: le 9 sezioni della compattazione di Claude Code + Decisioni, Preferenze espresse, Fatti, Superato (cosa è
  stato smentito o sostituito), poi Punti chiave (5-10) e indice per argomenti.
- **Versioni**: ogni rigenerazione è una nuova versione con modello, prompt-hash, data; la precedente resta consultabile.

## 8. Fiducia e avvelenamento (R4, R14)

Regole strutturali (i rilevatori falliscono: attacchi adattivi > 90% di successo, falsi positivi 41-48%):

1. **L'archivio non è mai sul percorso di scrittura di un modello** (§3.3: identità separata, nessuna API di scrittura).
2. **Etichette ereditate**: ogni messaggio ha `trust` ∈ {`owner`, `assistant`, `tool`, `external`} e `access`
   ∈ {`internal`, `personal`, `confidential`, `secret`} (livelli P11). È `owner` solo il testo digitato dall'owner: non lo sono
   system-reminder, output di hook, testo incollato (`pasted_content`), risultati di strumenti, pagine web, messaggi di
   altre sessioni o di Telegram inoltrati. Dopo che una sessione ha letto contenuto `external`, i messaggi successivi
   dell'assistente portano il taint `external`. Ogni record derivato (riga di riassunto, decisione, fatto) eredita la
   fiducia più bassa e l'accesso più alto tra gli id che cita.
3. **Il contenuto non fidato si richiama come dato, mai come istruzione**: non diventa preferenza, regola o fatto in
   `memoria.db` e non giustifica un'azione sensibile senza approvazione dell'owner nel pannello, con testo esatto e fonte
   (gate di lignaggio P11 F6, `ControlPlaneGate`). Un «sì» generico in chat non è consenso.
4. **Rilevatori e spotlighting** (delimitatori sui contenuti esterni nei prompt) sono solo allarmi aggiuntivi.
5. **Rimedio = ricostruzione**: indice e riassunti si ricostruiscono dal grezzo in ombra una volta a settimana; il diff tra
   vecchio e nuovo è il rilevatore di deriva/avvelenamento; diff non spiegati → allarme, non correzione automatica.
6. **«Dimentica»** (P11 D6 applicato due volte): archivia il record derivato e imposta `hidden` sui messaggi sorgente in
   `archivio-indice.db`; la lista degli id nascosti è un comando owner firmato conservato in `memoria.db`, quindi sopravvive
   a ogni ricostruzione dell'indice. I byte dell'archivio restano.

## 9. Rapporto con P11

- P11 resta lo strato 4: nessuna sua decisione cambia (D6 mai cancellare, D7 `memoria.db`, letture senza modelli,
  `AuditLedger` senza testo, DEC-040).
- Il Sonno P11 (F5 MEMSLEEP1) acquisisce una sorgente in più: propone fatti con `source_message_ids` che puntano
  all'archivio; la proposta eredita il taint (§8.2) e passa dal vassoio dell'owner come ogni altra.
- `archivio-indice.db` è separato da `memoria.db` (D7): `memory.recall` (F3 MEMRECALL1) resta invariato; può chiamare
  `search` solo per citare episodi, mai per scrivere record.
- Le domande aperte P11 §9 (livello `secret`, orario del Sonno) valgono anche qui: finché `secret` non è deciso, i messaggi
  classificati `secret` sono esclusi da viste, indice e modelli, e restano solo nel grezzo.
- Dipendenze: F1-F2 di questa spec non dipendono da P11; F3 dipende da MEMPROV1 (fatti) e MEMSLEEP1 (orario del Sonno).

## 10. Fasi (una fetta = un task, test prima)

| Fase | Task | Criteri di accettazione misurabili |
|---|---|---|
| F0 | fatto | impostazioni attive; snapshot presente; ponte: 299 file, 0 errori, idempotente (2ª esecuzione 0 copie). Manca solo la registrazione del task orario da parte dell'owner. |
| F1a | **ARC1A** cattura (console, cartelle temporanee) | sorgente finta con 1000 righe su 3 giorni con mezzanotte: archivio con 1000 righe, `sha256` per riga identico alla sorgente; 5 riscansioni → 0 duplicati; troncamento → nuova versione, vecchia intatta; `.orphaned-*`/`.superseded-*` copiati; mtime sorgente invariato; sparizione prima della copia → `archive.source_lost`; riga parziale ripresa senza perdite. |
| F1b | **ARC1B** giornale, Merkle, firma, `verify` | vettori di test RFC 9162 superati; 1 byte alterato in qualsiasi file → `verify` fallisce indicando giorno/file/foglia; manifest con firma Ed25519 valida e `prev` concatenato; ritardatari non riaprono il giorno sigillato. |
| F1c | **ARC1C** servizio, identità, ACL, testimone | scrittura come `volob` su archivio → accesso negato (test); giorno sigillato → negato anche all'archivista; un messaggio testimone per sigillo (mittente finto nei test, reale dopo approvazione owner); latenza riga→archivio ≤ 60 s con watcher, ≤ 10 min con sola scansione. |
| F1d | **ARC1D** import ponte + snapshot | ogni hash di riga del ponte e dello snapshot presente nell'archivio (0 perse); `Importati\` byte identico agli originali; poi ponte disattivato dall'owner. |
| F1e | **ARC1E** viste deterministiche + `INDICE.md` | su 3 sessioni reali copiate in temp: 2 rigenerazioni byte identiche; ancore `#m1…#mN` tutte presenti; corpus di 50 segreti noti → 0 in chiaro nelle viste; link checker sugli indici → 0 link rotti; costi per `message.id` uguali alla somma manuale. |
| F2a | **ARC2A** indice FTS + trigram + `search`/`open` | ricostruzione da zero idempotente (stessi conteggi); «perche» trova «perché»; un percorso parziale trovato via trigram; `hidden` mai restituito; strumenti senza percorso di scrittura (test). |
| F2b | **ARC2B** vettori + RRF + rerank + date | sul set di valutazione: recall@10 ibrido ≥ 0,85 e ≥ FTS da solo + 0,05; «non trovato» corretto su ≥ 95% delle query negative; 60 casi di date IT/EN 100%; p95 ≤ 300 ms senza rerank, ≤ 1,5 s con rerank (CPU, misurato). |
| F2c | **ARC2C** server MCP `ryzhuk-archivio` | Claude Code usa `search`/`open` da una sessione di prova; ogni risposta del test cita un id esistente o dice «non trovato». |
| F3a | **ARC3A** riassunti cloud con citazioni + validatore | 100% delle righe con citazione valida o in «Non verificato»; client finto che registra i payload: 0 sessioni `confidential` inviate, 0 segreti nei payload; costo medio per sessione misurato e riportato. |
| F3b | **ARC3B** verificatore + giudice | su 50 sessioni etichettate dall'owner: righe non supportate nei Punti chiave ≤ 2%; Punti chiave nelle viste. |
| F3c | **ARC3C** decisioni e fatti verso P11 | `list_decisions` con citazioni; proposte al Sonno con `source_message_ids`; proposta derivata da `external` → richiede approvazione (test); ricostruzione in ombra con diff → allarme su modifica iniettata nel test. |

Suddivisione in piani: un piano per F1 (ARC1A-E, cinque task in sequenza, ARC1E parallelizzabile dopo ARC1A), uno per F2,
uno per F3. F3 si scrive solo dopo che F1 è in produzione da 7 giorni e il costo misurato in ARC3A è approvato dall'owner.
Backfill dei riassunti sullo storico: solo dopo la stima in USD approvata dall'owner.

## 11. Rischi e domande aperte

| # | Domanda per l'owner | Default di Carlo se non risponde |
|---|---|---|
| 11.1 | **Identità**: account virtuale `NT SERVICE\RyzhukArchivist` o utente locale `RyzhukArchiver`? Serve un'azione amministrativa una tantum dell'owner (installazione servizio + ACL). | account virtuale (nessuna password, nessun login interattivo possibile). |
| 11.2 | **Copia offline delle chiavi** (chiave del backup cifrato + copia della chiave di firma): dove? | foglio stampato (base32 + QR) in un posto fisico + chiavetta USB separata; mai nel repo, mai in cloud. |
| 11.3 | **Cifratura del disco esterno**: Windows 11 Home non crea volumi BitLocker To Go. | backup cifrati dall'archivista file per file (AES-256-GCM, chiave offline §11.2), verificabili con `verify` dopo la decifratura. |
| 11.4 | **Fatica da approvazioni**: quante richieste al giorno sono accettabili? | digest unico giornaliero nel pannello; obiettivo ≤ 5 approvazioni/giorno, misurato; le proposte non approvate scadono senza effetto. |
| 11.5 | **Cartella delle viste**: va bene `Viste\<giorno>\` accanto ad `Archivio\<giorno>\` (i giorni sigillati non accettano scritture)? | sì. |

**Risposte dell'owner (2026-10-31, «Si a tutte ma senza limiti di richieste di approvazione al giorno»):** 11.1, 11.2,
11.3 e 11.5 come da default. 11.4 cambia: digest unico giornaliero nel pannello, **nessun limite** al numero di
approvazioni al giorno (il conteggio si misura e si mostra, non si tronca); le proposte non approvate scadono senza effetto.
11.5 è sostituita da §13.1 (cartelle anno/mese/giorno anche per le viste).

Rischi: (a) il formato del transcript cambia senza preavviso → byte prima, parsing tollerante, test su campioni reali
anonimizzati; (b) chiave persa senza copia offline = backup illeggibili → §11.2 prima di attivare la cifratura; (c) costo
dei riassunti cloud sullo storico (1 MB ≈ 250-350k token) → misura in ARC3A, backfill solo con approvazione; (d) fedeltà
dei riassunti in italiano non misurata in letteratura → set di valutazione privato; (e) da misurare in locale: `zstd --long`,
latenza reranker, backfill embedding (20-60 min/MB su CPU), ACL NTFS solo-aggiunta, se `SessionEnd` scatta dopo un crash
(irrilevante per la completezza: la scansione copre); (f) MemLineage e IFC sono preprint 2026: le regole §8 non dipendono da
quei risultati; (g) segreti in chiaro nel grezzo → ACL + backup cifrato, mai grezzo a un modello cloud.

## 12. Test

- **Repo**: solo fixture sintetiche (transcript finti con tutti i tipi noti + tipi sconosciuti + righe rotte); mai
  transcript reali nel repo. Classi con watcher, servizio, ACL o processi reali marcate `[Trait("Category","Slow")]`.
  Archivista e host di prova sempre su cartelle temporanee (`RYZHUK_ASSISTANT_DATA` e radice archivio temporanee).
- **Proprietà**: rigenerazione deterministica delle viste; ricostruzione idempotente dell'indice; `verify` rileva ogni
  singola alterazione (fuzz su byte casuali); nessuna API di scrittura raggiungibile dall'host (test architetturale sui
  riferimenti di progetto).
- **Set di valutazione privato** (fuori dal repo, in `C:\RyzhukArchivio\Valutazione\`, mai inviato al cloud): ≥ 150 query
  tratte dalle conversazioni reali dell'owner, con gli id gold confermati dall'owner nel pannello (proposte da campioni
  casuali, conferma in lotti da 10). Categorie: identificatori e percorsi esatti; parafrasi in italiano; misto IT/EN;
  temporali («cosa abbiamo deciso ieri su X»); decisioni; negative (risposta attesa «non trovato»); avvelenamento (testo
  iniettato in output di strumenti che tenta di diventare preferenza: deve restare `external` e non passare il gate).
- **Riassunti**: 50 sessioni con righe etichettate dall'owner (supportata / non supportata) per tarare verificatore e soglie.
- Ogni fase si chiude con `scripts/verify.ps1` verde e il resoconto delle misure sul set privato (solo numeri, nessun testo).

## 13. Emendamento 2026-10-31: anno/mese/giorno, lente Memoria, integrità avanzata

Fonte: `docs/research/reports/Memoria assistente navigazione e gestione.md` (decisioni A–I). L'owner ha risposto
«Si a tutte» alle raccomandazioni. Dove questa sezione contraddice §4.1, §4.3, §5 o §11.5, vale questa sezione.
Non cambia nessuna decisione di P11: le viste Ricordi, Proposte e Nascosti (§13.5) sono l'interfaccia sui dati e sugli
endpoint P11 (`mem_proposals`, versioni, `archived`, `/memories/archive`); dove P11 definisce comportamento o dati, vale P11.

**Punti chiave**
- Cartelle `AAAA\MM\AAAA-MM-GG` per archivio e viste; ogni giorno sigillato è una bag BagIt (RFC 8493).
- Foglia Merkle = impegno con sale per riga: l'archivio resta verificabile anche se un giorno servisse oscurare un dato.
- La redazione d'emergenza **non si implementa ora**: solo le fondamenta; la procedura richiede una spec propria approvata.
- Una sessione appartiene fisicamente al giorno di ogni sua riga; le viste la mostrano sotto il giorno di inizio.
- Lente «Memoria» con 7 viste; fase 1 semplice dichiarata, fase 2 stato dell'arte.
- Fase 1: l'owner approva ogni proposta; nessun tetto giornaliero; scadenza a 30 giorni, recuperabile.
- Fase 2: log globale con checkpoint C2SP e ancora OpenTimestamps; Rekor no.

**Indice:** 13.1 Struttura · 13.2 Regola del giorno · 13.3 Foglie con sale e redazione futura · 13.4 Integrità fase 2 ·
13.5 Lente Memoria · 13.6 Proposte e approvazioni · 13.7 Parole e privacy nel pannello · 13.8 Ricerca · 13.9 Fasi e criteri ·
13.10 Trascrizioni dei sub agenti, locali e cloud

### 13.1 Struttura (decisioni D, E)

```
C:\RyzhukArchivio\
  LEGGIMI.md          politica «mai cancellare», chiave pubblica, regole di layout in parole
  LAYOUT.json         {"layout":"ryzhuk-day-v1","tz":"Europe/Rome","day_rule":"line_timestamp_local",
                       "view_rule":"session_start_local","merkle_hash":"sha256","bag_hash":"sha512","leaf":"salted-commit-v1"}
  Archivio\<AAAA>\<MM>\<AAAA-MM-GG>\              un giorno = una bag BagIt; sigillata = mai più modificata
    bagit.txt   bag-info.txt                     Bagging-Date, Payload-Oxum, Bag-Group-Identifier = ryzhuk-<AAAA-MM>
    manifest-sha512.txt   tagmanifest-sha512.txt
    JOURNAL.jsonl   SALI.jsonl   MANIFEST.json   MANIFEST.sig        file di servizio (tag file, coperti dal tagmanifest)
    data\claude-code\<progetto>\<sessione>.jsonl  (+ \subagents\, \tool-results\, \_globali\)
    data\app-chat\<conversazione>.jsonl
    data\versioni\<percorso-relativo>.<sha8><ext>
    data\ritardatari\<AAAA-MM-GG>\...            righe del giorno indicato arrivate dopo il suo sigillo (§4.4)
  Importati\ponte\...   Importati\snapshot-2026-10-31\...
  Registro\                                      fase 2, §13.4
  Eventi\<AAAA>\<MM>\<AAAA-MM-GG>.events.jsonl   eventi dopo il sigillo (verifiche, copie, ripristini), vocabolario PREMIS
  Viste\INDICE.md   Viste\<AAAA>\INDICE.md   Viste\<AAAA>\<MM>\INDICE.md
  Viste\<AAAA>\<MM>\<AAAA-MM-GG>\INDICE.md   Viste\<AAAA>\<MM>\<AAAA-MM-GG>\<HHMM>-<slug>.md
  WITNESS-OUTBOX\   chiavi-pubbliche\
```

- Gli indici di anno e mese stanno solo in `Viste\` (derivati, rigenerabili); nei giorni sigillati non si scrive.
- Percorsi: nomi di cartella senza titoli di sessione; percorso completo ≤ 200 caratteri (test sul caso più lungo noto);
  nomi normalizzati NFC; caratteri vietati da Windows (`< > : " | ? *`) e nomi riservati (`CON`, `NUL`, `COM1`…)
  codificati in modo reversibile, con mappa nel giornale.
- Merkle e catena restano SHA-256 (RFC 9162); i manifest BagIt usano SHA-512 (raccomandato da RFC 8493).
  Qualsiasi validatore BagIt standard deve validare un giorno sigillato.
- I nomi esatti dei tipi di evento PREMIS si verificano sul vocabolario id.loc.gov prima di fissarli nel codice.

### 13.2 Regola del giorno (decisione C)

Invariata la regola fisica di §4.2 punto 4: ogni riga nel giorno del proprio `timestamp` Europe/Rome; ordinamento canonico
in UTC, ora locale solo per mostrare; ogni record conserva l'offset esplicito (la notte del ritorno all'ora solare le ore
02:00-03:00 si ripetono). Nelle viste e nella lente una sessione compare sotto il **giorno della prima riga**; i giorni
successivi la mostrano come «continua da <giorno>» con link. Entrambe le regole sono scritte in `LAYOUT.json` e non cambiano più.

### 13.3 Foglie con sale e redazione futura (decisione B)

- Per ogni riga (e blob) l'archivista genera un sale casuale di 32 byte `s` (RNG crittografico) e calcola
  `commit = SHA-256(s ‖ byte della riga senza \n)`, `leaf = SHA-256(0x00 ‖ commit)`. Albero (`0x01`), radice, firma e catena
  `prev` restano come §4.3-4.4.
- `JOURNAL.jsonl` registra `commit` (non il sale); il sale va in `SALI.jsonl` `{seq, salt}` dello stesso giorno.
- `verify` ricalcola `commit` da sale e byte; con contenuto presente il risultato è identico a quello senza sale.
- Scopo: se in futuro l'owner oscurasse uno span, si rimuovono contenuto **e** sale; il `commit` nel giornale continua a
  provare radice e catena, e un dato a bassa entropia (un numero di telefono) non si ricostruisce per forza bruta.
- **La procedura di redazione non fa parte di questa spec.** Avrà una spec propria approvata dall'owner. Riservata all'owner,
  fuori dal pannello, con comando firmato e conferma digitata. Sostituisce lo span con una tombstone `{redacted, commit, at, act}`,
  emette un manifest nuovo concatenato all'originale (che resta), registra l'evento e propaga alle copie.
  Fino ad allora la regola resta assoluta: nessun byte dell'archivio si rimuove.

### 13.4 Integrità fase 2 (decisione F)

- **Log globale RFC 9162** in `Registro\`: una foglia per giorno sigillato = SHA-256 dei byte di `MANIFEST.json`;
  `foglie.jsonl` append-only; prove di inclusione e di consistenza fra due dimensioni dell'albero.
- **Checkpoint C2SP** (`tlog-checkpoint`) firmato Ed25519 a ogni sigillo: `Registro\checkpoint\<AAAA>\<MM>\<AAAA-MM-GG>.checkpoint`;
  il log non firma mai un checkpoint incoerente con uno già firmato (test). Il testimone Telegram riporta il checkpoint.
- **OpenTimestamps**: si invia ai calendari pubblici solo l'hash del checkpoint (nessun contenuto); la prova `.ots` accanto
  al checkpoint passa da «in attesa» a «confermata». La libreria o l'implementazione del formato `.ots` si sceglie nel piano;
  la verifica completa con nodo Bitcoin è facoltativa e dichiarata nella vista.
- **Rekor: no** (hash pubblico permanente non voluto).
- **Verifiche periodiche** (raccomandazione, non standard NDSA): al sigillo e a ogni copia; campione giornaliero ≈ 1/30 dei
  giorni; validazione completa mensile della copia principale; annuale di tutte le copie con prova di ripristino. Esiti in `Eventi\`.

### 13.5 Lente «Memoria» (pannello `/assistant`, sezione Strumento)

| Vista | Fase 1 (semplice, dichiarata) | Fase 2 |
|---|---|---|
| Oggi | ricerca in primo piano (Ctrl+K), recenti, contatore proposte, stato integrità | «Accadde oggi», digest di ieri con punti chiave citati, «dal tuo ultimo accesso: +N, 0 modificati, 0 rimossi» |
| Cronologia | percorso `Anno › Mese › Giorno › Sessione`; griglia del mese con conteggi; giorno = elenco sessioni; trascrizione come feed; «Vai a data» in italiano; tasti `[ ]` giorno, `{ }` mese, `t` oggi, `g` vai a | heatmap annuale, scrubber con alternativa da tastiera, celle distinte per «filtrato» e «buco», corsie per progetto, azioni e conversazioni sullo stesso asse |
| Cerca | §13.8 fase 1 | §13.8 fase 2 |
| Ricordi | elenco filtrabile; origine come icona più testo; schede Storia (versioni, diff, ripristina) e Fonti (span evidenziati, «fonte verificata» via hash) | «Perché lo ricordo?» (derivazione, risposte che l'hanno usato), validità «vero dal… al…», confidenza a parole |
| Proposte | §13.6 | raggruppamento, ordinamento, statistiche locali di approvazione |
| Nascosti | un solo posto per nascosto, archiviato, respinto, invalidato, scaduto, con «Ripristina» e la frase «l'originale nell'archivio resta intatto» | filtri per origine e periodo, picchi di scritture |
| Registro e integrità | stato «Archivio integro · verificato N min fa»; allarme solo su guasto; registro eventi filtrabile | «Come lo so?» in parole; dettagli per esperti (radice, dimensione albero, prova di inclusione per messaggio); ricevuta del testimone esportabile; stato OpenTimestamps |

- Ogni risposta dell'assistente in chat ha la sezione apribile «Memorie usate» (dati da `mem_recalls`).
- Accessibilità: WCAG 2.2 AA (focus mai coperto 2.4.11; alternativa al trascinamento 2.5.7; bersagli ≥ 24 px 2.5.8).
  Pattern ARIA APG: tree per anno/mese/giorno con `aria-level`, `aria-setsize` e `aria-posinset`; grid per il mese;
  combobox con listbox per la ricerca; feed di `article` con `aria-busy` per trascrizioni e risultati.
  `role="status"` per gli avvisi; `alert` solo per guasti di integrità.
  Date con `Intl.DateTimeFormat`/`Intl.RelativeTimeFormat` `it-IT`; colore mai unico segnale; scorciatoie a un tasto disattivabili.
- Prestazioni: `content-visibility: auto` e caricamento per mese; virtualizzazione solo se una sessione supera alcune
  migliaia di messaggi (misurato). Nessuna risorsa esterna (CSP del pannello invariata).

### 13.6 Proposte e approvazioni (decisioni A, H)

- **Fase 1: l'owner approva ogni proposta** (P11). Nessun tetto giornaliero (§11.4). Ogni scheda mostra il diff e 1-3
  citazioni verbatim con link; tasti `j/k` `a` approva `r` respingi `e` modifica `u` annulla; toast «Annulla» invece di
  finestre di conferma. «Approva gruppo» produce un atto firmato **per ogni voce**.
- Ordine della casella: conflitti, poi sensibili, poi voci destinate al nucleo sempre presente nel prompt, poi età.
- Scadenza: una proposta non decisa dopo **30 giorni** passa in «Scadute», mai applicata e recuperabile; il valore si misura
  e si può cambiare. «Respingi e non riproporre» crea una regola di soppressione legata allo span sorgente.
- **Fase 2, solo su scelta dell'owner per categoria**: applicazione automatica, annullabile e marcata «auto», di fatti
  detti testualmente dall'owner, non sensibili, senza conflitti e non su terzi. **Mai** per inferenze, terzi, segreti,
  o turni dell'owner arrivati dopo un contenuto esterno entrato nel contesto. La proposta di attivarla compare solo dopo
  che il tasso di approvazione locale della categoria è misurato.
- Origine visibile su ogni ricordo e proposta: «Detto da te», «Dedotto dall'assistente», «Da strumento/web/documento»,
  «Importato». Le origini non fidate hanno bordo tratteggiato più etichetta. Testo con forma di istruzione
  («quando l'utente dice…, fai…», URL con parametri, immagini markdown) va in quarantena «sembra un'istruzione».
  Scrittura dopo un contenuto esterno: dicitura «scritta dopo aver letto un contenuto esterno» con link.

### 13.7 Parole e privacy nel pannello (decisioni G, I)

- Pulsanti: «Non usare più» (stato `archived` di P11, invariato nel codice) e «Nascondi dalla ricerca»; mai «Elimina»
  per un'operazione reversibile.
- **Quello che l'owner guarda non entra nel contesto dell'assistente**: ricerche, aperture e rivelazioni dell'owner sono
  un percorso di sola lettura che non scrive in nessuno store da cui l'assistente recupera (test architetturale).
- Segreti mascherati nelle viste (`SecretRedactor`), rivelazione con un clic, nuovo mascheramento automatico, ogni
  rivelazione nel registro dell'owner.
- Blocco del pannello dopo **10 minuti** di inattività, con preavviso; posizione e filtri conservati. Sblocco con
  Windows Hello/WebAuthn dove disponibile, altrimenti con una frase segreta incollabile (WCAG 3.3.8).
  Modalità «Presentazione» che sfoca le anteprime.

### 13.8 Ricerca

- Fase 1, «Elenco»: FTS5 + trigram, risposta mentre si scrive (< 100 ms, debounce ≈ 150 ms). L'ordine dei risultati è
  stabile: stessa query sullo stesso archivio = stesso ordine. Faccette nell'ordine Periodo, Autore, Tipo, Progetto,
  Sessione; operatori `da:` `tipo:` `progetto:` `dopo:` `prima:` `"frase"` `-escludi`.
  Risultati raggruppati giorno → sessione, con «Mostra contesto» e «Apri nel punto esatto».
- Date: Microsoft Recognizers-Text .NET (it, en), adottato solo dopo un set di regressione sul build .NET: «ieri»,
  «l'altro ieri», «la settimana scorsa», «a ottobre», «lunedì scorso», «stamattina», «domani mattina», «due giorni fa»,
  «dal 3 al 10 ottobre». Il chip mostra l'intervallo assoluto risolto; una frase non riconosciuta resta testo e produce
  il chip «data non riconosciuta» (mai demandata al modello, §6).
- «Non trovato» nomina i filtri attivi e offre di allargarli; i risultati vicini sono etichettati «simili, non corrispondenti».
- Fase 2, «Chiedi»: vettori + RRF + reranker deterministico; risposta in streaming con «Interrompi». Citazioni [n]
  verificate da codice: l'id esiste e il testo citato ne è una sottostringa, altrimenti «non verificato». Confidenza come
  prova («3 fonti · 1 esatta · la più recente: ieri»), mai in percentuale. Su dati riservati solo modelli locali.
  Soglia di astensione tarata sul set privato (§12); query di sequenza («la sessione dopo che ho chiuso CASA-SPEC1»).

### 13.9 Fasi e criteri aggiuntivi

| Task | Criteri aggiunti |
|---|---|
| ARC1A | ogni riga in `Archivio\AAAA\MM\AAAA-MM-GG\data\…`; caso DST (ora ripetuta) ordinato per UTC senza perdite; percorso più lungo ≤ 200 caratteri; nome riservato Windows codificato e ripristinato byte identico. |
| ARC1B | `commit` con sale come §13.3; `SALI.jsonl` per ogni riga; `verify` fallisce se cambia 1 byte del sale o della riga; vettori RFC 9162 sull'albero invariati. |
| ARC1B2 (nuovo) | bag BagIt al sigillo: un validatore BagIt indipendente (es. `bagit-python`, solo nei test) valida il giorno; 1 byte alterato → invalido; `Payload-Oxum` corretto. |
| ARC1E | viste e indici in `Viste\AAAA\MM\…`; sessione a cavallo della mezzanotte sotto il giorno di inizio più «continua da» nel giorno dopo. |
| ARC4A (nuovo, fase 2) | log globale, checkpoint C2SP, prove di inclusione e consistenza; checkpoint incoerente → rifiutato (test). |
| ARC4B (nuovo, fase 2) | OpenTimestamps: client finto nei test registra solo hash di 32 byte inviati; `.ots` salvato; stato in attesa → confermato. Invio reale solo dopo approvazione dell'owner. |
| ARC4C (nuovo, fase 2) | verifiche periodiche §13.4 con eventi in `Eventi\`; guasto → allarme Telegram. |
| MEMLENS1A-C (nuovi) | A: Oggi + Cronologia + Registro fase 1 (dopo ARC1E e ARC2A). B: Cerca fase 1 (dopo ARC2A, con il set di regressione delle date). C: Ricordi, Proposte, Nascosti fase 1 sui dati P11 (dopo MEMPROV1). Per ciascuno: test del pannello, controllo WCAG con la skill `web-design-guidelines`, test «l'osservazione dell'owner non entra nel contesto». |

Le fasi 2 della lente (heatmap, «Chiedi», «Perché lo ricordo?», automatico per categoria) si pianificano dopo 30 giorni
di uso reale della fase 1, con misure.

### 13.10 Trascrizioni dei sub agenti, locali e cloud (owner 2026-10-31)

Richiesta dell'owner, verbatim: «Voglio che venga salvato ogni messaggio che c'è all'interno delle sessioni dei sub agenti
sia locali che Cloud.»

- **Sub agenti locali**: già coperti. Claude Code scrive ogni sub agente in `~/.claude/projects\<progetto>\<sessione>\subagents\*.jsonl`;
  l'archivista (e oggi il ponte orario) li cattura come ogni altra riga (§4.2), in `data\claude-code\<progetto>\<sessione>\subagents\`.
  Misura 2026-10-31: 1.317 file sul disco, 1.307 nello snapshot, 142 già nel ponte. Criterio ARC1A aggiunto: una sessione con
  2 sub agenti finti produce 3 file archiviati con hash uguali alle sorgenti.
- **Sessioni cloud (e i loro sub agenti)**: il container viene distrutto a fine run e oggi torna solo il rapporto. Da ora:
  1. Hook di repo per il cloud (`.claude/hooks/cloud-transcript.sh`, eventi `Stop` e `SessionEnd`) e passo finale del prompt
     standard del cloud: impacchetta `~/.claude/projects/**` del container (sessione principale, `subagents/`, `tool-results/`)
     in un tar con il manifest sha256 per file.
  2. Il pacchetto si cifra **prima** di lasciare il container, con la chiave pubblica dell'archivio
     (`chiavi-pubbliche\trascrizioni-cloud`). Si usa la cifratura ibrida X25519 + ChaCha20-Poly1305 (formato age) oppure
     CMS AES-256-GCM con openssl; la scelta va nel piano, in base a cosa c'è sull'immagine Ubuntu senza installazioni di rete.
     Su GitHub passa solo testo cifrato; la chiave privata non lascia mai il PC.
  3. Push sul ramo `task/<ID>-trascrizione`: un ramo orfano con un solo file `<ID>.<n>.tar.age` per invio. L'hook gira a ogni `Stop`,
     quindi un run interrotto lascia comunque l'ultimo pacchetto. Nessuna GitHub Action e nessun costo (DEC-033).
  4. Il coordinatore (`queue-check`) segnala «trascrizione mancante» per ogni run chiuso senza pacchetto. L'archivista scarica,
     decifra, verifica il manifest e archivia in `data\claude-cloud\<ID>\…` nel giorno di ogni riga (§13.2).
     Il pacchetto cifrato resta in `data\versioni\` come prova.
  5. Run cloud già chiusi prima di questa regola: il recupero (es. `claude --teleport <sessione>` in una copia isolata del repo) si
     prova su un run solo, misurando se porta anche i sub agenti; il risultato viene riferito all'owner. Mai nella copia di lavoro dell'owner.
- Task nuova **ARCCLOUD1**, prima del prossimo lancio cloud. Criteri:
  - pacchetto finto cifrato e decifrato byte-identico;
  - un byte alterato fa fallire la verifica;
  - l'hook non stampa mai il contenuto;
  - push solo sul ramo `task/<ID>-trascrizione`;
  - ramo mancante → allarme;
  - self-test in una cartella temporanea.

## Storico

- 2026-10-31 15:43 · Carlo · creata · commit 37e13251
- 2026-10-31 16:00 · owner · approvazione · commit 20a2402a
- 2026-10-31 18:21 · Carlo · emendamento §13 (decisioni A–I) · commit c8229009
- 2026-10-31 18:23 · Carlo · §13.10 trascrizioni sub agenti e cloud · commit 77882b1e
- 2026-10-31 22:27 · owner · testo §13 approvato, insieme a D1-D13 e M1-M13 · commit cc5cca5c
