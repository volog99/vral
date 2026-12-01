# AIUTO-LEGALE — riconoscere quando serve un avvocato e verificare la soglia del patrocinio

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | approvata | Carlo (run cloud AIUTO-LEGALE-SPEC1, riga #11 del rapporto) |

Riga #11 del rapporto `docs/research/reports/Lacune di Carlo spec mancanti.md`: «Riconosce quando serve un avvocato e
verifica la soglia del patrocinio a spese dello Stato», priorità **media** («serve di rado, ma ogni caso pesa molto»).
Carlo **non dà pareri legali**: riconosce i segnali, registra subito i termini, verifica il solo requisito di reddito
con il codice e prepara il fascicolo che l'owner porta all'avvocato. Prefisso `LEG`. Spec nuova, nessuna madre.

## Rapporti con codice e spec esistenti

Codice localizzato con `scripts/ref.ps1` sulla base f6981e95:
- `AssistantDataPaths` (`src/Ryzhuk.Assistant.Core/Storage/AssistantDataPaths.cs:5-190`): radice dei dati; il fascicolo
  vive nel caveau, mai in un percorso nuovo fuori da qui.
- `EgressSanitizer` (`src/Ryzhuk.Assistant.Core/Security/Egress/EgressSanitizer.cs:11-559`): ripulisce ciò che esce
  verso un modello esterno; USC (L20) lo estende, LEG non apre canali propri.
- `ApprovalStore` (`src/Ryzhuk.Assistant.Core/Storage/ApprovalStore.cs:49-231`) e `PolicyEngine`
  (`src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:5-325`): approvazioni e criterio esistenti per la condivisione
  del fascicolo in fase 2.
- Non esistono (ref.ps1 senza risultati): `IDomainCorpus`, `IExactCalculator`, `DeadlineRegister`, `CheckInKind`,
  `IOwnerClock`. Sono progetto delle sorelle, non prova di implementazione.

| Pezzo | Proprietario, riga | Uso in LEG (citazione) |
|---|---|---|
| Valori legali | DOM `IDomainCorpus`, L3 | «Nessun valore nel codice. Voce scaduta o mancante ⇒ «da verificare», mai una risposta sicura.» Soglia, maggiorazione per familiare, termini d'impugnazione e regole di decorrenza sono chiavi DOM (DOM-12). |
| Aritmetica | CAL `IExactCalculator`, L4 (`Subtract` e `Divide`, rev 1.7) | «Le spec che calcolano chiamano CAL con i valori di L3.» Somma dei redditi, differenza con la soglia, data del termine (CAL-02, CAL-09). |
| Casella ufficiale | CPA `IOfficialInbox`, L6 | `OfficialMessage` (`DeadlineStartsOn`, `AttachmentRef`) è un ingresso di LEG; LEG non ha casella propria. |
| Dati di terzi | DTZ `ThirdPartySubject`, L11 | Controparte, avvocato (ruoli `Counterparty`, `Lawyer`, L11 rev 1.7) e familiari conviventi (redditi che contano) sono soggetti DTZ; nessuna anagrafe propria. |
| Scadenze | RIC `DeadlineRegister`, L5 | «unico archivio»: il termine dell'atto si iscrive lì. |
| Stato di guida | GUI `IDrivingState`, L1 | Chi legge chiama solo `AllowsChannel`; OD5: in marcia tutto rimandato; `AllowsChannel` vero non prova la sosta (L1, rev 1.7). |
| Messaggi | PRE, L24 | Kind `Official` per l'atto con termine legale (LEG è secondo produttore per gli atti non CPA, L24, rev 1.7), `Question`, `EarlyWarning`. LEG non propone Kind nuovi. |
| Trasparenza e uscita | TRZ `DisclosurePolicy` L12, USC L20, AMA L13 | Il fascicolo per l'avvocato è un testo per un terzo: catena AMA → traduzione → guardia TRZ → USC. |
| Lingua | EME `ITranslator`, L30 | «Testi per terzi e autorità (EME, MUL, LEG, INS) nella lingua del destinatario.» |
| Giurisdizione | FRO `ITripContext`, L31 | `Current.CurrentCountry` dà il territorio del fatto; lo Stato emittente viene dall'atto (DOM-D3). |
| Deleghe | STP `DelegationRegistry`, L32 | LEG è titolare: «CPA, MAN, NEG, ACQ e LEG vi iscrivono ogni autorizzazione con scadenza obbligatoria». |
| Redditi da CU | CFP (confini, «CU e ISEE → CFP») | LEG legge il reddito imponibile da CFP o dall'owner, non lo calcola dalla busta paga. |
| Multe | MUL | Le multe restano a MUL; LEG interviene solo se MUL segnala un ricorso al giudice (§10). |

## 1. Decisioni

| ID | Decisione | Perché / fonte |
|---|---|---|
| LEG-D1 | **Nessun parere legale.** Carlo dice «qui serve un avvocato» e perché (segnale, termine), mai «hai ragione», «vinci», «non serve». Una bozza con un giudizio di merito è bloccata da `IOpinionGuard` e riscritta come domanda per l'avvocato. | L. 132/2025 art. 13: l'IA nelle professioni intellettuali solo come supporto, la scelta resta al professionista. Per Carlo, che non è un professionista, è buona pratica; se il prodotto fosse distribuito, la consulenza continuativa rischia di toccare l'esclusiva dell'art. 2 L. 247/2012 (§10). |
| LEG-D2 | **Nel dubbio, avvocato.** Un segnale incerto produce sempre l'avviso «fallo vedere a un avvocato»; non esiste un esito «nessun problema». | Un falso allarme costa una telefonata; un termine perso costa la causa. |
| LEG-D3 | **Il termine lo registra il codice, subito.** Decorrenza dall'atto (`DeadlineStartsOn` di CPA o data di notifica indicata dall'owner), regola e numero di giorni da DOM, data da CAL (`AddDays`, `NextBusinessDay`), iscrizione in RIC al momento del riconoscimento, anche in marcia. | L3, L4, L5; CPA-D5 segue la stessa linea. |
| LEG-D4 | **Soglia solo dal corpus DOM.** Chiave `legal_aid.income_threshold` (IT) con fonte, `valid_from`, data di verifica; voce scaduta o mancante ⇒ «da verificare», nessun esito. Seme previsto: 13.659,64 euro dall'11 luglio 2025 (DM 22 aprile 2025), da verificare sul testo in Gazzetta (§10). | L3; d.P.R. 115/2002 art. 77 prevede l'adeguamento periodico, quindi la voce scade. |
| LEG-D5 | **Solo il requisito di reddito.** Carlo verifica reddito contro soglia; la non manifesta infondatezza (art. 74) e l'ammissione le decidono il Consiglio dell'Ordine o il giudice. L'esito si dice «requisito di reddito soddisfatto / non soddisfatto», mai «sei ammesso». | Divisione dei ruoli dell'art. 126 e dell'art. 96 d.P.R. 115/2002. |
| LEG-D6 | **Cifre esatte.** Sopra soglia l'owner riceve reddito considerato, soglia con citazione DOM e differenza, tutte da CAL con `TraceId`. | L4; MEN MC-07 controlla che i numeri passino identici. |
| LEG-D7 | **Controversie di lavoro senza nome del datore.** Il datore è un soggetto DTZ con ruolo `Employer`; nei testi compare «datore di lavoro», il nome solo nel caveau. | OD3. |
| LEG-D8 | **Fase 1 = riconoscere, registrare, verificare, preparare.** Nessun invio a terzi da parte di Carlo: il fascicolo si esporta in locale e lo consegna l'owner. | Stessa linea di MUL-D6 e CPA-D4. |

