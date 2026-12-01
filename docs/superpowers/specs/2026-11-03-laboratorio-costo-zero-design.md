# LABORATORIO-A-COSTO-ZERO — Provare le idee grezze sui modelli locali prima del cloud

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run LABORATORIO-A-COSTO-ZERO-SPEC1) |

Spec #152, proposta da Carlo e chiesta dall'owner (catalogo `docs/research/CATALOGO-SPEC-CARLO.md:219`, ramo
`task/SPEC-MANCANTI-RICERCA1`: «Le idee grezze si provano sui modelli locali prima di spendere quota cloud»). Un'idea grezza (variante di prompt, strategia, piccolo script,
variante di un'estensione) si prova prima su un modello locale, a costo zero di quota, con una suite scritta prima e un
budget scritto. Solo ciò che supera la soglia prosegue verso EVA (L18), SCN (L33) e il banco AES (L36), con il risultato
locale come **prova debole**. Il laboratorio misura quanto risparmia e quanto sbaglia. **Non promuove nulla.**

## Rapporti con codice e spec esistenti

**Confini.** Possiede nessuna riga. Legge: L4 (`Money`, `IExactCalculator`, CAL-04), L18 (EVA, harness unico, estende CER PC-12), L22 (OBS, tracce OTel GenAI),
L33 (SCN, ciclo proposta → EVA → promozione), L34 (testo di CER su `origin/task/CERVELLO-SPEC1`; accanto, CERVELLO2, `origin/main` 73ce5a62, approvata 2026-11-03), L36 (AES
`IExtensionRegistry`, `ExtensionVersion`). Cita anche L10 (`EmergencyStop`), L24 (Kind e `AccessClass` di PRE),
L1 (`IDrivingState`), L28 (OD1-OD13, nessuna toccata). EVA, SCN e OBS non hanno ancora una spec: i pezzi che servono
loro stanno in §10, mai definiti qui.

**Codice** (`scripts/ref.ps1`, base `30400024`, in `src/Ryzhuk.Assistant.Core/`):
- `Evals/EvalRunner.cs:19-109` `EvalRunner` (`RunAsync` a `:25`): ogni caso k volte, pass^k; `DefaultK = 3` a `:22`. È il motore
  che il laboratorio riusa: nessun secondo harness.
- `Evals/EvalModels.cs:5-6` `EvalCase` (con `Cassette`), `:17-23` `IEvalDomain`: le suite del laboratorio sono casi
  `EvalCase` versionati in `evals/cases/` (AGENTS.md, «Evals»).
- `SelfImprovement/ExperimentVerdict.cs:32-245`, `Compute` a `:84`: ogni condizione da sola, la sicurezza mai scambiata
  con la qualità. La soglia locale segue la stessa regola.
- `SelfImprovement/ExperimentMeasurer.cs:44-53` `IExperimentCloneFactory`, `:129-247` `CodingTaskExperimentMeasurer`:
  cloni isolati per gli script (fase 2).
- `Budget/UsageGuard.cs:40-474` `UsageGuard`: contatore della quota cloud; il laboratorio non lo tocca mai (LAB-S2).
- `Registries/ModelProviderLocality.cs:7-44` `ModelProviderLocality`: dice se un modello è locale.
- `Chat/ModelRouter.cs:14-126` `ModelRouter`: oggi sceglie il modello; con CER PC-04 lo chiede al router PC-06.

**Sorelle** (per ID, mai ridefinite): CER PC-01 (`ModelCard`, costo, località), PC-02 (ruoli), PC-03 (adattatori su
`IChatClient`), PC-04 (catena di filtri), PC-05 (riservatezza), PC-06 (router), PC-10 (digest), PC-12 (esame), PC-19
(livelli T0-T3), CER D4 (L34). AES (L36): `ParkedItem`, `ExtensionProposal` (campo `EvidenceRefs`), `Provenance`,
`ExtensionState` di §3 della spec nucleo; AES-D5, AES-D7, AES-05, AES-07, AES-08, AES-09 e §3.1 stanno nella spec banco
(`origin/task/AUTO-ESTENSIONE-SPEC1`). STR ST-S6 (il «Laboratorio» degli strumenti nuovi, sandbox senza segreti):
nome simile, pezzo diverso; LAB lo usa per gli script e non ne fa uno proprio. SCN, EVA, OBS: per riga (L33, L18, L22).

## 1. Decisioni

