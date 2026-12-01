#requires -Version 5.1
<#
Static security lint of the tracked scripts: PSScriptAnalyzer (security rules) on *.ps1,
ShellCheck on *.sh, ruff rule set S (flake8-bandit) on *.py. Pinned tools live in .tools/lint-security/.
  powershell -NoProfile -File scripts/lint-security.ps1 -Install   install the pinned tools (hash-verified)
  powershell -NoProfile -File scripts/lint-security.ps1            scan git ls-files, compare with the baseline
  -PrintBaseline prints the current findings as baseline lines (read-only).
Exit: 0 clean, 1 new finding / stale baseline / tool missing / checksum mismatch, 2 usage or unreadable input.
Scanned files are only read, never executed.
#>
[CmdletBinding()]
param(
    [switch]$Install,
    [switch]$PrintBaseline,
    [string]$Root = '',
    [string]$ToolsDir = '',
    [string]$Baseline = '',
    [string]$ArchivePath = '',   # -Install only: use this local ShellCheck archive instead of downloading (tamper self-test)
    [string]$PsaPackagePath = ''   # -Install only: use this local PSScriptAnalyzer nupkg instead of downloading (tamper self-test)
)
$ErrorActionPreference = 'Stop'

# ---- pinned tools (latest stable release at least 14 days old on 2026-10-26) ----
$ShellCheckVersion = '0.11.0'
$ShellCheckBase    = "https://github.com/koalaman/shellcheck/releases/download/v$ShellCheckVersion/"
# The release publishes no checksum file; hashes computed from the official assets on 2026-10-26.
$ShellCheckAssets = @{
    win   = @{ File = "shellcheck-v$ShellCheckVersion.zip"; Sha256 = '8a4e35ab0b331c85d73567b12f2a444df187f483e5079ceffa6bda1faa2e740e' }
    linux = @{ File = "shellcheck-v$ShellCheckVersion.linux.x86_64.tar.xz"; Sha256 = '8c3be12b05d5c177a04c29e3c78ce89ac86f1595681cab149b65b97c4e227198' }
}
$RuffVersion = '0.17.0'   # hashes in scripts/lint-security.requirements.txt (source: https://pypi.org/pypi/ruff/0.17.0/json)
$PsaVersion  = '1.25.0'   # PowerShell Gallery
$PsaPackageUrl = "https://www.powershellgallery.com/api/v2/package/PSScriptAnalyzer/$PsaVersion"
# sha256 of the nupkg; its sha512 (base64) 5/tXMmLmBLqymRSuYpIdJLl8L4i1GbQSd7QD72zhY/FLfRs23HNEmmjlrlqNlQKJGxDCZBMf0YE63ym/ExwWYw== equals the Gallery PackageHash (checked 2026-10-26)
$PsaNupkgSha256 = '14e634c828eb98efb9f40b2918ba90f139ed5eccdf663a2a747736d996995d60'
$PsaTreeSha256 = '77b1af0dc8fb11a99f0fc27bd655a07a7651b2003506fbf887b234345ea22e3d'  # sha256 over the sorted 'relative/path:filehash' lines of every file in the module dir (except PSGetModuleInfo.xml)
$PsaRules = @('PSAvoidUsingInvokeExpression', 'PSAvoidUsingPlainTextForPassword',
    'PSAvoidUsingConvertToSecureStringWithPlainText', 'PSUsePSCredentialType',
    'PSAvoidUsingUsernameAndPasswordParams', 'PSAvoidUsingAllowUnencryptedAuthentication',
    'PSAvoidUsingBrokenHashAlgorithms')

$isWin = [Environment]::OSVersion.Platform -eq 'Win32NT'
if ($Root -eq '') { $Root = Split-Path -Parent $PSScriptRoot }
$Root = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
# default from the script's own location, never from the scanned tree (a tracked .tools/ must not be trusted)
if ($ToolsDir -eq '') { $ToolsDir = Join-Path (Join-Path (Split-Path -Parent $PSScriptRoot) '.tools') 'lint-security' }
$ToolsDir = [IO.Path]::GetFullPath($ToolsDir)
if ($Baseline -eq '') { $Baseline = Join-Path $PSScriptRoot 'lint-security-baseline.txt' }
$ReqFile = Join-Path $PSScriptRoot 'lint-security.requirements.txt'

function Fail([string]$msg, [int]$code = 1) { Write-Output $msg; exit $code }

