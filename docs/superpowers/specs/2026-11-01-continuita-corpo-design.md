# Continuità del corpo di Carlo — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-01 | **approvata** dall'owner il 2026-11-01 («Si approvo») | Carlo (coordinatore) |

Nessun codice nuovo ancora. Oggi il prodotto ha un backup manuale cifrato `.rzb` (`src/Ryzhuk.Assistant.Core/Backup/`:
intestazione fissa di 52 byte più zip sigillato a blocchi, API di backup online di SQLite, manifest SHA-256, chiave da passphrase,
verifica e ripristino in una cartella di appoggio), la modalità sicura (`Recovery/`, motivi `ForcedByOwner`, `RepeatedCrash`,
`InvalidConfig`), `Snapshots/` e `Retention/`. `BackupContentPolicy` esclude le chiavi API, cifrate con DPAPI e quindi legate a
questo PC. Non ci sono backup automatici, copie fuori dal PC, prove di ripristino, rotazione delle chiavi né trasloco.

Ricerca: `docs/research/reports/Continuità del corpo di Carlo.md` (note in
`docs/research/research_notes/Continuità del corpo di Carlo/`). È materiale di progetto, non prova di implementazione.

Rapporti con altri documenti:
- **Verifica dell'owner e caveau** (`2026-11-01-verifica-owner-design.md`, ramo `task/CASA-SPEC1`): questa spec usa le sue prove
  d'identità, il caveau e il recupero 2 su 3. Emenda §8.2 (custodia delle quote) e precisa §10 (l'attesa di 24 ore vale solo per
  il caveau). Nota datata aggiunta in quella spec.
- **Porta del cervello** (`2026-11-01-porta-cervello-design.md`): D3 e PC-S2 restano; il backup cifrato fuori dal PC non è un
  «dato del caveau in chiaro fuori dal PC». Nota datata aggiunta in quella spec.
- **Mente di Carlo** (`2026-11-01-mente-carlo-design.md`): gli adattatori di MC-15…MC-17 sono oggetti immutabili di questa spec.

## 1. Decisioni dell'owner (2026-11-01)

| ID | Domanda | Risposta |
|---|---|---|
| C1 | Che cosa deve sopravvivere | **A:** tutto (memoria, regole, compiti, strumenti, identità, adattatori); ripartenza entro poche ore; i pesi dei modelli si riscaricano. |
| C2 | Dove stanno le copie | **A:** 3 copie: PC, disco esterno, cloud cifrato dal lato client. Il caveau non esce mai in chiaro dal PC ed è cifrato due volte. |
| C3 | Chiavi | **A:** buste di chiavi con TPM+Hello, kit di carta, telefono, più Shamir 2 su 3 con attesa e avviso all'owner; ogni recupero ruota le chiavi. |
| C4 | Frequenza | **A:** incrementale ogni ora su PC e cloud; 2 dischi USB a rotazione con promemoria settimanale; prova di ripristino completa ogni mese; RTO 4 ore. |
| C5 | Furto del PC | **A:** bottone «PC perso» sul telefono con prova d'identità; Carlo revoca il PC, ruota tutti i token, alza il contatore di epoca, marca i backup successivi all'ultimo momento fidato. |
| C6 | Trasloco | **A:** ripristino sul PC nuovo, 48 ore in ombra, conferma dell'owner, epoca alzata e token ruotati, PC vecchio in sola lettura per 30 giorni, poi cancellazione sicura con prova. |
| C7 | Motore | **A:** kopia da subito (versione bloccata, comandato in JSON) sopra le istantanee `.rzb` v2, più `ContinuityService` e chiave principale portabile in buste. |
| C8 | Pesi dei modelli | **A:** i modelli base con un adattatore attivo restano sul disco di casa, cifrati, mai nel cloud; gli altri si riscaricano da `models.lock` con controllo dell'hash. |
| C9 | Ripartenza | **A:** il corpo riparte subito in `restored_unverified`; l'attesa di 24 ore vale solo per aprire il caveau. |
| C10 | Chiavi API | **A:** passano nel compartimento Segreti del caveau; dopo furto o trasloco Carlo ricorda di ruotarle presso ogni fornitore. |
| C11 | Ransomware | **A:** Object Lock *compliance* 30 giorni su B2; il PC può solo aggiungere; potatura solo con la credenziale dell'owner fuori dal PC; USB scollegati; kit di carta in due posti, uno fuori casa. |
| C12 | Custodia delle quote | **A:** telefono (StrongBox, impronta), kit di carta a casa, kit di carta fuori casa; le quote USB diventano opzionali. |
| S3 | Casa distrutta | **A:** i modelli base con un adattatore vanno anche su uno dei due USB a rotazione, quello che sta fuori casa a settimane alterne. Mai nel cloud. |