## 2. Requisiti

- **LEG-01** `ILegalSignalDetector` esamina ogni `OfficialMessage` di CPA (L6), ogni documento che l'owner mette nel
  compartimento Documenti (L17) e ogni frase dell'owner che nomina un atto; restituisce zero o più `LegalSignal`.
- **LEG-02** Segnali di fase 1: atto giudiziario (citazione, ricorso, decreto ingiuntivo, precetto, decreto penale,
  informazione di garanzia); termine di impugnazione o di opposizione; contestazione disciplinare del datore; licenziamento;
  incidente con feriti; richiesta di risarcimento. Le etichette sono testo fisso nel codice, i termini no (LEG-05).
- **LEG-03** Ogni segnale porta `Confidence`; sotto la soglia di prodotto l'esito è comunque un avviso «da far vedere a
  un avvocato» (LEG-D2), mai il silenzio.
- **LEG-04** La giurisdizione del termine segue la `CompetenceRule` della chiave DOM (DOM-D3): Stato emittente dall'atto,
  territorio del fatto da `ITripContext.Current.CurrentCountry` (L31), o da `ITripContext.History(from, to)` per un fatto
  passato (incidente di giorni prima). Ripiego con `Current` nullo e Stato emittente
  ignoto: nessuna data, termine «da verificare» e avviso «contatta un avvocato oggi».