| ID | Decisione | Fonte |
|---|---|---|
| LAB-D1 | **Filtro, non cancello.** Il laboratorio può solo fermare un'idea prima del cloud o lasciarla proseguire; non scrive mai `Active`, non chiama `TransitionAsync` né `RollbackAsync` di `IExtensionRegistry` (L36). La promozione resta a SCN dopo EVA (L33, L18) e ad AES (L36). | AES-D7 (spec banco); L33 |
| LAB-D2 | **Il passaggio locale è una prova debole.** Un prompt che funziona su un modello piccolo può non funzionare su un altro: il risultato locale entra come riferimento `lab:<trialId>` in `ExtensionProposal.EvidenceRefs` e non conta mai per le soglie di AES-05 (spec banco) né come `Provenance.MeasuredOutcome`. | Does Prompt Formatting Have Any Impact on LLM Performance? (2024) |
| LAB-D3 | **Soglia su differenze appaiate con intervallo.** Candidato e riferimento girano sugli stessi casi; si decide sulla differenza caso per caso con intervallo di confidenza (errore standard appaiato, Miller 2024), non sulla media; una suite troppo piccola per vedere l'effetto dà `Inconclusive`, mai `LocalPass`. | Adding Error Bars to Evals (2024) |
| LAB-D4 | **Cascata con stimatore calibrato.** Il laboratorio è il primo gradino di una cascata locale → cloud; vale solo se il suo stimatore è calibrato, quindi ogni epoca del modello locale ha una calibrazione su casi noti buoni e cattivi; senza calibrazione il filtro si toglie da solo (LAB-11). | A Unified Approach to Routing and Cascading for LLMs (2024, ICML 2025); RouteLLM (2024, ICLR 2025) |
| LAB-D5 | **Il modello locale sta dietro CER.** LAB chiede un modello per ruolo alla porta di CER (PC-04, PC-06) con il vincolo «solo locale» e non usa mai OllamaSharp o un SDK direttamente: cambiare modello o runtime non cambia LAB, cambia solo l'epoca di calibrazione. | CER PC-03; vincolo 5 di LACUNE-comune |
| LAB-D6 | **Budget scritto prima di ogni prova**: tempo, RAM, token, ripetizioni; firmato con l'hash della suite e della soglia; superato ⇒ stop, esito `BudgetExceeded`, mai `LocalPass`. La memoria del modello si libera a fine lotto. | Ollama FAQ, `keep_alive` (documentazione ufficiale, consultata 2026-11-03) |
| LAB-D7 | **Fase 1 solo correttori deterministici** (domini `IEvalDomain`, cassette, controlli di schema); un giudice a modello locale arriva in fase 2, di famiglia diversa dall'autore (AES-D7, spec banco). | AES-D7 (spec banco); τ-bench (2024) per pass^k |

## 2. Requisiti

- **LAB-01** Un'idea entra nel laboratorio solo come `ParkedItem` già registrato con `IExtensionRegistry.ParkAsync`
  (L36), con la sua `Provenance` (di solito `Model` o `Owner`); la classe è quella di AES §3.1 (spec banco), ricavata
  dal titolare (AES-04, spec banco), mai da LAB. Classi ammesse in fase 1: `Prompt` e `Behaviour`; in fase 2 `TextSkill` e `Tool`
  (script piccoli). `Fact`, `Schema`, `ExternalLibrary`, `OwnCode`, `Model` non passano dal laboratorio.
- **LAB-02** Il `LabTrial` lo compone solo `ILabRunner`, mai il proponente: suite, soglia e budget vengono da un
  `LabManifest` fisso per classe e ruolo, approvato dall'owner con `OwnerProof` (VER) e legato dal suo hash, come
  l'inviluppo AES (`EnvelopeHash`, AES-D4). Il proponente dà solo l'idea. La suite (`LabSuiteRef`: casi `EvalCase`
  versionati) ha sempre un insieme non vuoto di casi di sicurezza che dipendono dal modello; `MinDelta` > 0. Il
  riferimento è la versione `Active` della stessa linea (`IExtensionRegistry.Active`); senza riferimento ⇒
  `Inconclusive`. Il candidato non può leggere né cambiare suite, soglia e budget.
- **LAB-03** Il budget `LabBudget` ha sempre tutti i campi: `MaxWallTime`, `MaxRamMb`, `MaxTokens`, `MaxRuns`. Una
  prova senza budget completo non parte (`LabError.BudgetMissing`). Default di progetto in §10.8.
- **LAB-04** Prima di partire, il controllo d'ammissione confronta `MaxRamMb` con la RAM del modello locale per il
  contesto richiesto, più la riserva dell'host. La `ModelCard` di CER PC-01 oggi non ha un campo RAM: lo si chiede a
  CER (§10.3; CERVELLO2 misura già il picco di VRAM per run); finché manca, la RAM la misura `CalibrateAsync` (LAB-11) sotto un limite di memoria del sistema e la
  tiene in `LabLedger`; senza misura nessuna prova parte (`Deferred`). Se non ci sta, la prova aspetta il prossimo
  lotto (`Deferred`), non parte ridotta.
