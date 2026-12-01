# Classifying an ever-growing personal and agent archive: facets, vocabularies, automatic self-maintaining tagging (2025-2026)

Scope: the classification layer on top of Ryzhuk.Assistant's immutable verbatim archive (year/month/day). The archive holds messages, actions, events, file changes, decisions and errors of one owner and their agents. It is local-first (.NET 10, SQLite, Ollama plus Claude cloud), and the content is mostly Italian with English code.
Research date: 2026-10-31. "Foundational" marks pre-2024 work. Each URL is the one actually retrieved or surfaced in this session. Points taken only from search snippets, not full-text reads, are flagged.

## 1. Faceted classification theory applied to personal data and lifelogs (PMEST, which facets, how many)

### Takeaway
Ranganathan's PMEST (foundational, 1930s onward) is still the base model. Analyse each item into independent facets, combine them by synthesis, and let facets be optional per item. Later practice kept the method and dropped the dogma of "five and only five" categories. For a personal and agent archive this means a small fixed set of orthogonal facets, each with its own controlled vocabulary, with absent facets allowed. PIM evidence (section 3) puts time, people and type/kind at the top of what users remember.

### Cited Findings
- PMEST has five fundamental categories. Personality is the focal subject. Matter is the material the subject is made of. Energy is any action that occurs with respect to the subject. Space is location. Time is the period. — [Wikipedia: Faceted classification](https://en.wikipedia.org/wiki/Faceted_classification); [Wikipedia: Colon classification](https://en.wikipedia.org/wiki/Colon_classification)
- Facet analysis has two steps. Analysis breaks a subject into its basic concepts, and synthesis recombines them to describe the document. Each facet gets its own indicator symbol, so a class number is built by combining facets. — [Wikipedia: Colon classification](https://en.wikipedia.org/wiki/Colon_classification); [ISKO Encyclopedia: Facet analysis](https://isko.org/cyclo/facet_analysis)
- The PMEST citation order runs from most concrete to least: P is the most concrete and T the most abstract. — [INFLIBNET: Fundamental categories, facet sequence, citation order](https://ebooks.inflibnet.ac.in/lisp2/chapter/fundamental-categories-facets-and-facet-analysis-principles-of-facet-sequence-or-citation-order/)
- Facets are optional per item. A document on "acid analysis" has only P (acid) and E (analysis). — [INFLIBNET (same chapter)](https://ebooks.inflibnet.ac.in/lisp2/chapter/fundamental-categories-facets-and-facet-analysis-principles-of-facet-sequence-or-citation-order/)
- The facet-analytic method was widely accepted, but "only a few believed the doctrine of five and only five fundamental categories". The CC 7th edition (1987) was criticised as confusing and inconsistent. — [Wikipedia: Colon classification](https://en.wikipedia.org/wiki/Colon_classification)
- The ISKO and KU "facet-analytic paradigm" overviews treat facets as mutually exclusive, jointly exhaustive groupings, each derived by a single principle of division. — [ISKO: Facet analysis](https://isko.org/cyclo/facet_analysis); [KU Lifeboat: Facet and facet analysis](https://arkiv.inf.ku.dk/KoLifeboat/CONCEPTS/facet_and_facet_analysis.htm) (read through search snippets only)
- Lifelog and PIM retrieval research found that people remember many attributes of their own items, often time, people, file type and use, and that this is an argument for rich metadata. — [Dumais, WWW 2007 panel slides](https://www.cs.nuim.ie/~lkelly/DS2010/SusanDumaisPresentation.pdf); [Exploring Memory Cues ... LifeLog Archives (DCU)](https://doras.dcu.ie/15904/1/Exploring_Memory_Cues_to_Aid_Information_Retrieval_from_Personal_LifeLog_Archives.pdf) (search snippet)
- The 2025 TaxoAdapt paper classifies each document along several independent dimensions (for papers: methodology, tasks, evaluation metrics, benchmarks) rather than into one tree. This is a modern, LLM-era confirmation of multi-facet design. — [TaxoAdapt, arXiv 2506.10737, ACL 2025](https://arxiv.org/abs/2506.10737)

### Inferences
- PMEST maps onto the archive facets as follows.
  - P (focal entity) maps to **project** and **artifact** (file, repo, task ID).
  - M maps to **artifact kind / media type** (message, diff, log, PDF).
  - E maps to **activity type** (the action verb: wrote, ran test, decided, failed, reviewed).
  - S maps to **place** (physical location, or more usefully the machine, worktree or cloud run).
  - T maps to **time**, which the archive already supplies through its year/month/day layout.
- The archive also needs facets that PMEST does not have: **actor** (owner, Carlo or Coordinatore, subagent, cloud run, local model), **topic**, **sensitivity**, **provenance/trust** (verbatim, derived, LLM-inferred, human-confirmed) and **outcome** (success, failure, partial, pending).
- A practical ceiling is 8–10 first-class facets, each with a short, flat or shallow vocabulary. Time, actor, project and activity can be derived deterministically from event metadata. Kind, sensitivity and provenance are mostly deterministic too. Only **topic** and **outcome** (and sometimes project) need ML. Facets beyond about 10 get sparse values and become hard to keep consistent.
- PMEST's citation order (concrete to abstract) gives a natural default sort and grouping order for a UI: project/artifact, then activity, then time.

### Gaps
- No 2025-2026 empirical study was found that answers how many facets is too many for a personal archive. The 8–10 ceiling above is an inference, not a measured result.
- NTCIR Lifelog and LSC (Lifelog Search Challenge) facet schemes were not retrieved in this session.

## 2. Standards for vocabularies and metadata (SKOS, Dublin Core, Schema.org, PROV-O, Getty/LoC governance)

### Takeaway
Model every facet vocabulary as a SKOS ConceptScheme, giving each concept a stable opaque URI or ID, one prefLabel per language (it plus en), altLabels and hiddenLabels for synonyms and misspellings, direct `broader` links only, and change/history notes. Describe archive events with Schema.org `Action` (agent, object, result, instrument, actionStatus, error, start and end times). Describe derivation with PROV-O (Entity, Activity, Agent; wasGeneratedBy, wasDerivedFrom), so that every tag is a derived entity pointing back to the raw item and to the classifier run that produced it. Getty shows the governance pattern for retired concepts: an obsolete concept is never deleted. It is kept with minimal data and pointed to its successor with `dct:isReplacedBy`.

### Cited Findings
**SKOS** (W3C Recommendation, 18 Aug 2009, foundational but still current) — [SKOS Reference](https://www.w3.org/TR/skos-reference/)
- `skos:ConceptScheme` is disjoint with `skos:Concept`. `hasTopConcept` and `topConceptOf` mark the roots. `inScheme` has no stated domain, so there is no way to "close the boundary of a concept scheme". — [SKOS Reference](https://www.w3.org/TR/skos-reference/)
- prefLabel, altLabel and hiddenLabel are pairwise disjoint. A resource has "no more than one value of skos:prefLabel per language tag". hiddenLabel exists for text-index search and is not displayed. — [SKOS Reference](https://www.w3.org/TR/skos-reference/)
- `skos:notation` takes a typed literal and is by convention unique within a scheme. A notation of this kind fits a stable short code. — [SKOS Reference](https://www.w3.org/TR/skos-reference/)
- broader and narrower are not transitive and by convention state only direct links. broaderTransitive and narrowerTransitive are used for inference. `related` is symmetric, not transitive, and disjoint with broaderTransitive. — [SKOS Reference](https://www.w3.org/TR/skos-reference/)
- `exactMatch` is transitive and a sub-property of `closeMatch`. closeMatch is deliberately not transitive, "to avoid compound errors" across schemes. broadMatch and narrowMatch are sub-properties of broader and narrower. — [SKOS Reference](https://www.w3.org/TR/skos-reference/)
- There are seven note properties: changeNote, definition, editorialNote, example, historyNote, scopeNote and note. They are the built-in place to record why a concept changed. — [SKOS Reference](https://www.w3.org/TR/skos-reference/)
- Collections (`skos:Collection`, `OrderedCollection`) group concepts without putting them in the hierarchy. — [SKOS Reference](https://www.w3.org/TR/skos-reference/)

**Getty vocabularies governance** (AAT, TGN, ULAN LOD)
- An obsolete subject is one moved out of the publishable hierarchy or merged into another, with the successor given by `dct:isReplacedBy`. Example: "Buncheong" was merged into "Punch'ong". — [GVP ontology (archived)](https://akswnc7.informatik.uni-leipzig.de/dstreitmatter/archivo/vocab.getty.edu/ontology/2020.08.17-182902/ontology_type%3DgeneratedDocu.html); [Getty: AAT semantic representation](https://www.getty.edu/research/tools/vocabularies/lod/aat_semantic_representation.pdf) (search snippets)
- So that client data does not dangle, Getty still publishes minimal triples for retired subjects: the label, the scheme and an end date. — [Getty Vocabularies LOD](https://getty.edu/research/tools/vocabularies/lod); [Alexiev, CIDOC talk](https://www.getty.edu/research/tools/vocabularies/cidoc_alexiev_getty_vocabs_lod.pdf) (search snippets)
- A 2014 talk reported AAT obsolete subjects at 4.4% of valid subjects, presented as a sign of healthy editorial activity. — [Alexiev ITWG tech update 2014](https://www.getty.edu/research/tools/vocabularies/alexiev_itwg_tech_update_2014.pdf) (search snippet, foundational)
- The 2004 SKOS mapping draft already envisaged "replaced by" plus a deprecation date for deprecated terms. — [W3C SKOS Mapping 2004 draft](https://www.w3.org/2004/02/skos/mapping/spec/2004-11-11.html) (foundational)

**Schema.org Action**
- Action properties are agent, object, result, instrument, participant, actionStatus (ActionStatusType), startTime, endTime, error (for failed actions; "consider the Error type"), target, location, provider and actionProcess. — [schema.org/Action](https://schema.org/Action)
- Subtypes include AssessAction, CreateAction, UpdateAction, SearchAction, OrganizeAction, InteractAction, TransferAction, ControlAction, ConsumeAction, FindAction and AchieveAction. — [schema.org/Action](https://schema.org/Action)

**PROV-O** (W3C Recommendation, 30 Apr 2013, foundational)
- The core classes are prov:Entity, prov:Activity and prov:Agent. Shortcut relations wasGeneratedBy (Entity to Activity) and wasDerivedFrom (Entity to Entity) have qualified forms, Generation and Derivation, that carry extra detail. — [W3C blog: The PROV ontology, an update](https://www.w3.org/blog/2012/the-prov-ontology-an-update); [PROV-O (archived copy)](https://akswnc7.informatik.uni-leipzig.de/dstreitmatter/archivo/w3.org/ns--prov-o/2020.06.10-215645/ns--prov-o_type%3DgeneratedDocu.html); [CASRAI: PROV-O](https://www.casrai.org/dictionary/term/prov-o)

### Inferences
- Concrete pattern for SQLite:
  - `concept(id TEXT PK /* opaque, e.g. topic:0042 */, scheme, notation, status ∈ {active, deprecated, merged, split}, replaced_by NULL, created_at, deprecated_at)`
  - `concept_label(concept_id, lang ∈ {it,en}, kind ∈ {pref,alt,hidden}, text)`
  - `concept_rel(src, rel ∈ {broader,related,exactMatch,closeMatch}, dst)`
  - `concept_note(concept_id, kind ∈ {scope,change,history,editorial}, text, at)`

  This is SKOS in relational form, with no need to run RDF.
- hiddenLabel is the natural home for Italian misspellings, abbreviations and English code identifiers (for example "worktree", "wt", "albero di lavoro"). These feed full-text search and the entity linker without cluttering the UI.
- Use exactMatch only to link a local concept to an external ID (a Wikidata QID, a GitHub repo URL). Use closeMatch for fuzzy correspondences between concepts, because closeMatch does not chain errors transitively.
- Each archive event maps to a Schema.org Action with agent = actor, object = artifact, instrument = tool or model, actionStatus/error = outcome. Each classification output maps to a PROV Entity, wasGeneratedBy a "classifier run" Activity, wasAssociatedWith an Agent (model name plus version or prompt hash), and wasDerivedFrom the raw item.
- Dublin Core (dcterms) supplies the cheap common fields: created, creator, subject, type, format, isReplacedBy, and so on. Getty's `dct:isReplacedBy` is itself a Dublin Core term, so it doubles as the redirect property.

### Gaps
- The DCMI Terms page and the full Getty LOD documentation were not fetched this session. The Getty details come from search snippets of Getty PDFs, so the exact current wording should be checked at [Getty LOD](https://getty.edu/research/tools/vocabularies/lod).
- Library of Congress (LCSH) change-management practice was not researched.
- ISO 25964 (thesaurus standard) was not retrieved.

## 3. Personal knowledge-management practice and PIM re-finding evidence (PARA, Zettelkasten, Johnny.Decimal, tags vs folders; time vs person vs topic)

### Takeaway
The evidence is mixed by data type, and it argues for combining approaches rather than choosing one.
- For **files**, people strongly prefer navigation, and folders over tags (Bergman).
- For **email**, searching is as effective as having filed into folders, and filing does not pay off (Whittaker, CHI 2011).
- In unified desktop search, **date** was the most-used sort and **time and people** were key cues (Dumais, Stuff I've Seen).

So an agent archive should not ask the owner to file anything. It should auto-derive time, actor and project as navigable facets, and offer topic and full-text search on top. PARA's actionability axis (project, area, resource, archive) and Johnny.Decimal's stable numeric IDs are useful as design ideas, not as storage schemes.

### Cited Findings
- **Bergman et al. 2008 (foundational).** Regardless of search engine quality, users had a strong navigation preference. They estimated navigation for 56–68% of file retrievals and search for 4–15%. — [Bergman et al., "Improved search engines and navigation preference in PIM" (Open U. Israel record)](https://cris.openu.ac.il/iw/publications/improved-search-engines-and-navigation-preference-in-personal-inf-2/) (search snippet)
- **Bergman et al. 2013.** Users strongly preferred folders over tags for personal files. — cited in [American Archivist 81(1) p.233](https://american-archivist.kglmeridian.com/view/journals/aarc/81/1/article-p233.xml) (search snippet)
- **Jones et al. 2014.** Email shows a "distinctly different pattern of preference" for re-finding, and the authors call for "integrated support of search and navigation". — [IDEALS, Illinois](https://www.ideals.illinois.edu/items/47311) (search snippet)
- **Whittaker, Matthews, Cerruti, Badenes, Tang, CHI 2011 (IBM, foundational).**
  - The study covered 345 long-term users and more than 85,000 re-finding actions in a client with search, folders, tagging and threading.
  - Filing into folders did not improve re-finding success over leaving messages in the inbox and searching.
  - The paper frames this as preparatory organization versus opportunistic retrieval.

  — [IBM Research publication page](https://researcher.ibm.com/publications/am-i-wasting-my-time-organizing-email-a-study-of-email-refinding); press summaries: [itnews](https://www.itnews.com.au/News/258539,ibm-says-email-filing-a-waste-of-time.aspx), [Chris Bailey](https://chrisbailey.com/stop-organizing-email-folders-searching-email-way-faster-study). Full text was not read, and press coverage may overstate the result.
- **Stuff I've Seen, Dumais et al., SIGIR 2003 (foundational).**
  - Time and people are important retrieval cues, and date was the most common sort field even for users whose default was rank.
  - Queries were very short (about 1.6 words). Email was 76% of sought items, and 53% of sought items were more than a month old, which argues for supporting episodic access.

  — [SIS SIGIR 2003 paper](https://www.cs.odu.edu/~sampath/courses/w17/cs599/papers/SISCore-SIGIR2003-Final.pdf); [Dumais slides](https://www.cs.nuim.ie/~lkelly/DS2010/SusanDumaisPresentation.pdf). The figures come from the slides and were not checked against the paper's tables.
- Landmarks (salient personal events) shown on a timeline help time-based re-finding. — [Ringel, Cutrell, Dumais, Horvitz, "Milestones in time" (landmark.pdf)](https://erichorvitz.com/landmark.pdf) (search snippet, foundational)
- **Ruddle 2009 (web history, not personal files).** Pure time-based organization was the least suitable because people's temporal memory is imprecise. Topic-based organization was more promising. — [White Rose eprint](https://eprints.whiterose.ac.uk/id/eprint/8631/). This contrasts with the SIS date-sort finding. The likely reconciliation is that time works as a filter or landmark but not as the only organizing axis.
- Bergman and Whittaker's book (*The Science of Managing Our Digital Stuff*, MIT Press 2016) observes that most people still use hierarchical folders. — [Berkeley iSchool event page](https://www.ischool.berkeley.edu/node/7486)
- **PARA (Forte, *The PARA Method*, 2023).**
  - The four categories are Projects (goal plus deadline), Areas (ongoing responsibilities), Resources (interests and reference) and Archives (inactive).
  - The organizing principle is actionability, and items migrate between categories over time.

  — [Simon & Schuster book page](https://www.simonandschuster.ca/books/The-PARA-Method/Tiago-Forte/9781668045565); [Workflowy PARA help](https://workflowy.com/help/para-method) (secondary)
- **Johnny.Decimal.**
  - The structure has at most 10 areas (00-09 … 90-99), at most 10 categories per area, and at most 100 IDs per category, written AC.ID (for example 13.55).
  - Area 00-09 and each area's zero category hold system and index notes, and an "00.00 Index" is suggested for documenting design decisions.
  - One area may be "expanded" beyond the limits.

  — [johnnydecimal.com: areas and categories](https://johnnydecimal.com/documentation/areas-and-categories); [Expand an area](https://johnnydecimal.com/documentation/expand-an-area-guidelines.md); [AC.ID notation](https://johnnydecimal.com/documentation/acid-notation.md)

### Inferences
- The archive must never require manual filing. Whittaker suggests the effort does not pay, and agents generate far too much volume anyway. Auto-derived facets give the navigation path that Bergman says people prefer, without the filing cost.
- Default re-finding entry points, in order:
  1. A timeline with landmarks (tasks closed, decisions, errors, releases) and day/week grouping, which the existing year/month/day layout already supports.
  2. Actor (owner, Carlo, agent X, model Y).
  3. Project or task ID (CASA-SPEC1 and similar).
  4. Topic, plus full-text and semantic search.
- PARA's actionability fits a **lifecycle/status facet** (active, ongoing area, reference, archived) that can be derived automatically from task state in ROADMAP.json, without a separate tree.
- Johnny.Decimal's main lesson is **short, stable, human-speakable IDs with a hard cap per level**. The same idea underlies giving SKOS concepts a `notation` like `T12.03` alongside the opaque ID. The cap of 10 per level is also a sane breadth limit for any facet vocabulary shown to the owner.
- Zettelkasten contributes atomic notes plus explicit links. In this archive the equivalent is atomic "decision" and "lesson" records that link to raw events. No primary source was fetched for Zettelkasten, so this point is left uncited.

### Gaps
- No 2024-2026 PIM study on re-finding in AI-agent logs or chat histories was found. All the PIM evidence comes from file, email and web studies (2003-2016).
- No primary Zettelkasten (Luhmann) source was fetched.
- Jones's *Keeping Found Things Found* was not fetched directly.

## 4. Automatic classification with LLMs (zero/few-shot locally, taxonomy induction and evolution, stability, confidence and HITL, cost)

### Takeaway
The 2024-2025 reference pattern is **TnT-LLM**:
1. An LLM generates and iteratively refines a taxonomy over minibatches of summaries.
2. The LLM labels a larger sample.
3. That sample trains a **cheap classifier on embeddings** (logistic regression, LightGBM or MLP), which serves at scale.

This classifier roughly matches the LLM on primary labels and has higher precision on multi-label tasks. 2025 follow-ups add **evolution**:
- TaxoAdapt (ACL 2025) expands width and depth as the corpus changes and classifies across multiple dimensions.
- Iterative topic taxonomy induction (Oct 2025) clusters first, then has the LLM decide whether an existing topic covers each cluster.
- EvoTaxo (Mar 2026) works over time windows.

Fine-tuned or distilled small encoders still beat zero-shot generative models when even moderate labelled data exists.

### Cited Findings
**TnT-LLM** (Wan et al., Microsoft, arXiv 2403.12173, Mar 2024) — [abstract](https://arxiv.org/abs/2403.12173), [HTML](https://arxiv.org/html/2403.12173)
- Phase 1, taxonomy generation:
  - About 10k conversations are each summarized to about 20 words (GPT-3.5-Turbo is suggested for cost).
  - Summaries go through minibatches of 200 with three prompts: an initial generation prompt, an update prompt that critiques and revises, and a final review prompt.
  - A selection prompt picks the best taxonomy on a validation set, with early stopping.
  - The result was 10 intent and 25 domain labels. Hierarchy comes from re-running on subgroups.
- Phase 2, labelling and distillation:
  - The LLM assigns a primary label and all applicable labels on a larger sample.
  - Lightweight classifiers are then trained: logistic regression (L2), LightGBM and a 2-layer MLP on ada2 or Instructor-XL embeddings, one-vs-all for multi-label.
- Results:
  - Against GPT-4 labels as oracle, ada2 plus logistic regression reached about 0.75 accuracy for intent and 0.71 for domain (approximate, read from the table).
  - Accuracy was lower on non-English text.
  - Against human gold labels, the distilled classifiers were comparable to GPT-4 on primary labels and had higher precision but lower recall on multi-label, because GPT-4 over-assigns labels.
- Operational lessons:
  - GPT-3.5 often exceeded the size limit during updates.
  - LLM pairwise evaluations have position bias, so option order must be randomized.
  - Intent was harder than domain, even for humans.
  - Settings: temperature 0.5 for generation, 0.2 for update, 0 for other prompts; up to 5 retries with +0.1 temperature on format failure.
  - Phase 2 LLM labelling is the main cost.

**2025-2026 taxonomy induction and evolution**
- **TaxoAdapt** (arXiv 2506.10737, ACL 2025 main). It starts from an LLM-generated taxonomy and adapts it to a corpus through iterative hierarchical classification, expanding width and depth by topic distribution and classifying documents along multiple dimensions. Over years of CS papers it reports being 26.51% more granularity-preserving and 50.41% more coherent than the best baselines, as judged by LLMs. — [arXiv abs](https://arxiv.org/abs/2506.10737)
- **Iterative Topic Taxonomy Induction with LLMs** (arXiv 2510.15125, Oct 2025, electoral ads). It clusters documents, has the LLM label each cluster and decide whether an existing topic already covers it, and needs no seed labels. — [arXiv PDF](https://arxiv.org/pdf/2510.15125) (search snippet)
- **From Papers to Panoramas** (arXiv 2504.13834, 2025). It builds hierarchies of scientific literature at scale. — [arXiv PDF](https://arxiv.org/pdf/2504.13834) (search snippet)
- **EvoTaxo** (arXiv 2603.19711, Mar 2026). It induces taxonomies for evolving discourse using time windows and dual-view clustering of structured edits; the case study is a Reddit community. — [arXiv abs](https://arxiv.org/abs/2603.19711) (search snippet)

**Small models and zero-shot versus fine-tuned**
- Lepagnol et al. (LREC-COLING 2024) evaluated models from 77M to 40B parameters on 15 datasets. Small models "can effectively classify texts, getting on par with or surpassing their larger counterparts" zero-shot. — [ACL Anthology 2024.lrec-main.1299](https://aclanthology.org/2024.lrec-main.1299)
- Bucher and Martini (arXiv 2406.08660). Fine-tuned small BERT-style models "significantly outperform" zero-shot generative models, including ChatGPT and Claude Opus, when moderate training data exists. — [arXiv](https://arxiv.org/html/2406.08660v2)
- Practitioner guidance: report the parse rate alongside accuracy, because unparseable outputs distort accuracy. — [Nyckel blog](https://edge.nyckel.com/blog/llms-for-classification-best-practices-and-benchmarks/) (vendor blog, weaker source)
- **GLiNER2** (Fastino, EMNLP 2025 demo) does NER, text classification, structured extraction and relation extraction in one schema-driven encoder pass on CPU. The original checkpoints are about 205M and 340M parameters, and the repo now lists `gliner2.5-multi-v1` and classification-focused "Decide" models. This makes it a candidate local zero-shot tagger for topic and outcome, not only for NER. — [GitHub fastino-ai/GLiNER2](https://github.com/fastino-ai/GLiNER2); [HF gliner2-large-v1](https://huggingface.co/fastino/gliner2-large-v1); [EMNLP 2025 demo PDF](https://preview.aclanthology.org/ingest-emnlp/2025.emnlp-demos.10.pdf)

### Inferences
- **Recommended pipeline for Ryzhuk:**
  1. **Deterministic facets first.** Time, actor, project/task ID (regex on IDs like `CASA-SPEC1` and `DEC-033`), kind and tool are free and exact.
  2. **Induce the topic taxonomy TnT-style.** Run it on a sample (for example a few thousand summarized events) with Claude cloud or a strong local model, in Italian. Cap it at about 10–25 labels per level, as TnT did.
  3. **Serve labels cheaply.** Either run GLiNER2 or the multilingual GLiNER zero-shot with the concept prefLabels and altLabels as label prompts, or train logistic regression on local embeddings (for example a multilingual embedding model in Ollama), using the LLM labels as pseudo-labels. Escalate to an LLM call only when confidence is low.
  4. **Evolve the taxonomy periodically.** Run a TaxoAdapt-style pass, or the 2510.15125 pattern of clustering new unlabelled or low-confidence items and asking whether an existing topic covers each cluster, to propose new concepts, splits and merges as *proposals*, never as automatic rewrites.
- **Stability:**
  - Concept IDs are opaque and permanent.
  - Labels may change; IDs never do.
  - A merge becomes `status=merged, replaced_by=<id>`, as Getty does with `dct:isReplacedBy`.
  - A split becomes `status=split` with a changeNote listing the children, plus re-classification of only the items tagged with the old concept.
  - A rename changes only the label and adds a history note.
  - The taxonomy carries a version number, and every assignment stores the taxonomy version.
- **Drift detection (inference, not from a fetched source).** Monitor these weekly:
  - the share of items with max-confidence below a threshold;
  - the share labelled "other" or "unknown";
  - the embedding-centroid distance of new items from each concept;
  - per-concept frequency changes.

  Rising "other" or low-confidence shares are the trigger for a step-4 evolution pass.
- **Confidence and HITL:**
  - Store a confidence score and a method (`rule`, `gliner`, `logreg`, `llm-local`, `llm-cloud`, `human`) for every assignment.
  - Send only low-confidence items, disagreements between methods, and proposed new concepts to a short owner review queue, ordered by impact (how many items an answer would resolve, such as a cluster).
  - Treat each human answer as gold, used for both evaluation and retraining the cheap classifier.
- TnT's finding that LLMs over-assign multi-labels implies capping the number of topic tags per item (for example at most 3) and calibrating thresholds per concept.

### Gaps
- No reliable 2025 benchmark was found for small local Qwen or Llama-class models doing zero-shot JSON tagging, and none at all on Italian text.
- No measured cost per item on a local GPU or CPU was found in primary sources. GLiNER2's CPU claim is qualitative, and there is no published throughput figure for Ollama classification. **Measure locally.** Embedding plus logistic regression should cost milliseconds per item; an LLM call per item takes seconds. That is an order-of-magnitude expectation, not a sourced number.
- No 2025 primary paper specifically on concept-ID versioning or redirect semantics for LLM-induced taxonomies was found. The Getty and SKOS practice above is the best available precedent.
- Primary sources on drift detection for LLM taxonomies were not retrieved.

## 5. Entity extraction and resolution (people, projects, tasks, files, repos, models, tools; canonical IDs, aliases; Italian NER)

### Takeaway
Most entities in an agent archive are **structured or pattern-detectable**: task IDs, file paths, repo URLs, model names and tool names. They should be resolved by deterministic rules against a canonical entity registry (ID plus aliases, the same as SKOS prefLabel, altLabel and hiddenLabel). Statistical NER is needed mainly for people, places and organizations in free Italian text.
- spaCy `it_core_news_lg` gives about 0.88 F on four coarse labels (PER, LOC, ORG, MISC).
- GLiNER and GLiNER2 give zero-shot custom types (for example "progetto", "modello AI", "strumento") on CPU, using multilingual backbones.

### Cited Findings
- spaCy `it_core_news_lg` 3.7.0 uses the NER labels LOC, MISC, ORG and PER, with self-reported precision 0.884, recall 0.883 and F 0.884. It was trained on WikiNER plus UD Italian ISDT 2.8 and has 500k 300-d fastText vectors. — [HF spacy/it_core_news_lg](https://huggingface.co/spacy/it_core_news_lg)
- **GLiNER** (Zaratiana et al., arXiv 2311.08526, NAACL 2024) is a bidirectional-encoder generalist NER that takes entity types as input. The multilingual variant (mdeBERTa-v3) was fine-tuned only on English Pile-NER, yet beat ChatGPT zero-shot on most MultiCoNER languages. — [GLiNER paper](https://arxiv.org/pdf/2311.08526)
- **SauerkrautLM-GLiNER** (VAGO Solutions) uses an mmBERT-base encoder trained jointly on en, de, fr, **it** and es. Its authors claim +23.02 F1 over gliner_multi-v2.1 on multilingual benchmarks. This is vendor-reported and unverified. — [HF Space demo](https://vagosolutions-sauerkrautlm-gliner-demo.hf.space)
- GLiNER2 adds classification, structured extraction and relation extraction in a single pass on CPU, with `gliner2.5-multi-v1` listed. — [GitHub fastino-ai/GLiNER2](https://github.com/fastino-ai/GLiNER2)
- A 2025 pilot benchmark on ambiguous entities (non-Italian) compared spaCy with LLMs and found spaCy balanced across types. — [arXiv 2509.12098](https://arxiv.org/pdf/2509.12098) (search snippet)

### Inferences
- **Entity registry.** Use `entity(id opaque, type ∈ {person, project, task, file, repo, model, tool, agent, place, org}, canonical_name, status, merged_into NULL)` plus `entity_alias(entity_id, alias, lang, kind ∈ {pref,alt,hidden}, source)`. This is the same shape and the same merge/redirect semantics as concepts in section 2. Optionally link entities to external IDs with exactMatch (Wikidata, GitHub).
- **Resolution order:**
  1. Exact structured match (task-ID regex, normalized path, git remote, model tag such as `qwen2.5:7b`).
  2. Alias table lookup (case- and accent-folded).
  3. GLiNER or spaCy span, then fuzzy or embedding match against aliases.
  4. LLM adjudication only for ambiguous high-value spans.
  5. Owner confirmation through the review queue for new persons and projects.
- Normalize files by their repo-relative path plus the commit hash at event time, so renames keep identity. Track a rename as an alias with a validity interval rather than as a new entity.
- Coarse spaCy labels are not enough for agent data. Use GLiNER or GLiNER2 with Italian label prompts drawn from the registry's entity types, and benchmark on a small hand-labelled Italian sample of about 200 archive snippets before choosing.

### Gaps
- No independent Italian-specific GLiNER or GLiNER2 F1 benchmark was found.
- No sourced comparison was found of small LLMs (for example 3–8B in Ollama) against GLiNER on Italian NER.
- Entity-resolution literature (for example Splink or Dedupe) was not researched this session.

## 6. Incremental re-classification when the taxonomy changes, and backfilling old data

### Takeaway
Treat classification as a **derived, versioned layer** in the PROV sense. Raw items are immutable. Every tag assignment is a row keyed by (item, concept, classifier version, taxonomy version) with a confidence score and a method. When the taxonomy changes, compute the **affected set** (items tagged with merged or split concepts, items with low confidence, or items near new concepts) and re-run only those. Backfill old data in the background, newest first, at idle times.

### Cited Findings
- Getty's practice: retired concepts are kept, not deleted, with minimal data and `dct:isReplacedBy` to the successor, so existing references do not dangle. — [Getty Vocabularies LOD](https://getty.edu/research/tools/vocabularies/lod); [GVP ontology (archived)](https://akswnc7.informatik.uni-leipzig.de/dstreitmatter/archivo/vocab.getty.edu/ontology/2020.08.17-182902/ontology_type%3DgeneratedDocu.html)
- PROV-O models derived entities through wasGeneratedBy (an Activity, here a classifier run) and wasDerivedFrom (the source entity, here the raw item). — [W3C blog on PROV-O](https://www.w3.org/blog/2012/the-prov-ontology-an-update)
- SKOS changeNote and historyNote are the standard places to record concept changes. — [SKOS Reference](https://www.w3.org/TR/skos-reference/)
- In TnT-LLM, taxonomy creation runs on a sample, and labelling and distillation then run on the full stream with a cheap classifier. Re-labelling therefore costs a classifier pass, not an LLM pass. — [TnT-LLM HTML](https://arxiv.org/html/2403.12173)
- TaxoAdapt and EvoTaxo adapt the taxonomy as the corpus evolves (EvoTaxo by time windows). — [TaxoAdapt](https://arxiv.org/abs/2506.10737); [EvoTaxo](https://arxiv.org/abs/2603.19711)

### Inferences
- **Schema:**
  - `classifier_run(id, method, model, model_digest, prompt_hash, taxonomy_version, started_at, params_json)`
  - `assignment(item_id, facet, concept_id, run_id, confidence, status ∈ {current, superseded}, human_confirmed bool)`

  A "current view" picks the latest non-superseded assignment per item and facet, with human-confirmed assignments always winning. Nothing is ever updated in place; old runs stay for audit and comparison.
- **Redirect resolution at read time.** A query for concept X also matches items tagged with any concept whose `replaced_by` chain leads to X. Merges are therefore instant and need no re-classification. Splits need re-classification only of the items under the split concept.
- **Backfill strategy:**
  - Process newest to oldest, since recent items are the ones re-found most often.
  - Batch per day folder to match the year/month/day layout and make progress checkpoints trivial (the last day completed).
  - Run only when the machine is idle and has enough free RAM, consistent with the project's RAM rules.
  - Keep the work resumable and idempotent: the key (item, facet, run) prevents duplicate rows.
- Before promoting a new classifier version to "current", evaluate it against the human-confirmed gold set. This is a regression gate, the same idea as the code gate.

### Gaps
- No 2025-2026 primary source was found that specifically describes versioned classifier outputs over immutable logs in a personal-data setting. The design above is synthesized from PROV, Getty and TnT practice, plus standard data-engineering patterns that were not sourced here.

## 7. Classifying agent-specific things (tool calls, errors, decisions, lessons; MAST and other 2025 failure taxonomies)

### Takeaway
Use **MAST** (Berkeley, Mar 2025, rev. Oct 2025) as the seed vocabulary for multi-agent and process failures, and a **tool-call error vocabulary** (ToolScan; 2025-2026 follow-ups) for tool-level errors. Both should be facets with SKOS concept IDs, and both can be applied by an LLM-as-judge with a human spot check. MAST reached kappa 0.88 among experts and reports an LLM judge with high human agreement. Decisions and lessons are better modelled as first-class records, Schema.org-style actions with outcome and links to evidence, than as tags.

### Cited Findings
- **MAST, "Why Do Multi-Agent LLM Systems Fail?"** (Cemri, Pan, Yang, …, Zaharia, Gonzalez, Stoica; arXiv 2503.13657; v1 17 Mar 2025, v3 26 Oct 2025) — [abs](https://arxiv.org/abs/2503.13657), [HTML](https://arxiv.org/html/2503.13657)
  - It has 14 failure modes in 3 categories.
  - MAST-Data contains more than 1,600 annotated traces across 7 multi-agent system frameworks.
  - Inter-annotator kappa is 0.88 on 150 traces.
  - An LLM-as-a-Judge pipeline has high agreement with human annotators.
  - The failure modes, with prevalence:
    - **FC1, System design issues:**
      - FM-1.1 Disobey task specification (11.8%)
      - FM-1.2 Disobey role specification (1.5%)
      - FM-1.3 Step repetition (15.7%)
      - FM-1.4 Loss of conversation history (2.8%)
      - FM-1.5 Unaware of termination conditions (12.4%)
    - **FC2, Inter-agent misalignment:**
      - FM-2.1 Conversation reset (2.2%)
      - FM-2.2 Fail to ask for clarification (6.8%)
      - FM-2.3 Task derailment (7.4%)
      - FM-2.4 Information withholding (0.85%)
      - FM-2.5 Ignored other agent's input (1.9%)
      - FM-2.6 Reasoning-action mismatch (13.2%)
    - **FC3, Task verification:**
      - FM-3.1 Premature termination (6.2%)
      - FM-3.2 No or incomplete verification (8.2%)
      - FM-3.3 Incorrect verification (9.1%)
- **ToolScan** (Kokane et al., 2024; ICLR 2025 workshop) defines seven recurring tool-use error types, including insufficient API calls and incorrect argument values, names and types. — via [HF papers search](https://huggingface.co/papers?q=incorrect+tool+invocation) (search snippet; primary not fetched)
- **REST-API tool-testing taxonomy** (arXiv 2504.15546, 2025) groups errors as invocation, input specification, execution and output interpretation. It is reported only by a secondary survey and was not verified.
- **"When Agents Fail to Act"** (arXiv 2601.16280, Jan 2026) found that omission failures (not calling the tool) were about 68% of sampled cases and malformed calls about 32%. — [arXiv PDF](https://arxiv.org/pdf/2601.16280) (search snippet)
- **ToolFailBench** (arXiv 2607.04686, 2026) assigns a single label per response: tool skipping, result ignoring, fabrication or unnecessary tool use. — [arXiv PDF](https://arxiv.org/pdf/2607.04686) (search snippet)
- **"Beyond the Leaderboard"** (arXiv 2607.05775, Jul 2026) proposes a unified taxonomy of six failure clusters covering tool invocation and parameter errors, planning and reasoning. — [arXiv abs](https://arxiv.org/abs/2607.05775) (search snippet)
- **"Model or Harness?"** (arXiv 2607.28802, Jul 2026) describes 41 failure modes, each localized to an interaction edge between two components plus a fault side, model or harness. — [alphaXiv](https://alphaxiv.org/abs/2607.28802) (search snippet)
- Schema.org `Action.error` and `actionStatus` give a standard slot for failure cause and status on any action record. — [schema.org/Action](https://schema.org/Action)

### Inferences
- **Proposed agent facets:**
  - `failure_mode` is a SKOS scheme seeded with the 14 MAST codes as notations (FM-1.1 …) plus tool-level codes:
    - `tool.skipped`
    - `tool.wrong_name`
    - `tool.bad_args`
    - `tool.result_ignored`
    - `tool.fabricated_result`
    - `tool.unnecessary`
    - `tool.exec_error`
  - Add project-specific concepts, such as gate red, flaky test, permission denied and context overflow, as narrower concepts or as a separate local branch.
  - `fault_locus` ∈ {model, harness/tooling, environment, spec/brief, human}. This follows the "Model or Harness?" framing, and it is valuable because the fix differs, for example rewriting a brief versus changing a hook.
  - `outcome` on every action: Schema.org actionStatus (completed, failed, active, potential), plus error.
- **Decisions and lessons** become first-class records (DEC-xxx already exists in the project). Each holds an ID, statement, rationale, author, date, status (proposed, approved, superseded with replaced_by), and PROV links to the evidence events. A lesson additionally holds trigger, symptom, failure_mode concept, fix, and recurrence count. Tags are only facets on these records, not a substitute for them.
- **Classify errors in tiers:**
  1. Deterministic, from exit codes, gate output and tool error payloads.
  2. GLiNER2 or the cheap classifier on the error text.
  3. An LLM-as-judge with the MAST definitions in the prompt, only for multi-step trace failures. MAST shows this reaches good human agreement.
  4. Owner confirmation for anything that will count toward the error budget.
- MAST's prevalence figures (step repetition, reasoning-action mismatch, termination unawareness and verification failures at the top) suggest which agent failure concepts will be most populated, and which deserve dashboards first.

### Gaps
- The ToolScan, 2504.15546 and 2026 tool-failure papers were seen only through search snippets. Their exact category lists need verification before they are adopted as vocabulary.
- No 2025 standard vocabulary for "decision" or "lesson" records in agent systems was found. Architecture Decision Records (ADR) practice is the likely precedent but was not researched here.
