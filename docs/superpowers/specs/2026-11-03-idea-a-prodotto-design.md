# IDEA-A-PRODOTTO — dall'opportunità al prodotto: ricerca utenti, PRD di una pagina, prezzi da provare

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud IDEA-A-PRODOTTO-SPEC1) |

Spec #139 del rapporto «Carlo affari creatività e software». Solo documento: nessun codice. **IAP possiede nessuna riga dei
confini**; legge L4 (CAL), L23 (P11), L27 (le estensioni citano la madre) e L38 (`IModuleSwitch.IsEnabled`, come OPX-S2). IAP è un'**estensione** di OPX #121 (scheda
opportunità ed esperimenti, già in codice) e il ponte verso HRP #128 (harness di progetto, spec non ancora scritta):
non ridefinisce né l'uno né l'altro. Comune e confini: `docs/research/briefs/LACUNE-comune.md`, `LACUNE-confini.md`,
`LACUNE-decisioni-rev17.md`.

Il percorso, in una riga: **scheda OPX promossa → sintesi della ricerca utenti con fonti → PRD di una pagina con criteri
verificabili → prezzi «da provare» → consegna a HRP**. Il prezzo non diventa un fatto finché non lo prova un esperimento OPX.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (`scripts/ref.ps1`, base `30400024`):

| Simbolo | Dove | Cosa fa oggi | Uso qui |
|---|---|---|---|
| `Opportunity` | `src/Ryzhuk.Assistant.Core/Opportunities/OpportunityModels.cs:49-76` | Riga del registro: categoria, titolo, `Evidence`, costo, ricavo atteso a 90 giorni, probabilità, rischio, `Status`. | Il PRD parte da una sua riga: `OpportunityId`. |
| `OpportunityStatuses` | `…/Opportunities/OpportunityModels.cs:3-12` | `candidate`, `shortlisted`, `rejected`, `experimenting`. | Non decide la promozione (la decide `CardState.Promoted` di OPX, IAP-D2): serve solo a leggere `rejected` (IAP-14). |
| `OpportunityService` | `…/Opportunities/OpportunityService.cs:8-314` | Crea, aggiorna, cambia stato; rifiuta sotto il pavimento di legalità. | IAP legge, non scrive la scheda. |
| `OpportunityExperiment` | `…/OpportunityExperiments/OpportunityExperimentModels.cs:104-123` | Esperimento: ipotesi, metrica, `Target`, `BudgetEur`, scadenza, condizioni di stop, `ActualValue`, `Decision`. | Unica prova di un prezzo (IAP-D4). |
| `ExperimentStatuses`, `ExperimentDecisions` | `…/OpportunityExperimentModels.cs:5-14`, `:16-24` | `proposed`/`approved`/`rejected`/`closed`; `keep`/`scale`/`kill`. | Un prezzo è provato solo con esperimento `closed`, `keep`/`scale` e `OpportunityResult.Mode` `Confirmatory` (IAP-D4). |
| `ExperimentActionKinds` | `…/OpportunityExperimentModels.cs:26-37` | `none`, `spend`, `contact`, `publish`, `signup`, `commitment`. | Ogni passo di IAP che esce da Carlo ha uno di questi tipi: nessun tipo nuovo. |
| `OpportunityExperimentService` | `…/OpportunityExperiments/OpportunityExperimentService.cs:10-543` | Ciclo dell'esperimento con approvazione per azione. | IAP propone esperimenti qui, non ha un ciclo proprio. |

Simboli **non trovati** da `ref.ps1`: `IExactCalculator`, `IDomainCorpus`, `MandateStore`, `SpendGate`, `ActionGateway`,
`IDrivingState`: spec di progetto, non codice.

**Spec e pezzi altrui** (citati, mai ridefiniti):
- **OPX #121** (`task/OPPORTUNITA-ED-ESPERIMENTI-SPEC1`): `IOpportunityCardService`, `OpportunityCard` (`CardState`,
  `Economics` con `CalcTraceId`, OPX-02/06), allowlist di categorie (OPX-17), `ExperimentCharter.MaxLossCents` (OPX-08),
  `OpportunityResult` (`Mode`, `Outcome`, OPX-13/15); simulati `NotEvidence` (OPX-D3). IAP aggiunge solo il PRD a valle.
