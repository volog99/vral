<#
.SYNOPSIS
  Dot-sourced by scripts/verify.ps1: per-branch count of full gates, kept next to the gated-trees file
  (<git-common-dir>/ryzhuk-gate-counts, lines "<branch><TAB><count>"). Never run on its own.
#>

function Get-GateBranch([string]$root) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $name = @(& git -C $root rev-parse --abbrev-ref HEAD 2>$null)[0]
        if ($LASTEXITCODE -ne 0 -or -not $name) { return 'HEAD' }
        return "$name".Trim()
    }
    finally { $ErrorActionPreference = $previous }
}

function Read-GateCounts([string]$countsFile) {
    $map = @{}
    if (-not $countsFile -or -not (Test-Path $countsFile)) { return $map }
    foreach ($line in Get-Content $countsFile) {
        $parts = "$line" -split "`t"
        $n = 0
        if ($parts.Count -eq 2 -and $parts[0] -and [int]::TryParse($parts[1], [ref]$n) -and $n -ge 0) { $map[$parts[0]] = $n }
    }
    return $map
}

function Get-GateCount([string]$countsFile, [string]$branch) {
    $map = Read-GateCounts $countsFile
    if ($map.ContainsKey($branch)) { return [int]$map[$branch] }
    return 0
}

# Records one more full gate for the branch and returns the new count. Best effort: a write failure returns the old count + 1.
function Add-GateCount([string]$countsFile, [string]$branch) {
    $map = Read-GateCounts $countsFile
    $next = 1
    if ($map.ContainsKey($branch)) { $next = [int]$map[$branch] + 1 }
    $map[$branch] = $next
    try {
        $lines = @($map.Keys | Sort-Object | ForEach-Object { "$_`t$($map[$_])" })
        Set-Content -Path $countsFile -Value $lines -Encoding ascii
    }
    catch { }
    return $next
}
