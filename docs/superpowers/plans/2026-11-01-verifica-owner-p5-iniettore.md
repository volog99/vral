# Verifica dell'owner, sotto-piano 5 di 5: iniettore dei segreti — Implementation Plan

| Data | Stato | Autore |
|---|---|---|
| 2026-11-01 | proposta | Carlo (coordinatore), stesura di un subagente |

> **For agentic workers:** REQUIRED SUB-SKILL: use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans
> to run this plan task by task. Every task is one run: brief from this file with `docs/process/briefs/` + `scripts/context-pack.ps1`,
> `scripts/lint-brief.ps1` must print `BRIEF OK`, reviewer from `scripts/pick-reviewer.ps1`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Far usare all'assistente le voci del caveau senza che nessun modello ne veda mai il valore. Il modello lavora solo con
segnaposto `⟦segreto:S-…⟧`. L'esecutore fidato sostituisce il valore all'ultimo momento, e solo dentro un abbinamento della scheda
(dominio, metodo, campo), dopo il sì di `IZoneAuthorizer`. Le risposte vengono mascherate (anche base64 e URL encoding) prima di tornare
al modello. Ogni uso, rifiuto e sospetto va in audit, sempre senza valori.

**Spec:** `docs/superpowers/specs/2026-11-01-verifica-owner-design.md` (approvata il 2026-11-01). Copre §8.1 (O5), §9.1, §9.2, §7.2
(riga «Password e account», colonna Usa), §11 (iniettore aggirato) e §13 VO-14, 15, 16, 17. Il mascheramento segue MU-26, MU-27, MU-28
e MU-31 di `2026-10-31-memoria-unica-design.md`.

**Architecture:** Il namespace nuovo `Ryzhuk.Assistant.Core.Security.Secrets` (cartella `src/Ryzhuk.Assistant.Core/Security/Secrets/`)
applica lo schema CaMeL. La parte di controllo, cioè il modello, riceve schede e segnaposto. La parte dati, `SecretInjector`, è codice di
prodotto nel processo dell'host. Riceve il valore dal caveau (sotto-piano 4) tramite `ISecretVaultReader`, come `SecretValueLease` da
azzerare dopo l'uso. Lo sostituisce solo nella richiesta HTTP verso il dominio abbinato e la invia con una connessione a DNS fissato,
riusando il codice SSRF di `SafeWebFetcher`. Un registro di impronte (`SecretFingerprintRegistry`) non contiene valori in chiaro, solo
hash con chiave. Alimenta il mascheramento su ogni uscita: risposta al modello, audit, missioni, eventi, chat e payload verso il cloud.
Un client di chat «di guardia» rifiuta qualunque richiesta al modello che contenga un valore vivo e fa scattare l'allarme rosso (§11).
Il modello raggiunge l'iniettore da un solo canale, lo strumento di missione `secret.http_request`; gli altri strumenti e MCP rifiutano i segnaposto.

**Tech Stack:** .NET 10 / C# (nullable, warnings = errors), BCL `System.Security.Cryptography` (`HMACSHA256`, `RandomNumberGenerator`,
`CryptographicOperations.ZeroMemory`), `System.Net.Http.SocketsHttpHandler`, Microsoft.Extensions.AI 10.10.0 (`DelegatingChatClient`), xUnit.
Nessun pacchetto NuGet nuovo.

---

## Global Constraints

- .NET 10, nullable, `TreatWarningsAsErrors`. Regole: `.claude/rules/csharp.md`, `tests.md`, `security.md`, `implementer-discipline.md`.
- Ciclo interno: prima `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~<Class>"`. Dopo l'ultimo task, il gate
  completo `powershell -NoProfile -File scripts/verify.ps1`. Mai `dotnet build/test` a mano, mai leggere `bin/`, `obj/`, `TestResults/`.
- **Nessun segreto vero in test, fixture o commenti** (gitleaks blocca il commit). I canarini si generano a runtime con
  `RandomNumberGenerator` (es. `"cnry-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12))`), mai come letterali che sembrano chiavi.
- Segnaposto: `⟦segreto:S-<id>⟧` (U+27E6, U+27E7). L'id corrisponde a `^S-[A-Za-z0-9]{8,40}$`, come MU-31.
- Il valore **non torna mai** al modello e non finisce mai in log, audit, store delle missioni, eventi, Telegram o cloud (O5, VO-14). `detail` contiene
  solo id della voce, id dell'abbinamento, host, metodo, codice del motivo, numero di mascherature e scopo (≤ 200 caratteri).
- Un valore più corto di **8 caratteri** non è iniettabile (`value_too_short_to_mask`): sotto quella soglia il mascheramento è impossibile senza falsi positivi.
- Destinazione: solo `https`, porta 443, host esatto (niente jolly, niente sottodomini, niente punto finale), niente userinfo, niente redirect
  seguiti, niente proxy, niente cookie salvati. Corpo della risposta ≤ **1 MiB**, timeout **30 s**, massimo **4** segnaposto per richiesta.
- Fail closed: caveau assente, motore di fiducia guasto, scansione incompleta o audit fallito portano a un rifiuto, mai a un invio.
- La decisione della zona vale **anche in `Shadow`**. Dopo la revisione di P1, `Shadow` (solo audit) vale soltanto per il percorso
  `ControlPlaneGate`; l'iniezione applica sempre la regola della zona.
- **L'iniettore non decide mai livello o posto.** Non costruisce `TrustSnapshot` né `OperationProof` (in P1 hanno costruttori `internal`)
  e non costruisce nemmeno `TrustContext`: passa quello di `ITrustContextAccessor` e usa solo la decisione del motore. `AuthorizationContext.Proof`
  resta `null`. Con `ZoneAuthorization.Unavailable` rifiuta: niente apertura del caveau, niente sostituzione.
- **Si riautorizza al momento dell'esecuzione.** Ogni `SendAsync` chiama `Authorize`, anche quando l'invio viene da un'azione in coda
  approvata (`/approvals/{id}/approve`, `/missions/{id}/approve`). Nessuna decisione presa al momento dell'accodamento viene salvata o riusata.
