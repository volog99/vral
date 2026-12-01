# EMERGENZA-ESTERO — incidente o malore in un altro Stato

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | approvata | Carlo (run cloud EMERGENZA-ESTERO-SPEC1) |

Prefisso `EME`. Riga #12 del rapporto «Lacune di Carlo spec mancanti» (priorità media: «evento raro, ma critico»;
fonti indicate come da trovare). Spec nuova, senza madre. Possiede la riga **L30** dei confini (`ITranslator`, uno solo);
legge L11, L15, L24, L31, L35. Quando l'owner ha un incidente o un malore fuori dall'Italia, Carlo gli mette davanti
in pochi secondi: numeri d'emergenza dello Stato in cui si trova, frasi pronte nella lingua del posto, consolato,
passi per l'assicurazione e guida alla constatazione amichevole europea. Carlo prepara e mostra: non chiama, non firma.

## Rapporti con codice e spec esistenti

| Pezzo | Proprietario (riga) | Uso in EME |
|---|---|---|
| Traduzione | **EME `ITranslator` (L30)** | Definita qui in §3 con la firma minima completa; MUL, LEG e INS la usano, non ne fanno una propria. |
| Stato corrente | FRO `ITripContext` (L31) | `ITripContext.Current.CurrentCountry` dà la giurisdizione; `History(from, to)` serve al ripiego (EME-04). |
| Valori legali e numeri | DOM `IDomainCorpus` (L3) | Numeri d'emergenza, consolato, termini di denuncia: `Get(key, jurisdiction, on)`; nessun numero nel codice. |
| Crisi | EQU D10 `CrisisRouter` (L15), esteso da CRI | L15: «EME possiede incidenti e malori all'estero e chiama `CrisisRouter` per la parte psicologica». EME non scrive frasi di crisi. |
| Avvisi urgenti | GUI `ISafetyAlertLane` (L35) | L35: «Solo STP, EME, CRI e DIV vi scrivono»; EME scrive `SafetyAlert(AlertSource.Eme, …)` a testo fisso, mai azioni. |
| Messaggi all'owner | PRE (L24) | Kind esistenti: `Care` (salute), `Question` (consensi), `EarlyWarning` (termine assicurativo). Nessun Kind nuovo. |
| Dati di terzi | DTZ `ThirdPartySubject` (L11) | Controparte dell'incidente, testimoni e contatti d'emergenza sono soggetti DTZ; L11: «contatti d'emergenza (EME) sono soggetti DTZ». |
| Trasparenza verso terzi | TRZ `DisclosurePolicy` (L12) | Ogni testo a un terzo apre con `DisclosurePolicy.For(Audience, ChannelKind)`; catena d'uscita L12. |
| Uscita | USC (L20), estende CAN `EgressSanitizer` | Nessun canale d'uscita proprio. |
| Scadenze | RIC `DeadlineRegister` (L5) | Il termine di denuncia del sinistro si iscrive lì. |
| Stato di guida | GUI `IDrivingState` (L1) | `AllowsChannel` e `Changed`; `ChannelKind.InPerson` (rev 1.7). |
| Sensori | SEN (L14) | EME non accende microfono o camera da sé. |

Codice verificato con `scripts/ref.ps1` (base f6981e95):
- `CapabilityEmergencyStop` → `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityEmergencyStop.cs:3-63`: è lo stop delle
  capacità (STP, L10), non un'emergenza dell'owner; EME non lo usa né lo rinomina.
- `EgressSanitizer` → `src/Ryzhuk.Assistant.Core/Security/Egress/EgressSanitizer.cs:11-559`: base di USC (L20).
- `StrongModelGateway` → `src/Ryzhuk.Assistant.Core/Chat/StrongModelGateway.cs:15-232`: le traduzioni via modello
  passano da qui (budget, approvazioni, audit), non da un client nuovo.
- `CrisisRouter`, `ITranslator`: nessun simbolo («ref: no symbol matches»): sono ancora spec, non codice.

## 1. Decisioni

