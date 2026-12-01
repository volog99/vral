<#
.SYNOPSIS
  Self-test of scripts/prepr.ps1 on a throwaway git repo in %TEMP% (clean diff, each rule, Markdown ignored, allow marker,
  pre-existing leftover not reported, uncommitted line reported, bad base, diff cap read from the base: under, over, Deroga, riuso
  excluded, cap missing, branch cannot raise its own cap). Prints PASS/FAIL per case, ALL PASS and exit 0 when green.
#>
$ErrorActionPreference = 'Stop'
$target = Join-Path (Split-Path $PSScriptRoot -Parent) 'prepr.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-prepr-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)
$hostExe = $null
$briefFile = $null
foreach ($c in @((Join-Path $PSHOME 'powershell.exe'), (Join-Path $PSHOME 'pwsh.exe'), (Join-Path $PSHOME 'pwsh'))) {
    if (-not $hostExe -and (Test-Path -LiteralPath $c)) { $hostExe = $c }
}
if (-not $hostExe) { Write-Output 'FAIL no PowerShell host found'; exit 1 }

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function G([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { & git -C $tmp -c user.name=selftest -c user.email=selftest@example.invalid -c core.hooksPath=nohooks -c commit.gpgsign=false @a 2>&1 | Out-Null }
    finally { $ErrorActionPreference = $p }
}
function Put([string]$rel, [string[]]$lines) {
    $f = Join-Path $tmp $rel
    New-Item -ItemType Directory -Force -Path (Split-Path $f -Parent) | Out-Null
    [IO.File]::WriteAllText($f, (($lines -join "`n") + "`n"), $utf8)
}
function Run([string]$base = 'main', [string[]]$extra = @()) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& $hostExe -NoProfile -File $target -Repo $tmp -Base $base @extra 2>&1 | ForEach-Object { "$_" }); $code = $LASTEXITCODE }
    finally { $ErrorActionPreference = $p }
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n") }
}

