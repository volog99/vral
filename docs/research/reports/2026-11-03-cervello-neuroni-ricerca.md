# Research: local models per brain role ("neurons") — 2026-11-03

Input for `docs/superpowers/specs/2026-11-03-cervello-multimodello-design.md`. This is design input, not evidence of
implementation.

Legend:
- [V] = checked on the cited page.
- [I] = inferred or not checked.
- Sizes are the default Ollama download (mostly Q4_K_M). Add the KV cache on top of them.
- Benchmark numbers of recent models are publisher-reported.

## A. Candidates by role

1. **Router / intent classifier (always loaded)**
   - `qwen3.5:0.8b` (1.2-1.3 GB) or `:2b` (2.7-3.1 GB). 201 languages, tools, 256K context [V R4]. Output constrained by the
     JSON-schema `format` [V R3]. Uncensored community build: `huihui-qwen3.5-2b-abliterated` [V R30].
   - `lfm3:1.7b` (about 1 GB at 4-bit). Italian listed, structured output. Not meant for complex reasoning. LFM Open
     License: check the terms [V R14].
   - `tev1:0.8b` / `:4b`, a decision model that returns per-option probabilities. Tested in English only [V R15].
   - Arch-Router-1.5B as GGUF [V R40].
   - Avoid `nimble-v3:9b`: CC BY-NC [V R16].
2. **Planner / main reasoning**
   - `qwen3.8:27b` (18 GB, 256K context, vision, tools) [V R6].
   - `qwen3.6:35b` MoE A3B (23 GB) or `:27b`, Apache 2.0 [V R5, R36].
   - Fits 8 GB: `qwen3.5:9b` (6.6-7.6 GB) [V R4].
   - Uncensored: `eriktonon/qwen3.8-uncensored` (9b/27b), `eriktonon/qwen3.6-moe-uncensored` [V R30].
3. **Coder**
   - `flint:40b` (23 GB, MoE, about 2.5B active, Apache 2.0, SWE-bench Verified 74.2% publisher-reported) [V R11].
   - `qwen3-coder:30b` (19 GB) [V R9].
   - `devstral-small-2:24b` (15 GB, 384K context) [V R10].
4. **Critic (a different family from a Qwen planner)**
   - `gemma4` 26b MoE / 31b / 12b (7.7-8 GB), Apache 2.0 since Gemma 4 [V R7, R37].
   - `muse-glimmer:30b` [V R13].
   - `gpt-oss:20b` (14 GB) [V R8].
   - `ministral-3:14b` [V R35].
5. **Tool operator**
   - `gpt-oss:20b` [V R8].
   - `granite4.2:8b` (5.3 GB) or `:3b` (2.2 GB), Apache 2.0, Italian listed, function calling [V R12].
   - `ministral-3:8b` [V R35].
   - Compare on BFCL v4, then run your own tests [V R53].
6. **Memory**
   - Embeddings: `qwen3-embedding` 0.6B/4B/8B (multilingual, 32K context, adjustable output size) [V R19, R20]; `bge-m3`,
     `embeddinggemma`, `granite-embedding:278m` [V R19].
   - Reranker: Ollama has no rerank endpoint [V R22]. Use `llama-server --reranking --pooling rank` with a pinned, verified
     Qwen3-Reranker GGUF [V R21].
7. **Vision / GUI grounding**
   - `qwen3-vl` 4b (3.3 GB) / 8b (6.2 GB) / 30b [V R17].
   - Holo2-8B, Apache 2.0: ScreenSpot-Pro 58.9%, OSWorld-G 70.1% [V R18].
   - Avoid Llama multimodal models: the licence excludes EU-domiciled users [V R52].
8. **STT, Italian WER (lower is better)** [V R23]
   - parakeet-tdt-0.6b-v3: 3.02%, CC-BY-4.0.
   - whisper-large-v3-turbo: 2.77%, Apache 2.0.
   - Qwen3-ASR-1.7B: 2.68%.
   - Voxtral-Mini-4B-Realtime: 2.25%. Needs vLLM and a 16 GB GPU [V R24].
