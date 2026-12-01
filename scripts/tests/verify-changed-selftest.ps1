<#
.SYNOPSIS
  Self-test of `verify.ps1 -Stage fast -Changed` (PROC1127D-B): the security-path check runs BEFORE the test selector and any
  security path (or a failing check) falls back to the full fast tier; the standard `FAST CHANGED: ...` result lines.
.DESCRIPTION
  Everything runs under a private folder in the temp dir: a throwaway git repo (branch main) with copies of verify.ps1,
  select-tests.ps1, pick-reviewer.ps1, gate-ledger.ps1 and docs/process/SECURITY-PATHS.txt, a fake `dotnet` first in PATH that
  records its arguments and never builds, a private TEMP/LOCALAPPDATA/HOME and a private lock name (RYZHUK_SELFTEST=1).
  Portable: the child shell is the one running this script. Never touches the real data dir, ledger or another worktree.
  PASS/FAIL per case, `ALL PASS` and exit 0, else exit 1.
#>
$ErrorActionPreference = 'Stop'
$scriptsDir = Split-Path $PSScriptRoot -Parent
$repoSrc = Split-Path $scriptsDir -Parent
# The shell running this script; a `dotnet tool` pwsh runs as `dotnet <PSHOME>/pwsh.dll`, so the host is a prefix array.
$pwshExe = (Get-Process -Id $PID).Path
$pwshPre = @()
if ((Split-Path $pwshExe -Leaf) -match '^dotnet(\.exe)?$') { $pwshPre = @((Join-Path $PSHOME 'pwsh.dll')) }
$isWin = [IO.Path]::DirectorySeparatorChar -eq '\'
$script:fails = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Host ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}

$base = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-vchanged-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$repo = Join-Path $base 'repo'
$fakeBin = Join-Path $base 'fakebin'
$childTemp = Join-Path $base 'tmp'
$childLad = Join-Path $base 'localappdata'
foreach ($d in $repo, (Join-Path $repo 'scripts'), (Join-Path $repo 'docs/process'), (Join-Path $repo 'src/A'), (Join-Path $repo 'tests/Ryzhuk.Assistant.Tests'), $fakeBin, $childTemp, $childLad) {
    New-Item -ItemType Directory -Force -Path $d | Out-Null
}
foreach ($f in 'verify.ps1', 'select-tests.ps1', 'pick-reviewer.ps1', 'gate-ledger.ps1') { Copy-Item -LiteralPath (Join-Path $scriptsDir $f) -Destination (Join-Path $repo "scripts/$f") }
Copy-Item -LiteralPath (Join-Path $repoSrc 'docs/process/SECURITY-PATHS.txt') -Destination (Join-Path $repo 'docs/process/SECURITY-PATHS.txt')
Set-Content -LiteralPath (Join-Path $repo 'src/A/Foo.cs') -Value "namespace A`n{`n    public class Foo`n    {`n    }`n}" -Encoding UTF8
Set-Content -LiteralPath (Join-Path $repo 'tests/Ryzhuk.Assistant.Tests/FooTests.cs') -Value "namespace T`n{`n    public class FooTests`n    {`n        private A.Foo f;`n    }`n}" -Encoding UTF8
Set-Content -LiteralPath (Join-Path $repo 'README.md') -Value 'readme' -Encoding UTF8
New-Item -ItemType Directory -Force -Path (Join-Path $repo 'src/A/Policy'), (Join-Path $repo 'src/A/Other') | Out-Null
Set-Content -LiteralPath (Join-Path $repo 'src/A/Policy/Rule.cs') -Value 'class Rule { }' -Encoding UTF8
Set-Content -LiteralPath (Join-Path $repo 'src/A/A.csproj') -Value '<Project />' -Encoding UTF8

# Fake dotnet: records "<verb> <args>" to FAKE_LOG; a test run prints a green summary line.
if ($isWin) {
    $fake = "Add-Content -LiteralPath `$env:FAKE_LOG -Value ('ARGS ' + (`$args -join ' '))`nif (`$args.Count -gt 0 -and `$args[0] -eq 'test') { Write-Output 'Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1' }`nexit 0`n"
    [IO.File]::WriteAllText((Join-Path $fakeBin 'dotnet.ps1'), $fake, (New-Object Text.UTF8Encoding($true)))
}
else {
    $fake = "#!/bin/sh`necho `"ARGS `$*`" >> `"`$FAKE_LOG`"`nif [ `"`$1`" = test ]; then echo 'Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1'; fi`nexit 0`n"
    $fakePath = Join-Path $fakeBin 'dotnet'
    [IO.File]::WriteAllText($fakePath, $fake, (New-Object Text.UTF8Encoding($false)))
    & chmod +x $fakePath
}