Le sezioni 2-6 sono state approvate in chat una per una («A»).

**Approccio scelto.** Un motore di backup maturo e verificato (kopia: AES-256-GCM, deduplica a blocchi, compressione zstd,
correzione d'errore Reed-Solomon, Object Lock S3) comandato da un servizio .NET deterministico, invece di un motore scritto da
zero. Le istantanee coerenti restano nostre (`.rzb` v2), perché solo il prodotto sa fotografare SQLite a caldo nel modo giusto.

**Fuori perimetro della fase 1:** replica continua del WAL (Litestream), Carlo di riserva acceso, secondo PC di casa, cifratura
post-quantistica, slot Secure Enclave del Mac (§7).

## 2. Requisiti di sicurezza

| ID | Requisito | Prova |
|---|---|---|
| CC-S1 | Nessun byte del corpo esce dal PC senza la cifratura di kopia; nessun valore del caveau esce senza la doppia cifratura (caveau + corpo). | Test sui depositi: ogni oggetto scritto su USB e cloud finto è indistinguibile da casuale e non contiene stringhe note del corpo né del caveau. |
| CC-S2 | La credenziale cloud del PC può solo aggiungere: niente cancellazione, sovrascrittura, cambio delle regole di blocco. | Test contro un server S3 finto con policy di sola aggiunta: delete, overwrite e put-retention della credenziale del PC sono rifiutati. |
| CC-S3 | Il binario kopia usato è solo quello bloccato: versione e SHA-256 controllati a ogni avvio. | Binario con un byte cambiato: il backup non parte, avviso, voce d'audit. |
| CC-S4 | Un'istantanea che fallisce `integrity_check` o l'hash del manifest non entra in nessun deposito. | Database corrotto apposta e processo ucciso a metà: nessun deposito riceve l'istantanea; l'ultima sana resta il punto di ripristino. |
| CC-S5 | Un solo Carlo vivo: un'istanza con epoca più vecchia di quella attuale passa in sola lettura entro 5 minuti. | Due istanze in cartelle temporanee, epoca alzata su una: l'altra rifiuta ogni azione con effetti esterni entro 5 minuti. |
| CC-S6 | Una sola quota Shamir non recupera niente; due quote recuperano solo dopo l'attesa di 24 ore con avviso, annullabile con una prova L2. | Orologio di test: 1 quota fallisce; 2 quote non aprono a 23 h 59 min, aprono a 24 h; un annullamento L2 a metà blocca il recupero. |
| CC-S7 | Ogni recupero e ogni «PC perso» ruota la chiave del corpo, gli slot e i token del prodotto; le chiavi vecchie non aprono le istantanee nuove. | Dopo un recupero, lo slot vecchio non apre un'istantanea scritta dopo la rotazione. |
| CC-S8 | Nessuna prova, ripristino o esercitazione tocca la cartella dati reale. | Le prove leggono `RYZHUK_ASSISTANT_DATA`, porta e cartella missioni dalla sandbox; un test di guardia rifiuta l'avvio se la sandbox coincide con `%LOCALAPPDATA%\RyzhukAssistant`. |
| CC-S9 | Ogni backup, prova, ripristino, cambio di epoca, rotazione e cancellazione è nell'audit a catena di hash; il pannello mostra solo misure. | Test: ogni operazione scrive una voce; il pannello senza prova riuscita negli ultimi 35 giorni mostra «non verificato», mai «ok». |

## 3. I pezzi

| ID | Pezzo | Responsabilità |
|---|---|---|
| CC-01 | `ContinuityService` | Servizio ospitato nel host .NET: orari, tentativi, avvisi, stato per il pannello, comandi «PC perso» e trasloco. Unico punto che lancia kopia. |
| CC-02 | `SnapshotComposer` | Istantanea coerente `.rzb` v2: SQLite con l'API di backup online (mai copia del WAL vivo), poi `PRAGMA integrity_check`, file del corpo, manifest SHA-256. Scrive in una cartella di lavoro, mai nei depositi. |
| CC-03 | `KopiaEngine` | Avvolge kopia: binario bloccato (CC-S3), uscita `--json`, tre depositi (PC, USB a rotazione, B2 con Object Lock), credenziale del PC di sola aggiunta (CC-S2). |
| CC-04 | `KeyEnvelope` | Chiave del corpo separata dalla chiave del caveau. È avvolta in slot: TPM+Hello, codice di carta (Argon2id, almeno 128 bit), telefono (StrongBox), Shamir 2 su 3 (SLIP-39). Elenco degli slot firmato; rotazione a ogni recupero (CC-S7). |
| CC-05 | `ModelsLock` | File `models.lock`: per ogni modello nome, fornitore, versione, SHA-256, dimensione e se ha un adattatore attivo. Guida il riscaricamento e decide dove stanno i pesi (§4.3). |
| CC-06 | `RestoreDrill` | Prove di ripristino in sandbox: settimanale (10% casuale) e mensile (completa, con avvio del corpo e misura dell'RTO). |
| CC-07 | `EpochFence` | Contatore di epoca firmato. Controllato all'avvio e ogni 5 minuti (CC-S5). Lo alzano «PC perso» e il passaggio al PC nuovo. |
| CC-08 | `MigrationShadow` | Trasloco: 48 ore in ombra, conferma, cambio di epoca, 30 giorni in sola lettura, cancellazione sicura con prova. |
| CC-09 | Lente «Continuità» | Nel pannello `/assistant`: RPO e RTO misurati, ultima istantanea, ultima prova, dischi da ruotare, salute NVMe, copie in attesa di potatura. |

`BackupService` resta per il backup manuale e diventa il produttore del formato `.rzb` v2 che usa `SnapshotComposer`; i backup v1
restano leggibili.

## 4. I dati

### 4.1 Due flussi
- **Pacchetto vivo.** Database, configurazione, regole, compiti, strumenti, identità e indici: un'istantanea `.rzb` v2 ogni ora,
  deduplicata da kopia.
- **Oggetti immutabili.** Giorni d'archivio sigillati e adattatori: salvati una sola volta, indirizzati dal loro SHA-256, mai
  riscritti. Un oggetto con lo stesso hash non si carica di nuovo.

### 4.2 Depositi
| Deposito | Contenuto | Frequenza | Protezione |
|---|---|---|---|
| PC | pacchetto vivo + oggetti immutabili | ogni ora | cifratura kopia; nomi e dimensioni offuscati |
| B2 (cloud) | pacchetto vivo + oggetti immutabili | ogni ora | cifratura kopia; Object Lock *compliance* 30 giorni; credenziale di sola aggiunta |
| USB 1 e USB 2, a rotazione | tutto, più i modelli base con un adattatore | ogni settimana, quando l'owner attacca il disco di turno | cifratura kopia; scollegati fuori dal backup; uno dei due sta fuori casa a settimane alterne |

### 4.3 Pesi dei modelli
- I modelli base con un adattatore attivo stanno sul disco di casa, cifrati, e sui due USB a rotazione. Mai nel cloud (C8, S3).
- Gli altri modelli non si salvano: dopo un disastro si riscaricano secondo `models.lock` e si controlla l'hash. Un hash diverso
  blocca quel modello e lo segnala, invece di usarne una versione diversa.

### 4.4 Chiavi API e credenziali
- Le chiavi API (Anthropic, OpenAI, Google) e le credenziali dei depositi passano nel compartimento Segreti del caveau (C10).
  `BackupContentPolicy` smette di escluderle: entrano nel backup solo dentro il caveau, quindi cifrate due volte.
- La credenziale di potatura dell'owner non sta mai sul PC.

## 5. Il giro normale

1. **Ogni ora.** `SnapshotComposer` prepara l'istantanea e la controlla (CC-S4). `KopiaEngine` la carica in modo incrementale sul
   PC e su B2. Solo dopo il successo su entrambi si aggiorna il punto di ripristino.
2. **Errori.** 3 tentativi con attesa crescente. Al terzo fallimento: avviso su Telegram e nel pannello. Se l'ultimo backup
   riuscito ha più di 90 minuti, l'avviso diventa rosso.
3. **Ogni settimana.** Promemoria per il disco USB di turno. Quando l'owner lo attacca: sincronizzazione e verifica, poi «staccalo».
   Se resta attaccato più di 2 ore, Carlo insiste.
4. **Prova settimanale.** Ripristino del 10% dei dati, scelto a caso, in una sandbox (dati, porta e cartella missioni
   temporanee); confronto degli hash; cancellazione della sandbox.
5. **Prova mensile.** Ripristino completo in sandbox, avvio del corpo in `restored_unverified`, una serie di domande di controllo,
   misura dell'RTO reale. RTO sopra 4 ore: avviso rosso.
6. **Ogni giorno.** Salute dei dischi NVMe: avviso oltre l'80% di usura (*Percentage Used*); proposta immediata di trasloco con
   *Critical Warning* o riserva sotto la soglia.
7. **Potatura.** Carlo prepara la lista delle copie che si potrebbero cancellare; l'owner conferma con la sua credenziale fuori dal
   PC. Carlo non esegue mai un `forget` automatico. Le copie ancora bloccate restano per i 30 giorni di Object Lock.

## 6. I disastri

### 6.1 «PC perso»
1. Bottone sul telefono, con la prova d'identità della spec di verifica.
2. Dal telefono o dal cloud: epoca alzata, credenziale del PC revocata, token Telegram, GitHub e API ruotati, backup successivi
   all'ultimo momento fidato marcati come «sospetti» (non cancellati).
3. Se il PC rubato si riaccende, vede un'epoca più alta e si blocca in sola lettura (CC-S5).

### 6.2 Ripristino su un PC nuovo
1. Installazione, poi «Ripristina» al primo avvio.
2. Apertura della chiave del corpo con telefono + kit di carta, oppure con il codice di carta, oppure con 2 quote Shamir su 3.
3. Carlo prende da kopia l'ultima istantanea sana, crea un punto di ripristino (se qualcosa va storto torna indietro da solo),
   riscarica i modelli secondo `models.lock` e controlla gli hash.
4. Il corpo riparte subito in `restored_unverified` (nuovo `RecoveryReason`): legge e risponde, nessuna azione rischiosa fino
   alla conferma dell'owner.
5. Il caveau si apre dopo 24 ore, con avviso all'owner (C9).
6. Se un'istantanea non si ripristina, Carlo prova quella precedente, risalendo fino a 30 giorni; il registro dice cosa ha
   saltato e perché.

### 6.3 Trasloco programmato
1. Ripristino sul PC nuovo (§6.2).
2. 48 ore in ombra: il PC nuovo riceve le stesse richieste ma non agisce; Carlo confronta le risposte.
3. Passaggio solo alla conferma dell'owner: epoca alzata, token ruotati.
4. PC vecchio in sola lettura per 30 giorni, poi cancellazione sicura (crypto-erase o sanitize dell'SSD) con la prova nell'audit.

### 6.4 Casa distrutta
Restano B2, il kit di carta fuori casa e il telefono: 2 quote su 3. Gli adattatori sono nel deposito immutabile del cloud; i
modelli base con un adattatore sono sul disco USB fuori casa.

## 7. Fasi

**Fase 1, in ordine:**

| Task | Contenuto | Requisiti |
|---|---|---|
| CONT1 | `SnapshotComposer`, formato `.rzb` v2 con i due flussi e il manifest | CC-02, CC-S4 |
| CONT2 | `KopiaEngine`: binario bloccato, 3 depositi, Object Lock, credenziale di sola aggiunta | CC-03, CC-S1, CC-S2, CC-S3 |
| CONT3 | `KeyEnvelope`: chiave del corpo, slot, elenco firmato, rotazione | CC-04, CC-S6, CC-S7 |
| CONT4 | `ContinuityService`: orari, tentativi, USB a rotazione, NVMe, proposta di potatura | CC-01, §5 |
| CONT5 | `RestoreDrill`: prove settimanale e mensile in sandbox | CC-06, CC-S8 |
| CONT6 | Ripristino al primo avvio, punto di ripristino, `restored_unverified`, `ModelsLock` | CC-05, §6.2 |
| CONT7 | `EpochFence` e «PC perso» | CC-07, CC-S5, §6.1 |
| CONT8 | `MigrationShadow`: ombra, sola lettura, cancellazione con prova | CC-08, §6.3 |
| CONT9 | Chiavi API nel caveau; lente «Continuità» | §4.4, CC-09, CC-S9 |

CONT3 dipende dal caveau della spec di verifica (TPM+Hello, Shamir). Le task che toccano chiavi, credenziali, processi esterni e
audit passano dal revisore di sicurezza.

**Fase 2:** telefono come autorità dell'epoca; Carlo di riserva in sola lettura; slot Secure Enclave per il Mac
(`age-plugin-se`); cifratura ibrida post-quantistica delle buste.

**Fase 3:** secondo PC di casa; replica continua con Litestream; prova di trasloco ogni anno.

## 8. Prove obbligatorie

- Processo ucciso a metà istantanea: nessuna istantanea rotta nei depositi (CC-S4).
- Istantanea corrotta: scartata, avviso (CC-S4).
- Hash di kopia sbagliato: il backup non parte (CC-S3).
- La credenziale del PC prova a cancellare: rifiutato (CC-S2).
- Epoca vecchia: sola lettura entro 5 minuti (CC-S5).
- Una sola quota Shamir: il recupero fallisce; annullamento durante le 24 ore (CC-S6).
- Prove di ripristino sempre in cartelle temporanee, mai sui dati reali (CC-S8).
- Le classi di test con kopia reale, processi o host sono marcate `Slow`.

## 9. Punti aperti

| ID | Punto | Chi decide |
|---|---|---|
| CP1 | Account B2 (o alternativa Hetzner/R2) e carta: costo stimato sotto 1 USD al mese per 20-50 GB | owner, al piano |
| CP2 | Acquisto dei due dischi USB | owner, al piano |
| CP3 | Dove sta il kit di carta fuori casa | owner, fuori dal prodotto (mai registrato in chiaro) |
| CP4 | Versione di kopia da bloccare e verifica della licenza | Carlo + revisore, al piano |

## 10. Approvazione

Dopo l'approvazione di questo testo:
- la riga di stato diventa «approvata»;
- in `docs/ROADMAP.json` entrano CONT1…CONT9 come proposte;
- il piano della fase 1 lo scrive Carlo e lo approva con il revisore.

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-01 | Carlo (coordinatore) | Prima stesura dalla sessione con l'owner: decisioni C1-C12 e S3, sezioni 1-5 approvate in chat, ricerca in `docs/research/reports/Continuità del corpo di Carlo.md`. Note datate nella spec della porta del cervello e nella spec di verifica. Testo in attesa di approvazione. Stato: proposed. |
| 2026-11-01 | Carlo (coordinatore) | Testo approvato dall'owner («Si approvo»). Prossimi passi: CONT1…CONT9 in `docs/ROADMAP.json` come proposte, poi il piano della fase 1 (Carlo + revisore). |
