# EFFETTO-VERIFICATO — distinguere «eseguita» da «avvenuta»

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud EFFETTO-VERIFICATO-SPEC1) |

Riga #88 del rapporto «Spec mancanti di Carlo per area» (ramo `task/SPEC-MANCANTI-RICERCA1`): estensione di STR (§4 punto 8)
e di REG. STR distingue «non eseguita» da «compensata», ma non «eseguita» da «avvenuta»: chiude il ciclo quando l'esecutore
torna «ok». Questa spec aggiunge a ogni tipo d'azione una **postcondizione osservabile** e un **esito tipizzato** su due assi:
cosa ha fatto l'esecutore e cosa è cambiato davvero nel mondo.

## Rapporti con codice e spec esistenti

Estensione (L27): cita le madri per ID o sezione, non le ridefinisce; le modifiche alle madri stanno in §10.

- **STR** (`2026-11-02-strumenti-azioni-design.md`, ramo `task/STRUMENTI-SPEC1`, approvata). Restano di STR: `ActionGateway`
  (ST-S1), le tre uscite di ST-S8 («eseguita», «compensata», «non eseguita»), il registro a catena (ST-S10), il freno (ST-S9), le
  classi d'azione (§5), l'`AutonomyLedger` e le prove valide (§6.3), il `QuarantineReader` (§3). EFV aggiunge un secondo asse,
  l'effetto, dopo §4 punto 8; non aggiunge uno stato «a metà» (ST-S8 resta vero).
- **REG** (`2026-10-31-registro-azioni-errori-design.md`, ramo `task/CASA-SPEC1`). REG tiene il registro errori (C1, ripetuto in
  L22). EFV non crea un secondo registro: un «eseguita ma non avvenuta» è un candidato errore di REG §2.3; la categoria nuova
  e il campo d'esito vanno proposti a REG (§10).
