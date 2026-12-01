# Verifica dell'owner, sotto-piano 3 di 5: fattore A, il telefono — Implementation Plan

| Data | Stato | Autore |
|---|---|---|
| 2026-11-01 | proposta | Carlo (coordinatore), stesura di un subagente |

> **For agentic workers:** REQUIRED SUB-SKILL: use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans
> to run this plan task by task. Every task is one run: brief from this file with `docs/process/briefs/` + `scripts/context-pack.ps1`,
> `scripts/lint-brief.ps1` must print `BRIEF OK`, reviewer from `scripts/pick-reviewer.ps1`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Dare al motore di fiducia il fattore A: una chiave ECDSA P-256 nel Keystore del telefono, usabile solo con l'impronta, la cui
attestazione e il cui verdetto Play Integrity si verificano sul PC, e che firma il testo esatto dell'operazione mostrato sul telefono
(VO-04). Con A arrivano l'abbinamento del telefono, l'approvazione dal telefono per le richieste da «sconosciuto» e la prova di posto «fuori».

**Spec:** `docs/superpowers/specs/2026-11-01-verifica-owner-design.md` (approvata il 2026-11-01): §4 riga A, §5 «Fuori», §6.2 (Play Integrity,
dispositivo nuovo), §6.3, §7.2 («approvazione dal telefono»), §10 (aggiungere un dispositivo), §11 (perdita), §12 riga «App Android», §13 VO-04
(e la parte A di VO-01, VO-22, VO-23).
**Consuma:** `docs/superpowers/plans/2026-11-01-verifica-owner-p1-motore.md` (P1), tipi in `Ryzhuk.Assistant.Core.Security.Trust` con i nomi esatti di P1.

**Architecture:** Lato PC, il namespace nuovo `Ryzhuk.Assistant.Core.Security.Trust.Phone` (cartella `src/Ryzhuk.Assistant.Core/Security/Trust/Phone/`,
sotto `Security.Trust` così il test NetArchTest di TRUST1 `NoFactorTypeOutsideTheCatalog` resta verde) contiene: verifica dell'attestazione
Android, politica Play Integrity, registro del telefono (`<data>/trust/phone.db`), abbinamento, `PhoneFactorVerifier : IFactorVerifier` e la
casella delle approvazioni. Il telefono ha **due chiavi** generate insieme e attestate con lo stesso nonce: la **chiave del fattore**
(impronta a ogni uso, firma solo `TrustCanonical.ChallengeDigest`) e la **chiave del dispositivo** (senza impronta, firma le richieste HTTP
del telefono e prova il possesso per `PlaceSignal.PhoneSignatureVerified`). Le route del telefono stanno sotto `/v1/assistant/phone/device/`,
senza bearer, autenticate dalla firma del dispositivo. Il posto lo risolve **solo il motore** di P1 dagli `IPlaceEvidenceProvider` registrati:
P3 ne aggiunge tre (`PhonePlaceEvidenceProvider`, uno per `Signal`) e non passa mai `Place` o `PlaceSignal` come campo; il verificatore
restituisce solo `FactorVerification`, la prova d'operazione (una cumulativa per `ChallengeId`) la tiene e la confronta il motore. Lato Android, un pacchetto `com.ryzhukai.localpersonalai.trust` con un nucleo Kotlin
puro (testato su JVM, vettori condivisi con il C#) e adattatori sottili per Keystore, `BiometricPrompt` e Play Integrity.

**Tech Stack:** .NET 10 / C#: BCL `System.Security.Cryptography` (`ECDsa`, `X509Chain` con `CustomRootTrust`, `RSA` per il JWT del service
account), `System.Formats.Asn1` (`AsnReader`) per l'estensione di attestazione, `Microsoft.Data.Sqlite`, `LocalSecretBox`, xUnit, NetArchTest;
nessun NuGet nuovo. Android (`android/localpersonalai`, AGP 8.7.3, Kotlin 2.0.21, minSdk 26, compileSdk 35, Gradle 8.10.2, JDK 17): nuove
dipendenze `androidx.biometric:biometric:1.1.0`, `com.google.android.play:integrity` (ultima stabile su Google Maven al momento del task,
versione esatta nel brief), `com.google.android.gms:play-services-code-scanner` (idem), test `junit:junit:4.13.2` e `org.json:json:20240303`.

---

## Global Constraints

