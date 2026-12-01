<#
.SYNOPSIS
  Self-test of CMX4: scripts/lessons-add.ps1 records owner + expiry as trailing fields, old lines still parse,
  defaults print WARN; RECURRING-FINDINGS.md has the three new classes. Fixtures live under %TEMP% only.
  Prints PASS/FAIL per case, "ALL PASS" / exit 0, or "FAILED n" / exit 1.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$la = Join-Path $repo 'scripts/lessons-add.ps1'
$script:fails = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& powershell -NoProfile -File $la @a 2>&1 | ForEach-Object { "$_" }); return @{ Code = $LASTEXITCODE; Text = ($o -join "`n") } }
    finally { $ErrorActionPreference = $p }
}
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-cmx4-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    $lz = Join-Path $tmp 'LEZIONI.md'
    [IO.File]::WriteAllText($lz, "# Lessons`n- 2026-10-20 | script | old cause | old rule`n", (New-Object Text.UTF8Encoding($false)))
    $r = Run @('-Area', 'script', '-Cause', 'c1', '-Rule', 'r1', '-Path', $lz, '-Date', '2026-10-26', '-Owner', 'volo', '-Expires', '2027-04-26')
    $t = [IO.File]::ReadAllText($lz)
    Check 'owner+expires: one line with both fields appended' ($r.Code -eq 0 -and $t.Contains("- 2026-10-26 | script | c1 | r1 | owner: volo | scade: 2027-04-26`n") -and $r.Text -notmatch 'WARN') $r.Text
    Check 'old line kept and still matches the make-brief prefix regex' ($t.Contains("- 2026-10-20 | script | old cause | old rule`n") -and @($t -split "`n" | Where-Object { $_ -match '^- \d{4}-\d{2}-\d{2} \| (?<a>[^|]+?) \| ' }).Count -eq 2)
    $r = Run @('-Area', 'script', '-Cause', 'C1', '-Rule', 'R1', '-Path', $lz, '-Owner', 'other', '-Expires', '2030-01-01')
    Check 'duplicate detected against an extended line' ($r.Code -eq 0 -and $r.Text -match 'DUPLICATE')
    $r = Run @('-Area', 'script', '-Cause', 'old cause', '-Rule', 'old rule', '-Path', $lz)
    Check 'duplicate detected against an old 4-field line' ($r.Code -eq 0 -and $r.Text -match 'DUPLICATE')
    $r = Run @('-Area', 'script', '-Cause', 'c2', '-Rule', 'r2', '-Path', $lz, '-Date', '2026-10-26')
    $t = [IO.File]::ReadAllText($lz)
    Check 'defaults: still works, WARN printed, owner unassigned, +180 days' ($r.Code -eq 0 -and $r.Text -match 'WARN' -and $t.Contains('| c2 | r2 | owner: unassigned | scade: 2027-04-24')) $r.Text
    $r = Run @('-Area', 'script', '-Cause', 'c3', '-Rule', 'r3', '-Path', $lz, '-Expires', '2026-02-30', '-Owner', 'x')
    Check 'bad expiry date exit 2' ($r.Code -eq 2) $r.Text
    $r = Run @('-Area', 'script', '-Cause', 'c7', '-Rule', 'r7', '-Path', $lz, '-Expires', '2027-01-01', '-Owner', 'Jo Smith')
    Check 'multi-word owner accepted' ($r.Code -eq 0 -and [IO.File]::ReadAllText($lz).Contains('| owner: Jo Smith | scade: 2027-01-01')) $r.Text
    $r = Run @('-Area', 'script', '-Cause', 'c8', '-Rule', 'r8', '-Path', $lz, '-Date', '2026-13-45')
    Check 'impossible -Date exit 2' ($r.Code -eq 2) $r.Text
    $before = [IO.File]::ReadAllText($lz)
    $r = Run @('-Area', 'script', '-Cause', 'c9', '-Rule', 'r9', '-Path', $lz, '-Date', '2026-13-45', '-Expires', '2027-01-01', '-Owner', 'volo')
    Check 'impossible -Date with -Expires: exit 2, file unchanged' ($r.Code -eq 2 -and [IO.File]::ReadAllText($lz) -eq $before) $r.Text
    $r = Run @('-Area', 'script', '-Cause', 'c10', '-Rule', 'r10', '-Path', $lz, '-Date', '2026-10-26', '-Expires', '2027-02-30', '-Owner', 'volo')
    Check 'impossible -Expires: exit 2, file unchanged' ($r.Code -eq 2 -and [IO.File]::ReadAllText($lz) -eq $before) $r.Text
    $r = Run @('-Area', 'script', '-Cause', 'c11', '-Rule', 'r11', '-Path', $lz, '-Date', '2026-10-26', '-Expires', '2026-01-01', '-Owner', 'volo')
    Check '-Expires before -Date: exit 2, one-line reason, file unchanged' ($r.Code -eq 2 -and $r.Text -match 'before' -and @($r.Text -split "`n").Count -eq 1 -and [IO.File]::ReadAllText($lz) -eq $before) $r.Text
    $r = Run @('-Area', 'script', '-Cause', 'c12', '-Rule', 'r12', '-Path', $lz, '-Date', '2026-10-26', '-Expires', '2026-10-26', '-Owner', 'volo')
    Check '-Expires equal to -Date: accepted (exit 0)' ($r.Code -eq 0 -and [IO.File]::ReadAllText($lz).Contains('| c12 | r12 | owner: volo | scade: 2026-10-26')) $r.Text
    $r = Run @('-Area', 'script', '-Cause', 'c4', '-Rule', 'r4', '-Path', $lz, '-Expires', '2027-01-01', '-Owner', 'a|b')
    Check 'separator in owner exit 2' ($r.Code -eq 2) $r.Text
    $r = Run @('-Area', 'script', '-Cause', 'c5', '-Rule', 'r5', '-Path', $lz, '-Expires', '2027-01-01', '-Owner', "a`nb")
    Check 'newline in owner exit 2' ($r.Code -eq 2) $r.Text
    $r = Run @('-Area', 'script', '-Cause', 'c6', '-Rule', 'r6', '-Path', $lz, '-Expires', '2027-01-01', '-Owner', ('o' * 61))
    Check 'oversize owner exit 2' ($r.Code -eq 2) $r.Text

    $rf = [IO.File]::ReadAllText((Join-Path $repo 'docs/process/RECURRING-FINDINGS.md'))
    Check 'RECURRING-FINDINGS: missing non-verified list class' ($rf -match '(?i)non-verified list')
    Check 'RECURRING-FINDINGS: vague severity class' ($rf -match '(?i)vague severity')
    Check 'RECURRING-FINDINGS: review outside the diff scope class' ($rf -match '(?i)outside the diff scope')
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
if ($script:fails -eq 0) { Write-Output 'ALL PASS'; exit 0 }
Write-Output "FAILED $script:fails"; exit 1
