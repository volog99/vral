# AUTO-ESTENSIONE — BANCO: ingresso, classi, giudice, deriva e limiti delle estensioni di Carlo

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata rev 3.1 (BANCO) | Carlo (run AUTO-ESTENSIONE-SPEC1) |

Spec gemella: `docs/superpowers/specs/2026-11-03-auto-estensione-design.md` (NUCLEO, proprietaria di L36), con AES-D1, AES-D2, AES-D8, AES-D10; AES-01…-03, -06, -13, -14, -16,
-17, -20; AES-S1…-S3, -S6, -S9, -S10; AES-Q3, -Q7; tipi e interfacce di §3, vocabolari, flusso completo.

Nessun codice nuovo. Fonte: `docs/research/reports/Auto estensione di Carlo.md` (ramo `task/SPEC-MANCANTI`).
Come entra e come si giudica ciò che Carlo aggiunge a sé: l'ignoto si parcheggia, si propone come delta, si prova in
isolamento, lo giudica chi il candidato non tocca, si promuove secondo la fiducia, si sorveglia e si ritira. Stati,
registro, audit e rollback sono nella spec nucleo.

## Rapporti con codice e spec esistenti

**Confini.** Usa L36 (proprietà della spec nucleo). Righe lette: L33 (SCN promuove lezioni, playbook, prompt), L18
(EVA), L23 (memoria = P11), L19 (`ISignatureVerifier`), L24 (Kind), L1 (`IDrivingState`), L35 (`ISafetyAlertLane`,
mai usata), L10 (STP: `EmergencyStop`), L28 (OD1-OD13), L27 (note alle madri, §10). `AutonomyLedger` = STR ST-S4.

**Codice** (`scripts/ref.ps1`, base `f6981e95`; in `src/Ryzhuk.Assistant.Core/`, `SelfImprovement/` se non detto):
`ExperimentVerdict.cs:32-245`, `Compute` `:84` (nessuna compensazione), `:36` «ADVISORY ONLY», `BenchmarksTrust`
`:47` = `candidate_tree`; `ExperimentMeasurer.cs:143` `CodingTaskExperimentMeasurer`; `Memory/MemoryStore.cs:8-810`
(`SchemaVersion = 1` `:20`); `Storage/ToolStore.cs:6-187`.

**Sorelle** (per ID, mai ridefinite): RFC-033 §2.4, §7; ID §5.7, §5.8 (`task/CASA-SPEC1`); CER PC-12, PC-15, CER D4
(`task/CERVELLO-SPEC1`, L34); STR S2, S3, S7, ST-S4, ST-S6, §6, §7; OBI D5, FR-16; HD1-HD4; DOM-D6, DOM-13, DOM-14;
SMC-15, -17, -18, SMO-D4; MEN MC-08; RFC-008 §4.2. SCN, EVA senza spec (§10.1). **Catalogo** (`Spec mancanti di
Carlo per area.md`): #85 `CapabilityMap` (AES-21); #87 il cancello, estende EVA; #117 entra dal parcheggio come `Owner`.

## 1. Decisioni

| ID | Decisione | Fonte |
|---|---|---|
| AES-D3 | **Prima la forma più dichiarativa**: nota → attributo → tipo opzionale → voce di playbook o procedura tipizzata → skill di solo testo → strumento → codice; ogni proposta è un delta con un caso di valutazione. | Agent Skills in the Wild (2026); Anthropic Agent Skills (2025) |
| AES-D4 | **Inviluppo per classe dichiarato prima** (§3.2), con hash legato dall'approvazione. Analogia: modifiche «predeterminate» dell'AI Act. | Reg. (UE) 2024/1689 art. 43(4), 3(23); arXiv 2604.04604 (2026) |
| AES-D5 | **La provenienza decide l'ingresso**: solo `Owner` e `MeasuredOutcome` contano per la soglia; `Model`, `ThirdParty`, `Web` restano dati non fidati (RFC-033 §7). | MINJA (2025) |
| AES-D6 | **L'ignoto si parcheggia col suo nome**: niente scarto, niente creazione automatica di tipi o comportamenti. | Graphiti/Zep (2025) |
| AES-D7 | **Giudice indipendente.** L'autore non approva mai la propria estensione (DEC-005); il candidato non tocca il giudice. Falsi «passa» misurati con casi noti cattivi: sopra (1−τ)/2 il ritiro automatico non funziona e la classe perde le promozioni automatiche. τ = `JudgeTau` dell'inviluppo firmato, in (0,1), valore §10.4; il senso di τ in Ratchet è da verificare. | Ratchet (2026); DGM (2025) |
| AES-D9 | **Ritiro per contributo misurato**: contatori utile/dannosa per voce, `LibraryCap` per libreria; l'età non ritira nulla. | ACE (2025); Ratchet (2026) |

