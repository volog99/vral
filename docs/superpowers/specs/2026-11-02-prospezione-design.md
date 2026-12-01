# Immaginazione e prospezione di Carlo — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud PROSPEZIONE-SPEC1) |

Nessun codice nuovo. Questa spec dà a Carlo la capacità di **immaginare prima di agire**:
- simulare «e se faccio X?» prima di un passo che non si può annullare;
- fare il **pre-mortem** di un piano («è finita male: perché?») prima che parta;
- scrivere **futuri alternativi** con una probabilità ciascuno, registrata prima dell'esito;
- confrontare quelle probabilità con ciò che è successo davvero (punteggio di Brier) e imparare.

Copre la riga 37 della mappa (`2026-11-02-mappa-capacita-umane-design.md` §3.2, «Immaginazione e prospezione»,
parziale) con il perimetro di §3.3, e la riga 42 (qui §3.3, C22). Struttura, fonti e vincoli: `docs/research/briefs/UMANO-comune.md`.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (`scripts/ref.ps1`, base `c6a1d4aa`):

| Simbolo | Dove | Uso qui |
|---|---|---|
| `MissionRunner` | `src/Ryzhuk.Assistant.Core/Missions/MissionRunner.cs:17-1469` | esegue i passi; la simulazione si aggancia **prima** di un passo, non lo sostituisce |
| `GoalService` | `src/Ryzhuk.Assistant.Core/Goals/GoalService.cs:6-505` | obiettivi a cui si lega un pre-mortem di piano |
| `ExperimentService` | `src/Ryzhuk.Assistant.Core/SelfImprovement/ExperimentService.cs:13-314` | esperimenti reali quando la simulazione non basta (OBI D6); intervento di §3.3 |
| `ExperimentMeasurement` | `src/Ryzhuk.Assistant.Core/SelfImprovement/ExperimentModels.cs:181-186` | esito misurato che può risolvere un futuro |
| `AutonomyLevels` | `src/Ryzhuk.Assistant.Core/Autonomy/AutonomyLevels.cs:8-41` | il livello d'azione resta quello: la simulazione non lo alza mai |
| `PolicyEngine` | `src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:5-325` | i divieti restano in codice; una simulazione non li pesa |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | ogni previsione e ogni esito sono eventi in audit |
| `EvalRunner` | `src/Ryzhuk.Assistant.Core/Evals/EvalRunner.cs:19-109` | banco dei casi d'oro: un caso nuovo per la categoria «prospezione» |

Cercati e **non trovati** da `ref.ps1`: `Forecast`, `PreMortem`, `DryRun`, `AutonomyLedger`,
`MissionPlan`, `MissionStep`, `CommandRisk`. Non si assume che esistano.

**Confini** (`docs/research/briefs/UMANO-confini.md`, vincolanti): **C3** lo Score è di OBLIO
`SalienceStore`, qui solo la Reason `surprise`; **C5/C20** gli avvisi all'owner sono candidati PRESENZA di Kind
`EarlyWarning`, i P1 di sicurezza e di scadenza legale restano di CANALI/OBIETTIVI; **C6** ambito
`StopScope.EarlyWarning`; **C11** caveau per compartimenti (PS-16); **C13** giorni con RICORRENZE `IOwnerClock` (PS-18);
**C15** test in `tests/Ryzhuk.Assistant.Tests/Prospection/`; **C16** ingressi di fase 1 (§9.1); **C18** oscuramento,
mai cancellazione (PS-15); **C22** «Causa e controfattuale» (§3.3); **C24** PS-/PD/PQ.

**Spec sorelle: cosa si riusa e non si riscrive** (stessa cartella; progetto, non prova):