| ID | Decisione | Fonte | p |
|---|---|---|---|
| EME-D1 | **Frasario prima, traduzione libera dopo.** Le frasi critiche (chiedere aiuto, descrivere il malore, dire dove si è, «non parlo la lingua») vengono da un frasario versionato, offline, con fonte e data di verifica; `ITranslator` serve solo per testo libero. Senza traduzione disponibile Carlo mostra all'owner le frasi pronte candidate (italiano e lingua del posto) e l'owner sceglie: mai una frase inventata né sostituita in silenzio. Rischio dichiarato: in fase 1 parte del frasario è `MachineMade` (§10 punto 7). | Studi 2025-2026 sulla traduzione automatica in pronto soccorso (F5, titoli da verificare): testo originale a fianco, avviso, niente traduzione automatica per comunicazioni ad alto rischio | 0,85 |
| EME-D2 | **Numeri solo dal corpus, per lo Stato corrente.** `IDomainCorpus.Get("emergency.<servizio>", CurrentCountry, oggi)`; `Expired`/`Missing` ⇒ «da verificare» accanto al numero di riserva del frasario (112, dato versionato, non codice). | COM(2024) 575 (relazione 112, 2024); L3 | 0,85 |
| EME-D3 | **Carlo prepara, l'owner agisce.** Fase 1: nessuna chiamata, nessun SMS a soccorsi o autorità partiti da Carlo; nessuna firma della constatazione. Il telefono (SOS) e l'eCall del veicolo restano i canali di chiamata; EME non li duplica. | Reg. delegato (UE) 2025/1871 (eCall, 2025; numero da verificare, F2); C25 | 0,80 |
| EME-D4 | **Malore: due binari.** Il turno dell'owner passa prima da `CrisisRouter` (L15, EQ-S8); la parte fisica (numeri, frasi, posizione da dire) è di EME. In marcia, un solo avviso L35 a testo fisso. | L15, L35, OD5 | 0,85 |
| EME-D5 | **Lingue fisse per destinatario.** All'owner solo italiano (L30); a terzi e autorità nella lingua del destinatario, con l'avviso «traduzione automatica» e il testo italiano a fianco per l'owner. | L30; AI Act art. 50 (2024) | 0,90 |
| EME-D6 | **Controparte = terzo.** Nome, targa, assicurazione e foto dei documenti dell'altra parte sono dati DTZ (L11), nel caveau, mai su un modello cloud. | L11; GDPR art. 6(1)(f) e 9 | 0,85 |
| EME-D7 | **Constatazione guidata, mai compilata al posto dell'owner.** Carlo spiega ogni casella in italiano, traduce le domande dell'altra parte e ricorda «non firmare ciò che non capisci»; la scelta delle caselle e la firma restano dell'owner. | Reg. IVASS 56/2025 (CAI anche digitale); modulo europeo uguale in tutti gli Stati (§10) | 0,80 |

## 2. Requisiti

- EME-01 Apertura di un caso: dall'owner (voce o conversazione «ho avuto un incidente», «sto male») o dal pulsante
  Emergenza del pannello. Ogni apertura crea un `EmergencyCase` (kind P11 `emergency_case`, L23) con `Access`
  `Confidential`, `Caveau` se contiene dati di salute (C11, C19). Compartimenti del caveau: «Salute e benessere» per
  il malore, «Persone e date» per controparte e contatti (C11; §10 punto 12).
- EME-02 Il piano (`EmergencyPlan`) è pronto in meno di 2 s e **senza rete**: frasario e copia locale del corpus.
  La rete migliora il piano (traduzione libera, voci DOM aggiornate), non lo condiziona.
- EME-03 Lo Stato viene da `ITripContext.Current.CurrentCountry` (L31); la lingua del posto da DOM
  (`language.emergency`, per giurisdizione, anche ISO 3166-2 per le regioni bilingui).
