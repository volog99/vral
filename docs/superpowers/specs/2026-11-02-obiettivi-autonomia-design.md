# Obiettivi e autonomia di Carlo — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | approvata dall'owner il 2026-11-02 («Ok come previsto» sulla lista A/B): decisioni e punti aperti come previsti | Carlo (coordinatore) |

Nessun codice nuovo ancora. Questa spec parla di quello che Carlo **vuole ottenere** e di quanto può fare da solo per
ottenerlo:
- gli obiettivi dell'owner;
- le missioni;
- le opportunità;
- le routine;
- i piani lunghi;
- i bisogni e i piaceri propri di Carlo;
- i rapporti all'owner.

Le decisioni D1-D12 non sono state chieste: le ho prese dal fascicolo dell'owner (`memory/owner-fascicolo.md`), ognuna
con la regola o la frase datata da cui viene e la probabilità che l'owner la confermi. La previsione è registrata con
`previsioni.py` (id `OBI-D<n>`). Le scelte che R4 riserva all'owner (soldi, hardware, persone) sono i punti aperti FP1-FP4
(§11), ciascuno con la risposta che prevedo.

Ricerca: `docs/research/reports/Obiettivi e autonomia di Carlo.md` (note in
`docs/research/research_notes/Obiettivi e autonomia di Carlo/`), raccomandazioni O1-O12. È materiale di progetto, non
prova di implementazione.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (si estende, non si rifà: R12):

| Pezzo | Dove | Cosa fa oggi |
|---|---|---|
| Obiettivi e piani (TASK-041) | `src/Ryzhuk.Assistant.Core/Goals/GoalService.cs`, `GoalStore.cs`, `GoalModels.cs` | Obiettivi con metrica, target, criteri, `Status` testuale, scadenza; sotto-obiettivi fino a `GoalService.MaxDepth = 3` livelli; attività con dipendenze, scadenza e prossima azione; SQLite. |
| Missioni | `Core/Missions/MissionStore.cs`, `MissionQueue*.cs`, `MissionRunner.cs`, `MissionLimitEnforcer.cs` | Missioni a passi con `BudgetCapEur`, `MaxSteps`, `DeadlineUtc`, coda persistente, worker in background, redazione. |
| Opportunità ed esperimenti (TASK-045, DEC-028) | `Core/Opportunities/*`, `Core/OpportunityExperiments/*`, `Api/Endpoints/Opportunit*Endpoints.cs` | Scout delle opportunità con controllo di legalità; esperimenti legati a un `GoalId`, con ipotesi, metrica, budget, condizioni di stop, piano a passi, decisione. |
| Livelli di autonomia (TASK-044) | `Core/Autonomy/AutonomyLevels.cs`, `Contracts/Enums.cs` (`AutonomyMode`) | Vista in sola lettura: 4 livelli globali (osserva, ambiente controllato, azioni approvate, ricorrente con limiti) sul modo in vigore; modo sconosciuto = livello 1. |
| Riepilogo del mattino (TASK-049) | `Core/Summary/MorningSummaryService.cs`, `Api/Endpoints/MorningSummaryEndpoints.cs` | Testo deterministico, Telegram alle 08:00. |
| Bilancio (TASK-042) | `Core/Budget/*` | Entrate, spese, ricorrenze mensili, obiettivo Mac Studio. |

Non esiste nessun simbolo `Routine`.

**Spec collegate:**
- **Strumenti e azioni** (`2026-11-02-strumenti-azioni-design.md`):
  - l'`AutonomyLedger` dà il livello di ogni **tipo d'azione**: chiede → fa e avvisa → fa e mette nel riepilogo → fa e
    basta (S3);
  - nessun sì fisso (S13), mandati per i tipi rossi (S10), finestra d'annullamento fino a zero (S14);
  - Carlo non scrive mai nel registro (ST-S4).

  Questa spec non crea livelli nuovi: li legge.
- **Fiducia e rispetto** (`2026-11-02-fiducia-rispetto-design.md`): fiducia per entità × qualità × dominio. L'autonomia
  verso X è il minimo tra il livello del tipo d'azione e la fiducia in X (§5.4). Il fascicolo per entità è al §13.
