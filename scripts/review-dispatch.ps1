<#
.SYNOPSIS
  FLOW1: turns a finished task branch into ready-to-send reviewer prompts (no AI): runs review-pack.ps1, reads its
  `Recommended reviewer:` line and writes one prompt file per reviewer (revisore-codice, revisore-sicurezza, or both).
.DESCRIPTION
  The coordinator then sends the listed reviewers in ONE message (parallel Agent calls), each with the prompt file text.
  A prompt holds ONLY the pack path (git diff + brief criteria + stat), the report file, the 15-line contract and a "no exploration"
  rule: reviewers read the pack, not the repo. Output (stdout): `REVIEWERS: a[, b]`, then one `PROMPT <reviewer> <path>` line each.
  Unknown/missing recommendation fails closed to revisore-sicurezza. Exit 0 ok, 2 usage, 4 review-pack failed.
.EXAMPLE
  powershell -NoProfile -File scripts/review-dispatch.ps1 -Id FLOW1 -Brief C:\jobs\FLOW1\brief.md -Report C:\jobs\FLOW1\impl-report.md
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Id,
    [string]$Brief = '',
    [string]$Report = '',
    [string]$Branch = '',
    [string]$Repo = '',
    [string]$Out = ''
)
$ErrorActionPreference = 'Stop'
function Fail([int]$c, [string]$m) { [Console]::Error.WriteLine("review-dispatch: $m"); exit $c }
if ($Id -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9._-]{0,39}\z' -or $Id.Contains('..')) { Fail 2 'bad -Id' }
if (-not $Repo) { $Repo = Split-Path -Parent $PSScriptRoot }
if (-not $Out) { $Out = Join-Path $env:USERPROFILE ".claude\tools\sessions\briefs\$Id" }
$a = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'review-pack.ps1'), '-Id', $Id, '-Repo', $Repo, '-Out', $Out)
if ($Brief) { $a += @('-Brief', $Brief) } else { Write-Output 'WARNING: no -Brief given: the reviewer cannot rate the acceptance criteria (pass -Brief <file>)' }
if ($Branch) { $a += @('-Branch', $Branch) }
$prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
$o = @(& powershell @a 2>&1 | ForEach-Object { "$_" }); $rc = $LASTEXITCODE
$ErrorActionPreference = $prev
if ($rc -ne 0) { Fail 4 "review-pack exit $rc : $(($o | Select-Object -Last 1))" }
$pack = Join-Path $Out "review-$Id.md"
if (-not (Test-Path -LiteralPath $pack -PathType Leaf)) { Fail 4 'review-pack wrote no pack' }
$m = [regex]::Match((Get-Content -LiteralPath $pack -Raw -Encoding UTF8), '(?m)^Recommended reviewer:\s*(\S+)')
$rec = if ($m.Success) { $m.Groups[1].Value } else { 'revisore-sicurezza' }
$list = switch ($rec) { 'revisore-codice' { @('revisore-codice') } 'revisore-sicurezza' { @('revisore-sicurezza') } 'both' { @('revisore-codice', 'revisore-sicurezza') } default { @('revisore-sicurezza') } }
$lines = @()
foreach ($r in $list) {
    $p = Join-Path $Out "review-$Id-$r.prompt.md"
    $txt = @(
        "Review task $Id as $r. Read ONLY this pack (git diff + acceptance + stat): $pack",
        $(if ($Report) { "Implementer report: $Report" } else { 'No implementer report.' }),
        'Do not explore the repository, do not run builds or tests, do not edit files. Open a source file only to confirm a finding the pack points at (Read with offset/limit).',
        'A finding needs a concrete failing scenario (inputs/state -> wrong result); no style nits.',
        'Report at most 15 lines: verdict (APPROVE | FIX with blocking findings | follow-ups), each finding as file:line + scenario, details in a file if longer.'
    ) -join "`n"
    [IO.File]::WriteAllText($p, $txt + "`n", (New-Object Text.UTF8Encoding($false)))
    $lines += "PROMPT $r $p"
}
Write-Output ("REVIEWERS: " + ($list -join ', '))
$lines | ForEach-Object { Write-Output $_ }
if ($list.Count -gt 1) { Write-Output 'SEND: both Agent calls in ONE message (parallel)' }
exit 0