- Fase 2 fuori scopo (VO-25..30: mandati AP2, carte virtuali N26, esche): resta solo il punto di aggancio `ISecretUseKind` (Task 3).
- Revisore di ogni task: **`revisore-sicurezza`** (percorsi `Security/`, `Missions/`, `Mcp/`, `Executors/`, `Chat/`). Confermarlo con
  `powershell -NoProfile -File scripts/pick-reviewer.ps1` e citarne l'ultima riga.
- Simboli esistenti: `powershell -NoProfile -File scripts/ref.ps1 <Symbol>`, poi lettura solo dell'intervallo. Diff per task ≤ ~450 righe.

## Review Focus

1. **Il server rimanda il valore dentro un `Authorization: Basic` codificato in base64, o spezzato su un confine diverso da 3 byte.**
   Il modello deve vedere il segnaposto. Test in Task 2: `Mask_Base64OfUserColonPassword_AnyAlignment_IsMasked`.
2. **Un segnaposto quasi uguale** (lettere a larghezza piena, `⟦Segreto:s-…⟧`, caratteri invisibili in mezzo) dentro un argomento libero
   deve essere rifiutato, non passare come testo. Test in Task 1: `ContainsAny_Lookalikes_AreDetected`.
3. **Host simile ma diverso**: `bank.example.` (punto finale), `login.bank.example`, `bank.example.evil.test`, `BANK.example` in punycode o IDN.
   Solo il primo host esatto in minuscolo vale. Test in Task 1: `Match_HostVariants_OnlyExactIdnHostMatches`.
4. **Redirect 302 verso un altro host, o `Set-Cookie` con il token di sessione.** Il redirect non va seguito, e la `Location` torna al modello
   mascherata. Il cookie viene scartato. Test in Task 3: `Send_Redirect_IsNotFollowed` e `Send_SetCookie_IsDropped`.
5. **Due usi concorrenti della stessa voce, con eccezione a metà invio.** Il lease va azzerato in ogni caso e il secondo uso non deve vedere
   un buffer già azzerato. Test in Task 3: `Send_TransportThrows_LeaseIsZeroedAndRefused` e `ConcurrentUses_EachGetsOwnLease`.

## Task DAG

| Task | ID | DependsOn | Diff stimato | VO |
|---|---|---|---|---|
| 1 | INJ1 — segnaposto, schede, abbinamenti, contratto con P4 | P1 TRUST9 | ~380 | 15 (base) |
| 2 | INJ2 — impronte, varianti, mascheratore, redazione unica | INJ1 | ~420 | 16, 14 (base) |
| 3 | INJ3 — `SecretInjector` e trasporto a DNS fissato | INJ2 | ~450 | 14, 15, 16, 17 |
| 4 | INJ4 — canali: strumento di missione, rifiuto nei canali liberi, contesto di fiducia | INJ3 | ~400 | 14, 15 |
| 5 | INJ5 — guardie in uscita, allarme rosso, test 0-leak | INJ4 | ~420 | 14, 17 |

È una catena: ogni task usa i tipi del precedente. Dipende da P1 (tipi `Security.Trust`, `AddTrust()`). Non dipende da P4: fino a P4 il caveau
in produzione è `UnavailableSecretVaultReader`, e ogni uso viene rifiutato con `vault_unavailable`.

---

## Task 1: INJ1 — Segnaposto, schede, abbinamenti, contratto con P4

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Secrets/SecretPlaceholder.cs`
- Create: `src/Ryzhuk.Assistant.Core/Security/Secrets/SecretModels.cs` (schede, abbinamenti, richiesta, lease)
- Create: `src/Ryzhuk.Assistant.Core/Security/Secrets/ISecretVaultReader.cs` (contratto **fornito da P4** + `UnavailableSecretVaultReader`)
- Create: `src/Ryzhuk.Assistant.Core/Security/Secrets/SecretBindingMatcher.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Secrets/SecretPlaceholderTests.cs`, `.../Secrets/SecretBindingMatcherTests.cs`
- Test support: `tests/Ryzhuk.Assistant.Tests/Security/Secrets/SecretTestSupport.cs`: `FakeSecretVaultReader` (schede e valori in memoria, conta
  le aperture, `Available` modificabile) e `Canary.New()`, che genera a runtime un valore di 24 caratteri.

**Interfaces:**
- Consumes: niente oltre la BCL.
- Produces:
```csharp
namespace Ryzhuk.Assistant.Core.Security.Secrets;
public static class SecretPlaceholder {
    public const string Open = "⟦segreto:", Close = "⟧";
    public static string For(string secretId);                       // id non valido → ArgumentException
    public static bool IsValidId(string? id);                         // ^S-[A-Za-z0-9]{8,40}$
    public static bool TryParseWhole(string? text, out string secretId);  // tutto il testo è un solo segnaposto
    public static bool ContainsAny(string? text);                     // anche sosia: NFKC + rimozione invisibili + "segreto:s-" senza maiuscole
}
public enum SecretSlotKind { Header, JsonField, FormField }
public sealed record SecretBinding(string BindingId, string Host, IReadOnlyList<string> Methods, SecretSlotKind Slot, string Field,
    string ValuePrefix = "", bool Active = true, DateTimeOffset? ExpiresAt = null);   // ValuePrefix solo per Header, es. "Bearer "
public sealed record SecretCard(string SecretId, string Name, string Kind, IReadOnlyList<SecretBinding> Bindings);
public sealed class SecretValueLease : IDisposable {                  // byte UTF-8; Dispose → CryptographicOperations.ZeroMemory
    public SecretValueLease(byte[] utf8Value); public ReadOnlySpan<byte> Value { get; }   // dopo Dispose → ObjectDisposedException
    public override string ToString();                                // "SecretValueLease(***)"
}
public interface ISecretVaultReader {                                 // FORNITO DA P4, nel processo fidato (archivista, §8.2)
    bool IsAvailable { get; }
    SecretCard? GetCard(string secretId);                             // la scheda, mai il valore
    ValueTask<SecretValueLease?> OpenForBindingAsync(string secretId, string bindingId, CancellationToken ct);  // null = negato
}
public sealed class UnavailableSecretVaultReader : ISecretVaultReader;   // predefinito fino a P4: IsAvailable=false, tutto null
public sealed record SecretHttpRequest(string Method, string Url, IReadOnlyList<KeyValuePair<string, string>> Headers,
    string? Body, string? ContentType) { public override string ToString(); }   // metodo + host, mai intestazioni o corpo
