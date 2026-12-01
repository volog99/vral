# Verifica dell'owner, sotto-piano 2 di 5: fattore B, PC di casa con Windows Hello — Implementation Plan

| Data | Stato | Autore |
|---|---|---|
| 2026-11-01 | proposta | Carlo (coordinatore), stesura di un subagente |

> **For agentic workers:** REQUIRED SUB-SKILL: use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans
> to run this plan task by task. Every task is one run: brief from this file with `docs/process/briefs/` + `scripts/context-pack.ps1`,
> `scripts/lint-brief.ps1` must print `BRIEF OK`, reviewer from `scripts/pick-reviewer.ps1`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Dare il fattore B (VO-05): una passkey della piattaforma Windows Hello nel TPM, legata all'origine del pannello e sbloccata
solo dal PIN; le tre prove del posto Casa (console, chiave del PC nel TPM, rete di casa); la sonda `Tpm`; e la fonte del secondo
segreto B per il caveau, scelta da uno spike misurato; il firmatario delle regole con presenza (chiave Hello nel TPM) che serve per
passare da `Shadow` a `Enforce`. B da solo dà L2 solo da Casa; A+B dà L3 (la regola resta quella di P1).

**Spec:** `docs/superpowers/specs/2026-11-01-verifica-owner-design.md` (approvata il 2026-11-01): §3.3, §3.5, §4 riga B, §5 (Casa),
§8.2, §12; §13 VO-05 (principale), VO-02, VO-10, VO-11 (solo la parte B).

**Architecture:** Tutto in `src/Ryzhuk.Assistant.Core/Security/Trust/Hello/` (logica pura) e `.../Trust/Hello/Windows/` (P/Invoke a
`ncrypt.dll`, `iphlpapi.dll`, `wtsapi32.dll`, `wlanapi.dll` dietro `[SupportedOSPlatform("windows")]` e `OperatingSystem.IsWindows()`),
così Core resta `net10.0` e non serve un TFM `windows10.0.x`. La prova di B per i livelli è un'asserzione WebAuthn verificata dal
server (origine, rpId, UV, attestazione TPM, contatore); nessuna intestazione del client conta. Le prove di Casa le raccoglie il server
da sé: PID del processo all'altro capo della connessione loopback → sessione Windows; firma di una chiave PCP del TPM; MAC del gateway.
Il posto lo risolve solo il motore di P1 dagli `IPlaceEvidenceProvider` registrati; i verificatori restituiscono `FactorVerification` e
non costruiscono mai prove né posti.

**Tech Stack:** .NET 10 / C#, BCL `System.Security.Cryptography` (`HKDF`, `RSA`, `ECDsa`, `X509Chain`), **`System.Formats.Cbor` 10.0.x**
(Microsoft, unico NuGet nuovo: CBOR di attestazioni e chiavi COSE senza libreria FIDO di terzi), xUnit + `Xunit.SkippableFact` 1.5.23.

---

## Global Constraints

- Regole: `.claude/rules/csharp.md`, `tests.md`, `security.md`, `sqlite-store.md`, `endpoint.md`, `implementer-discipline.md` (budget 80
  chiamate, commit WIP, riga rossa citata per criterio). Zero avvisi. Gate: `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~<Class>"`; gate completo alla fine.
  Mai `dotnet build/test` a mano (eccezione: il progetto spike di Task 1, fuori dalla soluzione, con `-v q`), mai `bin/`, `obj/`, `TestResults/`.
- Test con Hello/TPM/rete reali: `[Trait("Category","Slow")]` e `[SkippableFact]` con `Skip.IfNot(OperatingSystem.IsWindows(), …)` e skip
  pulito se il provider manca. Nessun test automatico chiede il PIN: i casi interattivi girano solo con `RYZHUK_HELLO_INTERACTIVE=1`.
- La logica si prova con finti (`IPeerSessionLocator`, `INetworkFingerprintSource`, `IPcDeviceKey`, autenticatore WebAuthn sintetico con
  una radice TPM di test generata con `CertificateRequest`). Nessuna attestazione reale del PC nel repository (identifica il TPM).
- Fail closed (§3.5): provider assente, chiave mancante, firma del record non valida, eccezione nativa → `Unavailable`, mai `Verified`.
- Audit `trust.b.*` e `trust.casa.*`: mai chiavi, segreti, PRF, firme o MAC in chiaro (solo hash troncati a 8 byte esadecimali).
- Host mai sui dati reali (`TrustTestPaths.NewRoot()`, `RYZHUK_ASSISTANT_DATA` temporanea); nessuna GitHub Action; `TimeProvider` iniettato.

## Review Focus

1. **Asserzione da un'altra porta di localhost** (pagina su `http://localhost:5173`, stesso rpId): rifiutata, l'origine attesa ha la porta
   reale. Task 2: `Assertion_FromOtherLocalhostPort_IsRejected`.
2. **Passkey sincronizzata o di un gestore di password** (BE/BS, AAGUID estraneo, `none`/`packed`): rifiutata. Task 2:
   `Registration_WithBackupEligibleFlag_IsRejected`, `Registration_PackedSelfAttestation_IsRejected`.
3. **Sessione remota che sembra console** (RDP, Assistenza rapida, Chrome Remote Desktop, AnyDesk, TeamViewer): niente Casa. Task 5:
   `RdpPeer_IsNotConsole`, `RemoteControlProcessRunning_IsNotConsole`.
4. **Cartella dati copiata su un altro PC o in una VM**: la chiave PCP non firma → niente Casa, sonda `Tpm` falsa (resta la chat, VO-10).
   Task 4: `ForeignTpm_DeviceKeyDoesNotVerify`.
5. **Registro manomesso** (`home-pc.json` con chiave sostituita, firma rotta): B `Unavailable` + avviso. Task 3: `TamperedEnrollment_GivesUnavailableAndAlert`.

## Task DAG

| Task | ID | DependsOn | Diff stimato | VO |
|---|---|---|---|---|
| 1 | HELLO0 — spike misurato: segreto del caveau, attestazione, origine | P1 completo | ~300 (fuori soluzione) | 05, 11 |
| 2 | HELLO1 — verifica WebAuthn: registrazione e asserzione | HELLO0 | ~450 | 05 |
| 3 | HELLO2 — `PasskeyFactorVerifier` (B) e registro firmato | HELLO1 | ~380 | 05, 22 |
| 4 | HELLO3 — chiave del PC nel TPM (PCP) e sonda `Tpm` | HELLO0 | ~350 | 10, 11 |
| 5 | HELLO4 — prove di Casa: console, controllo remoto, rete | HELLO3 | ~430 | 02, 05 |
| 6 | HELLO5 — secondo segreto B per il caveau | HELLO0, HELLO3 | ~300 | 11 (parte B) |
| 7 | HELLO6 — firmatario delle regole con presenza (Hello/TPM) | HELLO0, HELLO2 | ~300 | 08, 22 (Enforce) |
| 8 | HELLO7 — endpoint, origine `localhost`, DI | HELLO2, HELLO4, HELLO5, HELLO6 | ~400 | 05, 02 |
| 9 | HELLO8 — pannello «PC di casa» (registra, prova) | HELLO7 | ~300 | 05 |

