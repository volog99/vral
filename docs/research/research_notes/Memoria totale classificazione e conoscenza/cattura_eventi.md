# Total capture: uniform event envelope, provenance and capture adapters (single-owner Windows 11 workstation, 2025-2026)

Scope: the envelope, provenance, capture adapters, external exports, identifiers and time, and gap detection. Out of scope: the immutable raw archive (byte-exact JSONL, daily BagIt, hash chain, Merkle root), which is already decided, and multi-provider AI transcript formats, which another researcher covers.

Source marking: **[F]** means I fetched and read the page in this session (2026-10-31). **[K]** means a canonical primary URL that I cite from prior knowledge and did NOT re-fetch in this session. Re-check every [K] item before it goes into a spec.

---

## 1. Which event envelope standard fits who/when/what/why/outcome plus causality?

### Takeaway
No single standard covers everything. The best 2026 fit has three layers:
- **CloudEvents 1.0 attributes as the outer envelope.** They give identity, dedup and routing (`source`+`id`, `type`, `time`, `subject`).
- **OpenTelemetry trace context plus the GenAI/agent semantic conventions inside it**, for agent, tool and model causality (parent span, `gen_ai.agent.*`, `gen_ai.tool.call.id`, `gen_ai.conversation.id`).
- **A small W3C PROV-style "on behalf of" relation**, for delegation (owner, then coordinator agent, then subagent, then tool).

OCSF or ECS are useful only as *vocabularies* for the OS and security events (process, file, auth). Do not use them as the envelope. Activity Streams 2.0 is a weak fit.

