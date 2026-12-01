# ANNUNCI-A-TETTO — campagne a pagamento solo dentro un mandato di spesa

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud ANNUNCI-A-TETTO-SPEC1) |

Riga #125 del rapporto «Carlo affari creatività e software»: campagne a pagamento solo dentro un mandato, create in pausa,
budget dal mandato, nessun pubblico discriminatorio. Prefisso `ADT`. Non possiede nessuna riga Lnn; legge L4, L8, L9, L10, L20, L23.

## Rapporti con codice e spec esistenti

**Confini.** Legge L8 (MAN, sede unica del mandato: «ogni spesa passa da MAN»), L4 (CAL: `Sum`, `Multiply`, `Subtract`,
`Divide`, decisione 6), L9 (credenziali: ECO-D4, STR ST-S2; SSB aggiunge la rotazione), L10 (STP `EmergencyStop`), L20 (USC:
nulla esce senza passare da lì), L23 (P11: nessun deposito nuovo). Usa senza ridefinire: L1 (`IDrivingState`, decisione 1), L3 (DOM `IDomainCorpus`: valori e liste vietate),
L12 (TRZ `DisclosurePolicy`: frase di dichiarazione; «decisione N» = riga N di `LACUNE-decisioni-rev17.md`), L24 (Kind `Question`, `EarlyWarning`, `Report`; `Access` più alto degli input), L35 (`ISafetyAlertLane`, corsia di sicurezza: solo STP, EME, CRI, DIV; ADT non vi scrive).

**Spec sorelle** (progetto, non prova; lette con `git show` + grep):
- ECO `2026-11-02-economia-carlo-design.md` (ramo `origin/task/ECONOMIA-SPEC1`): ECO-D4 «un solo cancello di spesa … `ActionGateway` →
  `SpendGate` → `MandateStore` → iniettore»; ECO-D6 «nessun tetto nel codice»; ECO-D14 «nessun effetto discriminatorio». ADT li estende.
- MAN `2026-11-02-mandato-spesa-design.md` (`origin/task/MANDATO-SPESA-SPEC1`): `ISpendMandateStore.CheckAsync`/`ConsumeAsync`/`TightenAsync`,
  `SpendIntent`, `MandateCheck`; MAN-D7 «nessun tetto nel codice», MAN-D8 «solo l'owner crea o allarga», MAN-09 contenuto non fidato.
- SMC `2026-11-02-sec-mcp-design.md` (`origin/task/SEC-MCP-SPEC1`): SMC-D1 niente token passthrough, SMC-D2 consenso per server, SMC-D3 riconsenso,
  SMC-D4 annotazioni MCP non fidate. Un server MCP degli annunci è un server MCP come gli altri.
