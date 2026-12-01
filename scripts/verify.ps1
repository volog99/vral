<#
.SYNOPSIS
  Compact restore/build/test gate for Ryzhuk Assistant (token-efficient output).

.DESCRIPTION
  Runs the same gate as CI (Release, warnings = errors) but prints only unique
  diagnostics, failed tests and one summary line per stage. The full log is kept
  in a temp file whose path is printed at the end. Exit code 0 = all stages green.

  Runs of the stages 'all' and 'test' take a machine-wide lock BEFORE the restore/build (PROC-AUTO1-A: a second gate that rebuilt the
  binaries under a running test run caused MSB3021 file locks and red OrphanProcessTests), so only ONE gate executes at a time across
  all worktrees; the others print one "WAIT verify lock held by pid N" line and poll, up to -LockTimeoutMinutes (exit 1 on timeout).
  The lock is held until after the test run and the build-server shutdown. 'build' and 'fast' do not take the lock but, while a gate
  holds it, print "WAIT gate running on this machine (pid N)" and wait up to -LockTimeoutMinutes (exit 1 "GATE WAIT TIMEOUT") before
  building/testing; -NoWaitGate skips that wait (owner/diagnosis only; it never skips the lock of 'all'/'test').
  Self-test seam, only with RYZHUK_SELFTEST=1: RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS (0..3600, replaces -LockTimeoutMinutes; anything else exits 2).
  -Changed (with -Stage fast, iteration only): runs just the test classes selected by scripts/select-tests.ps1 for the files changed vs -ImpactBase and prints "FAST CHANGED: <n> classes",
  "FAST CHANGED: 0 classes (<why>)" (skip) or "FAST CHANGED: fallback full (<why>)"; a path of the security list (scripts/pick-reviewer.ps1), or any failure of that check, falls back to the whole fast tier BEFORE the selector runs.
  Every test run writes a trx file to %TEMP% and prints its 10 slowest tests.

  Build slots (PROC1127D): the stages 'build', 'fast' and 'test' (never 'all', 'lint', 'impact', 'sbom', never with -ShowFilter) take one of N machine-wide
  slots before restore/build/test, so a 4-core machine does not compile with seven agents at once. A slot is the file ryzhuk-build-slot-<k>.txt (k = 1..N,
  "pid|time|root") in the temp folder, created with FileMode.CreateNew and removed at every exit (only if it still names our pid). N = -BuildSlots (1..64);
  default 0 = RYZHUK_VERIFY_BUILD_SLOTS (1..64) when set, else max(1, floor(logical cores / 2)). A value outside 1..64 prints "BUILD SLOTS INVALID: ..." and exits 2
  with nothing started. Order: 'build'/'fast' wait for an idle gate, then take a slot; 'test' takes the free-RAM wait, the gate lock, then the slot.
  All slots busy: one line "WAIT build slot (n/N busy)", retry every 500 ms up to the lock timeout, then "BUILD SLOT TIMEOUT" (exit 1, no dotnet started).
  A slot whose pid is not a live process is stale and reused; an unreadable or malformed slot file counts as busy (fail closed). No process is ever stopped.

  Free-RAM wait (GATERAM1): before the test lock of 'all' and 'test' (never 'build', 'fast', 'lint', 'impact') the free physical RAM
  (CIM Win32_OperatingSystem.FreePhysicalMemory) must be >= -MinFreeRamMB (default 3000). Below it the gate prints
  "WAIT ram free <n> MB < <min> MB" (at most once a minute), polls every 15 s and waits up to -RamTimeoutMinutes (default 20). verify itself never
  kills or suspends; once per run (GATERAM2B), at the first low reading and never for -CheckRamOnly, it asks the RAM bot
  `python -I <user profile>\.claude\tools\sessions\ram_trim.py --apply --need <min>` (90 s cap; on timeout only that child tree is stopped)
  to free RAM within the PROCESSO §10 closed list: one line "RAM FREE TRY ram_trim --need <min> exit <code>" or "RAM FREE SKIPPED: <reason>",
  then the same wait; the bot never decides the result. Seams (RYZHUK_SELFTEST=1 only): RYZHUK_VERIFY_RAMTRIM (stub under %TEMP%; the real
  tool never runs in a self-test), RYZHUK_VERIFY_RAMTRIM_TIMEOUT_SECONDS (1..90). Exit codes of this check: 3 = "RAM TIMEOUT free <n> MB" (RAM, not a test failure; no test was started),
  4 = "RAM UNREADABLE" (free RAM cannot be read: fail closed). -SkipRamCheck (owner only) skips the whole check, wait included.
  -CheckRamOnly runs just this check for stage all/test and exits 0 ("RAM OK free <n> MB") without building or testing.
  A -SkipIfGated skip or a GATE REFUSED exits before any RAM wait. Exit codes of verify.ps1: 0 ok, 1 failure, 2 refused/usage, 3 RAM timeout, 4 RAM unreadable, 5 machine busy, 6 stale binaries (tests not run; run -Stage build first).
  Self-test seam: only with RYZHUK_SELFTEST=1 the variables RYZHUK_VERIFY_FREERAM_MB (fake value, or "error"), RYZHUK_VERIFY_FREERAM_SEQ
  (comma list, one value per poll, the last one repeats) and RYZHUK_VERIFY_RAM_POLL_SECONDS (0..15) are read; otherwise they are ignored.
  A fake value that is not 1..9 decimal digits counts as unreadable.

  Staged tests (GATERAM2): for 'all' and 'test' the free RAM is read again after the build ('test': after the lock). Below -StageBelowMB
  (default 2500; 0 = never stage) or unreadable (fail safe: less RAM), one line "STAGED tests: free <n> MB < <min> MB, passes Category!=Slow
  then Category=Slow" (or "free unreadable") and the tests run as two dotnet test passes under the same lock, each with the effective filter
  AND its category term, its own trx and its own flaky retry. Green only if both passes are green with a readable summary; the second pass
  is not run when the first fails ("pass 2 Category=Slow not run"); one TEST PASS / TEST FAIL line, last-gate.json counts are the sums.

  Idle requirement (PROC2): with -RequireIdle a gate of stage 'all'/'test' refuses to start (exit 5, nothing built, no wait) while the machine is busy,
  one line per reason: "WAIT idle: <reason> held by <who>". Reasons: another verify run holds the test lock (non blocking probe; who = pid),
  another task is in state `lanciata` in <USERPROFILE>\.claude\tools\sessions\STATO.json (who = task id; the current task, matched by worktree
  folder / branch, never counts; an unreadable file prints "IDLE UNKNOWN" and counts as not busy), free RAM < -MinFreeRamMB (no waiting; honours
  -SkipRamCheck; unreadable RAM = busy, fail closed). Idle prints "IDLE ok". -CheckIdleOnly runs just this check (also without -RequireIdle) and
  exits 0 (idle) / 5 (busy). Without either switch nothing changes. Exit 5 = machine busy (not a test failure). Exits of this check come after
  a GATE SKIP / GATE REFUSED (those cost nothing). Seams, only with RYZHUK_SELFTEST=1: RYZHUK_VERIFY_ACTIVE_TASKS (comma list of task ids),
  RYZHUK_VERIFY_STATO_DIR (dir holding a fake STATO.json), RYZHUK_VERIFY_LOCK_NAME (private mutex + holder file name), plus the RAM seams.

  Stale binaries guard (GATESTALE1): stages 'test' and 'fast' (not -ShowFilter; with or without -NoRestore, they never build and always pass --no-build), after the gate wait ('fast') or the test lock ('test')
  and before any dotnet test, compare per project of the test project's ProjectReference closure its inputs (every *.cs outside bin/obj, the csproj,
  the EmbeddedResource files, Directory.Build.props / Directory.Packages.props) with that project's DLL in the test output dir
  (tests/Ryzhuk.Assistant.Tests/bin/Release/<tfm>/). Any input newer than its DLL, or a missing DLL: one line "STALE BINARIES: <n> source file(s) newer
  than the test assembly (newest: <path>); run -Stage build first", lock released, exit 6, no test run and no last-gate.json record (nothing was tested).
  Plain .json / CopyToOutputDirectory files are not inputs (they never rewrite a DLL). Pass: "STALE CHECK OK (<projects> projects, <files> files, <ms> ms)".
  -AllowStale (diagnosis only) skips the check and prints "STALE CHECK SKIPPED (-AllowStale, diagnosis only)". Self-test seam, only with RYZHUK_SELFTEST=1:
  RYZHUK_VERIFY_STALE_ROOT=<existing dir under the temp dir> runs the check on that tree and exits at once (0 ok/skipped, 6 stale, 2 invalid dir); no dotnet.

  last-gate.json (PROC2): every normal exit of a run that built or tested (stage all/build/test/fast, pass or fail; not -ShowFilter, -CheckRamOnly,
  -CheckIdleOnly, GATE SKIP/REFUSED, lint/impact, and the sbom stage, which never touches the record, SBOM2) writes <git-common-dir>/last-gate.json atomically (temp file + replace): tree (HEAD^{tree}), head,
  stage, result pass|fail, passed, failed (int or null), seconds, log, timestamp (ISO, UTC), plus filter and clean (false = uncommitted changes, so
  `tree` is not what was tested). A write failure never changes the exit code.

  Flaky tests (PROCESSO §5, F4): if a test run fails and EVERY failed test is registered in docs/process/FLAKY.txt (one xUnit
  class or class.method, EXACT (a namespace prefix never covers), per line as `<name> # expires: YYYY-MM-DD`; a past date (UTC) drops the entry and prints `FLAKY EXPIRED <name>`; `#` comments; UTF-8, max 64 KB) exactly those tests are rerun ONCE under the same lock.
  Pass on rerun: `TEST PASS (flaky retried: <names>)` and a `FLAKY <name>` line in the log. Anything else (unregistered or security-area
  test, odd test name, unreadable registry or trx, retry trx not all Passed or with other names, build failure, -Coverage, failed rerun) is a plain TEST FAIL, exit 1. Never more than one rerun.

  A full gate (stage 'all', no -Filter) that passes on a clean working tree records `git rev-parse HEAD^{tree}` in
  <git-common-dir>/ryzhuk-gated-trees (last 50). With -SkipIfGated the same clean tree is not gated again.

.EXAMPLE
  pwsh -File scripts/verify.ps1                 # restore + build + test
  pwsh -File scripts/verify.ps1 -Stage build    # build only
  pwsh -File scripts/verify.ps1 -Stage fast -NoRestore   # tests with Category!=Slow only; no build, no lock (run -Stage build first)
  pwsh -File scripts/verify.ps1 -Stage fast -NoRestore -Changed   # iteration only: fast tier restricted to the test classes that mention changed types (scripts/select-tests.ps1; FULL when unsure)
  pwsh -File scripts/verify.ps1 -Stage fast -NoRestore -Coverage   # whole fast tier with coverlet, then scripts/coverage-gate.ps1: added src lines vs main must reach scripts/coverage-threshold.txt (ratchet, never lowered); not with -Filter/-Changed
  pwsh -File scripts/verify.ps1                 # a second full gate on a clean tree that already passed one is REFUSED (exit 2, shows the per-branch count); -Force overrides
  pwsh -File scripts/verify.ps1 -SkipIfGated    # exit 0 at once if this clean tree (or one differing only in docs/, .claude/agents|skills|commands/, root *.md) passed a full gate
  pwsh -File scripts/verify.ps1 -Filter "FullyQualifiedName~EventBus"
  pwsh -File scripts/verify.ps1 -Stage test -NoLint -ShowFilter   # print the effective xUnit filter and exit 0 (no tests run)
  # Never run by any gate, fast tier or -Filter: Category=Eval (golden cases) and the intentionally RED classes under tests/Ryzhuk.Assistant.Tests/AuditRed/
  # (audit findings awaiting fixes, CLOUD-C3; term FullyQualifiedName!~.AuditRed. = the namespace segment, so a class like AuditRedirectTests is NOT excluded).
  # Only an explicit -Filter containing Category=Eval / the namespace or class term AuditRed (AuditRed, AuditRedCore...; not AuditRedirect) runs them.
  pwsh -File scripts/verify.ps1 -Stage sbom     # only scripts/sbom.ps1 (CycloneDX bom.json in artifacts/sbom); stage 'all' runs it last, after green tests
  pwsh -File scripts/verify.ps1 -Stage lint     # only scripts/lint-tests.ps1 (raw audit-count assertions); the other stages run it first unless -NoLint

  After a test stage one tab-separated line (ISO time, stage, wall minutes, passed, failed, 10 slowest, -Filter value) is appended to
  %LOCALAPPDATA%\RyzhukAssistant-dev\gate-times.tsv (never the product data dir; a write failure never fails the gate),
  and `dotnet build-server shutdown` stops the MSBuild/Roslyn servers the run left behind.
  NOTE: build-server shutdown is machine-wide: it also stops the compiler servers of a concurrent build in another worktree or the IDE.
