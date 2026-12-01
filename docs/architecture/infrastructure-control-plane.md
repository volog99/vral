# Infrastructure Control Plane

## Obiettivo

Ryzhuk Assistant is the local control plane for the owner's infrastructure. The assistant runs on the owner's PC and is the only component that holds the local credentials required to operate the owner's infrastructure.

The first managed providers are:

- **GitHub** — repositories, branches, commits, pull requests, Actions and deployment state.
- **Cloudflare** — DNS, zones, proxy/SSL configuration and related infrastructure state.
- **Hetzner servers** — server inspection and, when explicitly permitted, SSH-based operations.

The design is provider-agnostic: providers are adapters behind stable assistant contracts and never bypass the existing Capability Gateway.

## Trust boundary

```
Owner
  |
  v
Ryzhuk Assistant (local PC)
  |
  +--> Policy / Approval / Audit / Emergency Stop
  |
  +--> GitHub adapter
  |
  +--> Cloudflare adapter
  |
  +--> Hetzner/SSH adapter
          |
          +--> Server A
          +--> Server B
```

Remote AI providers do not receive the owner's server credentials. The local assistant performs provider operations.

## Security model

1. Provider credentials are stored locally using the OS credential store or an equivalent protected secret store.
2. Credentials are never committed to GitHub and never returned through normal assistant output.
3. Read-only infrastructure inspection is a separate capability from mutating operations.
4. Production mutations require explicit approval unless the owner deliberately changes the policy.
5. Dangerous operations (firewall, database destruction, DNS deletion, server deletion/rebuild) are G4/critical and require explicit owner approval.
6. Every operation passes through `CapabilityGateway`, Policy evaluation, and AuditLedger.
7. Emergency Stop blocks provider operations.
8. Provider adapters must not execute arbitrary shell commands unless a dedicated capability explicitly allows that operation.
9. Server identities are pinned/verified; SSH host-key changes are treated as security events.
10. Staging and production are separate logical targets and policy scopes.

## Initial infrastructure inventory

The owner has two Hetzner servers:

- `37.27.191.255`
- `65.109.225.114`

At this stage these addresses are inventory targets only. The assistant must not connect until the owner has completed the one-time local credential/host authorization.

## Provider capabilities

### GitHub

- repository.read
- repository.status
- branch.read
- pull_request.read
- workflow.read
- commit.create (approval depending on target)
- branch.create
- pull_request.create
- workflow.dispatch (approval depending on workflow)
- repository.write (restricted)

### Cloudflare

- zone.read
- dns.read
- dns.upsert
- dns.delete (approval)
- ssl.read
- zone.settings.read
- zone.settings.write (approval)

### Hetzner / SSH

- server.inventory.read
- server.services.read
- server.containers.read
- server.logs.read
- server.files.read (scoped)
- server.command.execute (approval; allowlisted commands only)
- server.deploy.staging
- server.deploy.production (explicit approval)
- server.firewall.write (critical approval)

## Deployment workflow

For EasyBook the intended flow is:

1. GitHub contains the canonical source.
2. Local Assistant validates repository/workflow state.
3. Local Assistant inspects the selected Hetzner staging target.
4. Local Assistant prepares/deploys the staging release through the approved deployment capability.
5. Cloudflare manages the public DNS/proxy layer.
6. Local Assistant verifies DNS, HTTPS and application health.
7. Only after staging verification can a production deployment be proposed.
8. Production deployment remains a separate approval boundary.

## One-time setup

The user should only have to authorize the infrastructure once. The setup component will:

- register the two server fingerprints;
- store SSH credentials locally;
- register GitHub credentials/token with minimum required scopes;
- register Cloudflare API credentials with minimum required scopes;
- create named infrastructure targets such as `easybook-staging` and `easybook-production`;
- persist policies and approvals locally.

No private key or provider secret belongs in the repository.

## Failure handling

Provider errors are normalized into assistant-level results. A failed operation must be auditable and must not silently retry destructive actions.

Deploy operations must be idempotent where possible and must support dry-run/read-only preflight checks.

## Future Ryzhuk OS integration

Ryzhuk OS may request infrastructure missions from the local assistant, but the local assistant remains the authority for credentials and local safety policy. Ryzhuk OS cannot bypass the local Policy/Approval/Audit layer.
