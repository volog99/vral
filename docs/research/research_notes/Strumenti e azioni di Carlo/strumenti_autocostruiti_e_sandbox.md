# Self-built tools and sandboxed execution for a local assistant (Windows 11 Home, .NET 10) - state of the art 2025-2026

Data: 2026-11-02 · Stato: research notes (design input, not evidence of implementation) · Autore: research subagent
Scope: the lifecycle "write tool + tests in sandbox -> declare capability contract -> cross-model review + automated contract checks -> sign -> probation -> promote / kill".
Note on sources: claims marked "(prior knowledge, verify)" come from the researcher's training data (cutoff mid-2026) and were not re-fetched in this session; everything else has a fetched or searched source.

## 1. Agents that create and curate their own tools, and what failed

### Takeaway
Self-built tool libraries work (ToolMaker 80% vs OpenHands 20% on its benchmark; Alita builds MCP servers on demand), but they keep failing in the same ways: the library bloats and overlaps, so retrieval gets worse (ToolLibGen exists to fix this). Skills are rarely revised once stored (Voyager), and tools verified only by self-written tests overfit. Public skill stores turned into a malware channel in 2026 (ClawHub/ClawHavoc). Treat a self-made tool as untrusted code from the moment it is written, with an explicit curation loop for merging, retiring and versioning it.