#>
param(
    [ValidateSet('all', 'build', 'test', 'fast', 'lint', 'impact', 'sbom')]
    [string]$Stage = 'all',
    [string]$Filter,
    [switch]$NoRestore,
    [switch]$NoLint,
    [string]$ImpactBase = 'main',
    [int]$MaxLines = 80,
    [int]$LockTimeoutMinutes = 60,
    [switch]$SkipIfGated,
    [switch]$Force,
    [switch]$Changed,
    [switch]$Coverage,
    [switch]$ShowFilter,
    [ValidateRange(1, 1048576)]
    [int]$MinFreeRamMB = 3000,
    [ValidateRange(0, 1440)]
    [int]$RamTimeoutMinutes = 20,
    [ValidateRange(0, 1048576)]
    [int]$StageBelowMB = 2500,
    [switch]$SkipRamCheck,
    [switch]$CheckRamOnly,
    [switch]$RequireIdle,
    [switch]$CheckIdleOnly,
    [switch]$NoWaitGate,
    [int]$BuildSlots = 0,
    [switch]$AllowStale
)

$ErrorActionPreference = 'Stop'
$scriptStart = [DateTime]::UtcNow
$root = Split-Path $PSScriptRoot -Parent
$solution = Join-Path $root 'Ryzhuk.Assistant.sln'
$log = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-verify-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date))
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'

# ---- RAMCUT1 low-RAM block (DEC-RAMCUT1): restore/build use 2 MSBuild nodes instead of one per project (8 x ~70-100 MB, ~840 MB
# of node RAM measured; 2 nodes ~290 MB) at ~+0.3 min build wall time. No test or check is dropped. RYZHUK_VERIFY_LOWRAM=0 disables it;
# RYZHUK_VERIFY_MAXCPU=<n> sets the node count (0 = MSBuild default). Not changed (measured, no peak gain): DOTNET_gcServer/GCConserveMemory,
# xunit maxParallelThreads (3/2/4 gave no lower test peak and +35..+120% wall time). VBCSCompiler is a machine-wide shared server: untouched.
$buildNodeArgs = @()
if ($env:RYZHUK_VERIFY_LOWRAM -ne '0') {
    $maxCpu = 2
    if ($env:RYZHUK_VERIFY_MAXCPU -match '^\d{1,2}$') { $maxCpu = [int]$env:RYZHUK_VERIFY_MAXCPU }
    if ($maxCpu -gt 0) { $buildNodeArgs = @("-maxcpucount:$maxCpu") }
}
# ---- end RAMCUT1 block

function Invoke-Dotnet([string]$name, [string[]]$arguments) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $ErrorActionPreference = 'Continue'  # native stderr lines must not become terminating errors on PS 5.1
    $output = & dotnet @arguments 2>&1 | ForEach-Object { "$_" }
    $code = $LASTEXITCODE
    $sw.Stop()
    Add-Content -Path $log -Value "===== $name (exit $code)", $output
    return [pscustomobject]@{ Name = $name; Code = $code; Output = $output; Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1) }
}

function Write-Capped([string[]]$lines) {
    $lines | Select-Object -First $MaxLines | ForEach-Object { Write-Output $_ }
    if ($lines.Count -gt $MaxLines) { Write-Output "... $($lines.Count - $MaxLines) more lines in $log" }
}

# ---- GATERAM1 free-RAM wait: a full test run (~0.5-1 GB testhost + hosts) was killed three times on a machine with ~2.7 GB free.
# The seam variables are honoured ONLY with RYZHUK_SELFTEST=1 (see the header); the wait never kills or suspends any process.
$ramSelftest = ($env:RYZHUK_SELFTEST -eq '1')
$script:ramFakeSeq = $null
if ($ramSelftest -and $env:RYZHUK_VERIFY_FREERAM_SEQ) {
    $script:ramFakeSeq = New-Object System.Collections.Generic.Queue[string]
    foreach ($e in ($env:RYZHUK_VERIFY_FREERAM_SEQ -split ',')) { $script:ramFakeSeq.Enqueue($e) }
}
$script:ramFakeLast = $null

# Strict whole-MB value (1..9 digits) or $null = unreadable.
function ConvertTo-RamMB([string]$text) {
    $t = "$text".Trim()
    if ($t -notmatch '^\d{1,9}$') { return $null }
    return [long]$t
}

# Free physical RAM in MB, or $null when it cannot be read (the caller fails closed).
function Get-FreeRamMB {
    if ($ramSelftest) {
        if ($script:ramFakeSeq) {
            if ($script:ramFakeSeq.Count -gt 0) { $script:ramFakeLast = $script:ramFakeSeq.Dequeue() }
            return (ConvertTo-RamMB $script:ramFakeLast)
        }
        if ($env:RYZHUK_VERIFY_FREERAM_MB) { return (ConvertTo-RamMB $env:RYZHUK_VERIFY_FREERAM_MB) }
    }
    # LINUXRAM1: off Windows (cloud/Linux) read MemAvailable from /proc/meminfo (kB); the fake path is a RYZHUK_SELFTEST=1 seam only.
    if (-not $IsWindows -and $PSVersionTable.PSEdition -eq 'Core') {
        $mi = '/proc/meminfo'
        if ($ramSelftest -and $env:RYZHUK_VERIFY_MEMINFO_PATH) { $mi = $env:RYZHUK_VERIFY_MEMINFO_PATH }
        try {
            $line = @(Get-Content -LiteralPath $mi -ErrorAction Stop | Where-Object { $_ -match '^MemAvailable:' })
            if ($line.Count -ne 1 -or $line[0] -notmatch '^MemAvailable:\s+(\d{1,12})\s+kB\s*$') { return $null }
            $kb = [long]$Matches[1]
            if ($kb -le 0) { return $null }
            return [long][math]::Floor($kb / 1024)
        }
        catch { return $null }
    }
    try {
        $os = Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop
        $kb = [long]$os.FreePhysicalMemory
        if ($kb -le 0) { return $null }
        return [long][math]::Floor($kb / 1024)
    }
    catch { return $null }
}

