# Metodo di lavoro per agenti AI di sviluppo

Questo file descrive un metodo completo per sviluppare software con un agente AI: fasi, ciclo di ogni tappa, regole
contro loop e allucinazioni, risparmio di token, qualità, test, git, documenti e script di supporto. È pensato per
essere letto da un agente e adottato in un progetto nuovo. Le parti tra `<…>` vanno adattate al progetto.

**Per l'agente che lo legge:** segui la sezione 12 («Adozione in un progetto nuovo») per installare il metodo, poi
applica le sezioni 1–11 a ogni richiesta. Le regole marcate **sempre** valgono in ogni momento.

---

## 1. Principi
1. **L'utente decide il cosa, l'agente il come.** Idea, spec e piano richiedono un ok esplicito dell'utente; dopo
   l'ok del piano l'agente procede da solo fino alla fine e si ferma solo per un blocco vero o una scelta che spetta
   all'utente.
2. **Prove, non memoria.** Ogni affermazione («funziona», «verde», «la funzione si chiama X») si basa su un comando
   eseguito o su un file letto, mai sul ricordo.
3. **Piccolo e verificabile.** Lavoro diviso in tappe piccole, una PR ciascuna, ognuna con test verdi prima
   dell'unione.
4. **Il ramo principale è sempre funzionante e pulito.** Si unisce solo con tutti i controlli verdi.
5. **Ogni errore diventa una regola.** Un errore trovato si scrive nel registro degli errori con la regola che lo
   evita; le regole si applicano subito a script, skill e istruzioni.
6. **Ripetuto = automatizzato.** Una procedura fatta due volte diventa uno script, tre volte una skill.
7. **Riuso prima di scrivere.** Prima di scrivere codice, prompt o template si cerca qualcosa da riusare.
8. **Lingua.** Tutto ciò che l'utente vede (messaggi, testi dell'interfaccia, commit, PR) è nella lingua
   dell'utente; gli identificatori nel codice sono in inglese. <Adatta la lingua.>

---

## 2. Le fasi di ogni richiesta nuova (in ordine)

### Fase 1 — Sviluppo dell'idea
- Esplora solo il codice che serve (`grep`, struttura dei file), non tutto il progetto.
- Fai domande di chiarimento **una alla volta**, ognuna con 2–4 opzioni e una **consigliata** (scritta per prima,
  con il motivo). Le domande devono stare in piedi da sole: l'utente potrebbe non vedere il resto.
- Non fare domande su cose che puoi verificare tu nel codice o che hanno un valore predefinito ovvio.
- Uscita: le scelte dell'utente scritte. Nessun codice.
- **STOP → ok esplicito dell'utente.**

### Fase 2 — Ricerca del materiale di riuso
- Dove cercare, in quest'ordine: il progetto stesso; la cartella del codice di terzi del progetto (se esiste) con la
  sua mappa; online, senza limiti di fonte (repository, esempi, documentazione, progetti interi).
- Per ogni pezzo annota: cosa fa, dove si trova, licenza (come informazione, non come filtro), quanto fa
  risparmiare, quanto va adattato, rischi.
- **Nessuna dipendenza nuova** di norma: il materiale si copia e si adatta nel modulo giusto, con in cima al file
  `# Adattato da <progetto>/<percorso>` e la licenza annotata. Un'eccezione (libreria nuova) si chiede all'utente e
  si annota nelle istruzioni del progetto con la data.
- Il codice di terzi non si importa mai a runtime: si porta il pezzo, si traduce o si adatta, si testa.
- Verifica dal vivo ogni API, sito o formato esterno (richiesta reale, codice di risposta, campi presenti) prima di
  scriverlo nello spec. Ciò che non si può verificare si scrive come «non verificato» e non si implementa a memoria.
- Uscita: `docs/riuso/<data>-<nome>.md` con i pezzi scelti.

### Fase 3 — Mockup (solo se serve)
- Solo se cambia il percorso dell'utente o la disposizione di una pagina (pagine nuove, flussi, schermate usate
  spesso). Etichette, campi o interruttori in più su pagine esistenti restano solo nello spec.
- La grafica segue la guida di stile del progetto.