Task 2 e 4 vanno in parallelo, e così 5, 6 e 7. Task 9 è di `implementatore-pannello-script`, gli altri di `implementatore-dotnet`.
`HelloServiceCollectionExtensions.cs` lo crea Task 8; nessun altro task tocca `TrustServiceCollectionExtensions.cs` di P1.

## Task 1: HELLO0 — Spike misurato (strade del secondo segreto, attestazione, origine)

**Agent:** implementatore-dotnet (prepara) + owner alla console (digita il PIN) · **Reviewer:** revisore-sicurezza · **Files:**
- Create: `tools/spikes/HelloSpike/HelloSpike.csproj` (`net10.0-windows10.0.26100.0`, `<IsPackable>false`, **non** nella `.sln`),
  `tools/spikes/HelloSpike/Program.cs`, `tools/spikes/HelloSpike/wwwroot/spike.html`
- Modify: questo piano, sezione «Esito dello spike» (in fondo) e Storico
Microsoft Learn (già letto): `KeyCredentialManager` firma «PKCS #1 RSA PSS with SHA256» (quindi probabilmente **non** deterministica);
`RequestDeriveSharedSecretAsync` vuole un'enclave VBS firmata con Trusted Signing a pagamento (esclusa); `webauthn.dll` v4 ha PRF/hmac-secret
a 32 byte; `NCryptSignHash` con `BCRYPT_PAD_PKCS1` è deterministico; KSP «Microsoft Passport Key Storage Provider» (proprietà `HWND Handle`);
«Microsoft Platform Crypto Provider» dà chiavi TPM senza UI. Nessuna pagina conferma PRF sull'autenticatore Hello.

Misure (ognuna stampa una riga `M<n> <esito> <dettaglio>`; nessun segreto stampato, solo «uguali/diverse» e lunghezze):

| # | Misura | Come |
|---|---|---|
| M1 | `KeyCredential.RequestSignAsync` deterministica? | stessa sfida firmata due volte, confronto byte |
| M2 | Passport KSP, `NCryptSignHash` PKCS#1 v1.5 deterministica? PIN chiesto? | chiave `NCryptCreatePersistedKey` nel KSP Passport, HWND della console |
| M3 | Passport KSP, `NCryptDecrypt` OAEP-SHA256 di 32 byte casuali | involucro con la chiave pubblica, apertura col PIN |
| M4 | PRF WebAuthn con Hello in Edge e Chrome | `create` con `extensions:{prf:{}}`, poi due `get` con lo stesso `eval.first` |
| M5 | Attestazione `direct`: `fmt`, AAGUID, BE/BS, `alg`, catena `x5c` | `spike.html` su `http://localhost:<porta>` |
| M6 | `http://localhost:<porta>` contesto sicuro, rpId `localhost`; `127.0.0.1` rifiutato | stesso server, due origini |
| M7 | `KeyCredential.GetAttestationAsync` e `signCount` (cresce o resta 0?) | stato restituito; tre asserzioni |
| M8 | Chiave PCP: creazione, firma senza UI, `NCRYPT_EXPORT_POLICY` = 0, `NCRYPT_IMPL_HARDWARE_FLAG`, processo non elevato | provider PCP |
| M9 | Il prompt Hello compare da un processo `net10.0` senza finestra (host)? | M2 con HWND = `GetConsoleWindow()` e = 0 |
| M10 | SSID da `WlanQueryInterface` senza permesso di posizione (Windows 11 24H2+) | interfaccia Wi-Fi attiva, se c'è |
| M11 | Passport KSP: il PIN si chiede a **ogni** firma (nessuna cache)? `NCRYPT_IMPL_HARDWARE_FLAG`? | due firme a 5 s di distanza |

