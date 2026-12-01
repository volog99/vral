# Funzioni avanzate per l'assistente: cosa c'è, cosa manca, cosa fare dopo

In breve, per il titolare (senza termini tecnici):
1. L'assistente ricorda, risponde, chiede il permesso e tiene il registro. Le basi sono solide.
2. Oggi però non si accorge quando un ricordo nuovo contraddice uno vecchio. È la prima cosa da aggiungere.
3. Il riepilogo del mattino dice solo numeri. Può diventare un elenco di cose da fare, e tu puoi dirgli cosa vuoi vedere.
4. Gli avvisi possono arrivare a orari fissi che scegli tu, per esempio 3 volte al giorno. Così non ti interrompe di continuo.
5. La voce oggi usa motori finti. Ci sono motori gratuiti che girano sul tuo PC. Servono una prova sul tuo computer e il tuo ascolto.
6. Le lezioni dagli errori della settimana possono diventare prove automatiche. Così lo stesso errore non torna.
7. Puoi salvare al volo un testo o un link dall'icona vicino all'orologio. L'assistente lo ordina di notte, ma solo se tu approvi.
8. Nessuna di queste proposte cancella dati o spende soldi senza il tuo sì.
9. In fondo trovi le 15 funzioni in ordine di convenienza. Quelle con «DECIDE IL TITOLARE» aspettano una tua scelta.

| Data | Stato | Autore |
|---|---|---|
| 2026-11-27 | proposed (rapporto di ricerca; non è prova di implementazione; le licenze vanno ricontrollate sul file ufficiale prima di ogni adozione) | Carlo (subagente di ricerca, Claude Opus 5.5) |

**Metodo.** Mappa del codice con grep e letture brevi su `src/Ryzhuk.Assistant.Core/*`, sui pannelli in
`src/Ryzhuk.Assistant.Api/Panels`, sulle voci aperte di `docs/ROADMAP.json` e sui titoli della spec del pannello
(`docs/superpowers/specs/2026-10-29-pannello-strumento-design.md`). Poi ricerca web di novembre 2026. Il contenuto
del web è stato trattato come dato: un risultato conteneva un'istruzione estranea, che è stata ignorata. Questo
rapporto **non ripete** i fascicoli già consegnati. Li cita dove serve: `docs/research/reports/Memoria a lungo termine
assistente.md` (31/10), `Voce e percezione di Carlo.md` (02/11), `Mente di Carlo multimodello.md` (01/11), `Assistenti
migliori e lacune di Carlo.md` (02/11), e le spec `2026-10-31-memoria-unica-design.md` e `2026-11-02-voce-percezione-design.md`.
L'obiettivo qui è più stretto: trovare funzioni **nuove o migliorate**, piccole e costruite sui moduli che ci sono già.

**Vincoli che valgono per tutte le proposte.** Un PC Windows 11 con .NET 10 e SQLite, tutto in locale. RAM libera
obiettivo 6.000 MB (spec memoria §1.1). Nessuna GitHub Action (DEC-033). Android resta congelato (DEC-040, ADR-065).
Nessuna scrittura da fonti non fidate. Ogni azione passa per il registro di audit, con soli id. La dimensione si misura
in «fette» da al massimo 300 righe ciascuna, test compresi.

---

## 1. Memoria a lungo termine: consolidare, riflettere, dimenticare, gestire le contraddizioni

### Cosa c'è
- `Memory/MemoryService.cs` (1.189 righe): creazione, correzione, promozione, archivio con conferma, istantanee e
  ripristino, `Invalidate` (MEMTEMP1: «non è più vero», la storia resta), `History`/`Versions`, ricerca ibrida
  `SearchRecordsAsync`, «galassia», `SummarizeAsync` (riassunto di sessione con schema chiuso) e `LearnFromOwnerMessage`.
- `Memory/MemoryModels.cs`: `MemoryItem` ha già `ValidFrom` e `InvalidatedAt`, quindi un tempo di validità.
  Ci sono le aree (`MemoryAreas`, 8), le forme (`MemoryForms`: fatto, evento, lezione, procedura…) e gli stati
  `active / dormant / in_conflict / archived`.
- `Memory/MemoryRanker.cs`: ordinamento per coseno con fallback deterministico, e cache dei vettori in `memory_embeddings`.
- `Memory/PreferenceLearner.cs`: estrae preferenze in modo deterministico da frasi come «d'ora in poi», solo dal titolare.
- `Retention/RetentionCenter.cs` chiama `MemoryStore.MarkSummariesDormantBefore`: l'unico «oblio» automatico.
  Mette a riposo i riassunti vecchi, non li cancella.
- In progetto ma non nel codice: il «Sonno» notturno (spec memoria §3.10) e la Lente Memoria (PANEL-P11, MEMLOCAL1,
  MEMFORGET1, MEMARCH1 in corso).

### Lacuna
1. **Lo stato `in_conflict` esiste ma niente lo scrive.** Grep: compare solo in `MemoryModels.cs`, nei conteggi di
   `MemoryStore.cs` e in `MemoryQueryParser.cs`. Un ricordo nuovo che contraddice uno vecchio convive con lui in silenzio.
   Entrambi possono finire nel prompt.
2. **Non si registra l'uso dei ricordi.** Non esiste `last_used` né un contatore. Non si sa quali ricordi servono e quali
   sono zavorra, e l'oblio si basa solo sull'età dei riassunti.
3. **Non c'è consolidamento.** Le lezioni e le procedure non nascono dalla ripetizione: le crea solo il titolare a mano.

### Cosa dice la ricerca (2025-2026)
- Le contraddizioni si gestiscono **al momento della scrittura**. In TOKI (arXiv 2606.06240) le quattro strategie
  comuni sono un'unica famiglia di operatori: vince l'ultimo, fusione pesata sulle prove, attesa di conferma, regola
  per tipo. Ognuna conserva il fatto perdente in una riga di audit. Ogni sistema che mette un giudice LLM sulla
  scrittura **senza registrarne il verdetto con una chiave** soffre di almeno un'anomalia: replay incoerente, deriva
  delle credenze o audit cancellato.
- Il benchmark «From Recall to Forgetting» (arXiv 2604.20006) mostra che modelli e agenti di memoria **riusano spesso
  ricordi superati**. Gli agenti di memoria migliorano poco. La metrica FAMA penalizza l'uso di ricordi invalidati.
- Il riconsolidamento guidato dal recupero (REALM, arXiv 2609.16053) fa sì che ciò che viene recuperato rimodelli la
  memoria. Risultato: +7,17 punti su LoCoMo rispetto alla base più forte, e l'ablazione conferma il guadagno.
- La rassegna sulla sicurezza della memoria (arXiv 2604.16548) avverte che un ricordo lascia copie nel grezzo, nei
  riassunti, negli indici e nell'audit. Cancellare l'1% dei turni ha cancellato il 73% dei derivati quando i riassunti
  coprivano sessioni intere, contro il 3,8% con finestre di 4 turni. Per questo la spec «archivio, mai cancellazione» è
  la scelta giusta. Le difese indicate sono provenienza, versioni e conservazione guidata da regole.
