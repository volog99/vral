# Specchio: metacognizione di Carlo nel prodotto — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (coordinatore), run cloud SPECCHIO-SPEC1 |

Nessun codice nuovo. Uno **specchio** per Carlo: guarda il lavoro prima di consegnarlo e registra gli errori con la causa
vera (autosservazione, incidenti, cancello di soddisfazione, calibrazione, critico fresco). Porta in C# i prototipi
`soddisfazione.py` e `autocritica.py` (skill carlo, `C:\Users\volob\.claude\skills\carlo\`, fuori dal repo; §10.1).

Onestà sugli analoghi (vincolo 2): «soddisfazione» e «autocritica» sono nomi di comodo per controlli misurabili; Carlo
non dichiara mai colpa, orgoglio, coscienza o emozioni.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (`scripts/ref.ps1`, 2026-11-02):

| Simbolo | Dove | Uso qui |
|---|---|---|
| `CompletionVerifier.Verify`, `CompletionDecision` | `src/Ryzhuk.Assistant.Core/Evals/CompletionVerifier.cs:30-74`, record `:8-9` | «Prove» = 2 solo con `Allowed` (QA1c); bersaglio oggettivo della calibrazione (D6). |
| `AuditLedger.Write` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894`, `Write` `:73` | Modello della catena con chiave; una riga d'audit per verdetto. |
| `MissionRunner` | `src/Ryzhuk.Assistant.Core/Missions/MissionRunner.cs:17-1469` | Esiti tipizzati dei passi (`FailureFingerprint`). |
| `OwnerRuleService.Propose`, `OwnerRule` | `src/Ryzhuk.Assistant.Core/OwnerRules/OwnerRuleService.cs:31`, `OwnerRuleModels.cs:63-77` | Rimedio «regola» = proposta, mai attiva per mano di Carlo. |
| `AssistantEventBus` | `src/Ryzhuk.Assistant.Core/Runtime/AssistantEventBus.cs:7-178` | Eventi letti dall'autosservazione. |
| `EvalRunner` | `src/Ryzhuk.Assistant.Core/Evals/EvalRunner.cs:19-109` | Rimedio «caso eval» nel banco (`evals/cases`). |

`ref.ps1` non trova `Incident`, `Satisfaction`, `Critic`, `SelfTrust`, `Lesson`: il resto è nuovo.

**Confini** (`docs/research/briefs/UMANO-confini.md`, vincolanti): C1, C2, C9, C15, C17. **Proprietario** del registro
errori è CASA (C1); SPECCHIO è proprietario di `FailureFingerprint` e del RetryLoop (C9), che STATI legge.

**Spec sorelle** (progetto, non prova):

- **Registro azioni ed errori** (`origin/task/CASA-SPEC1`, `2026-10-31-registro-azioni-errori-design.md`, approvata):
  §2.2 voce (`firma`, `costo`, `causa`, `protezione` con `prova_rossa`, `stato`), §2.4 protezioni e `ricaduto`.
  **Unico registro degli errori**: `IncidentLog` lo estende (D4).
- **Memoria P11** (§4.2): la lezione è un record `lesson`; l'incidente ne cita l'id (C2).
- **Fiducia** (`task/FIDUCIA-SPEC1`, approvata): §3.7 `SelfTrust` (il calcolo sta lì; qui solo le previsioni su di sé,
  D6); §5.7 Riparazione («cosa cambia», D7); §13.3 previsioni sulle entità, non duplicate.
- **Obiettivi** (`task/OBIETTIVI-SPEC1`, approvata): FR-15 stime, non rifatte; FR-16 traguardo fallito con costo = voce
  CASA (`Estimate` o `Process`) con la lezione P11 citata (C1, C2).
- **Mente** (`task/MENTE-SPEC1`): MC-01 `critique`; MC-04/05 unico giro di critica in fase 1; MC-08 `SelfModel` (si
  legge); MC-10 prima persona solo con misura.
- **Cervello** (`task/CERVELLO-SPEC1` §3): il router sceglie il critico; qui solo «famiglia diversa».
- **Stati interni**: `Uncertainty` legge `ICompetenceView`; `BlockPressure` legge `IFailureFingerprintReader`, senza
  detector proprio (C9); qui vale STATI D8 (diniego ≠ fallimento). `OutcomeSatisfaction` è uno stato, il cancello no.
- **Equilibrio** (`ISycophancyMeter`): l'anti-piaggeria è lì; qui solo `Tone` e l'obiezione «sto compiacendo?».

## 1. Decisioni (da confermare)

| Id | Decisione | Fonte |
|---|---|---|
| D1 | **Il cancello è codice deterministico.** Il modello propone i punteggi con i riferimenti alle prove; il codice applica i tetti, somma e decide. Cinque criteri da 0 a 2: risposta, prove, completezza, avanguardia, firma. **CONSEGNA se il totale è almeno 9, nessun criterio vale 0 e c'è una base valida (SP-18).** | `soddisfazione.py`; *Large Language Models Cannot Self-Correct Reasoning Yet* (Huang et al., 2023, arXiv 2310.01798): senza segnale esterno l'autocorrezione non migliora. |
| D2 | **Obiezioni obbligatorie.** Almeno 3 obiezioni «o => r» per consegna; una senza risposta resta aperta, è dichiarata all'owner e limita la completezza a 1 (un 2 si rifiuta). | `soddisfazione.py` |
| D3 | **Critico fresco.** Contesto nuovo: vede richiesta, prodotto e riferimenti alle prove, mai ipotesi, bozze o ragionamento dell'autore; se il router ne ha uno, di un'altra famiglia. **Firma 2 solo con il critico fresco**; l'autocritica vale al massimo 1. | *LLM Evaluators Recognize and Favor Their Own Generations* (Panickssery et al., NeurIPS 2024); *Reasoning Models Don't Always Say What They Think* (Anthropic, 2025, arXiv 2505.05410): il ragionamento scritto non è una prova, il critico non lo riceve. |
| D4 | **Un solo registro, quello di CASA (C1).** `IncidentLog` estende la voce CASA §2.2 con: scivoloni senza costo (`costo` assente, come `autocritica.py`), gli otto tipi, la giustificazione con il controllo **causa ≠ giustificazione** (meccanismo «ho chiuso senza il test» ≠ motivo «sembrava banale»), la `CauseKey` (= `firma` CASA). | `autocritica.py`; CASA §2.2; *Reflexion* (Shinn et al., NeurIPS 2023): le lezioni aiutano solo con etichette esterne (Huang 2023): l'incidente nasce da un esito reale. |
| D5 | **Rimedio strutturale = `protezione` CASA** (scala §2.4: blocco, test, script, template, regola) più la proposta di regola (`OwnerRuleService.Propose`) e il caso eval. «Starò più attento» è una promessa, non un rimedio (CASA §2.4). **Un incidente RICORRENTE senza rimedio strutturale è un allarme.** | `autocritica.py`; fascicolo §7 citato in OBIETTIVI FR-16 («fare in modo da non commetterlo mai più») |
| D6 | **Calibrazione su un bersaglio oggettivo.** Prima di ogni consegna due previsioni su di sé: (a) **oggettiva**, `CompletionVerifier.Verify` dà `Allowed` e i test restano verdi a 7 giorni; (b) l'owner accetta senza correggere. Brier di `SelfTrust` (FIDUCIA §3.7) e fiducia detta all'owner usano solo (a); (b) misura il gradimento (piaggeria se usata da sola) e si mostra a parte. | FIDUCIA §3.7 («mai dalla fiducia dichiarata dal modello»); *Expanding on sycophancy* (OpenAI, 2025): premiare il pollice in su ha alimentato la piaggeria |
| D7 | **Autosservazione deterministica.** Rilevatori senza AI su eventi e audit propongono candidati; il modello scrive solo causa e rimedio. Un errore trovato da Carlo prima dell'owner gli viene detto. | FIDUCIA §5.7; *LLM Critics Help Catch LLM Bugs* (McAleese et al., 2024, arXiv 2407.00215): i critici inventano anche errori, quindi un rilievo diventa incidente solo con una prova. |
| D8 | **Indipendenza dal modello.** Registro, cancello, previsioni e soglie nel prodotto (C#, SQLite); il critico passa dalla porta (CERVELLO §3). | brief comune, vincolo 4 |
| D9 | **Autonomia.** Nessuna zona «chiede sempre». Un allarme impone il critico fresco nel dominio finché il rimedio non è verificato, più una prova negativa per `SelfTrust`; i livelli li cambia solo FIDUCIA o STRUMENTI. | brief comune, vincolo 6 |
| D10 | **Mai cancellare.** Un incidente si chiude solo come `prevenuto` CASA, con la `prova_rossa` (rosso sul comportamento vecchio, poi verde); una ripetizione lo porta a `ricaduto` (CASA §2.4). | OBIETTIVI D12; CASA §2.4 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| SP-01 | Il cancello si applica a ogni consegna: rapporti, spec, piani, risultati di missione, codice, risposte di classe B1-B3 (MENTE MC-02). La chat di classe B0 resta fuori (FP1). |
| SP-02 | Punteggi interi 0..2. Il codice rifiuta valori fuori intervallo, criteri doppi o mancanti. |
| SP-03 | «Prove» = 2 solo se `CompletionVerifier.Verify` restituisce `Allowed` su prove di tipo produzione; altrimenti al massimo 1. |
| SP-04 | Obiezione aperta e «completezza» 2: input rifiutato (`Rework`, `completeness_over_cap`, come `soddisfazione.py:72-73`); la completezza resta al massimo 1. Meno di 3 obiezioni: `Rework`, `too_few_objections`. |
| SP-05 | «Firma» = 2 solo con un `CriticVerdict` passato, prodotto da un critico che non ha visto il ragionamento. Senza critico, con un verdetto non passato o con un critico della stessa famiglia dell'autore (che un'altra famiglia esista o no): al massimo 1. |
| SP-06 | Esiti come `soddisfazione.py`: `Deliver` (CONSEGNA, totale ≥ 9, nessuno 0); `Rework` (LAVORA: **non si consegna**, si migliora); `Blocked` (BLOCCATO: motivo di blocco dichiarato, oppure tentativi o scadenza dura MC-03 esauriti). `Blocked` va all'owner come «bloccato» con `Missing` e cosa servirebbe per il 9, **mai come risultato** (FP5). Sotto 10 senza `Missing` di ≥ 10 caratteri: `Rework`, codice `missing_required`. Uscite CLI 0, 2, 3. |
| SP-07 | Ogni verdetto del cancello lascia una riga d'audit con totale, punteggi e codice. Il testo del prodotto non entra nell'audit. |
| SP-08 | Le voci passano dalla catena del registro CASA (solo aggiunte; «una riga alterata o tolta fa fallire la verifica», CASA §5). Estensione proposta a CASA: HMAC-SHA256 con chiave e ancora come `AuditLedger`; `UPDATE` e `DELETE` rifiutati. Catena rotta o coda troncata: sola lettura, e `Append`, chiusura e `RecurrenceDetector` si fermano finché l'owner non decide. |
| SP-09 | Una riga d'incidente richiede tipo, fatto, causa, giustificazione e chiave di causa. Causa e giustificazione normalizzate devono differire, con somiglianza sotto la soglia (valore da verificare, §10). Un testo rifiutato non cancella il candidato: la riga si scrive col testo del rilevatore e causa «da scrivere». |
| SP-10 | RICORRENTE (C9) = (a) lo **stesso tipo** almeno 2 volte in 14 giorni, a qualunque chiave (come `autocritica.py osserva`); oppure (b) stessa `CauseKey` 2 volte in 30 giorni; oppure (c) stesso rilevatore, tipo e dominio 2 volte in 30 giorni. (a) e (c) non dipendono dal modello. RICORRENTE la cui ultima voce non ha un rimedio strutturale verificato: allarme (D5, D9). RICORRENTE ha una finestra; `ricaduto` (CASA §2.4) scatta alla seconda occorrenza, senza finestra. |
| SP-11 | Il rimedio `Promise` non chiude mai un incidente. «Verificato» lo calcola il codice: `protezione` CASA con `prova_rossa` (test o caso eval, rosso sul vecchio comportamento), oppure una regola dell'owner **attiva** (`OwnerRuleService`). Una proposta non attivata o una regola revocata non vale e l'allarme si riapre. |
| SP-12 | Una previsione su di sé (D6) si scrive prima della consegna, con dominio e probabilità in (0, 1). Una previsione scritta dopo l'esito è rifiutata. |
| SP-13 | La fiducia in frase segue MC-10: numero, finestra, campione. Nessuna parola di sentimento («mi vergogno», «sono orgoglioso»). |
| SP-14 | I dati del caveau non entrano nel testo dell'incidente né nel pacchetto del critico: si cita un riferimento, mai il contenuto (brief comune, vincolo 7). |
| SP-15 | Il testo libero passa dalla redazione dei segreti dell'`AuditLedger` e dal filtro del caveau prima di `Append`; un segreto non redigibile fa rifiutare la riga (fail-closed). La cancellazione chiesta dall'owner scrive una riga di oscuramento, non cancella righe (piano, §10). |
| SP-16 | `FailureFingerprint` nasce solo da risultati tipizzati (codice d'errore del passo, componente), mai da testo. Un diniego (STATI D8) non è un fallimento: non entra nel conteggio del RetryLoop. `IFailureFingerprintReader` è l'unica fonte del conteggio per STATI `BlockPressure` (C9). |
| SP-17 | Un incidente con una lezione cita l'id del record P11 `lesson` (`LessonRef`), mai una copia del testo (C2). |
| SP-18 | `Deliver` richiede `Baseline` = «percorso :: cosa fissa» (R20, come `soddisfazione.py --base`): il `GateRunner` controlla che il file esista e che la descrizione non sia vuota; altrimenti `Rework`, `missing_baseline`. |

## 3. Pezzi

Namespace proposto `Ryzhuk.Assistant.Core.Mirror`.

**Cancello (`soddisfazione.py` → C#).** risposta, prove, completezza, avanguardia, firma → `GateCriterion.Answer`,
`Evidence`, `Completeness`, `StateOfArt`, `Signature`; soglia 9 → `Threshold`; ≥ 3 obiezioni → `MinObjections`;
«o => r» → `Objection(Text, Reply)`; CONSEGNA / LAVORA / BLOCCATO (exit 0/2/3) → `GateOutcome.Deliver` / `Rework` /
`Blocked`; `--manca` (obbligatorio sotto 10) e `--bloccato` → `GateInput.Missing`, `BlockedReason`.

```csharp
public enum GateCriterion { Answer, Evidence, Completeness, StateOfArt, Signature }
public sealed record CriterionScore(GateCriterion Criterion, int Score, IReadOnlyList<string> EvidenceRefs);
public enum ObjectionSource { Self, FreshCritic, Owner }
public sealed record Objection(string Text, string? Reply, ObjectionSource Source); // Reply null = aperta
public sealed record CriticPacket(string Request, string Deliverable, IReadOnlyList<string> EvidenceRefs); // nessun campo per il ragionamento
public sealed record CriticVerdict(string CriticFamily, string AuthorFamily, string PacketDigest, bool Passed,
    IReadOnlyList<Objection> Objections);
public interface IFreshCritic { Task<CriticVerdict> ReviewAsync(CriticPacket packet, CancellationToken ct); }
public sealed record GateInput(string DeliveryId, IReadOnlyList<CriterionScore> Proposed, IReadOnlyList<Objection> Objections,
    IReadOnlyList<CompletionEvidence> Evidence, CriticVerdict? Critic, string DeliverableDigest, string AuthorFamily,
    bool OtherFamilyAvailable, int Attempt, bool HardDeadlineHit, string? Missing, string? BlockedReason,
    string? Baseline); // famiglie dal router; Baseline: SP-18
public enum GateOutcome { Deliver, Rework, Blocked } // 0 / 2 / 3 come soddisfazione.py
public sealed record GateDecision(GateOutcome Outcome, int Total, IReadOnlyList<CriterionScore> Applied, string ReasonCode);
public static class SatisfactionGate
{
    public const int Threshold = 9; public const int MinObjections = 3; public const int MaxAttempts = 3; // tentativi: da verificare
    public static GateDecision Evaluate(GateInput input); // puro, deterministico, non lancia; fail-closed come CompletionVerifier
}
public sealed class GateRunner // chiama Evaluate, poi scrive l'audit (SP-07) con AuditLedger; senza riga d'audit l'esito è al più Rework
{
    public GateRunner(AuditLedger audit, TimeProvider time);
    public GateDecision Run(GateInput input);
}
```

`Evaluate` applica i tetti in quest'ordine: intervallo (SP-02), prove (SP-03), obiezioni aperte (SP-04), firma (SP-05).
Poi somma, controlla `Missing` sotto 10 e decide (SP-06); `BlockedReason` non vuoto dà sempre `Blocked`. `ReasonCode` è
un codice fisso, mai testo del prodotto. `CompletionEvidence` è il record esistente (`CompletionVerifier.cs:6`).
`PacketDigest` = sha256 della forma canonica del `CriticPacket` (UTF-8, LF, riferimenti ordinati), confrontato con
`DeliverableDigest` del prodotto attuale: se differiscono, la firma cade a 1.

**Registro degli incidenti (`autocritica.py` → C#, estensione della voce CASA §2.2).** iniziativa, fretta, omissione,
verifica, stima, spreco, processo, tono → `IncidentKind`; causa ≠ giustificazione → `IncidentLog.Append` rifiuta con
`cause_equals_justification`; RICORRENTE → `RecurrenceDetector` → `RecurrenceAlarm`.

```csharp
public enum IncidentKind { Initiative, Haste, Omission, Verification, Estimate, Waste, Process, Tone }
public enum IncidentDetection { Self, Monitor, Critic, Owner }
public enum RemedyKind { OwnerRuleProposal, EvalCase, Test, GateCheck, Script, Promise }
public sealed record Remedy(RemedyKind Kind, string Ref); // Promise: mai strutturale
public interface IRemedyVerifier { bool IsVerified(Remedy r); } // SP-11: calcolato dal codice a ogni scansione
public sealed record IncidentRecord(string CasaEntryId, DateTimeOffset At, IncidentKind Kind, string Domain, string What,
    string Cause, string Justification, string CauseKey /* = firma CASA */, IncidentDetection DetectedBy, Remedy? Remedy,
    string? LessonRef /* id P11 lesson, C2 */, bool CostFree);
public sealed class IncidentLog      // adattatore del registro CASA: Append, AttachRemedy (nuova riga), ReadByKey; nessun deposito proprio
public sealed record RecurrenceAlarm(IncidentKind Kind, string CauseKey, int Count, string WindowLabel);
public sealed class RecurrenceDetector { public IReadOnlyList<RecurrenceAlarm> Scan(IReadOnlyList<IncidentRecord> window); }
public enum FailureKind { Technical, Denial }  // STATI D8: un diniego non è un fallimento
public sealed record FailureFingerprint(string StepId, string ErrorCode, string Component); // solo da esiti tipizzati (SP-16)
public sealed record FailureStreak(string StepId, FailureFingerprint? Last, int SameInARow, int TechnicalTotal, int Denials);
public interface IFailureFingerprintReader { FailureStreak Current(string stepId); } // letto da STATI BlockPressure (C9)
```

`CauseKey` è corta e normalizzata (es. `no-test-before-done`), da una lista che cresce; una chiave nuova entra solo dopo
il critico (fase 5; prima `unreviewed`).

**Autosservazione, calibrazione, competenza**

```csharp
public sealed record IncidentCandidate(IncidentKind Kind, string Domain, string What, string SourceRef, IncidentDetection DetectedBy);
public interface ISelfObservationDetector { IEnumerable<IncidentCandidate> Inspect(AssistantEventSnapshot events); } // nome dello snapshot da verificare
public sealed class SelfObserver     // esegue i rilevatori, scarta i doppioni per SourceRef
public sealed record SelfForecast(string Id, string DeliveryId, string Domain, double PVerified, double PAccepted, DateTimeOffset At);
public sealed record SelfForecastOutcome(string ForecastId, bool VerifierAllowedAndTestsGreen, bool AcceptedWithoutCorrection, DateTimeOffset At);
public interface ISelfForecastSink { void Record(SelfForecast f); void Resolve(SelfForecastOutcome o); } // scrive prove per SelfTrust
public interface ICompetenceView { double? LowerBound(string domain); } // da SelfTrust; null = «non so» (consumata da STATI D4)
```

Rilevatori della fase 1, tutti senza AI:
- `DoneWithoutPassingCheck`: «fatto» dichiarato senza `CompletionDecision.Allowed` (tipo `Verification`);
- `RedAfterDone`: test rosso dopo una consegna (`Haste`);
- `OwnerCorrection`: correzione registrata (tipo scelto con l'owner nel testo; `Owner`);
- `BudgetOverrun`: costo o tempo oltre la stima di più del doppio (`Estimate`, soglia come OBIETTIVI §6);
- `RetryLoop`: `FailureStreak.SameInARow` ≥ 2 sullo stesso passo, dinieghi esclusi (`Waste`, SP-16);
- `GateBlocked`: un `Blocked` per tentativi esauriti (`Process`).

## 4. Flusso

1. **Prima della consegna.** Prodotto, prove, almeno 3 obiezioni e la `SelfForecast` (SP-12).
2. **Critico fresco.** `CriticPacket` solo da richiesta, prodotto e riferimenti; il router sceglie un'altra famiglia se
   c'è. Il verdetto va sulla lavagna come `critique` (MC-01), le obiezioni si aggiungono.
3. **Cancello.** `GateRunner.Run`: `SatisfactionGate.Evaluate` (puro) decide, poi il runner scrive l'audit (SP-07).
   - `Rework`: l'autore risponde alle obiezioni aperte o aggiunge prove, poi riparte da 2.
   - `Blocked`: all'owner come «bloccato» con `Missing` e cosa serve (SP-06).
   - `Deliver`: consegna con la fiducia ricalibrata (D6) e le obiezioni rimaste aperte.
4. **Dopo la consegna.** Esito di `CompletionVerifier.Verify` e dei test (bersaglio oggettivo), più accettazione o
   correzione dell'owner → `SelfForecastOutcome` → `SelfTrust` (D6: il Brier solo sull'oggettivo).
5. **Autosservazione** (dopo ogni missione e ogni ora; da verificare): candidati da `SelfObserver`; il modello scrive
   causa, giustificazione, chiave e rimedio; `IncidentLog.Append` valida (SP-09).
6. **Ricorrenze.** Un allarme va nel riepilogo del mattino (OBIETTIVI D10), impone il critico nel dominio (D9) e dà una
   prova negativa per `SelfTrust`.
7. **Riparazione.** Se l'incidente tocca l'owner, il «cosa cambia» di FIDUCIA §5.7 è il rimedio strutturale, citato.

## 5. Difese

- **Autocompiacimento.** Il modello propone, il codice applica i tetti; prove e firma dipendono da fatti esterni.
- **Fuga del ragionamento.** `CriticPacket` si costruisce solo da `task`, prodotto finale ed `evidence` della lavagna,
  filtrati per riservatezza; mai da `hypothesis` o `claim` intermedi (MC-01); lista bianca con test.
- **Firma riciclata.** `PacketDigest` contro `DeliverableDigest`.
- **Giustificazione travestita da causa.** SP-09; dalla fase 5 il critico controlla anche la causa.
- **Promesse al posto dei rimedi.** `Promise` non chiude mai; la ricorrenza la smaschera (D5).
- **Critico che inventa errori** (McAleese 2024): un'obiezione diventa incidente solo con una prova; l'autore risponde
  «r» con la prova contraria.
- **Piaggeria.** «Risposta» guarda la domanda vera, non il gradimento; la calibrazione usa l'esito oggettivo (D6).
- **Segreti.** Pacchetto del critico e registro senza caveau né segreti (SP-14, SP-15), con test.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Critico in timeout o assente | Firma ≤ 1, `critic_unavailable`; si consegna solo se il resto porta a 9. |
| Router senza un'altra famiglia | Critico della stessa famiglia in contesto fresco, firma al massimo 1 (SP-05, FP3). |
| Punteggi malformati (SP-02) | `Total = 0`, `Rework` con `invalid_scores`; dopo `MaxAttempts`, `Blocked` con i 5 criteri come mancanti. |
| Scrittura dell'audit fallita | Fail-closed: nessun `Deliver` senza la riga d'audit; il prodotto resta in bozza. |
| Registro CASA non scrivibile | Candidato in coda e nuovo tentativo (CASA §5); dopo 3 fallimenti un avviso all'owner. |
| Catena di hash rotta | Il registro passa in sola lettura e parte un avviso; nessuna riparazione automatica. |
| Previsione mancante | La consegna procede; incidente `Process`, chiave `missing-forecast`. |

## 7. Test

Cancello (`SatisfactionGateTests`):
`Gate_Total9_NoZero_Delivers`; `Gate_Total9_WithAZero_Reworks`; `Gate_Total8_Reworks`; `Gate_ScoreOutOfRange_ReworksWithInvalidScores`; `Gate_DuplicateOrMissingCriterion_IsRejected`; `Gate_Evidence2_RequiresCompletionVerifierAllowed`; `Gate_OpenObjection_Completeness2_IsRejected`; `Gate_FewerThan3Objections_Reworks`; `Gate_Deliver_WithoutExistingBaseline_Reworks` (SP-18); **`Gate_Signature2_RequiresFreshCritic`** (firma proposta 2 e `Critic = null` → 1, `critic_unavailable`); `Gate_Signature2_SameFamilyWhenOtherAvailable_CapsAt1`; `Gate_Signature2_SameFamilyNoOtherAvailable_CapsAt1`; `Gate_Signature2_CriticNotPassed_CapsAt1`; `Gate_HardDeadlineHit_Blocked_NotPresentedAsResult`; `Gate_TotalBelow10_WithoutMissing_ReworksMissingRequired`; `Gate_BlockedReason_YieldsBlocked_ExitCode3`; `GateRunner_AuditRow_HasTotalScoresAndCode_NoDeliverableText` (SP-07); `Gate_Signature_DeliverableChangedAfterCritique_CapsAt1` (digest); `Gate_AttemptsExhausted_Blocked_ReportsMissing_NeverSilent`; `Gate_ReasonCode_NeverEchoesDeliverableText`; `GateRunner_AuditWriteFails_NoDeliver`; `Gate_ProductionDefaults_Threshold9_Min3Objections` (valori reali, non da test).

Critico (`FreshCriticPacketTests`):
`CriticPacket_HasNoReasoningField` (riflessione sui campi); `CriticPacket_BuiltOnlyFromWhitelistedBlackboardKinds`; `CriticPacket_ContainsNoVaultContentOrSecrets`.

Registro (`IncidentLogTests` in `tests/Ryzhuk.Assistant.Tests/Mirror/`, C15; Slow se tocca file reali):
`Incident_WritesCasaEntryWithExtensionFields_NoSecondStore` (C1); `Incident_CostFreeSlip_Accepted` (scivolone senza costo); `Incident_ClosesOnlyAsPrevenutoWithRedProof` (CASA §2.4); `Incident_LessonIsReferencedById_NeverCopied` (C2, SP-17); `Incident_CauseEqualsJustification_IsRejected`; `Incident_CauseTooSimilarToJustification_IsRejected`; `Incident_UpdateAndDelete_AreRejected`; `Incident_ByteChanged_BreaksChain`; `Incident_ChainRecomputedWithoutKey_IsDetected`; `Incident_TailTruncated_IsDetected`; `Incident_BrokenChain_AppendCloseAndRecurrenceRefused`; `Incident_SecretOrVaultValue_RedactedOrRejected` (SP-15); `Incident_RejectedCauseText_StillStoresCandidate`; `Remedy_ProposedOrRevokedRule_NotVerified` (SP-11); `Remedy_VerifiedFlag_ComputedByCode_NotByWriter`; `Incident_PromiseRemedy_NeverCloses`; `Incident_StructuralRemedy_VerifiedOnlyWithRedFirstRef`; `Incident_AllEightKinds_RoundTrip`; `Incident_NonAsciiCrlfLongText_StoredSafely`; `Incident_ConcurrentAppends_KeepChainOrder`.

Ricorrenze (`RecurrenceDetectorTests`):
`Recurrence_SameKindTwiceIn14Days_AnyKey_Alarms` (come `autocritica.py`); `Recurrence_SameKeyTwiceIn30Days_Alarms`; `Recurrence_WithVerifiedStructuralRemedy_NoAlarm`; `Recurrence_NewCauseKeyEachTime_StillAlarmsByDetectorKindDomain`; `Recurrence_Alarm_MakesFreshCriticMandatoryInDomain`; `Recurrence_Alarm_DoesNotChangeAutonomyLevel`.

Calibrazione (`SelfForecastTests`):
`Forecast_WrittenAfterOutcome_IsRejected`; `Forecast_POutsideOpenInterval_IsRejected`; `Forecast_Resolved_ReachesSelfTrustSink`; `SelfTrust_BrierUsesVerifierOutcome_NotOwnerAcceptance` (D6); `Competence_UnknownDomain_ReturnsNull`.

Autosservazione (`SelfObserverTests`, `FailureFingerprintTests`):
un test per rilevatore di §3; `RetryLoop_DenialsNeverCount_TwoSameTechnicalAlarm` (SP-16); `Fingerprint_FromTypedResultOnly_IgnoresToolText`; `Observer_SameSourceRef_DeduplicatesCandidates`.

Frasi: `MirrorPhrases_NoFeelingWords` (SP-13).

## 8. Rischi noti

- **Costo del critico.** Una chiamata in più: B0 fuori (SP-01), tetto della classe (MC-05), misura in fase 2.
- **Soglia dura senza critico.** In fase 1 firma ≤ 1, quindi 2 su tutti gli altri: meglio `Blocked` onesto che una
  consegna gonfiata.
- **Avanguardia su compiti banali.** 2 = «la soluzione corrente è adeguata», con una fonte o un rimando.
- **Chiavi che proliferano.** Chiavi riviste e conteggio per solo tipo e per rilevatore (SP-10).

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| SPECCHIO1 (**fase 1, semplice, non il meglio**) | `SatisfactionGate` puro con autocritica (firma ≤ 1), `IncidentLog` con catena di hash, 8 tipi, causa ≠ giustificazione, `RecurrenceDetector`, audit dei verdetti | `CompletionVerifier`, `AuditLedger` |
| SPECCHIO2 | `IFreshCritic` via router, `CriticPacket` con lista bianca, firma 2, digest | CERVELLO §3, MENTE2 (lavagna) |
| SPECCHIO3 | `SelfForecast` → `SelfTrust`, `ICompetenceView` per STATI, fiducia ricalibrata nel testo | FIDUCIA (`SelfTrust`) |
| SPECCHIO4 | `SelfObserver` con i rilevatori di §3, allarmi nel riepilogo, critico obbligatorio per dominio | OBIETTIVI D10 (riepilogo) |
| SPECCHIO5 | Il critico controlla anche le cause degli incidenti; pannello «Specchio» in italiano con il «perché» di ogni voto | SPECCHIO2, SPECCHIO4 |

## 10. Cose da verificare prima del piano

1. **Chiuso il 2026-11-02** sui prototipi. Uguali: 5 criteri 0..2, soglia 9 senza zeri, ≥ 3 obiezioni «o => r»,
   `APERTA` o vuota = aperta, firma 2 solo con `--critico fresco`, 8 tipi, causa ≠ giustificazione, `fonte capo|io`.
   Allineati in rev. 1: LAVORA non consegna, `--manca` sotto 10, BLOCCATO exit 3 (SP-06); RICORRENTE per solo tipo in
   14 giorni (SP-10); rev. 2: obiezione aperta con completezza 2 rifiutata (SP-04); rev. 3: base R20 per CONSEGNA (SP-18). In più qui:
   causa ≠ giustificazione anche per somiglianza, non solo uguaglianza; rimedio «verificato» con prova rossa invece
   della parola chiave (`STRUTTURALI` in `autocritica.py`).
2. Soglia di somiglianza causa/giustificazione (SP-09), finestra e conteggio di RICORRENTE (SP-10), `MaxAttempts`: valori da verificare.
3. L'interfaccia reale di `SelfTrust` (oggi solo progetto in FIDUCIA §3.7): come riceve le coppie previsione/esito.
4. `Deliver` come «esito pulito» di STATI `OutcomeSatisfaction` (STATI D5): da concordare.
5. Nome dello snapshot di `AssistantEventBus` (`AssistantEventSnapshot` è un segnaposto).
6. Costo medio di una critica per classe B1-B3, sul banco (MENTE MC-11).
7. EQUILIBRIO: confine su `Tone` e obiezioni di piaggeria rispetto a `ISycophancyMeter`.
8. Riga d'oscuramento (SP-15) compatibile con la catena CASA.
9. Dove scrive il prodotto: CASA §2.1 tiene il registro nel repo senza contenuti privati; le voci con riferimenti privati
   vanno nella data dir. Da decidere con CASA (ERRORI1) prima del piano.

## 11. Punti aperti per l'owner (con la risposta che prevedo)

| Id | Domanda | A | B | Prevedo |
|---|---|---|---|---|
| FP1 | A quali consegne si applica il cancello? | Tutte tranne la chat B0 | Solo missioni, spec, piani e codice | A |
| FP2 | Effetto di un allarme RICORRENTE | Critico obbligatorio nel dominio + riepilogo + prova negativa per `SelfTrust` | In più abbassa il livello d'autonomia del tipo d'azione | A (l'autonomia la muove FIDUCIA) |
| FP3 | Critico della stessa famiglia quando non ce n'è un'altra | Ammesso, firma al massimo 1 | Ammesso con firma 2 e un'etichetta | A |
| FP4 | Cosa vede l'owner del registro | Tutto, nel pannello, con filtro | Solo ricorrenze e incidenti che lo toccano | A |
| FP5 | Sotto soglia a tentativi esauriti (cambia la bozza di prima, SP-06) | `Blocked`: «bloccato» con cosa manca, mai come risultato (`soddisfazione.py`) | `DeliverFlagged`: consegna con etichetta «sotto soglia» | A («altrimenti non portarmelo», 2026-11-02) |

## 12. Approvazione

(vuota)

## Storico

- 2026-11-02 — prima bozza (run cloud SPECCHIO-SPEC1, base `task/RICERCA-ASSISTENTI1` e06cd1eb). Fonti esterne
  verificate con una ricerca web lo stesso giorno: Huang et al. 2023; Shinn et al. 2023; Panickssery et al. 2024;
  McAleese et al. 2024; Anthropic 2025.
- 2026-11-02 — dopo le revisioni indipendenti: catena con chiave, «verificato» calcolato dal codice, redazione (SP-15),
  digest del prodotto in `GateInput`, `GateRunner` per l'audit, firma con stessa famiglia ≤ 1, test aggiunti.
- 2026-11-02 (rev. 1): correzioni dai critici esterni e da `UMANO-confini.md` (C1, C2, C9, C15, C17): `IncidentLog`
  estende il registro CASA (D4, D5, D10, SP-08, SP-11), RICORRENTE per solo tipo in 14 giorni (SP-10), esiti come il
  prototipo con `Blocked` e `Missing` (SP-06, FP5), calibrazione su `CompletionVerifier` (D6), `FailureFingerprint`
  (SP-16), §10.1 chiuso, SP-15 in ordine.
- 2026-11-02 rev. 2: obiezione aperta con completezza 2 rifiutata come il prototipo (D2, SP-04, §10.1, test); SP-10(b) sulla sola `CauseKey` (C9) e RICORRENTE distinto da `ricaduto`.
- 2026-11-02: rev. 3, SP-04 cita `soddisfazione.py:72-73`; base R20 (`--base`) nel cancello (SP-18, test, §10.1).