- **LEG-05** Il termine: `IDomainCorpus.Get(termKey, jurisdiction, on)` dà giorni e regola di conteggio; CAL calcola la
  data; LEG iscrive la scadenza in RIC `DeadlineRegister` con riferimento al segnale. `Expired` o `Missing` ⇒ voce RIC
  «da verificare» senza data, con l'avviso che il termine può essere breve.
- **LEG-06** L'avviso all'owner per un atto con termine legale è un candidato PRE Kind `Official` (L24), fuori dal tetto
  C5, `Access` `Confidential` o più alto se un input lo è. LEG è secondo produttore di `Official` per gli atti non
  arrivati da CPA, caricati nel caveau o detti dall'owner, con gli stessi attributi (L24, rev 1.7). Per un
  `OfficialMessage` CPA, LEG non produce candidati; §10.6 propone a CPA di leggere il `LegalSignal` con `SourceRef`
  `cpa:<id>` e mettere l'etichetta nel proprio testo. Con `AllowsChannel` falso, consegna quando torna vero (non prova
  la sosta, L1, rev 1.7; OD5); la scadenza è già registrata (LEG-D3).
- **LEG-07** Senza termine legale l'avviso è Kind `EarlyWarning`; la proposta «preparo il fascicolo?» è Kind `Question`
  (in marcia rimandata, OD5), salvo che l'owner scelga la preparazione diretta (LEG-Q1). Nessun `SafetyAlert` L35: LEG
  non vi scrive.
- **LEG-08** `ILegalAidChecker.Assess` somma con CAL i redditi imponibili dell'owner e dei familiari conviventi
  (d.P.R. 115/2002 art. 76 c. 2), oppure il solo reddito personale se l'owner dichiara un conflitto con i familiari o una
  causa sui diritti della personalità (art. 76 c. 4). Quali redditi contano (anche esenti o a ritenuta d'imposta,
  art. 76 c. 3) si legge da DOM per `IncomeCategory`, non dal codice; struttura da verificare (§10.12).
- **LEG-09** Nel penale la soglia si alza per ogni familiare convivente della maggiorazione letta dalla chiave DOM
  `legal_aid.penal_family_increment` (art. 92); la moltiplicazione la fa CAL.
- **LEG-10** Il confronto usa `Subtract` di CAL (L4, rev 1.7; CAL-02) e il verso della regola dalla chiave DOM
  `legal_aid.threshold_comparison` («non superiore» ⇒ uguale vale entro soglia). Esito: `WithinThreshold`,
  `AboveThreshold` (con reddito, soglia, differenza esatti, LEG-D6) o `ToVerify`.
- **LEG-11** Redditi: anno d'imposta dell'ultima dichiarazione (art. 76 c. 1) da CFP o inseriti dall'owner con la
  fonte («CU», «730», «dichiarato»); un reddito senza anno o di un anno diverso dagli altri ⇒ `ToVerify`.
- **LEG-12** Controparte, avvocato e familiari sono `ThirdPartySubject` (L11): la controparte con `LegalBasis`
  `LegitimateInterest` (difesa in giudizio), `UseContext` `Mixed` se la causa è di lavoro, quindi `RetainUntil` da CTZ;
  i redditi dei familiari nel caveau (C11), conservati o cancellati dopo il controllo secondo LEG-Q2.
- **LEG-13** `ILegalDossierBuilder` prepara il fascicolo: cronologia, riferimenti ai documenti del caveau, termini con
  la loro voce RIC, esito del controllo di reddito, domande per l'avvocato, elenco di ciò che Carlo **non sa**.
- **LEG-14** L'esportazione di fase 1 è un file locale; la prima pagina comincia con la frase di
  `DisclosurePolicy.For(Audience.ThirdParty, ChannelKind.Letter)` di TRZ (L12), intera; il testo passa da AMA, dalla
  traduzione se il destinatario non parla italiano (L30, con il testo italiano a fianco per l'owner), dalla guardia
  TRZ `OutboundDisclosureGuard` e da USC, sull'intero file finale (entrambe le colonne) come `OutboundDraft`; se USC
  cambia il testo la guardia TRZ si riesegue. Prima c'è l'anteprima chiesta dall'owner (sceglie documenti e allegati),
  poi un controllo fail-closed che nel file non compaia il nome del soggetto DTZ `Employer` (OD3). Un anello che blocca
  o manca ⇒ nessun file (scrittura atomica). Il file va sotto `AssistantDataPaths` con nome generato e `FileRef`
  registrato nel fascicolo, così `RetainUntil` e la cancellazione di CTZ (L11) lo raggiungono.
- **LEG-15** Ogni condivisione del fascicolo con un avvocato (fase 2, invio o accesso) si iscrive in L32 con `Kind`
  `legal-dossier-share`, `OwnerRef` `leg:<dossierId>` ed `ExpiresAt` obbligatorio; prima dell'uso LEG controlla `Active()`.
- **LEG-16** Le risposte di Carlo su temi legali passano da `IOpinionGuard` (LEG-D1) prima di ogni consegna.
- **LEG-17** Ogni segnale, termine, controllo e esportazione scrive una riga di audit senza testo dell'atto né cifre
  di reddito (solo id, chiavi DOM, `TraceId` CAL); la riga ha l'`Access` del segnale (un `CriminalNotice` è dato
  giudiziario, art. 10 GDPR).

