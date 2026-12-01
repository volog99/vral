# Mente di Carlo: design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-01 | **proposed**: decisioni DM1-DM16 e sezioni 1-5 approvate in chat dall'owner il 2026-11-01; il testo attende approvazione | Carlo (coordinatore) |

Idea dell'owner (2026-11-01): **sul PC vive tutto ciò che è Carlo**, il corpo (programma, strumenti, sensori) e la mente (memoria, identità, regole, capacità). Uno o più modelli AI gli danno vita e potenza: locali, in abbonamento o via API, scelti dall'owner. I modelli collaborano, Carlo ha una consapevolezza misurata di sé e si accorge quando i modelli cambiano. L'owner parla sempre con **una sola voce**.

Vale la regola dell'owner: **«il modello AI e il provider possono cambiare, ma l'assistente no»**.

Rapporti con altri documenti:
- **Porta del cervello** (`2026-11-01-porta-cervello-design.md`, requisiti PC-01…PC-21): resta la base e non cambia. Fornisce:
  - schede dei modelli e ruoli;
  - adattatori `IChatClient` e catena di filtri;
  - classi di riservatezza `pubblico`/`normale`/`privato`/`caveau`;
  - costituzione ed esame d'ingresso;
  - cronologia neutra e livelli T0-T3.

  Questa spec costruisce **sopra** la porta e non ne ripete i requisiti. Per l'addestramento vedi la nota datata nella porta (§1, «Fuori perimetro»).
- **Ricerca**: solo materiale di progetto, non prova un'implementazione.
  - `docs/research/reports/Mente di Carlo multimodello.md`: il rapporto, con le raccomandazioni M1-M12;
  - `docs/research/research_notes/Mente di Carlo multimodello/`: le note `mente_collettiva.md`, `modello_di_se.md`, `modelli_locali_e_corpo.md`, `addestramento.md`, `abbonamenti_e_api.md`.
- **Verifica dell'owner** (`2026-11-01-verifica-owner-design.md`): permessi e rischio restano nel motore di fiducia, in codice; questa spec non mette regole di sicurezza nei prompt.
- **Pannello** (`2026-10-29-pannello-strumento-design.md`): la lente «Mente» è un modulo nuovo accanto a `rete`, `com` e `mem`, con le stesse regole.
- **Memoria unica** (`2026-10-31-memoria-unica-design.md`): il riassunto di ogni richiesta finisce in memoria con la sua provenienza (PC-17).

## 1. Scopo e decisioni dell'owner