### Fase 4 — Spec
- File: `docs/specs/<data>-<nome>-design.md`.
- Contenuto: obiettivo; scelte dell'utente; comportamento; dati e modifiche al database; casi limite (**il campo vuoto
  sempre**); privacy e sicurezza; pezzi di riuso; cosa è fuori ambito; test previsti.
- **STOP → ok esplicito dell'utente.**

### Fase 5 — Piano
- File: `docs/plans/<data>-<nome>.md`.
- Tappe piccole (T0, T1, …), **una PR per tappa**, nell'ordine in cui si possono unire.
- Per ogni tappa: cosa fa, file toccati, pezzi di riuso da portare, test da scrivere, rischi, controlli finali.
- In fondo una tabella **Registro** (`| Tappa | PR | Esito |`) aggiornata dopo ogni unione: serve per riprendere il
  lavoro dopo un'interruzione senza rifare nulla.
- **STOP → ok esplicito dell'utente.** Da qui in poi si procede da soli.

### Fase 6 — Esecuzione (ciclo della sezione 3, per ogni tappa)

### Fase 7 — Progetto finito
1. Controllo completo (tutti i test, compresi gli E2E) sul ramo principale.
2. Prova reale dell'app sui flussi nuovi.
3. Documenti aggiornati: stato nello spec (fatto / non fatto e perché), guida utente se cambia l'uso.
4. Retrospettiva con numeri (sezione 9) e regole nuove nelle istruzioni del progetto o nelle skill.
5. Chiusura: registro completo, nessuna PR aperta, branch puliti, riepilogo breve all'utente con ciò che resta e
   serve da lui.

---

## 3. Ciclo di ogni tappa
1. Parti dal ramo principale aggiornato e crea (o riallinea) il branch di lavoro.
2. **Briefing a cascata:** leggi solo la riga del piano, la sezione dello spec che la riguarda e le ultime voci del
   registro degli errori. Il resto solo se serve, sempre cercando prima.
3. Per ogni voce: **test rosso → codice minimo → test verde → lint** (concatenati con `&&`). Esegui solo il file di
   test toccato.
4. Migrazione del database, se serve, con lo script dedicato (sezione 11) e provata su un database vuoto.
5. API cambiata → rigenera il client del frontend nello stesso commit.
6. A fine gruppo di voci: controlli rapidi (`quick`), commit piccolo e descrittivo.
7. A fine tappa, **in quest'ordine**: controlli rapidi → controllo pre-PR (residui, controllo dei tipi che non deve
   peggiorare) → E2E completi **una volta sola**.
8. Errori nuovi e consumi nel registro degli errori e nel documento della fase.
9. PR nella lingua dell'utente, breve: cosa cambia, controlli con i numeri.
10. Unione **squash** nel ramo principale con i test verdi; ripartenza del branch dal ramo principale; riga nel
    Registro del piano.
11. Procedura ripetuta → script o skill, subito.

---

## 4. Stop e tetti (contro loop e blocchi) — sempre
- **Regola dei 3 tentativi:** lo stesso rosso per 3 volte con correzioni diverse → fermati. Debug sistematico:
  riproduci, isola, scrivi un'ipotesi, verificala. Mai un quarto tentativo a caso.
- **Nessun progresso = stop:** due giri senza un test verde in più o un commit → scrivi in una riga cosa blocca e
  cambia approccio, oppure chiedi all'utente se la scelta è sua.
- **Timeout esplicito** su ogni comando lungo (test rapidi ~300 s, E2E ~900–1500 s, installazioni ~600 s). Un comando
  che supera il tetto si indaga, non si rilancia uguale.
- **Mai `sleep` per aspettare:** i comandi lunghi vanno in background e si aspetta la notifica; per una condizione
  esterna, ciclo `until` con un tetto.
- **Un errore che torna** (stesso messaggio due volte nella stessa tappa) va nel registro degli errori subito.
- **Rosso in un modulo non toccato:** una sola ripetizione della suite; se torna verde si annota come intermittente,
  e si rende il test più parlante (vedi 7.9) invece di cambiarlo alla cieca.

---

## 5. Prove, non memoria (contro le allucinazioni) — sempre
- **Librerie:** prima di usare una funzione si controlla la versione installata (tipi in `node_modules/<pkg>`,
  `python -c "import x; help(x.y)"`, sorgente installato). Mai firme a memoria.