| Pezzo | Sorella, sezione | Qui |
|---|---|---|
| Stime del piano (costo, durata, probabilità per traguardo) confrontate col reale | OBIETTIVI FR-15 | non si duplica: aggiunge **futuri alternativi** e pre-mortem, e passa la probabilità di riuscita a FR-15 |
| Priorità = valore × urgenza × probabilità / costo | OBIETTIVI D9 | la probabilità di riuscita è letta dalla prospezione quando esiste, altrimenti resta quella di FR-15 |
| Piano validato in codice (`PlanCompiler`, `PlanValidator`) | OBIETTIVI D2 (§3 punto 2) | il pre-mortem gira sul piano **già valido**; le sue mitigazioni diventano traguardi riproposti al validatore |
| Previsione su di sé scritta prima, rifiutata se dopo l'esito | SPECCHIO D6, SP-12 (`SelfForecast`) | stessa regola, stesso pozzo; questa spec estende il tipo dell'esito (§3.2) |
| Calibrazione, Brier, diagramma d'affidabilità | FIDUCIA §3 punto 7 (`SelfTrust`) | **unico** calcolatore del Brier; qui non c'è un secondo calibratore |
| Limite inferiore di competenza per dominio (`ICompetenceView`) | SPECCHIO §3 | decide quanto scontare una simulazione (§1 PD6) |
| Stato `Uncertainty` | STATI SI-01 | SI-01 oggi non prevede la dispersione dei futuri fra i suoi ingressi: aggiungerla è una **proposta** a STATI, non un riuso (§10) |
| Episodi passati, salienza «esito diverso dalla previsione» | EPISODI ED4, ED5 | gli episodi simili sono la base dei futuri; una sorpresa grande dà solo la Reason `surprise` (C3) |
| Lavagna e classi di budget | MENTE MC-01, MC-02 | la simulazione è un lavoro sulla lavagna con classe di budget, non un giro a parte |
| Critico fresco | SPECCHIO D3 | il pre-mortem «avversario» usa lo stesso critico fresco |
| Messaggi all'owner | PRESENZA §3.2 `EarlyWarningSource`, §3.6 | i segnali precoci sono candidati `EarlyWarning`; nessun budget qui |

## Fonti esterne (2023-2026) e decisione che ciascuna sostiene

| Fonte | Anno | Decisione |
|---|---|---|
| Gu et al., *Is Your LLM Secretly a World Model of the Internet? Model-Based Planning for Web Agents* (WebDreamer), arXiv 2411.06559, TMLR | 2024-2025 | PD1: simulare in linguaggio l'esito prima di un passo irreversibile |
| Halawi, Zhang, Chen, Steinhardt, *Approaching Human-Level Forecasting with Language Models*, NeurIPS | 2024 | PD3, PD6: a zero colpi quasi a caso; recupero di casi simili, aggregazione, Brier |
| Karger et al., *ForecastBench: A Dynamic Benchmark of AI Forecasting Capabilities*, ICLR | 2025 | PD4, PD8: solo domande con esito ignoto alla scrittura; gli esperti battono ancora i modelli |
| Wang, Cao, Lin, Chen, *PreFlect: From Retrospective to Prospective Reflection in Large Language Model Agents*, arXiv 2602.07187 | 2026 | PD2: pre-mortem prima di eseguire, nutrito dagli errori distillati da traiettorie passate |
| Jin e altri, *CLadder: Assessing Causal Reasoning in Language Models*, NeurIPS, arXiv 2312.04350 | 2023 | §3.3: i modelli sbagliano soprattutto intervento e controfattuale |
| Kıcıman, Ness, Sharma, Tan, *Causal Reasoning and Large Language Models*, TMLR, arXiv 2305.00050 | 2023-2024 | §3.3: utili ma fallaci in modo imprevedibile, da legare a prove causali classiche |
| G. Klein, *Performing a Project Premortem*, HBR | 2007 | radice del metodo (fuori finestra); più cause trovate, non per forza giuste: §8 R3 |

## 1. Decisioni (da confermare)

