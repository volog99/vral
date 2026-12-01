# Accessibility, privacy and trust design for the "Memoria" lens (local web panel)

Scope: a single-owner, Italian-language, local-first web panel (strict CSP, no external resources) for browsing, searching and managing an AI assistant's verbatim archive and long-term memory. Research date 2026-10-31.
Source-quality convention: items marked **[fetched]** were read in this session; items marked **[ref, not re-fetched]** are canonical references whose content is standard but was not re-read in this session. The report writer should treat the latter as lower confidence on exact wording.

## Accessibility (WCAG 2.2 AA, WCAG 3 drafts, ARIA APG patterns, live regions, keyboard, motion, contrast, long transcripts, Italian dates)

### Takeaway
Use WCAG 2.2 AA as the hard floor. Its new criteria matter most for a dense memory panel: 2.4.11 focus not obscured (watch sticky headers and footers), 2.5.7 a single-pointer alternative to every drag, 2.5.8 targets of at least 24x24 px, 3.3.7 redundant entry, 3.3.8 accessible authentication for the unlock screen, and 4.1.3 status messages for "memoria aggiornata". Build the year/month/day navigator as an APG tree, search as an APG combobox with a listbox, and the transcript or results stream as an APG feed. Use `Intl.DateTimeFormat`/`Intl.RelativeTimeFormat` with locale `it-IT` for every date. WCAG 3 is still a Working Draft (March 2026) with Bronze/Silver/Gold levels; it is not a conformance target yet.