- Tutte le regole di P1 «Global Constraints» valgono qui: gate, `TimeProvider`, audit senza testo né segreti, fail closed, revisore
  **`revisore-sicurezza`** per ogni task (confermarlo con `powershell -NoProfile -File scripts/pick-reviewer.ps1`, citarne l'ultima riga).
- C#: ciclo `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi `... -Stage test -NoRestore -Filter "FullyQualifiedName~<Class>"`;
  test con Kestrel `[Trait("Category","Slow")]`; simboli con `powershell -NoProfile -File scripts/ref.ps1 <Symbol>`.
- Android: il modulo usa **Gradle 8.10.2 senza wrapper** (`.github/workflows/localpersonalai-android.yml`: `gradle assembleDebug` in
  `android/localpersonalai`). Verifica locale: `gradle -p android/localpersonalai testDebugUnitTest` e `gradle -p android/localpersonalai assembleDebug`
  con Gradle 8.10.2, JDK 17 (`C:\Program Files\Microsoft\jdk-17.0.20.101-hotspot`) e `ANDROID_HOME` già impostati. **Mai** lanciare la
  workflow GitHub (DEC-033): la lancia solo l'owner a mano.
- **Prerequisito Android:** il modulo è congelato (DEC-040, ADR-065, `android/README.md`). PHONE6-8 partono solo quando l'owner lo riapre
  per questa spec (§12 la cita); il coordinatore lo chiede e lo registra prima del brief di PHONE6.
- ECDSA P-256 con SHA-256, firme DER (`DSASignatureFormat.Rfc3279DerSequence`); nonce da 32 byte da `RandomNumberGenerator`; nessuna
  crittografia scritta a mano (§15).
- Telegram non è mai un fattore: nessun codice di P3 accetta una prova arrivata da Telegram; gli avvisi verso Telegram non contengono
  il testo dell'operazione.
- Nome del pacchetto: `com.ryzhukai.localpersonalai`. Testo mostrato sul telefono = `ProofChallenge.TransactionText` byte per byte.
- Diff per task ≤ ~450 righe, test compresi.

## Review Focus

1. **Bombardamento di richieste** (un estraneo da Telegram chiede 50 approvazioni sperando in un tocco distratto): al massimo 3 in attesa,
   le altre 429 `phone_inbox_full`; ognuna chiede la scelta del codice a 2 cifre visto sul dispositivo che chiede (number matching).
   Test in Task 4: `Inbox_FourthRequest_IsRefused`; Task 7: `ApprovalOrchestrator_WrongCodeChoice_NeverSigns`.
2. **Telefono ripristinato, impronta nuova o app reinstallata**: la chiave del fattore è invalidata dal Keystore, le firme non arrivano più;
   il PC non deve accettare una chiave nuova senza un nuovo abbinamento. Test in Task 5: `Proof_FromKeyNotInRegistry_IsRejected`.
3. **Attestazione di una chiave software o con boot sbloccato** (emulatore, telefono rootato, catena con radice non Google): abbinamento rifiutato.
   Test in Task 1: `SoftwareSecurityLevel_IsRejected`, `UnverifiedBoot_IsRejected`, `ChainToOtherRoot_IsRejected`, `RevokedSerial_IsRejected`.
4. **Servizi Google non raggiungibili** (rete, credenziale assente, quota): A risponde `Unavailable`, non `Rejected` (non conta per l'allarme
   rosso, non abbassa il livello), e il posto non diventa «fuori». Test in Task 2: `DecoderUnavailable_IsUnavailableNotRejected`; Task 5:
   `IntegrityUnavailable_GivesUnavailable`.
5. **Richiesta del telefono rigiocata o fuori orario** (stessa firma del dispositivo rimandata, orologio del telefono sballato di 10 minuti):
   rifiutata con 401 senza dettagli. Test in Task 5 (Api, Task 5 è il proprietario): `DeviceRequest_ReplayedNonce_401`, `DeviceRequest_ClockSkew3Min_401`.

## Task DAG

| Task | ID | DependsOn | Diff stimato | VO |
|---|---|---|---|---|
| 1 | PHONE1 — verifica dell'attestazione Android | TRUST1 | ~420 | 04 (base) |
| 2 | PHONE2 — Play Integrity: politica e decoder | TRUST1 | ~380 | 01 (segnale), 04 |
| 3 | PHONE3 — registro del telefono e abbinamento | PHONE1, PHONE2, TRUST9 | ~420 | 22 (A) |
| 4 | PHONE4 — `PhoneFactorVerifier`, vettori, casella delle approvazioni | PHONE3, TRUST3 | ~420 | 04, 23 |
| 5 | PHONE5 — route del telefono, firma del dispositivo, posto «fuori», DI | PHONE4, TRUST10 | ~440 | 02, 23 |
| 6 | PHONE6 — Android: build e test locali, nucleo Kotlin con i vettori | PHONE4 + riapertura | ~350 | 04 |
| 7 | PHONE7 — Android: chiavi, impronta, Play Integrity, orchestratori | PHONE6 | ~430 | 04 |
| 8 | PHONE8 — Android: client, abbinamento, schermata di approvazione | PHONE7, PHONE5 | ~420 | 04, 23 |

PHONE1 e PHONE2 vanno in parallelo; PHONE6 può partire appena esiste il file dei vettori (PHONE4). File condiviso:
`PhoneTrustServiceCollectionExtensions.cs` lo crea PHONE3, PHONE4 e PHONE5 aggiungono righe sotto un proprio commento.

---

## Task 1: PHONE1 — Verifica dell'attestazione Android

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/Phone/AndroidKeyAttestation.cs` (parser + verifica), `.../Phone/AttestationRoots.cs`,
  `.../Phone/AttestationStatusSource.cs`, `.../Phone/google-attestation-roots.pem` (risorsa incorporata)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/Phone/AndroidKeyAttestationTests.cs`, `.../Phone/AttestationTestCerts.cs` (catene sintetiche)

**Interfaces:**
- Consumes: niente di P1 oltre a `TimeProvider`.
- Produces:
```csharp
namespace Ryzhuk.Assistant.Core.Security.Trust.Phone;
public enum AttestationLevel { Software = 0, TrustedEnvironment = 1, StrongBox = 2 }
public enum PhoneKeyRole { Factor, Device }
public sealed record AttestedKey(PhoneKeyRole Role, byte[] SubjectPublicKeyInfo, AttestationLevel Level, bool StrongBox, string PackageName,
    IReadOnlyList<string> AppSigningCertSha256, byte[] VerifiedBootKey, int OsPatchLevel, IReadOnlyList<string> ChainSerialsHex);
public sealed record AttestationVerdict(bool Ok, string Code, AttestedKey? Key);        // Code: "ok" o "attestation_<motivo>"
public interface IAttestationStatusSource { ValueTask<IReadOnlySet<string>?> RevokedSerialsAsync(CancellationToken ct); }  // null = non raggiungibile
public sealed class GoogleAttestationStatusSource(IHttpClientFactory http) : IAttestationStatusSource;  // GET https://android.googleapis.com/attestation/status
public sealed class AndroidKeyAttestationVerifier(IReadOnlyList<X509Certificate2> roots, IAttestationStatusSource status, TimeProvider time) {
    public static AndroidKeyAttestationVerifier Production(IAttestationStatusSource status, TimeProvider time);   // radici incorporate
    public ValueTask<AttestationVerdict> VerifyAsync(IReadOnlyList<byte[]> chainDer, PhoneKeyRole role, ReadOnlyMemory<byte> expectedChallenge,
        string expectedPackage, CancellationToken ct);
}
```
Regole (estensione `1.3.6.1.4.1.11129.2.1.17`, `KeyDescription`, letta con `AsnReader` in modo DER rigoroso):
- **Catena:** foglia → radice con `X509ChainTrustMode.CustomRootTrust`, solo le radici pinnate, `RevocationMode = NoCheck`, ora da `TimeProvider`;
  ogni seriale della catena assente dalla lista di stato Google (`REVOKED` o `SUSPENDED` → `attestation_revoked`); lista non raggiungibile →
  `attestation_status_unavailable`. Massimo 6 certificati, ognuno ≤ 8 KiB.
- **Radici:** tutte quelle pubblicate su `https://developer.android.com/privacy-and-security/security-key-attestation#root_certificate` alla data
  del task, copiate nel `.pem` con URL e data in un commento; nessuna radice di test nel codice di produzione.
- **Campi** (`hardwareEnforced`, mai `softwareEnforced`, tranne `attestationApplicationId` che Android mette lì): `attestationChallenge` uguale
  byte per byte (confronto a tempo costante); `attestationSecurityLevel` e `keyMintSecurityLevel` ≥ `TrustedEnvironment`; `algorithm` EC (3),
  `ecCurve` P_256 (1), `purpose` solo SIGN (2), `origin` GENERATED (0); `rootOfTrust.deviceLocked == true` e `verifiedBootState` Verified (0);
  `attestationApplicationId.packageName == expectedPackage`. **Solo `Factor`:** `noAuthRequired` assente, `userAuthType == 2` (solo impronta
  forte), `authTimeout` assente (impronta a ogni uso), `unlockedDeviceRequired` presente. **Solo `Device`:** `noAuthRequired` presente.
- Un campo duplicato, un tag sconosciuto dentro `rootOfTrust`, una lunghezza non DER → `attestation_malformed`.

- [ ] **Step 1: Write the failing tests** in `AndroidKeyAttestationTests` (catene sintetiche da `CertificateRequest` + `AsnWriter`, radice di
  test passata al costruttore, stato finto): `ValidFactorChain_IsOk` (`Key.Level == TrustedEnvironment`, `StrongBox == false`);
  `StrongBoxChain_ReportsStrongBox`; `WrongChallenge_IsRejected`; `SoftwareSecurityLevel_IsRejected`; `UnverifiedBoot_IsRejected`;
  `DeviceUnlockedBootloader_IsRejected`; `ChainToOtherRoot_IsRejected`; `RevokedSerial_IsRejected`; `StatusUnavailable_IsRejectedWithCode`;
  `FactorKeyWithoutUserAuth_IsRejected`; `FactorKeyWithAuthTimeout_IsRejected`; `FactorKeyWithPasswordAuthType_IsRejected` (`userAuthType == 3`);
  `DeviceKeyWithUserAuth_IsRejected`; `OtherPackage_IsRejected`; `DuplicateTag_IsMalformed`; `SevenCertificates_IsRejected`.
  `ProductionRoots_LoadAndAreSelfSigned` (la risorsa contiene ≥ 1 radice, ognuna autofirmata).
- [ ] **Step 2: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~AndroidKeyAttestationTests"` → FAIL.
- [ ] **Step 3: Implement** i file sopra; `GoogleAttestationStatusSource` usa il client con nome `trust-google` (Task 2), timeout 10 s.
- [ ] **Step 4: Run** lo stesso filtro → PASS.
- [ ] **Step 5: Commit** `Add Android key attestation verification with pinned Google roots (PHONE1)`.

## Task 2: PHONE2 — Play Integrity: politica e decoder

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/Phone/PlayIntegrity.cs` (politica, decoder, credenziale), `.../Phone/TrustGoogleHttp.cs`
- Modify: `src/Ryzhuk.Assistant.Core/Storage/AssistantDataPaths.cs` (proprietà nuove vicino a quelle di TRUST2)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/Phone/PlayIntegrityPolicyTests.cs`, `.../Phone/GooglePlayIntegrityDecoderTests.cs`

**Interfaces:**
- Consumes: `LocalSecretBox`, `AssistantDataPaths`.
- Produces:
```csharp
// AssistantDataPaths
public string TrustPhoneDatabasePath { get; }             // <root>/trust/phone.db
public string TrustPlayIntegrityCredentialPath { get; }   // <root>/trust/play-integrity-sa.bin (LocalSecretBox)

public sealed record IntegrityExpectation(string PackageName, string RequestHash, IReadOnlyList<string> AppSigningCertSha256);
public enum IntegrityStatus { Ok, Failed, Unavailable }
public sealed record IntegrityResult(IntegrityStatus Status, string Code, bool StrongIntegrity);
public interface IPlayIntegrityDecoder { ValueTask<string?> DecodeAsync(string packageName, string token, CancellationToken ct); }  // JSON del verdetto; null = non disponibile
public interface IPlayIntegrityCredential { bool TryGet(out PlayIntegrityServiceAccount account); void Save(string serviceAccountJson); }
public sealed record PlayIntegrityServiceAccount(string ClientEmail, string PrivateKeyPem, string TokenUri);
public sealed class LocalSecretBoxPlayIntegrityCredential(AssistantDataPaths paths) : IPlayIntegrityCredential;
public sealed class GooglePlayIntegrityDecoder(IHttpClientFactory http, IPlayIntegrityCredential credential, TimeProvider time) : IPlayIntegrityDecoder;
public static class PlayIntegrityPolicy { public static IntegrityResult Evaluate(string? verdictJson, IntegrityExpectation expected, DateTimeOffset now); }
public sealed class PlayIntegrityChecker(IPlayIntegrityDecoder decoder, TimeProvider time) {
    public ValueTask<IntegrityResult> CheckAsync(string token, IntegrityExpectation expected, CancellationToken ct);
}
public static class TrustGoogleHttp { public const string ClientName = "trust-google"; public static IServiceCollection AddTrustGoogleHttp(this IServiceCollection s); }
public static class IntegrityRequestHash { public static string For(ReadOnlySpan<byte> digest); }   // base64url senza padding
```
Regole:
- **Politica** (verdetto della Standard API, `tokenPayloadExternal`): `requestDetails.requestPackageName == PackageName`, `requestHash == RequestHash`
  (tempo costante), `|now - timestampMillis| ≤ 120 s`; `deviceIntegrity.deviceRecognitionVerdict` contiene `MEETS_DEVICE_INTEGRITY`
  (`MEETS_STRONG_INTEGRITY` solo registrato in `StrongIntegrity`); `appIntegrity.appRecognitionVerdict` ∈ {`PLAY_RECOGNIZED`, `UNRECOGNIZED_VERSION`}
  e `certificateSha256Digest` contiene uno dei certificati attesi. JSON `null`, illeggibile o con chiavi duplicate → `Unavailable` se `null`,
  `Failed` (`integrity_malformed`) altrimenti.
- **Decoder:** POST `https://playintegrity.googleapis.com/v1/{packageName}:decodeIntegrityToken` con `{"integrity_token": token}`; token OAuth dal
  flusso JWT bearer del service account (RS256 con `RSA.ImportFromPem`, scope `https://www.googleapis.com/auth/playintegrity`, `aud` = `TokenUri`),
  in cache fino a 60 s prima della scadenza. Credenziale assente, HTTP ≠ 200, timeout 10 s → `null`. Il token del telefono e quello OAuth
  non vanno mai in audit né in log.
- **Client `trust-google`:** un `DelegatingHandler` rifiuta ogni host diverso da `playintegrity.googleapis.com`, `oauth2.googleapis.com`,
  `android.googleapis.com` e ogni schema diverso da `https`.
- **Credenziale:** `Save` accetta solo JSON con `type == "service_account"`, `client_email`, `private_key` (PEM RSA che si importa) e `token_uri`
  `https://oauth2.googleapis.com/token`; ≤ 16 KiB; salvata con `LocalSecretBox` (§8.2: segreto di basso valore, decodifica soltanto).

- [ ] **Step 1: Write the failing tests** in `PlayIntegrityPolicyTests` (JSON di verdetto scritti nel test): `Valid_IsOk`; `Strong_IsRecorded`;
  `OtherRequestHash_Fails` (hash di `"42,90 €"` contro quello di `"42,91 €"`); `OldTimestamp121s_Fails`; `NoDeviceIntegrity_Fails`;
  `UnevaluatedApp_Fails`; `OtherCertificate_Fails`; `OtherPackage_Fails`; `NullVerdict_IsUnavailable`; `DuplicateKeys_IsMalformed`.
- [ ] **Step 2: Write the failing tests** in `GooglePlayIntegrityDecoderTests` (handler HTTP finto): `DecoderUnavailable_IsUnavailableNotRejected`
  (500 → `CheckAsync` dà `Unavailable`); `MissingCredential_ReturnsNull_NoHttpCall`; `OAuthToken_IsCachedUntilExpiry`; `OtherHost_IsRefusedByHandler`;
  `Credential_RejectsNonServiceAccountJson`; `Credential_RoundTrip_FileIsNotPlainText` (il file non contiene `client_email`).
- [ ] **Step 3: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~PlayIntegrityPolicyTests|FullyQualifiedName~GooglePlayIntegrityDecoderTests"` → FAIL.
- [ ] **Step 4: Implement**; **Step 5: Run** lo stesso filtro → PASS.
- [ ] **Step 6: Commit** `Add Play Integrity verdict policy and decoder (PHONE2)`.

## Task 3: PHONE3 — Registro del telefono e abbinamento

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/Phone/PhoneDeviceStore.cs`, `.../Phone/PhonePairingService.cs`,
  `.../Phone/PhoneTrustServiceCollectionExtensions.cs`
- Modify: `src/Ryzhuk.Assistant.Core/DependencyInjection.cs` (una chiamata `services.AddTrustPhone()` subito dopo `AddTrust()` di TRUST9)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/Phone/PhoneDeviceStoreTests.cs`, `.../Phone/PhonePairingServiceTests.cs`

**Interfaces:**
- Consumes: Task 1, Task 2; P1: `IZoneAuthorizer`, `ZoneIds.Rules`, `ZoneOperation.Loosen`, `AuthorizationContext`, `PendingRequest`,
  `ZoneAuthorization`, `ZoneDecision`, `IPendingChangeQueue.RegisterHandler`, `TrustStore.UpdateFactorState`, `ITrustAlertSink`, `AuditLedger`.
- Produces:
```csharp
public enum PhoneDeviceState { Waiting, Active, Replaced, Revoked }
public sealed record PhoneDevice(string DeviceId, string Label, byte[] FactorKeySpki, byte[] DeviceKeySpki, AttestationLevel Level, bool StrongBox,
    string AppSigningCertSha256, int OsPatchLevel, PhoneDeviceState State, DateTimeOffset CreatedAt, DateTimeOffset? ActivatedAt);
public sealed class PhoneDeviceStore(AssistantDataPaths paths, TimeProvider time) {
    public void InsertWaiting(PhoneDevice d); public PhoneDevice? Get(string deviceId); public PhoneDevice? Active();
    public bool TryActivate(string deviceId);          // Waiting→Active e il vecchio Active→Replaced, una transazione
    public bool Revoke(string deviceId);
}
public sealed record PairingOffer(string PairingId, string QrPayload, string Sas, DateTimeOffset ExpiresAt);
public sealed record PairingKeys(IReadOnlyList<byte[]> FactorChain, IReadOnlyList<byte[]> DeviceChain, string IntegrityToken, string Label);
public sealed class PhonePairingService(PhoneDeviceStore devices, AndroidKeyAttestationVerifier attestation, PlayIntegrityChecker integrity,
    IZoneAuthorizer zones, IPendingChangeQueue pending, TrustStore trust, ITrustAlertSink alerts, AuditLedger audit, IOptions<PhoneTrustOptions> options, TimeProvider time) {
    public PairingOffer Start(string baseUrl);                                              // 1 offerta viva; nuova offerta annulla la vecchia
    public ValueTask<string> SubmitKeysAsync(string pairingId, PairingKeys keys, CancellationToken ct);   // ritorna il codice SAS; PhoneTrustException
    public ZoneAuthorization Confirm(string pairingId, string sas, string sessionKey, string? challengeId);   // posto e prova li risolve il motore
}
public sealed class PhoneTrustOptions { public string PackageName { get; set; } = "com.ryzhukai.localpersonalai"; public string CloudProjectNumber { get; set; } = ""; }
public sealed class PhoneTrustException(string code) : Exception(code) { public string Code { get; } = code; }
public static IServiceCollection AddTrustPhone(this IServiceCollection services);
```
Regole:
- **Offerta:** nonce 32 byte, scade in 10 minuti, uso singolo. `QrPayload` = JSON `{v:1, base_url, pairing_id, nonce, cloud_project_number}` (nonce
  base64url); nessun segreto oltre al nonce. Con `CloudProjectNumber` vuoto → `PhoneTrustException("integrity_not_configured")`.
- **Chiavi:** entrambe le catene devono passare il Task 1 con lo stesso nonce (`Factor` e `Device`), avere lo stesso `VerifiedBootKey`, la stessa
  catena sopra la foglia e lo stesso certificato dell'app; il token Play Integrity ha `requestHash = IntegrityRequestHash.For(SHA-256("ryzhuk-pair-v1\n" + pairingId + "\n" + nonce))`
  e passa `PlayIntegrityPolicy` (il certificato atteso è quello dell'attestazione). Il dispositivo entra `Waiting`. `Sas` = 6 cifre da
  `SHA-256("ryzhuk-sas-v1" || factorSpki || deviceSpki || nonce)` (primi 4 byte big-endian mod 10^6, con zeri a sinistra).
- **Conferma** (dal pannello, dopo aver confrontato il codice con quello del telefono): SAS diverso → `pairing_sas_mismatch` e l'offerta muore.
  Poi `zones.Authorize(ZoneIds.Rules, ZoneOperation.Loosen, …)` nella firma aggiornata di P1 (sessione e `challenge_id`, mai posto né prova
  come campo), con testo `"Abbina il telefono <label> (<sas>)"` e `Pending` di tipo
  `"trust.phone.pair"` con `{device_id}`. `Decided` + `Allowed` (o `Mode == Shadow`, audit `trust.shadow`) → `TryActivate` subito;
  `Delayed` → l'handler registrato su `"trust.phone.pair"` attiva all'ora stabilita solo se il dispositivo è ancora `Waiting`.
  All'attivazione: `trust.UpdateFactorState(FactorId.A, s => s with { DeviceId = id })`, audit `trust.phone.paired`, avviso `PendingEnded`
  o `SensitiveAccess`. Un solo telefono `Active`: il nuovo sostituisce il vecchio (`Replaced`).
- Audit `trust.phone.*` con id del dispositivo, livello, StrongBox e patch; mai catene, token o nonce.

- [ ] **Step 1: Write the failing tests** in `PhoneDeviceStoreTests` (radice temporanea): `InsertWaiting_ThenActivate`; `Activate_ReplacesOldActive`;
  `ActivateTwice_SecondFalse`; `Revoked_IsNeverActivated`; `UnknownSchemaVersion_Throws`.
- [ ] **Step 2: Write the failing tests** in `PhonePairingServiceTests` (catene sintetiche di Task 1, verdetti finti, P1 reale con `MutableClock`):
  `Pairing_InShadow_ActivatesAfterConfirm`; `Pairing_InEnforceFromHome_IsDelayedThenActivated` (verificatori finti A+B a Casa → `Delayed`,
  dopo `TickAsync` a +61 min il dispositivo è `Active` se il livello era L3); `OfferExpired_At10Min1s_Rejected`; `OfferUsedTwice_Rejected`;
  `ChainsFromTwoDevices_Rejected` (boot key diversi); `WrongSas_KillsOffer`; `IntegrityHashForOtherPairing_Rejected`;
  `NewPhoneReplacesOld_OldProofsRejected` (con Task 4: il vecchio dispositivo `Replaced` → firma rifiutata; qui `Get(old).State == Replaced`).
- [ ] **Step 3: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~PhoneDeviceStoreTests|FullyQualifiedName~PhonePairingServiceTests"` → FAIL.
- [ ] **Step 4: Implement**; `AddTrustPhone()` registra come singleton i tipi dei Task 1-3 e `AddTrustGoogleHttp()`; opzioni dalla sezione
  `Trust:Phone`. **Step 5: Run** lo stesso filtro → PASS.
- [ ] **Step 6: Commit** `Add phone device registry and attested pairing with SAS confirmation (PHONE3)`.

## Task 4: PHONE4 — `PhoneFactorVerifier`, vettori, casella delle approvazioni

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/Phone/PhoneFactorVerifier.cs`, `.../Phone/PhoneApprovalInbox.cs`, `.../Phone/PhoneIntegrityCache.cs`
- Create: `tests/vectors/phone-trust-v1.json` (vettori condivisi con Kotlin), `tests/Ryzhuk.Assistant.Tests/Security/Trust/Phone/PhoneVectorTests.cs`
- Modify: `.../Phone/PhoneTrustServiceCollectionExtensions.cs` (righe sotto `// PHONE4`)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/Phone/PhoneFactorVerifierTests.cs`, `.../Phone/PhoneApprovalInboxTests.cs`

**Interfaces:**
- Consumes: Task 2-3; P1: `IFactorVerifier`, `FactorId.A`, `FactorProof`, `FactorVerification`, `FactorOutcome`, `ProofChallenge`,
  `TrustCanonical.ChallengeDigest`, `ITrustEngine.IssueChallenge/SubmitProofAsync/ApplySignal`, `RiskSignal`, `RiskSignalKind.IntegrityFailed`,
  `IIdentitySuspicion.Suspect`, `ITrustAlertSink`, `TrustAlertKind.SensitiveAccess`, `TrustDefaults.ChallengeLifetime`.
- Produces:
```csharp
public sealed record PhoneProofPayload(int V, string DeviceId, byte[] Signature, string IntegrityToken) {
    public static bool TryParse(ReadOnlySpan<byte> utf8Json, out PhoneProofPayload? payload);   // v == 1, ≤ 8 KiB, chiavi note e uniche
}
public sealed class PhoneIntegrityCache(TimeProvider time) {               // in memoria
    public void Record(string deviceId, IntegrityStatus status); public bool IsFresh(string deviceId); public bool LastFailed(string deviceId);
}
public sealed class PhoneFactorVerifier(PhoneDeviceStore devices, PlayIntegrityChecker integrity, PhoneIntegrityCache cache,
    IOptions<PhoneTrustOptions> options, AuditLedger audit, TimeProvider time) : IFactorVerifier;    // Factor == FactorId.A
public static class ApprovalCode { public static string For(ReadOnlySpan<byte> digest); }       // 2 cifre
public sealed record PhoneApprovalItem(ProofChallenge Challenge, string ApprovalCode);
public interface IPhoneApprovalInbox {
    PhoneApprovalItem Request(string sessionKey, string transactionText);                 // PhoneTrustException("phone_inbox_full"), ("phone_not_paired")
    IReadOnlyList<PhoneApprovalItem> Pending();                                         // solo non scaduti
    ValueTask<FactorOutcome> ApproveAsync(string challengeId, ReadOnlyMemory<byte> payload, CancellationToken ct);
    bool Deny(string challengeId);
}
public sealed class PhoneApprovalInbox(ITrustEngine engine, IIdentitySuspicion suspicion, PhoneDeviceStore devices, PhoneIntegrityCache cache,
    ITrustAlertSink alerts, AuditLedger audit, TimeProvider time) : IPhoneApprovalInbox;
```
Regole del verificatore (ogni ramo → audit `trust.phone.proof` con esito e codice, mai firma né token):
1. Payload non valido, dispositivo sconosciuto o non `Active` → `Rejected`. `challenge.ExpiresAt <= now` → `Rejected`.
2. `d = TrustCanonical.ChallengeDigest(challenge)`; `ECDsa.ImportSubjectPublicKeyInfo(FactorKeySpki)`, `VerifyData(d, Signature, SHA256, Rfc3279DerSequence)`;
   falsa → `Rejected`. **La firma copre il testo, il nonce, la scadenza e il posto** (VO-04); che il posto della prova sia quello della
   richiesta lo controlla il motore, non P3.
3. Integrità: `CheckAsync(IntegrityToken, new(PackageName, IntegrityRequestHash.For(d), [device.AppSigningCertSha256]))`; `Unavailable` →
   `Unavailable`; `Failed` → `Rejected`; esito in `cache.Record`. Solo dopo i tre controlli → `Verified` con `DeviceId`; `Duress` sempre `false`.

Regole della casella: al massimo **3** voci vive (oltre → `phone_inbox_full`); ogni voce nasce da `engine.IssueChallenge` nella firma aggiornata
di P1 (sessione e testo; il posto lo mette il motore) e ricorda la `sessionKey`; `ApprovalCode` = primi 2 byte big-endian di `d` mod 100, a 2 cifre. All'arrivo: avviso `SensitiveAccess` codice
`phone.approval.requested`, testo fisso «Richiesta di approvazione in attesa sul telefono» (mai il testo dell'operazione). `ApproveAsync` →
`engine.SubmitProofAsync(sessionKey, new FactorProof(FactorId.A, id, payload), ct)` e toglie la voce qualunque sia l'esito; se poi
`cache.LastFailed(deviceId)` → `engine.ApplySignal(sessionKey, new RiskSignal(RiskSignalKind.IntegrityFailed, "play_integrity_failed"))` e
`suspicion.Suspect("phone_integrity_failed", "phone")`. `Deny` → voce tolta, `suspicion.Suspect("phone_denied", "phone")`, audit `trust.phone.denied`.
A conta **una volta per sfida**: la casella non riapre una voce consumata e il motore somma A alla prova cumulativa unica di quel `ChallengeId`.
**Metà A del firmatario delle regole** (Shadow→Enforce, P1): è questo stesso verificatore su una sfida del motore il cui testo contiene il
`BodySha256` delle regole; P3 non aggiunge codice, solo il test `RuleBodyChallenge_SignedByA_IsVerified`.

Vettori (`tests/vectors/phone-trust-v1.json`, generati una volta con `TrustCanonical` e poi fissi): almeno 4 sfide (`"42,90 €"`, `"42,91 €"`,
`"Mostra la password di posta"`, testo con `ä`, `€`, `…`), con `challenge_id`, `nonce_b64url`, `text`, `place` (`Place.ToString()`),
`expires_at_unix`, `digest_hex`, `approval_code`, `request_hash`; una chiave P-256 **solo di test** (`d_hex`, `spki_b64`) con una firma DER
`sig_b64` del primo digest; 2 righe canoniche delle richieste del dispositivo (Task 5) con `canonical_utf8_b64`.

- [ ] **Step 1: Write the failing tests** in `PhoneVectorTests`: `Digests_MatchTrustCanonical`; `ApprovalCodes_Match`; `VectorSignature_Verifies`.
- [ ] **Step 2: Write the failing tests** in `PhoneFactorVerifierTests` (chiave P-256 di test nel registro, verdetto finto): `SignatureFor4290_DoesNotVerifyFor4291`
  (VO-04: firma valida sulla sfida «42,90 €», stessa firma sulla sfida identica con «42,91 €» → `Rejected`); `ValidProof_IsVerifiedWithDeviceId`;
  `SignatureOnOtherNonce_Rejected` (replay su una sfida nuova); `ExpiredChallenge_Rejected`; `Proof_FromKeyNotInRegistry_IsRejected`;
  `ReplacedDevice_Rejected`; `IntegrityUnavailable_GivesUnavailable`; `IntegrityHashOfOtherChallenge_Rejected`; `OversizePayload_Rejected` (8 KiB + 1);
  `PayloadWithUnknownKey_Rejected`; `AuditHasNoSignatureOrToken`.
- [ ] **Step 3: Write the failing tests** in `PhoneApprovalInboxTests` (`TrustEngine` reale di P1, `MutableClock`): `ApproveFromUnknown_GivesOperationProofWithA`
  (VO-23: sessione senza prove di posto, che il motore risolve `Sconosciuto`, chiede `accounts` Reveal; approvazione → la prova del motore ha
  `Factors.Has(FactorId.A)` e `Place == Sconosciuto`); `SameChallengeApprovedTwice_ACountsOnce`; `RuleBodyChallenge_SignedByA_IsVerified`;
  `Inbox_FourthRequest_IsRefused`; `ExpiredItem_NotListed_At2Min1s`; `Deny_RaisesSuspicion`;
  `IntegrityFailure_DropsSessionAndSuspects`; `Alert_DoesNotContainTransactionText`; `NotPaired_Refused`.
- [ ] **Step 4: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~Ryzhuk.Assistant.Tests.Security.Trust.Phone"` → FAIL.
- [ ] **Step 5: Implement**; registra `PhoneFactorVerifier` come `IFactorVerifier` (uno solo per A). **Step 6: Run** lo stesso filtro più
  `FullyQualifiedName~FactorCatalogTests` → PASS.
- [ ] **Step 7: Commit** `Add phone factor verifier, shared vectors and the phone approval inbox (PHONE4)`.

## Task 5: PHONE5 — Route del telefono, firma del dispositivo, posto «fuori», DI

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Api/Endpoints/PhoneEndpoints.cs`, `src/Ryzhuk.Assistant.Api/Trust/PhoneRequestAuthenticator.cs`,
  `src/Ryzhuk.Assistant.Api/Trust/PhonePlaceEvidenceProvider.cs`
- Modify: `src/Ryzhuk.Assistant.Api/Middleware/OwnerBearerAuthMiddleware.cs:23-34` (la sola eccezione del prefisso), `src/Ryzhuk.Assistant.Api/AssistantApiHost.cs`
  (`MapEndpoints`, una riga), `.../Phone/PhoneTrustServiceCollectionExtensions.cs` (righe sotto `// PHONE5`)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/Phone/PhoneEndpointsTests.cs` (`[Trait("Category","Slow")]`, schema di `TrustEndpointsTests`),
  `.../Phone/PhoneRequestAuthenticatorTests.cs`

**Interfaces:**
- Consumes: Task 3-4; P1: `IPlaceEvidenceProvider` (un `Signal`, `Attests(http)`), `PlaceSignal`, `ITrustRequestContext` (solo la sessione), `OwnerRouteKit`.
- Produces:
```csharp
public static class PhoneRequestCanonical { public const string DevicePrefix = "/v1/assistant/phone/device/";
    public static byte[] Build(string method, string pathAndQuery, long unixSeconds, string nonceB64Url, ReadOnlySpan<byte> bodySha256); }
public sealed class PhoneRequestAuthenticator(PhoneDeviceStore devices, TimeProvider time) {
    public bool TryAuthenticate(HttpContext http, ReadOnlySpan<byte> body, out PhoneDevice? device);   // consuma il nonce
    public bool Peek(HttpContext http, out PhoneDevice? device);                                        // per il posto, già autenticato
}
public sealed class PhonePlaceEvidenceProvider(PlaceSignal signal, PhoneRequestAuthenticator auth, PhoneIntegrityCache cache) : IPlaceEvidenceProvider;
```
Firma del dispositivo: intestazioni `X-Ryzhuk-Device`, `X-Ryzhuk-Device-Time` (secondi Unix), `X-Ryzhuk-Device-Nonce` (16 byte base64url),
`X-Ryzhuk-Device-Signature` (DER base64) sopra `Build(...)` = UTF-8 di `"ryzhuk-phone-req-v1\n" + METHOD + "\n" + pathAndQuery + "\n" + time + "\n" + nonce + "\n" + hex(SHA-256(body))`,
con la **chiave del dispositivo**. Finestra ±120 s; nonce ricordati 5 minuti (massimo 4096, oltre → 503 `phone_busy`, mai accettare);
qualunque errore → 401 `{error:"unauthorized"}` uguale per tutti i motivi. Il corpo si legge una volta (≤ 16 KiB) e si passa all'handler.

| Route | Autenticazione | Corpo → risposta |
|---|---|---|
| `POST /v1/assistant/phone/pairing` | bearer (`OwnerRouteKit`) | `{base_url}` → `{pairing_id, qr_payload, expires_at}` |
| `POST /v1/assistant/phone/pairing/{id}/confirm` | bearer | `{sas, challenge_id?}` → `allowed`/`needs_proof`/`delayed`+`pending_id` (serializzazione di TRUST10) |
| `GET /v1/assistant/phone/status` | bearer | `{paired, label, level, strongbox, os_patch, activated_at, integrity_fresh}` |
| `PUT /v1/assistant/phone/integrity-credential` | bearer, `rules` Tighten | JSON del service account → 204; mai eco |
| `POST /v1/assistant/phone/requests` | bearer | `{zone, op, transaction_text}` → `{challenge_id, approval_code, expires_at}` (sessione da `ITrustRequestContext`, posto dal motore) |
| `POST /v1/assistant/phone/device/pairing/{id}/keys` | nonce dell'offerta | `{factor_chain[], device_chain[], integrity_token, label}` → `{sas}` |
| `GET /v1/assistant/phone/device/approvals` | firma del dispositivo | `[{challenge_id, transaction_text, nonce, place, expires_at}]` (`place` = `Place.ToString()`) |
| `POST /v1/assistant/phone/device/approvals/{id}` | firma del dispositivo | `{payload}` (base64 del JSON di Task 4) → `{outcome}` |
| `POST /v1/assistant/phone/device/approvals/{id}/deny` | firma del dispositivo | → 204 |

- **Middleware:** solo i path che iniziano con `PhoneRequestCanonical.DevicePrefix` passano senza bearer e senza cookie; nessun altro cambiamento.
  Le route sotto il prefisso hanno tutte il filtro `PhoneRequestAuthenticator` (tranne `keys`, che verifica il nonce dell'offerta in `SubmitKeysAsync`).
- **Posto:** tre istanze di `PhonePlaceEvidenceProvider`, una per `Signal`; `Attests` dà `PhoneSignatureVerified` solo per una richiesta già autenticata dal filtro
  (marcatore in `HttpContext.Items`), `PhoneIntegrityOk` se `cache.IsFresh(deviceId)` (verdetto `Ok` negli ultimi 30 minuti), `NewDeviceOrNetwork`
  se l'intestazione `X-Ryzhuk-Device` nomina un dispositivo sconosciuto; nessuna istanza attesta altri segnali. Il trasporto dal telefono al PC
  (Tailscale, I-39) non è in questo piano: Kestrel resta su loopback. Il provider lo legge solo il motore.
- **Fine dello stato «solo bearer» per Android:** per P1 un client solo bearer, Android compreso, ha una sessione L0 effimera che non
  condivide livelli. **È questo task a chiuderlo**: una richiesta firmata dalla chiave del dispositivo ha `SessionKey = "phone:" + deviceId`,
  stabile, con i soli livelli e prove di quel telefono, mai condivisi con il pannello o con `bearer`.

- [ ] **Step 1: Write the failing tests** in `PhoneRequestAuthenticatorTests`: `CanonicalRows_MatchVectors` (righe di `phone-trust-v1.json`);
  `ValidSignature_Authenticates`; `DeviceRequest_ReplayedNonce_401`; `DeviceRequest_ClockSkew3Min_401`; `BodyChanged_401`; `FactorKeySignature_IsNotDeviceAuth`
  (firma con la chiave del fattore → rifiutata); `ReplacedDevice_401`; `NonceCacheFull_503NeverAccepts`.
- [ ] **Step 2: Write the failing tests** in `PhoneEndpointsTests` (host di test con radice temporanea, `RYZHUK_ASSISTANT_DATA` mai reale, catene sintetiche):
  `FullFlow_PairApproveFromUnknown` (VO-23: pairing in Shadow, `POST /requests` senza firma del telefono → voce in `GET /device/approvals`,
  approvazione con firma di test → `{outcome:"verified"}`, il `challenge_id` sblocca la richiesta con P1); `DevicePrefix_WithoutSignature_401`;
  `DevicePrefix_IsTheOnlyBearerExemption` (ogni altra route nuova senza bearer → 401); `EveryDeviceRoute_HasAuthenticatorFilter` (metadati di
  `EndpointDataSource`); `SignedPhoneRequest_PlaceIsFuori_OnlyWithFreshIntegrity`; `UnknownDeviceHeader_PlaceIsSconosciuto`;
  `OriginHeaders_DoNotMakeFuori` (VO-02: `X-Ryzhuk-Origin-Channel: phone` senza firma → `sconosciuto`); `BearerOnlyAndroid_IsEphemeralL0`;
  `SignedRequests_HavePhoneSession_NotSharedWithPanel`. Hostile pass: `MalformedJson_400`,
  `OversizeBody_413`, `CrossOriginPost_Refused` (route bearer), `IntegrityCredential_NeverEchoed`, `Responses_NeverContainNonceOfOtherDevice`.
- [ ] **Step 3: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~PhoneRequestAuthenticatorTests|FullyQualifiedName~PhoneEndpointsTests"` → FAIL.
- [ ] **Step 4: Implement**; registra `PhonePlaceEvidenceProvider` come `IPlaceEvidenceProvider` (tre volte, una per `Signal`; P1/TRUST10 non ne registra nessuno)
  e la sorgente della sessione `phone:` (Richiesta a P1 n. 3).
- [ ] **Step 5: Run** lo stesso filtro, `FullyQualifiedName~OwnerBearerAuth` e `FullyQualifiedName~TrustEndpointsTests` → PASS; poi il gate completo
  `powershell -NoProfile -File scripts/verify.ps1` → verde.
- [ ] **Step 6: Commit** `Add phone routes, device request signatures and the phone place evidence (PHONE5)`.

## Task 6: PHONE6 — Android: build e test locali, nucleo Kotlin con i vettori

**Agent:** implementatore-pannello-script (o implementatore-dotnet con il brief Android) · **Reviewer:** revisore-sicurezza
**Prerequisito:** l'owner ha riaperto il modulo Android per questa spec; Gradle 8.10.2 installato fuori dal repo (zip ufficiale da
`services.gradle.org`, cartella in `%LOCALAPPDATA%\Programs`, approvazione dell'owner per il download).

**Files:**
- Modify: `android/localpersonalai/app/build.gradle.kts` (`testImplementation("junit:junit:4.13.2")`, `testImplementation("org.json:json:20240303")`),
  `android/localpersonalai/app/src/main/AndroidManifest.xml:1` (il `\n` letterale dopo `<manifest …>` diventa un a capo)
- Create: `android/localpersonalai/app/src/main/java/com/ryzhukai/localpersonalai/trust/TrustCanonical.kt`, `.../trust/ApprovalText.kt`,
  `.../trust/PhoneRequestCanonical.kt`, `.../trust/PhoneProofPayload.kt`, `.../trust/PairingPayload.kt`
- Test: `android/localpersonalai/app/src/test/java/com/ryzhukai/localpersonalai/trust/TrustVectorsTest.kt`, `.../trust/ApprovalTextTest.kt`

**Interfaces:**
- Consumes: `tests/vectors/phone-trust-v1.json` (Task 4; dal modulo `app` il percorso è `../../../tests/vectors/phone-trust-v1.json`).
- Produces:
```kotlin
package com.ryzhukai.localpersonalai.trust
data class Challenge(val challengeId: String, val text: String, val nonce: ByteArray, val place: String, val expiresAtUnix: Long)
object TrustCanonical { fun challengeDigest(c: Challenge): ByteArray; fun approvalCode(digest: ByteArray): String; fun requestHash(digest: ByteArray): String }
object ApprovalText { fun isDisplayable(text: String): Boolean }       // stesse regole di P1 TRUST3: NFC, niente Cc/Cf, 1..500
object PhoneRequestCanonical { fun build(method: String, pathAndQuery: String, unixSeconds: Long, nonceB64Url: String, bodySha256: ByteArray): ByteArray }
object PhoneProofPayload { fun encode(deviceId: String, signatureDer: ByteArray, integrityToken: String): ByteArray }
data class PairingPayload(val baseUrl: String, val pairingId: String, val nonce: ByteArray, val cloudProjectNumber: Long) {
    companion object { fun parse(text: String): PairingPayload? }      // v == 1, https o host Tailscale; altro → null
}
```
`challengeDigest` riproduce `TrustCanonical.ChallengeDigest` di P1 byte per byte (`"ryzhuk-trust-v1"` + campi con lunghezza a 4 byte
big-endian: id, nonce, UTF-8 del testo, posto, scadenza in secondi). Solo `java.security`/`java.text.Normalizer`, nessuna classe `android.*`.
> **Nota 2026-11-22 (TRUST1, implementato):** codifica fissata nel codice: luogo come nome ASCII (`Casa`, `Fuori`, `Sconosciuto`; `Sconosciuto` = 0), scadenza come stringa decimale dei secondi Unix, testo UTF-8 stretto (un surrogato isolato è un errore). Vettore di prova: id `ch-1`, nonce `0102030405060708`, testo `Pay 42.90 EUR to ACME`, luogo `Casa`, scadenza `1790000000` -> SHA-256 `7e3b4b3d86469a2168e2061d9385078db6901a29b7443eafc96e080b41b523c8` (test `ChallengeDigest_FixedVector_ForThePhoneSide`).

- [ ] **Step 1: Write the failing tests**: `TrustVectorsTest` — `digestsMatchVectors`, `approvalCodesMatch`, `requestHashesMatch`,
  `requestCanonicalMatchesVectors`, `vectorSignatureVerifiesWithJca` (`Signature.getInstance("SHA256withECDSA")`), `digest4290DiffersFrom4291`;
  `ApprovalTextTest` — `rejectsBidiOverride` (U+202E), `rejectsNul`, `rejects501Chars`, `rejectsNonNfc` (`"e\u0301"`), `acceptsEuroAndEllipsis`;
  `PairingPayload.parse` rifiuta `http://` pubblico, `v:2`, nonce di 31 byte.
- [ ] **Step 2: Run** `gradle -p android/localpersonalai testDebugUnitTest` → FAIL (classi assenti). Se `assembleDebug` è già rosso per errori
  esistenti, correggerli in questo task solo se ≤ 150 righe; oltre, fermarsi e riportare.
- [ ] **Step 3: Implement**; **Step 4: Run** `gradle -p android/localpersonalai testDebugUnitTest` e `gradle -p android/localpersonalai assembleDebug` → BUILD SUCCESSFUL.
- [ ] **Step 5: Commit** `Add the Kotlin trust core with vectors shared with the PC (PHONE6)`.

## Task 7: PHONE7 — Android: chiavi, impronta, Play Integrity, orchestratori

**Agent:** come Task 6 · **Reviewer:** revisore-sicurezza

**Files:**
- Modify: `android/localpersonalai/app/build.gradle.kts` (biometric, integrity)
- Create: `.../trust/PhoneKeyPolicy.kt` (puro), `.../trust/KeystorePhoneKeys.kt`, `.../trust/BiometricSigner.kt`, `.../trust/IntegrityTokenSource.kt`,
  `.../trust/ApprovalOrchestrator.kt`, `.../trust/PairingOrchestrator.kt`
- Test: `.../test/.../trust/PhoneKeyPolicyTest.kt`, `.../trust/ApprovalOrchestratorTest.kt`, `.../trust/PairingOrchestratorTest.kt`

**Interfaces:**
- Consumes: Task 6.
- Produces:
```kotlin
data class KeySpecPolicy(val alias: String, val userAuth: Boolean, val biometricStrongOnly: Boolean, val authPerUse: Boolean,
    val invalidatedByEnrollment: Boolean, val unlockedDeviceRequired: Boolean, val preferStrongBox: Boolean, val digest: String)
object PhoneKeyPolicy { val factor: KeySpecPolicy; val device: KeySpecPolicy; const val MIN_SDK_FOR_FACTOR = 30; fun isSupported(sdkInt: Int): Boolean }
interface PhoneKeys { fun generate(nonce: ByteArray): Pair<List<ByteArray>, List<ByteArray>>; fun deviceSign(data: ByteArray): ByteArray; fun deviceId(): String? }
interface FactorSigner { suspend fun signWithBiometric(digest: ByteArray, title: String, text: String): ByteArray? }   // null = annullato
interface IntegrityTokenSource { suspend fun token(requestHash: String): String? }
interface PhoneTrustApi { suspend fun approvals(): List<Challenge>; suspend fun approve(id: String, payload: ByteArray): String; suspend fun deny(id: String)
    suspend fun submitKeys(p: PairingPayload, factorChain: List<ByteArray>, deviceChain: List<ByteArray>, integrity: String, label: String): String }
sealed interface ApprovalOutcome { data class Sent(val outcome: String) : ApprovalOutcome; data class Refused(val code: String) : ApprovalOutcome }
class ApprovalOrchestrator(keys: PhoneKeys, signer: FactorSigner, integrity: IntegrityTokenSource, api: PhoneTrustApi, clock: () -> Long) {
    fun choices(c: Challenge, random: java.util.Random): List<String>       // codice giusto + 2 diversi, ordine casuale
    suspend fun approve(c: Challenge, chosenCode: String): ApprovalOutcome
}
class PairingOrchestrator(keys: PhoneKeys, integrity: IntegrityTokenSource, api: PhoneTrustApi) { suspend fun pair(p: PairingPayload, label: String): String }  // ritorna il SAS da mostrare
```
- `PhoneKeyPolicy.factor`: `userAuth`, `biometricStrongOnly`, `authPerUse`, `invalidatedByEnrollment`, `unlockedDeviceRequired`, `preferStrongBox`
  tutti `true`, `digest = "SHA-256"`; `device`: `userAuth = false`, StrongBox preferito. Il fattore A richiede **Android 11 (API 30)**: sotto,
  l'app non abbina e lo dice.
- `KeystorePhoneKeys` traduce la politica in `KeyGenParameterSpec` (EC `secp256r1`, `PURPOSE_SIGN`, `setUserAuthenticationParameters(0, AUTH_BIOMETRIC_STRONG)`,
  `setInvalidatedByBiometricEnrollment(true)`, `setUnlockedDeviceRequired(true)`, `setAttestationChallenge(nonce)`, `setIsStrongBoxBacked(true)` e
  nuovo tentativo senza StrongBox su `StrongBoxUnavailableException`). `BiometricSigner` usa `BiometricPrompt` con `CryptoObject(Signature)`,
  `setAllowedAuthenticators(BIOMETRIC_STRONG)` e nessun `DEVICE_CREDENTIAL`. `IntegrityTokenSource` usa `StandardIntegrityManager`
  (`prepareIntegrityToken` con il numero di progetto, poi `request(requestHash)`).
- `ApprovalOrchestrator.approve`: rifiuta (senza toccare la chiave) se `!ApprovalText.isDisplayable`, se `clock() >= expiresAtUnix`, se
  `chosenCode != approvalCode(digest)`; poi impronta sul digest calcolato **dal testo che la schermata mostra**, token con `requestHash(digest)`,
  `PhoneProofPayload.encode` e invio.

- [ ] **Step 1: Write the failing tests** (finti per `PhoneKeys`, `FactorSigner`, `IntegrityTokenSource`, `PhoneTrustApi`): `PhoneKeyPolicyTest` —
  `factorKeyIsBiometricPerUseAndInvalidatedOnEnrollment`, `deviceKeyHasNoUserAuth`, `factorNeedsApi30`; `ApprovalOrchestratorTest` —
  `ApprovalOrchestrator_WrongCodeChoice_NeverSigns`, `expiredChallenge_neverSigns`, `hostileText_neverSigns`, `cancelledBiometric_sendsNothing`,
  `signsExactlyTheDisplayedDigest` (il finto riceve il digest del vettore «42,90 €»), `integrityHashIsBoundToDigest`, `choicesAreThreeDistinct`;
  `PairingOrchestratorTest` — `sendsBothChainsAndPairHash`, `nullIntegrity_abortsPairing`.
- [ ] **Step 2: Run** `gradle -p android/localpersonalai testDebugUnitTest` → FAIL; **Step 3: Implement**; **Step 4: Run** `testDebugUnitTest` e
  `assembleDebug` → BUILD SUCCESSFUL.
- [ ] **Step 5: Commit** `Add phone keys, biometric signing, Play Integrity and approval orchestration (PHONE7)`.

## Task 8: PHONE8 — Android: client, abbinamento, schermata di approvazione

**Agent:** come Task 6 · **Reviewer:** revisore-sicurezza

**Files:**
- Modify: `android/localpersonalai/app/build.gradle.kts` (code scanner), `android/localpersonalai/app/src/main/AndroidManifest.xml` (`TrustActivity`,
  `android:allowBackup="false"` per le preferenze del trust)
- Create: `.../trust/HttpPhoneTrustApi.kt` (`HttpURLConnection`, firma del dispositivo), `.../trust/TrustActivity.kt` (viste semplici, come `MainActivity`)
- Test: `.../test/.../trust/HttpPhoneTrustApiTest.kt` (server finto `com.sun.net.httpserver.HttpServer` della JDK)

**Interfaces:**
- Consumes: Task 6-7; route di Task 5.
- Produces: `class HttpPhoneTrustApi(baseUrl: String, keys: PhoneKeys, clock: () -> Long, random: java.security.SecureRandom) : PhoneTrustApi`.

Schermata di approvazione: posto («Richiesta da: sconosciuto»), **testo intero** in un `TextView` senza ellissi né limite di righe,
conto alla rovescia della scadenza, tre pulsanti con i codici, «Nega». Il `BiometricPrompt` ha titolo «Approva operazione» e il testo come
descrizione; il digest copre il testo intero anche se il prompt lo tronca. Abbinamento: scansione del QR con il code scanner di Google
(nessun permesso fotocamera) o testo incollato, poi il SAS a 6 cifre grande da confrontare con il pannello. Aggiornamento ogni 5 s solo
con la schermata aperta; niente notifiche push (l'avviso arriva su Telegram e sul PC).

- [ ] **Step 1: Write the failing tests** in `HttpPhoneTrustApiTest`: `signsEveryDeviceRequest` (il server finto ricostruisce la riga canonica
  e verifica con la SPKI del finto); `freshNoncePerRequest`; `non200_throwsWithoutBodyEcho`; `parsesApprovalsList` (campi e `place`);
  `refusesPlainHttpToNonLoopbackHost`.
- [ ] **Step 2: Run** `gradle -p android/localpersonalai testDebugUnitTest` → FAIL; **Step 3: Implement**; **Step 4: Run** `testDebugUnitTest` e
  `assembleDebug` → BUILD SUCCESSFUL.
- [ ] **Step 5: Prova sul telefono dell'owner** (manuale, in `docs/cloud-reports/PHONE8.md` o nel rapporto): abbinamento con SAS uguale;
  livello di attestazione e StrongBox visti in `GET /phone/status`; un'approvazione «42,90 €» riuscita; una nuova impronta registrata nelle
  impostazioni → la firma successiva fallisce e l'app chiede un nuovo abbinamento.
- [ ] **Step 6: Commit** `Add the phone trust client, pairing and approval screen (PHONE8)`.

## Dopo l'ultimo task

- Gate C# completo verde e `gradle -p android/localpersonalai testDebugUnitTest assembleDebug` verde in locale, righe citate nel rapporto.
- `Trust:Mode` resta `Shadow` (P1); A diventa utilizzabile in `Enforce` solo dopo l'abbinamento, la credenziale Play Integrity e il trasporto (I-39).
- Il README Android riceve una nota datata (modulo riaperto per il fattore A), senza riscrivere il testo esistente.

## Richieste a P1

1. **Sostituire un telefono perso in `Enforce`.** Con la tabella di TRUST5, abbinare un telefono è `rules` Loosen: a Casa serve A+B, ma
   A è proprio il telefono perso. Proposta: `ZoneOperation.AddDevice` in `rules` con Casa `P(L2, [A+B],[B+C]) +avviso`, Fuori `P(L2, [A+C]) +avviso`,
   Sconosciuto `Tel +avviso`, attesa da `DelayPolicy.For(ChangeKind.AddDevice, …)`. Finché manca, P3 usa `rules` Loosen.
2. **Riattivare A dopo `RevokeFactor(A)`.** Serve un passo firmato che azzeri `FactorState.RevokedAt` e rimetta A in `EnabledFactors`
   quando un nuovo telefono diventa `Active` (oggi la revoca non ha un ritorno).
3. **Sessione `phone:<deviceId>`.** `HttpTrustRequestContext` (TRUST10) conosce solo `panel:` e `bearer`: serve un punto per derivare la
   sessione dal marcatore che `PhoneRequestAuthenticator` lascia in `HttpContext.Items` (per esempio un `ISessionKeySource` registrabile).
4. **Più `IPlaceEvidenceProvider` nel motore.** Il motore unisce i provider campo per campo con OR (OR anche per `NewDeviceOrNetwork`); da scrivere. *Risolta in P1 finale (`8cc8617d`): un `Signal` per provider, OR dei `Signal` che attestano.*
5. **Firme senza posto.** P3 usa `IssueChallenge` e `IZoneAuthorizer.Authorize` nelle firme che la revisione di P1 fissa (sessione, testo,
   `challenge_id`); i nomi esatti vanno copiati nel brief di PHONE3-5 da P1 aggiornato. *Risolta in P1 finale (`8cc8617d`):
   `IssueChallenge(string transactionText)`, `Authorize(string zone, ZoneOperation op, AuthorizationContext ctx)`.*
6. **Numerazione.** «Dopo l'ultimo task» di P1 chiama «2 (A)» il telefono e «3 (B)» il PC; qui il telefono è il sotto-piano 3. Da allineare. *Risolta in P1 finale (`8cc8617d`): 3 = A (telefono), 2 = B.*
7. **Chiave delle regole.** P3 non tocca `IRuleSetSigner` (lo spostamento nel TPM resta al sotto-piano B); offre la metà A del firmatario
   A+B sul `BodySha256` delle regole: `PhoneFactorVerifier` su una sfida del motore (PHONE4, `RuleBodyChallenge_SignedByA_IsVerified`).

## Self-review

Copertura: VO-04 → T4 (`SignatureFor4290_DoesNotVerifyFor4291`), T6, T7 (`signsExactlyTheDisplayedDigest`); VO-23 → T4, T5; VO-02 → T5;
VO-01 (integrità che abbassa) → T4; VO-22 lato A → T3 e P1 TRUST8. §4 riga A → T1, T2, T7; §6.3 → T4, T7; §7.2 → T4, T5, T8; §10 → T3;
VO-27 è fase 2. Tipi di P1 con i nomi di P1, firme senza posto (revisione di P1); i cinque punti del Review Focus hanno il test in T1, T2, T4, T5, T7.

## Decisioni prese dove la spec lascia spazio

- **Due chiavi sul telefono:** la chiave del fattore (impronta a ogni uso) firma solo le sfide; la chiave del dispositivo (senza impronta) firma
  le richieste HTTP e dà la prova di posto «fuori». Senza la seconda, ogni richiesta del telefono chiederebbe l'impronta.
- **StrongBox preferito, non obbligatorio:** il PC accetta TEE e mostra il livello nel pannello; `userAuthType` deve essere solo impronta forte.
  `setInvalidatedByBiometricEnrollment` non compare nell'attestazione: lo garantisce l'app (T7) e lo prova il passo manuale di T8.
- **Android 11 come minimo per A** (API 30, `AUTH_BIOMETRIC_STRONG`); `minSdk` dell'app resta 26.
- **Play Integrity:** basta `MEETS_DEVICE_INTEGRITY` (la forte si registra); app accettata anche `UNRECOGNIZED_VERSION` perché l'APK non viene da
  Play, con il certificato dell'app pinnato dall'attestazione. Credenziale del service account con `LocalSecretBox` (basso valore, solo decodifica).
- **Integrità senza risposta = `Unavailable`**, non `Rejected`: un guasto Google non fa scattare l'allarme rosso. Integrità fallita = `Rejected`, segnale e sospetto.
- **Abbinamento confermato con SAS a 6 cifre** sul pannello, offerta valida 10 minuti, un solo telefono attivo.
- **Number matching** a 2 cifre e massimo 3 richieste in attesa contro il bombardamento; un «Nega» vale come sospetto (§6.4).
- **Lista di revoca Google** letta all'abbinamento; se non risponde, l'abbinamento si rifiuta.
- **Trasporto** (Tailscale, I-39) fuori da questo piano; Kestrel resta su loopback. Firma di rilascio dell'APK: task Android a parte.

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-01 | Carlo (subagente) | Prima stesura del sotto-piano 3 di 5 (fattore A) dalla spec approvata e da P1; in attesa di revisione. |
| 2026-11-01 | Carlo (subagente) | Allineato alla revisione di sicurezza di P1: posto solo dal motore, prova cumulativa per sfida, sessione `phone:` che chiude lo stato solo bearer di Android, metà A del firmatario delle regole. |
| 2026-11-01 | Carlo (coordinatore) | Allineato a P1 approvato (`8cc8617d`): `PlaceSignal` al posto di `PlaceEvidence`, `ITrustRequestContext`/`HttpTrustRequestContext` al posto di `ITrustContextAccessor`/`HttpTrustContextAccessor`, tre istanze di `PhonePlaceEvidenceProvider` (un `Signal` ciascuna), niente `NoPlaceEvidenceProvider`; richieste 4-6 risolte segnate, 1-3 restano aperte. |
