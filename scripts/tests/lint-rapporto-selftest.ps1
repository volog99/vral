<#
.SYNOPSIS
  Self-test of scripts/lint-rapporto.ps1 on fixtures plus generated cases under a throwaway %TEMP% dir.
  Prints PASS/FAIL per case, exits 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$target = Join-Path $scripts 'lint-rapporto.ps1'
$fx = Join-Path $PSScriptRoot 'fixtures'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-lint-rapporto-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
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

try {
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    $valid = Join-Path $fx 'rapporto-valid.md'
    $invalid = Join-Path $fx 'rapporto-invalid.md'

    $r = Run @('-Path', $valid)
    Check 'valid_fixture_report_ok_exit_0' ($r.Code -eq 0 -and $r.Text -eq 'REPORT OK') "code $($r.Code): $($r.Text)"
    $r = Run @('-Path', $valid, '-Enforce', 'all')
    Check 'valid_fixture_enforce_ok' ($r.Code -eq 0 -and $r.Text -eq 'REPORT OK') "code $($r.Code): $($r.Text)"

    $r = Run @('-Path', $invalid)
    Check 'invalid_warn_mode_exit_0' ($r.Code -eq 0 -and $r.Text -match 'WARN R01' -and $r.Text -match 'WARN R04' -and $r.Text -match 'WARN R02' -and $r.Text -match 'WARN R03' -and $r.Text -match 'REPORT WARN') "code $($r.Code): $($r.Text)"
    $r = Run @('-Path', $invalid, '-Enforce', 'all')
    Check 'invalid_enforce_mode_exit_1' ($r.Code -eq 1 -and $r.Text -match 'FAIL R01' -and $r.Text -match 'FAIL R04' -and $r.Text -match 'REPORT FAIL') "code $($r.Code): $($r.Text)"
    $r = Run @('-Path', $invalid, '-Enforce', 'R04')
    Check 'per_rule_mode_only_listed_rule_fails' ($r.Code -eq 1 -and $r.Text -match 'FAIL R04' -and $r.Text -match 'WARN R01') "code $($r.Code): $($r.Text)"

    # missing non verificato only
    $p1 = Join-Path $tmp 'no-nv.md'
    [IO.File]::WriteAllText($p1, "verdict: APPROVE`ncriterio 1: MET t1`n", $utf8)
    $r = Run @('-Path', $p1, '-Enforce', 'all')
    Check 'missing_non_verificato_fails' ($r.Code -eq 1 -and $r.Text -match 'FAIL R04') "code $($r.Code): $($r.Text)"

    # APPROVE with blocking finding, CRLF, BOM, non-ASCII
    $cit = 'citt' + [char]0xE0
    $p2 = Join-Path $tmp ($cit + '.md')
    [IO.File]::WriteAllText($p2, "verdict: APPROVE`r`nfinding: high | a.ps1:3 | blocking yes | $cit`r`nnon verificato: nulla`r`n", (New-Object System.Text.UTF8Encoding($true)))
    $r = Run @('-Path', $p2, '-Enforce', 'all')
    Check 'approve_with_blocking_finding_fails_crlf_bom_nonascii' ($r.Code -eq 1 -and $r.Text -match 'FAIL R05') "code $($r.Code): $($r.Text)"

    # hostile: duplicate verdict, oversize, empty file, NUL
    $p3 = Join-Path $tmp 'dup.md'
    [IO.File]::WriteAllText($p3, "verdict: FIX`nverdict: BLOCK`nnon verificato: x`n", $utf8)
    $r = Run @('-Path', $p3, '-Enforce', 'all')
    Check 'duplicate_verdict_fails' ($r.Code -eq 1 -and $r.Text -match 'more than one') "code $($r.Code): $($r.Text)"
    $p4 = Join-Path $tmp 'big.md'
    [IO.File]::WriteAllText($p4, ("verdict: FIX`nnon verificato: " + ('x' * 200000) + "`n" + ("x`n" * 20)), $utf8)
    $r = Run @('-Path', $p4, '-Enforce', 'all')
    Check 'oversize_report_fails_line_cap' ($r.Code -eq 1 -and $r.Text -match 'FAIL R06') "code $($r.Code): $($r.Text)"
    $p5 = Join-Path $tmp 'empty.md'
    [IO.File]::WriteAllText($p5, '', $utf8)
    $r = Run @('-Path', $p5, '-Enforce', 'all')
    Check 'empty_file_fails_closed' ($r.Code -eq 1 -and $r.Text -match 'FAIL R01') "code $($r.Code): $($r.Text)"
    $p6 = Join-Path $tmp 'nulbyte.md'
    [IO.File]::WriteAllText($p6, ("verdict: FIX" + [char]0 + "`nnon verificato: x`n"), $utf8)
    $r = Run @('-Path', $p6, '-Enforce', 'all')
    Check 'nul_in_verdict_fails' ($r.Code -eq 1 -and $r.Text -match 'FAIL R01') "code $($r.Code): $($r.Text)"

    $p7 = Join-Path $tmp 'textblock.md'
    [IO.File]::WriteAllText($p7, "verdict: APPROVE`nfinding: low | a.ps1:3 | blocking no | note says blocking yes here`nnon verificato: nulla`n", $utf8)
    $r = Run @('-Path', $p7, '-Enforce', 'all')
    Check 'blocking_text_in_description_is_not_blocking' ($r.Code -eq 0 -and $r.Text -eq 'REPORT OK') "code $($r.Code): $($r.Text)"
    $r = Run @('-Path', $invalid, '-Enforce', 'R02,R03')
    Check 'enforce_r02_r03_fail' ($r.Code -eq 1 -and $r.Text -match 'FAIL R02' -and $r.Text -match 'FAIL R03') "code $($r.Code): $($r.Text)"

    $p8 = Join-Path $tmp 'nearmiss.md'
    [IO.File]::WriteAllText($p8, "verdict: APPROVE`nfinding: high | a.ps1 | Blocking yes | x`n- verdict: BLOCK`nnon verificato: nulla`n", $utf8)
    $r = Run @('-Path', $p8, '-Enforce', 'R05,R01')
    Check 'nearmiss_blocking_and_markdown_verdict_not_hidden' ($r.Code -eq 1 -and $r.Text -match 'FAIL R05' -and $r.Text -match 'more than one') "code $($r.Code): $($r.Text)"
    $p9 = Join-Path $tmp 'esc.md'
    [IO.File]::WriteAllText($p9, ("verdict: " + [char]27 + "[2KREPORT OK" + ('y' * 500) + "`nnon verificato: x`n"), $utf8)
    $r = Run @('-Path', $p9)
    Check 'echoed_verdict_is_sanitised_and_capped' ($r.Text -notmatch [char]27 -and $r.Text.Length -lt 400) "len $($r.Text.Length)"

    $p10 = Join-Path $tmp 'bold.md'
    [IO.File]::WriteAllText($p10, "**verdict:** APPROVE`n- **non verificato:** nulla`n", $utf8)
    $r = Run @('-Path', $p10)
    Check 'bold_key_is_normalised_no_r01_warning' ($r.Code -eq 0 -and $r.Text -eq 'REPORT OK') "code $($r.Code): $($r.Text)"

    # usage
    # an empty string argument is dropped by -File before the script runs, so the linter can only own the no -Path case
    $r = Run @()
    Check 'empty_path_exit_2' ($r.Code -eq 2) "code $($r.Code): $($r.Text)"
    $r = Run @('-Path', (Join-Path $tmp 'missing.md'))
    Check 'missing_file_exit_2' ($r.Code -eq 2) "code $($r.Code): $($r.Text)"
    $r = Run @('-Path', $valid, '-Enforce', 'R99')
    Check 'unknown_rule_exit_2' ($r.Code -eq 2) "code $($r.Code): $($r.Text)"
    $r = Run @('-Path', $tmp)
    Check 'directory_path_exit_2' ($r.Code -eq 2) "code $($r.Code): $($r.Text)"
}
finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($script:fails -gt 0) { Write-Output "lint-rapporto selftest: $($script:fails) FAIL"; exit 1 }
Write-Output 'ALL PASS'
exit 0
