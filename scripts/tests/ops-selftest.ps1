<#
.SYNOPSIS
  Self-test of scripts/prev-check.ps1 on a THROWAWAY repo + ledger under %TEMP% (the task closer is tested in auto1-selftest.ps1, section C).
  Never touches the real repo, the real ledger or %LOCALAPPDATA%\RyzhukAssistant. Prints PASS/FAIL per case.
#>
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-ops-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$repo = Join-Path $tmp 'repo'
$ledger = Join-Path $tmp 'ledger.md'
$logs = Join-Path $tmp 'logs'
$script:fails = 0

function G([string]$dir, [string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& git -C $dir -c user.name=t -c user.email=t@t -c commit.gpgsign=false @a 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $p
    if ($code -ne 0) { throw "git $($a -join ' ') failed: $($o -join ' / ')" }
    return $o
}
function Run([string]$script, [string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& powershell -NoProfile -File (Join-Path $scripts $script) @a 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $p
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n") }
}
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Prev { Run 'prev-check.ps1' @('-Repo', $repo, '-Ledger', $ledger, '-LogDir', $logs) }
function WriteLedger([string]$hash) {
    Set-Content -Path $ledger -Encoding UTF8 -Value "## 2026-01-01 TASK-X - demo`n- commits: aaa / merge $hash`n- gate: Passed (C:\anything\ryzhuk-verify-selftest.log)"
}

try {
    New-Item -ItemType Directory -Force -Path $repo, $logs | Out-Null
    G $repo @('init', '-q', '-b', 'main') | Out-Null
    Add-Content -Path (Join-Path $repo '.git/info/exclude') -Value '.claude/'
    Set-Content -Path (Join-Path $repo 'a.txt') -Value 'a'
    G $repo @('add', '-A') | Out-Null
    G $repo @('commit', '-q', '-m', 'init') | Out-Null
    $head = @(G $repo @('rev-parse', '--short', 'HEAD'))[0]
    G $repo @('checkout', '-q', '-b', 'side') | Out-Null
    Set-Content -Path (Join-Path $repo 'b.txt') -Value 'b'
    G $repo @('add', '-A') | Out-Null
    G $repo @('commit', '-q', '-m', 'unmerged') | Out-Null
    $unmerged = @(G $repo @('rev-parse', '--short', 'HEAD'))[0]
    G $repo @('checkout', '-q', 'main') | Out-Null
    $logFile = Join-Path $logs 'ryzhuk-verify-selftest.log'
    $goodLog = 'Passed!  - Failed:     0, Passed:    10, Skipped:     0, Total:    10'
    Set-Content -Path $logFile -Value $goodLog
    WriteLedger $head

    # A1: prev-check
    $r = Prev
    Write-Output $r.Text
    Check 'prev-check all good: 6 OK, exit 0' ($r.Code -eq 0 -and ([regex]::Matches($r.Text, '(?m)^OK ')).Count -eq 6) $r.Text

    $cases = @(
        @{ Name = 'tree-clean'; Break = { Set-Content (Join-Path $repo 'dirty.txt') 'x' }; Fix = { Remove-Item (Join-Path $repo 'dirty.txt') } },
        @{ Name = 'ledger-merge'; Break = { WriteLedger $unmerged }; Fix = { WriteLedger $head } },
        @{ Name = 'gate-log'; Break = { Set-Content $logFile 'Failed!  - Failed:     3, Passed:     7' }; Fix = { Set-Content $logFile $goodLog } },
        @{ Name = 'no-stray-branch'; Break = { G $repo @('branch', 'task/stray') | Out-Null }; Fix = { G $repo @('branch', '-D', 'task/stray') | Out-Null } },
        @{ Name = 'no-empty-worktree-dir'; Break = { New-Item -ItemType Directory -Force -Path (Join-Path $repo '.claude/worktrees/ghost') | Out-Null }; Fix = { Remove-Item (Join-Path $repo '.claude/worktrees/ghost') } }
    )
    foreach ($c in $cases) {
        & $c.Break
        $r = Prev
        $failLines = @($r.Text -split "`n" | Where-Object { $_ -like 'FAIL *' })
        Write-Output ($failLines -join "`n")
        Check "prev-check broken '$($c.Name)': only that FAIL, exit 1" ($r.Code -eq 1 -and $failLines.Count -eq 1 -and $failLines[0] -like "FAIL $($c.Name):*") $r.Text
        & $c.Fix
    }
    Check 'prev-check good again after fixes' ((Prev).Code -eq 0)
}
finally {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue }
    $ErrorActionPreference = $p
}
if ($script:fails -gt 0) { Write-Output "SELFTEST FAIL ($script:fails)"; exit 1 }
Write-Output 'SELFTEST PASS'
exit 0
