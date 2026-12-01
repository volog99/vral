# Strato modelli: interfaccia sostituibile per ogni LLM (stato dell'arte 2025-2026)

Date: 2026-11-01 · Status: research notes (input for CERVELLO-SPEC1) · Author: research subagent
Scope: provider-agnostic model layer ("porta del cervello") for a .NET 10 local-first assistant.
Method: ~19 searches/fetches. Primary sources: learn.microsoft.com API pages, github.com/dotnet/extensions releases, modelcontextprotocol.io, platform.claude.com, github.com/modelcontextprotocol/csharp-sdk. Secondary sources are flagged.

## 1. Microsoft.Extensions.AI (MEAI) as of late 2026: version, maturity, providers, limits; comparison with Agent Framework, LiteLLM, OpenRouter, Vercel AI SDK

### Takeaway
MEAI is the de facto .NET contract for the model layer (`IChatClient`, `IEmbeddingGenerator`, middleware via `DelegatingChatClient`/`ChatClientBuilder`). It is stable and ships monthly; latest is 10.11.0 (15 Oct 2026). Microsoft Agent Framework and the official Anthropic, Ollama (OllamaSharp), ONNX and OpenAI clients all sit on top of it. Provider-specific features still leak through escape hatches (`AdditionalProperties`, `RawRepresentationFactory`, `RawRepresentation`). The frontier pieces (routing/failover, tool approval, realtime, tool search) are still flagged `[Experimental("MEAI001")]`.

