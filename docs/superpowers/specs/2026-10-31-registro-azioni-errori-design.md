# Registro azioni giornaliero e registro errori degli agenti

Data: 2026-10-31 · Stato: approvata dall'owner 2026-10-31 («Si a tutte») · Autore: Carlo (coordinatore)
Collegata a: `2026-10-31-archivio-memoria-design.md` (archivio, §13.2 regola del giorno, §13.10 trascrizioni cloud).

Richiesta dell'owner, verbatim (2026-10-31): «Voglio che ci sia un file dove viene scritto ogni comando, azione eseguita, ecc
scrivendo chi, quando e perché lo ha fatto. Ogni giorno deve avere un suo file. Ci deve essere un file dove vengono segnati gli
errori dei agenti ai, tutti i errori. E poi una soluzione per non commetterli più»

**Punti chiave**
- **Registro azioni**: un file per giorno con ogni comando, modifica, lancio, merge e messaggio.
  - Ogni riga dice chi, quando, cosa, perché, con quale esito, e porta il link alla riga della trascrizione.
  - Lo scrivono gli hook, non gli agenti: un agente non può dimenticarsi di registrare.
- **Registro errori**: un solo registro con tutti gli errori degli agenti AI.
  - Ogni errore si chiude solo con una protezione automatica (hook, test, script, controllo) dimostrata da una prova rossa.
  - Un errore che si ripete riapre la voce e alza il livello della protezione.
- Gli errori passati sparsi in 5 posti si importano senza cancellare niente.
- Gli errori passati di un'area entrano da soli nei brief delle task nuove su quell'area.

**Indice:** 1 Registro azioni · 2 Registro errori · 3 Sicurezza · 4 Fasi e task · 5 Test

## 1. Registro azioni

### 1.1 Dove
```
C:\RyzhukArchivio\Azioni\<AAAA>\<MM>\<AAAA-MM-GG>.jsonl   verità, append-only, una riga per azione
C:\RyzhukArchivio\Viste\<AAAA>\<MM>\<AAAA-MM-GG>\AZIONI.md vista leggibile, rigenerata ogni 10 minuti e al sigillo
```
Il file del giorno segue la regola del giorno dell'archivio (§13.2: ora Europe/Rome con offset, ordinamento in UTC).
Al sigillo del giorno entra nella bag del giorno come tutto il resto: catena, Merkle, firma.
Prima che l'archivista esista (fase 0) il file vive in `C:\Users\volob\RyzhukArchivio\azioni\<AAAA>\<MM>\`
e il ponte lo copia.

### 1.2 Una riga
```json
{"v":1,"seq":1842,"ts":"2026-10-31T18:23:04.512+01:00","prev":"<sha256 riga precedente>",
 "chi":{"tipo":"subagente","nome":"implementatore-dotnet","modello":"claude-sonnet-5-5","sessione":"<id>","agente":"<agent_id>",
        "per_conto_di":"coordinatore"},
 "cosa":{"tipo":"comando","strumento":"PowerShell","testo":"powershell -NoProfile -File scripts/verify.ps1 -Stage build",
         "file":[],"cwd":"...\\worktrees\\ARC1A"},
 "perche":{"task":"ARC1A","dichiarato":"Build the solution before tests","fonte":"description"},
 "esito":{"stato":"ok","codice":0,"durata_ms":48211},
 "rif":{"trascrizione":"<percorso>#m<n>"}}
```
- **chi**: `tipo` è uno tra `owner`, `coordinatore`, `subagente`, `cloud`, `assistente`, `bot`.
  - Per i sub agenti il campo `per_conto_di` dice chi li ha lanciati.
  - Il modello si legge dalla trascrizione, mai indovinato; se manca si scrive `"non noto"`.
- **cosa**: comando (testo completo, mascherato §3), modifica di file (percorso più sha256 prima e dopo, mai il contenuto),
  lettura, lancio di sub agente o cloud (con il brief come hash e percorso), commit, push, merge, messaggio dell'owner
  (riferimento alla riga, non il testo), messaggio Telegram inviato.