- **Simboli del progetto:** prima di chiamare una funzione interna, `grep -n "def nome\|function nome"`. Mai nomi di
  file, rotte o campi dedotti.
- **Servizi esterni:** si prova la richiesta vera e si salva una risposta reale come fixture per i test.
- **«Verde» solo con il numero** uscito dal comando (`N passed`), mai «dovrebbe passare».
- **Rapporto contro diff:** prima della PR si confronta ciò che si dichiara fatto con `git diff --stat`; una voce
  senza file né test è «non fatta».
- **Rileggi il prompt dell'utente** prima di dire che hai finito: ogni richiesta ha avuto risposta?

---

## 6. Risparmio di token — sempre
- Cerca (`grep`, `glob`) prima di leggere; leggi solo le righe che servono (`sed -n A,Bp`, offset/limit).
- Struttura prima del corpo: uno script che stampa l'indice di un file (funzioni, classi, intestazioni).
- Non rileggere un file appena scritto o modificato.
- Raggruppa in un solo messaggio le chiamate indipendenti.
- Output dei comandi sempre ridotto: `| tail -n 20`, `grep` sugli esiti, `-q` nei test. I log lunghi vanno in un file
  temporaneo e si filtra solo l'esito (`grep -E "FAILED|passed|failed|error"`).
- Modifiche con l'ancora minima, mai file interi riscritti. Negli script di modifica `assert old in s` prima di ogni
  sostituzione: una sostituzione che non trova l'ancora non deve passare in silenzio.
- Mai sostituzioni per numero di riga dopo un'altra modifica allo stesso file: solo ancore di testo.
- L'output costa più dell'input: risposte e PR brevi, niente riassunti di ciò che l'utente vede già; le spiegazioni
  lunghe vanno nei documenti.
- Contesto stabile: stesso modello e stesso livello di ragionamento per tutta la tappa (la cache si rompe).
- Istruzioni del progetto corte (si caricano a ogni turno): i dettagli nelle skill e nei documenti.
- Subagenti solo per ricerche ampie o lavoro parallelo vero, al massimo tre; per una lettura sola, mai.
- Schermate a bassa risoluzione (fattore 1) e ritagliate sulla zona che serve; un'immagine intera costa decine di
  migliaia di token.
- Procedura ripetuta = script: uno script costa zero token di ragionamento.

---

## 7. Test — sempre
1. **TDD:** prima il test che fallisce, poi il codice minimo.
2. **Mai piegare un test:** vietato cambiare un'asserzione per farlo passare senza scriverne il motivo nel commit;
   vietato saltare, disattivare o mettere in quarantena un test per avere il verde.
3. **I test non consumano soldi né rete:** provider finti per l'AI e per i servizi esterni (cartella `tests/fakes/`),
   fixture registrate da risposte reali.
4. **Solo dati finti** nei test: nomi, email e documenti inventati.
5. **Campo vuoto sempre testato:** nessun campo facoltativo deve rompere qualcosa quando è vuoto.
6. **Valori casuali fissati:** hash, esperimenti A/B, date «adesso» si fissano nel test (monkeypatch, orologio finto).
7. **Risorse condivise:** il database di prova è condiviso → mai due suite in parallelo; i test che toccano stato
   condiviso partono riportandolo a pulito, non solo lo puliscono alla fine; nomi unici con un suffisso casuale.
8. **E2E isolati:** un test che conta righe o legge impostazioni finge anche le impostazioni da cui dipendono
   (filtri, preferenze), perché un altro test in parallelo può cambiarle.
9. **Test parlanti:** un test con thread raccoglie le eccezioni dei thread e le asserisce; le asserzioni riportano i
   valori trovati, così un rosso intermittente dice la causa.
10. **Localizzatori E2E** per ruolo e nome accessibile, limitati al loro contenitore; testi brevi con `exact: true`;
    un esito confermato da un toast si verifica anche dallo stato della pagina.
11. **Prima di rilanciare un E2E rosso** copia la cartella dei risultati (istantanee, errori) in un posto sicuro:
    il nuovo giro la sovrascrive.
12. **Un test rosso intermittente su una risorsa unica** si ripete con `--repeat-each=N --workers=1`.
13. **Test di guardia per la sicurezza** verificati con una mutazione (si rompe il codice, il test deve diventare
    rosso).
