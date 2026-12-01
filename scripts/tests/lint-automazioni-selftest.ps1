<#
.SYNOPSIS
  Self-test of scripts/lint-automazioni.ps1 on fixtures under %TEMP% (the repo is only read).
  Cases: real registry OK; a command without entry fails; a panel without a row for the entries fails; a destructive entry
  armata without consent fails; with consent it passes. Prints PASS/FAIL per case and ALL PASS; exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$lint = Join-Path $repo 'scripts\lint-automazioni.ps1'
$realReg = Join-Path $repo 'scripts\rz\automazioni.toml'
$realPage = Join-Path $repo 'scripts\rz\panel\index.html'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('lint-auto-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:fail = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { Write-Output "PASS $name" } else { Write-Output "FAIL $name :: $detail"; $script:fail++ }
}
function Lint([string[]]$a) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = @(& powershell -NoProfile -File $lint @a 2>$null)
    $code = $LASTEXITCODE
    $ErrorActionPreference = $prev
    [pscustomobject]@{ Code = $code; Text = (($out | ForEach-Object { "$_" }) -join "`n") }
}
try {
    $reg = [IO.File]::ReadAllText($realReg, $utf8)
    $r = Lint @()
    Check 'real registry prints AUTOMAZIONI OK' ($r.Code -eq 0 -and $r.Text -match 'AUTOMAZIONI OK') $r.Text

    # a command without entry: drop every entry whose comando starts with "rz telegram"
    $blocks = [regex]::Split($reg, '(?m)^(?=\[\[automazione\]\])')
    $kept = $blocks | Where-Object { $_ -notmatch 'comando = "rz telegram' }
    $p1 = Join-Path $tmp 'no-telegram.toml'
    [IO.File]::WriteAllText($p1, ($kept -join ''), $utf8)
    $r = Lint @('-Registry', $p1)
    Check 'command without registry entry fails' ($r.Code -eq 1 -and $r.Text -match 'telegram') $r.Text

    # a registry whose panel has no Automazioni row table
    $page = [IO.File]::ReadAllText($realPage, $utf8).Replace('id="t-auto"', 'id="t-altro"')
    $p2 = Join-Path $tmp 'index.html'
    [IO.File]::WriteAllText($p2, $page, $utf8)
    $r = Lint @('-Panel', $p2)
    Check 'panel without Automazioni rows fails' ($r.Code -eq 1 -and $r.Text -match 't-auto') $r.Text

    # destructive armed without consent
    $armed = $reg + "`n[[automazione]]`nid = `"rovina`"`ndescrizione = `"x`"`nmodulo = `"t`"`ncomando = `"rz kill`"`nlivello = 4`nmodalita = `"armata`"`nfrequenza = `"manuale`"`ninvolucro = false`ndistruttiva = true`n"
    $p3 = Join-Path $tmp 'armed.toml'
    [IO.File]::WriteAllText($p3, $armed, $utf8)
    $r = Lint @('-Registry', $p3)
    Check 'destructive armed without consent fails' ($r.Code -eq 1 -and $r.Text -match 'consenso') $r.Text
    $p4 = Join-Path $tmp 'armed-ok.toml'
    [IO.File]::WriteAllText($p4, ($armed + "consenso = `"2026-10-23 proprietario`"`n"), $utf8)
    $r = Lint @('-Registry', $p4)
    Check 'destructive armed with recorded consent passes' ($r.Code -eq 0 -and $r.Text -match 'AUTOMAZIONI OK') $r.Text
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
if ($script:fail -eq 0) { Write-Output 'ALL PASS'; exit 0 } else { Write-Output "$script:fail FAILED"; exit 1 }
