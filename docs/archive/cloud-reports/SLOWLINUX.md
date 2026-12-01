# SLOWLINUX — Slow tests on Linux (read-only measurement, 2026-10-24)

Base: origin/main dc28d6e. Build PASS (0 warnings). `verify.ps1 -Stage test -NoRestore -Filter "Category=Slow"`, one run, 1023 s (the filter works; no split needed).
Result (as the runner counts it, Slow filter only): total 2284, passed 2197, failed 0, skipped 87.

## Failing classes
None. No Slow test failed on Linux, so there are no LINUX-BUG or WINDOWS-ONLY failures to list. A single run: flakiness not assessed.

## Classes that skip themselves on this container (87 skips, approx. per class)
- WINDOWS-ONLY, needs Windows PowerShell (`Skip.IfNot(IsWindows...)`):
  - Tray.Use1aScriptsTests (28)
- WINDOWS-ONLY, needs junctions, hard links, UNC/device paths or Windows file semantics:
  - CodingTasks.CloneTreeScannerTests (12)
  - CodingTasks.CodingTaskLifecycleAncestorsAuditTests (3)
  - CodingTasks.CodingTaskLifecycleChecksTests (2: junction, hard link)
  - Capabilities.CapabilityScopeFilesReadJunctionTests (1)
  - RepositorySelfInspectionTests (7, incl. UNC/device-form gate)
  - Security.GitPathScopeNegationTests (~8, Windows-style .git variants)
  - SafeProcessRunnerStdinTests (3)
  - TranscriptActivityCollectorTests (2)
- ENV, no Docker engine in the container (`Skip.IfNot(DockerAvailability...)`):
  - Broker.DockerSandboxIntegrationTests (4)
  - Broker.SandboxVolumesDockerIntegrationTests (2)
  - Broker.SandboxServicesDockerIntegrationTests (1)
- Not classified (skip reason not read):
  - MissionIntegrationTests (13)
  - Missions.MissionToolsContextIntegrationTests (1)
  - MissionWorktreeIntegrationTests (1)

## Conclusion for the owner
Everything that runs on Linux passes. The only Slow tests that need Windows are the ~66 self-skipping ones above (PowerShell scripts, junctions/hard links, path forms). Docker tests need a Docker engine, not Windows. Group counts are taken from the runner's skip lines; the Windows/ENV tags come from the skip messages and code I grepped, not from reading every test. Known from the runbook, not seen here: ClaudeCodeExecutablePinTests.Pin_HeldHandle_BlocksConcurrentWrite was reported failing on Linux earlier, but it passed in this run.
No source or test file changed. Log: /tmp/ryzhuk-verify-20261024-151846.log (container-local).