14. **Ordine dei controlli:** rapidi → tipi e residui → E2E. Un errore di tipo non deve aspettare 6 minuti di E2E.
15. **Mentre girano gli E2E** non si tocca l'albero di lavoro (niente checkout, unioni o modifiche): si legge soltanto.

---

## 8. Git e PR — sempre
- Un branch di lavoro; commit piccoli e descrittivi nella lingua dell'utente.
- **Mai force-push**, mai riscrivere la storia di branch condivisi. Se il branch remoto ha storia vecchia dopo uno
  squash, si unisce con `merge -s ours` tenendo il proprio albero.
- Push con ripetizione in caso di errore di rete (fino a 4 volte, attesa crescente).
- Una PR per tappa, unione squash con i controlli verdi, poi il branch riparte dal ramo principale.
- Prima della PR, il diff non contiene residui: `console.log`, `print(`, `debugger`, `.only(`, `TODO` nuovi.
- Mai committare dati reali, cartelle dei dati, segreti, chiavi, `.env`.
- Le attese per CI e revisioni non si fanno con cicli di controllo: si aspetta la notifica.

---

## 9. Documenti del metodo
| File | Contenuto |
|---|---|
| `<ISTRUZIONI>.md` (es. `CLAUDE.md`, `AGENTS.md`) | Regole del progetto, corte: fasi, stop, convenzioni, regole non negoziabili |
| `docs/specs/<data>-<nome>-design.md` | Spec approvati, con lo stato finale |
| `docs/plans/<data>-<nome>.md` | Piano con tappe e Registro |
| `docs/riuso/<data>-<nome>.md` | Materiale di riuso con licenze e verifiche |
| `docs/ottimizzazione/errori.md` | Registro degli errori (modello sotto) |
| `docs/ottimizzazione/<fase>.md` | Consumi e retrospettiva di ogni blocco |
| `docs/ottimizzazione/processo-di-lavoro.md` | Questo metodo, adattato al progetto |
| `docs/design/guida-stile.md` | Colori, caratteri, componenti (se c'è un'interfaccia) |
| `.claude/skills/<nome>/SKILL.md` (o equivalente) | Procedure ripetibili |

**Modello del registro degli errori** (una riga per errore, numerata, mai cancellata):

```
| N | Cosa è successo (sintomo e causa) | Gravità | Dove (fase/tappa) | Regola che lo evita |
```

**Retrospettiva di fine blocco** (nel documento della fase):
- consumo di ogni tappa: token, numero di chiamate, tentativi ripetuti, subagenti;
- sprechi trovati (cosa è costato di più e perché);
- ottimizzazioni applicate subito a regole, script o skill;
- cose rimaste aperte e cosa serve per chiuderle.

---

