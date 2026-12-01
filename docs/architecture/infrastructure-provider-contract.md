# Infrastructure Provider Contract

The Infrastructure Control Plane exposes provider-neutral operations.

## Core concepts

### InfrastructureTarget

A named target with:

- provider
- environment
- endpoint
- owner
- credential reference (never the credential value)
- enabled capabilities
- risk policy

Examples:

- `easybook-staging` → Hetzner server
- `easybook-production` → Hetzner server
- `ryzhukai-github` → GitHub
- `ryzhukai-cloudflare` → Cloudflare

### ProviderAdapter

Each adapter implements the same lifecycle:

1. validate target
2. preflight
3. execute
4. verify
5. emit audit result

Adapters never decide authorization themselves. Authorization belongs to the existing Policy/Capability layer.

## Required adapters

### GitHubAdapter

Responsible for GitHub API operations only.

It must support repository state inspection, branches, commits, pull requests, workflow status and controlled workflow dispatch.

### CloudflareAdapter

Responsible for Cloudflare API operations only.

It must support zone and DNS inspection, controlled DNS changes, SSL/proxy configuration inspection and explicitly approved settings changes.

### HetznerSshAdapter

Responsible for SSH operations against approved server fingerprints.

It must support read-only inventory and health checks first. Command execution must use an allowlist and never accept unrestricted shell text from an untrusted model output.

## Result requirements

Every provider operation returns:

- target id
- provider
- operation
- success/failure
- safe summary
- verification result
- correlation id

Secrets, tokens, private keys and sensitive command output must be redacted before entering the normal conversation/audit presentation layer.

## Risk mapping

- G0: read-only inventory/status.
- G1: safe, reversible configuration inspection/optimization.
- G2: reversible staging changes.
- G3: controlled production changes.
- G4: destructive or security-critical changes.

The existing `CapabilityGateway` and `RiskClass` remain authoritative.
