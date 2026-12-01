<#
.SYNOPSIS
  Self-test of the gate serialisation in scripts/verify.ps1 (PROC-AUTO1-A): stages all/test take the machine-wide lock BEFORE the
  restore/build, stages build/fast wait while a gate holds it (-NoWaitGate skips the wait), the lock timeout exits non-zero cleanly.
.DESCRIPTION
  Everything runs under %TEMP%: a throwaway git repo with a copy of verify.ps1, a fake `dotnet.ps1` first in PATH (logs every call and
  whether the lock-holder file existed at that moment; never builds), a private TEMP/TMP/LOCALAPPDATA (with a non-ASCII folder name),
  and a private lock name (RYZHUK_VERIFY_LOCK_NAME, honoured under RYZHUK_SELFTEST=1) held by a helper process. Only the
  default-invocation cases use the real machine-wide lock name; they run only when no live gate holds it (probe, never waits on it).
  Never touches the real data dir, the real ledger or another worktree. PASS/FAIL per case, exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$verifySrc = Join-Path (Split-Path $PSScriptRoot -Parent) 'verify.ps1'
$ledgerSrc = Join-Path (Split-Path $PSScriptRoot -Parent) 'gate-ledger.ps1'
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$script:fails = 0
$script:started = New-Object System.Collections.Generic.List[object]
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Host ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}

$base = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-vlock-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$repo = Join-Path $base 'repo'
$fakeBin = Join-Path $base 'fakebin'
$work = Join-Path $base 'work'
$childTemp = Join-Path $base ('tmp-s' + [char]0x00E9 + 'lftest')   # non-ASCII TEMP: lock-holder file, logs and trx live here
$childLad = Join-Path $base 'localappdata'
foreach ($d in $repo, (Join-Path $repo 'scripts'), $fakeBin, $work, $childTemp, $childLad) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
$verify = Join-Path $repo 'scripts\verify.ps1'
Copy-Item -LiteralPath $verifySrc -Destination $verify
Copy-Item -LiteralPath $ledgerSrc -Destination (Join-Path $repo 'scripts\gate-ledger.ps1')

$fakeDotnet = @'
$verb = if ($args.Count -gt 0) { [string]$args[0] } else { '' }
$held = Test-Path -LiteralPath $env:FAKE_LOCKINFO
Add-Content -LiteralPath $env:FAKE_LOG -Value ("{0} START {1} lock={2}" -f $env:FAKE_RUN, $verb, $held) -Encoding UTF8
if ($verb -eq 'build' -and $env:FAKE_BUILD_MS) { Start-Sleep -Milliseconds ([int]$env:FAKE_BUILD_MS) }
if ($verb -eq 'test') { Write-Output 'Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1' }
Add-Content -LiteralPath $env:FAKE_LOG -Value ("{0} END {1}" -f $env:FAKE_RUN, $verb) -Encoding UTF8
if ($env:FAKE_FAIL_VERB -and $env:FAKE_FAIL_VERB -ceq $verb) { exit 1 }
exit 0
'@
[IO.File]::WriteAllText((Join-Path $fakeBin 'dotnet.ps1'), $fakeDotnet, (New-Object Text.UTF8Encoding($true)))

$holderScript = @'
param([string]$LockName, [string]$Ready, [string]$Release, [string]$Info, [int]$WriteInfo)
$m = New-Object System.Threading.Mutex($false, ('Local\RyzhukAssistantVerifyTest-' + $LockName))
$got = $false
try { $got = $m.WaitOne(30000) } catch [System.Threading.AbandonedMutexException] { $got = $true }
if (-not $got) { exit 3 }
if ($WriteInfo -eq 1) { Set-Content -LiteralPath $Info -Value ("{0}|{1:o}|holder" -f $PID, [DateTime]::UtcNow) -Encoding ascii }
Set-Content -LiteralPath $Ready -Value 'ready'
$end = [DateTime]::UtcNow.AddSeconds(120)
while (-not (Test-Path -LiteralPath $Release) -and [DateTime]::UtcNow -lt $end) { Start-Sleep -Milliseconds 100 }
if ($WriteInfo -eq 1) { Remove-Item -LiteralPath $Info -Force -ErrorAction SilentlyContinue }
$m.ReleaseMutex()
'@
$holderPath = Join-Path $work 'holder.ps1'
[IO.File]::WriteAllText($holderPath, $holderScript, (New-Object Text.UTF8Encoding($true)))