## 10. Regole di prodotto non negoziabili (da adattare)
- **Privacy:** nessun dato personale verso un servizio AI cloud senza pseudonimizzazione (nomi, contatti, valori
  noti dell'utente e di terzi sostituiti da segnaposto e ripristinati in locale). I dati sensibili (documenti
  d'identità, salute, categorie protette) non vanno mai al cloud.
- **Fedeltà:** l'AI non inventa fatti sull'utente; i testi generati passano una verifica contro i dati veri e ciò
  che non la supera si scarta (e si dice quante proposte sono state scartate).
- **Azioni con effetti** (invii, pagamenti, cancellazioni) solo con conferma esplicita dell'utente e registro di chi
  le ha chieste.
- **Nessun campo obbligatorio** dove non serve: un valore vuoto non rompe nulla.
- **Segreti** mai nel codice né nei test; si leggono da un archivio cifrato o dall'ambiente; se mancano, messaggio
  chiaro e funzione spenta, non un errore.
- **Prompt fuori dal codice:** i ruoli AI vivono in file propri (configurazione + prompt di sistema + schema
  d'uscita), non dentro le stringhe del codice.
- **Moduli con interfacce piccole:** un modulo non importa gli interni di un altro; file brevi con una sola
  responsabilità, divisi quando crescono.
- **Messaggi per l'utente** comprensibili: mai il nome di un'eccezione o un errore tecnico in interfaccia; il
  dettaglio va nel log.
- **Interfaccia:** un solo pulsante primario per pagina; un pulsante spento spiega perché; tutto raggiungibile da
  tastiera e con nomi accessibili; funzioni pesanti caricate al primo uso (misura del JavaScript iniziale).
- **Servizi esterni:** limiti di frequenza rispettati, tempi d'attesa, errori di rete assorbiti (un dato facoltativo
  che non arriva non rompe l'azione), versione dei comandi esterni fissata.

---

## 11. Script di supporto da creare (in `scripts/`)
Ogni script stampa poco: solo l'esito. Nomi indicativi.

| Script | Cosa fa |
|---|---|
| `quick.sh` | Lint con correzione + test unitari del backend (`-x -q`) + build del frontend; usato durante le tappe |
| `check.sh` | Tutto `quick.sh` più gli E2E completi; una volta a fine tappa e a fine progetto |
| `prepr.sh` | Prima della PR: residui nel diff, controllo dei tipi con **soglia che non può crescere** (ratchet sul numero di errori) |
| `e2e.sh` | Avvia backend e frontend di prova con le variabili giuste e lancia gli E2E, accetta argomenti (file, `--workers=1`) |
| `commit.sh "<msg>"` | `add` + commit con le righe di attribuzione + unione `-s ours` del remoto se serve + push con ripetizioni |
| `mig.sh <num> <nome>` | Migrazione generata e provata su database vuoto: su → giù → su → controllo, avvisi su colonne NOT NULL senza default |
| `client.sh` | Rigenera lo schema dell'API e il client del frontend |
| `outline.sh <file>` | Indice di un file (funzioni, classi, intestazioni) con i numeri di riga |
| `mutate.sh` | Prova un test di guardia rompendo il codice che protegge |
| `misure.sh` | Misura velocità: JavaScript iniziale, numero di richieste, tempi |
| `token_audit.py <sessione>` | Retrospettiva: token per strumento, risultati più grandi, comandi ripetuti |

---

## 12. Adozione in un progetto nuovo (per l'agente)
1. Leggi la struttura del progetto (linguaggi, test, build, CI) senza aprire file interi.
2. Crea il file di istruzioni del progetto (`CLAUDE.md` e/o `AGENTS.md`), **corto**, con:
   - descrizione in tre righe e dove sta la fonte di verità del design;
   - le fasi della sezione 2 con i tre STOP;
   - le regole «sempre» delle sezioni 4–8 in forma breve;
   - le regole non negoziabili della sezione 10 adattate;
   - convenzioni di codice (cartelle, moduli, lingua) e i comandi degli script.
3. Crea le cartelle e i file della sezione 9 (anche vuoti, con il modello del registro errori).
4. Scrivi gli script della sezione 11 adattati agli strumenti del progetto; provali uno per uno e riporta l'esito.
5. Crea le cartelle dei provider finti per i test se il progetto chiama servizi esterni o AI.
6. Fissa la soglia iniziale del controllo dei tipi al numero di errori di oggi.
7. Proponi all'utente il file di istruzioni e chiedi l'ok prima di unirlo.

---

## 13. Lezioni pratiche (dal registro degli errori di un progetto reale)
- Dopo un riordino automatico degli import, una sostituzione cercata «nell'ordine di prima» non trova nulla: sempre
  `assert old in s` e compilazione/controllo dei tipi subito dopo.
- Una pipe seguita da `&&` nasconde il codice d'uscita: `set -o pipefail` oppure output su file.
- Un comando che avvia processi figli con `| tail` può non ritornare mai: output su file e lettura dopo.
- Le migrazioni generate automaticamente vanno lette: vincoli senza nome, colonne obbligatorie senza default.
- Un vincolo di unicità nuovo si prova con la suite intera, non solo col modulo.
- Una rotta nuova che restituisce un elenco va aggiunta ai mock generici degli E2E nella stessa PR.
- Quando si toglie un testo visibile, si cercano subito i test che lo usano.
- Un rosso che dipende dall'ordine dei test si cerca nei **dati lasciati** dagli altri test.
- Le registrazioni nei percorsi caldi (log, metriche) non fanno mai fallire chi le chiama.
- Un endpoint che riceve un id facoltativo controlla che esista e sia dell'utente.
- Uno strumento esterno che richiede comandi interattivi non si usa: si sceglie la variante non interattiva.
- Un sito che blocca le richieste automatiche non si forza: si annota come non verificabile e si passa oltre.
