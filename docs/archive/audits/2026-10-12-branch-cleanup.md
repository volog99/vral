# Branch cleanup audit — 2026-10-13

## Goal
Keep `main` as the only normal development line. Preserve unique work until it has been inspected and integrated safely. Branch deletion is an administrative cleanup step, not a substitute for reviewing code.

## Current verified status

- `main` remains the canonical branch.
- PR [#4 — Add local llama.cpp GGUF inference runtime](https://github.com/RyzhukAI/RyzhukAssistant/pull/4) is still **open and draft**, not merged. GitHub currently reports it as mergeable, but that is not a substitute for passing CI and runtime validation.
- The PR head is `85cd8f7bd7f22d9587fac9cae57d1d5496bf6ba8`.
- The associated `quality` run #285 and `LocalPersonalAI Android` run #105 both report failure. The job API confirms the Windows and Ubuntu quality jobs failed, but the connected log endpoint returned `BlobNotFound`; root causes are still unknown. No successful rerun has been verified.
- PR #4 itself explicitly states that build/test and an offline GGUF smoke test on the user's Windows PC have not yet been performed.

## Divergent branch review

### `feature/local-llama-cpp-runtime`
- Contains an older `LlamaCppProcessInferenceEngine` implementation and a more detailed Windows setup/smoke-test checklist in `docs/LOCAL_LLAMA_CPP_RUNTIME.md`.
- Its `UnavailableLocalInferenceEngine.cs` is a fail-closed placeholder: it does not fabricate model output and does not fall back to a remote provider.
- That placeholder file is absent from `main` and is not among the five files in PR #4. It is not a replacement for the actual llama.cpp runtime; do not copy it over the real adapter.
- The alternate documentation is useful as a validation checklist, but its runtime code is not automatically safer than the PR version. Keep the branch until the unique changes have been fully reviewed.

### `feature/assistant-independent-control-plane` and `feature/pocketpal-local-inference`
- These branches contain overlapping PocketPal/local-personal-AI documentation, model contracts, dependency-injection changes, and the unavailable-engine placeholder.
- Related project-boundary documentation has already been recovered onto `main` in:
  - [Local AI / PocketPal integration](../../architecture/LOCAL_AI_POCKETPAL_INTEGRATION.md)
  - [LocalPersonalAI repository boundaries](../../architecture/LOCAL_PERSONAL_AI_REPOSITORY.md)
- Do not merge either old branch wholesale; compare any remaining unique implementation against the current mainline before considering it.

## Merge gate for PR #4

1. Resolve the model/process concurrency race: `_model` is currently read before acquiring `_gate`.
2. Make cancellation distinguish intentional process termination from a genuine CLI failure where practical.
3. Make disposal coordinate with active inference rather than disposing the semaphore while it may be in use.
4. Verify the CLI flags against a pinned/supported llama.cpp release.
5. Get both required CI workflows green and record a real Windows offline GGUF smoke test, including cancellation.
6. Only then reconsider removing draft status or merging.

## Branch cleanup

Previous comparisons identified behind-only candidates, but those comparisons were based on an older main commit. Re-run comparisons against current `main` before deleting anything; in particular, preserve the backup branch unless its retention is explicitly confirmed. No branch has been deleted or merged as part of this audit.

## Tool limitation
The connected GitHub tools available in this session do not expose a branch-delete operation. Branch deletion must be done through GitHub's branch page or another authorized Git client. No branch was merged or deleted by this audit.