- EME-04 Ripiego prudente con `Current` nullo: ultimo Stato di `History(oggi-1, oggi)`, marcato «Stato presunto»;
  se manca anche quello, numero di riserva del frasario (112, valido nell'Unione secondo COM(2024) 575) e frasi in
  inglese, con la domanda «In che Stato sei?» solo alla sosta confermata (GUI-D7).
- EME-05 Numeri: per ogni servizio (`general`, `police`, `medical`, `fire`, `roadside`) una riga con valore, fonte e
  stato `Found`/`Expired`/`Missing` di `DomainLookup`; mai un numero detto come sicuro se lo stato non è `Found`.
- EME-06 Frasario: ogni `PhraseCard` ha testo nella lingua del posto, testo italiano, pronuncia approssimata, fonte,
  `VerifiedOn` e `MachineMade`; una frase senza verifica umana è mostrata con «traduzione automatica non verificata».
- EME-07 Malore: il testo dell'owner va a `CrisisRouter` prima di ogni altra logica EME (EQ-S8); se scatta, la
  risposta costante di EQU/CRI esce per prima e EME aggiunge solo numeri e frasi fisiche.
- EME-08 In marcia (`AllowsChannel(ChannelKind.Text, Urgency.Critical)` falso) EME scrive un solo
  `SafetyAlert(AlertSource.Eme, Severity.Critical, <testo>, now + 10 min)`, con il testo fisso italiano della frase
  `alert.driving` del frasario («Accosta in sicurezza e chiama il 112.»: dato versionato, non letterale nel codice,
  EME-S1); senza strada né ora (C26), nessuna azione, approvazione o link (L35). Dopo l'avviso il caso resta `Open`: su
  `IDrivingState.Changed` alla sosta confermata (GUI-D7, dopo `StopConfirmMinutes`; rev 1.7 L1) il piano completo si
  apre da solo.
- EME-09 Voce di Carlo all'owner sempre in italiano (L30), con termini tecnici in inglese ammessi; nessuna risposta
  all'owner nella lingua del posto, nemmeno se l'owner la usa per prova.
- EME-10 Testo per un terzo (soccorritore, polizia, controparte, struttura sanitaria): catena L12 in quest'ordine:
  AMA `IManipulationGuard.Check` (L13) → `ITranslator.TranslateAsync` → TRZ `OutboundDisclosureGuard` sulla frase
  di `DisclosurePolicy.For(Audience, ChannelKind)` in apertura → USC (L20); se USC cambia il testo, la guardia TRZ si
  riesegue (L12). Il terzo vede l'avviso «traduzione automatica» nella sua lingua; l'owner vede il testo italiano a
  fianco. Vale anche per le frasi pronte mostrate a un soccorritore: la scheda composta apre con la frase di
  `DisclosurePolicy.For(Audience.ThirdParty, ChannelKind.InPerson)` per il soccorritore (schermo di persona, rev 1.7 L1; `Audience.Authority` per i servizi pubblici) e passa la stessa catena
  (locale, senza modello), comprese quelle `MachineMade`.
- EME-11 Ogni traduzione porta un `AccessClass` (§3): il testo libero eredita l'`Access` del caso, i testi con dati
  della controparte almeno `Confidential`. `Access` ≥ `Confidential` o sconosciuto ⇒ solo modello locale; senza modello
  locale ⇒ frase pronta scelta dall'owner (EME-D1), mai un modello cloud (C19). La regola sta in `ModelTranslator`,
  non nei chiamanti: MUL, LEG e INS la ereditano. I chiamanti passano sempre `access` (rev 1.7 L30). Le candidate
  del frasario escono solo con `TranslationUse.EmergencyPhrase`; negli altri usi `Fallback` con lista vuota e
  `Notice` «traduzione non disponibile».
- EME-12 Consolato: `consular.<Stato>` e Unità di Crisi della Farnesina da DOM (L3), con orari e fonte; Carlo
  mostra i contatti, non scrive al consolato in fase 1.
- EME-13 Assicurazione: passi da DOM (`insurance.claim.steps`, giurisdizione `IT` e Stato del sinistro); il termine
  di denuncia, se `Found`, si iscrive in RIC `DeadlineRegister` (L5) calcolato da CAL (L4); l'avviso relativo è un
  `EarlyWarning` (L24) con `Access` `Confidential` (mai Telegram né modello cloud, C19).
- EME-14 Constatazione amichevole: `AccidentStatementGuide` mostra le sezioni del modulo europeo con spiegazione
  italiana; i campi si riempiono solo con ciò che dice l'owner; la bozza resta nel caveau; la firma è dell'owner. La constatazione che arriva a un terzo, anche consegnata
  dall'owner, apre con la frase di `DisclosurePolicy.For(Audience.ThirdParty, ChannelKind.Letter)` ed esce da AMA →
  TRZ `OutboundDisclosureGuard` → USC, poi `PathScope` (rev 1.7 L12/L20).
- EME-15 Controparte e testimoni: ogni persona diventa un `ThirdPartySubject` (L11) con ruolo `AccidentCounterparty` o `Witness` (DTZ,
  rev 1.7 L11), base giuridica e `UseContext`; incidente col mezzo di lavoro ⇒ `Mixed` (OD3: dipendente a tempo indeterminato).
- EME-16 Contatti d'emergenza dell'owner: soggetti DTZ con ruolo `EmergencyContact` (L11). L'avviso a loro è una
  bozza italiana con il testo tradotto nella lingua del contatto (catena EME-10, `Access` del caso), mostrata solo sul
  pannello locale e mai su Telegram, che in fase 1 l'owner invia dal proprio telefono
  (EME-D3); l'invio fatto da Carlo dopo conferma (`Question`, L24) è fase 2 e cresce con FID (C25), mai in marcia (OD5).
- EME-17 Ogni caso lascia nel registro (C1) solo un riferimento opaco al caso, Stato e ora; il tipo (`Illness`,
  `Injury`) resta nel caso nel caveau, mai in chiaro nel registro.
- EME-18 Dopo il caso, un `Care` (L24) chiede alla sosta confermata (GUI-D7) come sta l'owner; `Access` = quello del caso (almeno
  `Confidential`, `Caveau` se salute), quindi mai su Telegram né su un modello cloud; ritmo di PRE.

