<#
.SYNOPSIS
  Self-test of scripts/package-velopack.ps1 (-PackageDir path) on THROWAWAY folders under %TEMP% (TASK-033FIX, M2/L2).
  The publish + vpk pack path needs Windows tooling and is not exercised. Prints PASS/FAIL per case.
#>
$ErrorActionPreference = 'Stop'
$script = Join-Path (Split-Path $PSScriptRoot -Parent) 'package-velopack.ps1'
$ps = @('powershell', 'pwsh') | ForEach-Object { (Get-Command $_ -ErrorAction SilentlyContinue).Source } | Where-Object { $_ } | Select-Object -First 1
if (-not $ps) { $ps = Join-Path $HOME '.dotnet/tools/pwsh' }
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-pv-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$feed = Join-Path $tmp 'feed'
$owner = Join-Path $tmp 'owner'
$built = Join-Path $tmp 'built'
$list = Join-Path $owner 'SHA256SUMS'
$script:fails = 0

function Run([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& $ps -NoProfile -File $script @a 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $p
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n") }
}
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Sha([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Std([string]$v) { @('-Version', $v, '-FeedDir', $feed, '-HashListPath', $list, '-PackageDir', $built) }

try {
    New-Item -ItemType Directory -Force -Path $feed, $owner, $built | Out-Null
    [IO.File]::WriteAllText((Join-Path $built 'RyzhukAssistant-1.0.0-full.nupkg'), 'built-1.0.0')
    [IO.File]::WriteAllText((Join-Path $built 'RyzhukAssistant-1.1.0-full.nupkg'), 'built-1.1.0')

    $r = Run (Std '1.0.0')
    Check 'ok: exit 0' ($r.Code -eq 0) $r.Text
    Check 'ok: feed copy equals the hashed bytes' ((Sha (Join-Path $feed 'RyzhukAssistant-1.0.0-full.nupkg')) -eq (Sha (Join-Path $built 'RyzhukAssistant-1.0.0-full.nupkg')))
    Check 'ok: list entry matches' ((Get-Content -LiteralPath $list -Raw).StartsWith((Sha (Join-Path $built 'RyzhukAssistant-1.0.0-full.nupkg')) + '  RyzhukAssistant-1.0.0-full.nupkg'))
    Check 'ok: no temp leftovers in the list dir' (@(Get-ChildItem -LiteralPath $owner -Force).Count -eq 1)

    # Planted package in the feed is never blessed: nothing in -PackageDir => refused, list unchanged.
    [IO.File]::WriteAllText((Join-Path $feed 'RyzhukAssistant-2.0.0-full.nupkg'), 'PLANTED')
    $before = Get-Content -LiteralPath $list -Raw
    $r = Run (Std '2.0.0')
    Check 'planted feed package: refused' ($r.Code -eq 1) $r.Text
    Check 'planted feed package: list unchanged' ((Get-Content -LiteralPath $list -Raw) -eq $before)

    $r = Run @('-Version', '1.1.0', '-FeedDir', $feed, '-HashListPath', (Join-Path $feed 'SHA256SUMS'), '-PackageDir', $built)
    Check 'list inside feed: refused' ($r.Code -eq 1) $r.Text

    $r = Run @('-Version', '1.1.0', '-FeedDir', $feed, '-HashListPath', $list, '-PackageDir', $feed)
    Check 'PackageDir inside feed: refused' ($r.Code -eq 1) $r.Text

    $r = Run @('-Version', '1.1.0', '-FeedDir', $feed, '-HashListPath', $list, '-HashOnly')
    Check '-HashOnly no longer exists' ($r.Code -ne 0) $r.Text

    # A link planted at the feed target name must not be followed (LOW-1): the outside file stays untouched.
    $victim = Join-Path $tmp 'victim.txt'
    [IO.File]::WriteAllText($victim, 'keep')
    $linkOk = $true
    try { New-Item -ItemType SymbolicLink -Path (Join-Path $feed 'RyzhukAssistant-1.1.0-full.nupkg') -Target $victim | Out-Null } catch { $linkOk = $false }
    if ($linkOk) {
        $r = Run (Std '1.1.0')
        Check 'planted link at target name: not followed' ((Get-Content -LiteralPath $victim -Raw) -eq 'keep') $r.Text
    }

    $r = Run (Std '1.1')
    Check 'bad version: exit 2' ($r.Code -eq 2) $r.Text

    # Existing entry with a different hash for the same name.
    [IO.File]::WriteAllText((Join-Path $built 'RyzhukAssistant-1.0.0-full.nupkg'), 'rebuilt-differently')
    $r = Run (Std '1.0.0')
    Check 'changed hash for same name: refused' ($r.Code -eq 1) $r.Text

    # Duplicate name in the existing list (fails closed in C#): refused, not rewritten clean.
    $h = 'a' * 64
    [IO.File]::WriteAllText($list, "$h  RyzhukAssistant-0.9.0-full.nupkg`n$h  RyzhukAssistant-0.9.0-full.nupkg`n")
    $before = Get-Content -LiteralPath $list -Raw
    $r = Run (Std '1.1.0')
    Check 'duplicate in list: refused' ($r.Code -eq 1) $r.Text
    Check 'duplicate in list: file untouched' ((Get-Content -LiteralPath $list -Raw) -eq $before)

    [IO.File]::WriteAllText($list, "garbage line`n")
    $r = Run (Std '1.1.0')
    Check 'malformed list: refused' ($r.Code -eq 1) $r.Text

    [IO.File]::WriteAllText($list, ('#' * 70000) + "`n")
    $r = Run (Std '1.1.0')
    Check 'oversize list: refused' ($r.Code -eq 1) $r.Text

    # Uppercase hex entry is accepted (as in C#) and normalised to lowercase.
    [IO.File]::WriteAllText($list, "$('A' * 64)  RyzhukAssistant-0.9.0-full.nupkg`n")
    $r = Run (Std '1.1.0')
    Check 'uppercase hex entry accepted' ($r.Code -eq 0) $r.Text
    Check 'uppercase hex entry normalised' ((Get-Content -LiteralPath $list -Raw).StartsWith(('a' * 64) + '  '))
}
finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force }
}
if ($script:fails -gt 0) { Write-Output "FAILED: $($script:fails)"; exit 1 }
Write-Output 'ALL PASS'