- **COORD** (`2026-10-31-coordinatore-design.md` §4.3-§4.4): lo stato `unknown_state` (mai ripagare, scheda all'owner) resta suo.
  EFV lo legge come effetto `Unknown` e ne generalizza la regola alle azioni non pagate.
- **L22** Tracce: proprietario OBS (span OTel GenAI). EFV emette i propri esiti dentro gli span di OBS e non definisce attributi
  propri: li propone a OBS (§10).
- **L23** Memoria: proprietario P11. Nessun deposito nuovo: la coda dei controlli in attesa è una tabella derivata dal registro
  STR, ricostruibile rileggendo la catena (C18).
- **L4** Aritmetica esatta: CAL `IExactCalculator` (codice, mai il modello). EFV confronta gli importi con CAL `Subtract`
  (EFV-08) e non ridefinisce l'aritmetica.
- **L8** Mandati di spesa: MAN, sede unica; ogni pagamento passa da ECO `ActionGateway` → `SpendGate` ⇒ MAN (decisione 14).
  Da quel passaggio, scritto nella catena, EFV ricava che un'azione è di spesa; da L8 viene anche la regola di non ripetere
  la spesa (EFV-D5, EFV-10): EFV non tiene un elenco proprio di azioni di spesa.
- **L18** EVA misura pass^k sugli esiti EFV; **L33** SCN promuove le postcondizioni proposte da Carlo; **L1** e **L24** per i
  messaggi all'owner.

Codice oggi (localizzato con `scripts/ref.ps1`, base 30400024):
- `ActionPlanRunner` (`src/Ryzhuk.Assistant.Core/Autonomy/ActionPlanRunner.cs:8-152`): torna `StepStatus.Done` quando
  l'esecutore riesce e il suo autocontrollo `IStepExecutor.VerifyAsync` (`IStepExecutor.cs:23`, chiamato a riga 95) torna vero,
  `RolledBack` o `Failed` altrimenti. È un controllo dell'esecutore su sé stesso: EFV lo conta dentro «eseguita», non come prova
  dell'effetto, che viene da una sonda indipendente (EFV-D1).
- `StepStatus` (`src/Ryzhuk.Assistant.Core/Autonomy/IStepExecutor.cs:28-45`): stati del passo, nessuno per l'effetto.
- `ToolCallResult` (`src/Ryzhuk.Assistant.Contracts/ToolDescriptor.cs:201-211`): solo `Success`, `OutputExcerpt`, `Error`,
  `UntrustedOutput`.
- `CompletionVerifier` (`src/Ryzhuk.Assistant.Core/Evals/CompletionVerifier.cs:11-95`) con `CompletionEvidence`
  (`:5-6`): «fatto» solo con una prova che passa, tipi `execution_completed`, `mission_completed`, `tests_passed`,
  `owner_confirmed`; fallisce chiuso. È il precedente da riusare: EFV gli aggiunge un tipo di prova (§10).
- `AuditLedger` (`src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894`): registro a catena dove finiscono gli esiti.
- `Orchestrator` (`src/Ryzhuk.Assistant.Core/Orchestration/Orchestrator.cs`): la stringa `state_not_updated` sta oggi alle
  righe 161 e 320 (COORD cita `:56`).

## 1. Decisioni

- **EFV-D1 Il mondo decide, non l'esecutore.** «Avvenuta» solo se una lettura indipendente dello stato del mondo soddisfa la
  postcondizione. Il ritorno «ok» dell'esecutore, la risposta di un server MCP o una frase del modello non bastano. Fonte:
  τ-bench (2024) giudica il compito dallo stato finale del database confrontato con l'obiettivo annotato, non dalle parole
  dell'agente.
- **EFV-D2 Due assi, non un elenco unico.** `Execution` (le tre uscite ST-S8 di STR) ed `Effect` (`NotChecked`, `Occurred`,
  `NotOccurred`, `Diverged`, `Unknown`). Un `completed` MCP o uno `StepStatus.Done` diventa solo «eseguita». Fonte: MCP Tasks
  (spec 2025-11-25, sperimentale) separa lo stato del compito (`working`, `input_required`, `completed`, `failed`,
  `cancelled`) dal risultato; nemmeno `completed` dice che l'effetto c'è.
- **EFV-D3 Effetto atteso scritto prima.** Come la compensazione di STR §4 punto 6, l'effetto atteso si scrive e si incatena
  prima dell'esecuzione: dopo non si cambia, così Carlo non adatta l'attesa a ciò che è successo.
- **EFV-D4 Finestra per gli effetti lenti.** Un effetto che arriva tardi (consegna email, sincronizzazione calendario) resta
  `Unknown` fino alla scadenza della finestra; diventa `NotOccurred` solo a finestra scaduta e con lettura riuscita. Fonte:
  τ²-Bench (2025): in un ambiente a controllo doppio anche l'utente e il mondo cambiano lo stato, quindi una sola lettura
  immediata non basta.
- **EFV-D5 Incerto non si ripete.** `Unknown` non riesegue mai un'azione non idempotente o di spesa: si estende a ogni azione la
  regola COORD `unknown_state` («mai ripagare»). Ripetere è ammesso solo con chiave d'idempotenza ed effetto `NotOccurred` certo.
- **EFV-D6 Il giudizio è una funzione pura.** `EffectJudge.Judge` confronta dati tipizzati, deterministico, testato a tabella;
  nessun modello lo chiama e nessun modello scrive un `Effect`.
- **EFV-D7 Fase 1 da manuale, dichiarata.** Fase 1: postcondizioni scritte a mano per i tipi locali (file, comandi, snapshot).
  Avanguardia (fase 3): postcondizioni proposte da Carlo dai contratti degli strumenti e dall'output strutturato MCP, promosse
  solo dopo EVA (L18) da SCN (L33).

## 2. Requisiti

- **EFV-01** Ogni tipo d'azione del catalogo STR dichiara una `Postcondition`, oppure `NotObservable` con un motivo scritto.
  Un tipo senza dichiarazione ha effetto `NotChecked` su ogni esito.
- **EFV-02** Ogni azione eseguita dall'`ActionGateway` produce un `ActionOutcome` con entrambi gli assi; `Execution` viene da
  STR, `Effect` solo da `EffectJudge`.
- **EFV-03** «Eseguita» e «avvenuta» sono distinti ovunque: registro, pannello, rapporti, prove di fiducia. Il pannello mostra
  «fatto, effetto controllato» solo con `Occurred`.
- **EFV-04** L'effetto atteso (`ExpectedEffect`) si scrive nel registro STR prima dell'esecuzione, con hash nella catena.
- **EFV-05** La lettura dell'effetto (`IEffectProbe`) è sola lettura e passa dall'`ActionGateway` come azione reversibile
  di lettura (ST-S1).
- **EFV-06** Effetti lenti: la `Postcondition` dichiara `Window` e `RecheckEvery`; prima della scadenza l'esito è `Unknown`.
- **EFV-07** Comando riuscito ma effetto assente a finestra scaduta ⇒ `Execution` = eseguita, `Effect` = `NotOccurred`.
- **EFV-08** Effetto diverso dall'atteso (destinatario, ora, importo, contenuto con hash diverso) a finestra scaduta ⇒ `Diverged`; prima della scadenza ⇒ `Unknown`. `Money` serializzato `valore|ISO4217` (cultura invariante); valuta diversa ⇒ `Diverged` a finestra scaduta, `Unknown` prima.
  Le chiavi d'importo stanno in forma canonica `Money` (valore e valuta) in `Expect` e `Facts`; il confronto è CAL `Subtract`
  = 0 (L4), mai il confronto tra stringhe.
- **EFV-09** Lettura fallita o ambigua alla scadenza ⇒ `Unknown`, mai `NotOccurred` né `Occurred`.
- **EFV-10** Dopo `NotOccurred`: nuovo tentativo automatico solo se insieme: `Execution` = eseguita; l'azione non è stata
  annullata dall'owner, fermata dal freno (ST-S9) né compensata; l'azione è idempotente (`ExpectedEffect` porta una chiave
  d'idempotenza); l'azione non è di spesa (passaggio SpendGate ⇒ MAN nella catena, L8; «mai una seconda chiamata pagata in
  automatico», COORD §4.4); e la risposta a EFV-Q2 è A. In ogni altro caso
  proposta all'owner. La compensazione automatica dopo `Diverged` vale solo con fatti `Authenticated` (EFV-S3). Dopo `Unknown`: nessun nuovo tentativo automatico (EFV-D5). Dopo `Diverged`: compensazione se la classe STR §5 è
  compensabile, altrimenti avviso.
- **EFV-11** Ogni `NotOccurred`, `Diverged` o `Unknown` scaduto diventa un candidato errore in REG §2.3 (C1), con firma
  `effetto:<tipo azione>:<esito>`.
- **EFV-12** Gli esiti EFV sono «esiti reali» per STR §6.3: `NotOccurred` e `Diverged` contano come errore del tipo,
  `NotChecked` non conta come esito pulito.
  Anche un `Unknown` scaduto non conta come esito pulito (come `NotChecked`): senza questa regola un tipo sempre `Untrusted`
  (EFV-S3) non prenderebbe mai errori di fiducia. In pass^k (EFV-15) un `Unknown` scaduto conta come non `Occurred`; il
  pannello mostra la quota di `Unknown` scaduti per tipo.
- **EFV-13** La coda dei controlli in attesa sopravvive al riavvio: ogni `ExpectedEffect` nella catena senza esito finale,
  anche se l'host è caduto prima del primo controllo; si ricostruisce dal registro STR (L23, tabella derivata).
- **EFV-14** Ogni esito è un evento dello span dell'azione di OBS (L22); EFV non apre un sistema di tracce proprio.
- **EFV-15** EVA (L18) calcola, per tipo d'azione, il tasso `Occurred` su k ripetizioni (pass^k) dagli esiti EFV.

## 3. Pezzi

Namespace `Ryzhuk.Assistant.Core.Actions.Effects`. I tipi di STR (`ActionGateway`, esito ST-S8) li nomina STR nel suo piano; qui
`StrExecutionState` è un segnaposto per il tipo di STR (§10 punto 1), non una definizione.

```csharp
public enum EffectStatus { Unknown = 0, NotChecked, Occurred, NotOccurred, Diverged }   // default fallisce chiuso

public sealed record Postcondition(
    string Id, string ActionType, string ProbeId,
    IReadOnlyList<string> RequiredKeys,     // chiavi che Expect e Facts devono avere tutte; vuota solo con NotObservableReason
    TimeSpan Window, TimeSpan RecheckEvery,   // niente flag a mano per spesa e idempotenza: vedi sotto
    string? NotObservableReason);           // non nullo ⇒ niente sonda, effetto NotChecked

public sealed record ExpectedEffect(        // scritto prima dell'esecuzione (EFV-04)
    string ActionId, string PostconditionId,
    IReadOnlyDictionary<string, string> Expect,   // fatti attesi: chiavi fisse per tipo, valori o hash; importi in `Money`
    string? IdempotencyKey,                       // nullo ⇒ azione non idempotente
    DateTimeOffset WrittenAt, string ChainHash);

public sealed record ProbeReading(
    ProbeState State,                       // Read, NotFound, Failed
    FactSource Source,
    IReadOnlyDictionary<string, string> Facts,    // dati tipizzati, mai testo libero; valori personali come HMAC (EFV-S5)
    DateTimeOffset ObservedAt);

public enum ProbeState { Failed = 0, Read, NotFound }

public enum FactSource { Untrusted = 0, Authenticated }   // Authenticated: parsing deterministico di una fonte autenticata
                                                         // dall'host (file system, API del fornitore per ID o chiave)

public interface IEffectProbe              // sola lettura (EFV-05, EFV-S1)
{
    string Id { get; }
    Task<ProbeReading> ReadAsync(string actionId, ExpectedEffect expected, CancellationToken ct);
}

public static class EffectJudge            // pura (EFV-D6)
{
    public static EffectStatus Judge(Postcondition p, ExpectedEffect e, ProbeReading r,
                                     DateTimeOffset executedAt);
}

public sealed record ActionOutcome(
    string ActionId, StrExecutionState Execution, EffectStatus Effect,
    string? PostconditionId, DateTimeOffset? CheckedAt, string ReasonCode);  // codici fissi, mai testo del mondo

public interface IEffectVerifier
{
    Task<ActionOutcome> VerifyAsync(string actionId, CancellationToken ct);
    IReadOnlyList<string> Pending();        // ogni ExpectedEffect nella catena senza esito finale (EFV-13)
}
```

Spesa e idempotenza non si dichiarano, si ricavano. Un'azione è **di spesa** se la catena STR riporta per il suo `ActionId`
il passaggio ECO `SpendGate` ⇒ MAN (decisione 14, L8); è **idempotente** solo se il suo `ExpectedEffect` porta una
`IdempotencyKey`. Se manca o è illeggibile la voce dell'azione nella catena (non il passaggio SpendGate: la sua assenza su una voce leggibile vuol dire «non di spesa»), l'azione conta come di spesa e come non
idempotente (fallisce chiuso): EFV-10 e EFV-D5 non la ripetono.

Regole di `Judge`: `Expect` uguale a `Facts` sulle chiavi dichiarate ⇒ `Occurred`; `Read` con valori diversi prima della
scadenza ⇒ `Unknown` (lettura forse vecchia, EFV-D4), dopo ⇒ `Diverged`; `Read` senza una chiave dichiarata (lettura ambigua)
⇒ `Unknown`; `NotFound` prima della scadenza ⇒ `Unknown`, dopo ⇒ `NotOccurred`; `Failed` ⇒ `Unknown`; postcondizione assente o
`NotObservableReason` ⇒ `NotChecked`. Un valore sconosciuto vale `Unknown` (fallisce chiuso).
Sempre `Unknown`, prima delle regole sopra: `RequiredKeys` vuota senza `NotObservableReason`; `Expect` o `Facts` senza una
delle `RequiredKeys`; `Source` = `Untrusted` (EFV-S3: un fatto da modello non decide in nessun senso); `WrittenAt` dopo
`executedAt`; `ObservedAt` prima di `executedAt`; più di un `ExpectedEffect` per lo stesso `ActionId`. La scadenza si giudica su
`ObservedAt` della lettura rispetto a `executedAt` più `Window`; `Judge` non riceve l'ora corrente, quindi non ne dipende.
Prima di chiamare `Judge`, `IEffectVerifier` applica la regola su `Execution`: «non eseguita» o «compensata» ⇒ `NotChecked`,
tranne per la classe irreversibile (STR §5): lì la sonda gira lo stesso, perché l'esecutore può cadere dopo l'invio, e un
effetto trovato ⇒ `Diverged`.

Sonde di fase 1: `FileHashProbe` (percorso e sha256 dopo), `ProcessExitAndArtifactProbe` (codice d'uscita più file atteso),
`SnapshotProbe` (snapshot presente). Fase 2: `MailSentProbe` (cartella inviata, `Message-ID`, hash del destinatario),
`CalendarEventProbe` (evento riletto: ora e partecipanti come hash), `PaymentStatusProbe` (stato dal fornitore per chiave
d'idempotenza, come COORD §4.4).

## 4. Flusso

1. STR §4 punti 1-6 invariati. Al punto 6 l'`ActionGateway` chiede a EFV l'`ExpectedEffect` e lo incatena insieme a
   compensazione e anteprima.
2. STR §4 punto 7: esecuzione. L'esecutore torna «ok» o errore; STR fissa `Execution`.
3. **Nuovo punto 8a (dopo STR §4 punto 8):** EFV chiama la sonda attraverso il varco come lettura reversibile, la passa a
   `EffectJudge` e scrive `ActionOutcome` nel registro a catena come voce `effect_verified` collegata all'azione (append-only).
4. Ogni azione con `ExpectedEffect` è in `Pending()` finché non ha un esito finale; con `Unknown` e finestra aperta il verificatore riprova ogni `RecheckEvery`
   fino alla scadenza, poi applica EFV-09 o EFV-07.
5. Esito finale ⇒ STR §6 (prova di fiducia, EFV-12), REG §2.3 (candidato errore, EFV-11), OBS (evento di span, EFV-14),
   EVA (pass^k, EFV-15).
6. Messaggi all'owner (L24, con `Access` = il più alto degli input dell'azione; `Unknown` vale `Caveau`):
   `NotOccurred`/`Diverged` ⇒ `EarlyWarning` breve; con il mezzo in marcia l'avviso attende finché `AllowsChannel` è falso
   (`IDrivingState`, L1). La proposta «riprovo?» o «compenso?» è un `Question`, rimandata alla sosta confermata (GUI-D7),
   anche con la voce ammessa (OD5). `Unknown` di un pagamento segue la scheda COORD, non un secondo messaggio.
7. Freno d'emergenza (ST-S9): ferma anche le sonde; le azioni restano in `Pending()` con `Unknown`. Quando l'owner toglie il
   freno ripartono solo le sonde, mai le azioni: un nuovo tentativo dopo il freno è sempre un `Question` all'owner.

## 5. Difese

- **EFV-S1 Sonda senza scrittura.** Il contratto di ogni `IEffectProbe` ha solo capacità di lettura; un test di architettura
  fallisce se una sonda usa un esecutore che scrive. Una sonda che modifica il mondo falsificherebbe l'effetto che misura.
- **EFV-S2 Il modello non decide l'effetto.** Solo `EffectJudge` produce `EffectStatus`; il modello non vede la funzione come
  strumento e non scrive nel registro (come ST-S4 per l'`AutonomyLedger`).
- **EFV-S3 Il contenuto letto non comanda.** Quello che la sonda legge (email, pagine, risposte MCP) è non fidato (ST-S3): passa
  dal `QuarantineReader` e arriva come `Facts` tipizzati con `Source` = `Untrusted`: il `QuarantineReader` è un modello (STR
  §3), quindi quei fatti danno solo `Unknown`: mai `Occurred`, `Diverged` né `NotOccurred`, così non fanno scattare nuovi
  tentativi, proposte o errori di fiducia. Solo i fatti
  `Authenticated` (parsing deterministico di file system o API del fornitore interrogata dall'host per ID o chiave) provano
  un effetto o fanno scattare una compensazione. Un testo «inviato con successo» dentro una risposta non vale come prova. Fonte: AgentDojo (2024) mostra iniezioni che arrivano dai dati degli strumenti.
- **EFV-S4 Attesa immutabile.** `ExpectedEffect` è nella catena prima dell'azione; un `Expect` cambiato dopo rompe la verifica
  della catena (ST-S10).
- **EFV-S5 Niente dati in chiaro superflui.** `Facts` porta HMAC con una chiave dell'host (mai un hash semplice, che per
  numeri di telefono, indirizzi o IBAN si inverte provando i valori) per destinatari, partecipanti e contenuti; la chiave sta
  con i segreti dell'host (ST-S2), fuori dal modello; mai segreti né PIN, nemmeno come HMAC, mai corpo di messaggi. Minimizzazione: GDPR art. 5(1)(c) e art. 25. Per Carlo (uso personale dell'owner) l'esenzione
  domestica dell'art. 2(2)(c) può coprire il trattamento: buona pratica; se il prodotto venisse distribuito «rischia», da
  verificare (§10).
- **EFV-S6 Incerto non ripaga.** Nessun nuovo tentativo automatico su `Unknown` (EFV-D5); test con esecutore ucciso dopo
  l'invio.
- **EFV-S7 Dati sensibili.** Un'azione sul caveau (C11) ha nei `Facts` e nella catena solo riferimenti opachi alla voce del
  caveau, il confronto avviene dentro il caveau; il messaggio all'owner con `Access` `Caveau`
  è il testo fisso «hai una cosa nel caveau» (C19).

AI Act: gli artt. 12 (registrazione) e 14 (sorveglianza umana) valgono per i sistemi ad alto rischio; Carlo, in uso
personale dell'owner, non dovrebbe esserlo (da verificare, §10), quindi EFV li segue come buona pratica; se il prodotto venisse distribuito per usi ad alto rischio «rischia», da verificare (§10).

## 6. Errori

| Caso | Comportamento |
|---|---|
| Sonda in errore o in timeout | `Unknown`; nuovo tentativo di lettura entro la finestra; a scadenza resta `Unknown` (EFV-09) |
| Tipo senza postcondizione | `NotChecked`, il pannello lo dice; il tipo non accumula esiti puliti (EFV-12) |
| Esecutore «ok», effetto assente | `NotOccurred` a scadenza (EFV-07); candidato errore REG; avviso |
| Effetto diverso | `Diverged`; compensazione o avviso (EFV-10) |
| Riavvio con finestre aperte | `Pending()` ricostruito dalla catena (EFV-13) |
| Esecutore ucciso dopo l'invio | `Execution` secondo ST-S8, `Effect` dalla sonda; se la sonda non sa, `Unknown` e nessun ripetere |
| Catena con `Expect` alterato | verifica della catena fallisce (ST-S10); l'esito resta `Unknown` |
| Freno d'emergenza | sonde ferme, esiti `Unknown` in attesa |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Actions/Effects/`. Le classi con processi o file veri sono `[Trait("Category","Slow")]`.

- `EffectJudgeTests` (tabella, pura):
  - `Judge_ExecutorOkButEffectAbsent_AfterWindow_ReturnsNotOccurred` (comando riuscito ma effetto assente ⇒ non avvenuto)
  - `Judge_EffectAbsent_BeforeWindow_ReturnsUnknown`
  - `Judge_FactsMatchExpect_ReturnsOccurred`
  - `Judge_FactsDiffer_AfterWindow_ReturnsDiverged`
  - `Judge_FactsDiffer_BeforeWindow_ReturnsUnknown`
  - `Judge_MissingDeclaredKey_ReturnsUnknown`
  - `Judge_ProbeFailed_ReturnsUnknown`
  - `Judge_NoPostcondition_ReturnsNotChecked`
  - `Judge_UnknownProbeState_FailsClosedToUnknown`
  - `Judge_DefaultEffectStatus_IsUnknown`
  - `Judge_ExpectMissingRequiredKey_ReturnsUnknown`
  - `Judge_UntrustedSource_AlwaysUnknown`
  - `Judge_EmptyRequiredKeys_ReturnsUnknown`
  - `Judge_ObservedBeforeExecution_ReturnsUnknown`
  - `Judge_ExpectWrittenAfterExecution_ReturnsUnknown`
  - `Judge_DuplicateExpectedEffect_ReturnsUnknown`
  - `Judge_StaleNotFoundObservedBeforeDeadline_ReturnsUnknown`
  - `Judge_MoneyKey_ComparedByCalSubtract_NotByString`
  - `Judge_MoneyKey_DifferentCurrency_ReturnsDiverged`
- `EffectVerifierTests`:
  - `Verify_StepDoneWithoutFile_OutcomeIsExecutedNotOccurred` (su `ActionPlanRunner`: `StepStatus.Done` e file assente)
  - `Verify_ExpectedEffectWrittenBeforeExecution`
  - `Verify_UnknownNonIdempotent_NeverRetries`
  - `Verify_NotOccurredIdempotent_RetriesOnceThroughGateway` (dipende da EFV-Q2)
  - `Verify_NotOccurredNonIdempotent_ProposesToOwner`
  - `Verify_ExecutorKilledAfterSend_IrreversibleEffectFound_ReturnsDiverged`
  - `Verify_Diverged_CompensableClass_RunsCompensation`
  - `Verify_PendingRebuiltFromChainAfterRestart`
  - `Verify_CrashBeforeFirstCheck_ActionStillPending`
  - `Verify_EmergencyStop_PausesProbes`
  - `Verify_BrakeReleased_ProbesResumeActionsNeverRerun`
  - `Verify_CompensatedAction_NeverRetried`
  - `Verify_OwnerCancelledIrreversible_NotOccurred_NeverRetried`
  - `Verify_NotOccurredFromUntrustedFacts_NoRetryNoProposal`
  - `Verify_SpendActionNotOccurred_NeverRetriedAutomatically`
  - `Verify_DivergedFromUntrustedFacts_NoCompensation`
  - `Postcondition_UnknownSpend_TreatedAsSpendNotIdempotent`
  - `ExpiredUnknown_NotCountedClean`
- `EffectSecurityTests`:
  - `Probe_HasNoWriteCapability_ArchitectureTest`
  - `Probe_InjectedSuccessText_DoesNotChangeEffect`
  - `Outcome_ModelCannotWriteEffect`
  - `ExpectedEffect_TamperedAfterExecution_ChainFails`
  - `Facts_NeverContainRecipientInClear`
  - `Facts_UseKeyedHmac_NotPlainHash`
  - `CaveauAction_FactsAreOpaqueReferences`
- `EffectMessagesTests`:
  - `NotOccurred_WhileDriving_WarningWaitsWhileAllowsChannelFalse`
  - `RetryProposal_DeferredToConfirmedStop`
  - `CaveauAction_MessageIsFixedText`
- `EffectIntegrationTests` (Slow): `FileHashProbe_RealFile_OccurredAndNotOccurred`.

## 8. Rischi noti

- **Falsi negativi da effetti lenti:** una finestra corta segna `NotOccurred` un effetto che arriva dopo; mitigato da `Window` per
  tipo e da `Unknown` prima della scadenza.
- **Costo delle sonde:** letture in più verso Gmail, calendario, fornitori (limiti di frequenza); mitigato da `RecheckEvery` e da
  una lettura sola per gli effetti immediati.
- **Postcondizioni sbagliate:** una postcondizione troppo larga dà `Occurred` falsi; mitigata dalle prove di EVA (pass^k) e dai
  controlli a caso di STR §6.5.
- **Mondo che cambia da solo:** l'owner o un terzo può annullare l'effetto dopo la verifica; EFV misura l'effetto alla scadenza,
  non la sua durata.
- **`NotChecked` diffuso:** molti tipi senza sonda lasciano il problema aperto; il pannello conta i tipi `NotChecked`.

## 9. Fasi

**Fase 1 (dichiarata come fase 1, da manuale):**
- EFV1 tipi di §3, `EffectJudge` puro e i suoi test; voce `effect_verified` nell'`AuditLedger`.
- EFV2 sonde locali (`FileHashProbe`, `ProcessExitAndArtifactProbe`, `SnapshotProbe`) agganciate ad `ActionPlanRunner` finché
  l'`ActionGateway` (STRUM1) non esiste; poi al varco.
- EFV3 finestre, `Pending()` ricostruito dalla catena, freno.

**Fase 2 (il mondo, dopo STRUM11-STRUM14):** sonde email, calendario, telefono, pagamenti; messaggi all'owner; candidati REG;
eventi OBS; suite EVA pass^k.

**Fase 3 (avanguardia):** postcondizioni proposte da Carlo dall'`outputSchema` degli strumenti MCP e dai contratti di ToolForge
(STR §7), come `ExtensionVersion` (L36) promosse da SCN dopo EVA; postcondizioni composte per azioni a più passi.

## 10. Da verificare prima del piano

1. **STR:** nome C# del tipo dell'esito ST-S8 (qui `StrExecutionState`) e punto 8a nel percorso §4; emendamento da portare nel
   piano STR (L27).
2. **STR §6.3:** che gli esiti EFV siano «esiti reali» e che `NotChecked` non conti come pulito (EFV-12); decide STR.
3. **STR §7 ToolForge:** obbligo di `Postcondition` o `NotObservableReason` per ogni strumento nuovo (EFV-01).
4. **REG §2.2:** categoria nuova `effetto-assente` e firma `effetto:<tipo>:<esito>`; REG ammette categorie con una riga nella
   vista, da confermare (C1).
5. **REG §1.2:** campo `esito.effetto` accanto a `ok`/`errore`/`bloccato`/`interrotto` per le righe che vengono dall'audit del
   prodotto.
6. **OBS (L22):** nomi degli attributi dello span per l'effetto; le convenzioni OTel GenAI sono in stato «Development», nomi da
   verificare.
7. **`CompletionVerifier`:** aggiungere il tipo di prova `effect_occurred` a `ProductionKinds`; oggi la lista è fissa.
8. **COORD:** `Orchestrator.cs:56` citato da COORD non corrisponde più; la stringa `state_not_updated` sta a :161 e :320.
9. **Pezzo condiviso mancante:** riga L49 (EFV proprietario): «postcondizione ed esito dell'effetto».
   Proposta di riga L49: tema «Postcondizione ed esito dell'effetto»;
   proprietario EFV `IEffectVerifier`; firma minima `EffectStatus { Unknown = 0, NotChecked, Occurred, NotOccurred, Diverged }`,
   `FactSource`, `ActionOutcome`; lettori EVA, SCN, REG, DIS.
10. **GDPR:** se l'esenzione domestica dell'art. 2(2)(c) copre le sonde che leggono dati di terzi (destinatari) in uso
    personale; se il prodotto venisse distribuito, rischia senza base giuridica.
11. **AI Act artt. 12 e 14:** applicabilità solo se il prodotto venisse distribuito per usi ad alto rischio; da verificare.
12. **MCP Tasks:** sperimentale nella 2025-11-25; verificare se lo SDK C# usato da `McpHost` (STR §3) lo supporta.
13. **Chiave HMAC dei fatti (EFV-S5):** dove la tiene l'host (con gli altri segreti, ST-S2) e come ruota senza rendere
    illeggibile la catena; da fissare nel piano con VER §8.1.
14. **`IStepExecutor.VerifyAsync`:** se gli esecutori di fase 1 vanno adattati perché l'autocontrollo non sostituisca la sonda.

### Fonti

- *τ-bench: A Benchmark for Tool-Agent-User Interaction in Real-World Domains*, arXiv 2406.12045 (2024): giudizio sullo stato
  finale del database e metrica pass^k ⇒ EFV-D1, EFV-15.
- *τ²-Bench: Evaluating Conversational Agents in a Dual-Control Environment*, arXiv 2506.07982 (2025): il mondo cambia anche per
  mano d'altri ⇒ EFV-D4 (finestra, `Unknown` prima della scadenza).
- *Model Context Protocol, specifica 2025-11-25, Tasks* (sperimentale): stati tipizzati separati dal risultato ⇒ EFV-D2.
- *Model Context Protocol, specifica 2025-06-18, Tools: output strutturato* (`outputSchema`, `structuredContent`) ⇒ EFV-D7
  (fase 3); dettagli da verificare nel piano.
- *AgentDojo: A Dynamic Environment to Evaluate Prompt Injection Attacks and Defenses for LLM Agents*, arXiv 2406.13352 (2024):
  iniezioni dai dati degli strumenti ⇒ EFV-S3.
- *OpenTelemetry Semantic Conventions for Generative AI* (2024-2025, stato Development) ⇒ EFV-14, via OBS (L22).
- Regolamento (UE) 2024/1689 (AI Act), artt. 12 e 14; Regolamento (UE) 2016/679 (GDPR), artt. 2(2)(c), 5(1)(c), 25 ⇒ EFV-S5.

## 11. Punti aperti per l'owner

- **EFV-Q1 Finestra per le email.**
  A: 15 minuti, poi «non avvenuta» se l'email non è nella cartella inviata, con avviso.
  B: 24 ore con riletture ogni ora, poi «non avvenuta».
  Risposta prevista: A, p=0.7 (l'invio dalla propria casella è quasi immediato; 24 ore lasciano un errore invisibile troppo a lungo).
- **EFV-Q2 Nuovo tentativo dopo «non avvenuta» per azioni idempotenti.**
  A: Carlo riprova una volta da solo con la stessa chiave d'idempotenza e lo mette nel riepilogo (mai per le azioni di spesa,
  annullate, frenate o compensate: EFV-10).
  B: Carlo propone il nuovo tentativo all'owner finché la fiducia del tipo non sale (C25), poi riprova da solo.
  Risposta prevista: A, p=0.65 (con la chiave il doppio effetto è escluso; B costa attenzione).
- **EFV-Q3 Peso di «eseguita ma non avvenuta» sulla fiducia.**
  A: conta come un errore pieno: il tipo scende di un livello (STR §6.5).
  B: conta come errore pieno solo se Carlo non se n'è accorto da solo entro la finestra; se l'ha visto e corretto, conta metà.
  Risposta prevista: A, p=0.6 (semplice e prudente; B premia l'autocorrezione ma complica le soglie di STR §6.2).

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — bozza creata dal run cloud EFFETTO-VERIFICATO-SPEC1 (riga #88), base 30400024; legge L22, L23, L27; estende STR
  e REG senza ridefinirli.
- 2026-11-03 — dopo le revisioni indipendenti (revisore-codice, revisore-sicurezza): `Unknown = 0`; fatti `Untrusted` mai prova
  d'effetto; nuovo tentativo mai su spesa, annullate, frenate o compensate; `RequiredKeys`, scadenza su `ObservedAt`; HMAC con
  chiave dell'host; pending = `ExpectedEffect` senza esito; `Diverged` solo a finestra scaduta.
- 2026-11-03 — rev. 1 — correzioni del critico fresco G8 (MED §3 Postcondition, MED EFV-12, MED EFV-08, LOW Judge senza `now`,
  LOW L8 nei Rapporti, §10 riga nuova dei confini); legge anche L4 e L8.
- 2026-11-03 — rev. 2 — ricontrollo del critico G8 (voce di catena illeggibile, valuta `Money`)
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
