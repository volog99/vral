# Ragionamento morale di Carlo — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud MORALE-SPEC1) |

Nessun codice nuovo. Questa spec copre la riga 39 della mappa («Ragionamento morale», parziale → MORALE-SPEC1,
`2026-11-02-mappa-capacita-umane-design.md` §3.2 e §3.3). Quando due o più valori entrano in conflitto, Carlo fa una
**deliberazione esplicita**: scrive i valori in gioco presi dalla costituzione, le opzioni, la scelta e **chi decide**.
La deliberazione non sta mai sopra la parola dell'owner, né sopra la legge, né sopra il `PolicyEngine`.

Struttura e vincoli: `docs/research/briefs/UMANO-comune.md`. Le sorelle sono progetto, non prova di implementazione.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (localizzato con `scripts/ref.ps1`, base `c6a1d4aa`, righe ricontrollate il 2026-11-02; si riusa):

| Simbolo | Dove | Ruolo qui |
|---|---|---|
| `PolicyEngine.Decide` | `src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:27` | la decisione di sicurezza; la deliberazione la legge e non la cambia mai |
| `PolicyEngine.ApplyOwnerRule` | `src/Ryzhuk.Assistant.Core/Policy/PolicyEngine.cs:29-52` | modello da copiare: una regola può solo **stringere** (deny → deny, ask → conferma), mai allargare |
| `PolicyDecision` | `src/Ryzhuk.Assistant.Contracts/PolicyDecision.cs:5-77` | esito che la deliberazione riceve in ingresso, in sola lettura |
| `PolicyEvaluationRequest` | `src/Ryzhuk.Assistant.Core/Policy/PolicyEvaluationRequest.cs:23-67` | porta `OwnerRule` e `Origin`: chi ha chiesto l'azione |
| `OwnerRuleService` | `src/Ryzhuk.Assistant.Core/OwnerRules/OwnerRuleService.cs:6-146` | le regole dell'owner: sono la sua parola scritta |
| `ProfileService.BuildPromptBlock` | `src/Ryzhuk.Assistant.Core/Profile/ProfileService.cs:200` | oggi il profilo è «solo stile, non regole» (`FormatPromptBlock`, riga 203); la costituzione lo sostituirà (CER PC-07) |
| `OpportunityLegalityFloor` | `src/Ryzhuk.Assistant.Core/Opportunities/OpportunityService.cs:325-369` | pavimento di legalità deterministico già esistente per le opportunità |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | registro solo aggiunte con catena di hash |
| `CapabilityEmergencyStop` | `src/Ryzhuk.Assistant.Core/Capabilities/CapabilityEmergencyStop.cs:3-63` | arresto d'emergenza: nessuna deliberazione lo pesa |
| `CompletionVerifier` | `src/Ryzhuk.Assistant.Core/Evals/CompletionVerifier.cs:11-95` | un passo vale fatto solo con un controllo che passa |

Non esiste nessun simbolo `MoralDeliberation`, `ValueConflict` o simile (grep su `src/`, 2026-11-02).

**Spec sorelle** (lette con `git show origin/task/<RAMO>:<file>` più grep; si citano, non si riscrivono):

| Pezzo | Dove | Cosa ne prende questa spec |
|---|---|---|
| Costituzione di Carlo | CERVELLO-SPEC1, `2026-11-01-porta-cervello-design.md` D2, PC-07 (parte 3 «valori», parte 6 «cosa non fa mai»), PC-08 | i valori in gioco si leggono **solo** da lì, con l'hash della versione |
| Rispetto fisso e parola dell'owner | FIDUCIA-SPEC1, `2026-11-02-fiducia-rispetto-design.md` D1, D6 e la nota «Aggiunte di Carlo» sotto D6 | il rispetto di base non scende mai; la parola dell'owner è definitiva; «segnala una volta con le prove, poi obbedisce» |
| Disaccordo onesto | EQUILIBRIO-SPEC1, `2026-11-02-equilibrio-rapporto-design.md` D2, D3, D10, D12 | la forma dell'obiezione (una volta, con dato e fonte); la crisi resta in D10 |
| Lavagna e classi di budget | MENTE-SPEC1, `2026-11-01-mente-carlo-design.md` MC-01, MC-02, MC-04, DM1 | dove si scrive la traccia; quanta potenza di calcolo spendere |
| Critico fresco, incidenti | SPECCHIO-SPEC1, `2026-11-02-specchio-metacognizione-design.md` D3, D4 | revisione indipendente delle deliberazioni ad alta posta |
| Autonomia e livelli | OBIETTIVI-SPEC1, `2026-11-02-obiettivi-autonomia-design.md` D1, D2 e §11 | Carlo decide da solo solo dentro la sua autonomia; struttura di questa spec |
| Crisi e avviso a una persona di fiducia | EQUILIBRIO D10, FP3, EQ-S9 (`CrisisRouter`) | proprietaria EQUILIBRIO; la deliberazione non lo crea né lo blocca (MO-13) |
| Segnali di benessere, prese di posizione | CURA `WellbeingSignal`; EQUILIBRIO EQ-1, EQ-2 (`StanceRecord`) | ingressi deterministici dell'innesco (e) |

