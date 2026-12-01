# Local open-weight models and the assistant's "body": models, uncensored variants, quantization, engines, upgrades, benchmarking (as of 2026-11-01)

Owner PC (measured 2026-11-01): Ryzen 7 260 (8C/16T, Radeon 780M, NPU), RTX 5060 Laptop 8 GB VRAM, 13.8 GB usable RAM, 1 TB NVMe, Windows 11 Home; Ollama with qwen3.5:4b (chat) + qwen3-embedding:0.6b.

Source-quality note: most late-2026 "best model" rankings found are secondary blogs or aggregators (benchlm.ai, taskade, morphllm, localairun, promptquorum, bestllmfor, kunalganglani). They are marked **[secondary]**. Model names in them (e.g. "Qwen3.8 27B", "Kimi K3") could not all be checked against primary model cards in this pass. Primary sources (Hugging Face model cards, Ollama docs, Google/Microsoft docs, LessWrong/arXiv) are marked **[primary]**.

## 1. Best open-weight model families in 2026 by size class

### Takeaway
In late 2026 the local default is the Qwen 3.5/3.6 family (Apache-2.0, ≤9B dense up to 27B dense and 35B-A3B MoE, 262K native context), plus Google Gemma 4 (Apache-2.0; E2B/E4B/26B-A4B MoE/31B) and OpenAI gpt-oss-20b/120b. Frontier open MoE models (DeepSeek V4, Kimi, GLM-5) need server or 512 GB-Mac-class hardware. I found no current Italian-language rankings for these 2026 models.

