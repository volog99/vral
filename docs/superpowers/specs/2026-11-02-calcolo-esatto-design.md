# CALCOLO — calcoli esatti eseguiti da codice, mai dal modello

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud CALCOLO-SPEC1) |

Nessun codice nuovo. Questa spec dà a Carlo una **calcolatrice esatta in codice**, `IExactCalculator` (L4): date,
durate, pause, scadenze, paga, importi e conversioni si calcolano con tipi esatti (`decimal`, date con il nome IANA del
fuso) e ogni risultato porta la **traccia del calcolo** (ingressi, fonte di ogni ingresso, passi, regola di
arrotondamento, versione del motore e del database dei fusi). Il modello sceglie l'operazione e spiega il risultato;
**non scrive mai un numero calcolato** che non venga da CAL. Riga #58 del rapporto
`docs/research/reports/Lacune di Carlo spec mancanti.md` (riga 117): «i modelli sbagliano l'aritmetica sul tempo».

Input: `docs/research/briefs/LACUNE-comune.md` e `LACUNE-confini.md`. Progetto, non prova di implementazione; ciò che
non ho verificato è scritto «da verificare».

## Rapporti con codice e spec esistenti

**Confini** (`docs/research/briefs/LACUNE-confini.md`, vincolanti). CAL è proprietaria di **L4** («Aritmetica esatta
(date, durate, importi, conversioni) | CAL `IExactCalculator` (codice, mai il modello)»), con la firma minima
«`CalcResult Evaluate(string operation, IReadOnlyDictionary<string,string> inputs)`; `IReadOnlyList<string> Operations`»
e il record «`CalcResult(Ok, Value, Unit, Trace, Error?)`». Qui CAL **aggiunge** membri tipizzati; la firma minima resta.

| Pezzo | Proprietario (riga) | Cosa fa CAL |
|---|---|---|
| Regole di guida e riposo 561/2006 | CUR D2-D3 (L2) | Nessuna regola: CUR «Ore di guida deterministiche, senza modello» (CUR D2) chiama CAL per durate e somme. «CAL non possiede regole di dominio» (L4). |
| Valori legali (soglie, importi, giorni) | DOM `IDomainCorpus` (L3) | CAL riceve i valori come ingressi con la loro fonte; non ne scrive mai uno nel codice. «Voce scaduta o mancante ⇒ «da verificare»» (L3). |
| Scadenze (archivio) | RIC `DeadlineRegister` (L5) | CAL calcola la data; RIC la conserva. «Le scadenze estere seguono la regola dello Stato emittente (L3) calcolata da CAL (L4)» (L5). |
| Fuso dell'owner | RIC `IOwnerClock` (C13) | CAL non legge l'orologio: riceve il fuso da `IOwnerClock` («Scadenze legali e di documenti: Europe/Rome», C13). |
| Fedeltà dei numeri nella voce | MEN MC-07 (`origin/task/MENTE-SPEC1`) | MC-07 controlla «numeri identici» tra pacchetto e voce; CAL li produce. «MEN MC-07 controlla solo che i numeri passino identici» (L4). |
| Paga, multe, pedaggi | PAG, MUL, PED (L4) | Chiamano CAL con i valori di L3. |
| Viaggio, Stato corrente | FRO `ITripContext` (L31) | Lo Stato corrente dà la giurisdizione; CAL non lo legge, lo riceve. |
| Memoria delle tracce | P11 (L23) | Nessun deposito nuovo: la traccia va nel registro azioni (REG, C1) e in OBS (L22). |
| Messaggi all'owner | PRE (L24) | CAL non manda messaggi e non chiede un Kind. |

**Codice esistente** (localizzato con `scripts/ref.ps1`, base 753e8434):
- `BudgetService` — `src/Ryzhuk.Assistant.Core/Budget/BudgetService.cs:14-565`: importi in `decimal`, giorno da
  `TimeZoneInfo.ConvertTime(at, _time.LocalTimeZone)` (`:228`), cioè il fuso del PC, non `IOwnerClock`.
- `NewBudgetEntry` — `src/Ryzhuk.Assistant.Core/Budget/BudgetModels.cs:114-116`: `decimal AmountEur` (euro decimali).
- `AutonomyHistoryService` — `src/Ryzhuk.Assistant.Core/Autonomy/AutonomyHistoryService.cs:22-333`; a `:141`
  `Math.Round(eur, 2, MidpointRounding.AwayFromZero)` per la sola visualizzazione.
- `ExecutionService` — `src/Ryzhuk.Assistant.Core/Executors/ExecutionService.cs:1041` e `ExecutionService.Deferred.cs:129`:
  costo arrotondato a 6 decimali, `AwayFromZero`.
