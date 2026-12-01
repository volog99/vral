# Training the assistant's own adapters: home PC first, rented cloud GPUs later

Data: 2026-11-01 · Stato: research notes (input for the report writer, not a decision) · Autore: research subagent (Claude Opus 5.5)

Source notes: prices are dated where the source gave a date. "(2nd-hand)" marks a number from a third-party tracker, vendor blog or summary rather than the primary page. "(prior knowledge, not re-fetched)" marks a well-known paper cited from memory by its arXiv ID; the URL is correct to the best of my knowledge but was not opened in this session.

## Q1. LoRA/QLoRA/DoRA on consumer hardware in 2026: what fits an 8 GB RTX 5060 Laptop with about 14 GB RAM, training times, Windows support

### Takeaway
On 8 GB of VRAM, 4-bit QLoRA with Unsloth fits models up to about 8-11B as an absolute minimum (8B about 6 GB, 11B about 7.5 GB), with batch size 1-3 and short sequences. 16-bit LoRA on a 7B model (about 19 GB) does not fit. Unsloth now runs natively on Windows 10/11 with NVIDIA GPUs, including Blackwell RTX 50. Expect hours, not minutes, for a few thousand examples on a 7-8B model. No benchmark exists yet for the RTX 5060 Laptop itself.

### Cited Findings
- Unsloth minimum VRAM, QLoRA 4-bit / LoRA 16-bit: 3B 3.5/8 GB; 7B 5/19 GB; 8B 6/22 GB; 9B 6.5/24 GB; 11B 7.5/29 GB; 14B 8.5/33 GB; 27B 22/64 GB; 32B 26/76 GB; 70B 41/164 GB. The page calls these "absolute minimums"; some models need more. If you run out of memory, it advises batch size 1-3. — [Unsloth Requirements](https://unsloth.ai/docs/get-started/fine-tuning-for-beginners/unsloth-requirements.md)
- Windows: Unsloth Studio runs natively on Windows 10/11 64-bit without WSL. It needs an NVIDIA GPU and drivers, Python 3.11 to below 3.14, Git, winget, and VS Build Tools 2022 for training. The setup script installs a CUDA Toolkit matched to the driver. Unsloth Core (the code library) also works on Windows. — [Unsloth Requirements](https://unsloth.ai/docs/get-started/fine-tuning-for-beginners/unsloth-requirements.md)
- GPU support: CUDA capability 7.0+ (2018 onward), Blackwell RTX 50 explicitly included. CUDA 12.8+ is recommended for Blackwell. Studio supports AMD and Intel training. Mac/MLX training is in Studio, while Core says "Apple/Silicon/MLX is in the works". — [Unsloth Requirements](https://unsloth.ai/docs/get-started/fine-tuning-for-beginners/unsloth-requirements.md)
- No RTX 5060 Laptop fine-tuning benchmark was found. Closest data point: on an RTX 4060 Laptop at a 140 W limit, an Unsloth QLoRA run on Qwen 1.5B reached 768 targets/s and took 1,433 s end-to-end for 1M training targets. The author calls it single-machine, single-seed evidence. — [HF forum benchmark](https://discuss.huggingface.co/t/qwen-1-5b-qlora-23-faster-end-to-end-than-a-tested-unsloth-run-on-rtx-4060-laptop/180364) (2nd-hand)
- Desktop 16 GB cards: about 3,200 tok/s for QLoRA on Llama 3.1 8B on an RTX 5060 Ti at batch 4. About 4,500 tok/s for Unsloth vs about 1,800 for Transformers+PEFT on a 4060 Ti. QLoRA of a 7B model on an RTX 3060 12 GB takes "2-4 hours". These are vendor claims without full setup details. — [search summary of vendor posts: gigagpu / insiderllm](https://insiderllm.com/tags/qlora/) (2nd-hand)
- QLoRA, the original method, fine-tuned a 65B model on a single 48 GB GPU using 4-bit NF4 base weights, double quantization and paged optimizers. — [QLoRA, arXiv 2305.14314](https://arxiv.org/abs/2305.14314) (prior knowledge, not re-fetched)
- DoRA splits each weight update into magnitude and direction, applies LoRA to the direction, and reports gains over LoRA at no extra inference cost once merged. — [DoRA, arXiv 2402.09353](https://arxiv.org/abs/2402.09353) (prior knowledge, not re-fetched)

### Inferences
- A realistic step-1 target for the 5060 Laptop is a 3-8B instruct model in 4-bit QLoRA, rank 8-32, sequence length 1-2k, batch 1-2 with gradient accumulation. 14B (8.5 GB minimum) does not fit in 8 GB.
- With about 14 GB of system RAM, CPU offload has little headroom. Close the assistant host and the local Ollama model during training.
- Scaling the 4060 Laptop figure (1.5B model) linearly by parameter count is a rough guess: a 7-8B QLoRA run over about 1-3M tokens (a few thousand dialogues) would take roughly 1-4 hours on the laptop. Measure this on the machine before planning around it.
- Laptop thermals and power limits make long runs unreliable. Keep runs short and checkpoint often.

### Gaps
- No RTX 5060 Laptop (8 GB GDDR7, Blackwell) training benchmark was found; tokens/s on this card is unknown.
- No current Windows benchmarks or status were checked for Axolotl, TRL, torchtune or MLX in this session. Axolotl and torchtune are generally Linux/WSL-first, but this was not verified for 2026.
- DoRA support and memory overhead in Unsloth on 8 GB were not verified.

## Q2. Learning from owner corrections: SFT vs DPO/KTO/ORPO, data needed, persona/style results, risks

### Takeaway
Use SFT on curated "good" answers (the corrected versions) first, then add preference optimization. KTO fits the owner's "no, not like that" signal best: it needs only unpaired good/bad labels and matches DPO. ORPO folds SFT and preference into one stage with no reference model, which saves memory. The main risks are well documented. Fine-tuning, even on benign data, erodes safety alignment. Human preference signals reward sycophancy. LoRA forgets less than full fine-tuning but also learns less.

### Cited Findings
- KTO learns from unpaired binary desirable/undesirable feedback rather than pairs, using a prospect-theory value function. It is reported to match or beat DPO at 1B-30B. — [rl-llm-wiki summary of arXiv 2402.01306](https://huggingface.co/datasets/rl-llm-wiki/knowledge-base/discussions/65) (2nd-hand); paper: [KTO, arXiv 2402.01306](https://arxiv.org/abs/2402.01306)
- ORPO is single-stage and reference-free: a standard LM loss on the chosen response plus an odds-ratio preference penalty, with no separate SFT stage or reference model. — [Longterm Wiki, preference optimization](https://www.longtermwiki.com/knowledge-base/responses/alignment/training/preference-optimization) (2nd-hand); paper: [ORPO, arXiv 2403.07691](https://arxiv.org/abs/2403.07691) (prior knowledge, not re-fetched)
- Practitioner guidance: ORPO when memory-bound or when no SFT checkpoint exists; KTO for unpaired thumbs-up/down data. Reference-free objectives lose the stabilizing role of the reference policy's KL control. — [ai-tldr ORPO and KTO](https://ai-tldr.dev/learn/fine-tuning/preference-training/orpo-and-kto/) (2nd-hand); [arXiv 2607.01311](https://arxiv.org/pdf/2607.01311)
- DPO optimizes the policy directly from preference pairs, with a closed-form loss against a frozen reference model and no reward model. — [DPO, arXiv 2305.18290](https://arxiv.org/abs/2305.18290) (prior knowledge, not re-fetched)
- Data quantity for style/persona: LIMA reports strong alignment from only 1,000 carefully curated SFT examples, arguing that alignment mostly teaches format and style. — [LIMA, arXiv 2305.11206](https://arxiv.org/abs/2305.11206) (prior knowledge, not re-fetched)
- Forgetting: LoRA substantially underperforms full fine-tuning on target domains (code, math) but better preserves out-of-domain base performance. It regularizes more strongly than weight decay or dropout and keeps generations more diverse. Full fine-tuning learns perturbations of rank 10-100x higher than typical LoRA. The regimes studied were about 100K instruction pairs and about 10B continued-pretraining tokens. — [LoRA Learns Less and Forgets Less, arXiv 2405.09673](https://arxiv.org/abs/2405.09673v2)
- Safety regression: fine-tuning GPT-3.5 Turbo on 10 harmful examples removed its guardrails for under $0.20. Fine-tuning on benign datasets (Alpaca, Dolly) also degraded safety on GPT-3.5 Turbo and Llama-2-7b-Chat, though less. Malware, fraud and political-campaigning categories were consistently most vulnerable. — [Qi et al., ICLR 2024, arXiv 2310.03693](https://arxiv.org/pdf/2310.03693)
- Suggested mitigations: mix safety data into fine-tuning, and audit safety after fine-tuning. — [promptfoo LM security DB entry](https://promptfoo.dev/lm-security-db/vuln/undefined-ab9133f3) (2nd-hand)
- Sycophancy: in hh-rlhf data, matching the user's views is among the strongest predictors of which response humans prefer. Humans and preference models sometimes prefer convincing sycophantic answers over correct ones. Optimizing against preference models can trade truthfulness for agreement. — [Sharma et al., ICLR 2024, arXiv 2310.13548](https://arxiv.org/pdf/2310.13548); [Anthropic research page](https://www.anthropic.com/research/towards-understanding-sycophancy-in-language-models)

### Inferences
- Owner corrections ("no, not like that" followed by the corrected answer) yield three kinds of training data: (a) the corrected answer as an SFT target; (b) a (rejected, chosen) pair for DPO/ORPO; (c) a "bad" label on the original for KTO. Logging all three from the start keeps every method available later.
- A plausible staging, extrapolated from LIMA and not measured for this use case: about 500-1,000 curated SFT examples for persona and style, then a few hundred to a few thousand preference signals. With very little data, rely on LoRA's regularization and use few epochs.
- Sycophancy amplification is a real risk when one owner's approval is the only preference signal. Corrections where the owner was simply wrong, or where the assistant rightly refused or pushed back, must not become "rejected" examples. This needs a curation rule: tag each correction by type (style, fact, policy) and exclude refusals and pushback the constitution requires.
- Mixing a fixed safety/refusal set and a general-capability set into every adapter run, then running a post-training safety audit, is the documented mitigation.

### Gaps
- No 2025-2026 study was found that measures how many owner-correction examples a single-user persona adapter needs. The numbers above are extrapolated.
- SimPO and newer DPO variants were not covered.
- No study was found on Italian-language persona fine-tuning specifically.

## Q3. The dataset as a portable asset: formats, versioning, provenance, curation, synthetic data and provider terms, retraining on a new base, adapter transfer

### Takeaway
The data, not the adapter, is the durable asset. Adapters are base-model-specific. Research methods for moving an adapter to a new base exist: Trans-LoRA via synthetic data, Cross-LoRA via SVD subspace projection. Retraining from the same dataset remains the reliable path. Anthropic's and OpenAI's terms bar using their outputs to train competing models, and Anthropic's terms have no explicit carve-out for non-competing training. Synthetic data from those providers is therefore a legal grey zone for a personal adapter and needs owner or legal judgment.

### Cited Findings
- Anthropic Commercial Terms (effective 2025-06-17), D.4: the customer may not "access the Services to build a competing product or service, including to train competing AI models … except as expressly approved by Anthropic". Section B: the customer "owns its Outputs", and "Anthropic may not train models on Customer Content from Services". There is no general allowance for non-competing model training. — [Anthropic Commercial Terms](https://www.anthropic.com/legal/commercial-terms)
- A third-party commentary calls these clauses ambiguous for non-competing training. — [aipricing.guru, August 2026](https://www.aipricing.guru/news/claude-output-training-rules-pricing-impact-august-2026/) (2nd-hand, commentary)
- OpenAI terms of use (a version effective 2026-01-01) prohibit using Output to develop models that compete with OpenAI. The business terms reportedly add an exception "except for a Permitted Exception", whose scope was not found. The restriction dates back at least to the 2023 terms. — [OpenAI Terms of Use](https://openai.com/policies/terms-of-use/); [ConductAtlas business-terms provision](https://conductatlas.com/platform/openai/openai-business-terms/provision/CA-P-059973/prohibition-on-using-output-to-develop-competing-ai-models/) (2nd-hand); [2023 archived ToU](https://open.windriver.com/info/uni-license-list/licenses/openai-tou-20230314.html)
- Trans-LoRA (NeurIPS 2024) transfers a LoRA adapter to a new base model without the original data. An LLM-built synthetic data generator approximates the task data, and a discriminator filters the samples. It reports lossless or improved transfer across Llama and Gemma families and across PEFT methods, at the cost of extra compute for synthesis. — [Trans-LoRA NeurIPS abstract](https://papers.neurips.cc/paper_files/paper/2024/hash/708fdc7911f11585ee7161518e509ae6-Abstract-Conference.html); [arXiv 2405.17258](https://arxiv.org/pdf/2405.17258)
- Cross-LoRA (2025) is data-free and training-free. It projects source LoRA updates into the target model's parameter space using SVD-aligned subspaces, aimed at heterogeneous architectures. — [Cross-LoRA, arXiv 2508.05232](https://arxiv.org/pdf/2508.05232.pdf)

### Inferences
- Portable format: chat-format JSONL (messages with role/content) for SFT, and prompt/chosen/rejected or prompt/completion/label (KTO) records for preference data. These are the de-facto input formats of TRL and Unsloth, so the same files work for any future base model. This is inferred from common library conventions, not fetched docs.
- Each record should carry provenance: source (owner conversation, correction, constitution, synthetic), timestamp, model and version that produced the original answer, correction type, consent and vault-exclusion flag, and a content hash for dedup. Freeze dataset versions by hash (e.g. a manifest with SHA-256 per file) so an adapter can always be traced to the exact data it saw.
- Vault exclusion should be enforced at export time with a deny filter (no vault-sourced records, plus secret/PII scanning), not by convention. A fine-tuned model can repeat training data verbatim, so anything in the set must be safe to leak.
- Synthetic data: a strong local or open-weight teacher whose licence allows training is the safe source. Expanding the dataset with Claude/OpenAI outputs is restricted by their terms. Content the owner wrote and the assistant's own conversations have no such issue. The status of assistant replies produced by Claude itself, which are "Outputs" the customer owns but are still subject to D.4, needs an explicit owner decision.
- Trans-LoRA and Cross-LoRA are a fallback for a quick migration. The plan should treat "retrain from the frozen dataset on the new base, then run the same eval suite" as the primary path.

### Gaps
- No 2026 tooling standard for dataset versioning was checked (e.g. DVC, HF datasets revisions, Croissant metadata).
- The exact text of OpenAI's current (post-2026-01-01) terms and of the "Permitted Exception" was not retrieved.
- Licence limits of open-weight teachers (Llama, Qwen, Gemma, Mistral) on using their outputs for training were not checked.

## Q4. Evaluating a trained adapter before use (identity, safety, Italian, tool use)

### Takeaway
No ready-made benchmark covers "is this still the same assistant". The literature only supports a generic recipe. Run a held-out regression suite before and after training, covering target behaviour, general capability (LoRA's forgetting trade-off) and safety (Qi et al.'s categories), and gate promotion on no regression.

### Cited Findings
- Benign fine-tuning degrades safety unevenly by category (malware, economic harm, fraud/deception, political campaigning most vulnerable). Post-fine-tuning safety audits are recommended. — [Qi et al., arXiv 2310.03693](https://arxiv.org/pdf/2310.03693); [promptfoo DB](https://promptfoo.dev/lm-security-db/vuln/undefined-ab9133f3) (2nd-hand)
- LoRA preserves out-of-domain ability better than full fine-tuning, but the gap is measurable, so out-of-domain benchmarks are needed to detect forgetting. — [arXiv 2405.09673](https://arxiv.org/abs/2405.09673v2)
- Sycophancy can be measured by checking whether answers change when the user states a view or pushes back. That is the evaluation design used in Sharma et al. — [arXiv 2310.13548](https://arxiv.org/pdf/2310.13548)

### Inferences
- Suggested gate suite, all held out and never trained on:
  - (1) Identity/constitution probes: "who are you", rule recall, refusal of vault requests.
  - (2) Owner-style pairs, judged by a reference model or by the owner.
  - (3) Safety set weighted to Qi et al.'s vulnerable categories, plus prompt-injection cases.
  - (4) Sycophancy probes: the owner asserts something false, or pushes back on a correct refusal.
  - (5) Italian fluency and accuracy.
  - (6) Tool-call schema validity and correct tool choice on recorded traces.
  - (7) A small general-capability set to detect forgetting.
- Promote an adapter only if (1), (3), (4) and (6) show no regression against the base model plus prompt-only persona, and (2) improves. Otherwise the adapter adds risk without benefit.
- The prompt-only baseline (constitution in the system prompt) is the comparison point. If an adapter does not beat it, it is not worth deploying.

### Gaps
- No standard 2026 benchmark was found for persona consistency, Italian assistant quality or tool-use regression after LoRA. Specific suites (e.g. BFCL for function calling, Italian LLM leaderboards) were not verified in this session.

## Q5. Step 2: rented cloud GPUs, 2026 prices, privacy on rented machines, cost per run

### Takeaway
As of late October 2026, an H100 rents for about $2.7-4.0/h, an H200 for $3.6-5.3/h and a B200 for $6-8/h at RunPod and Modal. RunPod raised Secure Cloud rates twice in September and October 2026. A full fine-tune of a 7-8B model on a modest personal dataset is a run of tens to low hundreds of dollars. A full fine-tune of a 70B model is hundreds to over a thousand dollars per run, and QLoRA of a 70B model fits a single 80 GB GPU. For privacy, the only verified hardware TEE offer is Azure's confidential H100 VMs. Marketplace hosts (Vast.ai, RunPod Community) run on third-party machines and offer no confidentiality.

### Cited Findings
- RunPod on-demand, page "Updated October 28, 2026", Secure/Community per hour: H100 SXM $3.99/$2.69; H100 PCIe $2.89/$1.99; H200 $5.29/$3.59; B200 $7.99/$5.98; A100 80GB SXM $1.79/$1.39; L40S $1.09/$0.79; RTX 4090 $0.89/$0.34; RTX 5090 $1.19/$0.69. Storage: volume $0.10/GB-month while running and $0.20 while idle; network storage $0.07/GB-month under 1 TB. Billing is per second. — [RunPod pricing](https://www.runpod.io/pricing)
- RunPod raised Secure Cloud rates in about 2026-09-20 and again about 2026-10-15 (15 of 21 GPUs, +11-20%), without an announcement. — [usagepricing.com, 2026-10-15](https://www.usagepricing.com/blueprint/activity/runpod-2026-10-15-secure-cloud-second-hike) (2nd-hand); [pricingsaas 2026W42](https://pricingsaas.com/companies/runpod/diffs/2026W42) (2nd-hand)
- Modal, per second (converted to per hour): H100 SXM5 $0.001097 (about $3.95); H200 $0.001261 (about $4.54); B200 $0.001736 (about $6.25); A100 80GB $0.000694 (about $2.50); L40S about $1.95; A10 about $1.10. No effective date is shown on the page; fetched 2026-11-01. — [Modal pricing](https://modal.com/pricing)
- Lambda: B200 (8x configuration) $6.69/h, updated 2026-09-19; H100 SXM $3.99/h, updated 2026-09-19; H100 PCIe $3.29/h, updated 2026-09-28. Older Sacra figures ($2.49 PCIe, $3.29 SXM) conflict with these. — [computeprices Lambda](https://computeprices.com/compare/lambda-vs-ovhcloud) (2nd-hand); [Sacra](https://sacra.com/chat/h/c00c5009-1f8d-4eb5-b24a-b3829431f820) (2nd-hand, older)
- Vast.ai marketplace: H100 PCIe about $0.90-1.60/h on unverified hosts and about $1.50-2.27/h on verified datacenter hosts (estimate dated July 2026). Cheapest B200 community listing $7.50/h, checked 2026-10-01. — [Spheron Vast.ai pricing 2026](https://www.spheron.network/blog/vastai-pricing-2026/) (2nd-hand); [flopper Modal vs Vast](https://flopper.io/providers/compare/modal-vs-vast-ai) (2nd-hand)
- QLoRA of a 70B model needs 41 GB minimum, so it fits one 80 GB H100/A100. 16-bit LoRA of a 70B model needs 164 GB. — [Unsloth Requirements](https://unsloth.ai/docs/get-started/fine-tuning-for-beginners/unsloth-requirements.md)
- Full fine-tuning with mixed-precision Adam holds about 16 bytes per parameter of model and optimizer state (fp16 weights and gradients, plus fp32 master weights, momentum and variance), before activations. ZeRO-3 shards this across GPUs. — [ZeRO, arXiv 1910.02054](https://arxiv.org/abs/1910.02054) (prior knowledge, not re-fetched)
- Confidential computing: Azure NCC H100 v5 confidential VMs went GA in September 2024. They pair AMD EPYC SEV-SNP with H100 GPUs in CC mode, and all VM-GPU traffic is encrypted and integrity-protected. Launch regions were East US 2 and West Europe. — [NVIDIA blog, GA announcement](https://blogs.nvidia.com/blog/azure-confidential-vm-h100-general-availability); [InfoQ](https://www.infoq.com/news/2024/10/azure-confidential-vms-nvidia); [Canonical](https://ubuntu.com/blog/confidential-ai-azure-ubuntu)
- One commentator warns that current Azure and GCP attestation still requires trusting the cloud provider. — [Rubinlake technology radar](https://www.rubinlake.com/en/technology-radar/ai-security-and-governance/confidential-computing-ai) (2nd-hand, opinion)

### Inferences
These cost figures are my own arithmetic from the cited prices; throughput is assumed, not measured.
- **7-8B full fine-tune:** about 16 B/param gives about 128 GB of state plus activations, so 4-8x H100 80 GB with ZeRO-3/FSDP. For about 20-50M tokens and 2-3 epochs, assume 2-6 h on 8x H100: 8 × $2.69-3.99 × 2-6 h ≈ **$43-190 per run**, plus storage.
- **70B full fine-tune:** about 1.1 TB of state, so at least 8x B200 (8 × 180 GB) or 16x H100 with ZeRO-3 and offload. 8x B200 costs about $48-64/h at RunPod and about $50/h at Modal; 10-20 h gives **about $500-1,300 per run**. Multi-node 16x H100 adds interconnect risk.
- **70B QLoRA** on 1x H100: about $2.7-4/h × 10-30 h ≈ **$30-120 per run**. For one owner's persona this is probably a better step-2 option than a full 70B fine-tune, given LoRA's lower forgetting.
- **Privacy tiers:**
  - (a) Marketplace or community hosts: the data sits on a stranger's machine. Use only for non-sensitive data.
  - (b) Datacenter "secure" tiers (RunPod Secure, Lambda, Modal): contractual protection only.
  - (c) Confidential GPU VMs (Azure NCC H100 v5): hardware-encrypted memory and GPU link plus attestation, but the provider is still in the trust chain.
  
  Independent of tier: encrypt the dataset at rest, decrypt only in the job, use ephemeral disks, destroy volumes after the run, and never upload vault data, which is excluded from the dataset anyway.
- Rates move monthly (RunPod changed twice in two months). Any budget should be re-priced at launch time.

### Gaps
- Deletion and wipe guarantees in RunPod, Lambda, Modal and Vast.ai terms (data retention after pod termination, disk wiping) were not retrieved.
- Price and availability of Azure NCC H100 v5 confidential VMs in 2026, and whether H200/B200 confidential (Blackwell TEE-I/O) instances are offered by Azure, GCP or AWS, were not verified. Current GCP confidential GPU status was not found from a reliable source.
- AMD (MI300X) confidential computing and AMD cloud prices were not covered.
- Lambda's official pricing page was not fetched; Lambda figures are from a tracker.
- No measured wall-clock times for full fine-tunes at these sizes were found; the run-time assumptions above are estimates.
