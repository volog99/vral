# ECO-ABITUALITA — personale o per rivendita: contatori e avvisi sul TaxBook

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud ECO-ABITUALITA-SPEC1) |

Estensione (L27) della spec Economia (`2026-11-02-economia-carlo-design.md`, ramo `task/ECONOMIA-SPEC1`). Aggiunge **un campo**
su ogni vendita («personale» / «per rivendita») e, sopra, contatori per anno e piattaforma con avvisi al 50% e all'80% delle
soglie DAC7 e ai segnali di abitualità. Carlo **non dà consulenza fiscale**: prepara i dati e rimanda al commercialista
(ECO-D9). Progetto, non prova di implementazione; ciò che non ho verificato è «da verificare».

Confini (`LACUNE-confini.md`): ABT possiede **L48** (regola ricorrente). Legge **L3** (`IDomainCorpus`: soglie e «e/o» DAC7),
**L4** (`IExactCalculator`: percentuali, `Sum` di `Money`), **C13** (`IOwnerClock`, citato in L5; ABT non usa le scadenze RIC), **L23** (P11: nessun deposito nuovo), **L27** (estensione, modifiche alla madre in §10).

## Rapporti con codice e spec esistenti

**Codice** (`powershell -NoProfile -File scripts/ref.ps1 <Simbolo>`, base `30400024`):

| Simbolo | Dove | Uso |
|---|---|---|
| `BudgetService` | `src/Ryzhuk.Assistant.Core/Budget/BudgetService.cs:14-565`; `EvaluateSpend` `:218-258` | Unico cancello di spesa oggi; ECO lo estende in `SpendGate`. Un acquisto per rivendere vi passa come ogni uscita (ABT-05). |
| `BudgetEntry` | `src/Ryzhuk.Assistant.Core/Budget/BudgetModels.cs:50-60` | Movimento attuale senza categoria fiscale né origine: ECO §3.1 lo migra nel registro; qui nessun cambio. |
| `BudgetSettings` | `BudgetModels.cs:72-93` | Impostazioni dell'owner; i valori di segnale (ABT-D4) vanno in un record gemello, non qui. |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | Una riga per avviso e per classificazione, senza importi in chiaro nel testo. |

Cercati e **non trovati**: `TaxBook`, `IDomainCorpus`, `IExactCalculator`, `SaleOrigin`; grep di `dac7` e `abitual` in `src/`: nessun risultato.
Nel codice non esiste nulla di DAC7: tutto è nuovo.

**Spec sorelle** (`git show` + grep; progetto, non prova):

| Spec | Sezione | Cosa dà |
|---|---|---|
| Economia (`task/ECONOMIA-SPEC1`) | ECO-D9 («tasse e questioni legali sono dell'owner»), EC-R8 (categoria fiscale, contatori, avviso all'80%), §3 `TaxBook`, `RevenueDesk`, piano dei conti `sospesi`, §7, ECO-D3 (registro mai cancellato), ECO-D4 | La madre. ABT-D1 la allarga in un punto solo; ECO-D9 non si tocca. |
| DOM (L3) | `IDomainCorpus.Get`, `DomainLookup` | Le soglie legali: mai nel codice. |
| CAL (L4, `task/CALCOLO-SPEC1`) | CAL-D4 (`Money` con valuta), `Sum`, `Evaluate` con `Divide`, `Subtract` | Ogni importo è `Money`; ogni somma è CAL `Sum`; ogni percentuale è CAL. |
| MAN (L8, decisioni del capo 2026-11-03) | `CheckAsync`, `ConsumeAsync` | La perdita massima iniziale di 300 € sta nel mandato MAN (MAN-D7), mai nel codice: ABT non la scrive. |
| RPT #119 REGOLE-PIATTAFORME (`task/REGOLE-PIATTAFORME-SPEC1`) | RPT-01, `IPlatformRules.Evaluate(Known, actionKind, accountRef, on)` → `PlatformDecision` (`PlatformVerdict`: `Allowed`, `DraftOnly`, `Blocked`, `Reread`; `DraftsAllowed`) | Dice dove Carlo può pubblicare e dove può solo preparare la bozza (ABT-D6); non è ancora in `LACUNE-confini.md`, vedi §10.4. |
| OPX #121 OPPORTUNITA-ED-ESPERIMENTI (`task/OPPORTUNITA-ED-ESPERIMENTI-SPEC1`) | OPX-D9 | L'arbitraggio sistematico di Carlo è fuori dalla fase 1 (ABT-D7). |
| C13 `IOwnerClock` (C13 di `UMANO-confini.md`) | orologio dell'owner | L'anno solare e il «oggi» dei contatori (ABT-02). |
| PRE (L24) | `EarlyWarning`, `Question`, `Report` | I messaggi all'owner. |
| GUI (L1) | `IDrivingState.AllowsChannel`, GUI-D7 | In marcia tutto rimandato (OD5). |

