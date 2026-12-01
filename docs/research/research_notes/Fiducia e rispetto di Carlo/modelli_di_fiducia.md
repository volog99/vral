# Computational trust and reputation models for Carlo (multi-entity, evolving, explainable)

Data: 2026-11-02 · Stato: note di ricerca (input di design, non prova di implementazione) · Autore: subagente di ricerca (Claude)

Legend: **[V]** = verified in a source fetched/searched this session; **[T]** = from the researcher's background knowledge of the classic literature, not re-fetched this session, verify against the cited primary source before it goes into a spec. Formulas marked [T] are the standard textbook forms of Jøsang's Subjective Logic (SL); they are well known but the exact variant names/versions should be checked in the 2016 book.

## 1. Which classic models handle uncertainty and "no data yet" best (Beta, Subjective Logic, Dirichlet, FIRE, EigenTrust, TidalTrust/MoleTrust, decay)?

### Takeaway
For a single-owner, local-first assistant, **Subjective Logic over Beta/Dirichlet evidence counts** is the best core: it is the only family that represents "no data yet" explicitly (uncertainty u = 1, falling back to a base rate a), maps 1:1 to counts Carlo already stores (the autonomy ledger is Beta-Binomial), has closed-form operators (discount, fuse) implementable in a few dozen lines of C#, and is self-explaining (r positive, s negative, u). FIRE contributes the *source architecture* (direct / role / witness / certified), EigenTrust and TidalTrust/MoleTrust are for propagating trust across a graph, and are secondary for Carlo.

