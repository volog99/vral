# Verifica dell'owner, sotto-piano 1 di 5: motore di fiducia e zone — Implementation Plan

| Data | Stato | Autore |
|---|---|---|
| 2026-11-01 | proposta | Carlo (coordinatore), stesura di un subagente |

> **For agentic workers:** REQUIRED SUB-SKILL: use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans
> to run this plan task by task. Every task is one run: brief from this file with `docs/process/briefs/` + `scripts/context-pack.ps1`,
> `scripts/lint-brief.ps1` must print `BRIEF OK`, reviewer from `scripts/pick-reviewer.ps1`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Costruire il motore di fiducia (livelli L0-L3 con scadenza, posti, sospetto, attese, PIN e frase di allarme, allarme rosso),
le zone con le regole firmate di §7.2 e il fattore C (TOTP RFC 6238) completo. I fattori A e B e il caveau restano dietro interfacce
con implementazioni finte nei test, così questo sotto-piano si prova da solo e gli altri quattro lo consumano.

**Spec:** `docs/superpowers/specs/2026-11-01-verifica-owner-design.md` (approvata dall'owner il 2026-11-01): §3, §4 (solo C completo;
A e B come interfaccia), §5, §6, §7, §10, §11, §12 (righe `OwnerTokenStore`, `ControlPlaneGate`, `ActionOriginHeaderParser`),
§13 VO-01, 02, 03, 06, 07, 08, 09, 10, 18, 19, 20, 21, 22, 23, 24.

**Architecture:** Il namespace nuovo `Ryzhuk.Assistant.Core.Security.Trust` (cartella `src/Ryzhuk.Assistant.Core/Security/Trust/`,
già percorso di sicurezza perché sta sotto `Security`) contiene tipi immutabili e regole pure (livelli, posto, tabella delle zone,
attese), un `TrustStore` SQLite in `<data>/trust/trust.db` e un `TrustEngine` che è l'unico punto in cui un livello sale. Le sessioni
stanno solo in memoria: un riavvio le porta a L0. Blocchi, allarmi, regole firmate e attese invece sono persistiti, così un riavvio
non li cancella. `IZoneAuthorizer` è la chiamata unica che usano `ControlPlaneGate` (qui), il caveau (sotto-piano 4) e l'iniettore
(sotto-piano 5). Posto e sessione li calcola solo il sottosistema di fiducia (`ITrustRequestContext`, dai fornitori di prove
registrati): nessun chiamante li passa e nessun chiamante costruisce uno stato di fiducia. La modalità `Shadow` registra le decisioni
senza bloccare, ma solo sul percorso di `ControlPlaneGate`: `accounts`, `cards` e `rules` decidono sempre in `Enforce`. Sta dentro le
regole firmate finché i sotto-piani 2-4 non danno B, A e il caveau. Il passaggio a `Enforce` è uno stringimento, ma richiede un
firmatario delle regole con presenza dell'utente (Task 8); il ritorno a `Shadow` è un allentamento.

**Tech Stack:** .NET 10 / C# (nullable, warnings = errors), BCL `System.Security.Cryptography` (HMACSHA1 per TOTP, HMACSHA256, SHA256,
`RandomNumberGenerator`, `CryptographicOperations.FixedTimeEquals`), NSec.Cryptography 26.4.0 già presente (Ed25519, come
`PeerIdentityStore`), Microsoft.Data.Sqlite tramite `SqliteConnectionFactory`, xUnit, NetArchTest.Rules 1.3.2. Nessun pacchetto NuGet nuovo.

---

## Global Constraints

- .NET 10, nullable, `TreatWarningsAsErrors`: zero avvisi fa parte di «fatto». Regole del repo: `.claude/rules/csharp.md`, `tests.md`,
  `security.md`, `sqlite-store.md`, `endpoint.md`, `implementer-discipline.md` (budget 80 chiamate, commit WIP, riga rossa citata per criterio).
- Verifica solo dal gate. Ciclo interno: `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~<Class>"`. Alla fine dell'ultimo task,
  il gate completo `powershell -NoProfile -File scripts/verify.ps1`. Mai `dotnet build/test` a mano, mai leggere `bin/`, `obj/`, `TestResults/`.
- Nessuna dipendenza NuGet nuova senza dire perché nel brief; TOTP con `HMACSHA1` della BCL, Ed25519 con NSec (già in `Directory.Packages.props`).
- Durate predefinite: **L3 10 min, L2 30 min, L1 8 h**; alla scadenza il livello torna a **L0** (VO-07).
- Attese (§10): stringere, spegnere una zona, revocare = **0**; allentare, allungare una durata, attivare o spegnere un fattore, aggiungere
  un dispositivo = **24 h, 1 h se da Casa con L3**; creare o allargare un mandato o un abbinamento da Fuori = **1 h**; da Sconosciuto
  (§7.2) = **24 h**; recupero su PC nuovo = **24 h**.
- Fattore C: **5 errori consecutivi → blocco di 15 minuti**; ogni codice vale **una sola volta** (passo temporale già accettato → rifiutato).
- Allarme rosso a **10 prove fallite in un'ora** (finestra mobile, tutti i fattori).
- Nessun dato anagrafico è un fattore: `FactorId` contiene solo `A`, `B`, `C` (VO-03).
- Le intestazioni `X-Ryzhuk-Origin-*` (`ActionOriginHeaderParser`) non entrano mai nel calcolo del posto (VO-02, §3.3).
- Telegram non è mai una prova: un comando senza firma del telefono vale `Place.Sconosciuto` (VO-23).
- Il controllo di zona non dipende mai dall'origine dichiarata dal client: ogni `GateRequest`, qualunque `Origin.Type`, e ogni route che
  esegue lavoro in coda (`/approvals/{id}/approve`, `/missions/{id}/approve`, `/opportunity-experiments/…/approve`) passano da `IZoneAuthorizer`.
  L'autorizzazione delle route non è un elenco route per route: un filtro unico sul gruppo `/v1/assistant` (`OwnerRouteTrustFilter`, Task 11)
  copre ogni route, GET compresa, con la mappa `TrustRouteMap` (route → zona, op); una route non mappata, di qualunque metodo, prende la
  regola più forte del posto. Le letture contano: `memory` e `jobs` Read chiedono L2 (spec :140). Esenti solo due elenchi chiusi: `POST /emergency-stop`
  (fermare deve restare sempre possibile) con le route che emettono prove, e poche GET senza dati (Task 11).
- Blocco (duress, allarme rosso) e guasti alzano le prove ma non tolgono mai un'attesa di §10 né un avviso.
- Posto, sessione e livello non sono mai parametri di un chiamante: `ProofChallenge`, `TrustSnapshot` e `OperationProof` sono classi
  `sealed` (non record: niente `with`, che copierebbe aggirando il costruttore) con costruttori `internal` e proprietà solo `get`
  (test via `InternalsVisibleTo`, già in `Ryzhuk.Assistant.Core.csproj:8`), e `ZoneRuleSet.Authorize` è `internal`. Nessun booleano del
  chiamante esenta da una prova: abbinamento e mandato arrivano come id e li risolve `ZoneAuthorizer` col caveau (`IScopeResolver`, Task 9).
- Nessuna decisione vale «chiusa» (V7, §3.8): `ZoneDecision` non ha un caso «chiuso». Un componente guasto (motore, TPM, caveau) dà
  `ZoneAuthorization.Unavailable`: è un guasto, non una regola (§3.5), e lascia aperta solo «Chat e stato» (VO-10).
- Fail closed: un errore, uno stato ignoto o una scrittura di audit fallita non alzano mai un livello e non applicano mai una modifica.
- Registro: oggi c'è solo `AuditLedger` (`src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs`). Il registro azioni
  (`2026-10-31-registro-azioni-errori-design.md`) è solo una spec: i tipi di evento di §12 si scrivono come azioni di audit `trust.*`,
  e `detail` contiene codici, id e SHA-256 del testo dell'operazione, mai il testo, un codice C o un seme.
