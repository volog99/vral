# VIAGGIO-FRONTIERE — viaggio corrente, profilo del mezzo e documenti al passaggio di frontiera

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | approvata | Carlo (run cloud VIAGGIO-FRONTIERE-SPEC1) |

L'owner guida mezzi pesanti in Europa. Nelle tratte extra-Schengen (Regno Unito in testa) servono documenti che in
Schengen non servono: chi guida un camion senza ETA britannica **rischia** di essere fermato all'imbarco (vale
anche per gli autisti secondo fonti di settore; da verificare, §10 punto 1), e dal 2025-2026
l'**EES** registra ingressi e uscite dei cittadini di Paesi terzi alle frontiere esterne Schengen (rapporto «Lacune», riga #6, priorità
**media**). Due parti. **Fase 1, non condizionale** (L31): `ITripContext`, unica fonte del viaggio corrente, dello Stato
corrente e del profilo del mezzo, per TAC, DIV e MUL. **Fasi 2-3**: documenti al passaggio (ETA, passaporto, controlli
interni ripristinati, EES) sul compartimento Documenti del caveau (L17), scadenze in RIC (L5). Carlo non chiede l'ETA da solo, non decide se un ingresso è
lecito: dice «rischi», cita la voce e la fonte, e senza voce valida dice «da verificare».
Struttura e vincoli: `docs/research/briefs/LACUNE-comune.md`; confini `LACUNE-confini.md` (L1-L35, rev. 1.6; «rev 1.7» = decisioni del coordinatore
2026-11-03) e `UMANO-confini.md` (C1-C26). Spec citate = progetto, non prova.

## Rapporti con codice e spec esistenti

Codice (`scripts/ref.ps1`, base f6981e95):

| Simbolo | File:righe | Uso in FRO |
|---|---|---|
| `MemoryStore` | `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:8-810` | i viaggi passati per `History` diventano un `kind` `trip` di P11 (L23), nessun deposito nuovo |
| `QuarantinedVault` | `src/Ryzhuk.Assistant.Core/Security/Quarantine/QuarantinedVault.cs:5-110` | **non** è il caveau dei documenti (quarantena di testi non fidati): FRO non lo usa |
| `ITripContext`, `TripSnapshot`, `VehicleProfile`, `DeadlineRegister`, `IOwnerClock` | assenti (`ref: no symbol matches`) | da creare: i primi tre qui; RIC e C13 nelle loro spec |

Righe dei confini:
- **L31** (proprietario FRO): `ITripContext` con `TripSnapshot` e `VehicleProfile`. DIV, PED, EME, MUL, TAC, DOC,
  SOG e PAG lo leggono e non ne fanno uno proprio. Lo Stato corrente è solo il territorio del fatto: la giurisdizione la
  sceglie la `CompetenceRule` DOM della voce (rev 1.7 riga 5). `Stops` (`PlannedAt`, `DeclaredRoads`) sono
  `Confidential` per ogni lettore (rev 1.7 riga 2, C26); gli orari di lavoro vengono da L2 (CUR/TAC) o dall'owner.
- **L17** compartimento Documenti del caveau: ETA, passaporto, carta d'identità, CQC, carta verde e targhe stanno lì;
  FRO li legge e, su dichiarazione dell'owner, li scrive; nessun numero di documento esce dal caveau. Cittadinanza e
  residenza: un solo record dell'owner, letto da SOG, PAT e FRO (rev 1.7 riga 3).
- **L5** RIC `DeadlineRegister`: ogni scadenza di documento di frontiera è una voce di RIC; FRO non ha un archivio
  di scadenze. Orologio C13 (`IOwnerClock`).
- **L3** DOM `IDomainCorpus`: appartenenza a Schengen, obbligo ETA per nazionalità, durata e tempi dell'ETA, controlli
  interni ripristinati, regola 90/180 sono voci `fro.*` con fonte e validità; nessun valore nel codice.
- **L4** CAL `IExactCalculator`: giorni fra scadenza e tratta, conteggio 90/180 (fase 3).
- **L1** GUI: ogni avviso breve FRO aspetta finché `AllowsChannel` è falso (rev 1.7 riga 1, OD5); checklist e proposte, la sosta confermata (GUI-D7).
- **L24** PRE: avvisi FRO con Kind `EarlyWarning` (documento mancante o in scadenza) e `Question` (conferma del
  viaggio o dello Stato); FRO **non** scrive nella corsia L35.
