<#
.SYNOPSIS
  Self-test of the machine-wide build-slot semaphore in scripts/verify.ps1 (PROC1127D-A): the stages build/fast/test take one of N
  slot files (ryzhuk-build-slot-<k>.txt in the temp folder, created with FileMode.CreateNew) before restore/build/test.
.DESCRIPTION
  Everything runs under a private folder in the temp dir: a throwaway git repo with a copy of verify.ps1, a fake `dotnet.ps1` first in
  PATH (logs every call with the lock and slot file counts at that moment; never builds), a private TEMP/TMP/TMPDIR/LOCALAPPDATA
  (non-ASCII folder name), RYZHUK_SELFTEST=1 with a private RYZHUK_VERIFY_LOCK_NAME and a small lock-timeout seam. Slot holders are
  helper processes started by this test. Runs on Windows PowerShell 5.1 and on pwsh (Linux); the child exe is the one running this
  script. Never touches the real data dir, the real ledger or another worktree. PASS/FAIL per case, `ALL PASS` and exit 0, else exit 1.
#>
$ErrorActionPreference = 'Stop'
$verifySrc = Join-Path (Split-Path $PSScriptRoot -Parent) 'verify.ps1'
$ledgerSrc = Join-Path (Split-Path $PSScriptRoot -Parent) 'gate-ledger.ps1'
$psExe = (Get-Process -Id $PID).Path
# A dotnet-tool install of pwsh runs as `dotnet pwsh.dll`: its process path is dotnet, not a launcher that takes -File. Use the launcher on PATH then.
if ([IO.Path]::GetFileNameWithoutExtension($psExe) -notin 'pwsh', 'powershell') {
    $cmd = Get-Command pwsh -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $cmd) { Write-Host 'FAIL cannot find a pwsh launcher'; exit 1 }
    $psExe = $cmd.Source
}
$script:fails = 0
$script:started = New-Object System.Collections.Generic.List[object]
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Host ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}

$base = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-vslot-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$repo = Join-Path $base 'repo'
$fakeBin = Join-Path $base 'fakebin'
$work = Join-Path $base 'work'
$childTemp = Join-Path $base ('tmp-s' + [char]0x00E9 + 'lftest')   # non-ASCII TEMP: slot files, lock file and logs live here
$childLad = Join-Path $base 'localappdata'
foreach ($d in $repo, (Join-Path $repo 'scripts'), $fakeBin, $work, $childTemp, $childLad) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
$verify = Join-Path (Join-Path $repo 'scripts') 'verify.ps1'
Copy-Item -LiteralPath $verifySrc -Destination $verify
Copy-Item -LiteralPath $ledgerSrc -Destination (Join-Path (Join-Path $repo 'scripts') 'gate-ledger.ps1')

$fakeDotnet = @'
$verb = if ($args.Count -gt 0) { [string]$args[0] } else { '' }
$held = Test-Path -LiteralPath $env:FAKE_LOCKINFO
$slots = @(Get-ChildItem -LiteralPath $env:FAKE_SLOTDIR -Filter 'ryzhuk-build-slot-*' -ErrorAction SilentlyContinue).Count
Add-Content -LiteralPath $env:FAKE_LOG -Value ("{0} START {1} lock={2} slots={3}" -f $env:FAKE_RUN, $verb, $held, $slots) -Encoding UTF8
if ($verb -eq 'test') { Write-Output 'Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1' }
if ($env:FAKE_FAIL_VERB -and $env:FAKE_FAIL_VERB -ceq $verb) { exit 1 }
exit 0
'@
[IO.File]::WriteAllText((Join-Path $fakeBin 'dotnet.ps1'), $fakeDotnet, (New-Object Text.UTF8Encoding($true)))