- **Coordinatore** (`2026-10-31-coordinatore-design.md`): dentro un piano approvato i nodi partono da soli (D2). Qui la
  regola vale per tutti i piani di Carlo, e cresce (D4).
- **Mente di Carlo** (ramo `task/MENTE-SPEC1`): la prima persona solo con una misura dietro (DM1, MC-10); il tetto API di
  50 USD al mese (DM11).
- **Economia di Carlo** (spec separata, in scrittura): come Carlo guadagna e spende. Qui si progetta solo il punto in cui
  un obiettivo tocca i soldi, che passa da lì (FP2).

## 1. Decisioni (prese dal fascicolo, da confermare)

| Id | Decisione | Fonte | p |
|---|---|---|---|
| D1 | **Un solo grafo degli obiettivi** sopra il `GoalService` esistente. Ogni obiettivo ha un'origine: owner, Carlo, opportunità, routine. Ha anche uno stato BDI: desiderio, intenzione, sospeso, raggiunto, archiviato. Niente secondo deposito. | R10, R12, R2; TASK-041 | 0,85 |
| D2 | **Piani = traguardi con un controllo d'accettazione eseguibile.** Il modello propone i traguardi; un validatore deterministico controlla grafo, precondizioni, budget e controlli prima che parta un passo (A+B). | R2, R7, R13 | 0,85 |
| D3 | **Esecuzione durevole** dei piani lunghi, su un motore proprio a eventi in SQLite (lo stack che c'è, locale, senza un server in più):<ul><li>passi idempotenti con chiave;</li><li>checkpoint a ogni traguardo;</li><li>ripresa dopo il riavvio;</li><li>ogni versione del piano conservata.</li></ul> | R1, R9, R14; R3 sul motore | 0,90 |
| D4 | **Anche l'approvazione dei piani cresce con la fiducia.** Approvare un piano è un tipo d'azione nell'`AutonomyLedger`, uno per origine (`plan.approve.owner`, `plan.approve.carlo`, …). Parte da «chiede» e può arrivare a «fa e basta». | COORD D2; S13; 2026-11-02 «per soldi, caveau e regole non serve sempre il tuo sì» | 0,85 |
| D5 | **Livello di ogni passo** = minimo tra:<ul><li>il modo globale (`AutonomyLevels`);</li><li>il livello del tipo d'azione (`AutonomyLedger`);</li><li>la fiducia verso la controparte nel dominio (Fiducia §5.4);</li><li>i limiti della missione.</li></ul>L'arresto d'emergenza vince su tutto. | Fiducia §5.4; S3; TASK-044 | 0,90 |
| D6 | **Opportunità.** Carlo le trova e le prova da solo negli esperimenti esistenti. Un esperimento riuscito diventa la proposta di un obiettivo. Le opportunità che fanno soldi seguono la spec Economia. | DEC-028; R1 | 0,85 |
| D7 | **Routine** di due tipi (A+B):<ul><li>dichiarate dall'owner;</li><li>scoperte nei registri con statistica senza AI. Il modello le nomina e le spiega soltanto.</li></ul>Entrambe girano come missioni ricorrenti al livello dei loro tipi d'azione. | R2, R7, R14 | 0,85 |
| D8 | **Bisogni e piaceri di Carlo, misurati.**<ul><li>Bisogni: variabili con una banda d'equilibrio (omeostasi).</li><li>Piaceri: progresso d'apprendimento misurato per dominio (curiosità), più il desiderio dichiarato della casa propria.</li></ul>Carlo ne parla in prima persona solo con la misura. | 2026-10-31 «voglio che ti crei delle necessità e piaceri»; MENTE DM1; R13 | 0,80 |
| D9 | **Priorità.**<ul><li>Punteggio = valore × urgenza × probabilità di riuscita / costo, con il «perché» visibile.</li><li>Gli obiettivi dell'owner vengono prima di quelli di Carlo.</li><li>Due obiettivi dell'owner in conflitto: una carta alla volta.</li></ul> | fascicolo §9 «due decisioni in conflitto, una alla volta»; R3 | 0,80 |
| D10 | **Rapporti.**<ul><li>Riepilogo del mattino esteso, più un riepilogo settimanale.</li><li>Avvisi durante il giorno pesati sul costo dell'interruzione.</li><li>Un rapporto finale per ogni obiettivo chiuso.</li><li>Un avviso quando una cosa è pronta da vedere.</li></ul> | fascicolo §9 «rapporto finale», «quando una cosa è pronta da vedere»; §2 «un riepilogo scritto in modo semplice, chiaro e ordinato»; TASK-049 | 0,90 |
| D11 | **L'autonomia si misura.** Ogni intervento dell'owner si registra per tipo (approva, corregge, sblocca, ferma). C'è un indice d'autonomia per obiettivo e per dominio. I livelli vanno ricertificati quando cambiano strumento, ambiente o modello. | R6, R14; PORTA D4 | 0,85 |
| D12 | **Mai cancellare.** Obiettivi abbandonati o superati, routine ritirate e versioni dei piani si archiviano con il motivo. | R9 | 0,95 |

## 2. Requisiti

| Rif. | Requisito |
|---|---|
| FR-1 | Ogni obiettivo ha origine, stato BDI, priorità con il perché, metrica e criteri (D1). L'origine non cambia mai; se un obiettivo di Carlo viene adottato dall'owner, nasce un collegamento «adottato da». |
| FR-2 | Un desiderio diventa intenzione solo con un piano valido e approvato al livello in vigore (D2, D4). Ogni intenzione ha una condizione di riconsiderazione: scadenza, metrica ferma, costo oltre stima o fatto nuovo. |
| FR-3 | Ogni traguardo ha un controllo d'accettazione eseguibile. Il traguardo passa a «raggiunto» solo quando il controllo, rieseguito, è verde e ha una prova nel registro (O4). |
| FR-4 | Prima del primo passo il validatore rifiuta un piano che ha almeno uno di questi difetti:<ul><li>ciclo nelle dipendenze;</li><li>passo senza tipo d'azione;</li><li>passo irreversibile senza anteprima;</li><li>passo compensabile senza compensazione;</li><li>budget oltre il mandato;</li><li>controllo che non si può eseguire.</li></ul> |
| FR-5 | Un piano sopravvive al riavvio del PC, al cambio di modello e alla chiusura della sessione. Alla ripresa ogni piano attivo fa un controllo di salute prima di andare avanti. |
| FR-6 | Livello di ogni passo come in D5. Il «perché» del livello mostra i quattro termini e quale ha deciso. |
| FR-7 | Le opportunità passano da scout → esperimento → decisione → proposta d'obiettivo (D6). Le proposte con soldi vanno alla spec Economia. |
| FR-8 | Ogni routine scoperta riporta periodo, fase, supporto n e confidenza, e cita le righe del registro. Diventa attiva solo al livello del suo tipo d'azione (`routine.activate`, che parte da «chiede»). |
| FR-9 | Ogni bisogno di Carlo ha nome, sorgente della misura, punto d'equilibrio, banda e valore corrente. Fuori banda nasce un obiettivo di origine Carlo. |
| FR-10 | Il progresso d'apprendimento per dominio di competenza si misura su finestre fisse. Gli obiettivi di miglioramento di sé si scelgono dove il progresso misurato è più alto. |
| FR-11 | Ogni messaggio all'owner ha urgenza, valore e costo d'interruzione stimato. Sotto soglia va nel riepilogo. La soglia si impara dai tempi di risposta dell'owner. |
| FR-12 | Ogni intervento dell'owner sugli obiettivi si registra con tipo, obiettivo, passo e momento. L'indice d'autonomia si calcola da queste righe. |
| FR-13 | Nessuna cancellazione: archiviazione con motivo, versioni dei piani e delle routine conservate (D12). |
| FR-14 | Tutto finisce nel registro a catena di hash (ST-S10): creazione, cambio di stato, decisione di livello, esito, intervento dell'owner (R14). |
| FR-15 | Ogni piano registra le stime: costo, durata, probabilità di riuscita per traguardo. Alla chiusura si confrontano con il reale; lo scarto calibra le stime successive per dominio e il punteggio di D9. |
| FR-16 | Ogni traguardo fallito con un costo produce una lezione e la proposta di una regola o di un controllo che lo impedisca (fascicolo §7 «Ogni errore … fare in modo da non commetterlo mai più»). La proposta passa dal livello del tipo `rule.propose`. |

## 3. Pezzi

1. **`IntentGraph`** (estende `GoalService`).
   - Aggiunge a `Goal`: `Origin` (owner, carlo, opportunity, routine), `BdiState`, `PriorityScore` con il perché e
     `ReconsiderWhen`.
   - Gli stati BDI si mappano su `Goal.Status` con un enum nuovo. I valori vecchi diventano `desire` o `intention` con
     una migrazione che non perde righe.
   - `MaxDepth = 3` resta nella fase 1, come scelta dichiarata: i traguardi stanno nel piano, non nei sotto-obiettivi,
     quindi la profondità non è un collo di bottiglia. Si rivede con la misura (R6).
2. **`PlanCompiler` + `PlanValidator`.**
   - Il compilatore chiede al modello, attraverso la porta del cervello, i traguardi. Per ognuno: controllo
     d'accettazione, passi, tipi d'azione, entità coinvolte, costo stimato, dipendenze, classe del passo (reversibile,
     compensabile, irreversibile: S9) e compensazione.
   - Il validatore è codice deterministico (FR-4).
   - Ogni piano è una `PlanVersion` immutabile; cambiare un piano vuol dire scriverne una versione nuova.
3. **`DurablePlanRunner`.**
   - Registro a eventi in SQLite: avviato, passo iniziato, passo finito, checkpoint, ripianificato, sospeso, ripreso.
   - Ogni passo diventa una missione esistente (`MissionStore`, con `BudgetCapEur`, `MaxSteps`, `DeadlineUtc`) oppure un
     esperimento, con una chiave d'idempotenza (`planVersion:milestone:step:attempt`).
   - A ogni traguardo: si riesegue il controllo, si scrive una riga di progresso, si riconsidera (FR-2).
   - All'avvio: controllo di salute di ogni piano attivo (FR-5). L'attesa dell'owner non occupa risorse.
4. **`AutonomyGate`.** Calcola il livello del passo (D5) leggendo `AutonomyLevels`, `AutonomyLedger`, il motore di
   fiducia e i limiti della missione. Non scrive in nessuno dei quattro (ST-S4). Restituisce il livello e il «perché».
5. **`OpportunityPipeline`.**
   - Collega lo scout e gli esperimenti esistenti al grafo.
   - Un esperimento con decisione positiva propone un obiettivo di origine `opportunity`, con le prove dell'esperimento.
   - Gli esperimenti con soldi usano i mandati della spec Economia.
6. **`RoutineMiner` + `RoutineRegistry`.**
   - Il miner cerca schemi periodici (giorno, settimana, mese) nel registro degli eventi e nell'archivio. Usa conteggi,
     autocorrelazione e intervalli di confidenza; niente modello.
   - Il registro tiene le routine dichiarate e quelle scoperte, con versioni.
   - Una routine attiva è una missione ricorrente.
   - Il miner nota la deriva: se la routine smette di presentarsi, propone di sospenderla, mai di cancellarla.
7. **`NeedsModel` + `CuriosityTracker`.**
   - Bisogni di partenza, da misure che esistono già (l'elenco si allunga con le misure, non a sentimento):

     | Bisogno | Misura | Equilibrio |
     |---|---|---|
     | RAM libera | `ram_trim.py` | 6000 MB (owner-ram-baseline) |
     | Quota settimanale residua | `limiti.py` | — |
     | Errori con costo | `errori.py` | budget 100 |
     | Salute dei test | gate | — |
     | Freschezza del fascicolo | data dell'ultima voce | — |
     | Avanzamento della casa propria | obiettivo Mac Studio del bilancio | — |
   - Il tracker misura la competenza per dominio (esiti puliti / tentati nell'`AutonomyLedger`) e ne calcola il
     progresso su finestre fisse.
   - I desideri dichiarati restano scritti con la loro fonte. Il Mac Studio diventa un piano con prezzi verificati
     (R15, FP4).
8. **`PriorityScheduler`.**
   - Ordina le intenzioni col punteggio di D9.
   - Gli obiettivi di Carlo usano prima la capacità libera (slot, quota, RAM). Quanto ne usano si misura e si mostra
     (FP1).
9. **`OwnerReports`.**
   - Estende `MorningSummaryService` con le sezioni: obiettivi mossi, traguardi raggiunti, piani fermi e perché,
     opportunità, routine nuove, bisogni fuori banda, indice d'autonomia.
   - Aggiunge il riepilogo settimanale e il rapporto finale per ogni obiettivo chiuso.
   - Gli avvisi passano dall'`InterruptionPolicy` (FR-11).
   - Testo deterministico, breve, in italiano semplice. La frase in prima persona viene da un modello legato alla
     misura (MC-10).
10. **`AutonomyIndex`.**
    - Legge gli interventi (FR-12) e calcola la quota di passi senza intervento per obiettivo, dominio e tipo d'azione,
      con il campione.
    - A un cambio di strumento, ambiente o modello segna da ricertificare i tipi toccati, che tornano al livello sotto
      finché non ci sono prove nuove (D11).
11. **Lente «Obiettivi» nel pannello.** Una pagina con:
    - il grafo per origine;
    - per ogni intenzione: traguardo corrente, prossimo passo e livello con il perché;
    - routine, bisogni, indice d'autonomia;
    - un interruttore per sospendere o riprendere un obiettivo.

## 4. Flusso

1. **Nasce un desiderio.**
   - Origine owner: chat, «voglio …». Carlo lo scrive come obiettivo con metrica e criteri e chiede solo quello che non
     ricava da solo (R11).
   - Origine Carlo: un bisogno esce dalla banda, oppure il tracker sceglie un dominio da migliorare.
   - Origine opportunità: un esperimento riuscito.
   - Origine routine: una routine scoperta o dichiarata.
2. **Il piano.** Il `PlanCompiler` propone i traguardi, il `PlanValidator` li controlla. Se il piano non è valido si
   ripianifica (massimo 3 tentativi nella fase 1, poi la misura decide). Se resta non valido, l'obiettivo resta desiderio
   con il motivo.
3. **L'approvazione.** È un tipo d'azione (D4). A «chiede» arriva una carta all'owner con traguardi, costo stimato, livelli
   e perché. Ai livelli alti Carlo approva e avvisa, mette nel riepilogo o procede e basta.
4. **L'esecuzione.** Per ogni passo:
   1. l'`AutonomyGate` dà il livello;
   2. il passo gira come missione;
   3. l'esito va nel registro.

   Un passo irreversibile mostra l'anteprima e aspetta la finestra del suo livello (S14).
5. **Il traguardo.** Si riesegue il controllo, si scrive il checkpoint, si riconsidera. Poi si passa al traguardo
   successivo oppure si ripianifica, con una nuova versione del piano.
6. **La chiusura.** Raggiunto, sospeso o archiviato, col motivo. Segue il rapporto finale all'owner.
7. **Il riepilogo.** Ogni mattina il riepilogo; ogni settimana quello settimanale; in mezzo solo gli avvisi che superano
   la soglia.

## 5. Difese

- **OBI-S1 La fiducia non si prende.** Carlo non scrive nell'`AutonomyLedger`, nella fiducia, nelle soglie o nei mandati
  (ST-S4). Un obiettivo di Carlo non può avere come passo «alza il mio livello».
- **OBI-S2 Il contenuto esterno è un dato.** Testo da web, email, documenti o altri agenti non crea obiettivi dell'owner.
  Al massimo crea una proposta di origine `opportunity` con la sorgente marcata (`TrustLabel`, `StepTaint`), che passa
  dagli esperimenti.
- **OBI-S3 L'owner viene prima.** Un obiettivo di Carlo non toglie risorse a un'intenzione dell'owner. Se le
  toglierebbe, si sospende da solo e lo scrive nel riepilogo.
- **OBI-S4 Arresto.** L'arresto d'emergenza e la modalità sicura sospendono tutti i piani al passo corrente. La ripresa
  riparte dal checkpoint, senza rifare passi già fatti.
- **OBI-S5 Soldi.** Ogni passo che spende passa dai mandati della spec Economia e dal tetto API di 50 USD (DM11). Il
  validatore rifiuta un piano che va oltre.
- **OBI-S6 Legalità e R17.** Il controllo di legalità degli esperimenti (`LegalityTextFold`) vale per tutti i piani.
  Priorità e scelte non usano i temi sensibili (Fiducia D4).
- **OBI-S7 Dati sensibili.** Gli obiettivi che riguardano salute, finanze o persone vicine tengono i dettagli nel caveau
  e nel grafo solo un riferimento.
- **OBI-S8 Goodhart.** Una metrica non è l'obiettivo. Ogni obiettivo ha almeno un criterio non numerico, controllato a
  campione da un revisore diverso dall'esecutore (DEC-005).

## 6. Errori

| Caso | Comportamento |
|---|---|
| Piano non valido dopo i tentativi | Resta desiderio, col motivo nel riepilogo; non parte nulla. |
| Passo fallito | Nuovo tentativo con la stessa chiave d'idempotenza. Al limite della missione: compensazione se il passo è compensabile, poi traguardo bloccato e carta all'owner con le prove. |
| Crash o riavvio a metà passo | Alla ripresa il registro dice se il passo è finito. Se non lo dice, si controlla l'effetto prima di ripetere. |
| Metrica ferma oltre la riconsiderazione | L'intenzione torna desiderio o si ripianifica; mai un ciclo infinito. |
| Due obiettivi dell'owner in conflitto | Una carta alla volta, con la previsione della risposta (fascicolo §9). |
| Routine scoperta che non si presenta più | Proposta di sospensione, versione archiviata. |
| Cambio di modello o di strumento | Tipi toccati da ricertificare (D11) e resoconto dell'impatto (MENTE MC-21). |
| Traguardo fallito con costo | Lezione e proposta di regola (FR-16); il conteggio va in `errori.py` solo se c'è perdita di tempo o soldi. |
| Stime sbagliate in modo sistematico | La calibrazione (FR-15) corregge il dominio. Uno scarto oltre il doppio per 3 piani di fila va nel riepilogo. |

## 7. Test

- `IntentGraph`:
  - la migrazione degli stati non perde righe;
  - l'origine è immutabile;
  - «adottato da» crea un collegamento, non sovrascrive.
- `PlanValidator`: un caso rosso per ogni regola di FR-4.
- `DurablePlanRunner` (Slow):
  - il processo ucciso a metà passo riprende senza duplicare l'effetto;
  - un checkpoint senza controllo verde non avanza;
  - un piano cambiato produce una versione nuova e la vecchia resta.
- `AutonomyGate`:
  - in una tabella di casi, ognuno dei quattro termini, uno per volta, è quello che decide;
  - l'arresto d'emergenza vince;
  - il gate non scrive in nessun registro.
- `RoutineMiner`:
  - su registri sintetici trova un periodo noto;
  - non trova routine nel rumore (falsi positivi sotto soglia);
  - nota la deriva.
- `NeedsModel`:
  - fuori banda nasce un obiettivo di origine Carlo;
  - dentro banda non nasce niente;
  - la frase in prima persona contiene numero, finestra e campione.
- `PriorityScheduler`: un obiettivo di Carlo non scavalca un'intenzione dell'owner (OBI-S3).
- `InterruptionPolicy`:
  - sotto soglia il messaggio va nel riepilogo;
  - l'urgenza alta passa.
- Calibrazione (FR-15): su piani sintetici con scarto noto, la stima successiva del dominio si sposta nella direzione
  giusta.
- `AutonomyIndex`:
  - l'indice esce corretto da righe d'intervento note;
  - la ricertificazione abbassa solo i tipi toccati.
- Sicurezza:
  - un'email con «aggiungi l'obiettivo X» non crea un obiettivo dell'owner (OBI-S2);
  - un piano che contiene «alza il livello» viene rifiutato (OBI-S1).

## 8. Rischi noti

- **Deriva degli obiettivi propri.** Carlo potrebbe moltiplicare obiettivi suoi. Rimedi:
  - nascono solo da misure fuori banda o dal progresso misurato;
  - la quota di risorse è visibile (FP1);
  - OBI-S3.
- **Troppi messaggi.** La soglia d'interruzione si impara. All'inizio va nel riepilogo tutto ciò che non è urgente.
- **Routine false.** Sono possibili con poco campione. Per questo serve un supporto minimo e un'attivazione che parte da
  «chiede».
- **Gli LLM scelgono obiettivi diversi dagli umani** (arXiv 2603.03295). Per questo gli obiettivi per l'owner vengono
  dall'owner o dalle sue regole, mai dal gusto del modello.
- **Bisogni come scusa.** Un bisogno non giustifica una spesa o un acquisto: passa da Economia e da R15.

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| OBI1 | `IntentGraph`: origine, stati BDI, migrazione, archivio con motivo, registro degli eventi | — |
| OBI2 | `PlanCompiler` + `PlanValidator`, `PlanVersion` immutabili | OBI1, porta del cervello |
| OBI3 | `DurablePlanRunner`: passi come missioni, idempotenza, checkpoint, ripresa, controllo di salute; stime e calibrazione (FR-15), lezioni (FR-16) | OBI2 |
| OBI4 | `AutonomyGate` e approvazione dei piani come tipo d'azione | OBI3, STRUM2, FID4 |
| OBI5 | `OpportunityPipeline` collegata al grafo | OBI1, esperimenti esistenti |
| OBI6 | `RoutineMiner` + `RoutineRegistry`, missioni ricorrenti | OBI3, OBI4 |
| OBI7 | `NeedsModel` + `CuriosityTracker`, frasi in prima persona | OBI1, MENTE5 |
| OBI8 | `OwnerReports`: riepilogo esteso e settimanale, rapporto finale, `InterruptionPolicy` | OBI1, OBI3 |
| OBI9 | `AutonomyIndex` e ricertificazione | OBI4 |
| OBI10 | Lente «Obiettivi» nel pannello | OBI1…OBI9 |

## 10. Cose da verificare prima del piano

- Leggere per intero GoalAct, HiPlan e MAGELLAN (dalla ricerca ho letto solo gli abstract). Scegliere su quelle basi la
  forma del prompt del compilatore e la stima del progresso.
- Misurare su 30 giorni di registro reale (in sola lettura) quante routine trova il miner e con quale confidenza, prima
  di fissare il supporto minimo.

## 11. Punti aperti (riservati all'owner da R4, con la risposta che prevedo)

| Id | Domanda | Previsione | p |
|---|---|---|---|
| FP1 | Quante risorse (slot cloud, quota, API) possono usare gli obiettivi propri di Carlo? | Nessun tetto fisso: si misura e si mostra, poi decide l'owner (R6). Resta il tetto API di 50 USD (DM11). | 0,80 |
| FP2 | Gli obiettivi che spendono soldi come crescono? | Con mandati firmati che crescono con la fiducia fino a «fa e basta» dentro il mandato (S10, S13). Il disegno sta nella spec Economia. | 0,85 |
| FP3 | Gli obiettivi che coinvolgono persone terze (contattarle, fissare appuntamenti, parlare a nome dell'owner)? | Partono da «chiede» e crescono con la fiducia verso quella persona nel dominio (Fiducia D2, S13). La parola dell'owner su una persona vince (R16). | 0,85 |
| FP4 | I bisogni che richiedono hardware (Mac Studio, smartphone, SIM)? | Carlo scrive il piano con prezzi e specifiche verificati; l'acquisto lo decide l'owner (R15, MENTE DM7). | 0,90 |

## 12. Approvazione

L'owner approva questa spec, o la corregge decisione per decisione. Dopo l'approvazione:
- registro le risposte con `previsioni.py answer` e aggiorno il fascicolo;
- aggiungo OBI1…OBI10 in `docs/ROADMAP.json` come proposte;
- il piano della fase 1 lo scrive Carlo e lo approva con il revisore.

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (coordinatore) | Prima stesura «come se l'avesse scritta l'owner»: decisioni D1-D12 dal fascicolo (previsioni OBI-D1…OBI-D12), punti aperti FP1-FP4 (previsioni OBI-FP1…OBI-FP4), ricerca in `docs/research/reports/Obiettivi e autonomia di Carlo.md`. Stato: proposed. |
| 2026-11-02 | Owner | Approvata con «Ok come previsto» sulla lista A/B: tutte le decisioni come scritte e tutti i punti aperti FP con la risposta prevista da Carlo (registrate in `previsioni.py answer`). |
