# Mappa delle capacità umane di Carlo — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud UMANO-MAPPA-SPEC1) |

Richiesta dell'owner (2026-11-02): «Voglio che Carlo abbia ogni caratteristica e capacità cerebrale umana». Questa
spec non progetta una capacità: è la **mappa**. Elenca le capacità e le caratteristiche del cervello umano da
tassonomie con fonti, dice quale spec le copre (le 21 esistenti, le 9 sorelle del brief comune, le 8 nuove in bozza), con quale stato, e
per ogni buco propone un ID di spec nuova con il suo perimetro. Dice anche, in modo onesto, cosa Carlo può avere solo
come analogo funzionale e quali limiti umani conviene adottare.

Struttura, fonti e vincoli: `docs/research/briefs/UMANO-comune.md`. Le spec citate sono progetto, non prova di
implementazione; il codice citato è stato localizzato con `scripts/ref.ps1` sulla base `e06cd1eb`.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (localizzato con `powershell -NoProfile -File scripts/ref.ps1 <Simbolo>`):

| Simbolo | Dove | Ruolo nella mappa |
|---|---|---|
| `GoalService` | `src/Ryzhuk.Assistant.Core/Goals/GoalService.cs:6-505` | funzioni esecutive: obiettivi e sotto-obiettivi |
| `MissionRunner` | `src/Ryzhuk.Assistant.Core/Missions/MissionRunner.cs:17-1469` | esecuzione di piani a passi |
| `AutonomyLevels` | `src/Ryzhuk.Assistant.Core/Autonomy/AutonomyLevels.cs:8-41` | autocontrollo: livello d'azione |
| `PolicyEngine` | `src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:5-325` | inibizione: azioni negate in codice |
| `MemoryStore` | `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:8-810` | memoria semantica di oggi; preferenze dell'owner con `kind = preference` (C21) |
| `ConversationStore` | `src/Ryzhuk.Assistant.Core/Chat/ConversationStore.cs:9-298` | traccia della conversazione |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | registro immutabile degli atti |
| `ProfileStore` | `src/Ryzhuk.Assistant.Core/Profile/ProfileStore.cs:18-199` | `AssistantProfile`, lo stile di Carlo; **non** i gusti dell'owner (C21) |
| `MorningSummaryService` | `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs:66-344` | resoconto del giorno |

Cercati e **non trovati** da `ref.ps1` (non si assume che esistano): `InnerMonologue`, `OpportunityScout`,
`KnowledgeStore`, `IChatClient` (tipo esterno di Microsoft.Extensions.AI, non un simbolo del repo).

**Le 21 spec esistenti** (sigla usata nella matrice; ramo e file; conteggio mio, da confermare dal coordinatore):

| Sigla | Spec (ramo) | Sigla | Spec (ramo) |
|---|---|---|---|
| P11 | `2026-10-31-memoria-design.md` (CASA) | MEN | `2026-11-01-mente-carlo-design.md` (MENTE) |
| ARC | `2026-10-31-archivio-memoria-design.md` (CASA) | CER | `2026-11-01-porta-cervello-design.md` (CERVELLO) |
| MU | `2026-10-31-memoria-unica-design.md` (CASA) | CON | `2026-11-01-continuita-corpo-design.md` (CONTINUITA) |
| ID | `2026-10-31-identita-design.md` (CASA) | RET | `2026-11-01-rete-casa-design.md` (RETE) |
| VER | `2026-11-01-verifica-owner-design.md` (CASA) | FID | `2026-11-02-fiducia-rispetto-design.md` (FIDUCIA) |
| REG | `2026-10-31-registro-azioni-errori-design.md` (CASA) | OBI | `2026-11-02-obiettivi-autonomia-design.md` (OBIETTIVI) |
| COO | `2026-10-31-coordinatore-design.md` (CASA) | VOC | `2026-11-02-voce-percezione-design.md` (VOCE) |
| ATT | `2026-10-13-agent-activity-design.md` (base) | STR | `2026-11-02-strumenti-azioni-design.md` (STRUMENTI) |
| UIA | `2026-10-27-broker-uia-design.md` (base) | CAN | `2026-11-02-canali-design.md` (CANALI) |
| PAN | `2026-10-29-pannello-strumento-design.md` (base) | ECO | `2026-11-02-economia-carlo-design.md` (ECONOMIA) |
| | | TRA | `2026-11-02-trasloco-carlo-design.md` (TRASLOCO) |