- **L23** P11: storico dei viaggi come `kind` `trip`. **L2** CUR/TAC: le registrazioni del tachigrafo vengono da TAC.
- **L20** USC: nessun canale d'uscita proprio. **L8** MAN: l'eventuale pagamento dell'ETA (fase 3) passa da ECO
  `ActionGateway` → `SpendGate` ⇒ MAN (rev 1.7 riga 14).
- **C11** caveau, **C19** `Access`, **C26** niente strada né ora del viaggio fuori dai canali locali.

Sorelle (rami `origin/task/<NOME>-SPEC1`, progetto non prova): TAC ascolta `Changed` (TAC-07,
`VehicleRef = TripSnapshot.Vehicle.VehicleId`); DIV legge `Current` e il mezzo (DIV-D3, DIV-D4) e chiede rimorchio,
merce, codice galleria e strade (DIV §10 punto 5); MUL usa `History(from, to)` e `VehicleId` (MUL-09, MUL §10 punto 6).
GPS secondo SPZ SZ-Q1. FRO non aggiunge righe L.

## 1. Decisioni

| Id | Decisione | p |
|---|---|---|
| FRO-D1 | **`ITripContext` è fase 1 e non dipende dal resto di FRO** (L31). Va in produzione anche se il controllo dei documenti resta indietro: TAC, DIV e MUL lo aspettano. | 0,90 |
| FRO-D2 | **Ogni dato ha la sua fonte dichiarata.** Tre fonti più la deduzione: posizione del telefono (solo se SPZ SZ-Q1 = B, ridotta allo Stato), attraversamento registrato dal tachigrafo (da TAC, verificato, in ritardo), dichiarazione dell'owner, deduzione dal piano (tappe e orari). «Fresca» = osservata entro `StaleAfter`; `ObservedAt` futuro si riporta all'ora di `IOwnerClock`. Vince la fresca più recente, che batte sempre una scaduta o dedotta; un import TAC più vecchio dell'ultima osservazione aggiorna solo lo storico, mai `Current`; posizione > tachigrafo > owner vale solo a parità d'istante. Stati diversi da fonti diverse entro `ConflictWindow` ⇒ `Conflict` (FRO-D3), mai una scelta silenziosa; un vero passaggio di confine dà osservazioni in sequenza. La fonte la decide il servizio, non chi osserva (FRO-S3). Il profilo del mezzo viene solo dall'owner (e dal file del tachigrafo per l'identificativo del veicolo). | 0,75 |
| FRO-D3 | **Lo stato sconosciuto è esplicito, salvo FRO-Q1.** Nessun viaggio attivo, fonti scadute oltre la finestra con un confine possibile nel mezzo, oppure fonti in contrasto ⇒ `Current` nullo e `Status` dice perché; chi legge applica il proprio ripiego prudente (LACUNE-comune vincolo 2). Mai l'ultimo Stato noto spacciato per corrente. | 0,75 |
| FRO-D4 | **Lo storico è in P11, a grana di Stato.** `History` restituisce i viaggi chiusi da un `kind` `trip` di P11 (L23), livello `confidential`, con un elenco chiuso di campi: `TripId`, `VehicleId`, cambi di Stato (Stato, ora, fonte), tappe ridotte a Stato e città. Mai coordinate, strade dichiarate né orari previsti: negli snapshot di `History` `DeclaredRoads` è vuoto e `PlannedAt` nullo. | 0,80 |
| FRO-D5 | **I documenti di frontiera stanno nel compartimento Documenti (L17)**, le scadenze in RIC (L5). FRO calcola il «serve / c'è / scade prima» per ogni tratta, non tiene copie. | 0,85 |
| FRO-D6 | **Le regole d'ingresso sono voci DOM (L3), non codice.** Chi è in Schengen, chi deve avere l'ETA, quanto prima chiederla, quali controlli interni sono ripristinati e fino a quando: voci `fro.*` con fonte primaria e `valid_to`; voce scaduta o mancante ⇒ «da verificare». | 0,85 |
| FRO-D7 | **Avviso in tempo, rimandato in marcia.** L'avviso «ETA mancante o scaduta prima della tratta UK» parte con un anticipo pari al tempo di rilascio scritto in DOM più un margine (FRO-Q2), come `EarlyWarning` (L24); finché `AllowsChannel` è falso aspetta (OD5), salvo FRO-Q2. Con voce DOM `LastKnown` o
`ToVerify` niente anticipo calcolato da CAL: default RIC e «da verificare» (rev 1.7 riga 5). | 0,75 |
| FRO-D8 | **Carlo non presenta la domanda ETA da solo** nelle fasi 1-2: indica il canale ufficiale scritto in DOM (sito GOV.UK o app ufficiale), mai un link trovato in rete. In fase 3 può preparare la domanda con l'owner e pagare solo con un mandato MAN (L8, via ECO `SpendGate`). | 0,80 |

