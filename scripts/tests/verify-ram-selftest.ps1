<#
.SYNOPSIS
  Self-test of the free-RAM wait of scripts/verify.ps1 (GATERAM1). Uses only the fake free-RAM seam (honoured under RYZHUK_SELFTEST=1),
  `-CheckRamOnly` (runs the RAM gate and exits, nothing is built or tested) and a throwaway git repo under %TEMP% for the
  -SkipIfGated ordering case. Never starts dotnet, never touches the real gated-trees ledger. PASS/FAIL per case, exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$verify = Join-Path (Split-Path $PSScriptRoot -Parent) 'verify.ps1'
$script:fails = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}

# Runs `powershell -NoProfile -File <script> @args` with exactly the given RYZHUK_* seam variables set (all others removed).
function Run([string]$script, [string[]]$a, [hashtable]$envSet = @{}) {
    $names = 'RYZHUK_SELFTEST', 'RYZHUK_VERIFY_FREERAM_MB', 'RYZHUK_VERIFY_FREERAM_SEQ', 'RYZHUK_VERIFY_RAM_POLL_SECONDS', 'RYZHUK_VERIFY_MEMINFO_PATH',
        'RYZHUK_VERIFY_RAMTRIM', 'RYZHUK_VERIFY_RAMTRIM_TIMEOUT_SECONDS', 'RYZHUK_VERIFY_LOCK_NAME'
    $saved = @{}
    foreach ($n in $names) { $saved[$n] = [Environment]::GetEnvironmentVariable($n); [Environment]::SetEnvironmentVariable($n, $null) }
    foreach ($k in $envSet.Keys) { if (-not $saved.ContainsKey($k)) { $saved[$k] = [Environment]::GetEnvironmentVariable($k); $names += $k } }
    foreach ($k in $envSet.Keys) { [Environment]::SetEnvironmentVariable($k, [string]$envSet[$k]) }
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        $o = @(& powershell -NoProfile -File $script @a 2>&1 | ForEach-Object { "$_" })
        $code = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $p
        foreach ($n in $names) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) }
    }
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n") }
}
function Gate([hashtable]$extra) { $h = @{ RYZHUK_SELFTEST = '1' }; foreach ($k in $extra.Keys) { $h[$k] = $extra[$k] }; return $h }

# 1. low forever + 0-minute timeout: WAIT line, RAM TIMEOUT, distinct exit code 3, nothing started
$r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-RamTimeoutMinutes', '0') (Gate @{ RYZHUK_VERIFY_FREERAM_MB = '1000' })
Check '1 low RAM, 0-min timeout: WAIT ram free line' ($r.Text.Contains('WAIT ram free 1000 MB < 3000 MB')) $r.Text
Check '1 low RAM, 0-min timeout: RAM TIMEOUT and exit 3' ($r.Code -eq 3 -and $r.Text.Contains('RAM TIMEOUT free 1000 MB') -and -not $r.Text.Contains('RAM OK')) "code=$($r.Code) $($r.Text)"

# 2. sequence low,low,high: waits then proceeds
$r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-RamTimeoutMinutes', '1') (Gate @{ RYZHUK_VERIFY_FREERAM_SEQ = '1000, 1500,5000'; RYZHUK_VERIFY_RAM_POLL_SECONDS = '0' })
Check '2 low,low,high: waits (WAIT line) then proceeds (RAM OK, exit 0)' ($r.Code -eq 0 -and $r.Text.Contains('WAIT ram free 1000 MB') -and $r.Text.Contains('RAM OK free 5000 MB')) "code=$($r.Code) $($r.Text)"
$r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly') (Gate @{ RYZHUK_VERIFY_FREERAM_MB = '3000' })
Check '2b free RAM exactly at the threshold proceeds' ($r.Code -eq 0 -and $r.Text.Contains('RAM OK free 3000 MB')) "code=$($r.Code) $($r.Text)"
$r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-RamTimeoutMinutes', '0') (Gate @{ RYZHUK_VERIFY_FREERAM_MB = '2999' })
Check '2c free RAM 2999 MB < 3000 MB times out' ($r.Code -eq 3) "code=$($r.Code) $($r.Text)"