Regola di decisione (dal risultato misurato, nell'ordine; la prima che passa vince):
- **Secondo segreto B** (`VaultSecretPath`): M4 sì e stabile in Edge → `WebAuthnPrf`; altrimenti M1 deterministica → `HelloSignatureHkdf`
  (richiede un TFM Windows: solo via Tray, nota al coordinatore); altrimenti M2 deterministica con PIN → `PassportPkcs1Hkdf`; altrimenti
  M3 riuscita → `PassportRsaUnwrap` (scostamento dalla lettera di §4: il coordinatore lo annota nello Storico della spec e avvisa l'owner);
  altrimenti `None` e Task 6 si ferma (il caveau usa solo A, sotto-piano 4).
- **Attestazione**: M5 `fmt == "tpm"` con catena verso «Microsoft TPM Root Certificate Authority 2014» → la si pretende; registrare
  impronta SHA-256 del certificato radice ufficiale e AAGUID misurato. Altrimenti **STOP**: VO-05 non è soddisfacibile, decide l'owner.
- **Origine**: M6 sì → l'origine canonica del pannello diventa `http://localhost:<porta>` (Task 8). Altrimenti STOP.
- **Firmatario delle regole** (Task 7): M2 (firma) con PIN a ogni uso (M11) e chiave hardware → chiave Passport; altrimenti STOP.
- **Rete**: M10 SSID leggibile → gateway + SSID; altrimenti l'owner sceglie tra permesso di posizione e solo gateway (Task 5 legge l'opzione).
- [ ] **Step 1:** Scrivi lo spike; `Program.cs` accetta `m1`…`m11` e `web` (Kestrel su `localhost` e `127.0.0.1`, porta libera, serve
  `spike.html` che chiama `navigator.credentials.create/get` e rimanda al server `attestationObject`, `clientDataJSON`, flag ed estensioni).
- [ ] **Step 2:** L'owner esegue alla console `dotnet run --project tools/spikes/HelloSpike -v q -- all` e digita il PIN quando chiesto.
- [ ] **Step 3:** Copia le righe `M1`…`M11` nella sezione «Esito dello spike» con la decisione presa da ogni regola; aggiorna lo Storico.
- [ ] **Step 4: Commit** `Add Windows Hello spike and record measured decisions (HELLO0)`.

## Task 2: HELLO1 — Verifica WebAuthn: registrazione e asserzione

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza · **Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/Hello/CoseKey.cs`, `.../Hello/WebAuthnRegistrationVerifier.cs`,
  `.../Hello/WebAuthnAssertionVerifier.cs`, `.../Hello/TpmAttestation.cs`, `.../Hello/HelloTrustAnchors.cs`
- Modify: `Directory.Packages.props` (`System.Formats.Cbor` 10.0.x), `src/Ryzhuk.Assistant.Core/Ryzhuk.Assistant.Core.csproj`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/Hello/WebAuthnVerifierTests.cs`, `.../Hello/SyntheticAuthenticator.cs` (supporto)

**Interfaces:**
- Consumes: esito di Task 1 (AAGUID, impronta della radice TPM, `alg` misurati).
- Produces:
```csharp
public sealed record RelyingParty(string RpId, string Origin);            // ("localhost", "http://localhost:<porta reale>")
public sealed record PasskeyCredential(byte[] CredentialId, byte[] CosePublicKey, Guid Aaguid, uint SignCount, DateTimeOffset RegisteredAt);
public enum WebAuthnFailure { None, BadClientData, WrongType, WrongChallenge, WrongOrigin, CrossOrigin, WrongRpId, NoUserPresence,
    NoUserVerification, BackupEligible, NotTpmAttested, UnknownAaguid, BadSignature, UnknownCredential, CounterRegressed, Malformed }
public sealed record WebAuthnResult(WebAuthnFailure Failure, PasskeyCredential? Credential, uint SignCount);
public sealed class WebAuthnRegistrationVerifier(HelloTrustAnchors anchors, TimeProvider time) {
    public WebAuthnResult Verify(RelyingParty rp, ReadOnlySpan<byte> expectedChallenge, ReadOnlySpan<byte> clientDataJson, ReadOnlySpan<byte> attestationObject);
}
public sealed class WebAuthnAssertionVerifier {
    public WebAuthnResult Verify(RelyingParty rp, ReadOnlySpan<byte> expectedChallenge, PasskeyCredential stored,
        ReadOnlySpan<byte> credentialId, ReadOnlySpan<byte> clientDataJson, ReadOnlySpan<byte> authenticatorData, ReadOnlySpan<byte> signature);
}
public sealed class HelloTrustAnchors(X509Certificate2 tpmRoot, IReadOnlySet<Guid> allowedAaguids) { public static HelloTrustAnchors Production { get; } }
```
Regole: `clientDataJSON` UTF-8 senza BOM, `type` = `webauthn.create` / `webauthn.get`, `challenge` = base64url senza padding dei 32 byte
attesi, confronto con `FixedTimeEquals`; `origin` uguale a `rp.Origin` byte per byte (porta compresa); `crossOrigin` assente o `false`;
`rpIdHash == SHA-256("localhost")`; flag UP (0x01) e UV (0x04) obbligatori, BE (0x08) o BS (0x10) → `BackupEligible`. Registrazione:
`fmt` solo `"tpm"`, `ver == "2.0"`, `certInfo` con `magic 0xFF544347`, `type 0x8017`, `extraData == SHA-256(authData‖SHA-256(clientDataJSON))`
con l'algoritmo di `pubArea`, `pubArea` uguale alla chiave COSE, `sig` verificata con l'AIK, catena AIK → `tpmRoot` con
`X509ChainTrustMode.CustomRootTrust`, EKU `2.23.133.8.3`, senza controllo di revoca online; AAGUID nell'insieme permesso
(`08987058-cadc-4b81-b6e1-30de50dcbe96` più quelli misurati). COSE: solo RS256 (-257, n ≥ 2048 bit) ed ES256 (-7, P-256); altro → `Malformed`.
Asserzione: id credenziale uguale, firma su `authData‖SHA-256(clientDataJSON)`; se `stored.SignCount > 0` o il nuovo è > 0, il nuovo
deve essere > del salvato, altrimenti `CounterRegressed`. Ogni lunghezza o tipo CBOR inatteso → `Malformed`, mai un'eccezione fuori.
- [ ] **Step 1: Write the failing tests** in `WebAuthnVerifierTests` con `SyntheticAuthenticator` (radice TPM di test, AIK firmato da essa,
  chiave RSA 2048 ed ES256, emette `attestationObject` e asserzioni CBOR): `Registration_TpmAttested_IsAccepted`;
  `Registration_PackedSelfAttestation_IsRejected` (→ `NotTpmAttested`); `Registration_NoneFormat_IsRejected`;
  `Registration_AikFromOtherRoot_IsRejected`; `Registration_WithBackupEligibleFlag_IsRejected`; `Registration_UnknownAaguid_IsRejected`;
  `Registration_ExtraDataMismatch_IsRejected`; `Assertion_Valid_IsAccepted`; `Assertion_WithoutUv_IsRejected` (VO-05, → `NoUserVerification`);
  `Assertion_FromOtherLocalhostPort_IsRejected` (`http://localhost:5173` contro porta 49152 → `WrongOrigin`); `Assertion_From127Origin_IsRejected`;
  `Assertion_CrossOriginTrue_IsRejected`; `Assertion_WrongChallenge_IsRejected`; `Assertion_CounterNotIncreasing_IsRejected`;
  `Assertion_ZeroCounterAlways_IsAccepted` (salvato 0, nuovo 0); `Assertion_TruncatedCbor_IsMalformedNotThrown` (troncamento a ogni byte).
- [ ] **Step 2: Run** build, poi `… -Stage test -NoRestore -Filter "FullyQualifiedName~WebAuthnVerifierTests"` → FAIL.
- [ ] **Step 3: Implement** i file; `HelloTrustAnchors.Production` carica la radice TPM Microsoft da una risorsa incorporata e ne controlla
  l'impronta SHA-256 registrata in Task 1 (impronta diversa → eccezione all'avvio, test `ProductionAnchor_FingerprintMatches`).
- [ ] **Step 4: Run** → PASS; **Step 5: Commit** `Add WebAuthn registration and assertion verification with TPM attestation (HELLO1)`.

## Task 3: HELLO2 — `PasskeyFactorVerifier` (B) e registro firmato

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza · **Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/Hello/HomePcEnrollment.cs`, `.../Hello/HomePcEnrollmentStore.cs`,
  `.../Hello/PasskeyProofPayload.cs`, `.../Hello/PasskeyFactorVerifier.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/Hello/PasskeyFactorVerifierTests.cs`, `.../Hello/HomePcEnrollmentStoreTests.cs`

**Interfaces:**
- Consumes: `IFactorVerifier`, `ProofChallenge`, `FactorProof`, `FactorVerification`, `FactorOutcome`, `TrustCanonical.ChallengeDigest`,
  `TrustStore.UpdateFactorState`, `FactorState`, `IRuleSetSigner` (quello attivo in DI), `ITrustAlertSink`, `AssistantDataPaths.TrustDirectory` (P1);
  `WebAuthnAssertionVerifier`, `PasskeyCredential`, `RelyingParty` (Task 2).
- Produces:
```csharp
public sealed record HomePcEnrollment(PasskeyCredential? Passkey, byte[]? PcDeviceKeySpki, byte[]? HomeNetworkFingerprint,
    byte[]? RulesKeySpki, string? VaultKeyName, VaultSecretPath VaultPath, DateTimeOffset UpdatedAt);
