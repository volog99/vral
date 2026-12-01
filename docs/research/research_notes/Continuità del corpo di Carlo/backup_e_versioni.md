# Backup and versions for a local-first assistant (one Windows 11 Home laptop)

Data: 2026-11-01 · Stato: research notes (input for the CONTINUITA spec, not evidence of implementation) · Autore: research subagent (Claude)

Scope: automatic, versioned, verifiable backup of an assistant data dir made of SQLite (WAL) databases, an append-only verbatim conversation archive (never deleted), encrypted vault files, config, LoRA adapters (hundreds of MB) and optional model weights (GBs).
Convention: "Cited Findings" = fact from the linked source (fetched or search-summarised on 2026-11-01). "Inferences" = my reasoning, not sourced. Anything from before 2024 is flagged **[pre-2024]**.

Storico
- 2026-11-01: first version (17 web lookups).

## 1. Best-practice rules (3-2-1, 3-2-1-1-0, immutable/air-gapped, ransomware) for one person at home

### Takeaway
The authoritative baseline (CISA #StopRansomware guide) is: offline, encrypted backups of critical data, restore regularly tested; the industry extension 3-2-1-1-0 adds one offline/immutable copy and zero errors on a verified restore. For one person this maps to: live data + local versioned repo (USB disk or second PC) + offsite immutable copy, plus scheduled automated restore checks.

### Cited Findings
- CISA #StopRansomware Guide (prevention section): keep offline, encrypted backups of critical data and regularly test that they can be restored; backup procedures should be tested on a regular schedule as part of disaster-recovery exercises. Guide mapped to CISA Cross-Sector Cybersecurity Performance Goals; current version is the September 2023 revision **[pre-2024, still the current CISA guide]** — [CISA](https://www.cisa.gov/stopransomware/ransomware-guide); [Cybersecurity Dive on the 2023 update](https://www.cybersecuritydive.com/news/cisa-updates-ransomware-guide-3-years/651145/)
- CISA: many ransomware variants search for reachable backups and delete or encrypt them, which blocks recovery unless the ransom is paid — this is the rationale for offline copies — [CISA](https://www.cisa.gov/stopransomware/ransomware-guide)
- 3-2-1-1-0 = 3 copies, 2 media, 1 offsite, 1 offline or immutable, 0 errors on verified restore; also recommends scanning backups for malware before restoring (expert commentary, Oct 2026, secondary source) — [The Hacker News, 2026-10](https://thehackernews.com/expert-insights/2026/10/your-backup-isnt-ransomware-proof-just.html)
- Offline and immutable are related but different: offline reduces attacker reach; immutable prevents modification/deletion even if reachable (vendor blog) — [MyDataPath](https://www.mydatapath.com/blog/immutable-backup-strategy-ransomware/)
- No setup is permanently ransomware-proof; offline copies still need testing and must be kept separate from everyday credentials (secondary) — [iTechGuides](https://www.itechguides.com/how-to-make-and-test-ransomware-resistant-backups/)
- Object lock "is no magic": it only helps when other precautions (credential separation) are in place; a user notes it can be defeated only by deleting the whole provider account — [Kopia forum](https://kopia.discourse.group/t/does-object-lock-provide-real-additional-protection-over-provider-lifecycle-policies/3686)

### Inferences
- For a single laptop, the realistic 3-2-1-1-0 is: (1) live data dir; (2) local versioned, encrypted, deduplicated repository on a USB disk that is unplugged most of the time (offline copy) or on a second home PC; (3) offsite copy on an S3-compatible bucket with Object Lock/bucket lock (immutable copy); (0) automated restore drill with recorded result.
- The key threat model difference for an AI assistant: the assistant host itself holds the backup credentials. If the host (or a prompt-injected tool) is compromised, any credential it holds that can delete backups is equivalent to having no immutable copy. The backup writer key must be "write/append-only"; deletion/retention changes need a separate owner-held credential (not stored on the laptop, or stored only in the vault behind owner verification).
- The append-only conversation archive is itself a natural fit for immutable storage: it never changes, so retention-locked objects cost nothing in churn.

### Gaps
- Did not fetch NIST SP 800-209 / NIST IR 8374 (Ransomware Risk Management profile) text in this session; cite only after verification.
- No primary-source origin for "3-2-1-1-0" (it is a vendor-industry term, often attributed to Veeam); not verified here.

## 2. Tools and techniques: restic, borg, kopia, duplicacy, rclone

### Takeaway
All mainstream tools use client-side encryption plus content-defined chunking with dedup; restic and kopia are the two that run natively and well on Windows. Kopia is the only one with first-class S3 Object Lock support and Reed-Solomon error correction; restic's ransomware protection relies on rest-server `--append-only`, and it has native Windows VSS (`--use-fs-snapshot`). Both are drivable as a subprocess with JSON output from a .NET host.

### Cited Findings
- Kopia: end-to-end client-side encryption with user-held keys, AES-256 or ChaCha20, covering contents and file names; rolling-hash content-defined chunking so only changed parts of large files upload; repository-wide dedup, renamed/moved files not re-uploaded; compression pgzip, s2, zstd; Reed-Solomon error correction against bitflips/bitrot; redundant index/metadata so it can often recover from partial repository loss, but cannot recover corrupt data files; backends: S3 and S3-compatible, Azure, B2, GCS, WebDAV, SFTP, rclone backends, local/network, Kopia Repository Server; CLI (full features) and GUI — [Kopia features](https://kopia.io/docs/features/)
- Kopia Object Lock: works on B2 only through the S3-compatible backend, not the native B2 backend; object-lock extension enabled via maintenance settings, and the full-maintenance interval must be at least 1 day shorter than the retention period; once a B2 bucket has Object Lock enabled it cannot be disabled (forum/issue, not official docs) — [kopia issue #1067](https://github.com/kopia/kopia/issues/1067); [Kopia forum](https://kopia.discourse.group/t/backblaze-b2-vs-s3/2343)
- Restic on Windows: `--use-fs-snapshot` uses VSS, creating a snapshot per volume so files locked by other processes can be backed up; tunables `vss.timeout` (default 120 s), `vss.exclude-all-mount-points`, `vss.exclude-volumes`, `vss.provider`; on Windows change detection compares path, size and mtime; repository compression "auto" (repo format v2); `--stdin-from-command` for dumps (non-zero exit cancels the backup, no snapshot); exit codes 0 = complete snapshot, 1 = fatal no snapshot, 3 = incomplete snapshot (some files unreadable) — [restic docs, backup](https://restic.readthedocs.io/en/stable/040_backup.html)
- Restic warns against piping into `--stdin` because a failing command can produce a silently empty backup — [restic docs](https://restic.readthedocs.io/en/stable/040_backup.html)
- Restic has no Object Lock support of its own; on a locked B2 bucket files can be hidden but not deleted until lock expiry; to guarantee restorability for a period, all relevant pack files must carry a long enough lock (forum) — [restic forum](https://forum.restic.net/t/backblaze-object-lock-ransomware-protection/6651); [restic forum](https://forum.restic.net/t/anyone-using-restic-with-b2-backblaze-and-object-locks/4277)
- Restic append-only: rest-server with `--append-only` lets clients add snapshots but blocks deletion/overwrite; append-only is enforced only by rest-server, not by other backends; running `forget` automatically from a possibly compromised client is unsafe because forged snapshots can make forget remove legitimate ones — [datazone.de guide](https://datazone.de/en/aktuelles/restic-rest-server-zentralisiertes-backup/); [restic forum](https://forum.restic.net/t/is-a-safe-forget-command-possible-when-the-append-only-client-was-compromised/4543)
- Duplicacy: CLI free for personal use; restore and maintenance operations (check, copy, prune) can be run by anyone without a licence; the Web GUI is paid; commercial CLI licence per computer (older terms cite USD 50/year) **[licence file text partly pre-2024]** — [Duplicacy buy page](https://www.duplicacy.com/buy.html); [licence copy on GitHub](https://github.com/dluxhu/duplicacy/blob/master/LICENSE.md); [Duplicacy forum](https://forum.duplicacy.com/t/little-confused-licensing/8453)
- Hetzner Storage Box lists BorgBackup, Restic and Rclone as supported protocols (alongside SFTP/SCP/SMB/WebDAV/rsync-over-SSH) — [Hetzner Storage Box](https://www.hetzner.com/storage/storage-box/)

### Inferences
- Best fit for a .NET 10 host on Windows 11 Home: drive **restic** or **kopia** as a pinned, hash-verified subprocess (both emit JSON: `restic --json`, `kopia --json`), rather than reimplementing. Reimplementing CDC + encrypted pack format is large and security-critical; only the orchestration (scheduling, SQLite snapshotting, health reporting, restore drills) belongs in the product.
- Kopia advantages for this case: Object Lock integration, ECC, compression of text-heavy conversation archive, Windows-native. Restic advantages: simplest, very widely audited, VSS built in, append-only server mode for the second-PC target.
- Borg is a poor primary choice here (see Gaps on Windows); rclone is a transport/sync tool, not a versioned backup tool — useful only to copy an already-encrypted repo to a second target.
- VSS requires admin; the assistant should not run elevated permanently. Better: snapshot SQLite files at the application level (section 3) into a staging dir, then back up the staging dir without VSS.

### Gaps (believed from training knowledge, NOT verified in this session — verify before citing)
- Licences: restic BSD-2-Clause, kopia Apache-2.0, borg BSD-3-Clause, rclone MIT, Litestream Apache-2.0 — check each repo's LICENSE file.
- Borg / Borg 2 native Windows support: believed unofficial/experimental (WSL or Cygwin only); Borg 2 status in 2026 not checked.
- Whether `restic --use-fs-snapshot` strictly requires elevation (the docs page fetched did not say; elevation is stated only for full security descriptors).
- Kopia Windows VSS ("snapshot actions" / OS snapshot policy) not confirmed on the page fetched.
- No measured dedup ratios for LoRA adapter retraining (are successive adapters chunk-similar?) — none found.

## 3. SQLite consistency: backup API, VACUUM INTO, Litestream, sqlite3_rsync, WAL, VSS

### Takeaway
Never copy a live WAL database file-by-file. Use an SQLite-level snapshot: the online backup API (incremental, low CPU, consistent) or `VACUUM INTO` (consistent, minimal size, purges deleted content), then hand the snapshot file to the backup tool. Litestream 0.5 (Oct 2025, new LTX format) gives continuous point-in-time replication to S3; sqlite3_rsync (relaxed limits since 3.50.0, 2025-05-29) gives cheap consistent copies over SSH but its author does not support Windows remotes.

### Cited Findings
- Backup API: copying incrementally means the source is locked only during the brief reads; between steps no read lock is held and other connections can write; writes through the same connection are applied to the destination automatically; writes from another thread/process/connection make SQLite restart the backup on the next step; if restarted often enough it may never complete; on completion "the backup database contains a consistent and up-to-date snapshot of the original" — [SQLite backup API](https://www.sqlite.org/backup.html)
- `VACUUM INTO`: writes a new file with "the same logical content as the original database, fully vacuumed"; target must not exist or be empty; not a write operation so another connection's write lock does not block it; with `synchronous` NORMAL/FULL the output is synced to disk; interrupted runs can leave an incomplete/corrupt output; produces a minimal-size copy and purges deleted content (no forensic traces); the backup API uses fewer CPU cycles and can run incrementally; fails if the connection has an open transaction — [SQLite VACUUM](https://sqlite.org/lang_vacuum.html)
- `sqlite3_rsync ORIGIN REPLICA`: rsync-style hash protocol, about 20 KB transferred for a 500 MB database with few changes; both sides may stay in use; replica becomes a fully consistent point-in-time snapshot of origin at command start; version 3.50.0 (2025-05-29) removed the WAL-mode and same-page-size requirements and added group hashing; mixing ≥3.50.0 with ≤3.49.1 can hang unless `--protocol 1`; one database per run, at least one side local, remote via SSH; the author could not get SSHD running on Windows so no Windows-remote instructions — [sqlite3_rsync](https://sqlite.org/rsync.html)
- Litestream 0.5 released early October 2025 with the LTX format (from LiteFS) and compaction levels (e.g. level 2 combines level-1 files over 5-minute windows), so point-in-time restore needs about a dozen files on average; CGO-free builds; AWS SDK v2 — [Simon Willison, 2025-10-03](https://simonwillison.net/2025/Oct/3/litestream); [x-cmd summary](https://www.x-cmd.com/blog/251016)
- Litestream 0.5.1 fixed timestamp-based restores, re-added `-if-replica-exists`, fixed restored DBs not resuming from the right transaction ID; 0.5.2 improved replica recovery and local LTX retention — [Fly.io community, 0.5.1](https://community.fly.io/t/litestream-v0-5-1-released/26176); [x-cmd summary](https://www.x-cmd.com/blog/251016)
- Early 0.5.0 users reported significant problems (secondhand, unverified) — [ecosistemastartup](https://ecosistemastartup.com/?p=47637)
- Restic docs: Windows VSS backs up files locked by other processes — [restic docs](https://restic.readthedocs.io/en/stable/040_backup.html)

### Inferences
- Recommended pattern for the .NET host (Microsoft.Data.Sqlite exposes `SqliteConnection.BackupDatabase`, which wraps the backup API): at each backup cycle, for each DB, open a dedicated read connection, run backup API (or `VACUUM INTO` for small DBs) into `staging/<db>.sqlite`, run `PRAGMA integrity_check` (or `quick_check`) on the staged copy, record its hash and row counts in a manifest, then let restic/kopia snapshot the staging dir plus the non-SQLite files. This avoids VSS/elevation and gives a verified-at-source copy.
- Use `VACUUM INTO` for DBs where deleted content must not survive in backups (secrets/vault-adjacent tables); use backup API for big, busy DBs (cheaper, incremental). Note backup API from a different connection restarts under heavy writes: run it from the host's own write connection or in a quiet window.
- Litestream is best treated as optional phase 2 (RPO seconds) for the most valuable DB; it is a Go binary, Windows support status unverified, and 0.5 is young (Oct 2025) with early bug reports. Daily/hourly snapshots already give RPO of hours, which is likely enough for one person.
- sqlite3_rsync is attractive for the "second home PC" target only if that PC is Linux/macOS or WSL with SSHD; otherwise skip.

### Gaps
- Litestream official Windows support and whether the planned Litestream VFS (read replicas) shipped after Oct 2025 — not verified.
- Microsoft.Data.Sqlite `BackupDatabase` behaviour in .NET 10 not checked against docs in this session.
- WAL-specific notes for the backup API are not on sqlite.org/backup.html; check `sqlite3_backup_init` reference page.

## 4. Offsite targets for a private person, prices with dates

### Takeaway
As of 2026-11-01 (pages fetched that day): Hetzner Storage Box is cheapest per TB (EUR 3.20/TB/month excl. VAT, server-side snapshots, restic/borg/rclone native) but has no S3 Object Lock; Backblaze B2 is USD 6.95/TB/month since 2026-05-01 with free egress up to 3x storage; Wasabi USD 7.99/TB/month but a 1 TB monthly minimum and 90-day minimum duration; Cloudflare R2 USD 15/TB/month (10 GB free), zero egress, bucket locks since 2025-03-06. For a data dir of a few GB to tens of GB, minimums dominate: B2 or R2-free-tier-plus is cheapest with immutability; Wasabi's 1 TB minimum makes it poor value.

### Cited Findings
- Backblaze B2: from USD 6.95/TB/month, billed per byte-hour (USD 6.95/TB/30 days); egress free up to 3x average monthly storage, then USD 0.01/GB; no minimum storage duration and no minimum file size fees; committed 1-5 year contracts available — [Backblaze pricing, fetched 2026-11-01](https://www.backblaze.com/cloud-storage/pricing)
- B2 price history: USD 5 → 6/TB effective 2023-10-03 **[pre-2024]**; USD 6 → 6.95/TB effective 2026-05-01 for pay-as-you-go (announced March 2026); B2 Reserve/Overdrive unchanged — [Backblaze blog, pricing updates 2026](https://backblaze.com/blog/backblaze-pricing-and-product-updates/); [Backblaze 2023 announcement](https://backblaze.com/blog/2023-product-announcement)
- B2 Object Lock can be enabled on existing buckets (`b2 update bucket`) and cannot be disabled afterwards (user report) — [Kopia forum](https://kopia.discourse.group/t/backblaze-b2-vs-s3/2343)
- Wasabi pay-as-you-go: from USD 7.99/TB/month; 90-day minimum storage duration; monthly minimum tied to 1 TB active storage per account; no egress or API fees (no effective date shown on page) — [Wasabi pricing, fetched 2026-11-01](https://wasabi.com/pricing)
- Cloudflare R2: Standard USD 0.015/GB-month, Infrequent Access USD 0.01/GB-month (+ USD 0.01/GB retrieval); Class A USD 4.50/M, Class B USD 0.36/M (Standard); egress free; free tier 10 GB-month, 1 M Class A, 10 M Class B per month (Standard only) — [R2 pricing, fetched 2026-11-01](https://developers.cloudflare.com/r2/pricing/)
- R2 bucket locks (changelog 2025-03-06): prevent deletion/overwrite for a period or indefinitely, per bucket or prefix, apply to new and existing objects, up to 1,000 rules, strictest rule wins, override lifecycle rules, a bucket with lock rules cannot be emptied — [R2 bucket locks](https://developers.cloudflare.com/r2/buckets/bucket-locks/); [changelog](https://developers.cloudflare.com/changelog/2025-03-06-r2-bucket-locks)
- Hetzner Storage Box (EUR excl. VAT, fetched 2026-11-01): BX11 1 TB EUR 3.20/month, BX21 5 TB EUR 10.90, BX31 10 TB EUR 20.80, BX41 20 TB EUR 40.60; manual and scheduled snapshots (10/20/30/40 per plan); protocols FTP/FTPS/SFTP/SCP/SMB/BorgBackup/Restic/Rclone/rsync-over-SSH/HTTPS/WebDAV — [Hetzner Storage Box](https://www.hetzner.com/storage/storage-box/)

### Inferences
- Cost at assistant scale (inference): a deduped, compressed repo of, say, 20-50 GB costs about USD 0.14-0.35/month on B2, about USD 0.15-0.60/month on R2 (after the 10 GB free tier), but USD 7.99/month on Wasabi (1 TB minimum), and EUR 3.20/month flat on Hetzner BX11.
- Immutability ranking: B2/R2/Wasabi offer provider-enforced retention locks usable against a compromised laptop; Hetzner snapshots are taken server-side and are not deletable over the backup protocol (inference — verify whether snapshots can be deleted via SFTP/SSH sub-account or only via console/API), so a sub-account with only SFTP access plus automatic snapshots gives a weaker but practical form of immutability.
- Egress matters for restore drills: R2 and Wasabi have zero egress; B2 3x storage free is ample for monthly partial checks.
- External USB rotation: two disks, one at home and one elsewhere (e.g. in the truck cab or at a relative's), swapped weekly, give the offline copy at near-zero recurring cost; BitLocker To Go is not available on Windows 11 Home for creating encrypted volumes (inference from Windows edition matrix — verify), so rely on the backup tool's own encryption.
- A second home PC running rest-server `--append-only` (restic) or Kopia Repository Server is the cheapest LAN target and survives a laptop ransomware event only if the laptop holds no admin credential for it.

### Gaps
- Wasabi Object Lock/compliance-mode details not fetched (pricing page silent).
- Whether R2 bucket locks are exposed via the S3 Object Lock API (needed by kopia's object-lock feature) — not found; R2 locks are configured via dashboard/Wrangler/API rules, so kopia's per-object retention extension may not apply.
- AWS S3 / Glacier Deep Archive prices not collected.
- Hetzner prices incl. VAT and any 2025-2026 price changes not checked.

## 5. Restore testing, integrity checks, RTO/RPO, health reporting

### Takeaway
Untested backups are explicitly called out by CISA; the tools provide cheap structural checks plus sampled data checks (restic `check --read-data-subset`, kopia consistency checks/ECC). A credible design schedules a rotating sampled data check, a periodic full test restore into a throwaway dir with SQLite integrity checks and hash comparison against the manifest, and records measured restore time (RTO) and age of the newest good snapshot (RPO) as health metrics.

### Cited Findings
- CISA: test backups regularly, as part of a disaster-recovery exercise — [CISA](https://www.cisa.gov/stopransomware/ransomware-guide)
- 3-2-1-1-0: the "0" means zero errors on verified restore — [The Hacker News, 2026-10](https://thehackernews.com/expert-insights/2026/10/your-backup-isnt-ransomware-proof-just.html)
- restic: default `check` does not verify data files are unmodified; `--read-data` does but downloads everything; `--read-data-subset` takes `n/t` groups or a percentage/size of random packs; rotating `1/5`…`5/5` across runs covers the whole repo — [restic docs mirror](https://git.2li.ch/clitools/restic/src/branch/debug-chunker/doc/045_working_with_repos.rst); [restic check man page](https://git.0l.de/Mirrors/restic/raw/branch/master/doc/man/restic-check.1)
- Practice: weekly `restic check --read-data-subset=10%` — [datazone.de](https://datazone.de/en/aktuelles/restic-rest-server-zentralisiertes-backup/)
- restic exit code 3 = incomplete snapshot (some files unreadable) — must be treated as a health failure, not success — [restic docs](https://restic.readthedocs.io/en/stable/040_backup.html)
- Kopia: built-in consistency checks runnable as often as needed; ECC (Reed-Solomon) against bitrot — [Kopia features](https://kopia.io/docs/features/)
- SQLite `VACUUM INTO` output may be corrupt if interrupted — so the staged copy must be validated before it is trusted — [SQLite VACUUM](https://sqlite.org/lang_vacuum.html)

### Inferences
- Health model for the panel (inference): per target, report `last_success_at`, `newest_snapshot_age` (= current RPO), `last_check_at` + coverage %, `last_restore_drill_at` + measured duration (= RTO) + result, repository size and growth; status green/amber/red with thresholds (e.g. red if newest snapshot >48 h, no successful drill in 30 days, or any exit code ≠ 0).
- Restore drill (automated): pick latest snapshot → restore into temp dir → `PRAGMA integrity_check` on each DB → compare file hashes and DB row counts with the manifest written at backup time → verify the archive's append-only invariant (restored archive is a prefix-superset of the previous drill's) → open the vault with a test key path (never the owner's live secrets in logs) → delete temp dir → record result. Monthly full drill, weekly sampled.
- "Backup that was never restored does not exist" becomes an enforced rule: a snapshot is only counted as "verified" once a drill has restored it.

### Gaps
- No vendor-neutral published measurements of restore throughput for restic/kopia on Windows found in this session.
- No primary source collected for how commercial products (Backblaze Personal, Veeam Agent, Time Machine) display backup health.

## 6. What to back up vs re-download; keeping backups small

### Takeaway
Model weights are large, public and reproducible: store their identity (source URL/repo + revision + SHA-256) in the backup, not the bytes; back up everything that is unique (DBs, verbatim archive, vault, config, LoRA adapters). CDC dedup and compression keep incremental cost proportional to change.

### Cited Findings
- Content-defined chunking uploads only changed parts of large files; identical content stored once; renames not re-uploaded — [Kopia features](https://kopia.io/docs/features/)
- Compression available (kopia: pgzip, s2, zstd; restic repo v2: auto) — [Kopia features](https://kopia.io/docs/features/); [restic docs](https://restic.readthedocs.io/en/stable/040_backup.html)
- `VACUUM INTO` produces a minimal-size copy (free pages removed) — [SQLite VACUUM](https://sqlite.org/lang_vacuum.html)
- sqlite3_rsync transfers about 20 KB for a 500 MB database with few changes — [sqlite3_rsync](https://sqlite.org/rsync.html)

### Inferences
- Back up: SQLite snapshots, the verbatim archive (compresses well, dedups perfectly since append-only), vault files (already encrypted; double encryption is fine), config, LoRA adapters (unique training output — irreplaceable without retraining time and data), training manifests/datasets if not derivable from the archive.
- Do not back up: base model weights, caches, embeddings indexes that can be rebuilt from the archive (back up their build recipe/version), logs beyond a window, `bin/obj`. Instead store a `models.lock` (name, source, revision, size, SHA-256) so restore can re-download and verify; optionally keep one copy of weights on the USB disk only (not cloud) in case the upstream disappears.
- Encrypted vault files defeat dedup if re-encrypted with a fresh nonce on every save; prefer chunked/append-friendly vault formats or accept full re-upload (small files, low cost).
- LoRA adapters: keep every adapter version referenced by a live or rollback configuration; prune others via retention policy (prune only from a trusted owner context, not from the append-only client).

### Gaps
- No measured dedup ratio between successive LoRA adapter versions or between quantised weight files found.
- No source on typical size of a local model weights store for this assistant (depends on chosen models).