# a dirty tree: a full gate is then neither refused as "already gated" nor recorded
$ep = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
& git -C $repo init -q 2>&1 | Out-Null
& git -C $repo add -A 2>&1 | Out-Null
& git -C $repo -c user.name=selftest -c user.email=selftest@example.invalid commit -q -m init 2>&1 | Out-Null
$ErrorActionPreference = $ep
Set-Content -LiteralPath (Join-Path $repo 'dirty.txt') -Value 'dirty' -Encoding ascii

function Q([string]$s) { return '"' + $s + '"' }
$script:envNames = 'RYZHUK_SELFTEST', 'RYZHUK_VERIFY_LOCK_NAME', 'RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS', 'RYZHUK_VERIFY_FREERAM_MB', 'RYZHUK_VERIFY_FREERAM_SEQ',
    'FAKE_LOG', 'FAKE_LOCKINFO', 'FAKE_RUN', 'FAKE_BUILD_MS', 'FAKE_FAIL_VERB', 'TEMP', 'TMP', 'LOCALAPPDATA', 'PATH'
$script:counter = 0

# Starts `powershell -NoProfile -File <script> <args>` with exactly the given environment on top of the sandbox one; returns a handle.
function Start-Child([string]$script, [string[]]$a, [hashtable]$envSet, [string]$tag) {
    $script:counter++
    $out = Join-Path $work ("{0}-{1}.out" -f $script:counter, $tag)
    $err = Join-Path $work ("{0}-{1}.err" -f $script:counter, $tag)
    $saved = @{}
    foreach ($n in $script:envNames) { $saved[$n] = [Environment]::GetEnvironmentVariable($n) }
    try {
        foreach ($n in $script:envNames) { if ($n -ne 'PATH' -and $n -ne 'TEMP' -and $n -ne 'TMP' -and $n -ne 'LOCALAPPDATA') { [Environment]::SetEnvironmentVariable($n, $null) } }
        [Environment]::SetEnvironmentVariable('TEMP', $childTemp); [Environment]::SetEnvironmentVariable('TMP', $childTemp)
        [Environment]::SetEnvironmentVariable('LOCALAPPDATA', $childLad)
        [Environment]::SetEnvironmentVariable('PATH', ($fakeBin + ';' + $saved['PATH']))
        foreach ($k in $envSet.Keys) { [Environment]::SetEnvironmentVariable($k, [string]$envSet[$k]) }
        $argLine = (@('-NoProfile', '-File', (Q $script)) + @($a | ForEach-Object { if ($_ -match '\s') { Q $_ } else { $_ } })) -join ' '
        $p = Start-Process -FilePath $psExe -ArgumentList $argLine -RedirectStandardOutput $out -RedirectStandardError $err -PassThru -WindowStyle Hidden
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

# Environment of a verify run: sandbox TEMP, fake dotnet, private lock name (or the default one when $name is empty), fake RAM.
$script:runNo = 0
function New-Env([string]$name, [hashtable]$extra = @{}) {
    $script:runNo++
    $lockFile = if ($name) { "ryzhuk-verify-lock-$name.txt" } else { 'ryzhuk-verify-lock.txt' }
    $e = @{
        FAKE_LOG = (Join-Path $work ("fake-{0}.log" -f $script:runNo)); FAKE_LOCKINFO = (Join-Path $childTemp $lockFile); FAKE_RUN = "R$($script:runNo)"
    }
    if ($name) { $e['RYZHUK_SELFTEST'] = '1'; $e['RYZHUK_VERIFY_LOCK_NAME'] = $name; $e['RYZHUK_VERIFY_FREERAM_MB'] = '99999' }
    foreach ($k in $extra.Keys) { $e[$k] = $extra[$k] }
    return $e
}
function Run-Verify([hashtable]$e, [string[]]$a, [string]$tag = 'verify') { return (Wait-Child (Start-Child $verify $a $e $tag)) }
function Fake-Lines($e) { if (Test-Path -LiteralPath $e.FAKE_LOG) { return @(Get-Content -LiteralPath $e.FAKE_LOG -Encoding UTF8) } else { return @() } }
function Fake-Verbs($e) { return @(Fake-Lines $e | Where-Object { $_ -match ' START ' } | ForEach-Object { ($_ -split ' ')[2] }) }

function New-Holder([string]$name, [int]$writeInfo = 1) {
    $ready = Join-Path $work "$name.ready"; $rel = Join-Path $work "$name.release"
    $info = Join-Path $childTemp "ryzhuk-verify-lock-$name.txt"
    $h = Start-Child $holderPath @('-LockName', $name, '-Ready', $ready, '-Release', $rel, '-Info', $info, '-WriteInfo', "$writeInfo") @{} 'holder'
    $ok = Wait-Until { Test-Path -LiteralPath $ready } 30
    if (-not $ok) { Check "holder $name starts" $false (Get-Text $h) }
    return [pscustomobject]@{ Proc = $h.Proc; Handle = $h; Release = $rel; Info = $info; Pid = $h.Proc.Id }
}
function Stop-Holder($hold) {
    Set-Content -LiteralPath $hold.Release -Value 'go' -Encoding ascii
    if (-not $hold.Proc.WaitForExit(30000)) { try { $hold.Proc.Kill() } catch { } }
}

function Test-RealLockFree {
    $m = $null
    try {
        $m = New-Object System.Threading.Mutex($false, 'Global\RyzhukAssistantVerifyTest')
        $got = $false
        try { $got = $m.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $got = $true }
        if ($got) { $m.ReleaseMutex() }
        return $got
    }
    catch { return $false }
    finally { if ($m) { $m.Dispose() } }
}

try {
    # ---- 1. lock-before-build: all/test take the lock before restore/build/test
    $e = New-Env 'lbb'
    $r = Run-Verify $e @('-NoLint')
    $lines = Fake-Lines $e
    Check '1 lock-before-build: stage all exits 0' ($r.Code -eq 0 -and $r.Text.Contains('BUILD PASS') -and $r.Text.Contains('TEST PASS')) "code=$($r.Code) $($r.Text)"
    $starts = @($lines | Where-Object { $_ -match ' START ' })
    $verbs = @(Fake-Verbs $e)
    Check '1 lock-before-build: restore, build, test, build-server in order' (($verbs -join ',') -eq 'restore,build,test,build-server') ($verbs -join ',')
    Check '1 lock-before-build: the holder file existed at EVERY call incl. restore and build' (@($starts | Where-Object { $_ -notmatch 'lock=True' }).Count -eq 0 -and $starts.Count -eq 4) ($lines -join '; ')
    Check '1 lock-before-build: holder file removed after the run' (-not (Test-Path -LiteralPath $e.FAKE_LOCKINFO)) ''
    $e = New-Env 'lbb2'
    $r = Run-Verify $e @('-Stage', 'test', '-NoRestore', '-NoLint')
    $starts = @(Fake-Lines $e | Where-Object { $_ -match ' START ' })
    Check '1 lock-before-build: stage test holds the lock at its test call' ($r.Code -eq 0 -and $starts.Count -ge 1 -and @($starts | Where-Object { $_ -notmatch 'lock=True' }).Count -eq 0) "code=$($r.Code) $($starts -join '; ')"

    # ---- 2. second-waits-then-proceeds (stage all, then stage test)
    foreach ($st in @(@('all', @('-NoLint')), @('test', @('-Stage', 'test', '-NoRestore', '-NoLint')))) {
        $name = "sw$($st[0])"
        $hold = New-Holder $name
        $e = New-Env $name
        $h = Start-Child $verify $st[1] $e 'second'
        $sawWait = Wait-Until { (Get-Text $h).Contains("WAIT verify lock held by pid $($hold.Pid)") } 60
        $quiet = -not (Wait-Until { (Fake-Lines $e).Count -gt 0 } 3)   # bounded negative observation: nothing may start while the lock is held
        Check "2 second-waits-then-proceeds ($($st[0])): prints the WAIT line naming the holder pid" $sawWait (Get-Text $h)
        Check "2 second-waits-then-proceeds ($($st[0])): nothing built or tested while the lock is held" $quiet ((Fake-Lines $e) -join '; ')
        Stop-Holder $hold
        $r = Wait-Child $h
        Check "2 second-waits-then-proceeds ($($st[0])): proceeds after the release, exit 0" ($r.Code -eq 0 -and $r.Text.Contains('TEST PASS') -and (Fake-Verbs $e) -contains 'test') "code=$($r.Code) $($r.Text)"
    }

    # ---- 3. build-waits / fast-waits: WAIT gate running ..., no lock taken by build/fast
    foreach ($st in @(@('build', @('-Stage', 'build', '-NoLint', '-NoRestore')), @('fast', @('-Stage', 'fast', '-NoRestore', '-NoLint')))) {
        $name = "w$($st[0])"
        $hold = New-Holder $name
        $e = New-Env $name
        $h = Start-Child $verify $st[1] $e 'waiter'
        $sawWait = Wait-Until { (Get-Text $h).Contains("WAIT gate running on this machine (pid $($hold.Pid))") } 60
        $quiet = -not (Wait-Until { (Fake-Lines $e).Count -gt 0 } 3)
        Check "3 $($st[0])-waits: prints WAIT gate running on this machine (pid N)" $sawWait (Get-Text $h)
        Check "3 $($st[0])-waits: nothing starts while a gate holds the lock" $quiet ((Fake-Lines $e) -join '; ')
        Stop-Holder $hold
        $r = Wait-Child $h
        $first = @(Fake-Lines $e | Where-Object { $_ -match ' START ' })[0]
        Check "3 $($st[0])-waits: proceeds after the release, exit 0, takes no lock itself" ($r.Code -eq 0 -and $first -and $first -match 'lock=False') "code=$($r.Code) first=$first $($r.Text)"
    }

    # ---- 4. nowaitgate: build and fast proceed at once; all still waits (the switch never skips the test lock)
    $hold = New-Holder 'nwg'
    foreach ($st in @(@('build', @('-Stage', 'build', '-NoLint', '-NoRestore', '-NoWaitGate')), @('fast', @('-Stage', 'fast', '-NoRestore', '-NoLint', '-NoWaitGate')))) {
        $e = New-Env 'nwg'
        $r = Run-Verify $e $st[1] 'nowait'
        Check "4 nowaitgate ($($st[0])): proceeds at once while the lock is held, no WAIT line" ($r.Code -eq 0 -and -not $r.Text.Contains('WAIT') -and (Fake-Verbs $e).Count -ge 1 -and -not $hold.Proc.HasExited) "code=$($r.Code) $($r.Text)"
    }
    $e = New-Env 'nwg'
    $h = Start-Child $verify @('-NoLint', '-NoWaitGate') $e 'allnowait'
    $sawWait = Wait-Until { (Get-Text $h).Contains("WAIT verify lock held by pid $($hold.Pid)") } 60
    $quiet = -not (Wait-Until { (Fake-Lines $e).Count -gt 0 } 2)
    Check '4 nowaitgate (all): still waits for the test lock and builds nothing meanwhile' ($sawWait -and $quiet) (Get-Text $h)
    Stop-Holder $hold
    $r = Wait-Child $h
    Check '4 nowaitgate (all): proceeds after the release' ($r.Code -eq 0) "code=$($r.Code) $($r.Text)"

    # ---- 5. timeout: clean non-zero exit, nothing built (seam: seconds instead of the 1-minute minimum)
    $hold = New-Holder 'tmo'
    $e = New-Env 'tmo' @{ RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS = '2' }
    $r = Run-Verify $e @('-NoLint') 'timeout-all'
    Check 'timeout (all): exit 1, TEST FAIL naming the holder, nothing built' ($r.Code -eq 1 -and $r.Text.Contains("TEST FAIL: verify lock still held by pid $($hold.Pid)") -and (Fake-Lines $e).Count -eq 0) "code=$($r.Code) $($r.Text)"
    $e = New-Env 'tmo' @{ RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS = '2' }
    $r = Run-Verify $e @('-Stage', 'build', '-NoLint', '-NoRestore') 'timeout-build'
    Check 'timeout (build): exit 1, GATE WAIT TIMEOUT naming the holder, nothing built' ($r.Code -eq 1 -and $r.Text.Contains("GATE WAIT TIMEOUT: a gate (pid $($hold.Pid))") -and (Fake-Lines $e).Count -eq 0) "code=$($r.Code) $($r.Text)"
    $e = New-Env 'tmo' @{ RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS = '2' }
    $r = Run-Verify $e @('-Stage', 'fast', '-NoLint', '-NoRestore') 'timeout-fast'
    Check 'timeout (fast): exit 1, GATE WAIT TIMEOUT, nothing tested' ($r.Code -eq 1 -and $r.Text.Contains('GATE WAIT TIMEOUT') -and (Fake-Lines $e).Count -eq 0) "code=$($r.Code) $($r.Text)"
    Stop-Holder $hold

    # ---- 6. production default invocation (real lock name, real defaults, no new arguments); only when no live gate holds the real lock
    $tokens = $null; $errs = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($verify, [ref]$tokens, [ref]$errs)
    $pLock = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'LockTimeoutMinutes' } | Select-Object -First 1
    $pNo = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'NoWaitGate' } | Select-Object -First 1
    Check 'default-invocation: -LockTimeoutMinutes default is 60' ($pLock -and $pLock.DefaultValue.Extent.Text -eq '60') ''
    Check 'default-invocation: -NoWaitGate is an off-by-default switch (the default waits)' ($pNo -and $pNo.StaticType -eq [System.Management.Automation.SwitchParameter] -and -not $pNo.DefaultValue) ''
    if (Test-RealLockFree) {
        $e = New-Env ''
        $r = Run-Verify $e @('-NoLint', '-SkipRamCheck') 'default-all'
        $starts = @(Fake-Lines $e | Where-Object { $_ -match ' START ' })
        Check 'default-invocation: plain `verify.ps1` (stage all, real lock name, real defaults) exits 0 with the lock held at every call' ($r.Code -eq 0 -and $r.Text.Contains('TEST PASS') -and $starts.Count -eq 4 -and @($starts | Where-Object { $_ -notmatch 'lock=True' }).Count -eq 0) "code=$($r.Code) $($r.Text) $($starts -join '; ')"
        $e = New-Env ''
        $r = Run-Verify $e @('-Stage', 'build', '-NoLint') 'default-build'
        Check 'default-invocation: stage build with the real lock free exits 0 without a WAIT line' ($r.Code -eq 0 -and -not $r.Text.Contains('WAIT') -and $r.Text.Contains('BUILD PASS')) "code=$($r.Code) $($r.Text)"
        $e = New-Env '' @{ RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS = 'abc'; RYZHUK_VERIFY_LOCK_NAME = 'whatever' }
        $r = Run-Verify $e @('-Stage', 'build', '-NoLint', '-NoRestore') 'seam-ignored'
        Check 'default-invocation: the lock seams are ignored without RYZHUK_SELFTEST=1' ($r.Code -eq 0 -and $r.Text.Contains('BUILD PASS')) "code=$($r.Code) $($r.Text)"
    }
    else { Write-Output 'SKIP default-invocation runs: a live gate holds the real machine-wide lock (cases not run, rerun when it is free)' }

    # ---- 7. failure paths release the lock and the holder file (failed restore, failed build)
    foreach ($verb in 'restore', 'build') {
        $e = New-Env "fail$verb" @{ FAKE_FAIL_VERB = $verb }
        $r = Run-Verify $e @('-NoLint') "fail-$verb"
        Check "7 failing $verb exits 1 and leaves no holder file" ($r.Code -eq 1 -and -not (Test-Path -LiteralPath $e.FAKE_LOCKINFO)) "code=$($r.Code) $($r.Text)"
        $e2 = New-Env "fail$verb"
        $r2 = Run-Verify $e2 @('-NoLint', '-LockTimeoutMinutes', '1') "after-fail-$verb"
        Check "7 after a failed $verb the lock is free again (next run proceeds, exit 0)" ($r2.Code -eq 0 -and -not $r2.Text.Contains('WAIT')) "code=$($r2.Code) $($r2.Text)"
    }

    # ---- 8. hostile pass
    # 8a. malformed timeout seam (fail closed, exit 2, nothing started)
    foreach ($bad in 'abc', '-1', '1e3', '0x10', '3601', '99999', '1 2', ('9' * 5000)) {
        $label = if ($bad.Length -gt 20) { "len$($bad.Length)" } else { $bad }
        $e = New-Env 'seam' @{ RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS = $bad }
        $r = Run-Verify $e @('-Stage', 'build', '-NoLint', '-NoRestore') 'badseam'
        Check "8 malformed/oversize timeout seam '$label' is refused (exit 2, nothing started)" ($r.Code -eq 2 -and $r.Text.Contains('LOCK TIMEOUT SEAM INVALID') -and (Fake-Lines $e).Count -eq 0) "code=$($r.Code) $($r.Text)"
    }
    $e = New-Env 'seam' @{ RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS = '3600' }
    $r = Run-Verify $e @('-Stage', 'build', '-NoLint', '-NoRestore') 'seam-max'
    Check '8 boundary: timeout seam 3600 (the cap) is accepted' ($r.Code -eq 0) "code=$($r.Code) $($r.Text)"
    # 8b. wrong arguments
    foreach ($bad in @(@('-LockTimeoutMinutes', 'abc'), @('-Stage', 'bogus'), @('-NoWaitGate', 'x'))) {
        $e = New-Env 'args'
        $r = Run-Verify $e (@('-NoLint') + $bad) 'badarg'
        Check "8 wrong argument $($bad -join ' ') is refused, nothing started" ($r.Code -ne 0 -and (Fake-Lines $e).Count -eq 0) "code=$($r.Code) $($r.Text)"
    }
    # 8c. duplicate / concurrent callers: two full gates on one lock never overlap
    $hold = New-Holder 'dup'
    $e1 = New-Env 'dup' @{ FAKE_BUILD_MS = '600' }
    $e2 = New-Env 'dup' @{ FAKE_BUILD_MS = '600'; FAKE_LOG = $e1.FAKE_LOG }
    $h1 = Start-Child $verify @('-NoLint') $e1 'dup1'
    $h2 = Start-Child $verify @('-NoLint') $e2 'dup2'
    $both = Wait-Until { (Get-Text $h1).Contains('WAIT verify lock') -and (Get-Text $h2).Contains('WAIT verify lock') } 60
    Stop-Holder $hold
    $r1 = Wait-Child $h1; $r2 = Wait-Child $h2
    $seq = @(Fake-Lines $e1 | ForEach-Object { ($_ -split ' ')[0] })
    $switches = 0; for ($i = 1; $i -lt $seq.Count; $i++) { if ($seq[$i] -ne $seq[$i - 1]) { $switches++ } }
    Check '8 duplicate: both waiters announce, both finish exit 0' ($both -and $r1.Code -eq 0 -and $r2.Code -eq 0) "c1=$($r1.Code) c2=$($r2.Code) $($r1.Text) $($r2.Text)"
    Check '8 duplicate: the two gates are serialised (log lines of one run are contiguous)' ($seq.Count -eq 16 -and $switches -eq 1) "switches=$switches seq=$($seq -join ',')"
    # 8d. a waiter killed mid-wait leaves no stale lock; a holder killed without release (abandoned mutex) does not block the next run
    $hold = New-Holder 'kill'
    $e = New-Env 'kill'
    $h = Start-Child $verify @('-NoLint') $e 'victim'
    $null = Wait-Until { (Get-Text $h).Contains('WAIT verify lock') } 60
    try { $h.Proc.Kill() } catch { }
    Stop-Holder $hold
    $e = New-Env 'kill'
    $r = Run-Verify $e @('-NoLint', '-LockTimeoutMinutes', '1') 'after-kill'
    Check '8 cancellation: a waiter killed mid-wait does not leak the lock (next run exit 0)' ($r.Code -eq 0) "code=$($r.Code) $($r.Text)"
    $hold = New-Holder 'aband'
    try { $hold.Proc.Kill() } catch { }
    $null = $hold.Proc.WaitForExit(10000)
    $e = New-Env 'aband'
    $r = Run-Verify $e @('-NoLint', '-LockTimeoutMinutes', '1') 'after-abandon'
    Check '8 cancellation: a holder killed without release (abandoned mutex) does not block (exit 0)' ($r.Code -eq 0 -and $r.Text.Contains('TEST PASS')) "code=$($r.Code) $($r.Text)"
    # 8e. hostile holder file: BOM, CRLF, NUL, very long line, text, empty, missing -> the WAIT line shows the pid or '?', never the raw content
    $cases = [ordered]@{
        'bom-crlf'  = @{ Bytes = ([byte[]](0xEF, 0xBB, 0xBF) + [Text.Encoding]::ASCII.GetBytes("4242|x`r`nsecond line`r`n")); Expect = '4242' }
        'nul'       = @{ Bytes = [Text.Encoding]::ASCII.GetBytes("12`03|x"); Expect = '?' }
        'long'      = @{ Bytes = [Text.Encoding]::ASCII.GetBytes(('A' * 300000)); Expect = '?' }
        'text'      = @{ Bytes = [Text.Encoding]::ASCII.GetBytes("not a pid|x"); Expect = '?' }
        'control'   = @{ Bytes = [Text.Encoding]::ASCII.GetBytes("12$([char]27)[31m|x"); Expect = '?' }
        'empty'     = @{ Bytes = [byte[]]@(); Expect = '?' }
        'missing'   = @{ Bytes = $null; Expect = '?' }
    }
    foreach ($k in $cases.Keys) {
        $name = 'hf' + ($k -replace '[^a-z]', '')
        $hold = New-Holder $name 0
        if ($null -ne $cases[$k].Bytes) { [IO.File]::WriteAllBytes($hold.Info, $cases[$k].Bytes) } else { Remove-Item -LiteralPath $hold.Info -Force -ErrorAction SilentlyContinue }
        $e = New-Env $name @{ RYZHUK_VERIFY_LOCK_TIMEOUT_SECONDS = '2' }
        $r = Run-Verify $e @('-NoLint') "hf-$k"
        $line = @($r.Text -split "`r?`n" | Where-Object { $_ -like 'WAIT verify lock held by pid*' })[0]
        Check "8 hostile holder file '$k': WAIT line shows '$($cases[$k].Expect)' only, short, exit 1" ($line -and $line -ceq "WAIT verify lock held by pid $($cases[$k].Expect)" -and $r.Code -eq 1) "code=$($r.Code) line=$line"
        Stop-Holder $hold
    }
    # 8f. non-ASCII path: every run above used a TEMP with a non-ASCII folder; assert it really did
    Check '8 non-ASCII path: the sandbox TEMP holds a non-ASCII folder name and the gate ran in it' (($childTemp -cmatch '[^\x00-\x7F]') -and (Test-Path -LiteralPath $childTemp) -and @(Get-ChildItem -LiteralPath $childTemp -Filter 'ryzhuk-verify-*.log').Count -ge 1) $childTemp
}
finally {
    foreach ($h in $script:started) { try { if (-not $h.Proc.HasExited) { $h.Proc.Kill() } } catch { } }
    Start-Sleep -Milliseconds 300
    Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue
}

if ($script:fails -gt 0) { Write-Output "verify-lock-selftest FAIL: $($script:fails) case(s)"; exit 1 }
Write-Output 'verify-lock-selftest ALL PASS'
exit 0
