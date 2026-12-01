# Abitudini e memoria procedurale di Carlo — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud ABITUDINI-SPEC1) |

La mappa (`2026-11-02-mappa-capacita-umane-design.md` §3.2 righe 5 e 45, §3.3 riga ABITUDINI-SPEC1) chiede questa
spec: una sequenza riuscita *n* volte con lo stesso controllo d'accettazione, o dimostrata dall'owner, diventa una
**procedura versionata**, eseguita senza ri-pianificare, ritirata se fallisce. Vincoli comuni:
`docs/research/briefs/UMANO-comune.md`. Le sorelle sono progetto, non prova di implementazione; codice sulla base `c6a1d4aa`.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (`scripts/ref.ps1`):

| Simbolo | Dove | Uso in questa spec |
|---|---|---|
| `CompletionVerifier` | `src/Ryzhuk.Assistant.Core/Evals/CompletionVerifier.cs:11-95` (`Verify` a riga 30, tipi a righe 18-21) | il verdetto «riuscita»: solo con un controllo verde |
| `ExecutionService.RecordVerdict` | `src/Ryzhuk.Assistant.Core/Executors/ExecutionService.cs:381` (prova `ExecutionCompleted` a riga 400) | unica prova prodotta oggi: l'owner accetta un'esecuzione completata con artefatto (HD11) |
| `MissionRunner` | `src/Ryzhuk.Assistant.Core/Missions/MissionRunner.cs:17-1469` | esegue i passi come quelli di una missione |
| `MissionStore` / `MissionStepRecord` | `src/Ryzhuk.Assistant.Core/Missions/MissionStore.cs:101-481` / `:77-89` | traccia dei passi (`Kind`, `DetailJson`, `At`), senza tipo d'azione né struttura dei parametri: la firma la scrive il `RunSignatureRecorder` (HR-1) |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | registro immutabile: compilazione, attivazione, ritiro |
| `GoalService` | `src/Ryzhuk.Assistant.Core/Goals/GoalService.cs:6-505` | obiettivi a cui una procedura si aggancia |
| `AutonomyLevels` | `src/Ryzhuk.Assistant.Core/Autonomy/AutonomyLevels.cs:8-41` | modo globale, letto e mai alzato da una procedura |
| `PolicyEngine` | `src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:5-325` | negazioni dure: valgono anche dentro un'abitudine |
| `PreferenceLearner` | `src/Ryzhuk.Assistant.Core/Memory/PreferenceLearner.cs:5-105` | correzioni dell'owner che fanno da segnale di fallimento |

**Non trovati** da `ref.ps1`: `Procedure`, `ProcedureLibrary`, `SkillLibrary`, `Routine`, `MissionStep`; tutti i tipi
di §3 sono nuovi. `IOwnerClock` è progetto di RICORRENZE. `TestsPassed` e `OwnerConfirmed` non hanno produttori in `src`
(Grep); `MissionCompleted` nasce in `DependencyInjection.cs:457` (`MissionEvidenceFrom`).

**Confini** (`docs/research/briefs/UMANO-confini.md`, vincolanti): **C1** errori e ritiri
nel registro CASA; **C11** caveau per compartimenti; **C13** date da `IOwnerClock`;
**C14/C23** Sonno solo locale, scrive in P11 solo `mem_proposals`; **C15** cartella dei test (§7); **C16** ingressi di fase 1 (§9.1); **C18** nessuna cancellazione;
**C20** messaggi all'owner solo via PRESENZA; **C22** «Imparare dalla dimostrazione» (§3.4); **C25** nessun
«chiede sempre».

**Spec sorelle: cosa si cita e non si riscrive.**

