<#
.SYNOPSIS
  Self-test of scripts/win-slow-window.ps1 (WINWINDOW1). Uses a fake -VerifyScript (writes a marker file, prints lines,
  exits with the code in WINWIN_FAKE_EXIT) and a fake free-RAM value (-FreeMbOverride); no real dotnet, no real data dir.
  Works only in a throwaway directory under %TEMP%. Prints PASS/FAIL per case and "ALL PASS" (exit 0) or "SELFTEST FAIL" (exit 1).
#>
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$target = Join-Path $scripts 'win-slow-window.ps1'
$exe = @('powershell.exe', 'pwsh.exe', 'pwsh' | ForEach-Object { Join-Path $PSHOME $_ } | Where-Object { Test-Path -LiteralPath $_ })[0]
$root = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-winwindow-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:Fails = 0
$script:CaseNo = 0

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { Write-Output "PASS $name" } else { $script:Fails++; Write-Output "FAIL $name -- $detail" }
}

# Fake verify: one "CALL" line plus one line per argument into the marker file, then two output lines.
$fakeVerify = Join-Path $root 'fake-verify.ps1'
$fakeBody = @(
    'param([string]$Stage, [switch]$NoRestore, [string]$Filter)',
    '$m = $env:WINWIN_FAKE_MARKER',
    '[IO.File]::AppendAllText($m, ("CALL`nStage=" + $Stage + "`nNoRestore=" + $NoRestore + "`nFilter=" + $Filter + "`n"), (New-Object System.Text.UTF8Encoding($false)))',
    'Write-Output "building..."',
    'if ($env:WINWIN_FAKE_EXIT -eq "0") { Write-Output ("Passed!  - Failed:     0, Passed:     " + $env:WINWIN_FAKE_PASSED + ", Skipped:     0, Total:     " + $env:WINWIN_FAKE_PASSED) }',
    'Write-Output ("TEST RESULT fake exit " + $env:WINWIN_FAKE_EXIT)',
    'exit ([int]$env:WINWIN_FAKE_EXIT)'
) -join "`n"

function New-Case {
    $script:CaseNo++
    $dir = Join-Path $root ("case{0}" -f $script:CaseNo)
    [void](New-Item -ItemType Directory -Path $dir -Force)
    $env:WINWIN_FAKE_MARKER = Join-Path $dir 'marker.txt'
    return $dir
}

function Invoke-Window([string]$dir, [string[]]$argList, [int]$fakeExit = 0, [int]$fakePassed = 3) {
    $env:WINWIN_FAKE_EXIT = [string]$fakeExit
    $env:WINWIN_FAKE_PASSED = [string]$fakePassed
    $all = @('-NoProfile', '-File', $target) + $argList + @('-VerifyScript', $fakeVerify, '-LogFile', (Join-Path $dir 'window.log'))
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $out = & $exe @all 2>&1 | ForEach-Object { [string]$_ }
    $code = $LASTEXITCODE
    $ErrorActionPreference = $prev
    return [pscustomobject]@{ Code = $code; Out = ($out -join "`n") }
}

function Read-Text([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return '' }
    return [IO.File]::ReadAllText($path, $utf8)
}

function Read-LastJson([string]$dir) {
    $lines = @((Read-Text (Join-Path $dir 'window.log')) -split "`n" | Where-Object { $_.Trim() })
    if ($lines.Count -eq 0) { return $null }
    return ($lines[$lines.Count - 1] | ConvertFrom-Json)
}