public sealed class HomePcEnrollmentStore(AssistantDataPaths paths, IRuleSetSigner signer) {    // <trust>/home-pc.json
    public HomePcEnrollment? Read();             // null se assente; HomePcEnrollmentTamperedException se firma o KeyId non validi
    public void Write(HomePcEnrollment value);   // corpo JSON canonico + "sig" + "key_id"; scrittura atomica (tmp + replace); solo a ToggleFactor
}
public sealed record PasskeyProofPayload(byte[] CredentialId, byte[] ClientDataJson, byte[] AuthenticatorData, byte[] Signature) {
    public static bool TryParse(ReadOnlySpan<byte> utf8Json, out PasskeyProofPayload? payload);   // JSON base64url, max 8 KiB
}
public interface IRelyingPartySource { RelyingParty Current { get; } }     // Task 8 lo implementa dalla porta reale
public sealed class PasskeyFactorVerifier(HomePcEnrollmentStore enrollment, WebAuthnAssertionVerifier webauthn, IRelyingPartySource rp,
    TrustStore store, ITrustAlertSink alerts, TimeProvider time) : IFactorVerifier;    // Factor == FactorId.B
```
Regole: la sfida WebAuthn è esattamente `TrustCanonical.ChallengeDigest(challenge)` (32 byte), così l'asserzione vale solo per quella
sfida e quel testo. Sfida scaduta → `Rejected` senza verificare. Fattore revocato → `Disabled`. Registro assente → `Unavailable`; registro
manomesso → `Unavailable` + `TrustAlert(Suspicion, "b_enrollment_tampered", …)`. Payload non analizzabile o `WebAuthnFailure != None`
→ `Rejected`, conta come errore; al quinto errore consecutivo `LockedUntil = now + 15 min` (come C) e avviso `FactorLocked`.
`CounterRegressed` → `Rejected` + avviso `Suspicion` (possibile clone). Successo → `ConsecutiveFailures = 0`, `DeviceId` = primi 8 byte
esadecimali di SHA-256(id credenziale); il contatore WebAuthn sta in `FactorState.LastAcceptedStep` (non nel registro firmato, che così
non si riscrive a ogni prova e non chiede il PIN del firmatario). Lettura, verifica e scrittura dello stato in un solo `UpdateFactorState`.
- [ ] **Step 1: Write the failing tests** in `HomePcEnrollmentStoreTests`: `WriteThenRead_RoundTrips`; `TamperedEnrollment_Throws`
  (un byte della chiave pubblica cambiato); `OtherSignerKey_Throws`; `MissingFile_ReturnsNull`.
- [ ] **Step 2: Write the failing tests** in `PasskeyFactorVerifierTests` (`SyntheticAuthenticator`, `MutableClock`, `FakeFactorVerifier` per A):
  `ValidAssertion_IsVerified`; `AssertionForOtherChallenge_IsRejected`; `AssertionForSameIdButOtherText_IsRejected` (stesso `ChallengeId`,
  `TransactionText` «42,90 €» → «42,91 €»); `ExpiredChallenge_IsRejected`; `WithoutUv_IsRejected` (VO-05); `FifthFailure_Locks`;
  `TamperedEnrollment_GivesUnavailableAndAlert`; `NoEnrollment_GivesUnavailable`; `Revoked_GivesDisabled`;
  `CounterRegressed_RaisesSuspicion`; `SameAssertionFromSixteenCallers_IsAcceptedOnce`; e su `TrustEngine` reale di P1 con un
  `IPlaceEvidenceProvider` finto registrato (nessun chiamante passa il posto): `B_AtCasa_GivesL2`, `B_Elsewhere_DoesNotRaiseLevel`
  (VO-05, prove di Casa assenti → `L0`), `AplusB_AtCasa_GivesL3`, `Verifier_NeverReturnsOperationProof` (restituisce solo `FactorVerification`).
- [ ] **Step 3: Run** build e filtro `FullyQualifiedName~PasskeyFactorVerifierTests|FullyQualifiedName~HomePcEnrollmentStoreTests` → FAIL.
- [ ] **Step 4: Implement**; **Step 5: Run** → PASS; **Step 6: Commit** `Add passkey factor B verifier and signed home PC enrollment (HELLO2)`.

## Task 4: HELLO3 — Chiave del PC nel TPM (PCP) e sonda `Tpm`

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza · **Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/Hello/Windows/NCryptNative.cs`, `.../Hello/Windows/WindowsPcDeviceKey.cs`,
  `.../Hello/PcDeviceKeyCheck.cs`, `.../Hello/TpmComponentProbe.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/Hello/PcDeviceKeyCheckTests.cs`,
  `.../Hello/WindowsPcDeviceKeyTests.cs` (`[Trait("Category","Slow")]`)

**Interfaces:**
- Consumes: `ITrustComponentProbe`, `TrustComponent.Tpm` (P1); `HomePcEnrollmentStore` (Task 3).
- Produces:
```csharp
public interface IPcDeviceKey { bool ProviderAvailable { get; } byte[]? PublicKeySpki(); byte[]? Sign(ReadOnlySpan<byte> digest32); byte[] CreateIfMissing(); }
[SupportedOSPlatform("windows")] public sealed class WindowsPcDeviceKey(string keyName = "Ryzhuk-PcDevice-v1") : IPcDeviceKey;
public sealed class PcDeviceKeyCheck(IPcDeviceKey key, HomePcEnrollmentStore enrollment, TimeProvider time) {
    public bool IsVerified();      // nonce casuale 32 byte, firma, verifica con PcDeviceKeySpki del registro; cache 10 min
}
public sealed class TpmComponentProbe(PcDeviceKeyCheck check) : ITrustComponentProbe;   // Component == Tpm; IsAvailable() == check.IsVerified()
```
Regole: provider «Microsoft Platform Crypto Provider», ECDSA P-256 (`NCRYPT_ECDSA_P256_ALGORITHM`), `NCRYPT_EXPORT_POLICY_PROPERTY = 0`,
nessuna UI (`NCRYPT_SILENT_FLAG`), ambito utente. `NCryptNative` usa `[DllImport("ncrypt.dll")]` con
`DefaultDllImportSearchPaths(System32)` come `src/Ryzhuk.PrivilegedBroker/ClientProcess.cs`, `SafeNCryptKeyHandle`. Chiave con
`NCRYPT_IMPL_TYPE_PROPERTY` senza `NCRYPT_IMPL_HARDWARE_FLAG` → `ProviderAvailable = false` (niente ripiego software). Su non-Windows
`IsVerified()` è sempre `false`. Ogni eccezione nativa → `false` e audit `trust.casa.device_key_error` (codice HRESULT, niente altro).
- [ ] **Step 1: Write the failing tests** in `PcDeviceKeyCheckTests` (chiave finta ECDsa in memoria): `EnrolledKey_Verifies`;
  `ForeignTpm_DeviceKeyDoesNotVerify` (chiave finta diversa da quella del registro); `NoEnrollment_DoesNotVerify`;
  `SignThrows_DoesNotVerifyAndAudits`; `Result_IsCachedTenMinutes` (`MutableClock`, conteggio firme); `TpmProbe_FollowsCheck`.
