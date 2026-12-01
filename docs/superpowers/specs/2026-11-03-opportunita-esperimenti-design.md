# OPPORTUNITA-ED-ESPERIMENTI — dalla scheda con segnali veri all'esperimento con perdita massima

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud OPPORTUNITA-ED-ESPERIMENTI-SPEC1, serie LACUNE #121) |

Riga #121 del rapporto «Carlo affari creatività e software»: scheda opportunità con domanda provata da segnali veri, conti fatti col calcolatore e rischio; diventa un esperimento con ipotesi, metrica, **perdita massima** e regola di stop; un solo registro di esperimenti per vendite, marketing e prodotto. Fase 1 del rapporto: scheda + esperimento con tetto di perdita dentro un mandato; clienti simulati solo come prova preliminare, mai come prova. Priorità P1: senza prove il business plan resta a memoria (R11). Questa è un'**estensione** di ECO (L27): non ridefinisce niente di ECO, MAN, CAL, DOM.

## Rapporti con codice e spec esistenti

- **Madre ECO** (`2026-11-02-economia-carlo-design.md`): ECO-D2 (linee provate come esperimenti), §4.1 (opportunità → esperimento → ROI), ECO-D10 (business plan), ECO-D4 (un solo cancello di spesa), ECO-D6 (nessun tetto nel codice). OPX aggiunge solo ciò che manca (L27).
- **Codice** (trovato con `scripts/ref.ps1`): `Opportunity` e `OpportunityInput` (`Core/Opportunities/OpportunityModels.cs:49-76`, `:27-47`; `Evidence` è una lista di link, `Score` calcolato); `OpportunityScore` (`OpportunityScore.cs:6-34`); `EvidenceDomains` (`EvidenceDomains.cs:5-53`, due link contano come indipendenti solo se il dominio registrabile differisce); `OpportunityExperiment` (`Core/OpportunityExperiments/OpportunityExperimentModels.cs:104-123`; `BudgetEur`, `SpentEur`, `StopConditions` testuali, importi in `double` euro); `ExperimentDecisions` (`:16-24`, keep/scale/kill), `ExperimentActionKinds` (`:26-37`), `ExperimentCodes` (`:60-77`, già `BudgetExceeded`); `OpportunityExperimentService` (`OpportunityExperimentService.cs:10-543`) e `ExperimentRunner` (`ExperimentRunner.cs:73-628`). Non esistono ancora: segnali di domanda tipizzati, conti con traccia, perdita massima in centesimi legata al mandato, «direzionale/confermativo».
- **CAL (L4)**: `IExactCalculator.Evaluate` con `Subtract` e `Divide`; ogni conto di una scheda passa di lì e porta il `CalcTraceId`. Il modello non fa aritmetica.
- **MAN (L8)**: la perdita massima vive nel mandato firmato; OPX legge `CheckAsync` (nessun effetto) e non chiama mai `ConsumeAsync` direttamente (lo fa ECO `SpendGate`, ECO-D4). Nessun tetto nel codice (ECO-D6, MAN-D7).
- **P11 (L23)**: le schede chiuse e gli esiti sono un `kind` nuovo di P11 (`opportunity_result`), nessun deposito nuovo.
- **Confini letti** (`LACUNE-confini.md`): L4, L8, L12, L13 (`IManipulationGuard`), L20, L23, L24, L27, L38.
- **PRE (L24)**: messaggi all'owner solo coi Kind `Question`, `EarlyWarning`, `Report`.
- Sorelle: RPT = REGOLE-PIATTAFORME (#119, ramo `task/REGOLE-PIATTAFORME-SPEC1`, esiste); ETC = ETICHETTE-CONTENUTI (#123); TRZ (guardia in uscita). Non ancora scritte (§10): #144 REGISTRO-PROVENIENZA, #59 NEGOZIAZIONE (NEG).

## 1. Decisioni

| ID | Decisione | Perché |
|---|---|---|
| OPX-D1 | **Un solo registro** di esperimenti (`Lane`: Sales, Marketing, Product) sopra lo store esistente; nessuna tabella parallela per marketing o prodotto. | Riga #121; ECO §4.1. |
| OPX-D2 | **Domanda = segnali veri.** Un `DemandSignal` è vero solo se viene da una persona reale che ha agito (pre-ordine, iscrizione, risposta a un contatto, prova a pagamento) o da un dato pubblico datato e citato (prezzo di un concorrente, volume di ricerca). Un cliente simulato **non è mai un segnale**. | Bisbee 2024; Wang 2024 (§10 Fonti). |
| OPX-D3 | **I clienti simulati sono solo prova preliminare**: servono a scartare testi, flussi e prezzi palesemente sbagliati, escono marcati `NotEvidence` e non alzano mai lo stato di una scheda. | Riga #121; stesse fonti. |
| OPX-D4 | **Conti solo con CAL (L4)**: margine, costo unitario, punto di pareggio, ROI. Ogni numero ha `SourceRef` e `ReadOn` (provenienza #144); senza fonte il numero è «da verificare» e non entra nel ROI. | R11; ECO-D10. |
| OPX-D5 | **La perdita massima vive nel mandato MAN** (ECO-D6, MAN-D7: nessun tetto nel codice). Il mandato iniziale di 300 € è la perdita massima complessiva (MAN, L8; decisione del capo 2026-11-03). L'esperimento dichiara `MaxLossCents` ≤ residuo del mandato; il codice non ha costanti di importo. | ECO-D6; MAN-D7; capo 2026-11-03. |
| OPX-D6 | **Regola di stop meccanica e fuori dal modello**: raggiunta la perdita massima, la scadenza o il punto di controllo senza soglia, l'esperimento si ferma da solo; riaprirlo è decisione dell'owner con nuovo mandato. | ECO §4.1 punto 4. |
| OPX-D7 | **Budget piccolo ⇒ misura «direzionale»**: sotto la numerosità minima l'esito si chiama direzionale e può solo proporre un esperimento successivo, mai «scale». | Riga #121 (rischi). |
| OPX-D8 | **Pubblicazione mista** (decisione del capo 2026-11-03, §11): Carlo pubblica solo con RPT `PlatformVerdict.Allowed` (fonte primaria letta per intero, RPT-D3) e livello STR; `DraftOnly`, `Blocked` o `Reread` ⇒ bozza, pubblica l'owner; poi il cancello ETC `IPublicationGate` (#123). Mai un'azione `Publish` fuori da un esperimento approvato. | Capo 2026-11-03; riga #121; RPT (#119); ETC (#123). |
| OPX-D9 | **Arbitraggio sistematico** (comprare per rivendere) è fuori dalla fase 1: solo dopo NEG (#59) e il delta abitualità del `TaxBook`. | Riga #121. |
| OPX-D10 | **Niente trading, cripto, scommesse**: nessuna scheda né esperimento su trading, cripto, scommesse, con esclusione deterministica (OPX-17; decisione del capo 2026-11-03). | Capo 2026-11-03; ECO-FP4 chiusa = no. |

## 2. Requisiti

- OPX-01: una scheda (`OpportunityCard`) estende un'`Opportunity` esistente per `OpportunityId`; non copia i suoi campi.
- OPX-02: la scheda ha `Demand` (lista di `DemandSignal`), `UnitEconomics`, `Risks`, `State` (`Draft`, `Evidenced`, `Promoted`, `Parked`).
- OPX-03: `Promoted` richiede almeno `MinRealSignals` segnali veri di domini indipendenti (`EvidenceDomains`), con valore di policy modificabile dall'owner (non una costante legale, non va in DOM).
- OPX-04: domanda senza segnali veri ⇒ scheda non promossa; la ragione è scritta in chiaro.
- OPX-05: i segnali simulati (`SignalKind.Synthetic`) hanno `Real` falso (`Real => Kind != SignalKind.Synthetic`) e non contano per `MinRealSignals`.
- OPX-06: ogni numero della scheda ha `SourceRef`, `ReadOn` e, se calcolato, `CalcTraceId` (CAL); un numero a memoria del modello viene rifiutato.
- OPX-07: un esperimento nasce solo da una scheda `Promoted` e ha ipotesi, metrica, soglia, scadenza, `MaxLossCents`, `StopRules`, `Lane`, `MandateRef`.
- OPX-08: `MaxLossCents` ≤ residuo letto da MAN `CheckAsync` al momento della proposta; se il mandato manca la proposta nasce con `MaxLossCents = 0` (nessuna spesa).
- OPX-09: ogni spesa dell'esperimento passa da ECO `ActionGateway` → `SpendGate` ⇒ MAN; il progetto del movimento è l'esperimento (ECO §4.1 punto 2).
- OPX-10: `ExperimentLossMeter` somma le uscite del progetto dal registro ECO con CAL `Evaluate("Add")` (nessuna aritmetica nel codice) e, a perdita ≥ `MaxLossCents`, mette l'esperimento in `Halted`: nessuna nuova spesa, `Decision = Kill` proposta, avviso `EarlyWarning` con `Access` = il più alto degli input, minimo `Personal` (C19).
- OPX-11: a 80% della perdita massima (soglia calcolata con CAL `Divide`, `CalcTraceId` nel `LossReading`) parte un `EarlyWarning` con lo stesso `Access` (percentuale di policy).
- OPX-12: alla scadenza l'esito è `keep`, `scale` o `kill` (`ExperimentDecisions` esistente); `scale` è solo una proposta di mandato più ampio (MAN-D8: allarga solo l'owner).
- OPX-13: l'esito porta `Mode` = `Directional` o `Confirmatory` in base alla numerosità; `Directional` non ammette `scale`.
- OPX-14: ogni contatto con persone reali (clienti, potenziali clienti) è azione `Contact`; il primo testo apre con `DisclosurePolicy.For(...)` di TRZ (L12), passa dalla catena AMA (L13) → traduzione → guardia TRZ `OutboundDisclosureGuard` → USC (L20), e i dati dei contatti sono `ThirdPartySubject` di DTZ (L11).
- OPX-15: ogni chiusura (`Halted`, ritiro, scadenza senza dati, scheda `Parked`) scrive `opportunity_result` in P11 (L23) con `Outcome` (`ResultOutcome`, `ResultOutcome.Censored` compreso), perché, numeri e traccia; il business plan e i pesi della fase 2 li contano. La lezione la prende SCN (L33), OPX non la promuove da sé.
- OPX-16: il business plan ECO-D10 legge dal registro le linee chiuse e i risultati; OPX non scrive il piano.
- OPX-17: esclusione deterministica per `Opportunity.Category` (lista delle categorie **ammesse** dell'owner nelle impostazioni, allowlist, non costante legale; trading, cripto e scommesse non vi entrano mai) e per tipo d'azione `soldi.investire`; categoria fuori lista, assente o sconosciuta ⇒ non promossa; il modello non può riclassificare.
- OPX-S1: un `DemandSignal` con `Real=true` senza `SourceRef` e `ObservedOn` è respinto.
- OPX-S2: niente esperimento, spesa o pubblicazione se `IModuleSwitch.IsEnabled` (L38) del modulo è falso (il modulo nasce spento finché l'owner non lo accende).
- OPX-S3: nei messaggi di stop l'owner non vede mai testi di terzi non filtrati: solo un testo fisso con id esperimento e importi; `Access` come in OPX-10/11.
- OPX-S4: azione `Spend`, `Commitment`, `SignUp` e `Publish` richiedono il livello STR `AutonomyLedger` del tipo (FID) e un mandato; senza, chiedono.

## 3. Pezzi

```csharp
public enum SignalKind { PreOrder, WaitlistSignup, PaidPilot, OutreachReply, CompetitorPrice, SearchVolume, Synthetic }
public sealed record DemandSignal(SignalKind Kind, string SourceRef, DateOnly ObservedOn, string ProvenanceRef) {
    public bool Real => Kind != SignalKind.Synthetic;
}
public enum NumberSourceKind { Provenance, Owner }
public sealed record SourcedNumber(string Name, decimal? Quantity, Money? Amount, string Unit, // Money di CAL (CAL-D4)
    NumberSourceKind SourceKind, string SourceRef, DateOnly ReadOn, string? CalcTraceId);
public sealed record UnitEconomics(IReadOnlyList<SourcedNumber> Inputs, IReadOnlyList<SourcedNumber> Results);
public enum CardState { Draft, Evidenced, Promoted, Parked }
public sealed record OpportunityCard(string OpportunityId, IReadOnlyList<DemandSignal> Demand,
    UnitEconomics Economics, IReadOnlyList<string> Risks, CardState State, string? NotPromotedReason);

public interface IOpportunityCardService {
    Task<OpportunityCard> EvaluateAsync(string opportunityId, CancellationToken ct); // ricalcola con CAL, mai a memoria
    Task<OpportunityCard> PromoteAsync(string opportunityId, CancellationToken ct);  // rifiuta senza segnali veri
}

public enum ExperimentLane { Sales, Marketing, Product }
public enum EvidenceMode { Directional, Confirmatory }
public enum StopRuleKind { LossReached, DeadlinePassed, MetricBelowAtCheckpoint }
public sealed record StopRule(StopRuleKind Kind, string Metric, string? Threshold, DateOnly? Checkpoint);
public enum ResultOutcome { Keep, Scale, Kill, Censored }
public sealed record OpportunityResult(string ExperimentId, ResultOutcome Outcome, EvidenceMode Mode, string Why, string CalcTraceId);
public sealed record ExperimentCharter(string ExperimentId, ExperimentLane Lane, long MaxLossCents, string Currency,
    string MandateRef, IReadOnlyList<StopRule> StopRules, EvidenceMode Mode);

public interface IExperimentLossMeter {
    Task<LossReading> ReadAsync(string experimentId, CancellationToken ct);          // uscite dal registro ECO, in centesimi
}
public sealed record LossReading(long SpentCents, long MaxLossCents, string Currency, bool Halted, string CalcTraceId);
public interface IExperimentCharterStore { Task<ExperimentCharter?> GetAsync(string experimentId); Task SaveAsync(ExperimentCharter c); }
```
`SourcedNumber`: esattamente uno fra `Quantity` e `Amount`, altrimenti `number_unsourced`. Gli importi sono `Money` di CAL (CAL-D4); `MaxLossCents` resta `long` accanto a `Currency`, come in MAN `SpendIntent`, e `SpentCents` sono centesimi interi come nel registro ECO (ECO-D3); lo store attuale in `double` euro (`BudgetEur`, `SpentEur`) resta, e il `ExperimentCharter` è l'unica fonte per la perdita (migrazione in §10). Nessun importo nel codice: la policy (`MinRealSignals`, 80%) sta nelle impostazioni dell'owner.

## 4. Flusso

1. Lo scout crea un'`Opportunity` (codice esistente). `IOpportunityCardService.EvaluateAsync` raccoglie i `DemandSignal` con provenienza #144 e fa i conti con CAL.
2. Senza `MinRealSignals` segnali veri da domini indipendenti la scheda resta `Draft` («domanda senza segnali veri ⇒ scheda non promossa»).
3. Prova preliminare facoltativa: `Synthetic` scarta testi e prezzi ovvi; l'esito è `NotEvidence`.
4. `PromoteAsync` ⇒ `Promoted`. Carlo propone l'esperimento: ipotesi, metrica, `MaxLossCents` nel mandato, scadenza, `StopRules`. La proposta all'owner è un `Question` (L24) con `Access` = il più alto degli input, minimo `Personal` (C19): in marcia si rimanda, la decisione si prende alla sosta confermata (GUI-D7).
5. L'owner approva (come oggi: stato `approved`). Se manca il mandato, `MaxLossCents = 0`: l'owner firma un mandato in MAN (ECO `soldi.proporre_mandato`).
6. Il `ExperimentRunner` esegue i passi; ogni uscita passa da `SpendGate` ⇒ MAN. `ExperimentLossMeter` legge le uscite per progetto.
7. Perdita ≥ massima ⇒ `Halted`, avviso, nessuna spesa (OPX-10). Scadenza o punto di controllo ⇒ esito `keep`/`scale`/`kill` con `Mode`.
8. Chiusura: `opportunity_result` in P11; il `Report` mensile all'owner (L24, `Access` minimo `personal`) lo riassume.

Il caso «numeri a mano»: l'owner può scrivere un numero (`NumberSourceKind.Owner` con data); vale come fonte «dichiarato dall'owner».

## 5. Difese

- Un solo cancello di spesa (ECO-D4); il modello non vede mai dati di pagamento.
- La regola di stop non è una frase del modello: `StopRules` sono strutturate ed eseguite dal codice.
- Il giudizio sulla domanda non può usare un modello come testimone: `Real` lo imposta il tipo di segnale, non il testo.
- Contatti con persone reali: frase TRZ intera al primo messaggio (breve poi), AMA, USC (decisione 7 di `LACUNE-decisioni-rev17.md`); `AI Act` art. 50 per i contenuti pubblicati («rischia» verso i terzi anche in uso personale, §10).
- Pubblicità ingannevole: una promessa non provata nelle bozze «rischia» di essere pubblicità ingannevole (Codice del consumo, da verificare); le promesse ammesse vengono dal brief marca (#122, quando esisterà).
- Avvisi brevi all'owner finché `AllowsChannel` è falso solo come `EarlyWarning` a testo fisso, con `Access` come in OPX-10/11 (C19).

## 6. Errori

| Caso | Esito |
|---|---|
| Promozione senza segnali veri | `card_not_promotable`, motivo scritto |
| Segnale `Real` senza fonte o data | `signal_unsourced` |
| Numero senza fonte o calcolo non CAL | `number_unsourced` |
| `MaxLossCents` > residuo MAN | `loss_over_mandate`, proposta respinta |
| Perdita ≥ massima | `Halted` (sul codice esistente `budget_exceeded`) |
| Mandato scaduto o revocato | spesa rifiutata da MAN; esperimento in pausa |
| Scheda ritirata con esperimento attivo | esperimento fermato, uscite già fatte restano a registro |
| Modulo spento (L38) | nessuna proposta, stato letto prima di ogni passo |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/OpportunityExperiments/` (fake per CAL, MAN, registro ECO, orologio e piattaforme; nessun pagamento reale).
1. `OpportunityCardTests.Promote_DemandWithoutRealSignals_NotPromoted`: domanda senza segnali veri ⇒ scheda non promossa, motivo `card_not_promotable`.
2. `OpportunityCardTests.Promote_OnlySyntheticSignals_NotPromoted`: solo `Synthetic` ⇒ non promossa (OPX-05).
3. `OpportunityCardTests.Promote_SignalsSameDomain_CountOnce`: due link dello stesso dominio ⇒ un solo segnale indipendente (`EvidenceDomains`).
4. `OpportunityCardTests.Signal_RealWithoutSource_Rejected`: OPX-S1.
5. `UnitEconomicsTests.Margin_ComputedByCalculator_CarriesTrace`: nessuna aritmetica nel codice; `CalcTraceId` presente.
6. `UnitEconomicsTests.Number_WithoutSource_NotInRoi`: numero senza fonte ⇒ «da verificare», fuori dal ROI.
7. `ExperimentCharterTests.Propose_LossOverMandate_Refused`: `MaxLossCents` > residuo MAN ⇒ `loss_over_mandate`.
8. `ExperimentCharterTests.Propose_NoMandate_ZeroLoss`: senza mandato `MaxLossCents = 0`, nessuna spesa.
9. `ExperimentLossMeterTests.Experiment_LossBeyondMandate_StaysHalted`: perdita oltre il mandato ⇒ esperimento fermo; riavvio del processo, resta fermo.
10. `ExperimentLossMeterTests.Warning_At80Percent_EarlyWarningOnce`: un solo `EarlyWarning` a 80%.
11. `ExperimentLossMeterTests.Spend_AfterHalt_RefusedByGate`: ogni spesa seguente rifiutata.
12. `ExperimentOutcomeTests.Directional_CannotScale`: sotto la numerosità minima `scale` rifiutata (OPX-13).
13. `ExperimentOutcomeTests.Close_WritesP11Result`: `opportunity_result` scritto (OPX-15).
14. `ExperimentOutcomeTests.Scale_IsOnlyMandateProposal`: nessun mandato allargato dal codice.
15. `ExperimentContactTests.Contact_FirstTextOpensWithDisclosure`: frase TRZ intera, poi breve (OPX-14).
16. `ExperimentPublishTests.Publish_VerdictNotAllowed_DraftOnly`: RPT `DraftOnly`, `Blocked` o `Reread` (o piattaforma ignota) ⇒ solo bozza, pubblica l'owner (OPX-D8).
17. `ExperimentPublishTests.Publish_AllowedAndStr_PassesEtcGate`: RPT `Allowed` e livello STR ⇒ pubblica Carlo, solo dopo `IPublicationGate` ETC.
18. `ExperimentMessageTests.Question_WhileDriving_Deferred`: in marcia la proposta si rimanda (L1, OD5).
19. `ExperimentMessageTests.Report_AccessAtLeastPersonal`: `Report` mai sotto `personal`.
20. `ExperimentNoCapTests.Source_HasNoMoneyConstants`: il codice non contiene tetti in euro (ECO-D6).
21. `OpportunityCardTests.Card_TradingCryptoBetting_NeverPromoted`: trading, cripto o scommesse ⇒ mai promossa né esperimento (OPX-D10, OPX-17).
22. `ExperimentLossMeterTests.LossReading_ComputedByCalculator_CarriesTrace`: somma delle uscite e soglia 80% con CAL `Add`/`Divide`, `CalcTraceId` presente (OPX-10/11).
23. `ExperimentOutcomeTests.ClosedWithoutData_WritesCensoredResult`: chiusura senza dati ⇒ `OpportunityResult` con `Outcome` = `ResultOutcome.Censored` (OPX-15).
24. `OpportunityCardTests.Opportunity_UnknownCategory_NotPromoted`: `Opportunity.Category` assente o sconosciuta, o azione `soldi.investire` ⇒ mai promossa, il modello non riclassifica (OPX-17).

## 8. Rischi noti

- Pochi segnali con budget piccolo: l'esito è direzionale, non prova; l'owner lo sa perché c'è scritto.
- Un segnale «vero» può essere comprato o gonfiato (finto interesse): peso minore per segnali gratuiti, `PaidPilot` e `PreOrder` pesano di più (da tarare, §10).
- Dati pubblici che cambiano (prezzi, volumi): ogni numero ha `ReadOn`; oltre la freschezza della voce DOM/#144 torna «da verificare».
- Dipendenza da piattaforme di terzi (account chiusi): la tabella #119 decide, qui solo la bozza.
- Troppe schede aperte: il registro tiene un limite di esperimenti attivi di policy (già in `AlreadyActive`).

## 9. Fasi

- **Fase 1** (dichiarata): scheda con segnali tipizzati e conti CAL + esperimento con `MaxLossCents` nel mandato e arresto meccanico; clienti simulati come filtro; `Directional`/`Confirmatory`.
- Fase 2: pesi dei segnali tarati sui risultati chiusi; misura confermativa con gruppo di controllo quando i numeri bastano; lettura di Search Console / vendite via connettori in sola lettura.
- Fase 3: arbitraggio sistematico dopo NEG (#59) e delta abitualità; esperimenti a pagamento (#125) dopo SEC-MCP.

## 10. Da verificare prima del piano

1. Mandato iniziale 300 € e residuo MAN: formato di `CheckAsync` al piano MAN (spec MAN non ancora sulla base; il run ha letto il ramo `task/MANDATO-SPESA-SPEC1`).
2. Migrazione dell'importo da `double` euro a centesimi interi nello store (ECO-D3): proposta al piano, non fatta qui.
3. Regola fiscale e consumo: obblighi per vendite a privati e prodotti digitali (Codice del consumo, art. 50(1) AI Act, L. 132/2025 art. 25): da verificare; il diritto «rischia», mai «viola».
4. #144 REGISTRO-PROVENIENZA non è ancora scritta: `ProvenanceRef` è un'interfaccia da proporre al suo piano (non definita qui). RPT (#119) esiste: qui si cita solo `PlatformVerdict`.
5. Numerosità minima per «confermativo» e peso dei segnali: valori di policy da tarare sui primi esperimenti (non valori legali).
6. ECO-FP4 chiusa = no (decisione del capo 2026-11-03); `soldi.investire` da togliere (madre ECO).
7. Applicabilità: Carlo è uso personale dell'owner, non alto rischio; verso terzi (clienti, pubblico) l'art. 50(1)-(2) AI Act resta «rischia» anche in uso personale; art. 2(10) esenta solo gli obblighi del deployer.
8. Pezzi di altri: RFC non letta (RFC-008/009/020 fuori dal repo); ECO letta dal ramo `task/ECONOMIA-SPEC1`, MAN dal ramo `task/MANDATO-SPESA-SPEC1`; sono progetto, non prova.
9. Nessun Kind nuovo di L24 né pezzo condiviso nuovo proposto.

### Fonti

- Bisbee, Clinton, Dorff, Kenkel, Larson, «Synthetic Replacements for Human Survey Data? The Perils of Large Language Models», *Political Analysis* 32, 2024 (doi 10.1017/pan.2024.5): le medie sembrano giuste ma la variazione è minore e il risultato cambia col prompt e nel tempo ⇒ OPX-D2/D3.
- Wang, Morgenstern, Dickerson, «Large language models that replace human participants can harmfully misportray and flatten identity groups», arXiv 2402.01908, 2024 (rivista: da verificare) ⇒ OPX-D3.
- Regolamento (UE) 2024/1689 (AI Act) art. 50, 2024 ⇒ OPX-14 e OPX-D8 (contenuti pubblicati e contatti con i terzi; applicabilità a Carlo: punto 7).
- L. 132/2025 art. 25 (contributo umano), dal rapporto: testo non riletto, da verificare.

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 è riaperta (L28).

| ID | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| OPX-Q1 | Mandato iniziale per gli esperimenti | A: 300 €, perdita massima complessiva, mandato MAN (L8), nessun tetto nel codice | B: un'altra cifra scelta dall'owner | Decisa: A (p=1,0). |
| OPX-Q2 | Come si pubblica | A: mista secondo RPT (#119, verdetto `Allowed`): Carlo pubblica solo dove il verdetto lo ammette, altrimenti bozza | B: sempre solo bozza, pubblica l'owner | Decisa: A, «misto» (p=1,0). |
| OPX-Q3 | Quanti segnali veri per promuovere | A: almeno 2 segnali veri da 2 domini diversi | B: almeno 3 e almeno uno a pagamento | A (p=0,7) |
| OPX-Q4 | Avviso di perdita | A: avviso a 80% della perdita massima e stop al 100% | B: solo stop al 100% | A (p=0,8) |
| OPX-Q5 | Cadenza del resoconto | A: `Report` mensile coi risultati reali (ECO-D10) | B: `Report` a ogni chiusura | A (p=0,7) |
| OPX-Q6 | Trading, cripto, scommesse | A: no, mai | B: sì con mandato | Decisa: no (p=1,0; capo 2026-11-03) |

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — prima stesura (run cloud OPPORTUNITA-ED-ESPERIMENTI-SPEC1, base 30400024); decisioni del capo 2026-11-03 registrate in §11.
- 2026-11-03 — rev. 1 — correzioni del critico fresco G10 (HIGH divieto trading/cripto/scommesse, HIGH RPT, MED Q1, MED Q2, MED CAL somme e soglia, MED Money, MED Real, MED esiti censurati, MED Access/C26, LOW NumberSourceKind, LOW grammatica S2/S3, LOW OutboundDisclosureGuard)
- 2026-11-03 — rev. 2 — ricontrollo del critico G10 (OPX-15, OPX-D10, OPX-14, OPX-S2, OPX-S4, SourcedNumber, Q3-Q5); OPX-17 come allowlist
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
