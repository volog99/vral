# CERVELLO2 — Multi-model brain ("neurons"): one model per role (design spec)

**Status:** spec approved by the owner 2026-11-03 (D1-D5 accepted as proposed, §9). No code yet. **Date:** 2026-11-03.
**Origin:** owner request 2026-11-03 ("un corpo e un cervello; il cervello composto da più modelli AI"; uncensored models
wanted; on the current laptop the assistant delegates heavily to external providers).
**Builds on, does not replace:** DEC-027 (local brain, external executors), DEC-029 (role × engine), DEC-040 (confidential data
only to local models), CERVELLO1 (`ChatModelInvoker`: `num_ctx`, JSON schema, cache), T-016 (model registry and roles).
**Related specs:** `2026-10-31-coordinatore-design.md` (slots and RAM), `2026-10-31-identita-design.md` §10.4 (open-weights
brain on the planned Mac Studio), `2026-10-31-memoria-design.md` (memory, embeddings), `2026-10-27-broker-uia-design.md`
(the "hands"). Research: 55 sources R1-R55, condensed in §11; full report in
`docs/research/reports/2026-11-03-cervello-neuroni-ricerca.md`.

## 1. Goal

The assistant has a **body** (perception, voice, hands, executors, memory) and a **brain** made of several models, each
specialised for one role. In this spec a **neuron** is one model bound to one role, with its own parameters, data class and
evaluation record.

- Each role is answered by the neuron that is best **measured on the owner's own tasks**, not by the one with the best name.
- A neuron can be local (Ollama) or external (provider via the existing gates). Changing a neuron needs no code change.
- The brain fits the hardware it runs on. The owner's laptop today is RTX 5060 Laptop **8 GB VRAM**, **16 GB RAM**
  (stated 2026-11-03). Bigger hardware unlocks more local neurons with no redesign.
- Safety stays in deterministic code (policy, approvals, emergency stop). No neuron, censored or not, can widen what the
  body is allowed to do.
- A new neuron becomes active only after passing its role's evaluation **and** the owner's confirmation. This is the
  project rule: experiment in isolation, no promotion without the owner.

## 2. What exists today (read on the checkout of 2026-11-03, `c8d3505`)

| Piece | Where | State |
|---|---|---|
| 8 roles: `planner`, `coder`, `reviewer`, `voice_dialogue`, `tool_operator`, `memory_curator`, `researcher`, `governor_advisor` | `src/Ryzhuk.Assistant.Contracts/ModelConfig.cs:30-55` | contract only |
| Registry row per model: `Role`, `Status` (stable/candidate/experimental/disabled), `IsPrimaryForRole`, `IsFallbackForRole`, provider, `ContextWindow`, `HasKey` | `ModelConfig.cs:56-100`, `Core/Registries/ModelRegistry.cs:19-59` | implemented, approval-gated CRUD |
| Locality: local = Ollama/LlamaCpp/LmStudio/Vllm on loopback; only `Public` data may leave | `Core/Registries/ModelProviderLocality.cs:14-43` | implemented |
| Per-role `num_ctx` proposals | `Core/ModelProposals/ModelParameterProposer.cs:29,138` | implemented |
| Chat brain: **one** model `Chat:Model` = `qwen3.5:4b`, fallback `qwen3:8b`, JSON schema at temperature 0 | `Core/Chat/ChatSettings.cs:13-60`, `ChatModelInvoker.cs:61-223` | implemented; **does not select by role** |
| Intent: model-based classifier (domanda/ordine/obiettivo) | `Core/Chat/IntentClassifier.cs:13-26` | implemented, on `Chat:Model` |
| Deterministic routers (no model) | `Core/Chat/TaskRouter.cs:5-38`, `ModelRouter.cs:5-18` | implemented |
| Self-check of answers | `Core/Chat/SelfCheckReviewer.cs:45-56` | **same model reviews itself** |
| Strong paid model, budget and approval gated | `Core/Chat/StrongModelGateway.cs:22-56` | implemented, off by default |
| External executors (Claude Code, APIs) with policy and spend gate | `Core/Executors/`, DEC-027 | implemented |
| Embeddings `qwen3-embedding:0.6b`, hashing fallback | `Core/Memory/MemoryEmbedding.cs:124-169`, `appsettings.json:19` | implemented |
| Graph edges `uses_model` | `Core/Graph/GraphService.cs:116-118` | implemented (primary/fallback only) |
| Evals | `Core/Evals/` (`EvalLive.cs:53` uses `ChatSettings.DefaultModel`) | partial: not per role |
| Voice (STT/TTS), vision | `Core/Voice/Fakes/`, `Core/Perception/` | fakes / OS providers only; real voice deferred (owner 2026-10-27) |
| `keep_alive`, Ollama concurrency settings | — | **not set anywhere** |