- [ ] **Step 2: Write the failing tests** in `WindowsPcDeviceKeyTests` (Slow, skip se provider PCP assente):
  `CreateSignVerify_RoundTrip`; `Key_IsNotExportable` (`NCryptExportKey` fallisce); `Key_IsHardware`.
- [ ] **Step 3: Run** build e `… -Filter "FullyQualifiedName~PcDeviceKeyCheckTests|FullyQualifiedName~WindowsPcDeviceKeyTests"` → FAIL.
- [ ] **Step 4: Implement**; **Step 5: Run** → PASS (i Slow passano o si saltano con motivo); **Step 6: Commit** `Add TPM-bound PC device key check and Tpm component probe (HELLO3)`.

## Task 5: HELLO4 — Prove di Casa: console, controllo remoto, rete

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza · **Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/Hello/ConsoleSessionCheck.cs`, `.../Hello/HomeNetworkCheck.cs`,
  `.../Hello/Windows/WindowsPeerSessionLocator.cs`, `.../Hello/Windows/WindowsNetworkFingerprintSource.cs`,
  `src/Ryzhuk.Assistant.Api/Trust/HomePlaceEvidenceProvider.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/Hello/CasaEvidenceTests.cs`, `.../Hello/WindowsCasaNativeTests.cs` (Slow)

**Interfaces:**
- Consumes: `IPlaceEvidenceProvider` (un solo `Signal`, `Attests(http)`), `PlaceSignal` (P1; il motore fa l'OR dei `Signal` che attestano, Task 8 li registra); `PcDeviceKeyCheck`, `HomePcEnrollmentStore` (Task 3-4).
- Produces:
```csharp
public sealed record PeerSession(int ProcessId, string ImageName, uint SessionId, bool IsConsoleProtocol, bool IsActiveConsole, bool IsRemoteSession);
public interface IPeerSessionLocator { PeerSession? Locate(IPAddress remote, int remotePort, int localPort); IReadOnlyCollection<string> RunningImageNames(); }
public sealed class ConsoleSessionCheck(IPeerSessionLocator locator) { public bool IsConsole(IPAddress remote, int remotePort, int localPort); }
public sealed record NetworkFingerprint(byte[]? GatewayMac, string? Ssid, bool IsWireless);
public interface INetworkFingerprintSource { NetworkFingerprint? Current(); }
public sealed class HomeNetworkCheck(INetworkFingerprintSource source, HomePcEnrollmentStore enrollment, bool requireSsidOnWireless) {
    public bool Matches(); public static byte[] Fingerprint(NetworkFingerprint n);   // SHA-256("ryzhuk-home-net-v1"‖MAC‖Ssid UTF-8 se richiesto)
}
public sealed class HomePlaceEvidenceProvider(PlaceSignal signal, ConsoleSessionCheck console, PcDeviceKeyCheck deviceKey, HomeNetworkCheck network) : IPlaceEvidenceProvider;
```
Regole: tre istanze (`ConsoleSession`, `PcDeviceKeyVerified`, `HomeNetworkMatched`), ognuna attesta solo il proprio `Signal`. `Attests` legge solo `http.Connection` (`RemoteIpAddress`, `RemotePort`, `LocalPort`), mai `Request.Headers`; nessuna istanza attesta i
segnali del telefono. Console = peer trovato con `GetExtendedTcpTable` (`TCP_TABLE_OWNER_PID_CONNECTIONS`, come `WindowsTcpListeners.cs`) +
`ProcessIdToSessionId` == `WTSGetActiveConsoleSessionId()` + `WTSClientProtocolType == 0` + `GetSystemMetrics(SM_REMOTESESSION) == 0`
+ nessun processo di controllo remoto in esecuzione. Elenco chiuso, senza estensione e senza maiuscole: `quickassist`, `remoting_host`,
`teamviewer`, `teamviewer_service`, `anydesk`, `rustdesk`, `msra`, `vncserver`, `winvnc`, `tvnserver`, `parsecd`. Peer non trovato
o connessione non loopback → `false`. Rete: MAC del gateway predefinito da `GetBestRoute2` + `ResolveIpNetEntry2`; SSID con `wlanapi`
solo se l'interfaccia della rotta è Wi-Fi e `requireSsidOnWireless` (opzione `Trust:Casa:RequireSsid`, valore da Task 1 M10); cablata →
solo MAC. Qualsiasi errore → `false`.
- [ ] **Step 1: Write the failing tests** in `CasaEvidenceTests` (finti): `ConsolePeer_AllThree_GivesCasa` (motore P1 con questo provider);
  `RdpPeer_IsNotConsole`; `RemoteControlProcessRunning_IsNotConsole` (`"AnyDesk.exe"` in esecuzione); `PeerInOtherSession_IsNotConsole`;
  `PeerNotFound_IsNotConsole`; `OriginTypeConsoleHeader_WithoutDeviceKey_IsUnknown` (VO-02: intestazione `X-Ryzhuk-Origin-Type: console`,
  chiave del PC non verificata → posto `Sconosciuto`); `OtherGateway_IsNotHome`; `WiredHome_MatchesOnMacOnly`;
  `WirelessOtherSsid_IsNotHome`; `NoNetwork_IsNotHome`; `PhoneFields_StayFalse`.
- [ ] **Step 2: Write the failing tests** in `WindowsCasaNativeTests` (Slow, skip se non Windows): `OwnTestConnection_LocatesThisProcess`
  (TcpListener + TcpClient su loopback nel test, il PID trovato è quello del test); `NetworkFingerprint_DoesNotThrow`.
- [ ] **Step 3: Run** build e `… -Filter "FullyQualifiedName~CasaEvidenceTests|FullyQualifiedName~WindowsCasaNativeTests"` → FAIL.
- [ ] **Step 4: Implement**; **Step 5: Run** → PASS; **Step 6: Commit** `Add Casa place evidence from console session, TPM key and home network (HELLO4)`.

## Task 6: HELLO5 — Secondo segreto B per il caveau

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza · **Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/Hello/VaultSecondSecret.cs`, `.../Hello/Windows/PassportVaultKey.cs` (solo se Task 1
  sceglie `PassportPkcs1Hkdf` o `PassportRsaUnwrap`; il P/Invoke del KSP lo crea chi arriva primo tra Task 6 e 7 in `PassportKey.cs`)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/Hello/VaultSecondSecretTests.cs`, `.../Hello/PassportVaultKeyTests.cs` (Slow)

**Interfaces:**
- Consumes: esito di Task 1 (`VaultSecretPath` scelto); `HomePcEnrollment.VaultKeyName`, `VaultPath` (Task 3).
- Produces (per il sotto-piano 4):
```csharp
public enum VaultSecretPath { None, WebAuthnPrf, HelloSignatureHkdf, PassportPkcs1Hkdf, PassportRsaUnwrap }
public sealed record VaultSecretRequest(string Purpose, ReadOnlyMemory<byte> Salt, ReadOnlyMemory<byte> WrappedSecret, ReadOnlyMemory<byte> ClientPrfOutput);
public interface IVaultSecondSecretSource {
    FactorId Factor { get; }  VaultSecretPath Path { get; }  bool IsAvailable();
    ValueTask<byte[]?> DeriveAsync(VaultSecretRequest request, CancellationToken ct);   // 32 byte; null = negato o annullato; il chiamante azzera
}
public sealed class HelloVaultSecondSecret(VaultSecretPath path, IPassportVaultKey? key) : IVaultSecondSecretSource;  // Factor == B
public interface IPassportVaultKey { byte[]? SignPkcs1(ReadOnlySpan<byte> digest32, nint hwnd); byte[]? UnwrapOaep(ReadOnlySpan<byte> wrapped, nint hwnd); byte[] Wrap(ReadOnlySpan<byte> secret32); }
```
Regole: segreto = `HKDF.DeriveKey(SHA256, ikm, 32, salt: Salt, info: UTF-8("ryzhuk-vault-b-v1|" + Purpose))`, con `ikm` = firma PKCS#1
di `SHA-256("ryzhuk-vault-b-challenge-v1"‖Salt)` (`PassportPkcs1Hkdf`), oppure i 32 byte aperti (`PassportRsaUnwrap`), oppure
`ClientPrfOutput` di 32 byte esatti (`WebAuthnPrf`, che vale solo insieme a un'asserzione B appena verificata: lo controlla Task 8).
`Purpose` non vuoto, ASCII, ≤ 64. `ikm` azzerato con `CryptographicOperations.ZeroMemory`. `None` → `IsAvailable() == false`.
- [ ] **Step 1: Write the failing tests** in `VaultSecondSecretTests` (chiave finta deterministica): `SameInputs_SameSecret`;
  `OtherSalt_OtherSecret`; `OtherPurpose_OtherSecret`; `PrfOutputWrongLength_GivesNull`; `NonePath_IsUnavailable`;
  `KeyDenied_GivesNull` (finta che restituisce `null` come per PIN annullato); `Ikm_IsZeroedAfterUse`.
- [ ] **Step 2: Write the failing tests** in `PassportVaultKeyTests` (Slow, skip se `RYZHUK_HELLO_INTERACTIVE != "1"`):
  `RealHello_SameSaltTwice_SameSecret` (chiede il PIN due volte).
- [ ] **Step 3: Run** build e `… -Filter "FullyQualifiedName~VaultSecondSecretTests|FullyQualifiedName~PassportVaultKeyTests"` → FAIL.
- [ ] **Step 4: Implement**; **Step 5: Run** → PASS; **Step 6: Commit** `Add factor B vault second secret source (HELLO5)`.

## Task 7: HELLO6 — Firmatario delle regole con presenza (Hello/TPM)

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza · **Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Trust/Hello/HelloRuleSetSigner.cs`, `.../Hello/Windows/PassportKey.cs` (P/Invoke condiviso
  con `PassportVaultKey` di Task 6: un solo file per il KSP Passport)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/Hello/HelloRuleSetSignerTests.cs`, `.../Hello/PassportKeyTests.cs` (Slow)

**Interfaces:**
- Consumes: `IRuleSetSigner` con `Assurance == SignerAssurance.UserPresence`, `SignAsync` e `Verify` (P1 Task 8; nessuna interfaccia
  a parte), `BodySha256` delle regole (P1); `HomePcEnrollment` (Task 3).
- Produces:
```csharp
public interface IPassportKey { bool IsHardware { get; } byte[]? PublicKeySpki(); byte[]? SignPkcs1(ReadOnlySpan<byte> digest32, nint hwnd); }
[SupportedOSPlatform("windows")] public sealed class PassportKey(string keyName) : IPassportKey;   // "Ryzhuk-Rules-v1"
public sealed class HelloRuleSetSigner(IPassportKey key, byte[] enrolledSpki, IConsoleWindowSource window) : IRuleSetSigner;   // Assurance == UserPresence
public interface IConsoleWindowSource { nint Handle { get; } }    // HWND per il prompt; 0 se M9 dice che basta
```
Regole: `KeyId = "hello:" + primi 8 byte esadecimali di SHA-256(SPKI)`. `SignAsync(bodySha256)` accetta solo 32 byte e chiama il KSP Passport,
che chiede il PIN (o l'impronta) a ogni firma (M11); PIN annullato, chiave assente, `IsHardware == false` o eccezione nativa →
`PresenceUnavailableException` (mai un ripiego su Ed25519 o DPAPI). `Verify` usa solo la SPKI registrata (RSA PKCS#1 v1.5, SHA-256)
e non apre mai il KSP, così il caricamento delle regole non chiede il PIN. La SPKI entra in `HomePcEnrollment.RulesKeySpki` al primo `ToggleFactor`
di B (in `Shadow`) ed è quella che P1 controlla al caricamento delle regole `Enforce`.
- [ ] **Step 1: Write the failing tests** in `HelloRuleSetSignerTests` (chiave RSA finta in memoria): `HelloRuleSigner_SignsAndVerifies`;
  `HelloUnavailable_RefusesToSign` (finta che restituisce `null`); `SoftwareKey_IsRefused` (`IsHardware == false`);
  `Verify_OtherBody_Fails`; `Verify_DoesNotTouchKey` (contatore di chiamate a 0); `Sign_RejectsNon32ByteInput`;
  `KeyId_IsSpkiFingerprint`; e con `RuleChangeService` di P1: `ShadowToEnforce_WithHelloSigner_IsSignedAndLoads`,
  `ShadowToEnforce_WhenHelloUnavailable_IsRefused`.
- [ ] **Step 2: Write the failing tests** in `PassportKeyTests` (Slow, skip se `RYZHUK_HELLO_INTERACTIVE != "1"`): `RealHello_SignTwice_BothVerify`.
- [ ] **Step 3: Run** build e `… -Filter "FullyQualifiedName~HelloRuleSetSignerTests|FullyQualifiedName~PassportKeyTests"` → FAIL.
- [ ] **Step 4: Implement**; **Step 5: Run** → PASS; **Step 6: Commit** `Add presence-gated Windows Hello rule signer (HELLO6)`.

## Task 8: HELLO7 — Endpoint, origine `localhost`, DI

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza · **Files:**
- Create: `src/Ryzhuk.Assistant.Api/Endpoints/HelloEndpoints.cs`, `src/Ryzhuk.Assistant.Api/Trust/ListeningRelyingPartySource.cs`,
  `src/Ryzhuk.Assistant.Core/Security/Trust/Hello/HelloServiceCollectionExtensions.cs`
- Modify: `src/Ryzhuk.Assistant.Tray.Core/LoginLinkBuilder.cs` (host `localhost`), `src/Ryzhuk.Assistant.Core/DependencyInjection.cs`
  (una chiamata `services.AddHello()` subito dopo `AddTrust()`), `src/Ryzhuk.Assistant.Api/Endpoints/TrustEndpoints.cs` (route sotto)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Trust/Hello/HelloEndpointsTests.cs` (`[Trait("Category","Slow")]`, schema di `TrustEndpointsTests`)

