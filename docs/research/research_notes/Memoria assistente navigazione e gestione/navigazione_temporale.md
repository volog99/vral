# Temporal navigation UX for a personal archive of AI-assistant conversations and actions (lens "Memoria")

Research date: 2026-10-31. Budget-limited pass (about 20 tool calls); every claim below carries a source; unverified items are under Gaps.

## Q1. How do the reference products organise and navigate by time (2023-2026)?

### Takeaway
The products that survive converge on three things: a chronological stream as the base layer, a coarse time jump control (calendar, segment timeline or date scrubber) to reach any period in one or two moves, and search as the main entry point, with time used as a filter and as context around a hit. The "total recall" desktop timeline category (Rewind) was shut down in December 2025. Screenpipe (local, open) and Microsoft Recall (local, opt-in) carry the DVR-style timeline pattern forward.

### Cited Findings
**Rewind / Limitless (discontinued)**
- Meta acquired Limitless (formerly Rewind) on 2025-12-05. Limitless stopped selling the Pendant, and existing owners keep support for at least a year — [9to5Mac](https://9to5mac.com/2025/12/05/rewind-limitless-meta-acquisition/); [Neowin](https://www.neowin.net/news/meta-acquires-ai-startup-limitless-ending-sales-of-its-popular-pendant-wearable).
- Screen and audio capture in the Rewind Mac app was disabled on 2025-12-19. Service ended in several regions including the EU and UK, with an export deadline of 2025-12-19 — summary of [9to5Mac](https://9to5mac.com/2025/12/05/rewind-limitless-meta-acquisition/) and [Hedy AI (vendor blog, commercial interest)](https://www.hedy.ai/post/meta-acquires-limitless-ai-privacy/). Treat the exact regional details as secondary.
- Rewind data cannot be imported into Screenpipe, so history starts only after installation — [Screenpipe vs Rewind](https://docs.screenpi.pe/vs-rewind) (vendor page).
- Limitless app: a menu toggle switches between a **Daily view** ("meetings and recordings by the day") and a **Timeline view** ("all meetings and recordings in one scrollable window") — [Limitless help: change calendar view](https://help.limitless.ai/en/articles/9791782-how-do-i-change-my-calendar-view).
- Limitless kept Pendant "Lifelog" audio apart from "Meetings". Lifelog audio did not get the transcript, notes and summary treatment, and users asked for one combined calendar view — [Limitless feedback board](https://feedback.limitless.ai/b/kvj1nlve/feature-ideas/web-recordings-in-lifelog) (user-generated).
- Several user feedback posts asked for a better end-of-day recap with key points, which suggests the built-in daily recap was weak — [Limitless feedback board](https://feedback.limitless.ai/b/kvj1nlve/feature-ideas/allow-daily-notifications-to-be-sent-at-differentcustom-times) (user-generated).

**Screenpipe (active, local-first)**
- Screenpipe offers a DVR-style timeline: you scroll through your history, click any moment to see its screenshot and extracted text, and play back audio for a time range. Data stays in a local SQLite database, and it runs on macOS, Windows and Linux — [screenpi.pe/rewind](https://screenpi.pe/rewind); [Rewind alternative 2026](https://screenpi.pe/blog/rewind-ai-alternative-2026) (vendor pages).
- Licence claims conflict: some pages say MIT, while the README mirror says source-available for personal, non-commercial use. The packaged app is reported as a one-time purchase of about $400 — [screenpi.pe/rewind](https://screenpi.pe/rewind); [GitHub mirror](https://github.com/Jk2006k/screenpipe). Unresolved.

**Microsoft Recall (Copilot+ PCs)**
- "Your timeline in Recall is broken up into segments", one per block of time when snapshots were taken. "You can hover over your timeline to review your activity in a preview window". Selecting a point or the preview loads the snapshot, and you can interact with its content — [Microsoft Support: Retrace your steps with Recall](https://support.microsoft.com/en-us/kb/5039749).
- The homepage "initially contains only a search bar" and adapts over time to recent snapshots and apps. Search returns "text matches" and "visual matches", can be filtered by app, and voice search is available. Win+J opens Recall — [Microsoft Support](https://support.microsoft.com/en-us/kb/5039749).
- Recall is opt-in. Snapshots are stored encrypted on the local disk and are not sent to Microsoft. Apps and websites can be excluded. Saving pauses when free disk space drops below 25 GB — [Microsoft Support](https://support.microsoft.com/en-us/kb/5039749); [Manage Recall (Learn)](https://learn.microsoft.com/windows/client-management/manage-recall).
- Deletion works per snapshot or with "Delete all" for one app or site. The support page does not describe deleting a time range — [Microsoft Support](https://support.microsoft.com/en-us/kb/5039749).

**Day One (journal)**
- Views: Timeline (chronological list, filterable by date, tag, starred and published status), Calendar (days with entries coloured by journal; click a date to see its entries, right-click to create an entry on that date), Map (entries as pins), Media (filters for photo, video, audio and PDF), and On This Day (entries from the same calendar day in earlier years, reachable from a date in Calendar or from the bottom of the Today view) — [Day One: calendar view](https://dayoneapp.com/guides/calendar-view-in-day-one/); [On This Day](https://dayoneapp.com/guides/tips-and-tutorials/on-this-day); [Journal views on macOS](https://dayoneapp.com/guides/journal-views-in-day-one-for-macos/); [Journal views on iOS](https://dayoneapp.com/guides/tips-and-tutorials/journal-views-in-day-one-for-ios/).
- Pitfall: Calendar reads from "All Entries", so a journal hidden from All Entries leaves its days blank even though entries exist — [Day One calendar guide](https://dayoneapp.com/guides/tips-and-tutorials/calendar-view-in-day-one).
- Day One 5.0 added a Today screen and maps inside On This Day — [iMore](https://www.imore.com/day-one-50-arrives-new-today-screen-refined-media-picker-and-more).

**Apple Journal**
- Journal launched in iOS 17.2. iOS/iPadOS 26 and macOS Tahoe (2025) added multiple journals "for different aspects of life", a Map View, Places and Insights, and brought the app to iPad and Mac — [Wikipedia](https://en.wikipedia.org/wiki/Journal_(Apple)); [9to5Mac 2025-06-17](https://9to5mac.com/2025/06/17/apples-journal-app-is-coming-to-ipad-and-mac-with-big-upgrades/); [Cloudspress](https://www.cloudspress.com/how-ios-26-is-making-apple-journal-more-useful/).

**Google Photos (scrubber reference)**
- A scrubber handle appears while you scroll, and dragging it jumps to a month or an earlier year. The main feed shows a floating date label ("Today", "Yesterday", then the full date). Google Photos earlier showed month labels on the right edge, later removed them, and fast scrolling "has a tendency to land you at the end of a month" — [Android Authority (Android photo picker scrubber)](https://www.androidauthority.com/android-photo-picker-date-scrubber-voice-search-3607570); [iPhone in Canada 2017](https://www.iphoneincanada.ca/2017/01/13/google-photos-ios-date-scrubber/); [Picasa resources guide](https://www.sites.google.com/site/picasaresources/google-photos-1/how-to-search-for-photos).
- Android 16 QPR2 beta added the same month-jump scrubber to the system Photo Picker — [Android Authority](https://www.androidauthority.com/android-photo-picker-date-scrubber-voice-search-3607570).

**Daily-note PKM tools (Obsidian, Logseq, Reflect, Tana)**
- The Obsidian Calendar plugin marks days with dots that show writing volume. The Daily Notes Calendar plugin works with the core Daily Notes, Calendar and Periodic Notes plugins — [obsidianstats: daily-notes tag](https://www.obsidianstats.com/tags/daily-notes); [Daily notes calendar](https://obsidianstats.com/plugins/daily-note-calendar).
- Logseq's continuous journal page (all days stacked in one scroll) is popular enough that Obsidian users rebuild it with plugins or DataviewJS — [Obsidian forum](https://forum.obsidian.md/t/journal-setup-like-logseq-possible/103770); [Journaling plugin](https://community.obsidian.md/plugins/journaling).
- Reflect is "built around daily notes, backlinks, and fast capture", with daily notes as "a front door". Tana creates the daily note through its #day tag automation — [Saner.ai comparison](https://www.saner.ai/blogs/best-reflect-alternatives); [MPU forum](https://talk.macpowerusers.com/t/notes-software-that-automatically-creates-a-daily-note/36404) (low-quality sources).

**ChatGPT / Claude sidebars**
- Both list conversations in reverse chronological order in a single sidebar, with Projects or folders on paid plans — [LLMnesia comparison](https://www.llmnesia.com/blog/chatgpt-vs-claude-conversation-history) (third-party).
- Search depth is disputed. One source says ChatGPT search (since October 2024) covers full message content but is "exact-keyword only — no filters, no date ranges". Another says it matches titles only — [Northlab](https://northlabapps.com/blog/search-chatgpt-history.md) vs [LLMnesia](https://www.llmnesia.com/blog/chatgpt-vs-claude-conversation-history). Conflicting and unverified.
- A cluster of third-party "chat history navigator" extensions exists, which suggests the native sidebars do not meet the need to browse by time — [Chat History Navigator](https://chromeboard.com/extension/chat-history-navigator-dhdkpopoddachkakejdpklbpebjamaif); [ChatBox addon](https://addons.mozilla.org/firefox/addon/chatbox/).

### Inferences
- AI chat sidebars are the weakest time navigators in this set: a flat list with no calendar, no date jump and no density cues. Memoria can beat them simply by adopting the journal and photo patterns (calendar plus scrubber plus On This Day).
- Limitless's split between "Lifelog" and "Meetings" frustrated users. Memoria should show conversations and actions (tool runs, commits, missions) on one time axis, with type as a filter rather than as separate areas.
- Recall's search-first homepage plus a segmented timeline is the closest analogue to "find a moment, then look around it". The timeline's role is to give context around a search hit.

### Gaps
- I could not fetch current official docs for Heptabase, Mem, Tana's calendar or the Reflect calendar. I found no reliable source on how they navigate by time.
- I did not confirm ChatGPT's official "Today / Yesterday / Previous 7 days / Previous 30 days / month" sidebar grouping from an OpenAI source. It is widely observed, but here it is unverified.
- Apple Journal's iOS 18 calendar view and streak details were not confirmed.

## Q2. Interaction patterns: what works and what fails

### Takeaway
No single control covers every time scale. What works is a stack of scales: year (heatmap) → month (calendar grid with density) → day (digest plus session list) → session (summary plus transcript) → message. Each scale needs a one-step jump control and a persistent breadcrumb. Known failure points are scrubber imprecision, calendars that hide content because of filters, and pickers used for distant dates.

### Cited Findings
- **Calendar pickers suit dates near the present (within about a year).** Always allow typing the date, spell out month names, and when only a few dates are valid, list them instead of showing an open calendar — [NN/g: Date-Input Form Fields](https://www.nngroup.com/articles/date-input/).
- **Scrubber:** drag-to-month or year is fast but imprecise (it lands at month ends). A scrubber spec also calls for showing month and year while dragging, plus keyboard and screen-reader alternatives — [Picasa resources guide](https://www.sites.google.com/site/picasaresources/google-photos-1/how-to-search-for-photos); [Obiente issue #242](https://github.com/Obiente/native/issues/242).
- **Density indicators:** Obsidian's Calendar dots show writing volume, and Day One colours days by journal — [obsidianstats](https://www.obsidianstats.com/tags/daily-notes); [Day One calendar](https://dayoneapp.com/guides/calendar-view-in-day-one/).
- **Segment timeline plus hover preview** (Recall) gives a gist before you commit to a click — [Microsoft Support](https://support.microsoft.com/en-us/kb/5039749).
- **On This Day / resurfacing:** Day One makes it a first-class view and adds maps to it in 5.0 — [Day One On This Day](https://dayoneapp.com/guides/tips-and-tutorials/on-this-day); [iMore](https://www.imore.com/day-one-50-arrives-new-today-screen-refined-media-picker-and-more).
- **Continuous stream (Logseq journals)** is liked for reviewing recent days and is replicated elsewhere — [Obsidian forum](https://forum.obsidian.md/t/journal-setup-like-logseq-possible/103770).
- **Overview + zoom + filter + details on demand on one screen:** LifeLines (Plaisant et al., CHI 1996) shows personal histories as horizontal lines (periods) and icons (discrete events), with colour and thickness for significance, plus zoom and filter. An empirical study with 36 users confirmed benefits over a tabular presentation — [LifeLines CHI'96 PDF](https://www.cs.umd.edu/~ben/papers/Plaisant1996LifeLines.pdf); [LifeLines 1998 paper](https://www.cs.umd.edu/~ben/papers/Plaisant1998LifeLines.pdf).
- **Failure (filter-coupled calendar):** Day One's calendar goes blank for hidden journals, so a filtered-out item looks like a missing one — [Day One calendar](https://dayoneapp.com/guides/tips-and-tutorials/calendar-view-in-day-one).

### Inferences
- Recommended stack for Memoria: a year heatmap (GitHub-contributions style, 53×7 cells, colour = number of sessions or actions) is the overview. Clicking a week or month opens the month grid, and clicking a day opens the day page. The breadcrumb `2026 › ottobre › ven 31 › Sessione 14:02` is always visible and each part is clickable.
- Pair every visual jump with a typed one. A jump-to-date field should accept Italian natural input ("ieri", "3 settimane fa", "12/03/2025", "marzo 2025"), following NN/g's "allow typing" rule.
- Calendar cells must show a distinct state when a day has content that is currently filtered out (hatched or outlined), to avoid the Day One blank-calendar trap.
- Proposed keyboard map (my design, not sourced): `j/k` next and previous item, `[`/`]` previous and next day, `{`/`}` previous and next month, `t` today, `g` jump to date, `/` search, `Esc` zoom out one level. These must not clash with browser shortcuts.

### Gaps
- I found no controlled study quantifying calendar heatmap readability, or comparing a scrubber with a calendar for date jumps.
- I did not retrieve NN/g articles specifically on timelines or infinite scroll versus pagination in this pass.

## Q3. HCI and lifelog research 2015-2026 (LSC, NTCIR, temporal browsing)

### Takeaway
In the Lifelog Search Challenge (annual since 2018), the strongest systems combine joint text-image embeddings for search with temporal context in the query ("X, then Y") and event or day-level browsing around a hit. Pure browsing loses to search plus temporal context, while temporal browsing remains essential for checking and refining a hit.

### Cited Findings
- LSC is "an annual comparative benchmarking activity" for interactive retrieval from multimodal lifelogs. LSC 2018 compared six systems, with topics revealed in six increasingly detailed steps over three minutes per topic — [Gurrin et al., LSC2018 comparison (ITE Trans.)](https://doras.dcu.ie/23096/1/ITE_TMTA_LSC2018%20(10).pdf); [ResearchGate](https://www.researchgate.net/publication/332118743_Invited_papers_Comparing_Approaches_to_Interactive_Lifelog_Search_at_the_Lifelog_Search_Challenge_LSC2018).
- LSC 2021 analysis (17 systems, IEEE Access 2023, doi 10.1109/access.2023.3248284): "almost all top performing systems utilize some sort of joint embedding for text-image retrieval and enable specification of temporal context in queries for known-item search". There was a clear gap between the top 4 and the rest, and "very little difference between the top 3" — [ResearchGate: Comparing Interactive Retrieval Approaches at LSC 2021](https://www.researchgate.net/publication/368795193_Comparing_Interactive_Retrieval_Approaches_at_the_Lifelog_Search_Challenge_2021); [DOAJ](https://doaj.org/article/d20fa9a3cfed412dbfa5a3674738acf1).
- SOMHunter did well at LSC'20 with temporal queries, relevance feedback and SOM-based screens — same LSC 2021 analysis ([ResearchGate](https://www.researchgate.net/publication/368795193_Comparing_Interactive_Retrieval_Approaches_at_the_Lifelog_Search_Challenge_2021)).
- lifeXplore (LSC'21) combines day-summary browsing with combinable concept filters and temporal queries, plus a greatly improved calendar view. A third-party review notes the paper reports no evaluation of its own — [arXiv 2509.03692](https://arxiv.org/html/2509.03692v1); [Pith review](https://pith.science/paper/2509.03692).
- Event segmentation is the common unit. MyEachtra (LSC'23) groups images into events, LifeInsight 2.0 (LSC'24) clusters moments into events and parses temporal expressions in queries automatically, and Life-Graph 3 navigates temporal, spatial and visual cluster hierarchies — [DCU 3592573.3593100](https://doras.dcu.ie/29497/1/3592573.3593100.pdf); [DCU 3643489.3661112](https://doras.dcu.ie/30672/1/3643489.3661112.pdf); [LSC'23 intro](https://doras.dcu.ie/29270/1/LSC23_ICMR_Proceedings_Intro.pdf).
- VISIONE (redesigned for lifelogs) frames the core problem as users having to "navigate large streams of temporally ordered images", and builds queries from sequences of events — [CNR IRIS](https://iris.cnr.it/handle/20.500.14243/594164).
- Memento (LSC'21) did a deep-dive failure analysis and found that queries focused on temporal information rather than visual scene content were the hard part — [DCU 3463948.3469069](https://doras.dcu.ie/26463/1/3463948.3469069.pdf).

### Inferences
- For Memoria, the counterpart of "joint embedding + temporal context" is semantic or full-text search over conversations combined with temporal operators ("prima/dopo", "lo stesso giorno di", ranges). The hit should open inside its day context with the neighbouring sessions visible (the "temporal context of search result" browsing used by top LSC systems).
- The "event" in a chat archive is the session (one conversation or one mission run). Sessions are the right middle level between day and message. They are already segmented, so no clustering is needed (phase 1). Clustering by topic across days is a phase-2 option.

### Gaps
- I could not extract per-system scores or timings from the LSC'23 introduction PDF (compressed). NTCIR Lifelog task results were not retrieved.
- I found no 2015-2026 CHI or UIST paper that quantitatively evaluates semantic zoom on personal timelines in this pass.

## Q4. Per-day / per-session summaries, titles and links to verbatim source

### Takeaway
Users want an end-of-day digest with key points, and they trust it only if every point links back to the exact source. Limitless's users repeatedly asked for a better recap, and Recall and Screenpipe always resolve a summary or search hit to the raw snapshot or text.

### Cited Findings
- Limitless feedback asks for richer end-of-day summaries highlighting key points. Insights were described as reminders built from commitments and unfinished tasks found in conversations — [Limitless feedback](https://feedback.limitless.ai/b/kvj1nlve/feature-ideas/reminders); [yespress Limitless summary](https://yespress.io/products/limitless.md).
- Third-party integrations generate daily summaries through the Limitless lifelog API with an LLM, which suggests the built-in digest was not enough — [n8n-nodes-limitless README](https://unpkg.com/n8n-nodes-limitless@0.1.6/README.md); [limitless-analysis skill](https://sharedcontext.ai/skills/external/bwelker/limitless-analysis).
- Recall and Screenpipe link each result to the original moment (snapshot plus extracted text, audio range) — [Microsoft Support](https://support.microsoft.com/en-us/kb/5039749); [screenpi.pe/rewind](https://screenpi.pe/rewind).
- Lifelog systems use day summaries as the browsing unit (lifeXplore) — [arXiv 2509.03692](https://arxiv.org/html/2509.03692v1).

### Inferences
- Digest card per day (Italian UI): title (auto, editable), 3-5 key points, counts (sessioni, azioni, file toccati), and chips for projects or tasks. **Every key point is an anchor** to `sessione#messaggio`. Opening it scrolls the transcript to that message and highlights it (a citation link pattern).
- Per-session row: auto title, time range, model or agent, outcome badge (riuscito / fallito / in corso), and a one-line summary. Expanding it shows the verbatim transcript, with the summary pinned above it and labelled as generated ("riassunto generato").
- Summaries are derived and replaceable, while the verbatim record is never altered. This matches the owner's "archivio integrale mai cancellato" rule.

### Gaps
- I found no published UX study on how citation-linked summaries affect trust in personal archives. This needs a source or should be dropped.

## Q5. Browser performance patterns for large archives

### Takeaway
Use a three-level approach: aggregate counts for the heatmap and calendar (cheap, precomputed), virtualised or `content-visibility` lists for session and message streams, and incremental fetches by day or month window. All of it can run on a local HTTP endpoint with no cloud.

### Cited Findings
- `content-visibility: auto` cut rendering on initial load from 232 ms to 30 ms (7x) in web.dev's example. `contain-intrinsic-size` (with `auto`) reserves space so the scrollbar does not jump, and remembers the last rendered size. Off-screen content stays in the DOM and accessibility tree, so find-in-page still works. It is supported in Chrome/Edge 85, Firefox 125 and Safari 18, and has been Baseline since 2025-09-15 — [web.dev: content-visibility](https://web.dev/articles/content-visibility).
- For true virtualisation with variable heights (chat), TanStack Virtual measures each rendered item (`measureElement`) starting from an `estimateSize` guess. react-virtuoso handles grouped, chat-like feeds out of the box — [PkgPulse comparison 2026](https://www.pkgpulse.com/guides/tanstack-virtual-vs-react-window-vs-react-virtuoso-2026); [Zenn article](https://zenn.dev/yukiyuki1126/articles/d4e17b43c741a8).

### Inferences
- The Ryzhuk panel is plain HTML/JS, not React. `content-visibility: auto` on day sections, plus windowed fetch (load the visible month ±1 and append by day), is the lowest-complexity path and keeps Ctrl+F working. Move to full DOM virtualisation only when a single day or session exceeds a few thousand messages.
- The heatmap needs only `{date: count}` for a year (≤366 numbers), which the local host serves from an index rather than by scanning transcripts.
- Jump-to-date should fetch the target window directly and restore the scroll position. It should never "load everything up to X".

### Gaps
- I found no benchmark comparing `content-visibility` with JS virtualisation for 10k+ variable-height chat messages.

## Recommendation summary for lens "Memoria" (desktop-first, phone-usable, Italian, local-first)
(Inferences built on the findings above.)
1. **Header:** a search box (full text and semantic, with temporal operators) plus a jump-to-date field that accepts typed Italian input, plus a breadcrumb `Anno › Mese › Giorno › Sessione`.
2. **Left rail (desktop) / top sheet (phone):** a year heatmap (counts) with a mini month calendar below it. Days with filtered-out content are outlined. "Oggi" button.
3. **Main column:** a day stream. Each day is a sticky date header plus a digest card plus session rows, with `content-visibility` and windowed loading. Right edge: a vertical month/year scrubber with a floating label (Google Photos pattern), with a typed fallback for precision.
4. **Session view:** a pinned generated summary (labelled as generated), with each point anchored to the verbatim messages below.
5. **"Accadde oggi" (On This Day)** card on the home page, plus a "Recenti" segment for Recall-style search-first entry.
6. **One axis for conversations and actions** (tool runs, commits, missions), with type filter chips, avoiding the Limitless Lifelog/Meetings split.
7. **Keyboard** (desktop): `[ ]` day, `{ }` month, `t` oggi, `g` vai a data, `/` cerca, `Esc` zoom out. **Phone:** swipe left and right between days, pull the heatmap down from the top, and tap the breadcrumb segments to zoom out.
8. **Phase 2 (beyond the state of the art):** topic "rivers" across days (a LifeLines-style lane per project or task over the year), and temporal-sequence queries ("la sessione dopo che ho chiuso CASA-SPEC1"), following the LSC top systems' "temporal context in queries".