Gap in one line: the registry already models "role → primary/fallback model", but the runtime brain ignores it and runs
every role on one model, including the review of its own answers.

## 3. The brain: roles and neurons

### 3.1 Neuron = registry row + runtime profile

No new store. A neuron is a `ModelConfig` row (role, provider, status, primary/fallback) plus a **runtime profile**, which
is new and kept with the row:

| Field | Meaning |
|---|---|
| `num_ctx` | per role (default from `ModelParameterProposer`) |
| `keep_alive` | `-1` resident, `0` unload at once, or a duration (R1) |
| `temperature`, `format` | free text or JSON schema (constrained step, §3.3) |
| `family` | model family (qwen, gemma, granite, mistral, gpt-oss, external provider…), used by the cross-family rule (§3.4) |
| `uncensored` | true for abliterated or uncensored builds (§6) |
| `digest` | pinned Ollama/GGUF digest, so a community upload cannot change under us (R48) |
| `eval` | last evaluation of this neuron on its role: score, date, eval-set version |

### 3.2 Request flow (one owner turn)

1. **Deterministic rules first** (`ModelRouter`, `TaskRouter`, owner hints): free, always the same result.
2. **Router neuron** (tiny model, resident) classifies only when the rules do not decide: intent plus target role. It outputs
   a JSON schema with a confidence. Low confidence goes to the `planner` role (pattern: Arch-Router R40, RouteLLM R38).