**Interfaces:**
- Consumes: `ITrustEngine`, `RuleChangeService.Request`, `RuleChangeRequest`, `ChangeKind.ToggleFactor`, `OwnerRouteKit`, `TrustEndpoints` (P1); Task 2-6.
- Produces: `public static IServiceCollection AddHello(this IServiceCollection services);` e le route sotto `/v1/assistant/trust/b`:

| Route | Corpo → risposta |
|---|---|
| `POST /registration/options` | `{}` → `{challenge, rp:{id:"localhost"}, user:{id,name:"owner"}, attestation:"direct", authenticatorSelection:{authenticatorAttachment:"platform", userVerification:"required", residentKey:"discouraged"}, pubKeyCredParams:[-257,-7], extensions:{prf:{}} se WebAuthnPrf}` |
| `POST /registration` | `{client_data_json, attestation_object}` → verifica Task 2; poi `RuleChangeService.Request(new RuleChangeRequest(regole con B in `EnabledFactors`, …), proof)` (il diff dà `ToggleFactor`); 200 `{decision}` o 400 `{failure}` |
| `POST /assertion/options` | `{challenge_id}` → `{challenge: base64url(ChallengeDigest), rpId:"localhost", allowCredentials:[id], userVerification:"required"}` |

La prova va poi in `POST /v1/assistant/trust/challenges/{id}/proofs` di P1 con `{factor:"B", payload:<JSON di PasskeyProofPayload>}`.
Regole: `ListeningRelyingPartySource` dà `Origin = "http://localhost:" + porta reale di ascolto` (la stessa che controlla
`OwnerBearerAuthMiddleware`), mai da `Host` o `Origin` della richiesta. La sfida di registrazione è casuale (32 byte), monouso, scade in
5 min, legata alla sessione del pannello. Registrare una nuova passkey quando una c'è già è `ToggleFactor` (in `Enforce` §10 dà l'attesa).
Route fuori da `localhost` (richiesta su `127.0.0.1`) → 409 `use_localhost_origin`. `AddHello()` registra `PasskeyFactorVerifier` come
`IFactorVerifier`, `TpmComponentProbe` come `ITrustComponentProbe`, `HomePlaceEvidenceProvider` tre volte come `IPlaceEvidenceProvider` (una per `Signal`),
`IVaultSecondSecretSource` e `HelloRuleSetSigner` come `IRuleSetSigner` (`UserPresence`); su non-Windows registra le versioni che rispondono `Unavailable`/`false`.
- [ ] **Step 1: Write the failing tests** in `HelloEndpointsTests` (host di test, radice temporanea, `SyntheticAuthenticator`, finti per
  `IPcDeviceKey`/`IPeerSessionLocator`/`INetworkFingerprintSource`): `Registration_Valid_RequestsToggleFactor`;
  `Registration_ReplayedChallenge_IsRejected`; `Registration_On127Host_Returns409`; `AssertionOptions_ChallengeIsDigestOfChallenge`;
  `ProofB_AtCasa_GivesL2`; `ProofB_NotConsole_DoesNotRaiseLevel`; `OriginHeaders_AreIgnored` (VO-02: `X-Ryzhuk-Origin-Type: console` +
  peer finto non console → `place == "sconosciuto"`); `NonWindowsRegistration_IsUnavailable`; `LoginLink_UsesLocalhost` (test di `LoginLinkBuilder`).
