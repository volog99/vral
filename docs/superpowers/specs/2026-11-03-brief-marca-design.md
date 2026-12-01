# BRIEF-MARCA — una pagina di marca per linea d'affari

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud BRIEF-MARCA-SPEC1) |

Riga #122 del rapporto «Carlo affari creatività e software»: una pagina approvata dall'owner con pubblico, tono, promesse
ammesse e vietate, parole da non usare; tutti i contenuti la seguono. Un brief per una sola linea d'affari. Sigla della spec BRM, prefisso degli ID MRC (dichiarato qui una volta).
Questa spec non possiede nessuna riga Lnn dei confini: legge L1, L4, L8, L12, L13, L23, L24, L27.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (`powershell -NoProfile -File scripts/ref.ps1 <Simbolo>`):

| Simbolo | Dove | Uso qui |
|---|---|---|
| `MemoryKinds` | `src/Ryzhuk.Assistant.Core/Memory/MemoryModels.cs:3-11` | ammette solo `decision`, `session_summary`, `preference`: il kind `brand_brief` è un cambio di P11 (L23), §10 punto 5 |
| `MemoryHistoryEntry` | `src/Ryzhuk.Assistant.Core/Memory/MemoryModels.cs:66-80` | storia dei valori: ogni versione del brief resta leggibile |
| `MemoryService.Promote` | `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:205-254` | modello dell'approvazione: la classe sale solo per atto dell'owner (`ActionOrigin`) |
| `ProfileService` | `src/Ryzhuk.Assistant.Core/Profile/ProfileService.cs:6-260` | modello di «proposta → accettazione dell'owner» con audit e arresto d'emergenza; il profilo di Carlo non è il brief di una linea |

Cercati e **non trovati** da `ref.ps1` (non si assume che esistano): `BrandBrief`, `PlatformRules`, `OwnerProof`,
`DisclosurePolicy`, `ChannelKind`, `ActionGateway`, `SpendGate`, `MandateStore`. Sono progetto di altre spec, non codice.

**Spec e confini** (progetto, non prova di implementazione):
- **Madre: GUS** (gusto ed estetica, `2026-11-02-gusto-estetica-design.md`), citata per ID e sezione (L27): `ITasteModel`
  (§3, pezzo 4), `TasteDomain.Text`, GR-10 (criteri propri di Carlo, mai esperienza vissuta), GD8 (il gusto non cambia fatti).
  Non è ridefinita: il gusto dell'owner resta di GUS; il brief è della **linea**, non dell'owner (MRC-D7).
