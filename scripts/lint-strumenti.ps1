<#
.SYNOPSIS
  Mechanical check of docs/process/STRUMENTI.md (external tools registry, spec 6e). No AI.
.DESCRIPTION
  One table row per tool: nome | tipo | fonte | versione fissata | scope | allowlist | costo di contesto misurato | decisione.
  Rules: all eight fields present; decisione is one of provare|valutare|evitare|adottato; an `adottato` row needs a pinned
  version and an allowlist and a line `- <nome> | <decision> | <date>` under the `## Intake` heading (skill-intake record).
  A version holding only `-` or `n/d` counts as missing; so does an allowlist of an `adottato` row.
  Exit 0 = `STRUMENTI OK`, 1 = `STRUMENTI FAIL` (reasons listed), 2 = file missing.
#>
[CmdletBinding()]
param([string]$Path)
$ErrorActionPreference = 'Stop'
if (-not $Path) { $Path = Join-Path (Split-Path -Parent $PSScriptRoot) 'docs\process\STRUMENTI.md' }
if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { [Console]::Error.WriteLine("lint-strumenti: file not found: $Path"); exit 2 }
$lines = Get-Content -LiteralPath $Path -Encoding UTF8
$errs = New-Object System.Collections.Generic.List[string]
$rows = 0; $intake = @{}; $inIntake = $false; $adopted = @()
function Cells([string]$l) { , @($l.Trim().Trim('|').Split('|') | ForEach-Object { $_.Trim() }) }
function Empty([string]$v) { return ($v -eq '' -or $v -eq '-' -or $v -eq 'n/d') }
foreach ($l in $lines) {
    if ($l -match '^\s*##\s+Intake\b') { $inIntake = $true; continue }
    if ($l -match '^\s*#') { $inIntake = $false; continue }
    if ($inIntake -and $l -match '^\s*-\s+([^|]+?)\s*\|') { $intake[$Matches[1].ToLowerInvariant()] = $true; continue }
    if ($inIntake -or $l -notmatch '^\s*\|') { continue }
    $c = Cells $l
    if ($c[0] -eq 'nome' -or $c[0] -match '^:?-{3,}') { continue }
    $rows++
    $name = $c[0]
    if ($c.Count -ne 8) { $errs.Add("riga '$name': attesi 8 campi, trovati $($c.Count)"); continue }
    if ($name -eq '') { $errs.Add('riga senza nome'); continue }
    $needsPin = $c[7] -eq 'adottato'  # not installed yet (provare/valutare/evitare) may say "non installato"
    if ($c[3] -eq '' -or ($needsPin -and ((Empty $c[3]) -or $c[3] -match 'da fissare|tbd'))) { $errs.Add("'$name': versione fissata mancante") }
    foreach ($i in 1, 2, 4, 6) { if ($c[$i] -eq '') { $errs.Add("'$name': campo vuoto (colonna $($i + 1))") } }
    if ($c[7] -notin 'provare', 'valutare', 'evitare', 'adottato') { $errs.Add("'$name': decisione non valida '$($c[7])'") }
    if ($c[7] -eq 'adottato') {
        if (Empty $c[5]) { $errs.Add("'$name': adottato senza allowlist") }
        $adopted += $name
    }
}
if ($rows -eq 0) { $errs.Add('nessuna riga di strumento nel registro') }
foreach ($a in $adopted) { if (-not $intake.ContainsKey($a.ToLowerInvariant())) { $errs.Add("'$a': adottato senza voce di skill-intake (sezione Intake)") } }
if ($errs.Count -eq 0) { Write-Output 'STRUMENTI OK'; exit 0 }
Write-Output 'STRUMENTI FAIL'; $errs | ForEach-Object { Write-Output "  $_" }; exit 1
