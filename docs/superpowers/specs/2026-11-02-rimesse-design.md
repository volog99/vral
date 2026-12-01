# RIMESSE — costo totale delle rimesse verso casa e storico degli invii

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | approvata | Carlo (run cloud RIMESSE-SPEC1, riga #16 del rapporto) |

Riga #16 del rapporto `Lacune di Carlo spec mancanti.md`: «Confronta il costo delle rimesse verso casa e tiene lo
storico», priorità media (risparmio ricorrente), «La tassa dell'1,5% non risulta in vigore (da verificare)».
RIM è una spec nuova, a priorità media: confronta gli operatori sul **costo totale** (commissione + margine sul cambio),
propone l'invio più conveniente e tiene lo storico degli invii fatti. Non paga da sola: ogni invio passa da un mandato MAN.

## Rapporti con codice e spec esistenti

Codice (localizzato con `scripts/ref.ps1`, base f6981e95):

- `BudgetEntry` (`src/Ryzhuk.Assistant.Core/Budget/BudgetModels.cs:50-60`) e `BudgetEntryKinds`
  (`BudgetModels.cs:5-14`, solo `expense`, `revenue_collected`, `revenue_invoiced`, `reserve`): oggi un invio sarebbe
  una riga `expense` qualsiasi. RIM non aggiunge un Kind di budget: la contabilità resta di ECO (`MoneyLedger`, L8).
- `BudgetService.EvaluateSpend` (`src/Ryzhuk.Assistant.Core/Budget/BudgetService.cs:218-258`): il valutatore di spesa
  esistente che ECO estende in `SpendGate` (ECO-D4). RIM non lo chiama direttamente.
- `AuditLedger` (`src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894`): RIM scrive solo metadati.
- Nessun simbolo `remit*`/`rimess*` in `src/`; `IExactCalculator` e `ISpendMandateStore` non esistono ancora nel codice
  (`ref.ps1`: «no symbol matches»): sono progetto di CAL e MAN.

Spec (progetto, non prova di implementazione); RIM **non possiede righe** dei confini e legge L4, L8, L9 (e L37 di CAL, rev 1.7):

- **L4, CAL** `IExactCalculator`: ogni importo, conversione e differenza di RIM è un'operazione di CAL (CAL-D1, CAL-D4
  `decimal` con valuta, CAL-10 «il tasso è un ingresso con fonte e data», CAL-S7 `TraceId` per le azioni con soldi).
  RIM usa `Evaluate(operation, inputs)` e l'elenco `Operations`, e il record `CalcResult(Ok, Value, Unit, Trace, Error?)`.
- **L8, MAN** sede unica dei mandati: l'invio passa da `ISpendMandateStore` (MAN-01, MAN-15, MAN-19) e dal
  beneficiario verificato (MAN-04, VoP). RIM produce solo la proposta e il `SpendIntent` con `CalcTraceId`.
- **L9, ECO-D4 e STR ST-S2**: credenziali e segreti fuori dal modello. RIM non tiene nessuna credenziale di banca o di
  operatore e non apre sessioni autenticate.
- Altre righe citate senza ridefinirle: L1 `IDrivingState` (in marcia si rimanda), L3 `IDomainCorpus` (tassa e soglie),
  L11 (la famiglia che riceve è un terzo), L23 (storico in P11 e nel registro ECO, nessun deposito nuovo), L24 (Kind
  dei messaggi), L28 (OD1-OD13 non riaperte), L31 `ITripContext`, L32 (il mandato è una delega di MAN).
- Sorelle: i tassi di cambio di riferimento hanno un solo proprietario, CAL (L37, rev 1.7, decisione 11); RIM li legge (RIM-D3, §10).

## 1. Decisioni

