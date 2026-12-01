#requires -Version 5.1
<#
Known-vulnerability check (OSV database) of the locked dependencies: NuGet packages.lock.json,
Python scripts/lint-security.requirements.txt, Android gradle.lockfile (when one exists).
The osv-scanner binary is pinned by version and sha256 and lives in .tools/osv-scanner/.
  powershell -NoProfile -File scripts/osv-scan.ps1 -Install   download the pinned binary, verify sha256, then install
  powershell -NoProfile -File scripts/osv-scan.ps1            scan the lockfiles listed by git ls-files
  -Offline uses the locally downloaded OSV databases (no network lookups).
Exit: 0 no findings, 1 findings, 2 tool missing/error/unreadable input (fail closed). Findings are reported, never fixed.
Only package, version, OSV id and fixed version are printed. Lockfiles are only read.
#>
[CmdletBinding()]
param(
    [switch]$Install,
    [switch]$Offline,
    [string]$Root = '',
    [string]$ToolsDir = '',
    [string]$BinaryPath = ''   # -Install only: use this local file instead of downloading (tamper self-test)
)
$ErrorActionPreference = 'Stop'

# ---- pinned tool: osv-scanner v2.7.0 (published 2026-10-12, at least 14 days old on 2026-10-27) ----
$OsvVersion = '2.7.0'
$OsvBase = "https://github.com/google/osv-scanner/releases/download/v$OsvVersion/"
# hashes from the release's osv-scanner_SHA256SUMS, matched against the downloaded linux asset on 2026-10-27
$OsvAssets = @{
    win   = @{ File = 'osv-scanner_windows_amd64.exe'; Sha256 = '9964ed64ec9a387391eb4cc006ad5c531154821aef29b793e02c448de4686438' }
    linux = @{ File = 'osv-scanner_linux_amd64'; Sha256 = '160c6253e2922e9e0a6a9771c5c4c40a4b3c6090b34a3cdd5e80c96cc2e4218b' }
}

$isWin = [Environment]::OSVersion.Platform -eq 'Win32NT'
if ($Root -eq '') { $Root = Split-Path -Parent $PSScriptRoot }
$Root = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
# default from the script's own location, never from the scanned tree
if ($ToolsDir -eq '') { $ToolsDir = Join-Path (Join-Path (Split-Path -Parent $PSScriptRoot) '.tools') 'osv-scanner' }
$ToolsDir = [IO.Path]::GetFullPath($ToolsDir)