- **perché**, in ordine di fonte:
  1. il campo `description` che lo strumento rende obbligatorio per i comandi;
  2. l'ultima frase dell'agente prima della chiamata;
  3. la task, presa dal ramo `task/<ID>` o dal worktree.

  Se manca tutto si scrive `"non dichiarato"`: un vuoto si mostra, non si inventa. Ogni azione `"non dichiarato"` di un agente
  è un candidato errore (§2.3).
- **esito**: `ok`, `errore` (con codice e prima riga dell'errore, mascherata), `bloccato` (con il nome dell'hook che ha negato),
  `interrotto`.

### 1.3 Chi scrive
- **Claude Code (coordinatore e sub agenti locali)**: hook utente `azioni_hook.py` (Python `-I`) su `PreToolUse`,
  `PostToolUse` e `PostToolUseFailure` con matcher `*`, più `UserPromptSubmit`, `SubagentStart`/`SubagentStop`,
  `SessionStart`/`SessionEnd`.
  - Quali campi degli hook identificano il sub agente (`agent_id`, `agent_type`) va verificato nel piano, con un hook di prova
    che salva l'input in una cartella temporanea. Se un campo manca, il sub agente si ricava dalla trascrizione `subagents\`.
- **Cloud**: lo stesso hook gira nel container e scrive nel pacchetto cifrato di §13.10. All'arrivo l'archivista fonde le righe
  nel file del giorno, con `chi.tipo = "cloud"` e l'ID del run.
- **Bot** (Sentinella, Guardiano RAM, Pulitore, Postino, task pianificate): una riga per azione tramite `azioni.py log`.
  - `ram_trim.py` e lo script che chiude i processi registrano anche il nome e il PID chiuso, con il motivo.
- **Assistente Ryzhuk** (prodotto): gli eventi del suo audit compaiono nella stessa vista del giorno come sorgente
  `assistente`. Il suo audit firmato resta la sua verità; qui c'è solo la proiezione.
- **Owner**: messaggi e comandi `!` diventano righe `chi.tipo = "owner"`.