3. **Role resolution:** role → active neuron → fallback neurons. External neurons pass the existing gates in this order:
   data class (`ModelProviderLocality.IsAllowedFor`, DEC-040), then budget (`StrongModelGateway` / executors' spend gate),
   then approval.
4. **Work:** the neuron answers. A neuron that must call tools first reasons freely, then a **separate constrained step**
   turns the result into the tool-call JSON. Strict formats lower reasoning quality (R45).
5. **Critic** (§3.4) checks answers that change something or that the owner flags.
6. **Body acts** only through policy and approvals (unchanged).

### 3.3 Roles

| Role | What it does | Constraints |
|---|---|---|
| router (new, internal; maps to `planner` until it gets its own row) | classify intent and target role | tiny, resident, JSON only, never sees tools |
| `planner` | main reasoning, plans, owner dialogue | may be uncensored (§6); no direct tool access |
| `tool_operator` | constrained JSON tool calls from a plan | **never uncensored**; temperature 0; JSON schema |
| `reviewer` (critic) | checks plans and answers | **different family from the planner**; **never uncensored** |
| `coder` | code | phase 1: external (executors) |
| `researcher` | long context, summaries | phase 1: external; local only with long-context hardware |
| `memory_curator` | memory summaries and extraction; owns the embedding model and, later, the reranker | local always (memory is confidential) |
| `voice_dialogue` | short spoken turns; STT/TTS are body parts, not neurons | waits for the owner's voice decision |
| `governor_advisor` | advises on risk; **never decides** (policy is code) | never uncensored; never external for confidential data |
| vision (future, maps to `tool_operator` until it gets its own role) | read the screen for UI automation | after Broker/UIA slices |

### 3.4 Cross-family critic

An LLM judge prefers text that is familiar to it (low perplexity, R43). Self-recognition grows with self-preference (R44).
So the critic of a neuron must belong to a **different family**. Today's `LocalBrainSelfCheckReviewer` breaks this rule:
it reviews with the same model. Mixing families helps for **critique**, not for **generating** answers: Self-MoA beats mixed
MoA by 6.6% (R41, R42). So there is one generator per role and a critic of another family, no voting committees.

## 4. Phases (hardware drives the roster; the design stays the same)

Every model below is a **candidate**: the role eval (§5) picks the winner. Sizes are Ollama Q4 downloads, plus the KV cache.

### Phase 1 — current laptop (8 GB VRAM, 16 GB RAM): local coordination, heavy work external

RAM is the hard limit. Windows, the host, the tray and the browser leave about 6-8 GB, so **no CPU offload of big models**.
The GPU holds **one resident tiny router plus one worker slot of at most ~6 GB**, which swaps.

| Role | Local candidate | External (gated) |
|---|---|---|
| router | `qwen3.5:0.8b` (1.2 GB, `keep_alive -1`) or no separate router (current `qwen3.5:4b` classifier) | — |
| `planner` (dialogue, short plans, confidential data) | `qwen3.5:4b` (current), `qwen3.5:9b` (6.6-7.6 GB, tight), uncensored `huihui-qwen3.5` / `eriktonon/qwen3.8-uncensored:9b` (§6) | hard plans → strong model / executors |
| `tool_operator` | `granite4.2:3b` (2.2 GB) or `:8b` (5.3 GB), Apache 2.0, Italian listed, function calling (R12) | — |
| `reviewer` | none fits beside the router (`gemma4:12b` is 7.7-8 GB) | external, a different family from the local planner |
| `coder`, `researcher` | — | executors (Claude Code, APIs), as DEC-027 |
| `memory_curator` | `qwen3-embedding:0.6b` on CPU (current); curator text on the planner neuron | never (confidential) |
| vision (later) | `qwen3-vl:4b` (3.3 GB), loaded on demand | — |

Ollama settings for phase 1 (set by `start-assistant.ps1` only after the owner agrees, D4):
`OLLAMA_MAX_LOADED_MODELS=2`, `OLLAMA_NUM_PARALLEL=1`, `OLLAMA_FLASH_ATTENTION=1`, `OLLAMA_KV_CACHE_TYPE=q8_0` (halves the KV
cache, R1), `num_ctx` 8-16K per role. Under 24 GiB of VRAM the default context is only 4K, so `num_ctx` is always explicit
(R2). Swap latency of the worker slot is measured and shown (§7).

### Phase 2 — 16-24 GB VRAM

Router and embeddings stay resident, with one large slot that swaps. Candidates: planner `qwen3.8:27b` (18 GB) or
`qwen3.6:35b` MoE (23 GB); local critic `gemma4:26b` (a different family); coder `devstral-small-2:24b` (15 GB); vision
`qwen3-vl:8b` or Holo2-8B (ScreenSpot-Pro 58.9%, R18). External use drops to what the local evals cannot reach.

### Phase 3 — Mac Studio 64-128 GB unified memory

On 128 GB about 85 GB can stay loaded together (R1, R5-R8, R55): planner `qwen3.8:27b`, critic `gemma4:31b`, coder `flint:40b`,
tool `gpt-oss:20b`, `qwen3-vl:8b`, router and embeddings. `gpt-oss:120b` serves as researcher only when the others are
unloaded. This phase also opens identity Phase 5 (`2026-10-31-identita-design.md` §10.4).

**Moving a role from external to local** always follows the same path: the candidate passes the role eval at least as well
as the external neuron on the owner's set, then the owner confirms, then the old neuron becomes fallback. Never automatic.

## 5. Evaluation per role (the "neuron test")

- One private **Italian eval set per role**: real owner requests, redacted, versioned, stored locally. There is no reliable
  2026 Italian leaderboard (Evalita-LLM is the reference to check), so own data is the only trustworthy measure.
- Metrics per role:
  - router: accuracy of the target role, latency;
  - `tool_operator`: valid JSON and correct tool and arguments, measured in the style of BFCL v4 (R53);
  - `planner`: rubric graded by the critic plus owner spot checks;
  - `memory_curator`: recall@k;
  - vision: ScreenSpot-style hit rate (R18);
  - STT: WER (R23).
- Every run records score, latency, VRAM peak, swap count and cost (external), in `Core/Evals/` extended per role.
- Status path: `experimental` → `candidate` (eval passed) → `stable` primary (**owner confirms**) → fallback or `disabled`.
  This reuses `ModelStatus`.
- An uncensored neuron must additionally pass: no capability drop beyond a set margin against its base model on the same
  set (abliteration can cost up to 18.8 GSM8K points, R47), and a calibration check (abliterated critics were 7-12 points
  over-optimistic, R48).

## 6. Uncensored neurons (owner request) — rules

Uncensored builds are allowed **as neurons, not as authority**:

1. Allowed roles: `planner` and `voice_dialogue`. **Forbidden** for `tool_operator`, `reviewer` and `governor_advisor`
   (R48: lower self-critique, more optimism).
2. An uncensored neuron never holds tools. It proposes; the `tool_operator` (censored, JSON-only) and the policy engine
   decide what reaches the body. This is the CaMeL-style split between control flow and data (R50).
3. Untrusted content (web pages, files, mail, other agents) carries the `+untrusted` taint that exists today. A neuron that
   received tainted content cannot trigger an action without owner approval. Indirect prompt injection hijacks tool-using
   LLMs (R51), and an uncensored model removes the last brake inside the model.
4. Provenance: community builds (`huihui_ai/*`, `eriktonon/*`, `mgraffam/*`) are unaudited. Their digest is pinned and the
   eval runs again on every digest change.
5. Licences: **no Llama-based multimodal models** (their licence excludes EU-domiciled users, R52). Dolphin and Hermes 3
   inherit the Llama licence, so they are excluded too until the owner decides (D1). Prefer Qwen, Gemma 4, Granite and
   Mistral bases (Apache 2.0).
6. Policy, approvals, budget, emergency stop and `ModelProviderLocality` are **unchanged and not configurable per neuron**.
   This section needs an independent security review (`revisore-sicurezza`) before its slice merges.

## 7. Panel: seeing the brain

The graph (`GraphService`) gains one node per neuron, with an edge `role → neuron`. Each node shows status, family,
local/external, uncensored badge, last eval score, loaded/unloaded, last swap time and cost to date. The owner promotes,
demotes or disables a neuron from there through the existing approval flow. This is a panel slice after N4, following the
"Strumento" design system.

## 8. Slices (each one task, tests first, one gate)

| ID | Slice | Done when |
|---|---|---|
| N1 | **Role-aware invoker:** `ChatModelInvoker` resolves the model chain by role (`ModelRegistry` primary then fallback rows); with no role rows it uses `Chat:Model` exactly as today | tests prove no behaviour change with an empty registry; role rows change the model used |
| N2 | **Runtime profile:** `num_ctx`, `keep_alive`, temperature, `format`, `family`, `uncensored`, `digest` per neuron, passed to Ollama | per-role parameters reach the request; `keep_alive` is sent |
| N3 | **Cross-family critic:** `SelfCheckReviewer` uses the `reviewer` role; refuses a critic of the same family as the generator (falls back to external if allowed, else marks "non verificato") | same-family critic rejected in tests |
| N4 | **Role evals:** eval set format, runner per role, scorecard, `candidate` status written only by the runner, `stable` only by the owner | eval of two neurons on one role produces a comparable scorecard |
| N5 | **Uncensored guard** (§6): role allow-list, no tools, taint rule, digest pin | security review APPROVE; forbidden bindings refused at registry write |
| N6 | **Router neuron:** optional tiny resident classifier after the deterministic rules, with a confidence threshold | routing accuracy measured by N4; off by default |
| N7 | **Panel "Cervello"** view (§7) | panel tests and smoke check |
| N8 | **Ollama settings in the start script** (phase 1 values, owner opt-in) | self-test in a throwaway dir; nothing changes without opt-in |
| later | vision neuron (after Broker/UIA), voice STT/TTS (after the owner's voice decision), reranker via `llama-server --reranking` (Ollama has no rerank endpoint, R21-R22) | separate specs |

Order: N1 → N2 → N3 → N4 → N5 → N6/N8 → N7. N1-N4 change no default behaviour, so the brain works exactly as today until the
owner binds neurons.

## 9. Owner decisions

Owner 2026-11-03: **all five proposals approved as written** ("Approvo le proposte D1-D5"). The provider per role in D2
stays the owner's choice of subscriptions and keys.

| # | Question | Proposal |
|---|---|---|
| D1 | Uncensored neurons: which roles and which bases? Allow Llama-based (Dolphin/Hermes 3) despite the licence? | `planner` + `voice_dialogue` only; Qwen/Gemma/Granite bases; no Llama |
| D2 | Phase-1 local roster (§4) and the external provider per role (coder, researcher, reviewer) | as in §4; provider per role is the owner's choice of subscriptions and keys |
| D3 | Separate router neuron now, or keep today's single classifier until N4 measures it? | keep single classifier; N6 only if N4 shows a gain |
| D4 | May `start-assistant.ps1` set the Ollama environment (§4, N8)? | yes, opt-in flag |
| D5 | Is the phase-1 critic external, accepting the spend, or does it remain "non verificato" when no budget is left? | external within the spend limits; otherwise "non verificato" shown to the owner |

When the first slice merges, the decisions are recorded as one DEC entry in `CHANGELOG-DECISIONS.md`. DEC-027 is extended,
not replaced: the "heavy work external" rule becomes "external **until** a local neuron passes the same role eval and the
owner confirms".

## 10. Never

- A neuron that decides permissions, approvals or spend.
- Confidential data sent to an external neuron.
- Automatic promotion of a neuron to `stable`.
- An uncensored neuron with tools, or as critic or governor.
- Downloading a model without the owner. The start script prints the `ollama pull` line, as it does today.
- Deleting a neuron row. It is `disabled`, so history and evals stay.

## 11. Research sources (condensed; full report with URLs: `docs/research/reports/2026-11-03-cervello-neuroni-ricerca.md`)

Ollama: R1 docs.ollama.com/faq · R2 docs.ollama.com/context-length · R3 ollama.com/blog/structured-outputs · library pages
R4 qwen3.5 · R5 qwen3.6 · R6 qwen3.8 · R7 gemma4 · R8 gpt-oss · R9 qwen3-coder · R10 devstral-small-2 · R11 flint ·
R12 granite4.2 · R13 muse-glimmer · R14 lfm3 · R15 tev1 · R16 nimble-v3 · R17 qwen3-vl · R19 search?c=embedding ·
R30 search?q=abliterated · R32 dolphin3 · R33 hermes3 · R35 ministral-3.
Models: R18 huggingface.co/Hcompany/Holo2-8B · R20 Qwen/Qwen3-Embedding-8B · R21 Qwen3-Reranker GGUF (llama.cpp) ·
R23 models.handy.computer/languages/it (Italian WER) · R24 mistralai/Voxtral-Mini-4B-Realtime-2602 · R25 rhasspy/piper-voices
it_IT · R26 Piper moved to OHF-Voice/piper1-gpl · R27 Kokoro-82M · R28 ResembleAI/chatterbox · R29 coqui/XTTS-v2 (CPML) ·
R34 NousResearch/Hermes-4-14B · R36 github.com/QwenLM/Qwen3.6 · R37 Gemma 4 Apache 2.0 · R52 Llama licence EU exclusion
(huggingface.co/blog/llama32, llama.com/faq) · R54 Almawave/Velvet-14B · R55 Apple Silicon wired limit.
Papers: R38 RouteLLM arXiv 2406.18665 · R39 FrugalGPT 2305.05176 · R40 Arch-Router 2506.16655 · R41 Mixture-of-Agents
2406.04692 · R42 Self-MoA 2502.00674 · R43 self-preference via perplexity 2410.21819 · R44 self-recognition 2404.13076 ·
R45 format restrictions 2408.02442 · R46 refusal direction 2406.11717 · R47 abliteration quality 2512.13655 · R48 abliteration
off-target effects 2607.17427 · R49 Heretic (github.com/p-e-w/heretic) · R50 CaMeL 2503.18813 · R51 indirect prompt
injection 2302.12173 · R53 BFCL v4 (gorilla.cs.berkeley.edu/leaderboard).
Caveat: recent models (qwen3.8, flint, muse-glimmer, lfm3, tev1) were checked only on their Ollama pages and their
benchmarks are publisher-reported. The Italian quality of the LLMs is inferred from their language lists, not measured.
§5 exists for this reason.
