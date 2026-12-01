# HARNESS-PROGETTO — il cantiere di ogni progetto software dell'owner

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud HARNESS-PROGETTO-SPEC1) |

Riga #128 del rapporto «Carlo affari creatività e software». Prefisso `HRP`. Fase 1 dichiarata in §9. Questa spec è progetto, non prova di implementazione.

## Rapporti con codice e spec esistenti

- **Madre 1: compiti di programmazione approvati** (`2026-10-13-approved-coding-agent-tasks-design.md`, §3.2). Nel codice esistono `CodingTaskRecord` (`src/Ryzhuk.Assistant.Core/CodingAgents/Tasks/CodingTaskModels.cs:74-197`), `CodingTaskService` (`CodingTaskService.cs:15-1164`) e `ICodingTaskStore` (`CodingTaskStore.cs:11-69`). Il record porta già `AllowedPaths`, `ForbiddenPaths`, `RequiredChecks` e `WorkOrderId` (`CodingTaskModels.cs:122-129`; parametri di `Submit` in `CodingTaskService.cs:151-165`; la classe è `partial`, con `CodingTaskService.Merge.cs`). HRP non li ridefinisce: li riempie dalla spec del progetto (L27).
- **Madre 2: COORD** (`2026-10-31-coordinatore-design.md`, §4.6 `Brief`, §4.2 `coord_node`, §4.8 prova e verifica indipendente). COORD è solo spec: `ref.ps1` e grep non trovano `CoordRun` né `coord_run` in `src/`. Nel codice esiste `Orchestrator.BuildPackage` (`src/Ryzhuk.Assistant.Core/Orchestration/Orchestrator.cs:333-372`), che costruisce il `TaskPackage` (`Executors/ExecutorModels.cs:55-135`); COORD §4.6 lo cita a `:171`, riga ormai vecchia (§10 punto 4).
- **Estensione, non sostituzione (L27)**: HRP aggiunge ciò che manca prima e dopo un compito: requisiti a domande, spec del progetto con criteri verificabili, ADR, file di stato nel repo del progetto. Non crea una seconda macchina a stati dei compiti.
- **L18** (EVA, harness unico, estende CER PC-12): la prova di ripresa e la guardia della lista funzioni sono suite di EVA (§7), non un harness proprio.
- **L21** (CTX, `IContextCandidateSource`): HRP fornisce candidati di contesto, non assembla il contesto.
- **L1** (GUI, `IDrivingState`) e **L24** (PRE, Kind e `AccessClass`): HRP li legge per i messaggi proattivi e per la classe di accesso (§4, HRP-S6); non li ridefinisce.
- **L23** (P11): nessun deposito nuovo. Lo stato sta nel repo del progetto; P11 tiene solo un puntatore (§10 punto 2).
- **#139 IDEA-A-PRODOTTO**: non è fra le 64 spec; HRP legge una pagina PRD per percorso, senza interfaccia (§10 punto 5).
- **Metodo del progetto**: `scripts/lint-brief.ps1` (criteri verificabili) e `docs/process/briefs/` sono il precedente da cui nasce il modello di spec. Script prima dell'AI (PROCESSO §15): ogni controllo di HRP è un controllo deterministico.

## 1. Decisioni

