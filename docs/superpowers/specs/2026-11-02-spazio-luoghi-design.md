# Spazio: luoghi e percorsi dell'owner — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud SPAZIO-SPEC1) |

L'owner è un camionista. Questa spec dà a Carlo la **cognizione spaziale** (mappa, righe 30 e 6): i luoghi dell'owner
(casa, depositi, clienti, soste, parcheggi), come si collegano e quanto ci vuole, **solo** da dati dichiarati o da un GPS
concesso in modo esplicito e revocabile. Carlo non segue mai l'owner senza permesso. Struttura e vincoli:
`docs/research/briefs/UMANO-comune.md`; le spec citate sono progetto, non prova di implementazione.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (`scripts/ref.ps1`, base `c6a1d4aa`, ricontrollato il 2026-11-02):

| Simbolo | Dove | Uso in questa spec |
|---|---|---|
| `MemoryStore` | `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:8-810` | solo il riferimento al luogo dichiarato (`placeId`, tipo, livello P11); nome e posizione in `IPlaceStore` o nel caveau (SZD6) |
| `SecretRedactor` | `src/Ryzhuk.Assistant.Core/Broker/SecretRedactor.cs:16-205` | modello per il redattore di coordinate (`CoordinateRedactor`, §3) prima di log e prompt |
| `PolicyEngine` | `src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:5-325` | nega in codice la raccolta GPS senza concessione (SZ-S1) |
| `CapabilityRegistry` | `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityRegistry.cs:3-12` | registra la capacità `location.track` come concedibile e revocabile |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | registra concessione, revoca, scadenza e cancellazione della traccia |
| `MorningSummaryService` | `src/Ryzhuk.Assistant.Core/Summary/MorningSummaryService.cs:66-344` | riga «tempi di viaggio e soste di oggi» nel riepilogo |

Cercati e **non trovati** da `ref.ps1`: `LocationService`, `GeoFence`, `SensitivityLabel`. `ProfileStore` tiene
`AssistantProfile` (lo stile di Carlo), non è fonte dei luoghi (C21). Grep di `ACCESS_FINE_LOCATION`, `FusedLocation`,
`geofenc` in `src/` e `android/`: nulla; la companion (`android/localpersonalai/app/src/main/AndroidManifest.xml:1`)
chiede solo `INTERNET`. Oggi **nessuna** posizione esiste nel prodotto: tutto il resto è nuovo.

**Cosa si cita e non si riscrive** (rami remoti, letti con `git show` + grep):

| Pezzo | Dove (ramo, sezione) | Come lo usa SPAZIO |
|---|---|---|
| Ore di guida, pause, fatica | CURA-SPEC1, `2026-11-02-cura-benessere-design.md` D2, D3, D5 | chiede a `DrivingRulesEngine` il tempo rimasto; non calcola le ore |
| Nulla da guardare in guida | CURA D4; CANALI-SPEC1 `2026-11-02-canali-design.md` D12, FR-15 | proposte solo prima della partenza o a veicolo fermo; «in guida» lo dice CANALI FR-15 |
| Classi TLP | CASA-SPEC1 `2026-10-31-memoria-unica-design.md` MU-38 | luoghi e tempi AMBER, traccia GPS grezza RED |
| Caveau | CASA-SPEC1 `2026-11-01-verifica-owner-design.md` §8.1; MAPPA MP-Q3 B | casa e luoghi della famiglia nel compartimento «Persone e date» (SZD6, C11) |
| Mai cancellare, «dimentica» | CASA-SPEC1 `2026-10-31-archivio-memoria-design.md` R1, §8 punto 6 | vale anche per la traccia grezza (SZD7, C18) |
| Fuso e giorno | RICORRENZE `2026-11-02-ricorrenze-design.md` D2, `IOwnerClock` | fasce orarie e giorni dei tragitti (SZD4, C13) |
| «Fuori casa» | RETE-SPEC1 `2026-11-01-rete-casa-design.md` RC-07, RC-S5 | il luogo «casa» si conferma anche dalla rete; SPAZIO non sonda reti |
| Messaggi spontanei | PRESENZA `2026-11-02-presenza-design.md`: Kind `Place`, fonte `PlaceSource`, `IStopPolicy`, `Access` | soste proposte e promemoria di luogo sono candidati `Place`; decide solo PRESENZA |
| Niente emozioni | VOCE-SPEC1 FR-11 | SPAZIO non deduce stati d'animo dai percorsi |

