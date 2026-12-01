# Infrastructure Bootstrap

This document defines the one-time bootstrap required before Ryzhuk Assistant can manage infrastructure.

## Current targets

- Hetzner: `37.27.191.255`
- Hetzner: `65.109.225.114`

Do not assume which server is staging or production until inventory has been collected.

## Bootstrap sequence

1. Install/upgrade the local Ryzhuk Assistant.
2. Generate or import a dedicated SSH key for infrastructure management.
3. Authorize the public key on the intended server account.
4. Record and pin each server host key/fingerprint.
5. Store the private key in the OS-protected credential store or protected local path; never in Git.
6. Create a least-privilege GitHub credential for the repositories the assistant must manage.
7. Store the GitHub credential in the local protected secret store.
8. Create a least-privilege Cloudflare API token limited to the required zone/resources.
9. Store the Cloudflare token in the local protected secret store.
10. Run read-only inventory against both Hetzner targets.
11. Assign environment roles only after inventory.
12. Enable mutating capabilities according to policy.

## Local adapter configuration

Adapters read infrastructure credentials from the protected local credential store. Configure it once with the commands in [infrastructure-credentials.md](./infrastructure-credentials.md).

The store contains:
- GitHub API token
- Cloudflare API token
- SSH username
- SSH private-key path (the private key file itself stays where the user placed it)

On Windows the store is protected with DPAPI for the current Windows user. On Linux/macOS the file is restricted to owner read/write permissions (0600).

## Safety

- GitHub and Cloudflare adapters currently perform authentication preflight only.
- Hetzner SSH currently supports read-only inventory/health operations only.
- Mutating operations are rejected by the adapters until explicit capabilities, approval workflows and verification are implemented.
- SSH requires strict host-key checking.
- No private key or provider secret belongs in the repository.

## Safety rule

Bootstrap does not deploy EasyBook. It only establishes and verifies the control channel.

The first infrastructure operation after bootstrap must be a read-only inventory.
