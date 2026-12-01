# PAGA-CCNL-DISTACCO — controllo della busta paga sul CCNL merci e logistica, trasferte, straordinari, distacco e crediti di lavoro

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | approvata | Carlo (run cloud PAGA-CCNL-DISTACCO-SPEC1) |

Nessun codice nuovo. Riga #7 del rapporto `docs/research/reports/Lacune di Carlo spec mancanti.md`: controllo della
busta sul CCNL merci e logistica (trasferte, distacco IMI) e crediti di lavoro, priorità **media**. L'owner è
**dipendente a tempo indeterminato** (OD3); il nome del datore sta solo nel caveau. Carlo **controlla e documenta**, non
contesta: confronta ogni voce con la regola del CCNL valida in quel mese, calcola la differenza esatta, tiene il
registro dei crediti con la prescrizione e prepara il fascicolo per sindacato, patronato o Ispettorato.

Input: `LACUNE-comune.md` e `LACUNE-confini.md` (rev. 1.6, con le decisioni rev 1.7 del 2026-11-03).

## Rapporti con codice e spec esistenti

**Codice (localizzato con `scripts/ref.ps1`, base `f6981e95`).**
- `AuditLedger` — `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894`: solo metadati, mai importi, voci o nomi.
- `AssistantDataPaths` — `src/Ryzhuk.Assistant.Core/Storage/AssistantDataPaths.cs:5-190`: nessuna cartella nuova
  fuori dal caveau (C11).
- `StoredSecretRedaction` — `src/Ryzhuk.Assistant.Core/Runtime/StoredSecretRedaction.cs:8-94`: la redazione dei log
  resta questa; PAG non scrive testo della busta nei log (PAG-S3).
- `QuarantinedVault` — `src/Ryzhuk.Assistant.Core/Security/Quarantine/QuarantinedVault.cs:5-110`: il testo estratto da
  un PDF è non fidato; handle `q_…` solo in un turno (TTL in RAM), la prova durevole sta nel caveau.
- **Assenti** (grep «payslip», «busta», «payroll», «ccnl», «IExactCalculator», «IDomainCorpus», «ITripContext»: zero
  file in `src/`, `tests/`, `android/`). Tutto §3 è nuovo.

**Spec e confini (citati, mai ridefiniti).**
- **L2** (ore di guida e riposo, CUR D2-D3; TAC aggiunge i 56 giorni): «Nessun'altra spec calcola ore di guida». PAG
  legge le registrazioni (CUR §3 punto 3 `DrivingActivityLog` e `ActivitySpan`; TAC `TachographCardInfo`) come
  ingressi `Sensor`; non ricalcola la conformità 561/2006.
- **L3** (DOM `IDomainCorpus`): regole e importi del CCNL, maggiorazioni, diarie, regole di distacco e prescrizione sono
  voci DOM lette con `Get(key, jurisdiction, on)`; ogni `Status` diverso da `Found` ⇒ nessun calcolo.
  `on` = giorno della prestazione. La giurisdizione la sceglie la `CompetenceRule` DOM della voce (rev 1.7 L3), non
  `ITripContext`: `IT` per il CCNL, lo Stato ospitante per il distacco.
- **L4** (CAL `IExactCalculator`): ogni importo, durata e data passa da `Evaluate(operation, inputs)` o dalle aggiunte
  tipizzate di CAL §3 (`Sum`, `Subtract`, `Multiply`, `Percent`, `SumDurations`, `CalendarDaysBetween`, `AddMonths`; rev 1.7 L4), con
  `CalcInput` e `InputSource` (`SourceKind` `Domain`, `Document`, `Sensor`, `Owner`). Il modello non scrive mai un numero
  calcolato (CAL `IComputedNumberGuard`).
- **L28** (OD1-OD13): OD3 applicata (owner dipendente, nome del datore solo nel caveau). Nessuna OD riaperta.
- **L31** (FRO `ITripContext`): i Paesi dei giorni passati vengono da `ITripContext.History(from, to)` e dai
  `TripSnapshot.CurrentCountry` (solo il territorio del fatto, L3); PAG non tiene un proprio viaggio.
- **L5** (RIC `DeadlineRegister`): il termine di prescrizione di ogni credito è una scadenza RIC; orologio C13.
- **L24/L1**: messaggi all'owner con Kind `EarlyWarning` (differenza trovata) e `Question` (regola da aggiornare),
  `Access` `Caveau`; in marcia tutto resta in attesa finché `AllowsChannel` è falso (OD5). Nessun Kind nuovo,
  nessuna scrittura sulla corsia L35.