# ---- GATERAM2B: once per run the wait asks the RAM bot to free RAM (RAMBOT1 `ram_trim.py --apply --need <min>`: exit 0 only when reached;
# it closes only inside the closed list of PROCESSO §10 and spares lock holders, its ancestors and running work). verify itself never kills
# or suspends anything except, on timeout, the process tree it started for the bot. Tool path = HARDEN1 rule of close-task.ps1: no
# parameter names it; <known-folder user profile>\.claude\tools\sessions\ram_trim.py, an existing file, no reparse component, outside the
# repository and its git dir. Seam RYZHUK_VERIFY_RAMTRIM (stub path) only with RYZHUK_SELFTEST=1 and under %TEMP%; under RYZHUK_SELFTEST=1
# the trusted tool is never run. Returns @{ Path; Skip } (Skip = reason; Path empty then).
function Resolve-RamTrimTool([string]$repoRoot) {
    $hasReparse = {
        param([string]$full)
        $cur = $full.Substring(0, 3)
        foreach ($seg in $full.Substring(3).Split([char[]]@('\', '/'), [StringSplitOptions]::RemoveEmptyEntries)) {
            $cur = Join-Path $cur $seg
            try { $attr = [IO.File]::GetAttributes($cur) } catch { return $false }
            if (($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $true }
        }
        return $false
    }
    $under = { param([string]$p, [string]$r) ($p.TrimEnd('\', '/') + '\').StartsWith($r.TrimEnd('\', '/') + '\', [StringComparison]::OrdinalIgnoreCase) }
    $selftest = ($env:RYZHUK_SELFTEST -ceq '1')
    if ($selftest) {
        $v = "$env:RYZHUK_VERIFY_RAMTRIM"
        if (-not $v) { return @{ Path = ''; Skip = 'self-test run without RYZHUK_VERIFY_RAMTRIM (the real tool is never run under RYZHUK_SELFTEST=1)' } }
    }
    else {
        try { $up = [Environment]::GetFolderPath('UserProfile') } catch { $up = '' }
        if (-not $up -or $up -cnotmatch '\A[A-Za-z]:[\\/]') { return @{ Path = ''; Skip = 'trusted tools dir unknown' } }
        $v = Join-Path $up '.claude\tools\sessions\ram_trim.py'
    }
    if ($v.IndexOf([char]0) -ge 0 -or $v -cnotmatch '\A[A-Za-z]:[\\/]') { return @{ Path = ''; Skip = 'tool path refused: not a rooted drive-letter path' } }
    if (@($v.Split([char[]]@('\', '/')) | Where-Object { $_ -ceq '..' }).Count -gt 0) { return @{ Path = ''; Skip = 'tool path refused: .. segment' } }
    if ($v -match '~\d') { return @{ Path = ''; Skip = 'tool path refused: 8.3 short-name segment' } }
    try { $full = [IO.Path]::GetFullPath($v); $exists = Test-Path -LiteralPath $full } catch { return @{ Path = ''; Skip = 'tool path refused: invalid path' } }
    if (-not $exists) { return @{ Path = ''; Skip = 'tool missing' } }
    if (& $hasReparse $full) { return @{ Path = ''; Skip = 'tool path refused: junction, symlink or other reparse point' } }
    if (Test-Path -LiteralPath $full -PathType Container) { return @{ Path = ''; Skip = 'tool path refused: a directory, not a file' } }
    if ((Split-Path -Leaf $full) -ine 'ram_trim.py') { return @{ Path = ''; Skip = 'tool path refused: leaf is not ram_trim.py' } }
    $ErrorActionPreference = 'Continue'
    $common = @(& git -C $repoRoot rev-parse --path-format=absolute --git-common-dir 2>$null)
    if ($LASTEXITCODE -ne 0 -or $common.Count -lt 1 -or "$($common[0])".Trim() -cnotmatch '\A[A-Za-z]:[\\/]') { return @{ Path = ''; Skip = 'repository git dir unknown (fail closed)' } }
    $commonFull = [IO.Path]::GetFullPath("$($common[0])".Trim())
    $roots = @($repoRoot, $commonFull)
    if ((Split-Path -Leaf $commonFull.TrimEnd('\', '/')) -ieq '.git') { $roots += (Split-Path $commonFull.TrimEnd('\', '/') -Parent) }   # the main checkout
    foreach ($r in $roots) {
        if ($r -and (& $under $full ([IO.Path]::GetFullPath($r)))) { return @{ Path = ''; Skip = 'tool path refused: inside the repository or its git dir' } }
    }
    if ($selftest) {
        $t = "$env:TEMP"
        if (-not $t -or $t -cnotmatch '\A[A-Za-z]:[\\/]') { return @{ Path = ''; Skip = 'tool path refused: self-test seam outside %TEMP%' } }
        $tf = [IO.Path]::GetFullPath($t)
        if ((& $hasReparse $tf) -or -not (& $under $full $tf)) { return @{ Path = ''; Skip = 'tool path refused: self-test seam outside %TEMP%' } }
    }
    return @{ Path = $full; Skip = '' }
}

# One quoted Windows command-line argument (CommandLineToArgvW rules): the argument array stays an array, never a command string.
function ConvertTo-WinArg([string]$a) {
    if ($a -and $a -notmatch '[\s"]') { return $a }
    return '"' + (($a -replace '(\\*)"', '$1$1\"') -replace '(\\+)$', '$1$1') + '"'
}

$script:ramTrimTried = $false
function Invoke-RamTrimOnce {
    if ($script:ramTrimTried) { return }
    $script:ramTrimTried = $true
    $need = $MinFreeRamMB
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { Write-Host 'RAM FREE SKIPPED: not Windows'; return }
    $tool = Resolve-RamTrimTool $root
    if ($tool.Skip) { Write-Host "RAM FREE SKIPPED: $($tool.Skip)"; return }
    $py = @(Get-Command python -CommandType Application -ErrorAction SilentlyContinue | Where-Object { $_.Source -match '\A[A-Za-z]:[\\/]' } | Select-Object -First 1)
    if ($py.Count -eq 0) { Write-Host 'RAM FREE SKIPPED: python missing'; return }
    $timeout = 90
    $ts = "$env:RYZHUK_VERIFY_RAMTRIM_TIMEOUT_SECONDS"
    if ($ramSelftest -and $ts -match '^\d{1,2}$' -and [int]$ts -ge 1 -and [int]$ts -le 90) { $timeout = [int]$ts }
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = $py[0].Source
    $psi.Arguments = (@('-I', $tool.Path, '--apply', '--need', "$need") | ForEach-Object { ConvertTo-WinArg $_ }) -join ' '
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    try { $proc = [Diagnostics.Process]::Start($psi) } catch { Write-Host 'RAM FREE SKIPPED: python could not be started'; return }
    $outTask = $proc.StandardOutput.ReadToEndAsync(); $errTask = $proc.StandardError.ReadToEndAsync()
    if (-not $proc.WaitForExit($timeout * 1000)) {
        # only the process tree verify started here (the bot), never anything else
        $ErrorActionPreference = 'Continue'
        & (Join-Path ([Environment]::SystemDirectory) 'taskkill.exe') /PID $proc.Id /T /F 2>$null | Out-Null
        if (-not $proc.HasExited) { try { $proc.Kill() } catch { } }
        [void]$proc.WaitForExit(10000)
        Add-Content -LiteralPath $log -Value "===== ram_trim --apply --need $need (timeout after $timeout s, its process tree stopped)"
        Write-Host "RAM FREE SKIPPED: timeout after $timeout s (ram_trim process tree stopped)"
        return
    }
    $proc.WaitForExit()
    $code = $proc.ExitCode
    $text = "$($outTask.Result)`n$($errTask.Result)"
    $lines = @($text -split "`r?`n" | Where-Object { $_ -ne '' })
    Add-Content -LiteralPath $log -Value (@("===== ram_trim --apply --need $need (exit $code)") + @($lines | Select-Object -First 20 | ForEach-Object { if ($_.Length -gt 500) { $_.Substring(0, 500) + ' ...' } else { $_ } }))
    if ($lines.Count -gt 20) { Add-Content -LiteralPath $log -Value "... ram_trim output capped: $($lines.Count - 20) more lines not logged" }
    Write-Host "RAM FREE TRY ram_trim --need $need exit $code"
}

function Wait-FreeRam {
    if ($SkipRamCheck) { Write-Host 'RAM CHECK SKIPPED (-SkipRamCheck)'; return }
    $poll = 15
    if ($ramSelftest -and $env:RYZHUK_VERIFY_RAM_POLL_SECONDS -match '^\d{1,2}$' -and [int]$env:RYZHUK_VERIFY_RAM_POLL_SECONDS -le 15) { $poll = [int]$env:RYZHUK_VERIFY_RAM_POLL_SECONDS }
    $deadline = [DateTime]::UtcNow.AddMinutes($RamTimeoutMinutes)
    $announced = $null
    while ($true) {
        $free = Get-FreeRamMB
        if ($null -eq $free) {
            Write-Host 'RAM UNREADABLE: cannot read the free physical RAM, so the test run is not started (fail closed; -SkipRamCheck bypasses, owner only)'
            if ($Stage -eq 'all' -and -not $CheckRamOnly) { Write-LastGate 'fail' $null $null }   # PROC2: record the refused run (PROC-AUTO1-A: nothing was built yet)
            exit 4
        }
        if ($free -ge $MinFreeRamMB) { Write-Host "RAM OK free $free MB (min $MinFreeRamMB MB)"; return }
        if ($null -eq $announced -or ([DateTime]::UtcNow - $announced).TotalSeconds -ge 60) {
            Write-Host "WAIT ram free $free MB < $MinFreeRamMB MB"
            $announced = [DateTime]::UtcNow
        }
        if (-not $CheckRamOnly) { Invoke-RamTrimOnce }   # GATERAM2B: once per run; the -CheckRamOnly probe stays side-effect free
        if ([DateTime]::UtcNow -ge $deadline) {
            Write-Host "RAM TIMEOUT free $free MB < $MinFreeRamMB MB after $RamTimeoutMinutes min (RAM, not a test failure; no test was started; retry later or raise -RamTimeoutMinutes)"
            if ($Stage -eq 'all' -and -not $CheckRamOnly) { Write-LastGate 'fail' $null $null }   # PROC2: record the refused run (PROC-AUTO1-A: nothing was built yet)
            exit 3
        }
        Start-Sleep -Seconds $poll
    }
}

if ($CheckRamOnly) {
    if ($Stage -in 'all', 'test') { Wait-FreeRam } else { Write-Host "RAM CHECK not applicable to stage $Stage" }
    exit 0
}
# ---- end GATERAM1 block

# ---- PROC2 idle check (-RequireIdle / -CheckIdleOnly): a FULL gate on a busy machine times out and wastes ~10 minutes, so refuse (exit 5) instead.
# Never waits, never kills anything. The seams are honoured ONLY with RYZHUK_SELFTEST=1; under it the real STATO.json is never read.
$lockName = 'Global\RyzhukAssistantVerifyTest'
$lockInfo = Join-Path ([IO.Path]::GetTempPath()) 'ryzhuk-verify-lock.txt'
if ($ramSelftest -and $env:RYZHUK_VERIFY_LOCK_NAME -cmatch '^[A-Za-z0-9._-]{1,40}$') {
    $lockName = 'Local\RyzhukAssistantVerifyTest-' + $env:RYZHUK_VERIFY_LOCK_NAME
    $lockInfo = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-verify-lock-{0}.txt" -f $env:RYZHUK_VERIFY_LOCK_NAME)
}

# PROC-AUTO1-A: lock timeout in seconds (default -LockTimeoutMinutes). The seam is honoured only with RYZHUK_SELFTEST=1 and fails closed.
$lockTimeoutSeconds = [double]$LockTimeoutMinutes * 60
if ($ramSelftest -and $null -ne $env:RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS) {
    if ($env:RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS -cmatch '\A\d{1,4}\z' -and [int]$env:RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS -le 3600) { $lockTimeoutSeconds = [double][int]$env:RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS }
    else { Write-Output 'LOCK TIMEOUT SEAM INVALID: RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS must be 0..3600 (fail closed, nothing started)'; exit 2 }
}

# ---- PROC1127D build slots: a machine-wide semaphore of N slot files so that many agents do not compile at once on a small machine. Only the stages
# build/fast/test take one (never all, lint, impact, sbom, -ShowFilter). Soft limit, not a security boundary: a stale slot is reclaimed by a delete + CreateNew.
$buildSlotsMax = $BuildSlots
if ($BuildSlots -eq 0 -and $null -ne $env:RYZHUK_VERIFY_BUILD_SLOTS) {
    if ($env:RYZHUK_VERIFY_BUILD_SLOTS -cmatch '\A\d{1,2}\z') { $buildSlotsMax = [int]$env:RYZHUK_VERIFY_BUILD_SLOTS }
    else { $buildSlotsMax = -1 }
}
elseif ($BuildSlots -eq 0) { $buildSlotsMax = [Math]::Max(1, [int][Math]::Floor([Environment]::ProcessorCount / 2)) }
if ($buildSlotsMax -lt 1 -or $buildSlotsMax -gt 64) {
    Write-Output 'BUILD SLOTS INVALID: -BuildSlots and RYZHUK_VERIFY_BUILD_SLOTS must be an integer 1..64 (fail closed, nothing started)'
    exit 2
}
$script:buildSlotPath = $null

function Get-BuildSlotPath([int]$k) {
    $suffix = ''
    if ($ramSelftest -and $env:RYZHUK_VERIFY_LOCK_NAME -cmatch '^[A-Za-z0-9._-]{1,40}$') { $suffix = '-' + $env:RYZHUK_VERIFY_LOCK_NAME }
    return (Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-build-slot-{0}{1}.txt" -f $k, $suffix))
}

# PROC1127D-FIX1: $true only for an existing regular file. A FIFO, device, directory or link is never opened (open() of a FIFO blocks with no deadline,
# so a planted FIFO would hang verify and lose the lock timeout); any doubt = $false, and the callers treat that as busy / unknown holder.
function Test-RegularFile([string]$path) {
    try {
        $i = Get-Item -LiteralPath $path -Force -ErrorAction Stop
        if ($i.PSIsContainer -or $i.LinkType) { return $false }
        $bad = [int][IO.FileAttributes]::ReparsePoint -bor [int][IO.FileAttributes]::Device -bor [int][IO.FileAttributes]::Directory
        if (([int]$i.Attributes -band $bad) -ne 0) { return $false }
        # pwsh on Unix reports the real file type (File, NamedPipe, CharacterDevice, ...); Windows PowerShell has no such property.
        if ($null -ne $i.PSObject.Properties['UnixStat'] -and "$($i.UnixStat.ItemType)" -ne 'File') { return $false }
        return $true
    }
    catch { return $false }
}

# The pid named in a slot file ("pid|time|root"; at most 256 bytes read, only \A(\d{1,10})\|): '' = missing, '?' = unreadable or malformed.
function Get-BuildSlotPid([string]$path) {
    try {
        if (-not (Test-Path -LiteralPath $path)) { return '' }
        if (-not (Test-RegularFile $path)) { return '?' }
        $fs = New-Object IO.FileStream($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        try { $buf = New-Object byte[] 256; $n = $fs.Read($buf, 0, 256) } finally { $fs.Dispose() }
        $m = [regex]::Match((New-Object Text.UTF8Encoding($false)).GetString($buf, 0, $n).TrimStart([char]0xFEFF), '\A(\d{1,10})\|')
        if ($m.Success) { return $m.Groups[1].Value }
    }
    catch { }
    return '?'
}

# $true only when the pid text is a plain pid that provably names no live process (any doubt = alive, so the slot stays busy).
function Test-BuildSlotPidDead([string]$pidText) {
    $n = 0
    if (-not [int]::TryParse($pidText, [ref]$n) -or $n -le 0) { return $false }
    try { $p = Get-Process -Id $n -ErrorAction Stop; $p.Dispose(); return $false }
    catch [Microsoft.PowerShell.Commands.ProcessCommandException] { return $true }
    catch { return $false }
}

function New-BuildSlotFile([string]$path) {
    try {
        $fs = New-Object IO.FileStream($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
        try { $b = [Text.Encoding]::UTF8.GetBytes(("{0}|{1:o}|{2}" -f $PID, [DateTime]::UtcNow, $root)); $fs.Write($b, 0, $b.Length) } finally { $fs.Dispose() }
        return $true
    }
    catch { return $false }
}

function Enter-BuildSlot {
    if ($ShowFilter -or $Stage -notin 'build', 'fast', 'test') { return $null }
    $deadline = [DateTime]::UtcNow.AddSeconds($lockTimeoutSeconds)
    $announced = $false
    while ($true) {
        $busy = 0
        for ($k = 1; $k -le $buildSlotsMax; $k++) {
            $path = Get-BuildSlotPath $k
            if (New-BuildSlotFile $path) { return $path }
            $holder = Get-BuildSlotPid $path
            if ($holder -ne '' -and $holder -ne '?' -and (Test-BuildSlotPidDead $holder) -and (Get-BuildSlotPid $path) -eq $holder) {
                try { Remove-Item -LiteralPath $path -Force -ErrorAction Stop; if (New-BuildSlotFile $path) { return $path } } catch { }
            }
            $busy++
        }
        if (-not $announced) { Write-Host "WAIT build slot ($busy/$buildSlotsMax busy)"; $announced = $true }
        if ([DateTime]::UtcNow -gt $deadline) {
            Write-Host "BUILD SLOT TIMEOUT: all $buildSlotsMax build slots are busy after $lockTimeoutSeconds s (raise -LockTimeoutMinutes or -BuildSlots; slot files ryzhuk-build-slot-<k>.txt in the temp folder)"
            Write-LastGate 'fail' $null $null
            Exit-TestLock $gateLock
            exit 1
        }
        Start-Sleep -Milliseconds 500
    }
}

# Deletes our slot file, and only if it still names our pid (a reclaimed slot belongs to someone else). Safe to call twice.
function Exit-BuildSlot {
    $path = $script:buildSlotPath
    $script:buildSlotPath = $null
    if (-not $path) { return }
    try { if ((Get-BuildSlotPid $path) -eq "$PID") { Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue } } catch { }
}
# ---- end PROC1127D build slots

# The pid named in the holder file ("pid|time|root"), or '?' when the file is missing, unreadable or not exactly that shape: the file is data
# (any process could write it), so at most 256 bytes of its first line are read and only a plain decimal pid is ever printed.
function Get-LockHolder {
    try {
        if ((Test-Path -LiteralPath $lockInfo) -and (Test-RegularFile $lockInfo)) {
            $fs = New-Object IO.FileStream($lockInfo, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            try { $buf = New-Object byte[] 256; $n = $fs.Read($buf, 0, 256) } finally { $fs.Dispose() }
            $text = (New-Object Text.UTF8Encoding($false)).GetString($buf, 0, $n).TrimStart([char]0xFEFF)
            $m = [regex]::Match($text, '\A(\d{1,10})\|')
            if ($m.Success) { return $m.Groups[1].Value }
        }
    }
    catch { }
    return '?'
}

# Non blocking probe of the machine-wide test lock: $true = another run holds it. An unexpected error counts as held (fail closed).
function Test-TestLockHeld {
    $m = $null
    try {
        $created = $false
        try { $m = New-Object System.Threading.Mutex($false, $lockName, [ref]$created) }
        catch { $m = New-Object System.Threading.Mutex($false, 'Local\RyzhukAssistantVerifyTest', [ref]$created) }
        $got = $false
        try { $got = $m.WaitOne(0) }
        catch {
            if ($_.Exception.InnerException -is [System.Threading.AbandonedMutexException] -or $_.Exception -is [System.Threading.AbandonedMutexException]) { $got = $true } else { throw }
        }
        if ($got) { try { $m.ReleaseMutex() } catch { }; return $false }
        return $true
    }
    catch { return $true }
    finally { if ($m) { $m.Dispose() } }
}

# The tasks of $entries (objects with Id and Branch = recorded branch or $null) that belong to THIS worktree: the one named like the worktree folder,
# plus ONE task chosen from the current branch: an exact match of a recorded branch wins; otherwise the LONGEST id (among entries without a
# recorded branch) such that the branch is (task|claude)/<id> or starts with (task|claude)/<id>- or <id>/ (so PROC2 is not current on task/PROC2-B-x when PROC2-B exists).
# A task with a recorded branch is compared exactly, never by prefix.
function Get-CurrentTaskIds($entries) {
    $current = New-Object System.Collections.Generic.List[string]
    foreach ($e in $entries) { if ($e.Id -ieq (Split-Path $root -Leaf)) { $current.Add($e.Id) } }
    $ErrorActionPreference = 'Continue'
    $cur = @(& git -C $root symbolic-ref --short -q HEAD 2>$null)[0]
    if ($LASTEXITCODE -ne 0 -or -not $cur) { return @($current) }
    $cur = "$cur".Trim()
    foreach ($e in $entries) { if ($e.Branch -is [string] -and $e.Branch -and $e.Branch -ieq $cur) { $current.Add($e.Id) } }
    $m = [regex]::Match($cur, '\A(?:task|claude)/(.+)\z')
    if (-not $m.Success) { return @($current) }
    $rest = $m.Groups[1].Value
    $best = $null
    foreach ($e in $entries) {
        if ($e.Branch -is [string] -and $e.Branch) { continue }
        $id = $e.Id
        if ($rest -ieq $id -or $rest.StartsWith($id + '-', [StringComparison]::OrdinalIgnoreCase) -or $rest.StartsWith($id + '/', [StringComparison]::OrdinalIgnoreCase)) {
            if ($null -eq $best -or $id.Length -gt $best.Length) { $best = $id }
        }
    }
    if ($null -ne $best) { $current.Add($best) }
    return @($current)
}

function Select-NotCurrent($entries) {
    $cur = @(Get-CurrentTaskIds $entries)
    $out = New-Object System.Collections.Generic.List[string]
    foreach ($e in $entries) { if (-not ($cur | Where-Object { $_ -ieq $e.Id })) { $out.Add($e.Id) } }
    return @($out)
}

# Other tasks in state `lanciata`. Result: Ids (other launched task ids), Unknown ($null, or why the list could not be read: not busy, but reported).
function Get-OtherLaunchedTasks {
    $entries = New-Object System.Collections.Generic.List[object]
    $idRx = '\A[A-Za-z0-9][A-Za-z0-9._-]{0,39}\z'
    $unknown = $null
    $seam = $null
    if ($ramSelftest -and $env:RYZHUK_VERIFY_ACTIVE_TASKS) { $seam = $env:RYZHUK_VERIFY_ACTIVE_TASKS }
    if ($null -ne $seam) {
        foreach ($raw in ($seam -split ',')) {
            $id = $raw.Trim()
            if ($id -cnotmatch $idRx) { $unknown = 'invalid task id in the active-task list'; continue }
            $entries.Add([pscustomobject]@{ Id = $id; Branch = $null })
        }
        return [pscustomobject]@{ Ids = @(Select-NotCurrent $entries); Unknown = $unknown }
    }
    $dir = Join-Path $env:USERPROFILE '.claude\tools\sessions'
    if ($ramSelftest) { $dir = $env:RYZHUK_VERIFY_STATO_DIR }
    if (-not $dir) { return [pscustomobject]@{ Ids = @(); Unknown = $null } }   # selftest without a fake STATO dir: nothing is read
    $file = Join-Path $dir 'STATO.json'
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { return [pscustomobject]@{ Ids = @(); Unknown = 'STATO.json not found' } }
    try {
        if ((New-Object IO.FileInfo $file).Length -gt 1MB) { return [pscustomobject]@{ Ids = @(); Unknown = 'STATO.json larger than 1 MB' } }
        $bytes = [IO.File]::ReadAllBytes($file)
        if ($bytes.Length -gt 1MB) { return [pscustomobject]@{ Ids = @(); Unknown = 'STATO.json larger than 1 MB' } }
        if ([Array]::IndexOf($bytes, [byte]0) -ge 0) { return [pscustomobject]@{ Ids = @(); Unknown = 'STATO.json contains a NUL byte' } }
        $text = (New-Object Text.UTF8Encoding($false, $true)).GetString($bytes).TrimStart([char]0xFEFF)
        $doc = $text | ConvertFrom-Json
        if ($null -eq $doc -or $null -eq $doc.PSObject.Properties['task'] -or $doc.task -isnot [pscustomobject]) {
            return [pscustomobject]@{ Ids = @(); Unknown = 'STATO.json has no task object' }
        }
        foreach ($prop in $doc.task.PSObject.Properties) {
            $t = $prop.Value
            if ($t -isnot [pscustomobject] -or $null -eq $t.PSObject.Properties['stato'] -or $t.stato -isnot [string] -or $t.stato -cne 'lanciata') { continue }
            if ($prop.Name -cnotmatch $idRx) { $unknown = 'invalid task id in STATO.json'; continue }
            $rb = $null
            if ($null -ne $t.PSObject.Properties['branch']) { $rb = $t.branch }
            $entries.Add([pscustomobject]@{ Id = $prop.Name; Branch = $rb })
        }
    }
    catch { return [pscustomobject]@{ Ids = @(); Unknown = 'STATO.json unreadable' } }
    return [pscustomobject]@{ Ids = @(Select-NotCurrent $entries); Unknown = $unknown }
}

# $true = idle ("IDLE ok"); $false = busy, one "WAIT idle: <reason> held by <who>" line per reason.
function Test-MachineIdle {
    $busy = 0
    if (Test-TestLockHeld) { Write-Host "WAIT idle: test lock held by pid $(Get-LockHolder)"; $busy++ }
    $tasks = Get-OtherLaunchedTasks
    foreach ($id in $tasks.Ids) { Write-Host "WAIT idle: another task is active held by $id"; $busy++ }
    if ($tasks.Unknown) { Write-Host "IDLE UNKNOWN: $($tasks.Unknown) (task check skipped, counted as not busy)" }
    if ($SkipRamCheck) { Write-Host 'IDLE RAM check skipped (-SkipRamCheck)' }
    else {
        $free = Get-FreeRamMB
        if ($null -eq $free) { Write-Host 'WAIT idle: free RAM unreadable held by machine (fail closed)'; $busy++ }
        elseif ($free -lt $MinFreeRamMB) { Write-Host "WAIT idle: ram free $free MB < $MinFreeRamMB MB held by machine"; $busy++ }
    }
    if ($busy -gt 0) { Write-Host "IDLE BUSY ($busy reason(s)); the gate was not started (exit 5, not a test failure)"; return $false }
    Write-Host 'IDLE ok'
    return $true
}

if ($CheckIdleOnly) {
    if ($Stage -in 'all', 'test') { if (-not (Test-MachineIdle)) { exit 5 } } else { Write-Host "IDLE CHECK not applicable to stage $Stage" }
    exit 0
}
# ---- end PROC2 idle check

# ---- gated-tree cache (git common dir, shared by every worktree of the repository)
function Get-GitCommonDir {
    $ErrorActionPreference = 'Continue'
    # Collect all output first: '| Select-Object -First 1' stops the pipeline, can kill git and leave $LASTEXITCODE = -1.
    # git prints paths as UTF-8: decode them as such, or a non-ASCII repo path comes back mangled (PROC2).
    $prevEnc = [Console]::OutputEncoding
    try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false) } catch { }
    try { $dir = @(& git -C $root rev-parse --path-format=absolute --git-common-dir 2>$null)[0] }
    finally { try { [Console]::OutputEncoding = $prevEnc } catch { } }
    if ($LASTEXITCODE -ne 0 -or -not $dir) { return $null }
    return "$dir".Trim()
}

function Test-CleanTree {
    $ErrorActionPreference = 'Continue'
    $status = & git -C $root status --porcelain 2>$null
    return ($LASTEXITCODE -eq 0 -and -not $status)
}

function Get-HeadTree {
    $ErrorActionPreference = 'Continue'
    $tree = @(& git -C $root rev-parse 'HEAD^{tree}' 2>$null)[0]
    if ($LASTEXITCODE -ne 0 -or -not $tree) { return $null }
    return "$tree".Trim()
}

# Only a full gate (all stages, no filter) is remembered or skipped: a partial run proves less than the tree hash claims.
$fullGate = ($Stage -eq 'all' -and -not $Filter)
$gatedFile = $null
$commonDir = Get-GitCommonDir
$countsFile = $null
if ($commonDir) {
    $gatedFile = Join-Path $commonDir 'ryzhuk-gated-trees'
    $countsFile = Join-Path $commonDir 'ryzhuk-gate-counts'
}
. (Join-Path $PSScriptRoot 'gate-ledger.ps1')

# E4: a second full gate on a clean tree that already passed one proves nothing new and costs ~10 minutes. Refuse it
# (exit 2) unless -Force; the message carries the per-branch count of full gates so a loop shows up. -SkipIfGated
# keeps its own exit-0 path below.
if ($fullGate -and -not $SkipIfGated -and -not $Force -and $gatedFile -and (Test-Path $gatedFile) -and (Test-CleanTree)) {
    $tree = Get-HeadTree
    if ($tree -and (@(Get-Content $gatedFile) -contains $tree)) {
        $branch = Get-GateBranch $root
        $n = Get-GateCount $countsFile $branch
        Write-Output "GATE REFUSED: tree $tree already passed a full gate ($n full gates recorded for branch $branch). Use -SkipIfGated to accept it, or -Force to run again."
        exit 2
    }
}

if ($SkipIfGated -and $fullGate -and $gatedFile -and (Test-Path $gatedFile) -and (Test-CleanTree)) {
    $tree = Get-HeadTree
    if ($tree -and (@(Get-Content $gatedFile) -contains $tree)) {
        Write-Output "GATE SKIP: tree $tree already gated"
        exit 0
    }
    # Docs-only distance from a gated tree: nothing compiled or tested changed, so the gate would prove the same thing.
    $docsOnly = '^(docs/|\.claude/(agents|skills|commands)/|[^/]+\.md$)'
    foreach ($gated in @(Get-Content $gatedFile | Where-Object { $_ } | Select-Object -Last 5)) {
        $ErrorActionPreference = 'Continue'
        $diffFiles = @(& git -C $root diff --name-only $gated $tree 2>$null)
        $ok = ($LASTEXITCODE -eq 0)
        $ErrorActionPreference = 'Stop'
        if ($ok -and $diffFiles.Count -gt 0 -and -not ($diffFiles | Where-Object { $_ -notmatch $docsOnly })) {
            Write-Output "GATE SKIP: only docs changed since gated tree $gated ($($diffFiles.Count) files)"
            exit 0
        }
    }
}

# PROC2: a gate that would really start refuses a busy machine (after the free GATE SKIP/REFUSED exits, before anything is counted or built).
if ($RequireIdle -and $Stage -in 'all', 'test' -and -not $ShowFilter) {
    if (-not (Test-MachineIdle)) { exit 5 }
}

# This full gate really runs: count it for its branch (E4).
if ($fullGate -and $countsFile) {
    $gateNumber = Add-GateCount $countsFile (Get-GateBranch $root)
    Write-Output "FULL GATE #$gateNumber on branch $(Get-GateBranch $root)"
}

# ---- machine-wide test lock: a named mutex (the OS releases it if the holder dies) + a holder file that only names the pid
# ($lockName, $lockInfo and Get-LockHolder are defined above, in the PROC2 idle block)
function Enter-TestLock {
    $created = $false
    try { $m = New-Object System.Threading.Mutex($false, $lockName, [ref]$created) }
    catch { $m = New-Object System.Threading.Mutex($false, 'Local\RyzhukAssistantVerifyTest', [ref]$created) }
    $deadline = [DateTime]::UtcNow.AddSeconds($lockTimeoutSeconds)
    $announced = $false
    while ($true) {
        try {
            if ($m.WaitOne(2000)) { break }
        }
        catch {
            # A holder that died without releasing leaves an abandoned mutex: the wait still succeeds and the lock is ours.
            if ($_.Exception.InnerException -is [System.Threading.AbandonedMutexException] -or $_.Exception -is [System.Threading.AbandonedMutexException]) { break }
            throw
        }
        if (-not $announced) {
            Write-Host "WAIT verify lock held by pid $(Get-LockHolder)"
            $announced = $true
        }
        if ([DateTime]::UtcNow -gt $deadline) {
            Write-Host "TEST FAIL: verify lock still held by pid $(Get-LockHolder) after $LockTimeoutMinutes min (raise -LockTimeoutMinutes or check that process)"
            $m.Dispose()
            Write-LastGate 'fail' $null $null
            exit 1
        }
    }
    Set-Content -Path $lockInfo -Value ("{0}|{1:o}|{2}" -f $PID, [DateTime]::UtcNow, $root) -Encoding ascii
    return ,$m
}

function Exit-TestLock($m) {
    if (-not $m) { return }
    try { Remove-Item -LiteralPath $lockInfo -Force -ErrorAction SilentlyContinue } catch { }
    try { $m.ReleaseMutex() } catch { }
    $m.Dispose()
}

# PROC-AUTO1-A: 'build' and 'fast' do not take the lock, but must not rebuild/read binaries under a running gate (MSB3021, red tests):
# while another run holds the lock, wait for it (non blocking probe, fail closed = held), up to the lock timeout. -NoWaitGate skips the wait.
function Wait-GateIdle {
    if ($NoWaitGate -or $ShowFilter) { return }
    $deadline = [DateTime]::UtcNow.AddSeconds($lockTimeoutSeconds)
    $announced = $false
    while (Test-TestLockHeld) {
        if (-not $announced) { Write-Host "WAIT gate running on this machine (pid $(Get-LockHolder))"; $announced = $true }
        if ([DateTime]::UtcNow -gt $deadline) {
            Write-Host "GATE WAIT TIMEOUT: a gate (pid $(Get-LockHolder)) still holds the verify lock after $lockTimeoutSeconds s (raise -LockTimeoutMinutes, or -NoWaitGate to skip this wait)"
            Write-LastGate 'fail' $null $null
            exit 1
        }
        Start-Sleep -Milliseconds 500
    }
}

# GATESTALE1: stale-binaries guard of the test stages (stages test and fast, no -ShowFilter). Agents ran tests before their build finished (or while it
# waited on a lock) and the tests ran on OLD assemblies. Per project of the test project's ProjectReference closure the inputs (every *.cs outside
# bin/obj, the csproj, the EmbeddedResource files, Directory.Build.props / Directory.Packages.props) are compared with that project's DLL as copied
# into the test output dir. Plain .json / CopyToOutputDirectory files never rewrite a DLL: not inputs. Only the DLL timestamps are read.
function Get-StaleSourceFiles([string]$dir) {
    $found = New-Object 'System.Collections.Generic.List[string]'
    $stack = New-Object 'System.Collections.Generic.Stack[string]'
    $stack.Push($dir)
    while ($stack.Count -gt 0) {
        $d = $stack.Pop()
        foreach ($f in [IO.Directory]::GetFiles($d)) { if ($f.EndsWith('.cs', [StringComparison]::OrdinalIgnoreCase)) { $found.Add($f) } }
        foreach ($s in [IO.Directory]::GetDirectories($d)) {
            $leaf = [IO.Path]::GetFileName($s)
            if ($leaf -ine 'bin' -and $leaf -ine 'obj') { $stack.Push($s) }
        }
    }
    return $found
}

function Test-StaleBinaries([string]$base) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $result = [pscustomobject]@{ Readable = $false; Stale = $false; Count = 0; Newest = ''; Projects = 0; Files = 0; Ms = 0 }
    $testCsproj = Join-Path $base 'tests/Ryzhuk.Assistant.Tests/Ryzhuk.Assistant.Tests.csproj'
    if (-not (Test-Path -LiteralPath $testCsproj)) { return $result }
    $testDir = Split-Path $testCsproj -Parent
    $tfm = $null
    foreach ($p in @($testCsproj, (Join-Path $base 'Directory.Build.props'))) {
        if (-not $tfm -and (Test-Path -LiteralPath $p)) {
            $m = [regex]::Match([IO.File]::ReadAllText($p), '<TargetFramework>\s*([^<\s]+)\s*</TargetFramework>')
            if ($m.Success) { $tfm = $m.Groups[1].Value }
        }
    }
    if (-not $tfm) { return $result }
    $result.Readable = $true
    $outDir = Join-Path (Join-Path (Join-Path $testDir 'bin') 'Release') $tfm
    $shared = @()
    foreach ($n in 'Directory.Build.props', 'Directory.Packages.props') { $f = Join-Path $base $n; if (Test-Path -LiteralPath $f) { $shared += $f } }

    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $queue = New-Object 'System.Collections.Generic.Queue[string]'
    $queue.Enqueue([IO.Path]::GetFullPath($testCsproj))
    $staleFiles = @{}   # path -> LastWriteTimeUtc, each file once
    $allFiles = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $newestOf = $null
    while ($queue.Count -gt 0) {
        $cs = $queue.Dequeue()
        if (-not $seen.Add($cs) -or -not (Test-Path -LiteralPath $cs)) { continue }
        $result.Projects++
        $pdir = Split-Path $cs -Parent
        $text = [IO.File]::ReadAllText($cs)
        foreach ($m in [regex]::Matches($text, '<ProjectReference\s[^>]*?Include\s*=\s*"([^"]+)"')) {
            $rel = $m.Groups[1].Value.Replace('\', '/')
            $queue.Enqueue([IO.Path]::GetFullPath((Join-Path $pdir $rel)))
        }
        $name = [IO.Path]::GetFileNameWithoutExtension($cs)
        $an = [regex]::Match($text, '<AssemblyName>\s*([^<\s]+)\s*</AssemblyName>')
        if ($an.Success) { $name = $an.Groups[1].Value }
        $inputs = New-Object 'System.Collections.Generic.List[string]'
        foreach ($f in (Get-StaleSourceFiles $pdir)) { $inputs.Add($f) }
        $inputs.Add($cs)
        foreach ($m in [regex]::Matches($text, '<EmbeddedResource\s[^>]*?Include\s*=\s*"([^"]+)"')) {
            $rel = $m.Groups[1].Value.Replace('\', '/')
            $full = Join-Path $pdir $rel
            if ($rel.Contains('*')) {
                $ddir = Split-Path $full -Parent
                if ((Test-Path -LiteralPath $ddir) -and -not $ddir.Contains('*')) { foreach ($f in [IO.Directory]::GetFiles($ddir, (Split-Path $full -Leaf))) { $inputs.Add($f) } }
            }
            elseif (Test-Path -LiteralPath $full -PathType Leaf) { $inputs.Add($full) }
        }
        foreach ($f in $shared) { $inputs.Add($f) }

        $dll = Join-Path $outDir ($name + '.dll')
        $dllTime = $null
        if (Test-Path -LiteralPath $dll) { $dllTime = [IO.File]::GetLastWriteTimeUtc($dll) }
        foreach ($f in $inputs) {
            $null = $allFiles.Add($f)
            $t = [IO.File]::GetLastWriteTimeUtc($f)
            if ($null -eq $dllTime -or $t -gt $dllTime) {
                $staleFiles[$f] = $t
                if ($null -eq $newestOf -or $t -gt $newestOf.Time) { $newestOf = [pscustomobject]@{ Path = $f; Time = $t } }
            }
        }
    }
    $result.Files = $allFiles.Count
    $result.Count = $staleFiles.Count
    if ($staleFiles.Count -gt 0) {
        $result.Stale = $true
        $fullBase = [IO.Path]::GetFullPath($base).TrimEnd('\', '/')
        $result.Newest = ([IO.Path]::GetFullPath($newestOf.Path).Substring($fullBase.Length).TrimStart('\', '/')).Replace('\', '/')
    }
    $result.Ms = [int]$sw.ElapsedMilliseconds
    return $result
}

# Runs the guard for the stages test/fast. Stale = one line, lock released, exit 6 (no test ran, nothing recorded in last-gate.json).
# Seam (RYZHUK_SELFTEST=1 only): RYZHUK_VERIFY_STALE_ROOT=<dir under the temp dir> checks that tree and exits at once, without dotnet.
function Invoke-StaleGuard($gateLockHandle) {
    $base = $root
    $seam = $false
    if ($ramSelftest -and $env:RYZHUK_VERIFY_STALE_ROOT) {
        $tmp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
        $dirFull = $null
        try { $dirFull = [IO.Path]::GetFullPath($env:RYZHUK_VERIFY_STALE_ROOT) } catch { $dirFull = $null }
        if (-not $dirFull -or -not $dirFull.StartsWith($tmp, [StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $dirFull -PathType Container)) {
            Write-Output 'STALE ROOT SEAM INVALID: RYZHUK_VERIFY_STALE_ROOT must be an existing directory under the temp dir (fail closed, nothing started)'
            Exit-TestLock $gateLockHandle
            exit 2
        }
        $base = $dirFull
        $seam = $true
    }
    if ($AllowStale) {
        Write-Output 'STALE CHECK SKIPPED (-AllowStale, diagnosis only)'
        if ($seam) { Exit-TestLock $gateLockHandle; exit 0 }
        return
    }
    $s = Test-StaleBinaries $base
    if (-not $s.Readable) {
        Write-Output 'STALE CHECK SKIPPED (test project or target framework not readable)'
    }
    elseif ($s.Stale) {
        Write-Output "STALE BINARIES: $($s.Count) source file(s) newer than the test assembly (newest: $($s.Newest)); run -Stage build first"
        Exit-TestLock $gateLockHandle
        exit 6
    }
    else { Write-Output "STALE CHECK OK ($($s.Projects) projects, $($s.Files) files, $($s.Ms) ms)" }
    if ($seam) { Exit-TestLock $gateLockHandle; exit 0 }
}

# The slowest tests of a trx file, one line each.
function Get-SlowestTests([string]$trx, [int]$count) {
    if (-not (Test-Path $trx)) { return @() }
    try {
        $xml = New-Object System.Xml.XmlDocument
        $xml.Load($trx)
        $ns = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
        $ns.AddNamespace('t', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
        $rows = foreach ($n in $xml.SelectNodes('//t:UnitTestResult', $ns)) {
            $d = $n.GetAttribute('duration')
            if ($d) { [pscustomobject]@{ Seconds = [TimeSpan]::Parse($d).TotalSeconds; Name = $n.GetAttribute('testName') } }
        }
        return @($rows | Sort-Object Seconds -Descending | Select-Object -First $count | ForEach-Object {
                $name = $_.Name -replace '^Ryzhuk\.Assistant\.Tests\.', ''
                if ($name.Length -gt 120) { $name = $name.Substring(0, 117) + '...' }
                [string]::Format([Globalization.CultureInfo]::InvariantCulture, '  {0,7:N1}s {1}', $_.Seconds, $name)
            })
    }
    catch { return @("  (trx unreadable: $($_.Exception.Message))") }
}

# ---- F4: ONE automatic retry of REGISTERED flaky tests (PROCESSO §5) ------------------------------------------------
# Only when a test run failed, every failed test is covered by docs/process/FLAKY.txt (one `<FullyQualifiedName> # expires: YYYY-MM-DD`, class or
# method, per line; `#` comments; UTF-8; at most 64 KB) and every failed name is plain (see $flakyNameRegex): then exactly those
# tests are rerun once. Anything else (build failure, -Coverage, unreadable/odd registry or trx, a failure outside the registry,
# a security-area test, a failed retry) stays a TEST FAIL exit 1. Failed names come from the trx and are DATA: they only reach
# the dotnet command line as one argument-array element after the strict character check. Reasons are written to the log only.
$flakyFile = Join-Path $root 'docs/process/FLAKY.txt'
$flakyMaxBytes = 65536
$flakyMaxEntries = 500
$flakyMaxFailed = 20
$flakyMaxName = 300
$flakyNameRegex = '^[A-Za-z0-9_.+`<>,\[\]-]+$'
# Security-area tests are never retried, even when registered (PROCESSO §5): any name (namespace, class or method) that CONTAINS one of
# these words, case-insensitive, over-blocking on purpose. The routing source of truth is the security-dirs/-prefixes of
# docs/process/SECURITY-PATHS.txt; keep this list a superset of those tokens (and of docs/process/FLAKY.txt being security-routed).
$flakyNeverRetry = '(?i)(Security|Policy|Approval|Auth|Audit|Sandbox|CommandBroker|Broker|Fabric|RyzhukOs|Mcp|Backup|Credential|EmergencyStop|Redact|Owner|Token|Bearer|Secret|Path|Guard|Capabilit|Process|Hardening|Docker|Peer|Grant|Quarantine|Leak|Panel|Session|Untrusted|Injection|Login|Budget|Executor|Mission|Egress|Safety|Infrastructure|Node|Endpoint|Worktree)'

function Write-FlakyLog([string]$text) { Add-Content -LiteralPath $log -Value "FLAKY-INFO $text" }

function Test-FlakyReparse([string]$path) {
    $item = Get-Item -LiteralPath $path -Force -ErrorAction Stop
    return (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0)
}

# One entry line `<FullyQualifiedName> # expires: YYYY-MM-DD` (exactly one space before `#`): @{ Name; Expires } or $null when invalid.
function ConvertFrom-FlakyLine([string]$line) {
    if ($line -cnotmatch '^(\S+) # expires: (\d{4}-\d{2}-\d{2})$') { return $null }
    $name = $Matches[1]
    $date = [datetime]::MinValue
    if (-not [datetime]::TryParseExact($Matches[2], 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref]$date)) { return $null }
    # a class or method name: at least Namespace.Namespace.Namespace.Class, so a bare root namespace cannot cover everything
    if ($name.Length -gt $flakyMaxName -or $name -cnotmatch $flakyNameRegex -or @($name -split '\.').Count -lt 4) { return $null }
    return [pscustomobject]@{ Name = $name; Expires = $date.Date }
}

# Entries of FLAKY.txt, or $null (fail closed) with the reason in the log.
function Read-FlakyRegistry {
    try {
        if (-not (Test-Path -LiteralPath $flakyFile -PathType Leaf)) { Write-FlakyLog 'registry missing or not a file'; return $null }
        $rootFull = [IO.Path]::GetFullPath($root).TrimEnd('\')
        $walk = [IO.Path]::GetFullPath($flakyFile)
        while ($walk.Length -gt $rootFull.Length) {
            if (Test-FlakyReparse $walk) { Write-FlakyLog "registry path passes through a reparse point: $walk"; return $null }
            $walk = Split-Path -Parent $walk
        }
        if ((Get-Item -LiteralPath $flakyFile -Force).Length -gt $flakyMaxBytes) { Write-FlakyLog 'registry over 64 KB'; return $null }
        $bytes = [IO.File]::ReadAllBytes($flakyFile)
        if ($bytes.Length -gt $flakyMaxBytes) { Write-FlakyLog 'registry over 64 KB'; return $null }
        if ([Array]::IndexOf($bytes, [byte]0) -ge 0) { Write-FlakyLog 'registry contains NUL'; return $null }
        $text = (New-Object System.Text.UTF8Encoding($false, $true)).GetString($bytes).TrimStart([char]0xFEFF)
        $entries = New-Object System.Collections.Generic.List[string]
        $today = (Get-Date).ToUniversalTime().Date
        foreach ($line in ($text -split "`r?`n")) {
            if ($line -eq '' -or $line.StartsWith('#')) { continue }
            $parsed = ConvertFrom-FlakyLine $line
            if ($null -eq $parsed) { Write-FlakyLog 'registry has an invalid line'; return $null }
            # an expired entry is dropped from the retry set (a failure covered only by it is not retried), loudly
            if ($parsed.Expires -lt $today) {
                Write-FlakyLog "expired $($parsed.Name) (expires $($parsed.Expires.ToString('yyyy-MM-dd')), today $($today.ToString('yyyy-MM-dd')) UTC)"
                Write-Host "FLAKY EXPIRED $($parsed.Name)"
                continue
            }
            $entries.Add($parsed.Name)
            if ($entries.Count -gt $flakyMaxEntries) { Write-FlakyLog 'registry has too many entries'; return $null }
        }
        return , @($entries)
    }
    catch { Write-FlakyLog "registry unreadable: $($_.Exception.Message)"; return $null }
}

# Results of a trx written by THIS run (its path carries a GUID of this run, see $trxName): @{ Results = @(@{ Outcome; Cls; Method; Name }) } or $null
# (fail closed). Names are className + TestMethod name from TestDefinitions joined by testId, never the display testName (theory
# arguments, free text). $keepPassed = false keeps only failed results (cap $maxKept); true keeps every result (cap $maxKept).
function Read-Trx([string]$trxPath, [datetime]$since, [bool]$keepPassed, [int]$maxKept) {
    try {
        if (-not (Test-Path -LiteralPath $trxPath -PathType Leaf)) { Write-FlakyLog 'no trx of the run'; return $null }
        $item = Get-Item -LiteralPath $trxPath -Force
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { Write-FlakyLog 'trx is a reparse point'; return $null }
        if ($item.LastWriteTime -lt $since.AddSeconds(-2)) { Write-FlakyLog 'trx is older than the run'; return $null }
        if ($item.Length -gt 67108864) { Write-FlakyLog 'trx over 64 MB'; return $null }
        $settings = New-Object System.Xml.XmlReaderSettings
        $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
        $settings.XmlResolver = $null
        $reader = [System.Xml.XmlReader]::Create($item.FullName, $settings)
        $kept = New-Object System.Collections.Generic.List[object]
        $defs = @{}
        $curId = $null
        try {
            while ($reader.Read()) {
                if ($reader.NodeType -eq [System.Xml.XmlNodeType]::Element) {
                    $ln = $reader.LocalName
                    if ($ln -ceq 'UnitTestResult') {
                        $outcome = $reader.GetAttribute('outcome')
                        if ($keepPassed -or ($outcome -cne 'Passed' -and $outcome -cne 'NotExecuted')) {
                            if ($kept.Count -ge $maxKept) { Write-FlakyLog "more than $maxKept results to check"; return $null }
                            $kept.Add([pscustomobject]@{ Id = $reader.GetAttribute('testId'); Outcome = $outcome })
                        }
                    }
                    elseif ($ln -ceq 'UnitTest') { if (-not $reader.IsEmptyElement) { $curId = $reader.GetAttribute('id') } }
                    elseif ($ln -ceq 'TestMethod' -and $null -ne $curId) {
                        if ($defs.ContainsKey($curId)) { Write-FlakyLog 'trx has a duplicate test definition'; return $null }
                        $defs[$curId] = @($reader.GetAttribute('className'), $reader.GetAttribute('name'))
                    }
                }
                elseif ($reader.NodeType -eq [System.Xml.XmlNodeType]::EndElement -and $reader.LocalName -ceq 'UnitTest') { $curId = $null }
            }
        }
        finally { $reader.Dispose() }
        $out = New-Object System.Collections.Generic.List[object]
        foreach ($k in $kept) {
            if ($null -eq $k.Id -or -not $defs.ContainsKey($k.Id)) { Write-FlakyLog 'a trx result has no test definition'; return $null }
            $cls = $defs[$k.Id][0]; $m = $defs[$k.Id][1]
            if ($null -eq $cls) { $cls = '' }
            if ($null -eq $m) { $m = '' }
            $out.Add([pscustomobject]@{ Outcome = "$($k.Outcome)"; Cls = $cls; Method = $m; Name = "$cls.$m" })
        }
        return [pscustomobject]@{ Results = $out.ToArray() }
    }
    catch { Write-FlakyLog "trx unreadable: $($_.Exception.Message)"; return $null }
}

# A plain className / method pair from a trx (DATA): non-empty, bounded, strict characters, the method has no dot.
function Test-FlakyPair([string]$cls, [string]$method) {
    if ($cls.Length -eq 0 -or $method.Length -eq 0 -or ($cls.Length + $method.Length + 1) -gt $flakyMaxName) { return $false }
    if ($cls -cnotmatch $flakyNameRegex -or $method -cnotmatch $flakyNameRegex -or $method.Contains('.')) { return $false }
    return $true
}

# Sum of the counts of the dotnet-test summary lines of one kind ('Failed' -> Failed: n of `Failed!` lines, 'Passed' -> Passed: n of `Passed!` lines);
# -1 when there is no such line.
function Get-SummaryCount([string[]]$lines, [string]$kind) {
    $sum = 0
    $seen = $false
    foreach ($l in $lines) {
        if ($l -match '^(Passed|Failed)!\s+-\s+Failed:\s*(\d+),\s*Passed:\s*(\d+)') {
            if ($kind -eq 'Failed' -and $Matches[1] -ceq 'Failed') { $sum += [int]$Matches[2]; $seen = $true }
            if ($kind -eq 'PassedOfPassed' -and $Matches[1] -ceq 'Passed' -and [int]$Matches[2] -eq 0) { $sum += [int]$Matches[3]; $seen = $true }
        }
    }
    if ($seen) { return $sum }
    return -1
}

# Decide and run the retry. $null = no retry (the caller reports the original failure); else @{ Run; Names; Passed }.
function Invoke-FlakyRetry($first, [string]$trxPath, [datetime]$since, [string[]]$commonArgs, [string]$resultsDir) {
    $f = Read-Trx $trxPath $since $false $flakyMaxFailed
    if (-not $f -or $f.Results.Count -eq 0) { if ($f) { Write-FlakyLog 'failed run without failed tests in the trx' }; return $null }
    $outLines = @($first.Output | ForEach-Object { "$_" })
    if (@($outLines | Where-Object { $_ -match '(?i)\b(aborted|crashed)\b' }).Count -gt 0) { Write-FlakyLog 'the failed run was aborted or crashed'; return $null }
    if ((Get-SummaryCount $outLines 'Failed') -ne $f.Results.Count) { Write-FlakyLog 'console failed count differs from the trx'; return $null }
    $names = New-Object System.Collections.Generic.List[string]
    foreach ($r in $f.Results) {
        if (-not (Test-FlakyPair $r.Cls $r.Method)) { Write-FlakyLog 'a failed test name is not plain (no retry)'; return $null }
        if ($r.Name -match $flakyNeverRetry) { Write-FlakyLog "security-area test is never retried: $($r.Name)"; return $null }
        if (-not $names.Contains($r.Name)) { $names.Add($r.Name) }
    }
    $entries = Read-FlakyRegistry
    if ($null -eq $entries) { return $null }
    # Exact class or class.method only: a namespace prefix (or any other broader entry) never covers a test.
    $entrySet = New-Object System.Collections.Generic.HashSet[string] ([StringComparer]::Ordinal)
    foreach ($e in $entries) { [void]$entrySet.Add($e) }
    foreach ($r in $f.Results) {
        if (-not ($entrySet.Contains($r.Cls) -or $entrySet.Contains($r.Name))) { Write-FlakyLog "not registered as flaky (exact class or class.method): $($r.Name)"; return $null }
    }
    $filter = (@($names | ForEach-Object { "FullyQualifiedName=$_" })) -join '|'
    $retryTrx = "ryzhuk-verify-retry-{0:yyyyMMdd-HHmmss}-{1}.trx" -f @((Get-Date), [Guid]::NewGuid().ToString('N'))
    $retryPath = Join-Path $resultsDir $retryTrx
    if (Test-Path -LiteralPath $retryPath) { Write-FlakyLog 'retry trx path already exists'; return $null }
    $retryArgs = @($commonArgs) + @('--logger', "trx;LogFileName=$retryTrx", '--results-directory', $resultsDir, '--filter', $filter)
    foreach ($n in $names) { Add-Content -LiteralPath $log -Value "FLAKY $n" }
    $retryStart = Get-Date
    $run = Invoke-Dotnet 'test-retry-flaky' $retryArgs
    # A filter that matched nothing exits 0 too: the retry only counts when its OWN trx shows every result Passed and the set of
    # passed names equals the set of failed names, and the console agrees that at least that many tests passed.
    $ok = $false
    $ran = Get-SummaryCount @($run.Output | ForEach-Object { "$_" }) 'PassedOfPassed'
    if ($run.Code -eq 0 -and $ran -ge $names.Count) {
        $rr = Read-Trx $retryPath $retryStart $true 1000
        if ($rr -and $rr.Results.Count -gt 0) {
            $notPassed = @($rr.Results | Where-Object { $_.Outcome -cne 'Passed' })
            $passedNames = New-Object System.Collections.Generic.List[string]
            foreach ($r in $rr.Results) { if (-not $passedNames.Contains($r.Name)) { $passedNames.Add($r.Name) } }
            $same = ($passedNames.Count -eq $names.Count)
            foreach ($n in $names) { if (-not $passedNames.Contains($n)) { $same = $false } }
            if ($notPassed.Count -gt 0) { Write-FlakyLog "retry result not Passed: $($notPassed[0].Name) ($($notPassed[0].Outcome))" }
            elseif (-not $same) { Write-FlakyLog 'retry passed tests differ from the failed names' }
            else { $ok = $true }
        }
        else { Write-FlakyLog 'retry trx missing, unreadable or empty' }
    }
    return [pscustomobject]@{ Run = $run; Names = @($names); Passed = $ok }
}

# Dev-loop timing log: one tab-separated line per test run in the DEV data dir (never the product dir RyzhukAssistant).
# Best effort: a failure to write must not fail the gate.
function Write-GateTime([string]$stage, $result, [string[]]$slowest) {
    try {
        $dir = Join-Path $env:LOCALAPPDATA 'RyzhukAssistant-dev'
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        $counts = @($result.Output | Where-Object { $_ -match '^(Passed|Failed)!\s+-' })
        $passed = ''
        $failedCount = ''
        if ($counts.Count -gt 0) {
            if ($counts[0] -match 'Passed:\s*(\d+)') { $passed = $Matches[1] }
            if ($counts[0] -match 'Failed:\s*(\d+)') { $failedCount = $Matches[1] }
        }
        $minutes = [string]::Format([Globalization.CultureInfo]::InvariantCulture, '{0:N2}', $result.Seconds / 60)
        $names = ($slowest | ForEach-Object { ($_ -replace '\s+', ' ').Trim() }) -join ';'
        $line = (@([DateTime]::Now.ToString('s'), $stage, $minutes, $passed, $failedCount, $names, "$Filter")) -join "`t"
        Add-Content -Path (Join-Path $dir 'gate-times.tsv') -Value $line -Encoding utf8
    }
    catch { Add-Content -Path $log -Value "gate-times.tsv not written: $($_.Exception.Message)" }
}

# PROC2: <git-common-dir>/last-gate.json after every run that built or tested (see the header). Atomic (temp file + replace); best effort:
# a failure to write is logged and NEVER changes the exit code of the gate.
function Write-LastGate([string]$result, $passed, $failedCount) {
    $tmpFile = $null
    try {
        if (-not $commonDir) { return }
        $head = $null
        $ErrorActionPreference = 'Continue'
        $h = @(& git -C $root rev-parse HEAD 2>$null)[0]
        if ($LASTEXITCODE -eq 0 -and $h) { $head = "$h".Trim() }
        $ErrorActionPreference = 'Stop'
        $doc = [ordered]@{
            tree      = Get-HeadTree
            head      = $head
            stage     = $Stage
            result    = $result
            passed    = $passed
            failed    = $failedCount
            seconds   = [math]::Round(([DateTime]::UtcNow - $scriptStart).TotalSeconds, 1)
            log       = $log
            timestamp = [DateTime]::UtcNow.ToString('o')
            filter    = $(if ($Filter) { $Filter } else { $null })
            clean     = [bool](Test-CleanTree)
        }
        $json = $doc | ConvertTo-Json -Compress
        $target = Join-Path $commonDir 'last-gate.json'
        $tmpFile = Join-Path $commonDir ('last-gate.json.{0}.tmp' -f [Guid]::NewGuid().ToString('N'))
        [IO.File]::WriteAllText($tmpFile, $json, (New-Object Text.UTF8Encoding($false)))
        if (Test-Path -LiteralPath $target -PathType Leaf) { [IO.File]::Replace($tmpFile, $target, [NullString]::Value) } else { [IO.File]::Move($tmpFile, $target) }
        $tmpFile = $null
    }
    catch { try { Add-Content -Path $log -Value "last-gate.json not written: $($_.Exception.Message)" } catch { } }
    finally { if ($tmpFile) { try { Remove-Item -LiteralPath $tmpFile -Force -ErrorAction SilentlyContinue } catch { } } }
}

# Pass/fail counts of a dotnet test summary line ("Passed!  - Failed: 0, Passed: 10 ..."), or $null when absent.
function Get-TestCounts($output) {
    $line = @($output | Where-Object { $_ -match '^(Passed|Failed)!\s+-' })[0]
    $p = $null; $f = $null
    if ($line) {
        if ($line -match 'Passed:\s*(\d+)') { $p = [int]$Matches[1] }
        if ($line -match 'Failed:\s*(\d+)') { $f = [int]$Matches[1] }
    }
    return [pscustomobject]@{ Passed = $p; Failed = $f }
}

# MSBuild/Roslyn/VBCSCompiler servers outlive the test run and hold RAM: stop them (-nodeReuse:false only covers MSBuild nodes).
function Stop-BuildServers {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $out = & dotnet build-server shutdown 2>&1 | ForEach-Object { "$_" }
        Add-Content -Path $log -Value "===== build-server shutdown (exit $LASTEXITCODE)", $out
    }
    catch { }
    finally { $ErrorActionPreference = $previous }
}

# PROC1127D-B: asks scripts/pick-reviewer.ps1 (the one shared security-path router) about the changed paths, in a child shell because it calls exit.
# Returns 'security' (first line revisore-sicurezza or both), 'clean' (first line revisore-codice) or 'failed' (anything else: fail closed).
function Get-SecurityVerdict([string[]]$paths) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $hostExe = (Get-Process -Id $PID).Path
        $hostPre = @()
        # A `dotnet tool` pwsh runs as `dotnet <PSHOME>/pwsh.dll`: the host executable then needs the dll as its first argument.
        if ((Split-Path $hostExe -Leaf) -match '^dotnet(\.exe)?$') { $hostPre = @((Join-Path $PSHOME 'pwsh.dll')) }
        # Defense in depth: a leading './' keeps a name such as -SkillPath:x from ever binding as a pick-reviewer parameter (it strips './' itself).
        $safePaths = @($paths | ForEach-Object { './' + $_ })
        $lines = @(& $hostExe @hostPre -NoProfile -File (Join-Path $PSScriptRoot 'pick-reviewer.ps1') @safePaths 2>$null | ForEach-Object { "$_" })
        if ($LASTEXITCODE -ne 0 -or $lines.Count -eq 0) { return 'failed' }
        $first = $lines[0].Trim()
        if ($first -eq 'revisore-sicurezza' -or $first -eq 'both') { return 'security' }
        if ($first -eq 'revisore-codice') { return 'clean' }
        return 'failed'
    }
    catch { return 'failed' }
    finally { $ErrorActionPreference = $previous }
}

# Files changed against $ImpactBase (merge-base, committed) plus the working tree (staged, unstaged, untracked), mapped by select-tests.ps1.
# Output "FILTER <expr>", "NONE <why>" or "FULL <why>"; any git problem falls back to FULL (more tests, never fewer).
function Get-ChangedSelection {
    $ErrorActionPreference = 'Continue'
    $files = [System.Collections.Generic.HashSet[string]]::new()
    # PROC1127D-FIX2: both lists are read NUL-separated (-z): names are never quoted or escaped and, with --no-renames, a rename is a delete plus an add
    # (both paths listed), so a name that merely contains ' -> ' is never split as a rename record.
    $committed = @(& git -C $root diff --name-only -z --no-renames "$ImpactBase...HEAD" 2>$null | ForEach-Object { "$_" })
    if ($LASTEXITCODE -ne 0) { return "FULL cannot diff against '$ImpactBase'" }
    foreach ($f in ($committed -join "`n") -split "`0") { if ($f) { [void]$files.Add($f) } }
    $status = @(& git -C $root status --porcelain=v1 -z --untracked-files=all --no-renames 2>$null | ForEach-Object { "$_" })
    if ($LASTEXITCODE -ne 0) { return 'FULL cannot read git status' }
    foreach ($rec in ($status -join "`n") -split "`0") {
        if (-not $rec) { continue }
        # A status record is 'XY<space><path>'; anything shorter is unreadable: fail closed.
        if ($rec.Length -lt 4 -or $rec[2] -ne ' ') { return 'FULL cannot read git status' }
        [void]$files.Add($rec.Substring(3))
    }
    if ($files.Count -eq 0) { return 'NONE no changes against ' + $ImpactBase }
    # PROC1127D-FIX1: repository names are data. A name that could bind as a parameter of the child script (leading '-'), that the child would split
    # (',', CR, LF) or that looks like git's quoted form (leading quote) is never classified: fail closed.
    # PROC1127D-FIX3: with -z git no longer escapes, so a backslash is a real character (pick-reviewer turns it into a slash and could pop a directory):
    # ANY backslash is refused (the old allowance for a backslash plus digit was written for octal escapes and outlived them).
    # PROC1127D-FIX2: a name holding ' -> ' is refused too (defense in depth: it imitates a rename record).
    foreach ($f in $files) {
        if ($f -match '^[-"]' -or $f -match '[,\r\n\0]' -or $f.Contains('\') -or $f.Contains(' -> ')) { return 'FULL unsafe file name' }
    }
    # PROC1127D-B: the security check runs BEFORE the selector; a security path (or any failure of the check) means the whole fast tier.
    $sec = Get-SecurityVerdict @($files)
    if ($sec -eq 'security') { return 'FULL security path changed' }
    if ($sec -ne 'clean') { return 'FULL security check failed' }
    $out = @(& (Join-Path $PSScriptRoot 'select-tests.ps1') -Root $root -Changed @($files) | ForEach-Object { "$_" })
    if ($out.Count -ne 1) { return 'FULL selector returned no single line' }
    return $out[0]
}

$failed = $false
$lgPassed = $null
$lgFailed = $null
# Tree and cleanliness as they are BEFORE the stages run: that is what a green full gate proves.
$startTree = $null
if ($fullGate -and (Test-CleanTree)) { $startTree = Get-HeadTree }

if ($Stage -eq 'lint' -or (-not $NoLint -and $Stage -in 'all', 'build', 'fast', 'test')) {
    $lintOutput = @(& (Join-Path $PSScriptRoot 'lint-tests.ps1') | ForEach-Object { "$_" })
    $lintCode = $LASTEXITCODE
    $lintOutput | ForEach-Object { Write-Output $_ }
    if ($lintCode -ne 0 -or $lintOutput.Count -eq 0 -or $lintOutput[0] -ne 'LINT PASS') { exit 1 }
    if ($Stage -eq 'lint') { exit 0 }
}

# Iteration only (never a merge gate): dotnet-tia runs just the tests the diff against $ImpactBase can affect.
if ($Stage -eq 'impact') {
    $ErrorActionPreference = 'Continue'
    Push-Location $root
    try {
        $tr = Invoke-Dotnet 'tool-restore' @('tool', 'restore')
        if ($tr.Code -ne 0) { Write-Output "IMPACT FAIL: dotnet tool restore"; Write-Capped $tr.Output; Write-Output "Full log: $log"; exit 1 }
        $ir = Invoke-Dotnet 'tia-run' @('tia', 'run', '--base', $ImpactBase)
    }
    finally { Pop-Location }
    Write-Capped ($ir.Output | Select-Object -Last 40)
    Write-Output "IMPACT $(if ($ir.Code -eq 0) { 'PASS' } else { 'FAIL' }) ($($ir.Seconds)s, iteration only, not a merge gate)"
    Write-Output "Full log: $log"
    exit $(if ($ir.Code -eq 0) { 0 } else { 1 })
}

# PROC-AUTO1-A: 'all'/'test' take the machine-wide lock BEFORE the restore/build (free-RAM wait first, outside the lock) and keep it until the
# test run and the build-server shutdown are over; 'build'/'fast' wait while a gate holds it. Released at every exit below (failed restore/build:
# explicit; test block: its finally).
$gateLock = $null
if ($Stage -in 'all', 'test' -and -not $ShowFilter) { Wait-FreeRam; $gateLock = Enter-TestLock }
elseif ($Stage -in 'build', 'fast') { Wait-GateIdle }
# GATESTALE1: tests must not run on binaries older than the sources (exit 6, nothing tested). Before the build slot, so its exits never hold one.
if ($Stage -in 'test', 'fast' -and -not $ShowFilter) { Invoke-StaleGuard $gateLock }
$script:buildSlotPath = Enter-BuildSlot   # PROC1127D: after the gate lock (test) or the idle wait (build/fast); $null for the other stages

if (-not $NoRestore -and $Stage -in 'all', 'build') {
    $r = Invoke-Dotnet 'restore' (@('restore', $solution, '--verbosity', 'quiet', '-nodeReuse:false') + $buildNodeArgs)
    if ($r.Code -ne 0) {
        Write-Output "RESTORE FAIL ($($r.Seconds)s)"
        Write-Capped ($r.Output | Where-Object { $_ -match 'error' } | Sort-Object -Unique)
        Write-Output "Full log: $log"
        Write-LastGate 'fail' $null $null
        Exit-BuildSlot
        Exit-TestLock $gateLock
        exit 1
    }
    Write-Output "RESTORE PASS ($($r.Seconds)s)"
}

if ($Stage -in 'all', 'build') {
    $buildArgs = @('build', $solution, '--configuration', 'Release', '--no-restore', '--verbosity', 'quiet', '-nologo', '-clp:NoSummary', '-nodeReuse:false') + $buildNodeArgs
    $b = Invoke-Dotnet 'build' $buildArgs
    # Diagnostics are printed per project and again in the summary: keep each once, strip the project suffix.
    $diag = $b.Output | Where-Object { $_ -match ': (error|warning) [A-Z]+\d+' } |
        ForEach-Object { ($_ -replace '\s+\[[^\]]+\.csproj[^\]]*\]$', '').Replace($root + '\', '') } |
        Sort-Object -Unique
    $errors = @($diag | Where-Object { $_ -match ': error ' }).Count
    $warnings = @($diag | Where-Object { $_ -match ': warning ' }).Count
    if ($b.Code -ne 0) {
        Write-Output "BUILD FAIL ($($b.Seconds)s): $errors errors, $warnings warnings"
        if ($diag.Count -eq 0) { $diag = $b.Output | Select-Object -Last 20 }
        Write-Capped $diag
        Write-Output "Full log: $log"
        Write-LastGate 'fail' $null $null
        Exit-BuildSlot
        Exit-TestLock $gateLock
        exit 1
    }
    Write-Output "BUILD PASS ($($b.Seconds)s): 0 errors, $warnings warnings"
    Exit-BuildSlot   # the build stage is over: free the slot (the test block releases its own in its finally)
}

# GATERAM2: one staged pass = one dotnet test run with its own trx (GUID name) and its own flaky retry (F4). Green only when the run (or
# its retry) passed AND its console summary line is readable (silent truncation is never success).
function Invoke-TestPass([string]$label, [string]$passFilter) {
    $name = "ryzhuk-verify-{0:yyyyMMdd-HHmmss}-{1}.trx" -f @((Get-Date), [Guid]::NewGuid().ToString('N'))
    $path = Join-Path $trxDir $name
    $start = Get-Date
    $run = Invoke-Dotnet "test $label" ($testCommon + @('--logger', "trx;LogFileName=$name", '--results-directory', $trxDir, '--filter', $passFilter))
    $re = $null
    if ($run.Code -ne 0) { $re = Invoke-FlakyRetry $run $path $start $testCommon $trxDir }
    $counts = Get-TestCounts $run.Output
    $seconds = $run.Seconds
    if ($re) { $seconds += $re.Run.Seconds }
    # GATERAM2FIX1: EMPTY = the filter selected no test: exit 0, no (Passed|Failed)! line and a line that IS the VSTest no-match message
    # (column 0, filter in backticks, ` in <assembly>`). Never inferred from the exit code alone; exit 0 with neither line stays unreadable.
    $hasSummary = @($run.Output | Where-Object { $_ -match '^(Passed|Failed)!\s+-' }).Count -gt 0
    $noMatch = @($run.Output | Where-Object { $_ -cmatch '^No test matches the given testcase filter `[^`]+` in \S.*$' }).Count -gt 0
    return [pscustomobject]@{
        Label = $label; Run = $run; Retried = $re; Trx = $path; Counts = $counts; Seconds = [math]::Round($seconds, 1)
        Summary = @($run.Output | Where-Object { $_ -match '^(Passed|Failed)!\s+-' -or $_ -match 'Total tests:' })
        Green = (($run.Code -eq 0 -or ($re -and $re.Passed)) -and $null -ne $counts.Passed)
        Empty = ($run.Code -eq 0 -and -not $hasSummary -and $noMatch)
    }
}

if ($Stage -in 'all', 'test', 'fast') {
    try {
        # A GUID suffix: two runs in the same second never share a trx, and a trx of another run can never be mistaken for this one.
        $trxName = "ryzhuk-verify-{0:yyyyMMdd-HHmmss}-{1}.trx" -f @((Get-Date), [Guid]::NewGuid().ToString('N'))
        $trxDir = [IO.Path]::GetTempPath().TrimEnd('\')
        $trx = Join-Path $trxDir $trxName
        $testCommon = @('test', $solution, '--configuration', 'Release', '--no-build', '--verbosity', 'quiet', '-nologo', '-nodeReuse:false', '--logger', 'console;verbosity=minimal')
        $testArgs = $testCommon + @('--logger', "trx;LogFileName=$trxName", '--results-directory', $trxDir)
        # The fast tier skips every class tagged [Trait("Category","Slow")] (real git / processes / Kestrel hosts).
        $effectiveFilter = $Filter
        if ($Stage -eq 'fast') {
            $effectiveFilter = if ($Filter) { "(Category!=Slow)&($Filter)" } else { 'Category!=Slow' }
        }
        # The Eval suite (golden cases, scripts/eval.ps1) never runs in the gate or the fast tier; only an explicit Category=Eval filter runs it.
        if ($Filter -notlike '*Category=Eval*') {
            $effectiveFilter = if ($effectiveFilter) { "($effectiveFilter)&(Category!=Eval)" } else { 'Category!=Eval' }
        }
        # The AuditRed classes (namespace segment .AuditRed.) are intentionally RED until CLOUD-C3 fixes the findings: excluded everywhere
        # unless -Filter names AuditRed as a namespace/class term (AuditRed followed by a non-lowercase character, so AuditRedirect does not count).
        if ($Filter -cnotmatch '(?<![A-Za-z0-9_])AuditRed(?![a-z])') {
            $effectiveFilter = if ($effectiveFilter) { "($effectiveFilter)&(FullyQualifiedName!~.AuditRed.)" } else { 'FullyQualifiedName!~.AuditRed.' }
        }
        if ($ShowFilter) { Write-Output "FILTER $effectiveFilter"; exit 0 }
        # -Changed (iteration only): run just the test classes that mention the types of the files changed vs $ImpactBase.
        if ($Stage -eq 'fast' -and $Changed) {
            $selection = Get-ChangedSelection
            Write-Output "CHANGED $selection"
            if ($selection -like 'FULL*') { Write-Output "FAST CHANGED: fallback full ($($selection.Substring(4).Trim()))" }
            elseif ($selection -like 'FILTER *') { Write-Output "FAST CHANGED: $(@($selection.Substring(7) -split '\|' | Where-Object { $_ }).Count) classes" }
            elseif ($selection -like 'NONE*') { Write-Output "FAST CHANGED: 0 classes ($($selection.Substring(4).Trim()))" }
            if ($selection -like 'NONE*') {
                Write-Output 'TEST SKIP fast (no code changed; iteration only, not a merge gate)'
                Write-Output "Full log: $log"
                Write-LastGate 'pass' $null $null
                exit 0
            }
            if ($selection -like 'FILTER *') { $effectiveFilter = "($effectiveFilter)&($($selection.Substring(7)))" }
        }
        if ($effectiveFilter) { $testArgs += @('--filter', $effectiveFilter) }
        # -Coverage: partial runs would under-report, so only the whole fast tier is measured (fail-closed otherwise).
        $coverageStart = Get-Date
        if ($Coverage) {
            if ($Stage -ne 'fast' -or $Filter -or $Changed) { Write-Output 'COVERAGE FAIL: -Coverage needs -Stage fast without -Filter/-Changed (a partial run would under-report)'; Write-LastGate 'fail' $null $null; exit 1 }
            $testArgs += @('--collect', 'XPlat Code Coverage')
        }
        # GATERAM2: decide on the free RAM read now (after the build / the lock): below -StageBelowMB or unreadable = two passes.
        $stagedWhy = $null
        if ($Stage -in 'all', 'test' -and $StageBelowMB -gt 0) {
            $freeNow = Get-FreeRamMB
            if ($null -eq $freeNow) { $stagedWhy = 'free unreadable' }
            elseif ($freeNow -lt $StageBelowMB) { $stagedWhy = "free $freeNow MB < $StageBelowMB MB" }
        }
        if ($stagedWhy) {
            Write-Output "STAGED tests: $stagedWhy, passes Category!=Slow then Category=Slow"
            $base = if ($effectiveFilter) { "($effectiveFilter)&" } else { '' }
            # GATERAM2FIX1: with -Filter an EMPTY pass counts green 0/0 (Slow is per class); a full gate (no -Filter) needs both summaries.
            $noFilter = [string]::IsNullOrEmpty($Filter)
            $passes = @(Invoke-TestPass 'Category!=Slow' "${base}(Category!=Slow)")
            if ($passes[0].Green -or ($passes[0].Empty -and -not $noFilter)) { $passes += @(Invoke-TestPass 'Category=Slow' "${base}(Category=Slow)") }
            $secs = [math]::Round(($passes | Measure-Object -Property Seconds -Sum).Sum, 1)
            $okPasses = @($passes | Where-Object { $_.Green -or ($_.Empty -and -not $noFilter) })
            $ranPasses = @($passes | Where-Object { $_.Green })
            $allGreen = ($passes.Count -eq 2 -and $okPasses.Count -eq 2 -and $ranPasses.Count -ge 1)
            $flakyNames = @($passes | Where-Object { $_.Retried -and $_.Retried.Passed } | ForEach-Object { $_.Retried.Names })
            $bad = $passes[$passes.Count - 1]   # a failing pass is always the last one run
            $emptyNote = if ($ranPasses.Count -lt 2) { ', 1 empty' } else { '' }
            if ($allGreen -and $flakyNames.Count -gt 0) { Write-Output "TEST PASS (flaky retried: $($flakyNames -join ', '))" }
            elseif ($allGreen) { Write-Output "TEST PASS (${secs}s, 2 staged passes$emptyNote)" }
            else {
                $failed = $true
                $why = if ($bad.Empty -and $noFilter) { 'no test selected (a full gate needs both categories)' }
                    elseif ($bad.Empty) { 'no test selected' }
                    elseif ($bad.Run.Code -eq 0 -or ($bad.Retried -and $bad.Retried.Passed)) { 'summary unreadable' } else { 'failed' }
                $notRun = if ($passes.Count -lt 2) { '; pass 2 Category=Slow not run' } else { '' }
                Write-Output "TEST FAIL (${secs}s, staged: pass $($passes.Count) $($bad.Label) $why$notRun)"
            }
            for ($i = 0; $i -lt $passes.Count; $i++) {
                $p = $passes[$i]
                if ($p.Empty -and -not $noFilter) { Write-Output "pass $($i + 1) $($p.Label): empty, no test matches the filter ($($p.Seconds)s)"; continue }
                Write-Output "pass $($i + 1) $($p.Label): $(if ($p.Green) { 'green' } else { 'FAIL' }) ($($p.Seconds)s)"
                if ($p.Green) {
                    $p.Summary | ForEach-Object { Write-Output $_ }
                    if ($p.Retried) { $p.Retried.Run.Output | Where-Object { $_ -match '^(Passed|Failed)!\s+-' } | ForEach-Object { Write-Output $_ } }
                    continue
                }
                $pf = @($p.Run.Output | Where-Object { $_ -match '^\s*Failed\s+\S' -or $_ -match '^\s*(Error Message|Assert\.|Expected|Actual)' })
                Write-Capped (@($pf) + @($p.Summary))
                if ($p.Summary.Count -eq 0 -and $pf.Count -eq 0) { Write-Capped ($p.Run.Output | Select-Object -Last 25) }
                if ($p.Retried -and -not $p.Retried.Passed) { Write-Output "FLAKY retry also failed: $($p.Retried.Names -join ', ')" }
            }
            # One record for both passes: counts are the sums of the passes that ran tests (an EMPTY pass adds nothing; unknown if a pass
            # that ran has no readable summary).
            $lgPassed = 0; $lgFailed = 0
            foreach ($p in @($passes | Where-Object { -not $_.Empty })) {
                if ($null -eq $lgPassed -or $null -eq $p.Counts.Passed) { $lgPassed = $null } else { $lgPassed += $p.Counts.Passed }
                if ($null -eq $lgFailed -or $null -eq $p.Counts.Failed) { $lgFailed = $null } else { $lgFailed += $p.Counts.Failed }
            }
            $slowest = @()
            foreach ($p in @($passes | Where-Object { -not $_.Empty })) { $slowest += @(Get-SlowestTests $p.Trx 10) }
            if ($slowest.Count -gt 0) {
                Write-Output 'SLOWEST 10 per pass:'
                $slowest | ForEach-Object { Write-Output $_ }
            }
            $word = if ($allGreen) { 'Passed' } else { 'Failed' }
            Write-GateTime $Stage ([pscustomobject]@{ Output = @("${word}!  - Failed: $lgFailed, Passed: $lgPassed"); Seconds = $secs }) $slowest
        }
        else {
            $retried = $null
            $testStart = Get-Date
            $t = Invoke-Dotnet 'test' $testArgs
            # F4: at most ONE retry per run, only of registered flaky tests, never with -Coverage (it needs the whole run); under the same lock.
            if ($t.Code -ne 0 -and -not $Coverage) { $retried = Invoke-FlakyRetry $t $trx $testStart $testCommon $trxDir }
            $summary = $t.Output | Where-Object { $_ -match '^(Passed|Failed)!\s+-' -or $_ -match 'Total tests:' }
            $failures = $t.Output | Where-Object { $_ -match '^\s*Failed\s+\S' -or $_ -match '^\s*(Error Message|Assert\.|Expected|Actual)' }
            if ($retried -and $retried.Passed) {
                Write-Output "TEST PASS (flaky retried: $($retried.Names -join ', '))"
                $retried.Run.Output | Where-Object { $_ -match '^(Passed|Failed)!\s+-' } | ForEach-Object { Write-Output $_ }
                $t = [pscustomobject]@{ Name = $t.Name; Code = 0; Output = $t.Output; Seconds = [math]::Round($t.Seconds + $retried.Run.Seconds, 1) }
            }
            elseif ($t.Code -ne 0) {
                $failed = $true
                Write-Output "TEST FAIL ($($t.Seconds)s)"
                Write-Capped (@($failures) + @($summary))
                if (-not $summary -and -not $failures) { Write-Capped ($t.Output | Select-Object -Last 25) }
                if ($retried) { Write-Output "FLAKY retry also failed: $($retried.Names -join ', ')" }
            }
            else {
                $label = if ($Stage -eq 'fast') { 'TEST PASS fast' } else { 'TEST PASS' }
                Write-Output "$label ($($t.Seconds)s)"
                $summary | ForEach-Object { Write-Output $_ }
            }
            if ($Coverage -and $t.Code -eq 0) {
                $report = Get-ChildItem -Path $trxDir -Recurse -Filter 'coverage.cobertura.xml' -File -ErrorAction SilentlyContinue |
                    Where-Object { $_.LastWriteTime -ge $coverageStart } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
                if (-not $report) { $failed = $true; Write-Output 'DIFF COVERAGE FAIL: the test run produced no coverage.cobertura.xml' }
                else {
                    $cg = @(& (Join-Path $PSScriptRoot 'coverage-gate.ps1') -Repo $root -Cobertura $report.FullName -Base $ImpactBase | ForEach-Object { "$_" })
                    if ($LASTEXITCODE -ne 0) { $failed = $true }
                    $cg | ForEach-Object { Write-Output $_ }
                }
            }
            $slowest = Get-SlowestTests $trx 10
            if ($slowest.Count -gt 0) {
                Write-Output 'SLOWEST 10:'
                $slowest | ForEach-Object { Write-Output $_ }
            }
            Write-GateTime $Stage $t $slowest
            $lgCounts = Get-TestCounts $t.Output
            $lgPassed = $lgCounts.Passed
            $lgFailed = $lgCounts.Failed
        }
    }
    finally { Exit-BuildSlot; Stop-BuildServers; Exit-TestLock $gateLock }   # the lock is released only after the servers are stopped, so the next gate never loses its servers
}

# SBOM1: the 'sbom' stage, and a full gate ('all', no -Filter) after green tests, writes artifacts/sbom/bom.json (no build, no lock).
# Runs before the gated-tree record below so a failed SBOM never marks the tree as gated.
if ($Stage -eq 'sbom' -or ($fullGate -and -not $failed)) {
    $sb = @(& (Join-Path $PSScriptRoot 'sbom.ps1') | ForEach-Object { "$_" })
    $sbCode = $LASTEXITCODE
    $sb | ForEach-Object { Write-Output $_ }
    if ($sbCode -ne 0) { $failed = $true; Write-Output 'SBOM stage FAILED' }
}

# Remember the tree of a passed full gate, but only if nothing is uncommitted: the hash must describe what was tested.
if ($fullGate -and -not $failed -and $gatedFile -and $startTree -and (Test-CleanTree) -and ((Get-HeadTree) -eq $startTree)) {
    $recorded = @()
    if (Test-Path $gatedFile) { $recorded = @(Get-Content $gatedFile | Where-Object { $_ }) }
    $recorded = @(@($recorded) + $startTree | Select-Object -Last 50)
    Set-Content -Path $gatedFile -Value $recorded -Encoding ascii
}

Write-Output "Full log: $log"
if ($Stage -ne 'sbom') { Write-LastGate $(if ($failed) { 'fail' } else { 'pass' }) $lgPassed $lgFailed }   # SBOM2: the sbom stage built and tested nothing, so it never replaces the last real gate record
if ($failed) {
    Write-Output "Shrink the failure first: powershell -NoProfile -File scripts/summarize-failure.ps1 -Log `"$log`" (<= 20 lines, local model with tail fallback)"
    exit 1
}
exit 0
