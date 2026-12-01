# INSERZIONI-E-PREZZI — inserzioni oneste e prezzi dai venduti simili

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (cloud, task INSERZIONI-E-PREZZI-SPEC1) |

Riga #120 del rapporto «Carlo affari creatività e software»: Carlo scrive l'inserzione con foto vere e uso di AI dichiarato, propone il prezzo dai **venduti** simili con le fonti, e lega ogni vendita al suo incasso. Prefisso `VND`. Questa spec non possiede nessuna riga dei confini (`LACUNE-confini.md`): legge L3, L4, L10, L12, L20, L23, L24.

## Rapporti con codice e spec esistenti

**Codice** (`scripts/ref.ps1`, 2026-11-03): esiste solo `BudgetService.EvaluateSpend` (`src/Ryzhuk.Assistant.Core/Budget/BudgetService.cs:218-258`, classe 14-565). Non trovati («no symbol matches»): `RevenueDesk`, `SpendGate`, `MandateStore`, `ActionGateway`, `DisclosurePolicy`, `IDrivingState`. Sono progetto delle sorelle, non codice. Area nuova: `src/Ryzhuk.Assistant.Core/Listings/`.

**Sorelle** (`git show origin/task/<RAMO>:<file>` più grep; citate, mai ridefinite, L27):
- **ECO** (`task/ECONOMIA-SPEC1`, `2026-11-02-economia-carlo-design.md`): `RevenueDesk` (§3, ECO5) registra gli incassi su `ricavi:<linea>` con cliente e categoria fiscale (§4 punto 3); contatori e soglie DAC7 (§7); ECO-D4 un solo cancello di spesa. **VND estende ECO, non la ridefinisce**: aggiunge solo l'inserzione, il prezzo proposto e il legame vendita→incasso; i metodi di `RevenueDesk` che servono sono in §10.
- **RPT #119** (`task/REGOLE-PIATTAFORME-SPEC1`, `2026-11-03-regole-piattaforme-design.md`): `IPlatformRules.Evaluate` ⇒ `PlatformVerdict` (`Allowed`, `DraftOnly`, `Blocked`, `Reread`), RPT-03 piattaforma ignota ⇒ `DraftOnly`, RPT-D3 `Allowed` solo con fonte primaria letta per intero, `PlatformConstraints.AiDisclosure`.
- **ETC #123** (`task/ETICHETTE-CONTENUTI-SPEC1`, `2026-11-03-etichette-contenuti-design.md`): `IPublicationGate.EvaluateAsync`, `GateToken`, `IAiStatusRegistry`, `ILabelApplier`, ETC-10 piattaforma ignota ⇒ solo bozza. Senza il suo `GateToken` non esce nulla.
- **MAN** (`task/MANDATO-SPESA-SPEC1`, `2026-11-02-mandato-spesa-design.md`): `ISpendMandateStore.CheckAsync`/`ConsumeAsync`, MAN-D7 nessun tetto nel codice.
- **STR** (`2026-11-02-strumenti-azioni-design.md`): `ActionGateway`, `AutonomyLedger`, `QuarantineReader`. **GUI**: `IDrivingState` (L1). **PRE**: tipi di messaggio L24 (`FollowUp`, `Question`).

**Confini letti**: L3 `IDomainCorpus` (DOM), L4 `IExactCalculator` (CAL: `Subtract`, `Divide`, `Money` di CAL-04), L10 STP `EmergencyStop`, L12 `DisclosurePolicy` (TRZ), L20 USC (AMA → `OutboundDisclosureGuard` → USC → `PathScope`), L23 P11 (nessun deposito nuovo), L24 messaggi all'owner (PRE). Letti anche, senza possederli: L1, L11, L37.

## 1. Decisioni

Decisioni del capo 2026-11-03 (nel brief del task; non riaperte): perdita massima iniziale 300 € **nel mandato MAN**, mai nel codice (MAN-D7); pubblicazione mista. Decisioni dell'owner OD1-OD13: nessuna riguarda questa spec.