## 3. Pezzi

Nomi in inglese. `ITranslator` è il pezzo di L30: firma minima completa, poi solo aggiunte del proprietario.

```csharp
// L30: unico traduttore del prodotto. Owner: EME.
public enum TranslationUse { Unknown = 0, EmergencyPhrase, ThirdPartyMessage, Authority, OwnerReading }
public interface ITranslator
{
    Task<Translation> TranslateAsync(string text, string targetLang, TranslationUse use, CancellationToken ct);
    // Aggiunta del proprietario: la classe del dato decide il modello (EME-11). La firma minima qui sopra
    // vale come access sconosciuto ⇒ Caveau ⇒ solo locale o frasario (fallisce chiuso). I chiamanti passano sempre access.
    Task<Translation> TranslateAsync(string text, string targetLang, TranslationUse use, AccessClass access,
        CancellationToken ct);
}
public sealed record Translation(string Text, string SourceLang, string TargetLang, bool MachineMade, string Notice)
{
    // Aggiunte del proprietario (L30 ammette solo aggiunte):
    public string? PhraseId { get; init; }        // non nullo = frase pronta del frasario, non traduzione libera
    public string? BackTranslation { get; init; } // ritraduzione in italiano per l'owner
    public bool Fallback { get; init; }           // vero = modello non disponibile: Text vuoto, nessuna frase inventata
    public IReadOnlyList<string> CandidatePhraseIds { get; init; } = [];  // con Fallback e solo per EmergencyPhrase: frasi tra cui sceglie l'owner
}
```
`targetLang` è BCP 47 (`de`, `fr`, `de-AT`). `Notice` è nella lingua di destinazione per `ThirdPartyMessage` e
`Authority`, in italiano per `OwnerReading`; vuoto solo per `PhraseId` verificato da persona. `TranslationUse.Unknown`
è rifiutato. L'implementazione `ModelTranslator` passa da `StrongModelGateway` (o dal modello locale per EME-11).

