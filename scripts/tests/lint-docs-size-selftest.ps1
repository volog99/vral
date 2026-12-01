<#
.SYNOPSIS
  Self-test of scripts/lint-docs-size.ps1 on a throwaway %TEMP% dir (cap OK, warn over cap, enforce over cap, bad usage,
  missing file, real AGENTS.md rule). Prints PASS/FAIL per case, ALL PASS and exit 0 when green.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$target = Join-Path (Split-Path $PSScriptRoot -Parent) 'lint-docs-size.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-lint-docs-size-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)
$hostExe = $null
foreach ($c in @((Join-Path $PSHOME 'powershell.exe'), (Join-Path $PSHOME 'pwsh.exe'), (Join-Path $PSHOME 'pwsh'))) {
    if (-not $hostExe -and (Test-Path -LiteralPath $c)) { $hostExe = $c }
}
if (-not $hostExe) { Write-Output 'FAIL no PowerShell host found'; exit 1 }

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& $hostExe -NoProfile -File $target @a 2>&1 | ForEach-Object { "$_" }); $code = $LASTEXITCODE }
    finally { $ErrorActionPreference = $p }
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n") }
}
function Doc([string]$name, [int]$n) {
    [IO.File]::WriteAllText((Join-Path $tmp $name), ((1..$n | ForEach-Object { "line $_" }) -join "`n") + "`n", $utf8)
}

try {
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    Doc 'CLAUDE.md' 10; Doc 'AGENTS.md' 10
    $r = Run @('-Root', $tmp, '-ClaudeCap', '12', '-AgentsCap', '12')
    Check 'within cap prints SIZE OK exit 0' ($r.Code -eq 0 -and $r.Text -match 'SIZE OK') $r.Text

    Doc 'CLAUDE.md' 20
    $r = Run @('-Root', $tmp, '-ClaudeCap', '12', '-AgentsCap', '12')
    Check 'warn mode over cap prints WARN exit 0' ($r.Code -eq 0 -and $r.Text -match 'WARN' -and $r.Text -notmatch 'SIZE OK') $r.Text
    $r = Run @('-Root', $tmp, '-ClaudeCap', '12', '-AgentsCap', '12', '-Mode', 'enforce')
    Check 'enforce mode over cap exits 1' ($r.Code -eq 1 -and $r.Text -match 'CLAUDE.md') $r.Text

    # AGENTS.md over its own cap, CLAUDE.md within its cap; distinct caps (12 and 30) catch a cap mix-up
    Doc 'CLAUDE.md' 10; Doc 'AGENTS.md' 20
    $r = Run @('-Root', $tmp, '-ClaudeCap', '12', '-AgentsCap', '30')
    Check 'AGENTS.md 20 lines within its cap 30 prints SIZE OK (no cap mix-up)' ($r.Code -eq 0 -and $r.Text -match 'SIZE OK') $r.Text
    Doc 'AGENTS.md' 40
    $r = Run @('-Root', $tmp, '-ClaudeCap', '12', '-AgentsCap', '30')
    Check 'warn mode AGENTS.md over cap prints WARN exit 0' ($r.Code -eq 0 -and $r.Text -match 'WARN AGENTS.md' -and $r.Text -notmatch 'CLAUDE.md has' -and $r.Text -notmatch 'SIZE OK') $r.Text
    $r = Run @('-Root', $tmp, '-ClaudeCap', '12', '-AgentsCap', '30', '-Mode', 'enforce')
    Check 'enforce mode AGENTS.md over cap exits 1' ($r.Code -eq 1 -and $r.Text -match 'FAIL AGENTS.md' -and $r.Text -notmatch 'CLAUDE.md has') $r.Text
    Doc 'CLAUDE.md' 10; Doc 'AGENTS.md' 10

    # existing but unreadable CLAUDE.md (exclusively locked during the call) must exit 2 with a one-line reason
    $lock = New-Object IO.FileStream((Join-Path $tmp 'CLAUDE.md'), [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    try { $r = Run @('-Root', $tmp, '-ClaudeCap', '12', '-AgentsCap', '12') }
    finally { $lock.Dispose() }
    Check 'unreadable existing file exits 2 with reason' ($r.Code -eq 2 -and $r.Text -match 'lint-docs-size: cannot read CLAUDE.md' -and $r.Text -notmatch 'SIZE OK') $r.Text
    # same for AGENTS.md
    $lock = New-Object IO.FileStream((Join-Path $tmp 'AGENTS.md'), [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    try { $r = Run @('-Root', $tmp, '-ClaudeCap', '12', '-AgentsCap', '12') }
    finally { $lock.Dispose() }
    Check 'unreadable existing AGENTS.md exits 2 with reason' ($r.Code -eq 2 -and $r.Text -match 'lint-docs-size: cannot read AGENTS.md' -and $r.Text -notmatch 'SIZE OK') $r.Text

    $r = Run @('-Root', $tmp, '-Mode', 'bogus')
    Check 'bad mode exits 2' ($r.Code -eq 2) $r.Text
    $r = Run @('-Root', $tmp, '-Modee', 'enforce')
    Check 'unknown parameter is rejected, not ignored' ($r.Code -ne 0 -and $r.Text -notmatch 'SIZE OK') $r.Text
    $r = Run @('-Root', $tmp, '-ClaudeCap', 'abc')
    Check 'non-integer cap exits 2' ($r.Code -eq 2) $r.Text
    $r = Run @('-Root', (Join-Path $tmp 'nope'))
    Check 'missing file exits 2 (fail closed)' ($r.Code -eq 2) $r.Text

    $r = Run @('-Root', $repo, '-Mode', 'enforce')
    Check 'real CLAUDE.md and AGENTS.md within cap' ($r.Code -eq 0 -and $r.Text -match 'SIZE OK') $r.Text
    $ag = [IO.File]::ReadAllText((Join-Path $repo 'AGENTS.md'))
    Check 'AGENTS.md has the verification-and-removal rule' ($ag -match 'declare how it is verified and when it is removed')
}
finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force }
}
if ($script:fails -eq 0) { Write-Output 'ALL PASS'; exit 0 }
Write-Output "FAILED $($script:fails)"; exit 1