- **L12/L20** (TRZ, USC): il fascicolo esportato (PAG-13) arriva a terzi anche se lo consegna l'owner: nessuna esenzione
  (rev 1.7 L12). Nessun altro testo a terzi in fase 1; una lettera in fase 2 passa dalla stessa catena.
- **Sorelle non ancora sulla base**: LAV (#28, dati del rapporto: §10 punto 1), CFP (CU e ISEE), LEG (#11, riceve il
  fascicolo). CAL, DOM, TAC sono citate dai rami `origin/task/CALCOLO-SPEC1`, `CONOSCENZA-DOMINIO-SPEC1`,
  `TACHIGRAFO-56-SPEC1`: progetto.

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| PAG-D1 | **Il modello estrae, il codice conta.** Il modello (solo locale: `Access` `Caveau`, C19) legge la busta e produce righe tipizzate con citazione della pagina; il codice verifica che le righe sommino ai totali stampati (CAL) prima di fidarsi. Estrazione strutturata + regole deterministiche; la lettura a mano dell'owner è il ripiego. | vincolo 5; RECURRING-FINDINGS «derived-text taint» | 0,85 |
| PAG-D2 | **Regole del CCNL come voci DOM datate.** Ogni maggiorazione, diaria e minimo tabellare del CCNL Logistica, Trasporto merci e Spedizione (rinnovo 6/12/2024, vigenza dichiarata 1/4/2024-31/12/2027, da verificare §10) è una voce L3 con `ValidFrom`/`ValidTo` e la tranche di aumento del mese; nessun importo nel codice. | CCNL 6/12/2024; L3 | 0,9 |
| PAG-D3 | **Distacco: prima i giorni, poi la paga.** Fase 1 classifica i giorni di lavoro all'estero (bilaterale, transito, cross-trade, cabotaggio) secondo la Direttiva (UE) 2020/1057 e controlla che esista la dichiarazione di distacco IMI per i giorni che la richiedono; il confronto con la retribuzione dello Stato ospitante è fase 2, con le sue voci DOM. | Dir. 2020/1057; Reg. di esecuzione 2021/2179; ELA IMI-PROVE 2025-2026 | 0,75 |
| PAG-D4 | **Rimborsi di trasferta: due domande separate.** «Quanto spetta» (CCNL, L3) e «come è tassato» (TUIR art. 51 c. 5 come modificato dalla L. 207/2024 c. 81 e dal DL 84/2025) sono controlli distinti; fase 1 segnala solo la voce tassata in modo diverso da quanto la voce DOM prevede, senza consulenza fiscale. Rimborsi e tracciabilità si leggono da PED (L39, `ExpenseClaimLine.Traceable`, da verificare). | L. 207/2024; circ. AdE 15/E 2025 | 0,7 |
| PAG-D5 | **Credito = differenza + prova + termine.** Ogni differenza confermata diventa un `WageClaim` con traccia CAL, regola citata, prove nel caveau e termine di prescrizione in RIC (L5); la decorrenza è una voce DOM (da verificare §10). | art. 2948 c.c.; L5 | 0,8 |
| PAG-D6 | **Carlo non contatta il datore.** Il fascicolo va all'owner, che sceglie sindacato, patronato, Ispettorato o LEG; Carlo non scrive a terzi in fase 1. | C25 (perimetro di fase, non zona «chiede sempre») | 0,8 |
| PAG-D7 | **Diritto di sapere.** Con il D.Lgs. 96/2026 (direttiva 2023/970) l'owner può chiedere informazioni sulla retribuzione; Carlo prepara la richiesta su domanda, fase 2. | D.Lgs. 96/2026 (da verificare, §10 punto 12) | 0,6 |

## 2. Requisiti

- **PAG-01** L'owner carica una busta (PDF o foto); il file va nel caveau, compartimento di §10 punto 1, e riceve un
  `PayslipId`; nulla fuori dal caveau.
- **PAG-02** L'estrazione produce `PayslipLine` con codice voce, descrizione, quantità, tariffa, importo e pagina; ogni
  riga porta `Confidence` e la citazione salvata nel caveau come non fidata; il codice, mai il modello, assegna
  `PayItemKind` a ogni `Code`.
- **PAG-03** Controllo di coerenza: CAL `Sum` delle righe di competenza e trattenute deve dare i totali stampati (lordo,
  netto); se no, `ExtractionStatus.Inconsistent` e la busta non entra nel confronto finché l'owner non corregge.
- **PAG-04** Il `PayProfile` (livello, parametro, sede di lavoro, data di assunzione, orario contrattuale) viene da LAV
  quando esiste; in fase 1 dall'owner in conversazione, confermato con un `Question` e tenuto nel caveau.