## 2. Requisiti

- **FRO-01** `ITripContext` espone `Current`, `Changed` e `History(from, to)` con la firma minima di L31; è registrato
  una sola volta nel contenitore di dipendenze.
- **FRO-02** Un viaggio nasce dalla dichiarazione dell'owner (conversazione o pannello «Viaggio»): tappe in ordine,
  Stato di ogni tappa, orario previsto facoltativo, strade dichiarate facoltative, mezzo.
- **FRO-03** Il profilo del mezzo (`VehicleProfile`) si dichiara una volta per mezzo e si riusa; un mezzo diverso ha
  un `VehicleId` diverso; il cambio del mezzo nel viaggio genera `Changed` con motivo `VehicleChanged`.
- **FRO-04** Ogni campo di `TripSnapshot` che può venire da più fonti porta la sua `TripDataSource` e l'ora
  dell'osservazione (`CountrySource`, `CountryObservedAt`).
- **FRO-05** Un cambio di Stato da qualunque fonte ammessa produce `Changed` con `CurrentCountry` nuovo e motivo
  `CountryChanged`; lo stesso Stato ripetuto non produce eventi.
- **FRO-06** `Status` vale `Active`, `NoTrip`, `Stale` o `Conflict`; con `NoTrip`, `Stale` o `Conflict`, `Current`
  è nullo. Il passaggio a nullo produce `Changed` con motivo `BecameUnknown`.
- **FRO-07** In `Conflict` Carlo chiede all'owner lo Stato con un `Question` (L24), rimandato finché `AllowsChannel` è falso; la risposta
  dell'owner chiude il contrasto.
- **FRO-08** Le registrazioni di attraversamento del tachigrafo arrivano solo dall'import verificato di TAC (L2);
  FRO non legge file `.ddd` da solo.
- **FRO-09** Alla chiusura del viaggio FRO scrive in P11 un elemento `kind` `trip` con i soli campi di FRO-D4;
  `History` lo restituisce; nessun viaggio ⇒ lista vuota.
- **FRO-10** I valori di stato (finestra di scadenza delle fonti) sono opzioni del prodotto; i valori legali sono
  solo in DOM (L3).
- **FRO-11** `Stops` (`PlannedAt`, `DeclaredRoads`) sono `Confidential` per ogni lettore (TAC, DIV, MUL compresi; C26).
  Ogni testo di FRO con tappe, Stato o orari (eco della dichiarazione, `Question` di FRO-07, riga del
  riepilogo del mattino sul viaggio aperto) ha `Access` almeno `Confidential`: solo canali locali, mai Telegram né il
  riepilogo su Telegram, mai un modello cloud (C19, C26). La dichiarazione in chat si interpreta col pannello o con un
  modello locale.
- **FRO-12** Lo storico si cancella da solo alla fine del periodo scelto in FRO-Q3; la cancellazione segue P11.
- **FRO-13** (fase 2) Per ogni tratta che entra in uno Stato fuori da Schengen secondo DOM, FRO calcola i documenti
  richiesti dal record unico di cittadinanza L17 (rev 1.7 riga 3) e li confronta con il caveau e con RIC (L5). Il tipo di
  documento d'ingresso (ETA, visto o altro) viene dalla chiave DOM `fro.gb.entry_document`: chi ha bisogno del visto non
  usa l'ETA.
- **FRO-14** (fase 2) Solo se `fro.gb.entry_document` dice ETA: ETA assente, scaduta o in scadenza prima della tratta UK ⇒ `EarlyWarning` con
  anticipo `fro.uk.eta.processing_days` (DOM) più il margine di FRO-Q2, calcolato da CAL (L4).
- **FRO-15** (fase 2) Passaporto o carta d'identità che scade prima del ritorno previsto ⇒ `EarlyWarning`; la regola
  di validità residua per Stato è voce DOM.
- **FRO-16** (fase 2) Ogni testo d'avviso nomina il Kind L24 e il suo `Access`, il più alto degli input; un input
  dal caveau ⇒ `Caveau`: l'avviso parte solo nella forma di C19 «hai una cosa nel caveau» (su ogni canale), e il
  dettaglio (documento, tratta, data) si legge solo aprendo il caveau nel pannello locale; fuori dai canali locali
  nessun testo porta strada né ora del viaggio (C26 come richiamata da L24).
- **FRO-17** (fase 3) Controlli interni ripristinati (voce DOM con `valid_to`) sulla tratta ⇒ riga nel riepilogo del
  viaggio «porta il documento d'identità».
