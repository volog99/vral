<#
.SYNOPSIS
  Caps the line count of the always-loaded instruction files CLAUDE.md (60 lines + 10% = 66) and AGENTS.md (84 + 10% = 92).
  Mode warn (default): over cap prints WARN, exit 0. Mode enforce: over cap exits 1. Prints SIZE OK when both are within cap.
  Exit codes: 0 ok, 1 over cap in enforce mode (or unknown parameter, rejected by PowerShell), 2 bad mode/caps/unreadable input.
#>
[CmdletBinding()]
param(
    [string]$Root = '',
    [string]$Mode = 'warn',
    [string]$ClaudeCap = '66',
    [string]$AgentsCap = '92'
)
$ErrorActionPreference = 'Stop'
$cc = 0; $ac = 0
if (-not [int]::TryParse($ClaudeCap, [ref]$cc) -or -not [int]::TryParse($AgentsCap, [ref]$ac)) { Write-Output 'lint-docs-size: caps must be integers'; exit 2 }
if ($Root -eq '') { $Root = Split-Path $PSScriptRoot -Parent }
if ($Mode -ne 'warn' -and $Mode -ne 'enforce') { Write-Output "lint-docs-size: -Mode must be warn or enforce, got '$Mode'"; exit 2 }

$over = @()
foreach ($e in @(@('CLAUDE.md', $cc), @('AGENTS.md', $ac))) {
    $path = Join-Path $Root $e[0]
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { Write-Output "lint-docs-size: cannot read $($e[0])"; exit 2 }
    try { $n = @([IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8)).Count }
    catch { Write-Output "lint-docs-size: cannot read $($e[0]) ($($_.Exception.GetType().Name))"; exit 2 }
    if ($n -gt $e[1]) { $over += ("{0} has {1} lines, cap {2}" -f $e[0], $n, $e[1]) }
}
if ($over.Count -eq 0) { Write-Output 'SIZE OK'; exit 0 }
foreach ($o in $over) { Write-Output ("{0} {1}" -f $(if ($Mode -eq 'enforce') { 'FAIL' } else { 'WARN' }), $o) }
if ($Mode -eq 'enforce') { exit 1 }
exit 0