- `MorningSummaryService` — `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs:66-344`, `:159` usa
  `_time.LocalTimeZone` (RIC RI-9 lo porta a `IOwnerClock`).
- `AuditLedger` — `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894`: dove finisce la traccia in fase 1.
- `CompletionVerifier` — `src/Ryzhuk.Assistant.Core/Evals/CompletionVerifier.cs:11-95`: i casi eval di CAL lo usano.
- `EgressSanitizer` — `src/Ryzhuk.Assistant.Core/Security/Egress/EgressSanitizer.cs:11-559`: resta l'ultimo filtro in uscita (L20).

`IExactCalculator`, `IOwnerClock`, `DrivingRulesEngine` e `AnswerPacket`: `ref.ps1` risponde «no symbol matches»;
**non esistono** nel codice. Oggi gli arrotondamenti sono sparsi (2 e 6 decimali, tre punti): CAL li unifica in fase 2.

## 1. Decisioni

| Id | Decisione | Perché |
|---|---|---|
| CAL-D1 | **Il codice calcola, il modello no.** Ogni numero o data derivata da altri numeri esce da `IExactCalculator`. Il modello sceglie l'operazione, riempie gli ingressi e spiega. | Test of Time (2024), GSM-Symbolic (2024); CUR D2 fa già così per la guida. |
| CAL-D2 | **Ogni risultato ha una traccia** (`CalcTrace`) riproducibile: stessi ingressi e stessa versione ⇒ stesso risultato, byte per byte. | AI Act art. 15 come buona pratica; l'owner deve poter chiedere «come l'hai calcolato». |
| CAL-D3 | **Date con fuso nominato.** Un istante è `ZonedInstant` (istante UTC + nome IANA); una data legale è `DateOnly` + fuso; mai offset nudi, mai `DateTime.Now`, mai `LocalTimeZone` del PC. Versione tzdb nella traccia. | RFC 9557 (2024); IANA tzdb 2026f; C13. |
| CAL-D4 | **Soldi in `decimal` con valuta**, mai `double`. Arrotondamento solo dove la regola lo chiede, con modo esplicito (`RoundingMode`), alla fine, non a ogni passo. Default di visualizzazione: al centesimo, metà lontano da zero (come `AutonomyHistoryService.cs:141`); il default di calcolo è CAL-Q1. | `0.1 + 0.2` in `double` non è `0.3`; il codice usa già `decimal`. |
| CAL-D5 | **Operazioni chiuse e tipizzate**, niente valutatore di espressioni libere in fase 1 (niente `DataTable.Compute`, niente script). | Un'espressione scritta dal modello è testo non fidato (RECURRING-FINDINGS, «derived-text taint»). |
| CAL-D6 | **Nessuna regola di dominio in CAL** (L4). Festivi, giorni di termine, soglie e aliquote arrivano come ingressi da DOM (L3), con fonte e validità. | Evita la classe dell'errore 28/56 (rapporto, «Conclusione»). |
| CAL-D7 | **Errore esplicito, mai stima.** Ingresso ambiguo, fuori range o mancante ⇒ `Ok = false` con codice; il modello dice «non ho il calcolo» e non inventa. | Fail-closed (AGENTS.md). |

## 2. Requisiti

