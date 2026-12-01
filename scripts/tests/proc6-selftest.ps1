<#
.SYNOPSIS
  Self-test of PROC6 (lint-brief Rule files check, load-repro.ps1, tests.md rule, token_report/trend_repair under python -I). Everything runs
  on THROWAWAY files under %TEMP%; the real ledger, STATO and data dir are never touched. Prints PASS/FAIL per case, "ALL PASS" / exit 0, or "FAILED n" / exit 1.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$lint = Join-Path $repo 'scripts/lint-brief.ps1'
$load = Join-Path $repo 'scripts/load-repro.ps1'
$script:fails = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& powershell -NoProfile -File @a 2>&1 | ForEach-Object { "$_" }); return @{ Code = $LASTEXITCODE; Text = ($o -join "`n") } }
    finally { $ErrorActionPreference = $p }
}
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-proc6-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    # ---- lint-brief: Rule files must exist in .claude/rules
    function Brief([string]$ruleLine) {
        $f = Join-Path $tmp ("b{0}.md" -f [Guid]::NewGuid().ToString('N').Substring(0, 6))
        $t = "Task: X`nWorktree: C:\w`n$ruleLine`nObiettivo: t`nFile: scripts/a.ps1:1-10`nCriteri:`n1. Given a when b then c (test t1)`nErroriNoti: nessuna`nTetti: letture 10, turni 20`nStop: green`nVerifica: scripts/verify.ps1 -Stage build`nTipo: normale`n"
        [IO.File]::WriteAllText($f, $t, (New-Object Text.UTF8Encoding($false)))
        return $f
    }
    $r = Run @($lint, (Brief 'Agent: x. Rule files to read: powershell-script, security'))
    Check 'lint: existing rule files -> BRIEF OK' ($r.Code -eq 0 -and $r.Text -match 'BRIEF OK') $r.Text
    $r = Run @($lint, (Brief 'Agent: x. Rule files to read: tests, security'))
    Check 'lint: tests.md now exists -> BRIEF OK' ($r.Code -eq 0) $r.Text
    $r = Run @($lint, (Brief 'Agent: x. Rule files to read: powershell-script, nonexistent-rule'))
    Check 'lint: dead rule file -> BRIEF FAIL naming it' ($r.Code -eq 1 -and $r.Text -match 'nonexistent-rule') $r.Text
    $r = Run @($lint, (Brief 'Rule files: ghost'))
    Check 'lint: "Rule files: X" form checked too' ($r.Code -eq 1 -and $r.Text -match 'ghost') $r.Text
    $r = Run @($lint, (Brief 'Agent: x. Rule files to read: csharp{{, security if it gates}}'))
    Check 'lint: placeholder part and prose give no Rule files problem' ($r.Text -notmatch "Rule files: '") $r.Text
    $r = Run @($lint, (Brief 'Agent: x. Rule files to read: ..\..\evil'))
    Check 'lint: path-like name is never probed on disk' ($r.Code -eq 0) $r.Text
    $tp = Join-Path $repo '.claude/rules/tests.md'
    Check 'rules: tests.md present with the explicit-gate rule' ((Test-Path $tp) -and ((Get-Content $tp -Raw) -match 'explicit gates')) ''

    # ---- load-repro: dummy runner (counts calls in a file, fails on call 2)
    $count = Join-Path $tmp 'count.txt'
    $runner = Join-Path $tmp 'runner.ps1'
    $body = @'