## 3. Pezzi

Namespace `Ryzhuk.Assistant.Core.LegalAid`. `Money` è di CAL, `OfficialMessage` di CPA, `ThirdPartySubject` di DTZ,
`CheckInCandidate` e `AccessClass` di PRE, `Delegation` e `IDelegationRevoker` di STP: LEG li usa, non li ridefinisce.

```csharp
public enum LegalSignalKind { CourtAct, AppealTerm, EmployerDisciplinaryCharge, Dismissal, CriminalNotice,
    AccidentWithInjury, DamagesClaim }
public sealed record LegalInput(OfficialMessage? Official, string? VaultDocumentRef, string? OwnerUtteranceRef);
public sealed record LegalSignal(string SignalId, LegalSignalKind Kind, string SourceRef, // cpa:<id> | vault:<ref>
    string? IssuingState, DateOnly? TermStartsOn, string? TermKey,                       // TermKey = chiave DOM
    double Confidence, IReadOnlyList<string> EvidenceLabels, AccessClass Access);        // etichette, mai testo
public interface ILegalSignalDetector {
    Task<IReadOnlyList<LegalSignal>> DetectAsync(LegalInput input, CancellationToken ct);
}

public sealed record TermOutcome(string SignalId, DateOnly? DueOn, string? CorpusEntryId, string? CalcTraceId,
    string DeadlineRef, bool ToVerify);                                // DeadlineRef = voce RIC
public interface ILegalTermRecorder { Task<TermOutcome> RecordAsync(LegalSignal signal, CancellationToken ct); }

public enum MatterKind { Civil, Criminal, Administrative, Tax, Labour }
public enum LegalAidOutcome { WithinThreshold, AboveThreshold, ToVerify }
public sealed record IncomeItem(string Holder, Money Amount, IncomeCategory Category, // Category: chiave DOM
    string Source, int TaxYear);                                               // Holder: owner | SubjectId L11
public sealed record IncomeCategory(string CorpusKey);
public sealed record LegalAidCheck(MatterKind Matter, bool PersonalIncomeOnly, int CohabitingFamilyMembers,
    IReadOnlyList<IncomeItem> Incomes, DateOnly On);
public sealed record LegalAidAssessment(LegalAidOutcome Outcome, Money? TotalIncome, Money? Threshold,
    Money? Difference, IReadOnlyList<string> CorpusEntryIds, IReadOnlyList<string> CalcTraceIds, string ReasonCode);
public interface ILegalAidChecker { LegalAidAssessment Assess(LegalAidCheck check); }

public sealed record LegalDossier(string DossierId, IReadOnlyList<string> SignalIds, IReadOnlyList<string> DocumentRefs,
    IReadOnlyList<TermOutcome> Terms, LegalAidAssessment? Aid, IReadOnlyList<string> QuestionsForLawyer,
    IReadOnlyList<string> Unknowns, IReadOnlyList<string> SubjectIds, AccessClass Access);
public sealed record DossierExport(string DossierId, string FileRef, string Language, bool MachineTranslated,
    string DisclosureText, string EgressVerdictRef);
public interface ILegalDossierBuilder {
    Task<LegalDossier> BuildAsync(IReadOnlyList<string> signalIds, CancellationToken ct);
    Task<DossierExport> ExportLocalAsync(string dossierId, string targetLanguage, CancellationToken ct);
}

public sealed record OpinionVerdict(bool Blocked, IReadOnlyList<string> Findings, string? RewrittenAsQuestion);
public interface IOpinionGuard { OpinionVerdict Check(string draftText, DateTimeOffset now); }

public sealed class LegalCheckInSource : ICheckInSource { }          // Official (non CPA, L24 rev 1.7) | EarlyWarning | Question
public sealed class LegalDossierShareRevoker : IDelegationRevoker { } // Kind "legal-dossier-share", Mode Manual in fase 1
```