- **HRP #128** (rapporto): spec con criteri verificabili, ADR, stato persistente. Il PRD è l'ingresso di HRP; il formato
  di consegna lo definisce HRP (§10 punto 1).
- **ECO** (`task/ECONOMIA-SPEC1`, `2026-11-02-economia-carlo-design.md`): ECO-D2 (si guadagna con lavoro vero, linee
  scelte dalla misura), ECO-D4 (un solo cancello di spesa: `ActionGateway` → `SpendGate` → MAN), ECO-D10 (business plan con
  numeri citati). Il PRD è l'unità di prodotto sotto il business plan.
- **MAN** (L8): `CheckAsync` (lo usa OPX, non IAP). Decisione del capo 2026-11-03: perdita massima iniziale **300 €**, nel mandato;
  MAN-D7 vieta il tetto nel codice. IAP non conosce il numero.
- **RPT #119** (`task/REGOLE-PIATTAFORME-SPEC1`): `IPlatformRules.Evaluate(Known, actionKind, accountRef, on)` con
  `PlatformVerdict` `Allowed`/`DraftOnly`/`Blocked`/`Reread` (RPT-D2, RPT-D3); oggi senza riga nei confini (§10 punto 2).
- **ETC #123** (`task/ETICHETTE-CONTENUTI-SPEC1`): `IPublicationGate.EvaluateAsync` → `GateToken` (ETC-01/04).
- **CAL** (L4): `IExactCalculator.Evaluate`, `Operations` con `Subtract` e `Divide`; importi `Money` (CAL-D4). **DOM** (L3): tariffe e commissioni.
- **P11** (L23): il PRD è un `kind` in P11, nessun deposito nuovo. **GUI** (L1): `IDrivingState.AllowsChannel`.
- **PRE** (L24): Kind `Question`, `FollowUp`. **TRZ** (L12): frase di `DisclosurePolicy.For(...)`.

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| IAP-D1 | **Il PRD è una pagina con campi fissi**, non un documento libero: problema, utente, sintesi ricerca, ambito, fuori ambito, criteri, prezzi da provare, rischi. Più di una pagina (circa 600 parole) è rifiutato. Importi sempre `Money` di CAL (CAL-D4). | rapporto #139 | 0,85 |
| IAP-D2 | **Senza scheda OPX promossa il PRD non parte.** Promossa = `IOpportunityCardService` → `OpportunityCard.State == CardState.Promoted` (OPX-02/03, già filtrata dall'allowlist OPX-17: trading, cripto e scommesse non arrivano mai qui). `Opportunity.Status` (`shortlisted` compreso) non basta; `Draft`, `Evidenced`, `Parked` e `rejected` bloccano. | rapporto #121; OPX-03/17; ECO-D10 | 0,90 |
| IAP-D3 | **La ricerca utenti è sintesi con fonti, non opinione.** Ogni constatazione ha `SourceRef` e data; i clienti simulati (modello) valgono come spunto, mai come prova: `FindingKind.Simulated` = `SignalKind.Synthetic` di OPX (`Real` falso, `NotEvidence`, OPX-D3/05) e non conta per il minimo. | rapporto #121; Park 2024 | 0,85 |
| IAP-D4 | **Prezzo non provato ⇒ resta ipotesi.** Un prezzo passa a `Tested` solo con un esperimento OPX `closed`, `Outcome` `Keep`/`Scale` e `Mode` `Confirmatory`, misura reale e ricevuta; `Directional` e `Censored` restano `Hypothesis` (contati nel PRD come «prova direzionale/censurata», non scartati). Ogni testo lo dice «da provare». | rapporto #139 | 0,90 |
| IAP-D5 | **Pubblicazione mista** (decisione del capo 2026-11-03): decide solo RPT #119 (`IPlatformRules.Evaluate`). Carlo pubblica **solo con `Allowed`** (RPT-D3: fonte primaria letta per intero, non scaduta); `DraftOnly` ⇒ bozza e pubblica l'owner; `Blocked`, `Reread` o `DraftsAllowed` falso ⇒ nessuna bozza. | decisione del capo; RPT-D2, RPT-D3 | 0,95 |
| IAP-D6 | **Perdita massima nel mandato, mai nel codice** (decisione del capo 2026-11-03: 300 € iniziali; MAN-D7). IAP non ha costanti di spesa: ogni passo `spend` passa da `ActionGateway` → `SpendGate` → MAN. | decisione del capo; ECO-D4 | 0,95 |
| IAP-D7 | **Conti sempre con CAL** (L4), letti da `OpportunityCard.Economics` di OPX (OPX-D4): margine, punto di pareggio, rientro; IAP non li rifà. Valori di legge e commissioni da DOM (L3); con stato diverso da `Found` nessun numero, «da verificare». | L3, L4 | 0,90 |
| IAP-D8 | **Il PRD vive in P11** come `kind` `product_brief` versionato (L23); copia Markdown generata solo alla consegna a HRP. | L23 | 0,80 |
| IAP-D9 | **Fase 1 senza persone reali**: ricerca da fonti pubbliche e dal fascicolo dell'owner. Interviste e test con terzi sono fase 2 (dati di terzi: DTZ, trasparenza: TRZ). | AI Act art. 50; GDPR | 0,80 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| IAP-01 | `IProductBriefService.DraftAsync(opportunityId)` crea un PRD in `Draft` solo se `OpportunityCard.State == Promoted` (IAP-D2). |
| IAP-02 | Il PRD ha i campi di IAP-D1 e al massimo 600 parole di contenuto libero. |
| IAP-03 | La sintesi ha almeno `MinFindings` constatazioni non simulate, ciascuna con `SourceRef` e `ObservedOn`; il minimo è configurazione (IAP-Q1). |
| IAP-04 | Ogni criterio di accettazione ha un controllo eseguibile (`Test`, `Command`, `Metric` o `OwnerObservation`) e un esito atteso; senza, il PRD non esce da `Draft`. |
| IAP-05 | Ogni ipotesi di prezzo ha `State` `Hypothesis` all'inizio e non può diventare `Tested` senza `ExperimentId` che risponda a IAP-D4. |
| IAP-06 | I conti del PRD (margine, pareggio, rientro) sono quelli di `OpportunityCard.Economics` con il loro `CalcTraceId` (OPX-06, CAL); mai dal modello, mai rifatti da IAP. |
| IAP-07 | Il PRD in `AwaitingOwner` è un'approvazione: va all'owner con Kind `Question` (L24), non `Idea`, con `Access` il più alto degli input (minimo `Personal`), e si rimanda alla sosta confermata (GUI-D7). |
| IAP-08 | L'esperimento che prova un prezzo è proposto a OPX con ipotesi, metrica, soglia, scadenza e regola di stop; il tetto lo fissa OPX in `ExperimentCharter.MaxLossCents` ≤ residuo letto da MAN `CheckAsync` (OPX-08; senza mandato `MaxLossCents = 0`). IAP non ha `BudgetEur`, somme né consumo. Finché `OpportunityExperimentService.RequestAction` (`OpportunityExperimentService.cs:192-202`) non chiama `SpendGate`→MAN, ogni passo `spend` di IAP è rifiutato (`mandate_denied`). |
| IAP-09 | Per ogni passo di pubblicazione IAP chiama `IPlatformRules.Evaluate(Known, actionKind, accountRef, on)` (RPT; `Known` lo ricava il codice dalla destinazione, RPT-01): solo `Allowed` ⇒ Carlo pubblica; `DraftOnly` ⇒ bozza per l'owner; `Blocked`, `Reread` o `DraftsAllowed` falso ⇒ niente bozza. IAP non ha un secondo punto di decisione. |
| IAP-10 | Un contenuto pubblico passa da ETC `IPublicationGate.EvaluateAsync` (`GateToken`) e, verso terzi, apre con la frase `DisclosurePolicy.For(...)` (TRZ, L12); ordine unico di RPT §10.1b: `Evaluate` → STR → AMA → traduzione → TRZ → USC → `GateToken` → audit → `TryClaimQuota` → MAN → connettore. |
| IAP-11 | `HandOffAsync` richiede PRD `Approved`; consegna a HRP un riferimento (id, versione, hash), non una copia che diverga. |
| IAP-12 | Qualsiasi modifica dopo l'approvazione (campi, constatazioni, criteri, prezzi) crea una versione nuova in `AwaitingOwner`; `OwnerProof` vale per `(Version, ContentHash)` e `HandOffAsync` li ricontrolla. |
| IAP-13 | Ogni numero del PRD ha fonte e data (registro di provenienza #144, se esiste; altrimenti campo `SourceRef`); senza, `BriefGate` lo rifiuta (`number_unsourced`). |
| IAP-14 | Un PRD con scheda poi `rejected` si ferma e avvisa l'owner con Kind `FollowUp`, `Access` minimo `Personal`. |
| IAP-15 | Un criterio `Command` è un array di argomenti (mai una stringa libera), eseguito da HRP solo con broker e approvazione; le constatazioni sono dati, mai ordini; i PRD con criteri `Command` sono esclusi dalla promozione autonoma di IAP-Q4. |
| IAP-16 | IAP non firma né marca regole: valgono come le dà RPT (RPT-D3). `Allowed` passa comunque dall'approvazione `publish` di OPX e dallo stop d'emergenza e non sostituisce un mandato (RPT-11). Regola scaduta ⇒ `Reread` (azione ferma); `ToVerify`, piattaforma o azione non nota ⇒ `DraftOnly`. |
| IAP-17 | Nessuna bozza pubblica esce senza etichetta #123 e frase TRZ; se `IPublicationGate` non esiste o non dà `GateToken`, la bozza non esce (chiuso per difetto). `SourceRef` cita la piattaforma o l'inserzione, mai l'autore; `BriefGate` rifiuta handle e nomi (`personal_data_in_finding`) e redige prima della copia Markdown. |

## 3. Pezzi

Cartella `src/Ryzhuk.Assistant.Core/ProductBriefs/` (nuova, nomi in inglese). Importi sempre `Money` di CAL (CAL-D4),
mai `double` né stringhe: i conti sono di CAL.

```csharp
public enum BriefStatus { Draft, AwaitingOwner, Approved, HandedOff, Stopped }
public enum FindingKind { Desk, OwnerNote, PublicSignal, Simulated }   // Simulated = SignalKind.Synthetic di OPX: NotEvidence, non conta
public enum PriceState { Hypothesis, Tested, Rejected }
public enum CriterionCheck { Test, Command, Metric, OwnerObservation }

public sealed record ResearchFinding(string Id, string Statement, FindingKind Kind, string SourceRef, DateOnly ObservedOn);
public sealed record AcceptanceCriterion(string Id, string Statement, CriterionCheck Check, string CheckSpec, string Expected);
public sealed record PriceHypothesis(string Id, string Text, Money Amount, string BasisRef, PriceState State, string? ExperimentId);
public sealed record ProductBrief(string Id, string OpportunityId, int Version, BriefStatus Status, string Problem, string TargetUser,
    IReadOnlyList<ResearchFinding> Findings, string Scope, string NonGoals, IReadOnlyList<AcceptanceCriterion> Criteria,
    IReadOnlyList<PriceHypothesis> Prices, IReadOnlyList<string> Risks, string ContentHash);
public sealed record BriefVerdict(bool Ok, IReadOnlyList<string> Reasons);   // motivi con codice stabile

public interface IProductBriefService
{
    Task<ProductBrief> DraftAsync(string opportunityId, CancellationToken ct);
    Task<ProductBrief> AddFindingAsync(string briefId, ResearchFinding finding, CancellationToken ct);
    Task<ProductBrief> SubmitAsync(string briefId, CancellationToken ct);              // → AwaitingOwner, Kind Question
    Task<ProductBrief> ApproveAsync(string briefId, OwnerProof proof, CancellationToken ct);
    Task<BriefHandOff> HandOffAsync(string briefId, CancellationToken ct);              // solo Approved
}
public sealed record BriefHandOff(string BriefId, int Version, string ContentHash, DateTimeOffset At);
```

- `BriefGate.Evaluate(ProductBrief, OpportunityCard, Opportunity, IReadOnlyList<OpportunityExperiment>, IReadOnlyList<OpportunityResult>)`
  → `BriefVerdict`: funzione pura, applica IAP-D2, IAP-D3, IAP-D4 e IAP-02…05; non scrive nulla.
- `PriceProof`: collega `PriceHypothesis.ExperimentId` a un `OpportunityExperiment` (`Status` `closed`, `Decision`
  `keep`/`scale`, `ActualValue` presente) e al suo `OpportunityResult`: `Tested` solo con `Outcome` `Keep`/`Scale` e
  `Mode == Confirmatory`; `Directional` e `Censored` restano `Hypothesis` e il PRD li conta come «prova direzionale/censurata».
- **Nessun `UnitEconomics` in IAP**: margine, pareggio e rientro sono `OpportunityCard.Economics` di OPX (`UnitEconomics`,
  `SourcedNumber`, `CalcTraceId`); se un valore DOM non è `Found` il numero manca («da verificare»).
- `ProductBriefRepository`: mappa `ProductBrief` su un `kind` P11 (L23), nessun deposito nuovo.
- `BriefHandOff` è **solo proposta** (pezzo di HRP, §10 punto 1), non definizione. RPT `IPlatformRules` non è nei confini
  (§10 punto 2): finché RPT non esiste vale `DraftOnly` per tutto.

## 4. Flusso

1. Una scheda OPX diventa `Promoted` (OPX-03, allowlist OPX-17). `DraftAsync` crea il PRD (`BriefGate`: IAP-D2).
2. Carlo raccoglie constatazioni da fonti pubbliche e dal fascicolo dell'owner (`AddFindingAsync`); ogni voce ha fonte e data.
3. Conti: IAP legge `OpportunityCard.Economics` (CAL con valori DOM, L3); con stato diverso da `Found` il numero manca.
4. Carlo scrive problema, ambito, criteri e prezzi «da provare». `BriefGate` verifica minimo di fonti e criteri verificabili.
5. `SubmitAsync` propone il PRD all'owner (Kind `Question`, `Access` il più alto degli input, minimo `Personal`). Con il mezzo in marcia
   (`IDrivingState`, stato sconosciuto = `Driving`) la proposta e ogni domanda si rimandano alla sosta confermata (GUI-D7); l'avviso
   breve si rimanda finché `AllowsChannel` è falso.
6. L'owner approva (`ApproveAsync`, `OwnerProof`). Carlo propone a OPX un esperimento per provare il prezzo; OPX fissa `MaxLossCents` ≤ residuo MAN
   `CheckAsync`; la spesa passa da `ActionGateway` → `SpendGate` → MAN.
7. Per ogni uscita pubblica `IPlatformRules.Evaluate`: `Allowed` ⇒ Carlo pubblica dentro il livello raggiunto, nell'ordine di RPT §10.1b
   (cancello #123 e `GateToken` inclusi); `DraftOnly` ⇒ prepara la bozza e pubblica l'owner; `Blocked`, `Reread` o `DraftsAllowed` falso ⇒ nessuna bozza.
8. L'esperimento si chiude: `PriceProof` porta il prezzo a `Tested` (`Confirmatory`) o `Rejected`; `Directional` e `Censored` restano ipotesi. Un prezzo mai provato resta «da provare».
9. `HandOffAsync` consegna a HRP riferimento e hash; HRP costruisce spec e lista funzioni dal PRD.

## 5. Difese

- **IAP-S1** Nessuna costante di spesa o di perdita nel codice (IAP-D6); un test cerca numeri di importo nei sorgenti di `ProductBriefs/`.
- **IAP-S2** I clienti simulati non entrano nel minimo di fonti né in un prezzo (`FindingKind.Simulated` = `SignalKind.Synthetic`, `NotEvidence`, OPX-D3).
- **IAP-S3** I dati personali di chi ha scritto recensioni o messaggi pubblici non entrano nelle constatazioni: si salva l'enunciato aggregato, mai nome o handle (EDPB 28/2024; GDPR «rischia» su profilazione di individui).
- **IAP-S4** I contenuti generati da modello per terzi portano etichetta AI e frase TRZ: AI Act art. 50 «rischia» verso i terzi anche in uso personale; verso l'owner è buona pratica.
- **IAP-S5** Un solo punto decide la pubblicazione: RPT `IPlatformRules.Evaluate`; IAP non ne ha un secondo. Solo `Allowed` pubblica; una regola non verificata è «da verificare», mai un permesso.
- **IAP-S6** Un testo rivolto a un terzo esce da AMA → TRZ `OutboundDisclosureGuard` → USC (L12), come ogni documento di Carlo.
- **IAP-S7** Il PRD non contiene segreti, credenziali o il nome del datore di lavoro dell'owner (OD3: «dipendente a tempo indeterminato»).
- **IAP-S8** Un prezzo, un conto o una norma senza fonte datata resta fuori dal PRD; il non verificato è «da verificare».
- **IAP-S9** Niente esperimento, spesa o pubblicazione se `IModuleSwitch.IsEnabled` (L38) del modulo è falso (come OPX-S2): il modulo nasce spento.

## 6. Errori

| Errore | Codice | Effetto |
|---|---|---|
| Scheda non promossa o inesistente | `opportunity_not_promoted` | nessun PRD; avviso breve |
| Meno di `MinFindings` non simulate | `insufficient_research` | resta `Draft` |
| Criterio senza controllo eseguibile | `criterion_not_verifiable` | resta `Draft` |
| Prezzo `Tested` senza esperimento valido | `price_not_proven` | torna a `Hypothesis` |
| CAL non disponibile o stato DOM non `Found` | `calc_unavailable` | conto «da verificare» |
| Verdetto RPT diverso da `Allowed` | `rule_unverified` | `DraftOnly` ⇒ bozza; `Blocked`/`Reread` ⇒ niente bozza |
| Modulo spento (L38) | `module_disabled` | nessun passo esterno |
| Mandato assente o esaurito | `mandate_denied` | nessuna spesa; esperimento in attesa dell'owner |
| Scheda poi `rejected` | `opportunity_rejected` | PRD `Stopped`, Kind `FollowUp` |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/ProductBriefs/` (unitari, orologio e modello finti, nessun Slow):
- `BriefGateTests.Candidate_OpportunityDoesNotStart` (IAP-D2, IAP-01)
- `BriefGateTests.ShortlistedNotPromoted_DoesNotStart` (IAP-D2: `Opportunity.Status` `shortlisted` ma `CardState` non `Promoted`, o categoria fuori allowlist OPX-17 ⇒ nessun PRD)
- `BriefGateTests.PromotedCard_Starts` (IAP-01)
- `BriefGateTests.SimulatedFindings_DoNotCountForMinimum` (IAP-D3, IAP-S2)
- `BriefGateTests.CriterionWithoutCheck_StaysDraft` (IAP-04)
- `BriefGateTests.OverSixHundredWords_IsRejected` (IAP-02)
- `PriceProofTests.PriceWithoutClosedExperiment_StaysHypothesis` (IAP-D4, IAP-05)
- `PriceProofTests.ClosedKeepExperiment_MakesPriceTested` (IAP-D4)
- `PriceProofTests.KilledExperiment_MakesPriceRejected` (IAP-D4)
- `PriceProofTests.CensoredOrDirectional_StaysHypothesisCounted` (IAP-D4, IAP-05: `Directional`/`Censored` ⇒ `Hypothesis`, contati nel PRD)
- `ProductBriefServiceTests.Numbers_ComeFromCardEconomicsWithCalcTraceId` (IAP-06)
- `ProductBriefServiceTests.DomainValueNotFound_GivesNoNumber` (IAP-D7)
- `PlatformGateTests.NonAllowedVerdict_NeverPublishes` (IAP-D5, IAP-09: `DraftOnly` ⇒ bozza; `Blocked`, `Reread`, `DraftsAllowed` falso ⇒ niente bozza)
- `PlatformGateTests.AllowedVerdict_Publishes` (IAP-D5)
- `BriefGateTests.NumberWithoutSourceAndDate_IsRejected` (IAP-13)
- `ProductBriefSourceTests.NoSpendConstantsInSources` (IAP-S1, IAP-D6)
- `ProductBriefServiceTests.Submit_SendsQuestionKind_DeferredWhileDriving` (IAP-07)
- `ProductBriefServiceTests.UnknownDrivingState_DefersProposal` (IAP-07)
- `ProductBriefServiceTests.ChangedCriterion_ReturnsToAwaitingOwner` (IAP-12)
- `ProductBriefServiceTests.HandOff_RequiresApproved` (IAP-11)
- `ProductBriefServiceTests.RejectedOpportunity_StopsBrief_FollowUpPersonalAccess` (IAP-14)
- `ProductBriefRepositoryTests.StoresAsP11Kind_NoNewStore` (IAP-D8)
- `ProductBriefServiceTests.SpendWithoutMandate_IsDenied` (IAP-08, IAP-D6)
- `ProductBriefServiceTests.ProposedExperiment_LeavesMaxLossToOpx` (IAP-08: IAP non imposta importi né `BudgetEur`)
- `ProductBriefServiceTests.ModuleSwitchOff_NoExperimentOrPublication` (IAP-S9, L38)
- `ProductBriefServiceTests.AddFindingOnApproved_CreatesNewVersionAwaitingOwner` (IAP-12)
- `ProductBriefServiceTests.HandOff_ChecksProofHash` (IAP-12, IAP-11)
- `BriefGateTests.CommandCriterion_MustBeArgumentArray` (IAP-15)
- `PlatformGateTests.ExpiredRule_Reread_UnknownPlatform_DraftOnly` (IAP-16, IAP-S5)
- `PlatformGateTests.Allowed_StillNeedsPublishApproval` (IAP-16)
- `BriefGateTests.FindingWithHandle_IsRejected` (IAP-17, IAP-S3)
- `BriefGateTests.PublicDraftWithoutGateToken_DoesNotExit` (IAP-17, IAP-10, IAP-S4)

## 8. Rischi noti

- Le prove sui metodi spec-driven sono per ora soprattutto di venditori (rapporto #128): il PRD è un'ipotesi di lavoro.
- Clienti sintetici deboli su prezzo e domanda: usati solo per formulare domande.
- Con budget piccoli la misura è solo direzionale: l'esito dice «direzione», non «verità statistica».
- Il tetto di perdita iniziale è un numero del capo nel mandato; se il mandato cambia, cambia l'esperimento, non il codice.
- Software venduto a clienti: la nuova direttiva sulla responsabilità per danno da prodotto estende la nozione di prodotto al software (Dir. (UE) 2024/2853) e il regolamento sulla cyber-resilienza riguarda i prodotti con elementi digitali messi a disposizione sul mercato (Reg. (UE) 2024/2847): se Carlo vende software ai clienti **rischia** obblighi del fabbricante; per l'uso personale dell'owner non si applicano. Date e soglie: §10.
- L'AI Act art. 50 si applica ai contenuti per terzi (inserzioni, pagine): senza etichetta **rischia** la sanzione amministrativa.

## 9. Fasi

**Fase 1** (dichiarata): `ProductBrief`, `BriefGate`, `PriceProof`, repository P11; conti letti da `OpportunityCard.Economics`; ricerca da fonti pubbliche e dal fascicolo
dell'owner; ogni uscita è bozza (`DraftOnly`: RPT non c'è); approvazione dell'owner e consegna a HRP come riferimento.
**Fase 2**: IAP legge `IPlatformRules.Evaluate` di RPT #119 e pubblica dove il verdetto è `Allowed`; interviste e liste d'attesa dichiarate con terzi (DTZ, TRZ, ECO `contact`).
**Fase 3**: confronto automatico di più prezzi in esperimenti paralleli (solo dopo NEG #59); revisione mensile dei PRD con i risultati reali (ECO-D10).

## 10. Da verificare prima del piano

1. **Pezzo condiviso mancante — ingresso HRP.** I confini non definiscono come HRP #128 riceve il PRD: proposta `BriefHandOff` (§3) come riferimento; la forma definitiva è di HRP.
2. **Pezzo condiviso mancante — RPT #119.** Proposta: righe L40 e L43 per RPT `IPlatformRules.Evaluate`, più l'ordine unico di pubblicazione (RPT §10.1/1b), con la posizione di `IBrandGate` (MRC); IAP legge, RPT ne è proprietaria.
3. **Business plan ECO-D10** e `RevenueDesk`: se il PRD aggiorna il business plan o lo alimenta soltanto; modifica alla madre ECO, da scrivere nel piano.
4. **Cancello etichette #123 e registro #144**: proposta di riga L41 per ETC `IPublicationGate.EvaluateAsync`/`GateToken`; il registro #144 non è nei confini: se non esiste alla fase 1, il PRD usa `SourceRef`.
5. **CAL**: la firma minima dà `Subtract` e `Divide`; se `Operations` include `Multiply` e arrotondamento (margine su quantità) da verificare nella spec CAL.
6. **MAN-D7**: testo e valore (300 €) della decisione stanno nel mandato; la spec MAN non letta qui, da verificare che il tetto sia per mandato e non per esperimento.
7. **Direttiva (UE) 2024/2853, Reg. (UE) 2024/2847, AI Act art. 50**: date di applicazione, ambito per un software venduto da una persona fisica e proroghe; non verificate sui testi integrali.
8. **Pubblicità e marketplace**: soglie «adv» (AGCOM 197/25/CONS) e regole per ogni piattaforma, da verificare in RPT; termini integrali non letti.
9. **Park et al. 2024**: numeri e limiti del paper letti solo dal titolo; da leggere prima di citarli nel PRD.
10. **Interviste fase 2**: base giuridica e informativa per i partecipanti (GDPR), ruolo DTZ; non usate in fase 1.
11. **L1** (GUI): proposta `ChannelKind.SocialPost`/`SocialDm` (come ETC §10.1b, RPT §10.1b) e chiarimento «avviso breve rimandato finché `AllowsChannel` è falso».
12. **L4** (CAL): proposta che `Money` (CAL-D4) sia obbligatorio per ogni importo e che date e durate del codice passino da CAL `AddDays`.
13. **Riga OPX** (riga L44): `CardState.Promoted` come unica definizione di «scheda promossa» per gli altri lettori (IAP, HRP).

### Fonti

- Regolamento (UE) 2024/1689 (AI Act), art. 50 — 2024: obblighi di trasparenza sui contenuti generati (IAP-S4, IAP-D5).
- EDPB, Parere 28/2024 su modelli di IA e dati personali — 2024: dati di terzi nelle constatazioni (IAP-S3, IAP-D9).
- Direttiva (UE) 2024/2853 sulla responsabilità per danno da prodotti difettosi — 2024: software come prodotto (§8, §10 punto 7).
- Regolamento (UE) 2024/2847 (Cyber Resilience Act) — 2024: prodotti con elementi digitali (§8).
- Park et al., «Generative Agent Simulations of 1,000 People», arXiv 2411.10109 — 2024: simulati come spunto, non prova (IAP-D3).

## 11. Punti aperti per l'owner

Non riaperte: OD1-OD13 e le decisioni del capo 2026-11-03 (tetto di perdita nel mandato, pubblicazione mista).

| Id | Domanda | Opzioni | Previsione | p |
|---|---|---|---|---|
| IAP-Q1 | Quante fonti indipendenti prima di scrivere il PRD? | **A:** almeno 3 constatazioni non simulate, di almeno 2 tipi diversi; **B:** almeno 5, di almeno 3 tipi diversi. | A: per progetti piccoli il costo di B supera il guadagno. | 0,65 |
| IAP-Q2 | Dove deve stare la copia leggibile del PRD? | **A:** solo in P11, con copia Markdown generata alla consegna a HRP; **B:** anche un file nel repo del progetto, tenuto allineato a ogni versione. | A: una sede sola evita copie divergenti. | 0,70 |
| IAP-Q3 | Come si prova un prezzo nella fase 1? | **A:** lista d'attesa dichiarata, senza pagamento, con tre prezzi a confronto; **B:** vendita vera a un solo prezzo con rimborso entro 14 giorni. | A: costo zero e nessun incasso da gestire prima del trasloco. | 0,60 |
| IAP-Q4 | Quanti PRD approva l'owner di persona prima che Carlo possa promuovere da sé, dentro il mandato, i PRD di una linea già provata? | **A:** 3; **B:** 5. | A: coerente con la crescita per fiducia (FID) senza una zona «chiede sempre». | 0,55 |
| IAP-Q5 | Software venduto a clienti già in fase 1? | **A:** no, solo prodotti digitali e servizi finché §10 punto 7 non è chiuso; **B:** sì, con contratto e verifica caso per caso. | A: gli obblighi del fabbricante sono ancora da verificare. | 0,70 |

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

| Data | Autore | Voce |
|---|---|---|
| 2026-11-03 | Carlo (run cloud IDEA-A-PRODOTTO-SPEC1) | Prima stesura: IAP-D1…D9, IAP-01…17, difese S1-S8, test, punti aperti Q1-Q5. Simboli OPX verificati con `scripts/ref.ps1` sulla base `30400024`. Stato: bozza. |
| 2026-11-03 | Carlo (fixer G12) | rev. 1 — correzioni del critico fresco G12 (IAP-D2, IAP-D5, IAP-09, IAP-16, IAP-08, PriceProof, IAP-D1, IAP-07, IAP-10, IAP-17, IAP-13, IAP-14, L38, §4.5) |
| 2026-11-03 | Carlo (coordinatore) | rev. 1.1 — LOW del ricontrollo G12 sul delta, applicati dal coordinatore. |
| 2026-11-03 | Carlo (coordinatore) | approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti). |
