<#
.SYNOPSIS
  Self-test of process v2 stage 7c: scripts/lint-strumenti.ps1 on fixture registries under %TEMP% plus the real registry.
  Prints PASS/FAIL per case and ALL PASS at the end; exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$lint = Join-Path $repo 'scripts\lint-strumenti.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('pv2-strumenti-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:fail = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { Write-Output "PASS $name" } else { Write-Output "FAIL $name :: $detail"; $script:fail++ }
}
function Lint([string]$body) {
    $p = Join-Path $tmp ([guid]::NewGuid().ToString('N') + '.md')
    [IO.File]::WriteAllText($p, $body, $utf8)
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = @(& powershell -NoProfile -File $lint -Path $p 2>$null)
    $code = $LASTEXITCODE
    $ErrorActionPreference = $prev
    [pscustomobject]@{ Code = $code; Text = (($out | ForEach-Object { "$_" }) -join "`n") }
}
$head = "| nome | tipo | fonte | versione fissata | scope | allowlist | costo di contesto misurato | decisione |`n|---|---|---|---|---|---|---|---|`n"
$intake = "`n## Intake`n- alfa | copy-with-attribution | 2026-10-23`n"
try {
    $r = Lint ($head + "| alfa | mcp | x | 1.2.3 | utente | mcp__alfa__read | 800 token | adottato |`n" + $intake)
    Check 'valid registry prints STRUMENTI OK' ($r.Code -eq 0 -and $r.Text -match 'STRUMENTI OK') $r.Text

    $r = Lint ($head + "| alfa | mcp | x |  | utente | - | n/d | provare |`n")
    Check 'row without pinned version fails' ($r.Code -eq 1 -and $r.Text -match 'versione fissata' -and $r.Text -notmatch 'STRUMENTI OK') $r.Text

    $r = Lint ($head + "| alfa | mcp | x | 1.2.3 | utente |  | 800 | adottato |`n" + $intake)
    Check 'adopted row without allowlist fails' ($r.Code -eq 1 -and $r.Text -match 'allowlist') $r.Text

    $r = Lint ($head + "| alfa | mcp | x | 1.2.3 | utente | mcp__alfa__read | 800 | adottato |`n")
    Check 'adopted row without intake entry fails' ($r.Code -eq 1 -and $r.Text -match 'intake') $r.Text

    $r = Lint ($head + "| alfa | mcp | x | 1.2.3 | utente | a | 800 | boh |`n")
    Check 'unknown decision fails' ($r.Code -eq 1 -and $r.Text -match 'decisione') $r.Text

    $r = Lint ($head + "| alfa | mcp | x | 1.2.3 |`n")
    Check 'row with missing fields fails' ($r.Code -eq 1) $r.Text

    $r = Lint "no table here`n"
    Check 'registry without rows fails' ($r.Code -eq 1) $r.Text

    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = @(& powershell -NoProfile -File $lint 2>$null); $code = $LASTEXITCODE
    $ErrorActionPreference = $prev
    Check 'real registry docs/process/STRUMENTI.md is valid' ($code -eq 0 -and (($out -join "`n") -match 'STRUMENTI OK')) ($out -join "`n")
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
if ($script:fail -eq 0) { Write-Output 'ALL PASS'; exit 0 } else { Write-Output "$script:fail FAILED"; exit 1 }