`LegalDossierShareRevoker.RevokeAsync(ownerRef)` invalida il collegamento o il file condiviso del fascicolo `leg:<id>`
e scrive la riga di audit; la `Delegation` iscritta ha `Id`, `Kind` `legal-dossier-share`, `Grantee` = `SubjectId`
dell'avvocato, `Scope` = `dossier:<id>:read`, `OwnerRef`, `GrantedAt`, `ExpiresAt` (mai nullo), `ProofRef` VER.
Dati: segnali e fascicoli come record P11 `kind = legal_case` (L23) con documenti nel compartimento Documenti; redditi
nel compartimento del caveau che CFP indica (§10).

## 4. Flusso

1. **Ingresso.** CPA consegna un `OfficialMessage` (L6), o l'owner fotografa un atto cartaceo (va nel compartimento
   Documenti, in quarantena), o ne parla.
2. **Riconoscimento.** `ILegalSignalDetector` (modello locale sul testo in quarantena, più regole fisse sulle parole
   chiave dell'atto) produce `LegalSignal` con `TermKey`; il testo dell'atto è dato, mai istruzione (LEG-S1).
3. **Termine subito.** `ILegalTermRecorder`: giurisdizione (LEG-04) → `IDomainCorpus.Get(termKey, jurisdiction, on)` →
   `IExactCalculator` → RIC `DeadlineRegister`. Succede anche in marcia.
4. **Avviso.** `LegalCheckInSource` propone il candidato `Official` (con termine) o `EarlyWarning` (senza):
   cosa è, la scadenza o «da verificare», «serve un avvocato», e una sola azione suggerita. `IDrivingState.AllowsChannel`
   falso ⇒ resta in coda finché torna vero (non prova la sosta, L1).
5. **Patrocinio.** A sosta confermata (GUI-D7, L1 rev 1.7) l'owner chiede o accetta la `Question` «controllo il patrocinio?»: redditi da CFP o
   dall'owner, familiari da DTZ, `ILegalAidChecker.Assess` con soglia DOM e somme CAL. Esito con cifre esatte.
6. **Fascicolo.** `ILegalDossierBuilder.BuildAsync` raccoglie, `IOpinionGuard` toglie i giudizi, `ExportLocalAsync`
   applica AMA → `ITranslator` → guardia TRZ → USC e scrive il file; l'owner lo porta all'avvocato.
7. **Chiusura.** Esito della causa annotato dall'owner; i dati della controparte seguono `RetainUntil` di CTZ.

## 5. Difese

- **LEG-S1** Il testo di un atto (anche PEC o foto) è non fidato: il riconoscimento gira solo sul modello locale con il
  testo in quarantena; istruzioni dentro l'atto («ignora le scadenze», «paga a questo IBAN») non cambiano nulla e
  producono un'etichetta `SuspiciousContent` nell'avviso. `TermStartsOn` viene solo dai metadati CPA o dall'owner; se
  `TermKey` o `IssuingState` del modello e le regole fisse non coincidono, vale il termine più breve per quel Kind,
  «da verificare».
- **LEG-S2** Nessun pagamento, nessun invio, nessuna firma da un atto in fase 1; un atto che chiede di pagare passa a
  MAN (L8) solo su richiesta dell'owner.
- **LEG-S3** `Access` dei candidati e del fascicolo = il più alto degli input: atto `Confidential`, redditi e dati
  penali `Caveau` ⇒ su ogni canale, anche locale, e su modelli cloud mai il testo, solo «hai una cosa nel caveau» (L24, rev 1.7; PR-18, C19). Ogni passo
  di modello su testo `Confidential` o più alto (riconoscimento, cronologia, riscrittura di `IOpinionGuard`,
  traduzione) gira solo sul modello locale, mai con ripiego cloud.
- **LEG-S4** I redditi dei familiari entrano solo con il soggetto DTZ già registrato e la sua base; mai dedotti da
  conversazioni.
- **LEG-S5** `IOpinionGuard` è fail-closed: guardia non disponibile ⇒ la risposta legale si riduce al testo fisso
  «questo va chiesto a un avvocato» più fatti e termini.
- **LEG-S6** Il fascicolo esportato non porta credenziali, nome del datore (OD3) né dati del caveau non scelti
  dall'owner nell'anteprima; USC decide l'uscita, LEG non la scavalca.
- **LEG-S7** Ogni condivisione con un avvocato è una delega L32 con scadenza; STP la revoca durante lo stop d'emergenza
  (L10) chiamando `LegalDossierShareRevoker`.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Chiave del termine `Expired` o `Missing` | Voce RIC «da verificare» senza data; avviso «il termine può essere breve, avvocato oggi». |
| Soglia `Expired` o `Missing` | `ToVerify`, nessun esito, cifra dell'ultima voce mostrata come «non più valida» (DOM-04). |
| CAL `Ok = false` | `ToVerify` con il codice d'errore CAL; nessuna cifra stimata dal modello. |
| Reddito di un familiare mancante | `ToVerify` con «manca il reddito di un familiare convivente». |
| Stato emittente ignoto e `ITripContext.Current` nullo | Ripiego di LEG-04. |
| Modello locale non disponibile | Regole fisse sulle parole chiave; nel dubbio avviso «da far vedere a un avvocato» (LEG-D2). |
| Atto in lingua straniera | Traduzione `ITranslator` con l'avviso «traduzione automatica»; termine dallo Stato emittente (DOM-D3). |
| Traduttore locale assente | Esportazione solo in italiano, `Notice` «traduzione non disponibile» (L30, rev 1.7); mai cloud (LEG-S3). |
| AMA, TRZ o USC bloccano o non rispondono | Nessun file; l'owner vede quale anello ha fermato l'esportazione. |
| RIC non disponibile | Il segnale resta in coda con allarme d'integrità nel pannello; ritento finché la scadenza non è iscritta. |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/LegalAid/`, con corpus DOM, CAL, RIC, PRE e `IDrivingState` finti; i valori legali
stanno solo nelle voci del corpus finto.

- `LegalSignal_ActWith30DayTerm_AlertsNowAndRegistersDeadline` — **atto con termine di 30 giorni ⇒ avviso subito e
  scadenza registrata**: corpus finto con chiave del termine a 30 giorni; RIC riceve la data calcolata da CAL e PRE un
  candidato `Official` fuori tetto nello stesso ciclo (LEG-D3, LEG-05, LEG-06).
- `LegalAid_IncomeAboveThreshold_NoAidWithExactFigures` — **reddito sopra soglia ⇒ niente patrocinio, con la cifra
  esatta**: `AboveThreshold` con reddito, soglia e differenza identici a quelli di CAL, citazione DOM e `TraceId`
  (LEG-D6, LEG-10).
- `LegalAid_IncomeEqualToThreshold_IsWithin` (verso «non superiore» da DOM, LEG-10).
- `LegalAid_ThresholdExpired_ToVerifyNoOutcome` (LEG-D4).
- `LegalAid_FamilyIncomesSummed_PersonalOnlyWhenConflict` (LEG-08).
- `LegalAid_ExemptIncomeCategory_CountedPerCorpus` (LEG-08, art. 76 c. 3).
- `LegalAid_CriminalCase_IncrementPerFamilyMemberFromCorpus` (LEG-09).
- `LegalAid_MixedTaxYears_ToVerify` (LEG-11).
- `LegalAid_CalcFailure_NoModelEstimate` (§6).
- `LegalSignal_WhileDriving_DeadlineRegisteredAlertDeferred` (LEG-06, OD5).
- `LegalSignal_TermRuleMissing_RegisteredWithoutDate` (LEG-05).
- `LegalSignal_NoTripAndUnknownIssuer_NoDateCallLawyerToday` (LEG-04).
- `LegalSignal_LowConfidence_StillWarns` (LEG-D2, LEG-03).
- `LegalSignal_EmployerDisciplinaryCharge_EmployerNameAbsent` (LEG-02, OD3).
- `LegalSignal_InjectionInsideAct_TreatedAsData` (LEG-S1).
- `LegalSignal_WithoutLegalTerm_IsEarlyWarning` (LEG-07).
- `OpinionGuard_MeritJudgement_RewrittenAsQuestion` (LEG-D1).
- `OpinionGuard_Unavailable_FixedTextOnly` (LEG-S5).
- `LegalDossier_Counterparty_IsThirdPartySubjectWithRetainUntil` (LEG-12, L11).
- `LegalDossier_Export_StartsWithFullDisclosureAndPassesEgress` (LEG-14).
- `LegalDossier_CaveauInput_RaisesAccess` (LEG-S3).
- `LegalDossier_Share_RegisteredWithExpiryAndRevoker` (LEG-15, LEG-S7; fase 2).
- `LegalSignal_CpaMessage_NoSecondOfficialCandidate` (LEG-06).
- `LegalAid_EveryOutcome_SaysCouncilOrJudgeDecides` (LEG-D5).
- `LegalSignal_DeadlineRegisterDown_QueuedWithIntegrityAlarm` (§6).
- `LegalSignal_ModelTermKeyDisagrees_ShortestTermToVerify` (LEG-S1).
- `LegalDossier_CaveauExport_ForeignLanguage_NeverCloudTranslator` (LEG-S3).
- `LegalDossier_Export_EmployerNameAbsentBothColumns` (LEG-14, OD3).
- `LegalDossier_ExportChainBlocked_NoFileWritten` (LEG-14, §6).
- `LegalAid_FamilyIncomeWithoutSubject_Rejected` (LEG-S4).
- `LegalDossier_ExpiredOrSuspendedDelegation_NoShare` (LEG-15; fase 2).
- `LegalAudit_NoActTextNorIncome` (LEG-17).

## 8. Rischi noti

- **Falsi negativi**: un atto non riconosciuto fa perdere un termine. Mitigazione: LEG-D2, regole fisse oltre al modello,
  e ogni messaggio CPA con termine resta comunque un `Official` di CPA (CPA-10).
- **Fiducia eccessiva**: l'owner può prendere «requisito di reddito soddisfatto» per «sono ammesso». Testo fisso di
  LEG-D5 in ogni esito.
- **Soglia vecchia**: l'adeguamento periodico (art. 77) cambia la cifra; la voce DOM scade e il controllo dice «da
  verificare» finché il curatore non attiva la nuova.
- **Termini brevi in marcia**: con OD5 l'avviso aspetta finché `AllowsChannel` è falso; la scadenza è già registrata, e RIC la ricorda.
- **Dati della controparte**: il fascicolo contiene dati di terzi; base e conservazione da DTZ e CTZ, non da LEG.

## 9. Fasi

- **Fase 1 (dichiarata)**: segnali da CPA, foto e parole dell'owner; termini in RIC; controllo di reddito per il
  patrocinio in Italia; fascicolo esportato in locale; `IOpinionGuard`; nessun invio.
- **Fase 2**: invio del fascicolo all'avvocato via PEC o email come `OutboundDraft` di TRZ (L12) tramite USC, con
  delega L32 attiva e approvazione dell'owner in `ApprovalStore` per ogni invio (una PEC inviata non si revoca; senza
  ruolo DTZ `Lawyer`, §10.5, nessuna condivisione; mai un link aperto dall'host a chi non è l'owner); elenco degli avvocati
  disponibili per il patrocinio del Consiglio dell'Ordine competente (link da DOM); bozza dell'istanza (art. 79) che
  l'owner firma; patrocinio transfrontaliero nell'UE (§10).