# Slot holder: creates the slot file with ITS OWN pid (CreateNew), signals ready, keeps it until the release file appears, then deletes it.
$slotHolder = @'
param([string]$Slot, [string]$Ready, [string]$Release)
$fs = New-Object IO.FileStream($Slot, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
$b = [Text.Encoding]::ASCII.GetBytes(("{0}|{1:o}|holder" -f $PID, [DateTime]::UtcNow))
$fs.Write($b, 0, $b.Length); $fs.Dispose()
Set-Content -LiteralPath $Ready -Value $PID   # the real pid of this process (a launcher exe may sit between us and Start-Process)
$end = [DateTime]::UtcNow.AddSeconds(120)
while (-not (Test-Path -LiteralPath $Release) -and [DateTime]::UtcNow -lt $end) { Start-Sleep -Milliseconds 100 }
Remove-Item -LiteralPath $Slot -Force -ErrorAction SilentlyContinue
'@
$slotHolderPath = Join-Path $work 'slotholder.ps1'
[IO.File]::WriteAllText($slotHolderPath, $slotHolder, (New-Object Text.UTF8Encoding($true)))

# Gate-lock holder: holds the named test-lock mutex (private name) and writes the holder file, like a running gate.
$lockHolder = @'
param([string]$LockName, [string]$Ready, [string]$Release, [string]$Info)
$m = New-Object System.Threading.Mutex($false, ('Local\RyzhukAssistantVerifyTest-' + $LockName))
$got = $false
try { $got = $m.WaitOne(30000) } catch [System.Threading.AbandonedMutexException] { $got = $true }
if (-not $got) { exit 3 }
Set-Content -LiteralPath $Info -Value ("{0}|{1:o}|holder" -f $PID, [DateTime]::UtcNow) -Encoding ascii
Set-Content -LiteralPath $Ready -Value 'ready'
$end = [DateTime]::UtcNow.AddSeconds(120)
while (-not (Test-Path -LiteralPath $Release) -and [DateTime]::UtcNow -lt $end) { Start-Sleep -Milliseconds 100 }
Remove-Item -LiteralPath $Info -Force -ErrorAction SilentlyContinue
$m.ReleaseMutex()
'@
$lockHolderPath = Join-Path $work 'lockholder.ps1'
[IO.File]::WriteAllText($lockHolderPath, $lockHolder, (New-Object Text.UTF8Encoding($true)))

# the full gate ('all', no -Filter) ends with the sbom stage: a stub keeps the case about slots only
[IO.File]::WriteAllText((Join-Path (Join-Path $repo 'scripts') 'sbom.ps1'), "exit 0`n", (New-Object Text.UTF8Encoding($false)))

# a dirty tree: a full gate is then neither refused as "already gated" nor recorded
$ep = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
& git -C $repo init -q 2>&1 | Out-Null
& git -C $repo add -A 2>&1 | Out-Null
& git -C $repo -c user.name=selftest -c user.email=selftest@example.invalid commit -q -m init 2>&1 | Out-Null
$ErrorActionPreference = $ep
Set-Content -LiteralPath (Join-Path $repo 'dirty.txt') -Value 'dirty' -Encoding ascii

$isWin = ([Environment]::OSVersion.Platform -eq 'Win32NT')
function Q([string]$s) { return '"' + $s + '"' }
$script:envNames = 'RYZHUK_SELFTEST', 'RYZHUK_VERIFY_LOCK_NAME', 'RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS', 'RYZHUK_VERIFY_FREERAM_MB', 'RYZHUK_VERIFY_FREERAM_SEQ',
    'RYZHUK_VERIFY_BUILD_SLOTS', 'FAKE_LOG', 'FAKE_LOCKINFO', 'FAKE_SLOTDIR', 'FAKE_RUN', 'FAKE_FAIL_VERB', 'TEMP', 'TMP', 'TMPDIR', 'LOCALAPPDATA', 'PATH'
$script:counter = 0

# Starts `<this exe> -NoProfile -File <script> <args>` with the sandbox environment plus $envSet; returns a handle.
function Start-Child([string]$script, [string[]]$a, [hashtable]$envSet, [string]$tag) {
    $script:counter++
    $out = Join-Path $work ("{0}-{1}.out" -f $script:counter, $tag)
    $err = Join-Path $work ("{0}-{1}.err" -f $script:counter, $tag)
    $saved = @{}
    foreach ($n in $script:envNames) { $saved[$n] = [Environment]::GetEnvironmentVariable($n) }
    $keep = 'PATH', 'TEMP', 'TMP', 'TMPDIR', 'LOCALAPPDATA'
    try {
        foreach ($n in $script:envNames) { if ($keep -notcontains $n) { [Environment]::SetEnvironmentVariable($n, $null) } }
        foreach ($n in 'TEMP', 'TMP', 'TMPDIR') { [Environment]::SetEnvironmentVariable($n, $childTemp) }
        [Environment]::SetEnvironmentVariable('LOCALAPPDATA', $childLad)
        [Environment]::SetEnvironmentVariable('PATH', ($fakeBin + [IO.Path]::PathSeparator + $saved['PATH']))
        foreach ($k in $envSet.Keys) { [Environment]::SetEnvironmentVariable($k, [string]$envSet[$k]) }
        $argLine = (@('-NoProfile', '-File', (Q $script)) + @($a | ForEach-Object { if ($_ -match '\s') { Q $_ } else { $_ } })) -join ' '
        $sp = @{ FilePath = $psExe; ArgumentList = $argLine; RedirectStandardOutput = $out; RedirectStandardError = $err; PassThru = $true }
        if ($isWin) { $sp['WindowStyle'] = 'Hidden' }
        $p = Start-Process @sp
        $null = $p.Handle
    }
    finally { foreach ($n in $script:envNames) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) } }
    $h = [pscustomobject]@{ Proc = $p; Out = $out; Err = $err; Tag = $tag }
    $script:started.Add($h)
    return $h
}
function Read-Shared([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return '' }
    $fs = New-Object IO.FileStream($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try { $sr = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8); return $sr.ReadToEnd() } finally { $fs.Dispose() }
}
function Get-Text($h) { return ((Read-Shared $h.Out) + (Read-Shared $h.Err)) }
function Wait-Until([scriptblock]$cond, [int]$seconds = 60) {
    $end = [DateTime]::UtcNow.AddSeconds($seconds)
    while ([DateTime]::UtcNow -lt $end) { if (& $cond) { return $true }; Start-Sleep -Milliseconds 100 }
    return [bool](& $cond)
}
function Wait-Child($h, [int]$seconds = 90) {
    if (-not $h.Proc.WaitForExit($seconds * 1000)) { try { $h.Proc.Kill() } catch { }; return [pscustomobject]@{ Code = -999; Text = ('TIMEOUT ' + (Get-Text $h)) } }
    return [pscustomobject]@{ Code = $h.Proc.ExitCode; Text = (Get-Text $h) }
}

