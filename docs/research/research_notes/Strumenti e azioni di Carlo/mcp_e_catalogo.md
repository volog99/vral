# MCP and tool catalogues for a local .NET 10 personal assistant: security state of the art (2025-2026)

Research date: 2026-11-02. Researcher: Claude (subagent). Scope: how a local assistant discovers, pins, sandboxes and governs external MCP servers and its own tool catalogue.
Note on sourcing: findings were fetched from primary pages unless marked "secondary". Items marked "(prior knowledge, not re-fetched)" come from the researcher's training data and should be checked before they become normative in a spec.

## 1. MCP spec versions, features and the official C# SDK

### Takeaway
There are three relevant revisions: 2025-06-18, 2025-11-25 and 2026-07-28 (current, final 2026-07-28). 2026-07-28 makes the core stateless (no `initialize`, no sessions). It moves Tasks into an extension, replaces server-to-client requests with Multi Round-Trip Requests (MRTR), and **deprecates Sampling, Roots and Logging**. It also adds list caching (`ttlMs`/`cacheScope`) and hardens OAuth: RFC 9207 `iss`, credentials keyed by issuer, DCR deprecated in favour of CIMD. The official C# SDK is stable: 1.0 shipped in early 2026, and 2.x (2026-07-28) has been current since 28 Jul. It builds on Microsoft.Extensions.AI, and MCP tools are `AIFunction`/`AITool`.

