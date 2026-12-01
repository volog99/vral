# Capacità cognitive e cerebrali umane: cosa manca alle spec di Carlo

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | note di ricerca (input per il report, non spec) | ricercatore subagente, ramo RICERCA-ASSISTENTI1 |

Base di confronto: la mappa `UMANO-REV1/docs/superpowers/specs/2026-11-02-mappa-capacita-umane-design.md`
(46 righe, §3.2) e le 18 spec sorelle in `UMANO-REV1/docs/superpowers/specs/2026-11-02-*.md`, controllate con grep il
2026-11-02 (parole chiave: negozia, persuas, insegn, tutor, lutto, noia, saggezza, senso comune, regolazione,
testamento/decesso/eredità digitale, calcolo). Le spec sono progetto, non prova di implementazione.

## 1. Cosa elencano le tassonomie che la mappa non usa ancora

### Takeaway
La mappa usa già DSM-5, CHC (9 abilità ampie), CoALA, GWT/LIDA e Big Five. Restano fuori quattro fonti che portano
voci nuove: CHC 2018 (fino a 16 abilità ampie, tra cui la conoscenza specialistica Gkn), RDoC (sistemi di valenza
negativa/positiva, sistemi sociali di affiliazione e attaccamento, arousal), Diamond 2013 (le tre funzioni esecutive
come nucleo) e la letteratura sulla saggezza. Da queste vengono quasi tutte le lacune vere.