# Environment of a verify run: sandbox TEMP, fake dotnet, private lock name, fake RAM, small lock timeout.
$script:runNo = 0
$script:lockName = 'bslot'
function New-Env([hashtable]$extra = @{}) {
    $script:runNo++
    $e = @{
        FAKE_LOG = (Join-Path $work ("fake-{0}.log" -f $script:runNo)); FAKE_LOCKINFO = (Join-Path $childTemp "ryzhuk-verify-lock-$($script:lockName).txt")
        FAKE_SLOTDIR = $childTemp; FAKE_RUN = "R$($script:runNo)"
        RYZHUK_SELFTEST = '1'; RYZHUK_VERIFY_LOCK_NAME = $script:lockName; RYZHUK_VERIFY_FREERAM_MB = '99999'; RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS = '3'
    }
    foreach ($k in $extra.Keys) { $e[$k] = $extra[$k] }
    return $e
}
function Start-Verify([hashtable]$e, [string[]]$a, [string]$tag = 'verify') { return (Start-Child $verify $a $e $tag) }
function Run-Verify([hashtable]$e, [string[]]$a, [string]$tag = 'verify') { return (Wait-Child (Start-Verify $e $a $tag)) }
function Fake-Lines($e) { if (Test-Path -LiteralPath $e.FAKE_LOG) { return @(Get-Content -LiteralPath $e.FAKE_LOG -Encoding UTF8) } else { return @() } }
function Fake-Starts($e) { return @(Fake-Lines $e | Where-Object { $_ -match ' START ' }) }
function Slot-Files { return @(Get-ChildItem -LiteralPath $childTemp -Filter 'ryzhuk-build-slot-*' -ErrorAction SilentlyContinue) }
function Slot-Path([int]$k) { return (Join-Path $childTemp ("ryzhuk-build-slot-{0}-{1}.txt" -f $k, $script:lockName)) }
function Clear-Slots { foreach ($f in (Slot-Files)) { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction SilentlyContinue } }
function Count-Of([string]$text, [string]$needle) { return ([regex]::Matches($text, [regex]::Escape($needle))).Count }