**Confini UMANO** (`docs/research/briefs/UMANO-confini.md`, righe «Proprietario»): **C5/C20** PRESENZA Kind `Place`;
**C6** `StopPolicy`; **C11** caveau «Persone e date»; **C13** `IOwnerClock`; **C18** «dimentica» = oscuramento,
anche per la traccia GPS; **C19** `Access`; **C21** niente `ProfileStore`; **C22** «Promemoria legati a un luogo»; **C24**.

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| SZD1 | **Due fonti a gradini.** (1) luoghi e soste **dichiarati** («sono al deposito di Verona»); (2) GPS del telefono **concesso**, per finestre o continuo, sempre revocabile. Senza concessione il codice non chiama la fonte 2. | perimetro mappa §3.3; brief comune vincolo 3 | 0,85 |
| SZD2 | **Grafo di luoghi, non mappa del mondo.** Nodi = luoghi per tipo, archi = tragitti fatti con durate osservate. La navigazione resta alle app camion. | `trucker_deep.md` §1 | 0,85 |
| SZD3 | **Soste dal GPS in modo deterministico (fase 1 dichiarata).** Soglie (150 m, ≥ 10 min, di partenza), senza modello. Una sosta vicino a un luogo noto lo rafforza; una ricorrente diventa **proposta**, che l'owner nomina o scarta. Stato dell'arte 2023-26 (DeepStay, POIFormer, ME-POIs): SPAZIO6. | CURA D2: «il modello spiega, non calcola»; §Fonti | 0,80 |
| SZD4 | **Tempi da osservazioni, con incertezza.** Durata di un tragitto = mediana delle volte fatte per fascia e giorno (`IOwnerClock`, C13), con p10-p90 e numero di viaggi. Sotto 3 viaggi: «non lo so ancora». | MEN «misurato, non dichiarato» (mappa MD7) | 0,80 |
| SZD5 | **Parcheggio legato al tempo rimasto.** Prima della partenza o a sosta, un parcheggio adatto al tempo di guida rimasto (CURA) e sicuro: aree certificate e luoghi già usati. | TAPA EMEA marzo 2026 (§Fonti); `life_domains_trucker.md` riga 126 | 0,75 |
| SZD6 | **Luoghi sensibili nel caveau.** Casa e famiglia nel caveau «Persone e date»; in `IPlaceStore` solo riferimento e tipo. Altri luoghi e traccia grezza in depositi locali propri, cifrati a riposo (DPAPI o TPM, «da verificare» in §10). La cancellazione chiesta da un terzo segue FIDUCIA FP7 (C18). | C11; MAPPA MP-Q3 B | 0,80 |
| SZD7 | **Traccia grezza tenuta, cifrata, oscurabile.** Punti grezzi RED cifrati, mai in un prompt, letti solo da `StayPointExtractor` e dal pannello; l'archivio non si cancella (ARC R1); «dimentica» oscura un periodo. Una scadenza vale solo con SZ-Q2 B. | C18; ARC R1; EDPB 01/2025 e de Montjoye 2013 per B | 0,70 |
| SZD8 | **Revoca immediata.** «Smetti di seguirmi» ferma la raccolta entro 5 s, toglie il servizio in primo piano e chiede **una volta** se oscurare quel periodo. La revoca è un atto nell'`AuditLedger`. | Android 14 FGS (§Fonti); brief comune vincolo 6 | 0,85 |
| SZD9 | **Indicatore sempre visibile.** Con GPS attivo: notifica sul telefono e «posizione: attiva da …, scade …» nel pannello. Mai raccolta silenziosa. | AGENTS.md «Owner panel» | 0,90 |
| SZD10 | **Nulla verso terzi.** Posizioni, soste e tempi mai al datore, alla flotta o in chiaro a un modello; ai fornitori di parcheggi nessuna posizione (SZ-13). | CURA D10; art. 4 L. 300/1970 | 0,85 |

**Confine onesto dell'analogo funzionale.** L'uomo ha una mappa cognitiva; Carlo ha un grafo di luoghi con durate misurate e regole di estrazione, e lo misura sull'effetto:
errore dei tempi (minuti, mediana), proposte di sosta accettate, luoghi confermati. Mai «conosco bene quel posto»;
sempre «ci sei stato 7 volte, l'ultima il 12 ottobre».

## 2. Requisiti