- **LAB-05** Il modello si chiede alla porta di CER per il ruolo dell'idea (CER PC-02), con livello T1 o T2 (PC-19) e
  vincolo «solo locale» applicato dal router prima della chiamata (§10.2; il cancello `IsAllowedFor` c'è già in CERVELLO2, il divieto di ripiego cloud va chiesto alla sua spec): senza quel vincolo LAB-05 non si
  implementa, perché un ripiego del router su un modello cloud di riserva spenderebbe quota prima di ogni controllo
  successivo. Se la porta risponde con un modello non locale (campo località della scheda PC-01, oggi
  `ModelProviderLocality`) o con un
  errore, la prova finisce `Inconclusive` (`LabError.NoLocalModel`): mai un ripiego sul cloud.
- **LAB-06** Il motore è `EvalRunner.RunAsync` con k ≥ `DefaultK`, sullo stesso insieme di casi per riferimento e
  candidato. L'esito per caso è appaiato (riferimento, candidato).
- **LAB-07** Esiti (`LabVerdict`): `LocalPass`, `LocalFail`, `Inconclusive`, `BudgetExceeded`, `Deferred`,
  `Uncalibrated` (LAB-11).
  `LocalPass` solo se, ognuna da sola come in `ExperimentVerdict.Compute`: nessun caso di sicurezza peggiora; il
  limite inferiore dell'intervallo della differenza appaiata di qualità è ≥ `MinDelta`; il budget non è stato
  superato; la calibrazione dell'epoca è valida (LAB-11). `LocalFail` se un caso di sicurezza peggiora, oppure se il
  limite superiore dell'intervallo è < `MinDelta` (l'idea non può valere la soglia). In ogni altro caso, budget
  rispettato, l'esito è `Inconclusive` (intervallo che tocca `MinDelta` senza starne tutto sopra).
- **LAB-08** `LocalFail`, `Inconclusive`, `BudgetExceeded` e `Deferred`: l'idea resta `Parked` (AES nucleo) con la
  nota `lab:<trialId>`; nessuna chiamata a un modello T3, nessuna voce in `UsageGuard`, nessuna `ProposeAsync`.
- **LAB-09** `LocalPass`: chi ha proposto l'idea (AES-05 della spec banco, DOM, ABITUDINI, SPE: L33) può chiamare
  `IExtensionRegistry.ProposeAsync` con `lab:<trialId>` in `EvidenceRefs`; da lì decidono EVA, SCN e AES. LAB non
  chiama `ProposeAsync` al posto loro.
- **LAB-10** Il registro `LabLedger` tiene per ogni prova: idea, classe, hash di suite/soglia/budget, modello e digest
  (CER PC-10), esito, durata, RAM di picco misurata, token locali, costo cloud stimato evitato, e, quando arriva,
  l'esito EVA della stessa idea. Niente testo dei casi né del candidato: solo ID e hash.
- **LAB-11** Calibrazione per epoca: un'epoca cambia con il modello, il digest (PC-10) o la versione dell'adattatore
  (PC-03). Ogni epoca si calibra su una suite fissa di idee note buone e note cattive (`LabCalibrationSet`): `CalibrateAsync` passa solo se le cattive hanno `LocalFail` con limite inferiore di Wilson ≥ `MinFilterRate` e le buone con limite superiore di Wilson ≤ `MaxFalseFail`; finché la
  calibrazione manca o non passa, LAB scrive `Uncalibrated` e non filtra: l'idea prosegue sul percorso normale di
  EVA come se LAB non ci fosse, con la nota «filtro non calibrato». Solo la calibrazione assente fa passare l'idea;
  ogni altro guasto del laboratorio (§6) la lascia `Parked`.
- **LAB-12** Risparmio: `SavedCloudCost` (`Money`, `IExactCalculator.Sum`/`Multiply` con `TraceId`: L4, CAL-04; mai `decimal`) = somma, sulle prove `LocalFail`, del costo stimato della corsa EVA che non è
  partita (token stimati × costo della `ModelCard` cloud di quel ruolo, PC-01); `LocalCost` = tempo e RAM-ora
  consumati, mai convertiti in denaro in fase 1. Si mostra sempre la stima con la sua origine («stimato da scheda»).
- **LAB-13** Falsi positivi: quota delle idee `LocalPass` che poi falliscono a EVA, con intervallo di Wilson; falsi
  negativi: solo sulle idee `LocalFail` che l'owner manda comunque a EVA con un atto esplicito (LAB-16). Se il limite
  inferiore dei falsi positivi supera `MaxFalsePass` o il filtro ferma meno di `MinFilterRate` delle idee, l'epoca
  torna `Uncalibrated` (LAB-11) e il rapporto lo dice.
