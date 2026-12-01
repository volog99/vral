# Key management and recovery for a local-first assistant bound to one Windows 11 Home laptop

Date: 2026-11-01. Status: research notes (input for a design spec, not evidence of implementation). Author: research subagent.
Convention: "Cited Findings" = facts from a source fetched or searched in this session. "Inferences" = my reasoning, not stated by a source. Sources older than 2024 are marked **[pre-2024]**. Sources I recall but did not re-fetch this session are marked **[not re-verified]**.

## 1. Device loss behaviour (TPM, Windows Hello, Secure Enclave) and how big vendors do recovery

### Takeaway
Every serious E2EE vendor treats hardware-bound keys as unrecoverable on device loss and adds at least one *independent* recovery factor: a high-entropy offline code (Apple recovery key, 1Password Secret Key/recovery code, Signal 64-char backup key) and/or a low-entropy PIN guarded by attempt-limited HSMs/enclaves (Apple iCloud Keychain escrow, Google PIN, Signal SVR, WhatsApp HSM Backup Key Vault). Without a server-side HSM, a local-first design can only use the first class safely.

### Cited Findings
- Windows Hello keys: on a system with a TPM, "the TPM can protect the key"; biometric data "is used only on the provisioned device to access the provisioned key: it isn't shared across devices." — [Microsoft Learn, How Windows uses the TPM](https://learn.microsoft.com/windows/security/hardware-security/tpm/how-windows-uses-the-tpm#windows-hello-for-business)
- Windows 11 stores passkeys in the same Windows Hello container as WHfB key material; `certutil -deleteHelloContainer` deletes both, so Microsoft advises "setting up the same passkeys on another device" in advance. Device-bound Windows Hello passkeys "never leave" the device; synced passkeys (iCloud Keychain, Google PM, 1Password, Bitwarden) do. — [Microsoft Learn, WHfB FAQ](https://learn.microsoft.com/windows/security/identity-protection/hello-for-business/faq); [Microsoft Learn, Entra External ID passkeys FAQ](https://learn.microsoft.com/entra/external-id/customers/how-to-sign-in-with-passkey)
- Windows 11 has a plugin passkey-provider model; Microsoft Password Manager uses it to sync passkeys across Windows. — [Microsoft Learn, Passwordless sign-in (Windows security book)](https://learn.microsoft.com/windows/security/book/identity-protection-passwordless-sign-in#fido2); [WebAuthn plugin APIs](https://learn.microsoft.com/windows/security/identity-protection/hello-for-business/webauthn-apis#passkey-managers)
- Apple Advanced Data Protection (ADP): you must set up "at least one recovery contact or recovery key before you turn on" ADP; with ADP "Apple will not have the encryption keys to help you recover it." Recovery uses device passcode/password, a recovery contact, or a recovery key. iCloud Mail, Contacts, Calendars and some metadata stay outside E2EE. — [Apple Support 102651, ADP](https://support.apple.com/en-us/102651)
- Apple iCloud Keychain escrow: records held in HSM clusters; the security code is verified via SRP (never sent to Apple); 10 attempts then the record is destroyed; HSM admin cards that could change firmware have been destroyed. — [Apple Platform Security, Escrow security for iCloud Keychain](https://support.apple.com/guide/security/secdeb202947/web)
- Google Password Manager: synced passkeys are E2EE under a Password Manager PIN (6-digit default, longer alphanumeric option) or the Android screen lock of an existing device as recovery factors; brute-force protection is applied; changing the screen lock disables the old one as recovery factor. — [Google blog, Sep 2024](https://blog.google/technology/safety-security/google-password-manager-passkeys-update-september-2024/); [Google Security Blog 2022](https://security.googleblog.com/2022/10/SecurityofPasskeysintheGooglePasswordManager.html) **[pre-2024]**
- Unit 42 described "Golden Pass-ta-key" attacks on the Security Domain Secret of Google PM synced passkeys; post-compromise only (malware on machine), no in-the-wild exploitation reported; patch status unconfirmed. — [eSecurityPlanet](https://esecurityplanet.com/threats/news-google-password-manager-synced-passkey-attacks) (secondary source)
- 1Password: two-secret design, account password + 34-character Secret Key; Emergency Kit PDF holds sign-in address, email, Secret Key, password space, Setup Code. Recovery codes exist for individual/family accounts; "If you use a passkey to unlock 1Password, you must always have a recovery code." After recovery you get a new password, new Secret Key and new Emergency Kit (old kits stop working). — [1Password, recovery codes](https://support.1password.com/recovery-codes/); [1Password glossary](https://support.1password.com/1password-glossary/); [1Password blog, introducing recovery codes](https://1password.com/blog/introducing-1password-recovery-codes) (launched ~June 2024 per [MacMagazine](https://macmagazine.com.br/post/2024/06/21/1password-agora-permite-resgatar-conta-perdida-com-codigo-de-recuperacao/))
- Signal: SVR = PIN-based recovery; "by disabling PINs, you are disabling Secure Value Recovery". SVR3 distributes trust across different enclave types from different cloud providers ("first deployed cross-enclave, cross-cloud secret key recovery system"); SVR2 is the production transition system. — [Signal support](https://support.signal.org/hc/en-us/articles/360007059792); [Connell et al., OSDI 2024](https://www.usenix.org/conference/osdi24/presentation/connell); [ePrint 2024/887](https://eprint.iacr.org/2024/887)
- Signal Secure Backups (Sept 2025, iOS beta Nov 2025): a 64-character recovery key generated on device, never shared with Signal; lose it and the backup is lost permanently. Later extended to cross-platform restore (Android, iOS, Linux, macOS, Windows). — [Signal blog, Introducing Secure Backups](https://signal.org/blog/introducing-secure-backups/); [Privacy Guides, Nov 2025](https://www.privacyguides.org/news/2025/11/25/signal-rolls-out-secure-backups-for-ios-in-beta.md); [CyberInsider](https://cyberinsider.com/signal-brings-encrypted-local-backups-to-iphone-and-desktop/) (undated)
- WhatsApp/Messenger: device-generated backup key, protected by a user password stored in an HSM-based Backup Key Vault, geographically distributed with majority-consensus replication; WhatsApp hard-codes fleet public keys, Messenger receives them in a bundle "signed by Cloudflare and counter-signed by Meta"; Meta publishes evidence of each new HSM fleet deployment (May 2026). Passkey-protected E2EE backups added "late last year" (late 2025). Attempt limit: key becomes permanently inaccessible after a threshold of failures (2021 reporting). — [Meta Engineering, 2026-05-01](https://engineering.fb.com/2026/05/01/security/meta-strengthening-end-to-end-encrypted-backups/); [The Hacker News 2021](https://thehackernews.com/2021/09/whatsapp-to-finally-let-users-encrypt.html) **[pre-2024]**
- Bitwarden Emergency Access (trusted contact gets view or takeover after a waiting period the owner can reject) — [Bitwarden help, Emergency Access](https://bitwarden.com/help/emergency-access/) **[not re-verified]**

### Inferences
- Two families of recovery: (a) *high-entropy offline secret* (Apple recovery key, 1Password Secret Key, Signal 64-char key) — safe without any server, but the user must store it; (b) *low-entropy PIN + attempt-limited HSM/enclave* (Apple, Google, Signal SVR, WhatsApp) — needs an operator-run, audited HSM fleet. A local-first single-owner assistant has no HSM fleet, so a short PIN must never be the sole wrapping of the vault key: offline brute force of a 6-digit PIN is trivial even with Argon2id.
- The owner phone's Secure Enclave/StrongBox can play the role of a "personal HSM" (attempt-limited, non-exportable), but it is itself a single device that can be lost together with the laptop (theft of a bag, fire), so it cannot be the only off-laptop factor.
- 1Password's "recovery rotates the Secret Key and kit" pattern is worth copying: every recovery event re-keys and invalidates old recovery material.
- Meta's transparency (signed fleet keys, published deployment evidence) maps to a local analogue: sign and log every change of the set of key-encryption keys (a "key-wrap transparency log" in the vault).

### Gaps
- Bitwarden whitepaper details (Emergency Access crypto, account recovery for individuals) were not fetched this session.
- Exact Apple ADP recovery-key length (28 characters per a community post, not an Apple page fetched here) and recovery-contact mechanics should be checked in the Platform Security Guide.
- No Microsoft source fetched states explicitly "TPM-wrapped keys are not migratable to a new TPM"; this is standard TPM behaviour for non-duplicable keys (fixedTPM attribute) but was not re-cited.

## 2. Envelope encryption with multiple key-encryption keys, rotation and crypto-shredding

### Takeaway
The mainstream pattern (BitLocker protectors, LUKS keyslots, age multi-recipient files, 1Password keysets) is one random data-encryption key (DEK) wrapped independently by several KEKs; any one KEK unlocks, adding/removing a KEK rewraps only the small DEK, and destroying all wraps is crypto-shredding.

### Cited Findings
- BitLocker device encryption on Windows 11 Home: a TPM protector plus a 48-digit recovery key backed up to the Microsoft account (only when the admin signs in with an MSA); with only local accounts the drive "remains unprotected even though the data is encrypted" (clear key). Default cipher XTS-AES-128. — [Microsoft Learn, BitLocker overview / Device encryption](https://learn.microsoft.com/windows/security/operating-system-security/data-protection/bitlocker/#device-encryption)
- Without the recovery key and no MSA backup there is no supported way to unlock; the only path is reinstall. — [Microsoft Q&A answer](https://learn.microsoft.com/answers/a/12593600) (community/support answer, not normative docs)
- age supports multiple recipients per file and plugin recipients; `age-plugin-se` keeps identities in the Apple Secure Enclave (macOS 13+, Touch ID gated decryption); encryption to SE recipients works on macOS, Linux and Windows; a `tag` recipient type uses built-in support in age v1.3.0+ so the plugin is not needed to encrypt. Latest tag v0.2.1 (2025-12-27), MIT. — [age-plugin-se GitHub](https://github.com/remko/age-plugin-se); [pkg.go.dev](https://pkg.go.dev/github.com/remko/age-plugin-se)
- `age-plugin-tpm` (TPM 2.0) is listed as experimental. — [Clan docs, age plugins](https://docs.clan.lol/guides/vars/sops/age-plugins)
- NIST SP 800-57 Part 1 Rev. 5 defines cryptoperiods and key-wrapping key roles — [NIST SP 800-57 Pt1 Rev5](https://csrc.nist.gov/pubs/sp/800/57/pt1/r5/final) **[pre-2024, 2020; not re-verified]**

### Inferences
- Recommended shape for Carlo: per-vault random 256-bit DEK (or a small key hierarchy: root key -> per-collection keys -> per-object keys); KEK slots: (1) TPM-bound key via CNG Platform Crypto Provider gated by Windows Hello (daily use), (2) offline recovery code (high-entropy, ≥128 bits, e.g. 26 Base32 chars / BIP-39-like 12+ words), Argon2id-stretched, printed on the paper Emergency Kit, (3) owner phone key (Secure Enclave/StrongBox, attempt-limited, used via QR/BLE/local network), optionally (4) Shamir shares of the recovery code. Each slot header is authenticated (AEAD over slot metadata) and the slot set is signed so a thief cannot silently add a slot.
- Rotation: rotating a KEK = rewrap DEK (cheap). Rotating the DEK (after suspected compromise) = re-encrypt data; with a hierarchy only the affected subtree is re-encrypted. Backups encrypted under an old DEK remain readable by whoever held the old wraps, so after a theft the policy must be "rotate DEK + mark old backups as compromised-era".
- Crypto-shredding: destroying all wraps of a DEK erases data including in backups, provided no backup contains a wrap the attacker still has. A per-backup-generation DEK makes selective shredding possible.
- Since TPM keys die with the laptop, the restore on a Mac Studio uses slot (2) or (3)/(4) and then enrols a new Secure Enclave slot (age-plugin-se style) and revokes the dead TPM slot.

### Gaps
- No source fetched for LUKS2 keyslot design or 1Password keyset hierarchy; both are good reference designs to cite in the spec.

## 3. Shamir / threshold recovery for one private person

### Takeaway
Shamir k-of-n splitting of the *recovery code* (not of the daily key) is the standard way to survive both loss of a share and a malicious/unavailable holder, but real-world social recovery has notable failure modes (collusion, holders losing shares, naive implementations, product deprecation such as Facebook's trusted contacts).

### Cited Findings
- Shamir splitting into n pieces with threshold k makes recovery resilient to unavailable or malicious contacts; Facebook's former Trusted Contacts used 3-of-5 and was deprecated. — [SoK: Web Authentication in the Age of E2EE, arXiv 2406.18226 (2024)](https://arxiv.org/pdf/2406.18226)
- SLIP-39 (SatoshiLabs) is the standard Shamir mnemonic format but most hardware wallets other than Trezor do not implement it; listed backup failure modes: physical destruction, accidental disposal, theft, heirs unable to locate the backup. — [Spark, social recovery comparison](https://www.spark.money/tools/bitcoin-social-recovery-wallet-comparison) (vendor-neutral but secondary)
- 2-of-3 is easy but vulnerable "if 2 contacts collude against you". — [AirGap social recovery](https://support.airgap.it/guides/social-recovery)
- Shamir "has a history of being naively implemented including a number of serious vulnerabilities"; social contexts create problems plain Shamir does not handle. — [Blockchain Commons proposal](https://www.blockchaincommons.com/articles/Project-Proposal-New-Social-Key-Recovery-Approach/)

### Inferences
- For one owner without hardware keys a pragmatic set is 2-of-3 or 3-of-5 over: (a) paper Emergency Kit at home, (b) paper copy in a safe-deposit box or with a lawyer/notary, (c) owner phone (encrypted share), (d) one or two trusted people. Shares must be useless alone, versioned (share set ID), and verifiable (SLIP-39 checksums or a digest) so the owner can periodically test them without reconstructing.
- Recovery drills are mandatory: the dominant failure mode is unnoticed share loss; schedule a yearly "can you still find your share" check that validates the share checksum without revealing the secret.
- Use a vetted implementation (SLIP-39 reference code or a well-reviewed library), never home-grown polynomial code; add a time-delay + notify-owner step (Bitwarden-style waiting period) for trusted-person-initiated recovery to blunt collusion.

### Gaps
- No empirical usability study of SLIP-39/social recovery failure rates was found.
- No mature, audited .NET Shamir/SLIP-39 library was identified in this session.

## 4. Passkeys, sync/recovery, FIDO CXP/CXF, phone as recovery factor

### Takeaway
Passkeys are now portable between providers (FIDO CXP/CXF, shipped in Apple OS 26 and Bitwarden in 2025), but synced passkeys are only as recoverable as the provider account; device-bound Windows Hello passkeys die with the laptop. The phone is a good *second* factor for recovery but not an independent one if it also holds the provider account.

### Cited Findings
- FIDO published draft CXP (protocol, HPKE/DH-encrypted transfer) and CXF (format) on 2024-10-14 via the Credential Provider SIG (Apple, Google, Microsoft, 1Password, Bitwarden, Dashlane…); as of 2025 still draft specs. — [Corbado on CXP/CXF](https://corbado.com/blog/credential-exchange-protocol-cxp-credential-exchange-format-cxf); [Infosecurity Magazine](https://www.infosecurity-magazine.com/news/fido-passkey-exchange-standard/)
- Apple announced at WWDC 2025 passkey/password export from iCloud Keychain to other managers in iOS/iPadOS/macOS 26, based on CXP/CXF; Bitwarden was among the first to support it on iOS 26; passkeys with a signature counter cannot be transferred via CXP. — [heise](https://heise.de/-10452032); [Bitwarden blog](https://bitwarden.com/blog/security-vendors-join-forces-to-make-passkeys-more-portable-for-everyone/)
- Windows 11 23H2+ supports FIDO cross-device authentication (phone as authenticator, hybrid/caBLE) for all apps; persistent linking only with Android, not iOS. — [Microsoft Learn, Reference for passkeys on Windows](https://learn.microsoft.com/windows/apps/develop/security/reference)
- Device-bound passkeys support attestation; synced passkeys do not. — [Microsoft Learn, Entra External ID passkeys FAQ](https://learn.microsoft.com/entra/external-id/customers/how-to-sign-in-with-passkey)
- 1Password requires a recovery code whenever a passkey unlocks the account. — [1Password, recovery codes](https://support.1password.com/recovery-codes/)

### Inferences
- A WebAuthn passkey cannot itself decrypt data unless the PRF extension is used (WebAuthn L3 `prf`): the phone passkey can then derive a symmetric KEK to wrap the vault DEK. This is how 1Password/Bitwarden "unlock with passkey" work [not re-verified this session]. For Carlo, a phone-side passkey with PRF (or a native companion app key in Android StrongBox / iOS Secure Enclave) is the right shape of "phone KEK slot".
- Final CXP v1.0 status as of 2026-11 is unknown (Gap); do not depend on it for the vault; use it only for the owner's web-account passkeys.
- Owner identity proof on new hardware: phone signs a challenge with a non-exportable key enrolled earlier (attested if possible); this proves "the same phone", not "the same person" — combine with knowledge (recovery code) for restore.

### Gaps
- CXP/CXF final (non-draft) publication status in 2026 not found.
- Windows Hello passkey sync via Microsoft Password Manager: availability on Windows 11 Home and recovery model not documented in sources fetched.
- WebAuthn PRF support matrix (Windows Hello, Android, iOS) for 2026 not fetched.

## 5. Libraries usable from .NET 10 on Windows and macOS; KDF parameters

### Takeaway
On Windows use CNG (`Microsoft Platform Crypto Provider` for TPM keys, DPAPI-NG for protection descriptors); on macOS use Keychain/Secure Enclave via CryptoKit (Swift helper or interop); for the portable, file-level format use age (with SE/TPM plugins) or libsodium (NSec/Sodium.Core); KDF Argon2id with parameters well above the OWASP online-hashing floor because this is an offline-attack scenario.

### Cited Findings
- OWASP Password Storage Cheat Sheet Argon2id minimums: m=47104 (46 MiB) t=1 p=1; m=19456 (19 MiB) t=2 p=1; m=12288 t=3; m=9216 t=4; m=7168 t=5. scrypt N=2^17 r=8 p=1. PBKDF2-HMAC-SHA256 600,000 iterations. — [OWASP Password Storage Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html)
- RFC 9106 recommends Argon2id t=1, p=4, m=2 GiB where memory allows, otherwise t=3, p=4, m=64 MiB. — [MojoAuth summary](https://mojoauth.com/security-guides/bcrypt-vs-argon2) (secondary); primary: [RFC 9106](https://www.rfc-editor.org/rfc/rfc9106) **[pre-2024, 2021]**
- .NET 10 exposes ML-KEM / ML-DSA / SLH-DSA in `System.Security.Cryptography`; requires Windows CNG PQC support (Windows 11 / Server 2025 with PQC updates) or Linux OpenSSL 3.5+; not supported on macOS in .NET 10 (CryptoKit-based support tracked for .NET 11); check `MLKem.IsSupported`. — [Duende, PQC in .NET 10 (2026-05-14)](https://duendesoftware.com/blog/20260514-post-quantum-cryptography-in-dotnet-10); contradicted on macOS by [StartDebugging (2026-02)](https://startdebugging.net/es/2026/02/dotnet-10-post-quantum-cryptography-ml-kem-ml-dsa-slh-dsa/) (lists macOS with OpenSSL 3.5+; Duende's explanation is more plausible since .NET on macOS uses Apple's Security framework)
- age-plugin-se (Swift/CryptoKit, Secure Enclave) — [GitHub](https://github.com/remko/age-plugin-se)
- Windows TPM-backed key storage via CNG Platform Crypto Provider, DPAPI-NG (`NCryptProtectSecret`) — [Microsoft Learn, CNG DPAPI](https://learn.microsoft.com/windows/win32/seccng/cng-dpapi) **[not re-verified]**
- libsodium (XChaCha20-Poly1305, crypto_pwhash = Argon2id, sealed boxes) and .NET bindings NSec / Sodium.Core — [libsodium docs](https://doc.libsodium.org/) **[not re-verified]**

### Inferences
- .NET 10 has no built-in Argon2id; use libsodium (`crypto_pwhash`, via NSec or Sodium.Core) or Konscious.Security.Cryptography (pure managed; slower, check maintenance). [not re-verified]
- For a recovery code with ≥128 bits entropy the KDF is not the security boundary (brute force infeasible), so moderate Argon2id (e.g. m=256 MiB, t=3, p=4, ~1 s on the laptop) suffices; for any human-chosen passphrase use the strongest the slowest target device tolerates (RFC 9106 first option, 2 GiB) — because the attacker has the stolen disk offline and no attempt limit exists.
- Portable restore to Mac Studio favours a self-describing envelope format (age-like header with per-slot stanzas) so a macOS build can open it without Windows APIs; TPM and Secure Enclave slots are platform-specific stanzas, recovery-code and phone slots are portable.
- PQC: since vault backups are long-lived ("harvest now, decrypt later"), a hybrid X25519+ML-KEM-768 wrap for the phone/public-key slot is state of the art; symmetric slots (recovery code -> AES-256/XChaCha20) are already quantum-resistant. macOS gap in .NET 10 means ML-KEM would need a CryptoKit helper on Mac (macOS 26 CryptoKit adds ML-KEM per Apple WWDC 2025 [not re-verified]).

### Gaps
- Exact current TPM 2.0 support of `age-plugin-tpm` and any .NET TPM library (TSS.MSR) maintenance status not checked.
- Argon2id tuning on the owner's specific laptop needs a local benchmark.

## 6. Device stolen: Windows 11 Home encryption, remote lock/wipe, revocation

### Takeaway
Windows 11 Home has Device Encryption (BitLocker with TPM protector) only when signed in with a Microsoft account, and Find My Device can locate and lock but there is no documented consumer remote wipe; so theft defence must rely on full-disk encryption + Windows Hello + Carlo-level revocation (rotate KEKs, revoke tokens from another device).

### Cited Findings
- Device encryption is available on all Windows editions; since Windows 11 24H2 the DMA and HSTI/Modern Standby prerequisites are removed so more devices qualify; it encrypts OS and fixed drives, not USB; recovery key goes to the MSA; local-account-only devices remain unprotected (clear key). Check `msinfo32` "Device Encryption Support". — [Microsoft Learn, BitLocker overview](https://learn.microsoft.com/windows/security/operating-system-security/data-protection/bitlocker/#device-encryption)
- Find My Device: needs a Microsoft account and location enabled; from account.microsoft.com/devices you can Lock; locking signs out all users; then reset the password. — [Microsoft Support, Find and lock a lost Windows device](https://support.microsoft.com/help/11579); [ElevenForum](https://www.elevenforum.com/t/use-find-my-device-to-remotely-lock-your-windows-11-device.3884/)
- No source found documenting remote wipe for consumer (non-Intune) Windows 11 Home. — (search returned none)

### Inferences
- TPM-only BitLocker (no pre-boot PIN) protects against disk removal but a thief who can boot to the Windows login screen faces only Windows Hello/PIN, which is anti-hammering-protected by the TPM. Pre-boot PIN (TPM+PIN) is a Group Policy/manage-bde setting; availability on Home edition with Device Encryption is uncertain (Gap).
- Carlo-level revocation runbook on theft: (1) from phone, mark laptop device ID revoked in the assistant's signed device registry; (2) rotate all bearer tokens (Telegram bot, API keys, panel tokens) the laptop held — the thief may have them in memory-dumpable form only if unlocked, but treat as compromised; (3) restore vault on new hardware from recovery code/phone slot, rotate DEK, re-encrypt, remove the dead TPM slot; (4) mark backups made before theft as "old-key era"; (5) Find My Device lock + MSA password change; (6) the stolen laptop's TPM key cannot be used without Windows Hello on that device, but rotation removes the residual risk.
- Owner should verify Device Encryption is actually ON (not "clear key" state) and that the 48-digit recovery key is in the MSA *and* printed in the Emergency Kit.

### Gaps
- Whether Windows 11 Home exposes TPM+PIN pre-boot authentication with Device Encryption.
- Whether Microsoft added any consumer remote wipe in 2025-2026.
- NIST SP 800-63B-4 (final 2025) recovery/authenticator-binding guidance was not fetched in this session; it is the right normative source for "binding a new authenticator after loss" and should be cited in the spec.