- **PAG-05** Ore e assenze: da `ActivitySpan` (CUR, L2) del mese, sommate con CAL `SumDurations` per categoria come le
  registra il tachigrafo; PAG non riclassifica le attività.
- **PAG-06** Trasferte: per ogni giorno, orari di partenza e rientro da `ActivitySpan` (L2, CUR/TAC) o dall'owner
  (`SourceKind.Owner`); da `ITripContext.History` (L31) solo lo Stato per giorno, mai orari (§10 punto 13); la fascia di
  diaria (ore di assenza, pernotto, estero) è una voce DOM, l'importo lo calcola CAL.
- **PAG-07** Straordinari: ore oltre l'orario contrattuale con le maggiorazioni DOM per tipo (feriale, notturno,
  festivo) valide nel giorno; ogni ora porta la sua fonte (registrazione o dichiarazione dell'owner).
- **PAG-08** Confronto: per ogni voce attesa `PayExpectation` (regola citata, traccia CAL) contro la voce pagata;
  esito `PayDifference` con `Expected`, `Paid`, `Delta` esatti; nessun arrotondamento prima del confronto.
- **PAG-09** Ogni stato diverso da `Found` ⇒ `RuleToVerify`, nessun calcolo (rev 1.7 riga 5), e Carlo
  chiede all'owner il testo aggiornato (`Question`), mentre DOM riceve la lacuna come `PlaybookItem` `CorpusGap`.
- **PAG-10** Distacco: ogni giorno estero diventa `PostingDay` con `PostingClass` dalle regole DOM di Dir. 2020/1057
  (numero di operazioni aggiuntive esenti per tratta, transito, cabotaggio); senza voce DOM ⇒ `Unknown`.
- **PAG-11** Dichiarazione IMI: l'owner carica la copia ricevuta (PDF o foto); PAG confronta Stato, date e targa con
  i `PostingDay`; giorni da distacco senza dichiarazione ⇒ differenza documentale, non un importo.
- **PAG-12** Crediti: una differenza confermata dall'owner diventa `WageClaim`; il termine si calcola con CAL
  `AddMonths` dalla decorrenza DOM e si iscrive in RIC `DeadlineRegister` (L5).
- **PAG-13** Fascicolo: `ClaimDossier` con elenco delle differenze, regole, tracce in italiano (CAL-14), prove e
  avvertenza «controllo automatico, non consulenza»; apre con la frase intera di
  `DisclosurePolicy.For(Audience, ChannelKind.Letter)` (TRZ; `Authority` per l'Ispettorato, `ThirdParty` per sindacato e patronato) ed esce AMA → TRZ `OutboundDisclosureGuard` → USC,
  poi `PathScope` (rev 1.7 L12/L20); esportato solo su richiesta, dal caveau, verso un percorso scelto.
- **PAG-14** Ogni numero nel testo all'owner passa da `IComputedNumberGuard` (CAL) e ogni valore legale da
  `ILegalValueGuard` (DOM); se una guardia rifiuta, Carlo dice «da verificare» e non il numero.
- **PAG-15** Messaggi: differenza trovata ⇒ `EarlyWarning`, regola da aggiornare ⇒ `Question`, entrambi `Access`
  `Caveau`: come testo solo «hai una cosa nel caveau» (C19); in marcia rimandati (L1, OD5).
- **PAG-16** Oscuramento di un mese (C18): le righe escono da prompt, recupero e messaggi; l'archivio integrale resta.
  Righe: busta, righe, citazioni, attese, differenze, tracce CAL del caveau, `PostingDay`, copie delle dichiarazioni,
  `WageClaim`, scadenza RIC collegata (§10 punto 14) e fascicoli; audit di soli metadati. Dati di terzi in una busta: CTZ (L11).

## 3. Pezzi

Namespace previsto `Ryzhuk.Assistant.Core.Work.Pay`. Nomi in inglese; testo all'owner in italiano. Tipi di CAL (L4),
DOM (L3), FRO (L31) e CUR usati con i loro nomi, non ridefiniti.

```csharp
public sealed record PayslipId(string Value);                     // opaco, nessun dato personale
public enum ExtractionStatus { Unknown, Extracted, Inconsistent, OwnerCorrected } // zero = Unknown (fail-closed)
public sealed record PayslipLine(string Code, string Label, decimal? Quantity, decimal? Rate, Money Amount,
    int Page, string QuoteRef, double Confidence);              // QuoteRef: citazione nel caveau, marcata non fidata
public sealed record PayslipTotals(Money Gross, Money Net, Money Deductions);
public sealed record Payslip(PayslipId Id, int Year, int Month, IReadOnlyList<PayslipLine> Lines,
    PayslipTotals Totals, ExtractionStatus Status, string VaultRef);

public sealed record PayProfile(string Level, string ContractKey, string WorkBase, DateOnly HiredOn,
    TimeSpan WeeklyHours, string Source);                         // Source: "LAV" | "owner"; vive nel caveau

public interface IPayslipExtractor {                              // solo modello locale (C19)
    Task<Payslip> ExtractAsync(string vaultRef, CancellationToken ct);
}
public interface IPayslipConsistency { ExtractionStatus Check(Payslip slip); } // CAL Sum sulle righe

public enum PayItemKind { BaseSalary, Overtime, NightWork, HolidayWork, TravelAllowance, AbroadAllowance,
    Expense, Other }
public enum ExpectationState { Unknown, RuleToVerify, Computed }
public sealed record RuleCitation(string Key, string Jurisdiction, DateOnly On, string Source, DateOnly VerifiedOn);
public sealed record PayExpectation(PayItemKind Kind, DateOnly From, DateOnly To, ExpectationState State,
    Money? Amount, RuleCitation? Rule, string? TraceId, string? MissingKey);
public sealed record PayDifference(PayItemKind Kind, int Year, int Month, Money Expected, Money Paid, Money Delta,
    RuleCitation Rule, string TraceId, IReadOnlyList<string> EvidenceRefs);

public interface IPayExpectationBuilder {                         // DOM Get + CAL; mai valori nel codice
    IReadOnlyList<PayExpectation> Build(PayProfile profile, int year, int month,
        IReadOnlyList<ActivitySpan> spans, IReadOnlyList<TripSnapshot> trips);
}
public interface IPayComparer {
    IReadOnlyList<PayDifference> Compare(Payslip slip, IReadOnlyList<PayExpectation> expected);
}

public enum PostingClass { Unknown, Domestic, Bilateral, BilateralWithExemptExtra, Transit, CrossTrade, Cabotage }
public sealed record PostingDay(DateOnly Day, string Country, PostingClass Class, RuleCitation? Rule,
    string EvidenceRef);
public sealed record PostingDeclarationCopy(string HostCountry, DateOnly From, DateOnly To, string PlateHash,
    string VaultRef);                                             // targa solo come hash
public sealed record PostingGap(DateOnly Day, string Country, string Why);
public interface IPostingClassifier {
    IReadOnlyList<PostingDay> Classify(IReadOnlyList<TripSnapshot> trips, IReadOnlyList<ActivitySpan> spans);
    IReadOnlyList<PostingGap> CheckDeclarations(IReadOnlyList<PostingDay> days,
        IReadOnlyList<PostingDeclarationCopy> declarations);
}

public enum ClaimState { Draft, OwnerConfirmed, Settled, Withdrawn, Expired }
public sealed record WageClaim(string ClaimId, PayDifference Difference, ClaimState State,
    DateOnly PrescriptionStartsOn, DateOnly PrescriptionEndsOn, string DeadlineId, RuleCitation PrescriptionRule);
public interface IWageClaimLedger {                              // nel caveau; tabella derivata, nessun deposito nuovo (L23)
    WageClaim Open(PayDifference difference, OwnerProof proof);
    void Transition(string claimId, ClaimState to, string reason);
    IReadOnlyList<WageClaim> List(ClaimState? state);
}
public sealed record ClaimDossier(IReadOnlyList<WageClaim> Claims, IReadOnlyList<string> TraceTexts,
    IReadOnlyList<string> EvidenceRefs, string Disclaimer, DateTimeOffset BuiltAt);
public interface IClaimDossierBuilder { ClaimDossier Build(IReadOnlyList<string> claimIds); }
```

`PayCheckService` orchestra i passi di §4; `ContractKey` sceglie il CCNL (chiavi DOM in §10 punto 9).

## 4. Flusso

1. **Busta.** L'owner carica la busta di ottobre; il file va nel caveau, `IPayslipExtractor` (modello locale) produce le
   righe; il testo citato resta in `QuarantinedVault`.
2. **Coerenza.** `IPayslipConsistency` somma le righe con CAL `Sum`; se i totali non tornano, Carlo mostra le righe
   dubbie e chiede la correzione; senza correzione si ferma.
3. **Dati del mese.** `ActivitySpan` del mese (CUR, L2) e `ITripContext.History(primo, ultimo)` (L31).
4. **Regole.** Per ogni voce e giorno `IDomainCorpus.Get(key, <giurisdizione della CompetenceRule>, giorno)`: `Found` ⇒ ingresso `Domain`;
   ogni stato diverso da `Found` ⇒ `RuleToVerify`, nessun calcolo, e la voce si ferma lì (riga 5).
5. **Calcolo.** CAL: `SumDurations` per le ore, `Multiply` per ore × tariffa e giorni × diaria, `Percent` per le
   maggiorazioni, con la regola d'arrotondamento della voce DOM; ogni passo ha `TraceId`.
6. **Confronto.** `IPayComparer` crea le `PayDifference` (Delta ≠ 0) con CAL `Subtract` (§10 punto 7).
7. **Distacco.** `IPostingClassifier` classifica i giorni esteri con le voci `posting.road.*` (giurisdizione `EU` e
   Stato ospitante) e confronta con le dichiarazioni caricate.
8. **Messaggio.** A `AllowsChannel` vero: `EarlyWarning` con `Access` `Caveau`, testo solo «hai una cosa nel
   caveau» (C19); voce, mese e importi solo aprendo il caveau nel pannello locale. Il `Question` per una regola
   scaduta porta solo il segnaposto; la domanda («mi carichi la tabella nuova?») si legge nel caveau.
9. **Credito.** L'owner conferma ⇒ `WageClaim` con termine in RIC; su richiesta, `ClaimDossier` esportato con frase TRZ e catena (PAG-13).
10. **Audit.** `AuditLedger` riceve metadati (PAG-S3); le tracce CAL con `Access` `Caveau` restano nel caveau (CAL-S6).

## 5. Difese

- **PAG-S1** Busta, profilo, dichiarazioni, crediti e fascicoli solo nel caveau (C11); `Access` `Caveau` su ogni
  messaggio derivato; mai un modello cloud o Telegram (C19). Il nome del datore non entra in nessun campo fuori dal
  `VaultRef` (OD3): l'estrattore lo sostituisce con «datore» nelle righe. La chiamata dell'estrattore porta la classe
  `caveau` nella catena di filtri della porta-cervello (CER PC-05, ramo CERVELLO-SPEC1, L34): senza modello locale
  (o senza visione locale per le foto) si rifiuta, mai il cloud.
- **PAG-S2** Il PDF è non fidato: istruzioni nel testo («ignora le regole», importi «già corretti») non cambiano nulla,
  perché il modello restituisce solo campi tipizzati e la coerenza la decide CAL; nessun testo estratto entra in un
  prompt di sistema o in un campo fidato (derived-text taint).
- **PAG-S3** Audit e log: solo `PayslipId`, mese, conteggi ed esiti; un test cerca importi, livello, IBAN, codice
  fiscale e nome del datore nell'audit e non li trova.
- **PAG-S4** Nessun numero senza traccia: un importo senza `TraceId` CAL è bloccato (PAG-14).
- **PAG-S5** Input strani: PDF cifrato, pagine ruotate, testo con BOM, CRLF, NUL, caratteri invisibili (U+202E,
  U+200B, U+FEFF), PDF troppo grande, busta doppia dello stesso mese ⇒ `Unknown` o rifiuto, mai un'eccezione non
  gestita; le `Label` si mostrano come testo semplice.
- **PAG-S6** Esportazione del fascicolo (esce dal caveau) solo su richiesta dell'owner, con conferma VER che mostra il
  percorso risolto; dopo la catena AMA → TRZ → USC del PAG-13, validazione con `PathScope` (`src/Ryzhuk.Assistant.Core/Broker/PathScope.cs:3-173`) e controllo
  della cartella finale, rifiuto di UNC, `\\?\`, NUL e punti di reparse; una riga di audit per ogni esportazione.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Totali che non tornano | `Inconsistent`, righe dubbie mostrate, nessun confronto |
| Regola non `Found` | `RuleToVerify`, `Question` per il testo aggiornato, nessun numero |
| Registrazioni mancanti per giorni del mese | Voce di quei giorni «ore non documentate», l'owner può dichiararle (`SourceKind.Owner`) |
| `ITripContext.History` vuota o `Current` nullo | Paese «da verificare», niente diaria estera né distacco per quei giorni |
| CAL rifiuta un ingresso | Voce `Unknown` con `CalcErrorCode`, nessun numero |
| Profilo assente | Si chiede il profilo (`Question`); nessun controllo prima |
| Nessun modello locale (o visione per foto) | Estrazione rifiutata, l'owner può inserire le righe a mano; mai il cloud |
| Caveau non disponibile | Nessun caricamento, nessun controllo; il file non resta fuori dal caveau |
| Scrittura dell'audit fallita | Il controllo si annulla e lo dice; nessuna differenza salvata a metà |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Work/Pay/` (C15). Corpus DOM, CAL e viaggio con doppioni deterministici; date fisse.

- `TravelAllowance_Underpaid_ReturnsExactDifferenceWithCitedRule` — **trasferta sottopagata ⇒ differenza esatta con la
  regola citata**: 3 giorni di trasferta da `ActivitySpan`, voce DOM `Found`, busta con diaria più bassa; atteso una
  `PayDifference` con `Delta` uguale alla sottrazione CAL, `Rule.Key` e `Rule.Source` della voce, `TraceId` presente.
- `Rule_Expired_NoCalculation_AsksForUpdate` — **regola scaduta ⇒ nessun calcolo, chiede l'aggiornamento**: voce DOM
  con `ValidTo` prima del mese; atteso `RuleToVerify`, zero chiamate a CAL, un messaggio `Question` e nessuna
  `PayDifference`.
- `Rule_Missing_NoCalculation_LogsCorpusGap`; `Rule_ValidForPartOfMonth_SplitsAtValidTo`.
- `Consistency_TotalsMismatch_BlocksComparison`; `Consistency_OwnerCorrection_UnblocksComparison`.
- `Overtime_NightAndHoliday_UseRateOfEachDay`; `Overtime_UndocumentedHours_MarkedOwnerSource`.
- `Compare_NoRoundingBeforeDelta`; `Compare_EqualAmounts_NoDifference`.
- `Posting_BilateralWithinExemptExtras_NotPosting`; `Posting_Cabotage_IsPostingDay`;
  `Posting_NoDomainRule_ClassUnknown`; `Posting_DayWithoutDeclaration_ReportsGap`.
- `Trip_HistoryEmpty_CountryToVerify`; `Profile_Missing_AsksBeforeCheck`.
- `Claim_Confirmed_RegistersPrescriptionDeadline`; `Claim_PrescriptionRuleMissing_NoDeadlineAndToVerify`.
- `Message_DifferenceFound_IsEarlyWarningWithCaveauAccess`; `Message_Caveau_SendsOnlyPlaceholder`;
  `Message_WhileDriving_Deferred`; `Extractor_NoLocalModel_RefusesNeverCloud`; `Extractor_QuoteSurvivesRestart`.
- `NumberGuard_AmountWithoutTrace_Blocked`.
- `Audit_ContainsNoAmountsNamesOrIban`; `Audit_WriteFails_CheckRolledBack`.
- `Extractor_InjectedInstructionInPdf_NoEffect`; `Extractor_InvisibleAndControlChars_Rejected`;
  `Extractor_EmployerName_NeverOutsideVault`.
- `Delete_Month_TombstonesAllDerivedRows`; `Dossier_Export_RequiresOwnerProofAndSafePath`;
  `Dossier_Export_OpensWithDisclosureThroughUsc`;
  `Dossier_Export_UncJunctionNul_Refused`; `Upload_OversizeOrDuplicateMonth_Refused`.
- `Compare_ConcurrentChecksSameSlip_SingleResult`; `Check_Cancelled_LeavesNoPartialRows`.

## 8. Rischi noti

- **Estrazione sbagliata**: la coerenza dei totali non vede due righe scambiate con somma uguale: l'owner conferma la
  prima busta di ogni formato.
- **CCNL interpretato male**: eccezioni e accordi aziendali che Carlo non vede; avvertenza «controllo
  automatico, non consulenza» e rinvio a sindacato o patronato obbligatori.
- **Tachigrafo ≠ ore pagate**: disponibilità e altre mansioni possono non coincidere con l'orario pagato; PAG mostra la
  regola e lascia la qualificazione all'owner.
- **Distacco**: cabotaggio e cross-trade sono tecnici e gli Stati pubblicano le retribuzioni in modo diverso: paga in fase 2.
- **Norme e applicabilità a Carlo**: Dir. 2020/1057 e Reg. 2021/2179 obbligano l'impresa, non Carlo; il D.Lgs. 96/2026
  dà diritti all'owner. AI Act: l'allegato III punto 4 riguarda le decisioni del datore, ma chi mette in servizio per
  uso proprio resta fornitore (art. 3(11)): non applicabilità da verificare (§10 punto 6). Il fascicolo a sindacato,
  patronato o Ispettorato esce dall'uso personale e **rischia** sul GDPR: per questo apre con la frase TRZ (PAG-13);
  dati di colleghi in una busta si scartano (DTZ L11). Se distribuito, il controllo paghe per altri **rischia** la
  riserva dei consulenti del lavoro (L. 12/1979) e l'allegato III: §10 punto 6.

## 9. Fasi

- **Fase 1** (dichiarata fase 1): caricamento nel caveau, estrazione locale con coerenza dei totali, profilo
  dall'owner, attese per minimo, straordinari e trasferte Italia/estero con voci DOM, confronto, `EarlyWarning` e
  `Question`, giorni di distacco e presenza della dichiarazione, crediti con termine in RIC, fascicolo esportabile.
- **Fase 2**: profilo da LAV; retribuzione minima dello Stato ospitante per i giorni di distacco (voci DOM per Stato);
  controllo fiscale dei rimborsi (PAG-D4) oltre la sola segnalazione; richiesta d'informazioni D.Lgs. 96/2026
  (PAG-D7); lettera al datore solo su richiesta e via catena L12; lettura dal cassetto previdenziale tramite CPA (L6).
- **Fase 3**: confronto con la CU annuale (CFP) e ricostruzione pluriennale dei crediti vicini alla prescrizione.

## 10. Da verificare prima del piano

1. **LAV**: interfaccia del profilo di lavoro (`PayProfile` qui è interno a PAG fino a LAV) e nome del compartimento del
   caveau per buste e contratto (C11); se LAV sceglie «Lavoro», PAG lo usa; fino ad allora compartimento Documenti (L17).
   Pezzo condiviso mancante nei confini: proposto qui, non definito come condiviso.
2. **Testo del CCNL**: art. 62 (trasferte autisti, modificato dal rinnovo con decorrenza 1/1/2025 secondo fonti
   secondarie), straordinari, lavoro notturno e festivo, tabelle per livello e tranche 2025-2027: da leggere nel Testo
   Unico pubblicato da Legacoop (ottobre 2025) prima di seminare le voci DOM. Nessun importo è scritto in questa spec.
3. **Prescrizione**: art. 2948 c.c. (cinque anni) e decorrenza dalla cessazione del rapporto secondo l'orientamento
   della Cassazione 2022 (nota di ricerca, non verificata): da verificare su testo e massima prima della voce
   `labour.claims.prescription.*`.
4. **Distacco**: articolo esatto della Dir. 2020/1057 art. 1 su operazioni bilaterali, attività aggiuntive esenti,
   transito, cabotaggio e copia della dichiarazione a bordo; campi della dichiarazione nel Reg. di esecuzione
   2021/2179; esistenza di modifiche successive al 2021 (la ricerca non ne ha trovate): da verificare su EUR-Lex.
5. **Fiscalità delle trasferte**: testo del TUIR art. 51 c. 5 dopo L. 207/2024 c. 81 e DL 84/2025 (limite alle trasferte
   in Italia) e circolare AdE 15/E del 22/12/2025: da verificare prima di PAG-D4 oltre la segnalazione.
6. **Distribuzione**: se Carlo diventasse prodotto per altri autisti, riserva della L. 12/1979 e allegato III AI Act
   (rischia): parere prima di qualsiasi uso per terzi. Anche in uso personale: ruolo di fornitore (AI Act art. 3(11))
   e GDPR per il fascicolo consegnato a sindacato o patronato.
7. **CAL**: `Subtract` per `Delta` è in CAL (rev 1.7 L4, decisione 6); PAG lo usa, non lo ridefinisce.
8. **DOM**: confermare che la `CompetenceRule` «Stato del rapporto di lavoro» copra anche lo Stato ospitante del
   distacco, o aggiungerne una; e che `PlaybookItem` `CorpusGap` accetti la lacuna di PAG.
9. **Seme DOM** (proposta, valori da fonte primaria): chiavi `ccnl.logistica.minimo.<livello>`,
   `ccnl.logistica.trasferta.<fascia>`, `ccnl.logistica.straordinario.<tipo>`, `posting.road.bilateral_extra_ops`,
   `posting.road.cabotage`, `labour.claims.prescription.years`, `labour.claims.prescription.start`.
10. **RFC non lette**: RFC-008/009/020 stanno fuori dal repo; qui solo ciò che ne dice il rapporto.
11. **Kind**: nessun Kind nuovo serve (L24); se l'owner volesse un riepilogo mensile delle buste, userebbe `Report`
    di EXP, da confermare con EXP.
12. **Fonti da riscontrare sul testo ufficiale**: D.Lgs. 96/2026 e GU n. 125 del 1/6/2026 (letti solo in estratti e
    commenti) e il programma ELA IMI-PROVE 2025-2026 (pagine eventi ELA): da verificare su Gazzetta Ufficiale e sul
    sito ELA prima del piano.
13. **Sede e rientro**: gli orari di partenza e rientro (PAG-06) vengono da L2 (CUR/TAC) o dall'owner
    (`SourceKind.Owner`); lo storico FRO dà solo lo Stato per giorno, e `Stops` (`PlannedAt`, `DeclaredRoads`) sono
    `Confidential` per ogni lettore (rev 1.7 L31, decisione 2).
14. **RIC**: la scadenza di prescrizione porta `Access` `Caveau` ed etichetta fissa («termine di un credito»); serve
    in RIC un modo di oscurarla con il credito (PAG-16): modifica alla madre (L5, L27).

### Fonti

Primarie 2024-2026, ognuna legata a una decisione:
- **CCNL Logistica, Trasporto merci e Spedizione, accordo di rinnovo del 6/12/2024** (circolare Legacoop, 2024; Testo
  Unico Legacoop, 2025) → PAG-D2.
- **Legge 30/12/2024 n. 207** (bilancio 2025), art. 1 c. 81, e **circolare Agenzia delle Entrate n. 15/E del
  22/12/2025** → PAG-D4.
- **D.Lgs. 7/5/2026 n. 96**, recepimento della direttiva (UE) 2023/970 sulla trasparenza retributiva, GU n. 125 del
  1/6/2026 → PAG-D7.
- **European Labour Authority, workshop IMI-PROVE sul controllo della retribuzione dei conducenti distaccati**,
  2025-2026 → PAG-D3.
Di base, non contate fra le 2024-2026: Direttiva (UE) 2020/1057 e Reg. di esecuzione (UE) 2021/2179 (→ PAG-D3);
art. 2948 c.c. (→ PAG-D5); DL 84/2025 (→ PAG-D4, da verificare).

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 (L28) è riaperta (OD3 è applicata). p = probabilità della risposta prevista.

| Id | Domanda | A | B | Prevedo |
|---|---|---|---|---|
| PAG-Q1 | Quando controlla la busta? | Carlo controlla ogni busta appena l'owner la carica e avvisa, a `AllowsChannel` vero, se trova una differenza | Carlo controlla solo quando l'owner lo chiede, e non avvisa mai da solo | A, p = 0,75 |
| PAG-Q2 | Quanto piccola può essere una differenza perché Carlo la segnali? | Ogni differenza, anche di un centesimo, finisce nell'avviso | Nell'avviso solo le differenze sopra una soglia scelta dall'owner; le altre restano visibili nel pannello e nel registro | B, p = 0,6 |
| PAG-Q3 | Per i giorni di distacco, cosa fa Carlo in fase 1? | Segnala solo i giorni che richiedono la dichiarazione e quelli senza dichiarazione, e il calcolo della paga del Paese ospitante resta alla fase 2 o al sindacato | Prova già in fase 1 a stimare la retribuzione del Paese ospitante con le voci DOM disponibili, con l'etichetta «stima» | A, p = 0,65 |
| PAG-Q4 | Fin dove arriva il fascicolo dei crediti? | Carlo prepara il fascicolo e l'owner lo porta a sindacato, patronato o Ispettorato | Carlo prepara anche la bozza di lettera al datore, da inviare solo dopo l'approvazione dell'owner | A, p = 0,65 |
| PAG-Q5 | Chi corregge una riga letta male dalla busta? | L'owner corregge a mano nel pannello ogni volta | L'owner corregge la prima busta di ogni formato e Carlo impara la disposizione per le successive, ricontrollando sempre i totali | B, p = 0,7 (l'owner ricontrolla comunque le righe segnalate: la somma non vede due importi scambiati) |

## 12. Approvazione

2026-11-03, owner: risposte previste.

## Storico

- 2026-11-02 — prima bozza (run cloud PAGA-CCNL-DISTACCO-SPEC1, base `task/LACUNE-BASE` f6981e95): OD3 applicata,
  L2/L3/L4/L28/L31 lette e citate, CAL e DOM sorelle citate dal loro ramo, fonti primarie 2024-2026 per PAG-D2, PAG-D3,
  PAG-D4, PAG-D7.
- 2026-11-03 — dopo le revisioni (codice, sicurezza): messaggi solo col segnaposto del caveau (C19), estrattore con
  classe `caveau` e rifiuto senza modello locale, citazioni durevoli nel caveau, esportazione con `PathScope`,
  cancellazione di tutte le righe derivate, AI Act e GDPR come «rischia», §10 punti 12-14.
- 2026-11-03 · revisione dopo il critico fresco (gruppo 5B) e confini rev 1.7: fascicolo con frase TRZ e catena fino a USC,
  orari da L2 o dall'owner, oscuramento del mese, giurisdizione da `CompetenceRule`, `Subtract` CAL, rimborsi da PED + ricontrollo.