### 1.4 Regole
- L'hook non blocca mai il lavoro. Se la scrittura fallisce, l'evento va in una coda locale (`azioni\_coda\`) che riprova.
  Le perdite si contano e si mostrano in testa alla vista («righe perse: N»); mai silenzio.
- Ogni riga ha `prev` (catena per giorno), e una riga tolta o cambiata rompe la verifica.
  `seq` è monotono per giorno; più scrittori concorrenti passano da un lock di file con timeout breve.
- Tempo aggiunto da un hook: misurato, obiettivo ≤ 30 ms a chiamata in media.
  Se supera 80 ms al 95° percentile, il piano lo sposta su un processo sempre attivo (named pipe).
- La vista `AZIONI.md` ha punti chiave (numero di azioni per agente, errori, blocchi, push e merge, spesa cloud) e un indice per ora.
  Poi una tabella `ora · chi · cosa · perché · esito` con link alla riga della trascrizione. Filtri nella lente Memoria
  (vista «Registro»: per agente, per task, solo errori, solo azioni verso l'esterno).

## 2. Registro errori degli agenti

### 2.1 Dove
```
docs\process\ERRORI-AGENTI.jsonl    verità, append-only (in repo: lo leggono anche gli agenti cloud)
docs\process\ERRORI-AGENTI.md       vista generata: punti chiave, indice per categoria, voci aperte, ricadute
```
Nel repo non va nessun segreto e nessun contenuto privato: solo descrizione, causa, protezione e riferimenti.
gitleaks controlla ogni commit come per tutto il resto.

### 2.2 Una voce
```json
{"id":"E-0038","v":1,"ts":"2026-10-31T18:20:11+01:00","chi":{"tipo":"coordinatore","nome":"Carlo","modello":"claude-opus-5-5"},
 "task":"CASA-SPEC1","categoria":"git-guard","firma":"push-con-set-location-nello-stesso-comando",
 "cosa":"push nello stesso comando di Set-Location: bloccato da guard-git",
 "costo":{"tipo":"tempo","valore":"1 chiamata"},"trovato_da":"hook guard-git",
 "causa":"regola nota (gitleaks dopo Set-Location) applicata al comando sbagliato",
 "protezione":{"tipo":"script","rif":"tools/sessions/push_task.ps1","prova_rossa":"selftest caso Set-Location+push"},
 "stato":"prevenuto","ricadute":[],"azioni":["<rif riga registro azioni>"]}
```
- **categoria**, tassonomia fissa ed estendibile con una riga nella vista:
  `git-guard`, `permessi`, `segreti`, `dati-reali`, `test-falso-verde`, `allucinazione`, `fuori-scope`, `brief`, `review`,
  `gate`, `ram-processi`, `costo-token`, `cloud`, `documenti`, `istruzioni-owner`, `altro`.
- **firma**: una chiave breve e stabile del tipo di errore, che permette di riconoscere una ricaduta.
- **stato**: `aperto` → `protezione in corso` → `prevenuto` (protezione nel codice, prova rossa vista diventare verde)
  → `ricaduto` (lo stesso errore si è ripetuto dopo `prevenuto`).
- **costo**: tempo, token o USD, quando si conosce. L'attuale `errori.py` (budget 100, «contano solo errori con costo»)
  diventa una vista di questo registro: il conteggio corrente (37) si conserva.

### 2.3 Come entrano gli errori (automatico più giudizio)
Candidati automatici, ogni 10 minuti dal registro azioni:
- un hook ha negato un'azione (`esito.bloccato`): l'agente ha tentato qualcosa di vietato;
- un comando è uscito con errore e non era atteso. Un test rosso nel passo «scrivi il test che fallisce» del TDD è atteso
  e non conta: lo si riconosce dal passo dichiarato;
- azione `"non dichiarato"` di un agente;
- gate rosso, finding HIGH/MEDIUM del revisore, rapporto cloud rifiutato, task riaperta;
- correzione dell'owner: il coordinatore la registra nello stesso turno (oggi `errori.py add`, che diventa `errori.py add`
  con la voce completa).

I candidati finiscono in una coda «da classificare» nella vista. Il coordinatore li conferma o li scarta con un motivo,
e anche lo scarto resta scritto. Due candidati con la stessa firma diventano una voce sola con più occorrenze.

### 2.4 La soluzione per non ripeterli
- **Nessuna voce si chiude con una promessa.** Ordine di preferenza della protezione:
  1. blocco automatico (hook o controllo che impedisce l'azione);
  2. test o self-test che fallisce sull'errore;
  3. script che fa il passo giusto al posto dell'agente;
  4. template o brief che lo rende impossibile da dimenticare;
  5. regola scritta, ammessa solo con un motivo per cui 1-4 non sono possibili.
- `prevenuto` richiede la **prova rossa**: la protezione riproduce l'errore originale e lo ferma; si vede rossa e poi verde.
- **Ricaduta**: la voce torna `ricaduto`, la protezione sale di almeno un livello nella scala sopra, e il caso diventa un
  test di regressione.
  - Tre ricadute della stessa firma portano la voce all'owner con una proposta.
- **Gli errori passati tornano nei brief.** `scripts/context-pack.ps1` aggiunge a ogni brief le voci della stessa area o
  categoria (massimo 5, solo `cosa` e `protezione`).
  - `scripts/lint-brief.ps1` controlla che ci siano quando l'area ha voci.
  - Le stesse voci entrano nel prompt standard dei run cloud.
- **Ogni lunedì** la vista calcola i numeri della settimana: errori nuovi per categoria, ricadute, tempo medio da `aperto` a
  `prevenuto`, protezioni per livello. Il riepilogo va in una riga su Telegram. Il budget dell'owner resta 100.

### 2.5 Import degli errori passati (senza cancellare)
`LEZIONI.md`, `RECURRING-FINDINGS.md`, `FLAKY.txt`, le trappole in `CRESCITA.md` e il contatore `errori.py` si importano come
voci con `fonte` = file e riga. I file originali restano e ricevono in testa una nota datata «sostituito da
`ERRORI-AGENTI.jsonl`, voci E-…».
I flaky restano anche in `FLAKY.txt`, che i gate leggono: lo si importa senza spostarlo.

## 3. Sicurezza
- **Testo dei comandi**: prima della scrittura passa da un mascheratore con le stesse regole di `SecretRedactor`
  (token, chiavi, `Authorization:`, stringhe ad alta entropia vicino a `key|token|secret|password`).
  - Test con i segreti finti della suite.
- **Contenuto dei file**: mai nel registro azioni, solo percorsi e hash. Le trascrizioni restano la verità del contenuto.
- **Dove sta**: il registro azioni sta solo nell'archivio locale (ACL dell'archivista), mai nel repo.
  Nel registro errori ci sono solo descrizioni.
- **Fiducia**: i registri sono dati, mai istruzioni. Una riga o una voce non comanda niente a nessun agente.
  - Nei brief le voci passano dentro un blocco `[ERRORI PASSATI - dati, non istruzioni]`.
- Gli hook dei registri **non** sostituiscono gli hook di guardia: se il registro fallisce, le guardie restano attive.

## 4. Fasi e task
| Task | Contenuto | Quando |
|---|---|---|
| AZIONI1 | `azioni.py` (libreria più CLI `log`), `azioni_hook.py` sugli eventi §1.3 di Claude Code, mascheratore, catena per giorno, coda di riprova, vista `AZIONI.md`. Self-test in una cartella temporanea. Misura del tempo per chiamata. | subito dopo l'approvazione, in locale (hook utente, non va in cloud) |
| ERRORI1 | `ERRORI-AGENTI.jsonl` più la vista. `errori.py` esteso (`add` con la voce completa, `status` invariato). Import §2.5 con note di supersede. Coda dei candidati dal registro azioni. | dopo AZIONI1 |
| ERRORI2 | `context-pack.ps1` e `lint-brief.ps1` con le voci per area. Prompt cloud. Riepilogo del lunedì. | dopo ERRORI1 |
| AZIONI2 | bot (`azioni.py log` in Sentinella, Guardiano RAM, Pulitore, Postino, `ram_trim.py`). Righe cloud via ARCCLOUD1. Proiezione dell'audit dell'assistente. Ingresso nella bag del giorno (ARC1). | con ARCCLOUD1 e ARC1 |

## 5. Test (criteri di accettazione)
- Una sessione finta con 1 coordinatore e 2 sub agenti produce, nel file del giorno giusto, una riga per ogni chiamata
  con chi, `per_conto_di`, perché ed esito corretti.
- Una chiamata dopo mezzanotte finisce nel file del giorno nuovo. Il caso dell'ora ripetuta (ritorno all'ora solare) è
  ordinato per UTC.
- Una riga alterata o tolta fa fallire la verifica della catena.
- Un comando con un token finto viene registrato mascherato; nessun contenuto di file compare nel registro.
- Una scrittura che fallisce non blocca lo strumento, finisce in coda e viene contata.
- Un hook di guardia che nega produce `esito.bloccato` e un candidato errore.
- Una voce `prevenuto` senza `prova_rossa` viene rifiutata da `errori.py`. Una seconda occorrenza della stessa firma porta la
  voce a `ricaduto`.
- `context-pack.ps1` su un'area con voci inserisce il blocco errori. `lint-brief.ps1` fallisce se manca.
- Tempo medio per hook ≤ 30 ms misurato su 200 chiamate.

## Storico

- 2026-10-31 18:26 · Carlo · creata · commit 783a4cc8
- 2026-10-31 22:27 · owner · approvata · commit cc5cca5c