9. **TTS, Italian**
   - Piper voices paola, riccardo, serena. Each voice follows its dataset's licence, and the engine is now GPL [V R25, R26].
   - Kokoro-82M: Apache 2.0, Italian voices graded "C" [V R27].
   - Chatterbox Multilingual: MIT, watermark on every output [V R28].
   - XTTS-v2: CPML, non-commercial [V R29].
10. **Researcher**
    - `qwen3.6:35b` (256K context, about 3B active) [V R5].
    - `gemma4:26b` [V R7].
    - `gpt-oss:120b` (65 GB) on a 128 GB Mac [V R8].
    - Velvet-14B (Italian, Apache 2.0): no Ollama build found [V R54].

Other uncensored options:
- `dolphin3:8b` and `hermes3` (Llama base, so the Llama licence) [V R32, R33].
- Hermes 4 14B (Qwen3 base) [V R34].
- `huihui_ai/qwen3-abliterated` [V R31].

## B. Hardware and Ollama settings

Settings [V R1, R2]:
- `OLLAMA_MAX_LOADED_MODELS` defaults to 3 per GPU.
- `OLLAMA_NUM_PARALLEL` defaults to 1. RAM grows with NUM_PARALLEL × context.
- `keep_alive` defaults to 5 minutes; `-1` keeps the model loaded, `0` unloads it at once; it can be set per request.
- `OLLAMA_KV_CACHE_TYPE=q8_0` halves the KV cache. It is global and needs flash attention.
- Default context is 4K under 24 GiB of VRAM, 32K from 24 to 48 GiB, 256K from 48 GiB.
- When memory runs out, requests queue until a model unloads.

Tiers:
- **8 GB VRAM:** a resident router plus one swapping 5-7 GB worker. Embeddings, STT and TTS on the CPU.
  Settings: `MAX_LOADED_MODELS=2`, `NUM_PARALLEL=1`, `num_ctx` 8-16K, KV cache q8_0.
  The source assumed 32 GB of RAM. With the owner's 16 GB there is no room for CPU offload [I].
- **16-24 GB VRAM:** router and embeddings resident, one large model at a time, planner and critic swap.
- **Mac Studio 128 GB:** about 85 GB of neurons loaded together. By default the GPU gets about 70-75% of RAM; `sudo sysctl
  iogpu.wired_limit_mb` raises it until the next reboot [V R55].

## C. Architecture evidence

- **RouteLLM:** cuts cost by more than 2× with no quality loss [R38].
- **FrugalGPT:** a cascade matches GPT-4 at up to 98% lower cost [R39].
- **Arch-Router:** a 1.5B router reaches 93% accuracy on policies the user defines [R40].
- **Mixture of models:** an open-model mixture-of-agents scored 65.1% on AlpacaEval 2.0 against 57.5% for GPT-4o [R41],
  but Self-MoA beats mixing different models by 6.6% [R42]. So use different families for critique, not for generation.
- **Judge bias:** judges prefer text that is familiar to them (low perplexity) [R43]; self-recognition correlates with
  self-preference [R44].
- **Format restrictions:** strict formats lower reasoning quality [R45]. So reason freely first, then add a constrained
  tool step.
- **Abliteration:** refusal is mediated by one direction in the residual stream [R46]. Heretic reports 3/100 refusals at
  KL 0.16 on Gemma 3 12B [R49].

## D. Risks

- **Abliteration quality:** GSM8K changes from +1.5 to -18.8 points [R47]. Abliterated critics were 7-12 points
  over-optimistic [R48]. They should never be the critic or the tool operator.
- **Provenance:** community uploads are unaudited, and stale chat templates distorted results [R48]. Pin digests and run
  the evals again.
- **Licences:**
  - Llama multimodal models exclude EU-domiciled users [R52].
  - nimble-v3 is CC BY-NC [R16]; XTTS-v2 is CPML [R29]; Parakeet needs CC-BY attribution [R23].
  - The Piper engine is GPL, and each voice follows its dataset's licence [R25, R26].
  - Chatterbox adds a watermark to every output [R28].