| Id | Decisione | Perché / fonte | p |
|---|---|---|---|
| VND-D1 | **Prezzo solo da almeno 3 venduti simili**, ognuno con fonte, data e prezzo finale. Meno di 3 ⇒ nessun prezzo, mai una stima «a sentimento» del modello | richiesta #120; un modello inventa i numeri; Etsy/eBay mostrano prezzi chiesti, non venduti | 0,95 |
| VND-D2 | **Tutti i conti li fa CAL** (L4): mediana, intervallo, margine, commissioni. Il modello non calcola mai | L4 (CAL); MEN MC-07 controlla solo che i numeri passino identici | 0,95 |
| VND-D3 | **Pubblicazione mista**: Carlo pubblica solo dove RPT dà `Allowed` (regola primaria letta per intero) **e** ETC dà il `GateToken`; altrove prepara la bozza e pubblica l'owner | decisione del capo; RPT-D3, RPT-03 | 0,95 |
| VND-D4 | **Foto vere**: l'immagine che mostra l'oggetto in vendita è una foto dell'owner (`AiStatus.No`); niente immagini generate o ritoccate in modo da cambiare l'oggetto. L'IA nel testo è dichiarata. L'art. 50 dell'AI Act per Carlo (uso proprio, art. 3(11)) verso i terzi «rischia» di applicarsi; la regola Etsy è **da verificare** (§10 punto 7) | Etsy Creativity Standards (2024); AI Act art. 50 | 0,85 |
| VND-D5 | **Ogni vendita ha un incasso**: stato `Closed` solo con un riferimento a un incasso registrato da `RevenueDesk`; senza incasso resta `Open` e dopo la scadenza avvisa l'owner | richiesta #120; ECO §4 punto 3 | 0,90 |
| VND-D6 | **Ogni spesa dell'inserzione** (promozione a pagamento, commissione anticipata, etichetta di spedizione acquistata da Carlo) passa da `ActionGateway` → `SpendGate` ⇒ MAN `CheckAsync`/`ConsumeAsync`. La perdita massima iniziale di 300 € vive nel mandato. Gli importi sono `Money` di CAL (CAL-04); i centesimi esistono solo nel `SpendIntent` di MAN, con conversione esatta (MAN §3: un resto ⇒ rifiuto, mai arrotondamento) | decisione 14 dei confini; decisione del capo; L4 | 0,90 |
| VND-D7 | **Comparabili sono dati non fidati**: titoli e descrizioni dei venduti arrivano come dati tipizzati da `QuarantineReader`, mai come istruzioni; la corrispondenza «simile» la decide il codice sugli attributi, non il modello | STR; prompt injection | 0,85 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| VND-01 | Un `ListingDraft` nasce da una richiesta dell'owner o da una proposta di Carlo (oggetto già nel registro dell'owner); porta oggetto, attributi (marca, modello, condizione, difetti), foto, testo, piattaforma, prezzo proposto e stato. |
| VND-02 | Il prezzo è una `PriceProposal` costruita solo da `ComparableSale` con `Sold = true`; un prezzo «chiesto» non è un comparabile. |
| VND-03 | Meno di 3 comparabili validi (VND-04) ⇒ `PriceProposal.Outcome = NoPrice` con motivo; la bozza resta senza prezzo e Carlo chiede all'owner di scriverlo. |
| VND-04 | Un comparabile è valido se: stessi attributi chiave (marca, modello, condizione entro la scala fissata), data di vendita dentro la finestra `ComparableWindowDays` (impostazione dell'owner, non nel codice), fonte e data di lettura presenti, prezzo finale noto, stessa valuta (nessuna conversione senza CAL e tasso di L37). Ogni campo del comparabile porta un `FieldOrigin` (`Structured`: API o esportazione letta dal codice; `OwnerAsserted`: detto o confermato dall'owner; `ModelExtracted`: estratto dal modello). `Sold`, prezzo, data e valuta contano solo se `Structured` o `OwnerAsserted`; un campo `ModelExtracted` (anche l'attributo, e ogni testo incollato in fase 1 che passa dal modello) non entra in un `Priced` finché l'owner non lo conferma. Il costruttore di `ComparableSale` è `internal` all'assembly di `Listings/` e lo usano solo le implementazioni di `IComparableSource`: il modello non può impostare `Sold` né altri campi; l'host di `SourceUrl` è un alias RPT-S3 della piattaforma. |
| VND-05 | Ogni cifra mostrata (mediana, intervallo, margine netto) porta il `CalcTraceId` di CAL e le fonti dei comparabili con titolo, data di vendita e data di lettura. |
| VND-06 | Le commissioni e le spese della piattaforma si leggono dalla regola RPT (`DomainKey`) o da L3; stato diverso da `Found` ⇒ margine netto «da verificare», mai calcolato. |
| VND-07 | Fonte dei venduti: API ufficiale o esportazione data dall'owner, solo dove RPT dà `Allowed` per l'azione `vendite.leggi_venduti`; altrimenti l'owner incolla o carica i dati. Mai lettura automatica di pagine che la regola non ammette. |
| VND-08 | L'immagine principale e ogni foto del prodotto devono avere `AiStatus.No` in `IAiStatusRegistry` (ETC); `Unknown` o `Yes` ⇒ non entra nell'inserzione come foto del prodotto. |
| VND-09 | Il testo è scritto da Carlo con il modello solo come redattore: i fatti (attributi, difetti, accessori) vengono dal registro e dall'owner; un fatto non presente non si scrive. |
| VND-10 | Il testo si apre con la frase intera di `DisclosurePolicy.For(Audience.ThirdParty, ChannelKind.Letter)` (L12, decisione 7), poi `PlatformConstraints.AiDisclosure` di RPT è applicato in più (RPT-D8). |
| VND-11 | Il testo esce dalla catena L12/L20: AMA → `OutboundDisclosureGuard` → USC → `PathScope`; foto senza metadati di posizione, numeri di serie e volti o documenti sullo sfondo. |
| VND-12 | La pubblicazione richiede `IPlatformRules.Evaluate` = `Allowed` **e** `IPublicationGate` = `Allow` con `GateToken`; `DraftOnly`, `Reread`, `Blocked` o gate `NeedsOwner`/`Block` ⇒ solo bozza. |
| VND-13 | Bozza da approvare o da pubblicare, domande e approvazioni: messaggio L24 `Question` (testo con titolo, prezzo, motivo, fonti; in marcia si rimanda, L1/OD5). `FollowUp` solo per l'avviso di incasso mancante (VND-15). L'`Access` è il più alto dei suoi input. |
| VND-14 | Una vendita è un `SaleRecord` con stati `Open` → `Paid` → `Shipped` → `Closed` (o `Refunded`); `Paid` e `Closed` esigono un `ReceiptRef` di `RevenueDesk`, mai un messaggio o uno screenshot dell'acquirente (testo non fidato, `QuarantineReader`). Etichetta di spedizione e «spedisci» solo da `Paid`. |
| VND-15 | Una vendita `Open` senza incasso oltre `UnpaidAlertDays` genera un `FollowUp` all'owner; Carlo non riscuote e non annulla da solo. |
| VND-16 | Dati dell'acquirente: solo ciò che serve alla spedizione, nel fascicolo della controparte (L11 `DTZ`, ruolo `Counterparty`), mai nel testo dell'inserzione. |
| VND-17 | Contatori di abitualità (vendite e incassi per piattaforma e anno) sono quelli di ECO `TaxBook`; VND legge i contatori e mostra l'avviso che già dà `TaxBook` (ECO), senza soglie né regime propri. |
| VND-18 | Se tra privati il recesso dei consumatori valga o no è **da verificare** con DOM (§10 punto 5): finché non c'è una voce `Found` in L3 l'inserzione non afferma né nega il recesso. La dicitura «privato» solo se l'owner lo conferma; se `TaxBook` indica abitualità, «da verificare». |
| VND-19 | Pubblicare, ribassare e rinnovare sono azioni `vendite.*` che passano solo da `ActionGateway`. Commissione d'inserzione non `Found` ⇒ `DraftOnly`; commissione maggiore di zero ⇒ `SpendGate` → MAN prima del connettore; rinnovo automatico spento senza un mandato ricorrente (MAN-D6). Lo stop è ricontrollato al momento dell'invio. |

## 3. Pezzi

Nomi in inglese, area `Listings/`. Nessuna riga L posseduta; ciò che manca nei confini è in §10.

```csharp
public enum ProposalOutcome { Priced, NoPrice }
public enum SaleState { Open, Paid, Shipped, Closed, Refunded }

public enum FieldOrigin { Structured, OwnerAsserted, ModelExtracted }
public sealed record SourcedField<T>(T Value, FieldOrigin Origin);
// Money = tipo di CAL (CAL-04), mai centesimi. Record non posizionale: proprietà `init` e un solo costruttore `internal` nell'assembly di `Listings/`; nessun costruttore pubblico (test 35).
public sealed record ComparableSale {
    public string SourceTitle { get; init; } public Uri SourceUrl { get; init; } public DateOnly ReadOn { get; init; }
    public SourcedField<DateOnly> SoldOn { get; init; } public SourcedField<Money> FinalPrice { get; init; } public SourcedField<bool> Sold { get; init; }
    public IReadOnlyDictionary<string, SourcedField<string>> Attributes { get; init; }   // la valuta è dentro Money
    internal ComparableSale(/* stessi campi */) { } }
public sealed record PriceProposal(ProposalOutcome Outcome, Money? Median, Money? Low, Money? High,
    IReadOnlyList<ComparableSale> Comparables, IReadOnlyList<string> CalcTraceIds, string? NoPriceReason, DateOnly ValidUntil);

public interface IComparableSource { Task<IReadOnlyList<ComparableSale>> FindAsync(ItemQuery q, CancellationToken ct); }
public interface IComparablePricer { PriceProposal Propose(ItemQuery q, IReadOnlyList<ComparableSale> found, DateOnly today); }
public interface IListingComposer { Task<ListingDraft> ComposeAsync(ListingRequest r, CancellationToken ct); }
public interface ISaleLedger {
    SaleRecord Open(string listingId, string platformId, Money price);
    SaleRecord Link(string saleId, string receiptRef);          // solo con un incasso già in RevenueDesk
    IReadOnlyList<SaleRecord> OpenOlderThan(TimeSpan age);
}
```

- `ComparableMatcher` (codice): confronta gli attributi; il modello può solo estrarli dal testo (`ModelExtracted`) e il codice li confronta (VND-D7, VND-04).
- `ComparablePricer` implementa `IComparablePricer`: filtra (VND-04), conta (VND-03), chiama `IExactCalculator` (mediana, `Subtract`, `Divide`; la mediana è in §10), scrive `CalcTraceIds`.
- `ListingPublisher`: costruisce il `PublicationCandidate` (ETC) e lo consegna a `ActionGateway` (STR); `ActionGateway` chiede `IPlatformRules.Evaluate` e il broker ETC consuma il `GateToken` (`IGateTokenVerifier.TryConsume`). VND non ha un proprio percorso verso il connettore; senza i due esiti positivi resta la bozza.
- `ComparableSale` e `SaleRecord` si salvano come `kind` nuovo di P11 (`comparable_sale`, `sale`), mai in un deposito proprio (L23). Il `ListingDraft` è il file di bozza di ETC (hash di `ContentHasher`), non un deposito nuovo.
- `ReceiptRef` è un riferimento opaco a una voce `RevenueDesk`; VND non ne ridefinisce i campi.

## 4. Flusso

1. L'owner chiede un'inserzione sul canale dell'owner (un'idea di Carlo resta una `Question` legata all'hash della bozza, ETC-16, e non si pubblica da sola): oggetto, attributi, foto vere. Le foto sono asset esterni (`Unknown`): all'ingresso si tolgono metadati di posizione e numeri di serie, l'owner conferma volti e documenti sullo sfondo e dichiara «non IA» la copia già ripulita, e solo allora `IAiStatusRegistry` registra `No` (ETC); senza la dichiarazione non entrano (VND-08).
2. `IComparableSource` cerca i venduti simili, solo con ciò che RPT `Allowed` ammette per `vendite.leggi_venduti` (VND-07), altrimenti chiede all'owner di incollarli.
3. `ComparablePricer` filtra e conta. Con meno di 3 valide ⇒ `NoPrice` (VND-03). Con 3 o più ⇒ `Priced` con mediana, intervallo, fonti e margine, tutto via CAL.
4. `IListingComposer` scrive il testo dai fatti del registro; apre con la frase TRZ (VND-10); catena d'uscita (VND-11).
5. `IPublicationGate` (ETC) valuta; `IPlatformRules.Evaluate` (RPT) valuta. Se entrambi positivi e il livello `vendite.pubblica_inserzione` dell'`AutonomyLedger` è raggiunto: pubblica `ListingPublisher`. Altrimenti bozza: `Question` all'owner (VND-13), che pubblica.
6. Se il mezzo è in marcia: `IDrivingState.AllowsChannel` falso ⇒ l'avviso resta in coda finché `AllowsChannel` è falso e la proposta d'inserzione si presenta alla sosta confermata (GUI-D7); con `AllowsChannel` vero solo un turno breve, senza proposte (OD5).
7. Alla vendita: `ISaleLedger.Open`; all'arrivo dell'incasso `RevenueDesk` lo registra su `ricavi:<linea>` e `Link` porta `Closed` (VND-14). Senza incasso dopo `UnpaidAlertDays`: `FollowUp` (VND-15).
8. Ogni spesa (promozione, etichetta) prima di partire passa da `SpendGate` ⇒ MAN (VND-D6).

## 5. Difese

| Id | Difesa |
|---|---|
| VND-S1 | Titoli e descrizioni dei comparabili sono dati non fidati (`QuarantineReader`); non entrano nei prompt come istruzioni e non decidono la corrispondenza (VND-D7). |
| VND-S2 | Un solo percorso verso la piattaforma: `ActionGateway` → broker ETC (RPT-01, ETC-15); `ListingPublisher` vi consegna soltanto il candidato; un secondo percorso è vietato da un test d'architettura. |
| VND-S3 | Nessuna credenziale della piattaforma nel `ListingDraft` né nei log; account solo come `AccountRef` opaco di RPT-S4. |
| VND-S4 | Nessun valore legale o importo di soglia nel codice: soglie e commissioni da L3/RPT; la perdita massima iniziale sta nel mandato MAN (MAN-D7). |
| VND-S5 | Foto con metadati rimossi da USC prima dell'uscita; indirizzo e dati dell'acquirente non compaiono mai nel testo pubblico (VND-16). |
| VND-S6 | Stop d'emergenza attivo (L10 STP `EmergencyStop`) ⇒ nessuna pubblicazione né spesa (MAN-18); la bozza resta salvata. |

## 6. Errori

| Situazione | Effetto |
|---|---|
| 0, 1 o 2 comparabili validi | `NoPrice`, motivo mostrato, bozza senza prezzo |
| Comparabile senza fonte, senza data o con prezzo chiesto | scartato, contato fra gli scarti |
| Fonte dei venduti non ammessa da RPT | l'owner incolla i dati; nessuna lettura automatica |
| Regola RPT scaduta (`Reread`) o piattaforma ignota | solo bozza |
| Gate ETC `NeedsOwner` o `Block` | solo bozza, motivo all'owner |
| Foto con `AiStatus` `Unknown` o `Yes` | foto non usata come foto del prodotto |
| Commissione non `Found` in L3/RPT | margine netto «da verificare» |
| CAL con errore | nessun numero mostrato |
| `ConsumeAsync` rifiuta una spesa | l'azione non parte, motivo all'owner |
| Incasso non registrato oltre `UnpaidAlertDays` | `FollowUp`, la vendita resta `Open` |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Listings/`. Classi con git, processi o Kestrel: nessuna in fase 1.

1. `ComparablePricer_TwoValidComparables_NoPrice` — VND-03, VND-D1.
2. `ComparablePricer_ThreeValidComparables_ReturnsMedianWithSources` — VND-02, VND-05 (fase 1: intervallo; mediana con CAL `Median`, §10 punto 2).
3. `ComparablePricer_AskingPriceIsNotComparable_Discarded` — VND-02.
4. `ComparablePricer_OutsideWindow_Discarded` — VND-04.
5. `ComparablePricer_MissingSourceOrDate_Discarded` — VND-04.
6. `ComparablePricer_MedianAndMarginComeFromCalculator` — VND-D2, VND-05.
7. `ComparablePricer_FeeNotFound_NetMarginToVerify` — VND-06.
8. `ComparableMatcher_InjectedInstructionInTitle_IgnoredByMatching` — VND-D7, VND-S1.
9. `ListingPublisher_PlatformDraftOnly_NeverPublishes` — VND-D3, VND-12.
10. `ListingPublisher_AllowedButNoGateToken_NeverPublishes` — VND-12, VND-S2.
11. `ListingPublisher_AllowedWithToken_Publishes` — VND-D3.
12. `ListingPublisher_StopActive_NoPublicationNoSpend` — VND-S6.
13. `ListingComposer_PhotoAiStatusUnknown_NotUsed` — VND-08.
14. `ListingComposer_TextStartsWithDisclosureSentence` — VND-10.
15. `ListingComposer_FactNotInRegistry_NotWritten` — VND-09.
16. `ListingComposer_PlatformAiFlagApplied` — VND-10.
17. `ListingPublisher_ExitChain_RunsGuardThenEgress` — VND-11.
18. `SaleLedger_ClosedWithoutReceipt_Rejected` — VND-D5, VND-14.
19. `SaleLedger_LinkWithReceipt_Closes` — VND-14.
20. `SaleLedger_OpenOlderThanAlertDays_RaisesFollowUp` — VND-15 (`FollowUp`, solo qui).
21. `ListingSpend_GoesThroughMandate_NoCapInCode` — VND-D6, VND-S4.
22. `ListingNotifier_DrivingState_DefersProposals` — §4 punto 6.
23. `SaleRecord_BuyerData_NotInPublicText` — VND-16, VND-S5.
24. `ListingArchitecture_OnlyActionGatewayReachesConnector` — VND-S2.
25. `ListingPricing_ModelChanged_SameProposal` — indipendenza dal modello.
26. `ListingPublisher_PlatformFee_RequiresMandate` — VND-19.
27. `ListingPublisher_FeeNotFound_DraftOnly` — VND-19.
28. `SaleLedger_PaidWithoutReceipt_Rejected` — VND-14.
29. `ShippingLabel_BeforePaid_Refused` — VND-14.
30. `ComparableMatcher_InjectedAttributes_NeedOwnerConfirmation` — VND-04, VND-D7.
31. `ComparablePricer_MixedCurrencies_Discarded` — VND-04.
32. `ListingIntake_GpsRemovedBeforeRegistration` — VND-11, VND-08.
33. `ListingDraft_Snapshot_HasNoCredentials` — VND-S3.
34. `ComparableSale_PastedTextViaModel_IsModelExtracted_NeedsOwnerConfirmationBeforePriced` — VND-04, VND-D7: il testo incollato in fase 1 passa dal modello ⇒ `ModelExtracted` ⇒ nessun `Priced` prima della conferma dell'owner.
35. `ComparableSale_Constructor_NotPublic_ModelCannotSetSold` — VND-04 (test d'architettura sul costruttore `internal`).
36. `Listings_Records_UseMoneyNotCents` — VND-D2, L4 (test d'architettura: nessun `long ...Cents` nei record di `Listings/`).
37. `ListingSpend_MoneyWithRemainder_RejectedNotRounded` — VND-D6, MAN §3.
38. `ListingNotifier_DraftToApprove_IsQuestionKind` — VND-13 (L24).

## 8. Rischi noti

- Pochi venduti recenti per oggetti rari: `NoPrice` è frequente; è voluto.
- I dati dei venduti dipendono dalla piattaforma e possono cambiare formato o essere vietati da RPT: la fase 1 funziona anche solo con dati incollati dall'owner.
- Una mediana può essere sbagliata se i «simili» non lo sono davvero: per questo gli attributi chiave sono confrontati dal codice e i comparabili sono mostrati.
- Vendite ripetute possono far scattare l'abitualità fiscale e doveri verso la piattaforma: VND avvisa, non decide (VND-17).
- Un'inserzione con foto vere ma un testo troppo ottimista espone l'owner a reclami: il testo usa solo fatti del registro (VND-09).
- Truffe di pagamento sulle vendite fra privati: Carlo non reputa mai pagato ciò che `RevenueDesk` non ha registrato (VND-D5).

- Acquistare un'etichetta manda l'indirizzo dell'acquirente al corriere: canale d'uscita da far passare da USC e dal ruolo `Counterparty` di DTZ (§10 punto 10).

## 9. Fasi

- **Fase 1 (dichiarata)**: bozza + `ComparablePricer` con dati incollati dall'owner; l'owner pubblica sempre; `ISaleLedger` con collegamento all'incasso; frase TRZ e gate ETC già nel flusso. Nessun connettore.
- **Fase 2**: `IComparableSource` per le piattaforme dove RPT dà `Allowed` per `vendite.leggi_venduti`; pubblicazione di Carlo dentro il livello `vendite.pubblica_inserzione`; ribasso entro una banda che fissa l'owner.
- **Fase 3**: più piattaforme, inserzioni in più lingue, riuso delle foto e dei testi per oggetti simili.

Dipendenze: RPT #119, ETC #123, ECO5 `RevenueDesk`, MAN, CAL. I soldi veri partono dopo il trasloco (ECO §12).

## 10. Da verificare prima del piano

1. `RevenueDesk` (ECO §3) non ha una firma pubblica nella spec: serve un metodo che dato un incasso restituisca un `ReceiptRef` e uno che cerchi un incasso per vendita. Modifica alla madre da portare nel piano ECO5; qui nessuna definizione.
2. CAL (§3 della sua spec) ha già `Sum`, `Multiply`, `Percent` e (L4) `Subtract`, `Divide`; manca la mediana. Proposta per CAL: solo `Median` (sulla lista dei `Money`), oppure `Sum` + `Divide` per la media come ripiego. Finché manca, la fase 1 mostra intervallo (`Subtract`) e comparabili senza mediana; i test 2 e 6 si completano con la mediana.
3. `ChannelKind` per un'inserzione: ora si usa `ChannelKind.Letter` (decisione 7 sui documenti per terzi). Se TRZ preferisce un valore `Listing`, è una modifica a TRZ.
4. I nomi `ActionKind` (`<area>.<verbo>`) li assegna STR `ActionClassifier` (RPT §3). Proposta a STR per le azioni di VND: `vendite.leggi_venduti`, `vendite.pubblica_inserzione`, `vendite.ribassa_inserzione`; quelle non ancora nelle tabelle di RPT si concordano nei piani RPT/STR. `PlatformLabelSupport` (ETC) è da concordare nel piano ETC.
5. Il diritto di recesso (Codice del consumo) e la dicitura «privato» tra privati: il testo della norma non è stato letto per intero; «da verificare» con DOM prima di scrivere nell'inserzione.
6. GPSR (Reg. (UE) 2023/988): per un venditore privato occasionale l'esclusione dal campo di applicazione è **da verificare**; per un venditore abituale rischia di applicarsi (informazioni di sicurezza sul prodotto).
7. Termini integrali di eBay, Vinted, Etsy non letti da questa spec: li legge RPT. Che Etsy richieda il flag IA nella scheda dal 2026 è da fonti secondarie, **da verificare** sul testo ufficiale.
8. Chi sia «simile» per categoria: la scala delle condizioni (nuovo, come nuovo, usato…) è da fissare in DOM o nell'impostazione dell'owner.
9. RFC non lette: RFC-008/009/020 fuori dal repo.
10. Indirizzo dell'acquirente verso il corriere per l'etichetta: confermare con USC/DTZ che il canale sia coperto da L20.
11. L37 (tassi di cambio, decisione 11) è proprietà di CAL: citata, non letta nel dettaglio.

**Proposte ai confini** (righe L40, L41, L42 e chiarimenti a L4 e L24):

12. Riga L40 per RPT: `IPlatformRules.Evaluate`, `TryClaimQuota` e `PlatformVerdict` (proprietario RPT), letti da VND, ETC e dalle spec che pubblicano.
13. Riga L41 per ETC: `IPublicationGate.EvaluateAsync`, `GateToken` e `IGateTokenVerifier.TryConsume` con un broker unico (ETC-15), letti da VND e dalle spec che pubblicano.
14. L4, proposta di chiarimento: `Money` di CAL-04 è l'unico tipo per gli importi in tutte le spec; i centesimi esistono solo all'interfaccia MAN (`SpendIntent`), con conversione esatta e rifiuto del resto (MAN §3).
15. Riga L42: i nomi `ActionKind` (`<area>.<verbo>`) li assegna STR `ActionClassifier`; le altre spec li propongono (punto 4).
16. L24, proposta di chiarimento: una bozza da pubblicare o approvare è una `Question`; gli `EarlyWarning` di spesa seguono L1. `FollowUp` resta per gli avvisi senza approvazione (VND-15).

### Fonti

- Regolamento (UE) 2024/1689 (AI Act), art. 50 e art. 3(11), GU UE 2024 → **VND-D4**, **VND-10** (frase TRZ, flag IA).
- Regolamento (UE) 2023/988 (GPSR), applicabile dal 13/12/2024, art. 22 (obblighi dei mercati online) → rischio §8 e §10 punto 6; l'esclusione dei privati non è stata confermata.
- *Etsy Creativity Standards* (etsy.com/legal/creativity, 2024) → **VND-D4** (foto vere, dichiarazione IA nella scheda).
- Aggiornamento 2026 della regola Etsy sul flag IA: **da verificare**, riportato solo da fonti secondarie non lette per intero; è una fonte distinta da TechCrunch, 2024-07-09, che riguarda la politica Etsy del 2024 e non può riportare un aggiornamento 2026 → **VND-D4**, §10 punto 7.
- *eBay Italia, filtro «Oggetti venduti»* (guida Fastweb, fonte secondaria; non primaria) → solo orientamento per VND-07, **da verificare**.

## 11. Punti aperti per l'owner

Le decisioni del capo (perdita 300 € nel mandato, pubblicazione mista) e OD1-OD13 non si riaprono. Risposta prevista con p.

| Id | Punto | A | B | Risposta prevista |
|---|---|---|---|---|
| VND-Q1 | Quanto indietro guardare per i venduti | A: 90 giorni (prezzi più freschi, meno dati, più `NoPrice`) | B: 180 giorni (più dati, prezzi più vecchi; per oggetti rari) | A, p=0,60; B ammessa per oggetti rari con avviso |
| VND-Q2 | Quale prezzo proporre | A: la mediana dei venduti | B: il 40° percentile (vende più in fretta, ricava meno) | A, p=0,65 |
| VND-Q3 | Ribasso dopo giorni senza vendita | A: solo proposta all'owner, sempre | B: Carlo ribassa da solo dentro una banda fissata dall'owner, quando il livello `vendite.ribassa_inserzione` è raggiunto | B, p=0,55 (C25: si cresce con la fiducia); fase 2 |
| VND-Q4 | Foto minime per pubblicare | A: almeno 3 foto vere | B: almeno 5 foto vere (meno contestazioni, più fatica) | A, p=0,65 |
| VND-Q5 | Giorni senza incasso prima dell'avviso | A: 3 giorni dalla vendita | B: 7 giorni | A, p=0,60 |
| VND-Q6 | Lingua delle inserzioni | A: solo italiano | B: italiano e inglese dove la piattaforma lo premia | A, p=0,70 in fase 1 |

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — creata (bozza per l'approvazione dell'owner); base `task/LACUNE-BASE` 30400024.
- 2026-11-03 — rev. 1 — correzioni del critico fresco G11 (Money di CAL, Question per la bozza, FieldOrigin, Median, L10 STP, fonti Etsy, ActionKind a STR, proposte ai confini)
- 2026-11-03 — rev. 1.1 — LOW del ricontrollo G11 sul delta, applicati dal coordinatore.
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