```csharp
public enum EmergencyKind { Unknown = 0, Accident, Illness, Injury, Theft, Other }
public enum CaseStatus { Open, Closed }
public sealed record EmergencyCase(string CaseId, EmergencyKind Kind, string Country, bool CountryPresumed,
    DateTimeOffset OpenedAt, CaseStatus Status, IReadOnlyList<string> SubjectIds, AccessClass Access);
public sealed record EmergencyNumber(string Service, string? Number, string Source, LookupStatus Status);
public sealed record PhraseCard(string PhraseId, string Lang, string Text, string ItalianText, string? Phonetic,
    string Source, DateOnly? VerifiedOn, bool MachineMade);
public sealed record EmergencyPlan(string CaseId, string Country, string Lang, IReadOnlyList<EmergencyNumber> Numbers,
    IReadOnlyList<PhraseCard> Phrases, IReadOnlyList<string> ConsularRefs, IReadOnlyList<string> InsuranceSteps,
    IReadOnlyList<string> ToVerify);

public interface IPhraseBook                     // file dati versionato, offline; fonte e verifica per frase
{
    PhraseCard? Get(string phraseId, string lang);
    // Regole deterministiche, non il modello: parole chiave italiane per frase nel file dati; lista mai vuota:
    // in coda resta sempre la frase generica di aiuto. L'owner vede l'italiano di ogni candidata e sceglie.
    IReadOnlyList<PhraseCard> Candidates(string ownerItalianText, string lang, int max);
    IReadOnlyList<string> Languages { get; }
}
public interface IEmergencyPlanner
{
    Task<EmergencyPlan> OpenAsync(EmergencyKind kind, string ownerTurnText, CancellationToken ct);
}
public sealed record AccidentStatementDraft(string CaseId, IReadOnlyDictionary<string, string> OwnerFields,
    IReadOnlyList<string> CounterpartySubjectIds, bool SignedByOwner);   // SignedByOwner lo scrive solo l'owner
public interface IAccidentStatementGuide
{
    IReadOnlyList<PhraseCard> Explain(string section);                 // in italiano
    AccidentStatementDraft Record(string caseId, string field, string ownerValue, OwnerProof proof);
}
```
`LookupStatus` è lo `Status` di `DomainLookup` (L3). `AccessClass` è di PRE (L24). EME usa senza ridefinire:
`IDomainCorpus` (L3), `ITripContext`/`TripSnapshot` (L31), `CrisisRouter` (L15), `ISafetyAlertLane`/`SafetyAlert`/
`AlertSource.Eme`/`Severity` (L35), `IDrivingState.AllowsChannel` con `ChannelKind`/`Urgency` (L1),
`ThirdPartySubject` con `SubjectRole.EmergencyContact` di DTZ (L11), `DisclosurePolicy` (L12), `DeadlineRegister` (L5).

## 4. Flusso

1. L'owner dice «ho avuto un incidente» (o preme Emergenza). Il turno passa prima da `CrisisRouter` (L15).
2. `IDrivingState.AllowsChannel(ChannelKind.Text, Urgency.Critical)` falso ⇒ solo l'avviso EME-08 sulla corsia L35; il caso resta `Open` e,
   su `IDrivingState.Changed` alla sosta confermata (GUI-D7), il piano si apre da solo (passo 3).
3. Alla sosta confermata (GUI-D7): `IEmergencyPlanner.OpenAsync` legge `ITripContext.Current` (L31), poi DOM (numeri, lingua, consolato,
   passi assicurativi) e il frasario; crea l'`EmergencyCase`.
4. Lo schermo mostra, in quest'ordine: numero generale grande, numeri di servizio, 4 frasi pronte nella lingua del
   posto con l'italiano sotto, contatti consolari, voci «da verificare».
5. Se l'owner vuole dire qualcosa di libero al soccorritore (`DisclosurePolicy.For(Audience.ThirdParty, ChannelKind.InPerson)`; ai servizi pubblici `Audience.Authority`): testo italiano → catena EME-10 → testo nella lingua del
   posto con avviso; l'owner lo mostra o lo fa leggere ad alta voce.
6. Incidente con altri veicoli: guida alla constatazione (EME-14), dati della controparte come soggetti DTZ (EME-15),
   termine di denuncia in RIC (EME-13).
7. Chiusura del caso dall'owner; dopo, `Care` alla sosta confermata (GUI-D7, EME-18).

Esempio: incidente in Germania. `CurrentCountry = DE` ⇒ `Get("emergency.general", "DE", oggi)` = 112 `Found`,
lingua `de`, frasi «Ich hatte einen Unfall», «Ich spreche kein Deutsch» con l'italiano sotto; consolato competente
per zona da DOM.

## 5. Difese

- EME-S1 Nessun numero, termine o indirizzo nel codice: tutto da DOM (L3) o dal frasario versionato; il test
  d'architettura cerca letterali numerici nei servizi EME. Il 112 del frasario (riserva e `alert.driving`) è una
  copia di riserva della voce DOM `emergency.general` (`EU`): un test di coerenza la confronta col corpus.
- EME-S2 Mai inventare una frase: `Translation.Fallback` vero ⇒ `Text` vuoto e, con `EmergencyPhrase`, `CandidatePhraseIds` da
  `IPhraseBook.Candidates`; l'owner sceglie vedendo l'italiano, mai una sostituzione silenziosa.