function New-SlotHolder([int]$k) {
    $name = "slot$k-$($script:runNo)"
    $ready = Join-Path $work "$name.ready"; $rel = Join-Path $work "$name.release"
    $h = Start-Child $slotHolderPath @('-Slot', (Slot-Path $k), '-Ready', $ready, '-Release', $rel) @{} 'slotholder'
    if (-not (Wait-Until { Test-Path -LiteralPath $ready } 30)) { Check "slot holder $k starts" $false (Get-Text $h) }
    return [pscustomobject]@{ Proc = $h.Proc; Handle = $h; Release = $rel; Pid = [int]((Get-Content -LiteralPath $ready -Raw).Trim()); Slot = (Slot-Path $k) }
}
function Stop-SlotHolder($hold) {
    Set-Content -LiteralPath $hold.Release -Value 'go' -Encoding ascii
    if (-not $hold.Proc.WaitForExit(30000)) { try { $hold.Proc.Kill() } catch { } }
}
function New-LockHolder {
    $name = "lock-$($script:runNo)"
    $ready = Join-Path $work "$name.ready"; $rel = Join-Path $work "$name.release"
    $info = Join-Path $childTemp "ryzhuk-verify-lock-$($script:lockName).txt"
    $h = Start-Child $lockHolderPath @('-LockName', $script:lockName, '-Ready', $ready, '-Release', $rel, '-Info', $info) @{} 'lockholder'
    if (-not (Wait-Until { Test-Path -LiteralPath $ready } 30)) { Check 'lock holder starts' $false (Get-Text $h) }
    return [pscustomobject]@{ Proc = $h.Proc; Handle = $h; Release = $rel }
}
function Stop-LockHolder($hold) {
    Set-Content -LiteralPath $hold.Release -Value 'go' -Encoding ascii
    if (-not $hold.Proc.WaitForExit(30000)) { try { $hold.Proc.Kill() } catch { } }
}

