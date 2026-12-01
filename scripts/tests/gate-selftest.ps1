<#
.SYNOPSIS
  Self-test of the OPS2c gate tooling (verify.ps1 repeat-gate refusal, select-tests.ps1, summarize-failure.ps1,
  task-retro.ps1, coverage-gate.ps1) on THROWAWAY repos and files under %TEMP%. Never touches the real repo,
  the real ledger, the product data dir or any model server. Prints PASS/FAIL per case.
#>
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-gate-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0

function G([string]$dir, [string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& git -C $dir -c user.name=t -c user.email=t@t -c commit.gpgsign=false @a 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $p
    if ($code -ne 0) { throw "git $($a -join ' ') failed: $($o -join ' / ')" }
    return $o
}
function RunScript([string]$path, [string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& powershell -NoProfile -File $path @a 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $p
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n"); Lines = $o }
}
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}

try {
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null

    # ---- E4: a second full gate on an already gated, clean tree is refused (exit 2) with the per-branch count
    $repo = Join-Path $tmp 'repo'
    New-Item -ItemType Directory -Force -Path (Join-Path $repo 'scripts') | Out-Null
    G $repo @('init', '-q', '-b', 'task/demo') | Out-Null
    Copy-Item (Join-Path $scripts 'verify.ps1') (Join-Path $repo 'scripts/verify.ps1')
    if (Test-Path (Join-Path $scripts 'gate-ledger.ps1')) { Copy-Item (Join-Path $scripts 'gate-ledger.ps1') (Join-Path $repo 'scripts/gate-ledger.ps1') }
    Set-Content (Join-Path $repo 'a.txt') 'a'
    G $repo @('add', '-A') | Out-Null
    G $repo @('commit', '-q', '-m', 'init') | Out-Null
    $tree = @(G $repo @('rev-parse', 'HEAD^{tree}'))[0]
    $commonDir = @(G $repo @('rev-parse', '--path-format=absolute', '--git-common-dir'))[0]
    Set-Content -Path (Join-Path $commonDir 'ryzhuk-gated-trees') -Value $tree -Encoding ascii
    Set-Content -Path (Join-Path $commonDir 'ryzhuk-gate-counts') -Value "task/demo`t3" -Encoding ascii
    $verify = Join-Path $repo 'scripts/verify.ps1'
    $r = RunScript $verify @()
    Check 'E4 second full gate on same clean tree: exit 2' ($r.Code -eq 2) "exit $($r.Code): $($r.Text)"
    Check 'E4 refusal names tree, branch, count and the escape hatch' ($r.Text -match "GATE REFUSED: tree $tree" -and $r.Text -match 'task/demo' -and $r.Text -match '3 full gates' -and $r.Text -match '-Force') $r.Text
    $r = RunScript $verify @('-SkipIfGated')
    Check 'E4 -SkipIfGated on the same tree still skips with exit 0' ($r.Code -eq 0 -and $r.Text -match 'GATE SKIP') $r.Text
    $counts = Get-Content (Join-Path $commonDir 'ryzhuk-gate-counts')
    Check 'E4 a refused gate does not change the count' (@($counts) -contains "task/demo`t3") ($counts -join ',')

    # E4 ledger functions: increments per branch, ignores corrupt lines, survives a missing file
    . (Join-Path $scripts 'gate-ledger.ps1')
    $cf = Join-Path $tmp 'counts'
    Check 'E4 count of a missing file is 0' ((Get-GateCount $cf 'x') -eq 0)
    $a1 = Add-GateCount $cf 'task/a'
    $a2 = Add-GateCount $cf 'task/a'
    $b1 = Add-GateCount $cf 'task/b'
    Check 'E4 Add-GateCount counts per branch' ($a1 -eq 1 -and $a2 -eq 2 -and $b1 -eq 1 -and (Get-GateCount $cf 'task/a') -eq 2)
    Add-Content $cf "garbage line`nbad`tnotanumber`n`t5"
    Check 'E4 corrupt count lines are ignored, valid ones kept' ((Get-GateCount $cf 'task/a') -eq 2 -and (Get-GateCount $cf 'bad') -eq 0)

    # ---- E3: changed files -> test filter
    $sel = Join-Path $scripts 'select-tests.ps1'
    $mini = Join-Path $tmp 'mini'
    $td = Join-Path $mini 'tests/Ryzhuk.Assistant.Tests'
    New-Item -ItemType Directory -Force -Path (Join-Path $mini 'src/P'), $td | Out-Null
    Set-Content (Join-Path $mini 'src/P/Foo.cs') "namespace P;`r`npublic sealed class Foo { }"
    Set-Content (Join-Path $mini 'src/P/Bar.cs') "namespace P;`r`npublic class Bar { Foo f = new(); }"
    Set-Content (Join-Path $mini 'src/P/Hidden.cs') "namespace P;`r`npublic class Hidden { }"
    Set-Content (Join-Path $mini 'src/P/Bar2.cs') "namespace P;`r`npublic class Bar2 { Hidden h = new(); Bar b = new(); }"
    Set-Content (Join-Path $mini 'src/P/Lonely.cs') "namespace P;`r`ninternal static class Lonely { }"
    Set-Content (Join-Path $td 'FooTests.cs') "public class FooTests { void A() { _ = new Foo(); } }"
    Set-Content (Join-Path $td 'BarTests.cs') "public class BarTests { void A() { _ = new Bar(); } }"
    Set-Content (Join-Path $td 'Bar2Tests.cs') "public class Bar2Tests { void A() { _ = new Bar2(); } }"
    Set-Content (Join-Path $td 'OtherTests.cs') "public class OtherTests { }"
    # BOM + CRLF + non-ASCII type name
    [IO.File]::WriteAllText((Join-Path $td 'UnicodeTests.cs'), "public class Caff$([char]0xE8)Tests { Foo x; }`r`n", (New-Object Text.UTF8Encoding($true)))
    function Sel([string[]]$changed, [int]$max = 60) {
        $o = @(& $sel -Root $mini -MaxClasses $max -Changed $changed | ForEach-Object { "$_" })
        [pscustomobject]@{ Code = 0; Text = ($o -join "`n"); Lines = $o }
    }
    $r = Sel @('src/P/Bar.cs')
    Check 'E3 changed Bar.cs selects only BarTests' ($r.Text -eq 'FILTER FullyQualifiedName~.BarTests') $r.Text
    $r = Sel @('src/P/Foo.cs')
    Check 'E3 changed Foo.cs selects direct tests incl. BOM/non-ASCII files, not OtherTests nor Bar users' ($r.Text -match 'FooTests' -and $r.Text -notmatch 'BarTests' -and $r.Text -match 'Caff.Tests' -and $r.Text -notmatch 'OtherTests') $r.Text
    $r = Sel @('src/P/Hidden.cs')
    Check 'E3 type with no direct test: one hop through the src users (Hidden -> Bar2 -> Bar2Tests)' ($r.Text -eq 'FILTER FullyQualifiedName~.Bar2Tests') $r.Text
    $r = Sel @('tests/Ryzhuk.Assistant.Tests/OtherTests.cs')
    Check 'E3 changed test file selects its own classes' ($r.Text -eq 'FILTER FullyQualifiedName~.OtherTests') $r.Text
    $r = Sel @('docs/x.md', 'scripts/verify.ps1', 'README.md', '.claude/agents/a.md')
    Check 'E3 docs/scripts/.claude only: NONE' ($r.Text -like 'NONE*') $r.Text
    $r = Sel @('src/P/P.csproj')
    Check 'E3 csproj change: FULL' ($r.Text -like 'FULL*') $r.Text
    $r = Sel @('Directory.Packages.props')
    Check 'E3 Directory.Packages.props: FULL' ($r.Text -like 'FULL*') $r.Text
    $r = Sel @('src/P/Lonely.cs')
    Check 'E3 type no test mentions: FULL (never fewer tests)' ($r.Text -like 'FULL*') $r.Text
    $r = Sel @('src/P/Foo.cs', 'docs/x.md')
    Check 'E3 mixed code+docs maps only the code' ($r.Text -like 'FILTER*FooTests*') $r.Text
    $r = Sel @('src/P/Foo.cs') 1
    Check 'E3 selection above -MaxClasses: FULL' ($r.Text -like 'FULL selection too wide*') $r.Text
    $r = Sel @('src/P/Gone.cs')
    Check 'E3 deleted file alone: FULL' ($r.Text -like 'FULL*') $r.Text
    $r = Sel @('src/../../outside.cs')
    Check 'E3 path traversal: FULL, nothing read outside the root' ($r.Text -like 'FULL unmapped*') $r.Text
    $r = Sel @('src/P/Foo.cs; calc', 'src/P/Bar.cs')
    Check 'E3 hostile path with shell metacharacters is just a missing file, filter stays well-formed' ($r.Code -eq 0 -and $r.Text -match '^(FILTER FullyQualifiedName~\.\w+(\|FullyQualifiedName~\.\w+)*|FULL.*)$') $r.Text
    $r = Sel @('src/P/Foo.cs') 
    Check 'E3 exactly one output line' ($r.Lines.Count -eq 1) ($r.Lines -join '|')

    # ---- E5: failure summary <= 20 lines; local model when available, tail otherwise
    $sum = Join-Path $scripts 'summarize-failure.ps1'
    $bigLog = Join-Path $tmp 'big.log'
    $logLines = @(1..400 | ForEach-Object { "noise line $_" }) + @('  Failed Ryzhuk.Assistant.Tests.FooTests.Bar [12 ms]', '  Error Message:', '   Assert.Equal() Failure: Expected: 1 Actual: 2', 'Failed!  - Failed:     1, Passed:   99, Skipped:     0, Total:   100') + @(1..30 | ForEach-Object { "trailing $_" })
    Set-Content $bigLog $logLines
    $fakeOk = Join-Path $tmp 'fake-ask-ok.py'
    # Fake model: echoes 60 lines (more than the cap) and what it received on stdin is ignored.
    Set-Content $fakeOk "import sys`nsys.stdin.read()`nfor i in range(1, 61): print('model line', i)" 
    $r = RunScript $sum @('-Log', $bigLog, '-AskScript', $fakeOk)
    Check 'E5 model output is capped to 20 lines in total' ($r.Code -eq 0 -and $r.Lines.Count -le 20 -and $r.Text -match 'model line 1') "$($r.Lines.Count) lines: $($r.Text)"
    $fakeBad = Join-Path $tmp 'fake-ask-bad.py'
    Set-Content $fakeBad "import sys`nsys.stderr.write('no ollama')`nsys.exit(4)" 
    $r = RunScript $sum @('-Log', $bigLog, '-AskScript', $fakeBad)
    Check 'E5 model failure falls back to the log tail (<= 20 lines, last line present)' ($r.Code -eq 0 -and $r.Lines.Count -le 20 -and $r.Text -match 'trailing 30' -and $r.Text -match 'tail of log') "$($r.Lines.Count) lines: $($r.Text)"
    $r = RunScript $sum @('-Log', $bigLog, '-AskScript', (Join-Path $tmp 'does-not-exist.py'))
    Check 'E5 missing ask script falls back to the tail' ($r.Code -eq 0 -and $r.Lines.Count -le 20 -and $r.Text -match 'tail of log') $r.Text
    $fakeEmpty = Join-Path $tmp 'fake-ask-empty.py'
    Set-Content $fakeEmpty "import sys`nsys.stdin.read()" 
    $r = RunScript $sum @('-Log', $bigLog, '-AskScript', $fakeEmpty)
    Check 'E5 empty model answer falls back to the tail' ($r.Code -eq 0 -and $r.Text -match 'tail of log') $r.Text
    $fakeHang = Join-Path $tmp 'fake-ask-hang.py'
    Set-Content $fakeHang "import time`ntime.sleep(60)" 
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $r = RunScript $sum @('-Log', $bigLog, '-AskScript', $fakeHang, '-TimeoutSeconds', '3')
    Check 'E5 hanging model is killed at the timeout and falls back' ($r.Code -eq 0 -and $r.Text -match 'tail of log' -and $sw.Elapsed.TotalSeconds -lt 30) "$($sw.Elapsed.TotalSeconds)s $($r.Text)"
    $r = RunScript $sum @('-Log', (Join-Path $tmp 'nope.log'))
    Check 'E5 missing log: one clear line, exit 1' ($r.Code -eq 1 -and $r.Lines.Count -le 2 -and $r.Text -match 'not found') $r.Text
    $longLog = Join-Path $tmp 'long.log'
    Set-Content $longLog (@('x' * 5000) * 40)
    $r = RunScript $sum @('-Log', $longLog, '-AskScript', (Join-Path $tmp 'does-not-exist.py'))
    Check 'E5 very long lines are truncated (output < 8000 chars)' ($r.Code -eq 0 -and $r.Text.Length -lt 8000 -and $r.Lines.Count -le 20) "$($r.Text.Length) chars"
    $nul = Join-Path $tmp 'ctrl.log'
    [IO.File]::WriteAllText($nul, "a$([char]0)b$([char]7)c`r`nFailed Foo`r`n", (New-Object Text.UTF8Encoding($true)))
    $r = RunScript $sum @('-Log', $nul, '-AskScript', (Join-Path $tmp 'does-not-exist.py'))
    Check 'E5 NUL/BEL/CRLF/BOM log: control chars stripped, exit 0' ($r.Code -eq 0 -and $r.Text -notmatch "[ ]" -and $r.Text -match 'Failed Foo') $r.Text

    # ---- F6: task-retro prints exactly 3 lines; -Append puts them in the task's ledger entry before its "- next:" line
    $retro = Join-Path $scripts 'task-retro.ps1'
    $tokOut = Join-Path $tmp 'tok.txt'
    Set-Content $tokOut @('TOTAL input-eq 2.59M | coordinator 0.63M (52 turns, peak 140k) | subagents 1.96M (7)', 'subagent turns median 20 max 52; whole-file reads 38', 'full gates 3 (coordinator 2) | cache re-writes after >5 min idle 0.00M (0%)', '-- top 10 subagents by input-eq', '1.00M   52t peak 140k 2026-10-16T06:00 x')
    $r = RunScript $retro @('-TokenReport', $tokOut, '-Review', 'revisore-sicurezza APPROVE; 2 LOW fixed')
    Check 'F6 prints exactly 3 lines (tokens, gates, review)' ($r.Code -eq 0 -and $r.Lines.Count -eq 3 -and $r.Lines[0] -match 'tokens: .*2\.59M' -and $r.Lines[1] -match 'gates: .*full gates 3' -and $r.Lines[2] -match 'review: revisore-sicurezza APPROVE') $r.Text
    $r = RunScript $retro @('-TokenReport', (Join-Path $tmp 'missing.txt'))
    Check 'F6 without token report or review: still 3 lines, says so' ($r.Code -eq 0 -and $r.Lines.Count -eq 3 -and $r.Text -match 'token report unavailable' -and $r.Text -match 'no review findings') $r.Text
    $r = RunScript $retro @('-TokenReport', $tokOut, '-Review', "line one`nline two`r`n$('x' * 1000)")
    Check 'F6 multi-line / very long review text collapses to one line <= 400 chars' ($r.Lines.Count -eq 3 -and $r.Lines[2].Length -le 400) "$($r.Lines.Count) lines, last $($r.Lines[2].Length)"
    $ledgerF = Join-Path $tmp 'ledger.md'
    Set-Content $ledgerF @('# ledger', '', '## 2026-10-16 TASK-OTHER - other', '- gate: ok', '- next: other.md', '', '## 2026-10-16 TASK-X - demo', '- commits: a', '- next: ~/handoffs/NEXT.md', '- late note', '', '## 2026-10-17 TASK-Y - later', '- next: y.md')
    $r = RunScript $retro @('-TokenReport', $tokOut, '-Review', 'ok', '-Append', '-Task', 'TASK-X', '-Ledger', $ledgerF)
    $lg = @(Get-Content $ledgerF)
    $iRetro = @(0..($lg.Count - 1) | Where-Object { $lg[$_] -like '- retro*' })
    $iNext = [array]::IndexOf($lg, '- next: ~/handoffs/NEXT.md')
    Check 'F6 -Append inserts 3 retro lines in TASK-X entry, before its next line, other entries untouched' ($r.Code -eq 0 -and $iRetro.Count -eq 3 -and $iRetro[2] -lt $iNext -and $iRetro[0] -gt [array]::IndexOf($lg, '## 2026-10-16 TASK-X - demo') -and ($lg -contains '- next: other.md') -and ($lg -contains '- next: y.md') -and ($lg -contains '- late note')) ($lg -join '|')
    $r = RunScript $retro @('-TokenReport', $tokOut, '-Append', '-Task', 'TASK-X', '-Ledger', $ledgerF)
    Check 'F6 -Append twice is refused (no duplicate retro block)' ($r.Code -eq 1 -and @(Get-Content $ledgerF | Where-Object { $_ -like '- retro tokens*' }).Count -eq 1) $r.Text
    $before = (Get-Content $ledgerF -Raw)
    $r = RunScript $retro @('-TokenReport', $tokOut, '-Append', '-Task', 'TASK-NOPE', '-Ledger', $ledgerF)
    Check 'F6 -Append for an unknown task fails closed, ledger unchanged' ($r.Code -eq 1 -and (Get-Content $ledgerF -Raw) -eq $before) $r.Text
    $r = RunScript $retro @('-TokenReport', $tokOut, '-Append', '-Task', 'TASK-X')
    Check 'F6 -Append without -Ledger never touches the real ledger (requires it explicitly)' ($r.Code -eq 1 -and $r.Text -match 'Ledger') $r.Text

    # ---- F2: diff coverage of the added src lines against a ratcheted threshold
    $cov = Join-Path $scripts 'coverage-gate.ps1'
    $crepo = Join-Path $tmp 'cov-repo'
    New-Item -ItemType Directory -Force -Path (Join-Path $crepo 'src/P'), (Join-Path $crepo 'src/Ryzhuk.Assistant.Tray'), (Join-Path $crepo 'scripts') | Out-Null
    G $crepo @('init', '-q', '-b', 'main') | Out-Null
    Set-Content (Join-Path $crepo 'src/P/A.cs') (@('namespace P;', 'public class A', '{', '    public int X() => 1;', '}') -join "`r`n")
    Set-Content (Join-Path $crepo 'scripts/coverage-threshold.txt') '50'
    G $crepo @('add', '-A') | Out-Null
    G $crepo @('commit', '-q', '-m', 'base') | Out-Null
    G $crepo @('checkout', '-q', '-b', 'task/cov') | Out-Null
    # 4 added coverable lines (13..16) + one comment line + one blank line
    Set-Content (Join-Path $crepo 'src/P/A.cs') (@('namespace P;', 'public class A', '{', '    public int X() => 1;', '    // note', '', '    public int Y() { return 2; }', '    public int Z() { return 3; }', '    public int W() { return 4; }', '    public int V() { return 5; }', '}') -join "`r`n")
    G $crepo @('add', '-A') | Out-Null
    G $crepo @('commit', '-q', '-m', 'work') | Out-Null
    function Cobertura([string]$path, [hashtable]$hitsByLine, [string]$file = 'A.cs') {
        $abs = (Join-Path $crepo "src\P\$file")
        $lineXml = ($hitsByLine.GetEnumerator() | Sort-Object Name | ForEach-Object { "<line number=`"$($_.Name)`" hits=`"$($_.Value)`" branch=`"False`"/>" }) -join ''
        Set-Content $path "<?xml version=`"1.0`"?><coverage><sources><source>$crepo</source></sources><packages><package name=`"P`"><classes><class name=`"P.A`" filename=`"$abs`"><lines>$lineXml</lines></class><class name=`"P.A/&lt;&gt;c`" filename=`"$abs`"><lines><line number=`"7`" hits=`"1`"/></lines></class></classes></package></packages></coverage>"
    }
    function Cov([string]$xml, [string]$base = 'main') { RunScript $cov @('-Repo', $crepo, '-Cobertura', $xml, '-Base', $base) }
    $cx = Join-Path $tmp 'cov.xml'
    # Added coverable lines are 7..10; the nested-class entry of the fake report always hits line 7.
    Cobertura $cx @{ 4 = 1; 7 = 0; 8 = 1; 9 = 1; 10 = 0 }
    $r = Cov $cx
    Check 'F2 3 of 4 added coverable lines hit (one only via a duplicate nested-class entry) = 75% >= 50: PASS exit 0' ($r.Code -eq 0 -and $r.Text -match 'DIFF COVERAGE 75(\.0)?%.*PASS' -and $r.Text -notmatch 'Form') $r.Text
    Cobertura $cx @{ 7 = 0; 8 = 0; 9 = 0; 10 = 1 }
    $r = Cov $cx
    Check 'F2 exactly on the threshold (2 of 4 = 50%) passes' ($r.Code -eq 0 -and $r.Text -match 'DIFF COVERAGE 50(\.0)?%') $r.Text
    Cobertura $cx @{ 7 = 0; 8 = 0; 9 = 0; 10 = 0 }
    $r = Cov $cx
    Check 'F2 below threshold: FAIL exit 1, names the uncovered lines' ($r.Code -eq 1 -and $r.Text -match 'FAIL' -and $r.Text -match 'A\.cs:8') $r.Text
    Cobertura $cx @{ 7 = 0; 8 = 1; 9 = 1; 10 = 1 }
    Set-Content (Join-Path $crepo 'scripts/coverage-threshold.txt') '40'
    $r = Cov $cx
    Check 'F2 threshold lowered below the base version: FAIL even if the coverage is fine' ($r.Code -eq 1 -and $r.Text -match 'lowered') $r.Text
    Set-Content (Join-Path $crepo 'scripts/coverage-threshold.txt') '50'
    $r = Cov (Join-Path $tmp 'missing.xml')
    Check 'F2 missing coverage report: FAIL exit 1 (fail-closed)' ($r.Code -eq 1 -and $r.Text -match 'not found') $r.Text
    Set-Content (Join-Path $tmp 'bad.xml') '<coverage><oops'
    $r = Cov (Join-Path $tmp 'bad.xml')
    Check 'F2 malformed coverage report: FAIL exit 1' ($r.Code -eq 1) $r.Text
    Set-Content (Join-Path $crepo 'src/P/New.cs') (@('namespace P;', 'public class New', '{', '    public int N() { return 1; }', '}') -join "`n")
    Cobertura $cx @{ 7 = 0; 8 = 1; 9 = 1; 10 = 1 }
    Set-Content (Join-Path $crepo 'scripts/coverage-threshold.txt') '90'
    $r = Cov $cx
    Check 'F2 untracked new src file absent from the report counts as uncovered (4 of 6 lines = 66.7% < 90)' ($r.Code -eq 1 -and $r.Text -match '66\.7%' -and $r.Text -match 'New\.cs') $r.Text
    Remove-Item (Join-Path $crepo 'src/P/New.cs')
    Set-Content (Join-Path $crepo 'scripts/coverage-threshold.txt') '50'
    Set-Content (Join-Path $crepo 'src/Ryzhuk.Assistant.Tray/Form.cs') "class F { int a = 1; }"
    $r = Cov $cx
    Check 'F2 the Tray UI project is excluded from the ratio' ($r.Code -eq 0 -and $r.Text -notmatch 'Form\.cs') $r.Text
    Remove-Item (Join-Path $crepo 'src/Ryzhuk.Assistant.Tray/Form.cs')
    $r = Cov $cx 'no-such-ref'
    Check 'F2 unknown base ref: FAIL exit 1 naming the merge base' ($r.Code -eq 1 -and $r.Text -match 'merge base') $r.Text

    # F3: mutation report summary (report-only: exit 0 even with survivors; exit 1 only when the report is unusable).
    $mut = Join-Path $scripts 'mutation-report.ps1'
    $mj = Join-Path $tmp 'mutation-report.json'
    Set-Content $mj '{"files":{"src/Core/Policy/PolicyEngine.cs":{"mutants":[{"status":"Killed"},{"status":"Survived"},{"status":"Survived"},{"status":"Ignored"}]},"src/Core/Security/OwnerTokenStore.cs":{"mutants":[{"status":"Killed"},{"status":"Timeout"},{"status":"NoCoverage"}]}}}'
    $r = RunScript $mut @('-ReportJson', $mj)
    Check 'F3 summary: score 50% (3 detected, 3 undetected), worst file first, exit 0 despite survivors' ($r.Code -eq 0 -and $r.Lines[0] -match 'MUTATION SCORE 50\.0%.*3 killed, 3 survived.*2 files.*report-only' -and $r.Lines[1] -match 'survivors: PolicyEngine\.cs 2') $r.Text
    Set-Content $mj '{"files":'
    $r = RunScript $mut @('-ReportJson', $mj)
    Check 'F3 malformed report: exit 1, says unavailable (never a fake score)' ($r.Code -eq 1 -and $r.Text -match 'unavailable') $r.Text
    $r = RunScript $mut @('-ReportJson', (Join-Path $tmp 'nope.json'))
    Check 'F3 missing report: exit 1, says unavailable' ($r.Code -eq 1 -and $r.Text -match 'unavailable') $r.Text
    $manifest = Get-Content (Join-Path (Split-Path $scripts -Parent) 'dotnet-tools.json') -Raw | ConvertFrom-Json
    Check 'F3 Stryker is pinned to an exact version in the tool manifest' ($manifest.tools.'dotnet-stryker'.version -match '^\d+\.\d+\.\d+$') ($manifest.tools.'dotnet-stryker'.version)

    # ---- GATE2: gate-summary prints one `FAILED name | msg | file:line` line per failed test (max 5, then `+N more`), exit 1.
    $gs = Join-Path $scripts 'gate-summary.ps1'
    function FailLog([int]$n, [string]$nl = "`n") {
        $t = "===== restore (exit 0)${nl}===== build (exit 0)${nl}===== test (exit 1)${nl}"
        foreach ($i in 1..$n) { $t += "  Failed Gate.T$i [2 s]${nl}  Error Message:${nl}   boom $i${nl}  Stack Trace:${nl}     at Gate.T$i() in C:\s\F$i.cs:line $i${nl}" }
        return $t + "Failed!  - Failed:     $n, Passed:     4, Skipped:     0, Total:    $($n + 4), Duration: 1 s - T.dll (net10.0)${nl}"
    }
    function FailedLines($r) { return @($r.Lines | Where-Object { $_ -like 'FAILED *' }) }
    $gl = Join-Path $tmp 'gs3.log'
    [IO.File]::WriteAllText($gl, (FailLog 3), (New-Object Text.UTF8Encoding($false)))
    $r = RunScript $gs @('-Log', $gl)
    $fl = FailedLines $r
    Check 'gate-summary-3fail: exit 1, exactly 3 FAILED name | msg | file:line lines, no +N more' ($r.Code -eq 1 -and $fl.Count -eq 3 -and $fl[0] -eq 'FAILED Gate.T1 | boom 1 | C:\s\F1.cs:line 1' -and $fl[2] -eq 'FAILED Gate.T3 | boom 3 | C:\s\F3.cs:line 3' -and $r.Text -notmatch '\+\d+ more') $r.Text
    $gl = Join-Path $tmp 'gs7.log'
    [IO.File]::WriteAllText($gl, (FailLog 7), (New-Object Text.UTF8Encoding($false)))
    $r = RunScript $gs @('-Log', $gl)
    Check 'gate-summary-7fail: exit 1, 5 FAILED lines then `+2 more`' ($r.Code -eq 1 -and (FailedLines $r).Count -eq 5 -and ($r.Lines -contains '+2 more') -and $r.Text -notmatch 'Gate\.T6') $r.Text
    # odd input: BOM + CRLF, NUL bytes inside lines, a 20 000 char line must not change the verdict or the line count
    $gl = Join-Path $tmp 'gs3-bom-crlf.log'
    [IO.File]::WriteAllText($gl, (FailLog 3 "`r`n"), (New-Object Text.UTF8Encoding($true)))
    $r = RunScript $gs @('-Log', $gl)
    Check 'gate-summary-3fail-bom-crlf: same 3 lines and exit 1 with a UTF-8 BOM and CRLF endings' ($r.Code -eq 1 -and (FailedLines $r).Count -eq 3 -and (FailedLines $r)[1] -eq 'FAILED Gate.T2 | boom 2 | C:\s\F2.cs:line 2') $r.Text
    $gl = Join-Path $tmp 'gs3-nul-long.log'
    [IO.File]::WriteAllText($gl, ((FailLog 3).Replace('boom 2', "bo`0om 2") + ('x' * 20000) + "`n"), (New-Object Text.UTF8Encoding($false)))
    $r = RunScript $gs @('-Log', $gl)
    Check 'gate-summary-3fail-nul-longline: NUL stripped, long line ignored, still 3 lines and exit 1' ($r.Code -eq 1 -and (FailedLines $r).Count -eq 3 -and (FailedLines $r)[1] -eq 'FAILED Gate.T2 | boom 2 | C:\s\F2.cs:line 2') $r.Text
}
finally {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue }
    $ErrorActionPreference = $p
}
if ($script:fails -gt 0) { Write-Output "SELFTEST FAIL ($script:fails)"; exit 1 }
Write-Output 'SELFTEST PASS'
exit 0