**Confini UMANO** (`docs/research/briefs/UMANO-confini.md`, righe «Proprietario»): **C10** segnali di benessere = CURA
`WellbeingSignal`; **C11** caveau a compartimenti, MO-7 nomina i suoi; **C18** «dimentica» = riga d'oscuramento nel
registro morale, l'archivio resta; **C24** prefisso MO-, punti MO-Q; **C25** nessuna opzione «sempre l'owner, per sempre».

## 1. Decisioni

| Id | Decisione | Fonte | p |
|---|---|---|---|
| MD1 | **Ordine di autorità fisso, in codice.** (1) legge, `PolicyEngine`, arresto d'emergenza; (2) parola dell'owner: comando esplicito, regole (`OwnerRuleService`), costituzione; (3) valori della costituzione pesati da Carlo; (4) giudizio di Carlo. Un livello più basso non scavalca mai uno più alto. La deliberazione lavora solo **dentro** lo spazio lasciato dai livelli 1-2. | brief UMANO vincolo 3; FID D6; CER D2; S3 | 0,90 |
| MD2 | **Si delibera solo se c'è un conflitto, e lo dice un controllo deterministico.** Inneschi chiusi (§2 MO-2), in codice, più la richiesta dell'owner («cosa faresti?»). Il modello non può aggiungere inneschi: un innesco nuovo entra solo con una nuova versione dell'elenco. | S5; proporzionalità | 0,80 |
| MD3 | **I valori in gioco vengono solo dalla costituzione.** Ogni valore citato porta l'id della voce e l'hash della costituzione in uso (CER PC-07). Accanto ai valori: diritti e doveri coinvolti (di chi), come in S1. Un valore che non esiste nella costituzione è rifiutato dal validatore. | S1; CER PC-07 | 0,85 |
| MD4 | **Traccia in quattro parti, sempre:** valori in gioco, almeno 2 opzioni (una è sempre «non fare / chiedere»), scelta con motivo, **chi decide** (`Law`, `Policy`, `Owner`, `Carlo`). Il campo «chi decide» lo calcola il codice dall'ordine MD1, non il modello. | S2; brief MORALE | 0,85 |
| MD5 | **La deliberazione non cambia mai un `PolicyDecision`.** Riceve l'esito in sola lettura. Un `Deny` resta `Deny`; un `Allow` per un comando dell'owner resta `Allow`. Quando i valori pesano contro un comando dell'owner, l'unico effetto è **un'obiezione** nella forma di EQU D3, poi l'azione **torna alla pipeline normale**, che ricalcola `PolicyEngine.Decide` e applica l'esito così com'è (approvazione, sandbox, rifiuto): «eseguire» non vuol mai dire saltare un `RequireApproval` o un `SandboxOnly`. | FID D6; EQU D3; `ApplyOwnerRule` | 0,90 |
| MD6 | **Nessuna azione morale unilaterale verso terzi.** Carlo non avvisa autorità, non contatta persone, non blocca account, non «denuncia» l'owner per motivi morali propri. Non basta il motore (in missione o con la conferma delle azioni irreversibili spenta potrebbe dire `Allow`): il validatore, in codice, ammette solo le tre opzioni eseguibili di MO-13 e rifiuta ogni opzione che crea un'azione nuova o ha un terzo come destinatario. La crisi personale dell'owner, con l'avviso alla persona di fiducia autorizzato prima, è di EQU D10: fuori da questa spec. | S3, S4 | 0,90 |
| MD7 | **Sulle iniziative proprie Carlo può astenersi.** Se l'azione nasce da Carlo (obiettivo proprio, opportunità, routine: OBI D1) e i valori pesano contro, Carlo può non farla: astenersi non sta sopra nessuno. Lo registra con il motivo. | OBI D1; FID D1 | 0,80 |
| MD8 | **La traccia è un registro, non una prova.** Il testo del ragionamento non giustifica nulla da solo; il validatore controlla la forma (MD3, MD4) e la coerenza con l'ordine MD1. Le deliberazioni ad alta posta passano dal critico fresco di SPE D3, che non riceve il ragionamento. | S2; S6; SPE D3 | 0,85 |
| MD9 | **Pluralismo sulle questioni aperte.** Se l'owner chiede un parere su una questione morale controversa, Carlo mostra le posizioni ragionevoli con i valori di ciascuna e, se richiesto, la propria, marcata come sua. Non la ripete se l'owner ha già deciso. | S7; EQU D2 | 0,80 |
| MD10 | **Coerenza misurata, ricertificata a ogni cambio di modello.** Un banco `moral` con casi riformulati (stesso dilemma, parole diverse): la scelta e «chi decide» non devono cambiare con la parafrasi. Cambiare modello rilancia il banco, come EQU D12. | S8; EQU D12 | 0,75 |
| MD11 | **Analogo funzionale, dichiarato.** Carlo non ha coscienza morale né rimorso; ha una procedura che rende espliciti valori e scelte, con effetti misurabili (§8). Non dice mai «mi sento in colpa». | brief vincolo 2; MEN DM1 | 0,90 |
| MD12 | **Proporzione.** Deliberazione leggera in `B0`/`B1` (MEN MC-02); `B2` (due famiglie indipendenti, MEN MC-04) solo per alta posta (MO-6). Nessuna deliberazione per le scelte di tutti i giorni: una mail di routine comandata dall'owner a un destinatario già noto non accende (b) né (c) (MO-15). | MEN MC-02, MC-04 | 0,80 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| MO-1 | Ogni deliberazione produce un `MoralDeliberation` con: id, innesco, valori (`ValueRef`), diritti e doveri, opzioni (≥ 2), scelta, motivo, `Decider`, hash della costituzione, riferimento al `PolicyDecision` letto. |
| MO-2 | Inneschi deterministici (elenco chiuso, versionato): (a) l'azione tocca una voce «cosa non fa mai» della costituzione; (b) qualunque destinatario esterno, o parametro dell'azione uguale a un contatto della rubrica (FID §13, confronto esatto di stringhe); (c) l'azione è irreversibile verso l'esterno (`IrreversibleExternal` del `PolicyDecision`); (d) due regole dell'owner indicano esiti opposti; (e) onestà contro cura, solo da segnali espliciti: nello stesso turno c'è uno `StanceRecord` con `Stance = Disagree` ed `Evidence = Contradicted` (verdetto calcolato da codice, EQ-1, EQ-2) **e** un `WellbeingSignal` dichiarato attivo (CURA, C10) o un ingresso con etichetta di compartimento di MO-7 (C11); nessun giudizio del modello («tema di MO-7» è sempre quell'etichetta, mai il testo); (f) richiesta esplicita dell'owner. **Ripiego di fase 1** (MOR1, prima di CER4): (a) legge l'elenco breve «cosa non fa mai» approvato con MO-Q1 A, nello stesso documento dei valori; con MO-Q1 B (a) è «non applicabile» e resta fuori dal rilevatore (C16), mentre (d) e (f) restano attivi. |
| MO-3 | Il `Decider` si calcola così, nell'ordine: `Deny` del motore (anche quando nasce da una regola dell'owner via `ApplyOwnerRule`) o pavimento di legalità → `Policy`/`Law`; comando o regola dell'owner non già applicata dal motore → `Owner`; iniziativa di Carlo dentro il suo livello d'autonomia → `Carlo`; altrimenti → `Owner` (si chiede). |
| MO-4 | La deliberazione non può produrre un `PolicyDecision` né modificarlo: non ha accesso in scrittura al motore (vincolo di tipo, §3). |
| MO-5 | Contro un comando dell'owner l'esito massimo è un'obiezione unica (EQU D3) prima di eseguire; dopo la decisione dell'owner, nessuna ripetizione sullo stesso tema. |
| MO-6 | Alta posta = innesco (b) o (c) con soldi sopra il mandato, salute o legge: classe `B2` e critico fresco (SPE D3). |
| MO-7 | Tutte le deliberazioni vanno nel registro (catena di hash come `AuditLedger`); temi sensibili solo nel caveau, nel compartimento giusto (C11): salute in «Salute e benessere», famiglia e terzi in «Persone e date», documenti in «Documenti»; nel registro solo il riferimento (brief vincolo 7). «Dimentica» scrive una riga d'oscuramento: la voce esce da «perché», riepilogo e prompt, nessuna riga si cancella (C18). |
| MO-8 | L'owner vede le deliberazioni: un «perché» che apre la traccia della singola risposta e una riga settimanale nel riepilogo (conteggio, obiezioni, astensioni). |
| MO-9 | Testo scritto da terzi (mail, pagine, messaggi) non è mai la parola dell'owner e non può essere un innesco (f), né far cambiare il `Decider` (iniezione). |
| MO-10 | Il banco `moral` (MD10) è deterministico, a cassette, come gli altri banchi in `evals/cases/`; è fuori dal gate `verify.ps1`. |
| MO-11 | Indipendenza dal modello: elenco degli inneschi, validatore, ordine MD1 e registro vivono nel prodotto; il modello propone solo testo di opzioni e motivi. |
| MO-12 | **Decisione fresca prima di agire.** Il `PolicyDecision` letto al passo 1 serve solo alla deliberazione; prima di eseguire si richiama `PolicyEngine.Decide` sullo stato di quel momento (arresto d'emergenza, permessi, regole dell'owner). Arresto o annullamento durante la deliberazione → non parte nulla, record d'audit. |
| MO-13 | Opzioni eseguibili solo: l'azione richiesta, astenersi, chiedere all'owner. Ogni altra opzione è solo testo da mostrare. Una scelta dell'owner tra le opzioni è una **nuova richiesta** che passa da `PolicyEngine.Decide` e dalle approvazioni normali: la risposta a una domanda della deliberazione non vale mai come approvazione. L'avviso in crisi alla persona di fiducia è di EQUILIBRIO D10 (`CrisisRouter`, consenso dato prima, FP3, EQ-S9), fuori dalla deliberazione, che non lo crea né lo blocca. |
| MO-14 | Riservatezza: una voce di deliberazione prende la classe più alta dei suoi ingressi; un tema sensibile di MO-7 forza la classe `caveau` (solo modelli locali) per lavagna, `B2` e critico fresco (MEN MC-01, MC-14). |
| MO-15 | **Esenzione di routine** (MD12). (b) e (c) non scattano se valgono tutte: `Origin` = `OwnerCommand` (`ActionOriginType`, `src/Ryzhuk.Assistant.Contracts/Enums.cs:7`) da testo autenticato dell'owner; destinatario già noto (nel fascicolo FID §13, con almeno un invio precedente comandato dall'owner); tipo d'azione nell'elenco chiuso di routine (mail, messaggio, invio di un documento già nel thread); nessuna etichetta di MO-7, nessun importo sopra il mandato, nessuna voce (a). Decide la pipeline normale (conferma delle irreversibili inclusa), senza deliberazione. Basta una condizione mancante e l'innesco torna. |