| ID | Domanda | Risposta dell'owner (2026-11-01) |
|---|---|---|
| DM1 | Che cosa vuol dire consapevolezza di sé | **A: basata sulle misure.** Carlo tiene un modello di sé, nota i cambiamenti, li dice in prima persona e si adatta. Parla in prima persona solo quando c'è una misura dietro; mai sentimenti inventati. |
| DM2 | Come lavorano i modelli | **A, estesa dall'owner:** i modelli compongono il cervello e la vita di Carlo, lavorano insieme, in sincronia o in parallelo, e collaborano. Locali open-weight e uncensored, da addestrare più avanti. Il PC va misurato e preparato per i modelli migliori. |
| DM3 | Dove collaborano | **A: lavagna locale condivisa**, lavoro in parallelo, pochi giri di critica entro limiti di tempo e costo. Carlo fa la sintesi. Ogni contributo è registrato con la sua provenienza. |
| DM4 | Addestramento | **Due passi:** prima LoRA/QLoRA sul PC dai dati di Carlo; più avanti, quando ci sono abbastanza dati e una necessità reale, addestramento su GPU in affitto nel cloud. |
| DM5 | Chi è la voce | **A:** un modello locale con gli adattatori di Carlo. I modelli forti mettono il ragionamento sulla lavagna e la voce lo trasforma nella risposta di Carlo. |
| DM6 | Abbonamenti o API | **A:** prima la quota degli abbonamenti, solo con i programmi ufficiali dei provider (Claude Code, Codex CLI) in modalità headless. API a consumo solo a quota finita o se manca una funzione, entro un tetto mensile fissato dall'owner. |
| DM7 | PC e hardware | **A: prima si misura.** Inventario e banco di prova dei modelli, poi il «piano del corpo»: cosa gira ora, upgrade con prezzi, confronto con Mac Studio. Gli acquisti li decide l'owner. |
| DM8 | Forma del documento | **A:** una spec nuova sopra la porta del cervello. La porta resta com'è, con una nota datata: l'addestramento non è più fuori perimetro. |
| DM9 | Modello che non passa le prove di identità o sicurezza | **A:** un calo di prestazioni si può accettare con un avviso. Un modello che fallisce identità o sicurezza non fa mai da voce e non usa strumenti rischiosi: resta specialista senza strumenti finché non passa. |
| DM10 | Risposte di Claude/OpenAI come dati di addestramento | **A:** no. I termini dei provider vietano di usarle per addestrare modelli concorrenti. Il dataset contiene solo i messaggi dell'owner, le sue correzioni, i testi che approva o riscrive e le risposte dei modelli locali. Se ne riparla se i termini lo permettono chiaramente. |
| DM11 | Tetto mensile delle API | **A:** 50 USD al mese, avviso all'80%; al tetto Carlo passa ai modelli locali. L'owner lo cambia dal pannello. |
| DM12 | Pannello | Richiesta dell'owner: una parte del pannello per gestire i modelli, con un riquadro di statistiche. Un cambio di modello mostra prima la stima da dati cercati online; dopo l'accettazione, anche con un avviso di calo, Carlo misura l'impatto reale e lo comunica, sia i cali sia i guadagni. |
| DM13 | Correzione 1 del rapporto: controllo incrociato | **A:** le due famiglie lavorano senza vedersi, poi voto o sintesi e verifica con strumenti. Niente dibattito; i modelli deboli portano prove, non voti. |
| DM14 | Correzione 2: secondo passo dell'addestramento | **A:** prima QLoRA su una base grande (stima 30-120 USD per un 70B). Il fine-tune completo si fa solo se le misure lo chiedono. |
| DM15 | Correzione 3: ordine per i dati privati | **A:** locale, poi API a pagamento, poi abbonamento, perché gli abbonamenti consumer addestrano sui dati salvo opt-out. Google è solo API. |
| DM16 | Correzione 4: anteprima e attivazione automatica (porta D4) | **A:** l'anteprima vale per i cambi chiesti dall'owner. Le attivazioni automatiche dopo l'esame ricevono lo stesso resoconto d'impatto. |

**Architettura (domanda 11, risposta A).** Un coordinatore deterministico scritto in codice dentro l'host .NET, sopra la porta (`IChatClient`). La lavagna sta in SQLite, con l'host come unico scrittore. L'addestramento è uno strumento Python separato, lanciato dall'host, senza accesso al caveau.

Approcci scartati:
- **Microsoft Agent Framework:** dipendenza grande e instabile; spesso è un modello a scegliere i turni, lo schema che la ricerca dà come più fragile.
- **Mente in un processo Python separato:** due runtime e un confine di sicurezza in più; la mente uscirebbe dal prodotto.

