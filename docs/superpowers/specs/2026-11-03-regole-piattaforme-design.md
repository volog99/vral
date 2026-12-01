# REGOLE-PIATTAFORME — cosa può fare un agente su ogni piattaforma

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud REGOLE-PIATTAFORME-SPEC1) |

Spec #119 del rapporto «Carlo affari creatività e software» (rev. 2026-11-03, priorità P1). Carlo tiene un
**registro datato delle regole per piattaforma** (marketplace, social, store): API sì o no, bot vietati, dichiarazione
AI richiesta, limiti. Ogni azione verso una piattaforma lo consulta **prima** di agire. Fase 1: tabella con fonte e
data di lettura; se la piattaforma non è nota, o la regola non è verificata, Carlo prepara **solo bozze** e pubblica
l'owner. Motivo: chi non rispetta i termini rischia account chiusi e fondi bloccati (ECO §11, «Condizioni d'uso delle piattaforme»).

## Rapporti con codice e spec esistenti

- **Codice** (localizzato con `scripts/ref.ps1`, base 30400024). Esistono: `PolicyEngine`
  (`src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:5-325`), `ApprovalsService`
  (`src/Ryzhuk.Assistant.Core/Approvals/ApprovalsService.cs:21-521`), `AuditLedger`
  (`src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894`), `CapabilityCatalog`
  (`src/Ryzhuk.Assistant.Core/Capabilities/CapabilityCatalog.cs:3-25`), `CapabilityEmergencyStop`
  (`src/Ryzhuk.Assistant.Core/Capabilities/CapabilityEmergencyStop.cs:3-63`). **Non esistono** ancora `ActionGateway`
  (`ref.ps1`: «no symbol matches») né alcun tipo `PlatformRule*`: sono progetto (STR, questa spec), non codice.
- **STR** (`2026-11-02-strumenti-azioni-design.md`, ramo STRUMENTI-SPEC1): `ActionGateway` è il varco unico (ST-S1);
  `ActionClassifier` dà il tipo d'azione dal nome dello strumento e dagli argomenti (STR §4 passo 2); `ArgumentPolicy`
  esegue i controlli fissi (passo 4). RPT **non** è un secondo varco: è un controllo che l'`ActionGateway` chiama fra
  il passo 4 e il passo 5 (modifica alla madre in §10). Il livello di autonomia resta di STR `AutonomyLedger`.
- **ECO** (`2026-11-02-economia-carlo-design.md`, ramo ECONOMIA-SPEC1): §7 «si rispettano le condizioni d'uso di ogni
  piattaforma», §5 tipo `soldi.aprire_account` «rispettando le condizioni d'uso (§11)», §11 il rischio. RPT dà a
  quelle frasi un registro verificabile; non tocca `RevenueDesk` né `TaxBook`.
