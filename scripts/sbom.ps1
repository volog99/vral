<#
.SYNOPSIS
  SBOM1: writes a CycloneDX JSON SBOM of the NuGet dependencies of the solution to <Out>/bom.json (default artifacts/sbom).
  Test projects are left out (CycloneDX flag -t / --exclude-test-projects). The tool is pinned in dotnet-tools.json.
.EXAMPLE
  powershell -NoProfile -File scripts/sbom.ps1 [-Root dir] [-Out dir]
  Exit codes: 0 ok, 1 generation failed (one 'SBOM FAIL: reason' line), 2 usage.
#>
param(
    [string]$Root,
    [string]$Out,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$Rest
)
$ErrorActionPreference = 'Stop'
if ($Rest -and $Rest.Count -gt 0) { Write-Output "SBOM USAGE: unknown argument '$($Rest[0])' (use [-Root dir] [-Out dir])"; exit 2 }

function Fail([string]$reason) { Write-Output "SBOM FAIL: $reason"; exit 1 }

try {
    if ([string]::IsNullOrEmpty($Root)) { $Root = Split-Path $PSScriptRoot -Parent }
    $Root = [IO.Path]::GetFullPath($Root)
    if ([string]::IsNullOrEmpty($Out)) { $Out = Join-Path $Root 'artifacts/sbom' }
    $Out = [IO.Path]::GetFullPath($Out)
}
catch { Write-Output "SBOM USAGE: invalid -Root or -Out ($($_.Exception.Message))"; exit 2 }

if (-not (Test-Path -LiteralPath $Root -PathType Container)) { Fail "root directory not found: $Root" }
$sln = @(Get-ChildItem -LiteralPath $Root -File | Where-Object { $_.Extension -in '.sln', '.slnx' } | Sort-Object Name)
if ($sln.Count -eq 0) { Fail "no solution (.sln/.slnx) in $Root" }
$solution = $sln[0].FullName

# The tool manifest always comes from this repo, never from -Root.
$repo = Split-Path $PSScriptRoot -Parent
$manifest = Join-Path $repo 'dotnet-tools.json'
if (-not (Test-Path -LiteralPath $manifest)) { Fail "tool manifest missing: $manifest" }

$prev = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try {
    Push-Location -LiteralPath $repo
    $o = @(& dotnet tool restore --tool-manifest $manifest 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    if ($code -ne 0) { Fail ("dotnet tool restore exit ${code}: " + (($o | Select-Object -Last 1) -join '')) }

    New-Item -ItemType Directory -Force -Path $Out | Out-Null
    $bom = Join-Path $Out 'bom.json'
    if (Test-Path -LiteralPath $bom) { Remove-Item -LiteralPath $bom -Force }
    $toolArgs = @('dotnet-cyclonedx', $solution, '-o', $Out, '-fn', 'bom.json', '-F', 'Json', '-t')
    # The tool falls back to credentials in env vars (GitHub token, feed password): scrub them for the run, restore after.
    $scrubbed = @{}
    foreach ($e in @(Get-ChildItem Env: | Where-Object { $_.Name -like 'CYCLONEDX_*' -or $_.Name -in 'GITHUB_TOKEN', 'GH_TOKEN' })) {
        $scrubbed[$e.Name] = $e.Value
        Remove-Item -LiteralPath ("Env:" + $e.Name)
    }
    try { $o = @(& dotnet @toolArgs 2>&1 | ForEach-Object { "$_" }); $code = $LASTEXITCODE }
    finally { foreach ($k in $scrubbed.Keys) { Set-Item -LiteralPath ("Env:" + $k) -Value $scrubbed[$k] } }
    if ($code -ne 0) { Fail ("cyclonedx exit ${code}: " + (($o | Where-Object { $_ } | Select-Object -Last 1) -join '')) }
    if (-not (Test-Path -LiteralPath $bom)) { Fail 'cyclonedx produced no bom.json' }
}
finally { Pop-Location; $ErrorActionPreference = $prev }

Write-Output "SBOM PASS: $bom"
exit 0