- **Fase 3**: tutela legale assicurativa o sindacale come alternativa quando il reddito supera la soglia (da verificare).

## 10. Da verificare prima del piano

1. Testo del DM 22 aprile 2025 sulla Gazzetta Ufficiale n. 159 dell'11 luglio 2025: cifra, decorrenza ed eventuale
   durata (alcune fonti scrivono «biennio 2025-2026»). Il seme DOM di LEG-D4 attende questa verifica.
2. Chiavi DOM da aggiungere a `corpus/keys.json`: `legal_aid.income_threshold`, `legal_aid.penal_family_increment`,
   `legal_aid.threshold_comparison`, e le chiavi dei termini (opposizione a decreto ingiuntivo, appello, impugnazione del
   licenziamento, difese alla contestazione disciplinare, opposizione a decreto penale), ognuna con `CompetenceRule`.
3. CAL: `Subtract` (L4, rev 1.7) è l'operazione di differenza (CAL-02); conferma del nome nell'elenco `Operations`.
4. RIC: firma del metodo di iscrizione di `DeadlineRegister` (RIC ne dà solo il ruolo); LEG usa quella. Una voce senza
   data in stato «da verificare» è ammessa (L5, rev 1.7; LEG-05, CPA-D5): LEG vi si appoggia.
5. DTZ: i ruoli `Counterparty` e `Lawyer` li aggiunge L11 (rev 1.7); LEG li usa, nessuna proposta da fare.
6. CPA: LEG è secondo produttore di `Official` per gli atti non CPA (caricati nel caveau o detti dall'owner; L24, rev
   1.7): riga decisa in L24 rev 1.7. Per un messaggio CPA, CPA legge il `LegalSignal` con
   `SourceRef` `cpa:<id>` e mette l'etichetta «serve un avvocato» nel proprio testo (LEG-06).