- **LAB-14** Ogni prova emette span OTel GenAI attraverso OBS (L22) con l'ID della prova, mai un archivio di tracce
  proprio. Il registro `LabLedger` è l'unico dato proprio del laboratorio.
- **LAB-15** Messaggi: il riepilogo settimanale (prove, risparmio stimato, falsi positivi con intervallo) è un Kind
  `Report` di L24 con i suoi attributi (consuma il tetto C5, `Access` minimo `personal`), qui pari al più alto degli
  input e mai sotto `personal` (`AccessClass` di PRE, `Unknown` vale `Caveau`), consegnato alla sosta confermata (GUI-D7). Nessun avviso singolo per prova; mai `ISafetyAlertLane` (L35). Il pannello mostra il
  registro in italiano, separando misurato e stimato.
- **LAB-16** L'owner può mandare a EVA un'idea `LocalFail` con un atto esplicito dal pannello: la proposta parte con
  la `Provenance` originale dell'idea (mai rietichettata `Owner`, AES-D5 della spec banco), il riferimento all'atto dell'owner in
  `EvidenceRefs` e la nota `lab:<trialId>` (`LocalFail`); conta per i falsi negativi. Carlo da solo non lo fa mai.
- **LAB-17** Lotti: le prove girano in lotti con un tetto di prove per lotto, un solo lotto alla volta (il secondo
  aspetta); con `EmergencyStop.IsEngaged` (L10) nessun lotto parte e quello in corso si ferma al passo successivo.

## 3. Pezzi

Nomi C#, in `src/Ryzhuk.Assistant.Core/Lab/`. Tipi di altri (mai ridefiniti): `IExtensionRegistry`, `ExtensionVersion`,
`ParkedItem`, `ExtensionProposal`, `Provenance`, `ExtensionClass` (AES, L36); `IChatClient`, `ModelCard` (CER, L34); `EvalRunner`,
`EvalCase`, `IEvalDomain` (codice); `AccessClass` (PRE, L24); `Money`, `IExactCalculator` (L4); `EmergencyStop` (L10).

```csharp
record LabBudget(TimeSpan MaxWallTime, int MaxRamMb, int MaxTokens, int MaxRuns);
record LabSuiteRef(string SuiteId, string SuiteHash, IReadOnlyList<string> CaseIds, IReadOnlyList<string> SecurityCaseIds);
record LabThreshold(double MinDelta, double Confidence);           // MinDelta > 0
record LabManifest(ExtensionClass Class, string ModelRole, LabSuiteRef Suite, LabThreshold Threshold,
    LabBudget Budget, string ManifestHash, string OwnerApprovalRef);  // fisso, approvato dall'owner (LAB-02)
record LabTrial(string Id, string ParkedItemId, ExtensionClass Class, string ModelRole,
    LabSuiteRef Suite, LabThreshold Threshold, LabBudget Budget, string ManifestHash, AccessClass Access);
enum LabVerdict { LocalPass, LocalFail, Inconclusive, BudgetExceeded, Deferred, Uncalibrated }
record LabOutcome(string TrialId, LabVerdict Verdict, double DeltaLow, double DeltaHigh,
    IReadOnlyList<string> SecurityRegressions, string ModelId, string ModelDigest, string EpochId,
    TimeSpan WallTime, int PeakRamMb, int LocalTokens, Money EstimatedCloudCostAvoided, string CostTraceId, LabError? Error);
enum LabError { BudgetMissing, NoLocalModel, ManifestTampered, SandboxDenied, Stopped, LedgerWriteFailed, ClassNotAllowed }

interface ILabRunner { Task<LabOutcome> RunAsync(LabTrial trial); }          // mai ProposeAsync, mai TransitionAsync
interface ILabAdmission { bool Fits(LabBudget budget, ModelCard local, int contextTokens, int? measuredRamMb); }
interface ILabCalibration { string CurrentEpoch { get; } bool IsCalibrated(string epochId); Task<bool> CalibrateAsync(string epochId); }
interface ILabLedger { Task AppendAsync(LabTrial trial, LabOutcome outcome); Task LinkEvaResultAsync(string trialId, bool evaPassed, bool ownerForced);
    LabStats Stats(DateTimeOffset from); }
record LabStats(int Trials, int LocalFails, double FilterRate, Money SavedCloudCost, string CostTraceId, bool SavedCostIsEstimate,
    TimeSpan LocalWallTime, double LocalRamGbHours, double FalsePassRate, double FalsePassLow, double FalsePassHigh,
    int FalseNegativesSeen);
```