# 3. build and fast never check RAM
foreach ($st in 'build', 'fast') {
    $r = Run $verify @('-Stage', $st, '-NoLint', '-CheckRamOnly', '-RamTimeoutMinutes', '0') (Gate @{ RYZHUK_VERIFY_FREERAM_MB = '1' })
    Check "3 stage $st with fake low RAM: no WAIT, no timeout, exit 0" ($r.Code -eq 0 -and -not $r.Text.Contains('WAIT') -and -not $r.Text.Contains('RAM TIMEOUT')) "code=$($r.Code) $($r.Text)"
}

# 4. seam ignored without RYZHUK_SELFTEST=1 (negative): fake 0 MB would time out; the real check with a 1 MB threshold passes
$r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-MinFreeRamMB', '1', '-RamTimeoutMinutes', '0') @{ RYZHUK_VERIFY_FREERAM_MB = '0' }
Check '4 seam value ignored without RYZHUK_SELFTEST=1 (real RAM used)' ($r.Code -eq 0 -and $r.Text -match 'RAM OK free [1-9]\d* MB' -and -not $r.Text.Contains('free 0 MB')) "code=$($r.Code) $($r.Text)"
$r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-MinFreeRamMB', '1', '-RamTimeoutMinutes', '0') @{ RYZHUK_VERIFY_FREERAM_SEQ = '0,0'; RYZHUK_VERIFY_FREERAM_MB = 'error' }
Check '4b sequence and error seam ignored without RYZHUK_SELFTEST=1' ($r.Code -eq 0 -and $r.Text -match 'RAM OK free [1-9]\d* MB') "code=$($r.Code) $($r.Text)"
$r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-MinFreeRamMB', '1', '-RamTimeoutMinutes', '0') @{ RYZHUK_SELFTEST = '0'; RYZHUK_VERIFY_FREERAM_MB = '0' }
Check '4c RYZHUK_SELFTEST=0 does not enable the seam' ($r.Code -eq 0 -and -not $r.Text.Contains('free 0 MB')) "code=$($r.Code) $($r.Text)"

# 5. unreadable RAM fails closed; -SkipRamCheck proceeds. Hostile seam values are all "unreadable", never "plenty".
foreach ($bad in 'error', 'abc', '-5', '99999999999999999999', '1e9', ('9' * 5000), '12 34', '0x10', '+') {
    $label = if ($bad.Length -gt 20) { "len$($bad.Length)" } else { $bad }
    $r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-RamTimeoutMinutes', '0') (Gate @{ RYZHUK_VERIFY_FREERAM_MB = $bad })
    Check "5 unreadable fake value '$label' fails closed (exit 4, RAM UNREADABLE)" ($r.Code -eq 4 -and $r.Text.Contains('RAM UNREADABLE') -and -not $r.Text.Contains('RAM OK')) "code=$($r.Code) $($r.Text)"
}
$r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-SkipRamCheck') (Gate @{ RYZHUK_VERIFY_FREERAM_MB = 'error' })
Check '5 -SkipRamCheck proceeds with unreadable RAM' ($r.Code -eq 0 -and $r.Text.Contains('RAM CHECK SKIPPED') -and -not $r.Text.Contains('RAM UNREADABLE')) "code=$($r.Code) $($r.Text)"
$r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-SkipRamCheck', '-RamTimeoutMinutes', '0') (Gate @{ RYZHUK_VERIFY_FREERAM_MB = '1' })
Check '5 -SkipRamCheck also skips the wait on low RAM' ($r.Code -eq 0 -and -not $r.Text.Contains('WAIT')) "code=$($r.Code) $($r.Text)"
$r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly') (Gate @{ RYZHUK_VERIFY_FREERAM_SEQ = '1000,,5000'; RYZHUK_VERIFY_RAM_POLL_SECONDS = '0' })
Check '5 sequence with an empty element fails closed (exit 4)' ($r.Code -eq 4 -and $r.Text.Contains('RAM UNREADABLE')) "code=$($r.Code) $($r.Text)"
$r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly') (Gate @{ RYZHUK_VERIFY_FREERAM_SEQ = "1000,5000`r`n"; RYZHUK_VERIFY_RAM_POLL_SECONDS = '0' })
Check '5 CRLF at the end of a sequence is tolerated' ($r.Code -eq 0 -and $r.Text.Contains('RAM OK free 5000 MB')) "code=$($r.Code) $($r.Text)"

