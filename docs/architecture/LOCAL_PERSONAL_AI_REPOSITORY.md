# LocalPersonalAI repository boundary

## Canonical repository

The canonical RyzhukAssistant control-plane repository is `volog99/vral` (owner decision 2026-12-01; it supersedes `RyzhukAI/RyzhukAssistant`, which keeps the full earlier history).

## Separation of projects

RyzhukAssistant is the .NET assistant control plane and shared architecture. LocalPersonalAI is a separate Android/Kotlin app/runtime. Keep Android-specific source and build configuration independently buildable; do not mix it with unrelated legacy NosAi/NosAiProject/AutoPlay projects.

## Memory and inference boundaries

- Preserve the existing Android `SqliteMemoryStore`; do not replace it during integration.
- Local/offline inference must work without the .NET control plane or a network connection.
- Shared contracts may define the integration boundary, but the Android implementation should use an Android-native runtime.
- No silent cloud fallback for local inference.

## Current implementation status

The .NET repository contains shared local-inference contracts and a proposed llama.cpp CLI adapter in PR #4. The adapter has not yet passed a documented build/test run and offline smoke test on the target Windows PC. Treat it as unverified until those gates pass.

The Android LocalPersonalAI project remains a separate Kotlin/Android deliverable. Before synchronizing its source into this repository, confirm the intended project structure and build boundaries.
