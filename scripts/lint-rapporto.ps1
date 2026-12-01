<#
.SYNOPSIS
  Lints an agent report against report schema v1 (docs/process/RAPPORTO-SCHEMA.md).
.DESCRIPTION
  Line format `key: value`. Every rule has a mode: warn (default, exit 0, prints WARN) or enforce (exit 1, prints FAIL).
  -Enforce takes 'all' or a comma-separated rule id list (R01,R04); rules not listed stay in warn mode.
  Output: `REPORT OK` | `REPORT WARN` | `REPORT FAIL`, preceded by one `WARN|FAIL <rule> <line>: reason` line per violation.
  Exit codes: 0 ok or warn only, 1 an enforced rule failed, 2 usage/unreadable input.
#>
param(
    [string]$Path = '',
    [string]$Enforce = ''
)
$ErrorActionPreference = 'Stop'
if (-not $Path) { Write-Output 'usage: -Path <report file> [-Enforce all|R01,R04]'; exit 2 }

$allRules = @('R01', 'R02', 'R03', 'R04', 'R05', 'R06')
$enforced = @()
if ($Enforce -eq 'all') { $enforced = $allRules }
elseif ($Enforce) {
    foreach ($e in ($Enforce -split ',')) {
        $e = $e.Trim().ToUpperInvariant()
        if ($allRules -notcontains $e) { Write-Output "usage: unknown rule '$e'"; exit 2 }
        $enforced += $e
    }
}

$Path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { Write-Output "usage: cannot read the report path"; exit 2 }
try { $lines = @([IO.File]::ReadAllLines($Path, (New-Object System.Text.UTF8Encoding($false)))) }
catch { Write-Output "usage: cannot read '$Path'"; exit 2 }

$script:viol = New-Object System.Collections.Generic.List[string]
$script:failed = $false
function Add-Violation([string]$rule, [int]$line, [string]$why) {
    $level = if ($enforced -contains $rule) { $script:failed = $true; 'FAIL' } else { 'WARN' }
    $script:viol.Add(("{0} {1} line {2}: {3}" -f $level, $rule, $line, $why))
}

$verdicts = @(); $nonVerif = 0; $blockingYes = 0; $n = 0
foreach ($raw in $lines) {
    $n++
    # near-miss prefixes (invisible chars, markdown bullets/bold) are normalised so they cannot hide a key line
    # bold key is normalised first: the prefix strip would otherwise eat the leading ** and leave a dangling one
    $l = ($raw -replace '\p{Cf}', '').Trim() -replace '^[-*>#\s]*\*\*(\w[\w ]*):\*\*', '$1:' -replace '^[-*>#\s]+', ''
    if ($l -match '^verdict:\s*(.*)$') {
        $v = $Matches[1].Trim(); $verdicts += $v
        $shown = ($v -replace '[^\x20-\x7E]', '?'); if ($shown.Length -gt 60) { $shown = $shown.Substring(0, 60) + '...' }
        if ($v -cnotmatch '^(APPROVE|FIX|BLOCK)$') { Add-Violation 'R01' $n "verdict must be APPROVE|FIX|BLOCK, got '$shown'" }
    }
    elseif ($l -match '^finding:\s*(.*)$') {
        # finding: <high|medium|low> | <file:line> | blocking <yes|no> | <text>
        $f = $Matches[1]
        if ($f -cnotmatch '^(high|medium|low)\s*\|\s*\S+:\d+\s*\|\s*blocking (yes|no)\s*\|\s*\S') {
            Add-Violation 'R02' $n 'finding must be: <high|medium|low> | <file:line> | blocking <yes|no> | <text>'
            if ($f -match '(?i)\|\s*blocking\s+yes\b') { $blockingYes++ }
        }
        elseif ($Matches[2] -eq 'yes') { $blockingYes++ }
    }
    elseif ($l -match '^criterio\s+(\S+)\s*:\s*(.*)$') {
        $num = $Matches[1]; $rest = $Matches[2]
        if ($num -notmatch '^\d+$' -or $rest -cnotmatch '^(MET|UNVERIFIED)\s+\S') {
            Add-Violation 'R03' $n 'criterio N: MET|UNVERIFIED <test or reason>'
        }
    }
    elseif ($l -match '^non verificato:\s*(.*)$') {
        $nonVerif++
        if (-not $Matches[1].Trim()) { Add-Violation 'R04' $n "'non verificato:' must not be empty (write 'nulla' if everything was checked)" }
    }
}
if ($verdicts.Count -eq 0) { Add-Violation 'R01' 0 "missing 'verdict:'" }
if ($verdicts.Count -gt 1) { Add-Violation 'R01' 0 "more than one 'verdict:'" }
if ($nonVerif -eq 0) { Add-Violation 'R04' 0 "missing mandatory 'non verificato:'" }
if ($verdicts -contains 'APPROVE' -and $blockingYes -gt 0) { Add-Violation 'R05' 0 'APPROVE with a blocking finding' }
if ($lines.Count -gt 15) { Add-Violation 'R06' 0 "report has $($lines.Count) lines, cap is 15" }

foreach ($v in $script:viol) { Write-Output $v }
if ($script:failed) { Write-Output 'REPORT FAIL'; exit 1 }
if ($script:viol.Count -gt 0) { Write-Output 'REPORT WARN'; exit 0 }
Write-Output 'REPORT OK'
exit 0