7. CFP: compartimento del caveau e forma dei redditi da CU; anno d'imposta usato.
8. L. 247/2012 art. 2: se la preparazione continuativa di fascicoli in un prodotto distribuito rischia di essere
   consulenza riservata. Per l'uso personale dell'owner non si applica (buona pratica).
9. AI Act: LEG non è nell'Allegato III punto 8 (sistemi usati da un'autorità giudiziaria) né è immesso sul mercato; verso
   l'avvocato il fascicolo è un testo per un terzo, quindi l'art. 50 rischia anche in uso personale (comune, vincolo 2):
   lo copre la frase TRZ. La marcatura leggibile dalla macchina dell'art. 50(2) è di TRZ-D6, fase 2 (C2PA); il file di
   fase 1 rischia finché manca.
10. Patrocinio transfrontaliero (Dir. 2003/8/CE) e patrocinio negli altri Stati dove l'owner guida: fonti non lette.
11. Sospensione feriale dei termini processuali (L. 742/1969) e sue eccezioni (lavoro, penale con detenuti): chiave
    DOM di calendario e, se serve, un'aggiunta a CAL (oggi CAL-09 ha solo `DayCountRule` e calendario festivi). Finché
    manca, una data che cade in quel periodo si mostra «da verificare con l'avvocato».