### Cited Findings
**CloudEvents**
- The required attributes are `id`, `source`, `specversion` and `type`. The optional ones are `datacontenttype`, `dataschema`, `subject` and `time`. — [CloudEvents spec (main, 1.0.3-wip)](https://github.com/cloudevents/spec/blob/main/cloudevents/spec.md) [F]
- "Producers MUST ensure that `source` + `id` is unique for each distinct event." A re-sent duplicate "MAY have the same `id`", and consumers may treat the same `source`+`id` as a duplicate. This is a ready-made dedup key. — [CloudEvents spec](https://github.com/cloudevents/spec/blob/main/cloudevents/spec.md) [F]
- `time` must be RFC 3339. Extension attribute names are lowercase ASCII letters and digits only, and `data` is reserved. The working draft is titled 1.0.3-wip, and producers still set `specversion` to `1.0`. — [CloudEvents spec](https://github.com/cloudevents/spec/blob/main/cloudevents/spec.md) [F]
- CloudEvents keeps documented extensions in a separate folder: distributed tracing (`traceparent`/`tracestate`), `sequence`, `dataref`, partitioning and others. — [CloudEvents extensions folder](https://github.com/cloudevents/spec/tree/main/cloudevents/extensions) [K]. The core spec page I fetched did not list them.

**OpenTelemetry GenAI semantic conventions**
- In v1.42.0 (12 June 2026) the GenAI semantic conventions, MCP included, moved to a separate repository, `open-telemetry/semantic-conventions-genai`. The old opentelemetry.io pages are now redirect stubs. — [OTel GenAI agent-spans page (stub)](https://opentelemetry.io/docs/specs/semconv/gen-ai/gen-ai-agent-spans/) [F]; [semantic-conventions-genai repo](https://github.com/open-telemetry/semantic-conventions-genai) [F]; [Dash0 explainer, updated 14 Sep 2026](https://www.dash0.com/knowledge/opentelemetry-genai-semantic-conventions-explained) [F, secondary]
- The new repo covers "spans, metrics, and events for GenAI clients, MCP (Model Context Protocol), and provider-specific conventions (OpenAI, etc.)". Its schema URL is still "TODO" and it has no tagged release. — [semantic-conventions-genai repo](https://github.com/open-telemetry/semantic-conventions-genai) [F]; [Dash0](https://www.dash0.com/knowledge/opentelemetry-genai-semantic-conventions-explained) [F]
- Stability: all `gen_ai.*` names are at **Development**, and they can be renamed without a deprecation window. Only `error.type`, `server.address` and `server.port`, which come from core, are Stable. — [Dash0](https://www.dash0.com/knowledge/opentelemetry-genai-semantic-conventions-explained) [F, secondary]
- Operations (`gen_ai.operation.name`):
  - inference: `chat`, `generate_content`, `text_completion`, `embeddings`;
  - agents and workflows: `create_agent`, `invoke_agent`, `invoke_workflow`, `plan`;
  - tools and retrieval: `execute_tool`, `retrieval`;
  - memory: `create_memory`, `search_memory`, `upsert_memory`.

  Span names follow the pattern `{operation} {agent.name|tool.name|model}`. — [Dash0](https://www.dash0.com/knowledge/opentelemetry-genai-semantic-conventions-explained) [F]
- Attributes:
  - required: `gen_ai.operation.name` and `gen_ai.provider.name`;
  - conditionally required: `gen_ai.request.model`, `error.type`, `gen_ai.conversation.id` and `gen_ai.output.type`;
  - agent: `gen_ai.agent.name`, `gen_ai.agent.id`, `gen_ai.agent.version`;
  - tool: `gen_ai.tool.name`, `gen_ai.tool.call.id`, `gen_ai.tool.type`;
  - usage: `gen_ai.usage.input_tokens`, `gen_ai.usage.output_tokens`, `gen_ai.usage.cache_read.input_tokens`, `gen_ai.usage.reasoning.output_tokens`. — [Dash0](https://www.dash0.com/knowledge/opentelemetry-genai-semantic-conventions-explained) [F]
- Prompt and completion content is NOT stored as span attributes by default. It goes into the event `gen_ai.client.inference.operation.details`, with `gen_ai.input.messages` and `gen_ai.output.messages`, and is opt-in via a library-specific `OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT`. Pin the experimental names with `OTEL_SEMCONV_STABILITY_OPT_IN=gen_ai_latest_experimental`. — [Dash0](https://www.dash0.com/knowledge/opentelemetry-genai-semantic-conventions-explained) [F]; [OTel search snippet](https://opentelemetry.io/docs/specs/semconv/gen-ai/gen-ai-agent-spans) [F]
- Metrics include `gen_ai.client.token.usage`, `gen_ai.client.operation.duration`, `gen_ai.invoke_agent.duration`, `gen_ai.invoke_agent.tool_calls` and `gen_ai.execute_tool.duration`. The spec also defines a `gen_ai.evaluation.result` event. — [Dash0](https://www.dash0.com/knowledge/opentelemetry-genai-semantic-conventions-explained) [F]
- Caveat: `invoke_agent` spans repeat the token counts of their child `chat` spans, so summing over all spans double-counts. — [SigNoz, Microsoft Agent Framework](https://signoz.io/docs/microsoft-agent-framework-observability/) [search snippet, secondary]
- OTel Logs data model, with `Timestamp`, `ObservedTimestamp`, `TraceId`, `SpanId`, `SeverityNumber`, `Body`, `Attributes` and `Resource`, is the canonical log record. It separates event time from observed time, which helps with clock skew. — [OTel Logs Data Model](https://opentelemetry.io/docs/specs/otel/logs/data-model/) [K]

**OCSF and ECS**
- OCSF schema v1.9.0 is current, and v1.10.0-dev is in development.
  - Categories: System Activity [1], Findings [2], IAM [3], Network [4], Discovery [5], Application Activity [6], Remediation [7], Unmanned Systems [8].
  - Relevant classes: File System Activity [1001], Process Activity [1007], API Activity [6003], Application Lifecycle [6002], Application Error [6008].
  - OCSF has an "AI Operation" profile. — [OCSF schema browser](https://schema.ocsf.io/) [F]
- OCSF base events carry `actor`, `metadata` (`uid`, `correlation_uid`, `original_time`, `logged_time`, `product`, `version`, `sequence`) and `status`/`status_id`. — [OCSF dictionary](https://schema.ocsf.io/1.9.0/dictionary) [K]. The page I fetched did not show these fields. Verify.
- ECS (Elastic Common Schema) defines `event.*`, `process.*`, `file.*`, `user.*` and `host.*` fields. It was donated to OpenTelemetry in 2023 to merge with OTel semantic conventions. — [ECS reference](https://www.elastic.co/guide/en/ecs/current/index.html) [K]; [OTel announcement](https://opentelemetry.io/blog/2023/ecs-otel-semconv-convergence/) [K]

**W3C PROV and Activity Streams**
- W3C PROV-DM/PROV-O (Recommendation, 2013, stable and unchanged) models Entity, Activity and Agent, with `wasGeneratedBy`, `used`, `wasAssociatedWith`, `wasAttributedTo`, `wasInformedBy`, `wasDerivedFrom` and `actedOnBehalfOf`. Delegation is the `actedOnBehalfOf` relation, optionally qualified by an activity. — [PROV-DM](https://www.w3.org/TR/prov-dm/) [K]; [PROV-O](https://www.w3.org/TR/prov-o/) [K]
- Activity Streams 2.0 (W3C Rec, 2017) defines actor/verb(type)/object/target/result/published. It is aimed at social feeds and has no causality or trace model. — [AS2 Core](https://www.w3.org/TR/activitystreams-core/) [K]

### Inferences
- Coverage of who/when/what/why/outcome:
  - CloudEvents covers *what* (`type`), *when* (`time`) and *where from* (`source`) only.
  - OTel covers *causality* (trace/span/parent), *outcome* (span status, `error.type`) and agent/tool identity.
  - PROV covers *on whose behalf*.
  - None of them standardises *why*; see §2.
  - OCSF has the richest *outcome* (`status_id`, `disposition`) and *actor* model for OS events, but it is SIEM-heavy.
- Recommended envelope sketch. It is ours, not a standard. It is a JSON object with CloudEvents core plus extensions:
  - CloudEvents core: `specversion:"1.0"`, `id` (UUIDv7), `source` (URI such as `urn:ryzhuk:cc-hook/<host>` or `urn:ryzhuk:sysmon/<host>`), `type` (reverse-DNS such as `net.ryzhuk.agent.tool.post`), `time` (RFC 3339 with offset, event time), `subject` (the file, PR, chat or process);
  - time and ordering extensions: `observedtime` (ingest time), `seq` (per-source monotone counter), `sourceid` (the source's native ID, for dedup);
  - causality and identity extensions: `traceparent` (W3C), `actor` (the principal who acted), `onbehalfof` (the principal who delegated, from PROV `actedOnBehalfOf`), `causationid` and `correlationid`;
  - `outcome` (`success|failure|unknown`, plus `error.type`);
  - `why` (see §2);
  - `data` (the raw source payload, or a `dataref` to the raw archive line).
- Map OS events to OCSF class IDs and OTel/ECS field names inside `data`. Do not invent a new vocabulary.
- Because the GenAI conventions are Development and moved repositories in 2026, store the raw source fields verbatim and derive `gen_ai.*` as a *view*. A rename then only re-derives data and loses nothing.

### Gaps
- I could not fetch the GenAI repo `docs/` files directly, so the exact 2026 names for tool arguments and results (`gen_ai.tool.call.arguments` / `gen_ai.tool.call.result`) and for `gen_ai.system_instructions` are unconfirmed. Verify them in `model/` of semantic-conventions-genai.
- OCSF "AI Operation" profile contents were not read.

---

## 2. How to represent an agent's "why", and how do observability tools record it?

### Takeaway
No standard or vendor has a first-class "intent/rationale" field. The closest are:
- reasoning content parts, in OpenInference;
- reasoning token counts and the `plan` operation, in OTel;
- free-form metadata and tags, in Langfuse and LangSmith.

"Why" should therefore be a structured field of our own, linked to evidence:
- `why.goal` (task or roadmap ID);
- `why.trigger` (prompt_id, or the causing event id);
- `why.rationale` (short text, quoted from the agent's own words, such as a Bash `description` or the last assistant message);
- `why.ref` (pointer into the raw transcript).

### Cited Findings
- OpenInference span kinds are `LLM`, `EMBEDDING`, `CHAIN`, `RETRIEVER`, `RERANKER`, `TOOL`, `AGENT`, `GUARDRAIL`, `EVALUATOR`, `PROMPT` and `DECISION`. Attributes include `session.id`, `user.id`, `metadata` (a JSON string), `tag.tags`, `input.value`/`output.value` (with mime types), `llm.input_messages.<i>.message.*`, `tool_call.id`, `message.tool_call_id`, `graph.node.id`, `graph.node.parent_id` and `agent.name`. — [OpenInference semantic conventions](https://github.com/Arize-ai/openinference/blob/main/spec/semantic_conventions.md) [F]
- OpenInference represents reasoning as `message_content.type = "reasoning"`, with `message_content.text` (visible reasoning or summary).
  - Opaque vendor fields `message_content.signature`, `.data` (Anthropic `redacted_thinking.data`) and `.encrypted_content` (OpenAI) are kept verbatim.
  - `tool_call.reasoning_signature` is used by Gemini.
  - The `DECISION` span kind is the nearest thing to a "why" node. — [OpenInference spec](https://github.com/Arize-ai/openinference/blob/main/spec/semantic_conventions.md) [F]
- Langfuse observation types are event, span, generation, agent ("decides on the application flow"), tool, chain, retriever, evaluator, embedding and guardrail. They are set via `as_type` (Python SDK ≥3.3.1) or `asType` (TS SDK ≥4.0.0). Langfuse has **no dedicated field for reasoning or intent**; metadata is free-form. — [Langfuse observation types](https://langfuse.com/docs/observability/features/observation-types) [F]
- Langfuse ingests OpenTelemetry (OTLP endpoint) and maps `gen_ai.*` attributes. — [Langfuse OpenTelemetry docs](https://langfuse.com/docs/opentelemetry/get-started) [K]
- Arize Phoenix is the OSS, self-hostable backend for OpenInference/OTLP traces. — [Phoenix docs](https://arize.com/docs/phoenix) [K]
- LangSmith uses "runs" (types llm/chain/tool/retriever/...) with `parent_run_id`, `trace_id`, `dotted_order`, `metadata` and `tags`. It accepts OTel. — [LangSmith docs](https://docs.smith.langchain.com/) [K]
- AgentOps records sessions, LLM, tool, action and error events, plus session "end state" and reason. — [AgentOps docs](https://docs.agentops.ai/) [K]
- OpenLLMetry (Traceloop) is an OTel instrumentation set that emits `gen_ai.*` and earlier `traceloop.*`/`llm.*` attributes. — [OpenLLMetry GitHub](https://github.com/traceloop/openllmetry) [K]
- OTel GenAI defines a `plan` operation (`plan {agent.name}`) and `gen_ai.usage.reasoning.output_tokens`, but it has no rationale attribute. — [Dash0](https://www.dash0.com/knowledge/opentelemetry-genai-semantic-conventions-explained) [F]
- Claude Code hooks give near-free "why" evidence:
  - `prompt_id` ("UUID of the user prompt being processed");
  - the Bash tool's `tool_input.description`;
  - `last_assistant_message` on `Stop`/`SubagentStop` ("use it instead of the transcript, which may lag");
  - `permission_mode` and `effort.level`;
  - `agent_id`/`agent_type` inside subagents. — [Claude Code hooks reference](https://code.claude.com/docs/en/hooks) [F]

### Inferences
- Record "why" as layered evidence, not as a judgement:
  - (a) the *trigger*: the user prompt id, the cron or bot schedule, or the causing event;
  - (b) the *declared intent*: the tool `description`, the task ID from the branch or worktree name, a commit message;
  - (c) the *model rationale*: a reasoning or summary part where the provider exposes it. Store it verbatim and treat signatures and encrypted blobs as opaque;
  - (d) a *derived* "why", written later by a local model, always marked as `derived` with model and version. Never mix it with (a)–(c).
- OS-level events (Sysmon, USN) have no "why". Attach one later by *correlation*: a process tree up to a Claude Code `tool_use_id`, matched by PID or ProcessGuid plus a time window around a PreToolUse/PostToolUse pair. Keep `why.confidence`.

### Gaps
- I found no 2025-2026 standard proposal for an "intent" attribute in OTel GenAI. Absence is not confirmed; check the semantic-conventions-genai issues.
- LangSmith and AgentOps details were not re-fetched.

---

## 3. Windows capture adapters (full depth: "everything that happens on the PC")

### Takeaway
On Windows 11 (2026) the best single base is **Sysmon**, which became a native optional feature in 2026, with a sysmon-modular "balanced" config. Add a few built-in channels:
- Security: logon and lock;
- System: services, power, updates;
- Task Scheduler, Defender, WER, PowerShell 4104;
- the **USN journal** for file changes;
- a user-session **foreground-window/AFK watcher** for app usage;
- periodic **browser-history SQLite** snapshots.

A .NET 10 service can tail all Event Log channels with `EventLogWatcher` (bookmark-based). It can use TraceEvent only for ETW sources that have no channel. Clipboard capture and screen OCR (Screenpipe/Recall-style) are the high-privacy-risk items: keep them off by default or use metadata only.

### Cited Findings — sources and their properties

**Sysmon (base layer)**
- Sysmon is "a Windows system service and device driver", installed as a boot-start driver, that runs as a protected process and logs to `Applications and Services Logs/Microsoft/Windows/Sysmon/Operational`. Event timestamps are UTC. Process create includes the full command line of current and parent, hashes (SHA1 default, MD5, SHA256, IMPHASH) and `ProcessGuid`, which survives PID reuse, plus a session GUID. Install with `sysmon64 -i <config>` (admin), and no reboot is needed. Sysmon itself was published 10 Sep 2026 and runs on Windows 11+. — [Sysmon, Microsoft Learn](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon) [F]
- Sysmon event IDs (filter tags in parentheses):
  - process: 1 ProcessCreate, 5 ProcessTerminate, 8 CreateRemoteThread, 10 ProcessAccess ("can generate significant amounts of logging"), 25 ProcessTampering;
  - network and DNS: 3 NetworkConnect ("disabled by default"), 22 DnsQuery;
  - drivers and images: 6 DriverLoad, 7 ImageLoad (disabled by default, "will generate a significant amount of logging");
  - files: 2 FileCreateTime, 9 RawAccessRead, 11 FileCreate, 15 FileCreateStreamHash (Mark of the Web), 23 FileDelete (archives a copy to `C:\Sysmon`, which "might grow to an unreasonable size"), 26 FileDeleteDetected (log only), 27 FileBlockExecutable, 28 FileBlockShredding, 29 FileExecutableDetected;
  - registry: 12, 13 and 14 RegistryEvent (create/delete, value set, rename);
  - pipes: 17 and 18 PipeEvent;
  - WMI persistence: 19, 20 and 21;
  - clipboard: 24 ClipboardChange;
  - Sysmon itself: 4 service state, 16 config change, 255 Error. — [Sysmon](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon) [F]
- Filtering works per event with `onmatch="include|exclude"`. Exclude wins. Same-field rules are OR and different-field rules are AND. `RuleGroup groupRelation="and|or"` is available, and conditions include `is any`, `contains any`, `begin with`, `end with` and `image`. — [Sysmon](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon) [F]
- **Native Sysmon in Windows 11 (2026).**
  - It is enabled via Settings > System > Optional features > More Windows features > Sysmon, or with `Dism /Online /Enable-Feature /FeatureName:Sysmon`, then `sysmon -i`.
  - Standalone Sysinternals Sysmon must be removed first.
  - It is off by default. — [KB5077241 (Feb 24 2026, builds 26200.7922/26100.7922)](https://support.microsoft.com/kb/5077241) [search snippet, primary]; [Windows Insider blog, build 26300.7733](https://blogs.windows.com/windows-insider/2026/02/03/announcing-windows-11-insider-preview-build-26300-7733-dev-channel) [search snippet]
  - One secondary source says GA shipped in the March 2026 CU (KB5079473). Unconfirmed. — [BleepingComputer](https://bleepingcomputer.com/news/microsoft/microsoft-rolls-out-native-windows-11-sysmon-security-monitoring) [search snippet]
  - The owner's machine is build 26300 (Dev channel), per the environment.
- **Config baselines.** sysmon-modular publishes three release profiles: `sysmonconfig.xml` (Balanced, the default, without FileDelete), `sysmonconfig-with-filedelete.xml` and `sysmonconfig-excludes-only.xml` ("very verbose … high event volume").
  - There are also `sysmonconfig-research.xml` ("extremely verbose", for short investigations only, "substantial CPU, memory, and logging") and `sysmonconfig-mde-augment.xml`.
  - The profiles are generated for Sysmon 15.21, 14.16, 13.34 and 12.03. The default target is schema 4.90, and `--sysmon-version 15.21` selects schema 4.91.
  - The `merge` command builds a custom config from numbered module directories, and the exclude list wins.
  - SwiftOnSecurity's sysmon-config "inspired Sysmon Modular and remains part of its foundation". — [olafhartong/sysmon-modular](https://github.com/olafhartong/sysmon-modular) [F]
  - SwiftOnSecurity sysmon-config is a single annotated XML, high-signal and low-noise, that is updated rarely. — [SwiftOnSecurity/sysmon-config](https://github.com/SwiftOnSecurity/sysmon-config) [K]. Treat it as the older, less maintained baseline and prefer sysmon-modular.

**Security log**
- 4688 "A new process has been created" (subcategory Audit Process Creation) carries SubjectUserSid, NewProcessName, ParentProcessName, TokenElevationType and MandatoryLabel. **CommandLine is empty by default.** It needs the GPO "Administrative Templates\System\Audit Process Creation\Include command line in process creation events". The page lives in Microsoft's *archived* "previous versions" docs. — [Event 4688](https://learn.microsoft.com/en-us/previous-versions/windows/it-pro/windows-10/security/threat-protection/auditing/event-4688) [F]
- Security event IDs [K], from the same archived auditing docs family ([index](https://learn.microsoft.com/en-us/previous-versions/windows/it-pro/windows-10/security/threat-protection/auditing/advanced-security-audit-policy-settings)):
  - 4624 logon and 4634/4647 logoff (Audit Logon / Logoff);
  - **4800 locked / 4801 unlocked / 4802–4803 screensaver** (Audit Other Logon/Logoff Events, off by default);
  - 4697 service installed;
  - 4698/4699/4702 scheduled task created, deleted or updated (Audit Other Object Access);
  - 4657 registry value modified (needs SACLs).

**PowerShell logging**
- PowerShell 7 has module logging and script block logging. Script block logging records "the content of all scriptblocks that it processes" as **EventId 4104** in **PowerShellCore/Operational**, ETW provider `{f90714a8-5509-434a-bf6d-b1624c8a19a2}`.
  - On Windows the provider must first be registered with `$PSHOME\RegisterManifest.ps1` (elevated).
  - Enable it via GPO, via registry `HKLM:\Software\Policies\Microsoft\PowerShellCore\ScriptBlockLogging\EnableScriptBlockLogging=1`, or via `powershell.config.json`.
  - Windows PowerShell 5.1 is documented separately (about_Logging) and logs to Microsoft-Windows-PowerShell/Operational. — [about_Logging_Windows (7.6, 2026-01-18)](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_logging_windows) [F]
- Privacy: "with script logging enabled, credentials or other sensitive data used by a script can be written to the event log". Microsoft recommends **Protected Event Logging**:
  - it uses CMS public-key encryption with a certificate that has the Document Encryption EKU `1.3.6.1.4.1.311.80.1`;
  - "The private key shouldn't be deployed to the machines logging events";
  - decrypt with `Unprotect-CmsMessage`. — [about_Logging_Windows](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_logging_windows) [F]
- Transcription (`Start-Transcript` / GPO "Turn on PowerShell Transcription") writes full console text files, so its secret exposure is higher still. — [about_Logging](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_logging?view=powershell-5.1) [K]

**Defender**
- Microsoft-Windows-Windows Defender/Operational:
  - 1006 MALWARE_DETECTED and 1007 MALWARE_ACTION_TAKEN;
  - 1015 BEHAVIOR_DETECTED;
  - **1116 STATE_MALWARE_DETECTED** and 1117 STATE_MALWARE_ACTION_TAKEN, with 1118/1119 for action failed and critically failed;
  - 2000/2001 signature updated or update failed;
  - **5001 RTP_DISABLED** and **5007 CONFIG_CHANGED**. — [Defender AV event IDs (2026-05-11)](https://learn.microsoft.com/en-us/defender-endpoint/troubleshoot-microsoft-defender-antivirus) [F]

**File system: USN journal vs FileSystemWatcher**
- NTFS keeps a per-volume USN change journal. "When any change is made to a file or directory in a volume, the USN change journal for that volume is updated with a description of the change and the name of the file". It exists so that indexers can recover after failure without a rescan. — [Change Journals](https://learn.microsoft.com/en-us/windows/win32/fileio/change-journals) [F]
- Journal integrity:
  - Each journal has a 64-bit **journal ID**. It is restamped when records "either are or may be unusable", and USNs restart at 0 when the journal is deleted and recreated.
  - "all existing USNs are less than any future USNs."
  - Reading needs both the USN and the journal ID: `FSCTL_QUERY_USN_JOURNAL`, then `FSCTL_READ_USN_JOURNAL`.
  - "To perform this and all other change journal operations, you must have system administrator privileges." — [Using the Change Journal Identifier](https://learn.microsoft.com/en-us/windows/win32/fileio/using-the-change-journal-identifier) [F]
- The journal has a bounded size (MaximumSize/AllocationDelta) and old records are purged, so a reader that falls behind loses records. `FSCTL_QUERY_USN_JOURNAL` returns `FirstUsn`/`LowestValidUsn` for detecting that. — [FSCTL_QUERY_USN_JOURNAL / USN_JOURNAL_DATA_V2](https://learn.microsoft.com/en-us/windows/win32/api/winioctl/ns-winioctl-usn_journal_data_v2) [K]
- FileSystemWatcher:
  - the default buffer is 8 KB, the minimum 4 KB, the **maximum 64 KB**;
  - "Each event can use up to 16 bytes of memory, not including the file name";
  - on overflow "the component … lose[s] track of changes … and will only provide blanket notification" (the Error event / InternalBufferOverflowException);
  - the buffer is non-paged memory. — [FileSystemWatcher.InternalBufferSize](https://learn.microsoft.com/en-us/dotnet/api/system.io.filesystemwatcher.internalbuffersize) [F]

**ETW from .NET 10 (TraceEvent)**
- Package `Microsoft.Diagnostics.Tracing.TraceEvent` (NuGet). It "allows you to both collect and process event data", and the ETW part is Windows-only, Windows 10+. — [TraceEvent Library](https://github.com/microsoft/perfview/blob/main/documentation/TraceEvent/TraceEventLibrary.md) [F]
- Behaviour of real-time sessions:
  - "you have to be Elevated (Admin) to turn an ETW session on or off";
  - "Sessions CAN live beyond the lifetime of process that created them", so dispose or `Stop()` them;
  - kernel providers need `EnableKernelProvider` (for example `KernelTraceEventParser.Keywords.Process`);
  - the NT Kernel Logger name is special;
  - events can be lost when the consumer lags, and the loss is detected but the data cannot be recovered;
  - real-time delivery has ≥1 s, typically ~3 s, latency, but timestamps stay accurate. — [TraceEvent Programmer's Guide](https://github.com/microsoft/perfview/blob/main/documentation/TraceEvent/TraceEventProgrammersGuide.md) [F]
- Tailing the Event Log from .NET:
  - `System.Diagnostics.Eventing.Reader.EventLogWatcher(EventLogQuery, EventBookmark, readExistingEvents)`, plus `EventLogReader` with an XPath query. It ships in the `System.Diagnostics.EventLog` package and is Windows-only.
  - `EventRecord.RecordId` is a per-channel monotone sequence and `Bookmark` is a resumable cursor.
  - Reading the **Security** channel requires admin or membership in *Event Log Readers*. Most Operational channels are readable by any user. — [EventLogWatcher API](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.eventing.reader.eventlogwatcher) [K]; [Event Log Readers group](https://learn.microsoft.com/en-us/windows-server/identity/ad-ds/manage/understand-security-groups#event-log-readers) [K]

**Built-in channels for the rest of the scope** [K]. These are all well-known Event Viewer channels and IDs; verify each on the target machine with `wevtutil gp <provider> /ge`:
- System:
  - 7045 "A service was installed" and 7036 service state change (Service Control Manager);
  - power: Kernel-Power 41 (unexpected reboot), 42 (sleep), 107 (resume), Power-Troubleshooter 1 (wake source), Kernel-General 12/13 (OS start/stop), EventLog 6005/6006/6008;
  - updates: WindowsUpdateClient 19/20 (installed/failed).
- Microsoft-Windows-TaskScheduler/Operational: 106 registered, 140 updated, 141 deleted, 200/201 action started/completed. This channel is **disabled by default**, so enable it with `wevtutil sl Microsoft-Windows-TaskScheduler/Operational /e:true`.
- Application:
  - MsiInstaller 11707 (install ok), 11724 (uninstall), 1033/1034;
  - WER: Application Error 1000 (crash), Application Hang 1002, Windows Error Reporting 1001 (bucket).
- Devices: Microsoft-Windows-Kernel-PnP/Configuration 400/410 (device configured/started), Microsoft-Windows-DriverFrameworks-UserMode/Operational 2003/2100 (disabled by default), and Partition/Diagnostic 1006 (removable media inserted, includes serial).
- Network: Sysmon 3 and 22 are the practical option. The alternatives are Microsoft-Windows-TCPIP and Kernel-Network via ETW (very high volume) and Windows Filtering Platform 5156 in Security (very high volume, Audit Filtering Platform Connection).
- WMI: `Win32_ProcessStartTrace`, `__InstanceCreationEvent` and similar give lightweight non-admin-free alternatives, but they are polling-based and lossy.
- App inventory: the `Uninstall` registry keys, `winget list --source` and Appx `Get-AppxPackage` support periodic snapshot plus diff, which is more reliable than install events for "what is installed".

**Active window and app usage**
- ActivityWatch: the `aw-watcher-window` and `aw-watcher-afk` watchers send heartbeats (app, title, url via the browser extension, afk status) to `aw-server` at localhost:5600. Data lives in a local SQLite or peewee store, and nothing leaves the machine. The events are "heartbeat-merged", meaning consecutive identical events extend a duration. — [ActivityWatch docs](https://docs.activitywatch.net/en/latest/) [K]
- In .NET the equivalent is `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` plus `GetWindowText`/process path, and `GetLastInputInfo` for idle. It must run in the user's interactive session, not in a Session-0 service. — [SetWinEventHook](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwineventhook) [K]

**Screen and audio capture (Screenpipe, Recall)**
- Screenpipe self-reports 5–10% CPU (README) or 5–15% (about page) and 0.5–3 GB RAM (README), with ~600 MB "typical" (architecture doc). It recommends 8 GB+ RAM. Storage estimates conflict: ~20 GB/month (README), ~30 GB/month at 1 FPS (architecture) or 5–10 GB/month. Text comes from the accessibility tree first with OCR as fallback (Windows native OCR or Tesseract), and audio uses local Whisper in 30 s chunks. All figures are vendor-reported, with no independent benchmark. — [screenpipe GitHub](https://github.com/screenpipe/screenpipe) [search snippet]; [Screenpipe architecture](https://docs.screenpi.pe/architecture) [search snippet]; [screenpi.pe/about](https://screenpi.pe/about) [search snippet]
- Microsoft Recall is opt-in, runs only on Copilot+ PCs (NPU ≥40 TOPS), keeps encrypted snapshots in a VBS enclave and requires Windows Hello. — [Recall overview](https://learn.microsoft.com/en-us/windows/client-management/manage-recall) [K]. It probably does not apply to this machine; check the NPU.

**Clipboard**
- Sysmon 24 ClipboardChange fires on change, and Sysmon can archive the content to the ArchiveDirectory. — [Sysmon](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon) [F]
- Alternatively, `AddClipboardFormatListener` (WM_CLIPBOARDUPDATE) works in the user session. — [AddClipboardFormatListener](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-addclipboardformatlistener) [K]

**Browser history**
- Chromium/Edge keep `History` (SQLite: `urls`, `visits`, `visit_source`; time in µs since 1601-01-01) and Firefox keeps `places.sqlite` (`moz_places`, `moz_historyvisits`; µs since the Unix epoch). The files are locked while the browser runs, so copy them (VSS or a plain file copy with shared read) and read the copy. — [Chromium history schema](https://source.chromium.org/chromium/chromium/src/+/main:components/history/core/browser/) [K]; [Firefox Places](https://firefox-source-docs.mozilla.org/browser/places/index.html) [K]
- Chrome expires history after about 90 days, so a snapshot cadence of at least weekly avoids gaps. — [K, verify]

### Per-category capture table (source / volume / cost / privacy / filter)

Volume and storage figures are **my own order-of-magnitude estimates** for one dev workstation that builds .NET and runs agents all day. I found no authoritative per-day benchmark (see Gaps). Size assumes about 1–2 KB per event as stored XML/JSON, before compression. CPU is low for all Event Log sources because Windows already writes them, and the cost is our reader.

| Category | Best source | Admin? | Est. events/day | Est. storage/day | CPU/RAM | Privacy risk | Filter out |
|---|---|---|---|---|---|---|---|
| Process start/stop + cmdline | Sysmon 1/5 (ProcessGuid, parent, hashes); fallback Security 4688 + cmdline GPO | install yes, read Operational no | 5k–50k (dotnet build/test and git spawn many) | 10–100 MB | Sysmon <1–2% CPU with a balanced config | High: command lines hold tokens and paths | Hash only selected images; drop known-noisy children (conhost, git sub-helpers, testhost) or keep them only at count level; **redact secrets in CommandLine** before indexing |
| Logon, lock/unlock | Security 4624/4634/4647, 4800/4801 (Audit Other Logon/Logoff) | read Security: admin / Event Log Readers | 10–200 (4624 service logons are noisy) | <1 MB | negligible | Low | 4624 LogonType 5 (service) and SYSTEM; keep 2/7/10/11 |
| Installs/updates | MsiInstaller 11707/11724, WindowsUpdateClient 19/20, Appx log + daily inventory snapshot (winget/registry) | no / snapshot partly admin | 0–50 | <1 MB | negligible | Low | — |
| Services & scheduled tasks | System 7045/7036, Security 4697, TaskScheduler/Operational 106/140/141/200/201 (enable channel) | channel enable: admin | 7036 hundreds, 200/201 thousands if bots run every minute | 1–10 MB | negligible | Low-medium (task args) | 7036 for chatty services; aggregate 200/201 of the owner's own bots to counts |
| Network connections | Sysmon 3 (with excludes) + 22 DNS | install yes | 3: 10k–200k unfiltered; 22: 5k–50k | 20–300 MB | Sysmon 3 is the most expensive event, needs excludes | High: reveals every site/host | Exclude loopback (assistant on localhost, Ollama 11434), browser processes (history covers it), Windows Update/Defender CDN; consider DNS-only |
| USB & devices | Kernel-PnP/Configuration 400/410, Partition/Diagnostic 1006, DriverFrameworks-UserMode (enable) | no / enable admin | 0–100 | <1 MB | negligible | Low (device serials) | Repeated reconnects of the same hub |
| File create/change/delete | **USN journal** (per volume, admin) for completeness; Sysmon 11/23/26/29 only for executables and drop zones | admin | 100k–2M raw USN records (build output, browser cache, `obj/`, `bin/`, `node_modules`, `.git/objects`) | 50–500 MB raw; 1–20 MB after filter+collapse | low if read by cursor; FSW alternative costs non-paged RAM and loses on overflow | Medium (file names) | Path allowlist (user docs, repo trees minus `bin/obj/.git/objects`, Downloads, Desktop); collapse open/write/close reason flags per file per minute; ignore temp/cache dirs |
| Registry changes | Sysmon 12/13/14 limited to autoruns/persistence keys (sysmon-modular modules) | install yes | 1k–50k even filtered | 2–50 MB | moderate | Medium | Everything except Run/RunOnce, Services, Winlogon, IFEO, scheduled-task cache, policies |
| Active window/app usage | Own user-session watcher (SetWinEventHook + GetLastInputInfo) or ActivityWatch | no (user session) | 1k–10k state changes (heartbeat-merged) | 1–5 MB | ~0 CPU; ActivityWatch server tens of MB RAM | **High**: window titles reveal content | Titles of private/incognito windows, password managers; optional title hashing |
| Clipboard | Sysmon 24 (metadata) or AddClipboardFormatListener | no for listener | 100–1k | small if metadata only | negligible | **Very high**: passwords, tokens, 2FA codes | Default **off** or metadata only (time, source process, format, length, hash); never store content from password managers |
| Browser history | Periodic copy of Chromium `History` / Firefox `places.sqlite` | no | 200–3k visits | 1 MB | negligible | **High** | Incognito is not recorded by browsers anyway; domain denylist (banking, health) |
| Power/sleep | Kernel-Power 42/107/41, Power-Troubleshooter 1, Kernel-General 12/13, EventLog 6005/6006/6008 | no | 5–50 | <1 MB | negligible | Low | — |
| Defender detections | Defender/Operational 1116/1117/1118/1119, 5001, 5007, 2001 | no | 0–20 (signature updates several/day) | <1 MB | negligible | Low-medium (paths) | Successful signature updates → count only |
| Errors & crashes | Application 1000/1002, WER 1001; ReportArchive under `%ProgramData%\Microsoft\Windows\WER` | no | 0–100 | <1 MB events; dumps large (skip) | negligible | Medium (dump content) | Do not ingest .dmp files; link only |
| PowerShell commands | PowerShellCore/Operational 4104 (+ 5.1 channel); Protected Event Logging | enable admin | 1k–100k (agents run PowerShell a lot; every scriptblock incl. module internals) | 10–500 MB | low-moderate | **Very high** (secrets in scripts) | Turn on Protected Event Logging, or keep 4104 but redact; skip Microsoft-signed module internals |

### Inferences
- Architecture for 6 GB free RAM.
  - Use one Windows **service** (LocalSystem or a virtual account with Event Log Readers, plus the USN privilege) for the Event Log, Sysmon, USN and ETW.
  - Use one **per-user agent** for the foreground window, idle, clipboard and browser copies.
  - Both write CloudEvents-shaped JSONL to the raw archive.
  - Prefer `EventLogWatcher` with persisted bookmarks over TraceEvent, because it is restartable, cannot lose events while the channel retains them, and needs no admin for most channels. Use TraceEvent only for providers without a channel. If it is used, a dedicated named session must be stopped on dispose and must check the lost-events counter.
- Raise the maximum size of the Sysmon/Operational and Security channels (`wevtutil sl … /ms:`) to hold at least 2–3 days. The bookmark reader can then catch up after downtime, and the channel acts as a durable buffer.
- Start with sysmon-modular **Balanced**, with network (3) restricted and image load (7) and ProcessAccess (10) off. Measure the volume for a week, then merge custom modules. Never use the research profile continuously.
- USN beats FileSystemWatcher for "prove nothing was missed": it is persistent across reboots, has a monotone USN, and loss is detectable via the journal ID change and `LowestValidUsn` beyond the saved cursor. FileSystemWatcher has a 64 KB non-paged buffer and silently degrades to "blanket notification".
- The privacy-first defaults are: clipboard content off, screen OCR/audio off (Screenpipe's 0.5–3 GB RAM and 20–30 GB/month do not fit the 6 GB budget comfortably), and window titles and command lines run through a secret redactor before the *index*. The raw archive can stay byte-exact but encrypted.

### Gaps
- No authoritative per-day event-volume figures for a single developer workstation turned up. All volume and storage numbers in the table are estimates and must be measured: run one week with the Balanced config and count per EventID.
- Native-Sysmon GA status and its version on build 26300 are not confirmed from Microsoft documentation.
- The [K] event IDs (Security 4800/4801, Kernel-Power, Task Scheduler, WER, MsiInstaller, PnP) were not re-fetched in this session.
- ActivityWatch and Recall details were not re-fetched.

---

## 4. Exporting data from external services

### Takeaway
External sources split into two kinds:
- *Pull-later-OK*: GitHub, with REST/GraphQL plus the timeline and events API; and claude.ai, with a manual export from Settings > Privacy.
- *Capture-at-the-moment-or-lose-it*: the Telegram Bot API (24-hour update retention and no history method), Claude Code cloud sessions (local hooks do not run there), and GitHub's public events feed (30 days, 300 events).

### Cited Findings
**Telegram Bot API**
- Bot API 10.3 is the latest, dated 24 Aug 2026. Updates "will not be kept longer than 24 hours". `update_id` values "increase sequentially", but "If there are no new updates for at least a week, then identifier of the next update will be chosen randomly". An update is confirmed once `getUpdates` is called with a higher offset. getUpdates and webhooks are "mutually exclusive". — [Telegram Bot API](https://core.telegram.org/bots/api) [F]
- The page documents **no method for fetching chat history**. `message_id` is unique inside a chat ("0 for ephemeral messages"), `date` is Unix time, and `edited_message` is the new version of a known message. — [Telegram Bot API](https://core.telegram.org/bots/api) [F]

**GitHub**
- The Events API includes "up to 300 events" and "Only events created within the past 30 days". It is "not built to serve real-time use cases", and latency runs from 30 s to 6 h. It is optimized for polling with `ETag`: a 304 leaves "your current rate limit … untouched". Clients must obey `X-Poll-Interval`. — [GitHub REST: events](https://docs.github.com/en/rest/activity/events) [F]
- Rate limits:
  - 60/h unauthenticated, **5,000/h authenticated user**, 1,000/h per repo for `GITHUB_TOKEN`;
  - App installations get 5,000–12,500/h (15,000 on GHEC);
  - secondary limits are 100 concurrent requests (shared with GraphQL), 900 points/min for REST (GET = 1 point, writes = 5) and about 80 content-creating requests/min;
  - headers: `x-ratelimit-limit/remaining/used/reset/resource`. — [GitHub REST rate limits](https://docs.github.com/en/rest/using-the-rest-api/rate-limits-for-the-rest-api) [F]
- The issue/PR timeline endpoint (`GET /repos/{o}/{r}/issues/{n}/timeline`) and GraphQL `timelineItems` give durable per-PR history: reviews, comments, commits and state changes. GraphQL allows 5,000 points/h. — [Timeline events](https://docs.github.com/en/rest/issues/timeline) [K]; [GraphQL rate limits](https://docs.github.com/en/graphql/overview/rate-limits-and-node-limits-for-the-graphql-api) [K]

**claude.ai and Claude Code**
- claude.ai export runs from Settings > Privacy > "Export data" on the web app or Claude Desktop, **not on iOS/Android**. The link arrives by email and "will expire 24 hours after delivery". The export includes "conversation data and the user data for your account".
  - On Team/Enterprise an owner must enable "Allow members to export their own data", and uploaded files' contents are not included.
  - No frequency limit and no file format are stated. — [Anthropic Help: export Claude data](https://support.claude.com/en/articles/9450526-how-can-i-export-my-claude-data) [F]
  - Third-party guides describe a ZIP of JSON (`conversations.json`, `users.json`, `projects.json`), but this is unconfirmed by Anthropic. — [ai-toolbox guide](https://www.ai-toolbox.co/export-claude-conversations) [search snippet, vendor]
- Claude Code hooks: there are 33 events, including SessionStart, UserPromptSubmit, PreToolUse, PermissionRequest/Denied, PostToolUse, PostToolUseFailure, PostToolBatch, SubagentStart/Stop, TaskCreated/Completed, Stop/StopFailure, FileChanged, WorktreeCreate/Remove, Pre/PostCompact, Pre/PostModelSwitch and SessionEnd. — [Claude Code hooks](https://code.claude.com/docs/en/hooks) [F]
  - Common fields: `session_id`, `prompt_id`, `transcript_path` ("may lag"), `cwd`, `permission_mode`, `effort`, `hook_event_name`, `agent_id`/`agent_type`.
  - Timeouts: `"async": true` hooks run in the background without blocking. SessionEnd hooks share a **1.5 s budget**, extendable to 60 s.
  - Cloud sessions "don't read your local `~/.claude/settings.json`", and `$CLAUDE_CODE_REMOTE="true"` is set there.
- Google Takeout is relevant only if Google services are in scope: Chrome history and YouTube, exported as JSON/HTML on a schedule (every 2 months for 1 year). — [Google Takeout help](https://support.google.com/accounts/answer/3024190) [K]

### Inferences
- Telegram: the bot must append every inbound update, raw JSON with `update_id`, **before** acknowledging it with the next offset. It must also log every outbound `sendMessage`/`editMessageText` *response* (it carries `message_id` and `date`), because neither side can be re-read later. Use `update_id` as the per-source sequence for gap detection. A jump is expected only after more than 7 days idle.
- GitHub: do not rely on the Events API for completeness. Webhooks are not GitHub Actions, so DEC-033 does not forbid them, but a local machine has no public endpoint to receive them. Instead, poll per-repo endpoints with ETag (commits, pulls, `issues/{n}/timeline`, `pulls/{n}/reviews`, comments) on a cursor (`since`, `updated_at`), and reconcile with `git log` locally. At 5,000/h this is ample for one owner.
- claude.ai: export is manual and the link lasts 24 h, so plan a reminder cadence (weekly) and ingest idempotently by conversation/message UUID, since each export is a full snapshot.
- Claude Code cloud sessions: local hooks do not fire there. Capture them via the cloud-side session transcript or log retrieval, or via repo-level `.claude/settings.json` hooks that push to a reachable sink. That is outside this note (the other researcher covers transcripts).

### Gaps
- The exact claude.ai export file layout and whether Projects/memory are included are not confirmed by Anthropic.
- Whether the GitHub 304 conditional-request exemption also applies to non-events endpoints is not stated on the rate-limit page.

---

## 5. Identifiers and time

### Takeaway
- Use **UUIDv7** (RFC 9562, Standards Track, May 2024) for our own event IDs. It is a standard, sorts as raw bytes, has native .NET 9+ support via `Guid.CreateVersion7()`, and has a defined monotonic counter method.
- Keep the **source's native ID** separately as the dedup key.
- Store `time` as RFC 3339 *with the original offset* plus a UTC-normalised copy and `observedtime`.
- ULID and KSUID are acceptable but non-standard.

### Cited Findings
- UUIDv7 layout: a 48-bit Unix millisecond timestamp in the most significant bits, a 4-bit version, 12-bit `rand_a`, a 2-bit variant and 62-bit `rand_b`. — [RFC 9562](https://www.rfc-editor.org/rfc/rfc9562.html) [F]
- Monotonicity (§6.2):
  - Method 1: a fixed-length counter after the timestamp, in `rand_a`;
  - Method 2: monotonic random, incremented by a random amount;
  - Method 3: up to 12 bits of sub-millisecond precision. — [RFC 9562](https://www.rfc-editor.org/rfc/rfc9562.html) [F]
- Other RFC 9562 statements:
  - "Systems that do not involve legacy UUIDv1 SHOULD use UUIDv7 instead".
  - v6/v7 sort "as opaque raw bytes" and improve index locality.
  - "This specification makes no requirement or guarantee about how close the clock value needs to be to the actual time."
  - RFC 9562 obsoletes RFC 4122. — [RFC 9562](https://www.rfc-editor.org/rfc/rfc9562.html) [F]
- `Guid.CreateVersion7()` / `CreateVersion7(DateTimeOffset)` exist in .NET 9+. Note that `System.Guid` byte order is little-endian for the first three fields, so `ToByteArray()` does not sort lexically. Use `ToByteArray(bigEndian: true)` or the string form for sorted storage. — [Guid.CreateVersion7](https://learn.microsoft.com/en-us/dotnet/api/system.guid.createversion7) [K]
- ULID is a 48-bit ms timestamp plus 80 random bits, Crockford base32 with 26 chars, and its monotonic mode is a community spec, not an IETF one. — [ULID spec](https://github.com/ulid/spec) [K]
- KSUID is a 32-bit seconds timestamp with a custom epoch plus a 128-bit payload, 27 base62 chars, at second resolution. — [segmentio/ksuid](https://github.com/segmentio/ksuid) [K]
- RFC 3339 timestamps carry an explicit offset (`Z` or `±hh:mm`). — [RFC 3339](https://www.rfc-editor.org/rfc/rfc3339) [K]
- CloudEvents `time` must be RFC 3339. — [CloudEvents](https://github.com/cloudevents/spec/blob/main/cloudevents/spec.md) [F]
- Sysmon timestamps are UTC. — [Sysmon](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon) [F]
- Telegram `date` is Unix seconds. — [Telegram](https://core.telegram.org/bots/api) [F]
- ETW real-time delivery is delayed 1–3 s while its timestamps stay accurate. — [TraceEvent guide](https://github.com/microsoft/perfview/blob/main/documentation/TraceEvent/TraceEventProgrammersGuide.md) [F]
- The OTel log model separates `Timestamp` (event time) from `ObservedTimestamp` (collection time). — [OTel Logs Data Model](https://opentelemetry.io/docs/specs/otel/logs/data-model/) [K]

### Inferences
- Dedup key = `source` + `sourceid`, as CloudEvents requires. Examples:
  - `cc-hook`: `session_id` + `hook_event_name` + `tool_use_id` (or `prompt_id`);
  - `telegram`: `bot_id` + `update_id`, and `chat_id` + `message_id` for sends;
  - `github`: node_id + event kind + `updated_at`;
  - `eventlog`: channel + `RecordId` + `EventRecordID` + journal/boot epoch;
  - `usn`: volume serial + journal ID + USN;
  - `git`: commit SHA.

  The UUIDv7 `id` is assigned once at first ingest. On re-ingest, a lookup by dedup key returns the existing `id`, so the operation is an idempotent upsert.
- Clock skew: the local sources share one Windows clock (W32Time). Cloud and remote sources such as GitHub, claude.ai, Telegram and Claude cloud have their own clocks.
  - Never reorder by a remote `time` alone. Order by `(observedtime, source, seq)` for ingestion, and show event `time` for humans.
  - Record `skew_ms = observedtime − time` per source and alert on drift beyond a threshold.
  - Second-resolution sources (Telegram, GitHub) need `seq` for intra-second order.
- Keep the original offset string as received (`time_raw`). Converting to UTC loses the owner's local wall-clock context, which matters for "what did I do at 9 pm".

### Gaps
- None critical. The .NET `Guid` v7 byte-order detail should be confirmed on Microsoft Learn ([K]).

---

## 6. Gap detection: proving nothing was missed

### Takeaway
"Nothing missed" is provable only per source, and only where the source exposes a sequence or a count. Combine four layers:
1. per-source monotone cursors with gap checks;
2. heartbeats from every adapter;
3. periodic reconciliation against source-side counts or listings;
4. explicit "loss events" when a source reports overflow or loss.

These go into the same log, so a gap is itself a recorded event.

### Cited Findings
- Natural sequences and loss signals per source:
  - USN: monotone USN plus journal ID, restamped when records "are or may be unusable". — [Change Journal Identifier](https://learn.microsoft.com/en-us/windows/win32/fileio/using-the-change-journal-identifier) [F]
  - Telegram: sequential `update_id`, random after more than 7 days idle, and 24 h retention. — [Telegram](https://core.telegram.org/bots/api) [F]
  - Event Log: `EventRecordID` per channel. — [Event 4688 XML sample](https://learn.microsoft.com/en-us/previous-versions/windows/it-pro/windows-10/security/threat-protection/auditing/event-4688) [F]
  - FileSystemWatcher: an overflow becomes "blanket notification", meaning loss. — [FSW buffer](https://learn.microsoft.com/en-us/dotnet/api/system.io.filesystemwatcher.internalbuffersize) [F]
  - ETW: loss is detected but not recoverable. — [TraceEvent guide](https://github.com/microsoft/perfview/blob/main/documentation/TraceEvent/TraceEventProgrammersGuide.md) [F]
  - Sysmon: Event 255 Error is raised under heavy load or failed tasks, and events 4 and 16 report service state and config changes. — [Sysmon](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon) [F]
  - GitHub Events: a hard 300-event / 30-day window. — [GitHub events](https://docs.github.com/en/rest/activity/events) [F]
- CloudEvents has a `sequence` extension: a string, lexically ordered per source. — [CloudEvents sequence extension](https://github.com/cloudevents/spec/blob/main/cloudevents/extensions/sequence.md) [K]
- Claude Code: `transcript_path` "may lag", and SessionEnd hooks get only 1.5 s by default. A session killed hard may therefore never fire SessionEnd. — [Claude Code hooks](https://code.claude.com/docs/en/hooks) [F]

### Inferences
- Per-adapter cursor table: `source`, `cursor` (USN, RecordId, bookmark XML, update_id, GitHub `since`/ETag, JSONL byte offset), `epoch` (journal ID, boot ID, channel clear time) and `last_ok_at`.
  - On restart, read from the cursor.
  - If the source's oldest available item is newer than the cursor, emit `net.ryzhuk.capture.gap` with the missing range.
  - Sources with gap signals: USN (`LowestValidUsn` beyond the cursor, or a journal ID change); Event Log (a RecordId jump, or the channel was cleared, which is Security 1102 or System 104 [K]); Telegram (an update_id jump below 7 days).
- Heartbeats: each adapter emits `capture.heartbeat` every N minutes with counters `seen`, `written`, `dropped`, `redacted` and `lag_ms`. A missing heartbeat is a gap in time coverage, which also covers sleep and shutdown. Correlate it with Kernel-Power 42/107 so that sleep is not reported as loss.
- Reconciliation jobs, daily, into the same log:
  - Claude Code: count `tool_use` blocks in each session JSONL vs PreToolUse/PostToolUse(+Failure) hook events, and sessions in `~/.claude/projects` vs SessionStart events. Hooks and transcripts must agree, and the transcript is the source of truth when a hook was skipped.
  - git: `git rev-list --all --count` vs ingested commit events, and GitHub PR list vs ingested PRs.
  - Telegram: outbound sends logged vs bot-side counters.
  - Event Log: `wevtutil gli <channel>` (oldest record, number of records) vs the ingested RecordId range.
  - claude.ai: the conversation count in each new export vs the previous export.
- Write the daily coverage report (sources × {expected, received, gaps, losses}) as an event. It can enter the decided daily BagIt bag, so the Merkle root also proves *what was known to be missing*.

### Gaps
- I found no published standard for "capture completeness attestations" for personal logging. The design above is synthesised from per-source primitives.
- The CloudEvents `sequence` extension page was not re-fetched.