### Cited Findings
- Beta reputation system (Jøsang & Ismail, Bled 2002): feedback is combined via Beta probability density functions; ratings are counted as positive/negative events and the reputation score is the expected value of the Beta distribution — [Jøsang & Ismail 2002 PDF](https://mn.uio.no/ifi/english/people/aca/josang/publications/ji2002-bled.pdf); secondary description in [Proof-of-Reputation, arXiv 2108.03542](https://arxiv.org/pdf/2108.03542) [V]
- Beta formulas [T]: with r positive and s negative observations and a uniform prior, Beta(α=r+1, β=s+1), E = (r+1)/(r+s+2); Jøsang & Ismail's rating form is Rep = (r−s)/(r+s+2) in [−1,1]. Variance = αβ / ((α+β)²(α+β+1)) — shrinks with evidence, giving a natural confidence measure — [Jøsang & Ismail 2002](https://mn.uio.no/ifi/english/people/aca/josang/publications/ji2002-bled.pdf)
- Forgetting factor λ in the beta system: older evidence is down-weighted; λ = 0 means only the latest rating matters, λ = 1 keeps all history — [Storj reputation framework write-up (informal)](https://gitea.hillion.co.uk/JakeHillion/storj/raw/branch/main/docs/datascience/reputation%20scoring%20framework.pdf); multi-agent survey notes "older ratings will carry lower weights by introducing a forgetting factor" — [AAMAS 2013](https://ifaamas.csc.liv.ac.uk/Proceedings/aamas2013/docs/p821.pdf) [V]. Update rule [T]: r ← λ·r + r_new, s ← λ·s + s_new per period (or per event: weight λ^(age)). Continuous-time equivalent [T]: weight = 2^(−Δt / half_life).
- Production tuning example: Storj chose λ = 0.987 for node audit reputation after simulation — [Storj forum](https://forum.storj.io/t/tuning-audit-scoring/14084/16) [V] (λ = 0.987 per audit ≈ effective memory 1/(1−λ) ≈ 77 events [T, arithmetic]).
- Subjective Logic opinion ω = (b, d, u, a) with b + d + u = 1; relative atomicity a(x) = [E(x) − b(x)] / u(x), i.e. projected probability E = b + a·u — [Cerutti et al. 2013, arXiv 1309.4994](https://ar5iv.labs.arxiv.org/html/1309.4994) [V]
- Evidence ↔ opinion mapping [T]: b = r/(W+r+s), d = s/(W+r+s), u = W/(W+r+s), with non-informative prior weight W = 2 (binomial). "No data" → r = s = 0 → u = 1, E = a (base rate). This is exactly Beta(r + W·a, s + W·(1−a)) — Jøsang, *Subjective Logic*, Springer 2016, DOI 10.1007/978-3-319-42337-1; draft at [Jøsang 2013 draft book](https://www.openphilanthropy.org/wp-content/uploads/Josang2013.pdf) [V that the book covers operators and trust transitivity]
- Cumulative fusion combines two opinions about the same thing as independent evidence; in evidence terms fused evidence is the sum of the sources' evidence — [Subjective Logic Encodings, arXiv 2502.12225](https://arxiv.org/pdf/2502.12225); [preprint 202609.2584 (not peer reviewed)](https://www.preprints.org/manuscript/202609.2584) [V]. Formula [T]: u = u1·u2 / (u1+u2−u1·u2), b = (b1·u2 + b2·u1) / (u1+u2−u1·u2), d analogously (equivalently r = r1+r2, s = s1+s2).
- Averaging fusion (for dependent sources, e.g. two reviews from the same outlet) [T]: b = (b1·u2 + b2·u1)/(u1+u2), u = 2·u1·u2/(u1+u2) — [Jøsang fusion papers, e.g. jim2015](https://mn.uio.no/ifi/english/people/aca/josang/publications/jim2015-fusion.pdf)
- Trust discounting: increases the uncertainty of an advisor's opinion according to how much the advisor is trusted — [arXiv 2502.12225](https://arxiv.org/pdf/2502.12225); discounted belief/disbelief are the trust-weighted values with the remainder moved to uncertainty — [preprint 202609.2584](https://www.preprints.org/manuscript/202609.2584) [V]. Formula (probability-sensitive discount, 2016 book) [T]: with p = E(ω_A→B) = b_AB + a_AB·u_AB: b = p·b_Bx, d = p·d_Bx, u = 1 − p·(b_Bx + d_Bx), a = a_Bx. Older "uncertainty-favouring" form [T]: b = b_AB·b_Bx, d = b_AB·d_Bx, u = d_AB + u_AB + b_AB·u_Bx.
- Caveat on SL operators: Cerutti et al. show several SL discount/fusion operators fail desirable properties for context-dependent trust (discounting satisfies 2 of their 4 requirements, cumulative fusion 1, averaging fusion 0) and derive a new geometric operator — [arXiv 1309.4994](https://ar5iv.labs.arxiv.org/html/1309.4994) [V]; another source notes fusion can give unreasonable results in some cases — [koreascience](https://koreascience.or.kr/article/JAKO201502152089387.pdf) [V, snippet only]. Trust revision under conflicting sources: Jøsang, Ivanovska & Muller 2015 — [jim2015-fusion.pdf](https://mn.uio.no/ifi/english/people/aca/josang/publications/jim2015-fusion.pdf) [V title/topic only].
- Dirichlet (multi-valued) reputation [T]: k rating levels with counts r_i, base rates a_i, prior weight W (= k for uniform, or 2 in SL multinomial opinions): E[p_i] = (r_i + W·a_i) / (W + Σ_j r_j); uncertainty u = W / (W + Σ r_j). Lets Carlo keep e.g. {excellent, ok, late, wrong, harmful} rather than binary — Jøsang & Haller, "Dirichlet Reputation Systems", ARES 2007 (URL not fetched).
- FIRE (Huynh, Jennings, Shadbolt; JAAMAS 13(2):119–154, 2006) integrates four sources: interaction trust (direct experience), role-based trust, witness reputation and certified reputation (third-party references the trustee itself carries); certified reputation was added because direct and witness data are often missing; includes a reporter-credibility model against inaccurate witnesses — [Imperial Spiral record](https://spiral.imperial.ac.uk/entities/publication/94a5f292-2564-4767-ba91-ce764fd5f776); [Southampton ECAI 2004](https://eprints.soton.ac.uk/259559/1/dong-ecai2004.pdf) [V]. FIRE's per-component reliability [T]: each component value is a weighted mean of ratings with recency weight ω = exp(−Δt/λ) and a "reliability" from number of ratings and their deviation; final trust = weighted sum of components by coefficient × reliability.
- EigenTrust (Kamvar, Schlosser, Garcia-Molina, WWW 2003) [T]: local trust c_ij = max(sat_ij − unsat_ij, 0) / Σ_j max(·,0); global t = (1−α)·Cᵀ·t + α·p, where p is a distribution over pre-trusted peers — [paper](https://nlp.stanford.edu/pubs/eigentrust.pdf) (URL not fetched).
- TidalTrust (Golbeck 2005) and MoleTrust (Massa & Avesani 2007) [T]: local, path-based propagation from the source; TidalTrust uses only shortest paths and only edges at or above the strongest-path threshold, with t_s→sink = Σ_j t_s→j·t_j→sink / Σ_j t_s→j; MoleTrust walks to a maximum horizon depth and ignores edges below a threshold (commonly 0.6). Both produce no value (not 0) when no path exists — good "no data" semantics but no uncertainty value (sources not fetched this session).

### Inferences
- Best "no data yet" handling ranking: SL/Dirichlet (explicit u and base rate) > Beta (variance only) > FIRE (reliability per component, ad hoc) > TidalTrust/MoleTrust (undefined if no path) > EigenTrust (cold-start nodes get ~0 or teleport mass, indistinguishable from "distrusted").
- Carlo already stores Beta counts for its own autonomy ledger, so storing (r, s, a, W, last_update) per (entity, dimension, context) row in SQLite makes every SL operator available with no ML. Decisions should use a **lower bound** (Beta quantile or E − k·σ) — the same pattern as the existing upper-bound-on-error-rate ledger, so one decision rule applies to Carlo and to everyone else.
- Base rate a is where priors live: per entity *type* (e.g. "unknown e-commerce site" a = 0.4, "owner's family member" a = 0.8, "PEC-certified Italian public body" a = 0.7). Learn a per type from the population of entities of that type (empirical Bayes) — simple and explainable.
- Use cumulative fusion for independent evidence streams (direct outcomes + independent witnesses) and averaging fusion when sources share a cause (several articles from one press release; several reviews on one platform).
- Decay: event-time exponential decay toward the prior (r, s shrink, u grows back), not toward 0.5, so stale trust becomes *uncertain* rather than *neutral*. Different half-lives per dimension (integrity decays slowly; availability/reliability of a website fast).

### Gaps
- Exact operator variants and naming (e.g. "trust discounting" vs "probability-sensitive discounting", "aleatory/epistemic cumulative fusion") could not be confirmed against the 2016 book text this session (PDFs returned binary); verify there.
- No head-to-head empirical comparison of Beta vs SL vs FIRE on a personal-assistant-like workload was found.

## 2. Multi-dimensional and context-specific trust

### Takeaway
Use Mayer-Davis-Schoorman's ability / benevolence / integrity as the backbone, plus reliability/predictability as an observable behavioural dimension, each as its own SL opinion keyed by context (topic or action type). Never collapse to one stored score; derive a decision score per use case from the dimensions that matter for that decision.

### Cited Findings
- Mayer, Davis & Schoorman (1995): trustworthiness = ability (skill for the expected tasks), benevolence (degree to which the trustee seems to care about the trustor's interests), integrity (perceived adherence to principles) — [CHAI-T, arXiv 2404.01615](https://arxiv.org/pdf/2404.01615); these are the trustor's perceptions and can be wrong — [arXiv 2401.08064](https://arxiv.org/pdf/2401.08064) [V]
- The ABI model is called "particularly suitable for computational implementations", contrasted with Marsh (1994) where trust is a probability that the trustee acts non-harmfully — [arXiv 2603.05839](https://arxiv.org/pdf/2603.05839) [V]
- Agent implementations: ICAART 2016 agents with integrity, benevolence and ability dimensions and trust beliefs about teammates — [scitepress 2016](https://www.scitepress.org/Papers/2016/58259/58259.pdf); Leeftink et al. ICAART 2025 model competence, benevolence and integrity as components of agent trustworthiness — [scitepress 2025](https://scitepress.org/Papers/2025/131525/131525.pdf) [V]
- Dynamic weighting: the weight of ability vs benevolence in perceived trustworthiness changes as the relationship develops — [U. Porto repository](https://repositorio-aberto.up.pt/handle/10216/67963?mode=full) [V]
- Empirical caution: ability manipulations diverged from integrity/benevolence, while integrity and benevolence converged — the three are only partly separable in human judgement — [NYU IFP](https://ifp.nyu.edu/?p=1646017) [V, secondary]
- Context: Cerutti et al. separate trustworthiness T (from statistical observations) from a context confidence C computed from a similarity between the current and observed contexts, and combine them with a new operator such that belief in the result never exceeds belief in T — [arXiv 1309.4994](https://ar5iv.labs.arxiv.org/html/1309.4994) [V]
- Hu & Rong recommend "multidimensional scores" and decay rather than a single reputation number — [arXiv 2511.03434](https://arxiv.org/html/2511.03434v1) [V]

### Inferences
- Proposed schema: `trust_opinion(entity_id, dimension, context, r, s, base_rate, W, half_life, updated_at)` with dimensions {competence, integrity/honesty, benevolence/intent-toward-owner, reliability (does what it says, on time), predictability (low variance)} and contexts as a small hierarchy (e.g. `finance > payments`, `medical`, `tech > dotnet`). Lookup falls back up the context tree with extra discounting (Cerutti-style: belief in a parent-context opinion transferred to a child is capped and its uncertainty raised by a similarity factor in [0,1]).
- Mapping evidence → dimension is the hard, domain part: a late delivery hits reliability, a lie hits integrity, a wrong technical answer hits competence in that topic only. Each evidence item should carry its dimension(s) and context explicitly; an LLM can *propose* the tagging but the update should be deterministic and logged.
- "Respect" (owner's word) is better modelled as a separate, slow-moving derived view (integrity + benevolence over long horizons, plus owner-declared stance) than as a sixth statistical dimension — inference, no source found.

### Gaps
- No validated, standard mapping from event types to ABI dimensions for software agents was found; must be designed.
- Predictability as a dimension (variance of outcomes) is common in HCI literature but no computational formula source was fetched; Dirichlet entropy or Beta variance are natural candidates [T].

## 3. Propagation and transitivity, limits, Sybil resistance and manipulation robustness

### Takeaway
Transitivity should be shallow (1–2 hops), explicitly discounted (SL discount per hop, so uncertainty grows), anchored at the owner (personalized, not global), and never sufficient alone for high-impact actions. Global eigenvector methods (EigenTrust, PageRank) are not Sybil-proof; personalized methods are better but still attackable.

### Cited Findings
- EigenTrust is not Sybil-proof despite claims of collusion resistance — [Traupman, Berkeley EECS-2007-75](https://www2.eecs.berkeley.edu/Pubs/TechRpts/2007/EECS-2007-75.pdf) [V]
- Sybil attacks are especially powerful against global mechanisms (global hitting time, PageRank) and still effective against personalized PageRank; Personalized Hitting Time is proposed as very robust — [Liu et al., AAMAS 2016](https://econcs.seas.harvard.edu/resource/liuaamas16pdf) [V]
- Personalized PageRank is biased toward the trusted node's vicinity; spreading reset probability over a set of trusted seeds mitigates this — [arXiv 1903.05900](https://arxiv.org/pdf/1903.05900) [V]
- Reliability of graph-ranking trust decreases with distance from the reference nodes — [Graph Ranking and the Cost of Sybil Defense, arXiv 1803.05001](https://arxiv.org/pdf/1803.05001) [V]
- Monte Carlo personalized PageRank for trust in Tribler P2P, evaluated for Sybil resistance — [arXiv 1903.05900](https://arxiv.org/pdf/1903.05900) [V]
- Reputation weaknesses in agent ecosystems: slow to build, collusion and false reports, cold start, lags behaviour; cheap pseudonyms enable Sybils and ballot-stuffing; whitewashing (rejoin under a new identity) mitigated by persistent identities, entry deposits and credential prerequisites — [Hu & Rong, arXiv 2511.03434](https://arxiv.org/html/2511.03434v1) [V]
- Mitigations recommended there: weighting by rater trust, anomaly detection for correlated feedback, decay, automatic escalation when scores drop; reputation "ranks agents but never replaces proofs" — [arXiv 2511.03434](https://arxiv.org/html/2511.03434v1) [V]
- FIRE's reporter-credibility model addresses inaccurate witnesses — [Imperial Spiral](https://spiral.imperial.ac.uk/entities/publication/28c5462a-a51d-449a-af31-8ef1653f8407) [V]; unfair-rating handling surveyed in [arXiv 1306.4999](https://arxiv.org/pdf/1306.4999) [V title only]
- Model-based Sybil detection in production: Human Passport (ex Gitcoin Passport) scores an Ethereum address 0–100 from transaction history; lower scores trigger extra verification; the cutoff is set by each integrator — [Human Passport docs](https://support.passport.human.tech/model-based-detection); [Gitcoin guide](https://support.gitcoin.co/gitcoin-knowledge-base/gitcoin-passport/guide-to-model-based-detection); used to defend Gitcoin Grants GG23 — [human.tech blog](https://human.tech/blog/defending-gitcoin-grants) [V]. A "20 points" humanity threshold appears only in an unsourced course page — treat as unreliable [V].

### Inferences
- For Carlo the graph is small and owner-centred: propagation = SL discount along owner → (person/org Carlo trusts as advisor) → target, max 2 hops, then cumulative fusion across *independent* paths, averaging fusion across paths that share an intermediary. Uncertainty growth per hop is the attenuation; no extra ad-hoc decay factor needed.
- Advisor trust must be its own context ("trust as recommender about X"), separate from functional trust, as in SL's referral vs functional trust distinction [T, Jøsang book].
- Anti-impersonation is an *identity binding* problem, not a reputation problem: trust attaches to a verified identifier (phone number + SIM-verified contact, email domain with DKIM/DMARC alignment, DID/VC, code-signing key), and a new identifier claiming to be a known entity starts at the type's base rate with u = 1 until bound — inference consistent with Hu & Rong's persistent-identity mitigation.
- Whitewashing defence for Carlo: unknown entities start at a cautious base rate (newcomer ≤ average), so dropping a bad identity never helps — classic result [T, Friedman & Resnick "social cost of cheap pseudonyms", cited by Hu & Rong].
- Fake reviews: treat each platform as one (averaging-fused) source with its own learned reliability, rather than counting each review as independent evidence.

### Gaps
- No recent (2024–2026) benchmark of Sybil resistance for SL-style local propagation was found.
- TidalTrust/MoleTrust robustness numbers not retrieved this session.

## 4. Explainability, provenance, calibration and evaluation

### Takeaway
Evidence-count models are inherently explainable: every score decomposes into a list of dated, weighted evidence items with source and dimension. Evaluate the trust model like a forecaster: does trust predict the next outcome (Brier score / log loss / reliability diagram, ECE), and is the lower bound violated no more often than its nominal rate?

### Cited Findings
- SL opinions carry belief, disbelief and uncertainty explicitly, and fused evidence is the sum of source evidence — so a score can be shown as "r positive, s negative, uncertainty u, base rate a" — [arXiv 2502.12225](https://arxiv.org/pdf/2502.12225) [V]
- Hu & Rong: append-only logs, random output audits, immutable audit trails at higher tiers — [arXiv 2511.03434](https://arxiv.org/html/2511.03434v1) [V]
- Calibration metrics in use for LLM confidence: ECE and informativeness across prompt methods — [Yang et al., review](https://themoonlight.io/review/on-verbalized-confidence-scores-for-llms) [V, secondary]; calibration proposed as a first-class evaluation criterion — [arXiv 2609.26489](https://arxiv.org/pdf/2609.26489) [V]
- OpenSSF Scorecard exposes boolean "probes" under 0–10 "checks" so consumers can apply their own risk policy — an explainability pattern (raw facts + transparent aggregation) — [OpenSSF blog](https://openssf.org/?p=5890); [Scorecard docs index](https://docsearch.algolia.com/mcp/docs/repo/ossf/scorecard) [V]

### Inferences
- Per-evidence record: `evidence(id, entity_id, dimension, context, polarity/level, weight, observed_at, source_kind {direct_outcome, owner_statement, witness, credential, registry, platform_review}, source_entity_id, provenance_ref (message id, URL, tool-call id, hash), extracted_by {rule, llm:model@version}, superseded_by)`. Score at time t = fold over evidence with decay; "why" = top contributing items sorted by |weight × decay| plus the base rate and its origin. Modelled on W3C PROV entity/activity/agent (spec not fetched this session [T]).
- Evaluation loop: before each owner-confirmed outcome, log the predicted E and lower bound; compute rolling Brier score and a reliability diagram per entity type; alarm if the 5%-lower-bound is breached more than ~5% of the time (coverage check).
- Owner override is evidence, not an edit: an owner statement ("I don't trust Marco about money") is a high-weight evidence item in that context, visible and reversible.

### Gaps
- No standard testbed for personal-assistant trust models found; the classic ART testbed (Fullam et al. 2005) is for agent reputation competitions [T, not fetched].

## 5. Recent work on trust in LLM-agent ecosystems (agent-to-agent, MCP/tool reputation, VCs, DIDs, web of trust)

### Takeaway
2025–2026 consensus: no single mechanism suffices; combine Brief (credentials), Proof (signatures/attestations), Constraint (sandbox, least privilege) and Reputation as a ranking signal, tiered by action risk. MCP server reputation is immature (third-party scorers with unverified methodology). VC 2.0 is a W3C Recommendation and the right container for attestations Carlo receives or issues.

### Cited Findings
- Hu & Rong (Oxford / NYU Shanghai, Nov 2025) classify agent trust into six models — Brief, Claim, Proof, Stake, Reputation, Constraint — and conclude "no single mechanism suffices"; recommend trustless-by-default for high-impact actions and a T0–T3 tiered blueprint (T0: claims/briefs, reputation may route but not gate; T1: signed intents, scoped reversible permissions; T2: proofs/quorum, deny-by-default time-boxed privileges; T3: regulatory credentials, multi-sig/human-in-the-loop, hard limits) — [arXiv 2511.03434](https://arxiv.org/html/2511.03434v1) [V]
- Same paper: A2A AgentCards are self-declared Claims; AP2 mandates are verifiable credentials capturing per-transaction user authorization (attest authorization, not reasoning correctness); ERC-8004 "Trustless Agents" has identity, reputation and validation registries with stake-backed validation via re-execution, TEE or ZK — [arXiv 2511.03434](https://arxiv.org/html/2511.03434v1) [V]
- Same paper: "continuous non-accumulating trust": re-baseline after model or ownership changes, decay stale credentials, put updated agents on probation — [arXiv 2511.03434](https://arxiv.org/html/2511.03434v1) [V] (matches Carlo's existing "evidence decays on model/prompt/tool change" design).
- Survey of trustworthy LLM agents (Mar 2025) organized by LLM core, memory, tools; flags cooperative attacks by multiple malicious agents — [arXiv 2503.09648](https://arxiv.org/pdf/2503.09648v1) [V]
- LLMs' trust judgements about humans track trustworthiness fairly closely but show biases by age, religion, gender, especially in finance scenarios (43,200 simulated experiments) — [arXiv 2504.15801](https://arxiv.org/abs/2504.15801v1) [V] → do not let the LLM produce trust scores about people directly.
- Trust-aware LLM negotiators identify an adversary within a few games, but trust only helps when agents are guided to use it — [NeurIPS 2026 listing](https://neurips.cc/virtual/2026/176561) [V, listing only]; attention-based message- and agent-level trust management for LLM multi-agent systems — [NeurIPS 2026 poster](https://neurips.cc/virtual/2026/poster/149022) [V, listing only]
- Official MCP registry (late 2025 analysis): anyone can publish, no code review, no security audit, no reputation system, no verified badges/ratings/maintainer trust — [registry security analysis](https://glama.ai/mcp/servers/@portel-dev/ncp/blob/290845e3bef09f59d08c3e58660d36de9fb0b3d8/docs/REGISTRY-SECURITY-ANALYSIS.md) [V]
- Third-party MCP trust scorers exist (CraftedTrust "7-factor", Dominion Observatory 0–100 behavioural score over 4,500+ servers, Apify deterministic risk scoring from registry+npm+GitHub, trust-oracle A–F grade with tool-definition drift detection against rug-pulls) but methodology/adoption is unverified, some have near-zero adoption — [CraftedTrust](https://mcpservers.org/servers/mcp-craftedtrust-com); [Dominion Observatory](https://glama.ai/mcp/servers/c69o9fwdy1); [Apify scorer](https://apify.com/george.the.developer/mcp-server-registry-scorer); [trust-oracle](https://www.getdrio.com/mcp/io-github-new1direction-trust-oracle/md); [TrustScoreAgent](https://enterprisedna.co/directories/mcp/trustscoreagent-trustscoreagent) [V, self-descriptions]
- W3C VC Data Model 2.0: Proposed Recommendation 2025-03-20; reported Recommendation 2025-05-15 (third-party report, W3C canonical page not seen); 2.0 does not mandate one securing mechanism, so SD-JWT vs Data Integrity implementations may not interoperate; three-party issuer/holder/verifier model — [W3C PR](https://w3c.github.io/vc-data-model/transitions/2025/PR/); [W3C VC Overview, Aug 2025](https://www.w3.org/TR/2025/NOTE-vc-overview-20250825/); [Start with Identity](https://startwithidentity.com/blog/2025-05-15-w3c-publishes-verifiable-credentials-data-model-2-0-as-a-recommendatio/) [V]
- OpenSSF Scorecard for software components: ~18 default checks scored 0–10 from boolean probes; aggregate weighted by risk tier (reported Critical 10, High 7.5, Medium 5, Low 2.5 — secondary source, not confirmed against the repo); code review, branch protection and dependency updates weigh more than packaging/licence; configurable weights — [x-cmd](https://x-cmd.com/install/scorecard/); [Apiiro](https://apiiro.com/glossary/openssf-scorecard/); [Chainguard](https://www.chainguard.dev/unchained/wolfis-upstream-security-inspection-scanning-with-openssf-scorecard); [OpenSSF blog](https://openssf.org/?p=5890) [V]

### Inferences
- For MCP servers/tools Carlo should compute its own trust: prior from static signals (Scorecard checks of the repo, signed releases, publisher identity/verified namespace, tool-definition hash pinned at approval) as a *base rate*, then direct evidence from its own tool-call outcomes (success, schema violations, unexpected side effects, tool-description drift = integrity evidence, strong negative). Third-party MCP scores at most as low-weight witness evidence.
- Hu & Rong's T0–T3 maps well onto Carlo's autonomy tiers: trust scores may *route and rank* at every tier but only *gate* at low tiers; payments and identity actions remain gated by mandates (AP2-style VCs), constraints and owner confirmation regardless of score.
- VC 2.0 as evidence type "certified reputation" (FIRE's fourth source): a verified credential (e.g. EU digital identity wallet attestation, PEC, company VAT registry) sets identity binding and raises the base rate; it does not by itself raise competence or benevolence.

### Gaps
- Exact VC 2.0 Recommendation date not confirmed on a W3C page; ERC-8004 status (draft vs final) not checked.
- No production-grade, peer-reviewed MCP server reputation system found as of Nov 2026; Kleros (decentralized arbitration) not researched in this session.
- EU-specific signals (EUDI wallet, eIDAS 2.0 qualified attestations) relevant to an Italian owner were not researched here.

## 6. AI self-trust: calibration, metacognition, confidence estimation

### Takeaway
LLM verbalized confidence is often overconfident and prompt-sensitive, and token-probability calibration does not transfer to verbalized confidence. Carlo's self-trust should therefore rest on *outcome-based* evidence (its existing Beta-Binomial autonomy ledger, which is an SL opinion about itself), with verbalized confidence used at most as a feature whose own calibration is tracked.

### Cited Findings
- Standard survey: Geng et al., NAACL 2024, white-box vs black-box confidence estimation; no single benchmark across tasks/domains — [ACL Anthology](https://preview.aclanthology.org/setup/2024.naacl-long.366); [arXiv 2311.08298](https://arxiv.org/html/2311.08298v2) [V]
- UQ survey (arXiv 2412.05563): self-verbalized confidence is worse calibrated in low-resource languages; RL fine-tuning to align stated confidence with accuracy — [arXiv 2412.05563](https://arxiv.org/pdf/2412.05563) [V]
- Verbalized confidence effectiveness depends heavily on prompt design (17 prompt methods, ECE) — [review of Yang et al.](https://themoonlight.io/review/on-verbalized-confidence-scores-for-llms) [V, secondary]
- A model can have calibrated token probabilities but poorly calibrated verbalized confidence, or vice versa — [arXiv 2609.26489](https://arxiv.org/pdf/2609.26489) [V]
- Groot et al. (TrustNLP 2024) reported mean verbalized-confidence ECE > 0.377 for GPT-3/3.5/Vicuna — [blog summary](https://beancount.io/bean-labs/research-logs/2026/07/09/confidence-estimation-calibration-llms-survey) [V secondary, not confirmed against paper]
- Hu & Rong: re-baseline trust after model change; updated agents on probation — [arXiv 2511.03434](https://arxiv.org/html/2511.03434v1) [V]

### Inferences
- Unify: Carlo's per-action-type ledger *is* `trust_opinion(entity=Carlo, dimension=competence/reliability, context=action_type)`; the same SL code, decay and lower-bound rule serve self-trust and trust in others, and the panel can show both with the same "why" view.
- Treat each (model, prompt-version, tool-version) as a sub-identity of Carlo: on change, discount old evidence through a "same-agent similarity" opinion (SL discount) instead of deleting it — uncertainty rises, history remains auditable.
- Track a second-order opinion: calibration of Carlo's verbalized confidence per context (Brier of stated vs realized). Only when that is well calibrated may stated confidence modulate autonomy, and only downward (ask the owner when Carlo says it is unsure).

### Gaps
- No source fetched on conformal prediction or selective prediction for LLM agents (relevant for guaranteed abstention rates); worth a follow-up.
- No evidence found on how well self-trust from outcome ledgers transfers across model upgrades (empirical transfer rates).
