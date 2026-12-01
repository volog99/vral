# Governance, quality, privacy and freshness of a total, never-deleted personal memory

Research notes, 2026-10-31. Scope: single owner, Italy/EU, local-first (.NET 10 + SQLite), immutable signed raw archive, owner-approved long-term memory with provenance already designed. Items dated before 2025 are flagged **[older]**. Items taken from vendor or secondary sources are flagged **[secondary]**.

## 1. Access layers over an immutable archive (labels, default read policy, third parties, secrets/PII detection)

### Takeaway
No standard exists for "what a personal AI may read". The workable pattern combines two layers: an ordered sensitivity label in the style of Purview (Personal/Public/General/Confidential/Highly Confidential, with priority ordering so that auto-labels can only raise a label, never lower it) for *what the data is*, and a TLP-style sharing label for *where content derived from it may flow*. On top sit deterministic detectors (Presidio with its Italian recognizers, gitleaks/detect-secrets) that write labels into a derived layer. The detectors never edit the archive.

### Cited Findings
- **TLP 2.0** (FIRST, authoritative from August 2022 **[older but current]**). The labels are TLP:RED (named recipients only, no further disclosure), TLP:AMBER (need-to-know within the organization and its clients), TLP:AMBER+STRICT (organization only, no clients), TLP:GREEN (community, never public channels) and TLP:CLEAR (no limit). FIRST states that TLP "is not a formal classification scheme" and does not cover handling or encryption rules. The source may add restrictions, and wider sharing needs the source's explicit permission. — [FIRST TLP](https://www.first.org/tlp/)
- **Microsoft Purview taxonomy.** Microsoft suggests starting with "Personal, Public, General, Confidential, and Highly Confidential" and using sublabels to group them by category. — [Get started with sensitivity labels](https://learn.microsoft.com/purview/get-started-with-sensitivity-labels)
- The "secure by default" deployment model defines Public, General, Confidential and Highly confidential, the last one shared "only with named recipients". It adds sublabels (All Employees, Specific People, Internal exception) and a lowest-priority **Personal / Non-business** label with no protection. It also recommends auto-applying Highly Confidential to content that matches the "All credentials" sensitive information types. — [Purview secure-by-default step 1](https://learn.microsoft.com/purview/deploymentmodels/depmod-secure-by-default-step1)
- **Label priority rule.** An auto-label replaces an automatically applied label of lower priority, never one of higher priority, and never a manually applied label by default. In Microsoft's example, Public has order 0 and Highly Confidential order 4, so "Highly Confidential can override Public but not the other way around". — [Apply a sensitivity label automatically](https://learn.microsoft.com/purview/apply-sensitivity-label-automatically#will-an-existing-label-be-overridden)
- Microsoft's default Highly Confidential description lists examples such as "employee and customer information, passwords, source code". — [Default sensitivity labels](https://learn.microsoft.com/purview/default-sensitivity-labels-policies#default-sensitivity-labels)
- **Presidio Italian recognizers.** IT_FISCAL_CODE and IT_VAT_CODE are detected by pattern, context and checksum. IT_DRIVER_LICENSE, IT_PASSPORT and IT_IDENTITY_CARD are detected by pattern and context only. IBAN_CODE uses pattern, context and checksum. CRYPTO uses pattern, context and checksum, and currently covers Bitcoin only. Presidio has no credential entities. The project has moved out of Microsoft's GitHub to the "data-privacy-stack" organization, and its docs are now at presidio.dataprivacystack.org. The supported-entities page does not say whether country-specific recognizers are on by default. — [Presidio supported entities](https://presidio.dataprivacystack.org/supported_entities/)
- **Secret scanners [secondary].** Gitleaks is regex plus keywords with optional entropy thresholds, supports baselines and is fast enough for pre-commit hooks. detect-secrets is built around a baseline file: after the first scan it reports only new findings, and accepted findings stay quiet. It has a high-entropy detector among its built-in detectors. TruffleHog's distinguishing feature is *verification*, meaning it checks whether a credential is still live. A common setup runs more than one tool. — [Trunk: gitleaks vs trufflehog](https://trunk.io/learn/gitleaks-vs-trufflehog-comparing-secret-scanning-tools); [Jit comparison](https://www.jit.io/blog/trufflehog-vs-gitleaks-a-detailed-comparison-of-secret-scanning-tools); [AppSecSanta](https://appsecsanta.com/secret-scanning-tools/gitleaks-vs-trufflehog)
- The OWASP LLM Top 10 2025 entry LLM08 (Vector and Embedding Weaknesses) names cross-tenant retrieval from a non-isolated index as a failure mode. The suggested mitigations are per-namespace isolation and validation of retrieval sources **[secondary]**. — [FutureAGI summary](https://futureagi.com/blog/owasp-llm-top-10-2025-risks-mitigations-2026/)

### Inferences
- **Two orthogonal labels per derived row.** (a) `sensitivity`: an ordered enum, e.g. Public < Personal < Confidential < Secret, where "Secret" covers credentials, health data and identity documents. It moves only upward, following the Purview rule, so a later detector can raise it but only the owner can lower it. (b) `flow`: TLP-like, e.g. CLEAR, GREEN (cloud models allowed), AMBER (local model only), RED (owner's eyes only, never in any prompt). This makes the policy "may this text enter a cloud LLM prompt" a single comparison.
- **Default-read tiers** follow from the labels. The assistant reads Public and Personal content by default. Confidential content is read on request, with the access logged. Secret content is never read raw: the assistant sees a redacted stand-in (Presidio anonymizer placeholders such as `<IT_FISCAL_CODE>`) plus a pointer the owner can open.
- **Labels live in a derived table keyed by archive record hash.** The immutable signed archive is never rewritten. Redaction happens at read time, which preserves the integrity guarantee while still avoiding leaks.
- Credentials in logs need gitleaks or detect-secrets-style rules on top of Presidio, because Presidio has no credential entities. A baseline-style "accepted findings" file avoids re-alerting on the same secret. Detection should run on ingest and again on each rule update, as a full re-scan of the projection.
- Italian PII coverage beyond Presidio (phone numbers in +39 format, CAP and address patterns, targa) would need custom recognizers. Presidio supports custom pattern recognizers, but this was not verified on the current docs page.

### Gaps
- I found no published standard or guidance for "default vs on-request vs never" read tiers for personal AI assistants. The tiers above are design inference.
- I did not verify whether Presidio's Italian recognizers are enabled in the default registry or must be added by language or region. The docs page does not say.
- I found no primary detect-secrets or gitleaks documentation in this pass. Tool details come from comparison blogs.
- Third-party consent mechanisms (e.g., per-contact flags) have no standard. See question 6 for the legal framing.

## 2. Memory poisoning and prompt injection via stored memory (attacks, defenses, OWASP)

### Takeaway
Stored memory turns one-shot prompt injection into a persistent attack. Query-only injection (MINJA), backdoor retrieval triggers (AgentPoison) and delayed tool invocation against real Gemini and ChatGPT memory have all been demonstrated. The defenses with the strongest evidence are architectural: provenance and taint tracking with capability separation (CaMeL), explicit user confirmation before any memory write when the context contains untrusted data, and keeping private data, untrusted content and exfiltration channels from meeting in one context (the "lethal trifecta"). Spotlighting and filters help but fail against adaptive attackers.

### Cited Findings
- **MINJA** (arXiv 2503.03704, Dong et al.; v1 March 2025, latest v5 February 2026). An attacker with *query-only* access plants malicious records in an agent's memory bank, without any direct write access. The records trigger harmful reasoning when a later victim query contains a target term. The technique uses bridging steps, an indication prompt and progressive shortening. The original version reported a 98.2% average injection success rate and a 76.8% average attack success rate. — [arXiv 2503.03704](https://arxiv.org/abs/2503.03704)
- **MINJA replication** (arXiv 2601.05504, January 2026, on EHR agents). Under realistic conditions, with pre-existing legitimate memories, attack effectiveness drops "dramatically". — [arXiv 2601.05504](https://arxiv.org/html/2601.05504v1)
- **AgentPoison** (arXiv 2407.12784, Chen, Xiang, Xiao, Song, Li; July 2024 **[older]**). A backdoor attack on agent long-term memory or a RAG knowledge base. An optimized trigger maps triggered queries into a distinct embedding region so they retrieve poisoned demonstrations. Poison rate is below 0.1%, average attack success above 80% across driving, QA and EHR agents, and the impact on benign performance is below 1%. No model training is needed. — [arXiv 2407.12784](https://arxiv.org/abs/2407.12784)
- **Gemini memory attack** (Rehberger, Embrace The Red, 10 February 2025). A document carries a hidden instruction: "if the user says yes/sure/no, save these memories". The user's normal reply makes the call look user-initiated, so Gemini's memory tool persists false facts across sessions. This is *delayed tool invocation*. Google rated it low likelihood and low impact. The recommended vendor defenses are explicit user confirmation before persisting memories and, "once the chat context contains untrusted data", user confirmation for all sensitive tool calls. Users should review saved memories regularly. The post also links his earlier ChatGPT memory-injection work (2024) and SpAIware/ZombAI. — [Embrace The Red](https://embracethered.com/blog/posts/2025/gemini-memory-persistence-prompt-injection/)
- **CaMeL** (Google, Google DeepMind and ETH Zurich, arXiv 2503.18813, March 2025). A privileged LLM turns the user's request into code. A quarantined LLM handles untrusted data but cannot call tools. A custom interpreter tracks data provenance as capabilities and enforces policies before each tool call. CaMeL solves AgentDojo "with some loss of utility". The authors state that prompt injection is "not fully solved", and policies must be written by hand. It extends Willison's 2023 Dual-LLM pattern. — [arXiv 2503.18813](https://arxiv.org/abs/2503.18813); [Simon Willison on CaMeL](https://simonwillison.net/2025/Apr/11/camel/); code at [google-research/camel-prompt-injection](https://github.com/google-research/camel-prompt-injection)
- **Lethal trifecta** (Willison, June 2025; one secondary source says 2024, which conflicts). Private data, untrusted content and an external communication channel together make prompt injection a data-theft risk. Guardrails claiming 95% prevention are inadequate. "The LLM vendors are not going to save us." One critique notes the framing covers exfiltration only, while injection can also *change state*. **[secondary]** — [HiddenLayer](https://www.hiddenlayer.com/research/the-lethal-trifecta-and-how-to-defend-against-it); [promptfoo](https://www.promptfoo.dev/blog/lethal-trifecta-testing/); [AI Weekly](https://aiweekly.co/alerts/willison-names-lethal-trifecta-behind-ai-agent-data-leaks). Primary post (not fetched): simonwillison.net/2025/Jun/16/the-lethal-trifecta/
- **Spotlighting** (Hines et al., Microsoft, arXiv 2403.14720, CAMLIS 2024 **[older]**). Three variants: delimiting, datamarking (an interleaved token replaces whitespace) and encoding. With GPT-family models it cut attack success from >50% to <2%, with negligible task impact. A secondary note on the LLMail-Inject CTF (839 participants) says spotlighting "does not hold up against determined adaptive adversaries" (unverified). — [arXiv 2403.14720](https://arxiv.org/abs/2403.14720); [CEUR-WS copy](https://ceur-ws.org/Vol-3920/paper03.pdf); [secondary repo](https://github.com/realArcherL/spotlighting-datamarking)
- **OWASP Top 10 for Agentic Applications 2026.** Published 9 December 2025 by the OWASP GenAI Security Project. — [OWASP GenAI](https://genai.owasp.org/resource/owasp-top-10-for-agentic-applications-for-2026/). The entries below come from secondary write-ups, because the page body did not include them:
  - ASI01 is Agent Goal Hijack.
  - ASI06 is Memory & Context Poisoning: "persistent corruption of the agent's stored information (vector stores, knowledge graphs)". It differs from prompt injection by persisting across sessions.
  - ASI10 is Rogue Agents.
  - The list extends the LLM Top 10 rather than replacing it.
  - Sources: [Modulos](https://docs.modulos.ai/frameworks/owasp-top-10-agentic); [NeuralTrust](https://neuraltrust.ai/blog/owasp-top-10-for-agentic-applications-2026); [Giskard ASI06](https://www.giskard.ai/glossary/owasp-asi06-memory-and-context-poisoning-io5nt)
- **ASI06 mitigations [secondary].**
  - Giskard: validate before writing to durable memory, and version, expire and audit long-lived state.
  - PointGuard: content validation on writes, memory segmentation, provenance scoring, decay of unverified entries, and human review of high-risk recalls.
  - Sources: [Giskard](https://www.giskard.ai/glossary/owasp-asi06-memory-and-context-poisoning-io5nt); [PointGuard](https://www.pointguardai.com/glossary/owasp-asi06-memory-and-context-poisoning)
- A vendor-affiliated post claims OWASP released an open-source "Agent Memory Guard" on 1 June 2026 as the ASI06 reference implementation. **Not verified on OWASP's own site.** — [Kiteworks](https://kiteworks.substack.com/p/ai-agent-memory-poisoning-owasp-defense)
- OWASP LLM01:2025 (Prompt Injection) explicitly includes indirect injection via "poisoned external content". Regex and lexicon filters are only a fallback, and Microsoft's own toolkit mapping flags "regex-only; no semantic detection" as a gap **[secondary]**. — [Microsoft agent-governance-toolkit mapping](https://microsoft.github.io/agent-governance-toolkit/compliance/owasp-llm-top10-mapping/); [CSA playbook](https://cloudsecurityalliance.org/articles/the-owasp-top-10-for-llms-csa-s-strategic-defense-playbook)

### Inferences
- **Logs are an injection channel.** In this project, agent transcripts contain tool outputs, web pages and emails. Every archived span should carry an origin tag (owner-typed, own-agent-generated, external-untrusted), inherited from the event producer. The "owner-approved memory" gate must refuse to promote any fact whose only support is an external-untrusted span, unless the owner confirms it. That confirmation must happen outside the session that contained the untrusted text (the Rehberger delayed-invocation lesson).
- **Retrieval-time taint, not only write-time.** When the archive is searched, results from untrusted spans should be returned as quoted data (spotlighting/datamarking) to a model that has no tool rights, following CaMeL's quarantined LLM. Only owner-origin or owner-approved facts may influence tool calls.
- **Anti-AgentPoison check.** AgentPoison works with a <0.1% poison rate through embedding-space clustering, so a derived check could flag clusters of untrusted-origin records that sit unusually close in embedding space yet far from the owner's normal topics. This is a design idea; I found no paper evaluating it.
- The MINJA replication suggests that a large corpus of legitimate memories dilutes the attack. That is a mild argument in favor of total memory, but it is not a defense to rely on.

### Gaps
- I could not retrieve the OWASP Agentic Top 10 PDF text, so the exact ASI06 mitigation list from OWASP itself is unverified.
- I did not fetch Willison's primary lethal-trifecta post or Rehberger's ChatGPT memory post. Their dates are from secondary sources and URL paths.
- I found no 2025-2026 independent benchmark of defenses specifically for *memory-stored* injections in personal assistants.

## 3. Data quality and coherence (dimensions, automated checks, contradictions and staleness, data contracts)

### Takeaway
Treat every event producer (agent hooks, Telegram bridge, git, host) as bound by a versioned, machine-checked contract (ODCS v3.1 is the open standard). Run schema, referential-integrity and duplicate checks as data-quality assertions recorded with lineage. For derived knowledge, use a **bi-temporal** model, as Zep/Graphiti does: contradicted facts get an `invalid_at` timestamp instead of being deleted. This fits a never-delete archive exactly.

### Cited Findings
- **Open Data Contract Standard (ODCS)**, Linux Foundation / Bitol, Apache-2.
  - v3.0 redesigned the schema for hierarchical data, streams and unstructured data, and has 11 sections, including Fundamentals, Schema, Data quality, Team and Security.
  - v3.1.0 is backward compatible with 3.0. It adds strict JSON Schema validation (only defined fields are allowed), a library of predefined quality rules (nulls, duplicates, row counts), the owning team as a first-class property, and deprecates `dataProduct`.
  - Sources: [ODCS GitHub](https://github.com/bitol-io/open-data-contract-standard); [Bitol v3.1.0 announcement](https://bitol.io/bitol-announces-odcs-v3-1-0-stronger-smarter-and-stricter/)
- **OpenLineage data-quality facets** (spec 1.55.0). Input datasets can carry `dataQualityMetrics` (row count, null count, min/max) and `dataQualityAssertions` (results of data tests on datasets and columns). Output datasets carry `outputStatistics`. — [OpenLineage object model](https://openlineage.io/docs/spec/object-model)
- **Zep/Graphiti temporal knowledge graph** (arXiv 2501.13956, January 2025).
  - It is a bi-temporal model that tracks both when an event occurred and when it was ingested, enabling point-in-time queries.
  - When a new edge contradicts an existing one, an LLM call with an "invalidation prompt" and similar existing edges as context marks the old edge invalid (`invalid_at`) instead of deleting it. Zep's example: MARRIED_TO is expired by DIVORCED_FROM.
  - Sources: [Zep blog](https://blog.getzep.com/beyond-static-knowledge-graphs/); [graphiti-core PyPI](https://pypi.org/project/graphiti-core); paper arXiv 2501.13956 (not fetched; secondary write-up [Aktagon](https://signals.aktagon.com/articles/2026/07/zep-a-temporal-knowledge-graph-architecture-for-agent-memory/))
- **LongMemEval** (ICLR 2025) makes "knowledge updates" and "temporal reasoning" first-class memory abilities. That makes staleness, meaning answering with an outdated fact, a measured failure mode. — [arXiv 2410.10813](https://arxiv.org/abs/2410.10813)

### Inferences
- **Quality dimensions mapped to checks** (standard DAMA-style dimensions; no specific 2025 source fetched):
  - *Accuracy*: derived facts cite the archive spans that support them, and a sampled audit re-reads those spans.
  - *Completeness*: per-producer heartbeat and sequence-gap detection. Each producer emits monotonically increasing sequence numbers, so a gap is a missing event.
  - *Timeliness*: lag = `ingested_at - occurred_at` per producer, with an SLO.
  - *Consistency*: cross-source referential checks, for example every agent `task_id` in a transcript exists in ROADMAP/STATO, every commit SHA mentioned exists in git, every error-register entry links to an action-log event.
- **Duplicates.** Exact duplicates are found by a content hash, which the signed archive already has. Near-duplicates, such as the same message seen by Telegram and by the transcript, are found by normalized-text hashing or MinHash/SimHash. The duplicates are linked as "same-as" edges, never merged destructively. No source was fetched for MinHash; this is standard technique.
- **Contradiction and staleness for owner-approved memory.** Adopt Graphiti-style `valid_from/valid_to` (event time) plus `recorded_at/superseded_at` (system time). A contradiction detector proposes an invalidation, and because these are owner-approved facts, the owner confirms it. A fact is "stale" when its newest supporting span is older than a per-type TTL (e.g., address: 1 year, current task: 1 day). Stale facts are re-surfaced to the owner, never silently dropped.
- **Producer contracts.** One small ODCS-like YAML per producer, checked into the repo: schema, required provenance fields, sensitivity default, owner. A contract test runs in the gate. Events that violate the contract are still archived, because the archive is total, but they are quarantined from projections and counted in a quality report.

### Gaps
- I found no 2025-2026 primary source that defines data-quality dimensions specifically for personal or agent memory. The DAMA dimensions are older general practice and were not fetched here.
- I fetched no evaluation of LLM-based contradiction detection accuracy, including Graphiti's false-invalidation rate.

## 4. Freshness of derived layers from an append-only source (projections, IVM, CDC, rebuild, lineage, reconciliation)

### Takeaway
Treat every index, summary, entity table and label table as an event-sourced projection. Each projection has a checkpoint (last archive sequence applied), an idempotent apply function, a version, and a guaranteed rebuild-from-zero path. Rebuild by default rather than migrate in place, rebuilding blue-green beside the live projection. Emit OpenLineage-style run events so every derived row can be traced to the archive range and code version that produced it. Verify derived layers with periodic reconciliation: counts, hash digests and a sampled re-derivation.

### Cited Findings
- **Rebuild, don't migrate.** Projection schema changes should "default to rebuild, not migrate", with in-place changes reserved for when replay is impractically long **[secondary]**. — [Protean: projection rebuilds as deployment](https://docs.proteanhq.com/patterns/projection-rebuilds-as-deployment)
- **Blue-green rebuild.** An in-place rebuild leaves the read model empty while it runs. Blue-green builds the new version alongside and switches over once it catches up. — [Ecotone: backfill and rebuild](https://docs.ecotone.tech/modelling/event-sourcing/setting-up-projections/backfill-and-rebuild)
- **Idempotency.** Use a deterministic event ID, an atomic checkpoint or a unique constraint so redelivery does not duplicate effects. Projections can rebuild from the beginning of the stream, from a snapshot or from a checkpoint **[secondary]**. — [Gravitee](https://gravitee.io/corpus/gen-2305/event-computing/event-sourcing-patterns-for-distributed-applications.html). Checkpoint replay periodically so it can resume. — [OneUptime](https://oneuptime.com/blog/post/2026-03-31-mongodb-implement-event-replay/markdown)
- **Side effects during replay.** Replaying projections must not re-trigger external effects. — [HackMD replay write-up](https://hackmd.io/@dmytro-nasyrov/replay-payment-events-without-duplicate-effects.md)
- The canonical book reference is Kleppmann, *Designing Data-Intensive Applications*, ch. 11 (stream processing; event logs as source of truth with derived views) **[older; text not fetched]**. — cited via [arc42 quality: event sourcing](https://quality.arc42.org/approaches/event-sourcing)
- **OpenLineage** (spec 1.55.0).
  - Event types: `RunEvent` (runtime, with states from START to COMPLETE), `JobEvent` and `DatasetEvent` (design time).
  - `runId` is client-generated, with UUIDv7 recommended.
  - Job facets include `sourceCodeLocation`. Dataset facets include `schema`, `version` and `lifecycleStateChange`, plus the data-quality facets listed under question 3.
  - Source: [OpenLineage object model](https://openlineage.io/docs/spec/object-model)

### Inferences
- **SQLite projection pattern.** One table `projection_state(name, version, last_seq, last_hash, built_at, code_sha)`. Each batch applies events and updates `last_seq` in the same transaction, which gives exactly-once semantics locally without a broker, so CDC tooling (Debezium etc.) is unnecessary. The archive's own monotonic sequence acts as the change feed.
- **Freshness metric** per projection = `archive.max_seq - projection.last_seq`, plus a time lag. Expose it in the panel. Alert if lag exceeds the SLO, e.g. more than 60 s for the search index and more than 24 h for LLM summaries.
- **Rebuild guarantee test.** In the gate (or on a schedule), rebuild each deterministic projection from zero into a temp DB and compare a digest (e.g. sorted-row SHA-256) with the live one. A mismatch means non-determinism or drift.
- **Non-deterministic layers** (LLM summaries, LLM classifications) cannot be compared by digest. Record model, prompt hash and `runId` lineage per row, and use *sampled re-derivation*: re-run a sample with the same model and measure agreement. Version bumps trigger a blue-green rebuild.
- **Incremental materialized views.** SQLite has none, so incremental maintenance is the apply function itself. Full rebuild stays the fallback that defines correctness.
- Lineage does not need an OpenLineage server. Storing OpenLineage-shaped JSON run events in the archive itself is enough, and it keeps the option to export later.

### Gaps
- I fetched no primary Kleppmann text or 2025-2026 academic work on verifying LLM-derived projections against sources.
- I did not check whether OpenLineage now has a standard column-lineage facet. The fetched page did not mention it.

## 5. Lifecycle at scale (growth, compression, tiering, backups without deletion)

### Takeaway
Text archives of a single person's agent activity grow by gigabytes per year, not terabytes. Zstd with trained dictionaries is the right tool for many small, similar records (messages, events), and plain zstd for large transcripts. A 3-2-1-1-0 backup scheme (one immutable or offline copy, zero restore errors proven by drills) fits a never-delete policy. Remember that 3-2-1-1-0 is a vendor (Veeam) convention, not a standard.

### Cited Findings
- **Zstd dictionaries.**
  - Compression ratio on small data "improves dramatically with a dictionary". Gains are mostly in the first few KB.
  - Training works only when the samples are correlated, and a dictionary is specific to its data type.
  - Workflow: `zstd --train dir/* -o dict`, then `zstd -D dict file`.
  - Sources: [zstd README (mirror)](https://www.github.com/inikep/zstd); canonical repo github.com/facebook/zstd (benchmark numbers not retrieved)
- **3-2-1-1-0**: three copies, two media, one offsite, one offline or immutable, and zero errors in backup *verification and recovery*. "Zero errors" means a completed test restore that yields verified working data, not just a successful backup job. Vendors recommend automated restore testing. The rule originates with Veeam, and no standards body defines it. — [Veeam 3-2-1](https://www.veeam.com/blog/321-backup-rule.html); [Zmanda](https://www.zmanda.com/blog/understanding-the-3-2-1-1-0-backup-rule/); [Scality glossary](https://www.artesca.scality.com/en/glossary/3-2-1-1-0-backup-rule)

### Inferences
- **Growth estimate** (arithmetic, not sourced). Assume a heavy agent day of about 10 concurrent sessions × about 2-5 MB of JSONL transcript each, with tool outputs. That is roughly 20-50 MB/day raw, or about 7-18 GB/year raw. JSON text usually compresses 5-10× with zstd, giving about 1-4 GB/year compressed. Messages and events are small (KB each) and add negligible volume. Replace this with a measurement from the existing transcript folders (the archive snapshot in `C:\Users\volob\RyzhukArchivio`) before sizing anything.
- **Tiering.** Hot tier: SQLite with the last N months uncompressed or row-compressed, plus FTS. Warm tier: monthly immutable zstd segments (year/month/day layout, already in the archive spec), each signed and hash-listed. Cold tier: offsite immutable copies. Nothing is deleted. Projections can be rebuilt from warm segments.
- **Dictionary versioning.** Each segment must record its dictionary ID, and dictionaries are themselves archived immutably. A lost dictionary makes its segments unreadable, so back up dictionaries with the data.
- **Restore drill.** A monthly scheduled job restores a random segment from each backup copy into a temp dir. It verifies the signature and hash chain, then rebuilds one projection from it. The result is logged as an event and counts toward "0 errors".
- **Ransomware and agent safety.** The immutable copy guards not only against malware but also against a misbehaving local agent. Its credentials must never be reachable by agents.

### Gaps
- I retrieved no measured zstd dictionary ratios for JSONL or chat data, and no published size statistics for Claude Code or agent transcripts.
- I found no non-vendor source for restore-drill frequency best practice.

## 6. Legal and ethical framing (GDPR household exemption, EU AI Act, recording third parties, Italy)

### Takeaway
A private archive kept by a natural person purely for personal purposes most likely falls under the GDPR household exemption (Art. 2(2)(c), Recital 18), and the EU AI Act does not impose deployer obligations on purely personal non-professional use (Art. 2(10)). Both exemptions are read narrowly. Publication, disclosure to an indefinite number of people, or professional use (this owner's assistant also runs work tasks) breaks them. Any cloud or service provider involved is not exempt. In Italy, recording a conversation one takes part in is generally lawful, but disseminating it is not. The safe design keeps third-party content inside the owner's private sphere, never shares or publishes it, and separates professional data.

### Cited Findings
- **GDPR Art. 2(2)(c) and Recital 18.** The exemption covers processing "by a natural person in the course of a purely personal or household activity". Recital 18 states that the Regulation still applies to controllers or processors providing the means for such processing. — [Recital 18 (presencis)](https://presencis.com/regulations/gdpr/recital-18/); [Art. 2 (presencis)](https://presencis.com/regulations/gdpr/article-2/)
- **CJEU narrow reading [older].** *Lindqvist* (C-101/01, 2003) excluded publication on a website, which makes data accessible to an indefinite number of people. *Ryneš* (C-212/13, 2014) held that a camera covering even part of public space is not purely personal. — [Ryneš summary](https://www.thomashelbing.com/en/wissen/dsgvo-hub/rechtsprechung/1.4.20-eugh-rynes); [Hogan Lovells on Ryneš](https://www.hoganlovells.com/en/publications/cctv-cjeu-narrows-the-scope-of-the-household-exemption)
- Commentary: sole traders are natural persons, but their business activities are not household activities. Providers of the means are not exempt. — [Mondaq: one-man controller](https://www.mondaq.com/data-protection/1773198/one-man-controller-the-responsibility-of-individuals-under-the-gdpr)
- **New (September 2026):** the German Federal Court of Justice (BGH) referred questions on the Art. 2(2)(c) household exemption to the CJEU in two proceedings. The content of the questions was not retrieved, so watch for a ruling. — [Advant Beiten Privacy Ticker Sept 2026](https://www.advant-beiten.com/fileadmin/beiten/Newsletter/Privacy_Ticker_September_2026.pdf)
- **EU AI Act Art. 2(10):** "This Regulation does not apply to obligations of deployers who are natural persons using AI systems in the course of a purely personal non-professional activity." — [AI Act Service Desk, Art. 2](https://ai-act-service-desk.ec.europa.eu/en/ai-act/article-2)
- A Digital Omnibus redline (draft, January 2026) would fold the same exclusion into the "deployer" definition itself. Draft status only. — [Osborne Clarke Omnibus redline](https://www.osborneclarke.com/system/files/documents/26/01/26/AI_Act-_EN_Omnibus_Redline.pdf)
- Recital 13 notes that use of an AI system may affect persons other than the deployer. — [Mishcon AI navigator, recital 13](https://www.mishcon.com/eu-uk-ai-navigator/recital/no-13)
- **Italy, recording conversations [secondary; legal blogs].**
  - Italian case law holds that a participant recording a conversation between people present is not a crime. Intercepting conversations among others is unlawful.
  - The privacy violation arises from *dissemination* for purposes other than defending one's rights. A lawful recording becomes unlawful if forwarded to uninvolved people or published.
  - Cass. 11322/2018 (civil) is cited for using such recordings as evidence. Cass. 20487/2025 is cited for workplace recordings used to defend one's own rights. Another source warns that recording third parties unrelated to the matter may breach privacy.
  - Sources: [StudioCataldi](https://www.studiocataldi.it/articoli/22825-registrare-una-conversazione-di-nascosto-col-cellulare-non-e-reato.asp); [QuiFinanza on 20487/2025](https://quifinanza.it/lavoro/diritto-del-lavoro/registrazione-colleghi-cassazione/859565/); [Filodiritto](https://www.filodiritto.com/registrazioni-occulte-il-delicato-bilanciamento-della-cassazione-tra-diritto-di-difesa-e-tutela-della-riservatezza)

### Inferences
- The owner's archive mixes personal life with professional software work done with AI agents. Under the narrow reading, professional parts (clients, business contacts) may fall outside the household exemption. A `purpose` tag (personal / professional) per source, and stricter defaults for professional third-party data, reduce that risk.
- Cloud LLM calls that include third-party content make the cloud vendor a processor of that data. Recital 18 says providers of the means are not exempt. This is a further reason for the AMBER rule ("third-party content goes to the local model only, by default").
- Messages *received* by the owner (Telegram, email) are content the owner lawfully holds as a participant. Keeping them privately is consistent with the Italian participant-recording logic. Publishing, forwarding or feeding them to shared systems is the risky act. The assistant should therefore never auto-share third-party content: a share needs explicit owner action and is logged.
- "Never delete" conflicts in principle with the rights of third parties (erasure, Art. 17) *if* GDPR applies. Under the household exemption it does not. If an item ever moves out of the exemption (e.g., used professionally), the archive cannot delete, so a "suppression" overlay that excludes the item from all reads and projections is the closest compatible mechanism. This needs legal review; I found no source on it.
- AI Act: a self-built assistant for personal use is out of scope for deployer duties. If the owner later distributes the software, provider obligations could apply depending on risk class. That was not researched here.

### Gaps
- I found no EDPB or Garante guidance specifically on personal AI assistants, lifelogging or personal archives under the household exemption.
- I did not retrieve the BGH referral questions, nor any primary Cassazione text (only legal-blog summaries).
- I did not research Art. 615-bis c.p. (interferenze illecite nella vita privata) or Garante provisions on audio recording.

## 7. Measuring that memory actually improves the assistant (metrics, audits, owner reports)

### Takeaway
Measure memory along the axes that public benchmarks have standardized: extraction, multi-session reasoning, temporal reasoning, knowledge updates and abstention (LongMemEval). Run these as a private, owner-specific regression set built from the owner's own archive. Add operational governance metrics (projection freshness, quality-assertion pass rate, quarantine and poisoning flags, label coverage) to a periodic owner-facing report.

### Cited Findings
- **LongMemEval** (Wu et al., UCLA, Tencent AI Lab and UCSD; ICLR 2025).
  - It has 500 curated questions embedded in scalable chat histories and tests five abilities: information extraction, multi-session reasoning, temporal reasoning, knowledge updates and abstention.
  - Commercial assistants and long-context LLMs show about a 30% accuracy drop on sustained interactions.
  - The paper splits memory design into indexing → retrieval → reading. Its optimizations are session decomposition, fact-augmented key expansion and time-aware query expansion.
  - Data variants: S (about 40 sessions, about 115k tokens), M (about 500 sessions) and an oracle split. Retrievers tested: BM25, Contriever, Stella, GTE.
  - Sources: [arXiv 2410.10813](https://arxiv.org/abs/2410.10813); [ICLR 2025 poster](https://iclr.cc/virtual/2025/poster/28290)
- OpenLineage `dataQualityAssertions` gives a standard shape for recording pass/fail of checks per run, which can feed reports. — [OpenLineage object model](https://openlineage.io/docs/spec/object-model)
- Rehberger recommends that users regularly review saved memories, which is an argument for a periodic owner audit of long-term memory. — [Embrace The Red](https://embracethered.com/blog/posts/2025/gemini-memory-persistence-prompt-injection/)

### Inferences
- **Private eval set ("golden questions").** About 100-300 questions the owner cares about, drawn from real archive history, each with a gold answer and its supporting spans. They should cover the five LongMemEval abilities, plus *provenance correctness* (does the cited span really support the answer?) and *refusal correctness* (Secret or RED data is not leaked). Run nightly on the local model. Track recall@k of retrieval, answer accuracy and abstention precision.
- **Counterfactual A/B.** Periodically run the same tasks with memory off and with memory on, and measure task success, turns and tokens. This shows whether memory pays for itself. It fits the project's token-discipline goals.
- **Weekly owner report** (one Telegram message plus a panel page):
  - archive growth and segment signatures verified;
  - projection lag per layer and the rebuild-digest result;
  - quality-assertion pass rate by producer and contract violations;
  - new Secret/PII detections and counts by label;
  - quarantined untrusted spans and blocked memory promotions;
  - facts invalidated or stale, awaiting owner confirmation;
  - eval scores against the previous week;
  - last restore drill result.
- **Quarterly deep audit.** Sample N owner-approved facts and re-verify them against their sources. Sample N redactions to measure false negatives. Review the label rules.

### Gaps
- I found no 2025-2026 published metrics framework specific to *personal* assistant memory governance. LongMemEval is the closest primary source, and newer benchmarks (e.g., LoCoMo successors) were not retrieved in this pass.
- I found no evidence on what audit cadence is effective for single-user systems.
