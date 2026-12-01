# Verifica dell'owner, sotto-piano 4 di 5: il caveau — Implementation Plan

| Data | Stato | Autore |
|---|---|---|
| 2026-11-01 | proposta | Carlo (coordinatore), stesura di un subagente |

> **For agentic workers:** REQUIRED SUB-SKILL: use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans
> to run this plan task by task. Every task is one run: brief from this file with `docs/process/briefs/` + `scripts/context-pack.ps1`,
> `scripts/lint-brief.ps1` must print `BRIEF OK`, reviewer from `scripts/pick-reviewer.ps1`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Costruire il caveau cifrato (compartimento «Segreti»): una chiave AES-256-GCM per ogni versione di ogni voce, chiave principale
sigillata nel TPM e aperta solo insieme al segreto del fattore B o A, recupero 2 su 3 con SLIP-39, carte con CVV mostrate solo con la
regola della zona e la firma dell'operazione, ogni accesso nel registro. Dà a P1 il seme TOTP, la sonda `Vault` e il contatto
dell'allarme silenzioso.

**Spec:** `docs/superpowers/specs/2026-11-01-verifica-owner-design.md` (approvata 2026-11-01): §3.4-§3.7, §4 (seme di C), §7.2 (righe
«vedere»), §8.1, §8.2, §10 (recupero su PC nuovo), §11 (contatto P1), §12 (righe `LocalSecretBox`, `QuarantinedVault`, MU-24), §13 VO-11,
VO-12, VO-13 (e la parte caveau di VO-10 e VO-17). Vincoli dal design unificato `2026-10-31-memoria-unica-design.md`: O5 e MU-24 con le
note datate 2026-11-01, MU-25, MU-29, MU-33, MU-97, O10. Questo piano **realizza SEGRETI1A** (criteri riletti in «Decisioni»).

**Architecture:** Namespace nuovo `Ryzhuk.Assistant.Core.Security.Vault` (cartella `src/Ryzhuk.Assistant.Core/Security/Vault/`, percorso
di sicurezza). Gerarchia delle chiavi: valore → DEK per versione (AES-256-GCM) → chiave principale MK → KEK di uno *slot*. Slot A e B:
`KEK = HKDF-SHA256(T ‖ F)`, dove T è un segreto di 32 byte sigillato da una chiave RSA non esportabile del TPM (Microsoft Platform Crypto
Provider) e F è il segreto del fattore (P2 per A, P3 per B). Slot di recupero: `KEK = HKDF(R)`, con R diviso in 3 quote SLIP-39 (soglia 2).
Il TPM da solo non dà F, F da solo non dà T, un disco copiato non ha la chiave del TPM. Il caveau è una libreria in-process: la ospita
il processo dell'archivista (`NT SERVICE\RyzhukArchivist`, MU-97), e `ArchivistHostGuard` rifiuta di aprirlo altrove. Ogni lettura di un
valore passa da `IZoneAuthorizer` (P1) e restituisce il valore solo dentro una callback, mai come oggetto.

**Tech Stack:** .NET 10 / C#, BCL `System.Security.Cryptography` (`AesGcm`, `HKDF`, `HMACSHA256`, `PBKDF2` per SLIP-39, `RSACng`/`CngKey`
con `CngProvider("Microsoft Platform Crypto Provider")`), `System.Security.AccessControl` per la DACL, Microsoft.Data.Sqlite via
`SqliteConnectionFactory`, xUnit + Xunit.SkippableFact 1.5.23 (già presenti). Nessun pacchetto NuGet nuovo.

---

## Global Constraints

- Vincoli di P1 (`2026-11-01-verifica-owner-p1-motore.md`, «Global Constraints») validi anche qui: .NET 10, warnings = errori, regole
  `.claude/rules/csharp.md`, `tests.md`, `security.md`, `sqlite-store.md`, `implementer-discipline.md`; gate solo da `scripts/verify.ps1`;
  `TimeProvider` iniettato (`MutableClock` di P1); fail closed; codice e commit in inglese.
- Primitive (§15): solo AES-256-GCM (nonce 12 byte casuali, tag 16 byte), HKDF-SHA256, HMAC-SHA256, RSA-2048 OAEP del TPM, SLIP-39. Nessun
  algoritmo proprio. MK, T, R, DEK, F: **32 byte**. AAD sempre a campi con lunghezza prefissata (4 byte big-endian), etichette
  `"ryzhuk-vault-val-v1"`, `"…-dek-v1"`, `"…-mk-v1"`, `"…-kek-v1"`, `"…-rec-v1"`, `"…-meta-v1"`.
- Il TPM da solo non apre mai niente (VO-11); il fattore C non apre il caveau (solo A o B, §8.2).
- SLIP-39: segreto di 256 bit (33 parole per quota), **1 gruppo, soglia 2 su 3**, `extendable = true`, `iteration_exponent = 1`, passphrase
  vuota. Quote: foglio stampato, USB offline, telefono (§8.2). Le quote non si scrivono mai su disco, log, audit o eccezioni.
- Recupero su un PC nuovo: attesa **24 h** con avvisi (`DelayPolicy.For(ChangeKind.RecoveryOnNewPc, …)`, §10); sullo stesso PC: subito.
- Sblocco valido **8 h** (`VaultOptions.DefaultUnlockLifetime`), poi la MK si azzera; si azzera subito con l'allarme rosso o dopo l'invio
  dell'allarme silenzioso (in quel caso resta la facciata con le esche, Task 7).
- Interfaccia di P1 dopo la sua revisione di sicurezza (messaggio del coordinatore, 2026-11-01): (1) la modalità `Shadow` vale **solo**
  per `ControlPlaneGate`; le zone `accounts` e `cards` applicano sempre la regola. (2) Posto e livello li risolve solo il motore: il caveau
  non accetta mai `Place`, `TrustSnapshot` o `OperationProof` dal chiamante; passa a `IZoneAuthorizer` il testo che costruisce lui e
  l'**id** della prova, e il motore confronta ogni campo. (3) `ZoneAuthorization.Unavailable` → il caveau rifiuta, per ogni operazione.
  (4) Sotto costrizione (`IRedAlarm.Current == LockdownKind.Duress`) il caveau si comporta come dopo una prova vera ma non consegna mai
  valori veri: dà **esche** (Task 6).
- Vedere un valore: sempre `IZoneAuthorizer` con `ZoneOperation.Reveal` **e** una prova d'operazione consumata dal motore per quel testo,
  anche se l'owner allenta la cella (VO-13 «sempre»). Zone: `cards` per le carte, `accounts` per password/token/chiavi/seme,
  `personal` (zona ignota → `Strongest`) per contatti e dati personali.
- Ogni sblocco, uso, rifiuto e recupero → `AuditLedger.Write` con azione `vault.*`, scritto **prima** di decifrare; se l'audit fallisce il
  valore non si decifra. `detail` contiene id, tipo, zona, op, esito e SHA-256 del testo dell'operazione, mai valori, quote o MK.
- Test: nessun segreto reale. Valori generati con `RandomNumberGenerator` o finti evidenti; il numero di carta di prova pubblico
  `4111…1111` si costruisce per concatenazione nel test (gitleaks). Test con il TPM vero: `[Trait("Category","Slow")]` + `[SkippableFact]`
  con `Skip.IfNot(OperatingSystem.IsWindows() && sealer.IsAvailable())`; chiavi di test chiamate `Ryzhuk.Vault.test-<guid>` e cancellate in `finally`.
