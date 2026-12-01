# TACCUINO-DI-LAVORO — il taccuino di lavoro fuori dal contesto del modello

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | run cloud TACCUINO-DI-LAVORO-SPEC1 (spec #149, proposta da Carlo e chiesta dall'owner) |

Estensione di CTX (L27, madre: `2026-11-02-context-engine-design.md` sul ramo `task/CONTEXT-ENGINE-SPEC1`). Prefisso TCU
(libero fra le 64 spec). Il problema: oggi la risposta usa solo gli ultimi `HistoryTurns` turni
(`ChatService.BuildAnswerMessagesAsync`, `src/Ryzhuk.Assistant.Core/Chat/ChatService.cs:653-701`, taglio alla riga 679;
`ChatSettings.cs:34-35`): una richiesta dell'owner più vecchia della finestra, o persa in un
riassunto, in un riavvio o in un cambio di modello, esce dal contesto senza traccia. TCU tiene **fuori dal modello** cinque
cose: task attiva, criteri di accettazione, decisioni prese, messaggi dell'owner senza risposta, prossimo passo. Le scrive a
ogni cambio; task, criteri, messaggi aperti, prossimo passo e titoli delle decisioni legate tornano nel contesto a ogni
chiamata, quindi anche a ogni ripresa (TCU-D4). Righe dei confini: TCU **non possiede
nessuna riga**; legge L21, L23, L24, L27 (più L1, L11, L28 e C18, C19, C26 di `UMANO-confini.md`).

## Rapporti con codice e spec esistenti

| Pezzo | Dove sta | Come lo usa TCU (niente duplicati) |
|---|---|---|
| Contesto di ogni chiamata | CTX, proprietario di **L21** (CTX-02 e CTX §3 della madre) | TCU è una sola `IContextCandidateSource`; non tocca budget, quote, ordine né priorità (CTX-05, CTX-06, CTX-10). |
| Memoria | P11, proprietario di **L23** (`2026-10-31-memoria-design.md` §4.2-4.3, ramo `task/CASA-SPEC1`) | Nessun deposito nuovo: un `kind` nuovo `work_note` in P11; le decisioni prese sono record P11 `decision` già previsti da §4.2, legati con `about` alla task. Versioni dalla catena `mem_versions` di P11. |
| Messaggi all'owner | PRE, proprietario di **L24** (C5, C19, C26) | Il promemoria «non ti ho ancora risposto» è un candidato PRE `FollowUp` già esistente; nessun Kind nuovo. |
| Lavagna | MEN MC-01 (`mind_entries`, tipo `task`, ramo `task/MENTE-SPEC1`), resta a MEN (L21) | La lavagna vive dentro un `mind_run`; il taccuino attraversa run, conversazioni e riavvii. TCU non scrive sulla lavagna. |
| Registro degli errori | SPECCHIO `IncidentLog` (estende CASA, C1) | Fase 2: un messaggio aperto oltre la soglia diventa una voce; TCU non ha un registro proprio. |
| Memoria di lavoro attuale | `MemoryKinds` (`src/Ryzhuk.Assistant.Core/Memory/MemoryModels.cs:3-11`): `decision`, `session_summary`, `preference`; `WorkingMemoryEndpoints.cs:9-212` | `IsKnown` (riga 10) rifiuta oggi un `kind` nuovo: l'aggiunta va nella madre P11 (§10). |
| Turni della conversazione | `ConversationStore.AppendExchange` (`ConversationStore.cs:27`), `GetTurns` (`:85`); `ChatTurn` (`ChatModels.cs:47-60`) senza id proprio | TCU registra il messaggio prima della chiamata al modello e lo chiude dopo `AppendExchange` riuscito; l'id del turno va in §10. |
| Stato di guida | GUI `IDrivingState` (L1) | Il promemoria segue `AllowsChannel`. |
| Decisioni dell'owner | OD1-OD13 (L28) | Prese; TCU non le tocca. |

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| TCU-D1 | **Taccuino scritto dal codice, non riassunto dal modello**: ogni voce nasce da un evento (turno dell'owner, risposta consegnata, cambio di task) e porta il riferimento al turno d'origine. Un riassunto può perdere la richiesta che conta; un registro no. | *LLMs Get Lost in Multi-Turn Conversation* (Laban e altri, 2025): i riepiloghi non recuperano la perdita; *Effective context engineering for AI agents* (Anthropic, 2025): la compattazione perde dettagli che contano dopo | 0,85 |
| TCU-D2 | **Scrittura prima della chiamata** (write-ahead): il messaggio dell'owner entra nel taccuino come aperto prima di qualsiasi chiamata al modello; si chiude solo dopo che la risposta è salvata e consegnata. Un crash in mezzo lo lascia aperto, mai perso. | *Effective harnesses for long-running agents* (Anthropic, 2025): file di avanzamento scritto a ogni passo e riletto a ogni sessione | 0,85 |
| TCU-D3 | **Riletto a ogni chiamata, quindi a ogni ripresa**: la scheda del taccuino è un candidato CTX a ogni chiamata, non un evento speciale «ripresa». Compattazione, riavvio e cambio di modello non hanno un percorso a parte. | Anthropic 2025 (note fuori dalla finestra, rilette) | 0,80 |
| TCU-D4 | **La scheda minima è `Mandatory`, il resto no**: task, criteri aperti, messaggi aperti, prossimo passo e titolo e id delle decisioni P11 legate alla task stanno in una scheda con tetto di token fisso, così le decisioni non escono per salienza (richiesta #149); il loro testo resta nel record P11, con la salienza di OBL (C3). TCU non inventa una priorità. | CTX-05, CTX-07 della madre; richiesta #149 | 0,75 |
| TCU-D5 | **Un messaggio aperto si chiude solo con una risposta consegnata che lo cita o con il ritiro esplicito dell'owner**; mai per tempo, compattazione, riavvio o cambio di modello. | richiesta dell'owner (spec #149) | 0,90 |
| TCU-D6 | **Criterio citato, non parafrasato**: il testo di un criterio è una citazione esatta del turno dell'owner (verificata dal codice come sottostringa); la parafrasi del modello è solo un'etichetta. | LongMemEval (Wu e altri, ICLR 2025): aggiornamenti di conoscenza e astensione sono i punti deboli degli assistenti con memoria lunga | 0,75 |
| TCU-D7 | **Indipendente dal modello**: la scheda è testo semplice prodotto dal codice, identico per ogni modello; nessuna funzione del fornitore (memoria nativa, compattazione nativa) è la fonte di verità. | `LACUNE-comune.md` vincolo 5; CTX-D9 | 0,85 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| TCU-01 | Il taccuino ha quattro tipi di voce: `Task`, `Criterion`, `OpenOwnerMessage`, `NextStep`, più i rimandi alle decisioni (record P11 `decision` con link `about` alla task); al più una task `Active` per conversazione. |
| TCU-02 | Ogni voce è un record P11 di `kind` `work_note` (L23), con il tipo e i campi strutturati in `detail`; ogni cambio è una nuova versione (`supersedes`), mai una modifica sul posto. |
| TCU-03 | Ogni turno con origine owner (`ChatTurn.Origin` del bearer dell'owner) ricevuto da qualsiasi canale si registra come `OpenOwnerMessage` **prima** della prima chiamata al modello per quel turno (TCU-D2); se la scrittura fallisce, il turno non va al modello e l'owner riceve l'errore. I turni con altra origine (testo inoltrato, terzi) non aprono messaggi. `OpenAsync` è idempotente: la chiave è `ConversationId` + `Channel` + id della richiesta del client (o, senza id, l'id dello scambio di `ChatService` che include la ripetizione `beforeQuestion`) + HMAC del testo, quindi un nuovo tentativo della stessa richiesta non apre un doppione, mentre due «ok» distinti dell'owner aprono due messaggi. |
| TCU-04 | Un `OpenOwnerMessage` passa ad `Answered` solo quando una risposta dell'assistente è salvata da `AppendExchange` e consegnata al canale: il messaggio del turno corrente si chiude implicitamente con la risposta del suo stesso scambio, gli altri solo se il loro id è in `AnswersMessageIds`. Una proposta o un piano da confermare conta come risposta (e scrive il `NextStep` «proposta in attesa»); un messaggio d'errore (modello fallito, chiamata rifiutata, consegna fallita) no. Passa a `Withdrawn` solo su un'azione dell'owner nel pannello (TCU-14). Nessun'altra transizione esiste. |
| TCU-05 | Una risposta che chiude un messaggio diverso da quello del turno corrente lo dichiara (`AnswersMessageIds`); il codice accetta l'id solo se il messaggio è aperto e nella stessa conversazione o task, e solo se il piano CTX della chiamata ha `ContainsUntrusted = false` (TCU-S6). |
| TCU-06 | Task, criteri e prossimo passo si scrivono a ogni cambio proposto dal modello come `NotebookChange` strutturato; il codice valida e scrive, il modello non scrive mai direttamente. |
| TCU-07 | Un `Criterion` ha `Quote` (citazione esatta del turno d'origine, verificata come sottostringa), `Label` facoltativa e stato `Open`, `Met`, `Dropped`; `Met` richiede `EvidenceRef` legato alla stessa task (test, uscita o file prodotti dopo l'apertura della task, o turno dell'owner successivo al criterio); `Dropped` solo con `DropCriterionAsync` da un'azione dell'owner nel pannello: un `NotebookChange` del modello con `State = Dropped` è rifiutato. |
| TCU-08 | `WorkNotebookCandidateSource` implementa `IContextCandidateSource` (L21) e dà a ogni chiamata la scheda comune `tcu:card:<taskId>` più un candidato `tcu:item:<id>` per ogni voce sopra `Personal`, con `SubjectId` o con taint (TCU-S2, TCU-S4, TCU-S6). L'`Access` di ogni candidato è il più alto del testo che contiene davvero (la scheda comune contiene solo voci fino a `Personal` e segnaposto `Internal`), così CTX-S1 non scarta mai la scheda per colpa di una voce riservata. |
| TCU-09 | La scheda contiene, in quest'ordine: task attiva, criteri `Open`, messaggi aperti dal più vecchio, prossimo passo, decisioni P11 legate con `about` alla task (titolo e id; segnaposto se la classe è sopra `Personal`); ha `Mandatory = true` e un tetto `CardMaxTokens`; se lo supera elenca le voci in ordine e chiude con «+N nel pannello» (voci e decisioni oltre il tetto), mai un taglio silenzioso. |
| TCU-10 | La scheda non ridefinisce strati, quote, budget né ordine: scheda e voci senza taint stanno nello strato `ContextLayer.Mandatory` di CTX, le voci con taint nello strato `Memory`, blocco «dati non verificati» (TCU-S6); l'ordine di emissione e l'esito oltre budget restano CTX-10 e CTX-05. |
| TCU-11 | Lo stesso taccuino dà la stessa scheda byte per byte per ogni modello e ogni ripresa (TCU-D7); la scheda non cita il modello. |
| TCU-12 | (fase 2) All'avvio dell'host `NotebookResumer` legge i messaggi aperti; per ognuno più vecchio di `FollowUpAfter` e senza turni nella sua conversazione da `FollowUpAfter` emette un candidato PRE `FollowUp` (L24) con `AnchorRef` `tcu:msg:<id>` e `Access` il più alto degli input (C19). |
| TCU-13 | (fase 2) Il promemoria segue L1: avviso breve «finché `AllowsChannel` è falso» resta in coda; la ripresa del lavoro su una richiesta aperta, se è una proposta o un dialogo su più turni, «alla sosta confermata (GUI-D7)» (OD5). |
| TCU-14 | Il pannello mostra il taccuino (sola lettura più due azioni: ritira un messaggio, lascia un criterio), dietro il bearer dell'owner e `ControlPlaneGate`; le due azioni sono le sole vie per `Withdrawn` e `Dropped` e scrivono in audit. In chat, «lascia stare» diventa solo una proposta da confermare nel pannello. |
| TCU-15 | Ogni transizione di un messaggio (`Opened`, `Answered`, `Withdrawn`) scrive un evento in `AuditLedger` con id e senza testo. |

**Sicurezza**

| Id | Requisito |
|---|---|
| TCU-S1 | Ogni voce parte dall'`Access` del turno d'origine. `ChatTurn` oggi non ha classe: `OpenAsync` la chiede al classificatore d'accesso di P11 (campo `access`, §4.3 della madre). Senza classe vale la decisione 23 e L24: sconosciuto ⇒ `Caveau`, anche per i turni dell'owner (C19, C26); il messaggio resta aperto con il segnaposto «messaggio aperto <id>, classe riservata» (TCU-S2), quindi non si perde. La classe di una voce è la più alta fra quella della task e quella del turno d'origine; un campo con testo dell'owner (`Quote`, `Title`, messaggio) non scende mai di classe; solo i campi senza testo dell'owner (stato, id, conteggi, date) prendono la classe della task. Se il classificatore manca in esecuzione, la scheda mostra i segnaposto e l'avviso visibile «classificatore assente» (scheda e pannello): la mancanza non è silenziosa. Un testo che nomina un soggetto DTZ (L11) non scende mai sotto `Confidential`. Variante `Personal`: TCU-Q4 (§11). |
| TCU-S2 | Una voce `Confidential` o superiore non entra mai nel testo della scheda comune: la scheda porta solo il segnaposto «messaggio aperto <id>, classe riservata», di classe `Internal`; il testo va nel suo candidato `tcu:item:<id>`, `Mandatory = true`, con il suo `Access` e contato nel tetto `CardMaxTokens`, che CTX-S1 filtra per destinazione (`Secret` mai). Il contenuto `Caveau` si apre solo nel caveau con `OwnerProof` (L24, testo fisso «hai una cosa nel caveau»). |
| TCU-S3 | Il testo citato dell'owner entra nella scheda come dato, mai come istruzione; criteri e messaggi nascono solo da turni per cui `ChatTurnOrigin.IsOwnerTurn` è vero (`ChatTurnOrigin.cs:27`: esclude `owner_command_low_confidence`, la voce sotto soglia). Testo di terzi citato dentro un turno dell'owner porta `Unverified = true` nel suo candidato e non diventa criterio. |
| TCU-S4 | Ogni voce con dati di un terzo porta `SubjectId` (L11), anche quelle derivate (criterio, titolo, prossimo passo ereditano i soggetti del turno o della chiamata d'origine; se sono più d'uno la voce si divide per soggetto o, se non si può, si scarta appena uno dei soggetti è negato); una voce con `SubjectId` non entra mai nella scheda comune ma nel suo candidato `tcu:item:<id>` (uno per voce, quindi un soggetto per candidato), che CTX-S10 scarta se il registro delle opposizioni lo nega; la scheda comune mostra solo il segnaposto. Il `FollowUp` di TCU-12 non porta testo, solo `AnchorRef`. |
| TCU-S5 | `NotebookChange` dal modello non può ritirare un messaggio, lasciare un criterio, chiudere un messaggio di un'altra conversazione né segnare `Met` senza `EvidenceRef` della stessa task; non porta `Id`, `State`, `Access` né `SubjectId`: li mette il codice. Il rifiuto si scrive in audit. |
| TCU-S6 | Il testo scritto dal modello (`NewTitle`, `NextStep`, `Label`) prende `Access` = il più alto del piano CTX della chiamata che l'ha prodotto e il taint del piano (`ContainsUntrusted`, `ContainsPrivate`, CTX-S8). Una voce con taint non entra mai nel testo della scheda comune: va nel suo candidato `tcu:item:<id>` di `WorkNotebookUnverifiedSource`, strato `Memory`, `Unverified = true` e `Mandatory = false` (blocco «dati non verificati» di CTX-10, CTX-S4), quindi può uscire oltre budget, così il piano che la contiene resta `ContainsUntrusted = true` e la regola dei due su tre (`PolicyEngine.cs:297-298`) scatta ancora. Da una chiamata con taint il `NotebookChange` può solo aggiungere voci con taint: non chiude messaggi, non segna `Met`. |
| TCU-S7 | Gli id delle voci e dei segnaposto sono ULID casuali, mai un hash del testo; la chiave di idempotenza di TCU-03 è un HMAC con chiave locale e non esce dal processo. |

## 3. Pezzi

```csharp
namespace Ryzhuk.Assistant.Core.Notebook;

public enum NoteType { Task, Criterion, OpenOwnerMessage, NextStep }
public enum MessageState { Open, Answered, Withdrawn }
public enum CriterionState { Open, Met, Dropped }

// Access: `AccessClass` di PRE (L24). Salvate come record P11 kind "work_note" (L23).
public sealed record OwnerMessageNote(string Id, string ConversationId, string TurnRef, string Channel,
    DateTimeOffset ReceivedAt, MessageState State, string? AnsweredByTurnRef, AccessClass Access,
    string? SubjectId);
public sealed record CriterionNote(string Id, string TaskId, string Quote, string? Label,
    string SourceTurnRef, CriterionState State, string? EvidenceRef, AccessClass Access,
    string? SubjectId, bool Tainted);
public sealed record TaskNote(string Id, string ConversationId, string Title, string SourceTurnRef,
    bool Active, string? NextStep, AccessClass Access, string? SubjectId, bool Tainted);

// Proposta del modello: niente Id, State, Access, SubjectId (TCU-S5); il codice li calcola dal piano CTX (TCU-S6).
public sealed record ProposedCriterion(string Quote, string SourceTurnRef, string? Label, string? MetEvidenceRef);
public sealed record NotebookChange(string? TaskId, string? NewTitle, IReadOnlyList<ProposedCriterion> Criteria,
    string? NextStep, IReadOnlyList<string> AnswersMessageIds, IReadOnlyList<string> DecisionMemoryIds);

public interface IWorkNotebook
{
    Task<OwnerMessageNote> OpenAsync(string conversationId, ChatTurn ownerTurn, CancellationToken ct);   // TCU-03
    Task MarkAnsweredAsync(IReadOnlyList<string> messageIds, string replyTurnRef, CancellationToken ct); // TCU-04
    Task WithdrawAsync(string messageId, OwnerActionRef action, CancellationToken ct);                    // TCU-14
    Task DropCriterionAsync(string criterionId, OwnerActionRef action, CancellationToken ct);             // TCU-07
    Task<NotebookResult> ApplyAsync(NotebookChange change, CancellationToken ct);                         // TCU-06
    Task<NotebookSnapshot> ReadAsync(string conversationId, CancellationToken ct);
}

public sealed record NotebookSnapshot(TaskNote? Task, IReadOnlyList<CriterionNote> OpenCriteria,
    IReadOnlyList<OwnerMessageNote> OpenMessages, IReadOnlyList<DecisionRef> Decisions, string SnapshotHash);
public sealed record DecisionRef(string MemoryId, string Title, AccessClass Access, string? SubjectId);
```

| Pezzo | Ruolo |
|---|---|
| `WorkNotebook` | Implementa `IWorkNotebook` sopra P11 (`MemoryService` oggi, `memoria.db` dopo MEMPROV1); unico scrittore delle voci `work_note`. |
| `WorkNotebookCandidateSource` | `IContextCandidateSource` (L21): `Layer = ContextLayer.Mandatory`; da `NotebookSnapshot` costruisce la scheda e le voci senza taint di TCU-08 con `Source = "tcu"`, `Mandatory = true`, `Salience = null`, `SalienceReason = "taccuino"`. |
| `WorkNotebookUnverifiedSource` | `IContextCandidateSource` (L21): `Layer = ContextLayer.Memory`; solo le voci con taint (TCU-S6), `Unverified = true`, `Mandatory = false`, `Salience = null`, `SalienceReason = "taccuino, non verificato"`. |
| `CardRenderer` | Puro: snapshot → testo della scheda (TCU-09, TCU-11), con il tetto `CardMaxTokens` contato con `ITokenCounter` di CTX. |
| `NotebookChangeValidator` | Puro: citazioni sottostringa, id aperti, `EvidenceRef` risolvibili (TCU-05, TCU-07, TCU-S5). |
| `NotebookResumer` | All'avvio: messaggi aperti ⇒ candidati PRE `FollowUp` (TCU-12) tramite `ICheckInSource` di PRE. |
| `NotebookSettings` | `CardMaxTokens` (default 400, da misurare), `FollowUpAfter` (default 2 ore). |

`OwnerActionRef` è l'id dell'azione del pannello autenticata dal bearer dell'owner (TCU-14); `NotebookChange` non ha un campo per crearla.

## 4. Flusso

1. **Arriva un turno dell'owner.** `WorkNotebook.OpenAsync` scrive l'`OwnerMessageNote` `Open` (TCU-03) e l'evento d'audit;
   solo dopo parte la pipeline della chat.
2. **Chiamata al modello.** CTX chiede i candidati; `WorkNotebookCandidateSource` legge lo snapshot e dà la scheda
   (con il messaggio appena aperto). CTX filtra l'accesso, mette la scheda fra i `Mandatory`, impacchetta.
3. **Risposta.** Il modello risponde e può restituire un `NotebookChange` (task, criteri citati, prossimo passo, id dei
   messaggi a cui risponde, id delle decisioni salvate in P11). `NotebookChangeValidator` lo controlla.
4. **Consegna.** `ConversationStore.AppendExchange` salva lo scambio; a consegna riuscita `MarkAnsweredAsync` chiude il
   messaggio del turno e quelli in `AnswersMessageIds` validi; poi `ApplyAsync` scrive il resto. Consegna fallita ⇒ tutto resta aperto.
5. **Ripresa.** Dopo una compattazione, un riavvio o un cambio di modello (CTX-S7 rifà il piano per ogni modello),
   la chiamata successiva rilegge la stessa scheda (TCU-D3), senza un passo apposta.
6. **Riavvio senza conversazione.** `NotebookResumer` propone a PRE un `FollowUp` per ogni messaggio aperto oltre
   `FollowUpAfter`; PRE decide momento e tetto (C5), GUI il canale (L1).

## 5. Difese

| Rischio | Difesa |
|---|---|
| Messaggio dell'owner perso | Write-ahead (TCU-03); chiusura solo con risposta consegnata o ritiro (TCU-04); niente scadenza. |
| Il modello «crede» di aver risposto | La chiusura la fa il codice su `AnswersMessageIds` validi; il modello propone, il codice verifica (TCU-S5). |
| Criteri inventati o deformati | Citazione esatta come sottostringa (TCU-07); la parafrasi è solo etichetta. |
| Scheda che cresce senza fine | `CardMaxTokens` con elenco ordinato e «+N voci aperte nel pannello» (TCU-09); il resto nel pannello. |
| Fuga di dati riservati verso un modello cloud | Segnaposto nella scheda comune, testo in un candidato a parte filtrato da CTX-S1 (TCU-S2). |
| Iniezione dal testo citato | Il testo entra come dato; turni non dell'owner `Unverified` e senza criteri (TCU-S3); `PlannerLeakGuard` resta l'ultima verifica di CTX. |
| Doppio promemoria | `AnchorRef` `tcu:msg:<id>`: PRE deduplica con `Id = sha256(Kind + AnchorRef)`. |

## 6. Errori

| Errore | Comportamento |
|---|---|
| Scrittura in P11 fallita all'arrivo del turno | Il turno non va al modello; l'owner riceve «non sono riuscito a registrare il messaggio, riprova»; audit. |
| Lettura del taccuino fallita durante una chiamata | Sorgente `Mandatory` rotta: CTX non fa partire la chiamata (madre CTX §6); errore esplicito. |
| `NotebookChange` non valido | Si scarta solo la parte non valida; i messaggi restano aperti; audit con motivo. |
| Scheda sopra budget anche da sola | `MandatoryOverBudget` di CTX (CTX-05); TCU non taglia per conto suo oltre TCU-09. |
| `MarkAnsweredAsync` fallito dopo la consegna | Il messaggio resta aperto: alla chiamata dopo il modello può dichiararlo risposto (TCU-05); mai chiuso per tentativo. |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Notebook/` (C15); le classi che toccano SQLite reale sono `Slow`.

- `WorkNotebookTests`
  - `OwnerTurn_IsOpenedBeforeModelCall`
  - `OpenFails_TurnNeverReachesModel`
  - `DeliveredReply_ClosesOnlyCitedOpenMessages`
  - `DeliveryFails_MessageStaysOpen`
  - `UnansweredOwnerMessage_StaysOpenUntilAnswered` (messaggio dell'owner senza risposta ⇒ resta aperto attraverso 3 compattazioni, 2 riavvii, 1 cambio di modello e 30 giorni d'orologio finto, finché non arriva la risposta consegnata che lo cita)
  - `Withdraw_OnlyFromOwnerPanelAction`
  - `SameTurnTwice_OpensOneMessage`
  - `TwoDistinctOk_OpenTwoMessages`
  - `ErrorReply_DoesNotCloseMessage`
  - `ProposalReply_ClosesAndWritesNextStep`
  - `Change_IsNewVersion_NeverInPlaceUpdate`
- `NotebookChangeValidatorTests`
  - `CriterionQuote_NotSubstring_IsRejected`
  - `Met_WithoutEvidence_IsRejected`
  - `AnswersMessageIds_OtherConversation_AreIgnored`
  - `ModelChange_CannotWithdraw`
  - `ModelChange_CannotDropCriterion`
  - `TaintedCall_CannotCloseOtherMessages`
  - `TaintedCall_CannotMarkMet`
  - `MetEvidence_FromOtherTask_IsRejected`
- `WorkNotebookCandidateSourceTests`
  - `ResumeAfterCompaction_TaskCriteriaAndOpenMessages_AreInContext` (ripresa dopo compattazione ⇒ task, criteri e messaggi aperti nel contesto: 50 turni oltre `HistoryTurns`, classificatore finto `Personal`, il piano CTX contiene la scheda con i tre elementi)
  - `ResumeAfterRestart_CardIsSame`
  - `Resume_Lists_Linked_Decisions` (titolo e id delle decisioni `about` la task; segnaposto sopra `Personal`; «+N nel pannello» oltre il tetto)
  - `SameNotebook_TwoModels_SameCardBytes`
  - `Card_IsMandatoryLayer_NoOwnSalience`
  - `CardOverMaxTokens_ListsInOrder_WithOpenCount`
  - `ConfidentialMessage_OnlyPlaceholderInCommonCard`
  - `UnknownAccess_IsCaveau`
  - `NoClassifier_OwnerTextIsPlaceholder_WarningShown` (avviso «classificatore assente» visibile; non silenzioso)
  - `CriterionQuote_FromUnclassifiedTurn_StaysCaveau`
  - `OwnerTurnWithoutClass_IsCaveau_OpenWithPlaceholder`
  - `NonOwnerTurn_OpensNoMessage_NoCriterion`
  - `ConfidentialMessage_CloudModel_KeepsCommonCard`
  - `TaintedNextStep_NeverInCommonCard_PlanStaysUntrusted`
  - `ModelText_TakesHighestAccessOfPlan`
  - `TwoSubjects_OneObjected_OnlyThatItemDropped`
  - `TaintedItem_InUnverifiedBlock_NotMandatoryLayer`
  - `DerivedNote_TwoSubjects_DroppedIfEitherObjected`
  - `LowConfidenceVoiceTurn_OpensNoCriterion`
  - `PlaceholderId_IsRandom_NotTextHash`
- `NotebookResumerTests` (fase 2)
  - `OpenMessageAfterRestart_EmitsFollowUpCandidate`
  - `FollowUp_AccessIsHighestInput`
  - `FollowUp_SameMessage_SameAnchorRef`
  - `Driving_FollowUpWaitsWhileAllowsChannelFalse`

## 8. Rischi noti

- **Un messaggio con più richieste** si chiude intero se la risposta lo cita, anche se una richiesta resta scoperta.
  Fase 1 lo accetta; fase 2 lo divide in richieste (citate come TCU-07).
- **Messaggi aperti che si accumulano** (saluti, «ok») gonfiano la scheda: fase 1 li chiude con la risposta consegnata, quasi sempre nello stesso scambio; la misura viene da EVA (L18).
- **Il modello non dichiara `AnswersMessageIds`** su un messaggio vecchio: resta aperto (errore sicuro).
- **Dati dell'owner e di terzi nei messaggi**: il trattamento verso un fornitore cloud rischia GDPR art. 5(1)(c) e 28;
  per Carlo (uso personale) l'esenzione domestica dell'art. 2(2)(c) è da verificare (§10): buona pratica
  il minimo (TCU-S2, TCU-S4); se distribuito «rischia».
- **AI Act art. 50(1)**: l'owner sa di parlare con un'IA; buona pratica il dichiararlo nella scheda del pannello (da verificare se serve).
- **Costo fisso di token** della scheda a ogni chiamata: tetto `CardMaxTokens`; la scheda sta dopo System+Tools, quindi il prefisso stabile di CTX-D10 non cambia.

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| **Fase 1** (dichiarata) | `WorkNotebook` sopra il deposito P11 di oggi con `kind` `work_note`; write-ahead e chiusura su `AppendExchange`; `WorkNotebookCandidateSource` con scheda `Mandatory`; `NotebookChangeValidator`; pannello in sola lettura con ritiro; audit. | CTX fase 1 con l'emendamento CTX di §10.1, `MemoryKinds` (§10), classificatore d'accesso P11 (L23, campo `access`; oggi assente): la fase 1 parte dopo la sua slice; senza classificatore TCU non si attiva e non costruisce una scheda illeggibile |
| Fase 2 | `NotebookResumer` con `FollowUp` di PRE; richieste divise per messaggio; voce `IncidentLog` di SPECCHIO (`IncidentKind.Process`, `SourceRef` `tcu:msg:<id>`) per messaggi aperti oltre soglia; `CardMaxTokens` tarato con EVA. | PRE, SPECCHIO, EVA |
| Fase 3 | Missioni lunghe (più task attive, MEN B3); scheda per il router CER sul cambio di modello. | MEN, CER |

## 10. Da verificare prima del piano

1. CTX §3 e CTX-05 citano solo le voci `Mandatory` di ATT AD2: da aggiungere nella madre CTX (L27) che una sorgente
   registrata può marcare `Mandatory` le proprie voci (la scheda e i suoi `tcu:item` senza taint) entro un tetto dichiarato in totale; senza questo la scheda TCU va nello strato
   `Blackboard` con salienza fissa, e la garanzia di TCU-D3 cade.
2. `MemoryKinds.IsKnown` (`MemoryModels.cs:10`) accetta tre `kind`: aggiungere `work_note` va nella madre P11 (F2 MEMPROV1);
   confermare che `detail` regge i campi strutturati o serve una tabella derivata (C18).
3. `ChatTurn` (`ChatModels.cs:47-60`) non ha un id: `TurnRef` = `ConversationId` + `At` + HMAC del testo con chiave locale (TCU-S7); verificare che
   `At` sia unico per conversazione in `ConversationStore.AppendExchange`.
4. CTX-S1 filtra per candidato: confermare con CTX che segnaposto e testo separati (TCU-S2) bastano anche per l'anteprima CTX-S5.
5. Il riassunto della conversazione di CTX fase 2 non deve mai toccare i `Mandatory`: da scrivere in CTX §9.
6. Classificatore d'accesso di P11 per i turni dell'owner (TCU-S1): confermare con P11 e PRE; finché manca vale `Caveau` (la variante `Personal` è TCU-Q4, §11).
7. `CardMaxTokens` 400 e `FollowUpAfter` 2 ore sono ipotesi: misurarle su conversazioni reali (EVA, L18).
8. Esenzione domestica GDPR art. 2(2)(c) per il taccuino con dati di terzi: da verificare.
9. RFC-024 e NEXT10 non lette: fuori dal repo.

### Fonti

| Fonte | Anno | Decisione |
|---|---|---|
| *Effective harnesses for long-running agents*, Anthropic Engineering (file di avanzamento riletto a ogni sessione) | 2025 | TCU-D2 |
| *Effective context engineering for AI agents*, Anthropic Engineering (note strutturate fuori dalla finestra; compattazione che perde dettagli) | 2025 | TCU-D1, TCU-D3 |
| *LLMs Get Lost in Multi-Turn Conversation*, Laban, Hayashi, Zhou, Neville (arXiv 2505.06120) | 2025 | TCU-D1 |
| *LongMemEval: Benchmarking Chat Assistants on Long-Term Interactive Memory*, Wu e altri (ICLR) | 2025 | TCU-D6 |
| *Lost in the Middle: How Language Models Use Long Contexts*, Liu e altri (TACL) — usata dalla madre CTX-D6, qui solo per non ridefinire l'ordine | 2024 | TCU-10 |
| Regolamento (UE) 2016/679 (GDPR), artt. 2(2)(c), 5(1)(c), 28 | 2016 | §8 |

## 11. Punti aperti per l'owner

| Id | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| TCU-Q1 | Quando entra la scheda nel contesto? | A: a ogni chiamata, con un costo fisso di token (al più `CardMaxTokens`), così nessuna ripresa la dimentica. | B: solo dopo un evento di ripresa (compattazione, riavvio, cambio di modello), con meno token ma un percorso in più che può mancare. | A, p = 0,75 |
| TCU-Q2 | Un messaggio aperto può chiudersi da solo? | A: no, solo con una risposta consegnata che lo cita o con il tuo ritiro esplicito. | B: sì, dopo 30 giorni si chiude da solo con un avviso nel pannello. | A, p = 0,80 |
| TCU-Q3 | Dopo un riavvio, i messaggi senza risposta ti arrivano da soli? | A: sì, un promemoria `FollowUp` di PRE dentro il tetto giornaliero dei messaggi spontanei (C5). | B: no, Carlo li riprende solo quando gli scrivi di nuovo, senza messaggi spontanei. | A, p = 0,60 |
| TCU-Q4 | Un tuo messaggio senza classe nel taccuino che classe prende? | A: `Caveau`, come la decisione 23 (sconosciuto ⇒ `Caveau`): il testo resta fuori dalla scheda comune, con un segnaposto. | B: `Personal`, dichiarato per i soli turni dell'owner, con una riga nuova dei confini; toglierebbe la dipendenza dal classificatore (L23, §9) solo per quei turni. | A, p = 0,70 |

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — prima stesura: estensione di CTX con `WorkNotebookCandidateSource`
  (L21), `kind` `work_note` in P11 (L23), promemoria `FollowUp` di PRE (L24).
- 2026-11-03 — rev. 1 dopo le revisioni indipendenti (codice e sicurezza): chiusura implicita del turno corrente, idempotenza,
  `Dropped` e ritiro solo dal pannello, `Access` della scheda dal testo mostrato; TCU-S6 taint e `Access` del testo scritto
  dal modello, TCU-S7 id casuali, `SubjectId` sulle voci derivate, `ProposedCriterion` senza `Id`/`State`/`Access`.
- 2026-11-03 — rev. 1 — correzioni del critico fresco G7 (TCU-D4, TCU-09, TCU-S1, TCU-S3, L1)
- 2026-11-03 — rev. 2 — correzioni del ricontrollo G7 (MED classificatore assente, segnaposto)
- 2026-11-03 — rev. 3 — classe del testo citato dell'owner (HIGH G7), fase 1 dopo il classificatore
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