- I numeri dei fornitori (Mem0, Zep) non sono confrontabili tra loro, perché usano modelli e impostazioni diversi.
  Nessuna adozione è consigliata: il codice esistente copre già la parte strutturale.

### Proposte

**M1 · «Contraddizioni in vista» (rilevazione alla scrittura + carta in «Da decidere»)**
- *Valore per te:* l'assistente non tiene più due verità opposte. Ti chiede «prima avevi detto X, ora Y: quale vale?».
  La risposta arriva con un clic e resta nella storia.
- *Come si innesta:* quando si crea un ricordo (`Create`, `RecordConfirmedProposal`, `LearnFromOwnerMessage`), si
  prendono i 5 ricordi più vicini della stessa area e forma (`MemoryRanker` + FTS). Sopra una soglia di somiglianza, il
  modello locale dà un verdetto chiuso (`stesso / contraddice / precisa / scollegato`) con lo schema di `ModelJson`.
  Con «contraddice» entrambi passano a `in_conflict` e si crea una decisione (`Decisions/DecisionQueue.cs`). La scelta
  del titolare usa `Invalidate` (già presente), così il perdente resta nella storia: è l'operatore «attesa di conferma»
  di TOKI. Il verdetto si registra con una chiave (hash degli id e del testo, modello, verdetto) per poterlo rigiocare.
- *Dimensione:* 3 fette. (a) rilevatore e verdetto chiuso con i test; (b) transizioni di stato, audit e chiave di
  replay; (c) endpoint e carta per il pannello.
- *Rischi:* falsi positivi fastidiosi, da mitigare con una soglia alta e l'invio nel digest (P2), non subito. Solo i
  ricordi di origine titolare attivano il controllo: un testo esterno non può mettere in conflitto i tuoi ricordi.
  Fuori dalla rete locale il modello non viene usato.

**M2 · «Sonno» v1: proposte notturne, mai scritture**
- *Valore:* ogni mattina 0-5 proposte («hai ripetuto 3 volte che il martedì carichi a Verona: lo salvo come
  procedura?»), ognuna con la citazione della conversazione da cui nasce.
- *Come si innesta:* è l'attuazione minima della spec memoria §3.10. Un servizio programmato sul modello di
  `Evals/FailureReviewScheduler.cs` parte solo se la RAM libera è sopra la soglia (`Benchmarks/HardwareProbe.cs`,
  `Health/HealthProbes.cs`). Legge le conversazioni del giorno (`ConversationStore`) e chiede al modello locale proposte
  con schema chiuso: fatto, procedura, lezione, oppure contraddizione per M1. Le proposte entrano in
  `DecisionQueue`: non scrive nulla da solo.
- *Dimensione:* 4 fette. (a) pianificatore con il controllo della RAM; (b) estrazione con schema chiuso e citazioni;
  (c) coda delle proposte e decisione; (d) collegamento al punto del mattino (P1).
- *Rischi:* il PC deve restare acceso, quindi serve una finestra oraria scelta da te. Il modello locale piccolo può
  proporre banalità: si misura il tasso di accettazione e sotto il 20% la funzione si mette a riposo da sola.

**M3 · Ricordi usati e ricordi dormienti (riconsolidamento leggero)**
- *Valore:* i ricordi utili salgono, quelli mai usati da mesi vanno a riposo invece di sporcare le risposte. Niente si
  cancella: un ricordo a riposo si ritrova con la ricerca.
- *Come si innesta:* una tabella laterale `memory_usage(item_id, last_used_at, uses)` aggiornata quando
  `BuildPromptBlockAsync` include un ricordo. Una spinta piccola e limitata nel ranking. La regola di
  `MarkSummariesDormantBefore` si estende a tutte le forme non fissate, ma come **proposta** mensile e non come azione
  automatica, perché l'owner ha già deciso che il tempo non cancella.
- *Dimensione:* 2 fette. (a) tabella e conteggio con i test; (b) spinta nel ranking e proposta mensile.
- *Rischi:* un ciclo che si autoalimenta (un ricordo usato viene usato di più). Si limita con un tetto alla spinta e
  con una quota di scoperta.

**M4 · Risposte con il tempo («prima / ora»)**
- *Valore:* alla domanda «cosa preferisco per…» risponde «fino al 3/10 X, da allora Y», non solo con l'ultimo valore.
- *Come si innesta:* `History` e `ValidFrom`/`InvalidatedAt` esistono già. Basta un blocco di prompt che, per i
  ricordi con una storia, aggiunge la versione precedente con le date. Serve contro l'«appiattimento temporale» segnalato
  da arXiv 2609.36457 (abstract non letto per intero).
- *Dimensione:* 1 fetta.
- *Rischi:* più token nel prompt, quindi un tetto di 1 versione precedente per ricordo.

**Fonti:** TOKI https://arxiv.org/abs/2606.06240 (codice github.com/ZenAlexa/toki-bitemporal-memory, licenza non
dichiarata: solo idea, nessun riuso di codice) · Recall→Forgetting https://arxiv.org/abs/2604.20006 · REALM
https://arxiv.org/abs/2609.16053 · Rassegna sulla sicurezza della memoria https://arxiv.org/abs/2604.16548 · Benchmark
dei fornitori, da leggere con cautela: https://mem0.ai/blog/ai-agent-memory-benchmark

---

## 2. Assistente proattivo: riepiloghi, routine, promemoria che non disturbano

### Cosa c'è
- `Summary/MorningSummaryService.cs` + `MorningSummaryRenderer.cs` (`GET/POST /summary/morning`). Contiene **solo
  conteggi**: cosa ha fatto da `Since`, le approvazioni in attesa (tipo e id corto), il lavoro delegato (verificato, in
  attesa, fallito) e la spesa del giorno e del mese accanto ai limiti. Ci sono anche le proposte sui parametri del
  modello (`ModelProposalCountSource.cs`) e le opportunità (`OpportunitySource.cs`).
- `Goals/GoalModels.cs`: gli obiettivi hanno già `Deadline` e `NextAction`. `GoalService` calcola l'avanzamento.
- Avvisi: `Ryzhuk.Assistant.Tray/TrayApplicationContext.cs` (`ShowBalloonTip`) e `Tray.Core/TrayNotifications.cs`.
  Altri avvisi vengono da `CodingTaskNotifier`, `ExperimentNotifier` e `TrustAlarms`.
- Non c'è un pianificatore di routine scelte dal titolare, né un tetto alle interruzioni.

### Lacuna
Il riepilogo informa ma non propone azioni: non dice «la scadenza X è tra 3 giorni e l'obiettivo è fermo al 40%».
Non si può orientare con «di questo voglio di più, di questo di meno». Gli avvisi partono quando succede qualcosa,
senza raggrupparli.

