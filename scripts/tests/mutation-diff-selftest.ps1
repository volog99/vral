<#
.SYNOPSIS
  Self-test of scripts/mutation-diff.ps1 (PROC1127F). Works on THROWAWAY git repos and report fixtures under %TEMP% only; Stryker is never
  started (-DryRun and -ReportJson paths, plus the usage errors). Prints PASS/FAIL per case, "ALL PASS" / exit 0, or "FAILED n" / exit 1.
#>
param([switch]$SkipSlow)   # -SkipSlow skips only the ~60 s real-timeout case (printed as SKIP, never as PASS)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$script = Join-Path $repo 'scripts/mutation-diff.ps1'
$script:fails = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& powershell -NoProfile -File $script @a 2>&1 | ForEach-Object { "$_" }); return @{ Code = $LASTEXITCODE; Text = ($o -join "`n"); Lines = $o } }
    finally { $ErrorActionPreference = $p }
}
function GitIn([string]$dir, [string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        $o = & git -C $dir -c commit.gpgsign=false -c core.hooksPath=/dev/null -c user.name=t -c user.email=t@example.invalid @a 2>&1
        if ($LASTEXITCODE -ne 0) { throw "git $($a -join ' ') failed: $o" }
        return ("$o").Trim()
    }
    finally { $ErrorActionPreference = $p }
}
function Put([string]$root, [string]$rel, [string]$text) {
    $f = Join-Path $root $rel
    New-Item -ItemType Directory -Force -Path (Split-Path $f -Parent) | Out-Null
    [IO.File]::WriteAllText($f, $text, (New-Object Text.UTF8Encoding($false)))
}
$core = 'src/Ryzhuk.Assistant.Core'
# Control security list committed into every fixture base (the script reads it from the base commit, never from the head)
$secText = "# control list`nsecurity-dirs: Security Broker`nsecurity-files: Marker.cs`nsecurity-prefixes: .github/`n"
$tmp =Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-mutdiff-test-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    function NewRepo([string]$name) {
        $d = Join-Path $tmp $name
        New-Item -ItemType Directory -Path $d | Out-Null
        GitIn $d @('init', '-q') | Out-Null
        return $d
    }

    # ---- criterion 1: docs-only change, and a change outside Core
    $r1 = NewRepo 'r1'
    Put $r1 "$core/Policy/A.cs" "class A { }`n"
    Put $r1 'docs/readme.md' "one`n"
    Put $r1 'src/Ryzhuk.Assistant.Api/X.cs' "class X { }`n"
    GitIn $r1 @('add', '-A') | Out-Null; GitIn $r1 @('commit', '-q', '-m', 'base') | Out-Null
    $base1 = GitIn $r1 @('rev-parse', 'HEAD')
    Put $r1 'docs/readme.md' "two`n"
    GitIn $r1 @('commit', '-q', '-am', 'docs') | Out-Null
    $r = Run @('-Base', $base1, '-Repo', $r1)
    Check 'c1: docs-only change prints nothing to mutate, exit 0' ($r.Code -eq 0 -and $r.Text -match 'no changed Core src files \(nothing to mutate\)' -and $r.Text -notmatch 'not mutated') $r.Text
    Put $r1 'src/Ryzhuk.Assistant.Api/X.cs' "class X { int y; }`n"
    GitIn $r1 @('commit', '-q', '-am', 'api') | Out-Null
    $r = Run @('-Base', $base1, '-Repo', $r1)
    Check 'c1: changed Api file is "not mutated (outside Core)", exit 0' ($r.Code -eq 0 -and $r.Text -match 'not mutated \(outside Core\): src/Ryzhuk\.Assistant\.Api/X\.cs' -and $r.Text -match 'nothing to mutate') $r.Text

    # ---- criterion 2: dry run with two changed, one deleted, one unsupported-name Core file
    $r2 = NewRepo 'r2'
    foreach ($n in 'A', 'B', 'C') { Put $r2 "$core/Policy/$n.cs" "class $n { }`n" }
    GitIn $r2 @('add', '-A') | Out-Null; GitIn $r2 @('commit', '-q', '-m', 'base') | Out-Null
    $base2 = GitIn $r2 @('rev-parse', 'HEAD')
    Put $r2 "$core/Policy/A.cs" "class A { int a; }`n"
    Put $r2 "$core/Policy/B.cs" "class B { int b; }`n"
    Put $r2 "$core/Text/Br{1..9}.cs" "class Br { }`n"
    GitIn $r2 @('rm', '-q', "$core/Policy/C.cs") | Out-Null
    GitIn $r2 @('add', '-A') | Out-Null; GitIn $r2 @('commit', '-q', '-m', 'change') | Out-Null
    $r = Run @('-Base', $base2, '-Repo', $r2, '-DryRun')
    $would = @($r.Lines | Where-Object { $_ -like 'would mutate: *' })
    Check 'c2: dry run lists exactly the two existing changed Core files' ($r.Code -eq 0 -and $would.Count -eq 2 -and $r.Text -match "would mutate: $core/Policy/A\.cs" -and $r.Text -match "would mutate: $core/Policy/B\.cs" -and $r.Text -notmatch 'would mutate: [^\n]*C\.cs' -and $r.Lines[0] -match ': 2 changed Core files$') $r.Text
    Check 'c2: unsafe file name (glob braces) is reported, never put in mutate' ($r.Text -match 'not mutated \(unsupported file name\)') $r.Text
    $cfgLine = @($r.Lines | Where-Object { $_ -like 'temp config: *' })
    $cfgPath = if ($cfgLine.Count -eq 1) { $cfgLine[0].Substring('temp config: '.Length).Trim() } else { '' }
    $cfgOk = $false; $cfgDetail = "config line: $($cfgLine -join '|')"
    if ($cfgPath -and (Test-Path -LiteralPath $cfgPath)) {
        $cfg = Get-Content -LiteralPath $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
        $m = @($cfg.'stryker-config'.mutate)
        $cfgOk = ($m.Count -eq 2 -and (@($m | Where-Object { $_ -like '*Policy/A.cs' }).Count -eq 1) -and (@($m | Where-Object { $_ -like '*Policy/B.cs' }).Count -eq 1) -and
            ((@($cfg.'stryker-config'.reporters) -join ',') -eq 'json') -and $cfg.'stryker-config'.concurrency -eq 2)
        $cfgDetail = "mutate=$($m -join ';') reporters=$(@($cfg.'stryker-config'.reporters) -join ',') concurrency=$($cfg.'stryker-config'.concurrency)"
    }
    $sep = [IO.Path]::DirectorySeparatorChar
    $inRepo = $cfgPath.StartsWith(([IO.Path]::GetFullPath($r2).TrimEnd($sep) + $sep), [StringComparison]::OrdinalIgnoreCase)
    Check 'c2: temp config covers only the two files, json reporter, concurrency 2' $cfgOk $cfgDetail
    Check 'c2: temp config path is outside the repo' ($cfgPath -ne '' -and -not $inRepo) $cfgPath
    if ($cfgPath -and (Split-Path (Split-Path $cfgPath -Parent) -Leaf) -like 'ryzhuk-mutdiff-*') { Remove-Item -LiteralPath (Split-Path $cfgPath -Parent) -Recurse -Force -ErrorAction SilentlyContinue }
    $r = Run @('-Base', $base2, '-Repo', $r2, '-DryRun', '-Concurrency', '3')
    Check 'c2: -Concurrency reaches the config' ($r.Text -match '"concurrency":\s*3') $r.Text
    $c3 = @($r.Lines | Where-Object { $_ -like 'temp config: *' }); if ($c3.Count -eq 1) { $d3 = Split-Path ($c3[0].Substring('temp config: '.Length).Trim()) -Parent; if ((Split-Path $d3 -Leaf) -like 'ryzhuk-mutdiff-*') { Remove-Item -LiteralPath $d3 -Recurse -Force -ErrorAction SilentlyContinue } }

    # ---- criterion 3: -ReportJson summary filtered to the changed files
    $r3 = NewRepo 'r3'
    Put $r3 "$core/Security/Tok.cs" "class Tok { }`n"
    Put $r3 "$core/Text/P.cs" "class P { }`n"
    Put $r3 "$core/Text/U.cs" "class U { }`n"
    Put $r3 'docs/process/SECURITY-PATHS.txt' $secText
    GitIn $r3 @('add', '-A') | Out-Null; GitIn $r3 @('commit', '-q', '-m', 'base') | Out-Null
    $base3 = GitIn $r3 @('rev-parse', 'HEAD')
    Put $r3 "$core/Security/Tok.cs" "class Tok { int t; }`n"
    Put $r3 "$core/Text/P.cs" "class P { int p; }`n"
    GitIn $r3 @('commit', '-q', '-am', 'change') | Out-Null
    function M([string]$status, [int]$line, [string]$name) { @{ id = "$line"; mutatorName = $name; status = $status; location = @{ start = @{ line = $line; column = 1 }; end = @{ line = $line; column = 9 } } } }
    $rep = @{ schemaVersion = '1'; files = [ordered]@{
            "$core/Security/Tok.cs" = @{ language = 'cs'; mutants = @((M 'Killed' 3 'Boolean'), (M 'Survived' 10 'Equality'), (M 'NoCoverage' 12 'Block'), (M 'Timeout' 20 'Loop'), (M 'CompileError' 30 'Bad')) }
            (($r3 -replace '\\', '/') + "/$core/Text/P.cs") = @{ language = 'cs'; mutants = @((M 'Survived' 5 'Arithmetic'), (M 'Killed' 6 'Arithmetic')) }
            "$core/Text/U.cs" = @{ language = 'cs'; mutants = @((M 'Survived' 1 'Logical')) }
        } }
    $repPath = Join-Path $tmp 'report.json'
    [IO.File]::WriteAllText($repPath, ($rep | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding($true)))   # with BOM on purpose
    $r = Run @('-Base', $base3, '-Repo', $r3, '-ReportJson', $repPath)
    $want = @("MUTATION DIFF ${base3}: 2 changed Core files",
        "SURVIVED $core/Security/Tok.cs:10 Equality [security]",
        "SURVIVED $core/Security/Tok.cs:12 Block [security]",
        "SURVIVED $core/Text/P.cs:5 Arithmetic",
        'MUTATION DIFF SUMMARY killed 3 survived 3 (report-only, not a gate)')
    Check 'c3: only changed-file survivors, [security] mark, sorted, summary counts (BOM report, absolute + relative keys)' ($r.Code -eq 0 -and (($r.Lines -join "`n") -eq ($want -join "`n"))) $r.Text
    Check 'c3: unchanged file survivor and CompileError are absent' ($r.Text -notmatch 'U\.cs' -and $r.Text -notmatch 'Bad') $r.Text

    # ---- criterion 4: failures and usage errors
    $bad = Join-Path $tmp 'bad.json'
    [IO.File]::WriteAllText($bad, '{not json', (New-Object Text.UTF8Encoding($false)))
    $r = Run @('-Base', $base3, '-Repo', $r3, '-ReportJson', $bad)
    Check 'c4: invalid JSON -> unavailable, exit 1' ($r.Code -eq 1 -and $r.Text -match 'MUTATION DIFF unavailable: ') $r.Text
    $r = Run @('-Base', $base3, '-Repo', $r3, '-ReportJson', (Join-Path $tmp 'missing.json'))
    Check 'c4: missing report file -> unavailable, exit 1' ($r.Code -eq 1 -and $r.Text -match 'MUTATION DIFF unavailable: ') $r.Text
    $r = Run @('-Base', 'no-such-ref-xyz', '-Repo', $r3, '-DryRun')
    Check 'c4: unknown base ref -> exit 2 with usage' ($r.Code -eq 2 -and $r.Text -match 'usage') $r.Text
    $r = Run @('-Base', $base3, '-Repo', $r3, '-TimeoutMinutes', '0')
    Check 'c4: -TimeoutMinutes 0 -> exit 2' ($r.Code -eq 2 -and $r.Text -match 'usage') $r.Text
    $r = Run @('-Base', $base3, '-Repo', $r3, '-TimeoutMinutes', '121')
    Check 'c4: -TimeoutMinutes 121 -> exit 2' ($r.Code -eq 2) $r.Text
    $r = Run @('-Base', $base3, '-Repo', $r3, '-Concurrency', '5')
    Check 'c4: -Concurrency 5 -> exit 2' ($r.Code -eq 2) $r.Text
    $r = Run @('-Repo', $r3)
    Check 'c4: no -Base and no -ReportJson -> exit 2' ($r.Code -eq 2 -and $r.Text -match 'usage') $r.Text
    $r = Run @('-Base', '--output=evil', '-Repo', $r3, '-DryRun')
    Check 'c4: option-like -Base is refused (exit 2), never passed to git' ($r.Code -eq 2) $r.Text
    $r = Run @('-Base', $base3, '-Repo', (Join-Path $tmp 'not-a-repo'), '-DryRun')
    Check 'c4: -Repo that is not a repository -> exit 2' ($r.Code -eq 2) $r.Text

    # ---- fake dotnet dirs (put first on PATH by WithPath, this test only): "fail" records a call and exits 3; "sleep" starts a child and waits
    $isWin = [IO.Path]::DirectorySeparatorChar -eq '\'
    $failDir = Join-Path $tmp 'fakefail'; $sleepDir = Join-Path $tmp 'fakesleep'
    $env:FAKE_REAL = (Get-Command dotnet).Source; $env:FAKE_MARK = Join-Path $tmp 'dotnet-called.txt'; $env:FAKE_PID = Join-Path $tmp 'fake.pid'
    if ($isWin) {
        Put $failDir 'dotnet.cmd' "@echo called>>`"%FAKE_MARK%`"`r`n@exit /b 3`r`n"
        Put $sleepDir 'dotnet.cmd' "@powershell -NoProfile -Command `"`$PID | Out-File -Encoding ascii '%FAKE_PID%'; Start-Sleep 600`"`r`n"
    }
    else {
        # the Linux pwsh tool shim itself runs `dotnet` from PATH: only the `tool` subcommand is faked, everything else goes to the real dotnet
        Put $failDir 'dotnet' "#!/bin/sh`nif [ `"`$1`" = tool ]; then echo called >> `"`$FAKE_MARK`"; exit 3; fi`nexec `"`$FAKE_REAL`" `"`$@`"`n"
        Put $sleepDir 'dotnet' "#!/bin/sh`nif [ `"`$1`" = tool ]; then sleep 600 & echo `$! > `"`$FAKE_PID`"; wait; exit 0; fi`nexec `"`$FAKE_REAL`" `"`$@`"`n"
        & chmod +x (Join-Path $failDir 'dotnet') (Join-Path $sleepDir 'dotnet')
    }
    function WithPath([string]$dir, [scriptblock]$sb) { $old = $env:PATH; $env:PATH = $dir + [IO.Path]::PathSeparator + $old; try { & $sb } finally { $env:PATH = $old } }
    function Alive([int]$id) {
        if (-not (Get-Process -Id $id -ErrorAction SilentlyContinue)) { return $false }
        $st = "/proc/$id/stat"
        if (Test-Path -LiteralPath $st) { return -not ((Get-Content -LiteralPath $st -Raw) -match '^\d+ \(.*\) Z ') }   # a zombie is dead
        return $true
    }
    function ChangeRepo([string]$name, $sec) {   # base commit (+ optional security list), then one Core change
        $d = NewRepo $name
        Put $d "$core/Text/Q.cs" "class Q { }`n"
        if ($null -ne $sec) { Put $d 'docs/process/SECURITY-PATHS.txt' $sec }
        GitIn $d @('add', '-A') | Out-Null; GitIn $d @('commit', '-q', '-m', 'base') | Out-Null
        $b = GitIn $d @('rev-parse', 'HEAD')
        Put $d "$core/Text/Q.cs" "class Q { int q; }`n"
        GitIn $d @('commit', '-q', '-am', 'change') | Out-Null
        return @{ Dir = $d; Base = $b }
    }

    # ---- unknown parameter: exit 2 before any action; the fake dotnet proves it never ran
    Remove-Item -LiteralPath $env:FAKE_MARK -ErrorAction SilentlyContinue
    $r = WithPath $failDir { Run @('-Base', $base3, '-Repo', $r3, '-RunnerExe', 'x') }
    Check 'c4: unknown parameter -> exit 2 usage, no header, dotnet never called' ($r.Code -eq 2 -and $r.Text -match 'usage' -and $r.Text -notmatch 'MUTATION DIFF' -and -not (Test-Path -LiteralPath $env:FAKE_MARK)) $r.Text

    # ---- broken stryker-config.json: the reason is printed (not swallowed), dotnet never called
    $q = ChangeRepo 'rcfg' $secText
    Put $q.Dir 'stryker-config.json' '{"stryker-config": {'
    $r = WithPath $failDir { Run @('-Base', $q.Base, '-Repo', $q.Dir) }
    Check 'c5: broken stryker-config.json prints "unavailable: <reason>", exit 1, dotnet never called' ($r.Code -eq 1 -and $r.Text -match 'MUTATION DIFF unavailable: stryker-config\.json is not valid JSON' -and -not (Test-Path -LiteralPath $env:FAKE_MARK)) $r.Text

    # ---- security list: fail closed (empty key, missing file), read from the BASE (the head cannot weaken it)
    $q = ChangeRepo 'rsec-empty' "security-dirs:`nsecurity-files: Marker.cs`n"
    $r = Run @('-Base', $q.Base, '-Repo', $q.Dir, '-ReportJson', $repPath)
    Check 'c6: empty security-dirs key -> unavailable, exit 1' ($r.Code -eq 1 -and $r.Text -match 'MUTATION DIFF unavailable: .*security') $r.Text
    $q = ChangeRepo 'rsec-none' $null
    $r = Run @('-Base', $q.Base, '-Repo', $q.Dir, '-ReportJson', $repPath)
    Check 'c6: no SECURITY-PATHS.txt in the base -> unavailable, exit 1' ($r.Code -eq 1 -and $r.Text -match 'MUTATION DIFF unavailable: .*SECURITY-PATHS') $r.Text
    $r4 = NewRepo 'r4'
    $f4 = @('PrivilegedBroker/BrokerRequestSigner.cs', 'Text/Marker.cs', 'Text/P.cs')
    foreach ($f in $f4) { Put $r4 "$core/$f" "class C { }`n" }
    Put $r4 'docs/process/SECURITY-PATHS.txt' $secText
    GitIn $r4 @('add', '-A') | Out-Null; GitIn $r4 @('commit', '-q', '-m', 'base') | Out-Null
    $base4 = GitIn $r4 @('rev-parse', 'HEAD')
    foreach ($f in $f4) { Put $r4 "$core/$f" "class C { int c; }`n" }
    Put $r4 'docs/process/SECURITY-PATHS.txt' "security-dirs: Nothing`nsecurity-files: Nothing.cs`n"   # the head weakens its own list
    GitIn $r4 @('commit', '-q', '-am', 'change and weaken') | Out-Null
    $win = 'C:\work\r4\src\Ryzhuk.Assistant.Core\'
    $rep4 = @{ files = [ordered]@{
            ($win + 'PrivilegedBroker\BrokerRequestSigner.cs') = @{ mutants = @((M 'Survived' 7 'Equality')) }
            ($win + 'Text\Marker.cs') = @{ mutants = @((M 'NoCoverage' 2 'Block')) }
            ($win + 'Text\P.cs') = @{ mutants = @((M 'Survived' 3 'Logical'), (M 'Killed' 4 'Logical')) }
        } }
    $rep4Path = Join-Path $tmp 'report4.json'
    [IO.File]::WriteAllText($rep4Path, ($rep4 | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding($false)))
    $r = Run @('-Base', $base4, '-Repo', $r4, '-ReportJson', $rep4Path)
    Check 'c6: Windows backslash report keys (C:\...) still match the changed files' ($r.Code -eq 0 -and $r.Text -match 'killed 1 survived 3 ' -and @($r.Lines | Where-Object { $_ -like 'SURVIVED *' }).Count -eq 3) $r.Text
    Check 'c6: file-name-prefix rule marks PrivilegedBroker/BrokerRequestSigner.cs [security]' ($r.Text -match 'BrokerRequestSigner\.cs:7 Equality \[security\]') $r.Text
    Check 'c6: security-files rule marks Marker.cs [security]' ($r.Text -match 'Text/Marker\.cs:2 Block \[security\]') $r.Text
    Check 'c6: unlisted file is not marked, and the head cannot weaken the base list' ($r.Text -match 'Text/P\.cs:3 Logical\r?(\n|$)') $r.Text

    # ---- timeout: a fake dotnet that outlives the cap is killed with its child (REAL 1-minute wait; -SkipSlow skips it visibly)
    if ($SkipSlow) { Write-Output 'SKIP c7: timeout kills the process tree (slow, ~60 s; run without -SkipSlow)' }
    else {
        Remove-Item -LiteralPath $env:FAKE_PID -ErrorAction SilentlyContinue
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $r = WithPath $sleepDir { Run @('-Base', $base4, '-Repo', $r4, '-TimeoutMinutes', '1') }
        $pidText = if (Test-Path -LiteralPath $env:FAKE_PID) { (Get-Content -LiteralPath $env:FAKE_PID -Raw).Trim() } else { '' }
        $fakePid = 0; [void][int]::TryParse($pidText, [ref]$fakePid)
        $deadline = (Get-Date).AddSeconds(10)
        while ($fakePid -gt 0 -and (Alive $fakePid) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 200 }
        Check 'c7: timeout line, exit 0, and the fake process is gone (slow ~60 s)' ($r.Code -eq 0 -and $r.Text -match 'MUTATION DIFF timeout after 1 min \(partial report ignored\)' -and $fakePid -gt 0 -and -not (Alive $fakePid)) "code=$($r.Code) pid=$fakePid alive=$(if ($fakePid -gt 0) { Alive $fakePid }) secs=$([int]$sw.Elapsed.TotalSeconds) :: $($r.Text)"
        if ($fakePid -gt 0 -and (Alive $fakePid)) { Stop-Process -Id $fakePid -Force -ErrorAction SilentlyContinue }
    }
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
if ($script:fails -gt 0) { Write-Output "FAILED $script:fails"; exit 1 }
Write-Output 'ALL PASS'
exit 0
