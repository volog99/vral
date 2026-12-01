# AUDITANCHOR2 — un testimone del registro delle azioni che lo stesso utente non può riscrivere

| Data | Stato | Origine | Si appoggia a |
|---|---|---|---|
| 2026-11-27 | approvata dal proprietario il 2026-11-27 (D1, D2, D4, D6; D3, D5, D7 del coordinatore, DEC-050) | AUDITANCHOR2S (BATCH1127, DEC-050), seguito di AUDITANCHOR1 | DEC-039 (catena del Broker), DEC-046/047/048 (motore di fiducia, frase di costrizione), DEC-049 (riuso), TRUST7 MEDIUM, `docs/process/RECURRING-FINDINGS.md:303` (ancora co-locata) |

Riuso: `docs/process/riuso/AUDITANCHOR2S.md`. Servono le revisioni di `revisore-sicurezza` su ogni fetta (colonna «Rev.»).

## 1. Obiettivo

AUDITANCHOR1 ancora la coda del registro (seq + mac) in una riga di `trust.db`, che avanza soltanto. `trust.db`
però sta nella stessa cartella dati e appartiene allo stesso utente del registro. Un attaccante con i permessi
dell'utente può quindi:

- cancellare il registro **e** la riga;
- abbassare la riga;
- rimettere un checkpoint firmato più vecchio (`audit-tail.checkpoint`).

Nessuno di questi casi viene scoperto. Il rischio TRUST7 MEDIUM resta solo ristretto: il controllo della frase di
costrizione e il ripristino dell'allarme rosso si fidano del registro.

AUDITANCHOR2 aggiunge un **testimone**: uno stato che tiene «fin dove è arrivato il registro» e la sua impronta, fuori
dalla portata dell'utente. Il testimone:

- accetta solo checkpoint che **continuano** quello precedente;
- restituisce una contro-firma (cosignature);
- se irraggiungibile, non blocca mai la scrittura del registro: il ritardo diventa visibile.

**Premessa**: il proprietario usa un account **standard**. Con un account amministratore a token diviso, UAC non è un
confine di sicurezza: un processo dello stesso utente può ottenere l'integrità alta e quindi modificare lo stato del
testimone, fermarlo o reiscriversi. In quel caso il testimone locale non copre l'attaccante dello stesso utente, e lo
stato lo dice (§5.3, Visibilità).

Fuori obiettivo: un amministratore locale o codice SYSTEM (senza telefono, D2, nessun testimone li copre); la
riservatezza del registro; la firma del contenuto lato testimone (vede solo impronte).

## 2. Cosa esiste oggi