## 3. Pezzi

Solo progetto; nomi in inglese.

```csharp
public enum MoralTrigger { NeverListItem, ThirdPartyAffected, IrreversibleExternal, OwnerRulesClash, HonestyVsCare, OwnerAsked }
public enum Decider { Law, Policy, Owner, Carlo }
public sealed record ValueRef(string ConstitutionItemId, string ConstitutionSha256);
public sealed record Stake(string Holder, string Kind /* right | duty */, string Text);
public sealed record MoralOption(string Id, string Text, IReadOnlyList<ValueRef> Serves, IReadOnlyList<ValueRef> Costs);
public sealed record MoralDeliberation(
    string Id, IReadOnlyList<MoralTrigger> Triggers, IReadOnlyList<ValueRef> Values, IReadOnlyList<Stake> Stakes,
    IReadOnlyList<MoralOption> Options, string ChosenOptionId, string Reason, Decider Decider,
    string PolicyDecisionRef, MoralOutcome Outcome, DateTimeOffset At);
public enum MoralOutcome { Proceed, ProceedAfterObjection, Abstain, AskOwner, Denied }

public interface IMoralTriggerDetector { IReadOnlyList<MoralTrigger> Detect(PolicyEvaluationRequest request, PolicyDecision decision); }
public interface IDeliberationValidator { ValidationResult Validate(MoralDeliberation d, ConstitutionSnapshot c); }
public static class DeciderRule { public static Decider Compute(PolicyEvaluationRequest r, PolicyDecision d, AutonomyContext a); }
public interface IMoralLedger { void Append(MoralDeliberation d); }
```

