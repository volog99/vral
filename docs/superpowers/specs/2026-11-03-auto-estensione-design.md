# AUTO-ESTENSIONE — NUCLEO: macchina a stati, registro, rollback e difese delle estensioni di Carlo

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata rev 3.1 (NUCLEO) | Carlo (run AUTO-ESTENSIONE-SPEC1) |

Spec gemella: `docs/superpowers/specs/2026-11-03-auto-estensione-banco-design.md` (BANCO), con AES-D3…D7, AES-D9; AES-04, -05, -07…-12, -15, -18, -19, -21, -22; AES-S4, -S5,
-S7, -S8; AES-Q1, -Q2, -Q4…-Q6; §3.1 classi e §3.2 inviluppo di fase 1.

Nessun codice nuovo. Fonte: `docs/research/reports/Auto estensione di Carlo.md` (ramo `task/SPEC-MANCANTI`).
**Una sola macchina a stati** per ciò che Carlo aggiunge a sé: qui stato, registro, deposito, audit, rollback e
difese; ingresso, classi, giudice, deriva e limiti nella spec banco. Tutto auditato e reversibile.

## Rapporti con codice e spec esistenti

**Confini.** Proprietà proposta **L36** (testo in §10.1; `LACUNE-confini.md` non si tocca). Righe lette: L33 (SCN
promuove lezioni, playbook, prompt), L18 (EVA), L23 (memoria = P11), L22 (OBS), L24 (Kind), L1 (`IDrivingState`), L35 (`ISafetyAlertLane`, mai usata), L10 (STP:
`EmergencyStop.IsEngaged`), L28 (OD1-OD13), L27 (note alle madri, §10). `AutonomyLedger` non è in `src` né in
LACUNE: è STR ST-S4.

**Codice** (`scripts/ref.ps1`, base `f6981e95`; in `src/Ryzhuk.Assistant.Core/`, `SelfImprovement/` se non detto):
`ExperimentModels.cs:6-24` `ExperimentStatus`, `:26-40` `ExperimentTransitions.IsAllowed` (tre archi in avanti);
`ExperimentHarness.cs:13-98` `ExperimentHarnessPaths`, `IsHarnessPath` `:39` (tripwire); `ExperimentStore.cs`
`IExperimentStore` `:11`, `SqliteExperimentStore` `:60`; `ExperimentHashing.cs:14`, `PromoteHash` `:23`,
`RollbackHash` `:27`, `VerdictSha256` `:31`; `ExperimentService.Promotion.cs` `RequestRollbackAsync` `:140-198`,
`PromoteApprovedAsync` `:250-323` (approvazione già reclamata, audit prima del ref `:301`), `RollbackApprovedAsync`
`:418-476`, `SettlePromotionsOnStartup` `:552-571`; `Storage/SqliteColumnMigration.cs:5-42` (solo colonne nuove);
`Snapshots/SnapshotService.cs:11-101` (`Restore` `:85`); `Audit/AuditLedger.cs:16-894`.

**Sorelle** (per ID, mai ridefinite): RFC-033 §2.3, §3, §8 (AES le attua); ID §5.7, §5.8 (`task/CASA-SPEC1`); CER D4,
PC-15 (`task/CERVELLO-SPEC1`, L34); STR ST-S4; OBI D11; DEC-005. AGG senza spec (§10.3). **Catalogo** (`Spec
mancanti di Carlo per area.md`): #77 versioni e rollback degli schemi derivati (AES chiede hash e prova di ripristino).

**Vocabolari** (esperimenti/ID §5.7/STR/SkillForge/RFC-033 §3): `Parked` = —/observed/—/—/discovered;
`Proposed` = —/theory/—/—/analyzed, recommended; `Trial` = sandbox/procedure/lab/trial/installing, installed; `Examined`
= measured/tested/—/—/tested, approval_required; `Active` (in finestra) = promoted/puntatore active/probation/active/connected;
`Stable` = —/—/active/stable/—; `Suspended` = —/—/—/—/disabled; `Rejected` = —/blocked (§5.8), rejected/—/—/rejected;
`RolledBack` = rolled_back/—/—/—/—; `Retired` = —/retired/retired/retired/—; `Revoked` = —/—/revoked/—/removed.
`Superseded` non ha equivalenti; `degraded` = finestra riaperta (AES-16); classe congelata ed epoca riaperta non sono stati.