- L12: `DisclosurePolicy.For(Audience, ChannelKind)` → `Disclosure(Required, Text, Reason)` (TRZ). MRC non scrive frasi di dichiarazione.
- L4: CAL `IExactCalculator`: scadenze e durate con `AddDays` (CAL-09), importi con `Money` (CAL-D4); MRC non somma date né importi a mano.
- L13: `IManipulationGuard.Check(PersuasionDraft, now)` → `GuardVerdict(Action, Findings, NeutralText?)` (AMA). MRC non elenca tecniche vietate.
- L23: P11 è l'unico deposito; MRC aggiunge un `kind`, nessuna tabella di verità.
- L27: MRC estende GUS e cita ECO, MAN e VER per ID.
- **Sorelle** (rami `origin/task/<NOME>-SPEC1`, firme lette da lì; citate per sigla e sezione, mai modificate): RPT = REGOLE-PIATTAFORME (#119): `IPlatformRules.Evaluate(Known, actionKind, accountRef, on)` → `PlatformDecision(Verdict, Rule, Constraints, ReasonCode)`, `PlatformVerdict { Allowed, DraftOnly, Blocked, Reread }`, `PlatformRule.DraftsAllowed`, ordine unico di pubblicazione RPT §10.1b; ETC = ETICHETTE-CONTENUTI (#123): `IPublicationGate.EvaluateAsync` → `GateDecision`, `GateToken` (ETC-04); OPX = OPPORTUNITA-ED-ESPERIMENTI (#121): scheda `OpportunityCard`, stato `Promoted` (OPX-02).
- Altre: ECO-D4 (ogni pagamento passa da `ActionGateway` → `SpendGate` ⇒ MAN), MAN-D7 (tetto iniziale nel mandato), L1 (`IDrivingState`), L24 (Kind dei messaggi), VER (`OwnerProof`), FID/STR (`AutonomyLedger`, C25), GUI-D7 (sosta confermata), #124 PUBBLICA-SOCIAL, #144 REGISTRO-PROVENIENZA: ancora senza spec in questa base, §10.

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| MRC-D1 | **Un brief per linea d'affari, un kind di P11.** `BrandBrief` è un `MemoryItem` di kind `brand_brief` (L23), versioni immutabili in `MemoryHistoryEntry`. Nessun altro deposito. | L23, MemoryModels.cs:66-80 | 0,85 |
| MRC-D2 | **Approva l'owner; senza brief approvato niente passa.** In fase 1 Carlo propone e approva solo l'owner con `OwnerProof` (VER); la porta è chiusa per difetto (`NoApprovedBrief`). Non è una zona «chiede sempre» (C25): in fase 2 l'approvazione cresce con la fiducia, `AutonomyLedger` (FID/STR) tipo `marca.approvare`, per le modifiche che stringono; allargare una promessa resta all'owner finché il livello non lo consente (MRC-Q1, §9). | ProfileService, AGENTS, C25 | 0,90 |
| MRC-D3 | **Una promessa ammessa ha una prova datata; ciò che non è provato è vietato.** Una promessa senza `EvidenceRef` valido e non scaduto vale «vietata», non «da pensarci». Un'affermazione non provata rischia la pubblicità ingannevole. | Dir. (UE) 2024/825; FTC 16 CFR 465 | 0,85 |
| MRC-D4 | **Controllo deterministico, il modello solo alza.** Il contenuto dichiara le promesse che usa (`ClaimIds`); la porta confronta liste, parole e classi vietate. Un classificatore a modello può segnalare altro, mai far passare. | CER (indipendenza dal modello) | 0,80 |
| MRC-D5 | **Pubblicazione mista (decisione del capo 2026-11-03).** RPT `IPlatformRules.Evaluate` per (piattaforma, azione, account): solo `Allowed` pubblica; `DraftOnly` ⇒ bozza e pubblica l'owner; `Blocked`, `Reread` o `DraftsAllowed = false` ⇒ niente (nemmeno la bozza se `DraftsAllowed` è falso). MRC non sceglie la modalità: la legge da RPT. | decisione del capo, RPT-D2 | — |
| MRC-D6 | **Nessuna cifra di spesa in questa spec né nel codice.** La perdita massima iniziale di 300 € sta nel mandato MAN (MAN-D7, decisione del capo 2026-11-03). Un contenuto a pagamento passa da ECO-D4. | MAN-D7, ECO-D4 | — |
| MRC-D7 | **Il tono parte da GUS, ma il brief vince sui contenuti.** Carlo propone il tono iniziale leggendo `ITasteModel.ForContext(TasteDomain.Text, …)` solo come ipotesi; l'owner lo cambia. Il brief governa ciò che esce per la linea; GUS governa la chat con l'owner. | GUS GR-10, GD8 | 0,75 |
| MRC-D8 | **Brief cambiato ⇒ coda ricontrollata.** Ogni contenuto in coda porta `BriefVersion`; `Check` gira all'accodamento e di nuovo subito prima di pubblicare; una versione diversa invalida i controlli passati. | — | 0,85 |
| MRC-D9 | **Linee escluse.** Trading, crypto e scommesse: nessun brief si crea (`LineKind` rifiutato). Una linea nuova è una voce di configurazione, non codice. | decisione del capo | — |
| MRC-D10 | **La dichiarazione non si toglie né si riscrive.** Ogni contenuto di Carlo che arriva a terzi apre con la frase di `DisclosurePolicy.For(...)` (L12, nessuna esenzione); il brief può aggiungere etichette (#123), non rimuoverne. | L12, AI Act art. 50 | 0,85 |

## 2. Requisiti

- **MRC-01** Il brief ha: pubblico (a chi si parla), tono, lingue, piattaforme previste, promesse ammesse con prova, promesse vietate (per classe e per frase), parole da non usare, versione e data di approvazione.
- **MRC-02** Una pagina sola per linea (`LineRef`); due linee non condividono il brief.
- **MRC-03** Solo una versione approvata dall'owner è attiva; una proposta nuova non sostituisce la precedente finché non è approvata. Unica eccezione: le `Restrictions` (MRC-Q1), una lista solo-aggiunta di blocchi in più sopra la versione approvata, mai un'altra versione.
- **MRC-04** Ogni promessa ammessa (`AllowedClaim`) ha `EvidenceRef` (fonte, data di verifica, scadenza, calcolata con CAL `AddDays`, L4); scaduta, vale vietata e l'owner è avvisato con un Kind `EarlyWarning` di L24, `Access` il più alto degli input (minimo `Personal`), avviso breve rimandato finché `AllowsChannel` è falso (L1).
- **MRC-05** Classi vietate sempre, indipendenti dal brief: risultati o guadagni garantiti, affermazioni di salute, ambientali generiche senza prova, superlativi e confronti senza prova, scarsità o urgenza false, recensioni e testimonianze inventate, finta persona umana, consigli legali o finanziari.
- **MRC-06** Promessa vietata ⇒ contenuto bloccato (`Block`), con la riga del brief che lo vieta; nessun «forse passa».
- **MRC-07** Parola vietata ⇒ blocco, oppure `NeedsReview` se il brief la marca «da rivedere».
- **MRC-08** Il contenuto passa dalla catena nell'ordine unico di RPT §10.1b: `Evaluate` → livello STR → `IBrandGate` → AMA `IManipulationGuard.Check` (L13) → traduzione → `IBrandGate` di nuovo → TRZ `OutboundDisclosureGuard` → USC (L12) → ETC `GateToken` → audit → … → connettore. Il brief non scavalca AMA. Dopo la traduzione `IBrandGate` gira **di nuovo sul testo finale**, con la lista della lingua di arrivo; il verdetto porta `TextHash` e vale solo per quel testo (la rilettura di AMA dopo la traduzione è proposta in §10 punto 11).
- **MRC-09** Brief cambiato: tutti i contenuti in coda per la linea sono ricontrollati prima di qualsiasi pubblicazione.
- **MRC-10** Pubblicazione: solo se RPT `Evaluate` dà `Allowed` per (piattaforma, azione, account); `DraftOnly` ⇒ bozza all'owner; `Blocked`, `Reread` o `DraftsAllowed = false` ⇒ niente (MRC-D5).
- **MRC-11** Ogni verdetto è nell'audit con versione del brief, `ClaimIds`, esito e motivo.
- **MRC-12** Tutto è dati nel prodotto: cambiare modello non cambia il brief (indipendenza dal modello).
- **MRC-13** Nessun brief per trading, crypto o scommesse (MRC-D9); nessuna cifra di spesa nel codice (MRC-D6).
- **MRC-14** Nessuna affermazione di esperienza vissuta («lo adoro», «lo uso da anni») in nome di Carlo o dell'owner senza fatto registrato.
- **MRC-15** Le classi di MRC-05 hanno un lessico di prodotto per lingua (`ClassLexicon`), non modificabile dal brief: un testo che corrisponde e non è coperto da una promessa ammessa e provata è bloccato anche senza `ClaimIds` dichiarati.
- **MRC-16** Il testo si normalizza (NFKC, caratteri invisibili tolti, simili confusi unificati) prima di ogni confronto; linea, piattaforma e lingua della bozza si controllano contro il brief e contro l'account di pubblicazione, mai dalla sola bozza.

## 3. Pezzi

Tipi di MRC (nessuna riga Lnn posseduta); nomi in inglese; `LineRef` è un identificativo opaco (§10 punto 3).

```csharp
public enum ClaimClass { Performance, Income, Health, Environmental, Comparative, Scarcity, Testimonial, Persona, Advice, Other }
public abstract record BrandClaim(string ClaimId, string Text, ClaimClass Class);
public sealed record AllowedClaim(string ClaimId, string Text, ClaimClass Class,
    EvidenceRef Evidence, ZonedDate CheckedOn, ZonedDate ExpiresOn) : BrandClaim(ClaimId, Text, Class);  // prova obbligatoria per tipo
public sealed record ForbiddenClaim(string ClaimId, string Text, ClaimClass Class) : BrandClaim(ClaimId, Text, Class);
public sealed record BrandBrief(string LineRef, int Version, string Audience, string Tone, IReadOnlyList<string> Languages,
    IReadOnlyList<string> Platforms, IReadOnlyList<BrandClaim> Claims, IReadOnlyList<BannedWord> Banned,
    string? ApprovalRef, DateOnly? ApprovedOn);                          // ApprovalRef = id d'audit della verifica OwnerProof; nullo ⇒ bozza; la versione la assegna il deposito
public sealed record BannedWord(string Pattern, bool ReviewOnly);
public sealed record ContentDraft(string LineRef, string Platform, string Language, string Text,
    IReadOnlyList<string> ClaimIds, int BriefVersion, string TextHash);
public enum BrandAction { Pass, NeedsReview, Block }
public sealed record BrandVerdict(BrandAction Action, IReadOnlyList<BrandFinding> Findings, int BriefVersion);
public sealed record BrandFinding(string Rule, string? ClaimId, string Reason);

public interface IBrandBriefStore {          // vista su P11 (L23), kind brand_brief
    BrandBrief? Active(string lineRef);
    Task<BrandBrief> ProposeAsync(BrandBrief draft, string reason);       // mai attiva da sola
    Task ApproveAsync(string lineRef, int version, string shownBriefHash, OwnerProof proof);  // OwnerProof (VER) + hash di ciò che ha visto; senza prova o hash diverso ⇒ rifiutata
    Task RetireAsync(string lineRef, string reason);
}
public interface IBrandGate {                // deterministico (MRC-D4)
    BrandVerdict Check(ContentDraft draft, DateOnly today);
}
public interface IQueuedContentSource {      // porta in lettura, da riconciliare con #124 (§10 punto 4)
    IReadOnlyList<QueuedContent> ForLine(string lineRef);
}
public sealed record QueuedContent(string QueueId, ContentDraft Draft);
```

- **`BrandBriefService`**: propone (da descrizione dell'owner, da `ITasteModel`, da esempi che l'owner ammira), registra, ritira. Genera `ProposeAsync`, mai `ApproveAsync`.
- **`BrandGate`** (implementa `IBrandGate`): nessuna chiamata al modello; liste normalizzate (MRC-16), `ClaimId` conosciuto e non scaduto, `ClassLexicon` (MRC-15). La scadenza di una promessa è il minimo fra la sua e la data di verifica più la durata configurata (MRC-Q2), con CAL `AddDays` (L4), mai aritmetica propria; la prova deve essere confermata dall'owner e mai `+untrusted`.
- **`BrandRecheck`**: ascolta la nuova versione attiva e rilegge `IQueuedContentSource.ForLine`; ogni elemento con `BriefVersion` diversa ritorna a `Check`.
- **`BrandAdvisor`** (fase 2): classificatore a modello dietro interfaccia; il suo esito è solo `NeedsReview`.
- **Pagina «Marca»** nel pannello: una carta per linea, in italiano; versioni, promesse con scadenza, differenze fra versioni, azioni Approva / Respingi.
- La catena a valle usa `DisclosurePolicy`, `IManipulationGuard` e `PersuasionDraft` come da L12/L13; la bozza verso il trasporto è `OutboundDraft` di TRZ (L12), non un tipo di MRC.

## 4. Flusso

1. L'owner descrive la linea («vendo X a Y»). Carlo propone una pagina con pubblico, tono (ipotesi da GUS, MRC-D7), promesse candidate e parole da evitare; ogni promessa nasce **vietata** finché non ha una prova datata.
2. La proposta all'owner è un Kind `Question` di L24, `Access` il più alto degli input (minimo `Personal`); proposta e rilettura delle differenze fra versioni (più turni) aspettano la sosta confermata (GUI-D7), non il solo `AllowsChannel` vero (L1).
3. L'owner approva la versione con `OwnerProof` (VER); `ApproveAsync` registra la prova e la rende attiva, la precedente resta in storia.
4. Un generatore di contenuti (inserzioni #120, post #124) produce `ContentDraft` con i `ClaimIds` che usa e la `BriefVersion` letta.
5. `BrandGate.Check`: brief assente o non approvato ⇒ Block; versione diversa dall'attiva ⇒ ricontrollo; `ClaimId` ignoto, non ammesso o scaduto ⇒ Block; classe vietata o frase vietata ⇒ Block; parola «da rivedere» ⇒ NeedsReview; altrimenti Pass.
6. Ordine di RPT §10.1b: `Evaluate` → livello STR → `Check` ⇒ Pass ⇒ AMA (L13) ⇒ traduzione ⇒ `Check` sul testo finale (`TextHash`) ⇒ TRZ ⇒ USC (L12) ⇒ ETC `GateToken`; un blocco di AMA vince su MRC; se USC cambia il testo, `Check` e TRZ si rieseguono.
7. Pubblicazione: `Evaluate` `Allowed` ⇒ Carlo pubblica dentro il livello raggiunto; `DraftOnly` ⇒ bozza e pubblica l'owner; `Blocked`, `Reread` o `DraftsAllowed = false` ⇒ niente (MRC-D5). Sempre dopo le etichette di #123 (`GateToken`).
8. Un brief cambiato ⇒ `BrandRecheck` su tutta la coda della linea; ciò che non passa torna all'owner con il motivo.
9. Una promessa ammessa che scade ⇒ avviso `EarlyWarning` di L24 (MRC-04); fino al rinnovo vale vietata.

## 5. Difese

- **MRC-S1** Chiusa per difetto: nessun brief approvato, versione ignota, errore di lettura di P11 ⇒ `Block`.
- **MRC-S2** In fase 1 approva solo l'owner (MRC-D2); contenuto non fidato (pagina web, email, concorrente) non modifica il brief: la proposta nata da testo esterno è marcata `+untrusted` (`MemoryTrust`), non è approvabile in blocco e non genera `Restrictions`.
- **MRC-S3** Il brief non può disattivare AMA, TRZ o USC, né ridurre la frase di L12 (MRC-D10); una promessa «ammessa» che AMA classifica come tecnica vietata resta bloccata.
- **MRC-S4** Nessuna testimonianza o recensione inventata, nessun profilo finto: classe `Testimonial` sempre vietata salvo testo reale con fonte e consenso del terzo (DTZ, L11).
- **MRC-S5** Nessun dato sensibile del brief fuori dai canali permessi; il testo di un avviso non porta cifre di spesa né dati del caveau.
- **MRC-S6** Audit di ogni approvazione, ritiro e verdetto (`AuditLedger`); arresto d'emergenza: con lo stop attivo la porta risponde `Block`.
- **MRC-S7** Il classificatore a modello (fase 2) non vede segreti e il suo esito non cancella un `Block` deterministico.

## 6. Errori

- P11 non risponde ⇒ `Block` con `Reason = brief_unavailable`; si riprova al ciclo dopo.
- `ClaimId` inesistente ⇒ `Block`, finding `unknown_claim`.
- `ApproveAsync` senza prova dell'owner ⇒ rifiutata, audit, nessun cambio.
- Versione approvata mentre il contenuto era in volo ⇒ `BriefVersion` diversa ⇒ ricontrollo, mai pubblicazione sulla versione vecchia.
- Piattaforma assente in RPT ⇒ `DraftOnly` ⇒ bozza all'owner, mai pubblicazione; `Reread` o `Blocked` ⇒ niente (MRC-D5).
- `IQueuedContentSource` non disponibile ⇒ la nuova versione resta in stato «ricontrollo in corso» e nulla si pubblica per quella linea.

## 7. Test

Percorso: `tests/Ryzhuk.Assistant.Tests/Brand/`.

- `BrandBrief_OneActivePerLine_ProposalDoesNotReplaceApproved` (MRC-02, MRC-03)
- `BrandBriefService_NeverApprovesBySelf` (MRC-D2)
- `BrandGate_NoApprovedBrief_Blocks` (MRC-S1)
- `AllowedClaim_WithoutEvidenceOrDates_CannotBeConstructed` (MRC-04: prova obbligatoria per tipo, `ForbiddenClaim` senza prova)
- `BrandMessages_AccessHighestOfInputs_MinPersonal_ProposalWaitsConfirmedStop` (§4 passo 2, L24, GUI-D7)
- `BrandClaimExpiry_NotifiesOwnerAsEarlyWarning_ExpiryViaCalAddDays` (MRC-04, §4 passo 9, L4)
- `BrandBriefStore_ApproveWithoutOwnerProof_Rejected` (MRC-D2, VER)
- `BrandPublish_RptVerdicts_OnlyAllowedPublishes` (MRC-10: `Allowed` pubblica; `DraftOnly` bozza; `Blocked`, `Reread`, `DraftsAllowed=false` niente)
- `BrandChain_OrderFollowsRptUniqueOrder_GateAfterStrBeforeAmaAndAgainAfterTranslation` (MRC-08, RPT §10.1b)
- `BrandApprove_Phase2AutonomyLedgerMarcaApprovare_LooseningStillNeedsOwner` (fase 2, MRC-D2, C25)
- `BrandGate_ExpiredEvidence_ClaimBecomesForbidden` (MRC-04)
- `BrandGate_ForbiddenPromise_ContentBlocked` («promessa vietata ⇒ contenuto bloccato», MRC-06)
- `BrandGate_ForbiddenClass_BlockedEvenIfBriefAllowsIt` (MRC-05)
- `BrandGate_BannedWord_ReviewOnly_NeedsReview` (MRC-07)
- `BrandGate_UnknownClaimId_Blocks` (MRC-S1)
- `BrandRecheck_BriefChanged_QueuedDraftsAreRechecked` («brief cambiato ⇒ coda ricontrollata», MRC-09)
- `BrandRecheck_PublishTime_StaleBriefVersionIsRechecked` (MRC-D8)
- `BrandChain_AmaBlock_WinsOverBrandPass` (MRC-08, L13)
- `BrandChain_DisclosureFirst_NotRemovableByBrief` (MRC-D10, L12)
- `BrandPublish_UnknownPlatform_DraftOnly` (MRC-10, MRC-D5, RPT-03)
- `BrandBriefService_TrustedOnlyGusHypothesis_NotApplied` (MRC-D7)
- `BrandBrief_ForbiddenLineKind_Rejected` (MRC-13)
- `BrandBrief_NoSpendAmountInCode` (MRC-D6: nessuna soglia monetaria nei sorgenti del modulo)
- `BrandTestimonial_WithoutSourceAndConsent_Blocked` (MRC-S4)
- `BrandGate_EmergencyStop_Blocks` (MRC-S6)
- `BrandAudit_EveryVerdictRecordsVersionAndClaims` (MRC-11)
- `BrandGate_PhraseIntroducedByTranslation_Blocked` (MRC-08)
- `BrandGate_ForbiddenClassTextWithoutDeclaredClaims_Blocked` (MRC-15)
- `BrandGate_ZeroWidthAndLookalikeBannedWord_Blocked` (MRC-16)
- `BrandGate_DraftLinePlatformMismatch_Blocked` (MRC-16)
- `BrandBriefStore_ApproveWithStaleHash_Rejected` (approvazione legata a ciò che l'owner ha visto)
- `BrandBriefStore_AnyNonRestrictionChange_RequiresApproval` (MRC-03, ogni campo)
- `BrandRestrictions_UntrustedOrigin_NotApplied` (MRC-S2)
- `BrandGate_ClaimExpiryFarFuture_CappedByConfiguredLifetime` (MRC-04)
- `BrandBrief_UntrustedSource_NotApprovable` (MRC-S2)

## 8. Rischi noti

- Una lista di frasi non coglie ogni promessa ingannevole (parafrasi): la porta ferma ciò che è dichiarato e ciò che il brief elenca; per il resto conta l'approvazione dell'owner, e dove la piattaforma non è nota decide lui (MRC-D5).
- Troppe parole vietate rendono i contenuti inutili: il brief è l'owner a tararlo (§11).
- Il brief può invecchiare: le prove scadono (MRC-04) e l'owner è avvisato, ma un fatto esterno cambiato non lo si vede da solo.
- Una norma letta male: ogni riferimento giuridico qui sotto è «da verificare» prima del piano; diritto = «rischia», mai «viola».
- Il tono ipotizzato da GUS può non adattarsi al pubblico della linea: per questo è solo un punto di partenza.

## 9. Fasi

**Fase 1 (dichiarata):** brief come `MemoryItem`, `BrandBriefService`, `BrandGate` deterministico, `BrandRecheck`, pagina «Marca» in sola proposta/approva, test di §7. Una sola linea attiva, bozze sempre all'owner.
**Fase 2:** approvazione con crescita di fiducia (`AutonomyLedger`, tipo `marca.approvare`, MRC-D2); `BrandAdvisor` (classificatore a modello dietro interfaccia, solo `NeedsReview`); tono suggerito da esempi dell'owner; confronto fra linee; collegamento alle misure di #121 per correggere le promesse deboli.
**Fase 3:** pubblicazione autonoma dove RPT `Evaluate` dà `Allowed`, dentro il livello di fiducia raggiunto (FID, C25).

## 10. Da verificare prima del piano

1. **Riga L40: RPT `IPlatformRules`** (RPT §10.1) con l'ordine unico di pubblicazione (L43, RPT §10.1b) e la posizione di `IBrandGate` (MRC): fra il livello STR e AMA, e di nuovo dopo la traduzione. MRC legge `Evaluate`/`PlatformDecision` solo per ID; le righe L40 e L43 non sono definite qui.
1b. **Riga L41: ETC `IPublicationGate`/`GateToken`** (#123, ETC-04), dopo USC e prima di audit e connettore.
1c. **Riga L44: OPX `CardState.Promoted`** come unica «scheda promossa» per gli altri lettori; `LineRef` (punto 3) nasce da una scheda `Promoted`.
1d. **L4: `Money` (CAL-D4)** obbligatorio per ogni importo e date/durate del codice con CAL `AddDays`; **L1:** `ChannelKind.SocialPost`/`SocialDm` e chiarire «avviso breve rimandato finché `AllowsChannel` è falso» (L1, decisione 1).
2. **Pezzo mancante: #144 REGISTRO-PROVENIENZA.** `EvidenceRef` è un id di memoria P11 con data finché #144 non ha spec; poi punta al registro.
3. **Pezzo mancante: identificativo della linea d'affari** (`LineRef`), proprietario #121/ECO. MRC usa una stringa opaca.
4. **Pezzo mancante: coda di pubblicazione** (#124). `IQueuedContentSource` è una porta minima di MRC, da riconciliare con la coda vera; se #124 ha già il tipo, MRC lo adotta.
5. **P11 (L23):** `MemoryKinds.IsKnown` ammette tre kind (MemoryModels.cs:3-11); `brand_brief` è un emendamento da portare nel piano P11. Alternativa: tabella derivata (C18), con perdita della storia nativa.
6. **`OwnerProof`:** `ref.ps1` non trova `OwnerProof`; la forma della prova sta in VER (confini, `OwnerProof` è la prova di VER). `ApprovalRef` è solo l'id d'audit della verifica.
7. **`ChannelKind`:** per un post pubblico `ChannelKind.SocialPost`, per un messaggio `SocialDm`, per un'inserzione `WebForm`, come RPT e ETC §10.1(b) (proposti a L1, punto 1d). La frase di L12 resta intera e il testo di marca non può toglierla (MRC-D10).
8. **MAN:** la spec MAN non è in questa base; MAN-D7 è citato dalla decisione del capo 2026-11-03.
9. **Norme da leggere prima del piano:** articoli e recepimento italiano di Dir. (UE) 2024/825 (claim ambientali; recepimento entro 27/03/2026 e applicazione dal 27/09/2026, date da verificare); pratiche commerciali scorrette del Codice del consumo (D.Lgs. 206/2005) e D.Lgs. 145/2007 per i professionisti; AI Act art. 50; linee guida AGCOM influencer (delibera 7/24/CONS, 2024, e delibera 197/25/CONS, 2025, come ETC e RPT; testi da verificare); FTC 16 CFR 465 (solo se si vende negli USA). Applicabilità: la linea d'affari è attività del professionista owner, quindi le norme sulle pratiche commerciali si applicano a lui e Carlo è lo strumento; l'AI Act non classifica Carlo ad alto rischio, ma verso i terzi «rischia» l'art. 50 anche in uso personale (vincolo 2 del brief comune).
10. **RFC non letta** (RFC-008/009/020 fuori dal repo): vale ciò che ne dice il rapporto.
11. **Dopo la traduzione** AMA (L13) non rigira sul testo finale; proposta al coordinatore sulla riga L30 (traduzione), non definita qui.

### Fonti

Nessuna ricerca web in questo run: titoli e anni dalla conoscenza del modello e dalle spec sorelle, articoli da verificare (punto 9).
- *Direttiva (UE) 2024/825 sul rafforzamento della protezione dei consumatori per la transizione verde*, 2024 → MRC-D3, MRC-05 (claim ambientali generici).
- *Regolamento (UE) 2024/1689 (AI Act)*, 2024, art. 50 → MRC-D10 (dichiarazione e marcatura dei contenuti sintetici).
- FTC, *Trade Regulation Rule on the Use of Consumer Reviews and Testimonials*, 16 CFR Part 465, 2024 → MRC-S4, MRC-05 (recensioni e testimonianze false; buona pratica fuori dagli USA).
- AGCOM, *Linee guida per gli influencer*, delibera 7/24/CONS, 2024 (testo da verificare) → MRC-D10.
- AGCOM, *Linee guida per gli influencer*, delibera 197/25/CONS, 2025 (citata da ETC-03 e RPT) → MRC-D10 (contenuti commerciali dichiarati; buona pratica se la linea non è un influencer).
- NIST, *AI RMF: Generative AI Profile* (NIST AI 600-1), 2024 → MRC-D4, MRC-S7 (controlli deterministici attorno al modello; da verificare).
- Guardrail di marca come policy-as-code (regole dichiarative, versionate e testate, separate dal modello; strumenti tipo Open Policy Agent, Cedar, NeMo Guardrails), 2024-26 → MRC-D4, MRC-12: avanguardia indicata dalla conoscenza del modello, da verificare con ricerca web prima del piano.
- Rapporto «Carlo affari creatività e software», riga #122, 2026 → perimetro.

## 11. Punti aperti per l'owner

Le decisioni OD1-OD13 e quelle del capo del 2026-11-03 non si riaprono.

| Id | Domanda | A | B | Previsione | p |
|---|---|---|---|---|---|
| MRC-Q1 | Un cambiamento del brief richiede sempre la tua approvazione? (In fase 2 la fiducia, `AutonomyLedger` tipo `marca.approvare`, può togliere l'approvazione per le modifiche che stringono; MRC-D2.) | **A**: ogni modifica ai campi della versione approvata (anche solo una piattaforma o una classe) aspetta la tua approvazione; solo l'aggiunta di blocchi (`Restrictions`: parola o frase vietata in più, mai da contenuto non fidato) vale subito e ti è segnalata nel riepilogo. | **B**: ogni cambiamento, anche restrittivo, aspetta la tua approvazione. | A (FID, C25: aggiungere un blocco non può allargare nulla) | 0,75 |
| MRC-Q2 | Quanto dura una prova di una promessa ammessa? | **A**: 90 giorni di default, rinnovabile; a scadenza la promessa vale vietata finché non la riconfermi. | **B**: 30 giorni, più prudente ma più avvisi. | A (valore di configurazione, non legale) | 0,60 |
| MRC-Q3 | Come leggi il brief? | **A**: una pagina «Marca» nel pannello, in italiano, con differenze fra versioni e pulsanti Approva/Respingi. | **B**: un file di testo, che apri e firmi a mano. | A (pannello, GUS §3 pezzo 9) | 0,70 |
| MRC-Q4 | Una linea in più lingue? | **A**: un brief con elenco lingue e parole vietate per lingua. | **B**: un brief per ogni lingua, trattato come una linea. | A (una pagina per linea, MRC-02) | 0,65 |
| MRC-Q5 | Se il classificatore (fase 2) segnala un dubbio che il controllo fisso non vede? | **A**: il contenuto arriva a te con la nota «dubbio: …» e decidi tu. | **B**: resta fermo e non te lo mostro finché non lo riscrivo. | A (nessuna zona «chiede sempre», ma qui c'è un rischio legale: lo vedi tu) | 0,70 |

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-03 | Carlo (run cloud BRIEF-MARCA-SPEC1) | Prima stesura; base `task/LACUNE-BASE` 30400024. Stato: bozza, da approvare dall'owner. |
| 2026-11-03 | Carlo (fixer) | rev. 1 — correzioni del critico fresco G12 (MRC-D5, MRC-10, §4.7, §6, §10.1; ApproveAsync/OwnerProof; AllowedClaim/ForbiddenClaim; Access e sosta confermata; MRC-D2/Q1 crescita FID; Fonti; scadenza CAL, ChannelKind, prefisso). |
| 2026-11-03 | Carlo (coordinatore) | rev. 1.1 — LOW del ricontrollo G12 sul delta, applicati dal coordinatore. |
| 2026-11-03 | Carlo (coordinatore) | approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti). |