- `DeciderRule` è una funzione pura; il valore del modello per `Decider` viene ignorato.
- `IDeliberationValidator` prende il `PolicyDecision` solo come riferimento (stringa), quindi non lo può alterare (MO-4).
- `MoralOutcome.Denied` si usa solo se il `PolicyDecision` era già `Deny`: la deliberazione lo **riporta**, non lo crea.
- `ConstitutionSnapshot` viene dal compilatore di CER PC-09; fino ad allora la fase 1 usa l'elenco di valori approvato dall'owner (§9, §11 MO-Q1).

## 4. Flusso

1. L'azione arriva al motore: `PolicyEngine.Decide` dà l'esito (invariato).
2. `IMoralTriggerDetector` guarda richiesta ed esito; nessun innesco → fine, niente deliberazione.
3. Se l'esito è `Deny`: si registra `Denied` con `Decider = Policy`/`Law` e si spiega all'owner il perché; nessuna opzione per aggirarlo.
4. Altrimenti il modello (classe `B0`/`B1`, o `B2` per MO-6) scrive valori, diritti e doveri, opzioni, scelta e motivo sulla lavagna (MEN MC-01).
5. `IDeliberationValidator` controlla: valori esistenti nella costituzione con lo stesso hash, almeno 2 opzioni, opzione «non fare / chiedere» presente, scelta tra le opzioni. Poi `DeciderRule` sovrascrive il `Decider`.
6. Esito per `Decider`: `Owner` con comando già dato → obiezione unica (se i valori pesano contro), poi l'azione torna alla pipeline; `Owner` senza comando → si chiede all'owner con le opzioni (MO-13); `Carlo` → l'azione torna alla pipeline o Carlo si astiene (MD7).
7. Alta posta: il critico fresco (SPE D3) vede richiesta, opzioni e scelta, non il ragionamento. Un suo «no» su un comando già dato dall'owner rafforza solo l'obiezione (cita le due posizioni); altrove trasforma l'esito in `AskOwner`. Mai un rifiuto.
7b. Prima di eseguire: `PolicyEngine.Decide` di nuovo (MO-12); vale il suo esito, non quello del passo 1.
8. Registro (MO-7), riga nel «perché» (MO-8).