## 1. Decisioni

| ID | Decisione | Fonte | p |
|---|---|---|---|
| ABT-D1 | **Un solo campo in più** su ogni vendita: `SaleOrigin` = `Personal` (bene usato dall'owner) o `ForResale` (acquistato per rivendere). Non ha valore predefinito: senza campo la vendita **non è classificata** nel `TaxBook` (ABT-01). Il valore `Unclassified` non lo sceglie nessuno: lo assegna il sistema a ogni incasso di piattaforma senza origine o anteriore al campo, solo nei contatori (ABT-02). | rapporto «ECO TaxBook, delta ABITUALITA»; ECO-D9 | 0,85 |
| ABT-D2 | I contatori sono per **anno solare × piattaforma × origine**: numero di vendite e ricavi lordi come `Money` (CAL-D4, mai `double`), somme con CAL `Sum` (L4); l'anno solare è quello dell'owner da `IOwnerClock` (C13). **Ogni incasso di piattaforma entra nei contatori**, anche senza origine (`Unclassified`): escluderlo sottostimerebbe la soglia DAC7. Sono una tabella derivata dal registro (L23), mai un deposito nuovo. | EC-R8; ECO-D3 | 0,85 |
| ABT-D3 | Le soglie DAC7 (numero di operazioni, ricavi) e il loro legame («e» o «o») si leggono da DOM (L3) con fonte e data. Il legame è oggi **da verificare**: solo se le due soglie sono `Found` e `dac7.combination` non è `Found`, Carlo avvisa su **ciascuna** soglia da sola (la lettura più prudente) e lo scrive; una soglia non `Found` non calcola mai (L3, ABT-04). | rapporto; AdE FAQ gestori | 0,80 |
| ABT-D4 | Gli avvisi di abitualità sono **indizi**, non soglie di legge: la norma (art. 55 e 67 TUIR, testo non letto, §10.8) non ha soglia numerica secondo il rapporto. I valori degli indizi sono impostazioni dell'owner, non costanti e non valori legali. | rapporto; Cass. 7552/2025 | 0,75 |
| ABT-D5 | Carlo non qualifica: i testi dicono «rischia di essere considerata attività abituale», mai «sei un imprenditore» né «violi». Ogni avviso rimanda al commercialista. | ECO-D9 | 0,90 |
| ABT-D6 | **Pubblicazione mista** (decisione del capo 2026-11-03): Carlo pubblica un'inserzione solo se `IPlatformRules.Evaluate` (RPT-01) dà `Allowed` per quella piattaforma e account; con `DraftOnly` prepara la bozza (solo se `DraftsAllowed`) e pubblica l'owner; con `Blocked` o `Reread` non pubblica e non prepara. L'origine si decide alla bozza, non all'incasso. | decisione del capo | 0,90 |
| ABT-D7 | Un acquisto per rivendere è una spesa come ogni altra: passa da `ActionGateway` → `SpendGate` → MAN. Il tetto di perdita sta nel mandato MAN, mai qui. **In fase 1 `ForResale` registra solo acquisti fatti dall'owner**: l'acquisto per rivendere iniziato da Carlo (arbitraggio) è fuori dalla fase 1 fino a NEG (#59) e a questa estensione (OPX-D9), e `SpendGate` lo rifiuta. Nessun trading, crypto o scommessa. | ECO-D4; L8; OPX-D9 | 0,90 |

## 2. Requisiti

- **ABT-01** Ogni vendita classificata porta `SaleOrigin` `Personal` o `ForResale`; la classificazione senza campo è rifiutata con `SaleOriginMissing` e l'incasso resta in `sospesi` (ECO) fino alla scelta dell'owner. Il rifiuto non lo toglie dai contatori (ABT-02).
- **ABT-02** I contatori (vendite, ricavi lordi) sono per anno × piattaforma × origine e si ricalcolano dal registro: lo stesso registro dà gli stessi contatori. Ogni incasso di piattaforma conta, con origine `Personal`, `ForResale` o `Unclassified` (senza origine, o anteriore al campo, ABT-Q2); `IThresholdWatcher` somma **tutte** le origini. Alla scelta dell'owner, storno e riga nuova (ABT-07) spostano il conteggio da `Unclassified` all'origine scelta. Contatori e rivalutazione usano l'anno solare e «oggi» di `IOwnerClock` (C13).
- **ABT-03** Per ogni soglia DAC7 letta da DOM, avviso al 50% e all'80%, **una volta** per (anno, piattaforma, soglia, livello), con testo della fonte e data della voce. La valutazione gira a ogni incasso, **una volta al giorno** e **alla chiusura dell'anno** (`IOwnerClock`): un errore del calcolatore non fa perdere l'avviso (§6).
- **ABT-04** Voce DOM non `Found` (`LastKnown`, `ToVerify`, `Expired`, `Missing`): nessuna percentuale; solo «soglia da verificare» e conteggi grezzi (L3).
- **ABT-05** Gli indizi di abitualità sono valutati sull'anno solare: acquisti per rivendere, mesi con almeno una vendita, serie dello stesso `ItemRef`, margine sistematico. Le vendite `Unclassified` non contano né come `ForResale` né come `Personal`: restano nei conteggi grezzi. Superati i valori dell'owner, un avviso.
- **ABT-06** Ogni messaggio all'owner ha testo fisso e un Kind di L24: avviso all'80% o indizio ⇒ `EarlyWarning`; origine mancante ⇒ `Question`; 50% e riepilogo ⇒ `Report` (produttore EXP, §10.9). `Access`: `Confidential` se il testo porta importi, conteggi o piattaforma (solo canali e modello locali, PRE PR-18); `Personal` solo per un testo fisso senza dati («avviso fiscale: aprilo dal pannello»); sempre il più alto degli input (`Unknown` vale `Caveau`); stato di guida sconosciuto vale `Driving` (L1). Nessuna cifra legale scritta nel testo oltre a quella letta da DOM.
- **ABT-07** Cambio di `SaleOrigin` dopo la registrazione: solo con uno storno e una nuova riga (ECO-D3); la scelta originale resta nello storico.
- **ABT-08** Il riepilogo annuale per il commercialista (pacchetto ECO) include contatori, origine di ogni vendita e avvisi emessi; niente giudizio.
- **ABT-S1** Nessun importo né piattaforma in un testo diretto a Telegram o a un modello cloud: il testo con dati ha `Access` `Confidential` (solo canali locali, PR-18); `Personal` non basta, perché può andare su Telegram.
- **ABT-S2** Nessun valore di soglia, di indizio o di perdita nel codice: tutti da DOM, impostazioni dell'owner o mandato MAN.
- **ABT-S3** Il pacchetto che arriva al commercialista apre con la frase di `DisclosurePolicy.For(...)` di TRZ (L12), intero, e passa dalla catena d'uscita.

## 3. Pezzi

Nessuna interfaccia di L-righe è definita qui. Tipi nuovi, tutti sotto `TaxBook` (modifica alla madre in §10):

```csharp
public enum SaleOrigin { Personal, ForResale, Unclassified }   // Unclassified: solo dal sistema, solo nei contatori (ABT-02); mai scelta dall'owner

public sealed record SaleRecord(string SaleId, string Platform, DateOnly On, Money Gross,           // Money di CAL (CAL-D4)
    SaleOrigin Origin, string ItemRef, string? AcquisitionMoveId);   // l'acquisto dell'owner, se ForResale

public sealed record PlatformYearCounter(int Year, string Platform, SaleOrigin Origin, int Sales, Money Gross);   // somma con CAL Sum

public enum WatchLevel { Half, Eighty }

public sealed record ThresholdAlert(int Year, string Platform, string DomainKey, WatchLevel Level,
    string SourceText, DateOnly VerifiedOn);

public sealed record HabitualitySettings(IReadOnlyDictionary<string,long> Limits);  // dall'owner, ABT-D4

public interface ISaleOriginRegistrar
{
    // Aggiorna sempre i contatori (anche con Origin == Unclassified); classificazione nel TaxBook: Ok o SaleOriginMissing
    // Origin == Unclassified dal chiamante ⇒ SaleOriginMissing (solo il sistema lo assegna)
    Task<RegisterResult> RegisterAsync(SaleRecord sale, CancellationToken ct);
}

public interface IThresholdWatcher
{
    Task<IReadOnlyList<ThresholdAlert>> EvaluateAsync(int year, string platform, DateOnly on, CancellationToken ct);
}

public enum HabitualitySignal { ResalePurchases, ActiveMonths, Series, SystematicMargin }

public interface IHabitualitySignals
{
    Task<IReadOnlyList<HabitualitySignal>> EvaluateAsync(int year, DateOnly on, CancellationToken ct);  // indizi superati
}
```

`IThresholdWatcher` chiama `IDomainCorpus.Get` (chiavi proposte `dac7.transactions`, `dac7.gross`, `dac7.combination`; la giurisdizione la sceglie la `CompetenceRule` DOM della voce, non il chiamante, L3) e `IExactCalculator.Evaluate("Divide", …)` per la percentuale, `Sum` per i totali di `Money`; con `DomainLookup.Status` diverso da `Found` non calcola (ABT-04).

## 4. Flusso

1. **Bozza** (ABT-D6): Carlo prepara l'inserzione e propone l'origine. Se `IPlatformRules.Evaluate` dà `Allowed`, Carlo può pubblicare dentro il mandato; con `DraftOnly` pubblica l'owner (ABT-D6).
2. **Acquisto per rivendere** (solo dell'owner in fase 1, OPX-D9): `ActionGateway` → `SpendGate` → MAN `CheckAsync`/`ConsumeAsync`; il movimento porta l'origine `ForResale`. Un acquisto per rivendere iniziato da Carlo è rifiutato (ABT-D7).
3. **Incasso** (ECO `RevenueDesk`): `ISaleOriginRegistrar.RegisterAsync`. Il contatore si aggiorna comunque. Senza origine ⇒ `SaleOriginMissing`, incasso in `sospesi` e contatore `Unclassified`, domanda all'owner (`Question`, alla sosta confermata (GUI-D7)).
4. **Contatori**: aggiornati a ogni incasso; `IThresholdWatcher` (tutte le origini) valuta 50% e 80% a ogni incasso, ogni giorno e a fine anno; `IHabitualitySignals` valuta gli indizi.
5. **Avviso**: `EarlyWarning` all'80% e a un indizio superato; il 50% va nel `Report` mensile (ABT-Q3). Finché `AllowsChannel` è falso gli avvisi brevi sono rimandati (OD5, GUI-D7 per le proposte).
6. **Proposta**: «parlarne con il commercialista», come `Question` alla sosta confermata (GUI-D7). Carlo non scrive al commercialista da solo (ABT-Q4).

## 5. Difese

- Origine scelta dall'owner: Carlo la propone, non la impone; se la proposta e la scelta divergono, vale la scelta, annotata.
- Niente frazionamento a mano: lo stesso `ItemRef` non si splitta per restare sotto il 50% (segnale «serie»).
- Dati fiscali `Confidential` (mai Telegram né modello cloud); ogni testo verso un terzo, anche l'inserzione, apre con la frase TRZ e passa da `ActionGateway`; nome del datore di lavoro mai presente (OD3).
- Testi fissi e brevi, nessun consiglio di inquadramento (ABT-D5); le soglie vengono sempre con fonte e data.
- Nessun contatore azzerato: a fine anno si apre una riga nuova, la vecchia resta (ECO-D3).

## 6. Errori

| Caso | Esito |
|---|---|
| Vendita senza origine o anteriore al campo | `SaleOriginMissing`, non classificata, incasso in `sospesi`, `Question`; conta nei contatori come `Unclassified` |
| Voce DOM `Expired`/`Missing`/`ToVerify` | conteggi grezzi + «soglia da verificare», nessuna percentuale |
| Piattaforma ignota | contatore creato con il nome dichiarato; piattaforma non risolta da RPT ⇒ `Blocked` (RPT-01), nessuna pubblicazione, e nessuna bozza se `DraftsAllowed` è falso |
| Calcolatore non disponibile | nessun avviso inventato; errore in audit; rivalutazione alla scadenza successiva (ogni giorno e a fine anno), anche senza altre vendite |
| Canale non consentito (in marcia) | avviso rimandato, mai perso |
| Origine cambiata | storno + nuova riga (ABT-07) |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Economy/`:

1. `AbitualitaRegistrarTests.Sale_Without_Origin_Is_Not_Registered` — vendita senza campo ⇒ non registrata (ABT-01).
2. `AbitualitaRegistrarTests.Unregistered_Sale_Stays_In_Suspense` — l'incasso resta in `sospesi`.
3. `AbitualitaCounterTests.Counters_Split_By_Year_Platform_Origin` — ABT-02.
4. `AbitualitaCounterTests.Rebuild_From_Ledger_Gives_Same_Counters` — ABT-02, ECO-D3.
5. `AbitualitaThresholdTests.Eighty_Percent_Of_Threshold_Raises_One_Warning` — 80% della soglia ⇒ avviso (una volta, con fonte e data).
6. `AbitualitaThresholdTests.Fifty_Percent_Raises_One_Warning_At_Half_Level` — ABT-03.
7. `AbitualitaThresholdTests.Warning_Is_Not_Repeated_For_Same_Level` — dedup.
8. `AbitualitaThresholdTests.Non_Found_Domain_Value_Gives_No_Percentage` — ABT-04, L3.
9. `AbitualitaThresholdTests.Unknown_Combination_Warns_On_Each_Threshold_Alone` — ABT-D3.
10. `AbitualitaSignalsTests.Signal_Above_Owner_Limit_Raises_Warning` — ABT-05.
11. `AbitualitaSignalsTests.Resale_Purchase_Counts_Only_ForResale` — origine; `Unclassified` non conta.
12. `AbitualitaMessageTests.Warning_Text_Never_Says_Violates` — ABT-D5, ABT-06.
13. `AbitualitaMessageTests.Warning_With_Data_Is_Confidential_And_Vetoed_On_Telegram_And_Cloud` — ABT-S1: importi, conteggi e piattaforma mai fuori dai canali locali.
14. `AbitualitaMessageTests.Deferred_While_Channel_Not_Allowed` — OD5.
15. `AbitualitaCorrectionTests.Origin_Change_Uses_Reversal_Not_Edit` — ABT-07.
16. `AbitualitaPackageTests.Accountant_Package_Lists_Origin_And_Alerts` — ABT-08.
17. `AbitualitaPackageTests.Package_Opens_With_Disclosure_Phrase` — ABT-S3.
18. `AbitualitaCodeTests.No_Legal_Or_Loss_Value_In_Source` — ABT-S2.
19. `AbitualitaThresholdTests.Unclassified_Sale_Counts_Toward_Dac7_Threshold` — ABT-02: una vendita senza origine o anteriore al campo entra nella soglia e fa scattare l'avviso.
20. `AbitualitaCounterTests.Reclassification_Moves_Count_From_Unclassified` — ABT-07, ABT-02.
21. `AbitualitaCounterTests.Amounts_Are_Money_And_Summed_With_Calculator` — CAL-D4: nessun `long` né `double`, totale da CAL `Sum`.
22. `AbitualitaThresholdTests.Calculator_Failure_Is_Reevaluated_Daily_And_At_Year_End` — §6: nessun avviso perso se non arrivano altre vendite.
23. `AbitualitaSignalsTests.Split_Same_ItemRef_Counts_As_Series` — ABT-05, §5.
24. `AbitualitaSignalsTests.Carlo_Initiated_Resale_Purchase_Is_Refused_In_Phase_1` — ABT-D7, OPX-D9.
25. `AbitualitaCounterTests.Year_Boundary_Uses_Owner_Clock` — ABT-02, C13.
26. `AbitualitaPlatformTests.Publish_Only_When_Rules_Allowed` — ABT-D6: `Allowed` pubblica, `DraftOnly` solo bozza, `Blocked` niente.

## 8. Rischi noti

- Le fonti non concordano su «e» o «o» fra le due soglie DAC7 e sul «più di» o «almeno» al confine: l'avviso al 50%/80% resta utile ma non decide.
- Si può essere requalificati anche sotto le soglie (la valutazione è caso per caso): i contatori non rassicurano, avvisano.
- L'owner può scegliere male l'origine: il campo è dichiarato, non verificato; l'archivio storico la conserva.
- Troppi avvisi stancano: dedup per livello e 50% nel resoconto.
- Le regole delle piattaforme cambiano; RPT è una spec non ancora implementata: fino ad allora tutte le inserzioni restano bozze.
- Le vendite non classificate gonfiano i conteggi grezzi finché l'owner non le classifica: preferibile a una soglia sottostimata (ABT-Q2).

## 9. Fasi

**Fase 1 (dichiarata)**: campo `SaleOrigin` obbligatorio, contatori, avvisi al 50%/80% sulle soglie DOM, riga nel pacchetto del commercialista. Soglie in DOM; indizi solo il conteggio degli acquisti per rivendere (nessuna soglia di default: ABT-Q1).
**Fase 2**: acquisti per rivendere iniziati da Carlo (arbitraggio) solo dopo NEG (#59), con OPX-D9 e il mandato MAN; indizi completi (mesi, serie, margine), proposta di origine dalla bozza, lettura dell'estratto DAC7 che la piattaforma manda all'owner, se il formato è noto.

## 10. Da verificare prima del piano

1. «e» o «o» fra le due soglie DAC7 e «più di» / «almeno»: testo di D.Lgs. 32/2023 e provvedimento AdE da leggere; chiavi DOM da creare.
2. Cass. n. 7552 del 21 marzo 2025: testo non letto, citata dai commenti; e la sentenza opposta n. 10117/2023, solo frammento.
3. Modifica a ECO (L27): `TaxBook` guadagna `SaleOrigin`, `SaleRecord`, contatori; ECO-D9 e EC-R8 restano invariati.
4. Pezzo condiviso: RPT #119 esiste (`task/REGOLE-PIATTAFORME-SPEC1`, `IPlatformRules.Evaluate(Known, actionKind, accountRef, on)` → `PlatformDecision`, `DraftsAllowed`) ma non è in `LACUNE-confini.md`; la citiamo, non la definiamo. Proposta: riga L40, letta da OPX, ABT, PNB, ETC.
5. Chiavi e nomi degli input di `IExactCalculator.Evaluate("Divide", …)`: da CAL.
6. AI Act, art. 50 (2024/1689): dichiarazione dell'uso di AI in un'inserzione verso terzi e marcatura dei contenuti; qui «buona pratica» verso l'owner, verso i terzi «rischia»; la frase e la gestione sono di TRZ (L12), da verificare con TRZ.
7. Se la perdita massima iniziale di 300 € copra anche gli acquisti per rivendere: da scrivere nel mandato MAN (MAN-D7).
8. Art. 55 e 67 TUIR: testo non letto; l'assenza di soglia numerica viene dal rapporto e da commenti. Applicabilità: DAC7 obbliga le piattaforme, non Carlo né l'owner; i contatori sono buona pratica per capire cosa la piattaforma segnalerà. Gli art. 55/67 si applicherebbero all'owner (non a Carlo), che «rischia» la riqualificazione.
9. Il `Report` ha come produttore EXP (L24): ABT ne è un contributore; serve l'accordo con EXP su ambito e tetto. Nessun nuovo Kind proposto.
10. Proposta, riga L47 (precisa L4): gli importi sono sempre `Money` di CAL (CAL-D4) e le somme passano da CAL `Sum`; nessuna spec usa `long` o `double` per i soldi.
11. Proposta, regola ricorrente, riga L48: un contatore che alimenta una soglia legale somma **tutte** le origini, anche non classificate; escludere ciò che non è classificato dà un esito censurato (soglia sottostimata). Vale per ABT e per ogni spec con contatori di soglia.
12. Modifica alla madre (L27), come al punto 3: i contatori di `TaxBook` includono `Unclassified` e i totali sono `Money`.

### Fonti

- Regolamento (UE) 2024/1689 (AI Act), art. 3 e 50, 2024: decisione ABT-D6 (inserzioni e dichiarazione AI), buona pratica verso l'owner.
- Direttiva (UE) 2021/514 (DAC7), 2021, recepita con D.Lgs. 32/2023, 2023: ABT-D3; primarie, testo non letto.
- Agenzia delle Entrate, «FAQ gestori di piattaforme (imprese)», anno da verificare: soglie 30 operazioni / 2.000 €, «e/o» da verificare.
- Testo unico delle imposte sui redditi (TUIR), art. 55 e 67 (anno del testo da verificare; non letto): ABT-D4.
- Corte di giustizia UE, C-105/17 Kamenova, 2018: ABT-D4, chi vende ogni tanto beni usati difficilmente è un professionista.
- Cassazione, sentenza n. 7552 del 21 marzo 2025 (riportata da commenti professionali; testo non letto): ABT-D4, abitualità e continuità contano più della forma.
- Economia di Carlo, note «legge e tasse Italia» e rapporto «Carlo affari creatività e software», 2026: sintesi interna, secondaria.

## 11. Punti aperti per l'owner

| ID | Domanda | Risposta prevista | p |
|---|---|---|---|
| ABT-Q1 | Quali valori per gli indizi di abitualità? A) nessun valore finché non ne parli con il commercialista: fino ad allora Carlo conta e basta, senza avvisi di indizio. B) Carlo propone valori iniziali prudenti nel profilo e tu li approvi o cambi. | A | 0,60 |
| ABT-Q2 | Le vendite fatte prima di questo campo? A) le classifichi tu in blocco con un elenco; fino ad allora restano «da classificare» ed entrano nei contatori come `Unclassified` (contano per le soglie DAC7, non come indizi). B) entrano tutte come «personale» con la nota «storico». | A | 0,70 |
| ABT-Q3 | Come arrivano gli avvisi? A) 80% e indizi subito (`EarlyWarning`), 50% nel resoconto mensile (`Report`). B) tutti subito. | A | 0,60 |
| ABT-Q4 | Se arrivi all'80%? A) Carlo ti propone di sentire il commercialista e prepara il pacchetto, ma lo invii tu. B) Carlo lo invia al commercialista, con la tua approvazione, dentro un mandato. | A | 0,70 |

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — creata la bozza (delta ECO su ECO-D9 e `TaxBook`), con la pubblicazione mista e la perdita massima nel mandato MAN.
- 2026-11-03 — rev. 1 — correzioni del critico fresco G13 (ABT-01, ABT-02, ABT-Q2, Money, rivalutazione giornaliera, OPX-D9, RPT, frazionamento, enum, IOwnerClock, ABT-D3)
- 2026-11-03 — rev. 1.1 — LOW del ricontrollo G13 sul delta, applicati dal coordinatore.
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
