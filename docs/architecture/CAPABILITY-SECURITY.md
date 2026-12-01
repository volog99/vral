# Capability and Permission Boundary

Every PC-control operation must enter through CapabilityGateway. Capabilities are identified by stable IDs and carry a risk classification.

## Risk levels
- Safe: read-only, low-impact operations.
- Normal: reversible user-facing operations.
- Sensitive: operations affecting applications, files or system state.
- Critical: destructive, security-sensitive or broad-control operations.

The initial policy denies direct execution for Critical capabilities and requires explicit approval for capabilities marked accordingly. Future policy providers must preserve the gateway boundary.

## Ryzhuk OS
Ryzhuk OS may expose its own capabilities through an adapter, but must not bypass this policy boundary. Standalone mode uses the same gateway.

## Next implementation step
Bind concrete Windows capabilities (system status, filesystem, process control, terminal, browser, input and screen) through adapters, then add audit events and persistent permission configuration.
