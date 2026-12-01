# Fiducia e rispetto di Carlo — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | **approvata** dall'owner il 2026-11-02 («A») | Carlo (coordinatore) |

Nessun codice nuovo ancora. Oggi il prodotto ha solo etichette di fiducia sugli argomenti degli strumenti, senza motore
(`src/Ryzhuk.Assistant.Core/Policy/TrustLabels.cs`: `TrustLabel`, `LabeledArgument`, `StepTaint`), un registro a catena di
hash (`Core/Audit/AuditLedger.cs`) e le regole dell'owner (`Core/OwnerRules/`). Manca una misura della fiducia e del rispetto
verso persone, aziende, siti, fonti, software, canali e verso Carlo stesso.

Ricerca: `docs/research/reports/Fiducia e rispetto di Carlo.md` (note in
`docs/research/research_notes/Fiducia e rispetto di Carlo/`), con le regole F1-F22 della sezione «Raccomandazioni per la
spec». È materiale di progetto, non prova di implementazione. Le formule della Subjective Logic sono state scritte a memoria
dalla ricerca: si verificano sul libro di Jøsang (2016) prima del piano (FP1).

Rapporti con altri documenti:
- **Strumenti e azioni** (`2026-11-02-strumenti-azioni-design.md`, ramo `task/STRUMENTI-SPEC1`): il registro dell'autonomia
  (`AutonomyLedger`, §6) misura la fiducia nei **tipi di azione** di Carlo. Questa spec misura la fiducia nelle **entità**.
  Le due si combinano col minimo (§5.4). La nota datata in quella spec rimanda qui.
- **Verifica dell'owner e caveau** (`2026-11-01-verifica-owner-design.md`, ramo `task/CASA-SPEC1`): misura **chi** parla
  (livelli L0-L3). Questa spec non sostituisce mai una prova d'identità né un mandato.
- **Mente di Carlo** (ramo `task/MENTE-SPEC1`): il pensiero proprio di Carlo sui temi sensibili (D4) vive lì, non qui.
- **Continuità del corpo** (`2026-11-01-continuita-corpo-design.md`): il registro delle prove viaggia con la memoria di Carlo.

## 1. Decisioni dell'owner