| Id | Requisito |
|---|---|
| CAL-01 | `IExactCalculator.Evaluate` (firma L4) accetta il nome di un'operazione registrata e ingressi testuali; li analizza con grammatica stretta e cultura invariante, poi chiama l'operazione tipizzata. Operazione ignota ⇒ `UnknownOperation`. |
| CAL-02 | Operazioni tipizzate di fase 1: somma e differenza di importi; prodotto importo × quantità decimale (ore × paga oraria, km × tariffa); percentuale; arrotondamento; conversione di valuta con tasso dato; differenza tra istanti (tempo trascorso reale); differenza tra date (giorni di calendario); somma di giorni o mesi a una data; prossimo giorno lavorativo dato un calendario; somma di durate. |
| CAL-03 | Ogni risultato porta `CalcTrace`: operazione, ingressi (nome, valore canonico, unità, fonte), passi, regola di arrotondamento, risultato, `EngineVersion`, `TzdbVersion`, `Access` (C19), `TraceId` (HMAC-SHA-256 del contenuto canonico con una chiave del caveau: un hash nudo di un importo basso si indovina per forza bruta). |
| CAL-04 | Importi: `Money(decimal Amount, string Currency)` ISO 4217; somma di valute diverse ⇒ `CurrencyMismatch`. Overflow di `decimal` ⇒ `Overflow`, mai eccezione verso l'alto. |
| CAL-05 | Arrotondamento con `RoundingMode` esplicito (`HalfAwayFromZero`, `HalfToEven`, `TowardZero` = tronca verso lo zero, `AwayFromZero` = sale in modulo, anche per importi negativi) e numero di decimali; l'operazione registra l'importo prima e dopo. |
| CAL-06 | Istanti: `ZonedInstant` con `TimeZoneId` IANA; ora locale inesistente (salto di marzo) ⇒ `NonexistentLocalTime`; ora ambigua (ottobre) senza scelta `Earlier`/`Later` ⇒ `AmbiguousLocalTime`. |
| CAL-07 | Durate: si distinguono **tempo trascorso** (istanti UTC; 23 h il giorno del salto di marzo) e **giorni di calendario** (date locali). L'operazione dice quale usa. |
| CAL-08 | Date: somma di mesi con regola di fine mese esplicita (`Clamp`: 31 gennaio + 1 mese = 29 febbraio 2028); anni bisestili gregoriani; range ammesso 1900-01-01..2200-12-31. |
| CAL-09 | Termini: `AddDays` con `DayCountRule` (es. «esclude il giorno iniziale») e `NextBusinessDay` con un calendario festivi ricevuto da DOM; la regola giuridica è un ingresso di DOM, non un default di CAL. Un calendario con 7 giorni di riposo settimanale ⇒ `BadInput`; la ricerca si ferma dopo 366 giorni. |
| CAL-10 | Conversione di valuta: il tasso è un ingresso con fonte e data (`ExchangeRate`); CAL non scarica tassi. |
| CAL-11 | La versione del database dei fusi in uso è nella traccia; un cambio di versione invalida le cache dei risultati con fuso. |
| CAL-12 | Il modello riceve CAL come strumento (`calc`) con l'elenco `Operations`; il risultato torna al modello come dato con `TraceId`. |
| CAL-13 | Ogni numero o data calcolata in una risposta all'owner è legato a un `TraceId`; vedi §5 (`ComputedNumberGuard`). |
| CAL-14 | L'owner chiede «come l'hai calcolato?» e Carlo mostra la traccia in italiano semplice (ingressi, fonte, passi, arrotondamento). |
| CAL-15 | Ogni chiamata finisce nell'`AuditLedger` con soli metadati (operazione, `TraceId`, esito, durata); gli importi del caveau non vanno nel registro in chiaro (C11). |
| CAL-16 | CAL è puro: nessun I/O, nessun orologio, nessuna rete; il tempo «adesso» arriva come ingresso da `IOwnerClock`. |

## 3. Pezzi

Namespace previsto `Ryzhuk.Assistant.Core.Calculation`. Firma minima di L4 invariata; i membri tipizzati sono aggiunte.