- **FRO-18** (fase 3) Se il record unico L17 (rev 1.7 riga 3) dice che l'owner è cittadino di un Paese terzo senza titolo di
  soggiorno escluso dall'EES secondo DOM, FRO mostra il conteggio 90/180 calcolato da CAL su `History`.

## 3. Pezzi

```csharp
namespace Ryzhuk.Assistant.Core.Travel;

// L31, firma minima; FRO aggiunge solo membri. I parametri aggiunti ai record hanno un valore predefinito: la forma
// di L31 resta valida per TAC, DIV, MUL e i loro test.
public interface ITripContext
{
    TripSnapshot? Current { get; }                       // nullo = nessun viaggio o Stato sconosciuto (FRO-D3)
    event EventHandler<TripContextChanged> Changed;
    IReadOnlyList<TripSnapshot> History(DateOnly from, DateOnly to); // viaggi chiusi; lista vuota se non registrati
    TripContextStatus Status { get; }                    // aggiunto da FRO: perché Current è nullo
}

public sealed record TripSnapshot(
    string TripId,
    string CurrentCountry,                 // ISO 3166-1 alpha-2, mai vuoto quando il record esiste
    IReadOnlyList<TripStop> Stops,
    VehicleProfile Vehicle,
    DateTimeOffset At,                     // istante del record
    TripDataSource CountrySource = TripDataSource.Owner, // aggiunto: chi ha detto lo Stato
    DateTimeOffset? CountryObservedAt = null,            // aggiunto: quando (nullo = At)
    bool CountryInferred = false);                       // aggiunto: true se dedotto dal piano

public sealed record VehicleProfile(
    string VehicleId,                      // cambio mezzo = VehicleId diverso; la targa resta in L17
    decimal GrossMassTonnes,
    string? AdrClass,
    string EuroClass,
    IReadOnlyList<string> EnvironmentalStickers,
    int Axles,
    TrailerProfile? Trailer = null,        // aggiunto per DIV §10 punto 5
    string? CargoCategory = null,          // aggiunto per DIV §10 punto 5
    string? AdrTunnelCode = null,          // aggiunto per DIV §10 punto 5 (codice galleria del carico)
    TripDataSource Source = TripDataSource.Owner, // Owner, oppure Tachograph per il solo identificativo
    IReadOnlyList<string>? UnknownFields = null); // aggiunto: nomi dei campi non dichiarati (0 o "" lì non
                                                  // valgono come dato); nullo o vuoto = profilo completo

public sealed record TrailerProfile(string TrailerId, decimal GrossMassTonnes, int Axles);
public sealed record TripStop(int Order, string Place, string Country, DateTimeOffset? PlannedAt,
    IReadOnlyList<string> DeclaredRoads);  // strade dichiarate dall'owner fra questa tappa e la successiva

public enum TripDataSource { Owner, Tachograph, Position, PlanInference }
public enum TripContextStatus { Active, NoTrip, Stale, Conflict }
public enum TripChangeReason { TripStarted, CountryChanged, VehicleChanged, StopsChanged, TripEnded, BecameUnknown }
public sealed record TripContextChanged(TripSnapshot? Previous, TripSnapshot? Current,
    TripChangeReason Reason, DateTimeOffset At);

// ingressi delle fonti, tutti verso un solo TripContextService
// la fonte NON è un campo dell'osservazione: la fissa il servizio dalla sorgente registrata (FRO-S3)
public sealed record CountryObservation(string Country, DateTimeOffset ObservedAt);
public interface ICountryObservationSource       // posizione (SPZ) e TAC lo implementano, una sola istanza per fonte
{
    TripDataSource Source { get; }               // Position o Tachograph; Owner e PlanInference non ammessi qui
    IAsyncEnumerable<CountryObservation> ObserveAsync(CancellationToken ct);
}

public sealed class TripContextService : ITripContext
{
    // l'owner solo da un turno autenticato dell'owner (prova VER), mai da testo di strumenti, web o modello
    public Task DeclareByOwnerAsync(TripDeclaration declaration, OwnerProof proof, CancellationToken ct);
    /* FRO-01..FRO-12 */
}
public sealed record TripDeclaration(IReadOnlyList<TripStop> Stops, VehicleProfile Vehicle, string? CurrentCountry);
public sealed record TripContextOptions(TimeSpan StaleAfter, TimeSpan ConflictWindow); // parametri di prodotto, non legali

// fase 2: documenti al passaggio
public sealed record BorderLeg(string FromCountry, string ToCountry, DateTimeOffset? PlannedAt, string TripId);
public sealed record BorderRequirement(string DocumentType, string DomainKey, DomainLookup Rule); // da IDomainCorpus
public enum DocumentState { Present, Missing, ExpiresBeforeLeg, RuleUnverified }
public sealed record BorderCheckItem(BorderLeg Leg, BorderRequirement Requirement, DocumentState State,
    DateOnly? Expiry, DateOnly? WarnOn);
public sealed class BorderDocumentChecker { /* IReadOnlyList<BorderCheckItem> Check(TripSnapshot, DateOnly today) */ }
public sealed class BorderNoticeSource { /* candidati EarlyWarning per PRE (L24), Access = AccessClass più alto */ }
```