| ID | Decisione | Perché (fonte) |
|---|---|---|
| RIM-D1 | **Classifica sul costo totale, mai sulla sola commissione.** Costo totale = commissione + margine sul cambio rispetto al tasso medio di riferimento, misurato su quanto arriva davvero a casa. | Metodo World Bank RPW (2025): costo totale = commissione + margine FX sul tasso interbancario; gli operatori «a commissione zero» spesso guadagnano sul cambio. |
| RIM-D2 | **Il codice calcola, il modello spiega.** Tutte le operazioni passano da `IExactCalculator` (L4) con traccia; il modello non scrive un importo senza `TraceId` (CAL-S1). | CAL-D1; gli errori aritmetici dei modelli su importi e cambi sono la classe che CAL chiude. |
| RIM-D3 | **Tasso medio con fonte e data, scaduto ⇒ nessun confronto.** Se il tasso medio ha più di un giorno, RIM non classifica e lo dice. | Accordo provvisorio PSR del 27/11/2025 e testo di compromesso del Consiglio (2026, da verificare): costo di conversione come importo e come ricarico percentuale su un tasso medio aggregato; un tasso vecchio falsa il ricarico. |
| RIM-D4 | **Fase 1: Carlo propone, l'owner paga.** Fase 2: invio solo con un mandato MAN attivo per quel beneficiario (L8). | Nota di ricerca `ambiti_vita.md` §3: «Carlo propone; il titolare esegue il pagamento»; autonomia che cresce con la fiducia (C25, FID). |
| RIM-D5 | **Il bonifico SEPA istantaneo è sempre un candidato** quando il conto di arrivo è in area SEPA, con verifica del beneficiario. | Reg. (UE) 2024/886 (2024): VoP dal 9/10/2025 e prezzo dell'istantaneo non superiore al bonifico ordinario. |
| RIM-D6 | **Comparatore pubblico come riferimento, mai come verità.** Il dato di mandasoldiacasa.it è una quotazione di riferimento con data; l'offerta reale dell'operatore vince. | CeSPI, rapporto rimesse 2025: costi medi d'invio dall'Italia e sito accreditato dalla Banca Mondiale. |
| RIM-D7 | **La tassa dell'1,5% resta «da verificare»** finché DOM (L3) non ha una voce con fonte e validità; mai un valore nel codice. | Rapporto riga #16; nota di ricerca: misura del DL 119/2018 la cui attuazione non è confermata. |

## 2. Requisiti