| Id | Requisito |
|---|---|
| SZ-01 | L'owner dichiara un luogo a voce o per testo; Carlo lo salva con nome, tipo, posizione approssimata se nota e fonte `declared`. |
| SZ-02 | Senza concessione `location.track` attiva nessun componente legge la posizione del telefono (SZ-S1). |
| SZ-03 | La concessione ha ambito (finestra: viaggio, giornata, N giorni; oppure continua) e scade da sola; il pannello mostra stato e scadenza. |
| SZ-04 | La revoca ferma la raccolta entro 5 s e lo registra; la domanda «oscuro questo periodo?» si fa una volta. |
| SZ-05 | Le soste si estraggono dai punti in modo deterministico e ripetibile (stesso input, stesso output). |
| SZ-06 | Una sosta ricorrente (≥ 3 volte in 30 giorni) produce una proposta di luogo; nessun luogo nasce senza conferma dell'owner. |
| SZ-07 | Le durate dei tragitti sono mediana e p10-p90 per fascia e giorno da `IOwnerClock` (C13), mai `DateTime.Now`; sotto 3 osservazioni la risposta è «non lo so ancora». |
| SZ-08 | Ogni luogo, sosta e tempo porta la classe TLP AMBER; ogni punto grezzo porta RED. La classe sale soltanto (MU-38). |
| SZ-09 | Un punto RED non entra mai in un prompt, locale o cloud; un dato AMBER entra solo in un prompt di modello locale. |
| SZ-10 | Verso il cloud solo alias (`luogo#k` nuovo a ogni richiesta, tipo, fasce di 15 minuti), solo dopo l'atto di SZ-Q5; mai nomi o coordinate. |
| SZ-11 | «Dimentica» su un periodo scrive un oscuramento: punti e soste di quel periodo escono da estrazione, tempi, prompt e pannello; l'archivio cifrato resta (SZD7, C18). Riduzione e cancellazione solo con SZ-Q2 B. |
| SZ-12 | La proposta di parcheggio è un candidato PRESENZA `Place` (C20), emesso solo prima della partenza o a veicolo fermo (CURA D4, CANALI D12); nessun budget né stop propri. |
| SZ-13 | Ai fornitori di parcheggi nessuna posizione: elenco di una regione intera, filtrato in locale (de Montjoye 2013). |
| SZ-14 | Log, audit e Telegram non contengono coordinate: passano dal `CoordinateRedactor`. |
| SZ-15 | Il pannello «Luoghi» elenca luoghi, soste proposte, concessioni e scadenze, con «perché lo so» per ogni voce. |

## 3. Pezzi

Nomi in inglese, solo progetto. Cartella proposta: `src/Ryzhuk.Assistant.Core/Spatial/`.

```csharp
public enum TlpClass { Clear, Green, Amber, Red }               // allineato a MU-38; se MU lo introduce prima, si riusa
public enum PlaceKind { Home, Depot, Customer, Stop, Parking, Workshop, Other }
public enum PlaceOrigin { Declared, ProposedFromStops, Imported }   // non è PRESENZA `PlaceSource`

public sealed record Place(string Id, string Name, PlaceKind Kind, GeoCell? Cell,
    PlaceOrigin Origin, DateTimeOffset ConfirmedAt, TlpClass Tlp = TlpClass.Amber, string? VaultRef = null); // Access da Tlp e VaultRef (C26)
public readonly record struct GeoCell(double Lat, double Lon, int RadiusMeters);
public sealed record RawFix(DateTimeOffset At, double Lat, double Lon, float AccuracyM); // sempre RED
public sealed record StayPoint(DateTimeOffset From, DateTimeOffset To, GeoCell Cell, string? PlaceId);
public sealed record TripStat(string FromPlaceId, string ToPlaceId, string TimeBand,   // da IOwnerClock (C13)
    TimeSpan Median, TimeSpan P10, TimeSpan P90, int Count);

public sealed record LocationGrant(string Id, GrantScope Scope, DateTimeOffset From, DateTimeOffset? Until,
    DateTimeOffset? RevokedAt);                                  // un punto vale solo se fix.At è nella finestra
public enum GrantScope { Trip, Day, Days, Continuous }

public interface ILocationGrantStore {                          // l'unica porta verso la fonte GPS
    LocationGrant? Active(DateTimeOffset now);
    LocationGrant Grant(GrantScope scope, DateTimeOffset? until);   // atto dell'owner, audit
    void Revoke(string grantId);                                   // audit, entro 5 s
}
public interface IPlaceStore { /* luoghi confermati e proposti; AMBER; cifrato a riposo */ }
public interface IRawTrackStore {                               // RED; separato
    void Append(RawFix fix);                                    // rifiuta se nessuna concessione attiva
    void Obscure(DateTimeOffset from, DateTimeOffset to);        // «dimentica» (SZD7, C18), audit
    int PurgeOlderThan(DateTimeOffset cutoff);                   // solo con SZ-Q2 B
}
public static class StayPointExtractor { public static IReadOnlyList<StayPoint> Extract(IReadOnlyList<RawFix> f, StayRules r); }
public sealed class TravelTimeModel { /* mediana e p10-p90 per fascia; "non lo so" sotto 3 */ }
public sealed class ParkingAdvisor { /* tempo rimasto (CURA) + luoghi noti + aree certificate */ }
public sealed class SpatialPromptFilter { /* RED fuori sempre; AMBER solo locale; alias verso cloud */ }
public sealed class CoordinateRedactor { /* toglie coordinate da log, audit, Telegram */ }
```