param([string]$Stage, [switch]$NoRestore, [string]$Filter)
$f = '__COUNT__'
$n = 1 + $(if (Test-Path $f) { [int](Get-Content $f) } else { 0 })
Set-Content $f $n
if ($Filter -ne 'FullyQualifiedName~Demo') { exit 9 }
if ($n -eq 2) { Write-Output 'boom: assertion failed'; exit 1 }
exit 0
'@
    [IO.File]::WriteAllText($runner, $body.Replace('__COUNT__', $count), (New-Object Text.UTF8Encoding($false)))
    $r = Run @($load, '-Filter', 'FullyQualifiedName~Demo', '-Cycles', '3', '-Burners', '2', '-Runner', $runner)
    Check 'load-repro: 3 cycles, one fail -> exit 1 and counts' ($r.Code -eq 1 -and $r.Text -match 'pass 2 fail 1 of 3 \(burners 2\)' -and $r.Text -match 'cycle 2/3 FAIL' -and $r.Text -match 'boom') $r.Text
    Start-Sleep -Milliseconds 800
    # Windows PowerShell 5.1: CIM (Process has no CommandLine); PowerShell 7 (Linux too): Process.CommandLine, any image name (the dotnet-tool shim's child is `dotnet`)
    if ($PSVersionTable.PSEdition -eq 'Desktop') { $left = @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -match 'AddMinutes\(60\)' }) }
    else { $left = @(Get-Process | Where-Object { $_.CommandLine -match 'AddMinutes\(60\)' }) }
    Check 'load-repro: its burners are gone afterwards' ($left.Count -eq 0) "left=$($left.Count)"
    Set-Content $count 0
    $r = Run @($load, '-Filter', 'FullyQualifiedName~Demo', '-Cycles', '5', '-Burners', '0', '-Runner', $runner, '-StopOnFail')
    Check 'load-repro: -StopOnFail stops at the first failure' ($r.Code -eq 1 -and $r.Text -match 'pass 1 fail 1 of 2') $r.Text
    $r = Run @($load, '-Filter', 'x; calc', '-Cycles', '1', '-Runner', $runner)
    Check 'load-repro: hostile filter refused (2)' ($r.Code -eq 2) $r.Text
    $r = Run @($load, '-Filter', 'A', '-Cycles', '0', '-Runner', $runner)
    Check 'load-repro: Cycles 0 refused (2)' ($r.Code -eq 2) $r.Text
    $r = Run @($load, '-Filter', 'A', '-Runner', (Join-Path $tmp 'missing.ps1'))
    Check 'load-repro: missing runner refused (2)' ($r.Code -eq 2) $r.Text
    $r = Run @($load, '-Filter', 'A', '-Burners', '999', '-Runner', $runner)
    Check 'load-repro: too many burners refused (2)' ($r.Code -eq 2) $r.Text
    Check 'load-repro: default runner is verify.ps1' ((Get-Content $load -Raw) -match "Join-Path \`$PSScriptRoot 'verify\.ps1'") ''

    # ---- token_report / trend_repair under python -I (no ModuleNotFoundError)
    $tdir = Join-Path $(if ($env:USERPROFILE) { $env:USERPROFILE } else { $HOME }) '.claude/tools/token-report'
    if (Test-Path (Join-Path $tdir 'token_report.py')) {
        $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        try {
            $o = @(& python -I (Join-Path $tdir 'trend_repair.py') 2>&1 | ForEach-Object { "$_" }) -join "`n"
            Check 'trend_repair imports under python -I' ($o -notmatch 'ModuleNotFoundError') $o
            $o = @(& python -I (Join-Path $tdir 'token_report.py') --task NO-SUCH-TASK-PROC6 --projects $tmp --trend (Join-Path $tmp 't.tsv') 2>&1 | ForEach-Object { "$_" }) -join "`n"
            Check 'token_report --task works under python -I (no ModuleNotFoundError)' ($o -notmatch 'ModuleNotFoundError|Traceback') $o
        }
        finally { $ErrorActionPreference = $p }
    }
    else { Write-Output 'SKIP token-report tools not installed here' }

    # ---- close-task: always measures tokens (static check of the wiring)
    $ct = Get-Content (Join-Path $repo 'scripts/close-task.ps1') -Raw
    Check 'close-task: token report runs without -SessionJsonl via --task' ($ct -match "'--task', \`$Id, '--log', \`$Id" -and $ct -match 'if \(-not \$DryRun\) \{\s+try \{\s+\$py') ''
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fails -gt 0) { Write-Output "FAILED $($script:fails)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
