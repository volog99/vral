# CONTEXT-ENGINE — il contesto di ogni chiamata: candidati, budget, priorità, anteprima

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | run cloud CONTEXT-ENGINE-SPEC1 (riga #37) |

Riga #37 del rapporto (`docs/research/reports/Lacune di Carlo spec mancanti.md:94`): contesto di ogni chiamata, priorità alta, fonti RFC-024:10-15 e NEXT10:764 (T-085…T-089). RFC-024 e NEXT10
stanno fuori dal repo: **RFC non letta**; di RFC-024 si usa solo ciò che ne riporta `inventario_interno.md:106`
(mascheramento delle osservazioni, pulizia nativa del fornitore, LLMLingua-2, principi approvati il 2026-09-28).
Prefisso CTX (L26). Proprietario di **L21**: le spec di memoria forniscono candidati, la lavagna MEN MC-01 resta a MEN.

## Rapporti con codice e spec esistenti

**Codice di oggi** (da `scripts/ref.ps1`, base 5a8712f8; spec e RFC sono progetto, non prova):

| Simbolo | File:righe | Cosa fa oggi | Cosa ne fa CTX |
|---|---|---|---|
| `ChatService.BuildAnswerMessagesAsync` | `src/Ryzhuk.Assistant.Core/Chat/ChatService.cs:653-701` | prompt di sistema + blocco memoria + ultimi `HistoryTurns` turni + domanda, concatenati | diventa il primo consumatore di `IContextAssembler` (fase 1) |
| `ChatService.AnswerSystemPrompt` | `ChatService.cs:34-37` | identità «Sei Ryzhuk Assistant» | strato `System`; la frase AI è di EQU (C12), CTX non la scrive |
| `MemoryService.BuildPromptBlockAsync` | `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:559-591` | sceglie e taglia i ricordi entro `PromptMaxChars` | si divide: la scelta resta a P11 (candidati), il taglio passa a CTX |
| `MemorySettings.PromptMaxChars` | `src/Ryzhuk.Assistant.Core/Memory/MemorySettings.cs:18-19` (default 4000, riga 11) | budget in **caratteri**, solo per la memoria | sostituito da un budget in token per chiamata (CTX-03) |
| `ChatSettings.HistoryTurns` | `src/Ryzhuk.Assistant.Core/Chat/ChatSettings.cs:34-35` | numero fisso di turni | resta come tetto massimo; dentro decide il budget |
| `MemoryService.SplitUnverified` | `MemoryService.cs:597-602` | separa i ricordi non verificati in un blocco a parte | riusato: il blocco «dati non verificati» resta |
| `PlannerLeakGuard` | `src/Ryzhuk.Assistant.Core/Security/Quarantine/PlannerLeakGuard.cs:8-34` | ultima verifica sul testo in quarantena | resta l'ultima linea dopo CTX (CTX-S4) |
| `QuarantinedVault` | `src/Ryzhuk.Assistant.Core/Security/Quarantine/QuarantinedVault.cs:5-110` | quarantena del testo non fidato (non è il caveau C11) | entra solo come id |
| `ContextBuilderEndpoints` (`POST /context/build`) | `src/Ryzhuk.Assistant.Api/Endpoints/ContextBuilderEndpoints.cs:10-113` | proxy G0 verso Ryzhuk OS (`RyzhukOsAdapterClient.BuildContextAsync`, `RyzhukOs/RyzhukOsAdapterClient.cs:187-194`) | resta; `/context/preview` è nuovo e locale |
| `ControlPlaneGate` | `src/Ryzhuk.Assistant.Core/Runtime/ControlPlaneGate.cs:68-175` | cancello G0-G3 con audit | l'anteprima passa di lì come G0 |
| `ChatModelInvoker` | `src/Ryzhuk.Assistant.Core/Chat/ChatModelInvoker.cs:25-225` | chiama il modello | riceve il contesto assemblato |

`/context/preview`, `ContextAssembler`, `TokenBudget` locale e contatori di token **non esistono** (grep su `src/` e `tests/`): CTX è nuovo.

**Spec sorelle** (citate, mai ridefinite):

| Sorella | Riga / sezione | Cosa resta loro | Cosa fa CTX |
|---|---|---|---|
| P11 memoria (`2026-10-31-memoria-design.md`) | §4.4 p. 1-3, L23 | filtro duro, 4 canali, fusione RRF, eventi `memory.recall`, citazioni `[m:id]` | riceve i candidati già fusi; fa lui il p. 4 «packing» (§10) |
| OBL oblio (`2026-11-02-oblio-salienza-design.md`) | C3, `SalienceStore`, `ForegroundSet` | lo `Score` e il suo motivo | legge lo Score come salienza dei ricordi, **non lo calcola** |
| MEN mente (`origin/task/MENTE-SPEC1`, `2026-11-01-mente-carlo-design.md`) | MC-01, MC-02, MC-05 (§3 della sorella), L21 | lavagna `Blackboard`, `mind_runs` con tetto di token (B0-B3) | legge le voci come candidati; il budget sta dentro il tetto di MC-02 |
| ATT attenzione (`2026-11-02-attenzione-design.md`) | AD2 `Mandatory`, AD4 *k* = 3 | quali voci della lavagna vincono il ciclo | le voci `Mandatory` di AD2 entrano senza punteggio e non escono mai |
| PRE presenza | C19, C26 | livelli `Access` | stesso veto per destinazione (locale o cloud) |
| Caveau | C11, VER §8.1 | dove stanno i dati sensibili | li fa entrare solo con permesso (CTX-D5) |
| OBS (L22), USC (L20) | span OTel GenAI; ogni canale d'uscita | CTX emette i conteggi; il contesto verso un modello cloud è uscita e passa da USC |
| SSB / ECO-D4 / STR ST-S2 | L9 | segreti | nessun segreto è mai un candidato |
| Pannello (`2026-10-29-pannello-strumento-design.md`) | P17, §16.5 | barra «Finestra di contesto» | le dà i conteggi per strato (§10) |

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| CTX-D1 | **Un solo assemblatore** per ogni chiamata a un modello (chat, piano, organi MEN, Sonno C14/C23). Nessuna spec costruisce un prompt da sé: fornisce candidati. | L21; *Effective context engineering for AI agents* (Anthropic, 2025) | 0,90 |
| CTX-D2 | **Strati fissi**: `System`, `Tools`, `Mandatory`, `Blackboard`, `Memory`, `Observations`, `Conversation`, `Question`, più la riserva per la risposta. Sono gli strati della barra del pannello §16.5. | pannello §16.5 | 0,85 |
| CTX-D3 | **Budget in token, non in caratteri**, per il modello di destinazione: finestra dichiarata × fattore 0,8 meno la riserva di risposta. Meno contesto è meglio: il budget è un tetto, non un obiettivo. | *Context Rot* (Chroma, 2025); tacca 80% del pannello §16.5 | 0,80 |
| CTX-D4 | **Priorità per voce intera**: `Mandatory`, `System` e `Question` non escono mai; le altre escono dalla meno saliente, ognuna con un motivo scritto. Mai un taglio a metà frase, mai un troncamento silenzioso. | ATT AD2; RFC-024:10 «troncamento silenzioso» (via nota) | 0,85 |
| CTX-D5 | **Accesso prima del punteggio**: il livello massimo dipende dalla destinazione (locale o cloud, DEC-040); `secret` mai; il caveau solo con permesso per quella chiamata. | P11 §4.4 p. 1; C11, C19 | 0,90 |
| CTX-D6 | **Ordine nel prompt**: regole e obbligatori all'inizio, domanda alla fine, ricordi più salienti ai bordi del loro blocco. | *Lost in the Middle* (Liu e altri, TACL 2024) | 0,75 |
| CTX-D7 | **Prima il mascheramento delle osservazioni, poi il riassunto**: le vecchie uscite degli strumenti diventano un segnaposto con id; il riassunto con un modello è fase 2. | *The Complexity Trap* (Lindenbauer e altri, 2025) | 0,80 |
| CTX-D8 | **Anteprima = stesso codice a secco**: `/context/preview` esegue il piano senza chiamare il modello e mostra strati, conteggi, id e motivi. | AGENTS.md (trasparenza nel pannello) | 0,85 |
| CTX-D9 | **Il contesto è del prodotto**: la pulizia nativa del fornitore e la compressione LLMLingua-2 sono adattatori di fase 2, mai la fonte di verità. | `LACUNE-comune.md` vincolo 5; *LLMLingua-2* (Pan e altri, 2024) | 0,80 |
| CTX-D10 | **Prefisso stabile**: System+Tools identici byte per byte e sempre prima di `Mandatory`, per la cache del prompt del fornitore e la KV cache locale. | Prompt caching, doc. ufficiale Anthropic | 0,80 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| CTX-01 | Ogni chiamata a un modello passa da `IContextAssembler.AssembleAsync`; un test architetturale vieta nuove concatenazioni di prompt fuori da lì (le esistenti migrano per fasi, §9). |
| CTX-02 | I candidati arrivano solo da `IContextCandidateSource` registrate; ogni candidato ha id, strato, sorgente, `Access`, salienza (o `null`) e motivo della salienza. |
| CTX-03 | Budget = `floor(finestra × 0,8) − riserva risposta − costo fisso del formato`; la finestra viene dalla scheda del modello (§10). |
| CTX-04 | I token si contano con il tokenizer del modello quando c'è; altrimenti con una stima prudente che sovrastima (rapporto caratteri/token da verificare, §10) e il piano lo dichiara (`CountIsExact = false`). |
| CTX-05 | Le voci `Mandatory` (ATT AD2), lo strato `System` e la `Question` entrano sempre, fuori dalle quote; se da sole superano il budget la chiamata non parte: errore `MandatoryOverBudget` e richiesta al router di un modello con finestra più grande (CER, via L34). |
| CTX-06 | Oltre il budget esce la voce meno saliente (dentro lo strato che ha superato la sua quota, poi globalmente), con `DropReason.OverBudget` e la sua salienza; a parità esce la più vecchia. |
| CTX-07 | La salienza dei ricordi è lo `Score` di OBL (C3) letto da `SalienceStore`; CTX non ha una formula propria per i ricordi. Per gli altri strati la salienza la dà la sorgente (lavagna: ATT; conversazione: recenza). |
| CTX-08 | Quote per strato configurabili (default §9) con prestito: lo spazio non usato da uno strato passa agli altri nell'ordine di priorità. |
| CTX-09 | Le osservazioni degli strumenti più vecchie degli ultimi N turni sono mascherate (segnaposto `[obs:<id> nascosta]`), prima di togliere qualsiasi turno di conversazione. |
| CTX-10 | Ordine di emissione: `System`, `Tools`, `Mandatory`, `Blackboard`, `Memory` (blocco verificato, poi blocco «dati non verificati» di `SplitUnverified`), `Observations`, `Conversation`, `Question`; il prefisso System+Tools non cambia fra chiamate (CTX-D10). |
| CTX-11 | Ogni piano produce un evento `context.assembled`: id della chiamata, id inclusi ed esclusi con motivo, conteggi per strato, hash del piano; **nessun testo**. |
| CTX-12 | `GET /context/preview?callId=` (piano già usato) e `POST /context/preview` (piano a secco) restituiscono lo stesso `ContextPlan`; nessuna chiamata al modello, nessuna scrittura in P11 (niente rinforzo, niente `mem_recalls`). |
| CTX-13 | Lo stesso input (candidati, destinazione, orologio) dà lo stesso piano e lo stesso hash. |
| CTX-14 | Le citazioni `[m:id]` di un ricordo non incluso nel piano sono segnalate come anomalia a P11 (§4.4 p. 6), che resta proprietaria del conteggio. |
| CTX-15 | Il budget della chiamata non supera il tetto di token rimasto nel `mind_run` di MEN (MC-02, MC-05); CTX legge il tetto, non lo scrive. |

**Sicurezza**

| Id | Requisito |
|---|---|
| CTX-S1 | Filtro d'accesso **prima** di ogni punteggio e prima del conteggio: verso un modello cloud entrano al più `personal`; `confidential` solo verso un modello locale (DEC-040); `secret` mai; livello sconosciuto = `caveau` (C19). |
| CTX-S2 | Un dato del caveau entra solo con un permesso **emesso da VER** dopo aver verificato l'`OwnerProof` (mai costruito dal chiamante): il chiamante passa solo l'id opaco; l'assemblatore crea il `CallId` e chiede a VER di **consumare** il permesso una sola volta, legato a `CallId` + compartimento + id + `ModelId`, solo verso un modello locale. Senza permesso valido: `DropReason.CaveauNoGrant` e al più la frase «hai una cosa nel caveau». |
| CTX-S3 | Nessun segreto o credenziale è mai un candidato (L9): le sorgenti non li espongono e un controllo con `SecretRedactor` sul testo finale rifiuta la chiamata se ne trova uno. |
| CTX-S4 | Il testo non fidato (quarantena, dati letti dal web, voci con taint) entra solo come dato nel blocco separato; `PlannerLeakGuard` resta l'ultima verifica dopo CTX. |
| CTX-S5 | L'anteprima sta dietro il bearer dell'owner e `ControlPlaneGate` (G0); mostra testo solo per `internal` e `personal`; per `confidential` solo sui canali locali; per `secret` e caveau solo id e motivo. |
| CTX-S6 | Ogni esclusione per accesso (`AccessDenied`, `CaveauNoGrant`, `SecretNeverAllowed`) e ogni inclusione di un dato del caveau si scrive in `AuditLedger` (id, nessun testo) **prima** della chiamata; se la scrittura fallisce la chiamata non parte. L'evento `context.assembled` resta solo osservabilità. |
| CTX-S7 | Un piano vale per un solo modello: `IsLocal` e finestra vengono dalla scheda del modello, non dal chiamante; a ogni modello della catena di riserva (`ChatModelInvoker.cs:174`, `ModelChain`) si rifà il piano, e l'invoker rifiuta un modello diverso da `Plan.ModelId`. |
| CTX-S8 | Il piano porta `ContainsUntrusted` e `ContainsPrivate` (sconosciuto = vero), da cui si calcolano gli `StepFacts` (`src/Ryzhuk.Assistant.Core/Executors/StepFacts.cs:11`, `StepTaint` in `Policy/TrustLabels.cs:24`); con voci non fidate entra sempre `ChatService.SpotlightSentence` (`ChatService.cs:40`). |
| CTX-S9 | Un candidato che unisce strada o luogo e ora del viaggio dell'owner (FRO `ITripContext`, L31) vale almeno `confidential`: mai verso un modello cloud (C26). |
| CTX-S10 | L'assemblatore scarta, in un solo punto, ogni candidato con `SubjectId` presente su cui il registro delle opposizioni di CTZ dice negato (`IErasureDenyList.IsDenied(SubjectId)` di CTZ, L11), con `DropReason.SubjectDenied` e audit come CTX-S6. Registro che non risponde ⇒ candidato scartato (fail-closed). |

## 3. Pezzi

```csharp
namespace Ryzhuk.Assistant.Core.Context;

public enum ContextLayer { System, Tools, Mandatory, Blackboard, Memory, Observations, Conversation, Question }

// Access: `AccessClass` di PRE (L24).
public sealed record ContextCandidate(
    string Id, ContextLayer Layer, string Source, AccessClass Access,
    double? Salience, string SalienceReason, bool Mandatory, bool Unverified,
    DateTimeOffset At, string Text, string? CaveauCompartment = null,
    string? SubjectId = null);   // il terzo a cui si riferisce (L11)

public interface IContextCandidateSource
{
    ContextLayer Layer { get; }
    IAsyncEnumerable<ContextCandidate> GetCandidatesAsync(ContextRequest request, CancellationToken ct);
}

// Costruito dall'assemblatore dalla scheda del modello (CTX-S7), mai dal chiamante.
public sealed record ModelTarget(string ModelId, bool IsLocal, int ContextWindowTokens, int ResponseReserveTokens);

// Il permesso del caveau è di VER (§10): CTX tiene solo l'id opaco e chiede a VER di consumarlo (CTX-S2).
public sealed record ContextRequest(string Purpose, string ModelId, string Query,
    string? ConversationId, string? MindRunId, string? CaveauGrantId, bool DryRun);   // CallId lo crea l'assemblatore

public interface ITokenCounter { int Count(string text, string modelId); bool IsExact(string modelId); }

public enum DropReason { OverBudget, AccessDenied, CaveauNoGrant, SecretNeverAllowed, SubjectDenied, Masked, Duplicate }

public sealed record PlacedItem(string Id, ContextLayer Layer, int Tokens, double? Salience);
public sealed record DroppedItem(string Id, ContextLayer Layer, DropReason Reason, double? Salience, string Detail);

public sealed record ContextPlan(string CallId, string ModelId, int BudgetTokens, bool CountIsExact,
    IReadOnlyList<PlacedItem> Included, IReadOnlyList<DroppedItem> Dropped,
    IReadOnlyDictionary<ContextLayer, int> TokensByLayer, string PlanHash,
    bool ContainsUntrusted, bool ContainsPrivate, bool RefusedForSecret);

public sealed record AssembledContext(ContextPlan Plan, IReadOnlyList<ChatMessage> Messages);

// Proiezione per l'anteprima: testo solo dove CTX-S5 lo consente, altrimenti null con il motivo.
public sealed record PreviewItem(string Id, ContextLayer Layer, int Tokens, AccessClass Access, string? Text, string? HiddenReason);
public sealed record ContextPreview(ContextPlan Plan, IReadOnlyList<PreviewItem> Items);

public interface IContextPlanStore   // solo piani (id, conteggi, motivi, hash), mai testo; scadenza 24 h (default)
{
    void Save(ContextPlan plan, DateTimeOffset at);
    ContextPlan? Find(string callId, DateTimeOffset now);   // null se sconosciuto o scaduto
}

public interface IContextAssembler
{
    Task<ContextPlan> PlanAsync(ContextRequest request, CancellationToken ct);       // puro rispetto alle sorgenti
    Task<AssembledContext> AssembleAsync(ContextRequest request, CancellationToken ct);
}
```

| Pezzo | Ruolo |
|---|---|
| `ContextAssembler` | Unico `IContextAssembler`: raccoglie, filtra (CTX-S1/S2), conta, ordina, taglia, emette. Senza I/O proprio oltre alle sorgenti e all'evento. |
| `AccessFilter` | Puro: destinazione + `Access` + esito del consumo del permesso da parte di VER → ammesso o `DropReason`. |
| `BudgetPacker` | Puro: candidati ammessi + budget + quote → `Included` e `Dropped` (CTX-05..08). |
| `ObservationMasker` | Puro: sostituisce le osservazioni vecchie con il segnaposto (CTX-09). |
| `HeuristicTokenCounter` | Stima prudente di fase 1; i tokenizer veri sono adattatori per modello (§9). |
| `MemoryCandidateSource` | Adattatore sopra il richiamo di P11 (§4.4 p. 1-3) che aggiunge lo `Score` di OBL; nessun taglio. |
| `ConversationCandidateSource`, `ToolsCandidateSource`, `SystemCandidateSource` | Fase 1, dal codice esistente (`ConversationStore`, `AnswerSystemPrompt`, profilo). |
| `BlackboardCandidateSource` | Fase 2: legge le voci MEN tramite l'API di lettura che MEN espone (§10); vincitori e `Mandatory` da ATT. |
| `ContextPreviewEndpoints` | `GET`/`POST /context/preview`, G0 tramite `ControlPlaneGate`; il testo «su richiesta» solo con `POST` (piano a secco, filtrato per `Access` in `PreviewItem`); `GET ?callId=` dà solo il piano. Un piano a secco verifica il permesso del caveau, non lo consuma. |
| `InMemoryContextPlanStore` | Fase 1: piani in RAM, al più 200, scadenza 24 h; il riavvio li perde (l'anteprima di un `callId` vecchio risponde 404). |

## 4. Flusso

1. Il chiamante (oggi `BuildAnswerMessagesAsync`) costruisce `ContextRequest` con la destinazione scelta dal router.
2. `ContextAssembler` interroga le sorgenti in parallelo con un tempo massimo; una sorgente lenta o rotta finisce in
   `Dropped` con motivo, mai in un'eccezione che ferma la risposta (§6), salvo `Mandatory`, `System` e `Question`.
3. `AccessFilter` scarta ciò che la destinazione non può vedere, **prima** del conteggio (CTX-S1/S2).
4. `ObservationMasker` maschera le osservazioni vecchie; i duplicati (stesso id) restano una volta sola.
5. `BudgetPacker` mette i `Mandatory`; se non entrano: `MandatoryOverBudget` (CTX-05). Poi riempie strato per strato con
   le quote e il prestito; oltre il budget toglie la voce meno saliente e scrive il motivo.
6. Si ordina secondo CTX-10 e CTX-D6, si calcola `PlanHash`, si emette `context.assembled` (CTX-11).
7. Controllo `SecretRedactor` (CTX-S3) anche a secco: se trova un segreto il piano è `RefusedForSecret` e il testo è nascosto.
   Audit di CTX-S6. Se `DryRun`: ritorna il piano. Altrimenti `ChatModelInvoker`, che rifà il piano per ogni modello di riserva (CTX-S7).
8. Dopo la risposta P11 riceve gli `[m:id]` citati e il piano per l'anomalia di CTX-14.

## 5. Difese

| Minaccia | Difesa |
|---|---|
| Dato `confidential` verso un modello cloud | `AccessFilter` prima del conteggio; test su due destinazioni (come P11 §7 «Confidential»). |
| Dato del caveau trascinato da un ricordo collegato | Ogni candidato porta il suo `Access`; una voce che deriva da un dato del caveau eredita `caveau` (C26: classe mancante ⇒ `caveau`). |
| Permesso del caveau falso o riusato | Lo emette e lo consuma solo VER, una volta, legato a chiamata e modello; un rifiuto va in `AuditLedger` (CTX-S2, CTX-S6). |
| Prompt injection da osservazioni | Blocco separato «dati non verificati», mascheramento, `PlannerLeakGuard` (CTX-S4). |
| Troncamento silenzioso | Ogni uscita ha un motivo; la stima di token sovrastima; `MandatoryOverBudget` ferma la chiamata invece di tagliare. |
| Anteprima come canale di fuga | Bearer, G0 con audit, testo filtrato per livello (CTX-S5), nessun testo negli eventi. |
| Contesto pieno che peggiora le risposte | Fattore 0,8 e quote: il budget è un tetto, non un obiettivo (CTX-D3). |

## 6. Errori

| Errore | Comportamento |
|---|---|
| Sorgente non risponde entro il tempo | Le sue voci risultano escluse con `Detail = "source_timeout"`; la risposta parte; l'evento lo dice. |
| Sorgente `Mandatory`, `System` o `Question` rotta | La chiamata non parte; errore esplicito all'owner; audit. |
| Scrittura in `AuditLedger` di CTX-S6 fallita | La chiamata non parte (fail-closed). |
| `MandatoryOverBudget` | Richiesta al router di una finestra più grande; se non c'è, rifiuto con motivo. |
| Modello senza scheda | Finestra minima configurata (default 4096 token), `CountIsExact = false` e `IsLocal = false` (fail-closed). |
| `SecretRedactor` trova un segreto nel testo finale | Chiamata rifiutata, audit senza testo, test. |
| Evento `context.assembled` non scrivibile | La chiamata parte (l'audit di CTX-S6 è già scritto); il gap è un errore di osservabilità. |
| `callId` dell'anteprima sconosciuto o scaduto | 404 senza dettagli. |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Context/` (C15). Le classi con host Kestrel sono `Slow`.

- `BudgetPackerTests`:
  - `BudgetExceeded_DropsLeastSalientItem_WithReason` — **budget superato ⇒ esce la voce meno saliente, con motivo** (`DropReason.OverBudget` e salienza nel `DroppedItem`)
  - `Mandatory_System_Question_AreNeverDropped`
  - `HeuristicCount_MarksPlanNotExact`
  - `UnknownWindow_UsesMinimumDefault`
  - `MandatoryOverBudget_AsksRouterForLargerWindow`
  - `MandatoryAlone_OverBudget_RefusesCall`
  - `TieOnSalience_DropsOldestFirst`
  - `UnusedLayerQuota_IsLentToNextLayer`
  - `NeverCutsInsideAnItem`
- `AccessFilterTests`:
  - `CaveauItem_WithoutGrant_NeverInContext` — **dato del caveau mai nel contesto senza permesso**
  - `CaveauGrant_NotIssuedByVer_IsRejected`, `CaveauGrant_Expired_IsRejected`, `CaveauGrant_SecondUse_IsRejected`
  - `DryRun_ChecksCaveauGrant_DoesNotConsumeIt`, `CaveauGrant_OtherModel_IsRejected`, `CaveauItem_WithGrant_CloudTarget_IsRejected`
  - `AccessDrop_WritesAuditBeforeCall`, `CaveauInclusion_AuditWriteFails_RefusesCall`
  - `Confidential_OnlyInLocalTargetPrompt`
  - `Secret_NeverInAnyPrompt`
  - `TripRouteAndTime_NeverInCloudPrompt`
  - `DeniedThirdPartySubject_CandidateDropped` (anche con registro muto)
  - `UnknownAccess_IsTreatedAsCaveau`
  - `FilterRunsBeforeTokenCount`
- `ContextAssemblerTests`:
  - `SameInputs_SamePlanHash`
  - `MemorySalience_IsOblScore_NotRecomputed` (doppio di `SalienceStore` che restituisce valori noti)
  - `OldObservations_MaskedBeforeConversationTurnsDropped`
  - `EmissionOrder_RulesFirst_QuestionLast`, `SystemToolsPrefix_IsByteIdentical`
  - `UnverifiedMemories_GoToSeparateBlock`
  - `UntrustedObservation_NeverInTrustedBlock` (CTX-S4)
  - `CitedMemoryNotInPlan_ReportedAsAnomaly` (CTX-14)
  - `PlanStore_ExpiredPlan_NotFound`
  - `SlowSource_IsDroppedWithReason_AnswerStillSent`
  - `SecretInFinalText_RefusesCall`, `DryRun_SecretInText_PlanRefusedAndTextHidden`
  - `MandatorySourceFails_RefusesCall`, `ModelWithoutCard_IsTreatedAsCloud`
  - `SystemSourceFails_RefusesCall`, `UntrustedItems_AlwaysAddSpotlightSentence`
  - `Plan_SetsContainsUntrusted_AndStepFacts`, `FallbackModel_GetsNewPlan`, `Invoker_RefusesModelOtherThanPlan`
  - `EventWriteFails_CallProceeds_AuditPresent`
  - `ContextAssembledEvent_ContainsNoText`
  - `CallBudget_NeverExceedsMindRunRemainingTokens`
- `ContextPreviewEndpointsTests` (`Slow`): `Preview_SamePlanAsRealCall`, `Preview_DoesNotCallModel`,
  `Preview_DoesNotReinforceMemory`, `Preview_HidesCaveauText`, `Preview_UnknownOrExpiredCallId_Returns404`, 401 senza token e con token sbagliato, passaggio ostile
  (5 casi di `.claude/rules/security.md`).
- `ArchitectureTests.NoPromptConcatenationOutsideAssembler` (CTX-01), con l'elenco dei chiamanti non ancora migrati.

## 8. Rischi noti

- **Dati di terzi o dell'owner oltre il necessario verso un fornitore cloud** rischiano GDPR art. 5(1)(c), 25 e 28 (capo V se il fornitore è fuori UE); CTX-S1 applica `ThirdPartySubject.Access` (DTZ, L11) e CTX-D5 sceglie il minimo. Per Carlo (uso personale) forse vale l'esenzione domestica: buona pratica, §10.
- **Stima dei token sbagliata**: senza tokenizer del modello si sovrastima e lo si dichiara (CTX-04).
- **Salienza tra strati non confrontabile**: Score OBL e recenza non hanno la stessa scala; si taglia prima dentro lo strato che sfora (CTX-06) e le quote sono un'ipotesi da misurare con EVA (L18).
- **Doppio lavoro con P11**: finché P11 §4.4 p. 4 non cambia, `PromptMaxChars` e il budget CTX convivono; la fase 1 alza il primo e decide CTX.
- **Ordine «ai bordi» e mascheramento**: l'effetto «perso nel mezzo» varia per modello (default da misurare); il segnaposto porta l'id per ricaricare un'osservazione.

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| **Fase 1** (dichiarata) | `ContextAssembler`, `AccessFilter`, `BudgetPacker`, `ObservationMasker`, `HeuristicTokenCounter`; sorgenti System, Tools, Memory (sopra `MemoryService`), Conversation, Question; migrazione di `BuildAnswerMessagesAsync`; evento `context.assembled`; `/context/preview`. Quote di default sul budget che resta dopo System, Mandatory e Question (sempre dentro, CTX-05): Tools 10%, Memory 30%, Observations 20%, Conversation 40% (da misurare). | P11 F2-F3 per lo Score come prior; fino ad allora salienza = `Importance` |
| Fase 2 | `BlackboardCandidateSource` (MEN, ATT), tokenizer veri per i modelli locali, riassunto della conversazione oltre la tacca (`confidential` solo in locale), migrazione di `PlanSystemPrompt` e degli organi MEN, barra P17 dall'anteprima. | MEN MENTE2, OBS |
| Fase 3 | Adattatori opzionali: compressione LLMLingua-2 sulle sole osservazioni, pulizia nativa del fornitore; quote adattive da EVA (L18) promosse da SCN (L33). | EVA, SCN |

## 10. Da verificare prima del piano

- **RFC-024 e NEXT10 non lette** (fuori dal repo): confrontare T-085…T-089 con le fasi qui sopra.
- **P11 §4.4 p. 4 «Packing in the `PromptMaxChars` budget»**: in P11 diventa «candidati a CTX (L21)»; la madre non si tocca (L27).
- **MEN**: serve un'API di sola lettura della lavagna per `BlackboardCandidateSource` (MC-01 resta di MEN, L21); da aggiungere in MEN, non qui.
- **Scheda del modello**: finestra e riserva di risposta per modello devono venire da CER (`ModelCard` è nominata in MEN MC-01; il campo finestra in CER è da verificare sul ramo `origin/task/CERVELLO-SPEC1`, L34).
- **Pannello P17 / §16.5**: la fonte «`/context/build` con i conteggi per strato» va cambiata in `/context/preview` (locale); `/context/build` resta il proxy verso Ryzhuk OS.
- **Rapporto caratteri/token** (stima prudente, italiano): da verificare con i tokenizer locali.
- **LLMLingua-2**: esecuzione locale in .NET e licenza da verificare prima della fase 3.
- **Pulizia nativa del fornitore** (context editing): nome e forma dell'API da verificare alla fase 3.
- **SubjectId**: le spec di memoria (P11, ARC, MU, EPI) devono riempire `ContextCandidate.SubjectId` nelle loro `IContextCandidateSource` (CTX-S10).
- **GDPR**: esenzione domestica (art. 2(2)(c)) e ruolo del fornitore cloud (art. 28) per l'uso personale: da verificare; se il prodotto fosse distribuito, la regola «rischia» vale piena.
- **VER §8.1**: VER deve emettere e consumare il permesso per chiamata (verifica dell'`OwnerProof`, uso singolo, legame a chiamata + compartimento + id + modello): «VER §8.1 da estendere» (C11); CTX non lo definisce.

## 11. Punti aperti per l'owner

| Id | Domanda | Opzioni | Risposta prevista |
|---|---|---|---|
| CTX-Q1 | Quanto della finestra del modello usare? | **A**: un fattore fisso di 0,8 della finestra in fase 1, lo stesso della tacca del pannello, poi un valore misurato da EVA e firmato dall'owner. **B**: tutta la finestra disponibile meno la riserva per la risposta, da subito. | A (p 0,80): *Context Rot* mostra che più contesto peggiora le risposte anche quando ci sta |
| CTX-Q2 | Cosa mostra l'anteprima? | **A**: strati, conteggi, id e motivi sempre; il testo solo su richiesta e solo per `internal`/`personal` (e `confidential` sul pannello locale); mai caveau o `secret`. **B**: tutto il testo sempre, come lo vede il modello. | A (p 0,85): stessa regola di C19, l'anteprima non è un canale di fuga |
| CTX-Q3 | Quanto dura il permesso a usare un dato del caveau nel contesto? | **A**: una sola chiamata in fase 1, poi più ampio man mano che la fiducia sale (FID, C25). **B**: tutta la conversazione (fino a un'ora) con un solo permesso. | A (p 0,70): il permesso stretto è la difesa più semplice da provare |
| CTX-Q4 | Se le voci obbligatorie da sole non entrano? | **A**: la chiamata non parte e il router cerca un modello con una finestra più grande; se non c'è, Carlo lo dice. **B**: si tagliano i turni più vecchi e anche il testo delle voci obbligatorie. | A (p 0,85): un obbligo tagliato è peggio di una risposta in ritardo |

Nessuna decisione OD1-OD13 (L28) viene riaperta.

## 12. Approvazione

| Owner | Data | Esito |
|---|---|---|
| | | |

## Fonti esterne

| Fonte | Anno | Decisione |
|---|---|---|
| *Lost in the Middle: How Language Models Use Long Contexts*, Liu e altri (TACL; arXiv 2307.03172) | 2024 | CTX-D6 ordine ai bordi |
| *Context Rot: How Increasing Input Tokens Impacts LLM Performance*, Chroma Research (rapporto tecnico) | 2025 | CTX-D3, CTX-Q1 budget come tetto |
| *The Complexity Trap: Simple Observation Masking Is as Efficient as LLM Summarization for Agent Context Management*, Lindenbauer e altri (arXiv 2508.21433, NeurIPS 2025 DL4C) | 2025 | CTX-D7 mascheramento prima del riassunto |
| *Effective context engineering for AI agents*, Anthropic Engineering | 2025 | CTX-D1 contesto come risorsa curata a ogni chiamata |
| *Regolamento (UE) 2016/679* (GDPR), art. 5(1)(c), 25, 28, capo V; *Opinion 28/2024 on AI models and personal data*, EDPB | 2016; 2024 | CTX-D5, CTX-S1 minimo e fornitore cloud |
| *Prompt caching*, documentazione ufficiale Anthropic (pagina viva, data di lettura da verificare) | 2024-2025 | CTX-D10 prefisso stabile |
| *LLMLingua-2: Data Distillation for Efficient and Faithful Task-Agnostic Prompt Compression*, Pan e altri (Findings ACL; arXiv 2403.12968) | 2024 | CTX-D9 compressione solo come adattatore di fase 3 |

## Storico

- 2026-11-02 — prima bozza (run cloud CONTEXT-ENGINE-SPEC1, base `task/LACUNE-BASE` 5a8712f8), da `LACUNE-comune.md` e `LACUNE-confini.md` L21.
- 2026-11-02 — dopo revisore-codice e revisore-sicurezza: strati sempre dentro, anteprima e archivio dei piani, permesso del caveau emesso e consumato da VER, audit prima della chiamata, piano per modello, taint nel piano.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 3: `ThirdPartySubject` (L11) e `ITripContext` (L31) usati, CTX-S9 strada+ora, CTX-D10 prefisso stabile, GDPR in §8 con fonti, S1-S9 in ordine, `ATT AD2`, firma L21 allineata ai confini rev. 1.5, tolto il punto di processo da §10.
- 2026-11-02 — rev. 2.1 (contratto rev. 1.6): `ContextCandidate.SubjectId`, CTX-S10 (opposizione di CTZ, fail-closed), `DropReason.SubjectDenied`; rev. 3: `AccessClass`, nome CTZ in S10.