# wrong arguments (usage): parameter validation, no wait
foreach ($pair in @(@('-MinFreeRamMB', '0'), @('-MinFreeRamMB', '-1'), @('-RamTimeoutMinutes', '-1'), @('-RamTimeoutMinutes', '99999'), @('-MinFreeRamMB', 'abc'))) {
    $r = Run $verify (@('-Stage', 'test', '-NoLint', '-CheckRamOnly') + $pair) (Gate @{ RYZHUK_VERIFY_FREERAM_MB = '5000' })
    Check "5b invalid $($pair[0]) $($pair[1]) is refused (non-zero, nothing checked)" ($r.Code -ne 0 -and -not $r.Text.Contains('RAM OK')) "code=$($r.Code) $($r.Text)"
}

# 5c. LINUXRAM1: off Windows the free RAM is MemAvailable from /proc/meminfo (fake file via the selftest-only seam)
if ($PSVersionTable.PSEdition -eq 'Core' -and -not $IsWindows) {
    $miDir = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-meminfo-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force -Path $miDir | Out-Null
    try {
        function NewMeminfo([string]$name, [string]$body) { $f = Join-Path $miDir $name; [IO.File]::WriteAllText($f, $body); return $f }
        $good = NewMeminfo 'good' "MemTotal:       16000000 kB`nMemFree:          100000 kB`nMemAvailable:    5242880 kB`nBuffers:            1000 kB`n"
        $r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly') (Gate @{ RYZHUK_VERIFY_MEMINFO_PATH = $good })
        Check '5c Linux: MemAvailable 5242880 kB = 5120 MB, RAM OK' ($r.Code -eq 0 -and $r.Text.Contains('RAM OK free 5120 MB')) "code=$($r.Code) $($r.Text)"
        $low = NewMeminfo 'low' "MemFree: 9000000 kB`nMemAvailable:    1024000 kB`n"
        $r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-RamTimeoutMinutes', '0') (Gate @{ RYZHUK_VERIFY_MEMINFO_PATH = $low })
        Check '5c Linux: low MemAvailable (MemFree ignored) times out, threshold unchanged' ($r.Code -eq 3 -and $r.Text.Contains('free 1000 MB < 3000 MB')) "code=$($r.Code) $($r.Text)"
        $bads = [ordered]@{
            'missing-file' = (Join-Path $miDir 'nope')
            'no-field'     = (NewMeminfo 'nofield' "MemTotal: 16000000 kB`nMemFree: 9000000 kB`n")
            'zero'         = (NewMeminfo 'zero' "MemAvailable: 0 kB`n")
            'not-a-number' = (NewMeminfo 'nan' "MemAvailable: lots kB`n")
            'no-unit'      = (NewMeminfo 'nounit' "MemAvailable: 5242880`n")
            'duplicate'    = (NewMeminfo 'dup' "MemAvailable: 5242880 kB`nMemAvailable: 5242880 kB`n")
            'empty'        = (NewMeminfo 'empty' '')
        }
        foreach ($k in $bads.Keys) {
            $r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-RamTimeoutMinutes', '0') (Gate @{ RYZHUK_VERIFY_MEMINFO_PATH = $bads[$k] })
            Check "5c Linux: unreadable meminfo '$k' fails closed (exit 4)" ($r.Code -eq 4 -and $r.Text.Contains('RAM UNREADABLE') -and -not $r.Text.Contains('RAM OK')) "code=$($r.Code) $($r.Text)"
        }
        $r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-MinFreeRamMB', '1', '-RamTimeoutMinutes', '0') @{ RYZHUK_VERIFY_MEMINFO_PATH = $bads['zero'] }
        Check '5c Linux: meminfo seam ignored without RYZHUK_SELFTEST=1 (real /proc/meminfo)' ($r.Code -eq 0 -and $r.Text -match 'RAM OK free [1-9]\d* MB') "code=$($r.Code) $($r.Text)"
    }
    finally { Remove-Item -LiteralPath $miDir -Recurse -Force -ErrorAction SilentlyContinue }
}

