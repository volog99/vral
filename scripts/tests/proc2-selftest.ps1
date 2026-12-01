<#
.SYNOPSIS
  Self-test of PROC2: scripts/verify.ps1 -RequireIdle / -CheckIdleOnly (exit 5 on a busy machine), the last-gate.json record, and the
  cloud-merge.ps1 rule "red fast stage => UNDONE, nothing pushed". Everything runs on THROWAWAY dirs under %TEMP%: a copy of verify.ps1 in a
  throwaway git repo, a fake `dotnet.exe` first on PATH (so no real build, test or `dotnet build-server shutdown` ever runs), LOCALAPPDATA and
  USERPROFILE pointed at temp dirs (the real STATO.json, dev data dir and ledger are never read or written), a private mutex name for the lock.
  Prints PASS/FAIL per case, "ALL PASS" and exit 0, or "FAILED n" and exit 1.
#>
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$verify = Join-Path $scripts 'verify.ps1'
$cm = Join-Path $scripts 'cloud-merge.ps1'
$script:fails = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-proc2-{0}-{1}" -f [string][char]0x00E9, [Guid]::NewGuid().ToString('N').Substring(0, 8))
$lockSuffix = 'st' + [Guid]::NewGuid().ToString('N').Substring(0, 10)
$lockMutexName = 'Local\RyzhukAssistantVerifyTest-' + $lockSuffix
$lockFile = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-verify-lock-{0}.txt" -f $lockSuffix)
$envNames = 'RYZHUK_SELFTEST', 'RYZHUK_VERIFY_FREERAM_MB', 'RYZHUK_VERIFY_FREERAM_SEQ', 'RYZHUK_VERIFY_RAM_POLL_SECONDS', 'RYZHUK_VERIFY_ACTIVE_TASKS',
    'RYZHUK_VERIFY_STATO_DIR', 'RYZHUK_VERIFY_LOCK_NAME', 'FAKE_DOTNET_MODE', 'FAKE_DOTNET_MARKER', 'PATH', 'USERPROFILE', 'LOCALAPPDATA'

