# Local AI / PocketPal integration

## Scope

PocketPal is a technical reference for local GGUF inference patterns, not a dependency to embed wholesale. RyzhukAssistant is a .NET control-plane project; LocalPersonalAI is a separate Android/Kotlin application and must remain independently buildable.

## Architecture boundary

- Android LocalPersonalAI owns its Android UI, runtime integration, and existing `SqliteMemoryStore`.
- RyzhukAssistant owns the optional assistant control plane and shared contracts.
- Offline inference must not depend on a cloud service or require RyzhukAssistant to be running.
- Do not replace Android memory with PocketPal's database or import PocketPal's UI, marketplace, accounts, billing, or unrelated dependency graph.

## Reusable concepts

Prioritize:
1. llama.cpp / GGUF inference and model lifecycle.
2. Streaming, cancellation, and safe process/context cleanup.
3. Device/backend capability detection and model memory estimates.
4. Validated tool-call protocol (only after a deliberate protocol design).
5. Inference timing and telemetry.

Review provenance, license, dependency impact, Android compatibility, and rollback options before reusing any source code. Conceptual inspiration does not imply permission to copy code.

## Preferred Android direction

Keep the Android implementation native Kotlin/Android and use a native llama.cpp binding or compatible Android runtime. Avoid adding React Native and llama.rn solely to reuse PocketPal implementation details.

Keep an abstraction with operations equivalent to load/unload, generate, stream, cancel, and getCapabilities so the implementation can change without rewriting memory, orchestration, tools, or UI.

## .NET control-plane status

The repository has a transport-neutral contract and an `ILocalInferenceEngine` boundary proposed for local inference (2026-11-27 check: neither `LocalInferenceModels.cs` nor `ILocalInferenceEngine` exists in `src/` on main; the names are historical). The llama.cpp CLI adapter is proposed in PR #4 and is **not verified yet**: build/tests and an offline generation smoke test are still required. The adapter currently advertises no GPU offload and rejects tool calls.

Do not merge or describe the runtime as production-ready until CI passes, cancellation/disposal races are addressed, CLI flags are verified against the supported llama.cpp version, and an offline smoke test succeeds.

## Milestones

1. Keep LocalPersonalAI source and its Android build independently maintained.
2. Stabilize the shared inference contract.
3. Validate the .NET llama.cpp adapter with automated tests.
4. Run a small offline GGUF smoke test on Windows.
5. Implement/validate the Android-native adapter separately.
6. Add a tool-call protocol only after its security and validation rules are defined.
7. Connect the optional control plane after standalone offline inference works.

## Safety and rollback

No wholesale PocketPal source import. Keep local inference local by default, avoid silent remote fallback, and preserve existing Android memory behavior.
