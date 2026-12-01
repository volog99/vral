# Trasloco e disastri: moving and recovering a local-first assistant "self" to new hardware (state of the art, as of 2026-11-01)

Scope: disaster recovery after PC loss and planned migration (Windows 11 to a new PC or to macOS/Apple Silicon) for a .NET 10 + SQLite personal assistant with an Android companion.
Method: about 20 web/doc lookups (WebSearch, WebFetch, Microsoft Learn MCP). Several items rest on community or vendor-blog sources, marked as such. Sources from before 2024 are flagged [pre-2024].

## 1. Migration patterns for local-first apps and personal data: what works, failure modes

### Takeaway
The products that migrate reliably all ship (1) a single self-describing backup bundle, (2) a restore path built into first-run onboarding on a fresh install, and (3) an encryption key the user keeps outside the machine ("emergency kit"). They fail in the same places: a lost key makes the backup worthless, database and files get out of sync, secrets bound to the device do not move, and restoring over a used install breaks.

### Cited Findings
- Home Assistant (2025.1 "3-2-1 backup" redesign): backups are encrypted by default with AES-128. The key ships in a downloadable "emergency kit" (offered at setup, re-downloadable later from Settings > System > Backups), and HA advises storing it outside the HA system. Without the key and without access to the instance, the backup cannot be restored. — [HA emergency kit](https://home-assistant.io/more-info/backup-emergency-kit); [HA blog 3-2-1 backup, 2025-01-03](https://www.home-assistant.io/blog/2025/01/03/3-2-1-backup/); [HA release 2025.1](https://home-assistant.io/blog/2025/01/03/release-20251/)
- Nabu Casa (HA cloud backup) does not store the encryption key and cannot help decrypt backups if the key is lost. Community threads show real users locked out ("Lost encryption key", "Lost my backup key?"). — [Nabu Casa support](https://support.nabucasa.com/hc/en-us/articles/26323093151901); [HA community: lost encryption key](https://community.home-assistant.io/t/lost-encryption-key/913110); [HA community: lost my backup key](https://community.home-assistant.io/t/lost-my-backup-key/882425)
- HA moves to new hardware by flashing the new device and choosing "Restore from backup" on the onboarding screen. Community guides report it works across CPU architectures and re-pulls Core and add-ons at matching versions. Reported gotchas: area assignments drop, ZHA needs a reload, the IP changes, and Zigbee/Z-Wave may need re-pairing. Guides advise keeping the old machine intact until the new one is verified. (Community/blog sources, not official; the version-matching claim comes from a single source.) — [hometechops migrate HA](https://hometechops.com/smart-home/migrate-home-assistant-new-server); [raspberry.tips HA restore guide](https://raspberry.tips/en/smart-home/home-assistant-backup-restore-guide); [HA community migration to new hardware](https://community.home-assistant.io/t/migration-to-new-hardware/732228)
- Unverified: a ZimaSpace blog claims HA 2026.4 moved new encrypted backups to "SecureTar v3". I could not confirm this in official sources. — [ZimaSpace blog](https://shop.zimaspace.com/blogs/tech-ai-hub/backup-encryption-fails-home-nas-restore)
- Immich (official docs): the database holds paths and metadata and Immich does not rescan the library, so a DB backup is essential but contains no photos. By default it dumps the DB daily at 02:00 and keeps the last 14 dumps. Restore can run from onboarding on a fresh install (same `.env`/compose, data dirs moved in, upload a `.sql.gz`). Restore wipes the current DB but takes a restore point first, and a corrupted backup or missing admin user triggers an automatic rollback. Restoring over a used install causes Postgres conflicts. If the DB and the files are backed up at different times, restored assets break. The advice is to stop the server, or else back up the DB first and the files second, so the worst case is orphan files rather than dangling references. Cross-version restores need migrations, so restoring to a compatible version is preferred, and some deployments need `DB_SKIP_MIGRATIONS=true` during restore. — [Immich backup and restore docs](https://docs.immich.app/administration/backup-and-restore/)
- Signal: in Sept 2025 it introduced optional end-to-end-encrypted "Secure Backups". The recovery key is generated on the device and never sent to Signal's servers. Version 8.30 (Sept 2026) added encrypted on-device backups to iOS and desktop, with cross-platform restore and no size limits, and the file can live on an external drive or home server. Hosted free tier keeps 45 days of media. — [Help Net Security 2026-09-30](https://www.helpnetsecurity.com/2026/09/30/signal-encrypted-backups-ios-8-30/); [BleepingComputer](https://www.bleepingcomputer.com/news/security/signal-adds-encypted-local-backup-support-to-ios-desktop-apps/amp/); [Michael Tsai blog 2025-11-28](https://mjtsai.com/blog/2025/11/28/secure-signal-backups/); [CyberInsider](https://cyberinsider.com/signal-brings-encrypted-local-backups-to-iphone-and-desktop/)
- Signal Direct Device Transfer needs both devices present and does not create a backup. Signal recommends enabling Secure Backups beforehand as a fallback in case the transfer fails. Restoring a Desktop backup unlinks the phone from Desktop, so you must relink. A lost backup file or lost recovery key means no restore. — [Signal support: transfer](https://support.signal.org/hc/articles/10075160307482); [Signal Desktop Backups](https://support.signal.org/hc/en-us/articles/10870366816410-Signal-Desktop-Backups); [Signal Android on-device backups troubleshooting](https://support.signal.org/hc/en-us/articles/10075152150426-Troubleshooting-Android-On-device-backups)
- Windows Backup app (2025): two routes. Backup-and-restore goes through OneDrive and the Microsoft account. PC-to-PC "Transfer information to a new PC" works over the same network with a one-time pairing code, and the target must be Windows 11 24H2+. Program Files (third-party apps) do not transfer; the restore route leaves app placeholders. A Nov 2025 Microsoft Q&A thread reports the Transfer option missing on a new laptop, with no fix confirmed. One Microsoft support page says the feature "is no longer available", which conflicts with the other sources and has an unclear date. — [Microsoft Support: transfer to new PC](https://support.microsoft.com/en-us/windows/experience/backup-recovery/transfer-your-files-and-settings-to-a-new-windows-pc); [Computerworld how to migrate](https://www.computerworld.com/article/3585794/how-to-migrate-to-a-new-windows-pc.html); [Windows Latest 2025-02-18](https://windowslatest.com/2025/02/18/microsofts-secret-windows-11-tool-lets-you-move-data-between-two-pcs/amp); [MS Q&A transfer option missing](https://learn.microsoft.com/en-us/answers/questions/5617038/window-backup-transfer-option-is-not-showing-up-on)
- Apple Migration Assistant (community reports, no 2025 Apple doc found): files move, but "Local Items" and iCloud Keychain passwords often do not. The workaround is to sign in to iCloud Keychain on the new Mac. A TidBITS user hypothesises that Local Items is machine-bound (stored in a UUID-named folder); this is unconfirmed. Machine-bound app activations and FileVault must be redone (the latter claim comes from a tool-vendor blog). — [Apple Community: Migration Assistant & Keychain](https://discussions.apple.com/thread/254171606); [Apple Community: keychain not in Passwords app](https://discussions.apple.com/thread/256317380); [TidBITS talk: Local Items keychain](https://talk.tidbits.com/t/it-seems-local-items-keychain-can-not-easily-be-transferred-to-a-new-machine/19109); [bundlehunt guide](https://bundlehunt.com/blog/migrate-old-mac-to-new-mac)

### Inferences
- The pattern for Carlo: one versioned "body bundle" (manifest + schema version + content hashes + consistent SQLite snapshots + files + a list of device-bound secrets that must be re-issued rather than copied). It should be restorable only on a fresh install, from first-run onboarding, with automatic rollback if verification fails.
- The emergency-kit lesson is the strongest one. The bundle key must exist outside the PC (paper or a password manager, plus the phone), and a scheduled drill should prove the owner can still find it.
- Immich's ordering rule (DB first, files after, or quiesce) applies directly to a SQLite plus file-store design.
- OS migration tools (Windows Backup, Migration Assistant) do not move app runtimes, device-bound secrets or keychain-local items. Carlo must not rely on them; at most they carry the owner's personal files.

### Gaps
- I did not research Obsidian/Logseq vault migration specifically (no sources fetched). My general knowledge: vaults are plain folders, so they are trivially portable, and the main failure is sync-conflict duplicates. This is not cited.
- Ente's migration and export behaviour was not researched.
- No official HA documentation was found on version-matching rules for cross-version restores.

## 2. Cutover and split-brain: making sure only one "live Carlo" exists

### Takeaway
A lease or lock alone does not stop two Carlos writing at once: a paused or partitioned old instance can wake up and keep acting. The standard fix is a monotonically increasing fencing token (an epoch) that every protected resource checks, rejecting writes that carry a stale number. Signal's "restore unlinks the old device" and HA's "keep the old box until verified" are product-level versions of the same idea.

### Cited Findings
- Kleppmann's argument (2016 post [pre-2024], summarised secondhand): a lease does not guarantee safety under GC pauses, clock jumps or network delay. The protected resource must check a fencing token that rises with each lock grant and reject writes with an older token. A worked example: A holds token 41, pauses, its lease expires, B gets token 42, A wakes and writes with 41, and the write is rejected. Redlock is criticised for relying on bounded clocks and pauses. — [sdxpy Distributed Lock Manager](https://third-bit.com/sdxpy/distlock/); [DEV: building a distributed lock service](https://dev.to/pixperk/lowkey-building-a-distributed-lock-service-that-actually-works-38gc); [Hazelcast: long live distributed locks](https://hazelcast.com/blog/long-live-distributed-locks/)
- Hazelcast's FencedLock uses Raft and is described as not vulnerable to split-brain, following Kleppmann's naming. — [Hazelcast blog](https://hazelcast.com/blog/long-live-distributed-locks/)
- The sources agree that a lease alone is insufficient: either the resource checks fencing tokens, or the operations must be idempotent. — [DevX: distributed locking](https://www.devx.com/technology/understanding-distributed-locking-for-high-scale-systems/)
- Product precedent: restoring a Signal Desktop backup unlinks the phone from Desktop, so the old link has to be re-established deliberately. — [Signal Desktop Backups](https://support.signal.org/hc/en-us/articles/10870366816410-Signal-Desktop-Backups)
- Product precedent: HA migration guides advise keeping the old machine intact (but not live) until the new one is verified. — [hometechops](https://hometechops.com/smart-home/migrate-home-assistant-new-server)

### Inferences
- Carlo design: give the identity an `epoch` counter, held by a fencing authority outside both machines. Candidates are the phone companion, the owner's cloud repo, or a tiny remote record. Every external side effect checks the epoch: Telegram bot token use, git push, sending messages, writing to the phone, spending money. Cutover order: (1) the old instance enters read-only drain, (2) final snapshot, (3) restore on the new instance and verify, (4) epoch++ granted to the new instance, (5) the old instance sees a stale epoch and refuses side effects permanently ("retired" tombstone), and (6) credentials are rotated where the old copy could still act (bot tokens, API keys).
- Dual-run verification is possible without split-brain if the new instance runs in shadow mode: same inputs, side effects suppressed, outputs diffed against the live one, before the epoch switch.
- External services that do not accept fencing tokens (Telegram, GitHub) can only be fenced by credential rotation or single-holder tokens. Rotation after cutover is therefore the real fence for them.

### Gaps
- I did not fetch Kleppmann's original post (2016, pre-2024); claims rely on secondary summaries that agree with each other.
- I found no published write-up of single-user "personal agent" cutover with measurements.

## 3. Cross-platform portability for .NET 10, SQLite, secrets, OS integration and local inference

### Takeaway
The SQLite file itself is fully portable (byte order and word size do not matter), but it must be copied consistently via the backup API, `VACUUM INTO` or `sqlite3_rsync`, never as a raw copy of a live DB with its WAL. The real portability breakers are Windows-only secret stores: DPAPI's `ProtectedData` throws on macOS, and TPM/Windows Hello keys cannot be exported by design. On the AI side, LoRA adapters move between runtimes only through format conversion against the same base model, and quantised bases add risk.

### Cited Findings
- SQLite official: the format is cross-platform across 32/64-bit and big/little-endian machines, and a database created on one machine can be copied to a machine with a different architecture. All SQLite 3 releases read files from 3.0.0. Forward compatibility is "usually, but not completely". The US Library of Congress recommends SQLite for long-term preservation. — [sqlite.org onefile](https://www.sqlite.org/onefile.html)
- SQLite official ("How to corrupt"): a copy taken mid-transaction is corrupt, and a raw copy is safe only when no transaction is in progress. The `-wal`/`-journal` file must travel with the DB if a transaction failed, and deleting or renaming a hot journal breaks recovery. Network filesystems (especially NFS) have locking bugs. Calling `close()` on any fd of the DB (e.g. a backup thread reading it) drops POSIX locks. Safe methods: the online backup API, `VACUUM INTO 'file'`, and `sqlite3_rsync` (since 3.47.0, over SSH). — [sqlite.org howtocorrupt](https://www.sqlite.org/howtocorrupt.html)
- .NET: `ProtectedData.Protect/Unprotect` (DPAPI) throw `PlatformNotSupportedException` on Linux and macOS. DPAPI keys live in the Windows user profile. — [MS Learn: APIs that always throw](https://learn.microsoft.com/dotnet/core/compatibility/unsupported-apis#systemsecuritycryptography); [MS Learn: ProtectedData class](https://learn.microsoft.com/dotnet/api/system.security.cryptography.protecteddata)
- ASP.NET Core Data Protection key ring is XML files at `%LOCALAPPDATA%\ASP.NET\DataProtection-Keys` on Windows and `$HOME/.aspnet/DataProtection-Keys` on macOS/Linux. — [MS Learn: key storage format (aspnetcore-10.0)](https://learn.microsoft.com/aspnet/core/security/data-protection/implementation/key-storage-format?view=aspnetcore-10.0)
- .NET 10 on macOS: support for the OpenSSL-backed types (RSAOpenSsl, DSAOpenSsl, ECDiffieHellmanOpenSsl) was removed. macOS cannot load certificate private keys without a keychain (`EphemeralKeySet` throws). On macOS, `X509Store` is a projection of keychains, and custom stores are CurrentUser only, under `~/Library/Keychains`. — [MS Learn: cross-platform cryptography](https://learn.microsoft.com/dotnet/standard/security/cross-platform-cryptography)
- TPM-bound and Windows Hello keys (community/Microsoft Q&A, no official Microsoft statement found): a new or replaced TPM cannot open credentials protected by the old one, clearing the TPM loses anything bound to it (e.g. BitLocker without a recovery key), and Hello must be re-enrolled. — [MS Learn Q&A](https://learn.microsoft.com/en-us/answers/a/12816316); [helpdeskgeek TPM after motherboard swap](https://helpdeskgeek.com/fix-tpm-error-after-replacing-motherboard-windows-11/); [1Password community TPM/Hello](https://1password.community/discussion/comment/632746/)
- llama.cpp: after its LoRA refactor, any PEFT LoRA adapter can be converted to a GGUF adapter (GGUF-my-LoRA) and loaded on a GGUF base with `--lora`/`--lora-scaled`. llama-server supports hot-swapping adapters via `POST /lora-adapters`. The alternative is to merge (PEFT `merge_and_unload`), convert, then quantise, which bakes the adapter in. — [llama.cpp discussion #10123 GGUF-my-LoRA](https://github.com/ggml-org/llama.cpp/discussions/10123)
- mlx-lm `fuse.py` can export fused models to GGUF only for llama/mixtral/mistral model types; the default output is f16 (unquantised), and dequantisation is opt-in. A HF forum report shows adapter-loaded inference working while a fused checkpoint from a quantised base failed. — [mlx-lm fuse.py](https://raw.githubusercontent.com/ml-explore/mlx-lm/main/mlx_lm/fuse.py); [HF forum: Gemma adaptors fuse](https://discuss.huggingface.co/t/gemma4-e4b-adaptors-fuse-after-training-how/176429)

### Inferences
- Secrets need a portable envelope. Keep a platform-neutral master key (e.g. an age/XChaCha key, or a key derived from the owner's passphrase) that wraps all app secrets. The OS store (DPAPI/TPM on Windows, Keychain/Secure Enclave on macOS) protects only that master key at rest on each machine. Migration re-wraps the master key on the target. Anything TPM-bound (Windows Hello proofs, device keys) is re-enrolled, not migrated. This matches the owner-identity memory note (PC proof via Windows Hello + TPM): on a new PC that proof must be re-enrolled via the other proofs (phone, codes).
- The Data Protection key ring on Windows is DPAPI-encrypted at rest by default. Moving it to macOS requires either an explicit cross-platform key-encryption option or regenerating the keys, which invalidates previously protected payloads. This comes from general knowledge of ASP.NET Core defaults and should be verified against the "configure Data Protection" docs.
- Paths: use `Environment.GetFolderPath`/`Path.Combine` everywhere. `%LOCALAPPDATA%` maps roughly to `~/Library/Application Support` on macOS. The bundle should store relative paths with `/` and normalise line endings and case (APFS is case-insensitive by default but case-preserving, as is NTFS). This is general knowledge, not fetched.
- Windows UI Automation has no drop-in macOS equivalent. The macOS counterpart is the Accessibility API (AXUIElement) behind a TCC permission prompt, so OS-integration tools must sit behind an interface with per-OS adapters. This is general knowledge, not fetched.
- For LoRA: keep the training artifact canonical, i.e. the PEFT/safetensors adapter at full precision plus the exact base model id and revision hash. Regenerate runtime-specific artifacts (GGUF adapter for llama.cpp, MLX format) per target. Do not assume an adapter trained on a quantised base in one runtime transfers to another quantisation; re-evaluate on a fixed eval set after every conversion.

### Gaps
- I found no quantified study of quality loss when applying an f16 LoRA to Q4/Q5 GGUF bases, or across MLX and llama.cpp quantisation schemes.
- I did not fetch the MLX vs llama.cpp Metal vs CUDA performance comparisons.
- The official ASP.NET Core Data Protection cross-platform key-encryption options were not fetched.

## 4. Disaster recovery for one person: RTO/RPO, runbooks, drills, bare-metal restore

### Takeaway
DR literature arranges strategies along a ladder that trades cost against speed: backup-and-restore (RPO hours, RTO ≤24 h), pilot light, warm standby (RPO seconds, RTO minutes), and active-active. For one person, the realistic target is backup-and-restore with frequent encrypted off-site snapshots plus a rehearsed runbook. Google's DiRT shows that backups that have never been restored are not backups.

### Cited Findings
- AWS Well-Architected REL13: backup and restore has RPO in hours and RTO in 24 hours or less. Pilot light and warm standby both keep a copy of the environment in a recovery location and need scaling up at recovery time. Warm standby has RPO in seconds and RTO in minutes. Training guides put pilot light at tens of minutes; third-party figures vary. — [AWS Well-Architected REL13-BP02](https://docs.aws.amazon.com/wellarchitected/latest/framework/rel_planning_for_recovery_disaster_recovery.html); [AWS DR whitepaper PDF](https://docs.aws.amazon.com/whitepapers/latest/disaster-recovery-workloads-on-aws/disaster-recovery-workloads-on-aws.pdf); [CBT Nuggets DR strategies](https://cbtnuggets.com/blog/certifications/cloud/aws-disaster-recovery-pilot-light-warm-standby-multi-site)
- Google DiRT, founded by SREs in 2006, deliberately triggers real and fictitious failures across systems, processes and people. After Superstorm Sandy, DiRT exposed systems without adequate backups and unexpected dependencies. Its lead, Kripa Krishnan: having plans and backup tech is not enough; people must test, change and perfect them. Small service-specific tests should run continuously; big events target complex, less-tested interfaces. — [ACM Queue "Weathering the Unexpected" [pre-2024, 2012]](https://queue.acm.org/detail.cfm?id=2371516); [Google Cloud blog: SRE principles for business continuity](https://cloud.google.com/blog/products/management-tools/sre-principles-in-practice-for-business-continuity/); [O'Reilly Chaos Engineering ch.5 DiRT [pre-2024]](https://oreilly.com/library/view/chaos-engineering/9781492043850/ch05.html)
- Practitioner advice: confirm that the people who must recover can actually restore, know where the backups are, and that more than one person has access. — [Voice of the DBA: Expect the unexpected with DiRT [pre-2024, 2019]](https://voiceofthedba.com/2019/12/05/expect-the-unexpected-with-dirt/)
- HA's 2025 backup redesign is explicitly framed on the 3-2-1 rule (3 copies, 2 media, 1 off-site) and adds automatic scheduled backups to local and off-site locations. — [HA blog 3-2-1 backup](https://www.home-assistant.io/blog/2025/01/03/3-2-1-backup/)
- Immich's defaults are a concrete self-hosting RPO baseline: a daily DB dump with 14 retained. — [Immich docs](https://docs.immich.app/administration/backup-and-restore/)

### Inferences
- Suggested targets for Carlo (inference, to be decided by the owner):
  - RPO ≤ 1 h for memory and decision logs, using continuous encrypted off-site snapshots via `VACUUM INTO` or `sqlite3_rsync`, plus git for repo state.
  - RPO ≤ 24 h for bulky caches and models, which are re-downloadable.
  - RTO ≤ 4 h from a bare new machine. This needs a one-command bootstrap: install the .NET 10 runtime, clone the repo, fetch and decrypt the bundle with the emergency-kit key, restore, verify hashes and schema, run self-tests, then the epoch grant.
- Owner-only physical steps: buy and unbox hardware, OS install and account, enrol Windows Hello/Touch ID/TPM, produce the emergency kit (offline key), approve the epoch grant from the phone, and physically wipe or retire the old device. Everything else should be scripted and self-verifying.
- A "restore day" drill (e.g. quarterly) restores the latest bundle into a temp data dir or VM, runs the verification suite and reports measured RTO and the actual data age (RPO). This matches CLAUDE.md's rule of never touching the real data dir.

### Gaps
- I found no self-hosting community write-up with measured bare-metal restore times for a comparable single-user stack. HA and Immich give the procedures but not timings.
- I did not fetch the AWS whitepaper's full text; the numbers come from the Well-Architected page summary.

## 5. Health and integrity monitoring of the "body"

### Takeaway
Backblaze's 2025 data shows HDD fleets fail at about 1.4% per year, with large spread by model. For NVMe SSDs (the likely Carlo disk), the standard SMART health log gives clear early-warning fields: Percentage Used, Available Spare vs Threshold, and the Critical Warning bits. These are probabilistic signals, not certainties.

### Cited Findings
- Backblaze 2025 (published Feb 2026): HDD AFR 1.36% (2024: 1.55%), Q4 2025 1.13%, lifetime 1.30%, about 344-349k drives. The worst model was a Toshiba MG08ACA16TEY at 6.30%. A roughly 7.5-year-old HGST 8TB hit 10.29% in Q4 2025 and was flagged for migration. The 2025 report covers HDDs only and excludes boot drives; no 2025 SSD AFR was found. — [Backblaze Drive Stats 2025](https://www.backblaze.com/blog/backblaze-drive-stats-for-2025/); [BusinessWire release 2026-02-12](https://www.businesswire.com/news/home/20260212236512/en/Backblaze-Publishes-2025-Drive-Stats-Report-13-Years-of-Data-Show-a-Growing-Healthier-Drive-Fleet)
- NVMe SMART/health log fields:
  - Percentage Used is a vendor estimate of endurance consumed. It can exceed 100, and 100 "may not indicate a device failure".
  - Available Spare is a normalised 0-100%, with a typical threshold of 10%.
  - Critical Warning bits: bit 0 spare below threshold, bit 1 temperature over threshold, bit 2 reliability degraded by media/internal errors, bit 3 media read-only.
  — [Intel NVMe SMART reference](https://www.intel.com/content/www/us/en/support/articles/000056596.html); [Kingston SSD SMART attributes PDF](https://media.kingston.com/support/pdf/ssd-smart-attribute.pdf); [MS Learn NVME_HEALTH_INFO_LOG](https://learn.microsoft.com/mt-mt/windows/win32/api/nvme/ns-nvme-nvme_health_info_log)
- Percentage Used is the early warning that gives time to buy a replacement. The real failure signals are media errors, the reliability-degraded bit, spare exhaustion and read-only mode. A drive can show 50% used but 5% spare if bad blocks eat the spare pool. — [Netdata: NVMe percentage used](https://www.netdata.cloud/guides/nvme/nvme-percentage-used-high/); [Netdata: NVMe available spare](https://www.netdata.cloud/guides/smartctl-disk-monitoring/smartctl-nvme-available-spare/)
- SMART predicts probability, not certainty (MinIO docs). A forum case shows an NVMe at 102% used with a FAILED self-assessment, yet the moderator said high wear alone did not mean imminent failure (anecdotal). — [MinIO SMART monitoring](https://docs.min.io/aistor/operations/monitoring/smart-drive-metrics/); [Unraid forum](https://forums.unraid.net/topic/82160-nvme-cache-went-bad-in-smart-test-but-i-cannot-see-why/)
- Windows exposes the NVMe health log natively via `NVME_HEALTH_INFO_LOG` (storage IOCTL), so no third-party tool is strictly required. — [MS Learn NVME_HEALTH_INFO_LOG](https://learn.microsoft.com/mt-mt/windows/win32/api/nvme/ns-nvme-nvme_health_info_log)

### Inferences
- Alert ladder for Carlo:
  - Yellow ("plan the move"): Percentage Used ≥ 80%, Available Spare within 2x of its threshold, any media errors rising, or `PRAGMA integrity_check`/`quick_check` failing.
  - Red ("move now"): any Critical Warning bit, spare below threshold, or read-only mode. Trigger an immediate off-site snapshot and notify the owner on Telegram/phone.
  - The trend over time matters more than absolute values.
- Battery and thermal: on Windows, `powercfg /batteryreport` and WMI expose battery design vs full-charge capacity; NVMe composite temperature is in the health log. On macOS, `smartctl` (smartmontools) and IOKit/`system_profiler` give the equivalents. General knowledge, not fetched.
- Check the integrity of the "self" too, not only the disk: periodic SQLite `quick_check`, hashes of bundle contents, and a test restore of the latest snapshot.

### Gaps
- I found no peer-reviewed 2024-2026 study quantifying how well NVMe SMART predicts failures for consumer SSDs.
- Backblaze 2025 SSD (boot drive) AFR figures were not located.
- Battery and thermal monitoring APIs were not researched with sources.

## 6. Continuity when the assistant is down: degraded mode on the phone, read-only memory from a backup

### Takeaway
I found no direct product precedent for an "assistant degraded mode" during the research. The closest patterns are Signal's recovery-key-protected backup files that can live on any drive or home server, and the general DR "pilot light" idea of keeping a minimal core always available.

### Cited Findings
- Signal on-device backups are encrypted files the user can keep on an external drive or home server, protected by a recovery key that never leaves the user's control. — [BleepingComputer](https://www.bleepingcomputer.com/news/security/signal-adds-encypted-local-backup-support-to-ios-desktop-apps/amp/); [Michael Tsai](https://mjtsai.com/blog/2025/11/28/secure-signal-backups/)
- Pilot light keeps core services or data running in a recovery location and scales the rest only when needed. — [AWS Well-Architected REL13-BP02](https://docs.aws.amazon.com/wellarchitected/latest/framework/rel_planning_for_recovery_disaster_recovery.html)
- SQLite databases are portable to any architecture, including ARM Android phones. — [sqlite.org onefile](https://www.sqlite.org/onefile.html)

### Inferences
- A "pilot light Carlo" on the Android companion could hold:
  - a read-only, encrypted, periodically synced subset of memory as a SQLite file (portable to ARM);
  - the owner-identity proofs and the fencing-epoch authority;
  - a minimal capability set: answer from memory, show the last state and pending tasks, queue requests for later, alert on body health.
  The phone should never take the writer role unless granted the epoch, so split-brain is avoided by design.
- Read-only access from a backup: the snapshot format should be openable by a standalone viewer (SQLite plus a small schema doc) without the full host. This follows SQLite's long-term-preservation property.

### Gaps
- I found no sources on existing personal-assistant or local-first apps that offer a phone-side degraded mode. This area should be designed from first principles or researched further.