public sealed record SecretSlot(string SecretId, SecretSlotKind Kind, string Field);
public sealed record SlotScan(IReadOnlyList<SecretSlot> Slots, string? ReasonCode);   // ReasonCode != null → rifiuto
public static class SecretBindingMatcher {
    public const int MaxSecretsPerRequest = 4;
    public static SlotScan FindSlots(SecretHttpRequest request);
    public static (SecretBinding? Binding, string? ReasonCode) Match(SecretCard card, SecretSlot slot, SecretHttpRequest request, DateTimeOffset now);
}
```
Codici di motivo, fissi, usati in audit e nei test: `no_secret`, `too_many_secrets`, `placeholder_outside_slot`, `invalid_body`, `insecure_destination`,
`unknown_secret`, `binding_mismatch_host`, `binding_mismatch_method`, `binding_mismatch_slot`, `binding_inactive`.
Uno slot è valido in tre casi. Header: il valore è esattamente `ValuePrefix + segnaposto`. JSON: l'intero valore stringa di una proprietà di
primo livello è il segnaposto (`JsonDocument`, corpo ≤ 256 KiB). Form: il valore del campo è esattamente il segnaposto. In ogni altro punto
(URL, query, testo dentro una stringa, proprietà annidata, nome di intestazione) il codice è `placeholder_outside_slot`. È la stessa regola
di `ToolArgumentResolver` (`src/Ryzhuk.Assistant.Core/Security/Quarantine/ToolArgumentResolver.cs`): l'handle intero si risolve, l'handle
dentro altro testo no.

- [ ] **Step 1: Write failing tests.** `SecretPlaceholderTests`: `For_ThenTryParseWhole_RoundTrips`; `IsValidId_RejectsShortLongAndSymbols`
  (`"S-abc"`, 41 caratteri, `"S-ab/cdefgh"` → false); `TryParseWhole_WithSurroundingText_IsFalse`; `ContainsAny_Lookalikes_AreDetected` (forme
  a larghezza piena, `Segreto`, U+200B dentro la parola, `[[segreto:S-…]]` → false; `⟦ segreto:S-…⟧` → true). `SecretBindingMatcherTests`:
  `Header_WithPrefix_IsSlot`; `JsonTopLevelString_IsSlot`; `JsonNested_IsOutsideSlot`; `PlaceholderInUrlOrQuery_IsOutsideSlot`;
  `PlaceholderInsideLongerString_IsOutsideSlot`; `FivePlaceholders_TooMany`; `NoPlaceholder_NoSecret`; `HttpScheme_Insecure` (anche
  `https://u:p@host/`, porta 8443); `Match_HostVariants_OnlyExactIdnHostMatches` (Review Focus 3); `Match_MethodNotInList_Mismatch`;
  `Match_ExpiredOrInactive_Inactive`; `Lease_DisposeZeroesBuffer` (riferimento all'array originale: dopo Dispose tutti i byte sono 0);
  `Request_ToString_HasNoHeaderOrBody`.
- [ ] **Step 2: Run** `-Stage build`, poi `-Filter "FullyQualifiedName~Security.Secrets"` → FAIL (tipi assenti).
- [ ] **Step 3: Implement** i tipi sopra. Gli host si confrontano su `Uri.IdnHost` in minuscolo con `string.Equals(…, Ordinal)`.
  `ContainsAny` normalizza come `PlannerLeakGuard`
  (`QuarantineValidator.NormaliseText(UntrustedText.DefangDelimiters(UntrustedText.StripInvisible(text)))`), poi cerca `segreto:s-`
  senza distinguere le maiuscole e i delimitatori U+27E6/U+27E7, anche nelle forme NFKC.
- [ ] **Step 4: Run** lo stesso filtro → PASS.
- [ ] **Step 5: Commit** `Add secret placeholders, bindings and the vault reader contract (INJ1)`.

## Task 2: INJ2 — Impronte, varianti, mascheratore, redazione unica

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Secrets/SecretFingerprintRegistry.cs`
- Create: `src/Ryzhuk.Assistant.Core/Security/Secrets/SecretVariants.cs`
- Create: `src/Ryzhuk.Assistant.Core/Security/Secrets/SecretMasker.cs`
- Create: `src/Ryzhuk.Assistant.Core/Security/Secrets/SecretAwareRedaction.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Secrets/SecretMaskerTests.cs`, `.../Secrets/SecretFingerprintRegistryTests.cs`

**Interfaces:**
- Consumes: `SecretPlaceholder` (INJ1). Esistenti: `StoredSecretRedaction(Func<string, RedactionResult>)`
  (`src/Ryzhuk.Assistant.Core/Runtime/StoredSecretRedaction.cs`), `RedactionResult(string Text, bool Complete)` e
  `CodingTaskRedactor.Default.RedactChunked` (`Broker/SecretRedactor.cs`).
- Produces:
```csharp
public sealed class SecretFingerprintRegistry(TimeProvider time) {
    public const int MinMaskableLength = 8, MaxEntries = 4096; public static readonly TimeSpan Retention = TimeSpan.FromHours(24);
    public bool Register(string secretId, ReadOnlySpan<byte> utf8Value);    // false se < 8 caratteri o registro pieno (fail closed)
    public void Forget(string secretId);                                     // revoca: P4 la chiama alla cancellazione
    public int Count { get; }
}
public static class SecretVariants { public static IEnumerable<byte[]> Of(ReadOnlySpan<byte> utf8Value); }  // solo dentro Register
public sealed record MaskResult(string Text, int Masked, bool Complete, IReadOnlyList<string> SecretIds);
public sealed class SecretMasker(SecretFingerprintRegistry registry) {
    public const int MaxScanChars = 4 * 1024 * 1024;
    public MaskResult Mask(string? text);           // oltre MaxScanChars → Complete=false, Text = StoredSecretRedaction.IncompletePlaceholder
    public bool ContainsLive(string? text);
}
public static class SecretAwareRedaction { public static StoredSecretRedaction Create(SecretMasker masker); }  // prima il masker, poi CodingTaskRedactor
```
Il registro **non salva valori in chiaro**. Per ogni variante salva la lunghezza, l'hash a finestra mobile Rabin-Karp a 64 bit (base
casuale per processo) e l'HMAC-SHA256 della variante con una chiave casuale per processo. `Mask` fa scorrere una finestra per ogni
lunghezza registrata; quando l'hash coincide conferma con l'HMAC e sostituisce il tratto con `SecretPlaceholder.For(id)`. Varianti
(`SecretVariants.Of`):
- il valore grezzo;
- base64 standard, senza padding e URL-safe, sui 3 allineamenti: si prende la parte centrale stabile e la sostituzione si allarga fino a
  4 caratteri base64 per lato;
- percent-encoding con esadecimali maiuscoli e minuscoli, e `+` per lo spazio dei form;
- la stringa con l'escape JSON.

Le voci scadono dopo `Retention` dall'ultima registrazione. Dopo `Forget` lo stesso testo non viene più mascherato.

- [ ] **Step 1: Write failing tests.** Tutti i valori vengono da `Canary.New()`.
  - `SecretMaskerTests`:
    - `Mask_Raw_ReplacedByPlaceholder` (`Text` contiene `⟦segreto:S-…⟧` e non il canarino, `Masked == 1`);
    - `Mask_Base64OfUserColonPassword_AnyAlignment_IsMasked` (prefissi `"u:"`, `"us:"`, `"usr:"`; nessuna sottostringa di 12 o più caratteri
      del base64 del canarino resta nel testo; Review Focus 1);
    - `Mask_UrlEncodedUpperLowerAndPlus_IsMasked`, `Mask_JsonEscaped_IsMasked`, `Mask_TwoSecretsTwoIds`;
    - `Mask_UnrelatedText_Unchanged` (1 MiB casuale, `Masked == 0`);
    - `Mask_OverLimit_IsIncomplete`, `Mask_AfterForget_NotMasked`;
    - `AwareRedaction_RunsMaskerThenPatterns` (un canarino e un `sk-` sintetico costruito a runtime: tutti e due spariscono).
  - `SecretFingerprintRegistryTests`:
    - `Register_ShortValue_False`, `Register_Full_FailsClosed`, `Entries_ExpireAfterRetention` (`MutableClock` di P1, `Advance(25 h)`);
    - `Registry_HoldsNoPlaintext`: via riflessione si leggono tutti i campi `byte[]`, `string` e `char[]` del registro, e nessuno contiene
      il canarino o i suoi byte.
- [ ] **Step 2: Run** `-Stage build`, poi `-Filter "FullyQualifiedName~SecretMasker|FullyQualifiedName~SecretFingerprintRegistry"` → FAIL.
- [ ] **Step 3: Implement** le firme sopra. `SecretVariants.Of` restituisce array che `Register` azzera subito dopo aver calcolato l'hash.
- [ ] **Step 4: Run** lo stesso filtro → PASS.
- [ ] **Step 5: Commit** `Add the secret fingerprint registry and variant-aware masker (INJ2)`.

## Task 3: INJ3 — `SecretInjector` e trasporto a DNS fissato

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Secrets/SecretInjector.cs` (`ISecretInjector` + implementazione)
- Create: `src/Ryzhuk.Assistant.Core/Security/Secrets/PinnedSecretHttpTransport.cs` (`ISecretHttpTransport` + implementazione)
- Create: `src/Ryzhuk.Assistant.Core/Research/PinnedWebConnection.cs`: spostamento puro da `Research/SafeWebFetcher.cs` di
  `ResolveAndValidateAsync` (~:303), `NewHandler` (:413), `CreateClient` (~:423) e `ConnectPinnedAsync` (:433). Il comportamento di `SafeWebFetcher` resta identico.
- Modify: `src/Ryzhuk.Assistant.Core/Research/SafeWebFetcher.cs` (chiama `PinnedWebConnection`)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Secrets/SecretInjectorTests.cs`, `.../Secrets/PinnedSecretHttpTransportTests.cs`

**Interfaces:**
- Consumes: INJ1 e INJ2. Nei test le decisioni non si costruiscono a mano: vengono dal `ZoneAuthorizer` vero di P1 o da
  `TrustTestDecisions` (Richiesta a P1, n. 4). P1: `IZoneAuthorizer`, `ZoneIds.Accounts`, `ZoneOperation.Use`, `AuthorizationContext`, `ZoneAuthorization.Decided`/`Unavailable`,
  `ZoneDecision.Allowed`, `TrustContext`. Esistenti: `AuditLedger.Write(actor, action, outcome, reason, …, detail)` (`Audit/AuditLedger.cs:53`),
  `SsrfGuard`, `IWebHostResolver`, `ILocalAddressProvider` (`Research/WebFetchTypes.cs:40/60`).
- Produces:
```csharp
public sealed record SecretUseRequest(SecretHttpRequest Http, string Actor, string Purpose, TrustContext? Trust);
public abstract record SecretUseOutcome {
    public sealed record Sent(int StatusCode, IReadOnlyList<KeyValuePair<string, string>> Headers, string Body, int Masked) : SecretUseOutcome;
    public sealed record NeedsApproval(ZoneDecision Decision) : SecretUseOutcome;   // NeedsProof / PhoneApproval / Delayed: niente invio
    public sealed record Refused(string ReasonCode) : SecretUseOutcome;
}
public interface ISecretInjector { Task<SecretUseOutcome> SendAsync(SecretUseRequest request, CancellationToken ct); }
public interface ISecretUseKind { string Kind { get; } }              // aggancio per la fase 2 (mandati, carte virtuali); nessuna implementazione
public sealed class SecretInjector(ISecretVaultReader vault, IZoneAuthorizer zones, ISecretHttpTransport transport,
    SecretFingerprintRegistry fingerprints, SecretMasker masker, AuditLedger audit, TimeProvider time) : ISecretInjector;
public sealed record SecretHttpResponse(int StatusCode, IReadOnlyList<KeyValuePair<string, string>> Headers, string Body);
public interface ISecretHttpTransport { Task<SecretHttpResponse> SendAsync(HttpRequestMessage message, CancellationToken ct); }
public sealed class PinnedSecretHttpTransport : ISecretHttpTransport {
    public const int MaxResponseBytes = 1024 * 1024; public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    public static readonly IReadOnlySet<string> ResponseHeaderAllowlist;   // Content-Type, Content-Length, Location, Retry-After, WWW-Authenticate
    public PinnedSecretHttpTransport(IWebHostResolver resolver, ILocalAddressProvider local);
    internal PinnedSecretHttpTransport(HttpMessageHandler testHandler);   // solo test
}
```
Ordine fisso di `SendAsync`. Ogni rifiuto scrive audit e ritorna subito.
1. Scopo: obbligatorio, ≤ 200 caratteri, niente caratteri di controllo né bidi, altrimenti `invalid_purpose`.
2. `vault.IsAvailable`, altrimenti `vault_unavailable`.
3. `FindSlots`.
4. Per ogni slot, `GetCard` e poi `Match`.
5. `zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, new AuthorizationContext($"Usa «{card.Name}» su {host} ({method})", now,
   InsideActiveBinding: true), request.Trust)`. La chiamata si fa a ogni invio e il risultato non si conserva:
   - `Unavailable` → `trust_unavailable`;
   - `Decided` con una decisione diversa da `Allowed` → `NeedsApproval`, a prescindere da `Mode`.
6. `OpenForBindingAsync` (null → `vault_denied`), poi `fingerprints.Register` (false → `value_too_short_to_mask`), poi sostituzione nel solo slot e invio.
7. Mascheramento di intestazioni e corpo con `masker.Mask`. `Complete == false` → `Refused("response_unmaskable")`, e il corpo viene scartato.
8. `finally`: `Dispose` di ogni lease e azzeramento dei buffer del corpo costruito.

Audit: per ogni richiesta un record `secret.use` con esito `sent`, `needs_approval` o `refused`. Se `Masked > 0`, anche un `secret.masked`.
Quando il motivo inizia con `binding_mismatch_` o vale `placeholder_outside_slot`, un `secret.suspicion`.
`detail` = `{secretId, bindingId, host, method, reason, masked, purpose}`.

- [ ] **Step 1: Write failing tests.** `SecretInjectorTests` (vault finto, `IZoneAuthorizer` finto che registra le chiamate, transport finto
  che registra le richieste e fa eco del corpo):
  - `Send_BoundDomain_ValueOnlyInOutgoingRequest`: il transport riceve il canarino; `Sent.Body` contiene il segnaposto e non il canarino (VO-14, VO-16).
  - `Send_OtherDomain_RefusedAndAudited` (`binding_mismatch_host`; record `secret.use` refused e `secret.suspicion`; transport mai chiamato; VO-15).
  - `Send_EchoBase64AndUrlEncoded_MaskedBeforeReturn` (VO-16).
  - `Send_PhoneApprovalDecision_NeedsApproval_NoVaultOpen` (aperture del vault = 0).
  - `Shadow_Injection_NeedsProof`: il `ZoneAuthorizer` vero di P1 con regole in `Shadow` e una sessione L0 → `NeedsApproval` con
    `ZoneDecision.NeedsProof`; aperture del vault = 0, transport mai chiamato.
  - `Send_AuthorizerUnavailable_Refused` (`trust_unavailable`, aperture del vault = 0, nessuna sostituzione); `ApprovedQueuedUse_IsReauthorizedAtExecution`
    (la prima decisione è `Allowed`, la seconda, all'esecuzione dopo l'approvazione, è `NeedsProof` → `NeedsApproval`; `Authorize` chiamato 2 volte); `Send_VaultUnavailable_Refused`; `Send_PurposeWithBidi_Refused`.
  - `Authorize_CalledWithAccountsUseInsideBinding` (zona `accounts`, operazione `Use`, `InsideActiveBinding == true`, il testo contiene nome e host,
    non il valore).
  - `Send_TransportThrows_LeaseIsZeroedAndRefused` e `ConcurrentUses_EachGetsOwnLease` (Review Focus 5: 16 `Task.WhenAll`, ognuna riceve il valore intero).
  - `Audit_NeverContainsValueOrVariants` (tutti i record dopo i test sopra: `masker.ContainsLive(detail) == false` e nessun base64 del canarino).

  `PinnedSecretHttpTransportTests`:
  - `Send_Redirect_IsNotFollowed` (handler finto che risponde 302 con `Location` verso un altro host: una sola richiesta, risposta 302);
  - `Send_SetCookie_IsDropped`; `Send_BodyOverLimit_Truncated` e rifiutato;
  - `Resolve_PrivateAddress_Refused` (resolver finto che dà 10.0.0.5);
  - `SafeWebFetcher` ha ancora i suoi test esistenti verdi (filtro `FullyQualifiedName~SafeWebFetcher`).
- [ ] **Step 2: Run** `-Stage build`, poi `-Filter "FullyQualifiedName~SecretInjector|FullyQualifiedName~PinnedSecretHttpTransport"` → FAIL.
- [ ] **Step 3: Implement** prima lo spostamento in `PinnedWebConnection`, senza modifiche di logica, poi le firme sopra.
  - Handler: `NewHandler()` con `AllowAutoRedirect = false`, `UseCookies = false`, `UseProxy = false`.
  - Il corpo viene letto a blocchi fino a `MaxResponseBytes + 1`.
  - Le intestazioni di risposta fuori dalla allowlist vengono scartate.
- [ ] **Step 4: Run** lo stesso filtro e `FullyQualifiedName~SafeWebFetcher` → PASS.
- [ ] **Step 5: Commit** `Add the secret injector with binding checks, zone authorization and pinned transport (INJ3)`.

## Task 4: INJ4 — Canali: strumento di missione, rifiuto nei canali liberi, contesto di fiducia

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Secrets/MissionTrustContextCache.cs`
- Create: `src/Ryzhuk.Assistant.Core/Security/Secrets/FreeChannelGuard.cs`
- Modify: `src/Ryzhuk.Assistant.Core/Missions/MissionRunner.cs`. Nel costruttore (:97) due parametri opzionali in coda,
  `ISecretInjector? secretInjector = null` e `MissionTrustContextCache? trustContexts = null`. Prima dello switch di `ExecuteToolCallAsync`
  (:735) entra la guardia dei canali liberi; nello switch entra il caso `secret.http_request`. La voce va in `ExecutorAiTools` (:1280-1299).