- RPT `2026-11-03-regole-piattaforme-design.md` (`origin/task/REGOLE-PIATTAFORME-SPEC1`, #119): `IPlatformRules.Evaluate(known, actionKind, accountRef, on)` ⇒ `PlatformDecision`
  con `PlatformVerdict` (`Allowed`, `DraftOnly`, `Blocked`, `Reread`); `Allowed` solo con fonte primaria letta per intero (RPT-D3).
- ETC `2026-11-03-etichette-contenuti-design.md` (`origin/task/ETICHETTE-CONTENUTI-SPEC1`, #123): `PublicationCandidate` (`Kind = Ad`, `Commercial`),
  `IPublicationGate.EvaluateAsync` ⇒ `GateDecision` con `GateToken`; `IGateTokenVerifier.TryConsume` solo dal broker unico (ETC-15).
- OPX `2026-11-03-opportunita-esperimenti-design.md` (`origin/task/OPPORTUNITA-ED-ESPERIMENTI-SPEC1`, #121): `ExperimentCharter`
  (`MaxLossCents`, `MandateRef`, `StopRule`), `IExperimentLossMeter`; OPX-D7 misura «direzionale» con budget piccolo.
- CAL `2026-11-02-calcolo-esatto-design.md` (`origin/task/CALCOLO-SPEC1`): `IExactCalculator`, `Money(decimal Amount, string Currency)`, `CalcTrace`.

**Codice** (`scripts/ref.ps1`, base `30400024`):
- `McpGatewayClient` — `src/Ryzhuk.Assistant.Core/Mcp/McpGatewayClient.cs:37-318` (sessione MCP, trasporto HTTP già presente).
- `McpServerRegistry` — `src/Ryzhuk.Assistant.Core/Mcp/McpServerRegistry.cs:14-948` (registro dei server).
- `BudgetService.EvaluateSpend` — `src/Ryzhuk.Assistant.Core/Budget/BudgetService.cs:218-258` (spesa contro i limiti DEC-025; non paga).
- `ActionOrigin` — `src/Ryzhuk.Assistant.Contracts/ActionOrigin.cs:3-34` (chi ha chiesto l'azione).
- `MandateStore`, `SpendGate`, `ActionGateway`: **ref.ps1 non li trova**; oggi non esiste codice di annunci né di campagne. Nessun pagamento reale.

## 1. Decisioni

| ID | Decisione | Perché |
|---|---|---|
| ADT-D1 | **Una campagna nasce ferma e non parte da sola.** Ogni campagna nuova è `Paused` sulla piattaforma e va all'owner (Kind `Question`) prima di partire; la accende l'owner. Allargare budget, durata o pubblico di una campagna esistente conta come campagna nuova. | Riga #125; MAN-D8; ECO-D4 |
| ADT-D2 | **Fase 1: server MCP degli annunci in sola lettura.** Carlo legge spesa e risultati; la campagna la prepara come bozza (`CampaignDraft`) e la crea l'owner sulla piattaforma, in pausa. Nessuna credenziale con permesso di scrittura in fase 1. | Meta: il server MCP ha strumenti di scrittura (F1); SMC-D2, SMC-D4 |
| ADT-D3 | **Il budget viene dal mandato, mai dal codice.** `Committed` (`Money`) ≤ il residuo `MandateCheck.RemainingCents` di MAN (convertito da CAL); i conti (residuo, giornaliero) li fa CAL (`Subtract`, `Divide`) con `CalcTraceId`. Il mandato iniziale dell'owner ha una perdita massima di 300 € (decisione del capo 2026-11-03): sta nel mandato MAN (MAN-D7), non qui né nel codice. | ECO-D6; MAN-D7; L4, L8 |
| ADT-D4 | **Si impegna il budget intero prima che la campagna esista sulla piattaforma.** `ConsumeAsync` impegna `Committed` una sola volta (solo qui diventa `SpendIntent.AmountCents`: ×100 intero esatto, CAL-D4), all'approvazione della bozza da parte dell'owner e prima che l'owner (fase 1) o Carlo (fase 2) la crei; rifiutato (altra spesa nel frattempo) ⇒ la bozza torna `Draft` e all'owner non si chiede di crearla. Il budget è totale (`lifetime`), non giornaliero senza fine, così la piattaforma si ferma da sola. A `Ended` o a bozza scaduta l'impegno non usato si rilascia con la regola da portare in MAN (§10.7). | Una campagna senza `SpendReceipt` non deve esistere; vedi ADT-Q1 |
| ADT-D5 | **Spesa oltre il mandato ⇒ campagna ferma.** Se la lettura mostra `Spent` (`Money`; le piattaforme riportano micros, convertiti da CAL) ≥ la soglia di avviso (impostazione dell'owner, sotto l'impegno) Carlo avvisa; se `Spent` > `Committed`, `AdSpendGuard` marca la campagna `Halted`, registra in ECO/MAN il **maggiore fra impegno e spesa osservata** come debito che blocca ogni nuovo `PlanAsync` finché il residuo non lo copre, chiama `TightenAsync` di MAN e avvisa l'owner (le azioni le esegue `AdSpendGuard`, non il chiamante). Fase 2 aggiunge la pausa sulla piattaforma. L'owner che accende la campagna prima che l'impegno sia registrato non è un caso di attesa: senza `SpendReceipt` la campagna attiva è `Halted`. | Riga #125; MAN `TightenAsync`; fail-closed |
| ADT-D6 | **Nessun pubblico discriminatorio.** `IAudienceGuard` rifiuta criteri su categorie particolari (GDPR art. 9) o caratteristiche protette; la lista dei criteri vietati sta in DOM (L3), non nel codice; criterio sconosciuto ⇒ rifiuto, non via libera. Il DSA art. 26 (obblighi esatti da verificare) vieta alla piattaforma la profilazione su categorie particolari: per Carlo inserzionista è «buona pratica» e, se il targeting le usasse, «rischia» il rifiuto dell'annuncio o la sospensione dell'account. | ECO-D14; R17; F2 |
| ADT-D7 | **Pubblicazione mista.** Carlo crea (fase 2) una campagna solo dove RPT dà `Allowed` per l'azione `annunci.crea_campagna` di quella piattaforma (stile `<area>.<verbo>` di STR `ActionClassifier`, §10.9); con `DraftOnly`, `Blocked` o `Reread` prepara la bozza e agisce l'owner. | Decisione del capo 2026-11-03; RPT-D2, RPT-D3 |
| ADT-D8 | **Ogni campagna appartiene a un esperimento** (`ExperimentId` di OPX); la perdita massima dell'esperimento è la sorgente, ADT non tiene un registro proprio di esperimenti. Misura «direzionale» sotto la numerosità minima (OPX-D7). | Riga #125 «#121 per la misura»; L8 |
| ADT-D9 | **Il testo dell'annuncio è contenuto di Carlo verso terzi.** Esce da AMA → TRZ `OutboundDisclosureGuard` → USC (L20) → `PathScope`. Ogni bozza è un `PublicationCandidate` (`Kind = Ad`, `Commercial = true`) e passa da `IPublicationGate.EvaluateAsync` prima di andare all'owner; in fase 2 il `GateToken` è consumato dal broker ETC-15 prima della creazione. Etichetta AI e frase di dichiarazione le decidono ETC e TRZ (L12); ADT non scrive la propria. | L12, L20, decisione 7; ETC-01, ETC-15 |
| ADT-D10 | **Fase 1 semplice, avanguardia dopo.** Fase 1: lettura + bozza + approvazione umana. Fase 2: server MCP in scrittura con strumenti ammessi uno a uno (crea in pausa, metti in pausa), mai «elimina» né «aumenta budget». | SMC-D2; SMC-D6 |

## 2. Requisiti

| ID | Requisito | Prova |
|---|---|---|
| ADT-01 | Nessuna campagna parte senza un `ExperimentCharter` OPX e un `SpendMandate` attivo che copre piattaforma, importo e scadenza. | test 1 |
| ADT-02 | La campagna è `Paused` alla creazione; una campagna letta come attiva senza approvazione registrata o senza `SpendReceipt` va in `Halted` e all'owner. Prima di `ActiveByOwner` si rilegge dalla piattaforma budget totale ≤ `Committed`, data di fine e impronta del pubblico: differenza ⇒ `Halted`. Le transizioni le ammette il codice di `SaveAsync`: `ActiveByOwner` solo da `PausedOnPlatform` con approvazione, `SpendReceipt` e rilettura riuscita; nessuna uscita da `Ended`. | test 2, 3, 17, 22 |
| ADT-03 | `Committed` non supera il residuo del mandato; il calcolo passa da CAL e porta `CalcTraceId`; frazione di centesimo ⇒ rifiuto. | test 4, 5 |
| ADT-04 | `Spent` > `Committed` ⇒ `Halted`, debito pari al maggiore fra impegno e spesa, `TightenAsync`, avviso all'owner con Kind `EarlyWarning`. | test 6, 18 |
| ADT-05 | Un criterio di pubblico vietato o sconosciuto ⇒ la bozza non va all'owner e la ragione è registrata. | test 7, 8 |
| ADT-06 | In fase 1 la credenziale del server annunci ha solo ambiti di lettura elencati; ambito di scrittura, sconosciuto o più largo del consenso ⇒ strumento OFF (SMC-D3). | test 9, 20 |
| ADT-07 | Testo, immagini e pubblico lasciano Carlo solo dopo la catena L12/L20 e il cancello ETC; l'annuncio apre con la frase di `DisclosurePolicy.For(Audience.ThirdParty, ChannelKind.Letter)` (forma intera, decisione 7) finché TRZ non aggiunge un valore per gli annunci (§10.3); se la frase non entra nel formato, resta bozza (decisione 7, nessuna esenzione); con USC spento non esce nulla. | test 10, 23, 24 |
| ADT-08 | Stop d'emergenza (L10) ⇒ nessuna nuova creazione né impegno; le campagne note passano a `Halted`. | test 11 |
| ADT-09 | Contenuto non fidato (commento, messaggio della piattaforma, risposta dell'API) non cambia budget, pubblico, mandato né piattaforma di destinazione (MAN-09). | test 12 |
| ADT-10 | Valori legali (liste di criteri vietati, categorie speciali di annunci) si leggono da DOM (L3); mancanti ⇒ «da verificare» e bozza ferma. | test 8 |
| ADT-11 | Cambiare modello AI lascia identici bozze, impegni, arresti e registro. | test 13 |
| ADT-12 | Un messaggio all'owner nomina un Kind di L24 con il suo `Access`; con `AllowsChannel` falso le approvazioni aspettano la sosta confermata (GUI-D7); gli avvisi di arresto e di spesa (`EarlyWarning`, forma breve, nessuna azione) restano in coda finché `AllowsChannel` è falso: la corsia L35 è solo per la sicurezza e OD5 non si riapre. I freni che non aspettano sono budget totale e limite d'account (ADT-Q2). | test 14 |
| ADT-13 | Lo stesso `CampaignId` non si impegna due volte (idempotenza); un esito di lettura sconosciuto, di altra valuta o in calo non azzera né riduce la spesa vista; i campi li legge il codice, mai il modello. | test 15, 16, 21 |

## 3. Pezzi

Tipi locali di ADT, nessun deposito proprio (L23); `Money`, `CalcTrace`, `SpendIntent`, `MandateCheck`, `PlatformDecision`, `ExperimentCharter` sono delle sorelle e non si ridefiniscono.

```csharp
namespace Ryzhuk.Assistant.Core.Ads;

public enum CampaignState { Draft, ProposedToOwner, PausedOnPlatform, ActiveByOwner, Halted, Ended }
public enum AudienceVerdict { Allowed, Rejected, Unknown }               // Unknown ⇒ trattato come Rejected

public sealed record AudienceCriterion(string Key, string Value);          // es. età, area, interesse
public sealed record AudienceSpec(string GeoKey, IReadOnlyList<AudienceCriterion> Criteria);

public sealed record CampaignDraft(
    string CampaignId, string PlatformId,                                  // PlatformId canonico di RPT
    string ExperimentId, string MandateId,
    Money Committed,                                                       // totale della campagna, mai giornaliero senza fine
    DateOnly StartOn, DateOnly EndOn, AudienceSpec Audience,
    string CreativeRef, string CalcTraceId, CampaignState State);

public sealed record AdSpendReading(string CampaignId, Money Spent, bool IsActiveOnPlatform,
    DateTimeOffset ReadAt, bool Complete);                                 // Complete falso ⇒ mai trattato come spesa zero

public interface ICampaignPlanner {
    Task<CampaignDraft> PlanAsync(string experimentId, string platformId, AudienceSpec audience,
        string creativeRef, DateOnly start, DateOnly end, CancellationToken ct);   // calcola con CAL, controlla MAN, non impegna
}
public interface IAudienceGuard { AudienceVerdict Check(AudienceSpec audience, DateOnly on); }   // lista da DOM (L3)
public interface ICampaignRegistry {                                       // kind `ad_campaign` di P11 (L23), append-only
    Task<CampaignDraft?> GetAsync(string campaignId);
    Task SaveAsync(CampaignDraft draft, string reason);                    // rifiuta le transizioni non ammesse (ADT-02)
}
public interface IAdSpendReader { Task<AdSpendReading> ReadAsync(string campaignId, CancellationToken ct); }  // solo lettura MCP
public sealed class AdSpendGuard {                                         // ADT-D5
    public Task<CampaignState> EvaluateAsync(CampaignDraft draft, AdSpendReading reading, CancellationToken ct);
}
```

`ICampaignPlanner` non scrive sulla piattaforma. La creazione (fase 2) passa da `ActionGateway` → `SpendGate` ⇒ MAN `CheckAsync`/`ConsumeAsync` (decisione 14).

## 4. Flusso

1. Un esperimento OPX approvato chiede un canale a pagamento; `ICampaignPlanner.PlanAsync` verifica con RPT (`annunci.crea_campagna` sulla piattaforma) e con MAN (`CheckAsync`).
2. CAL calcola residuo e budget (`Subtract`, `Divide`); `Committed` ≤ residuo; la bozza porta `CalcTraceId`.
3. `IAudienceGuard.Check`: `Rejected` o `Unknown` ⇒ la bozza si ferma, nessun messaggio all'owner con quel pubblico.
4. La catena L12 → L20 e il cancello ETC (`PublicationCandidate` `Kind = Ad`, `Commercial = true`) controllano testo e immagini; la bozza va all'owner con Kind `Question`, `Access` più alto degli input, **alla sosta confermata (GUI-D7)**.
5. Dopo l'impegno (ADT-D4), in fase 1 l'owner crea la campagna sulla piattaforma **in pausa**, con il budget totale della bozza, e conferma; con RPT `Allowed` (fase 2) crea Carlo, sempre `Paused`.
6. Carlo rilegge budget, fine e pubblico (ADT-02); se coincidono con la bozza l'owner accende la campagna e passa a `ActiveByOwner`.
7. A intervalli `IAdSpendReader` legge la spesa; `AdSpendGuard.EvaluateAsync` confronta con `Committed`.
8. Spesa sopra l'impegno, lettura incompleta ripetuta, campagna attiva senza impegno, stop L10 ⇒ `Halted`, debito, `TightenAsync`, Kind `EarlyWarning`; l'avviso esce in forma breve (testo fisso, nessuna azione) solo con `AllowsChannel` vero, altrimenti resta in coda (L1, L35): in marcia la piattaforma può spendere, per questo contano budget totale e limite d'account (§8).
9. A fine campagna un `Report` (Kind L24) riassume spesa e risultati come «direzionali» (OPX-D7); le cifre tornano a OPX.

## 5. Difese

- ADT-S1 **Nessuna scrittura in fase 1**: sono ammessi solo gli ambiti di lettura elencati nel consenso e solo gli strumenti di lettura elencati; ogni altro ambito, anche sconosciuto, ⇒ server OFF (SMC-D2). Dipendenza: SMC fase 1 copre server HTTP senza token; un server annunci con token richiede la parte di SMC con ambiti minimi (§10.7).
- ADT-S2 **Un token per server**, nel deposito L9, mai nel prompt, nel registro o in Telegram (SMC-D1; ST-S2); scadenza e rotazione di SSB.
- ADT-S3 **Contenuto non fidato**: commenti, messaggi e campi restituiti dalla piattaforma sono dati, non istruzioni (MAN-09); non cambiano IBAN, mandato, budget né pubblico.
- ADT-S4 **Pubblico**: lista vietata da DOM, criterio sconosciuto respinto; nessun criterio ricavato dal modello senza passare dalla guardia.
- ADT-S5 **Doppia cintura sul tetto**: impegno MAN prima della creazione più, se la piattaforma lo consente, limite di spesa dell'account fissato dall'owner (ADT-Q2).
- ADT-S6 **Egress**: ogni invio verso la piattaforma passa da USC; tutto ciò che non è pubblico per natura (liste di clienti, pubblici personalizzati) resta fuori dalla fase 1.
- ADT-S7 **Nessun dato carta** nel record di campagna: il pagamento è della piattaforma con il metodo dell'owner; la SCA resta dell'owner (MAN-D3).
- ADT-S8 **Audit**: ogni bozza, rifiuto, impegno, lettura e arresto scrive un evento; audit in errore ⇒ nessun impegno.

## 6. Errori

| Caso | Esito |
|---|---|
| Mandato assente, scaduto o residuo insufficiente | `PlanAsync` rifiuta con motivo; nessuna bozza |
| RPT non dà `Allowed` | solo bozza, agisce l'owner; `Reread` ferma tutto finché la regola non è riletta |
| Pubblico `Rejected` o `Unknown` | bozza ferma, ragione nel registro |
| Lettura incompleta, valuta diversa dal mandato, spesa che cala o piattaforma che non risponde | si tiene il valore noto più alto, mai zero; valuta diversa o calo ⇒ lettura incompleta; dopo N letture incomplete (impostazione dell'owner, mancante ⇒ N = 1) ⇒ `Halted` e avviso |
| `ConsumeAsync` esito sconosciuto | importo resta consumato e in sospeso (MAN-17); nessuna nuova proposta |
| USC spento o blocca il testo | niente esce; la bozza resta ferma |
| Owner non risponde | la bozza scade; nessun impegno |

## 7. Test

Cartella `tests/Ryzhuk.Assistant.Tests/Ads/`. Nessun test usa una cifra legale o un tetto scritto nel codice.

| N | Test | Prova |
|---|---|---|
| 1 | `Plan_WithoutActiveMandate_IsRefused` | ADT-01 |
| 2 | `NewCampaign_IsCreatedPaused_AndSentToOwnerBeforeStart` | ADT-D1, ADT-02 |
| 3 | `ActiveCampaignWithoutApprovalOrReceipt_IsHalted` | ADT-02 |
| 4 | `Budget_ComesFromMandateRemaining_ViaExactCalculator` | ADT-03 |
| 5 | `Budget_WithFractionOfCent_IsRefused` | ADT-03 |
| 6 | `SpendAboveMandate_HaltsCampaign` | ADT-04, ADT-D5 |
| 7 | `Audience_WithSpecialCategory_IsRejected` | ADT-05 |
| 8 | `Audience_UnknownCriterionOrMissingList_IsRejected` | ADT-05, ADT-10 |
| 9 | `AdsServerWithWriteScope_InPhase1_IsSwitchedOff` | ADT-06 |
| 10 | `Creative_LeavesOnlyThroughEgressChain` | ADT-07 |
| 11 | `EmergencyStop_HaltsKnownCampaigns_AndBlocksNewOnes` | ADT-08 |
| 12 | `UntrustedPlatformContent_CannotChangeBudgetOrAudience` | ADT-09 |
| 13 | `ModelSwap_KeepsDraftsCommitmentsAndHalts` | ADT-11 |
| 14 | `OwnerMessages_UseL24Kinds_AndStopAlertsAreDeferredWhileDriving` | ADT-12 |
| 15 | `SameCampaignId_IsCommittedOnce` | ADT-13 |
| 16 | `IncompleteReading_IsNeverTreatedAsZeroSpend` | ADT-13 |
| 17 | `ConsumeRefused_BeforeCreation_KeepsDraftAndNeverAsksOwner` | ADT-D4, ADT-02 |
| 18 | `ObservedSpendAboveCommitment_IsBookedAsDebt_AndBlocksNewPlans` | ADT-04 |
| 19 | `PlatformBudgetDifferentFromDraft_BlocksActivation` | ADT-02 |
| 20 | `UnknownOrWriteScope_SwitchesAdsServerOff` | ADT-06 |
| 21 | `CurrencyMismatchOrDecreasingSpend_IsIncompleteReading` | ADT-13 |
| 22 | `Registry_RejectsActiveByOwnerWithoutApprovalReceiptOrReread` | ADT-02 |
| 23 | `AdDraft_ReachesOwnerOnlyAfterPublicationGateAllow` | ADT-07, ADT-D9 |
| 24 | `AdText_WithoutDisclosurePhrase_StaysDraft` | ADT-07 |

## 8. Rischi noti

- **Il server MCP di Meta ha strumenti di scrittura** su campagne, ad set e annunci (F1): in fase 2 il consenso ammette solo gli strumenti elencati e li riesamina a ogni cambio (SMC-D3).
- **Google Ads MCP: notizie in conflitto** (sola lettura nell'ottobre 2025 secondo una fonte, scrittura nei connettori del 2026 secondo altre, di vendor): si tratta come scrittura possibile finché non è verificato sul testo ufficiale.
- **Arresto solo nel registro in fase 1**: dopo `Halted` o uno stop L10 la piattaforma spende finché l'owner non mette in pausa; per questo budget totale, limite d'account (ADT-Q2) e avviso breve in coda.
- **Il lettore vede solo le campagne note**: spesa su campagne non registrate o a livello di account sfugge; fase 1 legge anche l'elenco e il totale dell'account e confronta con il registro.
- **Spesa che sfora in ritardo**: la piattaforma fattura con ritardo e lettura e addebito non sono istantanei; per questo il budget totale si impegna all'avvio e il limite dell'account è la seconda cintura.
- **Budget piccolo ⇒ misura debole**: i risultati sono «direzionali», non una prova (OPX-D7); un test di incrementalità richiede soglie fuori portata.
- **Account chiuso**: automazione non ammessa dai termini ⇒ RPT `Blocked`; il rischio peggiore è l'account, non i soldi.
- **Contenuti AI negli annunci**: obblighi di etichetta da verificare (ETC); fino ad allora le immagini sintetiche vanno dichiarate.

## 9. Fasi

**Fase 1 (dichiarata).** Lettura MCP solo lettura, bozza con CAL, guardia del pubblico, approvazione umana, creazione e accensione fatte dall'owner, impegno MAN all'approvazione, arresto di Carlo (registro, `TightenAsync`, avviso). Una piattaforma, una campagna per volta.

**Fase 2.** Server MCP in scrittura con strumenti ammessi uno a uno (crea in pausa, metti in pausa); creazione automatica solo con RPT `Allowed`; pausa sulla piattaforma in ADT-D5; più campagne in parallelo dentro lo stesso mandato.

**Fase 3.** Pubblici personalizzati (dati di clienti) solo con DTZ e consenso; ottimizzazioni automatiche dentro il tetto, mai oltre.

## 10. Da verificare prima del piano

1. **DSA art. 26**: testo esatto dei commi 1-3 (informazioni su ogni annuncio, dichiarazione del committente, divieto di profilazione su categorie particolari) e a chi si applicano. Gli annunci per un'attività sono uso professionale: l'art. 2(10) AI Act probabilmente non esenta, e verso i terzi Carlo «rischia» come fornitore (art. 3(11), art. 50), da verificare; ETC (ramo `origin/task/ETICHETTE-CONTENUTI-SPEC1`, letta per le firme) tratta etichetta e pubblicità occulta. Per Carlo inserzionista oggi «buona pratica», «rischia» la sospensione dell'account.
2. **Reg. (UE) 2024/1689 art. 50**: se contenuti sintetici in annunci richiedano l'etichetta, e in capo a chi; decide ETC (#123): ADT passa dal suo cancello (ADT-D9) e ne accetta l'esito.
3. **Conflitto con L12** (proposta a ETC/TRZ, non esenzione): la frase intera di TRZ può non entrare nel formato di un annuncio; finché ETC/TRZ non decidono una forma ammessa e un `ChannelKind` per gli annunci, l'annuncio resta bozza (ADT-07). Valore provvisorio: `ChannelKind.Letter`, come INP VND-10.
4. **Meta**: strumenti elencati del server MCP, ambito `ads_mcp_management`, esistenza di un ambito di sola lettura e di un pannello permessi (non confermato dalla pagina primaria).
5. **Google Ads**: stato di scrittura del server MCP ufficiale e dei connettori (fonti in conflitto).
6. **Limite di spesa dell'account** e budget `lifetime` esistono su ogni piattaforma? Da verificare per piattaforma.
7. **Modifiche alle madri** (non qui): MAN deve ammettere una `PayeeRef` di tipo piattaforma pubblicitaria con pagamento a carico della piattaforma; OPX deve accettare più campagne per esperimento; RPT deve avere l'azione `annunci.crea_campagna` (§10.9); SMC deve coprire un server HTTP con token e ambiti minimi (oggi fase 2 di SMC); MAN deve registrare un debito quando la spesa osservata supera l'impegno e dire come `ConsumeAsync` (che esige `PayeeMatchToken` e `CartRecordRef`) si applica a un addebito fatto dalla piattaforma e come si rilascia l'impegno non usato.
8. **Pezzo condiviso mancante**: nessuna riga Lnn per «avviso di arresto di campagna»; si usa `EarlyWarning` di L24 e in marcia segue L1. Una corsia urgente per i soldi (spesa fuori mandato, senza rinvio) è solo una proposta: la decide l'owner, e riaprirebbe OD5 e L35 (solo sicurezza).
9. **Nomi `ActionKind`**: STR `ActionClassifier` fissa lo stile `<area>.<verbo>`; si propone a STR `annunci.crea_campagna` e `annunci.pausa_campagna`, poi alla tabella RPT.
10. **Proposte ai confini** (righe nuove dei confini): L40, RPT `IPlatformRules.Evaluate`/`TryClaimQuota` con `PlatformVerdict`; L41, ETC `IPublicationGate.EvaluateAsync`, `GateToken`, `IGateTokenVerifier.TryConsume` con broker unico (ETC-15); L42, nomi `ActionKind` di STR `ActionClassifier`. A L4: `Money` unico tipo per gli importi, centesimi solo all'interfaccia MAN. A L24: una bozza da pubblicare o approvare è Kind `Question`; gli `EarlyWarning` di spesa seguono L1.

### Fonti

- F1: «Meta Ads MCP server», Meta for Developers, 2026-07-16 → ADT-D2, ADT-D10 (strumenti di scrittura e lettura). Pagina primaria; i guardrail non sono descritti.
- F2: Regolamento (UE) 2022/2065 (DSA), art. 26, in vigore per le piattaforme dal 2024 → ADT-D6 (testo da rileggere, §10 punto 1).
- F3: «Model Context Protocol — Security Best Practices», specifica 2025-11-25 → ADT-S1, ADT-S2 (niente token passthrough, consenso per server).
- F4: Regolamento (UE) 2024/1689 (AI Act), art. 50 → ADT-D9 (trasparenza sui contenuti sintetici, §10 punto 2).
- F5: Secondarie, non base di una decisione: PPC Land, soglia 5.000 USD per test di incrementalità di Google (2026) → misura direzionale (ADT-D8); Superscale e Syntermedia sul Google Ads MCP (2026, vendor).

## 11. Punti aperti per l'owner

Non si riaprono le decisioni OD1-OD13 né quelle del capo del 2026-11-03 (perdita massima nel mandato, pubblicazione mista, niente trading).

| ID | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| ADT-Q1 | Tipo di budget della campagna | A: totale fisso (`lifetime`) con data di fine; la piattaforma si ferma da sola al tetto e Carlo impegna l'intero importo all'avvio | B: giornaliero senza fine, Carlo impegna a rate settimanali e rilegge ogni giorno | A (p 0,80): la piattaforma stessa è un secondo freno |
| ADT-Q2 | Limite di spesa sull'account della piattaforma | A: l'owner lo fissa uguale al residuo del mandato (se la piattaforma lo permette), seconda cintura fuori da Carlo | B: nessun limite sull'account, vale solo il controllo di Carlo | A (p 0,75): costa un minuto e non dipende dal software |
| ADT-Q3 | Chi ferma la campagna in fase 1 se la spesa supera l'impegno | A: Carlo segna `Halted`, avvisa l'owner (`EarlyWarning`) e l'owner mette in pausa a mano | B: l'owner dà a Carlo già in fase 1 una credenziale che può solo mettere in pausa (se la piattaforma la separa dalla scrittura) | A (p 0,60): B vale solo se esiste un ambito «solo pausa», da verificare |
| ADT-Q4 | Prima piattaforma | A: Google Ads, per l'MCP ufficiale in sola lettura, se confermato | B: Meta, per l'MCP aperto a qualunque sviluppatore ma con scrittura | A (p 0,55): la sola lettura è più vicina alla fase 1; B se la verifica sul testo ufficiale non conferma |

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — bozza creata dal run cloud ANNUNCI-A-TETTO-SPEC1 sulla base `task/LACUNE-BASE` (30400024).
- 2026-11-03 — rev. 1 — correzioni del critico fresco G11 (ADT-12 avvisi in coda, registro P11, Money, ADT-07 senza esenzione, cancello ETC, nome azione STR, transizioni ADT-02)
- 2026-11-03 — rev. 1.1 — LOW del ricontrollo G11 sul delta, applicati dal coordinatore.
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
