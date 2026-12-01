# Block 5 — Windows Safe Scope

The Windows capability adapters now run inside a central, explicit scope.

## Filesystem

`RYZHUK_ASSISTANT_ALLOWED_PATHS` is a semicolon-separated list of absolute directory roots.

If unset, the default scope is only the assistant data directory.

Every file operation:
- normalizes the path;
- requires the path to stay below an allowed root;
- rejects reparse-point paths;
- fails closed outside the configured scope.

## Process start

`RYZHUK_ASSISTANT_ALLOWED_PROCESSES` is a semicolon-separated allowlist of **absolute executable paths**.

Example: `C:\\Program Files\\Ollama\\ollama.exe;C:\\Windows\\System32\\notepad.exe`

If unset or empty, `process.start` cannot start a process. The same allowlist is checked before `process.stop` by resolving the target PID to its executable path.

## Git

`git.operate` is limited to its existing read-oriented operations and can only use a working directory inside the configured filesystem scope.

## Emergency stop

`CapabilityEmergencyStop` is a singleton checked by `CapabilityGateway` before policy evaluation and adapter execution.

HTTP endpoints:
- `GET /v1/assistant/emergency-stop`
- `POST /v1/assistant/emergency-stop`
- `DELETE /v1/assistant/emergency-stop`

The API is already behind the existing owner bearer-auth middleware.

When active, capability execution fails closed and owner approval cannot bypass the stop.

## Reserved adapters

Screen capture, browser control and mouse/keyboard input are not faked in this block. Their identifiers remain reserved until dedicated Windows adapters can be implemented with bounded targets, explicit permission and tests.

## Security invariant

No capability may expand its own scope. All current and future host-control adapters must execute through the same `CapabilityGateway`.