- Orologio iniettabile: ogni tipo con tempo riceve `TimeProvider`; i test usano `MutableClock` di `TrustTestSupport.cs` (Task 1).
- Codice, identificatori, commenti e commit in inglese; il piano è in italiano come la spec.
- Sicurezza: ogni task ha come revisore **`revisore-sicurezza`** (`Security/`, `Runtime/`, `Endpoints/` sono percorsi di sicurezza;
  confermarlo con `powershell -NoProfile -File scripts/pick-reviewer.ps1` e citarne l'ultima riga).
- Prima di usare un simbolo esistente: `powershell -NoProfile -File scripts/ref.ps1 <Symbol>` e lettura solo dell'intervallo indicato.
- Diff per task ≤ ~450 righe, test compresi; oltre, fermarsi a un passo verde e riportare DONE/REMAINING.

## Review Focus

1. **Lo stesso codice C inviato due volte in contemporanea** (doppio clic, due schede): ne passa uno solo. Test in Task 4:
   `SameCodeFromSixteenCallers_IsAcceptedOnce`.
2. **Riavvio o orologio spostato indietro**: il riavvio porta le sessioni a L0 ma non cancella il blocco di C, l'allarme rosso o le
   attese; un orologio riportato indietro non rende valido un codice già usato. Test in Task 4 (`Lockout_SurvivesNewVerifierInstance`,
   `ClockMovedBack_DoesNotReopenUsedStep`) e in Task 7 (`RedAlarm_SurvivesRestart`).
3. **`trust.db` cancellato o rovinato**: il sistema non torna mai in silenzio a regole più deboli. Con il marcatore `enforced` presente
   si usa la tabella di partenza in `Enforce` e scatta l'allarme rosso; con un DB illeggibile il motore è `Unavailable` (resta solo la chat).
   Test in Task 8: `DeletedDatabase_WithEnforcedMarker_StaysEnforced`, `CorruptDatabase_LeavesOnlyChat`.
4. **Modifica mista o non confrontabile** (una cella più forte e una più debole, oppure `PhoneApproval` → `Proof`): conta come
   allentamento. Test in Task 8: `MixedChange_IsLoosening`, `IncomparableCell_IsLoosening`.
5. **Testo dell'operazione ostile** (controlli bidirezionali come U+202E, caratteri di controllo, NUL, oltre 500 caratteri): rifiutato,
   perché il telefono deve mostrare esattamente ciò che si firma. Una prova d'operazione usata due volte o non emessa dal motore viene
   rifiutata. Test in Task 3 (`IssueChallenge_RejectsBidiControlAndOversizeText`, `ForgedOperationProof_NotConsumed`) e in Task 5 (`OperationProof_IsSingleUse`).
6. **Origine dichiarata dal client**: `X-Ryzhuk-Origin-Type: self_initiative` o un'approvazione di una voce in coda non saltano la zona.
   Test: `SelfInitiativeHeader_StillZoneChecked` (Task 9), `ApproveRoute_WithoutProof_IsProofRequired` (Task 10).
7. **Un blocco che toglie un'attesa**: allarme rosso e duress alzano le prove ma lasciano le attese di 24 h e 1 h. Test in Task 5:
   `RedAlarm_LoosenFromOutside_StillDelayed24h`, `Duress_CreateMandate_StillDelayed`.
8. **Firma delle regole senza presenza dell'utente**: un processo dello stesso utente può usare la chiave software, quindi non può mai
   portare a `Enforce` né indebolire le regole. Test in Task 8: `ShadowToEnforce_WithSoftwareSigner_IsRefused`, `SoftwareSignedWeakerThanDefault_IsRejectedOnLoad`.
9. **Rollback o downgrade delle regole** (stesso utente: riga software nuova dopo `Enforce`, righe più nuove cancellate, `trust/` e registro
   cancellati): catena di hash, ancora della sequenza col firmatario `UserPresence`, genesi mai su tracce di una genesi precedente. Test in
   Task 8: `SoftwareSignedShadowAfterEnforce_IsTamper`, `NewestVersionDeleted_WithAnchor_IsTamper`, `TrustDirAndAuditDeleted_WithAnchor_IsTamperNotGenesis`.
10. **Route owner fuori dal gate** (`DELETE /emergency-stop`, `/resume`, `PATCH /config`, interruttori, `/research`, `…/run`): il filtro di
   gruppo le copre tutte, letture comprese, e una route nuova non mappata di qualunque metodo fa fallire un test. Test in Task 11: `EveryRoute_IsMapped`,
   `Read_EnforceWithoutProof_Is428`, `ReadProofForOtherQuery_IsRejected`, `QueryCanonical_Variants`, `EventStream_ClosesOnGrantChange`,
   `OwnerRoute_EnforceWithoutProof_Is428AndNotExecuted`, `EmergencyStopPost_WorksWithoutProofAndWithEngineDown`.

## Task DAG

| Task | ID | DependsOn | Diff stimato | VO |
|---|---|---|---|---|
| 1 | TRUST1 — tipi, calcolo del livello, interfaccia dei fattori | nessuno | ~300 | 01, 03 |
| 2 | TRUST2 — `TrustStore` e percorsi dati | TRUST1 | ~400 | (base di 06, 08, 19, 24) |
| 3 | TRUST3 — sessioni, scadenze, prove, segnali, sospetto, avvisi | TRUST2 | ~480 | 01, 07, 18 |
| 4 | TRUST4 — fattore C (TOTP) | TRUST3 | ~380 | 06 |
| 5 | TRUST5 — `ZoneRuleSet`, tabella §7.2, `Authorize` | TRUST3 | ~450 | 09, 23 |
| 6 | TRUST6 — attese e coda delle modifiche | TRUST5 | ~350 | 19, 20 (coda) |
| 7 | TRUST7 — allarme rosso, PIN e frase di allarme | TRUST5, TRUST6 | ~400 | 21, 24 |
| 8 | TRUST8 — regole firmate, versioni, modifiche, revoca, anti-rollback | TRUST6, TRUST7 | ~550 (se supera, dividere: TRUST8b = anti-rollback e ancora) | 08, 19, 20, 22 |
| 9 | TRUST9 — `IZoneAuthorizer`, guasti, ambiti, testo con hash, aggancio a `ControlPlaneGate`, DI | TRUST8 | ~520 | 02, 10, 23 |
| 10 | TRUST10 — `TrustEndpoints`, contesto HTTP, frase di allarme in chat | TRUST9 | ~480 | 02, 18, 21 (HTTP) |
| 11 | TRUST11 — filtro di fiducia sul gruppo delle route owner, `TrustRouteMap` | TRUST10 | ~480 | 02, 09, 10 (HTTP) |

Task 4 e 5 possono andare in parallelo; Task 7 viene dopo Task 6 (la sostituzione della frase passa dalla coda). File condivisi: `TrustEngine.cs` lo creano Task 3 e lo modificano Task 4
(passaggio dei risultati di C), Task 7 (allarmi) e Task 8 (durate dalle regole), in ordine di DAG. `TrustServiceCollectionExtensions.cs`
lo crea Task 9; Task 10 aggiunge solo le sue righe sotto un proprio commento. `AssistantApiHost.cs` lo toccano Task 10 (mappa di
`TrustEndpoints`) e Task 11 (filtro di gruppo), in ordine di DAG.

---

## Task 1: TRUST1 — Tipi, calcolo del livello, interfaccia dei fattori

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/TrustModels.cs` (enum, record, costanti)
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/TrustLevelCalculator.cs`
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/FactorRegistry.cs`
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/TrustCanonical.cs` (digest della sfida)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/TrustLevelCalculatorTests.cs`, `.../Trust/FactorCatalogTests.cs`
- Test support: `tests/Ryzhuk.Assistant.Tests/Security/Trust/TrustTestSupport.cs` (`MutableClock : TimeProvider` con `Advance(TimeSpan)`, thread-safe: l'istante sotto `lock`, letto dal timer dei flussi,
  `FakeFactorVerifier`, `FakeTrustRequestContext` (chiave, posto, effimera impostabili), `TrustTestPaths.NewRoot()` con `TestDirectories.DeleteRecursive`)

**Interfaces:**
- Consumes: niente.
- Produces (il contratto per i sotto-piani 2-5):
```csharp
namespace Ryzhuk.Assistant.Core.Security.Trust;
public enum TrustLevel { L0 = 0, L1 = 1, L2 = 2, L3 = 3 }
public enum Place { Casa, Fuori, Sconosciuto }
public enum FactorId { A, B, C }                                   // VO-03: solo questi tre
public readonly record struct FactorSet(byte Mask) {
    public static FactorSet None { get; }
    public static FactorSet Of(params FactorId[] factors);
    public bool Has(FactorId f); public bool Contains(FactorSet other); public FactorSet With(FactorId f);
    public override string ToString();                              // "A+B", "" per None; ordine fisso A,B,C
    public static bool TryParse(string? text, out FactorSet set);   // solo "A","B","C" uniti da '+'; altro → false
}
public static class TrustDefaults {
    public static readonly TimeSpan L3Lifetime = TimeSpan.FromMinutes(10), L2Lifetime = TimeSpan.FromMinutes(30), L1Lifetime = TimeSpan.FromHours(8);
    public const int CMaxConsecutiveErrors = 5; public static readonly TimeSpan CLockout = TimeSpan.FromMinutes(15);
    public const int RedAlarmFailures = 10; public static readonly TimeSpan RedAlarmWindow = TimeSpan.FromHours(1);
    public static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(2);
    public const int MaxTransactionText = 500, MaxReason = 500, MaxSessions = 64;
}
public sealed record TrustDurations(TimeSpan L3, TimeSpan L2, TimeSpan L1) { public static TrustDurations Default { get; } public TimeSpan For(TrustLevel level); }
public sealed class ProofChallenge {                                  // classe, non record: niente `with`; costruttore internal
    internal ProofChallenge(string challengeId, string transactionText, ReadOnlyMemory<byte> nonce, Place place, DateTimeOffset issuedAt, DateTimeOffset expiresAt);
    public string ChallengeId { get; } public string TransactionText { get; } public ReadOnlyMemory<byte> Nonce { get; }
    public Place Place { get; } public DateTimeOffset IssuedAt { get; } public DateTimeOffset ExpiresAt { get; }   // solo get, nessun init
}
public sealed record FactorProof(FactorId Factor, string ChallengeId, ReadOnlyMemory<byte> Payload);   // C: 6 cifre ASCII; A/B: definiti dai sotto-piani 3 (A) e 2 (B)
public enum FactorOutcome { Verified, Rejected, Locked, Disabled, Unavailable }
public sealed record FactorVerification(FactorId Factor, FactorOutcome Outcome, bool Duress = false, string? DeviceId = null, DateTimeOffset? LockedUntil = null);
public interface IFactorVerifier {
    FactorId Factor { get; }
    ValueTask<FactorVerification> VerifyAsync(ProofChallenge challenge, FactorProof proof, CancellationToken ct);
}
public sealed class FactorRegistry(IEnumerable<IFactorVerifier> verifiers) { public IFactorVerifier? Get(FactorId f); }  // duplicato → InvalidOperationException
public static class TrustLevelCalculator { public static TrustLevel LevelFor(FactorSet verified, Place place); }
public static class TrustCanonical { public static byte[] ChallengeDigest(ProofChallenge c); }   // A e B firmano questo digest
```
Tabella di `LevelFor` (§4): `{}`→L0; `C`→L1; `A`→L2; `A+C`→L2; `B` a Casa→L2, `B` altrove→L0 (non alza, VO-05); `A+B` a Casa→L3,
`A+B` altrove→L2; `B+C` a Casa→L2, altrove→L1; `A+B+C` a Casa→L3, altrove→L2. `ChallengeDigest` = SHA-256 di `"ryzhuk-trust-v1"` + campi a lunghezza prefissata
(4 byte big-endian) `ChallengeId`, `Nonce`, UTF-8 di `TransactionText`, `Place` come stringa, `ExpiresAt` in secondi Unix.
> **Nota 2026-11-22 (TRUST1, implementato):** codifica fissata nel codice: luogo come nome ASCII (`Casa`, `Fuori`, `Sconosciuto`; `Sconosciuto` = 0), scadenza come stringa decimale dei secondi Unix, testo UTF-8 stretto (un surrogato isolato è un errore). Vettore di prova: id `ch-1`, nonce `0102030405060708`, testo `Pay 42.90 EUR to ACME`, luogo `Casa`, scadenza `1790000000` -> SHA-256 `7e3b4b3d86469a2168e2061d9385078db6901a29b7443eafc96e080b41b523c8` (test `ChallengeDigest_FixedVector_ForThePhoneSide`).

- [ ] **Step 1: Write the failing tests** in `TrustLevelCalculatorTests`: una riga `[Theory]` per ogni riga della tabella sopra per i 3 posti
  (es. `LevelFor(FactorSet.Of(FactorId.B), Place.Fuori) == TrustLevel.L0`); `LevelFor_IsMonotonicInFactors` (8 sottoinsiemi × 3 posti:
  aggiungere un fattore non abbassa mai il livello); `FactorSet_ToStringAndParse_RoundTrip` (`"A+B"`, `"C"`, `""`);
  `FactorSet_TryParse_RejectsUnknown` per `"D"`, `"birthdate"`, `"A+A"`, `"a"`, `" A"`; `ChallengeDigest_ChangesWhenTextChangesByOneChar`
  (`"42,90 €"` contro `"42,91 €"`); `ChallengeDigest_IsStable` (due chiamate uguali, testo non ASCII).
- [ ] **Step 2: Write the failing tests** in `FactorCatalogTests`: `FactorId_HasExactlyABC` (`Enum.GetNames<FactorId>()` uguale a `["A","B","C"]`);
  `Registry_RejectsDuplicateVerifier`; `Registry_UnknownFactor_ReturnsNull`; `NoFactorTypeOutsideTheCatalog` (NetArchTest: nessuna classe
  che implementa `IFactorVerifier` in `Ryzhuk.Assistant.Core` fuori da `Security.Trust`).
- [ ] **Step 3: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build` (attesa: errore di compilazione), poi con gli stub
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~Ryzhuk.Assistant.Tests.Security.Trust"` → FAIL; citare una riga rossa per test.
- [ ] **Step 4: Implement** i tipi e le tre classi statiche nei file sopra.
- [ ] **Step 5: Run** lo stesso filtro → PASS; `powershell -NoProfile -File scripts/pick-reviewer.ps1` → ultima riga `REVIEWER: revisore-sicurezza`.
- [ ] **Step 6: Commit** `Add trust levels, places, factor catalog and level calculator (TRUST1)`.

---

## Task 2: TRUST2 — `TrustStore` e percorsi dati

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Modify: `src/Ryzhuk.Assistant.Core/Storage/AssistantDataPaths.cs` (solo proprietà nuove, vicino a `AuditKeyPath`)
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/TrustStore.cs`, `.../Trust/TrustStoreRecords.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/TrustStoreTests.cs`

**Interfaces:**
- Consumes: `FactorId`, `FactorSet` (Task 1); `SqliteConnectionFactory.Open(string)`; `AssistantDataPaths`.
- Produces:
```csharp
// AssistantDataPaths
public string TrustDirectory { get; }          // <root>/trust
public string TrustDatabasePath { get; }       // <root>/trust/trust.db
public string TrustRulesKeyPath { get; }       // <root>/trust/rules-signing.key
public string TrustEnforcedMarkerPath { get; } // <root>/trust/enforced.marker

public enum LockdownKind { None, Duress, RedAlarm }
public enum PendingState { Waiting, Applied, Cancelled, Failed }
public sealed record FactorState(FactorId Factor, int ConsecutiveFailures, DateTimeOffset? LockedUntil, long LastAcceptedStep,
    string? DeviceId, DateTimeOffset? RevokedAt);
public sealed record AlarmState(LockdownKind Kind, string? ReasonCode, DateTimeOffset? Since);
public sealed record SignedRuleSet(long Seq, string PrevBodySha256, string BodyJson, string BodySha256, string Signature, string KeyId,
    DateTimeOffset CreatedAt, string? ProofRef);   // PrevBodySha256 = BodySha256 della seq precedente, "" solo per seq 1; l'assurance NON sta nella riga
public sealed record PendingChange(string Id, string Kind, string Summary, string PayloadJson, string PayloadSha256,
    DateTimeOffset RequestedAt, DateTimeOffset ActivatesAt, PendingState State, bool HalfwayNotified);
public sealed class TrustStoreUnavailableException(string code) : Exception(code) { public string Code { get; } = code; }

public sealed class TrustStore(AssistantDataPaths paths, TimeProvider time) {
    public T UpdateFactorState<T>(FactorId f, Func<FactorState, (FactorState Next, T Result)> update); // BEGIN IMMEDIATE, un solo writer
    public FactorState GetFactorState(FactorId f);
    public int RecordProofFailure(FactorId? f, DateTimeOffset at);   // ritorna i fallimenti in [at-1h, at]
    public AlarmState GetAlarm(); public void SetAlarm(AlarmState s);
    public long AppendRuleVersion(SignedRuleSet v); public IReadOnlyList<SignedRuleSet> ListRuleVersionsNewestFirst(int max);
    public void InsertPending(PendingChange p); public IReadOnlyList<PendingChange> ListPending(PendingState? state = null);
    public bool TryTransitionPending(string id, PendingState from, PendingState to); public bool MarkHalfwayNotified(string id);
    public byte[]? GetSetting(string key); public void SetSetting(string key, byte[] value);   // es. HMAC della frase di allarme
}
```
Schema: tabelle `meta(schema_version)`, `factor_state`, `proof_failures(at)`, `alarm` (una riga), `rule_versions(seq PK)`, `pending_changes(id PK)`,
`settings(key PK)`; WAL; versione `1`. `AppendRuleVersion` accetta solo `Seq == max + 1` (1 sul DB vuoto) e `PrevBodySha256` uguale al
`BodySha256` della riga più nuova, nella stessa transazione `BEGIN IMMEDIATE`; altrimenti `TrustStoreUnavailableException("rule_chain_broken")`. Un DB illeggibile o una versione sconosciuta → `TrustStoreUnavailableException("trust_store_unavailable")`
(il motore lo tratta come guasto, Task 9). `proof_failures` più vecchie di 1 h si cancellano a ogni inserimento.

- [ ] **Step 1: Write the failing tests** in `TrustStoreTests` (radice temporanea per test, `TestDirectories.DeleteRecursive`; lettura del DB vivo con
  `TestDirectories.ReadSharedText` solo per lo scan):
  `FactorState_DefaultsForNewFactor` (0 errori, `LastAcceptedStep == -1`); `UpdateFactorState_SixteenConcurrentCallers_AreSerialized`
  (16 thread incrementano `ConsecutiveFailures`: risultato 16); `RecordProofFailure_CountsOnlyLastHour` (orologio: 3 a t0, 2 a t0+61 min → 2);
  `Alarm_RoundTrip`; `RuleVersions_NewestFirst`; `AppendRuleVersion_RequiresContiguousSeqAndPrevHash` (seq 3 dopo 1 → eccezione; seq 2 con
  `PrevBodySha256` diverso dall'hash della seq 1 → eccezione `rule_chain_broken`); `Pending_TransitionIsCompareAndSet` (seconda `Waiting→Applied` → false);
  `Setting_RoundTripsBinary`.
  Hostile pass: `MalformedRow_IsUnavailable` (riga `alarm` con `kind` ignoto → eccezione con codice), `OversizeSummary_IsRejected` (> 500),
  `DuplicatePendingId_IsRejected`, `NonAsciiCrLfAndNulInSummary_RoundTripOrReject` (NUL rifiutato), `UnknownSchemaVersion_IsUnavailable`;
  `StoredRows_ContainNoSecretValues` (nessun codice C né byte di seme in `trust.db` e `-wal`, saltando `-shm`).
- [ ] **Step 2: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~TrustStoreTests"` → FAIL.
- [ ] **Step 3: Implement** `TrustStore` (SQL solo parametrico, una connessione per operazione) e le proprietà di `AssistantDataPaths`.
- [ ] **Step 4: Run** lo stesso filtro → PASS.
- [ ] **Step 5: Commit** `Add trust store and trust data paths (TRUST2)`.

---

## Task 3: TRUST3 — Sessioni, scadenze, prove, segnali, sospetto, avvisi

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/TrustEngine.cs`, `.../Trust/TrustSessionTable.cs`, `.../Trust/TrustAlerts.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/TrustEngineTests.cs`, `.../Trust/IdentitySuspicionTests.cs`

**Interfaces:**
- Consumes: Task 1 (tipi, `FactorRegistry`, `TrustLevelCalculator`, `TrustCanonical`), Task 2 (`TrustStore`); `AuditLedger.Write(...)`,
  `AssistantEventBus.BuildEnvelope(...)`/`Publish(...)`, `SecretRedactor`.
- Produces:
```csharp
// classi sealed (non record: niente `with`), costruttori internal, proprietà solo get: li crea solo il motore
public sealed class TrustSnapshot { internal TrustSnapshot(/* stessi campi */);
    public string SessionKey { get; } public Place Place { get; } public TrustLevel Level { get; } public FactorSet Factors { get; }
    public DateTimeOffset? ExpiresAt { get; } public bool FreshProofRequired { get; } public LockdownKind Lockdown { get; } }
public sealed class OperationProof { internal OperationProof(/* stessi campi */);
    public string ChallengeId { get; } public string SessionKey { get; } public string TransactionTextSha256 { get; } public FactorSet Factors { get; }
    public Place Place { get; } public DateTimeOffset VerifiedAt { get; } }
public sealed record ProofResult(TrustSnapshot Session, TrustSnapshot Shown, IReadOnlyList<FactorVerification> Results, OperationProof? Operation);
public enum RiskSignalKind { Normal, NewDevice, NewNetwork, IntegrityFailed }
public sealed record RiskSignal(RiskSignalKind Kind, string ReasonCode);
public interface ITrustRequestContext { string SessionKey { get; } Place Place { get; } bool IsEphemeral { get; }   // unica implementazione nell'Api (Task 10);
    string? RequestId { get; } }                                                     // senza richiesta HTTP: Sconosciuto, effimera, RequestId null;
                                                                                     // RequestId: 128 bit casuali del server per richiesta, mai da intestazioni
public interface ITrustSettingsSource { TrustDurations Durations { get; } FactorSet EnabledFactors { get; } }   // Task 8 lo lega alle regole firmate
public interface ITrustEngine {                                                      // sessione e posto sempre da ITrustRequestContext
    TrustSnapshot Current();                                                         // per le decisioni
    TrustSnapshot Shown();                                                           // per il client: sotto duress i valori di una prova vera (VO-21)
    ProofChallenge IssueChallenge(string transactionText);                           // TrustException("invalid_transaction_text")
    ValueTask<ProofResult> SubmitProofAsync(FactorProof proof, CancellationToken ct);
    void ApplySignal(RiskSignal signal);                                             // solo abbassa
    bool TryConsumeOperationProof(OperationProof proof);                             // tutti i campi uguali al record del motore, una volta
    TrustSnapshot? Peek(string sessionKey);                                          // per chiave, senza ITrustRequestContext (flussi, Task 11); null se assente o scaduta
    long SecurityEpoch { get; }                                                      // +1 su: sospetto, LockdownKind.RedAlarm, revoca di fattore, attivazione di una
                                                                                     // versione delle regole (Shadow→Enforce compreso); MAI su Duress (VO-21)
    long DuressEpoch { get; }                                                        // +1 a ogni duress (Task 7, ITrustEpoch.BumpDuress), MAI su altro; la leggono solo
                                                                                     // i flussi (Task 11), mai esposta al client né in /status
}
public interface IIdentitySuspicion { void Suspect(string reason, string reporter); }        // identity.suspect(reason), VO-18
public enum TrustAlertKind { Suspicion, SensitiveAccess, PendingStarted, PendingHalfway, PendingEnded, PendingCancelled, PendingFailed,
    RedAlarm, RedAlarmClosed, RulesTampered, FactorLocked }
public sealed record TrustAlert(TrustAlertKind Kind, string Code, string Text, DateTimeOffset At);
public interface ITrustAlertSink { void Raise(TrustAlert alert); }           // avviso visibile: PC e Telegram
public sealed class EventBusTrustAlertSink(AuditLedger audit, AssistantEventBus events, TimeProvider time) : ITrustAlertSink;  // evento "rz.assistant.trust.alert", EventRisk.High
public sealed class TrustException(string code) : Exception(code) { public string Code { get; } = code; }
public sealed class TrustEngine(FactorRegistry factors, TrustStore store, ITrustSettingsSource settings, ITrustRequestContext request,
    ITrustAlertSink alerts, AuditLedger audit, TimeProvider time) : ITrustEngine, IIdentitySuspicion {
    internal ProofChallenge IssueEnrollmentChallenge(FactorId factor);   // solo RuleChangeService (Task 8): accetta solo `factor`, anche se spento
}
internal interface ITrustEpoch { void Bump(string reason); void BumpDuress(); }   // implementata da TrustEngine (stessa istanza in DI: Task 9 Step 5), mai pubblica: la
                                                               // usano solo TrustAlarms (Task 7) e RuleChangeService (Task 8); audit trust.epoch col motivo.
                                                               // Implementazione ESPLICITA (`void ITrustEpoch.Bump`, `void ITrustEpoch.BumpDuress`): nessun
                                                               // metodo pubblico `Bump` su `TrustEngine`, che Api può risolvere da DI. Chi la usa riceve
                                                               // `TrustEngine` nel costruttore pubblico e fa il cast `(ITrustEpoch)engine` dentro Core:
                                                               // un costruttore pubblico con un parametro di tipo internal è CS0051 e DI non lo vedrebbe
```
Regole:
- **Sfida.** Il testo va in NFC; si rifiuta se vuoto, oltre 500 caratteri, con categorie Unicode `Cc`, `Cf` (U+200B-U+200F, U+202A-U+202E,
  U+2066-U+2069 compresi) o NUL. Nonce di 32 byte da `RandomNumberGenerator`. La sfida scade dopo 2 minuti e vale solo per la sessione
  e il posto con cui è nata (per una sessione effimera: per il posto e la classe `bearer`).
- **Prove.** Su una sfida ogni fattore si prova al massimo una volta (una seconda prova dello stesso fattore → `Rejected`, codice
  `factor_repeated`, non conta come errore). Le prove dei fattori diversi si sommano in **una** `OperationProof` per `ChallengeId`, che il
  motore tiene e aggiorna; quando è consumata la sfida è chiusa e non accetta altre prove. Un fattore fuori da `settings.EnabledFactors`
  → `Disabled` senza chiamare il verificatore (eccezione: la sfida di `IssueEnrollmentChallenge`). Il livello della sessione diventa
  `max(attuale, LevelFor(fattori della sfida, posto))`, con scadenza `now + settings.Durations.For(livello)`; una sessione effimera non
  conserva livelli: conta solo la `OperationProof` della richiesta. `Rejected`/`Locked` → `store.RecordProofFailure`. Il livello sale
  **solo** in `SubmitProofAsync` con esito `Verified` e `Duress == false`; l'audit `trust.proof.*` va scritto prima di alzare il livello,
  e se fallisce il livello non sale.
- **Scadenza.** `Current` restituisce L0 e `FactorSet.None` quando `now >= ExpiresAt`. Tabella con al massimo 64 sessioni: con una nuova
  oltre il limite esce la più vecchia.
- **Segnali** `NewDevice`/`NewNetwork`/`IntegrityFailed` → L0; `Normal` → nessun cambiamento.
- **Sospetto** su tutte le sessioni: livello `min(attuale, L1)` (L0 resta L0), `FreshProofRequired = true` fino alla prossima prova riuscita,
  avviso `Suspicion` con il motivo passato da `SecretRedactor` e troncato a 500 caratteri, audit `trust.suspect`. La prova riuscita
  successiva scrive `trust.suspect.closed`.
- **Prova d'operazione.** `OperationProof` si emette quando la sfida ha almeno un fattore verificato e vale 2 minuti.
  `TryConsumeOperationProof` la accetta una volta sola e solo se **tutti** i campi sono uguali al record del motore: un id inventato, o un
  id vero con `Factors`, `Place`, `SessionKey` o hash del testo cambiati → false.

- [ ] **Step 1: Write the failing tests** in `TrustEngineTests` (verificatori finti di Task 1, `MutableClock`):
  `NormalSignal_AtL0_StaysL0` e `ProofA_GivesL2` (VO-01); `L3_At11Minutes_IsL0` (A+B a Casa, `Advance(11 min)` → `Level == L0`, VO-07);
  `L2_At29MinutesStillL2_At31MinutesL0`; `L1_At8HoursAndOneMinute_IsL0`;
  `RejectedProof_DoesNotRaiseAndRecordsFailure`; `DuressProof_DoesNotRaise`; `ProofOnExpiredChallenge_IsRejected`;
  `ProofFromOtherSession_IsRejected`; `NewDeviceSignal_DropsToL0`; `SameFactorTwiceOnOneChallenge_SecondRejected`;
  `ConsumedChallenge_AcceptsNoMoreProofs`; `DisabledFactor_VerifierNotCalled`; `EphemeralSession_LevelNotKept` (due contesti effimeri:
  il secondo è L0); `ForgedOperationProof_NotConsumed` (id nuovo; id vero con `Factors` cambiati; altra sessione → false);
  `IssueChallenge_RejectsBidiControlAndOversizeText` (U+202E, U+0007, NUL, 501 caratteri);
  `AuditFailure_LevelDoesNotRise` (`TestDirectories.ReplaceFileWithDirectory` sul file di audit);
  `NoPublicMemberRaisesLevelExceptSubmitProof` (reflection: i metodi pubblici di `ITrustEngine` e `IIdentitySuspicion` sono esattamente quelli
  dichiarati sopra, e nessuno accetta `Place` o `TrustSnapshot`; una chiave di sessione la accetta solo `Peek`, che legge e non alza mai; `ITrustEpoch` non è pubblica; il tipo concreto `TrustEngine`
  non ha metodi pubblici `Bump` né `BumpDuress` (`typeof(TrustEngine).GetMethods(Public | Instance)`), e le due implementazioni sono esplicite
  (nome del metodo privato `Ryzhuk.Assistant.Core.Security.Trust.ITrustEpoch.Bump`); nessun costruttore pubblico di Core ha parametri di tipo non pubblico);
  `Peek_ByKey_NullWhenUnknownOrExpired`; `TrustRecords_HaveNoPublicConstructorOrSetter`
  (`ProofChallenge`, `TrustSnapshot`, `OperationProof`: nessun costruttore pubblico, nessuna proprietà con `set` o `init`
  (`IsExternalInit` tra i modificatori richiesti), nessun metodo `<Clone>$`, quindi non sono record e `with` non compila).
- [ ] **Step 2: Write the failing tests** in `IdentitySuspicionTests`: `Suspect_AtL3_GivesL1AndAlert` (l'avviso finto riceve `Suspicion`
  con il motivo, VO-18); `Suspect_AtL0_StaysL0`; `Suspect_SetsFreshProofRequired_ClearedByNextProof`; `Suspect_ReasonIsRedactedAndCapped`
  (motivo con una chiave finta di `ProfileValidationTests` → assente da avviso e audit); `Suspect_IncrementsSecurityEpoch`.
- [ ] **Step 3: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~TrustEngineTests|FullyQualifiedName~IdentitySuspicionTests"` → FAIL.
- [ ] **Step 4: Implement** `TrustEngine`, `TrustSessionTable` (lock unico per sessione), `EventBusTrustAlertSink`.
- [ ] **Step 5: Run** lo stesso filtro → PASS.
- [ ] **Step 6: Commit** `Add trust engine sessions, expiry, lower-only signals and identity suspicion (TRUST3)`.

---

## Task 4: TRUST4 — Fattore C (TOTP RFC 6238)

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/Totp.cs`, `.../Trust/TotpFactorVerifier.cs`, `.../Trust/TotpSeedStore.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/TotpTests.cs`, `.../Trust/TotpFactorVerifierTests.cs`

**Interfaces:**
- Consumes: `IFactorVerifier`, `FactorVerification` (Task 1); `TrustStore.UpdateFactorState` (Task 2).
- Produces:
```csharp
public static class Totp {
    public const int Digits = 6; public const int PeriodSeconds = 30; public const int SeedBytes = 20;
    public static long StepAt(DateTimeOffset t);                                   // floor(unix / 30)
    public static string Compute(ReadOnlySpan<byte> seed, long step, int digits = Digits);   // HMACSHA1, troncamento dinamico RFC 4226
    public static byte[] NewSeed();                                                // RandomNumberGenerator, 20 byte
    public static string OtpAuthUri(ReadOnlySpan<byte> seed);  // otpauth://totp/Ryzhuk:owner?secret=<BASE32>&issuer=Ryzhuk&algorithm=SHA1&digits=6&period=30
}
public interface ITotpSeedStore { bool IsAvailable { get; } ValueTask<byte[]?> ReadSeedAsync(CancellationToken ct); ValueTask WriteSeedAsync(ReadOnlyMemory<byte> seed, CancellationToken ct); }
public sealed class UnavailableTotpSeedStore : ITotpSeedStore;   // predefinito: il seme sta nel caveau (§4), che arriva col sotto-piano 4
public sealed class TotpFactorVerifier(ITotpSeedStore seeds, TrustStore store, TimeProvider time) : IFactorVerifier;   // Factor == FactorId.C
```
Regole: payload valido = esattamente 6 byte ASCII `0-9`, tutto il resto → `Rejected` (conta come errore). Si accettano i passi `now-1`, `now`,
`now+1`. Si rifiuta ogni passo `<= LastAcceptedStep` (anti-replay, anche se l'orologio torna indietro). Il confronto usa
`CryptographicOperations.FixedTimeEquals`. Successo → `ConsecutiveFailures = 0`, `LastAcceptedStep = passo`. Errore →
`ConsecutiveFailures + 1`; al quinto `LockedUntil = now + 15 min` e il contatore torna a 0 (dopo il blocco, altri 5 errori bloccano di nuovo). Durante il blocco → `Locked` senza calcolare il codice. Un fattore
revocato (`RevokedAt != null`) → `Disabled`. Seme assente o store non disponibile → `Unavailable`. Il seme si azzera con
`CryptographicOperations.ZeroMemory` dopo ogni uso. Il seme si legge (async) **prima** della transazione; controllo del blocco, confronto,
controllo del passo e scrittura dello stato stanno nel solo callback sincrono di `UpdateFactorState`.

- [ ] **Step 1: Write the failing tests** in `TotpTests` con i vettori di RFC 6238 appendice B (seme ASCII `"12345678901234567890"`, SHA-1),
  ridotti a 6 cifre: T=59 → `"287082"`, T=1111111109 → `"081804"`, T=1111111111 → `"050471"`, T=1234567890 → `"005924"`,
  T=2000000000 → `"279037"`, T=20000000000 → `"353130"`. Poi `OtpAuthUri_HasBase32SecretAndParameters` (seme RFC → il parametro del segreto è il Base32 RFC 4648 del seme, 32 caratteri senza `=`, che inizia con `GEZDGNBV`)
  e `NewSeed_Is20RandomBytes`.
- [ ] **Step 2: Write the failing tests** in `TotpFactorVerifierTests` (seed store finto in memoria, `MutableClock`):
  `SameCodeTwice_SecondIsRejected` (VO-06); `SixthAttemptAfterFiveErrors_IsLocked` (5 codici sbagliati → `Rejected`; il sesto, anche corretto,
  → `Locked` con `LockedUntil == t + 15 min`, VO-06); `AfterLockout_CorrectCodeIsVerified`; `AfterLockoutExpires_FiveMoreErrors_LockAgain`; `SuccessResetsErrorCount`;
  `PreviousAndNextStep_AreAccepted_TwoStepsAway_Rejected`; `ClockMovedBack_DoesNotReopenUsedStep`; `Lockout_SurvivesNewVerifierInstance`
  (stesso `TrustStore`, verificatore nuovo); `SameCodeFromSixteenCallers_IsAcceptedOnce` (16 thread, un solo `Verified`);
  `NonDigitOrWrongLengthPayload_IsRejected` (`"12345"`, `"1234567"`, `"12 456"`, `"١٢٣٤٥٦"` cifre arabe, NUL);
  `UnavailableSeedStore_GivesUnavailable`; `RevokedFactor_GivesDisabled`; `ProductionDefault_IsUnavailableUntilVault`
  (`UnavailableTotpSeedStore` → `Unavailable`).
- [ ] **Step 3: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~TotpTests|FullyQualifiedName~TotpFactorVerifierTests"` → FAIL.
- [ ] **Step 4: Implement** `Totp`, `TotpFactorVerifier`, `UnavailableTotpSeedStore`; in `TrustEngine` un `Locked` di C manda anche l'avviso `FactorLocked`.
- [ ] **Step 5: Run** lo stesso filtro più `FullyQualifiedName~TrustEngineTests` → PASS.
- [ ] **Step 6: Commit** `Add TOTP factor C with single-use codes and lockout (TRUST4)`.

---

## Task 5: TRUST5 — `ZoneRuleSet`, tabella di §7.2, `Authorize`

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/ZoneRuleSet.cs`, `.../Trust/ZoneDefaults.cs` (la tabella), `.../Trust/ZoneDecision.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/ZoneRuleSetTests.cs`, `.../Trust/ZoneTableTests.cs`

**Interfaces:**
- Consumes: Task 1 (tipi), Task 3 (`TrustSnapshot`, `OperationProof`).
- Produces:
```csharp
public static class ZoneIds { public const string Chat = "chat", Memory = "memory", Jobs = "jobs", Accounts = "accounts", Cards = "cards", Rules = "rules",
    Control = "control"; }   // Control: nessuna cella di partenza → Strongest(place); route owner che allargano ciò che l'assistente può fare (Task 11)
public enum ZoneOperation { Read, Write, Use, CreateBinding, Reveal, Pay, CreateOrWidenMandate, Tighten, Loosen }
public enum TrustEnforcement { Shadow, Enforce }
public enum RequirementKind { None, Proof, PhoneApproval }
public enum DelayRule { None, Standard, OneHour, TwentyFourHours }   // Standard = riga «allentare» di §10
public enum ScopeExemption { None, InsideBinding, InsideMandate }
public sealed record ZoneRequirement(RequirementKind Kind, TrustLevel MinLevel, IReadOnlyList<FactorSet> AnyOf, bool OperationSignature,
    bool Notify, DelayRule Delay, ScopeExemption Exemption = ScopeExemption.None, ZoneRequirement? OutsideScope = null);
    // Exemption != None: dentro l'abbinamento/mandato vale questa cella, fuori vale OutsideScope (obbligatorio)
public static class RequirementOrder {
    public static bool IsAtLeastAsStrong(ZoneRequirement a, ZoneRequirement b);   // ricorsivo su OutsideScope, vedi sotto
    public static ZoneRequirement Max(ZoneRequirement cell, ZoneRequirement strongest);   // per il lockdown
}
public sealed record ZoneCell(string Zone, Place Place, ZoneOperation Op, ZoneRequirement Requirement);
public sealed record PendingRequest(string Kind, string Summary, string PayloadJson);
public sealed record AuthorizationContext(string TransactionText, DateTimeOffset Now, string? BindingId = null,
    string? MandateId = null, OperationProof? Proof = null, PendingRequest? Pending = null);
    // nessun booleano di ambito: BindingId (solo accounts Use) e MandateId (solo cards Pay) li risolve ZoneAuthorizer con IScopeResolver (Task 9)
public abstract record ZoneDecision {
    public sealed record Allowed(bool Notify) : ZoneDecision;
    public sealed record NeedsProof(IReadOnlyList<FactorSet> AnyOf, TrustLevel MinLevel, string TransactionText, bool OperationSignature, bool Notify) : ZoneDecision;
    public sealed record PhoneApproval(string TransactionText, bool Notify) : ZoneDecision;
    public sealed record Delayed(TimeSpan Wait, DateTimeOffset Until, bool Notify, string? PendingId) : ZoneDecision;
}                                                                       // nessun caso «chiuso» (V7)
public sealed record ZoneRuleSet(int Version, TrustEnforcement Enforcement, TrustDurations Durations, FactorSet EnabledFactors,
    IReadOnlyList<ZoneCell> Cells) {
    public static ZoneRuleSet Default { get; }                           // §7.2, Enforcement = Shadow, EnabledFactors = None
    public static ZoneRequirement Strongest(Place place);
    public ZoneRequirement RequirementFor(string zone, Place place, ZoneOperation op);   // zona ignota → Strongest(place)
    internal ZoneDecision Authorize(string zone, Place place, ZoneOperation op, TrustSnapshot session, AuthorizationContext ctx,
        bool insideResolvedScope);   // solo ZoneAuthorizer (lo calcola con IScopeResolver) e RuleChangeService (sempre false)
    public string ToCanonicalJson(); public static ZoneRuleSet Parse(string json);       // TrustException("invalid_rules")
}
```
**Tabella di partenza (`ZoneDefaults`, copia esatta di §7.2).** Notazione: `P(L, insiemi)` = `Proof` con livello minimo e insiemi accettati;
`Tel` = `PhoneApproval`; `+firma` = `OperationSignature`; `+avviso` = `Notify`; attesa con `DelayRule`.

| Zona / op | Casa | Fuori | Sconosciuto |
|---|---|---|---|
| `chat` Read | None | None | None (sola lettura) |
| `chat` Write | None | None | Tel |
| `memory` Read/Write | P(L2, [A],[B]) | P(L2, [A]) | Tel (ogni richiesta) |
| `jobs` Read/Write | P(L2, [A],[B]) | P(L2, [A]) | Tel (ogni richiesta) |
| `accounts` Use | None `InsideBinding`; fuori: `OutsideScope` = cella `CreateBinding` di Casa | come Casa, `OutsideScope` = `CreateBinding` di Fuori | Tel (ogni uso) |
| `accounts` CreateBinding | P(L3, [A+B]) | P(L2, [A+C]) +avviso, `OneHour` | Tel +avviso, `TwentyFourHours` |
| `accounts` Reveal | P(L3, [A+B]) +firma | P(L2, [A+C]) +firma +avviso | Tel +firma +avviso |
| `cards` Pay | None `InsideMandate`; fuori: `OutsideScope` = P(L2, [A]) +firma | come Casa | Tel +firma +avviso |
| `cards` CreateOrWidenMandate | P(L3, [A+B]) | P(L2, [A+C]) +avviso, `OneHour` | Tel +avviso, `TwentyFourHours` |
| `cards` Reveal | P(L3, [A+B]) +firma | P(L2, [A+C]) +firma +avviso | Tel +firma +avviso |
| `rules` Tighten | P(L2, [A],[B]) (subito; il bearer da solo è L0, §12) | P(L2, [A]) (subito) | Tel (subito) |
| `rules` Loosen | P(L3, [A+B]), `Standard` | P(L2, [A+C]) +avviso, `TwentyFourHours` | Tel +avviso, `TwentyFourHours` |

`Strongest`: Casa `P(L3, [A+B])`; Fuori `P(L2, [A+C]) +avviso`; Sconosciuto `Tel +avviso`. Le operazioni non elencate per una zona
nota (es. `memory` Pay) usano `Strongest`.

**Algoritmo di `Authorize`** (pure, nessun effetto collaterale):
1. Requisito = `RequirementFor(...)`. Esenzione: vale la cella solo con `insideResolvedScope == true` (calcolato da `ZoneAuthorizer`, mai
   dal chiamante); altrimenti vale `OutsideScope`.
2. Se `session.Lockdown != None` e zona ≠ `chat` → requisito = `RequirementOrder.Max(requisito, Strongest(place))`: tipo, insiemi e
   livello di `Strongest` salvo che la cella sia già almeno così forte, e in ogni caso **l'attesa e la firma della cella**, avviso sempre
   acceso. Un blocco non toglie mai un'attesa né un avviso (§11 alza le prove, §10 resta).
3. `None` → `Allowed(Notify)`. `PhoneApproval` → serve `ctx.Proof` con `Factors.Has(A)`, `Place == place` e SHA-256 del testo uguale,
   altrimenti `PhoneApproval(text, Notify)`.
4. `Proof`: soddisfatto se c'è un insieme in `AnyOf` contenuto nei fattori e il livello è ≥ `MinLevel`. Con `+firma` (o
   `FreshProofRequired`, o lockdown, o sessione effimera) i fattori si prendono da `ctx.Proof`; altrimenti da `session`. `ctx.Proof`
   vale solo con hash del testo uguale, `Place == place` e `SessionKey` della sessione (o stessa classe effimera).
   Se il requisito non è soddisfatto → `NeedsProof`.
5. Soddisfatto e attesa ≠ `None` → `Delayed(wait, Now + wait, Notify, null)` (l'attesa la calcola `DelayPolicy` di Task 6; fino a Task 6
   `Standard` = 24 h); altrimenti `Allowed(Notify)`. `Authorize` non consuma la prova: la consumano `ZoneAuthorizer` (Task 9) e
   `RuleChangeService` (Task 8) **prima** di restituire sia `Allowed` sia `Delayed`.
`Parse` rifiuta: fattori fuori da A/B/C, `Proof` con `AnyOf` vuoto o con un insieme vuoto (sarebbe «chiusa» o aperta per sbaglio),
`MinLevel` più alto di quello che gli insiemi possono dare nel posto (`LevelFor`), attese su `chat`/`memory`/`jobs`, zone duplicate,
un'esenzione senza `OutsideScope`, una durata più corta di `ChallengeLifetime`, JSON con chiavi duplicate o sconosciute.

**Ordine fra requisiti** (`IsAtLeastAsStrong(a, b)`, usato dal lockdown qui e dal diff in Task 8): si confrontano le due versioni
«appiattite», dentro e fuori dall'esenzione (fuori = `OutsideScope`, ricorsivo; una cella senza esenzione vale uguale nei due casi);
`a ≥ b` se vale in entrambe. Fra requisiti appiattiti: vero se `b.Kind == None`; falso se `a.Kind == None` e `b.Kind != None`; `Kind`
diversi → non confrontabili → falso; con lo stesso `Kind`: ogni insieme di `a.AnyOf` contiene un insieme di `b.AnyOf`,
`a.MinLevel >= b.MinLevel`, firma e avviso non tolti, attesa non accorciata. L'attesa si confronta per **durata effettiva**, mai per
posizione nell'enum `DelayRule` (dove `Standard` precede `OneHour` ma vale 24 h fuori da Casa L3): `a` non accorcia se per ogni
`TrustLevel` L0-L3 `DelayPolicy.For(a.Delay, cella.Place, livello) >= DelayPolicy.For(b.Delay, cella.Place, livello)`. Fino a Task 6 si
usa la tabella fissa `None` 0, `OneHour` 1 h, `Standard` 1 h a Casa L3 e 24 h altrove, `TwentyFourHours` 24 h; Task 6 la sostituisce con `DelayPolicy`.

- [ ] **Step 1: Write the failing tests** in `ZoneTableTests`: una riga `[Theory]` per ogni cella della tabella (zona, posto, op →
  `Kind`, `MinLevel`, `AnyOf` come stringhe `"A+B"`, firma, avviso, attesa); `EveryCellOpens_NoZoneIsClosed` (VO-09: per ogni zona ×
  posto × op esiste un `TrustSnapshot` + `OperationProof` finti che danno `Allowed` o `Delayed`);
  `UnknownZone_GetsStrongestPerPlace` (VO-09: Casa A+B, Fuori A+C con avviso, Sconosciuto `PhoneApproval` con avviso).
- [ ] **Step 2: Write the failing tests** in `ZoneRuleSetTests`: `TelegramWithoutPhoneSignature_PasswordReveal_GivesPhoneApproval` (VO-23: posto
  `Sconosciuto`, `accounts` Reveal → `PhoneApproval`); `ChatRead_FromUnknown_IsAllowed`; `MemoryAtHome_WithB_IsAllowed`;
  `MemoryOutside_WithBOnly_NeedsProofA`; `RevealAtHome_SessionL3WithoutOperationProof_NeedsProof`; `RevealOutside_WithCOnly_NeedsProof`;
  `OperationProofForOtherText_IsNotAccepted`; `OperationProof_IsSingleUse` (con `ITrustEngine.TryConsumeOperationProof` del Task 3);
  `InsideBinding_UseIsAllowedWithoutProof` (`insideResolvedScope: true`); `OutsideMandate_PayNeedsSignedA` (`insideResolvedScope: false`);
  `AuthorizationContext_HasNoBooleanScope` (riflessione: nessuna proprietà `bool` in `AuthorizationContext`);
  `IsAtLeastAsStrong_ComparesEffectiveDelay` (cella `OneHour` contro `Standard` a `Fuori` → false, anche se `OneHour` viene dopo nell'enum); `Lockdown_MemoryAtHomeNeedsAB`; `FreshProofRequired_IgnoresSessionFactors`;
  `RedAlarm_LoosenFromOutside_StillDelayed24h` e `Duress_CreateMandate_StillDelayed` (lockdown + A+C da Fuori → `Delayed` 24 h / 1 h,
  `Notify == true`); `RulesTightenAtHome_SessionL0_NeedsAOrB`; `ProofFromOtherPlace_IsNotAccepted`; `IsAtLeastAsStrong_RemovingExemptionScope`
  (cella `cards` Pay di partenza contro None senza esenzione → false); `AuthorizeHasNoCallerOutsideTrust` (NetArchTest: in `Ryzhuk.Assistant.Core`
  solo `Security.Trust` dipende da `ZoneRuleSet`; il metodo è `internal`, quindi l'Api non lo può chiamare);
  `LoosenOutside_WithAC_IsDelayed24h`; `Parse_RejectsEmptyFactorSet`, `Parse_RejectsUnknownFactor` (`"D"`), `Parse_RejectsDuplicateKeys`,
  `Parse_RejectsDelayOnJobs`; `CanonicalJson_RoundTripsAndIsStable`.
- [ ] **Step 3: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~ZoneTableTests|FullyQualifiedName~ZoneRuleSetTests"` → FAIL.
- [ ] **Step 4: Implement** i tre file.
- [ ] **Step 5: Run** lo stesso filtro → PASS.
- [ ] **Step 6: Commit** `Add zone rule set, default zone table and authorization decision (TRUST5)`.

---

## Task 6: TRUST6 — Attese di sicurezza e coda delle modifiche

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/DelayPolicy.cs`, `.../Trust/PendingChangeQueue.cs`, `.../Trust/PendingChangeTicker.cs`
- Modify: `src/Ryzhuk.Assistant.Core/Security/Trust/ZoneRuleSet.cs` (il passo 5 di `Authorize` e il confronto delle attese in
  `RequirementOrder.IsAtLeastAsStrong` usano `DelayPolicy.For`, al posto della tabella fissa di Task 5)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/DelayPolicyTests.cs`, `.../Trust/PendingChangeQueueTests.cs`

**Interfaces:**
- Consumes: `PendingChange`, `TrustStore` (Task 2); `ITrustAlertSink`, `OperationProof`, `ITrustEngine.TryConsumeOperationProof` (Task 3); `DelayRule` (Task 5).
- Produces:
```csharp
public enum ChangeKind { Tighten, DisableZone, RevokeDevice, Loosen, ExtendDuration, ToggleFactor, AddDevice, CreateOrWidenFromOutside, RecoveryOnNewPc }
public static class DelayPolicy {
    public static TimeSpan For(ChangeKind kind, Place place, TrustLevel level);
    public static TimeSpan For(DelayRule rule, Place place, TrustLevel level);   // Standard ≡ Loosen
}
public interface IPendingChangeQueue {
    PendingChange Enqueue(PendingRequest request, TimeSpan wait);                     // wait > 0, altrimenti ArgumentOutOfRange
    void RegisterHandler(string kind, Func<PendingChange, CancellationToken, Task> apply);
    Task<int> TickAsync(CancellationToken ct);                                        // applica le scadute, ritorna quante
    bool Cancel(string id, OperationProof proof);                                     // L2 sul testo "Annulla modifica <id>"
    IReadOnlyList<PendingChange> ListWaiting();
}
public sealed class PendingChangeQueue(TrustStore store, ITrustEngine engine, ITrustAlertSink alerts, AuditLedger audit, TimeProvider time) : IPendingChangeQueue;
public sealed class PendingChangeTicker(IPendingChangeQueue queue, TimeProvider time) : BackgroundService;   // PeriodicTimer 30 s
```
Valori: `Tighten`, `DisableZone`, `RevokeDevice` → 0; `Loosen`, `ExtendDuration`, `ToggleFactor`, `AddDevice` → 24 h, ma 1 h se
`place == Casa && level == L3`; `CreateOrWidenFromOutside` → 1 h; `RecoveryOnNewPc` → 24 h. `DelayRule.OneHour` → 1 h,
`TwentyFourHours` → 24 h, `None` → 0.
Avvisi: `PendingStarted` subito, `PendingHalfway` al primo tick dopo `RequestedAt + wait/2`, `PendingEnded` all'applicazione,
`PendingCancelled`. La transizione è compare-and-set (`TryTransitionPending`): l'avviso e l'audit si scrivono **prima** di chiamare
l'handler. Se all'ora stabilita non c'è un handler per quel tipo → `Failed` + audit + avviso `PendingFailed`, e la modifica non si
applica mai. Per annullare serve `LevelFor(proof.Factors, proof.Place) >= L2`; il testo `"Annulla modifica <id>"` viene legato e
la prova consumata.

- [ ] **Step 1: Write the failing tests** in `DelayPolicyTests`: una riga `[Theory]` per ogni `ChangeKind` × {Casa L3, Casa L2, Fuori L2,
  Sconosciuto L0} con i valori sopra; in particolare `Loosen_FromHomeWithL2_Is24h` (VO-19); `DelayOrder_UsesEffectiveDuration_NotEnumPosition`
  (`RequirementOrder.IsAtLeastAsStrong` con attese `OneHour` contro `Standard`: false in ogni posto, perché a `Fuori` e a Casa L2
  `Standard` vale 24 h; `TwentyFourHours` contro `Standard` → vero; `Standard` contro `TwentyFourHours` a Casa → false, a Casa L3 vale 1 h).
- [ ] **Step 2: Write the failing tests** in `PendingChangeQueueTests` (`MutableClock`, avviso finto, handler che conta):
  `OneHourWait_NotAppliedAt59Min_AppliedAt61Min`; `TwentyFourHourWait_NotAppliedAt23h59_AppliedAt24h01`;
  `Cancelled_IsNeverApplied` (VO-19); `Cancel_WithOnlyC_IsRefused` (L1); `Cancel_ProofReplay_IsRefused`;
  `ThreeAlerts_StartHalfEnd`; `MissingHandler_FailsClosed`; `TwoTickers_ApplyOnce` (due `TickAsync` in parallelo → handler chiamato una volta);
  `Restart_PendingSurvives` (coda nuova sullo stesso store applica a +61 min).
- [ ] **Step 3: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~DelayPolicyTests|FullyQualifiedName~PendingChangeQueueTests"` → FAIL.
- [ ] **Step 4: Implement** i tre file, il passo 5 di `Authorize` e il confronto delle attese in `RequirementOrder`; quando c'è `ctx.Pending`, `Delayed.PendingId` lo riempie `IZoneAuthorizer` (Task 9), non `ZoneRuleSet`.
- [ ] **Step 5: Run** lo stesso filtro più `FullyQualifiedName~ZoneRuleSetTests` → PASS.
- [ ] **Step 6: Commit** `Add security delays and the pending change queue (TRUST6)`.

---

## Task 7: TRUST7 — Allarme rosso, PIN e frase di allarme

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/TrustAlarms.cs`, `.../Trust/DuressPhraseMatcher.cs`
- Modify: `src/Ryzhuk.Assistant.Core/Security/Trust/TrustEngine.cs` (conteggio dei fallimenti, `Duress`, chiusura dei lockdown)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/RedAlarmTests.cs`, `.../Trust/DuressTests.cs`

**Interfaces:**
- Consumes: `TrustStore` (`AlarmState`, `RecordProofFailure`, `GetSetting`/`SetSetting`), `TrustEngine`, `ITrustAlertSink`, `IPendingChangeQueue` (Task 6); `LocalSecretBox.Protect/Unprotect` (solo Windows).
- Produces:
```csharp
public enum RedAlarmReason { DecoyUsed, InjectorBypassed, RulesSignatureInvalid, TooManyFailedProofs }
public interface IRedAlarm { void Raise(RedAlarmReason reason, string detailCode); LockdownKind Current { get; } }   // i sotto-piani 4-5 chiamano Raise
public enum DuressSource { Pin, Phrase }
public interface IDuressSignal { void ReportDuress(DuressSource source); }
public sealed record SilentAlarm(DuressSource Source, DateTimeOffset At);
public interface ISilentAlarmSender { ValueTask SendAsync(SilentAlarm alarm, CancellationToken ct); }   // contatto P1 nel caveau: sotto-piano 4
public sealed class AuditOnlySilentAlarmSender(AuditLedger audit) : ISilentAlarmSender;                // predefinito fino al sotto-piano 4
public sealed class TrustAlarms(TrustStore store, TrustEngine engine, ITrustAlertSink alerts, ISilentAlarmSender silent,
    AuditLedger audit, TimeProvider time) : IRedAlarm, IDuressSignal;
public sealed class DuressPhraseMatcher(TrustStore store, IDuressKeyProtector keys) { public bool Matches(string message); public void SetPhrase(string phrase); public bool HasPhrase { get; } }
public interface IDuressKeyProtector { byte[] Protect(byte[] key); byte[] Unprotect(byte[] stored); }   // LocalSecretBox su Windows; finto nei test
```
Regole:
- **Allarme rosso.** Tutte le sessioni a L0, `AlarmState(RedAlarm, reason, now)` persistito, avviso `RedAlarm` visibile, audit
  `trust.alarm.red`. Scatta al decimo fallimento in un'ora (`RecordProofFailure` ≥ 10) e su `Raise`.
- **Duress (PIN o frase).** Tutte le sessioni a L0, `AlarmState(Duress, source, now)` persistito, `((ITrustEpoch)engine).BumpDuress()` (anche al rinnovo), `ISilentAlarmSender.SendAsync`, audit
  `trust.duress`. **Nessun** avviso visibile e **nessun** evento sul bus. Una prova con `Duress == true` dà al chiamante lo stesso
  `FactorOutcome.Verified` di una prova vera, ma il livello non sale e il duress si rinnova. `Shown()` e `ProofResult.Shown` danno
  livello, fattori, scadenza e `FreshProofRequired` che avrebbe dato la prova vera; le decisioni usano solo `Current()` (VO-21).
- **Chiusura** di entrambi: una sfida con fattori ⊇ `A+B` a `Casa` oppure ⊇ `A+C` a `Fuori`, tutti senza `Duress`. Allora
  `AlarmState(None)`, audit `trust.alarm.closed`, avviso `RedAlarmClosed` (solo per il rosso). Un solo fattore non basta, e da
  `Sconosciuto` non si chiude.
- **Frase.** Una chiave HMAC-SHA256 di 32 byte, conservata in `settings` protetta da `IDuressKeyProtector`. Il messaggio passa per
  NFKC, `ToLowerInvariant`, trim e spazi compressi; si confronta l'HMAC dell'intero messaggio con `FixedTimeEquals`. La frase deve
  avere almeno 12 caratteri dopo la normalizzazione e non è mai scritta in chiaro. La prima impostazione è uno stringimento; sostituirla
  o cancellarla è un allentamento (avviso + attesa `Standard`, voce in coda `trust.duress.replace` con il solo HMAC nuovo), così chi
  costringe l'owner alla console non la spegne in silenzio. Se la chiave manca o non si apre → `Matches` = false
  e audit `trust.duress.key_unavailable`.

- [ ] **Step 1: Write the failing tests** in `RedAlarmTests`: `TenFailedProofsInOneHour_RaisesAlarm` (9 → nessun allarme, il decimo → `RedAlarm`,
  sessioni a L0, avviso, VO-24); `FailuresOlderThanOneHour_DoNotCount`; `SingleFactorProof_DoesNotClose` (solo A); `AC_FromOutside_Closes`
  (VO-24); `AB_AtHome_Closes`; `FromUnknown_CannotClose`; `RedAlarm_SurvivesRestart` (engine nuovo sullo stesso store → `Lockdown == RedAlarm`);
  `ExternalRaise_DecoyUsed_SetsAlarm`; `RedAlarm_IncrementsSecurityEpoch` (via `ITrustEpoch`, una volta per allarme).
- [ ] **Step 2: Write the failing tests** in `DuressTests`: `Phrase_SendsSilentAlarmAndZeroesLevels` (VO-21: sender finto chiamato una volta, avviso
  visibile mai chiamato, nessun envelope sul bus); `DuressPinProof_LooksVerifiedButDoesNotRaise` (VO-21); `AfterDuress_NextZoneNeedsTwoFactors`
  (`memory` a Casa con sessione A → `NeedsProof` A+B); `NonDuressAB_ClosesDuress`; `PhraseMatch_IsWholeMessageAfterNormalization`
  (maiuscole e spazi doppi → match; frase dentro una frase più lunga → nessun match); `Phrase_TooShort_IsRefused`;
  `DuressProof_ShownEqualsGenuineRun` (stesso orologio, una prova vera e una sotto duress: `Shown` uguali campo per campo, `Current().Level == L0`);
  `ReplacePhrase_IsDelayedAndAlerts` (la vecchia frase resta valida fino all'applicazione);
  `Phrase_NotStoredInClear` (scan di `trust.db` e `-wal`); `KeyUnavailable_NoMatchAndAudit`; `Duress_DoesNotChangeSecurityEpoch`;
  `Duress_IncrementsDuressEpochOnly` (PIN e frase: `DuressEpoch` +1 per ogni duress, anche al rinnovo, `SecurityEpoch` invariata; allarme rosso,
  sospetto e revoca non cambiano `DuressEpoch`).
- [ ] **Step 3: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~RedAlarmTests|FullyQualifiedName~DuressTests"` → FAIL.
- [ ] **Step 4: Implement** `TrustAlarms`, `DuressPhraseMatcher`, `AuditOnlySilentAlarmSender`, `LocalSecretBoxDuressKeyProtector` (dietro
  `OperatingSystem.IsWindows()`; altrove `Matches` = false) e le modifiche a `TrustEngine`.
- [ ] **Step 5: Run** lo stesso filtro più `FullyQualifiedName~TrustEngineTests` → PASS.
- [ ] **Step 6: Commit** `Add red alarm, duress PIN and duress phrase (TRUST7)`.

---

## Task 8: TRUST8 — Regole firmate, versioni, modifiche, revoca

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/RuleSetSigner.cs`, `.../Trust/ZoneRuleSetProvider.cs`, `.../Trust/RuleDiff.cs`, `.../Trust/RuleChangeService.cs`,
  `.../Trust/TrustRulesStartup.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/ZoneRuleSetProviderTests.cs`, `.../Trust/RuleChangeServiceTests.cs`

**Interfaces:**
- Consumes: `ZoneRuleSet` (Task 5), `DelayPolicy`, `IPendingChangeQueue` (Task 6), `IRedAlarm` (Task 7, solo `RuleChangeService` e `TrustRulesStartup`), `TrustStore`, `ITrustEngine`; il pattern
  di chiave Ed25519 di `PeerIdentityStore` (`src/Ryzhuk.Assistant.Core/Fabric/PeerIdentityStore.cs`) e `LocalSecretBox`.
- Produces:
```csharp
public enum SignerAssurance { Software, UserPresence }
public interface IRuleSetSigner {                        // il sotto-piano 2 ne registra uno UserPresence (Windows Hello/TPM, gesto a ogni firma)
    string KeyId { get; } SignerAssurance Assurance { get; }
    ValueTask<byte[]> SignAsync(ReadOnlyMemory<byte> digest, CancellationToken ct);
    bool Verify(ReadOnlySpan<byte> digest, ReadOnlySpan<byte> signature);
}
public sealed class Ed25519RuleSetSigner(AssistantDataPaths paths) : IRuleSetSigner;   // Software: TrustRulesKeyPath, LocalSecretBox su Windows
public sealed record RuleAnchor(long Seq, string BodySha256);
public interface IRuleVersionAnchor {                    // sotto-piano 2: contatore monotono del TPM fuori da <data>, scritto col gesto UserPresence
    bool IsAvailable { get; } RuleAnchor? Read();        // null = nessuna versione mai ancorata
    ValueTask AdvanceAsync(RuleAnchor anchor, CancellationToken ct);   // solo in avanti: Seq <= attuale → TrustException("anchor_not_monotonic")
}
public sealed class NoRuleVersionAnchor : IRuleVersionAnchor;   // predefinito di questo piano: IsAvailable = false, Read() = null
public enum RuleLoadStatus { Genesis, Ok, FellBackToOlderVersion, FellBackToDefaults, StoreUnavailable }
public sealed record RuleLoadResult(RuleLoadStatus Status, string? FailureReason) {   // Failed = manomissione: chi chiama Reload alza l'allarme
    public bool IsFailed => FailureReason is not null;
    public static RuleLoadResult Ok(RuleLoadStatus status); public static RuleLoadResult Failed(RuleLoadStatus status, string reason);
}
public sealed class ZoneRuleSetProvider(TrustStore store, IEnumerable<IRuleSetSigner> signers, IRuleVersionAnchor anchor,
    ITrustAlertSink alerts, AuditLedger audit, AssistantDataPaths paths, TimeProvider time) : ITrustSettingsSource {   // mai IRedAlarm (ciclo DI)
    public ZoneRuleSet Active { get; } public RuleLoadStatus Status { get; } public RuleLoadResult Reload();   // non lancia, non alza allarmi
}
public static class RuleDiff { public static ChangeKind Classify(ZoneRuleSet from, ZoneRuleSet to); }   // usa RequirementOrder (Task 5)
public sealed record RuleChangeRequest(ZoneRuleSet Proposed, string Summary);
public sealed class RuleChangeService(ZoneRuleSetProvider rules, IEnumerable<IRuleSetSigner> signers, IRuleVersionAnchor anchor, TrustStore store,
    TrustEngine engine, IPendingChangeQueue pending, IRedAlarm alarm, ITrustAlertSink alerts, AuditLedger audit, AssistantDataPaths paths,
    TimeProvider time) {   // ((ITrustEpoch)engine).Bump dopo ogni versione attivata (Allowed o handler di Delayed) e dopo ogni RevokeFactor
                           // riuscita; il cast sta dentro Core come in TrustAlarms (G2: niente tipi internal nel costruttore pubblico)
    public ZoneDecision Request(RuleChangeRequest change, OperationProof? proof);   // zona "rules", op dal diff; sessione e posto dal motore
    public bool RevokeFactor(FactorId lost, OperationProof proofWithTheOtherTwo);                                // VO-22, nessuna attesa
}
public sealed class TrustRulesStartup(ZoneRuleSetProvider rules, IRedAlarm alarm) : IHostedService;   // StartAsync: primo Reload; Failed → Raise
```
Regole:
- **Firma.** Ogni versione salva `BodyJson = ToCanonicalJson()`, `BodySha256` e la firma di
  `"ryzhuk-rules-v2\n" + Seq + "\n" + PrevBodySha256 + "\n" + BodySha256`: sequenza e hash del corpo precedente stanno dentro ciò che si firma.
  `ProofRef` = id della sfida con cui è stata autorizzata; `KeyId` sceglie il firmatario che verifica, e l'assurance di una versione è
  quella del firmatario **registrato** con quel `KeyId`, mai un valore letto dalla riga. La firma la fa solo
  `RuleChangeService`, dopo un `Allowed` o all'applicazione di un `Delayed`, col firmatario di assurance più alta registrato.
- **Assurance** (§7.1 «chiave L3»). La chiave software (DPAPI dell'utente) la può usare ogni processo dello stesso utente, quindi:
  `Shadow → Enforce` è rifiutato (`TrustException("signer_without_user_presence")`) se la versione non è firmata da un firmatario
  `UserPresence`, e (`TrustException("rules_anchor_unavailable")`) se `anchor.IsAvailable == false`; al caricamento una versione firmata
  `Software` vale solo se è `Shadow`, ogni sua cella è `IsAtLeastAsStrong` della cella di `Default` (sull'unione delle chiavi) **e** non
  esiste ancora un'ancora alta (vedi sotto); altrimenti è manomissione.
- **Anti-rollback** (stesso utente: può aggiungere, cancellare o sostituire righe e file in `<data>`). Si chiama **ancora alta** uno
  qualunque di: il marcatore `enforced`, una versione della catena firmata da un firmatario `UserPresence`, `anchor.Read() != null`.
  1. *Catena.* Le versioni vanno da `Seq` 1 senza buchi e ogni `PrevBodySha256` è il `BodySha256` della precedente; un buco o un hash
     diverso → manomissione.
  2. *Downgrade.* Con un'ancora alta, ogni versione firmata `Software` che segue è manomissione, anche se `Shadow` e almeno forte quanto
     `Default`: un firmatario più debole non è mai accettato dopo uno più forte.
  3. *Ancora.* Ogni versione salvata con un firmatario `UserPresence` fa `anchor.AdvanceAsync(new RuleAnchor(Seq, BodySha256))` prima di
     diventare attiva (se fallisce, la versione non si attiva). Al caricamento, con `anchor.Read() == (S, h)`: la catena deve contenere la
     `Seq` S con hash `h`; una catena più corta di S (righe più nuove cancellate) o un hash diverso → manomissione.
  4. *Registro.* Ogni salvataggio scrive l'audit `trust.rules.saved` con `seq` e `BodySha256`; una `seq` nel registro più alta della più
     nuova del DB → manomissione (righe cancellate anche senza ancora). Un DB con versioni ma senza alcun `trust.rules.genesis` nel
     registro (`AuditLedger.ReadAll()` dà `[]` se il file manca, `AuditLedger.cs:102-106`) → manomissione.
- **Caricamento** (`Reload`). Si scorrono le versioni dalla più nuova; vince la prima con hash, firma, assurance, catena e ancora validi e
  `Parse` riuscito. Se la più nuova non è valida → audit `trust.rules.tampered`, avviso `RulesTampered`, stato
  `FellBackToOlderVersion` e risultato `Failed("newest_invalid")` (VO-08). Rollback rilevato dall'ancora o dal registro (punti 3-4), nessuna versione valida ma alcune presenti,
  **oppure DB vuoto con il marcatore** → `Default` in `Enforce`, `FellBackToDefaults` e `Failed` (motivo `rollback_anchor`,
  `rollback_audit`, `no_valid_version` o `marker_without_rules`). DB vuoto senza marcatore → genesi
  solo se non c'è traccia di una genesi precedente: `anchor.Read() == null` e nessuna azione `trust.rules.*` nel registro. Con
  `anchor.Read() != null` (`trust/` e registro cancellati) la genesi è manomissione: `Default` in `Enforce` + `Failed("genesis_after_anchor")`, mai una genesi
  `Shadow` nuova. La genesi firma `Default` (`Shadow`) col firmatario di assurance più alta registrato (quindi `UserPresence` se ce n'è uno,
  e allora avanza l'ancora), salva, audit `trust.rules.genesis` e avviso. Store illeggibile → `StoreUnavailable` (risultato `Ok`: è un guasto, non una manomissione; il motore va `Unavailable`).
  Limite dichiarato: senza firmatario `UserPresence` né ancora (prima del sotto-piano 2) cancellare tutto riporta a `Default` `Shadow`, che
  è il massimo che la chiave software può comunque firmare; `accounts`, `cards` e `rules` restano sempre `Enforce` (Task 9). Una reinstallazione
  voluta con ancora presente passa dall'allarme rosso e dalla sua chiusura con A+B a Casa (Task 7).
- **Allarme delle regole** (nona revisione, MEDIUM-1). Il provider non conosce `IRedAlarm`: `TrustAlarms` dipende dal motore e il motore
  dal provider, quindi un arco provider → allarme chiuderebbe un ciclo che le factory di inoltro nascondono al controllo di DI. Si toglie
  l'arco, mai un legame tardivo (che dividerebbe lo stato fra istanze). `Reload` non lancia, non alza allarmi e restituisce `RuleLoadResult`;
  nessun costruttore chiama `Reload` né `Raise`. Prima del primo `Reload` `Status == StoreUnavailable` e `Active` = `Default` in `Enforce`,
  quindi il motore è `Unavailable` (fail-closed). Ogni chiamante con `IsFailed` fa `alarm.Raise(RulesSignatureInvalid, FailureReason)`
  una volta: `TrustRulesStartup.StartAsync` (primo caricamento) e `RuleChangeService` dopo ogni ricarica (versione attivata, handler di
  `Delayed`, `RevokeFactor`), tutti e tre attraverso un solo metodo privato `ReloadAndRaise()` (ricarica e, con `IsFailed`, un solo
  `Raise`): nessun percorso ricarica per conto suo (follow-up LOW-1 della decima revisione). Un `Reload` fallito non mette mai in `Active` la versione rifiutata: resta la più nuova valida o `Default`
  in `Enforce`.
- **Classificazione.** Il diff scorre l'**unione** delle chiavi (zona, posto, op) delle due versioni con `RequirementFor` (una cella mancante
  vale `Strongest`). È `Loosen` se una chiave qualunque non è `RequirementOrder.IsAtLeastAsStrong(nuova, vecchia)` (ricorsivo su
  `OutsideScope`, Task 5), se una durata si allunga (`ExtendDuration`), se cambia `EnabledFactors` (`ToggleFactor`) o se `Enforce → Shadow`;
  altrimenti è `Tighten`.
- **Apribilità** (V7). Si rifiuta (`TrustException("rules_unopenable")`) una proposta in cui una cella apribile nella versione attiva non lo è
  più: una cella `Proof` deve avere un insieme ⊆ `EnabledFactors`, una `PhoneApproval` richiede `A` acceso; ogni durata ≥ `ChallengeLifetime`.
  Solo la revoca (§11) ne è esente.
- **Applicazione.** `Authorize(rules, place, Tighten|Loosen, …, insideResolvedScope: false)`. Se esce `Allowed` o `Delayed` e c'è
  `proof`, prima `engine.TryConsumeOperationProof(proof)`: se false → `NeedsProof`, nulla firmato e nulla in coda (una prova riusata non
  accoda due allentamenti). Se esce `Allowed` → si firma, si salva e si ricarica (`ReloadAndRaise()`); con `Shadow → Enforce`
  si scrive il marcatore. Se esce `Delayed` → si accoda il tipo `"trust.rules.apply"` con il JSON proposto; l'handler, all'ora stabilita,
  verifica che la versione di base non sia cambiata (se è cambiata → `Failed`), firma, salva e ricarica (`ReloadAndRaise()`).
- **Bootstrap.** Finché `Active.Enforcement == Shadow`, accendere un fattore `X` (`ToggleFactor` che aggiunge e basta) non ha attesa, ma
  richiede una prova verificata di `X` stesso su `IssueEnrollmentChallenge(X)` ed è sempre audit + avviso. Senza questo non si potrebbe
  mai ottenere il primo L3.
- **Revoca** (§11, VO-22). Servono i due fattori rimasti, verificati sulla sfida `"Revoca fattore <X>"`, da qualsiasi posto. Si salva
  `FactorState.RevokedAt`, si toglie `X` da `EnabledFactors` con una versione firmata (è uno stringimento, ricaricata con `ReloadAndRaise()`) e si porta a L0 ogni sessione
  che contiene `X`. Il motore non chiama più il verificatore di `X` e risponde `Disabled`.

- [ ] **Step 1: Write the failing tests** in `ZoneRuleSetProviderTests`: `EmptyStore_WritesSignedGenesisInShadow`; `ByteAlteredInNewestVersion_LoadsPreviousSignedAndWarns`
  (VO-08: un byte di `BodyJson` cambiato → `Active.Version` = precedente, avviso `RulesTampered`, `Reload()` = `Failed("newest_invalid")`);
  `WrongKeySignature_IsIgnored`; `DeletedDatabase_WithEnforcedMarker_StaysEnforced`; `AllVersionsInvalid_UsesDefaultsAndFails`;
  `CorruptDatabase_IsStoreUnavailable`; `EmptyDatabase_WithEnforcedMarker_StaysEnforced`; `Genesis_WithPriorRulesAudit_IsTamper`;
  `Genesis_WritesAuditAndAlert`; `SoftwareSignedWeakerThanDefault_IsRejectedOnLoad`; `SoftwareSignedEnforceVersion_IsRejectedOnLoad`.
  Anti-rollback (H1 della seconda revisione): `SoftwareSignedShadowAfterEnforce_IsTamper` (catena con una versione `UserPresence` in
  `Enforce` e marcatore, poi una riga nuova `Shadow` = `Default` firmata col software, con catena corretta → `Active` resta la versione
  `UserPresence`, `FellBackToOlderVersion`, `Failed`); `NewestVersionDeleted_WithAnchor_IsTamper` (ancora finta a seq 5,
  DB con seq 1-4 → `FellBackToDefaults`, `Enforce`, `Failed("rollback_anchor")`); `NewestVersionDeleted_AuditShowsHigherSeq_IsTamper` (nessuna ancora, registro
  con `trust.rules.saved seq=3`, DB con seq 1-2 → `FellBackToDefaults`); `TrustDirAndAuditDeleted_WithAnchor_IsTamperNotGenesis` (cartella
  `trust/` e file di audit cancellati, ancora finta a seq 2 → nessuna riga di genesi scritta, `Enforce`, `Failed("genesis_after_anchor")`); `ChainBreak_PrevHashMismatch_IsTamper`
  (riga con `PrevBodySha256` alterato e firma rifatta col software → rifiutata); `VersionsWithoutGenesisAudit_IsTamper`;
  `Genesis_WithUserPresenceSigner_IsSignedUserPresenceAndAnchored` (`KeyId` del firmatario `UserPresence`, ancora a seq 1).
  Allarme fuori dal provider (MEDIUM-1 della nona revisione): `ZoneRuleSetProvider_HasNoAlarmDependency` (riflessione: nessun parametro di
  un costruttore pubblico di `ZoneRuleSetProvider` è assegnabile a `IRedAlarm`, `IDuressSignal`, `TrustAlarms`, `ITrustEngine` o
  `TrustEngine`); `BeforeFirstReload_IsStoreUnavailable` (`Status == StoreUnavailable` **e** `Active.Enforcement == Enforce`); `Startup_FailedLoad_RaisesRulesSignatureInvalidOnce` (`TrustRulesStartup` con
  allarme finto, riga più nuova alterata → dopo `StartAsync` un solo `Raise(RulesSignatureInvalid, "newest_invalid")`);
  `Startup_GoodLoad_RaisesNothing`.
- [ ] **Step 2: Write the failing tests** in `RuleChangeServiceTests` (`MutableClock`, verificatori finti):
  `LoosenFromHomeWithL3_NotActiveAt59Min_ActiveAt61Min` e `LoosenCancelled_IsNeverApplied` (VO-19);
  `TightenFromOutside_IsActiveImmediately`, `LoosenFromOutside_NotActiveAt23h59_ActiveAt24h01` (VO-20);
  `TightenAtHome_BearerOnly_NeedsProof`; `MixedChange_IsLoosening`; `IncomparableCell_IsLoosening`; `LongerDuration_IsLoosening`;
  `RemovingFreeInsideMandate_IsLoosening` (`cards` Pay da esente-nel-mandato a None senza esenzione); `AddedWeakCell_IsLoosening` (zona nuova
  con cella None); `EnforceToShadow_IsLoosening`; `ShadowToEnforce_WithSoftwareSigner_IsRefused`;
  `ShadowToEnforce_WithUserPresenceSigner_IsImmediateAndWritesMarker` (e l'ancora finta avanza alla nuova seq, `SecurityEpoch` +1);
  `ActivatedVersion_IncrementsSecurityEpoch` (anche da handler di `Delayed`); `RevokeFactor_IncrementsSecurityEpoch`;
  `ShadowToEnforce_WithoutAnchor_IsRefused` (`NoRuleVersionAnchor` → `rules_anchor_unavailable`); `AnchorAdvanceFails_VersionNotActivated`;
  `LoosenProofReused_NotQueuedTwice` (stessa `OperationProof` su due `Request` → la seconda `NeedsProof`, `ListWaiting().Count == 1`); `TightenThatClosesCell_IsRefused` (cella che chiede solo `C` con `C`
  spento); `DurationBelowChallengeLifetime_IsRefused`; `FirstFactorActivation_InShadow_HasNoDelay`; `EnableFactor_WithoutProofOfThatFactor_IsRefused`;
  `BaseChangedWhileWaiting_PendingFails`; `RevokeA_WithBC_ThenAProofsAreRejected` (VO-22: dopo la revoca la prova A del finto → `Disabled`);
  `RevokeA_WithOnlyB_IsRefused`; `ReloadFailedAfterActivation_RaisesRedAlarm` (allarme finto, `FakeRuleSetSigner` che rifiuta la verifica
  dalla seq appena salvata → `Reload` `Failed`, un solo `Raise(RulesSignatureInvalid, …)`, `Active` resta la versione precedente);
  `DelayedApply_ReloadFailed_RaisesRedAlarm` (allentamento in `Delayed`, all'ora stabilita l'handler firma e salva, `FakeRuleSetSigner`
  rifiuta dalla seq appena salvata → un solo `Raise(RulesSignatureInvalid, …)`, `Active` resta la precedente);
  `RevokeFactor_ReloadFailed_RaisesRedAlarm` (revoca di A con B+C, verifica rifiutata dalla seq della versione di revoca → un solo
  `Raise(RulesSignatureInvalid, …)`, `FactorState.RevokedAt` resta salvato).
- [ ] **Step 3: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~ZoneRuleSetProviderTests|FullyQualifiedName~RuleChangeServiceTests"` → FAIL.
- [ ] **Step 4: Implement** i quattro file; `TrustEngine` riceve `ITrustSettingsSource` = `ZoneRuleSetProvider`; i test che costruiscono il provider a mano chiamano `Reload()`
  dopo il costruttore; `TrustTestSupport` aggiunge `FakeRuleSetSigner(SignerAssurance)` (con `FailVerifyFromSeq`) e `FakeRuleVersionAnchor` (in memoria, monotono, `FailNextAdvance`).
- [ ] **Step 5: Run** lo stesso filtro più `FullyQualifiedName~Ryzhuk.Assistant.Tests.Security.Trust` → PASS.
- [ ] **Step 6: Commit** `Add signed zone rules, rule changes with delays and factor revocation (TRUST8)`.

---

## Task 9: TRUST9 — `IZoneAuthorizer`, guasti, aggancio a `ControlPlaneGate`, DI

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/ZoneAuthorizer.cs`, `.../Trust/PlaceResolver.cs`, `.../Trust/TrustServiceCollectionExtensions.cs`,
  `.../Trust/TrustTransactionText.cs`, `.../Trust/ScopeResolver.cs` (`IScopeResolver`, `NoScopeResolver`)
- Modify: `src/Ryzhuk.Assistant.Core/Runtime/ControlPlaneGate.cs:8-16` (`GateStatus` + `GateResult`), `:76-87` (ctor e controllo prima di `EvaluateForGate`)
- Modify: `src/Ryzhuk.Assistant.Api/ApiHelpers.cs:15-21` (due rami nuovi di `ToHttpResult`)
- Modify: `src/Ryzhuk.Assistant.Core/DependencyInjection.cs` (una chiamata `services.AddTrust()` vicino a `:243`)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/ZoneAuthorizerTests.cs`, `.../Trust/PlaceResolverTests.cs`, `tests/Ryzhuk.Assistant.Tests/Security/Trust/ControlPlaneGateTrustTests.cs`

**Interfaces:**
- Consumes: tutto il resto di questo piano; `ControlPlaneGate`, `GateRequest` (l'origine dichiarata non si usa per decidere).
- Produces (la chiamata dei sotto-piani 4 e 5):
```csharp
[Flags] public enum PlaceSignal { None = 0, ConsoleSession = 1, PcDeviceKeyVerified = 2, HomeNetworkMatched = 4,
    PhoneSignatureVerified = 8, PhoneIntegrityOk = 16, NewDeviceOrNetwork = 32 }                 // li attestano i sotto-piani 2-3 (Task 10)
public static class PlaceResolver { public static Place Resolve(PlaceSignal s); }                  // chiamato solo da HttpTrustRequestContext
public enum TrustComponent { Engine, Tpm, Vault }
public interface ITrustComponentProbe { TrustComponent Component { get; } bool IsAvailable(); }    // Tpm: sotto-piano 2, Vault: sotto-piano 4
public abstract record ZoneAuthorization {
    public sealed record Decided(ZoneDecision Decision, TrustSnapshot Session, TrustEnforcement Mode) : ZoneAuthorization;
    public sealed record Unavailable(TrustComponent Component, TrustEnforcement Mode) : ZoneAuthorization;   // guasto, non regola (§3.5)
}
public interface IZoneAuthorizer { ZoneAuthorization Authorize(string zone, ZoneOperation op, AuthorizationContext ctx); }   // posto e sessione: solo da ITrustRequestContext
public enum ScopeKind { Binding, Mandate }
public interface IScopeResolver {                        // sotto-piano 4 (caveau): abbinamento/mandato attivo, non scaduto, importo ed esercente
    bool IsInsideActiveScope(ScopeKind kind, string scopeId, string transactionText, DateTimeOffset now);   // controllati contro il testo
}
public sealed class NoScopeResolver : IScopeResolver;    // predefinito di questo piano: sempre false (nessuna esenzione finché manca il caveau)
public static class TrustTransactionText {               // testo firmato per gate, approvazioni e route: il telefono mostra anche il contenuto
    public static string Build(string action, string resource, string? payloadJson);
}   // "<action> <resource> · <sommario> · sha256:<64 hex>"; hash = SHA-256 della tupla con prefisso di lunghezza
    // (len32 little-endian del numero di byte UTF-8 + UTF-8 di action, poi resource, poi payloadJson, "" se null): copre TUTTO, quindi troncare la parte visibile non
    // fa mai coincidere due richieste diverse. Parte visibile: action e resource in NFC leggibili (Cc/Cf come \uXXXX, nient'altro escapato),
    // sommario = JSON canonico del payload (chiavi ordinate, Cc/Cf come \uXXXX); se il totale supera MaxTransactionText si tagliano prima
    // il sommario poi resource, ciascuno con il marcatore esplicito "…[+N]" (N = elementi di testo tolti); NFC PRIMA del taglio, taglio
    // solo su confini di elemento di testo (`StringInfo`), mai dentro una coppia surrogata o una sequenza combinata. IssueChallenge lo accetta sempre
public sealed class ZoneAuthorizer(ZoneRuleSetProvider rules, ITrustEngine engine, IPendingChangeQueue pending, ITrustAlertSink alerts,
    IEnumerable<ITrustComponentProbe> probes, IScopeResolver scopes, ITrustRequestContext request, AuditLedger audit) : IZoneAuthorizer;
public static class GateZoneMap { public static (string Zone, ZoneOperation Op) For(string capability);
    public static (string Zone, ZoneOperation Op) ForActionKind(string actionKind); }               // "memory." → (memory, Write), altro → (jobs, Write)
public static IServiceCollection AddTrust(this IServiceCollection services);
// ControlPlaneGate
public enum GateStatus { Executed, Pending, Denied, SandboxOnly, ProofRequired, TrustUnavailable }
public sealed record GateResult(PolicyDecision Decision, GateStatus Status, object? Value, string? ApprovalId, ZoneDecision? Trust = null);
public ControlPlaneGate(AssistantService assistant, AuditLedger audit, ApprovalsService approvals, SnapshotService snapshots,
    AssistantEventBus events, IZoneAuthorizer? zones = null);
```
Regole:
- **Posto** (§5): `Casa` solo con `ConsoleSession | PcDeviceKeyVerified | HomeNetworkMatched` tutti presenti; poi `Fuori` con
  `PhoneSignatureVerified | PhoneIntegrityOk`; tutto il resto, o `NewDeviceOrNetwork`, → `Sconosciuto`. Il posto lo calcola solo il
  sottosistema di fiducia (`ITrustRequestContext`); nessun chiamante lo passa e `Authorize` non accetta prove di posto dal chiamante.
- **Guasti** (VO-10): zona ≠ `chat` → `Unavailable` se `rules.Status == StoreUnavailable`, se c'è un'eccezione del motore o se manca o
  risponde false una sonda richiesta (`Engine` e `Tpm` per ogni zona ≠ `chat`, più `Vault` per `accounts` e `cards`). Una sonda **assente**
  conta come non disponibile. `Unavailable.Mode` = `Enforce` **sempre** per `accounts`, `cards` e `rules` (come `Decided.Mode`: coi
  predefiniti la sonda `Tpm` non è installata, e un reveal password in `Shadow` darebbe altrimenti `Unavailable(Tpm, Shadow)` e
  proseguirebbe); per le altre zone `Enforce` se il marcatore `trust-enforced` esiste o il DB non si legge, altrimenti la modalità attiva. Zona `chat` → si decide sempre: con il motore guasto si usano le celle `chat` di `ZoneRuleSet.Default` con la sessione a L0
  (quindi `chat` Write da `Sconosciuto` → `PhoneApproval`), mai `Allowed` incondizionato. Predefinite in questo piano: `Engine` reale; `Tpm`
  e `Vault` `NotInstalledProbe` (false) finché i sotto-piani 2 e 4 non registrano le loro.
- **Modalità.** `Decided.Mode` = la modalità attiva solo per le zone del percorso `ControlPlaneGate` e delle route (`memory`, `jobs`, `chat`,
  `control`); per `accounts`, `cards` e `rules` è sempre `Enforce` (§3.5: lo `Shadow` non apre mai il caveau né le regole).
- **Ambito.** `insideResolvedScope` = `scopes.IsInsideActiveScope(Binding, ctx.BindingId, ctx.TransactionText, ctx.Now)` solo per
  `accounts` Use con `BindingId` non nullo, `scopes.IsInsideActiveScope(Mandate, ctx.MandateId, …)` solo per `cards` Pay con `MandateId`;
  in ogni altro caso, con id sconosciuto, scaduto, revocato, con importo o esercente diversi dal testo, o con eccezione del resolver → false
  (vale `OutsideScope`). L'id e l'esito vanno nell'audit, mai il testo.
- **Effetti.** Prima di restituire `Allowed` **o** `Delayed`, se c'è `ctx.Proof` → `engine.TryConsumeOperationProof(ctx.Proof)`; se false
  → `NeedsProof` (niente in coda, niente eseguito): una prova riusata su `POST /rules/changes` o `/duress-phrase` non accoda N allentamenti.
  Con `Notify` → avviso `SensitiveAccess`. `Delayed` con `ctx.Pending` → `pending.Enqueue` e `PendingId` riempito. Ogni decisione → audit
  `trust.zone.<kind>` con zona, op, posto, SHA-256 del testo.
- **Concessione per richiesta.** Un `Allowed` con `request.RequestId != null` vale per la stessa (zona, op) nella stessa richiesta: una
  seconda `Authorize` con lo stesso `RequestId`, zona e op dà `Decided(Allowed)` senza riconsumare la prova (audit `trust.zone.reused`;
  tabella interna di al massimo 256 voci, 2 minuti). Serve al gate dietro il filtro delle route (Task 11): una prova, un consumo. Zona o
  op diverse → si decide di nuovo.
- **Gate.** Ogni `GateRequest`, qualunque sia `Origin.Type` o `Origin.Channel` (un'intestazione `X-Ryzhuk-Origin-Type` non salta mai il
  controllo), prima di `EvaluateForGate`. `GateZoneMap`: `memory_search` → (`memory`, Read), `memory_propose` → (`memory`, Write), ogni
  altra capability → (`jobs`, Write). Testo `TrustTransactionText.Build(ActionName, ResourceRef, PayloadJson)`: con il solo
  `"<ActionName> <ResourceRef>"` il testo sarebbe sempre `"memory.propose memory:propose"` (`MemoryEndpoints.cs:109-111`) e l'owner
  approverebbe al buio dal telefono. `Mode == Shadow` (anche con `Unavailable`, che per `accounts`/`cards`/`rules` non è mai `Shadow`) → audit
  `trust.shadow` e si prosegue come oggi. `Enforce`: `Allowed` → si prosegue; `NeedsProof`, `PhoneApproval` o `Delayed` → `ProofRequired`
  senza eseguire; `Unavailable` → `TrustUnavailable`. `zones == null` (solo test esistenti; `AddTrust()` lo registra sempre) → come oggi.
- **HTTP**: `ProofRequired` → 428 `{decision, trust:{kind, any_of:["A+B"], min_level, transaction_text, notify}}`; `TrustUnavailable` →
  503 `{error:"trust_unavailable", component}`.

- [ ] **Step 1: Write the failing tests** in `PlaceResolverTests`: una riga `[Theory]` per ogni combinazione rilevante (tre segnali di casa tutti presenti → `Casa`;
  ne manca uno → non `Casa`; solo firma del telefono → `Fuori`; firma senza integrità → `Sconosciuto`; `None` → `Sconosciuto`; `NewDeviceOrNetwork` → `Sconosciuto`);
  `PlaceTypes_DoNotDependOnOriginHeaders` (NetArchTest: `Ryzhuk.Assistant.Core.Security.Trust` non dipende da `Ryzhuk.Assistant.Contracts.ActionOrigin`,
  `OriginChannel` né `ActionOriginType`); `CallerEvidence_Ignored` (riflessione: nessun membro pubblico di `IZoneAuthorizer`, `ITrustEngine` o
  `ZoneAuthorizer` accetta `Place`, `PlaceSignal`, `TrustSnapshot` o una chiave di sessione, salvo `ITrustEngine.Peek` che legge soltanto).
- [ ] **Step 2: Write the failing tests** in `ZoneAuthorizerTests`: `VaultDown_PasswordDenied_ChatWorks` (VO-10: sonda `Vault` falsa → `accounts` Reveal `Unavailable(Vault, Enforce)`,
  `chat` Write da `Casa` L3 `Decided(Allowed)`); `EngineStoreUnavailable_OnlyChat`; `CorruptDatabase_LeavesOnlyChat`; `MissingProbe_CountsAsUnavailable`;
  `EngineFault_ChatWriteFromUnknown_NeedsPhone` (motore guasto, `Sconosciuto` → `chat` Write `Decided(PhoneApproval)`, non `Allowed`);
  `CorruptDb_WithMarker_UnavailableModeIsEnforce`; `Shadow_AccountsReveal_NeedsProof` (regole `Shadow`, `Sconosciuto` L0 → `Decided(NeedsProof|PhoneApproval, Mode: Enforce)`);
  `TelegramCommand_PasswordReveal_GoesToPhoneApproval` (VO-23: `FakeTrustRequestContext` con `PlaceSignal.None` → `Decided(PhoneApproval)`); `NotifyOnAllowed_RaisesSensitiveAccess`;
  `DelayedWithPending_EnqueuesAndReturnsId`; `OperationProofReplay_SecondTimeNeedsProof`;
  `BeforeFirstReload_OrdinaryZoneIsUnavailableEnforce` (provider costruito senza `Reload`, DB leggibile e nessun marcatore → `memory`
  Write `Unavailable(..., Enforce)`, mai `Shadow`; follow-up LOW-2 della decima revisione).
  Seconda revisione: `ShadowDefaults_PasswordRevealWithTpmMissing_IsUnavailableEnforce` (MEDIUM-6: regole `Shadow` di genesi, sonde
  predefinite `NotInstalledProbe` → `accounts` Reveal `Unavailable(Tpm, Enforce)`; stesso per `cards` Reveal e `rules` Loosen; `memory` Write
  → `Unavailable(Tpm, Shadow)`); `DelayedProofReplay_NotEnqueuedTwice` (M2: `rules` Loosen da Casa L3 con la stessa `OperationProof` due
  volte → la prima `Delayed` con `PendingId`, la seconda `NeedsProof`, `ListWaiting().Count == 1`); `UnknownBindingId_NeedsProof` (M1:
  `accounts` Use a Casa, `BindingId = "nope"`, resolver finto che conosce solo `"b1"` → `NeedsProof` con `AnyOf ["A+B"]`);
  `KnownBinding_UseIsAllowed` (`"b1"` attivo → `Allowed`); `ExpiredMandate_PayNeedsSignedA`; `MandateAmountMismatch_PayNeedsSignedA`
  (mandato «max 50 € su X», testo «51,00 € X» → `NeedsProof` con firma, VO-25 come contratto per il sotto-piano 4);
  `ResolverThrows_IsOutsideScope`; `ProductionDefault_NoScopeResolver_UseNeedsProof`; `SameRequestSecondAuthorize_ReusesGrant`
  (stesso `RequestId`, zona e op → `Allowed` senza secondo consumo; altro `RequestId` → `NeedsProof`).
- [ ] **Step 3: Write the failing tests** in `ControlPlaneGateTrustTests`: `Shadow_ExecutesAndAuditsTrustShadow`; `Enforce_MemoryWithoutProof_IsProofRequiredAndNotExecuted`
  (`performNow` mai chiamato); `Enforce_TrustUnavailable_IsNotExecuted`; `SelfInitiativeHeader_StillZoneChecked` (origine `SelfInitiative` e canale `console`
  in `Enforce` senza prova → `ProofRequired`, `performNow` mai chiamato); `NullAuthorizer_BehavesAsBefore`;
  `ProductionDefaults_AreShadow` (DI reale con `AddTrust()` e radice temporanea → `Mode == Shadow`); `ProductionDefaults_GateStillExecutes`
  (stessa DI, `Tpm`/`Vault` non installati, `memory_propose` → `Executed` con audit `trust.shadow`); `CorruptDb_WithMarker_Is503`
  (marcatore presente, DB illeggibile → `TrustUnavailable`, `ToHttpResult` → 503).
  `GateText_ContainsPayloadSummaryAndHash` (M3: due `memory_propose` con payload diversi → testi diversi; il testo contiene
  `sha256:` + l'hash della tupla con prefisso di lunghezza calcolato dal test come sopra, e **non** lo SHA-256 del solo `PayloadJson`);
  `ProofForOtherPayload_IsRejected` (prova emessa sul testo del payload X, richiesta col payload Y
  → `ProofRequired`, `performNow` mai chiamato); `PayloadWithBidiAndNul_TextStillValid` (payload con U+202E e NUL → testo escapato, accettato
  da `IssueChallenge`); `LongCyrillicResource_FitsAndStaysReadable` (resource di 500 caratteri cirillici → testo ≤ `MaxTransactionText`,
  accettato da `IssueChallenge`, cirillico leggibile, marcatore `…[+N]`); `LongAstralResource_NeverSplitsSurrogates` (resource di 500 emoji
  U+1F600 e 300 `e` + U+0301 → nessun surrogato isolato, `Normalize` non lancia, accettato da `IssueChallenge`); `CommonLongPrefix_DifferentHash` (due resource con 490 caratteri
  in comune e coda diversa → hash diversi, prova dell'uno rifiutata per l'altro); `TupleBoundary_DifferentHash` (`("a b","c")` e `("a","b c")`
  → hash diversi); `AddTrust_ResolvesOneEngineInstance` (`ServiceCollection` con `AddTrust()` e radice temporanea: `TrustEngine`,
  `ITrustEngine` e `IIdentitySuspicion` risolti → `ReferenceEquals` fra tutti e tre; `ZoneRuleSetProvider` e `ITrustSettingsSource` → stessa
  istanza; `TrustAlarms`, `IRedAlarm` e `IDuressSignal` → stessa istanza; `TrustAlarms` e `RuleChangeService` ricevono lo stesso motore; la
  risoluzione termina, quindi il grafo non ha cicli); `AddTrust_RevokeFactorThroughDI_DisablesFactor` (stesso container reale, verificatori
  finti sostituiti dopo `AddTrust()`, hosted service avviati: `RuleChangeService.RevokeFactor(A)` con prova B+C, poi una prova con A sul
  motore risolto da `ITrustEngine` → `Disabled`: revoca e lettura passano dalla stessa istanza del provider);
  `CorruptRules_AtStartup_RaisesRedAlarm_ViaHostedService` (container reale, riga più nuova delle regole alterata prima dell'avvio → dopo
  `StartAsync` degli hosted service `IRedAlarm.Current` è l'allarme rosso, motivo `RulesSignatureInvalid` nell'audit).
- [ ] **Step 4: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~PlaceResolverTests|FullyQualifiedName~ZoneAuthorizerTests|FullyQualifiedName~ControlPlaneGateTrustTests"` → FAIL.
- [ ] **Step 5: Implement** i file e le modifiche; `AddTrust()` registra come singleton tutti i tipi di questo piano con **una sola istanza del motore**:
  `services.AddSingleton<TrustEngine>()`, poi `ITrustEngine` e `IIdentitySuspicion` inoltrati con `sp => sp.GetRequiredService<TrustEngine>()`
  (mai `AddSingleton<ITrustEngine, TrustEngine>()`, che creerebbe un secondo motore: `BumpDuress` e `RevokeFactor` cambierebbero un'istanza
  mentre filtro e `ZoneAuthorizer` leggono l'altra); lo stesso schema per ogni altro tipo registrato con più interfacce, in particolare
  `ZoneRuleSetProvider` (poi `ITrustSettingsSource`) e `TrustAlarms` (poi `IRedAlarm`, `IDuressSignal`); `TotpFactorVerifier` con
  `UnavailableTotpSeedStore`, `NoScopeResolver`, `NoRuleVersionAnchor`, `TrustRulesStartup` e poi `PendingChangeTicker` come hosted service
  (in quest'ordine: il primo `Reload` precede ogni altro lavoro della fiducia). Grafo senza cicli: `TrustAlarms` → `TrustEngine` →
  `ZoneRuleSetProvider` (nessun allarme); `RuleChangeService` e `TrustRulesStartup` ricevono `IRedAlarm` e nessuno dei due è dipendenza
  del motore. I test con DI reale avviano gli hosted service prima di usare il motore.
- [ ] **Step 6: Run** lo stesso filtro, poi `powershell -NoProfile -File scripts/verify.ps1 -Stage fast -NoRestore` (i test esistenti del gate e di
  `ApiHelpers` restano verdi senza modifiche) → PASS.
- [ ] **Step 7: Commit** `Add zone authorizer, fault handling and the control plane trust check (TRUST9)`.

---

## Task 10: TRUST10 — `TrustEndpoints`, contesto HTTP, frase di allarme in chat

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Api/Endpoints/TrustEndpoints.cs`, `src/Ryzhuk.Assistant.Api/Trust/HttpTrustRequestContext.cs`
- Modify: `src/Ryzhuk.Assistant.Api/AssistantApiHost.cs` (`MapEndpoints`, `:305`; una riga), `src/Ryzhuk.Assistant.Api/Endpoints/ChatEndpoints.cs:21`
  (prima di `HandleMessageAsync`), `src/Ryzhuk.Assistant.Core/Security/Trust/TrustServiceCollectionExtensions.cs` (righe sotto `// TRUST10`)
- Modify (controllo di zona prima di eseguire): `src/Ryzhuk.Assistant.Api/Endpoints/ApprovalsEndpoints.cs:27` (`/approvals/{id}/approve`),
  `.../Endpoints/MissionsEndpoints.cs:119` (`/missions/{id}/approve`), `.../Endpoints/OpportunityExperimentsEndpoints.cs:63,84` (`.../approve`)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/TrustEndpointsTests.cs` (`[Trait("Category","Slow")]`, schema di `ProfileEndpointTests`)

**Interfaces:**
- Consumes: `ITrustEngine`, `IIdentitySuspicion`, `IZoneAuthorizer`, `GateZoneMap.ForActionKind`, `RuleChangeService`, `IPendingChangeQueue`,
  `DuressPhraseMatcher`, `IDuressSignal`, `ZoneRuleSetProvider`; `OwnerRouteKit` (`src/Ryzhuk.Assistant.Api/Endpoints/OwnerRouteKit.cs:9-136`);
  `PanelSessionStore.PeekSessionValid`.
- Produces:
```csharp
public interface IPlaceEvidenceProvider { PlaceSignal Signal { get; } bool Attests(HttpContext http); }   // sotto-piani 2-3; qui nessuno registrato → None
public sealed class HttpTrustRequestContext(IHttpContextAccessor http, PanelSessionStore panel,
    IEnumerable<IPlaceEvidenceProvider> evidence) : ITrustRequestContext;                                  // l'unica implementazione di produzione
```
`SessionKey` = `"panel:" + SHA-256 esadecimale del cookie di sessione valido`; richiesta solo bearer → `"bearer:" + 128 bit casuali` nuovi per
ogni richiesta, `IsEphemeral = true` (due client bearer non condividono mai un livello). Il token e l'id di sessione non si salvano mai in
chiaro. Il posto = `PlaceResolver.Resolve(OR dei Signal dei provider che attestano)`; `X-Ryzhuk-Origin-*` e qualunque campo `place` nel
corpo o nelle intestazioni non si leggono mai. `RequestId` = 128 bit casuali generati per richiesta e tenuti in `HttpContext.Items` sotto una chiave privata.
Le route di approvazione chiamano `IZoneAuthorizer.Authorize(GateZoneMap.ForActionKind(record.ActionKind), …)`
con il testo `TrustTransactionText.Build("approve " + record.ActionKind, id, record.PayloadJson)` (`ApprovalRecord.PayloadJson`,
`src/Ryzhuk.Assistant.Core/Storage/ApprovalStore.cs:30`) e `ctx.Proof` da `challenge_id`; senza `Allowed` (in `Enforce`) → 428 come il gate, nulla eseguito.
Le altre route `SelfAuthorized` di approvazione usano (`jobs`, Write) e un testo definito allo stesso modo, letto prima di decidere:
`/missions/{id}/approve` → `Build("approve mission", id, JSON di MissionService.ToDto(missione))`; `/opportunity-experiments/{id}/approve`
→ `Build("approve opportunity-experiment", id, JSON di ToJson(riga))`; `/opportunity-experiments/actions/{actionId}/approve` →
`Build("approve opportunity-action", actionId, JSON di ActionJson(azione))` (tipo, importo, motivo). JSON con `JsonSerializerOptions` fisse
del modulo, così la stessa riga dà sempre lo stesso hash.
`/status` e `/proofs` mostrano `Shown()` / `ProofResult.Shown`, mai `Current()`.

| Route (`/v1/assistant/trust`) | Corpo → risposta |
|---|---|
| `GET /status` | `{place, level, expires_at, factors, fresh_proof_required, enforcement, pending_count}`; `alarm` solo se `RedAlarm`, mai `Duress` |
| `POST /challenges` | `{zone, op, transaction_text}` → `{challenge_id, transaction_text, any_of, expires_at}`; testo ostile → 400 `invalid_transaction_text` |
| `POST /challenges/{id}/proofs` | `{factor:"C", payload:"123456"}` → `{outcome, level, expires_at}` (duress: stessa forma di un successo) |
| `POST /suspect` | `{reason}` → 202 (VO-18) |
| `GET /rules` | versione attiva, `Status`, celle |
| `POST /rules/changes` | `{rules, summary, challenge_id?}` → `ZoneDecision` serializzata (`allowed`/`needs_proof`/`phone_approval`/`delayed` + `pending_id`) |
| `GET /pending` · `POST /pending/{id}/cancel` | lista · `{challenge_id}` → 200 o 403 `proof_required` |
| `POST /duress-phrase` | `{phrase, challenge_id?}` → prima impostazione 204 (`rules` Tighten); sostituzione o cancellazione 202 `{pending_id}` (Loosen, avviso, attesa `Standard`); 400 se < 12 caratteri |
| `POST /factors/{id}/revoke` | `{challenge_id}` → 200 o 403 |

Chat: in `POST /chat`, se `DuressPhraseMatcher.Matches(text)` → `IDuressSignal.ReportDuress(Phrase)`, poi la chat prosegue identica (VO-21).

- [ ] **Step 1: Write the failing tests** in `TrustEndpointsTests` (host di test con radice temporanea, `RYZHUK_ASSISTANT_DATA` mai reale):
  `OriginTypeConsoleHeader_WithoutDeviceKey_IsUnknownPlace` (VO-02: `X-Ryzhuk-Origin-Type: console` e `X-Ryzhuk-Origin-Channel: telegram` →
  `GET /status` `place == "sconosciuto"`); `Suspect_Returns202_AndStatusShowsFreshProof` (VO-18); `DuressPhraseInChat_ChatAnswersNormally_StatusShowsNoAlarm`
  (VO-21: risposta 200 come senza frase, il sender silenzioso finto chiamato, `alarm` assente); `ProofRoute_WithUnavailableSeed_ReturnsUnavailable`;
  `RulesChange_Loosen_ReturnsDelayedWithPendingId` (verificatori finti A+B, posto Casa da tre `IPlaceEvidenceProvider` finti).
  Origine e sessione (HIGH-1, HIGH-5, MEDIUM-4): `ApproveRoute_WithoutProof_IsProofRequired` (`Enforce`, approvazione in coda di tipo `memory.*`,
  `POST /approvals/{id}/approve` con `X-Ryzhuk-Origin-Type: owner_command` e senza prova → 428, azione non eseguita, approvazione ancora in coda);
  `MissionApprove_WithoutProof_IsProofRequired` (stesso schema su `/missions/{id}/approve`); `SelfAuthorizedRoute_EnforceWithoutProof_Refused`
  (`[Theory]` su TUTTE le 8 route dell'elenco `SelfAuthorized` di Task 11, `Enforce`, nessuna prova → 428 o 403 `proof_required`, nulla
  eseguito: missione ed esperimento non approvati, azione ancora in attesa, regole e fattori invariati, frase duress invariata); `TwoBearerClients_DoNotShareLevel` (il client 1 prova C
  con successo, il client 2 con lo stesso token chiede `/status` → `level == 0`); `CallerEvidence_Ignored` (corpo `{"place":"casa"}` e intestazione
  `X-Ryzhuk-Place: casa` → `place == "sconosciuto"`). Duress (MEDIUM-7): `DuressProof_JsonValuesEqualGenuine` (stesso stato iniziale, una prova vera
  e una sotto duress: i JSON di `/proofs` e poi di `/status` hanno gli stessi campi e valori, `expires_at` a parità di `MutableClock`).
  `DuressPhrase_Replace_Returns202Pending`; `DuressPhraseReplace_ProofReused_NotQueuedTwice` (M2: due `POST /duress-phrase` con lo stesso
  `challenge_id` → 202 poi 428, `GET /pending` ha una sola voce `trust.duress.replace`); `ApproveRoute_ProofForOtherPayload_IsRejected` (M3:
  prova emessa per l'approvazione con un altro `PayloadJson` → 428).
  Bearer/401 (`security.md`): `AllRoutes_401WithoutAndWithWrongToken`. Hostile pass: `MalformedJson_400`, `OversizeBody_413`, `CrossOriginPost_Refused`,
  `ProofReplay_SecondSubmitRejected`, `BidiNulAndLongText_400`. `Responses_NeverContainCodeSeedOrToken`.
- [ ] **Step 2: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~TrustEndpointsTests"` → FAIL.
- [ ] **Step 3: Implement** le route con `OwnerRouteKit` (Origin/`Sec-Fetch-Site`, JSON obbligatorio, corpo ≤ 16 KiB, errori senza eco),
  `HttpTrustRequestContext`, il controllo nelle tre route di approvazione e la riga in `ChatEndpoints`.
- [ ] **Step 4: Run** lo stesso filtro e `FullyQualifiedName~ChatEndpoint|FullyQualifiedName~ApprovalsEndpoint|FullyQualifiedName~MissionsEndpoint|FullyQualifiedName~OpportunityExperiment`
  → PASS (i test esistenti restano verdi: in `Shadow` le route proseguono come oggi); poi `powershell -NoProfile -File scripts/verify.ps1 -Stage fast -NoRestore` → verde
  (il gate completo è alla fine di Task 11).
- [ ] **Step 5: Commit** `Add trust endpoints, HTTP trust context, approve-route zone checks and the chat duress phrase hook (TRUST10)`.

---

## Task 11: TRUST11 — Filtro di fiducia sul gruppo delle route owner

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

Perché: oggi molte route owner non passano da `ControlPlaneGate` e controllano solo l'intestazione `owner_command`: `DELETE /emergency-stop`
(`src/Ryzhuk.Assistant.Api/Endpoints/CapabilitiesEndpoints.cs:42-49`), `POST /resume` e `PATCH /config` (`src/Ryzhuk.Assistant.Api/AssistantApiHost.cs:330,335`),
`PUT /capabilities/research-web` (`.../Endpoints/ResearchWebSwitchEndpoints.cs:26-28`; l'interruttore si auto-approva in
`src/Ryzhuk.Assistant.Core/Research/ResearchWebSwitch.cs:70-72`), gli interruttori di percezione e microfono (`.../Endpoints/PerceptionEndpoints.cs:33`
→ `PerceptionSwitch.cs:71`; `.../Endpoints/VoiceEndpoints.cs:33` → `VoiceMicrophoneSwitch.cs:105`), `POST /research` (`.../Endpoints/ResearchEndpoints.cs:27-63`),
`POST /opportunity-experiments/{id}/run` (`.../Endpoints/OpportunityExperimentsEndpoints.cs:99`). Elencarle una per una lascerebbe fuori la
prossima: il controllo sta in un filtro di gruppo, fail-closed.

**Files:**
- Create: `src/Ryzhuk.Assistant.Api/Trust/TrustRouteMap.cs`, `src/Ryzhuk.Assistant.Api/Trust/TrustRequestText.cs`, `src/Ryzhuk.Assistant.Api/Trust/OwnerRouteTrustFilter.cs`
- Modify: `src/Ryzhuk.Assistant.Api/AssistantApiHost.cs:307-317` (un secondo `group.AddEndpointFilter` sul gruppo `/v1/assistant`, dopo
  il filtro del Content-Type)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/TrustRouteMapTests.cs`, `.../Trust/OwnerRouteTrustFilterTests.cs` (entrambi
  `[Trait("Category","Slow")]`, host di test con radice temporanea come `TrustEndpointsTests`)

**Interfaces:**
- Consumes: `IZoneAuthorizer`, `ZoneIds`, `ZoneOperation`, `TrustTransactionText`, `GateZoneMap` (Task 9); `HttpTrustRequestContext`, il
  recupero di `ctx.Proof` da `challenge_id` (Task 10); `ApiHelpers.ToHttpResult` (428/503, Task 9).
- Produces:
```csharp
public abstract record TrustRouteRule {
    public sealed record Zone(string ZoneId, ZoneOperation Op) : TrustRouteRule;   // il filtro chiama IZoneAuthorizer
    public sealed record SelfAuthorized(string Reason) : TrustRouteRule;           // la route decide da sé con IZoneAuthorizer/RuleChangeService (Task 10)
    public sealed record Exempt(string Reason) : TrustRouteRule;                   // solo l'elenco chiuso sotto
}
public static class TrustRouteMap {
    public static IReadOnlyDictionary<(string Method, string Pattern), TrustRouteRule> Routes { get; }   // pattern completo, es. "/v1/assistant/config"
    public static IReadOnlySet<(string Method, string Pattern)> OutsideGroup { get; }   // ogni metodo: GET /assistant, GET /assistant/login,
                                                                                        // POST /v1/assistant/panel/login-code, POST /v1/assistant/panel/logout
    public static IReadOnlySet<(string Method, string Pattern)> Streams { get; }   // GET /events, /graph/events, /research/{id}/events, /voice/events
    public static TrustRouteRule For(string method, string pattern);   // mai null; HEAD segue la voce GET; OPTIONS solo preflight CORS (rifiutato oggi)
}                                                                       // route non mappata, QUALUNQUE metodo → Zone(ZoneIds.Control, Write) = Strongest(place), audit trust.route.unmapped
public static class TrustRequestText {   // il testo del filtro: lega route, query e corpo
    public static string Build(string method, string pattern, RouteValueDictionary routeValues, IQueryCollection query, string? body);
}
public enum StreamBasis { Session, Proof }
public sealed record StreamGrant(string SessionKey, StreamBasis Basis, int MinLevel, DateTimeOffset Deadline, long Epoch, long DuressEpoch,
    bool Enforced);
public sealed class TrustStreamOptions { public TimeSpan CheckInterval { get; init; } = TimeSpan.FromSeconds(5);
    internal Action? CheckCompleted { get; init; } }   // registrato in DI; CheckCompleted solo per i test
public sealed class OwnerRouteTrustFilter(IZoneAuthorizer zones, ITrustEngine engine, AuditLedger audit, TimeProvider time,
                                          TrustStreamOptions streams) : IEndpointFilter;
```
**Mappa** (ogni route del gruppo, GET comprese, ha una voce esplicita; il test la impone; 88 `MapGet` oggi in 45 file):
- `Exempt`, elenco chiuso: `POST /emergency-stop` (fermare resta sempre possibile, anche col motore guasto), `POST /trust/challenges`,
  `POST /trust/challenges/{id}/proofs`, `POST /trust/suspect` (emettono o verificano prove, o abbassano soltanto); tra le GET solo
  `GET /health` (`HealthEndpoints.cs:13`) e `GET /trust/status` (serve al pannello per sapere quale prova chiedere; mostra `Shown()`, mai dati).
- `Zone(chat, Read)` (cella «Chat e stato» della spec :139, L0 ovunque, sola lettura da Sconosciuto), elenco chiuso: `GET /status` e
  `GET /config` (`AssistantApiHost.cs:319,333`, interrogati dal tray `TrayController.cs:172,189`), `GET /capabilities` e
  `GET /emergency-stop` (`CapabilitiesEndpoints.cs:14,23`), `GET /permissions` (`PermissionsEndpoints.cs:20`, sottoinsieme di `/config`).
  Nessun'altra GET va in `chat`.
- `Zone(memory, Read)`: ogni GET di `/memory/…`, `/working-memory/…` (ricerca, cronologia, snapshot: `WorkingMemoryEndpoints.cs:28,40,102,137`),
  `/graph/…`, `/snapshots/…`, `/observations/…`, `/decisions/…`, `/chat/…`.
- `Zone(jobs, Read)`: ogni altra GET, scritta per nome (tra queste `/events` `AssistantApiHost.cs:410`, `/research/…` `ResearchEndpoints.cs:73,100,155`, `/missions…` `MissionsEndpoints.cs:21,26`,
  `/opportunities…` `OpportunitiesEndpoints.cs:46,93`, `/opportunity-experiments/…`, `/approvals`, `/trust/rules`, `/trust/pending`).
  `GateZoneMap` resta com'è (Task 9): per `memory_search` usa la stessa (`memory`, Read), così una lettura dietro il gate consuma una sola prova.
- `SelfAuthorized`, elenco chiuso: `POST /approvals/{id}/approve`, `POST /missions/{id}/approve`, `POST /opportunity-experiments/{id}/approve`,
  `POST /opportunity-experiments/actions/{actionId}/approve`, `POST /trust/rules/changes`, `POST /trust/pending/{id}/cancel`,
  `POST /trust/duress-phrase`, `POST /trust/factors/{id}/revoke`.
- `Zone(control, Write)` (Strongest del posto) per ciò che allarga quello che l'assistente può fare: `DELETE /emergency-stop`, `POST /start`,
  `POST /resume`, `PATCH /config`, `PUT /capabilities/research-web`, `PUT /capabilities/voice-microphone`, `PUT /perception/capabilities/{kind}`,
  `PATCH /permissions`, `PATCH /policies/{id}`, `POST /policies/versions/…`, `PUT /executors/rules`, `PUT /autonomy/limits`,
  `PUT /missions/{id}/limits`, `PUT /budget/settings|usage-caps|model-caps`, `POST /owner-rules/{id}/activate|revoke`,
  `PUT /mcp/servers/{id}/allowlist`, `PUT /opportunities/analysis-switch`.
- `Zone(chat, Write)`: `POST /chat`. `Zone(memory, Write)`: le route non-GET di `/memory/…` e `/working-memory/…`.
- `Zone(jobs, Write)`: ogni altra route non-GET, scritta per nome (tra queste `POST /research`, `POST /research/{id}/cancel`,
  `POST /opportunity-experiments/{id}/run`, `POST /pause`, `POST /stop`). Le route che passano da `ControlPlaneGate` usano la stessa
  (zona, op) di `GateZoneMap.For(capability)`, così il gate riusa la concessione della richiesta (Task 9) e la prova si consuma una volta;
  se la mappa differisce, il gate chiede una seconda prova (fail-closed, mai un salto).

**Filtro.** Legge il pattern da `RouteEndpoint.RoutePattern.RawText` e il metodo da `HttpMethodMetadata`, mai dall'URL grezzo. Per `Zone`:
testo `TrustRequestText.Build(method, pattern, valori di route, query, corpo)` = `TrustTransactionText.Build(method + " " + pattern,
resource, corpo)` con `resource` = coppie `chiave=valore` dei valori di route (ordine ordinale di chiave, unite da `&`) + `"?"` + coppie
`chiave=valore` della query (chiavi in ordine ordinale, valori ripetuti come coppie distinte nell'ordine d'arrivo, unite da `&`; chiave solo
ASCII e piegata in minuscolo **ASCII**, perché `IQueryCollection` le unisce con `OrdinalIgnoreCase`; in `Enforce` una chiave con un carattere
oltre U+007F → 400 `trust_query_key_not_ascii` **prima** di `zones.Authorize`, senza eseguire, perché nessuna piegatura invariante coincide con
quel confronto (U+212A va a `k` in minuscolo ma `OrdinalIgnoreCase` lo tiene diverso da `k`; U+017F va a `S` con `ToUpperInvariant`, mentre il confronto ordinale di .NET non lo associa a `S`: idem); in `Shadow`
audit `trust.shadow` col motivo e `next`; valori presi da `IQueryCollection`, già decodificati una
volta, **mai decodificati di nuovo**). In **chiavi e valori**, di route e di query, `%`, `&`, `=`, `?` diventano `%25`, `%26`, `%3D`, `%3F`
prima di comporre `resource`, quindi l'escape sta dentro la tupla firmata e nessun separatore si può falsificare; `q=` presente e vuoto
resta `q=`, una chiave assente non compare. Vale per **ogni** metodo; il corpo letto con
`EnableBuffering` e riavvolto prima di `next`. Il testo del filtro lega tutto ciò che lega quello del gate (route, query, corpo): la
concessione per richiesta (Task 9) non confronta i testi, quindi se il filtro ne legasse meno il gate riuserebbe una prova approvata per
un'altra `q`. Il 428 restituisce questo testo, così il telefono mostra anche la query. `ctx.Proof` dall'intestazione `X-Ryzhuk-Trust-Challenge`
(`challenge_id`, come Task 10); poi `zones.Authorize(zone, op, ctx)`. `Decided` con `Mode == Shadow` o `Unavailable` con `Mode == Shadow` →
audit `trust.shadow` e `next`. `Enforce`: `Allowed` → `next`; `NeedsProof`, `PhoneApproval`, `Delayed` → 428 senza eseguire; `Unavailable` → 503.
`SelfAuthorized` ed `Exempt` → `next` (audit `trust.route.exempt` per `Exempt`). Un'eccezione del filtro → 503 `trust_unavailable`, mai `next`.

**Flussi.** Ogni route di `Streams` che il filtro lascia passare, in `Enforce` o in `Shadow`, resta aperta solo finché vale la concessione.
Alla connessione il filtro fissa una `StreamGrant(SessionKey, Basis, MinLevel, Deadline, Epoch, DuressEpoch, Enforced)`: `Enforced` = la decisione è
stata `Allowed` con `Mode == Enforce`; `Basis = Proof` se l'`Allowed` è venuto da `ctx.Proof` (sessione effimera, approvazione dal
telefono, `+firma`, `FreshProofRequired`, `Lockdown != None`: Task 5 punto 4), altrimenti `Session`;
`Deadline` = ora + 15 min per `Proof`, `min(session.ExpiresAt, ora + 15 min)` per `Session`; `Epoch = engine.SecurityEpoch` e
`DuressEpoch = engine.DuressEpoch`, letti **prima** di `zones.Authorize` (un sospetto, un allarme, una revoca, una versione o un duress
che arrivano tra la lettura e la decisione chiudono il flusso al primo giro, invece di lasciarlo aperto fino a `Deadline`). Durante
`next` il filtro ricontrolla con **un solo ciclo `PeriodicTimer` per flusso** (`new PeriodicTimer(CheckInterval)`,
`while (await timer.WaitForNextTickAsync(token))`: i giri non si sovrappongono mai, un giro più lungo dell'intervallo salta i tick persi invece
di avviarne un secondo in parallelo; mai `System.Threading.Timer` né `TimeProvider.CreateTimer` periodici, le cui callback si sovrappongono) ogni
`TrustStreamOptions.CheckInterval` (5 s; i test lo mettono a 50 ms e muovono `MutableClock`, il
confronto con `Deadline` usa `TimeProvider.GetUtcNow()`, mai `IHttpContextAccessor` dentro il timer) e chiude il flusso con
`HttpContext.Abort()` (annulla il `RequestAborted` che i gestori usano: `AssistantApiHost.cs:263`, `GraphEndpoints.cs:55`,
`ResearchEndpoints.cs:168`, `VoiceEndpoints.cs:111`). A ogni giro rilegge `Mode` dalle regole correnti. Con `Mode == Enforce` chiude appena:
`Enforced == false` (flusso aperto in `Shadow` o senza `Allowed`, poi passati a `Enforce`), oppure ora ≥ `Deadline`, oppure
`engine.SecurityEpoch != Epoch` (sospetto, allarme rosso, revoca di fattore, versione delle regole attivata; mai duress), oppure `engine.DuressEpoch != DuressEpoch` (duress, per **entrambe** le basi: i flussi
`Session` cadono nello stesso istante perché il livello va a 0, quindi chiudere anche i `Proof` non aggiunge segnali), oppure, solo per
`Basis = Session`, `engine.Peek(SessionKey)` è null o ha livello < `MinLevel`. Un flusso `Proof` non guarda mai il livello della sessione
(effimera = L0), ma la sua scadenza, l'epoca e l'epoca del duress valgono sempre. Con `Mode == Shadow` nessuna chiusura, solo audit `trust.shadow` col motivo
che avrebbe chiuso, **una volta per flusso e per motivo** (l'insieme dei motivi già scritti è stato privato del ciclo di quel flusso, letto e scritto solo dal ciclo; mai un campo della
`StreamGrant`, che resta un record immutabile): mai una voce a ogni
giro, perché ogni voce è un fsync sotto il lock globale (`AuditLedger.cs:55,93`) e un flusso del pannello ne scriverebbe ~720 l'ora. Ordine fisso: prima `HttpContext.Abort()`, poi audit `trust.stream.closed` col motivo dentro un `try/catch`. Il giro
intero sta in un `try/catch`: qualunque eccezione (lettura delle regole, `Peek`, audit) → `Abort()` col motivo `check_failed`, poi audit
in `try/catch`; nessuna eccezione esce mai dal ciclo. Il ciclo usa un `CancellationTokenSource` collegato a `RequestAborted`; `await next(ctx)` sta in un
`try/finally` e il `finally` annulla il CTS e attende la fine del ciclo **anche quando `next` lancia** (l'eccezione del gestore poi risale
com'è), così nessun giro corre dopo la risposta né dopo un errore del gestore. L'`OperationCanceledException` di `WaitForNextTickAsync`
dovuta a quell'annullamento è l'uscita normale e si ignora (mai `check_failed`, mai audit). Il client riapre e ripassa dal
filtro. Per i test, `TrustStreamOptions.CheckStarted` e `CheckCompleted` (internal, `Action?`) sono chiamate all'inizio e alla fine di ogni giro.

- [ ] **Step 1: Write the failing tests** in `TrustRouteMapTests`: `EveryRoute_IsMapped` (host di test, `EndpointDataSource.Endpoints`:
  ogni `RouteEndpoint` del gruppo `/v1/assistant`, di qualunque metodo GET compreso, ha una voce in `TrustRouteMap.Routes`; il
  messaggio elenca le route mancanti); `ExemptGets_AreExactlyHealthAndTrustStatus`; `ChatReadGets_AreExactlyTheStatusList`
  (`GET /status`, `/config`, `/capabilities`, `/emergency-stop`, `/permissions`, niente altro); `StreamRoutes_AreExactlyTheEventsGets` (ogni GET del gruppo
  che finisce in `/events` sta in `Streams` e viceversa); `UnmappedGet_GetsStrongest` (GET di prova aggiunta al gruppo solo nel test,
  `Enforce`, **Casa con sessione L2 [A]** → 428 con `any_of ["A+B"]`: una regola indulgente `jobs` Read darebbe 200);
  `OutsideGroup_EveryMethod_OnlyPanelPagesLoginAndLogout` (ogni endpoint fuori dal gruppo, **di qualunque metodo GET compreso**, sta in `OutsideGroup`);
  `ExemptRoutes_AreExactlyTheClosedList`; `SelfAuthorizedRoutes_AreExactlyTheClosedList`; `MapHasNoStaleEntries` (ogni voce corrisponde
  a un endpoint reale); `UnmappedNonGet_GetsStrongest` (route di prova aggiunta al gruppo solo nel test, `Enforce`, Casa con sessione A →
  428 con `any_of ["A+B"]`).
- [ ] **Step 2: Write the failing tests** in `OwnerRouteTrustFilterTests` (`Enforce` con firmatario `UserPresence` e ancora finti, posto da
  `IPlaceEvidenceProvider` finti, `X-Ryzhuk-Origin-Type: owner_command` sempre presente): `OwnerRoute_EnforceWithoutProof_Is428AndNotExecuted`
  (`[Theory]`: `DELETE /emergency-stop` → lo stop resta attivo; `POST /resume`; `PATCH /config` → config invariata; `PUT /capabilities/research-web`
  → nessuna approvazione `research.web` creata; `PUT /perception/capabilities/{kind}`; `PUT /capabilities/voice-microphone`; `POST /research` →
  nessuna ricerca accodata; `POST /opportunity-experiments/{id}/run` → nessun passo eseguito); `Read_EnforceWithoutProof_Is428`
  (`[Theory]`, Sconosciuto, sessione bearer: `GET /working-memory/search`, la cronologia e lo snapshot di working-memory, `GET /memory`,
  `GET /research/{id}`, `GET /missions`, `GET /opportunities`, `GET /opportunity-experiments/{id}` → 428, corpo senza dati della zona, audit
  `trust.zone.denied`); `Reads_AtHomeWithLevel2_Are200` (stesse route, Casa con L2 → 200 come oggi: il pannello non si rompe);
  `BearerOnlyTrayPolls_Enforce_Are200` (solo bearer, quindi L0 effimero, `Enforce`, Casa e Sconosciuto: `GET /status`, `/config`,
  `/capabilities`, `/emergency-stop`, `/permissions` → 200; `GET /events` → 428, effetto noto, vedi «Decisioni»);
  `ReadProofForOtherQuery_IsRejected` (`[Theory]` su `GET /memory` e `GET /working-memory/search`: prova approvata per `?q=a`, inviata con
  `?q=b` → 428 e nessun dato; con `?q=a` → 200 una volta sola); `QueryOrder_DoesNotChangeText` (`?a=1&b=2` e `?b=2&a=1` → stesso testo);
  `QueryCanonical_Variants` (`[Theory]` su `TrustRequestText.Build`: `?q=a+b` e `?q=a%20b` → stesso testo e hash; `?q=` contro nessuna
  `q` → diversi; `?a=1&a=2` contro `?a=1,2` → diversi; `?q=%2541` contro `?q=A` → diversi, il primo resta `%2541` nella parte visibile;
  `?Q=a` e `?q=a` → stesso testo; un valore con `&` o `=` non si fonde con la coppia seguente; `?limit%3D5%26q=foo` (una sola chiave
  `limit=5&q`) contro `?limit=5&q=foo` → hash diversi; due valori di route (`NodesEndpoints.cs:135`, `GoalsEndpoints.cs:109`) `{a="x&b=y"}`
  contro `{a="x", b="y"}` → hash diversi);
  `NonAsciiQueryKey_Enforce_Is400` (`[Theory]`: prova approvata per `?kind=fact` su working-memory (`WorkingMemoryEndpoints.cs:35`), poi la
  stessa sfida con `?%E2%84%AAind=fact` (U+212A) → 400 `trust_query_key_not_ascii`, gestore non chiamato, nessun dato; riga con una chiave con
  U+017F (`%C5%BF`) → 400; in `Shadow` → come oggi più audit `trust.shadow`);
  `StreamEpoch_ReadBeforeAuthorize` (`IZoneAuthorizer` avvolto nel test da un decoratore che chiama `IIdentitySuspicion.Suspect` prima di
  delegare, decisione `Allowed` → flusso chiuso al primo giro col motivo dell'epoca, mai aperto fino a `Deadline`);
  `EventStream_ClosesOnGrantChange` (`MutableClock`, `TrustStreamOptions.CheckInterval = 50 ms`, `Enforce`; righe di `[Theory]`: sessione
  pannello L2 a Casa apre `GET /events`, l'orologio supera `expires_at` → chiuso; `POST /trust/suspect` → chiuso; allarme rosso → chiuso;
  revoca di un fattore → chiuso; versione delle regole attivata → chiuso; sessione scesa a L1 (`Peek` con livello 1) → chiuso; sessione
  revocata (`Peek` null) → chiuso; duress su flusso `Session` → chiuso (il livello scende a 0, stesso effetto visibile del 428 di ogni
  lettura sotto duress) e `SecurityEpoch` invariata; duress su flusso `Proof` → chiuso (motivo `duress`, `DuressEpoch` cambiata) e `SecurityEpoch` invariata; flusso aperto **dopo** il duress
  → aperto (la sua `DuressEpoch` è già quella nuova); flusso aperto con prova da
  sessione bearer → **aperto** dopo 5 s e dopo 14 min, chiuso a 15 min, chiuso subito al cambio di `SecurityEpoch`; flusso aperto in
  `Shadow` con solo bearer (L0), poi `ShadowToEnforce` → chiuso con motivo `not_enforced`; in `Shadow` senza cambio di modo nessuno chiuso; in `Shadow` col solo bearer per 10 giri contati con `CheckCompleted` → una sola voce
  `trust.shadow` per motivo, non dieci; giro più lento dell'intervallo (`CheckInterval = 50 ms`, `ITrustEngine` avvolto nel test da un decoratore il
  cui `Peek` blocca 200 ms a **ogni** giro, flusso `Session` a Casa con L2 in `Shadow`, 10 giri) → mai due giri insieme (contatore in volo
  incrementato da `CheckStarted` e decrementato da `CheckCompleted`, massimo osservato == 1; non si contano le scritture di audit, che
  dopo la prima voce non avvengono più), flusso ancora aperto, nessun `check_failed`; gestore che lancia prima di iniziare la risposta
  (flusso aperto, poi `next` lancia `InvalidOperationException`) → l'eccezione risale dal filtro, e dopo 5 intervalli di `MutableClock`
  `CheckCompleted` non è più cresciuto (nessun giro dopo l'uscita del filtro);
  file di audit sostituito da una cartella (`TestDirectories.ReplaceFileWithDirectory`) poi sospetto → flusso chiuso e `GET /health` ancora
  200; ogni chiusura → `RequestAborted` annullato e audit `trust.stream.closed` col motivo quando l'audit è scrivibile. Le righe «aperto»
  aspettano dopo ogni `Advance` almeno 2 giri completati, contati con `TrustStreamOptions.CheckCompleted`, prima di controllare: senza
  giri il test fallisce, non passa a vuoto);
  `EmergencyStopPost_WorksWithoutProofAndWithEngineDown`
  (DB illeggibile, `Enforce` → `POST /emergency-stop` 200 e stop attivo); `Shadow_OwnerRoutesBehaveAsToday` (stesse route in `Shadow` → come
  oggi, audit `trust.shadow`); `ProofForOtherBody_IsRejected` (prova emessa per `PATCH /config` col corpo X, inviata col corpo Y → 428);
  `GatedRoute_OneProof_ConsumedOnce` (`POST /memory/propose` in `Enforce` con una prova valida → eseguito una volta, audit `trust.zone.reused`);
  `TrustUnavailable_Enforce_Is503`; `FilterException_Is503NotExecuted`; `RoutePatternFromEndpoint_NotFromRawUrl` (`/v1/assistant//config`,
  maiuscole e `%2F` → stessa regola o 404, mai `Exempt`).
- [ ] **Step 3: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~TrustRouteMapTests|FullyQualifiedName~OwnerRouteTrustFilterTests"` → FAIL.
- [ ] **Step 4: Implement** `TrustRouteMap` (una riga per route, raggruppate per file di endpoint), `OwnerRouteTrustFilter` e la riga in `AssistantApiHost`.
- [ ] **Step 5: Run** lo stesso filtro, poi `powershell -NoProfile -File scripts/verify.ps1 -Stage fast -NoRestore` (i test esistenti restano verdi: in
  `Shadow` il filtro prosegue) e i test Slow toccati con `-Filter`; infine il gate completo `powershell -NoProfile -File scripts/verify.ps1` → verde.
- [ ] **Step 6: Commit** `Add the owner route trust filter and route-to-zone map (TRUST11)`.

---

## Dopo l'ultimo task

- Gate completo verde su Windows (`powershell -NoProfile -File scripts/verify.ps1`, ultimo passo di Task 11), riga di riepilogo citata nel rapporto.
- `Trust:Mode` resta `Shadow` (genesi) finché i sotto-piani 2-4 non hanno dato B, A, TPM e caveau; il passaggio a `Enforce` lo decide
  l'owner ed è rifiutato finché non è registrato un `IRuleSetSigner` con `Assurance == UserPresence` (Task 8).
- Interfacce esportate (i sotto-piani 2-5 si scrivono contro queste; nessun chiamante passa posto, sessione o livello):
  - **2 (B, Windows Hello/TPM):** `IFactorVerifier` per `B` sul digest `TrustCanonical.ChallengeDigest`; tre `IPlaceEvidenceProvider` con `Signal`
    `ConsoleSession`, `PcDeviceKeyVerified`, `HomeNetworkMatched`; `ITrustComponentProbe` `Tpm`; un `IRuleSetSigner` con
    `Assurance = UserPresence` e un `IRuleVersionAnchor` sul contatore monotono del TPM (insieme, precondizione di `Enforce`, Task 8).
  - **3 (A, telefono):** `IFactorVerifier` per `A` sullo stesso digest; `IPlaceEvidenceProvider` per `PhoneSignatureVerified`, `PhoneIntegrityOk`
    e `NewDeviceOrNetwork`.
  - **4 (caveau):** `ITotpSeedStore`, `ITrustComponentProbe` `Vault`, `ISilentAlarmSender` col contatto P1, `IScopeResolver` per abbinamenti e
    mandati (Task 9); `accounts`/`cards` sono sempre `Enforce`.
  - **5 (iniettore):** `IZoneAuthorizer.Authorize(ZoneIds.Accounts, ZoneOperation.Use, ctx)` con `ctx.BindingId` (risolto dal motore con `IScopeResolver`, mai un booleano) e
    `IRedAlarm.Raise(InjectorBypassed)`; tratta `Unavailable` come rifiuto qualunque sia `Mode`.
  - Tutti: `ProofChallenge`, `TrustSnapshot`, `OperationProof` sono classi `sealed` con costruttori `internal` e proprietà solo `get`; `IFactorVerifier.VerifyAsync` riceve la sfida
    emessa dal motore e il motore applica «un fattore una volta per sfida».

## Self-review

1. **Copertura della spec.** VO-01 → T1, T3; VO-02 → T9, T10; VO-03 → T1, T5 (`Parse`); VO-06 → T4; VO-07 → T3; VO-08 → T8; VO-09 → T5;
   VO-10 → T9, T11 (route owner fuori dal gate); VO-18 → T3, T10; VO-19 → T6, T8; VO-20 → T6, T8; VO-21 → T7, T10; VO-22 → T8; VO-23 → T5, T9; VO-24 → T7. La tabella di §7.2
   è in T5, cella per cella. §10 è in T6, §11 in T7 e T8 (revoca). §6.2 fase 1 (dispositivo o rete nuovi) è in T3 e T9. VO-04, 05, 11-17 e
   25-30 sono dei sotto-piani 2-5 o della fase 2; qui ci sono solo il digest (VO-04) e la regola «B fuori casa non alza» (VO-05, T1).
2. **Passi.** Ogni passo di test nomina test e valori; ogni passo di codice nomina file e firme; non ci sono corpi tranne la tabella e gli algoritmi che le firme non determinano.
3. **Tipi.** `FactorSet`, `TrustSnapshot`, `OperationProof`, `ZoneDecision`, `PendingRequest`, `ChangeKind`, `DelayRule`, `IScopeResolver`, `IRuleVersionAnchor`,
   `TrustTransactionText` e `TrustRouteMap` hanno lo stesso nome in tutti i task;
   `ITrustSettingsSource` nasce in T3 e lo implementa T8; `ITrustRequestContext` nasce in T3 e lo implementa T10.
4. **Review Focus.** Ognuna delle dieci righe ha il suo test nel task che possiede il codice (T3, T4, T5, T7, T8, T9, T10, T11).
5. **Proporzione.** Dopo la revisione il piano è circa il doppio della spec. Contiene firme, tabelle, regole e nomi di test, non corpi.

## Decisioni prese dove la spec lascia spazio

- **Firma delle regole.** «Firmata con la chiave L3» si legge così: una versione si firma (Ed25519, chiave protetta da DPAPI) solo dopo la
  prova richiesta dalla riga «Regole e sicurezza», e `ProofRef` la collega a quella prova. La chiave software (Ed25519/DPAPI) basta solo in
  `Shadow`; il TPM con presenza dell'utente arriva col sotto-piano 2 ed è la precondizione di `Enforce`. Al caricamento, una versione firmata
  in software che è `Enforce` o più debole del `Default` è rifiutata, e dopo un'«ancora alta» (marcatore, versione `UserPresence` o ancora)
  qualunque versione software è manomissione (Task 8, «Anti-rollback»).
- **Modalità `Shadow`.** Sta dentro le regole firmate ed è il valore di genesi. Vale solo sul percorso `ControlPlaneGate`: `accounts`, `cards` e
  `rules` decidono sempre in `Enforce`. Senza A, B e caveau, in `Enforce` resterebbe aperta solo la chat (VO-10). Tornare a `Shadow` è un allentamento.
- **Bootstrap dei fattori.** In `Shadow` attivare un fattore non ha attesa, sempre con audit e avviso, ma richiede la prova del fattore stesso
  su una sfida di attivazione; in `Enforce` vale §10.
- **«Stringere» da Casa** chiede almeno L2 (A o B) come la riga «Regole e sicurezza» di §12; «subito» di §7.2 riguarda l'attesa, non la prova.
- **VO-19 «da casa con L2 l'attesa è 24 h»** si prova su `DelayPolicy`; con le regole di partenza un allentamento da Casa chiede comunque A+B.
- **Guasti.** `ZoneDecision` non ha un caso «chiuso»; un guasto è `ZoneAuthorization.Unavailable(Component, Mode)`, separato dalla decisione di
  regola; la chat in guasto usa le celle di partenza a L0, mai un permesso incondizionato.
- **Seme di C.** Sta nel caveau (§4); fino al sotto-piano 4, in produzione C risponde `Unavailable`.
- **Avvisi Telegram.** Il prodotto non ha un client Telegram: gli avvisi vanno in audit e sull'evento `rz.assistant.trust.alert`. Il ponte verso il bot
  (`scripts/rz`) è un task a parte. Il duress non produce eventi visibili.
- **Gate.** `config_change` (ritenzione, snapshot) va in `jobs`, non in `rules`: la zona `rules` riguarda solo le regole di fiducia.
- **Lettura della cronologia della chat** (2026-11-01, terza revisione). La cella «Chat e stato» (spec :139) copre lo stato e l'invio dei
  messaggi (`POST /chat`, le cui risposte passano comunque dal filtro della memoria). Le GET di `/chat/…` restituiscono conversazioni passate,
  cioè contenuto della memoria: vanno in (`memory`, Read). Più stretto della lettura letterale, mai più largo.
- **Tray in `Enforce`** (2026-11-01, terza revisione). Il tray parla solo col bearer, quindi ha sempre L0 effimero: lo stato (`chat` Read)
  risponde 200 e il tray non diventa «Unreachable», mentre `GET /events` (`jobs` Read, porta approvazioni e missioni) risponde 428 e il tray
  ritenta col suo backoff (`TrayEventStream.cs:34`). Gli avvisi del tray tornano con la sessione di dispositivo dei sotto-piani 2-3; finché
  manca, `Trust:Mode` resta `Shadow` (voce «`Trust:Mode` resta `Shadow` (genesi)» qui sotto).

## Risposte alla revisione 2026-11-01

Revisione di sicurezza VERDICT: CHANGES. Tutti i punti accolti, nessuna confutazione.

- **HIGH-1** (origine dichiarata salta il controllo) — FIXED: Vincoli globali; T9 «Gate» su ogni `GateRequest`; T10 route di approvazione;
  test `SelfInitiativeHeader_StillZoneChecked` (T9), `ApproveRoute_WithoutProof_IsProofRequired` e `MissionApprove_WithoutProof_IsProofRequired` (T10).
- **HIGH-2** (classificazione superficiale) — FIXED: T5 ordine `RequirementOrder` ricorsivo su `OutsideScope`; T8 diff sull'unione delle chiavi;
  test `RemovingFreeInsideMandate_IsLoosening`, `AddedWeakCell_IsLoosening` (T8), `IsAtLeastAsStrong_RemovingExemptionScope` (T5).
- **HIGH-3** (lockdown toglie l'attesa) — FIXED: T5 passo 2 `RequirementOrder.Max` tiene attesa, firma e avviso; test
  `RedAlarm_LoosenFromOutside_StillDelayed24h`, `Duress_CreateMandate_StillDelayed` (T5).
- **HIGH-4** (`Enforce` con firma solo software) — FIXED: T8 `SignerAssurance`, precondizione `UserPresence`; test
  `ShadowToEnforce_WithSoftwareSigner_IsRefused`, `SoftwareSignedWeakerThanDefault_IsRejectedOnLoad`, `SoftwareSignedEnforceVersion_IsRejectedOnLoad`.
- **HIGH-5** (posto e prove dal chiamante) — FIXED: `ITrustRequestContext` (T3, T10), costruttori `internal`, `TryConsumeOperationProof` su tutti
  i campi, `Authorize` interno con NetArchTest; test `ForgedOperationProof_NotConsumed`, `TrustRecords_HaveNoPublicConstructor` (T3),
  `AuthorizeHasNoCallerOutsideTrust` (T5), `CallerEvidence_Ignored` (T9 riflessione, T10 HTTP).
- **HIGH-6** (regole aperte senza prova) — FIXED: T5 `rules` Tighten da Casa P(L2,[A],[B]); T8 apribilità e durate ≥ `ChallengeLifetime`;
  T7 sostituire o cancellare la frase è un Loosen; test `RulesTightenAtHome_SessionL0_NeedsAOrB`, `TightenAtHome_BearerOnly_NeedsProof`,
  `TightenThatClosesCell_IsRefused`, `DurationBelowChallengeLifetime_IsRefused`, `ReplacePhrase_IsDelayedAndAlerts`.
- **MEDIUM-1** (DB vuoto riapre la genesi) — FIXED: T8 caricamento con marcatore e audit; test `EmptyDatabase_WithEnforcedMarker_StaysEnforced`,
  `Genesis_WithPriorRulesAudit_IsTamper`, `Genesis_WritesAuditAndAlert`.
- **MEDIUM-2** (guasto apre la chat, `Unavailable` senza modalità) — FIXED: T9 «Guasti»; test `EngineFault_ChatWriteFromUnknown_NeedsPhone`,
  `ProductionDefaults_GateStillExecutes`, `CorruptDb_WithMarker_Is503`.
- **MEDIUM-3** (contatore TOTP dopo il blocco) — FIXED: T4; test `AfterLockoutExpires_FiveMoreErrors_LockAgain`.
- **MEDIUM-4** (sessione bearer condivisa) — FIXED: T3 sessioni effimere, T10 `"bearer:"` casuale; test `EphemeralSession_LevelNotKept`, `TwoBearerClients_DoNotShareLevel`.
- **MEDIUM-5** (fattori ripetuti, prove multiple, fattori disattivati, bootstrap) — FIXED: T1 A+B+C e monotonia; T3 regole della sfida; T8 bootstrap;
  test `LevelFor_IsMonotonicInFactors`, `SameFactorTwiceOnOneChallenge_SecondRejected`, `ConsumedChallenge_AcceptsNoMoreProofs`,
  `DisabledFactor_VerifierNotCalled`, `EnableFactor_WithoutProofOfThatFactor_IsRefused`.
- **MEDIUM-6** (`Shadow` sul caveau) — FIXED: T9 «Modalità»; test `Shadow_AccountsReveal_NeedsProof`.
- **MEDIUM-7** (duress riconoscibile) — FIXED: T7 `Shown()`, T10 `/status` e `/proofs`; test `DuressProof_ShownEqualsGenuineRun` (T7),
  `DuressProof_JsonValuesEqualGenuine` (T10).

### Seconda revisione 2026-11-01

Seconda revisione di sicurezza su `a3ae2190`, VERDICT: CHANGES. Tutti i punti accolti, nessuna confutazione; stato del piano: proposed.

- **HIGH-1** (route owner fuori dal gate, elenco route per route) — FIXED: Vincoli globali :55; nuovo Task 11 :964 (`TrustRouteMap`,
  `OwnerRouteTrustFilter` sul gruppo, non-GET non mappata → `Zone(control, Write)`, esente solo l'elenco chiuso con `POST /emergency-stop`);
  test `EveryNonGetRoute_IsMapped` :1024, `OwnerRoute_EnforceWithoutProof_Is428AndNotExecuted` ed `EmergencyStopPost_WorksWithoutProofAndWithEngineDown` :1030.
- **MEDIUM-6** (`Shadow` aggira il caveau col TPM in guasto) — FIXED: T9 «Guasti» :823 (`Unavailable.Mode` = `Enforce` sempre per `accounts`,
  `cards`, `rules`); test `ShadowDefaults_PasswordRevealWithTpmMissing_IsUnavailableEnforce` :863.
- **H1** (rollback e downgrade delle regole) — FIXED: T2 `SignedRuleSet.PrevBodySha256` e catena contigua :223, :242; T8 firma
  `ryzhuk-rules-v2` con seq e hash precedente :686, «Anti-rollback» con ancora alta, `IRuleVersionAnchor` e audit :695, caricamento e genesi
  firmata dal firmatario più alto :707; test `SoftwareSignedShadowAfterEnforce_IsTamper`, `NewestVersionDeleted_WithAnchor_IsTamper`,
  `TrustDirAndAuditDeleted_WithAnchor_IsTamperNotGenesis`, `Genesis_WithUserPresenceSigner_IsSignedUserPresenceAndAnchored` :742-749.
- **M1** (booleani di ambito dal chiamante) — FIXED: T5 `AuthorizationContext` con `BindingId`/`MandateId` :435 e `insideResolvedScope` interno
  :450; T9 `IScopeResolver` :797 e «Ambito» :830; test `UnknownBindingId_NeedsProof` :866, `AuthorizationContext_HasNoBooleanScope` (T5).
- **M2** (prova riusata su `Delayed`, `with` sui record) — FIXED: T1 :163 e T3 :277-280 classi `sealed` con proprietà solo `get`; T8 «Applicazione»
  :725 e T9 «Effetti» :834 consumano prima di `Allowed` e `Delayed`; test `DelayedProofReplay_NotEnqueuedTwice` :865,
  `LoosenProofReused_NotQueuedTwice` :758, `TrustRecords_HaveNoPublicConstructorOrSetter` :342.
- **M3** (testo del gate senza payload) — FIXED: T9 `TrustTransactionText.Build` con sommario e `sha256:` di `PayloadJson` :844; T10 :919;
  test `ProofForOtherPayload_IsRejected` :879, `ApproveRoute_ProofForOtherPayload_IsRejected` :949.
- **LOW** (ordine delle attese per posizione nell'enum) — FIXED: T5 ordine sulle durate effettive di `DelayPolicy` :500; T6 :535; test
  `IsAtLeastAsStrong_ComparesEffectiveDelay` :513, `DelayOrder_UsesEffectiveDuration_NotEnumPosition` :567.

### Terza revisione 2026-11-01

Ri-revisione mirata su `d51a7d9e`, VERDICT: CHANGES. Punti accolti, nessuna confutazione; stato del piano: proposed.

- **HIGH nuovo** (le GET saltano il filtro mentre la tabella chiede L2 per `memory`/`jobs` Read) — FIXED: Vincoli globali e punto 10 della
  Review Focus; Task 11 `For` mai null e route non mappata di qualunque metodo → Strongest; mappa estesa a ogni GET (`memory` Read, `jobs` Read),
  esenti tra le GET solo `GET /health` e `GET /trust/status`; test `EveryRoute_IsMapped`, `ExemptGets_AreExactlyHealthAndTrustStatus`,
  `UnmappedGet_GetsStrongest`, `Read_EnforceWithoutProof_Is428`, `Reads_AtHomeWithLevel2_Are200`.
- **MEDIUM nuovo** (`SelfAuthorized` senza test negativo per route; testo indefinito per missioni ed esperimenti) — FIXED: Task 10 testo
  `Build` per missione, esperimento e azione; test `SelfAuthorizedRoute_EnforceWithoutProof_Refused` su tutte le 8 route.
- **Non verificato dal revisore** (tetto del corpo quando il filtro lo legge prima del gestore; limiti di frequenza su `POST /trust/challenges`
  e `/proofs`): resta al revisore del codice di Task 10-11.

### Quarta revisione 2026-11-01

Ri-revisione mirata su `09e5775c`, VERDICT: CHANGES (3 MEDIUM, 3 LOW). Punti accolti, nessuna confutazione; stato del piano: proposed.

- **MEDIUM-1** (il testo del filtro non lega la query: il gate riusa la concessione e una prova approvata vale per un'altra `q`) — FIXED:
  Task 11 `TrustRequestText.Build` con query canonica per ogni metodo, regola «il filtro lega tutto ciò che lega il gate»; test
  `ReadProofForOtherQuery_IsRejected`, `QueryOrder_DoesNotChangeText`.
- **MEDIUM-2** (i flussi `…/events` autorizzati una volta sola alla connessione sopravvivono alla concessione) — FIXED: `TrustRouteMap.Streams`
  (elenco chiuso), paragrafo «Flussi» (scadenza, controllo ogni 5 s, `HttpContext.Abort()`); test `EventStream_ClosesOnExpiryAndSuspect`,
  `StreamRoutes_AreExactlyTheEventsGets`.
- **MEDIUM-3** (le GET di stato finite in `jobs` Read contro la cella «Chat e stato» L0; il tray sempre «Unreachable» in `Enforce`) — FIXED:
  elenco chiuso (`chat`, Read) con `/status`, `/config`, `/capabilities`, `/emergency-stop`; test `ChatReadGets_AreExactlyTheStatusList`,
  `BearerOnlyTrayPolls_Enforce_Are200`; decisioni «Lettura della cronologia della chat» e «Tray in `Enforce`».
- **LOW-4** (`GET /research` non esiste) — FIXED: `GET /research/{id}`. **LOW-5** (`UnmappedGet_GetsStrongest` passerebbe con una regola
  indulgente) — FIXED: Casa con L2 [A], atteso `any_of ["A+B"]`. **LOW-6** (GET fuori dal gruppo non testate) — FIXED:
  `OutsideGroup_EveryMethod_OnlyPanelPagesLoginAndLogout`, `OutsideGroup` con `GET /assistant` e `GET /assistant/login`.

### Quinta revisione 2026-11-01

Ri-revisione mirata su `676becd1`, VERDICT: CHANGES (2 MEDIUM, 2 LOW). Punti accolti, nessuna confutazione; stato del piano: proposed.

- **MEDIUM-A** (la query sta solo nella parte visibile del testo, che si può troncare: due query lunghe con lo stesso inizio danno lo stesso
  testo) — FIXED: Task 9 `TrustTransactionText`, hash SHA-256 della tupla (action, resource, payload) con prefisso di lunghezza, parte
  visibile in NFC con Cc/Cf come `\uXXXX`, taglio prima del sommario poi di resource con `…[+N]`; test `LongCyrillicResource_FitsAndStaysReadable`,
  `CommonLongPrefix_DifferentHash`, `TupleBoundary_DifferentHash`.
- **MEDIUM-B** (un flusso aperto con una prova si chiude dopo 5 s perché la sessione effimera è L0; `Current()` dentro un timer dipende
  dall'`AsyncLocal` della richiesta) — FIXED: `StreamGrant` fissata alla connessione, `ITrustEngine.Peek(sessionKey)` e `SecurityEpoch`
  (Task 3, incrementata da sospetto, blocco, allarme rosso, revoca; mai da duress, Task 7), base `Proof` controlla solo scadenza ed epoca,
  base `Session` anche il livello; `TrustStreamOptions.CheckInterval` iniettabile; test `EventStream_ClosesOnGrantChange` (sostituisce
  `EventStream_ClosesOnExpiryAndSuspect`, con righe per blocco, calo di livello e revoca), `Peek_ByKey_NullWhenUnknownOrExpired`,
  `Suspect_IncrementsSecurityEpoch`, `RedAlarmAndLockdown_IncrementSecurityEpoch`, `Duress_DoesNotChangeSecurityEpoch`.
- **LOW-C** (la query poteva essere decodificata due volte) — FIXED: paragrafo «Filtro», valori di `IQueryCollection` mai ridecodificati,
  escape solo di `& = ? %`, chiavi in minuscolo invariante; test `QueryCanonical_Variants`. **LOW-D** (`GET /permissions` sarebbe finita in
  `jobs` Read pur essendo un sottoinsieme di `/config`) — FIXED: elenco (`chat`, Read) e `BearerOnlyTrayPolls_Enforce_Are200`.
- Correzione del coordinatore: il piano citava `FakeTimeProvider`, che nel repo non esiste; ora `MutableClock` (Task 1) ovunque.

### Sesta revisione 2026-11-01

Ri-revisione mirata su `64f27b3b`, VERDICT: CHANGES (2 MEDIUM, 6 LOW). Punti accolti, nessuna confutazione; stato del piano: proposed.

- **MEDIUM-E** (`GateText_ContainsPayloadSummaryAndHash` chiedeva ancora lo SHA-256 del solo `PayloadJson`, in contrasto con l'hash della
  tupla) — FIXED: Task 9, l'asserzione usa l'hash della tupla e codifica fissata (len32 little-endian dei byte UTF-8).
- **MEDIUM-F** (un flusso aperto in `Shadow` col solo bearer restava aperto per sempre dopo `Shadow → Enforce`) — FIXED: ogni flusso
  lasciato passare ha una `StreamGrant` con `Enforced`; ogni giro rilegge `Mode` e in `Enforce` chiude i flussi non `Enforced`;
  `SecurityEpoch` +1 a ogni versione attivata (Task 8); righe `ShadowToEnforce` → chiuso e `ActivatedVersion_IncrementsSecurityEpoch`.
- **LOW-G** (la revoca di fattore non poteva alzare l'epoca) — FIXED: `ITrustEpoch` interna, implementata da `TrustEngine`, usata da
  `RedAlarm` e `RuleChangeService`; l'interfaccia pubblica resta quella del test di riflessione; `RevokeFactor_IncrementsSecurityEpoch`.
- **LOW-H** (escape solo dei valori: chiavi e valori di route falsificabili) — FIXED: `resource` fatto di coppie `chiave=valore` escapate
  per route e query, escape dentro la tupla firmata; righe `?limit%3D5%26q=foo` e due valori di route.
- **LOW-I** (il taglio `…[+N]` poteva spezzare una coppia surrogata e far lanciare NFC) — FIXED: NFC prima, taglio su confini di elemento
  di testo; `LongAstralResource_NeverSplitsSurrogates`.
- **LOW-J** (eccezione nella callback del timer: flusso aperto o host caduto) — FIXED: prima `Abort()`, poi audit in `try/catch`, giro
  intero in `try/catch` con motivo `check_failed`; riga con il file di audit sostituito da una cartella.
- **LOW-K** («blocco» non definito, in conflitto con «mai sotto duress») — FIXED: inneschi dell'epoca = sospetto, `LockdownKind.RedAlarm`,
  revoca di fattore, versione attivata; mai `Duress`; righe duress (flusso `Session` chiuso, flusso `Proof` aperto fino a `Deadline`);
  test di Task 7 rinominato `RedAlarm_IncrementsSecurityEpoch`.
- **LOW-L** (le righe «aperto» potevano passare a vuoto) — FIXED: `TrustStreamOptions.CheckCompleted`, almeno 2 giri dopo ogni `Advance`;
  `MutableClock` thread-safe (Task 1).

### Settima revisione 2026-11-01

Ri-revisione mirata su `2f354cf8`, VERDICT: CHANGES (5 LOW, nessuno bloccante). Chiusi E..L; A-D non regrediti. Punti accolti, nessuna
confutazione; stato del piano: proposed.

- **LOW-G2** (`RuleChangeService` con un parametro `ITrustEpoch` internal nel costruttore pubblico: CS0051 e DI non lo usa; un `Bump`
  implicito sarebbe pubblico su `TrustEngine`, risolvibile da Api) — FIXED: Task 3 implementazione esplicita e test di riflessione esteso al
  tipo concreto e ai costruttori; Task 8 il costruttore prende `TrustEngine` e fa il cast dentro Core, come `TrustAlarms`.
- **LOW-H2** (chiavi della query piegate con `ToLowerInvariant` mentre `IQueryCollection` usa `OrdinalIgnoreCase`: con U+212A due query
  diverse davano lo stesso testo e hash) — FIXED: Task 11 «Filtro», chiavi solo ASCII (400 `trust_query_key_not_ascii` in `Enforce` prima di
  `Authorize`), piegatura ASCII; test `NonAsciiQueryKey_Enforce_Is400` con U+212A e U+017F.
- **LOW-M** (in `Shadow` un audit a ogni giro di 5 s, ~720 voci l'ora con fsync per flusso) — FIXED: Task 11 «Flussi», una voce per flusso
  e per motivo; riga di `EventStream_ClosesOnGrantChange` con 10 giri → una voce.
- **LOW-O** (sotto duress i flussi `Proof` restavano aperti fino a 15 min) — FIXED: `ITrustEngine.DuressEpoch` separata da `SecurityEpoch`
  (Task 3), incrementata da `ITrustEpoch.BumpDuress` (Task 7, `Duress_IncrementsDuressEpochOnly`), in `StreamGrant` (Task 11): chiude
  entrambe le basi; la riga duress su `Proof` ora attende «chiuso».
- **LOW-N** (non era detto quando si legge l'epoca) — FIXED: `Epoch` e `DuressEpoch` letti prima di `zones.Authorize`; test
  `StreamEpoch_ReadBeforeAuthorize`.

### Ottava revisione 2026-11-01

Revisore di sicurezza indipendente sul delta `2f354cf8..36ee52f2`: CHANGES, 2 LOW, nessuno bloccante. G2, H2, O, M e N chiusi.

- **LOW-1** (introdotto dal fix M: giri del flusso con timer periodico, che si sovrappongono se un giro dura più dell'intervallo; due giri
  scrivevano `trust.shadow` due volte, un `HashSet` scritto in parallelo poteva lanciare e il `catch` chiudeva un flusso `Shadow`; l'insieme
  dei motivi era detto campo di `StreamGrant`) — FIXED: Task 11 «Flussi», un solo ciclo `PeriodicTimer` per flusso, giri mai
  sovrapposti, insieme dei motivi privato del ciclo, ciclo annullato e atteso a fine richiesta; riga di `EventStream_ClosesOnGrantChange`
  con giro più lento dell'intervallo → un giro alla volta, una voce, flusso aperto.
- **LOW-2** (G2 regge solo se `TrustEngine`, `ITrustEngine` e `IIdentitySuspicion` sono un solo oggetto in DI; «registra come singleton tutti
  i tipi» poteva creare tre motori) — FIXED: Task 9 Step 5, `AddSingleton<TrustEngine>()` e interfacce inoltrate da quell'istanza; test
  `AddTrust_ResolvesOneEngineInstance`.
- **Nota** (testo di H2: il confronto ordinale di .NET non associa U+017F a `S`) — FIXED: Task 11 «Filtro», motivazione riscritta; le righe
  di test restano, ogni chiave non ASCII è comunque rifiutata.

### Nona revisione 2026-11-01

Revisore di sicurezza indipendente sul delta `36ee52f2..8aa89b97`: CHANGES, 1 MEDIUM e 2 LOW. LOW-1 e LOW-2 dell'ottava chiusi.

- **MEDIUM-1** (ciclo in DI fra singleton di sicurezza: `TrustEngine` → `ITrustSettingsSource` = `ZoneRuleSetProvider` → `IRedAlarm` =
  `TrustAlarms` → `TrustEngine`; le factory di inoltro lo nascondono al controllo del container e un legame tardivo improvvisato dividerebbe
  lo stato) — FIXED togliendo l'arco: Task 8 «Interfaces» (`ZoneRuleSetProvider` senza `IRedAlarm`, `Reload()` restituisce
  `RuleLoadResult`, nuovo `TrustRulesStartup`, `RuleChangeService` riceve `IRedAlarm`), «Caricamento» e nuova regola «Allarme delle
  regole», Step 1, 2 e 4 (`Failed` al posto dell'allarme, `ZoneRuleSetProvider_HasNoAlarmDependency`, avvio, ricarica fallita); Task 9
  Step 3 (`AddTrust_ResolvesOneEngineInstance` esteso a provider e allarmi, `AddTrust_RevokeFactorThroughDI_DisablesFactor`,
  `CorruptRules_AtStartup_RaisesRedAlarm_ViaHostedService`) e Step 5 (inoltri, ordine degli hosted service, grafo senza cicli).
- **LOW-1** (il ciclo del flusso era annullato e atteso solo al ritorno di `next`: se il gestore lancia, i giri continuano dopo la
  risposta) — FIXED: Task 11 «Flussi», `try/finally` attorno a `next`, `OperationCanceledException` dell'annullamento ignorata; riga di
  `EventStream_ClosesOnGrantChange` col gestore che lancia.
- **LOW-2** (il test di sovrapposizione contava i giri attivi nelle scritture di audit, che dopo la prima voce `trust.shadow` non
  avvengono più, quindi passava a vuoto) — FIXED: Task 11 Step 2, `Peek` lento a ogni giro e contatore in volo con
  `CheckStarted`/`CheckCompleted`, massimo 1.

### Approvazione 2026-11-01

Piano approvato da Carlo (coordinatore) e dal revisore di sicurezza indipendente, decima revisione sul delta `8aa89b97..8cc8617d`:
APPROVED, nessun rilievo MEDIUM o superiore. I due LOW di seguito sono stati applicati dopo l'approvazione senza nuova revisione
(regola dell'owner: si ri-revisiona solo HIGH o sicurezza sul delta). È un'approvazione del piano, non uno stato: lo stato resta proposed
finché il codice non è implementato.

- **LOW-1** (solo l'attivazione aveva il test della ricarica fallita; l'handler di `Delayed` diceva solo «firma e salva») — Task 8
  «Allarme delle regole», «Applicazione» e «Revoca»: un solo metodo privato `ReloadAndRaise()` per i tre percorsi; Step 2:
  `DelayedApply_ReloadFailed_RaisesRedAlarm`, `RevokeFactor_ReloadFailed_RaisesRedAlarm`.
- **LOW-2** (`BeforeFirstReload_IsStoreUnavailable` controllava solo `Status`) — Task 8 Step 1 asserisce anche
  `Active.Enforcement == Enforce`; Task 9 Step 2: `BeforeFirstReload_OrdinaryZoneIsUnavailableEnforce`.

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-01 | Carlo (subagente) | Prima stesura del sotto-piano 1 di 5 dalla spec approvata; in attesa di revisione. |
| 2026-11-01 | Carlo (subagente) | Revisione di sicurezza (CHANGES): corretti HIGH-1..6 e MEDIUM-1..7 (sezione «Risposte alla revisione 2026-11-01»); interfacce esportate aggiornate; numerazione dei sotto-piani 2 = B (Windows Hello/TPM), 3 = A (telefono). |
| 2026-11-01 | Carlo (subagente) | Seconda revisione di sicurezza (CHANGES su `a3ae2190`): nuovo Task 11 (filtro di gruppo `OwnerRouteTrustFilter` + `TrustRouteMap`), `Unavailable` sempre `Enforce` su accounts/cards/rules, anti-rollback delle regole (catena, ancora, genesi `UserPresence`), ambiti risolti da `IScopeResolver`, prove consumate anche su `Delayed` e record senza `with`, testo con hash del payload, attese confrontate per durata (sezione «Seconda revisione 2026-11-01»). Stato: proposed. |
| 2026-11-01 | Carlo (coordinatore) | Terza revisione (CHANGES su `d51a7d9e`): il filtro di Task 11 copre anche le GET (`memory`/`jobs` Read, esenti solo `/health` e `/trust/status`), testo e test negativo per ogni route `SelfAuthorized` (sezione «Terza revisione 2026-11-01»). Stato: proposed. |
| 2026-11-01 | Carlo (coordinatore) | Quarta revisione (CHANGES su `09e5775c`): il testo del filtro lega la query, i flussi `…/events` si chiudono alla scadenza o sul sospetto, le GET di stato in (`chat`, Read), tre test corretti (sezione «Quarta revisione 2026-11-01»). Stato: proposed. |
| 2026-11-01 | Carlo (coordinatore) | Quinta revisione (CHANGES su `676becd1`): hash della tupla in `TrustTransactionText`, flussi legati a una `StreamGrant` con `Peek` e `SecurityEpoch`, query canonica senza doppia decodifica, `/permissions` in (`chat`, Read), `MutableClock` al posto di `FakeTimeProvider` (sezione «Quinta revisione 2026-11-01»). Stato: proposed. |
| 2026-11-01 | Carlo (coordinatore) | Sesta revisione (CHANGES su `64f27b3b`): asserzione sull'hash della tupla, flussi aperti in `Shadow` chiusi al passaggio a `Enforce`, `ITrustEpoch` interna per revoca e versioni attivate, escape di chiavi e valori dentro la tupla, taglio su confini di elemento di testo, callback del timer che non lancia mai, inneschi dell'epoca definiti, righe «aperto» con giri contati (sezione «Sesta revisione 2026-11-01»). Stato: proposed. |
| 2026-11-01 | Carlo (coordinatore) | Settima revisione (CHANGES su `2f354cf8`, solo LOW): `ITrustEpoch` esplicita e niente tipi internal nei costruttori pubblici, chiavi della query solo ASCII, audit `trust.shadow` una volta per flusso e motivo, `DuressEpoch` che chiude anche i flussi `Proof`, epoche lette prima di `Authorize` (sezione «Settima revisione 2026-11-01»). Stato: proposed. |
| 2026-11-01 | Carlo (coordinatore) | Ottava revisione (CHANGES su `36ee52f2`, solo LOW): giri dei flussi con un solo ciclo `PeriodicTimer` per flusso e insieme dei motivi privato del ciclo, un solo motore in DI con le interfacce inoltrate, testo di H2 su U+017F corretto (sezione «Ottava revisione 2026-11-01»). Stato: proposed. |
| 2026-11-01 | Carlo (coordinatore) | Nona revisione (CHANGES su `8aa89b97`): ciclo DI tolto (`ZoneRuleSetProvider` senza allarme, `Reload()` restituisce `RuleLoadResult`, allarme alzato da `TrustRulesStartup` e `RuleChangeService`), ciclo del flusso chiuso in `try/finally` anche se `next` lancia, test di sovrapposizione con contatore in volo (sezione «Nona revisione 2026-11-01»). Stato: proposed. |
| 2026-11-01 | Carlo (coordinatore) | Decima revisione (APPROVED su `8cc8617d`): piano approvato; applicati i due LOW di follow-up (`ReloadAndRaise()` unico per attivazione, `Delayed` e revoca con i loro test; `Enforce` prima del primo `Reload` fissato da due test) (sezione «Approvazione 2026-11-01»). Stato: proposed. |