function Invoke-Git([string[]]$a) {
    $ep = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = & git -C $repo -c user.name=selftest -c user.email=selftest@example.invalid @a 2>&1
    $ErrorActionPreference = $ep
    if ($LASTEXITCODE -ne 0) { throw "git $($a -join ' ') failed: $o" }
}
Invoke-Git @('init', '-q', '-b', 'main')
Invoke-Git @('add', '-A')
Invoke-Git @('commit', '-q', '-m', 'init')

# Resets the working tree to the committed state, then lets the case edit it.
function Reset-Repo { Invoke-Git @('reset', '-q', '--hard'); Invoke-Git @('clean', '-fdq') }
function Touch([string]$rel) { Add-Content -LiteralPath (Join-Path $repo $rel) -Value '// touched' -Encoding UTF8 }

$script:run = 0
function Invoke-Verify([hashtable]$envExtra = @{}) {
    $script:run++
    $log = Join-Path $base ("fake-$($script:run).log")
    $names = 'RYZHUK_SELFTEST', 'RYZHUK_VERIFY_LOCK_NAME', 'RYZHUK_VERIFY_FREERAM_MB', 'FAKE_LOG', 'TEMP', 'TMP', 'TMPDIR', 'LOCALAPPDATA', 'USERPROFILE', 'HOME', 'PATH'
    $saved = @{}
    foreach ($n in $names) { $saved[$n] = [Environment]::GetEnvironmentVariable($n) }
    try {
        [Environment]::SetEnvironmentVariable('RYZHUK_SELFTEST', '1')
        [Environment]::SetEnvironmentVariable('RYZHUK_VERIFY_LOCK_NAME', 'vchanged' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
        [Environment]::SetEnvironmentVariable('RYZHUK_VERIFY_FREERAM_MB', '99999')
        [Environment]::SetEnvironmentVariable('FAKE_LOG', $log)
        foreach ($n in 'TEMP', 'TMP', 'TMPDIR') { [Environment]::SetEnvironmentVariable($n, $childTemp) }
        [Environment]::SetEnvironmentVariable('LOCALAPPDATA', $childLad)
        [Environment]::SetEnvironmentVariable('USERPROFILE', $childLad)
        [Environment]::SetEnvironmentVariable('HOME', $childLad)
        [Environment]::SetEnvironmentVariable('PATH', ($fakeBin + [IO.Path]::PathSeparator + $saved['PATH']))
        $ep = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        $out = @(& $pwshExe @pwshPre -NoProfile -File (Join-Path $repo 'scripts/verify.ps1') -Stage fast -NoRestore -Changed -NoLint -NoWaitGate -ImpactBase main 2>&1 | ForEach-Object { "$_" })
        $code = $LASTEXITCODE
        $ErrorActionPreference = $ep
    }
    finally { foreach ($n in $names) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) } }
    $calls = if (Test-Path -LiteralPath $log) { @(Get-Content -LiteralPath $log) } else { @() }
    return [pscustomobject]@{ Code = $code; Text = ($out -join "`n"); Calls = $calls; TestCalls = @($calls | Where-Object { $_ -match '^ARGS test ' }) }
}

