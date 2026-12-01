<#
.SYNOPSIS
  REA-ASSIST1: installs the REA MCP server (npm package rea-agents, exact version) under <OwnerRoot>\rea and prints ONLY the JSON body
  for POST /mcp/servers on stdout. It never calls the API and registers nothing: the owner registers it and the gate approves the pin.
  Usage: powershell -NoProfile -File scripts/mcp/install-rea.ps1 -OwnerRoot <data>\mcp-servers [-Version 6.8.0]
  npm runs with --ignore-scripts: install-time code of the dependency tree (e.g. the optional frida binding, which downloads a native
  binary) does not run before the gate; prebuilt optional packages (node-pty) still install. -AllowInstallScripts drops it (owner opt-in, for frida).
  -NodePath / -NpmPath: optional absolute paths of node and npm (default: the first on PATH); the self-test passes PowerShell stubs here.
  Exit codes: 0 ok, 1 install or check failed, 2 usage (bad -OwnerRoot/-Version, node missing or below the engines). Diagnostics go to stderr.
  Docs: docs/operations/MCP-REA.md. Self-test: scripts/tests/rea-assist1-selftest.ps1.
#>
param(
    [string]$OwnerRoot = '',
    [string]$Version = '6.8.0',
    [string]$NodePath = '',
    [string]$NpmPath = '',
    [switch]$AllowInstallScripts
)
$ErrorActionPreference = 'Stop'

function Fail([int]$code, [string]$reason) {
    [Console]::Error.WriteLine("INSTALL-REA FAIL: $reason")
    exit $code
}

# rea-agents 6.8.0 engines: ^22.23.4 || ^24.22.1 || >=26.12.1
function Test-NodeEngine([int]$major, [int]$minor, [int]$patch) {
    if ($major -eq 22) { return ($minor -gt 23) -or ($minor -eq 23 -and $patch -ge 4) }
    if ($major -eq 24) { return ($minor -gt 22) -or ($minor -eq 22 -and $patch -ge 1) }
    if ($major -eq 26) { return ($minor -gt 12) -or ($minor -eq 12 -and $patch -ge 1) }
    return $major -gt 26
}

function Resolve-Tool([string]$given, [string]$name) {
    if ($given.Trim().Length -gt 0) {
        try { $full = [IO.Path]::GetFullPath($given) } catch { Fail 2 "$name path not valid" }
        if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { Fail 2 "$name not found: $full" }
        return $full
    }
    $cmd = Get-Command $name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $cmd) { Fail 2 "$name not found on PATH" }
    return [IO.Path]::GetFullPath($cmd.Source)
}

# 1. Arguments, before any write or process start.
if ($Version -cnotmatch '\A[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}\z') { Fail 2 '-Version must be an exact x.y.z version' }
if ($OwnerRoot.Trim().Length -eq 0) { Fail 2 '-OwnerRoot is required (the <data>\mcp-servers folder)' }
try { $root = [IO.Path]::GetFullPath($OwnerRoot) } catch { Fail 2 '-OwnerRoot is not a valid path' }

# 2. node must meet the package engines.
$node = Resolve-Tool $NodePath 'node'
$p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
$nodeOut = @(& $node --version 2>$null)
$nodeCode = $LASTEXITCODE
$nodeVersion = if ($nodeOut.Count -gt 0) { "$($nodeOut[0])".Trim() } else { '' }
$ErrorActionPreference = $p
if ($nodeCode -ne 0 -or $nodeVersion -notmatch '\Av([0-9]{1,6})\.([0-9]{1,6})\.([0-9]{1,6})\z') { Fail 2 'node --version gave no usable version' }
if (-not (Test-NodeEngine ([int]$Matches[1]) ([int]$Matches[2]) ([int]$Matches[3]))) {
    Fail 2 "node $nodeVersion does not meet the rea-agents engines (^22.23.4 || ^24.22.1 || >=26.12.1)"
}
$npm = Resolve-Tool $NpmPath 'npm'

# 3. <OwnerRoot>\rea with a package.json that pins only rea-agents.
# The link check runs before anything is created through the link, and again after creation.
$dir = Join-Path $root 'rea'
function Assert-NoLink([string]$d) {
    if ((Test-Path -LiteralPath $d) -and (((Get-Item -LiteralPath $d -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0)) { Fail 1 "$d is a link (symlink or junction): refused" }
}
Assert-NoLink $root
Assert-NoLink $dir
New-Item -ItemType Directory -Force -Path $dir | Out-Null
Assert-NoLink $root
Assert-NoLink $dir
$manifest = '{"name":"ryzhuk-mcp-rea","private":true,"dependencies":{"rea-agents":"' + $Version + '"}}'
[IO.File]::WriteAllText((Join-Path $dir 'package.json'), $manifest + "`n", (New-Object Text.UTF8Encoding $false))

# 4. npm install with an argument array; npm output goes to stderr so stdout carries only the descriptor.
Push-Location -LiteralPath $dir
$p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
try {
    $npmArgs = @('install', '--save-exact', '--no-audit', '--no-fund')
    if (-not $AllowInstallScripts) { $npmArgs += '--ignore-scripts' }
    & $npm @npmArgs 2>&1 | ForEach-Object { [Console]::Error.WriteLine("$_") }
    $npmCode = $LASTEXITCODE
}
finally {
    $ErrorActionPreference = $p
    Pop-Location
}
if ($npmCode -ne 0) { Fail 1 "npm install exited $npmCode" }

# 5. The install must be the pinned version, with its lock file and entry script.
if (-not (Test-Path -LiteralPath (Join-Path $dir 'package-lock.json') -PathType Leaf)) { Fail 1 'package-lock.json missing after npm install' }
$pkgDir = Join-Path $dir 'node_modules/rea-agents'
$mjs = [IO.Path]::GetFullPath((Join-Path $pkgDir 'scripts/rea.mjs'))
if (-not (Test-Path -LiteralPath $mjs -PathType Leaf)) { Fail 1 "rea.mjs missing: $mjs" }
$installed = ''
try { $installed = "$(([IO.File]::ReadAllText((Join-Path $pkgDir 'package.json'), [Text.Encoding]::UTF8) | ConvertFrom-Json).version)" } catch { Fail 1 'installed rea-agents package.json unreadable' }
if ($installed -cne $Version) { Fail 1 "installed rea-agents version '$installed' differs from $Version" }

# 6. Descriptor for POST /mcp/servers (snake_case contract, McpServerCreateRequest).
# Non-ASCII is escaped as \uXXXX: PS 5.1 writes stdout in the OEM codepage, which would turn a Cyrillic user name into '?'.
$descriptor = [ordered]@{ id = 'rea'; name = 'rea'; transport = 'stdio'; command = $node; arguments = @($mjs, 'mcp') }
$json = New-Object Text.StringBuilder
foreach ($ch in ($descriptor | ConvertTo-Json -Compress).ToCharArray()) {
    if ([int]$ch -gt 127) { [void]$json.AppendFormat('\u{0:x4}', [int]$ch) } else { [void]$json.Append($ch) }
}
Write-Output $json.ToString()
exit 0
