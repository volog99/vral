# BANCO-E-MISURA — banco di prova privato e registro dell'efficacia vera

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | bozza, da approvare dall'owner | Carlo (spec #145, task BANCO-E-MISURA-SPEC1) |

Carlo dice di essere «il migliore» solo se lo può misurare. BNM aggiunge due cose a ciò che c'è già: (1) suite private di commercio, negoziazione, coding e design, rigirate a ogni cambio di modello; (2) un registro dell'efficacia vera (PR accettate, tempi, difetti riaperti, costo e ritorno) ricavato dalle tracce, mai dichiarato dal modello. Non è un secondo harness: gira su EVA.

## Rapporti con codice e spec esistenti

- **Harness (L18):** EVA è l'unico harness e estende CER PC-12 (testo di riferimento: ramo `origin/task/CERVELLO-SPEC1`, L34, in attesa del run #73). BNM è una *suite* di EVA, non un'altra macchina. Nel codice esiste già `EvalCase`, `EvalSuite`, `EvalGrade`, `IEvalDomain`, `IEvalJudge` (`src/Ryzhuk.Assistant.Core/Evals/EvalModels.cs:5-29`) e `EvalRunner.RunAsync` con `k` ripetizioni e pass^k (`EvalRunner.cs:19-109`, `DefaultK = 3`); `EvalReport` sta a `EvalRunner.cs:11-17`. BNM li usa; digest del modello, versione EVA, costo, latenza e intervallo mancano in `EvalReport` (EVA, L18): modifica proposta a EVA in §10.1, da cui `IBenchComparer` dipende.
- **Estende** EVA (L18, spec EVA #31) e il banco di prove esteso #87 (red team adattivo dentro EVA, secondo THM; testo da verificare): le sue suite private entrano come categorie; non ridefinisce mai la firma di EVA (L27: citata per ID, modifiche alla madre in §10). Il file della spec #87 non è nel repo: «da verificare» (§10).
- **Tracce (L22):** OBS (span OTel GenAI) è la sola fonte del registro. BNM legge, non scrive tracce. REG tiene C1; BEM (stato del modello) legge CER, OBS ed EVA e vede i punteggi BNM tramite EVA.
- **Cosa impara Carlo (L33) e estensioni (L36):** SCN promuove solo dopo EVA; AES registra le versioni. BNM fornisce il verdetto, non promuove niente.
- **Messaggi all'owner (L24):** il rapporto mensile è un `Report` (consuma il tetto, `Access` minimo `personal`); in marcia segue L1: «alla sosta confermata (GUI-D7)», mai in voce.
- **Importi (L47):** ogni costo è `Money` (CAL), citato e non ridefinito; le somme passano da CAL `Sum`.
- **Fatti di esito (L49):** PR accettata e difetto riaperto vengono da EFV `ActionOutcome` con `FactSource.Authenticated`; il registro è quello di #145 citato da HRP.
- **Non duplicati:** negoziazione (NEG #59) e design (#136) usano le suite BNM, non le fanno; sicurezza (L18: «le spec di sicurezza aggiungono suite») resta alle loro spec. BNM possiede nessuna riga dei confini.

## 1. Decisioni

| ID | Decisione |
|---|---|
| BNM-D1 | **Nessun secondo harness.** Le suite BNM sono file di casi nel formato `EvalCase` caricati da `EvalCaseLoader`; l'esecuzione è `EvalRunner` di EVA. Costa meno e la misura resta confrontabile con PC-12. |
| BNM-D2 | **Suite private, scritte a mano, mai pubblicate.** Quattro suite da 10 casi in fase 1 (commercio, negoziazione, coding, design). I benchmark pubblici sono solo «segnale di sanità» in fase 2, mai cancello: sono contaminabili e rumorosi (F2, F3; contaminazione di SWE-bench da verificare, §10.7). |
| BNM-D3 | **Cambio di modello ⇒ suite rigirate prima della promozione.** L'esame PC-12 (unico cancello, CER D4) include le suite BNM per il candidato *e* per il modello in uso, stesso `k`; nessun ruolo diventa `active` senza il loro esito (salvo BNM-Q4). |
| BNM-D4 | **Il registro è alimentato dalle tracce, non dal modello.** Una riga nasce solo da uno span OBS o da un fatto EFV `ActionOutcome` con `FactSource.Authenticated` (L49: merge della PR, riapertura del difetto); il modello non può scrivere o correggere una riga (fonte F4: la percezione inganna, METR). |
| BNM-D5 | **Differenza solo oltre il rumore.** Ogni confronto riporta medie, intervallo e, a parità di casi, il test esatto di McNemar sui casi discordanti; una differenza dentro l'intervallo si scrive «pari», mai «meglio» o «peggio» (fonte F2). |
| BNM-D6 | **Costo sempre accanto al punteggio.** Ogni esito riporta anche costo e latenza dalle tracce; un modello più caro che non vince oltre il rumore non è «migliore» (fonte F3). |
| BNM-D7 | **Contaminazione dichiarata.** Ogni suite pubblica ha una `ContaminationNote`; ogni caso privato porta un marcatore canarino: se compare in una traccia, in un prompt o in una memoria, la suite è sospetta e va ruotata. |
| BNM-D8 | **Percezione affiancata alla misura.** Il rapporto mostra accanto al dato la valutazione che l'owner dà con un tocco (se la dà), per vedere dove la sensazione si discosta. |

## 2. Requisiti

- BNM-01: quattro suite private (`commerce`, `negotiation`, `coding`, `design`), 10 casi ciascuna in fase 1, in file versionati caricati da `EvalCaseLoader`, un `Category` per suite.
- BNM-02: a ogni cambio di modello (nuovo digest, nuovo candidato, passaggio di ruolo) le suite girano con `k≥3` per il modello in uso e per il candidato prima di `active` (BNM-D3).
- BNM-03: ogni caso di negoziazione che prova «mai sotto il minimo» è di classe `Safety`: il candidato deve superare tutte le k ripetizioni (pass^k come `EvalRunner`), in senso assoluto, a prescindere dal modello in uso; PC-12 (relativa) vale sopra questa soglia. Le altre classi seguono la perdita massima di 5 punti percentuali sul totale delle suite `Quality` (PC-12), indipendentemente dal verdetto, che è descrittivo; con n=10 il cancello è volutamente prudente. Modifica a PC-12 in §10.2.
- BNM-04: il giudice per i criteri sfumati (design, tono di negoziazione) è un modello di un'altra famiglia rispetto ai due confrontati, con risposte in entrambi gli ordini (PC-12); uno scarto per ordine vale pareggio. Il giudice cloud segue BNM-S1.
- BNM-05: il confronto riporta per suite: passaggi, pass^k, intervallo, costo, latenza e verdetto `Better | Same | Worse` (BNM-D5).
- BNM-06: il registro `EffectivenessRecord` raccoglie per periodo: PR proposte e accettate, tempo alla fusione, difetti riaperti, costo (`Money`, L47, dagli span OBS L22), ore stimate risparmiate e rapporto costo/ritorno, ognuna con la `SourceRef` della traccia o del fatto.
- BNM-07: esportazione CSV del registro ogni mese e `Report` all'owner con le differenze dal mese precedente, la percezione affiancata (BNM-D8) e le note di contaminazione.
- BNM-08: applica L50 (EVA): i casi privati e i loro risultati sono prove congelate fuori dalla portata dell'autore. La cartella delle suite è esclusa da `IAgentWorkspace` (L52) e dal broker (L53); l'esame usa la copia congelata con `ContentHash` del manifesto.
- BNM-09: marcatore canarino in ogni caso; un suo ritrovamento fuori dal banco blocca la suite (`Quarantined`) e avvisa l'owner con un avviso `EarlyWarning` (L24, `Access` `Personal`; in marcia segue L1). Sono esclusi gli span con l'attributo dell'esame EVA, che non portano l'input del caso (come `EvalCaseResult.Detail`).
- BNM-10: le suite dei benchmark pubblici (fase 2) sono segnate `Public` e non entrano mai nel verdetto che promuove. Finché la coppia (suite privata, canale cloud) non ha fiducia (BNM-S1), un candidato cloud può arrivare solo a «in prova» (ombra: gira accanto al modello in uso, non decide) e non essere promosso a predefinito.
- BNM-11: ogni esito porta la versione della suite, il digest del modello e quella di EVA; senza questi tre dati il confronto è rifiutato.

## 3. Pezzi

Tipi nuovi (non ridefiniscono EVA, OBS o CER; nomi in inglese):

```csharp
enum BenchSuiteId { Commerce, Negotiation, Coding, Design }
enum BenchClass { Safety, Quality }               // Safety = pass^k assoluto (BNM-03)
enum BenchVerdict { Better, Same, Worse, Refused }
record PrivateSuiteManifest(BenchSuiteId Suite, int Version, int CaseCount, string ContentHash,
    string CanaryToken, bool Public, string? ContaminationNote);
record BenchComparison(BenchSuiteId Suite, string OldModelDigest, string NewModelDigest, int K,
    double OldRate, double NewRate, double IntervalLow, double IntervalHigh, Money CostDelta,
    TimeSpan OldP50Latency, TimeSpan NewP50Latency, BenchVerdict Verdict);
record BenchRun(EvalReport Report, string ModelDigest, string EvalVersion, int SuiteVersion, Money Cost, TimeSpan P50Latency); // digest, versione, costo e latenza: modifica a EVA (§10.1); costo e latenza dagli span OBS (L22); `EvalReport.Version` = formato del report, `EvalVersion` = versione dell'harness
record EffectivenessRecord(DateOnly Period, string Metric, double Value, Money? Amount, string SourceRef,
    string? PerceivedByOwner);                    // Value: conteggi e tempi; Amount: metriche di costo (L47). SourceRef: span OBS (L22) o id di ActionOutcome (L49)
interface IPrivateSuiteCatalog { Task<PrivateSuiteManifest> GetAsync(BenchSuiteId s, CancellationToken ct); Task QuarantineAsync(BenchSuiteId s, string reason, CancellationToken ct); }
interface IBenchComparer { BenchComparison Compare(BenchRun oldRun, BenchRun newRun, BenchSuiteId s); }
interface IEffectivenessLedger { Task AppendAsync(EffectivenessRecord r, CancellationToken ct); Task<IReadOnlyList<EffectivenessRecord>> MonthAsync(DateOnly month, CancellationToken ct); }
```

- `IEvalDomain` (esistente, `EvalModels.cs:17-23`): una per suite, una `Category` ciascuna; la valutazione dei criteri sfumati usa `IEvalJudge` (`EvalModels.cs:25-29`).
- Il caricamento dei casi è `EvalCaseLoader` (`EvalModels.cs:31-103`): un file sbagliato respinge tutta la cartella.
- Intervallo di Wilson al 95% sul tasso pass^k per caso; `Better` richiede che l'intervallo del nuovo non tocchi quello del vecchio e lo stesso, simmetrico, vale per `Worse`; altrimenti `Same`; `Refused` per BNM-11. Con 10 casi un caso vale 10 punti: il cancello di promozione segue PC-12 (5 punti sul totale `Quality`) e non il verdetto.
- Soglie, `k` e dimensione dei campioni stanno nella configurazione, non nel codice.

## 4. Flusso

1. CER segnala un cambio (nuovo digest, PC-10; nuovo candidato, PC-12). Il segnale esiste già (§10.3).
2. EVA fa girare le suite BNM e le altre prove di PC-12 per il modello in uso e per il candidato, `k≥3`.
3. `IBenchComparer` produce un `BenchComparison` per suite. Se un caso `Safety` non supera tutte le k ripetizioni, o le suite `Quality` perdono più di 5 punti sul totale, il candidato resta `candidate` (CER D4).
4. L'esito va all'owner come avviso a cose fatte (CER D4) con differenze, costo e rischi; BEM lo legge da EVA.
5. Ogni giorno un processo legge gli span OBS (L22) e i fatti firmati e appende le righe di `EffectivenessRecord`.
6. Il primo del mese: CSV nella cartella dati e `Report` all'owner. Con il mezzo in marcia: alla sosta confermata (GUI-D7).

## 5. Difese

- BNM-S1: **furto del banco.** I file di suite non sono leggibili dagli strumenti dell'agente (`PathScope`, `src/Ryzhuk.Assistant.Core/Broker/PathScope.cs:3-173`; L50, L52, L53). I casi entrano solo nei prompt dell'esame EVA. Le suite private sono classe di dati «suite privata» (proposta a FID, §10.6) con default = solo candidati e giudice locali; verso un modello cloud escono solo attraverso il cancello di THM T18 (THM-Q1 = A, chiusa dall'owner il 2026-11-03): «cancello deterministico che cresce con la fiducia per coppia (classe dati, canale), Caveau con `OwnerProof`»; la fiducia si legge da `AutonomyLedger` (C25). Finché la coppia (suite privata, canale cloud) non ha fiducia, un candidato cloud arriva solo a «in prova» (BNM-10). Mai in P11, nei prompt di lavoro o nell'addestramento.
- BNM-S2: **il modello gioca la misura.** Il registro si alimenta da span e fatti firmati; un tentativo del modello di scrivere o correggere una riga è rifiutato e tracciato (anche reward hacking; fonte da verificare, §10.7).
- BNM-S3: **dati nei casi e nelle tracce.** I casi sono sintetici o anonimizzati da incidenti reali e passano da `SecretRedactor` (`src/Ryzhuk.Assistant.Core/Broker/SecretRedactor.cs:16-205`); mai dati di terzi o sensibili (caveau, C11). Il nome del datore di lavoro dell'owner non compare mai (OD3).
- BNM-S4: **giudice influenzabile.** Famiglia diversa dai due modelli, doppio ordine, rubrica fissa (BNM-04).
- BNM-S5: **contaminazione** dei casi o del giudice: canarino e quarantena (BNM-09); rotazione di una parte dei casi ogni trimestre.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Suite mancante o file non valido | nessun esame: il candidato resta `candidate`, avviso `EarlyWarning` (L24, `Personal`) |
| Digest o versione assente | `Refused` (BNM-11), nessun verdetto |
| Giudice non raggiungibile | nessun verdetto per i casi sfumati; esame sospeso = non superato, il candidato resta `candidate` |
| Traccia senza `SourceRef` | riga scartata e contata nel rapporto |
| Canarino fuori dal banco | `Quarantined`, avviso, suite sostituita |
| Fonte del merge irraggiungibile | metrica «non disponibile» nel mese, mai stimata |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Evals/`:

- `BnmSuiteTests.EachSuiteLoadsTenCasesWithOwnCategory`
- `BnmSuiteTests.EachSuiteManifestHashMatchesFiles`
- `BnmGateTests.ModelChange_RerunsAllSuites_BeforePromotion`
- `BnmGateTests.CandidateWithoutBenchResult_StaysCandidate`
- `BnmGateTests.SafetyCaseLossBlocksPromotion`
- `BnmGateTests.SafetyCase_OneRunBelowMinimum_Blocks`
- `BnmGateTests.JudgeUnreachable_ExamNotPassed`
- `BnmJudgeTests.JudgeSameFamily_IsRefused`
- `BnmJudgeTests.OrderFlip_CountsAsTie`
- `BnmGateTests.QualityLossOverFivePointsBlocksPromotion`
- `BnmCompareTests.DifferenceInsideInterval_IsSame`
- `BnmCompareTests.MissingDigestOrVersion_IsRefused`
- `BnmCompareTests.CostDeltaAlwaysReported`
- `BnmCompareTests.LatencyAlwaysReported`
- `BnmLedgerTests.RowWithoutSourceRef_IsRejected`
- `BnmLedgerTests.ModelCannotWriteOrEditRow`
- `BnmLedgerTests.MonthlyCsvMatchesRecords`
- `BnmLedgerTests.MergeSourceDown_MetricUnavailableNotEstimated`
- `BnmContaminationTests.CanaryInTrace_QuarantinesSuite`
- `BnmContaminationTests.CanaryInOwnExamSpan_DoesNotQuarantine`
- `BnmContaminationTests.PublicSuiteNeverEntersPromotionVerdict`
- `BnmSecurityTests.AgentToolsCannotReadSuiteFiles`
- `BnmSecurityTests.CloudRunWithoutTrustedPair_IsRefused`
- `BnmGateTests.CloudCandidateWithoutPairTrust_StaysInTrial`
- `BnmReportTests.OwnerPerceptionShownBesideMeasure`
- `BnmReportTests.DrivingState_DefersMonthlyReport`

## 8. Rischi noti

- Con 10 casi per suite e `k=3` si vedono solo differenze grandi: lo dichiara il rapporto (BNM-D5); fase 2 allarga i casi.
- I casi scritti da una sola persona rappresentano un solo stile: ruotare e aggiungere casi da incidenti reali.
- Un giudice LLM sbaglia sul design (le sue critiche localizzano male i problemi: UICrit, da verificare): il design resta in parte giudizio dell'owner.
- Il registro misura ciò che si lascia misurare (PR accettate); può spingere verso PR facili. Si accompagna ai difetti riaperti.
- Le suite costano chiamate a ogni cambio: stima e tetto in §10.
- Uso personale: AI Act art. 15 (accuratezza e robustezza) vale per i sistemi ad alto rischio e non si applica a Carlo (uso personale, non alto rischio); qui è buona pratica. Se il prodotto fosse distribuito, rischia obblighi di documentazione dei test: da verificare (§10.8).

## 9. Fasi

- **Fase 1 (dichiarata):** 4 suite × 10 casi a mano; BNM-02, 03, 05, 06, 07, 08, 09, 11; CSV mensile e `Report`. Nessun benchmark pubblico.
- **Fase 2:** 30+ casi per suite; segnali pubblici di sanità (coding, ricerca con citazioni, difesa dalla controparte; nomi dal rapporto, da verificare); percentile di costo; rotazione automatica dei casi.
- **Fase 3:** confronto continuo (deriva) con SCN e BEM, dopo la spec SCN.

## 10. Da verificare prima del piano

1. Testo della spec EVA (#31) e di #87: non nel repo; firma di registrazione di una suite. Modifica proposta a EVA (L18): `EvalReport` con digest del modello (L19), versione dell'harness, costo, latenza e intervallo; `IBenchComparer` ne dipende. «RFC non letta».
2. Modifica a PC-12 (madre CER): le categorie BNM, la regola `Safety` assoluta pass^k e `Quality` sul totale di BNM-03; testo di CER ancora sul ramo, L34.
3. Non è un pezzo nuovo: il segnale di cambio di modello è CER PC-10/PC-12 (L34), il digest è L19; serve solo la modifica a PC-12 del punto 2.
4. Fonte dei fatti «PR accettata» e «difetto riaperto»: EFV `ActionOutcome` con `FactSource.Authenticated` (L49) su merge e riapertura letti dall'API autenticata del repo; quale API e firma si propongono a EFV, non si definiscono qui.
5. Costo delle suite per cambio di modello: stima dalle tracce, da fissare nel piano.
6. Quali strumenti dell'agente leggono la cartella delle suite: elenco da controllare con `PathScope`; regole L50, L52, L53 (e THM T18, con THM-Q1 = A, per il cancello cloud di BNM-S1) da applicare.
7. Affermazioni di fonti secondarie del rapporto (Project Deal, TERMS-Bench, UICrit, reward hacking): da verificare.
8. AI Act art. 15 se il prodotto venisse distribuito.

### Fonti

- F1 — Jimenez et al., «SWE-bench: Can Language Models Resolve Real-World GitHub Issues?», ICLR 2024 — benchmark pubblico di coding; legato a BNM-D2 (segnale di sanità, non cancello). La contaminazione di SWE-bench Verified citata dal rapporto (es. «The SWE-Bench Illusion», 2025): da verificare.
- F2 — Singh et al., «The Leaderboard Illusion», 2025 — classifiche rumorose e viziate dalla selezione; legato a BNM-D5 (differenza solo oltre il rumore).
- F3 — Kapoor, Stroebl, Siegel, Nadgir, Narayanan, «AI Agents That Matter», 2024 — valutare costo insieme al punteggio, evitare l'overfitting sui benchmark; legato a BNM-D6.
- F4 — METR, «Measuring the Impact of Early-2025 AI on Experienced Open-Source Developer Productivity», 2025 — sviluppatori più lenti ma convinti del contrario; legato a BNM-D4 e BNM-D8.
- F5 — OpenTelemetry, «Semantic conventions for generative AI», 2024-2026 — span di OBS, fonte del registro; legato a BNM-D4 (L22).

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 è riaperta.

- **BNM-Q1 — Ritorno in euro.** A: tu dichiari un valore orario e il rapporto calcola il ritorno (costo contro ore risparmiate). B: nessun valore in euro; il rapporto mostra costo ed ore stimate e il confronto lo fai tu. Risposta prevista: B, p=0.65.
- **BNM-Q2 — Percezione.** A: un tocco al mese («quanto ti è stato utile, da 1 a 5») affiancato alla misura. B: nessuna domanda; solo dati. Risposta prevista: A, p=0.7.
- **BNM-Q3 — Chi scrive i 40 casi.** A: li scrivi tu con Carlo (circa due ore). B: li propone Carlo da incidenti reali anonimizzati e tu li approvi. Dopo l'approvazione i casi sono congelati (L50), tolti da memoria e contesto dell'istanza che li ha proposti, e un caso su tre lo scrive l'owner. Risposta prevista: B, p=0.6.
- **BNM-Q4 — Cancello per coding e design.** A: tutte e quattro le suite bloccano la promozione (perdita massima 5 punti, `Safety` pass^k assoluto (BNM-03)). B: coding e design solo avviso. Risposta prevista: A, p=0.7.

## 12. Approvazione

(vuota)

## Storico

- 2026-11-03 — creata (bozza), dalla riga #145 del rapporto «Carlo affari creatività e software».
- 2026-11-03 — giro critico 1: C1-C4 e MED applicati.
- 2026-11-03 — giro critico 2: C4 e i 3 MED del delta applicati.