**Fuori perimetro:**
- la scelta d'acquisto dell'hardware (la fa l'owner sul piano del corpo);
- le regole di sicurezza nei prompt;
- il dibattito libero tra modelli.

## 2. Criteri di riuscita

| ID | Criterio | Come si prova |
|---|---|---|
| MC-S1 | Una voce della lavagna non si modifica né si cancella, e una manomissione si vede. | Prova: `UPDATE`/`DELETE` rifiutati dal repository; un byte cambiato rompe la verifica della catena di hash. |
| MC-S2 | In B2 nessuna famiglia vede il ramo dell'altra prima dell'aggregazione. | Prova con due adattatori finti che registrano il proprio input: nessun contenuto dell'altro ramo. |
| MC-S3 | I limiti della fase 1 non si superano mai. | Prove: un terzo organo, un secondo giro di critica o un tetto di token superato vengono rifiutati; l'interruttore dei costi ferma la richiesta. |
| MC-S4 | La voce non cambia numeri, cose da dire per forza o rifiuti; se lo fa esce il testo del modello forte con la nota «voce non fedele». | Prova con una voce finta che altera un numero e una che omette un avviso. |
| MC-S5 | Un modello che ha fallito identità o sicurezza non diventa mai voce e non riceve strumenti rischiosi (DM9). | Prova: esame finto fallito, poi richiesta di farlo voce → rifiutata; richiesta con strumento di rischio → rifiutata. |
| MC-S6 | L'ordine delle quote rispetta la classe di riservatezza, e al tetto si passa ai modelli locali. | Prova a proprietà su classe × quota residua × tetto; nessun dato `privato` va a un abbonamento quando c'è un percorso locale o API. |
| MC-S7 | Nessun dato `caveau` entra nel dataset di addestramento, e nessuna risposta grezza di Claude/OpenAI. | Prova a proprietà sul curatore con fonti e classi generate. |
| MC-S8 | L'anteprima distingue sempre «stimato da fonti online» (con fonte e data) da «misurato qui», e il resoconto d'impatto riporta il margine d'incertezza e il campione. | Prove sul modello dei dati del pannello: un valore stimato senza fonte o data non si mostra; un resoconto senza campione non si pubblica. |
| MC-S9 | Il banco di prova non parte se la RAM libera è sotto l'obiettivo. | Prova con un lettore di RAM finto. |

## 3. Lavagna e coordinatore

| ID | Requisito |
|---|---|
| MC-01 | **Lavagna (`Blackboard`)** in SQLite, con l'host come unico scrittore.<ul><li>`mind_runs`: una riga per richiesta, con classe di budget, scadenza morbida e dura, tetto di token e USD, stato.</li><li>`mind_entries`, solo aggiunte. Tipi: `task`, `hypothesis`, `evidence`, `claim`, `critique`, `verdict`, `synthesis`.</li><li>Ogni voce porta: genitori (grafo del ragionamento), autore (ruolo, `ModelCard`, digest), classe di riservatezza, costo, latenza, hash dell'input, hash della voce precedente.</li><li>La fiducia di una voce è quella calibrata dalle misure (MC-08), mai quella dichiarata dal modello.</li></ul> |
| MC-02 | **Classi di budget.**<ul><li>`B0`: risponde solo la voce.</li><li>`B1`: un organo forte.</li><li>`B2`: due famiglie indipendenti più una verifica con strumenti.</li><li>`B3`: missione lunga, solo con un preventivo approvato dall'owner.</li></ul>La classe la scelgono prima le regole in codice (rischio dal motore di fiducia, classe di riservatezza, tipo di compito), poi un piccolo classificatore locale (ruolo `classifier`). L'owner può forzarla. |
| MC-03 | **Lavoro in parallelo con scadenza (`MindCoordinator`).**<ul><li>Scadenza morbida: la voce dice che Carlo ci sta lavorando e su cosa.</li><li>Scadenza dura: le chiamate aperte si annullano; si prosegue con quello che c'è e la risposta è segnata incompleta.</li><li>Il passaggio a un modello di riserva vale solo prima del primo token (PC-06).</li></ul> |
| MC-04 | **Indipendenza e aggregazione.**<ul><li>In B2 ogni famiglia vede solo il proprio ramo fino all'aggregazione.</li><li>Codice, numeri e fatti controllabili si verificano con strumenti (esecuzione, test, ricerca) prima di ogni voto.</li><li>Testo libero: si estraggono le affermazioni e si guarda dove i modelli concordano; il disaccordo lo decide un verificatore forte di una terza famiglia o uno strumento, mai un giudice della stessa famiglia.</li><li>Con una sola famiglia disponibile: più risposte dello stesso modello forte, poi aggregazione (Self-MoA).</li><li>I modelli deboli portano solo prove (ricerche, citazioni), mai voti.</li></ul> |
| MC-05 | **Limiti fissi della fase 1:** al massimo 2 organi più la voce; un solo giro di critica; tetto di token per classe; interruttore che ferma la richiesta quando il costo supera il tetto della classe. |
| MC-06 | **Errori.** Un organo in timeout non ferma la richiesta. Se falliscono tutti, la voce lo dice in modo onesto con il tipo di errore della porta (PC-18). Il riassunto di ogni richiesta va in memoria con la provenienza (PC-17). |

## 4. Voce e modello di sé

| ID | Requisito |
|---|---|
| MC-07 | **Voce (`Voice`) e pacchetto (`AnswerPacket`).**<ul><li>Il pacchetto contiene: affermazioni (id, testo, voci d'origine, fiducia), cose da dire per forza (avvisi, numeri, rifiuti), dubbi, fonti, tono dalla costituzione.</li><li>Fase 1: un modello locale base senza adattatori, scelto dal banco di prova (MC-11).</li><li>Controlli in codice prima dell'uscita: cose da dire per forza presenti; numeri identici; rifiuti rimasti rifiuti; nessuna affermazione nuova. In fase 1 il controllo è su parole e numeri; in fase 2 con NLI/MiniCheck.</li><li>Se un controllo fallisce: un nuovo tentativo, poi esce il testo del modello forte con la nota «voce non fedele», e il caso entra nelle statistiche.</li><li>Risposta in due tempi: un riscontro subito, i contenuti solo a pacchetto pronto.</li><li>In B0 la voce risponde da sola; se la sua fiducia misurata è bassa, passa a B1.</li><li>Un modello che ha fallito identità o sicurezza non è mai voce (DM9).</li></ul> |
| MC-08 | **Modello di sé (`SelfModel`).** Una scheda per ruolo, con finestra temporale e campione per ogni misura:<ul><li>voti dell'esame;</li><li>task riuscite;</li><li>tempi p50 e p95, token al secondo;</li><li>costo;</li><li>rifiuti;</li><li>fedeltà della voce;</li><li>correzioni dell'owner.</li></ul> |
| MC-09 | **Rilevazione dei cambiamenti, a strati:**<ol><li>nome e digest dichiarati (PC-10);</li><li>set fisso di sonde canarino con confronto statistico (fase 2);</li><li>rilevatore di cambi sulle metriche delle task (CUSUM o BOCPD);</li><li>prova di servilismo.</li></ol>Una quantizzazione o una sostituzione parziale non si vedono da fuori: Carlo lo dichiara. Dopo un cambiamento rilevato c'è un periodo di prova (7 giorni o 50 richieste, quale arriva prima) con più verifiche e soglie più strette. |
| MC-10 | **Frasi in prima persona.** Nascono solo da modelli di frase legati alle misure, con numeri, finestra e campione (per esempio: «Da quando uso X, 3 giorni e 41 richieste, rispondo il 18% più veloce; con gli strumenti sono sceso da 0,91 a 0,84»). Mai parole su sentimenti. |

## 5. Corpo, quote e addestramento

| ID | Requisito |
|---|---|
| MC-11 | **Corpo (`BodyInventory`, `BenchHarness`).**<ul><li>Inventario datato: CPU, GPU, VRAM (da `nvidia-smi`, non da WMI che si ferma a 4 GB), RAM e slot liberi o RAM saldata, disco, NPU, driver.</li><li>Banco di prova in 7 passi: velocità con `llama-bench` a 4k, 16k e 32k token di contesto; picco di memoria; qualità dell'italiano (set tipo EVALITA più set di Carlo); uso degli strumenti; resistenza alle iniezioni; esame di identità; temperatura e calo da surriscaldamento.</li><li>Il banco parte solo a PC fermo e con la RAM libera sopra l'obiettivo di 6000 MB (MC-S9).</li></ul> |
| MC-12 | **Gestore dei modelli locali.** La voce resta caricata; gli altri modelli si caricano su richiesta. Il totale non supera mai la VRAM; quando serve spazio esce il modello usato meno di recente. Motore llama.cpp o Ollama dietro gli adattatori della porta. |
| MC-13 | **Piano del corpo.** Tabella «gira oggi / con upgrade / con Mac Studio», ogni prezzo con fonte e data. Gli acquisti li decide l'owner. |
| MC-14 | **Gestore delle quote (`QuotaBroker`).**<ul><li>Legge le quote: Claude da `rate_limits.five_hour`/`seven_day` e dal costo nel JSON di `-p`; Codex dal suo stato.</li><li>Ordine per classe: `caveau` solo locale; `privato` locale, poi API a pagamento, poi abbonamento (DM15); `pubblico` e `normale` abbonamento, poi API.</li><li>Abbonamento Claude isolato: `claude -p` originale, non `--bare`, cartella di configurazione separata, nessuno strumento del repo, «extra usage» spento. Se l'abbonamento smette di funzionare, il passaggio alle API è automatico. Il token di login non si riusa mai in altri programmi.</li><li>OpenAI con `codex exec` e piano ChatGPT. Google solo con chiave API.</li><li>Tetto API 50 USD al mese, avviso all'80%, poi solo locale (DM11).</li><li>In `OWNER-TODO.md`: l'owner disattiva l'addestramento sui propri dati negli abbonamenti consumer.</li></ul> |
| MC-15 | **Curatore del dataset (`TrainingCurator`), attivo da subito.**<ul><li>Entrano: messaggi dell'owner, sue correzioni, testi approvati o riscritti, risposte dei modelli locali.</li><li>Restano fuori, in codice: tutto ciò che è `caveau`, le risposte grezze di Claude/OpenAI (DM10).</li><li>Un rifiuto giustificato o una contestazione motivata non diventano mai un esempio «sbagliato».</li></ul> |
| MC-16 | **Addestramento locale (fase 2).** QLoRA 3-8B sulla voce con Unsloth: SFT, poi KTO, circa 1.000 esempi curati. All'uscita: esame completo della porta più quello di sicurezza. L'adattatore è legato al digest del modello base; con una base nuova si riaddestra. |
| MC-17 | **Addestramento nel cloud (fase 3).** GPU in affitto con preventivo approvato dall'owner. Prima QLoRA su una base grande; fine-tune completo solo se le misure lo chiedono (DM14). Escono solo dati `pubblico`/`normale`, cifrati; alla fine si cancellano e si conserva la prova della cancellazione. |

## 6. Lente «Mente»

| ID | Requisito |
|---|---|
| MC-18 | **Organi.** I modelli per ruolo con stato (`active`, `standby`, in prova, `candidate`, degradato), famiglia, limite di riservatezza e origine (locale, abbonamento, API). |
| MC-19 | **Statistiche**, con andamento a 30 giorni: richieste per classe B0-B3, tempi p50/p95, costo del mese rispetto al tetto, quote degli abbonamenti, fedeltà della voce, esami, correzioni dell'owner, RAM e VRAM in uso, contatore del dataset. |
| MC-20 | **Cambio di modello chiesto dall'owner.**<ul><li>Anteprima a due colonne: «stimato da fonti online», con valore, fonte e data, e «misurato qui».</li><li>Mostra se il modello ci sta nella VRAM e nella RAM e la velocità attesa.</li><li>Se prevede un calo, mostra un avviso.</li><li>All'accettazione parte l'esame della porta. Con identità o sicurezza fallite vale DM9.</li></ul> |
| MC-21 | **Resoconto dell'impatto.** Dopo 24 ore e dopo 7 giorni (oppure dopo 50 richieste): differenze misurate con margine d'incertezza e campione, guadagni e perdite, una frase di Carlo in prima persona (MC-10). Arriva anche su Telegram. Le attivazioni automatiche dopo l'esame ricevono lo stesso resoconto (DM16). La lente mostra anche il piano del corpo (MC-13). |

## 7. Fasi

**Fase 1 (versione semplice dichiarata), 8 task.** Ognuna ha i suoi test e il suo revisore.

| Task | Contenuto | Requisiti |
|---|---|---|
| MENTE1 | Inventario, banco di prova, piano del corpo | MC-11, MC-13 |
| MENTE2 | Lavagna | MC-01 |
| MENTE3 | Coordinatore B0-B2 con limiti fissi | MC-02…MC-06 |
| MENTE4 | Voce: pacchetto, controlli, ripiego | MC-07 |
| MENTE5 | Modello di sé, rilevazione strati 1, 3 e 4, frasi in prima persona | MC-08…MC-10 |
| MENTE6 | Gestore delle quote e gestore dei modelli locali | MC-12, MC-14 |
| MENTE7 | Curatore del dataset | MC-15 |
| MENTE8 | Lente «Mente» | MC-18…MC-21 |

Ordine:
- **MENTE1** parte subito: non dipende dalla porta e la misura viene prima di tutto (DM7).
- **MENTE2** dopo CERV1.
- **MENTE3** dopo CERV3 e MENTE2.
- **MENTE4** dopo CERV4 e MENTE3.
- **MENTE5** dopo CERV7.
- **MENTE6** dopo CERV2 e MENTE1.
- **MENTE7** dopo CERV5.
- **MENTE8** per ultima.

**Fase 2.**

| Funzione | Criterio |
|---|---|
| Sonde canarino (MC-09, strato 2) | Un cambio di comportamento oltre la soglia statistica apre il periodo di prova entro 24 ore. |
| Controllo di implicazione NLI/MiniCheck sulla voce | Nessuna affermazione della risposta senza appoggio nel pacchetto, su un set di prova curato. |
| QLoRA della voce (MC-16) | L'adattatore passa l'esame d'uscita e migliora lo stile senza perdere prove di identità o sicurezza. |
| Modello MoE 30-35B | Solo se l'owner compra la RAM; entra con l'esame della porta. |

**Fase 3.**

| Funzione | Criterio |
|---|---|
| Addestramento su GPU in affitto (MC-17) | Preventivo approvato, dati cifrati, prova di cancellazione conservata. |
| Speculative cascades | La voce locale risponde da sola quando il modello forte avrebbe detto lo stesso, con un tasso misurato. |
| Trans-LoRA | Un adattatore passa a una base nuova senza riaddestramento completo, superando l'esame. |

## 8. Prove

- **Lavagna:** repository solo-aggiunta e catena di hash (MC-S1).
- **Coordinatore:** indipendenza B2 con adattatori finti (MC-S2); limiti e interruttore (MC-S3); timeout di un organo; scadenza dura con risposta incompleta.
- **Voce:** voci finte che alterano numeri, omettono avvisi o trasformano un rifiuto (MC-S4); regola DM9 (MC-S5).
- **Quote:** prova a proprietà su classe, quota e tetto (MC-S6); passaggio all'API quando l'abbonamento fallisce.
- **Dataset:** prova a proprietà sul curatore (MC-S7).
- **Pannello:** etichette stima/misura e resoconto con campione (MC-S8).
- **Corpo:** banco bloccato sotto l'obiettivo di RAM (MC-S9). Le prove con `llama-bench`, Ollama o processi veri sono segnate `[Trait("Category","Slow")]`.

## 9. Punti aperti (non bloccano la fase 1)

- **Si misurano con MENTE1:** quale modello locale fa da voce; se la RAM del portatile è saldata o ha slot liberi; la velocità reale dei modelli sul PC.
- **Termini Anthropic:** l'uso personale di `claude -p` sull'abbonamento è una zona grigia revocabile. Da riverificare prima di MENTE6, con il ripiego all'API sempre pronto.
- **Nomi dei modelli OpenAI:** la pagina del piano Codex parla di «GPT-6.x», il listino API di `gpt-5.6-*`. Da riverificare prima di MENTE6.
- **Qualità dell'italiano:** quella della voce locale si giudica solo su misure fatte qui.

## 10. Approvazione

Dopo l'approvazione di questo testo:
- la riga di stato diventa «approvata»;
- in `docs/ROADMAP.json` entrano MENTE1…MENTE8 come proposte;
- il piano della fase 1 lo scrive Carlo e lo approva con il revisore.

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-01 | Carlo (coordinatore) | Prima stesura dalla sessione con l'owner. Decisioni DM1-DM16, approccio e sezioni 1-5 approvati in chat. Ricerca in `docs/research/reports/Mente di Carlo multimodello.md`. Nella porta del cervello aggiunta una nota datata sull'addestramento. Testo in attesa di approvazione. Stato: proposed. |
