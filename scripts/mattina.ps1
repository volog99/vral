#Requires -PSEdition Desktop
<#
.SYNOPSIS
  Morning queue: things an unattended run could not resolve, parked for the owner. No AI, zero tokens.

.DESCRIPTION
  powershell -NoProfile -File scripts/mattina.ps1                     list open items (default)
  powershell -NoProfile -File scripts/mattina.ps1 -Run                run every open 'esecuzione' item in order; stop at the first failure
  powershell -NoProfile -File scripts/mattina.ps1 -Done <id>          mark an item done (used for 'decisione' items after the owner decided)
  powershell -NoProfile -File scripts/mattina.ps1 -Add -Id X -Title T -Why W [-Kind esecuzione|decisione] [-Script rel/path.ps1] [-ScriptArgs 'a|b']
  -File <path>  registry (default docs/process/MATTINA.json); -Root <dir> repo root that scripts must stay inside (default: this repo).
  Items: id, kind, title, why, script, args[], status (aperta|fatta), added, done.
  Kind 'esecuzione' carries a repo-relative .ps1 and its arguments (run as powershell -NoProfile -File <script> <args>, never a command
  string); kind 'decisione' needs the owner's choice and lists the exact command per option in 'why'. -ScriptArgs is split on '|'.
  Output is capped (last 15 lines of a failing run).
  exit 0  nothing open, or every run item succeeded (or list/add/done ok)
  exit 1  an item failed, or an unknown/duplicate id
  exit 2  usage, unreadable registry, or a script outside the root
#>
param(
    [string]$File = 'docs/process/MATTINA.json',
    [string]$Root = '',
    [switch]$Run,
    [switch]$Add,
    [string]$Done = '',
    [string]$Id = '',
    [string]$Title = '',
    [string]$Why = '',
    [string]$Script = '',
    [string]$ScriptArgs = '',
    [ValidateSet('esecuzione', 'decisione')][string]$Kind = 'esecuzione'
)
$ErrorActionPreference = 'Stop'
$enc = New-Object System.Text.UTF8Encoding($false)
if ($Root -eq '') { $Root = Split-Path -Parent $PSScriptRoot }
$Root = [IO.Path]::GetFullPath($Root).TrimEnd('\')

function Resolve-InRoot([string]$rel) {
    if ($rel -notmatch '\A[A-Za-z0-9._][A-Za-z0-9._/\\ -]{0,199}\.ps1\z') { return $null }
    $full = [IO.Path]::GetFullPath((Join-Path $Root $rel))
    if (-not $full.StartsWith($Root + '\', [StringComparison]::OrdinalIgnoreCase)) { return $null }
    return $full
}
function Read-Items {
    if (-not (Test-Path -LiteralPath $File)) { return @() }
    $raw = [IO.File]::ReadAllText($File, $enc)
    if ([string]::IsNullOrWhiteSpace($raw)) { return @() }
    try { $parsed = $raw | ConvertFrom-Json } catch { Write-Output "MATTINA ERROR unreadable registry $File"; exit 2 }
    $parsed | ForEach-Object { $_ }
}
function Save-Items($items) {
    $dir = Split-Path -Parent $File
    if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force $dir | Out-Null }
    [IO.File]::WriteAllText($File, (ConvertTo-Json -InputObject @($items) -Depth 4), $enc)
}

$items = @(Read-Items)

if ($Add) {
    if ($Id -notmatch '\A[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z' -or $Title -eq '' -or $Why -eq '' -or $Title.Length -gt 200 -or $Why.Length -gt 2000) {
        Write-Output 'MATTINA usage: -Add -Id X -Title T(<=200) -Why W(<=2000) [-Kind ...] [-Script rel.ps1 -ScriptArgs a|b]'; exit 2
    }
    $argv = @()
    if ($Kind -eq 'esecuzione') {
        if ($Script -eq '' -or -not (Resolve-InRoot $Script)) { Write-Output 'MATTINA usage: kind esecuzione needs -Script, a .ps1 path inside the repo'; exit 2 }
        if ($ScriptArgs -ne '') { $argv = @($ScriptArgs -split '\|') }
    }
    if ($items | Where-Object { $_.id -eq $Id }) { Write-Output "MATTINA REFUSED duplicate id $Id"; exit 1 }
    $items += [pscustomobject]@{ id = $Id; kind = $Kind; title = $Title; why = $Why; script = $Script; args = $argv; status = 'aperta'; added = (Get-Date).ToString('s'); done = $null }
    Save-Items $items
    Write-Output "MATTINA ADDED $Id ($Kind)"
    exit 0
}

if ($Done -ne '') {
    $it = $items | Where-Object { $_.id -eq $Done }
    if (-not $it) { Write-Output "MATTINA REFUSED unknown id $Done"; exit 1 }
    $it.status = 'fatta'; $it.done = (Get-Date).ToString('s')
    Save-Items $items
    Write-Output "MATTINA DONE $Done"
    exit 0
}

$open = @($items | Where-Object { $_.status -eq 'aperta' })
if ($open.Count -eq 0) { Write-Output 'MATTINA OK nothing open'; exit 0 }

if (-not $Run) {
    Write-Output "MATTINA $($open.Count) open"
    foreach ($o in $open) {
        Write-Output "- [$($o.kind)] $($o.id): $($o.title)"
        Write-Output "    $($o.why)"
        if ($o.script) { Write-Output "    run: $($o.script) $(@($o.args) -join ' ')" }
    }
    Write-Output 'Run the ready ones: powershell -NoProfile -File scripts/mattina.ps1 -Run'
    exit 0
}

$failed = 0
foreach ($o in $open) {
    if ($o.kind -ne 'esecuzione') { Write-Output "SKIP $($o.id) needs your decision (see list)"; continue }
    $full = Resolve-InRoot ([string]$o.script)
    if (-not $full -or -not (Test-Path -LiteralPath $full)) { Write-Output "FAIL $($o.id) script missing or outside the repo: $($o.script)"; $failed = 2; break }
    Write-Output "RUN $($o.id): $($o.title)"
    $argv = @($o.args | Where-Object { $null -ne $_ })
    $ErrorActionPreference = 'Continue'
    $out = & powershell -NoProfile -File $full @argv 2>&1 | ForEach-Object { "$_" }
    $code = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($code -eq 0) {
        $o.status = 'fatta'; $o.done = (Get-Date).ToString('s'); Save-Items $items
        Write-Output "OK  $($o.id)"
    } else {
        Write-Output "FAIL $($o.id) exit $code"
        @($out) | Select-Object -Last 15 | ForEach-Object { Write-Output "    $_" }
        $failed = 1; break
    }
}
exit $failed
