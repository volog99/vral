# Ryzhuk Assistant — Architecture Baseline

Ryzhuk Assistant is an independent local application. Ryzhuk OS is an optional integration, never a runtime dependency.

## Runtime modes
- Standalone: Assistant Host + local API + control panel + local tools.
- Integrated: the same Assistant Core is exposed through the Ryzhuk OS assistant panel and can additionally use the Ryzhuk OS integration adapter.

There is one assistant state and one policy/permission system in both modes.

## Boundaries
- Assistant Core owns reasoning, memory, personality, self-awareness, self-development, model management, tool management and policy.
- Assistant API is the local control surface shared by the standalone panel and integrations.
- Tool/Capability layer exposes PC, applications, filesystem, terminal, browser, Git, screen, input and future capabilities.
- Ryzhuk OS adapter is optional and must degrade to disconnected/offline status without blocking the assistant.
- No fundamental assistant feature may require Ryzhuk OS.
- Ryzhuk OS-specific functionality stays behind an integration boundary.

## Control flow
User/AI request -> Assistant Core -> Policy/Permission Gate -> Capability/Tool -> result -> audit/event bus.

If Ryzhuk OS is available, the adapter is another capability/integration endpoint, not the parent process of the assistant.

## UI
The first standalone UI is intentionally simple. Functionality has priority over visual polish. It consumes the local Assistant API and is also the reference contract for the Ryzhuk OS embedded panel.
