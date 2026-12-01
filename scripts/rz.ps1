<#
.SYNOPSIS
  Thin wrapper for the rz CLI (scripts/rz): runs `python -I scripts/rz <args>` and returns its exit code.
.DESCRIPTION
  rz talks to the rz daemon on loopback; see scripts/rz/__main__.py for commands and exit codes
  (0 ok, 1 command failed, 2 usage / config / daemon not running, 3 another daemon holds the lock).
  Tests and dry runs set RZ_DATA, RZ_PORT and RZ_CONFIG to temp values in the same command.
.EXAMPLE
  powershell -NoProfile -File scripts/rz.ps1 status
  powershell -NoProfile -File scripts/rz.ps1 metrics --since 2026-10-01 --state C:\temp\STATO-copy.json
#>
param([Parameter(ValueFromRemainingArguments = $true)][string[]]$RzArgs)
$ErrorActionPreference = 'Stop'
$rzDir = Join-Path $PSScriptRoot 'rz'
if (-not (Test-Path -LiteralPath (Join-Path $rzDir '__main__.py') -PathType Leaf)) {
    [Console]::Error.WriteLine("rz.ps1: scripts/rz/__main__.py not found"); exit 2
}
$py = Get-Command python -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $py) { $py = Get-Command python3 -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1 }
if (-not $py) { [Console]::Error.WriteLine('rz.ps1: python not found on PATH'); exit 2 }
$argv = @('-I', $rzDir)
if ($RzArgs) { $argv += $RzArgs }
& $py.Source @argv
exit $LASTEXITCODE
