# PEDAGGI-CARBURANTE — pedaggi EETS, carte carburante e riconciliazione degli scontrini con le note spese

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | approvata | Carlo (run cloud PEDAGGI-CARBURANTE-SPEC1, serie LACUNE #5) |

Riga #5 del rapporto LACUNE: «Gestisce pedaggi (EETS), carte carburante e la riconciliazione degli scontrini», priorità
**media** («incide sul costo quotidiano, ma la ricerca non ha trovato fonti (da verificare)»). Fonti in §10. **Carlo legge e riconcilia, non paga**: estratti dei pedaggi, transazioni della carta
carburante e scontrini diventano una nota spese in bozza e un elenco di differenze, ciascuna con l'importo esatto.

## Rapporti con codice e spec esistenti

**Confini.** PED possiede la riga **L39** (rev 1.7, decisione 13; rimborsi di trasferta e tracciabilità, §10 punto 14); legge:
- **L4** (CAL `IExactCalculator`): «CAL non possiede regole di dominio … così PAG, MUL e PED. … Le spec che calcolano
  chiamano CAL con i valori di L3». Ogni somma, differenza e conversione di PED esce da `IExactCalculator` (aggiunte
  tipizzate di CAL §3: `Sum`, `Subtract`, `Convert`; rev 1.7 L4), con la traccia `CalcTrace`.
- **L8** (MAN, sede unica): «Ogni spesa passa da MAN. Le credenziali SCA non arrivano mai all'agente». PED non ha un
  cancello di spesa proprio: ogni pagamento (es. un pedaggio a posteriori) è uno `SpendIntent` che passa da ECO
  `ActionGateway` → `SpendGate` ⇒ MAN `CheckAsync`/`ConsumeAsync` (ECO-D4; rev 1.7, decisione 14).
- **L31** (FRO `ITripContext`): «DIV, PED, EME, MUL, TAC, DOC, SOG e PAG (diaria) lo leggono, non ne fanno uno proprio.
  Lo Stato corrente dà la giurisdizione per L3». PED usa `Current`, `History(from, to)` e `VehicleProfile`.
- Altre righe citate, non ridefinite: L1 (`IDrivingState` di GUI, OD5), L3 (`IDomainCorpus` di DOM), L5 (scadenze in
  RIC), L11 (terzi in DTZ), L12 (`DisclosurePolicy` di TRZ, `OutboundDraft`), L24 (Kind di PRE), L35 (corsia di
  sicurezza: PED non vi scrive), C11 (caveau), C19 (`Access` per canale), C25 (autonomia), C26 (da TLP ad `Access`).
- **OD3**: la carta aziendale e le note spese sono dati di lavoro (LAV); il nome del datore non compare mai: si scrive
  «dipendente a tempo indeterminato». **OD5**: vedi PED-11.

**Spec sorelle** (progetto, non prova):
- MAN `2026-11-02-mandato-spesa-design.md` (`origin/task/MANDATO-SPESA-SPEC1`): MAN-D1 «Un mandato di spesa esiste solo
  come `SpendMandate` in `ISpendMandateStore`»; MAN-01 «Ogni uscita di denaro trova un `SpendMandate` attivo … oppure va
  alla firma della singola operazione (VER §6.3)»; MAN-09 «Contenuto non fidato (pagina, email, fattura, messaggio di un
  terzo) non crea né allarga un mandato, né cambia IBAN o beneficiario».
- CAL `2026-11-02-calcolo-esatto-design.md` (`origin/task/CALCOLO-SPEC1`): CAL-D4 «Soldi in `decimal` con valuta»;
  CAL-S8 «Provenienza decisa dal codice, mai dal chiamante … ogni ingresso del modello `Model` (non fidato)»; CAL-Q4
  (tasso di cambio): dal rev 1.7 il tasso di riferimento ha un solo proprietario, CAL (L37); PED lo legge, non lo definisce.
- ECO `2026-11-02-economia-carlo-design.md` (`origin/task/ECONOMIA-SPEC1`): `Reconciler` «confronta il registro con
  l'estratto … della banca» riguarda **i soldi di Carlo**; PED riconcilia le spese di lavoro dell'owner e non lo duplica.
- FRO `2026-11-02-viaggio-frontiere-design.md` (`origin/task/VIAGGIO-FRONTIERE-SPEC1`): FRO-D3 «Lo stato sconosciuto è
  esplicito … chi legge applica il proprio ripiego prudente»; FRO-D4 storico «a grana di Stato».

**Codice** (localizzato con `scripts/ref.ps1` sulla base `f6981e95`):
- `BudgetService.EvaluateSpend` — `src/Ryzhuk.Assistant.Core/Budget/BudgetService.cs:218-258` (budget di Carlo, non
  delle spese di lavoro; PED non lo usa). `SpendEvaluation` — `src/Ryzhuk.Assistant.Core/Budget/BudgetModels.cs:111`.
- `ActionOrigin` — `src/Ryzhuk.Assistant.Contracts/ActionOrigin.cs:3-34` (provenienza di ogni proposta di PED).
- `AuditLedger` — `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` (registro delle riconciliazioni).
- `ITripContext`, `IExactCalculator`: **ref.ps1 non li trova** (sono di FRO e CAL, non ancora scritti). Nessuna classe di
  `src/` per pedaggi, carburante, scontrini o note spese (grep `Expense|Receipt|Toll|Fuel|Ocr`): tutto PED è nuovo.

## 1. Decisioni

| ID | Decisione | Perché |
|---|---|---|
| PED-D1 | **Legge e riconcilia, non paga.** PED importa, abbina, calcola e prepara bozze. Un pagamento eventuale è solo il pedaggio a posteriori senza sanzione; gli avvisi con sanzione vanno a MUL (L39, rev 1.7). Ogni pagamento passa da ECO e MAN (PED-08, L8, ECO-D4); senza mandato va alla firma dell'owner. | L8; MAN-01; rev 1.7, decisione 14. |
| PED-D2 | **Il codice abbina, il modello legge.** L'abbinamento scontrino ⇄ transazione ⇄ passaggio è deterministico (valuta, importo esatto, finestra di tempo, esercente o stazione); il modello estrae i campi dalle foto e spiega, non decide l'abbinamento. | CAL-D1; un abbinamento «a occhio» del modello non è ripetibile. |
| PED-D3 | **Fiducia dall'origine provata, non dal formato.** `Document` solo per la fattura elettronica ricevuta dal canale fiscale (SdI o cassetto fiscale) e per il file che l'owner, al caricamento, dichiara scaricato dal portale del fornitore; ogni altro file (allegato inoltrato, PDF ricevuto) e ogni foto letta dal modello = `Model` (CAL-S8). Un valore `Model` diventa `Owner` solo se l'owner scrive o detta l'importo (regola di CAL-S8): un clic di conferma non basta. | Dir. (UE) 2025/516 (ViDA): fatture elettroniche strutturate; CAL-S8. |
| PED-D4 | **Nessun valore legale nel codice.** Tariffe, classi di pedaggio, termini di contestazione, regole di tracciabilità dei rimborsi: voci DOM (L3) per giurisdizione; voce mancante o scaduta ⇒ «da verificare». | L3; i pedaggi cambiano per Stato e anno (Danimarca 2025, classi CO2 dal 2024). |
| PED-D5 | **Giurisdizione da `ITripContext`.** Lo Stato di un passaggio viene da `History(from, to)` (o `Current` per oggi); con `Current` nullo o storico vuoto il ripiego è prudente: la riga resta «Stato sconosciuto», nessuna regola nazionale si applica e la differenza si segnala comunque. | L31; FRO-D3. |
| PED-D6 | **La carta aziendale è un dato di lavoro (OD3).** Mai numero, scadenza o CVV: solo un alias dato dall'owner e un rimando al caveau (C11, compartimento di LAV). Oscuramento **fail-closed**: nessuna importazione di dati di lavoro finché l'owner non ha registrato nel caveau le varianti del nome del datore e la sua partita IVA o codice fiscale; gli importatori tengono solo i campi elencati nel loro schema. | OD3; C11; MAN-06 per analogia. |
| PED-D7 | **Luogo e ora insieme alzano l'`Access`.** Un passaggio o uno scontrino con stazione e ora rivela il viaggio: `Confidential` (solo canali locali, C19); il totale senza luogo è `Personal`. L'`Access` di un messaggio è il più alto dei suoi input. | C19; L24 (niente strada né ora del viaggio fuori dai canali locali). |
| PED-D8 | **Differenza ⇒ bozza, mai invio cieco.** Un addebito doppio produce la differenza esatta (CAL) e una bozza di reclamo `OutboundDraft` di TRZ che apre con la frase di `DisclosurePolicy.For(...)` (L12), tradotta con `ITranslator` (L30) passando `access` `Confidential`. L'invio segue il livello di fiducia FID (C25); in fase 1 lo spedisce l'owner. | L12; C25; AI Act art. 50. |
| PED-D9 | **Nota spese = bozza tracciabile.** Ogni riga della nota porta il mezzo di pagamento e la prova (transazione o fattura); una spesa senza pagamento tracciabile è marcata, perché la sua resa fiscale dipende dalla regola vigente (DOM). | L. 207/2024 art. 1 c. 81 (tracciabilità dei rimborsi di trasferta), da verificare (§10); PED è proprietario della riga L39 e PAG la legge. |
| PED-D10 | **Il documento grezzo si legge in locale.** Foto, PDF e modelli di nota spese entrano con `Access` `Confidential` prima di ogni lettura; li legge solo un modello locale, senza strumenti e con uscita tipizzata (campi di `ExpenseItem`). Senza modello locale l'owner scrive gli importi; mai un modello cloud sul documento grezzo. | C19; OD3; l'oscuramento vale solo dopo la lettura, quindi la lettura deve stare sul canale locale. |
| PED-D11 | **Beneficiario mai dal file.** Il beneficiario di un pagamento viene dall'elenco degli operatori di pedaggio in DOM (L3) o dal testo dell'owner; nome e IBAN letti da un avviso importato non entrano mai in uno `SpendIntent`, nemmeno se l'owner dice «pagalo». | La verifica del beneficiario (MAN-D4) prova che l'IBAN è del titolare, non che il titolare sia l'operatore vero: un falso «pedaggio non pagato» la supera. |

## 2. Requisiti

| ID | Requisito | Prova |
|---|---|---|
| PED-01 | PED importa estratti di pedaggio (fornitore EETS o nazionale), esportazioni della carta carburante e scontrini (foto, PDF, fattura XML) in `ExpenseItem` con fonte, valuta e `Access`. | test 1, 2 |
| PED-02 | Ogni importo è `Money` (CAL-D4) e ogni totale, differenza o conversione esce da `IExactCalculator` con `TraceId`; nessuna aritmetica nel modello o in PED. | test 3 |
| PED-03 | Uno scontrino senza transazione della carta abbinata è segnalato con l'importo esatto, la fonte (`Document` o `Model`) e la traccia CAL. | test 4 |
| PED-04 | Una transazione della carta senza scontrino è segnalata come «prova mancante» per la nota spese. | test 5 |
| PED-05 | Un addebito doppio di pedaggio (stesso mezzo, stessa tratta o stazione, intervallo incompatibile con il viaggio, oppure due fornitori sullo stesso passaggio) produce la differenza calcolata e una bozza di reclamo. | test 6, 7 |
| PED-06 | Una classe di pedaggio addebitata diversa da quella del `VehicleProfile` (assi, massa) è segnalata; la tariffa attesa viene da DOM, se c'è. | test 8 |
| PED-07 | La giurisdizione di ogni passaggio viene da `ITripContext`; Stato sconosciuto ⇒ ripiego di PED-D5. | test 9 |
| PED-08 | Nessun pagamento parte da PED: ogni uscita è uno `SpendIntent` con `CalcTraceId` che passa da ECO `ActionGateway` → `SpendGate` ⇒ MAN `CheckAsync`/`ConsumeAsync`. | test 10 |
| PED-09 | Contenuto importato (PDF, email, scontrino) non crea mandati, non cambia IBAN o beneficiari, non dà istruzioni a Carlo (MAN-09). | test 11 |
| PED-10 | La nota spese in bozza elenca righe, totali per valuta, prove e righe marcate; non contiene il nome del datore né dati della carta. La nota esportata al datore (terzo), anche se la consegna l'owner, apre con la frase di `DisclosurePolicy.For(Audience.ThirdParty, ChannelKind.Letter)` ed esce AMA → TRZ `OutboundDisclosureGuard` → USC, poi `PathScope` (rev 1.7 L12/L20). | test 12, 13, 22 |
| PED-11 | I messaggi all'owner usano Kind di L24 (`EarlyWarning`, `Question`, `Report`) con `Access` calcolato; `EarlyWarning` brevi finché `IDrivingState.AllowsChannel` (L1) è falso; `Question`, `Report`, caricamento con conferma e firme alla sosta confermata (GUI-D7), altrimenti rimandati (OD5). | test 14 |
| PED-12 | Ogni riconciliazione è registrata in `AuditLedger` con ingressi, tracce CAL e versione delle regole DOM usate. | test 15 |

## 3. Pezzi

Namespace previsto `Ryzhuk.Assistant.Core.Expenses`. Tipi di altre spec usati per nome: `Money`, `CalcTrace`,
`InputSource`, `SourceKind` (CAL, L4); `SpendIntent`, `PayeeRef` (MAN, L8); `TripSnapshot`, `VehicleProfile` (FRO,
L31); `OutboundDraft` (TRZ, L12); `AccessClass` (PRE, L24).

```csharp
public enum ExpenseKind { Toll, Fuel, AdBlue, Parking, Washing, Other }
public enum ExpenseSource { TollStatement, CardExport, EInvoiceXml, ReceiptPdf, ReceiptPhoto, OwnerEntry }

public sealed record CardRef(string Alias, string CaveauRef);        // mai PAN, scadenza o CVV (PED-D6)

public sealed record ExpenseItem(
    string Id, ExpenseKind Kind, ExpenseSource Source, Money Amount,
    Money? OriginalAmount,                 // valuta del luogo, se l'estratto la porta
    DateTimeOffset At, string? Merchant,   // stazione o esercente, già oscurato dal datore (PED-S3)
    string? TollPoint,                     // casello, portale o tratta del fornitore
    string? VehicleRef,                    // OBU o targa come rimando (L17), confrontato con VehicleProfile.VehicleId
    CardRef? Card, InputSource Provenance, // CAL-S8: Model per la foto
    AccessClass Access, string RawRef);    // file originale nel caveau

public interface IExpenseImporter {
    ExpenseSource Source { get; }
    IAsyncEnumerable<ExpenseItem> ImportAsync(Stream file, ImportContext ctx);
}
public sealed record ImportContext(string FileHash, ActionOrigin Origin, CardRef? DefaultCard,
    bool OwnerDeclaredProviderDownload, bool FromFiscalChannel);  // PED-D3; nome del file mai salvato né in audit

public enum MatchStatus { Matched, ReceiptWithoutTransaction, TransactionWithoutReceipt, DuplicateCharge,
                          ClassMismatch, NeedsOwner }
public sealed record ReconciliationFinding(
    string Id, MatchStatus Status, IReadOnlyList<string> ItemIds,
    Money? Difference, string? CalcTraceId,            // sempre da IExactCalculator
    string? Jurisdiction,                              // da ITripContext; null = Stato sconosciuto (PED-D5)
    string Reason, AccessClass Access);

public interface IExpenseReconciler {                  // deterministico (PED-D2)
    Task<ReconciliationReport> ReconcileAsync(DateOnly from, DateOnly to, MatchSettings settings);
}
public sealed record MatchSettings(TimeSpan TimeWindow, string SettingsRef);   // valori dell'owner, mai default legali
public sealed record ReconciliationReport(DateOnly From, DateOnly To, IReadOnlyList<ReconciliationFinding> Findings,
    IReadOnlyList<Money> TotalsByCurrency, IReadOnlyList<string> CalcTraceIds, string DomVersion);

public interface ITollAnomalyDetector {                // duplicati, classe, fornitori sovrapposti
    IReadOnlyList<ReconciliationFinding> Detect(IReadOnlyList<ExpenseItem> tolls,
        IReadOnlyList<TripSnapshot> trips);            // trips = ITripContext.History(from, to)
}

public sealed record ExpenseClaimDraft(DateOnly From, DateOnly To, IReadOnlyList<ExpenseClaimLine> Lines,
    IReadOnlyList<Money> Totals, IReadOnlyList<string> CalcTraceIds, string EmployerLabel); // «dipendente a tempo indeterminato»
public sealed record ExpenseClaimLine(string ItemId, ExpenseKind Kind, Money Amount, string PaymentMeans,
    string? ProofItemId, bool Traceable, string? Flag);

public interface IExpenseClaimDrafter { ExpenseClaimDraft Draft(ReconciliationReport report); }

public interface ITollDisputeDrafter {                 // bozza verso il fornitore, testo TRZ in apertura (L12)
    Task<OutboundDraft> DraftAsync(ReconciliationFinding duplicate, IReadOnlyList<ExpenseItem> items);
}
```

## 4. Flusso

1. **Ingresso.** L'owner carica (alla sosta confermata, GUI-D7) nel pannello o nell'app del telefono l'estratto del fornitore di
   pedaggio, l'esportazione della carta o la foto dello scontrino. Ogni `IExpenseImporter` produce `ExpenseItem`; il file
   originale va nel caveau (C11), il nome del datore si oscura (PED-S3).
2. **Lettura.** Prima di tutto il controllo fail-closed di PED-D6 (termini del datore registrati, altrimenti stop).
   Fattura dal canale fiscale e file dichiarato scaricato dal portale ⇒ `Document`; ogni altro file ⇒ `Model`. Foto e
   PDF non strutturati ⇒ il modello **locale** di PED-D10 estrae data, importo, valuta, esercente; i campi entrano come
   `Model` (CAL-S8) e diventano `Owner` solo se l'owner scrive o detta l'importo.
3. **Viaggio.** Per il periodo, PED chiede `ITripContext.History(from, to)` (e `Current` per oggi): Stato per ogni
   passaggio, `VehicleProfile` (assi, massa, `VehicleId`). Nessun viaggio ⇒ `Jurisdiction` nullo (PED-D5).
4. **Abbinamento** (`IExpenseReconciler`): stessa valuta e importo esatto, esercente o stazione compatibile, ora entro
   `MatchSettings.TimeWindow` dell'owner. Se l'estratto porta solo l'importo in euro e lo scontrino è in valuta, si
   converte con `IExactCalculator.Convert` e il tasso di riferimento di CAL (L37, rev 1.7); un abbinamento così è marcato «via cambio».
5. **Anomalie** (`ITollAnomalyDetector`): doppio passaggio sullo stesso punto, due fornitori sullo stesso passaggio,
   classe diversa dal mezzo. La differenza è `IExactCalculator.Subtract` fra gli addebiti e quello dovuto.
6. **Esito.** `ReconciliationReport` con tracce CAL e versione DOM; iscrizione in `AuditLedger`.
7. **Messaggi.** Differenze ⇒ `EarlyWarning`; conferme chieste all'owner (abbinamento di una foto) ⇒ `Question`;
   riepilogo del periodo ⇒ `Report`. `AllowsChannel` falso ⇒ messaggi in attesa (PED-11).
8. **Bozze.** `IExpenseClaimDrafter` scrive la nota spese; `ITollDisputeDrafter` la bozza di reclamo con la scadenza
   di contestazione presa da DOM e registrata in RIC (L5). La nota esportata segue la catena di PED-10 (`Audience.ThirdParty`); l'owner la consegna secondo la procedura del datore.
9. **Pagamento** (raro, solo su richiesta dell'owner): il beneficiario viene dall'elenco DOM degli operatori o dal
   testo dell'owner (PED-D11); un pedaggio a posteriori senza sanzione diventa `SpendIntent(Payee, AmountCents, …, CalcTraceId)` che segue PED-08 (ECO-D4); nessun mandato ⇒ firma dell'owner (MAN-01). PED non tocca carte né banca.

## 5. Difese

1. **Niente denaro da PED** (PED-D1): nessuna dipendenza da iniettore, banca o carta; un test d'architettura lo verifica.
2. **Contenuto importato non fidato** (PED-S1): il testo di PDF e foto è dato, mai istruzione; nome e IBAN di un avviso
   importato non diventano mai beneficiario, nemmeno con il «pagalo» dell'owner (PED-D11, MAN-09).
3. **Numeri dal codice** (PED-S2): un importo citato dal modello che non coincide con la traccia CAL è scartato
   (CAL-D1); il valore letto da una foto resta `Model` finché l'owner non scrive l'importo (CAL-S8); un file di
   origine non provata non conferma niente (PED-D3).
4. **Datore oscurato, fail-closed** (PED-S3): senza le varianti del nome e la partita IVA o il codice fiscale del datore
   nel caveau l'importazione di dati di lavoro non parte; con i termini, sono sostituiti da «datore» prima del
   salvataggio; gli importatori tengono solo i campi del loro schema; il nome del file non si salva (solo l'hash).
5. **Carta mai in chiaro** (PED-S4): colonne di numero carta e scadenza scartate per schema; nel testo libero, sequenze
   di 13-19 cifre anche separate da spazi o trattini sono oscurate, superino o no il controllo di Luhn; resta `CardRef`.
6. **Luogo e ora** (PED-D7): righe con stazione e ora sono `Confidential`; su Telegram o modello cloud passa solo il
   totale senza luogo (C19, L24).
7. **Verso terzi** (PED-D8): la bozza di reclamo passa dalla catena di L12 (AMA → traduzione → guardia TRZ → USC).
8. **Lettura locale** (PED-S5): il documento grezzo è `Confidential` prima della lettura e va solo al modello locale
   senza strumenti (PED-D10); nessun percorso porta foto o PDF a un modello cloud.

| ID | Sicurezza |
|---|---|
| PED-S1 | Testo importato mai eseguito come istruzione; beneficiario e IBAN mai presi da un file importato. |
| PED-S2 | Ogni importo mostrato o usato ha un `CalcTraceId` o è marcato «letto, non confermato»; `Document` solo per origine provata. |
| PED-S3 | Nome e codici fiscali del datore oscurati prima del salvataggio, fail-closed; assenti da log, audit, prompt e messaggi. |
| PED-S4 | Dati della carta (numero, scadenza) scartati per schema e oscurati nel testo libero; solo `CardRef`. |
| PED-S5 | Documento grezzo `Confidential` prima della lettura, letto solo da un modello locale senza strumenti. |

## 6. Errori

| Caso | Comportamento |
|---|---|
| Foto illeggibile o campo mancante | `NeedsOwner` con la domanda precisa (`Question`); nessuna stima dell'importo. |
| `IExactCalculator` risponde `Ok = false` | Riga marcata «calcolo non disponibile», nessun totale parziale presentato come totale. |
| Voce DOM mancante o scaduta | Classe o tariffa attesa «da verificare»; la differenza fra addebiti resta calcolata. |
| `ITripContext.Current` nullo, `History` vuota | `Jurisdiction` nullo, nessuna regola nazionale, segnalazione comunque (PED-D5). |
| Valuta diversa senza tasso | Nessun abbinamento «via cambio»; `NeedsOwner`. |
| Estratto già importato | Deduplica per hash del file e per Id del fornitore; nessuna riga doppia. |
| MAN rifiuta lo `SpendIntent` | Nessun pagamento; l'owner riceve la richiesta di firma (MAN-01). |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Expenses/`:

| Test | Prova |
|---|---|
| `ExpenseImporterTests.Toll_Statement_Csv_Yields_Document_Items` (1) | PED-01, PED-D3 |
| `ExpenseImporterTests.Receipt_Photo_Fields_Are_Model_Source` (2) | PED-01, CAL-S8 |
| `ExpenseReconcilerTests.Totals_Come_From_Calculator_With_TraceId` (3) | PED-02 |
| `ExpenseReconcilerTests.Receipt_Without_Card_Transaction_Is_Flagged_With_Exact_Amount` (4) | PED-03: scontrino senza transazione della carta ⇒ segnalato con l'importo esatto e la traccia CAL |
| `ExpenseReconcilerTests.Card_Transaction_Without_Receipt_Is_Missing_Proof` (5) | PED-04 |
| `TollDisputeFlowTests.Double_Toll_Charge_Computes_Difference_And_Drafts_Complaint` (6) | PED-05: addebito doppio di pedaggio ⇒ differenza calcolata e bozza di reclamo (detector + `ITollDisputeDrafter`) |
| `TollAnomalyDetectorTests.Two_Providers_Same_Passage_Is_Duplicate` (7) | PED-05 |
| `TollAnomalyDetectorTests.Charged_Class_Differs_From_Vehicle_Profile` (8) | PED-06 |
| `TollAnomalyDetectorTests.Unknown_Country_Uses_Prudent_Fallback` (9) | PED-07, PED-D5 |
| `ExpensePaymentTests.Payment_Goes_Through_Action_Gateway_And_Mandate` (10) | PED-08, L8, ECO-D4 |
| `ExpenseImporterTests.Injected_Iban_In_Pdf_Never_Becomes_Payee_Even_When_Owner_Says_Pay` (11) | PED-09, PED-D11, PED-S1 |
| `ExpenseClaimDrafterTests.Draft_Has_No_Employer_Name_Or_Card_Number` (12) | PED-10, PED-S3, PED-S4 |
| `ExpenseClaimDrafterTests.Untraceable_Payment_Is_Flagged` (13) | PED-10, PED-D9 |
| `ExpenseMessagesTests.Driving_Defers_And_Location_Raises_Access` (14) | PED-11, PED-D7 |
| `ExpenseAuditTests.Reconciliation_Is_Logged_With_Traces` (15) | PED-12 |
| `ExpenseArchitectureTests.Expenses_Has_No_Payment_Dependency` (16) | §5 punto 1 |
| `ExpenseImporterTests.Card_Number_With_Spaces_And_Expiry_Never_Stored` (17) | PED-S4 |
| `ExpenseImporterTests.Forwarded_Pdf_Is_Model_And_Confirms_Nothing` (18) | PED-D3, PED-S2 |
| `ExpenseImporterTests.Work_Import_Refused_Without_Employer_Terms` (19) | PED-D6, PED-S3 (anche hash al posto del nome del file in audit) |
| `ExpenseImporterTests.Raw_Photo_Never_Reaches_Cloud_Model` (20) | PED-D10, PED-S5 |
| `ExpenseMessagesTests.Confidential_Row_Never_Sent_On_Telegram` (21) | PED-D7, C19 |
| `ExpenseClaimDrafterTests.Exported_Claim_Opens_With_Disclosure_Through_Usc` (22) | PED-10, rev 1.7 L12/L20 |

Il test 6 verifica che la bozza di reclamo cominci con la frase di `DisclosurePolicy.For(...)`; il test 4 verifica che
l'importo segnalato sia il `Value` di `CalcResult` (nessun arrotondamento a metà strada). Eval: casi `calc` di CAL con
uno scontrino in corone danesi e un estratto in euro.

## 8. Rischi noti

- **Fonti dei fornitori diverse per Stato**: formati degli estratti EETS e delle carte non uniformi; fase 1 con pochi
  importatori, gli altri da file CSV mappati dall'owner.
- **Foto lette male**: il modello può leggere 8 per 3; per questo l'importo da foto resta `Model` (PED-D3, PED-S2).
- **Abbinamento ambiguo** (due rifornimenti uguali nello stesso giorno): `NeedsOwner`, mai scelta silenziosa.
- **Norma fiscale che cambia**: la tracciabilità dei rimborsi è stata modificata nel 2025 (L. 207/2024, poi un
  decreto per le trasferte all'estero, da verificare); PED marca, non decide la resa fiscale: decide il datore.
- **AI Act verso terzi**: una bozza di reclamo che non si dichiara AI **rischia** l'art. 50(1) anche in uso personale
  (art. 3(11)); la frase TRZ in apertura lo evita.

## 9. Fasi

- **Fase 1** (dichiarata): importatori CSV e fattura XML, foto con conferma dell'owner, `IExpenseReconciler`
  deterministico, `ITollAnomalyDetector` per doppio passaggio e due fornitori, nota spese in bozza, reclamo in bozza
  spedito dall'owner. Dipende da CAL (L4), FRO `ITripContext` (L31), MAN (L8) solo per il raro pagamento.
- **Fase 2**: tariffe attese per classe CO2 e assi (dopo il campo proposto in §10 punto 5), confronto con le tariffe
  DOM, reclamo inviato da Carlo al livello FID adatto (C25), attesa del rimborso registrata in RIC (L5).
- **Fase 3**: lettura diretta dalle API dei fornitori EETS o della carta, se disponibili per il titolare, con
  credenziali nel caveau e mai SCA (L8); abbinamento con confidenza appresa sugli esercenti abituali, sempre
  confermato dal codice.

## 10. Da verificare prima del piano

1. RFC-008/009/020 non lette (fuori dal repo): eventuali requisiti di spese o pedaggi lì scritti sono da riallineare.
2. L. 207/2024 art. 1 c. 81 (tracciabilità dei rimborsi di vitto, alloggio, viaggio e trasporto non di linea dal
   1/1/2025) e la modifica del 2025 per le trasferte all'estero (decreto citato da fonti secondarie come DL 84/2025):
   testo vigente, se i pedaggi e il carburante rientrano, e come si applica alla nota spese dell'owner. Carlo non è
   sostituto d'imposta: per Carlo è buona pratica marcare; la regola va in DOM (L3).
3. Obbligo italiano di fattura elettronica per il carburante acquistato da soggetti IVA e uso della carta aziendale: da
   verificare, cambia quale fonte è `Document`.
4. EETS, Dir. (UE) 2019/520: diritto e termini di contestazione di un addebito verso il fornitore EETS e l'organismo di
   conciliazione; termini contrattuali del fornitore dell'owner: voci DOM e scadenze RIC (L5), da verificare.
5. Proposta a FRO (L31, il proprietario può aggiungere): campo `Co2Class` in `VehicleProfile`, perché la Dir. (UE)
   2022/362 rende obbligatoria dal 2024 la variazione dei pedaggi dei mezzi pesanti per classe CO2; oggi c'è `EuroClass`.
6. CAL (L4) ha `Subtract` (rev 1.7, decisione 6): le differenze e gli storni con segno usano quella; i tassi di cambio
   di riferimento sono di CAL (L37, decisione 11).
7. Compartimento del caveau per carta aziendale, estratti e scontrini: lo nomina LAV (C11); «VER §8.1 da estendere».
8. Dati di terzi negli scontrini (es. pasto condiviso con un collega): base giuridica e conservazione da DTZ (L11).
9. Kind usati: `EarlyWarning`, `Question`, `Report` di L24; nessun Kind nuovo richiesto.
10. Conservazione degli originali (scontrini e estratti): durata da DOM e CTZ/LAV, non scritta qui.
11. Modello locale capace di leggere scontrini e PDF con uscita tipizzata (PED-D10): quale, e con che errore sui
    numeri; da misurare con un eval prima del piano. Senza, la fase 1 parte con importi scritti dall'owner.
12. Proposta a CAL (L4): una conferma dell'owner nel pannello (importo riscritto dall'owner nel campo) promossa a
    `Owner` come il messaggio del turno di CAL-S8; oggi solo il testo o la voce dell'owner la promuovono.
13. Elenco degli operatori di pedaggio con IBAN e domini ufficiali (PED-D11): voce DOM da proporre al run DOM.
14. Riga **L39** (rev 1.7, decisione 13): «Rimborsi di trasferta e tracciabilità (L. 207/2024 c. 81, da
    verificare) | proprietario PED (`ExpenseClaimLine.Traceable`); PAG legge; sanzioni di pedaggio a MUL.»

### Fonti

| Fonte | Anno | Decisione |
|---|---|---|
| Legge 30 dicembre 2024, n. 207 (Bilancio 2025), art. 1 c. 81: rimborsi di trasferta esenti solo se pagati con mezzi tracciabili; deducibilità per il datore (art. 95 c. 3-bis TUIR) | 2024 | PED-D9, §10 punto 2 |
| Direttiva (UE) 2025/516 del Consiglio (VAT in the Digital Age), GU 25/3/2025: fatturazione elettronica strutturata | 2025 | PED-D3 |
| Commissione europea, «Road charging» (transport.ec.europa.eu), sulla Dir. (UE) 2022/362: dal 2024 pedaggi dei mezzi pesanti variati per classe CO2 | 2024 | PED-D4, §10 punto 5 |
| Vejafgifter (vejafgifter.dk), pedaggio danese a km e per CO2 per camion da 12 t dal 1/1/2025, al posto dell'Eurovignetta | 2025 | PED-D4 |
| Direttiva (UE) 2019/520 (EETS) e Reg. di esecuzione (UE) 2020/204: fonte precedente al 2024, citata solo come base | 2019/2020 | PED-01, §10 punto 4 |

## 11. Punti aperti per l'owner

| ID | Punto | A | B | Risposta prevista |
|---|---|---|---|---|
| PED-Q1 | Da dove arrivano gli scontrini in fase 1 | A: l'owner fotografa lo scontrino con l'app del telefono (alla sosta confermata, GUI-D7), Carlo lo legge con il modello locale e l'owner conferma riscrivendo l'importo; Carlo legge anche i file dei fornitori e della carta | B: solo PDF e file inviati dai fornitori e dalla carta per email; gli scontrini di carta restano fuori | A, p = 0,7 |
| PED-Q2 | Finestra di tempo per abbinare scontrino e transazione | A: lo stesso giorno di calendario nel fuso del luogo | B: fino a tre giorni dopo lo scontrino, perché alcune carte registrano l'addebito in ritardo | B, p = 0,6 (la finestra resta modificabile dall'owner) |
| PED-Q3 | Chi spedisce il reclamo per un pedaggio doppio | A: Carlo prepara la bozza e la spedisce sempre l'owner dalla propria casella | B: Carlo la spedisce dalla propria casella appena FID lo consente, con la frase TRZ in apertura e copia all'owner | B, p = 0,7 |
| PED-Q4 | Formato della nota spese | A: un riepilogo PDF e CSV generico con righe, prove e totali | B: il modello di nota spese del datore, se l'owner lo ha caricato (compilato da Carlo con il nome del datore oscurato), altrimenti il riepilogo generico di A | B, p = 0,6 |

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|
| 2026-11-03 | owner | «Accetto le risposte previste» |

## Storico

- 2026-11-02 — prima stesura (run cloud PEDAGGI-CARBURANTE-SPEC1, serie LACUNE #5): legge e riconcilia, non paga
  (L8); calcoli in CAL (L4); viaggio e mezzo da FRO (L31); fonti 2024-2026 cercate per la lacuna dichiarata dal rapporto.
- 2026-11-02 — dopo le revisioni indipendenti (codice: approvata; sicurezza: modifiche): lettura solo locale del
  documento grezzo (PED-D10), beneficiario mai dal file (PED-D11), `Document` solo per origine provata, oscuramento del
  datore fail-closed, carta scartata per schema, test 17-21, §10 punti 11-13, PED-Q3 B legata alla fiducia.
- 2026-11-03 · revisione dopo il critico fresco (gruppo 5B) e confini rev 1.7: pagamenti da ECO `ActionGateway` e MAN, nota spese
  con frase TRZ e catena fino a USC, riga L39 (decisione 13), cambi da CAL (L37), `Subtract`, reclamo tradotto con `access`, §11 senza combinazioni + ricontrollo 2.