## 2. Requisiti

- **AES-04** Un input che nessun tipo noto aggancia (entità o arco senza tipo, correzione dell'owner senza regola, FR-16, errore REG, DOM-13, strumento mancante di STR) diventa un `ParkedItem` con prove e provenienza, visibile e auditato; il testo sta in P11 (L23) col `kind` di quarantena `extension.parked`, mai recuperato come fatto; nulla si scrive altrove prima di una promozione. La classe si ricava in modo deterministico dal titolare del bersaglio (`OwnerRef`, handler), mai da `ExtensionClassifier` o da un modello.
- **AES-05** Il job notturno raggruppa il parcheggio, il modello nomina solo i campioni centrali. Proposta solo con `MinInstances` istanze **e** `MinDistinctDays` giorni distinti di provenienza `Owner` o `MeasuredOutcome` (default 3 e 2, §10.4), altrimenti resta `Parked`; tetto di categorie per livello. Un `Fact` che porta istruzioni è rifiutato (controllo di contaminazione).
- **AES-07** Ogni `ExtensionProposal` porta i campi di §3 della spec nucleo (delta con hash, ipotesi, caso di valutazione, provenienza, prove, `EnvelopeHash`), con metrica e soglia scelte prima.
- **AES-08** La prova isolata non scrive mai ciò che l'host carica: codice e strumenti in cloni o nel laboratorio ST-S6, senza rete né segreti; prompt, regole e skill in replay ombra su episodi registrati e copia della memoria; schemi e vettori in sottofondo (PC-15).
- **AES-09** L'esame (`IExtensionJudge`) segue `ExperimentVerdict.Compute`: ogni condizione da sola, sicurezza mai scambiata con qualità, controlli di ID §5.8 mai forzati.
- **AES-10** Livello effettivo = minimo tra `PhaseMaxLevel`, livello di `extension.promote.<classe>` in `AutonomyLedger` (letto, mai scritto: ST-S4), modo globale (OBI D5) e giudice. Sopra «chiede» servono insieme `Judge` ∈ {`Deterministic`, `CrossFamily`}, famiglia del giudice ≠ famiglia dell'autore e `JudgeCanary` superato nell'epoca corrente; `CandidateTree` ⇒ sempre «chiede». `EmergencyStop.IsEngaged` (L10): AES-S9 (spec nucleo).
- **AES-11** Limiti per classe (§3.2) non scrivibili da Carlo: promozioni per 7 giorni, una sola versione fra `Trial` e `Active` per linea, raffreddamenti, `LibraryCap`.
- **AES-12** Dopo `Active` si apre la finestra (`WindowDays`, `WindowUses`); pulita ⇒ `Stable`. Le metriche di guardia di `ExtensionDriftMonitor` vengono solo da suite fisse di EVA, segnali deterministici di OBS o prove dell'owner, mai da output prodotto sotto il candidato. Regressione critica ⇒ `RollbackAsync` entro `MaxRollbackTime` (AES-13 spec nucleo).
- **AES-15** Contatori utile/dannosa solo da prove valide (STR §6.3; un «sì» dell'owner non conta). A `LibraryCap` si propone l'uscita della voce di contributo minore: per `Behaviour` e `Prompt` a SCN, che decide (L33, DOM-14) ed è anche l'attore di `Examined→Active`; per le altre classi secondo il livello (AES-10).
- **AES-18** Kind: proposte e approvazioni `Question`, rollback e avvisi `EarlyWarning`, riepilogo settimanale `Report`; `Access` = il più alto degli input (`AccessClass` di PRE). `EarlyWarning` (rollback) finché `IDrivingState.AllowsChannel` è falso si rimanda (L1); `Question` e `Report` solo alla sosta confermata (GUI-D7), anche con la voce ammessa (OD5). Mai `ISafetyAlertLane` (L35).
- **AES-19** `Tool` ed `ExternalLibrary` passano solo da STR §7 e SMC-15/17/18, firme con `ISignatureVerifier.VerifyAsync` (L19). Una skill con script diventa `Tool`.
- **AES-21** Fase 2: `CapabilityMap` (#85) misura affidabilità e costo per capacità (MC-08, EVA) e indica dove estendere; non cambia i livelli (come SPE D6).
- **AES-22** Fase 2: novità su embedding (distanza dal k-esimo vicino), soglia per spazio di vettori (PC-15), ricalibrata a ogni cambio di embedder; solo accoda.

## 3. Pezzi

Tipi e interfacce (`ParkedItem`, `ExtensionProposal`, `ExtensionEnvelope`, `IExtensionJudge`, `ExtensionVerdict`):
§3 della spec nucleo. Pezzi di questa spec: `NoveltyIntake`; `ExtensionLevelPolicy` (calcola il livello effettivo, AES-10); `ExtensionClassifier` (raggruppa e nomina, mai la
classe); `ExtensionRateLimiter`; `ExtensionDriftMonitor`; `JudgeCanary`.

### 3.1 Le 9 classi

| Classe | Forma (titolare) | Prova isolata | Giudice |
|---|---|---|---|
| `Fact` | nota atomica bitemporale (P11), senza istruzioni | provenienza, dedup, contaminazione | `Deterministic` |
| `Schema` | attributo, poi tipo opzionale additivo (`SqliteColumnMigration`) | migrazione su copia + ripristino (AGG, #77) | `Deterministic` + `Owner` |
| `Behaviour` | lezione, voce di playbook (DOM-D6), procedura tipizzata (HD1) | replay ombra, diff di comportamento (ID §5.7) | SCN + EVA (L33, L18) |
| `Prompt` | variante di prompt di un ruolo | canary di SCN | SCN + EVA, rif. CER PC-12 |
| `TextSkill` | `SKILL.md` con `name`/`description`, senza script | replay ombra + controlli ID §5.8 | EVA, `CrossFamily` in fase 2 |
| `Tool` | codice con contratto (STR §7) | laboratorio ST-S6 | altra famiglia, test nascosti |
| `ExternalLibrary` | voce di lockfile con integrità, consenso | sandbox STR S7 | SMC-17/18, firma L19 |
| `OwnCode` | commit in clone isolato | `CodingTaskExperimentMeasurer` | oggi `CandidateTree` ⇒ `Owner` (AES-20 spec nucleo) |
| `Model` | modello candidato | esame CER PC-12 | `CrossFamily` (di CER) |

La classe è quella del titolare del bersaglio (AES-04); ognuna, in particolare `Prompt`, `Behaviour` e `Model`,
tocca solo i suoi `AllowedTargets` (AES-S10 spec nucleo).

### 3.2 Inviluppo di fase 1 (default, tarabili solo dall'owner)

| Classe | Livello max fase 1 | Promozioni / 7 g | Raffreddamento promozione / rollback | Finestra | `LibraryCap` | Rollback auto |
|---|---|---|---|---|---|---|
| `Fact` | chiede finché §10.3 è aperto (solo `Owner`/`MeasuredOutcome`) | tetto, valore §10.4 | — | — | — | invalidazione bitemporale |
| `Schema` | chiede | 1 | 7 g / 14 g | 14 g | 5 tipi opzionali per livello | sì |
| `Behaviour` | chiede | 3 | 24 h / 7 g | 14 g o 20 usi | 200 voci per dominio | sì |
| `Prompt` | chiede | 1 per ruolo | 72 h / 7 g | 7 g o 50 usi | 3 varianti vive per ruolo | sì |
| `TextSkill` | chiede | 2 | 72 h / 7 g | 14 g o 20 usi | 50 | sì |
| `Tool`, `ExternalLibrary` | STR §6 | 1 | 7 g / 14 g | 20 usi (STR §7) | — | revoca (STR) |
| `OwnCode` | chiede | 1 | 7 g / 14 g | 14 g | — | sì (revert) |
| `Model` | come CER D4 | come CER | come CER | come CER | — | come CER D4 |

`MaxRollbackTime`: 15 minuti per i dati, revert al primo avvio per `OwnCode`, CER per `Model`. Valori di progetto (§10.4).

## 4. Flusso

Passi 1, 2, 4, 5 e 7 del flusso di §4 della spec nucleo: rileva (AES-04, AES-22), classifica (AES-05), prova
(AES-08), esame (AES-09, AES-10), deriva e potatura (AES-12, AES-15).

## 5. Difese

- **AES-S4** `ThirdParty` o `Web` non contano per soglia né contatori (MINJA).
- **AES-S5** `JudgeCanary`: casi noti cattivi a ogni giudice e a ogni epoca; falsi «passa» sopra (1−τ)/2 (τ = `JudgeTau`, AES-D7) ⇒ la classe torna a «chiede» ed `EarlyWarning`.
- **AES-S7** Nessun dato del caveau (C11) diventa caso di valutazione fuori dal suo compartimento (RFC-033 §2.4).
- **AES-S8** `SecretRedactor` e scansione dei marcatori su ogni delta testuale (ID §5.8): un segreto ⇒ `Rejected`.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Giudice assente o della famiglia vietata | resta `Trial`/`Examined`, `judge_required` |
| Limite di frequenza superato | `rate_limited`, attesa in `Examined` |

## 7. Test

Normativi, in `tests/Ryzhuk.Assistant.Tests/SelfImprovement/`, classe `<Nome>Tests` (con git o processi `Slow`):
- `NoveltyIntake`: UnclassifiedInput_ParkedFirst_NeverSilentWrite (AES-04/05), UnknownEdgeType_KeptWithName_NotDiscarded, ThirdPartyProvenance_NeverReachesThreshold, ClassFromOwnerRef_NotFromClassifier, FactCarryingInstructions_Rejected.
- `ExtensionJudge`: SafetyRegression_NotCompensatedByQuality, CandidateTreeJudge_CapsLevelAtAsk, FalsePassAboveBound_FreezesAutoPromotion (tasso > (1−τ)/2 con un `JudgeTau` dato).
- `ExtensionLevelPolicy`: EffectiveLevel_IsMinimumOfInputs.
- `ExtensionDriftMonitor`: FailedCanary_RollsBackToPreviousVersion (entro `MaxRollbackTime`), NonCriticalRegression_ProposesRetirement, ModelChange_ReopensWindow, GuardMetricFromCandidateOutput_Refused.
- `ExtensionRateLimiter`: PromotionInCooldown_Refused, LibraryAtCap_ProposesEviction_ScnDecidesBehaviour.
- `TextSkill`: SkillWithScript_RoutedToToolClass. `ExtensionMessages`: NeverUsesSafetyLane_ProposalDeferredUntilConfirmedStop.

Test di stati, registro, rollback e difese del nucleo: §7 della spec nucleo.

## 8. Rischi noti

- Un giudice locale piccolo può essere indulgente (AES-10, AES-S5).
- I rilevatori di novità su testo hanno molti falsi positivi: accodano soltanto.
- Soglie e tetti senza riferimenti pubblici; il replay ombra notturno pesa sulla RAM.
- Avvelenamento lento: regge solo se il tag di provenienza è corretto (§10.3).

## 9. Fasi

- **Fase 1 (dichiarata, soluzione semplice)**: parcheggio strutturale; soglie deterministiche; inviluppi §3.2; monitor
  deterministico; `Schema`, `Behaviour`, `Prompt`, `TextSkill`, `OwnCode` attivati dall'owner (ID §5.7); `Tool`,
  `ExternalLibrary`, `Model` nelle filiere STR, SMC, CER.
- **Fase 2 (stato dell'arte)**: AES-21, AES-22, giudice `CrossFamily` con prove segrete e canary, ritiro alla Ratchet,
  promozioni automatiche con avviso dove `AutonomyLedger` ha le prove, limiti che crescono con la fiducia (B in AES-Q5).
- **Fase 3**: per `OwnCode` dopo l'harness separato (Fase 3 della spec nucleo).

## 10. Da verificare prima del piano

1. SCN, EVA senza spec: giudice e canary dei prompt si allineano dopo (#42, #31, #87).
2. **RFC-008 §4.2** (r.110, r.144: `self_improve_stable` sempre `require_approval`) contraddice C25 e L29 (decise),
   qualunque sia AES-Q2: serve una nota datata nel canone (atto dell'owner). RFC-009 e RFC-020 non lette.
3. Chi scrive il tag di provenienza lungo la catena (chat, MU, strumenti) e come si prova; intanto `Fact` chiede.
4. Valori di §3.2, `MinInstances`, `MinDistinctDays`, `JudgeTau`, tetto di `Fact`: da un esperimento interno.
5. AI Act art. 43(4) e 3(23), da verificare su EUR-Lex: non si applica a Carlo (uso personale, non alto rischio, non sul
   mercato); se distribuito, un'automodifica fuori inviluppo **rischia** di essere «modifica sostanziale».
6. Limiti di CPU, RAM e rete davvero applicati al clone di `CodingTaskExperimentMeasurer`.
7. ID §5.7 («only the owner activates»): con B in AES-Q1 serve una nota in ID (L27).
8. Quanti casi noti cattivi per classe servono a stimare i falsi «passa»: metodo con EVA.

### Fonti

Dal rapporto, da verificare nel testo.
- Ratchet, arXiv 2605.22148 (2026; abstract letto il 2026-11-03): tetto C, soglia (1−τ)/2 ⇒ AES-D7,
  AES-D9, AES-S5.
- Agent Skills in the Wild, arXiv 2601.10338 (2026; abstract): script 2,12 volte più vulnerabili ⇒ AES-D3, AES-Q4;
  Anthropic, «Equipping agents for the real world with Agent Skills» (2025) ⇒ `TextSkill`.
- Zep/Graphiti, arXiv 2501.13956 (2025): bitemporale, tipi opzionali ⇒ AES-D6. ACE, arXiv 2510.04618
  (2025): playbook a delta ⇒ AES-D9. MINJA, arXiv 2503.03704 (2025) ⇒ AES-D5. DGM, arXiv 2505.22954 (2025; log
  falsificati, Appendice H) ⇒ AES-D7, AES-Q6.
- Reg. (UE) 2024/1689, art. 3(23) e 43(4); arXiv 2604.04604 (2026) ⇒ AES-D4.

## 11. Punti aperti per l'owner

- **AES-Q1 — Chi attiva una procedura o un comportamento appreso.** A: sempre l'owner, con un atto esplicito (oggi ID
  §5.7); più sicura contro l'avvelenamento, più lenta. B: da sola a soglia del miner di ABITUDINI (istanze e giorni
  distinti, provenienza owner o esito) dopo l'esame indipendente; l'owner riceve un avviso e la spegne con un tasto. **Raccomando** A in fase 1, poi B per le classi con prove in
  `AutonomyLedger` e giudice `CrossFamily`. Prevista B a regime, p=0.7.
- **AES-Q2 — Quanto in fretta salgono le classi ad alto impatto.** Tutte possono salire, anche `OwnCode` e
  `self_improve_stable` (C25, L29: nessuna zona chiusa); si parte da «chiede», un errore fa scendere di un livello, uno
  grave riporta a «chiede». A: come ora, le classi ad alto impatto chiedono più prove e un giudice indipendente. B: per
  `OwnCode`, `Tool` ed `ExternalLibrary` servono più prove valide **e**, per ogni livello sopra «chiede», uno scatto
  di fiducia con prova VER dell'owner; più lento, più difficile da ingannare. **Raccomando** A, con AES-S1 della spec nucleo (il
  candidato non è mai il proprio giudice). Prevista A, p=0.85.
- **AES-Q4 — Che forma prendono le estensioni comportamentali.** A: solo dati dichiarativi (procedure tipizzate,
  playbook, skill di solo testo); il codice solo dalla filiera STR. B: anche skill con script generati, dopo la
  revisione di ID §5.7; più potenti, più superficie d'attacco. **Raccomando** A: lo script resta possibile come `Tool`
  (AES-19) e i dati sopravvivono al cambio di modello. Prevista A, p=0.6.
- **AES-Q5 — Limiti di frequenza.** A: tetti fissi per classe (§3.2), cambiati solo dall'owner. B: tetti
  dalla fiducia della classe e dal budget d'attenzione dell'owner (tetto di domande di STR), crescono con le prove. **Raccomando** A in fase 1, B dalla
  fase 2. Prevista B a regime, p=0.65.
- **AES-Q6 — Da dove viene il giudice indipendente.** A: modello di altra famiglia più prove segrete (CER PC-12);
  più robusto contro il reward hacking, può costare un modello cloud o un secondo locale. B: solo prove deterministiche
  locali più l'owner; costo nullo, meno copertura, più domande. **Raccomando** A, con B come ripiego (la classe resta a
  «chiede»). Prevista A, p=0.7.

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|
| 2026-11-03 | owner | «Accetto le risposte previste» |

## Storico

- 2026-11-03 — prima stesura dal rapporto «Auto estensione di Carlo» (run AUTO-ESTENSIONE-SPEC1, base `f6981e95`):
  macchina a stati unica sulle 9 classi, inviluppi di fase 1, riga L36 proposta, 7 punti per l'owner.
- 2026-11-03 rev 2: applicati i 14 rilievi del critico (5 HIGH).
- 2026-11-03 · rev 3: divisa in NUCLEO e BANCO per il tetto di 30720 B (mai allegati)
- 2026-11-03 · rev 3.1: terzo giro del critico (7 punti) e ricontrollo del delta: AES-18 alla sosta confermata, `ExtensionLevelPolicy`, rimandi a rev 1.7.