### Cited Findings
**WCAG 2.2 (W3C Recommendation, 5 Oct 2023) new criteria** [fetched] — [W3C What's New in WCAG 2.2](https://www.w3.org/WAI/standards-guidelines/wcag/new-in-22/)
- 2.4.11 Focus Not Obscured (Minimum), AA: the focused component "is not entirely hidden due to author-created content". Deque's example is a sticky footer covering the element a keyboard user tabs to — [Deque WCAG 2.2](https://dequeuniversity.com/resources/wcag-2.2). One testing guide lists it as Level A, which conflicts with W3C (AA). W3C is authoritative.
- 2.4.12 Focus Not Obscured (Enhanced), AAA: no part of the focused component may be covered.
- 2.4.13 Focus Appearance, AAA: "contrast ratio of at least 3:1 between the same pixels in the focused and unfocused states", plus a minimum indicator size.
- 2.5.7 Dragging Movements, AA: every drag function "can be achieved by a single pointer without dragging, unless dragging is essential". Deque's example is a map with directional buttons as the alternative.
- 2.5.8 Target Size (Minimum), AA: "at least 24 by 24 CSS pixels", or enough spacing, or another listed exception. The AAA 2.5.5 (Enhanced) criterion keeps 44 px — [Deque](https://dequeuniversity.com/resources/wcag-2.2).
- 3.2.6 Consistent Help, A: help mechanisms stay in the same relative order across pages.
- 3.3.7 Redundant Entry, A: information already entered is auto-filled or "available for the user to select".
- 3.3.8 Accessible Authentication (Minimum), AA: no cognitive function test (such as memorising or transcribing a code) "is required for any step in an authentication process" unless an alternative or assistance exists. 3.3.9 Enhanced (AAA) removes the object-recognition exception.
- 4.1.1 Parsing is obsolete and was removed in 2.2.

**SC 4.1.3 Status Messages (AA)** [fetched] — [W3C Understanding 4.1.3](https://www.w3.org/WAI/WCAG22/Understanding/status-messages.html)
- Status messages must be programmatically determinable so assistive technology "can present them without receiving focus".
- `role="status"` is for success or results ("5 results returned"; "Saved in 'Wedding' album"). `role="alert"` is for errors and warnings. `role="log"` is for sequential updates.
- Using `role="alert"` or `aria-live="assertive"` on content that is not important or time-sensitive is a listed failure. The page also advises testing for over-chatty announcements.
- The page mentions `ariaNotify` as an alternative way to convey progress.

**WCAG 3.0** — [Webability explainer](https://www.webability.io/blog/wcag-3-0-explained); [Mitsue (JP) on the March 2026 draft](https://www.mitsue.co.jp/knowledge/blog/a11y/202603/16_0908.html); [Deque on FPWD](https://www.deque.com/?p=27770)
- The latest Working Draft found is dated 3 March 2026. Secondary summaries say it has 44 guidelines and 181 provisions, with Bronze/Silver/Gold conformance. Bronze requires all core requirements plus an undetermined share of supplemental requirements and assertions.
- The 2021 FPWD scored outcomes 0-4 and introduced "critical errors", where a user cannot complete a process. These details may have changed since.
- Bronze is commonly described as roughly equivalent to WCAG 2.2 AA. One blog claims "3.5 points for Bronze"; that is unconfirmed and conflicts with the other sources.
- "Assertions" (documented process claims, such as usability testing with disabled users) are a new concept relative to 2.x — [Mitsue](https://www.mitsue.co.jp/knowledge/blog/a11y/202603/16_0908.html).

**APG Tree View (year → month → day navigator)** [fetched] — [APG Tree View](https://www.w3.org/WAI/ARIA/apg/patterns/treeview/)
- Roles: `tree` (labelled), `treeitem`, `group` for children. `aria-expanded` goes on parents only. Use `aria-selected` or `aria-checked`, never both. Multi-select trees need `aria-multiselectable="true"`.
- When nodes load lazily and are not all in the DOM, every node needs `aria-level`, `aria-setsize` and `aria-posinset`. This applies directly to a lazily loaded archive of years, months and days.
- Keys: Right opens a node or goes to its first child. Left closes a node or goes to its parent. Up/Down move without expanding. Home/End go to the first or last node. Type-ahead is recommended when there are more than 7 root nodes. `*` expands siblings. Enter runs the default action.
- Focus enters on the selected node. Focus and selection are distinct. "Selection follows focus" is optional and can harm accessibility. `aria-activedescendant` is allowed. Separate "Select all / Unselect all" controls are recommended when bulk selection matters, as it does for bulk hide, export or delete.

**APG Combobox (search with suggestions)** [fetched] — [APG Combobox](https://www.w3.org/WAI/ARIA/apg/patterns/combobox/)
- The input has `role="combobox"`, the popup `role="listbox"` (implicit `aria-haspopup=listbox`). Set `aria-controls` to the listbox, `aria-expanded` to true or false, and use `aria-activedescendant`. DOM focus stays in the input.
- `aria-autocomplete`: `none` for a fixed list such as recent searches, `list` for filtered suggestions, `both` for suggestions plus inline completion.
- Keys: Down opens the popup or moves to the next option. Up (optional) goes to the last option. Enter accepts. Escape closes and optionally clears. Alt+Down opens without moving focus.

**APG Feed (long transcripts, infinite or virtualized results)** [fetched] — [APG Feed](https://www.w3.org/WAI/ARIA/apg/patterns/feed/)
- The container is `role="feed"` (labelled) with `article` children. Each article's `aria-labelledby` points to its title (for example the timestamp and speaker), and `aria-describedby` to the body (strongly recommended).
- `aria-posinset` is set on each article. `aria-setsize` is the loaded or total count, or `-1` if the total is unknown.
- Set `aria-busy="true"` while articles are added or removed, then `false`; otherwise some users may miss the changes.
- Recommended keys: Page Down/Up move between articles. Ctrl+End/Ctrl+Home leave the feed.
- A feed is a document structure, so screen readers stay in reading mode inside it. The page code loads and removes articles based on focus, which makes the pattern compatible with DOM virtualization (my inference; the APG does not use the word "virtualized").

**APG Grid / Date Picker (calendar heat-grid of days)** [ref, not re-fetched] — [APG Date Picker Dialog example](https://www.w3.org/WAI/ARIA/apg/patterns/dialog-modal/examples/datepicker-dialog/); [APG Grid pattern](https://www.w3.org/WAI/ARIA/apg/patterns/grid/)
- The calendar is a `grid` of `gridcell`s with roving tabindex. Arrows move by day or week, Home/End to the start or end of the week, PageUp/PageDown by month, and Shift+PageUp/PageDown by year. Each cell's accessible name is the full date ("venerdì 31 ottobre 2026"), not just "31".

**Italian date localization** — [MDN Intl.RelativeTimeFormat](https://developer.mozilla.org/en-US/docs/Web/JavaScript/Reference/Global_Objects/Intl/RelativeTimeFormat) [fetched]
- `numeric: "auto"` yields natural phrases where the locale has them ("yesterday" in English, "pasado mañana" in Spanish; Italian gives "ieri"/"domani" through CLDR). `numeric: "always"` gives "1 day ago". The `style` option can be long, short or narrow.
- Baseline Widely Available since September 2020. Built into the browser, so it needs no external resource and is CSP-safe.
- `Intl.DateTimeFormat('it-IT', { dateStyle: 'full' })` → "venerdì 31 ottobre 2026". It uses CLDR data shipped with the browser — [MDN Intl.DateTimeFormat](https://developer.mozilla.org/en-US/docs/Web/JavaScript/Reference/Global_Objects/Intl/DateTimeFormat) [ref, not re-fetched].

**Reduced motion and colour schemes** [ref, not re-fetched] — [MDN prefers-reduced-motion](https://developer.mozilla.org/en-US/docs/Web/CSS/@media/prefers-reduced-motion); [WCAG 2.3.3 Animation from Interactions (AAA)](https://www.w3.org/WAI/WCAG22/Understanding/animation-from-interactions.html); [WCAG 1.4.3 Contrast (Minimum)](https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html), [1.4.11 Non-text Contrast](https://www.w3.org/WAI/WCAG22/Understanding/non-text-contrast.html)
- Contrast requirements: 4.5:1 for body text, 3:1 for large text, 3:1 for UI components and graphical objects such as badges, heat-grid cells and focus rings. The ratios must hold separately in both the dark and light themes.

### Inferences
- Concrete requirements for the Memoria lens:
  - (a) A year/month/day `tree` with lazy children and level/setsize/posinset.
  - (b) A day `grid` in which the cell name says the full Italian date and the record count ("31 ottobre 2026, 14 conversazioni"). Colour must never be the only signal of density (WCAG 1.4.1).
  - (c) A search `combobox` with `aria-autocomplete="list"`, plus a polite `role="status"` result count ("23 risultati in 2025").
  - (d) Transcript and results shown as a `feed` of `article`s, each labelled "speaker · time", with `aria-busy` during virtualized loading.
  - (e) "Memoria aggiornata" announced through `role="status"` (polite), never `alert`. Integrity failures, such as "gap detected" or "hash mismatch", are the only `alert`s.
  - (f) Sticky headers and filters must not hide focus (2.4.11); use `scroll-padding-top`.
  - (g) Every drag (reordering, timeline scrubbing, range brushing) has buttons or date inputs as an alternative (2.5.7).
  - (h) The idle-lock unlock must not require transcribing a code (3.3.8). Allow paste, a password manager, or WebAuthn/Windows Hello.
  - (i) No animation under `prefers-reduced-motion: reduce`.
- Keyboard-first triage, following the Gmail/Superhuman convention: `j/k` next/previous, `x` select, `h` hide from search, `e` export, `/` focus search, `?` shortcut help. Single-key shortcuts need a way to turn them off or remap them, and must be active only on focus (WCAG 2.1.4 Character Key Shortcuts, [ref, not re-fetched](https://www.w3.org/WAI/WCAG22/Understanding/character-key-shortcuts.html)).
- Long transcripts: give each turn a heading or label so screen-reader users can skim by heading or article. Offer a "riepilogo/verbatim" toggle that keeps the verbatim text one keystroke away.

### Gaps
- I did not verify the exact current WCAG 3 draft text (I relied on secondary summaries). The final thresholds are unknown.
- The APG grid and date-picker keyboard details are cited from known references, not re-read.
- I found no study on screen-reader usability of very long AI chat transcripts specifically.

## Trust and integrity signals (archive complete and unaltered)

### Takeaway
The mature pattern comes from transparency logs (CT, Sigstore/Rekor, transparency-dev witnesses). It is an append-only Merkle log with signed checkpoints (root hash plus tree size), inclusion proofs for single entries, consistency proofs between checkpoints, and independent witnesses that cosign only consistent checkpoints, which defeats "split views". The UI should hide the cryptography behind one plain-language state ("Archivio integro — verificato 3 min fa"). Show alerts only on change or failure, as iMessage and Signal do: they alert on key or device changes instead of asking users to read fingerprints.

### Cited Findings
- A consistency proof shows that an older tree state is a prefix of a newer one, which corroborates the append-only property. Two signed tree heads can differ legitimately, so a difference alone does not prove a fork — [MIT 6.824 CT notes](https://pdos.csail.mit.edu/6.824/notes/l-ct.txt); [Chuat et al., CT gossip](https://ar5iv.arxiv.org/html/1511.01514).
- A CT monitor watches log entries and alerts the owner when an entry does not match the owner's reference data — [IETF draft-kent-trans-architecture](https://www.potaroo.net/ietf/all-ids/draft-kent-trans-architecture-00.txt).
- Gossip mechanisms: SCT Feedback, STH Pollination and a Trusted Auditor Relationship — [draft-linus-trans-gossip-ct](https://datatracker.ietf.org/doc/html/draft-linus-trans-gossip-ct).
- Split view: a log shows "two views of its data where neither is a prefix of the other", one to users and another to verifiers. A witness checks consistency proofs and "countersign[s] only those checkpoints that were verified to be consistent with all earlier checkpoints the witness has seen". It implements the C2SP tlog-witness API and stores checkpoints in SQLite — [transparency-dev/witness](https://pkg.go.dev/github.com/transparency-dev/witness); [ArmoredWitness](https://github.com/transparency-dev/armored-witness).
- A witness helps only if clients check it. Without one, you remain exposed to a split view — [Traefik Hub transparency logs](https://doc.traefik.io/traefik-hub/api-gateway/observability/transparency-logs).
- Rekor inclusion proofs list hashes from leaf to root and carry a checkpoint, for offline or online checks that an entry was appended and the log is unaltered. Verification order: check the checkpoint signature, match the checkpoint to the proof's root and tree size, then verify the leaf hash — [sigstore protobuf-specs rekor.proto](https://github.com/sigstore/protobuf-specs/blob/b46b842040854ceab8f3a42547ae6e991793d0ef/protos/sigstore_rekor.proto); [sigstore-rs inclusion_proof](https://docs.rs/crate/sigstore/latest/source/src/rekor/models/inclusion_proof.rs).
- `rekor-cli search` looks up entries by artifact, public key or `sha256:` hash — [Sigstore Rekor CLI docs](https://docs.sigstore.dev/rekor/CLI). Search by hash maps to a "find by content fingerprint" feature.
- Signal: a 2018 user study with 42 participants found that "safety numbers" gave more successful verifications in less time than the older fingerprints. A QR comparison exists — [Bicakci et al., ISC 2018](https://avesis.itu.edu.tr/yayin/e0486802-207d-479b-b730-ef0183b7a63a/how-safe-is-safety-number-a-user-study-on-signals-fingerprint-and-safety-number-methods-for-public-key-verification). I did not find evidence of how well users understand what the number means.
- Apple iMessage: "All of the user's registered devices display an alert message when a new device, phone number, or email address is added." This is change-driven alerting rather than asking users to inspect keys — [Apple Platform Security: iMessage overview](https://support.apple.com/guide/security/imessage-security-overview-secd9764312f/web).
- Apple Contact Key Verification and Advanced Data Protection have dedicated pages that I did not read — [ADP page](https://support.apple.com/guide/security/advanced-data-protection-for-icloud-sec973254c5f/web).

### Inferences
- Trust widget (plain-language first, details on demand):
  - Level 0: a single badge, "Archivio integro" (green with a check icon plus text, not colour alone), "ultima verifica: 3 min fa" (`RelativeTimeFormat` with `numeric:auto`), "N conversazioni, nessun buco".
  - Level 1 ("Come lo so?"): "Ogni messaggio è sigillato in una catena; se qualcuno cambiasse anche una virgola, il sigillo non tornerebbe più" (every message is sealed in a chain; changing even a comma would break the seal). Add the last checkpoint time, the witness (for example a phone companion or an offline USB copy) and "il testimone conferma la stessa radice" (the witness confirms the same root).
  - Level 2 (expert): root hash shown as grouped hex (Signal-style 5-digit groups or words), tree size, the inclusion proof for this message, and the consistency proof since the last visit.
- Per-message seal: each verbatim turn shows a small "sigillato #12345" chip. Clicking it runs a local inclusion proof and shows "verificato ora". Content-addressed IDs (hashes) allow "find by fingerprint".
- Gap detection as a first-class state: show missing days or sequence numbers explicitly on the calendar grid (hatched cell, text "buco: 12–14 marzo, motivo: host spento"), so absence is never silently ambiguous. Distinguish "no activity" (a heartbeat is recorded) from "unknown" (no heartbeat).
- The "since your last visit" diff is the strongest non-technical signal: "Dal 28 ottobre: +42 messaggi aggiunti, 0 modificati, 0 rimossi; 3 nascosti dalla ricerca da te" (since 28 October: 42 added, 0 changed, 0 removed; 3 hidden from search by you). This is the consistency proof in human form.
- Witness receipt: give the owner a printable or exportable receipt with checkpoint, date and short code (for example 6 words) so they can later compare it with what the panel shows. This is the owner-as-auditor version of STH pollination.
- Use alert-on-change as the primary UX (Apple/Signal model). Silent success should still show a timestamp; failure is a blocking banner with the next step.

### Gaps
- I found no published Rekor or Sigstore web search UI design (the search returned CLI and protobuf only). crt.sh and CT monitor UIs (Cloudflare Merkle Town, Facebook CT Monitor) were not examined.
- Keybase's "sigchain" and Merkle-root-in-Bitcoin UX was not researched in this session.
- I found no usability study on explaining Merkle and transparency logs to non-technical users.

## Privacy in the panel (masking, hidden vs deleted, shoulder-surfing, idle lock, local-only, owner observation not feeding the assistant)

### Takeaway
I found few primary sources specific to memory panels. The requirements below come mostly from standards (WCAG 2.2.1/2.2.5/3.3.8) and from the memory-attack research below, where reviewing stored memory is the main user defense. The key honesty rule is to never present "hidden from search" as "deleted". The key architectural rule is that owner browsing is a read path the assistant cannot observe.

### Cited Findings
- Rehberger's standing recommendation after SpAIware: users should "regularly review the memories the system stores about them", turn memory off when not needed, or use temporary chats that do not use memory — [Embrace The Red, SpAIware (20 Sep 2024)](https://embracethered.com/blog/posts/2024/chatgpt-macos-app-persistent-data-exfiltration/). This makes the review UI a security control, not a convenience.
- Gemini shows "a clear UI indicator when the memory tool is invoked" with a link to the saved-info page — [Embrace The Red, Gemini memory (10 Feb 2025)](https://embracethered.com/blog/posts/2025/gemini-memory-persistence-prompt-injection/).
- WCAG 2.2.1 Timing Adjustable and 2.2.5 Re-authenticating (AAA: no data loss after a session timeout) govern idle lock. 3.3.8 forbids cognitive tests at unlock [W3C, fetched above](https://www.w3.org/WAI/standards-guidelines/wcag/new-in-22/); [2.2.5 Understanding](https://www.w3.org/WAI/WCAG22/Understanding/re-authenticating.html) [ref, not re-fetched].
- OpenAI's Memory FAQ (deleting chats vs saved memories, temporary chat) returned HTTP 403 and could not be verified — [OpenAI Memory FAQ](https://help.openai.com/en/articles/8590148-memory-faq).

### Inferences
- Secret masking: detect tokens, keys, passwords, IBANs and phone numbers with the same detector as the archive's secret scanner. Render them as `••••a1f3` with type label "token GitHub". "Mostra" is click-to-reveal, auto re-masks after N seconds, and writes an audit entry ("rivelato da te alle 14:02") into the owner-only audit log, not the assistant's memory. Copy without reveal is allowed. Masked text keeps its accessible name ("token mascherato, tipo GitHub, termina con a1f3").
- Hidden vs deleted honesty — three distinct, labelled states with distinct icons and wording:
  - (1) "Nascosto dalla ricerca": still in the archive and still sealed. The assistant cannot retrieve it; reversible.
  - (2) "Escluso dalla memoria a lungo termine": the verbatim text stays, the derived memory is dropped.
  - (3) "Cancellato": tombstoned. The seal chain records "elemento rimosso il … da te" and the content is gone. If the verbatim archive is never deleted by design, the UI must say so plainly: "L'archivio integrale non si cancella: puoi solo nasconderlo" (the full archive is never deleted, only hidden).
- Shoulder-surfing / "Presentazione" mode: blur previews, mask all names and secrets, and hide counts and badges until hover or focus. Trigger it with a keyboard shortcut and automatically while screen-sharing, if detectable; the panel can detect only its own `getDisplayMedia` use. Under reduced motion, use opacity instead of animated blur.
- Idle lock: lock after a configurable idle time (default 5–10 min), warn 30–60 s before with a "Resta" button (2.2.1), keep the user's position and filters after unlock (2.2.5), and unlock with Windows Hello/WebAuthn or a pasteable passphrase (3.3.8).
- Local-only guarantee display: a persistent footer chip "Solo su questo PC · 0 connessioni esterne" (only on this PC · 0 external connections), backed by real facts. The CSP `connect-src 'self'` and the bind address 127.0.0.1 are shown on click. A "Verifica" button lists the actual listening sockets and the outbound connections in the last 24 h from the host. The claim must be checkable, not decorative.
- Observation isolation: panel read endpoints must be separate from the assistant's context-assembly path. Owner searches, views and reveals are never written to any store the assistant retrieves from. Expose this as a statement in the panel ("Quello che guardi qui non entra nel contesto dell'assistente" — what you look at here does not enter the assistant's context) and back it with a test or invariant. Owner actions such as hide or delete affect the assistant; owner observations do not.

### Gaps
- I found no primary research on shoulder-surfing modes or click-to-reveal audit in AI memory UIs specifically.
- I could not retrieve OpenAI's own memory-control documentation (403). The deletion semantics of commercial assistants remain unverified here.

## Anti-poisoning visibility (source, trust level, injection research and UI mitigations)

### Takeaway
Memory poisoning is demonstrated and practical. SpAIware (2024) and the Gemini delayed-tool-invocation attack (2025) wrote attacker content into memory from documents or websites. MINJA (2025) injects through ordinary queries alone, with a reported 98.2% injection success. OWASP lists the threat as Agentic T1 and ASI06 (Dec 2025). The UI defenses that research supports:
- per-memory provenance and trust tiers, with untrusted-origin memories visually distinct and never auto-promoted;
- explicit owner confirmation before persisting;
- a visible "memory written" indicator;
- easy review and removal.

### Cited Findings
- SpAIware (reported to OpenAI June 2024, published 20 Sep 2024): a "website or untrusted document can still invoke the memory tool to store arbitrary memories", so "all new conversation going forward will contain the attackers instructions". The exfiltration vector (image rendering) was fixed in ChatGPT 1.2024.247, but in the author's view the memory injection itself was not — [Embrace The Red](https://embracethered.com/blog/posts/2024/chatgpt-macos-app-persistent-data-exfiltration/); [The Hacker News](https://thehackernews.com/2024/09/chatgpt-macos-flaw-couldve-enabled-long.html).
- Gemini (10 Feb 2025): an uploaded document's hidden instructions saved false memories (fake age, nickname, "the earth is flat") when the user later typed a trigger word ("yes/sure/no"). This is "delayed tool invocation". Google rated it low likelihood and low impact. Recommendations: "Require explicit user confirmation before persisting new memories", "Detect and block delayed tool invocation", and require confirmation for sensitive tool calls once the context contains untrusted data — [Embrace The Red](https://embracethered.com/blog/posts/2025/gemini-memory-persistence-prompt-injection/).
- MINJA (arXiv 2503.03704, Mar 2025; v5 Feb 2026, retitled "Memory Injection Attacks on LLM Agents via Query-Only Interaction") injects malicious records through queries and output observation only, using bridging steps, an indication prompt and progressive shortening. It reports 98.2% injection success and 76.8% attack success — [arXiv](https://arxiv.org/abs/2503.03704).
- A follow-up study (arXiv 2601.05504, Jan 2026) on EHR agents found that pre-existing legitimate memories "dramatically reduce" MINJA's effectiveness — [arXiv](https://arxiv.org/html/2601.05504v1).
- A-MemGuard (arXiv 2510.02373, Sep 2025) uses consensus validation across related memories and a dual memory of "lessons". Its authors report over 95% attack-success reduction at minimal utility cost; a survey cites about 15% throughput overhead — [arXiv](https://arxiv.org/html/2510.02373v1); [survey 2604.23338](https://arxiv.org/pdf/2604.23338). A 2026 paper (FARMA, "Your Agent's Memories Are Not Its Own") says A-MemGuard fails against amplification attacks that flood the store with consistent forged entries — [arXiv 2607.05029](https://arxiv.org/pdf/2607.05029). An ICML 2026 empirical study of memory-poisoning defenses exists — [ICML 2026 poster](https://icml.cc/virtual/2026/poster/61006) (not read).
- OWASP "Agentic AI: Threats and Mitigations" v1.0 (Feb 2025) lists Memory Poisoning as T1. The OWASP Top 10 for Agentic Applications (Dec 2025) lists "Memory & Context Poisoning" as ASI06. Reported mitigations: validate memory before storing, isolate sessions, periodic sanitization, and never let retrieved memory override core rules. These come from secondary sources, not the OWASP document itself — [Ahead](https://www.ahead.com/resources/when-your-agent-goes-rogue-the-owasp-agentic-top-10); [Promptfoo memory-poisoning plugin](https://www.promptfoo.dev/docs/red-team/plugins/memory-poisoning/).

### Inferences
- Provenance taxonomy, shown on every memory as an icon plus text label:
  - "Detto da te" (owner statement, verbatim quote linked to the sealed turn): high trust.
  - "Dedotto dall'assistente" (inference from owner turns): medium; shows the source turns.
  - "Da strumento/web/documento" (tool output, web page, file): untrusted. Distinct colour, a dashed border and the text label, so the distinction never relies on colour alone (WCAG 1.4.1).
  - "Importato" (from another system): its own label.
- Write-gate visibility: untrusted-origin candidates land in a "Da confermare" (to confirm) inbox and never auto-promote to long-term memory. A `role="status"` announcement and a counter badge show new candidates. Confirmation shows the exact text and origin URL or file hash.
- Instruction-shaped memory flag: memories containing imperatives or tool-call-like text ("quando l'utente dice…, fai…" — when the user says…, do…), URLs with query parameters, or image markdown are flagged "sembra un'istruzione" (looks like an instruction) and quarantined. These match the SpAIware and Gemini payload shapes.
- Delayed-trigger visibility: when a memory write happens in a turn after untrusted content entered the context, label it "scritta dopo aver letto un contenuto esterno" (written after reading external content) and link to that content.
- Bulk review: filters "solo da fonti esterne", "ultimi 7 giorni", "mai usate" (never used), "usate spesso" (used often). Flooding attacks like FARMA show up as bursts, so a per-day sparkline of memory writes by source makes floods visible.

### Gaps
- I found no published UI study measuring whether provenance badges reduce poisoning acceptance by users.
- I did not read the OWASP primary documents themselves.

## Explainability ("why does the assistant remember this?", provenance chains, confidence)

### Takeaway
Microsoft's HAX guidelines (CHI 2019, 18 guidelines validated with 49 practitioners on 20 products) are the standard frame. For memory, apply four of them: "make clear why the system did what it did", "support efficient correction/dismissal", "provide global controls" and "notify users about changes". The concrete pattern is a "Perché lo ricordo?" (why do I remember this?) panel. It shows the source turns as verbatim, sealed quotes, the derivation, the trust tier, last use, and one-click correct, hide or forget.

### Cited Findings
- 18 guidelines in 4 phases (initially, during interaction, when wrong, over time). Validated by a study with 49 design practitioners testing 20 AI products — [Microsoft Research, Guidelines for Human-AI Interaction](https://www.microsoft.com/en-us/research/publication/guidelines-for-human-ai-interaction/); [HAX Toolkit](https://www.microsoft.com/en-us/haxtoolkit/ai-guidelines/).
- Guideline titles relevant here [ref, not re-fetched; the fetched pages did not list titles] — [Amershi et al., CHI 2019 PDF](https://www.microsoft.com/en-us/research/uploads/prod/2019/01/Guidelines-for-Human-AI-Interaction-camera-ready.pdf); [HAX Design Library](https://www.microsoft.com/en-us/haxtoolkit/library/):
  - G2 "Make clear how well the system can do what it can do"
  - G9 "Support efficient correction"
  - G11 "Make clear why the system did what it did"
  - G12 "Remember recent interactions"
  - G14 "Update and adapt cautiously"
  - G16 "Convey the consequences of user actions"
  - G17 "Provide global controls"
  - G18 "Notify users about changes"
- Google PAIR Guidebook chapters "Explainability + Trust" and "Data Collection + Evaluation" recommend calibrating trust rather than maximizing it, and showing confidence only when it is actionable — [PAIR Guidebook](https://pair.withgoogle.com/guidebook/) [ref, not re-fetched].

### Inferences
- "Perché lo ricordo?" panel per memory:
  - (1) Claim text.
  - (2) Origin chain: sealed source turn(s) with timestamps and seal chips, then extraction step (model and version, date), then any merges or updates (versioned history, never overwritten).
  - (3) Trust tier, with the reason for the tier.
  - (4) Confidence, as verbal tiers ("certa / probabile / incerta"), not raw percentages (PAIR's actionable-confidence advice).
  - (5) Usage: "usata in 7 risposte, l'ultima il 29 ottobre", with links.
  - (6) Actions: Correggi, Nascondi, Dimentica, Segnala come falsa (correct, hide, forget, flag as false). Each action shows its consequence first (G16): "l'assistente non la userà più; il messaggio originale resta sigillato" (the assistant will stop using it; the original message stays sealed).
- Reverse explainability: on any assistant answer, a "memorie usate" (memories used) disclosure lists the memories retrieved, with provenance. This links answers to memory, the place poisoning shows its effect.
- Global controls (G17): pause memory writing, "solo conferma manuale" (manual confirmation only), and per-source trust policy (for example "never remember from web").
- Change notification (G18): a daily digest or a "memoria aggiornata" status message for each new or changed memory. Diff view for edits.

### Gaps
- I did not re-read the HAX paper or the PAIR guidebook in this session. The guideline titles come from the canonical source, and the exact wording should be checked against the PDF.
- NN/g articles on explainable AI and trust were not retrieved, so I cannot cite NN/g findings.
- I found no study specific to explaining long-term memory provenance to end users.