- Modify: `src/Ryzhuk.Assistant.Core/Missions/ToolSelector.cs` (`Keywords` :28-36: `"secret.http_request"` ← `segreto`, `password`, `accedi`, `login`, `⟦segreto`)
- Modify: `src/Ryzhuk.Assistant.Core/Missions/MissionService.cs`: in `CreateAsync` (:119) e `ResumeAsync` (:353), `trustContexts?.Capture(missionId, accessor.Current)`;
  nel costruttore (:49), parametri opzionali `ITrustContextAccessor?` e `MissionTrustContextCache?`.
- Modify: `src/Ryzhuk.Assistant.Core/Mcp/McpServerRegistry.cs` (`CallToolAsync` :854-898, prima di `client.CallToolAsync` a :896)
- Test: `tests/Ryzhuk.Assistant.Tests/Missions/MissionSecretToolTests.cs`, `tests/Ryzhuk.Assistant.Tests/Security/Secrets/FreeChannelGuardTests.cs`,
  `tests/Ryzhuk.Assistant.Tests/Mcp/McpPlaceholderRefusalTests.cs`

**Interfaces:**
- Consumes: `ISecretInjector`, `SecretUseRequest`, `SecretUseOutcome`, `SecretPlaceholder.ContainsAny` (INJ1, INJ3); P1 `ITrustContextAccessor`, `TrustDefaults.L1Lifetime`.
  Test: `RunnerHost.Create(script, requests, extraServices)` e `ScriptedChat` di `tests/Ryzhuk.Assistant.Tests/Missions/MissionRunnerTestHost.cs`.