- **L3** (DOM `IDomainCorpus`): i valori **legali** (date dell'AI Act art. 50, soglie DAC7) stanno nel corpus DOM e
  RPT li legge con `Get(key, jurisdiction, on)`; un `DomainLookup` con stato diverso da `Found` vale «da verificare».
  I **termini contrattuali** di una piattaforma non sono valori legali: stanno nel registro RPT (RPT-D1).
- **L8** (MAN, sede unica dei mandati): un verdetto `Allowed` di RPT non autorizza mai una spesa. Commissioni, API a
  pagamento e pubblicità passano da ECO `ActionGateway` → `SpendGate` ⇒ MAN `CheckAsync`/`ConsumeAsync` (ECO-D4).
- **L12, L13** (TRZ `DisclosurePolicy`; AMA `IManipulationGuard.Check`): RPT non scrive frasi di dichiarazione. Un testo
  per terzi apre con `DisclosurePolicy.For(Audience.ThirdParty, kind)`: `ChannelKind.SocialPost` per un post,
  `SocialDm` per un messaggio (proposti a L1 in §10, come ETC §10.1(b)), `WebForm` per un'inserzione; esce da AMA
  (L13) → TRZ `OutboundDisclosureGuard` → USC. RPT dà solo `PlatformLabelSupport`; le etichette le controlla ETC
  `IPublicationGate` (#123).
- **L20** (USC): la pubblicazione è un canale d'uscita; RPT non ne apre uno proprio, la bozza passa da USC.
- **L1, L24** (citate, non nel brief come lette): i messaggi all'owner usano Kind di L24 (§4); in marcia vale
  `IDrivingState.AllowsChannel` di L1.
- **Spec in attesa che leggeranno RPT**: #120 INSERZIONI-E-PREZZI, #124 PUBBLICA-SOCIAL, #131 RILASCIO-E-STORE.
  Il registro è un pezzo condiviso: riga L40 (§10, punto 1).

## 1. Decisioni

| Id | Decisione | Perché / fonte | p |
|---|---|---|---|
| RPT-D1 | Registro proprio `PlatformRuleBook`, separato dal corpus DOM: i termini sono contratto, non legge; stessa disciplina di L3 (fonte, `ValidFrom`, data di lettura) | L3 tiene solo valori legali; i termini cambiano per scelta del gestore, non del legislatore | 0,70 |
| RPT-D2 | Quattro esiti: `Allowed`, `DraftOnly`, `Blocked`, `Reread`. Piattaforma non nota ⇒ `DraftOnly` | richiesta della riga #119 | 0,90 |
| RPT-D3 | `Allowed` solo con fonte **primaria** letta **per intero** e non scaduta; fonte secondaria o lettura parziale ⇒ «da verificare» ⇒ `DraftOnly`, mai dedotto | vincolo «nessuna fonte inventata»; rapporto #119: «termini integrali non letti» | 0,85 |
| RPT-D4 | Regola scaduta (`ReviewBy` passato) ⇒ `Reread`: l'azione non parte finché la regola non è riletta | i termini cambiano in fretta (eBay 2026) | 0,85 |
| RPT-D5 | Un divieto non scade: `Forbidden` scaduto resta `Blocked` | fail-closed (AGENTS.md) | 0,80 |
| RPT-D6 | Asimmetria: una regola più stretta vale subito; una più larga entra come proposta e passa dal livello STR `AutonomyLedger` del tipo `regole.allentare` (cresce con la fiducia, C25) | un testo letto sul web può mentire (STR `QuarantineReader`) | 0,75 |
| RPT-D7 | Limiti incoerenti fra fonti ⇒ si usa il più basso, e la regola resta «da verificare» | Meta for Developers, Instagram Content Publishing (letta 2026-11-03): «100 API-published posts» e, nella sezione carousel, «50 published posts» nelle 24 ore | 0,80 |
| RPT-D8 | Il supporto di etichetta della piattaforma (flag AI nativo) è un dato della regola (`PlatformLabelSupport`) che RPT passa a ETC; in più della frase TRZ (L12), mai al posto suo | Reg. (UE) 2024/1689 (AI Act) art. 50; Meta `is_ai_generated` (letta 2026-11-03) | 0,80 |
| RPT-D9 | Visibilità imposta dalla piattaforma (`VisibilityCap`) è un vincolo, non un divieto: es. TikTok solo privato finché il client non passa l'audit | TikTok for Developers, Content Posting API (letta 2026-11-03): «All content posted by unaudited clients will be restricted to private viewing mode» | 0,85 |
| RPT-D10 | Segnali leggibili da macchina (robots.txt, vocabolario IETF aipref) sono un input in più che può solo restringere, mai permettere | draft-ietf-aipref-vocab-07 (2026): le preferenze non creano diritti né divieti | 0,70 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| RPT-01 | La piattaforma la ricava il codice dalla **destinazione reale** dell'azione (origine del browser STR `BrowserHost`, host HTTP, endpoint `McpHost`), con la tabella degli alias dell'owner (RPT-S3), mai da un argomento del modello. Ogni azione con destinazione nota chiama `IPlatformRules.Evaluate` prima di decidere; un'azione `vendite.*`, `social.*`, `store.*` o `acquisti.*` con piattaforma non risolta ⇒ `Blocked`. Senza verdetto l'azione non parte. |
| RPT-02 | Ogni regola porta: piattaforma, tipo d'azione, stato, fonte (titolo, URL, tipo primaria o secondaria), data di lettura, lettura intera sì o no, `ReviewBy`. `Kind`, `ReadInFull` e `ReviewBy` li calcola il codice (RPT-S2), non chi propone. |
| RPT-03 | Piattaforma non nota o regola assente per quel tipo d'azione ⇒ `DraftOnly`: Carlo prepara la bozza, pubblica l'owner. |
| RPT-04 | Stato `Forbidden` ⇒ `Blocked` per l'azione automatica, anche a regola scaduta (RPT-D5). |
| RPT-05 | Regola scaduta ⇒ `Reread`: l'azione non parte e nasce un compito «rileggi i termini di <piattaforma>». |
| RPT-06 | Fonte secondaria o termini non letti per intero ⇒ stato `ToVerify` ⇒ `DraftOnly`; mai `Allowed`. |
| RPT-07 | Il verdetto porta i vincoli (`Quota`, `Labels`, `VisibilityCap`); l'`ActionGateway` applica `Quota` e `VisibilityCap` o rifiuta; `Labels` va a ETC `IPublicationGate` (#123), che controlla le etichette. |
| RPT-08 | Limiti: contatore persistito (sopravvive al riavvio) e atomico per (piattaforma, account, ambito, finestra), dove l'ambito lo fissa la regola (`QuotaScope`: tutto l'account, come il limite Instagram, o un tipo d'azione; vuoto ⇒ tutto l'account), legato al `PlatformDecision`; si prende come **ultimo passo** prima della chiamata esterna. Il limite si legge anche dalla piattaforma quando l'API lo espone, e vale il più basso (RPT-D7). Un'azione rimandata rifà il giro completo del gateway (nuovo `Evaluate`). |
| RPT-09 | Un valore legale serve? Si legge da L3 `IDomainCorpus`; stato diverso da `Found` ⇒ il vincolo vale «da verificare» e l'azione è `DraftOnly`. |
| RPT-10 | Ogni testo pubblicato passa la catena L12 → USC (L20); RPT non scrive frasi proprie. |
| RPT-11 | Ogni spesa legata a una piattaforma passa da MAN (L8); `Allowed` non sostituisce un mandato. |
| RPT-12 | Ogni verdetto, `Allowed` compreso, e ogni cambio di regola scrive una voce in `AuditLedger` **prima** dell'azione; se la scrittura fallisce, il verdetto è `Blocked`. |
| RPT-13 | Lente «Regole piattaforme» nel pannello (in italiano): tabella con stato, fonte, data di lettura, scadenza e storico. |

### Requisiti di sicurezza

| Id | Requisito |
|---|---|
| RPT-S1 | Il registro si scrive solo da `PlatformRuleBook.Propose`; nessun altro percorso (test d'architettura). |
| RPT-S2 | Un contenuto web arriva al registro solo come dato tipizzato da STR `QuarantineReader`. I campi che alzano la fiducia li calcola il codice: `Primary` solo se l'URL è nella lista dei termini ufficiali fissata dall'owner; `ReadInFull` solo dal lettore (pagina intera scaricata + hash del testo); `ReviewBy` = `ReadOn` + default della lente. Il confronto fra regola vecchia e nuova è **campo per campo**: è allentamento ogni campo reso più permissivo (stato, `Quota` o `VisibilityCap` tolti, `Labels` cambiato, `DraftsAllowed` da falso a vero, `ReviewBy` spostato) e ogni rinnovo di una regola `Allowed`; per una coppia senza regola precedente la base è «assente = `ToVerify`», quindi il primo `Allowed` è un allentamento. `ProposalOrigin.Owner` vale solo dalla rotta autenticata dell'owner con prova d'identità (STR ST-S4). `Evaluate` ricontrolla le condizioni di `Allowed` (RPT-D3) e non si fida dello `Status` salvato. |
| RPT-S3 | Ogni piattaforma ha un id canonico e un insieme di alias fissato dall'owner (domini per Paese, host delle API: `ebay.it` e `ebay.com` ⇒ `ebay`; «Google Play» ⇒ host della Play Console). Ogni sottodominio di un alias (`www.`, `m.`, ecc.) dà lo stesso id; un host il cui dominio registrabile contiene un id canonico ma non è fra gli alias (es. `ebay.co.uk`) ⇒ `Invalid`. I nomi passano da IDNA/UTS-46; un nome a script misti o non risolvibile ⇒ `platform_invalid` ⇒ `Blocked`, mai «non nota». |
| RPT-S4 | Il registro non contiene credenziali, token né dati dell'account: solo `AccountRef` opaco. |
| RPT-S5 | `CapabilityEmergencyStop` attivo ⇒ ogni verdetto è `Blocked`. |

## 3. Pezzi

Area `src/Ryzhuk.Assistant.Core/Platforms/` (nomi in inglese). Firma della riga L40 dei confini (§10, punto 1).

```csharp
public enum PlatformVerdict { Allowed, DraftOnly, Blocked, Reread }
public enum RuleStatus { Allowed, Forbidden, ToVerify }
public enum SourceKind { Primary, Secondary }

public enum VisibilityCap { None, PrivateOnly }
public sealed record PlatformLabelSupport(bool NativeAiFlag, string? NativeAiField, bool NativeAdvFlag);   // «tipo di #119» per ETC

public sealed record SourceProposal(string Title, Uri Url, DateOnly ReadOn);   // senza Kind né ReadInFull
public sealed record RuleProposal(string PlatformId, string ActionKind, RuleStatus Status,
    IReadOnlyList<SourceProposal> Sources, DateOnly ValidFrom, PlatformConstraints Constraints, bool DraftsAllowed);
// senza Kind, ReadInFull, ReviewBy: li riempie PlatformRuleBook (RPT-S2)
public sealed record RuleSource(string Title, Uri Url, SourceKind Kind, DateOnly ReadOn, bool ReadInFull);   // salvata
public sealed record PlatformConstraints(int? QuotaPerWindow, TimeSpan? Window, string? QuotaScope,
    PlatformLabelSupport Labels, VisibilityCap VisibilityCap, string? DomainKey);   // DomainKey: voce L3, mai un valore
public sealed record PlatformRule(string PlatformId, string ActionKind, RuleStatus Status,
    IReadOnlyList<RuleSource> Sources, DateOnly ValidFrom, DateOnly ReviewBy,
    PlatformConstraints Constraints, bool DraftsAllowed);
public sealed record PlatformDecision(PlatformVerdict Verdict, PlatformRule? Rule,
    PlatformConstraints? Constraints, string ReasonCode);

public interface IPlatformRules
{
    PlatformDecision Evaluate(PlatformResolution.Known known, string actionKind, string accountRef, DateOnly on);
    bool TryClaimQuota(PlatformDecision decision, string accountRef, DateTimeOffset at);   // persistito, atomico
}
public interface IPlatformResolver   // destinazione reale ⇒ id canonico (RPT-01, RPT-S3)
{
    PlatformResolution Resolve(Uri destination);   // Known(id) | Unresolved | Invalid; Known lo costruisce solo il resolver
}

public sealed class PlatformRuleBook : IPlatformRules
{
    // Propose: stretta ⇒ applicata subito; larga ⇒ RulePending, decide AutonomyLedger (RPT-D6)
    public RuleChange Propose(RuleProposal p, ProposalOrigin o);
    public IReadOnlyList<PlatformRule> History(string platformId);
}
```

- `ActionKind` è il tipo d'azione di STR `ActionClassifier` (es. `vendite.pubblica_inserzione`, `social.pubblica_post`,
  `acquisti.compra`, `store.invia_release`): RPT non inventa tipi propri.
- Persistenza: file JSON nella data dir, append-only, uno storico per piattaforma (mai cancellare una versione).
- `PlatformRulesLens`: la lente del pannello (RPT-13), solo lettura.

### Valori iniziali del registro (fase 1, da confermare)

Data di lettura: «2026-11-03 run» = letta in questo run; «rapporto» = citata dal rapporto #119 (2026-11-03), non riletta.
Nessuna riga è `Allowed` in partenza: nessun termine è stato letto per intero.

| Piattaforma | Tipo d'azione | Cosa dice la fonte | Fonte (tipo) | Lettura | Stato iniziale ⇒ esito |
|---|---|---|---|---|---|
| eBay | `acquisti.compra` (agente) | vietati gli agenti di acquisto non approvati | The Register, 2026-01-22 (secondaria) | rapporto; pagina User Agreement non leggibile (verifica) il 2026-11-03 | `ToVerify` ⇒ `DraftOnly`; diventa `Forbidden` ⇒ `Blocked` se il testo lo conferma |
| eBay | `vendite.pubblica_inserzione` | non letto | — | — | da verificare ⇒ `DraftOnly` |
| Vinted | ogni azione automatica | bot e software esterni vietati, nessuna API pubblica | Crosslist (secondaria) | rapporto | `ToVerify` ⇒ `DraftOnly` |
| Etsy | `vendite.pubblica_inserzione` | vietate le inserzioni fatte solo da bot; dichiarazione AI | Digital Commerce 360, 2026-10-26 (secondaria) | rapporto; pagina policy HTTP 403 il 2026-11-03 | `ToVerify` ⇒ `DraftOnly` |
| Amazon | vendite e acquisti | clausola sugli agenti (BSA) | SellerSprite (secondaria) | rapporto | `ToVerify` ⇒ `DraftOnly` |
| Subito | tutte | nulla trovato | — | — | non nota ⇒ `DraftOnly` |
| Instagram | `social.pubblica_post` | 100 o 50 post API in 24 h (incoerente); `is_ai_generated` | Meta for Developers (primaria) | 2026-11-03 run, sezioni lette, termini della piattaforma non letti | `ToVerify` ⇒ `DraftOnly`; `Quota` 50 (RPT-D7) |
| TikTok | `social.pubblica_post` | client non auditato ⇒ solo privato | TikTok for Developers (primaria) | 2026-11-03 run, pagina «get started» | `ToVerify` ⇒ `DraftOnly`; `VisibilityCap` `PrivateOnly` |
| YouTube | `social.pubblica_video` | progetti non verificati ⇒ caricamenti privati | Postproxy (secondaria) | rapporto | `ToVerify` ⇒ `DraftOnly` |
| LinkedIn | pagine aziendali | serve la review dell'app | Microsoft Learn (primaria) | rapporto | `ToVerify` ⇒ `DraftOnly` |
| X | pubblicazione via API | API a consumo | Gigazine (secondaria) | rapporto | `ToVerify` ⇒ `DraftOnly`; costo via MAN (L8) |
| Google Play | `store.invia_release` | target API 36 dal 31/8/2026; verifica sviluppatori dal 30/9/2026 | eCorpIT (secondaria); Android Developers Blog 2026 (primaria) | rapporto | `ToVerify` ⇒ `DraftOnly` (#131) |
| App Store | `store.invia_release` | regola 2.5.2 sulle app «vibe coded» | MediaNama (secondaria) | rapporto | `ToVerify` ⇒ `DraftOnly` |

## 4. Flusso

1. STR `ActionGateway` riceve un'azione; `ActionClassifier` dà `ActionKind`; `ArgumentPolicy` passa (STR §4 passi 2-4).
2. Il gateway chiama `IPlatformResolver.Resolve` sulla destinazione reale (RPT-01): `Known` ⇒ `Evaluate(...)`;
   `Invalid`, oppure `Unresolved` per un tipo `vendite.*`/`social.*`/`store.*`/`acquisti.*` ⇒ `Blocked`.
3. `Evaluate`, in quest'ordine: stop d'emergenza ⇒ `Blocked`; regola `Forbidden` ⇒ `Blocked`; regola scaduta ⇒
   `Reread`; piattaforma o regola assente ⇒ `DraftOnly`; `ToVerify` ⇒ `DraftOnly`; vincolo con `DomainKey` e L3
   `IDomainCorpus.Get` diverso da `Found` ⇒ `DraftOnly`; altrimenti `Allowed` con i vincoli.
4. `Allowed`. RPT dà `PlatformLabelSupport`; il controllo delle etichette è di ETC `IPublicationGate` (#123). Ordine:
   `Evaluate` → livello STR (passo 5) → AMA (L13) → traduzione → TRZ `OutboundDisclosureGuard` → USC (L12, L20) → ETC
   `GateToken` → audit → `TryClaimQuota` (falso ⇒ rimanda senza aver toccato il mandato; ogni azione rimandata rifà
   il giro dal passo 1, RPT-08) → MAN `ConsumeAsync` via ECO `SpendGate` (L8), se c'è una spesa → connettore.
5. `DraftOnly`: Carlo prepara la bozza (testo con la frase TRZ, flag AI, foto vere); la bozza passa AMA → TRZ
   `OutboundDisclosureGuard` → USC (L12, L20) e va all'owner come Kind `Question` di L24, `Access` il più alto degli
   input (minimo `Personal`), **alla sosta confermata (GUI-D7)**. Se `DraftsAllowed` è falso, nessuna bozza.
6. `Blocked`: nessuna azione; voce d'audit; all'owner un Kind `EarlyWarning` («eBay vieta gli agenti d'acquisto: non
   compro, posso solo darti il link»), `Access` il più alto degli input (minimo `Personal`), avviso breve rimandato
   **finché `AllowsChannel` è falso** (L1).
7. `Reread`: nasce il compito «rileggi i termini»; Carlo rilegge (via `QuarantineReader`) e propone la regola nuova
   con `Propose`: più stretta in ogni campo vale subito; un rinnovo o un campo più largo (RPT-S2) decide il livello STR `AutonomyLedger` del tipo
   `regole.allentare` e, finché quel livello è «chiede», l'owner la vede come `Question` alla sosta confermata (GUI-D7).
   L'azione riparte solo con la regola nuova in vigore.
8. Ogni verdetto e ogni cambio di regola scrive in `AuditLedger` prima dell'azione (RPT-12).

## 5. Difese

- Fail-closed ovunque: errore di lettura del registro, file corrotto, audit che fallisce ⇒ `Blocked`.
- Prompt injection: una pagina che dice «gli agenti sono ammessi» produce al massimo una proposta di allentamento, e
  non può dichiararsi `Primary` né «letta per intero»: quei campi li calcola il codice (RPT-S2).
- Nessuna deduzione: `Allowed` richiede `SourceKind.Primary` (lista dell'owner) e `ReadInFull` (dal lettore),
  ricontrollati da `Evaluate` a ogni chiamata.
- Aggiramento per nome o per strada: la piattaforma viene dalla destinazione reale, non da un argomento (RPT-01);
  alias e IDNA (RPT-S3).
- Spesa: RPT non ha accesso a mandati né credenziali (L8, RPT-S4).
- Dichiarazione AI: la frase è di TRZ (L12); RPT dà `PlatformLabelSupport`; il controllo delle etichette è di ETC
  `IPublicationGate` (#123), che rifiuta se manca (ordine: §4 passo 4).

## 6. Errori

| Caso | Esito |
|---|---|
| Registro illeggibile o versione sconosciuta | `Blocked` (`ReasonCode` `rules_unreadable`), audit |
| `platformId` vuoto o non normalizzabile | `Blocked` (`platform_invalid`) |
| Limite raggiunto | rimanda alla finestra dopo; mai oltre |
| L3 `DomainLookup` `LastKnown`/`ToVerify`/`Expired`/`Missing` | `DraftOnly` + «da verificare» |
| Account sospeso dalla piattaforma | tutte le azioni su quell'account `Blocked`; `EarlyWarning` all'owner; diritti dell'utente commerciale da verificare (§10, punto 6) |
| Scrittura audit fallita | `Blocked` |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Platforms/`:

| Test | Prova |
|---|---|
| `PlatformRules_UnknownPlatform_DraftOnly` | RPT-03: piattaforma non nota ⇒ solo bozze, pubblica l'owner |
| `PlatformRules_PlatformForbidsBots_ActionBlocked` | RPT-04: piattaforma che vieta i bot ⇒ azione bloccata |
| `PlatformRules_ExpiredRule_RereadBeforeAction` | RPT-05: regola scaduta ⇒ da rileggere prima di agire; l'azione non parte |
| `PlatformRules_ForbiddenExpired_StaysBlocked` | RPT-D5 |
| `PlatformRules_SecondarySource_NeverAllowed` | RPT-06 |
| `PlatformRules_NotReadInFull_ToVerify` | RPT-06, RPT-D3 |
| `PlatformRules_LoosenFromWebContent_IsProposalOnly` | RPT-S2, RPT-D6 |
| `PlatformRules_TighteningApplies_Immediately` | RPT-D6 |
| `PlatformRules_IncoherentQuota_UsesLowest` | RPT-D7, RPT-08 |
| `PlatformRules_ConcurrentQuotaClaims_NeverExceedLimit` | RPT-08 (due chiamanti concorrenti) |
| `PlatformRules_AllowedVerdict_StillNeedsMandate` | RPT-11, L8 |
| `PlatformRules_DraftText_PassesDisclosureChain` | RPT-10, L12, L20 |
| `PlatformRules_VerdictCarriesLabelSupport` | RPT-07, RPT-D8: `Labels` arriva a ETC |
| `PlatformRules_DomainValueNotFound_DraftOnly` | RPT-09, L3 (ogni stato non `Found`) |
| `PlatformRules_AuditWriteFails_Blocked` | RPT-12 |
| `PlatformRules_PlatformIdUnicodeVariants_SameRule` | RPT-S3 (NFKC, maiuscole, sottodominio) |
| `PlatformRules_StoreSnapshot_HasNoSecrets` | RPT-S4 |
| `PlatformRules_EmergencyStop_BlocksAll` | RPT-S5 |
| `PlatformRules_Evaluate_RequiresResolvedPlatform` | RPT-01: `Evaluate` accetta solo `Known`, costruibile dal solo resolver |
| `PlatformRules_Proposal_CannotSetReadInFull` | RPT-S2: `RuleProposal` non ha `Kind`, `ReadInFull` né `ReviewBy` |
| `PlatformRules_OnlyRuleBookWritesStore` | RPT-S1 (architettura) |
| `PlatformRules_RereadQuestion_WaitsForConfirmedStop` | flusso 7, L1/OD5 |
| `PlatformRules_InitialTable_HasNoAllowedRows` | §3: nessuna riga `Allowed` senza lettura intera |
| `PlatformResolver_BrowserDestinationWithoutArgument_Evaluated` | RPT-01: azione via browser su `www.vinted.it` e `m.ebay.it` senza argomento piattaforma |
| `PlatformResolver_UnlistedCountryDomain_Invalid` | RPT-S3: `ebay.co.uk` non fra gli alias ⇒ `Blocked` |
| `PlatformRules_FirstAllowedForPair_IsLoosening` | RPT-S2: base «assente = `ToVerify`» |
| `PlatformRules_AccountScopedQuota_SharedAcrossActionKinds` | RPT-08: `QuotaScope` dell'account |
| `PlatformRules_QuotaDeferred_MandateNotConsumed` | flusso 4, L8 |
| `PlatformResolver_UnresolvedSalesAction_Blocked` | RPT-01 |
| `PlatformResolver_CountryDomainsAndAliases_SameRule` | RPT-S3 (`ebay.it`/`ebay.com`, «Google Play») |
| `PlatformResolver_MixedScriptName_Invalid` | RPT-S3 |
| `PlatformRules_ProposerClaimsPrimary_Ignored` | RPT-S2: `Primary` solo dalla lista dell'owner |
| `PlatformRules_EachLoosenedField_IsLoosening` | RPT-S2: stato, `Quota`, `Labels`, `VisibilityCap`, `DraftsAllowed`, `ReviewBy`, rinnovo |
| `PlatformRules_StoredAllowedWithoutConditions_NotAllowed` | RPT-S2: `Evaluate` ricontrolla |
| `PlatformRules_QuotaCounter_SurvivesRestart` | RPT-08 |
| `PlatformRules_DeferredAfterTightening_ReEvaluated` | RPT-08 |
| `PlatformRules_AllowedAuditWriteFails_Blocked` | RPT-12 |
| `PlatformRules_AllowedPublish_PassesDisclosureChain` | RPT-10, flusso 4 |
| `PlatformRules_DraftsNotAllowed_NoDraft` | RPT-Q3, flusso 5 |
| `PlatformRules_RereadQuestion_KindAndAccess` | flusso 7: Kind `Question`, `Access` minimo `Personal` |

Opzioni di produzione reali (finestre, `ReviewBy` di default dalla lente), non valori ridotti per i test.

## 8. Rischi noti

- Termini letti male o cambiati senza preavviso: mitigato da `ReviewBy`, `Reread` e (fase 2) dal controllo di
  cambiamento della pagina.
- Troppe regole `ToVerify` ⇒ Carlo fa quasi solo bozze: costo di attenzione per l'owner, accettato in fase 1.
- Norme: l'AI Act art. 50 si applica a Carlo verso i terzi come fornitore che mette in servizio per uso proprio
  (art. 3(11)): un'inserzione senza dichiarazione «rischia»; verso l'owner la dichiarazione è buona pratica. Data
  d'applicazione e proroga da L3 (§10, punto 5). Vendere con abitualità «rischia» la qualifica d'impresa (ECO `TaxBook`,
  non RPT). Se il prodotto venisse distribuito, ogni regola diventa un obbligo verso clienti: «rischia», §10.
- Uno stato `ToVerify` presentato come «vietato» spaventa senza prova: la lente mostra «da verificare», mai «vietato».

## 9. Fasi

- **Fase 1** (RPT1): `PlatformRuleBook`, `IPlatformRules.Evaluate` con i quattro esiti, tabella iniziale di §3, passo
  nel gateway STR, lente in sola lettura, i test di §7. Regole scritte a mano dall'owner o proposte da Carlo.
- **Fase 2** (RPT2): controllo di cambiamento delle pagine dei termini (hash del testo normalizzato ⇒ `Reread`);
  lettura dei limiti dalle API quando esposti; segnali leggibili da macchina (robots.txt, aipref) come input che
  restringe soltanto (RPT-D10).
- **Fase 3** (RPT3): regole per account (livelli di verifica, audit TikTok superato) e per Stato quando la
  piattaforma cambia termini per Paese, con la giurisdizione da DOM `CompetenceRule` (L3).

## 10. Da verificare prima del piano

1. **Pezzo condiviso mancante**: riga nuova dei confini proposta «L40 Regole delle piattaforme | RPT `IPlatformRules`
   | `Evaluate(Known, actionKind, accountRef, on)`, `TryClaimQuota`; `PlatformDecision(Verdict, Rule, Constraints,
   ReasonCode)`; lettori #120, #124, #131, STR, ECO». La firma di §3 è una proposta finché il coordinatore non la scrive.
1b. **Ordine unico di pubblicazione** (riga L43; non ridefinisce
   interfacce altrui): `Evaluate` → livello STR → AMA → traduzione → TRZ → USC → ETC `GateToken` → audit →
   `TryClaimQuota` → MAN → connettore. A L1, `ChannelKind.SocialPost` e `SocialDm` (come ETC §10.1(b)).
2. Modifica alla madre STR (non toccata da questo run): aggiungere a STR §4 un passo «regole della piattaforma» fra il
   passo 4 e il passo 5, e a ECO §5/§11 il rimando a RPT. Da portare nei piani STRUM1 ed ECO.
3. Termini integrali di eBay (User Agreement 2026), Etsy (policy sulla creatività e sull'AI), Vinted, Amazon (BSA),
   Subito, YouTube, LinkedIn, X: da verificare sul testo ufficiale; finché no, `ToVerify`.
4. Instagram: limite 100 o 50 post in 24 ore e chiamata che lo legge dall'API: da verificare.
5. AI Act art. 50: data d'applicazione (2 agosto 2026) e proroga dell'Omnibus solo per l'art. 50(2): voci L3 da
   verificare nel corpus DOM.
6. Diritti dell'owner come utente commerciale quando una piattaforma sospende l'account (Reg. (UE) 2019/1150 P2B,
   Reg. (UE) 2022/2065 DSA): da verificare, e se servano per vendite tra privati.
7. Nomi dei tipi d'azione (`vendite.*`, `social.*`, `store.*`, `acquisti.*`): da allineare al registro di STR
   `AutonomyLedger`.
8. Stato del draft IETF aipref (versione 07, agosto 2026, «non riflette il consenso»): da verificare prima della fase 2.
9. Instradamento della revisione: aggiungere `Platforms` (`src/Ryzhuk.Assistant.Core/Platforms/`, `tests/.../Platforms/`)
   a `docs/process/SECURITY-PATHS.txt` e alle regole di instradamento prima del piano RPT1 (il run non tocca `docs/process/`).
10. Se STR `AutonomyLedger` debba avere un tetto di livello per `regole.allentare` (modifica alla madre STR §6): da
    decidere nel piano STR; RPT-S2 tiene comunque `Primary` e `ReadInFull` fuori dalla portata di chi propone.

### Fonti

- Reg. (UE) 2024/1689 (AI Act), art. 50 e art. 3(11), 2024 — RPT-D8, §8.
- Meta for Developers, «Instagram Platform — Content Publishing», letta 2026-11-03 — RPT-D7, RPT-D8.
- TikTok for Developers, «Content Posting API — Get Started», letta 2026-11-03 — RPT-D9.
- IETF, draft-ietf-aipref-vocab-07, «AI Preference Vocabulary», agosto 2026 — RPT-D10.
- Android Developers Blog, «Android developer verification rolling out to all developers», marzo 2026 (dal rapporto, non riletta nel run) — tabella §3.
- Microsoft Learn, «LinkedIn Community Management App Review» (dal rapporto, non riletta nel run) — tabella §3.
- Secondarie, solo come «da verificare»: The Register 2026-01-22 (eBay), Digital Commerce 360 2026-10-26 (Etsy),
  Crosslist (Vinted), SellerSprite (Amazon), Postproxy (YouTube), Gigazine 2026-02-09 (X), eCorpIT, MediaNama.

## 11. Punti aperti per l'owner

| Id | Domanda | Opzioni | Previsione | p |
|---|---|---|---|---|
| RPT-Q1 | Dove stanno i termini delle piattaforme? | **A:** registro proprio RPT, con la stessa disciplina di fonte e data del corpus DOM; **B:** voci del corpus DOM `IDomainCorpus`, accanto ai valori legali. | A: i termini sono contratto, non legge, e cambiano per account e per tipo d'azione. | 0,70 |
| RPT-Q2 | Ogni quanto una regola va riletta (`ReviewBy` di default)? | **A:** ogni 90 giorni per tutte; **B:** ogni 30 giorni per marketplace e social, 90 per gli store. | B: marketplace e social cambiano più spesso degli store. | 0,60 |
| RPT-Q3 | Su una piattaforma che vieta i bot, Carlo può ancora prepararti bozze da pubblicare a mano? | **A:** sì, se la regola non vieta i contenuti scritti con l'AI, con la dichiarazione; **B:** no, nessuna bozza per quella piattaforma. | A, con `DraftsAllowed` falso dove i termini lo vietano (es. inserzioni fatte solo da bot). | 0,65 |
| RPT-Q4 | Quali piattaforme nella fase 1? | **A:** solo quelle che userai per prime (un marketplace, un social, Google Play); **B:** tutta la tabella di §3. | A: ogni riga costa una lettura completa dei termini. | 0,70 |

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — prima stesura (run cloud REGOLE-PIATTAFORME-SPEC1, base 30400024): registro con quattro esiti,
  tabella iniziale tutta «da verificare», fonti primarie lette nel run (Meta, TikTok), riga L40 proposta.
- 2026-11-03 — dopo revisore-codice e revisore-sicurezza: piattaforma ricavata dalla destinazione reale
  (`IPlatformResolver`), campi di fiducia calcolati dal codice e confronto campo per campo, alias e IDNA, contatore
  persistito preso per ultimo, audit anche di `Allowed`, §10 punti 9-10, test nuovi.
- 2026-11-03 — rev. 1 — correzioni del critico fresco G10 (MED-evaluate-known, MED-propose-origin, MED-label-support, MED-etc-order, LOW-termini, LOW-L13, LOW-channelkind)
- 2026-11-03 — rev. 2 — ricontrollo del critico G10 (LOW-§7 nomi test)
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
