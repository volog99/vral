<#
.SYNOPSIS
  Three-line retrospective of a finished task (F6): tokens, gates, review findings. Optionally inserted into the task's ledger entry.

.DESCRIPTION
  Prints exactly 3 lines:
    - retro tokens: <TOTAL line of ~/.claude/tools/token-report/token_report.py>
    - retro gates: <full gates / idle cache re-write line of the same report>
    - retro review: <the -Review text collapsed to one line>
  The token report comes from -TokenReport (a file with its captured output) or from running the report on -Session
  (a Claude Code session .jsonl, optional -Since ISO time). With neither, or if the report fails, the line says
  "token report unavailable".

  -Append -Task <id> -Ledger <path> inserts the 3 lines at the end of the ledger entry whose "## " heading contains the task
  id, BEFORE that entry's "- next:" line (the chain bot reads the last "- next:" line, so it must stay last). -Ledger is
  mandatory with -Append (no default: this script must never guess which ledger to edit). It refuses a second append for the
  same entry and an unknown task id, and leaves the file untouched in both cases.

.EXAMPLE
  powershell -NoProfile -File scripts/task-retro.ps1 -Session C:\path\session.jsonl -Review "revisore-sicurezza APPROVE; 2 LOW fixed"
#>
param(
    [string]$Session,
    [string]$Since,
    [string]$TokenReport,
    [string]$Review,
    [switch]$Append,
    [string]$Task,
    [string]$Ledger,
    [string]$ReportScript = (Join-Path $env:USERPROFILE '.claude/tools/token-report/token_report.py')
)

$ErrorActionPreference = 'Stop'
$maxLine = 400
$control = [regex]'[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]'

function ToOneLine([string]$text, [int]$limit) {
    $t = ($control.Replace($text, '') -replace '\s+', ' ').Trim()
    if ($t.Length -gt $limit) { $t = $t.Substring(0, $limit - 3) + '...' }
    return $t
}

if ($Append -and (-not $Task -or -not $Ledger)) {
    Write-Output 'task-retro: -Append needs both -Task and -Ledger (no default ledger by design)'
    exit 1
}

# Token report text: precomputed file, or the report script run on the session file.
$reportLines = @()
if ($TokenReport -and (Test-Path -LiteralPath $TokenReport -PathType Leaf)) {
    $reportLines = @(Get-Content -LiteralPath $TokenReport -Encoding UTF8)
}
elseif ($Session -and (Test-Path -LiteralPath $Session -PathType Leaf) -and (Test-Path -LiteralPath $ReportScript -PathType Leaf)) {
    $python = Get-Command python -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($python) {
        $argList = @('-X', 'utf8', $ReportScript, $Session)
        if ($Since) { $argList += @('--since', $Since) }
        $previous = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        $out = @(& $python.Source @argList 2>$null | ForEach-Object { "$_" })
        if ($LASTEXITCODE -eq 0) { $reportLines = $out }
        $ErrorActionPreference = $previous
    }
}

$tokensLine = $reportLines | Where-Object { $_ -like 'TOTAL *' } | Select-Object -First 1
$gatesLine = $reportLines | Where-Object { $_ -like 'full gates *' } | Select-Object -First 1
$tokens = if ($tokensLine) { ToOneLine $tokensLine ($maxLine - '- retro tokens: '.Length) } else { 'token report unavailable' }
$gates = if ($gatesLine) { ToOneLine $gatesLine ($maxLine - '- retro gates: '.Length) } else { 'token report unavailable' }
$review = if ($Review -and $Review.Trim()) { ToOneLine $Review ($maxLine - '- retro review: '.Length) } else { 'no review findings given' }

$retro = @("- retro tokens: $tokens", "- retro gates: $gates", "- retro review: $review")
$retro | ForEach-Object { Write-Output $_ }

if (-not $Append) { exit 0 }

if (-not (Test-Path -LiteralPath $Ledger -PathType Leaf)) { Write-Output "task-retro: ledger not found: $Ledger"; exit 1 }
$raw = [IO.File]::ReadAllText($Ledger)
$newline = if ($raw.Contains("`r`n")) { "`r`n" } else { "`n" }
$lines = [System.Collections.Generic.List[string]]::new()
$lines.AddRange([string[]]@($raw -split "\r?\n"))

# The LAST entry whose heading mentions the task id (a task can be re-opened and logged again).
$start = -1
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match '^## ' -and $lines[$i].Contains($Task)) { $start = $i }
}
if ($start -lt 0) { Write-Output "task-retro: no ledger entry mentions '$Task'"; exit 1 }
$end = $lines.Count
for ($i = $start + 1; $i -lt $lines.Count; $i++) { if ($lines[$i] -match '^## ') { $end = $i; break } }
$entry = @($lines[$start..($end - 1)])
if (@($entry | Where-Object { $_ -like '- retro tokens:*' }).Count -gt 0) { Write-Output "task-retro: entry '$Task' already has a retro block"; exit 1 }

$at = $end
for ($i = $start + 1; $i -lt $end; $i++) { if ($lines[$i] -match '^- next:') { $at = $i; break } }
if ($at -eq $end) { while ($at -gt $start + 1 -and -not $lines[$at - 1].Trim()) { $at-- } }   # after the last content line, not after the blank gap
$lines.InsertRange($at, [string[]]$retro)
$tmpFile = "$Ledger.retro.tmp"
[IO.File]::WriteAllText($tmpFile, ($lines -join $newline), (New-Object Text.UTF8Encoding($false)))
Move-Item -LiteralPath $tmpFile -Destination $Ledger -Force
exit 0