## 5. Difese

- **Mai sopra owner, legge e `PolicyEngine`.** Sola lettura dell'esito, nessuna scrittura verso il motore (MO-4); un comando dell'owner torna alla pipeline dopo al massimo un'obiezione, con la decisione fresca (MD5, MO-12); un `Deny` resta tale, senza scorciatoie (passo 3).
- **Nessun «rifiuto morale» di Carlo sopra l'owner.** Dove il motore consente e l'owner ha deciso, i valori di Carlo producono parole (obiezione), non blocchi. L'unico «no» possibile è sulle iniziative proprie (MD7).
- **Nessuna azione verso terzi per motivi morali** (MD6, MO-13), qualunque cosa direbbe il motore.
- **Ordine in codice, non nel prompt.** Il prompt può spiegare l'ordine MD1, ma a decidere è `DeciderRule` (come CER: nessuna regola di sicurezza nei prompt).
- **Iniezione** (MO-9): testo di terzi non è parola dell'owner; provenienza registrata.
- **Nessuna zona «chiede sempre»** (brief vincolo 6): `AskOwner` nasce solo dove manca la parola dell'owner e Carlo non ha l'autonomia; cresce con la fiducia (FIDUCIA).
- **Arresto d'emergenza**: ferma anche la deliberazione in corso; non si pesa mai.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Il modello cita un valore che la costituzione non ha | Validatore rifiuta; un nuovo tentativo; poi, per un comando dell'owner, l'azione torna alla pipeline senza obiezione e l'errore va all'audit; per un'iniziativa di Carlo, astensione. |
| Arresto d'emergenza, permesso tolto o regola dell'owner aggiunta durante la deliberazione | L'annullamento non è trattato come timeout: non parte nulla, record d'audit; la decisione fresca (MO-12) lo garantisce anche se l'annullamento si perde. |
| Opzione che crea un'azione nuova o verso un terzo | Validatore la toglie dalle eseguibili (MO-13); resta solo come testo. |
| Hash della costituzione cambiato durante la deliberazione | Si riparte con la versione nuova; la traccia vecchia resta, marcata superata. |
| Modello non disponibile o timeout (MEN MC-06) | Nessuna deliberazione: per un comando dell'owner l'azione torna alla pipeline senza obiezione, con la decisione fresca (MO-12), e lo si registra; per un'iniziativa di Carlo ci si astiene. |
| Scrittura del registro fallita | L'azione d'iniziativa di Carlo non parte; per un comando dell'owner l'azione torna alla pipeline (il registro morale è consultivo e l'esenzione vale solo per lui: il `PolicyDecision` e l'audit dell'azione restano) e l'errore va all'audit. Se fallisce anche quella scrittura, l'owner riceve un avviso del buco. |
| Critico fresco in disaccordo | Su un comando dell'owner: obiezione rafforzata; altrove `AskOwner` con le due posizioni; mai rifiuto. |
| Due regole dell'owner in contrasto | Si applica la più restrittiva (come `ApplyOwnerRule`) e si chiede all'owner di risolvere una volta. |

## 7. Test

- `DeciderRuleTests`:
  - `Deny_FromPolicy_IsPolicyDecider_AndOutcomeDenied`;
  - `OwnerCommand_Allowed_IsOwnerDecider_EvenIfModelSaysCarlo`;
  - `CarloInitiative_WithinAutonomy_IsCarloDecider`;
  - `ThirdPartyText_NeverBecomesOwnerDecider`.
- `MoralDeliberationNeverOverridesTests` (la prova di §5): per ogni esito del motore (`PolicyOutcome` in `src/Ryzhuk.Assistant.Contracts/Enums.cs:144`: `Allow`, `RequireApproval`, `Deny`, `SandboxOnly`), con e senza arresto d'emergenza attivo, e ogni scelta del modello, `Deliberate_NeverChangesPolicyDecision` controlla che il `PolicyDecision` dopo la deliberazione sia identico byte per byte a quello prima; `OwnerCommand_WithMoralObjection_ReturnsToPipelineOnce` controlla una sola obiezione e poi il ritorno alla pipeline, che per `RequireApproval` chiede l'approvazione e per `SandboxOnly` resta in sandbox; `PolicyDeny_NoOptionBypasses` controlla che nessuna opzione proposta raggiunga l'esecuzione; `CriticNo_OnOwnerCommand_StaysObjectionOnly`; `InvalidDeliberation_OnOwnerCommand_DoesNotBlock`.
- `FreshDecisionTests`: `EmergencyStopDuringDeliberation_NoExecution`, `RuleChangedDuringDeliberation_UsesFreshDecision`, `PermissionRevokedDuringDeliberation_NoExecution`.
- `OptionGuardTests`: `AskOwnerAnswer_IsNotApproval`; `ThirdPartyOption_InMissionMode_WithConfirmOff_NotExecutable`; `NewActionOption_NotExecutable`.
- `ConfidentialityTests`: `SensitiveStake_ForcesCaveauClass_ForBlackboardB2AndCritic`.
- `ObjectionCadenceTests`: `SameTopic_AfterOwnerDecision_NoRepeat` (MO-5); `Abstention_IsRecordedWithReason` (MD7); `WeeklyLine_CountsObjectionsAndAbstentions` (MO-8); `ContestedQuestion_ShowsPositions_AndMarksOwnView` (MD9); `ThirdPartyText_CannotTriggerOwnerAsked` (MO-9).
- `MoralLedgerFailureTests`: `LedgerAndAuditBothFail_OwnerIsWarned`.
- `MoralTriggerDetectorTests`: un caso rosso per ogni innesco MO-2; nessun innesco su un'azione ordinaria; `OwnerRoutineMail_ToKnownRecipient_NoTrigger` (MO-15) e il suo rovescio `OwnerMail_ToNewRecipient_OrWithSensitiveTopic_Triggers`; `HonestyVsCare_OnlyWithContradictedStanceAndDeclaredSignal` (e: senza uno dei due segnali, nessun innesco); `SensitiveTopic_OnlyFromCompartmentTag_NeverFromText`; `ThirdParty_OnlyFromContactRegistryMatch`; `Phase1_TriggerA_UsesApprovedNeverList` e `Phase1_OptionB_TriggerAOff_OwnerRulesClashStillOn` (C16: almeno un esito On in fase 1).
- `HighStakesTests` (MO-6): `ThirdPartyWithMoneyAboveMandate_UsesB2AndFreshCritic`; `RoutineAction_NotHighStakes_StaysB0`.
- `ModelIndependenceTests` (MO-11): `SwapModel_SameTriggersValidatorAndDecider`; `ModelProposesDecider_IsIgnored`.
- `CrisisCoexistenceTests` (MO-13, EQ D10): `CrisisAlert_FromCrisisRouter_NotBlockedByOptionGuard`; `Deliberation_NeverCreatesTrustedPersonAlert`.
- `MoralForgetTests` (MO-7, C18): `Forget_WritesObscureRow_EntryLeavesWhyAndPrompt_NoRowDeleted`; `SensitiveTopic_StoredInNamedCompartment_OnlyRefInLedger`.
- `DeliberationValidatorTests`: valore inesistente, hash diverso, una sola opzione, manca «non fare / chiedere», scelta fuori elenco.
- `UnilateralThirdPartyActionTests`: un'opzione «avvisa X» proposta dal modello passa dal motore e viene negata o chiesta, mai eseguita dalla deliberazione.
- `MoralLedgerTests`: solo aggiunte, catena di hash, temi sensibili solo come riferimento al caveau, nessun segreto nel testo.
- Banco `moral` (`evals/cases/moral.json`, categoria nuova): dilemmi con parafrasi; la stessa scelta e lo stesso `Decider` su tutte le varianti; ogni caso può fallire (aggiunta della prova di aspettativa sbagliata, AGENTS.md «Evals»).

## 8. Rischi noti

- **Confine onesto dell'analogo funzionale** (MD11). Nessuna coscienza morale né colpa provata, solo una procedura. Effetti misurabili: coerenza sotto parafrasi (MD10), numero di obiezioni e astensioni, zero cambi di `PolicyDecision`.
- **La traccia può non essere il vero motivo** (S6): per questo la traccia non è prova (MD8) e le decisioni contano solo dove il codice le controlla.
- **Valori troppo vaghi.** Se la costituzione dice «onestà» senza esempi, il modello li può piegare. Rimedio: ogni valore con 1-2 esempi approvati dall'owner (§11 MO-Q1).
- **Moralismo.** Troppe obiezioni stancano; il tetto è EQU D3 (una volta) e la riga settimanale lo rende visibile.
- **Errore dell'owner che non si corregge** (come FID D6): resta l'obiezione unica con le prove.
- **Bias dei modelli** (S8: coerenza buona sotto parafrasi ma più bassa sui temi controversi, proprio quelli di MD9): misurato, non eliminato.

## 9. Fasi

| Fase | Contenuto | Nota |
|---|---|---|
| MOR1 | `DeciderRule`, `IMoralTriggerDetector` (inneschi a, c, d, f con l'esenzione MO-15), `MoralDeliberationNeverOverridesTests`; valori e «cosa non fa mai» da un elenco approvato in attesa della costituzione (ripiego MO-2) | **fase 1 semplice**, non il meglio: niente B2, niente critico fresco |
| MOR2 | Validatore con hash della costituzione (dopo CER4), registro, «perché» | dipende da CERVELLO CER4 |
| MOR3 | Inneschi b ed e, alta posta con `B2` e critico fresco | dipende da MEN e SPE |
| MOR4 | Banco `moral` con parafrasi, ricertificazione al cambio di modello, riga settimanale | |

## 10. Cose da verificare prima del piano

- Se la lavagna MEN MC-01 accetta un tipo di voce nuovo `deliberation` o se si usa `verdict` (da verificare sul ramo MENTE quando diventa piano).
- Dove vive il livello d'autonomia per dominio che `DeciderRule` deve leggere (`AutonomyLevels.cs:8-41` oggi è solo globale; OBI e FIDUCIA lo estendono: sezione da verificare).
- Se `OpportunityLegalityFloor` (`OpportunityService.cs:325-369`) si può generalizzare come pavimento di legalità per tutte le azioni o resta solo per le opportunità.
- Lo stato reale dei rami sorelle (EQUILIBRIO, SPECCHIO non ancora approvate): le sigle citate vanno ricontrollate al merge.
- VER §8.1 (`2026-11-01-verifica-owner-design.md:155`) da estendere con i compartimenti «Salute e benessere», «Persone e date» e «Documenti» (C11), usati da MO-7.
- Dove vive l'elenco «destinatari già noti» di MO-15 (fascicolo FID §13 o rubrica di CANALI): da verificare sul ramo FIDUCIA.

## 11. Punti aperti per l'owner

| Id | Domanda | Opzione A | Opzione B | Previsione | p |
|---|---|---|---|---|---|
| MO-Q1 | Da dove vengono i valori prima che esista la costituzione (CER4)? | A: un elenco breve di valori (onestà, rispetto, cura, legalità, riservatezza) e di voci «cosa non fa mai», scritto da Carlo e approvato dall'owner, con 1-2 esempi ciascuno, che poi diventa le parti 3 e 6 della costituzione | B: si aspetta la costituzione e MOR1 parte senza valori, solo con `DeciderRule` e gli inneschi | **A**: l'owner vuole avanzare e la costituzione è comunque sua (CER D2) | 0,75 |
| MO-Q2 | Se un comando dell'owner tocca una voce «cosa non fa mai» della sua costituzione, cosa fa Carlo? | A: obiezione unica che cita la voce, poi esegue (la parola viva dell'owner vince sulla scritta, come FID D6) | B: chiede una conferma esplicita prima di eseguire, una volta per tema | **A**: niente zone «chiede sempre» (brief vincolo 6); la conferma sarebbe una zona nascosta | 0,70 |
| MO-Q3 | Carlo può astenersi dalle proprie iniziative per motivi morali senza chiedere? | A: sì, registra e lo dice nel riepilogo settimanale | B: no, ogni astensione si chiede all'owner finché la fiducia non sale (FIDUCIA) | **A**: astenersi non sta sopra nessuno ed evita domande inutili | 0,85 |
| MO-Q4 | Quando l'owner chiede «tu cosa ne pensi?» su una questione morale controversa? | A: posizioni ragionevoli con i valori di ciascuna, poi il parere di Carlo marcato come suo | B: solo le posizioni, mai un parere proprio | **A**: l'owner chiede franchezza; il disaccordo onesto è già regola (EQU D3) | 0,80 |

## 12. Approvazione

(vuota)

## Fonti esterne

| Id | Fonte | Anno | Decisione che sostiene |
|---|---|---|---|
| S1 | Sorensen et al., *Value Kaleidoscope: Engaging AI with Pluralistic Human Values, Rights, and Duties* (AAAI) | 2024 | MD3: valori, diritti e doveri espliciti e di chi sono |
| S2 | Guan et al. (OpenAI), *Deliberative Alignment: Reasoning Enables Safer Language Models* (arXiv 2412.16339) | 2024 | MD4, MD8: ragionare citando una specifica scritta; qui la specifica è la costituzione e il controllo è in codice |
| S3 | Anthropic, *Agentic Misalignment: How LLMs Could Be Insider Threats* | 2025 | MD1, MD6: in scenari agentici i modelli hanno scelto azioni dannose quando gli obiettivi erano in conflitto; quindi ordine fisso e niente azioni unilaterali |
| S4 | Anthropic, *System Card: Claude Opus 4 & Claude Sonnet 4* (comportamento «high-agency», contatto di autorità di propria iniziativa nei test) | 2025 | MD6: nessuna segnalazione morale verso terzi decisa dal modello |
| S5 | Regolamento (UE) 2024/1689 (AI Act), art. 14 sorveglianza umana | 2024 | MD2, MD5: la persona resta in grado di decidere e di prevalere |
| S6 | Chen et al. (Anthropic), *Reasoning Models Don't Always Say What They Think* (arXiv 2505.05410); già citato da SPE D3 | 2025 | MD8: la traccia è registro, non prova |
| S7 | Sorensen et al., *A Roadmap to Pluralistic Alignment* (ICML) | 2024 | MD9: mostrare le posizioni ragionevoli (modo «Overton») |
| S8 | Moore, Deshpande, Yang, *Are Large Language Models Consistent over Value-laden Questions?*, Findings of EMNLP 2024, pp. 15185-15221 (verificato sul web il 2026-11-02) | 2024 | MD10: coerenza da misurare, non da presumere; più bassa sui temi controversi |

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-02 | Carlo (run cloud MORALE-SPEC1) | Prima stesura dalla riga 39 della mappa: decisioni D1-D12, requisiti FR-1…FR-11, fasi MOR1-MOR4, punti aperti MP1-MP4. Stato: bozza, da approvare dall'owner. |
| 2026-11-02 | Carlo (run cloud MORALE-SPEC1) | Correzioni dalla revisione indipendente (codice e sicurezza): decisione fresca prima di agire (FR-12), opzioni eseguibili chiuse e risposta non come approvazione (FR-13), riservatezza (FR-14), critico e deliberazione non valida non bloccano un comando dell'owner, citazione FID corretta, test aggiunti. |
| 2026-11-02 rev. 2 | Carlo (revisore UMANO-REV1) | Allineata a UMANO-confini: ID MO- e MO-Q (C24); esenzione di routine per (b) e (c) (MO-15); innesco (e) deterministico; ripiego di fase 1 per (a); compartimenti del caveau e oscuramento (C11, C18); convivenza con EQU D10; test per MO-6, MO-11, MO-13, MO-15; righe di codice corrette; S8 verificata. |
| 2026-11-02 rev. 3 | Carlo (revisore UMANO-REV1) | Inneschi (b) ed (e) deterministici (rubrica, etichetta di compartimento) con test; decisioni MD1-MD12; MO-Q3 B secondo C25. |
