<#
.SYNOPSIS
  Self-test of SBOM1: scripts/sbom.ps1 writes a valid CycloneDX bom.json for the solution, without test projects,
  and fails with exit 1 plus a one-line reason when there is nothing to scan. Needs nuget.org (tool restore, package metadata).
  Output goes to a throwaway directory under %TEMP%; prints PASS/FAIL per case, exits 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$sbom = Join-Path $repo 'scripts/sbom.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-sbom1-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run-Sbom([string[]]$ScriptArgs) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        $o = @(& powershell -NoProfile -File $sbom @ScriptArgs 2>&1 | ForEach-Object { "$_" })
        return [pscustomobject]@{ Code = $LASTEXITCODE; Output = $o }
    }
    finally { $ErrorActionPreference = $p }
}

try {
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    Check 'script exists' (Test-Path -LiteralPath $sbom)
    if (-not (Test-Path -LiteralPath $sbom)) { exit 1 }

    # 1. real solution -> valid CycloneDX JSON, nuget components, no test project
    $out = Join-Path $tmp 'out'
    $r = Run-Sbom @('-Root', $repo, '-Out', $out)
    Check 'real solution: exit 0' ($r.Code -eq 0) (($r.Output | Select-Object -Last 3) -join ' | ')
    $bomPath = Join-Path $out 'bom.json'
    Check 'bom.json written' (Test-Path -LiteralPath $bomPath)
    if (Test-Path -LiteralPath $bomPath) {
        $text = [IO.File]::ReadAllText($bomPath, [Text.Encoding]::UTF8)
        $bom = $null
        try { $bom = $text | ConvertFrom-Json } catch { }
        Check 'bom.json is valid JSON' ($null -ne $bom)
        if ($null -ne $bom) {
            Check 'bomFormat is CycloneDX' ($bom.bomFormat -eq 'CycloneDX')
            $purls = @($bom.components | ForEach-Object { "$($_.purl)" })
            Check 'has a pkg:nuget/ component' (@($purls | Where-Object { $_ -like 'pkg:nuget/*' }).Count -gt 0)
        }
        Check 'no *.Tests project in the BOM' ($text -notmatch '\.Tests\b')
    }

    # 2. nothing to scan -> exit 1, one reason line
    $empty = Join-Path $tmp 'empty'
    New-Item -ItemType Directory -Force -Path $empty | Out-Null
    $r = Run-Sbom @('-Root', $empty, '-Out', (Join-Path $tmp 'out2'))
    Check 'no solution: exit 1' ($r.Code -eq 1) "exit $($r.Code)"
    Check 'no solution: reason line' (@($r.Output | Where-Object { $_ -match '^SBOM FAIL' }).Count -eq 1) ($r.Output -join ' | ')
    Check 'no solution: no bom.json' (-not (Test-Path -LiteralPath (Join-Path $tmp 'out2/bom.json')))

    # 3. usage: unknown argument -> exit 2
    $r = Run-Sbom @('-Bogus')
    Check 'unknown argument: exit 2' ($r.Code -eq 2) "exit $($r.Code)"

    # 3b. no credential flags to the tool, and the tool env is scrubbed (a flag-less call still reads CYCLONEDX_*/GITHUB_TOKEN)
    $src = Get-Content -LiteralPath $sbom -Raw -Encoding UTF8
    Check 'no credential/feed flags in sbom.ps1' ($src -notmatch "'-(egl|gu|gt|gbt|u|us|usp)'")
    Check 'env scrub present' ($src -match 'CYCLONEDX_\*' -and $src -match 'GITHUB_TOKEN')

    # 3c. nonexistent root -> exit 1 with a reason
    $r = Run-Sbom @('-Root', (Join-Path $tmp 'does-not-exist'), '-Out', (Join-Path $tmp 'out3'))
    Check 'missing root: exit 1 + reason' ($r.Code -eq 1 -and @($r.Output | Where-Object { $_ -match '^SBOM FAIL' }).Count -eq 1) "exit $($r.Code)"

    # 4. manifest pins the tool by exact version
    $m = Get-Content -LiteralPath (Join-Path $repo 'dotnet-tools.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $t = $m.tools.cyclonedx
    Check 'manifest: cyclonedx pinned' ($null -ne $t -and "$($t.version)" -match '^\d+\.\d+\.\d+$' -and $t.rollForward -eq $false)
}
finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($script:fails -gt 0) { Write-Output "SBOM1 SELFTEST FAIL: $($script:fails)"; exit 1 }
Write-Output 'SBOM1 SELFTEST PASS'
exit 0