try {
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    G @('init', '-q', '-b', 'main')
    Put 'docs/process/PROCESSO.md' @('# process', 'Tetto di diff: 1000 righe (selftest base)')
    Put 'src/Old.cs' @('class Old {', '  // TODO pre-existing, must not be reported', '}')
    G @('add', '-A'); G @('commit', '-q', '-m', 'base')
    G @('checkout', '-q', '-b', 'task/x')

    Put 'src/Clean.cs' @('class Clean { }')
    G @('add', '-A'); G @('commit', '-q', '-m', 'clean')
    $r = Run
    Check 'clean diff prints PREPR OK exit 0' ($r.Code -eq 0 -and $r.Text -match 'PREPR OK') $r.Text

    Put 'src/A.cs' @('class A {', '  // TODO remove', '  void M() { System.Diagnostics.Debugger.Break(); }', '}')
    Put 'panel/b.js' @('const x = 1;', 'console.log(x);', 'debugger;')
    Put 'tests/c.mjs' @("describe.only('x', () => {});")
    Put 'docs/notes.md' @('TODO in Markdown is ignored', 'console.log(1)')
    Put 'src/Ok.cs' @('// FIXME kept on purpose prepr:allow')
    G @('add', '-A'); G @('commit', '-q', '-m', 'leftovers')
    $r = Run
    Check 'leftovers give PREPR FAIL exit 1' ($r.Code -eq 1 -and $r.Text -match 'PREPR FAIL 5') $r.Text
    Check 'todo reported with path and line' ($r.Text -match 'LEFTOVER todo src/A\.cs:2') $r.Text
    Check 'Debugger.Break reported' ($r.Text -match 'LEFTOVER debugger src/A\.cs:3') $r.Text
    Check 'console.log reported' ($r.Text -match 'LEFTOVER console panel/b\.js:2') $r.Text
    Check 'JS debugger reported' ($r.Text -match 'LEFTOVER debugger panel/b\.js:3') $r.Text
    Check '.only reported' ($r.Text -match 'LEFTOVER only tests/c\.mjs:1') $r.Text
    Check 'Markdown not scanned' ($r.Text -notmatch 'notes\.md') $r.Text
    Check 'allow marker suppresses' ($r.Text -notmatch 'Ok\.cs') $r.Text
    Check 'pre-existing leftover not reported' ($r.Text -notmatch 'Old\.cs') $r.Text

    G @('reset', '-q', '--hard', 'HEAD~1')
    Put 'src/Clean.cs' @('class Clean { }', '// XXX uncommitted')
    $r = Run
    Check 'uncommitted added line reported' ($r.Code -eq 1 -and $r.Text -match 'LEFTOVER todo src/Clean\.cs:2') $r.Text

    $r = Run 'no-such-branch'
    Check 'unknown base gives usage exit 2' ($r.Code -eq 2 -and $r.Text -match 'PREPR USAGE') $r.Text

    Put 'src/Città/Già.cs' @('// TODO non-ascii path')
    $r = Run
    Check 'non-ASCII path reported verbatim' ($r.Code -eq 1 -and $r.Text -match 'LEFTOVER todo src/Città/Già\.cs:1') $r.Text

    Put 'src/Many.cs' (1..60 | ForEach-Object { "// TODO $_" })
    $r = Run
    Check 'oversize output capped at 50 with a count line' ($r.Code -eq 1 -and $r.Text -match '\.\.\. 12 more' -and $r.Text -match 'PREPR FAIL 62') $r.Text

    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& $hostExe -NoProfile -File $target -Repo (Join-Path $tmp 'missing') -Base main 2>&1 | ForEach-Object { "$_" }); $code = $LASTEXITCODE }
    finally { $ErrorActionPreference = $p }
    Check 'missing repo dir gives usage exit 2' ($code -eq 2 -and ($o -join ' ') -match 'PREPR USAGE') ($o -join ' ')

    # Review findings of METODO1: odd names, header-like content, oversize and symlinked untracked files.
    $onWindows = ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT)
    G @('reset', '-q', '--hard', 'main'); G @('clean', '-q', '-fdx')
    Put 'src/My File.cs' @('// TODO spaced name')
    Put 'scripts/s.sh' @('cat <<EOF', '++ /dev/null', '# FIXME after a header-like line', 'EOF')
    if (-not $onWindows) { Put 'src/q"x.cs' @('// TODO quoted name') }
    G @('add', '-A'); G @('commit', '-q', '-m', 'odd names')
    $big = New-Object System.Text.StringBuilder
    [void]$big.Append("// TODO in a file over the cap`n")
    while ($big.Length -le 2200000) { [void]$big.Append(('x' * 99) + "`n") }
    New-Item -ItemType Directory -Force -Path (Join-Path $tmp 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $tmp 'src/Big.cs'), $big.ToString(), $utf8)
    $outside = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-prepr-out-{0}.cs" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
    if (-not $onWindows) {
        [IO.File]::WriteAllText($outside, "// TODO outside the repo`n", $utf8)
        & ln -s $outside (Join-Path $tmp 'src/link.cs')
    }
    $r = Run
    Check 'name with a space reported' ($r.Text -match 'LEFTOVER todo src/My File\.cs:1') $r.Text
    Check 'line after a header-like content line still scanned' ($r.Text -match 'LEFTOVER todo scripts/s\.sh:3') $r.Text
    Check 'untracked file over 2 MB skipped' ($r.Text -notmatch 'Big\.cs') $r.Text
    if (-not $onWindows) {
        Check 'name with a quote reported' ($r.Text -match 'LEFTOVER todo src/q"x\.cs:1') $r.Text
        Check 'untracked symlink skipped' ($r.Text -notmatch 'link\.cs') $r.Text
        Check 'odd-name run counts exactly 3' ($r.Code -eq 1 -and $r.Text -match 'PREPR FAIL 3') $r.Text
        Remove-Item -LiteralPath $outside -Force -ErrorAction SilentlyContinue
    }
    else { Check 'odd-name run counts exactly 2' ($r.Code -eq 1 -and $r.Text -match 'PREPR FAIL 2') $r.Text }

    # A moved file keeps its old leftovers as old; only lines added in the move count.
    G @('reset', '-q', '--hard', 'main'); G @('clean', '-q', '-fdx')
    G @('mv', 'src/Old.cs', 'src/Moved.cs'); G @('commit', '-q', '-m', 'move')
    $r = Run
    Check 'renamed file keeps its old TODO unreported' ($r.Code -eq 0 -and $r.Text -match 'PREPR OK') $r.Text
    Put 'src/Moved.cs' @('class Old {', '  // TODO pre-existing, must not be reported', '}', '// TODO added after the move')
    $r = Run
    Check 'line added to a renamed file reported' ($r.Code -eq 1 -and $r.Text -match 'LEFTOVER todo src/Moved\.cs:4' -and $r.Text -match 'PREPR FAIL 1') $r.Text

    if (-not $onWindows) {
        G @('checkout', '-q', '--', '.')
        [IO.File]::WriteAllText((Join-Path $tmp ("src/cr" + [char]13 + "name.cs")), "// TODO`n", $utf8)
        $r = Run
        Check 'control character in a name gives usage exit 2' ($r.Code -eq 2 -and $r.Text -match 'unsupported control character') $r.Text
    }

    # Diff cap (PROCESSO.md sec. 3): read from the base ref, so a branch cannot raise its own cap.
    function Cap-Text([int]$n) { return @('# process', "Tetto di diff: $n righe (selftest)") }
    function Lines([int]$n) { return @(1..$n | ForEach-Object { "// line $_" }) }
    G @('reset', '-q', '--hard', 'main'); G @('clean', '-q', '-fdx')
    G @('checkout', '-q', '-b', 'nocap', 'main'); G @('rm', '-q', 'docs/process/PROCESSO.md'); G @('commit', '-q', '-m', 'no cap')
    G @('checkout', '-q', '-b', 'capbase', 'main')
    Put 'docs/process/PROCESSO.md' (Cap-Text 10); G @('add', '-A'); G @('commit', '-q', '-m', 'cap 10')
    G @('checkout', '-q', '-b', 'task/cap')
    Put 'src/A5.cs' (Lines 5); G @('add', '-A'); G @('commit', '-q', '-m', 'five')
    $r = Run 'capbase'
    Check 'diff under cap prints DIFF n/10 and PREPR OK' ($r.Code -eq 0 -and $r.Text -match 'DIFF 5/10' -and $r.Text -match 'PREPR OK') $r.Text
    Put 'src/U.cs' (Lines 6)
    $r = Run 'capbase'
    Check 'untracked lines count toward the cap' ($r.Code -eq 1 -and $r.Text -match 'DIFF 11/10' -and $r.Text -match 'DIFF OVER CAP') $r.Text
    Remove-Item -LiteralPath (Join-Path $tmp 'src/U.cs') -Force

    Put 'src/B8.cs' (Lines 8); G @('add', '-A'); G @('commit', '-q', '-m', 'over')
    $r = Run 'capbase'
    Check 'diff over cap fails with DIFF OVER CAP' ($r.Code -eq 1 -and $r.Text -match 'DIFF 13/10' -and $r.Text -match 'DIFF OVER CAP' -and $r.Text -match 'PREPR FAIL 1') $r.Text

    G @('commit', '-q', '--allow-empty', '-m', 'big generated fixture', '-m', 'Deroga: generated fixture')
    $r = Run 'capbase'
    Check 'Deroga in last commit message passes with DIFF DEROGA' ($r.Code -eq 0 -and $r.Text -match 'DIFF DEROGA generated fixture' -and $r.Text -match 'PREPR OK') $r.Text

    G @('commit', '-q', '--allow-empty', '-m', 'next')
    $r = Run 'capbase'
    Check 'Deroga only in an older commit does not pass' ($r.Code -eq 1 -and $r.Text -match 'DIFF OVER CAP') $r.Text
    $briefFile = $tmp + '-brief.md'
    [IO.File]::WriteAllText($briefFile, "Task: x`nDeroga: brief reason`n", $utf8)
    $r = Run 'capbase' @('-Brief', $briefFile)
    Check 'Deroga in -Brief file passes' ($r.Code -eq 0 -and $r.Text -match 'DIFF DEROGA brief reason' -and $r.Text -match 'PREPR OK') $r.Text
    [IO.File]::WriteAllText($briefFile, "Task: x`nno exception here`n", $utf8)
    $r = Run 'capbase' @('-Brief', $briefFile)
    Check '-Brief without Deroga still fails' ($r.Code -eq 1 -and $r.Text -match 'DIFF OVER CAP') $r.Text

    G @('checkout', '-q', '-b', 'task/riuso', 'capbase')
    Put 'src/A5.cs' (Lines 5); Put 'docs/process/riuso/X.md' (Lines 50); G @('add', '-A'); G @('commit', '-q', '-m', 'riuso')
    Put 'docs/process/riuso/Y.md' (Lines 40)
    $r = Run 'capbase'
    Check 'riuso file not counted' ($r.Code -eq 0 -and $r.Text -match 'DIFF 5/10' -and $r.Text -match 'PREPR OK') $r.Text

    G @('checkout', '-q', '-b', 'task/raise', 'capbase')
    Put 'docs/process/PROCESSO.md' (Cap-Text 1000); Put 'src/B13.cs' (Lines 13); G @('add', '-A'); G @('commit', '-q', '-m', 'raise own cap')
    $r = Run 'capbase'
    Check 'branch raising its own cap is ignored (cap read from base)' ($r.Code -eq 1 -and $r.Text -match 'DIFF \d+/10' -and $r.Text -match 'DIFF OVER CAP') $r.Text

    G @('checkout', '-q', '-b', 'task/nocap', 'nocap')
    Put 'src/A5.cs' (Lines 5); G @('add', '-A'); G @('commit', '-q', '-m', 'five')
    $r = Run 'nocap'
    Check 'cap missing at base exits 2' ($r.Code -eq 2 -and $r.Text -match 'PREPR USAGE: diff cap not found') $r.Text
    $r = Run 'capbase' @('-Brief', ($tmp + '-no-such-brief.md'))
    Check 'missing -Brief file exits 2' ($r.Code -eq 2 -and $r.Text -match 'PREPR USAGE') $r.Text

    # Review round 1: branch-controlled attributes cannot zero the count; Deroga only from the last commit above the base, case-sensitive.
    G @('checkout', '-q', '-b', 'task/attr', 'capbase')
    Put '.gitattributes' @('* -diff'); Put 'src/Hid.cs' (Lines 50); G @('add', '-A'); G @('commit', '-q', '-m', 'hide with attributes')
    $r = Run 'capbase'
    Check 'branch gitattributes -diff cannot hide the count' ($r.Code -eq 1 -and $r.Text -match 'DIFF 5\d/10' -and $r.Text -match 'DIFF OVER CAP') $r.Text

    G @('checkout', '-q', '-b', 'task/info', 'capbase')
    $infoDir = Join-Path $tmp '.git/info'
    New-Item -ItemType Directory -Force -Path $infoDir | Out-Null
    [IO.File]::WriteAllText((Join-Path $infoDir 'attributes'), "*.cs binary`n", $utf8)
    Put 'src/Hid2.cs' (Lines 50); G @('add', '-A'); G @('commit', '-q', '-m', 'hide with info attributes')
    $r = Run 'capbase'
    Check 'binary entry whose file has no NUL fails closed or is counted' ($r.Code -eq 1 -and $r.Text -match 'DIFF (BINARY src/Hid2\.cs|OVER CAP)') $r.Text
    Remove-Item -LiteralPath (Join-Path $infoDir 'attributes') -Force

    G @('checkout', '-q', '-b', 'task/bin', 'capbase')
    [IO.File]::WriteAllBytes((Join-Path $tmp 'src/blob.bin'), [byte[]](0, 1, 2, 0, 255, 0, 7, 0))
    Put 'src/Three.cs' (Lines 3); G @('add', '-A'); G @('commit', '-q', '-m', 'real binary')
    $r = Run 'capbase'
    Check 'real binary file counts 0 and passes' ($r.Code -eq 0 -and $r.Text -match 'DIFF 3/10' -and $r.Text -match 'PREPR OK') $r.Text

    G @('checkout', '-q', '-b', 'derbase', 'capbase')
    G @('commit', '-q', '--allow-empty', '-m', 'base commit', '-m', 'Deroga: sits in the base, not in the task')
    G @('checkout', '-q', '-b', 'task/der', 'derbase')
    Put 'src/B13.cs' (Lines 13)
    $r = Run 'derbase'
    Check 'Deroga only in the base commit does not waive the cap' ($r.Code -eq 1 -and $r.Text -match 'DIFF OVER CAP') $r.Text
    G @('add', '-A'); G @('commit', '-q', '-m', 'task over the cap')
    G @('commit', '-q', '--allow-empty', '-m', 'lower case', '-m', 'deroga: wrong case')
    $r = Run 'derbase'
    Check 'lower-case deroga is not accepted' ($r.Code -eq 1 -and $r.Text -match 'DIFF OVER CAP') $r.Text
}
finally {
    if ($briefFile -and (Test-Path -LiteralPath $briefFile)) { Remove-Item -LiteralPath $briefFile -Force -ErrorAction SilentlyContinue }
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($script:fails -eq 0) { Write-Output 'ALL PASS'; exit 0 }
Write-Output ("{0} FAILED" -f $script:fails); exit 1