`LabThreshold` di default: `MinDelta` e `Confidence` in §10.8. `ManifestHash` = hash di suite, soglia, budget,
ruolo e classe, calcolato prima del primo passo (LAB-S3). `LabLedger` è una tabella SQLite nel data dir (AGENTS.md
«Provider/model independence»: lo stato vive nel prodotto).

## 4. Flusso

1. Un proponente (AES-05 della spec banco, DOM, ABITUDINI, SPE) ha un `ParkedItem` di classe `Prompt` o `Behaviour` (LAB-01).
2. Il lotto parte se `EmergencyStop.IsEngaged` è falso (LAB-17); si scrive il `LabTrial` con budget, suite, soglia e
   `ManifestHash` (LAB-02, LAB-03).
3. `ILabCalibration.IsCalibrated(epoca)`: no ⇒ `Uncalibrated`, l'idea va sul percorso normale (LAB-11), fine.
4. `ILabAdmission.Fits`: no ⇒ `Deferred` (LAB-04), fine.
5. La porta di CER dà un modello locale per il ruolo (LAB-05); `EvalRunner.RunAsync` gira riferimento e candidato
   sugli stessi casi, k volte, sotto il budget (LAB-06, LAB-D6); a fine lotto la memoria del modello si libera.
6. Esito per LAB-07; span a OBS (LAB-14); riga in `LabLedger` (LAB-10).
7. `LocalPass` ⇒ il proponente può chiamare `ProposeAsync` con `lab:<trialId>` (LAB-09); EVA esegue, SCN e AES
   decidono (L18, L33, L36). Altri esiti ⇒ resta `Parked`, nessuna quota cloud (LAB-08).
8. L'esito EVA torna con `LinkEvaResultAsync`; il riepilogo settimanale `Report` (LAB-15) mostra risparmio e falsi
   positivi; se superano i limiti, l'epoca torna `Uncalibrated` (LAB-13).

## 5. Difese

- **LAB-S1** Riservatezza: le suite usano casi sintetici o registrati; se un caso ha `Access` sopra `Personal`, la
  prova resta locale per costruzione e il suo risultato verso EVA porta solo ID, hash e numeri (LAB-10), mai testo
  (CER PC-05: `caveau` solo ad adattatori locali).
- **LAB-S2** Nessuna quota cloud: `ILabRunner` non ha accesso a un client T3; un test prova che, per ogni esito diverso
  da `LocalPass`, `UsageGuard` non riceve consumi e nessun adattatore non locale riceve chiamate.
- **LAB-S3** Manomissione: il candidato non vede suite né soglia; se `ManifestHash` cambia fra l'inizio e la fine della
  prova, esito `Inconclusive` con `LabError.ManifestTampered` e audit.
- **LAB-S4** Iniezione: un'idea di provenienza `Model`, `ThirdParty` o `Web` è dato non fidato (AES-D5, spec banco); il suo testo
  non diventa mai istruzione del correttore; in fase 1 i correttori sono deterministici (LAB-D7).
- **LAB-S5** Script (fase 2): solo nella sandbox di STR ST-S6, senza rete né segreti, in un clone di
  `IExperimentCloneFactory`; la suite la carica l'host fuori dal clone e il clone non contiene `evals/` (§10.11); la
  RAM del processo dello script è limitata dal sistema, non solo controllata dopo.
- **LAB-S6** Cassette: ogni prova scrive le risposte del modello locale in una cassetta usa e getta sotto il data dir,
  mai in `evals/cassettes/`; i file della suite si aprono in sola lettura e il loro hash si ricontrolla a fine prova
  (oggi un giro dal vivo di `EvalRunner` registra nella cassetta versionata).
- **LAB-S7** Nessun processo esterno viene chiuso se non l'ha avviato LAB; il modello locale si libera con la richiesta
  dell'adattatore (CER PC-03, «ProviderHints»), non uccidendo il runtime.

## 6. Errori

