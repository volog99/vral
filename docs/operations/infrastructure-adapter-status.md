# Infrastructure Adapter Status

Implemented on `main`.

## GitHub adapter

Implemented:
- authenticated API preflight
- explicit read-only boundary
- timeout
- normalized operation result

Not yet enabled:
- repository writes
- branch/PR creation
- workflow dispatch

## Cloudflare adapter

Implemented:
- API token verification preflight
- explicit read-only boundary
- timeout
- normalized operation result

Not yet enabled:
- DNS writes
- SSL/settings writes
- destructive zone operations

## Hetzner SSH adapter

Implemented:
- read-only inventory
- uptime
- disk
- memory
- Docker container status
- SSH host-key checking
- command allowlist
- normalized operation result

Not yet enabled:
- arbitrary shell
- package installation
- service mutation
- deploy
- firewall mutation

## Security invariant

No adapter bypasses the existing CapabilityGateway. The adapter layer is an execution boundary, not an authorization layer.


## Capability Gateway integration

The read-only adapters are now exposed through the assistant's capability plane via
`infrastructure.read`. Requests are routed through Policy, Audit, and Emergency Stop
before reaching GitHub, Cloudflare, or Hetzner SSH adapters.

Allowlisted operations:
- `github.auth.verify`
- `cloudflare.token.verify`
- `server.inventory.read`
- `server.health.read`
- `server.disk.read`
- `server.memory.read`
- `server.containers.read`

No write, restart, deploy, DNS mutation, repository mutation, or arbitrary SSH command is
reachable through this capability.