## 1. Decisioni

| ID | Decisione | Fonte |
|---|---|---|
| AES-D1 | **Una sola macchina a stati, un solo deposito autorevole**: `ExtensionStore`, anche per `OwnCode`; `ExperimentTransitions` e `IExperimentStore` ne sono proiezione e vista; vietata una seconda macchina. Invarianti: archi in avanti (unica eccezione `Suspended→Active` dell'owner), CAS, approvazione legata a un hash, audit prima dell'effetto (salvo il kill path, AES-17), rollback come atto nuovo. | codice; RFC-033 §2.3 |
| AES-D2 | **Il registro è un indice** (come L32): ogni versione punta al titolare del contenuto (`OwnerRef`: P11, ABITUDINI, DOM, SCN, STR, CER, `SelfImprovement`); AES tiene solo stato, hash, inviluppo, verdetti, transizioni. | L23, L33 |
| AES-D8 | **Rollback = versione nuova con l'hash della precedente**, come il revert; la precedente resta `Superseded` in riserva 30 giorni (CER D4), poi archiviata, mai cancellata. Fatti superati: invalidazione bitemporale (P11). | Zep (2025) |
| AES-D10 | **Le prove decadono** a ogni cambio di modello, embedder o strumento: la finestra si riapre, senza archi all'indietro. | OBI D11; CER PC-15 |

## 2. Requisiti

- **AES-01** Ogni estensione è una `ExtensionVersion` di una `ExtensionClass` (§3.1 spec banco) in una linea (`LineageId`); un solo puntatore attivo per linea, mosso con CAS.
- **AES-02** Archi (`ExtensionTransitions.IsAllowed`): `Parked→Proposed|Rejected`, `Proposed→Trial|Rejected`, `Trial→Examined|Rejected`, `Examined→Active|Rejected`, `Active→Stable|Suspended|RolledBack|Retired|Revoked`, `Stable→Superseded|Suspended|RolledBack|Retired|Revoked`, `Suspended→Active|RolledBack|Retired|Revoked` (`→Active` solo per atto dell'owner con prova VER, finestra nuova); ogni altro è rifiutato. Finali: `Rejected`, `Superseded`, `RolledBack`, `Retired`, `Revoked`. **Arco di rollback**: nessun arco all'indietro; `RollbackAsync` crea una versione che nasce in `Active` (creazione auditata) con finestra nuova (AES-12 spec banco).
- **AES-03** Proiezione di `ExperimentStatus`: `Sandbox`=`Trial`, `Measured`=`Examined`, `Promoted`=`Active`, `RolledBack`=`RolledBack`. `ExperimentService` scrive solo tramite `ExtensionStore` (un solo CAS); la tabella di `SqliteExperimentStore`, con righe invariate, ne è il backend `OwnCode`; migrazione solo additiva (`SqliteColumnMigration`); i test esistenti restano verdi.
- **AES-06** `FailedExtensionArchive.FindEquivalent`: un'ipotesi equivalente fallita senza prove nuove blocca la proposta (RFC-033 §8); `Rejected` e `RolledBack` vanno nell'archivio (`kind` P11 `extension.failure`).
- **AES-13** Regressione critica (guardia oltre soglia, controllo rigido in uso, canary fallito, uso fuori contratto) ⇒ rollback automatico entro `MaxRollbackTime`, poi `EarlyWarning`, in ogni classe (su `Behaviour` e `Prompt` l'unico atto di AES oltre alle proposte, §10.2). Rollback fallito ⇒ `DisableAsync` del titolare (kill path), versione `Suspended` finché l'owner non agisce. Non critica ⇒ proposta di ritiro (`Question`; per `Behaviour` e `Prompt` a SCN). Kind, `Access` e marcia: AES-18 (spec banco).
- **AES-14** Il rollback crea una versione `Active` nuova col `DeltaHash` della `Superseded` più recente, anche archiviata (riserva scaduta, AES-D8) se leggibile e, per `Schema`, `OwnCode` e `Model`, con `HasRestoreProofAsync` vero; la guasta va in `RolledBack`. Senza bersaglio valido: `Retired`, funzione spenta.
- **AES-16** Cambio di modello, embedder o strumento ⇒ `EvidenceEpoch`+1, finestra riaperta, soglie di novità ricalibrate. Un verdetto di un'epoca precedente non promuove (`stale_epoch`): la versione resta `Examined` fino a un nuovo `ExamineAsync`. Il bersaglio di un rollback (AES-14) di un'epoca precedente è esente da `stale_epoch`.
- **AES-17** Ogni transizione scrive `self_modification` in `AuditLedger` (classe, linea e i campi di `ExtensionTransition`) **prima** dell'effetto; senza audit nulla si muove. Unica eccezione il kill path critico (AES-13): con audit non scrivibile avviene solo `DisableAsync` → `Suspended`, registrato in un giornale locale solo-aggiunta riconciliato all'avvio; l'attivazione del rollback attende che l'audit torni scrivibile. Uno span OBS (L22) per transizione.
- **AES-20** `GatePaths` di ogni inviluppo, minimo obbligatorio ovunque stiano: registro, `ExtensionStore` col giornale del kill path, `ExtensionTransitions`, il codice che ricava la classe da `OwnerRef`, giudice, `JudgeCanary`, `ExtensionLevelPolicy`, `ExtensionRateLimiter`, `ExtensionDriftMonitor`, `ExtensionEnvelopes`, `AutonomyLedger`, `EmergencyStop`, i file di policy e allowlist, `SecretRedactor`, più il tripwire di oggi (`ExperimentHarnessPaths`); per `OwnCode` anche il codice nuovo in `src` caricato all'avvio.

## 3. Pezzi

```csharp
enum ExtensionClass { Fact, Schema, Behaviour, Prompt, TextSkill, Tool, ExternalLibrary, OwnCode, Model }
enum ExtensionState { Parked, Proposed, Trial, Examined, Active, Stable, Suspended, Rejected, Superseded, RolledBack, Retired, Revoked }
enum Provenance { Owner, MeasuredOutcome, Model, ThirdParty, Web }
enum JudgeKind { CandidateTree, Deterministic, CrossFamily, Owner }
record ParkedItem(string Id, string Signal, string Text, Provenance Provenance, IReadOnlyList<string> EvidenceRefs, AccessClass Access, DateTimeOffset At);
record ExtensionEnvelope(ExtensionClass Class, IReadOnlyList<string> AllowedTargets, IReadOnlyList<string> GatePaths,
    string PrimaryMetric, IReadOnlyList<string> GuardMetrics, double MinGain, IReadOnlyList<string> StopConditions,
    int WindowDays, int WindowUses, int MaxPromotionsPer7d, TimeSpan CooldownAfterPromotion, TimeSpan CooldownAfterRollback,
    int LibraryCap, string PhaseMaxLevel, JudgeKind RequiredJudge, double JudgeTau, bool AutoRollback, TimeSpan MaxRollbackTime,
    int MinInstances, int MinDistinctDays, string EnvelopeHash);
record ExtensionProposal(string Id, ExtensionClass Class, string LineageId, string Form, string OwnerRef, string DeltaHash,
    string? BaseVersionId, string Hypothesis, string EvalCaseRef, Provenance Provenance, IReadOnlyList<string> EvidenceRefs,
    string EnvelopeHash, DateTimeOffset CreatedAt);
record ExtensionVersion(string VersionId, string LineageId, ExtensionClass Class, ExtensionState State, string DeltaHash,
    string OwnerRef, int EvidenceEpoch, string? VerdictHash, DateTimeOffset? WindowUntil, int Helpful, int Harmful);
record ExtensionTransition(string VersionId, ExtensionState From, ExtensionState To, string Actor, JudgeKind? Judge,
    string? VerdictHash, string? ApprovalHash, string EnvelopeHash, string Reason, DateTimeOffset At);
record TransitionResult(bool Ok, ExtensionVersion? Version, string? Error);
// busy, cas_conflict, audit_failed, rate_limited, judge_required, stale_epoch, forbidden_target
record ExtensionVerdict(bool Eligible, IReadOnlyList<string> BlockedReasons, JudgeKind Judge, string JudgeFamily, string VerdictHash);

interface IExtensionRegistry  // L36
{
    Task<ExtensionVersion> ParkAsync(ParkedItem item);
    Task<ExtensionVersion> ProposeAsync(ExtensionProposal proposal);
    Task<TransitionResult> TransitionAsync(string versionId, ExtensionState expected, ExtensionState to, ExtensionTransition evidence);
    Task<TransitionResult> RollbackAsync(string lineageId, string reason);
    ExtensionVersion? Active(string lineageId);
    IReadOnlyList<ExtensionVersion> History(string lineageId);
}
static class ExtensionTransitions { static bool IsAllowed(ExtensionState from, ExtensionState to); }
interface IExtensionClassHandler  // uno per classe, del titolare
{
    ExtensionClass Class { get; }
    Task<TrialResult> RunTrialAsync(ExtensionVersion candidate);  // AES-08 (spec banco)
    Task ApplyAsync(ExtensionVersion version);
    Task DisableAsync(string lineageId);  // kill path, AES-13
    Task<bool> HasRestoreProofAsync(ExtensionVersion version);  // Schema, OwnCode, Model
}
interface IExtensionJudge { JudgeKind Kind { get; } string Family { get; } Task<ExtensionVerdict> ExamineAsync(ExtensionVersion candidate); }
```

Altri pezzi: `ExtensionStore` (deposito autorevole di stato e transizioni, generalizza `IExperimentStore`, §10.4) col
giornale del kill path; `FailedExtensionArchive`; `ExtensionEnvelopes` (§3.2 spec banco, AES-S6). `TrialResult` è del
titolare. `NoveltyIntake`, `ExtensionClassifier`, `ExtensionRateLimiter`, `ExtensionDriftMonitor`, `JudgeCanary`, `ExtensionLevelPolicy` e le 9
classi: spec banco.

## 4. Flusso

1. **Rileva** (AES-04 (spec banco), fase 2 AES-22 (spec banco)). 2. **Classifica** (AES-05 (spec banco)): classe dal titolare, sotto soglia `Parked`.
3. **Propone**: AES-D3 (spec banco), AES-06, `ProposeAsync`. 4. **Prova**: `RunTrialAsync` (AES-08 (spec banco)), `Proposed→Trial`.
5. **Esame** (AES-09 (spec banco)): giudice diverso dall'autore, `Trial→Examined` o `Rejected`.
6. **Promozione** (AES-10, AES-11 (spec banco); a «chiede» una `Question`), in ordine: claim CAS di approvazione e puntatore
   (come `PromoteApprovedAsync`), audit, `ApplyAsync`, `Examined→Active`, avviso; claim perso ⇒ `cas_conflict`,
   nessun effetto.
7. **Deriva**: finestra, contatori, canary (AES-12 (spec banco)); pulita ⇒ `Stable`; cambio di modello ⇒ AES-16.
8. **Ritiro e rollback**: AES-13, AES-14, AES-15 (spec banco); fuori contratto ⇒ `Revoked`; fallimenti nell'archivio. Dopo un
   crash si riconcilia come `SettlePromotionsOnStartup`, giornale del kill path compreso.

## 5. Difese

- **AES-S1** Chi ha scritto il delta non ne è mai giudice né approvatore (DEC-005): il registro confronta identità e famiglie (AES-10 spec banco).
- **AES-S2** Il candidato non legge né scrive i `GatePaths` (col minimo di AES-20) né i casi segreti di EVA; se li tocca è `Rejected`.
- **AES-S3** L'approvazione lega `VersionId`, `VerdictHash` ed `EnvelopeHash` (come `PromoteHash`); hash diverso ⇒ nulla.
- **AES-S6** Inviluppi, limiti e canary sono firmati e fuori dalla portata di Carlo (come ST-S4); ogni scrittura è rifiutata e auditata. Firma non valida ⇒ default più restrittivi (tutto a «chiede», rollback permessi) ed `EarlyWarning`.
- **AES-S9** Con `EmergencyStop.IsEngaged` si fermano proposte, prove e promozioni; restano i rollback a versioni già esaminate.
- **AES-S10** **Allowlist positiva**: un bersaglio ∉ `AllowedTargets` dell'inviluppo della classe ⇒ `Rejected`, `forbidden_target`. Mai ammessi: ruoli giudice, critico e canary e i loro modelli; `ExtensionEnvelopes`; `ExtensionLevelPolicy`; `ExtensionRateLimiter`; `ExtensionDriftMonitor`; `AutonomyLedger`; policy, permessi e allowlist; `EmergencyStop` (cambiano solo per atto dell'owner con prova VER). Il codice di livello e di policy non legge mai il contenuto di `Behaviour`/`Prompt`: decide su classe, bersaglio, hash e verdetti. Valori, carattere e stile di Carlo cambiano solo da ID §5.7.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Audit non scrivibile | `audit_failed`, nulla si muove (come `PromoteApprovedAsync`); regressione critica: solo `DisableAsync` → `Suspended` col giornale locale, rollback quando l'audit torna (AES-17) |
| CAS fallito o concorrenza | `cas_conflict` / `busy`, nessun effetto |
| Verdetto di un'epoca precedente | `stale_epoch`, resta `Examined` |
| Prova di ripristino mancante (`Schema`, `OwnCode`) | promozione rifiutata |
| Rollback fallito | `DisableAsync`, `Suspended`, `EarlyWarning`; riattiva solo l'owner (VER); Kind, `Access` e marcia: AES-18 (spec banco) |
| Versione precedente illeggibile | linea `Retired`, funzione spenta |
| Bersaglio fuori allowlist / firma inviluppi non valida | `Rejected`, `forbidden_target` (AES-S10) / default più restrittivi (AES-S6) |
| Crash fra audit ed effetto | all'avvio l'effetto si completa o si annulla secondo l'audit |

## 7. Test

Normativi, in `tests/Ryzhuk.Assistant.Tests/SelfImprovement/`, classe `<Nome>Tests` (con git o processi `Slow`):
- `ExtensionTransitions`: OnlyForwardEdges_BackwardRejected, ExperimentStatus_ProjectsOntoExtensionStates.
- `FailedExtensionArchive`: EquivalentFailedHypothesis_NotReproposed.
- `ExtensionPromotion`: EmergencyStop_FreezesPromotions_AllowsRollback, ApprovalBoundToEnvelopeHash, PromptTargetingJudgeRole_Refused, TargetNotInAllowedTargets_ForbiddenTarget.
- `ExtensionRegistry`: AuthorAsJudge_Refused (AES-S1), AuditFailure_NothingMoves, AuditDown_OnlyDisables_RollbackWaitsForAudit, ConcurrentTransition_CasRefused, CrashMidPromotion_SettledOnStartup, Rollback_CreatesNewVersionWithPreviousHash, SupersededReserveExpired_RollbackTarget, RollbackFailure_SwitchesFunctionOff, FirstVersionRollback_RetiresAndSwitchesOff, ExaminedVerdictFromOldEpoch_Refused, RollbackTargetFromOldEpoch_NotStale, ExperimentServiceWrite_GoesThroughExtensionStoreCas.
- `ExtensionEnvelopes`: InvalidSignature_FallsBackToMostRestrictive, CarloWriteToEnvelope_RefusedAndAudited (AES-S6).
- `ExtensionHarness`: NewStartupFileInSrc_TripsHarness, OwnCodeTouchingExtensionGate_Rejected, PolicyCode_NeverReadsBehaviourOrPromptContent.
- `SchemaExtension`: MigrationWithoutRestoreProof_Refused.

Altri test (ingresso, giudice, limiti, messaggi): §7 della spec banco.

## 8. Rischi noti

- Con audit non scrivibile il kill path lascia la funzione spenta finché l'audit non torna (AES-17): si perde
  disponibilità, non tracciabilità. Rischi di ingresso, giudice e soglie: §8 della spec banco.

## 9. Fasi

- **Fase 1 (dichiarata, soluzione semplice)**: macchina, `ExtensionStore` e proiezione; archivio; audit; rollback come
  versione nuova; kill path.
- **Fase 2 (stato dell'arte)**: nessun pezzo nuovo nel nucleo; la fase 2 di ingresso e giudice è nella spec banco.
- **Fase 3**: harness separato per `OwnCode`, poi promozioni automatiche anche lì.

## 10. Da verificare prima del piano

1. **Riga L36 proposta** (inserita in rev 1.7, 8414ec01): «L36 · Estensioni di Carlo: registro, macchina a stati
   unica, inviluppi, limiti, deriva, rollback · proprietario AES (NUCLEO + BANCO; inviluppi, limiti, deriva nella spec banco), `IExtensionRegistry` · Ogni automodifica è una `ExtensionVersion`;
   i titolari del contenuto implementano `IExtensionClassHandler`; nessuna seconda macchina a stati; SCN (L33) resta
   il cancello di `Behaviour` e `Prompt`, EVA (L18) l'harness; la fiducia si legge da `AutonomyLedger`.» Firma
   minima: `ParkAsync`, `ProposeAsync`, `TransitionAsync`, `RollbackAsync`, `Active`, `History`; `ExtensionVersion` di §3.
2. **L33 e DOM-14**: SCN decide lezioni, playbook e prompt (`Examined→Active` e potatura); AES dà le prove, propone la
   potatura, fa solo il rollback critico. Aggiunto a L33 in rev 1.7: «lo stato delle versioni sta in L36».
3. AGG senza spec: la prova di ripristino si allinea dopo (#39); giudice e canary: spec banco.
4. **L23**: confermare che `ExtensionStore` (stato e transizioni, non memoria) non è un deposito nuovo (o tabella C18).

### Fonti

Dal rapporto, da verificare nel testo.
- Zep/Graphiti, arXiv 2501.13956 (2025): bitemporale ⇒ AES-D8.
- DGM, arXiv 2505.22954 (2025): archivio delle varianti fallite ⇒ AES-06, da verificare.
- Ratchet, arXiv 2605.22148 (2026) ⇒ AES-13, da verificare.

## 11. Punti aperti per l'owner

- **AES-Q3 — Quando il rollback è automatico.** A: su regressione critica Carlo torna da solo alla versione
  precedente entro `MaxRollbackTime` e avvisa (CER D4). B: ogni rollback chiede l'owner (oggi `RequestRollbackAsync`);
  la modifica dannosa resta attiva fino alla risposta. **Raccomando** A. Prevista A, p=0.85.
- **AES-Q7 — Spec separate o capitoli.** A: SELF-CANARY (#42), AGGIORNAMENTI-FIRMATI (#39) ed EVAL-GATE (#31) restano
  spec separate e AES le cita. B: capitoli di AES, un testo e un proprietario, spec più lunga e brief in ritardo.
  **Raccomando** A (L18, L19, L33). Prevista A, p=0.8.

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|
| 2026-11-03 | owner | «Accetto le risposte previste» |

## Storico

- 2026-11-03 — prima stesura dal rapporto «Auto estensione di Carlo» (run AUTO-ESTENSIONE-SPEC1, base `f6981e95`):
  macchina a stati unica sulle 9 classi, inviluppi di fase 1, riga L36 proposta, 7 punti per l'owner.
- 2026-11-03 rev 2: applicati i 14 rilievi del critico (5 HIGH).
- 2026-11-03 · rev 3: divisa in NUCLEO e BANCO per il tetto di 30720 B (mai allegati)
- 2026-11-03 · rev 3.1: terzo giro del critico (7 punti) e ricontrollo del delta: rimandi a rev 1.7; `ExtensionLevelPolicy` in AES-20 e AES-S10.