Lato telefono (companion, CANALI §3): servizio in primo piano di tipo `location`, avviato solo con `LocationGrant`
attiva ricevuta dal PC sul canale peer firmato; manda i punti al PC e non li conserva oltre l'invio.

### Promemoria legati a un luogo

Contributo alla riga 6 (C22, padrona RICORRENZE D4/D6): «quando arrivo al deposito di Verona ricordami il DDT». `PlaceReminder(Id, PlaceId,
Trigger {Arrive, Leave, Dwell}, Text, ExpiresAt)` in `IPlaceStore`. **Fase 1 dichiarata (senza GPS):** scatta quando
l'owner dichiara il luogo. Con SZ-Q1 B: geofence Android (ENTER/EXIT/DWELL, raggio 100-150 m, massimo 100 per app) solo per i luoghi con promemoria attivo. Avanguardia
(SPAZIO4): promemoria **anticipato** dall'arrivo previsto (`TravelTimeModel`) e per tipo di luogo («alla prossima area
certificata»).
- **SZ-16** Un promemoria di luogo nasce solo da una frase dell'owner; un testo esterno non lo crea (SZ-S7).
- **SZ-17** Senza concessione nessun geofence; con la concessione, solo per i luoghi con promemoria.
- **SZ-18** Lo scatto emette solo un candidato PRESENZA `Place` (`PlaceSource`, `AnchorRef` = id, mai testo), con
  `Access` del luogo per C26 (AMBER ⇒ `confidential`, caveau ⇒ `caveau`; su Telegram mai il nome); nessun budget proprio (C5), stop con ambito `Place` (C6), scadenza «uscita dal luogo».
- **SZ-19** «Dimentica» oscura il promemoria (C18); un promemoria scaduto non scatta.
Test: `PlaceReminder_FromExternalText_Rejected`, `PlaceReminder_DeclaredArrival_EmitsPlaceCandidate_NoGps`,
`Geofence_OnlyWithGrant_AndOnlyForActiveReminders`, `PlaceCandidate_AnchorRefOnly_AccessFromPlace`, `PlaceCandidate_Amber_NeverPlaceNameOnTelegram`,
`PlaceReminder_StopPolicyPlaceScope_Respected`, `PlaceReminder_Forgotten_NeverFires`.

## 4. Flusso

1. **Dichiarato.** «Sono al deposito di Verona»: `IPlaceStore` cerca il luogo, se manca propone «lo salvo come
   deposito?»; scattano i promemoria del luogo.
2. **Concessione.** «Seguimi per questo viaggio»: `ILocationGrantStore.Grant(Trip, …)` scrive l'atto in audit e lo
   manda al telefono, che avvia il servizio con la notifica.
3. **Raccolta.** Il telefono manda `RawFix` al PC; `IRawTrackStore.Append` rifiuta se la concessione non è attiva.
4. **Riduzione.** A fine viaggio o di notte `StayPointExtractor` ricava le soste (legate ai luoghi noti, le ricorrenti
   proposte); `TravelTimeModel` aggiorna i tragitti.
5. **Uso.** Prima della partenza o a veicolo fermo, come candidato `Place`: «per Bologna di solito 2h10 (1h55-2h40, 9
   viaggi); con il tempo rimasto la sosta buona è l'area certificata del 3 ottobre».
6. **Scadenza e revoca.** A fine concessione o su «smetti di seguirmi» il telefono si ferma; «dimentica» chiama
   `Obscure`; `PurgeOlderThan` solo con SZ-Q2 B; ogni atto in audit con il numero di punti.

## 5. Difese

- **SZ-S1 Niente GPS senza concessione.** L'unico accesso passa da `ILocationGrantStore.Active`; `PolicyEngine` nega
  `location.track` (lettura e raccolta) senza concessione attiva. Concessione illeggibile = nessuna. Il telefono non
  avvia il servizio senza concessione firmata dal PC.
- **SZ-S2 Luoghi AMBER.** Luoghi, soste, tragitti e tempi sono **TLP AMBER**: in locale, solo in prompt locali; verso il cloud solo gli alias di SZ-10, declassati a GREEN **solo** con l'atto
  dell'owner di SZ-Q5; la tabella alias → luogo resta AMBER in locale. Senza l'atto al cloud non va nulla di spaziale.
- **SZ-S3 Traccia GPS RED, mai in un prompt.** `SpatialPromptFilter` toglie i `RawFix` da ogni prompt, senza eccezioni;
  nessuno strumento del modello li legge; solo `StayPointExtractor` e il pannello locale (mappa del giorno).