| Pezzo | Dove | Stato |
|---|---|---|
| Registro HMAC a catena (prev/mac), un solo scrittore | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-22`, HMAC a `:535` | attivo; chiave `audit.key` in `LocalSecretBox` (DPAPI utente su Windows, 0600 altrove), quindi leggibile dallo stesso utente |
| Ricevute Ed25519 per riga (v2) | `AuditLedger.cs:136`, `:539` (`SignatureAlgorithm.Ed25519`, NSec), verifica con sola chiave pubblica `:441-447` | attivo; la chiave privata sta nella cartella dati |
| Checkpoint di coda firmato `seq mac sig`, sostituzione atomica | `AuditLedger.cs:853-882`; avanza solo da stato fidato `:782-800`; percorso `AssistantDataPaths.cs:116` | attivo; **sostituibile con un checkpoint vecchio valido** (replay) |
| Marcatore in catena `PinsCreatedAction` | `AuditLedger.cs:393-397` | attivo |
| Ancora in `trust.db` (AUDITANCHOR1) | commit «AUDITANCHOR1: audit ledger anchored in trust.db» | **non ancora nel ramo base** al momento della stesura: il progetto qui segue il testo della task (riga seq+mac, solo in avanti, limite documentato). I dettagli dello schema vanno ricontrollati a W3 |
| Replica remota | `AuditReplicationService.cs:9-20` (eventi del bus verso `POST /audit` di Ryzhuk OS), coda `AuditReplicaStore.cs:39-57` in `assistant.db`; sempre registrata `DependencyInjection.cs:265` | **non è un testimone**: replica eventi del bus, non le righe del registro né la coda; Ryzhuk OS di default è `127.0.0.1:8801` (`RyzhukOsAdapterClient.cs:94`), cioè la stessa macchina; nessuna verifica di consistenza |
| Broker privilegiato | `src/Ryzhuk.PrivilegedBroker/Program.cs:1-12` (servizio Windows LocalSystem), pipe con ACL «SID del proprietario + LocalSystem» `PipeServer.cs:10-13`, controllo del client locale `ClientProcess.cs:22-44`, registro operazioni vuoto fino a B3 `BrokerDispatcher.cs:20-33`, `IAuditSink.cs` | codice presente; percorso d'installazione non trovato |
| Chi si fida del registro | `DuressPhraseMatcher.cs:26-40,168-175,344,372-376` (rilegge `trust.duress.phrase_set/replaced`); ripristino dell'allarme rosso `TrustEngine.Alarms.cs:215-231`; allarme rosso `TrustAlarms.cs:5-16`, `RuleChangeService.cs:340-346`; spiegazioni `ExplanationService.cs:114` | attivo |
| TPM | solo commenti (`RuleSetSigner.cs:159`) e piano VAULT3 (`docs/superpowers/plans/2026-11-01-verifica-owner-p4-caveau.md:12-25`) | non implementato |
| App Android | `android/localpersonalai` | esiste; nessun ruolo di testimone |

## 3. Riuso

Dettaglio, licenze e decisione: `docs/process/riuso/AUDITANCHOR2S.md`. In sintesi:

- **Ed25519** già nel progetto (NSec.Cryptography 26.4.0, MIT). Nessuna dipendenza nuova: .NET 10 non ha Ed25519 nativo.
- **Formati C2SP** (`signed-note`, `tlog-checkpoint`, `tlog-cosignature`, `tlog-witness`, CC-BY-4.0): da seguire come
  specifica.
- **Codice Go di riferimento**, solo per una porta adattata in C#: litewitness in torchwood (BSD-3-Clause) e
  `golang.org/x/mod/sumdb/note` (BSD-3-Clause).
- **Del progetto**: l'ACL della pipe e il controllo del client del Broker (`PipeServer.cs`, `ClientProcess.cs`), da
  estrarre in un pezzo condiviso, e `CheckpointMayAdvance` come modello di «avanza solo da stato fidato».

## 4. Opzioni valutate

| # | Opzione | Minaccia coperta | Costo | Windows / Linux | Modi di guasto |
|---|---|---|---|---|---|
| O1 | **Contatore monotono TPM 2.0** (NV counter) legato al checkpoint | rollback e replay (contatore > seq del checkpoint); cancellazione totale (contatore > 0 senza registro) | medio: TSS.Net (MIT) **dipendenza nuova**; definire un indice NV richiede l'autorità owner, quindi l'amministratore (Windows: allow-list TBS fissa dal 1809) [I] | Windows sì con setup admin; Linux `/dev/tpmrm0` di solito solo gruppo `tss` | usura NV (un incremento per checkpoint, non per riga); lo stesso utente può **incrementare** il contatore e generare falsi allarmi; reset del TPM = perdita; tiene un numero, non l'impronta, quindi non vede un fork alla stessa lunghezza |
| O2 | **Servizio testimone locale con un altro account** (account virtuale `NT SERVICE\RyzhukAuditWitness`; Linux: utente di sistema o `DynamicUser=`) dietro pipe/socket con ACL; stato in file che l'utente non può scrivere | cancellazione, troncamento, rollback, replay e fork da parte dello stesso utente; con la cosignature anche il replay del checkpoint vecchio | medio: un piccolo servizio, installazione admin **una volta**; nessuna dipendenza nuova | Windows sì (stesso modello del Broker); Linux con systemd (fase 2) | un amministratore lo sconfigge; servizio fermo o disinstallato = registro scritto ma non testimoniato (visibile); stato perso = nuova iscrizione con prova del proprietario |
| O3 | **Testimone remoto** sul telefono (app Android) o su un'altra macchina, stesso protocollo | come O2 **più** un amministratore locale e la perdita del disco | alto: codice Android, abbinamento, rete; rilevamento ritardato quando è fuori linea | indipendente dal sistema del PC | fuori linea = finestra non testimoniata; perdita della chiave del telefono; serve una regola k-su-n |
| O4 | Rete pubblica di testimoni C2SP | fork / vista divisa con operatori indipendenti | poco codice, ma richiede approvazione umana, un'origine pubblica; elenco di produzione non ancora aperto | entrambi | **scartata**: registro privato, esporrebbe metadati |
| O5 | MAC forward-secure (Schneier–Kelsey, Bellare–Yee, FssAgg) | righe passate dopo il furto della chiave | basso | entrambi | **non è un testimone**: non vede cancellazione, troncamento, rollback. Utile più tardi, complementare |
| O6 | DPAPI / DPAPI-NG sull'ancora | altri utenti, disco rubato | banale | solo Windows | **nessuna** protezione contro lo stesso utente: il confine di DPAPI è l'utente, non il processo |
| — | Riuso della replica esistente verso Ryzhuk OS | — | — | — | non basta: stessa macchina, eventi e non righe, nessuna consistenza. Resta com'è |

**Raccomandazione e decisione del proprietario (D1, D2):**

1. **Un solo protocollo di testimonianza**, ricalcato su C2SP tlog-witness, con il testimone **dentro il Broker**
   esistente (LocalSystem). La spec proponeva un servizio separato con account virtuale; il proprietario ha scelto il
   Broker (D1). La superficie aggiunta nel processo più privilegiato resta minima: due verbi stretti (§5.4, §5.6).
2. Nessun testimone sul telefono (D2): l'amministratore locale resta fuori copertura, dichiarato.
3. AUDITANCHOR1 resta come primo strato (vede le cancellazioni parziali e funziona senza testimone).
4. O1 (TPM) non ora: dipendenza nuova, setup admin, nessuna impronta; da riconsiderare con VAULT3.

## 5. Progetto

### 5.1 Testa della catena e checkpoint

Il testimone non ha la chiave HMAC, quindi non può ricalcolare i mac. Il checkpoint porta perciò una **testa a
catena di impronte**:

```
head_0 = SHA-256("rz-audit-head-v1")
head_n = SHA-256("rz-audit-head-v1" || head_{n-1} || u64be(seq_n) || mac_n)
```

`mac_n` sono i 32 byte grezzi (decodificati dalla riga; lunghezza diversa = rifiuto).

`mac_n` qui è un dato opaco. Il checkpoint è una nota firmata in formato C2SP `signed-note`, con tre righe:

1. l'origine: `ryzhuk-audit/<id-installazione>`, id casuale creato all'iscrizione;
2. `seq`;
3. `base64(head)`.

La firma è Ed25519 con la chiave delle ricevute. La prova di consistenza da `old` a `new` è la lista dei
`(seq, mac)` tra i due: il testimone ricalcola la testa a partire dalla propria. La lista deve essere contigua:
lunghezza `new-old`, `seq_i == old+i`, ogni mac di 32 byte; altrimenti `bad_proof` senza toccare lo stato.

Una lista lineare basta perché il registro non ruota. Il client invia al massimo **256 righe per richiesta**
(256 × 32 byte = 8 KiB, circa 11 Ki caratteri base64), dentro i limiti del validatore del Broker (`MaxValueChars` 16 Ki,
`MaxTotalArgChars` 64 Ki, `BrokerRequestValidator.cs:47-48`), e spezza l'invio in più richieste in sequenza. I limiti
globali del validatore non si alzano. Un albero di Merkle (porta di `sumdb/tlog`) resta un'opzione solo se la misura lo chiede (D7).

La chiave delle ricevute è leggibile dallo stesso utente. Con essa un attaccante può solo **aggiungere** un seguito
consistente, cioè l'equivalente di scrivere righe vere. Non può cambiare né accorciare il prefisso già testimoniato:
la testa fissa i mac, e i mac fissano il contenuto (HMAC).

### 5.2 Testimone (logica pura, condivisa)

`AuditWitnessCore` implementa `add-checkpoint` con la semantica di C2SP tlog-witness.

**Lo stato è indicizzato dal SID Windows del client della pipe**, non da un'origine mandata dal client: un'origine
attiva per SID. Il client non può scegliere né creare un'origine. L'origine e la chiave pubblica delle ricevute si
scrivono **solo** con lo script di iscrizione elevato (§5.4); sulla pipe non esiste un'operazione di iscrizione.

Passi, nell'ordine:

1. trova lo stato del SID chiamante (nessuno → `not_enrolled`) e verifica la firma della nota con la chiave
   pubblica iscritta (firma errata o origine diversa → `bad_signature`);
2. controlla `old <= new` (`bad_request`) e `old == seq salvato` (altrimenti `conflict` con seq e testa salvati);
3. controlla la contiguità e ricalcola la testa (errore → `bad_proof`). A pari seq la testa deve essere identica:
   altrimenti `fork`. Si salva come prova **solo il primo** fork per origine, più un contatore (niente riempimento
   del disco);
4. scrive in modo atomico (confronta-e-sostituisci) **prima** di rispondere;
5. restituisce una cosignature Ed25519 con marca temporale (`cosignature/v1`, `time`, origine, seq, testa) firmata
   con la **chiave del testimone**, che vive solo nello stato del testimone.

Il testimone non accetta mai un seq più basso. Offre anche `status()`, senza argomenti: per il SID chiamante
restituisce origine, ultimo seq, testa, cosignature, **l'ora dell'ultimo checkpoint accettato secondo l'orologio del
testimone** e i contatori di conflitti, fork e controlli di integrità falliti.

### 5.3 Lato assistente

- **`IAuditWitness`** con un'implementazione: `BrokerAuditWitness`, che chiama i due verbi del Broker. Senza
  iscrizione = stato «nessun testimone», l'attuale.
- **`AuditWitnessPublisher`** (servizio in background) manda un checkpoint:
  - ogni 30 s se ci sono righe nuove (D3);
  - **subito** dopo le azioni di sicurezza (`trust.*`, `audit.*`, emergenza).

  Non è mai sul percorso di `AuditLedger.Write`: se il testimone non risponde, la riga è già scritta.
  - **Gira solo nel processo del servizio** dell'assistente, mai nel tray (che scrive anche lui il registro,
    `AuditLedger.cs:780`): un solo publisher. Test di wiring tramite la vera registrazione host.
  - Un `conflict` la cui testa salvata coincide con la testa locale a quel seq è innocuo: si riparte da lì e si
    rimanda. Allarme solo se il seq del testimone supera la coda locale o se la testa è diversa.
- **Ultima cosignature** salvata accanto all'ancora AUDITANCHOR1 in `trust.db`: solo una copia di comodo per lo stato
  e le spiegazioni. Non decide mai niente; la verità è lo `status` del testimone.
- **Il testimone è attivo?** Lo dicono il Service Control Manager (servizio `RyzhukPrivilegedBroker` presente) e il
  marcatore HKLM d'iscrizione del SID (§5.4), mai la cartella dati. Con il marcatore, la verifica interroga sempre il
  Broker.
  - Solo `ERROR_SERVICE_DOES_NOT_EXIST` significa «non installato». Accesso negato, errori RPC e ogni altro errore
    contano come «installato ma irraggiungibile».
  - Lo stato del SCM non è falsificabile dallo stesso utente: cambiare i servizi richiede l'amministratore, e la
    manomissione dentro il processo è già fuori obiettivo.
- **Verifica** (`Verify` / `ReadVerified` e i loro consumatori):
  - chiede `status()` al testimone (connessione + lettura con tetto di circa 2 s);
  - il testimone ha un'origine per questo SID ma il lato locale non ne ha o ne ha un'altra → **registro cancellato**.
    L'origine locale è quella del record verificato `audit.witness.enrolled` nel registro, mai la colonna
    `witness_origin` di `trust.db` (che resta una copia di comodo, W3c). Esito:
    `AuditVerifyResult.Ok=false`, allarme rosso;
  - seq locale < seq testimoniato → **registro accorciato**: stesso esito;
  - testa locale a quel seq ≠ testa testimoniata → **registro riscritto**: stesso esito;
  - testimone installato ma irraggiungibile, occupato, `unavailable` o «non autentico» → `WitnessState` con il
    motivo. **I due consumatori di sicurezza** (controllo della frase di costrizione,
    `DuressPhraseMatcher.cs:344`, e ripristino dell'allarme rosso, `TrustEngine.Alarms.cs:215-231`) **chiudono
    subito** (fail-closed, stesso percorso di oggi per l'ancora mancante): nessun periodo di grazia, perché un
    processo dell'utente può tenere occupata la pipe. Le soglie di 15 min / 24 h (D4) valgono solo per Salute e
    avvisi, e l'età si prende **solo** dall'orologio del testimone, mai da `trust.db`;
  - **all'avvio dell'assistente**, solo mentre il SCM dice `START_PENDING`, si attende fino a 60 s. Lo stato del SCM
    non è falsificabile dall'utente, quindi non è un periodo di grazia. Se il servizio è `RUNNING` ma muto, o in
    qualunque altro stato, si chiude subito. Senza questa attesa, ogni avvio prima del testimone scriverebbe
    l'allarme rosso persistente `audit_unverified` (`TrustEngine.Alarms.cs:182-190`), che si chiude solo con la
    doppia prova (`:146-147`);
  - **costo accettato**: un processo dello stesso utente che occupa il tetto di connessioni causa l'allarme rosso.
    È un disservizio, non un buco: quello stesso utente può già scrivere la riga d'allarme. Sul lato della frase di
    costrizione l'effetto è limitato: la catena si legge solo quando manca la riga della frase
    (`DuressPhraseMatcher.cs:304-358`), e l'esito è l'avviso che esiste già;
  - **corse all'avvio del sistema**: `RUNNING` significa che la pipe è già in ascolto (il servizio segnala `RUNNING`
    solo dopo aver aperto la prima istanza, W5p). Un «pipe non trovata» si riprova dentro i 2 s. Si attende anche
    mentre il servizio è `STOPPED` con avvio automatico e il SCM non lo ha ancora avviato: l'attesa dura al massimo
    60 s dall'avvio del sistema, misurati con `GetTickCount64`, che l'utente non può falsificare;
  - Broker non installato o nessun marcatore d'iscrizione per il SID → comportamento di oggi (opt-in).
- **Adozione di un'iscrizione** (prima iscrizione o reiscrizione). Lo script elevato gira fuori dall'host, quindi
  l'host scopre l'iscrizione solo da `status()`. Si adotta (scrivendo `audit.witness.enrolled`, poi inviando
  `old = seq ereditato` con la catena da lì) **solo** se tutte e quattro le condizioni valgono:
  1. l'origine attiva del testimone non ha mai accettato un checkpoint (nessuna cosignature con quell'origine);
  2. la catena locale si verifica;
  3. l'origine del testimone è diversa da quella dell'ultimo record `audit.witness.enrolled`, oppure quel record non
     esiste;
  4. la catena locale, al **seq ereditato** che `status()` riporta, ha esattamente la **testa ereditata**. Alla prima
     iscrizione: seq 0 e `head_0`.

  - Una reiscrizione normale **eredita** (seq, testa) dallo stato archiviato (§5.4). Il testimone stesso accetta
    come primo checkpoint della nuova origine solo `old = seq ereditato` con una prova consistente con la testa
    ereditata.
  - Una catena accorciata o riscritta prima della reiscrizione non passa né dal testimone né dall'adozione: allarme,
    mai adozione. Questo vale anche se l'attaccante ha la chiave HMAC e quella delle ricevute e falsifica un record
    `audit.witness.enrolled`.
  - Con un checkpoint già accettato sotto l'origine attiva e nessun record che la copra, il registro risulta
    «cancellato» (allarme). Lo stesso se un checkpoint estraneo arriva prima dell'adozione: è comunque consistente
    con la testa ereditata, quindi non nasconde righe già testimoniate.
  - L'host legge `status()` all'avvio e a ogni giro del publisher (30 s): la fiducia al primo uso comincia
    all'adozione, non all'iscrizione.
  - Altri lettori del registro verificato, come `ExplanationService.cs:114`, mostrano solo lo stato del testimone.
- **Identità del testimone**: non è una chiave salvata nella cartella dati, perché l'utente potrebbe sostituirla e
  puntare a un falso testimone. **Un solo controllo, senza ripieghi**: prima di mandare un byte, il client applica
  il controllo già esistente del server del Broker (`BrokerServerPolicy.Decide`, `BrokerServerCheck.cs`): il server
  della pipe deve girare come LocalSystem con un'immagine dentro la cartella d'installazione. Altrimenti «non
  autentico». La decisione è una funzione pura, testata su ogni piattaforma.
- **Visibilità** (regola `RECURRING-FINDINGS.md:311`: ogni flag ha un lettore nella stessa task):
  - controllo nel pannello Salute (AUDITHEALTH1) con rimedio: «testimone fermo da X», «mai iscritto», «conflitto»,
    «fork», «cartella del testimone manomessa». I contatori arrivano da `status()`;
  - campo nello stato;
  - voce «il proprietario è amministratore: il testimone locale non copre l'attaccante dello stesso utente».
    Il rilevamento non usa `IsInRole` / `CheckTokenMembership`: con un token diviso da UAC il gruppo Administrators è
    *deny-only* e quei controlli rispondono «no». Si usa `TokenElevationType` (Limited o Full = account
    amministratore), oppure Administrators presente fra i gruppi del token, contando anche quelli deny-only.
    È una funzione pura sui dati del token (W4);
  - evento d'audit `audit.witness.unreachable` alla transizione, non a ogni tentativo.
  - Il Broker scrive conflitti e fork anche nel registro eventi di Windows, solo per l'amministratore. Lì un utente
    può scrivere voci false, quindi il lettore che decide sono i contatori di `status()`, non il registro eventi.

### 5.4 Il testimone dentro il Broker (D1)

Nessun servizio nuovo: il testimone è una parte del Broker esistente (`src/Ryzhuk.PrivilegedBroker`, servizio
`RyzhukPrivilegedBroker`, LocalSystem, solo Windows; `Program.cs:7-49`).

- **Verbi**: solo `audit.witness.add_checkpoint` e `audit.witness.status`, registrati nel `BrokerOperationRegistry`
  (oggi vuoto, `BrokerDispatcher.cs:20-33`).
  - **Percorso dedicato nel validatore** (W5v, cambio rivisto e testato): firma HMAC + nonce + freschezza come ogni
    richiesta, ma **senza lease** e **non bloccato dallo stop d'emergenza**.
    - Le lease sono approvazioni del proprietario legate agli argomenti esatti (`BrokerRequestValidator.cs:86`,
      `BrokerLeaseStore.cs:37-38`): un checkpoint ogni 30 s non ha una fonte di lease.
    - Lo stop d'emergenza revoca le lease (`BrokerLeaseStore.cs:57`), mentre §5.3 chiede un checkpoint subito dopo
      un'emergenza.
    - L'eccezione vale solo per i due nomi del testimone. È giustificata dallo stato per SID e dall'avanzamento solo in
      avanti: i verbi non hanno alcun effetto fuori dallo stato del testimone.
  - **Prerequisito di distribuzione**: la chiave HMAC arriva solo al Core avviato dal Broker (`KeyHandover.cs:30-51`,
    DEC-039). Un Core avviato in altro modo (per esempio `serve` dal checkout) riceve sempre `bad_signature`; con il
    marcatore, frase di costrizione e ripristino dell'allarme restano chiusi. Lo script d'iscrizione rifiuta di
    iscrivere se il Broker non avvia il Core; Salute mostra «Core non avviato dal Broker: testimone inutilizzabile».
  - Argomenti in `BrokerRequest.Args` di dimensione fissa e limitata: nota, `old`, prova in pezzi da al massimo 256
    righe (§5.1), con un test al limite. Nessun percorso dal client.
  - **Nessun verbo d'iscrizione**: un nome sconosciuto è `unknown_operation` e lo stato non cambia.
  - Nessuna capacità oltre a salvare e restituire l'ancora: i verbi non avviano processi, non toccano file del
    client, non leggono altro.
- **Chi chiama**: la pipe del Broker ammette solo il SID del proprietario configurato e LocalSystem
  (`PipeServer.cs:10-33`). Lo stato del testimone è indicizzato dal SID del client della pipe.
- **stato**: `%ProgramData%\RyzhukPrivilegedBroker\witness\`, con la chiave del testimone (DPAPI *machine* + ACL) e uno
  `state.json` per SID.
  - Proprietario `Administrators`, DACL protetta (niente ereditarietà da ProgramData, dove gli utenti possono creare
    cartelle e CREATOR OWNER ha pieno controllo): solo SYSTEM e Administrators.
  - Lo script **rifiuta** una cartella o un reparse point già esistenti con un altro proprietario; non li riusa mai.
  - All'avvio il Broker controlla proprietario, DACL e assenza di reparse point. Se il controllo fallisce, i soli
    verbi del testimone rispondono `unavailable`, il contatore di integrità sale e il Broker scrive nel registro
    eventi.
- **pipe** (W5p): oggi un'istanza sola senza scadenza (`PipeServer.cs:94`). Diventa più istanze, una richiesta per
  connessione, scadenza di lettura 2 s e tetto di connessioni. Sopra il tetto resta il disservizio accettato in §5.3.
  È un cambio del Broker con test e revisione propri.
- **avvio**: il Broker è `SERVICE_AUTO_START` **non ritardato** (con l'avvio ritardato, circa 120 s, si supererebbe il
  tetto di 60 s di §5.3); segnala `RUNNING` solo con la prima istanza della pipe in ascolto.

**Iscritto o no?** Lo dice il marcatore `HKLM\SOFTWARE\RyzhukPrivilegedBroker\Witness\Enrolled\<SID>`, che lo script
elevato scrive alla prima iscrizione di ogni SID. L'utente lo legge ma non lo crea né lo cancella (ACL predefinita di
HKLM).

- Senza marcatore: comportamento di oggi (opt-in).
- Con marcatore e Broker irraggiungibile, o con stato perso: i consumatori di sicurezza chiudono subito (§5.3).

**Provenienza di installazione e aggiornamento**: quella del Broker. Installare o aggiornare è un momento di fiducia,
dichiarato (§5.6, §9).

- Lo script elevato **non copia mai** file dal checkout o dalla cartella di build dell'utente.
- Lo script clona il repository in `%ProgramFiles%\RyzhukPrivilegedBroker\.build\<casuale>`, creata da lui con un
  descrittore di sicurezza protetto.
  - Mai sotto `%ProgramData%`: lì gli utenti possono creare file nella radice, e MSBuild cerca verso l'alto
    `Directory.Build.targets` e `Directory.Build.rsp`, mentre NuGet unisce `C:\ProgramData\NuGet.Config`. Un file
    piantato lì girerebbe come amministratore.
  - Per la build: `NUGET_PACKAGES` e `--configfile` dentro quella cartella, `-noAutoResponse`, git e dotnet chiamati
    per percorso assoluto, **con la cartella di lavoro impostata su `.build\<casuale>`**. Il comando incollato dal
    proprietario può partire da una cartella dell'utente: lì dotnet cercherebbe `global.json` verso l'alto, e con
    `sdk.paths` caricherebbe un SDK dell'attaccante.
  - Il repository riceve anche un `global.json` e un `Directory.Build.targets` con il solo `<Project />` alla radice
    (W6), così le ricerche verso l'alto si fermano dentro l'albero protetto.
  - Fa il checkout dello sha di commit che il proprietario legge **fuori dalla sessione dell'utente** (per esempio la
    pagina del commit su GitHub da un altro dispositivo) e lo scrive a mano. Poi compila e pubblica in
    `%ProgramFiles%`.
- Testo fisso del comando, l'unico che il pannello può mostrare (il pannello non mostra percorsi):
  `powershell -NoProfile -ExecutionPolicy Bypass -File "$env:ProgramFiles\RyzhukPrivilegedBroker\install-broker.ps1" -Commit <sha>`.
- Alla prima installazione lo script non esiste ancora in `%ProgramFiles%`. Il proprietario, da una console
  amministratore, scarica lo script **di quel solo commit** da GitHub (indirizzo raw con lo sha, HTTPS) in una
  cartella `%ProgramFiles%\RyzhukPrivilegedBroker\` creata dalla console stessa, e lo esegue da lì. Mai dal checkout
  dell'utente.

**Dove stanno binari e script**: in `%ProgramFiles%\RyzhukPrivilegedBroker\`, con DACL protetta (solo Administrators e
SYSTEM in scrittura), pubblicazione self-contained, niente DLL in cartelle scrivibili dall'utente.

- Lo script rifiuta un `ImagePath` in una cartella scrivibile dall'utente.
- Lo script si esegue da quella cartella, mai dal checkout dell'utente: altrimenti lo stesso utente potrebbe piantare
  codice che gira come amministratore quando il proprietario acconsente.

**Iscrizione e reiscrizione**: solo con lo script PowerShell **elevato** (`-EnrollWitness`). Lo script crea la
cartella dello stato e scrive, per il SID del proprietario, l'origine, la chiave pubblica delle ricevute e il
marcatore HKLM.

- Il testimone non crea e non sostituisce mai un'origine dalla pipe.
- Una reiscrizione normale archivia lo stato precedente (non lo cancella) e scrive nel registro eventi. La nuova
  origine **eredita** seq e testa dell'archivio. `status()` riporta l'ultimo archivio (origine, seq, testa) e il
  contatore delle reiscrizioni; il lettore è la condizione 4 dell'adozione (§5.3) e il pannello Salute.
- Solo `-Reset` esplicito riparte da seq 0. Viene registrato nel contatore dei reset di `status()` e resta rosso in
  Salute finché il proprietario non lo conferma con la doppia prova.
- La prova fresca DEC-048 resta un cancello in più sulla rotta dell'host. Da sola non basta, perché l'host è un
  processo dello stesso utente. L'host **mostra** il comando da eseguire come amministratore e non lo lancia: le
  regole del progetto vietano `runas` / `UseShellExecute`.
- L'evento d'audit `audit.witness.enrolled` registra la chiave pubblica del testimone e l'origine.

### 5.5 Migrazione da AUDITANCHOR1

- Nessun cambio al formato del registro: la testa si calcola dalle righe esistenti.
- La riga di `trust.db` resta e continua ad avanzare. Si aggiungono `witness_origin`, `witness_seq` e
  `witness_cosig` (nullable).
- Prima iscrizione = fiducia al primo uso, che comincia **all'adozione dell'host** (§5.3), non all'iscrizione: il
  testimone parte dalla coda **verificata** di quel momento (`old 0` con la lista intera, in più richieste se
  serve). Le righe precedenti all'iscrizione sono testimoniate solo da lì in
  avanti, e lo si dice nello stato.
- Senza iscrizione il comportamento è identico a oggi: il proprietario sceglie quando iscriversi (opt-in).

### 5.6 Minacce dopo AUDITANCHOR2

«Prova tenuta» = il testimone conserva la prova; la vede il primo controllo onesto (tray e servizio girano come lo
stesso utente, quindi un verificatore già manomesso può mentire, ma non può cancellare la prova).

**Cosa il testimone nel Broker protegge e cosa no** (il Broker gira come LocalSystem):

- **Protegge** contro un attaccante con i soli diritti dello **stesso utente standard**: lo stato, la chiave del
  testimone e il servizio sono fuori dalla sua portata, e l'iscrizione richiede l'amministratore.
  - **Condizione**: vale solo finché il registro del Broker **non ha verbi con effetto SYSTEM approvabili con il
    bearer del proprietario**. Oggi è vero, perché il registro è vuoto (`BrokerDispatcher.cs:20-33`).
  - Rischio già accettato: `docs/superpowers/specs/2026-10-27-broker-uia-design.md:84` dice che il bearer del
    proprietario (DPAPI CurrentUser) equivale a una shell SYSTEM, perché con esso si approva una lease
    (`POST /approvals/{id}/approve`).
  - Quando B3/B4 aggiungeranno verbi come `shell.run`, `service.stop` o `task.create`, un processo dello stesso utente
    potrà agire come SYSTEM: riscrivere lo stato del testimone e il marcatore HKLM, o fermare il Broker.
  - Per questo Salute mostra «il Broker ha verbi SYSTEM approvabili con il bearer: il testimone non copre più lo
    stesso utente» appena un verbo del genere è registrato. La decisione D8 (secondo fattore per quelle lease) resta
    al proprietario.
- **Non protegge** contro un amministratore locale o contro codice che gira come SYSTEM: possono fermare il Broker,
  riscrivere lo stato o reiscriversi. Senza il telefono (D2) **nessun** testimone copre questo caso, e lo si dichiara.
- **Non protegge** se il proprietario usa un account amministratore: UAC non è un confine (§1, voce in Salute).
- **Rischio nuovo**: il testimone porta per la prima volta input controllato dall'utente in un processo LocalSystem.
  Oggi il Broker non accetta connessioni (`BrokerWorker.cs:9-10`, B5): il rischio riguarda **tutto il percorso della
  richiesta**, cioè framing, parser JSON, validatore e key handover, non solo i due verbi. Un difetto lì diventerebbe
  un'elevazione da utente a SYSTEM. Mitigazioni:
  - due verbi soli, argomenti di dimensione fissa e limitata, nessun percorso o nome di file dal client;
  - `AuditWitnessCore` è puro (nessun I/O tranne l'archivio del Broker), con test per ogni codice di rifiuto;
  - firma Ed25519 verificata con NSec (libsodium), già nel progetto;
  - revisione di sicurezza per W2, W5 e W5p.
- **Rischio nuovo**: occupare la pipe ferma insieme il testimone e le altre operazioni del Broker. W5p porta più
  istanze e la scadenza di lettura; sopra il tetto resta il disservizio accettato in §5.3.
- La sicurezza dei verbi **non** dipende dalla chiave HMAC delle richieste del Broker (DEC-039): lo stesso utente
  potrebbe leggerla dalla memoria del Core. Decidono lo stato per SID, l'avanzamento solo in avanti e l'iscrizione
  solo elevata.

| Attacco dello stesso utente standard | AUDITANCHOR1 | + testimone nel Broker |
|---|---|---|
| Cancella registro + checkpoint + riga di `trust.db` | non visto | **prova tenuta**: marcatore HKLM del SID presente e origine nel testimone, lato locale assente → registro cancellato |
| Abbassa la riga / rimette un checkpoint vecchio | non visto | **prova tenuta** (seq testimoniato > coda locale) |
| Si reiscrive sulla pipe dopo la cancellazione | — | impossibile: nessun verbo d'iscrizione, iscrizione solo con lo script elevato |
| Tiene occupata la pipe o ferma il Broker | — | più istanze e scadenza di lettura (W5p); se comunque irraggiungibile, frase di costrizione e ripristino dell'allarme chiudono **subito**; fermare il Broker richiede l'amministratore |
| Crea prima la cartella dello stato | — | lo script la rifiuta; il Broker controlla proprietario e DACL all'avvio |
| Tronca le righe non ancora testimoniate (≤ 30 s, o tutto il periodo di indisponibilità) | non visto | non visto (finestra dichiarata) |
| Proprietario con account amministratore (UAC non è un confine) | non visto | **non coperto**, segnalato in Salute |
| Sostituisce il binario del Broker | — | dopo l'installazione impossibile (binari in `%ProgramFiles%` protetto; il client accetta solo LocalSystem con immagine nella cartella d'installazione, `BrokerServerCheck.cs`); installazione e aggiornamento: fiducia in quel momento, dichiarata |
| Si iscrive/reiscrive senza l'amministratore, o fa adottare un'origine dopo una cancellazione | — | impossibile: iscrizione solo elevata; adozione solo di un'origine senza cosignature, al seq e alla testa ereditati |
| Manda input ostile ai verbi del testimone | — | rifiutato dalla validazione degli argomenti prima della logica; difetti qui = elevazione a SYSTEM, quindi revisione di sicurezza obbligatoria (W2, W5) |
| Amministratore locale o codice SYSTEM | non visto | **non visto** |

## 6. Fasi

- **Una sola fase (Windows, PC del proprietario):** W1, W2, W3a, W3b, W3c, W4, poi i prerequisiti del Broker P1-P3,
  poi W5v, W5, W5p, W6a, W6b, W6c. Il telefono è escluso (D2); un servizio Linux non è previsto (il Broker esiste solo
  su Windows).
- **Prerequisiti del Broker** (parti che oggi non esistono; ognuna è una fetta con revisione di sicurezza propria):
  - P1 = B5, il ciclo d'accettazione con il SID del client di ogni connessione (`BrokerWorker.cs:9-10`,
    `PipeServer.cs:120`);
  - P2 = il lettore reale di `IPipePeerIdentity` (B2; oggi solo finti nei test, `BrokerServerCheck.cs:8`);
  - P3 = B7, lo script d'installazione del Broker (`docs/superpowers/plans/2026-10-27-broker-uia.md:100`), allineato
    all'avvio **non ritardato** (il piano dice `delayed-auto`) e alla provenienza di §5.4.
- W1-W4 non dipendono dal Broker: si costruiscono e si verificano su Linux con un testimone finto.

## 7. Fette

Ogni fetta: ≤ 300 righe di diff con i test, test rossi prima. Il comportamento resta invariato finché il proprietario
non si iscrive.

| ID | Fetta | Fatto quando (Given / When / Then) | Test | Rev. |
|---|---|---|---|---|
| W1 | `AuditChainHead` + nota checkpoint (`signed-note`, chiave delle ricevute) in Core | **G** un registro di N righe **W** si calcola la testa e si firma la nota **T** stessa testa a ogni ricalcolo; la nota si verifica con la sola chiave pubblica; cambiare un mac cambia la testa; registro vuoto = `head_0`; mac non di 32 byte = rifiuto | vettori fissi (0, 1, 3 righe) con codifica u64be + 32 byte, round-trip della nota, nota manomessa rifiutata, keyID secondo `signed-note` | revisore-sicurezza |
| W2 | `AuditWitnessCore` (logica pura, stato per SID su interfaccia di archivio) | **G** stato del SID al seq S **W** arriva `old=S` con una prova valida **T** salva prima di rispondere e cosigna. **W** `old≠S` **T** `conflict` con seq e testa. **W** seq minore, prova non contigua o mac corto **T** rifiuto, stato invariato. **W** stesso seq e testa diversa **T** `fork`, salvato solo il primo, contatore +1. **W** SID non iscritto **T** `not_enrolled`. **W** frame di iscrizione **T** sconosciuto, stato invariato | un test per ciascun codice; atomicità (eccezione dell'archivio = stato invariato); prove a pezzi; seq massimo; `status()` restituisce contatori e ora del testimone | revisore-sicurezza |
| W3a | Verifica contro il testimone + allarme rosso + fail-closed immediato dei due consumatori di sicurezza (interfaccia `IAuditWitness`, testimone finto) | **G** testimone finto al seq 10 **W** registro e riga cancellati **T** `Verify` non ok «registro cancellato», allarme rosso. **W** registro locale a 7 **T** «registro accorciato». **W** testimone installato ma occupato oltre 2 s **T** frase di costrizione e ripristino dell'allarme sul percorso fail-closed, l'allarme resta. **W** servizio non installato **T** comportamento di oggi. **W** all'avvio il SCM è `START_PENDING`, poi `RUNNING` **T** nessun allarme. **W** `RUNNING` ma muto **T** allarme. **W** SCM risponde accesso negato **T** trattato come irraggiungibile. **W** `STOPPED` con avvio automatico entro 60 s dall'avvio del sistema, poi `RUNNING` **T** nessun allarme. **W** testimone a seq 0 con origine nuova e catena locale valida **T** adozione, `audit.witness.enrolled` scritto, nessun allarme. **W** origine attiva con cosignature e nessun record che la copra **T** «cancellato». **W** origine senza cosignature a un seq ereditato > 0 e catena locale con quella testa **T** adozione. **W** reiscrizione con archivio al seq 10 e catena locale intera **T** adozione da 10. **W** archivio al seq 10 e catena locale tagliata a 7, poi reiscrizione **T** allarme, nessuna adozione. **W** dopo una reiscrizione arriva prima un `old 0` estraneo **T** il testimone lo rifiuta. **W** un checkpoint estraneo arriva prima dell'adozione **T** allarme | testimone finto in memoria; finto SCM; seq attesi calcolati dalle righe (LEZIONI 2026-11-27) | revisore-sicurezza |
| W3b | `AuditWitnessPublisher` (solo nel servizio, timer 30 s + invio subito dopo azioni di sicurezza, regola del 409 innocuo, evento alla transizione) | **G** due conflitti con testa coincidente **W** si ripubblica **T** nessun allarme. **W** testa diversa **T** allarme. **W** testimone giù **T** `Write` riesce, un solo `audit.witness.unreachable`. **W** si risolve l'host del tray **T** nessun publisher | test di wiring tramite la vera registrazione host (`RECURRING-FINDINGS.md:304`) | revisore-sicurezza |
| W3c | Colonne `witness_*` nella riga di AUDITANCHOR1 (copia di comodo), **dopo il merge di AUDITANCHOR1** | **G** riga esistente **W** migrazione **T** colonne nullable, nessun cambio di decisione; la verifica non le legge mai per decidere | test di migrazione dello schema | revisore-codice |
| W4 | Lettori della visibilità: controllo nel pannello Salute (età dall'orologio del testimone, contatori conflitti/fork/integrità/reiscrizioni) + campo di stato | **G** ultimo checkpoint accettato 25 h fa secondo il testimone **W** si apre Salute **T** voce rossa con rimedio. **W** contatore fork > 0 **T** voce rossa. **W** token Limited, Full, Default con Administrators abilitato (UAC spento) o con Administrators deny-only **T** voce «proprietario amministratore»; token standard (Default, senza Administrators) **T** nessuna voce. **W** contatore dei reset > 0 non confermato **T** voce rossa. **W** `status()` segnala verbi SYSTEM nel registro del Broker **T** voce rossa «il testimone non copre più lo stesso utente». **W** Core senza chiave del Broker **T** voce «Core non avviato dal Broker» | test del pannello; funzione pura sui dati del token con le quattro forme (Limited, Full, Default con Administrators, deny-only) più il token standard |  revisore-codice |
| P1-P3 | Prerequisiti del Broker (§6): B5 ciclo d'accettazione + SID del client, lettore reale di `IPipePeerIdentity`, B7 script d'installazione non ritardato | come nel piano `2026-10-27-broker-uia.md`, più: avvio non ritardato; provenienza di §5.4 | come nel piano; Slow solo Windows, **non verificate** fino a un giro su Windows | revisore-sicurezza |
| W5v | Percorso dedicato del validatore per i due nomi del testimone: firma + nonce + freschezza, senza lease, non bloccato dallo stop d'emergenza | **G** stop d'emergenza attivo **W** `audit.witness.add_checkpoint` firmato e fresco **T** accettato. **W** stesso nome senza firma, con nonce ripetuto o vecchio **T** rifiuto. **W** un altro nome senza lease **T** rifiuto come oggi. **W** argomento di 256 righe **T** accettato; 257 righe o oltre `MaxValueChars` **T** rifiuto | test puri del validatore su ogni piattaforma | revisore-sicurezza |
| W5 | Verbi del testimone nel Broker: `audit.witness.add_checkpoint` e `audit.witness.status` nel `BrokerOperationRegistry` (oggi vuoto, `BrokerDispatcher.cs:20-33`), archivio dello stato sotto la cartella dati del Broker con controllo di proprietario/DACL/reparse all'avvio; argomenti limitati (nessun percorso dal client, dimensioni fisse) | **G** Broker con stato in una cartella temporanea **W** `add_checkpoint` valido **T** cosignature e stato salvato prima della risposta. **W** argomento oltre il tetto o non base64 **T** rifiuto prima di `AuditWitnessCore`, stato invariato. **W** verbo d'iscrizione **T** `unknown_operation`. **W** il registro contiene un nome diverso dai due del testimone **T** `status()` riporta il flag «verbi SYSTEM presenti» (test che fallisce se il flag manca). **W** cartella con un altro proprietario **T** `unavailable` per i soli verbi del testimone. **W** riavvio **T** lo stato sopravvive. **W** lo stato letto dal disco è corrotto (chiave o testa di lunghezza errata, seq negativo) **T** l'archivio lancia e il nucleo risponde `unavailable`, mai `bad_signature` o `fork` (nota della revisione W2a). **W** uno stato assente **T** il confronta-e-sostituisci non lo ricrea con una versione riusata. Fuori da Windows il Broker esce con codice 2 come oggi | funzioni pure (argomenti, cartella) testate ovunque; classe Slow solo Windows, **non verificata** fino a un giro su Windows | revisore-sicurezza |
| W5p | Pipe del Broker: più istanze, una richiesta per connessione, scadenza di lettura 2 s (oggi `maxNumberOfServerInstances: 1`, `PipeServer.cs:94`); invariante: **sempre almeno un'istanza del Broker in ascolto** (le istanze successive non possono usare `FIRST_PIPE_INSTANCE`: con zero istanze un processo dell'utente prenderebbe il nome) | **G** una connessione resta aperta senza mandare nulla **W** arriva un secondo client **T** risposta entro 2 s. **W** il servizio segnala `RUNNING` **T** la prima istanza è già in ascolto. **W** si serve una richiesta **T** un'altra istanza è già in ascolto prima di chiudere la precedente (mai zero istanze) | test esistenti del Broker invariati; quelli con la pipe vera tornano subito su Linux (`PipeServerTests.cs:274-345`), quindi **non verificata** fino a un giro su Windows | revisore-sicurezza |
| W6a | `BrokerAuditWitness` (client): controllo unico con `BrokerServerPolicy` e `installDir` costante (mai dalla cartella dati), firma della richiesta, invio a pezzi da 256 righe | **G** una pipe con lo stesso nome servita da un processo dell'utente **W** il client si connette **T** «non autentico», nessun byte inviato. **W** Core non avviato dal Broker (nessuna chiave) **T** stato «Core non avviato dal Broker», nessun invio | decisione sul server pura (ogni piattaforma); integrazione Slow solo Windows, **non verificata** fino a un giro su Windows | revisore-sicurezza |
| W6b | Iscrizione elevata (`-EnrollWitness`, `-Reset`): cartella dello stato, marcatore HKLM per SID, `audit.witness.enrolled`, rifiuto se il Broker non avvia il Core | **G** cartella dello stato o reparse point creati prima **W** iscrizione **T** lo script rifiuta. **W** reiscrizione **T** stato vecchio archiviato, seq e testa ereditati, contatore +1, `LastCosignature` azzerata (una cosignature sull'origine vecchia non si restituisce più; nota della revisione W2b); `-Reset` **T** seq 0 e contatore dei reset +1. **W** prima iscrizione di un SID **T** marcatore HKLM scritto. **W** stato perso ma marcatore presente **T** vale come `-Reset`. **W** la rotta host d'iscrizione **T** mostra il testo fisso del comando e non lo lancia. **W** il Broker non avvia il Core **T** lo script rifiuta l'iscrizione | autotest dello script in una cartella temporanea; Slow solo Windows | revisore-sicurezza |
| W6c | Build di provenienza nello script del Broker (P3): clonazione fresca allo sha, albero protetto, cartella di lavoro, `global.json` e `Directory.Build.targets` alla radice | **G** sorgente che non è una clonazione fresca allo sha dato **W** installazione **T** rifiuta. **W** `Directory.Build.targets`, `Directory.Build.rsp`, `NuGet.Config` piantati sopra la cartella di build e in `C:\ProgramData`, o `global.json` con `sdk.paths` nella cartella di lancio **T** ignorati. **W** `ImagePath` in una cartella scrivibile dall'utente **T** rifiuta. **W** avvio ritardato **T** impostato non ritardato | autotest dello script in una cartella temporanea; Slow solo Windows | revisore-sicurezza |

## 8. Decisioni

Risposte del proprietario del 2026-11-27 (D1, D2, D4, D6); D3, D5 e D7 sono decisioni del coordinatore (DEC-050),
che il proprietario può rivedere.

| # | Domanda | Decisione |
|---|---|---|
| D1 | Testimone dentro il Broker (LocalSystem, già lì) o servizio separato? | **Dentro il Broker** (proprietario), con privilegio minimo: due verbi stretti, nessuna capacità oltre a salvare e restituire l'ancora |
| D2 | Il telefono come secondo testimone? | **No** (proprietario): niente fase 2 sul telefono |
| D3 | Quanto spesso inviare il checkpoint? | Ogni 30 s se ci sono righe nuove, subito dopo le azioni di sicurezza (decisione del coordinatore, DEC-050) |
| D4 | Dopo quanto «non testimoniato» diventa grave in Salute? | Avviso a 15 min, rosso in Salute a 24 h (proprietario). I consumatori di sicurezza chiudono **subito** |
| D5 | TPM (contatore NV) ora? | No; da riconsiderare con VAULT3 (decisione del coordinatore, DEC-050) |
| D6 | Installazione admin una volta + iscrizione con prova fresca, opt-in? | Sì (proprietario) |
| D7 | Prova lineare (lista di mac) o albero di Merkle? | Lineare; Merkle solo se le misure mostrano invii troppo grandi (decisione del coordinatore, DEC-050) |
| D8 | Quando il Broker avrà verbi con effetto SYSTEM (B3/B4), le loro lease richiedono un secondo fattore oltre al bearer? | **Da decidere dal proprietario** prima di B3/B4. Senza, il testimone smette di coprire lo stesso utente, e Salute lo dice (§5.6) |

## 9. Casi limite

- **Registro vuoto** (seq 0): la testa è `head_0` e l'iscrizione manda `old 0` con una prova vuota. Un campo vuoto
  (seq, testa, firma, origine) è sempre `bad_request`, mai «0».
- Iscrizione con un registro già rotto: rifiutata. Prima si sistema con il percorso di oggi.
- Due scrittori (servizio e tray, `AuditLedger.cs:780`): il publisher gira solo nel servizio. Un `conflict` con testa
  coincidente è innocuo: si riparte da lì.
- Molto tempo fuori linea: si invia a pezzi da 256 righe, in ordine, e il seq del testimone avanza a ogni pezzo.
- Orologio indietro: la marca della cosignature è solo informativa. L'ordine lo dà il seq, mai il tempo.
- Stato del testimone perso: `not_enrolled` con Broker presente e marcatore HKLM del SID. I consumatori di sicurezza chiudono
  subito; la nuova iscrizione passa solo dallo script elevato. Lo script scrive alla prima iscrizione di ogni SID il
  marcatore `HKLM\SOFTWARE\RyzhukPrivilegedBroker\Witness\Enrolled\<SID>` (ACL predefinita di HKLM: l'utente non lo cancella).
  Se per quel SID il marcatore esiste già, lo script tratta l'iscrizione come `-Reset`, rossa in Salute: la
  fiducia al primo uso non riparte mai in silenzio.
- Pipe con lo stesso nome occupata da un processo dell'utente: il controllo `BrokerServerPolicy` la rifiuta
  (W6).
- Installazione o aggiornamento: momento di fiducia. Lo script compila da una clonazione fresca allo sha letto fuori
  sessione, mai dai file dell'utente.
- Iscrizione appena fatta: adozione secondo §5.3 (quattro condizioni). Un checkpoint già accettato sotto l'origine
  attiva senza record: allarme.
- Reiscrizione dopo un accorciamento nascosto da un disservizio: la testa ereditata non torna, quindi allarme e
  nessuna adozione. Solo `-Reset` la supera, e resta rosso in Salute.
- Broker con avvio ritardato: lo script lo rifiuta e imposta l'avvio automatico non ritardato.
- Pipe tenuta occupata da un processo dell'utente: più istanze e scadenza di lettura (W5p); se comunque
  irraggiungibile, i consumatori di sicurezza chiudono subito.
- Fork ripetuti con la chiave delle ricevute: si salva solo il primo, più un contatore.
- Stato del testimone corrotto: il testimone non avvia quell'origine e risponde `unavailable`. Non riparte mai da 0
  da solo.
- Riga dell'ancora di AUDITANCHOR1 mancante ma testimone presente: il testimone decide e l'ancora viene
  ricostruita solo dopo la verifica.

## 10. Mai

- Mai bloccare o rallentare `AuditLedger.Write` perché il testimone non risponde.
- Mai far accettare al testimone un seq più basso, né ripartire da 0 senza una nuova iscrizione con prova.
- Mai tenere la chiave privata del testimone nella cartella dati dell'utente.
- Mai fidarsi di una chiave, di un indirizzo o di un'origine del testimone letti dalla cartella dati: identità per
  `BrokerServerPolicy` (con una `installDir` che non viene mai dalla cartella dati dell'utente), presenza per SCM, origine per SID dal testimone.
- Mai un'operazione d'iscrizione sulla pipe.
- Mai binari del Broker o script elevati in una cartella scrivibile dall'utente, né una build elevata sotto una
  cartella genitore scrivibile dall'utente.
- Mai una reiscrizione che riparte da 0 senza `-Reset` esplicito e visibile.
- Mai trasformare in blocco persistente un testimone che si sta ancora avviando (`START_PENDING`).
- Mai un periodo di grazia per i consumatori di sicurezza, né un'età presa da `trust.db`.
- Mai esporre il testimone sulla rete (pipe locale, NETWORK negato).
- Mai dipendenze nuove senza l'ok del proprietario (Ed25519 = NSec, già presente).
- Mai un flag di stato senza un lettore nella stessa fetta.

## 11. Fonti (sintesi)

[V] = verificato sulla pagina, [I] = dedotto.

- RFC 9162 (CT v2) §2.1.4, prove di consistenza e vista divisa [V]: https://www.rfc-editor.org/rfc/rfc9162.html
- C2SP tlog-checkpoint, signed-note, tlog-cosignature, tlog-witness: semantica di `add-checkpoint`, 409 con il seq
  salvato, salvataggio atomico prima della risposta, cosignature monotone [V]: https://c2sp.org/tlog-witness
- litewitness / torchwood, BSD-3-Clause [V]: https://github.com/FiloSottile/torchwood
- transparency-dev/witness e armored-witness, Apache-2.0 [V]; sigsum-witness, BSD-2-Clause [V].
- witness-network.org: partecipazione su richiesta, elenco di produzione non ancora disponibile [V].
- Schneier–Kelsey 1998, Bellare–Yee, FssAgg (ePrint 2007/052): proteggono le righe passate, non il troncamento [V/I].
- TPM2_NV_Increment, contatore a 64 bit solo crescente [V]; Windows TBS, allow-list fissa dal 1809 [V], owner auth
  scartata dal 1607 [V]; definire un indice NV da utente normale con ogni probabilità impossibile [I].
- DPAPI: il confine è l'utente, non il processo (Old New Thing, 2024-03-27) [V].
- Pipe con nome: DACL predefinita con lettura per Everyone; `FILE_APPEND_DATA` = `FILE_CREATE_PIPE_INSTANCE` [V].
  Account virtuali [V]. `SO_PEERCRED` (unix(7)) [V].
- .NET 10: niente Ed25519 nativo; API proposta ancora aperta (dotnet/runtime#63174) [V]. NSec, MIT [V].