### Cited Findings
**Core contract and maturity**
- `Microsoft.Extensions.AI.Abstractions` holds the core exchange types (`IChatClient`, `IEmbeddingGenerator<TInput,TEmbedding>`). Provider libraries reference only Abstractions. Apps reference `Microsoft.Extensions.AI`, which adds function invocation, telemetry and caching through DI/middleware patterns, e.g. `UseOpenTelemetry`. — [MS Learn: MEAI libraries](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai)
- `IChatClient` members are expected to be thread-safe for concurrent use. Implementations may mutate the `ChatOptions` passed in, so shared options instances should be avoided. The interface does not protect against prompt injection unless an implementation documents it. — [MS Learn: IChatClient API (Abstractions v10.10.1)](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.ichatclient?view=net-11.0-pp)
- Pipelines are layered `IChatClient`s. Custom middleware derives from `DelegatingChatClient`, and components should expose `Use*` extension methods on `ChatClientBuilder`. The docs show a rate limiter built on `System.Threading.RateLimiting` as an example. — [MS Learn: Use the IChatClient interface](https://learn.microsoft.com/dotnet/ai/ichatclient#functionality-pipelines)
- Tool calling uses `AIFunction`, `AIFunctionFactory` and `FunctionInvokingChatClient` (automatic invocation), and MCP tools can be passed straight into `ChatOptions.Tools`. — [MS Learn: IChatClient tool calling](https://learn.microsoft.com/dotnet/ai/ichatclient#tool-calling)

**Release cadence 2026** (all from [dotnet/extensions releases](https://github.com/dotnet/extensions/releases); the page shows no year, 2026 is inferred from the footer and from Dependabot PRs)
- 10.4.1 (Mar 2026): experimental Realtime client sessions and Text-to-Speech APIs. 10.5.1: CodeInterpreter, WebSearch and ImageGeneration hosted-tool content types made stable; experimental tool search and OpenAI request policy hooks added. 10.6.0 (May 2026): response continuation token and background-response APIs made stable. — [Dependabot PRs quoting release notes (secondary)](https://github.com/tryAGI/Mistral/pull/161)
- 10.7.0 (9 Jun): `HostedFileContent.SizeInBytes/CreatedAt` made stable; `ToolJson.AdditionalProperties` accepts sub-schemas. 10.8.0 (15 Jul): experimental `AIFunctionNameAttribute`, `AIParameterNameAttribute`, `ToolApprovalRequestContent.RequiresConfirmation`. 10.8.1: preserves the OpenAI Responses reasoning item ID for stateless (`store=false`) encrypted reasoning; fixes tool-call/result ordering when resuming approval-gated functions. — [dotnet/extensions releases](https://github.com/dotnet/extensions/releases)
- 10.9.0 (12 Aug): experimental routing and failover (`RoutingChatClient`, `SemanticRoutingChatClient`, `FailoverChatClient`, `OrderedFailoverChatClient`, MEAI001). Microsoft.Extensions.AI.OpenAI was pinned to OpenAI SDK 2.12.x, a known regression. 10.10.0 (14 Sep): experimental OpenAI Assistants APIs removed. 10.10.1 (25 Sep): OpenAI SDK 2.14.0, fixing a `TypeLoadException` on Responses calls with tools and a streaming crash on third-party OpenAI-compatible endpoints. 10.11.0 (15 Oct): `ContinuationToken` kept in `ChatResponseUpdate.Clone`, plus a fix for `FunctionInvocationContext.Terminate` handling. — [dotnet/extensions releases](https://github.com/dotnet/extensions/releases)

**Provider packages (as of late 2026)**
- Anthropic: the `Anthropic` NuGet package is the official SDK from v10 onward. Versions up to 3.x were the community tryAGI SDK, now published as `tryAGI.Anthropic`. It implements `IChatClient` (`client.AsIChatClient("claude-opus-5-5").AsBuilder().UseFunctionInvocation().Build()`), and the `IBetaService` also has an `IChatClient` form. Anthropic's docs show MCP C# SDK tools working directly with it. — [Claude Docs: C# SDK](https://platform.claude.com/docs/en/cli-sdks-libraries/sdks/csharp)
- Anthropic SDK versioning: each SDK major version sends one `anthropic-version` header by default. 13.0.0 is the first to send `2026-10-21`. Some backward-incompatible changes may ship in minor versions. Separate packages cover Bedrock, Vertex, Foundry, AWS and GoogleCloud. — [Claude Docs: C# SDK](https://platform.claude.com/docs/en/cli-sdks-libraries/sdks/csharp). The Japanese and German pages still call the SDK "beta"; the English page does not. — [Claude Docs (de)](https://platform.claude.com/docs/de/cli-sdks-libraries/sdks/csharp)
- Agent Framework (C#) lists these `IChatClient`-backed providers: Azure OpenAI, OpenAI (Chat Completions and Responses), Microsoft Foundry, Anthropic, Ollama, Amazon Bedrock, Google Gemini, ONNX Runtime GenAI and Dapr. Service-managed history: OpenAI/Azure Responses yes; Chat Completions and Anthropic no (in-memory/custom history only). — [MS Learn: Agent Framework model providers](https://learn.microsoft.com/agent-framework/integrations/by-component/model-providers/)
- Ollama: the old `Microsoft.Extensions.AI.Ollama` package stopped at 9.7.0-preview. OllamaSharp 4+ implements `IChatClient`/`IEmbeddingGenerator` natively and is the route the docs recommend. — [MS Learn: OllamaChatClient (v9.7.0-preview)](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.ollamachatclient?view=net-11.0-pp); [MS Learn: Aspire Ollama/OllamaSharp 4](https://learn.microsoft.com/dotnet/aspire/compatibility/9.0/ollama-integration-updates#new-behavior)
- Semantic Kernel connectors (legacy path) exist for OpenAI, Azure OpenAI, Mistral, Google, HuggingFace, Azure AI Inference, Ollama, Amazon and ONNX. Anthropic is reached only through the Amazon Bedrock connector, and the docs say OpenAI-compatible servers such as LM Studio go through the OpenAI connector. — [MS Learn: SK chat completion](https://learn.microsoft.com/semantic-kernel/concepts/ai-services/chat-completion/)

**Escape hatches (where provider features leak)**
- `ChatOptions` gives the common parameters strong types (Temperature, ModelId, etc.). Everything else goes through the weakly typed `AdditionalProperties` dictionary or through `RawRepresentationFactory`, a `Func<IChatClient, object?>` that returns the provider's native options object. — [MS Learn: Provide options](https://learn.microsoft.com/dotnet/ai/ichatclient#provide-options); [MS Learn: RawRepresentationFactory](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.chatoptions.rawrepresentationfactory?view=net-11.0-pp)
- `RawRepresentationFactory` is only usable when the caller "knows which concrete IChatClient is being used". Each call must return a new instance. — [MS Learn: RawRepresentationFactory](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.chatoptions.rawrepresentationfactory?view=net-11.0-pp)
- Normalized reasoning: `TextReasoningContent` is a separate `AIContent` from `TextContent` (thinking vs output). `UsageDetails.ReasoningTokenCount` is counted inside `OutputTokenCount`, and `UsageDetails.CachedInputTokenCount` inside `InputTokenCount`. — [MS Learn: TextReasoningContent](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.textreasoningcontent?view=net-11.0-pp); [ReasoningTokenCount](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.usagedetails.reasoningtokencount?view=net-11.0-pp); [CachedInputTokenCount](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.usagedetails.cachedinputtokencount?view=net-11.0-pp)

**Other abstractions (cross-ecosystem)**
- Microsoft Agent Framework 1.0 GA is reported for 3 Apr 2026 as the successor to Semantic Kernel and AutoGen. SK is reported to be in maintenance (critical fixes and security patches) through at least Apr 2027. — [Atlan (secondary)](https://atlan.com/know/ai-agent/microsoft/agent-framework/); [developersdigest (secondary)](https://www.developersdigest.tech/blog/microsoft-agent-framework-developer-guide-2026). I could not reach the primary Microsoft announcement.
- Vercel AI SDK: provider-specific features go under a namespaced `providerOptions.<provider>`. Examples: Anthropic `cacheControl` on a content part with a TTL, Anthropic `thinking: {type:'enabled', budgetTokens}`. Provider-specific outputs come back in `providerMetadata.<provider>` (e.g. Anthropic cache-write count), while cache reads are normalized as `usage.cachedInputTokens`. — [basehub forum (unofficial)](https://forums.basehub.com/vercel/ai/2); [Helix adapter (third-party)](https://agents.open-source.onhelix.ai/llm/vercel); [Vercel AI Gateway provider options](https://vercel.com/docs/ai-gateway/models-and-providers/provider-options)
- OpenRouter's own AI SDK provider uses `providerOptions.openrouter.cacheControl` and translates it to each upstream's format. — [OpenRouter ai-sdk-provider](https://gh.nn.ci/OpenRouterTeam/ai-sdk-provider)

### Inferences
- MEAI and Vercel AI SDK use the same pattern: strong types for the shared core, a namespaced bag for provider features in, and raw metadata out. This is how the industry handles leaks: it does not hide them. It tags them per provider so they degrade cleanly when the provider changes. For the assistant: a namespaced `ProviderHints["anthropic"]` keyed by provider ID, never a free `AdditionalProperties` scattered through product code.
- Adopting MEAI as the internal contract is low risk: Microsoft, Anthropic and the MCP SDK all converge on it. The 10.9.0 regression and the 10.10.1 fix show the OpenAI adapter can break things, so pin and test adapter versions with a conformance suite.
- Anthropic SDK major versions follow API versions (13.0.0 sends 2026-10-21). An upgrade of the provider SDK is therefore a protocol change, not just a dependency bump. It belongs in its own adapter project with contract tests.

### Gaps
- LiteLLM's exact normalization and leak matrix (how `thinking`/`reasoning_effort`, `cache_control` and citations map) was not fetched; I found no primary LiteLLM doc this session.
- Whether the official Anthropic `IChatClient` maps `cache_control`, extended thinking, citations and `TextReasoningContent` (including signature round-trip) is not documented on the SDK page. It needs a code read of github.com/anthropics/anthropic-sdk-csharp.
- Foundry Local and LM Studio .NET `IChatClient` status was not verified (likely via the OpenAI-compatible endpoint; unconfirmed).
- No primary source for the Agent Framework 1.0 GA date.

## 2. Capability descriptors and capability-based routing; registries

### Takeaway
No formal standard exists. There are three de facto registries: models.dev (open, MIT, TOML, boolean flags), LiteLLM `model_prices_and_context_window.json` (JSON with a schema, price per token, flags omitted when false or unknown) and the OpenRouter `/api/v1/models` endpoint (a `supported_parameters` list per model). MEAI itself has no capability descriptor. Routing is the app's job (`RoutingChatClient.SelectClientAsync`).

### Cited Findings
- models.dev is an open-source metadata DB (MIT, maintained by anomalyco, entries as TOML), served as `models.dev/api.json`. Fields: per-token input/output cost, context limits, knowledge cutoff, release date, modalities, and flags for reasoning, tool calling, structured output, temperature and attachments. Model IDs match the AI SDK identifiers. — [sourcepulse (secondary)](https://www.sourcepulse.org/projects/6371381); [feedbagel (secondary)](https://feedbagel.com/post/modelsdev-open-source-database-of-ai-model-specs-pricing-and-capabilities)
- LiteLLM keeps `model_prices_and_context_window.json` with a published JSON Schema. Costs are in USD per unit, boolean capability flags are omitted when false or unknown, contributions come through PRs, and an `aliases` field covers dated model versions. — [LiteLLM schema](https://raw.githubusercontent.com/BerriAI/litellm/main/model_prices_and_context_window.schema.json); [LiteLLM: add model pricing](https://docs.litellm.ai/docs/provider_registration/add_model_pricing)
- OpenRouter `/api/v1/models` returns `supported_parameters` per model (e.g. `tools`, `tool_choice`, `structured_outputs`, reasoning). Clients infer capabilities from it, and the site filters by it (`?supported_parameters=tools`). — [OpenRouter API reference](https://openrouter.ai/docs/api-reference/overview); [everruns-openrouter Rust types](https://docs.rs/crate/everruns-openrouter/latest/source/src/types.rs)
- MEAI `RoutingChatClient`: the derived class implements `SelectClientAsync(RoutingContext)`. Route-owned options belong on the routed client (typically a `ConfigureOptionsChatClient`). The routing identity is the exact client instance. — [MS Learn: RoutingChatClient](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.routingchatclient?view=net-11.0-pp)
- `SemanticRoutingChatClient` picks a client by semantic similarity of the request to example utterances (sample, experimental). — [MS Learn: chat routing](https://learn.microsoft.com/dotnet/ai/ichatclient#chat-routing-experimental)

### Inferences
- Avant-garde design: a product-owned `ModelCard` (context window, max output, tools and parallel tools, vision/audio in and out, JSON-schema strictness level, reasoning controls, caching mode and TTL, price in/out/cache, measured p50/p95 latency, locality: local/cloud, privacy class). Seed it from models.dev or LiteLLM, then overwrite it with **measured** values from the product's own probes and evals. The registries only declare what a model supports; the product needs measured behavior. Routing then becomes constraint satisfaction ("needs: tools + vision + ≥64k + privacy=local") rather than hard-coded model IDs.
- The three registries disagree on absence semantics: models.dev uses explicit false, while LiteLLM omits a flag both when false and when unknown. The importer must treat a missing flag as "unknown" and not as "false".

### Gaps
- I did not verify a JSON schema for models.dev or for OpenRouter `supported_parameters`. Accuracy and coverage across the three were not compared by any source found.
- No emerging standard (IETF/LF/AAIF) for model capability cards was found.

## 3. Tool-calling portability: JSON Schema dialects; MCP as the product-owned tool layer (spec, .NET SDK, security)

### Takeaway
MCP is now the stable, product-owned tool layer. The current spec is **2026-07-28**, which makes the protocol stateless: no `initialize`, no sessions, `server/discover`, the Multi Round-Trip Requests (MRTR) pattern. It also uses JSON Schema 2020-12 for tool schemas. The .NET `ModelContextProtocol` SDK is at 2.3.0 (20 Oct 2026) and supports both 2026-07-28 and 2025-11-25. Provider schema dialects still diverge, mostly in OpenAI strict mode, so the product needs a schema-lowering step per provider. Tool poisoning and rug pulls remain unsolved at the protocol level and must be handled in the product: pinning, diffing, approval.

### Cited Findings
**MCP spec timeline**
- 2025-11-25: OIDC discovery for auth; incremental scope consent (SEP-835); Client ID Metadata Documents (SEP-991); elicitation URL mode; tool calling in sampling (SEP-1577); experimental Tasks (SEP-1686); icons; **JSON Schema 2020-12 as default dialect (SEP-1613)**; input validation errors returned as Tool Execution Errors, not Protocol Errors (SEP-1303). — [MCP changelog 2025-11-25](https://modelcontextprotocol.io/specification/2025-11-25/changelog)
- 2026-07-28 (latest), major changes:
  - Protocol-level sessions and the `Mcp-Session-Id` header removed (SEP-2567); the `initialize` handshake removed, and every request carries protocol version and capabilities in `_meta` (SEP-2575).
  - New mandatory `server/discover`; `subscriptions/listen` replaces GET and resource subscribe; `ping` and `logging/setLevel` removed.
  - Tasks moved to the extension `io.modelcontextprotocol/tasks` (SEP-2663); MRTR replaces server-initiated sampling/elicitation/roots with `InputRequiredResult` (SEP-2322).
  - SSE resumability removed. — [MCP changelog latest](https://modelcontextprotocol.io/specification/latest/changelog)
- 2026-07-28, minor changes and deprecations:
  - Servers SHOULD return `tools/list` in deterministic order "to improve LLM prompt cache hit rates"; list results carry `ttlMs`/`cacheScope` (SEP-2549).
  - `inputSchema`/`outputSchema` may use any JSON Schema 2020-12 keyword, with `$ref` resolution rules and composition bounds (SEP-2106).
  - OTel trace context goes in `_meta` (SEP-414).
  - Deprecated: Roots, Sampling, Logging (SEP-2577), HTTP+SSE transport, and DCR in favor of Client ID Metadata Documents. A minimum deprecation window of 12 months now applies. — [MCP changelog latest](https://modelcontextprotocol.io/specification/latest/changelog)

**.NET SDK**
- ModelContextProtocol C# SDK: v2.0.0 (28 Jul) aligns with 2026-07-28, with discovery-first negotiation, stateless HTTP by default, Roots/Sampling/Logging deprecated (MCP9005 warnings), Tasks moved to `ModelContextProtocol.Extensions.Tasks`, and OAuth requiring PKCE S256 plus issuer validation. It falls back to the 2025-11-25 `initialize` handshake. 2.2.0 adds `HttpServerSessionMode` (hybrid). 2.3.0 (20 Oct) makes `McpClient.ServerInfo` nullable, which can break warnings-as-errors builds, and adds `TimeProvider`. A 1.x line (1.4.1) still exists. — [csharp-sdk releases](https://github.com/modelcontextprotocol/csharp-sdk/releases)
- The MCP server project template moved from dotnet/extensions to dotnet/aspnetcore and ships in the .NET 10/11 SDKs. — [dotnet/extensions releases (10.9.0)](https://github.com/dotnet/extensions/releases)

**Schema dialects**
- OpenAI strict structured outputs reject several validation keywords that Pydantic emits (`pattern`, `minLength`, `format`, `maxProperties`, `uniqueItems`); openai-python PR #2733 strips them. Strict mode requires every property in `required` and `additionalProperties:false`. — [openai-python PR #2733](https://github.com/openai/openai-python/pull/2733/files); [Merge gateway docs](https://docs.merge.dev/merge-gateway/capabilities/structured-outputs)
- A third-party adapter refuses (rather than strips) `not`, `if/then/else` and `allOf` for OpenAI, because removing them is unsafe. — [ractogateway OpenAI schema adapter](https://ractogateway.readthedocs.io/en/latest/_modules/ractogateway/adapters/_openai_schema.html)
- MEAI `ForJsonSchema<T>`: many services require a top-level `type: object`, so primitives and arrays must be wrapped. — [MS Learn: ForJsonSchema](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.chatresponseformat.forjsonschema?view=net-11.0-pp)

**Security model**
- Tool poisoning and rug pulls: the ETDI paper (arXiv 2506.01333, 2025) proposes OAuth-enhanced, signed tool definitions with policy-based access control. — [arXiv 2506.01333](https://arxiv.org/abs/2506.01333)
- MCPTox (Aug 2025): 20 agents, 45 servers, 353 tools; the highest attack success was 72.8% (o1-mini). — [glama.ai summary (secondary)](https://glama.ai/blog/2025-11-01-mcp-security-navigating-the-exploit-playbook-for-agent)
- Invariant Labs: sandboxing the MCP server "is not a relevant mitigation" because the attack relies on the agent's instruction following. MCP-Scan pins tool definitions and flags changes. — [glama.ai (secondary)](https://glama.ai/blog/2025-11-01-mcp-security-navigating-the-exploit-playbook-for-agent); [mcpbundles guide (secondary)](https://www.mcpbundles.com/guides/tool-poisoning-rug-pulls)
- Rug pulls defeat point-in-time approval, so tool definitions must be re-verified continuously. — [CSA whitepaper 2026-05 (secondary)](https://labs.cloudsecurityalliance.org/research-rb/csa-whitepaper-mcp-security-tool-poisoning-20260506-csa-styl/)

### Inferences
- MCP 2026-07-28 stateless + `ttlMs` + deterministic tool order fits a product-owned tool registry well. The assistant can hash each tool definition (name + description + schema). It would cache that hash, surface any diff as a rug-pull alert needing owner re-approval, and keep a stable tool order for prompt caching across providers.
- Product tools should be authored once in JSON Schema 2020-12 (MCP canonical), then **lowered** per provider by a pure, tested function per target. For OpenAI strict, that means closing objects, requiring all properties, stripping unsupported keywords and refusing unsafe composition. Products outside the frontier still hand-tune schemas per provider.
- Sampling is deprecated in MCP ("integrate directly with LLM provider APIs instead"). The model layer stays the product's job, and MCP is strictly the tool and resource layer. That matches the "brain door" split.

### Gaps
- The official Gemini `responseSchema`/function-declaration subset and the Anthropic tool `input_schema` restrictions were not retrieved this session.
- MCPTox primary paper not fetched; figures are second-hand.

## 4. Structured output, streaming, finish-reason/error normalization, token accounting

### Takeaway
MEAI normalizes:
- structured output: `ChatResponseFormat.Text/Json/ForJsonSchema`, but "it is up to the client implementation if or how to honor" it
- streaming: `ChatResponseUpdate`, with continuation tokens now stable
- finish reasons: `ChatFinishReason`, an extensible struct
- usage: `UsageDetails` with input/output/cached/reasoning counts

Token counting across tokenizers is not normalized anywhere. Each provider's own counts are the only truth.

### Cited Findings
- `ChatOptions.ResponseFormat` can be Text, Json or `ChatResponseFormatJson` with a schema. "It is up to the client implementation if or how to honor the request"; an unrecognized format "can be ignored". — [MS Learn: ResponseFormat](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.chatoptions.responseformat?view=net-11.0-pp)
- JSON mode without an explicit instruction can generate "an unending stream of whitespace until the generation reaches the token limit". Content may be truncated when finish_reason is `length`. — [MS Learn: Azure.AI.Inference ResponseFormat](https://learn.microsoft.com/dotnet/api/azure.ai.inference.chatcompletionsoptions.responseformat?view=azure-dotnet-preview)
- `ChatFinishReason` is a readonly struct with a JSON converter, i.e. an extensible string-like value rather than a closed enum. — [MS Learn: ChatFinishReason](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.chatfinishreason?view=net-11.0-pp)
- Usage semantics: cached input tokens are counted inside InputTokenCount, and reasoning tokens inside OutputTokenCount. — [CachedInputTokenCount](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.usagedetails.cachedinputtokencount?view=net-11.0-pp); [ReasoningTokenCount](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.usagedetails.reasoningtokencount?view=net-11.0-pp)
- Continuation tokens and background responses became stable in 10.6.0, and `ContinuationToken` survives `ChatResponseUpdate.Clone` (10.11.0). — [Dependabot PR quoting notes](https://github.com/tryAGI/Mistral/pull/161); [dotnet/extensions releases](https://github.com/dotnet/extensions/releases)
- Error normalization is per SDK. The Anthropic C# SDK maps 400/401/403/404/422/429/5xx to typed exceptions, plus `AnthropicSseException` (mid-stream), `AnthropicIOException` and `AnthropicInvalidDataException`. It auto-retries 2× on connection errors, 408/409/429 and 5xx; the default timeout is 10 min. — [Claude Docs: C# SDK](https://platform.claude.com/docs/en/cli-sdks-libraries/sdks/csharp)
- Vercel AI SDK normalizes cache reads into `usage.cachedInputTokens`, but leaves cache writes in `providerMetadata.anthropic`. Normalization of cache writes is incomplete even in leading SDKs. — [basehub forum (unofficial)](https://forums.basehub.com/vercel/ai/2)

### Inferences
- MEAI has no common exception taxonomy across providers, so the product must define its own small error algebra:
  - `Transient`, retry
  - `RateLimited(retryAfter)`
  - `QuotaExhausted`, fail over and do not retry
  - `ContextOverflow`, compact and retry
  - `ContentFiltered`
  - `AuthFailed`, alert the owner
  - `BadRequest`, a bug
  - `MidStreamBroken`, no silent failover once output is committed
- One adapter per provider maps SDK exceptions and finish reasons into it.
- Token accounting: store the provider-reported `UsageDetails` per turn alongside the model ID. For budgeting before a call, use a calibrated estimate per model card (chars-per-token measured on the product's own traffic) and do not pretend to have a universal tokenizer.

### Gaps
- No source found for a cross-provider token-count normalization method or a library that does it; this remains open.
- Mid-stream structured-output validation (partial JSON streaming) normalization in MEAI was not researched.

## 5. Failover, fallback, degraded mode (cloud → local), circuit breakers, fallback quality gating

### Takeaway
Since Aug 2026, MEAI ships an experimental `FailoverChatClient`/`OrderedFailoverChatClient`. Its semantics are precise and important: it fails over only **before any streaming output is exposed**, never after a commit or on cancellation. Circuit breaking, quota awareness and quality gating are not built in. They belong in a custom `FailoverChatClient` subclass via `OnRoutingUpdateAsync`, or in Polly-style middleware.

### Cited Findings
- `FailoverChatClient` (MEAI001): "An uncanceled failure causes another selection only when it happened before any streaming output was exposed and the attempt limit permits it". The base owns invocation, streaming commitment, attempt limits and attempt reporting; derived classes own client selection, policy state and client lifetime. — [MS Learn: FailoverChatClient](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.failoverchatclient?view=net-11.0-pp)
- `OrderedFailoverChatClient` tries clients in constructor order. Cancellation and post-output failures propagate without failover, and the last failure is rethrown when all fail. — [MS Learn: OrderedFailoverChatClient](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.orderedfailoverchatclient?view=net-11.0-pp)
- `OnRoutingUpdateAsync(context, attempt, isTerminal)` is called once per attempt. State changes it makes are visible to the next `SelectClientAsync`, which is the hook for a circuit breaker or health scoring. `FailoverChatClientAttempt` exposes `Client`, `ResponseCompleted`, `Exception` and `OutputCommitted`. — [MS Learn: OnRoutingUpdateAsync](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.failoverchatclient.onroutingupdateasync?view=net-11.0-pp); [FailoverChatClientAttempt](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.failoverchatclientattempt?view=net-11.0-pp)
- 10.9.0 notes: request options now flow to the selected client. — [dotnet/extensions releases](https://github.com/dotnet/extensions/releases)
- An undisposed streaming enumerator blocks inner disposal and the terminal routing update, so callers must dispose. — [MS Learn: FailoverChatClient](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.failoverchatclient?view=net-11.0-pp)

### Inferences
- Avant-garde design for the assistant, on top of MEAI:
  1. A `BrainRouter : FailoverChatClient` whose `SelectClientAsync` filters model cards by the request's required capabilities and privacy class, then ranks them by health (circuit state fed from `OnRoutingUpdateAsync`), quota state (`QuotaExhausted` opens the circuit until the reset time) and cost.
  2. A **declared degraded mode**: when only a local model is available, the router tags the response `Degraded(model, reason)`, the UI and Telegram show it, and high-stakes intents (money, security, irreversible actions) are refused or queued instead of answered by the weaker model.
  3. **Quality gating of the fallback**: a capability eval suite per model card (tool-call accuracy on the product's own tools, JSON-schema adherence, language: Italian). It runs offline on each new local model; a model below threshold is never routed for that capability.
- Post-commit stream failure cannot transparently fail over. The product should store the partial output and re-ask the next model with "continue from here" only for idempotent, non-tool turns. That is a product policy, not a library feature.

### Gaps
- No primary source found on production cloud→local fallback quality gating (papers or engineering blogs); the design above is inference.
- LiteLLM Router fallback, cooldown and budget semantics and OpenRouter `models: []` fallback were not fetched this session.

## 6. Conversation and state format portability (Responses vs Chat Completions vs Anthropic Messages; product-owned history)

### Takeaway
Product-owned history in MEAI `ChatMessage`/`AIContent` form, serializable with System.Text.Json, is the portable choice. Anthropic Messages and OpenAI Chat Completions have no service-side history anyway. Open Responses (Jan 2026) is the first vendor-neutral wire spec, derived from OpenAI Responses; Ollama, LM Studio, vLLM, OpenRouter, HF and Vercel support it, but Anthropic and Google do not yet (secondary report). Opaque, provider-bound state is the remaining portability hazard:
- encrypted reasoning items
- Anthropic thinking signatures
- `previous_response_id`/conversation IDs

### Cited Findings
- Agent Framework history table: OpenAI/Azure Responses support service-managed and custom history; Chat Completions and Anthropic support custom/in-memory only; Foundry Prompt/Hosted Agent supports service-managed only. — [MS Learn: Agent Framework model providers](https://learn.microsoft.com/agent-framework/integrations/by-component/model-providers/)
- MEAI 10.8.1 preserves the OpenAI Responses reasoning item ID for stateless `store=false` encrypted reasoning. The opaque provider state must therefore round-trip through product-held history for multi-turn reasoning to keep working. — [dotnet/extensions releases](https://github.com/dotnet/extensions/releases)
- Open Responses: an open spec for "interoperable LLM interfaces" derived from the OpenAI Responses API. It covers items as the unit of context, semantic streaming events and an agentic tool loop, allows provider extensions, and ships a compliance suite (openresponses.org, CLI). Launch partners: OpenRouter, Hugging Face, LM Studio, vLLM, Ollama, Vercel. — [Simon Willison, 15 Jan 2026](https://simonwillison.net/2026/Jan/15/open-responses/); [github.com/openresponses/openresponses](https://github.com/openresponses/openresponses)
- Reported (single secondary source): OpenAI handed Open Responses to the Linux Foundation's Agentic AI Foundation (which also hosts MCP); Anthropic and Google have not adopted it; critics say it inherits OpenAI limitations (e.g. no `logit_bias`). — [i-scoop (secondary, unverified)](https://www.i-scoop.eu/open-responses/)
- MEAI `ChatOptions` carries a `ConversationId` concept (Agent Framework Python `conversation_id`, `store`, `instructions`), which maps to service-managed history where supported. — [MS Learn: Agent Framework ChatOptions (Python)](https://learn.microsoft.com/python/api/agent-framework-core/agent_framework.chatoptions?view=agent-framework-python-latest)

### Inferences
- Store canonical history in the product, never rely on `previous_response_id`/server threads as the source of truth, and treat server state as an optional cache. Each stored turn should carry:
  - normalized content parts (text, reasoning summary, tool call/result, image/file refs)
  - `ModelId`, `Provider`, `UsageDetails`
  - an **opaque provider-state blob** (encrypted reasoning, thinking signature) tagged with the provider that can consume it
- On a model switch, opaque blobs for other providers are dropped. Reasoning carries over only as a plain-text summary, so a new model can resume without losing context; this is the "the assistant does not change" property.
- Open Responses is the most promising neutral wire format for the **local** side (Ollama, LM Studio, vLLM all on board), but it is not yet a universal format: Anthropic and Google stay behind native adapters. Phase 1: MEAI types internally, native adapters out. Phase 2 (frontier): one Open Responses adapter covering all local runtimes, validated with its compliance suite.

### Gaps
- Primary confirmation of the Open Responses governance move to AAIF and of any Anthropic/Google position not found.
- How MEAI's official Anthropic `IChatClient` round-trips thinking signatures and redacted thinking across turns was not verified.
- ONNX Runtime GenAI / Foundry Local conversation-state behavior (KV-cache reuse across turns) not researched.