- **SZ-S4 Conservazione e revoca.** Traccia grezza tenuta cifrata e oscurabile (SZD7); scadenza solo con SZ-Q2 B.
  Revoca: raccolta ferma entro 5 s, servizio tolto, domanda unica «oscuro anche questo periodo?». Una concessione non
  si rinnova mai da sola.
- **SZ-S5 Cifratura a riposo e caveau.** `IPlaceStore` e `IRawTrackStore` sono file locali cifrati con chiave propria;
  casa e luoghi della famiglia stanno nel caveau «Persone e date» (SZD6); un candidato `Place` su un luogo del caveau
  porta `Access = caveau` e parte solo come «hai una cosa nel caveau» (C19).
- **SZ-S6 Nessun controllo a distanza.** Nessuna esportazione verso datore, flotta o terzi; nessuna API esterna
  riceve la posizione (CURA D10, SZ-13).
- **SZ-S7 Dati esterni = dati.** Aree, recensioni e disponibilità dei fornitori sono `external` (ARC §8 punto 2): non
  diventano luoghi né istruzioni senza conferma. Nessun avviso di posti di controllo (`trucker_deep.md` riga 33).
- **SZ-S8 Niente inferenze sensibili.** Dai luoghi non si deducono salute, religione, relazioni o stati d'animo
  (visite mediche, luoghi di culto): un luogo ha solo il tipo che l'owner gli dà.
- **SZ-S9 L'etichetta segue il testo.** Ogni turno, risposta o fatto da dati spaziali, e ogni frase dell'owner che
  dichiara un luogo, è AMBER (ARC §8 punto 2); dove si costruisce il prompt cloud (`ChatService`, `src/Ryzhuk.Assistant.Core/Chat/ChatService.cs:24-1128`)
  toglie storia, memoria e profilo con etichetta AMBER o RED. Nomi e posizioni dei luoghi non stanno nel `MemoryStore`
  in chiaro (solo `placeId`). Test `CloudPrompt_HistoryTurnWithPlaceName_IsDropped`.
- **SZ-S10 Chi può concedere e leggere.** Nuova zona VER «posizione e luoghi» (da aggiungere a VER §7.2, §10):
  `Days` o `Continuous` richiedono L2 con la prova A (impronta sul telefono); `Trip` e `Day` almeno L1. Telegram e
  canali non verificati non creano concessioni né ricevono nomi di luoghi, solo alias; il riepilogo su Telegram non
  porta testo AMBER.
- **SZ-S11 Freno d'emergenza.** `IRawTrackStore.Append` e il telefono controllano a ogni punto freno, blocco e modalità
  sicura; il freno ferma il servizio e rifiuta i punti. Test
  `EmergencyStop_RejectsFixes_AndStopsPhoneService`.
- **SZ-S12 Revoca anche senza rete.** La concessione ha `RevokedAt`; un punto si accetta solo se il **suo** orario
  cade nella finestra (mai l'orario d'arrivo); un id revocato resta revocato. Il telefono applica da solo la scadenza
  e ha un «smetti» nella notifica che funziona senza il PC; il buffer cifrato si svuota alla revoca; lo «smetti» arriva
  al PC con il suo orario appena c'è rete. Test `Revoked_BufferedFixesFromRevokedWindow_Rejected`.
- **SZ-S13 Oscurare per davvero.** Un periodo oscurato non torna in nessuna lettura (estrazione, tempi, prompt,
  pannello, ricerca); oscurare un periodo oscura anche le sue soste derivate; restano i luoghi confermati. Una chiave
  per periodo: con SZ-Q2 B si distrugge alla scadenza (cancellazione crittografica) e il deposito esce dai backup
  (`BackupContentPolicy`, `src/Ryzhuk.Assistant.Core/Backup/BackupContentPolicy.cs:3-170`). Test
  `ForgetPeriod_ObscuresDerivedStays_ArchiveIntact`, `OptionB_PurgePeriod_DestroysKey_ExcludedFromBackup`.
- **SZ-S14 Stampa sicura.** `RawFix`, `GeoCell` e `StayPoint` ridefiniscono `ToString()` senza coordinate; il test del
  redattore copre anche il formato `Lat = 45.43, Lon = 10.99` dei record C#.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Telefono senza permesso o posizione spenta | Nessun punto; il pannello dice «concessa ma il telefono non la dà»; niente insistenza. |