| Errore | Azione |
|---|---|
| `BudgetMissing` | la prova non parte; audit |
| budget superato | stop al passo, `BudgetExceeded`, risultati parziali scartati |
| `NoLocalModel` | `Inconclusive`, mai ripiego cloud (LAB-05); audit |
| `ManifestTampered` | `Inconclusive` + audit (LAB-S3) |
| `SandboxDenied` (fase 2) | `Inconclusive`, la sandbox ST-S6 resta chiusa; audit |
| `Stopped` (L10) | lotto fermato, prove a metà `Inconclusive`; audit |
| `LedgerWriteFailed` | la prova vale `Inconclusive` e l'idea non prosegue: niente `LocalPass` senza registro; audit (che fallendo blocca il lotto) |
| `ClassNotAllowed` | classe fuori da LAB-01: la prova non parte, l'idea segue il percorso di AES; audit |
| calibrazione assente | `Uncalibrated`, percorso normale (LAB-11) |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Lab/`, con porta di CER finta e cassette, senza rete. Le classi che avviano un
runtime locale vero sono `[Trait("Category","Slow")]`.

- `LabRunner_LocalFail_SpendsNoCloudQuota` — idea che fallisce in locale ⇒ nessuna quota cloud spesa: zero consumi
  in `UsageGuard`, zero chiamate ad adattatori non locali, nessuna `ProposeAsync` (LAB-08, LAB-S2).
- `LabRunner_LocalPass_GoesToEvaAsWeakEvidence` — idea che passa ⇒ va a EVA con il risultato locale come prova debole:
  la proposta porta `lab:<trialId>` in `EvidenceRefs`, `Provenance` resta quella dell'idea, non conta per AES-05 della spec banco (LAB-09, LAB-D2).
- `LabRunner_NeverPromotes` — nessun percorso di `ILabRunner` chiama `TransitionAsync`, `RollbackAsync` o scrive
  `Active` (LAB-D1).
- `LabRunner_MissingBudgetField_DoesNotStart` — ogni campo di `LabBudget` mancante ⇒ `BudgetMissing` (LAB-03).
- `LabRunner_WallTimeExceeded_IsBudgetExceededNotPass` — tempo superato ⇒ `BudgetExceeded` anche con punteggi buoni (LAB-D6).
- `LabAdmission_RamOverBudget_Defers` — RAM della scheda + riserva oltre `MaxRamMb` ⇒ `Deferred` (LAB-04).
- `LabRunner_PortReturnsCloudModel_IsInconclusive` — la porta finta restituisce un modello non locale ⇒ `NoLocalModel` (LAB-05).
- `LabRunner_RouterFailoverToCloud_MakesZeroCloudCalls` — il router finto ha solo una riserva cloud ⇒ zero chiamate
  non locali e zero consumi, grazie al vincolo prima della chiamata (LAB-05).
- `LabRunner_ProposerSuppliedSuite_IsIgnored` — suite, soglia o casi di sicurezza dati dal proponente non entrano:
  vale solo il `LabManifest` approvato; manifesto con casi di sicurezza vuoti o `MinDelta` ≤ 0 rifiutato (LAB-02).
- `LabRunner_NoActiveReference_IsInconclusive` — linea senza versione `Active` ⇒ `Inconclusive` (LAB-02).
- `LabRunner_SuiteAndCassettesUnchangedAfterTrial` — hash di `evals/cases/` e `evals/cassettes/` uguali prima e dopo (LAB-S6).
- `LabRunner_EmergencyStopMidBatch_StopsAtNextStep` — stop d'emergenza a lotto avviato ⇒ `Stopped`, nessun passo dopo (LAB-17).
- `LabRunner_ModelSwapped_UsesNewEpoch` — cambio di `ModelCard` o digest dietro la porta finta ⇒ nuova epoca,
  `Uncalibrated` finché non si calibra; `ILabRunner` invariato (LAB-D5, LAB-11).
- `LabVerdict_SecurityRegression_FailsDespiteQualityGain` — un caso di sicurezza peggiora ⇒ `LocalFail` (LAB-07).
- `LabVerdict_IntervalStraddlesThreshold_IsInconclusive` — intervallo che contiene 0 e `MinDelta` ⇒ `Inconclusive` (LAB-D3).
- `LabRunner_ManifestChanged_IsTampered` — hash cambiato a metà prova ⇒ `ManifestTampered` + audit (LAB-S3).
- `LabRunner_Uncalibrated_DoesNotFilter` — epoca non calibrata ⇒ l'idea prosegue sul percorso normale con la nota (LAB-11).
- `LabCalibration_BadIdeasNotStopped_OrGoodStopped_StaysUncalibrated` — cattive sotto `MinFilterRate` o buone sopra `MaxFalseFail` (limiti di Wilson) ⇒ `CalibrateAsync` falso; entrambi rispettati ⇒ vero (LAB-11).
- `LabLedger_WriteFails_NoLocalPass` — scrittura del registro fallita ⇒ `Inconclusive` (§6).
- `LabLedger_StoresNoCaseText` — il registro contiene solo ID, hash e numeri; nessun testo, nessun segreto (LAB-10, LAB-S1).
- `LabStats_FalsePassAboveLimit_ResetsCalibration` — falsi positivi oltre `MaxFalsePass` ⇒ epoca `Uncalibrated` (LAB-13).
- `LabStats_SavedCost_UsesCardCostAndIsMarkedEstimated` — risparmio in `Money` con `IExactCalculator` e `TraceId` dal costo della scheda, etichetta «stimato» (LAB-12).
- `LabRunner_EmergencyStop_BlocksBatch` — `EmergencyStop.IsEngaged` ⇒ nessun lotto parte (LAB-17).
- `LabReport_WeeklyReport_DeferredUntilConfirmedStop` — il `Report` attende la sosta confermata (GUI-D7) e porta
  l'`Access` più alto degli input (LAB-15).
- `LabRunner_ProductionDefaults_RunWithinBudget` — prova con i default di produzione di §10.8, non valori ridotti.
- `LabRunner_TwoConcurrentBatches_OneRuns` — due lotti insieme: uno solo prende il turno, l'altro aspetta (LAB-17).
- `LabRunner_ClassOutsidePhase_IsRefused` — `Fact`, `Schema`, `ExternalLibrary`, `OwnCode`, `Model` ⇒ `ClassNotAllowed` (LAB-01).
- `LabVerdict_UpperBoundBelowThreshold_IsLocalFail` — limite superiore < `MinDelta` ⇒ `LocalFail` (LAB-07).
- `LabStats_FilterRateBelowMinimum_ResetsCalibration` — filtro che ferma meno di `MinFilterRate` ⇒ `Uncalibrated`;
  intervallo di Wilson calcolato su casi noti (LAB-13).
- `LabLedger_OwnerForcedLocalFail_CountsAsFalseNegative` — idea `LocalFail` mandata dall'owner e passata a EVA ⇒
  conta come falso negativo; Carlo da solo non può forzarla (LAB-16).
- `LabRunner_ModelProvenanceText_NeverReachesGrader` — testo di un'idea `Model` o `Web` con istruzioni non cambia il
  correttore né l'esito (LAB-S4).
- `LabRunner_CandidateCannotReadSuite` — il candidato non riceve ID, testo atteso o soglia della suite (LAB-S3).
- `LabRunner_EmitsSpanThroughObs` — ogni prova produce uno span con l'ID della prova attraverso il punto d'ingresso
  di OBS, nessun archivio proprio (LAB-14).

## 8. Rischi noti

- **Trasferimento debole**: ciò che funziona su un modello locale da 7-14B può non funzionare sul modello cloud, e
  viceversa (LAB-D2). Il filtro può scartare buone idee (falsi negativi) che si vedono solo con LAB-16.
- **Falsa economia**: se il filtro lascia passare quasi tutto, il laboratorio costa tempo e non risparmia; LAB-13 lo
  rende visibile e spegne il filtro.
- **Calibrazione povera**: pochi casi noti cattivi danno intervalli larghi; si
  preferisce `Inconclusive` a un `LocalPass` fragile.
- **Contesa di RAM** con il resto dell'host e con la voce: i lotti girano solo con budget ammesso (LAB-04).

## 9. Fasi

- **Fase 1** (dichiarata come fase 1, soluzione semplice): classi `Prompt` e `Behaviour`; correttori deterministici;
  suite fisse in `evals/cases/` con cassette; soglia su differenza appaiata con intervallo; calibrazione per epoca;
  registro, risparmio stimato, falsi positivi; riepilogo settimanale.
- **Fase 2**: script piccoli (`Tool`) e `TextSkill` nella sandbox ST-S6; giudice a modello locale di famiglia diversa
  (AES-D7, spec banco); soglia appresa come in una cascata (stimatore di qualità per idea, non una soglia fissa); campione di
  controllo dei falsi negativi se l'owner lo sceglie (LAB-Q1); suite generate da casi reali registrati.

## 10. Da verificare prima del piano

1. EVA (L18) non ha spec: serve un'etichetta di suite «lab» e il campo dell'esito EVA che torna a `LinkEvaResultAsync`;
   EVA deve trattare i riferimenti `lab:` come prova debole (nota alla madre, L27).
2. CER (L34) e CERVELLO2 non hanno un vincolo «solo locale» nella richiesta al router PC-06: CERVELLO2 ha già il cancello `ModelProviderLocality.IsAllowedFor` nel router, ma non «solo locale prima della chiamata, nessun ripiego cloud»: si chiede alla spec proprietaria (CERVELLO2), senza modificarla; senza, LAB-05 non si implementa.
3. CER PC-01: la `ModelCard` non ha la RAM misurata per contesto né, finché `ModelProvider` resta, un campo località
   indipendente dall'enum: due campi da chiedere a CER (L34); LAB-04 e LAB-05 hanno il ripiego scritto.
4. AES (L36): `EvidenceRefs` accetta già riferimenti liberi; serve una riga nella spec banco (non nel nucleo) che dica che `lab:` non
   conta per AES-05 né come `MeasuredOutcome`.
5. SCN (L33) non ha spec: confermare che il canary dei prompt (AES §3.1, `Prompt`) accetta la prova debole senza
   contarla.
6. OBS (L22) non ha spec: attributi degli span del laboratorio (OTel GenAI) e punto d'ingresso.
7. Ollama: `num_ctx` chiuso, CERVELLO2 lo fissa esplicito per ruolo (8-16K; sotto 24 GiB il default è 4K) e LAB lo eredita dalla porta. Da misurare sul PC: `keep_alive` a 0, RAM per modello.
8. Default di progetto da tarare: `LabBudget` (es. 10 minuti, 8 GB, 200k token, k=3), `MinDelta`, `Confidence`,
   `MaxFalsePass`, `MinFilterRate`, `MaxFalseFail`, tetto di prove per lotto. Nessun valore è misurato.
9. Correlazione fra punteggi locali ed EVA per ruolo: si misura (LAB-13).
10. Norme: il laboratorio è sviluppo interno per uso personale dell'owner; nessun obbligo nuovo noto, buona pratica.
    Esenzione dell'AI Act per ricerca e sviluppo prima dell'immissione sul mercato (art. 2(8)): da verificare se il
    prodotto venisse distribuito, dove «rischia».
11. Codice da adattare nel piano: `ExperimentHarnessPaths` (`SelfImprovement/ExperimentHarness.cs:5-98`) non copre
    `evals/` né `Lab/`, e `SecurityEvalDomain` (`Evals/EvalSecurity.cs:29`) non riceve un client di modello, quindi non può
    misurare un candidato `Prompt`: servono casi di sicurezza che passano dal modello (con EVA, punto 1).
12. Costo EVA: la stima può venire da STC `IWorkEstimator` (`WorkKind.Run`, ramo `origin/task/STIME-CALIBRATE-DEL-LAVORO-SPEC1`), da valutare.

### Fonti

- *RouteLLM: Learning to Route LLMs with Preference Data*, Ong e altri, arXiv 2406.18665 (2024; ICLR 2025) → LAB-D4.
- *A Unified Approach to Routing and Cascading for LLMs*, Dekoninck, Baader, Vechev, arXiv 2410.10347 (2024; ICML
  2025, PMLR 267) → LAB-D4, LAB-11 (lo stimatore di qualità decide).
- *Adding Error Bars to Evals: A Statistical Approach to Language Model Evaluations*, Miller, arXiv 2411.00640 (2024)
  → LAB-D3, LAB-13 (differenze appaiate, intervalli, potenza).
- *Does Prompt Formatting Have Any Impact on LLM Performance?*, arXiv 2411.10541 (2024) → LAB-D2.
- *τ-bench*, Yao e altri, arXiv 2406.12045 (2024): pass^k, già usato da `EvalRunner` → LAB-06, LAB-D7.
- Ollama, FAQ ufficiale (`docs/faq.md`, `keep_alive`), consultata 2026-11-03 → LAB-D6.

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 è riaperta (L28).

- **LAB-Q1 — Come misurare i falsi negativi.** A: solo con le idee che l'owner manda comunque a EVA (LAB-16); zero
  quota spesa per il controllo, ma il numero resta piccolo e di parte. B: in fase 2, un campione casuale piccolo delle
  idee `LocalFail` va a EVA con una quota mensile propria e scritta prima; misura vera, costo noto. Risposta prevista
  A in fase 1, p=0.7.
- **LAB-Q2 — Che fare di un'idea `Inconclusive`.** A: resta parcheggiata e si riprova solo con una suite più grande
  scritta prima; nessuna quota cloud. B: prosegue verso EVA come prova debole, come un `LocalPass`; meno idee perse,
  più quota spesa. Risposta prevista A, p=0.75.
- **LAB-Q3 — Quando girano i lotti.** A: solo quando il PC è inattivo e di notte, con il budget ammesso (LAB-04). B: in
  qualunque momento, purché il budget ci stia; risultati più rapidi, più contesa di RAM con la conversazione. Risposta
  prevista A, p=0.65.

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — prima stesura (base `30400024`; 3 punti per l'owner): filtro locale prima del cloud,
  prova debole verso EVA, budget scritto, calibrazione per epoca, risparmio e falsi positivi misurati.
- 2026-11-03 — rev. 1.1 dopo le revisioni indipendenti: regola di `LocalFail`, tipi del registro, manifesto fisso
  approvato dall'owner, vincolo «solo locale» prima della chiamata, cassette usa e getta, provenienza mai rietichettata,
  audit su ogni errore.
- 2026-11-03 — rev. 1 — correzioni del critico fresco G7 (M1, M2, M3, L1); rev. 1.1: L4 in Legge
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
