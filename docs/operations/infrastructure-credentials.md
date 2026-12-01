# Infrastructure credentials bootstrap

The local assistant is the security/control boundary for GitHub, Cloudflare and Hetzner read-only infrastructure checks.

## First-time setup on the user's PC

From the repository root:

    dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential status
    dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential set github
    dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential set cloudflare
    dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential set ssh-user
    dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential set ssh-key

- GitHub and Cloudflare tokens are entered without echoing them to the console.
- SSH configuration stores only the SSH username and private-key **path**; the private key itself is never copied into the assistant data directory.
- On Windows, the credential file is protected with DPAPI using the current Windows user.
- On Linux/macOS, the fallback is a user-readable/user-writable file (0600); this is access control, not encryption at rest.
- Credentials are stored under the normal assistant data root and are excluded from Git.
- `status` reports only whether a credential exists, never its value.

## Remove a credential

    dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential remove github
    dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential remove cloudflare
    dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential remove ssh-user
    dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential remove ssh-key

## Security boundary

Infrastructure access currently exposes only read-only operations through `infrastructure.read`.

No credential command grants:
- arbitrary SSH commands
- repository writes
- deployments
- server restarts
- Cloudflare DNS mutations

Those operations must be added later as separate capabilities with explicit risk, policy and approval handling.

## Migration from the temporary environment-variable bridge

The previous bootstrap bridge used:
- `RYZHUK_GITHUB_TOKEN`
- `RYZHUK_CLOUDFLARE_API_TOKEN`
- `RYZHUK_SSH_USER`
- `RYZHUK_SSH_PRIVATE_KEY_PATH`

The adapters no longer read these variables. Configure the protected local store instead.