- Produces:
```csharp
public sealed class MissionTrustContextCache(TimeProvider time) {   // solo memoria; TTL = TrustDefaults.L1Lifetime (8 h); max 256 voci, la più vecchia esce
    public void Capture(string missionId, TrustContext? context);    // null → niente voce (→ Sconosciuto)
    public TrustContext? Get(string missionId);                       // scaduto → null
}
public static class FreeChannelGuard {
    public const string ReasonCode = "placeholder_in_free_channel";
    public static bool Violates(string toolName, string argumentsJson);   // true se un argomento contiene un segnaposto, salvo secret.http_request
}
```
Strumento `secret.http_request(method, url, headers?, body?, content_type?, purpose)`. Costruisce `SecretHttpRequest` e chiama `SendAsync`
con `Actor = "mission:{id}"` e `Trust = trustContexts.Get(id)`. Risposta al modello:
- `Sent`: JSON con `status`, le intestazioni ammesse e il corpo mascherato;
- `NeedsApproval`: testo fisso `"in attesa di approvazione dell'owner"` più il tipo di decisione;
- `Refused`: il solo codice.

Senza iniettore registrato la risposta è `"secret_injector_unavailable"`. La guardia dei canali liberi vale per `fs.write`, `fs.edit`,
`shell.run`, gli altri strumenti e MCP (Telegram, cloud e terzi sono canali liberi, §9.2).

