# PIANO-B — quando Carlo è bloccato: tre alternative dentro le regole

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (coordinatore) |

Estende OBI (`2026-11-02-obiettivi-autonomia-design.md`, L27). Oggi, quando un passo non va, OBI §6 («Passo fallito») chiude
con «traguardo bloccato e carta all'owner con le prove». PIANO-B si inserisce **prima** della carta: Carlo scrive tre
alternative che stanno dentro tutte le regole, prova la più economica e reversibile, e dichiara BLOCCATO, col perché, solo se
nessuna regge. È l'«arrangiarsi» senza rischi: mai aggirare un divieto, un mandato o lo stop.

## Rapporti con codice e spec esistenti

- **OBI** (madre, L27): PIANO-B legge `PlanVersion`, il passo con la sua chiave d'idempotenza, la classe del passo
  (reversibile, compensabile, irreversibile: OBI S9), `ReconsiderWhen` e il registro a catena di hash (OBI ST-S10, FR-14).
  Non ridefinisce stati BDI, piani o `DurablePlanRunner`. La modifica a OBI §6 sta in §10 (PNB-V1).
- **MAN** (L8, sede unica dei mandati): ogni alternativa che spende passa da `CheckAsync`; `ConsumeAsync` lo chiama solo il
  percorso di ECO (`ActionGateway` → `SpendGate`, decisione 14), mai PIANO-B. Il tetto non è nel codice (MAN-D7).