# 6. production defaults read from the parameter block; -SkipIfGated exits 0 BEFORE any RAM wait
$tokens = $null; $errs = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($verify, [ref]$tokens, [ref]$errs)
function DefaultOf([string]$p) {
    $pa = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq $p } | Select-Object -First 1
    if (-not $pa -or -not $pa.DefaultValue) { return $null }
    return $pa.DefaultValue.Extent.Text
}
Check '6 default -MinFreeRamMB is 3000' ((DefaultOf 'MinFreeRamMB') -eq '3000') "$(DefaultOf 'MinFreeRamMB')"
Check '6 default -RamTimeoutMinutes is 20' ((DefaultOf 'RamTimeoutMinutes') -eq '20') "$(DefaultOf 'RamTimeoutMinutes')"
$skipParam = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'SkipRamCheck' } | Select-Object -First 1
Check '6 -SkipRamCheck is an off-by-default switch' ($skipParam -and $skipParam.StaticType -eq [System.Management.Automation.SwitchParameter] -and -not $skipParam.DefaultValue) ''
$r = Run $verify @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-RamTimeoutMinutes', '0') (Gate @{ RYZHUK_VERIFY_FREERAM_MB = '2999' })
Check '6 default threshold 3000 is in force (2999 MB is below it)' ($r.Code -eq 3 -and $r.Text.Contains('< 3000 MB')) "code=$($r.Code) $($r.Text)"

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-ramwait-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
try {
    $repoScripts = Join-Path $tmp 'scripts'
    New-Item -ItemType Directory -Force -Path $repoScripts | Out-Null
    Copy-Item -LiteralPath $verify -Destination (Join-Path $repoScripts 'verify.ps1')
    Copy-Item -LiteralPath (Join-Path (Split-Path $verify -Parent) 'gate-ledger.ps1') -Destination (Join-Path $repoScripts 'gate-ledger.ps1')
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & git -C $tmp init -q 2>&1 | Out-Null
    & git -C $tmp add -A 2>&1 | Out-Null
    & git -C $tmp -c user.name=selftest -c user.email=selftest@example.invalid commit -q -m init 2>&1 | Out-Null
    $tree = @(& git -C $tmp rev-parse 'HEAD^{tree}')[0]
    $ErrorActionPreference = $p
    Set-Content -LiteralPath (Join-Path $tmp '.git\ryzhuk-gated-trees') -Value $tree -Encoding ascii
    $r = Run (Join-Path $repoScripts 'verify.ps1') @('-SkipIfGated', '-NoLint', '-RamTimeoutMinutes', '0') (Gate @{ RYZHUK_VERIFY_FREERAM_MB = '1' })
    Check '6 -SkipIfGated on a gated clean tree exits 0 before any RAM wait' ($r.Code -eq 0 -and $r.Text.Contains('GATE SKIP') -and -not $r.Text.Contains('WAIT') -and -not $r.Text.Contains('RAM TIMEOUT')) "code=$($r.Code) $($r.Text)"
}
finally { if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force } }

# non-ASCII script path: the RAM gate itself does not depend on the path (the git-common-dir lookup of verify.ps1 does not survive a
# non-ASCII repo path, a pre-existing limit outside this task; the product repo path is ASCII)
$tmpU = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-ram-s" + [char]0x00E9 + "lftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
try {
    New-Item -ItemType Directory -Force -Path (Join-Path $tmpU 'scripts') | Out-Null
    Copy-Item -LiteralPath $verify -Destination (Join-Path $tmpU 'scripts\verify.ps1')
    $r = Run (Join-Path $tmpU 'scripts\verify.ps1') @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-RamTimeoutMinutes', '0') (Gate @{ RYZHUK_VERIFY_FREERAM_MB = '1000' })
    Check '6b non-ASCII script path: low RAM still times out with exit 3' ($r.Code -eq 3 -and $r.Text.Contains('WAIT ram free 1000 MB')) "code=$($r.Code) $($r.Text)"
}
finally { if (Test-Path -LiteralPath $tmpU) { Remove-Item -LiteralPath $tmpU -Recurse -Force } }

