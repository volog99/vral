---
paths:
  - "src/**/*.cs"
  - "tests/**/*.cs"
  - "**/*.csproj"
  - "Directory.*.props"
---

# C# rules (loaded only when touching .NET files)
- net10.0, nullable, `TreatWarningsAsErrors`, analyzers latest: zero warnings is part of "done".
- Central package management: versions only in `Directory.Packages.props`.
- Windows-only APIs behind `OperatingSystem.IsWindows()`; keep code and tests portable (CI runs only when the owner starts it by hand, DEC-033: verify locally with `scripts/verify.ps1`).
- Process execution only via the existing `SafeProcessRunner`/`ICommandBroker` (argument arrays, env allowlist, timeouts, output caps). Never `cmd /c`, `powershell -Command` strings or `UseShellExecute=true`.
- Paths from untrusted input go through `PathScope`; logged/returned text through `SecretRedactor` where secrets could appear.
- Every API route stays behind the owner bearer middleware; only `GET /assistant` (static page) is exempt.
- Tests: xUnit, deterministic, fakes for processes/HTTP/clock/filesystem; negative tests for every security gate.
- Reuse existing abstractions (`SafeProcessRunner`, `PathScope`, `SecretRedactor`, `ICommandBroker`, `AssistantDataPaths`); no parallel system.
- Tests: no network, no paid APIs, no real credentials; `SkippableFact` only for genuinely environment-dependent cases; at least one test with production default options.
- Match surrounding style, naming and comment density; English identifiers and comments.
- Small interfaces (METODO1): a module uses another only through its public contract, never its internals; one responsibility per file, split a file when it grows a second one.
- Verify with `scripts/verify.ps1`, never raw verbose `dotnet build/test`.