# Runs `powershell -NoProfile -File <script> @args` with exactly the given variables changed (all seam variables cleared first, all restored after).
function Run([string]$script, [string[]]$a, [hashtable]$envSet = @{}) {
    $saved = @{}
    foreach ($n in $envNames) { $saved[$n] = [Environment]::GetEnvironmentVariable($n) }
    foreach ($n in $envNames) { if ($n -notin 'PATH', 'USERPROFILE', 'LOCALAPPDATA') { [Environment]::SetEnvironmentVariable($n, $null) } }
    foreach ($k in $envSet.Keys) { [Environment]::SetEnvironmentVariable($k, [string]$envSet[$k]) }
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        $o = @(& powershell -NoProfile -File $script @a 2>&1 | ForEach-Object { "$_" })
        $code = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $p
        foreach ($n in $envNames) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) }
    }
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n") }
}
# Seam environment for the idle check: private lock, fake RAM (plenty by default), fake STATO dir (empty dir = nothing read from the real one).
function Idle([hashtable]$extra = @{}) {
    $h = @{ RYZHUK_SELFTEST = '1'; RYZHUK_VERIFY_LOCK_NAME = $lockSuffix; RYZHUK_VERIFY_FREERAM_MB = '99999'; RYZHUK_VERIFY_STATO_DIR = $emptyStato; USERPROFILE = $fakeProfile }
    foreach ($k in $extra.Keys) { $h[$k] = $extra[$k] }
    return $h
}
function WriteBytes([string]$path, [byte[]]$bytes) { [IO.File]::WriteAllBytes($path, $bytes) }
function WriteText([string]$path, [string]$text) { [IO.File]::WriteAllText($path, $text, (New-Object Text.UTF8Encoding($false))) }
function StatoDir([string]$name, [byte[]]$bytes) {
    $d = Join-Path $tmp $name
    New-Item -ItemType Directory -Force -Path $d | Out-Null
    if ($null -ne $bytes) { WriteBytes (Join-Path $d 'STATO.json') $bytes }
    return $d
}
function G([string]$dir, [string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& git -C $dir -c user.name=t -c user.email=t@t -c commit.gpgsign=false @a 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $p
    if ($code -ne 0) { throw "git $($a -join ' ') failed: $($o -join ' / ')" }
    return $o
}
# A throwaway repo that holds a copy of verify.ps1 (+ gate-ledger.ps1), committed; returns the repo dir.
function NewRepo([string]$name) {
    $repo = Join-Path $tmp $name
    New-Item -ItemType Directory -Force -Path (Join-Path $repo 'scripts') | Out-Null
    Copy-Item -LiteralPath $verify -Destination (Join-Path $repo 'scripts\verify.ps1')
    Copy-Item -LiteralPath (Join-Path $scripts 'gate-ledger.ps1') -Destination (Join-Path $repo 'scripts\gate-ledger.ps1')
    G $repo @('init', '-q') | Out-Null
    G $repo @('add', '-A') | Out-Null
    G $repo @('commit', '-q', '-m', 'init') | Out-Null
    return $repo
}
function ReadGate([string]$repo) {
    $f = Join-Path $repo '.git\last-gate.json'
    if (-not (Test-Path -LiteralPath $f -PathType Leaf)) { return $null }
    try { return ([IO.File]::ReadAllText($f, (New-Object Text.UTF8Encoding($false, $true))) | ConvertFrom-Json) } catch { return $null }
}

$mutex = $null
try {
    New-Item -ItemType Directory -Path $tmp | Out-Null
    $fakeProfile = Join-Path $tmp 'profile'
    $fakeLocal = Join-Path $tmp 'localappdata'
    $emptyStato = Join-Path $tmp 'stato-empty'
    New-Item -ItemType Directory -Force -Path $fakeProfile, $fakeLocal, $emptyStato | Out-Null
    $bom = [byte[]](0xEF, 0xBB, 0xBF)
    $utf8 = New-Object Text.UTF8Encoding($false)

    # ---- fake dotnet.exe: records its arguments, prints a test summary, fails when FAKE_DOTNET_MODE=fail
    $fakeBin = Join-Path $tmp 'fakebin'
    New-Item -ItemType Directory -Force -Path $fakeBin | Out-Null
    $src = @'
using System;
public static class FakeDotnet {
    public static int Main(string[] a) {
        string mode = Environment.GetEnvironmentVariable("FAKE_DOTNET_MODE") ?? "pass";
        string marker = Environment.GetEnvironmentVariable("FAKE_DOTNET_MARKER");
        if (!string.IsNullOrEmpty(marker)) System.IO.File.AppendAllText(marker, string.Join(" ", a) + "\n");
        if (a.Length > 0 && a[0] == "build-server") return 0;
        if (a.Length > 0 && a[0] == "test")
            Console.WriteLine(mode == "fail" ? "Failed!  - Failed:     2, Passed:    10, Skipped:     0, Total:    12, Duration: 1 s" : "Passed!  - Failed:     0, Passed:    12, Skipped:     0, Total:    12, Duration: 1 s");
        return mode == "fail" ? 1 : 0;
    }
}
'@
    Add-Type -TypeDefinition $src -OutputType ConsoleApplication -OutputAssembly (Join-Path $fakeBin 'dotnet.exe')
    $fakePath = "$fakeBin;" + [Environment]::GetEnvironmentVariable('PATH')
    $marker = Join-Path $tmp 'dotnet-calls.txt'

    # ================= 1. idle check (-CheckIdleOnly on the real verify.ps1: it exits before touching git, lint or dotnet)
    $r = Run $verify @('-Stage', 'all', '-RequireIdle', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_ACTIVE_TASKS = 'PROC9,AGENTCFG1' })
    Check 'busy-task: exit 5 and WAIT idle lines name both other tasks' ($r.Code -eq 5 -and $r.Text.Contains('WAIT idle: another task is active held by PROC9') -and $r.Text.Contains('held by AGENTCFG1') -and -not $r.Text.Contains('IDLE ok')) "code=$($r.Code) $($r.Text)"
    # the current task never counts: matched by worktree folder name, or by the branch task/<id>-...
    $repoCur = NewRepo 'curtask1'
    $r = Run (Join-Path $repoCur 'scripts\verify.ps1') @('-Stage', 'all', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_ACTIVE_TASKS = 'CURTASK1' })
    Check 'busy-task-current-folder: the task named like the worktree folder is ignored' ($r.Code -eq 0 -and $r.Text.Contains('IDLE ok')) "code=$($r.Code) $($r.Text)"
    G $repoCur @('checkout', '-q', '-b', 'task/BRX1-feature') | Out-Null
    $r = Run (Join-Path $repoCur 'scripts\verify.ps1') @('-Stage', 'all', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_ACTIVE_TASKS = 'BRX1,OTHER2' })
    Check 'busy-task-current-branch: the task of the current branch is ignored, another one still counts' ($r.Code -eq 5 -and $r.Text.Contains('held by OTHER2') -and -not $r.Text.Contains('held by BRX1')) "code=$($r.Code) $($r.Text)"
    # PROC2 review A: the current task is the LONGEST id matching the branch; a shorter id that is a prefix of it is another task
    G $repoCur @('checkout', '-q', '-b', 'task/PROC2-B-x') | Out-Null
    $r = Run (Join-Path $repoCur 'scripts\verify.ps1') @('-Stage', 'all', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_ACTIVE_TASKS = 'PROC2,PROC2-B' })
    Check 'busy-task-longest-match: on task/PROC2-B-x, PROC2 is busy and PROC2-B is the current task' ($r.Code -eq 5 -and $r.Text -match 'held by PROC2(\r?\n|$)' -and $r.Text -notmatch 'held by PROC2-B') "code=$($r.Code) $($r.Text)"
    $r = Run (Join-Path $repoCur 'scripts\verify.ps1') @('-Stage', 'all', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_ACTIVE_TASKS = 'PROC2-B,PROC2' })
    Check 'busy-task-longest-match-order: the list order does not matter' ($r.Code -eq 5 -and $r.Text -match 'held by PROC2(\r?\n|$)' -and $r.Text -notmatch 'held by PROC2-B') "code=$($r.Code) $($r.Text)"
    # a task with a RECORDED branch is compared exactly, never by prefix
    $statoRb = StatoDir 'stato-recbranch' ($utf8.GetBytes('{"task":{"PROC2":{"stato":"lanciata","branch":"task/elsewhere"},"PROC2-B":{"stato":"lanciata","branch":"task/PROC2-B-x"}}}'))
    $r = Run (Join-Path $repoCur 'scripts\verify.ps1') @('-Stage', 'all', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_STATO_DIR = $statoRb })
    Check 'busy-task-recorded-branch-exact: the exact recorded branch is current, the other task (different recorded branch) is busy' ($r.Code -eq 5 -and $r.Text -match 'held by PROC2(\r?\n|$)' -and $r.Text -notmatch 'held by PROC2-B') "code=$($r.Code) $($r.Text)"
    $statoRb2 = StatoDir 'stato-recbranch2' ($utf8.GetBytes('{"task":{"PROC2":{"stato":"lanciata","branch":"task/elsewhere"}}}'))
    $r = Run (Join-Path $repoCur 'scripts\verify.ps1') @('-Stage', 'all', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_STATO_DIR = $statoRb2 })
    Check 'busy-task-recorded-branch-no-prefix: a task whose recorded branch differs is not current just because the branch starts with its id' ($r.Code -eq 5 -and $r.Text.Contains('held by PROC2')) "code=$($r.Code) $($r.Text)"

    $r = Run $verify @('-Stage', 'all', '-RequireIdle', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_FREERAM_MB = '1000' })
    Check 'busy-ram: exit 5 and the RAM reason' ($r.Code -eq 5 -and $r.Text.Contains('WAIT idle: ram free 1000 MB < 3000 MB held by machine')) "code=$($r.Code) $($r.Text)"
    $r = Run $verify @('-Stage', 'all', '-RequireIdle', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_FREERAM_MB = 'error' })
    Check 'busy-ram-unreadable: fail closed, exit 5' ($r.Code -eq 5 -and $r.Text.Contains('unreadable')) "code=$($r.Code) $($r.Text)"
    $r = Run $verify @('-Stage', 'all', '-RequireIdle', '-CheckIdleOnly', '-SkipRamCheck') (Idle @{ RYZHUK_VERIFY_FREERAM_MB = '1' })
    Check 'busy-ram-skip: -SkipRamCheck skips the RAM reason (owner only)' ($r.Code -eq 0 -and $r.Text.Contains('IDLE ok')) "code=$($r.Code) $($r.Text)"

    # a held test lock: this process owns the named mutex and writes the holder file
    $created = $false
    $mutex = New-Object System.Threading.Mutex($false, $lockMutexName, [ref]$created)
    $null = $mutex.WaitOne(0)
    Set-Content -LiteralPath $lockFile -Value ("{0}|{1:o}|{2}" -f 4242, [DateTime]::UtcNow, 'selftest') -Encoding ascii
    $r = Run $verify @('-Stage', 'all', '-RequireIdle', '-CheckIdleOnly') (Idle)
    Check 'busy-lock: exit 5 and the lock holder pid' ($r.Code -eq 5 -and $r.Text.Contains('WAIT idle: test lock held by pid 4242')) "code=$($r.Code) $($r.Text)"
    # PROC2 review B: a lock-timeout TEST FAIL (exit 1) also leaves a fail record
    $repoL = NewRepo 'repo-lock'
    $r = Run (Join-Path $repoL 'scripts\verify.ps1') @('-Stage', 'test', '-NoRestore', '-NoLint', '-LockTimeoutMinutes', '0') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal })
    $gate = ReadGate $repoL
    Check 'json-lock-timeout: TEST FAIL on a held lock exits 1 and leaves a fail record' ($r.Code -eq 1 -and $r.Text.Contains('TEST FAIL: verify lock still held') -and $gate -and $gate.result -eq 'fail' -and $gate.stage -eq 'test') "code=$($r.Code) $($r.Text) json=$($gate | ConvertTo-Json -Compress)"
    $r = Run $verify @('-Stage', 'build', '-RequireIdle', '-CheckIdleOnly') (Idle)
    Check 'stage-build-not-applicable: build never checks idle (exit 0)' ($r.Code -eq 0 -and -not $r.Text.Contains('WAIT idle')) "code=$($r.Code) $($r.Text)"
    $r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly') (Idle @{ RYZHUK_VERIFY_ACTIVE_TASKS = 'PROC9' })
    Check 'default-unchanged: without -RequireIdle/-CheckIdleOnly a held lock and a busy task change nothing' ($r.Code -eq 0 -and $r.Text.Contains('RAM OK free 99999 MB') -and -not $r.Text.Contains('idle') -and -not $r.Text.Contains('IDLE')) "code=$($r.Code) $($r.Text)"
    $mutex.ReleaseMutex(); $mutex.Dispose(); $mutex = $null
    Remove-Item -LiteralPath $lockFile -Force
    $r = Run $verify @('-Stage', 'all', '-RequireIdle', '-CheckIdleOnly') (Idle)
    Check 'idle-ok: lock released, nothing busy: exit 0 and IDLE ok' ($r.Code -eq 0 -and $r.Text.Contains('IDLE ok') -and -not $r.Text.Contains('WAIT')) "code=$($r.Code) $($r.Text)"
    $r = Run $verify @('-Stage', 'all', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_ACTIVE_TASKS = 'PROC9' })
    Check 'check-idle-only-without-require: -CheckIdleOnly alone still checks (exit 5)' ($r.Code -eq 5) "code=$($r.Code) $($r.Text)"
    # abandoned lock (holder died): not busy
    $helper = Join-Path $tmp 'holder.ps1'
    WriteText $helper ('$c = $false; $m = New-Object System.Threading.Mutex($false, ''' + $lockMutexName + ''', [ref]$c); $null = $m.WaitOne(0); exit 0')
    $null = Run $helper @() @{}
    $r = Run $verify @('-Stage', 'all', '-RequireIdle', '-CheckIdleOnly') (Idle)
    Check 'lock-abandoned: a holder that exited without release does not block' ($r.Code -eq 0 -and $r.Text.Contains('IDLE ok')) "code=$($r.Code) $($r.Text)"

    # ================= 2. STATO.json source (hostile inputs; only the fake STATO dir is read)
    $doc = "{`r`n  `"task`": {`r`n    `"OTHERA`": {`"stato`": `"lanciata`"},`r`n    `"DONEB`": {`"stato`": `"chiusa`"},`r`n    `"proc2`": {`"stato`": `"lanciata`"},`r`n    `"QUEUEC`": {`"stato`": `"in_coda`"}`r`n  }`r`n}`r`n"
    $d = StatoDir 'stato-ok' ([byte[]]($bom + $utf8.GetBytes($doc)))
    $r = Run $verify @('-Stage', 'all', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_STATO_DIR = $d })
    Check 'stato-bom-crlf: only the other lanciata task counts (BOM + CRLF file)' ($r.Code -eq 5 -and $r.Text.Contains('held by OTHERA') -and -not $r.Text.Contains('DONEB') -and -not $r.Text.Contains('QUEUEC') -and -not $r.Text.Contains('held by proc2')) "code=$($r.Code) $($r.Text)"
    $dU = StatoDir ("stato-" + [char]0x00FC + "-" + [char]0x4E2D) ([byte[]]($utf8.GetBytes('{"task":{"NOANSI":{"stato":"lanciata"}}}')))
    $r = Run $verify @('-Stage', 'all', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_STATO_DIR = $dU })
    Check 'stato-nonascii-path: a non-ASCII STATO dir is read' ($r.Code -eq 5 -and $r.Text.Contains('held by NOANSI')) "code=$($r.Code) $($r.Text)"
    $hostile = [ordered]@{
        'malformed'   = $utf8.GetBytes('{"task": {oops')
        'oversize'    = $utf8.GetBytes('{"task":{"BIG":{"stato":"lanciata"}},"pad":"' + ('x' * 1200000) + '"}')
        'nul'         = $utf8.GetBytes("{`"task`":{`"NULL`":{`"stato`":`"lanciata`"}}}`0")
        'badutf8'     = [byte[]](0x7B, 0xC3, 0x28, 0x7D)
        'wrong-shape' = $utf8.GetBytes('[1,2,3]')
        'no-task'     = $utf8.GetBytes('{"tasks":{"X":{"stato":"lanciata"}}}')
        'empty'       = [byte[]]@()
    }
    foreach ($k in $hostile.Keys) {
        $d = StatoDir "stato-$k" ([byte[]]$hostile[$k])
        $r = Run $verify @('-Stage', 'all', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_STATO_DIR = $d })
        Check "stato-hostile-$k`: unreadable => IDLE UNKNOWN, treated as not busy (exit 0)" ($r.Code -eq 0 -and $r.Text.Contains('IDLE UNKNOWN') -and -not $r.Text.Contains('WAIT idle')) "code=$($r.Code) $($r.Text)"
    }
    $d = StatoDir 'stato-missing' $null
    $r = Run $verify @('-Stage', 'all', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_STATO_DIR = $d })
    Check 'stato-missing: absent file => IDLE UNKNOWN, exit 0' ($r.Code -eq 0 -and $r.Text.Contains('IDLE UNKNOWN')) "code=$($r.Code) $($r.Text)"
    $d = StatoDir 'stato-badid' ([byte[]]$utf8.GetBytes('{"task":{"..\\evil;x":{"stato":"lanciata"},"GOOD1":{"stato":"lanciata"}}}'))
    $r = Run $verify @('-Stage', 'all', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_STATO_DIR = $d })
    Check 'stato-hostile-badid: a path-like task id is never echoed as a task; valid one still counts' ($r.Code -eq 5 -and $r.Text.Contains('held by GOOD1') -and -not $r.Text.Contains('evil') -and $r.Text.Contains('IDLE UNKNOWN')) "code=$($r.Code) $($r.Text)"
    $r = Run $verify @('-Stage', 'all', '-CheckIdleOnly') (Idle @{ RYZHUK_VERIFY_ACTIVE_TASKS = 'ok1,bad id;calc,' + ('A' * 5000) })
    Check 'seam-hostile-ids: invalid/very long ids are dropped with IDLE UNKNOWN, valid one counts' ($r.Code -eq 5 -and $r.Text.Contains('held by ok1') -and $r.Text.Contains('IDLE UNKNOWN') -and -not $r.Text.Contains('calc') -and $r.Text.Length -lt 2000) "code=$($r.Code) len=$($r.Text.Length) $($r.Text)"
    $r = Run $verify @('-Stage', 'all', '-CheckIdleOnly', '-MinFreeRamMB', '0') (Idle)
    Check 'wrong-argument: -MinFreeRamMB 0 is refused, nothing checked' ($r.Code -ne 0 -and $r.Code -ne 5 -and -not $r.Text.Contains('IDLE ok')) "code=$($r.Code) $($r.Text)"
    $r = Run $verify @('-Stage', 'all', '-CheckIdleOnly', '-CheckIdleOnly') (Idle)
    Check 'duplicate-switch: repeating -CheckIdleOnly is refused or harmless (never a false busy)' ($r.Code -ne 5) "code=$($r.Code) $($r.Text)"

    # ================= 3. production default invocation: no seam at all, USERPROFILE = temp dir holding a fake STATO.json
    $sess = Join-Path $fakeProfile '.claude\tools\sessions'
    New-Item -ItemType Directory -Force -Path $sess | Out-Null
    WriteText (Join-Path $sess 'STATO.json') '{"task":{"REALSRC":{"stato":"lanciata"}}}'
    $r = Run $verify @('-Stage', 'all', '-RequireIdle', '-CheckIdleOnly', '-MinFreeRamMB', '1') @{ USERPROFILE = $fakeProfile }
    Check 'default-invocation: without RYZHUK_SELFTEST the STATO.json under USERPROFILE\.claude\tools\sessions is read' ($r.Code -eq 5 -and $r.Text.Contains('held by REALSRC')) "code=$($r.Code) $($r.Text)"
    $r = Run $verify @('-Stage', 'all', '-RequireIdle', '-CheckIdleOnly', '-MinFreeRamMB', '1') @{ USERPROFILE = $fakeProfile; RYZHUK_VERIFY_ACTIVE_TASKS = 'SEAMONLY'; RYZHUK_VERIFY_FREERAM_MB = '1'; RYZHUK_VERIFY_STATO_DIR = $emptyStato }
    Check 'seam-ignored-without-selftest: seam variables do nothing without RYZHUK_SELFTEST=1' (-not $r.Text.Contains('SEAMONLY') -and $r.Text.Contains('held by REALSRC')) "code=$($r.Code) $($r.Text)"
    $tokens = $null; $errs = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($verify, [ref]$tokens, [ref]$errs)
    foreach ($pn in 'RequireIdle', 'CheckIdleOnly') {
        $pa = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq $pn } | Select-Object -First 1
        Check "default-off: -$pn is an off-by-default switch" ($pa -and $pa.StaticType -eq [System.Management.Automation.SwitchParameter] -and -not $pa.DefaultValue) ''
    }

    # ================= 4. -RequireIdle on the real gate path (throwaway repo + fake dotnet): refuses BEFORE anything is built
    $repoA = NewRepo 'repo-gate'
    $gateScript = Join-Path $repoA 'scripts\verify.ps1'
    Remove-Item -LiteralPath $marker -Force -ErrorAction SilentlyContinue
    $r = Run $gateScript @('-Stage', 'all', '-NoLint', '-RequireIdle') (Idle @{ RYZHUK_VERIFY_ACTIVE_TASKS = 'PROC9'; PATH = $fakePath; LOCALAPPDATA = $fakeLocal; FAKE_DOTNET_MARKER = $marker })
    Check 'gate-refuses-busy: -Stage all -RequireIdle on a busy machine exits 5, no dotnet call, no FULL GATE count' ($r.Code -eq 5 -and $r.Text.Contains('WAIT idle') -and -not (Test-Path -LiteralPath $marker) -and -not $r.Text.Contains('FULL GATE') -and -not $r.Text.Contains('RESTORE')) "code=$($r.Code) $($r.Text)"
    $r = Run $gateScript @('-Stage', 'all', '-NoLint') (Idle @{ RYZHUK_VERIFY_ACTIVE_TASKS = 'PROC9'; PATH = $fakePath; LOCALAPPDATA = $fakeLocal; FAKE_DOTNET_MARKER = $marker; FAKE_DOTNET_MODE = 'fail' })
    Check 'gate-default-unchanged: without -RequireIdle the same busy machine still starts the gate (restore runs, fake red => exit 1)' ($r.Code -eq 1 -and $r.Text.Contains('RESTORE FAIL') -and (Test-Path -LiteralPath $marker)) "code=$($r.Code) $($r.Text)"
    $gate = ReadGate $repoA
    Check 'json-restore-fail: RESTORE FAIL also leaves a fail record' ($gate -and $gate.result -eq 'fail' -and $gate.stage -eq 'all') ''
    Remove-Item -LiteralPath (Join-Path $repoA '.git\last-gate.json') -Force -ErrorAction SilentlyContinue
    $r = Run $gateScript @('-Stage', 'build', '-NoLint', '-RequireIdle') (Idle @{ RYZHUK_VERIFY_ACTIVE_TASKS = 'PROC9'; PATH = $fakePath; LOCALAPPDATA = $fakeLocal; FAKE_DOTNET_MODE = 'pass' })
    Check 'gate-build-not-gated: -Stage build -RequireIdle ignores a busy machine' ($r.Code -eq 0 -and $r.Text.Contains('BUILD PASS')) "code=$($r.Code) $($r.Text)"
    Remove-Item -LiteralPath $marker -Force -ErrorAction SilentlyContinue
    $r = Run $gateScript @('-Stage', 'all', '-NoLint', '-RequireIdle') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal; FAKE_DOTNET_MARKER = $marker; FAKE_DOTNET_MODE = 'pass' })
    Check 'gate-idle-proceeds: idle + -RequireIdle runs restore, build and test, exit 0' ($r.Code -eq 0 -and $r.Text.Contains('IDLE ok') -and $r.Text.Contains('BUILD PASS') -and $r.Text.Contains('TEST PASS')) "code=$($r.Code) $($r.Text)"

    # ================= 5. last-gate.json
    $repoB = NewRepo 'repo-json'
    $scriptB = Join-Path $repoB 'scripts\verify.ps1'
    $headB = (G $repoB @('rev-parse', 'HEAD') | Select-Object -First 1)
    $treeB = (G $repoB @('rev-parse', 'HEAD^{tree}') | Select-Object -First 1)
    $r = Run $scriptB @('-Stage', 'build', '-NoRestore', '-NoLint') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal; FAKE_DOTNET_MODE = 'fail' })
    $gate = ReadGate $repoB
    Check 'json-fields: a failing build exits 1 and writes all fields' ($r.Code -eq 1 -and $gate -and $gate.tree -eq $treeB -and $gate.head -eq $headB -and $gate.stage -eq 'build' -and $gate.result -eq 'fail' -and $null -eq $gate.passed -and $null -eq $gate.failed -and $gate.seconds -ge 0 -and $gate.log -like '*ryzhuk-verify-*.log' -and $gate.timestamp -match '^\d{4}-\d\d-\d\dT' -and $gate.clean -eq $true) "code=$($r.Code) $($r.Text) json=$($gate | ConvertTo-Json -Compress)"
    Check 'json-timestamp-iso: timestamp parses as a round-trip ISO date' ($gate -and [DateTime]::TryParse([string]$gate.timestamp, [ref]([DateTime]::MinValue))) ''
    $r = Run $scriptB @('-Stage', 'fast', '-NoRestore', '-NoLint') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal; FAKE_DOTNET_MODE = 'fail' })
    $gate = ReadGate $repoB
    Check 'json-test-fail-counts: a red fast run records result fail and passed 10 / failed 2' ($r.Code -eq 1 -and $gate -and $gate.stage -eq 'fast' -and $gate.result -eq 'fail' -and $gate.passed -eq 10 -and $gate.failed -eq 2) "code=$($r.Code) $($r.Text) json=$($gate | ConvertTo-Json -Compress)"
    $r = Run $scriptB @('-Stage', 'fast', '-NoRestore', '-NoLint') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal; FAKE_DOTNET_MODE = 'pass' })
    $gate = ReadGate $repoB
    Check 'json-pass: a green fast run overwrites the file with result pass, passed 12 / failed 0' ($r.Code -eq 0 -and $gate -and $gate.result -eq 'pass' -and $gate.passed -eq 12 -and $gate.failed -eq 0) "code=$($r.Code) $($r.Text)"
    Check 'json-no-temp-left: no last-gate.json.*.tmp remains' (@(Get-ChildItem -LiteralPath (Join-Path $repoB '.git') -Filter 'last-gate.json.*.tmp' -Force).Count -eq 0) ''
    $r = Run $scriptB @('-Stage', 'fast', '-NoRestore', '-NoLint', '-Filter', 'FullyQualifiedName~Bogus') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal; FAKE_DOTNET_MODE = 'pass' })
    $gate = ReadGate $repoB
    Check 'json-filter-recorded: a filtered run records its filter' ($gate -and $gate.filter -eq 'FullyQualifiedName~Bogus') ''
    Set-Content -LiteralPath (Join-Path $repoB 'dirty.txt') -Value 'x'
    $r = Run $scriptB @('-Stage', 'build', '-NoRestore', '-NoLint') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal; FAKE_DOTNET_MODE = 'pass' })
    $gate = ReadGate $repoB
    Check 'json-dirty-tree: an uncommitted file is recorded as clean=false' ($gate -and $gate.clean -eq $false -and $gate.stage -eq 'build') ''
    Remove-Item -LiteralPath (Join-Path $repoB 'dirty.txt') -Force
    # PROC2 review B: the early exits after a build/test started also leave a record, exit codes unchanged
    $lastGateFile = Join-Path $repoB '.git\last-gate.json'
    Remove-Item -LiteralPath $lastGateFile -Force -ErrorAction SilentlyContinue
    $r = Run $scriptB @('-Stage', 'fast', '-NoRestore', '-NoLint', '-Coverage', '-Filter', 'FullyQualifiedName~X') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal })
    $gate = ReadGate $repoB
    Check 'json-coverage-misuse: -Coverage with -Filter exits 1 and leaves a fail record' ($r.Code -eq 1 -and $r.Text.Contains('COVERAGE FAIL') -and $gate -and $gate.result -eq 'fail' -and $gate.stage -eq 'fast') "code=$($r.Code) $($r.Text) json=$($gate | ConvertTo-Json -Compress)"
    Remove-Item -LiteralPath $lastGateFile -Force -ErrorAction SilentlyContinue
    $r = Run $scriptB @('-Stage', 'all', '-NoRestore', '-NoLint', '-RamTimeoutMinutes', '0') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal; RYZHUK_VERIFY_FREERAM_MB = '1000'; FAKE_DOTNET_MODE = 'pass' })
    $gate = ReadGate $repoB
    Check 'json-ram-timeout-before-build: RAM TIMEOUT (exit 3) before the build (PROC-AUTO1-A) leaves a fail record' ($r.Code -eq 3 -and -not $r.Text.Contains('BUILD PASS') -and $r.Text.Contains('RAM TIMEOUT') -and $gate -and $gate.result -eq 'fail' -and $gate.stage -eq 'all') "code=$($r.Code) $($r.Text) json=$($gate | ConvertTo-Json -Compress)"
    Remove-Item -LiteralPath $lastGateFile -Force -ErrorAction SilentlyContinue
    $r = Run $scriptB @('-Stage', 'all', '-NoRestore', '-NoLint') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal; RYZHUK_VERIFY_FREERAM_MB = 'abc'; FAKE_DOTNET_MODE = 'pass' })
    $gate = ReadGate $repoB
    Check 'json-ram-unreadable-before-build: RAM UNREADABLE (exit 4) before the build (PROC-AUTO1-A) leaves a fail record' ($r.Code -eq 4 -and -not $r.Text.Contains('BUILD PASS') -and $r.Text.Contains('RAM UNREADABLE') -and $gate -and $gate.result -eq 'fail') "code=$($r.Code) $($r.Text) json=$($gate | ConvertTo-Json -Compress)"
    # not written for -ShowFilter, -CheckRamOnly, -CheckIdleOnly, GATE SKIP
    $lastGateFile = Join-Path $repoB '.git\last-gate.json'
    foreach ($case in @(@('showfilter', @('-Stage', 'test', '-NoLint', '-ShowFilter')), @('checkramonly', @('-Stage', 'test', '-NoLint', '-CheckRamOnly')), @('checkidleonly', @('-Stage', 'test', '-NoLint', '-CheckIdleOnly')))) {
        Remove-Item -LiteralPath $lastGateFile -Force -ErrorAction SilentlyContinue
        $r = Run $scriptB $case[1] (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal })
        Check "json-not-written-$($case[0]): no last-gate.json" ($r.Code -eq 0 -and -not (Test-Path -LiteralPath $lastGateFile)) "code=$($r.Code) $($r.Text)"
    }
    Remove-Item -LiteralPath $lastGateFile -Force -ErrorAction SilentlyContinue
    Set-Content -LiteralPath (Join-Path $repoB '.git\ryzhuk-gated-trees') -Value $treeB -Encoding ascii
    $r = Run $scriptB @('-SkipIfGated', '-NoLint') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal })
    Check 'json-not-written-gate-skip: GATE SKIP writes no last-gate.json' ($r.Code -eq 0 -and $r.Text.Contains('GATE SKIP') -and -not (Test-Path -LiteralPath $lastGateFile)) "code=$($r.Code) $($r.Text)"

    # SBOM2: -Stage sbom never writes or touches last-gate.json (a stub sbom.ps1 exits 0 or 1 on demand)
    $repoS = NewRepo 'repo-sbom'
    $scriptS = Join-Path $repoS 'scripts\verify.ps1'
    $lastGateS = Join-Path $repoS '.git\last-gate.json'
    $prevGateText = '{"result":"pass","stage":"all","marker":"previous real gate"}'
    WriteText (Join-Path $repoS 'scripts\sbom.ps1') 'exit 0'
    Remove-Item -LiteralPath $lastGateS -Force -ErrorAction SilentlyContinue
    $r = Run $scriptS @('-Stage', 'sbom', '-NoLint') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal })
    Check 'json-not-written-sbom: green sbom stage creates no last-gate.json' ($r.Code -eq 0 -and -not (Test-Path -LiteralPath $lastGateS)) "code=$($r.Code) $($r.Text)"
    WriteText $lastGateS $prevGateText
    $r = Run $scriptS @('-Stage', 'sbom', '-NoLint') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal })
    Check 'json-not-written-sbom-keeps-previous: green sbom stage leaves an existing record byte-identical' ($r.Code -eq 0 -and [IO.File]::ReadAllText($lastGateS) -ceq $prevGateText) "code=$($r.Code) $($r.Text)"
    WriteText (Join-Path $repoS 'scripts\sbom.ps1') 'exit 1'
    $r = Run $scriptS @('-Stage', 'sbom', '-NoLint') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal })
    Check 'json-not-written-sbom-fail: failing sbom stage exits 1, prints SBOM stage FAILED, record unchanged' ($r.Code -eq 1 -and $r.Text.Contains('SBOM stage FAILED') -and [IO.File]::ReadAllText($lastGateS) -ceq $prevGateText) "code=$($r.Code) $($r.Text)"
    Remove-Item -LiteralPath $lastGateS -Force -ErrorAction SilentlyContinue
    $r = Run $scriptS @('-Stage', 'sbom', '-NoLint') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal })
    Check 'json-not-written-sbom-fail-nofile: failing sbom stage creates no last-gate.json' ($r.Code -eq 1 -and -not (Test-Path -LiteralPath $lastGateS)) "code=$($r.Code) $($r.Text)"

    # unwritable target (a directory sits where the file must go): the exit code is the gate's, not the writer's
    $repoC = NewRepo 'repo-nowrite'
    $scriptC = Join-Path $repoC 'scripts\verify.ps1'
    New-Item -ItemType Directory -Force -Path (Join-Path $repoC '.git\last-gate.json') | Out-Null
    $r = Run $scriptC @('-Stage', 'build', '-NoRestore', '-NoLint') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal; FAKE_DOTNET_MODE = 'fail' })
    Check 'json-nonwrite-safe: red build with an unwritable record still exits 1' ($r.Code -eq 1 -and $r.Text.Contains('BUILD FAIL')) "code=$($r.Code) $($r.Text)"
    $r = Run $scriptC @('-Stage', 'build', '-NoRestore', '-NoLint') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal; FAKE_DOTNET_MODE = 'pass' })
    Check 'json-nonwrite-safe-green: green build with an unwritable record still exits 0' ($r.Code -eq 0 -and $r.Text.Contains('BUILD PASS')) "code=$($r.Code) $($r.Text)"
    Check 'json-nonwrite-no-temp: the failed write leaves no temp file' (@(Get-ChildItem -LiteralPath (Join-Path $repoC '.git') -Filter 'last-gate.json.*.tmp' -Force).Count -eq 0) ''

    # non-ASCII repo path
    $repoU = NewRepo ("repo-" + [char]0x00E9 + [char]0x4E2D + " dir")
    $scriptU = Join-Path $repoU 'scripts\verify.ps1'
    $treeU = (G $repoU @('rev-parse', 'HEAD^{tree}') | Select-Object -First 1)
    $r = Run $scriptU @('-Stage', 'build', '-NoRestore', '-NoLint') (Idle @{ PATH = $fakePath; LOCALAPPDATA = $fakeLocal; FAKE_DOTNET_MODE = 'fail' })
    $gate = ReadGate $repoU
    Check 'json-nonascii: a non-ASCII repo path still produces valid JSON with the right tree' ($r.Code -eq 1 -and $gate -and $gate.tree -eq $treeU -and $gate.result -eq 'fail') "code=$($r.Code) $($r.Text)"

    # ================= 6. cloud-merge: a red fast stage means no push and UNDONE
    $origin = Join-Path $tmp 'cm-origin.git'
    $seed = Join-Path $tmp 'cm-seed'
    $work = Join-Path $tmp ("cm-work " + [char]0x00FC)
    $vlog = Join-Path $tmp 'cm-verify.log'
    $stubVerify = Join-Path $tmp 'cm-stub-verify.ps1'
    $stubLeaks = Join-Path $tmp 'cm-stub-gitleaks.ps1'
    $bomEnc = New-Object Text.UTF8Encoding($true)
    $stubLines = @(
        'param([Parameter(ValueFromRemainingArguments=$true)]$a)',
        ('Add-Content -LiteralPath ''' + $vlog + ''' -Value ($a -join '' '')'),
        'if ($a -contains ''fast'') { Write-Output ''fast stage is red''; exit 1 }',
        'exit 0')
    [IO.File]::WriteAllText($stubVerify, (($stubLines -join "`r`n") + "`r`n"), $bomEnc)
    [IO.File]::WriteAllText($stubLeaks, "exit 0`r`n", $bomEnc)
    $env:GIT_TERMINAL_PROMPT = '0'
    G $tmp @('init', '-q', '--bare', '-b', 'main', $origin) | Out-Null
    G $tmp @('clone', '-q', $origin, $seed) | Out-Null
    WriteText (Join-Path $seed 'base.txt') "base`n"
    G $seed @('add', '-A') | Out-Null
    G $seed @('commit', '-q', '-m', 'base') | Out-Null
    G $seed @('branch', '-M', 'main') | Out-Null
    G $seed @('push', '-q', 'origin', 'main') | Out-Null
    G $seed @('checkout', '-q', '-b', 'task/CLOUD-P1') | Out-Null
    WriteText (Join-Path $seed 'p1.txt') "p1`n"
    G $seed @('add', '-A') | Out-Null
    G $seed @('commit', '-q', '-m', 'cloud p1') | Out-Null
    G $seed @('push', '-q', 'origin', 'task/CLOUD-P1') | Out-Null
    G $tmp @('clone', '-q', $origin, $work) | Out-Null
    $before = (G $work @('rev-parse', 'HEAD') | Select-Object -First 1)
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& powershell -NoProfile -File $cm -RepoPath $work -VerifyScript $stubVerify -GitleaksCmd $stubLeaks -Branch task/CLOUD-P1 2>&1 | ForEach-Object { "$_" })
    $cmCode = $LASTEXITCODE
    $ErrorActionPreference = $p
    $cmText = $o -join "`n"
    $afterWork = (G $work @('rev-parse', 'HEAD') | Select-Object -First 1)
    $originMain = (G $tmp @('--git-dir', $origin, 'rev-parse', 'refs/heads/main') | Select-Object -First 1)
    $vl = @(Get-Content -LiteralPath $vlog)
    Check 'cm-red-fast-undo: red fast stage => exit 1, GATE FAIL, UNDONE, HEAD restored, origin main untouched, no PUSHED' ($cmCode -eq 1 -and $cmText -match 'GATE FAIL \(-Stage fast -NoRestore\)' -and $cmText -match 'UNDONE' -and $cmText -notmatch 'PUSHED' -and $afterWork -eq $before -and $originMain -eq $before -and -not (Test-Path -LiteralPath (Join-Path $work 'p1.txt'))) "code=$cmCode $cmText"
    Check 'cm-build-then-fast: the merged tree is built first, then fast tests run on it' ($vl.Count -eq 2 -and $vl[0] -eq '-Stage build' -and $vl[1] -eq '-Stage fast -NoRestore') ($vl -join ' | ')
}
finally {
    if ($mutex) { try { $mutex.ReleaseMutex() } catch { }; $mutex.Dispose() }
    if (Test-Path -LiteralPath $lockFile) { Remove-Item -LiteralPath $lockFile -Force -ErrorAction SilentlyContinue }
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}

if ($script:fails -eq 0) { Write-Output 'ALL PASS'; exit 0 }
Write-Output "FAILED $($script:fails)"
exit 1