# 7. GATERAM2B: on the first low reading the wait asks the RAM bot once (python -I ram_trim.py --apply --need <min>), then waits as before.
# One throwaway root: a fixture git repo (copy of verify.ps1), own TEMP/LOCALAPPDATA, a stub dotnet.exe first on PATH, fake ram_trim.py
# bots that record argv/pid and exit with a chosen code. Under RYZHUK_SELFTEST=1 verify never runs the trusted (real) ram_trim.py.
$bt = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-ramtrim-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$bRepo = Join-Path $bt 'repo'; $bTmp = Join-Path $bt 'tmp'; $bLocal = Join-Path $bt 'local'; $bBin = Join-Path $bt 'bin'
$bLock = 'ramtrim-selftest-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
try {
    New-Item -ItemType Directory -Force -Path (Join-Path $bRepo 'scripts'), $bTmp, $bLocal, $bBin | Out-Null
    foreach ($f in 'verify.ps1', 'gate-ledger.ps1') { Copy-Item -LiteralPath (Join-Path (Split-Path $verify -Parent) $f) -Destination (Join-Path $bRepo "scripts\$f") }
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & git -C $bRepo init -q 2>&1 | Out-Null
    & git -C $bRepo add -A 2>&1 | Out-Null
    & git -C $bRepo -c user.name=selftest -c user.email=selftest@example.invalid commit -q -m init 2>&1 | Out-Null
    $ErrorActionPreference = $p
    $stub = 'public static class StubDotnet { public static int Main(string[] a) { string d = System.Environment.GetEnvironmentVariable("STUB_DIR");' +
        ' if (!string.IsNullOrEmpty(d)) System.IO.File.AppendAllText(System.IO.Path.Combine(d, "dotnet-calls.txt"), string.Join(" ", a) + "\n");' +
        ' if (a.Length > 0 && a[0] == "test") System.Console.WriteLine("Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1, Duration: 1 s - Stub.dll (net10.0)");' +
        ' return 0; } }'
    Add-Type -TypeDefinition $stub -OutputAssembly (Join-Path $bBin 'dotnet.exe') -OutputType ConsoleApplication
    function NewBot([string]$dir, [int]$code, [int]$sleep = 0) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        $py = "import os, sys, time`nd = os.path.dirname(os.path.abspath(__file__))`nopen(os.path.join(d, 'pid.txt'), 'w').write(str(os.getpid()))`n" +
            "with open(os.path.join(d, 'calls.txt'), 'a') as f:`n    f.write('I=%d ' % sys.flags.isolated + ' '.join(sys.argv[1:]) + '\n')`n" +
            "print('fake ram_trim output', flush=True)`ntime.sleep($sleep)`nsys.exit($code)`n"
        $f = Join-Path $dir 'ram_trim.py'; [IO.File]::WriteAllText($f, $py); return $f
    }
    function BotCalls([string]$bot) { $c = Join-Path (Split-Path $bot -Parent) 'calls.txt'; if (Test-Path -LiteralPath $c) { return @([IO.File]::ReadAllLines($c)) } else { return @() } }
    function BRun([string[]]$a, [hashtable]$extra) {
        $h = @{ RYZHUK_SELFTEST = '1'; PATH = "$bBin;$env:PATH"; TEMP = $bTmp; TMP = $bTmp; LOCALAPPDATA = $bLocal; STUB_DIR = $bt; RYZHUK_VERIFY_LOCK_NAME = $bLock; RYZHUK_VERIFY_RAM_POLL_SECONDS = '0' }
        foreach ($k in $extra.Keys) { $h[$k] = $extra[$k] }
        return (Run (Join-Path $bRepo 'scripts\verify.ps1') $a $h)
    }
    $bTest = @('-Stage', 'test', '-NoRestore', '-NoLint')
    $try3000 = 'RAM FREE TRY ram_trim --need 3000 exit '

    # 7.1 -CheckRamOnly is a side-effect free probe: no bot call even with RAM low
    $b = NewBot (Join-Path $bTmp 'b1') 0
    $r = BRun @('-Stage', 'test', '-NoLint', '-CheckRamOnly', '-RamTimeoutMinutes', '1') @{ RYZHUK_VERIFY_FREERAM_SEQ = '2000,4000'; RYZHUK_VERIFY_RAMTRIM = $b }
    Check '7.1 -CheckRamOnly with low RAM: bot not called, output as before (RAM OK, no RAM FREE line)' ($r.Code -eq 0 -and (BotCalls $b).Count -eq 0 -and $r.Text.Contains('RAM OK free 4000 MB') -and -not $r.Text.Contains('RAM FREE')) "code=$($r.Code) calls=$((BotCalls $b).Count) $($r.Text)"

    # 7.2 production defaults (min 3000, real 90 s cap): one call with argv --apply --need 3000 under python -I, TRY line, then RAM OK
    $b = NewBot (Join-Path $bTmp 'b2') 0
    $r = BRun $bTest @{ RYZHUK_VERIFY_FREERAM_SEQ = '2000,4000'; RYZHUK_VERIFY_RAMTRIM = $b }
    $c = @(BotCalls $b); $iTry = $r.Text.IndexOf($try3000 + '0'); $iOk = $r.Text.IndexOf('RAM OK free 4000 MB')
    Check '7.2 low then high: the fake bot was called exactly once with argv -I + --apply --need 3000' ($c.Count -eq 1 -and $c[0] -ceq 'I=1 --apply --need 3000') "calls=$($c -join ' | ') $($r.Text)"
    Check '7.2 low then high: RAM FREE TRY ... exit 0 then RAM OK, tests ran on the stub dotnet, exit 0' ($r.Code -eq 0 -and $iTry -ge 0 -and $iOk -gt $iTry -and (Test-Path -LiteralPath (Join-Path $bt 'dotnet-calls.txt'))) "code=$($r.Code) $($r.Text)"

    # 7.3 RAM stays low for many polls (1 s poll, 1 min timeout): still one call, unchanged RAM TIMEOUT exit 3
    $b = NewBot (Join-Path $bTmp 'b3') 0
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $r = BRun ($bTest + @('-RamTimeoutMinutes', '1')) @{ RYZHUK_VERIFY_FREERAM_SEQ = '2000'; RYZHUK_VERIFY_RAM_POLL_SECONDS = '1'; RYZHUK_VERIFY_RAMTRIM = $b }
    $sw.Stop()
    Check '7.3 low for a whole minute of polls: bot called once, RAM TIMEOUT, exit 3' ($r.Code -eq 3 -and (BotCalls $b).Count -eq 1 -and $r.Text.Contains('RAM TIMEOUT free 2000 MB') -and $sw.Elapsed.TotalSeconds -ge 55) "code=$($r.Code) calls=$((BotCalls $b).Count) s=$([int]$sw.Elapsed.TotalSeconds) $($r.Text)"

    # 7.4 a failing or hanging bot never decides the gate: RAM alone does
    $b = NewBot (Join-Path $bTmp 'b4a') 1
    $r = BRun $bTest @{ RYZHUK_VERIFY_FREERAM_SEQ = '2000,4000'; RYZHUK_VERIFY_RAMTRIM = $b }
    Check '7.4a bot exit 1, RAM rises: TRY ... exit 1, then RAM OK, exit 0' ($r.Code -eq 0 -and $r.Text.Contains($try3000 + '1') -and $r.Text.Contains('RAM OK free 4000 MB') -and (BotCalls $b).Count -eq 1) "code=$($r.Code) $($r.Text)"
    $b = NewBot (Join-Path $bTmp 'b4b') 2
    $r = BRun ($bTest + @('-RamTimeoutMinutes', '0')) @{ RYZHUK_VERIFY_FREERAM_SEQ = '2000'; RYZHUK_VERIFY_RAMTRIM = $b }
    Check '7.4b bot exit 2, RAM stays low: TRY ... exit 2, RAM TIMEOUT, exit 3' ($r.Code -eq 3 -and $r.Text.Contains($try3000 + '2') -and $r.Text.Contains('RAM TIMEOUT') -and (BotCalls $b).Count -eq 1) "code=$($r.Code) $($r.Text)"
    $b = NewBot (Join-Path $bTmp 'b4c') 0 120
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $r = BRun $bTest @{ RYZHUK_VERIFY_FREERAM_SEQ = '2000,4000'; RYZHUK_VERIFY_RAMTRIM = $b; RYZHUK_VERIFY_RAMTRIM_TIMEOUT_SECONDS = '3' }
    $sw.Stop()
    $pidFile = Join-Path (Split-Path $b -Parent) 'pid.txt'
    $botPid = if (Test-Path -LiteralPath $pidFile) { [int]([IO.File]::ReadAllText($pidFile).Trim()) } else { 0 }
    Check '7.4c hanging bot: RAM FREE SKIPPED: timeout, its process is gone, RAM OK, exit 0, well before the bot sleep ends' ($r.Code -eq 0 -and $r.Text.Contains('RAM FREE SKIPPED: timeout') -and $r.Text.Contains('RAM OK free 4000 MB') -and $botPid -gt 0 -and -not (Get-Process -Id $botPid -ErrorAction SilentlyContinue) -and $sw.Elapsed.TotalSeconds -lt 60) "code=$($r.Code) pid=$botPid s=$([int]$sw.Elapsed.TotalSeconds) $($r.Text)"

    # 7.5 hostile seam values: never run, a SKIPPED reason, the wait goes on to the unchanged RAM TIMEOUT
    $b5 = NewBot (Join-Path $bTmp 'b5') 0
    New-Item -ItemType Junction -Path (Join-Path $bTmp 'jn') -Target (Split-Path $b5 -Parent) | Out-Null
    $bOut = NewBot (Join-Path $bLocal 'bout') 0
    $bIn = NewBot (Join-Path $bRepo 'tools') 0
    $hostile = [ordered]@{
        'relative path'           = @('ram_trim.py', 'not a rooted drive-letter path', $bTmp)
        'dotdot segment'          = @((Join-Path $bTmp 'b5\..\b5\ram_trim.py'), '.. segment', $bTmp)
        'junction'                = @((Join-Path $bTmp 'jn\ram_trim.py'), 'reparse point', $bTmp)
        'repo path (under TEMP)'  = @($bIn, 'inside the repository', $bt)
        'outside TEMP'            = @($bOut, 'outside %TEMP%', $bTmp)
        'directory'               = @((Split-Path $b5 -Parent), 'a directory', $bTmp)
        'oversize path'           = @(('C:\' + ('a' * 5000) + '\ram_trim.py'), 'RAM FREE SKIPPED', $bTmp)
    }
    foreach ($k in $hostile.Keys) {
        $v = $hostile[$k]
        $r = BRun ($bTest + @('-RamTimeoutMinutes', '0')) @{ RYZHUK_VERIFY_FREERAM_SEQ = '2000'; RYZHUK_VERIFY_RAMTRIM = $v[0]; TEMP = $v[2]; TMP = $v[2] }
        Check "7.5 hostile seam '$k': not run (RAM FREE SKIPPED with reason), wait goes on to RAM TIMEOUT exit 3" ($r.Code -eq 3 -and $r.Text.Contains('RAM FREE SKIPPED') -and $r.Text.Contains($v[1]) -and -not $r.Text.Contains('RAM FREE TRY') -and (BotCalls $b5).Count -eq 0 -and (BotCalls $bOut).Count -eq 0 -and (BotCalls $bIn).Count -eq 0) "code=$($r.Code) $($r.Text)"
    }
    # seam without RYZHUK_SELFTEST=1: the resolver (taken from verify.ps1 by AST) ignores it and names only the trusted path or skips
    $fn = $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Resolve-RamTrimTool' }, $true) | Select-Object -First 1
    $res = $null
    if ($fn) {
        . ([scriptblock]::Create($fn.Extent.Text))
        $sv = $env:RYZHUK_SELFTEST, $env:RYZHUK_VERIFY_RAMTRIM
        $env:RYZHUK_SELFTEST = $null; $env:RYZHUK_VERIFY_RAMTRIM = $b5
        try { $res = Resolve-RamTrimTool $bRepo } finally { $env:RYZHUK_SELFTEST = $sv[0]; $env:RYZHUK_VERIFY_RAMTRIM = $sv[1] }
    }
    $trustedTool = Join-Path ([Environment]::GetFolderPath('UserProfile')) '.claude\tools\sessions\ram_trim.py'
    Check "7.5 hostile seam without RYZHUK_SELFTEST=1: ignored, only the trusted path or a skip" ($res -and $res.Path -ne $b5 -and (($res.Path -eq $trustedTool -and -not $res.Skip) -or (-not $res.Path -and $res.Skip))) "res=$($res | Out-String)"
    $r = BRun ($bTest + @('-RamTimeoutMinutes', '0')) @{ RYZHUK_VERIFY_FREERAM_SEQ = '2000' }
    Check '7.5 self-test run without the seam never falls back to the real tool (SKIPPED)' ($r.Code -eq 3 -and $r.Text.Contains('RAM FREE SKIPPED') -and -not $r.Text.Contains('RAM FREE TRY')) "code=$($r.Code) $($r.Text)"

    # 7.6 -SkipRamCheck, or RAM already enough at the first reading: never called
    $b = NewBot (Join-Path $bTmp 'b6') 0
    $r = BRun ($bTest + @('-SkipRamCheck')) @{ RYZHUK_VERIFY_FREERAM_SEQ = '2000'; RYZHUK_VERIFY_RAMTRIM = $b }
    Check '7.6a -SkipRamCheck with low RAM: bot never called, exit 0' ($r.Code -eq 0 -and (BotCalls $b).Count -eq 0 -and -not $r.Text.Contains('RAM FREE')) "code=$($r.Code) $($r.Text)"
    $b = NewBot (Join-Path $bTmp 'b6b') 0
    $r = BRun $bTest @{ RYZHUK_VERIFY_FREERAM_SEQ = '3000,1000'; RYZHUK_VERIFY_RAMTRIM = $b }
    Check '7.6b RAM >= min at the first reading: bot never called, exit 0' ($r.Code -eq 0 -and (BotCalls $b).Count -eq 0 -and -not $r.Text.Contains('RAM FREE')) "code=$($r.Code) $($r.Text)"

    # 7.7 unreadable RAM: exit 4 as before, bot never called
    $b = NewBot (Join-Path $bTmp 'b7') 0
    $r = BRun $bTest @{ RYZHUK_VERIFY_FREERAM_SEQ = 'error'; RYZHUK_VERIFY_RAMTRIM = $b }
    Check '7.7 unreadable RAM: RAM UNREADABLE exit 4, bot never called' ($r.Code -eq 4 -and $r.Text.Contains('RAM UNREADABLE') -and (BotCalls $b).Count -eq 0 -and -not $r.Text.Contains('RAM FREE')) "code=$($r.Code) $($r.Text)"
}
finally {
    $jn = Join-Path $bTmp 'jn'; if (Test-Path -LiteralPath $jn) { [IO.Directory]::Delete($jn) }   # the link only, never its target
    if (Test-Path -LiteralPath $bt) { Remove-Item -LiteralPath $bt -Recurse -Force -ErrorAction SilentlyContinue } }

if ($script:fails -gt 0) { Write-Output "verify-ram-selftest FAIL: $($script:fails) case(s)"; exit 1 }
Write-Output 'verify-ram-selftest PASS'
exit 0