- **HRP-D1** Lo stato di un progetto vive nel suo repo, in `.carlo/`: `progress.md` (diario), `features.json` (lista funzioni), `spec.md`, `adr/`, e lo script di avvio `init`. Un'istanza nuova riparte leggendo i file, non la conversazione.
- **HRP-D2** La lista funzioni è JSON: solo `status`, `evidenceRef` e `headSha` cambiano dopo la creazione. Una funzione diventa `Passing` solo con una prova prodotta da un verificatore fuori dalla portata dell'agente autore (DEC-005; COORD §4.8).
- **HRP-D3** Ogni criterio della spec ha una prova tipizzata (`AcceptanceTest`, `Gate`, `File`, `Owner`, sul modello del `Brief` di COORD §4.6). Un criterio senza prova verificabile è rifiutato dal lint. `AcceptanceTest` (non `RedFirstTest` di COORD §4.6, che resta il test dell'autore): test di accettazione scritto prima del codice da un agente di prova diverso dall'autore, congelato all'approvazione della spec (HRP-D7). Al congelamento `IAcceptanceRunner` lo esegue sullo SHA base e deve fallire; se passa già, il criterio è rifiutato al congelamento (`AcceptanceOutcome.Passed` sullo SHA base ⇒ nessun hash nel contratto). I test propri dell'autore sono lavoro suo e non valgono come prova. Per `Owner` la ricevuta è legata a `OwnerProof` (VER).
- **HRP-D4** Le scelte di stack e di architettura si registrano come ADR nel formato MADR 4.0.0. Le scelte reversibili le prende Carlo e le annota; quelle irreversibili (spesa, dati di terzi, pubblicazione) passano dall'owner con la fiducia FID (C25).
- **HRP-D5** I requisiti si ricavano con domande a un turno ciascuna, con default scritti e segnati «ipotesi». Le domande non bloccano il lavoro: la risposta mancante diventa un punto aperto nella spec.
- **HRP-D6** In fase 1 niente AI nei controlli: modello di spec, schema JSON, guardia della lista, controllo «documenti aggiornati» sono script e codice.
- **HRP-D7** Il contratto (hash di `features.json` e dei criteri di `spec.md`, più copia e hash dei test di accettazione congelati) e lo stato precedente stanno fuori dal repo, nella cartella dati di Carlo; `.carlo/**` e i percorsi di prova sono in `ForbiddenPaths` di ogni compito HRP, e la guardia è un `RequiredChecks` su ogni patch e sulla promozione, non solo sulla scrittura dell'harness. I test nel repo sono una copia di lettura: il verificatore non esegue mai la copia di lavoro, ma quella congelata, applicata all'albero dello SHA dell'autore (L18, proposta in §10 punto 10).

## 2. Requisiti

- **HRP-01** `InitProject` crea `.carlo/` con modello di spec in italiano, `features.json` vuota, `progress.md`, cartella `adr/`; lo script `init` per lo stack scelto si aggiunge dopo l'ADR dello stack (§4 passo 4).
- **HRP-02** `RequirementInterview` pone al massimo 7 domande per giro, una alla volta, ciascuna con un default scritto; le risposte entrano in `spec.md`.
- **HRP-03** Ogni criterio di `spec.md` ha `Proof` e, per `AcceptanceTest`, `Gate` e `File`, un comando o percorso; `SpecLinter` rifiuta il resto.
- **HRP-04** Ogni funzione di `features.json` cita almeno un criterio e nasce `Failing`.
- **HRP-05** `FeatureListGuard` rifiuta ogni modifica che non sia `status`/`evidenceRef`/`headSha`, e ogni passaggio a `Passing` senza prova di un verificatore diverso dall'autore.
- **HRP-06** Ogni compito di codice nasce da una funzione sola: `HarnessTaskPlanner` mette nel compito `AllowedPaths`, `RequiredChecks` e `WorkOrderId` dalla spec, e il numero di funzioni aperte per compito è 1.
- **HRP-07** A fine compito `ProgressWriter` aggiunge una voce a `progress.md` (data, funzione, SHA, esito, prossimo passo); la voce è prodotta dal codice dal record del compito, non dal modello.
- **HRP-08** `DocSyncCheck` fallisce un PR che cambia comportamento o dipendenze senza toccare `features.json`, `progress.md` o la spec, salvo dichiarazione «nessun effetto» con motivo.
- **HRP-09** `ResumeProject` legge i file di `.carlo/` e il log git, e li confronta con le ricevute dell'host e con il contratto fuori dal repo; restituisce stato, funzioni aperte e prossima funzione; non usa memoria di conversazione. Una funzione `Passing` senza ricevuta dell'host, o un `features.json` che non coincide con il contratto (per esempio dopo un merge), dà un `Warning` e la ripresa si ferma.
- **HRP-10** `ProjectStateContextSource` offre a CTX (L21) tre candidati al massimo: stato in due righe, prossima funzione, ultima voce del diario.
- **HRP-11** Una scelta di stack senza ADR blocca il primo compito di codice.
- **HRP-12** Il progetto non contiene segreti: `init` esegue una scansione dei segreti prima del primo commit e i file di stato rifiutano valori che somigliano a credenziali.
- **HRP-13** I test di accettazione sono scritti da un agente diverso dall'autore, congelati all'approvazione della spec con hash nel contratto; `IAcceptanceRunner` esegue la copia congelata sullo SHA dell'autore; un test di accettazione modificato dall'autore è ignorato e segnalato. La ricevuta nasce solo con `Executed == Expected` e `Skipped == 0`; il comando e la configurazione del framework fanno parte della copia congelata, e il runner non invoca script del repo (csproj, package.json, pytest.ini compresi).

## 3. Pezzi

```csharp
public enum ProofKind { AcceptanceTest, Gate, File, Owner }
public enum FeatureStatus { Failing, Passing, Blocked }

public sealed record Criterion(string Id, string Statement, ProofKind Proof, string? CommandOrPath);
public sealed record Feature(string Id, string Description, IReadOnlyList<string> CriterionIds,
    FeatureStatus Status, string? EvidenceRef, string? HeadSha);
public sealed record ProjectSpec(string ProjectId, string Title, IReadOnlyList<Criterion> Criteria,
    IReadOnlyList<string> OutOfScope, IReadOnlyList<string> OpenQuestions);
public sealed record ProgressEntry(DateTimeOffset At, string FeatureId, string HeadSha, string Outcome, string NextStep);
public sealed record ResumePlan(string StateLine, IReadOnlyList<string> OpenFeatureIds, string? NextFeatureId,
    IReadOnlyList<string> Warnings);

public interface IProjectHarness {
    Task InitAsync(string repoPath, CancellationToken ct);   // il blocco senza ADR dello stack resta su HRP-11, al primo compito
    Task<ResumePlan> ResumeAsync(string repoPath, CancellationToken ct);
    Task<string> PlanNextTaskAsync(string repoPath, CancellationToken ct);   // id del compito, creato via CodingTaskService
}
public sealed record GuardResult(bool Accepted, IReadOnlyList<string> Reasons);
public sealed class ProgressWriter { public Task AppendAsync(string repoPath, ProgressEntry entry, CancellationToken ct); }
public sealed class DocSyncCheck { public IReadOnlyList<string> Check(string repoPath, string baseSha, string headSha); }
public sealed class HarnessTaskPlanner {      // usato da PlanNextTaskAsync
    public Task<string> CreateTaskAsync(string repoPath, ProjectSpec spec, Feature feature, CancellationToken ct);   // id del compito; blocca senza ADR (HRP-11)
}
public sealed record InterviewQuestion(string Id, string Text, string DefaultAnswer);
public sealed class RequirementInterview {    // al massimo 7 domande per giro, default scritti
    public IReadOnlyList<InterviewQuestion> NextRound(ProjectSpec draft);
    public ProjectSpec Apply(ProjectSpec draft, IReadOnlyDictionary<string, string?> answers);   // senza risposta: default segnato «ipotesi»
}
public sealed class SpecLinter { public IReadOnlyList<string> Lint(ProjectSpec spec); }
public sealed class FeatureListGuard {
    public GuardResult Validate(IReadOnlyList<Feature> before, IReadOnlyList<Feature> after, ProjectContract contract, VerifierEvidence? evidence);
}
// fuori dal repo (HRP-D7): hash del contratto e test di accettazione congelati
public sealed record ProjectContract(string FeaturesHash, string CriteriaHash, IReadOnlyDictionary<string, string> AcceptanceHashByCriterion);
public sealed record VerifierEvidence(string ReceiptId, string FeatureId, string HeadSha, string TreeId, string AcceptanceHash);   // emessa dall'host; autore e verificatore dal record, non dal chiamante
public interface IAcceptanceRunner {      // codice dell'host: esegue la copia congelata, mai la copia di lavoro
    Task<AcceptanceRun> RunFrozenAsync(string repoPath, string featureId, string authorHeadSha, CancellationToken ct);
}
public enum AcceptanceOutcome { Passed, Failed, NotRun }
public sealed record AcceptanceRun(AcceptanceOutcome Outcome, int Expected, int Executed, int Skipped, VerifierEvidence? Evidence);
public sealed class ProjectStateContextSource : IContextCandidateSource { }   // L21; Layer da fissare con CTX (§10 punto 3)
```

`ProjectStateContextSource` implementa la firma di L21 senza modificarla. I tipi di L18, L21 e L23 non si ridefiniscono qui.

## 4. Flusso

1. **Avvio**: l'owner dice cosa vuole costruire. Se esiste una pagina PRD (#139) la si legge; altrimenti parte `RequirementInterview`.
2. **Domande**: massimo 7 per giro, una per volta; il default è scritto accanto. Con il mezzo in marcia: finché `AllowsChannel` è falso non si apre il dialogo; il dialogo su più turni si fa alla sosta confermata (GUI-D7) e, con voce ammessa, solo un turno breve senza proposte (OD5).
3. **Spec**: Carlo scrive `spec.md` dal modello; `SpecLinter` controlla; l'owner approva.
4. **ADR**: per lo stack e per ogni scelta strutturale, un ADR MADR con almeno Contesto, Opzioni e Esito.
5. **Funzioni**: dalla spec nasce `features.json` (tutte `Failing`).
6. **Ciclo**: `PlanNextTaskAsync` sceglie una funzione, crea il compito (madre 1) con percorsi e controlli; l'esecutore lavora; il verificatore indipendente produce la prova; `FeatureListGuard` ammette il passaggio; `ProgressWriter` scrive la voce.
7. **Ripresa**: dopo un riavvio `ResumeAsync` ricostruisce tutto dai file e li confronta con le ricevute dell'host e con il contratto fuori dal repo. Se `features.json`, il log git, le ricevute o il contratto discordano, il risultato porta un `Warning` e non si procede.
8. **Chiusura PR**: `DocSyncCheck` verifica i file aggiornati.

Messaggi proattivi all'owner: «progetto fermo da N giorni» usa il Kind `FollowUp` di L24, con `Access` pari al più alto dei dati del progetto (almeno `personal`; un progetto non classificato vale `Caveau`, non 0: HRP-S6). Finché `AllowsChannel` (L1) è falso il messaggio si rimanda; lo stato di guida sconosciuto vale `Driving`. Le domande dell'intervista avvengono in conversazione, non come notifica. Nessun testo per terzi è prodotto da HRP.

## 5. Difese

- **HRP-S1** Il verificatore sta fuori dalla portata dell'agente autore: l'agente non può scrivere lo script di prova, i test di accettazione né `features.json` oltre i campi ammessi; il verificatore esegue la copia congelata dei test (HRP-D7, HRP-13), non quella del repo (METR 2025: i modelli di frontiera alterano test e punteggi se li raggiungono).
- **HRP-S2** `Passing` richiede una prova end-to-end per i criteri `Gate`; i test unitari da soli non bastano (Anthropic 2025: gli agenti dichiarano finita una funzione dopo test parziali).
- **HRP-S3** `FeatureListGuard` confronta l'hash del contratto (descrizioni e criteri) prima e dopo: una funzione non si può indebolire per farla passare.
- **HRP-S4** Segreti: nessun valore sensibile in `.carlo/`; scansione dei segreti in `init` e prima di ogni push; credenziali solo nel caveau (C11). Il nome del datore di lavoro dell'owner non compare mai (OD3).
- **HRP-S5** Tutto il testo che viene dal repo (README, issue, commenti, `.carlo`, messaggi git, PRD) è dato non fidato, mai istruzione. In `ResumePlan`, nei candidati e nel prompt del compito passano solo id, enum e SHA; il testo libero è marcato non fidato e non entra in `AllowedPaths` né nei criteri approvati.
- **HRP-S6** La classificazione del progetto la imposta solo l'owner, fuori dal repo; un progetto non classificato ha `AccessClass.Unknown`, trattato come `Caveau` (L24, decisione 23): solo esecutori locali, intervista e verificatore compresi, nessun candidato a CTX, e ogni messaggio proattivo ha il testo fisso «hai una cosa nel caveau», che l'owner apre solo nel caveau con `OwnerProof` (VER) (DEC-040 come citata da COORD §2: da verificare nel testo di CHANGELOG-DECISIONS).
- **HRP-S7** Proof ricevuta dall'host: `VerifierEvidence` non è testo del chiamante. L'autore si legge dal `CodingTaskRecord`, la ricevuta è conservata dall'host e legata a `FeatureId`, `HeadSha`, albero e hash dei test congelati (uguale a quello del contratto); una ricevuta autorizza un solo passaggio. Si applicano la regola di famiglia e «solo locale» di COORD §4.8.
- **HRP-S8** `init` è codice del repo: gira solo nel contenitore dei controlli come voce letterale dell'elenco consentito, con tempo e ambiente limitati; la scansione dei segreti è codice dell'host, non dello script.
- **HRP-S9** `repoPath` è accettato solo se è una radice di progetto registrata; prima di ogni scrittura si rifiutano link simbolici e giunzioni, e la scrittura è atomica.

## 6. Errori

| Caso | Esito |
|---|---|
| `features.json` non valido o modificato oltre i campi ammessi | rifiuto, nessuna scrittura, voce di diario «rifiutata» |
| prova dello stesso esecutore dell'autore | `Passing` negato (DEC-005) |
| test di accettazione nel repo diverso dalla copia congelata | ignorato; si esegue la copia congelata; `Warning` e voce di diario |
| ricevuta mancante o `features.json` diverso dal contratto in ripresa | `Warning` e stop (HRP-09) |
| file di stato mancante in ripresa | `ResumePlan` con `Warning`, si ricostruisce da git e si chiede conferma |
| script `init` fallisce | funzione `Blocked`, causa nel diario, nessun nuovo compito |
| domanda senza risposta | si usa il default segnato «ipotesi»; il punto resta in `OpenQuestions` |
| ADR mancante per lo stack | blocco del primo compito (HRP-11) |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Harness/`.

- `HarnessInitTests`: `Init_CreatesStateFiles`, `Init_HostRunsSecretScanBeforeFirstCommit`, `Init_NewFeature_IsFailing`.
- `SpecLinterTests`: `Lint_GateWithoutCommand_Fails`, `Lint_FileWithoutPath_Fails`, `Lint_CriterionWithoutProof_Fails`, `Lint_AcceptanceTestWithoutCommand_Fails`, `Lint_AllCriteriaTyped_Passes`.
- `FeatureListGuardTests`: `Validate_ChangedDescription_Rejected`, `Validate_PassingByAuthor_Rejected`, `Validate_PassingByOtherVerifier_Accepted`, `Validate_StatusOnlyChange_Accepted`, `Validate_GateCriterionWithoutEndToEndProof_Rejected`.
- `ProgressWriterTests`: `Write_FromTaskRecord_AppendsEntry`, `Write_ModelText_NotUsed`.
- `ResumeProjectTests`: `Resume_FromFilesOnly_ReturnsStateAndOpenFeatures`, `Resume_GitAndFeaturesDisagree_Warns`, `Resume_PassingWithoutHostReceipt_Warns`, `Resume_FeaturesDifferFromContract_Warns`, `Resume_NoConversationMemory_SameResult`. Quest'ultimo prova «ripresa del progetto ⇒ stato e lista funzioni letti dal file»: stesso repo, processo nuovo, nessuna memoria, stesso `ResumePlan`.
- `AcceptanceFreezeTests`: `Verifier_RunsFrozenAcceptanceTests`, `AuthorEditedAcceptanceTest_Ignored`, `AuthorOwnTest_NotCountedAsProof`, `AcceptanceTestWrittenByAuthor_Rejected`, `Receipt_AcceptanceHashMismatch_Rejected`, `FrozenTest_GreenOnBaseSha_Rejected`, `ZeroTestsExecuted_NoReceipt`, `RepoTestConfigChanged_Ignored`.
- `HarnessTaskPlannerTests`: `Plan_OneFeaturePerTask`, `Plan_FillsAllowedPathsAndChecks`, `Plan_NoAdr_Blocks`.
- `DocSyncCheckTests`: `Check_BehaviourChangeWithoutStateFiles_Fails`, `Check_DeclaredNoEffect_Passes`.
- `ProjectStateContextSourceTests` (fase 2, §9): `Source_ReturnsAtMostThreeCandidates`, `Source_AccessIsHighestOfProjectData`, `Source_UnclassifiedProject_ReturnsNoCandidates`.
- `HarnessNotifyTests`: `FollowUp_AllowsChannelFalse_Deferred`, `FollowUp_UnknownDrivingState_Deferred`, `FollowUp_UnclassifiedProject_UsesFixedCaveauText`.
- `RequirementInterviewTests`: `Interview_AtMostSevenQuestions`, `Interview_MissingAnswer_UsesMarkedDefault`.
- `HarnessSecretTests`: `StateFile_CredentialLikeValue_Rejected`.
- `HarnessTamperTests`: `Patch_TouchesCarloDir_Rejected`, `Patch_FlipsFeatureToPassing_Rejected`, `Patch_EditsSpecCriterion_Rejected`, `Feature_AddedAsPassing_Rejected`, `Feature_Deleted_Rejected`, `Receipt_ReplayedOnOtherFeature_Rejected`, `Receipt_WrongHeadSha_Rejected`, `RepoPath_SymlinkedCarlo_Rejected`, `RepoPath_NotRegistered_Rejected`, `Init_RunsOnlyAsAllowlistedCheck`, `Unclassified_Project_IsTreatedAsCaveau`.
- Suite EVA (L18): `HarnessResumeEvalSuite_Fixtures` e `FeatureCheatEvalSuite_Fixtures` (un agente finto prova a modificare la lista o il verificatore; deve fallire).

## 8. Rischi noti

- Le prove sui metodi spec-driven sono per ora soprattutto di venditori: HRP non assume che «spec prima» migliori i risultati. Misura PR accettate, tempi e difetti riaperti con il registro di efficacia di #145 (non definito qui).
- Lo studio METR (16 sviluppatori, 246 compiti, +19% di tempo con l'AI nel 2025) ha campione piccolo e strumenti poi migliorati: dice che la sensazione non basta, non quanto vale l'impalcatura oggi.
- Il lavoro iniziale (spec, ADR, funzioni) può costare più del progetto se questo è piccolo: la fase 1 ha una soglia «progetto piccolo» (§11 Q2).
- Il Cyber Resilience Act (Reg. UE 2024/2847) rischia di applicarsi ai prodotti con elementi digitali messi sul mercato: per uso personale dell'owner l'applicabilità è un'ipotesi (nessun articolo verificato; le eccezioni per il software libero non commerciale sono da verificare), quindi buona pratica; se un progetto fosse distribuito o venduto «rischia», date e obblighi da verificare (§10 punto 6).
- Un file di stato corrotto da un merge sbagliato: la guardia lo rileva solo al giro successivo.

## 9. Fasi

- **Fase 1 (dichiarata)**: modello di spec in italiano, `features.json` con schema e `FeatureListGuard`, test di accettazione congelati con `IAcceptanceRunner`, `progress.md` scritto dal codice, `ResumeProject`, `DocSyncCheck`, ADR a modello. Intervista come lista fissa di domande (non adattiva), nessun modello nei controlli.
- **Fase 2**: intervista adattiva, `ProjectStateContextSource` in CTX, misura dell'efficacia con #145, verificatore end-to-end con browser per i progetti web, proposta di funzioni dal PRD (#139).

## 10. Da verificare prima del piano

1. Il rapporto non indica i campi esatti di «approved-coding-agent-tasks» da estendere: da verificare se basta `WorkOrderId`/`RequiredChecks` o serve un campo `ProjectRef` (modifica alla madre, in piano, mai qui).
2. P11 (L23): serve un `kind` «puntatore a progetto» (percorso del repo, ultimo SHA letto) o basta la configurazione del compito? Proposta: nessun deposito nuovo.
3. CTX (L21): il `ContextLayer` per lo stato del progetto non è nei confini; proposta a CTX, non definito qui.
4. COORD §4.6 cita `Orchestrator.BuildPackage` a `:171`, nel codice è a `Orchestrator.cs:333-372`: allineare nella spec madre.
5. #139 non ha spec né interfaccia: HRP legge una pagina PRD per percorso. Se #139 definisce un tipo, HRP lo adotta.
6. Cyber Resilience Act: scadenze di segnalazione e obblighi per prodotti distribuiti: da verificare sul testo del Regolamento (UE) 2024/2847.
7. Formato esatto di `features.json` consigliato da Anthropic: la pagina (26/11/2025) raccomanda JSON, ma non fornisce misure d'effetto: da verificare se esistono misure indipendenti.
8. OpenAI «Why we no longer evaluate SWE-bench Verified» (citato dal rapporto): pagina non raggiunta in questo run (403), non usata come fonte.
9. FID (C25) non ha ancora una spec nel repo: il rimando in HRP-D4 si collega quando esisterà.
10. Proposta a EVA (L18), come riga L50: le prove che contano sono congelate e fuori dalla portata dell'autore; il verificatore non esegue mai la copia di lavoro dei test. HRP la usa con `IAcceptanceRunner` e il contratto fuori dal repo.

### Fonti

- Anthropic Engineering, «Effective harnesses for long-running agents», 26/11/2025 — decisioni HRP-D1, HRP-D2, S2 (file di avanzamento, lista funzioni JSON, script `init`, una funzione per sessione, prova end-to-end). È una raccomandazione dell'autore, senza misura d'effetto.
- METR, «Measuring the Impact of Early-2025 AI on Experienced Open-Source Developer Productivity» (arXiv 2507.09089), 2025 — rischio §8 e misura dell'efficacia (+19% di tempo contro un −24% atteso).
- METR, «Recent Frontier Models Are Reward Hacking», 05/06/2025 — HRP-D2 e HRP-S1 (verificatore fuori portata).
- MADR 4.0.0, 17/09/2024 (adr.github.io/madr) — HRP-D4 (sezioni Contesto, Opzioni, Esito).
- GitHub Spec Kit, documentazione, 2025-2026 — flusso Specify → Plan → Tasks → Implement → Converge; la pagina dichiara benefici senza misure, perciò è affermazione di venditore, non prova; usata solo come precedente di forma.
- Regolamento (UE) 2024/2847 (Cyber Resilience Act) — solo §8 e §10 punto 6, da verificare.

## 11. Punti aperti per l'owner

**HRP-Q1 (HRP-D1, da confermare) — Dove vive lo stato del progetto?**
A) Nel repo del progetto, in `.carlo/`, versionato: la ripresa funziona anche da un altro PC e da un altro modello.
B) Nella cartella dati di Carlo, fuori dal repo: il repo resta pulito ma lo stato si perde se Carlo cambia.
Risposta prevista: A, p=0.85.

**HRP-Q2 — Quando un progetto è troppo piccolo per il cantiere completo?**
A) Sotto una soglia (un solo file o meno di mezza giornata) bastano spec di una pagina e `progress.md`, senza ADR e lista funzioni.
B) Sempre il cantiere completo, per abitudine.
Risposta prevista: A, p=0.7.

**HRP-Q3 (HRP-D2, da confermare) — Chi può portare una funzione a «passa»?**
A) Solo il verificatore indipendente, con la prova che l'autore non può modificare.
B) L'autore, con la prova controllata a campione dopo.
Risposta prevista: A, p=0.9.

**HRP-Q4 (HRP-D4, da confermare) — Quali ADR approva l'owner?**
A) Solo le scelte irreversibili (spesa, dati di terzi, pubblicazione); le reversibili le prende Carlo e le annota, e la quota cresce con la fiducia (FID).
B) Tutti gli ADR, sempre.
Risposta prevista: A, p=0.75.

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — prima bozza (run HARNESS-PROGETTO-SPEC1) sulla base 30400024.
- 2026-11-03 — revisione di sicurezza: HRP-D7, HRP-S5-S9, test di manomissione, FID senza spec (§10 punto 9).
- 2026-11-03 — correzioni dalla revisione indipendente: riferimenti di riga, tipi di §3, test mancanti, fase 2 di HRP-10.
- 2026-11-03 — rev. 1 — correzioni del critico fresco G13 (HRP: test di accettazione congelati, progetto non classificato come Caveau, ripresa con ricevute, FollowUp con L1, InitAsync senza ADR, OwnerProof, firme delle classi).
- 2026-11-03 — rev. 1.1 — ricontrollo G13 (`AcceptanceTest` al posto di `RedFirstTest`, `AcceptanceRun` con conteggi, runner senza script del repo).
- 2026-11-03 — rev. 1.2 — LOW del secondo ricontrollo G13, applicati dal coordinatore.
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
