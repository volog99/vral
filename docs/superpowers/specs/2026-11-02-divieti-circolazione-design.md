# DIVIETI-CIRCOLAZIONE — divieti di circolazione dei mezzi pesanti e avvisi sul percorso

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud DIVIETI-CIRCOLAZIONE-SPEC1) |

L'owner guida mezzi pesanti oltre 7,5 t tra Italia, Austria, Germania e Francia. Un divieto ignorato ferma il mezzo e costa una multa (rapporto «Lacune», riga #74). Questa spec dice come Carlo conosce i **calendari dei divieti** festivi
e stagionali dei quattro Stati, i **divieti settoriali e notturni del Tirolo sulla A12**, e come li incrocia con il
viaggio di FRO (`ITripContext`, L31) e con le ore di guida per **avvisare in tempo**. Carlo non naviga e non decide la liceità di un
transito: dice «rischi il divieto», cita la voce e la fonte, e quando la voce manca o è scaduta dice «da verificare».
Struttura e vincoli: `docs/research/briefs/LACUNE-comune.md`; confini: `LACUNE-confini.md` (L1-L35, rev. 1.3) e
`UMANO-confini.md` (C1-C26). Spec citate = progetto, non prova.

## Rapporti con codice e spec esistenti

**Codice** (`ref.ps1`, base `2bb8cf5a`):

| Simbolo | Dove | Uso qui |
|---|---|---|
| `MorningSummaryService` | `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs:66-344` | riga «divieti di oggi e domani» nel riepilogo, come sorgente |
| `MemoryStore` | `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:8-810` | nessun `kind` nuovo: viaggio e mezzo sono di FRO (L31) |
| `PresenceMode` | `src/Ryzhuk.Assistant.Contracts/Enums.cs:66-90` | solo letto attraverso PRE; DIV non lo interpreta |

**Assenti** (`ref.ps1` e grep su `src/`): `IDrivingState`, `IDomainCorpus`, `DrivingRulesEngine`, `DeadlineRegister`,
«Fahrverbot», «RouteRestriction». Tutto §3 è nuovo e dipende da spec non ancora implementate.

**Pezzi di altri, citati e non ridefiniti:**
- **L3** DOM `IDomainCorpus`: ogni calendario è una voce con validità (DIV-D1). «Voce scaduta o mancante ⇒ "da verificare", mai una risposta sicura» (L3).
- **L4** CAL `IExactCalculator`: date, finestre orarie e fusi si calcolano lì, mai nel modello.
- **L1** GUI: OD5, in marcia tutto alla sosta; DIV chiama solo `AllowsChannel` (sconosciuto ⇒ `Driving`).
- **L31** FRO `ITripContext`: DIV legge `Current` (`TripSnapshot`) e non ha viaggio né profilo propri.
  **L35** GUI `ISafetyAlertLane`: solo per il divieto imminente (DIV-09).