```csharp
public interface IExactCalculator                      // L4: firma minima + aggiunte tipizzate
{
    CalcResult Evaluate(string operation, IReadOnlyDictionary<string, string> inputs); // L4
    IReadOnlyList<string> Operations { get; }                                             // L4
    // aggiunte (CAL-02)
    CalcResult<Money> Sum(IReadOnlyList<CalcInput<Money>> items);
    CalcResult<Money> Multiply(CalcInput<Money> unit, CalcInput<decimal> quantity, RoundingRule? rounding);
    CalcResult<Money> Percent(CalcInput<Money> baseAmount, CalcInput<decimal> percent, RoundingRule rounding);
    CalcResult<Money> Round(CalcInput<Money> amount, RoundingRule rounding);
    CalcResult<Money> Convert(CalcInput<Money> amount, CalcInput<ExchangeRate> rate, RoundingRule rounding);
    CalcResult<TimeSpan> Elapsed(CalcInput<ZonedInstant> from, CalcInput<ZonedInstant> to);
    CalcResult<int> CalendarDaysBetween(CalcInput<ZonedDate> from, CalcInput<ZonedDate> to);
    CalcResult<ZonedDate> AddDays(CalcInput<ZonedDate> start, int days, DayCountRule rule);
    CalcResult<ZonedDate> AddMonths(CalcInput<ZonedDate> start, int months, MonthEndRule rule);
    CalcResult<ZonedDate> NextBusinessDay(CalcInput<ZonedDate> date, CalcInput<BusinessCalendar> calendar);
    CalcResult<TimeSpan> SumDurations(IReadOnlyList<CalcInput<TimeSpan>> items);
    CalcResult<ZonedInstant> ToInstant(LocalDateTime local, string timeZoneId, AmbiguityChoice? choice);
}

public sealed record CalcResult(bool Ok, string Value, string Unit, CalcTrace Trace, CalcError? Error); // L4
public sealed record CalcResult<T>(bool Ok, T? Value, string Unit, CalcTrace Trace, CalcError? Error);
public sealed record CalcInput<T>(string Name, T Value, InputSource Source);
public sealed record InputSource(SourceKind Kind, string Ref, DateOnly? VerifiedOn); // Domain: key|jurisdiction|yyyy-MM-dd
public enum SourceKind { Model, Owner, Domain, Document, Sensor, PriorCalc } // Model = non fidato (default, CAL-S8)

public readonly record struct Money(decimal Amount, string Currency);   // ISO 4217
public sealed record ExchangeRate(string From, string To, decimal Rate, DateOnly On);
public sealed record RoundingRule(int Decimals, RoundingMode Mode);
public enum RoundingMode { HalfAwayFromZero, HalfToEven, TowardZero, AwayFromZero } // C#: MidpointRounding.ToZero / Math.Ceiling sul modulo

public readonly record struct ZonedInstant(DateTimeOffset Utc, string TimeZoneId); // RFC 9557: offset + [Zona]
public readonly record struct ZonedDate(DateOnly Date, string TimeZoneId);
public readonly record struct LocalDateTime(DateOnly Date, TimeOnly Time);
public enum AmbiguityChoice { Earlier, Later }
public enum DayCountRule { IncludeStart, ExcludeStart }
public enum MonthEndRule { Clamp, Reject }
public sealed record BusinessCalendar(string Jurisdiction, IReadOnlySet<DateOnly> Holidays,
    IReadOnlySet<DayOfWeek> WeeklyRestDays, string SourceRef);          // costruito da DOM (L3), mai in CAL

public sealed record CalcTrace(string TraceId, string Operation, IReadOnlyList<TraceInput> Inputs,
    IReadOnlyList<string> Steps, RoundingRule? Rounding, string Result, string EngineVersion, string TzdbVersion,
    string Access);                                     // C19: il livello più alto fra gli ingressi; ignoto ⇒ caveau
public sealed record TraceInput(string Name, string CanonicalValue, string Unit, InputSource Source);
public sealed record CalcError(CalcErrorCode Code, string Detail);
public enum CalcErrorCode { UnknownOperation, BadInput, OutOfRange, Overflow, CurrencyMismatch,
    NonexistentLocalTime, AmbiguousLocalTime, UnknownTimeZone, MissingDomainValue }

public interface IComputedNumberGuard                   // §5; lavora sul pacchetto di MEN MC-07
{
    GuardVerdict Check(string outgoingText, IReadOnlyList<CalcTrace> traces, IReadOnlyList<string> quotedSources);
}
public sealed record GuardVerdict(bool Pass, IReadOnlyList<string> UnboundNumbers);
```

`ExactCalculator` (implementazione) usa solo la BCL di .NET 10 (`decimal`, `DateOnly`, `TimeZoneInfo` con ID IANA).
`CalcTraceRenderer` scrive la traccia in italiano (CAL-14). `CalcToolAdapter` espone `calc` al modello (CAL-12).

## 4. Flusso

1. L'owner chiede, per esempio: «quanto mi spetta di diaria per 3 giorni e mezzo?».
2. La spec di dominio (PAG) prende da DOM la voce `diaria` per giurisdizione e data (L3); se `Status` è `Missing` o
   `Expired` si ferma a «da verificare» e CAL non viene chiamata.
3. Il modello, o la spec di dominio direttamente, chiama `Multiply(unit: diaria [Domain], quantity: 3.5 [Owner])`.
4. CAL analizza, calcola in `decimal`, arrotonda solo alla fine con la regola ricevuta, costruisce `CalcTrace`.
5. Il risultato torna con `TraceId`; MEN mette il numero nel pacchetto come «numero da dire per forza» (MC-07).
6. `ComputedNumberGuard` controlla il testo della voce (§5); MC-07 controlla che il numero sia identico.
7. La risposta esce con una riga breve «calcolato: 3,5 × 46,48 € = 162,68 €» (cifre di esempio, non valori legali);
   il dettaglio su richiesta (CAL-14).
8. Metadati nell'`AuditLedger` (CAL-15); traccia nel registro azioni (REG, C1) e uno span OBS (L22) solo se `Access`
   non è caveau; una traccia del caveau resta nel caveau e REG/OBS ricevono `TraceId`, operazione ed esito (CAL-S6).

Il tempo «adesso» entra al passo 3 da `IOwnerClock` (C13), mai letto da CAL (CAL-16).

## 5. Difese