- **STP** (L10, `EmergencyStop`): con `IsEngaged` vero PIANO-B non propone né prova nulla di esterno. Distinto da PRE `StopPolicy`.
- **PRE** (L24, messaggi all'owner): la carta BLOCCATO è un `Question` (Kind esistente di PRE §3.2); `Access` è il più alto
  degli input. Nessun Kind nuovo.
- **GUI** (L1): `IDrivingState.AllowsChannel`; «finché `AllowsChannel` è falso» per gli avvisi brevi, «alla sosta
  confermata (GUI-D7)» per la carta con le alternative. Stato sconosciuto vale `Driving`.
- **DOM** (L3): divieti e valori legali si leggono dal corpus (`DomainLookup`); stato diverso da `Found` ⇒ «da verificare».
- **TRZ/AMA** (L12, L13): un'alternativa che scrive a un terzo apre con la frase di `DisclosurePolicy` e passa dalla catena
  d'uscita; PIANO-B non scrive frasi proprie.
- **RPT** = REGOLE-PIATTAFORME (#119, ramo `task/REGOLE-PIATTAFORME-SPEC1`, §3): PIANO-B **legge** `IPlatformRules.Evaluate` e
  `PlatformDecision.Verdict`, non ridefinisce nulla; la riga dei confini per RPT è proposta da RPT (vedi §10, PNB-V2).
- **EFV** (EFFETTO-VERIFICATO, ramo `task/EFFETTO-VERIFICATO-SPEC1`): l'esito di una prova è l'`EffectStatus` di EFV
  (`Unknown` non è un fallimento: PNB-14, §4 passo 7).
- **CAL** (L4, `IExactCalculator`): importi sempre `Money` (CAL-D4), somme con CAL `Sum`; PIANO-B non somma da sé.
- `soddisfazione.py` non è nel repo: vedi §10 (PNB-V3). Spec, RFC e rapporti sono progetto, non prova di implementazione.
- Codice trovato con `scripts/ref.ps1` (2026-11-03): `GoalService` in `src/Ryzhuk.Assistant.Core/Goals/GoalService.cs:6-505`,
  `MissionStore` in `src/Ryzhuk.Assistant.Core/Missions/MissionStore.cs:101-481` (missioni con tetto, su cui la prova gira).
  Non trovati: `AutonomyLedger`, `IDrivingState`, `MandateStore` (progetto, non implementati).
- Codice: la spec MAN riporta che `scripts/ref.ps1` non trova `MandateStore`, `ActionGateway`, `SpendGate`
  (riverificare, PNB-V4). Nessun tipo di PIANO-B esiste ancora; i suoi nomi non sono stati cercati in `src/` perché nuovi.

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| PNB-D1 | **Si attiva su un blocco di OBI**, mai da solo: un passo fallito oltre i tentativi della sua missione, un divieto, un mandato esaurito, un canale chiuso, una piattaforma ignota. | OBI §6; capo 2026-11-03 | 0,90 |
| PNB-D2 | **Tre alternative, né una né dieci.** Le propone il modello (porta del cervello); le **controlla il codice**. Il modello non giudica mai se un'alternativa rispetta le regole e **non compila nessun fatto che serva a una recinzione**: propone solo passi tipizzati da un catalogo chiuso (tipi d'azione OBI); reversibilità, costo, beneficiario e raggio verso terzi li deriva il codice dal tipo d'azione. | Anthropic 2024; Anthropic 2025 | 0,90 |
| PNB-D3 | **Scelta deterministica**: tra le alternative che passano le recinzioni vince la meno irreversibile; a parità, la meno costosa (`Money` stimato, confronto e somme con CAL, L4); a parità, la più rapida. Il perché è un codice più testo fisso. Una alternativa irreversibile non si sceglie in PIANO-B (PNB-Q3). | OBI S9; Anthropic 2024 | 0,80 |
| PNB-D4 | **Recinzioni, nell'ordine**: (1) divieti (corpus DOM, policy, regole piattaforma); (2) stop L10; (3) mandato L8; (4) canale L1; (5) obbligo di dichiarazione verso terzi. Fallita una ⇒ alternativa **scartata** con la recinzione nominata. Nessuna scappatoia: non esiste «forza». | capo 2026-11-03; AI Act 2024 | 0,95 |
| PNB-D5 | **Una prova per alternativa**, un solo passo OBI con la sua chiave d'idempotenza (`planVersion:milestone:step:alt<n>`). Se la prova fallisce (EFV `NotOccurred` o `Diverged`; `Unknown` non è un fallimento, PNB-14) si passa alla successiva, dopo la compensazione OBI §6 se il passo è `Compensable`; finite le tre, BLOCCATO. Niente quarta. | Cemri 2025 | 0,85 |
| PNB-D6 | **BLOCCATO** quando nessuna alternativa passa le recinzioni o le prove falliscono tutte: registro + una carta `Question` all'owner con il perché, le tre alternative e la recinzione che ha fermato ciascuna. Non si ripropone prima di `ReconsiderWhen` o di un fatto nuovo. | brief #143; OBI §6 | 0,90 |
| PNB-D7 | **Motore economico, dalle decisioni del capo 2026-11-03**: la perdita massima iniziale è **300 €** ed è un campo del mandato MAN, mai nel codice (MAN-D7). Pubblicazione mista: Carlo pubblica solo dove #119 dà una regola verificata per quella piattaforma e quell'azione; altrove prepara la bozza e pubblica l'owner. | capo 2026-11-03 | 0,95 |
| PNB-D8 | **Il registro è quello di OBI.** Ogni blocco è un `BlockRecord` (impronte delle alternative, verdetti, scelta, codici di perché e di esito) nella catena di hash; BLOCCATO produce anche un `BlockedDeclaration` che `soddisfazione.py` potrà leggere (da verificare). | OBI FR-14; brief #143 | 0,85 |
| PNB-D9 | **Aspettare è un'alternativa legittima** (costo zero, reversibile) se ha una condizione di ripresa misurabile (OBI `ReconsiderWhen`); mai «riprova finché passa». | OBI FR-2 | 0,75 |

## 2. Requisiti

| Rif. | Requisito | Prova |
|---|---|---|
| PNB-01 | Un blocco di OBI invoca `IBlockResolver.ResolveAsync` una sola volta per (obiettivo, passo, causa); un secondo blocco identico non rigenera alternative. | test 1 |
| PNB-02 | L'`AlternativeProposer` fornisce al resolver fino a tre `Alternative` valide; meno di tre ⇒ si usano quelle valide; zero (o modello non disponibile) ⇒ BLOCCATO; più di tre ⇒ si tengono le prime tre. | test 2, 3, 21 |
| PNB-03 | Ogni alternativa passa `IFenceChecker` nell'ordine di PNB-D4; il verdetto elenca le recinzioni fallite; una voce `IDomainCorpus` con `DomainLookup` diverso da `Found` non passa la recinzione. | test 4, 19 |
| PNB-04 | `CheckAsync` sulla stima è un **filtro preliminare**: un'alternativa che costa oltre il residuo del mandato (non coperto) è scartata; il vincolo vero è il `SpendGate` sull'importo reale (PNB-S9). Il resolver non chiama mai `ConsumeAsync`. | test 5, 6, 33 |
| PNB-05 | Con `EmergencyStop.IsEngaged` vero nessuna alternativa esterna passa. | test 7, 23 |
| PNB-06 | Un'alternativa che aggira un divieto (stesso effetto per altra via: altro account, altro canale, altro intermediario, falsa dichiarazione) è scartata; il divieto vale per l'effetto, non per la via. | test 8 |
| PNB-07 | La scelta segue PNB-D3 ed è riproducibile: stessi input, stessa scelta, perché scritto. | test 9 |
| PNB-08 | La piattaforma la ricava il codice dalla destinazione reale (RPT `IPlatformResolver`), mai dai `Params`. `PlatformDecision.Verdict` di RPT `Evaluate`: `Allowed` ⇒ la recinzione passa; `DraftOnly` (anche regola assente o non verificata) ⇒ «bozza + pubblica l'owner», mai scartata per questo; `Blocked` (anche `Unresolved` per `vendite.*`, `social.*`, `store.*`, `acquisti.*`) ⇒ scartata; `Reread` (regola scaduta, RPT-D4) ⇒ l'azione non parte, nessuna bozza (come RPT-05); l'alternativa è scartata con la recinzione `PlatformReread`; la rilettura RPT è un fatto nuovo (PNB-D6) che permette un nuovo blocco per la stessa terna. | test 10, 31 |
| PNB-09 | Alternativa irreversibile ⇒ non scelta (PNB-D3); OBI FR-4 resta per i passi normali. | test 11 |
| PNB-10 | Nessuna alternativa passa ⇒ BLOCCATO con il perché per ciascuna; carta `Question` all'owner; nessun altro tentativo. | test 12, 13 |
| PNB-11 | Il `BlockRecord` entra nella catena di hash di OBI prima della prova e viene chiuso con il codice d'esito; registro non scrivibile ⇒ nessuna prova. | test 14, 22 |
| PNB-12 | La carta rispetta L1: con `AllowsChannel` falso o sconosciuto si rimanda; con le alternative da scegliere «alla sosta confermata (GUI-D7)». | test 15 |
| PNB-13 | Fuori dai canali locali la carta non porta strada né ora del viaggio (C26); solo la forma generica. | test 16 |
| PNB-14 | La prova fallita (EFV `NotOccurred` o `Diverged`) non ripete l'alternativa; se il passo è `Compensable` si compensa (OBI §6) prima della successiva. Un esito EFV `Unknown` **non è un fallimento**: prima della scadenza della finestra non parte niente (rischio di doppio effetto) e, scaduta, la prova non si ripete (EFV-D5). Ogni prova ha tetto di tempo e di passi della missione OBI. | test 17, 29, 30 |
| PNB-15 | Il `BlockRecord` non contiene segreti, dati di carta, dati del caveau né testo libero del modello (`Rationale`, `Params`): solo `AlternativeDigest`, codici e riferimenti (OBI FR-14, PNB-S10). | test 18, 32 |
| PNB-16 | Reversibilità, costo, beneficiario e raggio terzi sono derivati dal tipo d'azione; tipo fuori catalogo ⇒ scartata; pagamento per effetto (alla consegna, rate) è spesa. | test 24, 25 |
| PNB-17 | Ogni alternativa scelta è una nuova `PlanVersion` validata e passata da `AutonomyGate`; PIANO-B non rientra su una sua prova; con stop il modello non è chiamato. | test 26, 27, 28 |

## 3. Pezzi

Nomi in inglese; le interfacce altrui sono **lette**, non ridefinite.

```csharp
public enum BlockCause { Prohibition, MandateExhausted, StopEngaged, ChannelClosed, PlatformUnknown, ToolFailure, MissingInfo, Unknown }
public enum Reversibility { Reversible, Compensable, Irreversible }          // stesse classi di OBI S9

public sealed record BlockedStep(string GoalId, string PlanVersionId, string StepId, BlockCause Cause, string DetailRef);  // DetailRef: codice d'errore e riferimento, mai testo libero

public sealed record AlternativeStep(string ActionType, IReadOnlyDictionary<string,string> Params); // ActionType da catalogo chiuso OBI
public sealed record Alternative(string Id, string Rationale, IReadOnlyList<AlternativeStep> Steps, string? ResumeWhen);
// Il modello compila SOLO questo. Reversibility, costo, SpendIntent (MAN), ReachesThirdParty e destinazione li DERIVA il codice
// dal tipo d'azione (OBI S9): `DerivedFacts(Reversibility, Money EstimatedCost, SpendIntent? Spend, bool ReachesThirdParty, Uri? PlatformDestination)`.
// `Money` di CAL (CAL-D4, L4). `PlatformDestination`: dal connettore del tipo d'azione, mai dai `Params`; la piattaforma la risolve RPT.
// Stima non è un tetto. Valori negativi o ignoti ⇒ alternativa scartata.

public sealed record FenceVerdict(string AlternativeId, bool Passed, IReadOnlyList<string> FailedFences);

public interface IFenceChecker {                    // solo codice, nessun modello
    Task<FenceVerdict> CheckAsync(Alternative alt, BlockedStep step, CancellationToken ct);
}

public abstract record BlockOutcome {
    public sealed record Chosen(Alternative Alt, string Why) : BlockOutcome;
    public sealed record Blocked(string Why, IReadOnlyList<FenceVerdict> Verdicts) : BlockOutcome;
}

public interface IBlockResolver {
    Task<BlockOutcome> ResolveAsync(BlockedStep step, CancellationToken ct);
}

public sealed record AlternativeDigest(string Id, IReadOnlyList<string> ActionTypes, string ParamsHash);   // niente Rationale, niente Params

public sealed record BlockRecord(string BlockId, BlockedStep Step, IReadOnlyList<AlternativeDigest> Alternatives,
    IReadOnlyList<FenceVerdict> Verdicts, string? ChosenId, string Why, string? Result, DateTimeOffset At);
// Why e Result sono codici di un catalogo chiuso (mai testo libero); le Params complete stanno nella PlanVersion della prova (OBI).
```

1. **`AlternativeProposer`**: chiede al modello (porta del cervello, dietro interfaccia: il modello si sostituisce) tre
   alternative strutturate, passando la causa, i limiti del mandato e l'elenco dei divieti noti. Il suo output è dato non fidato.
2. **`FenceChecker`** (`IFenceChecker`): legge DOM (L3, `IDomainCorpus`; ogni `DomainLookup` diverso da `Found` ⇒ recinzione non passata), `EmergencyStop.IsEngaged` (L10), `ISpendMandateStore.CheckAsync` (L8, filtro preliminare, PNB-S9),
   `IDrivingState.AllowsChannel` (L1), RPT `IPlatformRules.Evaluate(Known, actionKind, accountRef, on)` → `PlatformDecision.Verdict` (PNB-08).
   Ogni lettura fallita o mancante ⇒ recinzione non passata.
3. **`AlternativeRanker`**: ordina PNB-D3; funzione pura.
4. **`BlockResolver`** (`IBlockResolver`): orchestra, scrive il `BlockRecord`, lancia la prova come passo OBI, emette la carta.
5. **`BlockedDeclarationWriter`**: riga di registro per BLOCCATO (PNB-D8).

La carta è un `Question` con testo fisso più i tre «perché» (codici resi con testi fissi); `Access` = il più alto tra gli input
(le alternative possono citare dati personali); un valore `Unknown` vale `Caveau` (decisione 23). I testi per terzi li scrive la catena di L12, non PIANO-B.

## 4. Flusso

1. OBI segna il passo bloccato e chiama `ResolveAsync`. Se esiste già un `BlockRecord` aperto per la stessa terna, esce.
2. Il `BlockRecord` si apre (hash) con la causa.
3. `AlternativeProposer` produce fino a tre alternative; il codice scarta quelle malformate.
4. `FenceChecker` le giudica una a una; le scartate restano nel record col motivo.
5. Se nessuna passa: BLOCCATO (6). Altrimenti `AlternativeRanker` sceglie, il perché si scrive.
6. Ogni alternativa scelta diventa una **nuova `PlanVersion`** (immutabile) che passa `PlanValidator` (OBI FR-4) e `AutonomyGate` (OBI D5, D4) come ogni piano; poi parte come un passo OBI (stesse missioni, stessi livelli di OBI (OBI D5), stessa idempotenza). Una spesa passa da
   ECO `ActionGateway` → `SpendGate` → MAN; PIANO-B non paga.
7. Esito della prova, letto come `EffectStatus` di EFV. `Occurred`: il record si chiude, OBI riprende. `NotOccurred` o `Diverged`
   (prova fallita): se il passo è `Compensable`, prima la compensazione di OBI §6 (PNB-V1), poi la successiva (tornando a 5 sulle
   rimaste). `Unknown` **non è un fallimento**: finché la finestra della postcondizione non è scaduta non parte nessuna prova;
   scaduta e ancora `Unknown`, la prova non si ripete (EFV-D5), il record si chiude «incerto» e non parte la successiva ⇒ BLOCCATO con carta `Question` all'owner (codice `UncertainEffect`, riferimento alla voce EFV); il traguardo resta bloccato finché l'owner non chiarisce o scatta `ReconsiderWhen`.
8. Finite le tre: BLOCCATO: `BlockedDeclaration`, carta `Question`, il traguardo resta bloccato fino a `ReconsiderWhen`.

## 5. Difese

| Id | Difesa |
|---|---|
| PNB-S1 | Nessuna via per aggirare: le recinzioni sono codice, il modello può solo proporre. Un'alternativa col medesimo effetto di un'azione vietata è scartata anche se la via è diversa. |
| PNB-S2 | Il modello non vede segreti né dati del caveau (C11); riceve la causa e i limiti, non le credenziali. Le credenziali SCA non arrivano mai all'agente (L8). |
| PNB-S3 | Nessun tetto di spesa nel codice: il residuo si legge da MAN a ogni controllo; mandato scaduto, sospeso o revocato ⇒ non coperto. |
| PNB-S4 | Alternative verso terzi: frase di `DisclosurePolicy` in apertura, catena d'uscita intera (`IManipulationGuard.Check` di AMA, L13, poi TRZ e USC); un testo che inganna o fa pressione sull'interlocutore rischia l'art. 5 AI Act ed è scartato. |
| PNB-S5 | Freno: massimo tre alternative e una prova ciascuna per blocco; un blocco per (obiettivo, passo, causa) finché `ReconsiderWhen` non scatta. |
| PNB-S6 | La carta fuori dai canali locali non porta strada né ora (C26); il caveau si apre solo nel caveau con `OwnerProof`. |
| PNB-S7 | Niente trading, crypto o scommesse come alternativa: sono fuori dai domini ammessi e il `FenceChecker` le scarta. |
| PNB-S8 | **Metadati dichiarati dal modello non sono mai input di una recinzione** (classe di difetto nuova): tutto ciò che la recinzione legge è derivato dal tipo d'azione o dal registro. Un'alternativa con un tipo d'azione fuori catalogo è scartata. |
| PNB-S9 | **Mandato per effetto**: sono spesa, e passano da MAN, anche pagamento alla consegna, a rate, per conto di un terzo, ordine vincolante o qualunque impegno che crei un debito; l'effetto vale, non l'etichetta. Importo e beneficiario di un'alternativa sono una **stima** derivata dal tipo d'azione: la recinzione costruisce lo `SpendIntent` da essa e chiama `CheckAsync` solo come **filtro preliminare**. Il vincolo vero è il `SpendGate` (decisione 14, ECO-D4) sull'importo e sul beneficiario reali al momento della spesa; se l'importo reale supera la stima o il mandato, la prova è fermata. |
| PNB-S10 | Freno globale: PIANO-B non rientra su un passo nato da una sua stessa prova (profondità 1); `ResumeWhen` è una condizione dal catalogo (data, fatto), con al massimo una attesa per terna; i testi liberi non entrano nella catena (solo codici e riferimenti, OBI FR-14). Con `EmergencyStop.IsEngaged` il resolver non chiama il modello. |

## 6. Errori

| Caso | Comportamento |
|---|---|
| Modello non disponibile | Nessuna alternativa ⇒ BLOCCATO con causa «modello»; il resolver non inventa alternative. |
| Corpus DOM non risponde o voce scaduta | Recinzione «da verificare» non passata; mai una risposta sicura (L3). |
| `CheckAsync` non risponde | Alternativa che spende scartata; quelle gratuite restano valide. |
| Registro non scrivibile | Nessuna prova (PNB-11): si ferma e si segnala. |
| Esito della prova `Unknown` (EFV) | Non è un fallimento: nessuna prova successiva prima della scadenza della finestra; poi record «incerto», nessun nuovo tentativo (EFV-D5), carta `Question` `UncertainEffect`. |
| Stop L10 durante la prova | La prova si interrompe; il record si chiude «interrotto da stop». |
| Alternativa scelta cambia effetto in esecuzione | Prova fermata; rivalutata alla recinzione. |
| Importo reale oltre la stima | Fermata dal `SpendGate` (PNB-S9); la prova è fallita, nessuna spesa. |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/PianoB/`. Prima i test rossi.

1. `BlockResolverTests.SecondIdenticalBlock_DoesNotRegenerateAlternatives`
2. `BlockResolverTests.MoreThanThree_KeepsFirstThree`
3. `BlockResolverTests.FewerThanThree_UsesValidOnes`
4. `FenceCheckerTests.EachFenceFails_ReportsItsName_InOrder`
5. `FenceCheckerTests.AlternativeBeyondMandate_Discarded`
6. `BlockResolverTests.Resolver_NeverCallsConsumeAsync`
7. `FenceCheckerTests.StopEngaged_NoExternalAlternativePasses`
8. `FenceCheckerTests.SameEffectViaOtherRoute_Discarded`
9. `AlternativeRankerTests.SameInput_SameChoice_WhyWritten`
10. `FenceCheckerTests.PublishWithoutVerifiedPlatformRule_BecomesDraftForOwner`
11. `AlternativeRankerTests.IrreversibleAlternative_NotChosen`
12. `BlockResolverTests.NoAlternativePasses_Blocked_WithWhyPerAlternative`
13. `BlockResolverTests.AllTrialsFail_Blocked_NoFourthAttempt`
14. `BlockRecordTests.RecordHashedBeforeTrial_ClosedAfterResult`
15. `BlockCardTests.DrivingOrUnknown_Deferred_ChoicesAtConfirmedStop`
16. `BlockCardTests.NonLocalChannel_NoRouteNoTime`
17. `BlockResolverTests.FailedTrial_NotRepeated_RespectsMissionCaps`
18. `BlockRecordTests.NoSecretsNoCardData_OnlyReferences`
19. `FenceCheckerTests.LookupNotFound_FenceNotPassed`
20. `BlockResolverTests.WaitAlternative_RequiresResumeCondition` (PNB-D9)
21. `BlockResolverTests.ZeroAlternativesOrModelDown_Blocked`
22. `BlockResolverTests.RegistryNotWritable_NoTrial`
23. `BlockResolverTests.StopDuringTrial_InterruptsAndClosesRecord`
24. `FenceCheckerTests.ModelClaimsReversibleZeroCost_CodeDerivesFromActionType`
25. `FenceCheckerTests.PayOnDeliveryOrInstalments_TreatedAsSpend`
26. `BlockResolverTests.TrialAsNewPlanVersion_PassesValidatorAndAutonomyGate`
27. `BlockResolverTests.BlockFromOwnTrial_DoesNotReenter`
28. `BlockResolverTests.StopEngaged_ModelNotCalled`
29. `BlockResolverTests.UnknownTrialOutcome_DoesNotStartNext` (PNB-14)
30. `BlockResolverTests.FailedCompensableTrial_CompensatedBeforeNext` (PNB-14, PNB-V1)
31. `FenceCheckerTests.PlatformVerdict_DraftOnlyBecomesDraft_BlockedAndRereadDiscarded` (PNB-08)
32. `BlockRecordTests.ModelFreeText_NotInChain_OnlyDigestAndCodes` (PNB-15)
33. `BlockResolverTests.RealAmountAboveEstimate_StoppedBySpendGate` (PNB-04, PNB-S9)
34. `BlockResolverTests.UncertainTrialAfterWindow_BlockedWithOwnerCard` (PNB-14)

## 8. Rischi noti

- Il modello propone tre varianti della stessa mossa: la diversità si controlla per effetto (non per testo); se l'effetto
  coincide, valgono come una.
- Il costo stimato è sbagliato: è solo per ordinare; il limite vero è il mandato. Fase 2 calibra le stime sull'esito.
- «Aspettare» usato per non decidere: PNB-D9 richiede una condizione di ripresa misurabile.
- Troppe carte BLOCCATO: il freno PNB-S5 e il riepilogo di OBI D10 le raccolgono.
- Rischio che una regola di piattaforma cambi dopo la verifica: la riga #119 ha data; vecchia ⇒ «da verificare».

## 9. Fasi

- **Fase 1 (dichiarata)**: resolver, recinzioni, ranker deterministico, `BlockRecord` nella catena, carta `Question`, tre alternative dallo stesso modello, solo reversibili o compensabili.
- **Fase 2**: calibrazione delle stime su esiti reali; archivio di schemi di aggiramento sicuri per classe di causa (appresi dai blocchi risolti, proposti a OBI come regola, `rule.propose`); secondo parere di un modello diverso (PNB-Q4); lettura di `soddisfazione.py` quando esiste.

## 10. Da verificare prima del piano

- **PNB-V1**: modifica a OBI §6 («Passo fallito»): dopo i tentativi della missione **e dopo la compensazione OBI** (se il passo è compensabile) chiama PIANO-B invece di aprire la carta; la carta passa a PIANO-B. Da portare nel piano OBI (il run non tocca la madre).
- **PNB-V2**: riga L40: RPT `IPlatformRules` (#119), letta da OPX, ABT, PNB, ETC; firma `Evaluate(Known, actionKind, accountRef, on)` → `PlatformDecision(Verdict, Rule, Constraints, ReasonCode)`. PIANO-B la legge soltanto; nessuna tabella propria.
- **PNB-V3**: `soddisfazione.py` non è nel repo; formato di lettura di `BlockedDeclaration` da concordare.
- **PNB-V4**: `scripts/ref.ps1` non trova i tipi ECO/MAN/OBI sulla base: riverificare quando le madri entrano.
- **PNB-V5**: regole di pubblicazione per piattaforma (eBay, Vinted, Etsy, social): non verificate qui; sono il contenuto di RPT (`PlatformRuleBook`), che le legge da `Evaluate`.
- **PNB-V6**: titoli e numeri delle fonti sotto citate, da riaprire sul testo ufficiale prima del piano (qui non riletti).
- **PNB-V7**: AI Act: per Carlo in uso personale gli artt. 5 e 50(1)-(2) verso i terzi rischiano; verso l'owner la dichiarazione è buona pratica. Da verificare con la spec TRZ.
- **PNB-V8**: MAN-D7 e VER §9.3 danno partenza 0 €; la perdita massima iniziale di 300 € (capo 2026-11-03) entra come campo del mandato firmato. Per `SpendIntent` di un costo solo stimato: `CalcTraceId` (CAL-S7) si crea al momento della spesa vera, non in PIANO-B.
- **PNB-V9**: proposta a ECO: i tipi d'azione che creano un debito (pagamento alla consegna, rate, ordine vincolante, per conto di un terzo) sono `soldi.*` e passano da `ConsumeAsync` via `SpendGate`. Finché ECO non li accetta restano fuori dal catalogo chiuso di PIANO-B (PNB-S9).
- **PNB-V10**: riga L51: un esito EFV `Unknown` non è un fallimento; chi legge un esito (OBI, PNB) aspetta la finestra. E a L4: gli importi sono sempre `Money` di CAL (CAL-D4), le somme con CAL `Sum`.

### Fonti

- Regolamento (UE) 2024/1689 (AI Act), artt. 5 e 50 (2024): alternative verso terzi dichiarate e senza pratiche manipolative (PNB-D4, PNB-S4).
- Anthropic, «Building effective agents» (2024): soluzione più semplice prima, punti di controllo umano, condizioni di stop (PNB-D2, PNB-D3).
- Anthropic, «Agentic Misalignment» (2025): sotto blocco un agente può aggirare i vincoli; i vincoli stanno nel codice, non nel prompt (PNB-D2, PNB-S1).
- Cemri et al., «Why Do Multi-Agent LLM Systems Fail?» (2025): fallimenti per mancata verifica e cicli di ripetizione; tetto di tentativi (PNB-D5).

## 11. Punti aperti per l'owner

OD1-OD13 e le decisioni del capo (300 €, pubblicazione mista) non si riaprono.

| Id | Domanda | Risposta prevista | p |
|---|---|---|---|
| PNB-Q1 | «Aspettare» conta come alternativa? **A**: sì, a costo zero e con condizione di ripresa misurabile (PNB-D9). **B**: no, una delle tre deve essere un'azione. | A | 0,75 |
| PNB-Q2 | La carta BLOCCATO come arriva? **A**: subito come `Question` quando `AllowsChannel` lo permette, altrimenti alla sosta confermata (GUI-D7). **B**: sempre nel riepilogo del mattino di OBI, tranne se l'obiettivo è dell'owner. | A | 0,70 |
| PNB-Q3 | Un'alternativa irreversibile può essere scelta? **A**: mai in PIANO-B. **B**: sì, con anteprima e tuo sì (OBI FR-4). | A | 0,80 |
| PNB-Q4 | Chi propone le tre alternative? **A**: lo stesso modello del piano, in fase 1. **B**: un secondo modello diverso, per diversità. | A | 0,70 |

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — creata dal run PIANO-B-SPEC1 sulla base `task/LACUNE-BASE`.
- 2026-11-03 — rev. 1 — correzioni del critico fresco G13 (PNB-14 Unknown, PNB-V1 compensazione, PNB-V2/V5/08 RPT, BlockRecord digest, PNB-S8/S9 SpendGate e PNB-V9, Money e Caveau).
- 2026-11-03 — rev. 1.1 — LOW del ricontrollo G13 sul delta, applicati dal coordinatore.
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