try {
    [void](New-Item -ItemType Directory -Path $root -Force)
    [IO.File]::WriteAllText($fakeVerify, $fakeBody, $utf8)

    # params: the six parameters exist and MinFreeMb defaults to 5000.
    $ok = $false; $detail = 'script missing'
    if (Test-Path -LiteralPath $target) {
        $ast = [System.Management.Automation.Language.Parser]::ParseFile($target, [ref]$null, [ref]$null)
        $names = @($ast.ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath })
        $missing = @('Classes', 'MinFreeMb', 'FreeMbOverride', 'VerifyScript', 'LogFile' | Where-Object { $names -notcontains $_ })
        $minDefault = @($ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'MinFreeMb' } | ForEach-Object { [string]$_.DefaultValue })
        $ok = ($missing.Count -eq 0) -and ($minDefault -contains '5000')
        $detail = "missing=$($missing -join ',') minDefault=$($minDefault -join ',')"
    }
    Check 'params' $ok $detail

    # low_ram_skips: free RAM below the minimum -> SKIPPED low_ram, exit 3, fake verify never started.
    $d = New-Case
    $r = Invoke-Window $d @('-Classes', 'Foo.BarTests', '-MinFreeMb', '5000', '-FreeMbOverride', '1200')
    $log = Read-Text (Join-Path $d 'window.log')
    Check 'low_ram_skips' (($r.Code -eq 3) -and ($log -match 'SKIPPED low_ram') -and -not (Test-Path -LiteralPath $env:WINWIN_FAKE_MARKER)) "exit=$($r.Code) log=$log"

    # single_filter: two classes -> one call with one OR filter and -Stage test -NoRestore.
    $d = New-Case
    $r = Invoke-Window $d @('-Classes', 'AlphaTests,Beta.GammaTests', '-FreeMbOverride', '9000')
    $m = Read-Text $env:WINWIN_FAKE_MARKER
    $calls = ([regex]::Matches($m, '(?m)^CALL$')).Count
    $okFilter = $m -match '(?m)^Filter=FullyQualifiedName~AlphaTests\|FullyQualifiedName~Beta\.GammaTests$'
    Check 'single_filter' (($calls -eq 1) -and $okFilter -and ($m -match '(?m)^Stage=test$') -and ($m -match '(?m)^NoRestore=True$')) "calls=$calls marker=$m out=$($r.Out)"

    # pass_logged: verify exit 0 -> PASS JSON line with UTC date, classes, last output line; script exit 0.
    $d = New-Case
    $r = Invoke-Window $d @('-Classes', 'AlphaTests', '-FreeMbOverride', '9000') 0
    $j = Read-LastJson $d
    $okJ = ($null -ne $j) -and ($j.result -eq 'PASS') -and ($j.last_line -eq 'TEST RESULT fake exit 0') -and (@($j.classes) -join ',') -eq 'AlphaTests' -and ((Read-Text (Join-Path $d 'window.log')) -match '"utc":"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ"')
    Check 'pass_logged' (($r.Code -eq 0) -and $okJ) "exit=$($r.Code) log=$(Read-Text (Join-Path $d 'window.log')) out=$($r.Out)"

    # fail_logged: verify exit 1 -> FAIL JSON line; script exit 1.
    $d = New-Case
    $r = Invoke-Window $d @('-Classes', 'AlphaTests,BetaTests', '-FreeMbOverride', '9000') 1
    $j = Read-LastJson $d
    $okJ = ($null -ne $j) -and ($j.result -eq 'FAIL') -and ($j.last_line -eq 'TEST RESULT fake exit 1') -and (@($j.classes) -join ',') -eq 'AlphaTests,BetaTests'
    Check 'fail_logged' (($r.Code -eq 1) -and $okJ) "exit=$($r.Code) log=$(Read-Text (Join-Path $d 'window.log'))"

    # no_tests: verify exit 0 but zero tests ran (filter matched nothing) -> FAIL, never a false PASS; script exit 1.
    $d = New-Case
    $r = Invoke-Window $d @('-Classes', 'TypoTests', '-FreeMbOverride', '9000') 0 0
    $j = Read-LastJson $d
    Check 'no_tests' (($r.Code -eq 1) -and ($null -ne $j) -and ($j.result -eq 'FAIL no_tests')) "exit=$($r.Code) log=$(Read-Text (Join-Path $d 'window.log'))"

    # duplicate_classes: a repeated name is run and logged once.
    $d = New-Case
    $r = Invoke-Window $d @('-Classes', 'AlphaTests,AlphaTests', '-FreeMbOverride', '9000')
    $m = Read-Text $env:WINWIN_FAKE_MARKER
    Check 'duplicate_classes' (($r.Code -eq 0) -and ($m -match '(?m)^Filter=FullyQualifiedName~AlphaTests$')) "exit=$($r.Code) marker=$m"

    # no_kill: the script source never stops processes.
    $src = Read-Text $target
    Check 'no_kill' (($src.Length -gt 0) -and ($src -notmatch '(?i)Stop-Process|taskkill|\.Kill\(')) 'source missing or contains a kill'

    # empty_classes: empty or blank list -> exit 2, nothing run, nothing logged as a run.
    $d = New-Case
    $r = Invoke-Window $d @('-Classes', ' , ', '-FreeMbOverride', '9000')
    Check 'empty_classes' (($r.Code -eq 2) -and -not (Test-Path -LiteralPath $env:WINWIN_FAKE_MARKER)) "exit=$($r.Code) out=$($r.Out)"

    # bad_chars: filter injection, quotes, separators, non-ASCII -> exit 2, nothing run (fail closed).
    $bad = @('Alpha|FullyQualifiedName~Beta', 'Alpha&Category!=Slow', 'Alpha"; x', 'Alpha Beta', 'Àlpha', ('A' * 300), '.', '_._')
    $allOk = $true; $why = ''
    foreach ($b in $bad) {
        $d = New-Case
        $r = Invoke-Window $d @('-Classes', $b, '-FreeMbOverride', '9000')
        if (($r.Code -ne 2) -or (Test-Path -LiteralPath $env:WINWIN_FAKE_MARKER)) { $allOk = $false; $why += "[$($b.Substring(0, [Math]::Min(20, $b.Length))) exit=$($r.Code)]" }
    }
    Check 'bad_chars' $allOk $why

    # log_unwritable: a log write that fails never turns a verify PASS into exit 1.
    $d = New-Case
    $env:WINWIN_FAKE_EXIT = '0'
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $null = & $exe -NoProfile -File $target -Classes 'AlphaTests' -FreeMbOverride 9000 -VerifyScript $fakeVerify -LogFile $d 2>&1
    $code = $LASTEXITCODE; $ErrorActionPreference = $prev
    Check 'log_unwritable' ($code -eq 0) "exit=$code"

    # missing_verify: a -VerifyScript that does not exist -> exit 2.
    $d = New-Case
    $env:WINWIN_FAKE_EXIT = '0'
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $null = & $exe -NoProfile -File $target -Classes 'AlphaTests' -FreeMbOverride 9000 -VerifyScript (Join-Path $d 'nope.ps1') -LogFile (Join-Path $d 'window.log') 2>&1
    $code = $LASTEXITCODE; $ErrorActionPreference = $prev
    Check 'missing_verify' ($code -eq 2) "exit=$code"
}
catch {
    $script:Fails++
    Write-Output "FAIL exception -- $($_.Exception.Message)"
}
finally {
    Remove-Item Env:WINWIN_FAKE_MARKER, Env:WINWIN_FAKE_EXIT, Env:WINWIN_FAKE_PASSED -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue }
}

if ($script:Fails -eq 0) { Write-Output 'ALL PASS'; exit 0 }
Write-Output "SELFTEST FAIL ($($script:Fails))"
exit 1