| Id | Difesa |
|---|---|
| CAL-S1 | **Il modello non scrive mai un numero calcolato senza CAL.** `ComputedNumberGuard` normalizza il testo in uscita (NFKC, via i caratteri `Cf` come `U+200B`), poi estrae numeri, importi, date e durate (formati italiani e invarianti); cifre non ASCII e numeri scritti in lettere («centosessanta euro») contano come non legati. Ogni valore, **con la sua unità**, deve essere uguale a (a) il `Result` di una `CalcTrace` valida del turno (CAL-S8), o (b) un valore citato alla lettera da una fonte del turno (messaggio dell'owner; voce DOM già accettata da DOM-D7 `ILegalValueGuard`); un documento non fidato non può sostenere un importo o una scadenza. Un valore che non lega ⇒ il pacchetto è rifiutato, un nuovo tentativo con l'istruzione di chiamare `calc`; al secondo fallimento esce il testo senza il numero, con «non ho il calcolo di questo valore». Il caso entra nelle statistiche di MC-07. |
| CAL-S2 | Il guard gira in un punto solo, sull'uscita verso l'owner (USC, L20), subito dopo la guardia DOM (prima DOM-D7, poi CAL-S1), così copre chat, missione, riepilogo, messaggi PRE (L24), promemoria RIC, Telegram e notifiche; un test per ogni chiamante reale (RECURRING-FINDINGS, «Enforcement wired to one call path only»). |
| CAL-S3 | Gli ingressi testuali sono non fidati: grammatica stretta, controllo per code point (niente `U+202E`, `U+200B`, `U+FEFF`, cifre non ASCII), lunghezza massima 64 caratteri per valore, massimo 200 voci per somma; «1.234» senza separatore decimale dichiarato ⇒ `BadInput` (ambiguo tra mille e uno virgola due). |
| CAL-S4 | Nessuna valutazione di codice (CAL-D5): niente espressioni, niente reflection sul nome dell'operazione, solo un dizionario chiuso. |
| CAL-S5 | Fonte obbligatoria: un ingresso `Domain` senza `VerifiedOn` ⇒ `MissingDomainValue`; mai un valore legale di riserva nel codice (L3). Scadenza e validità le controlla l'adattatore fuori da CAL (CAL-S8), perché CAL è puro. |
| CAL-S6 | La traccia di un importo del caveau (paga, salute) resta nel compartimento del caveau; nel registro, in REG e in OBS solo `TraceId`, operazione e codice d'errore, mai `CalcError.Detail` (C11). Un risultato con `Access` ≥ `confidential` non torna a un modello cloud né su Telegram (C19). |
| CAL-S7 | Un'azione con soldi (MAN, L8) porta il `TraceId` e l'importo approvati. Prima di eseguire, MAN **rilegge gli ingressi dalle loro fonti** (CAL-S8) e ricalcola; ogni differenza di ingressi o risultato ⇒ azione negata e nuova approvazione legata al nuovo `TraceId`. |
| CAL-S8 | **Provenienza decisa dal codice, mai dal chiamante.** `CalcToolAdapter` marca ogni ingresso del modello `Model` (non fidato). Lo promuove solo se: `Owner` ⇒ valore e unità compaiono nel messaggio dell'owner del turno; `Domain` ⇒ `Ref` = `key|jurisdiction|yyyy-MM-dd`; l'adattatore rilegge con `IDomainCorpus.Get(key, jurisdiction, on)` e promuove solo se `Status` = `Found` e `Value` è uguale al valore canonico dell'ingresso; `PriorCalc` ⇒ la traccia citata sta nel registro dell'adattatore, è uguale al `Result` e non ha ingressi `Model` a nessuna profondità. `Access` viene dalla fonte, mai dal chiamante. Una traccia con ingressi `Model` non lega un numero nel guard (CAL-S1) e non entra in un'azione (CAL-S7). `Name` e `Ref` si mostrano come testo non fidato (CAL-14). |

## 6. Errori

| Caso | Comportamento |
|---|---|
| Operazione ignota o ingresso malformato | `Ok = false`, `UnknownOperation`/`BadInput`; il modello lo dice, nessuna stima. |
| Overflow di `decimal`, data fuori range | `Overflow`/`OutOfRange`; nessuna eccezione verso l'alto (mai 500). |
| Valute diverse senza tasso | `CurrencyMismatch`; Carlo chiede il tasso o la fonte. |
| Ora inesistente o ambigua | `NonexistentLocalTime` / `AmbiguousLocalTime`; Carlo chiede «prima o dopo il cambio d'ora?». |
| Fuso sconosciuto | `UnknownTimeZone`; mai ripiego silenzioso su UTC o sul fuso del PC. |
| Voce DOM mancante o scaduta | `MissingDomainValue`; risposta «da verificare» (L3). |
| Guard che rifiuta due volte | Testo senza il numero e nota; caso nelle statistiche MC-07. |
| Scrittura nell'`AuditLedger` fallita | Il risultato non viene usato per azioni (MAN); per la sola risposta esce con la nota «calcolo non registrato». |

## 7. Test

Cartella `tests/Ryzhuk.Assistant.Tests/Calculation/`. Nessun test lento: CAL è puro.

| Test | Prova |
|---|---|
| `ExactCalculatorDateTests.AddDays_LeapYear_2028_Feb28_Plus1_Is_Feb29` | **Anno bisestile**: 28-02-2028 + 1 = 29-02-2028; 28-02-2027 + 1 = 01-03-2027. |
| `ExactCalculatorDateTests.AddMonths_Jan31_Plus1_Clamp_Is_Feb29_2028` | Fine mese `Clamp` nel bisestile; `Reject` dà `OutOfRange`. |
| `ExactCalculatorDateTests.CalendarDays_Across_Feb29_Counts_366_Days_In_2028` | 01-01-2028 → 01-01-2029 = 366 giorni. |
| `ExactCalculatorTimeZoneTests.Elapsed_SpringForward_Rome_2027_03_28_Is_23_Hours` | **Cambio d'ora**: da 27-03-2027 12:00 a 28-03-2027 12:00 `Europe/Rome` = 23 h reali, 1 giorno di calendario. |
| `ExactCalculatorTimeZoneTests.ToInstant_0230_On_2027_03_28_Rome_Is_Nonexistent` | Ora inesistente ⇒ `NonexistentLocalTime`. |
| `ExactCalculatorTimeZoneTests.ToInstant_0230_On_2027_10_31_Rome_Ambiguous_Requires_Choice` | Ora doppia: senza scelta errore; `Earlier` = +02:00, `Later` = +01:00. |
| `ExactCalculatorTimeZoneTests.Trace_Records_TzdbVersion` | La traccia contiene la versione tzdb. |
| `ExactCalculatorMoneyTests.Round_0_125_Eur_HalfAwayFromZero_Is_0_13_HalfToEven_Is_0_12` | **Arrotondamento in euro**: i due modi danno risultati diversi e la traccia registra quale. |
| `ExactCalculatorMoneyTests.Sum_Ten_Times_0_10_Eur_Is_Exactly_1_00` | `decimal` esatto (in `double` non lo è). |
| `ExactCalculatorMoneyTests.Sum_Rounds_Once_At_End_Not_Per_Item` | `HalfAwayFromZero`: 3 × 0,005 € con arrotondamento finale = 0,02 €; per voce sarebbe 0,03 €. |
| `ExactCalculatorMoneyTests.Sum_Mixed_Currencies_Is_CurrencyMismatch` | Valute diverse senza tasso. |
| `ExactCalculatorMoneyTests.Overflow_Returns_Error_Not_Exception` | `decimal.MaxValue` + 1. |
| `ExactCalculatorInputTests.Parse_Rejects_Ambiguous_1_234_Bidi_And_ZeroWidth` | CAL-S3, compresi `U+202E`, `U+200B`, `U+FEFF`, `U+D800` isolato. |
| `ExactCalculatorInputTests.Domain_Input_Without_VerifiedOn_Is_MissingDomainValue` | CAL-S5. |
| `ExactCalculatorTraceTests.Same_Inputs_Same_TraceId` | Riproducibilità (CAL-D2). |
| `ComputedNumberGuardTests.Unbound_Number_Fails_And_Quoted_Number_Passes` | CAL-S1: un numero inventato fallisce, uno citato dal messaggio dell'owner passa. |
| `ComputedNumberGuardTests.Fullwidth_Digits_Words_And_ZeroWidth_Are_Unbound` | CAL-S1: `１６２`, «centosessantadue», `16​2` non passano. |
| `ComputedNumberGuardTests.Owner_162_Km_Does_Not_Bind_162_Eur` | Legame per unità; un documento non sostiene un importo. |
| `ComputedNumberGuardTests.Second_Failure_Drops_Number_With_Note` | Ripiego di CAL-S1. |
| `ComputedNumberGuardWiringTests.Every_Owner_Egress_Path_Runs_Guard` | CAL-S2: chat, missione, riepilogo, PRE, RIC, Telegram, `CodingTaskNotifier`, `ExperimentNotifier`, `TrayNotifications`. |
| `CalcToolAdapterTests.Model_Claiming_Domain_With_Fake_Value_Stays_Model` | CAL-S8 HIGH: «diaria = 80» marcato `Domain` ma diverso dalla voce DOM ⇒ `Model`, non lega. |
| `CalcToolAdapterTests.Owner_Value_Not_In_Owner_Text_Stays_Model` | CAL-S8, anche «80 km» per «80 EUR». |
| `CalcToolAdapterTests.PriorCalc_Of_Model_Trace_Stays_Model` | CAL-S8: niente riciclo in due chiamate. |
| `CalcToolAdapterTests.Expired_Domain_Entry_Is_MissingDomainValue` | CAL-S5 fuori da CAL. |
| `MandateRecheckTests.Changed_Source_Input_Denies_And_Requires_New_Approval` | CAL-S7, caso negativo. |
| `ExactCalculatorDateTests.NextBusinessDay_All_Rest_Days_Is_BadInput` | CAL-09, nessun ciclo infinito. |
| `ExactCalculatorInputTests.Value_Over_64_Chars_And_Sum_Over_200_Items_Rejected` | Tetti di CAL-S3. |
| `CalcAuditTests.Audit_Reg_Obs_Have_No_Vault_Amounts_Or_Detail` | CAL-15, CAL-S6: niente importi né `Detail`; `TraceId` è un HMAC. |
| `CalcAccessTests.Vault_Result_Never_Reaches_Cloud_Model_Or_Telegram` | CAL-S6, C19. |

Eval (`evals/cases/`): categoria nuova `calc` da proporre (§10), con casi che un modello sbaglierebbe (cambio d'ora,
29 febbraio, somma di 20 voci con centesimi), verificati da `CompletionVerifier`.

## 8. Rischi noti

| Rischio | Mitigazione |
|---|---|
| Il guard scambia per «calcolati» numeri innocui (ore dette dall'owner, numeri di telefono, targhe) | Classe (b) di CAL-S1 per i valori citati; misura dei falsi positivi in fase 1 prima di rendere il rifiuto bloccante su tutti i percorsi. |
| Il modello sceglie l'operazione sbagliata (somma invece di differenza) | La traccia mostra operazione e ingressi; per le azioni con soldi la spec di dominio chiama CAL direttamente, non il modello. |
| Database dei fusi del sistema operativo vecchio o diverso tra PC e telefono | Versione tzdb nella traccia (CAL-11); confronto in §10. |
| Regola di arrotondamento legale diversa da quella scelta | La regola è un ingresso di DOM per ogni dominio (CAL-D6); il default vale solo per la visualizzazione. |
| CAL diventa il posto dove si infilano regole di dominio | Revisione: nessuna costante legale in `Calculation/` (test architetturale in fase 2). |

## 9. Fasi

- **Fase 1 (dichiarata)**: `ExactCalculator` con le operazioni di CAL-02, `CalcTrace`, `CalcToolAdapter`, guard in
  modalità **misura** sui numeri generici e **bloccante** per ogni `Money` (tutte le valute), date di scadenza e
  durate di guida e riposo (L2); provenienza CAL-S8 dal primo giorno; test di §7.
  È la soluzione semplice: operazioni chiuse, nessun valutatore di espressioni.
- **Fase 2**: guard bloccante su tutti i numeri; unificazione degli arrotondamenti esistenti (`BudgetService`,
  `AutonomyHistoryService`, `ExecutionService`) su `RoundingRule`; test architetturale «nessuna costante legale in
  CAL»; eventuale linguaggio di espressioni chiuso e verificato (CAL-Q3).
- **Fase 3**: verifica incrociata con un secondo motore indipendente (es. NodaTime) sui casi di eval.

## 10. Da verificare prima del piano

1. `TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome")` su Windows con .NET 10 (ICU) e quale versione tzdb espone; come
   leggerla per la traccia. Da verificare.
2. Regola giuridica di computo dei termini in Italia (giorno iniziale escluso, scadenza festiva spostata al giorno
   seguente): è una voce DOM (L3), non di CAL; norma esatta e eccezioni da verificare dal run DOM.
3. Regole legali di arrotondamento in euro (conversioni, imposte, buste paga): da verificare per dominio e da scrivere in
   DOM, non qui.
4. Se l'AI Act art. 15 si applica a Carlo (non è dichiarato ad alto rischio): da verificare; qui è buona pratica.
5. Proposta per MEN (sorella, non madre): un campo `TraceId` sulle affermazioni numeriche del pacchetto MC-07, così il
   guard e MC-07 condividono il legame. Da concordare con MEN; CAL non lo ridefinisce.
6. Chi possiede i tassi di cambio (BCE o estratto conto): non è un valore legale; proposta di riga nuova nei confini
   (coordinatore) o voce DOM. Dipende da CAL-Q4.
7. Categoria eval `calc` in `evals/cases/` (AGENTS.md, «Evals»): da aggiungere con il piano.
8. `MorningSummaryService.cs:159` e `BudgetService.cs:228` usano il fuso del PC: passano a `IOwnerClock` con RIC RI-9;
   CAL non li tocca in fase 1.
9. RFC-008/009/020 non lette (fuori dal repo).
10. L'uscita unica USC (L20) non esiste ancora: oggi `EgressSanitizer` è usato solo dalla chat; il guard bloccante di
    CAL-S2 dipende da USC.
11. IANA tzdb 2026f e la sua data (27-10-2026): da verificare; la traccia registra la versione caricata (CAL-11).

### Fonti

| Fonte (anno) | Cosa dice | Decisione legata |
|---|---|---|
| *Test of Time: A Benchmark for Evaluating LLMs on Temporal Reasoning*, Fatemi e altri, arXiv 2406.09170 (2024) | Benchmark sintetico sul ragionamento temporale; i modelli sbagliano l'aritmetica sul tempo (durate, fusi, date). Citata dal rapporto alla riga #58. | CAL-D1 |
| *GSM-Symbolic: Understanding the Limitations of Mathematical Reasoning in Large Language Models*, Mirzadeh e altri, arXiv 2410.05229 (2024) | Il risultato cambia se cambiano solo i numeri o se si aggiunge una frase irrilevante. | CAL-D1, CAL-D5 |
| RFC 9557 *Date and Time on the Internet: Timestamps with Additional Information*, IETF (aprile 2024) | L'offset da solo non basta: si aggiunge il nome IANA del fuso, es. `[Europe/Rome]`. | CAL-D3 |
| IANA Time Zone Database, release 2026f (da verificare, §10.11) | Le regole dei fusi cambiano più volte l'anno; la versione va registrata. | CAL-D3, CAL-11 |
| Reg. (UE) 2024/1689 (AI Act), art. 15 | Accuratezza dichiarata e robustezza per i sistemi ad alto rischio. Carlo non è ad alto rischio: buona pratica (§10.4). | CAL-D2 |

Sfondo (prima del 2024, non conta tra le tre): *PAL: Program-aided Language Models* (arXiv 2211.10435, 2022): il
modello scrive il programma, l'interprete calcola. CAL prende l'idea, ma con operazioni chiuse, non codice libero (CAL-D5).

## 11. Punti aperti per l'owner

Nessuna delle decisioni dell'owner OD1-OD13 (L28) è riaperta qui. Nessuna opzione è «chiede sempre» (C25).

| Id | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| CAL-Q1 | Arrotondamento di calcolo quando DOM non dà una regola | A: al centesimo, metà lontano da zero (0,125 € → 0,13 €), come si fa a mano e come già fa il pannello | B: al centesimo, metà al pari (0,125 € → 0,12 €), detto «del banchiere», che sulle somme lunghe non spinge in su | A, p = 0,75 |
| CAL-Q2 | Quanta traccia vedo nelle risposte | A: sempre una riga breve sotto ogni numero calcolato («calcolato: 3,5 × 46,48 €»), il dettaglio su richiesta | B: nessuna riga, la traccia solo quando chiedo «come l'hai calcolato?» | A, p = 0,6 |
| CAL-Q3 | Calcoli liberi («somma questi scontrini e togli il 10%») | A: solo operazioni chiuse; il modello spezza la richiesta in più chiamate a `calc` | B: in fase 2 anche un piccolo linguaggio di espressioni chiuso (numeri, + − × ÷, percentuale, parentesi), analizzato dal codice e con traccia | A in fase 1, B in fase 2; p = 0,7 |
| CAL-Q4 | Tasso di cambio per le spese all'estero | A: il tasso di riferimento giornaliero della BCE, registrato come voce con fonte e data | B: il tasso effettivo dell'estratto conto o della ricevuta, inserito per ogni spesa | B quando c'è, altrimenti A con la nota «tasso BCE, stima»; p = 0,65 |

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|

## Storico

- 2026-11-02 — prima stesura (run cloud CALCOLO-SPEC1), riga #58 del rapporto LACUNE; base `task/LACUNE-BASE` 753e8434.
- 2026-11-02 — dopo le revisioni: provenienza CAL-S8 (HIGH), MAN rilegge le fonti, `TraceId` HMAC, `Access` C19, guard su
  NFKC e unità all'uscita unica L20, modi di arrotondamento definiti.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 2 (base 5d53443c): `Ref` di un ingresso `Domain` = `key|jurisdiction|
  yyyy-MM-dd` riletto con `IDomainCorpus.Get` (solo `Found` e valore uguale), classe (b) di CAL-S1 coordinata con DOM-D7
  (uscita USC: prima DOM, poi CAL), tzdb 2026f da verificare, fonti in `### Fonti`, S8 dopo S7.