- [ ] **Step 2: Run** build e `… -Filter "FullyQualifiedName~HelloEndpointsTests|FullyQualifiedName~LoginLinkBuilderTests"` → FAIL.
- [ ] **Step 3: Implement**; **Step 4: Run** → PASS, più `FullyQualifiedName~TrustEndpointsTests` ancora verde; **Step 5: Commit** `Add factor B endpoints, localhost relying party and DI wiring (HELLO7)`.

## Task 9: HELLO8 — Pannello «PC di casa»

**Agent:** implementatore-pannello-script · **Reviewer:** revisore-sicurezza · **Files:**
- Create: `src/Ryzhuk.Assistant.Api/Panels/HelloPanel.cs` (stesso schema di `PermessiPanel.cs`: `Css`, `SectionHtml`, `Script`)
- Modify: `src/Ryzhuk.Assistant.Api/Endpoints/DashboardEndpoints.cs` (sezione e script) · Test: `tests/Ryzhuk.Assistant.Tests/Panels/HelloPanelTests.cs`

**Interfaces:**
- Consumes: route di Task 8; `POST /trust/challenges` e `/challenges/{id}/proofs` di P1.
- Produces: sezione `#pc-casa` con due pulsanti, «Registra questo PC» e «Conferma con Windows Hello», e una riga di stato.

Regole: base64url ↔ `ArrayBuffer` con funzioni proprie; `navigator.credentials.create/get` con le opzioni del server così come sono;
nessun `innerHTML`, solo `createElement`/`textContent`; nessun gestore inline; CSS sotto `#pc-casa`; intestazioni d'origine del pannello
come gli altri pannelli. Su `127.0.0.1` la sezione mostra solo un collegamento a `http://localhost:<porta>` e nessun pulsante. Errori
del browser (`NotAllowedError` = annullato) → testo «Annullato» e nessun nuovo tentativo automatico.
- [ ] **Step 1: Write the failing tests** in `HelloPanelTests`: `Script_HasNoInnerHtml`; `Css_IsScopedToPcCasa`; `Section_HasBothButtons`;
  `Script_SendsFactorB`; `Script_On127_ShowsOnlyLocalhostLink`.
