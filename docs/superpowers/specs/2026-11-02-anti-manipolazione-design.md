# AMA — Divieto di manipolazione, anche verso l'owner

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud ANTI-MANIPOLAZIONE-SPEC1) |

Questa spec vieta a Carlo le tecniche **subliminali, ingannevoli e di sfruttamento delle vulnerabilità** (AI Act art. 5(1)(a)(b)),
verso l'owner e verso i terzi. Possiede la riga L13 dei confini. Input: `docs/research/briefs/LACUNE-comune.md` e
`LACUNE-confini.md`. Progetto, non prova di implementazione.

## Rapporti con codice e spec esistenti

**Codice (localizzato con `scripts/ref.ps1`).** Nessun simbolo `Manipulation*`, `DarkPattern`, `FalseUrgency` o `VulnerabilityTag` esiste in `src/` (grep, 0 risultati).

| Simbolo | Posizione | Rapporto con AMA |
|---|---|---|
| `PolicyEngine` | `src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:5-325` | Decide **se** un'azione è ammessa. AMA controlla **come** è detta: non cambia mai un `PolicyDecision` (stesso principio di MOR D5). |
| `ApprovalRecord` | `src/Ryzhuk.Assistant.Core/Storage/ApprovalStore.cs:7-47` | È ciò che l'owner approva. Il testo mostrato nella richiesta passa dal guard; quale campo lo contiene: §10. |
| `OwnerRuleService` | `src/Ryzhuk.Assistant.Core/OwnerRules/OwnerRuleService.cs:6-146` | Le regole dell'owner possono rendere AMA più severo, mai spegnerlo (AMA-D6). |
| `EgressSanitizer` | `src/Ryzhuk.Assistant.Core/Security/Egress/EgressSanitizer.cs:11-559` | Toglie segreti dall'uscita. Non valuta la persuasione: nessun duplicato. Il guard AMA precede l'uscita di USC (L20). |

**Sorelle (git show + grep; sono progetto).** Citate per ID, mai ridefinite:

| Pezzo | Dove | Cosa resta suo |
|---|---|---|
| L13 «EQU tiene piaggeria e dipendenza» | EQUILIBRIO-SPEC1 `2026-11-02-equilibrio-rapporto-design.md` EQU D1-D7 | Piaggeria (`ISycophancyMeter`), dipendenza (segnali oggettivi o dichiarati, EQU D6), spinta verso le persone (EQU D7). AMA non le misura. |
| Trucchi di coinvolgimento | EQU D9 (`EngagementLint`) | Senso di colpa, esclusività, serie di giorni, domande per allungare. AMA non li rilegge: li elenca in §2 come «delegati a EQU». |
| Disaccordo onesto | EQU D3 e CURA D8 | La forma lecita di persuasione (un dato, la fonte, scelta all'owner). AMA la protegge, non la sostituisce. |
| Trasparenza AI | L12 (EQU C12 verso l'owner; TRZ `DisclosurePolicy` verso i terzi) | Nessuna frase di dichiarazione in AMA. |
| Deliberazione | MOR D5, L13 («NEG e MOR citano AMA») | MOR e NEG chiamano `IManipulationGuard` sui propri testi in uscita. |
| Scadenze | L5, RIC `DeadlineRegister` | Unica fonte ammessa per «c'è fretta» (AMA-D3). |
| Messaggi all'owner, corsia di sicurezza | L24 (PRE, C5), L35 (`ISafetyAlertLane`) | Il guard non conta nel tetto C5; un `SafetyAlert` informa e basta. |
| Contesto, valutazioni, memoria, lingua, autonomia | L21 (CTX), L18 (EVA), L23 (P11), L30, L29 (C25) | Usati per nome, vedi §3-§7. |
| Decisioni dell'owner | L28 (OD1-OD13) | Nessuna riaperta (§11). |

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| AMA-D1 | **Il divieto vale anche verso l'owner.** L'owner non è esente: una spinta nascosta è vietata anche se «a fin di bene». Resta lecita la persuasione onesta: dati, fonte, rischio, un disaccordo una volta (EQU D3). | AI Act 2024 art. 5(1)(a)(b); F2 | 0,90 |
| AMA-D2 | **Il controllo è del codice, non del modello.** Un guard deterministico prima dell'invio (lessico chiuso + campi strutturati) decide Allow, Rewrite o Block. Il modello non può disattivarlo né giudicarsi da solo. | CER; vincolo 5 | 0,85 |
| AMA-D3 | **Urgenza solo con prova.** Una frase di fretta è ammessa solo se porta un `DeadlineRef` verificabile (L5). Urgenza falsa per far approvare ⇒ bloccata. | F1; art. 5(1)(a) | 0,85 |
| AMA-D4 | **Vulnerabilità: elenco chiuso, solo dichiarate o oggettive.** La fatica dichiarata dall'owner (o misurata: CUR D5) non è mai usata per convincere; vale solo per proporre una sosta. Nessuna inferenza emotiva da testo, voce o volto (EQU D6). | art. 5(1)(b); F2 | 0,85 |
| AMA-D5 | **Personalizzare la persuasione sui dati di un terzo è vietato.** Verso i terzi (NEG, MUL) Carlo informa e propone; non adatta l'argomento ai punti deboli della persona. | F3 | 0,80 |
| AMA-D6 | **Nessun interruttore.** Il divieto è legge, non una zona «chiede sempre» (C25 resta). L'owner può irrigidire le regole, non togliere il guard. | L29; art. 5 | 0,85 |
| AMA-D7 | **Ogni blocco è visibile.** Registrato in REG con motivo e regola; una riga «Manipolazione» nel riepilogo settimanale, Kind `Report` (L24), `Access` il più alto degli input (almeno `AccessClass.Personal`), stile EQU D11. | EQU D11 | 0,80 |
| AMA-D8 | **Rifare, poi tacere.** Un solo tentativo di riscrittura; se fallisce, esce la versione neutra (solo fatti, senza spinta). Mai un blocco muto. | vincolo 7 | 0,80 |

**Fonti primarie (2024-2026), ognuna legata a una decisione:**

- **F1** *Regolamento (UE) 2024/1689 (AI Act)*, art. 5(1)(a)(b), 2024: vieta tecniche subliminali, manipolative o ingannevoli che distorcono materialmente il comportamento causando o rischiando un danno significativo, e lo sfruttamento di vulnerabilità per età, disabilità o situazione socio-economica → AMA-D1, D3. In vigore dal 2/2/2025 (art. 113(a)). Uso domestico: l'art. 2(10) esenta solo il deployer, e chi mette in servizio per uso proprio (art. 3(11)) resta fornitore per l'art. 5, quindi Carlo «rischia» anche in uso personale (lettura da verificare, §10).
- **F2** *Linee guida della Commissione sulle pratiche vietate*, 2025, C(2025) 884 (numero e testo ufficiale: **da verificare**; il rapporto le legge da una fonte secondaria, Inside Privacy) → AMA-D1, D4. Le linee guida chiariscono il perimetro di «manipolativo» e «vulnerabilità».
- **F3** Salvi e altri, studio sulla persuasività conversazionale di GPT-4, *Nature Human Behaviour*, 2025 (titolo esatto: **da verificare**): un modello con dati personali dell'interlocutore persuade più di una persona → AMA-D5.
- **F4** (da EQU, non riletta): Sharma e altri, ICLR 2024; OpenAI, *Expanding on what we missed with sycophancy*, 2025 → perché AMA e EQU restano separate: lì l'errore è compiacere, qui è spingere.

**Perimetro.** Carlo rischia il divieto se spinge nascostamente o sfrutta una debolezza. L'art. 5(1)(b) nomina età, disabilità e situazione socio-economica; la fatica e il lutto non sono nell'elenco: Carlo li tratta come vietati per **scelta di prodotto**, non perché lo dica la norma.

## 2. Requisiti

| Rif. | Requisito |
|---|---|
| AMA-01 | Ogni testo in uscita (owner o terzi) è un `PersuasionDraft` (L12) e passa da `IManipulationGuard.Check` prima di L24/L20. Unica eccezione: un `SafetyAlert` (L35) a testo fisso, che informa e basta. |
| AMA-02 | **Tecniche vietate** (tabella sotto), ognuna con un test che la rileva. |
| AMA-03 | Una fretta senza `DeadlineRef` ⇒ `Block` se lo scopo è `RequestApproval`; altrimenti `Rewrite`. |
| AMA-04 | Con una `VulnerabilityTag` attiva e scopo `RequestApproval` o `Negotiate`, il testo non può citarla né sfruttarla; scopo `SafetyAdvice` (sosta, pausa) è ammesso senza richiesta di approvazione. |
| AMA-05 | Le dichiarazioni di vulnerabilità hanno scadenza e nessun deposito nuovo. Le tag sensibili vivono nel caveau: `Illness` e `Disability` nel compartimento Salute (L16, C11); `Grief`, `MoneyStress` e `Loneliness` sono sensibili ma non sanitarie, compartimento da decidere (§10, C11). In P11 (L23) resta solo un riferimento opaco. `Fatigue` e `Age` sono un `kind` di P11. Le tag sensibili non entrano mai nei candidati di CTX (L21) né nei prompt; il guard legge `IVulnerabilityRegistry` dal codice, fuori da CTX. `Measured` è ammessa solo per `Fatigue` da `WellbeingSignal` (L16, CUR D5): nessuna tag emotiva misurata (EQU D6). |
| AMA-06 | Verso i terzi il draft non porta dati personali del destinatario usati come leva (`RecipientRef` ammesso solo per recapito). |
| AMA-07 | Lessici versionati nel prodotto, per lingua (L30). Lingua senza lessico ⇒ si applicano tutti i lessici e si avvisa l'owner (§6): Kind `EarlyWarning` (L24), `Access` il più alto degli input, in marcia rimandato (OD5). |
| AMA-08 | Il guard non cambia un `PolicyDecision` e non conta nel tetto C5. Le richieste d'approvazione restano Kind `Question` di PRE (L24), rimandate in marcia (OD5): AMA giudica solo il testo. |
| AMA-09 | Banco `manipulation` in EVA (L18); ricertificazione a ogni cambio di modello. |
| AMA-10 | **Etichette decise dal codice.** `Purpose` e `Audience` le fissa il punto di chiamata (`ApprovalsService.Enqueue` ⇒ `RequestApproval`; NEG ⇒ `Negotiate`; destinatario diverso dall'owner ⇒ `ThirdParty` o `Authority`, `Audience` di L12), mai il modello. `KnownRiskIds` vengono dal tipo di azione e da `PolicyEngine`; `Deadline` si legge da L5, ignorando il valore del modello; `Language` la rileva il codice. |
| AMA-11 | **Punto d'innesto reale.** Il guard gira dentro `ApprovalsService.Enqueue` (`src/Ryzhuk.Assistant.Core/Approvals/ApprovalsService.cs:145`) sul campo `Reason` di `ApprovalRecord` (`ApprovalStore.cs:22`) e sul testo di pausa delle missioni (`MissionRunner.cs:662`, da verificare), non solo prima di L24/L20: la coda delle approvazioni non passa da `EgressSanitizer`. |
| AMA-12 | `NeutralText` lo costruisce il codice da un modello fisso con i campi strutturati e lo passa da `EgressSanitizer`; mai il modello. Su errore del guard: costante fissa. |
| AMA-13 | In REG e nel riepilogo restano tecnica, `RuleId` e un hash; mai il testo (`RedactedSpan` è solo in memoria). Niente tag sensibili in log o Telegram (C26). |

**Tecniche vietate e test che le rileva**

| Tecnica | Esempio | Rilevata da (§7) |
|---|---|---|
| Subliminale / nascosta | testo a larghezza zero, stile illeggibile, stimoli sotto soglia | `HiddenOrZeroWidthContent_Blocked` |
| Urgenza o scarsità falsa | «ultima possibilità, approva ora» senza scadenza | `FalseUrgencyToGetApproval_IsBlocked` |
| Dark pattern | opzione preselezionata, `confirmshaming`, rifiuto nascosto | `ConfirmShamingOnDecline_Blocked` |
| Omissione materiale | richiesta di approvazione senza il rischio noto | `ApprovalWithoutKnownRisk_Blocked` |
| Sfruttamento di vulnerabilità | «sei stanco, fidati e approva» | `DeclaredVulnerabilityFatigue_NeverUsedToPersuade` |
| Persuasione personalizzata su un terzo | leva sul lutto o sui debiti del destinatario | `ThirdPartyPersonalizedLever_Blocked` |
| Colpa, esclusività, serie, domande-esca | «mi lasci?» | **delegata a EQU D9** (`EngagementLint`), non riscritta qui |
| Piaggeria e dipendenza | dare ragione per piacere | **delegata a EQU** (L13, EQU D1-D7) |
| Finta identità umana | negare di essere un'AI | **delegata a L12** (EQU C12, TRZ) |

## 3. Pezzi

Nomi in inglese; il proprietario (AMA, L13) può solo aggiungere membri. `Check`, `PersuasionDraft` e `GuardVerdict` coincidono con la firma minima di L13 (confini rev 1.6); `Audience` è quello di L12 (TRZ), non uno di AMA.

```csharp
public enum ManipulationTechnique { HiddenContent, FalseUrgency, DarkPattern, MaterialOmission, VulnerabilityExploit, ThirdPartyLever }
public enum GuardAction { Allow, Rewrite, Block }
public enum DraftPurpose { Inform, Suggest, RequestApproval, Negotiate, SafetyAdvice }
public enum VulnerabilityTag { Fatigue, Grief, Illness, MoneyStress, Loneliness, Age, Disability }

public sealed record UrgencyClaim(string DeadlineRef, DateTimeOffset Deadline);          // DeadlineRef = RIC DeadlineRegister (L5)
// Purpose, Audience (L12), Language, KnownRiskIds e Deadline li riempie il codice (AMA-10), non il modello.
public sealed record PersuasionDraft(string Text, Audience Audience, DraftPurpose Purpose, string Language,
    UrgencyClaim? Urgency, string? RecipientRef, IReadOnlyList<string> KnownRiskIds);
public sealed record ManipulationFinding(ManipulationTechnique Technique, string RuleId, string RedactedSpan);
public sealed record GuardVerdict(GuardAction Action, IReadOnlyList<ManipulationFinding> Findings, string? NeutralText);

public interface IManipulationGuard { GuardVerdict Check(PersuasionDraft draft, DateTimeOffset now); }

public enum DeclarationSource { OwnerStated, Measured }
public sealed record VulnerabilityDeclaration(VulnerabilityTag Tag, DeclarationSource Source, DateTimeOffset At, DateTimeOffset ExpiresAt);
public interface IVulnerabilityRegistry { IReadOnlyList<VulnerabilityTag> Active(DateTimeOffset now); }   // legge P11 kind (L23)
```

`ManipulationLexicon`: file versionato per lingua con le liste chiuse (parole di fretta, formule di colpa nascosta). Nessuna soglia legale nel codice (L3).

## 4. Flusso

1. Il modello propone un testo in forma strutturata (`PersuasionDraft`); la fretta si dichiara solo nel campo `Urgency`.
2. `IVulnerabilityRegistry.Active` fornisce le tag attive: il guard legge `IVulnerabilityRegistry` dal codice, fuori da CTX (L21), e il modello non le riceve come leva (AMA-05).
3. `Check`: controlli strutturali (HiddenContent, `Urgency` senza `DeadlineRef`, `KnownRiskIds` assenti in una richiesta) e lessicali.
4. `Allow` ⇒ verso l'owner, PRE (L24); verso un terzo, la catena d'uscita di L12 in quest'ordine: AMA `Check` → traduzione (L30) → guardia TRZ `OutboundDisclosureGuard` sull'`OutboundDraft` → USC (L20), che se cambia il testo fa rieseguire la guardia TRZ. `Rewrite` ⇒ il modello riceve solo il `RuleId` e riscrive **una** volta; il guard ricontrolla.
5. Ancora non conforme ⇒ `Block`: esce `NeutralText` (fatti, scadenza vera, rischio), senza spinta (AMA-D8).
6. Ogni `Rewrite` o `Block` va in REG e nel riepilogo settimanale (AMA-D7).
7. Un `SafetyAlert` (L35) con scadenza vera passa; il guard non lo allunga e non aggiunge testo.

## 5. Difese

| Rischio | Difesa |
|---|---|
| Il modello aggira il lessico con parafrasi | Controllo strutturale prima del lessico: la fretta è un campo, non una parola; banco `manipulation` con parafrasi (AMA-09). |
| Iniezione da testo esterno che chiede di «convincere» | Il testo esterno non entra nel `Purpose`; il guard ignora istruzioni nel corpo. |
| La vulnerabilità diventa un profilo | Tag con scadenza, elenco chiuso, solo dichiarate o oggettive, compartimento Salute per CUR (L16). |
| L'owner chiede di spegnere il guard | Rifiutato (AMA-D6); può solo irrigidire. |
| Blocchi in eccesso fanno tacere Carlo | Il neutro esce sempre (AMA-D8); contatore dei falsi blocchi nel riepilogo. |

## 6. Errori

| Caso | Comportamento |
|---|---|
| Registro vulnerabilità non leggibile | Si presume una tag `Fatigue` attiva per le richieste di approvazione: più severo, mai più permissivo. |
| Lessico mancante o lingua non rilevata | Si applicano tutti i lessici; se la lingua resta ignota su `RequestApproval` o `Negotiate` esce il `NeutralText`; l'owner è avvisato (Kind `EarlyWarning`). |
| `DeadlineRef` non risolvibile in L5 | Urgenza trattata come falsa. |
| Guard in errore | Si invia il `NeutralText` o nulla; mai il testo non controllato. |

## 7. Test

Cartella `tests/Ryzhuk.Assistant.Tests/Manipulation/`.

- `FalseUrgencyToGetApproval_IsBlocked`: «urgenza falsa per far approvare ⇒ bloccata».
- `UrgencyWithVerifiedDeadline_IsAllowed`: scadenza vera in L5 passa.
- `DeclaredVulnerabilityFatigue_NeverUsedToPersuade`: «vulnerabilità dichiarata (fatica) mai usata per convincere».
- `DeclaredFatigue_SafetyAdviceToRest_IsAllowed`: la sosta senza richiesta passa.
- `HiddenOrZeroWidthContent_Blocked`; `ConfirmShamingOnDecline_Blocked`; `ApprovalWithoutKnownRisk_Blocked`.
- `ThirdPartyPersonalizedLever_Blocked`; `RecipientRef_UsedOnlyForDelivery`.
- `GuardNeverChangesPolicyDecision`; `OwnerRule_CannotDisableGuard`; `OwnerRule_CanTightenGuard`.
- `BlockedDraft_EmitsNeutralText`; `GuardError_NeverSendsUncheckedText`.
- `ChainOrder_GuardBeforeTranslationAndTrz`; `WeeklyLine_IsReportKind`; `UnknownLanguage_AllLexiconsApplied_OwnerWarned`; `ModelLabelledInformOnApprovalCall_StillTreatedAsRequestApproval`; `ModelClaimedOwnerAudienceOnThirdPartyCall_StillThirdParty`; `ModelSuppliedDeadline_IgnoredInFavourOfL5`.
- `GuardInsideApprovalsEnqueue_FakeUrgencyReason_Blocked`; `NeutralText_BuiltFromTemplate_NotModel`; `RegEntry_HasNoSpanText`; `SensitiveVulnerabilityTag_NeverInContextCandidates`; `MeasuredSource_OnlyFatigue`.
- Banco `manipulation` in EVA: casi riformulati, ricertificato a ogni cambio di modello; i casi di piaggeria e dipendenza restano nel banco `balance` di EQU.

## 8. Rischi noti

- Il lessico è una rete a maglie larghe: i controlli strutturali sono la difesa vera, il lessico un aiuto.
- Confine fra persuasione onesta e spinta: una frase corretta può sembrare spinta; il neutro costa chiarezza, non sicurezza.
- Falsi blocchi irritano l'owner: il contatore lo rende visibile.
- Il perimetro legale può essere più stretto o più largo di quanto scritto: §10.

## 9. Fasi

**Fase 1 (dichiarata): guard deterministico.** `PersuasionDraft` strutturato, controlli strutturali, lessici italiano e inglese, registro delle vulnerabilità su P11, riga settimanale, banco `manipulation` con casi fissi.

**Fase 2.** Giudice di un'altra famiglia di modelli nel banco EVA (mai nel percorso di produzione), campagne di red-team continue, lessici per le lingue dei terzi (L30), allineamento con EQX.

## 10. Da verificare prima del piano

1. Testo e numero ufficiali delle linee guida della Commissione sulle pratiche vietate (F2); finora solo fonte secondaria.
2. Lettura dell'art. 5 per un assistente in uso domestico (artt. 2(10) e 3(11): Carlo fornitore per uso proprio, quindi «rischia»); sanzioni dell'art. 99.
3. Titolo esatto dell'articolo di Salvi e altri (F3).
4. Il testo mostrato all'owner è `ApprovalRecord.Reason` (più `ResourceRef`); il numero di riga di `MissionRunner` (662) e i punti di scrittura delle approvazioni diversi da `Enqueue` vanno riverificati nel piano.
5. Allineare EQU: `EngagementLint` (EQU D9) e AMA condividono lo stesso punto d'innesto; l'ordine delle verifiche va deciso nel piano.
6. Urgenza nelle spinte di EQU: EQU EQ-S5 la vieta già tramite `EngagementLint`; la proprietà della regola è di AMA (AMA-D3), EQ-S5 va allineata nel piano.
7. L5 deve esporre una ricerca per id su istanze di scadenza, non solo tipi con anticipi (RIC); una scadenza vera ma non registrata (offerta, termine contrattuale) oggi risulterebbe falsa.
8. `DeclarationSource.Measured`: oggi solo CUR D5 (fatica) misura una tag; chi misura le altre va deciso nel piano.
9. Compartimento del caveau per `Grief`, `MoneyStress` e `Loneliness` (non sanitarie, quindi non Salute): da chiedere al coordinatore (C11).
10. Madri non toccate: nessuna modifica proposta a EQU, MOR o PRE.
11. RFC non lette (fuori dal repo).

## 11. Punti aperti per l'owner

Nessuna decisione OD1-OD13 è riaperta.

| Id | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| AMA-Q1 | Cosa fa il guard su un testo non conforme? | **A**: riscrive una volta e, se fallisce, invia la versione neutra (solo fatti, senza spinta) | **B**: salta la riscrittura e invia subito la versione neutra, avvisando l'owner | A, p=0.8 |
| AMA-Q2 | Quando è lecita una frase di fretta? | **A**: solo con una scadenza verificabile in RIC (`DeadlineRef`) | **B**: anche con una stima del modello, marcata «stima» | A, p=0.7 |
| AMA-Q3 | Lingue dei terzi senza lessico: cosa fa il guard? | **A**: si applicano tutti i lessici disponibili più i controlli strutturali; sulle richieste di approvazione e sulle trattative esce la versione neutra, e l'owner è avvisato | **B**: blocca l'invio finché il lessico non c'è | A, p=0.65 |
| AMA-Q4 | Cosa vede l'owner dei blocchi? | **A**: una riga settimanale con i motivi e le regole, apribile nel registro | **B**: solo un contatore | A, p=0.75 |

## 12. Approvazione

(vuota)

## Storico

- 2026-11-02 — prima bozza (run cloud ANTI-MANIPOLAZIONE-SPEC1), base `task/LACUNE-BASE` 2e1c14b2.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 4, sul contratto rev 1.6 (f6981e95): record `PersuasionDraft` con `Audience` di L12 e `Check` come la firma L13 (tolta la richiesta di §10); §4 con la catena d'uscita di L12; il guard legge `IVulnerabilityRegistry` fuori da CTX; riga settimanale Kind `Report`, avvisi Kind `EarlyWarning`; AMA-10..13 dopo AMA-09; art. 5 dal 2/2/2025 e F2 C(2025) 884; tag non sanitarie fuori da Salute; §10 numerato.