| Sorella (file) | Sezione | Cosa copre già | Cosa aggiunge questa spec |
|---|---|---|---|
| OBI (`2026-11-02-obiettivi-autonomia-design.md`) | D7, §3 punto 6 `RoutineMiner` + `RoutineRegistry`, OBIETTIVI FR-8 | **quando** si fa una cosa: routine dichiarate e scoperte, missioni ricorrenti | **come** si fa: la sequenza compilata; una routine può lanciare una procedura |
| OBI | D2, §3 punto 2 `PlanCompiler` + `PlanValidator` | traguardi con controllo eseguibile; `PlanVersion` immutabile | un traguardo che corrisponde a una procedura attiva salta il modello |
| OBI | D3 `DurablePlanRunner`, D5 livello del passo, D11 ricertificazione, D12 mai cancellare | esecuzione durevole, livello = minimo di quattro termini, archiviazione con motivo | si riusano tali e quali |
| ID (`2026-10-31-identita-design.md`) | §5.7 Growth loop | lezioni e procedure **testuali**, ognuna con un caso d'eval | la forma **eseguibile** e la soglia *n* |
| P11 (`2026-10-31-memoria-design.md`) | §4.2 tassonomia: forma `procedure` «(always owner-approved)» | il record di memoria semantica che descrive una procedura | il compilato vive nella libreria; P11 tiene la descrizione (HD6) |
| EPI (`2026-11-02-episodi-design.md`) | ED8, ED9 | episodi con esito da dati strutturati; la lezione va in P11 | gli episodi riusciti sono prove citate dalla procedura |
| STR (`2026-11-02-strumenti-azioni-design.md`) | S3, S9, S13, ST-S3, ST-S4 | livelli per tipo d'azione, classi S9, nessun sì fisso, contenuto esterno che non comanda, ledger non scritto da Carlo | nessun livello nuovo |
| MEN (`2026-11-01-mente-carlo-design.md`) | DM1 | prima persona solo con una misura | «l'ho già fatto 4 volte» si dice solo con il conteggio |
| MAPPA | §3.3, §5.1, §5.2 | perimetro, analoghi funzionali, bias umani da non adottare | il confine onesto per le abitudini (§8 qui) |