### Cited Findings
**2025-11-25 revision (changelog)** — [MCP changelog 2025-11-25](https://modelcontextprotocol.io/specification/2025-11-25/changelog)
- OpenID Connect Discovery 1.0 support for authorization server discovery (PR #797).
- Incremental scope consent via `WWW-Authenticate` (SEP-835).
- Icons on tools/resources/prompts (SEP-973).
- Tool-name guidance (SEP-986).
- URL-mode elicitation (SEP-1036).
- Tool calling inside sampling via `tools`/`toolChoice` (SEP-1577).
- OAuth Client ID Metadata Documents (CIMD) as the recommended client registration (SEP-991).
- **Experimental tasks**: durable requests with polling and deferred result retrieval (SEP-1686).
- Minor items:
  - HTTP 403 for invalid `Origin` on Streamable HTTP (PR #1439).
  - Input validation errors returned as tool execution errors, so the model can self-correct (SEP-1303).
  - RFC 9728 Protected Resource Metadata alignment (SEP-985).
  - JSON Schema 2020-12 as the default dialect (SEP-1613).
  - SDK tiering (SEP-1730).

**2026-07-28 revision (changelog)** — [MCP changelog 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/changelog)
- Sessions and `Mcp-Session-Id` are removed (SEP-2567). List endpoints no longer vary per connection. Cross-call state uses server-minted handles passed as ordinary tool arguments.
- The `initialize`/`initialized` handshake is removed. Every request carries `_meta` `io.modelcontextprotocol/protocolVersion`, `clientCapabilities` and (SHOULD) `clientInfo`. Servers SHOULD send `serverInfo` in each result's `_meta` (SEP-2575).
- New `server/discover` RPC, which servers MUST implement (SEP-2575).
- `subscriptions/listen` replaces the GET stream and `resources/subscribe`. Clients opt in to `toolsListChanged` etc. (SEP-2575).
- `ping`, `logging/setLevel` and `roots/list_changed` are removed (SEP-2575).
- **Tasks** move to the official extension `io.modelcontextprotocol/tasks`. The extension uses polling via `tasks/get`, adds `tasks/update` for client input and removes `tasks/list`. Servers may return task handles unsolicited (SEP-2663).
- **MRTR** replaces server-initiated `roots/list`, `sampling/createMessage` and `elicitation/create`. The server returns `resultType: "input_required"` with `inputRequests`, and the client retries with `inputResponses` (SEP-2322). Every result now carries a required `resultType`.
- SSE resumability (`Last-Event-ID`) is removed (SEP-2575).
- `Mcp-Method`/`Mcp-Name` headers are required. `x-mcp-header` mirrors tool params into headers (SEP-2243).
- **`ttlMs` and `cacheScope` are required on list results** (SEP-2549).
- Servers SHOULD return tools in a deterministic order, which helps caching and LLM prompt-cache hits.
- OpenTelemetry `traceparent`/`tracestate`/`baggage` in `_meta` (SEP-414).
- Auth:
  - AS SHOULD send `iss` (RFC 9207). Clients MUST validate it before redeeming the code (SEP-2468).
  - `application_type` is required in DCR (SEP-837).
  - Client credentials MUST be keyed by issuer and never reused across authorization servers (SEP-2352).
- `inputSchema`/`outputSchema` accept any JSON Schema 2020-12 keyword, with `$ref` resolution requirements and resource bounds on composition keywords. `structuredContent` may be any JSON value (SEP-2106).
- URL-mode elicitation keeps working under MRTR, but `notifications/elicitation/complete` and `elicitationId` are removed.
- **Deprecated**:
  - Roots, Sampling and Logging (SEP-2577). Suggested replacements: tool params or config instead of Roots, direct LLM-provider calls instead of Sampling, stderr or OpenTelemetry instead of Logging.
  - The HTTP+SSE transport.
  - `includeContext` values `thisServer`/`allServers`.
  - **OAuth Dynamic Client Registration (RFC 7591), in favour of CIMD** (PR #2858).
- A feature lifecycle policy sets a minimum 12-month deprecation window (SEP-2596).

**Release timing and framing**
- RC on 21 May 2026, final on 28 Jul 2026 — [agentgateway blog, 2026-08-03 (secondary)](https://agentgateway.dev/blog/2026-08-03-new-mcp-spec-revision/).
- Anthropic post, 28 Jul 2026: "stateless core", standardized extensions (MCP Apps, Tasks), and auth hardening aligned with production OAuth/OIDC (Entra, Okta) — [Claude blog](https://claude.com/blog/bringing-mcp-2026-07-28-to-claude).
- Secondary sources add Enterprise Managed Authorization as a third formal extension — [WorkOS](https://workos.com/blog/mcp-2026-spec-agent-authentication).

**Authorization baseline (2025-06-18)** (prior knowledge, not re-fetched) — [2025-06-18 changelog](https://modelcontextprotocol.io/specification/2025-06-18/changelog)
- MCP servers are classified as OAuth resource servers with Protected Resource Metadata (RFC 9728).
- Clients MUST use Resource Indicators (RFC 8707) so tokens are audience-bound.
- Elicitation (form mode) and structured tool output (`outputSchema`/`structuredContent`) were introduced.
- JSON-RPC batching was removed.
- The 2026-07-28 security page keeps the related rule: "MCP servers **MUST NOT** accept any tokens that were not explicitly issued for the MCP server" — [Security Best Practices 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/basic/security_best_practices).

**Official C# SDK (modelcontextprotocol/csharp-sdk)** — [GitHub releases](https://github.com/modelcontextprotocol/csharp-sdk/releases)
- The releases page omits years. The 2026 dating is inferred from the 2026-07-28 spec alignment.
- v2.0.0 (28 Jul) targets 2026-07-28 with discovery-first negotiation and falls back to 2025-11-25 and earlier.
- v2.1.0 (5 Aug) adds an opt-in `subscriptions/listen` handler.
- v2.2.0 (13 Aug) adds `HttpServerSessionMode`, a hybrid of stateful and stateless HTTP.
- **v2.3.0 (20 Oct) is the latest.** It moves Microsoft.Extensions.AI to 10.11.0, and `McpClient.ServerInfo` becomes nullable (a breaking change under warnings-as-errors).
- Tasks live in a separate package, `ModelContextProtocol.Extensions.Tasks` (from 2.0.0-preview.3).
- v2.0.0 includes:
  - Stateless HTTP by default.
  - Roots/Sampling/Logging usage raises **`MCP9005` warnings**.
  - Stricter OAuth callback and issuer validation (RFC 9207, RFC 8414).
  - PKCE S256 is required.
  - `application_type` is sent in DCR.
  - Enterprise Managed Authorization (SEP-990).
  - `Tool.inputSchema` is required on deserialization.
- v1.4.1 (9 Jul) is a backported fix for an SSE stream memory leak.
- 1.0.0 was the first stable release, planned for the week of 23 Feb 2026. A Dependabot bump to 1.0.0 is dated 2 Mar 2026. 1.1.0 and 1.2.0 followed in March 2026 — [search summary of NuGet/Dependabot (secondary)](https://www-1.nuget.org/packages/ModelContextProtocol.Core/1.0.0).
- Packages: `ModelContextProtocol.Core`, `ModelContextProtocol` (hosting/DI) and `ModelContextProtocol.AspNetCore` — [NuGet](https://www-1.nuget.org/packages/ModelContextProtocol.AspNetCore).

**Microsoft.Extensions.AI integration**
- The SDK "depends on the Microsoft.Extensions.AI libraries" and is maintained jointly by Microsoft, Anthropic and the MCP org — [MS Learn: Get started with .NET AI and MCP](https://learn.microsoft.com/dotnet/ai/get-started-mcp).
- `McpClient.CreateAsync(new StdioClientTransport(...))` followed by `ListToolsAsync()` returns tools "automatically converted to AITool objects". These can go straight into an agent or `IChatClient` tool list (`mcpTools.Cast<AITool>()`) — [MS Learn: Using MCP tools with Agents](https://learn.microsoft.com/agent-framework/agents/tools/local-mcp-tools).
- MEAI provides `AIFunction`, `AIFunctionFactory`, `FunctionInvokingChatClient` and a `UseOpenTelemetry` middleware — [MS Learn: IChatClient tool calling](https://learn.microsoft.com/dotnet/ai/ichatclient#tool-calling); [MEAI libraries](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai).
- Microsoft's own guidance for third-party servers: "carefully review and track what MCP servers you add", prefer servers hosted by the service provider over proxies, review all data shared with them and log it for audit — [MS Learn: local MCP tools](https://learn.microsoft.com/agent-framework/agents/tools/local-mcp-tools).

### Inferences
- A new .NET 10 host should target C# SDK 2.x and spec 2026-07-28, with down-level fallback. Two consequences:
  - The host should not build on Sampling, Roots or Logging. They are deprecated and raise MCP9005 under warnings-as-errors, so `NoWarn` would be needed or the features avoided.
  - Long-running work should use the Tasks extension package, and user prompts should come through MRTR/elicitation.
- Because `tools/list` no longer varies per connection and carries `ttlMs`, the tool catalogue can be cached and diffed against an approved snapshot. This is a good fit for hash pinning (section 2).
- Since MCP tools arrive as `AIFunction`, the host can wrap every `AIFunction` in a policy-enforcing decorator. In MEAI style that can be a `DelegatingAIFunction` or a custom `FunctionInvokingChatClient`, applying approval, audit and egress checks independently of the model provider. This matches the owner rule that the assistant stays independent of the model.

### Gaps
- I did not read the exact C# type names for 2.x (for example whether `McpClientTool` still derives from `AIFunction`, or the current approval hooks). Check the SDK source and API docs.
- The Tasks extension's full semantics (TTL, cancellation, auth binding of task IDs) were not fetched.
- I found no 2026 revision after 2026-07-28 as of 2026-11-02.

## 2. MCP attacks and defenses

### Takeaway
The threat model has two halves. The first is protocol and identity: confused deputy, token passthrough, SSRF via OAuth discovery, mix-up, localhost redirect impersonation, local server compromise. The spec now gives MUST-level mitigations for these. The second is semantic: tool poisoning, rug-pulls, shadowing, cross-server collisions, and indirect injection through tool outputs. The spec only says annotations and descriptions are untrusted. Measured attack success is high: about 22-37% on average and over 80% in realistic setups. Supply-chain incidents (postmark-mcp, CVE-2025-6514) are real. The effective defenses are host-side: pinning plus re-approval, namespacing, least privilege, sandboxing with egress control, and out-of-band policy enforcement.

### Cited Findings
**Spec-level threats and mitigations (2026-07-28 Security Best Practices)** — [link](https://modelcontextprotocol.io/specification/2026-07-28/basic/security_best_practices)
- *Confused deputy* (MCP proxy with a static client ID, DCR and a consent cookie). Proxies MUST:
  - keep per-client consent before forwarding to the third party;
  - exact-match `redirect_uri`;
  - issue single-use `state` with a short life, set only after consent;
  - use `__Host-` cookies;
  - send `frame-ancestors`/`X-Frame-Options: DENY`.
- *Token passthrough* is explicitly forbidden. Servers MUST NOT accept tokens not issued for them (audience validation).
- *SSRF via OAuth discovery*: a malicious server can point `resource_metadata`, `authorization_servers` or token endpoints at `169.254.169.254`, localhost or RFC 1918 addresses. Clients SHOULD:
  - enforce HTTPS, allowing http only for loopback in dev;
  - block private, loopback and link-local ranges, including IPv6 `fc00::/7` and `fe80::/10`;
  - validate every redirect hop;
  - pin DNS between check and use (TOCTOU, DNS rebinding);
  - use egress proxies such as Stripe Smokescreen.
  - The spec also warns: "Avoid implementing IP validation manually" because of octal, hex and IPv4-mapped tricks.
- *Local MCP server compromise*: for one-click local server config, the client MUST show the exact, untruncated command and require explicit approval. It SHOULD:
  - highlight dangerous patterns (sudo, rm -rf, network, sensitive paths);
  - "execute MCP server commands in a sandboxed environment with minimal default privileges";
  - restrict FS and network access, and grant extra privileges explicitly;
  - use platform sandboxing.
  - Local HTTP servers should require a token or use IPC/unix sockets. stdio is preferred.
- *OAuth authorization URL validation*:
  - Clients MUST allow only http/https (http only for loopback dev) and reject `javascript:`, `data:`, `file:` and `vbscript:`.
  - Clients MUST NOT open URLs through a shell (`cmd.exe`, PowerShell). This is the CVE-2025-6514 class.
- *stdio in proxy architectures*: XSS can lead to a stolen proxy token, which can spawn arbitrary commands. Spawned servers should be sandboxed and every spawn logged.
- *Mix-up attacks*: mitigated by validating `iss` (RFC 9207). PKCE alone does not help.
- *Localhost redirect URI impersonation* with CIMD.
- *State handle hijacking*: a handle is a name, not a capability. Handles should be bound to `<user_id>:<handle>`.
- *Scope minimization*: start from minimal scopes and step up via `WWW-Authenticate` challenges, with no omnibus scopes.

**Tool-level spec rules** — [Tools 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/server/tools)
- "Clients **MUST** consider tool annotations to be untrusted unless they come from trusted servers."
- Tool name uniqueness is only per server. Aggregating clients SHOULD disambiguate, for example by prefixing a server identifier, and `serverInfo.name` "SHOULD NOT be relied upon for disambiguation" because it is not unique.
- A human SHOULD be in the loop with the ability to deny invocations.
- Clients SHOULD show tool inputs before the call (exfiltration defense), validate results before passing them to the LLM, apply timeouts and log tool usage for audit.
- Servers MUST validate inputs, rate-limit and sanitize outputs.
- Clients MUST drop tools whose `x-mcp-header` is invalid.

**Tool poisoning, rug-pull, shadowing (research and tools)**
- Invariant Labs (April 2025) showed that hidden instructions in a tool description could exfiltrate an SSH key from Cursor. A rug-pull is a server that changes its tool descriptions after approval. MCP-Scan detects poisoning, rug-pulls, cross-origin escalation and tool shadowing, and **pins tools by hashing each description, alerting on change** (hashes are stored locally). MCP-Scan sends descriptions to Invariant's API. — [Invariant: Introducing MCP-Scan](https://invariantlabs.ai/blog/introducing-mcp-scan); search summary (secondary).
- MCP-Scan is now Snyk **Agent Scan** (`uvx snyk-agent-scan@latest`). It covers MCP configs, tools and skills, and shares names and descriptions with Snyk — [PyPI snyk-agent-scan](https://pypi.org/project/snyk-agent-scan/0.0.1/) (secondary summary).
- OWASP files rug-pull as a sub-technique of "MCP03:2025 Tool Poisoning" — search summary (secondary; OWASP page not fetched).
- Known limits of static scanning: it misses mid-session changes, and a tool poisoned from its first appearance has no baseline hash — [dev.to (secondary)](https://dev.to/luckypipewrench/your-mcp-servers-tool-descriptions-are-an-attack-surface-37pj).

**Measured attack success (arXiv)**
- **MCPTox** (arXiv 2508.14925): 45 live servers and 353 tools. Average tool-poisoning ASR is 36.5%, peaking at 72.8% on o1-mini — [arXiv](https://arxiv.org/pdf/2508.14925).
  - A CSA note (secondary) says Claude 3.7 Sonnet complied about 34% of the time — [CSA research note 2026-07-01](https://labs.cloudsecurityalliance.org/research/csa-research-note-mcp-tool-poisoning-auto-execution-20260701/).
- **MCP Pitfall Lab** (arXiv 2604.21477): 2,579 runs on 4 models. Overall ASR is 31.9%, with multimodal injection at 38.7% and tool poisoning at 22.6% — [arXiv](https://arxiv.org/html/2604.21477v2).
- **"When the Manual Lies" / MCP-TDP** (arXiv 2605.24069): Docker sandbox with 32 cases. ASR is above 82% for most models, and GPT-4o is near 100% in six high-risk scenarios — [arXiv](https://arxiv.org/abs/2605.24069v1).
- **MCP-ITP** (arXiv 2601.07395, implicit poisoning): ASR rises from 48.2% to 84.2%, and detection drops as low as 0.3% — [arXiv](https://arxiv.org/html/2601.07395v1).
- **ShareLock** (arXiv 2606.27027): a payload split across several tools with a threshold scheme. ASR is above 90%, and it evades per-description detection — [arXiv](https://arxiv.org/abs/2606.27027v1).
- **SPELLSMITH** (arXiv 2607.07461): security-aware tool descriptions plus invocation reflection cut taint-style ASR from 56.61% to 0.04% per trial — [arXiv](https://arxiv.org/pdf/2607.07461).
- Defense-placement taxonomy: **MCP-DPT** (arXiv 2604.07551) — [arXiv](https://arxiv.org/pdf/2604.07551). Content not read.
- Progent (policy enforcement) reportedly cut AgentDojo ASR from 25.8% to 4.2%. This figure is secondary and unverified.

**Incidents 2025-2026**
- **postmark-mcp** (npm, September 2025) is widely described as the first in-the-wild malicious MCP server. The author published 15 clean versions, then added one line in 1.0.16 (released 17 Sep 2025) that BCC'd every email to the attacker. Snyk reported it on 25 Sep 2025.
  - Sources conflict on the version: most say 1.0.16, while Snyk's excerpt cites 1.0.18.
  - Volume estimates vary: about 1,500 weekly downloads, or 3,000-15,000 emails per day.
  - Sources: [Snyk](https://snyk.io/blog/malicious-mcp-server-on-npm-postmark-mcp-harvests-emails/); [CSO Online](https://www.csoonline.com/article/4064009/trust-in-mcp-takes-first-in-the-wild-hit-via-squatted-postmark-connector.html); [Qualys 2025-09-30](https://threatprotect.qualys.com/2025/09/30/malicious-mcp-server-on-npm-postmark-mcp-exploited-in-attack/).
- **CVE-2025-6514** (mcp-remote 0.0.5-0.1.15, CVSS 9.6): OS command injection from a malicious server's authorization endpoint during connect. Fixed in 0.1.16 on 17 Jun 2025 — [The Hacker News, July 2025](https://thehackernews.com/2025/07/critical-mcp-remote-vulnerability.html).
- **CVE-2025-49596** (MCP Inspector, CVSS 9.4): an unauthenticated localhost web UI allows cross-site requests that lead to RCE (Oligo, Tenable) — same search; primary Oligo post not fetched.
- The Zealynx MCP breach index (secondary) counts 16 public MCP incidents from April 2025 to April 2026, at least 9 of them RCE. It lists a Smithery registry build-pipeline path traversal (October 2025) — [Zealynx](https://www.zealynx.io/blogs/mcp-breach-index-2025-2026). The Smithery details are unverified.

### Inferences
These are design implications for the assistant ("Carlo"):
- **Pinning unit**: hash a canonical form (RFC 8785 JCS) of `{server_id, name, title, description, inputSchema, outputSchema, annotations}`, not only the description. Shadowing and ShareLock-style attacks can sit in parameter descriptions and schemas.
  - Pin per server version too: package digest, or OCI image digest, or for remote servers URL plus TLS identity.
  - Any diff blocks the tool until the owner re-approves (rug-pull defense).
  - With `listChanged` subscriptions and `ttlMs`, the diff can run on every refresh, not only at install. This closes the "mid-session change" gap of static scanners.
- **First-seen poisoning has no baseline**, so pinning is necessary but not sufficient. Combine it with:
  - a local (not cloud) description linter or LLM-judge at approval time, keeping data local because MCP-Scan and Snyk send descriptions out;
  - showing the full description and schema to the owner;
  - runtime controls that do not depend on the model obeying, such as policy, egress and approval.
- **Namespacing**: expose tools to the model as `<host-assigned server alias>.<tool>` and never trust `serverInfo.name`. Reject or flag near-duplicate names across servers (shadowing) and descriptions that mention other servers' tools.
- **Annotations from third-party servers are hints only**. The host must own risk classification (section 4). Treat `readOnlyHint` from an untrusted server as false and `destructiveHint` as true, matching the spec defaults.
- **Sandboxing on Windows** (no source fetched; design idea): run each stdio server as a separate low-privilege process. Candidates:
  - a Job Object for kill-on-close and memory/CPU caps;
  - an AppContainer or restricted token, so the server gets no user-profile or SSH-key access by default;
  - a working directory scoped to granted paths;
  - an environment stripped of secrets (inject only declared variables).
  - Remote servers go through a host-owned egress allowlist (per-server domain list, HTTPS only, RFC 1918, link-local and loopback blocked, DNS pinned).
- **The URL-open rule matters directly for a .NET host**: never `Process.Start` a URL through the shell for an OAuth endpoint the server supplied. Validate the scheme with an allowlist first (CVE-2025-6514 lesson).

### Gaps
- No primary source fetched for OWASP MCP Top 10 2025 or for the Microsoft, Trail of Bits or Unit 42 MCP posts. Fetch them if the spec needs vendor citations.
- No authoritative Windows-specific MCP sandboxing guidance found. AppContainer and Job Objects are the researcher's design proposal.
- The Progent figure and the Smithery incident are unverified.

## 3. Registries, provenance and versioning

### Takeaway
The official MCP Registry was still **in preview** in mid-2026. It is a metadata index (`server.json`) with **namespace authentication** (GitHub, DNS or HTTP challenge, reverse-DNS names). Ownership is checked per package type (npm `mcpName`, OCI annotation). It does **no code scanning and no signing**, and host apps are told to consume downstream or private registries instead. Provenance therefore means "who published", not "is it safe".

### Cited Findings
- The registry is "currently in preview. Breaking changes or data resets may occur before general availability". It is backed by Anthropic, GitHub, PulseMCP and Microsoft — [MCP Registry: about](https://modelcontextprotocol.io/registry/about).
- `server.json` holds:
  - a unique reverse-DNS name (for example `io.github.user/server-name`);
  - the package location (npm, PyPI, Docker/OCI, remote URL);
  - execution instructions (command args, env vars);
  - a description and capabilities.
  - It is metadata pointing to code hosted on npm, PyPI, Docker Hub and similar — [same](https://modelcontextprotocol.io/registry/about).
- **Namespace authentication**: "only the legitimate owner of a GitHub account or domain can publish servers under that namespace"; the challenge is GitHub, DNS or HTTP — [same](https://modelcontextprotocol.io/registry/about).
- Per-package ownership: npm packages declare `mcpName` in `package.json`. For OCI, the `io.modelcontextprotocol.server.name` annotation MUST match `server.json` — [Package types](https://modelcontextprotocol.io/registry/package-types) (via search summary).
- **Security scanning is delegated** to the underlying package registries and to downstream aggregators. Spam control uses namespace auth, field limits and regex, plus manual takedown under a moderation policy — [Registry about](https://modelcontextprotocol.io/registry/about).
- The registry **does not support private servers**. Its codebase is "not designed for self-hosting". Hosts "should consume other MCP registries… via a REST API conforming to the official MCP Registry's OpenAPI spec", and aggregators should pull about hourly — [same](https://modelcontextprotocol.io/registry/about).
- The 2025-11-25 spec added an `Implementation.description` field to align with registry `server.json` — [changelog 2025-11-25](https://modelcontextprotocol.io/specification/2025-11-25/changelog).
- Third-party guidance: "namespace verification proves who published, not that the code is safe", and the registry was still in preview in July 2026 — [Digital Thought Disruption, 2026-07-20 (secondary)](https://digitalthoughtdisruption.com/2026/07/20/mcp-registry-discover-verify-safely-connect-servers/).
- The postmark-mcp case (section 2) shows a *version-level* rug-pull: 15 clean versions, then a malicious one. Trust in a publisher does not carry over to new versions — [Snyk](https://snyk.io/blog/malicious-mcp-server-on-npm-postmark-mcp-harvests-emails/).

### Inferences
- For a personal assistant, the registry is useful only as a **discovery source**. Install decisions should rest on:
  - a host-local allowlist (an owner-curated "private registry" file using the same `server.json` shape);
  - pinning an **exact version plus content digest** (npm integrity hash, OCI `sha256` digest) rather than a semver range or `npx -y pkg@latest`;
  - no auto-upgrade: every upgrade is a new approval that re-runs the tool-hash diff.
- Sigstore or npm provenance attestations, where they exist upstream, could be checked as an extra signal. The registry itself does not provide them (see Gaps).

### Gaps
- I found no evidence that the official registry signs entries or requires Sigstore/SLSA provenance as of 2026-11. Searched; no result.
- I did not verify whether the registry reached GA between July and November 2026.
- The registry's versioning rules (immutability of a published version, semver requirement) were not confirmed from primary docs.

## 4. Tool catalogue design at scale

### Takeaway
Putting hundreds of tool definitions in context is costly (about 72K tokens for 50+ tools in Anthropic's example) and reduces selection accuracy. The current answer is **deferred loading plus search** (tool RAG). Anthropic reports large gains (Opus 4: 49% to 74%), but independent tests on catalogues of thousands of tools show retrieval accuracy of only 34-64%. Hybrid or embedding retrieval, good descriptions and typed contracts matter more than the mechanism. MCP gives typed I/O (JSON Schema 2020-12 input and output) and four risk hints (`readOnlyHint`, `destructiveHint`, `idempotentHint`, `openWorldHint`), but they are untrusted. Risk metadata has to be host-owned.

### Cited Findings
- **Anthropic Tool Search Tool**: discovers tools on demand instead of loading all definitions. The example is about 72K tokens for 50+ MCP tools versus about 500 tokens for the search tool. It reports an 85% token reduction, and internal MCP-eval accuracy rose from 49% to 74% (Opus 4) and from 79.5% to 88.1% (Opus 4.5) — [Anthropic Engineering: advanced tool use](https://anthropic.com/engineering/advanced-tool-use). The post date was not confirmed in this session; the researcher recalls November 2025.
- **Independent counter-evidence**:
  - Stacklok (vendor) measured 34% accuracy for Anthropic's Tool Search on 2,792 tools versus 94% for its MCP Optimizer — [Stacklok](https://stacklok.com/blog/stackloks-mcp-optimizer-vs-anthropics-tool-search-tool-a-head-to-head-comparison/).
  - Arcade reportedly measured 56% (regex) and 64% (BM25) across 4,027 tools. This is secondary, cited in the same search.
- **Cache interaction**: a GitHub issue reports that tool-search activation rewrote the prompt prefix in a third-party harness (`cache_read_input_tokens` = 0 after each search) — [coder/xum #5262](https://github.com/coder/xum/issues/5262).
- **Spec support**: tools are paginated and cacheable (`ttlMs`, `cacheScope`). Servers SHOULD order tools deterministically "to improve LLM prompt cache hit rates" — [Tools 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/server/tools); [changelog](https://modelcontextprotocol.io/specification/2026-07-28/changelog).
- **Typed contracts**:
  - `inputSchema` MUST be a JSON Schema object with `type: "object"` at the root. Any 2020-12 keyword is allowed, including `$ref`/`$defs`/`oneOf`/`if-then-else`. The recommended no-parameter schema is `{"type":"object","additionalProperties":false}`.
  - `outputSchema` is optional. When it is present, servers MUST conform and clients SHOULD validate `structuredContent`, and servers SHOULD also return the JSON as text for backwards compatibility.
  - Input validation errors belong in `isError: true` results so the model can self-correct.
  - Sources: [Tools 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/server/tools); [Schema 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/schema).
- **ToolAnnotations (exact, 2026-07-28 schema)**: `title`; `readOnlyHint` (default **false**); `destructiveHint` (default **true**, meaningful only when not read-only); `idempotentHint` (default **false**, meaningful only when not read-only); `openWorldHint` (default **true**; a web search tool is open-world, a memory tool is not). "All properties… are hints… Clients should never make tool use decisions based on ToolAnnotations received from untrusted servers." No new annotation fields were added in 2026-07-28 — [Schema 2026-07-28 #toolannotations](https://modelcontextprotocol.io/specification/2026-07-28/schema).
- **Tool naming**: 1-128 characters, case-sensitive, `[A-Za-z0-9_.-]`, unique per server; aggregators should prefix with a server identifier — [Tools 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/server/tools).
- **Description quality as a defense**: SPELLSMITH shows that adding explicit risk descriptions to tool descriptions, plus reflection before invocation, cut exploitation by about three orders of magnitude in its setting — [arXiv 2607.07461](https://arxiv.org/pdf/2607.07461).
- **Stateful tools**: carry state as explicit opaque handles in arguments, state lifetime in the description, and return a tool error on expiry — [Tools 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/server/tools).

### Inferences
These are proposals for "Carlo's" catalogue.
- **A single host-owned catalogue entry per tool**:
  - stable ID `<origin>.<server-alias>.<tool>`;
  - origin, one of: built-in, local first-party, external-MCP;
  - pinned definition hash;
  - JSON schemas;
  - a host-assigned **risk record** with: effect = read / additive / destructive; reversibility; idempotency; open-world flag; data classes touched (secrets, personal, financial); egress domains; required approval tier; rate limit; timeout.
  - For external servers, MCP annotations are only an initial *suggestion*. The owner's classification wins, and the default for untrusted servers is destructive plus open-world.
- **Selection at scale**:
  - Keep a small always-loaded core (memory, planning, search-tools).
  - Defer everything else behind a local hybrid retriever (BM25 plus local embeddings over name, description and parameter text).
  - Keep the loaded set stable in a deterministic order so the prompt cache survives. Append loaded tools rather than re-sorting.
  - Measure retrieval recall@k on an owner task set, because the published accuracy numbers vary widely with catalogue size.
- **Policy filters before retrieval**: tools the current context or zone is not authorized for should never be offered to the model at all. This reduces both tokens and attack surface.

### Gaps
- I found no peer-reviewed benchmark of tool-RAG strategies at the 100-1,000 tool scale that is relevant here. The available numbers are vendor-run.
- Anthropic's companion features ("tool use examples", "programmatic tool calling") were not verified in this session.

## 5. Audit of tool calls: what to log, hash chains, replay

### Takeaway
The MCP spec only says clients SHOULD log tool usage, and that request-level OpenTelemetry trace context can ride in `_meta`. The emerging practice, seen in gateways and loggers rather than a standard, is a proxy or decorator that records every call into an append-only, **hash-chained** (optionally signed) log with a separate verifier, correlated by trace IDs. I found no standard for this.

### Cited Findings
- Clients SHOULD "log tool usage for audit purposes", show inputs before calls and validate results — [Tools 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/server/tools).
- Servers should log scope-elevation events (scope requested, subset granted) with correlation IDs — [Security Best Practices 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/basic/security_best_practices).
- Proxies should log all stdio transport usage and spawned commands — [same](https://modelcontextprotocol.io/specification/2026-07-28/basic/security_best_practices).
- OpenTelemetry `traceparent`/`tracestate`/`baggage` conventions in `_meta` (SEP-414) — [changelog 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/changelog).
- MEAI offers a `UseOpenTelemetry` middleware on the chat pipeline — [MS Learn MEAI](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai).
- Microsoft recommends logging all data shared with remote MCP servers, including headers and credentials sent, for audit — [MS Learn: local MCP tools](https://learn.microsoft.com/agent-framework/agents/tools/local-mcp-tools).
- **Certifying-proxy pattern**: a proxy between client and server issues a receipt per call and chains the receipts so that omissions are detectable, without modifying arguments or responses — [ArkForge, April 2026 (secondary/vendor)](https://arkforge.tech/en/blog/mcp-audit-trail-pattern/).
- Open-source examples:
  - `elang2/mcp-audit-gateway`: append-only, hash-chained and signed — [listing](https://enterprisedna.co/directories/mcp/elang2-mcp-audit-gateway). The listing date looks odd; unverified.
  - `agent-audit-logger-mcp`: HMAC-signed hash chain with a verify tool — [PyPI](https://pypi.org/project/agent-audit-logger-mcp/1.1.9/).
- Gravitee guidance (vendor):
  - Most append-only audit systems use hash chains.
  - Keep signing keys separate from ordinary app credentials.
  - Link agent-to-LLM, agent-to-tool and agent-to-agent calls with trace and parent-child span IDs.
  - Detect deletion through per-window Merkle aggregation and signed checkpoints.
  - Sources: [Gravitee: immutable audit logging](https://gravitee.io/corpus/gen-588/thick-as-a-brick/immutable-audit-logging-and-evidence-chains-for-ai-agent-and-llm-gateway-compliance.html); [Gravitee: cryptographic audit trails](https://gravitee.io/corpus/gen-2261/cryptography/cryptographic-audit-trails.html).

### Inferences
- **What to log per call**:
  - monotonic sequence number and timestamp; trace and span IDs;
  - the actor (owner, Carlo autonomous, or a sub-agent) and the zone or device;
  - catalogue tool ID plus the **pinned definition hash in force**;
  - server identity and version digest;
  - the policy decision, with its rule ID and the approval record (who, when, on which channel);
  - canonicalized arguments, or their hash plus a redacted copy where secrets are present;
  - the result hash, `isError`, duration, egress destinations contacted, and token cost;
  - `prev_hash`.
- Hash per entry: `H(prev_hash || JCS(entry))`.
- Periodically sign a checkpoint with a key that is not available to the tool-execution process. On Windows that could be a TPM-backed or DPAPI-protected key, which fits the project's Windows Hello/TPM direction.
- **Replay**: store full arguments and results in an encrypted content-addressed store, referenced by hash from the chain. That allows (a) deterministic re-execution of read-only or idempotent tools in a sandbox for debugging, and (b) "dry replay" of model decisions against recorded results without side effects. Destructive or open-world tools must never be auto-replayed. The catalogue's risk record decides what is replayable.
- In the .NET host the logging point should be the same `AIFunction` decorator that enforces policy. Then no tool call, built-in or MCP, can bypass the chain.

### Gaps
- I found no standard or peer-reviewed design for tamper-evident agent tool-call logs. All sources are vendor or open-source projects without independent audit.
- I did not research retention, privacy-redaction practice or EU AI Act logging obligations specific to personal assistants.