- **Prompt injection:** indirect injection hijacks tool-using LLMs [R51]. A CaMeL-style split between control and data,
  with capabilities, completed 77% of AgentDojo tasks with provable security, against 84% undefended [R50].

## Sources

R1 https://docs.ollama.com/faq · R2 https://docs.ollama.com/context-length · R3 https://ollama.com/blog/structured-outputs ·
R4 https://ollama.com/library/qwen3.5 · R5 https://ollama.com/library/qwen3.6 · R6 https://ollama.com/library/qwen3.8 ·
R7 https://ollama.com/library/gemma4 · R8 https://ollama.com/library/gpt-oss · R9 https://ollama.com/library/qwen3-coder ·
R10 https://ollama.com/library/devstral-small-2 · R11 https://ollama.com/library/flint · R12 https://ollama.com/library/granite4.2 ·
R13 https://ollama.com/library/muse-glimmer · R14 https://ollama.com/library/lfm3 · R15 https://ollama.com/library/tev1 ·
R16 https://ollama.com/library/nimble-v3 · R17 https://ollama.com/library/qwen3-vl · R18 https://huggingface.co/Hcompany/Holo2-8B ·
R19 https://ollama.com/search?c=embedding · R20 https://huggingface.co/Qwen/Qwen3-Embedding-8B ·
R21 https://huggingface.co/Voodisss/Qwen3-Reranker-0.6B-GGUF-llama_cpp ·
R22 https://www.glukhov.org/pl/rag/reranking/reranking-with-ollama-qwen3-reranker-golang/ ·
R23 https://models.handy.computer/languages/it · R24 https://huggingface.co/mistralai/Voxtral-Mini-4B-Realtime-2602 ·
R25 https://huggingface.co/rhasspy/piper-voices/tree/main/it/it_IT · R26 https://www.promptquorum.com/power-local-llm/piper-tts-review ·
R27 https://offlinetts.com/voice/im-nicola/ , https://replicate.com/alphanumericuser/kokoro-82m ·
R28 https://huggingface.co/ResembleAI/chatterbox · R29 https://huggingface.co/coqui/XTTS-v2 ·
R30 https://ollama.com/search?q=abliterated · R31 https://featherless.ai/models/huihui-ai/Huihui-Qwen3-8B-abliterated-v2 ·
R32 https://ollama.com/library/dolphin3 · R33 https://ollama.com/library/hermes3 · R34 https://huggingface.co/NousResearch/Hermes-4-14B ·
R35 https://registry.ollama.ai/library/ministral-3:8b · R36 https://github.com/QwenLM/Qwen3.6 ·
R37 https://the-decoder.com/googles-gemma-4-is-now-available-with-apache-2-0-licensing-for-the-first-time/ ·
R38 https://arxiv.org/abs/2406.18665 · R39 https://arxiv.org/abs/2305.05176 · R40 https://arxiv.org/abs/2506.16655 ·
R41 https://arxiv.org/abs/2406.04692 · R42 https://arxiv.org/abs/2502.00674 · R43 https://arxiv.org/abs/2410.21819 ·
R44 https://arxiv.org/abs/2404.13076 · R45 https://arxiv.org/abs/2408.02442 · R46 https://arxiv.org/abs/2406.11717 ·
R47 https://arxiv.org/abs/2512.13655 · R48 https://arxiv.org/abs/2607.17427 · R49 https://github.com/p-e-w/heretic ·
R50 https://arxiv.org/abs/2503.18813 · R51 https://arxiv.org/abs/2302.12173 (cited from memory, not fetched) ·
R52 https://huggingface.co/blog/llama32 , https://www.llama.com/faq/ · R53 https://gorilla.cs.berkeley.edu/leaderboard ·
R54 https://huggingface.co/Almawave/Velvet-14B · R55 https://mehmetbaykar.com/posts/increase-vram-apple-silicon-local-llm/

Caveats:
- No reliable 2026 Italian LLM leaderboard was found; Evalita-LLM is the reference to check.
- The Italian quality of the LLMs is inferred from their language lists, not measured.
