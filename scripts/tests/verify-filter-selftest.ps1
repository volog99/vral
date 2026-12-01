<#
.SYNOPSIS
  Self-test of the verify.ps1 effective xUnit filter (Eval and AuditRed exclusion) via -ShowFilter. Runs no tests, builds nothing,
  touches no files. Prints PASS/FAIL per case, exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$verify = Join-Path (Split-Path $PSScriptRoot -Parent) 'verify.ps1'
$script:fails = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Show([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& powershell -NoProfile -File $verify @a -NoLint -ShowFilter 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $p
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n") }
}
$term = 'FullyQualifiedName!~.AuditRed.'

$r = Show @('-Stage', 'test')
Check 'test stage default excludes AuditRed' ($r.Code -eq 0 -and $r.Text.Contains($term)) $r.Text
Check 'test stage default still excludes Eval' ($r.Text.Contains('Category!=Eval')) $r.Text
$r = Show @('-Stage', 'fast')
Check 'fast stage default excludes AuditRed' ($r.Code -eq 0 -and $r.Text.Contains($term) -and $r.Text.Contains('Category!=Slow')) $r.Text
$r = Show @('-Stage', 'fast', '-Filter', 'FullyQualifiedName~CommandBrokerFakeSandbox')
Check 'fast stage with unrelated -Filter excludes AuditRed' ($r.Text.Contains($term) -and $r.Text.Contains('CommandBrokerFakeSandbox')) $r.Text
$r = Show @('-Stage', 'test', '-Filter', 'FullyQualifiedName~AuditRed')
Check 'test stage -Filter AuditRed runs AuditRed (term absent)' ($r.Code -eq 0 -and -not $r.Text.Contains($term) -and $r.Text.Contains('FullyQualifiedName~AuditRed')) $r.Text
$r = Show @('-Stage', 'fast', '-Filter', 'FullyQualifiedName~AuditRedCore')
Check 'fast stage -Filter AuditRedCore runs AuditRed (term absent)' (-not $r.Text.Contains($term)) $r.Text
$r = Show @('-Stage', 'test', '-Filter', 'Category=Eval')
Check 'Category=Eval filter keeps AuditRed excluded' ($r.Text.Contains($term) -and -not $r.Text.Contains('Category!=Eval')) $r.Text

# namespace-segment semantics of the exclusion term (vstest `~` = contains)
$r = Show @('-Stage', 'test')
$needle = '.AuditRed.'
$excluded = { param($fqn) $fqn.Contains($needle) }
Check 'exclusion term is the namespace segment .AuditRed.' ($r.Text.Contains("FullyQualifiedName!~$needle")) $r.Text
Check 'real AuditRed classes are excluded by the term' ((& $excluded 'Ryzhuk.Assistant.Tests.AuditRed.AuditRedCoreTests.Some_case') -and (& $excluded 'Ryzhuk.Assistant.Tests.AuditRed.AuditRedApiTests.X')) ''
Check 'a hypothetical AuditRedirectTests class is NOT excluded' (-not (& $excluded 'Ryzhuk.Assistant.Tests.Net.AuditRedirectTests.Follows_redirects')) ''
Check 'a class AuditRedTests in another namespace is NOT excluded' (-not (& $excluded 'Ryzhuk.Assistant.Tests.Other.AuditRedTests.X')) ''
$r = Show @('-Stage', 'fast', '-Filter', 'FullyQualifiedName~AuditRedirectTests')
Check 'filter naming AuditRedirectTests does not switch the exclusion off' ($r.Text.Contains($term) -and $r.Text.Contains('AuditRedirectTests')) $r.Text
$r = Show @('-Stage', 'fast', '-Filter', 'FullyQualifiedName~Tests.AuditRed.')
Check 'filter naming the namespace Tests.AuditRed. switches the exclusion off' (-not $r.Text.Contains($term)) $r.Text
$r = Show @('-Stage', 'fast', '-Filter', 'FullyQualifiedName~AuditRedSecurityTests')
Check 'filter naming a class AuditRedSecurityTests switches the exclusion off' (-not $r.Text.Contains($term)) $r.Text

if ($script:fails -gt 0) { Write-Output "verify-filter-selftest FAIL: $($script:fails) case(s)"; exit 1 }
Write-Output 'verify-filter-selftest PASS'
exit 0