try {
    # ---- a. -BuildSlots 2, both slots held by live helpers: one WAIT line (2/2 busy), starts as soon as a helper frees its slot
    Clear-Slots
    $h1 = New-SlotHolder 1; $h2 = New-SlotHolder 2
    $e = New-Env @{ RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS = '120' }
    $v = Start-Verify $e @('-Stage', 'build', '-NoLint', '-NoRestore', '-BuildSlots', '2') 'a'
    $sawWait = Wait-Until { (Get-Text $v).Contains('WAIT build slot') } 60
    Start-Sleep -Milliseconds 1500
    $mid = Get-Text $v
    Check 'a wait: WAIT build slot (2/2 busy) printed once while both slots are held' ($sawWait -and (Count-Of $mid 'WAIT build slot (2/2 busy)') -eq 1 -and (Count-Of $mid 'WAIT build slot') -eq 1) $mid
    Check 'a wait: no dotnet call while the slots are held' ((Fake-Starts $e).Count -eq 0) ((Fake-Lines $e) -join '; ')
    Stop-SlotHolder $h2
    $r = Wait-Child $v
    Check 'a wait: starts once a helper frees a slot, exit 0, BUILD PASS' ($r.Code -eq 0 -and $r.Text.Contains('BUILD PASS')) "code=$($r.Code) $($r.Text)"
    Check 'a wait: the build ran holding a slot (2 files: the live helper and ours), none of ours left' ((@((Fake-Starts $e) -match ' START build lock=False slots=2$')).Count -eq 1 -and (Slot-Files).Count -eq 1 -and (Test-Path -LiteralPath $h1.Slot)) ((Fake-Lines $e) -join '; ')
    Check 'a wait: the helper that is still alive keeps its own file (never touched by the run)' ((Get-Content -LiteralPath $h1.Slot -Raw) -match ('^' + $h1.Pid + '\|')) ''
    Stop-SlotHolder $h1

    # ---- b. timeout: exit 1, BUILD SLOT TIMEOUT, no dotnet call, the held file untouched
    Clear-Slots
    $h1 = New-SlotHolder 1
    $e = New-Env
    $r = Run-Verify $e @('-Stage', 'fast', '-NoLint', '-NoRestore', '-BuildSlots', '1') 'b'
    Check 'b timeout: exit 1 with BUILD SLOT TIMEOUT and one WAIT (1/1 busy)' ($r.Code -eq 1 -and $r.Text.Contains('BUILD SLOT TIMEOUT') -and (Count-Of $r.Text 'WAIT build slot (1/1 busy)') -eq 1) "code=$($r.Code) $($r.Text)"
    Check 'b timeout: no dotnet call at all' ((Fake-Lines $e).Count -eq 0) ((Fake-Lines $e) -join '; ')
    Check 'b timeout: the live holder file is still there' ((Test-Path -LiteralPath $h1.Slot) -and (Slot-Files).Count -eq 1) ''
    Stop-SlotHolder $h1

    # ---- c. stale slot (pid of a dead process): reclaimed, no WAIT
    Clear-Slots
    $dead = Start-Child $slotHolderPath @('-Slot', (Join-Path $work 'dead-slot.tmp'), '-Ready', (Join-Path $work 'dead.ready'), '-Release', (Join-Path $work 'dead.release')) @{} 'dead'
    Set-Content -LiteralPath (Join-Path $work 'dead.release') -Value 'go' -Encoding ascii
    $null = $dead.Proc.WaitForExit(30000)
    $deadPid = [int]((Get-Content -LiteralPath (Join-Path $work 'dead.ready') -Raw).Trim())
    [IO.File]::WriteAllText((Slot-Path 1), ("{0}|{1:o}|stale" -f $deadPid, [DateTime]::UtcNow), (New-Object Text.UTF8Encoding($false)))
    $e = New-Env
    $r = Run-Verify $e @('-Stage', 'build', '-NoLint', '-NoRestore', '-BuildSlots', '1') 'c'
    Check 'c stale: dead-pid slot reclaimed, build starts without WAIT, exit 0' ($r.Code -eq 0 -and -not $r.Text.Contains('WAIT build slot') -and $r.Text.Contains('BUILD PASS')) "code=$($r.Code) $($r.Text)"
    Check 'c stale: no slot file left behind' ((Slot-Files).Count -eq 0) ((Slot-Files | ForEach-Object { $_.Name }) -join ',')

    # ---- d. malformed / unreadable-shape slot files are BUSY (fail closed), never deleted
    $cases = @(
        @{ n = 'garbage'; bytes = [Text.Encoding]::ASCII.GetBytes('garbage') },
        @{ n = 'empty'; bytes = (New-Object byte[] 0) },
        @{ n = 'oversize'; bytes = [Text.Encoding]::ASCII.GetBytes('x' * 1048576) },
        @{ n = 'pid-without-bar'; bytes = [Text.Encoding]::ASCII.GetBytes('999999') },
        @{ n = 'nul-prefix'; bytes = [byte[]]@(0, 0, 0x31, 0x7C) },
        @{ n = 'pid-overflow'; bytes = [Text.Encoding]::ASCII.GetBytes('99999999999|x') }
    )
    foreach ($c in $cases) {
        Clear-Slots
        [IO.File]::WriteAllBytes((Slot-Path 1), [byte[]]$c.bytes)
        $e = New-Env
        $r = Run-Verify $e @('-Stage', 'build', '-NoLint', '-NoRestore', '-BuildSlots', '1') "d-$($c.n)"
        Check "d malformed ($($c.n)): treated as busy, BUILD SLOT TIMEOUT, no dotnet call, file kept" ($r.Code -eq 1 -and $r.Text.Contains('BUILD SLOT TIMEOUT') -and (Fake-Lines $e).Count -eq 0 -and (Test-Path -LiteralPath (Slot-Path 1))) "code=$($r.Code) $($r.Text)"
    }

    # ---- e. invalid configuration: exit 2, BUILD SLOTS INVALID, nothing started
    Clear-Slots
    $bad = @(
        @{ n = 'env abc'; env = @{ RYZHUK_VERIFY_BUILD_SLOTS = 'abc' }; a = @() },
        @{ n = 'env 65'; env = @{ RYZHUK_VERIFY_BUILD_SLOTS = '65' }; a = @() },
        @{ n = 'env -1'; env = @{ RYZHUK_VERIFY_BUILD_SLOTS = '-1' }; a = @() },
        @{ n = 'env 2 plus junk'; env = @{ RYZHUK_VERIFY_BUILD_SLOTS = '2 x' }; a = @() },
        @{ n = 'param 65'; env = @{}; a = @('-BuildSlots', '65') },
        @{ n = 'param -3'; env = @{}; a = @('-BuildSlots', '-3') }
    )
    foreach ($c in $bad) {
        $e = New-Env $c.env
        $r = Run-Verify $e (@('-Stage', 'build', '-NoLint', '-NoRestore') + $c.a) 'e'
        Check "e invalid ($($c.n)): exit 2, BUILD SLOTS INVALID, nothing started" ($r.Code -eq 2 -and $r.Text.Contains('BUILD SLOTS INVALID') -and (Fake-Lines $e).Count -eq 0 -and (Slot-Files).Count -eq 0) "code=$($r.Code) $($r.Text)"
    }
    # the variable is honoured when -BuildSlots is not passed, and -BuildSlots wins when both are given
    $h1 = New-SlotHolder 1
    $e = New-Env @{ RYZHUK_VERIFY_BUILD_SLOTS = '1' }
    $r = Run-Verify $e @('-Stage', 'build', '-NoLint', '-NoRestore') 'e-env'
    Check 'e env override: RYZHUK_VERIFY_BUILD_SLOTS=1 with slot 1 held -> WAIT (1/1 busy) then timeout' ($r.Code -eq 1 -and $r.Text.Contains('WAIT build slot (1/1 busy)') -and $r.Text.Contains('BUILD SLOT TIMEOUT')) "code=$($r.Code) $($r.Text)"
    $e = New-Env @{ RYZHUK_VERIFY_BUILD_SLOTS = '1' }
    $r = Run-Verify $e @('-Stage', 'build', '-NoLint', '-NoRestore', '-BuildSlots', '2') 'e-param'
    Check 'e param wins: -BuildSlots 2 beats the variable (slot 2 free, no WAIT)' ($r.Code -eq 0 -and -not $r.Text.Contains('WAIT build slot') -and (Fake-Starts $e).Count -ge 1) "code=$($r.Code) $($r.Text)"
    Stop-SlotHolder $h1

    # ---- f. no slot file survives a success, a failed build, a failed restore, fast or test
    Clear-Slots
    $e = New-Env
    $r = Run-Verify $e @('-Stage', 'build', '-NoLint', '-BuildSlots', '2') 'f-ok'
    Check 'f release: slot held at restore and build, gone after a successful build stage' ($r.Code -eq 0 -and (Slot-Files).Count -eq 0 -and @(Fake-Starts $e | Where-Object { $_ -match ' START (restore|build) ' -and $_ -match 'slots=1$' }).Count -eq 2) "code=$($r.Code) $((Fake-Lines $e) -join '; ') $($r.Text)"
    foreach ($verb in 'build', 'restore') {
        $e = New-Env @{ FAKE_FAIL_VERB = $verb }
        $r = Run-Verify $e @('-Stage', 'build', '-NoLint', '-BuildSlots', '2') "f-$verb"
        Check "f release: no slot file left after a failed $verb" ($r.Code -eq 1 -and (Slot-Files).Count -eq 0) "code=$($r.Code) $($r.Text)"
    }
    $e = New-Env
    $r = Run-Verify $e @('-Stage', 'fast', '-NoLint', '-NoRestore', '-BuildSlots', '2') 'f-fast'
    Check 'f release: fast holds a slot at its test call and leaves none' ($r.Code -eq 0 -and (Slot-Files).Count -eq 0 -and @(Fake-Starts $e | Where-Object { $_ -match ' START test ' -and $_ -match 'slots=1$' }).Count -eq 1) "code=$($r.Code) $((Fake-Lines $e) -join '; ') $($r.Text)"
    $e = New-Env @{ FAKE_FAIL_VERB = 'test' }
    $r = Run-Verify $e @('-Stage', 'fast', '-NoLint', '-NoRestore', '-BuildSlots', '2') 'f-testfail'
    Check 'f release: no slot file left after failing tests' ($r.Code -ne 0 -and (Slot-Files).Count -eq 0) "code=$($r.Code) $($r.Text)"

    # ---- g. stage all never creates a slot file
    Clear-Slots
    $e = New-Env
    $r = Run-Verify $e @('-NoLint', '-BuildSlots', '2') 'g'
    Check 'g stage all: runs (exit 0) and no dotnet call ever saw a slot file' ($r.Code -eq 0 -and (Fake-Starts $e).Count -ge 3 -and @(Fake-Starts $e | Where-Object { $_ -notmatch 'slots=0$' }).Count -eq 0 -and (Slot-Files).Count -eq 0) "code=$($r.Code) $((Fake-Lines $e) -join '; ') $($r.Text)"

    # ---- h. stage test takes the slot AFTER the gate lock; stage build takes it after the gate-idle wait
    Clear-Slots
    $h1 = New-SlotHolder 1
    $e = New-Env @{ RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS = '120' }
    $v = Start-Verify $e @('-Stage', 'test', '-NoLint', '-NoRestore', '-BuildSlots', '1') 'h-test'
    $sawWait = Wait-Until { (Get-Text $v).Contains('WAIT build slot') } 60
    $lockWhileWaiting = Test-Path -LiteralPath $e.FAKE_LOCKINFO
    Stop-SlotHolder $h1
    $r = Wait-Child $v
    Check 'h order: stage test already holds the gate lock while it waits for a slot' ($sawWait -and $lockWhileWaiting) (Get-Text $v)
    Check 'h order: stage test ran with lock=True and slots=1, lock and slot both gone afterwards' ($r.Code -eq 0 -and @(Fake-Starts $e | Where-Object { $_ -match ' START test lock=True slots=1$' }).Count -eq 1 -and (Slot-Files).Count -eq 0 -and -not (Test-Path -LiteralPath $e.FAKE_LOCKINFO)) "code=$($r.Code) $((Fake-Lines $e) -join '; ') $($r.Text)"
    $lh = New-LockHolder
    $e = New-Env @{ RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS = '120' }
    $v = Start-Verify $e @('-Stage', 'build', '-NoLint', '-NoRestore', '-BuildSlots', '1') 'h-build'
    $sawGate = Wait-Until { (Get-Text $v).Contains('WAIT gate running') } 60
    Start-Sleep -Milliseconds 1200
    $slotWhileGate = (Slot-Files).Count
    Stop-LockHolder $lh
    $r = Wait-Child $v
    Check 'h order: stage build waits for the idle gate first and holds no slot meanwhile' ($sawGate -and $slotWhileGate -eq 0 -and $r.Code -eq 0 -and -not $r.Text.Contains('WAIT build slot')) "gate=$sawGate slots=$slotWhileGate code=$($r.Code) $($r.Text)"

    # ---- i. a FIFO planted at the slot path must never be opened (an open of a FIFO blocks with no deadline): busy -> BUILD SLOT TIMEOUT in time
    $mkfifo = if ($isWin) { $null } else { Get-Command mkfifo -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1 }
    if ($isWin) { Write-Host 'SKIP i fifo slot: a FIFO cannot be created on Windows' }
    elseif (-not $mkfifo) { Write-Host 'SKIP i fifo slot: mkfifo is not available on this machine' }
    else {
        Clear-Slots
        & $mkfifo.Source (Slot-Path 1)
        $e = New-Env
        $v = Start-Verify $e @('-Stage', 'build', '-NoLint', '-NoRestore', '-BuildSlots', '1') 'i-fifo'
        $finished = $v.Proc.WaitForExit(30000)
        if (-not $finished) {
            # the child is stuck in open(): unblock it by opening the FIFO ourselves, then kill it, so nothing is left behind
            try { $w = New-Object IO.FileStream((Slot-Path 1), [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite); $w.Dispose() } catch { }
            try { $v.Proc.Kill() } catch { }
        }
        $txt = Get-Text $v
        Check 'i fifo slot: verify ends by itself with BUILD SLOT TIMEOUT (exit 1), never blocked on the FIFO' ($finished -and $v.Proc.ExitCode -eq 1 -and $txt.Contains('BUILD SLOT TIMEOUT')) "finished=$finished $txt"
        Check 'i fifo slot: no dotnet call and the FIFO is left alone' ((Fake-Lines $e).Count -eq 0 -and (Test-Path -LiteralPath (Slot-Path 1))) ((Fake-Lines $e) -join '; ')
        Remove-Item -LiteralPath (Slot-Path 1) -Force -ErrorAction SilentlyContinue
    }
}
finally {
    foreach ($h in $script:started) { try { if ($h.Proc -and -not $h.Proc.HasExited) { $h.Proc.Kill() } } catch { } }
    Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue
}

if ($script:fails -gt 0) { Write-Host "$($script:fails) FAILED"; exit 1 }
Write-Host 'ALL PASS'
exit 0
