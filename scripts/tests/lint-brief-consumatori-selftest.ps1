<#
.SYNOPSIS
  Self-test of the `Consumatori` field of scripts/lint-brief.ps1 (PROC1127E): mandatory for Tipo src|sicurezza, optional for
  Tipo normale, never empty or duplicated. Fixtures live under %TEMP% only; prints PASS/FAIL per case, exit 1 on any FAIL.
.EXAMPLE
  powershell -NoProfile -File scripts/tests/lint-brief-consumatori-selftest.ps1
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$lint = Join-Path $repo 'scripts/lint-brief.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('lint-consumatori-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:fail = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { Write-Output "PASS $name" }
    else {
        $d = ($detail -replace '[\r\n]+', ' | ')
        if ($d.Length -gt 400) { $d = $d.Substring(0, 400) }
        Write-Output "FAIL $name :: $d"; $script:fail++
    }
}
function Lint([string]$name, [string]$text) {
    $p = Join-Path $tmp "$name.md"
    [IO.File]::WriteAllText($p, $text, $utf8)
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = @(& powershell -NoProfile -File $lint -Path $p 2>$null)
    $code = $LASTEXITCODE
    $ErrorActionPreference = $prev
    $lines = @($out | ForEach-Object { "$_" } | Where-Object { $_ -ne '' })
    [pscustomobject]@{ Code = $code; Lines = $lines; Text = ($lines -join "`n") }
}
$missingMsg = '- missing Consumatori field (Tipo src/sicurezza: for every new type, route, table, flag or counter, who reads it and where; TrustRouteTable row per new route; or "nessuno: <why>")'
$base = @'
Task: X1
Worktree: C:\work\wt
Agente: implementatore-pannello-script. Rule files to read: powershell-script
Obiettivo: add a demo script that prints the date.
File:
scripts/demo.ps1:1-40
Criteri:
1. Given no argument, when run, then it prints the date (test demo-default).
ErroriNoti:
- nessuna
Tetti: letture 30, turni 60, diff 500 righe
Stop: the self-test is green or the cap is reached.
Verifica: powershell -NoProfile -File scripts/tests/demo-selftest.ps1
CONSUMATORI_LINE
Tipo: TIPO
'@
function Brief([string]$tipo, [string]$cons) { $base.Replace('CONSUMATORI_LINE', $cons).Replace('Tipo: TIPO', "Tipo: $tipo") }
$filled = 'Consumatori: the new flag is read by panel.js:renderX; the new route has a TrustRouteTable row.'

try {
    foreach ($t in 'src', 'sicurezza') {
        $r = Lint "no-$t" (Brief $t '')
        Check "Tipo $t without Consumatori -> BRIEF FAIL with exact message" ($r.Code -eq 1 -and $r.Lines -contains 'BRIEF FAIL' -and $r.Lines -ccontains $missingMsg) $r.Text
        $r = Lint "empty-$t" (Brief $t 'Consumatori:')
        Check "Tipo $t empty Consumatori -> 'Consumatori is empty'" ($r.Code -eq 1 -and $r.Lines -contains '- Consumatori is empty') $r.Text
        $r = Lint "dup-$t" (Brief $t "$filled`nConsumatori: again")
        Check "Tipo $t duplicate Consumatori -> duplicate" ($r.Code -eq 1 -and $r.Text -match '(?i)duplicate Consumatori') $r.Text
        $r = Lint "ok-$t" (Brief $t $filled)
        Check "Tipo $t with Consumatori -> BRIEF OK" ($r.Code -eq 0 -and $r.Lines -contains 'BRIEF OK') $r.Text
        $r = Lint "none-$t" (Brief $t 'Consumatori: nessuno: no new type, route, table, flag or counter.')
        Check "Tipo $t with 'nessuno: why' -> BRIEF OK" ($r.Code -eq 0 -and $r.Lines -contains 'BRIEF OK') $r.Text
    }
    $r = Lint 'normale-none' (Brief 'normale' '')
    Check 'Tipo normale without Consumatori -> BRIEF OK' ($r.Code -eq 0 -and $r.Lines -contains 'BRIEF OK') $r.Text
    $r = Lint 'normale-dup' (Brief 'normale' "$filled`nConsumatori: again")
    Check 'Tipo normale duplicate Consumatori -> still duplicate' ($r.Code -eq 1 -and $r.Text -match '(?i)duplicate Consumatori') $r.Text
    $r = Lint 'heading-form' (Brief 'src' "## Consumatori`nthe flag is read by panel.js")
    Check 'Tipo src with "## Consumatori" heading form -> BRIEF OK' ($r.Code -eq 0 -and $r.Lines -contains 'BRIEF OK') $r.Text
    $r = Lint 'bad-tipo' (Brief 'urgente' '')
    Check 'unknown Tipo -> Tipo message, no Consumatori message' ($r.Code -eq 1 -and $r.Text -match 'Tipo must be' -and $r.Text -notmatch 'Consumatori') $r.Text
    $r = Lint 'src-upper' (Brief 'src' $filled)
    Check 'Consumatori body does not swallow the Tipo line' ($r.Code -eq 0) $r.Text
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fail -gt 0) { Write-Output "FAILED: $($script:fail)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