- [ ] **Step 2: Run** build e `… -Filter "FullyQualifiedName~HelloPanelTests"` → FAIL. **Step 3: Implement**. **Step 4: Run** → PASS.
- [ ] **Step 5:** Smoke del pannello come da `implementatore-pannello-script` (dati temporanei, mai reali); **Step 6: Commit** `Add home PC panel section for Windows Hello passkey (HELLO8)`.

## Dopo l'ultimo task

- Gate completo verde (`powershell -NoProfile -File scripts/verify.ps1`), riga di riepilogo nel rapporto.
- Registrazione reale (owner alla console, una volta, in `Shadow`): «Registra questo PC» registra passkey, chiave PCP, rete e chiave delle regole.
- Consegna al sotto-piano 4: `IVaultSecondSecretSource` (B) e la sonda `Tpm`. Il passaggio a `Enforce` resta dell'owner.

## Self-review

1. **Copertura.** VO-05: UV (T2, T3), altra origine (T2), non TPM (T2), B fuori da Casa (T3, T8). VO-02 (T5, T8). VO-10 sonda `Tpm` (T4).
   `Shadow → Enforce` con presenza (T7). VO-11 parte B (T6; il sigillo PCP è del sotto-piano 4). §5 Casa (T5). §4 PRF/PKCS#1 (T1, T6).
2. **Passi.** Ogni test ha nome e attesa; corpi all'implementatore, tranne regole crittografiche e formati.
3. **Tipi.** Nomi uguali in tutti i task; i tipi di P1 con i nomi di P1; il posto lo risolve solo il motore (T3, T5, T8 via provider).
4. **Review Focus.** Ogni riga ha il suo test (T2, T2, T5, T4, T3). 5. **Proporzione.** Firme, regole e nomi di test, non codice.

## Decisioni prese dove la spec lascia spazio

- **Niente TFM Windows in Core**: P/Invoke a NCrypt (stesso KSP Passport e stesso PIN di `KeyCredentialManager`, che resta nello spike);
  se lo spike sceglie `HelloSignatureHkdf` serve un adattatore nel Tray.
- **Prova di B per i livelli = passkey del pannello**: unica con attestazione TPM verificabile dal server e legata all'origine (§4).
  Le chiavi Passport native servono al caveau e alla firma delle regole.
- **Origine canonica `http://localhost:<porta>`**: un rpId non può essere un indirizzo IP. `127.0.0.1` resta valido per il resto.
- **CBOR fatto in casa con `System.Formats.Cbor`** invece di `Fido2NetLib`: meno dipendenze di terzi nel percorso di sicurezza.
- **PC cablato**: Casa con il solo MAC del gateway; con Wi-Fi anche SSID se leggibile (M10 decide).
- **Controllo remoto** che rispecchia la console: elenco chiuso di processi noti → niente Casa (euristica, il PIN resta comunque fisico).
- **Contatore 0 sempre** (comune su Hello) accettato: il replay lo ferma la sfida monouso di P1.
- **Registro** `home-pc.json` firmato dal firmatario attivo, scritto solo a un `ToggleFactor`; il contatore WebAuthn sta in `FactorState`.
- **Firmatario `Enforce`** = chiave Passport RSA a parte (PKCS#1 v1.5, PIN a ogni firma): la passkey firma solo dati WebAuthn, non un `BodySha256`.
- **Blocco** di B: 5 errori → 15 min, come C, oltre all'anti-martellamento del TPM.

## Richieste a P1

- **Numerazione.** P1 chiama «sotto-piano 3» il B e «2» l'A; questo piano è il 2 per il coordinatore. Allineare «Consegne». *Risolta in P1 finale (`8cc8617d`): 2 = B, 3 = A.*
- **Più `IPlaceEvidenceProvider`** nel motore: manca la regola di fusione. Proposta: OR campo per campo, ogni provider imposta solo i campi
  che prova (qui `ConsoleSession`, `PcDeviceKeyVerified`, `HomeNetworkMatched`). *Risolta in P1 finale (`8cc8617d`): un `Signal` per provider, OR dei `Signal`
  che attestano (Task 10).*
- **`POST /challenges/{id}/proofs`** accetti `factor:"B"` con `payload` JSON fino a 8 KiB (byte UTF-8); commento di `FactorProof.Payload` idem.
- **Legame del registro**: in alternativa al file firmato, un campo `FactorBindings` (impronte per fattore) nel corpo firmato delle regole.
- **Commento della sonda** `Tpm: sotto-piano 3` → «sotto-piano 2 (B)». *Risolta in P1 finale (`8cc8617d`): `Tpm: sotto-piano 2`.*
- **Nome del firmatario con presenza**: qui `IPresenceRuleSetSigner : IRuleSetSigner` con `Sign` che può lanciare
  `PresenceUnavailableException`; P1 dia il nome definitivo e dove si registra la SPKI controllata al caricamento. *Risolta in P1 finale (`8cc8617d`): nessuna interfaccia a parte,
  `IRuleSetSigner` con `Assurance == UserPresence` e `SignAsync`; resta aperto come P1 tratta un `SignAsync` che lancia
  `PresenceUnavailableException` e dove sta la SPKI.*
- **`RuleChangeService.Request` senza `Place`** dopo la revisione: Task 3 e 8 usano la firma aggiornata di P1. *Risolta in P1 finale (`8cc8617d`): `Request(RuleChangeRequest change, OperationProof? proof)`.*
- **Allineamento col sotto-piano 4**: `IVaultSecondSecretSource` nasce qui (Task 6); il caveau la consuma senza ridefinirla.

## Esito dello spike

_Da compilare in Task 1 con le righe `M1`…`M11` e la decisione di ogni regola._

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-01 | Carlo (subagente) | Prima stesura del sotto-piano 2 di 5 (fattore B) dalla spec approvata; spike in testa; in attesa di revisione. |
| 2026-11-01 | Carlo (subagente) | Adattato alla revisione di P1: posto risolto solo nel motore, verificatori senza prove, nuovo Task 7 (firmatario delle regole con presenza Hello/TPM per `Enforce`). |
| 2026-11-01 | Carlo (coordinatore) | Allineato a P1 approvato (`8cc8617d`): `IPlaceEvidenceProvider` con un `Signal` (tre istanze di `HomePlaceEvidenceProvider`), `PlaceSignal`, firmatario `IRuleSetSigner` `UserPresence` con `SignAsync` al posto di `IPresenceRuleSetSigner`, `RuleChangeRequest`; richieste a P1 risolte segnate. |