function Get-ShellCheckExe { Join-Path (Join-Path $ToolsDir 'shellcheck') $(if ($isWin) { 'shellcheck.exe' } else { 'shellcheck' }) }
function Get-RuffExe {
    foreach ($d in 'bin', 'Scripts') {
        foreach ($n in 'ruff', 'ruff.exe') {
            $p = Join-Path (Join-Path (Join-Path $ToolsDir 'ruff') $d) $n
            if (Test-Path -LiteralPath $p -PathType Leaf) { return $p }
        }
    }
    return ''
}
function Get-PsaManifest { Join-Path (Join-Path (Join-Path (Join-Path $ToolsDir 'psa') 'PSScriptAnalyzer') $PsaVersion) 'PSScriptAnalyzer.psd1' }
function Get-PsaTreeHash {
    $dir = Split-Path -Parent (Get-PsaManifest)
    $base = [IO.Path]::GetFullPath($dir).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $lines = @(Get-ChildItem -LiteralPath $dir -Recurse -File | Where-Object { $_.Name -ne 'PSGetModuleInfo.xml' } | ForEach-Object {
        ($_.FullName.Substring($base.Length) -replace '\\', '/') + ':' + (Get-Sha256 $_.FullName) } | Sort-Object -CaseSensitive)
    $bytes = [Text.Encoding]::UTF8.GetBytes(($lines -join "`n"))
    $sha = [Security.Cryptography.SHA256]::Create()
    return (($sha.ComputeHash($bytes) | ForEach-Object { $_.ToString('x2') }) -join '')
}
function Get-Sha256([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }

function Test-Version([string]$exe, [string]$pattern) {
    # Get-RuffExe returns '' before the install; on 5.1 Test-Path -LiteralPath '' throws (pwsh 7 returns false)
    if ($exe -eq '' -or -not (Test-Path -LiteralPath $exe -PathType Leaf)) { return $false }
    $ErrorActionPreference = 'Continue'
    $out = (& $exe --version) -join "`n"
    return ($out -match $pattern)
}

# ---------------- install ----------------
function Install-ShellCheck {
    $asset = if ($isWin) { $ShellCheckAssets.win } else { $ShellCheckAssets.linux }
    $dest = Split-Path -Parent (Get-ShellCheckExe)
    $exe = Get-ShellCheckExe
    if ($ArchivePath -eq '' -and (Test-Version $exe "version: $([regex]::Escape($ShellCheckVersion))")) { return }
    $dl = Join-Path $ToolsDir 'dl'
    New-Item -ItemType Directory -Force -Path $dl | Out-Null
    $archive = Join-Path $dl $asset.File
    if ($ArchivePath -ne '') { Copy-Item -LiteralPath $ArchivePath -Destination $archive -Force }
    else { Invoke-WebRequest -Uri ($ShellCheckBase + $asset.File) -OutFile $archive -UseBasicParsing }
    if ((Get-Sha256 $archive) -ne $asset.Sha256) {
        Remove-Item -LiteralPath $archive, $dest -Recurse -Force -ErrorAction SilentlyContinue
        Fail 'CHECKSUM MISMATCH shellcheck'
    }
    $tmp = Join-Path $dl 'sc-extract'
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    if ($isWin) { Expand-Archive -LiteralPath $archive -DestinationPath $tmp -Force }
    else {
        $ErrorActionPreference = 'Continue'
        & tar -xJf $archive -C $tmp
        if ($LASTEXITCODE -ne 0) { Fail 'INSTALL FAILED shellcheck (tar)' }
        $ErrorActionPreference = 'Stop'
    }
    $bin = Get-ChildItem -LiteralPath $tmp -Recurse -File | Where-Object { $_.Name -in 'shellcheck', 'shellcheck.exe' } | Select-Object -First 1
    if ($null -eq $bin) { Fail 'INSTALL FAILED shellcheck (binary not in archive)' }
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    Copy-Item -LiteralPath $bin.FullName -Destination $exe -Force
    if (-not $isWin) { & chmod 755 $exe }
    Remove-Item -LiteralPath $tmp -Recurse -Force
}

function Install-Ruff {
    if (Test-Version (Get-RuffExe) "ruff $([regex]::Escape($RuffVersion))") { return }
    $py = $null
    foreach ($c in 'python3', 'python', 'py') {
        if (-not (Get-Command $c -ErrorAction SilentlyContinue)) { continue }
        # a command that exists may still not run (Windows Store python3.exe stub): probe it
        try { $null = & $c --version; if ($LASTEXITCODE -eq 0) { $py = $c; break } } catch { continue }
    }
    if ($null -eq $py) { Fail 'INSTALL FAILED ruff (no working python)' }
    $ErrorActionPreference = 'Continue'
    & $py -m pip install --require-hashes --only-binary=:all: --disable-pip-version-check --quiet --target (Join-Path $ToolsDir 'ruff') -r $ReqFile
    if ($LASTEXITCODE -ne 0) { Fail 'INSTALL FAILED ruff (pip)' }
}

function Install-Psa {
    $manifest = Get-PsaManifest
    $dest = Split-Path -Parent $manifest
    $pkg = Join-Path (Join-Path $ToolsDir 'dl') "PSScriptAnalyzer.$PsaVersion.nupkg"
    # every install failure leaves neither the nupkg nor a partial psa tree (a partial tree would read as a false CHECKSUM MISMATCH later)
    function FailClean([string]$msg) { Remove-Item -LiteralPath $pkg, (Join-Path $ToolsDir 'psa') -Recurse -Force -ErrorAction SilentlyContinue; Fail $msg }
    if (-not (Test-Path -LiteralPath $manifest)) {
        # No module-manager cmdlets (5.1 needs a writable Documents\WindowsPowerShell\Scripts): pinned nupkg straight from the Gallery.
        $dl = Join-Path $ToolsDir 'dl'
        try {
            New-Item -ItemType Directory -Force -Path $dl | Out-Null
            if ($PsaPackagePath -ne '') { Copy-Item -LiteralPath $PsaPackagePath -Destination $pkg -Force }
            else {
                [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
                Invoke-WebRequest -Uri $PsaPackageUrl -OutFile $pkg -UseBasicParsing
            }
        }
        catch { FailClean ('INSTALL FAILED psscriptanalyzer (download: ' + (($_.Exception.Message -split "`r?`n")[0]) + ')') }
        if ((Get-Sha256 $pkg) -ne $PsaNupkgSha256.ToLowerInvariant()) { FailClean 'CHECKSUM MISMATCH psscriptanalyzer' }
        try {
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            Remove-Item -LiteralPath (Join-Path $ToolsDir 'psa') -Recurse -Force -ErrorAction SilentlyContinue
            New-Item -ItemType Directory -Force -Path $dest | Out-Null
            $base = [IO.Path]::GetFullPath($dest).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
            $zip = [IO.Compression.ZipFile]::OpenRead($pkg)
            try {
                foreach ($e in $zip.Entries) {
                    $n = $e.FullName
                    if ($e.Name -eq '' -or $n.StartsWith('_rels/') -or $n.StartsWith('package/') -or $n -eq '[Content_Types].xml' -or $n -like '*.nuspec' -or $n -eq '.signature.p7s') { continue }
                    $target = [IO.Path]::GetFullPath((Join-Path $dest $n))
                    # zip-slip: the normalized path must stay under the target dir (prefix check with the separator)
                    if (-not $target.StartsWith($base, [StringComparison]::OrdinalIgnoreCase)) {
                        $zip.Dispose()   # release the file handle so the cleanup can delete the nupkg
                        FailClean 'INSTALL FAILED psscriptanalyzer (zip entry escapes target dir)'
                    }
                    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $target, $true)
                }
            }
            finally { $zip.Dispose() }
        }
        catch { FailClean ('INSTALL FAILED psscriptanalyzer (extract: ' + (($_.Exception.Message -split "`r?`n")[0]) + ')') }
        Remove-Item -LiteralPath $pkg -Force -ErrorAction SilentlyContinue
    }
    if (-not (Test-Path -LiteralPath $manifest) -or (Get-PsaTreeHash) -ne $PsaTreeSha256.ToLowerInvariant()) {
        FailClean 'CHECKSUM MISMATCH psscriptanalyzer'
    }
}

if ($Install) {
    New-Item -ItemType Directory -Force -Path $ToolsDir | Out-Null
    Install-ShellCheck
    Install-Ruff
    Install-Psa
    Write-Output "INSTALLED shellcheck $ShellCheckVersion, ruff $RuffVersion, psscriptanalyzer $PsaVersion in $ToolsDir"
    exit 0
}

# ---------------- scan ----------------
$missing = $false
if (-not (Test-Version (Get-ShellCheckExe) "version: $([regex]::Escape($ShellCheckVersion))")) { Write-Output 'TOOL MISSING shellcheck'; $missing = $true }
if (-not (Test-Version (Get-RuffExe) "ruff $([regex]::Escape($RuffVersion))")) { Write-Output 'TOOL MISSING ruff'; $missing = $true }
$psaManifest = Get-PsaManifest
if (-not (Test-Path -LiteralPath $psaManifest)) { Write-Output 'TOOL MISSING psscriptanalyzer'; $missing = $true }
elseif ((Get-PsaTreeHash) -ne $PsaTreeSha256.ToLowerInvariant()) { Write-Output 'CHECKSUM MISMATCH psscriptanalyzer'; $missing = $true }
if ($missing) { exit 1 }

Push-Location -LiteralPath $Root
try {
    $ErrorActionPreference = 'Continue'
    $tracked = @(& git -c core.quotepath=off ls-files)
    if ($LASTEXITCODE -ne 0) { Fail "git ls-files failed in $Root" 2 }
    $ErrorActionPreference = 'Stop'
    $ps1 = @($tracked | Where-Object { $_ -like '*.ps1' })
    $sh  = @($tracked | Where-Object { $_ -like '*.sh' })
    $py  = @($tracked | Where-Object { $_ -like '*.py' })

    $found = New-Object System.Collections.Generic.List[string]   # one "tool|path|rule" per occurrence

    $parseSkipped = @()
    Import-Module -Name $psaManifest -Force
    foreach ($f in $ps1) {
        $r = @(Invoke-ScriptAnalyzer -Path (Join-Path $Root $f) -Settings @{ IncludeRules = $PsaRules })
        # Parse errors are host-dependent (e.g. pwsh 7 vs 5.1 grammar), not security findings: report, never baseline.
        if (@($r | Where-Object { "$($_.Severity)" -eq 'ParseError' }).Count -gt 0) { $parseSkipped += $f }
        foreach ($d in ($r | Where-Object { "$($_.Severity)" -ne 'ParseError' })) { $found.Add("psscriptanalyzer|$($f -replace '\\','/')|$($d.RuleName)") }
    }
    if (-not $PrintBaseline) { foreach ($f in $parseSkipped) { Write-Output "NOTE parse errors on this host, rules not evaluated: $f" } }

    if ($sh.Count -gt 0) {
        $ErrorActionPreference = 'Continue'
        $json = (& (Get-ShellCheckExe) --norc -S warning -f json -- @sh) -join "`n"
        $rc = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        if ($rc -gt 1) { Fail "shellcheck failed (exit $rc)" 2 }
        if ($json.Trim() -ne '' -and $json.Trim() -ne '[]') {
            $items = ConvertFrom-Json -InputObject $json
            foreach ($d in @($items)) { $found.Add("shellcheck|$($d.file -replace '\\','/')|SC$($d.code)") }
        }
    }

    if ($py.Count -gt 0) {
        $ErrorActionPreference = 'Continue'
        $json = (& (Get-RuffExe) check --select S --no-cache --isolated --ignore-noqa --output-format json -- @py) -join "`n"
        $rc = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        if ($rc -gt 1) { Fail "ruff failed (exit $rc)" 2 }
        if ($json.Trim() -ne '' -and $json.Trim() -ne '[]') {
            $prefix = ($Root -replace '\\', '/') + '/'
            $items = ConvertFrom-Json -InputObject $json
            foreach ($d in @($items)) {
                $p = $d.filename -replace '\\', '/'
                if ($p.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { $p = $p.Substring($prefix.Length) }
                $found.Add("ruff|$p|$($d.code)")
            }
        }
    }
}
finally { Pop-Location }

$current = @{}
foreach ($k in $found) { if ($current.ContainsKey($k)) { $current[$k]++ } else { $current[$k] = 1 } }

if ($PrintBaseline) {
    foreach ($k in ($current.Keys | Sort-Object)) { Write-Output "$k|$($current[$k])" }
    exit 0
}

if (-not (Test-Path -LiteralPath $Baseline -PathType Leaf)) { Fail "baseline unreadable: $Baseline" 2 }
$base = @{}
foreach ($line in [IO.File]::ReadAllLines($Baseline, [Text.Encoding]::UTF8)) {
    $t = $line.Trim()
    if ($t -eq '' -or $t.StartsWith('#')) { continue }
    $i = $t.LastIndexOf('|')
    $n = 0
    if ($i -lt 0 -or -not [int]::TryParse($t.Substring($i + 1), [ref]$n) -or $n -lt 1) { Fail "baseline line malformed: $t" 2 }
    $bk = $t.Substring(0, $i)
    if ($base.ContainsKey($bk)) { $base[$bk] += $n } else { $base[$bk] = $n }
}

$bad = 0
foreach ($k in ($current.Keys | Sort-Object)) {
    $allowed = 0
    if ($base.ContainsKey($k)) { $allowed = $base[$k] }
    if ($current[$k] -gt $allowed) { Write-Output "NEW $k"; $bad++ }
}
foreach ($k in ($base.Keys | Sort-Object)) {
    $now = 0
    if ($current.ContainsKey($k)) { $now = $current[$k] }
    if ($now -lt $base[$k]) { Write-Output "BASELINE STALE $k|$($base[$k])"; $bad++ }
}

$summary = ($found | ForEach-Object { $_.Split('|')[0] } | Group-Object | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ' '
if ($bad -gt 0) { Write-Output "LINT-SECURITY FAIL ($bad problems; findings: $summary)"; exit 1 }
Write-Output "LINT-SECURITY OK (findings in baseline: $summary; files: ps1=$($ps1.Count) sh=$($sh.Count) py=$($py.Count))"
exit 0