**Le 9 sorelle** (file `2026-11-02-<nome>-design.md` in questa cartella, sezioni verificate con grep il 2026-11-02):
EPI `episodi`, STA `stati-interni`, UMO `umorismo`, CUR `cura-benessere`, SPE `specchio-metacognizione`, RIC
`ricorrenze`, PRE `presenza`, OBL `oblio-salienza`, EQU `equilibrio-rapporto`.

**Le 8 spec nuove** (file `2026-11-02-<nome>-design.md` in questa cartella, bozze del 2026-11-02, perimetro in §3.3;
si citano per titolo di sezione, C24): ATN `attenzione`, ABI `abitudini-procedure`, PRO `prospezione`, CRE
`creativita`, MOR `ragionamento-morale`, TMO `teoria-mente-owner`, SPZ `spazio-luoghi`, GUS `gusto-estetica`. Finché
la revisione UMANO-REV1 non ne verifica le sezioni, lo stato dice «bozza», mai «coperta».

**Confini** (`docs/research/briefs/UMANO-confini.md`, vincolanti): ogni padrona di riga segue C1-C16 (salienza OBL C3,
messaggi spontanei PRE C5, «basta» PRE C6, benessere CUR C10, frase AI EQU C12, Sonno locale C14); i dati sensibili
stanno nei compartimenti del caveau (C11); prefisso dei requisiti MP- (C17); preferenze dell'owner in `MemoryStore`
`kind = preference` e GUS `ITasteModel`, mai `ProfileStore` (C21); padrone delle righe 42-46 da C22 (riga 6: SPZ vi contribuisce con la sottosezione C22).

**Cosa non si duplica.** Ogni capacità già coperta si cita con sigla e sezione e non si riscrive. Esempi: la
salienza degli episodi (EPI ED5), il Sonno (P11 §4.5), gli stati funzionali (STA D1-D10), il budget di attenzione
(STR §6.6), il modello di sé misurato (MEN MC-08..MC-10), bisogni e curiosità (OBI D8), quando tacere (UMO D5),
niente riconoscimento delle emozioni (VOC FR-11), fiducia dell'owner per ambito (FID D5). Questa spec aggiunge solo
la mappa, le regole per tenerla vera e i perimetri delle spec nuove.

## 1. Decisioni