| Concessione scaduta durante la raccolta | Il telefono ferma il servizio; i punti arrivati dopo la scadenza si scartano e si contano in audit. |
| Precisione scarsa (> 100 m) | Il punto entra ma non apre soste nuove; vale solo per i tragitti. |
| Meno di 3 viaggi su un tragitto | Risposta «non lo so ancora», con il numero di viaggi. |
| Deposito cifrato illeggibile | I luoghi non si leggono (in `MemoryStore` c'è solo il riferimento); nessuna raccolta (fallisce chiuso); allarme nel pannello. |
| Fornitore di parcheggi giù | Si usano i luoghi noti dell'owner; la proposta dice da dove viene. |
| Cancellazione a scadenza fallita (solo SZ-Q2 B) | Ritenta la notte dopo; audit `location.purge_failed`; il pannello lo mostra. |

## 7. Test

- `SpatialGrantTests.NoGpsWithoutGrant_AppendIsRejected` — **niente GPS senza concessione**: senza concessione attiva
  `IRawTrackStore.Append` rifiuta e non scrive nulla.
- `SpatialGrantTests.NoGpsWithoutGrant_PolicyDeniesLocationTrack` — senza concessione `PolicyEngine` nega `location.track`.
- `SpatialGrantTests.UnreadableGrant_FailsClosed` — concessione corrotta = nessuna concessione.
- `SpatialGrantTests.Revoke_StopsCollectionWithinFiveSeconds_AndAudits` — con orologio finto.
- `SpatialGrantTests.ExpiredGrant_DropsLateFixes`.
- `SpatialPromptFilterTests.RawFix_NeverInAnyPrompt_LocalOrCloud`.
- `SpatialPromptFilterTests.AmberPlace_OnlyInLocalPrompt_AliasToCloudOnlyWithOwnerDowngradeAct`.
- `SpatialPromptFilterTests.TlpClass_OnlyRises`.
- `CoordinateRedactorTests.LogsAuditTelegram_ContainNoCoordinates` (anche formati con virgola, DMS e URL di mappe).
- `StayPointExtractorTests.SameInput_SameOutput` e `ShortStop_UnderTenMinutes_Ignored`.
- `PlaceProposalTests.RecurringStop_BecomesProposal_NeverPlaceWithoutConfirm`.
- `TravelTimeModelTests.UnderThreeTrips_SaysUnknown`, `MedianAndP10P90_PerTimeBand`, `TimeBand_FromOwnerClockZone` (C13).
- `RawTrackRetentionTests.Default_KeepsRawEncrypted_NeverInPrompt` e `Forget_Obscures_ArchiveIntact_Audits` (C18).
- `RawTrackRetentionTests.Expiry_OnlyWithOptionB_KeepsStayPointsAndTrips_AuditsCount` (SZ-Q2 B).
- `PlaceDeclarationTests.DeclaredPlace_SavedWithKindAndDeclaredSource` (SZ-01) e `HomePlace_InVault_OnlyRefInPlaceStore` (SZD6).
- `PlacesPanelTests.ListsPlacesProposalsGrants_WithWhyIKnow` (SZ-15).
- `GrantAuthTests.DaysOrContinuous_RequiresL2ProofA`, `TripOrDay_RequiresL1`, `Telegram_CannotGrant_SeesOnlyAlias` (SZ-S10).
- `ParkingAdvisorTests.NoProposalWhileDriving` (con il segnale di CANALI FR-15 finto) e `Proposal_IsPresenceCandidate_KindPlace` (SZ-12).
- `ParkingAdvisorTests.ExternalLookup_SendsNoPosition_RegionDownloadOnly`.
- `SpatialStoreTests.StoredFiles_ContainNoSecretsOrPlainCoordinates` (classe «Always» di RECURRING-FINDINGS).
- Da §5: `CloudPrompt_HistoryTurnWithPlaceName_IsDropped`, `EmergencyStop_RejectsFixes_AndStopsPhoneService`,
  `Revoked_BufferedFixesFromRevokedWindow_Rejected`, `ForgetPeriod_ObscuresDerivedStays_ArchiveIntact`,
  `OptionB_PurgePeriod_DestroysKey_ExcludedFromBackup`, `SpatialRecords_ToString_HasNoCoordinates`.

## 8. Rischi noti

| Id | Rischio | Mitigazione |
|---|---|---|
| RK1 | Pochi punti identificano una persona (casa e lavoro): una fuga della traccia è grave. | RED, cifratura, caveau per la casa, mai in prompt, nulla verso l'esterno (SZ-S3, SZ-S5, SZ-13). |
| RK2 | Il GPS sul camion di lavoro può sembrare controllo a distanza. | Dati solo dell'owner, mai al datore (SZ-S6); la concessione è dell'owner e revocabile. |
| RK3 | L'owner si fida di tempi sbagliati. | Intervallo e numero di viaggi sempre visibili; «non lo so» sotto 3 (SZD4). |
| RK4 | Batteria del telefono consumata dal GPS continuo. | Finestre per viaggio come scelta di partenza; frequenza adattiva (fase 2). |
| RK5 | Tenere per sempre la traccia più identificante. | RED, cifrata, mai in prompt, letta da due soli componenti, oscurabile; la scadenza la decide l'owner (SZ-Q2). |

## 9. Fasi

| Fase | Contenuto | Dipende da |
|---|---|---|
| SPAZIO1 (fase 1, semplice) | Solo luoghi **dichiarati**: `Place`, `IPlaceStore` AMBER cifrato, casa nel caveau, `SpatialPromptFilter`, `CoordinateRedactor`, pannello «Luoghi», promemoria su arrivo dichiarato. Nessun GPS. È la base sicura, non il meglio. | MU-38; PRESENZA `Place` |
| SPAZIO2 | Tempi da viaggi dichiarati («partito alle 6, arrivato alle 8:10»), `TravelTimeModel`, riga nel riepilogo del mattino. | SPAZIO1 |
| SPAZIO3 | Concessione GPS: `ILocationGrantStore`, servizio in primo piano, `IRawTrackStore` RED con oscuramento e revoca, `StayPointExtractor`, proposte di luogo, geofence dei promemoria. | SPAZIO1; companion di CANALI |
| SPAZIO4 | `ParkingAdvisor` legato al tempo rimasto di CURA; luoghi noti come prima scelta; promemoria anticipati. | SPAZIO3; CURA2 o successive |
| SPAZIO5 (avanguardia) | Fornitori di parcheggi: elenco di una regione intera a orario fisso, filtrato in locale (nessuna chiave legata all'owner); posizione dal tachigrafo intelligente via ITS con consenso (Reg. 2016/799 App. 13, `trucker_deep.md` riga 60). | SPAZIO4; CURA7 |
| SPAZIO6 (avanguardia) | Attribuzione visita→luogo con un modello locale (alla POIFormer) sopra le soste deterministiche; adottata solo se batte le soglie su tracce reali etichettate dall'owner. | SPAZIO3 |

## 10. Cose da verificare prima del piano

1. Chiave di cifratura a riposo per i depositi SPAZIO: DPAPI utente o chiave sigillata nel TPM come VER §8.2, **da verificare**.
2. Se MU-38 introduce già un tipo per le classi TLP nel codice: riusarlo invece di `TlpClass` (oggi `ref.ps1` non trova `SensitivityLabel`).
3. Regole Android per servizio `location` e posizione in background sul telefono dell'owner (14 verificato, successive **da verificare**).
4. Valori di partenza delle soste (150 m, 10 min) su tracce reali di camion: aree di servizio grandi possono richiedere un raggio maggiore.
5. Fornitori di parcheggi (SNAP, TransParking, Truckfly): elenco per regione senza account? **da verificare**.
6. Zona «posizione e luoghi» (SZ-S10): va aggiunta alla tabella di VER §7.2 nel ramo CASA; finché manca, la fase SPAZIO3 non parte.
7. SPAZIO legge l'orologio da RICORRENZE (`IOwnerClock`, C13) e lascia a OBLIO (`SalienceStore`, C3) il peso dei
   luoghi vecchi.
8. VER §8.1 (`2026-11-01-verifica-owner-design.md:155`) da estendere con il compartimento «Persone e date» (C11).
9. Se i geofence di Google Play services mandano coordinate fuori dal telefono: **da verificare**; altrimenti il
   servizio in primo piano confronta i punti con l'elenco locale.

## 11. Punti aperti per l'owner

| Id | Domanda | Opzioni | Risposta prevista | p |
|---|---|---|---|---|
| SZ-Q1 (= MAPPA MP-Q3) | Carlo può usare il GPS del telefono? | **A**: solo posizioni dichiarate; la companion non chiede il permesso. **B**: GPS concesso per viaggio, giornata o continuo, revocabile, con notifica e stato nel pannello; casa e famiglia nel caveau, altri luoghi in un deposito cifrato proprio, traccia RED solo locale. | **B**, per l'uso in viaggio. | 0,60 |
| SZ-Q2 | La traccia GPS grezza scade? | **A** (default, C18): no, come l'archivio, RED, cifrata, mai in un prompt; «dimentica» oscura. **B**: 90 giorni (come Google Timeline): restano soste e tragitti, punti cancellati per chiave distrutta, atto in audit; eccezione dichiarata ad ARC R1. | **A**: regola dell'owner «mai cancellare». | 0,60 |
| SZ-Q3 | Le proposte di parcheggio possono usare fornitori esterni? | **A**: solo luoghi usati o dichiarati dall'owner. **B**: anche fornitori esterni, con l'elenco di una regione intera filtrato in locale, senza mandare la posizione (SPAZIO5). | **B**, per i furti in aree non protette. | 0,70 |
| SZ-Q4 | La concessione di partenza è per viaggio o continua? | **A**: per viaggio (scade a fine viaggio o a mezzanotte). **B**: continua finché non la revoca, con promemoria mensile. | **A** all'inizio, poi B con la fiducia (FIDUCIA). | 0,55 |
| SZ-Q5 | Al cloud alias di luogo (nuovi a ogni richiesta) e fasce di 15 minuti? Declassamento AMBER→GREEN per atto dell'owner (MU-38). | **A**: no, tutto sul modello locale. **B**: sì, atto firmato nel pannello, revocabile, mai nomi o coordinate. | **B**: il locale da solo pianifica male. | 0,55 |

## 12. Approvazione

(vuota: la compila l'owner)

## Fonti esterne

| Fonte | Anno | Decisione che sostiene |
|---|---|---|
| Android Developers, *Foreground service types are required* (Android 14): tipo `location`, `FOREGROUND_SERVICE_LOCATION`, `ACCESS_BACKGROUND_LOCATION` | 2023 | SZD8, SZD9, SZ-S1 |
| EDPB, *Guidelines 01/2025 on Pseudonymisation* (adottate il 16 gen. 2025) | 2025 | SZD7, SZ-10, SZ-13: alias verso il cloud, segreto locale |
| TAPA EMEA, dati furti marzo 2026 (Italia 867 casi), riportati in `trucker_deep.md` riga 160-165 | 2026 | SZD5, SZ-Q3: preferire aree certificate |
| Michelin, *Truckfly* modalità GPS camion (4 ago. 2025), in `trucker_deep.md` riga 17 | 2025 | SZD2: la navigazione resta alle app specializzate |
| Geotab, *Truck parking: normativa e soluzioni* (13 ott. 2025), in `trucker_deep.md` riga 171 | 2025 | SZD5, SPAZIO5: aree SSTPA distribuite male |
| de Montjoye e altri, *Unique in the Crowd* (Sci. Rep.), contesto, fuori dal periodo 2023-2026 | 2013 | RK1, SZD7: 4 punti bastano a identificare il 95% delle persone |
| Android Developers, *Create and monitor geofences* | 2024 | Promemoria legati a un luogo |
| Google, Maps Timeline sul dispositivo (backup E2E, auto-cancellazione di default a 3 mesi) | 2024 | SZD7, SZ-Q2 B |
| Saxena e altri, *POIFormer*, arXiv 2507.09137 | 2025 | SZD3, SPAZIO6: visite ai luoghi sotto rumore GPS |
| Siampou e altri, *ME-POIs*, arXiv 2601.21149 | 2026 | SZD3: embedding di luoghi dalla mobilità |
| *DeepStay*, arXiv 2306.06068 | 2023 | SZD3: regioni di sosta debolmente supervisionate |
| Kennedy e altri, *Staypoint Detection from Noisy Trajectory Data*, arXiv 2607.19312 (16 dataset, 9 algoritmi; verificata il 2026-11-02) | 2026 | SZD3: soglie da tarare su tracce reali (§10.4) |

## Storico

- 2026-11-02 — prima stesura (run cloud SPAZIO-SPEC1, base `task/UMANO-BASE` `c6a1d4aa`): decisioni D1-D10, requisiti
  SP-01..SP-15, difese SP-S1..SP-S8, punti aperti SP1-SP4; risolto il conflitto «dati nel caveau» di MP3 B della mappa
  (dati in un deposito proprio, caveau solo credenziali) e portato in §11 il conflitto con «mai cancellare» (SP2).
- 2026-11-02 — dopo la revisione indipendente (codice: approvata; sicurezza: da correggere): aggiunte SP-S9..SP-S14
  (etichetta AMBER sui turni e sul prompt cloud, zona VER e livelli per concedere, freno d'emergenza, revoca senza
  rete, cancellazione crittografica fuori dai backup, `ToString` senza coordinate), nome unico `location.track`,
  nessuna posizione ai fornitori di parcheggi, declassamento degli alias solo per atto dell'owner (SP5).
- 2026-11-02 rev. 2: allineata a UMANO-confini. Casa e famiglia nel caveau (C11, MAPPA MP-Q3 B); traccia grezza
  tenuta e oscurabile, scadenza solo SZ-Q2 B (C18); MemoryStore, non ProfileStore (C21); `IOwnerClock` (C13); soste
  come candidati PRESENZA `Place` (C20); «Promemoria legati a un luogo» (C22); prefissi SZ- (C24); stato dell'arte
  delle soste; test per SZ-01, SZ-15, SZ-S10.
- 2026-11-02: rev. 3, `Place` con `Access` da C26 e test; SZD1-SZD10; fonte soste verificata.