function Fail([string]$msg, [int]$code = 1) { Write-Output $msg; exit $code }
function Get-Sha256([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Get-OsvExe {
    foreach ($n in 'osv-scanner', 'osv-scanner.exe', 'osv-scanner.cmd') {
        $p = Join-Path $ToolsDir $n
        if (Test-Path -LiteralPath $p -PathType Leaf) { return $p }
    }
    return ''
}

# ---------------- install ----------------
if ($Install) {
    $asset = if ($isWin) { $OsvAssets.win } else { $OsvAssets.linux }
    $dl = Join-Path $ToolsDir 'dl'
    New-Item -ItemType Directory -Force -Path $dl | Out-Null
    $file = Join-Path $dl $asset.File
    if ($BinaryPath -ne '') { Copy-Item -LiteralPath $BinaryPath -Destination $file -Force }
    else { Invoke-WebRequest -Uri ($OsvBase + $asset.File) -OutFile $file -UseBasicParsing }
    if ((Get-Sha256 $file) -ne $asset.Sha256) {
        Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath (Join-Path $ToolsDir $(if ($isWin) { 'osv-scanner.exe' } else { 'osv-scanner' })) -Force -ErrorAction SilentlyContinue
        Fail 'CHECKSUM MISMATCH osv-scanner'
    }
    $dest = Join-Path $ToolsDir $(if ($isWin) { 'osv-scanner.exe' } else { 'osv-scanner' })
    Move-Item -LiteralPath $file -Destination $dest -Force
    if (-not $isWin) {
        $ErrorActionPreference = 'Continue'
        & chmod +x $dest
        $rc = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        if ($rc -ne 0) { Fail 'INSTALL FAILED osv-scanner (chmod)' 2 }
    }
    Write-Output "osv-scanner $OsvVersion installed (sha256 verified)"
    exit 0
}

# ---------------- scan ----------------
$exe = Get-OsvExe
if ($exe -eq '') { Fail 'osv-scanner not installed: run -Install' 2 }

# the config must stay empty: any non-blank, non-comment line could ignore vulnerabilities
$cfg = Join-Path $PSScriptRoot 'osv-scanner-empty.toml'
if (-not (Test-Path -LiteralPath $cfg -PathType Leaf)) { Fail 'osv-scanner-empty.toml missing' 2 }
foreach ($cl in [IO.File]::ReadAllLines($cfg, [Text.Encoding]::UTF8)) {
    $t = $cl.Trim()
    if ($t -ne '' -and -not $t.StartsWith('#')) { Fail 'osv-scanner-empty.toml is not empty (only comments allowed)' 2 }
}

# git writes paths as UTF-8; decode them as UTF-8 even where the console uses the OEM code page (PowerShell 5.1)
$prevEnc = [Console]::OutputEncoding
$ErrorActionPreference = 'Continue'
try {
    [Console]::OutputEncoding = New-Object Text.UTF8Encoding $false
    # -z: git quotes paths with '"', '\' or control chars otherwise, and those would be skipped
    $raw = (& git -C $Root -c core.quotepath=false ls-files -z) -join "`n"
    $rc = $LASTEXITCODE
    $listed = @($raw.Split([char]0) | Where-Object { $_ -ne '' })
} finally {
    [Console]::OutputEncoding = $prevEnc
    $ErrorActionPreference = 'Stop'
}
if ($rc -ne 0) { Fail 'cannot list tracked files (git ls-files failed)' 2 }

$inputs = @()
foreach ($f in $listed) {
    $name = [IO.Path]::GetFileName($f)
    if ($name -eq 'packages.lock.json' -or $name -eq 'gradle.lockfile') { $inputs += ,@($f, $f) }
    elseif ($f -eq 'scripts/lint-security.requirements.txt') { $inputs += ,@($f, 'requirements.txt:' + $f) }
}
if ($inputs.Count -eq 0) { Fail 'no lockfile found by git ls-files' 2 }

$totalFindings = 0
foreach ($item in $inputs) {
    $rel = $item[0]
    $arg = $item[1]
    $abs = Join-Path $Root $rel
    if (-not (Test-Path -LiteralPath $abs -PathType Leaf)) { Fail "lockfile not found on disk: ${rel}" 2 }
    # the requirements arg carries a "format:" prefix, so rebuild it with the absolute path
    if ($arg.StartsWith('requirements.txt:')) { $arg = 'requirements.txt:' + $abs } else { $arg = $abs }
    $osvArgs = @('scan', 'source', '--format', 'json', '--config', $cfg, '--lockfile', $arg)
    if ($Offline) { $osvArgs += '--offline' }
    # reset first: if the scanner cannot start, the previous lockfile's output and exit code must not be reused
    $out = ''
    $global:LASTEXITCODE = -1
    $ErrorActionPreference = 'Continue'
    $out = (& $exe @osvArgs 2>$null) -join "`n"
    $code = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    # osv-scanner: 0 clean, 1 vulnerabilities found; 128 (no packages read) and anything else fail closed
    if ($code -eq 128) { Fail "osv-scanner read no packages (exit 128) on ${rel}" 2 }
    if ($code -ne 0 -and $code -ne 1) { Fail "osv-scanner error (exit $code) on ${rel}" 2 }
    $lines = @()
    if ($out.Trim() -eq '') { Fail "osv-scanner printed nothing on ${rel}" 2 }
    try { $json = $out | ConvertFrom-Json } catch { Fail "osv-scanner output not parseable on ${rel}" 2 }
    if ($null -eq $json -or $null -eq $json.PSObject.Properties['results']) { Fail "osv-scanner output has no results on ${rel}" 2 }
    foreach ($res in @($json.results)) {
        foreach ($pkg in @($res.packages)) {
            foreach ($v in @($pkg.vulnerabilities)) {
                $fixed = @()
                foreach ($a in @($v.affected)) { foreach ($rg in @($a.ranges)) { foreach ($ev in @($rg.events)) { if ($ev.fixed) { $fixed += [string]$ev.fixed } } } }
                $fx = if ($fixed.Count -gt 0) { ($fixed | Select-Object -Unique) -join ',' } else { 'none' }
                $lines += ('  {0} {1} {2} fixed:{3}' -f $pkg.package.name, $pkg.package.version, $v.id, $fx)
            }
        }
    }
    if ($code -eq 1 -and $lines.Count -eq 0) { Fail "osv-scanner reported findings but none parsed on ${rel}" 2 }
    $totalFindings += $lines.Count
    Write-Output ('{0}: {1} finding(s)' -f $rel, $lines.Count)
    foreach ($l in $lines) { Write-Output $l }
}

Write-Output 'scripts/rz: stdlib only, no manifest to scan'
$gradleLocks = @($listed | Where-Object { [IO.Path]::GetFileName($_) -eq 'gradle.lockfile' })
if ($gradleLocks.Count -eq 0) { Write-Output 'ANDROID: no lockfile (skipped)' }
Write-Output ('SUMMARY lockfiles={0} findings={1}' -f $inputs.Count, $totalFindings)
if ($totalFindings -gt 0) { exit 1 }
exit 0