try {
    # (a) a src change that one test mentions -> filtered
    Reset-Repo; Touch 'src/A/Foo.cs'
    $r = Invoke-Verify
    Check 'a: src change -> "FAST CHANGED: 1 classes"' ($r.Text -match '(?m)^FAST CHANGED: 1 classes\s*$') $r.Text
    Check 'a: dotnet test filter names the class' ($r.TestCalls.Count -ge 1 -and ($r.TestCalls -join "`n") -match 'FullyQualifiedName~\.FooTests') ($r.Calls -join ' // ')
    Check 'a: exit 0' ($r.Code -eq 0) "exit $($r.Code)"

    # (b) a security script changed -> full fast
    Reset-Repo; Touch 'scripts/verify.ps1'
    $r = Invoke-Verify
    Check 'b: security script -> fallback full (security path changed)' ($r.Text -match '(?m)^FAST CHANGED: fallback full \(security path changed\)\s*$') $r.Text
    Check 'b: test ran without a class filter' ($r.TestCalls.Count -ge 1 -and ($r.TestCalls -join "`n") -notmatch 'FullyQualifiedName~\.') ($r.Calls -join ' // ')

    # (c) src plus a security doc: the security check wins over the selector
    Reset-Repo; Touch 'src/A/Foo.cs'; Touch 'docs/process/PROCESSO.md'
    $r = Invoke-Verify
    Check 'c: src + PROCESSO.md -> fallback full (security path changed)' ($r.Text -match '(?m)^FAST CHANGED: fallback full \(security path changed\)\s*$') $r.Text
    Check 'c: no class filter' ($r.TestCalls.Count -ge 1 -and ($r.TestCalls -join "`n") -notmatch 'FullyQualifiedName~\.') ($r.Calls -join ' // ')

    # (d) README only -> nothing to test
    Reset-Repo; Touch 'README.md'
    $r = Invoke-Verify
    Check 'd: README only -> "FAST CHANGED: 0 classes (...)"' ($r.Text -match '(?m)^FAST CHANGED: 0 classes \(.+\)\s*$') $r.Text
    Check 'd: no dotnet test call' ($r.TestCalls.Count -eq 0) ($r.Calls -join ' // ')
    Check 'd: TEST SKIP and exit 0' ($r.Text -match 'TEST SKIP' -and $r.Code -eq 0) "exit $($r.Code)"

    # (e) security list missing -> fail closed
    Reset-Repo; Touch 'src/A/Foo.cs'
    Remove-Item -LiteralPath (Join-Path $repo 'docs/process/SECURITY-PATHS.txt') -Force
    $r = Invoke-Verify
    Check 'e: list missing -> fallback full (security check failed)' ($r.Text -match '(?m)^FAST CHANGED: fallback full \(security check failed\)\s*$') $r.Text
    Check 'e: no class filter' ($r.TestCalls.Count -ge 1 -and ($r.TestCalls -join "`n") -notmatch 'FullyQualifiedName~\.') ($r.Calls -join ' // ')

    # (f) a csproj the selector cannot map -> full
    Reset-Repo; Add-Content -LiteralPath (Join-Path $repo 'src/A/A.csproj') -Value '<!-- t -->' -Encoding UTF8
    $r = Invoke-Verify
    Check 'f: csproj -> fallback full (unmapped change: ...)' ($r.Text -match '(?m)^FAST CHANGED: fallback full \(unmapped change: .+\)\s*$') $r.Text

    # (g) argument injection through a file name (review finding 1): -SkillPath:weak.md must not weaken the security check
    $fullOk = { param($r, $name) Check "$name -> fallback full (unsafe file name)" ($r.Text -match '(?m)^FAST CHANGED: fallback full \(unsafe file name\)\s*$') $r.Text
                Check "${name}: test ran without a class filter" ($r.TestCalls.Count -ge 1 -and ($r.TestCalls -join "`n") -notmatch 'FullyQualifiedName~\.') ($r.Calls -join ' // ') }
    if ($isWin) { Write-Host 'SKIP g: -SkillPath:weak.md (a colon is not creatable in a Windows file name)' }
    else {
        Reset-Repo; Touch 'scripts/verify.ps1'
        Set-Content -LiteralPath (Join-Path $repo 'weak.md') -Value 'x' -Encoding UTF8
        Set-Content -LiteralPath (Join-Path $repo '-SkillPath:weak.md') -Value 'x' -Encoding UTF8
        $r = Invoke-Verify
        & $fullOk $r 'g: name "-SkillPath:weak.md"'
    }
    # (h) a name that would bind as a pick-reviewer parameter (-Base) next to a security path
    Reset-Repo; Touch 'scripts/verify.ps1'
    Set-Content -LiteralPath (Join-Path $repo '-Base') -Value 'x' -Encoding UTF8
    $r = Invoke-Verify
    & $fullOk $r 'h: name "-Base"'

    # (i) a comma in a path would be split by pick-reviewer and hide the Policy directory (review finding 2)
    Reset-Repo
    New-Item -ItemType Directory -Force -Path (Join-Path $repo 'src/A/x,y/Policy') | Out-Null
    Set-Content -LiteralPath (Join-Path $repo 'src/A/x,y/Policy/Foo2.cs') -Value 'class Foo2 { }' -Encoding UTF8
    $r = Invoke-Verify
    & $fullOk $r 'i: path "src/A/x,y/Policy/Foo2.cs"'

    # (j) PROC1127D-FIX2: an untracked name holding ' -> ' must not be split as a rename and hide the Policy directory (review finding A)
    if ($isWin) { Write-Host 'SKIP j: arrow file name (">" is not creatable in a Windows file name)' }
    else {
        Reset-Repo
        $arrowDir = Join-Path $repo 'src/A/Foo.cs -> m/Policy/n -> tests/Ryzhuk.Assistant.Tests'
        New-Item -ItemType Directory -Force -Path $arrowDir | Out-Null
        Set-Content -LiteralPath (Join-Path $arrowDir 'FooTests.cs') -Value 'class FooTests { }' -Encoding UTF8
        $r = Invoke-Verify
        Check 'j: arrow name -> fallback full (unsafe file name)' ($r.Text -match '(?m)^FAST CHANGED: fallback full \(unsafe file name\)\s*$') $r.Text
        Check 'j: test ran without a class filter' ($r.TestCalls.Count -ge 1 -and ($r.TestCalls -join "`n") -notmatch 'FullyQualifiedName~\.') ($r.Calls -join ' // ')
    }

    # (k) a tracked rename out of a security directory: the old path counts (no rename detection, both sides are listed)
    Reset-Repo
    New-Item -ItemType Directory -Force -Path (Join-Path $repo 'src/A/Other') | Out-Null
    Invoke-Git @('mv', 'src/A/Policy/Rule.cs', 'src/A/Other/Rule.cs')
    $r = Invoke-Verify
    Check 'k: rename out of Policy -> fallback full (security path changed)' ($r.Text -match '(?m)^FAST CHANGED: fallback full \(security path changed\)\s*$') $r.Text
    Check 'k: test ran without a class filter' ($r.TestCalls.Count -ge 1 -and ($r.TestCalls -join "`n") -notmatch 'FullyQualifiedName~\.') ($r.Calls -join ' // ')

    # (l) PROC1127D-FIX3 (review point 4): with -z git no longer escapes, so ANY backslash in a name is refused (pick-reviewer turns it into a slash and could pop Policy)
    if ($isWin) { Write-Host 'SKIP l: backslash file name (a backslash is the path separator on Windows)' }
    else {
        Reset-Repo
        [IO.File]::WriteAllText(($repo + '/src/A/x\1.cs'), 'class X1 { }')  # .NET keeps the backslash literal on Linux (PowerShell cmdlets would turn it into a slash)
        $r = Invoke-Verify
        & $fullOk $r 'l: name "src/A/x\1.cs"'
    }

    # (m) PROC1127D-FIX3 (review point 3): a COMMITTED move out of Policy on a feature line; without --no-renames on the committed diff only the new path is listed
    Reset-Repo
    Invoke-Git @('checkout', '-q', '-b', 'feat-move')
    New-Item -ItemType Directory -Force -Path (Join-Path $repo 'src/A/Other') | Out-Null
    Invoke-Git @('mv', 'src/A/Policy/Rule.cs', 'src/A/Other/Rule.cs')
    Set-Content -LiteralPath (Join-Path $repo 'tests/Ryzhuk.Assistant.Tests/RuleTests.cs') -Value "namespace T`n{`n    public class RuleTests`n    {`n        private A.Rule r;`n    }`n}" -Encoding UTF8
    Invoke-Git @('add', '-A')
    Invoke-Git @('commit', '-q', '-m', 'move Rule out of Policy')
    $r = Invoke-Verify
    Invoke-Git @('checkout', '-q', 'main')
    Check 'm: committed move out of Policy -> fallback full (security path changed)' ($r.Text -match '(?m)^FAST CHANGED: fallback full \(security path changed\)\s*$') $r.Text
    Check 'm: test ran without a class filter' ($r.TestCalls.Count -ge 1 -and ($r.TestCalls -join "`n") -notmatch 'FullyQualifiedName~\.') ($r.Calls -join ' // ')
}
finally {
    try { Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue } catch { }
}

if ($script:fails -gt 0) { Write-Host "$($script:fails) FAIL"; exit 1 }
Write-Host 'ALL PASS'
exit 0
