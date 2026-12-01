# Digital preservation standards and on-disk layout for an append-only archive of AI-assistant transcripts

Scope: a local-first Windows 11 Home archive (.NET 10, SQLite) of verbatim JSONL session transcripts. It is never deleted, grows append-only, is organized by year/month/day, uses daily sealed folders, a per-line hash chain, a daily Merkle root that is signed and witnessed externally, and human-readable per-session views with an index. Researched 2026-10-31. Version numbers are noted inline.

## OCFL 1.1: object/version model, digests, storage hierarchies, immutability, append-only fit, tools

### Takeaway
OCFL 1.1 (updated 7 Nov 2024 as v1.1.1) is a sound model to borrow from: content-addressed sha512 inventories, immutable `vN` directories and forward deltas. It allows any deterministic id→path storage hierarchy, so a date hierarchy is legal through a custom or "direct clean path" layout. Adopting it literally is poor value here, for three reasons: no .NET library exists, each version rewrites a growing root `inventory.json`, and an append-only log is better served by a native hash-chain/Merkle design. Borrow the vocabulary and the sidecar-digest pattern, not the full spec.

### Cited Findings
- Spec version: OCFL 1.1, "7 October 2022, updated 7 November 2024". The revision history lists v1.1.0 "First v1.1" and v1.1.1 "Clarifications". — [OCFL 1.1 spec](https://ocfl.io/1.1/spec/)
- Object structure: the object root holds `0=ocfl_object_1.1`, `inventory.json` with an `inventory.json.sha512` sidecar, and version directories `v1`, `v2`, … Each version directory has its own inventory and a `content/` subdir. The object root "MUST NOT contain files or directories other than those specified". — [OCFL 1.1 spec](https://ocfl.io/1.1/spec/)
- Digests: "OCFL Objects MUST use either `sha512` or `sha256`, and SHOULD use `sha512`." Fixity-only algorithms come from a controlled list (md5, sha1, sha256, sha512, blake2b-512), with md5/sha1 marked insecure and kept for legacy use. — [OCFL 1.1 spec](https://ocfl.io/1.1/spec/)
- Immutability: "Once created, the contents of a version directory are expected to be immutable". New versions are added as new directories. — [OCFL 1.1 spec](https://ocfl.io/1.1/spec/)
- Dedup and forward delta: each version's `state` maps digest → logical paths, and the manifest stores each content blob once. Only new content is stored in each new version. — [OCFL 1.1 spec](https://ocfl.io/1.1/spec/)
- `head` is the highest version. Version numbers must be continuous. The root inventory must equal the newest version's inventory. Non-padded `v1, v2` names are preferred. Padding is allowed only from `v0…` with a fixed width. — [OCFL 1.1 spec](https://ocfl.io/1.1/spec/)
- Storage root: `0=ocfl_1.1` declaration, optional `ocfl_layout.json` (`extension`, `description`) and optional `extensions/` dir. No single hierarchy is mandated: "There MUST be a deterministic mapping from an object identifier to a unique storage path". Object roots must be terminal, and intermediate directories cannot contain files. — [OCFL 1.1 spec](https://ocfl.io/1.1/spec/)
- Path rules: `/` separator. No `.`, `..` or empty elements. Paths are case-sensitive. Hard and symbolic links are prohibited. Filesystem metadata such as timestamps and permissions is not preserved. — [OCFL 1.1 spec](https://ocfl.io/1.1/spec/)
- Optional `fixity` block in the inventory: keyed by algorithm, covers any subset of content paths, need not carry forward. — [OCFL 1.1 spec](https://ocfl.io/1.1/spec/)
- Adopted extensions:
  - 0001/0009 Digest Algorithms (0009 obsoletes 0001)
  - 0002 Flat Direct Storage Layout
  - 0003 Hashed Truncated N-tuple Trees with Encapsulating Directory
  - 0004 Hashed Truncated N-tuple Trees
  - 0005 Mutable HEAD
  - 0006 Flat Omit Prefix
  - 0007 N Tuple Omit Prefix
  - 0008 Schema Registry
  - 0010 Differential N-Tuple Omit Prefix
  - 0011 Direct Clean Path Layout
  - 0012 Hashed N-tuple with Non-prefixed Object ID Encapsulating Directory

  None is date-based. — [OCFL extensions index](https://ocfl.github.io/extensions/); [OCFL/extensions repo](https://github.com/OCFL/extensions)
- 0004 parameters: `digestAlgorithm` (default sha256), `tupleSize` 3, `numberOfTuples` 3, `shortObjectRoot` false. For example, `object-01` → `3c0/ff4/240/3c0ff4240c…87d4`. The object ID cannot be read from the hierarchy and must be looked up in `inventory.json`. — [OCFL ext 0004](https://ocfl.github.io/extensions/0004-hashed-n-tuple-storage-layout.html)
- 0005 Mutable HEAD: a working version lives in `extensions/0005-mutable-head/head/` with revisions `content/r1/`, `r2/`… and revision marker files. A commit moves it to `vN`. It is not interoperable with clients that lack the extension, and the spec says changes should stay in the mutable HEAD "for as little time as possible". — [OCFL ext 0005](https://ocfl.github.io/extensions/0005-mutable-head.html)
- Tools:
  - ocfl-java implements OCFL 1.0 and 1.1, needs Java 11+, current core artifact 2.2.3 on Maven Central. — [ocfl-java](https://github.com/OCFL/ocfl-java); [Maven ocfl-java-core 2.2.3](https://repo1.maven.org/maven2/io/ocfl/ocfl-java-core/2.2.3/)
  - rocfl (Rust CLI, v1.4.0) reads OCFL on local disk or S3. The docs.rs description says "only supports read operations". — [rocfl 1.4.0 docs.rs](https://docs.rs/crate/rocfl/1.4.0)
  - Search found no .NET/C# OCFL library. — [search: nuget results unrelated](https://www.nuget.org/packages/ofl.core)

### Inferences
- **Date hierarchy compatibility.** A date hierarchy is spec-legal if the object id encodes the date and the mapping is deterministic. Examples: an id of `2026/10/31` with a direct-path layout, or a custom extension `ryzhuk-date-layout` documented in `extensions/`. Two constraints follow. Intermediate dirs (`2026\`, `2026\10\`) cannot hold files, so a year or month `INDEX.md` would violate the storage-root rule. And objects must be terminal, so a day object cannot contain child objects.
- **Append-only fit.**
  - *One object per day, one version per sealed day.* A version per day of a single "archive" object would make the root inventory grow without bound and be rewritten daily. That conflicts with "never overwrite".
  - *One object per day, sealed once (v1).* This fits better, but then OCFL adds only `inventory.json` + `.sha512` + `0=ocfl_object_1.1` over a plain BagIt-like manifest.
  - *Mutable HEAD for the open day.* 0005 is explicitly short-lived and non-interoperable.
- **Verdict.** Mostly overkill. Worth adopting:
  - sha512 (or sha256) content digests
  - a digest sidecar file next to each manifest (`*.sha512`)
  - "version dirs are immutable"
  - forward-delta thinking
  - declaring a layout in a root file (`ocfl_layout.json`-style `LAYOUT.json`)

  Not worth it: the full object/inventory schema without a .NET library, which would mean hand-writing and validating a spec implementation.

### Gaps
- The exact text of extension 0011 (Direct Clean Path) and of 0002 was not fetched. I did not verify whether 0011 permits `/` inside ids, and so whether it maps `2026/10/31` to nested dirs. Needs a check before any claim that a stock extension yields `YYYY/MM/DD`.
- The 1.0→1.1 change log was not retrieved.
- No .NET OCFL library was found. That is absence of evidence from one search, not proof.

## BagIt (RFC 8493): manifests, tag manifests, fixity, when to bag

### Takeaway
BagIt 1.0 (RFC 8493, Oct 2018) is the cheapest standard to adopt literally. It is plain text with a `data/` payload, `manifest-sha512.txt` and `tagmanifest-sha512.txt`, plus a `bag-info.txt`. That maps cleanly onto "seal a day folder". The best fit is one bag per sealed day, created at seal time and never modified afterwards. Pair it with `Bag-Group-Identifier` so a month or year forms a group.

### Cited Findings
- Required elements:
  - `bagit.txt`: exactly two lines, `BagIt-Version: 1.0` and `Tag-File-Character-Encoding`, UTF-8 without BOM.
  - `data/` payload.
  - At least one `manifest-<alg>.txt` listing every payload file exactly once as checksum + path.

  — [RFC 8493](https://www.rfc-editor.org/rfc/rfc8493.html)
- `tagmanifest-<alg>.txt` must list every payload manifest and should list the other tag files. It must not list other tag manifests. — [RFC 8493](https://www.rfc-editor.org/rfc/rfc8493.html)
- `bag-info.txt` reserved labels: `Bagging-Date` (YYYY-MM-DD), `Payload-Oxum` (OctetCount.StreamCount, a quick completeness check that is no substitute for checksums), `Bag-Size`, `Source-Organization`, `External-Identifier`, `Bag-Group-Identifier`, `Bag-Count` ("N of T", T may be "?"). — [RFC 8493](https://www.rfc-editor.org/rfc/rfc8493.html)
- Bag states: "complete" means all required elements and listed files are present and every payload file is in every manifest. "Valid" means complete and every checksum matches. — [RFC 8493](https://www.rfc-editor.org/rfc/rfc8493.html)
- Algorithms: tools must support SHA-256 and SHA-512 and should default to SHA-512. MD5 and SHA-1 are supported only for backward compatibility. Manifests with stronger algorithms can be added in place later. — [RFC 8493](https://www.rfc-editor.org/rfc/rfc8493.html)
- Encoding and paths: tag files end in `.txt`, lines may end in LF, CR or CRLF, and UTF-8 is strongly recommended. Paths use `/`. LF, CR and `%` in names are percent-encoded. Manifests cannot list directories. The RFC itself warns about Windows limits: reserved chars `< > : " | ? *`, reserved names `CON, PRN, AUX, NUL, COM1–9, LPT1–9`, and names differing only by case or Unicode normalization. — [RFC 8493](https://www.rfc-editor.org/rfc/rfc8493.html)
- The RFC does not define a general procedure to update a bag. — [RFC 8493](https://www.rfc-editor.org/rfc/rfc8493.html)

### Inferences
- **When to bag:** at the daily seal, after the last session that the day owns is closed plus a grace window. A bag never changes after creation, so late-arriving data for an old day goes into a new addendum bag (`2026-10-31.a1`), never into the sealed one.
- **Reconciling `data/` with the folder layout.** BagIt's mandatory `data/` subdir means the day folder is the bag and sessions live under `data/`. Alternatively, keep a "holey" layout where only manifests are BagIt-style. The first option is cleaner, because any BagIt validator (Library of Congress bagit-python, bagit-java) can then validate a day independently of the custom .NET code.
- **Merkle root.** `tagmanifest-sha512.txt` hashes the manifests, so its own sha512 is a natural single "day digest". That digest can be the leaf that goes into the monthly or global Merkle log.
- **Verdict:** worth adopting, with low cost and high interoperability.

### Gaps
- Current versions of bagit-python and bagit-java were not checked. A .NET BagIt library was not searched. The format is simple enough to write by hand.

## PREMIS 3: minimal useful subset of preservation metadata

### Takeaway
PREMIS Data Dictionary 3.0 is still the current version, and the Library of Congress lists nothing newer; an OWL ontology v3 also exists. For a single-user archive, adopt only the PREMIS event vocabulary and fields as an append-only `events.jsonl`, not PREMIS XML. The minimal fields are eventIdentifier, eventType, eventDateTime, eventOutcome, linkingAgent and linkingObject.

### Cited Findings
- PREMIS 3.0 is marked "current version". The standard consists of the Data Dictionary, an XML schema (premis.xsd 3.0) and supporting docs. A PREMIS OWL Ontology version 3 is also published. Preservation vocabularies, including a "Preservation Events Controlled Vocabulary" (original and Revision 1), are published at id.loc.gov. — [LoC PREMIS](https://www.loc.gov/standards/premis/)
- The id.loc.gov eventType vocabulary page returned HTTP 403, so individual terms could not be verified there. — [id.loc.gov eventType](https://id.loc.gov/vocabulary/preservation/eventType.html)
- NDSA Metadata row, Level 3: "Record preservation actions and when they occurred". This is the requirement a PREMIS-style event log satisfies. — [Fedora repository page reproducing NDSA matrix](https://fedorarepository.org/?p=232749)

### Inferences
- **Minimal entities to model:**
  - Object: a day bag or a session file
  - Event
  - Agent: the archiver software+version, the owner, and external witnesses or timestamp services

  Rights and IntellectualEntity are overkill for a private single-owner archive. A single line in the root README is enough: "private, owner X, never delete".
- **Event types to use**, with names taken from the commonly cited PREMIS event vocabulary (verify against id.loc.gov):
  - ingestion / capture
  - message digest calculation
  - fixity check
  - validation
  - replication (backup copy)
  - digital signature generation
  - digital signature validation
  - migration / format normalization (e.g. rendering the human views)
  - metadata modification (index rebuilt)

  Store them as one append-only `events.jsonl` per day, hashed into the bag's tag manifest, plus SQLite for querying.
- **Verdict:** adopt the vocabulary and the 6-field record, and skip the XML schema.

### Gaps
- The exact eventType term list with URIs is unverified because of the 403. The Rev.1 PDF of the Preservation Events vocabulary was not fetched.

## WARC/WACZ: relevance for conversation archives

### Takeaway
Low relevance. WARC and WACZ package captured web resources (HTTP payloads + CDXJ URL indexes). AI transcripts are not HTTP captures, and wrapping JSONL in WARC records adds complexity with no benefit. One idea is worth borrowing: WACZ's `pages.jsonl` + `datapackage.json` + `datapackage-digest.json` pattern of a JSONL index, a manifest and a digest of the manifest.

### Cited Findings
- WACZ 1.1.1 is a ZIP (ZIP64) with:
  - `archive/` (WARC files)
  - `indexes/` (CDXJ for URL lookup)
  - required `pages/pages.jsonl`, with `url` and `ts` (RFC 3339) plus optional `title`, `text`, `size`
  - required `datapackage.json` manifest
  - optional `datapackage-digest.json`

  Signing is covered by a separate spec. — [WACZ 1.1.1](https://specs.webrecorder.net/wacz/1.1.1/)

### Inferences
- Use WARC only if the archive later captures web pages the assistant browsed. Even then, store them as a side artifact, not as the transcript format.

### Gaps
- The ISO 28500:2017 (WARC 1.1) text was not consulted, and was not needed given the low relevance.

## ISO 8601 / RFC 3339 naming, time zones, day ownership, Windows path limits

### Takeaway
Use zero-padded `YYYY\MM\DD` folders, which sort lexically, and RFC 3339 timestamps with explicit offset in every record. A session belongs to the local (Europe/Rome) calendar date of its first record. Keep the whole path well under 260 characters, or enable long paths and use a long-path-aware .NET host.

### Cited Findings
- MAX_PATH is 260 characters including drive, colon, backslash and terminating NUL. Extended-length paths up to about 32,767 characters require the `\\?\` prefix. Each component is commonly limited to 255 characters (`lpMaximumComponentLength`). Relative paths are always limited to MAX_PATH. A directory path cannot exceed MAX_PATH − 12, so an 8.3 name can still be appended. — [Microsoft Learn: Maximum Path Length Limitation](https://learn.microsoft.com/en-us/windows/win32/fileio/maximum-file-path-limitation)
- Since Windows 10 1607 the limit can be lifted per app, but only if both conditions hold: the registry value `HKLM\SYSTEM\CurrentControlSet\Control\FileSystem\LongPathsEnabled=1` (DWORD, cached per process, may need a reboot) and `<ws2:longPathAware>true</ws2:longPathAware>` in the app manifest. "The shell and the file system have different requirements". Explorer may not handle paths the API can create. — [Microsoft Learn](https://learn.microsoft.com/en-us/windows/win32/fileio/maximum-file-path-limitation)
- Windows file APIs treat names as opaque WCHAR sequences and do no Unicode normalization. Normalization is the app's job. — [Microsoft Learn](https://learn.microsoft.com/en-us/windows/win32/fileio/maximum-file-path-limitation)
- BagIt warns about Windows reserved characters and names and about case/normalization collisions. — [RFC 8493](https://www.rfc-editor.org/rfc/rfc8493.html)
- WACZ uses RFC 3339 for page timestamps. — [WACZ 1.1.1](https://specs.webrecorder.net/wacz/1.1.1/)

### Inferences
- **Folder names.** Use `YYYY`, `MM`, `DD` with zero padding (ISO 8601 calendar date components). Never use `:` in names, which Windows forbids. In file names use the ISO 8601 basic format, e.g. `20261031T143005+0100`, or `143005Z` with UTC.
- **Day ownership.** The local Europe/Rome date of the session's first record owns the session. A session crossing midnight stays in its start day. A `continues_into` / `continued_from` pointer goes in the next day's `INDEX.json`, so date browsing still finds it.
  - Sealing day D: wait until all sessions started on D are closed, or seal at a fixed cut-off (e.g. 04:00 local D+1). A still-open cross-midnight session has its lines sealed up to the cut-off in D's bag, and later lines go into an addendum bag.
  - The rule must be fixed once and written into `LAYOUT.json`, because changing it later breaks determinism.
- **DST.** Europe/Rome uses +01:00 in winter and +02:00 in summer. On the October fall-back night, local wall-clock times between 02:00 and 03:00 occur twice, which is why every record must carry the offset (RFC 3339 `2026-10-25T02:30:00+02:00` vs `+01:00`). The canonical sort key should be UTC, with the local time kept for display. .NET's `TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome")` (IANA ids work on .NET 6+ via ICU) or the Windows id "W. Europe Standard Time" give the conversion. These are general .NET knowledge, not verified in this research.
- **Path budget.** `C:\Users\<user>\RyzhukArchivio\2026\10\31\data\sessions\<36-char-uuid>\transcript.jsonl` is about 110 characters, which is safe. Avoid putting session titles in folder names. Put the title in the `.md` view file name, truncated to about 60 characters and sanitized.

### Gaps
- The RFC 3339 / ISO 8601-1:2019 texts were not fetched. The DST transition rules (last Sunday of March/October, EU) are stated from general knowledge and were not sourced here.

## Hierarchical indexes and Merkle aggregation (CT RFC 9162, tlog-tiles, checkpoints, Rekor v2, OpenTimestamps)

### Takeaway
Model the archive as one global append-only RFC 6962/9162 Merkle log. Each leaf is a sealed day's digest, or optionally each JSONL line. The log publishes a C2SP signed-note checkpoint (origin, size, root) per day and gets it cosigned or witnessed externally. Year and month folders hold derived, regenerable index files, while proofs come from the log, not from per-month Merkle roots. Anchor each daily checkpoint with OpenTimestamps (free, Bitcoin-anchored, confirmation in hours). The tlog-tiles static layout is a neat on-disk format but optional at this scale.

### Cited Findings
- RFC 9162 (CT v2.0, Dec 2021, Experimental, obsoletes RFC 6962):
  - leaf `HASH(0x00 || d)`
  - node `HASH(0x01 || MTH(D[0:k]) || MTH(D[k:n]))`, where k is the largest power of 2 below n
  - "this domain separation is required to give second preimage resistance"
  - inclusion proofs recompute the root from a leaf, and consistency proofs show that an older tree is a prefix of a newer one
  - the Signed Tree Head carries timestamp, tree_size and root_hash

  — [RFC 9162](https://www.rfc-editor.org/rfc/rfc9162.html)
- RFC 9162 caveat: a log can present inconsistent views to different clients, so logs remain trusted parties unless views are gossiped or witnessed. — [RFC 9162](https://www.rfc-editor.org/rfc/rfc9162.html)
- C2SP tlog-tiles:
  - static GET-able resources, RFC 6962 hashing with SHA-256
  - full tiles of 256 hashes (8,192 B) at `tile/<L>/<N>`, with N split into 3-digit groups prefixed `x` (1234067 → `x001/x234/067`)
  - partial tiles `.p/<W>`
  - entry bundles at `tile/entries/<N>` (uint16 length-prefixed)
  - `checkpoint` is mutable and briefly cached, while tiles and bundles are immutable and long-cached
  - pruning below a minimum index is allowed only with a retention policy

  — [C2SP tlog-tiles](https://github.com/C2SP/C2SP/blob/main/tlog-tiles.md)
- C2SP tlog-checkpoint:
  - the body is `origin` / tree size (decimal) / root hash (base64), optional extension lines (not recommended), then a blank line and signature lines
  - the log signs with Ed25519
  - cosignatures (tlog-cosignature) are type 0x04 Ed25519 with an 8-byte timestamp, or 0x06 ML-DSA-44 (preferred)
  - "a log or cosigner must never sign a checkpoint that is inconsistent with one it previously signed"

  — [C2SP tlog-checkpoint](https://github.com/C2SP/C2SP/blob/main/tlog-checkpoint.md)
- Sigstore Rekor v2 reached GA on 10 Oct 2025:
  - tile-based backend on Trillian-Tessera instead of Trillian
  - yearly shards (`logYEAR-rev.rekor.sigstore.dev`)
  - single endpoint `/api/v2/log/entries`
  - support in Cosign v2.6.0 and the Go/Python/Java clients

  The GA post says built-in witnessing "will be implemented soon". — [Sigstore blog: Rekor v2 GA](https://blog.sigstore.dev/rekor-v2-ga/); [Rekor v2 alpha](https://blog.sigstore.dev/rekor-v2-alpha/)
- OpenTimestamps:
  - free public calendars (Alice, Bob, Finney, Catallaxy), no registration
  - only the hash leaves the machine
  - `ots stamp file` produces `file.ots`
  - the proof is "pending" until `ots upgrade` adds the Bitcoin block path, and confirmation "takes a few hours"
  - verification needs a local Bitcoin Core node (pruned is fine)
  - stamping many files in one command shares commitment operations, which can link them to one stamper

  — [opentimestamps.org](https://opentimestamps.org/); [opentimestamps-client](https://github.com/opentimestamps/opentimestamps-client)

### Inferences
- **Hierarchical indexes.** Year `INDEX.json` lists months with session counts, bytes and day-seal status. Month `INDEX.json` lists days with counts, sealed flag, bag digest, log index and checkpoint size. Day `INDEX.json` lists sessions with title, start/end, key points path and line count. All of these are derived, regenerable from the bags plus SQLite, and never sealed into bags.
  - Because they change as days are added, they must live outside sealed content.
  - If they also need integrity, include the month index in the next day's seal, or simply rely on the log.
- **Merkle per month or year vs one global log.** One global log with consistency proofs dominates per-month or per-year Merkle roots. A per-month root adds nothing a checkpoint at month end does not already give: record the "tree size at end of month" in the month index. RFC 6962 trees are append-friendly, while separate per-month trees each need their own anchoring.
- **Leaf granularity.**
  - The per-line hash chain (`prev_hash` in each JSONL line) gives tamper evidence inside a file. Its weakness is O(n) verification.
  - Leaves = day digests (`sha512(tagmanifest-sha512.txt)` truncated or rehashed to SHA-256 for RFC 6962) gives about 365 leaves/year. That is trivial and allows inclusion proofs of "this day existed in checkpoint N".
  - Leaves = individual lines allows per-line inclusion proofs (about 10^5–10^6 leaves/year). Then tlog-tiles' 256-hash tiles become a reasonable on-disk store (`Archivio\_log\tile\0\x000\…`).
- **Witnessing for a single user**, cheapest first:
  - OpenTimestamps on each daily checkpoint file (free; proves existence before a Bitcoin block)
  - posting the checkpoint text to an external append-only place the owner does not control (e.g. a git push to a remote, an email to self, or a public witness network implementing tlog-witness)
  - optionally a Sigstore Rekor v2 entry (public, permanent, but it exposes a hash publicly, which is fine since it is only a hash)
- **Signature keys.** An Ed25519 key in Windows DPAPI-protected storage signs the checkpoint. Keep the public key (vkey) in the root `README` and a copy offline.
- **Verdict.**
  - Adopt: RFC 6962 hashing (with 0x00/0x01 domain separation, which matters) and the C2SP checkpoint text format. They are tiny, well specified and tool-interoperable (e.g. Go `golang.org/x/mod/sumdb/note`).
  - Adopt: OpenTimestamps for anchoring.
  - Optional: tlog-tiles on disk.
  - Overkill: running Trillian or Tessera, or a Rekor instance.

### Gaps
- I found no source describing "serious archives" keeping year and month index files. That convention is inferred from date-partitioned design and is not a cited standard.
- The C2SP tlog-witness spec and the public witness networks currently accepting arbitrary logs were not researched.
- A .NET implementation of signed notes / RFC 6962 proofs was not searched. Both are small enough to implement in C#.
- I did not confirm whether Rekor v2 witnessing has shipped as of 2026-10.

## Fixity audit schedules (NDSA Levels 2.0/2.1) and 3-2-1 backup

### Takeaway
NDSA Levels give no fixed interval. They ask for copies, verification on move and copy, verification "at fixed intervals" with documented outcomes, and event-triggered verification with repair. For this archive that means the following levels:
- Level 2: three copies, one geographically separate. Verify on every copy. Keep integrity info backed up apart from the content.
- Level 3: one copy on different media in a different disaster zone. Run a scheduled full fixity sweep, e.g. monthly, plus a rolling daily sample. Log results as PREMIS fixity-check events.

### Cited Findings
- NDSA Levels: v2.0 was released in 2019, revising the 2013 original. The site currently shows v2.1 (March 2026, environmental sustainability focus), with the matrix as an image only. v2.0 artifacts are on OSF (doi:10.17605/OSF.IO/QGZ98). — [NDSA Levels page](https://ndsa.org/publications/levels-of-digital-preservation/)
- The v2.0 column headings are Level 1 "Know your content", Level 2 "Protect", Level 3 "Monitor" and Level 4 "Sustain" (renamed from "Repair"). The Content row was renamed from "File Formats". — [DPC blog, Jenny Mitcham 2019](https://www.dpconline.org/blog/introducing-the-new-ndsa-levels-of-preservation)
- Matrix text, as condensed on the Fedora page and labelled v2.1:
  - **Storage**
    - L1: "Two complete copies in separate locations; Document all storage media; Content in dedicated preservation storage"
    - L2: "Three copies, at least one geographically separate; Document storage with resource & dependency information"
    - L3: "One copy in a geographically distinct disaster zone; One copy on a different media type; Track storage and media obsolescence"
    - L4: "Three+ copies across geographically distinct disaster zones; Diversify storage…; Execute plans for … obsolescence"
  - **Integrity**
    - L1: "Verify integrity information if provided; Generate integrity information if not provided; Virus check all content"
    - L2: "Verify integrity when moving or copying content; … write-blockers …; Back up integrity information separately from content"
    - L3: "Verify integrity at fixed intervals; Document verification processes and outcomes; Audit integrity information on demand"
    - L4: "Verify in response to specific events or activities; Replace or repair corrupted content as necessary"
  - **Control**
    - L3: "Maintain logs identifying agents that performed actions on content"
    - L4: "Periodic review of actions and access logs"
  - **Metadata**
    - L1: "Create inventory of content with storage locations; Back up inventory…"
    - L3: "Record preservation actions and when they occurred"

  — [Fedora repository page](https://fedorarepository.org/?p=232749)
- The original wording on the Level 3 Integrity row was "Verify integrity information of content at fixed intervals". The NDSA 2012 storage survey found that 43% (24/56) of organizations ran fixity checks on a recurring fixed schedule. — [search results citing NDSA docs](https://www.digitalpreservation.gov/ndsa/working_groups/documents/NDSA-Fixity-Guidance-Report-final100214.pdf); [LoC Signal blog 2012](https://blogs.loc.gov/thesignal/2012/03/file-fixity-and-digital-preservation-storage-more-results-from-the-ndsa-storage-survey/)
- The NDSA Fixity Guidance Report defines fixity as "the property of a digital file or object being fixed or unchanged… synonymous with bit-level integrity". — [NDSA Fixity Guidance Report 2014](https://www.digitalpreservation.gov/ndsa/working_groups/documents/NDSA-Fixity-Guidance-Report-final100214.pdf)

### Inferences
- **Concrete schedule.** This is a recommendation: NDSA gives no number.
  - At seal: compute the BagIt manifests, sign the checkpoint, OTS-stamp it, and log the events.
  - On every copy or replication: validate the bag at the destination (NDSA L2).
  - Daily: sample-verify about 1/30 of the days on each copy, so every day gets checked about monthly.
  - Monthly: full bag validation on the primary copy, plus a log consistency check (new checkpoint ⊇ old checkpoint) and an OTS upgrade/verify of pending proofs.
  - Yearly: full validation of every copy, a restore drill and a review of the event log (NDSA Control L4).
  - On error: repair from another copy and log the repair as a PREMIS event (NDSA L4).
- **3-2-1 mapped to NDSA L2/L3.**
  - Copy 1: the primary NTFS volume, `Archivio\`.
  - Copy 2: an external USB disk (different media type).
  - Copy 3: offsite or cloud object storage with versioning or object lock.
  - The integrity information (the log + checkpoints + OTS proofs) is also stored separately (NDSA Integrity L2).
- On Windows Home, a scheduled task can run the sweep. It is compute-only: sha512 over a few GB/year of JSONL takes seconds.
- The 3-2-1 rule itself was not sourced from a primary document. It is general practice, and NDSA L2 ("three copies, at least one geographically separate") is the closest cited equivalent.

### Gaps
- The verbatim v2.0 matrix (OSF PDF) could not be text-extracted. The cited wording is the Fedora page's condensed rendering labelled v2.1. The v2.0 and v2.1 cell texts may differ slightly, since v2.1 adds a sustainability focus.
- No primary source was retrieved for the "3-2-1" rule (commonly attributed to Peter Krogh) or for a recommended fixity interval. NDSA's Fixity Guidance leaves the interval to institutional risk.

---

### Recommended concrete layout (synthesis of the above; a design recommendation, not a sourced standard)

```
C:\Users\<user>\RyzhukArchivio\               (short root; keep total paths < 200 chars)
  README.md            purpose, never-delete policy, owner, public vkey, layout rules (day ownership = local start date Europe/Rome; cut-off 04:00)
  LAYOUT.json          {"layout":"ryzhuk-date-bag-v1","tz":"Europe/Rome","hash":"sha512","leaf":"sha256(tagmanifest)","day_owner":"session_start_local"}
  _log\                global RFC 6962 log (optional: tlog-tiles under _log\tile\...)
    checkpoints\2026\10\2026-10-31.checkpoint      C2SP signed note (immutable once written)
    checkpoints\2026\10\2026-10-31.checkpoint.ots  OpenTimestamps proof (upgraded in place = only allowed mutation; or keep .ots.pending + .ots)
    leaves.jsonl       append-only: {index, day, leaf_hash}
    witness\           external cosignatures / receipts
  _events\2026\10\2026-10-31.events.jsonl          PREMIS-style events for actions AFTER seal (fixity checks, replication)
  2026\
    INDEX.json / INDEX.md      derived: months → sessions, bytes, sealed days, checkpoint size at month end
    10\
      INDEX.json / INDEX.md    derived: days → session count, sealed, bag digest, log index
      31\                      = one BagIt bag, immutable after seal (set read-only ACL)
        bagit.txt
        bag-info.txt           Bagging-Date, Payload-Oxum, External-Identifier: ryzhuk:2026-10-31, Bag-Group-Identifier: ryzhuk:2026-10
        manifest-sha512.txt
        tagmanifest-sha512.txt (covers bag-info, manifest, INDEX.json, events.jsonl)
        INDEX.json             day index (sessions, start/end RFC 3339 with offset, continued_from/into)
        events.jsonl           PREMIS ingestion/digest/signature events up to seal
        data\
          sessions\<session-uuid>\transcript.jsonl   verbatim, each line {..., "seq", "prev_hash", "hash"}
          sessions\<session-uuid>\meta.json          source tool, model, cwd, start/end
          views\<HHMM>-<slug≤60>.md                  human-readable view: key points + link to transcript
      31.open\                 (optional) staging for the current day before sealing; renamed/bagged at seal
```

- **Open day.** The open day lives in `DD.open\`, or in SQLite plus append-only JSONL, until seal. At seal: write the manifests, compute the day leaf, append it to `_log`, sign the checkpoint, OTS-stamp it, set the folder read-only and log the events.
- **Year and month indexes.** `INDEX.*` at year and month level are derived and regenerable, which keeps them outside sealed bags. That is consistent with the "never overwrite source" rule, because they are views, not sources.
- **Not adopted** (overkill for one user):
  - the full OCFL object model
  - PREMIS XML and Rights entities
  - WARC/WACZ
  - running Trillian, Tessera or Rekor
  - per-month separate Merkle trees