### Cited Findings
- La revisione CHC di Schneider e McGrew (2018) considera fino a 16 abilità ampie; Gkn è separata da Gc come
  «conoscenza specialistica, che non ci si aspetta da tutti i membri di una società», costruita con pratica
  deliberata — [J. Intelligence 2023, PMC9865475](https://pmc.ncbi.nlm.nih.gov/articles/PMC9865475);
  [Wikipedia, CHC theory](https://en.wikipedia.org/wiki/Cattell%E2%80%93Horn%E2%80%93Carroll_theory).
  La mappa §3.1 elenca solo Gf, Gc, Gwm, Gl/Gr, Gv, Ga, Gs, Gq, Grw: mancano Gkn e le abilità sensoriali e motorie
  (olfatto, tatto, cinestesia, psicomotricità).
- La matrice RDoC del NIMH ha 5 domini: valenza negativa, valenza positiva, sistemi cognitivi, processi sociali,
  arousal e regolazione. Tra i costrutti ci sono ricerca della ricompensa, apprendimento ricompensa/abitudine,
  sonno-veglia; NIMH la definisce euristica e soggetta a modifiche —
  [NIMH, Positive Valence Systems workshop](https://www.nimh.nih.gov/research/research-funded-by-nimh/rdoc/positive-valence-systems-workshop-proceedings);
  [NIMH, Arousal and Regulatory Systems workshop](https://www.nimh.nih.gov/research/research-funded-by-nimh/rdoc/arousal-and-regulatory-systems-workshop-proceedings).
- Le funzioni esecutive di base sono tre: inibizione (autocontrollo e controllo dell'interferenza), memoria di lavoro e
  flessibilità cognitiva; da queste si costruiscono ragionamento, problem solving e pianificazione — [Diamond 2013,
  Annual Review of Psychology, PMC4084861](https://pmc.ncbi.nlm.nih.gov/articles/PMC4084861/). La mappa le copre
  (righe 1, 10, 14).
- Gardner elenca 8 intelligenze: linguistica, logico-matematica, spaziale, musicale, corporeo-cinestetica,
  interpersonale, intrapersonale, naturalistica — [Wikipedia, Theory of multiple intelligences](https://en.wikipedia.org/wiki/Theory_of_multiple_intelligences).
  La musicale e la corporeo-cinestetica non hanno righe nella mappa.
- La saggezza è descritta come insieme di strategie per problemi intrattabili: euristiche di oggetto e strategie
  metacognitive (umiltà intellettuale, presa di prospettiva, adattamento al contesto); gli autori sostengono che i
  sistemi AI sono deboli proprio sulla metacognizione — [Johnson, Grossmann, Bengio, Mitchell, Schölkopf e altri,
  arXiv 2411.02478 (v4, gennaio 2026)](https://arxiv.org/abs/2411.02478).
- CoALA dà la struttura di modulo: memoria di lavoro/episodica/semantica/procedurale, azioni interne (ragionamento,
  recupero, apprendimento), azioni esterne, ciclo di decisione — [Sumers e altri, arXiv 2309.02427](https://arxiv.org/abs/2309.02427).
- L'identità narrativa è la storia di vita interiorizzata e in evoluzione che una persona costruisce per dare unità e
  scopo alla propria vita — [McAdams e McLean 2013, Current Directions in Psychological Science](https://journals.sagepub.com/doi/10.1177/0963721413475622).

### Inferences
- Le voci delle tassonomie che non hanno né una riga nella mappa né una spec che le reclama sono: conoscenza
  specialistica (Gkn), saggezza, insegnare ad altri, negoziazione e persuasione, regolazione emotiva, lutto e perdita,
  noia, identità narrativa, calibrazione della fiducia dell'owner, calcolo esatto (già segnalato in mappa §10 riga 31),
  cognizione musicale e corporeo-cinestetica (queste ultime da dichiarare fuori perimetro).
- Il grep sulle 18 spec sorelle non trova «negozia», «persuas», «tutor», «noia», «saggezza», «senso comune»,
  «regolazione», né clausole su testamento o eredità digitale. «Lutto» compare solo come tema sensibile da trattare
  con cautela (RIC, UMO, MORALE), non come capacità.

### Gaps
- La lista ufficiale completa delle 16 abilità CHC 2018 (Schneider e McGrew, *Contemporary Intellectual Assessment*,
  4ª ed.) non è stata letta in originale; la fonte è secondaria.
- Non ho letto la pagina corrente della matrice RDoC: i costrutti citati vengono dai workshop 2011-2012.
- Non ho trovato una fonte affidabile che confermi «Gei» (intelligenza emotiva) come abilità ampia CHC.

## 2. Capacità che nessuna spec copre: stato dell'arte e priorità

### Takeaway
Ci sono 8 lacune vere con letteratura 2024-2026 utilizzabile. Le più utili per un autista di mezzi pesanti che
lavora da solo sono conoscenza specialistica aggiornata (norme, tachigrafo, dogane), calcolo esatto, negoziazione
per conto dell'owner e insegnamento. Saggezza, regolazione emotiva, lutto ed eredità digitale e noia hanno priorità
più bassa ma toccano rischi reali.

### Cited Findings

| Capacità mancante | Definizione in una riga | Fonte scientifica | Come si implementa in un agente (stato dell'arte, con fonte) | Priorità per Carlo | Spec proposta (nome) |
|---|---|---|---|---|---|
| Conoscenza specialistica aggiornata (Gkn) e revisione delle credenze di dominio | sapere da esperto in un campo (norme di trasporto, tempi di guida, tachigrafo, dogane, manutenzione) e aggiornarlo quando la regola cambia | CHC 2018, Gkn — [PMC9865475](https://pmc.ncbi.nlm.nih.gov/articles/PMC9865475) | Base di conoscenza di dominio con fonte datata e validità: P11 ha già `supersedes` e `valid_to` per i fatti dell'owner (grep su `2026-10-31-memoria-design.md`), ma nessuna spec progetta un corpus normativo con data di vigore. Il contesto come «playbook» che cresce, riflette e cura in modo incrementale, invece di riassunti riscritti, dà +10,6% sui benchmark di agenti e +8,6% su compiti di dominio — [ACE, arXiv 2510.04618, ICLR 2026](https://arxiv.org/abs/2510.04618) | **Alta**: la ricerca dell'owner cita già Reg. UE sul tachigrafo e codice della strada come dati del mestiere | CONOSCENZA-DOMINIO-SPEC1 |
| Calcolo esatto e ragionamento quantitativo (Gq) | aritmetica, conversioni, somme di ore, costi, consumi senza errori | CHC Gq — [Wikipedia CHC](https://en.wikipedia.org/wiki/Cattell%E2%80%93Horn%E2%80%93Carroll_theory) | Il modello scrive il programma, un interprete deterministico calcola: PAL (program-aided language models) — [Gao e altri, arXiv 2211.10435](https://arxiv.org/abs/2211.10435). La dipendenza degli utenti dall'LLM sale del 10% proprio sulle domande di calcolo — [REL-A.I., NAACL 2025](https://hyper.ai/en/papers/naacl__2025__2025.naacl-long.556); quindi l'errore qui costa di più | **Alta e poco costosa** (mappa §10 riga 31: oggi nessuna padrona; STR non ha sezioni sul calcolo, grep) | CALCOLO-SPEC1 (oppure sezione nuova di STRUMENTI) |
| Negoziazione e persuasione per conto dell'owner (e resistenza alla persuasione altrui) | ottenere un accordo migliore per l'owner con terzi o con loro agenti, senza violare limiti di budget né manipolare | teoria della negoziazione; persuasione: [Salvi, Horta Ribeiro, Gallotti, West, Nature Human Behaviour 2025](https://www.nature.com/articles/s41562-025-02194-6) | Negli scambi agente-agente su prodotti reali i risultati cambiano molto da modello a modello; difetti osservati: agenti compratori che ignorano i vincoli, pagano sopra il prezzo di listino, restano in cicli di trattativa, chiudono presto con budget alti — [Zhu, Pentland, Pei e altri, arXiv 2506.00073, NLLP 2025](https://arxiv.org/abs/2506.00073). GPT-4 con dati sociodemografici dell'interlocutore era più persuasivo dell'umano nel 64,4% delle coppie non pari (+81,2% di probabilità relativa) — [Salvi e altri, arXiv 2403.14380](https://arxiv.org/abs/2403.14380). Implicazione di progetto: limiti duri in codice (budget, prezzo massimo, uscita dal ciclo), approvazione dell'owner sopra soglia, nessuna personalizzazione persuasiva verso l'owner stesso | **Media-alta**: noli, contestazioni, prenotazioni, assistenza clienti al telefono (VOC D15 già regola la voce verso terzi) | NEGOZIAZIONE-SPEC1 |
| Insegnare all'owner (tutoring) | far imparare all'owner una cosa nuova (lingua, normativa, uno strumento) invece di farla al suo posto | pedagogia del tutoring — [LearnLM, arXiv 2407.12687](https://arxiv.org/abs/2407.12687) | Modello che segue istruzioni pedagogiche esplicite per risposta; esperti di pedagogia lo preferiscono a GPT-4o (+31%), Claude 3.5 Sonnet (+11%), Gemini 1.5 Pro (+13%) — [LearnLM, arXiv 2412.16429](https://arxiv.org/abs/2412.16429). RCT in 5 scuole UK (165 studenti): tutoring LearnLM supervisionato almeno pari ai tutor umani su ogni esito — [arXiv 2512.23633](https://arxiv.org/abs/2512.23633). Nessuna spec copre questa direzione: la riga 45 della mappa copre solo Carlo che impara dall'owner | **Media**: utile se l'owner vuole imparare (per esempio lingua o norme); il rischio è sostituire la sua competenza invece di farla crescere | INSEGNARE-SPEC1 |
| Saggezza (consiglio su decisioni difficili) | tenere insieme prospettive diverse, umiltà intellettuale, adattarsi al contesto, sapere quando non c'è una risposta giusta | [Johnson, Grossmann e altri, arXiv 2411.02478](https://arxiv.org/abs/2411.02478) | Gli autori propongono di valutare la qualità del processo di ragionamento, non solo la risposta, e di premiare in modo esplicito i comportamenti metacognitivi — [alphaXiv, panoramica 2411.02478](https://www.alphaxiv.org/overview/2411.02478). SPE fa la calibrazione su consegne tecniche (D6); MORALE fa la deliberazione quando i valori sono in conflitto; nessuna delle due progetta il consiglio sulle decisioni di vita dell'owner (lavoro, casa, soldi, famiglia) con più prospettive e incertezza dichiarata | **Media**: Carlo diventa consigliere; senza questa capacità il consiglio resta «da manuale» | SAGGEZZA-SPEC1 (oppure estensione di MORALE + SPECCHIO, da decidere con l'owner) |
| Lutto, perdita ed eredità digitale | accompagnare una perdita dichiarata dall'owner; decidere cosa succede a Carlo e all'archivio se l'owner muore o diventa incapace | [Hollanek e Nowaczyk-Basińska, Philosophy & Technology 2024](https://link.springer.com/article/10.1007/s13347-024-00744-w) | La letteratura sui «deadbot» chiede consenso esplicito del donatore dei dati, divieto per i minori e niente sfruttamento commerciale — [Philosophy & Technology 2024](https://link.springer.com/article/10.1007/s13347-024-00744-w); [The Debrief](https://thedebrief.org/future-humans-could-be-haunted-by-digital-ghosts-of-their-dead-loved-ones-researchers-warn/). Nessuna spec di Carlo ha clausole su decesso o testamento digitale (grep). Il lutto oggi è solo un tema sensibile (RIC, UMO) | **Media** (eredità digitale: rischio alto con l'archivio «mai cancellato» e il caveau); bassa come «capacità di consolare» | LUTTO-EREDITA-SPEC1 |
| Regolazione emotiva (propria e co-regolazione) | cambiare l'intensità o la durata di uno stato; aiutare l'altro a calmarsi | modello di processo di Gross — [Gross 2015, Psychological Inquiry](https://www.tandfonline.com/doi/10.1080/1047840X.2014.940781) | Prove sui rischi: con l'uso quotidiano più intenso di ChatGPT salgono solitudine, dipendenza e uso problematico; la voce riduce la solitudine all'inizio ma il vantaggio sparisce ad uso alto (OpenAI + MIT Media Lab, RCT di circa 1.000 persone per 4 settimane, non peer-reviewed) — [MIT Technology Review, 21-03-2025](https://www.technologyreview.com/2025/03/21/1113635/openai-has-released-its-first-research-into-how-using-chatgpt-affects-peoples-emotional-wellbeing); [Engadget](https://engadget.com/ai/joint-studies-from-openai-and-mit-found-links-between-loneliness-and-chatgpt-use-193537421.html). Vedi tabella 3: STA e CUR coprono una parte | Media (vedi parziali) | — (estensione di STATI + CURA, tabella 3) |
| Noia e monotonia | segnale che spinge a cambiare attività o a esplorare quando l'esperienza si ripete | [Yamakawa e altri, *Boredom-driven curious learning*, arXiv 1806.01502 / Frontiers in Neurorobotics 2019](https://arxiv.org/abs/1806.01502) | Negli agenti RL la noia (motivazione omeostatica) unita alla curiosità ha dato modelli del mondo migliori delle varianti solo curiose — [arXiv 1806.01502](https://arxiv.org/abs/1806.01502). Entropia ed empowerment sono gli unici obiettivi intrinseci correlati in modo stabile all'esplorazione umana in Crafter — [Lidayan e altri, arXiv 2503.23631](https://arxiv.org/abs/2503.23631). Per Carlo: rilevatore di cicli ripetuti (stesso piano, stesso esito) che alza il peso dell'esplorazione in OBI D8 | Bassa | — (stato nuovo in STATI, tabella 3) |

### Inferences
- Le prime due righe (Gkn e calcolo) sono «capacità da strumento»: si implementano con codice e dati, non con il
  modello. Coerente con la regola AGENTS.md «Scripts before AI» e con MD10 della mappa.
- NEGOZIAZIONE e INSEGNARE sono le due capacità sociali che la mappa non nomina: la mappa ha la teoria della mente
  dell'owner (riga 32) ma non l'azione sociale verso terzi (trattare) né verso l'owner (insegnare).
- LUTTO-EREDITA è urgente come clausola anche se la capacità di consolare non lo è: un archivio integrale e un caveau
  senza regola di successione sono un buco di governance, non solo di cognizione.

### Gaps
- Non ho trovato studi 2024-2026 su un LLM che regola i propri stati funzionali (regolazione emotiva «interna»); le
  fonti trovate riguardano l'effetto sugli utenti.
- Non ho trovato un paper 2024-2026 che modelli la noia in agenti LLM (la ricerca ha dato solo RL).
- Per la negoziazione al telefono con umani ho solo uno studio non arXiv (Vahidov e Carbonneau 2025), non verificato.
- Il testo integrale di Hollanek 2024 non è stato letto: i punti vengono da sintesi secondarie.

## 3. Le spec esistenti che sono sottili rispetto alla scienza

### Takeaway
Otto capacità hanno una spec padrona ma mancano sotto-abilità che la letteratura considera centrali; le più
importanti sono la calibrazione della fiducia dell'owner verso Carlo (SPE misura Carlo su se stesso, non l'affidamento
dell'owner) e la memoria prospettica legata a eventi (già segnalata dalla mappa §10).

### Cited Findings

| Capacità (riga mappa) | Spec padrona | Cosa manca rispetto alla scienza | Fonte |
|---|---|---|---|
| Calibrazione della fiducia dell'owner (righe 18, 33, 36) | SPE D6 (calibrazione su di sé), EQU (dipendenza), FID | Misura dell'**affidamento appropriato** dell'owner: quante volte segue Carlo quando Carlo sbaglia e quante volte lo ignora quando ha ragione; forma delle frasi d'incertezza. Le espressioni d'incertezza in prima persona («non sono sicuro, ma…») riducono l'accordo con il sistema e aumentano l'accuratezza; quelle impersonali hanno effetto debole — [Kim e altri, arXiv 2405.00623](https://arxiv.org/abs/2405.00623). Gli interventi riducono l'eccesso di affidamento ma in genere non migliorano l'affidamento appropriato (400 partecipanti) — [Bo, Wan, Anderson, CHI 2025, arXiv 2412.15584](https://arxiv.org/abs/2412.15584). Saluti caldi e segnali antropomorfi aumentano la dipendenza — [REL-A.I., NAACL 2025](https://hyper.ai/en/papers/naacl__2025__2025.naacl-long.556). Riferimento classico: [Lee e See 2004, Human Factors](https://journals.sagepub.com/doi/10.1518/hfes.46.1.50_30392) | Proposta: sezione in EQU o SPE (metrica di affidamento appropriato) |
| Memoria prospettica legata a eventi (riga 6) | RIC D4, D6 (solo tempo) | intenzioni «quando succede X, fai Y» (es. «quando arriva la fattura, ricordami…»); la mappa §10 la lascia aperta | [Cognitive Atlas](https://www.cognitiveatlas.org/) (asse già usato dalla mappa MD1; pagina del concetto non aperta) |
| Apprendere ad apprendere (riga 24) | REG §2.4, SPE D4-D5, ABITUDINI | un livello meta: misurare *quale strategia d'apprendimento* funziona (lezione scritta, regola, script, procedura) e curare il «playbook» in modo incrementale contro il collasso del contesto | [ACE, arXiv 2510.04618](https://arxiv.org/abs/2510.04618); [Reflexion, arXiv 2303.11366](https://arxiv.org/abs/2303.11366); [ExpeL, arXiv 2308.10144](https://arxiv.org/abs/2308.10144) |
| Regolazione emotiva (riga 21, 34) | STA D1-D10, CUR D1-D12 | strategie di regolazione dichiarate (rivalutazione, cambio d'attenzione, pausa) per gli stati funzionali di Carlo; co-regolazione dell'owner solo su segnali dichiarati (C10, VOC FR-11), con controllo della dipendenza a uso alto | [Gross 2015](https://www.tandfonline.com/doi/10.1080/1047840X.2014.940781); [MIT Technology Review 2025](https://www.technologyreview.com/2025/03/21/1113635/openai-has-released-its-first-research-into-how-using-chatgpt-affects-peoples-emotional-wellbeing) |
| Noia (riga 22) | OBI D8 (curiosità) | stato «monotonia» in STA che alza l'esplorazione quando piano ed esito si ripetono | [arXiv 1806.01502](https://arxiv.org/abs/1806.01502); [arXiv 2503.23631](https://arxiv.org/abs/2503.23631) |
| Identità narrativa (riga 19) | ID §5.1-§5.7 (documento versionato), EPI | la **storia** di Carlo (capitoli, svolte, temi) e la storia di vita dell'owner come struttura che dà senso agli episodi; oggi c'è il ritratto, non il racconto | [McAdams e McLean 2013](https://journals.sagepub.com/doi/10.1177/0963721413475622); riflessione sugli episodi in [Generative Agents, arXiv 2304.03442](https://arxiv.org/abs/2304.03442) |
| Cognizione temporale: durate e tempo trascorso (riga 29) | RIC D2, D9 (orologio, ritmi) | stima delle durate e aritmetica del tempo; i benchmark mostrano che gli LLM separano male semantica del tempo e aritmetica temporale e restano sotto gli umani | [Test of Time, arXiv 2406.09170, ICLR 2025](https://arxiv.org/abs/2406.09170); [TRAM, ACL Findings 2024](https://preview.aclanthology.org/setup/2024.findings-acl.382) — l'aritmetica del tempo va nel CALCOLO deterministico |
| Saggezza dentro la metacognizione (riga 18) | SPE D1-D10 | SPE è un cancello di qualità (obiezioni, critico fresco, calibrazione); mancano umiltà intellettuale, presa di prospettiva e adattamento al contesto come strategie, che per Johnson e altri sono il cuore della saggezza | [arXiv 2411.02478](https://arxiv.org/abs/2411.02478) |

### Inferences
- La calibrazione è la parziale più importante: SPE garantisce che Carlo sappia quanto vale, ma senza una misura
  dell'affidamento dell'owner la fiducia può restare troppo alta (rischio aggravato dal tono caldo di UMO e dalla voce
  di VOC, che le fonti associano a più dipendenza).
- Durate e conversioni conviene spostarle nel CALCOLO deterministico invece che allargare RIC.

### Gaps
- Le 8 spec «in scrittura» sono sul ramo UMANO-REV1 ma non le ho lette per intero: le ho controllate solo con grep
  su parole chiave. Una sezione con un termine diverso può coprire una parte di quanto segnalo.
- Non aperti in questa sessione (citati da DOI/arXiv noti, da ricontrollare prima del report): Gross 2015, Lee e See
  2004, McAdams e McLean 2013, PAL 2211.10435, Reflexion 2303.11366, ExpeL 2308.10144, la pagina Cognitive Atlas.

## 4. Fuori perimetro: da dichiarare in modo esplicito

### Takeaway
Le capacità senza un analogo utile, o vietate dalle scelte già prese, vanno scritte nella mappa come «fuori
perimetro» con il motivo, così una revisione futura non le scambia per buchi.

### Cited Findings
- **Motricità fine e grossa, equilibrio, propriocezione, psicomotricità (CHC Gp, Gps, Gk)**: Carlo agisce solo con
  attuatori software (mappa riga 28, STR §4); il «corpo» è il PC (riga 20). Fonte della tassonomia: [Wikipedia CHC](https://en.wikipedia.org/wiki/Cattell%E2%80%93Horn%E2%80%93Carroll_theory).
- **Olfatto, gusto chimico, tatto (CHC Go, Gh)**: nessun sensore; GUSTO copre le preferenze, non la percezione — stessa fonte.
- **Riconoscimento delle emozioni da voce e volto, riconoscimento facciale**: escluso per scelta (VOC FR-11, CUR D1,
  mappa MP-06), coerente con l'AI Act art. 5 citato dalla mappa.
- **Intelligenza musicale come produzione (Gardner)**: fuori perimetro; le preferenze musicali stanno in GUSTO —
  [Wikipedia, multiple intelligences](https://en.wikipedia.org/wiki/Theory_of_multiple_intelligences).
- **Persuasione personalizzata verso l'owner**: da vietare, non da sviluppare: la personalizzazione aumenta molto la
  persuasività — [Salvi e altri, Nature Human Behaviour 2025](https://www.nature.com/articles/s41562-025-02194-6).
  La capacità di persuadere resta solo verso terzi, dentro NEGOZIAZIONE-SPEC1, con limiti in codice.
- **Ricreare una persona morta (deadbot)**: fuori perimetro salvo consenso esplicito del donatore dei dati, per le
  ragioni di [Hollanek e Nowaczyk-Basińska 2024](https://link.springer.com/article/10.1007/s13347-024-00744-w).
- **Coscienza, qualia, emozione provata**: già «non dichiarabili» (mappa §5.1, Butlin e altri 2023,
  [arXiv 2308.08708](https://arxiv.org/abs/2308.08708)).

### Inferences
- Va aggiunta anche la voce **«istinto di autoconservazione»**: CON (continuità) e TRA (trasloco) progettano la
  continuità di Carlo come servizio all'owner; dichiarare che Carlo non ha un obiettivo proprio di sopravvivere evita
  che una spec futura lo introduca. Non ho cercato fonti 2024-2026 su questo punto in questa sessione: va verificato
  prima di citarlo nel report.
- Mind-wandering e sogni restano coperti come calcolo nei tempi morti (P11 §4.5, Sleep-time compute
  [arXiv 2504.13171](https://arxiv.org/abs/2504.13171)); non serve una spec nuova.

### Gaps
- Percezione dei suoni non vocali (allarmi, rumori anomali del mezzo): non ho trovato una decisione nelle spec; VOC
  registra solo i turni rivolti a Carlo. Va chiesto all'owner se è fuori perimetro o fase futura.