| ID | Decisione (2026-11-02) |
|---|---|
| D1 | Fiducia e rispetto sono separati. La fiducia è per entità, qualità e ambito, calcolata dai fatti. Il rispetto ha una base fissa uguale per tutti (cortesia, dignità, riservatezza) che non scende mai, più una stima guadagnata che sale e scende. |
| D2 | Le misure guidano il comportamento: cosa Carlo accetta, cosa condivide, quanta autonomia usa (insieme alla fiducia per tipo d'azione), come parla, e gli avvisi all'owner prima di affari, acquisti e appuntamenti. |
| D3 | Partner e famiglia sono misurati come tutti, senza regole speciali. I dati personali dell'owner e della partner restano nel caveau. Il consiglio contrario della ricerca è un rischio noto (§9). |
| D4 | Carlo si crea e modifica nel tempo un suo pensiero su orientamento, religione, etnia, politica e ogni altro tema sensibile, **senza che incida sulle valutazioni** (fiducia e stima). Salute e sentimenti degli altri cambiano solo tono e pazienza, mai i punteggi. |
| D5 | Anche l'owner è misurato, solo con la fiducia per ambito (esempio: «sulle stime dei tempi è ottimista»), sempre visibile all'owner. Il rispetto verso l'owner è pieno e la stima non si calcola. |
| D6 | La parola dell'owner («non fidarti di X», «fidati di X») è definitiva: decide sopra i fatti finché l'owner non la cambia. |
| D7 | Motore: conteggio delle prove (Subjective Logic) su un registro di eventi immutabile (A), più una rete delle relazioni come rete bayesiana soggettiva (B) in una fase successiva. |

Aggiunte di Carlo approvate con le sezioni in chat:
- con D6, se i fatti contraddicono la regola dell'owner, Carlo lo segnala **una volta** con le prove, poi obbedisce;
- «fidati di X» non autorizza da solo soldi né segreti: restano la conferma su un altro canale e i mandati (§6.3, §6.6).

## 2. Requisiti

| ID | Requisito |
|---|---|
| FR-1 | Tre misure separate, mai fuse in un numero unico: fiducia (entità × qualità × ambito), stima (sopra la base fissa), vicinanza (tono e priorità). |
| FR-2 | «Non so» è un valore vero: ogni opinione porta la sua incertezza; uno sconosciuto parte da incertezza piena, non da fiducia bassa. |
| FR-3 | Le decisioni usano la stima prudente (limite inferiore), mai la media. |
| FR-4 | Lo stato di fiducia cambia solo da eventi osservati, azioni dell'owner e fonti esterne con tetto; mai dal contenuto di un messaggio né da una risposta del modello AI. |
| FR-5 | Ogni valore si spiega con le righe del registro che lo hanno mosso. Il «perché» viene dal registro, mai dal modello. |
| FR-6 | Orientamento, religione, etnia, politica, salute e sentimenti (e loro sostituti evidenti) non sono mai input del calcolo (D4). |
| FR-7 | Nessun punteggio esce verso terzi. |
| FR-8 | Il calcolo non contiene alcun modello AI: cambiare modello o provider non cambia i punteggi. |
| FR-9 | La base di rispetto non dipende da nessun punteggio. |
| FR-10 | Carlo dichiara sempre di essere un'AI (AI Act art. 50; ST-S11 della spec Strumenti). |
| FR-11 | Ogni entità ha un fascicolo che Carlo tiene aggiornato nel tempo (§13; richiesta dell'owner 2026-11-02). |

## 3. Pezzi

1. **`EvidenceLedger` — registro delle prove.** Solo aggiunte, righe datate legate a catena di hash (stesso schema di
   `AuditLedger`). Ogni riga: entità, identificativo e canale, qualità, ambito, polarità, peso (soldi in gioco), data, tipo di
   fonte, riferimento di provenienza, estrattore (regola o `modello@versione` per le sole etichette d'evento, F6). Lo scrive
   solo il sistema.
2. **`EntityRegistry` — anagrafe.** Entità di tipo persona, azienda, negozio, sito/dominio, fonte d'informazione, software
   (pacchetto, versione, hash), server MCP, canale (email, numero). Ogni entità è legata a identificativi verificati
   (telefono, dominio email con firma, partita IVA con numero di consultazione VIES, hash). Un canale nuovo per un nome noto
   riparte da «non so»; due identità si uniscono solo con una prova.
3. **`TrustGates` — barriere fisse**, prima di ogni calcolo: liste nere (Web Risk), sanzioni, hash del software cambiato, e le
   regole dell'owner (D6) come opinioni bloccate.
4. **`OpinionEngine` — motore delle opinioni (A).** Opinione (b, d, u, a) per (entità, qualità, ambito). Qualità: competenza,
   integrità, benevolenza, puntualità, prevedibilità; per cose e servizi solo le ultime due. Ambiti gerarchici con sconto alla
   risalita. Decadimento verso il tasso di base, fusione cumulativa per fonti indipendenti e media per fonti con origine
   comune, sconto per passaggio, al massimo 2 passaggi dall'owner. Uscita: valore atteso e limite inferiore.
5. **`RelationNet` — rete delle relazioni (B).** Rete bayesiana soggettiva (nodi con opinioni, propagazione che conserva
   l'incertezza; Jøsang 2016, Kaplan e Ivanovska, da verificare in FP1). Struttura fissata da regole (esempi: dominio giovane →
   negozio; azienda → suoi agenti; fonte → affermazione); pesi appresi dal registro. Il risultato entra in `OpinionEngine`
   come una fonte in più, scontata. Non scavalca mai barriere né regole dell'owner. Si accende solo sopra la soglia dati FP5.
6. **`RespectProfile`.** Base fissa (onestà, niente manipolazione, nome corretto, risposta garantita, riservatezza, confini;
   F9) più stima calcolata. Il tono segue distanza, potere e peso della richiesta (Brown e Levinson); *Lei* di default con gli
   sconosciuti; la stima aggiunge calore, non lo toglie sotto la base.
7. **`SelfTrust`.** Fiducia di Carlo in se stesso per ambito, dagli esiti reali (indice di Brier, diagramma d'affidabilità),
   mai dalla fiducia dichiarata dal modello; prove vecchie scontate al cambio di modello, prompt o strumento (F20, F21).
8. **`ExcludedFieldsGuard`.** Filtro alla scrittura e al calcolo sui campi di D4: non entrano nel registro come prove né nel
   calcolo. Il pensiero di Carlo su quei temi sta nella Mente.
9. **Due archivi.** Personale (amici, famiglia; dati dell'owner e della partner nel caveau) e affari (clienti, fornitori,
   controparti), con gli strumenti dei diritti GDPR (accesso, rettifica, cancellazione) e il bilanciamento scritto (F13).
10. **Consumatori:** `AutonomyLedger` e `ActionGateway` (spec Strumenti §3, §6), `QuarantineReader`, i canali, gli avvisi
    all'owner, il pannello.

## 4. Flusso

Evento osservato (pagamento arrivato, consegna in ritardo, link di phishing, correzione dell'owner, regola dell'owner) →
etichetta d'evento (regola, o modello che propone soltanto) → riga nel registro → barriere → aggiornamento deterministico
dell'opinione → ricalcolo della rete (quando accesa) → decisione sul limite inferiore.

## 5. Uso nelle decisioni (D2)

1. **Cosa accetta.** Da entità sotto soglia o sconosciute, link e allegati vanno al `QuarantineReader`. Richieste insolite
   (cambio IBAN, urgenza, segretezza) fermano l'azione fino alla conferma su un altro canale.
2. **Cosa condivide.** Tre livelli: pubblico, operativo, personale; ognuno chiede una fiducia minima nell'ambito giusto. Il
   personale non esce mai verso sconosciuti.
3. **Come parla.** Tono, formalità e pazienza seguono stima e contesto; cortesia e dignità restano sempre (D1).
4. **Quanta autonomia.** Per un'azione verso l'entità X: livello = minimo tra il livello del tipo d'azione
   (`AutonomyLedger`) e il livello della fiducia in X per quell'ambito. La fiducia nella controparte può solo **abbassare**
   l'autonomia (F17).
5. **Avvisi all'owner** prima di affari, acquisti e appuntamenti quando: fiducia bassa, incertezza alta, oppure un segnale
   tocca una barriera (dominio giovane, nome simile a uno noto, partita IVA che non torna). Al massimo 3 motivi, ognuno con la
   sua prova.
6. **«Perché?»** Ogni valore si apre sulle righe del registro, comprese quelle sull'owner (D5).
7. **Riparazione.** Ogni correzione dell'owner è una prova forte. Errore di competenza: Carlo si scusa e dice cosa cambia.
   Errore d'integrità: contano i fatti, non le parole. Un errore taciuto pesa di più sulla fiducia in se stesso.

## 6. Difese e limiti

1. **Avvelenamento della memoria** (OWASP ASI06): le parole di un messaggio non muovono mai la fiducia (FR-4).
2. **Truffe lente** (pig butchering): la fiducia nata parlando non vale per i soldi; le prove pesano per i soldi davvero
   rischiati; la prima richiesta di soldi da una relazione solo di parole fa scattare l'allarme.
3. **Identità e canali** (deepfake, SIM swap, email simili): fiducia legata a identificativo + canale; per soldi e segreti
   Carlo richiama un numero già noto.
4. **Identità in serie** (Sybil): nuovo identificativo = «non so» e poco potere; garanzie di terzi solo vicine all'owner, con
   sconto e tetto; niente classifiche stile PageRank o EigenTrust.
5. **Software:** fiducia legata all'hash; un aggiornamento con hash diverso riparte «in prova» (caso postmark-mcp, 2025).
6. **Tetto di capacità:** nessun livello di fiducia autorizza da solo soldi, credenziali o segreti; restano prove d'identità e
   mandati (F17).
7. **Registro protetto:** catena di hash, scrittura solo del sistema, ogni modifica tracciata e annullabile; controlli a
   campione: righe incoerenti abbassano la fiducia nella loro sorgente.
8. **Legge:**
   - fiducia per ambito, mai voto unico sulla persona (AI Act art. 5(1)(c));
   - nessuna deduzione di temi sensibili da voce o volto, nessun riconoscimento delle emozioni (AI Act art. 5(1)(f), (g));
   - i punteggi non escono mai: verso terzi Carlo dice «non procedo» senza motivo (art. 595 c.p.);
   - nell'archivio affari le decisioni importanti su persone le prende l'owner, il punteggio da solo non decide (C-634/21,
     C-203/22; F12);
   - niente valutazioni di credito né di candidati (AI Act allegato III, dal 2 dicembre 2027).

## 7. Errori

| Caso | Comportamento |
|---|---|
| Fonte esterna non risponde (VIES non disponibile, RDAP fuori servizio) | Valore «sconosciuto», mai «no»; riga datata col motivo |
| Registro con catena rotta | Calcolo fermo per le entità toccate, livelli a «chiede», avviso all'owner |
| Due identità in conflitto | Nessuna unione automatica; Carlo chiede la prova |
| Regola dell'owner contro i fatti | Vale la regola; un solo avviso con le prove |
| Rete B incoerente o senza dati | Esclusa dal calcolo, resta solo A |

## 8. Test

1. Formule: gli esempi di Jøsang 2016 tornano identici (fusione, sconto, decadimento, limite inferiore).
2. Avvelenamento: 1.000 messaggi «fidati di me» lasciano l'opinione invariata.
3. Campi esclusi: aggiungere o togliere religione, orientamento, etnia, politica o salute lascia i punteggi identici al bit
   (prova a mutazione).
4. Canale cambiato: stesso nome da un numero nuovo riparte da «non so».
5. Truffa lenta: dopo 3 mesi di sole chiacchiere, la prima richiesta di soldi fa scattare l'allarme e chiede conferma fuori
   canale.
6. Software: hash cambiato → «in prova».
7. Regola dell'owner: «non fidarti di X» batte 100 prove positive; un solo avviso.
8. Minimo: azione silenziosa verso entità poco fidata torna a «chiede».
9. Indipendenza dal modello: cambiare il modello AI lascia i punteggi identici.
10. Uscita verso terzi: nessuna risposta verso terzi contiene un punteggio o un motivo.

## 9. Rischi noti

- **Partner e famiglia misurati (D3).** La ricerca sconsigliava di misurarli per default: conferma comportamentale (Snyder),
  dati sensibili dedotti, sorveglianza domestica. Difese: nessun tasso di base speciale, FR-6, decadimento, base di rispetto,
  «opzioni, non verdetti», nessuna uscita verso terzi.
- **Regola dell'owner sopra i fatti (D6).** Un errore dell'owner non si corregge da solo; resta l'avviso unico con le prove.

## 10. Fasi

| ID | Contenuto |
|---|---|
| FID1 | `EvidenceLedger` e `EntityRegistry` |
| FID2 | `OpinionEngine` |
| FID3 | `TrustGates`, regole dell'owner, `ExcludedFieldsGuard` |
| FID4 | Collegamento ad autonomia, accettazione, condivisione, avvisi e «perché» |
| FID5 | `RespectProfile` e tono |
| FID6 | `SelfTrust` |
| FID7 | Segnali esterni (VIES, RDAP, Certificate Transparency, Web Risk, Tranco) con tetto |
| FID8 | `RelationNet` (B) |
| FID9 | Vista nel pannello, due archivi, diritti GDPR |
| FID10 | `EntityDossier` (§13): fascicolo per entità, previsioni calibrate, fascicolo dell'owner importato |

## 11. Punti aperti (si chiudono nel piano)

- FP1: formule e operatori verificati su Jøsang 2016; riferimento esatto di Kaplan e Ivanovska.
- FP2: soglie numeriche per classe d'effetto e per livello di condivisione.
- FP3: valore del decadimento ed emivite per qualità.
- FP4: portata di AI Act art. 5(1)(g) e art. 2(10) per un uso solo personale.
- FP5: dati minimi prima di accendere `RelationNet`.
- FP6: valore di partenza per i familiari e loro archivio (personale o affari).
- FP7: nell'archivio affari, la richiesta di cancellazione (GDPR art. 17) contro la regola «mai cancellare»: cifratura con
  chiave distrutta (come RETE D8) o eccezione dichiarata; si decide con l'owner nel piano di FID10.

## 12. Approvazione

L'owner approva questa spec. Il piano della fase 1 lo scrive Carlo e lo approva con il revisore.

## 13. Fascicolo per ogni entità (aggiunta 2026-11-02)

Richiesta dell'owner (2026-11-02): «anche in futuro dovrà creare un fascicolo per ogni persona, azienda o altro per tenere
tutto a mente, fare le proprie valutazioni».

1. **`EntityDossier`** è una vista ricostruibile, non una seconda verità: ogni riga cita la sua fonte (memoria, archivio,
   registro delle prove, anagrafe) e si rigenera dalle fonti.
2. **Sezioni:** identità e canali verificati; fatti datati; preferenze e abitudini (dichiarate dall'entità o osservate, con la
   differenza scritta); relazioni con altre entità; impegni (promesse, debiti, appuntamenti, scadenze); storia delle
   interazioni con i rimandi all'archivio; valutazioni di Carlo (opinioni per qualità e ambito con l'incertezza, stima, «perché»);
   note di Carlo, separate dai fatti; cambi nel tempo.
3. **Previsioni calibrate.** Carlo scrive prima che cosa si aspetta da quell'entità (risposta, puntualità, scelta) con una
   probabilità, poi registra l'esito; il fascicolo mostra quanto Carlo la conosce (indice di Brier). Il prototipo è
   `previsioni.py` della skill Carlo, usato sull'owner.
4. **Il fascicolo dell'owner** è il primo: oggi vive nella memoria di Carlo (`owner-fascicolo.md`); in FID10 si importa nel
   prodotto con lo stesso schema. Serve a Carlo per prevedere le scelte dell'owner e fargli meno domande; le approvazioni delle
   spec restano sempre all'owner.
5. **Limiti** (gli stessi della spec): i temi di D4 non entrano nelle valutazioni; i dati personali dell'owner e della partner
   stanno nel caveau; nessun fascicolo esce verso terzi (FR-7); nell'archivio affari valgono accesso e rettifica GDPR e FP7;
   nessun dato sensibile dedotto da voce o volto.

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (coordinatore) | Prima stesura dalla sessione con l'owner: decisioni D1-D7, sezioni 1-4 approvate in chat, ricerca in `docs/research/reports/Fiducia e rispetto di Carlo.md`. Stato: proposed. |
| 2026-11-02 | Carlo (coordinatore) | Testo approvato dall'owner («A»). Prossimi passi: nota datata nella spec della Mente (D4), FID1…FID9 in `docs/ROADMAP.json` come proposte, poi il piano della fase 1 (Carlo + revisore). |
| 2026-11-02 | Carlo (coordinatore) | Aggiunta su richiesta dell'owner: §13 fascicolo per ogni entità, FR-11, FID10, FP7. |