### Cosa dice la ricerca
- **ChatGPT Pulse** (settembre 2025) mostrava ogni giorno 5-10 schede con «cura» e pollice su o giù. Più tardi OpenAI
  l'ha ritirato e sostituito con le attività programmate. La lezione dichiarata: la proattività serve quando è
  **personale, orientata all'azione e governabile dall'utente** (pagina di aiuto OpenAI).
- **Studio CHI 2025** (Pu et al., programmazione): su 398 interventi proattivi, 53% utili, 12% disturbo, 35% ignorati.
  Il segnale «inattività» funzionava **male**: spesso il silenzio era concentrazione. I momenti buoni sono i confini di
  un compito, per esempio quando qualcosa finisce.
- **Raggruppare gli avvisi** (Fitz et al. 2019, esperimento sul campo con 237 persone): consegnarli 3 volte al giorno
  ha migliorato attenzione, controllo e benessere, con un po' più di paura di perdersi qualcosa. Una volta all'ora ha
  dato pochi benefici.
- **Decidere quando agire non richiede per forza un LLM** (arXiv 2605.30152): un piccolo modello a grafo decide in
  circa 14 ms su un portatile. Per noi bastano regole deterministiche, coerenti con `TaskRouter`/`ModelRouter`.

### Proposte

**P1 · Punto del mattino curabile (dalle cifre alle carte d'azione)**
- *Valore:* ogni mattina poche carte, ognuna con un'azione: «Scadenza tra 3 giorni, obiettivo fermo da 9 giorni: apro
  il piano?», «2 approvazioni aspettano da ieri», «spesa del mese all'86% del tetto». Ogni carta ha 👍 / 👎 / «non
  mostrarmi più questo tipo».
- *Come si innesta:* nuove sorgenti in `Summary/` sullo stesso schema di `OpportunitySource`: scadenze e obiettivi
  fermi da `GoalService`, contraddizioni (M1), proposte del Sonno (M2) e sentinelle (O3). Ogni carta ha un **tipo
  fisso** e un'azione che porta a una route esistente. Il riscontro si salva per tipo (solo id e tipo, mai testo) e
  ordina le carte. Il punto del mattino continua a non contenere testo di conversazioni, come oggi.
- *Dimensione:* 3 fette. (a) carte da obiettivi e scadenze; (b) riscontro per tipo e ordinamento; (c) rendering e
  collegamento al pannello.
- *Rischi:* troppe carte, quindi un massimo di 7 e il resto in «altro». Un titolo di obiettivo nel riepilogo è testo
  del titolare: va mostrato solo nel pannello autenticato, mai in un avviso del vassoio.

**P2 · Avvisi raggruppati a orari fissi (con eccezione per gli allarmi)**
- *Valore:* niente palloncini sparsi. 2-3 consegne al giorno agli orari che scegli tu. Gli allarmi veri (arresto di
  emergenza, `TrustAlarms`, sicurezza) passano subito.
- *Come si innesta:* una coda `notification_queue` con classe `urgente | normale`. I notificatori esistenti scrivono
  in coda invece di chiamare il vassoio. Il vassoio consegna agli orari configurati. Un «tetto di interruzioni»
  giornaliero vale per le non urgenti.
- *Dimensione:* 2 fette. (a) coda, classi e test; (b) consegna dal vassoio e impostazioni.
- *Rischi:* un avviso «normale» che era urgente. La classe la decide una lista fissa nel codice, non un modello.
- **DECIDE IL TITOLARE:** gli orari e quante consegne al giorno.

**P3 · Routine dichiarate a parole («ogni lunedì alle 7 dimmi…»)**
- *Valore:* abitudini che non devi ricordare: il punto della settimana, il controllo della spesa, la verifica delle
  scadenze dei documenti.
- *Come si innesta:* stessa forma di «Ho capito così» della spec pannello §16.3. La frase diventa una struttura
  (quando, cosa, dove consegnare) che mostri e confermi. Solo azioni di sola lettura o riepiloghi. Si esegue con il
  pianificatore di M2 e la spesa passa da `Budget/UsageGuard`.
- *Dimensione:* 3 fette. (a) modello della routine e pianificatore; (b) analisi a schema chiuso e conferma;
  (c) consegna tramite P2.
- *Rischi:* una routine che spende senza che tu te ne accorga, quindi spesa massima per routine obbligatoria. Una
  fonte esterna non può creare routine.
- **DECIDE IL TITOLARE:** quali tipi di routine sono ammessi.

**P4 · Momento giusto e tetto delle spinte**
- *Valore:* i suggerimenti arrivano a fine compito, per esempio quando una missione finisce o quando apri il pannello.
  Non arrivano mai «perché eri fermo». Un tipo di suggerimento che ignori sempre si spegne da solo, con una proposta.
- *Come si innesta:* un punto unico `NudgeGate` con regole deterministiche (confine di compito, tetto giornaliero) e un
  tasso di accettazione per tipo, calcolato dal riscontro di P1.
- *Dimensione:* 2 fette.
- *Rischi:* basso. Si spegne sempre il tipo, mai l'avviso di sicurezza.

**Fonti:** Pulse https://openai.com/index/introducing-chatgpt-pulse/ e https://help.openai.com/en/articles/12293630-chatgpt-pulse
· Pu et al. CHI'25 https://arxiv.org/abs/2502.18658 · Fitz et al. 2019 https://doi.org/10.1016/j.chb.2019.07.016 (sintesi
https://communities.springernature.com/posts/batching-notifications-can-improve-attention-well-being-and-productivity)
· Quando agire senza LLM https://arxiv.org/abs/2605.30152

---

## 3. Sicurezza degli agenti per chi la usa: approvazioni, spiegazioni, annullamento

### Cosa c'è (molto)
- `Approvals/ApprovalsService.cs`: l'approvazione è **legata all'hash** della risorsa e un contenuto cambiato dà
  `HashMismatch`. È la difesa giusta contro gli attacchi che cambiano l'azione dopo il sì, documentati in
  «Loopjacking», arXiv 2609.21081.
- `Autonomy/`: `AutonomyGuard` (stringe e basta), `CommandRiskClassifier`, `ActionPlanRunner` con rollback per passo
  (`StepSnapshot`), `PlanSummary` con `Undoable`, la route `POST /autonomy/plans/{id}/steps/{step}/undo`,
  `AutonomyHistoryService` e i limiti di missione.
- `Explain/ExplanationService.cs`: «Perché?» su missioni e approvazioni, costruito solo dall'audit.
- `Security/Trust/*`: `DelayPolicy`, `PendingChangeQueue` (cambi con ritardo), TOTP e frase di allarme.
- `Snapshots/SnapshotService.cs`: punti di ripristino della configurazione.
- In roadmap: PANEL-P14 (anteprima), P15 (autonomia per area), P16 (regole provate sul passato, ripristino),
  PERMREAL1 (8 permessi non ancora applicati), TRUST11.

### Lacuna
I mattoni ci sono, ma due cose mancano. (1) **Nessuna misura della fatica da approvazione**: non si sa se approvi
senza guardare. (2) **Nessuna finestra di «annulla»** per le azioni reversibili a basso rischio: oggi o si chiede
prima, o si nega. «Perché?» non copre le risposte in chat: non dice quali ricordi, quali regole e quale modello ha
usato.

### Cosa dice la ricerca
- Il Singapore Consensus 2026 (arXiv 2608.14611) raccomanda una supervisione **proporzionata a rischio e
  reversibilità**, e un'autonomia che si guadagna con i risultati.
- Le guide di pratica (fonti di settore, prova debole) suggeriscono: chiedere prima per l'irreversibile, «rivedere dopo
  con annulla» per il basso rischio, così si evita la fatica. Prima vengono le anteprime e i registri, poi l'autonomia.
  Le approvazioni sotto pressione diventano timbri.

### Proposte

**S1 · Lato server dell'«Anteprima» (supporto a PANEL-P14)**
- *Valore:* prima del sì vedi il raggio d'azione (file, persone, euro), se l'azione è reversibile e cosa non si potrà
  annullare.
- *Come si innesta:* un calcolo deterministico da `ActionPlan` (rischi da `CommandRiskClassifier`, `Undoable` dai
  passi, costo da `BudgetService`), esposto in sola lettura per approvazione. Se non si riesce a calcolare, il pulsante
  diventa «Chiedi», come dice la spec §16.2. **Già in roadmap:** questa proposta dà solo il contratto dati.
- *Dimensione:* 3 fette.
- *Rischi:* un'anteprima sbagliata dà falsa sicurezza, quindi deve essere sempre conservativa e calcolata, mai
  stimata da un modello.

**S2 · Contro l'approvazione automatica (misura della fatica)**
- *Valore:* se approvi 10 richieste in 2 secondi l'una senza aprirle, l'assistente lo nota. Le più rischiose chiedono un
  secondo passo e il riepilogo te lo dice. Per contro, le serie di approvazioni senza modifiche alimentano i
  «suggerimenti di fiducia» della spec §16.1.
- *Come si innesta:* nell'audit di `ApprovalsService` si aggiungono il tempo tra la presentazione e la decisione e il
  fatto che l'anteprima sia stata aperta (solo numeri). Il resto si calcola in `AutonomyHistoryService`.
- *Dimensione:* 2 fette.
- *Rischi:* paternalismo. È un avviso e un passo in più solo sopra il rischio G3, mai un blocco.

**S3 · «Annulla entro 24 ore» per le azioni reversibili a basso rischio**
- *Valore:* meno richieste. Le azioni piccole e reversibili partono, e trovi «Ultime azioni» con «Annulla» per 24 ore.
- *Come si innesta:* usa `StepSnapshot` e la route di annullamento che esistono già. La classe «reversibile e basso
  rischio» la decidono `AutonomyGuard` e `CommandRiskClassifier`, non un modello. Ogni azione ha una scadenza di
  annullamento salvata, e l'elenco va nel pannello e nel punto del mattino.
- *Dimensione:* 3 fette. (a) classificazione e finestra; (b) elenco e route; (c) prove di ripristino.
- *Rischi:* un effetto esterno (messaggio inviato, pagamento) non si annulla, quindi queste azioni restano sempre su
  «chiedi prima». Funziona solo con PERMREAL1 chiuso per i permessi in gioco.
- **DECIDE IL TITOLARE:** cambia il significato dei livelli di autonomia e quali aree ne beneficiano.

**S4 · «Perché?» anche per le risposte in chat**
- *Valore:* sotto una risposta, «Perché?» mostra quali ricordi (id e area), quale regola e quale modello sono stati
  usati e perché è stato scelto quel modello (motivo di `ModelRouter`/`TaskRouter`).
- *Come si innesta:* `ChatService` registra in uno span gli id dei ricordi inclusi e il motivo del router, che è già
  un'etichetta italiana chiusa. `ExplanationService` aggiunge il tipo «turno di chat». Questo prepara la spec §16.5.
- *Dimensione:* 2 fette.
- *Rischi:* fuga di testo, quindi solo id ed etichette chiuse, come per gli span di oggi.

**Fonti:** Singapore Consensus https://arxiv.org/abs/2608.14611 · Loopjacking https://arxiv.org/abs/2609.21081 · Pratica
(da prendere con cautela) https://icmd.app/article/the-2026-product-playbook-for-agentic-ux-designing-features-that-delegate-work-w-1776964489532
e https://www.boundev.ai/blog/human-in-the-loop-approval-ai-agents-saas

---

## 4. Voce locale (STT e TTS che girano su CPU o GPU Windows), con le licenze

### Cosa c'è
- `Voice/VoiceSession.cs` (534 righe), `VoiceContracts.cs` (microfono, STT, TTS sostituibili), `VoiceMicrophoneSwitch.cs`
  (spento di default) e `ChatVoiceBridge.cs`. Il pannello Chat ha «Tieni premuto per parlare» (024b, fatto).
- Motori: **solo finti** (`Voice/Fakes/FakeVoiceEngines.cs`). Grep di whisper, piper, sherpa e System.Speech su `src`:
  nessun risultato.
- TASK-023 «Spike misure voce» è `todo`, richiede il titolare e ha un vincolo: gli adattatori veri devono fermare cattura
  e riproduzione quando il token viene annullato, con un test.
- La spec voce del 02/11 ha già deciso il quadro: sherpa-onnx, VAD Silero, Smart Turn, attivazione openWakeWord. Il
  fascicolo voce lasciava aperta la verifica delle licenze (FP5): questa sezione la porta avanti.

### Cosa è cambiato o è stato verificato ora

| Componente | Licenza (verificata su) | Italiano | Note per Windows |
|---|---|---|---|
| **Whisper.net** (involucro .NET di whisper.cpp) | MIT (NuGet e repo) | sì (modelli Whisper) | runtime CPU, CUDA 12/13 e **Vulkan** win-x64; 1.9.1 a giugno 2026 |
| **Parakeet TDT 0.6B v3** | CC-BY-4.0 (scheda NVIDIA su HF: serve solo l'attribuzione) | sì: WER 3,00% Fleurs, 10,08% MLS | timestamp per parola; almeno 2 GB di RAM; esportazioni ONNX int8 comunitarie |
| **sherpa-onnx** | Apache-2.0 (repo k2-fsa) | dipende dal modello | API C#, win-x64. Attenzione: alcuni modelli TTS non inglesi hanno licenze non commerciali |
| **Kokoro-82M** | pesi Apache-2.0; fonemizzatore espeak-ng **GPL-3.0** | 2 voci (`if_sara`, `im_nicola`), voto **C** | leggerissimo su CPU, qualità italiana mediocre |
| **Voci Piper italiane** | variabile per voce (esistono voci CC0); il fork attivo `piper1-gpl` è GPL (da verificare) | sì (paola, riccardo e altre) | ONNX, CPU |
| **Voci di Windows** (Elsa, Cosimo) | incluse nel sistema, nessun download | sì | API `Windows.Media.SpeechSynthesis`. Da misurare se le voci «naturali» dell'Assistente vocale sono usabili dalle app |
| Chatterbox Multilingual | MIT (fonte secondaria) | sì | serve GPU, non va su una CPU piccola |
| Qwen3-TTS 0.6B/1.7B | Apache-2.0 (fonte secondaria) | sì | circa 8 GB di GPU per 1.7B |
| Voxtral TTS, Phonon | CC BY-NC | Voxtral sì | **non commerciali**: da escludere |
| **Smart Turn v3** | BSD-2-Clause (scheda HF) | «multilingue», italiano non confermato | ONNX int8 da 8 MB |
| **openWakeWord** | codice Apache-2.0, **modelli pre-addestrati CC BY-NC-SA 4.0** | no frasi italiane pronte | serve addestrare una propria frase per evitare la licenza NC |

### Proposte

**V1 · Esecuzione di TASK-023 con due candidati STT misurati sul tuo PC**
- *Valore:* dettatura italiana vera, offline, con il numero misurato di quanto ci mette e quanto sbaglia sulle tue frasi.
- *Come si innesta:* due adattatori `ISpeechToText`: Whisper.net (large-v3-turbo o small, CPU o Vulkan) e sherpa-onnx
  con Parakeet v3 int8. Lo stesso test di annullamento richiesto da TASK-023. Un banco di 30 frasi registrate da te,
  misurando WER, tempo reale e RAM picco.
- *Dimensione:* 3 fette. (a) adattatore Whisper.net con test di annullamento; (b) adattatore sherpa/Parakeet;
  (c) banco di misura e rapporto.
- *Rischi:* i pacchetti dei runtime nativi sono grandi (centinaia di MB) e cambiano i download dell'installatore.
  CUDA 13 richiede driver recenti.
- **DECIDE IL TITOLARE:** quale motore tenere dopo la misura, e se scaricare i modelli.

**V2 · Prima voce dell'assistente = la voce di Windows**
- *Valore:* l'assistente può parlare subito, senza scaricare nulla e senza dubbi di licenza. Una voce migliore si
  aggiunge dopo.
- *Come si innesta:* un adattatore `ITextToSpeech` su `Windows.Media.SpeechSynthesis`, nel progetto host Windows,
  dietro l'interfaccia esistente, con stop su annullamento. Opzione successiva: Piper (solo voci con licenza permissiva)
  o Kokoro, con l'attenzione a espeak-ng GPL se viene distribuito.
- *Dimensione:* 1-2 fette.
- *Rischi:* la voce classica è robotica. Le voci naturali potrebbero non essere esposte alle app: va verificato sulla
  macchina.
- **DECIDE IL TITOLARE:** ascolto di 3 campioni (Windows, Piper, Kokoro) e scelta.

**V3 · «Leggimi il punto»: il riepilogo del mattino a voce**
- *Valore:* ascolti il riepilogo mentre ti prepari.
- *Come si innesta:* P1 produce già un testo, e V2 lo pronuncia. Un comando nel pannello e nel vassoio.
- *Dimensione:* 1 fetta, dopo P1 e V2.
- *Rischi:* il testo detto ad alta voce può essere sentito da altri, quindi parte solo su comando, mai da solo.

**V4 · Fine turno senza tenere premuto (più avanti)**
- Silero VAD (MIT) + Smart Turn v3 (BSD-2-Clause) dopo la pressione del tasto. Niente parola di attivazione finché non
  c'è una frase addestrata in proprio, per non dipendere dai modelli CC BY-NC-SA. 2 fette. Da fare dopo V1.

**Fonti:** Whisper.net https://github.com/sandrohanea/whisper.net · https://www.nuget.org/packages/Whisper.net ·
Parakeet v3 https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3 · sherpa-onnx https://github.com/k2-fsa/sherpa-onnx ·
Kokoro https://huggingface.co/hexgrad/Kokoro-82M e VOICES.md · Piper italiano https://huggingface.co/rhasspy/piper-voices ·
Smart Turn v3 https://huggingface.co/pipecat-ai/smart-turn-v3 · openWakeWord https://huggingface.co/davidscripka/openwakeword ·
Voci di Windows https://support.microsoft.com/en-us/Accessibility/windows/narrator/appendix-a-supported-languages-and-voices
· Panoramica 2026 (secondaria) https://www.cekura.ai/blogs/open-source-tts

---

## 5. Instradamento dei modelli locali e qualità dei modelli piccoli

### Cosa c'è
- `Chat/ModelRouter.cs` (domande del titolare, regole fisse, costo zero), `Chat/TaskRouter.cs` (codice, ricerca,
  pianificazione e scrittura lunga all'esecutore; il modello locale solo per classificare, estrarre e riassumere),
  `Chat/IntentClassifier.cs`, `Chat/SelfCheckReviewer.cs` (seconda passata del cervello locale con una lista chiusa) e
  `Chat/StrongModelGateway.cs`.
- `ChatSettings`: Ollama solo su loopback, con `num_ctx` esplicito. `ModelProposals/*`: proposte di parametri
  (num_ctx, thread, quantizzazione) da approvare. `Evals/EvalItalian.cs`: controllo deterministico dell'italiano.
- `Benchmarks/HardwareProbe.cs` e `HardwareProfileService.cs` misurano RAM, GPU e driver.

### Lacuna
L'instradamento è solo **predittivo**: decide dalle parole della domanda. Non c'è un passo «rispondi in locale, verifica
in modo oggettivo, sali di livello se la verifica fallisce». Non si misura nemmeno quante risposte locali sono state
poi rifatte, cioè il «rimpianto». Non c'è un banco che confronti i modelli locali candidati sulle **tue** frasi.

### Cosa dice la ricerca
- Rassegna di Stanford sulle cascate (2026): i router predittivi **falliscono quando la distribuzione cambia**. Su
  RouterBench nessun algoritmo batte in modo significativo il «nessun router». La verifica dopo una chiamata
  economica regge meglio. I segnali buoni sono test eseguiti (correlazione 0,85), coerenza di 3 campioni (0,78-0,98) e
  margine di probabilità. Un giudice LLM dello stesso livello è **correlato al contrario**: preferisce le risposte
  scorrevoli e sbagliate.
- Dekoninck et al. (arXiv 2410.10347): per le cascate la stima di qualità a posteriori è il fattore critico.
- Modelli piccoli nel 2026: le classifiche delle guide non concordano (Qwen3.5 4B, Phi-4-mini 3.8B, Qwen3 8B, Gemma
  4 E4B). **Nessuna misura pubblica sull'italiano né sulle chiamate a strumenti** per questi modelli. Resta valida la
  conclusione del fascicolo «Mente» del 01/11: misurare sulla macchina.

### Proposte

**R1 · Cascata con verifica oggettiva per le risposte locali brevi**
- *Valore:* meno risposte sbagliate del modello piccolo, senza pagare sempre il modello forte.
- *Come si innesta:* dopo la risposta locale ci sono controlli **non basati su un giudice dello stesso livello**:
  schema valido (`ModelJson`), `EvalItalian` superato, citazioni presenti quando la domanda le richiede e, per le
  domande fattuali corte, coerenza di 3 campioni a bassa temperatura. Se un controllo fallisce si sale di livello
  tramite `StrongModelGateway`, entro i limiti di `UsageGuard`. `TaskRouter` resta davanti: questa cascata vale solo
  per ciò che oggi resta locale.
- *Dimensione:* 3 fette. (a) controlli e verdetto chiuso; (b) collegamento con salita e tetto di spesa; (c) misure
  negli span.
- *Rischi:* 3 campioni triplicano la latenza locale, quindi solo per le domande corte. La salita costa: serve un tetto
  giornaliero.
- **DECIDE IL TITOLARE:** il tetto di spesa per le salite automatiche.

**R2 · Banco di prova dei modelli locali sulle tue frasi**
- *Valore:* scegli il modello locale con un numero in mano (qualità in italiano, tempo, RAM) per ogni ruolo
  (classificare, estrarre, riassumere), non con le classifiche del web.
- *Come si innesta:* l'infrastruttura c'è già: `Evals/EvalRunner.cs`, le cassette (`CassetteChatClient`),
  `EvalItalian`, `HardwareProbe`. Si aggiunge una suite per ruolo e un'esecuzione su N modelli Ollama installati. Il
  risultato va al pannello Qualità (`EvalHistory`) e diventa una proposta in `ModelProposals`.
- *Dimensione:* 3 fette.
- *Rischi:* scaricare i modelli occupa disco e banda. Il banco usa solo i modelli che hai già installato.

**R3 · Misura del rimpianto dell'instradamento**
- *Valore:* ogni settimana sai quante risposte locali sono state corrette da te o rifatte dal modello forte, per motivo
  del router. È il dato per correggere le regole.
- *Come si innesta:* gli span hanno già il modello. Si aggiungono il motivo chiuso del router e un evento «risposta
  rifatta» (nuova domanda entro 2 minuti con «no», «sbagliato», oppure salita R1). L'aggregato va nel punto del mattino.
- *Dimensione:* 2 fette.
- *Rischi:* il segnale «no» è rumoroso, quindi conta solo come tendenza, mai sulla singola risposta.

**Fonti:** https://web.stanford.edu/~shuhuiq/blog/review-routing-cascades.html · https://arxiv.org/abs/2410.10347 ·
https://arxiv.org/abs/2603.04445 · Guide ai modelli piccoli (non indipendenti) https://www.sitepoint.com/best-local-llm-models-2026/

---

## 6. Cattura della conoscenza personale

### Cosa c'è
- La spec memoria unica §3.2 definisce le «fonti di cattura» e l'archivio verbatim. `Research/` ha un fetch sicuro
  (`SafeWebFetcher`, `SsrfGuard`, `HtmlTextExtractor`) con l'interruttore `ResearchWebSwitch`. `Quarantine/` tiene i
  contenuti non fidati. `Perception/` vede processi e finestre se accesa, e solo i nomi.
- Non c'è una via rapida «salva questo» da Windows: nessuna classe di inbox o appunti (grep `Inbox|Capture|QuickNote|Clip`).

### Lacuna
Per ricordare un link, un numero di pratica o un indirizzo devi scriverlo in chat. Non esiste una cattura in un gesto
che poi viene ordinata.

### Cosa dice la ricerca e la pratica
- **Windows Recall** (2025): filtra al momento della cattura (app, siti, navigazione privata), ha il filtro delle
  informazioni sensibili **attivo di default** e cifra ogni istantanea con chiavi protette nell'enclave VBS. È il modello
  da seguire se mai si catturasse lo schermo.
- **Screenpipe** registra tutto in SQLite locale con filtri per app e URL. È passato a una **licenza commerciale
  source-available** (le versioni precedenti restano MIT): non si riusa codice, solo l'idea.
- Lezione: cattura **esplicita e piccola** prima di quella continua, che è costosa e rischiosa.

### Proposte

**K1 · «Ricorda questo» dal vassoio (testo o link dagli appunti)**
- *Valore:* copi un testo o un link e clicchi «Ricorda questo» sull'icona vicino all'orologio. Finisce in una cassetta
  e il Sonno (M2) propone dove metterlo.
- *Come si innesta:* un menu del vassoio (`TrayApplicationContext`) che legge gli appunti **solo al clic**. Una
  route owner-only salva l'elemento come grezzo non fidato (`Quarantine`), passa l'oscuramento dei segreti
  (`SecretRedactor`) e diventa un ricordo solo dopo la tua conferma.
- *Dimensione:* 3 fette. (a) cassetta e route con i test; (b) menu del vassoio; (c) proposta di classificazione via M2.
- *Rischi:* gli appunti possono contenere password, quindi oscuramento prima del salvataggio e limite di dimensione.
  Mai una lettura automatica degli appunti.
- **DECIDE IL TITOLARE:** è una nuova fonte di cattura (spec memoria §3.2).

**K2 · Link con estratto («leggi dopo»)**
- *Valore:* un link salvato diventa un testo ricercabile con un riassunto di 3 righe, anche se la pagina sparisce.
- *Come si innesta:* `SafeWebFetcher` + `HtmlTextExtractor` (già con difese SSRF e quarantena), poi un riassunto locale
  con schema chiuso e un indice FTS come per la memoria. Parte solo se l'interruttore web è acceso.
- *Dimensione:* 2 fette, dopo K1.
- *Rischi:* una pagina ostile che prova a dare istruzioni. Il testo resta un dato non fidato e non entra mai nella
  parte fidata del prompt (`MemoryService.SplitUnverified` esiste già).

**K3 · Cartella osservata (più avanti, alto rischio)**
- PDF e testi di una cartella che scegli tu, letti in sola lettura. Servirebbe l'impianto di Recall: esclusioni,
  cifratura, filtro dei segreti. 4 fette. **DECIDE IL TITOLARE.** Non nella prima lista.

**Fonti:** Recall https://support.microsoft.com/en-us/windows/filtering-apps-websites-and-sensitive-information-in-recall-a4c28bee-e200-4a4a-b60d-c0522b404a5b
e https://blogs.windows.com/windowsexperience/2024/09/27/update-on-recall-security-and-privacy-architecture/ · Screenpipe
(licenza) https://screenpi.pe/about

---

## 7. Osservabilità degli agenti

### Cosa c'è
- `Observability/SpanStore.cs` (span locali in `assistant.db`), `AssistantTelemetry.cs` con un **elenco chiuso** di
  attributi (nessun prompt, risposta, URL o messaggio di eccezione), `SpanRecorder.cs` e `TracingHostedService.cs`.
  Gli attributi usano già i nomi `gen_ai.*` (`gen_ai.request.model`, `gen_ai.usage.*` con la cache).
- Pannelli `TracesPanel.cs`, `QualityPanel.cs`, `HealthPanel.cs`, `BudgetPanel.cs`, `OrchestratorPanel.cs`.
  `Observations/ObservationCatalog.cs` elenca le 15 fonti osservate.

### Lacuna
Gli span non seguono ancora i **nomi di operazione** standard (`invoke_agent`, `execute_tool`, `chat`). Nessuno
guarda gli andamenti: errori, latenza, salite, token per risposta. Se qualcosa peggiora piano piano, nessuno lo dice.

### Cosa dice la ricerca
- Convenzioni OpenTelemetry GenAI per gli agenti: span `create_agent`, `invoke_agent`, `plan`, `execute_tool`, con
  `gen_ai.operation.name` obbligatorio. Il contenuto (`gen_ai.input.messages`, `output.messages`,
  `system_instructions`, `tool.definitions`) è **solo su richiesta** e segnato come sensibile. Lo stato è ancora
  **Development**: conviene fissare la versione.
- Strumenti esterni: Langfuse ha il nucleo MIT ma richiede ClickHouse, Postgres, Redis e blob, troppo pesante per 6 GB
  liberi. Phoenix è Elastic License 2.0, quindi non open source OSI. OpenLIT è Apache-2.0 con ClickHouse. La scelta
  attuale (archivio interno SQLite con elenco chiuso) resta la migliore. Al massimo si aggiunge un export OTLP opzionale.

### Proposte

**O1 · Nomi standard GenAI per gli span (senza contenuto)**
- *Valore:* le tracce diventano leggibili da qualunque visualizzatore OpenTelemetry, se un giorno lo vorrai, e la
  vista «percorso di una richiesta» diventa più semplice.
- *Come si innesta:* si aggiungono `gen_ai.operation.name` e i nomi `invoke_agent {nome}` / `execute_tool {nome}`
  all'elenco chiuso di `AssistantTelemetry`. Il contenuto resta escluso, per costruzione.
- *Dimensione:* 2 fette.
- *Rischi:* le convenzioni sono ancora in sviluppo, quindi la versione si fissa in una costante e si annota.

**O2 · Percorso di un turno (cascata) con costo e tempo per passo**
- *Valore:* per una risposta lenta o costosa vedi dove è andato il tempo e il denaro.
- *Come si innesta:* `TracesPanel` + `SpanStore` per `correlation_id`, con il costo da `BudgetStore`. Si collega alla
  «Comunicazioni» della spec §5.2.
- *Dimensione:* 2-3 fette.
- *Rischi:* basso.

**O3 · Sentinelle di deriva nel punto del mattino**
- *Valore:* «Da 3 giorni le risposte locali sono 2 volte più lente», «Gli errori dell'esecutore sono passati dal 2%
  al 9%». Lo sai prima che diventi un problema.
- *Come si innesta:* aggregati giornalieri da `SpanStore` (tasso di errore, latenza p95, tasso di salita R1, token per
  risposta) confrontati con la mediana dei 14 giorni precedenti. Sopra la soglia si crea una carta per P1.
- *Dimensione:* 2 fette.
- *Rischi:* falsi allarmi nei primi giorni, quindi niente avvisi finché non ci sono 14 giorni di dati.

**Fonti:** https://raw.githubusercontent.com/open-telemetry/semantic-conventions-genai/main/docs/gen-ai/gen-ai-agent-spans.md
· https://opentelemetry.io/docs/specs/semconv/gen-ai/ · Confronto degli strumenti (fonti di fornitori)
https://langfuse.com/compare/arize-phoenix e https://mlflow.org/articles/best-open-source-llm-tracing-tools-2026/

---

## 8. Auto-miglioramento con le valutazioni

### Cosa c'è
- `Evals/FailureReviewService.cs` (OBS1d): ogni settimana raggruppa fallimenti e span falliti e chiede al cervello
  locale **fino a 5 bozze di casi**. Le route `POST /failures/review/{id}/drafts/{draftId}/accept|reject` esistono.
- `Evals/EvalRunner.cs`, `EvalGraders.cs`, `EvalHistory.cs` (legge `last.json`, `history.jsonl`, `baseline.json`
  pubblicati da `scripts/eval.ps1`), le cassette, e le suite in `evals/cases`.
- `SelfImprovement/*`: esperimenti misurati prima e dopo, il cancello di sicurezza (`ExperimentVerdict`: zero
  regressioni critiche, DEC-007) e la promozione o il rollback con l'approvazione del titolare.
- `FailureMemory/FailureMemoryStore.cs`: 180 giorni, 10.000 righe.

### Lacuna
**Una bozza accettata non diventa un caso eseguito.** `Decide` cambia solo lo `Status` in `accepted` dentro il file della
revisione: nessun codice la porta in `evals/cases`. Il cerchio fallimento → caso → controllo si ferma a metà. I segnali
impliciti (il titolare corregge, invalida un ricordo, riformula) non entrano nella memoria dei fallimenti. I prompt del
modello locale (classificatore, estrazione, riassunto) non si ottimizzano mai sui casi.

### Cosa dice la ricerca
- **GEPA** (ICLR 2026 orale, arXiv 2507.19457): l'evoluzione riflessiva dei prompt batte GRPO fino al 20% con fino a
  35 volte meno esecuzioni, e batte MIPROv2 su tutti i compiti provati, **anche con Qwen3 8B**. Un caso di fornitore
  (Databricks, non revisionato): su gemma-3-12b il JSON malformato passa dal 40% a meno del 3%.
- Conferma dalla sezione 5: le verifiche oggettive valgono più dei giudici dello stesso livello.

### Proposte

**E1 · Bozza accettata → caso nella suite → controllo di regressione**
- *Valore:* ogni errore che confermi diventa una prova automatica. Lo stesso errore non torna senza che il pannello
  Qualità lo segnali.
- *Come si innesta:* all'accettazione, la bozza (categoria, input, `expect` già strutturato) si scrive come file in
  una cartella di casi **proposti** nei dati, non nel repository. `scripts/eval.ps1` la include, e `EvalHistory` la
  mostra separata dalla base finché non è stabile per 3 esecuzioni.
- *Dimensione:* 1-2 fette.
- *Rischi:* un caso mal scritto dal modello locale, quindi il titolare vede l'`expect` prima di accettare e il caso
  resta «proposto» finché non passa una volta in verde su una versione buona.

**E2 · Segnali impliciti nella memoria dei fallimenti**
- *Valore:* la revisione settimanale trova anche gli errori che non hai segnalato in modo esplicito.
- *Come si innesta:* nuove sorgenti fisse in `FailureMemorySources`: `memory.invalidated` subito dopo una risposta che
  aveva usato quel ricordo, la risposta rifatta (R3) e il rifiuto di una proposta in chat. Solo codici e id.
- *Dimensione:* 2 fette.
- *Rischi:* rumore. La revisione raggruppa già per codice e conta le ripetizioni.

**E3 · Ottimizzazione offline dei prompt locali (in stile GEPA), proposta e mai applicata da sola**
- *Valore:* il modello piccolo sbaglia meno formato e classificazione, senza cambiare modello.
- *Come si innesta:* un esperimento in `SelfImprovement` che varia **solo** il testo del prompt di un ruolo, lo misura
  sulla suite di R2 + E1 e lo propone con il cancello `ExperimentVerdict` e l'approvazione legata all'hash. L'idea viene
  da GEPA, con un'implementazione propria in C#: DSPy e GEPA sono Python, quindi niente dipendenza.
- *Dimensione:* 4 fette.
- *Rischi:* sovradattamento a pochi casi (servono almeno 30 casi per ruolo). Un prompt ottimizzato può indebolire le
  difese, quindi le prove di sicurezza (`EvalSecurity`) devono restare tutte verdi.
- **DECIDE IL TITOLARE:** consumo di CPU notturno e soglia minima di casi.

**Fonti:** GEPA https://arxiv.org/abs/2507.19457 (ICLR 2026 https://iclr.cc/virtual/2026/oral/10009494; documentazione
https://gepa-ai.github.io/gepa/, licenza del repo da verificare; solo l'idea, nessun codice) ·
Cookbook https://huggingface.co/learn/cookbook/dspy_gepa

---

## 9. Note sulle altre aree mappate (nessuna proposta prioritaria)
- **Orchestration / Missions / Goals:** il coordinatore (`Orchestration/Coordinator/*`, 14 file) e la coda delle
  missioni sono maturi. Le proposte P1 e P3 usano `GoalService` (scadenze, `NextAction`) senza toccarli.
- **Budget:** `UsageGuard` (702 righe) copre già i tetti per giorno e per missione. R1 e P3 lo usano.
- **Opportunities / Research:** pipeline deterministica. K2 riusa il fetch sicuro.
- **Identity / Profile:** profilo proposto e mai sopra le regole (TASK-048 in corso). M1 non deve toccare le regole del
  profilo, solo la memoria.
- **Mcp:** pin di server e strumenti con SHA-256 (MCP1a). Nessuna lacuna emersa in questa ricerca.
- **Health / Perception:** la diagnosi e i sensi sono pronti. M2 usa le sonde per la RAM.
- **Android:** congelato (DEC-040). Nessuna proposta: V3 e P2 valgono per il PC. Se il titolare riapre il telefono,
  il digest P2 è la prima cosa da portarci (consegna a orari fissi).

---

## 10. Le 15 funzioni in ordine di convenienza (valore ÷ dimensione)

Valore: A = alto, M = medio. Fette = parti da al massimo 300 righe. **DT** = DECIDE IL TITOLARE prima di iniziare.

| # | Funzione | Area | Valore | Fette | Dipende da | DT |
|---|---|---|---|---|---|---|
| 1 | **E1** Bozza accettata → caso di valutazione | Valutazioni | A | 1-2 | — | — |
| 2 | **M4** Risposte «prima / ora» con le date | Memoria | M | 1 | — | — |
| 3 | **M1** Contraddizioni in vista | Memoria | A | 3 | — | — |
| 4 | **P2** Avvisi raggruppati a orari fissi | Proattività | A | 2 | — | **DT** (orari) |
| 5 | **V2** Prima voce = voce di Windows | Voce | A | 1-2 | — | **DT** (ascolto) |
| 6 | **P1** Punto del mattino curabile | Proattività | A | 3 | (M1, O3 opzionali) | — |
| 7 | **M3** Ricordi usati e dormienti | Memoria | M | 2 | — | — |
| 8 | **O3** Sentinelle di deriva | Osservabilità | M | 2 | P1 | — |
| 9 | **S2** Contro l'approvazione automatica | Sicurezza UX | M | 2 | — | — |
| 10 | **V1** Spike STT (TASK-023): Whisper.net contro Parakeet | Voce | A | 3 | — | **DT** (motore, download) |
| 11 | **S4** «Perché?» per le risposte in chat | Sicurezza UX | M | 2 | — | — |
| 12 | **R3** Misura del rimpianto del router | Modelli | M | 2 | — | — |
| 13 | **K1** «Ricorda questo» dal vassoio | Cattura | A | 3 | (M2 per ordinare) | **DT** (nuova fonte) |
| 14 | **M2** Sonno v1 (proposte notturne) | Memoria | A | 4 | — | **DT** (orario, RAM) |
| 15 | **R1** Cascata con verifica oggettiva | Modelli | A | 3 | R3 | **DT** (tetto di spesa) |

Fuori dai primi 15, da considerare dopo: R2 (banco dei modelli, 3 fette), O1 (nomi GenAI, 2), S3 (annulla entro 24
ore, 3, **DT**), P3 (routine a parole, 3, **DT**), V3 (riepilogo a voce, 1, dopo P1 + V2), E2 (segnali impliciti, 2),
E3 (ottimizzazione dei prompt, 4, **DT**), K2 (link con estratto, 2), P4 (momento giusto, 2), V4 (fine turno, 2),
S1 (anteprima: è già PANEL-P14, qui solo il contratto dati), K3 (cartella osservata, 4, **DT**).

**Ordine consigliato per la prima tornata (circa 14 fette):** E1 → M4 → M1 → P2 → P1. Sono cinque funzioni che si
sostengono a vicenda: le contraddizioni e le sentinelle finiscono nel riepilogo, e il riepilogo arriva nel digest. Più
V2 e V1 appena il titolare può ascoltare e misurare sul suo PC.

## Limiti di questa ricerca
- Molti risultati web sono abstract arXiv o pagine di fornitori. I numeri dei fornitori (memoria, osservabilità, modelli
  piccoli) non sono indipendenti.
- Licenze verificate sulla pagina ufficiale: Whisper.net (MIT), Parakeet v3 (CC-BY-4.0), Kokoro (Apache-2.0, voci
  italiane voto C), Smart Turn v3 (BSD-2-Clause), modelli openWakeWord (CC BY-NC-SA 4.0). Da **ricontrollare sul file
  LICENSE** prima di adottarle: piper1-gpl, voci Piper singole, Chatterbox, Qwen3-TTS, repo GEPA e repo TOKI.
- Non è stato misurato nulla sul PC del titolare: le prestazioni della voce e dei modelli locali sono ipotesi fino a
  TASK-023 e R2.
- Le dimensioni in fette sono stime da lettura del codice, non da prototipi.

## Storico
- 2026-11-27: prima versione (subagente di ricerca). Nessun altro file modificato.
