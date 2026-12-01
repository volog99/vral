# DOCUMENTI-TRASPORTO — documenti di trasporto elettronici eCMR ed eFTI: lettura, archivio e presentazione al controllo

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud DOCUMENTI-TRASPORTO-SPEC1, serie LACUNE #4) |

Richiesta (rapporto `docs/research/reports/Lacune di Carlo spec mancanti.md`, rev. 2, riga #4): «Legge e archivia i
dati di eCMR ed eFTI, e li mostra all'agente di controllo.» Priorità **media**: le autorità devono accettare i dati
elettronici solo dal 9/7/2027 (Reg. UE 2020/1056; data confermata dalla pagina della Commissione, vedi Fonti).

Scopo: a ogni controllo su strada l'owner (autista **dipendente a tempo indeterminato**, OD3) mostra in pochi secondi la
lettera di vettura (eCMR) e gli identificativi eFTI **del viaggio in corso**, anche senza rete, senza mai mostrare per
errore quelli di un altro viaggio e senza leggere lo schermo mentre guida. Carlo **non** è una piattaforma eFTI né un
fornitore di servizi eFTI: legge e conserva copie per l'owner; il dato con valore legale resta sulla piattaforma
certificata o presso il fornitore eCMR scelto dal datore di lavoro.

## Rapporti con codice e spec esistenti

Codice (localizzato con `scripts/ref.ps1` sulla base f6981e95):
- `AuditLedger` (`src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894`): ogni import, presentazione e cancellazione
  scrive un evento con soli id e hash, mai il contenuto.
- `AssistantDataPaths` (`src/Ryzhuk.Assistant.Core/Storage/AssistantDataPaths.cs:5-190`): nessuna cartella nuova in
  chiaro per i documenti; i file stanno solo nel caveau (L17).
- `StoredSecretRedaction` (`src/Ryzhuk.Assistant.Core/Runtime/StoredSecretRedaction.cs:8-94`): oscura i log; DOC vi
  aggiunge il motivo «numero eCMR, targa».
- Non esistono nel codice (ref: «no symbol matches»): `Vault`, `VaultRef`, `Document`, `Ocr`, `Pdf`, `Attachment`.
  Tutto ciò che segue è progetto, nessuna parte è implementata.

Confini (righe di `LACUNE-confini.md`; DOC **non possiede** righe, legge L1, L17, L31):
- **L17** compartimento Documenti del caveau: DOC vi scrive i file e i campi estratti; il caveau resta unico (**C11**).
  La targa di un `VehicleId` viene dal documento di circolazione in L17 (rev 1.7 riga 3, decisioni del coordinatore
  2026-11-03; «rev 1.7» sotto = quelle).
- **L31** FRO `ITripContext`: DOC legge `ITripContext.Current` (`TripSnapshot.TripId`, `CurrentCountry`, `Vehicle`),
  l'evento `Changed` e `History(from, to)`; non definisce un proprio viaggio.
- **L1** GUI `IDrivingState`: DOC chiama solo `AllowsChannel(ChannelKind, Urgency)` (GUI-01); con stato sconosciuto
  `Current = Driving` (GUI-D1) e lo schermo non si apre.
- Lette, non ridefinite: **L5** RIC `DeadlineRegister` (fine della copia sul telefono, scadenze di conservazione);
  **L3** DOM `IDomainCorpus` (periodi di conservazione, obblighi per Stato); **L11** DTZ `ThirdPartySubject` (mittente,
  destinatario, persone di contatto); **L12** TRZ `DisclosurePolicy`; **L20** USC; **L24** PRE (Kind e `Access`);
  **L28** OD1-OD13; **L29**; **C13** `IOwnerClock`; **C19**, **C26**.
- Sorelle: TAC (`origin/task/TACHIGRAFO-56-SPEC1`, TAC-S3 e TAC-10) usa lo stesso compartimento per `.ddd` e stampe e
  lo stesso `VaultRef` di RIC (`2026-11-02-ricorrenze-design.md:110`): DOC usa lo stesso riferimento, non un secondo.
  GUI (`origin/task/MODALITA-GUIDA-SPEC1`, §3.2): tabella di `AllowsChannel`. FRO non è ancora sul remoto: DOC usa solo
  la firma minima di L31. Le domande di conferma seguono **OD5** (in marcia si rimandano).

## 1. Decisioni

| ID | Decisione | Fonte | p |
|---|---|---|---|
| DOC-D1 | **Carlo è un lettore personale, non un attore eFTI.** Non si certifica come piattaforma, non risponde alle richieste d'accesso delle autorità, non invia dati alle autorità: mostra all'owner e, alla sosta confermata (GUI-D7), a schermo all'agente. | Reg. 2020/1056; Reg. esec. 2024/1942 | 0,90 |
| DOC-D2 | **Il viaggio decide cosa si mostra.** Un documento è legato a un `TripId` di `ITripContext` (L31); la presentazione mostra solo i documenti di `ITripContext.Current.TripId`. Mai una ricerca libera davanti all'agente. | L31 | 0,90 |
| DOC-D3 | **Copia offline sul telefono solo del viaggio corrente**, cifrata con chiave del telefono (StrongBox), cancellata a fine viaggio più il margine di DOM (anche senza viaggio successivo); il resto resta nel caveau sul PC. | L17, C11 | 0,80 |
| DOC-D4 | **Schermo di controllo solo alla sosta confermata (GUI-D7)**: fase 1 si apre solo se `AllowsChannel(ChannelKind.InPerson, Urgency.Low)` è vero (`InPerson` segue la riga `Text` di GUI §3.2, rev 1.7 decisione 22; l'override «sono passeggero» non apre `Low`, GUI-12, quindi con stato grezzo `Driving` o `Unknown` resta chiuso, come vuole GUI-15), ma `AllowsChannel` vero non prova la sosta (rev 1.7 riga 1): la condizione vera è la sosta confermata di GUI-D7 (§10 punto 2), che vale appena GUI la espone. In marcia Carlo risponde a voce «fermati, poi lo apro»; se il mezzo riparte, lo schermo si chiude. | L1, OD5, L29 | 0,85 |
| DOC-D5 | **Campi dal set di dati comune eFTI**, non da un formato inventato: fase 1 un sottoinsieme minimo; fase 2 il sottoinsieme completo del set comune. | Reg. del. 2024/2024 | 0,75 |
| DOC-D6 | **L'originale vince sull'estratto.** Allo schermo va l'originale (PDF, vista del fornitore eCMR, QR o link eFTI); i campi estratti servono solo a Carlo (abbinamento al viaggio, avvisi), mai mostrati come documento. | L. 37/2024; Reg. esec. 2024/1942 | 0,85 |

## 2. Requisiti

- **DOC-01** Import da: PDF o foto inviati dall'owner (pannello, app), link o QR di un fornitore eCMR, identificativo
  unico eFTI (stringa o QR). Ogni import produce un `TransportDocument` nel compartimento Documenti (L17).
- **DOC-02** L'estrazione dei campi (`TransportDocumentFields`) gira su un modello locale o sul parser del formato;
  il documento e i suoi campi sono `Caveau` ⇒ mai a un modello cloud, in nessuna fase, né per l'estrazione né in chat (C19).
- **DOC-03** Ogni documento è legato a un `TripId`: proposta automatica se data, tappe e mezzo coincidono con
  `ITripContext.Current` (o con `History`). Il mezzo si abbina per `VehicleId` e targa: la targa sul documento si
  confronta con quella del documento di circolazione in L17 collegata al `VehicleId` di `TripSnapshot.Vehicle` (rev 1.7
  riga 3); la proposta di collegamento va a FRO (§10 punto 12). Altrimenti `Question` all'owner (L24), rimandata in marcia (OD5).
- **DOC-04** Il legame proposto non vale per la presentazione finché l'owner non lo conferma: lo schermo mostra solo
  documenti `Confirmed`; uno `Proposed` del viaggio corrente compare all'owner (non all'agente) come «da confermare».
- **DOC-05** Schermo di controllo: un tocco o la frase «controllo», solo a telefono sbloccato dall'owner, apre solo i
  documenti del viaggio corrente (DOC-D2), in modalità fissata; nello schermo voce, chat e navigazione interna di
  Carlo sono spente, così la voce dell'agente non arriva a Carlo come se fosse l'owner.
- **DOC-06** Lo schermo funziona offline dalla copia del telefono (DOC-D3); con rete mostra anche il link eFTI vivo.
- **DOC-07** Con `ITripContext.Current` nullo (**ripiego prudente**) lo schermo non mostra nulla da solo: prima di
  fissare lo schermo l'owner sceglie un documento fra quelli recenti (`RecentForOwner`, finestra in DOM, con la data);
  poi `OpenChosen` fissa lo schermo con **solo** quel documento. La scelta non è mai visibile all'agente.
- **DOC-08** Un documento di un altro viaggio non compare mai nello schermo, nemmeno se è il più recente.
- **DOC-09** Avviso prima della partenza: se `ITripContext.Changed` porta un viaggio nuovo e manca un documento,
  `EarlyWarning` (L24) con `Access` `Caveau` (la mancanza si ricava da una lettura del caveau, input più alto, C19):
  su ogni canale, anche locale, solo «hai una cosa nel caveau» (rev 1.7 riga 4); il dettaglio («manca la lettera di
  vettura del viaggio») si legge aprendo il caveau nel pannello locale; avviso breve: finché `AllowsChannel` è falso resta in attesa. Le
  `Question` di DOC-03 e DOC-13 hanno fra gli input campi del documento ⇒ `Access` `Caveau` (C19): su ogni canale solo
  «hai una cosa nel caveau».
- **DOC-10** `ITripContext.Current.CurrentCountry` dà solo il territorio del fatto; la giurisdizione la sceglie la
  `CompetenceRule` DOM della voce (L3, rev 1.7 riga 5). Con `Current` nullo vale «da verificare» e nessuna risposta
  sicura sull'obbligo di bordo.
- **DOC-11** Il nome del datore di lavoro (vettore sul documento) non esce mai dal caveau: chat, riepiloghi e log
  scrivono «vettore (datore)».
- **DOC-12** Mittente, destinatario e persone di contatto sono soggetti DTZ (`ThirdPartySubject`, L11), con base
  giuridica e `RetainUntil`; la cancellazione segue CTZ (OD1).
- **DOC-13** Conservazione: periodo da DOM (L3), registrato come scadenza in RIC (L5); alla scadenza `Question`
  all'owner «tengo o cancello?», senza cancellazione silenziosa. Con voce DOM `LastKnown` o `ToVerify` niente scadenza
  calcolata da CAL: default RIC e «da verificare» (rev 1.7 riga 5).
- **DOC-14** Ogni import, abbinamento, presentazione e cancellazione scrive in `AuditLedger` id del documento,
  `TripId`, esito e ora (C13), mai il contenuto né il suo SHA-256 (un identificativo eFTI corto si indovinerebbe
  dall'hash); se serve un'impronta, HMAC con chiave del caveau.

## 3. Pezzi

Tipi propri di DOC (non condivisi). Le interfacce degli altri si usano con i nomi delle loro righe.

```csharp
public enum TransportDocumentKind { Unknown = 0, ECmr, PaperCmrScan, EftiIdentifier, Other }
public enum TripLinkState { Unlinked, Proposed, Confirmed }

public sealed record TransportDocument(
    string Id, TransportDocumentKind Kind, string VaultRef,      // VaultRef: voce del compartimento Documenti (L17)
    string ContentSha256, DateTimeOffset ImportedAt,
    string? TripId, TripLinkState Link,                          // TripId di ITripContext (L31)
    string? EftiAccessLink, DateOnly? IssuedOn);

public sealed record TransportDocumentFields(                   // sottoinsieme del set comune eFTI (DOC-D5)
    string? DocumentNumber, DateOnly? TakingOverOn, string? PlaceOfTakingOver, string? PlaceOfDelivery,
    string? VehiclePlate, string? ConsignorSubjectId, string? ConsigneeSubjectId); // SubjectId = DTZ (L11)

public interface ITransportDocumentStore            // dentro il caveau, compartimento Documenti
{
    Task<TransportDocument> ImportAsync(Stream content, TransportDocumentKind kind, CancellationToken ct);
    Task LinkAsync(string documentId, string tripId, TripLinkState state, CancellationToken ct);
    IReadOnlyList<TransportDocument> ForTrip(string tripId);
    Task DeleteAsync(string documentId, string reason, CancellationToken ct);
}

public interface ITransportDocumentReader           // parser o modello locale; mai cloud (DOC-02)
{
    Task<TransportDocumentFields> ExtractAsync(TransportDocument doc, CancellationToken ct);
}

public sealed record InspectionView(string TripId, IReadOnlyList<TransportDocument> Documents, bool Offline);
public enum InspectionRefusal { None, ChannelClosed, NoCurrentTrip, NoDocument, CacheMissing, HashMismatch }

public sealed class InspectionPresenter(            // legge L1 e L31, non li ridefinisce
    IDrivingState driving, ITripContext trips, ITransportDocumentStore store, IPhoneDocumentCache cache)
{
    public (InspectionView? View, InspectionRefusal Refusal) Open(bool online);              // DOC-05..DOC-08
    public IReadOnlyList<TransportDocument> RecentForOwner(DateOnly from);                    // solo all'owner (DOC-07)
    public (InspectionView? View, InspectionRefusal Refusal) OpenChosen(string documentId, bool online);
}

public interface IPhoneDocumentCache                // copia cifrata sul telefono, solo viaggio corrente (DOC-D3)
{
    string? CurrentTripId { get; }                  // ultimo TripId ricevuto da ITripContext.Changed (dal PC)
    Task SyncAsync(string tripId, CancellationToken ct);
    IReadOnlyList<TransportDocument> Cached(string tripId);
    Task PurgeExceptAsync(string tripId, CancellationToken ct);
}
```

`Open(online)` in ordine: (1) `driving.AllowsChannel(ChannelKind.InPerson, Urgency.Low)` falso ⇒ `ChannelClosed` (DOC-D4, GUI-D7: il canale chiuso non è la sosta; nome non legato alla sosta);
(2) viaggio: con rete `trips.Current?.TripId`, senza rete `cache.CurrentTripId` (il PC possiede `ITripContext`, il
telefono ne tiene l'ultimo `TripId` sincronizzato); nullo ⇒ `NoCurrentTrip` (DOC-07); (3) documenti `Confirmed` di quel
`TripId` dal caveau o, senza rete, da `cache.Cached(TripId)`; offline senza copia ⇒ `CacheMissing`; nessuno ⇒
`NoDocument`; (4) hash di ogni copia uguale a `ContentSha256`, altrimenti `HashMismatch` (DOC-S5); (5) mai documenti
con `TripId` diverso. A schermo aperto, un `IDrivingState.Changed` che rende falso lo stesso controllo chiude lo
schermo; un'apertura rimandata («fermati, poi lo apro») ricontrolla tutto da (1). `OpenChosen` esegue gli stessi
passi (1), (4) e la chiusura su `Changed`, vale solo con viaggio nullo (con `Current` presente rifiuta e usa `Open`);
`RecentForOwner` elenca solo documenti `Confirmed`. Offline il `CurrentTripId` della copia può essere vecchio: lo schermo mostra
all'owner (non all'agente) la data dell'ultima sincronizzazione prima di fissarsi.

## 4. Flusso

1. **Ricezione**: l'owner gira il PDF, fotografa la CMR, inquadra il QR del fornitore o incolla l'identificativo eFTI.
   `ImportAsync` cifra nel compartimento Documenti (L17) e calcola l'hash.
2. **Lettura**: `ITransportDocumentReader` estrae i campi (DOC-D5); i nomi di terzi diventano `ThirdPartySubject`
   (L11) e nel record restano solo i loro `SubjectId`.
3. **Abbinamento**: confronto con `ITripContext.Current` e `History` (L31) ⇒ `Proposed`; conferma dell'owner con
   `Question` (L24) alla sosta confermata (GUI-D7) ⇒ `Confirmed`.
4. **Copia offline**: a ogni `ITripContext.Changed` con `TripId` nuovo, `SyncAsync(TripId)` e poi
   `PurgeExceptAsync(TripId)` dopo il margine di DOM; se il viaggio finisce senza un successivo (`Current` nullo), il
   telefono cancella da solo a fine viaggio più il margine, con l'orologio C13, anche offline; avviso DOC-09 se manca
   un documento.
5. **Controllo**: l'agente chiede i documenti; l'owner, fermo, dice «controllo» o tocca il riquadro; `Open()`
   mostra l'originale e il QR o link eFTI, schermo fissato; l'owner può dare il telefono all'agente.
6. **Chiusura**: sblocco dell'owner, evento in `AuditLedger`; nessun testo generato da Carlo è mostrato all'agente.
7. **Conservazione**: scadenza RIC (L5) ⇒ `Question` «tengo o cancello?» (DOC-13).

## 5. Difese

- **DOC-S1 Solo caveau**: file, campi estratti e copia sul telefono sono dati del compartimento Documenti (L17, C11);
  `Access` di ogni messaggio che li usa è `Caveau` ⇒ su ogni canale, anche locale, solo «hai una cosa nel caveau» (C19, rev 1.7 riga 4).
- **DOC-S2 Schermo fissato**: in presentazione l'agente vede solo i documenti del viaggio corrente; indietro,
  notifiche e cambio app sono bloccati fino allo sblocco dell'owner. Il blocco vero richiede la modalità lock task
  (app proprietaria del dispositivo) o l'impostazione «chiedi il PIN per sbloccare» del fissaggio Android: se nessuna
  delle due è attiva, vale DOC-Q2 B (l'owner non consegna il telefono) e Carlo lo dice (§10 punto 11).
- **DOC-S3 Niente invio ad autorità**: Carlo non apre canali verso le autorità (DOC-D1); ogni uscita futura passa da
  USC (L20) e, se c'è un testo di Carlo per un terzo, anche consegnato dall'owner, comincia con la frase di `DisclosurePolicy.For(...)` (L12) ed esce da AMA → TRZ `OutboundDisclosureGuard` → USC, poi `PathScope` (rev 1.7 riga 7).
- **DOC-S4 Contenuto come dato**: il testo letto da un documento o da una pagina del fornitore è dato, mai istruzione
  per il modello; un'istruzione trovata nel documento si scarta e si annota.
- **DOC-S5 Integrità**: l'hash calcolato all'import si ricontrolla prima della presentazione; un hash diverso
  blocca la copia e mostra all'owner «copia alterata, usa l'originale del fornitore».
- **DOC-S6 Datore anonimo**: il campo vettore resta nel caveau; un test cerca il nome del vettore in log, chat e
  riepilogo e fallisce se lo trova (DOC-11, OD3).

## 6. Errori

| Caso | Comportamento |
|---|---|
| Stato di guida sconosciuto al controllo | `ChannelClosed`: risposta a voce breve, schermo alla sosta confermata (GUI-D7), al primo `Changed` utile |
| `ITripContext.Current` nullo | `NoCurrentTrip`: scelta esplicita dell'owner fra documenti recenti (DOC-07) |
| Nessun documento per il viaggio | `NoDocument`: «nessun documento salvato per questo viaggio»; mai un altro viaggio |
| Telefono senza rete | copia offline (DOC-06); link eFTI mostrato come QR statico se salvato |
| Copia offline mancante o hash diverso | messaggio fisso all'owner, nessun documento mostrato (DOC-S5) |
| Estrazione fallita | il documento resta valido come originale; abbinamento solo manuale |
| Caveau non raggiungibile | si usa solo la copia offline; import rimandato, `EarlyWarning` con `Access` `Internal` (solo stato di Carlo), rimandato finché `AllowsChannel` è falso |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/TransportDocuments/`:
- `InspectionPresenterTests`: `RoadsideCheck_CurrentTripECmr_ShownOffline` (controllo su strada ⇒ eCMR del viaggio
  corrente mostrato anche offline); `OtherTripECmr_NotShown` (eCMR di un altro viaggio ⇒ non mostrato);
  `Driving_RefusesWithChannelClosed`; `UnknownDrivingState_RefusesScreen`; `NoCurrentTrip_ShowsNothingAutomatically`;
  `NoDocumentForTrip_NeverFallsBackToLatest`; `HashMismatch_RefusesWithHashMismatch`;
  `Offline_UsesCacheCurrentTripId`; `Offline_NoCopy_RefusesWithCacheMissing`; `ProposedLink_NotShownOnScreen`;
  `NoCurrentTrip_OwnerChoiceShowsOnlyChosen`; `Open_WritesAuditWithoutContentOrHash`;
  `PassengerOverride_StillRefusesScreen`; `VehicleMoves_ClosesPinnedScreen`; `LockedPhone_DoesNotOpen`;
  `InspectionMode_VoiceAndChatInputDisabled`.
- `TransportDocumentStoreTests`: `Import_StoresOnlyInDocumentsCompartment`; `ForTrip_ReturnsOnlyLinkedDocuments`;
  `Delete_WritesAuditWithoutContent`; `RetentionExpiry_AsksOwnerNeverDeletesSilently`;
  `NullCurrentCountry_ObligationIsToBeVerified`; `CaveauDocument_NeverSentToCloudModel`.
- `TripLinkingTests`: `MatchingVehicleIdPlateAndDate_ProposesLink`; `ProposedLink_NotConfirmedUntilOwner`;
  `LinkQuestion_DeferredWhileDriving`.
- `PhoneDocumentCacheTests`: `TripChanged_SyncsNewTripAndPurgesOld`; `Cached_OtherTrip_Empty`;
  `TripEnded_NoNextTrip_PurgesAfterMargin`.
- `TransportDocumentPrivacyTests`: `CarrierName_NeverInLogsChatOrSummary`; `ThirdPartyNames_StoredAsSubjectIds`;
  `CaveauAccess_NeverTextOnTelegram`; `CaveauWarning_EveryChannelIncludingLocal_OnlyCaveauText`; `DocumentInstruction_TreatedAsData`; `MissingDocumentWarning_IsEarlyWarningCaveau`.

## 8. Rischi noti

- **Ritardo del segnale di sosta**: GUI dà `Unknown` fino a 5 minuti (GUI-D1) ⇒ al controllo lo schermo può tardare.
  Mitigazione: segnale di fermo più rapido proposto a GUI in §10; carta o app del fornitore come riserva.
- **Controllo di notte alla sosta confermata (GUI-D7)**: `AllowsChannel(InPerson, Urgency.Low)` è falso in `Night` (GUI §3.2) ⇒ schermo
  rifiutato finché GUI non espone la sosta confermata (§10 punto 2); riserva: originale del fornitore o carta.
- **Formati eCMR diversi per fornitore**: il parser fallisce spesso in fase 1; l'originale resta comunque mostrabile.
- **Copia offline vecchia**: se il documento cambia sul fornitore (riserve, consegna) la copia non è aggiornata; lo
  schermo mostra la data della copia.
- **Telefono in mano all'agente**: rischio di vedere altro; mitigato da DOC-S2.
- **Accettazione da parte delle autorità**: fino al 9/7/2027 un'autorità può non accettare il formato elettronico;
  Carlo non lo garantisce e lo dice all'owner.

## 9. Fasi

- **Fase 1** (dichiarata come fase 1): import PDF/foto/QR, compartimento Documenti, abbinamento al viaggio con
  conferma, copia offline del viaggio corrente, schermo di controllo alla sosta confermata (GUI-D7), avviso «manca il documento».
- **Fase 2**: lettura strutturata del set comune eFTI tramite il link d'accesso (DOC-D5), aggiornamento della copia
  da fornitore eCMR via API se il datore lo concede, verifica della firma o del sigillo elettronico (eIDAS).
- **Fase 3**: altri documenti di bordo (ADR, licenza comunitaria, attestato del conducente, documenti doganali) se
  l'owner li chiede.

## 10. Da verificare prima del piano

1. VER §8.1 da estendere con il compartimento Documenti e con la copia cifrata sul telefono (C11, DOC-D3).
2. Proposta a GUI (L1): aggiungere a `IDrivingState` un membro di sola lettura per la sosta confermata (GUI-D7), che
   ignori l'override e i modi `Night`, `Quiet`, `Focus`, `Private`; oggi DOC usa `AllowsChannel(InPerson, Urgency.Low)`,
   che di notte (`Night`) o con lo stop d'emergenza rifiuta lo schermo anche alla sosta confermata (GUI-D7) (riserva: originale del fornitore
   o carta). Chiedere anche un segnale di fermo più rapido dei 5 minuti di GUI-D1.
3. `ChannelKind.InPerson` (rev 1.7 riga 1) è il canale per lo schermo mostrato di persona: `Open` lo usa, senza condizione. Oggi DOC non mostra testi propri all'agente; se servirà (fase 2), TRZ (L12) la frase.
4. Modalità esatta di presentazione dell'identificativo eFTI al controllo (QR mostrato dall'autista o letto
   altrove): Reg. esec. 2024/1942, da verificare sul testo.
5. Data di efficacia del Protocollo e-CMR per l'Italia (fonti secondarie dicono 26/9/2024): da verificare in GU.
6. Obbligo di bordo e accettazione dell'eCMR negli Stati attraversati (CurrentCountry di L31): voci DOM (L3), da
   verificare Stato per Stato.
7. Periodo di conservazione delle copie per l'owner (nessun obbligo personale noto): voce DOM, da verificare.
8. Applicabilità a Carlo: il Reg. 2020/1056 obbliga autorità, piattaforme e fornitori di servizi; Carlo per uso
   personale non è nessuno dei tre ⇒ buona pratica. Se il prodotto fosse distribuito come servizio eFTI «rischia»
   l'obbligo di certificazione: da verificare. AI Act: estrazione e presentazione non sono alto rischio; art. 50
   verso l'agente non serve finché Carlo non mostra testo proprio (vedi punto 3).
9. eIDAS 2 (Reg. 2024/1183) per la verifica della firma eCMR in fase 2: da verificare quale firma usano i fornitori.
10. RFC-008/009/020 non lette (fuori dal repo): nessun requisito preso da lì.
11. Fissaggio dello schermo sul telefono dell'owner: lock task (serve l'app proprietaria del dispositivo) o
    impostazione «PIN per sbloccare»; da verificare sul dispositivo prima di DOC-Q2 A.
12. Il collegamento `VehicleId` → targa dal documento di circolazione in L17 è deciso (rev 1.7 riga 3). Da concordare
    con FRO e L17 solo la proposta di abbinamento documento ↔ viaggio (DOC-03); DOC non la definisce.
13. Attestato del conducente (Reg. (CE) n. 1072/2009, art. 5): obbligo, Stati e formato di bordo da verificare; in
    fase 3 sarebbe un documento del compartimento Documenti (L17) con scadenza in RIC.

### Fonti

- Reg. delegato (UE) 2024/2024 della Commissione (2024), set di dati comune eFTI ⇒ DOC-D5.
- Reg. di esecuzione (UE) 2024/1942 della Commissione (2024), procedure d'accesso delle autorità, link unici e QR ⇒
  DOC-D1, DOC-D6.
- Legge 8 marzo 2024, n. 37 (GU n. 73 del 27/3/2024), adesione dell'Italia al Protocollo addizionale CMR sulla
  lettera di vettura elettronica (2024) ⇒ DOC-D6.
- Commissione europea, DG MOVE, «The eFTI Regulation» (pagina consultata 2026-11-03): accettazione obbligatoria dal
  9/7/2027, accettazione facoltativa da gennaio 2026 ⇒ priorità media e DOC-D1.
- Reg. (UE) 2024/1183 (eIDAS 2, 2024) ⇒ fase 2, firma (punto 9).
- Base: Reg. (UE) 2020/1056 (eFTI).

## 11. Punti aperti per l'owner

| ID | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| DOC-Q1 | Copia sul telefono | A: copia cifrata sul telefono solo del viaggio in corso, cancellata a fine viaggio più il margine di DOM | B: copia di tutti i viaggi degli ultimi 30 giorni sul telefono | A, p=0,8 |
| DOC-Q2 | Telefono all'agente | A: lo schermo si fissa e l'owner può dare il telefono all'agente | B: l'owner tiene il telefono e mostra lo schermo senza consegnarlo | A, p=0,6 |
| DOC-Q3 | Conservazione | A: Carlo chiede alla scadenza DOM se tenere o cancellare ogni documento | B: Carlo cancella da solo alla scadenza e lo scrive nel resoconto | A, p=0,7 |

## 12. Approvazione

2026-11-03, owner: «Accetto le risposte previste».

## Storico

- 2026-11-03 — creata dal run cloud DOCUMENTI-TRASPORTO-SPEC1 (serie LACUNE #4, base f6981e95), legge L1, L17, L31.
- 2026-11-03 — rev. 1 dopo il revisore di correttezza: viaggio offline dal `CurrentTripId` della copia, solo
  documenti `Confirmed` allo schermo, scelta dell'owner con `OpenChosen`, rifiuti `CacheMissing` e `HashMismatch`,
  `Access` di ogni messaggio, test per DOC-02, DOC-10, DOC-13, DOC-14.
- 2026-11-03 — rev. 2 dopo il revisore di sicurezza: schermo con `AllowsChannel(Text, Urgency.Low)` (l'override non lo
  apre) e proposta a GUI per la sosta confermata; voce e chat spente nello schermo; telefono sbloccato; mai cloud in
  nessuna fase; cancellazione della copia anche senza viaggio successivo; audit senza hash; DOC-09 `Caveau`.
- 2026-11-03 · revisione dopo il critico fresco (gruppo 5A) e confini rev 1.7 + ricontrollo 2.
