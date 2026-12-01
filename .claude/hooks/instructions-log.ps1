# InstructionsLoaded hook (SETTINGS2, BESTPRACT1 row 26): logs which .claude/rules files Claude Code loads, so we can
# prove the path-scoped rules really load (load_reason path_glob_match) for subagents and cloud runs.
# One TSV line per rules load: time, load_reason, memory_type, agent_type ('-' in the main session), path from
# '.claude/rules/' on (forward slashes). Other instruction files (CLAUDE.md, includes) are not logged. Never file text.
# A pure logger: it NEVER blocks. Every input, argument or I/O problem ends in exit 0 (fail open is fine here).
# Log: -LogFile, else env RYZHUK_INSTRUCTIONS_LOG, else <OS temp dir>/ryzhuk-instructions-loaded.log (never the repo tree).
# Self-test: instructions-log.selftest.ps1.
param(
    [string]$LogFile = '',
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest
)
$ErrorActionPreference = 'Stop'
trap { exit 0 }

function Get-Cell($value, [int]$max) {
    if ($value -isnot [string] -or $value -eq '') { return '-' }
    $s = [regex]::Replace($value, '[\x00-\x1F\x7F]', '_')
    if ($s.Length -gt $max) { $s = $s.Substring(0, $max) }
    return $s
}

try {
    . (Join-Path $PSScriptRoot 'lib/common.ps1')
    if (-not $LogFile) { $LogFile = $env:RYZHUK_INSTRUCTIONS_LOG }
    if (-not $LogFile) { $LogFile = Join-Path ([IO.Path]::GetTempPath()) 'ryzhuk-instructions-loaded.log' }

    $payload = Read-HookPayload -MaxBytes 1MB
    if ($payload -isnot [pscustomobject]) { exit 0 }
    $path = $payload.file_path
    if ($path -isnot [string] -or $path -eq '') { exit 0 }
    $norm = $path.Replace('\', '/')
    $at = $norm.IndexOf('/.claude/rules/', [StringComparison]::OrdinalIgnoreCase)
    if ($at -lt 0) {
        if ($norm.StartsWith('.claude/rules/', [StringComparison]::OrdinalIgnoreCase)) { $at = -1 } else { exit 0 }
    }
    $rel = $norm.Substring($at + 1)

    Write-HookLog -File $LogFile -Fields @(
        (Get-Cell $payload.load_reason 40),
        (Get-Cell $payload.memory_type 20),
        (Get-Cell $payload.agent_type 60),
        (Get-Cell $rel 200))
}
catch { }
exit 0