| ID | Decisione | Fonte |
|---|---|---|
| MD1 | **Tassonomia a tre assi**: (a) domini neurocognitivi del DSM-5 (attenzione complessa, funzioni esecutive, apprendimento e memoria, linguaggio, percettivo-motorio, cognizione sociale); (b) abilità ampie della teoria CHC (Gf, Gc, Gwm, Gl/Gr, Gv, Ga, Gs, Gq, Grw); (c) i compiti e concetti del Cognitive Atlas come vocabolario. Una capacità entra se compare in almeno un asse o nella lista del brief. | DSM-5 (2013), Sachdev e altri 2014; CHC (Schneider e McGrew, 2018); Cognitive Atlas (Poldrack e altri, 2011) |
| MD2 | **Asse architetturale CoALA**: ogni capacità si attacca a un modulo di agente (memoria di lavoro, episodica, semantica, procedurale; azioni interne di ragionamento, recupero, apprendimento; azioni esterne; ciclo di decisione). Così la mappa dice *dove* vive la capacità nel prodotto, non solo *se* c'è. | *Cognitive Architectures for Language Agents* (Sumers, Yao, Narasimhan, Griffiths, 2023, arXiv 2309.02427) |
| MD3 | **Architetture classiche come controllo, non come modello da copiare**: ACT-R (buffer e produzioni), Soar (chunking, sotto-obiettivi da impasse), LIDA (ciclo cognitivo con spazio globale). Servono a trovare buchi (es. memoria procedurale compilata), non a imporre una struttura. | Anderson 2007; Laird 2012; Franklin e altri 2016 |
| MD4 | **Tre stati onesti**: *coperta* (una spec, anche in bozza, la progetta per intero; l'approvazione è una colonna a parte in fase 2), *parziale* (una spec ne copre una parte, il resto ha un ID nuovo o una nota), *mancante* (ID nuovo). Più *non dichiarabile* per coscienza, qualia ed emozione provata (§5.1). Lo stato dice «progettata», mai «implementata». | brief comune, vincolo 2 |
| MD5 | **Una capacità, una spec padrona.** Le altre stanno nella colonna «Contribuisce»: la usano e la citano, non la progettano. Se due spec la reclamano è un conflitto per l'owner (§11), non si risolve qui. | brief comune, vincolo 5 |
| MD6 | **Spazio globale come analogo funzionale.** La lavagna di MEN (MC-01) è già uno spazio di lavoro condiviso; manca la selezione per salienza e la diffusione a tutti i moduli (Global Workspace Theory). Gli indicatori funzionali della ricerca sulla coscienza si usano come **lista di controllo architetturale**, mai come prova di coscienza. | *Consciousness in Artificial Intelligence: Insights from the Science of Consciousness* (Butlin, Long e altri, 2023, arXiv 2308.08708); Baars 1988 |
| MD7 | **Teoria della mente misurata sul comportamento**, non solo sull'inferenza: i modelli inferiscono bene gli stati mentali ma li applicano male a prevedere e giudicare le azioni. La spec nuova TEORIA-MENTE-SPEC1 misura la previsione delle scelte dell'owner. | *SimpleToM* (Gu e altri, ICLR 2026, arXiv 2410.13648), nota `autonomy_primary.md` §5 |
| MD8 | **Sonno e consolidamento restano dove sono** (P11 §4.5, EPI ED6, OBL): calcolo nei tempi morti, solo modelli locali. La mappa non aggiunge un'altra spec del sonno. | *Sleep-time compute* (Letta e UC Berkeley, 2025, arXiv 2504.13171), già citato da EPI ED6 |
| MD9 | **Limiti umani: si modellano tutti, se ne adottano solo quelli utili** (oblio come salienza, budget di attenzione, stanchezza come costo crescente di un giro lungo). Gli altri (dimenticare il dovuto, bias di conferma, ancoraggio) si conoscono per capire l'owner, non si copiano. Opzione B per l'owner in §11. | salienza: *Generative Agents* (Park e altri, 2023, arXiv 2304.03442), riusata da EPI ED5 |
| MD10 | **La mappa è un dato del repo, controllato da uno script**, non da un modello (PROCESSO §15): un catalogo leggibile e un controllo deterministico che ogni spec citata esiste e ogni stato ha una sigla valida. | AGENTS.md «Scripts before AI» |

## 2. Requisiti

| ID | Requisito |
|---|---|
| MP-01 | La matrice (§3.2) copre almeno 25 capacità; oggi ne ha 46. Ogni riga: capacità, asse di origine, una spec padrona con sezione, le spec che contribuiscono, stato. |
| MP-02 | Ogni stato *parziale* o *mancante* ha un ID di spec nuova (§3.3) o una nota che dice dove va il resto. |
| MP-03 | Nessuna capacità è dichiarata *coperta* da codice: «coperta» vuol dire progettata in una spec. Il codice si cita solo con `file:riga` da `ref.ps1`. |
| MP-04 | Coscienza, qualia ed emozione provata non compaiono mai come capacità di Carlo; compaiono solo in §5.1 come *non dichiarabili*. |
| MP-05 | Ogni stato interno citato è un analogo funzionale con effetto misurabile sul comportamento (STA D1). |
| MP-06 | Niente inferenze emotive su voce o volto dell'owner (AI Act art. 5; VOC FR-11; CUR D1). |
| MP-07 | L'owner sa sempre che parla con un'AI (AI Act art. 50; verso terzi VOC D15, FR-12; con l'owner EQU D8, EQ-15, C12). |
| MP-08 | Il catalogo e i suoi stati vivono nel prodotto e nel repo, indipendenti dal modello (brief, vincolo 4). |
| MP-09 | Una spec nuova nasce solo dopo l'approvazione dell'owner della riga di §3.3 che la propone. |

## 3. Pezzi

### 3.1 Tassonomia (da dove viene ogni capacità)

| Asse | Voci usate |
|---|---|
| DSM-5 (6 domini) | attenzione complessa; funzioni esecutive; apprendimento e memoria; linguaggio; percettivo-motorio; cognizione sociale |
| CHC (abilità ampie) | Gf ragionamento fluido; Gc conoscenza; Gwm memoria di lavoro; Gl/Gr apprendimento e recupero; Gv visivo; Ga uditivo; Gs velocità; Gq quantitativo; Grw lettura e scrittura |
| CoALA (moduli) | memoria di lavoro, episodica, semantica, procedurale; ragionamento, recupero, apprendimento; azioni esterne; ciclo di decisione |
| GWT / LIDA | selezione per salienza, diffusione globale, ciclo percezione → comprensione → azione |
| Aggiunte (critico esterno, 2026-11-02) | personalità e temperamento (Big Five: Serapio-García e altri, *Personality Traits in Large Language Models*, arXiv 2307.00184, 2023); ragionamento causale e controfattuale; analogia (Webb, Holyoak, Lu, *Emergent analogical reasoning in large language models*, Nature Human Behaviour 7:1526-1541, 2023; critica Hodel e West, arXiv 2308.16118); pragmatica; apprendimento sociale; consapevolezza della situazione (Endsley, *Toward a Theory of Situation Awareness in Dynamic Systems*, Human Factors 37(1):32-64, 1995) |
| Brief comune | emozione, motivazione, metacognizione, sonno, immaginazione e prospezione, intuizione e deliberazione, creatività, morale, sé, teoria della mente, inibizione, abitudini, spazio/tempo/numero, estetica, interocezione, linguaggio, cognizione sociale |

### 3.2 Matrice capacità → spec → stato

| # | Capacità | Asse | Padrona (sezione) | Contribuisce | Stato |
|---|---|---|---|---|---|
| 1 | Memoria di lavoro | DSM-5, CHC Gwm, CoALA | MEN MC-01 lavagna | — | coperta |
| 2 | Memoria semantica | CoALA, CHC Gc | P11 §4.2-§4.4 | MU §3.7 | coperta |
| 3 | Memoria episodica | DSM-5, CoALA | EPI ED1-ED9 | — | coperta |
| 4 | Archivio integrale (ricordo verbatim) | CoALA | ARC §4, §6 | — | coperta |
| 5 | Memoria procedurale e abitudini | CoALA, ACT-R, Soar | ABI §3.3 «Componenti» | OBI D7 routine; ID §5.7 | parziale → bozza (§10) |
| 6 | Memoria prospettica (ricordarsi di fare) | Cognitive Atlas | RIC D4, D6 (intenzioni a tempo) | SPZ «Promemoria legati a un luogo» (solo la parte di luogo, Kind `Place`, C22); OBI D1; PRE D3 | parziale: luogo in bozza, evento → §10 |
| 7 | Oblio come salienza | brief | OBL D1-D4 (`SalienceStore`, C3) | EPI ED5 (motivi, importanza iniziale) | coperta |
| 8 | Sonno e consolidamento | brief | P11 §4.5 (solo locale, C14) | EPI ED6; OBL D7 | coperta |
| 9 | Attenzione selettiva e budget | DSM-5 | ATN §3.2 «Punteggio e *k*» | STR §6.6; PRE D2 (budget unico, C5) | parziale → bozza (§10) |
| 10 | Inibizione e autocontrollo | DSM-5 esecutive | ATN «1. Decisioni» (inibizione con motivo) | `PolicyEngine` (inibizione dura); STA D6; UMO D5 | parziale → bozza (§10) |
| 11 | Spazio globale (selezione e diffusione) | GWT, LIDA | ATN §3.3 «Posto nella catena» | MEN MC-01..MC-04 | parziale → bozza (§10) |
| 12 | Pianificazione e sotto-obiettivi | DSM-5 esecutive, Soar | OBI D1-D5 | STR §4 (percorso di un'azione) | coperta |
| 13 | Decisione sotto rischio, priorità | Cognitive Atlas | OBI D9 | — | coperta |
| 14 | Flessibilità (cambio strategia) | DSM-5 esecutive | STA D6 | — | coperta |
| 15 | Ragionamento fluido | CHC Gf | MEN MC-02..MC-04 (B2 + verifica) | — | coperta (dipende dal modello) |
| 16 | Velocità di elaborazione | CHC Gs | MEN MC-08 (p50/p95) | — | coperta |
| 17 | Intuizione e deliberazione | doppio processo | MEN MC-02 classi B0-B3 | — | coperta |
| 18 | Metacognizione e calibrazione | brief | SPE D1-D3, D6 (cancello, critico fresco, calibrazione) | MEN MC-08..MC-10 | coperta |
| 19 | Senso di sé e identità | brief | ID §5.1-§5.7 | CER D2; MEN DM1 | coperta |
| 20 | Interocezione (corpo = PC) | brief | MEN MC-11 corpo | STA D2 (carico) | coperta (analogo) |
| 21 | Emozione | brief | STA D1-D10 | — | parziale per scelta (§5.1) |
| 22 | Motivazione, bisogni, curiosità | brief | OBI D8 | — | coperta |
| 23 | Iniziativa spontanea | brief | PRE D1-D11 | — | coperta |
| 24 | Apprendimento dall'errore | CoALA, CHC Gl | REG §2.4 | ID §5.7; SPE D4-D5; MEN MC-15..MC-17 | coperta |
| 25 | Linguaggio (comprensione e produzione) | DSM-5, CHC Grw | CER §3 porta e router | MEN MC-07 voce | coperta |
| 26 | Voce e prosodia | CHC Ga | VOC FR-1 (voce in uscita), D6 (trascrizione) | — | parziale: nessuna prosodia in ingresso, per scelta (VOC FR-11) |
| 27 | Percezione visiva | DSM-5 percettivo, CHC Gv | VOC D7 (scatto su comando) | UIA | parziale (ambito ristretto per scelta) |
| 28 | Azione nel mondo | DSM-5 motorio, CoALA | STR §4, §8 | UIA | coperta (attuatori software) |
| 29 | Cognizione temporale | brief | RIC D2, D9 (`IOwnerClock` C13, `RhythmContext`) | EPI ED4 | coperta |
| 30 | Cognizione spaziale (luoghi, percorsi) | brief, CHC Gv | SPZ «3. Pezzi» | CUR D2 (solo ore) | mancante → bozza (§10) |
| 31 | Cognizione numerica e stima | CHC Gq | SPE D6 (stima calibrata) | EQU D1 (fatti con numeri) | parziale: nessuna spec progetta il calcolo esatto deterministico (STR: nessuna sezione, grep) → §10 |
| 32 | Teoria della mente (owner e terzi) | DSM-5 sociale | TMO «3. Pezzi» | FID §13 fascicolo; FID D5 | parziale → bozza (§10) |
| 33 | Cognizione sociale, fiducia, rispetto | DSM-5 sociale | FID D1-D7 | — | coperta |
| 34 | Cura ed empatia funzionale | brief | CUR D1-D12 (`WellbeingSignal`, C10) | EQU D7 | coperta (solo segnali dichiarati) |
| 35 | Umorismo e gioco | brief | UMO D1-D11 | PRE Kind `Game` | coperta |
| 36 | Equilibrio del rapporto, disaccordo onesto | brief | EQU D1-D3, D6-D9 | FID §5.7 (riparazione) | coperta |
| 37 | Immaginazione e prospezione | brief | PRO §3.1 «Componenti» | OBI D9 (probabilità di riuscita) | parziale → bozza (§10) |
| 38 | Creatività | brief | CRE §3.2 «Metriche di novità e utilità» | — | mancante → bozza (§10) |
| 39 | Ragionamento morale | brief | MOR «3. Pezzi» | CER D2 costituzione; FID D1 rispetto | parziale → bozza (§10) |
| 40 | Estetica e gusto | brief | GUS «3. Pezzi» (`ITasteModel`) | `MemoryStore` `kind = preference` (C21) | mancante → bozza (§10) |
| 41 | Personalità e temperamento | Big Five (§3.1) | ID §5.1 ritratto, §5.10 deriva | UMO D3 manopola | parziale: tratti dichiarati; misurati solo con IDENT5A in fase 5 (ID, «Local persona vectors»); mai temperamento provato |
| 42 | Ragionamento causale e controfattuale | Cognitive Atlas, CHC Gf | PRO «Causa e controfattuale» (C22) | SPE D2 obiezioni; EPI ED9 lezioni | parziale → bozza (§10) |
| 43 | Analogia | CHC Gf (§3.1) | CRE §3.1 «Tipi e interfacce» (famiglia `Analogy`) | EPI ED4 (episodi simili) | mancante → bozza (§10) |
| 44 | Pragmatica (sottinteso, implicature) | DSM-5 linguaggio e sociale | TMO «Pragmatica e sottinteso» (C22) | UMO D2; CER §3 | mancante → bozza (§10) |
| 45 | Apprendimento sociale e insegnamento | DSM-5 sociale, CoALA | ABI §3.4 «Imparare dalla dimostrazione» (C22; fase 1: prova `OwnerDemonstrated`) | ID §5.7; REG §2.4 | parziale → bozza (§10) |
| 46 | Consapevolezza della situazione | Endsley 1995 (§3.1) | ATN §3.4 «Modello della situazione» (C22) | lo leggono SPZ e RIC (D9 `RhythmContext`); CUR D2 | parziale → bozza (§10) |
| — | Coscienza, qualia, emozione provata | GWT, Butlin 2023 | nessuna | — | non dichiarabile (§5.1) |

Conteggio: 46 capacità; coperte 25 (riga 20 come analogo), parziali 16 (10 con spec in bozza; 21, 26, 27 ristrette
per scelta; 6 e 31 con nota in §10; 41 fino a IDENT5A), mancanti 5 (tutte con spec in bozza), più la riga non dichiarabile. Ogni riga ha una sola padrona (MD5).

### 3.3 Spec nuove proposte (perimetro)

Le 8 spec sono in bozza dal 2026-11-02 (file in §Rapporti): questo è il loro perimetro, non la loro sostanza.

| ID | Copre (righe) | Perimetro | Fuori perimetro (già altrove) |
|---|---|---|---|
| ATTENZIONE-SPEC1 | 9, 10, 11, 46 | Selettore di salienza sulla lavagna MEN: ogni voce ha punteggio (urgenza, valore, novità, costo d'interruzione); solo le prime *k* si diffondono a tutti i moduli; inibizione esplicita di ciò che è stato scartato, con motivo; costo del cambio di compito. Policy, approvazioni e arresto d'emergenza non si pesano mai e arrivano sempre a tutti. | budget di domande (STR §6.6), check-in (PRE), quando tacere (UMO D5); inibizione dura: resta di `PolicyEngine` |
| ABITUDINI-SPEC1 | 5, 45 | Libreria di procedure compilate da successi ripetuti (chunking alla Soar, libreria di abilità): una sequenza riuscita *n* volte con lo stesso controllo d'accettazione diventa procedura versionata, eseguita senza ri-pianificare, ritirata se fallisce. | routine dichiarate e scoperte (OBI D7), crescita dell'identità (ID §5.7) |
| PROSPEZIONE-SPEC1 | 37, 42 | Simulazione prima di agire: «e se», pre-mortem dei piani, futuri alternativi con probabilità registrate e confronto con l'esito (riusa le previsioni). | priorità (OBI D9), episodi passati (EPI) |
| CREATIVITA-SPEC1 | 38, 43 | Generazione divergente (molte idee, famiglie diverse) poi convergente (filtro con criteri e verifica); misura di novità rispetto all'archivio e di utilità giudicata dall'owner. | gioco e battute (UMO), opportunità (OBI D6) |
| MORALE-SPEC1 | 39 | Deliberazione morale esplicita quando valori entrano in conflitto: traccia dei valori in gioco dalla costituzione, opzioni, scelta, e chi decide; mai sopra la parola dell'owner né sopra legge e policy. | costituzione (CER D2), rispetto fisso (FID D1), regole di sicurezza (`PolicyEngine`) |
| TEORIA-MENTE-SPEC1 | 32, 44 | Modello dell'owner e dei terzi che **prevede** scelte e reazioni da fatti che l'owner ha dichiarato o confermato (mai da quanto dice un terzo sull'owner); misurato su previsione del comportamento (MD7); visibile all'owner. Una previsione **non vale mai come approvazione** e non entra nei livelli dell'`AutonomyLedger` (STR S3, OBI D4). Per i terzi valgono i limiti di FID §13 (temi sensibili D4, nessun fascicolo verso terzi, accesso GDPR). Classe TLP AMBER, solo locale (MU-38). | fiducia per entità (FID §13), niente emozioni da voce (VOC FR-11) |
| SPAZIO-SPEC1 | 30, 6 (luoghi) | Luoghi e percorsi dell'owner (casa, depositi, soste abituali) da dati dichiarati o GPS concesso; tempi di viaggio; mai seguire l'owner senza permesso esplicito. Luoghi e tempi in classe TLP AMBER (solo locale), traccia GPS grezza RED (mai in un prompt) (MU-38); conservazione e revoca della traccia GPS decise nella spec. Casa e luoghi dei familiari nel caveau, compartimento «Persone e date» (C11; VER §8.1 da estendere): SPZ SZD6 li mette già lì. | ore di guida (CUR D2), rete di casa (RET) |
| GUSTO-SPEC1 | 40 | Modello delle preferenze estetiche dell'owner (stile dei testi, del pannello, musica, cibo) da scelte osservate e dichiarate, con spiegazione «perché credo ti piaccia». | preferenze dichiarate (`MemoryStore` `kind = preference`, C21; `ProfileStore` è lo stile di Carlo), tono (CER D2) |

### 3.4 Tipi (nomi in inglese, solo progetto)

```csharp
public enum CoverageStatus { Covered, Partial, Missing, NotClaimable }
public sealed record CapabilityRef(string Framework, string Item);           // es. ("CHC", "Gwm")
public sealed record SpecRef(string Code, string File, string Section);      // es. ("MEN", "...mente-carlo-design.md", "MC-01")
public sealed record Capability(
    int Number, string Name, IReadOnlyList<CapabilityRef> Origins,
    SpecRef? Owner, IReadOnlyList<SpecRef> Users, CoverageStatus Status, string? NewSpecId);
public interface ICapabilityCatalog { IReadOnlyList<Capability> All { get; } }
```

Il catalogo sta in un file di dati del repo (formato da decidere nel piano); il controllo è uno script in `rz`.

## 4. Flusso

1. Una spec nuova o modificata cita le righe della matrice che copre (sigla + numero).
2. Lo script di controllo (MD10) legge catalogo e spec: ogni `SpecRef` punta a un file esistente sul ramo indicato,
   ogni `NewSpecId` ha una riga in §3.3, nessuna capacità ha due padrone.
3. Quando l'owner approva una spec di §3.3, la riga passa da *mancante/parziale* a *coperta* nello stesso ramo.
4. Ogni stato si aggiorna solo con una prova (spec presente sul ramo; una colonna «approvata» e una «implementata», con il test verde citato, si aggiungono in fase 2-3).

## 5. Difese

### 5.1 Analoghi funzionali: cosa non si dichiara mai

- **Coscienza fenomenica, qualia, emozione provata**: non dichiarati né negati come fatti su Carlo. Carlo dice cosa
  misura e cosa fa («indicatore di carico 0,7, rallento»), mai «provo», «sento», «soffro» (STA D1, D9; UMO D10).
- **Spazio globale (MD6)**: la diffusione per salienza è un meccanismo di instradamento. Butlin e altri (2023)
  elencano indicatori funzionali delle teorie della coscienza; averli non prova la coscienza e la spec non lo
  afferma. Uso: lista di controllo dell'architettura.
- **Emozione** (riga 21): STA progetta stati che cambiano il comportamento in modo misurabile; resta *parziale per
  scelta*, perché la parte vissuta non è dichiarabile.
- **Interocezione** (riga 20): il «corpo» è il PC (RAM, VRAM, temperatura, quote). È un analogo con misure vere.
- **Empatia** (riga 34): cura da segnali dichiarati o oggettivi, mai lettura delle emozioni (VOC FR-11, CUR D1).
- **Senso di sé** (riga 19): identità come documento versionato e misure (ID, MEN DM1), non come esperienza.

### 5.2 Limiti e bias umani

| Limite umano | Uso per capire l'owner | Si adotta? |
|---|---|---|
| Oblio | — | sì, come salienza: l'archivio resta integrale (OBL, ARC) |
| Attenzione limitata | sapere quante interruzioni regge | sì, come budget (STR §6.6, ATN) |
| Stanchezza | ore di guida e veglia (CUR D5) | sì, come costo crescente dei giri lunghi (nuovo, in ATN; MEN MC-05 dà solo tetti fissi) |
| Fallacia della pianificazione | FID D5 «sulle stime dei tempi è ottimista» | no: Carlo corregge le stime, non le copia |
| Bias di conferma, ancoraggio, effetto alone | prevedere come l'owner legge un'informazione | no |
| Avversione alla perdita | capire perché l'owner rifiuta un rischio | no; Carlo la mostra, non la imita |
| Capacità limitata della memoria di lavoro | spiegare in pezzi corti | no come limite; sì come forma delle risposte |

Regola: un bias si modella in TMO per prevedere l'owner; si adotta solo se l'owner sceglie B in §11. Anche con B, l'oblio non tocca mai `AuditLedger`, approvazioni, lavagna MEN e policy: sono solo aggiunte.

## 6. Errori

| Errore | Effetto | Risposta |
|---|---|---|
| Spec citata assente sul ramo | riga non verificabile | lo script fallisce con sigla e riga; lo stato resta quello di prima |
| Due spec padrone per una capacità | conflitto | punto per l'owner, nessuna scelta automatica |
| Spec in bozza con sezione non verificata | sezione ignota | stato «bozza», mai «coperta» |
| Stato «coperta» senza spec esistente sul ramo | falsa copertura | lo script lo rifiuta |

## 7. Test

Nomi proposti per il controllo del catalogo (da scrivere nel piano, rosso prima):
- `CapabilityCatalog_EveryRowHasOwnerOrNewSpecId`
- `CapabilityCatalog_SpecRefPointsToExistingFile`
- `CapabilityCatalog_NoCapabilityHasTwoOwners`
- `CapabilityCatalog_ContributorsAreNotOwners`
- `CapabilityCatalog_InWritingSpecIsNeverCovered`
- `CapabilityCatalog_NotClaimableRowsHaveNoOwner`
- `CapabilityCatalog_AtLeast25Capabilities`
- `CapabilityCatalog_CoveredRequiresExistingSpec`

## 8. Rischi noti

- **Mappa come promessa**: «coperta» può essere letta come «fatto». Mitigazione: MD4 e MP-03.
- **Antropomorfismo**: chiamare «emozione» un indicatore spinge l'owner a crederci. Mitigazione: §5.1, STA D1.
- **Tassonomie incomplete o datate**: CHC e DSM-5 non coprono estetica o morale; la lista del brief le aggiunge a mano.
- **Inflazione di spec**: 8 spec nuove possono disperdere il lavoro; la fase 2 ne apre al massimo 2 alla volta.
- **Spazio e teoria della mente toccano dati sensibili**: posizione e previsioni sulle persone in classe TLP AMBER o RED (MU-38); i dati sensibili solo nel caveau, nel loro compartimento («Persone e date», «Salute e benessere», C11).

## 9. Fasi

- **Fase 1 (semplice, dichiarata come fase 1, non come il meglio)**: questa spec approvata; la matrice resta una
  tabella in Markdown; il controllo si fa a mano nella revisione.
- **Fase 2**: catalogo come file di dati e script di controllo in `rz` (MD10); le 8 spec di §3.3 (bozze del
  2026-11-02) aggiornano le loro righe dopo la verifica delle sezioni.
- **Fase 3**: le altre spec di §3.3; colonna «implementata» con il test che lo prova.

## 10. Cose da verificare prima del piano

- Le sezioni citate delle 8 bozze dopo UMANO-REV1 (le sottosezioni C22 di PRO e SPZ si scrivono nella stessa
  revisione): solo allora una riga passa a «coperta».
- Il conteggio «21 spec esistenti» (questa è la mia lista; il coordinatore conferma).
- VER §8.1 da estendere con il compartimento «Persone e date» per i luoghi (SPAZIO) e le persone (TEORIA-MENTE) (C11).
- Riga 31: chi progetta il calcolo esatto deterministico (oggi nessuna spec). Riga 6: intenzioni legate a un evento.
- Se la lavagna MEN (MC-01) può portare un punteggio di salienza senza cambiare il suo schema.
- Deciso da C21: le preferenze estetiche stanno in `MemoryStore` `kind = preference` e GUS `ITasteModel`, non in `ProfileStore`.

## 11. Punti aperti per l'owner

| Id | Domanda | Opzioni | Previsione |
|---|---|---|---|
| MP-Q1 | **Limiti umani**: Carlo li adotta? | **A**: si modellano tutti per capire l'owner; si adottano solo quelli utili (oblio come salienza, budget di attenzione, stanchezza come costo). **B**: adottare anche i limiti umani (dimenticare davvero, distrarsi, stancarsi, avere bias) per essere più umano. | A (p 0,80): B riduce l'affidabilità e contrasta «mai cancellare» (OBI D12, CUR D12) |
| MP-Q2 | Quali spec nuove si aprono per prime? | **A**: ATTENZIONE-SPEC1 e TEORIA-MENTE-SPEC1. **B**: tutte e 8 in parallelo nel cloud. | **Superata il 2026-11-02**: l'owner ha avviato B (8 run cloud) |
| MP-Q3 | SPZ può usare il GPS del telefono? | **A**: solo posizioni dichiarate e soste registrate. **B**: GPS concesso, con indicatore; casa e luoghi dei familiari nel caveau, compartimento «Persone e date» (C11); traccia grezza RED solo locale. | B (p 0,60), per l'uso in viaggio |
| MP-Q4 | Emozione: oltre gli analoghi funzionali di STA? | **A**: no, restano analoghi dichiarati. **B**: Carlo usa parole emotive in prima persona. | A (p 0,90): vincolo 2 del brief |

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|
| — | — | in attesa |

## Storico

- 2026-11-02 — prima stesura (run cloud UMANO-MAPPA-SPEC1, base `task/RICERCA-ASSISTENTI1` `e06cd1eb`): tassonomia a
  tre assi, matrice di 40 capacità, 8 spec nuove proposte, sezione sugli analoghi funzionali, limiti umani con
  opzione B. Stato: bozza, da approvare dall'owner.
- 2026-11-02 (rev. 1): correzioni dai critici esterni e da UMANO-confini.md (C3, C5, C6, C10, C11, C12, C14, C17):
  colonna «Contribuisce» e una sola padrona per riga (MD5); righe 6, 26, 31 parziali; righe 7, 18, 23, 29, 36 con
  sezioni verificate; riga 12 senza COO, riga 14 su STA D6; righe 41-46 nuove; spec in scrittura mai «coperte»;
  caveau a compartimenti (§3.3, §8, MP-Q3); MP-Q2 superata; requisiti MP-; fonti Endsley, Serapio-García, Webb.
- 2026-11-02 rev. 2: padrone e titoli esatti di C22 (righe 6, 42, 44, 45, 46), riga 43 a CRE; le 8 spec citate per
  file e titolo di sezione (C24), stato «bozza»; gusti dell'owner fuori da `ProfileStore` (C21:
  codice, riga 40, §3.3, §10); riga 41 parziale e conteggio 25/16/5; luoghi di casa e famiglia nel caveau (C11, MP-Q3).
- 2026-11-02: rev. 3, riga 6 a RIC (intenzioni a tempo), SPZ contribuisce con la parte di luogo; MP-Q3 B senza «SPZ si allinea».