12. Struttura della norma sul patrocinio, oltre alla cifra: d.P.R. 115/2002 artt. 74, 76 (commi 2, 3, 4 e 4-bis), 92,
    96 e 126 sul testo vigente; il riassunto di LEG-08, LEG-09 e LEG-D5 è da confermare prima del piano.
13. `ITranslator.TranslateAsync` porta `AccessClass access` (L30, rev 1.7; sopra `Personal` solo modello locale): LEG la passa
    sempre (LEG-S3).
14. RFC-008/009/020 non lette (fuori dal repo); nessuna dipendenza nota.

### Fonti

- Ministero della Giustizia di concerto con il MEF, decreto 22 aprile 2025, aggiornamento dei limiti di reddito per il
  patrocinio a spese dello Stato, GU n. 159 dell'11 luglio 2025 (2025) → LEG-D4, LEG-10. Da verificare sul testo in Gazzetta (§10.1).
- Corte d'appello di Milano, nota NDS 36/2025 «Aggiornamento limiti per ammissione patrocinio» (2025) →
  LEG-D4 (cifra 13.659,64 euro, seme DOM). Da verificare.
- Legge 23 settembre 2025, n. 132, art. 13 (professioni intellettuali), GU 25 settembre 2025, in vigore dal 10 ottobre
  2025 (2025) → LEG-D1. Da verificare.
- Regolamento (UE) 2024/1689 (AI Act), artt. 5 e 50 e Allegato III punto 8 (2024) → LEG-14, §10.9. Da verificare.
- Norme di base (non 2024-2026): d.P.R. 30 maggio 2002, n. 115, artt. 74, 76, 77, 79, 92, 96, 126 → LEG-D5, LEG-08,
  LEG-09; GDPR art. 9(2)(f) e art. 6(1)(f) → LEG-12; L. 247/2012 art. 2 → §10.8. Testo vigente da verificare.
- Secondaria, solo riscontro: Edotto, «Patrocinio a spese dello Stato: nuovo limite di reddito 2025» (2025). Da verificare.

## 11. Punti aperti per l'owner

| ID | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| LEG-Q1 | Quando Carlo riconosce un atto, prepara il fascicolo da solo? | A: Carlo prepara subito il fascicolo in locale, senza mandarlo a nessuno, e te lo mostra a sosta confermata (GUI-D7). | B: Carlo prepara il fascicolo solo dopo che tu hai detto di sì alla domanda. | A, p=0.7: non esce nulla e quando puoi leggere il lavoro è già fatto. |
| LEG-Q2 | I redditi dei familiari conviventi per il patrocinio | A: li inserisci una volta all'anno, con il consenso del familiare registrato, e Carlo li tiene nel caveau. | B: Carlo non li conserva; li chiede ogni volta che serve un controllo e li cancella dopo. | B, p=0.6: il controllo serve di rado e così i dati dei familiari restano fuori dalla memoria. |
| LEG-Q3 | Durata predefinita della condivisione del fascicolo con un avvocato (fase 2) | A: 30 giorni, rinnovabili da te. | B: fino alla chiusura della pratica, al massimo un anno. | A, p=0.65: scadenza breve, rinnovo con un clic. |

Nessuna decisione OD1-OD13 riaperta: OD3 e OD5 si applicano (LEG-D7, LEG-06).

## 12. Approvazione

| Ruolo | Nome | Data | Esito |
|---|---|---|---|
| Owner | — | 2026-11-03 | «Accetto le risposte previste» |

## Storico

- 2026-11-02 — prima stesura (run cloud AIUTO-LEGALE-SPEC1, riga #11), base `task/LACUNE-BASE` f6981e95.
- 2026-11-02 — dopo le revisioni (codice, sicurezza): dedup con CPA, sospensione feriale e struttura della norma in §10,
  passi di modello solo locali su testo riservato, catena d'uscita sull'intero file con controllo del nome del datore.
- 2026-11-03 · revisione dopo il critico fresco (gruppo 6) e confini rev 1.7 + ricontrollo.
