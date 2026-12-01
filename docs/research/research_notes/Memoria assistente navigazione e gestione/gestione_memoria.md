# Gestione della memoria a lungo termine dell'assistente (owner management: view / edit / confirm / reject / forget, provenance, versions, undo)

Research date: 2026-10-31. Scope: 2023-2026. Single owner, local-first .NET 10 + SQLite, verbatim archive never deleted or modified.
Source note: items marked **[PK]** come from prior knowledge of a canonical page that could not be re-fetched this session (several vendor help pages returned HTTP 403). The report writer should treat them as likely correct but unverified, and where possible cite the URL as "canonical page" and not quote it.

## 1. How leading products let users manage AI memory (UX)

### Takeaway
Every major product has converged on the same baseline: an item list or topic list of memories that can be read, edited or deleted, plus a pause control, a per-chat "no memory" mode and project-scoped memory. Only ChatGPT (from October 2025) adds version history with restore by date and automatic prioritization. No consumer product links each memory to the exact source messages, and none offers an approval inbox: memories are written unilaterally and corrected afterwards. Developer frameworks (Mem0, Zep/Graphiti) go further on traceability, with an event history and bitemporal invalidation instead of deletion.

### Cited Findings
**ChatGPT (OpenAI)**
- There are two layers. "Saved memories" are details the user explicitly asked to keep. "Reference chat history" draws on past conversations. The user can turn on one, both or neither, and turning off saved memories also turns off chat-history reference. — [OpenAI Memory FAQ (search snippet)](https://help.openai.com/en/articles/8590148-memory-faq)
- Deleting a saved memory does not remove mentions in past chats. To remove it fully, the user must delete the memory in "Manage memories" and also delete the chat where it came from. Deleted saved memories may be logged for up to 30 days for safety and debugging. — [OpenAI Memory FAQ](https://help.openai.com/en/articles/8590148-memory-faq)
- Turning saved memory off deletes nothing that is already stored. Turning off chat-history reference deletes what was learned from past chats within 30 days. Temporary Chats neither use nor create memories. — [OpenAI Memory FAQ](https://help.openai.com/en/articles/8590148-memory-faq)
- The newer memory system shows a "memory summary" of what ChatGPT remembers. OpenAI states the summary "will not include everything that ChatGPT remembers" from chats, which is an explicit transparency gap. — [OpenAI Memory FAQ (newer version, search snippet)](https://help.openai.com/en/articles/8590148-memory-and-newer-features-)
- On 2025-10-15 OpenAI shipped automatic memory management for Plus and Pro on web. Relevant memories stay "top of mind" and less important ones move "to the background", ranked by recency and how often a topic recurs. Users can see which memories are top of mind, prioritize or deprioritize any memory, or switch the feature off. The memory cap is unchanged; the feature only avoids the "memory full" state. — [devicebase release-note mirror](https://devicebase.net/en/openai-chatgpt/updates/chatgpt-can-now-automatically-manage-saved-memories/7ws); [Tibor Blaho on X](https://x.com/btibor91/status/1978561782596657152); [TestingCatalog](https://www.testingcatalog.com/openai-prepares-automatic-memory-management-for-chatgpt/); [threadrecall on the cap](https://threadrecall.ai/insights/chatgpt-memory-full/)
- On some plans, saved-memory controls now include search, sorting, automatic prioritization and **version history**, and users can view earlier versions of saved memories and restore them by date. — [OpenAI "Memory in ChatGPT" (search snippet; page returned 403 on fetch)](https://help.openai.com/en/articles/8590148-memory-in-chatgpt)
- Conflict: one secondary article says memories are kept "without storage limits". Other sources say the cap remains, so that claim is unreliable. — [aiseotoolshub](https://aiseotoolshub.com/news/chatgpt-auto-memory-saved-feature/) vs [threadrecall](https://threadrecall.ai/insights/chatgpt-memory-full/)
- **[PK]** Memory launched on 2024-02-13. It shows an inline "Memory updated" notice in the chat when a memory is written, and the notice links to Manage memories. "Reference chat history" was added on 2025-04-10 for Plus and Pro, and a lighter version reached free users in June 2025. Projects gained a "project-only memory" option in August 2025. — [OpenAI blog "Memory and new controls for ChatGPT"](https://openai.com/index/memory-and-new-controls-for-chatgpt/)

**Claude (Anthropic)**
- Current experience: memory is saved as individual **topics** during chats, not as an end-of-conversation summary. Claude saves on its own or when asked. Memory is on by default for Free, Pro, Max and Ultra. On Team and Enterprise it is off per member until enabled. — [Claude Help "How does Claude's memory work"](https://support.claude.com/en/articles/11817273)
- To manage it, the user goes to Settings > Your Claude > Manage "Your memory", which lists topics. Each topic can be read, edited or deleted, and edits apply to all future conversations. The user can also say "remember / change / forget X" in chat. — [Claude Help](https://support.claude.com/en/articles/11817273)
- Pause keeps memory but neither uses it nor creates new entries, and chats held while paused are not added later. **Reset permanently deletes all memories, including project memories, and cannot be undone.** A per-chat memory-off switch (in the "+" menu) must be set before the first message and cannot be changed afterwards; such chats are marked with a crossed-out memory icon. Incognito chats (ghost icon) are kept neither in memory nor in history. — [Claude Help](https://support.claude.com/en/articles/11817273)
- Each project has its own memory. A project chat uses project memory plus account memory from non-project chats, but never another project's memory. "Use account memory" can be turned off per project. — [Claude Help](https://support.claude.com/en/articles/11817273)
- Sensitive topics (health, ethnicity, religion, politics, gender identity) are excluded by default and are opt-in, with a notice shown on each save. Government IDs, criminal history, financial account numbers and immigration status are never saved, even on request. — [Claude Help](https://support.claude.com/en/articles/11817273)
- **Deleting a conversation does not remove memory entries generated from it; they must be deleted individually** (the same decoupling as ChatGPT). Past-chat search shows its results as tool calls with citations linking back to the source chats. Memory is included in data exports, and import/export between assistants is experimental. Owner changes to org-level settings are logged, but individual memory edits are not. — [Claude Help](https://support.claude.com/en/articles/11817273)
- Legacy memory, still used by a few Team and Enterprise organizations, is a single **memory summary** regenerated every 24 hours. Edits made in chat apply immediately. — [Claude Help](https://support.claude.com/en/articles/11817273)
- **[PK]** Timeline: past-chat search shipped in August 2025. Memory with an editable summary, per-project memory and incognito reached Team and Enterprise on 2025-09-11 and was extended to Pro and Max in October 2025. — [Anthropic "Bringing memory to Claude"](https://www.anthropic.com/news/memory); [VentureBeat](https://venturebeat.com/ai/anthropic-adds-memory-to-claude-team-and-enterprise-incognito-for-all)

**Gemini (Google)**
- Gemini has two layers. "Memory", which learns from past chats, requires Keep Activity to be on. "Saved info", the manual list, is now called "Instructions for Gemini" in some locales. Users can ask Gemini whether it used past chats, edit or delete saved entries, and delete individual chats from Gemini Apps Activity; deleted chats stop influencing answers "after a short delay". A March 2026 rename of past chats to "memory" and a memory import from other AI apps are reported by third parties only. — [memoryplugin blog](https://blog.memoryplugin.com/how-gemini-memory-works/); [ai-toolbox 2026](https://www.ai-toolbox.co/gemini-management-and-productivity/gemini-memory-saved-info-2026) (secondary; menu names are in flux)

**Microsoft Copilot**
- Consumer Copilot memory was announced in April 2025. It has a dashboard to view, edit or delete what is stored, and memory can be turned off under Personalization. — [GeekWire 2025](https://www.geekwire.com/2025/microsoft-gives-copilot-its-own-memory-in-new-push-to-personalize-its-ai-assistant/); [Redmond Mag](https://redmondmag.com/articles/2025/04/04/microsoft-unveils-new-ai-features-to-personalize-copilot-experience.aspx)
- For Microsoft 365 Copilot, message-center notice MC1158329 covers chat-history-based personalization with improved controls for "Saved Memory". The user toggle is sticky ("if Memory is toggled off, it will remain off"), and admins control it per tenant through Graph Enhanced Personalization. Dates moved repeatedly: preview in November 2025, GA in January 2026, with a further update in June 2026. — [mc.merill.net MC1158329](https://mc.merill.net/message/MC1158329)

**Apple Intelligence**
- No reliable source found this session on a user-facing memory-management UI. See Gaps.

**Developer and agent-memory frameworks**
- **Zep / Graphiti**: each fact (edge) carries four timestamps. `created_at` is when Zep created the edge, `valid_at` and `invalid_at` are when the fact is *inferred* to have started and stopped being true, and `expired_at` is when Zep marked it invalidated. Zep states that valid_at and invalid_at are inferred bounds and do not prove truth. Contradicting data invalidates the old edge instead of deleting it, which enables point-in-time queries. Facts are extracted from one or more **episodes**, and episodes are the provenance unit. An episode's `reference_time` anchors relative dates ("one week ago"). — [Zep Help "Facts"](https://help.getzep.com/facts); [Graphiti temporal model](https://mintlify.com/getzep/graphiti/concepts/temporal-model); paper "Zep: A Temporal Knowledge Graph Architecture for Agent Memory" [PK: arXiv 2501.13956, January 2025](https://arxiv.org/abs/2501.13956)
- **Mem0**: `update` overwrites the stored value and adjusts indexes. `batch_update` edits up to 1000 memories at once. Content is optional, so an update can change only metadata or an **expiration date**. "Immutable" memories cannot be updated, only deleted and re-added. — [Mem0 docs: update](https://docs.mem0.ai/core-concepts/memory-operations/update)
- **[PK]** Mem0 OSS also keeps a SQLite `history` table, and `memory.history(memory_id)` returns events (ADD/UPDATE/DELETE) with `old_memory` and `new_memory`. The Mem0 paper (April 2025) describes an LLM that chooses ADD/UPDATE/DELETE/NOOP per candidate fact. — [Mem0 GitHub](https://github.com/mem0ai/mem0); [arXiv 2504.19413](https://arxiv.org/abs/2504.19413) (not re-verified this session)
- **OpenMemory (Mem0, local MCP server, 2025)**: a local dashboard at localhost:3000 lets the user browse, add and delete memories and see client connection status. Vendor posts claim per-memory archive, pause, resume and delete, per-app access revoke, and audit logs of every read and write. Mem0's own product page lists granular per-client access and expiry as an "upcoming feature", so these claims conflict. — [Mem0 blog](https://mem0.ai/blog/how-to-make-your-clients-more-context-aware-with-openmemory-mcp); [OpenMemory page](https://mem0.ai/openmemory-mcp); [docs](https://docs.mem0.ai/openmemory)
- **Letta (MemGPT)**: core memory is made of labeled **blocks** (label, description, value) with character limits. Blocks stay pinned in context, the agent can edit them, and the owner can edit them in the ADE core-memory editor or through the API. Read-only blocks and attach/detach are available as governance controls. Guidance is under about 50k characters per block and fewer than 20 blocks. When context fills, old messages are evicted to external storage and are "not deleted", so the agent can still reach them through tools. The Context Window Viewer shows exactly what is in the prompt, including token counts. — [Letta ADE context window viewer](https://docs.letta.com/guides/ade/context-window-viewer); [ADE usage](https://docs.letta.com/guides/ade/usage); [vectorize comparison (secondary)](https://vectorize.io/articles/mem0-vs-letta)
- **LangMem, Supermemory, Cognee**: not covered with sources this session (see Gaps). [PK] LangMem (LangChain, February 2025) offers a "memory manager" that extracts, updates and consolidates memories in the background.

### Inferences
- Industry pattern: memory is written first and corrected later, with no approval step. Correction is item-level edit or delete, and deletion is decoupled from the source chat in both directions (deleting a chat keeps the memory; deleting a memory keeps the chat). For an owner who never deletes the archive this decoupling is the right default. It must, however, be **explicit in the UI**: "this memory came from these 3 messages; hiding the memory does not touch them".
- ChatGPT's version history plus "top of mind" ranking is the state of the art among consumer products. Claude's irreversible "Reset" and Claude's unlogged individual edits are anti-patterns for this project.
- Letta's Context Window Viewer, which shows exactly what memory entered the prompt, is the best answer to the research complaint that "users don't know how memory affects outputs" (section 2). A "why did the assistant say this → memories used" view is worth copying.
- Zep's four timestamps are the most mature model of "a fact stops being true without being deleted".

### Gaps
- OpenAI's help pages returned 403. Exact wording of version history (retention depth, granularity) and of project-only memory was not fetched.
- Apple Intelligence memory management: no source found. Apple's on-device personal context, as of 2025-2026, appears not to expose an editable memory list, but this is unverified.
- Mem0 `history()` schema, LangMem, Supermemory and Cognee UI or data model: not verified this session.
- Letta: no source found on block version history or revert in the ADE.

## 2. User studies 2023-2026: control, transparency, trust, complaints

### Takeaway
Empirical work from 2025-2026 consistently finds that memories are mostly created unilaterally by the system (96% in one dataset of 2,050 ChatGPT memories). Users are often surprised negatively when they see what was stored, and they want visibility, control and an explanation of how memory shapes answers. Stored memories are mostly faithful (about 84% grounded in what users said) but often contain psychological inferences (about 52%) and personal data (about 28%).

### Cited Findings
- **"The Algorithmic Self-Portrait: Deconstructing Memory in ChatGPT"** (Dash et al., WWW 2026; arXiv 2602.01450, February 2026) analyzed 2,050 memory entries from 80 users. Only 4% (84) were user-initiated and **96% were unilaterally triggered by ChatGPT**, which the authors read as the system holding "superior agency" over memory. About 28% contain personal data, about 52% contain psychological insights about the user, and about 84% are grounded in what the user actually said. — [arXiv 2602.01450](https://arxiv.org/abs/2602.01450v2); [ACM DOI](https://dl.acm.org/doi/10.1145/3774904.3792671); [camera-ready PDF](https://informatik.rub.de/aisoc/assets/papers/ChatGPT_Memories_WWW_26_CR.pdf)
- **"Relational Gains, Privacy Strains: Exploring Users' Perceptions and Experiences with ChatGPT's Memory Feature"** (CHI 2026, interviews with 20 users) found that users see ChatGPT's memory as machine-like: unforgetting, detailed, accurate and unemotional. **Most participants experienced negative expectancy violations on seeing what ChatGPT remembered.** Participants expressed a strong need for greater visibility, accessibility, transparency and user control, including over *how memories shape responses*. — [ACM DOI 10.1145/3772318.3791635](https://dl.acm.org/doi/full/10.1145/3772318.3791635); [ResearchGate](https://www.researchgate.net/publication/403760500_Relational_Gains_Privacy_Strains_Exploring_Users'_Perceptions_and_Experiences_with_ChatGPT's_Memory_Feature) (findings taken from the abstract and headings; full text not read)
- **"Users' Expectations and Practices with Agent Memory"** (CHI EA 2025) found that users have an incomplete understanding of what is stored and how it affects outputs, and want greater transparency of what the system remembers. — [ACM DOI 10.1145/3706599.3720158](https://dl.acm.org/doi/10.1145/3706599.3720158)
- A study of software developers (2026) found that, once aware of memory, some would use temporary chats or disable memory for some tasks, and they preferred project-scoped memory over personal memory. — [arXiv 2607.07480 "Biased or Personalized?"](https://arxiv.org/pdf/2607.07480) (from the search summary; not read in full)
- Product responses to complaints: OpenAI's prioritization targets "memory full" and stale or irrelevant memories ([devicebase](https://devicebase.net/en/openai-chatgpt/updates/chatgpt-can-now-automatically-manage-saved-memories/7ws)). Claude's default exclusion of sensitive topics, and its notice on each sensitive save, targets "creepiness" ([Claude Help](https://support.claude.com/en/articles/11817273)). OpenAI's admission that the summary "will not include everything" shows the transparency gap persists ([OpenAI FAQ snippet](https://help.openai.com/en/articles/8590148-memory-and-newer-features-)).

### Inferences
- The 96% figure is the key argument for an approval inbox. If the system proposes nearly every memory, letting the owner confirm or reject proposals restores agency, and the 84% grounding rate means most proposals will be quick to approve when shown next to their source quote.
- The 52% "psychological insight" share means inferred memories ("the owner tends to…") should be a distinct, visually marked kind (inferred vs stated) and should never be silently promoted.
- "Negative expectancy violation on seeing memories" argues for **notice at creation time** (as with "Memory updated") rather than discovery later in a settings page.
- Stale facts call for explicit validity (valid_from / valid_to) instead of edits that overwrite history.

### Gaps
- No quantitative study found on approval inboxes for AI memory, or on approval-fatigue thresholds specific to memory.
- No direct user-study evidence on version history or undo for AI memory, a feature that only ChatGPT ships since October 2025.

## 3. Proposal / approval inbox patterns and avoiding approval fatigue (no daily cap)

### Takeaway
No major product ships a memory-approval inbox, so this is design territory with no product precedent. The closest analogues are ChatGPT's inline "Memory updated" notice with a link to manage it, Claude's per-save notice for sensitive topics, and Mem0's ADD/UPDATE/DELETE/NOOP operations, which map one-to-one onto "proposed diffs". Without a daily cap, fatigue is controlled by triaging what reaches the inbox, not by limiting its volume. That means auto-accepting low-risk proposals while keeping them reversible, grouping proposals, using a diff view, ranking, keyboard triage, and expiring stale proposals into a recoverable "expired" state, never into deletion.

### Cited Findings
- Inline notice at write time: Claude shows a notice on every sensitive-topic save, and declining it removes the item. — [Claude Help](https://support.claude.com/en/articles/11817273). [PK] ChatGPT shows "Memory updated" inline, linking to manage. — [OpenAI blog](https://openai.com/index/memory-and-new-controls-for-chatgpt/)
- Ranking signal precedent: ChatGPT ranks memories by recency and recurrence, and lets the user pin (prioritize) or deprioritize. — [Tibor Blaho](https://x.com/btibor91/status/1978561782596657152); [devicebase](https://devicebase.net/en/openai-chatgpt/updates/chatgpt-can-now-automatically-manage-saved-memories/7ws)
- Operation taxonomy for proposals: [PK] the Mem0 pipeline decides ADD / UPDATE / DELETE / NOOP against existing memories. — [arXiv 2504.19413](https://arxiv.org/abs/2504.19413). Zep invalidates contradicted facts instead of deleting them. — [Zep Help](https://help.getzep.com/facts)
- Expiry as a first-class field: Mem0 updates can set an expiration date, and OpenMemory's roadmap lists "when it expires". — [Mem0 docs](https://docs.mem0.ai/core-concepts/memory-operations/update); [OpenMemory](https://mem0.ai/openmemory-mcp)
- Explanation and provenance precedent: Claude's past-chat search shows tool calls with citations linking to source chats. — [Claude Help](https://support.claude.com/en/articles/11817273)

### Inferences (design recommendations; no product evidence)
- **Risk-tiered routing, not a cap.**
  - Tier A (auto-apply plus notice, reversible): stated facts grounded verbatim in the owner's own words, low sensitivity, and no conflict with existing memory.
  - Tier B (inbox): inferred or psychological items, UPDATE or invalidation of an existing item, anything that conflicts, and sensitive categories.
  - Tier C (never auto): items about third parties, credentials and secrets.
  - Rationale: the 84% grounding rate ([arXiv 2602.01450](https://arxiv.org/abs/2602.01450v2)) suggests most proposals are low-risk, so the inbox carries only the contested minority.
- **Grouping**: cluster proposals by session, by topic or entity ("3 proposals about project X") and by operation, with one-click "approve group" and per-item override.
- **Diff card per proposal**:
  - an UPDATE shows the old text struck through and the new text inserted;
  - an invalidation shows "valid until <date> because <quote>";
  - every card shows a "why proposed" line (model rationale plus the 1-3 source messages quoted with timestamp links) and a confidence and kind badge (stated vs inferred).
- **Email-style keyboard triage**: j/k to move, a approve, r reject, e edit-then-approve, s snooze, x select, Shift+A approve selection, u undo the last action. Show an "undo" toast after every action instead of a confirm dialog. The toast-undo pattern comes from Gmail "Undo send" [PK].
- **Ordering**: conflicts first, then sensitive, then high-impact (items that would enter the always-in-prompt core), then by age.
- **Expiry of unapproved proposals**: after N days a proposal moves to "Expired (not applied)". It is retrievable and searchable but never auto-applied and never deleted. A rejection is remembered so the same proposal is not re-proposed (a negative memory or suppression rule tied to the source span).
- **Fatigue telemetry, local only**: measure the approve rate per tier. If Tier B approval exceeds about 95% for a category, offer to promote that category to Tier A. This is a reversible owner decision, not a silent change.

### Gaps
- No peer-reviewed source found this session on alert or approval fatigue thresholds for AI memory. The general alert-fatigue literature (clinical decision support, security operations) was not fetched.
- No source verified for Superhuman or Gmail keyboard-triage specifics.

## 4. Data model: traceable and reversible edits without deleting the source archive

### Takeaway
The robust pattern combines four pieces:
- an immutable, append-only archive (messages);
- an append-only **event log** of memory operations (event sourcing), which is the single source of truth for history and undo;
- **bitemporal** columns on memory items: valid time (when the fact holds in the owner's life) and transaction or system time (when the assistant believed it);
- **provenance links** from each memory version to exact message spans, modeled on W3C PROV-O.

"Forgetting" becomes a state change (hidden, invalidated or superseded) with a tombstone event, never a physical delete. A CRDT is not warranted for a single-user, single-writer local SQLite app. Event log plus snapshots gives undo and history at a fraction of the complexity, and a CRDT becomes relevant only for multi-device offline concurrent editing.

### Cited Findings
- Fowler's bitemporal history separates **actual history** (what happened in the world, which can be revised retroactively) from **record history** (what the system knew and when, which is append-only). He warns that bitemporality adds complexity and should be used only where needed. — [Martin Fowler, Bitemporal History](https://www.martinfowler.com/articles/bitemporal-history.html)
- XTDB, formerly Crux and renamed in September 2021, is a bitemporal database. JUXT calls bitemporality "more than a design pattern" for auditability. — [JUXT blog](https://juxt.pro/blog/bitemporality-more-than-a-design-pattern). [PK] XTDB 2.x exposes `_valid_from`/`_valid_to` and `_system_from`/`_system_to` on every row, and `ERASE` for true hard deletion when legally required.
- Zep and Graphiti apply bitemporality to agent memory: `valid_at`/`invalid_at` (world) and `created_at`/`expired_at` (system). Contradiction sets invalid_at and expired_at instead of deleting the edge, and point-in-time retrieval filters on these columns. — [Zep Help](https://help.getzep.com/facts); [Graphiti temporal model](https://mintlify.com/getzep/graphiti/concepts/temporal-model)
- [PK] SQL:2011 defines system-versioned tables (`PERIOD FOR SYSTEM_TIME`) and application-time periods. SQL Server, MariaDB and Db2 implement them, but **SQLite has no native temporal tables**, so the pattern must be built with explicit columns and triggers or done in the application layer. — [Microsoft Learn: temporal tables](https://learn.microsoft.com/en-us/sql/relational-databases/tables/temporal-tables)
- [PK] Event sourcing: every change is stored as an event, and current state is a projection. This enables a complete audit log, rebuild, temporal query and "retroactive event" correction. — [Martin Fowler, Event Sourcing](https://martinfowler.com/eaaDev/EventSourcing.html)
- [PK] W3C PROV-O (Recommendation, 2013-04-30) is built on Entity, Activity and Agent, with relations `wasGeneratedBy`, `wasDerivedFrom`, `wasRevisionOf`, `wasAttributedTo`, `wasInvalidatedBy` and `used`. These map directly to "memory version v3 wasRevisionOf v2, wasDerivedFrom message span m123[40:118], wasGeneratedBy extraction-activity (model X, prompt hash), wasAttributedTo owner|assistant". — [W3C PROV-O](https://www.w3.org/TR/prov-o/)
- Letta evicts context to external storage without deletion, an "archive, not delete" precedent. — [Letta docs](https://docs.letta.com/guides/ade/context-window-viewer)
- Version-history UI precedent: ChatGPT lets users view saved-memory history and restore by date. — [OpenAI help snippet](https://help.openai.com/en/articles/8590148-memory-in-chatgpt). [PK] Google Docs offers version history with named versions and a diff highlight. Notion page history is tier-limited (about 7, 30 or 90 days, or unlimited on Enterprise).
- Local-first: the term was coined by Ink & Switch, a 2019 paper presented at Onward!. Automerge is a CRDT designed to merge edits made on different devices without a central server, aimed at concurrent multi-user or multi-device collaboration. Automerge 3 is described as an architectural overhaul that improves performance. Ink & Switch's Patchwork notebook explores history and diffs on Automerge. — [Wikipedia: Local-first software](https://en.wikipedia.org/wiki/Local-first_software); [automerge.org](https://automerge.org/); [Automerge 2.0](https://automerge.org/blog/automerge-2/); [Ink & Switch dispatch](https://www.inkandswitch.com/newsletter/dispatch-012/); [Patchwork 08: history and diffs](https://inkandswitch.com/patchwork/notebook/08); [PK essay](https://www.inkandswitch.com/local-first/)

### Inferences (recommended model for .NET 10 + SQLite)
- **Layer 0, Archive (immutable).**
  - Tables: `archive_message(id, conv_id, ts, author, text, sha256)`, and nothing beyond that.
  - Enforcement: `BEFORE UPDATE`/`BEFORE DELETE` triggers that `RAISE(ABORT)`; optionally open the archive DB file read-only (`Mode=ReadOnly`) from the memory service; and a periodic hash-chain check (each row stores the hash of the previous row) to detect tampering.
- **Layer 0b, Archive overlay (owner-editable, reversible).** `archive_annotation(id, message_id, span_start, span_end, kind{note,tag,star,hide_from_search}, value, created_at, retracted_at NULL)`. Hiding from search is an overlay row, not a mutation, and "unhide" sets `retracted_at`. Search queries `LEFT JOIN` the overlay. The archive bytes never change.
- **Layer 1, Memory event log (append-only, source of truth).** `memory_event(seq INTEGER PK, event_id GUID, item_id, op{propose,approve,reject,edit,invalidate,hide,unhide,restore,expire,merge,split}, actor{owner,assistant,system}, payload_json, reason, sources_json, model_id, prompt_hash, recorded_at, causation_id, undo_of NULL)`. Undo is a new event with `undo_of = seq`, never a row removal.
- **Layer 2, Projection (rebuildable).**
  - `memory_item_version(item_id, version, kind{fact,preference,decision}, text, status{proposed,active,rejected,hidden,invalidated,expired}, valid_from, valid_to, sys_from, sys_to, confidence, stated|inferred)`.
  - "Current" means `sys_to IS NULL`. The projection can be dropped and rebuilt from the log; that is the test of correctness.
- **Provenance join (PROV-shaped).** `memory_source(item_id, version, message_id, span_start, span_end, quote_sha256, relation{derivedFrom,contradictedBy,confirmedBy})`. Storing the quote hash lets the UI prove the span still matches the immutable archive.
- **Undo/redo.**
  - Session undo stack: an in-memory list of the event seqs written in this session, so Ctrl+Z emits the compensating event.
  - Durable "restore to version N or to date D": emit a `restore` event carrying the old version's payload.
  - Both remain visible in history ("restored v2 on 2026-10-31 by owner").
- **Forget = hide.** A `hide` status removes the item from retrieval and from the prompt but keeps all versions and sources. The UI states plainly: "Hidden: the assistant no longer uses this. The original messages in the archive are unchanged. [Unhide]".
- **CRDT not warranted.** There is one writer (the owner plus one local assistant process) and SQLite gives serializable transactions. If multi-device sync (for example, the Android companion) arrives later, the append-only event log is already a natural sync unit: events have GUIDs and merge as a set union, with deterministic ordering by (recorded_at, device_id, seq). That is a CRDT-like grow-only set without a CRDT library. Automerge or Loro become worth evaluating only for concurrent rich-text editing of the same memory item on two offline devices.

### Gaps
- No benchmark found for SQLite trigger-enforced immutability or hash chains at archive scale (millions of messages).
- Automerge 3 and Loro performance or memory figures were not verified this session.
- No source verified that Google Docs or Notion history limits are current as of 2026.

## 5. Undoable forgetting, legal and ethical notes, honest presentation of "hidden, not deleted"

### Takeaway
Vendors offer either irreversible deletion (Claude "Reset", ChatGPT's 30-day purge after deletion) or nothing in between. For a single owner who is also the data subject and the controller of a purely personal local app, a never-delete archive with reversible hiding is legitimate, provided the UI never calls "hide" "delete". Third parties named in the archive are the real ethical edge case.

### Cited Findings
- Claude's "Reset memory permanently deletes all memories … cannot be undone". Turning memory off for an organization "immediately deletes all members' memory". — [Claude Help](https://support.claude.com/en/articles/11817273)
- ChatGPT: deleted saved memories may be retained in logs for up to 30 days, and chat-history-derived data is deleted within 30 days of turning the feature off. Deleting a memory does not delete the source chat. — [OpenAI Memory FAQ](https://help.openai.com/en/articles/8590148-memory-faq)
- Zep: valid and invalid bounds are inferences, not truth claims, so the UI must not present inferred validity as fact. — [Zep Help](https://help.getzep.com/facts)
- [PK] GDPR Art. 17 gives a data subject the right to erasure from a *controller*. Art. 2(2)(c) excludes processing "by a natural person in the course of a purely personal or household activity" from the GDPR's scope. — [GDPR Art. 17](https://gdpr-info.eu/art-17-gdpr/); [GDPR Art. 2](https://gdpr-info.eu/art-2-gdpr/)
- [PK] XTDB provides `ERASE` as a deliberate escape hatch for legally mandated hard deletion in an otherwise immutable bitemporal store. — [XTDB docs](https://docs.xtdb.com/)

### Inferences
- **Legal**: the owner is the data subject *and* the person processing the data in a household context (Art. 2(2)(c)), so Art. 17 does not constrain the owner's own choice to never delete. If the assistant ever syncs to a cloud service or is used by others, that changes, and a vendor processor may then be a controller.
- **Third parties**: messages naming other people, for example family or colleagues, are still "never deleted" by owner policy. The design should allow `hide_from_search` and memory-level suppression of third-party facts, and should never promote a third-party fact to long-term memory automatically (Tier C above).
- **Break-glass, owner-only and outside the normal UI**: to stay honest, document a separate, deliberate procedure (for example a signed CLI command with a typed confirmation) for true redaction of an archive span, in case law or safety ever requires it. It is recorded as a tombstone event plus a hash of the removed content. This keeps "never deletes" as the default product promise without pretending erasure is impossible. Whether to build it at all is an owner decision.
- **Honest wording**:
  - Use "Nascondi" (hide) and "Non usare più" (stop using). Never use "Elimina" or "Dimentica" for reversible operations.
  - Every hidden item shows "nascosto il <date> — l'originale nell'archivio resta intatto — [Ripristina]".
  - A "Dimenticati" view lists everything hidden, invalidated or expired.
- **Restore window**: since nothing is physically deleted, the window is unlimited. A visible "Annulla" toast covers the first ~10 s, and version history covers the rest.

### Gaps
- No court or DPA guidance found on household-exemption scope for personal AI assistants (2023-2026).
- No user study found on how users interpret "hidden" vs "deleted" labels for AI memory.

## 6. Recommended design: the "gestione" part of the "Memoria" lens

### Takeaway
Two clearly separated surfaces over one append-only event log:
- **Archivio**: read-only verbatim messages with an owner overlay of note, tag, star and hide-from-search, all reversible.
- **Ricordi**: editable long-term items (fact, preference, decision), each with versions, bitemporal validity and provenance to exact message spans.

They are fed by a risk-tiered **Proposte** inbox triaged from the keyboard, with no daily cap, and backed by unlimited, visible undo.

### Cited Findings (precedents each element builds on)
- Item list with view, edit and delete, plus pause and per-project scope. — [Claude Help](https://support.claude.com/en/articles/11817273); [OpenAI FAQ](https://help.openai.com/en/articles/8590148-memory-faq)
- Version history with restore by date, plus prioritization (top of mind vs background). — [OpenAI help snippet](https://help.openai.com/en/articles/8590148-memory-in-chatgpt); [devicebase](https://devicebase.net/en/openai-chatgpt/updates/chatgpt-can-now-automatically-manage-saved-memories/7ws)
- Bitemporal invalidation instead of deletion, with episodes as provenance. — [Zep Help](https://help.getzep.com/facts)
- "What is in the prompt right now" viewer. — [Letta Context Window Viewer](https://docs.letta.com/guides/ade/context-window-viewer)
- User demand for visibility, control and an explanation of influence; 96% unilateral creation. — [CHI 2026](https://dl.acm.org/doi/full/10.1145/3772318.3791635); [WWW 2026](https://arxiv.org/abs/2602.01450v2)

### Inferences (the recommended design)
**Views**
1. **Proposte (inbox)**
   - Contents: Tier B and C proposals grouped by session and topic. Each card shows the operation (new / update / invalidate / merge), a diff (old struck through, new inserted), the kind (stated vs inferred), sensitivity, and "perché" (rationale plus the 1-3 verbatim source quotes, each linking to the message in the Archivio).
   - Keys: `j/k`, `a` approve, `r` reject (with optional "non riproporre"), `e` edit+approve, `s` snooze, `Shift+A` approve group, `u` undo.
   - Expiry: unapproved proposals expire after N days to "Scadute", which is recoverable. No daily cap; ordering is conflicts > sensitive > core-impact > age.
2. **Ricordi (long-term items)**
   - Default view: a filterable list (kind, topic or entity, status, "in uso adesso" = top of mind or pinned).
   - Per item: current text, validity ("vero dal… al…"), confidence, origin (owner / assistant-approved / auto), pin to core, and edit inline (edit creates a new version).
   - Item actions: "Non è più vero da…" (invalidate with a valid_to date, not a delete), "Nascondi" (out of retrieval), "Unisci" / "Dividi" (merge / split).
   - Per-item **Storia** tab: a version timeline with a word diff, the actor and reason per version, and "Ripristina questa versione".
   - Per-item **Fonti** tab: exact message spans highlighted inside their conversation context; a hash check badge shows "fonte verificata".
3. **Archivio (read-only)**
   - Verbatim messages, never editable.
   - Overlay actions: note, tag, star, "nascondi dalla ricerca" (reversible), plus a back-link "ricordi derivati da questo messaggio".
   - A persistent banner: "L'archivio non si modifica né si cancella."
4. **Dimenticati / Nascosti**: one place listing everything hidden, rejected, invalidated or expired, each with Ripristina.
5. **Perché ha risposto così**: for any assistant reply, the memory items that were in the prompt (Letta-style), with "non usare per questa risposta / mai più" shortcuts.
6. **Registro (audit)**: a raw event-log view, filterable by actor and operation. It is the honest proof that nothing was deleted.

**Data model (SQLite)**
- Immutable `archive_message` (UPDATE and DELETE triggers abort; hash chain).
- Reversible `archive_annotation` overlay.
- Append-only `memory_event` log (source of truth; undo = compensating event).
- Rebuildable `memory_item_version` projection with `valid_from/valid_to` (world) and `sys_from/sys_to` (belief).
- PROV-shaped `memory_source` links to message spans with quote hashes.
- `suppression_rule` table for rejected proposals.
- No CRDT now. Event GUIDs make a future multi-device merge a set union.

**Assistant behavior**
- Writes only `propose` events, plus `approve` for Tier A auto-applies, which are flagged "auto" and undoable.
- Never writes `hide` or `invalidate` without owner approval.
- Shows an inline "Ricordo proposto / salvato — [Annulla] [Vedi]" notice at creation time, to avoid later negative surprise.

**Phase 1 (declared minimal) vs full**
- Phase 1: event log, projection, sources, inbox with a/r/e/u, history with restore, and hide/unhide.
- Phase 2: bitemporal validity UI, grouping, "perché ha risposto così", suppression rules, tier auto-promotion suggestions.

### Gaps
- No empirical validation exists for the tier thresholds or the expiry window N; both should be measured locally after rollout.
- Whether the Android companion will need offline concurrent editing, which would reopen the CRDT question, is an owner product decision not covered by the sources.
