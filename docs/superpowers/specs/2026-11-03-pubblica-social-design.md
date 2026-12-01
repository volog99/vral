# PUBBLICA-SOCIAL — connettori per piattaforma, bozze e coda di pubblicazione

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (cloud, task PUBBLICA-SOCIAL-SPEC1) |

Riga #124 del rapporto «Carlo affari creatività e software»: connettori per piattaforma che rispettano limiti e approvazioni,
prima in privato o in bozza, poi pubblica l'owner o Carlo dentro il livello raggiunto. Prefisso SOC. Questa spec non possiede
righe dei confini; legge L1, L3, L9, L10, L12, L20, L24. Nessun codice nuovo ancora (solo documenti).

## Rapporti con codice e spec esistenti

- **Varco unico (STRUMENTI ST-S1, ST-S2, `ActionGateway`).** Ogni pubblicazione è un'azione verso il mondo e passa da lì. Nel codice
  `ActionGateway` non esiste ancora (`scripts/ref.ps1 ActionGateway`: nessun simbolo); esistono i pezzi che il varco userà:
  `ApprovalsService` (`src/Ryzhuk.Assistant.Core/Approvals/ApprovalsService.cs:21-521`), `PolicyEngine`
  (`Core/Policy/PolicyEngine.cs:5-325`), `AuditLedger` (`Core/Audit/AuditLedger.cs:16-894`), `CapabilityEmergencyStop` (freno di capacità esistente, non l'`EmergencyStop` di L10)
  (`Core/Capabilities/CapabilityEmergencyStop.cs:3-63`), `EgressSanitizer` (`Core/Security/Egress/EgressSanitizer.cs:11-559`),
  `StoredSecretRedaction` (`Core/Runtime/StoredSecretRedaction.cs:8-94`). Riuso, non duplico.
- **Percorso unico di una pubblicazione** (RPT §4 e §10 punto 1b, ETC §4 e ETC-15). `ActionGateway` (tipo `social.pubblica_post` o
  `social.pubblica_video`) → RPT `IPlatformRules.Evaluate` → livello STR → AMA → traduzione → TRZ `OutboundDisclosureGuard` → USC →
  `PathScope` → ETC `IPublicationGate.EvaluateAsync` (`GateToken`) → audit → RPT `TryClaimQuota` → MAN `ConsumeAsync` via ECO `SpendGate`, solo se c'è una spesa (fase 3, SOC-D7) →
  broker di pubblicazione ETC (`IGateTokenVerifier.TryConsume`) → `ISocialConnector`. SOC non ridefinisce nessuno di questi pezzi.
- **L3 valori** (DOM `IDomainCorpus.Get`): le voci legali dell'elenco degli argomenti esclusi (SOC-D8: salute, diritto) sono voci L3; voce non `Found` ⇒ bozza, mai invio.
- **L9 credenziali** (ECO-D4, STR ST-S2): i token delle piattaforme stanno solo lì; SOC non ha un deposito.
- **L10 stop** (STP `EmergencyStop`): `IsEngaged` vero svuota la coda (SOC-05). Distinto da PRE `StopPolicy`.
- **L1 guida** (GUI `IDrivingState`): si legge `AllowsChannel`; SOC non ha uno stato di guida proprio.
- **L12 trasparenza** (TRZ `DisclosurePolicy`): la frase di dichiarazione non è scritta qui.
- **L20 uscita** (USC): nessun canale d'uscita senza USC.
- **L24 messaggi all'owner** (PRE): le bozze all'owner sono messaggi del Kind `Question` (§1, SOC-D5).
- **Non possedute, fuori dai confini (usate come sono, per sigla e sezione):** RPT (#119) `IPlatformRules.Evaluate`/`TryClaimQuota`,
  `PlatformDecision`, `PlatformVerdict`, `PlatformConstraints`, `VisibilityCap`, `IPlatformResolver` (RPT §3); ETC (#123)
  `IPublicationGate.EvaluateAsync`, `GateDecision`, `GateToken`, `IGateTokenVerifier.TryConsume`, `PublicationCandidate` (ETC §3,
  ETC-15). Righe L40 (RPT) e L41 (ETC), §10 punto 1.
- **Mandato di spesa (MAN, ECO-D4):** la perdita massima iniziale è decisa dal capo il 2026-11-03 e vive nel mandato MAN
  (MAN-D7), mai qui né nel codice.

## 1. Decisioni

- **SOC-D1 Un connettore per piattaforma, dietro `ISocialConnector`.** Il modello non vede token né endpoint; sostituire il
  modello non cambia coda, regole né registro. *Perché:* indipendenza dal modello; i limiti sono diversi per ogni API.
- **SOC-D2 Pubblicazione mista (decisione del capo 2026-11-03, non riaperta).** Carlo pubblica da solo solo se RPT `Evaluate` dà
  `Allowed` ed ETC `EvaluateAsync` dà `Allow` con `GateToken`. Con `DraftOnly` o `Reread` (RPT) e `DraftsAllowed` vero, e con
  `NeedsOwner` o `Block` (ETC, ETC-10), non esce nulla da solo: si prepara la bozza per l'owner, che pubblica. Con `Blocked` (RPT)
  non c'è né invio né bozza: `Refuse` più un `EarlyWarning` breve (RPT §4 passo 6). `DraftsAllowed` falso ⇒ `Refuse` (RPT §4 passo 5).
- **SOC-D3 I limiti si leggono, non si ricordano.** Il tetto di post per finestra è il minimo fra `PlatformConstraints.QuotaPerWindow`
  della voce RPT e la lettura dell'API a ogni tentativo (`LimitSnapshot`), come RPT-D7; il conteggio atomico e persistito lo tiene RPT:
  `TryClaimQuota` è l'ultimo passo prima della chiamata (RPT-08) e `false` ⇒ rimandato. Le regole (agente sì/no, dichiarazione, audit)
  vengono dal verdetto RPT. Nessun numero di limite compare nel codice né in questa spec: i valori incoerenti del rapporto restano
  «da verificare» (§10). Limite del giorno raggiunto o non leggibile ⇒ post rimandato.
- **SOC-D4 Senza `GateToken` ETC non esce.** Il cancello delle etichette (AI, «adv», deepfake) è ETC `IPublicationGate`: viene prima di
  ogni invio e il suo esito è vincolante. Il broker di pubblicazione ETC non chiama il connettore senza un `GateToken` valido per
  l'hash del testo finale (ETC-D1, ETC-15); SOC non lo aggira né lo duplica.
- **SOC-D5 Bozza all'owner come messaggio PRE.** Kind `Question` (L24), `Access` il più alto fra gli input (testo e allegati). Finché `AllowsChannel` è falso
  non si invia nulla (L1, OD5); con `AllowsChannel` vero un solo turno breve, senza proposte; l'approvazione si propone alla sosta confermata (GUI-D7).
- **SOC-D6 Prima in privato.** Dove `PlatformConstraints.VisibilityCap` è `PrivateOnly` (RPT-D9, es. TikTok non auditato) l'invio è
  sempre privato e SOC non prevede un passo pubblico finché la voce RPT non cambia. Dove è `None` e il connettore offre l'anteprima
  privata il primo invio è privato; la pubblicazione è un secondo passo con approvazione dentro il livello di fiducia raggiunto
  (FID, C25: nessuna zona «chiede sempre»).
- **SOC-D7 Nessuna spesa nel codice.** Il post è gratuito; promozioni a pagamento sono fuori fase 1 e, quando verranno, passano da
  `ActionGateway` → `SpendGate` → MAN `CheckAsync`/`ConsumeAsync` (ECO-D4).
- **SOC-D8 Argomenti esclusi.** Niente trading, criptovalute o scommesse; niente contenuti su salute o diritto presentati come
  consulenza. L'elenco è un'impostazione dell'owner letta dal codice (decisione del capo 2026-11-03 per trading, crypto e scommesse); le voci
  legali (salute, diritto come consulenza) da L3 (DOM `IDomainCorpus.Get`); non è una frase di prompt né un valore nel codice. Il modello può solo alzare (segnalare un argomento come escluso), mai dichiararlo ammesso contro l'elenco. Argomento
  nell'elenco ⇒ `Refuse`; voce legale L3 non `Found`, o impostazione dell'owner assente o illeggibile ⇒ `DraftToOwner`.
- **SOC-D9 Solo pubblicazione in fase 1.** Commenti, messaggi diretti e analitiche sono fase 2, sempre a bozza.

## 2. Requisiti

- SOC-01 Ogni piattaforma ha un solo `ISocialConnector`; nessun codice di piattaforma fuori dal connettore.
- SOC-02 Ogni invio passa da `ActionGateway` (tipo `social.pubblica_post` o `social.pubblica_video`, RPT §3) e dal broker ETC, e finisce nel registro d'audit con piattaforma, hash del testo, esito.
- SOC-03 Prima dell'invio `PublishPolicy` legge: `PlatformDecision` RPT, `GateDecision` ETC, `LimitSnapshot`, elenco degli argomenti esclusi, stato di L10, stato di L1.
- SOC-04 `Evaluate` diverso da `Allowed` ⇒ nessun invio automatico, mai: `DraftOnly` (voce assente o `ToVerify`) e `Reread` (voce scaduta) ⇒ solo bozza all'owner, se `DraftsAllowed`; `Blocked` (`Forbidden`) ⇒ nessuna bozza.
- SOC-05 `EmergencyStop.IsEngaged` ⇒ ogni post in coda passa a `Cancelled`, nessun invio parte; il rilascio non li rimette in coda.
- SOC-06 Limite del giorno raggiunto, o non leggibile, o `TryClaimQuota` falso ⇒ `Deferred` con ora di ripresa; mai un tentativo «per vedere».
- SOC-07 ETC non `Allow` ⇒ nessun `GateToken`, nessun invio: `NeedsOwner` o `Block` ⇒ bozza all'owner con i `LabelFinding`. Le etichette le aggiunge ETC (`ILabelApplier`), non SOC.
- SOC-08 Testo e allegati escono da AMA → traduzione → TRZ `OutboundDisclosureGuard` → USC (L12, L20), poi `PathScope`, poi ETC; se USC cambia il testo la guardia si riesegue e il `GateToken` si rifà. Il `SocialDraft` diventa `OutboundDraft` (TRZ) prima della guardia e il testo apre con la frase di `DisclosurePolicy.For(...)`, mai solo in firma.
- SOC-09 Le credenziali arrivano al connettore solo da L9, a scope minimo, per una chiamata; mai in log, coda o prompt.
- SOC-10 Le bozze all'owner sono messaggi `Question` (L24); in marcia si rimandano alla sosta confermata (GUI-D7).
- SOC-11 Un post ha un solo stato alla volta e le transizioni sono registrate; un invio ripetuto ha una chiave d'idempotenza.
- SOC-12 Un errore della piattaforma (rifiuto, limite, token scaduto) non è mai ritentato senza leggere di nuovo i limiti.
- SOC-13 La fase 1 supporta un solo social, in bozza e in coda di approvazione.
- SOC-14 La data di lettura di ogni voce RPT e di ogni limite è mostrata nella bozza all'owner.
- SOC-15 Testo o allegati di provenienza non fidata ⇒ sempre `DraftToOwner`; la fiducia non lo salta.
- SOC-16 Lo stato di L10 si controlla per primo, prima di ogni chiamata al connettore, e di nuovo subito prima di `PublishAsync`; vince su ogni altro esito.
- SOC-17 Il motivo grezzo di un rifiuto non porta URL, intestazioni né token nel registro; il registro riceve solo codice e testo ripulito.

## 3. Pezzi

Tipi nuovi di questa spec (area `Ryzhuk.Assistant.Core/Social/`). Le interfacce L1, L9, L10, L12, L20, L24 si leggono, non si ridefiniscono.

```csharp
// PlatformId: la stringa canonica di RPT (IPlatformResolver, RPT-01); SOC non ha un tipo proprio.
public enum PostState { Drafted, AwaitingOwner, Scheduled, Deferred, Published, Cancelled, Failed }
public sealed record SocialDraft(Guid Id, string PlatformId, string Text, IReadOnlyList<string> AssetRefs,
    string ProvenanceRef, DateTimeOffset CreatedAt, string IdempotencyKey);
public sealed record LimitSnapshot(int? Used, int? Total, int? WindowSeconds, DateTimeOffset ReadAt, string Source);
public interface ISocialConnector {
    string PlatformId { get; }
    Task<LimitSnapshot> ReadLimitsAsync(CancellationToken ct);
    Task<PublishResult> PublishAsync(PublishRequest request, CancellationToken ct);   // PrivateFirst o Public; lo chiama solo il broker ETC
}
public abstract record PublishDecision {
    public sealed record Publish(bool PrivateFirst) : PublishDecision;
    public sealed record DraftToOwner(string Reason) : PublishDecision;
    public sealed record Defer(DateTimeOffset? Until, string Reason) : PublishDecision;
    public sealed record Cancel(string Reason) : PublishDecision;    // stop L10 ⇒ PostState.Cancelled (SOC-05)
    public sealed record Refuse(string Reason) : PublishDecision;    // argomento escluso (SOC-D8), `Blocked`, `DraftsAllowed` falso
}
public static class PublishPolicy { public static PublishDecision Decide(PublishInputs inputs); }   // funzione pura
public sealed class PublicationQueue { /* Enqueue, Next, Transition, DrainOnStop */ }
```

Il `SocialDraft` diventa `PublicationCandidate` (ETC §3, `PublicationKind` `Post` o `Video`) e `OutboundDraft` (TRZ): i loro campi non si ridefiniscono qui.

`PublishInputs` raccoglie `ContentTrust` (fidato o non fidato, dal `QuarantineReader`), `PlatformDecision` (RPT), `GateDecision` (ETC), elenco degli argomenti esclusi (impostazione dell'owner e `DomainLookup` L3), `LimitSnapshot`, `IsEngaged`, `AllowsChannel`, livello di fiducia del tipo `social.pubblica_post` o `social.pubblica_video`. I campi non ancora letti sono nulli: `Decide` li chiede solo se nessun esito anteriore li rende inutili.
`PublishRequest` e `PublishResult` portano `SocialDraft`, visibilità e l'id della piattaforma. Nessun valore di limite o soglia è un campo costante.

## 4. Flusso

1. Stop L10 per primo (SOC-16): `IsEngaged` ⇒ `Cancel`, stato `Cancelled`. Un'idea (Carlo o owner) diventa `SocialDraft`; `ProvenanceRef` rimanda al registro provenienza (#144). L'argomento si confronta con l'elenco L3 (SOC-D8).
2. `ActionGateway` (tipo `social.pubblica_post` o `social.pubblica_video`): RPT `Evaluate` sulla destinazione reale (RPT-01) dà `Allowed`, `DraftOnly`, `Reread` o `Blocked`.
3. Con `Allowed`, `ReadLimitsAsync` legge il limite dall'API; il tetto è il minimo con `QuotaPerWindow` (SOC-D3).
4. Catena d'uscita: livello STR → AMA → traduzione → TRZ → USC → `PathScope` → ETC `EvaluateAsync` (`Allow` + `GateToken`, oppure `NeedsOwner`/`Block`).
5. `PublishPolicy.Decide`, in quest'ordine: stop ⇒ `Cancel`; argomento escluso ⇒ `Refuse`; `Blocked` (RPT) ⇒ `Refuse` più `EarlyWarning` breve, rimandato finché `AllowsChannel` è falso (RPT §4 passo 6), nessuna bozza; `DraftsAllowed` falso ⇒ `Refuse`; `DraftOnly`/`Reread`, ETC `NeedsOwner`/`Block` (ETC-10), provenienza non fidata o voce legale L3 non `Found` ⇒ `DraftToOwner`; limite raggiunto o ignoto ⇒ `Defer`; altrimenti `Publish`.
6. `DraftToOwner`: messaggio `Question` all'owner; con `AllowsChannel` falso resta `AwaitingOwner` e non si invia nulla; con `AllowsChannel` vero un solo turno breve senza proposte; la proposta arriva alla sosta confermata (GUI-D7).
7. L'owner approva (PRE): il giro riparte dalla catena (punto 4), poi audit → `TryClaimQuota` (falso ⇒ `Defer`) → broker ETC `TryConsume` → connettore, prima in privato se previsto (SOC-D6).
8. Pubblicato: stato `Published`, registro, e voce nel registro provenienza. Un fallimento va a `Failed` e non si ripete da solo (SOC-12).
9. Dentro il livello di fiducia raggiunto (FID) il punto 6 si salta solo con `Allowed` e `Allow` + `GateToken` (SOC-D2).

## 5. Difese

- **SOC-S1** Token mai nel modello né in coda: il connettore li riceve da L9 per una sola chiamata (SOC-09).
- **SOC-S2** Il testo preso dal web o da terzi è non fidato (STR `QuarantineReader`): non può cambiare piattaforma, orario, destinatari, visibilità o allegati, e un post con testo o `AssetRefs` non fidati va sempre a `DraftToOwner`, anche a fiducia alta (SOC-15).
- **SOC-S3** Stop L10: svuota la coda, la revoca dei permessi esterni resta a STP, non a SOC; nessun connettore parte con `IsEngaged` vero.
- **SOC-S4** Un solo invio per `IdempotencyKey`: una ripetizione dopo timeout non pubblica due volte.
- **SOC-S5** Nessun invio senza `GateToken` ETC e senza guardia TRZ/USC: un'uscita che salta la catena o il broker (ETC-15) è un difetto da bloccare nel gate (test di architettura).
- **SOC-S6** Un account non è condiviso: un connettore, un account, un token a scope minimo; un secondo account è un'altra istanza.

## 6. Errori

| Errore | Effetto |
|---|---|
| Limite non leggibile | `Defer`, nessun invio |
| `TryClaimQuota` falso | `Defer`, nessun invio, mandato non toccato |
| Voce RPT scaduta (`Reread`) | `DraftToOwner` (se `DraftsAllowed`) e compito «rileggi i termini» (RPT §4 passo 7) |
| RPT `Blocked`, o `DraftsAllowed` falso | `Refuse`, nessuna bozza; con `Blocked` un `EarlyWarning` breve, rimandato finché `AllowsChannel` è falso |
| ETC `NeedsOwner` o `Block` | `DraftToOwner` con i `LabelFinding` |
| Argomento escluso | `Refuse`, nessuna bozza |
| Token scaduto o revocato | `Failed`; messaggio `EarlyWarning` (L24, `Access` il più alto degli input, minimo `personal`), rimandato finché `AllowsChannel` è falso; rinnovo solo da L9 |
| Rifiuto della piattaforma | `Failed` con il motivo grezzo nel registro, nessun ritentativo cieco; messaggio `EarlyWarning` come sopra |
| USC blocca o oscura | il post non esce; il motivo va all'owner come `Question` |
| Stop attivo | `Cancel`: `Cancelled` per ogni post in coda |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Social/`. Prima il test rosso, poi il codice.

- `PublishPolicy_DraftOnlyOrReread_DraftToOwner_Blocked_RefusesWithWarning` — `DraftOnly` e `Reread` con `DraftsAllowed` vero ⇒ bozza all'owner; `Blocked` ⇒ `Refuse` più `EarlyWarning`, nessuna bozza; `DraftsAllowed` falso ⇒ `Refuse` (SOC-D2, SOC-04).
- `PublishPolicy_GateNeedsOwnerOrBlock_DraftToOwner` — ETC `NeedsOwner` o `Block` ⇒ bozza con i `LabelFinding` (SOC-07).
- `PublishPolicy_DailyLimitReached_Defers` — limite del giorno raggiunto ⇒ post rimandato (SOC-06).
- `PublishPolicy_LimitUnreadable_Defers` — limite non leggibile ⇒ `Defer`.
- `PublishPolicy_QuotaIsMinOfRuleAndApi` — il tetto è il minimo fra `QuotaPerWindow` e la lettura API (SOC-D3).
- `Publish_TryClaimQuotaFalse_DefersWithoutConnectorCall` — `TryClaimQuota` falso ⇒ `Defer`, connettore non chiamato (SOC-06).
- `PublishPolicy_VisibilityCapPrivateOnly_NeverPublic` — `PrivateOnly` ⇒ invio sempre privato, nessun passo pubblico (SOC-D6).
- `PublishPolicy_ExcludedTopic_Refuses` — argomento nell'elenco ⇒ `Refuse` (SOC-D8).
- `PublishPolicy_ExcludedTopicLookupNotFound_DraftToOwner` — voce legale L3 non `Found` ⇒ bozza (SOC-D8).
- `PublishPolicy_ModelCannotClearExcludedTopic` — il modello può alzare, mai togliere un argomento dall'elenco (SOC-D8).
- `PublicationQueue_StopEngaged_DrainsAll` — stop L10 svuota la coda (SOC-05).
- `PublicationQueue_ReleaseStop_DoesNotRequeue` — il rilascio non rimette in coda.
- `Connector_Credentials_OnlyFromSecretStore` — token solo da L9, mai nei log (SOC-09).
- `Draft_ToOwner_UsesQuestionKind` — bozza all'owner = `Question`, `Access` il più alto (SOC-10).
- `Draft_Driving_DefersProposal` — con `AllowsChannel` falso non parte nulla, la proposta va alla sosta confermata (SOC-10).
- `Draft_ToOwner_ShowsRuleAndLimitReadDates` — la bozza mostra la data di lettura della voce RPT e del limite (SOC-14).
- `Warning_TokenExpired_AccessIsHighestInput` — `EarlyWarning` con `Access` il più alto degli input, minimo `personal` (§6).
- `Outbound_SkipsGuardChain_Fails` — test di architettura: nessun invio fuori da AMA → TRZ → USC → ETC (SOC-08).
- `Outbound_Text_OpensWithDisclosurePhrase` — il testo apre con la frase di `DisclosurePolicy.For(...)`, non solo in firma (SOC-08).
- `Publish_SameIdempotencyKey_OnlyOnce` — un solo invio per chiave (SOC-11).
- `PublishPolicy_UntrustedProvenance_DraftToOwner` — testo o allegati non fidati ⇒ bozza anche a fiducia alta (SOC-15).
- `PublishPolicy_StopEngagedBeforeLimitRead_Cancels` — stop attivo ⇒ nessuna lettura del limite, `Cancelled`; ricontrollo prima di `PublishAsync` (SOC-16).
- `Connector_PlatformError_NoRetryWithoutRereadingLimits` — dopo un errore della piattaforma nessun ritentativo senza nuova lettura dei limiti (SOC-12).
- `Connector_OnlyBrokerBehindActionGateway_AuditRecorded` — test di architettura: solo il broker ETC dietro `ActionGateway` chiama il connettore (ETC-15), senza `GateToken` consumato non parte; registro scritto su successo, rifiuto e fallimento (SOC-02).
- `Connector_PlatformIdMismatch_BrokerRefuses` — il `PlatformId` viene da `IPlatformResolver`, non dal produttore (ETC §3).
- `Audit_PlatformReason_NoUrlOrToken` — il motivo nel registro non contiene URL né token a punti (SOC-17).
- `Policy_NoNumericLimitConstants` — nessun numero di limite nel codice (SOC-D3).

## 8. Rischi noti

- Le piattaforme cambiano termini e limiti: per questo i limiti si leggono e la voce RPT ha data (SOC-14).
- Un account può essere chiuso se un agente pubblica dove è vietato: la regola «voce non verificata ⇒ bozza» è il freno (SOC-04).
- Le piattaforme in audit (invio privato fino alla verifica) rendono utile il primo social solo come anteprima.
- Dichiarazione e etichette AI: verso i terzi Carlo «rischia» anche in uso personale (AI Act art. 50, fornitore; art. 2(10) esenta solo il deployer persona fisica); è la ragione del cancello ETC.
- Un post pubblico resta visibile: l'approvazione dell'owner è l'ultima difesa.

## 9. Fasi

- **Fase 1 (dichiarata):** un solo social, bozza + coda di approvazione, lettura del limite dall'API, stop L10, nessuna spesa. Pubblica l'owner (o Carlo dove RPT è verificata).
- **Fase 2:** secondo e terzo connettore; invio privato → pubblico automatico dentro la fiducia; programmazione.
- **Fase 3:** commenti e messaggi a bozza; analitiche; promozioni a pagamento solo con mandato MAN.

## 10. Da verificare prima del piano

1. **Pezzi condivisi mancanti, proposti come righe nuove dei confini** (L40, L41, L42; SOC non li definisce, usa le firme di RPT §3 e ETC §3):
   - riga L40, RPT: `IPlatformRules.Evaluate`/`TryClaimQuota` con `PlatformDecision` e `PlatformVerdict` (RPT §10 punto 1);
   - riga L41, ETC: `IPublicationGate.EvaluateAsync`, `GateToken`, `IGateTokenVerifier.TryConsume`, con il broker di pubblicazione unico (ETC-15);
   - riga L42, STR `ActionClassifier`: i nomi `ActionKind` nella forma `<area>.<verbo>`, qui `social.pubblica_post` e `social.pubblica_video`;
   - L24 (riga esistente, aggiunta proposta): una bozza da pubblicare o approvare è Kind `Question`; gli `EarlyWarning`, anche di spesa, seguono L1.
2. **ChannelKind per i social.** `DisclosurePolicy.For(Audience, ChannelKind)` (L12) non ha un tipo di canale «pubblicazione social»: RPT §10 punto 1b ed ETC §10 punto 1(b) propongono già `SocialPost` e `SocialDm`, SOC si accoda; finché non c'è usa la forma intera.
3. **Limite Instagram.** Il rapporto e le pagine Meta consultate danno due valori diversi per lo stesso limite giornaliero: «da verificare»; SOC legge `config.quota_total` a runtime.
4. **TikTok.** Un client non verificato pubblica solo in privato: la fonte primaria TikTok non è stata letta (solo secondarie): «da verificare».
5. **YouTube.** Costo in quota di `videos.insert` e durata dell'audit: «da verificare» sul testo ufficiale.
6. **LinkedIn e X.** Review e piano a pagamento: «da verificare» sui termini; nessun connettore finché la voce RPT non è verificata.
7. **Norme.** AI Act art. 50 nei tempi (2/8/2026, proroghe 50(2), da verificare); AGCOM 197/25/CONS («adv» sotto soglia, da confermare); L. 132/2025 art. 612-quater; si applicano a Carlo verso i terzi: «rischia».
8. **Redazione.** `StoredSecretRedaction` non copre token OAuth con punti (es. prefisso `ya29.`): da aggiungere un pattern (proposta a STR/SSB).
9. **Emendamento MAN.** Conferma che la perdita massima iniziale (MAN-D7) copre le promozioni solo in fase 3.

### Fonti

- Meta, *IG User Content Publishing Limit* (Instagram Graph API reference), consultata 2026-11-03: `GET /<IG_USER_ID>/content_publishing_limit`, campi `quota_usage` e `config.quota_total`; decide SOC-D3 e SOC-06.
- Google, *YouTube Data API — videos.insert*, consultata 2026-11-03: progetti non verificati creati dopo il 28/7/2020 sono limitati al privato fino all'audit; decide SOC-D6 e SOC-04.
- Regolamento (UE) 2024/1689 (AI Act), art. 50, obblighi di trasparenza (2024; date e proroghe da verificare, §10 punto 7); decide SOC-D4 e SOC-07.
- TikTok for Developers, *Content Posting API* (fonte primaria non letta, solo riassunti di terzi, 2025-2026): «da verificare» (§10 punto 4).

## 11. Punti aperti per l'owner

- **SOC-Q1 Primo social della fase 1.** A: Instagram (API chiara, limite leggibile; richiede account professionale). B: YouTube (invio privato per ogni nuovo progetto fino all'audit, quindi solo anteprima). Risposta prevista: A, p=0.6.
- **SOC-Q2 Quando alzare il livello di fiducia di `social.pubblica_post` e `social.pubblica_video`.** A: dopo dieci bozze approvate di fila senza modifiche dell'owner. B: dopo venti bozze e un mese senza rifiuti della piattaforma. Risposta prevista: A, p=0.6.
- **SOC-Q3 Avviso quando una bozza attende.** A: un solo messaggio `Question` per bozza, rimandato in marcia. B: un riepilogo quotidiano delle bozze in attesa. Risposta prevista: B, p=0.5.
- **SOC-Q4 Cosa fare allo scadere della voce RPT.** A: tutte le bozze di quella piattaforma vanno all'owner finché non è riverificata. B: solo le nuove; quelle in coda restano. Risposta prevista: A, p=0.8.

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — prima bozza (task PUBBLICA-SOCIAL-SPEC1).
- 2026-11-03 — rev. 1 — correzioni del critico fresco G11 (HIGH Rapporti, §1, §3, §10.1; MED SOC-02; LOW §6, §4.4, SOC-D8, test mancanti)
- 2026-11-03 — rev. 1.1 — ricontrollo G11 (MED `Blocked` e `DraftsAllowed` ⇒ `Refuse`, non bozza; LOW `SpendGate` nel percorso, elenco argomenti dell'owner)
- 2026-11-03 — rev. 1.2 — LOW del secondo ricontrollo G11 sul delta, applicati dal coordinatore.
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