| ID | Decisione | Perché / fonte |
|---|---|---|
| PD1 | **Simulazione «e se» prima dei passi irreversibili.** Prima di un passo con effetto non annullabile (spesa, invio a terzi, cancellazione, cambio di configurazione), Carlo genera da 2 a 4 esiti immaginati del passo e delle alternative, poi sceglie. I passi annullabili non si simulano: si fanno. | WebDreamer (2024-2025) |
| PD2 | **Pre-mortem obbligatorio per i piani** sopra una soglia di costo o di durata (default: oltre 20 € o oltre 1 giorno `IOwnerClock`, in impostazioni). Domanda fissa: «è il giorno dopo la scadenza ed è andata male: cosa è successo?». Almeno 3 cause, ognuna con segnale d'allarme precoce e mitigazione. | PreFlect (2026); Klein (2007) |
| PD3 | **Futuri alternativi come distribuzione registrata.** Un `Prospect` ha da 2 a 5 futuri mutuamente esclusivi più «altro»; le probabilità sommano a 1 (tolleranza 0,001) e sono scritte **prima** dell'esito, con hash in audit. | Halawi et al. (2024) |
| PD4 | **Ogni futuro esplicito ha una regola di risoluzione eseguibile** (evento in audit, esito di missione, misura di esperimento, data), altrimenti rifiuto (PS-05). `Other` ha `NoneOfOthersRule`: accade se tutte le altre regole sono valutabili e nessuna è scattata. | ForecastBench (2025): esito ignoto e verificabile |
| PD5 | **Il punteggio contro l'esito è il Brier dello specchio.** Ogni futuro diventa una coppia binaria (probabilità, accaduto sì/no) inviata al pozzo di SPECCHIO D6 e calcolata da `SelfTrust` (FIDUCIA §3.7) nel dominio `prospect.<dominio>`. Brier multiclasse = somma dei binari, letta da `SelfTrust` per prefisso `prospect:<id>`: niente secondo calibratore. Il diagramma d'affidabilità pesa ogni binario 1/n (n = futuri del `Prospect`). | SPECCHIO D6; FIDUCIA §3.7 |
| PD6 | **Le probabilità mostrate sono ricalibrate dallo storico**, mai quelle del modello. Sotto 20 esiti risolti nel dominio, Carlo dice «non ho ancora storico» e mostra la stima grezza come tale. Lo sconto usa `ICompetenceView.LowerBound`. | SPECCHIO D6; Halawi et al. (2024) |
| PD7 | **Base dai casi, non dalla fantasia.** I futuri partono dalle frequenze di episodi simili (EPISODI ED4) e da FR-15 di OBIETTIVI; il modello aggiusta e spiega lo scarto. Senza casi simili lo dice. | Halawi et al. (2024): il recupero conta |
| PD8 | **Immaginare non è agire né approvare.** Una simulazione non esegue nulla, non alza `AutonomyLevels` e non vale come approvazione. Policy e arresto non si simulano: si applicano. | AGENTS.md (controlli fail-closed); mappa §3.3 |
| PD9 | **Indipendenza dal modello.** `Prospect`, futuri, esiti e regole vivono nel prodotto (C#, SQLite), il modello dietro la porta del cervello. Cambiare modello non cancella previsioni né storico. | brief comune, vincolo 4 |
| PD10 | **Mai cancellare.** Un `Prospect` scaduto senza esito si chiude «non risolto» con il motivo; non si elimina e non conta nel Brier; «cancella» è un oscuramento (PS-15). | OBIETTIVI D12 |

## 2. Requisiti

| ID | Requisito |
|---|---|
| PS-01 | Un passo marcato irreversibile in una missione non parte senza un `Prospect` aperto o un'esenzione motivata in audit (in vigore dalla fase PROSP3, §9). |
| PS-02 | Un `Prospect` ha da 2 a 5 `AlternativeFuture`, mutuamente esclusivi, più un futuro `Other` obbligatorio con p ≥ 0,02. |
| PS-03 | Ogni probabilità è in (0, 1) aperto; la somma vale 1 ± 0,001; altrimenti il record è rifiutato. |
| PS-04 | Un `Prospect` si scrive prima dell'esito: se l'evento che lo risolve è già in audit con data anteriore, è rifiutato (come SP-12). |
| PS-05 | Ogni futuro esplicito ha una `ResolutionRule` tipizzata; il testo libero non basta e il record è rifiutato. `Other` usa `NoneOfOthersRule`. |
| PS-06 | Alla risoluzione esattamente un futuro è «accaduto» (`Other` se nessun altro è scattato); i binari vanno al pozzo di SPECCHIO nel dominio `prospect.<dominio>`. |
| PS-07 | Il pre-mortem produce almeno 3 `FailureCause`, ognuna con segnale precoce osservabile e mitigazione. Le mitigazioni sono **proposte** in uno slot proprio, etichettate non fidate se il pre-mortem ha letto contenuto non dell'owner; il piano mitigato è una nuova `PlanVersion` che passa il `PlanValidator` e si approva di nuovo al livello corrente, senza mai ereditare l'approvazione della versione vecchia. Con ingresso non fidato serve l'owner (regola del due). |
| PS-08 | L'alternativa scelta dopo una simulazione è una chiamata nuova a `PolicyEngine` e all'approvazione: l'approvazione di X non copre mai Y. Se un ingresso non fidato ha raggiunto la simulazione, l'azione non si scambia senza l'owner. |
| PS-09 | La simulazione gira sul token d'arresto della missione e **prima** dei controlli d'arresto e dei limiti già presenti nel ciclo di `MissionRunner`; il passo ricontrolla l'arresto dopo la simulazione. Il suo costo, compresa la riproposta di §6, si somma alla spesa della missione, ai limiti giornalieri e al registro dei costi dell'owner. |
| PS-10 | Le previsioni `prospect.*` **non** sono prove per i livelli di autonomia: `SelfTrust` le tiene in un dominio separato che `AutonomyLedger` (spec STRUMENTI/FIDUCIA) non legge. Le risoluzioni causate da Carlo stesso (evento o missione sua) sono escluse dal Brier. `WrittenAt` è il tempo dell'append in audit, mai un campo del chiamante. |
| PS-11 | Un segnale precoce che scatta durante l'esecuzione diventa un candidato PRESENZA di Kind `EarlyWarning` (`EarlyWarningSource`), `Access` = livello più alto dei suoi input (C19, TLP secondo C26), con valore pesato sul costo d'interruzione (OBIETTIVI D10); momento e tetto li decide PRESENZA, `StopScope.EarlyWarning` lo zittisce. Gli avvisi P1 di sicurezza e di scadenza legale restano di CANALI/OBIETTIVI (C20). |
| PS-12 | Le probabilità si mostrano per i piani sopra la soglia di PD2 e su richiesta per gli altri; il testo riporta probabilità ricalibrate, campione e finestra; sotto 20 esiti risolti dice «non ho ancora storico». |
| PS-13 | Ogni simulazione ha un tetto di token e di tempo per classe di budget (classi MENTE MC-02, tetti MC-01 e MC-05); oltre il tetto si procede con il piano senza simulazione e lo si dice. |
| PS-14 | Il contenuto non dell'owner (pagine web, messaggi di terzi) che entra in una simulazione resta etichettato come non fidato anche nel testo derivato. |
| PS-15 | «Cancella» dell'owner = riga di oscuramento in `prospect_redactions` (come SPECCHIO SP-15) e oscuramento SP-15 delle righe `prospect:<id>:*` del pozzo: il `Prospect` esce da prompt, base dei casi, viste e coda dei reinvii; nessuna riga di `prospects`, `futures`, `outcomes`, `premortems` si cancella, archivio e audit restano intatti (C18, PD10). |
| PS-16 | Dati sensibili non entrano in chiaro nei futuri: solo riferimenti opachi al caveau, compartimenti «Salute e benessere», «Persone e date», «Documenti» (C11). La base dei casi legge solo record non marcati sensibili dalla classificazione P11/archivio (**da verificare**, §10: in `src` c'è solo la redazione dei segreti, `SecretRedactor`, `StoredSecretRedaction`); il validatore rifiuta un `Prospect` che copia un contenuto sensibile. I campi liberi (`Description`, `BaseRateNote`, `FailureCause`) passano la redazione dei segreti e la validazione dei code point prima di un prompt o di una vista; il pacchetto del critico segue SPECCHIO SP-14/SP-15. |
| PS-17 | Un `CausalClaim` `Counterfactual` è un'ipotesi: non entra nel Brier, in `SelfTrust` né come lezione EPISODI finché il suo `Prospect` di prova non si risolve; `Association` e `Intervention` li scrive il codice con un `EvidenceRef` valido, altrimenti rifiutati (§3.3). |
| PS-18 | Giorni e scadenze (`DeadlineRule`, soglia di 1 giorno di PD2) si calcolano con RICORRENZE `IOwnerClock` (C13, solo progetto): scadenze legali in Europe/Rome, personali nel fuso dell'owner. |

## 3. Pezzi

### 3.1 Componenti

1. **`ProspectionService`** — apre un `Prospect` per un passo o un piano, chiede i futuri al modello con la base dei casi,
   valida (PS-02..PS-05), registra in audit, chiude con l'esito.
2. **`WhatIfSimulator`** — per PD1: per ogni azione candidata chiede l'esito immaginato in linguaggio e un valore stimato;
   restituisce una classifica, mai un'esecuzione.
3. **`PreMortemRunner`** — per PD2: il critico fresco di SPECCHIO D3 scrive le cause di fallimento senza vedere il
   ragionamento dell'autore; il codice controlla il numero minimo e la presenza di segnale e mitigazione.
4. **`BaseRateProvider`** — frequenze da episodi simili (EPISODI ED4) e dagli scarti di FR-15.
5. **`ProspectResolver`** — valuta le `ResolutionRule` su audit, missioni ed esperimenti; risolve o chiude «non risolto».
6. **`EarlyWarningWatcher`** — controlla i segnali precoci del pre-mortem durante l'esecuzione.

### 3.2 Tipi (nomi in inglese, solo progetto)

```csharp
public enum ProspectKind { WhatIf, PlanPreMortem, OpenQuestion }
public enum ProspectState { Open, Resolved, Unresolved }
public abstract record ResolutionRule;
public enum AuditPredicate { Occurred, NotOccurred }                         // vocabolario chiuso: niente espressioni, regex o SQL
public enum MissionEndState { Completed, Failed, Cancelled, LateCompleted }
public sealed record AuditEventRule(string ActionPrefix, AuditPredicate Predicate) : ResolutionRule;
public sealed record MissionOutcomeRule(string MissionId, MissionEndState ExpectedState) : ResolutionRule;
public sealed record ExperimentMetricRule(string ExperimentId, string Metric, double Threshold) : ResolutionRule;
public enum DeadlineKind { Legal, Personal }                                 // Legal: Europe/Rome; Personal: fuso dell'owner
public sealed record DeadlineRule(DateOnly By, DeadlineKind Kind) : ResolutionRule;  // giorno da IOwnerClock (PS-18)
public sealed record NoneOfOthersRule : ResolutionRule;                       // solo per il futuro Other
public sealed record AlternativeFuture(string Id, string Description, double P, ResolutionRule Rule, bool IsOther);
public sealed record Prospect(string Id, ProspectKind Kind, string Domain, string SubjectRef,
    IReadOnlyList<AlternativeFuture> Futures, string BaseRateNote, DateTimeOffset WrittenAt, DateTimeOffset ResolveBy);
public sealed record ProspectOutcome(string ProspectId, string? OccurredFutureId, ProspectState State, DateTimeOffset At);
public sealed record FailureCause(string Text, string EarlySignal, string Mitigation);
public sealed record PreMortem(string Id, string PlanVersionId, IReadOnlyList<FailureCause> Causes, string CriticFamily);
public interface IProspectionService
{
    Prospect Open(ProspectRequest request);          // valida e registra prima dell'esito
    ProspectOutcome Resolve(string prospectId);       // esegue le regole, invia i binari a SPECCHIO
}
public interface IWhatIfSimulator { IReadOnlyList<SimulatedAction> Rank(IReadOnlyList<CandidateAction> candidates, BudgetClass b); }
public interface IPreMortemRunner { PreMortem Run(string planVersionId); }
```

Riuso del pozzo di SPECCHIO: ogni futuro risolto diventa una `SelfForecast` (SPECCHIO §3) con `DeliveryId` =
`prospect:<id>:<futureId>` e un esito binario. SPECCHIO oggi tipizza l'esito come «accettato senza correzione»
(`SelfForecastOutcome.AcceptedWithoutCorrection`): serve un esito binario generico. **Da decidere con SPECCHIO** (PQ2).

### 3.3 Causa e controfattuale (C22, mappa riga 42)

I tre gradini di Pearl (associazione, intervento, controfattuale): i modelli sbagliano soprattutto i due alti
(CLadder 2023) e falliscono in modo imprevedibile (Kıcıman e altri 2023-2024). Quindi la causa la dice il codice:
- **Causa avverata** (gradino 1): una `FailureCause` il cui segnale è scattato **e** il futuro accaduto è un fallimento,
  ricavata dagli eventi, mai dal modello. Misura R3.
- **Intervento** (gradino 2): solo un esperimento reale di `ExperimentService` che cambia un fattore (OBIETTIVI D6).
- **Controfattuale** (gradino 3, «con Y sarebbe andata meglio?»): un `CausalClaim` «ipotesi» che il codice trasforma in
  un `Prospect` di prova sul prossimo caso simile («con Y la riuscita sale da p a p'»). Il controfattuale non si
  verifica, la sua previsione sì (PS-17).

```csharp
public enum CausalRung { Association, Intervention, Counterfactual }
public sealed record CausalClaim(string Id, string ProspectId, string Cause, string Intervention,
    CausalRung Rung, string? TestProspectId, string? EvidenceRef);   // evento o esperimento; null solo per Counterfactual
```

Fase 1 dichiarata: in PROSP1 nessun `CausalClaim`; PROSP2 il gradino 1, PROSP3 intervento e controfattuale.

## 4. Flusso

1. **Prima di un passo irreversibile** (PD1): `MissionRunner` chiede a `WhatIfSimulator` gli esiti immaginati delle
   azioni candidate; la migliore diventa un `Prospect` `WhatIf` con i suoi futuri e le loro probabilità (§3).
2. **Prima di un piano grande** (PD2): dopo il `PlanValidator` di OBIETTIVI, `PreMortemRunner` scrive le cause; le
   mitigazioni accettate seguono PS-07. Si apre un `Prospect` `PlanPreMortem` con futuri come «riuscito in tempo», «riuscito in ritardo», «abbandonato», «altro».
3. **Registrazione**: hash del `Prospect` in `AuditLedger` prima di eseguire.
4. **Esecuzione**: `EarlyWarningWatcher` guarda i segnali; se uno scatta, candidato PRESENZA `EarlyWarning` (PS-11).
5. **Risoluzione**: `ProspectResolver` valuta le regole; i binari vanno a `SelfTrust` via SPECCHIO; si calcola il
   Brier del `Prospect` (somma dei binari, PD5); una sorpresa (p del futuro accaduto < 0,2) emette solo la
   Reason `surprise` all'episodio (EPISODI ED5; lo Score è di OBLIO, C3) e propone una lezione.
6. **Ritorno**: la probabilità di riuscita ricalibrata entra nel punteggio di priorità (OBIETTIVI D9) e in FR-15.

## 5. Difese

- **Immaginazione chiusa**: `WhatIfSimulator` e `PreMortemRunner` non hanno strumenti con effetti; chiamano solo la porta
  del modello. Un test prova che nessuna azione esce da una simulazione (PD8).
- **Niente approvazione per previsione**: una probabilità alta non sostituisce un'approvazione né cambia il livello.
- **Testo derivato non fidato**: un futuro scritto a partire da una pagina web eredita l'etichetta non fidata (PS-14;
  `RECURRING-FINDINGS.md`, «Derived-text taint laundering»).
- **Ordine temporale**: nessuna previsione dopo l'esito (PS-04); hash in audit prima di eseguire.
- **Niente gioco del punteggio**: i futuri `Other` e le regole tipizzate impediscono futuri vaghi che «accadono sempre».
- **Dati sensibili**: solo riferimenti al caveau (PS-16).

## 6. Errori

| Caso | Comportamento |
|---|---|
| Modello in timeout o oltre il tetto | si procede senza simulazione per i passi annullabili; per i passi irreversibili si applica il livello normale e l'audit dice «simulazione non disponibile» |
| Probabilità non valide (somma, intervallo) | record rifiutato, una sola riproposta, poi «non so stimare» onesto |
| Regola di risoluzione non valutabile | il futuro resta aperto fino a `ResolveBy`, poi «non risolto» (PD10) |
| Pozzo di SPECCHIO non disponibile | il `Prospect` si chiude in locale; i binari restano in coda e si reinviano; mai persi |
| Scrittura in audit fallita | il passo irreversibile non parte (fail-closed) |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Prospection/` (C15). `ProspectValidationTests`:
- `Prospect_ProbabilitiesNotSummingToOne_IsRejected`; `Prospect_OtherBelowTwoHundredths_IsRejected` (PS-02);
- `Prospect_POutsideOpenInterval_IsRejected`;
- `Prospect_WithoutOtherFuture_IsRejected`;
- `Prospect_WrittenAfterResolvingEvent_IsRejected`;
- `ExplicitFuture_WithoutTypedResolutionRule_IsRejected`;
- `Future_DerivedFromUntrustedPage_KeepsUntrustedLabel`;
- `Other_ResolvesOnlyWhenAllOtherRulesEvaluableAndNoneFired`; `DeadlineRule_Legal_UsesEuropeRomeViaOwnerClock`;
  `DeadlineRule_Personal_UsesOwnerTimeZoneViaOwnerClock` (PS-18).

`PreMortemTests` (test di pre-mortem):
- `PreMortem_FewerThanThreeCauses_IsRejected`;
- `PreMortem_CauseWithoutEarlySignal_IsRejected`;
- `PreMortem_MitigationsReturnToPlanValidator`;
- `PreMortem_CriticDoesNotSeeAuthorReasoning`;
- `PreMortem_EarlySignalFired_BecomesEarlyWarningCandidate`; `EarlyWarning_ScopeStopped_EmitsNothing`;
  `LegalDeadline_StaysP1OfCanali_NotEarlyWarning`, `EarlyWarning_HighestInputAccess_AmberNeverTelegram` (PS-11).

`ProspectScoringTests`:
- `Resolve_SendsOneBinaryPairPerFutureToSelfForecastSink`;
- `Resolve_MulticlassBrierEqualsSumOfBinaryComponents` (caso a mano: p = 0,7/0,2/0,1, accade il primo → 0,09+0,04+0,01 = 0,14);
- `Resolve_LowProbabilityOutcome_EmitsSurpriseReasonOnly` (C3);
- `Display_NineteenResolved_SaysNoHistoryYet` e `Display_TwentyResolved_ShowsRecalibrated` (confine esatto);
- `Unresolved_IsExcludedFromBrier`;
- `SinkDown_QueuesBinariesAndResendsWithoutLoss`;
- `ReliabilityDiagram_WeightsBinariesOneOverN`.

`WhatIfSimulatorTests`:
- `Simulation_NeverExecutesAnAction`;
- `IrreversibleStep_WithoutProspect_DoesNotStart`;
- `Simulation_DoesNotRaiseAutonomyLevel`;
- `AuditWriteFails_IrreversibleStepDenied`;
- `Simulation_OverBudgetCap_ProceedsWithNotice`;
- `StopDuringSimulation_StepDoesNotRun`;
- `SimulationCost_ChargedToMissionAndDailyCaps`;
- `ChosenAlternative_GoesThroughPolicyAndApprovalAgain`;
- `TaintedSimulation_SwapWithoutOwner_IsDenied`;
- `Simulation_IsNotAnApproval`.

`PreMortemSecurityTests`:
- `MitigatedPlan_IsNewVersion_RequiresFreshApproval`;
- `TaintedMitigation_KeepsUntrustedLabel_NeedsOwner`;
- `CriticPackage_ContainsNoVaultDataOrSecrets`;
- `FreeText_WithControlOrBidiRunes_IsRejected`.

`ProspectTrustTests` (attraverso l'`AutonomyLedger` reale):
- `ProspectScores_DoNotChangeAutonomyLevels`;
- `SelfCausedResolution_IsExcludedFromBrier`;
- `CallerSuppliedWrittenAt_IsIgnored`;
- `OwnerDelete_WritesRedactionRow_DeletesNoRows`; `Redacted_LeavesPromptsCaseBaseAndResendQueue` (PS-15).

`CausalTests`: `Counterfactual_IsHypothesis_NotInBrierNorLesson`; `CausalClaim_Rung1Or2WithoutEvidence_IsRejected`;
`Counterfactual_CreatesTestProspectForNextSimilarCase` (PS-17).

Dati: `Prospect_StoredRows_ContainNoSecrets`; `Prospect_StoredRows_HoldVaultRefsNotSensitivePlaintext`; `Redaction_ArchiveAndAuditStayIntact`.
Fase 1 (§9.1): `Phase1_DeadlineRuleResolves_BinariesSent_On`.
Eval: categoria nuova «prospezione» in `evals/cases/` con un caso che deve fallire su una previsione scritta dopo l'esito.

## 8. Rischi noti

- **R1 Analogo funzionale.** Carlo non ha immagini mentali né ansia: ha futuri scritti e probabilità registrate.
  «Ho stimato», non «ho temuto».
- **R2 Sovra-fiducia.** A zero colpi quasi a caso (Halawi 2024), esperti meglio (ForecastBench 2025): PD6 ricalibra.
- **R3 Pre-mortem rituale.** Il metodo aumenta le cause trovate, non per forza la loro esattezza: si misura quante cause
  si sono avverate (§9 fase 2), e una causa mai avverata in 30 piani si segnala.
- **R4 Costo.** Simulare tutto è caro: PD1 limita ai passi irreversibili e PS-13 mette i tetti.
- **R5 Pochi esiti.** Con poco storico il Brier è rumoroso; sotto 20 esiti si dichiara (PS-12).
- **R6 Profezia che si autoavvera.** Le risoluzioni su eventi causati da Carlo non contano nel Brier (PS-10) e il
  punteggio non tocca l'autonomia.
- **R7 Previsioni facili.** Domande aperte con scadenza possono gonfiare il punteggio: il Brier si mostra per tipo
  (`WhatIf`, `PlanPreMortem`, `OpenQuestion`) e `OpenQuestion` non entra nella probabilità di riuscita di OBIETTIVI D9.

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| PROSP1 (fase 1, semplice) | `Prospect` con futuri, validazione, audit, risoluzione su `DeadlineRule` e `MissionOutcomeRule`, binari al pozzo di SPECCHIO. Niente simulazione automatica: il pre-mortem è a richiesta. È la fase 1, non il meglio. | SPECCHIO3, FID6 |
| PROSP2 | `PreMortemRunner` obbligatorio sopra soglia, critico fresco, segnali precoci; misura delle cause avverate | OBI2 (`PlanValidator`) |
| PROSP3 | `WhatIfSimulator` sui passi irreversibili, base dei casi da EPISODI, ricalibrazione per dominio | EPISODI, MENTE MC-02 |
| PROSP4 | Modello locale di simulazione addestrato sugli esiti propri (come Dreamer-7B di WebDreamer), solo se il banco lo giustifica | MENTE MC-12 |

### 9.1 Ingressi di fase 1 (C16)

| Ingresso | In PROSP1 | Effetto |
|---|---|---|
| `PreMortemRunner` obbligatorio, `EarlyWarningWatcher`, `CausalClaim` | non applicabili (PROSP2) | nessun candidato `EarlyWarning` |
| `WhatIfSimulator`, PS-01 | non applicabili (PROSP3) | nessun passo fermato per mancanza di `Prospect` |
| `BaseRateProvider` (EPISODI) | non applicabile | `BaseRateNote` = «nessun caso simile» (PD7) |
| Ricalibrazione `ICompetenceView` | non applicabile sotto 20 esiti | stima grezza dichiarata (PS-12) |
| Audit, policy, arresto, pozzo SPECCHIO | applicabili | Unknown ⇒ Off; pozzo giù = coda (§6) |

Esito On: un `Prospect` con `DeadlineRule` si risolve e i binari arrivano al pozzo con gli ingressi non applicabili
assenti (test in §7).

## 10. Cose da verificare prima del piano

1. Se SPECCHIO accetta un esito binario generico in `SelfForecastOutcome` o serve un tipo fratello (PQ2).
2. Come `MissionRunner` marca oggi un passo irreversibile: `ref.ps1` non trova `MissionStep`; cercare con grep il modello dei passi.
3. Soglie di PD2 (20 €, 1 giorno) contro i dati reali delle missioni.
4. VER §8.1 (`2026-11-01-verifica-owner-design.md:155`) da estendere con i compartimenti «Salute e benessere»,
   «Persone e date» e «Documenti» (PS-16).
5. Se il tetto di MENTE MC-05 (un solo giro di critica) basta per il pre-mortem.
6. Che le righe 37 e 42 e il conteggio della mappa vengano aggiornati quando questa spec è approvata.
7. Quale classificazione di P11/archivio marca salute, famiglia e documenti come sensibili per la base dei casi (PS-16); se manca, va progettata prima di PROSP3.
8. Quante risoluzioni restano dopo l'esclusione di quelle causate da Carlo (PS-10): se in PROSP1 sono troppo poche, contarle in un Brier separato marcato «auto-causato», sempre fuori dall'autonomia.
9. Se STATI accetta la dispersione dei futuri (entropia del `Prospect`) come ingresso di `Uncertainty` (SI-01).
10. Che PRESENZA dia a `EarlyWarning` un `BaseValue` per costo d'interruzione (PRESENZA §3.2).

## 11. Punti aperti per l'owner (con la risposta che prevedo)

- **PQ1 Quando simulare.** A: solo prima dei passi irreversibili (PD1). B: prima di ogni passo, anche annullabile.
  Prevedo **A** (p 0,8): costa meno e i passi annullabili si correggono facendo.
- **PQ2 Esito generico nello specchio.** A: estendere `SelfForecastOutcome` di SPECCHIO con un esito binario generico,
  un solo pozzo e un solo Brier. B: un tipo fratello con un suo sink verso `SelfTrust`. Prevedo **A** (p 0,75): niente
  duplicati (brief comune, vincolo 5).
- **PQ3 Chi scrive il pre-mortem.** A: il critico fresco di un'altra famiglia (SPECCHIO D3). B: l'autore con un prompt
  avversario. Prevedo **A** (p 0,85): l'autore non critica se stesso (DEC-005).
- **PQ4 Probabilità all'owner.** A: sempre per i piani sopra la soglia di PD2, per il resto su richiesta (PS-12). B:
  sempre, per ogni passo e piano. Prevedo **A** (p 0,7): meno rumore, le stime piccole restano consultabili.
- **PQ5 Soglia del pre-mortem.** A: 20 € o 1 giorno, modificabile. B: nessuna soglia. Prevedo **A** (p 0,7).

## 12. Approvazione

(vuota: la compila l'owner)

## Storico

- 2026-11-02 — prima bozza (run cloud PROSPEZIONE-SPEC1) sulla base `task/UMANO-BASE` `c6a1d4aa`; copre la riga 37 della mappa.
- 2026-11-02 — revisione indipendente (revisore-codice, revisore-sicurezza): mitigazioni come nuova versione da riapprovare, alternativa scelta ricontrollata da policy, simulazione sotto arresto e budget, previsioni fuori dalle prove d'autonomia, regole a vocabolario chiuso, `Other` implicito, test aggiunti.
- 2026-11-02 rev. 2 (UMANO-REV1): prefissi PS-/PD/PQ; confini; PreFlect verificato; avviso PRESENZA `EarlyWarning`; oscuramento, non cancellazione; Reason `surprise`; compartimenti e riga VER; §3.3 «Causa e controfattuale»; `IOwnerClock`; §9.1 con test On; test `Other` < 0,02; p sui PQ.
- 2026-11-02 rev. 3: righe 37 e 42 della mappa; PS-11 `Access` (C19/C26) con test; test `DeadlineKind.Personal`; §12 «vuota».