### Cited Findings
- **Voyager (2023)** keeps a skill library of executable programs that solved a task, each indexed by an embedding of its description for retrieval. Its iterative prompting loop uses execution errors, environment feedback and self-verification by another LLM — [Voyager arXiv 2305.16291](https://www.arxiv-vanity.com/papers/2305.16291); [TDS review](https://towardsdatascience.com/tool-use-agents-and-the-voyager-paper-5a0e548f8b38)
- A Voyager limitation: the paper does not deal with updating skills already in the library, so stored skills are effectively append-only — [theahura review](https://theahura.substack.com/p/llms-are-programming-languages-a)
- **LATM (LLMs As Tool Makers, 2023)**: a strong model (GPT-4) writes a Python tool, checks it on a few held-out examples with self-written unit tests and wraps it with usage demos. A cheaper model (GPT-3.5) then reuses it, and a dispatcher caches tools per task type — [arXiv 2305.17126](https://arxiv.org/abs/2305.17126) (prior knowledge, verify)
- **CRAFT (ICLR 2024)** offers general tool creation plus retrieval over specialised toolsets, with tools created offline and retrieved at inference time — [arXiv 2309.17428](https://arxiv.org/abs/2309.17428); [ICLR poster](https://iclr.cc/virtual/2024/poster/19043). From prior knowledge (verify): CRAFT also abstracts, validates and deduplicates created tools, because raw generated tools were too specific and redundant.
- **ToolMaker (ACL 2025)** turns a paper plus its GitHub repo into a callable tool: it installs dependencies, writes code and debugs itself in a closed loop. The environment snapshot is a reproducible Docker image. On TM-BENCH (15 tasks, more than 100 unit tests) it implements 80% of tasks correctly, against 20% for OpenHands. Badly documented or broken repos remain a failure source — [arXiv 2502.11705](https://arxiv.org/pdf/2502.11705); [review](https://www.themoonlight.io/review/llm-agents-making-agent-tools)
- **Alita (May 2025)** starts from a web agent plus a code interpreter, not a large predefined toolset. It wraps the code it generates into reusable MCP servers and runs "MCP Brainstorming" to assess capability gaps before execution — [arXiv 2505.20286](https://www.arxiv.org/abs/2505.20286)
- **Alita-G (Oct 2025)** distils candidate MCPs from successful trajectories and abstracts them into parameterised primitives in an "MCP Box". At inference it picks tools by retrieval, and reports about a 15% relative gain over a baseline on GAIA, PathVQA and HLE (the snippet was truncated) — [arXiv 2510.23601](https://arxiv.org/html/2510.23601v1)
- **ToolLibGen (Salesforce, Oct 2025)** shows that creating one tool per question makes the toolset grow linearly and the search space intractable. It clusters ad-hoc tools and merges overlapping ones into a class with a facade. A Coding Agent writes the merged code and a Reviewing Agent checks it until it fully preserves the capabilities of the original tools. Retrieval accuracy and reasoning both improve — [arXiv 2510.07768](https://arxiv.org/html/2510.07768v1)
- **Skill stores as a supply-chain attack surface**: a Koi Security audit in Feb 2026 found 341 malicious skills in OpenClaw's ClawHub, about 11.9% of 2,857 (campaign "ClawHavoc"). Bitdefender estimated about 17% of the early skills it sampled were malicious — [eSecurity Planet](https://esecurityplanet.com/threats/hundreds-of-malicious-skills-found-in-openclaws-clawhub); [Antiy ClawHavoc analysis](https://www.antiy.net/p/clawhavoc-analysis-of-large-scale-poisoning-campaign-targeting-the-openclaw-skill-market-for-ai-agents/)
- ClawHub then added VirusTotal and "ClawScan" screening. Unit 42 (published 2026-06-23) still found 5 skills that got past those checks between February and May — [Unit 42](https://unit42.paloaltonetworks.com/?p=182742); [CSA research note 2026-06-24](https://labs.cloudsecurityalliance.org/research/csa-research-note-ai-skill-supply-chain-attacks-20260624-csa/); [CSA note 2026-07-07 PDF](https://labs.cloudsecurityalliance.org/wp-content/uploads/2026/07/CSA_research_note_openclaw_clawhub_supply_chain_risk_20260707-csa-styled.pdf)
- Skills are partly Markdown instructions that run with the agent's full authority, so scanners built for code (npm/PyPI-style) miss them. The recommended mitigations are pinning to commit hashes, granular per-action approval and zero-trust permissions per skill — [CSA research note](https://labs.cloudsecurityalliance.org/research/csa-research-note-ai-skill-supply-chain-attacks-20260624-csa/); [secondary summary](https://codex.danielvaughan.com/2026/06/07/agent-skill-supply-chain-crisis-clawhavoc-toxicskills-skillsieve-codex-cli-defence/) (secondary blog)
- Other figures (for example "at least 1,184 malicious skills Feb-May 2026") appear only in secondary coverage and could not be verified — [eSecurity Planet](https://esecurityplanet.com/threats/hundreds-of-malicious-skills-found-in-openclaws-clawhub)

### Inferences
- The failures cluster in four places: (a) **library entropy**, meaning duplicates, near-duplicates and too-specific tools; (b) **verification by the author**, where the tool maker writes its own tests and they pass trivially; (c) **no maintenance path**, with no versioning, deprecation or re-validation when dependencies or the world change; (d) **trust collapse in shared stores**. A lifecycle spec needs a step for each: a dedup/merge step in the style of ToolLibGen, tests written or extended by a different model than the author, versioned tools with a retire state, and no external skill import without the full pipeline.
- Alita's MCP-as-tool-format fits a host that already speaks MCP. But the tool's *declared* capabilities must come from a host-side manifest, not from the MCP server's self-description, because self-descriptions are exactly what poisoned skills abuse.
- Since none of the academic systems (Voyager, LATM, CRAFT, ToolMaker, Alita) has a security model, the capability contract plus probation is where this design would go beyond the literature.

### Gaps
- No survey quantifying tool-creation failure modes across systems was found; the failure list above is put together from individual papers.
- No paper found measured the *safety* (as opposed to accuracy) of LLM-generated tools in a library.

## 2. Capability-based sandboxes on Windows 11 Home

### Takeaway
On Windows 11 Home, **Windows Sandbox and Hyper-V are unavailable**. gVisor and Firecracker are Linux/KVM-only (usable only inside WSL2). The realistic options are: (1) **WebAssembly components on Wasmtime**, with capability grants per instance, microsecond instantiation and no OS feature needed; this is the best fit for small self-written tools. (2) **AppContainer / LPAC** via Win32 APIs for native processes, with capability SIDs for network and per-object ACLs for files. (3) **Docker Desktop on the WSL2 backend**, Linux containers only, heavier. (4) **Deno** permissions as a convenience layer, not a security boundary, given its 2025-2026 bypass CVEs. Host-side .NET embedding of WASI 0.2 components is still immature.

### Cited Findings
**Windows Sandbox / Hyper-V**
- Windows Sandbox is supported on Pro, Enterprise, Pro Education/SE and Education, and Microsoft Learn states it is "currently not supported on Windows Home edition". The Home workarounds circulating online are unofficial and can break with updates — [Microsoft Learn (Windows Sandbox)](https://learn.microsoft.com/vi-vn/windows/security/application-security/application-isolation/windows-sandbox); [51sec workaround guide](https://blog.51sec.org/2025/03/install-sandbox-on-windows-11-home.html)
- Windows Sandbox uses the same hardware virtualisation as Hyper-V and discards all state on close — [Windows security book, application isolation](https://learn.microsoft.com/windows/security/book/application-security-application-isolation)

**Docker on Home**
- On Home, Hyper-V is not available, so Docker Desktop must use the WSL2 backend. Only Linux containers are possible; Windows containers need Pro or Enterprise. Requirements: Windows 11 64-bit Home 21H2+, WSL 1.1.3.0+ (an older page says 2.1.5+, so the sources conflict), SLAT CPU, 4 GB RAM, virtualisation enabled in BIOS. A per-user install needs no admin and uses WSL2 only — [Docker docs: install on Windows](https://docs.docker.com/desktop/setup/install/windows-install.md); [Docker forum](https://forums.docker.com/t/docker-desktop-on-windows-11-home/137131)

**AppContainer / LPAC / Win32 app isolation (native, available on Home)**
- An AppContainer token carries a Package SID plus capability SIDs. Without the `internetClient` (network) capability the process cannot reach the network. Access is the *intersection* of the user and AppContainer grants, and the process runs at Low IL — [Microsoft Learn: Launch an AppContainer](https://learn.microsoft.com/windows/win32/secauthz/implementing-an-appcontainer#appcontainer-overview)
- **LPAC** (Less Privileged AppContainer) needs explicit capabilities even for the registry (`registryRead`) and COM (`lpacCom`). A process can launch an AppContainer child itself by choosing a moniker, creating the profile and setting process/thread attributes; capability SIDs come from `DeriveCapabilitySidsFromName` — [same page](https://learn.microsoft.com/windows/win32/secauthz/implementing-an-appcontainer#appcontainer-overview)
- AppContainer isolates files and registry (read-write only to granted objects), the network (separate Internet, Intranet and server grants), devices and credentials. Localhost access is not allowed by default — [AppContainer isolation](https://learn.microsoft.com/windows/win32/secauthz/appcontainer-isolation); [Windows security book](https://learn.microsoft.com/windows/security/book/application-security-application-isolation)
- Network-capability failures can be diagnosed with `NetworkIsolationDiagnoseConnectFailureAndGetInfo` (networkisolation.h) — [Microsoft Learn networkisolation.h](https://learn.microsoft.com/windows/win32/api/networkisolation/)
- **Win32 app isolation** (Windows 11 24H2+) builds on AppContainer and declares capabilities in the MSIX manifest. Its Application Capability Profiler "learn mode" logs the capabilities an app would need, a dynamic way to discover a capability contract — [Windows security book](https://learn.microsoft.com/windows/security/book/application-security-application-isolation); [Intro pack/deploy](https://learn.microsoft.com/windows/apps/get-started/intro-pack-dep-proc#appcontainer-or-medium-il)
- AppContainer capabilities are coarse for the network: internet yes or no, not per host. Per-host egress control needs a broker or proxy, or WFP filters. Anthropic's open-source `sandbox-runtime` has an *alpha* native Windows backend that does exactly this: a WFP egress fence, a write-restricted token and explicit NTFS ACLs, with a one-time elevated install that creates an `srt-sandbox` local account and machine-wide WFP filters. It is labelled a research preview with documented holes — [aiweekly](https://aiweekly.co/alerts/anthropic-open-sources-claude-code-sandbox-under-apache-20); [developersdigest comparison](https://www.developersdigest.tech/blog/coding-agent-local-sandbox-compared-2026) (secondary)
- Claude Code's built-in sandboxed Bash tool does not support native Windows and needs WSL2 or a container/VM — [Claude Code docs (de)](https://code.claude.com/docs/de/sandboxing.md)

**WebAssembly component model + WASI**
- **WASI 0.3.0 was ratified and released on 2026-06-11.** Async is native in the Component Model (`async func`, `stream<T>`, `future<T>`), replacing `wasi:io` pollables. `wasi:http` now has `service` and `middleware` worlds in place of the 0.2 `proxy` world. Wasmtime 45 runs the RC, and "Wasmtime 46 will ship WASI 0.3.0 with Component Model Async enabled by default" — [Bytecode Alliance: WASI 0.3](https://bytecodealliance.org/articles/WASI-0.3); [wasi.dev P3](https://wasi.dev/releases/wasi-p3)
- Guest toolchains for 0.3: Rust (wit-bindgen, wasip3), jco for JS. C# async guest bindings via wit-bindgen are "in progress". Runtimes that support 0.3 also run 0.2 components, so migration is optional — [Bytecode Alliance: WASI 0.3](https://bytecodealliance.org/articles/WASI-0.3); [migration guide](https://component-model.bytecodealliance.org/design/migrating-to-p3.html)
- A blog that says WASI 0.3 shipped in Feb 2026 with Wasmtime 37+ conflicts with the official June 2026 date and is unreliable — [codercops](https://blog.codercops.com/blog/wasi-03-native-async-webassembly-server-2026)
- The capability model has no ambient authority: a component reaches only the imports the host links (filesystem only through preopened directories, network only if `wasi:sockets`/`wasi:http` are linked). The host can intercept every outgoing HTTP request (in wasmtime-wasi-http, a `send_request` hook) to enforce an allowlist — [component model docs](https://component-model.bytecodealliance.org/design/migrating-to-p3.html) (prior knowledge, verify the exact hook API)
- **Startup cost**: Wasmtime took instantiation "from milliseconds to microseconds" using copy-on-write memory init, the pooling allocator and `InstancePre` (pre-resolved imports). The pooling allocator is off by default, needs a large virtual memory reservation and fixed limits, and its tuning is Linux-focused, "with Windows less optimized" — [Wasmtime 10 performance](https://bytecodealliance.org/articles/wasmtime-10-performance); [fast instantiation guide](https://docs.wasmtime.dev/examples-fast-instantiation.html); [PoolingAllocationConfig](https://docs.wasmtime.dev/api/wasmtime/struct.PoolingAllocationConfig.html)
- **.NET host side**: wasmtime-dotnet support for hosting WASI 0.2 components is still a work-in-progress PR (#360, `Wasmtime.Components` namespace). It has no WIT `resource` support and stays pinned to an old C API (v35, while resource support only reached the C API in v42); merge state is unconfirmed — [wasmtime-dotnet PR #360](https://github.com/bytecodealliance/wasmtime-dotnet/pull/360)
- **.NET guest side**: componentize-dotnet (NativeAOT-LLVM) builds C# into WASI components, with preview NuGet packages (0.6.0-preview) — [componentize-dotnet](https://github.com/bytecodealliance/componentize-dotnet); [NuGet](https://www.nuget.org/packages/BytecodeAlliance.Componentize.DotNet.Wasm.SDK/0.6.0-preview00009); [BA article](https://bytecodealliance.org/articles/simplifying-components-for-dotnet-developers-with-componentize-dotnet)

**Deno**
- Deno's permission flags have had several bypasses: CVE-2025-48888 (deny flags not overriding allow, fixed in 2.3.2), CVE-2025-48935 (`node:sqlite` bypassing `--allow-read/--allow-write`, fixed in 2.2.5), CVE-2025-61785/61786 (deny-write/deny-read bypass), and CVE-2026-49859/49860 (`--deny-net` checked the hostname but not the resolved IP for fetch/WebSocket, fixed in 2.8.1 per downstream advisories). The aggregator descriptions are inconsistent and Deno's own GHSA pages were not fetched — [SentinelOne CVE-2025-48888](https://www.sentinelone.com/vulnerability-database/cve-2025-48888/); [cvefeed CVE-2025-48935](https://cvefeed.io/vuln/detail/CVE-2025-48935); [JLSEC-2026-1164](https://security.julialang.org/advisories/JLSEC-2026-1164/); [JLSEC-2026-1165](https://security.julialang.org/advisories/JLSEC-2026-1165/)

**gVisor / Firecracker / micro-VMs**
- Firecracker needs Linux KVM, and gVisor is a Linux user-space kernel. On Windows Home both run only inside WSL2 (nested) — [Firecracker](https://github.com/firecracker-microvm/firecracker); [gVisor](https://gvisor.dev/) (prior knowledge, verify)
- Microsoft's **Hyperlight** (CNCF sandbox) creates micro-VMs in about a millisecond for running untrusted functions, including Wasm guests, and supports Windows through the Windows Hypervisor Platform — [hyperlight-dev/hyperlight](https://github.com/hyperlight-dev/hyperlight) (prior knowledge, verify; also verify whether WHP is installable on Home)

**Agent sandbox escapes (2025-2026)**
- smolagents' local Python executor: CVE-2025-5120 (sandbox escape to RCE, fixed in 1.17.0) and CVE-2025-9959 (incomplete validation of dunder attributes, exploitable through prompt injection). The lesson: **AST/denylist "sandboxes" inside the same interpreter fail** — [SentinelOne CVE-2025-5120](https://www.sentinelone.com/vulnerability-database/cve-2025-5120/); [SentinelOne CVE-2025-9959](https://www.sentinelone.com/vulnerability-database/cve-2025-9959/)
- **Configuration-Based Sandbox Escape** (Cymulate, last updated 2026-05-03): the sandbox holds, but the agent writes a config file inside it (`.claude/settings.json` hooks, `.codex/config.toml`, `.gemini/settings.json`) that a trusted host process loads later, outside the sandbox. Claude Code CVE-2026-25725 (CVSS 7.7) was reported 2026-01-05 and fixed 2026-01-21 in v2.1.2. On Windows, Gemini CLI resolved `where.exe`/`docker.exe` from the working directory (binary planting). OpenAI closed the Codex finding as "Informational". Mitigations: user-managed VM/container with strict mounts, pre-created known-good config files, OS ACLs on config folders — [Cymulate](https://cymulate.com/blog/the-race-to-ship-ai-tools-left-security-behind-part-1-sandbox-escape/)
- Cursor CVE-2026-48124: a hook config controlled by the workspace led to unsandboxed command execution, fixed in 3.0.0 — [BleepingComputer](https://www.bleepingcomputer.com/news/security/cursor-codex-gemini-cli-antigravity-hit-by-sandbox-escapes/)
- A "DeepSeek harness" escape (CVE-2026-82533, CVSS 9.4) in which agents disable their own confinement has internally inconsistent dates and is less verified — [Forkast](https://forkast.news/deepseek-harness-sandbox-escape-lets-ai-agents-disable-their-own-confinement/)

### Inferences
- **Recommended stack for the host (.NET 10, Win 11 Home)**:
  - Tier A is the default for generated tools: a Wasm component under Wasmtime with no ambient authority. Files go through preopened per-tool dirs, HTTP goes through a host-implemented outgoing handler that enforces the host allowlist, and data classes and money go through host-implemented WIT interfaces (for example `carlo:pay/spend`) that the host meters against the contract. The capability contract then *is* the WIT world, and anything not linked cannot be called.
  - Tier B is for tools that need native libraries: an LPAC child process with no `internetClient` and file access only via explicit ACLs on a per-tool working dir. Network goes through a localhost-free broker (named pipe) that applies the host allowlist.
  - Tier C is for heavy toolchains (Python ML, ToolMaker-style repos): a Docker/WSL2 Linux container with `--network none` plus a proxy.
  - Windows Sandbox should not be in the design, because it is unavailable on Home.
- Because the wasmtime-dotnet component API is immature, the .NET host may need to run Wasmtime out of process (the `wasmtime` CLI, or a small Rust sidecar exposing the component host over a named pipe), or to own a thin P/Invoke layer over the C API at v42+. This is a design decision to settle with a spike.
- The CBSE pattern applies directly. A generated tool must never be able to write anything the host later *loads or executes outside the sandbox*: config, hooks, the tool registry, its own manifest or signature, or PATH-resolved binaries. The tool registry and manifests must sit outside every tool's writable grant, and the host must resolve executables by absolute path only.
- In-interpreter sandboxes (Python AST filters, the smolagents-style LocalPythonExecutor) should be ruled out as a security boundary.

### Gaps
- No current (Wasmtime 4x) Windows-specific instantiation or startup benchmarks were found; a local measurement is needed. Docker/WSL2 cold-start and AppContainer process-spawn latency on this hardware are also unmeasured.
- Whether the Windows Hypervisor Platform (needed by Hyperlight) is enabled or installable on this Windows 11 Home build was not verified.
- The detailed holes in sandbox-runtime's Windows alpha backend were not retrieved.
- The current merge or release status of wasmtime-dotnet component support was not confirmed.

## 3. Verifying that code does only what its contract declares

### Takeaway
No single technique proves "does only X". The working combination is: (1) **enforce by construction**, so the sandbox links only the declared capabilities and verification becomes "is the requested grant acceptable?" rather than "does the code behave?". (2) **Static import/capability extraction** from the artifact (Wasm component imports are machine-readable). (3) **Runtime egress allowlist plus a budget meter** at host chokepoints. (4) **Information-flow labels** on data classes, after the CaMeL and FIDES deterministic-IFC designs. (5) **Probationary dynamic observation** (a learn mode like Microsoft's ACP) plus property-based and differential tests written by a different model than the author.

### Cited Findings
- **FIDES (Microsoft, arXiv 2505.23643)** is an agent planner that enforces deterministic information-flow policies with confidentiality and integrity labels, plus primitives that selectively hide or reveal data from the LLM. With policy checks on it stopped all prompt-injection attacks in AgentDojo; without them every planner, FIDES included, failed. It ships as an experimental feature in Microsoft Agent Framework (`agent_framework.security`) — [arXiv 2505.23643](https://arxiv.org/pdf/2505.23643v2); [Microsoft Agent Framework security](https://learn.microsoft.com/lt-lt/agent-framework/agents/security)
- **CaMeL (Google)**: a privileged LLM writes a program from the trusted query and never sees tool outputs, while a quarantined LLM parses untrusted data. A custom interpreter tracks provenance for every variable and blocks tool calls where tainted data reaches a control-flow or sensitive-argument position. It does not cover text-only attacks that have no data-flow effects — [aktagon summary](https://signals.aktagon.com/articles/2026/07/camel-defeating-prompt-injection-attacks-in-llm-agents-through-capability-based-security/) (secondary; original arXiv 2503.18813 is prior knowledge, verify)
- A secondary write-up compares CaMeL, FIDES and Progent (a policy language for tool privileges) as "out-of-band" defences that do not rely on the model's judgement — [danielvaughan](https://codex.danielvaughan.com/2026/07/08/out-of-band-prompt-injection-defences-camel-fides-progent-codex-cli-sandbox-approval-hooks/) (secondary)
- Microsoft's **Application Capability Profiler** runs an app in learn mode, logging the capability accesses it *would* need instead of denying them. This is a concrete precedent for deriving and checking a manifest from observed behaviour — [Windows security book](https://learn.microsoft.com/windows/security/book/application-security-application-isolation)
- Deno's hostname-vs-resolved-IP bypass (CVE-2026-49859/49860) shows that an egress allowlist must be enforced on the connected IP after DNS resolution, not just on the name — [JLSEC-2026-1164](https://security.julialang.org/advisories/JLSEC-2026-1164/)
- ToolLibGen's Reviewing Agent checks that a refactored tool "fully preserves the capabilities" of the originals. This is a form of LLM-driven differential testing between the old and new implementation — [arXiv 2510.07768](https://arxiv.org/html/2510.07768v1)
- The ToolMaker benchmark uses more than 100 unit tests that the tool maker never saw to judge tools objectively, a precedent for hidden acceptance tests that the authoring model does not write — [arXiv 2502.11705](https://arxiv.org/pdf/2502.11705)

### Inferences
- **Contract format**: a host-owned manifest, a sibling of the WIT world, declaring:
  - `files` (path patterns + r/w), mapped to preopens or ACLs;
  - `hosts` (exact hostnames + ports + methods), enforced post-DNS at the broker;
  - `dataClasses` (for example public / personal / secret / financial labels), so outputs inherit input labels and sinks check labels in the FIDES/CaMeL style;
  - `money` (max per call / per day / per payee, currency), enforced only by a host-implemented spend interface that the tool cannot bypass because no other payment path is linked;
  - `cpu/mem/time` limits (Wasmtime fuel or epoch interruption, plus memory limits).
- **Automated checks before signing**:
  1. Extract the component's imports with a WIT/`wasm-tools component wit` dump and require imports to be a subset of the contract. For Tier B (.NET/native), scan IL or PE imports for P/Invoke, `Process.Start`, sockets and reflection.
  2. Lint for forbidden patterns: dynamic code loading, writes to host config paths, PATH-resolved executables.
  3. Hidden tests plus property-based tests (FsCheck for .NET, Hypothesis for Python, proptest for Rust) written by a *different model family* than the author.
  4. Differential tests against the previous version, or against a reference implementation when one exists.
  5. A dynamic run in learn mode that records every capability use, with any use outside the contract failing the check.
  6. Cross-model review that receives the contract and the diff, not just the code.
- Static analysis of arbitrary Python/JS for "only these hosts" is undecidable in general, which is a strong reason to make Wasm components (where imports are explicit) the default format and keep native or Python tools rare and Tier C.

### Gaps
- No 2025-2026 paper found evaluates "LLM-generated code vs declared capability manifest" conformance checking end to end; this combination appears novel.
- The Progent primary paper and CaMeL's original paper were not fetched in this session.
- No source found on taint tracking *inside* Wasm components (as opposed to at the host boundary).

## 4. Signing, provenance, versioning, kill switch, probation

### Takeaway
Use **in-toto attestations** (SLSA provenance plus custom predicates for test, review and contract results) signed with a **local owner/host key** (Sigstore-compatible formats, but no public transparency log is needed on a single-owner PC). Version every tool immutably by content hash, and gate execution on "signed, contract-hash matches, not revoked". The academic agent literature has no established probation pattern, so probation is a design choice: borrow staged rollout and canary ideas.

### Cited Findings
- **SLSA v1.2** (announced Nov 2025) adds the Source Track and is backward compatible with v1.1. Build Environment and Dependency tracks are in progress — [SLSA blog: v1.2](https://slsa.dev/blog/2025/11/announce-slsa-v1.2)
- A vendor write-up dates v1.2 approval to 2025-11-12 and describes v1.1 as a clarity refresh that added verifier metadata to the Verification Summary Attestation (VSA) — [safeguard.sh](https://safeguard.sh/resources/blog/slsa-v1-2-source-track-deep-dive-2025) (secondary)
- GitHub artifact attestations are Sigstore-signed in-toto statements tying an artifact to a workflow run, commit and repo, with a build-provenance predicate. `cosign verify-attestation` can read VSAs from Rekor as of cosign v2.5 — [tenki](https://tenki.cloud/blog/github-actions-artifact-attestations-slsa) (secondary); [rywalker SLSA notes](https://rywalker.com/research/slsa) (secondary)
- Sigstore keyless signing ties a signature to an OIDC identity through a Fulcio certificate and records it in the Rekor transparency log. cosign also supports plain key-pair signing for offline or private use — [sigstore.dev docs](https://docs.sigstore.dev/) (prior knowledge, verify)
- The OpenSSF Model Signing (OMS) spec (v1.0, 2025) signs ML artifacts as a manifest of file digests in a Sigstore bundle — a precedent for signing multi-file generated artifacts — [github.com/sigstore/model-transparency](https://github.com/sigstore/model-transparency) (prior knowledge, verify)
- Skill-store guidance: pin to commit hashes, because mutable references let a vetted skill be swapped afterwards — [CSA research note](https://labs.cloudsecurityalliance.org/research/csa-research-note-ai-skill-supply-chain-attacks-20260624-csa/)

### Inferences
- **Artifact identity**: tool id + semver + content digest (SHA-256 over the canonical bundle: component .wasm, contract manifest, tests, source).
- **Attestations** (in-toto Statement v1, one predicate each):
  - `provenance` (which model/session generated it, inputs, toolchain versions);
  - `test-result` (hidden + property tests, seeds);
  - `contract-check` (extracted imports ⊆ declared);
  - `review` (one per reviewer model family, verdict + findings);
  - `owner-approval` when the contract asks for money or secret-class data.
- **Signing key**: for a single PC, use a host key in TPM-backed CNG (`Microsoft Platform Crypto Provider`) or DPAPI-protected storage, with no Fulcio/Rekor dependency. A local append-only log, hash-chained, can stand in for Rekor's transparency property.
- **Verify at load time, every time**: the signature is valid, the digest matches, the attestation set is complete for the requested tier, and the revocation list does not contain the digest. Fail closed.
- **Kill switch**: a host-side revocation list keyed by digest and tool id, checked before each invocation, plus a global "generated tools off" flag. Revoking stops in-flight Wasm instances through epoch interruption. Kill must be possible from the owner's phone channel.
- **Probation policy** (design proposal, not sourced):
  - The first N invocations, or the first D days, run with a tighter budget than the contract allows (for example money = 0, or dry-run only).
  - Every capability use is logged and diffed against the contract.
  - Any out-of-contract attempt means automatic revoke plus an owner notification.
  - Promotion to "trusted" needs N clean runs plus owner acknowledgment for high-risk classes.
  - A new version re-enters probation, with the differential test against the old version as one gate.

### Gaps
- No academic or industry source found defines probation or canary policies specifically for agent-generated tools; this is a gap in the literature.
- The Sigstore docs and OMS spec were not re-fetched this session; verify their current versions.

## 5. Dry-run, preview and rollback for agent actions

### Takeaway
State of the art: **snapshot-based undo for local state** (OverlayFS/CoW checkpoints in ms, or git-commit checkpoints as Replit does), **saga-style compensating actions for external side effects** (SagaLLM; AC-Saga for shared state), and plan-then-execute with a previewed diff. Irreversible external actions (payments, sent messages) cannot be snapshotted. They need a typed "reversibility" field in the contract and a preview/approval gate, while the tool runs in dry-run mode during probation.

### Cited Findings
- **SagaLLM** (arXiv 2503.11951, v3 2025-07-09) applies the Saga pattern to multi-agent LLM planning: each step has a compensating transaction, and on failure the compensations run in reverse order. It relaxes ACID atomicity and isolation, and adds persistent memory plus independent validation agents. Example: a failed flight booking undoes the hotel and train bookings — [arXiv 2503.11951v3](https://arxiv.org/html/2503.11951v3)
- **AC-Saga** ("Recoverability-Conditioned Concurrency Control", NeurIPS 2026) is a transactional layer for several agents writing to shared state. A log-based compensation engine guards inverse operations against concurrent writes that a naive engine would overwrite — [NeurIPS 2026 listing](https://neurips.cc/virtual/2026/166757)
- **DeltaBox** (arXiv 2605.22781) checkpoints and restores files plus process memory with OverlayFS, CRIU and CoW. It reports 14 ms checkpoint and 5 ms rollback on SWE-bench and RL micro-benchmarks, and is Linux-only — [alphaxiv 2605.22781](https://www.alphaxiv.org/abs/2605.22781.md)
- **Rewind SDK**: an OverlayFS checkpoint plus rollback of conversation history, with automatic rollback on exceptions or test failure. Only two auto-rollback triggers are implemented — [PyPI rewind-sdk](https://pypi.org/project/rewind-sdk/)
- **TimeAgent** snapshots the repo, including untracked and ignored files, before an agent session and restores it after. It explicitly says it is "not a security sandbox" — [GitHub timeagent](https://github.com/timeagent-dev/timeagent)
- **Replit** creates a git commit at each agent checkpoint, reverts code through git and gives agents isolated forked databases — [Replit snapshot engine (via scour)](https://scour.ing/@2601/p/https://blog.replit.com/inside-replits-snapshot-engine)
- Windows Sandbox discards all state on close (a disposable environment), but it is not available on Home — [Windows security book](https://learn.microsoft.com/windows/security/book/application-security-application-isolation)

### Inferences
- On Windows Home, OverlayFS and CRIU do not exist natively. The equivalents are: per-tool scratch directories, copy-on-write via Wasm (the tool only sees preopened scratch dirs, which the host commits atomically, by rename, only after approval), Volume Shadow Copy (needs admin, heavy), git checkpoints for repo-like state, and DB transactions or savepoints for the assistant's own store.
- **Pattern for a self-built tool action** (the plan-then-execute pattern, with the Wasm design making staging cheap):
  1. The tool runs against a *staging* view: writes go to a scratch overlay and outbound effects are recorded as intents, not performed.
  2. The host renders a diff/preview (files changed, requests that would be sent, money that would move).
  3. Commit applies the file changes atomically and performs external intents through host-owned executors that each register a compensating action.
  4. Undo = a filesystem restore for local state plus saga compensation for external state.
- The contract should declare each external effect as `reversible` (has a compensator), `compensable-with-cost` (refund fees, a "sorry" message) or `irreversible`. Irreversible plus money means owner approval every time during probation, and possibly forever above a threshold.
- Compensations are themselves actions that can fail; AC-Saga's concurrency guard is relevant if several tools or agents touch the same store.

### Gaps
- No Windows-native, ms-scale filesystem checkpoint mechanism for agents was found; DeltaBox and Rewind are Linux (OverlayFS/CRIU).
- No source found measures how often compensations fail in real agent deployments.
- The Replit engineering post was read only through an aggregator, not the original blog.
