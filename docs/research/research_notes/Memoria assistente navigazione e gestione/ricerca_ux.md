# Search UX over a personal archive of AI conversations, actions and decisions (Memoria lens)

Scope note: 17 tool calls (search + fetch), 2026-10-31. Primary sources where available. Products marked "not verified" in Gaps were not checked this round and must not be cited from these notes.

## 1. How existing products present queries and results

### Takeaway
Two patterns dominate: (a) a classic keyword search box over titles and content with a flat list of chats (ChatGPT, Ctrl/Cmd+K), and (b) an "agentic recall" pattern where the assistant runs search as a visible tool call and answers with citations that link back to the original conversation (Claude, Slack AI). Local-first recorders (Screenpipe) add a timeline/DVR view and facet filters (app, window, URL, date range, content type) over SQLite FTS5.

### Cited Findings
- ChatGPT chat search: searches "all your past conversations based on keywords in the conversation title and content"; the help article says only exact matches are supported, so users should be specific. Opened from the sidebar magnifier or Ctrl+K / Cmd+K. Archived chats are searchable; deleted chats are removed from the index. — [OpenAI Help: How do I search my chat history](https://help.openai.com/en/articles/10056348-how-do-i-search-my-chat-history-in-chatgpt)
- Claude past-chat search: user triggers it in natural language ("What did we discuss about [topic]?", "continue where we left off"); implemented as RAG; searches "appear as tool calls during your conversations"; when Claude references past chats, "citations link back to the original conversations". Scope: all non-project chats, or only the current project's chats when inside a project. Incognito chats are excluded. A toggle "Search and reference chats" disables it. Deleting a chat is the way to keep it out of search. — [Claude Help Center 11817273](https://support.claude.com/en/articles/11817273-use-claudes-chat-search-and-memory-to-build-on-previous-context)
- The Claude help article does not document result limits, time windows or ranking. — same source
- I found no official documentation for the internal tool names `conversation_search` / `recent_chats`; the only page naming them was a user-made artifact. — [search result: claude.ai public artifact](https://claude.ai/public/artifacts/52effef9-9cc8-4515-8d27-3b2d5502c91f)
- Slack AI search answers: natural-language answers with citations to the source messages or files; hover over a citation for a preview, click to open the original message. Answers only use content the user can already access. — [Salesforce Trailhead: Get to know Slack AI](https://trailhead.salesforce.com/content/learn/modules/slack-ai/get-to-know-slack-ai); [Slack Help: Tips for working with AI in Slack](https://slack.com/help/articles/27918234552979-Tips-for-working-with-AI-in-Slack)
- Stanford IT guidance for Slack AI: always check the citations and confirm the source when it matters; two people asking the same question can get slightly different answers. — [Stanford UIT](https://uit.stanford.edu/news/reclaim-your-time-new-slack-ai-features-arrive-march-25)
- Slack classic search: clickable filters below the search categories (people, date range, hide apps/bots under "More filters"); modifiers mirror the filters, plus `has:star` and `has:reaction`. For too few results, Slack suggests making the term more general or trying related words. — [Slack blog: Shrinking the haystack](https://slack.com/blog/productivity/shrinking-the-haystack-how-to-narrow-search-results-in-slack)
- Slack operators `from:`, `in:`, `before:`, `after:` can be combined (third-party source). — [Temperstack](https://www.temperstack.com/learn/slack/advanced-search-modifiers/)
- Gmail operators: `newer_than:` / `older_than:` take relative periods (d/m/y, e.g. `newer_than:2d`, `older_than:6m`); `after:` / `before:` take YYYY/MM/DD; `has:attachment`; a space means AND, `OR` or `{}` means OR. These come from third-party guides, not Google's own page. — [Mailmeteor guide](https://mailmeteor.com/blog/gmail-search-operators); [Mailbird cheat sheet](https://www.getmailbird.com/gmail-search-operators-cheat-sheet-find-any-email-or-attachment-fast/)
- Screenpipe (local screen and audio recorder): a DVR-like timeline ("Scroll through your day like a DVR. Click any moment to see the full screenshot and extracted text"); captures pair the accessibility tree with a screenshot and fall back to OCR; keyword search uses SQLite FTS5. — [screenpipe GitHub](https://github.com/screenpipe/screenpipe)
- Screenpipe filters: app name, window title, browser URL, date range; content type ocr/audio/ui(accessibility)/input; local API on port 3030 with `content_type`, `limit` and a time range. These details come from a fork or third-party pages, so verify them. — [screenpipe fork](https://github.com/Jk2006k/screenpipe); [Skillselion page](https://skillselion.com/skills/different-ai/openwork-hub/screenpipe)
- Obsidian Omnisearch: BM25 ranking with fields weighted differently (filename, title, headings, body); fuzzy and partial matching that tolerates typos; highlighted matches; built on MiniSearch. These come from the 2022 README, so they may be out of date. — [Omnisearch mirror README](https://git.tannercollin.com/tanner/obsidian-tannersearch/src/commit/c78a717c832f60ce43bcdb29ffcdb1683a15d357)

### Inferences
- The two patterns complement each other: list mode for known-item re-finding (fast, deterministic, exact), and answer mode for "what did we decide about X" (synthesis). Claude and Slack both make the retrieval step visible (a tool call, or citations you can preview on hover). That visibility is the main trust mechanism: the user can check provenance in one click.
- ChatGPT's exact-match-only search shows how naive keyword search falls short. The planned hybrid of FTS5, trigram and vectors already goes past it. Trigram also covers the typo tolerance that Omnisearch users expect.
- Screenpipe shows that a local-first SQLite FTS5 tool can carry facets (source/app, type, time) plus a timeline. This is the closest analogue to the Ryzhuk architecture.

### Gaps
- Not verified this round, so do not cite from these notes: ChatGPT memory search/"reference chat history" UI, Gemini past-chat recall, Perplexity Library/Threads search, Notion AI Q&A citations, Glean answers and "no answer" behaviour (search returned nothing relevant), Raycast, macOS Spotlight, Readwise search, Rewind (product discontinued after the Limitless acquisition, also not verified here).
- Google's own Gmail operator page was not fetched. The operator semantics above come from secondary sources.

## 2. Natural-language date filters (Italian + English) and editable chips

### Takeaway
For .NET with Italian, Microsoft Recognizers-Text is the only mature in-process option: its DateTime recognizer is marked fully supported for Italian. A known JavaScript-package bug (Italian "domani mattina" returned nothing in v1.3.0) means the Italian resources must be tested in the .NET build before adoption. chrono-node also has an Italian locale, but it is JavaScript. Temporal filtering has measured value for memory retrieval: in LongMemEval, time-aware query expansion improved recall on temporal questions by 6.8 to 11.3%.

### Cited Findings
- The Recognizers-Text README support table marks DateTime (and subtypes) as fully supported (✓) for Italian, along with EN, ZH-CN, NL, FR, DE, JA, PT, ES, TR and HI. .NET is the primary platform and other platforms follow. The repository is not archived (175 open issues and 51 open PRs when fetched). — [microsoft/Recognizers-Text](https://github.com/microsoft/Recognizers-Text)
- Italian Number support arrived in .NET 1.2.2; Age, Temperature, Dimension and Currency in 1.2.3. — [Release dotnet-v1.2.3](https://github.com/microsoft/Recognizers-Text/releases/tag/dotnet-v1.2.3)
- GitHub issue: in the JavaScript package v1.3.0, Italian DateTime phrases such as "domani mattina" returned no results while English worked. The reporter suspected missing Italian resources. Fix status unconfirmed. — [Recognizers-Text issue #3098](https://github.com/microsoft/Recognizers-Text/issues/3098)
- chrono-node v2.9.0 ships an Italian locale module (casual/strict instances, `parse`, `parseDate`). Older README locale lists omit Italian. — [unpkg chrono-node@2.9.0 src/locales/it](https://app.unpkg.com/chrono-node@2.9.0/files/src/locales/it/index.ts); [npm chrono-node](https://npmjs.com/package/chrono-node)
- LongMemEval: time-aware query expansion (timestamps on facts plus narrowing the search range) improved recall for temporal-reasoning questions by 6.8 to 11.3% when a strong LLM did the expansion; time-agnostic memory designs do poorly on temporal reasoning. — [LongMemEval arXiv 2410.10813](https://arxiv.org/html/2410.10813v2)
- Gmail's relative (`newer_than:7d`) and absolute (`after:YYYY/MM/DD`) date operators are a widely understood typed form of the same filter. — [Mailmeteor guide](https://mailmeteor.com/blog/gmail-search-operators)
- Design-system guidance for chips: show applied filters near or above the results, make each one dismissable with a close control, keep labels short. — [Air France design system: Chip](https://design.airfrance.com/latest/components/global-components/chip/overview-Pebmqy1Y); [CMS Design System: Filter chip](https://design.cms.gov/components/filter-chip)

### Inferences
- Recommended pipeline: deterministic first. Recognizers-Text (it-IT and en-US, run both; Italian content mixes the two languages) extracts the time span, strips it from the query text, and turns it into an editable chip ("Periodo: 24–30 ott 2026 ✕"). The LLM is used only as a fallback for phrases the recognizer misses. This follows the owner rule of no AI for anything that can be automated, and makes the parsed result visible and correctable.
- The chip must show the resolved absolute range, not just the echoed phrase. "La settimana scorsa" can mean the last 7 days or the previous Monday to Sunday, and showing the resolved dates makes that ambiguity visible. Clicking the chip opens a date picker with presets (Oggi, Ieri, Ultimi 7 giorni, Questo mese, Intervallo...).
- Build a regression set of Italian phrases ("ieri", "l'altro ieri", "la settimana scorsa", "a ottobre", "lunedì scorso", "stamattina", "due giorni fa", "dal 3 al 10 ottobre") against the .NET package before committing to it, because of issue #3098.

### Gaps
- I did not confirm whether the .NET Italian DateTime resources fully cover these colloquial phrases, or the latest .NET NuGet version and date. The NuGet profile was not fetched: https://www.nuget.org/profiles/Recognizers.Text
- Duckling (Haskell, served over HTTP) was not checked for its current Italian coverage.
- No NN/g primary article on applied-filter chips was retrieved; only design-system pages and secondary write-ups.

## 3. Facets, operators, saved searches, latency targets

### Takeaway
The products that work well offer the same filter twice: as clickable facets and as typed operators (Slack, Gmail). Time and people are the strongest re-finding cues in the research. Latency targets follow Nielsen's limits: about 0.1 s for as-you-type feedback so it feels like direct manipulation, under 1 s to keep the flow of thought, and anything near 10 s needs progress and cancel (relevant to the reranker and answer mode).

### Cited Findings
- Stuff I've Seen (Dumais et al., SIGIR 2003): a unified index over everything the user has seen (email, web pages, documents, appointments); the interface uses rich contextual cues; "time and people" were important retrieval cues; users found things more easily and relied less on other search tools; deployed to more than 230 Microsoft employees; 2015 SIGIR Test of Time Award. — [Microsoft Research: Stuff I've Seen](https://www.microsoft.com/en-us/research/?p=145459); [paper PDF](https://www.cs.odu.edu/~sampath/courses/w17/cs599/papers/SISCore-SIGIR2003-Final.pdf); [Dumais presentation](https://www.cs.nuim.ie/~lkelly/DS2010/SusanDumaisPresentation.pdf)
- Slack: facet filters (people, date, channel) mirrored by `from:` / `in:` / `before:` / `after:` modifiers, plus `has:` modifiers. — [Slack blog](https://slack.com/blog/productivity/shrinking-the-haystack-how-to-narrow-search-results-in-slack)
- Screenpipe facets: app, window title, URL, date range, content type. — [screenpipe fork](https://github.com/Jk2006k/screenpipe)
- Nielsen response-time limits: 0.1 s feels like direct manipulation; 1 s keeps the flow of thought; 10 s is the limit of attention, and longer waits need a percent-done indicator and a way to interrupt. — [NN/g: The 3 Response Time Limits](https://www.nngroup.com/videos/3-response-time-limits-interaction-design/); [Nielsen: Time Scales of UX](https://jakobnielsenphd.substack.com/p/time-scale-ux)

### Inferences
- Facets for Memoria, ordered by the Stuff I've Seen evidence (time and people first): Periodo; Autore (owner / assistente / strumento); Tipo (messaggio / decisione / azione / file); Progetto; Sessione. Show counts per facet value and keep the result list from jumping while filters change.
- Operators (typed, Gmail/Slack style, accepted in Italian and English): `da:` / `from:` (author), `tipo:` / `type:`, `progetto:`, `sessione:`, `dopo:` / `prima:` (after/before), `"frase esatta"`, `-escludi`. Typed operators turn into chips, so the typed and clickable forms are the same state.
- Latency budget: FTS5 and trigram results as you type in under 100 ms (debounce about 150 ms); vectors merged with RRF and shown on settle in under 1 s; the local reranker runs asynchronously and reorders with a subtle animation, or only on Enter. Answer mode (LLM synthesis) streams and has a Stop button.
- Saved searches: a saved query is just a serialized query plus chips. A pinned "Decisioni di questa settimana" and similar views are cheap to offer.

### Gaps
- No measured latency targets specific to search-as-you-type in personal search were found beyond Nielsen's general limits.
- No sources were retrieved on saved-search adoption rates.

## 4. Results presentation, answer + citations vs list, honesty when nothing is found

### Takeaway
Citation-backed answers with one-click jump to the source (Claude, Slack) are the current norm, but even vendors' institutional users advise checking the citations, so the source must be one hover or click away. Abstention ("I don't know / not found") is a first-class measured ability in LongMemEval, and commercial assistants lose about 30% accuracy on long chat histories. A "non trovato" state is therefore a correctness requirement, not just politeness.

### Cited Findings
- Claude shows retrieval as a visible tool call and cites the original chats with links. — [Claude Help Center](https://support.claude.com/en/articles/11817273-use-claudes-chat-search-and-memory-to-build-on-previous-context)
- Slack: bracketed, numbered citations; hover shows a preview, click opens the exact message or file. — [Trailhead](https://trailhead.salesforce.com/content/learn/modules/slack-ai/get-to-know-slack-ai)
- Users are advised to verify citations because answers can differ between askers. — [Stanford UIT](https://uit.stanford.edu/news/reclaim-your-time-new-slack-ai-features-arrive-march-25)
- LongMemEval tests five abilities, including abstention (correctly refusing when the information was never in the history); commercial assistants and long-context LLMs show a 30% accuracy drop on sustained interactions; the memory design breaks into indexing, retrieval and reading stages; fact-augmented key expansion improved recall@k by 9.4% and QA accuracy by 5.4% (the last two figures come from a secondary summary). — [LongMemEval arXiv](https://arxiv.org/html/2410.10813v2); [ICLR 2025 poster](https://iclr.cc/virtual/2025/poster/28290); [Lunadong summary](https://papers.lunadong.com/paper/8614)
- LoCoMo (Maharana et al., ACL 2024): conversations average about 300 turns and 9K tokens over up to 35 sessions; long-context LLMs and RAG help but still "substantially lag behind human performance". A secondary summary reports human F1 of about 88 versus about 37 to 42 for the best LLM baselines (unverified against the paper's tables). — [ACL Anthology 2024.acl-long.747](https://aclanthology.org/2024.acl-long.747); [arXiv 2402.17753](https://arxiv.org/abs/2402.17753v1)
- Follow-up evaluation on LoCoMo: memory-augmented approaches cut token usage by more than 90% while keeping accuracy competitive. — [Terranova et al., arXiv 2510.23730](https://arxiv.org/html/2510.23730v1)
- Advice for empty results (an NN/g idea, cited second-hand): say plainly that nothing matched, suggest how to fix the query, offer related links. — [Pravin Kumar blog, citing NN/g](https://www.pravinkumar.co/blog/webflow-search-results-page-design-2026)
- Slack's own advice on zero or poor results is to broaden the term or try related words. — [Slack blog](https://slack.com/blog/productivity/shrinking-the-haystack-how-to-narrow-search-results-in-slack)
- Teevan et al.: changes to search results can hinder re-finding. — [Teevan et al. SIGIR 2007](https://www.microsoft.com/en-us/research/publication/information-re-retrieval-repeat-queries-yahoos-logs/)

### Inferences
- Result card: the hit's snippet with highlighted terms (FTS5 `snippet()`/`highlight()`; for vector-only hits, the best-matching sentence of the chunk), plus metadata (author icon, type badge, project, session, relative and absolute time). Group results by session within day, collapsed, so one session doesn't flood the list. "Mostra contesto" expands ±N messages inline. "Apri nel punto esatto" opens the session scrolled to the message and highlights it (a deep link with the message ID).
- Answer mode ("Chiedi alla Memoria"): the LLM answers only from the retrieved set. Each claim carries [n] citations. A cheap verification step checks that every cited message exists and that its quoted span appears in it (string match, no AI), and drops or flags claims that fail. Citations show a preview on hover and jump on click. The list of sources used always sits under the answer.
- Honest "non trovato": if the top fused or reranked score is below a calibrated threshold, or no lexical hit exists for the key entities, show "Non ho trovato nulla su «X» nel periodo 24–30 ott." It names the active filters and offers fixes: remove the period chip, widen to all projects, show the closest matches (labeled "vicini, non corrispondenti"). Answer mode must abstain ("Non risulta nell'archivio") instead of synthesizing. This is the LongMemEval abstention ability.
- Confidence: no fake percentages. Show the evidence instead: how many sources, whether there is an exact (lexical) match versus only a semantic one ("corrispondenza esatta" vs "simile per significato"), and how recent the sources are. Flag a decision that a later decision superseded (LongMemEval's "knowledge update" ability) with a "superata da →" link.
- Keep ranking stable for repeat queries (Teevan): the same query should return the same order unless the archive changed. This argues for a deterministic reranker setup and caching.

### Gaps
- No published user studies (2024–2026) specifically on the UX of citation display or abstention in personal chat-history search were found in this round. Benchmarks (LongMemEval, LoCoMo) measure model ability, not interface behaviour.
- No measured data on whether users prefer answer mode or list mode for personal archives.

## 5. Evaluation: metrics and re-finding research

### Takeaway
Re-finding is a large share of search: up to 40% of web queries in Teevan et al. 2007. Re-finding queries are shorter and rank the target higher, so known-item metrics (MRR, success@1/@5, time to target) fit list mode, while LongMemEval-style ability categories (extraction, multi-session, temporal, knowledge update, abstention) fit answer mode.

### Cited Findings
- "As many as 40% of all queries are re-finding queries" (an upper bound), based on a year-long Yahoo log of 114 users plus a 119-volunteer survey; re-finding should be supported explicitly; changes to results hinder re-finding. — [Teevan, Adar, Jones, Potts, SIGIR 2007](https://www.microsoft.com/en-us/research/publication/information-re-retrieval-repeat-queries-yahoos-logs/); [PDF](https://people.csail.mit.edu/teevan/work/publications/papers/sigir07.pdf)
- Tyler and Teevan (WSDM 2010): re-finding queries are typically shorter and more common, and rank the re-found URL higher than the initial finding query did, which suggests the user learned. — [search summary of Tyler & Teevan](https://liner.com/review/large-scale-query-log-analysis-refinding) (secondary)
- Stuff I've Seen evaluation combined usage logs, questionnaires and field deployment (230+ users), with time and people as cues. — [MSR page](https://www.microsoft.com/en-us/research/?p=145459)
- LongMemEval: 500 questions, 5 abilities, indexing/retrieval/reading decomposition, public code. — [ICLR 2025 poster](https://iclr.cc/virtual/2025/poster/28290)
- LoCoMo: public release of 10 annotated conversations, with observations and session summaries as retrieval databases. — [awesome.ecosyste.ms: snap-research/locomo](https://awesome.ecosyste.ms/projects/github.com%2Fsnap-research%2Flocomo)

### Inferences
- Local eval harness for Memoria: (1) a known-item set built from the owner's own archive (pick a message, write the query the owner would type, including Italian dates) to measure MRR@10, success@1/@5 and p50/p95 latency for each stage (FTS, +trigram, +vector RRF, +rerank); (2) an Italian "LongMemEval-lite" with the five categories including abstention, so the "non trovato" threshold is tuned against real never-discussed questions; (3) the click log as implicit judgement (which result was opened, at what rank). Single user, so no cross-user privacy issues; all of it stays local.
- Because re-finding queries are short, the as-you-type lexical path matters more than the synthesis path for most uses. List mode should be the default; answer mode is explicit.

### Gaps
- The full Tyler & Teevan 2010 paper was not fetched (secondary summary only).
- No 2024–2026 HCI user studies on conversational-memory search UX were found in this round. Probable venues to check: CHIIR, CHI and SIGIR 2024–2026 with the terms "conversation history search", "re-finding chat", "personal knowledge assistant".

---

## Recommended design: the search part of the "Memoria" lens (Italian UI)

Built on the decided engine: FTS5 + trigram + vectors → RRF → local reranker. Each point maps to the evidence above.

1. **One search field, two modes.** Placeholder: «Cerca nella memoria… (es. "decisioni sul gate la settimana scorsa")». Default **Elenco** (list mode, re-finding). Toggle or Shift+Enter for **Chiedi** (answer with citations). Ctrl+K opens it from anywhere (ChatGPT pattern).
2. **The query becomes chips, and the chips stay editable.** As the user types, a deterministic parser (Recognizers-Text it-IT + en-US; operators `da:`, `tipo:`, `progetto:`, `sessione:`, `dopo:`, `prima:`, `"…"`, `-…`) pulls out filters and shows them as chips with the resolved values: «Periodo: 24–30 ott 2026 ✕», «Autore: assistente ✕», «Tipo: decisione ✕». Clicking a chip opens a picker; removing it updates the results. The LLM is a fallback only for phrases the parser misses, and its output also lands as a visible chip. The parser regression suite includes "ieri", "la settimana scorsa", "a ottobre", "lunedì scorso" (issue #3098 risk).
3. **Facet rail and bar** (time and people first): Periodo (presets Oggi / Ieri / 7 giorni / Questo mese / Intervallo), Autore (Io / Assistente / Strumento), Tipo (Messaggio / Decisione / Azione / File), Progetto, Sessione. Each value shows a count. The layout does not shift while counts update.
4. **Latency tiers:** lexical (FTS5 + trigram) results in <100 ms as you type (debounce about 150 ms); the vector + RRF merge on pause (<1 s); the reranker either reorders once, without flicker, or runs only on Enter; answer mode streams and has an «Interrompi» (Stop) button. Status line: «23 risultati · 41 ms · esatti + semantici».
5. **Result cards:** a highlighted snippet; badges for author, type and project; «2 giorni fa · 29 ott 14:32»; a match-type tag «esatto» or «per significato». Grouped by **day → session**, a session collapsed to its best hit plus «+4 nella sessione». Actions: «Mostra contesto» (±3 messages inline), «Apri nel punto esatto» (deep link that scrolls to and highlights the message), «Copia riferimento».
6. **Answer mode («Chiedi»):** the answer draws only on the retrieved set, with [n] citations (hover preview, click to jump), and a «Fonti usate» list underneath. A deterministic check after generation confirms that every cited message ID exists and every quoted span appears in it; claims that fail are dropped or marked «non verificato». Decisions superseded by later ones show «superata da DEC-xxx →».
7. **Honest «non trovato».** Below a calibrated score threshold, or with no lexical hit on the key entities: «Non ho trovato nulla su «X» con questi filtri (Periodo: 24–30 ott).» Buttons: «Rimuovi periodo», «Tutti i progetti», «Mostra risultati vicini» (labeled «simili, non corrispondenti»). Answer mode says «Non risulta nella memoria», never a guess. The threshold is tuned on the abstention set (point 9).
8. **Confidence as evidence, never a percentage:** «3 fonti · 1 corrispondenza esatta · più recente: ieri». Stable ordering for repeated queries (Teevan: changing results hurts re-finding).
9. **Saved searches and evaluation:** pin a query plus its chips as a view («Decisioni della settimana», «Azioni fallite»). A local eval harness: a known-item set from the real archive (MRR@10, success@1/@5, p95 latency per stage), an Italian LongMemEval-lite with an abstention category, and implicit click feedback. Everything local, nothing in the cloud.