- **L2** CUR: DIV legge i risultati di `DrivingRulesEngine` (CU-FR-3, CU-FR-4), mai li ricalcola.
- **L24** PRE: `RouteRestriction` fuori dal tetto C5, ambito StopPolicy proprio, `Access` `personal`, in marcia segue L1
  (DIV-08, DIV-09; **C19**/**C26**).
- **L5** RIC `DeadlineRegister`: la scadenza «calendario dell'anno successivo da caricare» è una voce lì.
- **L20** USC: nessun canale d'uscita senza USC; in fase 1 DIV non esce verso Internet.
- **L23** P11: nessun deposito nuovo. **L29**: i divieti di legge non sono una zona «chiede sempre».
- **L28**: OD1-OD13 (OD5 è di GUI) sono decise e non tornano in §11. **L30**: avvisi solo in italiano.
- **SPZ**: SZD2 «la navigazione resta alle app specializzate»; luoghi da `IPlaceStore`, AMBER (SZ-08);
  GPS solo se SZ-Q1 = B. DIV non legge mai la posizione da solo.
- **CAN** (`origin/task/CANALI-SPEC1`): livelli P0-P3 (CAN D5), guida (CAN D12, «passa solo P0»), `NotificationHub`
  unica uscita. Un divieto non è P0.
- **RIC** D2 e **C13** `IOwnerClock`: «adesso» da lì. **MEN** MC-07: numeri identici nella voce.
- **Sorelle**: SPZ, RIC, DOM, PRE, FRO, GUI. DIV non aggiunge righe L.

## 1. Decisioni

| Id | Decisione | p |
|---|---|---|
| DIV-D1 | **Calendari come voci del corpus DOM con validità (L3), mai tabelle nel codice.** Ogni divieto è una voce con giurisdizione, `valid_from`/`valid_to`, fonte primaria, data di verifica e un contenuto tipizzato `RestrictionRule` (§3). Il codice contiene solo l'interprete. Motivo: il calendario italiano cambia ogni anno (DM MIT n. 325/2025 per il 2026), quello austriaco esce per decreto annuale (BGBl. II Nr. 77/2026), in Francia escono arrêté annuali e levate in corso d'anno (testi da rileggere alla fonte, §10.6-8). | 0,90 |
| DIV-D2 | **Valutazione deterministica, senza modello.** `RouteRestrictionEvaluator` incrocia `TripSnapshot` (L31), tratti derivati e voci valide; le finestre orarie le calcola CAL (L4) nel fuso della giurisdizione scritto nella voce (es. `Europe/Vienna`), non nel fuso dell'owner. Il modello scrive solo la frase; numeri e orari passano identici (MEN MC-07). | 0,85 |
| DIV-D3 | **Il viaggio è di FRO (L31)**, non navigato (SPZ SZD2). DIV legge `ITripContext.Current` e ne deriva una proiezione interna dei tratti per giurisdizione con ETA (`LegProjection`, calcolata con CAL, mai salvata). Con il GPS (solo se SPZ SZ-Q1 = B) la stima si aggiorna, mai il contrario. | 0,80 |
| DIV-D4 | **Profilo del mezzo da FRO**: `TripSnapshot.Vehicle` (L31: massa, ADR, classe Euro, bollini, assi). Rimorchio, categoria della merce e codice ADR galleria si chiedono a FRO (§10 punto 5). Profilo o membro mancante ⇒ Carlo tratta il mezzo come soggetto al divieto e lo dice. | 0,80 |
| DIV-D5 | **Avvisi come sorgente PRE con Kind `RouteRestriction` (L24), fuori dal tetto C5.** «Divieto festivo ⇒ avviso il giorno prima»: per ogni divieto che tocca il viaggio, un candidato con `ExpiresAt` all'inizio del divieto, emesso dalla sera del giorno prima. In marcia vale OD5 (L1): l'avviso aspetta la sosta, salvo il divieto imminente (DIV-09, L35); perciò Carlo avvisa anche in pianificazione e a ogni sosta precedente. | 0,85 |
| DIV-D6 | **Voce scaduta, mancante o in conflitto ⇒ «da verificare»** (L3), mai «puoi passare». Il dubbio va verso l'avviso: un falso allarme costa meno di un fermo. | 0,90 |
| DIV-D7 | **Le esenzioni non le decide Carlo.** Una voce può elencare esenzioni (es. Euro VI per il notturno del Tirolo, da verificare §10.6; carico e scarico nella zona); Carlo dice «rischi il divieto, salvo esenzione X, che dipende da …» e cita la fonte. Applicarle da solo è DIV-Q4. | 0,75 |
| DIV-D8 | **Ore di guida da CUR (L2).** Se il riposo dovuto (CUR CU-FR-3) cade dentro un divieto, Carlo lo segnala come occasione («il riposo di domenica coincide col divieto»), non come piano imposto. Nessun calcolo di ore qui. | 0,80 |
| DIV-D9 | **Aggiornamento annuale.** Per ogni giurisdizione una scadenza in RIC `DeadlineRegister` (L5): «calendario {anno+1} non caricato» un mese prima di `valid_to`. Le voci entrano solo con fonte primaria confermata dall'owner (fase 1). | 0,80 |
| DIV-D10 | **Perimetro di fase 1:** divieti festivi e stagionali di IT, AT, DE, FR per mezzi oltre 7,5 t, Fahrverbotskalender austriaco, divieto settoriale e notturno del Tirolo sulla A12. Crit'Air e ZFE, categorie ADR delle gallerie e altri Stati sono fase 2 (§9), con lo schema già pronto. | 0,80 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| DIV-01 | Nessun valore di divieto (giorno, ora, massa, tratto, esenzione) è scritto nel codice; tutto arriva da voci `IDomainCorpus` (L3). |
| DIV-02 | Ogni voce letta porta giurisdizione, `valid_from`/`valid_to`, fonte, data di verifica e fuso IANA; una voce senza fuso o senza fonte è scartata al caricamento e registrata in audit. |
| DIV-03 | `RouteRestrictionEvaluator` è puro e ripetibile: stesso viaggio, profilo, voci e istante ⇒ stesso esito, con l'elenco delle voci usate. |
| DIV-04 | Le finestre orarie si convertono nel fuso della voce con CAL (L4), cambio dell'ora legale compreso. |
| DIV-05 | L'esito per ogni tratto è uno di: `Clear` (voci valide, nessun divieto), `Restricted` (divieto che interseca la finestra), `ExemptPossible` (divieto con esenzione possibile, mai `Clear`), `Unverified` (voce scaduta, mancante o in conflitto). |
| DIV-06 | `Unverified` produce la frase «da verificare» con la giurisdizione e la fonte da controllare; mai una risposta sicura (L3). |
| DIV-07 | Un divieto festivo o stagionale che tocca un viaggio dichiarato genera un candidato `RouteRestriction` disponibile dalle 18:00 del giorno prima (orario di partenza da DIV-Q1) e valido fino all'inizio del divieto. |
| DIV-08 | Il candidato passa da PRE **fuori dal tetto C5**, con ambito `StopPolicy` proprio (L24 rev. 1.3). Il testo è `personal` (L24) in due forme: il **dettaglio** (giurisdizione, strada, finestra) solo sui canali locali (pannello, app del telefono); su Telegram e verso i modelli cloud solo la **forma generica** «un divieto tocca il viaggio di domani, dettagli in app», senza strada né ora, che insieme rivelano dove sarà l'owner (C26). Il percorso (tappe, ETA, luoghi) resta `confidential` (AMBER, SZ-08): solo canali locali, mai Telegram né prompt cloud; un luogo del caveau mai nel testo; input sconosciuto ⇒ `caveau` (C19). |
| DIV-09 | Con `AllowsChannel(ChannelKind.Text, Urgency.Normal)` falso (L1, OD5) il candidato aspetta la sosta. **Divieto imminente**: un tratto `Restricted` o `ExemptPossible` il cui divieto inizia entro `ImminentBanLead` (configurazione, default 90 minuti): con quel `AllowsChannel` falso va su `ISafetyAlertLane.RaiseAsync` (L35) con `Source = Div`, `Severity = Warning`, testo fisso senza strada né ora (C26: la corsia può finire su Telegram) «Divieto di circolazione vicino: fermati alla prossima sosta e guarda l'app», `ExpiresAt` = inizio del divieto; a mezzo fermo niente corsia, ma un candidato `RouteRestriction` nelle due forme di DIV-08. Nessuna richiesta di toccare lo schermo (CAN D12). |
| DIV-10 | Il divieto settoriale del Tirolo si valuta sulla categoria della merce del profilo; categoria mancante ⇒ `Unverified`, non `Clear`. |
| DIV-11 | Il notturno del Tirolo si valuta su tratto A12 e classe Euro; se la voce elenca un'esenzione per classe Euro (l'esenzione Euro VI è da verificare, §10.6) l'esito è `ExemptPossible` con la fonte, mai `Clear` (DIV-D7). L'esenzione viene dalla voce, mai da questa spec. |
| DIV-12 | Se due voci valide per lo stesso tratto e istante si contraddicono vince la più restrittiva: «voci in conflitto, da verificare». |
| DIV-13 | Ogni risposta cita voce, fonte e data di verifica; l'avviso dice «rischi», non «è vietato per te». |
| DIV-14 | Il riepilogo del mattino mostra i divieti di oggi e domani come riga di sorgente, con la stessa classe `Access`. |
| DIV-15 | La scadenza del calendario dell'anno dopo è registrata in RIC `DeadlineRegister` per ogni giurisdizione caricata (DIV-D9). |
| DIV-16 | La validità si controlla sull'ETA del tratto, non su «adesso»: `Clear` solo se l'intera finestra `EtaFrom`..`EtaTo` sta tra `valid_from` e `valid_to` nel fuso della voce; altrimenti `Unverified`. |
| DIV-17 | Un tratto riceve le voci della sua giurisdizione e di quelle che la contengono (`AT-7` eredita `AT`); strada e giurisdizione si legano dai `Segments` delle voci, mai dal modello; una strada non legata è `Unverified`. Finché FRO non dà le strade, la strada viene dalla dichiarazione dell'owner; se manca, `Unverified`. La proiezione dei tratti si mostra all'owner prima della valutazione. |
| DIV-18 | Solo voci `OwnerConfirmed` danno copertura: una voce `ProposedUnconfirmed` può solo aggiungere divieti, mai produrre `Clear`, mai restringere o allungare una voce confermata. |

## 3. Pezzi

Area `Ryzhuk.Assistant.Core/RouteRestrictions` (nuova). Da DOM si usa la firma minima di L3:
`IDomainCorpus.Search("route.restriction", jurisdiction)` e `DomainValue`.

```csharp
public enum RestrictionType { HolidayBan, SeasonalBan, NightBan, SectoralBan, LowEmissionZone, TunnelCategory }
public enum TrafficDirection { Both, Northbound, Southbound, Eastbound, Westbound }

// contenuto tipizzato di una voce DOM con argomento "route.restriction"; i metadati della voce restano di DOM
public sealed record RestrictionRule(
    string EntryId, string Jurisdiction,            // "IT", "AT", "AT-7" (Tirolo), "DE", "FR"
    RestrictionType Type, string TimeZoneId,         // IANA, obbligatorio (DIV-02)
    IReadOnlyList<RoadSegment> Segments,             // vuota = tutta la rete della giurisdizione
    IReadOnlyList<TimeWindow> Windows,               // date e ore locali della voce
    VehicleScope Scope, IReadOnlyList<string> GoodsCategories,
    IReadOnlyList<ExemptionNote> Exemptions);
public sealed record RoadSegment(string Road, decimal? FromKm, decimal? ToKm, TrafficDirection Direction);
public sealed record TimeWindow(DateTime LocalStart, DateTime LocalEnd);   // inizio e fine assoluti nell'ora locale della voce,
                                                // anche oltre la mezzanotte (22:00-05:00); conversione in CAL (L4)
public sealed record VehicleScope(decimal MinGrossMassTonnes, bool TrailerAlwaysIncluded, string? EuroClassBelow);
public sealed record ExemptionNote(string Code, string Text, string SourceRef);

// proiezione interna, derivata da ITripContext.Current (L31) con CAL; mai salvata, mai un secondo viaggio
internal sealed record LegProjection(string Jurisdiction, string Road, TrafficDirection Direction,
    DateTimeOffset EtaFrom, DateTimeOffset EtaTo, string? PlaceRef);   // PlaceRef = id di SPZ IPlaceStore

public enum LegVerdict { Clear, Restricted, ExemptPossible, Unverified }
public sealed record LegAssessment(LegProjection Leg, LegVerdict Verdict,
    IReadOnlyList<string> EntryIds, string? UnverifiedReason, DateTimeOffset? BanStartsAt);

public interface IRouteRestrictionEvaluator {         // puro, deterministico (DIV-03)
    IReadOnlyList<LegAssessment> Assess(TripSnapshot trip, IReadOnlyList<LegProjection> legs,
        IReadOnlyList<RestrictionRuleEntry> entries, DateTimeOffset now);   // trip.Vehicle nullo ⇒ in ambito
}
// Rule = DomainValue.Value (testo canonico) letto secondo Unit = "route.restriction/v1"; validità, fonte,
// giurisdizione e data di verifica restano in DomainValue, mai copiate
public sealed record RestrictionRuleEntry(DomainValue Value, RestrictionRule Rule,
    EntryProvenance Provenance, string? ConfirmedBy);   // Provenance e ConfirmedBy: da chiedere a DOM (§10 punto 1)
public enum EntryProvenance { Unknown = 0, ProposedUnconfirmed, OwnerConfirmed }   // copertura solo se OwnerConfirmed
                                                // e ConfirmedBy non nullo; Unknown (campo mancante) = non confermata

public interface IRestrictionRuleSource {             // adattatore sopra IDomainCorpus (L3), sola lettura
    Task<RuleLoadResult> LoadAsync(IReadOnlyCollection<string> jurisdictions, DateOnly from, DateOnly to,
        CancellationToken ct);
}
public sealed record RuleLoadResult(IReadOnlyList<RestrictionRuleEntry> Entries,
    IReadOnlyList<string> MissingJurisdictions, IReadOnlyList<string> RejectedEntryIds);
```

- **`RouteRestrictionSource : ICheckInSource`** (PRE §3.2): emette `CheckInCandidate` con Kind `RouteRestriction`,
  `AnchorRef = trip:<id>/leg:<n>`, `Access` secondo DIV-08, `ExpiresAt = BanStartsAt`; fuori dal tetto C5 (L24).
- **`ImminentBanAlerter`**: per DIV-09 chiama `ISafetyAlertLane.RaiseAsync` una sola volta per divieto e viaggio.
- **`RestrictionPhrase`**: compone dettaglio e forma generica (DIV-08) da `LegAssessment` con modelli di frase fissi in italiano (L30); il modello
  può solo riformulare, MC-07 verifica che date, ore e numeri siano identici, e la frase dell'esito («rischi il divieto …»,
  «da verificare …») resta fissa; frasi vietate («via libera», «puoi passare», negazioni dell'esito) ⇒ modello fisso. `ExemptionNote.Text` è dato, mai istruzione.
- **`RestrictionCalendarDeadlines`**: per ogni giurisdizione caricata scrive in RIC `DeadlineRegister` la voce
  «calendario {anno+1}» (DIV-15).
- **Pannello «Divieti»**: voci caricate con fonte, validità e data di verifica; voci scadute in rosso; profilo del mezzo di FRO.

## 4. Flusso

1. **Viaggio.** L'owner dichiara a FRO «domani Verona-Monaco via Brennero, parto alle 4»; DIV legge
   `ITripContext.Current` (L31) e deriva le `LegProjection` (A22, A13, A12, A93/A8 in DE) con le ETA di CAL (L4) su
   partenza e pause di CUR (L2); chiede solo ciò che manca (merce, DIV-Q2).
2. **Caricamento.** `IRestrictionRuleSource.LoadAsync(["IT","AT","AT-7","DE"], oggi, oggi+2)`: voci valide, giurisdizioni
   senza voce, voci scartate.
3. **Valutazione.** `IRouteRestrictionEvaluator.Assess` dà un esito per tratto (DIV-05) con le voci usate.
4. **Risposta subito.** Nella conversazione di pianificazione: «Sulla A12 rischi il notturno del Tirolo dalle 22 alle
   5 (voce AT-7 …, fonte …, verificata il …); esenzione possibile per Euro VI.» Le voci `Unverified` dicono «da verificare».
5. **Avviso il giorno prima.** Dalle 18:00 del giorno prima `RouteRestrictionSource` propone il candidato; PRE
   decide momento e canale (C19), fuori dal tetto C5 (L24); su Telegram solo la forma generica (DIV-08). In guida aspetta la sosta (L1), salvo DIV-09.
6. **Soste.** A ogni `DrivingBreakStarted` (PRE `BreakpointKind`) prima della finestra il candidato è ancora valido;
   dopo `BanStartsAt` scade e non parte più.
7. **Ore di guida.** Se CUR segnala un riposo dovuto che cade nel divieto, la frase lo propone come occasione (DIV-D8).
8. **Fine anno.** La scadenza RIC avvisa che il calendario successivo manca; finché manca, l'esito è `Unverified`.

## 5. Difese

- **DIV-S1 Integrità del corpus.** Solo voci `OwnerConfirmed` danno copertura (DIV-18); ogni inserimento e ogni
  scarto è in audit con id voce, fonte e provenienza. Una voce proposta da un modello resta `ProposedUnconfirmed`:
  può solo aggiungere divieti, così una pagina avvelenata non trasforma mai `Unverified` in `Clear`.
- **DIV-S2 Riservatezza del percorso.** Viaggio e tratti sono AMBER (SPZ SZ-08) ⇒ `confidential` (C26, DIV-08): mai
  su Telegram, mai in un prompt cloud (SZ-09); il modello che riformula è locale; la proiezione dei tratti resta locale.
  Il testo dell'avviso è `personal`: strada e finestra solo sui canali locali; su Telegram e verso i
  modelli cloud solo la forma generica (DIV-08).
- **DIV-S3 Nessuna uscita.** Fase 1 non chiama servizi esterni; la fase 3 (fonti leggibili da macchina) passa da USC
  (L20) e manda solo la giurisdizione, mai il percorso; le letture seguono un calendario fisso, così i siti non
  deducono Stati e orari del viaggio.
- **DIV-S4 Contenuto esterno come dato.** Testi ufficiali letti in fase 3 sono dati non fidati: niente istruzioni
  eseguite, solo una proposta `ProposedUnconfirmed`; dà copertura dopo la conferma dell'owner (DIV-18, DIV-Q3).
- **DIV-S5 Niente falsa certezza.** Nessuna frase dice «via libera»; `Clear` si scrive «nessun divieto nelle voci
  caricate (verificate il …)». Il dubbio va verso l'avviso (DIV-D6).
- **DIV-S6 Legge alla guida.** Niente domande o letture alla guida (L29, art. 173 CdS; CAN D12).

## 6. Errori

| Caso | Comportamento |
|---|---|
| Corpus non raggiungibile o lettura fallita | tutti i tratti `Unverified`, frase «da verificare», evento in audit; se anche l'audit fallisce l'avviso esce lo stesso come `Unverified` |
| Voce con `valid_to` passato | `Unverified` «voce scaduta il …» (L3) |
| Giurisdizione senza voci | `Unverified` «nessun calendario caricato per …» |
| Voce senza fuso, fonte o validità | scartata al caricamento (DIV-02), audit |
| Profilo del mezzo mancante | valutato come soggetto al divieto, frase «profilo non dichiarato» |
| Categoria merce mancante sulla A12 | `Unverified` per il settoriale (DIV-10) |
| Viaggio senza orario | Carlo chiede l'orario; senza risposta valuta l'intera giornata |
| Voci in conflitto | più restrittiva + «da verificare» (DIV-12) |
| Cambio dell'ora legale nella finestra | conversione CAL (DIV-04); nessun calcolo locale |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/RouteRestrictions/` (C15), con voci di prova costruite nei test, mai copiate in `src/`:
- `HolidayBan_WarnsDayBefore`: divieto festivo ⇒ avviso il giorno prima (candidato disponibile dalle 18:00 del giorno
  prima, `ExpiresAt` all'inizio del divieto) (DIV-07).
- `ExpiredEntry_IsUnverified_SaysDaVerificare`: voce scaduta ⇒ da verificare, mai `Clear` (DIV-06, L3).
- `MissingJurisdiction_IsUnverified`, `CorpusReadFails_AllLegsUnverified_AuditWritten`,
  `CorpusReadFails_AuditWriteFails_StillWarnsUnverified`.
- `EntryWithoutTimeZoneOrSource_RejectedAndAudited` (DIV-02).
- `Evaluator_IsDeterministic_SameInputSameOutput` (DIV-03); `ConcurrentAssess_SameTrip_SameCandidateId` (dedup PRE).
- `WindowsConvertedInEntryTimeZone_ViaCalculator`, `DstChangeInsideWindow_UsesCalculator` (DIV-04, L4).
- `NoRestrictionValuesInSource`: test d'architettura che cerca in `src/**/RouteRestrictions` letterali di data, ora e
  massa fuori dai test (DIV-01).
- `TyrolNightBan_EuroVI_IsExemptPossible_NeverClear` (DIV-11); `TyrolSectoral_GoodsMissing_IsUnverified` (DIV-10).
- `ConflictingEntries_MostRestrictiveWins_SaysDaVerificare` (DIV-12).
- `Candidate_TextIsPersonal_JurisdictionRoadWindowOnly`, `RouteDetail_Confidential_NeverTelegram`,
  `Candidate_HomePlace_NeverInText`, `Candidate_OutsideC5Cap`, `Candidate_TelegramText_NoRoadNoWindow` (DIV-08, L24, C26); `LegProjection_NeverInCloudPrompt` (DIV-S2).
- `UnconfirmedEntry_NotActive`, `ModelProposedEntry_NeverYieldsClear`, `EntryWithoutProvenance_IsUnconfirmed`,
  `EntryInsert_Audited` (DIV-18, DIV-S1).
- `LegAfterValidTo_IsUnverified`, `LegWindowCrossingValidTo_IsUnverified` (DIV-16); `NightWindowAcrossMidnight_IsRestricted` (22:00-05:00).
- `SubJurisdiction_InheritsParentRules`, `UnmappedRoad_IsUnverified` (DIV-17).
- `Rewording_DropsRischi_FallsBackToTemplate`, `Rewording_NegatesVerdict_FallsBackToTemplate` (§3 `RestrictionPhrase`).
- `WhileDriving_CandidateWaitsForStop` (DIV-09, L1); `AfterBanStart_CandidateExpired`;
  `ImminentBan_WhileDriving_GoesToSafetyLane` (DIV-09, L35: una sola `RaiseAsync`, testo fisso senza strada né ora, soglia da configurazione);
  `ImminentBan_AtStop_TelegramGetsGenericForm` (DIV-09, DIV-08: a mezzo fermo niente corsia, candidato `RouteRestriction` con la sola forma generica su Telegram).
- `ReadsTripContext_NoOwnTripOrVehicleType` (architettura, L31); `RuleEntry_ReadsDomainValue_NoCopiedMetadata` (L3).
- `Phrase_NumbersIdentical_AfterRewording` (MC-07); `Phrase_SaysRischi_NeverViaLibera` (DIV-13, DIV-S5).
- `MissingProfile_TreatedAsInScope` (DIV-D4); `NonAsciiRoadNames_RoundTrip` (es. «Inntalautobahn», «Périphérique»).
- `Defaults_ProductionOptions`: soglia oraria del giorno prima e fusi con le opzioni di produzione.
- `CalendarDeadline_RegisteredPerJurisdiction` (DIV-15); `Summary_ShowsTodayAndTomorrowBans` (DIV-14).

## 8. Rischi noti

| Id | Rischio | Mitigazione |
|---|---|---|
| RK1 | Voce sbagliata nel corpus ⇒ avviso sbagliato. | Fonte primaria obbligatoria, data di verifica, pannello; il dubbio va verso l'avviso. |
| RK2 | Levate o divieti decisi in corso d'anno (prefetture francesi, cantieri come il Luegbrücke) non caricati. | `valid_to` brevi per le voci temporanee; «verificate il …»; fase 3 con fonti ufficiali. |
| RK3 | Festività regionali (in DE alcune festività valgono solo in certi Länder). | La voce porta la giurisdizione regionale (`DE-BY`); altrimenti `Unverified` per quella data. |
| RK4 | Esenzioni complesse (carico in zona, trasporti deperibili). | Mai applicate in automatico (DIV-D7); DIV-Q4. |
| RK5 | Troppi avvisi ⇒ l'owner li ignora. | Fuori dal tetto C5 (L24), ma un candidato per divieto e viaggio, `StopPolicy` proprio, nessun avviso per tratti `Clear`. |
| RK6 | Fiducia eccessiva («Carlo ha detto che si passa»). | Mai «via libera» (DIV-S5); voce e fonte sempre citate. |
| RK7 | ETA sbagliata per traffico o pause. | Margine dichiarato; aggiornamento a ogni sosta (§4 punto 6). |

## 9. Fasi

| Fase | Contenuto |
|---|---|
| **DIV1 (fase 1, semplice, dichiarata)** | Viaggio e profilo da FRO `ITripContext` (L31); voci inserite dall'owner con fonte per IT, AT (con AT-7 Tirolo: settoriale e notturno A12, Fahrverbotskalender), DE, FR (ogni Stato dopo il suo punto di §10.6-8); evaluator, frasi, sorgente PRE, riepilogo, scadenza RIC; nessuna rete. |
| DIV2 | Crit'Air e ZFE in Francia, codici ADR delle gallerie (`TunnelCategory`), ETA da GPS solo se SPZ SZ-Q1 = B, riposi CUR suggeriti. |
| DIV3 | Proposte di voce da fonti ufficiali (DIV-Q3 B) via USC, e restrizioni DATEX II dai punti d'accesso nazionali (Reg. del. (UE) 2022/670), se le pubblicano (§10). |

## 10. Da verificare prima del piano

1. DOM: `DomainValue` non ha provenienza né confermante; chiedere a DOM i membri `Provenance` e `ConfirmedBy`
   (DIV-18) e l'`Unit` `route.restriction/v1` per il testo canonico di `RestrictionRule`.
2. PRE §3.2: aggiungere `RouteRestriction` a `CheckInKind` (già ammesso da L24); verificare che il `BaseValue` per tipo
   resti la tabella di PRE.
3. Valore di `ImminentBanLead` (DIV-09): default 90 minuti in configurazione, da confermare con l'owner prima del piano.
4. RIC/C13: `IOwnerClock` dà «adesso»; il fuso della giurisdizione straniera non è previsto da RIC D2, qui lo porta la
   voce. Confermare che non serva una riga nuova.
5. FRO (L31): chiedere a `VehicleProfile` i membri rimorchio, categoria della merce e codice ADR galleria del carico,
   e le strade tra le tappe in `TripSnapshot.Stops`; classe AMBER per il viaggio.
6. Testi da rileggere alla fonte prima di caricare le voci: DM MIT n. 325 del 12/12/2025 (la pagina MIT dava HTTP 503); BGBl. II Nr. 77/2026 e Nr. 338/2025 (RIS dava HTTP 503; letto dagli indici);
   versione in vigore del divieto settoriale del Tirolo (LGBl. 44/2016 nel testo LGBl. 48/2023, citato da WKO);
   tratto e orari del notturno A12 (Langkampfen-Zirl) e l'esenzione Euro VI con le sue condizioni (WKO, fonte secondaria); base legale «§ 42 Abs. 5 StVO 1960» del BGBl. II 77/2026, letta dall'indice.
7. Germania: testo in vigore del § 30 Abs. 3 StVO e della Ferienreiseverordnung 2026; la modifica «BGBl. 2026 I
   Nr. 180» e i tratti estivi vengono da fonti secondarie discordanti.
8. Francia: arrêté del 26/12/2025 sulle interdizioni complementari 2026 (JO 8/1/2026) sopra il regime generale
   dell'arrêté del 16/04/2021; la levata del 7/08/2026 è da fonte secondaria.
9. Se i punti d'accesso nazionali (Reg. del. 2022/670) pubblicano davvero i divieti per mezzi pesanti dei 4 Stati.

## 11. Punti aperti per l'owner

| Id | Domanda | Opzioni | Risposta prevista | p |
|---|---|---|---|---|
| DIV-Q1 | Quando arriva l'avviso del giorno prima? | **A**: dalle 18:00 del giorno prima, nel primo momento libero scelto da PRE. **B**: solo nel riepilogo del mattino prima e in pianificazione. | **A**: la sera si decide la partenza. | 0,65 |
| DIV-Q2 | Se FRO non ha la categoria della merce, Carlo la chiede? | **A**: sì, solo se il viaggio tocca un divieto settoriale (A12), a sosta, e la passa a FRO. **B**: no, `Unverified` finché l'owner non la dice. | **A**: una domanda sola, solo quando serve. | 0,65 |
| DIV-Q3 | Chi inserisce le voci dei calendari? | **A**: solo l'owner, dal pannello, con la fonte. **B**: Carlo legge le pagine ufficiali di una lista chiusa (MIT, RIS, Bison Futé, gesetze-im-internet.de) via USC e propone le voci; l'owner conferma ogni voce che dà copertura; con la fiducia (FID, C25) diventano automatiche solo le voci che aggiungono divieti (DIV-18). | **B**: l'owner non ha tempo di copiare decreti. | 0,65 |
| DIV-Q4 | Carlo può applicare un'esenzione? | **A**: mai; dice sempre «rischi, salvo esenzione». **B**: applica quelle che dipendono solo dal profilo dichiarato (es. Euro VI per il notturno del Tirolo, se la voce verificata la prevede) e lo scrive nella frase, mai quelle da carico o permessi. | **B**: l'esenzione Euro VI è un dato del mezzo. | 0,55 |
| DIV-Q5 | Altri Stati oltre ai quattro? | **A**: solo IT, AT, DE, FR; il resto «da verificare». **B**: si aggiungono su richiesta (CH, SI, HU …) con le stesse regole di voce. | **B**, solo per gli Stati dei viaggi reali. | 0,70 |

## 12. Approvazione

(vuota: la compila l'owner)

## Fonti esterne

| Fonte | Anno | Decisione che sostiene |
|---|---|---|
| MIT, DM n. 325 del 12/12/2025, calendario dei divieti 2026 per veicoli oltre 7,5 t (mit.gov.it/node/21641, rapporto riga #74) | 2025 | DIV-D1, DIV-D9: il calendario italiano cambia ogni anno |
| RIS, BGBl. II Nr. 77/2026 «Fahrverbotskalender 2026» (31/03/2026, in vigore dal 01/04/2026; letto dall'indice, da verificare §10.6): date singole su A12/A13 verso l'Italia | 2026 | DIV-D1, DIV-D2: decreto annuale con validità propria |
| RIS, BGBl. II Nr. 338/2025 (30/12/2025), divieti in Tirolo e Vorarlberg per i lavori del Luegbrücke (citato da WKO) | 2025 | RK2, DIV-D1: voci temporanee con `valid_to` |
| Arrêté du 26 décembre 2025, interdizioni complementari 2026 per mezzi oltre 7,5 t (JO 8/1/2026), e brochure Bison Futé 2026 | 2025-2026 | DIV-D1, DIV-D6: regime generale più calendario annuale e levate |
| Land Tirol, *Sektorales Fahrverbot* (tirol.gv.at); LGBl. 44/2016 nel testo LGBl. 48/2023 | 2016-2023 | DIV-10, DIV-D4: categoria della merce nel profilo |
| WKO Tirol, *Lkw-Fahrverbote A12 Inntalautobahn* (fonte secondaria, fine 2024) | 2024 | DIV-11, DIV-D7: notturno Langkampfen-Zirl, esenzione Euro VI |
| Reg. delegato (UE) 2022/670, informazioni sul traffico in tempo reale (contesto) | 2022 | DIV3: restrizioni leggibili da macchina |
| certificat-air.gouv.fr (Crit'Air); gov.uk, *ADR tunnel categories* (rapporto riga #74) | 2024-2025 | DIV-D10, DIV2 |

## Storico

- 2026-11-02 — prima stesura (run cloud DIVIETI-CIRCOLAZIONE-SPEC1), dal rapporto riga #74, `LACUNE-comune.md` e
  `LACUNE-confini.md` (L1-L5, L20, L23, L24, L28-L31, L35; C5, C13, C15, C19, C20, C25, C26).
- 2026-11-02 — rev. 2 dopo le revisioni indipendenti: provenienza delle voci e regola additiva (DIV-18), validità
  sull'ETA (DIV-16), giurisdizioni ereditate (DIV-17), finestre oltre la mezzanotte, `Access` massimo (C19),
  turno di dichiarazione AMBER, nessun avviso su Telegram, esenzione Euro VI da verificare.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 1: viaggio e mezzo da FRO `ITripContext` (L31), divieto imminente su `ISafetyAlertLane` (L35), `RouteRestriction` fuori dal tetto C5 con testo `personal`, voce legata a `DomainValue`, OD5.
- 2026-11-02 — rev. 3: su Telegram e verso i modelli cloud solo la forma generica, strada e finestra solo sui canali locali e nella corsia vocale (DIV-08, DIV-S2, confini rev. 1.3); strada dalla dichiarazione dell'owner finché FRO non la dà; `ImminentBanLead` solo in configurazione (default 90 minuti).
- 2026-11-02 — rev. 4: corsia L35 solo con `AllowsChannel` falso e testo fisso senza strada né ora (C26); a mezzo fermo `RouteRestriction` a due forme; test `ImminentBan_AtStop_TelegramGetsGenericForm`; contratto rev. 1.5.