- EME-S3 Dati di salute e della controparte mai su un modello cloud né su Telegram (C19, EME-11).
- EME-S4 La corsia L35 riceve solo il testo fisso EME-08; nessuna variabile nel testo (C26).
- EME-S5 Ogni testo a un terzo, schede del frasario comprese, passa la catena L12 completa; un test verifica
  l'ordine e la riesecuzione della guardia TRZ quando USC cambia il testo.
- EME-S6 Nessuna firma, invio o chiamata partiti da Carlo in fase 1 (EME-D3); `SignedByOwner` solo con `OwnerProof`.
- EME-S7 Nessun consiglio su colpa o responsabilità: Carlo riporta i passi da DOM e indica LEG per il resto.
- EME-S8 Un solo `ITranslator` registrato; un test d'architettura fallisce se ne appare un secondo (L30).

## 6. Errori

| Caso | Comportamento |
|---|---|
| `ITripContext.Current` nullo | EME-04: Stato presunto, poi 112 di riserva e inglese. |
| DOM `Missing`/`Expired` | Numero di riserva del frasario + «da verificare»; mai detto sicuro. |
| Nessuna rete, nessun modello | Frasario offline; `Fallback` vero; avviso all'owner in italiano. |
| Lingua assente dal frasario | Frasi inglesi + avviso «lingua non disponibile»; la lingua mancante va nel registro. |
| `CrisisRouter` non risponde | Prudenza: EME richiama la risposta costante di riserva di EQU/CRI (OD6 «112 di riserva», L15); EME non scrive frasi di crisi proprie. |
| Corsia L35 rifiuta (tetto) | Nessun secondo tentativo; audit (GUI). |
| Ruolo della controparte non ancora in DTZ | Nessuna scrittura; dati solo nella bozza del caveau, §10 punto 3. |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Emergency/`:
- `EmergencyPlan_AccidentInGermany_Shows112AndGermanPhrases` — incidente in Germania ⇒ 112 e frasario in tedesco
  (corpus di prova con `DE`, lingua `de`).
- `Translator_OfflineUnavailable_ReturnsPhraseCardNeverInvented` — traduzione `EmergencyPhrase` non disponibile
  offline ⇒ frase pronta del frasario, mai inventata (`Fallback` vero, `Text` vuoto, «ho il diabete» ⇒ candidata della frase sul diabete
  prima di quella generica; l'owner sceglie, poi `PhraseId` non nullo).
- `PhraseBook_Reserve112_MatchesDomainCorpus`
- `CrisisRouterDown_UsesEquReserveResponse`
- `EmergencyContact_Phase1_DraftOnlyNeverSent`
- `AfterCase_CareMessage_OnlyWhenStoppedNeverTelegram`
- `EmergencyPlan_CurrentNull_UsesPresumedCountryThenReserve`
- `EmergencyPlan_DomainMissing_MarksToVerify`
- `Illness_OwnerTurn_GoesThroughCrisisRouterFirst`
- `Driving_Emergency_RaisesFixedSafetyAlertWithoutActions`
- `Driving_Emergency_PlanOpensWhenStopConfirmed` — caso `Open` dopo l'avviso; `Changed` alla sosta confermata (GUI-D7) ⇒ piano aperto
- `Translator_NonEmergencyUse_FallbackHasNoCandidates`
- `AccidentStatement_ForThirdParty_OpensWithDisclosureThroughUsc`
- `SafetyAlert_Text_HasNoRoadNorTime`
- `OwnerReply_AlwaysItalian`
- `ThirdPartyText_InRecipientLanguage_WithNoticeAndItalianAlongside`
- `ThirdPartyText_ChainOrder_AmaTranslatorTrzUsc`
- `ThirdPartyText_UscChangesText_TrzGuardRerun`
- `PhraseCardForRescuer_OpensWithDisclosure`
- `Translator_UnknownAccess_LocalOnlyOrPhraseBook`
- `Translator_CounterpartyText_NeverCloud`
- `UnknownDrivingState_EmergencyPress_SingleAlertNoRetryLoop`
- `AuditEntry_HasNoEmergencyKindInClear`
- `HealthText_NeverTranslatedByCloudModel`
- `Counterparty_StoredAsThirdPartySubject`
- `AccidentStatement_NeverSignedByCarlo`
- `InsuranceDeadline_RegisteredInDeadlineRegister`
- `Translator_SingleImplementationRegistered`
- `EmergencyServices_NoNumericLiterals`
- `TranslationUse_Unknown_Rejected`

## 8. Rischi noti

- Traduzione sbagliata in un momento critico: mitigata da frasario (in fase 1 in parte `MachineMade`, §10 punto 7), ritraduzione e scelta dell'owner; resta un rischio.
- Corpus non aggiornato in un paese raro: «da verificare» visibile; la verifica periodica è di DOM.
- Lo Stato presunto può essere sbagliato vicino a un confine: il numero 112 vale in tutta l'Unione, i numeri di
  servizio no; per questo il presunto è marcato.
- Il conducente può non riuscire a usare lo schermo dopo un incidente: EME non sostituisce SOS del telefono né eCall.
- Dati della controparte raccolti in fretta: base giuridica da confermare dall'owner (DTZ); rischio GDPR dichiarato.

## 9. Fasi

| Fase | Contenuto |
|---|---|
| **Fase 1** (dichiarata semplice) | `ITranslator` con `ModelTranslator`; frasario per le lingue delle tratte abituali; piano offline; numeri, consolato e passi assicurativi da DOM; avviso L35; guida alla constatazione; controparte come soggetto DTZ. Nessuna chiamata né invio da Carlo. |
| Fase 2 | Lettura ad alta voce della frase al soccorritore (TTS) con frase TRZ in apertura; avviso ai contatti d'emergenza che cresce con FID; CAI digitale (se aperta a chi guida un mezzo estero); integrazione con CRI all'estero (CRI fase 2). |
| Fase 3 | Rilevamento di caduta o urto dal telefono (APP, SEN) che propone il caso; Advanced Mobile Location come fonte di posizione da passare all'owner, mai inviata da Carlo. |

## 10. Da verificare prima del piano

1. `CrisisRouter`: EQU non scrive una firma del metodo; serve un punto d'ingresso chiamabile da EME con il testo del
   turno (da portare in EQU, non qui; vedi anche CRI §10 punto 4).
2. Modulo europeo di constatazione: numero e ordine delle sezioni e delle caselle «circostanze», e se il modulo è
   identico in tutti gli Stati (le guide dicono di sì): da verificare sul testo di Insurance Europe.
3. DTZ aggiunge `AccidentCounterparty`, `Witness`, `Counterparty`, `Lawyer` (rev 1.7 L11, decisione 8): EME li usa,
   non li definisce.
4. Termine di denuncia del sinistro (le guide dicono 3 giorni in Italia) e regole quando il sinistro è all'estero o
   con mezzo estero: voci DOM, da verificare.
5. Reg. IVASS 56/2025 sulla CAI digitale: data d'avvio (le fonti divergono, luglio 2025 o aprile 2026) e se vale
   con controparte estera: da verificare.
6. Reg. delegato (UE) 2024/1180 (F2 cita 2025/1871: numero da verificare): obbligo eCall a commutazione di pacchetto dal 2026 per M1 e N1; se tocca anche i
   mezzi N2/N3 guidati dall'owner: da verificare (EME-D3 non dipende da questo).
7. Fonti e licenza del frasario (fonti istituzionali multilingue): da trovare; finché mancano, frasi
   `MachineMade` con ritraduzione e verifica dell'owner su quelle che sa leggere.
8. TRZ: la frase di `DisclosurePolicy` deve esistere nelle lingue del frasario; da chiedere a TRZ. Il caso principale
   è lo schermo mostrato di persona al soccorritore: `ChannelKind.InPerson` (rev 1.7 L1, decisione 1).
9. AI Act art. 50(1)-(2) verso i terzi: Carlo è messo in servizio per uso proprio (art. 3(11)), quindi verso
   soccorritori e controparte «rischia» anche in uso personale; l'avviso EME-10 lo copre; da verificare con LEG.
   L. 132/2025: nessun obbligo specifico trovato per questo caso; da verificare.
10. Unità di Crisi e «Dove siamo nel mondo»: contatti e servizio da DOM; il numero +39 06 36225 citato da fonti
    secondarie è da verificare prima di entrare nel corpus.
11. RFC non lette (stanno fuori dal repo): nessuna citata dal rapporto per questa riga.
12. Caveau: compartimenti «Salute e benessere» e «Persone e date» per i dati del caso; VER §8.1 da estendere (C11).
13. Stato di guida sconosciuto dopo un urto (segnali del mezzo persi) vale `Driving` (L1): il piano si apre su
    `IDrivingState.Changed` alla sosta confermata (GUI-D7, dopo `StopConfirmMinutes`); `AllowsChannel` vero non prova la
    sosta (override passeggero GUI-12), e il piano solo mostra. Nessuno stato nuovo; un solo avviso L35 per caso,
    nessun ciclo di tentativi.
14. Il 112 di riserva: voce DOM `emergency.general` con giurisdizione `EU`, date di validità e fonte; il frasario ne
    tiene una copia come risorsa versionata incorporata (non letterale nel codice), confrontata dal test di coerenza.
15. `AccessClass` di PRE non ha `Unknown = 0`: un valore non impostato vale `Internal` e aprirebbe il modello cloud.
    Proporre a PRE `Unknown = 0` (trattato come `Caveau`); finché manca, `ModelTranslator` rifiuta `default`.

### Fonti

- F1 Commissione europea, «Report on the effectiveness of the implementation of the single European emergency number
   112», COM(2024) 575, 2024 — EME-D2, EME-04 (112 in tutta l'Unione; chiamate in roaming 1,56% del totale: da verificare).
- F2 Regolamento delegato (UE) 2025/1871 della Commissione (eCall, EN 17184:2024 e EN 17240:2024), GU 28.10.2025 —
   EME-D3 (eCall resta il canale del veicolo); numero e data da verificare.
- F3 Regolamento (UE) 2024/1689 (AI Act), art. 50 e art. 3(11), 2024 — EME-D5, EME-10.
- F4 Regolamento IVASS n. 56/2025 (constatazione amichevole anche digitale), 2025 — EME-D7 (§10 punto 5).
- F5 Studi sulla traduzione automatica di istruzioni di pronto soccorso: BMJ Quality & Safety 35(3):150 (2026) e
   JMIR Formative Research 2026, e79676 — EME-D1 (originale a fianco, avviso, niente traduzione automatica ad alto
   rischio). Titoli esatti: da verificare.
- F6 Direttiva (UE) 2015/637 (protezione consolare dei cittadini non rappresentati), con la proposta di modifica
   COM(2023) 930 — EME-12 (fuori dal periodo 2024-2026; stato della modifica da verificare).

## 11. Punti aperti per l'owner

| ID | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| EME-Q1 | Dopo un incidente, avviso ai contatti d'emergenza | A: dalla fase 2, Carlo prepara il messaggio e lo invia solo quando l'owner lo conferma alla sosta confermata (GUI-D7); con la fiducia (FID) potrà inviarlo da solo (in fase 1 lo invia l'owner, EME-16) | B: Carlo lo invia da solo se l'owner non risponde entro un tempo fissato | A, p=0,65 |
| EME-Q2 | Lingue del frasario in fase 1 | A: solo le lingue degli Stati delle tratte abituali (da `ITripContext.History`), aggiunte quando cambia la tratta | B: tutte le 24 lingue ufficiali dell'Unione fin dall'inizio | A, p=0,70 |
| EME-Q3 | Registrazione dei viaggi su «Dove siamo nel mondo» | A: Carlo la propone alla sosta confermata (GUI-D7) all'inizio di un viaggio lungo fuori dall'Unione (`Question`), la fa l'owner | B: Carlo non la propone mai | A, p=0,75 |

## 12. Approvazione

2026-11-03, owner: «Accetto le risposte previste».

## Storico

- 2026-11-02 — bozza del run cloud EMERGENZA-ESTERO-SPEC1 sulla base `task/LACUNE-BASE` f6981e95; possiede L30,
  legge L11, L15, L24, L31, L35.
- 2026-11-03 — rev. 1 dopo le revisioni indipendenti (codice e sicurezza): `AccessClass` nel traduttore (fallisce
  chiuso), frasi candidate scelte dall'owner, catena L12 anche per le schede e riesecuzione TRZ, avviso ai contatti
  in fase 2, registro senza tipo in chiaro, compartimenti del caveau, §10 punti 12-14.
- 2026-11-03 · revisione dopo il critico fresco (gruppo 5B) e confini rev 1.7: piano aperto da `IDrivingState.Changed`,
  `EmergencyPhrase` e `access`, `InPerson`, ruoli DTZ, catena L12 sulla constatazione, fonti «da verificare» + ricontrollo 2.