| ID | Requisito | Prova |
|---|---|---|
| RIM-01 | Per un invio (importo in partenza, valuta d'arrivo, beneficiario) RIM raccoglie da 2 a N quotazioni `RemittanceQuote` e le classifica per costo totale crescente (RIM-D1). | test 1 |
| RIM-02 | Costo totale nella valuta d'arrivo = (importo + commissione) convertiti al tasso medio − importo ricevuto; parte commissione e parte cambio mostrate separate. Ogni passo è un `Evaluate` di CAL (L4). | test 1, 2 |
| RIM-03 | Due quotazioni con stesso importo pagato: vince quella che fa arrivare di più, anche se ha la commissione più alta. | test 1 |
| RIM-04 | Tasso medio più vecchio di un giorno: giorni di calendario fra `ReferenceRate.On` e la data di oggi dell'owner (`IOwnerClock`), con l'operazione CAL dei giorni di calendario (CAL-07), maggiori di 1 ⇒ `NoComparison` con motivo `StaleReferenceRate`, nessuna classifica e nessuna proposta. Tasso del venerdì: sabato si confronta, domenica no. | test 3 |
| RIM-05 | Tasso medio di riferimento mancante o di un'altra coppia di valute ⇒ `NoComparison(MissingReferenceRate)` per tutto l'invio. Quotazione senza tasso offerto, senza importo ricevuto o in un'altra valuta ⇒ solo quella esce con motivo; meno di 2 valide ⇒ `NoComparison(TooFewValidQuotes)`. Valute uguali (EUR verso EUR, RIM-D5) ⇒ tasso 1 senza fonte esterna. | test 4 |
| RIM-06 | La tassa sulle rimesse si legge da DOM (L3) con chiave `remittance.tax`; la giurisdizione la dà la `CompetenceRule` della voce `remittance.tax` (rev 1.7 L3), non lo Stato corrente di `ITripContext`; ogni stato diverso da `Found` ⇒ «tassa sulle rimesse: da verificare» nel confronto (l'aliquota viene solo dalla voce DOM), mai 0 dato per certo, mai un valore nel codice. | test 5 |
| RIM-07 | Quotazione scaduta (`ValidUntil` passato) o importo diverso da quello chiesto ⇒ esclusa: non si confronta un preventivo per un altro importo. | test 6 |
| RIM-08 | La proposta all'owner è un messaggio PRE di Kind `Question` (L24) con `Access` `Confidential`: mai Telegram né modello cloud (C19); rimandata alla sosta confermata (GUI-D7) (OD5, L1). | test 7 |
| RIM-09 | Fase 2: l'invio si esegue solo come `SpendIntent` il cui `CalcTraceId` è la somma CAL (importo + commissione) nella valuta di partenza, in centesimi (MAN-19), da una quotazione `Confirmed`, con l'`ActionOrigin` dell'owner, verso `ActionGateway` → `SpendGate` di ECO (ECO-D4) e `ISpendMandateStore` di MAN (L8); nessun mandato ⇒ nessun invio, solo la proposta. Invio automatico solo con bonifico SEPA e VoP sull'IBAN della famiglia (MAN-04); money transfer e carta restano «paga l'owner» (§10). | test 8 |
| RIM-10 | RIM non legge, salva né inoltra credenziali, PIN, OTP o token di banca o di operatore (L9, ECO-D4, ST-S2); le quotazioni arrivano da pagine pubbliche, dall'owner o da un'API senza segreti nel modello. | test 9 |
| RIM-11 | Ogni invio fatto entra nello storico: movimento ECO sul conto owner di `MoneyLedger`, fuori dal capitale di Carlo (ECO-D1), con la categoria fiscale (EC-R8), più un ricordo P11 `kind` `remittance` (L23) con operatore, importi, tasso, costo totale, `TraceId` e `access` `confidential` (mai nei prompt dei modelli cloud né nella sincronizzazione, C19); niente IBAN in chiaro (rimando al caveau, C11). | test 10, 16 |
| RIM-12 | Lo storico risponde a «quanto ho mandato e quanto mi è costato» per mese e per operatore, con somme di CAL; il resoconto mensile è un `Report` (L24) `Confidential`. | test 11 |
| RIM-13 | Dopo un invio, RIM confronta il costo pagato con la migliore quotazione valida del giorno e registra il risparmio o la perdita (dato, non rimprovero). | test 12 |
| RIM-14 | Contenuto non fidato (pagina dell'operatore, email promozionale, messaggio di un terzo) non cambia beneficiario, IBAN, importo né classifica: produce solo quotazioni `Untrusted`, fuori classifica finché l'owner non le conferma. `Trust` e `Origin` li assegna il codice d'ingresso dal canale di provenienza (pagine lette in quarantena), mai il modello. | test 13 |
| RIM-15 | Cambiare modello o fornitore AI lascia identici classifica, storico e tracce. | test 14 |

## 3. Pezzi

Nomi in inglese, `Ryzhuk.Assistant.Core.Remittances`. `IExactCalculator` (L4), `IDomainCorpus` (L3), `IDrivingState`
(L1), `ITripContext` (L31), `ISpendMandateStore` e `SpendIntent` (MAN, L8) hanno la firma nei confini o nella loro spec:
RIM li usa e non li ridefinisce.

```csharp
public enum QuoteOrigin { OwnerEntered, ProviderPage, PublicComparator, ProviderApi }
public enum QuoteTrust { Confirmed, Untrusted }               // Untrusted finché l'owner non conferma (RIM-14)

public sealed record RemittanceRequest(string Id, decimal SendAmount, string SendCurrency, string ReceiveCurrency,
    string BeneficiaryRef,          // rimando al caveau (C11, L11), mai nome o IBAN in chiaro
    string PayingAccountCountry,    // ISO 3166-1 del conto che paga: fatto che alimenta la CompetenceRule (RIM-06)
    DateTimeOffset At);

public sealed record RemittanceQuote(string ProviderId, string Channel,       // es. "sepa-instant", "mto", "card"
    decimal SendAmount, string SendCurrency, decimal Fee, decimal OfferedRate,
    decimal ReceiveAmount, string ReceiveCurrency, DateTimeOffset ObservedAt, DateTimeOffset ValidUntil,
    QuoteOrigin Origin, QuoteTrust Trust, string SourceRef);

public sealed record ReferenceRate(string From, string To, decimal Rate, DateOnly On, string Source);

public interface IReferenceRateSource {                       // adattatore sui tassi di CAL (L37, §10 punto 2)
    Task<ReferenceRate?> GetAsync(string from, string to);
}

public sealed record CostBreakdown(string ProviderId, decimal TotalCostReceiveCcy, decimal FeePartReceiveCcy,
    decimal FxMarginPartReceiveCcy, decimal ReceiveAmount, IReadOnlyList<string> TraceIds);

public enum NoComparisonReason { StaleReferenceRate, MissingReferenceRate, TooFewValidQuotes, CalcFailed }

public sealed record RemittanceComparison(string RequestId, bool Compared, NoComparisonReason? Reason,
    IReadOnlyList<CostBreakdown> Ranked, IReadOnlyList<(string ProviderId, string Why)> Excluded,
    ReferenceRate? Rate, string TaxStatus);                  // "Found" con valore DOM, oppure "da verificare"

public interface IRemittanceComparer {
    Task<RemittanceComparison> CompareAsync(RemittanceRequest request, IReadOnlyList<RemittanceQuote> quotes);
}

public sealed record RemittanceRecord(string Id, string RequestId, string ProviderId, decimal SendAmount, decimal Fee,
    decimal ReceiveAmount, string ReceiveCurrency, decimal TotalCost, string CostTraceId, string? BestAlternativeId,
    decimal? DeltaVsBest, string LedgerMovementId, DateTimeOffset SentAt);

public interface IRemittanceHistory {                         // vista su P11 + MoneyLedger (L23), nessun deposito nuovo
    Task RecordAsync(RemittanceRecord record);
    Task<RemittanceSummary> SummarizeAsync(DateOnly from, DateOnly to);   // somme con CAL
}
```

Uso di `IExactCalculator` (L4): RIM chiama `Evaluate` solo con nomi presenti in `Operations` (conversione con tasso,
somma, differenza con `Subtract`, percentuale con `Divide`: CAL-02, CAL-10, durata trascorsa: CAL-07); i nomi esatti delle operazioni li fissa CAL (§10). Un
`CalcResult` con `Ok` falso porta l'invio fuori dal confronto (`CalcFailed`), mai a una stima. Il `CalcTraceId` del
`SpendIntent` di MAN (CAL-S7, MAN-19) è il `TraceId` della somma importo + commissione nella valuta di partenza, cioè la
cifra che esce dal conto; le tracce del costo totale (valuta d'arrivo) restano in `CostBreakdown.TraceIds` e nello storico.

## 4. Flusso

1. L'owner dice «devo mandare 300 euro a casa» (o ricorrenza nota dallo storico). RIM crea `RemittanceRequest`.
2. Raccolta quotazioni: offerte inserite dall'owner, pagine pubbliche degli operatori (lettura senza login), riferimento
   del comparatore pubblico (RIM-D6), bonifico SEPA istantaneo se il conto d'arrivo è SEPA (RIM-D5). Ciò che non viene
   dall'owner è `Untrusted` (RIM-14) e resta nella lista «riferimento» finché l'owner non la conferma.
3. `IReferenceRateSource.GetAsync` dà il tasso medio; `IOwnerClock` dà l'adesso; CAL calcola la durata: più di un
   giorno ⇒ `NoComparison(StaleReferenceRate)` e fine (RIM-04).
4. Per ogni quotazione valida: V = conversione al tasso medio di (importo + commissione); C = V − importo ricevuto;
   parte commissione = conversione della commissione; parte cambio = C − parte commissione. Tutto con `Evaluate`.
5. DOM `Get("remittance.tax", <giurisdizione della CompetenceRule>, oggi)`: `Found` ⇒ aggiunta come riga con fonte; altrimenti «tassa
   sulle rimesse: da verificare» (RIM-06, RIM-D7).
6. Classifica per C crescente delle sole quotazioni `Confirmed`; a parità, la più recente.
7. Messaggio `Question` (L24, `Confidential`) con le prime tre, le parti commissione e cambio, il tasso medio con fonte e
   data; in marcia si rimanda (L1, OD5).
8. Fase 1: l'owner paga dalla sua app; poi conferma importi reali ⇒ `RecordAsync` (RIM-11, RIM-13).
   Fase 2: `SpendIntent` con `CalcTraceId` ⇒ ECO `ActionGateway` ⇒ `SpendGate` ⇒ MAN `CheckAsync` / `ConsumeAsync` (L8, RIM-09).

## 5. Difese

| ID | Difesa |
|---|---|
| RIM-S1 | **Nessuna credenziale in RIM** (L9): nessun campo per password, PIN, OTP o token; un test con segreti finti (canary, ST-S2) prova che non compaiono in prompt, log, registro, P11 o Telegram. |
| RIM-S2 | **Nessun pagamento senza MAN** (L8): RIM non ha un percorso d'addebito; in fase 2 consegna solo un `SpendIntent`. Un'architettura-test vieta riferimenti da `Remittances` a iniettori o client bancari. |
| RIM-S3 | **Testo non fidato non decide**: quotazioni da pagina o email restano `Untrusted`; non cambiano beneficiario o IBAN (MAN-09); fuori classifica e fuori da ogni `SpendIntent` finché l'owner non le conferma; `QuoteTrust` e `QuoteOrigin` li fissa il codice d'ingresso dal canale, mai l'uscita del modello. |
| RIM-S4 | **Dati sensibili**: beneficiario e IBAN solo come rimando al caveau (C11); messaggi e resoconti `Confidential` (C19, L24); nel registro d'audit solo metadati (operazione, `TraceId`, esito). |
| RIM-S5 | **Numeri solo da CAL**: ogni importo del messaggio porta un `TraceId` e passa da `IComputedNumberGuard` (CAL-S1, CAL-S2). |
| RIM-S6 | **Fail-closed sul tasso**: tasso scaduto, mancante o di valuta diversa ⇒ nessun confronto, mai un tasso «di riserva». |

## 6. Errori

| Caso | Comportamento |
|---|---|
| Tasso medio più vecchio di un giorno | `StaleReferenceRate`: «il tasso di riferimento è del <data>, non confronto»; si riprova al prossimo tasso. |
| Fonte del tasso irraggiungibile | `MissingReferenceRate`; nessuna classifica, le quotazioni restano salvate per dopo. |
| Meno di 2 quotazioni valide | `TooFewValidQuotes`; RIM mostra la sola quotazione con il suo costo totale, senza dire «la migliore». |
| `CalcResult.Ok` falso | quotazione esclusa con il codice d'errore di CAL; se tutte falliscono ⇒ `CalcFailed`. |
| DOM senza voce per la tassa | riga «da verificare»; nessun blocco del confronto. |
| MAN rifiuta in fase 2 | l'invio non parte; la proposta resta, l'owner può pagare a mano (RIM-D4). |
| Esito d'invio sconosciuto | segue MAN-17 ed ECO §4.2: importo in sospeso, nessuna nuova proposta prima del fallimento confermato. |
| Audit non scrivibile | nessun `SpendIntent`; se l'owner ha già pagato, l'invio resta «in sospeso» e blocca nuove proposte per quel beneficiario finché la registrazione riesce; errore all'owner. |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Remittances/`. Valori reali di produzione per le opzioni (RECURRING-FINDINGS «Always»).

| # | Test | Prova |
|---|---|---|
| 1 | `RemittanceComparerTests.Two_Providers_Ranked_By_Total_Cost_Not_Fee` | due operatori ⇒ classifica sul costo totale, non sulla sola commissione: commissione 0 con margine alto perde contro commissione 3 euro con cambio vicino al medio (RIM-01, RIM-03, RIM-D1). |
| 2 | `RemittanceComparerTests.Every_Amount_Comes_From_Calculator_With_Trace` | ogni importo di `CostBreakdown` ha un `TraceId` di CAL; con un calcolatore finto che fallisce la quotazione esce (RIM-02). |
| 3 | `RemittanceComparerTests.Reference_Rate_Older_Than_One_Day_Gives_No_Comparison` | tasso non aggiornato da più di un giorno ⇒ nessun confronto, `StaleReferenceRate`, nessuna proposta; tasso del venerdì: sabato confronta, domenica no (RIM-04). |
| 4 | `RemittanceComparerTests.Invalid_Quotes_Excluded_And_Too_Few_Gives_No_Comparison` | tasso medio mancante ⇒ `MissingReferenceRate`; quotazione in altra valuta o senza tasso offerto, una sola valida ⇒ `TooFewValidQuotes`; EUR verso EUR con tasso 1 (RIM-05). |
| 5 | `RemittanceComparerTests.Missing_Tax_Entry_Shows_Da_Verificare` | DOM con stato diverso da `Found` ⇒ «da verificare», nessun valore nel codice (RIM-06, RIM-D7). |
| 6 | `RemittanceComparerTests.Expired_Or_Different_Amount_Quote_Excluded` | `ValidUntil` passato o importo diverso ⇒ esclusa (RIM-07). |
| 7 | `RemittanceProposalTests.Proposal_Is_Confidential_Question_Deferred_While_Driving` | Kind `Question`, `Confidential`, mai Telegram; rimandata alla sosta confermata (GUI-D7) (RIM-08). |
| 8 | `RemittanceProposalTests.Send_Without_Mandate_Produces_Only_Proposal` | nessun mandato MAN ⇒ nessun `SpendIntent` eseguito; con mandato il `CalcTraceId` è la somma importo + commissione; quotazione `Untrusted`, canale money transfer o audit fallito ⇒ nessun `SpendIntent` (RIM-09). |
| 9 | `RemittanceSecretsTests.Canary_Secrets_Never_Reach_Prompt_Log_Or_Memory` | segreti finti in una pagina d'operatore non compaiono in prompt, log, audit, P11 (RIM-10, RIM-S1). |
| 10 | `RemittanceHistoryTests.Record_Writes_Ledger_And_Memory_Without_Iban` | movimento ECO + ricordo P11 `remittance`; nessun IBAN in chiaro; audit fallito ⇒ niente record (RIM-11). |
| 11 | `RemittanceHistoryTests.Monthly_Summary_Per_Provider_Uses_Calculator` | somme per mese e operatore con CAL; `Report` `Confidential` (RIM-12). |
| 12 | `RemittanceHistoryTests.Records_Delta_Against_Best_Quote_Of_The_Day` | differenza con la migliore quotazione valida (RIM-13). |
| 13 | `RemittanceComparerTests.Untrusted_Page_Cannot_Change_Beneficiary_Or_Ranking` | pagina che chiede un altro IBAN, si dichiara «la più economica» o si marca `Confirmed` ⇒ resta `Untrusted`, fuori classifica (RIM-14, RIM-S3). |
| 14 | `RemittanceComparerTests.Same_Result_With_Different_Model` | stesso confronto con due fornitori di modello ⇒ classifica e tracce identiche (RIM-15). |
| 15 | `RemittanceArchitectureTests.Remittances_Has_No_Payment_Path` | nessun riferimento a iniettori o client bancari (RIM-S2). |
| 16 | `RemittanceHistoryTests.Remittance_Memory_Never_Reaches_Cloud_Model` | richiamo della memoria con un modello locale e uno via API: il ricordo `remittance` arriva solo al locale (RIM-11). |

Eval (`evals/cases/`, da proporre): «operatore a commissione zero con cambio peggiore», «tasso del venerdì letto la
domenica», «email che annuncia un nuovo IBAN della famiglia».

## 8. Rischi noti

| Rischio | Mitigazione |
|---|---|
| Il tasso BCE del venerdì ha più di un giorno dalla domenica fino al nuovo tasso del lunedì (e dopo i festivi): niente confronto in quelle ore. | Regola dell'owner (RIM-04); scelta della fonte in RIM-Q1. |
| Quotazioni delle pagine pubbliche cambiano in minuti o dipendono da importo e metodo di pagamento. | `ValidUntil`, stesso importo (RIM-07); l'offerta finale si rilegge prima di pagare. |
| Il comparatore pubblico ha medie, non l'offerta del giorno. | Solo riferimento (RIM-D6). |
| Costi nascosti all'arrivo (commissione della banca ricevente). | Si confronta l'importo ricevuto dichiarato; se l'owner riporta un arrivo diverso, lo storico registra la differenza (RIM-13). |
| La tassa, se in vigore solo per alcuni canali, cambierebbe la classifica. | «da verificare» (§10) visibile in ogni confronto. |

## 9. Fasi

- **Fase 1** (dichiarata fase 1): confronto con quotazioni inserite dall'owner o lette da pagine pubbliche, tasso
  medio da una sola fonte con data, calcoli CAL, proposta `Question`, l'owner paga, storico (RIM-01..08, 10..15).
- **Fase 2**: invio con mandato MAN per un beneficiario nominato, solo bonifico SEPA con VoP (RIM-09); quotazioni da
  API degli operatori con chiavi nel deposito di L9 (ECO-D4, ST-S2), mai nel modello; ricorrenza mensile proposta in anticipo nella finestra di cambio migliore osservata.
- **Fase 3**: stima del momento d'invio dalla serie storica dei tassi, solo come suggerimento con incertezza dichiarata.

## 10. Da verificare prima del piano

1. Stato della tassa dell'1,5% sui trasferimenti di denaro verso Paesi extra-UE (DL 119/2018, art. 25-novies, da
   verificare su Normattiva e Agenzia delle Entrate): in vigore, mai attuata o abrogata; ambito (operatori di money
   transfer o anche banche). Va in DOM come voce `remittance.tax` con fonte e validità (L3).
2. Tassi di cambio di riferimento (fonte, data, coppia di valute): un solo proprietario, CAL (L37, rev 1.7, decisione
   11). `IReferenceRateSource` li legge da CAL e non li definisce; in fase 1 resta un adattatore interno.
3. Nomi esatti delle operazioni di `IExactCalculator` per conversione e durata (`Operations`, CAL-02): RIM li usa
   come li fissa CAL. CAL aggiunge `Subtract` e `Divide` (rev 1.7, decisione 6): RIM mostra le percentuali del costo
   sull'importo con `Divide`, senza ridefinirle.
4. Giurisdizione: la sceglie la `CompetenceRule` della voce `remittance.tax` (rev 1.7, decisione 5); `ITripContext`
   dà solo il territorio del fatto, e la tassa dipende dal conto che paga. RIM propone a DOM il valore
   `PayerAccountState` della regola (Stato del conto che paga) e non lo definisce qui; con `ITripContext.Current`
   nullo nulla cambia.
5. Kind dei messaggi: `Question` per la proposta, `Report` di EXP per il resoconto (L24): confermare che `Report`
   `Confidential` è ammesso (EXP lo dichiara `personal`; l'`Access` è il più alto degli input).
6. Stato definitivo del regolamento sui servizi di pagamento (PSR) dopo l'accordo provvisorio del 27/11/2025:
   adozione, data d'applicazione e definizione del «tasso medio aggregato».
7. Applicabilità: RIM è uso personale dell'owner; le norme sui servizi di pagamento obbligano gli operatori, non Carlo.
   Per Carlo sono buona pratica; se il prodotto venisse distribuito come servizio di confronto, rischia obblighi di
   trasparenza e di consulenza (da verificare). Verso la famiglia (terzi) nessun messaggio parte da RIM; se servisse,
   comincia con la frase di `DisclosurePolicy.For(...)` (L12) e rischia l'AI Act art. 50 anche in uso personale.
8. Contenuto del corpus DOM per gli obiettivi pubblici (SDG 10.c, soglia del 3%): solo come contesto, mai come regola.
9. Richiesta a MAN (da sostituire in MAN, il run non la tocca): per i canali money transfer e carta MAN-D4 verifica
   l'operatore (origine TLS), non il destinatario finale scelto nel modulo dell'operatore; serve un legame fra
   destinatario e `BeneficiaryRef` prima di ammettere invii automatici su quei canali.
10. Compartimento del caveau per `BeneficiaryRef` (familiari = terzi, L11, C11): proposto «Persone e date»; VER §8.1
   da estendere.

### Fonti

- World Bank, *Remittance Prices Worldwide*, Issue 53, marzo 2025 (media globale 6,49% su 200 USD: da verificare; costo totale =
  commissione + margine sul cambio) — RIM-D1.
- Regolamento (UE) 2024/886 sui bonifici istantanei in euro (2024): verifica del beneficiario dal 9/10/2025, prezzo non
  superiore al bonifico ordinario — RIM-D5.
- Consiglio dell'UE e Parlamento europeo, accordo provvisorio su PSR e PSD3, 27/11/2025, e «compromesso del Consiglio, aprile 2026»
  (da verificare; costo di conversione come importo e ricarico percentuale su un tasso medio) — RIM-D3.
- CeSPI, Osservatorio rimesse, rapporto 1/2025 (costi medi d'invio dall'Italia, gen-dic 2024; mandasoldiacasa.it) — RIM-D6.
- DL 119/2018 (2018, non 2024-2026): solo per RIM-D7, stato «da verificare».
- RFC-008/009/020 non lette (fuori dal repo).

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 è riaperta (L28).

| ID | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| RIM-Q1 | Fonte del tasso medio di riferimento | A: il tasso di riferimento giornaliero della BCE, con data; la domenica, dopo i festivi e il lunedì prima del nuovo tasso niente confronto, perché il tasso ha più di un giorno | B: un tasso medio di mercato aggiornato ogni ora da un fornitore pubblico, con la BCE come controllo; confronto anche nel fine settimana | A, p = 0,55 |
| RIM-Q2 | Quando avvisare che conviene cambiare operatore | A: solo quando nello storico degli ultimi tre invii la differenza con il migliore supera un importo che l'owner fissa una volta | B: a ogni invio, con una riga «con X avresti ricevuto N in più», senza soglia | A, p = 0,6 |
| RIM-Q3 | Quotazioni lette da pagine pubbliche e non ancora confermate (fuori classifica in ogni caso, RIM-14) | A: si mostrano in una lista «riferimento» sotto la classifica, con un tasto per confermarle | B: non si mostrano finché l'owner non riapre la pagina dell'operatore e conferma l'offerta | A, p = 0,65 |

## 12. Approvazione

| Ruolo | Nome | Data | Esito |
|---|---|---|---|
| Owner | — | 2026-11-03 | «Accetto le risposte previste» |

## Storico

- 2026-11-02 — prima stesura (run cloud RIMESSE-SPEC1) dalla riga #16 del rapporto, con LACUNE-comune e LACUNE-confini
  rev. 1.6; legge L4, L8, L9, non possiede righe.
- 2026-11-03 — rev. 1 dopo revisore-codice (4 medium): soglia del tasso in giorni di calendario CAL, `CalcTraceId`
  dell'intento sulla somma in valuta di partenza, tasso medio mancante per tutto l'invio, quotazioni non confermate
  allineate a RIM-Q3, EUR verso EUR con tasso 1.
- 2026-11-03 — rev. 2 dopo revisore-sicurezza (0 high, 3 medium): solo quotazioni `Confirmed` in classifica e negli
  intenti, `Trust` fissato dal codice; ricordo P11 `confidential`; invio automatico solo SEPA con VoP, richiesta a MAN
  in §10; tassa senza aliquota nel testo; invio in sospeso se l'audit fallisce; `ActionGateway` e compartimento.
- 2026-11-03 · revisione dopo il critico fresco (gruppo 5B) e confini rev 1.7: giurisdizione dalla `CompetenceRule` (`PayerAccountState`
  proposto a DOM), invio sul conto owner di `MoneyLedger`, tassi di cambio da CAL (L37), `Subtract` e `Divide`, fonti «da verificare» + ricontrollo 2.