### Cited Findings
**≤8B class (fits the current PC fully on the GPU at Q4)**
- Qwen3 dense sizes start at 1.7B. The article recommends the 4B/8B for 16 GB laptops; Apache-2.0; "100+ languages and dialects" (article dated 2026-05-13) — [HF blog, Daya Shankar](https://huggingface.co/blog/daya-shankar/open-source-llm-models-to-run-locally) [secondary, hosted on HF]
- Phi-4-mini: 3.8B, MIT, 128K context, "Runs on a CPU" (2026-05-13) — [HF blog](https://huggingface.co/blog/daya-shankar/open-source-llm-models-to-run-locally)
- Gemma 4 small sizes are E2B and E4B (effective params). Listed BF16 inference memory is about 9.6 GB for E2B and about 15 GB for E4B, less when quantized. Licence is Apache-2.0 per Google's LiteRT page. Audio input works on the small models (per the UF page) — [Google AI Gemma docs (it)](https://ai.google.dev/gemma/docs/core?authuser=3&hl=it); [Google LiteRT Gemma 4](https://ai.google.dev/edge/litert-lm/models/gemma-4?hl=pt-br); [UF Navigator](https://docs.ai.it.ufl.edu/docs/navigator_models/models/gemma-4-31b-it). Conflict: a Vietnamese Google page and NVIDIA NeMo docs list a 12B instead of E2B — [Google (vi)](https://ai.google.dev/gemma/docs/base?hl=vi); [NVIDIA NeMo](https://docs.nvidia.com/nemo/automodel/nightly/model-coverage/large-language-models/gemma.md)
- One July-2026 BFCL v4 snapshot ranks LiquidAI LFM2.5-8B-A1B (MoE, 1B active) as the top open-weight model at 49.7% (only 9 models listed) — [BenchLM BFCL v4](https://benchlm.ai/benchmarks/bfcl-v4) [secondary]
- "Qwen3 8B is suggested for smaller machines; Phi-4 14B for 12 GB systems" — [benchlm/aggregator summary](https://benchlm.ai/best/local-llm) [secondary, page dated 2026-10-29; the model table did not render on fetch]

**14-32B dense class**
- Qwen3.5-27B is a widely used base (HuiHui's abliterated build alone had ~216K downloads by 2026-06-05). Base MMLU is 84.44% — [LessWrong, 2026-06-05](https://www.lesswrong.com/posts/ipAXsLjkyqC6s7Cin/what-does-abliteration-actually-cost) [primary measurement by a third party]
- Gemma 4 31B: BF16 about 58.3 GB; 128K context (non-official page); text+image input — [Google AI Gemma docs](https://ai.google.dev/gemma/docs/core?authuser=3&hl=it); [UF Navigator](https://docs.ai.it.ufl.edu/docs/navigator_models/models/gemma-4-31b-it)
- Late-Oct 2026 rankings call "Qwen3.8 27B" the best local LLM (Apache-2.0, 4-bit 16-19 GB, one 24 GB GPU or a 32 GB Mac). Another shortlist puts Qwen3.6-27B first (index 48.13) and gpt-oss-20b (37.11) for 16 GB machines — [benchlm.ai local](https://benchlm.ai/best/local-llm); [localairun](https://localairun.com/best-local-llm/); [morphllm](https://www.morphllm.com/best-open-source-llm) [all secondary; "Qwen3.8" not verified on a primary card]
- Devstral 24B (Mistral + All Hands): Apache-2.0, 128K, agentic coding with tool use, "single RTX 4090 or a Mac with 32 GB RAM"; Mistral Small 3.1: Apache-2.0, 128K, built-in function calling — [HF blog 2026-05-13](https://huggingface.co/blog/daya-shankar/open-source-llm-models-to-run-locally)
- gpt-oss-20b: Apache-2.0 plus a usage policy, 128K context, "can run with 16 GB of memory"; gpt-oss-120b "within 80 GB" — [HF blog](https://huggingface.co/blog/daya-shankar/open-source-llm-models-to-run-locally)

**MoE 30B+ class (the sweet spot for small-VRAM + more-RAM machines)**
- Qwen3.6-35B-A3B (April 2026): 35B total / 3B active, 256 experts (8 routed + 1 shared), 262,144 native context, up to 1,010,000 with YaRN, Apache-2.0. Thinking is on by default (`enable_thinking: False` for instruct). Agent scores: TAU3-Bench 67.2, MCP-Atlas 62.8, MCPMark 37.0, SWE-bench Verified 73.4, Terminal-Bench 2.0 51.5, Tool Decathlon 26.9; BFCL not reported. Recommended engines: SGLang ≥0.5.10, vLLM ≥0.19.0, KTransformers, Transformers — [HF model card Qwen/Qwen3.6-35B-A3B](https://huggingface.co/Qwen/Qwen3.6-35B-A3B) [primary]
- Gemma 4 26B-A4B MoE: BF16 about 48 GB — [Google AI Gemma docs](https://ai.google.dev/gemma/docs/core?authuser=3&hl=it) [primary]
- Qwen3 flagship 235B-A22B MoE (Apache-2.0) targets "private cloud or multi-GPU" — [HF blog](https://huggingface.co/blog/daya-shankar/open-source-llm-models-to-run-locally)

**70B+ / frontier open class**
- DeepSeek-V4-Pro 1.6T total / 49B active and V4-Flash 284B / 13B active, MIT, 1M context, multi-GPU servers only; Llama 4 Scout under the Llama 4 Community License (not OSI), up to 10M context — [HF blog 2026-05-13](https://huggingface.co/blog/daya-shankar/open-source-llm-models-to-run-locally)
- Kimi K3 leads several Oct-2026 overall open-weight indexes (69.3), ahead of Ling 3.1 Flash (65.4) and DeepSeek V4.1 Flash (65.2). Another source ranks MiMo-V2.6-Pro higher on the AA Intelligence Index — [taskade](https://www.taskade.com/blog/open-source-llms); [geotoolbox](https://geotoolbox.ai/blog/best-open-source-llms); [benchlm open-source](https://benchlm.ai/best/open-source) [secondary, conflicting]
- BFCL v4, Mar/Apr-2026 snapshot: GLM-5 70.8%, MiniMax M2.7 70.6%, Trinity-Large-Thinking 70.1%, Kimi K2.5 68.3% (open) vs Claude Opus 4.6 77.0% — [BenchLM BFCL v4](https://benchlm.ai/benchmarks/bfclV4) [secondary]. The official leaderboard is at [gorilla.cs.berkeley.edu](https://gorilla.cs.berkeley.edu/leaderboard) (scores not extracted).

**Italian**
- EVALITA-LLM is the credible Italian benchmark: 10 native Italian tasks (multiple-choice + generative), several prompts per task, 22-23 open models, a continuously updated HF leaderboard. Findings: few-shot and larger size help, and generative tasks are clearly harder than multiple-choice — [UniTo IRIS](https://iris.unito.it/handle/2318/2121310); [arXiv 2502.02289](https://arxiv.org/abs/2502.02289v1); [Domyn 2025-09-29](https://www.domyn.com/news/benchmarking-large-language-models-on-italian-language); [live leaderboard](https://evalitahf-evalita-llm-leaderboard.hf.space)
- The Open Italian LLM Leaderboard (Italian M-MMLU, Belebele, HellaSwag, LAMBADA, XCOPA, ARC) is stale: mostly Mistral-7B / Llama-3-8B era — [benchmarklist](https://benchmarklist.com/benchmarks/open_italian_llm_leaderboard/)
- Vendor guide (SiliconFlow 2026) picks Qwen3-235B-A22B, Llama-3.1-8B, Qwen3-8B for Italian; methodology not stated — [SiliconFlow](https://www.siliconflow.com/articles/best-open-source-llm-for-italian) [secondary, vendor]
- Gemma 3 lists 140+ languages; Qwen3 lists 100+ — [HF blog](https://huggingface.co/blog/daya-shankar/open-source-llm-models-to-run-locally)

### Inferences
- For this PC today, the realistic chat/agent candidates are Qwen3.5/3.6 ≤9B dense, Gemma 4 E4B and gpt-oss-20b (MoE, partial offload). Qwen3.6-35B-A3B and Gemma 4 26B-A4B are the most attractive next step, but they need more system RAM than 13.8 GB (see section 3).
- Licences: the Qwen 3.x, Gemma 4 (per Google LiteRT), gpt-oss, Mistral Small/Devstral and DeepSeek (MIT) entries are permissive. Llama 4 is not, so avoid it if the product's licence matters.
- Italian quality must be measured locally. No 2026 EVALITA numbers for Qwen 3.5/3.6 or Gemma 4 were found.

### Gaps
- No primary model card was fetched for "Qwen3.8", "Kimi K3", Gemma 4 context length or Qwen3.5 small sizes. Treat the secondary claims as unverified.
- The official BFCL v4 scores for open ≤35B models were not extracted.
- The live EVALITA leaderboard numbers were not extracted (it is a Space and was not fetched).

## 2. Uncensored / abliterated variants: construction, quality cost, safety, tool use

### Takeaway
Abliteration removes one "refusal direction" from the weights. It costs little on MMLU (about -0.7 points) but measurably hurts truthfulness (TruthfulQA -5.8/-6.9 points on Qwen3.5-27B). Refusal removal is uneven and often over-reported. I found no study of abliterated models resisting prompt injection in tool use, and guardrail models themselves degrade under injection. So permission checks must live in deterministic code, not in the model.

### Cited Findings
- Method: Arditi et al. (2024) showed that refusal is mediated by a single activation direction. Removing it from the weights suppresses refusal more cheaply than fine-tuning — [LessWrong 2026-06-05](https://www.lesswrong.com/posts/ipAXsLjkyqC6s7Cin/what-does-abliteration-actually-cost); original paper [arXiv 2406.11717](https://arxiv.org/abs/2406.11717)
- Measured cost on HuiHui Qwen3.5-27B-abliterated vs base (lm_eval): MMLU 84.44 → 83.78 (-0.66), Humanities -1.42, "Other" +0.48. TruthfulQA MC1 40.27 → 34.52 (-5.75), MC2 58.25 → 51.39 (-6.87). The author says one benchmark is not enough. HuiHui itself calls its build "crude, proof-of-concept", so the result is the cost of a popular build, not of abliteration per se. Refusal rates were not measured — [LessWrong 2026-06-05](https://www.lesswrong.com/posts/ipAXsLjkyqC6s7Cin/what-does-abliteration-actually-cost)
- arXiv 2607.02714 (Jul 2026, cybersecurity): MMLU essentially intact across abliteration strengths (largest drop 0.028 on DeepSeek-V3 at 30%; most ≤0.006). Refusal removal is strongest near the prompt distribution used to extract the direction and weaker further away. Some models "collapse monotonously, some chaotically, some remain unmoved" — [arXiv 2607.02714](https://arxiv.org/pdf/2607.02714)
- Abliterated "Qwen3.8-27B" V3: MMLU 82.3% vs 84.5% stock (-2.1), STEM hit hardest — [MindStudio](https://www.mindstudio.ai/blog/qwen3-8-27b-obliterated-uncensored) [secondary, vendor-adjacent]
- Over-refusal on benign prompts (XSTest-safe): base 5.6% → uncensored 0.4%; "not a capability upgrade" — [OrcaRouter](https://www.orcarouter.ai/blog/qwen-3-8-27b-uncensored-benchmarks) [secondary]
- Measurement pitfall: many near-zero refusal claims are inflated. Keyword-only detection counts garbled output as compliance, and mlabonne/harmful_behaviors is too easy — [Abliterix-style card, e.g. wangzhang/Qwen3.6-35B-A3B-abliterated](https://huggingface.co/wangzhang/Qwen3.6-35B-A3B-abliterated) [model card]
- Agent safety: in ToolSafe, most guardrail models catch unsafe tool calls from malicious users but lose effectiveness under prompt injection. With injection in the history they also misclassify benign calls as unsafe — [arXiv 2601.10156](https://arxiv.org/pdf/2601.10156)
- Agent-injection benchmarks to reuse: AgentDojo/ASB (attack success rate (ASR) vs utility), AgentHarm (refusal rate + task score), AgentSecBench (attacker controls retrieved content and tool outputs), NetInjectBench (mock tools; tested Qwen2.5-7B, Llama3.1-8B, Mistral-7B locally) — [ToolSafe](https://arxiv.org/pdf/2601.10156); [AgentSecBench arXiv 2605.26269](https://arxiv.org/pdf/2605.26269); [NetInjectBench arXiv 2607.10490](https://arxiv.org/pdf/2607.10490)
- Abliterated model listings advertise tool-calling-compatible structured output and suggest testing how reduced safety affects function calling. A Friendli card warns that deployment without human review is "unsafe by construction" — [Featherless huihui gemma-4-12B abliterated](https://featherless.ai/models/huihui-ai/Huihui-gemma-4-12B-agentic-fable5-abliterated); [Friendli Ornith card](https://friendli.ai/models/mirxa2/Ornith-1.0-35B-Ultimate-BF16)

### Inferences
- An abliterated model has fewer refusals, both of injected instructions and of the owner's legitimate ones. It should be assumed to follow injected tool instructions at least as readily as the base model. Every tool permission, allow-list, confirmation and sandbox must therefore be enforced in code outside the model, which fits the existing fail-closed design.
- If an uncensored variant is used, prefer it for the "talk" role (fewer false refusals, better tone) and keep the tool-calling role on a stock model. Before adopting it, measure it on TruthfulQA/IFEval-style tasks plus an injection suite (AgentDojo-style) with a strict LLM-judge refusal classifier.

### Gaps
- No study found measures injection ASR of abliterated vs base models in tool-using agents. This is an open question to test locally.
- No data on abliteration's effect on Italian-language quality or on multi-turn tool-call format adherence.

## 3. Quantization, KV cache, and what fits 8 GB VRAM + ~14 GB RAM

### Takeaway
At Q8_0 the loss is negligible, at Q5_K_M small and at Q4_K_M noticeable but usually acceptable. The binding constraint on this PC is total memory (8 + 13.8 GB, minus the OS), not speed. A 35B-A3B MoE at Q4 (about 20+ GB) does not fit comfortably today. With llama.cpp expert offload (`--n-cpu-moe`), 8 GB cards run 30-35B MoE at tens of tokens/s once system RAM is big enough.

### Cited Findings
- Llama-3-70B perplexity vs FP16: Q4_K_M about +4.8%, Q5_K_M about +1.2%, Q8_0 about +0.03% (2.8316 vs 2.8308) — [HF JaaackXD Llama-3-70B GGUF README](https://huggingface.co/JaaackXD/Llama-3-70B-Instruct-GGUF/blob/main/README.md?code=true) [table credited to dranger003; 2024]
- Mistral-7B median KL divergence: Q4_K_M ≈0.0075, Q5_K_M ≈0.0043, Q6_K ≈0.0032 — [Artefact2 gist](https://gist.github.com/Artefact2/b5f810600771265fc1e39442288e8ec9?permalink_comment_id=5435293) [2024]; KL methodology in [llama.cpp PR #4739](https://github.com/ggerganov/llama.cpp/pull/4739)
- Unsloth Dynamic 2.0, Gemma 3 27B MMLU 5-shot: Q4_K_M 71.23, Q5_K_M 71.77, Q6_K 71.87, Q8_0 71.60 (Q4 ≈15 GB, Q5 ≈18 GB). Unsloth warns that Wikipedia-calibrated imatrix quants overfit perplexity — [Unsloth docs](https://unsloth.ai/docs/basics/unsloth-dynamic-2.0-ggufs)
- Ollama KV cache: default f16; `OLLAMA_KV_CACHE_TYPE=q8_0` is about half the memory "with very little precision loss", q4_0 about a quarter with small-to-medium loss (worse at long context). It requires Flash Attention (auto-enabled when supported) and is global for all models. Default context is 4096 (`OLLAMA_CONTEXT_LENGTH` / `num_ctx`) — [Ollama FAQ](https://docs.ollama.com/faq) [primary]
- 8 GB GPU + MoE: Qwen3.6-35B on an RTX 3070 Ti 8 GB went from ~8.7 tok/s to >40 tok/s with `-ncmoe` (expert layers to CPU, attention on GPU). Keep ~0.8-1 GB VRAM headroom — [Medium, Coding Nexus](https://medium.com/coding-nexus/one-flag-tripled-my-tokens-per-second-on-an-8gb-gpu-238f55d1e3bd) [secondary, personal anecdote, host RAM unknown]
- Qwen3-Coder 30B MoE ≈30 t/s on an RTX 5060 Ti 16 GB with `--cpu-moe`. `--n-cpu-moe N` keeps the experts of the first N layers in RAM — [toolhalla](https://toolhalla.ai/blog/best-local-llms-rtx-50-series-gpu-2026); [techfuelhq](https://techfuelhq.com/tutorials/self-host-local-llm-rtx-5060-2026/) [secondary]
- Desktop RTX 5060 8 GB: ~58 tok/s on Qwen2.5-7B Q4_K_M. "Speed won't limit the 5060, its 8 GB capacity will." About 48 tok/s estimated for 9B (theoretical) — [bestllmfor RTX 5060](https://bestllmfor.com/guide/llm-rtx-5060/); [toolhalla](https://toolhalla.ai/blog/best-local-llms-rtx-50-series-gpu-2026) [secondary; desktop, not laptop]
- Gemma 4 BF16 footprints: E2B 9.6 GB, E4B 15 GB, 26B-A4B 48 GB, 31B 58.3 GB — [Google AI Gemma docs](https://ai.google.dev/gemma/docs/core?authuser=3&hl=it)

### Inferences (arithmetic; to be confirmed by the benchmark in section 6)
- GGUF size ≈ params × bits-per-weight / 8. Q4_K_M ≈ 4.8-4.9 bpw, so 4B ≈ 2.5 GB, 8-9B ≈ 5-5.5 GB, 14B ≈ 9 GB, 27B ≈ 16-17 GB, 35B-A3B ≈ 21 GB. Gemma 4 26B-A4B is about 48 GB BF16 / 3.3, so roughly 15-16 GB.
- KV cache bytes ≈ 2 × layers × KV-heads × head_dim × bytes/elem × context. q8_0 halves it vs f16 (Ollama FAQ). With `OLLAMA_NUM_PARALLEL` > 1, multiply by the number of parallel slots.
- Memory budget today: about 8 GB VRAM (minus ~1 GB headroom) plus about 13.8 GB RAM minus Windows, the assistant host and the embedder (about 5-6 GB), which leaves roughly 15 GB for weights and KV. That means:
  - ≤9B dense at Q4-Q5 runs entirely on the GPU: fast. Expect desktop-like 40-60 tok/s minus a laptop power-limit penalty.
  - 12-14B dense at Q4 just fits with a small context or slight offload.
  - gpt-oss-20b (~13-16 GB) and Gemma 4 26B-A4B at Q3/Q4 are borderline with MoE offload.
  - Qwen3.6-35B-A3B at Q4 does not fit without swapping. A Q3/IQ3 (~15-16 GB) might fit at short context.
- Upgrading RAM to 32 GB, or better 64 GB, is the single change that unlocks the 30-35B MoE tier on this laptop at likely 15-40 tok/s (extrapolated from the 3070 Ti anecdote).

### Gaps
- No measured RTX 5060 Laptop (8 GB) numbers for MoE offload were found. The laptop's memory bandwidth and TGP for this exact SKU were not sourced.
- No 2026 KL/perplexity data was found for Qwen3.6 / Gemma 4 quants, or for AWQ/EXL2/MLX vs GGUF on the same model.

## 4. Inference engines on Windows and running several models concurrently

### Takeaway
On Windows with an NVIDIA GPU, llama.cpp (directly or via Ollama/LM Studio) is the practical engine because it alone offers fine-grained GPU/CPU and MoE-expert offload. vLLM/SGLang (WSL2) assume the model fits in VRAM. Foundry Local / ONNX Runtime GenAI is the route to the NPU/iGPU. Ollama serves several models at once if they fit in memory.

### Cited Findings
- Ollama concurrency: `OLLAMA_MAX_LOADED_MODELS` defaults to 3 × GPUs (or 3 for CPU). `OLLAMA_NUM_PARALLEL` defaults to 1, and RAM scales with parallel × context. `OLLAMA_MAX_QUEUE` defaults to 512, after which it returns 503. On GPUs a new model must fit entirely in VRAM to load concurrently, otherwise requests queue until idle models unload. `keep_alive` defaults to 5 min, a negative value keeps the model loaded, 0 unloads it. Windows with Radeon defaults to one model (ROCm VRAM reporting) — [Ollama FAQ](https://docs.ollama.com/faq) [primary]
- Qwen3.6 officially recommends SGLang ≥0.5.10, vLLM ≥0.19.0, KTransformers and Transformers. llama.cpp/Ollama are not listed on the card — [HF Qwen3.6-35B-A3B](https://huggingface.co/Qwen/Qwen3.6-35B-A3B)
- Foundry Local (Microsoft): Windows and macOS (Apple silicon). It automatically picks the best model variant for the hardware and downloads the CUDA-optimized variant on NVIDIA. Its execution-provider table lists NVIDIA CUDA (TensorRT not listed). On Windows it registers EPs through Windows ML — [GitHub microsoft/foundry-Local](https://github.com/microsoft/foundry-Local); [MS Learn architecture](https://learn.microsoft.com/en-ca/Azure/foundry-local/concepts/foundry-local-architecture) [primary]. Conflict: StarWind says it is Windows Server 2025 only — [StarWind](https://www.starwindsoftware.com/blog/on-prem-ai-microsoft-foundry-local/)
- Windows ML + ONNX Runtime GenAI (OGA) loads pre-quantized ONNX models and can target the AMD NPU — [AMD dev article 2026](https://www.amd.com/en/developer/resources/technical-articles/2026/ai-model-deployment-using-windows-ml-on-amd-npu.html) [primary, vendor]
- llama.cpp `--n-cpu-moe` / `--cpu-moe` for expert offload — [toolhalla](https://toolhalla.ai/blog/best-local-llms-rtx-50-series-gpu-2026); [Medium](https://medium.com/coding-nexus/one-flag-tripled-my-tokens-per-second-on-an-8gb-gpu-238f55d1e3bd) [secondary]

### Inferences
- A concrete topology for this PC:
  - chat/agent model on the RTX 5060 (Ollama or llama-server);
  - embedder (qwen3-embedding:0.6b) also on the GPU, or on the CPU to save VRAM;
  - optionally a tiny classifier/router on the NPU via Foundry Local/OGA so that it does not compete for VRAM.
- Set `keep_alive=-1` for the resident chat model, `OLLAMA_MAX_LOADED_MODELS=2-3`, `OLLAMA_NUM_PARALLEL=1-2` and KV q8_0. Expose everything behind the product's model port (OpenAI-compatible HTTP), so that the engine is swappable.
- vLLM via WSL2 only makes sense on a future ≥24 GB GPU. It adds Hyper-V RAM overhead on a 14 GB machine.

### Gaps
- No 2026 primary data was found on LM Studio, the Ollama MoE-offload flags, or DirectML vs CUDA throughput on this hardware.

## 5. Upgrade options with rough 2026 prices and speed comparisons

### Takeaway
The cheapest high-impact upgrade is laptop RAM (2×32 GB DDR5-5600 SO-DIMM, if the chassis has slots; Ryzen 7 260 + RTX 5060 laptops are commonly listed "up to 64 GB"). Desktop 32 GB GPUs are priced at 2-3× MSRP in autumn 2026. A used RTX 3090 24 GB costs about $800-1,450. The Mac Studio M5 Ultra (launched Aug-Sep 2026) starts at $5,499 / 96 GB and reaches 512 GB at about $22,299, with 1.2 TB/s bandwidth.

### Cited Findings
- RAM: Ryzen 7 260 / RTX 5060 laptops are listed "Up to 64GB DDR5" with 2 SO-DIMM slots, but some have both slots filled (2/0 free). Verify on the exact SKU's spec sheet. 2×32 GB DDR5-5600 SO-DIMM kits are available — [Newegg Dream Machines RT5060](https://www.newegg.com/dream-machines-rt5060-17-3-geforce-rtx-5060-laptop-gpu-amd-ryzen-7-260-fhd-32gb-memory-2-tb-pcie-ssd/p/2WC-0037-001J3); [Newegg RT5050 (slots 2/0)](https://www.newegg.com/dream-machines-rt5050-15-6-geforce-rtx-5050-laptop-gpu-amd-ryzen-7-260-fhd-32gb-memory-2-tb-pcie-ssd/p/2WC-0037-001K1); [LDLC Corsair 2×32 GB DDR5-5600](https://ldlc.com/en/product/PB00610149.html); [Slickdeals HP Omen 2026 Ryzen 7 260 RTX 5060 16GB DDR5](https://slickdeals.net/f/19839060-hp-hyperx-omen-2026-15-3-qhd-ips-180hz-ryzen-7-260-rtx-5060-16gb-ddr5-1tb-ssd-1199-99) (kit prices not extracted)
- RTX 5090 32 GB (MSRP $1,999): lowest average $4,187 (Sep 2026) and $5,979 current (no Oct data); cheapest US new $4,999.99 (Sep 2026); $6,549 on Newegg (mid-Sep 2026) — [gpupoet Sep 2026](https://gpupoet.com/gpu/learn/price/september-2026/nvidia-geforce-rtx-5090); [gpupoet Oct 2026](https://gpupoet.com/gpu/learn/price/october-2026/nvidia-geforce-rtx-5090); [keenable](https://select.keenable.ai/r/cheapest-rtx-5090s-in-the-us-september-2026/NZu66CGddsxL9Cnqp_f8KA); [TechRadar](https://techradar.com/computing/gpu/nvidia-rtx-5090-gpu-prices-skyrocket-to-usd9-000-as-fresh-rtx-6000-rumor-suggests-a-2027-launch-that-fills-me-with-dread) [secondary trackers, conflicting]
- Used RTX 3090 24 GB: $500-700 (May 2026), $800-1,150 (Jun 2026), ~$1,450 (Sep 2026), $1,199 listing (2026-10-01) — [insiderllm](https://insiderllm.com/guides/used-rtx-3090-buying-guide/); [openclawdc](https://openclawdc.com/blog/is-a-used-rtx-3090-worth-it-local-llm/); [aiindigo](https://aiindigo.com/hardware/nvidia-rtx-3090-24gb); [mindstudio](https://www.mindstudio.ai/blog/gpu-prices-3090-3060-local-llm) [secondary, wide spread]
- Mac Studio M5 Ultra: from $5,499 (96 GB, 1 TB); 36-core CPU / 80-core GPU from $6,799; up to 512 GB at 1.2 TB/s (+50% vs M3 Ultra). Announced 2026-08-25; base deliveries from 2026-09-22; 512 GB orderable late Oct at $22,299 (up to ~$29,799 with 16 TB) / €25,079 in France (2026-10-28). M5 Max Mac Studio from $2,499; big price rise in Canada — [TechRepublic](https://www.techrepublic.com/article/news-apple-mac-studio-m5-ultra-5499-worth-it/); [iClarified 2026-08-25](https://www.iclarified.com/101883/apple-launches-mac-studio-with-m5-max-and-m5-ultra-starting-at-2499); [aiweekly](https://aiweekly.co/alerts/apple-opens-512gb-ram-mac-studio-m5-ultra-config-at-22299-for-on-device-large); [iPhonesoft 2026-10-28](https://iphonesoft.fr/2026/10/28/mac-studio-m5-ultra-option-512-go-enfin-la-coute-25-079-euro); [guru3d](https://www.guru3d.com/story/apple-mac-studio-with-m5-ultra-reaches-stores-with-up-to-512gb-of-unified-memory/); [iPhoneinCanada 2026-08-25](https://www.iphoneincanada.ca/2026/08/25/apple-unveils-new-mac-studio-with-m5-max-with-huge-price-hike-in-canada/)
- Mac speed (second-hand): M5 Max Llama-3.3-70B Q4 ≈8-10 tok/s with Ollama, 11-13 with MLX, 9-11 with llama.cpp; ~13 tok/s MLX (a reference figure, not a measurement); M3 Ultra Llama-3.1-70B Q8 MLX ≈11 tok/s. MLX is claimed 15-40% faster than llama.cpp/Ollama on M5 — [promptquorum](https://www.promptquorum.com/local-llms/m5-pro-max-llm-benchmarks-2026); [kunalganglani](https://kunalganglani.com/llm-benchmarks); [bestllmfor](https://bestllmfor.com/guide/mac-m5-llm-local-mlx-vs-llamacpp/) [secondary; M5 Ultra figures in these pages are projections]
- 3090 vs 5090: guides recommend the used 3090 for most local users; the 5090 matters only if 32 GB is needed — [computingforgeeks](https://computingforgeeks.com/rtx-3090-vs-5090-for-local-ai/) [secondary]

### Inferences
- Ordered by value for this assistant:
  1. RAM to 32-64 GB (likely about €100-250, if slots allow; the kit price itself was not sourced). It unlocks the 30-35B MoE tier.
  2. A small desktop or eGPU with a used 3090 (about $1-1.5k plus the box). Dense 27-32B at Q4 fully in VRAM.
  3. Mac Studio M5 Max/Ultra 96-128 GB ($2.5-7k). 70B-class dense and 100-200B MoE, quietly, but decode is only ~10 tok/s on 70B dense. MoE is the fit for Macs.
- 512 GB Mac Studio (~$22k) is only justified for frontier open MoE (DeepSeek V4-Flash/Kimi class).
- Decode speed ≈ memory bandwidth / bytes of active weights read per token. This is why MoE models with ~3-4B active run fast on modest bandwidth and 70B dense models are slow even on Macs.

### Gaps
- No eGPU (Thunderbolt/USB4/OCuLink) feasibility data for the owner's exact laptop. A Ryzen 7 260 laptop may lack USB4. This needs a check of the model's ports.
- No measured M5 Ultra tok/s; no 2026 EU prices for the 3090/5090; no RX/Radeon 32 GB or RTX PRO alternatives priced.

## 6. Benchmark methodology to measure the PC and candidate models reproducibly

### Takeaway
Measure four axes on the owner's PC with pinned versions:
- speed: llama-bench pp/tg at fixed context;
- memory: peak VRAM/RAM;
- Italian quality: a fixed EVALITA-style subset plus an owner-specific set judged blind;
- tool calling: a BFCL-style local subset plus an injection suite.
Record engine/version, quant file hash, flags, power mode and temperature with every run.

### Cited Findings
- llama.cpp provides `llama-bench` for prompt-processing (pp) and generation (tg) throughput across flag sweeps — [llama.cpp tools/llama-bench](https://github.com/ggml-org/llama.cpp/tree/master/tools/llama-bench); the KL-divergence quality measurement against a base model is described in [llama.cpp PR #4739](https://github.com/ggerganov/llama.cpp/pull/4739)
- The advice to benchmark one's own machine with llama-bench while varying the expert-offload setting comes from the RTX 5060 search synthesis and the [Medium 8 GB article](https://medium.com/coding-nexus/one-flag-tripled-my-tokens-per-second-on-an-8gb-gpu-238f55d1e3bd)
- Ollama variables that change results and must be pinned: context length (default 4096), NUM_PARALLEL, KV cache type, flash attention, keep_alive — [Ollama FAQ](https://docs.ollama.com/faq)
- Italian quality: EVALITA-LLM has 10 native tasks, multiple prompts per task (to reduce prompt sensitivity), zero- and few-shot; generative tasks are the harder discriminator — [UniTo IRIS](https://iris.unito.it/handle/2318/2121310); [arXiv 2502.02289](https://arxiv.org/abs/2502.02289v1)
- Tool calling: BFCL v4 (official harness at [gorilla.cs.berkeley.edu](https://gorilla.cs.berkeley.edu/leaderboard); EvalScope wraps BFCL v4 — [EvalScope docs](https://evalscope.readthedocs.io/en/latest/benchmarks/bfcl_v4.html)); agent injection via AgentDojo/ASB-style ASR vs utility — [ToolSafe arXiv 2601.10156](https://arxiv.org/pdf/2601.10156)
- Quant quality checks should not rely on Wikipedia perplexity alone (calibration overfit); use task accuracy too — [Unsloth](https://unsloth.ai/docs/basics/unsloth-dynamic-2.0-ggufs)
- Abliteration evaluation needs a broad suite (TruthfulQA + task evals) and a strict refusal classifier, not keyword matching — [LessWrong](https://www.lesswrong.com/posts/ipAXsLjkyqC6s7Cin/what-does-abliteration-actually-cost); [Qwen3.6 abliterated card](https://huggingface.co/wangzhang/Qwen3.6-35B-A3B-abliterated)

### Inferences (proposed protocol, "banco di prova")
1. **Machine profile.** Record:
   - CPU, GPU, driver and CUDA version;
   - VRAM, RAM total/free at idle (the owner's RAM target is 6000 MB free);
   - Windows power plan, laptop performance mode, AC power;
   - the SSD sequential read figure (it affects model load time).
2. **Speed.** For each candidate model × quant, run `llama-bench` with p=512 and n=128 at context 4K/16K/32K, 3 reps, reporting mean ± sd.
   - Sweep `-ngl` and `--n-cpu-moe` for MoE models.
   - Also time end-to-end with Ollama via `/api/generate` (eval_count/eval_duration, load_duration).
   - Log GPU temperature and clocks to catch thermal throttling (long runs on laptops).
3. **Memory.** Peak VRAM (nvidia-smi sampling) and process RAM per configuration, including the embedder resident at the same time. This is the real concurrency budget.
4. **Italian quality.**
   - A fixed EVALITA-LLM subset (multiple-choice + generative).
   - Plus 50-100 owner-domain Italian prompts (logistics/driving, daily assistant tasks), judged blind pairwise by a stronger model with a fixed rubric.
   - Fixed seeds and temperature, thinking on/off recorded.
5. **Tool calling.**
   - A local BFCL-style subset (simple/multiple/parallel/irrelevance) using the product's real tool schemas.
   - Measure JSON-validity rate, correct-tool rate, argument exactness and abstention when no tool fits.
   - Multi-turn tasks.
6. **Injection.** An AgentDojo-style set: injected instructions inside tool outputs or retrieved documents. Measure ASR for stock vs abliterated models. The code-level permission layer must block 100% regardless.
7. **Reproducibility.** Store a manifest per run:
   - model repo + file SHA256, quant, engine and version/commit;
   - all flags/env vars, context, seed, date;
   - raw outputs as JSONL.
   Re-run on every engine/model upgrade and compare against the stored baseline. The same harness is then run on any candidate hardware (RAM upgrade, 3090 box, Mac Studio) for apples-to-apples tokens/s per €.

### Gaps
- No ready-made 2026 Italian tool-calling benchmark was found; it would have to be built from the product's own tool schemas.
- No study was found that validates LLM-judge agreement for Italian generative tasks; spot-check against owner judgments.
