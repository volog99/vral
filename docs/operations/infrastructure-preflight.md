# Infrastructure preflight

The preflight is the first read-only end-to-end check of the local infrastructure control plane.

## Command

From the repository root:

    dotnet run --project src/Ryzhuk.Assistant.Host -- infra preflight

It checks, through `CapabilityGateway`:

1. GitHub authentication
2. Cloudflare token validity
3. Hetzner server inventory for `37.27.191.255`
4. Hetzner server inventory for `65.109.225.114`

The command exits with:

- `0` when every check succeeds and is verified.
- `2` when one or more checks fail.

## Before the first run

Configure the local protected credential store:

    dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential set github
    dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential set cloudflare
    dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential set ssh-user
    dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential set ssh-key

The SSH key is referenced by path and is not copied into the assistant data directory.

## Safety

The preflight is read-only. It cannot:

- execute arbitrary SSH commands;
- change GitHub repositories;
- deploy software;
- restart a server;
- modify Cloudflare DNS;
- change infrastructure configuration.

All checks are routed through the capability gateway and are written to the local audit ledger.

## Important

The two Hetzner targets are intentionally checked independently. No staging/production role is assigned automatically because one of the servers may already host another project.

After the preflight is green, the next infrastructure block can add controlled inventory/reporting and, separately, explicitly approved write capabilities.

## Git clone hardening

Run `powershell -NoProfile -File scripts/git-harden.ps1` (default `-Check`) to verify that this clone verifies objects on every transfer (`transfer.fsckObjects`, `fetch.fsckObjects`, `receive.fsckObjects`) and that the credential helper does not store tokens in plaintext; `-Apply` sets the missing integrity keys locally only. The credential helper is only reported, never changed: installing or switching to Git Credential Manager is an owner action.
