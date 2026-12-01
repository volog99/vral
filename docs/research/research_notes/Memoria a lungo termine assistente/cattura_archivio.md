# Lossless capture and archive of AI assistant conversations (Claude Code + app chat), local Windows 11

Note on sources: "Local measurement" means a measurement I ran on this PC on 2026-10-31 against
`%USERPROFILE%\.claude\projects\` (Claude Code v2.1.308 transcripts). These are facts about this machine,
not documented behavior, and have no URL. Everything else has a web source.

## 1. Claude Code transcript format, subagents, compaction, hooks

### Takeaway
Each session is one plaintext JSONL file at `~/.claude/projects/<project>/<session>.jsonl`. Subagent transcripts sit in
`<session>/subagents/agent-<id>.jsonl` in the same format, and large tool outputs go to `<session>/tool-results/`. Hooks
pass `transcript_path` to every event, and `SubagentStop` also passes `agent_transcript_path`. Compaction does not delete
earlier lines: it appends a `compact_boundary` system entry and an `isCompactSummary` user entry. So the file stays
append-only in normal operation, but Claude Code can set a transcript aside and rewrite it (`.orphaned-*` /
`.superseded-*`). The format is undocumented and changes between versions.

### Cited Findings
- The transcript path is `projects/<project>/<session>.jsonl`. It holds "Conversation transcript: messages, tool calls, and tool results, plus the system prompt, tool definitions, and parameters of the requests Claude Code sent the model" — [Claude directory docs](https://code.claude.com/docs/en/claude-directory)
- Subagent transcripts live at `projects/<project>/<session>/subagents/` "in the same format as the session transcript, removed with the parent session transcript when it ages out". `<session>/tool-results/` holds "Large tool outputs spilled to separate files, and full-size copies of images that MCP tools return". `<session>/mcp-tasks/` also exists — [Claude directory docs](https://code.claude.com/docs/en/claude-directory)
- Claude Code may set transcripts aside: `<session>.orphaned-<timestamp>-<suffix>.jsonl` and `<session>.jsonl.superseded-<timestamp>` are "A previous transcript for the session that Claude Code set aside instead of overwriting or deleting it". These files are also swept by the age cleanup — [Claude directory docs](https://code.claude.com/docs/en/claude-directory)
- The project folder name is the working directory path "with every character other than letters and digits replaced by `-`" (documented for the scratchpad; observed identically for `projects/`, e.g. `C--Users-volob-Desktop-Ryzhuk-Assistant`) — [Claude directory docs](https://code.claude.com/docs/en/claude-directory); Local measurement
- Files are plaintext: "Transcripts and history are not encrypted at rest. OS file permissions are the only protection. If a tool reads a `.env` file or a command prints a credential, that value is written to `projects/<project>/<session>.jsonl`" — [Claude directory docs](https://code.claude.com/docs/en/claude-directory)
- Not swept by cleanup: `history.jsonl` (typed prompts with timestamp and project), `stats-cache.json`, and auto memory `projects/<project>/memory/` (protected since v2.1.228). `file-history/<session>/` (pre-edit snapshots, 100 most recent checkpoints) and `plans/` are swept — [Claude directory docs](https://code.claude.com/docs/en/claude-directory)
- Local measurement (largest session, 104 MB, 30,920 lines, v2.1.308). Top-level `type` counts: assistant 5868, user 3094, attachment 2764, api-request 2562, api-request-blob 1473, system 773, file-history-snapshot 177, file-history-delta 188, plus many metadata types (`ai-title`, `agent-name`, `mode`, `permission-mode`, `last-prompt`, `queue-operation`, `worktree-state`, `relocated`, `pr-link`, `atis-latch`, `api-request-shape`). Content block types: tool_use 3491, tool_result 3368, text 2480, thinking 2302, tool_addition 68. Keys include `uuid`, `parentUuid`, `logicalParentUuid`, `isSidechain`, `sessionId`, `timestamp` (UTC ISO with `Z`), `version`, `cwd`, `gitBranch`, `requestId`, `toolUseResult`, `sourceToolUseID`. `api-request` entries carry the request `params` (model, betas, cacheControl) and `api-request-blob` entries are content-addressed by SHA-256 `hash`, which matches the documented note that the transcript holds the system prompt and request parameters.
- Local measurement, compaction. A compaction appends `type:"system", subtype:"compact_boundary"` with `parentUuid:null`, `logicalParentUuid:<last pre-compact uuid>` and `compactMetadata` (`trigger:"auto"`, `preTokens:167000`, `postTokens:18657`, `cumulativeDroppedTokens`, `durationMs`). It also appends a `type:"user"` entry with `isCompactSummary:true` and `isVisibleInTranscriptOnly:true` whose content starts "This session is being continued from a previous conversation…". The 104 MB session holds 66 compact summaries and keeps all pre-compaction lines.
- Local measurement, row splitting. There are 5868 assistant rows but only 2474 distinct `message.id`, so one API message is split across several rows, one per content block. `uuid` was unique (12,499 uuids, 0 duplicates in the file). An independent parser makes the same point: Claude Code 2.1+ writes "one JSONL row per content block … all sharing the same message.id. Deduplicating by ID alone drops content" — [search summary citing lore-cli / cc-session parsers](https://docs.rs/crate/lore-cli/latest/source/src/capture/watchers/claude_code.rs) (summary from search results; I did not read the source directly)
- Hook events (current docs) include `SessionStart`, `UserPromptSubmit`, `PreToolUse`, `PostToolUse`, `SubagentStart`, `SubagentStop`, `Stop`, `StopFailure`, `PreCompact`, `PostCompact`, `SessionEnd`, `FileChanged` and more. Common input fields: `session_id`, `prompt_id`, `transcript_path`, `cwd`, `scratchpad_dir`, `permission_mode`, `effort`, `hook_event_name`, plus `agent_id`/`agent_type` inside subagents — [Hooks reference](https://code.claude.com/docs/en/hooks)
- `transcript_path` is "written asynchronously and may lag the in-memory conversation", so at hook time it may not yet contain the current turn's latest messages. Stop hooks should use `last_assistant_message` — [Hooks reference](https://code.claude.com/docs/en/hooks)
- Payloads by event:
  - `SessionStart`: `source` ∈ startup/resume/clear/compact/fork, plus an optional `model`.
  - `UserPromptSubmit`: `prompt`.
  - `SubagentStop`: `agent_id`, `agent_type`, `agent_transcript_path` (e.g. `…/abc123/subagents/agent-def456.jsonl`), `last_assistant_message`, `stop_hook_active`.
  - `Stop`: `stop_hook_active`, `last_assistant_message`, `background_tasks`, `session_crons`.
  - `PreCompact`: `trigger` (manual/auto) and `custom_instructions`. It can block compaction with exit code 2.
  - `PostCompact`: `trigger` and `compact_summary`.
  - `SessionEnd`: `reason` ∈ clear/resume/logout/prompt_input_exit/other, with no decision control.
  - Source: [Hooks reference](https://code.claude.com/docs/en/hooks)
- Hook timeouts: the default is 600 s for command hooks and 30 s on `UserPromptSubmit`. SessionEnd hooks share a 1.5 s budget, which a per-hook `timeout` can raise to 60 s. `"async": true` runs a hook in the background and no timeout is enforced — [Hooks reference](https://code.claude.com/docs/en/hooks)

### Inferences
- Capture should not depend on hooks alone. SessionEnd has a 1.5 s budget, transcript_path lags, and the docs do not say SessionEnd runs on crash or kill. Hooks are good *triggers*: SessionStart registers a file, Stop/SubagentStop/PreCompact force a sync, and SessionEnd does a final sync. The ground truth should be a file watcher or periodic scanner over `~/.claude/projects/**` that also covers `subagents/`, `tool-results/`, `*.orphaned-*` and `*.superseded-*`.
- Compaction is not a data-loss event for the file (old lines are kept). The real loss risks are (a) the age sweep, (b) set-aside/rewrite to `.superseded`/`.orphaned`, (c) `claude purge`, and (d) format changes.
- Dedup key: `uuid` per line, with entries that lack a uuid (metadata types) keyed by a SHA-256 of the raw line. Never dedup on `message.id`. When forking or resuming creates a new session file, the same uuids may recur across files, so dedup across files must be by uuid and the per-session raw copy must stay byte-exact.
- Because the format is undocumented and churns (dozens of metadata types seen), the archive must store raw bytes first and parse only for indexing. Unknown types must pass through.

### Gaps
- Whether SessionEnd fires on crash, SIGKILL or terminal close is not stated in the parts of the hooks page I read.
- Whether a `.superseded-*` rewrite changes earlier bytes of the live file (it breaks offset tailing) or only moves the old file aside. The docs say only "set aside instead of overwriting".
- There is no official schema for transcript entry types. All type and key lists above are observed, not documented.

## 2. Retention: cleanupPeriodDays and how to stop deletion

### Takeaway
Claude Code deletes transcripts (and subagent transcripts, tool-results, file-history, plans, …) older than
`cleanupPeriodDays`. The default is 30, the minimum is 1, and `0` is a validation error. No setting disables the sweep
outright. The usual workaround is a very large value (e.g. 3650 or 36500). Many users have reported silent bulk loss.

### Cited Findings
- "Claude Code deletes the files in the paths below once they're older than `cleanupPeriodDays` … The default is 30 days and the minimum is 1; setting `0` fails with a validation error." — [Claude directory docs](https://code.claude.com/docs/en/claude-directory)
- The sweep is skipped in `claude -p --bare`. It also pauses when "Claude Code can't safely determine the retention period", e.g. when a settings file can't be parsed, and Claude Code then warns in `/status`. Managed settings that set `cleanupPeriodDays` override everything — [Claude directory docs](https://code.claude.com/docs/en/claude-directory)
- Desktop/Cowork transcripts are kept at any age since v2.1.248 unless `desktopSessionCleanupPeriodDays` is set — [Claude directory docs](https://code.claude.com/docs/en/claude-directory)
- Ways to *not write* transcripts: env `CLAUDE_CODE_SKIP_PROMPT_HISTORY`, `--no-session-persistence` with `-p`, and `persistSession:false` in the TS SDK. These are the opposite of what we want, and the capture layer must detect them — [Claude directory docs](https://code.claude.com/docs/en/claude-directory)
- `CLAUDE_CONFIG_DIR` relocates `~/.claude`, including session history — [Settings docs](https://code.claude.com/docs/en/settings)
- An independent analysis (revised 2026-09-30 against v2.1.280) says the sweep runs "as a background sweep after a session starts, with no message". On the author's machine "the deletion keys off file last-modified time" (an observation, not documented). The author recommends `"cleanupPeriodDays": 3650`: "The setting protects the future. Nothing protects the past you didn't keep." — [Bryce Watson blog](https://brycewatson.com/blog/28-claude-code-deletes-old-logs)
- Many GitHub issues report silent deletion, for example #62250 "keyed on file mtime", #62959 (ghost sidebar entries), #85466 (950 transcripts hard-deleted, reportedly closed "not planned"), #86730 (58 of 69 deleted) and #90371 (VS Code: deleted "well before documented 30-day default"). Press coverage includes [The Register](https://www.theregister.com/a/5264673) and [ITdaily](https://itdaily.com/news/cloud/claude-code-deletes-conversation-history-after-30-days-by-default/) — [GitHub issue 62959](https://github.com/anthropics/claude-code/issues/62959); issue titles via the mirror [claudeissues.com](https://claudeissues.com/issue/85466-default-30-day-cleanupperioddays-silently-hard-deleted-950-session-transcripts-n) (I could not fetch the mirror; I only saw titles and snippets)
- Local measurement: `~/.claude/settings.json` on this PC has **no** `cleanupPeriodDays` key, so the 30-day default applies. The oldest surviving `.jsonl` in the main project is dated 2026-10-15. Bytes by file mtime month across all projects: 2026-08 3 MB, 2026-09 30 MB, 2026-10 1464 MB, which suggests the August–September data has already been largely swept.

### Inferences
- Immediate action, independent of the archive design: set `"cleanupPeriodDays": 36500` in `~/.claude/settings.json` (user scope; the docs say it is allowed in "Any file"). Keep the archive *outside* `~/.claude` so `claude purge`, the sweep and tool updates cannot reach it.
- Watch for silent sweep reactivation. A tool update could change the default, or a managed setting could appear. The archiver should alarm when a source file disappears before it was archived, and alarms should go to Telegram.
- Because cleanup reportedly keys on mtime, the archiver must never `touch` source files. Read-only access only.

### Gaps
- The full `cleanupPeriodDays` entry on the settings reference page was truncated in my fetch. Mtime-vs-ctime keying is undocumented.
- Status of the #90371 "early deletion" report (possible undocumented fallback) is unknown.

## 3. Thinking blocks: stored text, redaction, signature, full thinking

### Takeaway
Raw chain-of-thought is **never** available through the API: "No `display` setting returns the raw chain of thought."
On Claude 5-family models (including Opus 5.5 and Sonnet 5.5 used here) `display` defaults to `"omitted"`, which means an
empty `thinking` field plus an encrypted `signature`. `"summarized"` returns a summary written by a different model. In this
PC's transcripts about 83% of thinking blocks are empty, and the rest are short summaries or progress updates. A
"lossless" archive can therefore keep only what Claude Code received: the summary text, if any, and the opaque
signature. Full thinking would require contacting Anthropic sales.

### Cited Findings
- Each thinking block "carries a `signature` field, an encrypted copy of the full reasoning that you pass back unchanged". What you see "is never the raw chain of thought: the text in a thinking block is a summary of Claude's reasoning" — [Thinking docs](https://platform.claude.com/docs/en/build-with-claude/thinking)
- `display` values:
  - `"summarized"`: the default on Opus 4.6, Sonnet 4.6 and earlier.
  - `"omitted"`: an empty `thinking` field, while the signature "still carries the encrypted full thinking". This is the default on Fable 5.1, Mythos 5.1, Fable 5, Mythos 5, Opus 5.5, Opus 5, Sonnet 5…
  - `"updates"` (beta): an empty thinking field plus readable short progress updates between tool calls. It needs the header `thinking-display-updates-2026-08-18`.
  - Source: [Thinking docs](https://platform.claude.com/docs/en/build-with-claude/thinking)
- "On Claude 5 and later models … `display` defaults to `\"omitted\"`" — [Thinking docs](https://platform.claude.com/docs/en/build-with-claude/thinking)
- "Summarization is processed by a different model from the one you target … No `display` setting returns the raw chain of thought … In rare cases where you need access to full thinking output, contact Anthropic sales" — [Thinking docs](https://platform.claude.com/docs/en/build-with-claude/thinking)
- Billing: "You're still charged for the full thinking tokens. Omitting reduces latency, not cost." For summaries: "charged for the full thinking tokens … not the summary tokens" — [Thinking docs](https://platform.claude.com/docs/en/build-with-claude/thinking)
- "The `signature` field is identical whichever `display` value you set." Blocks must be passed back unchanged, and the server decrypts the signature to rebuild the thinking for prompt construction — [Thinking docs](https://platform.claude.com/docs/en/build-with-claude/thinking)
- Manual extended thinking (`type:"enabled"`, `budget_tokens`) is deprecated. "Claude 4.7 and later models … reject requests that use it" with a 400 error. Adaptive thinking interleaves automatically between tool calls. Opus 4.5+ and 4.6+ models keep prior turns' thinking blocks in context — [Extended thinking docs](https://platform.claude.com/docs/en/build-with-claude/extended-thinking)
- Claude Code setting `showThinkingSummaries` (default `false`): "When unset or `false`, the Anthropic API redacts thinking blocks and Claude Code shows a collapsed stub … Redaction changes only what you see, not what the model generates." — [Settings reference](https://code.claude.com/docs/en/settings-reference)
- Local measurement (104 MB session): 2302 thinking blocks, **1919 empty and 383 non-empty**, 95,060 characters of thinking text in total (about 41 chars per block on average), and every block has a `signature` (sample length 1408 chars). 1915 entries carry `thinkingDisplay:"updates"`. The non-empty samples read as progress-update/summary prose in Italian, e.g. "Ho controllato il quadro generale…", from `claude-sonnet-5-5`.

### Inferences
- To maximise captured thinking, set `"showThinkingSummaries": true` in user settings. Per the docs this should make the API return summaries instead of redacted stubs, and the change applies only from then on. Whether Claude Code then requests `display:"summarized"` rather than `"updates"` on 5.x models needs a local test: compare the fraction of empty thinking blocks before and after.
- Store `signature` verbatim. It is useless to the owner (encrypted, decryptable only server-side), but it is part of the verbatim record and needed for resume fidelity.
- The spec must state honestly that "every model thinking" is impossible. The archive holds "every thinking block as delivered (summary/updates/empty + signature)".
- For the app's own chat (.NET assistant), if it calls the Anthropic API directly it should send `thinking:{type:"adaptive", display:"summarized"}` and persist the full content blocks, including thinking and signature, in its own log. For local models (Ollama), the raw reasoning tokens are fully available and should be captured verbatim.

### Gaps
- No official statement on how Claude Code maps `showThinkingSummaries` onto `display` for 5.x models. The `thinkingDisplay:"updates"` value observed locally suggests Claude Code uses the beta `updates` mode.
- `redacted_thinking` blocks (older safety-redaction type) were not observed locally, and the current docs I read do not discuss them.

## 4. Archive format and copy mechanics (JSONL vs Markdown, tailing, dedup, day folders)

### Takeaway
Keep the raw JSONL byte-exact as the source of truth and generate Markdown/HTML renders as derived, regenerable views
(the same model claude-code-log uses). Copy incrementally by byte offset, but verify against a prefix hash so that
truncation or rewrite is detected and the old version is kept, never overwritten. Index by `uuid`. Day folders should use
the local date (Europe/Rome) of each entry's UTC `timestamp`.

### Cited Findings
- claude-code-log (daaain) is a Python CLI that converts Claude Code JSONL transcripts into HTML with Jinja2 templates, across whole project hierarchies with index pages — [SourcePulse summary of claude-code-log](https://www.sourcepulse.org/projects/11717812)
- cc-transcript's parser "never silently discards sidechains, synthetic turns, tool results, or unrecognized entries; filtering is opt-in". cc-session-core splits turns into main and sidechain — [cc-transcript on PyPI](https://pypi.org/project/cc-transcript/7.0.2/); [cc-session-core on PyPI](https://pypi.org/project/cc-session-core/)
- lore-cli has a dedicated Claude Code "capture watcher", which is prior art for the watch-and-capture approach — [lore-cli source](https://docs.rs/crate/lore-cli/latest/source/src/capture/watchers/claude_code.rs)
- Transcript timestamps are UTC ISO-8601 with `Z` (e.g. `2026-10-28T10:55:21.379Z`) — Local measurement
- `transcript_path` is written asynchronously and may lag — [Hooks reference](https://code.claude.com/docs/en/hooks)

### Inferences
- Proposed layout: `Archive/<YYYY>/<YYYY-MM-DD>/claude-code/<project>/<session>.jsonl` (raw bytes appended in order), plus `…/<session>/subagents/…` and `tool-results/…` mirrored, plus `app-chat/<conversation>.jsonl`. Add a per-day `MANIFEST.json` and a derived `render/<session>.md`.
- For a session that crosses midnight, route each *line* to the day of its own timestamp converted to Europe/Rome. The two day files are then segments of the same session, and the manifest records (session, first uuid, last uuid, byte range in the source). Using Europe/Rome `TimeZoneInfo` (`"W. Europe Standard Time"` on Windows / IANA `Europe/Rome` in .NET 10) handles DST. Lines without a timestamp inherit the previous line's day.
- Incremental algorithm per source file: persist `{path, fileId (NTFS file index), size, offset, sha256(prefix[0..offset])}`.
  - On each change event, open with `FileShare.ReadWrite|Delete` (never lock the writer) and read from offset to the last `\n`. A partial last line stays pending until it is complete. Append the complete lines to the archive and fsync (`FileStream.Flush(true)`).
  - If size < offset, or the prefix hash differs, treat it as a rewrite: archive the new file as a new *version* and keep the old one.
  - Run a periodic full rescan (e.g. every 10 min and at startup) as a safety net for missed watcher events. FileSystemWatcher buffers can overflow.
- Idempotence: a line is identified by `uuid` when present, else by sha256(line). A SQLite (WAL) index `entries(uuid PK, sha256, session, day, file, offset)` makes re-runs and re-imports no-ops. Raw files are never edited after the day is sealed.
- Markdown render: messages, tool calls (input), tool results (truncated with a link to the raw line) and thinking (summary or "[omitted, signature N bytes]"). It is regenerable, so it never needs to be backed up as source of truth.

### Gaps
- No public benchmark of FileSystemWatcher reliability on `%USERPROFILE%` for high-frequency appends was found. The rescan safety net is my design inference.

## 5. Immutability and tamper-evidence on Windows without cloud

### Takeaway
On a single-owner PC, no local mechanism is truly immutable against an admin. The achievable goal is *tamper-evident
plus hard-to-delete-by-accident plus redundantly backed up*. That means a Merkle/hash-chain over entries per day, a
signed day manifest whose root also goes into a running "tree head" chain (Certificate Transparency style), NTFS ACLs
that deny delete and overwrite to the everyday user and processes, and 3-2-1 copies including an offline, encrypted disk.

### Cited Findings
- RFC 9162 (CT v2.0), §2.1.1: leaf hash `MTH({d0}) = HASH(0x00 || d0)`, node hash `HASH(0x01 || MTH(left) || MTH(right))`, with the split at the largest power of two smaller than n. §2.1.3: inclusion proofs show "the leaf exists in the tree". §2.1.4: "Merkle consistency proofs prove the append-only property of the tree". A Signed Tree Head holds `tree_size`, `root_hash` and a signature over the tree head (§4.9–4.10) — [RFC 9162](https://www.rfc-editor.org/rfc/rfc9162.html)
- icacls supports explicit deny ACEs (`/deny <sid>:<perm>`) and fine-grained rights, including `DE` (delete), `DC` (delete child), `WD` (write data), `AD` (append data), `WDAC`, `WO` and `WA`. Explicit denials sort first in canonical order. It can also set integrity levels (`/setintegritylevel`) — [icacls docs](https://learn.microsoft.com/windows-server/administration/windows-commands/icacls)
- In ACL models, deleting a file depends on the *parent directory's* rights (write+execute on the parent) rather than only the file's own rights. This is documented for ADLS POSIX-style ACLs and is analogous to NTFS `DC` (delete child) on the folder — [Azure Data Lake ACL docs](https://learn.microsoft.com/azure/storage/blobs/data-lake-storage-access-control)
- DPAPI (`ProtectedData`, `DataProtectionScope.CurrentUser`) encrypts with keys derived from the user's credentials, and only the same user (typically on the same machine) can decrypt — [CryptProtectData](https://learn.microsoft.com/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata); [ProtectedData class](https://learn.microsoft.com/dotnet/api/system.security.cryptography.protecteddata?view=net-11.0-pp)
- Microsoft warns that if the DPAPI protection context becomes unavailable ("the user profile is deleted or the machine is reimaged"), "the data cannot be recovered. Always maintain a separate, secure backup strategy" — [Windows data protection](https://learn.microsoft.com/windows/apps/develop/security/data-protection)

### Inferences
- Tamper-evidence design (local CT-lite):
  1. Each archived line is a leaf, with leaf = SHA-256(0x00 || raw line bytes).
  2. At day seal (e.g. 04:00 Europe/Rome, after the last line for D-1 lands), compute the RFC 9162 Merkle root per day and write `MANIFEST.json`: file list, sizes, sha256 per file, leaf count, day root, and previous day's manifest hash (a hash chain of days).
  3. Sign the manifest with an Ed25519 key. .NET 10 has no built-in Ed25519 in BCL as far as I know (unverified); ECDSA P-256 via `ECDsa` is built in, or use `minisign`/`ssh-keygen -Y sign`. Keep the private key DPAPI-protected, with an offline paper or USB backup.
  4. Publish the day root to an external witness: a Telegram message to the owner, which gives a cheap timestamped third-party copy, and/or a git commit in a private repo. Optionally use OpenTimestamps, which is free and Bitcoin-anchored (I did not verify this here).
  - A later verifier recomputes roots and checks signatures and the chain. Any edit or deletion breaks it.
- Deletion resistance:
  - Run the archiver as a separate local account or service ("RyzhukArchiver") that owns the archive folder.
  - Grant the owner's normal account read-only access. Deny `DE`, `DC`, `WD`, `WDAC` and `WO` to the normal account and Everyone on sealed day folders.
  - Grant the archiver only `AD` (append) plus create rights on the current day. Mark sealed files read-only.
  - An admin can still take ownership and delete, so this protects against accidents, scripts, tools and agents, not against a determined owner. That fits the "never delete" owner rule.
  - Inference on enforcement: whether an `AD`-only grant without `WD` gives true append-only on NTFS needs a local test.
- Backups (3-2-1, no paid cloud):
  - (1) The live archive on internal SSD.
  - (2) A nightly `robocopy /E /COPY:DAT /XO` (copy new only, never `/MIR`, which deletes) to an external USB disk, BitLocker To Go encrypted (BitLocker To Go availability on Windows 11 Home was not verified).
  - (3) A periodic offline copy rotated off-site, e.g. a second disk kept elsewhere.
  - VSS/File History can add point-in-time versions but is not a substitute.
  - Verify backups by recomputing manifests.

### Gaps
- No Microsoft source fetched on File History/VSS retention behavior or on BitLocker availability on Windows 11 Home (often Device Encryption only). Needs checking.
- Sigstore Rekor / Trillian specifics were not fetched. RFC 9162 covers the core Merkle construction they share.

## 6. Secrets in transcripts: redact vs encrypt

### Takeaway
Transcripts certainly contain secrets: the docs say any `.env` read or printed credential lands in plaintext. Redacting
breaks "perfect verbatim", so the standard answer is to **encrypt at rest and redact only in derived views**. Keep raw
verbatim encrypted. Renders, search indexes and anything sent to an LLM get a secret-scanner pass that masks matches.

### Cited Findings
- "If a tool reads a `.env` file or a command prints a credential, that value is written to `projects/<project>/<session>.jsonl`." Mitigations offered: lower retention, skip persistence, deny reads of credential files — [Claude directory docs](https://code.claude.com/docs/en/claude-directory)
- `/feedback` writes "Redacted transcript archives" to `feedback-bundles/`, so Anthropic itself treats redaction as a separate derived artifact — [Claude directory docs](https://code.claude.com/docs/en/claude-directory)
- Heap snapshots (`/heapdump`) contain "the full conversation and any credentials the process held" — [Claude directory docs](https://code.claude.com/docs/en/claude-directory)
- DPAPI binds encryption to the user profile, and data is unrecoverable if the profile is lost — [Windows data protection](https://learn.microsoft.com/windows/apps/develop/security/data-protection)

### Inferences
- Recommended layering:
  - (a) Full-volume encryption (BitLocker / Device Encryption) on the archive disk and backups.
  - (b) Encrypt sealed day bundles with **age** (X25519 recipient), with the identity key stored DPAPI-protected *and* exported offline. Do not rely on DPAPI alone, because a profile loss or reimage means total loss of the archive.
  - (c) Hash/Merkle over the *plaintext* lines, so integrity is verifiable after decryption and independent of the encryption scheme.
  - (d) Masking only in renders, index and LLM-facing retrieval, using gitleaks-style regexes and the app's known token formats.
  - (e) Never send raw archive lines to cloud models.
- The current-day file must stay plaintext while it is appended. Encrypt at seal time, or encrypt per-line with a streaming format.
- The trade-off is explicit: masking the raw copy loses verbatim. Encryption keeps verbatim but adds key-loss risk, which the offline key backup mitigates.

### Gaps
- No primary source fetched for age or gitleaks. These are well-known tools, but the claims about them here are from memory, not cited.

## 7. Storage growth and compression

### Takeaway
This PC holds about 1.5 GB of Claude Code transcripts (1.1 GB in the main project) accumulated mostly in October 2026
alone, after earlier months were swept. Transcripts are extremely redundant: xz compresses the largest one 17.6×, gzip
4.5×. Expect roughly 10–20 GB/year raw at the current pace, and about 1–2 GB/year compressed with a strong long-window
compressor. That is trivial for local disks.

### Cited Findings
- Local measurement: `~/.claude/projects` = 1.5 GB across 32 project folders and 1472 `.jsonl` files. The main project is 1.1 GB with 80 top-level sessions. Single `subagents/` directories reach 116 MB and 193 MB. `tool-results/` directories are small (≈2.4 MB max).
- Local measurement, compression of the 104 MB session: gzip (default) → 23.1 MB (4.5×) in 1.9 s; `xz -6 -T0` → 5.9 MB (17.6×). zstd was not installed, so not measured.
- Local measurement, byte share by entry type in the 104 MB session: attachment 31.7 MB, user (mostly tool results) 20.8 MB, assistant 18.1 MB, api-request-blob 12.3 MB, api-request-shape 9.6 MB, api-request 4.4 MB, file-history-snapshot 3.6 MB. So about 25% is request metadata (system prompts, tool definitions) repeated per request and already content-addressed by SHA-256 `hash`.
- zstd `--long[=#]` (long-distance matching) targets "long matches at a large distance". The default windowLog is 27 (128 MB). Above 27 the decompressor also needs `--long`/`--memory` — [zstd man page](https://man.archlinux.org/man/zstd.1.en.raw)

### Inferences
- Growth estimate: October 2026 alone ≈1.46 GB of transcripts by mtime. With intensive multi-agent use, about 1.5 GB/month gives about 18 GB/year raw. With xz/zstd-19 `--long=27` at about 15× this is about 1.2 GB/year. Even 10× growth stays within a few tens of GB per year. Dedup is optional, not required.
- Compression plan: keep the current day uncompressed and append-only. At seal, compress each day's files with zstd `-19 --long=27`, which is close to xz ratio with much faster decompression (inferred, not benchmarked here). In .NET use ZstdSharp or `System.IO.Compression` (Brotli/ZLib built-in). Brotli at high quality is a built-in fallback.
- Optional content-addressed dedup: store `api-request-blob` payloads and large repeated tool outputs once by SHA-256 in `blobs/`, and keep the raw line plus a hash pointer only in a *derived* compact copy. Never alter the verbatim copy. The verbatim plus long-window compression already captures most of the redundancy.
- App chat (.NET assistant, panel and Telegram) will be orders of magnitude smaller (text messages). Use the same JSONL-per-day, Merkle-manifest pipeline written directly by the host, with an fsync per message and a `uuid` per message.

### Gaps
- No zstd measurement on this data (binary not installed). Run `zstd -19 --long=27` on a sample to confirm the ratio.
- Long-term growth depends on usage. The October figure may include a burst of batch work.