**Conflitto P11/ID.** P11 §4.2 e ID §5.7 dicono «sempre l'owner»; C25 (owner, 2026-11-02): nessuna zona «chiede
sempre». Fase 1: attiva l'owner finché la fiducia non sale; come sale è HP1 (§11).

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| HD1 | **Procedura = dati, non codice.** Passi tipizzati (tipo d'azione STR, parametri con segnaposti), precondizioni, controllo d'accettazione eseguibile. Mai codice generato: ogni passo passa dai canali esistenti (missioni, broker, policy). | ASI (2025): solo la verifica per riesecuzione, non il codice generato. ID §5.7. | 0,85 |
| HD2 | **Compilazione da successi ripetuti, senza AI.** Un miner deterministico raggruppa esecuzioni riuscite con firma e controllo uguali; alla soglia *n* propone (§3.1). Il modello nomina e spiega soltanto (OBI D7). | AWM (2024); Soar chunking (Laird 2012). | 0,85 |
| HD3 | **Generalizzazione per anti-unificazione.** Parametri uguali in tutte le *n* esecuzioni restano costanti; i diversi diventano segnaposti legati in codice ai campi dell'obiettivo; un segnaposto non legabile rende la sequenza non compilabile. | Soar (variabilizzazione); ASI (2025). | 0,80 |
| HD4 | **Esecuzione senza ri-pianificare.** Un traguardo che corrisponde a una procedura attiva (stesso controllo, precondizioni vere) produce una `PlanVersion` in codice, con **zero chiamate** alla porta del cervello. Validatore, `AutonomyGate` e policy restano. | *Voyager* (2023); AWM (2024). | 0,85 |
| HD5 | **Ritiro al primo fallimento.** Un controllo d'accettazione rosso, o un passo fallito per causa propria, ritira la versione subito. Per tornare serve una versione nuova con *n* successi nuovi. | *Skill Set Optimization* (2024), qui a un fallimento. | 0,80 |
| HD6 | **Un solo deposito per forma.** Il compilato vive nella `ProcedureLibrary` (SQLite, accanto al registro OBI D3); P11 tiene solo il record `procedure` leggibile con arco `derived_from`. | brief comune vincolo 5; P11 §4.2; EPI ED9 | 0,75 |
| HD7 | **Versioni immutabili, mai cancellate.** Cambiare un passo, un parametro costante o il controllo crea una versione nuova; le vecchie restano archiviate con il motivo. | OBI D12; P11 «never deleted» | 0,95 |
| HD8 | **Un'abitudine non alza l'autonomia.** Il livello di ogni passo resta il minimo di OBI D5. La procedura toglie solo la pianificazione, mai un controllo. | STR S3, ST-S4; OBI D5 | 0,95 |
| HD9 | **Ricertificazione al cambio d'ambiente.** Cambio di strumento, di versione di uno strumento o di modello sospende le procedure che lo usano; il primo giro dopo è in ombra (§4). | OBI D11; ASI (2025) | 0,80 |
| HD10 | **Prove pulite.** Un'esecuzione conta solo se nessun passo o valore viene da contenuto non fidato (ST-S3) e senza correzioni o annullamenti dell'owner. `Tainted` lo calcola il codice nel recorder; **provenienza sconosciuta = non fidata**. Ogni parametro conserva la provenienza e a ogni esecuzione si riapplica la politica degli argomenti ST-S3. | STR ST-S3; `PreferenceLearner` | 0,90 |
| HD11 | **Solo verdetti di codice o dell'owner.** Prove ammesse: `ExecutionCompleted` (`ExecutionService.cs:400`), `OwnerConfirmed` e il nuovo `OwnerDemonstrated` (§3.4), scritti dal pannello con il clic firmato dell'owner; `TestsPassed` quando avrà un produttore. `MissionCompleted` è escluso: nasce anche dal «APPROVE» di un revisore modello. | STR ST-S4; revisione di sicurezza | 0,90 |
| HD12 | **Imparare dalla dimostrazione.** L'owner mostra i passi nel pannello; nasce una versione `Proposed` con prova `OwnerDemonstrated` (§3.4). | mappa riga 45; C22; AWM (2024) | 0,75 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| HR-1 | Ogni esecuzione di un piano o di una missione registra la **firma** (§3.1) e l'id del controllo d'accettazione. |
| HR-2 | Il miner compila solo con *n* esecuzioni riuscite, distinte, con firma e controllo identici, qualunque `EvidenceKind` di HD11, nella finestra, senza fallimenti in mezzo (§3.1). |
| HR-3 | Ogni procedura cita le esecuzioni che la provano (id missione o piano, data, verdetto di `CompletionVerifier.Verify`). |
| HR-4 | Una procedura attiva si esegue senza chiamare il modello per pianificare; la `PlanVersion` nasce in codice e porta `Origin = procedure`. |
| HR-5 | Ogni passo passa da `PlanValidator`, `AutonomyGate` (OBI §3) e `PolicyEngine`; l'arresto d'emergenza vince. |
| HR-6 | Al primo fallimento la versione passa a `Retired` in modo atomico, con motivo e riga in `AuditLedger`; il giro in corso si ferma o torna al pianificatore (§4). |
| HR-7 | Nessuna procedura si cancella; versioni e prove restano consultabili (HD7). «Dimentica» = lapide sulla versione nella libreria: esce da `Match` e dal pannello, l'archivio resta (C18). |
| HR-8 | Il modello e Carlo non attivano, promuovono o ritirano a mano una procedura: lo fa il codice (ritiro) o il percorso deciso in HP1 (attivazione). |
| HR-9 | Nessun segreto nella procedura: i parametri passano dalla redazione esistente (`StoredSecretRedaction`), le credenziali solo per riferimento al caveau. |
| HR-10 | Il pannello mostra per procedura: nome, versione, *n* prove, successi e fallimenti, chiamate risparmiate, stato. La scheda d'attivazione mostra, costruiti in codice e resi come testo, passi, costanti con provenienza, segnaposti, classe S9 e prove; nome e spiegazione del modello marcati «testo del modello». |
| HR-11 | Carlo parla delle sue abitudini in prima persona solo con il conteggio dietro (MEN DM1). |
| HR-12 | Attivare una procedura **non** è approvare i suoi passi: un passo che oggi chiede un'approvazione o apre una finestra d'annullamento (S14) la chiede e la apre anche dentro la procedura. |
| HR-13 | Senza `AutonomyGate` (OBI §3, oggi assente dal codice) nessuna procedura si esegue: si compila e si propone soltanto. |
| HR-14 | In fase 1 il miner compila da prove `ExecutionCompleted` reali e da `OwnerConfirmed`/`OwnerDemonstrated` (HD11); senza produttore un tipo di prova è non applicabile, mai un successo (§9.1). |
| HR-15 | Giorni, finestra di 90 giorni e «2 giorni diversi» vengono da `IOwnerClock` (C13), mai da `DateTime.Now`. |
| HR-16 | Ritiro e sospensione scrivono in `AuditLedger`, che il registro CASA proietta (§1.3, sorgente `assistente`); un ritiro per fallimento è un candidato del registro errori CASA (§2.3). Nessun registro proprio (C1). |
| HR-17 | Proposte, avvisi e domande all'owner sono `CheckInCandidate` di PRESENZA (Kind `FollowUp`; C20) con `Access` = livello più alto dei suoi input (C19); nessun invio diretto. Gli avvisi P1 restano di CANALI/OBIETTIVI (C20). |

## 3. Pezzi

### 3.1 Definizioni: firma, soglia *n*, versione, controllo d'accettazione

- **Controllo d'accettazione.** Il controllo eseguibile di un traguardo (OBI D2), con `AcceptanceCheckId` stabile
  (tipo del controllo + parametri canonici, senza il tipo di prova); verdetto di `CompletionVerifier.Verify` con le sole
  prove di HD11 (`EvidenceKind`, in `RunEvidence`). «Riuscita» = verde; verdetto mancante o illeggibile = fallimento.
- **Firma.** Hash SHA-256 della forma canonica della sequenza: per ogni passo il tipo d'azione, la classe S9 e la
  struttura dei parametri (nomi e tipi, non i valori), più l'`AcceptanceCheckId`. L'`EvidenceKind` non entra: una
  dimostrazione e i giri `ExecutionCompleted` con passi e controllo uguali hanno la stessa firma.
- **Soglia *n*.** Default di fase 1: **n = 3** per passi reversibili, **4** se c'è un passo compensabile, **5** se c'è
  un passo irreversibile (S9). Condizioni insieme: *n* esecuzioni riuscite e distinte (run dell'executor, in
  almeno 2 giorni `IOwnerClock` diversi), stessa firma e controllo, nessun fallimento con la stessa firma in mezzo,
  finestra di 90 giorni, prove pulite (HD10). Valori dichiarati, da misurare (§10, HP2).
- **Versione.** `ProcedureVersion` immutabile: numero crescente per procedura, hash del contenuto, firma, passi,
  segnaposti, controllo, prove, stato. Una versione nuova nasce da una compilazione nuova o da una modifica dell'owner.

### 3.2 Tipi (nomi in inglese, solo progetto)

```csharp
public enum ProcedureState { Proposed, Active, Shadow, Suspended, Retired }
public sealed record AcceptanceCheckId(string CheckType, string CanonicalArgs); // il controllo del traguardo (OBI D2), mai il tipo di prova
public enum EvidenceKind { ExecutionCompleted, OwnerConfirmed, OwnerDemonstrated, TestsPassed } // HD11, fuori dalla firma
public enum RetireResult { Retired, AlreadyRetired, WriteFailed }               // WriteFailed: libreria spenta (fail-closed), allarme
public sealed record ProcedureStep(int Index, string ActionType, string StepClass,   // StepClass: reversible|compensable|irreversible
    IReadOnlyDictionary<string, ParamTemplate> Params, string? CompensationActionType);
public sealed record ParamTemplate(string Name, string Type, string? Constant, string? SlotFromGoalField, string Provenance); // uno dei due; Provenance da ST-S3
public sealed record RunEvidence(string RunId, DateOnly Day /* IOwnerClock */, string Signature, AcceptanceCheckId Check,
    EvidenceKind Evidence, bool Passed, bool Tainted, bool OwnerCorrected);
public sealed record ProcedureVersion(string ProcedureId, int Version, string ContentHash, string Signature,
    IReadOnlyList<ProcedureStep> Steps, AcceptanceCheckId Check, IReadOnlyList<string> Preconditions,
    IReadOnlyList<RunEvidence> Evidence, ProcedureState State, string? RetiredReason);
public interface IProcedureMiner     { IReadOnlyList<ProcedureVersion> Propose(IReadOnlyList<RunEvidence> runs, ThresholdPolicy policy); }
public interface IProcedureLibrary   { ProcedureVersion? Match(GoalMilestone milestone); RetireResult TryRetire(string procedureId, int version, string reason); }
public interface IProcedurePlanner   { PlanVersion Instantiate(ProcedureVersion procedure, GoalMilestone milestone); } // senza modello
public sealed record ThresholdPolicy(int Reversible = 3, int Compensable = 4, int Irreversible = 5, int WindowDays = 90, int MinDistinctDays = 2);
```

`GoalMilestone` e `PlanVersion` sono i tipi di OBI §3 (non ancora nel codice). `TryRetire` è un compare-and-set sullo
stato `Active`/`Shadow` → `Retired`: due giri concorrenti non ritirano due volte e non riattivano. Con `WriteFailed` la
libreria smette di dare corrispondenze e si riaccende solo quando il ritiro in sospeso, ritentato, dà `Retired` o
`AlreadyRetired`. Il ritiro in sospeso è persistito: dopo un riavvio la libreria resta spenta finché non è scritto.

### 3.3 Componenti

1. **`RunSignatureRecorder`**: a fine giro scrive firma, controllo e verdetto accanto al registro a eventi di OBI D3
   (e, per le missioni di oggi, accanto a `MissionStepRecord`). Solo codice.
2. **`ProcedureMiner`**: gira nel Sonno (P11 §4.5) o a richiesta; raggruppa per firma, applica `ThresholdPolicy`,
   anti-unifica i parametri (HD3), produce `Proposed`. Niente modello.
3. **`ProcedureNamer`**: nel Sonno solo un modello locale (C14/C23); se manca, il nome provvisorio è in codice
   (tipi d'azione + data `IOwnerClock`) e la spiegazione si chiede di giorno. Testo non fidato, mai nei passi.
4. **`ProcedureLibrary`**: tabella SQLite delle versioni, con transizioni di stato solo in codice; scrive in
   `AuditLedger` ogni transizione (proiettata nel registro CASA, HR-16); tiene l'arco verso il record P11 `procedure`.
5. **`ProcedurePlanner`**: lega i segnaposti ai campi dell'obiettivo; se un legame manca o ha tipo sbagliato rifiuta
   e il traguardo va al `PlanCompiler` normale.
6. **`ProcedureOutcomeWatcher`**: legge il verdetto a fine giro; rosso → `TryRetire`.

### 3.4 Imparare dalla dimostrazione

Mappa riga 45 (apprendimento sociale), assegnata da C22. L'owner apre «Mostra come si fa» nel pannello e sceglie i
passi da un modulo strutturato: tipi d'azione del catalogo STR, parametri, controllo d'accettazione. Mai testo
trascritto dal modello da chat o voce. Il clic firmato scrive la prova `OwnerDemonstrated` (HD11), che vale una
delle *n* (HR-2); con HP4 = B la versione 1 nasce attiva subito. Il ritiro al primo fallimento vale uguale. **Fase 1 semplice dichiarata**: un passo scelto a mano (§9); da registrazione in fase 4.

## 4. Flusso

1. **Raccolta.** Ogni giro finisce con un verdetto; `RunSignatureRecorder` scrive firma e verdetto.
2. **Compilazione.** Nel Sonno il miner trova un gruppo che passa la soglia; nasce una `ProcedureVersion` `Proposed`
   con le prove; il namer la nomina; il record `procedure` va come proposta in `mem_proposals` (P11 §4.5).
3. **Attivazione.** La proposta arriva come candidato PRESENZA (HR-17); fase 1: l'owner la attiva dal pannello. Con
   HP1 = B: `procedure.activate` nell'`AutonomyLedger`, da «chiede» e su con la fiducia (STR S3, S13).
4. **Corrispondenza.** Il `PlanCompiler` (OBI §3) chiede prima a `IProcedureLibrary.Match`: stesso
   `AcceptanceCheckId`, precondizioni vere in codice, nessuna sospensione.
5. **Esecuzione.** `ProcedurePlanner.Instantiate` dà la `PlanVersion`; il `DurablePlanRunner` la esegue (HR-5).
6. **Esito.** Verde: la prova si aggiunge ai contatori, la versione resta. Rosso: `TryRetire` con motivo; se i passi
   fatti sono reversibili o compensati, il giro torna al `PlanCompiler` normale; se c'è stato un passo irreversibile,
   il giro si ferma e l'avviso P1 è di CANALI/OBIETTIVI (OBIETTIVI D10, C20), non di PRESENZA.
7. **Ombra (fase 2).** Dopo una sospensione (HD9) il giro usa il pianificatore normale e la procedura è solo
   confrontata; se coincide, verde e pulito (HD10), torna proponibile (HP1).

## 5. Difese

- **Nessun controllo saltato.** Si toglie solo la chiamata per pianificare (HD8); policy, approvazioni, finestra S14
  e arresto restano identici, un test per ognuno.
- **Il contenuto esterno non comanda.** Esecuzioni con passi decisi da email, pagine o risposte di strumenti non
  contano (HD10, ST-S3): un terzo non «allena» un'abitudine ripetendo un'esca.
- **La fiducia non si prende.** Carlo e i modelli non scrivono stati della libreria né contatori (ST-S4, HR-8).
- **Niente codice generato** (HD1): un tipo d'azione sconosciuto invalida la versione.
- **Segreti.** Parametri redatti prima del salvataggio; un valore che somiglia a una credenziale, o un segnaposto
  della redazione (`[REDACTION_INCOMPLETE]` e simili), rende la versione non compilabile (HR-9).
- **Valori ripuliti.** Una costante non fidata resta tale: porta la provenienza, la politica si riapplica (HD10).
- **Avvelenamento lento.** Ritiro al primo fallimento e finestra di 90 giorni limitano il danno; l'owner può
  contestare una prova citata (versione nuova senza).
- **Dati sensibili.** Valori nel caveau per compartimento (C11, «Credenziali» e i tre di §10); nella libreria solo
  riferimento e compartimento.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Verdetto mancante o illeggibile | fallimento (fail-closed); ritiro; riga d'audit |
| Segnaposto non legabile | nessuna procedura usata; il traguardo va al `PlanCompiler` |
| Due procedure corrispondono | quella con più prove; a parità nessuna |
| Audit fallito durante il ritiro | il ritiro resta valido (lo stato è il dato), giro fermo, allarme |
| Scrittura del ritiro fallita (`WriteFailed`) | libreria spenta, si pianifica sempre col modello, allarme |
| Arresto o annullamento dell'owner a metà | non è una prova; `Suspended`, la riattiva l'owner |
| Annullamento dell'owner nella finestra S14 dopo un verde | conta come correzione dell'owner: ritiro |
| Strumento o modello cambiato (HD9) | `Suspended`; fase 1 riattiva l'owner, fase 2 ombra |
| Correzione dell'owner su un verde | fallimento: ritiro, motivo «corretto dall'owner» |
| Libreria illeggibile all'avvio | nessuna procedura usata; si pianifica sempre col modello; allarme |

## 7. Test

Classi in `tests/Ryzhuk.Assistant.Tests/Procedures/` (C15), orologio finto dietro `IOwnerClock`; processo o git reale in `Category=Slow`.

- `ProcedureMiner`: `Compiles_AfterNSuccessesWithSameSignatureAndCheck` (default 3/4/5); `DoesNotCompile_AtNMinusOne`;
  `DoesNotMerge_SameStepsDifferentAcceptanceCheck`; `DoesNotCompile_WhenFailureBetweenSuccesses`;
  `DoesNotCount_TaintedOrOwnerCorrectedRuns`; `DoesNotCompile_AllRunsOnSameOwnerClockDay`;
  `Antiunification_ConstantsStay_DifferencesBecomeSlots`; `Rejects_SecretLikeParameterValues`,
  `Rejects_RedactionPlaceholders` (input strano: non-ASCII, CRLF, NUL, lunghissimi);
  `ModelReviewApprove_IsNotProcedureEvidence` e `MissionCompleted_IsNotProcedureEvidence` (HD11);
  `Recorder_UnknownProvenance_IsTainted`, `Recorder_ExternalValue_KeepsProvenanceInConstant` (sul recorder vero).
- Fase 1 (C16, esito On): **`Procedure_CompiledFromRealExecutionCompletedRuns`**: 3 esecuzioni accettate dal percorso
  vero `ExecutionService.RecordVerdict` in 2 giorni `IOwnerClock` danno una versione `Proposed` che cita le 3 prove
  (HR-3); `NoProducer_TestsPassed_IsNotApplicable_NeverSuccess` (HR-14); `OwnerDemonstrated_CountsAsOneOfN_Proposed`
  (1 dimostrazione + 2 giri `ExecutionCompleted`, stessa firma); `Signature_IgnoresEvidenceKind`; `Phase1_MultiStepRun_NotCompiled`.
- Sonno e memoria: `Namer_InSleep_UsesLocalModelOnly_OrCodeName` (C23); `ProcedureRecord_GoesToMemProposals_NeverMemRecords`.
- Esecuzione: **`Procedure_ExecutedWithoutReplanning`** (il fake della porta del cervello registra **0** chiamate di
  pianificazione, `Origin = procedure`); `Procedure_StepsStillPassAutonomyGateAndPolicy`; `Procedure_EmergencyStopWins`;
  `Procedure_ApprovalStep_StillAwaits`, `Procedure_UndoWindowStillOpens` (HR-12); `Procedure_TaintedConstant_ReappliesArgumentPolicy`;
  `NoAutonomyGate_ProcedureNeverExecutes` (HR-13); `UnbindableSlot_FallsBackToPlanCompiler`.
- Ritiro: **`Procedure_RetiredAtFirstFailure`** (dopo **un** rosso: `Retired`, motivo, riga d'audit, il giro seguente
  pianifica); `MissingVerdict_CountsAsFailure`; `RetiredVersion_IsArchivedNeverDeleted`; `Forget_IsTombstone_ArchiveIntact` (C18);
  `Recompile_RequiresNNewSuccesses`; `TwoConcurrentRuns_FirstFailureRetiresOnce_SecondStopsBeforeNextStep`;
  `EmergencyStopOrOwnerCancel_IsNotAFailure_ButSuspends`; `OwnerUndoAfterGreen_RetiresProcedure`;
  `RetireWithFailingAuditWrite_StaysRetiredAndStopsRun`; `RetireWriteFailed_DisablesLibrary`,
  `RetireWriteFailed_ReenablesOnlyAfterPendingRetireWritten`; `Retire_AuditRowProjectedToCasaRegistry` (HR-16);
  `Procedure_UntrustedGoalFieldSlot_ReappliesArgumentPolicy`; `ActivationCard_ShowsCodeSteps_ModelTextMarked`.
- Difese: `Model_CannotActivateOrPromote`; `StoredProcedure_ContainsNoSecrets`; `UnknownActionType_InvalidatesVersion`;
  `ToolChange_SuspendsProcedure`, `ModelChange_SuspendsProcedure` (HD9, fase 1); `SuspendedProcedure_ShadowRunBeforeReactivation`
  (fase 2); `FirstPersonHabitClaim_CarriesCount` (HR-11); `OwnerMessages_AreOnlyPresenzaCandidates` (HR-17).

## 8. Rischi noti

- **Confine onesto.** L'abitudine umana è **insensibile all'esito**; quella di Carlo, analogo solo funzionale,
  va all'opposto: zero chiamate per pianificare, ogni giro controllato, un
  fallimento la ritira. Carlo dice «l'ho fatto 4 volte con il controllo verde» (MEN DM1; MAPPA §5.1-§5.2).
- **Rigidità.** Troppo specifica non corrisponde mai, troppo generica sbaglia: si misura per tarare *n* (§10).
- **Ritiro troppo severo.** Una causa esterna (rete, sito giù) ritira una procedura buona: voluto in
  fase 1 (costa *n* giri col modello); con troppi ritiri spuri, HP3.
- **Falsa sicurezza.** Tre successi non provano la correttezza fuori dai casi visti; per questo le precondizioni sono
  codice e il controllo gira sempre.
- **Sovrapposizione con le routine.** OBI cerca il *quando*, qui il *come*: stessa lettura, stato separato.

## 9. Fasi

- **Fase 1 (dichiarata, non il meglio).** Recorder, miner a soglie fisse, libreria, dimostrazione (§3.4), attivazione
  dell'owner finché la fiducia non sale (HP1), esecuzione senza ri-pianificare, ritiro al primo fallimento, sospensione
  al cambio di strumento o modello, pannello. **Procedure di un solo passo**: `ExecutionResult`
  (`ExecutorModels.cs:332-342`) ha id, stato e costo, non passi né parametri, e le missioni sono escluse (HD11); il
  recorder prende tipo d'azione (`ExecutorId`, capacità) e struttura dei campi del `TaskPackage` alla sottomissione
  (`ExecutionService.RunAsync`, `:117`). Più passi dalla fase 2, dal registro OBI D3.
- **Fase 2.** Ombra prima della riattivazione (HD9); soglia per classe misurata; attivazione nell'`AutonomyLedger` se HP1 = B;
  procedure dettate dall'owner se HP4 = B.
- **Fase 3.** Composizione: una procedura che usa altre procedure come passi (gerarchia alla Voyager), con firma
  ricorsiva e ritiro che risale.
- **Fase 4 (ricerca).** Corrispondenza per somiglianza; trasferimento tra domini; dimostrazione da registrazione (§3.4).

### 9.1 Ingressi di fase 1 (C16)

| Ingresso | In fase 1 | Effetto |
|---|---|---|
| `TestsPassed` | non applicabile: nessun produttore | non conta, mai successo |
| `MissionCompleted` | escluso (HD11) | non è prova |
| OBI §3 (`PlanCompiler`, `AutonomyGate`, registro D3) | non applicabile: assente | si compila e si propone, non si esegue (HR-13); il recorder scrive accanto a `ExecutionStore`/`MissionStepRecord` |
| `ExecutionCompleted`, `OwnerConfirmed`, `OwnerDemonstrated`, policy, arresto | applicabili | Unknown ⇒ fallimento (fail-closed) |

Esito On: `Procedure_CompiledFromRealExecutionCompletedRuns` (§7).

## 10. Cose da verificare prima del piano

- Che OBI §3 (`PlanCompiler`, `DurablePlanRunner`, `PlanVersion`, `AutonomyGate`) sia implementato: senza, la fase 1
  compila e propone ma non esegue (HR-13). In `MissionRunner` oggi l'approvazione nasce da `RequiresApproval` sulle
  chiamate di strumento del modello: un percorso senza modello non la erediterebbe.
- Misurare in sola lettura su 30 giorni di `MissionStore`, `ExecutionStore` e `AuditLedger` le firme ripetute, per
  tarare 3/4/5 e i 90 giorni.
- Se la firma dei giri passati si ricava da `MissionStepRecord.DetailJson` o contano solo i giri nuovi.
- Fase 1 a un passo (§9): che il recorder alla sottomissione veda `ExecutorId` e `TaskPackage` dei giri poi accettati
  da `RecordVerdict` (`ExecutionService.cs:381`).
- Dove sta la libreria: stesso file SQLite del registro a eventi OBI D3 o file proprio (HD6, p 0,75).
- Se la firma canonica regge ai cambi di nome dei tipi d'azione nel catalogo di CON/STR.
- Aggiungere `OwnerDemonstrated` a `ProductionKinds` (`CompletionVerifier.cs:27-28`) e i produttori pannello di
  `OwnerConfirmed`/`OwnerDemonstrated`, firmati.
- Kind PRESENZA delle proposte di procedura (qui `FollowUp`): da concordare con PRESENZA.
- VER §8.1 (`2026-11-01-verifica-owner-design.md:155`) da estendere con i compartimenti «Salute e benessere»,
  «Persone e date» e «Documenti» (C11).

## 11. Punti aperti per l'owner

| Id | Domanda | Opzione A | Opzione B | Risposta prevista | p |
|---|---|---|---|---|---|
| HP1 | Chi attiva una procedura compilata? | **A: l'owner finché la fiducia non sale** (FIDUCIA, C25), un interruttore unico (oggi P11 §4.2, ID §5.7). | **B: un tipo d'azione per classe** (`procedure.activate.reversible` / `.compensable` / `.irreversible`) nell'`AutonomyLedger`: da «chiede» fino a «fa e basta» (OBIETTIVI FR-8, STR S13); P11 e ID con nota datata. | B | 0,80 |
| HP2 | Quante esecuzioni riuscite servono? | **A: n = 3 per tutto.** | **B: n per classe del passo più rischioso**: 3/4/5, poi tarato (§10). | B | 0,75 |
| HP3 | Cosa conta come fallimento? | **A: qualunque controllo rosso**, anche per cause esterne. | **B: come A, ma** un ritiro spurio documentato in codice riparte in ombra invece che da zero prove. | A in fase 1, B solo se la misura mostra ritiri spuri | 0,70 |
| HP4 | L'owner può dettare una procedura? | **A: no**, solo procedure imparate da successi ripetuti. | **B: sì**, dal modulo di §3.4: la versione 1 nasce attiva senza le *n* prove (eccezione dichiarata a HR-2), stesso ritiro al primo fallimento. | B | 0,80 |

## 12. Approvazione

(vuota: la compila l'owner)

## Fonti

| Fonte | Anno | Decisione legata |
|---|---|---|
| *Voyager* (Wang e altri, arXiv 2305.16291) | 2023 | HD4; fase 3 |
| *CoALA* (Sumers e altri, arXiv 2309.02427) | 2023 | memoria procedurale come modulo (MAPPA MD2) |
| *Skill Set Optimization* (Nottingham e altri, ICML, arXiv 2402.03244) | 2024 | HD5 |
| *Agent Workflow Memory* (Wang, Mao, Fried, Neubig, arXiv 2409.07429, ICML 2025) | 2024 | HD2 |
| *Inducing Programmatic Skills for Agentic Tasks* (Wang, Gandhi, Neubig, Fried, arXiv 2504.06821, COLM 2025) | 2025 | HD1, HD3, HD9 |
| Laird, *The Soar Cognitive Architecture* (chunking) | 2012, fondo classico | HD2, HD3 |

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (run cloud ABITUDINI-SPEC1) | Prima stesura dal perimetro della mappa (§3.3); decisioni HD1-HD10, punti aperti HP1-HP4; conflitto P11/ID sull'attivazione lasciato all'owner (HP1). Stato: proposed. |
| 2026-11-02 | Carlo (run cloud ABITUDINI-SPEC1) | Dopo le revisioni: HD11 solo verdetti di codice, provenienza dei valori (HD10), HR-12 attivazione ≠ approvazione, HR-13 niente esecuzione senza `AutonomyGate`, `RetireResult`, arresto → `Suspended`, fasi dell'ombra. |
| 2026-11-02 rev. 2 | Carlo (UMANO-REV1) | Allineamento a UMANO-confini: prove di fase 1 (HD11, HR-14), HD12 e §3.4 dimostrazione, namer locale, `mem_proposals`, compartimenti e riga VER, `IOwnerClock`, registro CASA, PRESENZA, lapide, §9.1 con test On, HR-11 riordinato, test HR-3/HR-11/HD9, HP1 per C25. |
| 2026-11-02 rev. 3 | Carlo (UMANO-REV1) | `EvidenceKind` fuori dalla firma; fase 1 a un passo (§9, §10); HR-17 `Access` (C19); avviso P1 a CANALI/OBIETTIVI (C20); prefissi FR (C24). |