- [ ] **Step 1: Write failing tests.**
  - `MissionSecretToolTests` (`RunnerHost` con `ScriptedChat` che al turno 1 chiama `secret.http_request` con `⟦segreto:S-…⟧` nell'intestazione
    `Authorization`, iniettore finto che fa eco):
    - `Tool_ValueNeverInModelRequests`: in `requests` c'è il segnaposto, mai il canarino (VO-14);
    - `Tool_UsesCapturedTrustContext` (la cache restituisce il contesto dato dall'accessor finto, ottenuto dalla test support di P1;
      dopo `Advance(8 h + 1 s)` → `Trust == null`);
    - `ApproveRoute_RecapturesContext` (`ResumeAsync` dopo `/missions/{id}/approve` sostituisce il contesto con quello della richiesta di
      approvazione; nella cache c'è solo il contesto, mai una decisione).
    - `ShellRunWithPlaceholder_Refused` (`placeholder_in_free_channel`, nessun processo avviato);
    - `FsWriteWithPlaceholder_Refused`;
    - `Selector_SecretKeyword_OffersTool`.
  - `FreeChannelGuardTests`: `LookalikeInShellArgs_Violates`; `SecretToolItself_DoesNotViolate`.
  - `McpPlaceholderRefusalTests`: `CallTool_ArgumentWithPlaceholder_RefusedBeforeClient` (client finto mai chiamato).
- [ ] **Step 2: Run** `-Stage build`, poi `-Filter "FullyQualifiedName~MissionSecretTool|FullyQualifiedName~FreeChannelGuard|FullyQualifiedName~McpPlaceholderRefusal"` → FAIL.
- [ ] **Step 3: Implement** le modifiche sopra. La guardia lavora sul JSON grezzo degli argomenti, prima del parsing di ogni caso. Il rifiuto
  passa da `_redaction.Text` come gli altri esiti (:536).
- [ ] **Step 4: Run** lo stesso filtro, poi `FullyQualifiedName~MissionRunner` e `FullyQualifiedName~McpServerRegistry` → PASS.
- [ ] **Step 5: Commit** `Route secret use through one mission tool and refuse placeholders elsewhere (INJ4)`.

## Task 5: INJ5 — Guardie in uscita, allarme rosso, test 0-leak

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Secrets/SecretLeakGuardChatClient.cs`
- Create: `src/Ryzhuk.Assistant.Core/Security/Secrets/SecretInjectionServiceCollectionExtensions.cs` (`AddSecretInjector()`)
- Modify:
  - `src/Ryzhuk.Assistant.Core/DependencyInjection.cs`: `services.AddSecretInjector()` dopo `AddTrust()` (vicino a :243). `AddSecretInjector`
    registra la singleton `StoredSecretRedaction` (`SecretAwareRedaction.Create`), che il contenitore passa ad `AuditLedger` (:84),
    `MissionStore` (:318) e `MissionRunner` (:338).
  - `src/Ryzhuk.Assistant.Core/Chat/ChatServiceCollectionExtensions.cs` (:33-35: `IChatClient` avvolto nella guardia).
  - `src/Ryzhuk.Assistant.Core/Missions/MissionRunner.cs` (:403: `new SecretLeakGuardChatClient(new RyzhukOsChatClient(_adapter), …)`).
  - `src/Ryzhuk.Assistant.Core/Executors/ExecutionService.cs` (`SecretScan` :893-911: anche `masker.ContainsLive` sul pacchetto → rifiuto).
  - `src/Ryzhuk.Assistant.Core/Chat/ChatService.cs` (`CleanText` :1050-1060: `masker.Mask`).
  - `src/Ryzhuk.Assistant.Core/Runtime/AssistantEventBus.cs` (`Publish` :102: maschera il payload serializzato).
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Secrets/SecretLeakGuardChatClientTests.cs`, `.../Secrets/SecretZeroLeakTests.cs` (`[Trait("Category","Slow")]`),
  `.../Secrets/SecretAuditScanTests.cs`, `.../Secrets/SecretInjectionRegistrationTests.cs`

**Interfaces:**
- Consumes: tutto quanto prodotto sopra; P1 `IRedAlarm.Raise(RedAlarmReason.InjectorBypassed, string)`, `AddTrust()`.
- Produces:
```csharp
public sealed class SecretLeakGuardChatClient(IChatClient inner, SecretMasker masker, IRedAlarm alarm, AuditLedger audit) : DelegatingChatClient(inner) {
    // GetResponseAsync / GetStreamingResponseAsync: se un messaggio (testo, argomenti o risultati di strumento) contiene un valore vivo, la chiamata
    // non parte: InvalidOperationException("secret_in_model_context"), Raise(InjectorBypassed, "value_in_model_context"), audit secret.suspicion
}
public static class SecretInjectionServiceCollectionExtensions {
    public static IServiceCollection AddSecretInjector(this IServiceCollection services);
    // TryAdd ISecretVaultReader → UnavailableSecretVaultReader (P4 lo sostituisce); singleton SecretFingerprintRegistry, SecretMasker, ISecretInjector,
    // ISecretHttpTransport, MissionTrustContextCache; StoredSecretRedaction = SecretAwareRedaction.Create(masker)
}
```

- [ ] **Step 1: Write failing tests.**
  - `SecretLeakGuardChatClientTests`:
    - `ValueInUserMessage_CallBlockedAndRedAlarm` (`IRedAlarm` finto: una chiamata con `InjectorBypassed`; client interno mai chiamato);
    - `ValueBase64InToolResult_Blocked`;
    - `PlaceholderOnly_PassesThrough`;
    - `Streaming_ValueInMessage_Blocked`.
  - `SecretZeroLeakTests` (Slow, come MU-28, in stile `SecretsNeverLeakTests`), con 50 canarini registrati e i loro abbinamenti in `FakeSecretVaultReader`:
    - una missione `RunnerHost` con `ScriptedChat` che usa 10 voci su un server finto che fa eco grezza, base64 e URL;
    - poi si leggono `requests` (il contesto del modello), `AuditLedger.ReadAll()`, lo store delle missioni, gli eventi del bus e
      `ExecutionService.SecretScan` su un pacchetto che contiene un canarino;
    - `ZeroLeak_FiftyCanaries_NoneInModelAuditStoreOrEvents`: 0 occorrenze di ogni canarino e delle sue varianti (VO-14);
    - `CloudPackageWithCanary_Refused`.
  - `SecretAuditScanTests`: `HundredRandomEvents_NoVaultValue`. Seme fisso; 100 eventi scelti a caso fra uso riuscito, dominio sbagliato,
    metodo sbagliato, decisione «approvazione», caveau assente, eco mascherata e segnaposto in canale libero. Poi
    `masker.ContainsLive(record.Detail + record.Reason) == false` per ogni record, ed esiste almeno un record per ogni tipo
    `secret.use`, `secret.masked` e `secret.suspicion` (VO-17).
  - `SecretInjectionRegistrationTests`:
    - `AddSecretInjector_DefaultVaultIsUnavailable`;
    - `AuditLedgerAndMissionStore_ReceiveSecretAwareRedaction` (un canarino registrato e scritto via `AuditLedger.Write` si rilegge come segnaposto);
    - `ChatClient_IsWrappedByLeakGuard`.
- [ ] **Step 2: Run** `-Stage build`, poi `-Filter "FullyQualifiedName~Security.Secrets"` → FAIL.
- [ ] **Step 3: Implement** le firme sopra e gli agganci elencati. Gli agganci vanno sui punti esistenti; non si crea un percorso parallelo.
- [ ] **Step 4: Run** `-Filter "FullyQualifiedName~Security.Secrets"`, `FullyQualifiedName~SecretsNeverLeak`, `FullyQualifiedName~ChatService`,
  `FullyQualifiedName~ExecutionService` → PASS; poi il gate completo `powershell -NoProfile -File scripts/verify.ps1` → verde.
- [ ] **Step 5: Commit** `Guard model context and every egress against vault values, add zero-leak tests (INJ5)`.

---

## Dopo l'ultimo task

- Gate completo verde su Windows, con la riga di riepilogo citata nel rapporto.
- In produzione il caveau resta `UnavailableSecretVaultReader` finché P4 non registra il suo `ISecretVaultReader`, quindi ogni uso è rifiutato
  con `vault_unavailable`. Il valore della modalità `Shadow` di P1 non cambia nulla qui: la decisione della zona per i segreti vale sempre.
- La creazione di un abbinamento (`ZoneOperation.CreateBinding`, L3 A+B a Casa, ecc.) è di P4, perché sta nella scheda del caveau. Qui si legge soltanto.

## Richieste a P1

> **Allineamento a P1 finale (2026-11-01, `8cc8617d`) — aperto, non deciso qui.** P1 approvato non ha `TrustContext` né
> `ITrustContextAccessor`: `Authorize(string zone, ZoneOperation op, AuthorizationContext ctx)` prende sessione e posto solo da
> `ITrustRequestContext` (fuori da una richiesta HTTP: `Sconosciuto`, effimera) e il motore espone `Peek(sessionKey)`,
> `SecurityEpoch` e `DuressEpoch`. `SecretUseRequest.Trust`, `MissionTrustContextCache` e la riautorizzazione all'esecuzione
> restano quelli di questo piano finché il coordinatore non decide; `RiskSignalKind.SecretMisuse` e `TrustTestDecisions` non
> sono in P1.

1. **`RiskSignalKind.SecretMisuse`** in `ITrustEngine.ApplySignal`. Con 3 `secret.suspicion` in 10 minuti nella stessa sessione, la sessione
   va a L0 e parte `ITrustAlertSink.Raise(new TrustAlert(TrustAlertKind.Suspicion, "secret_misuse", …))`. Oggi l'iniettore si limita a scrivere in audit.
2. **Confermare** che `ITrustContextAccessor.Current` (Task 10 di P1) si legge in Core dentro una richiesta HTTP e restituisce `null` fuori,
   ad esempio nel thread della coda missioni. `MissionTrustContextCache` lo cattura in `MissionService.CreateAsync`/`ResumeAsync`.
3. **`IRedAlarm.Current != LockdownKind.None`** deve già far rispondere ad `Authorize` qualcosa di diverso da `Allowed` per `accounts/Use`.
   Se P1 non lo garantisce, l'iniettore aggiunge un controllo esplicito con il codice `lockdown`.
4. **Fabbrica di decisioni per i test.** Con i costruttori `internal`, `TrustTestSupport` deve esporre `TrustTestDecisions.Decided(ZoneDecision,
   TrustEnforcement)` e `TrustTestContexts.For(Place)`, oppure `InternalsVisibleTo` verso l'assembly dei test. Il codice di prodotto di P5 non li usa.

## Richieste a P4

- Implementare `ISecretVaultReader` sul canale locale dell'archivista (§8.2, MU-97) e sostituire la registrazione predefinita.
- Allo sblocco del caveau, `SecretFingerprintRegistry.Register` per ogni valore; alla cancellazione o al cambio di una voce, `Forget`.
  Lo sblocco va in audit (`vault.unlock`, VO-17 «sblocco»).
- Registrare la sonda `ITrustComponentProbe` per `TrustComponent.Vault` e la creazione degli abbinamenti (`CreateBinding`).

## Self-review

1. **Copertura della spec.**
   - VO-14 → T3 (`Send_BoundDomain_…`), T4 (`Tool_ValueNeverInModelRequests`), T5 (`ZeroLeak_…`, guardia sul modello);
   - VO-15 → T1 (matcher), T3 (`Send_OtherDomain_RefusedAndAudited`);
   - VO-16 → T2 (varianti), T3 (`Send_EchoBase64AndUrlEncoded_…`);
   - VO-17 → T3 (audit per esito), T5 (`HundredRandomEvents_NoVaultValue`); lo sblocco è di P4.
   - Le altre parti della spec: §9.2 passo 1 in T4, passo 2 in T1 e T3, passo 3 in T2 e T3, passo 4 in T3. §11 «iniettore aggirato» in T5.
     La colonna Usa di §7.2 in T3, tramite `IZoneAuthorizer`. MU-28 in T5.
2. **Passi.** Ogni passo di test nomina il test e i valori; ogni passo di codice nomina file, firme e punti di aggancio con file:riga.
3. **Tipi.** `SecretPlaceholder`, `SecretBinding`, `SecretCard`, `SecretValueLease`, `SecretHttpRequest`, `SecretUseRequest`/`SecretUseOutcome`,
   `SecretMasker`/`MaskResult` hanno lo stesso nome in tutti i task. I tipi di P1 sono quelli del suo Task 5 e Task 9.
4. **Review Focus.** Le cinque righe hanno il loro test in T1, T2 e T3.
5. **Proporzione.** Firme, codici di motivo e nomi di test; nessun corpo, salvo l'ordine dei controlli di `SendAsync`, che le firme da sole non determinano.

## Decisioni prese dove la spec lascia spazio

- **Dove gira l'iniettore.** Nel processo dell'host, come codice di prodotto. Il valore lo dà il caveau (P4, processo archivista) per un
  solo abbinamento, come lease che si azzera subito. Nessun modello è nel percorso.
- **Fase 1 solo HTTP.** Il prodotto oggi non ha una sessione browser. I campi del browser di §9.2 sono un task successivo, che usa lo stesso
  `SecretBindingMatcher` con `SecretSlotKind` esteso.
- **Cookie di sessione scartati.** Un login che restituisce un cookie non lo passa al modello. I flussi con sessione sono una fase successiva,
  con un deposito di cookie dentro l'esecutore.
- **Soglia di 8 caratteri.** Sotto gli 8 caratteri il mascheramento sicuro è impossibile, quindi il valore non si inietta.
- **Decisione anche in `Shadow`.** Allineata alla revisione di P1, dove `Shadow` vale solo per `ControlPlaneGate`. `NeedsApproval` non apre il caveau.
- **Riautorizzazione all'esecuzione.** La cache delle missioni conserva solo il `TrustContext` (chiave di sessione e prove). Il motore
  ricalcola il livello a ogni invio, quindi una sessione scaduta dopo l'approvazione dà di nuovo una richiesta di prova.
- **Contesto di fiducia delle missioni.** Si cattura alla creazione o alla ripresa e vale al massimo 8 h (L1). Senza contesto il posto è
  Sconosciuto, cioè approvazione dal telefono a ogni uso.
- **Un solo canale.** Il modello raggiunge l'iniettore solo con `secret.http_request`. Un segnaposto altrove, compresi MCP, Telegram e cloud,
  è un rifiuto, e un valore vivo nel contesto del modello fa scattare l'allarme rosso.
- **Fase 2** (mandati, carte virtuali, esche): solo l'interfaccia `ISecretUseKind`; `RedAlarmReason.DecoyUsed` resta a P4 e alla fase 2.

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-01 | Carlo (subagente) | Prima stesura del sotto-piano 5 di 5 dalla spec approvata; in attesa di revisione. |
| 2026-11-01 | Carlo (coordinatore) | Nota di allineamento a P1 approvato (`8cc8617d`) in «Richieste a P1»: `TrustContext`/`ITrustContextAccessor` non esistono in P1 finale; conflitto aperto, firme invariate. |