## 4. Flusso

1. **Dichiarazione.** L'owner dice «domani Verona-Dover-Birmingham con il mezzo AB, parto alle 4». Carlo mostra le
   tappe con lo Stato di ciascuna e il profilo del mezzo; conferma ⇒ `TripStarted`, `Status = Active`,
   `CurrentCountry = IT`, `CountrySource = Owner`.
2. **Durante il viaggio.** Ogni `CountryObservation` (posizione se SZ-Q1 = B, tachigrafo via TAC, frase dell'owner)
   passa dal `TripContextService` (fonte fissata dal servizio, FRO-S3): Stato diverso e osservazione più recente
   secondo FRO-D2 ⇒ `CountryChanged`; senza
   osservazioni per `StaleAfter` lo Stato viene dedotto dal piano (`CountryInferred = true`) finché il piano non
   prevede un confine fra l'ultima osservazione e ora; in quel caso `Status = Stale` e `Current` nullo.
3. **Contrasto.** Due fonti diverse danno Stati diversi entro `ConflictWindow` ⇒ `Conflict`, `Current` nullo,
   `Question` (`Access` `Confidential`) rimandata finché `AllowsChannel` è falso.
4. **Lettori.** DIV rivaluta i tratti, TAC vede un `VehicleChanged`, MUL legge `History` a posteriori.
5. **Chiusura.** Ultima tappa raggiunta o owner che chiude ⇒ `TripEnded`, scrittura `kind` `trip` in P11.
6. **(fase 2) Documenti.** Alla conferma del viaggio e ogni giorno alle 18:00 locali `BorderDocumentChecker` trova le
   tratte verso Stati fuori da Schengen secondo DOM (es. FR→GB), legge `fro.gb.entry_document` e le voci `fro.gb.*`, cerca il documento
   richiesto (l'ETA solo se la voce lo dice) nel compartimento Documenti e la sua scadenza in RIC, calcola con CAL `WarnOn`; se `WarnOn` ≤ oggi, `BorderNoticeSource`
   propone a PRE un `EarlyWarning` con `Access = Caveau` (testo «hai una cosa nel caveau», C19); in marcia
   `AllowsChannel` è falso e l'avviso aspetta.

## 5. Difese

- **FRO-S1** Minimizzazione della posizione: si salvano solo cambi di Stato con ora e fonte; nessuna coordinata
  grezza in P11 né nei log. Uso domestico (GDPR art. 2(2)(c)): buona pratica; se il prodotto venisse distribuito «rischia» gli obblighi pieni
  (§10 punto 7).
- **FRO-S2** Lo storico dei viaggi e ogni testo con tappe e orari ha `Access` almeno `Confidential` (C19): mai su
  Telegram né verso un modello cloud; i documenti e le loro date restano nel caveau (C11): il confronto con la
  tratta lo fa codice deterministico (FRO2), e nessun dato del caveau entra in un prompt.
- **FRO-S3** Provenienza fissata dal servizio, mai dichiarata da chi osserva: `Tachograph` solo dall'unica sorgente
  registrata da TAC (import verificato, firma del file controllata da TAC), `Position` solo da quella di SPZ, `Owner`
  solo da `DeclareByOwnerAsync` con `OwnerProof` (VER); testo di strumenti, pagine web o del modello non diventa mai
  un'osservazione. Una sorgente non registrata si scarta e si registra. La posizione (fase 3) non ha difese contro un GPS falsato: in contrasto con owner o tachigrafo vale
  `Conflict`, mai la precedenza.
- **FRO-S4** Anti-phishing: il canale per chiedere l'ETA viene solo dalla voce DOM confermata dall'owner, e FRO ne
  controlla l'host contro un elenco chiuso del prodotto (dominio `gov.uk`, scheda ufficiale negli store); host fuori
  elenco ⇒ nessun canale mostrato, «da verificare». Carlo non propone link da ricerche. In fase 3 i dati del passaporto li inserisce l'owner sul sito ufficiale; Carlo prepara solo
  l'elenco di cosa serve, e il pagamento passa da MAN (L8).
- **FRO-S5** Nessuna decisione di liceità: «rischi», voce, fonte; voce mancante o scaduta ⇒ «da verificare».
- **FRO-S6** AI Act: verso l'owner la natura di assistente è ovvia (art. 50(1), LACUNE-comune vincolo 2); FRO non scrive
  a terzi. Avvisi informativi, senza tecniche dell'art. 5 (AMA, L13); se distribuito, da verificare (§10 punto 7).

## 6. Errori

| Caso (oltre `NoTrip`, `Stale`, `Conflict` di FRO-06) | Comportamento |
|---|---|
| P11 non disponibile alla chiusura | il viaggio resta aperto in memoria, nuovo tentativo; `History` dice solo ciò che è scritto |
| Voce DOM `fro.*` mancante o scaduta | `RuleUnverified`, avviso «da verificare» invece di «serve / non serve» |
| Documento in L17 senza scadenza in RIC | `EarlyWarning` «manca la scadenza del documento» |
| Cittadinanza assente dal record unico L17 (rev 1.7 riga 3) | nessun calcolo ETA/EES; `Question` all'owner |
| Profilo del mezzo incompleto | snapshot con `UnknownFields` pieno; DIV tratta il mezzo come soggetto (DIV-D4) |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Travel/`:

| Test | Prova |
|---|---|
| `TripDeclaration_StopsCountriesVehicle_ConfirmedBeforeStart` | FRO-02: nessun `TripStarted` senza conferma delle tappe |
| `TripContext_CountryChange_RaisesChangedWithNewCurrentCountry` | FRO-05: cambio di Stato ⇒ `Changed` con `CurrentCountry` nuovo e motivo `CountryChanged` |
| `TripContext_FreshObservationBeatsStaleOrInferred` | FRO-D2 |
| `TripContext_LegacyL31ConstructorShape_StillCompiles` | L31: record costruiti con la sola forma minima |
| `VehicleProfile_MissingFields_ListedInUnknownFields` | FRO-03, DIV-D4 |
| `TripContextOptions_HoldNoLegalValues` | FRO-10 (architettura) |
| `TripContext_SameCountryRepeated_NoEvent` | FRO-05 |
| `TripContext_NoTrip_CurrentNullStatusNoTrip` | FRO-06 |
| `TripContext_StaleWithPossibleBorder_CurrentNullBecameUnknown` | FRO-D3, FRO-06 |
| `TripContext_StaleWithoutBorder_InferredFromPlan` | FRO-D2: `CountryInferred = true`, `CountrySource = PlanInference` |
| `TripContext_ConflictingSources_AsksOwnerAtStop` | FRO-D2, FRO-07, L1: posizione fresca IT e owner fresco FR ⇒ `Conflict` |
| `TripContext_VehicleSwap_ChangedWithNewVehicleId` | FRO-03, TAC-07 |
| `TripContext_EveryCountryHasSourceAndTime` | FRO-04 |
| `TripContext_TachographObservation_OnlyFromTacImport` | FRO-08, FRO-S3: una sorgente non registrata che si dichiara `Tachograph` è scartata |
| `TripContext_OwnerObservation_RequiresOwnerProof` | FRO-S3: testo di strumento, web o modello non diventa osservazione `Owner` |
| `TripContext_FutureObservedAt_ClampedToClock` | FRO-D2, FRO-S3 |
| `TripContext_LateTacImport_UpdatesHistoryNotCurrent` | FRO-D2 |
| `TripContext_SequentialCrossing_ChangeNotConflict` | FRO-D2: osservazioni oltre `ConflictWindow` ⇒ cambio, non contrasto |
| `TripText_ConfidentialNeverTelegramCloudOrTelegramSummary` | FRO-11, FRO-S2, C26 |
| `TripSnapshot_Stops_ConfidentialForEveryReader` | FRO-11, C26 (architettura): `PlannedAt` e `DeclaredRoads` mai con livello inferiore |
| `TripHistory_ExpiresAfterRetention` | FRO-12 |
| `TripContext_History_ReturnsClosedTrips_EmptyWhenNone` | FRO-09, MUL-09 |
| `TripHistory_ClosedFieldList_NoCoordinatesRoadsOrPlannedTimes` | FRO-D4, FRO-S1: livello P11 `confidential` |
| `TripContext_SingleRegistration` | FRO-01, L31 (architettura: nessun altro tipo di viaggio nel progetto) |
| `BorderDocuments_EtaExpiresBeforeUkLeg_WarnsInTime` | FRO-14: ETA che scade prima della data della tratta UK ⇒ `EarlyWarning` con `WarnOn` ≥ tempo di rilascio DOM + margine prima della tratta |
| `BorderDocuments_EtaMissing_WarnsWithLeadTime` | FRO-14 |
| `VisaNational_NoEtaWarning_RequirementFromDomain` | FRO-13, FRO-14: nazionalità con visto ⇒ nessun avviso ETA; il tipo viene da `fro.gb.entry_document` |
| `BorderDocuments_SchengenMembershipFromDomain_NotCode` | FRO-D6, FRO-13: cambiare la voce DOM cambia l'esito |
| `BorderDocuments_DomainValueExpired_SaysToVerify` | FRO-S5, L3 |
| `BorderDocuments_PassportExpiresBeforeReturn_Warns` | FRO-15 |
| `BorderNotice_WhileDriving_DeferredToStop` | FRO-D7, L1, OD5 |
| `BorderNotice_CaveauInput_OnlyCaveauNoticeText` | FRO-16, C19: su ogni canale solo «hai una cosa nel caveau»; nessuna strada né data (C26) |
| `BorderNotice_EtaChannelOnlyFromDomain` | FRO-S4 |
| `BorderNotice_UnofficialHost_NoChannelShown` | FRO-S4: host fuori elenco ⇒ «da verificare» |
| `BorderNotice_NeverSubmitsEtaApplication` | FRO-D8: nessuna chiamata d'uscita né pagamento in FRO1-FRO2 |

## 8. Rischi noti

- **Regole che cambiano** (ETA, EES): voci DOM con `valid_to` breve, poi «da verificare».

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| FRO1 (**fase 1**, non condizionale) | `ITripContext` e `TripContextService` con fonti owner, deduzione dal piano e tachigrafo da TAC (TAC facoltativa in FRO1); `VehicleProfile` dichiarato nel pannello «Viaggio»; `Status`, `Changed`, `History` su P11 `kind` `trip`. Nessun messaggio spontaneo, salvo il `Question` di FRO-07. Serve TAC, DIV, MUL. | P11, PRE (Kind `Question`), GUI (L1) |
| FRO2 | Documenti al passaggio: `BorderDocumentChecker`, ETA e passaporto, avvisi `EarlyWarning`. | DOM (voci `fro.*`), RIC (L5), caveau L17, CAL |
| FRO3 | Fonte posizione a grana di Stato (solo con SZ-Q1 = B), controlli interni ripristinati, conteggio 90/180 per cittadini di Paesi terzi, preparazione della domanda ETA con mandato MAN. | SPZ, MAN (L8), EES in piena operatività |

Avanguardia: fusione di fonti con provenienza per campo e tachigrafo che registra i confini (F6).

## 10. Da verificare prima del piano

1. ETA per autisti di mezzi pesanti: confermare su GOV.UK (F2) che gli autisti non hanno esenzioni e che dal
   25/02/2026 i vettori controllano ETA o eVisa all'imbarco (traghetti, Eurotunnel); la fonte TIMOCOM (F5) è secondaria.
2. Durata dell'ETA (due anni o fino alla scadenza del passaporto), tempi di rilascio e tariffa: da verificare su
   GOV.UK e scrivere in DOM (`fro.gb.eta.*`), mai nel codice.
3. EES: confermare la piena operatività dal 10/04/2026 (fonte secondaria F4) sulle pagine della Commissione e la fine
   della fase progressiva del Reg. (UE) 2025/1534 (F1); verificare se i titolari di permesso di soggiorno sono esclusi
   dall'EES (Reg. (UE) 2017/2226, art. 2): da verificare.
4. Controlli interni ripristinati (Reg. (UE) 2024/1717, F3): elenco attuale degli Stati e delle date, come voci DOM.
5. Registrazione degli attraversamenti nel tachigrafo intelligente (Reg. (UE) 2020/1054, F6): formato nel file `.ddd`
   e disponibilità tramite l'import di TAC; regolamento di esecuzione da verificare.
6. ETIAS per i cittadini di Paesi terzi esenti da visto: data di avvio da verificare; riguarda l'owner solo se i
   documenti in L17 lo indicano.
7. GDPR sulla localizzazione (FRO-S1): esenzione domestica art. 2(2)(c) per l'uso personale; se il prodotto venisse
   distribuito «rischia» gli obblighi pieni (base giuridica, minimizzazione, DPIA): da verificare.
8. Modifiche alle madri (L27): P11 deve accettare il `kind` `trip` (L23); DOM deve ospitare le chiavi `fro.*`; RIC
   deve accettare una scadenza per documento con riferimento al caveau L17; PRE deve conoscere la fonte
   `BorderNoticeSource`. Il run non tocca le madri.
9. Richieste delle sorelle accolte in §3: rimorchio, merce, codice ADR galleria, strade (DIV §10 punto 5); `History`
   (MUL §10 punto 6). Classe AMBER chiesta da DIV: qui `Confidential` per storico e tappe (FRO-S2), da decidere con C19.
10. RFC-008, RFC-009 e RFC-020 non lette (fuori dal repo): nessun requisito preso da lì.
11. Termini per FRO-Q3: prescrizione delle multe estere (MUL) e controlli fiscali sulla diaria (PAG): voci DOM, da verificare.
12. Chi scrive voci DOM `fro.*` con un canale ufficiale (L3 non lo dice): proposta a DOM, conferma dell'owner per le voci con host.

### Fonti

- **F1** Regolamento (UE) 2025/1534 del Parlamento europeo e del Consiglio, 18/07/2025, avvio progressivo delle
  operazioni dell'EES (EUR-Lex, eli/reg/2025/1534) — FRO-D6, FRO3: regole EES come voci DOM con validità.
- **F2** GOV.UK, «Apply for an electronic travel authorisation (ETA)» e guida Home Office ai vettori, 2025-2026 —
  FRO-D7, FRO-D8: avviso in tempo e canale ufficiale soltanto.
- **F3** Regolamento (UE) 2024/1717, 13/06/2024, modifica del Codice frontiere Schengen (controlli alle frontiere
  interne) — FRO-17: controlli interni come voci DOM con `valid_to`.
- **F4** Arletti Partners, «Entry/Exit System: piena operatività dal 10 aprile 2026», 2026 (secondaria) — §10 punto 3.
- **F5** TIMOCOM, «UK visitor visa rules: ETA for HGV drivers», 31/03/2026 (secondaria) — FRO-14.
- **F6** Regolamento (UE) 2020/1054 (pacchetto mobilità), registrazione degli attraversamenti di frontiera nel
  tachigrafo — FRO-D2, FRO-08: tachigrafo come fonte dello Stato.

## 11. Punti aperti per l'owner

| Id | Domanda | A / B | Risposta prevista | p |
|---|---|---|---|---|
| FRO-Q1 | Quando lo Stato non è certo, cosa dice Carlo alle altre funzioni? | **A**: dopo la finestra senza notizie, se il piano prevede un confine, lo Stato diventa sconosciuto e ogni funzione usa il suo ripiego prudente. **B**: Carlo continua a dare lo Stato dedotto dal piano, segnato come dedotto, e ogni funzione decide se fidarsi. | **A**: un divieto o una multa giudicati nello Stato sbagliato costano più di un avviso prudente. | 0,70 |
| FRO-Q2 | Con quanto anticipo l'avviso su ETA o passaporto prima di una tratta fuori da Schengen? | **A**: tempo di rilascio scritto in DOM più 7 giorni di margine, poi un richiamo a 2 giorni dalla tratta. **B**: un solo avviso, appena il viaggio con la tratta è dichiarato. | **A**: i viaggi verso il Regno Unito si sanno spesso pochi giorni prima. | 0,65 |
| FRO-Q3 | Per quanto tempo Carlo tiene lo storico dei viaggi (Stati e date, senza coordinate)? | **A**: per il periodo più lungo fra i termini delle multe estere e dei controlli fiscali sulla diaria, scritti in DOM (da verificare, §10 punto 11), poi cancellazione automatica. **B**: finché l'owner non li cancella a mano. | **A**: copre multe tardive e diaria e limita i dati di localizzazione. | 0,60 |
| FRO-Q4 | Come si dichiara un viaggio? | **A**: a voce o in chat alla sosta confermata (GUI-D7), con conferma delle tappe nel pannello. **B**: solo dal pannello «Viaggio», campo per campo. | **A**: è il modo in cui l'owner parla già dei viaggi. | 0,75 |

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|
| 2026-11-03 | owner | risposte previste |

## Storico

- 2026-11-02 — bozza del run cloud VIAGGIO-FRONTIERE-SPEC1 (riga #6 del rapporto «Lacune»): `ITripContext` fase 1
  non condizionale con firma minima L31, fonti dichiarate e stato sconosciuto esplicito; documenti di frontiera su L17
  e L5; richieste di DIV e MUL accolte.
- 2026-11-02 — rev. 2 dopo le revisioni indipendenti: provenienza fissata dal servizio, `ConflictWindow`, storico a
  campi chiusi, testi `Confidential`, forma C19, valori predefiniti, host ETA in elenco.
- 2026-11-03 · revisione dopo il critico fresco (gruppo 5A) e confini rev 1.7 + ricontrollo.