- Mai il percorso reale del compartimento: i test usano radici temporanee (`TestDirectories.DeleteRecursive`, `CopyRecursive`).
- Revisore di ogni task: **`revisore-sicurezza`** (confermare con `powershell -NoProfile -File scripts/pick-reviewer.ps1 -FromGit`, citarne l'ultima riga).
- Diff per task ≤ ~450 righe, test compresi.

## Review Focus

1. **Crash a metà rotazione o a metà recupero**: resta lo stato vecchio, leggibile. Test in Task 4 `RotateFaultBetweenSteps_OldVersionStillReadable`
   e in Task 8 `RecoveryFaultBeforeCommit_LeavesVaultUnchanged`.
2. **Allarme rosso o costrizione durante una lettura in corso**: dopo l'allarme nessuna callback riceve un valore vero. Test in Task 6
   `RedAlarmDuringReveal_NoValueAfterLock` e `DuressDuringReveal_CallbackGetsDecoy`.
3. **Nome di carta ostile** (U+202E per far vedere al telefono altre 4 cifre, controlli, oltre 100 caratteri): rifiutato alla creazione,
   perché finisce nel testo da firmare. Test in Task 1 `ItemName_RejectsBidiControlAndOversize`.
4. **Quote battute male** (maiuscole, spazi doppi, una parola sbagliata, la stessa quota due volte, quote di un altro caveau): errore chiaro,
   mai un segreto sbagliato. Test in Task 2 `ChecksumError_IsInvalidShare`, Task 8 `SameShareTwice_IsNotEnough`, `SharesFromOtherVault_WrongVault`.
5. **Valore che trapela** in `ToString`, eccezioni, audit, DB o WAL (anche base64 e URL encoding). Test in Task 6 `ValueNeverAtRestOrInAudit`
   e in Task 1 `SecretValue_ToStringIsRedacted`.

## Task DAG

| Task | ID | DependsOn | Diff stimato | VO |
|---|---|---|---|---|
| 1 | VAULT1 — tipi, `SecretValue`, regole dei valori, `VaultCrypto` | P1 TRUST1 | ~350 | 11 (base), 13 (CVV) |
| 2 | VAULT2 — SLIP-39 | nessuno | ~450 | 12 |
| 3 | VAULT3 — `ITpmSealer` e Platform Crypto Provider | VAULT1 | ~250 | 11 |
| 4 | VAULT4 — `VaultStore` (SQLite) | VAULT1 | ~380 | 11, MU-25, MU-33 |
| 5 | VAULT5 — `VaultKeyring`: inizializzazione, sblocco, slot | VAULT2, 3, 4, P1 TRUST7 | ~420 | 11 |
| 6 | VAULT6 — `VaultService`: vedere, usare, guardia del processo, sonda | VAULT5, P1 TRUST9 | ~450 | 13, 10, 17 |
| 7 | VAULT7 — costrizione: esche al posto dei valori | VAULT6 | ~300 | 13, §11 |
| 8 | VAULT8 — recupero 2 su 3, profilo pulito, seme TOTP, allarme silenzioso, DI | VAULT7, P1 TRUST6-7 | ~420 | 12 |

Task 2 va in parallelo con 1, 3 e 4. Il supporto ai test `tests/Ryzhuk.Assistant.Tests/Security/Vault/VaultTestSupport.cs` lo crea Task 1
(`FakeFactorSecretSource`), lo estendono Task 3 (`FakeTpmSealer`) e Task 6 (`VaultTestHarness`).

## Codice esistente: cosa si riusa e cosa si supera

- `LocalSecretBox` (DPAPI `CurrentUser`): **non** usato dal caveau, perché legherebbe le chiavi all'utente `volob`, che è anche quello degli
  agenti (O10). Resta per i segreti di basso valore del prodotto (§8.2, §12).
- `OwnerTokenStore`: invariato. Copiare `owner.token` e `audit.key` nel caveau (MU-98) è di ARCPROD1, che userà `VaultItemKind.Token`.
- `QuarantinedVault`: si riusa lo **schema** (handle opaco da `RandomNumberGenerator`, esadecimale minuscolo, rivelazione solo `internal`,
  fail closed), non il codice: `VaultItemId` = `"S-"` + 16 esadecimali, segnaposto `⟦segreto:S-…⟧` (§9.2, MU-26).
- MU-24 nella forma del 2026-10-31 (chiave legata all'utente Windows + una chiave di recupero) è **superato** da questo piano, come dice
  la nota datata su MU-24.

---

## Task 1: VAULT1 — Tipi, `SecretValue`, regole dei valori, `VaultCrypto`

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Vault/VaultModels.cs`, `.../Vault/SecretValue.cs`, `.../Vault/VaultValueRules.cs`, `.../Vault/VaultCrypto.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Vault/VaultValueRulesTests.cs`, `.../Vault/VaultCryptoTests.cs`, `.../Vault/VaultTestSupport.cs`

**Interfaces:**
- Consumes: `FactorId` (P1 TRUST1).
- Produces:
```csharp
namespace Ryzhuk.Assistant.Core.Security.Vault;
public enum VaultItemKind { Password, Token, TotpSeed, Key, Card, Contact, PersonalData }
public readonly record struct VaultItemId(string Value) {            // "S-" + 16 hex minuscoli
    public static VaultItemId New(); public static bool TryParse(string? text, out VaultItemId id);
    public string Placeholder { get; }                                // "⟦segreto:S-…⟧"
}
public sealed record VaultItemInfo(VaultItemId Id, VaultItemKind Kind, string Name, string? UsedWhere, string? OriginId, string? SystemRole,
    int Version, DateTimeOffset CreatedAt, DateTimeOffset LastRotatedAt, string? CardLast4, string? CardExpiry);   // la scheda (MU-25)
public abstract record VaultNewItem(VaultItemKind Kind, string Name, string? UsedWhere, string? OriginId, string? SystemRole) {
    public sealed record Secret(VaultItemKind Kind, string Name, string? UsedWhere, string? OriginId, string? SystemRole, SecretValue Value) : VaultNewItem(Kind, Name, UsedWhere, OriginId, SystemRole);
    public sealed record Card(string Name, string? UsedWhere, string? OriginId, SecretValue Number, SecretValue Cvv, string Holder, string Expiry) : VaultNewItem(VaultItemKind.Card, Name, UsedWhere, OriginId, null);
    public sealed record Contact(string Name, string? OriginId, string? SystemRole, string Channel, SecretValue Address) : VaultNewItem(VaultItemKind.Contact, Name, null, OriginId, SystemRole);
}
public static class VaultSystemRoles { public const string TotpSeedC = "totp-seed-c", SilentAlarmContact = "silent-alarm-contact"; }
public sealed class VaultException(string code) : Exception(code) { public string Code { get; } = code; }
public sealed class SecretValue : IDisposable {                       // byte pinnati, azzerati in Dispose
    public static SecretValue FromBytes(ReadOnlySpan<byte> bytes); public static SecretValue FromUtf8(string text);
    public ReadOnlySpan<byte> Span { get; }                           // dopo Dispose → ObjectDisposedException
    public int Length { get; } public override string ToString();     // "[secret]"
}
public static class VaultValueRules {
    public const int MaxValueBytes = 65536, MaxNameChars = 100;
    public static string NormalizeName(string name);                  // NFC; VaultException("invalid_name")
    public static byte[] EncodeCard(VaultNewItem.Card card, out string last4);   // JSON {"number","cvv","holder"}; VaultException("invalid_card")
    public static byte[] EncodeContact(VaultNewItem.Contact contact);           // JSON {"name","channel","address"}
    public static void ValidateSecret(VaultItemKind kind, ReadOnlySpan<byte> value);   // TotpSeed: 20 byte; altri 1..65536
}
public sealed record SealedBytes(byte[] Nonce, byte[] Ciphertext, byte[] Tag);
public static class VaultCrypto {
    public static byte[] Aad(string label, params string[] fields);  // label + campi UTF-8 con lunghezza a 4 byte big-endian
    public static SealedBytes Seal(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> aad);
    public static bool TryOpen(ReadOnlySpan<byte> key, SealedBytes sealed, ReadOnlySpan<byte> aad, out SecretValue? plaintext);
    public static byte[] DeriveSlotKek(ReadOnlySpan<byte> tpmPart, ReadOnlySpan<byte> factorSecret, ReadOnlySpan<byte> salt, string vaultId, string slotId, FactorId factor);
    public static byte[] DeriveRecoveryKek(ReadOnlySpan<byte> recoverySecret, ReadOnlySpan<byte> salt, string vaultId);
    public static byte[] DeriveMetaKey(ReadOnlySpan<byte> masterKey, string vaultId);   // HMAC delle righe di slot e meta
}
```
Regole: nome NFC, 1-100 caratteri, rifiutati `Cc`, `Cf` (U+200B-U+200F, U+202A-U+202E, U+2066-U+2069) e NUL, perché il nome entra nel
testo da firmare (§6.3). Carta: numero di 12-19 cifre ASCII con Luhn valido, CVV di 3-4 cifre, titolare 1-100 caratteri con le stesse
regole del nome, scadenza `MM/AA` con mese 01-12; le ultime 4 cifre si **ricavano** dal numero. Canale del contatto: `telegram` o `sms`.

- [ ] **Step 1: Write the failing tests** in `VaultValueRulesTests`: `Card_Last4IsDerivedFromNumber`; `Card_RejectsBadLuhn`, `Card_RejectsCvvOf2Or5Digits`,
  `Card_RejectsExpiry13`; `ItemName_RejectsBidiControlAndOversize` (U+202E, U+0007, NUL, 101 caratteri); `TotpSeed_MustBe20Bytes`;
  `Value_Over64KiB_IsRejected`; `Contact_RejectsUnknownChannel`; `ItemId_FormatAndPlaceholder` (`TryParse("S-0123456789abcdef")` vero,
  maiuscole/lunghezza diversa falso, `Placeholder == "⟦segreto:S-0123456789abcdef⟧"`); `SecretValue_ToStringIsRedacted`;
  `SecretValue_AfterDispose_Throws`.
- [ ] **Step 2: Write the failing tests** in `VaultCryptoTests`: `SealOpen_RoundTrip`; `OpenWithOtherAad_Fails`; `OpenWithFlippedCiphertextBit_Fails`;
  `Aad_IsUnambiguous` (`Aad("x","ab","c")` ≠ `Aad("x","a","bc")`); `SlotKek_DependsOnBothTpmPartAndFactorSecret` (cambiare un byte di
  T o di F cambia la KEK); `Nonces_AreUnique` (1000 sigilli, nonce tutti diversi).
- [ ] **Step 3: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~VaultValueRulesTests|FullyQualifiedName~VaultCryptoTests"` → FAIL; citare una riga rossa per test.
- [ ] **Step 4: Implement** i quattro file e `FakeFactorSecretSource` in `VaultTestSupport.cs` (HMAC-SHA256 di una chiave casuale per istanza sul `Salt`).
- [ ] **Step 5: Run** lo stesso filtro → PASS.
- [ ] **Step 6: Commit** `Add vault item types, secret value, value rules and vault crypto helpers (VAULT1)`.

---

## Task 2: VAULT2 — SLIP-39

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Vault/Slip39.cs`, `.../Vault/Slip39Wordlist.cs`, `.../Vault/slip39-wordlist.txt` (EmbeddedResource
  in `Ryzhuk.Assistant.Core.csproj` con `LogicalName="Ryzhuk.Assistant.Core.Security.Vault.slip39-wordlist.txt"`)
- Create: `tests/Ryzhuk.Assistant.Tests/Security/Vault/slip39-vectors.json` (`None … CopyToOutputDirectory="PreserveNewest"` nel csproj dei test)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Vault/Slip39Tests.cs`

**Interfaces:**
- Consumes: niente.
- Produces:
```csharp
public static class Slip39 {
    public static IReadOnlyList<SecretValue> SplitSingleGroup(ReadOnlySpan<byte> masterSecret, int threshold, int count,
        bool extendable = true, int iterationExponent = 1);           // qui sempre 2 su 3; mnemonic UTF-8 in SecretValue
    public static SecretValue Combine(IReadOnlyList<string> mnemonics, string passphrase = "");   // Slip39Exception
}
public enum Slip39Error { InvalidWord, InvalidChecksum, InvalidLength, InvalidPadding, NotEnoughShares, MismatchedShares, DuplicateShare, InvalidDigest }
public sealed class Slip39Exception(Slip39Error error) : Exception(error.ToString()) { public Slip39Error Error { get; } = error; }
```
Implementazione secondo la specifica SLIP-0039 di SatoshiLabs: RS1024 con la stringa di personalizzazione `"shamir"` (o `"shamir_extendable"`),
cifrario di Feistel a 4 giri con PBKDF2-HMAC-SHA256 (`2500 << e` iterazioni per giro), Shamir su GF(256) con quota digest all'indice 254 e
segreto al 255. `Combine` gestisce anche più gruppi, così passano tutti i vettori ufficiali; `SplitSingleGroup` basta al caveau. Input
normalizzato: minuscole, spazi multipli compressi; una quota con lo stesso indice due volte → `DuplicateShare`. Fonti da copiare tali e
quali (pubbliche, MIT): elenco di 1024 parole di `satoshilabs/slips` (`slip-0039/wordlist.txt`) e `vectors.json` di `trezor/python-shamir-mnemonic`.
Se gitleaks segnala il file dei vettori, aggiungere le impronte a `.gitleaksignore` con il commento `public SLIP-39 test vectors`.

- [ ] **Step 1: Write the failing tests** in `Slip39Tests`: `Wordlist_Has1024SortedWordsAndPinnedSha256` (SHA-256 del file scritto nel test);
  `OfficialVectors_ValidCombineToMasterSecret` e `OfficialVectors_InvalidAreRejected` (`[Theory]` su `slip39-vectors.json`, passphrase
  `"TREZOR"` come nel file); `Split2of3_AnyTwoCombine` (segreto di 32 byte casuali, coppie (0,1), (0,2), (1,2) → byte identici);
  `Split2of3_Has33WordsPerShare`; `OneShare_IsNotEnough` (`NotEnoughShares`); `ChecksumError_IsInvalidShare` (una parola cambiata →
  `InvalidChecksum`); `MixedCaseAndDoubleSpaces_AreAccepted`; `SameShareTwice_IsDuplicate`; `SharesOfTwoSplits_AreMismatched`.
- [ ] **Step 2: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~Slip39Tests"` → FAIL.
- [ ] **Step 3: Implement** `Slip39`, `Slip39Wordlist` (lettura della risorsa una volta, ricerca binaria) e i due file di dati.
- [ ] **Step 4: Run** lo stesso filtro → PASS.
- [ ] **Step 5: Commit** `Add SLIP-39 split and combine with the official test vectors (VAULT2)`.

---

## Task 3: VAULT3 — `ITpmSealer` e Microsoft Platform Crypto Provider

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Vault/TpmSealer.cs`
- Modify: `tests/Ryzhuk.Assistant.Tests/Security/Vault/VaultTestSupport.cs` (`FakeTpmSealer`)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Vault/TpmSealerTests.cs` (contratto sul finto), `.../Vault/PlatformCryptoTpmSealerTests.cs` (`[Trait("Category","Slow")]`)

**Interfaces:**
- Consumes: `VaultException` (Task 1).
- Produces:
```csharp
public sealed record TpmSealed(string KeyName, string Padding, byte[] Blob);       // Padding: "oaep-sha256" | "oaep-sha1"
public interface ITpmSealer {
    bool IsAvailable();
    bool KeyExists(string keyName);
    TpmSealed Seal(string keyName, ReadOnlySpan<byte> secret);        // crea la chiave se manca
    SecretValue Unseal(TpmSealed sealed);                             // VaultException("tpm_unavailable"|"tpm_key_missing"|"tpm_unseal_failed")
    void DeleteKey(string keyName);
}
public sealed class PlatformCryptoTpmSealer : ITpmSealer;            // fuori da Windows IsAvailable() == false e ogni chiamata → tpm_unavailable
```
Windows: `new CngProvider("Microsoft Platform Crypto Provider")`; `CngKey.Create(CngAlgorithm.Rsa, keyName, …)` con `Length = 2048`,
`ExportPolicy = CngExportPolicies.None`, ambito **utente** (niente `MachineKey`: la chiave è dell'account che esegue, cioè l'archivista).
`RSACng.Encrypt/Decrypt` con `RSAEncryptionPadding.OaepSHA256`; se il TPM la rifiuta alla creazione, OAEP-SHA1, scritto in `Padding`.
`IsAvailable()` = il provider si apre (`CngKey.Exists` su un nome sonda dentro `try`); `CryptographicException` → false. Nome della chiave:
`"Ryzhuk.Vault." + vaultId` (+ `"." + n` per i risigilli del recupero). `FakeTpmSealer`: AES-GCM con una chiave casuale per istanza
(un'istanza = un PC), dizionario dei nomi creati, `SetAvailable(bool)`.

- [ ] **Step 1: Write the failing tests** in `TpmSealerTests` (sul finto): `SealUnseal_RoundTrip`; `OtherPcInstance_CannotUnseal` (VO-11:
  istanza nuova → `tpm_key_missing`); `Unavailable_Throws`; `DeletedKey_IsMissing`; `NonWindows_PlatformSealerIsUnavailable` (`Skip.If(OperatingSystem.IsWindows())`).
- [ ] **Step 2: Write the failing tests** in `PlatformCryptoTpmSealerTests` (TPM vero, saltano se manca): `RealTpm_SealUnseal_RoundTrip`;
  `RealTpm_KeyIsNotExportable` (`ExportPolicy == None` e l'esportazione `GenericPrivateBlob` lancia); `RealTpm_BlobUnderOtherKey_FailsToUnseal`;
  `RealTpm_DeletedKey_GivesTpmKeyMissing`.
- [ ] **Step 3: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~TpmSealerTests|FullyQualifiedName~PlatformCryptoTpmSealerTests"` → FAIL.
- [ ] **Step 4: Implement** `PlatformCryptoTpmSealer` (API Windows dietro `OperatingSystem.IsWindows()` e `[SupportedOSPlatform("windows")]`) e `FakeTpmSealer`.
- [ ] **Step 5: Run** lo stesso filtro → PASS, con i test del TPM vero **eseguiti** su questo PC (riga del riepilogo con 0 saltati citata).
- [ ] **Step 6: Commit** `Add TPM sealer on the Microsoft Platform Crypto Provider (VAULT3)`.

---

## Task 4: VAULT4 — `VaultStore` (SQLite)

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Vault/VaultStore.cs`, `.../Vault/VaultStoreRecords.cs`, `.../Vault/VaultOptions.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Vault/VaultStoreTests.cs`

**Interfaces:**
- Consumes: Task 1 (`SealedBytes`, `VaultItemInfo`, `VaultException`), Task 3 (`TpmSealed`); `SqliteConnectionFactory.Open(string)`.
- Produces:
```csharp
public sealed record VaultOptions(string RootDirectory, TimeSpan UnlockLifetime) {
    public static readonly TimeSpan DefaultUnlockLifetime = TimeSpan.FromHours(8);
    public string DatabasePath { get; }                               // <root>/vault.db
}
public enum VaultSlotKind { FactorA, FactorB, Recovery }
public enum VaultSlotState { Active, Staged }
public sealed record VaultMeta(string VaultId, int TpmGeneration, TpmSealed SealedTpmPart, byte[] Mac);
public sealed record VaultSlotRow(string SlotId, VaultSlotKind Kind, VaultSlotState State, int TpmGeneration, byte[] Salt, SealedBytes WrappedMasterKey,
    DateTimeOffset CreatedAt, DateTimeOffset? ActivatesAt, bool ActivationConfirmed, string? PendingId, byte[] Mac);
public sealed record VaultVersionRow(VaultItemId Id, int Version, SealedBytes WrappedDek, SealedBytes Value, DateTimeOffset CreatedAt);
public sealed class VaultStore(VaultOptions options, TimeProvider time) {
    public bool IsInitialized { get; }
    public void Initialize(VaultMeta meta, VaultSlotRow first, VaultSlotRow recovery);    // una transazione; già inizializzato → vault_exists
    public VaultMeta GetMeta(); public void ReplaceMeta(VaultMeta next, int expectedGeneration);   // compare-and-set
    public IReadOnlyList<VaultSlotRow> ListSlots(); public void UpsertSlot(VaultSlotRow slot); public bool DeleteSlot(string slotId);
    public bool ConfirmActivation(string slotId);
    public void InsertItem(VaultItemInfo info, VaultVersionRow first);
    public void AddVersion(VaultItemId id, VaultVersionRow next, DateTimeOffset rotatedAt);   // versione = ultima + 1, le vecchie restano (MU-33)
    public VaultItemInfo? GetItem(VaultItemId id); public VaultItemInfo? GetBySystemRole(string role);
    public IReadOnlyList<VaultItemInfo> ListItems(); public VaultVersionRow? GetVersion(VaultItemId id, int? version = null);
}
```
Schema versione 1: `meta` (una riga), `slots(slot_id PK)`, `items(id PK, kind, name, used_where, origin_id, system_role UNIQUE, last4, expiry,
created_at, last_rotated_at, version)`, `item_versions(item_id, version, PK(item_id, version))`; WAL. La radice deve essere assoluta e
non un reparse point (controllo a ogni apertura); DB illeggibile o versione ignota → `VaultException("vault_store_unavailable")`.
Gli abbinamenti (§9.1) li aggiunge il sotto-piano 5 con una migrazione additiva.

- [ ] **Step 1: Write the failing tests** in `VaultStoreTests`: `Initialize_Twice_IsRejected`; `AddVersion_KeepsOldVersionsReadable` (MU-33: v1 e v2
  entrambe presenti); `ReplaceMeta_IsCompareAndSet`; `SystemRole_IsUnique`; `RotateFaultBetweenSteps_OldVersionStillReadable` (eccezione
  iniettata dentro la transazione di `AddVersion` → `version` resta 1 e v1 si legge); `RootIsJunction_IsRefused` (`Skip.IfNot` Windows);
  `RowsHoldOnlyCiphertext` (un valore di prova di 64 byte casuali sigillato con una chiave di prova non compare in `vault.db` né `-wal`).
  Hostile pass: `MalformedRow_IsUnavailable` (`kind` ignoto), `OversizeName_IsRejected`, `SixteenConcurrentAddVersion_AreSerialized` (versioni 2..17
  senza buchi), `DuplicateItemId_IsRejected`, `NonAsciiCrLfAndNulInName_RoundTripOrReject` (NUL rifiutato); `UnknownSchemaVersion_IsUnavailable`.
- [ ] **Step 2: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~VaultStoreTests"` → FAIL.
- [ ] **Step 3: Implement** i tre file (SQL solo parametrico, una connessione per operazione, `BEGIN IMMEDIATE` per le scritture).
- [ ] **Step 4: Run** lo stesso filtro → PASS.
- [ ] **Step 5: Commit** `Add the vault SQLite store with versioned items and key slots (VAULT4)`.

---

## Task 5: VAULT5 — `VaultKeyring`: inizializzazione, sblocco, slot

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Vault/VaultKeyring.cs`, `.../Vault/VaultFactorSecretSource.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Vault/VaultKeyringTests.cs`

**Interfaces:**
- Consumes: Task 1-4; `AuditLedger.Write(...)`; da P1 `IRedAlarm`, `LockdownKind`.
- Produces (l'interfaccia stretta che danno **P2 per A** e **P3 per B**):
```csharp
public sealed record VaultSecretRequest(string VaultId, string SlotId, ReadOnlyMemory<byte> Salt, bool Enrolling);
public interface IVaultFactorSecretSource {                           // P2: FactorId.A (telefono); P3: FactorId.B (Windows Hello nel TPM)
    FactorId Factor { get; }
    ValueTask<SecretValue?> GetSecretAsync(VaultSecretRequest request, CancellationToken ct);   // 32 byte; null = prova non data
}
public enum VaultUnlockOutcome { Unlocked, NotInitialized, NoSlotForFactor, SecretUnavailable, WrongSecret, TpmUnavailable, TpmKeyMissing, Tampered, StagedNotYetActive }
public sealed class VaultRecoveryKit(IReadOnlyList<SecretValue> shares) : IDisposable { public IReadOnlyList<SecretValue> Shares { get; } }
public sealed class VaultKeyring(VaultStore store, ITpmSealer tpm, IEnumerable<IVaultFactorSecretSource> sources, VaultOptions options,
    IRedAlarm alarm, AuditLedger audit, TimeProvider time) {
    public bool IsDuressFacade { get; }                              // sblocco riuscito sotto costrizione: niente MK in memoria
    public bool IsInitialized { get; } public bool IsUnlocked { get; }
    public ValueTask<VaultRecoveryKit> InitializeAsync(FactorId firstFactor, CancellationToken ct);   // A o B; C → ArgumentException
    public ValueTask<VaultUnlockOutcome> UnlockAsync(FactorId factor, CancellationToken ct);
    public void Lock(string reasonCode);
    public ValueTask<VaultSlotRow> AddFactorSlotAsync(FactorId factor, CancellationToken ct);         // richiede lo sblocco
    public bool RemoveSlot(string slotId);                            // l'ultimo slot A/B attivo non si toglie
    internal T WithMasterKey<T>(Func<ReadOnlySpan<byte>, T> use);     // VaultException("vault_locked")
    internal ValueTask<T> WithMasterKeyAsync<T>(Func<ReadOnlyMemory<byte>, ValueTask<T>> use);
}
```
Contratto di `IVaultFactorSecretSource` (vale per P2 e P3): 32 byte **deterministici** per la stessa chiave abbinata e lo stesso `Salt`,
diversi per `Salt` diversi, ricavati con HKDF-SHA256 con info `"ryzhuk-vault-factor-v1"`; mai uguali a qualcosa che viaggia in chiaro;
per B secondo §4 (firma deterministica della chiave Hello su una sfida fissa, oppure PRF di WebAuthn).
Algoritmo:
- **Inizializzazione.** MK, T, R casuali; `meta.SealedTpmPart = tpm.Seal("Ryzhuk.Vault." + vaultId, T)`; slot del fattore con `DeriveSlotKek(T, F, salt, …)`;
  slot `Recovery` con `DeriveRecoveryKek(R, …)`; `Mac` di meta e di ogni slot = HMAC-SHA256 con `DeriveMetaKey(MK)` sui campi canonici
  (stato, `ActivatesAt` e `TpmGeneration` compresi). Quote = `Slip39.SplitSingleGroup(R, 2, 3)`. MK resta sbloccata; T, F, R si azzerano.
  Audit `vault.init` scritto prima di salvare; se fallisce, niente è salvato.
- **Sblocco.** `tpm.Unseal` → T; slot attivo (o `Staged` con `ActivatesAt <= now` e `ActivationConfirmed`) del fattore; F dalla sorgente; KEK;
  apertura della MK (AEAD fallito → `WrongSecret`); verifica dei `Mac` di meta e di tutti gli slot (uno sbagliato → `Tampered`, nessuno
  sblocco). Uno slot `Staged` che passa diventa `Active` con `Mac` nuovo. MK in memoria pinnata fino a `now + UnlockLifetime` (controllo a
  ogni `WithMasterKey`), poi azzerata. Ogni esito → audit `vault.unlock` o `vault.unlock.failed` con il codice. Sotto costrizione
  (`alarm.Current == Duress`) lo sblocco verifica tutto come sempre, poi azzera subito la MK, imposta `IsDuressFacade` per `UnlockLifetime`
  e restituisce `Unlocked` (audit `vault.unlock.duress`): chi guarda vede lo stesso esito, il caveau non tiene la chiave. `Lock("duress")`
  azzera la MK e imposta la facciata; ogni altro `Lock` (allarme rosso compreso) azzera MK **e** facciata.
- **Slot.** Un solo slot attivo per fattore; aggiungerne uno lo sostituisce solo dopo il successo del nuovo. L'autorizzazione di aggiunta
  e rimozione la fa `VaultService` (Task 6).

- [ ] **Step 1: Write the failing tests** in `VaultKeyringTests` (`FakeTpmSealer`, `FakeFactorSecretSource`, `MutableClock`, radice temporanea):
  `InitializeWithB_ThenUnlockWithB_Unlocks`; `CopiedToOtherPc_DoesNotOpen` (VO-11: `TestDirectories.CopyRecursive` + `FakeTpmSealer` nuovo →
  `TpmKeyMissing`); `WithoutFactorSecret_DoesNotOpen` (VO-11: sorgente che risponde null → `SecretUnavailable`; 32 byte sbagliati →
  `WrongSecret`; in entrambi `IsUnlocked == false`); `FactorC_CannotInitializeOrUnlock` (`ArgumentException`; `NoSlotForFactor`);
  `UnlockWithA_WhenOnlyBEnrolled_NoSlotForFactor`; `AddSlotA_ThenUnlockWithA_Unlocks`; `RemoveLastFactorSlot_IsRefused`;
  `SlotActivatesAtEdited_IsTampered` (byte cambiato nel DB → `Tampered`); `TpmUnavailable_GivesTpmUnavailable`;
  `UnlockExpiresAfter8h` (`Advance(8 h 1 min)` → `WithMasterKey` lancia `vault_locked`); `Lock_ThenWithMasterKey_Throws`;
  `UnlockUnderDuress_ReportsUnlockedButHoldsNoMasterKey` (`Unlocked`, `IsDuressFacade`, `WithMasterKey` lancia `vault_locked`);
  `RecoveryKit_HasThreeSharesOf33Words`; `AtRest_NoKeyMaterialOrShareWords` (MK, T, R e F catturati con un `Func<int, byte[]>` di casualità
  iniettato tramite costruttore `internal`: nessuno compare in `vault.db`/`-wal`, nessuna sequenza di 3 parole di una quota); `AuditFailure_InitSavesNothing`.
- [ ] **Step 2: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~VaultKeyringTests"` → FAIL.
- [ ] **Step 3: Implement** `VaultKeyring` (lock unico intorno a MK; `CryptographicOperations.ZeroMemory` su ogni buffer di chiave) e il file dell'interfaccia.
- [ ] **Step 4: Run** lo stesso filtro più `FullyQualifiedName~VaultStoreTests` → PASS.
- [ ] **Step 5: Commit** `Add the vault keyring: TPM-sealed part, factor-bound slots, unlock and lock (VAULT5)`.

---

## Task 6: VAULT6 — `VaultService`: vedere, usare, guardia del processo, sonda

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Vault/VaultService.cs`, `.../Vault/ArchivistHostGuard.cs`, `.../Vault/VaultComponentProbe.cs`
- Modify: `tests/Ryzhuk.Assistant.Tests/Security/Vault/VaultTestSupport.cs` (`VaultTestHarness`)
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Vault/VaultRevealTests.cs`, `.../Vault/VaultUseTests.cs`, `.../Vault/ArchivistHostGuardTests.cs`

**Interfaces:**
- Consumes: Task 1-5; da P1 (forma rivista): `IZoneAuthorizer`, `ZoneAuthorization` (`Decided.ProofConsumed`, vedi «Richieste a P1»),
  `ZoneDecision`, `ZoneOperation`, `ZoneIds`, `AuthorizationContext` (con `ProofId`), `TrustContext`, `IRedAlarm`, `LockdownKind`,
  `ITrustComponentProbe`, `TrustComponent.Vault`. **Non** consuma `Place`, `TrustSnapshot` né `OperationProof`.
- Produces:
```csharp
public static class VaultZones { public const string Personal = "personal"; public static string For(VaultItemKind kind); }   // Card→cards; Contact, PersonalData→personal; altri→accounts
public enum VaultAccessOutcome { Done, NeedsProof, PhoneApproval, Delayed, Locked, Unavailable, NotFound, Denied }
public sealed record VaultAccessResult(VaultAccessOutcome Outcome, string Code, ZoneDecision? Decision = null);
public sealed record VaultUse(ZoneOperation Op, bool InsideActiveBinding, string? ProofId);   // Op: Use (accounts) o Pay (carte)
public interface IVaultValueAccess {                                  // il sotto-piano 5 (iniettore) usa UseValueAsync
    ValueTask<VaultAccessResult> RevealAsync(VaultItemId id, string? proofId, TrustContext? trust, Func<SecretValue, ValueTask> show, CancellationToken ct);
    ValueTask<VaultAccessResult> UseValueAsync(VaultItemId id, VaultUse use, TrustContext? trust, Func<SecretValue, ValueTask> consume, CancellationToken ct);
}
public interface IVaultDuressResponder {                              // Task 7 lo realizza con le esche
    SecretValue? DecoyFor(VaultItemInfo item);                        // null = rifiuta come un caveau bloccato
    bool DiscardWrites { get; }
}
public sealed class RefusingDuressResponder : IVaultDuressResponder;  // predefinito fino a Task 7: null, DiscardWrites = true
public interface IVaultHostGuard { bool IsTrustedHost(out string reasonCode); }
public sealed class ArchivistHostGuard(VaultOptions options) : IVaultHostGuard {
    public const string ArchivistAccount = @"NT SERVICE\RyzhukArchivist";
    public static bool Evaluate(SecurityIdentifier current, SecurityIdentifier archivist, DirectorySecurity rootAcl, bool rootIsReparsePoint, out string reasonCode);
}
public sealed class VaultService(VaultKeyring keyring, VaultStore store, IZoneAuthorizer zones, IRedAlarm alarm, IVaultHostGuard guard,
    IVaultDuressResponder duress, AuditLedger audit, TimeProvider time) : IVaultValueAccess {
    public string RevealText(VaultItemId id); public string UseText(VaultItemId id, ZoneOperation op);
    public ValueTask<VaultAccessResult> CreateAsync(VaultNewItem item, string? proofId, TrustContext? trust, CancellationToken ct);   // op Write
    public ValueTask<VaultAccessResult> RotateAsync(VaultItemId id, SecretValue newValue, string? proofId, TrustContext? trust, CancellationToken ct);
    public IReadOnlyList<VaultItemInfo> List(); public VaultItemInfo? Get(VaultItemId id);
    internal ValueTask<T?> WithSystemItemAsync<T>(string systemRole, Func<SecretValue, ValueTask<T>> use);   // solo Task 8; nessuna zona
}
public sealed class VaultComponentProbe(IVaultHostGuard guard, ITpmSealer tpm, VaultStore store) : ITrustComponentProbe;   // Component == Vault
```
Testi (li costruisce **solo** il caveau, mai il chiamante): `RevealText` carta `"Mostrare numero e CVV della carta {Name} …{Last4} ({Id})"`,
altro `"Mostrare il valore di {Name} ({Id})"`; `UseText` `"Usare {Name} ({Id})"` / `"Pagare con la carta {Name} …{Last4} ({Id})"`;
`CreateAsync`/`RotateAsync` `"Salvare {Name} nel caveau"` / `"Ruotare {Name} ({Id})"`.
Ordine dei controlli di `RevealAsync` (ognuno con il suo audit `vault.reveal.denied` + codice):
1. `guard.IsTrustedHost` falso → `Unavailable("vault_host_untrusted")`. 2. `alarm.Current == RedAlarm` → `keyring.Lock("red_alarm")` → `Locked`.
3. `!keyring.IsUnlocked && !keyring.IsDuressFacade` → `Locked("vault_locked")`. 4. voce assente → `NotFound`.
5. `zones.Authorize(VaultZones.For(kind), ZoneOperation.Reveal, new AuthorizationContext(RevealText(id), now, ProofId: proofId), trust)`:
   `Unavailable` → `Unavailable("trust_unavailable")`; `Decided` con `NeedsProof`/`PhoneApproval`/`Delayed` → stesso esito con la decisione.
6. `Allowed` ma `ProofConsumed == false` → `NeedsProof("operation_signature_required")` (VO-13 «sempre», anche con la cella allentata).
7. `alarm.Current == Duress` → `duress.DecoyFor(item)`: esca → `show(esca)` e `Done` (audit `vault.duress.decoy`); null → `Locked("vault_locked")`.
8. Audit `vault.reveal` **prima** di decifrare (fallito → `Denied("audit_unavailable")`). 9. DEK con MK, valore, `show(value)`, `Dispose`;
   subito prima di `show` si ricontrolla `alarm.Current` (rosso → `Locked`, niente callback; costrizione → passo 7 con l'esca).
L'avviso «fuori casa» lo dà `ZoneAuthorizer` (P1: `Allowed` con `Notify` → `SensitiveAccess`). `UseValueAsync`: stessi passi con `UseText`,
op `Use` solo per Password/Token/Key/TotpSeed e `Pay` solo per Card (altrimenti `ArgumentException`), `InsideActiveBinding` nel contesto,
passo 6 non richiesto (l'abbinamento basta, §7.2); Contact e PersonalData → `Denied("not_usable")`. `CreateAsync`/`RotateAsync`: passi 1-6
con op `Write`; sotto costrizione con `DiscardWrites` → `Done` senza scrivere (audit `vault.duress.write.discarded`).
Qualsiasi `ZoneAuthorization.Unavailable` → rifiuto per **ogni** operazione, mai un ripiego.
`ArchivistHostGuard.Evaluate`: falso se l'utente corrente non è l'archivista (`not_archivist_account`), se la radice è un reparse point,
o se una ACE `Allow` con diritti di lettura o elenco va a un SID diverso dall'archivista e da `S-1-5-18` (`acl_too_wide`). Fuori da Windows → falso.
`VaultComponentProbe.IsAvailable()` = guardia vera, TPM disponibile e caveau inizializzato; un caveau **bloccato** è disponibile (è uno stato, non un guasto).

- [ ] **Step 1: Write the failing tests** in `VaultRevealTests` con `VaultTestHarness` (oggetti veri di P1 su radice temporanea: motore con i
  verificatori finti di P1, regole a `Enforce` con `RuleChangeService`, `ZoneAuthorizer` con sonde finte vere, `ITrustAlertSink` che cattura;
  caveau con `FakeTpmSealer`, `FakeFactorSecretSource` per A e B, guardia finta vera; una carta di prova; le prove si ottengono solo dal motore):
  `CvvAtHome_WithABAndOperationSignature_IsShown`; `CvvWithOnlyC_IsDenied` (Fuori, prova C → `NeedsProof`, `show` mai chiamata, VO-13);
  `CvvWithoutOperationSignature_IsDenied` (Casa, sessione L3 A+B, `proofId == null` → `NeedsProof`, VO-13); `CvvOutside_WithAC_IsShownAndAlerts`
  (`SensitiveAccess` catturato, VO-13); `CvvFromUnknown_NeedsPhoneApproval_ThenShownWithAlert`; `ProofForOtherCard_IsRejected`;
  `UnknownProofId_NeedsProof`; `ProofReplay_SecondRevealNeedsProof`; `Shadow_AccountsReveal_NeedsProof` (regole in `Shadow`, password senza
  prova → `NeedsProof`, `show` mai chiamata) e `Shadow_CardsReveal_NeedsProof`; `LoosenedCellWithoutSignature_StillNeedsSignature`;
  `EngineUnavailable_RefusesEveryOperation` (`[Theory]` Reveal, Use, Pay, Write, Rotate con motore guasto → `Unavailable`, nessuna callback,
  nessuna scrittura); `NoPublicMemberTakesPlaceSnapshotOrProof` (reflection su `IVaultValueAccess` e `VaultService`: nessun parametro di tipo
  `Place`, `TrustSnapshot`, `OperationProof`); `VaultLocked_ReturnsLocked`; `RedAlarm_LocksVault`; `RedAlarmDuringReveal_NoValueAfterLock`;
  `DuressBeforeTask7_RefusesLikeLockedVault`; `AuditFailure_RevealRefused` (`TestDirectories.ReplaceFileWithDirectory` sul file di audit);
  `UntrustedHost_IsUnavailable`; `ValueNeverAtRestOrInAudit` (numero, CVV e una password di prova, in chiaro, base64 e URL encoding: assenti
  da `vault.db`, `-wal` e dal file di audit dopo crea, ruota, vedi, usa).
- [ ] **Step 2: Write the failing tests** in `VaultUseTests`: `UseInsideBinding_ConsumesWithoutProof`; `UseOutsideBinding_NeedsCreateBindingProof`;
  `UseOnContact_IsDenied`; `RevealOpThroughUse_Throws`; `CreateCard_AtHome_NeedsAB` (zona `cards` Write → `Strongest`); `Rotate_KeepsVersion1Readable`;
  `VaultDown_PasswordDenied_ChatWorks` (VO-10 col caveau vero: `FakeTpmSealer.SetAvailable(false)` → sonda falsa → `accounts` Reveal `Unavailable`,
  `chat` Write `Allowed`); `Probe_LockedVaultIsAvailable_UninitializedIsNot`; `PlaintextOnlyThroughCallbacks` (reflection: i metodi pubblici del
  namespace che restituiscono `SecretValue` sono solo `VaultCrypto.TryOpen`, `ITpmSealer.Unseal`, `Slip39.*`, `VaultRecoveryKit.Shares`,
  `IVaultFactorSecretSource.GetSecretAsync`, `IVaultDuressResponder.DecoyFor`).
- [ ] **Step 3: Write the failing tests** in `ArchivistHostGuardTests`: `Evaluate_ArchivistWithTightAcl_IsTrusted`; `Evaluate_OtherUser_NotArchivist`;
  `Evaluate_UsersReadAce_AclTooWide`; `Evaluate_ReparsePoint_Refused` (tutti `Skip.IfNot` Windows, `DirectorySecurity` costruita nel test);
  `RealHost_AsCurrentUser_IsNotTrusted` (`[Trait("Category","Slow")]`: l'utente dei test non è l'archivista).
- [ ] **Step 4: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~VaultRevealTests|FullyQualifiedName~VaultUseTests|FullyQualifiedName~ArchivistHostGuardTests"` → FAIL.
- [ ] **Step 5: Implement** i tre file, `RefusingDuressResponder` e `VaultTestHarness`.
- [ ] **Step 6: Run** lo stesso filtro → PASS.
- [ ] **Step 7: Commit** `Add the vault service with zone-checked reveal and use, archivist host guard and vault probe (VAULT6)`.

---

## Task 7: VAULT7 — Costrizione: esche al posto dei valori

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Vault/VaultDecoys.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Vault/VaultDuressTests.cs`

**Interfaces:**
- Consumes: Task 1 (`VaultItemInfo`, `SecretValue`, `VaultValueRules`), Task 6 (`IVaultDuressResponder`, `VaultService`); da P1 `IRedAlarm`, `LockdownKind.Duress`.
- Produces:
```csharp
public sealed class VaultDecoys(IRedAlarm alarm) : IVaultDuressResponder {   // sostituisce RefusingDuressResponder (Task 8, DI)
    public SecretValue? DecoyFor(VaultItemInfo item);
    public bool DiscardWrites => true;
}
```
Regole (fase 1; il caveau esca completo di §8.3 è fase 2 e sostituirà questa classe dietro la stessa interfaccia):
- Chiave d'episodio di 32 byte casuali creata al primo `DecoyFor` con `alarm.Current == Duress`, azzerata quando `Current` torna `None`;
  mai su disco. Esca = byte da HMAC-SHA256(chiave d'episodio, `itemId|version|kind`) espansi con HKDF: **stabile** dentro l'episodio, diversa
  nell'episodio dopo, **indipendente** dalla MK e dal valore vero (si calcola anche con il caveau in facciata, senza chiave).
- Forma uguale a un valore vero della stessa scheda: carta → JSON di `VaultValueRules.EncodeCard` con numero di 16 cifre che finisce con le
  **stesse** `CardLast4` della scheda e ha Luhn valido (si sistema una cifra centrale), CVV di 3 cifre, titolare preso da un elenco fisso di
  nomi plausibili; Password/Token/Key → testo ASCII stampabile di 16-32 caratteri; TotpSeed → 20 byte; Contact → JSON con canale `sms` e un
  numero finto da un intervallo riservato alla finzione; PersonalData → testo neutro. Nessun byte del valore vero entra nell'esca.
- `Use`/`Pay` sotto costrizione ricevono l'esca: l'accesso o il pagamento falliscono come con un valore sbagliato, senza segnali diversi.

- [ ] **Step 1: Write the failing tests** in `VaultDuressTests` (harness di Task 6, `VaultDecoys` al posto del predefinito, costrizione con
  `IRedAlarm` finto a `Duress`): `Duress_RevealIsDone_WithDecoyNotRealValue` (esito e codice identici a una vista vera; numero, CVV e titolare
  diversi da quelli veri); `Duress_CardDecoy_KeepsLast4AndLuhn`; `Duress_DecoyIsStableWithinEpisode_ChangesAcrossEpisodes`;
  `Duress_FacadeUnlock_StillGivesDecoy` (sblocco sotto costrizione di Task 5, nessuna MK, vista → `Done` con esca); `Duress_UseAndPay_GetDecoy`;
  `Duress_WriteAndRotate_AreDiscardedButReportDone` (nessuna riga nuova in `vault.db`); `DuressDuringReveal_CallbackGetsDecoy` (costrizione
  attivata dentro la decifratura → la callback riceve l'esca); `Duress_StillNeedsSameProofsAsGenuine` (senza prova → `NeedsProof`, come sempre);
  `Duress_NoRealValueReachesAnyCallback` (byte veri, base64 e sottosequenze di 6 byte, escluse le ultime 4 cifre, assenti da tutto ciò che le
  callback ricevono); `Duress_AuditRecordsDecoyWithoutValues`.
- [ ] **Step 2: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~VaultDuressTests"` → FAIL.
- [ ] **Step 3: Implement** `VaultDecoys`.
- [ ] **Step 4: Run** lo stesso filtro più `FullyQualifiedName~VaultRevealTests` → PASS.
- [ ] **Step 5: Commit** `Serve decoy values instead of real ones under duress (VAULT7)`.

---

## Task 8: VAULT8 — Recupero 2 su 3, profilo pulito, seme TOTP, allarme silenzioso, DI

**Agent:** implementatore-dotnet · **Reviewer:** revisore-sicurezza

**Files:**
- Create: `src/Ryzhuk.Assistant.Core/Security/Vault/VaultRecovery.cs`, `.../Vault/VaultTotpSeedStore.cs`, `.../Vault/VaultSilentAlarmSender.cs`,
  `.../Vault/VaultServiceCollectionExtensions.cs`
- Test: `tests/Ryzhuk.Assistant.Tests/Security/Vault/VaultRecoveryTests.cs`, `.../Vault/VaultTrustBridgeTests.cs`

**Interfaces:**
- Consumes: Task 1-6; da P1: `IPendingChangeQueue` (`Enqueue`, `RegisterHandler`, `Cancel`), `PendingRequest`, `DelayPolicy`, `ChangeKind.RecoveryOnNewPc`,
  `ITotpSeedStore`, `ISilentAlarmSender`, `SilentAlarm`, `ITrustAlertSink`, `AddTrust()`.
- Produces:
```csharp
public enum VaultRecoveryOutcome { Applied, Delayed, NotEnoughShares, InvalidShare, WrongVault }
public sealed record VaultRecoveryResult(VaultRecoveryOutcome Outcome, string? PendingId = null, DateTimeOffset? ActivatesAt = null);
public sealed class VaultRecovery(VaultKeyring keyring, VaultStore store, ITpmSealer tpm, IEnumerable<IVaultFactorSecretSource> sources,
    IPendingChangeQueue pending, ITrustAlertSink alerts, AuditLedger audit, TimeProvider time) {
    public ValueTask<VaultRecoveryResult> RecoverAsync(IReadOnlyList<string> shares, FactorId newFactor, CancellationToken ct);
}
public sealed class VaultTotpSeedStore(VaultService vault, VaultKeyring keyring) : ITotpSeedStore;   // voce di sistema totp-seed-c
public sealed record SilentAlarmContact(string Name, string Channel, string Address) { public override string ToString(); }   // "[contact]"
public interface ISilentAlarmTransport { ValueTask<bool> TrySendAsync(SilentAlarmContact to, string text, CancellationToken ct); }
public sealed class UnavailableSilentAlarmTransport : ISilentAlarmTransport;                        // false: ponte Telegram/SMS è un task a parte
public sealed class VaultSilentAlarmSender(VaultService vault, VaultKeyring keyring, ISilentAlarmTransport transport, AuditLedger audit) : ISilentAlarmSender;
public static IServiceCollection AddVault(this IServiceCollection services, VaultOptions options);   // dopo AddTrust(); lo chiama l'host dell'archivista
```
Regole:
- **Recupero.** `Slip39.Combine(shares)` → R (errori → `NotEnoughShares`/`InvalidShare`); KEK di recupero; apertura della MK dallo slot
  `Recovery` (fallita → `WrongVault`). **Stesso PC** (`tpm.KeyExists(meta.SealedTpmPart.KeyName)` e unseal riuscito): nuovo slot del fattore
  `Active`, MK sbloccata, audit `vault.recovery.applied`, avviso `SensitiveAccess` → `Applied`. **PC nuovo**: T' nuovo sigillato sotto
  `"Ryzhuk.Vault.{vaultId}.{generazione+1}"`, meta con `TpmGeneration + 1` e slot del fattore `Staged` con `ActivatesAt = now + DelayPolicy.For(ChangeKind.RecoveryOnNewPc, Place.Sconosciuto, TrustLevel.L0)` (24 h),
  entrambi con `Mac` sotto la MK, in **una** transazione; poi `pending.Enqueue(new PendingRequest("vault.recovery.activate", …, {"slot_id"}), 24 h)`
  (avvisi a inizio, metà e fine da P1); la MK si azzera subito → `Delayed`. L'handler di `"vault.recovery.activate"` chiama solo
  `store.ConfirmActivation(slotId)`; lo sblocco di Task 5 accetta lo slot solo con `ActivationConfirmed` **e** `ActivatesAt <= now`.
  Annullare = `IPendingChangeQueue.Cancel` di P1 (L2): lo slot resta `Staged` non confermato e non si usa mai. R, T', F si azzerano.
  Sotto costrizione `RecoverAsync` risponde `Delayed` come al solito ma non scrive niente (audit `vault.duress.recovery.discarded`).
- **Seme di C.** `IsAvailable` = caveau sbloccato; `ReadSeedAsync` usa `WithSystemItemAsync(VaultSystemRoles.TotpSeedC, …)` e restituisce una
  copia di 20 byte (la azzera il verificatore di P1); bloccato o assente → null. `WriteSeedAsync` crea o ruota la voce di sistema.
- **Allarme silenzioso.** Legge la voce `silent-alarm-contact` con `WithSystemItemAsync` (che ignora il lockdown `Duress` ma non quello `RedAlarm`),
  invia `"Ryzhuk: allarme silenzioso dell'owner alle {HH:mm}"`, poi `keyring.Lock("duress")`, che azzera la MK ma lascia la facciata
  (`IsDuressFacade` fino alla scadenza dello sblocco): chi costringe continua a vedere un caveau aperto con le esche. Caveau bloccato, contatto assente o
  trasporto fallito → audit `trust.duress.silent_alarm.undelivered` con il codice; mai eccezioni visibili, mai il contatto nell'audit.
- **DI.** `AddVault` registra singleton tutti i tipi del piano, `PlatformCryptoTpmSealer`, `ArchivistHostGuard`, `UnavailableSilentAlarmTransport`,
  e **sostituisce** i predefiniti di P1: `UnavailableTotpSeedStore` → `VaultTotpSeedStore`, `AuditOnlySilentAlarmSender` → `VaultSilentAlarmSender`,
  sonda `NotInstalledProbe(Vault)` → `VaultComponentProbe`, e `RefusingDuressResponder` → `VaultDecoys`; registra l'handler `"vault.recovery.activate"` all'avvio.

- [ ] **Step 1: Write the failing tests** in `VaultRecoveryTests` (`MutableClock`, coda vera di P1 su radice temporanea):
  `AnyTwoShares_GiveIdenticalValues` (VO-12, `[Theory]` (0,1), (0,2), (1,2): password, carta e contatto letti con `UseValueAsync`/`RevealAsync`
  dopo il recupero sono byte per byte quelli originali); `OneShare_IsNotEnough` (VO-12); `SameShareTwice_IsNotEnough`; `SharesFromOtherVault_WrongVault`;
  `RestoreOnCleanProfile_TwoSharesGiveIdenticalValues` (radice copiata con `TestDirectories.CopyRecursive`, `FakeTpmSealer` nuovo e
  `FakeFactorSecretSource` nuovo: sblocco → `TpmKeyMissing`; recupero con quote 1 e 3 → `Delayed`, 24 h; a +23 h 59 min sblocco →
  `StagedNotYetActive`; a +24 h 1 min `TickAsync` e sblocco → `Unlocked`; valori identici); `CancelledRecovery_NeverActivates`;
  `RecoveryOnSamePc_IsImmediate`; `RecoveryFaultBeforeCommit_LeavesVaultUnchanged` (eccezione iniettata prima del commit → slot e meta come prima);
  `StagedActivatesAtEdited_IsTampered`; `RecoveryUnderDuress_ReportsDelayedWritesNothing`.
- [ ] **Step 2: Write the failing tests** in `VaultTrustBridgeTests`: `TotpSeed_RoundTripThroughVault_VerifierAcceptsCode` (seme scritto, codice
  calcolato con `Totp.Compute` accettato da `TotpFactorVerifier` di P1); `TotpSeed_VaultLocked_GivesUnavailable`; `SilentAlarm_SendsToContactThenLocks`
  (trasporto finto riceve il contatto finto «Persona di prova», poi `IsUnlocked == false` e `IsDuressFacade == true`); `SilentAlarm_VaultLocked_AuditsUndelivered`;
  `SilentAlarm_AuditNeverContainsContact`; `AddVault_ReplacesP1Defaults` (`AddTrust()` + `AddVault(...)` su radice temporanea: risolti
  `VaultTotpSeedStore`, `VaultSilentAlarmSender`, `VaultComponentProbe`, `VaultDecoys`); `ProductionDefaults_NotArchivist_VaultUnavailable` (DI vera, guardia
  vera: la sonda `Vault` è falsa e `accounts` Reveal → `Unavailable(Vault)`).
- [ ] **Step 3: Run** `powershell -NoProfile -File scripts/verify.ps1 -Stage build`, poi
  `powershell -NoProfile -File scripts/verify.ps1 -Stage test -NoRestore -Filter "FullyQualifiedName~VaultRecoveryTests|FullyQualifiedName~VaultTrustBridgeTests"` → FAIL.
- [ ] **Step 4: Implement** i quattro file.
- [ ] **Step 5: Run** lo stesso filtro più `FullyQualifiedName~Ryzhuk.Assistant.Tests.Security.Vault` → PASS; poi il gate completo
  `powershell -NoProfile -File scripts/verify.ps1` → verde (riga di riepilogo citata).
- [ ] **Step 6: Commit** `Add vault recovery with SLIP-39 shares, TOTP seed store, silent alarm sender and DI (VAULT8)`.

---

## Richieste a P1

> **Allineamento a P1 finale (2026-11-01, `8cc8617d`) — aperto, non deciso qui.** P1 approvato non ha `TrustContext`,
> `ITrustContextAccessor`, `AuthorizationContext.ProofId` né `ZoneAuthorization.Decided.ProofConsumed`:
> `Authorize(string zone, ZoneOperation op, AuthorizationContext ctx)` prende sessione e posto solo da `ITrustRequestContext`
> e la prova come `AuthorizationContext.Proof` (`OperationProof?`). Le firme di Task 6 (`TrustContext? trust`, `proofId`) restano
> quelle di questo piano finché il coordinatore non decide le richieste sotto.

1. **`RedAlarmReason.VaultTampered`**: un `Mac` di slot o meta sbagliato (Task 5) oggi non ha un motivo nell'enum di TRUST7; il caveau chiamerà
   `IRedAlarm.Raise(VaultTampered, "vault_mac_invalid")`. Fino ad allora: solo audit `vault.unlock.failed` + `Tampered`.
2. **Processo che decide.** Una decisione presa nel processo dell'API (utente `volob`, lo stesso degli agenti) e passata all'archivista si
   può falsificare. Il motore che autorizza `Reveal`/`Use` del caveau deve girare nello stesso processo del caveau: `AddTrust()` deve
   potersi chiamare dall'host dell'archivista senza tipi dell'Api, e l'API deve inoltrare le **prove** (`FactorProof`, verificabili), non le
   decisioni. Va deciso in P1 quale processo tiene le sessioni.
3. **Prova per id** (dalla revisione di P1): `AuthorizationContext.ProofId` al posto di `Proof`, e `ZoneAuthorization.Decided.ProofConsumed`
   (vero solo se il motore ha consumato una prova per quel testo, zona, op e voce). Il caveau lo esige per `Reveal` (passo 6 di Task 6):
   senza, una cella allentata farebbe passare un id qualsiasi.
4. **Costrizione visibile all'archivista**: `IRedAlarm.Current == LockdownKind.Duress` deve valere nel processo del caveau (vedi 2) dal primo
   istante del PIN di costrizione, prima che `TrustAlarms` chiami `ISilentAlarmSender.SendAsync`; e `Decided` non deve mostrare segni di
   costrizione al chiamante (stessa decisione di una prova vera).
5. **`ZoneIds.Personal = "personal"`** come costante (senza riga in tabella: vale `Strongest`), così il nome non diverge tra P1 e P4.
6. **Supporto ai test**: un `TrustTestHarness` pubblico in `TrustTestSupport.cs` che dia un `IZoneAuthorizer` in `Enforce` con avvisi catturati
   e un modo per ottenere un id di prova dal motore finto; altrimenti Task 6 lo costruisce dai costruttori pubblici di P1.

## Dopo l'ultimo task

- Gate completo verde e test del TPM vero eseguiti su questo PC (non saltati), righe citate nel rapporto.
- Nessun host ospita ancora il caveau: lo farà il servizio dell'archivista (ARC1C del design unificato) chiamando `AddTrust()` e `AddVault(...)`
  con la radice del compartimento Segreti e l'ACL di MU-97. Fino ad allora nel processo dell'API la sonda `Vault` resta `NotInstalledProbe`
  (VO-10: resta aperta solo la chat in `Enforce`).
- Consegne: P2 implementa `IVaultFactorSecretSource` per `A` e la consegna della terza quota al telefono; P3 lo implementa per `B`, con il
  prompt di Windows Hello nella sessione dell'utente; P5 (iniettore) usa `IVaultValueAccess.UseValueAsync`, `VaultItemId.Placeholder` e
  aggiunge gli abbinamenti con una migrazione di `VaultStore`; il pannello (task a parte) mostra il valore solo dentro la callback di
  `RevealAsync` e stampa o salva le tre quote del `VaultRecoveryKit` (MU-29: mai su Telegram).

## Self-review

1. **Copertura.** VO-11 → T3 (`OtherPcInstance_CannotUnseal`), T5 (`CopiedToOtherPc_DoesNotOpen`, `WithoutFactorSecret_DoesNotOpen`); VO-12 →
   T2, T8 (`AnyTwoShares_GiveIdenticalValues`, `OneShare_IsNotEnough`, profilo pulito); VO-13 → T1 (CVV cifrato con la carta), T6
   (`CvvWithOnlyC_IsDenied`, `CvvWithoutOperationSignature_IsDenied`, `CvvOutside_WithAC_IsShownAndAlerts`, `Shadow_AccountsReveal_NeedsProof`),
   T7 (costrizione, §11); VO-10 (caveau) → T6, T8; VO-17 (caveau) → T6.
   §8.1 schede → T1, T4; §8.2 → T3-T8; §10 recupero 24 h → T8; P1 contatto → T8. MU-25 → T4; MU-29 → T6 + pannello; MU-33 → T4, T6.
   §8.3 (caveau esca completo) e VO-29 sono di fase 2; T7 ne è la fase 1.
2. **Passi.** Ogni passo di test nomina test e valori; ogni passo di codice nomina file e firme; nessun corpo oltre agli algoritmi di sblocco, recupero e `RevealAsync`.
3. **Tipi.** `SecretValue`, `VaultItemId`, `VaultSlotRow`, `TpmSealed`, `VaultUnlockOutcome`, `VaultAccessResult` hanno lo stesso nome in ogni task;
   i tipi di P1 sono usati con i nomi di P1.
4. **Review Focus.** Le cinque righe hanno il loro test in T1, T2, T4, T6, T7, T8.
5. **Proporzione.** Il piano è circa una volta e mezza la parte di spec che copre; firme, regole e nomi di test, non corpi.

## Decisioni prese dove la spec lascia spazio

- **Due chiavi in serie, non una.** «Sigillata nel TPM e aperta solo con un secondo segreto» si realizza con `KEK = HKDF(T ‖ F)`: T sigillato
  da RSA-OAEP del TPM, F dal fattore. Un PIN della chiave CNG non basterebbe, perché il PIN di Hello non arriva al servizio.
- **Slot per fattore.** A e B hanno ciascuno il proprio slot; ne basta uno (§8.2 «B o A»). C non apre il caveau.
- **Sblocco di 8 h** in memoria pinnata, perché l'uso tramite abbinamento non chiede prove (§7.2); allarme rosso e allarme silenzioso lo chiudono.
- **R, non MK, nelle quote.** Le quote SLIP-39 portano un segreto di recupero R che apre uno slot dedicato; passphrase vuota per non
  aggiungere un'altra cosa da ricordare.
- **Recupero su PC nuovo = TPM senza la chiave del caveau.** Lo slot nuovo resta `Staged` 24 h; `ActivatesAt` è protetto dall'HMAC sotto la MK,
  la conferma la dà la coda di P1, l'annullamento è quello di P1.
- **CVV «sempre con firma».** Il caveau esige `ProofConsumed` anche se l'owner allenta la cella; in `Shadow` P1 applica comunque `accounts`
  e `cards` (revisione di P1), il caveau lo verifica con `Shadow_AccountsReveal_NeedsProof`.
- **Costrizione = esche, non rifiuto** (Task 7). Stessi esiti e stesse prove richieste di una richiesta vera; i valori sono esche stabili
  nell'episodio, con le stesse ultime 4 cifre della scheda; scritture e recupero rispondono «fatto» senza scrivere; la MK si azzera dopo
  l'allarme silenzioso ma la facciata resta fino alla scadenza dello sblocco. È la fase 1 del caveau esca di §8.3, dietro `IVaultDuressResponder`.
- **Limite noto**: se il caveau è bloccato quando scatta la costrizione, il contatto non si legge e l'allarme silenzioso risulta solo
  nell'audit (`undelivered`). Aprire il contatto con il solo TPM violerebbe VO-11; va deciso dall'owner se accettarlo per quella sola voce.
- **Scrivere una voce** (`Write`) non è in §7.2: vale `Strongest` del posto. L'ingresso automatico dei file di credenziali (MU-26) è di SEGRETI1B.
- **Contatti e dati personali** stanno nella zona `personal` (zona nuova → regola più forte, §7.2), mai usabili dall'iniettore.
- **Nessun caveau fuori dall'archivista.** `ArchivistHostGuard` controlla account e DACL a ogni apertura; fuori da Windows il caveau non si apre.
- **SEGRETI1A** (design unificato): «0 occorrenze a riposo» → `ValueNeverAtRestOrInAudit`; «un altro utente non decifra» → chiave TPM in ambito
  utente dell'archivista + guardia (la prova con un secondo utente vero è manuale, con ARC1C); «ripristino su profilo pulito» → con 2 quote su 3;
  «rotazione → 2 versioni» → `AddVersion_KeepsOldVersionsReadable`.

## Storico

| Data | Autore | Modifica |
|---|---|---|
| 2026-11-01 | Carlo (subagente) | Prima stesura del sotto-piano 4 di 5 (caveau, VO-11..13) dalla spec approvata; in attesa di revisione. |
| 2026-11-01 | Carlo (subagente) | Adattato alla revisione di sicurezza di P1: `Shadow` solo per `ControlPlaneGate`, prova per id, nessun `Place`/`TrustSnapshot`/`OperationProof` dal chiamante, rifiuto su guasto del motore, nuovo Task 7 (esche sotto costrizione); il recupero diventa Task 8. |
| 2026-11-01 | Carlo (coordinatore) | Nota di allineamento a P1 approvato (`8cc8617d`) in «Richieste a P1»: `TrustContext`, `ProofId` e `ProofConsumed` non esistono in P1 finale; conflitto aperto, firme invariate. |
