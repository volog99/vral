<#
.SYNOPSIS
  Self-test of process v2 stage 8 (documents): PROCESSO.md cites no removed agent or gate-tier.ps1, CLAUDE.md lists the
  six agents, the skills do not cite ci-triage, gate-tier.ps1 is gone, the registry has no wrap-gate-tier entry,
  `rz docs --check` exits 0 (check-instruction-drift.ps1 fails at baseline, 5 old bare-name findings: reported, not asserted). Prints PASS/FAIL per case and ALL PASS; exit 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$script:fail = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { Write-Output "PASS $name" } else { Write-Output "FAIL $name :: $detail"; $script:fail++ }
}
function Txt([string]$rel) { [IO.File]::ReadAllText((Join-Path $repo $rel), [Text.Encoding]::UTF8) }
$proc = Txt 'docs/process/PROCESSO.md'
# PROCESSO.md may name gate-tier.ps1 only as retired; it never names a removed agent
Check 'PROCESSO.md names no removed agent' ($proc -notmatch 'scrittore-test|riparatore-test|implementatore-pannello(?!-script)|implementatore-script') ''
Check 'PROCESSO.md mentions gate-tier.ps1 only as retired' ((@([regex]::Matches($proc, 'gate-tier\.ps1')).Count -eq 0) -or ($proc -match 'ritirat[oa].{0,200}gate-tier|gate-tier.{0,200}ritirat')) ''
Check 'PROCESSO.md carries the supersession note and sec. 15' ($proc -match 'sostituisce quella del 2026-10-18' -and $proc -match '(?m)^## 15\. Processo v2') ''
Check 'PROCESSO.md documents the review-file rule' ($proc -match 'review-<Id>-<revisore>\.md' -and $proc -match 'Verdict: APPROVE' -and $proc -match 'Head: <sha>') ''
Check 'PROCESSO.md cites STRUMENTI, lint-strumenti and lint-automazioni' ($proc -match 'STRUMENTI\.md' -and $proc -match 'lint-strumenti' -and $proc -match 'lint-automazioni') ''
$claude = Txt 'CLAUDE.md'
$agents = @('implementatore-dotnet', 'implementatore-pannello-script', 'revisore-codice', 'revisore-sicurezza', 'sincronizzatore-doc', 'esploratore')
$missing = @($agents | Where-Object { $claude -notmatch ('`' + [regex]::Escape($_) + '`') })
Check 'CLAUDE.md lists the six agents' ($missing.Count -eq 0) ($missing -join ',')
foreach ($s in 'ryzhuk-task', 'integra-task', 'ciclo-revisione') {
    Check "skill $s cites no ci-triage and no removed agent" ((Txt ".claude/skills/$s/SKILL.md") -notmatch 'ci-triage|scrittore-test|riparatore-test|implementatore-pannello`|implementatore-script') ''
}
Check 'gate-tier.ps1 and its self-test are gone' (-not (Test-Path (Join-Path $repo 'scripts/gate-tier.ps1')) -and -not (Test-Path (Join-Path $repo 'scripts/tests/gate-tier-selftest.ps1'))) ''
Check 'registry has no wrap-gate-tier entry' ((Txt 'scripts/rz/automazioni.toml') -notmatch 'wrap-gate-tier') ''
Check 'DOCUMENTATION_INDEX lists STRUMENTI and lint-automazioni' ((Txt 'docs/DOCUMENTATION_INDEX.md') -match 'STRUMENTI\.md' -and (Txt 'docs/DOCUMENTATION_INDEX.md') -match 'lint-automazioni') ''
$old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
$null = & python -I (Join-Path $repo 'scripts/rz') docs --check --repo $repo 2>$null
$c1 = $LASTEXITCODE
$ErrorActionPreference = $old
Check 'rz docs --check exits 0' ($c1 -eq 0) "exit $c1"
if ($script:fail -eq 0) { Write-Output 'ALL PASS'; exit 0 } else { Write-Output "$script:fail FAILED"; exit 1 }
